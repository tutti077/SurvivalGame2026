"""Tuning editor: a local browser page for every value in Assets/data/*.json, laid out as spreadsheet tabs.

    python Tools/tuning_editor/server.py            (opens http://127.0.0.1:8765)
    python Tools/tuning_editor/server.py --port 9000 --no-browser

Every save:
  * replaces exactly the edited value in the data file (comments, layout and key order stay as they were),
  * appends one line to Tools/tuning_editor/tuning_history.jsonl (time, file, path, old -> new, build, note),
  * bumps Assets/data/tuning/reload_stamp.json so a running game re-reads that file within 2 s
    (Code/Hacks/TuningDataReload.cs; it also re-reads on play start),
  * keeps combat_timings.csv mirrored when melee_weapon_classes.json changes (CLAUDE.md rule).
Only listens on 127.0.0.1. Standard library only.
"""

import argparse
import csv
import datetime
import io
import json
import os
import re
import sys
import threading
import time
import webbrowser
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import parse_qs, unquote, urlparse

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import jsonc_edit as J  # noqa: E402

REPO = os.path.abspath(os.path.join(HERE, "..", ".."))
ASSETS = os.path.join(REPO, "Assets")
BESTIARY = "ui/bestiary"   # entity pictures, <data key>.png (Tools/tuning_editor/render_bestiary.csx renders them)
IMAGE_TYPES = {".png": "image/png", ".jpg": "image/jpeg", ".jpeg": "image/jpeg"}
FILE_NAME = re.compile(r"^[a-z0-9_]+\.json$")
LOCK = threading.Lock()


class Config:
    def __init__(self, data_dir, history_path, csv_path, code_dir):
        self.data_dir = data_dir
        self.history_path = history_path
        self.csv_path = csv_path
        self.code_dir = code_dir
        self.stamp_path = os.path.join(data_dir, "tuning", "reload_stamp.json")


CFG = None
SYSTEMS = {}   # file -> {"loader": [...], "usedBy": [...]}
INT_KEYS = set()  # JSON field names the C# code reads only as whole numbers (int / long ...)


# --- files ----------------------------------------------------------------------------------------------------------
def data_files():
    return sorted(f for f in os.listdir(CFG.data_dir) if FILE_NAME.match(f))


def data_path(name):
    if not FILE_NAME.match(name or "") or name not in data_files():
        raise J.JsoncError(f"unknown data file '{name}'")
    return os.path.join(CFG.data_dir, name)


def read_text(path):
    with open(path, "rb") as f:
        raw = f.read()
    bom = raw.startswith(b"\xef\xbb\xbf")
    return raw[3:].decode("utf-8") if bom else raw.decode("utf-8"), bom


def write_text(path, text, bom=False):
    """Write through a temp file + replace (retried: the game or another tool may hold the file open a moment)."""
    data = (b"\xef\xbb\xbf" if bom else b"") + text.encode("utf-8")
    tmp = path + ".tuning_tmp"
    with open(tmp, "wb") as f:
        f.write(data)
    for attempt in range(20):
        try:
            os.replace(tmp, path)
            return
        except PermissionError:
            time.sleep(0.05 * (attempt + 1))
    os.remove(tmp)
    raise J.JsoncError(f"could not write {os.path.basename(path)} (locked by another program)")


def rel_to_repo(path):
    try:
        return os.path.relpath(path, REPO).replace("\\", "/")
    except ValueError:  # another drive (tests run on a scratch copy)
        return path.replace("\\", "/")


def build_label():
    try:
        with open(os.path.join(CFG.data_dir, "build_label.txt"), encoding="utf-8") as f:
            return f.read().strip()
    except OSError:
        return ""


# --- history + reload stamp -----------------------------------------------------------------------------------------
def read_history(limit=None):
    if not os.path.exists(CFG.history_path):
        return []
    rows = []
    with open(CFG.history_path, encoding="utf-8") as f:
        for line in f:
            line = line.strip()
            if line:
                try:
                    rows.append(json.loads(line))
                except json.JSONDecodeError:
                    pass
    return rows[-limit:] if limit else rows


def next_seq():
    rows = read_history()
    return max((r.get("seq", 0) for r in rows), default=0) + 1


def append_history(entry):
    os.makedirs(os.path.dirname(CFG.history_path), exist_ok=True)
    with open(CFG.history_path, "a", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(entry, ensure_ascii=False) + "\n")


def bump_stamp(name):
    """The stamp's sequence counts seconds since 2023-11 (always one more than the last): deleting the stamp can never
    make it go backwards for a running game, and it still fits the game's int."""
    os.makedirs(os.path.dirname(CFG.stamp_path), exist_ok=True)
    stamp = {"seq": 0, "edits": []}
    if os.path.exists(CFG.stamp_path):
        try:
            with open(CFG.stamp_path, encoding="utf-8") as f:
                stamp = json.load(f)
        except (OSError, json.JSONDecodeError):
            pass
    edits = [e for e in stamp.get("edits", []) if isinstance(e, dict)][-99:]
    try:
        last = int(stamp.get("seq", 0))
    except (TypeError, ValueError):
        last = 0
    seq = max(last + 1, int(time.time()) - 1_700_000_000)
    edits.append({"seq": seq, "file": "data/" + name})
    write_text(CFG.stamp_path, json.dumps({"seq": seq, "edits": edits}, indent=1))


def path_label(path):
    out = ""
    for step in path:
        out += f"[{step}]" if isinstance(step, int) else (("." if out else "") + str(step))
    return out


def row_name(root, path):
    """A readable name for the row an edit sits in (an id / displayName field next to it)."""
    for depth in range(len(path) - 1, 0, -1):
        try:
            node = J.find(root, path[:depth])
        except KeyError:
            continue
        if node.kind == "object":
            for key in ("displayName", "name", "id", "classId", "resourceId", "pieceId", "styleId"):
                for m in node.members:
                    if m.key == key and m.node.kind == "string" and m.node.value:
                        return m.node.value
    # a keyed row ("animals" -> "fox"): the last object key above the edited value
    above = path[:-2] if path and isinstance(path[-1], int) else path[:-1]   # a list row: skip the list's own name
    keys = [s for s in above if isinstance(s, str)]
    return keys[-1] if keys else ""


# --- combat_timings.csv mirror --------------------------------------------------------------------------------------
def mirror_combat_csv(json_text):
    """Make combat_timings.csv hold what melee_weapon_classes.json holds. Touches only cells that differ."""
    if not os.path.exists(CFG.csv_path):
        return []
    classes = [c for c in J.to_plain(J.parse(json_text)).get("classes", []) if isinstance(c, dict) and c.get("classId")]
    with open(CFG.csv_path, "rb") as f:
        raw = f.read().decode("utf-8")
    newline = "\r\n" if "\r\n" in raw else "\n"
    rows = list(csv.reader(io.StringIO(raw)))
    if not rows:
        return []
    header, body = rows[0], [r for r in rows[1:] if r]
    by_id = {r[0]: r for r in body}
    changed = []
    for c in classes:
        row = by_id.get(c["classId"])
        if row is None:
            row = [c["classId"]] + [""] * (len(header) - 1)
            body.append(row)
            by_id[c["classId"]] = row
            changed.append(f"+{c['classId']}")
        row.extend([""] * (len(header) - len(row)))
        for col, key in enumerate(header):
            if key == "classId" or key not in c:
                continue
            want = c[key]
            if key == "displayName":
                if row[col] != str(want):
                    row[col] = str(want)
                    changed.append(f"{c['classId']}.{key}")
                continue
            if isinstance(want, bool) or not isinstance(want, (int, float)):
                continue
            try:
                same = abs(float(row[col]) - float(want)) <= 1e-9
            except ValueError:
                same = False
            if not same:
                row[col] = J.scalar_text(want)
                changed.append(f"{c['classId']}.{key}")
    ids = {c["classId"] for c in classes}
    kept = [r for r in body if r[0] in ids]
    if len(kept) != len(body):
        changed += [f"-{r[0]}" for r in body if r[0] not in ids]
    if changed:
        out = io.StringIO()
        w = csv.writer(out, lineterminator=newline)
        w.writerow(header)
        w.writerows(kept)
        write_text(CFG.csv_path, out.getvalue())
    return changed


# --- which C# system reads each file --------------------------------------------------------------------------------
def scan_systems():
    """For every data file: the C# files that load it, and the files that use those loaders."""
    sources = {}
    for base, _dirs, files in os.walk(CFG.code_dir):
        for f in files:
            if f.endswith(".cs"):
                p = os.path.join(base, f)
                try:
                    with open(p, encoding="utf-8", errors="replace") as fh:
                        sources[os.path.relpath(p, REPO).replace("\\", "/")] = fh.read()
                except OSError:
                    pass
    out = {}
    for name in data_files():
        needle = re.compile(r'"[^"\n]*' + re.escape(name) + '"')
        loaders = [p for p, src in sources.items() if needle.search(src) and not p.endswith("Hacks/TuningDataReload.cs")]
        classes = set()
        for p in loaders:
            classes |= set(re.findall(r"public\s+(?:static\s+|sealed\s+|partial\s+)*class\s+(\w+)", sources[p]))
        classes = {c for c in classes if c.endswith(("Catalog", "Tuning", "System", "Blade", "Arc", "Store", "Underground", "Theme"))} or classes
        used = []
        if classes:
            pat = re.compile(r"\b(" + "|".join(sorted(map(re.escape, classes))) + r")\.")
            used = sorted(p for p, src in sources.items()
                          if p not in loaders and not p.endswith("Hacks/TuningDataReload.cs") and pat.search(src))
        out[name] = {"loader": loaders, "classes": sorted(classes), "usedBy": used}
    return out


def scan_int_keys():
    """Field names whose every C# property is an integer type: a 1.5 there would make the whole file fail to load."""
    ints = {"int", "long", "short", "uint", "ushort", "byte"}
    nums = ints | {"float", "double", "decimal"}
    pat = re.compile(r'(?:\[JsonPropertyName\(\s*"(\w+)"\s*\)\]\s*(?:\[[^\]]*\]\s*)*)?public\s+(\w+)\??\s+(\w+)\s*\{\s*get;')
    types = {}
    for base, _dirs, files in os.walk(CFG.code_dir):
        for f in files:
            if not f.endswith(".cs"):
                continue
            try:
                with open(os.path.join(base, f), encoding="utf-8", errors="replace") as fh:
                    src = fh.read()
            except OSError:
                continue
            for m in pat.finditer(src):
                if m.group(2) in nums:
                    key = m.group(1) or (m.group(3)[0].lower() + m.group(3)[1:])
                    types.setdefault(key, set()).add(m.group(2))
    return {k for k, v in types.items() if v <= ints}


def check_whole_number(path, value):
    key = path[-1] if path and isinstance(path[-1], str) else None
    if key in INT_KEYS and isinstance(value, float) and not value.is_integer():
        raise J.JsoncError(f"'{key}' is a whole number in the game code (int): {J.scalar_text(value)} would stop the file loading")


# --- pictures --------------------------------------------------------------------------------------------------------
def asset_exists(rel):
    return bool(rel) and os.path.splitext(rel)[1].lower() in IMAGE_TYPES and os.path.isfile(os.path.join(ASSETS, rel))


def item_icons():
    """Item / recipe / build piece / augment id -> its icon (an Assets-relative path that exists)."""
    icons = {}
    for name, list_key in (("resources.json", "resources"), ("crafting_recipes.json", "recipes"),
                           ("build_pieces.json", "buildPieces"), ("augment_definitions.json", "augments"),
                           ("status_effects.json", "effects"), ("skills.json", "skills")):
        try:
            text, _bom = read_text(os.path.join(CFG.data_dir, name))
            rows = J.to_plain(J.parse(text)).get(list_key, [])
        except (OSError, J.JsoncError, AttributeError):
            continue
        for row in rows:
            if isinstance(row, dict) and isinstance(row.get("id"), str) and asset_exists(row.get("icon")):
                icons.setdefault(row["id"], row["icon"])
    return icons


def weapons_by_class():
    """Melee class id -> [(item id, display name)] from equipment_profiles.json, for the combat charts."""
    out = {}
    try:
        text, _bom = read_text(os.path.join(CFG.data_dir, "equipment_profiles.json"))
        rows = J.to_plain(J.parse(text)).get("profiles", [])
    except (OSError, J.JsoncError, AttributeError):
        return out
    for row in rows:
        if isinstance(row, dict) and row.get("weaponClass") and row.get("resourceId"):
            out.setdefault(row["weaponClass"], []).append([row["resourceId"], row.get("displayName") or row["resourceId"]])
    return out


def bestiary_pictures():
    """Lower-case data key (fox, whitetail, scavt1 ...) -> picture path."""
    folder = os.path.join(ASSETS, BESTIARY)
    if not os.path.isdir(folder):
        return {}
    return {os.path.splitext(f)[0].lower(): BESTIARY + "/" + f for f in sorted(os.listdir(folder))
            if os.path.splitext(f)[1].lower() in IMAGE_TYPES}


# --- HTTP -----------------------------------------------------------------------------------------------------------
class Handler(BaseHTTPRequestHandler):
    server_version = "TuningEditor/1"

    def log_message(self, fmt, *args):  # quiet console: one line per save is printed by the edit itself
        pass

    def send_json(self, obj, status=200):
        body = json.dumps(obj, ensure_ascii=False).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Cache-Control", "no-store")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def send_static(self, name, ctype):
        with open(os.path.join(HERE, "web", name), "rb") as f:
            body = f.read()
        self.send_response(200)
        self.send_header("Content-Type", ctype)
        self.send_header("Cache-Control", "no-store")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def send_asset(self, rel):
        """An image from Assets/ (icons, bestiary pictures). Nothing else is served."""
        full = os.path.abspath(os.path.join(ASSETS, rel))
        ext = os.path.splitext(full)[1].lower()
        if not full.startswith(ASSETS + os.sep) or ext not in IMAGE_TYPES or not os.path.isfile(full):
            return self.send_json({"error": "not found"}, 404)
        with open(full, "rb") as f:
            body = f.read()
        self.send_response(200)
        self.send_header("Content-Type", IMAGE_TYPES[ext])
        self.send_header("Cache-Control", "max-age=60")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        url = urlparse(self.path)
        q = {k: v[0] for k, v in parse_qs(url.query).items()}
        try:
            if url.path.startswith("/asset/"):
                return self.send_asset(unquote(url.path[len("/asset/"):]))
            if url.path in ("/", "/index.html"):
                return self.send_static("index.html", "text/html; charset=utf-8")
            if url.path == "/app.js":
                return self.send_static("app.js", "text/javascript; charset=utf-8")
            if url.path == "/style.css":
                return self.send_static("style.css", "text/css; charset=utf-8")
            if url.path == "/api/meta":
                with open(os.path.join(HERE, "tabs.json"), encoding="utf-8") as f:
                    tabs = json.load(f)
                return self.send_json({"tabs": tabs, "files": data_files(), "systems": SYSTEMS, "build": build_label(),
                                       "intKeys": sorted(INT_KEYS),
                                       "icons": item_icons(), "pictures": bestiary_pictures(), "weapons": weapons_by_class(),
                                       "history": rel_to_repo(CFG.history_path)})
            if url.path == "/api/file":
                path = data_path(q.get("name"))
                text, _bom = read_text(path)
                return self.send_json({"name": q["name"], "mtime": os.path.getmtime(path), "tree": J.to_client(J.parse(text))})
            if url.path == "/api/mtimes":
                return self.send_json({n: os.path.getmtime(os.path.join(CFG.data_dir, n)) for n in data_files()})
            if url.path == "/api/history":
                rows = read_history()
                if q.get("file"):
                    rows = [r for r in rows if r.get("file") == q["file"]]
                return self.send_json({"rows": rows[-int(q.get("limit", 500)):][::-1], "total": len(rows)})
            self.send_json({"error": "not found"}, 404)
        except (J.JsoncError, KeyError, OSError) as e:
            self.send_json({"error": str(e)}, 400)

    def do_POST(self):
        url = urlparse(self.path)
        try:
            length = int(self.headers.get("Content-Length", 0))
            body = json.loads(self.rfile.read(length) or b"{}")
            if url.path != "/api/edit":
                return self.send_json({"error": "not found"}, 404)
            with LOCK:
                return self.send_json(apply_edit(body))
        except (J.JsoncError, KeyError, ValueError, OSError) as e:
            self.send_json({"error": str(e) or repr(e)}, 400)


def apply_edit(body):
    name = body.get("file")
    op = body.get("op", "set")
    path = body.get("path") or []
    note = (body.get("note") or "").strip()[:300]
    fpath = data_path(name)
    text, bom = read_text(fpath)
    before_root = J.parse(text)

    if op == "set":
        expected = body["expected"] if "expected" in body else J._MISSING
        new_text, old, new = J.set_value(text, path, body.get("value"), expected)
        check_whole_number(path, new)
        if J._same(old, new) and type(old) is type(new):
            return {"ok": True, "unchanged": True}
    elif op == "add":
        key = body.get("key")
        if not isinstance(key, str) or not key:
            raise J.JsoncError("missing field name")
        new = body.get("value")
        check_whole_number([key], new)
        new_text = J.add_key(text, path, key, new)
        path = path + [key]
        old = None
    elif op == "duplicate":
        new_text, row = J.duplicate_item(text, path)
        old, new = None, row
    elif op == "delete":
        new_text, row = J.delete_item(text, path)
        old, new = row, None
    else:
        raise J.JsoncError(f"unknown op '{op}'")

    write_text(fpath, new_text, bom)
    csv_changes = mirror_combat_csv(new_text) if name == "melee_weapon_classes.json" else []

    seq = next_seq()
    entry = {
        "seq": seq,
        "time": datetime.datetime.now().isoformat(timespec="seconds"),
        "op": op,
        "file": name,
        "path": path,
        "where": path_label(path),
        "row": row_name(before_root if op != "add" else J.parse(new_text), path),
        "old": old,
        "new": new,
        "build": build_label(),
    }
    if note:
        entry["note"] = note
    if body.get("revertOf"):
        entry["revertOf"] = body["revertOf"]
    if csv_changes:
        entry["csv"] = csv_changes
    append_history(entry)
    bump_stamp(name)
    print(f"[{entry['time']}] #{seq} {op} {name} {entry['where']}: {json.dumps(old)} -> {json.dumps(new)}"
          + (f"  (combat_timings.csv: {', '.join(csv_changes)})" if csv_changes else ""), flush=True)
    return {"ok": True, "entry": entry}


def main():
    global CFG, SYSTEMS
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--port", type=int, default=8765)
    ap.add_argument("--no-browser", action="store_true")
    ap.add_argument("--data", default=os.path.join(REPO, "Assets", "data"), help="data folder (tests point this at a copy)")
    ap.add_argument("--history", default=os.path.join(HERE, "tuning_history.jsonl"))
    ap.add_argument("--csv", default=os.path.join(REPO, "combat_timings.csv"))
    args = ap.parse_args()
    CFG = Config(os.path.abspath(args.data), os.path.abspath(args.history), os.path.abspath(args.csv),
                 os.path.join(REPO, "Code"))
    SYSTEMS = scan_systems()
    INT_KEYS.update(scan_int_keys())
    server = ThreadingHTTPServer(("127.0.0.1", args.port), Handler)
    url = f"http://127.0.0.1:{args.port}/"
    print(f"Tuning editor on {url}  (data: {CFG.data_dir}; history: {CFG.history_path}). Ctrl+C stops it.", flush=True)
    if not args.no_browser:
        threading.Timer(0.5, lambda: webbrowser.open(url)).start()
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass


if __name__ == "__main__":
    main()
