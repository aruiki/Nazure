// Nazure: what every window's page shares. Talking to the program, menus, dialogs, switches,
// and pictures of shapes.
"use strict";

const nazure = (() => {
  const q = new URLSearchParams(location.search);
  const root = document.documentElement;
  if (q.get("dark") === "1") root.classList.add("dark");
  if (q.get("mica") === "1") root.classList.add("mica");
  const accent = q.get("accent") || "#005fb8";
  root.style.setProperty("--accent", accent);
  // readable accent for text and lines: lighter on dark, darker on light
  const [r, g, b] = [1, 3, 5].map(i => parseInt(accent.slice(i, i + 2), 16));
  const mix = (c, to, k) => Math.round(c + (to - c) * k);
  const dark = q.get("dark") === "1";
  const lum = (0.299 * r + 0.587 * g + 0.114 * b) / 255;
  const text = dark ? [r, g, b].map(c => mix(c, 255, lum < 0.6 ? 0.45 : 0.15)) : [r, g, b].map(c => mix(c, 0, lum > 0.5 ? 0.35 : 0));
  root.style.setProperty("--accent-text", `rgb(${text.join(",")})`);
  if (dark) {
    const fill = [r, g, b].map(c => mix(c, 255, lum < 0.6 ? 0.45 : 0.15));
    root.style.setProperty("--accent", `rgb(${fill.join(",")})`);
    root.style.setProperty("--on-accent", "#000");
  }

  const handlers = {};
  const view = window.chrome && window.chrome.webview;
  if (view) view.addEventListener("message", e => {
    const m = e.data;
    (handlers[m.type] || []).forEach(f => f(m));
  });
  document.addEventListener("DOMContentLoaded", () => send({ type: "ready" }));
  function send(m) { if (view) view.postMessage(m); else console.log("send", m); }
  function on(type, f) { (handlers[type] = handlers[type] || []).push(f); }
  // a message as if it came from the program (for trying pages out)
  function emit(m) { (handlers[m.type] || []).forEach(f => f(m)); }
  return { send, on, emit, dark };
})();

// ---------------------------------------------------------------- small helpers

function el(tag, attrs = {}, ...kids) {
  const e = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs)) {
    if (v == null || v === false) continue;
    if (k === "class") e.className = v;
    else if (k === "text") e.textContent = v;
    else if (k.startsWith("on")) e.addEventListener(k.slice(2), v);
    else e.setAttribute(k, v === true ? "" : v);
  }
  for (const k of kids.flat()) if (k != null) e.append(k.nodeType ? k : document.createTextNode(k));
  return e;
}

const SVGNS = "http://www.w3.org/2000/svg";
function svg(tag, attrs = {}) {
  const e = document.createElementNS(SVGNS, tag);
  for (const [k, v] of Object.entries(attrs)) e.setAttribute(k, v);
  return e;
}

const chevronDown = () => {
  const s = svg("svg", { viewBox: "0 0 12 12" });
  s.append(svg("path", { d: "M2.5 4.5 6 8l3.5-3.5", fill: "none", stroke: "currentColor", "stroke-width": "1.2", "stroke-linecap": "round", "stroke-linejoin": "round" }));
  return s;
};
const chevronRight = () => {
  const s = svg("svg", { viewBox: "0 0 12 12", class: "more" });
  s.append(svg("path", { d: "M4.5 2.5 8 6l-3.5 3.5", fill: "none", stroke: "currentColor", "stroke-width": "1.2", "stroke-linecap": "round", "stroke-linejoin": "round" }));
  return s;
};
const checkMark = () => {
  const s = svg("svg", { viewBox: "0 0 16 16", width: 14, height: 14 });
  s.append(svg("path", { d: "M3 8.5 6.5 12 13 4.5", fill: "none", stroke: "currentColor", "stroke-width": "1.6", "stroke-linecap": "round", "stroke-linejoin": "round" }));
  return s;
};

// ---------------------------------------------------------------- pictures of shapes

/** A shape (points in a unit square, in drawing order) as an SVG. animate: draws itself over and over. */
function shapeSvg(points, { size = 36, width = 2.2, ghost = false, animate = false, delay = 0 } = {}) {
  const s = svg("svg", { class: "shape", viewBox: "0 0 1 1", width: size, height: size });
  const d = points.map((p, i) => (i ? "L" : "M") + p[0].toFixed(3) + " " + p[1].toFixed(3)).join("");
  const w = width / size;
  if (ghost) s.append(svg("path", { d, class: "ghost", "stroke-width": w }));
  const ink = svg("path", { d, class: "ink", "stroke-width": w });
  s.append(ink);
  if (!animate) {
    const [x, y] = points[0];
    s.append(svg("circle", { cx: x, cy: y, r: w * 0.85, class: "start" }));
    return s;
  }
  const pen = svg("circle", { r: w * 1.25, class: "pen" });
  s.append(pen);
  requestAnimationFrame(() => {
    const len = ink.getTotalLength();
    ink.style.strokeDasharray = len;
    const draw = 1100, hold = 900, cycle = draw + hold;
    const t0 = performance.now() - delay;
    const tick = now => {
      if (!s.isConnected) return;
      const t = ((now - t0) % cycle) / draw;
      let k = Math.min(1, t);
      k = k * k * (3 - 2 * k); // ease in and out, like a hand
      ink.style.strokeDashoffset = len * (1 - k);
      const p = ink.getPointAtLength(len * k);
      pen.setAttribute("cx", p.x); pen.setAttribute("cy", p.y);
      pen.style.opacity = k < 1 ? 1 : 0;
      requestAnimationFrame(tick);
    };
    requestAnimationFrame(tick);
  });
  return s;
}

// ---------------------------------------------------------------- switches

function toggle(on, changed) {
  const t = el("div", { class: "toggle" + (on ? " on" : ""), role: "switch", tabindex: 0, "aria-checked": String(on) },
    el("span", { class: "state", text: on ? "オン" : "オフ" }),
    el("span", { class: "track" }, el("span", { class: "knob" })));
  const set = v => {
    on = v;
    t.classList.toggle("on", on);
    t.setAttribute("aria-checked", String(on));
    t.querySelector(".state").textContent = on ? "オン" : "オフ";
  };
  const flip = () => { set(!on); changed(on); };
  t.addEventListener("click", flip);
  t.addEventListener("keydown", e => { if (e.key === " " || e.key === "Enter") { e.preventDefault(); flip(); } });
  t.set = set;
  return t;
}

// ---------------------------------------------------------------- menus

let openMenus = [];
function closeMenus(from = 0) {
  openMenus.splice(from).forEach(m => m.remove());
  document.querySelectorAll(".menu .item.open").forEach(i => i.classList.remove("open"));
}

/**
 * Shows a menu under (or beside) an element. items: {label, hint, checked, danger, onClick, children} or "-".
 */
function showMenu(anchor, items, { side = false, level = 0 } = {}) {
  closeMenus(level);
  const m = el("div", { class: "menu", role: "menu" });
  for (const it of items) {
    if (it === "-") { m.append(el("div", { class: "sep" })); continue; }
    const row = el("div", { class: "item" + (it.danger ? " danger" : ""), role: "menuitem", tabindex: -1 },
      el("span", { class: "check" }, it.checked ? checkMark() : null),
      el("span", { class: "name", text: it.label }),
      it.hint ? el("span", { class: "hint", text: it.hint }) : null,
      it.children ? chevronRight() : null);
    if (it.children) {
      const open = () => {
        if (row.classList.contains("open")) return;
        m.querySelectorAll(".item.open").forEach(i => i.classList.remove("open"));
        row.classList.add("open");
        showMenu(row, it.children, { side: true, level: level + 1 });
      };
      row.addEventListener("mouseenter", open);
      row.addEventListener("click", open);
    } else {
      row.addEventListener("mouseenter", () => { closeMenus(level + 1); m.querySelectorAll(".item.open").forEach(i => i.classList.remove("open")); });
      row.addEventListener("click", e => { e.stopPropagation(); closeMenus(); it.onClick && it.onClick(); });
    }
    m.append(row);
  }
  document.body.append(m);
  openMenus.push(m);
  const a = anchor.getBoundingClientRect();
  const w = m.offsetWidth, h = m.offsetHeight;
  let x, y;
  if (side) { x = a.right + 2; y = a.top - 5; if (x + w > innerWidth - 8) x = a.left - w - 2; }
  else { x = a.left; y = a.bottom + 4; if (y + h > innerHeight - 8) y = Math.max(8, a.top - h - 4); }
  x = Math.max(8, Math.min(x, innerWidth - w - 8));
  y = Math.max(8, Math.min(y, innerHeight - h - 8));
  m.style.left = x + "px"; m.style.top = y + "px";
  return m;
}
document.addEventListener("mousedown", e => { if (!e.target.closest(".menu")) closeMenus(); });
window.addEventListener("blur", () => closeMenus());
window.addEventListener("resize", () => closeMenus());
document.addEventListener("scroll", () => closeMenus(), true);

/** A box showing the current choice; clicking opens its menu. */
function dropButton(label, faint, open) {
  const b = el("button", { class: "drop" + (faint ? " faint" : "") }, el("span", { class: "label", text: label }), chevronDown());
  b.addEventListener("click", () => open(b));
  b.set = (text, f) => { b.querySelector(".label").textContent = text; b.classList.toggle("faint", !!f); };
  return b;
}

// ---------------------------------------------------------------- dialogs

let dialogStack = [];
/** Opens a dialog. content: elements for the body; buttons: [{label, accent, onClick -> false keeps it open}]. */
function openDialog(title, content, buttons, { width } = {}) {
  closeMenus();
  const foot = el("div", { class: "foot" });
  const smoke = el("div", { class: "smoke" });
  const dialog = el("div", { class: "dialog", role: "dialog", "aria-modal": "true" },
    el("div", { class: "body" }, title ? el("h3", { text: title }) : null, content),
    foot);
  if (width) dialog.style.width = `min(${width}px, calc(100vw - 48px))`;
  const close = () => { smoke.remove(); dialogStack = dialogStack.filter(d => d !== api); api.onClose && api.onClose(); };
  const api = { close, dialog, foot, onClose: null, setButtons };
  function setButtons(list) {
    foot.replaceChildren();
    for (const b of list) {
      if (b === "spacer") { foot.append(el("span", { class: "spacer" })); continue; }
      const btn = el("button", { class: b.accent ? "accent" : "", text: b.label, disabled: b.disabled });
      btn.addEventListener("click", () => { if (!b.onClick || b.onClick() !== false) close(); });
      foot.append(btn);
      b.el = btn;
    }
  }
  setButtons(buttons);
  smoke.append(dialog);
  document.body.append(smoke);
  dialogStack.push(api);
  const first = dialog.querySelector("input, textarea");
  setTimeout(() => (first || foot.querySelector("button.accent") || foot.querySelector("button"))?.focus(), 30);
  return api;
}

document.addEventListener("keydown", e => {
  if (e.key !== "Escape") return;
  if (openMenus.length) { closeMenus(); e.preventDefault(); return; }
  const d = dialogStack[dialogStack.length - 1];
  if (d && !d.keepOnEscape) { d.close(); e.preventDefault(); }
});

// nothing in these windows is a document to select or drag
document.addEventListener("dragstart", e => e.preventDefault());
document.addEventListener("contextmenu", e => { if (!e.target.closest("input, textarea")) e.preventDefault(); });
