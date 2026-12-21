// The pages of the Web Management UI. The frame (bar, menu) comes from the web server; this fills in the page it says it is
// (body data-page): "server", "console" or "worlds". The instance a page is about is chosen in its instance bar, kept in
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
let sections = []; // the Server page of the chosen instance, as BDS Manager sends it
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
  return el("article", { class: "card" + (same(instance.name, chosen) ? " chosen" : ""), style: "--accent:" + instance.colour },
    el("div", { class: "card-head" },
      full
        ? el("button", { class: "swatch swatch-button", type: "button", title: t("webui.colour"), "aria-label": t("webui.colour"),
            onclick: () => { paletteFor = same(paletteFor, instance.name) ? null : instance.name; render(); } })
        : el("span", { class: "swatch", "aria-hidden": "true" }),
      el("h2", {}, instance.name),
      instance.upToDate ? el("span", { class: "chip green" }, t("webui.up-to-date")) : null,
      el("span", { class: stateClass }, instance.state)),
    full ? paletteOf(instance) : null,
    instance.tags ? el("p", { class: "tags" }, instance.tags) : null,
    facts.length ? el("dl", {}, facts.map(([k, v]) => [el("dt", {}, t(k)), el("dd", {}, v)])) : null,
    el("div", { class: "actions" },
      instance.running ? button("stop", "red", instance.canStop, "webui.confirm-stop") : button("start", "green", instance.canStart),
      button("restart", "", instance.canRestart, "webui.confirm-restart"),
      full && instance.update ? el("button", { class: "btn green", type: "button", disabled: !instance.canUpdate || isBusy(instance, "installUpdate"),
        onclick: () => ask(instance, "do", { key: "installUpdate" }, "installUpdate", "webui.confirm-update") },
        t("webui.update-to", { version: instance.update })) : null,
      full ? el("a", { class: "btn", href: "/console?i=" + encodeURIComponent(instance.name), onclick: () => choose(instance.name, true) }, t("webui.console")) : null,
      full ? el("a", { class: "btn", href: "/worlds?i=" + encodeURIComponent(instance.name), onclick: () => choose(instance.name, true) }, t("webui.menu-worlds")) : null,
      full && instances.length > 1 ? el("span", { class: "move" },
        el("button", { class: "btn small", type: "button", disabled: index <= 0, title: t("webui.move-up"), "aria-label": t("webui.move-up"),
          onclick: () => ask(instance, "do", { key: "moveUp" }, "move") }, "▲"),
        el("button", { class: "btn small", type: "button", disabled: index >= instances.length - 1, title: t("webui.move-down"), "aria-label": t("webui.move-down"),
          onclick: () => ask(instance, "do", { key: "moveDown" }, "move") }, "▼")) : null));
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
  const set = (value) => ask(instance, "set", { key: f.key, value }, "set-" + f.key);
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

/** A section of the Server page: folds open and shut like BDS Manager's, and remembers which are shut in this browser. */
function section(instance, s) {
  const shut = closedSections().includes(s.key);
  const buttons = s.fields.filter((f) => f.kind === "button");
  const controls = s.fields.filter((f) => f.kind !== "button");
  const box = el("details", { class: "section", open: !shut,
    ontoggle: (e) => rememberSection(s.key, !e.target.open) },
    el("summary", {}, el("span", { class: "section-name" }, s.title), s.summary ? el("span", { class: "section-summary" }, s.summary) : null),
    el("div", { class: "section-body" },
      s.rows.length ? el("dl", { class: "rows" }, s.rows.map((r) => [el("dt", {}, r.label), el("dd", { class: r.tone ? "tone-" + r.tone : null }, r.value)])) : null,
      buttons.length ? el("div", { class: "actions" }, buttons.map((f) => field(instance, f))) : null,
      controls.length ? el("div", { class: "controls" }, controls.map((f) => field(instance, f))) : null));
  return box;
}
function closedSections() { try { return JSON.parse(localStorage.getItem("bdsm-closed") ?? "[]"); } catch { return []; } }
function rememberSection(key, closed) {
  const all = new Set(closedSections());
  if (closed) all.add(key); else all.delete(key);
  try { localStorage.setItem("bdsm-closed", JSON.stringify([...all])); } catch { /* only for this page */ }
}

// ─── The pages ───
const bar = el("div");      // the instance bar, or nothing (not "top": window.top can't be declared again, and the script would stop)
const content = el("div");  // what the page shows
const log = el("pre", { id: "log", "aria-live": "off" });
const commandBox = el("input", { class: "field", type: "text", name: "command", autocomplete: "off", spellcheck: "false", maxlength: "500",
  placeholder: t("webui.command-placeholder"), "aria-label": t("webui.command") });
const sendButton = el("button", { class: "btn green", type: "submit" }, t("webui.send"));
const commandHistory = []; // not "history": that is the browser's, which keeps the address
let historyAt = 0;

function render() {
  // A control that is being used keeps its place: the next change from BDS Manager redraws it.
  if (document.activeElement?.matches?.("input.number, select.field:not(#instance)") && content.contains(document.activeElement)) return;
  if (!connected) { bar.replaceChildren(); content.replaceChildren(el("p", { class: "notice" }, t("webui.waiting"))); return; }
  if (instances.length === 0) { bar.replaceChildren(); content.replaceChildren(el("p", { class: "notice" }, t("webui.no-instances"))); return; }
  if (!current()) choose(instances[0].name, true); // the remembered one is gone (deleted, renamed): the first one
  // The Instances page is about all of them: no instance bar there.
  bar.replaceChildren(page === "instances" ? el("p", { class: "running-of" }, t("webui.running-of",
    { running: instances.filter((i) => i.running).length, total: instances.length })) : instanceBar());
  const instance = current();
  if (page === "instances") {
    content.replaceChildren(el("div", { class: "cards" }, instances.map((i) => card(i, true))));
  } else if (page === "server") {
    content.replaceChildren(el("div", { class: "server-page" },
      sections.length ? sections.map((s) => section(instance, s)) : el("p", { class: "notice" }, t("webui.waiting"))));
  } else if (page === "console") {
    content.replaceChildren(consoleBar(instance));
    commandBox.disabled = !instance.running;
    sendButton.disabled = !instance.running || isBusy(instance, "command");
  } else {
    content.replaceChildren(el("p", { class: "notice" }, t("webui.worlds-coming")));
  }
}

function build() {
  const title = el("h1", {}, t("webui.menu-" + page));
  if (page === "console") {
    const form = el("form", { class: "command" }, commandBox, sendButton);
    form.addEventListener("submit", async (e) => {
      e.preventDefault();
      const command = commandBox.value.trim();
      const instance = current();
      if (!command || !instance) return;
      if (await ask(instance, "command", { command })) {
        commandHistory.push(command);
        historyAt = commandHistory.length;
        commandBox.value = "";
      }
      commandBox.focus();
    });
    commandBox.addEventListener("keydown", (e) => {
      if (e.key === "ArrowUp" && historyAt > 0) { commandBox.value = commandHistory[--historyAt]; e.preventDefault(); }
      else if (e.key === "ArrowDown" && historyAt < commandHistory.length) { commandBox.value = commandHistory[++historyAt] ?? ""; e.preventDefault(); }
    });
    app.append(el("div", { class: "title" }, title), bar, notice, el("div", { class: "console-page" }, content, log, form));
  } else {
    app.append(el("div", { class: "title" }, title), bar, notice, content);
  }
  if (chosen) choose(chosen, true);
  render();
}

// Minecraft's colour codes (§ and a letter) are left out here.
const plain = (line) => line.replace(/§./g, "");
function addLines(lines, reset) {
  const atBottom = log.scrollHeight - log.scrollTop - log.clientHeight < 40;
  if (reset) log.textContent = "";
  log.append(lines.map((l) => plain(l) + "\n").join(""));
  while (log.childNodes.length > 1500) log.firstChild.remove();
  if (atBottom || reset) log.scrollTop = log.scrollHeight;
}

// ─── The stream of events ───
let events = null;
let listeningFor = undefined;
function listen() {
  const want = page === "server" || page === "console" ? chosen : null; // the pages that need one instance's page or console
  if (events && listeningFor === want) return;
  events?.close();
  listeningFor = want;
  events = new EventSource("/api/events" + (want ? "?instance=" + encodeURIComponent(want) + "&page=" + page : ""));
  events.addEventListener("settings", (e) => { palette = JSON.parse(e.data).palette ?? []; });
  events.addEventListener("instances", (e) => {
    const data = JSON.parse(e.data);
    connected = data.connected;
    instances = data.instances;
    if (notice.textContent === t("webui.lost")) say("");
    render();
    if (listeningFor !== (page === "server" || page === "console" ? chosen : null)) listen(); // the first instance, once the instances say which one that is
  });
  events.addEventListener("page", (e) => { sections = JSON.parse(e.data).sections ?? []; render(); });
  events.addEventListener("console", (e) => {
    const data = JSON.parse(e.data);
    addLines(data.lines, data.reset);
  });
  events.onerror = () => say(t("webui.lost"), "bad"); // the browser tries again by itself
}

build();
listen();
