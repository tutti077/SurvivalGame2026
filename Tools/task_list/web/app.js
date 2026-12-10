"use strict";
// Task list page. State comes whole from /api/state; every change is one POST to /api/op, which answers with the new state.
//   top tabs:  Development | Art   - the two task lists          Overall - status of everything, one subtab per side
//   A "side" (dev, art, sound, clerical) is one Overall subtab. dev and art also have a task list.

const SIDE_NAMES = { dev: "Development", art: "Art", sound: "Sound", clerical: "Clerical" };
const TASK_SIDES = ["dev", "art"];
const TREE_SIDES = ["dev", "sound", "clerical"];            // hand-kept outlines; Art is a table read from the project
const STATUSES = ["To do", "In progress", "Needs review", "Done"];
const NOT_SET = { name: "", label: "Not set", color: "#4b5261", about: "Nobody has set a stage for this yet." };

let S = null;                                               // server state
const ui = JSON.parse(localStorage.getItem("tasklist.ui2") || "{}");
ui.tab = ui.tab || "art"; ui.side = ui.side || "dev"; ui.filters = ui.filters || {}; ui.closed = ui.closed || {};
let drawer = null;                                          // { kind: "task" | "object", side, id }
let dragId = null;
let refocus = null;                                         // an input to put the cursor back in after the next redraw
const picked = new Set();                                   // ticked rows on the Overall page

const $ = (id) => document.getElementById(id);
function h(tag, attrs, ...kids) {
  const e = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs || {})) {
    if (v == null || v === false) continue;
    if (k.startsWith("on")) e.addEventListener(k.slice(2), v);
    else if (k === "class") e.className = v;
    else if (k === "style") e.style.cssText = v;
    else if (k in e && k !== "list") e[k] = v;
    else e.setAttribute(k, v);
  }
  for (const kid of kids.flat(3)) if (kid != null && kid !== false) e.append(kid);
  return e;
}
const saveUi = () => localStorage.setItem("tasklist.ui2", JSON.stringify({ ...ui, showAll: false, adding: false, addUnder: null, pasting: false }));
const fileUrl = (p) => "/file?path=" + encodeURIComponent(p);
const objects = (side) => S.boards[side].objects;
const objectOf = (side, id) => objects(side).find((o) => o.id === id);
const stages = (side) => [NOT_SET, ...(S.stages[side] || []).map((s) => ({ label: s.name, ...s }))];
const stageOf = (side, name) => stages(side).find((s) => s.name === (name || "")) || NOT_SET;
const filters = (side) => (ui.filters[side] = ui.filters[side] || { text: "", category: "", stage: "*", open: false });
const me = () => $("me").value.trim() || S.me || "?";
const openNotes = (o) => o.notes.length > 0;
const tasksWord = (n) => `${n} ${n === 1 ? "Task" : "Tasks"}`;
const pendingTodos = (t) => (t.todos || []).filter((x) => !x.done);
/** "Fishing > Design > Upgrades" for a row of an outline; the plain name for anything else. */
function pathOf(side, o) {
  const names = [];
  for (let n = o, guard = 0; n && guard < 30; n = n.parent ? objectOf(side, n.parent) : null, guard++) names.unshift(n.name);
  return names.join(" > ");
}
/** The object a task was made from, and the side it lives on. */
function linked(taskSide, t) {
  const side = t.objectBoard || taskSide;
  const obj = t.object && S.boards[side] ? objectOf(side, t.object) : null;
  return obj ? { side, obj } : null;
}

function toast(text, ok) {
  const t = $("toast");
  t.textContent = text; t.className = ok ? "ok" : ""; t.hidden = false;
  clearTimeout(toast.timer); toast.timer = setTimeout(() => (t.hidden = true), ok ? 1500 : 5000);
}
async function post(url, body) {
  const r = await fetch(url, { method: "POST", headers: { "Content-Type": "application/json", "X-Task-List": "1" }, body: JSON.stringify(body) });
  return r.json();
}
async function op(side, name, body) {
  try {
    const out = await post("/api/op", { board: side, op: name, ...body });
    if (out.boards) S = out;
    if (out.error) toast(out.error);
  } catch (e) { toast("The task list server is not answering - is the TaskList window still open?"); }
  render();
}
async function load() {
  try { S = await (await fetch("/api/state")).json(); } catch (e) { toast("The task list server is not answering - is the TaskList window still open?"); return; }
  if (!localStorage.getItem("tasklist.me") && S.me) $("me").value = S.me;
  render();
}
async function openFolder(path) {
  const out = await post("/api/open", { path }).catch(() => ({ error: "server not answering" }));
  if (out.error) toast(out.error); else toast("Opened " + path, true);
}

// --- shared cells ---------------------------------------------------------------------------------------------------
function thumb(preview, onclick) {
  return h("div", { class: "thumb", onclick, title: "Open: bigger picture and notes" },
    preview ? h("img", { src: fileUrl(preview), loading: "lazy", alt: "" }) : "no picture");
}
function folderCell(folder) {
  if (!folder) return h("span", { class: "dim" }, "-");
  return h("div", {}, h("button", { class: "link", onclick: () => openFolder(folder), title: "Open this folder in Explorer" }, "Open folder"),
    h("div", { class: "path" }, folder));
}
function stageSelect(side, value, onchange) {
  const st = stageOf(side, value);
  return h("select", { class: "stage", style: `border-left-color:${st.color}`, title: st.about || "", onchange: (e) => onchange(e.target.value) },
    stages(side).map((s) => h("option", { value: s.name, selected: s.name === st.name }, s.label)));
}
function noteCell(notes, onclick) {                          // just how many; the notes themselves are in the side panel
  return h("td", { class: "notecell", onclick, title: notes.length ? `${notes.length} notes - click to read` : "No notes - click to add one" },
    h("span", { class: "count" + (notes.length ? "" : " zero") }, String(notes.length)));
}
/** The tasks still to do on rows made from this Overall row: a big red !! and how many. Click opens the list. */
function pendingCell(side, o) {
  const hits = TASK_SIDES.flatMap((ts) => S.boards[ts].tasks.filter((t) => t.object === o.id && (t.objectBoard || ts) === side && t.status !== "Done").map((t) => ({ ts, t })));
  const todo = hits.flatMap((x) => pendingTodos(x.t));
  if (!hits.length) return h("td", { class: "pending" });
  return h("td", { class: "pending on" + (todo.length ? "" : " none"), title: (todo.length ? todo.map((x) => "\u2022 " + x.text).join("\n") : `On the ${SIDE_NAMES[hits[0].ts]} task list, no tasks written yet`) + "\nClick to open",
    onclick: () => openDrawer("task", hits[0].ts, hits[0].t.id) }, todo.length ? [h("b", {}, "!!"), " " + tasksWord(todo.length)] : "on list");
}
function editable(text, cls, save, placeholder) {
  return h("div", { class: cls, contentEditable: "plaintext-only", spellcheck: false, title: "Click to edit", "data-ph": placeholder || "",
    onkeydown: (e) => { if (e.key === "Enter") { e.preventDefault(); e.target.blur(); } if (e.key === "Escape") { e.target.textContent = text; e.target.blur(); } },
    onblur: (e) => { const v = e.target.textContent.trim(); if (v !== text) save(v); } }, text);
}
function stackBar(side, rows) {
  const counts = new Map();
  rows.forEach((r) => counts.set(r.stage || "", (counts.get(r.stage || "") || 0) + 1));
  return h("div", { class: "stack" }, stages(side).map((s) => {
    const n = counts.get(s.name) || 0;
    return n ? h("span", { style: `width:${(100 * n) / rows.length}%;background:${s.color}`, title: `${s.label}: ${n}` }) : null;
  }));
}
function nums(side, rows) {
  const list = S.stages[side] || [];
  const last = list.length ? list[list.length - 1].name : "";
  return `${rows.length} · ${rows.filter((r) => r.stage).length} staged · ${rows.filter((r) => r.stage === last).length} ${last.toLowerCase()}`;
}
/** "Assign to..." : puts an Overall row on the Development or the Art task list. */
function assignCell(side, o) {
  const on = TASK_SIDES.filter((ts) => S.boards[ts].tasks.some((t) => t.object === o.id && (t.objectBoard || ts) === side));
  return h("select", { class: "assign" + (on.length ? " on" : ""), title: "Put this on a task list",
    onchange: (e) => { const ts = e.target.value; if (ts) op(ts, "task_add", { title: pathOf(side, o), object: o.id, objectBoard: side }); } },
    h("option", { value: "" }, on.length ? "On: " + on.map((ts) => SIDE_NAMES[ts]).join(", ") : "Assign to…"),
    TASK_SIDES.filter((ts) => !on.includes(ts)).map((ts) => h("option", { value: ts }, SIDE_NAMES[ts] + " tasks")));
}

// --- task lists (the Development and Art tabs) ----------------------------------------------------------------------
function renderTasks(main, side) {
  const tasks = S.boards[side].tasks;
  const hideDone = !!ui.hideDone;
  const title = h("input", { placeholder: "Name - the model or thing", onkeydown: (e) => e.key === "Enter" && add() });
  const todo = h("input", { placeholder: "Task - what needs doing", onkeydown: (e) => e.key === "Enter" && add() });
  const folder = h("input", { placeholder: "Folder (paste a path, optional)", onkeydown: (e) => e.key === "Enter" && add() });
  const owner = h("input", { placeholder: "Who (optional)", style: "max-width:150px", onkeydown: (e) => e.key === "Enter" && add() });
  const add = () => title.value.trim() && op(side, "task_add", { title: title.value, todo: todo.value, folder: folder.value, owner: owner.value });
  main.append(h("div", { class: "addrow" }, title, todo, folder, owner, h("button", { class: "primary", onclick: add }, "Add task")),
    h("div", { class: "bar" },
      h("span", { class: "dim" }, "Top row is the highest priority. Drag a row by its grip, or use the arrows. Rows of the Overall page are added with its “Assign to” box."),
      h("span", { class: "grow" }),
      h("label", {}, h("input", { type: "checkbox", checked: hideDone, onchange: (e) => { ui.hideDone = e.target.checked; saveUi(); render(); } }), "hide done")));

  const body = h("tbody");
  tasks.forEach((t, i) => {
    if (hideDone && t.status === "Done") return;
    const link = linked(side, t), obj = link && link.obj;
    const preview = t.previewOk ? t.preview : obj && obj.preview;
    const notes = obj ? obj.notes : t.notes || [];
    const show = () => openDrawer("task", side, t.id);
    const tr = h("tr", { class: t.status === "Done" ? "done" : "" },
      h("td", { class: "num" }, String(i + 1)),
      h("td", { class: "move" },
        h("span", { class: "grip", draggable: true, title: "Drag to change priority",
          ondragstart: (e) => { e.dataTransfer.setData("text/plain", t.id); e.dataTransfer.effectAllowed = "move"; tr.classList.add("dragging"); dragId = t.id; },
          ondragend: () => { tr.classList.remove("dragging"); dragId = null; } }, "☰"),
        h("button", { class: "ghost", title: "To the top", onclick: () => op(side, "task_move", { id: t.id, index: 0 }) }, "⤒"),
        h("button", { class: "ghost", title: "Up", disabled: i === 0, onclick: () => op(side, "task_move", { id: t.id, index: i - 1 }) }, "▲"),
        h("button", { class: "ghost", title: "Down", disabled: i === tasks.length - 1, onclick: () => op(side, "task_move", { id: t.id, index: i + 1 }) }, "▼")),
      h("td", { class: "pic" }, preview || !link || !TREE_SIDES.includes(link.side) ? thumb(preview, show) : null),
      h("td", {}, editable(t.title, "title", (v) => op(side, "task_update", { id: t.id, title: v })),
        obj ? h("div", { class: "sub" }, `${SIDE_NAMES[link.side]} \u00B7 ${TREE_SIDES.includes(link.side) ? pathOf(link.side, obj) : obj.category + " \u00B7 " + obj.name}`) : null),
      (() => { const left = pendingTodos(t), all = t.todos || [];
        return h("td", { class: "todo", onclick: show, title: all.length ? left.map((x) => "\u2022 " + x.text).join("\n") + "\nClick to open the list" : "Click to write the tasks" },
          left.length && t.status !== "Done" ? h("div", { class: "node" }, h("b", { class: "bang" }, "!!"), h("span", {}, tasksWord(left.length)), all.length > left.length ? h("span", { class: "dim sub" }, ` (${all.length - left.length} done)`) : null)
            : h("span", { class: "dim" }, all.length ? `all ${all.length} done` : "+ add tasks")); })(),
      h("td", {}, editable(t.owner || "", "edit", (v) => op(side, "task_update", { id: t.id, owner: v }), "-")),
      h("td", {}, h("select", { onchange: (e) => op(side, "task_update", { id: t.id, status: e.target.value }) },
        STATUSES.map((s) => h("option", { selected: s === (t.status || "To do") }, s)))),
      noteCell(notes, show),
      h("td", {}, folderCell(t.folder || (obj && obj.folder))),
      h("td", {}, obj ? stageSelect(link.side, obj.stage, (v) => op(link.side, "obj_stage", { ids: [obj.id], stage: v })) : h("span", { class: "dim" }, "-")),
      h("td", {}, h("button", { class: "ghost", title: "Remove this task", onclick: () => confirm(`Remove "${t.title}" from the list?`) && op(side, "task_delete", { id: t.id }) }, "✕")));
    tr.addEventListener("dragover", (e) => {
      if (!dragId || dragId === t.id) return;
      e.preventDefault();
      const top = e.offsetY < tr.offsetHeight / 2;
      tr.classList.toggle("over-top", top); tr.classList.toggle("over-bottom", !top);
    });
    tr.addEventListener("dragleave", () => tr.classList.remove("over-top", "over-bottom"));
    tr.addEventListener("drop", (e) => {
      e.preventDefault();
      const top = tr.classList.contains("over-top");
      tr.classList.remove("over-top", "over-bottom");
      if (!dragId || dragId === t.id) return;
      const from = tasks.findIndex((x) => x.id === dragId);
      let to = i + (top ? 0 : 1);
      if (from < to) to--;                                 // the server takes the row out before it puts it back
      op(side, "task_move", { id: dragId, index: to });
    });
    body.append(tr);
  });
  if (!body.children.length) { main.append(h("div", { class: "empty" }, tasks.length ? "Every task is done." : "No tasks yet. Add one above, or open Overall and use “Assign to” on a row.")); return; }
  main.append(h("table", {}, h("thead", {}, h("tr", {}, ["#", "Priority", "", "Name", "Task", "Who", "Status", "Notes", "Folder", "Stage", ""].map((x) => h("th", {}, x)))), body));
}

// --- Overall: filter bar shared by the table and the outline ---------------------------------------------------------
function filterBar(side, shownCount, total, cats, extra) {
  const f = filters(side);
  const search = h("input", { id: "search", placeholder: "Find by name", value: f.text, style: "min-width:240px",
    oninput: (e) => { f.text = e.target.value; saveUi(); clearTimeout(filterBar.t); filterBar.t = setTimeout(() => { render(); const s = $("search"); s.focus(); s.setSelectionRange(s.value.length, s.value.length); }, 180); } });
  const bulk = h("select", { onchange: (e) => { if (e.target.value !== "?") op(side, "obj_stage", { ids: [...picked], stage: e.target.value }); } },
    h("option", { value: "?" }, `Set stage of ${picked.size} ticked…`), stages(side).map((s) => h("option", { value: s.name }, s.label)));
  return h("div", { class: "bar" }, search,
    f.text ? h("button", { class: "ghost", title: "Clear the search", onclick: () => { f.text = ""; saveUi(); render(); } }, "✕") : null,
    cats ? h("select", { onchange: (e) => { f.category = e.target.value; saveUi(); render(); } }, h("option", { value: "" }, "All categories"),
      cats.map((c) => h("option", { value: c, selected: c === f.category }, c))) : null,
    h("select", { onchange: (e) => { f.stage = e.target.value; saveUi(); render(); } }, h("option", { value: "*" }, "All stages"),
      stages(side).map((s) => h("option", { value: s.name, selected: s.name === f.stage }, s.label))),
    h("label", {}, h("input", { type: "checkbox", checked: f.open, onchange: (e) => { f.open = e.target.checked; saveUi(); render(); } }), "with notes"),
    h("span", { class: "dim" }, `${shownCount} of ${total}`),
    h("span", { class: "grow" }), picked.size ? bulk : null, extra);
}
const tick = (o) => h("input", { type: "checkbox", checked: picked.has(o.id), onchange: (e) => { e.target.checked ? picked.add(o.id) : picked.delete(o.id); render(); } });

// --- Overall, Art: a table read from the project ---------------------------------------------------------------------
function renderTable(main, side) {
  const f = filters(side);
  const all = objects(side);
  const live = all.filter((o) => !o.missing);
  const cats = [...new Set(all.map((o) => o.category))].sort();

  main.append(h("div", { class: "progress" },
    h("div", { class: "row total" }, h("div", { class: "name" }, "Everything"), stackBar(side, live), h("div", { class: "nums" }, nums(side, live))),
    cats.filter((c) => live.some((o) => o.category === c)).map((c) => {
      const rows = live.filter((o) => o.category === c);
      return h("div", { class: "row" + (f.category === c ? " on" : ""), title: "Show only this category",
        onclick: () => { f.category = f.category === c ? "" : c; saveUi(); render(); } },
        h("div", { class: "name" }, c), stackBar(side, rows), h("div", { class: "nums" }, nums(side, rows)));
    }),
    h("div", { class: "legend" }, stages(side).map((s) => h("span", { title: s.about || "" }, h("i", { style: `background:${s.color}` }), s.label)))));

  const text = f.text.toLowerCase();
  const biomes = [...(S.biomes || []), { id: "", label: "No biome" }];
  const hidden = new Set(f.hideBiomes || []);
  const rank = new Map(biomes.map((b, i) => [b.id, i]));
  const rows = all.filter((o) => (!f.category || o.category === f.category) && (f.stage === "*" || (o.stage || "") === f.stage) && !hidden.has(o.biome || "") &&
    (!f.open || openNotes(o)) && (!text || (o.name + " " + o.group + " " + o.folder + " " + o.id).toLowerCase().includes(text)));
  if (f.sort === "biome") rows.sort((a, b) => rank.get(a.biome || "") - rank.get(b.biome || ""));   // stable: the listed order inside a biome
  const shown = new Set(rows.map((o) => o.id));
  [...picked].forEach((id) => shown.has(id) || picked.delete(id));
  main.append(filterBar(side, rows.length, all.length, cats, h("button", { onclick: () => { ui.adding = !ui.adding; render(); } }, ui.adding ? "Close" : "Add a row")));

  // biomes: click one to hide or show it; "only" leaves just that one
  const setHidden = (ids) => { f.hideBiomes = ids; saveUi(); render(); };
  main.append(h("div", { class: "bar" }, h("span", { class: "dim" }, "Biomes"),
    biomes.map((b) => { const n = all.filter((o) => (o.biome || "") === b.id).length; return h("span", { class: "chip" + (hidden.has(b.id) ? " off" : "") },
      h("button", { class: "ghost", title: hidden.has(b.id) ? "Show this biome" : "Hide this biome",
        onclick: () => setHidden(hidden.has(b.id) ? [...hidden].filter((x) => x !== b.id) : [...hidden, b.id]) }, `${b.label} (${n})`),
      h("button", { class: "ghost only", title: "Show only this one", onclick: () => setHidden(biomes.map((x) => x.id).filter((x) => x !== b.id)) }, "only")); }),
    hidden.size ? h("button", { class: "ghost", onclick: () => setHidden([]) }, "show all") : null,
    h("span", { class: "grow" }),
    h("label", {}, "Order", h("select", { onchange: (e) => { f.sort = e.target.value; saveUi(); render(); } },
      h("option", { value: "", selected: !f.sort }, "As listed (by category)"), h("option", { value: "biome", selected: f.sort === "biome" }, "By biome, first to last")))));

  if (ui.adding) {
    const name = h("input", { placeholder: "Name" }), cat = h("input", { placeholder: "Category", value: f.category, list: "cats" }),
      group = h("input", { placeholder: "Group (optional)" }), folder = h("input", { placeholder: "Folder (paste a path, optional)" });
    main.append(h("div", { class: "addrow" }, name, cat, group, folder, h("datalist", { id: "cats" }, cats.map((c) => h("option", { value: c }))),
      h("button", { class: "primary", onclick: () => name.value.trim() && op(side, "obj_add", { name: name.value, category: cat.value, group: group.value, folder: folder.value }) }, "Add")));
  }
  if (!rows.length) { main.append(h("div", { class: "empty" }, "Nothing matches.")); return; }

  const body = h("tbody");
  const LIMIT = 250;                                      // a long table is slow to rebuild after every change
  for (const o of ui.showAll ? rows : rows.slice(0, LIMIT)) {
    const show = () => openDrawer("object", side, o.id);
    body.append(h("tr", {},
      h("td", {}, tick(o)),
      h("td", { class: "pic" }, thumb(o.preview, show)),
      h("td", {}, o.manual ? editable(o.name, "title", (v) => v && op(side, "obj_edit", { id: o.id, name: v })) : h("div", { class: "title" }, o.name),
        h("div", { class: "sub" }, o.id.replace(/^(manual|model|anim):.*/, ""))),
      h("td", {}, o.category, o.group ? h("div", { class: "sub" }, o.group) : null),
      h("td", {}, (biomes.find((b) => b.id === (o.biome || "")) || {}).label && o.biome ? biomes.find((b) => b.id === o.biome).label : h("span", { class: "dim" }, "-")),
      h("td", {}, folderCell(o.folder)),
      h("td", {}, stageSelect(side, o.stage, (v) => op(side, "obj_stage", { ids: [o.id], stage: v }))),
      noteCell(o.notes, show),
      pendingCell(side, o),
      h("td", { style: "white-space:nowrap" }, assignCell(side, o),
        o.manual || o.missing ? h("button", { class: "ghost", title: "Remove this row", onclick: () => confirm(`Remove "${o.name}" and its notes?`) && op(side, "obj_delete", { id: o.id }) }, "✕") : null)));
  }
  const allBox = h("input", { type: "checkbox", checked: rows.every((o) => picked.has(o.id)), title: "Tick every row shown",
    onchange: (e) => { rows.forEach((o) => (e.target.checked ? picked.add(o.id) : picked.delete(o.id))); render(); } });
  main.append(h("table", {}, h("thead", {}, h("tr", {}, h("th", {}, allBox), ["", "Name", "Category", "Biome", "Folder", "Stage", "Notes", "Tasks", ""].map((x) => h("th", {}, x)))), body));
  if (!ui.showAll && rows.length > LIMIT)
    main.append(h("div", { class: "empty" }, `Showing the first ${LIMIT} of ${rows.length}. Narrow it with the filters, or `,
      h("button", { onclick: () => { ui.showAll = true; render(); } }, "show them all")));
}

// --- Overall, Development / Sound / Clerical: an outline ---------------------------------------------------------------
function renderTree(main, side) {
  const f = filters(side);
  const all = objects(side);
  const kids = new Map();                                  // parent id ("" = top) -> rows, in the order they were added
  all.forEach((o) => { const p = o.parent || ""; kids.has(p) || kids.set(p, []); kids.get(p).push(o); });
  const below = (o) => (kids.get(o.id) || []).flatMap((k) => [k, ...below(k)]);
  const closed = new Set(ui.closed[side] || []);
  const roots = kids.get("") || [];

  if (all.length)
    main.append(h("div", { class: "progress" },
      h("div", { class: "row total" }, h("div", { class: "name" }, "Everything"), stackBar(side, all), h("div", { class: "nums" }, nums(side, all))),
      h("div", { class: "legend" }, stages(side).map((s) => h("span", { title: s.about || "" }, h("i", { style: `background:${s.color}` }), s.label)))));

  // filter: a row that matches is shown with everything above it, so it keeps its place in the outline
  const text = f.text.toLowerCase(), filtering = !!text || f.stage !== "*" || f.open;
  const hit = (o) => (!text || o.name.toLowerCase().includes(text)) && (f.stage === "*" || (o.stage || "") === f.stage) && (!f.open || openNotes(o));
  const keep = new Set();
  if (filtering) all.filter(hit).forEach((o) => { for (let n = o; n; n = n.parent ? objectOf(side, n.parent) : null) keep.add(n.id); if (text) below(o).forEach((k) => keep.add(k.id)); });
  const visible = (o) => !filtering || keep.has(o.id);

  const name = h("input", { placeholder: side === "dev" ? "New system (top level)" : "New row (top level)", onkeydown: (e) => e.key === "Enter" && addTop() });
  const addTop = () => name.value.trim() && op(side, "obj_add", { name: name.value });
  main.append(h("div", { class: "addrow" }, name, h("button", { class: "primary", onclick: addTop }, "Add"),
    h("button", { onclick: () => { ui.pasting = !ui.pasting; render(); } }, ui.pasting ? "Close" : "Paste a list"),
    h("button", { title: "Close every branch", onclick: () => { ui.closed[side] = all.filter((o) => kids.has(o.id)).map((o) => o.id); saveUi(); render(); } }, "Collapse all"),
    h("button", { title: "Open every branch", onclick: () => { ui.closed[side] = []; saveUi(); render(); } }, "Expand all")));
  if (ui.pasting) {
    const box = h("textarea", { rows: 9, style: "width:100%", placeholder: "One row per line. Indent to nest, or write the path:\n\nFishing\n    Fishing UI\n    Design\n        Upgrades\nFishing > Bait > Worms\n\nRows that are already there are reused, so pasting the same list twice adds nothing." });
    main.append(h("div", { class: "addrow", style: "flex-direction:column" }, box,
      h("div", {}, h("button", { class: "primary", onclick: () => { if (box.value.trim()) { ui.pasting = false; op(side, "obj_add_many", { text: box.value }); } } }, "Add these rows"))));
  }

  const shownRows = [];
  const body = h("tbody");
  const walk = (o, depth) => {
    if (!visible(o)) return;
    shownRows.push(o);
    const children = (kids.get(o.id) || []).filter(visible);
    const isClosed = !filtering && closed.has(o.id);
    const under = below(o);
    const show = () => openDrawer("object", side, o.id);
    const toggle = () => { isClosed ? closed.delete(o.id) : closed.add(o.id); ui.closed[side] = [...closed]; saveUi(); render(); };
    body.append(h("tr", { class: depth ? "" : "root" },
      h("td", {}, tick(o)),
      h("td", {}, h("div", { class: "node", style: `padding-left:${depth * 26}px` },
        children.length ? h("button", { class: "ghost twist", title: isClosed ? "Open" : "Close", onclick: toggle }, isClosed ? "▸" : "▾") : h("span", { class: "twist leaf" }, "•"),
        editable(o.name, "title", (v) => v && op(side, "obj_edit", { id: o.id, name: v })),
        isClosed ? h("span", { class: "dim sub" }, ` ${under.length} inside`) : null)),
      h("td", { class: "roll" }, under.length ? [stackBar(side, under), h("div", { class: "sub" }, `${under.filter((u) => u.stage).length} of ${under.length} staged`)] : null),
      h("td", {}, stageSelect(side, o.stage, (v) => op(side, "obj_stage", { ids: [o.id], stage: v }))),
      noteCell(o.notes, show),
      pendingCell(side, o),
      h("td", { style: "white-space:nowrap" },
        h("button", { class: "ghost", title: `Add a row under "${o.name}"`, onclick: () => { ui.addUnder = o.id; closed.delete(o.id); ui.closed[side] = [...closed]; render(); } }, "+ sub"),
        assignCell(side, o),
        h("button", { class: "ghost", title: "Remove this row", onclick: () => confirm(under.length ? `Remove "${o.name}" and the ${under.length} rows under it, with their notes?` : `Remove "${o.name}" and its notes?`) && op(side, "obj_delete", { id: o.id }) }, "✕"))));
    if (!isClosed) children.forEach((k) => walk(k, depth + 1));
    if (ui.addUnder === o.id) {                             // after its children, where the new row will land
      const add = (v) => { if (v.trim()) op(side, "obj_add", { name: v, parent: o.id }); };       // stays open: Enter, type the next one
      body.append(h("tr", {}, h("td", {}), h("td", { colSpan: 6 }, h("div", { class: "node", style: `padding-left:${(depth + 1) * 26}px` },
        h("span", { class: "twist leaf" }, "+"),
        h("input", { id: "under", placeholder: `New row under ${o.name} (Enter adds, Esc closes)`, style: "width:380px",
          onkeydown: (e) => { if (e.key === "Enter") add(e.target.value); if (e.key === "Escape") { ui.addUnder = null; render(); } } })))));
    }
  };
  roots.forEach((r) => walk(r, 0));
  const shown = new Set(shownRows.map((o) => o.id));
  [...picked].forEach((id) => shown.has(id) || picked.delete(id));

  main.append(filterBar(side, filtering ? all.filter(hit).length : all.length, all.length, null, null));
  if (!all.length) { main.append(h("div", { class: "empty" }, "Nothing here yet. Add a row above, or paste a whole list.")); return; }
  if (!body.children.length) { main.append(h("div", { class: "empty" }, "Nothing matches.")); return; }
  const allBox = h("input", { type: "checkbox", checked: shownRows.every((o) => picked.has(o.id)), title: "Tick every row shown",
    onchange: (e) => { shownRows.forEach((o) => (e.target.checked ? picked.add(o.id) : picked.delete(o.id))); render(); } });
  main.append(h("table", { class: "tree" }, h("thead", {}, h("tr", {}, h("th", {}, allBox), ["Name", "Inside it", "Stage", "Notes", "Tasks", ""].map((x) => h("th", {}, x)))), body));
  const u = $("under"); if (u) u.focus();
}

// --- drawer: bigger picture + notes ---------------------------------------------------------------------------------
function openDrawer(kind, side, id) { drawer = { kind, side, id }; renderDrawer(); }
function drawerSubject() {
  if (!drawer || !S) return null;
  const forObject = (side, o, title) => ({ title, sub: `${SIDE_NAMES[side]} · ${TREE_SIDES.includes(side) ? pathOf(side, o) : o.category + (o.group ? " · " + o.group : "")}`,
    folder: o.folder, preview: o.preview, side, obj: o, notes: o.notes, target: { kind: "object", id: o.id }, noteSide: side, pictures: !TREE_SIDES.includes(side),
    setPicture: (image) => op(side, "obj_preview", { id: o.id, image }) });
  if (drawer.kind === "object") {
    const o = objectOf(drawer.side, drawer.id);
    return o && forObject(drawer.side, o, o.name);
  }
  const withTask = (subject, t) => ({ ...subject, task: t, taskSide: drawer.side });
  const t = S.boards[drawer.side].tasks.find((x) => x.id === drawer.id);
  if (!t) return null;
  const link = linked(drawer.side, t);
  if (link) return withTask({ ...forObject(link.side, link.obj, t.title), folder: t.folder || link.obj.folder, preview: t.previewOk ? t.preview : link.obj.preview }, t);
  return withTask({ title: t.title, sub: "Task", folder: t.folder, preview: t.previewOk ? t.preview : "", notes: t.notes || [], target: { kind: "task", id: t.id }, noteSide: drawer.side, pictures: true,
    setPicture: (image) => op(drawer.side, "task_preview", { id: t.id, image }) }, t);
}
function takePicture(file) {
  const s = drawerSubject();
  if (!s || !file || !file.type.startsWith("image/")) return;
  const r = new FileReader();
  r.onload = () => s.setPicture(r.result);
  r.readAsDataURL(file);
}
function renderDrawer() {
  const d = $("drawer"), s = drawerSubject();
  if (!s) { drawer = null; d.hidden = true; return; }
  const draft = d.querySelector("textarea") ? d.querySelector("textarea").value : "";
  d.replaceChildren(); d.hidden = false;
  const pick = h("input", { type: "file", accept: "image/*", hidden: true, onchange: (e) => takePicture(e.target.files[0]) });
  const big = h("div", { class: "big" + (s.preview ? "" : " none"), title: "Drop a picture here, paste one (Ctrl+V), or click to pick a file", onclick: () => pick.click(),
    ondragover: (e) => { e.preventDefault(); big.classList.add("drop"); }, ondragleave: () => big.classList.remove("drop"),
    ondrop: (e) => { e.preventDefault(); big.classList.remove("drop"); takePicture(e.dataTransfer.files[0]); } },
    s.preview ? h("img", { src: fileUrl(s.preview) + "&t=" + Date.now(), alt: "" }) : "No picture. Drop one here, paste a screenshot (Ctrl+V), or click to pick a file.");
  const text = h("textarea", { placeholder: "Write a note: what needs fixing, what to keep…  (Ctrl+Enter adds it)", value: draft,
    onkeydown: (e) => { if (e.key === "Enter" && (e.ctrlKey || e.metaKey)) addNote(); } });
  const addNote = () => { if (text.value.trim()) { const v = text.value; text.value = ""; op(s.noteSide, "note_add", { target: s.target, by: me(), text: v }); } };
  d.append(...[
    h("div", { style: "display:flex;gap:8px;align-items:start" }, h("div", { class: "grow" }, h("h2", {}, s.title), h("div", { class: "sub" }, s.sub)),
      h("button", { onclick: () => { drawer = null; d.hidden = true; } }, "Close")),
    s.pictures || s.preview ? [big, pick] : null, s.preview ? h("div", { class: "sub" }, "Picture: " + s.preview + " (drop, paste or click to replace it)") : null,
    s.folder ? folderCell(s.folder) : null,
    s.obj ? h("div", {}, h("span", { class: "dim" }, "Stage "), stageSelect(s.side, s.obj.stage, (v) => op(s.side, "obj_stage", { ids: [s.obj.id], stage: v }))) : null,
    s.task ? [h("h2", {}, "Tasks"),
      (s.task.todos || []).length ? h("ul", { class: "todos" }, s.task.todos.map((x) => h("li", { class: x.done ? "done" : "" },
        h("input", { type: "checkbox", checked: x.done, title: "Tick when it is done", onchange: (e) => op(s.taskSide, "todo_update", { id: s.task.id, todoId: x.id, done: e.target.checked }) }),
        editable(x.text, "text", (v) => v && op(s.taskSide, "todo_update", { id: s.task.id, todoId: x.id, text: v })),
        h("button", { class: "ghost", title: "Remove this task", onclick: () => op(s.taskSide, "todo_delete", { id: s.task.id, todoId: x.id }) }, "✕"))))
        : h("div", { class: "dim" }, "No tasks written yet."),
      h("input", { id: "newtodo", placeholder: "Add a task (Enter adds it; paste several lines to add several)", style: "width:100%",
        onpaste: (e) => { const t = e.clipboardData.getData("text"); if (t.includes("\n")) { e.preventDefault(); op(s.taskSide, "todo_add", { id: s.task.id, text: t }); } },
        onkeydown: (e) => { if (e.key === "Enter" && e.target.value.trim()) { const v = e.target.value; e.target.value = ""; refocus = "newtodo"; op(s.taskSide, "todo_add", { id: s.task.id, text: v }); } } })] : null,
    h("h2", {}, "Notes"),
    s.notes.length ? s.notes.map((n) => h("div", { class: "note plain" },
      h("div", {}, h("div", { class: "meta" }, `${n.by} · ${n.date}`), h("div", { class: "text" }, n.text)),
      h("button", { class: "ghost", title: "Delete this note", onclick: () => confirm("Delete this note?") && op(s.noteSide, "note_delete", { target: s.target, noteId: n.id }) }, "✕")))
      : h("div", { class: "dim" }, "No notes yet."),
    text, h("div", {}, h("button", { class: "primary", onclick: addNote }, "Add note"), h("span", { class: "dim" }, "  signed as " + me())),
  ].flat(3).filter(Boolean));
  if (refocus) { const el = $(refocus); refocus = null; el && el.focus(); }
}
document.addEventListener("paste", (e) => {
  if (!drawer) return;
  const item = [...(e.clipboardData ? e.clipboardData.items : [])].find((i) => i.type.startsWith("image/"));
  if (item) { e.preventDefault(); takePicture(item.getAsFile()); }
});
document.addEventListener("keydown", (e) => { if (e.key === "Escape" && drawer && !["TEXTAREA", "INPUT"].includes(e.target.tagName)) { drawer = null; $("drawer").hidden = true; } });

// --- frame ----------------------------------------------------------------------------------------------------------
function render() {
  if (!S) return;
  const go = (change) => () => { change(); drawer = null; picked.clear(); ui.addUnder = null; ui.pasting = false; ui.adding = false; saveUi(); render(); };
  $("boards").replaceChildren(
    ...TASK_SIDES.map((side) => h("button", { class: ui.tab === side ? "on" : "", title: `The ${SIDE_NAMES[side]} task list`, onclick: go(() => (ui.tab = side)) },
      `${SIDE_NAMES[side]} (${S.boards[side].tasks.filter((t) => t.status !== "Done").length})`)),
    h("button", { class: ui.tab === "overall" ? "on" : "", title: "The status of everything", onclick: go(() => (ui.tab = "overall")) }, "Overall"));
  $("pages").replaceChildren(...(ui.tab !== "overall" ? [] : Object.keys(SIDE_NAMES).map((side) =>
    h("button", { class: ui.side === side ? "on" : "", onclick: go(() => (ui.side = side)) }, SIDE_NAMES[side]))));
  $("uncommitted").hidden = !S.uncommitted;
  $("build").textContent = S.build || "";
  const main = $("main"), scroll = main.scrollTop;
  main.replaceChildren();
  if (ui.tab !== "overall") renderTasks(main, ui.tab);
  else (TREE_SIDES.includes(ui.side) ? renderTree : renderTable)(main, ui.side);
  main.scrollTop = scroll;
  renderDrawer();
}
$("me").value = localStorage.getItem("tasklist.me") || "";
$("me").addEventListener("change", (e) => { localStorage.setItem("tasklist.me", e.target.value.trim()); renderDrawer(); });
$("refresh").addEventListener("click", load);
window.addEventListener("focus", () => { if (!document.querySelector("[contenteditable]:focus, textarea:focus, input:focus")) load(); });
load();
