// Page logic. Every number on the page comes from a real HTTP response of the
// API that serves it; the 3D scene only animates what those responses said.

import { TEXT } from "./i18n.js";
import { call, must, outcomeOf, RateLimitedError } from "./api.js";

const PRICE = 2500;
const FUNDS = { retry: 100_000, nokey: 100_000, race: 10_000 };
const REPO = "https://github.com/cahitarslan/payment-core";
const reduceMotion = matchMedia("(prefers-reduced-motion: reduce)").matches;
const $ = id => document.getElementById(id);

const state = {
  lang: localStorage.getItem("pc-lang") ?? ((navigator.language || "en").toLowerCase().startsWith("tr") ? "tr" : "en"),
  mode: "retry",
  count: 20,
  speed: Number(localStorage.getItem("pc-speed")) || 1,
  busy: false,
  wallets: null,
  exchanges: [],
  selected: -1,
  message: { key: "idle" },
};

let scene = null;

// ---- text ----------------------------------------------------------------

const t = () => TEXT[state.lang];

function money(minor) {
  if (minor == null) return "-";
  const formatted = new Intl.NumberFormat(state.lang === "tr" ? "tr-TR" : "en-US", { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(minor / 100);
  return state.lang === "tr" ? `${formatted} TL` : `${formatted} TRY`;
}

function tally() {
  const counts = { sent: state.exchanges.length, moved: 0, replayed: 0, declined: 0 };
  for (const exchange of state.exchanges) {
    if (exchange?.outcome in counts) counts[exchange.outcome]++;
  }
  return counts;
}

function messageText() {
  const { key, args = [] } = state.message;
  const text = t();
  switch (key) {
    case "verdict": return text.verdict[state.lastMode](tally(), money, state.wallets?.payer.balance);
    case "running": return text.running(state.count);
    case "rateLimited": return text.rateLimited(args[0]);
    default: return text[key];
  }
}

function render() {
  const text = t();
  document.documentElement.lang = state.lang;
  document.title = text.pageTitle;
  document.querySelectorAll("[data-t]").forEach(el => { el.textContent = text[el.dataset.t]; });
  document.querySelectorAll("[data-lang]").forEach(b => b.setAttribute("aria-pressed", String(b.dataset.lang === state.lang)));
  $("title").innerHTML = text.title(state.count); // the only HTML: a fixed <em> from our own strings
  $("footerRepo").textContent = text.footerLinks.repo;
  $("footerLicense").textContent = text.footerLinks.license;

  for (const input of document.querySelectorAll("input[name=mode]")) {
    const scenario = text.scenarios[input.value];
    const card = input.closest("label");
    card.querySelector("b").textContent = scenario.name;
    card.querySelector("span").textContent = scenario.desc(state.count);
    card.querySelector("small").textContent = scenario.expect;
    input.checked = input.value === state.mode;
    input.disabled = state.busy;
  }

  $("count").value = state.count;
  $("count").disabled = state.busy;
  $("countValue").textContent = state.count;
  $("speed").value = state.speed;
  $("speedValue").textContent = `${state.speed.toLocaleString(state.lang === "tr" ? "tr-TR" : "en-US")}x`;
  $("send").textContent = state.busy ? text.busy : text.send(state.count);
  $("send").disabled = state.busy;

  const counts = tally();
  for (const name of ["sent", "moved", "replayed", "declined"]) $(`s-${name}`).textContent = counts[name];
  $("s-payer").textContent = money(state.wallets?.payer.balance);
  $("s-payee").textContent = money(state.wallets?.payee.balance);
  for (const [name, label] of Object.entries(text.stats)) $(`l-${name}`).textContent = label;

  const message = $("message");
  message.textContent = messageText();
  message.classList.toggle("warn", ["rateLimited", "failed"].includes(state.message.key));

  renderLog();
  renderInspector();
  renderHow();

  scene?.setLabels({
    client: text.stations.client,
    gate: state.mode === "retry" ? text.stations.gate : text.stations.gateOff,
    ledger: text.stations.ledger,
    lock: text.stations.lock,
    payer: `${text.stations.payer} ${money(state.wallets?.payer.balance)}`,
    payee: `${text.stations.payee} ${money(state.wallets?.payee.balance)}`,
  });
}

function renderLog() {
  const text = t();
  $("logTitle").textContent = text.logTitle;
  const head = $("logHead");
  head.replaceChildren(...text.logHead.map(h => Object.assign(document.createElement("span"), { textContent: h })));
  const rows = state.exchanges.map((exchange, i) => {
    const row = document.createElement("button");
    row.type = "button";
    row.className = `row ${exchange?.outcome ?? "pending"}`;
    row.setAttribute("aria-pressed", String(i === state.selected));
    const cells = [String(i + 1).padStart(2, "0"), exchange ? String(exchange.status) : "…", exchange ? text.outcome[exchange.outcome] : "…", exchange ? `${exchange.ms} ms` : ""];
    row.replaceChildren(...cells.map(c => Object.assign(document.createElement("span"), { textContent: c })));
    row.addEventListener("click", () => select(i));
    return row;
  });
  $("log").replaceChildren(...rows);
}

function renderInspector() {
  const text = t();
  $("inspectorTitle").textContent = text.inspector;
  const exchange = state.exchanges[state.selected];
  const pre = $("inspector");
  if (!exchange) {
    pre.textContent = text.inspectorEmpty;
    pre.classList.add("empty");
    return;
  }
  pre.classList.remove("empty");
  const requestHeaders = Object.entries(exchange.headers).map(([k, v]) => `${k}: ${v}`).join("\n");
  const responseHeaders = [`Content-Type: application/json`, exchange.replayed ? "Idempotent-Replayed: true" : null].filter(Boolean).join("\n");
  const body = exchange.json ? JSON.stringify(exchange.json, null, 2) : exchange.text;
  pre.textContent =
    `${exchange.method} ${exchange.path} HTTP/1.1\n${requestHeaders}\n\n${JSON.stringify(exchange.body, null, 2)}\n\n` +
    `── ${exchange.ms} ms ──\n\n` +
    `HTTP/1.1 ${exchange.status}\n${responseHeaders}\n\n${body}`;
}

function renderHow() {
  const text = t();
  $("howTitle").textContent = text.howTitle;
  const cards = text.how.map(item => {
    const card = document.createElement("article");
    const h = Object.assign(document.createElement("h3"), { textContent: item.title });
    const p = Object.assign(document.createElement("p"), { textContent: item.body });
    const a = Object.assign(document.createElement("a"), { textContent: text.readDecision, href: `${REPO}/blob/main/${item.link}` });
    card.append(h, p, a);
    return card;
  });
  $("how").replaceChildren(...cards);
}

function select(index) {
  state.selected = index;
  scene?.select(index);
  render();
}

// ---- the run ---------------------------------------------------------------

async function openWallets(mode) {
  const id = crypto.randomUUID().slice(0, 8);
  const payer = await must("POST", "/accounts", { body: { code: `demo-customer-${id}`, currency: "TRY" } });
  const payee = await must("POST", "/accounts", { body: { code: `demo-shop-${id}`, currency: "TRY" } });
  const funded = await must("POST", `/accounts/${payer.id}/deposits`, { body: { amount: FUNDS[mode], currency: "TRY" }, key: crypto.randomUUID() });
  return { payer: funded, payee };
}

async function run() {
  if (state.busy) return;
  const mode = state.mode, count = state.count;
  Object.assign(state, { busy: true, exchanges: [], selected: -1, wallets: null, message: { key: "preparing" } });
  scene?.setMode(mode);
  scene?.setBalances(0, 0, FUNDS.retry);
  render();
  // On a single-column layout the stage sits below the button: bring it into view.
  if (matchMedia("(max-width: 1000px)").matches) $("stage").scrollIntoView({ behavior: reduceMotion ? "auto" : "smooth", block: "nearest" });

  try {
    state.wallets = await openWallets(mode);
    scene?.setBalances(state.wallets.payer.balance, 0, FUNDS.retry);
    state.exchanges = Array.from({ length: count }, () => null);
    state.message = { key: "running" };
    render();
    scene?.launch(count);

    const shared = crypto.randomUUID();
    const body = { payerAccountId: state.wallets.payer.id, payeeAccountId: state.wallets.payee.id, amount: PRICE, currency: "TRY", description: "demo order" };
    const launchedAt = performance.now();

    let limitedFor = 0;
    await Promise.all(state.exchanges.map(async (_, i) => {
      let exchange;
      try {
        exchange = await call("POST", "/payments", { body, key: mode === "retry" ? shared : crypto.randomUUID() });
        exchange.outcome = outcomeOf(exchange);
        if (exchange.outcome === "limited") limitedFor = Math.max(limitedFor, exchange.retryAfter || 10);
      } catch {
        exchange = { method: "POST", path: "/payments", headers: {}, body, status: 0, json: null, text: "network error", ms: 0, outcome: "error" };
      }
      // Hold the result until the packet reaches its stop, however fast the server was.
      const wait = launchedAt + (reduceMotion ? 0 : (680 + i * 16) / state.speed) - performance.now();
      if (wait > 0) await new Promise(done => setTimeout(done, wait));
      state.exchanges[i] = exchange;
      scene?.settle(i, exchange.outcome);
      render();
    }));

    const [payer, payee] = await Promise.all([
      must("GET", `/accounts/${state.wallets.payer.id}`),
      must("GET", `/accounts/${state.wallets.payee.id}`),
    ]);
    state.wallets = { payer, payee };
    scene?.setBalances(payer.balance, payee.balance, FUNDS.retry);
    state.lastMode = mode;
    state.message = limitedFor ? { key: "rateLimited", args: [limitedFor] } : { key: "verdict" };
  } catch (error) {
    state.message = error instanceof RateLimitedError ? { key: "rateLimited", args: [error.retryAfter] } : { key: "failed" };
  }

  state.busy = false;
  render();
}

// ---- wiring ----------------------------------------------------------------

document.querySelectorAll("[data-lang]").forEach(b => b.addEventListener("click", () => {
  state.lang = b.dataset.lang;
  localStorage.setItem("pc-lang", state.lang);
  render();
}));
document.querySelectorAll("input[name=mode]").forEach(input => input.addEventListener("change", () => {
  state.mode = input.value;
  scene?.setMode(state.mode);
  render();
}));
$("count").addEventListener("input", e => { state.count = Number(e.target.value); render(); });
$("speed").addEventListener("input", e => {
  state.speed = Number(e.target.value);
  localStorage.setItem("pc-speed", String(state.speed));
  scene?.setSpeed(state.speed);
  render();
});
$("send").addEventListener("click", run);

render();

// The 3D view is an enhancement: if WebGL or the CDN is unavailable, the
// requests, the log and the inspector still work.
try {
  const { createScene } = await import("./scene.js");
  scene = createScene($("scene"), $("labels"), { onSelect: select, reduceMotion });
  scene.setMode(state.mode);
  scene.setSpeed(state.speed);
  render();
} catch {
  $("stage").classList.add("no-webgl");
  $("noWebgl").hidden = false;
}
