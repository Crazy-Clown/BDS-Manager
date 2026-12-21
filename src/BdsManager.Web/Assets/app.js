// The pages of the Web Management UI. The frame (bar, menu) comes from the web server; this fills in the page it says it is
// (body data-page): "server", "console" or "worlds". The instance a page is about is chosen in its instance bar, kept in
// the address (?i=name) and remembered in this browser; it never changes what is open in BDS Manager on the PC.
// What BDS Manager says comes as a stream of events (/api/events); what is asked goes as a POST with the anti-forgery
// token, and BDS Manager answers. Texts come from the language files, in a <script type="application/json"> of the page.
// Everything from BDS Manager is put in as text, never as HTML.
"use strict";

const texts = JSON.parse(document.getElementById("texts").textContent);
const t = (key, values = {}) => (texts[key] ?? key).replace(/\{(\w+)\}/g, (m, name) => (name in values ? values[name] : m));
const body = document.body;
const token = body.dataset.token;
const page = body.dataset.page;
const app = document.getElementById("app");
let instances = [];
let connected = false;
const working = new Set(); // "name/action" while a request is on its way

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
  if (changed && !quiet) { render(); if (page === "console") listen(); }
}

// ─── Notices ───
const notice = el("p", { class: "notice hidden", role: "status" });
function say(text, bad = false) { // bad: true for a problem, "warn" for done-but
  notice.textContent = text;
  notice.className = "notice" + (bad === "warn" ? " warn" : bad ? " bad" : "") + (text ? "" : " hidden");
}

// ─── Asking BDS Manager ───
function playersOnline(instance) {
  const n = parseInt(instance.players ?? "0", 10);
  return Number.isFinite(n) ? n : 0;
}

async function ask(instance, action, command) {
  if ((action === "stop" || action === "restart") && playersOnline(instance) > 0) {
    const key = action === "stop" ? "webui.confirm-stop" : "webui.confirm-restart";
    if (!confirm(t(key, { players: instance.players, name: instance.name }))) return false;
  }
  const id = instance.name + "/" + action;
  working.add(id);
  render();
  try {
    const url = "/api/instances/" + encodeURIComponent(instance.name) + "/" + action;
    const response = await fetch(url, {
      method: "POST",
      headers: { "X-BDSM-AF": token, ...(command !== undefined ? { "Content-Type": "application/json" } : {}) },
      body: command !== undefined ? JSON.stringify({ command }) : undefined,
      credentials: "same-origin",
    });
    if (response.status === 401 || response.redirected) { location.href = "/signin"; return false; }
    const answer = await response.json().catch(() => ({ ok: false, error: response.statusText }));
    if (!answer.ok) say(t("webui.failed", { error: answer.error ?? "" }), true);
    else if (answer.warning) say(t("webui.warning-" + answer.warning, { name: instance.name }), "warn"); // done, with something to know
    else say("");
    return answer.ok;
  } catch {
    say(t("webui.lost"), true);
    return false;
  } finally {
    working.delete(id);
    render();
  }
}

// ─── Parts ───
/** The bar with the instance the page is about: its colour and a list to choose another. */
function instanceBar() {
  const select = el("select", { class: "field", id: "instance", "aria-label": t("webui.instance"),
    onchange: (e) => choose(e.target.value) },
    instances.map((i) => el("option", { value: i.name, selected: same(i.name, chosen) }, i.name)));
  const instance = current();
  return el("div", { class: "instance-bar" },
    el("label", { for: "instance" }, t("webui.instance")),
    instance ? el("span", { class: "swatch", style: "--accent:" + instance.colour, "aria-hidden": "true" }) : null,
    select);
}

function card(instance, withConsoleLink) {
  const busy = (action) => working.has(instance.name + "/" + action);
  const stateClass = instance.canRestart ? "state on" : instance.running ? "state busy" : "state";
  const button = (action, cls, enabled) =>
    el("button", { class: "btn " + cls, type: "button", disabled: !enabled || busy(action), onclick: () => ask(instance, action) },
      busy(action) ? t("webui.busy") : t("webui." + action));
  const facts = [
    ["webui.players", instance.players],
    ["webui.world", instance.world],
    ["webui.version", instance.version],
  ].filter(([, v]) => v);
  return el("article", { class: "card", style: "--accent:" + instance.colour },
    el("div", { class: "card-head" },
      el("span", { class: "swatch", "aria-hidden": "true" }),
      el("h2", {}, instance.name),
      el("span", { class: stateClass }, instance.state)),
    facts.length ? el("dl", {}, facts.map(([k, v]) => [el("dt", {}, t(k)), el("dd", {}, v)])) : null,
    el("div", { class: "actions" },
      instance.running ? button("stop", "red", instance.canStop) : button("start", "green", instance.canStart),
      button("restart", "", instance.canRestart),
      withConsoleLink ? el("a", { class: "btn", href: "/console?i=" + encodeURIComponent(instance.name),
        onclick: () => choose(instance.name, true) }, t("webui.console")) : null));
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
  if (!connected) { bar.replaceChildren(); content.replaceChildren(el("p", { class: "notice" }, t("webui.waiting"))); return; }
  if (instances.length === 0) { bar.replaceChildren(); content.replaceChildren(el("p", { class: "notice" }, t("webui.no-instances"))); return; }
  if (!current()) choose(instances[0].name, true); // the remembered one is gone (deleted, renamed): the first one
  bar.replaceChildren(instanceBar());
  const instance = current();
  if (page === "server") {
    content.replaceChildren(el("h2", { class: "section-title" }, t("webui.instance-management")),
      el("div", { class: "cards" }, instances.map((i) => card(i, true))));
  } else if (page === "console") {
    content.replaceChildren(card(instance, false));
    commandBox.disabled = !instance.running;
    sendButton.disabled = !instance.running || working.has(instance.name + "/command");
  } else {
    content.replaceChildren(el("p", { class: "notice" }, t("webui.worlds-coming")));
  }
}

function build() {
  const title = el("h1", {}, t(page === "server" ? "webui.menu-server" : page === "console" ? "webui.menu-console" : "webui.menu-worlds"));
  if (page === "console") {
    const form = el("form", { class: "command" }, commandBox, sendButton);
    form.addEventListener("submit", async (e) => {
      e.preventDefault();
      const command = commandBox.value.trim();
      const instance = current();
      if (!command || !instance) return;
      if (await ask(instance, "command", command)) {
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
function listen() {
  events?.close();
  const watching = page === "console" ? chosen : null;
  events = new EventSource("/api/events" + (watching ? "?console=" + encodeURIComponent(watching) : ""));
  events.addEventListener("instances", (e) => {
    const data = JSON.parse(e.data);
    connected = data.connected;
    instances = data.instances;
    if (notice.textContent === t("webui.lost")) say("");
    const before = chosen;
    render();
    // The console of the first instance, once the instances say which one that is.
    if (page === "console" && !same(before, chosen) || page === "console" && !watching && chosen) listen();
  });
  events.addEventListener("console", (e) => {
    const data = JSON.parse(e.data);
    addLines(data.lines, data.reset);
  });
  events.onerror = () => say(t("webui.lost"), true); // the browser tries again by itself
}

build();
listen();
