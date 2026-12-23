// The pages of the Web Management UI. The frame (bar, menu) comes from the web server; this fills in the page it says it is
// (body data-page): "instances", "updates", "players", "player-logs", "worlds", "console", "recovery" or "summary". The parts of the Server
// page BDS Manager sends are shown apart: its status on Summary, its updater on Updates, its restart settings on Recovery. The instance a page is about is chosen in its instance bar, kept in
// the address (?i=name) and remembered in this browser; it never changes what is open in BDS Manager on the PC.
// What BDS Manager says comes as a stream of events (/api/events): the instances, the palette, the sections of the Server
// page and console lines. What is asked goes as a POST with the anti-forgery token, and BDS Manager answers. Texts come
// from the language files, in a <script type="application/json"> of the page; what BDS Manager sends is in its language
// already. Everything from BDS Manager is put in as text, never as HTML.
"use strict";

const texts = JSON.parse(document.getElementById("texts").textContent);
const t = (key, values = {}) => (texts[key] ?? key).replace(/\{(\w+)\}/g, (m, name) => (name in values ? values[name] : m));
const body = document.body;
const token = body.dataset.token;
const page = body.dataset.page;
const app = document.getElementById("app");
let instances = [];
let palette = [];
let sections = []; // the Server page of the chosen instance, as BDS Manager sends it (shown in parts: see sectionsOf)
let worldsOf = [];  // the worlds of every instance: [{ name, worlds }], on the Worlds, Summary and Instances pages
let playersOf = []; // the players of every instance: [{ name, players }], on the Players and Summary pages
let playerLogs = []; // today's visits to every instance: [{ name, log }], on the Player Logs page
let consoleHelp = null; // the console box's kinds, colours, suggestions and words, in BDS Manager's language
let connected = false;
const working = new Set(); // "name/what" while a request is on its way

function el(tag, attrs = {}, ...children) {
  const node = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs)) {
    if (v === null || v === undefined || v === false) continue;
    if (k === "class") node.className = v;
    else if (k === "style") node.setAttribute("style", v);
    else if (k.startsWith("on")) node.addEventListener(k.slice(2), v);
    else node.setAttribute(k, v === true ? "" : v);
  }
  for (const child of children.flat(Infinity)) if (child !== null && child !== undefined && child !== false) node.append(child);
  return node;
}

// ─── The chosen instance ───
const remembered = (() => { try { return localStorage.getItem("bdsm-instance"); } catch { return null; } })();
let chosen = new URLSearchParams(location.search).get("i") || remembered || null;
const same = (a, b) => (a ?? "").toLowerCase() === (b ?? "").toLowerCase();
const current = () => instances.find((i) => same(i.name, chosen));

/** Makes this the instance of the page: in the address, in the menu's links and in this browser. */
function choose(name, quiet = false) {
  const changed = !same(name, chosen);
  chosen = name;
  try { localStorage.setItem("bdsm-instance", name); } catch { /* a private window: only for this page */ }
  const url = new URL(location.href);
  url.searchParams.set("i", name);
  history.replaceState(null, "", url);
  for (const link of document.querySelectorAll(".menu-item")) link.href = "/" + link.dataset.page + "?i=" + encodeURIComponent(name);
  if (changed && !quiet) { sections = []; render(); listen(); }
}

// ─── The colour of the instance the pages show: the menu wears it (remembered, so a page opens in it at once) ───
function showChosenColour(colour) {
  if (!colour) return;
  document.documentElement.style.setProperty("--chosen", colour);
  try { localStorage.setItem("bdsm-chosen-colour", colour); } catch { /* only for this page */ }
}
try { const c = localStorage.getItem("bdsm-chosen-colour"); if (c) document.documentElement.style.setProperty("--chosen", c); } catch { /* none yet */ }

// ─── The menu on a phone: the button left of "BDS Manager" opens it over the page, under the bar ───
const menuButton = document.querySelector(".menu-button");
const menuPanel = document.getElementById("menu");
function showMenu(open) {
  if (open) document.documentElement.style.setProperty("--top-h", document.querySelector(".top").getBoundingClientRect().bottom + "px");
  body.classList.toggle("menu-open", open);
  menuButton?.setAttribute("aria-expanded", open ? "true" : "false");
}
menuButton?.addEventListener("click", () => showMenu(!body.classList.contains("menu-open")));
document.addEventListener("click", (e) => { // a tap beside it closes it
  if (body.classList.contains("menu-open") && !menuPanel.contains(e.target) && !menuButton.contains(e.target)) showMenu(false);
});
document.addEventListener("keydown", (e) => { if (e.key === "Escape" && body.classList.contains("menu-open")) { showMenu(false); menuButton.focus(); } });
window.matchMedia("(min-width: 761px)").addEventListener("change", (m) => { if (m.matches) showMenu(false); }); // the sidebar again
window.addEventListener("pageshow", () => showMenu(false)); // back to a page kept by the browser

// ─── The frame: at most 1920 pixels of the screen wide, whatever Windows' scaling or the browser's zoom (at 150 %, 1280 of the page's) ───
function fitFrame() { document.documentElement.style.setProperty("--frame-max", Math.round(1920 / (window.devicePixelRatio || 1)) + "px"); }
fitFrame();
window.addEventListener("resize", fitFrame); // a zoom changes the ratio, and is a resize

// ─── Notices ───
const notice = el("p", { class: "notice hidden", role: "status" });
function say(text, tone = "") { // tone: "bad", "warn" or nothing
  notice.textContent = text;
  notice.className = "notice" + (tone ? " " + tone : "") + (text ? "" : " hidden");
}

// ─── Asking BDS Manager ───
function playersOnline(instance) {
  const n = parseInt(instance.players ?? "0", 10);
  return Number.isFinite(n) ? n : 0;
}

/**
 * Sends a request about an instance: path is "start", "stop", "restart", "command", "set" or "do"; data its JSON body.
 * confirmKey: asks first when players are online. Shows BDS Manager's answer.
 */
async function ask(instance, path, data, id, confirmKey) {
  if (confirmKey && playersOnline(instance) > 0 && !confirm(t(confirmKey, { players: instance.players, name: instance.name }))) return false;
  id = instance.name + "/" + (id ?? path);
  working.add(id);
  render();
  try {
    const response = await fetch("/api/instances/" + encodeURIComponent(instance.name) + "/" + path, {
      method: "POST",
      headers: { "X-BDSM-AF": token, ...(data !== undefined ? { "Content-Type": "application/json" } : {}) },
      body: data !== undefined ? JSON.stringify(data) : undefined,
      credentials: "same-origin",
    });
    if (response.status === 401 || response.redirected) { location.href = "/signin"; return false; }
    const answer = await response.json().catch(() => ({ ok: false, error: response.statusText }));
    if (!answer.ok) say(t("webui.failed", { error: answer.error ?? "" }), "bad");
    else if (answer.warning) say(t("webui.warning-" + answer.warning, { name: instance.name }), "warn"); // done, with something to know
    else say(answer.info ?? "");
    return answer.ok;
  } catch {
    say(t("webui.lost"), "bad");
    return false;
  } finally {
    working.delete(id);
    render();
  }
}

const isBusy = (instance, id) => working.has(instance.name + "/" + id);

// ─── Parts ───
/** The bar with the instance the page is about: its colour and a list to choose another. */
function instanceBar() {
  const select = el("select", { class: "field", id: "instance", "aria-label": t("webui.instance"), onchange: (e) => choose(e.target.value) },
    instances.map((i) => el("option", { value: i.name, selected: same(i.name, chosen) }, i.name)));
  const instance = current();
  return el("div", { class: "instance-bar" },
    el("label", { for: "instance" }, t("webui.instance")),
    instance ? el("span", { class: "swatch", style: "--accent:" + instance.colour, "aria-hidden": "true" }) : null,
    select);
}

/** The colours to choose from, under the swatch that was clicked. */
let paletteFor = null;
function paletteOf(instance) {
  if (!same(paletteFor, instance.name)) return null;
  return el("div", { class: "palette", role: "listbox", "aria-label": t("webui.colour") },
    palette.map((c) => el("button", {
      class: "palette-colour" + (c.index === instance.colourIndex ? " on" : ""), type: "button", title: c.name, "aria-label": c.name,
      style: "--accent:" + c.hex,
      onclick: async () => { paletteFor = null; await ask(instance, "set", { key: "colour", value: String(c.index) }, "colour"); },
    })));
}

/** An instance's card, as in Instance Management on the Server page. */
function card(instance, full) {
  const button = (action, cls, enabled, confirmKey) =>
    el("button", { class: "btn " + cls, type: "button", disabled: !enabled || isBusy(instance, action),
      onclick: () => ask(instance, action, undefined, action, confirmKey) },
      isBusy(instance, action) ? t("webui.busy") : t("webui." + action));
  const stateClass = instance.canRestart ? "state on" : instance.running || instance.starting || instance.restarting ? "state busy" : "state";
  const facts = [
    ["webui.players", instance.players],
    ["webui.world", instance.world],
    ["webui.version", instance.version],
    ...(full ? [["webui.auto-start", instance.autoStart ? t("webui.on") : t("webui.off")], ["webui.tcp", instance.tcp], ["webui.udp", instance.udp]] : []),
  ].filter(([, v]) => v);
  const index = instances.indexOf(instance);
  const viewing = same(instance.name, chosen);
  const folded = full && foldedCards().includes(instance.name.toLowerCase());
  // On the Instances page a click on the card (not on its buttons) makes it the instance the other pages show.
  const pick = full && !viewing ? (e) => { if (!e.target.closest("button, a, select, .palette")) { choose(instance.name); say(""); } } : null;
  return el("article", { class: "card" + (viewing ? " chosen" : "") + (pick ? " pickable" : "") + (folded ? " folded" : ""), style: "--accent:" + instance.colour,
      onclick: pick, title: pick ? t("webui.view-instance") : null, tabindex: pick ? "0" : null,
      onkeydown: pick ? (e) => { if ((e.key === "Enter" || e.key === " ") && e.target === e.currentTarget) { e.preventDefault(); pick(e); } } : null },
    full && instances.length > 1 && viewing ? el("span", { class: "viewing" }, t("webui.viewing")) : null,
    el("div", { class: "card-head" },
      full ? el("button", { class: "fold", type: "button", "aria-expanded": folded ? "false" : "true",
        title: t(folded ? "webui.unfold" : "webui.fold"), "aria-label": t(folded ? "webui.unfold" : "webui.fold"),
        onclick: () => { fold(instance.name, !folded); render(); } }, folded ? "▸" : "▾") : null,
      full
        ? el("button", { class: "swatch swatch-button", type: "button", title: t("webui.colour"), "aria-label": t("webui.colour"),
            onclick: () => { paletteFor = same(paletteFor, instance.name) ? null : instance.name; render(); } })
        : el("span", { class: "swatch", "aria-hidden": "true" }),
      el("h2", {}, instance.name),
      instance.upToDate ? el("span", { class: "chip green" }, t("webui.up-to-date")) : null),
    full ? paletteOf(instance) : null,
    instance.tags ? el("p", { class: "tags" }, instance.tags) : null,
    facts.length ? el("dl", {}, facts.map(([k, v]) => [el("dt", {}, t(k)), el("dd", {}, v)])) : null,
    el("p", { class: stateClass + " card-state" }, instance.state),
    el("div", { class: "actions" },
      instance.running ? button("stop", "red", instance.canStop, "webui.confirm-stop") : button("start", "green", instance.canStart),
      button("restart", "", instance.canRestart, "webui.confirm-restart"),
      full && instance.update ? el("button", { class: "btn green", type: "button", disabled: !instance.canUpdate || isBusy(instance, "installUpdate"),
        onclick: () => ask(instance, "do", { key: "installUpdate" }, "installUpdate", "webui.confirm-update") },
        t("webui.update-to", { version: instance.update })) : null,
      full ? el("a", { class: "btn", href: "/console?i=" + encodeURIComponent(instance.name), onclick: () => choose(instance.name, true) }, t("webui.console")) : null,
      full ? el("button", { class: "btn", type: "button", "aria-haspopup": "dialog", onclick: () => openWorlds(instance) }, t("webui.menu-worlds")) : null,
      full && instances.length > 1 ? el("span", { class: "move" },
        el("button", { class: "btn small", type: "button", disabled: index <= 0, title: t("webui.move-up"), "aria-label": t("webui.move-up"),
          onclick: () => ask(instance, "do", { key: "moveUp" }, "move") }, "▲"),
        el("button", { class: "btn small", type: "button", disabled: index >= instances.length - 1, title: t("webui.move-down"), "aria-label": t("webui.move-down"),
          onclick: () => ask(instance, "do", { key: "moveDown" }, "move") }, "▼")) : null));
}

/** What is folded shut, remembered in this browser (names in lower case): "bdsm-folded" the instance cards, "bdsm-folded-worlds" the world tiles ("instance/world"). */
function folds(store) { try { return JSON.parse(localStorage.getItem(store) ?? "[]"); } catch { return []; } }
function foldedCards() { return folds("bdsm-folded"); }
function fold(name, shut, store = "bdsm-folded") {
  const all = new Set(folds(store));
  if (shut) all.add(name.toLowerCase()); else all.delete(name.toLowerCase());
  try { localStorage.setItem(store, JSON.stringify([...all])); } catch { /* only for this page */ }
}

/** The slim bar over the console: the instance's state, and Start or Stop and Restart. */
function consoleBar(instance) {
  const button = (action, cls, enabled, confirmKey) =>
    el("button", { class: "btn small " + cls, type: "button", disabled: !enabled || isBusy(instance, action),
      onclick: () => ask(instance, action, undefined, action, confirmKey) },
      isBusy(instance, action) ? t("webui.busy") : t("webui." + action));
  const stateClass = instance.canRestart ? "state on" : instance.running || instance.starting || instance.restarting ? "state busy" : "state";
  return el("div", { class: "console-bar", style: "--accent:" + instance.colour },
    el("span", { class: stateClass }, instance.state),
    instance.players ? el("span", { class: "muted" }, t("webui.players") + ": " + instance.players) : null,
    el("span", { class: "console-bar-buttons" },
      instance.running ? button("stop", "red", instance.canStop, "webui.confirm-stop") : button("start", "green", instance.canStart),
      button("restart", "", instance.canRestart, "webui.confirm-restart")));
}

/** One control of a section, as BDS Manager describes it. */
function field(instance, f) {
  // Shown as chosen at once; back to what it was if BDS Manager doesn't take it.
  const set = async (value) => {
    const before = f.value;
    f.value = value;
    if (!await ask(instance, "set", { key: f.key, value }, "set-" + f.key)) { f.value = before; render(); }
  };
  const busy = isBusy(instance, "set-" + f.key);
  switch (f.kind) {
    case "switch":
      return el("label", { class: "switch-row" + (f.enabled ? "" : " off") },
        el("input", { type: "checkbox", class: "switch", checked: f.value === "true", disabled: !f.enabled || busy,
          onchange: (e) => set(e.target.checked ? "true" : "false") }),
        el("span", {}, f.label));
    case "choice":
      return el("label", { class: "choice-row" + (f.enabled ? "" : " off") },
        el("span", {}, f.label),
        el("select", { class: "field", disabled: !f.enabled || busy, onchange: (e) => set(e.target.value) },
          f.options.map((o) => el("option", { value: o.value, selected: o.value === f.value }, o.label))));
    case "duration": {
      const [number, unit] = (f.value ?? "1|0").split("|");
      const amount = el("input", { class: "field number", type: "number", min: unit === "0" ? f.min : 1, max: 999, value: number,
        disabled: !f.enabled || busy, "aria-label": f.label || t("webui.amount") });
      const units = el("select", { class: "field", disabled: !f.enabled || busy, "aria-label": t("webui.unit") },
        f.options.map((o) => el("option", { value: o.value, selected: o.value === unit }, o.label)));
      const send = () => {
        let n = parseInt(amount.value, 10);
        const least = units.value === "0" ? f.min : 1;
        if (!Number.isFinite(n) || n < least) n = least;
        if (n > 999) n = 999;
        amount.value = n;
        if (`${n}|${units.value}` !== f.value) set(`${n}|${units.value}`);
      };
      amount.addEventListener("change", send);
      units.addEventListener("change", send);
      return el("div", { class: "duration-row" + (f.enabled ? "" : " off") }, amount, units);
    }
    case "button":
      return el("button", { class: "btn" + (f.value === "primary" ? " green" : f.value === "danger" ? " red" : ""), type: "button",
        disabled: !f.enabled || isBusy(instance, "do-" + f.key),
        onclick: () => ask(instance, "do", { key: f.key }, "do-" + f.key, f.confirmPlayers ? "webui.confirm-update" : undefined) },
        isBusy(instance, "do-" + f.key) ? t("webui.busy") : f.label);
    default:
      return null;
  }
}

/** The sections of the Server page that each page shows. */
const sectionsOf = { summary: ["status"], updates: ["updater"], recovery: ["keep-running"] };
/** A section of the Server page: folds open and shut like BDS Manager's; only the updater is open when the page opens. Edged in the instance's colour. */
const openSections = new Set(["updater"]);
function section(instance, s) {
  const buttons = s.fields.filter((f) => f.kind === "button");
  const controls = s.fields.filter((f) => f.kind !== "button");
  const box = el("details", { class: "section", open: openSections.has(s.key), style: "--accent:" + instance.colour,
    ontoggle: (e) => { if (e.target.open) openSections.add(s.key); else openSections.delete(s.key); } },
    el("summary", {}, el("span", { class: "section-name" }, s.title), s.summary ? el("span", { class: "section-summary" }, s.summary) : null),
    el("div", { class: "section-body" },
      s.rows.length ? el("dl", { class: "rows" }, s.rows.map((r) => [el("dt", {}, r.label), el("dd", { class: r.tone ? "tone-" + r.tone : null }, r.value)])) : null,
      buttons.length ? el("div", { class: "actions" }, buttons.map((f) => field(instance, f))) : null,
      controls.length ? el("div", { class: "controls" }, controls.map((f) => field(instance, f))) : null));
  return box;
}


// ─── The Summary page: a tile for each page, with what is going on there ───
const glyphs = { instances: "▦", updates: "⇩", players: "☺", worlds: "◈", console: ">_", recovery: "⟳" };
/** A tile: all of it opens the page, except a control in it (the instance picker). */
function summaryTile(name, lines, control) {
  const href = "/" + name + (chosen ? "?i=" + encodeURIComponent(chosen) : "");
  return el("div", { class: "tile", onclick: (e) => { if (!e.target.closest("select, a")) location.href = href; } },
    el("span", { class: "tile-glyph", "aria-hidden": "true" }, glyphs[name]),
    el("span", { class: "tile-text" },
      el("span", { class: "tile-head" }, el("a", { class: "tile-title", href }, t("webui.menu-" + name)), control),
      el("span", { class: "tile-about" }, t("webui.summary-" + name)),
      lines.filter(Boolean).map((l) => (typeof l === "string" ? el("span", { class: "tile-line" }, l) : l))));
}
/** The instance the status, and the Updates, Console and Recovery tiles (and pages), are about. */
function summaryPicker() {
  return el("select", { class: "field tile-picker", "aria-label": t("webui.instance"), title: t("webui.instance"),
    onchange: (e) => { choose(e.target.value); e.target.blur(); } },
    instances.map((i) => el("option", { value: i.name, selected: same(i.name, chosen) }, i.name)));
}
function summary() {
  const instance = current();
  const running = instances.filter((i) => i.running);
  const worldCount = worldsOf.reduce((n, i) => n + i.worlds.length, 0);
  const runningWorlds = worldsOf.flatMap((i) => i.worlds.filter((w) => w.running).map((w) => ({ w, i: instances.find((x) => same(x.name, i.name)) })));
  const dots = el("span", { class: "tile-dots" }, instances.map((i) =>
    el("span", { class: "swatch" + (i.running ? "" : " dim"), style: "--accent:" + i.colour, title: i.name + ": " + i.state })));
  // Restart and Recovery Settings, as the Recovery tile tells them: the daily restart, if it is on.
  const recovery = sections.find((s) => s.key === "keep-running")?.fields ?? [];
  const daily = recovery.find((f) => f.key === "dailyRestart");
  const time = recovery.find((f) => f.key === "restartTime");
  const status = sections.filter((s) => s.key === "status");
  return [status.length ? el("div", { class: "server-page summary-status" }, status.map((s) => section(instance, s))) : null,
    el("div", { class: "tiles" },
    summaryTile("instances", [t("webui.running-of", { running: running.length, total: instances.length }), dots], summaryPicker()),
    summaryTile("updates", [
      el("span", { class: "tile-line" }, el("span", { class: "swatch", style: "--accent:" + instance.colour }), " ", instance.name),
      instance.version ? t("webui.version") + ": " + instance.version : null,
      instance.update ? el("span", { class: "tile-line tone-green" }, t("webui.update-to", { version: instance.update }))
        : instance.upToDate ? t("webui.up-to-date") : null]),
    summaryTile("players", [
      t("webui.online-count", { count: playersOf.reduce((n, i) => n + i.players.filter((p) => p.online).length, 0) }),
      playersOf.flatMap((i) => i.players.filter((p) => p.online).slice(0, 6).map((p) => el("span", { class: "tile-line" },
        el("span", { class: "swatch", style: "--accent:" + (instances.find((x) => same(x.name, i.name))?.colour ?? "") }), " ", p.name)))]),
    summaryTile("worlds", [
      t("webui.worlds-count", { count: worldCount }),
      runningWorlds.map(({ w, i }) => el("span", { class: "tile-line" },
        el("span", { class: "swatch", style: "--accent:" + (i?.colour ?? "") }), " ", w.name)),
    ]),
    summaryTile("console", [
      el("span", { class: "tile-line" }, el("span", { class: "swatch", style: "--accent:" + instance.colour }), " ", instance.name + ": ",
        el("span", { class: instance.canRestart ? "tone-green" : "" }, instance.state)),
      instance.players ? t("webui.players") + ": " + instance.players : null]),
    summaryTile("recovery", [
      el("span", { class: "tile-line" }, el("span", { class: "swatch", style: "--accent:" + instance.colour }), " ", instance.name),
      daily?.value === "true" ? daily.label + " " + (time?.options?.find((o) => o.value === time.value)?.label ?? "") : null]))];
}


// ─── Panels that fold open and shut, as the Server page's sections; open or shut as they were left while the page is open ───
const panelsOpen = { "worlds-online": true, "worlds-offline": false, "players-online": true, "players-offline": false };
function foldPanel(key, title, count, body) {
  return el("details", { class: "section fold-panel", open: panelsOpen[key], ontoggle: (e) => { panelsOpen[key] = e.target.open; } },
    el("summary", {}, el("span", { class: "section-name" }, title + " (" + count + ")")),
    el("div", { class: "section-body" }, body));
}

// ─── The Players page: an Online panel with who is on every instance, then an Offline one with who is on an allowlist ───
/** One player: a bar in their instance's colour, the name, online or not, the instance and the facts. */
function playerRow(instance, p) {
  return el("li", { class: "player" + (p.online ? " online" : " offline"), style: "--accent:" + instance.colour },
    el("span", { class: "player-name" }, p.name),
    el("span", { class: "chip" + (p.online ? " green" : "") }, p.status),
    el("span", { class: "player-instance" }, el("span", { class: "swatch", "aria-hidden": "true" }), instance.name),
    p.rows.length ? el("dl", { class: "player-facts" }, p.rows.map((r) => el("div", {}, el("dt", {}, r.label), el("dd", {}, r.value)))) : null);
}
function playersPage() {
  if (playersOf.length === 0) return [el("p", { class: "notice" }, t("webui.waiting"))];
  const all = playersOf.flatMap(({ name, players }) => {
    const instance = instances.find((i) => same(i.name, name));
    return instance ? players.map((p) => ({ instance, p })) : [];
  });
  const byInstance = (a, b) => instances.indexOf(a.instance) - instances.indexOf(b.instance);
  const online = all.filter(({ p }) => p.online).sort(byInstance);
  const offline = all.filter(({ p }) => !p.online).sort(byInstance);
  // In Online, an instance with nobody on it says so.
  const nobody = instances.filter((i) => !online.some(({ instance }) => instance === i));
  const rows = (list) => list.map(({ instance, p }) => playerRow(instance, p));
  return [el("div", { class: "server-page" },
    foldPanel("players-online", t("webui.players-online"), online.length, [
      online.length ? el("ul", { class: "players" }, rows(online)) : null,
      nobody.length ? el("ul", { class: "players none" }, nobody.map((i) =>
        el("li", { class: "player nobody", style: "--accent:" + i.colour },
          el("span", { class: "player-instance" }, el("span", { class: "swatch", "aria-hidden": "true" }), i.name),
          el("span", { class: "muted" }, t("webui.no-users"))))) : null]),
    foldPanel("players-offline", t("webui.players-offline"), offline.length,
      offline.length ? el("ul", { class: "players" }, rows(offline)) : el("p", { class: "muted" }, t("webui.no-offline-players"))))];
}

// ─── The Player Logs page: today's visits to every instance (or the one chosen), the newest first ───
let logsOf = ""; // the instance whose visits are shown; "" for all
function playerLogsPage() {
  if (playerLogs.length === 0) return [el("p", { class: "notice" }, t("webui.waiting"))];
  if (!instances.some((i) => i.name === logsOf)) logsOf = ""; // it is gone
  const shown = playerLogs.map(({ name, log }) => ({ instance: instances.find((i) => same(i.name, name)), log }))
    .filter(({ instance }) => instance && (!logsOf || instance.name === logsOf));
  const visits = shown.flatMap(({ instance, log }) => log.visits.map((v) => ({ instance, v }))).sort((a, b) => b.v.at - a.v.at);
  const off = shown.filter(({ log }) => !log.kept);
  return [el("div", { class: "log-head" },
    el("span", { class: "log-day" }, t("webui.logs-today", { date: playerLogs[0].log.day })),
    el("span", { class: "muted" }, t("webui.logs-count", { visits: visits.length, players: new Set(visits.map(({ v }) => v.name)).size })),
    instances.length > 1 ? el("select", { class: "field log-picker", "aria-label": t("webui.instance"),
      onchange: (e) => { logsOf = e.target.value; e.target.blur(); render(); } },
      el("option", { value: "", selected: !logsOf }, t("webui.all-instances")),
      instances.map((i) => el("option", { value: i.name, selected: i.name === logsOf }, i.name))) : null),
  off.length ? el("p", { class: "muted" }, t("webui.logs-off", { names: off.map(({ instance }) => instance.name).join(", ") })) : null,
  visits.length ? el("ul", { class: "players log-list" }, visits.map(({ instance, v }) => playerRow(instance, v)))
    : el("p", { class: "notice" }, t("webui.logs-none"))];
}

// ─── The Worlds page: a tile for each world of each instance, in the instance's colour, in an Online and an Offline panel ───
/** Starts the instance with this world: another world is loaded first, and a running server is stopped for that. */
async function startWorld(instance, world) {
  if (instance.running) {
    const key = playersOnline(instance) > 0 ? "webui.confirm-switch-players" : "webui.confirm-switch-world";
    if (!confirm(t(key, { name: instance.name, world: world.name, players: instance.players }))) return;
  }
  await ask(instance, "do", { key: "startWorld", value: world.name }, "world/" + world.name);
}
/** Stops the world's server; asks first when players are online, as the Stop of an instance does. */
const stopWorld = (instance) => ask(instance, "stop", undefined, "stop", "webui.confirm-stop");
/** Where a world is: busy (asked, no answer yet), starting (the active world while its instance starts or restarts), live, and whether it can be started. */
function worldState(instance, world) {
  const busy = isBusy(instance, "world/" + world.name) || (world.running && isBusy(instance, "stop"));
  const starting = world.active && (instance.starting || instance.restarting || (instance.running && !instance.canRestart));
  const live = world.running && !starting;
  const canPlay = !live && !starting && !busy && (instance.canStart || instance.canStop);
  return { busy, starting, live, canPlay };
}
function worldTile(instance, world) {
  const { busy, starting, live, canPlay } = worldState(instance, world);
  const startLabel = t("webui.start-world", { world: world.name });
  const stopLabel = t("webui.stop-world", { world: world.name });
  const id = instance.name + "/" + world.name;
  const folded = folds("bdsm-folded-worlds").includes(id.toLowerCase());
  // Top right: how it is (Running), or what it is doing (starting, stopping, a request on its way).
  const status = busy ? el("span", { class: "world-wait" }, t("webui.busy"))
    : starting ? el("span", { class: "world-wait" }, instance.state)
    : live ? el("span", { class: "world-live" }, world.status)
    : world.status ? el("span", { class: "chip" }, world.status) : null;
  return el("article", { class: "world" + (live || starting ? " live" : " offline") + (folded ? " folded" : ""), style: "--accent:" + instance.colour },
    el("div", { class: "world-body" },
      el("div", { class: "card-head" },
        el("button", { class: "fold", type: "button", "aria-expanded": folded ? "false" : "true",
          title: t(folded ? "webui.unfold" : "webui.fold"), "aria-label": t(folded ? "webui.unfold" : "webui.fold"),
          onclick: () => { fold(id, !folded, "bdsm-folded-worlds"); render(); } }, folded ? "▸" : "▾"),
        folded ? el("span", { class: "swatch", title: instance.name }) : null,
        el("h2", {}, world.name),
        status),
      el("p", { class: "world-instance" }, el("span", { class: "swatch", "aria-hidden": "true" }), instance.name),
      world.rows.length ? el("dl", {}, world.rows.map((r) => [el("dt", {}, r.label), el("dd", {}, r.value)])) : null,
      el("div", { class: "actions" },
        live || (starting && world.active)
          ? el("button", { class: "btn small red", type: "button", disabled: !instance.canStop || busy, "aria-label": stopLabel,
              onclick: () => stopWorld(instance) }, "■ " + t("webui.stop"))
          : el("button", { class: "btn small green", type: "button", disabled: !canPlay, "aria-label": startLabel,
              onclick: () => startWorld(instance, world) }, "▶ " + t("webui.start")))));
}
/** A panel of the Worlds page: Online open and Offline shut when the page opens. */
const worldPanel = (key, tiles, empty) => foldPanel("worlds-" + key, t("webui.worlds-" + key), tiles.length, tiles.length
  ? el("div", { class: "worlds" }, tiles.map(({ instance, w }) => worldTile(instance, w)))
  : el("p", { class: "muted" }, t(empty)));
function worldsPage() {
  if (worldsOf.length === 0) return [el("p", { class: "notice" }, t("webui.waiting"))];
  // Every world of every instance, in the order of the instances (each instance's active world first).
  const tiles = worldsOf.flatMap(({ name, worlds }) => {
    const instance = instances.find((i) => same(i.name, name));
    return instance ? worlds.map((w) => ({ instance, w })) : [];
  });
  if (tiles.length === 0) return [el("p", { class: "notice" }, t("webui.no-worlds"))];
  tiles.sort((a, b) => instances.indexOf(a.instance) - instances.indexOf(b.instance) || (b.w.active ? 1 : 0) - (a.w.active ? 1 : 0));
  // Online: running, or on its way (its instance starting, restarting or stopping).
  const isOnline = ({ instance, w }) => { const s = worldState(instance, w); return s.live || s.starting; };
  const legend = instances.length > 1 ? el("div", { class: "legend" }, instances.map((i) =>
    el("span", { class: "legend-item" + (i.running ? "" : " dim") }, el("span", { class: "swatch", style: "--accent:" + i.colour }), i.name))) : null;
  // Fold all or unfold all: a compact list of the worlds, or every tile with its facts.
  const ids = tiles.map(({ instance, w }) => (instance.name + "/" + w.name).toLowerCase());
  const shut = folds("bdsm-folded-worlds");
  const foldAll = (fold) => {
    const all = new Set(shut);
    for (const id of ids) if (fold) all.add(id); else all.delete(id);
    try { localStorage.setItem("bdsm-folded-worlds", JSON.stringify([...all])); } catch { /* only for this page */ }
    render();
  };
  const tools = tiles.length > 1 ? el("span", { class: "fold-all" },
    el("button", { class: "btn small", type: "button", disabled: ids.every((id) => shut.includes(id)), onclick: () => foldAll(true) }, "▸ " + t("webui.fold-all")),
    el("button", { class: "btn small", type: "button", disabled: !ids.some((id) => shut.includes(id)), onclick: () => foldAll(false) }, "▾ " + t("webui.unfold-all"))) : null;
  return [el("div", { class: "worlds-bar" }, legend, tools),
    el("div", { class: "server-page" },
      worldPanel("online", tiles.filter(isOnline), "webui.no-online-worlds"),
      worldPanel("offline", tiles.filter((x) => !isOnline(x)), "webui.no-offline-worlds"))];
}

// ─── The Worlds pop-up of an instance card (Instances page): the instance's worlds, to start one or stop the one running ───
const worldsDialog = el("dialog", { class: "worlds-dialog", "aria-labelledby": "worlds-dialog-title" });
let worldsDialogFor = null; // the instance it is open for
worldsDialog.addEventListener("close", () => { worldsDialogFor = null; });
worldsDialog.addEventListener("click", (e) => { if (e.target === worldsDialog) worldsDialog.close(); }); // a click on the shade around it
function openWorlds(instance) {
  worldsDialogFor = instance.name;
  showWorldsDialog();
  if (!worldsDialog.open) worldsDialog.showModal();
  worldsDialog.querySelector(".world-row .btn:not([disabled])")?.focus();
}
function worldRow(instance, world) {
  const { busy, starting, live, canPlay } = worldState(instance, world);
  const stop = live || (starting && world.active);
  const key = "world:" + world.name;
  return el("li", { class: "world-row" + (live ? " live" : "") },
    el("div", { class: "world-row-name" },
      el("span", { class: "world-row-title" }, world.name),
      world.status ? el("span", { class: "chip" + (live ? " green" : "") }, world.status) : null),
    stop
      ? el("button", { class: "btn small red", type: "button", "data-key": key, disabled: !instance.canStop || busy,
          "aria-label": t("webui.stop-world", { world: world.name }), onclick: () => stopWorld(instance) }, "■ " + (busy ? t("webui.busy") : t("webui.stop")))
      : el("button", { class: "btn small green", type: "button", "data-key": key, disabled: !canPlay,
          "aria-label": t("webui.start-world", { world: world.name }), onclick: () => startWorld(instance, world) }, "▶ " + (busy ? t("webui.busy") : t("webui.start"))));
}
/** Fills the pop-up in again (whenever the instances or their worlds change), keeping the focus on the same button. */
function showWorldsDialog() {
  if (!worldsDialogFor) return;
  const instance = instances.find((i) => same(i.name, worldsDialogFor));
  if (!instance) { worldsDialog.close(); return; }
  const focused = worldsDialog.contains(document.activeElement) ? document.activeElement.dataset.key : null;
  const worlds = worldsOf.find((w) => same(w.name, instance.name))?.worlds;
  const stateClass = instance.canRestart ? "state on" : instance.running || instance.starting || instance.restarting ? "state busy" : "state";
  // Running first, then the active world, then the rest as BDS Manager lists them.
  const rank = (w) => (w.running ? 0 : w.active ? 1 : 2);
  worldsDialog.style.setProperty("--accent", instance.colour);
  worldsDialog.replaceChildren(el("div", { class: "dialog-box" },
    el("div", { class: "dialog-head" },
      el("span", { class: "swatch", "aria-hidden": "true" }),
      el("h2", { id: "worlds-dialog-title" }, t("webui.worlds-of", { name: instance.name })),
      el("button", { class: "btn small dialog-close", type: "button", "data-key": "close", title: t("webui.close"), "aria-label": t("webui.close"),
        onclick: () => worldsDialog.close() }, "✕")),
    el("p", { class: stateClass + " dialog-state" }, instance.state),
    worlds === undefined ? el("p", { class: "notice" }, t("webui.waiting"))
      : worlds.length === 0 ? el("p", { class: "notice" }, t("webui.no-worlds"))
      : el("ul", { class: "world-list" }, [...worlds].sort((a, b) => rank(a) - rank(b)).map((w) => worldRow(instance, w)))));
  if (focused) (worldsDialog.querySelector(`[data-key="${CSS.escape(focused)}"]:not([disabled])`) ?? worldsDialog.querySelector(".dialog-close")).focus();
}

// ─── The pages ───
const bar = el("div");      // the instance bar, or nothing (not "top": window.top can't be declared again, and the script would stop)
const content = el("div");  // what the page shows
const log = el("pre", { id: "log", "aria-live": "off" });

// The console's box, as BDS Manager's: what kind of input (a command, or a message for the players), its colour, who it is for.
const commandBox = el("input", { class: "field", type: "text", name: "command", autocomplete: "off", spellcheck: "false", maxlength: "500",
  list: "suggestions", placeholder: t("webui.command-placeholder"), "aria-label": t("webui.command") });
const suggestions = el("datalist", { id: "suggestions" });
const sendButton = el("button", { class: "btn green", type: "submit" }, t("webui.send"));
const kindList = el("select", { class: "field tool", "aria-label": t("webui.command") });
const toList = el("select", { class: "field tool" });
const colourButton = el("button", { class: "btn tool-button", type: "button", "aria-haspopup": "true" });
const colourMenu = el("div", { class: "colours hidden", role: "listbox" });
const stored = (key, fallback) => { try { return localStorage.getItem(key) ?? fallback; } catch { return fallback; } };
const store = (key, value) => { try { localStorage.setItem(key, value); } catch { /* only for this page */ } };
let kind = stored("bdsm-kind", "console");
let colour = stored("bdsm-colour", "");
let to = null; // a player who is online, or everyone
const commandHistory = (() => { try { return JSON.parse(localStorage.getItem("bdsm-history") ?? "[]"); } catch { return []; } })(); // not "history": the browser's
let historyAt = commandHistory.length;
const kindOf = () => consoleHelp?.kinds.find((k) => k.key === kind) ?? consoleHelp?.kinds[0];

/** The kinds, colours and words, once BDS Manager sent them (and again when its language changes). */
function showConsoleTools() {
  if (page !== "console" || !consoleHelp) return;
  log.classList.toggle("light", !consoleHelp.dark); // as BDS Manager's console: dark or light, as chosen on its Logs page
  if (!consoleHelp.kinds.some((k) => k.key === kind)) kind = "console";
  kindList.replaceChildren(...consoleHelp.kinds.map((k) => el("option", { value: k.key, selected: k.key === kind, title: k.about }, k.name)));
  kindList.title = consoleHelp.words.kind;
  kindList.setAttribute("aria-label", consoleHelp.words.kind);
  toList.title = consoleHelp.words.toAbout;
  toList.setAttribute("aria-label", consoleHelp.words.toAbout);
  colourButton.title = consoleHelp.words.colourOf;
  colourMenu.setAttribute("aria-label", consoleHelp.words.colourOf);
  colourMenu.replaceChildren(
    el("button", { class: "colour-none" + (colour ? "" : " on"), type: "button", onclick: () => pickColour("") }, consoleHelp.words.noColour),
    ...consoleHelp.colours.map((c) => {
      const code = c.index.toString(16);
      return el("button", { class: "colour mc-bg-" + code + (code === colour ? " on" : ""), type: "button", title: c.name, "aria-label": c.name,
        onclick: () => pickColour(code) });
    }));
  showKind();
}
function pickColour(code) {
  colour = code;
  store("bdsm-colour", code);
  colourMenu.classList.add("hidden");
  showConsoleTools();
  commandBox.focus();
}
/** The chosen kind in the box: its hint, whether it has a colour and a "To:", and what is suggested while typing. */
function showKind() {
  const k = kindOf();
  if (!k) return;
  commandBox.placeholder = k.placeholder;
  colourButton.classList.toggle("hidden", !k.hasColour);
  toList.classList.toggle("hidden", !k.hasTo);
  if (!k.hasColour) colourMenu.classList.add("hidden");
  const named = consoleHelp.colours.find((c) => c.index.toString(16) === colour);
  colourButton.replaceChildren(...[named ? el("span", { class: "colour-swatch mc-bg-" + colour }) : null,
    (named ? named.name : consoleHelp.words.colour) + " ▾"].filter(Boolean));
  showPlayers();
}
/** Who is online, for "To:" and the suggestions. Not while the list is open. */
let playersShown = null;
function showPlayers() {
  const instance = current();
  const k = kindOf();
  if (!k || !instance) return;
  const online = instance.online ?? [];
  if (to && !online.includes(to)) to = null; // gone
  const key = JSON.stringify([kind, online, to]);
  if (key === playersShown) return;
  playersShown = key;
  if (document.activeElement !== toList) {
    toList.replaceChildren(
      el("option", { value: "", selected: !to }, consoleHelp.words.to.replace("{to}", consoleHelp.words.everyone)),
      ...online.map((n) => el("option", { value: n, selected: n === to }, consoleHelp.words.to.replace("{to}", n))),
      ...(online.length ? [] : [el("option", { value: "", disabled: true }, consoleHelp.words.nobody)]));
  }
  // A command gets the game rules and the commands for a player suggested; a message the players after an "@".
  const offered = k.key === "console"
    ? [...consoleHelp.suggestions, ...online.flatMap((n) => {
        const target = n.includes(" ") ? `"${n}"` : n;
        return [`w ${target} `, `tell ${target} `, `msg ${target} `, `title ${target} title `];
      })]
    : online.map((n) => "@" + n + " ");
  suggestions.replaceChildren(...offered.map((s) => el("option", { value: s })));
}

function render() {
  // A control that is being used keeps its place: the next change from BDS Manager redraws it.
  if (document.activeElement?.matches?.("input.number, select.field:not(#instance)") && content.contains(document.activeElement)) return;
  if (!connected) { bar.replaceChildren(); content.replaceChildren(el("p", { class: "notice" }, t("webui.waiting"))); return; }
  if (instances.length === 0) { bar.replaceChildren(); content.replaceChildren(el("p", { class: "notice" }, t("webui.no-instances"))); return; }
  if (!current()) choose(instances[0].name, true); // the remembered one is gone (deleted, renamed): the first one
  showChosenColour(current().colour);
  // The Instances, Players, Player Logs, Worlds and Summary pages are about all of them: no instance bar there (Summary has its picker in a tile).
  bar.replaceChildren(page === "instances" || page === "worlds" || page === "players" || page === "player-logs" ? el("p", { class: "running-of" }, t("webui.running-of",
    { running: instances.filter((i) => i.running).length, total: instances.length })) : page === "summary" ? "" : instanceBar());
  const instance = current();
  if (page === "summary") {
    content.replaceChildren(...summary().filter(Boolean));
  } else if (page === "instances") {
    content.replaceChildren(el("div", { class: "cards" }, instances.map((i) => card(i, true))));
    showWorldsDialog();
  } else if (page === "updates" || page === "recovery") {
    const shown = sections.filter((s) => sectionsOf[page].includes(s.key));
    content.replaceChildren(el("div", { class: "server-page" },
      shown.length ? shown.map((s) => section(instance, s)) : el("p", { class: "notice" }, t("webui.waiting"))));
  } else if (page === "players") {
    content.replaceChildren(...playersPage());
  } else if (page === "player-logs") {
    content.replaceChildren(...playerLogsPage().filter(Boolean));
  } else if (page === "console") {
    content.replaceChildren(consoleBar(instance));
    commandBox.disabled = !instance.running;
    sendButton.disabled = !instance.running || isBusy(instance, "command");
    showPlayers();
  } else {
    content.replaceChildren(...worldsPage().filter(Boolean));
  }
}

function build() {
  const title = el("h1", {}, t("webui.menu-" + page));
  if (page === "console") {
    kindList.addEventListener("change", () => { kind = kindList.value; store("bdsm-kind", kind); playersShown = null; showKind(); commandBox.focus(); });
    toList.addEventListener("change", () => { to = toList.value || null; playersShown = null; commandBox.focus(); });
    toList.addEventListener("blur", () => { playersShown = null; showPlayers(); }); // what changed while it was open
    colourButton.addEventListener("click", () => colourMenu.classList.toggle("hidden"));
    document.addEventListener("keydown", (e) => { if (e.key === "Escape") colourMenu.classList.add("hidden"); });
    const form = el("form", { class: "command" },
      el("div", { class: "tools" }, kindList, el("span", { class: "colour-pick" }, colourButton, colourMenu), toList),
      el("div", { class: "line" }, commandBox, sendButton), suggestions);
    form.addEventListener("submit", async (e) => {
      e.preventDefault();
      const command = commandBox.value.trim();
      const instance = current();
      if (!command || !instance) return;
      const k = kindOf();
      const data = { command, kind: k?.key ?? "console", colour: k?.hasColour && colour ? colour : null, to: k?.hasTo ? to : null };
      if (await ask(instance, "command", data)) {
        if (commandHistory[commandHistory.length - 1] !== command) commandHistory.push(command);
        while (commandHistory.length > 50) commandHistory.shift();
        try { localStorage.setItem("bdsm-history", JSON.stringify(commandHistory)); } catch { /* only for this page */ }
        historyAt = commandHistory.length;
        commandBox.value = "";
      }
      commandBox.focus();
    });
    // Up and Down bring back what was sent before, while the box is empty or shows one of those.
    commandBox.addEventListener("keydown", (e) => {
      if (e.key !== "ArrowUp" && e.key !== "ArrowDown") return;
      if (commandBox.value && !commandHistory.includes(commandBox.value)) return; // the arrows are for the suggestions then
      e.preventDefault();
      if (e.key === "ArrowUp" && historyAt > 0) commandBox.value = commandHistory[--historyAt];
      else if (e.key === "ArrowDown" && historyAt < commandHistory.length) commandBox.value = commandHistory[++historyAt] ?? "";
    });
    app.append(el("div", { class: "title" }, title), bar, notice, el("div", { class: "console-page" }, content, log, form));
  } else {
    app.append(el("div", { class: "title" }, title), bar, notice, content);
    if (page === "instances") document.body.append(worldsDialog);
  }
  if (chosen) choose(chosen, true);
  render();
}

// Minecraft's colour codes: § and a letter colours the rest of the line (in a tellraw, the rest of its text), §r ends it.
// Styles such as bold are left out. As BDS Manager's console shows them (ConsoleInput.Runs).
const colourCodes = "0123456789abcdef";
function runs(line) {
  const out = [];
  let part = "", colour = null;
  const end = () => { if (part) out.push([part, colour]); part = ""; };
  const json = line.includes('"rawtext"');
  let inString = false, escaped = false, colourInString = false;
  for (let i = 0; i < line.length; i++) {
    const c = line[i];
    if (json && c === '"' && !escaped) {
      if (inString && colourInString) { end(); colour = null; }
      inString = !inString;
      colourInString = false;
    }
    escaped = json && inString && c === "\\" && !escaped;
    if (c !== "§" || i + 1 >= line.length) { part += c; continue; }
    const code = line[++i].toLowerCase();
    if (colourCodes.includes(code)) { end(); colour = code; colourInString = inString; }
    else if (code === "r") { end(); colour = null; }
  }
  end();
  return out;
}
const lineOf = (line) => el("span", {}, runs(line).map(([text, code]) => (code ? el("span", { class: "mc-" + code }, text) : text)), "\n");
function addLines(lines, reset) {
  const atBottom = log.scrollHeight - log.scrollTop - log.clientHeight < 40;
  if (reset) log.textContent = "";
  log.append(...lines.map(lineOf));
  while (log.childNodes.length > 1500) log.firstChild.remove();
  if (atBottom || reset) log.scrollTop = log.scrollHeight;
}

// ─── The stream of events ───
let events = null;
let listeningFor = undefined;
const wanted = () => (page in sectionsOf || page === "console" ? chosen : null); // the pages that need one instance's Server page or console
function listen() {
  const want = wanted();
  if (events && listeningFor === want) return;
  events?.close();
  listeningFor = want;
  events = new EventSource("/api/events" + (want ? "?instance=" + encodeURIComponent(want) + "&page=" + page
    : page === "worlds" || page === "summary" || page === "players" || page === "player-logs" || page === "instances" ? "?page=" + page : ""));
  events.addEventListener("settings", (e) => {
    const data = JSON.parse(e.data);
    palette = data.palette ?? [];
    if (JSON.stringify(data.consoleHelp) !== JSON.stringify(consoleHelp)) { consoleHelp = data.consoleHelp ?? null; showConsoleTools(); }
  });
  events.addEventListener("instances", (e) => {
    const data = JSON.parse(e.data);
    connected = data.connected;
    instances = data.instances;
    if (notice.textContent === t("webui.lost")) say("");
    render();
    if (listeningFor !== wanted()) listen(); // the first instance, once the instances say which one that is
  });
  events.addEventListener("page", (e) => { sections = JSON.parse(e.data).sections ?? []; render(); });
  events.addEventListener("worlds", (e) => { worldsOf = JSON.parse(e.data).instances ?? []; render(); });
  events.addEventListener("players", (e) => { playersOf = JSON.parse(e.data).instances ?? []; render(); });
  events.addEventListener("playerlogs", (e) => { playerLogs = JSON.parse(e.data).instances ?? []; render(); });
  events.addEventListener("console", (e) => {
    const data = JSON.parse(e.data);
    addLines(data.lines, data.reset);
  });
  events.onerror = () => say(t("webui.lost"), "bad"); // the browser tries again by itself
}

build();
listen();
