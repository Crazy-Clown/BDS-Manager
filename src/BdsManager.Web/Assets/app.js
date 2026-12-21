// The pages of the Web Management UI. The page says which one it is (body data-page): "servers", every instance as a card,
// or "console", one instance with its live console. What BDS Manager says comes as a stream of events (/api/events);
// what is asked goes as a POST with the anti-forgery token, and BDS Manager answers. Texts come from the language files,
// in a <script type="application/json"> of the page. Everything from BDS Manager is put in as text, never as HTML.
"use strict";

const texts = JSON.parse(document.getElementById("texts").textContent);
const t = (key, values = {}) => (texts[key] ?? key).replace(/\{(\w+)\}/g, (m, name) => (name in values ? values[name] : m));
const body = document.body;
const token = body.dataset.token;
const page = body.dataset.page;
const focus = body.dataset.instance || null;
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

// ─── A card ───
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
      withConsoleLink ? el("a", { class: "btn", href: "/console/" + encodeURIComponent(instance.name) }, t("webui.console")) : null));
}

// ─── The pages ───
const cards = el("div", { class: "cards" });
const log = el("pre", { id: "log", "aria-live": "off" });
const commandBox = el("input", { type: "text", name: "command", autocomplete: "off", spellcheck: "false", maxlength: "500",
  placeholder: t("webui.command-placeholder"), "aria-label": t("webui.command") });
const sendButton = el("button", { class: "btn green", type: "submit" }, t("webui.send"));
const history = [];
let historyAt = 0;

function render() {
  if (page === "servers") {
    if (!connected) cards.replaceChildren(el("p", { class: "notice" }, t("webui.waiting")));
    else if (instances.length === 0) cards.replaceChildren(el("p", { class: "notice" }, t("webui.no-instances")));
    else cards.replaceChildren(...instances.map((i) => card(i, true)));
  } else {
    const instance = instances.find((i) => i.name.toLowerCase() === focus.toLowerCase());
    cards.replaceChildren(!connected ? el("p", { class: "notice" }, t("webui.waiting"))
      : instance ? card(instance, false) : el("p", { class: "notice bad" }, t("webui.not-found")));
    const running = instance?.running ?? false;
    commandBox.disabled = !running;
    sendButton.disabled = !running || working.has(focus + "/command");
  }
}

function build() {
  if (page === "servers") {
    app.append(el("div", { class: "title" }, el("h1", {}, t("webui.servers"))), notice, cards);
  } else {
    const form = el("form", { class: "command" }, commandBox, sendButton);
    form.addEventListener("submit", async (e) => {
      e.preventDefault();
      const command = commandBox.value.trim();
      const instance = instances.find((i) => i.name.toLowerCase() === focus.toLowerCase());
      if (!command || !instance) return;
      if (await ask(instance, "command", command)) {
        history.push(command);
        historyAt = history.length;
        commandBox.value = "";
      }
      commandBox.focus();
    });
    commandBox.addEventListener("keydown", (e) => {
      if (e.key === "ArrowUp" && historyAt > 0) { commandBox.value = history[--historyAt]; e.preventDefault(); }
      else if (e.key === "ArrowDown" && historyAt < history.length) { commandBox.value = history[++historyAt] ?? ""; e.preventDefault(); }
    });
    app.append(
      el("div", { class: "title" }, el("h1", {}, t("webui.console-of", { name: focus })), el("a", { class: "back", href: "/" }, t("webui.back"))),
      notice, el("div", { class: "console-page" }, cards, log, form));
  }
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
function listen() {
  const events = new EventSource("/api/events" + (page === "console" ? "?console=" + encodeURIComponent(focus) : ""));
  events.addEventListener("instances", (e) => {
    const data = JSON.parse(e.data);
    connected = data.connected;
    instances = data.instances;
    if (notice.textContent === t("webui.lost")) say("");
    render();
  });
  events.addEventListener("console", (e) => {
    const data = JSON.parse(e.data);
    addLines(data.lines, data.reset);
  });
  events.onerror = () => say(t("webui.lost"), true); // the browser tries again by itself
}

build();
listen();
