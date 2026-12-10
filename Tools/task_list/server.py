"""Task list: a local browser page with the Development and Art boards.

    python Tools/task_list/server.py            (opens http://127.0.0.1:8770)
    python Tools/task_list/server.py --port 9000 --no-browser

Three tabs:
  * Development / Art - the two task lists: an ordered table (top row = highest priority), each row with a folder
                        link, a picture and notes.
  * Overall           - the status of everything, one subtab per side. Art fills itself in from the project (items,
                        build pieces, entities, animation clips, models); Development, Sound and Clerical are
                        outlines kept by hand (system > part > part). Any row can be put on either task list.

Everything is written to Tools/task_list/data/*.json the moment it changes, so a commit + pull carries the current
state to the other person. Only listens on 127.0.0.1. Standard library only.
"""

import argparse
import base64
import datetime
import json
import os
import re
import socket
import subprocess
import sys
import threading
import time
import urllib.request
import uuid
import webbrowser
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import parse_qs, urlparse

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, os.path.join(REPO, "Tools", "tuning_editor"))
import jsonc_edit as J  # noqa: E402  (the data files carry comments)

ASSETS = os.path.join(REPO, "Assets")
DATA = os.path.join(HERE, "data")
PREVIEWS = os.path.join(HERE, "previews")
WEB = os.path.join(HERE, "web")
BOARDS = ("dev", "art", "sound", "clerical")   # the sides of the Overall page
TASK_BOARDS = ("dev", "art")                    # the two task lists
IMAGE_TYPES = {".png": "image/png", ".jpg": "image/jpeg", ".jpeg": "image/jpeg", ".gif": "image/gif", ".webp": "image/webp"}
TASK_FIELDS = ("title", "object", "objectBoard", "folder", "preview", "owner", "status")
LOCK = threading.Lock()


class Problem(ValueError):
    """A request the page should show as a message."""


# --- files ----------------------------------------------------------------------------------------------------------
def read_json(path, default):
    try:
        with open(path, encoding="utf-8-sig") as f:
            return json.load(f)
    except FileNotFoundError:
        return default


def write_json(path, obj):
    """One value per line and sorted object keys: two people's edits to different rows merge cleanly in git."""
    os.makedirs(os.path.dirname(path), exist_ok=True)
    text = json.dumps(obj, indent=1, ensure_ascii=False, sort_keys=True) + "\n"
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)
    os.replace(tmp, path)


def tasks_path(board):
    return os.path.join(DATA, f"{board}_tasks.json")


def progress_path(board):
    return os.path.join(DATA, f"{board}_progress.json")


def load_tasks(board):
    doc = read_json(tasks_path(board), {"tasks": []})
    for t in doc["tasks"]:                                   # a row's task list: bullets that get ticked off
        t.setdefault("todos", [])
        old = (t.pop("todo", "") or "").strip()              # the one-line task of the first version
        if old:
            t["todos"].append({"id": new_id(), "text": old, "done": False})
    return doc


def load_progress(board):
    """{"objects": {id: {stage, notes, preview}}, "manual": {id: {name, category, group, folder}}}"""
    p = read_json(progress_path(board), {})
    p.setdefault("objects", {})
    p.setdefault("manual", {})
    return p


def game_data(name):
    with open(os.path.join(ASSETS, "data", name), encoding="utf-8-sig") as f:
        return J.to_plain(J.parse(f.read()))


def rel(path):
    return os.path.relpath(path, REPO).replace("\\", "/")


def inside_repo(rel_path):
    """A repo-relative path -> absolute, refused when it leaves the project."""
    full = os.path.abspath(os.path.join(REPO, rel_path or ""))
    if os.path.commonpath([full, REPO]) != REPO:
        raise Problem("that path is outside the project")
    return full


def clean_folder(text):
    """What the user typed or pasted (absolute, backslashes, quotes) -> a repo-relative folder with forward slashes."""
    text = (text or "").strip().strip('"').replace("\\", "/")
    if not text:
        return ""
    if os.path.isabs(text):
        text = os.path.relpath(text, REPO).replace("\\", "/")
    full = inside_repo(text)
    if os.path.isfile(full):
        full = os.path.dirname(full)
    return rel(full)


def is_image(rel_path):
    return bool(rel_path) and os.path.splitext(rel_path)[1].lower() in IMAGE_TYPES and os.path.isfile(os.path.join(REPO, rel_path))


def today():
    return datetime.date.today().isoformat()


def new_id():
    return uuid.uuid4().hex[:8]


def git_user():
    try:
        return subprocess.run(["git", "config", "user.name"], cwd=REPO, capture_output=True, text=True, timeout=5).stdout.strip()
    except (OSError, subprocess.SubprocessError):
        return ""


def uncommitted():
    """True when the task list files differ from the last commit (the other person cannot see those changes yet)."""
    try:
        out = subprocess.run(["git", "status", "--porcelain", "--", rel(DATA), rel(PREVIEWS)], cwd=REPO,
                             capture_output=True, text=True, timeout=10).stdout
        return bool(out.strip())
    except (OSError, subprocess.SubprocessError):
        return False


# --- the Art board's objects, read from the project --------------------------------------------------------------
_scan = {"at": 0.0, "rows": []}


def nice(stem):
    return re.sub(r"\s+", " ", stem.replace("_", " ")).strip()


# file names run the words together; the deer files are the animal the game calls the whitetail
BIOMES = [("cloverHills", "Clover Hills"), ("redwoodForest", "Redwood Forest"), ("amberDunes", "Amber Dunes"),
          ("mountain", "Mountain")]                         # first to last, as the player meets them
FILE_ANIMALS = {"deer": "whitetail", "bluejay": "jay"}      # file name -> the id the game data uses

# clips left off the list: the engine human's sword set (scavT1 still plays it) is not art anyone will redo -
# the player's own clips (player@*) are the ones that get worked on (Mark 2026-12-10)
HIDDEN_RIGS = {"human"}
RIG_NAMES = {"blackbear": "Black Bear", "giantspider": "Giant Spider", "bluejay": "Blue Jay", "deer": "Whitetail"}


def rig_name(rig):
    """The rig part of <rig>@<clip>.fbx as a readable name: blackbear_v1 -> Black Bear, fox_v2 -> Fox."""
    base = re.sub(r"_v\d+$", "", rig.lower())
    return RIG_NAMES.get(base, nice(base).title())


def model_picture(model):
    """The render of a model (repo-relative .vmdl) that render_previews.py made from its .blend, if there is one."""
    below = os.path.splitext(model)[0].split("/", 2)[-1]   # below Assets/models
    p = os.path.join(PREVIEWS, "auto", below + ".png")
    return rel(p) if os.path.isfile(p) else ""


def scan_art():
    """Every art object the project has right now. Row: id, name, category, group, folder, preview."""
    if time.time() - _scan["at"] < 15:
        return _scan["rows"]
    rows, claimed = [], set()

    def asset(path):  # an Assets-relative path from a data file -> repo-relative
        return "Assets/" + path.replace("\\", "/").lstrip("/") if path else ""

    def picture(path):
        return path if is_image(path) else ""

    # items: resources.json, then what only the recipes, the equipment table or the world-model table know about
    try:
        models = game_data("item_world_models.json").get("models", {})
    except (OSError, J.JsoncError):
        models = {}
    known = {}                                              # id -> (name, icon), first source wins

    def walk(node):
        if isinstance(node, dict):
            if isinstance(node.get("id"), str) and node.get("displayName"):
                known.setdefault(node["id"], (node["displayName"], node.get("icon", "")))
            for v in node.values():
                walk(v)
        elif isinstance(node, list):
            for v in node:
                walk(v)

    for name, key in (("resources.json", "resources"), ("crafting_recipes.json", "recipes")):
        try:
            walk(game_data(name).get(key, []))
        except (OSError, J.JsoncError):
            pass
    try:
        for r in game_data("equipment_profiles.json").get("profiles", []):
            if r.get("resourceId"):
                known.setdefault(r["resourceId"], (r.get("displayName") or nice(r["resourceId"]), ""))
    except (OSError, J.JsoncError):
        pass
    for iid in models:
        known.setdefault(iid, (nice(iid).capitalize(), ""))
    for iid, (name, icon) in known.items():
        paths = models.get(iid, "")                         # one model, or a list of variants
        paths = [asset(p) for p in (paths if isinstance(paths, list) else [paths]) if isinstance(p, str) and p]
        claimed.update(p.lower() for p in paths)
        model = paths[0] if paths else ""
        rows.append({"id": "item:" + iid, "name": name, "category": "Items",
                     "group": model.split("/")[2] if model.count("/") >= 3 else "no model",
                     "folder": os.path.dirname(model) if model else "Assets/ui/items",
                     "preview": (model_picture(model) if model else "") or picture(asset(icon))})   # the icon is a render of the model (create_item_icons.py); a model id with no item row has its picture in previews/auto

    # build pieces
    try:
        for r in game_data("build_pieces.json").get("buildPieces", []):
            rows.append({"id": "piece:" + r["id"], "name": r.get("displayName") or r["id"], "category": "Build pieces",
                         "group": r.get("tab", ""), "folder": "Assets/models/building",
                         "preview": picture(asset(r.get("icon", "")))})
    except (OSError, J.JsoncError, KeyError):
        pass

    # entities: every animal in the behaviour table (most have no model yet), the scav, the bosses
    bestiary = {}
    bdir = os.path.join(ASSETS, "ui", "bestiary")
    if os.path.isdir(bdir):
        bestiary = {os.path.splitext(f)[0].lower(): "Assets/ui/bestiary/" + f for f in os.listdir(bdir)
                    if os.path.splitext(f)[1].lower() in IMAGE_TYPES}
    try:
        for key in game_data("animal_behaviors.json").get("animals", {}):
            rows.append({"id": "entity:" + key, "name": nice(re.sub(r"(?<=[a-z])(?=[A-Z])", " ", key)).capitalize(),
                         "category": "Entities", "group": "animals", "folder": "Assets/models/entities",
                         "preview": bestiary.get(key.lower(), "")})
    except (OSError, J.JsoncError):
        pass
    rows.append({"id": "entity:scavT1", "name": "Scav T1", "category": "Entities", "group": "scavs",
                 "folder": "Assets/prefabs/entity", "preview": bestiary.get("scavt1", "")})
    try:
        for r in game_data("bosses.json").get("bosses", []):
            rows.append({"id": "entity:boss_" + r["id"], "name": r.get("displayName") or r["id"], "category": "Entities",
                         "group": "bosses", "folder": "Assets/prefabs/entity", "preview": bestiary.get(r["id"].lower(), "")})
    except (OSError, J.JsoncError, KeyError):
        pass

    # models and animation clips on disk
    for folder, _dirs, files in os.walk(os.path.join(ASSETS, "models")):
        rfolder = rel(folder)
        parts = rfolder.split("/")[2:]                      # below Assets/models
        for f in sorted(files):
            stem, ext = os.path.splitext(f)
            ext = ext.lower()
            if ext == ".fbx" and "@" in stem:               # <rig>@<clip>.fbx
                rig, clip = stem.split("@", 1)
                if rig.lower() in HIDDEN_RIGS:
                    continue
                rows.append({"id": "anim:" + rfolder + "/" + stem, "name": f"{rig_name(rig)} {nice(clip).title()}", "category": "Animations",
                             "group": rig, "folder": rfolder, "preview": ""})
            elif ext == ".vmdl":
                path = rfolder + "/" + f
                if path.lower() in claimed:
                    continue
                top = parts[0] if parts else ""
                if top == "environment":
                    category, group = "Environment", "/".join(parts[1:3])
                elif top in ("player", "entities", "entity"):
                    category, group = "Characters", "/".join(parts[:2])
                else:
                    category, group = "Props and structures", "/".join(parts[:2])
                rows.append({"id": "model:" + path, "name": re.sub(r"\bdeer\b", "whitetail", nice(stem)), "category": category, "group": group,
                             "folder": rfolder, "preview": model_picture(path)})
    # biome: the environment folder a row's files sit in; for animals (and their models and clips) the first biome
    # that spawns them. Everything else has none.
    lives_in = {}
    try:
        for biome, block in game_data("biome_population.json").get("biomes", {}).items():
            key = next((b for b, _label in BIOMES if b.lower() == biome.lower()), None)
            for e in block.get("entries", []) if key else []:
                lives_in.setdefault(str(e.get("entityId", "")).lower(), key)
    except (OSError, J.JsoncError, AttributeError):
        pass
    for r in rows:
        m = re.search(r"/environment/([A-Za-z]+)(/|$)", r["folder"])
        biome = m.group(1) if m and m.group(1) in dict(BIOMES) else ""
        if not biome:
            animal = ""
            if r["id"].startswith("entity:"):
                animal = r["id"][7:]
            elif r["category"] == "Animations":
                animal = r["group"]
            elif r["id"].startswith("model:Assets/models/entities/"):
                animal = os.path.splitext(os.path.basename(r["id"]))[0]
            animal = re.sub(r"_v\d+$", "", animal.lower())
            biome = lives_in.get(FILE_ANIMALS.get(animal, animal), "")
        r["biome"] = biome
    _scan["at"], _scan["rows"] = time.time(), rows
    return rows


def board_objects(board, progress):
    """Scanned rows + rows added by hand, each with its stage, notes and picture from the progress file."""
    rows = [dict(r) for r in scan_art()] if board == "art" else []
    seen = {r["id"] for r in rows}
    for oid, m in sorted(progress["manual"].items(), key=lambda kv: kv[1].get("order", 1e9)):   # in the order they were added
        if oid not in seen:
            rows.append({"id": oid, "name": m.get("name", oid), "category": m.get("category", ""),
                         "group": m.get("group", ""), "folder": m.get("folder", ""), "preview": "", "manual": True, "biome": "",
                         "parent": m.get("parent", "") if m.get("parent") in progress["manual"] else ""})
            seen.add(oid)
    for oid, st in progress["objects"].items():           # state left behind by an object the project no longer has
        if oid not in seen:
            rows.append({"id": oid, "name": oid.split(":", 1)[-1].rsplit("/", 1)[-1], "category": "Gone from the project",
                         "group": "", "folder": "", "preview": "", "missing": True, "biome": ""})
    for r in rows:
        st = progress["objects"].get(r["id"], {})
        r["stage"] = st.get("stage", "")
        r["notes"] = st.get("notes", [])
        if is_image(st.get("preview", "")):
            r["preview"] = st["preview"]
    return rows


def state():
    stages = read_json(os.path.join(DATA, "stages.json"), {})
    out = {"me": git_user(), "uncommitted": uncommitted(), "stages": stages, "boards": {},
           "biomes": [{"id": b, "label": label} for b, label in BIOMES]}
    try:
        with open(os.path.join(ASSETS, "data", "build_label.txt"), encoding="utf-8") as f:
            out["build"] = f.read().strip()
    except OSError:
        out["build"] = ""
    for b in BOARDS:
        progress = load_progress(b)
        tasks = load_tasks(b)["tasks"] if b in TASK_BOARDS else []
        for t in tasks:
            t["previewOk"] = is_image(t.get("preview", ""))
        out["boards"][b] = {"tasks": tasks, "objects": board_objects(b, progress)}
    return out


# --- edits ----------------------------------------------------------------------------------------------------------
def find_task(tasks, tid):
    for i, t in enumerate(tasks):
        if t.get("id") == tid:
            return i
    raise Problem("that task is gone (the file changed) - the page has been refreshed")


def note_list(board, target, tasks_doc, progress):
    """The list a note belongs to: an object's (shared with every task linked to it) or a task's own."""
    if target.get("kind") == "object":
        return progress["objects"].setdefault(target["id"], {}).setdefault("notes", [])
    return tasks_doc["tasks"][find_task(tasks_doc["tasks"], target.get("id"))].setdefault("notes", [])


def save_preview(key, data_url):
    m = re.match(r"^data:image/(png|jpeg|gif|webp);base64,(.+)$", data_url or "", re.S)
    if not m:
        raise Problem("that is not a picture (png, jpg, gif or webp)")
    raw = base64.b64decode(m.group(2))
    if len(raw) > 6 * 1024 * 1024:
        raise Problem("picture is over 6 MB - save a smaller one")
    os.makedirs(PREVIEWS, exist_ok=True)
    safe = re.sub(r"[^A-Za-z0-9]+", "_", key).strip("_")[-80:]
    for old in os.listdir(PREVIEWS):                        # one picture per row: the old one goes
        if os.path.splitext(old)[0] == safe:
            os.remove(os.path.join(PREVIEWS, old))
    path = os.path.join(PREVIEWS, safe + "." + m.group(1).replace("jpeg", "jpg"))
    with open(path, "wb") as f:
        f.write(raw)
    return rel(path)


def apply(body):
    board, op = body.get("board"), body.get("op")
    if board not in BOARDS:
        raise Problem("unknown board")
    tasks_doc, progress = load_tasks(board), load_progress(board)
    tasks = tasks_doc["tasks"]
    touched_tasks = touched_progress = False
    if op.startswith("task_") and board not in TASK_BOARDS:
        raise Problem("that side has no task list")

    def add_row(name, parent="", **more):
        oid = "manual:" + new_id()
        progress["manual"][oid] = {"name": name, "parent": parent, **more,
                                   "order": 1 + max((m.get("order", 0) for m in progress["manual"].values()), default=0)}
        return oid

    if op == "task_add":
        t = {"id": new_id(), "added": today(), "status": "To do", "notes": []}
        for k in TASK_FIELDS:
            if body.get(k):
                t[k] = clean_folder(body[k]) if k == "folder" else str(body[k]).strip()
        if not t.get("title"):
            raise Problem("a task needs a title")
        t["todos"] = [{"id": new_id(), "text": line.strip(), "done": False}
                      for line in str(body.get("todo") or "").splitlines() if line.strip()]
        tasks.insert(max(0, min(int(body.get("index", len(tasks))), len(tasks))), t)
        touched_tasks = True
    elif op == "task_update":
        t = tasks[find_task(tasks, body.get("id"))]
        for k in TASK_FIELDS:
            if k in body:
                t[k] = clean_folder(body[k]) if k == "folder" else str(body[k]).strip()
        if not t.get("title"):
            raise Problem("a task needs a title")
        touched_tasks = True
    elif op == "task_delete":
        tasks.pop(find_task(tasks, body.get("id")))
        touched_tasks = True
    elif op == "task_move":
        t = tasks.pop(find_task(tasks, body.get("id")))
        tasks.insert(max(0, min(int(body.get("index", 0)), len(tasks))), t)
        touched_tasks = True
    elif op == "task_preview":
        t = tasks[find_task(tasks, body.get("id"))]
        t["preview"] = save_preview("task_" + t["id"], body.get("image"))
        touched_tasks = True
    elif op in ("todo_add", "todo_update", "todo_delete"):     # the bullets of one row of a task list
        t = tasks[find_task(tasks, body.get("id"))]
        todos = t.setdefault("todos", [])
        if op == "todo_add":
            for line in str(body.get("text") or "").splitlines():
                if line.strip():
                    todos.append({"id": new_id(), "text": line.strip().lstrip("-*\u2022").strip(), "done": False})
        else:
            hit = [x for x in todos if x.get("id") == body.get("todoId")]
            if not hit:
                raise Problem("that task is gone - the page has been refreshed")
            if op == "todo_delete":
                todos.remove(hit[0])
            else:
                if "done" in body:
                    hit[0]["done"] = bool(body["done"])
                if str(body.get("text") or "").strip():
                    hit[0]["text"] = body["text"].strip()
        touched_tasks = True
    elif op == "obj_stage":
        allowed = [s["name"] for s in read_json(os.path.join(DATA, "stages.json"), {}).get(board, [])]
        if body.get("stage") and body["stage"] not in allowed:
            raise Problem("unknown stage")
        for oid in body.get("ids", []):
            st = progress["objects"].setdefault(oid, {})
            st["stage"] = body.get("stage", "")
        touched_progress = True
    elif op == "obj_preview":
        progress["objects"].setdefault(body["id"], {})["preview"] = save_preview(body["id"], body.get("image"))
        touched_progress = True
    elif op == "obj_add":
        name = (body.get("name") or "").strip()
        if not name:
            raise Problem("a row needs a name")
        parent = body.get("parent") or ""
        if parent and parent not in progress["manual"]:
            raise Problem("the row to add under is gone - the page has been refreshed")
        add_row(name, parent, category=(body.get("category") or "").strip() or "Other",
                group=(body.get("group") or "").strip(), folder=clean_folder(body.get("folder")))
        touched_progress = True
    elif op == "obj_add_many":
        # a pasted outline: one row per line, nested by indentation or written as "Fishing > Design > Upgrades".
        # A row that is already there (same name under the same parent) is reused, so pasting twice adds nothing.
        root = body.get("parent") or ""
        by_key = {(m.get("parent", ""), m.get("name", "").lower()): oid for oid, m in progress["manual"].items()}

        def get(name, parent):
            key = (parent, name.lower())
            if key not in by_key:
                by_key[key] = add_row(name, parent, category="Other", group="", folder="")
            return by_key[key]

        stack = []                                           # (indent, id) of the open ancestors
        for line in (body.get("text") or "").replace("\t", "    ").splitlines():
            text = line.strip().lstrip("-*\u2022").strip()
            if not text:
                continue
            indent = len(line) - len(line.lstrip())
            while stack and stack[-1][0] >= indent:
                stack.pop()
            parent = stack[-1][1] if stack else root
            for part in [p.strip() for p in text.split(">") if p.strip()]:
                parent = get(part, parent)
            stack.append((indent, parent))
        touched_progress = True
    elif op == "obj_edit":                                   # rows added by hand only
        m = progress["manual"].get(body.get("id"))
        if m is None:
            raise Problem("only rows added by hand can be renamed")
        for k in ("name", "category", "group"):
            if k in body:
                m[k] = str(body[k]).strip()
        if "folder" in body:
            m["folder"] = clean_folder(body["folder"])
        touched_progress = True
    elif op == "obj_delete":                                 # a hand-added row with everything under it, or state of an object that is gone
        gone = {body.get("id")}
        while True:
            more = {oid for oid, m in progress["manual"].items() if m.get("parent") in gone} - gone
            if not more:
                break
            gone |= more
        for oid in gone:
            progress["manual"].pop(oid, None)
            progress["objects"].pop(oid, None)
        touched_progress = True
    elif op in ("note_add", "note_update", "note_delete"):
        target = body.get("target") or {}
        notes = note_list(board, target, tasks_doc, progress)
        if op == "note_add":
            text = (body.get("text") or "").strip()
            if not text:
                raise Problem("the note is empty")
            notes.append({"id": new_id(), "by": (body.get("by") or "").strip() or "?", "date": today(), "text": text, "done": False})
        else:
            hit = [n for n in notes if n.get("id") == body.get("noteId")]
            if not hit:
                raise Problem("that note is gone - the page has been refreshed")
            if op == "note_delete":
                notes.remove(hit[0])
            else:
                if "done" in body:
                    hit[0]["done"] = bool(body["done"])
                if "text" in body and body["text"].strip():
                    hit[0]["text"] = body["text"].strip()
        touched_tasks = target.get("kind") != "object"
        touched_progress = not touched_tasks
    else:
        raise Problem(f"unknown action '{op}'")

    if touched_tasks:
        write_json(tasks_path(board), tasks_doc)
    if touched_progress:
        # rows with nothing set are not kept: the file holds only what somebody decided
        progress["objects"] = {k: v for k, v in progress["objects"].items()
                               if v.get("stage") or v.get("notes") or v.get("preview")}
        write_json(progress_path(board), progress)


def open_folder(path):
    full = inside_repo(path)
    if os.path.isfile(full):
        full = os.path.dirname(full)
    if not os.path.isdir(full):
        raise Problem(f"no such folder: {path}")
    if sys.platform == "win32":
        os.startfile(full)  # noqa: S606  (a folder inside the project, opened in Explorer)
    else:
        subprocess.Popen(["open" if sys.platform == "darwin" else "xdg-open", full])


# --- HTTP -----------------------------------------------------------------------------------------------------------
class Handler(BaseHTTPRequestHandler):
    def log_message(self, fmt, *args):
        pass

    def send_bytes(self, data, ctype, status=200, cache=False):
        self.send_response(status)
        self.send_header("Content-Type", ctype)
        self.send_header("Content-Length", str(len(data)))
        self.send_header("Cache-Control", "max-age=60" if cache else "no-store")
        self.end_headers()
        self.wfile.write(data)

    def send_json(self, obj, status=200):
        self.send_bytes(json.dumps(obj, ensure_ascii=False).encode("utf-8"), "application/json; charset=utf-8", status)

    def do_GET(self):
        url = urlparse(self.path)
        static = {"/": ("index.html", "text/html; charset=utf-8"), "/app.js": ("app.js", "text/javascript; charset=utf-8"),
                  "/style.css": ("style.css", "text/css; charset=utf-8")}
        try:
            if url.path in static:
                name, ctype = static[url.path]
                with open(os.path.join(WEB, name), "rb") as f:
                    self.send_bytes(f.read(), ctype)
            elif url.path == "/api/state":
                with LOCK:
                    self.send_json(state())
            elif url.path == "/file":                        # a picture inside the project
                path = parse_qs(url.query).get("path", [""])[0]
                full = inside_repo(path)
                ext = os.path.splitext(full)[1].lower()
                if ext not in IMAGE_TYPES or not os.path.isfile(full):
                    self.send_bytes(b"not found", "text/plain", 404)
                else:
                    with open(full, "rb") as f:
                        self.send_bytes(f.read(), IMAGE_TYPES[ext], cache=True)
            else:
                self.send_bytes(b"not found", "text/plain", 404)
        except Problem as e:
            self.send_json({"error": str(e)}, 400)

    def do_POST(self):
        if self.headers.get("X-Task-List") != "1":            # other web pages cannot send this header here
            self.send_json({"error": "bad request"}, 403)
            return
        try:
            body = json.loads(self.rfile.read(int(self.headers.get("Content-Length", "0"))) or b"{}")
            if self.path == "/api/quit":                     # a newer copy was started: make room for it
                self.send_json({"ok": True})
                print("A newer TaskList was started - this one is closing.")
                Handler.quit()
                return
            with LOCK:
                if self.path == "/api/open":
                    open_folder(body.get("path", ""))
                    self.send_json({"ok": True})
                    return
                if self.path != "/api/op":
                    raise Problem("unknown address")
                error = None
                try:
                    apply(body)
                except Problem as e:
                    error = str(e)
                out = state()
                if error:
                    out["error"] = error
                self.send_json(out)
        except (Problem, KeyError, TypeError, ValueError) as e:
            self.send_json({"error": str(e) or type(e).__name__}, 400)


class Server(ThreadingHTTPServer):
    """One task list per port. The stock server sets SO_REUSEADDR, which on Windows lets a second copy listen on the
    same port beside the first: the page then talks to whichever answers, and an old copy keeps running old code."""
    allow_reuse_address = False
    daemon_threads = True

    def server_bind(self):
        if hasattr(socket, "SO_EXCLUSIVEADDRUSE"):
            self.socket.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
        super().server_bind()


def ask_running_copy_to_quit(port):
    try:
        req = urllib.request.Request(f"http://127.0.0.1:{port}/api/quit", data=b"{}", method="POST",
                                     headers={"X-Task-List": "1", "Content-Type": "application/json"})
        urllib.request.urlopen(req, timeout=2).read()
    except (OSError, ValueError):
        pass


def main():
    ap = argparse.ArgumentParser(description="The project's task list page.")
    ap.add_argument("--port", type=int, default=8770)
    ap.add_argument("--no-browser", action="store_true")
    args = ap.parse_args()
    url = f"http://127.0.0.1:{args.port}/"
    server = None
    for attempt in range(12):                                # a copy already running is replaced, so this one has the newest code
        try:
            server = Server(("127.0.0.1", args.port), Handler)
            break
        except OSError:
            ask_running_copy_to_quit(args.port)
            time.sleep(0.3)
    if server is None:
        print(f"Port {args.port} is held by another program that will not close.\n"
              f"If an older TaskList window is open, close it and start TaskList again.")
        return 1
    print(f"Task list: {url}\nFiles:     {rel(DATA)}\nClose this window (or Ctrl+C) to stop.")
    if not args.no_browser:
        threading.Timer(0.4, lambda: webbrowser.open(url)).start()
    Handler.quit = lambda: threading.Thread(target=server.shutdown, daemon=True).start()

    # The page's files are read fresh on every load but this program is not: when its own code changes (a pull, an
    # edit) it starts itself again, so the page never talks to an older server that drops what it does not know.
    me, started = os.path.abspath(__file__), os.path.getmtime(os.path.abspath(__file__))
    changed = threading.Event()

    def watch():
        while not changed.is_set():
            time.sleep(2)
            try:
                if os.path.getmtime(me) != started:
                    time.sleep(1)                            # let the writer finish
                    changed.set()
                    server.shutdown()
            except OSError:
                pass

    threading.Thread(target=watch, daemon=True).start()
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    server.server_close()
    if changed.is_set():
        print("The task list code changed - starting again with the new code.")
        return subprocess.call([sys.executable, me, "--port", str(args.port), "--no-browser"])
    return 0


if __name__ == "__main__":
    sys.exit(main())
