'use strict';
/* GameFans UI — talks to the C# host through WebView2 messages. */

const $ = (s, r = document) => r.querySelector(s);
const $$ = (s, r = document) => [...r.querySelectorAll(s)];
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const clone = o => JSON.parse(JSON.stringify(o));
const fmt = (v, d = 0) => v == null ? '—' : Number(v).toLocaleString('it-IT', { minimumFractionDigits: d, maximumFractionDigits: d });

const S = {
  state: null, settings: null, icons: {}, update: null, app: null,
  page: 'home', tab: { fans: 'speed', perf: 'check', screen: 'oled' }, open: new Set(),
  history: { cpu: [], gpu: [] },
  selProfile: null, draft: null, edit: null, // edit: the rule open in the editor, as "g:cpu" (group) or "f:<id>" (one fan)
};

const GROUPS = { cpu: 'CPU', case: 'Case', gpu: 'GPU' };
const COLORS = ['#00e5ff', '#ff2e88', '#8b5cff', '#3ddc97', '#ffb020', '#ff4d5e', '#5ab8ff', '#8a94a6'];
const PRESETS = {
  'Silenziosa': [[40, 25], [60, 35], [75, 55], [85, 85], [92, 100]],
  'Bilanciata': [[40, 35], [60, 50], [72, 70], [82, 90], [90, 100]],
  'Aggressiva': [[35, 50], [55, 70], [68, 90], [76, 100]],
  'Lineare': [[30, 30], [90, 100]],
};
const ICONS = {
  game: '<svg viewBox="0 0 24 24"><path d="M21.6 15.4 20 8.6A3.5 3.5 0 0 0 16.6 6H7.4A3.5 3.5 0 0 0 4 8.6l-1.6 6.8A2.5 2.5 0 0 0 6.6 18l2.5-3h5.8l2.5 3a2.5 2.5 0 0 0 4.2-2.6M10 11H8v2H7v-2H5v-1h2V8h1v2h2zm4.5 1a1 1 0 1 1 0-2 1 1 0 0 1 0 2m2-2a1 1 0 1 1 0-2 1 1 0 0 1 0 2"/></svg>',
  desk: '<svg viewBox="0 0 24 24"><path d="M21 2H3a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h7l-2 3v1h8v-1l-2-3h7a2 2 0 0 0 2-2V4a2 2 0 0 0-2-2m0 12H3V4h18z"/></svg>',
  chip: '<svg viewBox="0 0 24 24"><path d="M9 3v2H7a2 2 0 0 0-2 2v2H3v2h2v2H3v2h2v2a2 2 0 0 0 2 2h2v2h2v-2h2v2h2v-2h2a2 2 0 0 0 2-2v-2h2v-2h-2v-2h2V9h-2V7a2 2 0 0 0-2-2h-2V3h-2v2h-2V3zm-2 4h10v10H7z"/></svg>',
  fire: '<svg viewBox="0 0 24 24"><path d="M13.5.7s.7 2.6.7 4.7c0 2-1.3 3.6-3.3 3.6S7.5 7.4 7.5 5.4l.03-.36C5.6 7.4 4.5 10.3 4.5 13.5a7.5 7.5 0 0 0 15 0C19.5 8.6 17.2 4.3 13.5.7"/></svg>',
  plus: '<svg viewBox="0 0 24 24"><path d="M19 13h-6v6h-2v-6H5v-2h6V5h2v6h6z"/></svg>',
  steam: '<svg viewBox="0 0 24 24"><path d="M12 2a10 10 0 0 0-9.96 9.2l5.36 2.2a2.8 2.8 0 0 1 1.6-.5h.16l2.4-3.46v-.05a3.8 3.8 0 1 1 3.8 3.8h-.09l-3.4 2.44v.13a2.84 2.84 0 0 1-5.62.6L2.4 14.9A10 10 0 1 0 12 2M8.3 17.2l-1.23-.5a2.1 2.1 0 1 0 1.15-2.9l1.27.53a1.55 1.55 0 1 1-1.2 2.87m9.2-7.8a2.53 2.53 0 1 0-2.53 2.53 2.53 2.53 0 0 0 2.53-2.53m-4.43 0a1.9 1.9 0 1 1 1.9 1.9 1.9 1.9 0 0 1-1.9-1.9"/></svg>',
  win: '<svg viewBox="0 0 24 24"><path d="M4 4h16v16H4zm2 4v10h12V8z"/></svg>',
  folder: '<svg viewBox="0 0 24 24"><path d="M10 4H4a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2V8a2 2 0 0 0-2-2h-8z"/></svg>',
  trash: '<svg viewBox="0 0 24 24"><path d="M9 3v1H4v2h1v13a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V6h1V4h-5V3zm-2 3h10v13H7zm2 2v9h2V8zm4 0v9h2V8z"/></svg>',
  up: '<svg viewBox="0 0 24 24"><path d="M7.4 15.4 12 10.8l4.6 4.6L18 14l-6-6-6 6z"/></svg>',
  bios: '<svg viewBox="0 0 24 24"><path d="M4 6h16v2H4zm0 5h16v2H4zm0 5h10v2H4z"/></svg>',
  down: '<svg viewBox="0 0 24 24"><path d="M7.4 8.6 12 13.2l4.6-4.6L18 10l-6 6-6-6z"/></svg>',
  check: '<svg viewBox="0 0 24 24"><path d="M12 2a10 10 0 1 0 0 20 10 10 0 0 0 0-20m-1.8 14.6-4.2-4.2 1.5-1.4 2.7 2.7 6.3-6.3 1.5 1.5z"/></svg>',
  warn: '<svg viewBox="0 0 24 24"><path d="M12 2 1 21h22zm-1 7h2v6h-2zm0 7.5h2v2h-2z"/></svg>',
  screen: '<svg viewBox="0 0 24 24"><path d="M21 3H3a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h5v2h8v-2h5a2 2 0 0 0 2-2V5a2 2 0 0 0-2-2m0 14H3V5h18z"/></svg>',
  sun: '<svg viewBox="0 0 24 24"><path d="M12 7a5 5 0 1 0 0 10 5 5 0 0 0 0-10M11 1h2v4h-2zm0 18h2v4h-2zM1 11h4v2H1zm18 0h4v2h-4zM4.200 5.600l1.400-1.400 2.800 2.800L7 8.400zm11.400 11.400 1.400-1.400 2.800 2.800-1.400 1.400zM4.200 18.400 7 15.600 8.400 17l-2.800 2.800zM15.600 7l2.800-2.800 1.400 1.400L17 8.400z"/></svg>',
  bulb: '<svg viewBox="0 0 24 24"><path d="M9 21h6v-1H9zm3-19a7 7 0 0 0-4 12.700V17a1 1 0 0 0 1 1h6a1 1 0 0 0 1-1v-2.300A7 7 0 0 0 12 2"/></svg>',
  bolt: '<svg viewBox="0 0 24 24"><path d="M11 21h-1l1-7H7.5c-.6 0-.6-.3-.4-.6L13 3h1l-1 7h3.5c.5 0 .6.3.4.6z"/></svg>',
};

/* ================= bridge ================= */
const host = window.chrome?.webview;
let reqSeq = 0;
const pending = new Map();
const api = {
  send(cmd, payload = {}) { host ? host.postMessage({ cmd, ...payload }) : Mock.handle({ cmd, ...payload }); },
  request(cmd, payload = {}) {
    const id = 'r' + (++reqSeq);
    return new Promise(res => { pending.set(id, res); api.send(cmd, { ...payload, id }); });
  },
};
function onMessage(m) {
  switch (m.type) {
    case 'state': onState(m.data); break;
    case 'settings': onSettings(m.data); break;
    case 'stress': S.stress = m.data; if (isOn('perf', 'stress')) updateStress(); break;
    case 'active': setUiActive(m.data.active); break;
    case 'lite': document.body.classList.toggle('lite', m.data.on); break;
    case 'update': {
      const was = S.update?.state;
      S.update = m.data; renderUpdate();
      if (m.data.state === 'blocked' && was !== 'blocked') showSacBlocked();
      break;
    }
    case 'app': S.app = m.data; $('#version').textContent = 'v' + m.data.version; if (S.page === 'home') renderHome(); break;
    case 'toast': onActiveToast(m.data); break;
    case 'rgb': {
      const changed = JSON.stringify(S.rgb) !== JSON.stringify(m.data);
      S.rgb = m.data;
      if (changed && S.page === 'lights') renderLights();
      break;
    }
    case 'stutter':
      // Not loaded yet: the page asks for the whole list when it opens.
      S.stutters?.unshift(m.data);
      refreshPerf('stutters');
      break;
    case 'screens': S.screens = m.data; refreshScreen('oled'); break;
    case 'brightness': S.monitors = m.data; refreshScreen('brightness'); break;
    case 'lightSensor': S.sensor = m.data; updateSensorStatus(); break;
    case 'suggest': S.suggest = m.data; if (S.page === 'home' || S.page === 'games') render(); break;
    case 'overlayPreview': S.ovImage = m.data; if (S.page === 'overlay') updateOverlayPreview(); break;
    case 'fps': S.fps = m.data; if (S.page === 'overlay') updateOverlayPreview(); break;
    case 'reply': { const r = pending.get(m.id); if (r) { pending.delete(m.id); r(m.data); } break; }
  }
}
if (host) host.addEventListener('message', e => onMessage(e.data));

/* ================= shared pieces ================= */
/* A short explanation behind a "?": the page stays readable, the details are one click away. The text is ours, never user data. */
const help = html => `<button type="button" class="help" aria-label="Spiegazione" aria-expanded="false" data-help="${esc(html)}">?</button>`;
const toggle = (attrs, checked, label) =>
  `<label class="switch"><input type="checkbox" role="switch" aria-label="${esc(label)}" ${attrs} ${checked ? 'checked' : ''}><span></span></label>`;
const setRow = (title, control, { sub = '', tip = '' } = {}) =>
  `<div class="set-row"><div>${title}${tip ? help(tip) : ''}${sub ? `<small>${sub}</small>` : ''}</div>${control}</div>`;
const numRow = (attr, key, title, value, unit, min, max, opts) =>
  setRow(title, `<div class="row num-field"><input type="number" ${attr}="${key}" min="${min}" max="${max}" value="${value}" aria-label="${esc(title)}"><span class="fan-sub">${unit}</span></div>`, opts);
/* One level only of rarely used options. S.open remembers what the user opened, so a redraw doesn't close it. */
const adv = (id, body, title = 'Avanzate') =>
  `<details class="adv" data-adv="${id}" ${S.open.has(id) ? 'open' : ''}><summary>${title}</summary><div class="adv-body">${body}</div></details>`;
const pageHead = (title, sub, right = '', tip = '') =>
  `<div class="head"><div><h1>${title}</h1><p class="subtitle">${sub}${tip ? help(tip) : ''}</p></div>${right}</div>`;
/* A feature that is off shows only what it does and how to turn it on. */
const offBox = (icon, title, text, id, button) =>
  `<div class="glass empty reveal">${icon}<h3>${title}</h3><p>${text}</p><button class="btn primary" id="${id}">${button}</button></div>`;

document.addEventListener('toggle', e => {
  const id = e.target.dataset?.adv;
  if (id) S.open[e.target.open ? 'add' : 'delete'](id);
}, true);

function closeHelp() {
  $('#helpPop')?.remove();
  $$('.help[aria-expanded=true]').forEach(b => b.setAttribute('aria-expanded', 'false'));
}
document.addEventListener('click', e => {
  const b = e.target.closest('.help');
  const wasOpen = b?.getAttribute('aria-expanded') === 'true';
  if (!e.target.closest('#helpPop')) closeHelp();
  if (!b || wasOpen) return;
  e.preventDefault();
  b.setAttribute('aria-expanded', 'true');
  const pop = document.createElement('div');
  pop.id = 'helpPop'; pop.setAttribute('role', 'status');
  pop.innerHTML = b.dataset.help;
  document.body.appendChild(pop);
  const r = b.getBoundingClientRect(), w = pop.offsetWidth, h = pop.offsetHeight;
  pop.style.left = Math.max(12, Math.min(innerWidth - w - 12, r.left - 20)) + 'px';
  pop.style.top = (r.bottom + h + 12 < innerHeight ? r.bottom + 8 : Math.max(12, r.top - h - 8)) + 'px';
});
document.addEventListener('scroll', closeHelp, true);
addEventListener('resize', closeHelp);
document.addEventListener('keydown', e => { if (e.key === 'Escape') { if ($('#helpPop')) closeHelp(); else S.modalEsc?.(); } });

/* ================= navigation ================= */
const TABS = {
  fans: [['speed', 'Velocità'], ['names', 'Nomi']],
  perf: [['check', 'Controllo PC'], ['stutters', 'Scatti'], ['stress', 'Stress test']],
  screen: [['oled', 'Protezione OLED'], ['brightness', 'Luminosità']],
};
const isOn = (page, tab) => S.page === page && (!tab || S.tab[page] === tab);

$('#nav').addEventListener('click', e => {
  const a = e.target.closest('a[data-page]');
  if (a) { e.preventDefault(); go(a.dataset.page); }
});
document.addEventListener('click', e => {
  const t = e.target.closest('[data-tab]');
  if (t) { go(S.page, t.dataset.tab); $('.page.active [data-tab][aria-selected=true]')?.focus(); }
  const g = e.target.closest('[data-go]');
  if (g) go(...g.dataset.go.split('/'));
});
document.addEventListener('keydown', e => {
  const t = e.target.closest?.('[data-tab]');
  if (!t || !['ArrowLeft', 'ArrowRight'].includes(e.key)) return;
  const list = TABS[S.page].map(x => x[0]), i = list.indexOf(t.dataset.tab) + (e.key === 'ArrowRight' ? 1 : -1);
  go(S.page, list[(i + list.length) % list.length]);
  $('.page.active [data-tab][aria-selected=true]')?.focus();
});

/* Title and tabs of a page made of several parts. Returns the element the chosen part is drawn in. */
function tabShell(page, title) {
  const el = $('#page-' + page), cur = S.tab[page];
  el.innerHTML = `<div class="head"><h1>${title}</h1><div class="tabs" role="tablist" aria-label="${title}">${TABS[page].map(([id, name]) =>
    `<button role="tab" data-tab="${id}" aria-selected="${id === cur}" tabindex="${id === cur ? 0 : -1}">${name}</button>`).join('')}</div></div>
    <div class="tab-body" role="tabpanel" aria-label="${TABS[page].find(t => t[0] === cur)[1]}"></div>`;
  return $('.tab-body', el);
}

function go(page, tab) {
  // The host only renders the overlay preview while its page is open.
  if ((page === 'overlay') !== (S.page === 'overlay')) api.send('overlayPage', { open: page === 'overlay' });
  closeHelp();
  const moved = S.page !== page;
  S.page = page;
  if (tab) S.tab[page] = tab;
  // Monitors may have been plugged or unplugged since the last visit.
  if (isOn('screen', 'oled')) api.send('oledPage');
  if (isOn('screen', 'brightness')) api.send('brightnessPage');
  $$('#nav a').forEach(a => {
    a.classList.toggle('active', a.dataset.page === page);
    a.dataset.page === page ? a.setAttribute('aria-current', 'page') : a.removeAttribute('aria-current');
  });
  $$('.page').forEach(p => p.classList.toggle('active', p.id === 'page-' + page));
  render(page);
  // Settings may have changed in Windows since the last visit.
  if (isOn('perf', 'check')) scanOptimize();
  if (moved || tab) $('#page-' + page).scrollTop = 0;
}
function render(page = S.page) {
  ({ home: renderHome, fans: renderFansPage, games: renderGames, perf: renderPerf, overlay: renderOverlay, screen: renderScreen, lights: renderLights, settings: renderSettings })[page]?.();
}

/* ================= spinning fans ================= */
const spinners = new Map(); // element -> { angle, cur, target }
document.body.insertAdjacentHTML('afterbegin', `<svg width="0" height="0" style="position:absolute"><defs>
  <linearGradient id="fg" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#00e5ff"/><stop offset="1" stop-color="#8b5cff"/></linearGradient>
  <linearGradient id="fgIdle" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#3b4460"/><stop offset="1" stop-color="#2a3048"/></linearGradient>
</defs></svg>`);
function fanSvg(id) {
  const blades = Array.from({ length: 7 }, (_, i) =>
    `<path transform="rotate(${i * 360 / 7} 32 32)" d="M32 32C31 23 35 12 44 8c1 8-3 17-12 24Z"/>`).join('');
  return `<svg viewBox="0 0 64 64"><circle class="frame" cx="32" cy="32" r="29.5"/>
    <g class="blades" data-blades="${esc(id)}" fill="url(#fgIdle)">${blades}<circle cx="32" cy="32" r="7" fill="#0b0e1a" stroke="currentColor" stroke-width="2"/></g></svg>`;
}
function setSpin(id, rpm, pct) {
  const speed = rpm != null ? Math.min(rpm, 3500) * 0.22 : (pct ?? 0) * 6; // visual deg/s
  $$(`[data-blades="${CSS.escape(id)}"]`).forEach(el => {
    let o = spinners.get(el);
    if (!o) { o = { angle: Math.random() * 360, cur: 0, target: 0 }; spinners.set(el, o); }
    o.target = speed;
    const on = speed > 1;
    el.setAttribute('fill', on ? 'url(#fg)' : 'url(#fgIdle)');
    el.closest('.fan-svg')?.classList.toggle('spin', on);
  });
}
/* Animations only run while the window is in use: in the background they would just burn GPU. */
let uiActive = true;
function setUiActive(on) {
  uiActive = on;
  document.body.classList.toggle('idle', !on);
}
document.addEventListener('visibilitychange', () => setUiActive(!document.hidden));
let lastFrame = performance.now();
function frame(t) {
  requestAnimationFrame(frame);
  // 30 fps is plenty for the fans, also on 144/240 Hz monitors.
  // In game mode (body.lite) the fans turn at 10 fps: the window only has to look alive.
  if (!uiActive || t - lastFrame < (document.body.classList.contains('lite') ? 100 : 32)) return;
  const dt = Math.min(0.1, (t - lastFrame) / 1000); lastFrame = t;
  for (const [el, o] of spinners) {
    if (!el.isConnected) { spinners.delete(el); continue; }
    o.cur += (o.target - o.cur) * Math.min(1, dt * 1.8);
    o.angle = (o.angle + o.cur * dt) % 360;
    if (o.cur > 0.5) el.style.transform = `rotate(${o.angle}deg)`;
  }
}
requestAnimationFrame(frame);

/* ================= state ================= */
/* A header that never gave a speed signal has (almost certainly) no fan on it: it is left out of the lists.
   It is still driven as before, so a fan without the speed wire keeps being cooled. */
function visibleFans() { return (S.state?.fans ?? []).filter(f => !f.hidden && f.hasTach); }
function profileById(id) { return S.settings?.profiles.find(p => p.id === id); }
function tempColor(t) { return t == null ? '#5b647d' : t < 60 ? '#00e5ff' : t < 75 ? '#3ddc97' : t < 85 ? '#ffb020' : '#ff4d5e'; }

function onState(st) {
  const prev = S.state;
  S.state = st;
  const h = S.history;
  h.cpu.push(st.cpuTemp); h.gpu.push(st.gpuTemp);
  if (h.cpu.length > 180) { h.cpu.shift(); h.gpu.shift(); }

  document.documentElement.style.setProperty('--accent', st.active.reason === 'failsafe' ? '#ff4d5e' : st.active.color);
  $('#activeName').textContent = st.active.game ?? st.active.profileName;
  $('#activeReason').textContent = { game: 'In gioco · ' + st.active.profileName, test: 'Stress test', default: 'Quando non giochi', failsafe: 'Temperatura critica' }[st.active.reason] ?? '';
  $('#mbName').textContent = st.motherboard || '—';

  const fansChanged = !prev || prev.fans.map(f => f.id + f.name + f.hidden + f.group + f.hasTach).join() !== st.fans.map(f => f.id + f.name + f.hidden + f.group + f.hasTach).join();
  // The Fans page only needs a redraw when its list of channels changes: names, groups and visibility are already shown by its own controls.
  const fanIdsChanged = !prev || prev.fans.map(f => f.id + f.hasTach).join() !== st.fans.map(f => f.id + f.hasTach).join();
  const activeChanged = !prev || prev.active.profileId !== st.active.profileId || prev.active.gameExe !== st.active.gameExe || prev.active.reason !== st.active.reason
    || prev.conflictGcc !== st.conflictGcc || prev.error !== st.error || prev.cpuSensorsOk !== st.cpuSensorsOk;
  if (S.page === 'home' && (fansChanged || activeChanged || !$('#powerCard'))) renderHome();
  else if (S.page === 'fans' && fanIdsChanged && dragIdx < 0) renderFansPage();
  else if (S.page === 'games' && prev && prev.runningGames.join() !== st.runningGames.join()) renderGames();
  liveUpdate();
}

/* Sends a change to the settings and applies it locally at once, so the host's echo matches what the page shows. */
function sendOptions(options) {
  Object.assign(S.settings, options);
  api.send('setOptions', { options });
}

function onSettings(data) {
  // The host echoes every change. If the echo matches what we already have, the page is already right: a redraw would only flash.
  if (S.settings && JSON.stringify(S.settings) === JSON.stringify(data.settings) && JSON.stringify(S.icons) === JSON.stringify(data.icons || {})) return;
  const first = !S.settings;
  S.settings = data.settings;
  S.icons = data.icons || {};
  // Not while a point is being dragged: the draft is newer than the echo.
  if (dragIdx < 0) pickProfile();
  if (first && !S.settings.setupDone) openSetup();
  // These pages update their own state while sliders are dragged: a full redraw would interrupt the drag.
  if (S.page === 'overlay' && $('#ovPreview')) { if ($('#ovOn').checked !== S.settings.overlay.enabled) renderOverlay(); else updateOverlayPreview(); }
  else if (S.page === 'lights' && $('.rgb-card')) return;
  else if (S.page === 'fans' && dragIdx >= 0) return;
  else render();
}

/* live values updated every tick without re-rendering */
function liveUpdate() {
  const st = S.state; if (!st) return;
  for (const f of st.fans) {
    setSpin(f.id, f.hasTach ? f.rpm : null, f.percent);
    const each = (attr, fn) => $$(`[${attr}="${CSS.escape(f.id)}"]`).forEach(fn);
    each('data-rpmtext', e => { e.textContent = !f.hasTach || f.rpm == null ? '—' : f.rpm < 1 ? 'Ferma' : fmt(f.rpm) + ' RPM'; });
    each('data-how', e => {
      e.textContent = FAN_MODE[f.mode] ?? `al ${fmt(f.percent)}%`;
      e.className = 'fan-how' + (f.mode === 'failsafe' ? ' hot' : f.mode === 'identify' ? ' warn' : '');
    });
  }
  $$('[data-grpm]').forEach(e => {
    const r = st.fans.filter(f => f.controllable && f.group === e.dataset.grpm && f.hasTach && f.rpm != null).map(f => f.rpm);
    e.textContent = !r.length ? '' : Math.max(...r) < 1 ? 'Ferme' : fmt(r.reduce((a, b) => a + b, 0) / r.length) + ' RPM';
  });
  if (S.page === 'home') {
    gauge('cpu', st.cpuTemp, st.cpuLoad, st.cpuPower);
    gauge('gpu', st.gpuTemp, st.gpuLoad, st.gpuPower, st.gpuHotspot);
    drawChart();
    updatePower();
  }
  if (isOn('fans', 'speed')) updateCurveNow();
}

/* ================= home ================= */
const FAN_MODE = { bios: 'Automatico', readonly: 'Solo lettura', failsafe: 'Al massimo', identify: 'In prova' };

/* The card that offers to link a game GameFans saw running. */
function suggestBox() {
  const g = S.suggest;
  if (!g || S.settings?.games.some(x => x.exe.toLowerCase() === g.exe.toLowerCase())) return '';
  return `<div class="glass suggest">${gameIcon(g.icon)}<div><b>Vuoi collegare ${esc(g.name)}?</b><small>Quando lo apri, le ventole passeranno al profilo dei giochi.</small></div>
    <div class="row"><button class="btn small" data-suggest="no">No, grazie</button><button class="btn small primary" data-suggest="yes">Collega</button></div></div>`;
}
document.addEventListener('click', e => {
  const b = e.target.closest('[data-suggest]'); if (!b || !S.suggest) return;
  const g = S.suggest; S.suggest = null;
  if (b.dataset.suggest === 'yes') addGames([{ exe: g.exe, name: g.name, path: g.path }]);
  else api.send('ignoreGame', { exe: g.exe });
  render();
});

function homeAlerts(st) {
  const list = [], install = (label, extra) => `<button class="btn primary small" onclick="this.disabled=true;this.textContent='Installazione…';api.send('installDriver'${extra})">${label}</button>`;
  if (S.app?.driver === false) list.push(['err', '<b>Manca il driver PawnIO.</b> Senza, GameFans non può comandare le ventole né leggere la CPU.', install('Installa', '')]);
  else if (st.cpuSensorsOk === false) list.push(['err', '<b>Non riesco a leggere la CPU.</b> Reinstalla il driver: GameFans si riavvia da solo. Se non basta, chiudi gli altri programmi di monitoraggio e riavvia il PC.', install('Reinstalla', ',{reinstall:true}')]);
  if (S.app?.writeError) list.push(['err', `<b>Non riesco a salvare le impostazioni</b> in ${esc(S.app.dataDir)}: valgono solo finché l'app resta aperta.<br><small>${esc(S.app.writeError)}</small>`]);
  if (st.error) list.push(['err', esc(st.error)]);
  if (st.conflictGcc) list.push(['warn', '<b>GIGABYTE Control Center è aperto</b> e può cambiare le ventole al posto di GameFans: chiudilo.']);
  return list;
}

function renderHome() {
  const st = S.state, s = S.settings, el = $('#page-home');
  if (!st || !s) { el.innerHTML = '<div class="spinner"></div>'; return; }
  const a = st.active, alerts = homeAlerts(st);
  const game = a.reason === 'game' ? s.games.find(g => g.exe === a.gameExe) : null;
  const [title, desc] = a.reason === 'failsafe' ? ['Temperatura critica', 'Tutte le ventole sono al massimo finché non scende.']
    : a.reason === 'test' ? ['Stress test in corso', `Profilo ${esc(a.profileName)}`]
    : a.reason === 'game' ? [esc(a.game), 'In esecuzione']
    : alerts.length ? ["C'è qualcosa da sistemare", 'Leggi l\'avviso qui sopra.'] : ['Tutto a posto', 'Nessun gioco aperto'];
  const icon = a.gameExe && S.icons[a.gameExe] ? `<img src="${S.icons[a.gameExe]}" alt="">` : a.reason === 'game' ? ICONS.game : a.reason === 'failsafe' || a.reason === 'test' ? ICONS.fire : alerts.length ? ICONS.warn : ICONS.check;
  const pick = game ? `<label class="home-profile"><span>Profilo per questo gioco</span>${profileSelect(game.profileId, 'id="homeProfile"', true)}</label>`
    : a.reason === 'default' ? `<label class="home-profile"><span>Profilo</span>${profileSelect(s.defaultProfileId, 'id="homeProfile"')}</label>` : '';

  el.innerHTML = `
    ${alerts.map(([k, html, btn]) => `<div class="alert ${k}" role="alert"><div>${html}</div>${btn ?? ''}</div>`).join('')}
    ${suggestBox()}
    <div class="glass card hero ${a.reason === 'failsafe' ? 'hot' : ''}">
      <div class="hero-icon">${icon}</div>
      <div class="hero-text"><h1>${title}</h1><p>${desc}</p></div>
      ${pick}
    </div>
    <div class="dash-grid">
      ${gaugeCard('cpu', 'Processore', st.cpuName)}
      ${gaugeCard('gpu', 'Scheda video', st.gpuName)}
      <div class="glass chart-card">
        <div class="label">Ultimi 3 minuti
          <span class="legend"><span><i style="background:var(--cyan)"></i>CPU</span><span><i style="background:var(--pink)"></i>GPU</span></span></div>
        <canvas id="chart" role="img" aria-label="Temperature di CPU e GPU negli ultimi 3 minuti"></canvas>
      </div>
    </div>
    <div class="glass card fan-lines">${visibleFans().map(f => `
      <div class="fan-line" data-id="${esc(f.id)}">
        <div class="fan-svg">${fanSvg(f.id)}</div>
        <span class="fan-name">${esc(f.name)}</span>
        <b class="num" data-rpmtext="${esc(f.id)}">—</b>
        <span class="fan-how" data-how="${esc(f.id)}"></span>
      </div>`).join('') || '<p class="fan-sub">Nessuna ventola rilevata.</p>'}
    </div>
    <div class="glass card power-card" id="powerCard">
      <div class="energy">
        <div><b class="num" id="pwWall">—</b><small>adesso, dalla presa</small></div>
        <div><b class="num" id="enSession">—</b><small>da quando il PC è acceso</small></div>
        <div><b class="num" id="enMonth">—</b><small>stima al mese</small></div>
      </div>
      ${adv('energy', `
        <div class="energy-opts">
          <label>Prezzo dell'energia <span><input type="number" id="enPrice" min="0" max="5" step="0.01" value="${s.energyPrice ?? 0.3}"> €/kWh</span></label>
          <label>PC acceso <span><input type="number" id="enHours" min="0.5" max="24" step="0.5" value="${s.hoursPerDay ?? 4}"> ore al giorno</span></label>
          <label>Efficienza dell'alimentatore <span><input type="number" id="pwEff" min="50" max="99" value="${s.psuEfficiency ?? 90}"> %${help('Circa 85 per un alimentatore Bronze, 90 per Gold, 92 per Platinum, 94 per Titanium.')}</span></label>
        </div>
        <div class="energy-more">
          <div class="stat"><small>Energia da quando il PC è acceso</small><b class="num" id="enSessionKwh">—</b><small class="num" id="enSessionSub"></small></div>
          <div class="stat"><small>Parziale <button class="btn small" id="enReset">Azzera</button></small><b class="num" id="enTrip">—</b><small class="num" id="enTripSub"></small></div>
          <div class="stat"><small>Energia al mese</small><b class="num" id="enMonthKwh">—</b><small class="num" id="enMonthSub"></small></div>
          <div class="stat"><small>Usati dai componenti</small><b class="num" id="pwTotal">—</b><small class="num" id="pwMeasured"></small></div>
        </div>
        <div class="power-bar" id="pwBar"></div>
        <div class="power-list" id="pwList"></div>`, `Dettagli dei consumi`)}
      ${help('CPU e GPU sono misurati dai sensori, il resto è una stima: per il consumo esatto serve un misuratore alla presa.<br><br>Il conto riguarda il solo PC, senza monitor, e il tempo in cui GameFans è aperto.')}
    </div>`;
  $('#homeProfile')?.addEventListener('change', e => {
    if (game) { const list = clone(s.games); list.find(g => g.exe === game.exe).profileId = e.target.value; saveGames(list); }
    else setDefaultProfile(e.target.value);
  });
  liveUpdate();
}
function setDefaultProfile(id) { S.settings.defaultProfileId = id; api.send('setDefaultProfile', { id }); }

const POWER_COLORS = { cpu: '#00e5ff', gpu: '#ff2e88', board: '#8b5cff', ram: '#3ddc97', storage: '#ffb020', fans: '#5ab8ff', other: '#8a94a6' };

function updatePower() {
  const p = S.state?.power, card = $('#powerCard');
  if (!card) return;
  if (!p) { card.classList.add('hidden'); return; }
  card.classList.remove('hidden');
  $('#pwWall').textContent = fmt(p.wallEstimate) + ' W';
  $('#pwTotal').textContent = fmt(p.dcTotal) + ' W';
  const measured = p.items.filter(i => i.measured).reduce((a, i) => a + i.watts, 0);
  $('#pwMeasured').textContent = `${fmt(measured)} W misurati, il resto stimato`;
  updateEnergy(p);

  const bar = $('#pwBar'), list = $('#pwList');
  // Build once, then only resize, so widths animate smoothly.
  if (bar.childElementCount !== p.items.length) {
    bar.innerHTML = p.items.map(i => `<i data-pk="${i.key}" style="background:${POWER_COLORS[i.key] ?? '#8a94a6'}" title="${esc(i.name)}"></i>`).join('');
    list.innerHTML = p.items.map(i => `
      <div class="pw-row" data-pr="${i.key}">
        <span class="pw-dot" style="background:${POWER_COLORS[i.key] ?? '#8a94a6'}"></span>
        <div class="pw-name">${esc(i.name)} <small>${esc(i.detail)}</small></div>
        <b class="num pw-w"></b>
      </div>`).join('');
  }
  for (const i of p.items) {
    const seg = $(`[data-pk="${i.key}"]`, bar);
    if (seg) seg.style.flexGrow = Math.max(0.001, i.watts);
    const row = $(`[data-pr="${i.key}"]`, list);
    if (row) $('.pw-w', row).textContent = (i.measured ? '' : '≈ ') + fmt(i.watts) + ' W';
  }
}

const kwh = wh => fmt(wh / 1000, wh < 1000 ? 3 : wh < 10000 ? 2 : 1) + ' kWh';
const euro = v => v.toLocaleString('it-IT', { style: 'currency', currency: 'EUR' });
const energyCost = wh => { const v = wh / 1000 * (S.settings?.energyPrice ?? 0.3); return v > 0 && v < 0.01 ? 'meno di 1 cent' : euro(v); };
const duration = s => s < 60 ? Math.floor(s) + ' s' : s < 3600 ? Math.floor(s / 60) + ' min' : `${Math.floor(s / 3600)} h ${Math.floor(s % 3600 / 60)} min`;

function updateEnergy(p) {
  for (const [id, key, min, max] of [['#enPrice', 'energyPrice', 0, 5], ['#enHours', 'hoursPerDay', 0.5, 24], ['#pwEff', 'psuEfficiency', 50, 99]]) {
    const input = $(id);
    if (input.dataset.bound) continue;
    input.dataset.bound = '1';
    input.addEventListener('change', () => {
      let v = parseFloat(input.value);
      if (key === 'psuEfficiency') v = Math.round(v);
      if (Number.isFinite(v)) sendOptions({ [key]: Math.max(min, Math.min(max, v)) });
      input.value = S.settings[key];
      if (S.state?.power) updateEnergy(S.state.power);
    });
  }
  const reset = $('#enReset');
  if (!reset.dataset.bound) {
    reset.dataset.bound = '1';
    reset.addEventListener('click', () => api.send('resetEnergy'));
  }
  $('#enSession').textContent = energyCost(p.sessionWh);
  $('#enSessionKwh').textContent = kwh(p.sessionWh);
  $('#enSessionSub').textContent = `in ${duration(p.sessionSec)}`;
  $('#enTrip').textContent = kwh(p.tripWh);
  $('#enTripSub').textContent = `${energyCost(p.tripWh)} in ${duration(p.tripSec)}`;
  // Average since power-on; in the first minute the current draw is a better guide than a handful of readings.
  const avg = p.sessionSec >= 60 ? p.sessionWh * 3600 / p.sessionSec : p.wallEstimate;
  const month = avg * (S.settings?.hoursPerDay ?? 4) * 30;
  $('#enMonth').textContent = energyCost(month);
  $('#enMonthKwh').textContent = kwh(month);
  $('#enMonthSub').textContent = `media ${fmt(avg)} W`;
}

function gaugeCard(key, label, name) {
  const r = 80, c = 2 * Math.PI * r, arc = c * 240 / 360;
  return `<div class="glass gauge-card">
    <div class="label">${label}<b title="${esc(name)}">${esc(name)}</b></div>
    <div class="gauge" id="g-${key}">
      <svg viewBox="0 0 200 165" aria-hidden="true">
        <defs><linearGradient id="gg-${key}" x1="0" x2="1"><stop offset="0" stop-color="${key === 'cpu' ? '#00e5ff' : '#ff2e88'}"/><stop offset="1" stop-color="#8b5cff"/></linearGradient></defs>
        <circle class="track" cx="100" cy="100" r="${r}" fill="none" stroke-width="14" stroke-linecap="round" stroke-dasharray="${arc} ${c}" transform="rotate(150 100 100)"/>
        <circle class="arc" cx="100" cy="100" r="${r}" fill="none" stroke="url(#gg-${key})" stroke-width="14" stroke-linecap="round" stroke-dasharray="0 ${c}" transform="rotate(150 100 100)" data-arc="${arc}" data-c="${c}"/>
      </svg>
      <div class="value num"><b>—</b><span>°</span></div>
    </div>
    <div class="gauge-foot num" data-s="foot">—</div>
  </div>`;
}

function gauge(key, temp, load, power, hotspot) {
  const g = $('#g-' + key); if (!g) return;
  const arcEl = $('.arc', g);
  const arc = +arcEl.dataset.arc, c = +arcEl.dataset.c;
  const frac = Math.max(0, Math.min(1, ((temp ?? 20) - 20) / 80));
  arcEl.setAttribute('stroke-dasharray', `${arc * frac} ${c}`);
  arcEl.style.setProperty('--gc', tempColor(temp));
  const v = $('.value b', g);
  animateNumber(v, temp);
  v.style.color = tempColor(temp);
  $('[data-s=foot]', g.closest('.gauge-card')).textContent =
    [load == null ? null : `${fmt(load)}% di carico`, power == null ? null : `${fmt(power)} W`, hotspot == null ? null : `punto più caldo ${fmt(hotspot)}°`].filter(Boolean).join(' · ') || '—';
}

function animateNumber(el, to) {
  if (to == null) { el.textContent = '—'; return; }
  const from = parseFloat(el.dataset.v ?? to);
  el.dataset.v = to;
  const t0 = performance.now();
  const step = t => {
    const k = Math.min(1, (t - t0) / 700), e = 1 - Math.pow(1 - k, 3);
    el.textContent = Math.round(from + (to - from) * e);
    if (k < 1) requestAnimationFrame(step);
  };
  requestAnimationFrame(step);
}

function drawChart() {
  const cv = $('#chart'); if (!cv) return;
  const dpr = devicePixelRatio || 1, w = cv.clientWidth, h = cv.clientHeight;
  if (cv.width !== w * dpr || cv.height !== h * dpr) { cv.width = w * dpr; cv.height = h * dpr; }
  const ctx = cv.getContext('2d');
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.clearRect(0, 0, w, h);
  const pad = { l: 30, r: 6, t: 8, b: 18 }, lo = 20, hi = 100;
  const X = i => pad.l + (w - pad.l - pad.r) * i / 179, Y = v => pad.t + (h - pad.t - pad.b) * (1 - (v - lo) / (hi - lo));
  ctx.font = '12px Segoe UI'; ctx.fillStyle = '#8a94b0'; ctx.strokeStyle = 'rgba(255,255,255,.06)'; ctx.lineWidth = 1;
  for (let v = 20; v <= 100; v += 20) {
    ctx.beginPath(); ctx.moveTo(pad.l, Y(v)); ctx.lineTo(w - pad.r, Y(v)); ctx.stroke();
    ctx.fillText(v + '°', 2, Y(v) + 4);
  }
  const series = [[S.history.cpu, '#00e5ff'], [S.history.gpu, '#ff2e88']];
  for (const [data, col] of series) {
    const off = 180 - data.length;
    const pts = data.map((v, i) => v == null ? null : [X(i + off), Y(Math.max(lo, Math.min(hi, v)))]).filter(Boolean);
    if (pts.length < 2) continue;
    const grad = ctx.createLinearGradient(0, pad.t, 0, h - pad.b);
    grad.addColorStop(0, col + '55'); grad.addColorStop(1, col + '00');
    ctx.beginPath(); ctx.moveTo(pts[0][0], h - pad.b);
    pts.forEach(p => ctx.lineTo(p[0], p[1]));
    ctx.lineTo(pts.at(-1)[0], h - pad.b); ctx.closePath(); ctx.fillStyle = grad; ctx.fill();
    ctx.beginPath(); pts.forEach((p, i) => i ? ctx.lineTo(p[0], p[1]) : ctx.moveTo(p[0], p[1]));
    ctx.strokeStyle = col; ctx.lineWidth = 2.2; ctx.shadowColor = col; ctx.shadowBlur = 10; ctx.stroke(); ctx.shadowBlur = 0;
    const last = pts.at(-1);
    ctx.beginPath(); ctx.arc(last[0], last[1], 4, 0, Math.PI * 2); ctx.fillStyle = col; ctx.fill();
  }
}
addEventListener('resize', () => S.page === 'home' && drawChart());

/* ================= fans ================= */
function renderFansPage() {
  const el = $('#page-fans');
  if (!S.state || !S.settings) { el.innerHTML = '<div class="spinner"></div>'; return; }
  const box = tabShell('fans', 'Ventole');
  S.tab.fans === 'names' ? renderFanNames(box) : renderSpeeds(box);
  liveUpdate();
}

/* Applies a fan change locally at once (same rules as the host), then sends it: the echo then matches and nothing is redrawn. */
function sendFan(id, change) {
  const s = S.settings;
  if ('label' in change) { if (change.label) s.fanLabels[id] = change.label; else delete s.fanLabels[id]; }
  if ('group' in change) s.fanGroups[id] = change.group;
  if ('hidden' in change) { s.hiddenFans = s.hiddenFans.filter(x => x !== id); if (change.hidden) s.hiddenFans.push(id); }
  api.send('setFan', { id, ...change });
}

function renderFanNames(el) {
  const st = S.state, empty = st.fans.filter(f => !f.hasTach).length;
  const list = S.showEmptyFans ? st.fans : st.fans.filter(f => f.hasTach);
  el.innerHTML = `
    <p class="lead">Dai un nome alle ventole. Con <b>Prova</b> una gira al massimo per 6 secondi, così capisci qual è.</p>
    <div class="glass card fan-list">${list.map(f => `
      <div class="fan-row ${f.hidden ? 'hiddenfan' : ''}">
        <div class="fan-svg">${fanSvg(f.id)}</div>
        <input type="text" value="${esc(f.name)}" data-label="${esc(f.id)}" placeholder="${esc(f.defaultName)}" aria-label="Nome della ventola ${esc(f.defaultName)}">
        ${f.controllable ? `<select data-group="${esc(f.id)}" aria-label="Dove si trova ${esc(f.name)}">${Object.entries(GROUPS).map(([k, v]) => `<option value="${k}" ${f.group === k ? 'selected' : ''}>${v}</option>`).join('')}</select>`
          : `<span class="fan-sub">Solo lettura${help('Questa ventola dice la sua velocità, ma non si può comandare dal PC.')}</span>`}
        <b class="num" data-rpmtext="${esc(f.id)}">—</b>
        ${f.controllable ? `<button class="btn small" data-identify="${esc(f.id)}">${ICONS.bolt}Prova</button>` : '<span></span>'}
        <label class="check"><input type="checkbox" data-hide="${esc(f.id)}" ${f.hidden ? '' : 'checked'}>Mostra nella Home</label>
      </div>`).join('')}
    </div>
    ${empty ? `<div class="empty-fans"><span class="fan-sub">${empty === 1 ? '1 attacco senza ventola' : empty + ' attacchi senza ventola'}${S.showEmptyFans ? '' : empty === 1 ? ', nascosto' : ', nascosti'}.</span>
      <button class="btn small" id="emptyFans">${S.showEmptyFans ? 'Nascondi' : 'Mostra'}</button></div>` : ''}`;
  $('#emptyFans')?.addEventListener('click', () => { S.showEmptyFans = !S.showEmptyFans; renderFansPage(); });
  $$('[data-label]', el).forEach(i => i.addEventListener('change', () => sendFan(i.dataset.label, { label: i.value.trim() })));
  $$('[data-group]', el).forEach(s => s.addEventListener('change', () => sendFan(s.dataset.group, { group: s.value })));
  $$('[data-hide]', el).forEach(c => c.addEventListener('change', () => {
    c.closest('.fan-row').classList.toggle('hiddenfan', !c.checked);
    sendFan(c.dataset.hide, { hidden: !c.checked });
  }));
  $$('[data-identify]', el).forEach(b => b.addEventListener('click', () => {
    api.send('identify', { id: b.dataset.identify });
    toast('Ventola al massimo per 6 secondi', 'Ascolta quale accelera', '#ffb020', ICONS.bolt);
  }));
}

/* ================= profiles ================= */
const LEVELS = ['Silenziosa', 'Bilanciata', 'Aggressiva'];
/* What each choice means for each kind of fan. The first profiles of the app use the same curves (Models.cs, CreateDefault). */
const LEVEL_POINTS = {
  cpu: { 'Silenziosa': [[45, 25], [65, 35], [78, 55], [88, 85], [93, 100]], 'Bilanciata': [[40, 35], [60, 50], [72, 70], [82, 90], [90, 100]], 'Aggressiva': PRESETS['Aggressiva'] },
  case: { 'Silenziosa': [[45, 25], [65, 35], [80, 60], [88, 100]], 'Bilanciata': [[40, 40], [60, 55], [72, 75], [82, 100]], 'Aggressiva': PRESETS['Aggressiva'] },
  gpu: { 'Silenziosa': [[50, 30], [65, 40], [75, 60], [83, 100]], 'Bilanciata': [[40, 30], [55, 45], [65, 60], [75, 80], [83, 100]], 'Aggressiva': PRESETS['Aggressiva'] },
};
const toPoints = list => list.map(([t, p]) => ({ t, p }));
const samePoints = (pts, list) => pts.length === list.length && list.every(([t, p], i) => pts[i].t === t && pts[i].p === p);

const groupOf = key => key.startsWith('g:') ? key.slice(2) : (S.state?.fans.find(f => f.id === key.slice(2))?.group ?? 'cpu');
const ruleOf = key => (key.startsWith('g:') ? S.draft.groups : S.draft.fans)?.[key.slice(2)];
/* Which of the simple choices a rule corresponds to. */
function levelOf(key) {
  const rule = ruleOf(key);
  if (!rule) return key.startsWith('g:') ? 'auto' : 'inherit';
  if (S.edit === key) return 'custom';
  if (rule.mode === 'bios') return 'auto';
  if (rule.mode === 'curve') for (const l of LEVELS)
    if (samePoints(rule.points, LEVEL_POINTS[groupOf(key)][l]) || samePoints(rule.points, PRESETS[l])) return l;
  return 'custom';
}
function ruleFor(key, create) {
  const d = S.draft, bag = key.startsWith('g:') ? (d.groups ??= {}) : (d.fans ??= {}), id = key.slice(2);
  if (!bag[id] && create) bag[id] = { mode: 'curve', fixed: 50, source: defaultSource(key), points: toPoints(LEVEL_POINTS[groupOf(key)]['Bilanciata']) };
  return bag[id];
}
/* The rule open in the editor. */
const currentRule = () => S.edit ? ruleFor(S.edit) : null;
function defaultSource(key) { return { gpu: 'virtual/gpu', case: 'virtual/max' }[groupOf(key)] ?? 'virtual/cpu'; }

/* Every change is applied at once. "Annulla" goes back to how the profile was before this round of changes. */
function saveDraft() {
  const i = S.settings.profiles.findIndex(p => p.id === S.draft.id);
  if (i < 0) return;
  const before = S.settings.profiles[i];
  if (JSON.stringify(before) === JSON.stringify(S.draft)) return;
  S.settings.profiles[i] = clone(S.draft);
  api.send('saveProfile', { profile: S.draft });
  undoToast('Profilo aggiornato', S.draft.name, () => {
    const at = S.settings.profiles.findIndex(p => p.id === before.id);
    if (at < 0) return;
    S.settings.profiles[at] = before;
    api.send('saveProfile', { profile: before });
    if (S.selProfile === before.id) { S.draft = clone(before); S.edit = null; }
    render();
  }, { key: 'profile:' + before.id });
}

function setLevel(key, level) {
  if (S.edit === key) S.edit = null;
  if (level === 'inherit') delete S.draft.fans[key.slice(2)];
  else {
    const rule = ruleFor(key, true);
    if (level === 'auto') rule.mode = 'bios';
    else if (level === 'custom') {
      if (rule.mode === 'bios') rule.mode = 'curve';
      if (!rule.points.length) rule.points = toPoints(LEVEL_POINTS[groupOf(key)]['Bilanciata']);
      S.edit = key;
    } else { rule.mode = 'curve'; rule.points = toPoints(LEVEL_POINTS[groupOf(key)][level]); }
  }
  saveDraft();
  renderEditor();
}

function newProfile(base, name) {
  const p = { id: Math.random().toString(36).slice(2, 10), name, color: COLORS[Math.floor(Math.random() * 6)], builtIn: false,
    groups: base.builtIn ? clone(profileById('gaming')?.groups ?? {}) : clone(base.groups), fans: base.builtIn ? {} : clone(base.fans) };
  S.settings.profiles.push(p);
  S.selProfile = p.id; S.draft = clone(p); S.edit = null;
  api.send('saveProfile', { profile: p });
  renderFansPage();
  const input = $('#pName'); input?.focus(); input?.select();
}

function deleteProfile(d) {
  const s = S.settings, before = { index: s.profiles.findIndex(p => p.id === d.id), profile: profileById(d.id), games: clone(s.games), def: s.defaultProfileId, game: s.gameProfileId };
  // Same rules as the host, so the page is right at once.
  s.profiles.splice(before.index, 1);
  if (s.defaultProfileId === d.id) s.defaultProfileId = 'bios';
  if (s.gameProfileId === d.id) s.gameProfileId = profileById('gaming') ? 'gaming' : 'bios';
  s.games.filter(g => g.profileId === d.id).forEach(g => { g.profileId = ''; });
  api.send('deleteProfile', { id: d.id });
  S.selProfile = null; pickProfile();
  renderFansPage();
  undoToast('Profilo eliminato', d.name, () => {
    S.settings.profiles.splice(before.index, 0, before.profile);
    api.send('saveProfile', { profile: before.profile, index: before.index });
    if (before.def === d.id) setDefaultProfile(d.id);
    if (before.game === d.id) sendOptions({ gameProfileId: d.id });
    // Only the games that lost this profile: other changes made meanwhile stay.
    const lost = new Set(before.games.filter(g => g.profileId === d.id).map(g => g.exe));
    if (lost.size) saveGames(S.settings.games.map(g => lost.has(g.exe) ? { ...g, profileId: d.id } : g));
    S.selProfile = d.id; S.draft = clone(before.profile);
    render();
  });
}

/* Keeps the selected profile valid. */
function pickProfile() {
  if (!S.selProfile || !profileById(S.selProfile)) S.selProfile = profileById(S.settings.gameProfileId)?.id ?? S.settings.profiles[0].id;
  S.draft = clone(profileById(S.selProfile));
}

function renderSpeeds(el) {
  const s = S.settings;
  const tag = p => [s.defaultProfileId === p.id ? 'quando non giochi' : '', s.gameProfileId === p.id ? 'quando giochi' : ''].filter(Boolean).join(' e ');
  el.innerHTML = `
    <div class="glass card when">
      <label><span>Quando non giochi</span>${profileSelect(s.defaultProfileId, 'id="whenIdle"')}</label>
      <label><span>Quando giochi${help('Vale per tutti i giochi collegati. In <b>Giochi e App</b> puoi dare a un gioco un profilo diverso.')}</span>${profileSelect(s.gameProfileId, 'id="whenGame"')}</label>
    </div>
    <h2>Regola i profili</h2>
    <div class="pills" id="profileList">${s.profiles.map(p => `
      <button class="pill" data-pid="${esc(p.id)}" aria-pressed="${p.id === S.selProfile}"><i style="background:${p.color}"></i>${esc(p.name)}${tag(p) ? `<small>${tag(p)}</small>` : ''}</button>`).join('')}
      <button class="pill add" id="newProfile">${ICONS.plus}Nuovo</button></div>
    <div class="glass card editor" id="editor"></div>`;
  $('#whenIdle').addEventListener('change', e => { setDefaultProfile(e.target.value); renderFansPage(); });
  $('#whenGame').addEventListener('change', e => { sendOptions({ gameProfileId: e.target.value }); renderFansPage(); });
  $$('[data-pid]', el).forEach(b => b.addEventListener('click', () => {
    S.selProfile = b.dataset.pid; S.edit = null; pickProfile();
    $$('[data-pid]', el).forEach(x => x.setAttribute('aria-pressed', x === b));
    renderEditor();
  }));
  $('#newProfile').addEventListener('click', () => newProfile(profileById(S.selProfile), 'Nuovo profilo'));
  renderEditor();
}

function levelSeg(key) {
  const cur = levelOf(key);
  return `<div class="seg" role="group" aria-label="Velocità">${[['auto', 'Automatico'], ...LEVELS.map(l => [l, l]), ['custom', 'Su misura']].map(([v, l]) =>
    `<button data-level="${esc(key)}|${v}" class="${v === cur ? 'on' : ''}" aria-pressed="${v === cur}">${l}</button>`).join('')}</div>`;
}

function renderEditor() {
  const ed = $('#editor'), d = S.draft, s = S.settings;
  if (!ed || !d) return;
  if (d.builtIn) {
    ed.innerHTML = `<div class="bios-box">${ICONS.bios}<p>GameFans non tocca le ventole: decide il BIOS del PC.</p></div>`;
    return;
  }
  const fans = (S.state?.fans ?? []).filter(f => f.controllable && f.hasTach && !f.hidden);
  const has = g => fans.some(f => f.group === g);
  const ruleBox = key => S.edit === key ? '<div id="ruleBox"></div>' : '';
  const customNote = key => levelOf(key) === 'custom' && S.edit !== key ? `<button class="btn small" data-level="${esc(key)}|custom">${ruleOf(key).mode === 'fixed' ? `Fissa al ${fmt(ruleOf(key).fixed)}%` : 'Modifica curva'}</button>` : '';
  const curves = Object.keys(GROUPS).filter(g => has(g) && d.groups?.[g]?.mode === 'curve');

  ed.innerHTML = `
    <div class="editor-head">
      <input type="text" id="pName" value="${esc(d.name)}" aria-label="Nome del profilo">
      <button class="btn small" id="dupProfile">Duplica</button>
      <button class="btn small danger" id="delProfile">${ICONS.trash}Elimina</button>
    </div>
    ${Object.entries(GROUPS).filter(([g]) => has(g)).map(([g, name]) => `
      <div class="speed-row"><b>${name}</b>${levelSeg('g:' + g)}${customNote('g:' + g)}<span class="num fan-sub" data-grpm="${g}"></span></div>${ruleBox('g:' + g)}`).join('')
      || '<p class="fan-sub">Nessuna ventola comandabile.</p>'}
    <div class="row editor-foot"><button class="btn" id="tryProfile">${ICONS.fire}Prova sotto sforzo</button><span class="fan-sub">Le modifiche valgono subito.</span></div>
    ${adv('speeds', `
      ${curves.length ? `<h3>Temperatura da seguire</h3>${curves.map(g => setRow(`Ventole ${GROUPS[g]}`, `<select data-src="${g}" aria-label="Temperatura per le ventole ${GROUPS[g]}">${sourceOptions(d.groups[g].source)}</select>`)).join('')}` : ''}
      <h3>Una ventola diversa dalle altre</h3>
      ${fans.map(f => { const key = 'f:' + f.id, cur = levelOf(key); return `<div class="set-row"><div>${esc(f.name)}<small>${GROUPS[f.group]}</small></div><div class="row">${customNote(key)}
        <select data-flevel="${esc(key)}" aria-label="Velocità di ${esc(f.name)}">${[['inherit', 'Come le altre'], ['auto', 'Automatico'], ...LEVELS.map(l => [l, l]), ['custom', 'Su misura']].map(([v, l]) => `<option value="${v}" ${v === cur ? 'selected' : ''}>${l}</option>`).join('')}</select></div></div>${ruleBox(key)}`; }).join('')}
      <h3>Colore del profilo</h3>
      <div class="swatches">${COLORS.map(c => `<button style="background:${c}" class="${c === d.color ? 'on' : ''}" data-color="${c}" aria-label="Colore ${c}" aria-pressed="${c === d.color}"></button>`).join('')}</div>
      <h3>Per tutti i profili</h3>
      ${numRow('data-num', 'failsafeCpu', 'Temperatura critica della CPU', s.failsafeCpu, '°C', 70, 105, { tip: 'Sopra questa temperatura tutte le ventole vanno al massimo.' })}
      ${numRow('data-num', 'failsafeGpu', 'Temperatura critica della GPU', s.failsafeGpu, '°C', 65, 95)}
      ${numRow('data-num', 'rampUpPerSec', 'Quanto in fretta accelerano', s.rampUpPerSec, '% al secondo', 1, 100)}
      ${numRow('data-num', 'rampDownPerSec', 'Quanto in fretta rallentano', s.rampDownPerSec, '% al secondo', 1, 100, { tip: 'Un valore basso evita che il rumore salga e scenda di continuo.' })}`)}`;

  $('#pName').addEventListener('change', e => { d.name = e.target.value.trim() || d.name; e.target.value = d.name; saveDraft(); renderPills(); });
  $('#dupProfile').addEventListener('click', () => newProfile(d, d.name + ' (copia)'));
  $('#delProfile').addEventListener('click', () => deleteProfile(d));
  $('#tryProfile').addEventListener('click', () => { stressChoice.profileId = d.id; go('perf', 'stress'); });
  $$('[data-level]', ed).forEach(b => b.addEventListener('click', () => {
    const at = b.dataset.level.lastIndexOf('|'); setLevel(b.dataset.level.slice(0, at), b.dataset.level.slice(at + 1));
    $(`[data-level="${CSS.escape(b.dataset.level)}"]`, ed)?.focus();
  }));
  $$('[data-flevel]', ed).forEach(x => x.addEventListener('change', () => { setLevel(x.dataset.flevel, x.value); $(`[data-flevel="${CSS.escape(x.dataset.flevel)}"]`, ed)?.focus(); }));
  $$('[data-src]', ed).forEach(x => x.addEventListener('change', () => { d.groups[x.dataset.src].source = x.value; saveDraft(); }));
  $$('[data-color]', ed).forEach(c => c.addEventListener('click', () => {
    d.color = c.dataset.color; saveDraft(); renderPills();
    $$('[data-color]', ed).forEach(x => { x.classList.toggle('on', x === c); x.setAttribute('aria-pressed', x === c); });
    drawCurve();
  }));
  bindNumbers(ed);
  renderRule();
  liveUpdate();
}
function renderPills() {
  for (const p of S.settings.profiles) {
    const b = $(`[data-pid="${CSS.escape(p.id)}"]`); if (!b) continue;
    $('i', b).style.background = p.color;
    b.childNodes[1].textContent = p.name;
    $$('#whenIdle option, #whenGame option').filter(o => o.value === p.id).forEach(o => { o.textContent = p.name; });
  }
}
/* Number fields of the options: kept within their limits, as the host does. */
function bindNumbers(el) {
  $$('[data-num]', el).forEach(c => c.addEventListener('change', () => {
    const v = parseFloat(c.value);
    if (Number.isFinite(v)) sendOptions({ [c.dataset.num]: Math.round(Math.max(+c.min, Math.min(+c.max, v))) });
    c.value = S.settings[c.dataset.num];
  }));
}

function renderRule() {
  const box = $('#ruleBox'); if (!box || !S.edit) return;
  const rule = currentRule(); if (!rule) return;
  const fixed = rule.mode === 'fixed';
  box.innerHTML = `
    <div class="seg small" role="group" aria-label="Tipo di regola"><button data-mode-set="curve" class="${fixed ? '' : 'on'}" aria-pressed="${!fixed}">Segue la temperatura</button><button data-mode-set="fixed" class="${fixed ? 'on' : ''}" aria-pressed="${fixed}">Velocità fissa</button></div>
    ${fixed ? `<div class="fixed-box"><b class="bigval num" id="fixedVal">${fmt(rule.fixed)}%</b><input type="range" min="0" max="100" value="${rule.fixed}" id="fixedRange" aria-label="Velocità fissa"></div>`
    : `<div class="rule-grid"><div class="curve-wrap"><svg class="curve" id="curve" viewBox="0 0 640 300" role="group" aria-label="Curva della ventola"></svg></div>
      <div class="rule-side">
        <p class="num"><span id="nowTemp">—</span><br><b id="nowPct">—</b></p>
        <div class="aggr"><button class="btn" data-aggr="-1">${ICONS.down}Più silenziosa</button><button class="btn" data-aggr="1">${ICONS.up}Più veloce</button><button class="btn" id="linear">Lineare</button></div>
        <p class="fan-sub">Trascina i punti.${help('<b>Doppio clic</b>: aggiunge un punto.<br><b>Clic destro</b>: lo toglie.<br><b>Da tastiera</b>: Tab per scegliere un punto, frecce per spostarlo, Canc per toglierlo.')}</p>
      </div></div>`}`;
  $$('[data-mode-set]', box).forEach(b => b.addEventListener('click', () => { currentRule().mode = b.dataset.modeSet; saveDraft(); renderRule(); $(`[data-mode-set=${b.dataset.modeSet}]`)?.focus(); }));
  $('#fixedRange')?.addEventListener('input', e => { currentRule().fixed = +e.target.value; $('#fixedVal').textContent = e.target.value + '%'; });
  $('#fixedRange')?.addEventListener('change', saveDraft);
  $$('[data-aggr]', box).forEach(b => b.addEventListener('click', () => {
    // Each point moves by 5% and stops on its own at 0% or 100%.
    currentRule().points.forEach(p => { p.p = Math.max(0, Math.min(100, Math.round(p.p + b.dataset.aggr * 5))); });
    saveDraft(); drawCurve();
  }));
  $('#linear')?.addEventListener('click', () => { currentRule().points = toPoints(PRESETS['Lineare']); saveDraft(); drawCurve(); });
  if (!fixed) { drawCurve(); bindCurve(); }
}

function sourceOptions(sel) {
  const virt = [['virtual/cpu', 'CPU (principale)'], ['virtual/gpu', 'GPU (principale)'], ['virtual/max', 'Massimo tra CPU e GPU']];
  const sensors = S.state?.sensors ?? [];
  const byHw = {};
  sensors.forEach(s => (byHw[s.hardware] ??= []).push(s));
  return `<optgroup label="Automatico">${virt.map(([v, l]) => `<option value="${v}" ${v === sel ? 'selected' : ''}>${l}</option>`).join('')}</optgroup>` +
    Object.entries(byHw).map(([hw, list]) => `<optgroup label="${esc(hw)}">${list.map(s => `<option value="${esc(s.id)}" ${s.id === sel ? 'selected' : ''}>${esc(s.name)} (${fmt(s.value)}°)</option>`).join('')}</optgroup>`).join('');
}

/* ---- curve editor ---- */
const CV = { w: 640, h: 300, l: 48, r: 16, t: 16, b: 32, tmin: 20, tmax: 100 };
const cx = t => CV.l + (CV.w - CV.l - CV.r) * (t - CV.tmin) / (CV.tmax - CV.tmin);
const cy = p => CV.t + (CV.h - CV.t - CV.b) * (1 - p / 100);
const ct = x => CV.tmin + (x - CV.l) / (CV.w - CV.l - CV.r) * (CV.tmax - CV.tmin);
const cp = y => 100 * (1 - (y - CV.t) / (CV.h - CV.t - CV.b));
let dragIdx = -1;

function evalCurve(pts, t) {
  const s = [...pts].sort((a, b) => a.t - b.t);
  if (!s.length) return 100;
  if (t <= s[0].t) return s[0].p;
  if (t >= s.at(-1).t) return s.at(-1).p;
  for (let i = 1; i < s.length; i++) if (t <= s[i].t) return s[i - 1].p + (s[i].p - s[i - 1].p) * (t - s[i - 1].t) / Math.max(.001, s[i].t - s[i - 1].t);
  return s.at(-1).p;
}

function drawCurve() {
  const svg = $('#curve'), rule = currentRule(); if (!svg || !rule) return;
  rule.points.sort((a, b) => a.t - b.t);
  const pts = rule.points;
  let g = '';
  for (let t = 20; t <= 100; t += 10) g += `<line class="gridl" x1="${cx(t)}" x2="${cx(t)}" y1="${CV.t}" y2="${CV.h - CV.b}"/><text class="axis" x="${cx(t)}" y="${CV.h - 10}" text-anchor="middle">${t}°</text>`;
  for (let p = 0; p <= 100; p += 20) g += `<line class="gridl" x1="${CV.l}" x2="${CV.w - CV.r}" y1="${cy(p)}" y2="${cy(p)}"/><text class="axis" x="${CV.l - 8}" y="${cy(p) + 4}" text-anchor="end">${p}%</text>`;
  const line = [[CV.tmin, pts[0]?.p ?? 0], ...pts.map(p => [p.t, p.p]), [CV.tmax, pts.at(-1)?.p ?? 100]];
  const d = line.map(([t, p], i) => `${i ? 'L' : 'M'}${cx(t)},${cy(p)}`).join(' ');
  const area = d + ` L${cx(CV.tmax)},${cy(0)} L${cx(CV.tmin)},${cy(0)} Z`;
  svg.innerHTML = `<defs><linearGradient id="curveFill" x1="0" y1="0" x2="0" y2="1">
      <stop offset="0" stop-color="${S.draft.color}" stop-opacity=".35"/><stop offset="1" stop-color="${S.draft.color}" stop-opacity="0"/></linearGradient></defs>
    ${g}<path class="area" d="${area}"/><path class="line" d="${d}" style="stroke:${S.draft.color}"/>
    <g id="nowG"></g>
    ${pts.map((p, i) => `<circle class="pt ${i === dragIdx ? 'drag' : ''}" data-i="${i}" cx="${cx(p.t)}" cy="${cy(p.p)}" r="7" tabindex="0" role="button" aria-label="${p.t} gradi, ${p.p}%"/>`).join('')}
    <text class="tip" id="tip" x="0" y="0" text-anchor="middle"></text>`;
  updateCurveNow();
}

function sourceTemp(src) {
  const st = S.state; if (!st) return null;
  if (src === 'virtual/cpu') return st.cpuTemp;
  if (src === 'virtual/gpu') return st.gpuTemp;
  if (src === 'virtual/max') return Math.max(st.cpuTemp ?? 0, st.gpuTemp ?? 0) || null;
  return st.sensors.find(s => s.id === src)?.value ?? null;
}

function updateCurveNow() {
  const g = $('#nowG'), rule = currentRule();
  if (!g || !rule || rule.mode !== 'curve') return;
  const t = sourceTemp(rule.source);
  if (t == null) { g.innerHTML = ''; return; }
  const p = evalCurve(rule.points, t), x = cx(Math.max(CV.tmin, Math.min(CV.tmax, t)));
  g.innerHTML = `<line class="now-line" x1="${x}" x2="${x}" y1="${CV.t}" y2="${CV.h - CV.b}"/><circle class="now-dot" cx="${x}" cy="${cy(p)}" r="6"/>`;
  $('#nowTemp').textContent = 'Adesso ' + fmt(t) + '°';
  $('#nowPct').textContent = 'al ' + fmt(p) + '%';
}

function svgPoint(svg, e) {
  const r = svg.getBoundingClientRect();
  return { x: (e.clientX - r.left) * CV.w / r.width, y: (e.clientY - r.top) * CV.h / r.height };
}

function bindCurve() {
  const svg = $('#curve');
  svg.addEventListener('pointerdown', e => {
    const c = e.target.closest('.pt'); if (!c || e.button !== 0) return;
    dragIdx = +c.dataset.i; svg.setPointerCapture(e.pointerId); c.classList.add('drag');
  });
  svg.addEventListener('pointermove', e => {
    if (dragIdx < 0) return;
    const rule = currentRule(), pts = rule.points, { x, y } = svgPoint(svg, e);
    const lo = dragIdx > 0 ? pts[dragIdx - 1].t + 1 : CV.tmin, hi = dragIdx < pts.length - 1 ? pts[dragIdx + 1].t - 1 : CV.tmax;
    pts[dragIdx].t = Math.round(Math.max(lo, Math.min(hi, ct(x))));
    pts[dragIdx].p = Math.round(Math.max(0, Math.min(100, cp(y))));
    drawCurve();
    const tip = $('#tip'); tip.setAttribute('x', cx(pts[dragIdx].t)); tip.setAttribute('y', cy(pts[dragIdx].p) - 16);
    tip.textContent = `${pts[dragIdx].t}° → ${pts[dragIdx].p}%`;
  });
  const end = () => { if (dragIdx >= 0) { dragIdx = -1; saveDraft(); drawCurve(); } };
  svg.addEventListener('pointerup', end); svg.addEventListener('pointercancel', end);
  svg.addEventListener('dblclick', e => {
    const rule = currentRule(), { x, y } = svgPoint(svg, e);
    const t = Math.round(ct(x)), p = Math.round(cp(y));
    if (t < CV.tmin || t > CV.tmax || rule.points.some(q => Math.abs(q.t - t) < 2)) return;
    rule.points.push({ t, p: Math.max(0, Math.min(100, p)) }); saveDraft(); drawCurve();
  });
  svg.addEventListener('contextmenu', e => {
    e.preventDefault();
    const c = e.target.closest('.pt'), rule = currentRule();
    if (!c || rule.points.length <= 2) return;
    rule.points.splice(+c.dataset.i, 1); saveDraft(); drawCurve();
  });
  svg.addEventListener('keydown', e => {
    const c = e.target.closest('.pt'); if (!c) return;
    const pts = currentRule().points, i = +c.dataset.i, step = e.shiftKey ? 5 : 1;
    const [dt, dp] = { ArrowLeft: [-step, 0], ArrowRight: [step, 0], ArrowUp: [0, step], ArrowDown: [0, -step] }[e.key] ?? [0, 0];
    if (e.key === 'Delete' && pts.length > 2) pts.splice(i, 1);
    else if (dt || dp) {
      pts[i].t = Math.max(i ? pts[i - 1].t + 1 : CV.tmin, Math.min(i < pts.length - 1 ? pts[i + 1].t - 1 : CV.tmax, pts[i].t + dt));
      pts[i].p = Math.max(0, Math.min(100, pts[i].p + dp));
    } else return;
    e.preventDefault();
    saveDraft(); drawCurve();
    $$('.pt', svg)[Math.min(i, pts.length - 1)].focus();
  });
}

/* ================= games ================= */
/* inherit: for a game, the first choice is the profile chosen for all games. */
function profileSelect(sel, attr, inherit) {
  const s = S.settings;
  return `<select ${attr}>${inherit ? `<option value="" ${sel ? '' : 'selected'}>Come gli altri giochi (${esc(profileById(s.gameProfileId)?.name)})</option>` : ''}${s.profiles.map(p => `<option value="${esc(p.id)}" ${p.id === sel ? 'selected' : ''}>${esc(p.name)}</option>`).join('')}</select>`;
}
function gameIcon(src) { return `<div class="game-icon">${src ? `<img src="${src}" alt="">` : ICONS.game}</div>`; }
function saveGames(games) { S.settings.games = games; api.send('saveGames', { games }); }
function hasGame(exe) { return S.settings.games.some(g => g.exe.toLowerCase() === exe.toLowerCase()); }
function addGames(list) {
  const fresh = list.filter((g, i) => !hasGame(g.exe) && list.findIndex(x => x.exe.toLowerCase() === g.exe.toLowerCase()) === i);
  if (!fresh.length) return;
  saveGames([...S.settings.games, ...fresh.map(g => ({ exe: g.exe, name: g.name, profileId: '', enabled: true, path: g.path ?? null }))]);
  const added = new Set(fresh.map(g => g.exe));
  undoToast(fresh.length === 1 ? 'Aggiunto' : `${fresh.length} aggiunti`, fresh.length === 1 ? fresh[0].name : 'Useranno il profilo dei giochi', () => {
    saveGames(S.settings.games.filter(g => !added.has(g.exe)));
    render();
  }, { icon: ICONS.game, color: '#3ddc97' });
}

function renderGames() {
  const el = $('#page-games'), s = S.settings;
  if (!s) { el.innerHTML = '<div class="spinner"></div>'; return; }
  const running = new Set((S.state?.runningGames ?? []).map(x => x.toLowerCase()));
  el.innerHTML = `
    ${pageHead('Giochi e App', 'Quando apri uno di questi, le ventole passano al suo profilo.', s.games.length ? `<button class="btn primary" id="addGame">${ICONS.plus}Aggiungi</button>` : '')}
    ${suggestBox()}
    ${s.games.length ? `<div class="glass card game-list">${s.games.map((g, i) => `
      <div class="game-row ${g.enabled ? '' : 'disabled'}">
        ${gameIcon(S.icons[g.exe])}
        <div class="game-text"><b>${esc(g.name)}</b><small>${running.has(g.exe.toLowerCase()) ? '<span class="on-air">In esecuzione</span>' : esc(g.exe)}</small></div>
        ${profileSelect(g.profileId, `data-gprof="${i}" aria-label="Profilo di ${esc(g.name)}"`, true)}
        ${toggle(`data-gen="${i}"`, g.enabled, `Attiva ${g.name}`)}
        <button class="btn small icon" data-gdel="${i}" aria-label="Togli ${esc(g.name)}" title="Togli">${ICONS.trash}</button>
      </div>`).join('')}</div>
      ${adv('games', `
        ${numRow('data-num', 'gameExitDelaySec', 'Dopo la chiusura, tieni il profilo per', s.gameExitDelaySec, 'secondi', 0, 300)}
        ${s.games.length > 1 ? `<h3>Precedenza${help('Conta solo se due di questi sono aperti insieme: vale il profilo di quello più in alto.')}</h3>
        <ol class="order">${s.games.map((g, i) => `<li><span>${esc(g.name)}</span>${i ? `<button class="btn small icon" data-gup="${i}" aria-label="Sposta su ${esc(g.name)}" title="Sposta su">${ICONS.up}</button>` : ''}</li>`).join('')}</ol>` : ''}`)}`
    : `<div class="glass empty">${ICONS.game}<h3>Collega il tuo primo gioco</h3><p>GameFans lo riconosce quando parte e cambia da solo la velocità delle ventole.</p><button class="btn primary" id="addGame">${ICONS.plus}Aggiungi</button></div>`}`;

  $$('[data-gprof]', el).forEach(x => x.addEventListener('change', () => { const g = clone(s.games); g[+x.dataset.gprof].profileId = x.value; saveGames(g); renderGames(); }));
  $$('[data-gen]', el).forEach(x => x.addEventListener('change', () => { const g = clone(s.games); g[+x.dataset.gen].enabled = x.checked; saveGames(g); x.closest('.game-row').classList.toggle('disabled', !x.checked); }));
  $$('[data-gdel]', el).forEach(x => x.addEventListener('click', () => {
    const i = +x.dataset.gdel, gone = s.games[i];
    saveGames(s.games.filter((_, j) => j !== i));
    renderGames();
    undoToast('Tolto dall\'elenco', gone.name, () => {
      if (hasGame(gone.exe)) return;
      const g = clone(S.settings.games); g.splice(i, 0, gone); saveGames(g); render();
    }, { icon: ICONS.trash });
  }));
  $$('[data-gup]', el).forEach(x => x.addEventListener('click', () => { const g = clone(s.games), i = +x.dataset.gup; [g[i - 1], g[i]] = [g[i], g[i - 1]]; saveGames(g); renderGames(); }));
  bindNumbers(el);
  $('#addGame').addEventListener('click', openAddGame);
}

/* A Steam game may contain several programs: the open one is surely right, then the one named like the game, then the biggest. */
function bestExe(game, open) {
  const key = x => x.toLowerCase().replace(/[^a-z0-9]/g, '');
  return game.exes.find(e => open.has(e.exe.toLowerCase()))
    ?? game.exes.find(e => key(e.exe.replace(/\.exe$/i, '')) === key(game.name))
    ?? game.exes[0];
}
async function findGames() {
  const [steam, apps] = await Promise.all([api.request('scanSteam'), api.request('runningApps')]);
  const open = new Set((apps ?? []).map(a => a.exe.toLowerCase()));
  const games = (steam ?? []).map(g => { const e = bestExe(g, open); return { name: g.name, icon: g.icon, exe: e.exe, path: e.path, linked: g.exes.some(x => hasGame(x.exe)) }; });
  const inSteam = new Set((steam ?? []).flatMap(g => g.exes.map(e => e.exe.toLowerCase())));
  return { games, apps: (apps ?? []).filter(a => !inSteam.has(a.exe.toLowerCase())).map(a => ({ name: a.title, icon: a.icon, exe: a.exe, path: a.path, linked: hasGame(a.exe) })) };
}
const pickRow = (x, i, on) => `<label class="pick"><input type="checkbox" data-pick="${i}" ${x.linked ? 'checked disabled' : on ? 'checked' : ''}>${gameIcon(x.icon)}<span class="info"><b>${esc(x.name)}</b><small>${x.linked ? 'Già aggiunto' : esc(x.exe)}</small></span></label>`;

async function openAddGame() {
  modal(`<h3>Aggiungi giochi e app</h3>
    <input type="text" id="pickFind" placeholder="Cerca" aria-label="Cerca un gioco">
    <div class="list" id="pickList"><div class="spinner"></div></div>
    <div class="modal-foot"><button class="btn" id="pickFile">${ICONS.folder}Cerca il file</button><span class="grow"></span><button class="btn" id="modalClose">Annulla</button><button class="btn primary" id="pickAdd" disabled>Aggiungi</button></div>`, { foot: false });
  const box = $('#pickList'), add = $('#pickAdd');
  $('#pickFile').addEventListener('click', async () => {
    const r = await api.request('browseExe');
    if (!r) return;
    closeModal(); addGames([r]); render();
  });
  const found = await findGames();
  if (!box.isConnected) return;
  const all = [...found.games, ...found.apps], chosen = new Set();
  const section = (title, list, from) => list.length ? `<div class="pick-group"><h4>${title}</h4>${list.map((x, i) => pickRow(x, from + i)).join('')}</div>` : '';
  box.innerHTML = section('Giochi Steam', found.games, 0) + section('Programmi aperti adesso', found.apps, found.games.length)
    || '<div class="empty"><p>Non ho trovato niente. Avvia il gioco e riapri questa finestra, oppure cerca il file.</p></div>';
  box.addEventListener('change', e => {
    const i = +e.target.dataset.pick;
    chosen[e.target.checked ? 'add' : 'delete'](i);
    add.disabled = !chosen.size;
    add.textContent = chosen.size ? `Aggiungi (${chosen.size})` : 'Aggiungi';
  });
  $('#pickFind').addEventListener('input', e => {
    const q = e.target.value.trim().toLowerCase();
    $$('.pick', box).forEach(r => { r.hidden = !all[+$('input', r).dataset.pick].name.toLowerCase().includes(q); });
    $$('.pick-group', box).forEach(g => { g.hidden = !$$('.pick', g).some(r => !r.hidden); });
  });
  add.addEventListener('click', () => { const list = [...chosen].map(i => all[i]); closeModal(); addGames(list); render(); });
}

/* ================= performance ================= */
function renderPerf() {
  const box = tabShell('perf', 'Prestazioni');
  ({ check: renderCheck, stutters: renderStutters, stress: renderStress })[S.tab.perf](box);
}
/* Redraws a part only if it is the one on screen. */
function refreshPerf(tab) {
  if (isOn('perf', tab)) ({ check: renderCheck, stutters: renderStutters, stress: renderStress })[tab]($('#page-perf .tab-body'));
}

/* ================= PC check ================= */
const SEVERITY = { high: 'Impatto alto', medium: 'Impatto medio', low: 'Impatto basso', info: 'Da sapere', ok: 'A posto' };
const SEVERITY_ORDER = ['high', 'medium', 'low', 'info', 'ok'];

async function scanOptimize() {
  if (S.optScanning) return;
  S.optScanning = true;
  refreshPerf('check');
  const items = await api.request('optScan');
  S.optScanning = false;
  S.opt = items ?? S.opt;
  S.optFailed = !items;
  refreshPerf('check');
}

function optRow(i) {
  const buttons = [
    i.fix && i.severity !== 'ok' ? `<button class="btn small primary" data-opt-fix="${esc(i.id)}" aria-label="${esc(i.fix)}: ${esc(i.title)}">${esc(i.fix)}</button>` : '',
    ...(i.severity !== 'ok' ? i.links ?? [] : []).map(l => `<button class="btn small" data-opt-link="${esc(l.code)}">${esc(l.label)}</button>`),
    i.canUndo ? `<button class="btn small" data-opt-undo="${esc(i.id)}">Annulla modifica</button>` : '',
  ].join('');
  return `<div class="opt-row ${i.severity}">
    <span class="opt-sev">${SEVERITY[i.severity]}</span>
    <div class="opt-text"><b>${esc(i.title)}</b><small>${esc(i.detail)}</small></div>
    <div class="row opt-buttons">${buttons}</div>
  </div>`;
}

/* What "Correggi tutto" may do: the refresh rate stays out because the user must confirm that the screen still works. */
const fixable = () => (S.opt ?? []).filter(i => i.fix && !['ok', 'info'].includes(i.severity) && !i.id.startsWith('display:'));

function openFixAll() {
  modal(`<h3>Cosa vuoi correggere?</h3>
    <div class="list">${fixable().map(i => `<label class="pick"><input type="checkbox" data-pick="${esc(i.id)}" checked><span class="info"><b>${esc(i.title)}</b><small>${esc(i.fix)}</small></span></label>`).join('')}</div>
    <div class="modal-foot"><span class="grow"></span><button class="btn" id="modalClose">Annulla</button><button class="btn primary" id="fixGo">Correggi</button></div>`, { foot: false });
  $('#fixGo').addEventListener('click', async e => {
    const ids = $$('[data-pick]:checked', $('#modalBody')).map(x => x.dataset.pick);
    e.target.disabled = true;
    const done = [], failed = [], notes = [];
    for (const item of ids) {
      const r = await api.request('optFix', { item });
      (r?.ok ? done : failed).push(item);
      if (r?.ok && /riavvi/i.test(r.message)) notes.push(r.message);
    }
    closeModal(); scanOptimize();
    if (done.length) undoToast(done.length === 1 ? '1 correzione fatta' : `${done.length} correzioni fatte`, notes.length ? 'Alcune valgono dopo un riavvio' : '', async () => {
      for (const item of done) await api.request('optUndo', { item });
      scanOptimize();
    }, { icon: ICONS.check, color: '#3ddc97' });
    if (failed.length) toast('Non tutto è andato a buon fine', `${failed.length} da rifare una alla volta`, '#ffb020', ICONS.warn);
  });
}

function renderCheck(el) {
  const again = `<button class="btn small" id="optScan" ${S.optScanning ? 'disabled' : ''}>${S.optScanning ? 'Controllo…' : 'Controlla di nuovo'}</button>`;
  if (!S.opt) {
    el.innerHTML = `<div class="lead-row"><p class="lead">Cerco quello che toglie FPS ai giochi.</p>${again}</div>` + (S.optFailed && !S.optScanning ? '<div class="glass card">Il controllo non è riuscito. Riprova.</div>' : '<div class="spinner"></div>');
  } else {
    const sorted = [...S.opt].sort((a, b) => SEVERITY_ORDER.indexOf(a.severity) - SEVERITY_ORDER.indexOf(b.severity));
    const problems = sorted.filter(i => !['ok', 'info'].includes(i.severity));
    const notes = sorted.filter(i => i.severity === 'info');
    const fine = sorted.filter(i => i.severity === 'ok');
    el.innerHTML = `
      <div class="glass card opt-summary ${problems.length ? '' : 'clean'}">
        <div class="hero-icon">${problems.length ? `<b class="num">${problems.length}</b>` : ICONS.check}</div>
        <div><h3>${problems.length === 0 ? 'Tutto a posto' : problems.length === 1 ? 'Cosa da sistemare' : 'Cose da sistemare'}</h3>
        <span class="fan-sub">Cerco quello che toglie FPS ai giochi. Ogni correzione si può annullare.</span></div>
        <div class="row">${again}${fixable().length > 1 ? '<button class="btn primary" id="fixAll">Correggi tutto</button>' : ''}</div>
      </div>
      ${problems.length ? `<div class="glass card opt-list">${problems.map(optRow).join('')}</div>` : ''}
      ${notes.length ? adv('optNotes', `<div class="opt-list">${notes.map(optRow).join('')}</div>`, `Da sapere (${notes.length})`) : ''}
      ${fine.length ? adv('optFine', `<div class="opt-list">${fine.map(optRow).join('')}</div>`, `Controlli superati (${fine.length})`) : ''}`;
  }
  $('#optScan').addEventListener('click', scanOptimize);
  $('#fixAll')?.addEventListener('click', openFixAll);
  $$('[data-opt-link]', el).forEach(b => b.addEventListener('click', () => api.request('stutterFix', { code: b.dataset.optLink })));
  const change = (b, cmd, item) => b.addEventListener('click', async () => {
    b.disabled = true;
    const r = await api.request(cmd, { item });
    toast(r?.ok ? 'Fatto' : 'Non applicato', r?.message ?? '', r?.ok ? '#3ddc97' : '#ffb020', ICONS.bolt);
    scanOptimize();
    if (r?.ok && cmd === 'optFix' && item.startsWith('display:')) confirmRefresh(item);
  });
  $$('[data-opt-fix]', el).forEach(b => change(b, 'optFix', b.dataset.optFix));
  $$('[data-opt-undo]', el).forEach(b => change(b, 'optUndo', b.dataset.optUndo));
}

/* A new refresh rate can leave a screen black: without a confirmation it goes back by itself. */
function confirmRefresh(item) {
  let left = 15;
  modal(`<h3>Vedi bene lo schermo?</h3>
    <p class="subtitle">Se non confermi, torno alla frequenza di prima tra <b class="num" id="optLeft">${left}</b> secondi.</p>
    <div class="modal-foot"><span class="grow"></span><button class="btn" id="optRevert">Torna indietro</button><button class="btn primary" id="optKeep">Tieni così</button></div>`, { foot: false, locked: true });
  const finish = async keep => {
    clearInterval(timer);
    closeModal();
    if (keep) return;
    const r = await api.request('optUndo', { item });
    toast(r?.ok ? 'Frequenza ripristinata' : 'Non ripristinata', r?.message ?? '', r?.ok ? '#3ddc97' : '#ffb020', ICONS.bolt);
    scanOptimize();
  };
  const timer = setInterval(() => {
    left--;
    const count = $('#optLeft');
    if (count) count.textContent = left;
    if (left <= 0) finish(false);
  }, 1000);
  $('#optKeep').addEventListener('click', () => finish(true));
  $('#optRevert').addEventListener('click', () => finish(false));
}

/* DPC latency: how long drivers keep the processor busy. Measured on request, it takes a while. */
const DPC_SECONDS = 30;
const DPC_VERDICT = {
  good: ['ok', 'Nessun driver rallenta il PC', 'Tutti rispondono in tempi brevi.'],
  warn: ['medium', 'Qualche ritardo ogni tanto', 'Di solito non si nota. Se senti scatti o l\'audio gracchia, parti dal primo driver della lista.'],
  bad: ['high', 'Un driver blocca il PC troppo a lungo', 'È una causa tipica di scatti e audio che gracchia. Parti dal primo driver della lista.'],
};
const dpcTime = us => us >= 1000 ? `${fmt(us / 1000, 1)} ms` : `${Math.round(us)} µs`;

async function measureDpc() {
  if (S.dpcLeft) return;
  S.dpcLeft = DPC_SECONDS;
  refreshPerf('stutters');
  const timer = setInterval(() => {
    S.dpcLeft = Math.max(1, S.dpcLeft - 1);
    const count = $('#dpcLeft');
    if (count) count.textContent = S.dpcLeft;
  }, 1000);
  const r = await api.request('dpcMeasure', { seconds: DPC_SECONDS });
  clearInterval(timer);
  S.dpcLeft = 0;
  S.dpc = r ?? { error: 'Misura non riuscita. Riprova.' };
  refreshPerf('stutters');
}

function dpcCard() {
  const r = S.dpc;
  let body = '';
  if (S.dpcLeft) body = `<p class="fan-sub">Ancora <b class="num" id="dpcLeft">${S.dpcLeft}</b> secondi. Intanto usa il PC come quando senti gli scatti, per esempio con il gioco aperto.</p>`;
  else if (r?.error) body = `<p class="fan-sub">${esc(r.error)}</p>`;
  else if (r) {
    const [severity, title, text] = DPC_VERDICT[r.verdict];
    const row = (sev, label, name, detail) => `<div class="opt-row ${sev}"><span class="opt-sev num">${label}</span><div class="opt-text"><b>${esc(name)}</b><small>${esc(detail)}</small></div></div>`;
    const drivers = r.drivers.slice(0, 5).map(d => {
      const sev = d.maxUs >= 1000 ? 'high' : d.maxUs >= 500 ? 'medium' : 'ok';
      return [sev, row(sev, dpcTime(d.maxUs), d.name, sev === 'ok' ? d.file : `${d.advice ?? d.file}`)];
    });
    body = row(severity, `max ${dpcTime(r.maxUs)}`, title, text) + drivers.filter(d => d[0] !== 'ok').map(d => d[1]).join('')
      + (drivers.some(d => d[0] === 'ok') ? adv('dpcOk', drivers.filter(d => d[0] === 'ok').map(d => d[1]).join(''), 'Driver a posto') : '');
  }
  return `<div class="glass card dpc"><div class="lead-row"><div><h3>È colpa di un driver?${help('Misura quanto a lungo i driver tengono occupato il processore (la latenza DPC). Non cambia niente nel PC.')}</h3><span class="fan-sub">Misura di ${DPC_SECONDS} secondi, utile anche se l'audio gracchia.</span></div>
      <button class="btn small" id="dpcStart" ${S.dpcLeft ? 'disabled' : ''}>${S.dpcLeft ? 'Misuro…' : r ? 'Misura di nuovo' : 'Misura'}</button></div>${body}</div>`;
}

/* ================= stutter log ================= */
async function loadStutters() {
  // Cleared, but still undoable: the host has them until the notice goes away.
  S.stutters = (await api.request('stutterLog') ?? []).filter(e => !S.stuttersCleared || new Date(e.when) > S.stuttersCleared);
  refreshPerf('stutters');
}

function stutterTime(iso) {
  const d = new Date(iso), today = new Date();
  const time = d.toLocaleTimeString('it-IT', { hour: '2-digit', minute: '2-digit' });
  return d.toDateString() === today.toDateString() ? 'oggi alle ' + time : d.toLocaleDateString('it-IT', { day: 'numeric', month: 'long' }) + ' alle ' + time;
}

function renderStutters(el) {
  const s = S.settings, list = S.stutters;
  const log = s.stutterLog !== false;
  let body;
  if (!list) { body = '<div class="spinner"></div>'; loadStutters(); }
  else if (!list.length) body = `<div class="glass empty">${log ? ICONS.check : ICONS.bolt}<h3>${log ? 'Nessuno scatto registrato' : 'Il controllo degli scatti è spento'}</h3><p>${log ? 'Gioca come al solito: se il gioco scatta, qui trovi il motivo.' : 'Accendilo per scoprire perché un gioco scatta.'}</p></div>`;
  else {
    const groups = new Map();
    for (const e of list) { const k = e.causes[0]?.title ?? 'Causa sconosciuta'; groups.has(k) ? groups.get(k).push(e) : groups.set(k, [e]); }
    const sorted = [...groups].sort((a, b) => b[1].length - a[1].length);
    body = `<div class="glass card cause-list">${sorted.map(([title, events]) => causeGroup(title, events)).join('')}</div>`;
  }
  el.innerHTML = `
    <div class="lead-row"><p class="lead">Perché i giochi scattano, dalla causa più frequente.</p>
      <div class="row">${list?.length ? `<button class="btn small" id="clearStutters">${ICONS.trash}Svuota</button>` : ''}<span>Registra mentre gioco</span>${toggle('id="stutterOn"', log, 'Registra gli scatti mentre gioco')}</div></div>
    ${body}
    ${dpcCard()}`;
  $('#stutterOn').addEventListener('change', e => { sendOptions({ stutterLog: e.target.checked }); renderStutters(el); });
  $('#clearStutters')?.addEventListener('click', () => {
    const before = S.stutters, prev = S.stuttersCleared, until = new Date();
    S.stutters = []; S.stuttersCleared = until;
    renderStutters(el);
    undoToast('Elenco svuotato', '', () => { S.stutters = [...S.stutters, ...before]; S.stuttersCleared = prev; refreshPerf('stutters'); },
      { icon: ICONS.trash, commit: () => api.send('clearStutters', { until: until.toISOString() }) });
  });
  $('#dpcStart')?.addEventListener('click', measureDpc);
  $$('[data-fix]', el).forEach(b => b.addEventListener('click', async () => {
    b.disabled = true;
    const r = await api.request('stutterFix', { code: b.dataset.fix, game: b.dataset.game });
    toast(r?.ok ? 'Fatto' : 'Non applicato', r?.message ?? '', r?.ok ? '#3ddc97' : '#ffb020', ICONS.bolt);
    // Fan boosts can be repeated; settings pages just open.
    setTimeout(() => { b.disabled = false; }, 1200);
  }));
}

function causeGroup(title, events) {
  const last = events[0], c = last.causes[0];
  const games = [...new Set(events.map(e => e.game))];
  return adv('cause:' + title, `
    ${c ? `<p>${esc(c.detail)}</p>${c.fixes?.length ? `<div class="fixes"><b>Cosa fare</b><ul>${c.fixes.map(x => `<li>${esc(x)}</li>`).join('')}</ul>
      ${c.actions?.length ? `<div class="row">${c.actions.map(a => `<button class="btn small primary" data-fix="${esc(a.code)}" data-game="${esc(last.game)}">${esc(a.label)}</button>`).join('')}</div>` : ''}</div>` : ''}` : ''}
    <h3>Quando è successo</h3>
    ${events.slice(0, 20).map(stutterRow).join('')}
    ${events.length > 20 ? `<p class="fan-sub">Mostro gli ultimi 20 di ${events.length}.</p>` : ''}`,
    `<b>${esc(title)}</b><small>${events.length === 1 ? '1 volta' : `${events.length} volte`} · ${esc(games.slice(0, 2).join(', '))}${games.length > 2 ? ' e altri' : ''} · ultima ${stutterTime(last.when)}</small>`);
}

function stutterRow(e) {
  const sn = e.snapshot ?? {};
  const kv = (l, v, unit = '', d = 0) => v == null || v === '' ? '' : `<div><small>${l}</small><b>${typeof v === 'number' ? fmt(v, d) + unit : v}</b></div>`;
  return adv('ev:' + e.id, `
    ${e.causes.slice(1).map(c => `<p><b>${esc(c.title)}.</b> ${esc(c.detail)}${c.fixes?.length ? ' ' + esc(c.fixes[0]) : ''}</p>${(c.actions ?? []).map(a => `<button class="btn small" data-fix="${esc(a.code)}" data-game="${esc(e.game)}">${esc(a.label)}</button>`).join('')}`).join('')}
    <div class="stutter-snap">
      ${kv('FPS', sn.fps)}${kv('Carico GPU', sn.gpuLoad, '%')}${kv('Carico CPU', sn.cpuLoad, '%')}${kv('Core CPU più carico', sn.cpuMaxCore, '%')}
      ${kv('Temperatura GPU', sn.gpuTemp, '°')}${kv('Temperatura CPU', sn.cpuTemp, '°')}${kv('Frequenza GPU', sn.gpuClock, ' MHz')}${kv('Frequenza CPU', sn.cpuClock, ' MHz')}
      ${kv('Memoria video', sn.vramUsedMb == null ? null : fmt(sn.vramUsedMb / 1024, 1) + (sn.vramTotalMb ? ' / ' + fmt(sn.vramTotalMb / 1024, 1) : '') + ' GB')}
      ${kv('RAM', sn.ramUsedGb == null ? null : fmt(sn.ramUsedGb, 1) + (sn.ramTotalGb ? ' / ' + fmt(sn.ramTotalGb, 1) : '') + ' GB')}
      ${kv('Disco', sn.diskActivity == null ? null : fmt(sn.diskActivity) + '%' + (sn.disk ? ' · ' + esc(sn.disk) : ''))}
      ${kv('Programma più attivo', sn.topProcess ? esc(sn.topProcess) + ' · ' + fmt(sn.topProcessCpu, 1) + '%' : null)}
    </div>`, `${esc(e.summary)}<small>${esc(e.game)} · ${stutterTime(e.when)}</small>`);
}

/* ================= stress test ================= */
const stressChoice = { target: 'cpu', minutes: 5, profileId: '', autoStop: true };
function renderStress(el) {
  const s = S.settings, c = stressChoice;
  if (!s) { el.innerHTML = '<div class="spinner"></div>'; return; }
  if (!s.profiles.some(p => p.id === c.profileId)) c.profileId = '';
  const seg = (key, options, label) => `<div class="seg" role="group" aria-label="${label}">${options.map(([v, l]) => `<button data-st="${key}:${v}" class="${String(c[key]) === String(v) ? 'on' : ''}" aria-pressed="${String(c[key]) === String(v)}">${l}</button>`).join('')}</div>`;
  el.innerHTML = `
    <p class="lead">Il raffreddamento regge? Il test porta il PC al massimo e te lo dice. Prima chiudi i giochi.</p>
    <div class="glass card">
      ${setRow('Cosa provare', seg('target', [['cpu', 'CPU'], ['gpu', 'GPU'], ['both', 'Entrambe']], 'Cosa provare'))}
      ${setRow('Per quanto', seg('minutes', [[1, '1 min'], [5, '5 min'], [15, '15 min'], [30, '30 min']], 'Per quanto'))}
      ${adv('stress', `
        ${setRow('Con quale profilo', `<select id="stressProfile" aria-label="Profilo da provare"><option value="">Quello in uso</option>${s.profiles.map(p => `<option value="${esc(p.id)}" ${p.id === c.profileId ? 'selected' : ''}>${esc(p.name)}</option>`).join('')}</select>`)}
        ${setRow('Ferma il test se scalda troppo', toggle('id="stressAutoStop"', c.autoStop, 'Ferma il test se scalda troppo'), { sub: `${fmt(s.failsafeCpu)}° per la CPU, ${fmt(s.failsafeGpu)}° per la GPU` })}`)}
      <div class="row stress-go"><button class="btn primary" id="stressBtn">Avvia</button><span class="fan-sub" id="stressWarn"></span></div>
    </div>
    <div id="stressLive" aria-live="off"></div>`;
  const warn = () => { $('#stressWarn').textContent = c.autoStop ? (c.profileId ? `Profilo ${profileById(c.profileId).name}, solo durante il test.` : '') : 'Attenzione: il test non si fermerà nemmeno alle temperature critiche.'; $('#stressWarn').classList.toggle('danger', !c.autoStop); };
  $$('[data-st]', el).forEach(b => b.addEventListener('click', () => {
    const [key, v] = b.dataset.st.split(':');
    c[key] = key === 'minutes' ? +v : v;
    $$(`[data-st^="${key}:"]`, el).forEach(x => { x.classList.toggle('on', x === b); x.setAttribute('aria-pressed', x === b); });
  }));
  $('#stressProfile').addEventListener('change', e => { c.profileId = e.target.value; warn(); });
  $('#stressAutoStop').addEventListener('change', e => { c.autoStop = e.target.checked; warn(); });
  $('#stressBtn').addEventListener('click', async () => {
    if (S.stress?.running) { api.send('stressStop'); return; }
    const r = await api.request('stressStart', { cpu: c.target !== 'gpu', gpu: c.target !== 'cpu', minutes: c.minutes, profileId: c.profileId, autoStop: c.autoStop });
    if (r?.error) toast('Test non avviato', r.error, '#ff4d5e', ICONS.fire);
  });
  warn();
  updateStress();
  api.send('stressStatus');
}

/* The result in words. */
function stressVerdict(t) {
  const s = S.settings, parts = [];
  if (t.cpu) parts.push(['la CPU', t.cpuStats.temp.max, s.failsafeCpu]);
  if (t.gpu) parts.push(['la GPU', t.gpuStats.temp.max, s.failsafeGpu]);
  const read = parts.filter(p => p[1] != null).map(([name, max, limit]) => ({ name, max, limit, margin: limit - max })).sort((a, b) => a.margin - b.margin);
  const temps = read.map(p => `${p.name} è arrivata a ${fmt(p.max)}°`).join(', ');
  const detail = temps && temps[0].toUpperCase() + temps.slice(1) + '.';
  const worst = read[0];
  if (t.cpuErrors > 0) return ['bad', 'La CPU non è stabile', `Ha fatto ${t.cpuErrors} errori di calcolo: togli overclock o undervolt e riprova.`];
  if (worst && (t.failsafeHit || worst.margin <= 0)) return ['bad', 'Il raffreddamento non basta', `${detail} Prova un profilo più veloce, togli la polvere e controlla il dissipatore.`];
  if (t.message !== 'Test completato.') return ['info', 'Test interrotto', `${t.message} ${detail ?? ''}`];
  if (!worst) return ['info', 'Test finito', 'Non sono riuscito a leggere le temperature.'];
  if (worst.margin < 8) return ['warn', 'Regge, ma al limite', `${detail} Mancavano solo ${fmt(worst.margin)}° alla temperatura critica.`];
  return ['good', 'Il raffreddamento regge', `${detail} Restano ${fmt(worst.margin)}° di margine.`];
}

function updateStress() {
  const box = $('#stressLive'); if (!box) return;
  const t = S.stress, btn = $('#stressBtn');
  btn.textContent = t?.running ? 'Ferma' : 'Avvia';
  btn.classList.toggle('danger', !!t?.running);
  btn.classList.toggle('primary', !t?.running);
  if (!t || (!t.running && !t.message)) { box.innerHTML = ''; return; }
  const clock = n => `${Math.floor(n / 60)}:${String(n % 60).padStart(2, '0')}`;
  const tile = (label, value, sub = '') => `<div class="stat"><small>${label}</small><b class="num">${value}</b><small>${sub}</small></div>`;
  const now = (name, p) => tile(name, `${fmt(p.temp.now)}°`, `massimo ${fmt(p.temp.max)}°`);
  const part = (name, p, limit, extra = '') => `<h3>${name}</h3><div class="stress-stats">`
    + tile('Temperatura', `${fmt(p.temp.now)}°`, `partita da ${fmt(p.temp.start)}°, media ${fmt(p.temp.avg)}°, massimo ${fmt(p.temp.max)}°`)
    + (p.temp.max == null ? '' : tile('Margine', `${fmt(limit - p.temp.max)}°`, `critica a ${fmt(limit)}°`))
    + (p.hotspot.max != null ? tile('Punto più caldo', `${fmt(p.hotspot.now)}°`, `massimo ${fmt(p.hotspot.max)}°`) : '')
    + tile('Potenza', `${fmt(p.power.now)} W`, `media ${fmt(p.power.avg)}, massimo ${fmt(p.power.max)}`)
    + tile('Frequenza', `${fmt(p.clock.now)} MHz`, `media ${fmt(p.clock.avg)}, massimo ${fmt(p.clock.max)}`)
    + tile('Carico', `${fmt(p.load.now)}%`, `medio ${fmt(p.load.avg)}%`) + extra + '</div>';
  const [kind, title, text] = t.running ? [] : stressVerdict(t);
  const details = (t.cpu ? part('CPU', t.cpuStats, S.settings.failsafeCpu, tile('Errori di calcolo', t.cpuErrors, `${t.cpuThreads} thread`)) : '')
    + (t.gpu ? part('GPU', t.gpuStats, S.settings.failsafeGpu) : '')
    + `<h3>Ventole${t.profileName ? ` · profilo ${esc(t.profileName)}` : ''}</h3><div class="stress-stats">${t.fans.map(f => tile(esc(f.name), f.rpm == null ? '—' : `${fmt(f.rpm)} RPM`, f.percent == null ? '' : `${fmt(f.percent)}%`)).join('')}${t.energyWh == null ? '' : tile('Energia usata', kwh(t.energyWh), energyCost(t.energyWh))}</div>`;
  box.innerHTML = (t.running
    ? `<div class="glass card"><div class="row between"><h3>In corso</h3><b class="num">${clock(t.elapsedSec)} di ${clock(t.durationSec)}</b></div>
       <div class="progress"><i style="width:${Math.min(100, 100 * t.elapsedSec / t.durationSec)}%"></i></div>
       <div class="stress-stats">${t.cpu ? now('CPU', t.cpuStats) : ''}${t.gpu ? now('GPU', t.gpuStats) : ''}</div>${stressChart(t)}${adv('stressAll', details, 'Tutti i valori')}</div>`
    : `<div class="glass card verdict ${kind}"><div class="hero-icon">${kind === 'good' ? ICONS.check : kind === 'info' ? ICONS.bolt : ICONS.warn}</div><div><h3>${title}</h3><p>${esc(text)}</p></div></div>
       <div class="glass card">${stressChart(t)}${adv('stressAll', details, 'Tutti i valori')}</div>`);
}
/* Temperatures from the start of the test (cyan CPU, pink GPU, as in the home page). */
function stressChart(t) {
  const values = t.history.flatMap(h => [h[1], h[2]]).filter(v => v > 0);
  if (t.history.length < 2 || !values.length) return '';
  const lo = Math.floor(Math.min(...values) / 10) * 10, hi = Math.max(lo + 10, Math.ceil(Math.max(...values) / 10) * 10);
  const end = t.history[t.history.length - 1][0] || 1;
  const line = (i, color) => `<polyline fill="none" stroke="${color}" stroke-width="2" vector-effect="non-scaling-stroke" points="${t.history.filter(h => h[i] > 0).map(h => `${(600 * h[0] / end).toFixed(1)},${(120 - 120 * (h[i] - lo) / (hi - lo)).toFixed(1)}`).join(' ')}"/>`;
  return `<div class="stress-chart"><div class="fan-sub">Temperature da ${lo}° a ${hi}° · <span style="color:#00e5ff">CPU</span> · <span style="color:#ff2e88">GPU</span></div>`
    + `<svg viewBox="0 0 600 120" preserveAspectRatio="none" role="img" aria-label="Temperature durante il test">${line(1, '#00e5ff')}${line(2, '#ff2e88')}</svg></div>`;
}

/* ================= overlay ================= */
const OV_GROUPS = [
  ['GPU', '#ff4696', [['showGpuLoad', 'Utilizzo'], ['showGpuTemp', 'Temperatura'], ['showVram', 'Memoria video'], ['showGpuClock', 'Frequenza'], ['showGpuMemClock', 'Frequenza memoria'], ['showGpuPower', 'Potenza'], ['showGpuFan', 'Ventola']]],
  ['CPU e memoria', '#00e5ff', [['showCpuLoad', 'Utilizzo'], ['showCpuTemp', 'Temperatura'], ['showCpuClock', 'Frequenza'], ['showCpuPower', 'Potenza'], ['showRam', 'RAM del PC'], ['showGameRam', 'RAM del gioco']]],
  ['FPS', '#78ffaa', [['showFps', 'FPS'], ['showFpsMin', 'FPS minimi'], ['showFrameTime', 'Tempo per fotogramma'], ['showGraph', 'Grafico della fluidità']]],
];
const OV_KEYS = OV_GROUPS.flatMap(g => g[2].map(i => i[0]));
const OV_MODELS = [
  ['fps', 'Solo FPS', 'Quanto è fluido', ['showFps']],
  ['basic', 'Essenziale', 'FPS, temperature e utilizzo', ['showGpuTemp', 'showGpuLoad', 'showCpuTemp', 'showCpuLoad', 'showFps', 'showFpsMin']],
  ['all', 'Tutto', 'Ogni dato disponibile', OV_KEYS],
];
/* Height of the row (whole overlay) or of each line (panel), for the three sizes. */
const OV_SIZES = { row: { S: 34, M: 46, L: 62 }, panel: { S: 21, M: 26, L: 34 } };
/* Room each value needs, in heights: wide numbers such as "88888 MB" take more than a temperature. */
const OV_WIDE = { showVram: 2.4, showGpuClock: 2.3, showGpuMemClock: 2.7, showGpuPower: 3.6, showCpuPower: 2, showRam: 1.8, showGameRam: 2.4, showFrameTime: 2, showGraph: 0 };
const ovModel = o => OV_MODELS.find(([, , , on]) => OV_KEYS.every(k => !!o[k] === on.includes(k)))?.[0];
/* The width that fits the chosen contents at a given height. */
function ovWidth(o) {
  if (o.layout === 'panel') return Math.round(o.height * 12);
  const need = OV_KEYS.filter(k => o[k]).reduce((a, k) => a + (OV_WIDE[k] ?? 1.35), 0);
  const groups = OV_GROUPS.filter(g => g[2].some(([k]) => o[k])).length;
  return Math.max(100, Math.min(1200, Math.round(o.height * (0.4 + groups * 0.9 + need))));
}

let overlaySendTimer = null, overlayPending = {};
function sendOverlay(opts, immediate) {
  Object.assign(S.settings.overlay, opts);
  Object.assign(overlayPending, opts);
  updateOverlayPreview();
  // Sliders fire continuously: batch them so the overlay follows without flooding the host.
  clearTimeout(overlaySendTimer);
  overlaySendTimer = setTimeout(() => { api.send('setOverlay', { options: overlayPending }); overlayPending = {}; }, immediate ? 0 : 80);
}
/* Contents, layout and size decide the width: the user doesn't have to. */
function fitOverlay(opts) {
  sendOverlay({ ...opts, width: ovWidth({ ...S.settings.overlay, ...opts }) }, true);
  renderOverlay();
}

function renderOverlay() {
  const el = $('#page-overlay'), s = S.settings;
  if (!s) { el.innerHTML = '<div class="spinner"></div>'; return; }
  const o = s.overlay, panel = o.layout === 'panel', focus = document.activeElement?.closest?.('#page-overlay') && document.activeElement.dataset.ovkey;
  const head = pageHead('Overlay', 'FPS e temperature sopra il gioco.', `<label class="head-switch"><span>${o.enabled ? 'Attivo' : 'Spento'}</span>${toggle('id="ovOn"', o.enabled, 'Overlay')}</label>`,
    '<b>Ctrl+Shift+F</b> lo mostra o lo nasconde anche mentre giochi.<br><br>Trascinalo con il mouse dove preferisci. Doppio clic azzera gli FPS minimi.');
  if (!o.enabled) {
    el.innerHTML = head + offBox(ICONS.screen, 'Overlay spento', 'Mostra FPS e temperature in un angolo dello schermo, sopra il gioco.', 'ovEnable', 'Attiva');
  } else {
    const model = ovModel(o), sizes = OV_SIZES[panel ? 'panel' : 'row'];
    const seg = (key, list, cur, label) => `<div class="seg" role="group" aria-label="${label}">${list.map(([v, l]) => `<button data-ovkey="${key}:${v}" class="${v === cur ? 'on' : ''}" aria-pressed="${v === cur}">${l}</button>`).join('')}</div>`;
    const slider = (k, label, min, max, unit, tip = '') => `<div class="ov-slider"><div class="row between"><span>${label}${tip ? help(tip) : ''}</span><b class="num" data-ovv="${k}">${o[k]}${unit}</b></div>
      <input type="range" min="${min}" max="${max}" value="${o[k]}" data-ovr="${k}" data-unit="${unit}" aria-label="${label}"></div>`;
    el.innerHTML = `${head}
      <div class="ov-layout ${panel ? 'panel' : ''}">
        <div class="glass ov-stage"><div class="ov-scene"><div class="ov-preview" id="ovPreview"></div></div><div class="ov-status" id="ovStatus" aria-live="polite"></div></div>
        <div class="ov-options">
          <div class="models" role="group" aria-label="Cosa mostrare">${OV_MODELS.map(([id, name, sub]) => `<button class="model" data-ovkey="model:${id}" aria-pressed="${id === model}"><b>${name}</b><small>${sub}</small></button>`).join('')}</div>
          <div class="glass card">
            ${setRow('Forma', seg('layout', [['row', 'Riga'], ['panel', 'Pannello']], panel ? 'panel' : 'row', 'Forma'))}
            ${setRow('Dimensione', seg('size', Object.keys(sizes).map(k => [k, k]), Object.keys(sizes).find(k => sizes[k] === o.height), 'Dimensione'))}
            <div class="set-row"><div>Trasparenza</div><input type="range" class="short" min="0" max="80" value="${100 - o.opacity}" id="ovClear" aria-label="Trasparenza"></div>
            ${setRow('Solo durante i giochi', toggle('data-ov="onlyInGame"', o.onlyInGame, 'Solo durante i giochi'))}
            ${setRow('Blocca la posizione', toggle('data-ov="locked"', o.locked, 'Blocca la posizione'), { tip: 'Non si sposta più, e i clic passano al gioco che c\'è sotto.' })}
          </div>
          ${adv('overlay', `
            ${OV_GROUPS.map(([title, color, items]) => `<h3 style="color:${color}">${title}</h3>
              <div class="ov-items">${items.map(([k, l]) => `<label class="check ${k === 'showFpsMin' && !o.showFps ? 'disabled' : ''}"><input type="checkbox" data-ovkey="${k}" data-ovitem="${k}" ${o[k] ? 'checked' : ''} ${k === 'showFpsMin' && !o.showFps ? 'disabled' : ''}>${l}</label>`).join('')}</div>`).join('')}
            <h3>Dettagli</h3>
            ${panel ? setRow('Nomi di CPU e GPU come titoli', toggle('data-ov="showNames"', o.showNames, 'Nomi di CPU e GPU')) : ''}
            ${o.showGraph || o.showFrameTime ? setRow('Aggiornamenti del grafico al secondo', seg('hz', [2, 10, 30, 60].map(h => [h, h]), o.graphHz ?? 2, 'Aggiornamenti del grafico'), { tip: 'Una linea piatta vuol dire gioco fluido, i picchi rossi sono scatti.<br><br>Più aggiornamenti, un po\' più di lavoro per la CPU.' }) : ''}
            ${slider('width', 'Larghezza', 80, 1200, ' px')}
            ${panel ? slider('height', 'Altezza di ogni riga', 16, 60, ' px') : slider('height', 'Altezza', 22, 160, ' px')}
            ${slider('depth', 'Sfondo', 0, 100, '%', '0% = solo le scritte. 100% = riquadro pieno.')}
            <div class="row"><button class="btn small" id="ovResetPos">Rimetti in alto a sinistra</button><button class="btn small" id="ovResetMin">Azzera gli FPS minimi</button></div>`, 'Personalizza')}
        </div>
      </div>`;
  }
  $('#ovOn').addEventListener('change', e => { sendOverlay({ enabled: e.target.checked }, true); renderOverlay(); $('#ovOn').focus(); });
  $('#ovEnable')?.addEventListener('click', () => { sendOverlay({ enabled: true }, true); renderOverlay(); });
  if (!o.enabled) return;

  $$('[data-ov]', el).forEach(c => c.addEventListener('change', () => sendOverlay({ [c.dataset.ov]: c.checked }, true)));
  $$('[data-ovitem]', el).forEach(c => c.addEventListener('change', () => fitOverlay({ [c.dataset.ovitem]: c.checked })));
  $$('button[data-ovkey]', el).forEach(b => b.addEventListener('click', () => {
    const [kind, v] = b.dataset.ovkey.split(':');
    if (kind === 'model') { const on = OV_MODELS.find(m => m[0] === v)[3]; fitOverlay(Object.fromEntries(OV_KEYS.map(k => [k, on.includes(k)]))); }
    else if (kind === 'hz') { sendOverlay({ graphHz: +v }, true); renderOverlay(); }
    else if (kind === 'size') fitOverlay({ height: OV_SIZES[panel ? 'panel' : 'row'][v] });
    // Height means "whole overlay" in row mode and "one line" in panel mode: keep the size chosen by the user.
    else if (v !== o.layout) fitOverlay({ layout: v, height: OV_SIZES[v][Object.keys(OV_SIZES[v]).find(k => OV_SIZES[panel ? 'panel' : 'row'][k] === o.height) ?? 'M'] });
  }));
  $$('[data-ovr]', el).forEach(r => r.addEventListener('input', () => {
    $(`[data-ovv="${r.dataset.ovr}"]`, el).textContent = r.value + r.dataset.unit;
    sendOverlay({ [r.dataset.ovr]: +r.value });
  }));
  $('#ovClear').addEventListener('input', e => sendOverlay({ opacity: 100 - e.target.value }));
  $('#ovResetMin').addEventListener('click', () => { api.send('resetFpsMin'); toast('FPS minimi azzerati', '', '#00e5ff', ICONS.bolt); });
  $('#ovResetPos').addEventListener('click', () => api.send('setOverlay', { options: { resetPosition: true } }));
  if (focus) $(`[data-ovkey="${focus}"]`, el)?.focus({ preventScroll: true });
  updateOverlayPreview();
}

function updateOverlayPreview() {
  const box = $('#ovPreview'); if (!box || !S.settings) return;
  // In the app the preview is the real overlay, drawn by the same code.
  if (S.ovImage) {
    box.className = 'ov-preview ov-real';
    box.removeAttribute('style');
    box.style.opacity = S.settings.overlay.opacity / 100;
    box.innerHTML = `<img src="${S.ovImage.image}" width="${S.ovImage.width}" height="${S.ovImage.height}" alt="">`;
    updateOverlayStatus();
    return;
  }
  const o = S.settings.overlay, st = S.state, f = S.fps;
  const depth = o.depth / 100;
  const n = v => v == null ? '—' : Math.round(v);
  const fps = f?.fps, min = f?.min;
  const fontPx = Math.max(8, o.height * 0.52);
  box.style.width = o.width + 'px';
  box.style.height = o.height + 'px';
  box.style.opacity = o.opacity / 100;
  box.style.fontSize = fontPx + 'px';
  box.style.background = depth > 0.01 ? `linear-gradient(180deg, rgba(26,30,48,${(60 + 170 * depth) / 255}), rgba(10,12,22,${(60 + 180 * depth) / 255}))` : 'transparent';
  box.style.borderColor = 'transparent';
  box.style.backgroundImage = depth > 0.01
    ? `linear-gradient(180deg, rgba(26,30,48,${(60 + 170 * depth) / 255}), rgba(10,12,22,${(60 + 180 * depth) / 255})), linear-gradient(90deg, rgba(0,229,255,${(60 + 170 * depth) / 255}), rgba(255,46,136,${(60 + 170 * depth) / 255}))`
    : 'none';
  box.style.backgroundOrigin = 'border-box';
  box.style.backgroundClip = 'padding-box, border-box';
  box.style.boxShadow = depth > 0.01 ? `${Math.round(depth * 6)}px ${Math.round(depth * 6)}px ${Math.round(depth * 8)}px rgba(0,0,0,${0.5 * depth})` : 'none';
  box.style.borderRadius = Math.min(o.height / 2, 14) + 'px';
  box.classList.toggle('flat', depth < 0.5);
  // Same layout as the real overlay: fixed-width slots so nothing moves when values change.
  const val = (v, ch, color, glow, left) => `<b class="ovv" style="min-width:${ch}ch;color:${color};${left ? 'text-align:left;' : ''}${glow ? `text-shadow:0 0 6px ${color}80` : ''}">${v}</b>`;
  const lbl = (t, c) => `<span class="ovl" style="color:${c};text-shadow:0 0 6px ${c}80">${t}</span>`;
  const unit = (u, c = '#aab4cd') => `<span class="ovu" style="color:${c}">${u}</span>`;
  const groups = [];
  const group = (name, color, showT, t, showL, l) => {
    if (!showT && !showL) return;
    groups.push(lbl(name, color)
      + (showT ? val(n(t), 2, tempColor(t), true) + unit('°', tempColor(t)) : '')
      + (showL ? val(n(l), 3, '#f5f8ff') + unit('%') : ''));
  };
  group('GPU', '#ff4696', o.showGpuTemp, st?.gpuTemp, o.showGpuLoad, st?.gpuLoad);
  group('CPU', '#00e5ff', o.showCpuTemp, st?.cpuTemp, o.showCpuLoad, st?.cpuLoad);
  if (o.showFps) groups.push(lbl('FPS', '#78ffaa') + (o.showFpsMin
    ? unit('(', '#96a0be') + val(n(fps), 3, '#f5f8ff') + unit('-', '#96a0be') + val(n(min), 3.6, '#ffc85a', true, true).replace('</b>', `${unit(')', '#96a0be')}</b>`)
    : val(n(fps), 3, '#f5f8ff')));
  box.innerHTML = groups.length ? groups.join('<i class="ovsep"></i>') : lbl('GameFans', '#00e5ff');
  // Shrink text until it fits, like the real overlay.
  let size = fontPx;
  while (box.scrollWidth > box.clientWidth && size > 7) { size *= 0.92; box.style.fontSize = size + 'px'; }
  updateOverlayStatus();
}

function updateOverlayStatus() {
  const o = S.settings.overlay, f = S.fps;
  const status = $('#ovStatus');
  if (status) status.innerHTML = f?.error ? `<span style="color:var(--red)">Non riesco a misurare gli FPS: ${esc(f.error)}</span>`
    : f?.process ? f.shown ? `Visibile ora, misura <b>${esc(f.process)}</b>`
      : o.onlyInGame && !f.linked ? `Comparirà quando ${esc(f.process)} è a schermo intero, o se lo aggiungi in Giochi e App`
      : 'Nascosto'
    : o.onlyInGame ? 'Comparirà quando parte un gioco'
    : 'Gli FPS compariranno quando parte un gioco';
}

/* ================= screen ================= */
function renderScreen() {
  const box = tabShell('screen', 'Schermo');
  if (!S.settings) { box.innerHTML = '<div class="spinner"></div>'; return; }
  S.tab.screen === 'oled' ? renderOled(box) : renderBrightness(box);
}
const refreshScreen = tab => { if (isOn('screen', tab)) renderScreen(); };

/* ================= OLED protection ================= */
const OLED_PACE = [['fast', 'Rapida', [1, 3, 10]], ['normal', 'Normale', [2, 5, 15]], ['calm', 'Tranquilla', [5, 10, 30]]];
const oledPace = o => OLED_PACE.find(([, , [a, b, c]]) => o.dimAfterMin === a && o.blackAfterMin === b && o.offAfterMin === c)?.[0];
function sendOled(opts) {
  Object.assign(S.settings.oled, opts);
  api.send('setOled', { options: opts });
}
function oledLine() {
  const o = S.settings.oled, min = n => n ? `dopo ${n} min` : 'mai';
  return [['Si oscura', min(o.dimAfterMin)], ['Diventa nero', min(o.blackAfterMin)], ['Si spegne', min(o.offAfterMin)]]
    .map(([a, b], i) => `<li class="${i === 2 && !o.offAfterMin ? 'never' : ''}"><i style="opacity:${[.55, .12, 0][i]}"></i><b>${a}</b><span class="num">${b}</span></li>`).join('');
}
function updateOledLine() {
  $('#oledLine').innerHTML = oledLine();
  const pace = oledPace(S.settings.oled);
  $$('[data-pace]').forEach(b => { b.classList.toggle('on', b.dataset.pace === pace); b.setAttribute('aria-pressed', b.dataset.pace === pace); });
}

function renderOled(el) {
  const o = S.settings.oled;
  const intro = help('Per tornare muovi il mouse, premi un tasto o usa il controller. Mentre guardi un video non interviene.<br><br>Riduce il rischio di segni permanenti sullo schermo, ma non ripara quelli già presenti. Nei giochi a schermo intero esclusivo funziona solo lo spegnimento.');
  const lead = `<div class="lead-row"><p class="lead">Protegge lo schermo quando ti allontani.${intro}</p><label class="head-switch"><span>${o.enabled ? 'Attiva' : 'Spenta'}</span>${toggle('id="oledOn"', o.enabled, 'Protezione OLED')}</label></div>`;
  if (!o.enabled) el.innerHTML = lead + offBox(ICONS.screen, 'Protezione spenta', 'Se hai uno schermo OLED, le immagini ferme a lungo possono lasciare il segno. Quando non ci sei, GameFans lo scurisce e poi lo spegne.', 'oledEnable', 'Attiva');
  else {
    const num = (k, title, unit, min, max, opts) => numRow('data-oled', k, title, o[k], unit, min, max, opts);
    el.innerHTML = `${lead}
      <div class="glass card">
        <ol class="oled-line" id="oledLine">${oledLine()}</ol>
        <div class="seg" role="group" aria-label="Ritmo">${OLED_PACE.map(([id, name]) => `<button data-pace="${id}">${name}</button>`).join('')}</div>
      </div>
      <div class="glass card">
        ${setRow('Mai durante i giochi', toggle('id="oledNever"', o.neverInGame, 'Mai durante i giochi'), { tip: 'Con un gioco aperto lo schermo non viene toccato, nemmeno se ti allontani. Collega i tuoi giochi in <b>Giochi e App</b> perché vengano riconosciuti.' })}
        ${(S.screens ?? []).map(m => setRow(esc(m.name), toggle(`data-screen="${esc(m.id)}"`, !o.excludedScreens.includes(m.id), `Proteggi ${m.name}`), { sub: esc(m.size) })).join('')}
        ${setRow('Ti stai allontanando?', '<button class="btn small" id="oledNow">Schermo nero ora</button>', { sub: 'Oppure premi Win+L', tip: 'Con <b>Win+L</b> tutti gli schermi diventano subito neri, anche con un gioco aperto. Mouse e tastiera li riaccendono per 30 secondi.<br><br>Se un volante o una pedaliera invia segnali di continuo, restano neri fino allo sblocco: il PIN si scrive senza vederlo.' })}
      </div>
      ${adv('oled', `
        ${num('dimAfterMin', 'Si oscura dopo', 'minuti', 1, 60)}
        ${num('dimPercent', 'Quanto si oscura', '%', 20, 90)}
        ${num('blackAfterMin', 'Diventa nero dopo', 'minuti', 1, 120)}
        ${num('offAfterMin', 'Si spegne dopo', 'minuti', 0, 240, { sub: '0 = mai', tip: 'Da spenti i monitor OLED fanno la loro pulizia dei pixel. Se un dispositivo li riaccende, resta lo schermo nero.' })}
        <div id="oledInGame" class="${o.neverInGame ? 'hidden' : ''}">${num('inGameAfterMin', 'Durante un gioco aspetta almeno', 'minuti', 1, 120, { tip: 'Serve per menu e filmati: anche gli altri tempi si allungano.' })}</div>`)}`;
  }
  $('#oledOn').addEventListener('change', e => { sendOled({ enabled: e.target.checked }); renderScreen(); $('#oledOn').focus(); });
  $('#oledEnable')?.addEventListener('click', () => { sendOled({ enabled: true }); renderScreen(); });
  if (!o.enabled) return;
  updateOledLine();
  $$('[data-pace]', el).forEach(b => b.addEventListener('click', () => {
    const [a, n, z] = OLED_PACE.find(p => p[0] === b.dataset.pace)[2];
    sendOled({ dimAfterMin: a, blackAfterMin: n, offAfterMin: z });
    updateOledLine();
    for (const k of ['dimAfterMin', 'blackAfterMin', 'offAfterMin']) $(`[data-oled=${k}]`, el).value = S.settings.oled[k];
  }));
  $('#oledNever').addEventListener('change', e => { sendOled({ neverInGame: e.target.checked }); $('#oledInGame').classList.toggle('hidden', e.target.checked); });
  $$('[data-oled]', el).forEach(c => c.addEventListener('change', () => {
    const v = Math.round(+c.value);
    if (c.value !== '' && Number.isFinite(v)) sendOled({ [c.dataset.oled]: Math.max(+c.min, Math.min(+c.max, v)) });
    c.value = S.settings.oled[c.dataset.oled];
    updateOledLine();
  }));
  $$('[data-screen]', el).forEach(c => c.addEventListener('change', () => sendOled({ excludedScreens: $$('[data-screen]', el).filter(x => !x.checked).map(x => x.dataset.screen) })));
  $('#oledNow').addEventListener('click', () => api.send('oledNow'));
}

/* ================= brightness by time of day ================= */
function sendBrightness(opts) {
  api.send('setBrightness', { options: opts });
}

function updateSensorStatus() {
  const el = $('#brSensor'); if (!el) return;
  const r = S.sensor;
  el.innerHTML = !r ? 'Cerco il sensore…'
    : r.connected ? `<b class="good">Collegato</b> · nella stanza ci sono <b class="num">${Math.round(r.lux)}</b> lux`
    : r.error ? `Non riesco a leggerlo: ${esc(r.error)}`
    : S.settings.brightness.useSensor ? 'Non collegato: per ora seguo l\'orario'
    : 'Serve un sensore USB';
}

/* Shown before suggesting to buy a sensor: it is useless if no monitor can be adjusted from the PC. */
function sensorAdvice(monitors) {
  const ok = monitors.filter(m => m.current != null).length;
  if (S.sensor?.connected) return '';
  return !ok ? '<p class="fan-sub">Non comprare il sensore: nessuno dei tuoi monitor si può regolare dal PC.</p>'
    : setRow('Sensore consigliato: Yocto-Light-V4', '<button class="btn small" id="brShop">Dove comprarlo</button>',
      { sub: `${ok < monitors.length ? `Regolerà ${ok} monitor su ${monitors.length}. ` : ''}USB, circa 31 €`, tip: 'Si collega e funziona, senza driver. Serve anche un cavo Micro-USB per dati, non di sola ricarica. Mettilo dove non riceve la luce dello schermo.<br><br>Vanno bene anche gli altri modelli Yocto-Light.' });
}

function renderBrightness(el) {
  const b = S.settings.brightness, ms = S.monitors;
  const intro = help('Se cambi la luminosità a mano dal monitor, resta così fino al prossimo passaggio.<br><br>Con l\'HDR attivo alcuni monitor ignorano questa regolazione.');
  const lead = `<div class="lead-row"><p class="lead">Schermi più luminosi di giorno, più tenui la sera.${intro}</p><label class="head-switch"><span>${b.enabled ? 'Attiva' : 'Spenta'}</span>${toggle('id="brOn"', b.enabled, 'Luminosità automatica')}</label></div>`;
  const turn = on => { b.enabled = on; sendBrightness({ enabled: on }); renderScreen(); $('#brOn')?.focus(); };
  if (!b.enabled) {
    el.innerHTML = lead + offBox(ICONS.sun, 'Luminosità automatica spenta', 'GameFans può abbassare da solo la luminosità dei monitor la sera e rialzarla al mattino.', 'brEnable', 'Attiva');
    $('#brOn').addEventListener('change', () => turn(true));
    $('#brEnable').addEventListener('click', () => turn(true));
    return;
  }
  if (!ms) { el.innerHTML = lead + '<div class="spinner"></div>'; $('#brOn').addEventListener('change', () => turn(false)); return; }
  const slider = (id, k, label, value) => `<div class="ov-slider"><div class="row between"><span>${label}</span><b class="num" data-blv="${esc(id)}|${k}">${value}%</b></div>
    <input type="range" min="0" max="100" value="${value}" data-bl="${esc(id)}" data-k="${k}" aria-label="${label}"></div>`;
  const monitor = m => {
    const l = b.screens[m.id];
    return `<div class="glass card"><h3>${esc(m.name)} <small>${esc(m.size)}</small></h3>` +
      (m.current == null ? `<p class="fan-sub">Non si può regolare dal PC.${help('Controlla nel menu del monitor che la voce <b>DDC/CI</b> sia attiva, poi premi "Ricontrolla i monitor" in Avanzate.')}</p>`
        : !l ? '<div class="spinner"></div>'
        : slider(m.id, 'day', b.useSensor ? 'Con tanta luce' : 'Di giorno', l.day) + slider(m.id, 'night', b.useSensor ? 'Al buio' : 'Di sera', l.night)) + '</div>';
  };
  const time = (k, label) => `<label><span>${label}</span><input type="time" data-bt="${k}" value="${esc(b[k])}"></label>`;
  el.innerHTML = `${lead}
    <div class="glass card when">${time('dayFrom', 'Il giorno inizia alle')}${time('nightFrom', 'La sera inizia alle')}</div>
    <div class="set-grid">${ms.map(monitor).join('')}</div>
    ${adv('brightness', `
      ${setRow('Durata del passaggio', `<div class="row num-field"><input type="number" min="0" max="180" id="brFade" value="${b.fadeMin}" aria-label="Durata del passaggio"><span class="fan-sub">minuti</span></div>`, { sub: '0 = subito' })}
      ${setRow('Segui la luce della stanza', toggle('id="brUseSensor"', b.useSensor, 'Segui la luce della stanza'), { sub: '<span id="brSensor"></span>' })}
      ${b.useSensor ? `
        ${numRow('data-lux', 'darkLux', 'Stanza buia', b.darkLux, 'lux', 0, 1000, { tip: 'Con questa luce o meno si usa la luminosità "Al buio".' })}
        ${numRow('data-lux', 'brightLux', 'Stanza luminosa', b.brightLux, 'lux', 10, 10000, { tip: 'Con questa luce o più si usa la luminosità "Con tanta luce".' })}` : ''}
      ${sensorAdvice(ms)}
      ${setRow('Hai cambiato monitor?', '<button class="btn small" id="brRecheck">Ricontrolla i monitor</button>')}`)}`;
  updateSensorStatus();
  $('#brOn').addEventListener('change', () => turn(false));
  $('#brUseSensor').addEventListener('change', e => { b.useSensor = e.target.checked; sendBrightness({ useSensor: b.useSensor }); renderScreen(); });
  $$('[data-lux]', el).forEach(c => c.addEventListener('change', () => {
    const v = Math.round(+c.value);
    if (c.value !== '' && Number.isFinite(v)) { b[c.dataset.lux] = Math.max(+c.min, Math.min(+c.max, v)); sendBrightness({ [c.dataset.lux]: b[c.dataset.lux] }); }
    c.value = b[c.dataset.lux];
  }));
  $('#brShop')?.addEventListener('click', () => api.send('openSensorShop'));
  $('#brRecheck').addEventListener('click', () => { S.monitors = null; renderScreen(); api.send('brightnessPage'); });
  $$('[data-bt]', el).forEach(c => c.addEventListener('change', () => { if (c.value) { b[c.dataset.bt] = c.value; sendBrightness({ [c.dataset.bt]: c.value }); } }));
  $('#brFade').addEventListener('change', e => {
    const v = Math.round(+e.target.value);
    if (e.target.value !== '' && Number.isFinite(v)) { b.fadeMin = Math.max(0, Math.min(180, v)); sendBrightness({ fadeMin: b.fadeMin }); }
    e.target.value = b.fadeMin;
  });
  $$('[data-bl]', el).forEach(r => {
    r.addEventListener('input', () => { $(`[data-blv="${CSS.escape(r.dataset.bl + '|' + r.dataset.k)}"]`, el).textContent = r.value + '%'; });
    // Sent when the slider is released: monitors are slow to change.
    r.addEventListener('change', () => {
      const l = b.screens[r.dataset.bl];
      l[r.dataset.k] = +r.value;
      sendBrightness({ screen: { id: r.dataset.bl, day: l.day, night: l.night } });
    });
  });
}

/* ================= lights ================= */
/* One list: whether an effect runs on the controller or in the app is our business, not the user's. */
const RGB_MODES = [
  ['static', 'Fisso'], ['breathing', 'Respiro'], ['flash', 'Lampeggio'], ['doubleflash', 'Doppio lampo'], ['cycle', 'Ciclo colori'], ['rainbow', 'Arcobaleno'],
  ['wave', 'Onda'], ['gradient', 'Sfumatura'], ['comet', 'Cometa'], ['temperature', 'Temperatura'], ['profile', 'Colore del profilo'], ['off', 'Spento'],
];
const RGB_SWATCHES = [['#FF0000', 'Rosso'], ['#FF7A00', 'Arancione'], ['#FFD400', 'Giallo'], ['#3DDC97', 'Verde'], ['#00E5FF', 'Azzurro'], ['#0050FF', 'Blu'], ['#8B5CFF', 'Viola'], ['#FF2E88', 'Rosa'], ['#FFFFFF', 'Bianco']];
let rgbSendTimer = null;
const rgbDirty = new Set();

function rgbZoneCfg(id) {
  const zones = (S.settings.rgb.zones ??= []);
  let z = zones.find(x => x.id === id);
  if (!z) { z = { id, name: '', mode: 'static', color: '#00E5FF', color2: '#FF2E88', brightness: 100, speed: 5, ledCount: 30, ledCountSet: false, tempSource: 'cpu' }; zones.push(z); }
  return z;
}
function rgbZones() { return S.rgb?.zones ?? []; }
/* The board calls its connectors "ARGB_V2_1": until the user names them, a plain name is clearer. */
function zoneName(z) {
  if (rgbZoneCfg(z.id).name) return rgbZoneCfg(z.id).name;
  const alike = rgbZones().filter(x => x.addressable === z.addressable);
  return (z.addressable ? 'Striscia' : 'Striscia a un colore') + (alike.length > 1 ? ' ' + (alike.indexOf(z) + 1) : '');
}

/* Change one setting; when all the lights go together it applies to every zone (name and LED count stay of each one). */
function rgbChange(zoneId, key, value) {
  const own = ['ledCount', 'ledCountSet', 'name'].includes(key);
  const targets = S.settings.rgb.sync && !own ? rgbZones().map(z => z.id) : [zoneId];
  for (const id of targets) { rgbZoneCfg(id)[key] = value; rgbDirty.add(id); }
  clearTimeout(rgbSendTimer);
  rgbSendTimer = setTimeout(() => {
    api.send('setRgbZones', { zones: [...rgbDirty].map(id => rgbZoneCfg(id)) });
    rgbDirty.clear();
  }, 120);
}

function renderLights() {
  const el = $('#page-lights'), s = S.settings, st = S.rgb;
  if (!s) { el.innerHTML = '<div class="spinner"></div>'; return; }
  const r = s.rgb, zones = rgbZones();
  let body;
  if (!r.enabled) {
    body = offBox(ICONS.bulb, 'Luci lasciate al PC', 'GameFans può colorare le luci collegate alla scheda madre. Finché è spento non le tocca, e quando spegni il PC tornano com\'erano.', 'rgbEnable', 'Attiva');
  } else if (!st?.available) {
    body = `<div class="alert err"><div><b>Non riesco a comandare le luci.</b> ${esc(st?.error ?? 'Le sto cercando…')}<br><small>Se è aperto GIGABYTE Control Center o RGB Fusion, chiudilo: un solo programma alla volta può usarle.</small></div></div>`;
  } else {
    if (!zones.some(z => z.id === S.zone)) S.zone = zones[0]?.id;
    const ask = zones.filter(z => z.addressable && !rgbZoneCfg(z.id).ledCountSet);
    const leds = z => `<input type="number" min="1" max="${Math.min(z.maxLeds, 300)}" value="${rgbZoneCfg(z.id).ledCount}" data-leds="${esc(z.id)}" aria-label="Numero di LED di ${esc(zoneName(z))}">`;
    body = `
      ${st.windowsLighting ? `<div class="alert warn"><div><b>Windows sta comandando queste luci.</b> Apri le impostazioni e disattiva "Usa Illuminazione dinamica su questo dispositivo" per il controller Gigabyte.</div>
        <button class="btn primary small" id="rgbWinSettings">Apri</button></div>` : ''}
      ${ask.length ? `<div class="glass suggest" id="ledAsk"><div class="ti">${ICONS.bulb}</div><div><b>Quanti LED ha ${ask.length === 1 ? 'la tua striscia' : 'ogni striscia'}?</b><small>Serve per disegnare bene gli effetti. Se non lo sai, lascia 30.</small></div>
        <div class="row">${ask.map(z => `<label>${ask.length > 1 ? `<span>${esc(zoneName(z))}</span>` : ''}${leds(z)}</label>`).join('')}<button class="btn small primary" id="ledsOk">Fatto</button></div></div>` : ''}
      ${zones.length > 1 ? `<div class="lead-row"><div>${r.sync ? '' : `<div class="pills">${zones.map(z => `<button class="pill" data-zone="${esc(z.id)}" aria-pressed="${z.id === S.zone}">${esc(zoneName(z))}</button>`).join('')}</div>`}</div>
        <label class="head-switch"><span>Tutte uguali</span>${toggle('id="rgbSync"', r.sync, 'Tutte le luci uguali')}</label></div>` : ''}
      ${rgbCard(r.sync ? { id: zones[0].id, addressable: zones.some(z => z.addressable) } : zones.find(z => z.id === S.zone))}
      ${adv('lights', zones.map(z => `<div class="set-row"><div class="grow"><input type="text" data-zname="${esc(z.id)}" value="${esc(rgbZoneCfg(z.id).name)}" placeholder="${esc(zoneName(z))}" aria-label="Nome di ${esc(zoneName(z))}"><small>Attacco ${esc(z.name)}</small></div>${z.addressable ? `<div class="row num-field">${leds(z)}<span class="fan-sub">LED</span></div>` : ''}</div>`).join(''), 'Nomi e numero di LED')}`;
  }
  el.innerHTML = `${pageHead('Luci', 'I colori delle luci collegate alla scheda madre.', `<label class="head-switch"><span>${r.enabled ? 'Attive' : 'Spente'}</span>${toggle('id="rgbMaster"', r.enabled, 'Controllo delle luci')}</label>`)}${body}`;

  const turn = on => { r.enabled = on; api.send('setRgb', { options: { enabled: on } }); renderLights(); $('#rgbMaster').focus(); };
  $('#rgbMaster').addEventListener('change', e => turn(e.target.checked));
  $('#rgbEnable')?.addEventListener('click', () => turn(true));
  $('#rgbWinSettings')?.addEventListener('click', () => api.send('openLightingSettings'));
  $('#rgbSync')?.addEventListener('change', e => {
    r.sync = e.target.checked;
    api.send('setRgb', { options: { sync: r.sync } });
    if (r.sync && zones.length) {
      // Align every zone on the one being edited.
      const first = rgbZoneCfg(S.zone ?? zones[0].id);
      for (const k of ['mode', 'color', 'color2', 'brightness', 'speed', 'tempSource']) rgbChange(first.id, k, first[k]);
    }
    renderLights(); $('#rgbSync').focus();
  });
  $$('[data-zone]', el).forEach(b => b.addEventListener('click', () => { S.zone = b.dataset.zone; renderLights(); $(`[data-zone="${CSS.escape(S.zone)}"]`)?.focus(); }));
  $$('[data-zname]', el).forEach(i => i.addEventListener('change', () => { rgbChange(i.dataset.zname, 'name', i.value.trim()); renderLights(); }));
  const setLeds = i => {
    const v = Math.round(+i.value);
    if (i.value !== '' && Number.isFinite(v)) rgbChange(i.dataset.leds, 'ledCount', Math.max(+i.min, Math.min(+i.max, v)));
    i.value = rgbZoneCfg(i.dataset.leds).ledCount;
  };
  $$('[data-leds]', el).forEach(i => i.addEventListener('change', () => {
    setLeds(i);
    if (!i.closest('#ledAsk')) rgbChange(i.dataset.leds, 'ledCountSet', true);
    const c = $('.rgb-card', el); if (c) refreshRgbCard(c);
  }));
  $('#ledsOk')?.addEventListener('click', () => { $$('#ledAsk [data-leds]').forEach(i => { setLeds(i); rgbChange(i.dataset.leds, 'ledCountSet', true); }); renderLights(); });
  $$('.rgb-card', el).forEach(bindRgbCard);
}

function rgbCard(z) {
  const c = rgbZoneCfg(z.id);
  const usesColor = !['off', 'cycle', 'rainbow', 'temperature', 'profile'].includes(c.mode);
  const usesColor2 = ['wave', 'gradient', 'comet'].includes(c.mode);
  const usesSpeed = !['off', 'static', 'gradient', 'temperature'].includes(c.mode) || (c.mode === 'gradient' && !z.addressable);
  const colorRow = (key, label) => `<div class="field"><b>${label}</b><div class="rgb-colors">
      ${RGB_SWATCHES.map(([h, name]) => `<button class="sw-dot ${c[key].toUpperCase() === h ? 'on' : ''}" style="background:${h}" data-rsw="${key}" data-hex="${h}" aria-label="${name}" aria-pressed="${c[key].toUpperCase() === h}"></button>`).join('')}
      <label class="color-pick" style="background:${c[key]}" title="Scegli un altro colore"><input type="color" value="${c[key]}" data-rcolor="${key}" aria-label="${label}: altro colore"></label>
    </div></div>`;
  const slider = (key, label, min, max, unit) => `<div class="ov-slider"><div class="row between"><span>${label}</span><b class="num" data-rv="${key}">${c[key]}${unit}</b></div>
    <input type="range" min="${min}" max="${max}" value="${c[key]}" data-rr="${key}" data-unit="${unit}" aria-label="${label}"></div>`;
  return `<div class="glass card rgb-card" data-rzone="${esc(z.id)}">
    <div class="strip" data-strip="${esc(z.id)}" data-n="${z.addressable ? Math.min(60, c.ledCount) : 12}" data-solid="${z.addressable ? 0 : 1}" aria-hidden="true"></div>
    <div class="chips" role="group" aria-label="Effetto">${RGB_MODES.map(([k, v]) => `<button class="chip ${c.mode === k ? 'on' : ''}" data-rmode="${k}" aria-pressed="${c.mode === k}">${v}</button>`).join('')}</div>
    ${usesColor ? colorRow('color', usesColor2 ? 'Primo colore' : 'Colore') : ''}
    ${usesColor2 ? colorRow('color2', 'Secondo colore') : ''}
    ${c.mode === 'temperature' ? setRow('Segue la temperatura di', `<select data-rtemp aria-label="Temperatura da seguire">
        <option value="cpu" ${c.tempSource === 'cpu' ? 'selected' : ''}>CPU</option><option value="gpu" ${c.tempSource === 'gpu' ? 'selected' : ''}>GPU</option>
        <option value="max" ${c.tempSource === 'max' ? 'selected' : ''}>La più calda</option></select>`, { sub: 'Blu quando è fresca, rosso quando scotta' }) : ''}
    ${c.mode === 'profile' ? '<p class="fan-sub">Il colore del profilo delle ventole in uso: cambia quando parte un gioco.</p>' : ''}
    ${c.mode === 'off' ? '' : `<div class="rgb-grid">${slider('brightness', 'Intensità', 0, 100, '%')}${usesSpeed ? slider('speed', 'Velocità', 1, 10, '') : ''}</div>`}
  </div>`;
}

/* Only the card is rebuilt (its controls depend on the effect); the page stays as it is. */
function refreshRgbCard(card) {
  const zones = rgbZones();
  const z = S.settings.rgb.sync ? { id: zones[0].id, addressable: zones.some(x => x.addressable) } : zones.find(x => x.id === card.dataset.rzone);
  if (!z) return;
  const tmp = document.createElement('div');
  tmp.innerHTML = rgbCard(z);
  const fresh = tmp.firstElementChild;
  card.replaceWith(fresh);
  bindRgbCard(fresh);
}

function bindRgbCard(card) {
  const id = card.dataset.rzone;
  $$('[data-rmode]', card).forEach(b => b.addEventListener('click', () => {
    rgbChange(id, 'mode', b.dataset.rmode); refreshRgbCard(card);
    $(`#page-lights [data-rmode=${b.dataset.rmode}]`).focus();
  }));
  const paint = (key, hex) => {
    const row = $(`[data-rcolor=${key}]`, card);
    row.value = hex; row.parentElement.style.background = hex;
    $$(`[data-rsw=${key}]`, card).forEach(x => { x.classList.toggle('on', x.dataset.hex === hex); x.setAttribute('aria-pressed', x.dataset.hex === hex); });
    rgbChange(id, key, hex);
  };
  $$('[data-rcolor]', card).forEach(i => i.addEventListener('input', () => paint(i.dataset.rcolor, i.value.toUpperCase())));
  $$('[data-rsw]', card).forEach(d => d.addEventListener('click', () => paint(d.dataset.rsw, d.dataset.hex)));
  $$('[data-rr]', card).forEach(r => r.addEventListener('input', () => {
    $(`[data-rv="${r.dataset.rr}"]`, card).textContent = r.value + r.dataset.unit;
    rgbChange(id, r.dataset.rr, +r.value);
  }));
  $('[data-rtemp]', card)?.addEventListener('change', e => rgbChange(id, 'tempSource', e.target.value));
}

/* Preview: same math as the app's animated effects, plus an approximation of the controller effects. */
function hexRgb(h) { const n = parseInt((h || '#000000').slice(1), 16); return [(n >> 16) & 255, (n >> 8) & 255, n & 255]; }
function mixRgb(a, b, k) { k = Math.max(0, Math.min(1, k)); return a.map((v, i) => v + (b[i] - v) * k); }
function hsvRgb(h) { h = ((h % 360) + 360) % 360; const x = 1 - Math.abs(h / 60 % 2 - 1); const t = h < 60 ? [1, x, 0] : h < 120 ? [x, 1, 0] : h < 180 ? [0, 1, x] : h < 240 ? [0, x, 1] : h < 300 ? [x, 0, 1] : [1, 0, x]; return t.map(v => v * 255); }
function tempRgb(t) {
  const stops = [[35, [0, 90, 255]], [50, [0, 229, 255]], [62, [61, 220, 80]], [74, [255, 176, 0]], [85, [255, 30, 30]]];
  if (t <= stops[0][0]) return stops[0][1];
  for (let i = 1; i < stops.length; i++) if (t <= stops[i][0]) return mixRgb(stops[i - 1][1], stops[i][1], (t - stops[i - 1][0]) / (stops[i][0] - stops[i - 1][0]));
  return stops.at(-1)[1];
}
function rgbPreviewColor(c, x, n, t) {
  const c1 = hexRgb(c.color), c2 = hexRgb(c.color2), sp = 0.15 + c.speed * 0.12, bri = c.brightness / 100;
  let v;
  switch (c.mode) {
    case 'off': return [10, 12, 18];
    case 'static': v = c1; break;
    case 'breathing': v = c1.map(q => q * (0.5 - 0.5 * Math.cos(t * Math.PI * 2 / (0.4 + (10 - c.speed) * 0.25)))); break;
    case 'flash': v = (t % (0.9 + (10 - c.speed) * 0.2)) < 0.12 ? c1 : [0, 0, 0]; break;
    case 'doubleflash': { const p = t % (1.1 + (10 - c.speed) * 0.2); v = p < 0.1 || (p > 0.25 && p < 0.35) ? c1 : [0, 0, 0]; break; }
    case 'cycle': v = hsvRgb(t * 360 / (1.2 + (10 - c.speed) * 0.4)); break;
    case 'rainbow': v = hsvRgb((x - t * sp * 0.5) * 360); break;
    case 'wave': v = mixRgb(c1, c2, 0.5 + 0.5 * Math.sin((x * 2 - t * sp) * Math.PI * 2)); break;
    case 'gradient': v = mixRgb(c1, c2, n === 1 ? 0.5 + 0.5 * Math.sin(t * sp * Math.PI) : x); break;
    case 'comet': { const pos = (t * sp * 0.6) % 1; let d = pos - x; if (d < 0) d += 1; v = mixRgb(c2.map(q => q * 0.12), c1, Math.max(0, 1 - d * Math.max(4, n / 6))); break; }
    case 'temperature': { const st = S.state; const tt = c.tempSource === 'gpu' ? st?.gpuTemp : c.tempSource === 'max' ? Math.max(st?.cpuTemp ?? 0, st?.gpuTemp ?? 0) : st?.cpuTemp; v = tempRgb(tt ?? 40); break; }
    case 'profile': v = hexRgb(S.state?.active?.color ?? '#00e5ff').map(q => q * (0.75 + 0.25 * Math.sin(t * sp * Math.PI))); break;
    default: v = c1;
  }
  return v.map(q => q * bri);
}
let lastRgbFrame = 0;
function rgbPreviewFrame(now) {
  requestAnimationFrame(rgbPreviewFrame);
  if (uiActive && S.page === 'lights' && now - lastRgbFrame >= 32) {
    lastRgbFrame = now;
    const t = now / 1000;
    $$('#page-lights [data-strip]').forEach(strip => {
      const card = strip.closest('.rgb-card'), id = card.dataset.rzone;
      const c = rgbZoneCfg(id), n = +strip.dataset.n, solid = strip.dataset.solid === '1';
      if (strip.childElementCount !== n) strip.innerHTML = '<i></i>'.repeat(n);
      [...strip.children].forEach((led, i) => {
        const [r, g, b] = rgbPreviewColor(c, solid ? 0 : i / n, solid ? 1 : n, t).map(Math.round);
        led.style.background = `rgb(${r},${g},${b})`;
        led.style.boxShadow = `0 0 ${8 + (r + g + b) / 40}px rgba(${r},${g},${b},.8)`;
      });
    });
  }
}
requestAnimationFrame(rgbPreviewFrame);

/* ================= settings ================= */
function renderSettings() {
  const el = $('#page-settings'), s = S.settings;
  if (!s) { el.innerHTML = '<div class="spinner"></div>'; return; }
  const sw = (k, label, opts) => setRow(label, toggle(`data-opt="${k}"`, s[k], label), opts);
  el.innerHTML = `
    <div class="head"><h1>Impostazioni</h1></div>
    <div class="set-grid">
      <div class="glass card">
        <h3>Generale</h3>
        ${sw('startWithWindows', 'Avvia con Windows')}
        ${sw('minimizeToTray', 'Resta attivo quando chiudi la finestra', { tip: 'GameFans continua a regolare le ventole: lo ritrovi tra le icone vicino all\'orologio.' })}
        ${sw('notifications', 'Notifiche')}
        ${sw('gameSaver', 'Modalità leggera mentre giochi', { tip: 'Meno animazioni e meno letture dei sensori, per lasciare risorse al gioco.' })}
      </div>
      <div class="glass card" id="updCard"></div>
      <div class="glass card wide">
        <h3>Informazioni</h3>
        <dl class="info-list">
          <dt>Scheda madre</dt><dd>${esc(S.state?.motherboard ?? '—')}</dd>
          <dt>Processore</dt><dd>${esc(S.state?.cpuName ?? '—')}</dd>
          <dt>Scheda video</dt><dd>${esc(S.state?.gpuName ?? '—')}</dd>
          ${S.rgb?.available ? `<dt>Controller delle luci</dt><dd>${esc(S.rgb.product)}, firmware ${esc(S.rgb.firmware)}</dd>` : ''}
        </dl>
        <div class="row"><button class="btn small" id="setupAgain">Rifai la configurazione iniziale</button><button class="btn small" id="openLogs">Apri la cartella dei dati</button><button class="btn small" id="openRepo">Progetto su GitHub</button></div>
      </div>
    </div>`;
  $$('[data-opt]', el).forEach(c => c.addEventListener('change', () => sendOptions({ [c.dataset.opt]: c.checked })));
  $('#setupAgain').addEventListener('click', openSetup);
  $('#openLogs').addEventListener('click', () => api.send('openLogs'));
  $('#openRepo').addEventListener('click', () => api.send('openUrl', { url: S.app?.repo ?? 'https://github.com/marco-broccio/GameFans' }));
  renderUpdate();
}

function renderUpdate() {
  const u = S.update; if (!u) return;
  const chip = $('#updateChip');
  chip.classList.toggle('hidden', u.state !== 'ready');
  chip.innerHTML = `<b>Versione ${esc(u.available)} pronta</b><small>Clicca per installarla</small>`;
  chip.onclick = () => api.send('applyUpdate');

  const card = $('#updCard'); if (!card) return;
  const s = S.settings;
  const txt = {
    dev: 'Versione di sviluppo: non si aggiorna.',
    idle: '', checking: 'Controllo in corso…', uptodate: 'È l\'ultima versione.',
    downloading: `Scarico la versione ${esc(u.available)}…`,
    ready: s?.autoUpdate ? `La ${esc(u.available)} è pronta: si installa da sola quando non usi l'app.` : `La ${esc(u.available)} è pronta.`,
    error: 'Errore: ' + esc(u.error),
    blocked: `Windows ha bloccato l'installazione della ${esc(u.available)}.`,
  }[u.state];
  // A version Windows refused earlier: say so instead of promising an automatic install.
  const wasBlocked = u.state === 'ready' && s?.updateBlockedVersion && s.updateBlockedVersion === u.available;
  const canApply = u.state === 'ready' || u.state === 'blocked';
  card.innerHTML = `<h3>Aggiornamenti</h3>
    ${setRow(`Versione <b class="num">${esc(u.current)}</b>`, canApply ? `<button class="btn small primary" id="updApply">${u.state === 'blocked' ? 'Riprova' : 'Riavvia e aggiorna'}</button>`
      : `<button class="btn small" id="updCheck" ${['dev', 'checking', 'downloading'].includes(u.state) ? 'disabled' : ''}>Controlla ora</button>`, { sub: wasBlocked ? 'L\'ultima volta Windows ne ha bloccato l\'installazione.' : txt })}
    ${u.state === 'downloading' ? `<div class="progress"><i style="width:${u.progress}%"></i></div>` : ''}
    ${setRow('Aggiorna da solo', toggle('id="autoUpd"', s?.autoUpdate, 'Aggiorna da solo'), { sub: 'Mai mentre giochi' })}
    ${u.state === 'blocked' || wasBlocked ? setRow('Perché Windows blocca gli aggiornamenti', '<button class="btn small" id="updSac">Come risolvere</button>') : ''}`;
  $('#updApply')?.addEventListener('click', () => api.send('applyUpdate'));
  $('#updSac')?.addEventListener('click', showSacBlocked);
  $('#updCheck')?.addEventListener('click', () => api.send('checkUpdate'));
  $('#autoUpd')?.addEventListener('change', e => sendOptions({ autoUpdate: e.target.checked }));
}

/* ================= guided setup ================= */
/* Three questions, all with a good default. Nothing changes until the end. */
const SETUP_NOISE = [
  ['silent', 'Silenzio', 'Ventole lente, qualche grado in più.'],
  ['gaming', 'Equilibrio', 'Va bene per quasi tutti.'],
  ['cool', 'Fresco', 'Ventole veloci, più rumore.'],
];
function openSetup() {
  // Opened again later: nothing is preselected, so that going through it does not undo the user's own curves.
  const again = S.settings.setupDone;
  const pick = { noise: again ? null : 'gaming', games: new Set(), start: S.settings.startWithWindows || !again };
  let step = 0, found = null;
  const finish = done => {
    const s = S.settings;
    if (done) {
      const id = pick.noise === 'cool' ? 'gaming' : pick.noise, p = id && profileById(id);
      if (p) {
        // "Fresco" and "Equilibrio" are the same profile with different speeds.
        if (id === 'gaming') {
          const next = clone(p);
          for (const g of Object.keys(GROUPS)) next.groups[g] = { mode: 'curve', fixed: 50, source: next.groups[g]?.source ?? defaultSource('g:' + g), points: toPoints(LEVEL_POINTS[g][pick.noise === 'cool' ? 'Aggressiva' : 'Bilanciata']) };
          if (JSON.stringify(next) !== JSON.stringify(p)) {
            s.profiles[s.profiles.indexOf(p)] = next;
            api.send('saveProfile', { profile: next });
            if (S.selProfile === id) S.draft = clone(next);
          }
        }
        s.gameProfileId = id;
      }
      const list = [...pick.games].map(i => found[i]).filter(g => !hasGame(g.exe));
      if (list.length) saveGames([...s.games, ...list.map(g => ({ exe: g.exe, name: g.name, profileId: '', enabled: true, path: g.path ?? null }))]);
      if (s.startWithWindows !== pick.start) sendOptions({ startWithWindows: pick.start });
    }
    sendOptions({ setupDone: true, gameProfileId: s.gameProfileId });
    closeModal(); render();
    if (done) toast('Tutto pronto', 'Puoi cambiare idea quando vuoi in Ventole', '#3ddc97', ICONS.check);
  };
  const draw = () => {
    const body = [
      () => `<h3>Come vuoi il PC mentre giochi?</h3><div class="models" role="group" aria-label="Rumore">${SETUP_NOISE.map(([id, name, sub]) => `<button class="model" data-noise="${id}" aria-pressed="${pick.noise === id}"><b>${name}</b><small>${sub}</small></button>`).join('')}</div>
        <p class="fan-sub">${again ? 'Se non scegli niente, le ventole restano come adesso.' : 'Quando non giochi, le ventole restano come adesso.'}</p>`,
      () => `<h3>Quali giochi collego?</h3><p class="subtitle">Quando ne apri uno, le ventole cambiano da sole.</p>
        <div class="list">${!found ? '<div class="spinner"></div>' : found.length ? found.map((g, i) => pickRow(g, i, pick.games.has(i))).join('') : '<div class="empty"><p>Non ho trovato giochi Steam. Potrai aggiungerli in Giochi e App.</p></div>'}</div>`,
      () => `<h3>Lo avvio insieme a Windows?</h3><p class="subtitle">Così le ventole sono sempre regolate, senza doverci pensare.</p>
        ${setRow('Avvia con Windows', toggle('id="setupStart"', pick.start, 'Avvia con Windows'))}`,
    ][step]();
    modal(`<div class="steps" aria-label="Passo ${step + 1} di 3">${[0, 1, 2].map(i => `<i class="${i <= step ? 'on' : ''}"></i>`).join('')}</div>${body}
      <div class="modal-foot"><button class="btn quiet" id="setupSkip">Salta</button><span class="grow"></span>${step ? '<button class="btn" id="setupBack">Indietro</button>' : ''}<button class="btn primary" id="setupNext">${step < 2 ? 'Avanti' : 'Fine'}</button></div>`, { foot: false, locked: true });
    $$('[data-noise]').forEach(b => b.addEventListener('click', () => { pick.noise = b.dataset.noise; $$('[data-noise]').forEach(x => x.setAttribute('aria-pressed', x === b)); }));
    $$('#modalBody [data-pick]').forEach(c => c.addEventListener('change', () => pick.games[c.checked ? 'add' : 'delete'](+c.dataset.pick)));
    $('#setupStart')?.addEventListener('change', e => { pick.start = e.target.checked; });
    $('#setupSkip').addEventListener('click', () => finish(false));
    $('#setupBack')?.addEventListener('click', () => { step--; draw(); });
    $('#setupNext').addEventListener('click', () => { if (step < 2) { step++; draw(); } else finish(true); });
    $('#setupNext').focus();
  };
  draw();
  // Looked up while the first question is on screen.
  findGames().then(r => {
    found = r.games;
    found.forEach((g, i) => { if (!g.linked && !again) pick.games.add(i); });
    if (step === 1 && $('#setupNext')) draw();
  });
}

/* ================= Smart App Control ================= */
const SAC_STATE = {
  on: ['Attivo', 'var(--red)'], eval: ['In valutazione', 'var(--amber, #ffc85a)'],
  off: ['Disattivato', 'var(--green, #3ddc97)'], none: ['Non presente su questo PC', 'var(--muted, #96a0be)'],
};

async function showSacBlocked() {
  const ver = S.update?.available ?? '';
  modal(`<h3>Windows ha bloccato l'aggiornamento</h3>
    <p class="subtitle" style="margin:0 0 12px">GameFans ${esc(ver)} è pronto, ma <b>Smart App Control</b> di Windows 11 non ha lasciato partire il programma che lo installa.
      Smart App Control fa girare solo le app firmate con un certificato a pagamento o che Microsoft già conosce: GameFans è gratuito e open source e non è firmato.
      Finché resta attivo, GameFans non riprova da solo a installare questa versione.</p>
    <div class="set-row"><div>Stato di Smart App Control<small id="sacState">lettura…</small></div><button class="btn small" id="sacRefresh">Aggiorna</button></div>
    <h3 style="margin-top:14px">Per sbloccare gli aggiornamenti</h3>
    <ol style="margin:6px 0 0 18px;line-height:1.6">
      <li>Premi <b>Apri Sicurezza di Windows</b> qui sotto (oppure: Start › Sicurezza di Windows › Controllo app e browser › Impostazioni di Smart App Control).</li>
      <li>Scegli <b>Disattivato</b> e conferma.</li>
      <li>Torna qui e premi <b>Installa ora</b>.</li>
    </ol>
    <p class="subtitle" style="margin:10px 0 0">Da sapere: su alcune versioni di Windows, una volta disattivato, Smart App Control non si può più riattivare senza reinstallare Windows.
      Microsoft Defender antivirus e SmartScreen restano attivi. GameFans non cambia mai questa impostazione: lo fai tu dalla pagina di Windows.</p>
    <div class="modal-foot"><button class="btn quiet" id="modalClose">Chiudi</button><span class="grow"></span><button class="btn" id="sacOpen">Apri Sicurezza di Windows</button><button class="btn primary" id="sacInstall">Installa ora</button></div>`, { foot: false });
  const read = async () => {
    const r = await api.request('sacState');
    const [label, color] = SAC_STATE[r?.state] ?? SAC_STATE.none;
    const el = $('#sacState'); if (el) el.innerHTML = `<b style="color:${color}">${label}</b>`;
  };
  $('#sacRefresh').addEventListener('click', read);
  $('#sacOpen').addEventListener('click', () => api.send('openSac'));
  $('#sacInstall').addEventListener('click', () => { closeModal(); api.send('applyUpdate'); });
  read();
}

/* ================= modal ================= */
let modalFocus = null;
/* foot: false when the content brings its own buttons. locked: only those buttons close it. */
function modal(html, { foot = true, locked = false } = {}) {
  const box = $('#modalBody'), back = $('#modal');
  if (back.classList.contains('hidden')) modalFocus = document.activeElement;
  box.innerHTML = html + (foot ? '<div class="modal-foot"><span class="grow"></span><button class="btn" id="modalClose">Chiudi</button></div>' : '');
  back.classList.remove('hidden');
  const title = $('h3', box);
  if (title) { title.id = 'modalTitle'; box.setAttribute('aria-labelledby', 'modalTitle'); }
  S.modalEsc = locked ? null : closeModal;
  $('#modalClose')?.addEventListener('click', closeModal);
  ($('input:not([type=checkbox])', box) ?? $('.btn.primary:not(:disabled)', box) ?? $('button', box))?.focus();
}
function closeModal() {
  if ($('#modal').classList.contains('hidden')) return;
  $('#modal').classList.add('hidden');
  $('#modalBody').innerHTML = '';
  S.modalEsc = null;
  (modalFocus?.isConnected ? modalFocus : modalFocus?.id && document.getElementById(modalFocus.id))?.focus();
}
$('#modal').addEventListener('click', e => { if (e.target.id === 'modal') S.modalEsc?.(); });
/* Tab stays inside the open window. */
$('#modal').addEventListener('keydown', e => {
  if (e.key !== 'Tab') return;
  const list = $$('button, input, select, a[href], summary', $('#modalBody')).filter(x => !x.disabled && x.offsetParent);
  if (!list.length) return;
  const edge = e.shiftKey ? list[0] : list.at(-1);
  if (document.activeElement === edge) { e.preventDefault(); (e.shiftKey ? list.at(-1) : list[0]).focus(); }
});

/* ================= toasts ================= */
function toast(title, text, color = '#00e5ff', icon = ICONS.check, action) {
  const t = document.createElement('div');
  t.className = 'toast';
  t.style.setProperty('--tc', color);
  t.innerHTML = `<div class="ti">${icon}</div><div class="tx"><b>${esc(title)}</b>${text ? `<small>${esc(text)}</small>` : ''}</div>${action ? '<button class="btn small">Annulla</button>' : ''}`;
  const close = () => { t.classList.add('out'); setTimeout(() => t.remove(), 400); };
  $('#toasts').appendChild(t);
  // At most three at a time: an older one with "Annulla" is closed properly, not just hidden.
  if (!action) t.timer = setTimeout(close, 3800);
  t.close = close;
  return t;
}
/* A notice with "Annulla". With a key, further changes of the same thing extend the notice and keep the first way back.
   commit: runs when it can no longer be undone, for what the host can't bring back. */
const undoOpen = new Map();
function undoToast(title, text, undo, { key = Symbol(), icon = ICONS.check, color = '#00e5ff', commit } = {}) {
  const old = undoOpen.get(key);
  if (old) { $('small', old.t).textContent = text; old.arm(); return; }
  const t = toast(title, text, color, icon, true);
  const entry = { t, timer: 0 };
  const end = undone => {
    if (!undoOpen.delete(key)) return;
    clearTimeout(entry.timer); t.close();
    undone ? undo() : commit?.();
  };
  entry.end = end;
  entry.arm = () => { clearTimeout(entry.timer); entry.timer = setTimeout(end, 8000, false); };
  // While the user is reading or about to click, it stays.
  t.addEventListener('pointerenter', () => clearTimeout(entry.timer));
  t.addEventListener('pointerleave', () => entry.arm());
  t.addEventListener('focusin', () => clearTimeout(entry.timer));
  t.addEventListener('focusout', () => entry.arm());
  $('button', t).addEventListener('click', () => end(true));
  undoOpen.set(key, entry);
  entry.arm();
  if (undoOpen.size > 3) undoOpen.values().next().value.end(false);
}
addEventListener('pagehide', () => { for (const e of [...undoOpen.values()]) e.end(false); });

let firstActive = true;
function onActiveToast(a) {
  if (firstActive) { firstActive = false; return; }
  if (a.reason === 'game') toast(a.game, `Profilo ${a.profileName}`, a.color, a.gameExe && S.icons[a.gameExe] ? `<img src="${S.icons[a.gameExe]}" alt="">` : ICONS.game);
  else if (a.reason === 'failsafe') toast('Temperatura critica', 'Ventole al massimo', '#ff4d5e', ICONS.fire);
  else if (a.reason === 'test') toast('Stress test', `Profilo ${a.profileName}`, a.color, ICONS.chip);
  else toast('Gioco chiuso', `Profilo ${a.profileName}`, a.color, ICONS.desk);
}

/* ================= browser preview mock ================= */
const demo = new URLSearchParams(location.search); // ?setup = first run · ?suggest = a game to link · ?still = no game starts
const Mock = {
  settings: null, t: 0, game: null,
  start() {
    this.settings = {
      version: 3, setupDone: !demo.has('setup'), defaultProfileId: 'bios', gameProfileId: 'gaming', ignoredGames: [], startWithWindows: false, minimizeToTray: true, autoUpdate: true, notifications: true, gameSaver: true,
      psuEfficiency: 90, energyPrice: 0.3, hoursPerDay: 4, rampUpPerSec: 10, rampDownPerSec: 3, failsafeCpu: 95, failsafeGpu: 87, gameExitDelaySec: 15, fanLabels: {}, fanGroups: {}, hiddenFans: [],
      rgb: { enabled: true, sync: false, zones: [
        { id: 'argb1', mode: 'rainbow', color: '#00E5FF', color2: '#FF2E88', brightness: 100, speed: 5, ledCount: 30, tempSource: 'cpu' },
        { id: 'argb2', mode: 'comet', color: '#FF2E88', color2: '#8B5CFF', brightness: 90, speed: 6, ledCount: 24, tempSource: 'cpu' },
        { id: 'ledc', mode: 'breathing', color: '#00E5FF', color2: '#FF2E88', brightness: 80, speed: 4, ledCount: 1, tempSource: 'cpu' }] },
      overlay: { enabled: true, onlyInGame: false, fpsOnly: false, showGpuTemp: true, showGpuLoad: false, showCpuTemp: true, showCpuLoad: false, showFps: true, showFpsMin: true, locked: false, x: 24, y: 24, width: 300, height: 46, depth: 60, opacity: 90 },
      brightness: { enabled: false, useSensor: false, darkLux: 20, brightLux: 300, dayFrom: '08:00', nightFrom: '20:00', fadeMin: 30, screens: { DISPLAY1: { day: 70, night: 42 }, DISPLAY2: { day: 15, night: 9 } } },
      oled: { enabled: false, dimAfterMin: 2, blackAfterMin: 5, offAfterMin: 15, neverInGame: true, inGameAfterMin: 5, dimPercent: 60, excludedScreens: [] },
      profiles: [
        { id: 'bios', name: 'Automatico (BIOS)', color: '#8a94a6', builtIn: true, groups: {}, fans: {} },
        { id: 'gaming', name: 'Gaming', color: '#ff2e88', builtIn: false, fans: {}, groups: { cpu: { mode: 'curve', fixed: 50, source: 'virtual/cpu', points: toPoints(LEVEL_POINTS.cpu['Bilanciata']) }, case: { mode: 'curve', fixed: 50, source: 'virtual/max', points: PRESETS['Aggressiva'].map(([t, p]) => ({ t, p })) }, gpu: { mode: 'curve', fixed: 50, source: 'virtual/gpu', points: toPoints(LEVEL_POINTS.gpu['Bilanciata']) } } },
        { id: 'silent', name: 'Silenzioso', color: '#3ddc97', builtIn: false, fans: {}, groups: { cpu: { mode: 'curve', fixed: 50, source: 'virtual/cpu', points: PRESETS['Silenziosa'].map(([t, p]) => ({ t, p })) } } },
        { id: 'max', name: 'Massima potenza', color: '#ffb020', builtIn: false, fans: {}, groups: { cpu: { mode: 'fixed', fixed: 100, source: 'virtual/cpu', points: [] }, case: { mode: 'fixed', fixed: 100, source: 'virtual/cpu', points: [] }, gpu: { mode: 'fixed', fixed: 100, source: 'virtual/cpu', points: [] } } },
      ],
      games: demo.has('setup') ? [] : [{ exe: 'Le Mans Ultimate.exe', name: 'Le Mans Ultimate', profileId: '', enabled: true }, { exe: 'eurotrucks2.exe', name: 'Euro Truck Simulator 2', profileId: 'silent', enabled: true }],
    };
    setTimeout(() => {
      onMessage({ type: 'app', data: { version: '0.1.0-preview', repo: 'https://github.com/marco-broccio/GameFans' } });
      onMessage({ type: 'update', data: { current: '0.1.0', state: 'dev', progress: 0, installed: false } });
      onMessage({ type: 'rgb', data: { enabled: true, available: true, error: null, product: 'IT5701-GIGABYTE V8.0.37.2', firmware: '8.0.37.2', zones: [
        { id: 'argb1', name: 'ARGB_V2_1 / ARGB_V2_3', addressable: true, maxLeds: 256 },
        { id: 'argb2', name: 'ARGB_V2_2', addressable: true, maxLeds: 256 },
        { id: 'ledc', name: 'LED_C (RGB 12V)', addressable: false, maxLeds: 1 }] } });
      onMessage({ type: 'screens', data: [{ id: 'DISPLAY1', name: 'Monitor 1 (principale)', size: '2560 × 1440' }, { id: 'DISPLAY2', name: 'Monitor 2', size: '1920 × 1080' }] });
      if (demo.has('suggest')) onMessage({ type: 'suggest', data: { exe: 'dirtrally2.exe', name: 'DiRT Rally 2.0', path: null, icon: null } });
      this.push();
    }, 50);
    setInterval(() => this.tick(), 1000);
    this.tick();
  },
  push() { onMessage({ type: 'settings', data: { settings: clone(this.settings), icons: {} } }); },
  tick() {
    this.t++;
    if (this.t % 20 === 10 && !demo.has('still')) { this.game = this.game ? null : this.settings.games[0]; }
    const g = this.game, p = g ? this.settings.profiles.find(x => x.id === (g.profileId || this.settings.gameProfileId)) : this.settings.profiles.find(x => x.id === this.settings.defaultProfileId);
    const cpuT = (g ? 68 : 46) + Math.sin(this.t / 3) * 4 + Math.random() * 2, gpuT = (g ? 66 : 40) + Math.cos(this.t / 4) * 3;
    const ctl = p.id !== 'bios';
    const names = ['Fan #1', 'Fan #2', 'Fan #3', 'Fan #4', 'Fan #5', 'Fan #6'];
    const fans = names.map((n, i) => {
      const id = `/lpc/it8689e/0/control/${i}`, grp = this.settings.fanGroups[id] ?? (i ? 'case' : 'cpu');
      const pct = ctl ? Math.round(evalCurve(PRESETS['Bilanciata'].map(([t, p]) => ({ t, p })), cpuT)) : null;
      return { id, name: this.settings.fanLabels[id] ?? (i ? 'Sistema ' + i : 'CPU Fan'), defaultName: n, hardware: 'ITE IT8689E', group: grp, hidden: this.settings.hiddenFans.includes(id),
        rpm: i === 0 ? (ctl ? pct * 22 : 1100 + Math.random() * 40) : i < 3 ? (ctl ? pct * 15 : 800) : 0, percent: pct, controlled: ctl, hasTach: i < 3, controllable: true, min: 0, max: 100, mode: ctl ? 'curve' : 'bios' };
    });
    fans.push({ id: '/lpc/it8689e/0/fan/6', name: 'Pompa AIO', defaultName: 'Fan #7', hardware: 'ITE IT8689E', group: 'case', hidden: false,
      rpm: 2650 + Math.random() * 30, percent: null, controlled: false, hasTach: true, controllable: false, min: 0, max: 100, mode: 'readonly' });
    fans.push(...[1, 2].map(i => ({ id: `/gpu-nvidia/0/control/${i}`, name: 'GPU Ventola ' + i, defaultName: 'GPU Fan ' + i, hardware: 'NVIDIA GeForce RTX 5070 Ti', group: 'gpu', hidden: false,
      rpm: g ? 1450 : 0, percent: ctl ? 45 : null, controlled: ctl, hasTach: true, controllable: true, min: 30, max: 100, mode: ctl ? 'curve' : 'bios' })));
    onMessage({ type: 'state', data: {
      hardwareOk: true, error: null, motherboard: 'Gigabyte B650 EAGLE', cpuName: 'AMD Ryzen 7 9850X3D', cpuTemp: cpuT, cpuLoad: g ? 55 : 6, cpuPower: g ? 88 : 32,
      gpuName: 'NVIDIA GeForce RTX 5070 Ti', gpuTemp: gpuT, gpuHotspot: gpuT + 9, gpuLoad: g ? 96 : 3, gpuPower: g ? 270 : 22, fans,
      sensors: [{ id: '/amdcpu/0/temperature/2', name: 'Core (Tctl/Tdie)', hardware: 'AMD Ryzen 7 9850X3D', kind: 'Cpu', value: cpuT }, { id: '/gpu-nvidia/0/temperature/0', name: 'GPU Core', hardware: 'NVIDIA GeForce RTX 5070 Ti', kind: 'GpuNvidia', value: gpuT }],
      active: { profileId: p.id, profileName: p.name, color: p.color, reason: g ? 'game' : 'default', game: g?.name ?? null, gameExe: g?.exe ?? null },
      runningGames: g ? [g.exe] : [], failsafe: false, conflictGcc: false, identify: null,
      power: (() => {
        const items = [
          { key: 'cpu', name: 'Processore', watts: g ? 88 : 32, measured: true, detail: 'AMD Ryzen 7 9850X3D' },
          { key: 'gpu', name: 'Scheda video', watts: g ? 270 : 22, measured: true, detail: 'NVIDIA GeForce RTX 5070 Ti' },
          { key: 'board', name: 'Scheda madre', watts: 15 + (g ? 8.8 : 3.2), measured: false, detail: 'chipset, VRM, USB, audio, rete' },
          { key: 'ram', name: 'Memoria', watts: 7, measured: false, detail: '2 × DDR5' },
          { key: 'storage', name: 'Archiviazione', watts: 12.5, measured: false, detail: '1 NVMe · 2 HDD' },
          { key: 'fans', name: 'Ventole', watts: g ? 6 : 3, measured: false, detail: '3 in rotazione' },
          { key: 'other', name: 'Periferiche USB e RGB', watts: 6, measured: false, detail: 'stima fissa' },
        ];
        const dc = items.reduce((a, i) => a + i.watts, 0);
        const eff = (this.settings.psuEfficiency ?? 90) / 100;
        return { items, dcTotal: dc, wallEstimate: dc / eff, psuEfficiency: eff, sessionWh: this.t * 0.1, sessionSec: this.t, tripWh: (this.t - (this.tripFrom ?? 0)) * 0.1, tripSec: this.t - (this.tripFrom ?? 0) };
      })(),
    } });
    this.fpsMin = g ? Math.min(this.fpsMin ?? 999, 128 + Math.round(Math.random() * 14)) : null;
    onMessage({ type: 'fps', data: { fps: g ? 138 + Math.round(Math.random() * 8) : null, min: this.fpsMin, process: g ? 'Le Mans Ultimate' : null, running: true, error: null, shown: !!g } });
    if (this.t % 20 === 10 && !demo.has('still')) onMessage({ type: 'toast', data: { profileId: p.id, profileName: p.name, color: p.color, reason: g ? 'game' : 'default', game: g?.name, gameExe: g?.exe } });
  },
  handle(m) {
    const s = this.settings;
    switch (m.cmd) {
      case 'saveProfile': { const i = s.profiles.findIndex(p => p.id === m.profile.id); i >= 0 ? s.profiles[i] = clone(m.profile) : s.profiles.splice(m.index ?? s.profiles.length, 0, clone(m.profile)); break; }
      case 'deleteProfile':
        s.profiles = s.profiles.filter(p => p.id !== m.id);
        if (s.defaultProfileId === m.id) s.defaultProfileId = 'bios';
        if (s.gameProfileId === m.id) s.gameProfileId = s.profiles.some(p => p.id === 'gaming') ? 'gaming' : 'bios';
        s.games.filter(g => g.profileId === m.id).forEach(g => { g.profileId = ''; });
        break;
      case 'ignoreGame': s.ignoredGames.push(m.exe); break;
      case 'setDefaultProfile': s.defaultProfileId = m.id; break;
      case 'saveGames': s.games = clone(m.games); break;
      case 'resetEnergy': this.tripFrom = this.t; break;
      case 'setFan': if (m.label != null) s.fanLabels[m.id] = m.label; if (m.group) s.fanGroups[m.id] = m.group; if (m.hidden != null) { s.hiddenFans = s.hiddenFans.filter(x => x !== m.id); if (m.hidden) s.hiddenFans.push(m.id); } break;
      case 'setOptions': Object.assign(s, m.options); break;
      case 'setOverlay': Object.assign(s.overlay, m.options); delete s.overlay.resetPosition; break;
      case 'setOled': Object.assign(s.oled, m.options); break;
      case 'setBrightness': { const { screen, ...rest } = m.options; Object.assign(s.brightness, rest); if (screen) s.brightness.screens[screen.id] = { day: screen.day, night: screen.night }; break; }
      case 'brightnessPage': onMessage({ type: 'lightSensor', data: { connected: false, lux: null, error: null } }); onMessage({ type: 'brightness', data: [{ id: 'DISPLAY1', name: 'Monitor 1 (principale)', size: '5120 × 1440', current: 70 }, { id: 'DISPLAY2', name: 'Monitor 2', size: '1920 × 1080', current: 15 }] }); return;
      case 'setRgb': Object.assign(s.rgb, m.options); break;
      case 'setRgbZones': for (const z of m.zones) { const i = s.rgb.zones.findIndex(x => x.id === z.id); i >= 0 ? s.rgb.zones[i] = clone(z) : s.rgb.zones.push(clone(z)); } break;
      case 'scanSteam': setTimeout(() => onMessage({ type: 'reply', id: m.id, data: [
        { appId: '1', name: 'Assetto Corsa Competizione', exes: [{ exe: 'AC2-Win64-Shipping.exe', path: 'C:\\a', size: 9e7 }, { exe: 'acc.exe', path: 'C:\\a', size: 1e5 }], icon: null },
        { appId: '2', name: 'Cyberpunk 2077', exes: [{ exe: 'REDprelauncher.exe', path: 'C:\\c', size: 9e7 }, { exe: 'Cyberpunk2077.exe', path: 'C:\\c', size: 6e7 }], icon: null },
        { appId: '2399420', name: 'Le Mans Ultimate', exes: [{ exe: 'Le Mans Ultimate.exe', path: 'C:\\x', size: 9e7 }], icon: null }] }), 600); return;
      case 'runningApps': setTimeout(() => onMessage({ type: 'reply', id: m.id, data: [{ exe: 'obs64.exe', title: 'OBS Studio', path: null, icon: null }] }), 300); return;
      case 'browseExe': onMessage({ type: 'reply', id: m.id, data: null }); return;
      case 'stressStart': {
        const k = (now, start, avg, max) => ({ now, start, avg, max });
        onMessage({ type: 'reply', id: m.id, data: {} });
        onMessage({ type: 'stress', data: { running: true, cpu: m.cpu, gpu: m.gpu, elapsedSec: 42, durationSec: m.minutes * 60, cpuThreads: 16, cpuErrors: 0, gpuAdapter: 'NVIDIA GeForce RTX 5070 Ti', message: null, profileName: s.profiles.find(p => p.id === m.profileId)?.name ?? null, autoStop: m.autoStop, failsafeHit: false, energyWh: 4.2,
          cpuStats: { temp: k(78, 46, 72, 81), power: k(115, 32, 108, 118), load: k(100, 6, 98, 100), clock: k(5150, 5200, 5180, 5250), hotspot: k(null, null, null, null) },
          gpuStats: { temp: k(66, 40, 61, 68), power: k(280, 22, 262, 285), load: k(99, 3, 97, 100), clock: k(2760, 2805, 2775, 2820), hotspot: k(75, 49, 70, 77) },
          fans: [{ name: 'CPU Fan', percent: 70, rpm: 1540 }, { name: 'Sistema 1', percent: 60, rpm: 900 }],
          history: Array.from({ length: 43 }, (_, x) => [x, 81 - 35 * Math.exp(-x / 10), 68 - 28 * Math.exp(-x / 15)]) } });
        return;
      }
      case 'stressStop': onMessage({ type: 'stress', data: { ...S.stress, running: false, message: 'Test completato.' } }); return;
      case 'stressStatus': return;
      case 'sacState': onMessage({ type: 'reply', id: m.id, data: { state: 'on' } }); return;
      case 'stutterFix': onMessage({ type: 'reply', id: m.id, data: { ok: true, message: m.code.startsWith('fans:') ? 'Ventole GPU +10% nel profilo Gaming.' : 'Impostazioni aperte.' } }); return;
      case 'clearStutters': this.stutters = (this.stutters ?? []).filter(e => e.when > m.until); onMessage({ type: 'reply', id: m.id, data: true }); return;
      case 'optScan': {
        const fixed = this.optFixed ??= new Set();
        const item = (id, area, severity, title, detail, fix, links) => fixed.has(id)
          ? { id, area, severity: 'ok', title, detail: 'Sistemato.', canUndo: true }
          : { id, area, severity, title, detail, fix, links };
        setTimeout(() => onMessage({ type: 'reply', id: m.id, data: [
          item('display:1', 'Schermo', 'high', 'Monitor 1 (2560 × 1440): 60 Hz invece di 240 Hz', 'Il monitor può mostrare più immagini al secondo di quante gliene mandi Windows: meno fluidità e più ritardo.', 'Passa a 240 Hz', [{ label: 'Impostazioni schermo', code: 'uri:ms-settings:display-advanced' }]),
          item('mouse', 'Input', 'medium', "Il mouse ha l'accelerazione attiva", '"Aumenta precisione puntatore" rende la mira meno costante.', 'Disattiva'),
          item('hdd', 'Dischi', 'medium', 'Hai giochi su un hard disk (D:)', 'Caricamenti lunghi e scatti quando il gioco legge nuove zone.'),
          item('usb', 'Input', 'low', 'Windows può sospendere i dispositivi USB', 'Può addormentare mouse, controller, volante o pedali.', 'Disattiva'),
          item('integrity', 'Windows', 'info', 'Integrità della memoria attiva', 'In alcuni giochi costa qualche FPS. Consiglio di lasciarla attiva.', null, [{ label: 'Isolamento core', code: 'uri:windowsdefender://coreisolation' }]),
          { id: 'gamemode', area: 'Windows', severity: 'ok', title: 'Modalità gioco attiva', detail: 'Windows dà la precedenza al gioco.' },
        ] }), 500);
        return;
      }
      case 'dpcMeasure': {
        const d = (file, name, maxUs, slow, advice) => ({ file, name, maxUs, slow, advice, count: 9000, verySlow: slow, totalMs: 40 });
        setTimeout(() => onMessage({ type: 'reply', id: m.id, data: { seconds: m.seconds, verdict: 'bad', maxUs: 2140, error: null, drivers: [
          d('ndis.sys', 'Network Driver Interface Specification (NDIS)', 2140, 7, 'È la rete: aggiorna il driver della scheda di rete o Wi-Fi dal sito del produttore e disattiva il suo risparmio energetico.'),
          d('nvlddmkm.sys', 'NVIDIA Windows Kernel Mode Driver', 680, 2, 'È la scheda video: installa l\'ultimo driver.'),
          d('ntoskrnl.exe', 'NT Kernel & System', 310, 0),
          d('dxgkrnl.sys', 'DirectX Graphics Kernel', 240, 0),
          d('USBXHCI.SYS', 'USB XHCI Driver', 120, 0),
        ] } }), 3000);
        return;
      }
      case 'optFix': this.optFixed.add(m.item); onMessage({ type: 'reply', id: m.id, data: { ok: true, message: 'Modifica applicata.' } }); return;
      case 'optUndo': this.optFixed.delete(m.item); onMessage({ type: 'reply', id: m.id, data: { ok: true, message: "Rimesso com'era." } }); return;
      case 'stutterLog': {
        const snap = { fps: 92, gpuLoad: 81, cpuLoad: 34, cpuMaxCore: 71, gpuTemp: 63, cpuTemp: 72, gpuClock: 2805, cpuClock: 5210, vramUsedMb: 9800, vramTotalMb: 16303, ramUsedGb: 15.4, ramTotalGb: 31.1, diskActivity: 96, disk: 'WDC WD10EZEX-08WN4A0', topProcess: 'MsMpEng', topProcessCpu: 14.2 };
        this.stutters ??= [
          { id: 'a', when: new Date(Date.now() - 60000).toISOString(), game: 'Le Mans Ultimate', kind: 'stutter', summary: 'Fotogramma da 48 ms (di solito 7,1 ms)', count: 1, causes: [
            { title: 'Disco molto attivo', detail: "WDC WD10EZEX (D:) era al 96% di attività: tipico quando il gioco carica zone o texture o compila shader.", weight: 90,
              fixes: ["Il disco occupato è un hard disk (D:) dove il gioco non è installato: lo stava usando un altro programma (antivirus, backup, download, Windows Update).", "Metti in pausa download e backup mentre giochi."],
              actions: [{ label: 'Esclusioni di Defender', code: 'uri:windowsdefender://threatsettings' }] },
            { title: 'Programma in background', detail: 'MsMpEng usava il 14% della CPU in quel momento.', weight: 60,
              fixes: ['È Microsoft Defender che scansiona i file. Aggiungi la cartella del gioco (e quella di Steam) alle esclusioni.'],
              actions: [{ label: 'Apri le esclusioni di Defender', code: 'uri:windowsdefender://threatsettings' }] },
            { title: 'La GPU ha ridotto la frequenza', detail: 'Da circa 2805 a 2310 MHz per temperatura alta (84°).', weight: 70,
              fixes: ['Alza le ventole della GPU nel profilo del gioco (pulsante qui sotto).', 'Imposta un limite FPS a circa 125.'],
              actions: [{ label: 'Ventole GPU +10%', code: 'fans:gpu' }] }], snapshot: snap },
          { id: 'b', when: new Date(Date.now() - 200000).toISOString(), game: 'Le Mans Ultimate', kind: 'drop', summary: 'FPS da 140 a 90', count: 1, causes: [
            { title: 'GPU al massimo', detail: 'La GPU era al 99%: la scena è più pesante.', weight: 65 }], snapshot: { ...snap, gpuLoad: 99, diskActivity: 4, topProcess: null } },
          { id: 'c', when: new Date(Date.now() - 900000).toISOString(), game: 'Le Mans Ultimate', kind: 'stutter', summary: '3 scatti in 1,2 s, il peggiore da 33 ms', count: 3, causes: [
            { title: 'Nessuna causa evidente dai sensori', detail: 'Sistema tranquillo: probabile caricamento interno del gioco.', weight: 10 }], snapshot: { ...snap, diskActivity: 3, topProcess: null } }];
        onMessage({ type: 'reply', id: m.id, data: this.stutters });
        return;
      }
      default: return;
    }
    this.push();
  },
};

/* ================= boot ================= */
/* Pages are redrawn after a change: whoever uses the keyboard must find the focus where it was. */
const keepFocus = draw => (...args) => {
  const old = document.activeElement, main = $('#main');
  const attrs = main.contains(old) ? [...old.attributes].filter(a => a.name === 'id' || a.name.startsWith('data-')) : [];
  draw(...args);
  if (!attrs.length || old.isConnected || document.activeElement !== document.body) return;
  $('.page.active ' + old.tagName + attrs.map(a => `[${a.name}="${CSS.escape(a.value)}"]`).join(''), main)?.focus({ preventScroll: true });
};
renderHome = keepFocus(renderHome); renderFansPage = keepFocus(renderFansPage); renderEditor = keepFocus(renderEditor);
renderSpeeds = keepFocus(renderSpeeds); renderRule = keepFocus(renderRule); renderGames = keepFocus(renderGames);
renderPerf = keepFocus(renderPerf); renderCheck = keepFocus(renderCheck); renderStutters = keepFocus(renderStutters);
renderScreen = keepFocus(renderScreen); renderLights = keepFocus(renderLights); renderSettings = keepFocus(renderSettings);
updateStress = keepFocus(updateStress); renderUpdate = keepFocus(renderUpdate);
render('home');
if (host) api.send('ready'); else Mock.start();
