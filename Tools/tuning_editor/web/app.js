// Tuning editor page. Talks to server.py: GET /api/meta, /api/file, /api/mtimes, /api/history; POST /api/edit.
"use strict";

const S = {
  meta: null, group: null, file: null, tree: null, mtime: 0,
  drawerPath: null, editing: false, transposed: new Set(), flash: null,
};
const $ = (sel) => document.querySelector(sel);
const esc = (s) => String(s ?? "").replace(/[&<>"]/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" }[c]));
const NAME_KEYS = ["displayName", "name", "id", "classId", "resourceId", "pieceId", "biome", "tier", "itemId", "input"];

async function api(url, body) {
  if (body) S.lastSave = Date.now();
  const res = await fetch(url, body ? { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(body) } : {});
  const json = await res.json();
  if (!res.ok || json.error) throw new Error(json.error || res.statusText);
  return json;
}

function toast(msg, bad) {
  const el = document.createElement("div");
  el.className = "toast" + (bad ? " bad" : "");
  el.textContent = msg;
  $("#toasts").append(el);
  setTimeout(() => el.remove(), bad ? 7000 : 3000);
}

// ---------------------------------------------------------------- tree helpers (server tree: {t:o|a|n|s|b|n, ...})
function isScalar(n) { return n && n.t !== "o" && n.t !== "a"; }
function members(n) { return n.t === "o" ? n.m.map(([k, v, c]) => ({ key: k, node: v, note: c })) : n.i.map((v, i) => ({ key: i, node: v, note: v.c })); }
function child(n, key) { if (n.t === "o") { const m = n.m.find((x) => x[0] === key); return m && m[1]; } return n.i[key]; }
function at(path) { let n = S.tree; for (const k of path) { n = n && child(n, k); } return n; }
// the server sends the kind's initial: number and null are both "n" (null has v === null)
function scalarKind(n) { if (n.t === "s") return "s"; if (n.t === "b") return "b"; if (n.v === null) return "z"; return "n"; }

function rowName(node, fallback) {
  if (node && node.t === "o") for (const k of NAME_KEYS) { const c = child(node, k); if (c && c.t === "s" && c.v) return c.v; }
  return String(fallback);
}

function isTable(n) {
  if (!n || (n.t !== "o" && n.t !== "a")) return false;
  const rows = members(n);
  const objs = rows.filter((r) => r.node.t === "o");
  if (n.t === "a") return objs.length >= 1 && objs.length >= rows.length * 0.6;
  if (objs.length < 2 || objs.length < rows.length * 0.6) return false;
  const count = new Map();
  for (const r of objs) for (const [k] of r.node.m) count.set(k, (count.get(k) || 0) + 1);
  const shared = [...count.values()].filter((c) => c >= Math.max(2, objs.length / 2)).length;
  return shared >= 1 && shared >= count.size * 0.25;
}

function summary(n) {
  if (n.t === "a") {
    if (!n.i.length) return "[ ]";
    if (n.i.every(isScalar)) { const s = n.i.map((x) => (x.t === "s" ? x.v : JSON.stringify(x.v))).join(", "); return s.length > 40 ? s.slice(0, 38) + "…" : s; }
    return `${n.i.length} row${n.i.length > 1 ? "s" : ""}: ${n.i.slice(0, 2).map((x, i) => rowName(x, "#" + i)).join(", ")}${n.i.length > 2 ? "…" : ""}`;
  }
  return `{ ${n.m.length} fields }`;
}

function fmt(n) {
  if (n.t === "s") return esc(n.v);
  if (n.v === null) return "null";
  return esc(String(n.v));
}

// ---------------------------------------------------------------- navigation
async function loadMeta() {
  S.meta = await api("/api/meta");
  $("#build").textContent = S.meta.build ? "· build " + S.meta.build : "";
  const known = new Set(S.meta.tabs.flatMap((g) => g.files.map((f) => f.file)));
  const extra = S.meta.files.filter((f) => !known.has(f));
  if (extra.length) S.meta.tabs.push({ id: "other", title: "Other", files: extra.map((f) => ({ file: f, about: "" })) });
  for (const g of S.meta.tabs) g.files = g.files.filter((f) => S.meta.files.includes(f.file));
  S.meta.tabs.push({ id: "history", title: "History", files: [] });
}

function renderNav() {
  $("#groups").innerHTML = S.meta.tabs.map((g) => `<button data-g="${g.id}" class="${g.id === S.group ? "on" : ""}">${esc(g.title)}</button>`).join("");
  const g = S.meta.tabs.find((x) => x.id === S.group);
  $("#files").innerHTML = (g?.files || []).map((f) => `<button data-f="${f.file}" class="${f.file === S.file ? "on" : ""}">${esc(f.file.replace(/\.json$/, "").replace(/_/g, " "))}</button>`).join("");
  $("#files").hidden = !g || !g.files.length;
}

async function go(group, file, keepScroll) {
  S.group = group;
  const g = S.meta.tabs.find((x) => x.id === group);
  S.file = group === "history" ? null : file || g.files[0]?.file || null;
  location.hash = group + (S.file ? "/" + S.file : "");
  renderNav();
  closeDrawer();
  if (group === "history") return renderHistory();
  await loadFile(keepScroll);
}

async function loadFile(keepScroll) {
  const y = window.scrollY;
  const res = await api("/api/file?name=" + encodeURIComponent(S.file));
  S.tree = res.tree; S.mtime = res.mtime;
  await renderFile();
  if (keepScroll) window.scrollTo(0, y);
  if (S.drawerPath) openDrawer(S.drawerPath);
}

// ---------------------------------------------------------------- rendering a file
async function renderFile() {
  const g = S.meta.tabs.find((x) => x.id === S.group);
  const info = g.files.find((f) => f.file === S.file) || {};
  const sys = S.meta.systems[S.file] || {};
  let html = `<h2>${esc(S.file)}</h2>`;
  if (info.about) html += `<p class="about">${esc(info.about)}</p>`;
  if (sys.loader?.length) {
    html += `<p class="system">Loaded by <code>${sys.classes.map(esc).join(", ") || "?"}</code> (${sys.loader.map(esc).join(", ")})`;
    if (sys.usedBy?.length) html += ` · used by <code>${sys.usedBy.map((p) => esc(p.split("/").pop().replace(/\.cs$/, ""))).join(", ")}</code>`;
    html += `</p>`;
  }
  html += `<p class="system">Saves go straight into Assets/data/${esc(S.file)}. A running game re-reads it within 2 s and on every play start; things already spawned keep the old value until they respawn.</p>`;
  if (S.tree.c) html += noteBlock(S.tree.c);
  html += renderNode(S.tree, [], 0);
  html += `<h3>Recent changes to this file</h3><div id="filehist" class="muted">…</div>`;
  $("#main").innerHTML = html;
  applyFilter();
  flashSaved();
  const h = await api(`/api/history?file=${encodeURIComponent(S.file)}&limit=15`);
  $("#filehist").innerHTML = h.rows.length ? historyTable(h.rows) : "No edits through this page yet.";
}

function noteBlock(text) {
  if (!text) return "";
  const lines = text.split("\n");
  if (lines.length <= 3 && text.length < 360) return `<div class="note">${esc(text)}</div>`;
  return `<details class="note"><summary>${esc(lines[0].slice(0, 140))}…</summary>${esc(lines.slice(0).join("\n"))}</details>`;
}

// ---------------------------------------------------------------- pictures: item icons + bestiary
const ID_KEYS = ["id", "resourceId", "itemId", "input", "output", "outputId", "classId"];
function imgUrl(rel) { return "/asset/" + rel.split("/").map(encodeURIComponent).join("/"); }

// The picture for a row: an entity picture (fox, scavT1 ...) by its key / id, else an item icon by its icon field or id.
function rowPicture(node, key) {
  const pics = S.meta.pictures || {};
  const names = [key];
  if (node && node.t === "o") for (const k of ID_KEYS) { const c = child(node, k); if (c && c.t === "s") names.push(c.v); }
  for (const nm of names) {
    if (typeof nm !== "string" || !nm) continue;
    const low = nm.toLowerCase();
    if (pics[low]) return { src: pics[low], big: true };
    const base = low.replace(/t\d+$/, "");   // entity_perception's whitetailT1 -> whitetail
    if (pics[base]) return { src: pics[base], big: true };
  }
  if (node && node.t === "o") {
    const own = child(node, "icon");
    if (own && own.t === "s" && own.v && Object.values(S.meta.icons || {}).includes(own.v)) return { src: own.v };
  }
  for (const nm of names) if (typeof nm === "string" && S.meta.icons?.[nm]) return { src: S.meta.icons[nm] };
  return null;
}

function pictureHtml(pic) {
  if (!pic) return "";
  return `<img class="${pic.big ? "pic" : "icon"}" src="${esc(imgUrl(pic.src))}" alt="" loading="lazy" onerror="this.remove()">`;
}

// A file whose tabs.json entry says "cards": ["classes"] shows each row of that table as its own chart, side by side.
function cardKeys() {
  const g = S.meta.tabs.find((x) => x.id === S.group);
  return (g?.files.find((f) => f.file === S.file)?.cards) || [];
}

function renderCards(n, path) {
  const rows = members(n).filter((r) => r.node.t === "o");
  const cols = [];
  const colNote = {};
  for (const r of rows) for (const [k, , c] of r.node.m) { if (!cols.includes(k)) cols.push(k); if (c && !colNote[k]) colNote[k] = c; }
  let html = `<div class="cards">`;
  for (const r of rows) {
    const p = path.concat([r.key]);
    const name = rowName(r.node, "#" + r.key);
    const cls = child(r.node, "classId");
    const weapons = (cls && S.meta.weapons?.[cls.v]) || [];
    const wl = weapons.map(([id, nm]) => S.meta.icons?.[id]
      ? `<img class="icon" src="${esc(imgUrl(S.meta.icons[id]))}" title="${esc(nm)}" alt="" loading="lazy" onerror="this.remove()">`
      : `<span class="wname">${esc(nm)}</span>`).join("");
    html += `<div class="card"><div class="card-head">${pictureHtml(rowPicture(r.node, r.key))}<span>${esc(name)}</span></div>`;
    // every card gets the same strip height so the fields below line up across cards
    html += `<div class="card-weapons" title="Weapons of this class (equipment_profiles.json weaponClass)">${wl || `<span class="wname">no weapons use this class</span>`}</div>`;
    html += `<table data-table="${esc(JSON.stringify(p))}"><tbody>`;
    for (const k of cols) {
      html += `<tr data-label="${esc(k)}"><th class="rowhead" title="${esc(colNote[k] || "")}">${esc(k)}</th>${cellHtml(child(r.node, k), p.concat([k]), null, k)}</tr>`;
    }
    html += `</tbody></table></div>`;
  }
  return html + `</div>`;
}

function renderNode(n, path, depth) {
  if (path.length === 1 && cardKeys().includes(path[0]) && isTable(n)) return renderCards(n, path);
  if (isTable(n)) return renderTable(n, path);
  if (n.t === "a") return renderList(n, path);
  // object: plain fields as one key/value grid, then each group under its own heading
  const rows = members(n);
  const plain = rows.filter((r) => isScalar(r.node) || (r.node.t === "a" && r.node.i.every(isScalar) && r.node.i.length <= 6));
  const groups = rows.filter((r) => !plain.includes(r));
  let html = "";
  if (plain.length) html += renderKeyValues(plain, path);
  for (const r of groups) {
    const p = path.concat([r.key]);
    const H = depth === 0 ? "h3" : "h4";
    html += `<${H} class="pichead">${pictureHtml(rowPicture(r.node, r.key))}<span>${esc(r.key)}</span></${H}>${noteBlock(r.note)}`;
    html += depth < 4 ? renderNode(r.node, p, depth + 1) : cellHtml(r.node, p, null);
  }
  return html;
}

function renderKeyValues(rows, path) {
  let html = `<div class="tablewrap"><table class="kv" data-table="${esc(JSON.stringify(path))}"><thead><tr><th class="rowhead">field</th><th>value</th><th>note</th></tr></thead><tbody>`;
  for (const r of rows) {
    const p = path.concat([r.key]);
    if (r.node.t === "a") {
      html += `<tr data-label="${esc(r.key)}"><th class="rowhead">${esc(r.key)}</th><td class="c" data-open="${esc(JSON.stringify(p))}">${esc(summary(r.node))}</td><td class="knote">${esc(r.note)}</td></tr>`;
    } else {
      html += `<tr data-label="${esc(r.key)}"><th class="rowhead"><span class="rh">${pictureHtml(rowPicture(r.node, r.key))}<span>${esc(r.key)}</span></span></th>${cellHtml(r.node, p, null)}<td class="knote">${esc(r.note)}</td></tr>`;
    }
  }
  return html + `</tbody></table></div>`;
}

function renderList(n, path) {
  if (!n.i.length) return `<p class="muted">(empty list)</p>`;
  let html = `<div class="tablewrap"><table data-table="${esc(JSON.stringify(path))}"><tbody>`;
  n.i.forEach((x, i) => {
    const p = path.concat([i]);
    html += `<tr data-label="${i}"><th class="rowhead">${i}${rowTools(p)}</th>${cellHtml(x, p, null)}</tr>`;
  });
  return html + `</tbody></table></div>`;
}

function rowTools(p) {
  return `<span class="rowtools"><button data-dup="${esc(JSON.stringify(p))}" title="Duplicate this row (the copy goes right below it)">⧉</button> <button data-del="${esc(JSON.stringify(p))}" title="Delete this row">✕</button></span>`;
}

function renderTable(n, path) {
  const rows = members(n).filter((r) => r.node.t === "o");
  const cols = [];
  const colNote = {};
  const colKinds = {};
  const colExample = {};
  for (const r of rows) for (const [k, v, c] of r.node.m) {
    if (!cols.includes(k)) cols.push(k);
    if (!isScalar(v) && !colExample[k]) colExample[k] = v;
    if (c && !colNote[k]) colNote[k] = c;
    const kd = isScalar(v) ? scalarKind(v) : "c";
    (colKinds[k] ||= {})[kd] = (colKinds[k][kd] || 0) + 1;
  }
  const colKind = Object.fromEntries(cols.map((k) => [k, Object.entries(colKinds[k]).sort((a, b) => b[1] - a[1])[0][0]]));
  const id = JSON.stringify(path);
  const tr = S.transposed.has(S.file + id);
  const isArr = n.t === "a";
  const label = (r) => (isArr ? rowName(r.node, "#" + r.key) : String(r.key));
  // rows without a picture get an empty slot of the same width when others in the table have one, so names line up
  const pics = new Map(rows.map((r) => [r.key, rowPicture(r.node, r.key)]));
  const slot = [...pics.values()].some((x) => x?.big) ? "pic" : [...pics.values()].some(Boolean) ? "icon" : null;
  const picCell = (r) => pictureHtml(pics.get(r.key)) || (slot ? `<span class="slot-${slot}"></span>` : "");
  let html = `<div class="tabletools">${rows.length} rows × ${cols.length} columns <button class="btn" data-transpose="${esc(id)}">${tr ? "rows ↔ columns (back)" : "rows ↔ columns"}</button></div>`;
  html += `<div class="tablewrap"><table data-table="${esc(id)}" data-cols="${esc(JSON.stringify(cols))}">`;
  if (!tr) {
    html += `<thead><tr><th class="rowhead">${isArr ? "row" : "key"}</th>${cols.map((k) => `<th data-col="${esc(k)}" title="${esc(colNote[k] || "")}">${esc(k)}</th>`).join("")}</tr></thead><tbody>`;
    for (const r of rows) {
      const p = path.concat([r.key]);
      html += `<tr data-label="${esc(label(r))}"><th class="rowhead" title="${esc(r.note || "")}"><span class="rh">${picCell(r)}<span>${esc(label(r))}</span>${isArr ? rowTools(p) : ""}</span></th>`;
      for (const k of cols) html += cellHtml(child(r.node, k), p.concat([k]), colKind[k], k, colExample[k]);
      html += `</tr>`;
    }
  } else {
    html += `<thead><tr><th class="rowhead">field</th>${rows.map((r) => `<th class="colpic" title="${esc(r.note || "")}">${pictureHtml(pics.get(r.key))}<div>${esc(label(r))}</div></th>`).join("")}</tr></thead><tbody>`;
    for (const k of cols) {
      html += `<tr data-label="${esc(k)}" data-col="${esc(k)}"><th class="rowhead" title="${esc(colNote[k] || "")}">${esc(k)}</th>`;
      for (const r of rows) html += cellHtml(child(r.node, k), path.concat([r.key, k]), colKind[k], k, colExample[k]);
      html += `</tr>`;
    }
  }
  return html + `</tbody></table></div>`;
}

function plain(n) {
  if (n.t === "o") return Object.fromEntries(n.m.map(([k, v]) => [k, plain(v)]));
  if (n.t === "a") return n.i.map(plain);
  return n.v;
}

// A missing group cell (an animal with no loot list): adding starts it from another row's first entry.
const TEMPLATES = new Map();
function groupTemplate(example) {
  if (example.t === "a") return example.i.length && example.i[0].t === "o" ? [plain(example.i[0])] : [];
  return plain(example);
}

function cellHtml(node, path, colKind, col, example) {
  const p = esc(JSON.stringify(path));
  const c = col !== undefined ? ` data-c="${esc(col)}"` : "";
  if (!node && colKind === "c" && example) {
    TEMPLATES.set(JSON.stringify(path), groupTemplate(example));
    return `<td class="missing" data-addgroup="${p}"${c} title="Add ${esc(col)} here (starts as a copy of another row's first entry)"></td>`;
  }
  if (!node) return colKind && colKind !== "c" && colKind !== "z" ? `<td class="missing" data-add="${p}" data-kind="${colKind}"${c}></td>` : `<td class="z"${c}></td>`;
  if (!isScalar(node)) return `<td class="c" data-open="${p}"${c}>${esc(summary(node))}</td>`;
  const k = scalarKind(node);
  const icon = k === "s" && S.meta.icons?.[node.v] ? `<img class="mini" src="${esc(imgUrl(S.meta.icons[node.v]))}" alt="" loading="lazy" onerror="this.remove()">` : "";
  return `<td class="${k}" data-path="${p}"${c}>${icon}${fmt(node)}</td>`;
}

// ---------------------------------------------------------------- filter
function applyFilter() {
  const q = $("#filter").value.trim().toLowerCase();
  for (const table of document.querySelectorAll("#main table[data-table]")) {
    const heads = [...table.querySelectorAll("thead th[data-col]")];
    const colHit = q && heads.some((h) => h.dataset.col.toLowerCase().includes(q));
    const transposedColHit = q && [...table.querySelectorAll("tbody tr[data-col]")].some((tr) => tr.dataset.col.toLowerCase().includes(q));
    if (colHit) {
      const keep = new Set(heads.filter((h) => h.dataset.col.toLowerCase().includes(q)).map((h) => h.dataset.col));
      table.querySelectorAll("[data-col], [data-c]").forEach((el) => { if (el.tagName !== "TR") el.hidden = !keep.has(el.dataset.col ?? el.dataset.c); });
      table.querySelectorAll("tbody tr").forEach((tr) => (tr.hidden = false));
    } else if (transposedColHit) {
      table.querySelectorAll("tbody tr").forEach((tr) => (tr.hidden = !tr.dataset.col.toLowerCase().includes(q)));
    } else {
      table.querySelectorAll("[data-col], [data-c]").forEach((el) => { if (el.tagName !== "TR") el.hidden = false; });
      table.querySelectorAll("tbody tr").forEach((tr) => {
        tr.hidden = !!q && !tr.textContent.toLowerCase().includes(q);
      });
    }
  }
}

// ---------------------------------------------------------------- editing
function beginEdit(td) {
  if (td.classList.contains("editing")) return;
  const adding = td.dataset.add !== undefined;
  const path = JSON.parse(adding ? td.dataset.add : td.dataset.path);
  const node = adding ? null : at(path);
  const k = adding ? td.dataset.kind : scalarKind(node);
  S.editing = true;
  const before = td.innerHTML;
  td.classList.add("editing");
  let input;
  if (k === "b") {
    input = document.createElement("select");
    input.innerHTML = `<option>true</option><option>false</option>`;
    input.value = adding ? "false" : String(node.v);
  } else {
    input = document.createElement("input");
    input.value = adding ? "" : node.v === null ? "" : String(node.v);
    if (k === "s") {
      const opts = columnValues(td);
      if (opts.length && opts.length <= 12) {
        const dl = document.createElement("datalist");
        dl.id = "dl" + Math.random().toString(36).slice(2);
        dl.innerHTML = opts.map((o) => `<option value="${esc(o)}">`).join("");
        td.append(dl);
        input.setAttribute("list", dl.id);
      }
    }
  }
  td.innerHTML = "";
  td.append(input);
  input.focus();
  if (input.select) input.select();
  let done = false;
  const finish = async (commit, move) => {
    if (done) return;
    done = true;
    S.editing = false;
    if (!commit || (!adding && input.value === (node.v === null ? "" : String(node.v)))) {
      td.classList.remove("editing");
      td.innerHTML = before;
      if (move) moveFrom(td, move);
      return;
    }
    const raw = input.value;
    const value = k === "b" ? raw === "true" : k === "n" ? raw.trim() : raw;
    const note = $("#note").value;
    try {
      let res;
      if (adding) {
        const key = path[path.length - 1];
        const val = k === "n" ? Number(raw) : value;
        if (k === "n" && (raw.trim() === "" || !isFinite(val))) throw new Error(`'${raw}' is not a number`);
        res = await api("/api/edit", { file: S.file, op: "add", path: path.slice(0, -1), key, value: val, note });
      } else {
        res = await api("/api/edit", { file: S.file, op: "set", path, value, expected: node.v, note });
      }
      if (res.entry) {
        const e = res.entry;
        toast(`Saved ${e.row ? e.row + " · " : ""}${e.where}: ${JSON.stringify(e.old)} → ${JSON.stringify(e.new)}${e.csv ? "  (combat_timings.csv updated)" : ""}`);
      }
      S.flash = { path: JSON.stringify(path), move };
      await loadFile(true);
    } catch (err) {
      toast(err.message, true);
      await loadFile(true);
    }
  };
  input.addEventListener("keydown", (ev) => {
    if (ev.key === "Enter") { ev.preventDefault(); finish(true, ev.shiftKey ? "up" : "down"); }
    else if (ev.key === "Escape") { ev.preventDefault(); finish(false); }
    else if (ev.key === "Tab") { ev.preventDefault(); finish(true, ev.shiftKey ? "left" : "right"); }
  });
  input.addEventListener("blur", () => finish(true));
  if (k === "b") input.addEventListener("change", () => finish(true));
}

function columnValues(td) {
  const tr = td.parentElement;
  const idx = [...tr.children].indexOf(td);
  const table = td.closest("table");
  const vals = new Set();
  for (const row of table.querySelectorAll("tbody tr")) {
    const cell = row.children[idx];
    if (cell && cell.classList.contains("s")) vals.add(cell.textContent);
  }
  return [...vals].filter(Boolean).sort();
}

function moveFrom(td, dir) {
  const tr = td.parentElement;
  const idx = [...tr.children].indexOf(td);
  let target = null;
  if (dir === "right") target = td.nextElementSibling;
  if (dir === "left") target = td.previousElementSibling;
  if (dir === "down") target = tr.nextElementSibling?.children[idx];
  if (dir === "up") target = tr.previousElementSibling?.children[idx];
  if (target && (target.dataset.path || target.dataset.add !== undefined)) beginEdit(target);
}

function flashSaved() {
  if (!S.flash) return;
  const { path, move } = S.flash;
  S.flash = null;
  const root = S.drawerPath ? $("#drawer-body") : $("#main");
  const td = [...root.querySelectorAll("td[data-path]")].find((x) => x.dataset.path === path);
  if (!td) return;
  td.classList.add("saved");
  if (move) moveFrom(td, move);
}

async function rowOp(op, path) {
  const n = at(path);
  const name = rowName(n, "#" + path[path.length - 1]);
  if (op === "delete" && !confirm(`Delete row "${name}" from ${S.file}? (It is kept in the history line, but only a set can be reverted from the History tab.)`)) return;
  try {
    const res = await api("/api/edit", { file: S.file, op, path, note: $("#note").value });
    toast(`${op === "delete" ? "Deleted" : "Duplicated"} ${name} (${res.entry.where})`);
    await loadFile(true);
  } catch (err) { toast(err.message, true); }
}

async function addGroup(path) {
  const value = TEMPLATES.get(JSON.stringify(path));
  const key = path[path.length - 1];
  const owner = rowName(at(path.slice(0, -1)), path[path.length - 2]);
  if (value === undefined || !confirm(`Add "${key}" to ${owner}? It starts as ${JSON.stringify(value)} - edit it in the panel that opens.`)) return;
  try {
    await api("/api/edit", { file: S.file, op: "add", path: path.slice(0, -1), key, value, note: $("#note").value });
    toast(`Added ${key} to ${owner}`);
    S.drawerPath = path;
    await loadFile(true);
  } catch (err) { toast(err.message, true); }
}

// ---------------------------------------------------------------- drawer (nested groups)
function openDrawer(path) {
  const n = at(path);
  if (!n) return closeDrawer();
  S.drawerPath = path;
  $("#drawer").hidden = false;
  const owner = path.length > 1 ? rowName(at(path.slice(0, -1)), "") : "";
  $("#drawer-title").textContent = `${S.file.replace(/\.json$/, "")} › ${path.join(" › ")}${owner && !path.includes(owner) ? `  (${owner})` : ""}`;
  $("#drawer-body").innerHTML = renderNode(n, path, 1);
  applyFilter();
  flashSaved();
}
function closeDrawer() { S.drawerPath = null; $("#drawer").hidden = true; }

// ---------------------------------------------------------------- history
function historyTable(rows) {
  const v = (x) => (x === undefined || x === null ? "" : esc(typeof x === "string" ? x : JSON.stringify(x)));
  let html = `<div class="tablewrap"><table class="hist"><thead><tr><th>#</th><th>when</th><th>file</th><th>row</th><th>value</th><th>old</th><th>new</th><th>note</th><th>build</th><th></th></tr></thead><tbody>`;
  for (const r of rows) {
    const canRevert = r.op === "set";
    html += `<tr><td>${r.seq}</td><td>${esc((r.time || "").replace("T", " "))}</td><td>${esc(r.file)}</td><td>${esc(r.row || "")}</td><td>${esc(r.op === "set" ? r.where : r.op + " " + r.where)}</td>`
      + `<td class="val old">${v(r.old)}</td><td class="val new">${v(r.new)}</td><td>${esc(r.note || "")}${r.revertOf ? ` <span class="muted">(reverts #${r.revertOf})</span>` : ""}${r.csv ? ` <span class="muted">csv: ${esc(r.csv.join(", "))}</span>` : ""}</td><td>${esc(r.build || "")}</td>`
      + `<td>${canRevert ? `<button class="btn" data-revert="${r.seq}">revert</button>` : ""}</td></tr>`;
  }
  return html + `</tbody></table></div>`;
}

let HIST = [];
async function renderHistory() {
  const h = await api("/api/history?limit=2000");
  HIST = h.rows;
  $("#main").innerHTML = `<h2>History</h2><p class="about">Every change made through this page, newest first (${h.total} in all). The file is <code>${esc(S.meta.history)}</code>: one JSON line per change, never rewritten. Revert puts the old value back as a new change.</p>`
    + (h.rows.length ? historyTable(h.rows) : `<p class="muted">Nothing yet.</p>`);
  applyFilter();
}

async function revert(seq) {
  const rows = HIST.length ? HIST : (await api("/api/history?limit=5000")).rows;
  const r = rows.find((x) => x.seq === seq);
  if (!r) return;
  try {
    const res = await api("/api/edit", { file: r.file, op: "set", path: r.path, value: r.old, expected: r.new, revertOf: seq, note: $("#note").value || `revert #${seq}` });
    toast(`Reverted #${seq}: ${r.where} back to ${JSON.stringify(res.entry?.new ?? r.old)}`);
  } catch (err) { toast(err.message, true); }
  if (S.group === "history") renderHistory(); else loadFile(true);
}

// ---------------------------------------------------------------- events
document.addEventListener("click", (ev) => {
  const t = ev.target.closest("button, td");
  if (!t) return;
  if (t.dataset.g) return go(t.dataset.g);
  if (t.dataset.f) return go(S.group, t.dataset.f);
  if (t.dataset.transpose) { const k = S.file + t.dataset.transpose; S.transposed.has(k) ? S.transposed.delete(k) : S.transposed.add(k); return S.drawerPath ? openDrawer(S.drawerPath) : renderFile(); }
  if (t.dataset.open) return openDrawer(JSON.parse(t.dataset.open));
  if (t.dataset.dup) return rowOp("duplicate", JSON.parse(t.dataset.dup));
  if (t.dataset.del) return rowOp("delete", JSON.parse(t.dataset.del));
  if (t.dataset.revert) return revert(Number(t.dataset.revert));
  if (t.dataset.addgroup) return addGroup(JSON.parse(t.dataset.addgroup));
  if (t.id === "drawer-close") return closeDrawer();
  if (t.tagName === "TD" && (t.dataset.path || t.dataset.add !== undefined)) return beginEdit(t);
});
document.addEventListener("keydown", (ev) => { if (ev.key === "Escape" && !S.editing && S.drawerPath) closeDrawer(); });
$("#filter").addEventListener("input", applyFilter);

// Another program (Claude, a script, the WeaponDesign writer) changed the open file: show what is on disk now.
setInterval(async () => {
  if (!S.file || S.editing || document.hidden || Date.now() - (S.lastSave || 0) < 4000) return;
  try {
    const m = await api("/api/mtimes");
    if (m[S.file] && m[S.file] !== S.mtime) { await loadFile(true); toast(`${S.file} changed on disk - reloaded`); }
  } catch { /* server stopped */ }
}, 3000);

(async () => {
  await loadMeta();
  const [g, f] = decodeURIComponent(location.hash.slice(1)).split("/");
  const group = S.meta.tabs.find((x) => x.id === g) ? g : S.meta.tabs[0].id;
  await go(group, f);
})().catch((e) => { $("#main").innerHTML = `<p class="toast bad">${esc(e.message)}</p>`; });
