'use strict';
/* GameFans UI — talks to the C# host through WebView2 messages. */

const $ = (s, r = document) => r.querySelector(s);
const $$ = (s, r = document) => [...r.querySelectorAll(s)];
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const clone = o => JSON.parse(JSON.stringify(o));
const fmt = (v, d = 0) => v == null ? '—' : Number(v).toFixed(d);

const S = {
  state: null, settings: null, icons: {}, update: null, app: null,
  page: 'dashboard',
  history: { cpu: [], gpu: [] },
  selProfile: null, draft: null, dirty: false, target: 'g:cpu',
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
    case 'stress': S.stress = m.data; if (S.page === 'stress') updateStress(); break;
    case 'active': setUiActive(m.data.active); break;
    case 'update': {
      const was = S.update?.state;
      S.update = m.data; renderUpdate();
      if (m.data.state === 'blocked' && was !== 'blocked') showSacBlocked();
      break;
    }
    case 'app': S.app = m.data; $('#version').textContent = 'v' + m.data.version; if (S.page === 'dashboard') renderDashboard(); break;
    case 'toast': onActiveToast(m.data); break;
    case 'rgb': {
      const changed = JSON.stringify(S.rgb) !== JSON.stringify(m.data);
      S.rgb = m.data;
      if (changed && S.page === 'rgb') renderRgb();
      break;
    }
    case 'stutter':
      (S.stutters ??= []).unshift(m.data);
      renderStutterSummary();
      break;
    case 'wheel': {
      const redraw = !S.wheel || S.wheel.connected !== m.data.connected || S.wheel.buttons !== m.data.buttons || S.wheel.axes.length !== m.data.axes.length;
      S.wheel = m.data;
      if (S.page === 'devices') redraw ? renderDevices() : updateWheel();
      break;
    }
    case 'wheelLights': S.lights = m.data.status; updateLightsStatus(); break;
    case 'screens': S.screens = m.data; if (S.page === 'oled') renderOled(); break;
    case 'brightness': S.monitors = m.data; if (S.page === 'brightness') renderBrightness(); break;
    case 'lightSensor': S.sensor = m.data; if (S.page === 'brightness') updateSensorStatus(); break;
    case 'overlayPreview': S.ovImage = m.data; if (S.page === 'overlay') updateOverlayPreview(); break;
    case 'fps': S.fps = m.data; if (S.page === 'overlay') updateOverlayPreview(); break;
    case 'reply': { const r = pending.get(m.id); if (r) { pending.delete(m.id); r(m.data); } break; }
  }
}
if (host) host.addEventListener('message', e => onMessage(e.data));

/* ================= navigation ================= */
$('#nav').addEventListener('click', e => {
  const a = e.target.closest('a[data-page]');
  if (a) go(a.dataset.page);
});
function go(page) {
  // The host only renders the overlay preview while its page is open.
  if ((page === 'overlay') !== (S.page === 'overlay')) api.send('overlayPage', { open: page === 'overlay' });
  // Monitors may have been plugged or unplugged since the last visit.
  if (page === 'oled') api.send('oledPage');
  if (page === 'brightness') api.send('brightnessPage');
  // Settings may have changed in Windows since the last visit.
  if (page === 'optimize') scanOptimize();
  // The host only reads the wheel while its page is open.
  if (page === 'devices' || S.page === 'devices') {
    // The menu always leads to the home of the devices.
    if (page === 'devices') { S.wheel = null; S.wheelSeen = new Set(); S.device = null; }
    api.send('devicesPage', { open: page === 'devices' });
  }
  S.page = page;
  $$('#nav a').forEach(a => a.classList.toggle('active', a.dataset.page === page));
  $$('.page').forEach(p => p.classList.toggle('active', p.id === 'page-' + page));
  render(page);
}
function render(page = S.page) {
  ({ dashboard: renderDashboard, fans: renderFans, profiles: renderProfiles, games: renderGames, optimize: renderOptimize, rgb: renderRgb, overlay: renderOverlay, oled: renderOled, brightness: renderBrightness, devices: renderDevices, stress: renderStress, settings: renderSettings })[page]?.();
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
  if (!uiActive || t - lastFrame < 32) return;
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
function visibleFans() { return (S.state?.fans ?? []).filter(f => !f.hidden); }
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
  $('#activeReason').textContent = { game: 'In gioco · ' + st.active.profileName, test: 'Stress test', default: 'Desktop', failsafe: 'Protezione termica' }[st.active.reason] ?? '';
  $('#mbName').textContent = st.motherboard || '—';

  const fansChanged = !prev || prev.fans.map(f => f.id + f.name + f.hidden + f.group).join() !== st.fans.map(f => f.id + f.name + f.hidden + f.group).join();
  // The Fans page only needs a redraw when its list of channels changes: names, groups and visibility are already shown by its own controls.
  const fanIdsChanged = !prev || prev.fans.map(f => f.id).join() !== st.fans.map(f => f.id).join();
  const activeChanged = !prev || prev.active.profileId !== st.active.profileId || prev.active.gameExe !== st.active.gameExe || prev.active.reason !== st.active.reason
    || prev.conflictGcc !== st.conflictGcc || prev.error !== st.error || prev.cpuSensorsOk !== st.cpuSensorsOk;
  if (S.page === 'dashboard' && (fansChanged || activeChanged || !$('#page-dashboard').childElementCount)) renderDashboard();
  else if (S.page === 'fans' && fanIdsChanged) renderFans();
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
  S.settings = data.settings;
  S.icons = data.icons || {};
  if (!S.selProfile || !profileById(S.selProfile)) S.selProfile = S.settings.profiles[1]?.id ?? 'bios';
  const replaced = !S.dirty;
  if (replaced) S.draft = clone(profileById(S.selProfile));
  if (S.page === 'profiles') {
    renderProfiles(true);
    // The editor's controls must point at the new draft, otherwise they edit a stale copy.
    if (replaced) renderEditor();
  }
  // These pages update their own state while sliders are dragged: a full redraw would interrupt the drag.
  else if (S.page === 'overlay') updateOverlayPreview();
  else if (S.page === 'rgb') { if (!$('#page-rgb').childElementCount) renderRgb(); }
  else render();
}

/* live values updated every tick without re-rendering */
function liveUpdate() {
  const st = S.state; if (!st) return;
  for (const f of st.fans) {
    setSpin(f.id, f.hasTach ? f.rpm : null, f.percent);
    $$(`[data-rpm="${CSS.escape(f.id)}"]`).forEach(e => e.textContent = f.hasTach ? fmt(f.rpm) : '—');
    $$(`[data-pct="${CSS.escape(f.id)}"]`).forEach(e => e.textContent = f.controlled ? fmt(f.percent) + '%' : f.controllable ? 'BIOS' : (f.percent != null ? fmt(f.percent) + '%' : ''));
    $$(`[data-pctbar="${CSS.escape(f.id)}"]`).forEach(e => e.style.width = (f.controlled ? f.percent ?? 0 : f.hasTach ? Math.min(100, (f.rpm ?? 0) / 25) : 0) + '%');
    $$(`[data-mode="${CSS.escape(f.id)}"]`).forEach(e => {
      const m = { bios: ['BIOS', ''], fixed: ['Fissa', 'live'], curve: ['Curva', 'live'], failsafe: ['Failsafe', 'hot'], identify: ['Identifica', 'warn'], readonly: ['Sola lettura', ''] }[f.mode] ?? [f.mode, ''];
      e.textContent = m[0]; e.className = 'badge ' + m[1];
    });
    $$(`.fan-card[data-id="${CSS.escape(f.id)}"]`).forEach(e => {
      e.classList.toggle('controlled', f.controlled);
      e.classList.toggle('identify', st.identify === f.id);
    });
  }
  if (S.page === 'dashboard') {
    gauge('cpu', st.cpuTemp, st.cpuLoad, st.cpuPower);
    gauge('gpu', st.gpuTemp, st.gpuLoad, st.gpuPower, st.gpuHotspot);
    drawChart();
    updatePower();
  }
  if (S.page === 'profiles') updateCurveNow();
}

/* ================= dashboard ================= */
function renderDashboard() {
  const st = S.state, el = $('#page-dashboard');
  if (!st) { el.innerHTML = `<div class="spinner"></div>`; return; }
  const a = st.active;
  const icon = a.gameExe && S.icons[a.gameExe] ? `<img src="${S.icons[a.gameExe]}">` : (a.reason === 'game' ? ICONS.game : a.reason === 'failsafe' ? ICONS.fire : ICONS.desk);
  const title = a.reason === 'game' ? esc(a.game) : a.reason === 'failsafe' ? 'Protezione termica' : a.reason === 'test' ? 'Stress test' : 'Modalità desktop';
  const desc = a.reason === 'game' ? `Profilo <b>${esc(a.profileName)}</b> applicato automaticamente`
    : a.reason === 'failsafe' ? 'Temperatura critica: tutte le ventole al 100%'
    : a.reason === 'test' ? `Profilo <b>${esc(a.profileName)}</b> applicato per la durata del test`
    : a.profileId === 'bios' ? 'Nessun gioco attivo · le ventole seguono le curve del BIOS'
    : `Nessun gioco attivo · profilo predefinito <b>${esc(a.profileName)}</b>`;
  const ctrl = st.fans.filter(f => f.controlled).length;

  el.innerHTML = `
    ${S.app && S.app.driver === false ? `<div class="alert err" style="justify-content:space-between"><div><b>Driver PawnIO mancante.</b> Serve per comandare le ventole della scheda madre e per leggere temperatura, frequenza e potenza della CPU.</div>
      <button class="btn primary small" onclick="this.disabled=true;this.textContent='Installazione…';api.send('installDriver')">Installa driver</button></div>`
    : st.cpuSensorsOk === false ? `<div class="alert err" style="justify-content:space-between"><div><b>Temperatura, frequenza e potenza della CPU non leggibili.</b> Il driver PawnIO è installato ma non risponde: reinstallalo e GameFans si riavvia da solo.<br><small>Se non basta, riavvia il PC e chiudi altri programmi di monitoraggio (HWiNFO, Ryzen Master, Armoury Crate).</small></div>
      <button class="btn primary small" onclick="this.disabled=true;this.textContent='Installazione…';api.send('installDriver',{reinstall:true})">Reinstalla driver</button></div>` : ''}
    ${S.app?.writeError ? `<div class="alert err"><div><b>Impossibile salvare impostazioni e log</b> in ${esc(S.app.dataDir)}.<br><small>${esc(S.app.writeError)}</small><br><small>Le modifiche valgono solo finché l'app resta aperta. Mandami questo messaggio.</small></div></div>` : ''}
    ${st.error ? `<div class="alert err">${ICONS.fire}<div>${esc(st.error)}</div></div>` : ''}
    ${st.conflictGcc ? `<div class="alert warn"><b>GIGABYTE Control Center è in esecuzione.</b>&nbsp;Può sovrascrivere le ventole: chiudilo o disattiva il suo avvio automatico.</div>` : ''}
    ${a.reason === 'failsafe' ? `<div class="alert hot">${ICONS.fire}<b>Temperatura critica rilevata — ventole forzate al massimo.</b></div>` : ''}
    <div class="glass card hero reveal">
      <div class="hero-main">
        <div class="hero-icon">${icon}</div>
        <div style="min-width:0">
          <small>${a.reason === 'game' ? 'Gioco rilevato' : 'Stato'}</small>
          <h2>${title}</h2>
          <p>${desc}</p>
        </div>
      </div>
      <div class="hero-side">
        <span class="badge ${ctrl ? 'live' : ''}">${ctrl ? ctrl + ' ventole controllate' : 'Controllo BIOS'}</span>
        <button class="btn small" onclick="go('${a.reason === 'game' ? 'games' : 'profiles'}')">${a.reason === 'game' ? 'Gestisci giochi' : 'Modifica profili'}</button>
      </div>
    </div>
    <div class="dash-grid">
      ${gaugeCard('cpu', 'Processore', st.cpuName, 'Carico', 'Potenza')}
      ${gaugeCard('gpu', 'Scheda video', st.gpuName, 'Carico', 'Potenza')}
      <div class="glass chart-card reveal" style="animation-delay:.12s">
        <div class="label">Temperature · ultimi 3 minuti
          <span class="legend"><span><i style="background:var(--cyan)"></i>CPU</span><span><i style="background:var(--pink)"></i>GPU</span></span></div>
        <canvas id="chart"></canvas>
      </div>
    </div>
    <h2>Ventole</h2>
    <div class="fan-grid">${visibleFans().map((f, i) => `
      <div class="glass fan-card reveal" data-id="${esc(f.id)}" style="animation-delay:${0.04 * i + .15}s">
        <div class="fan-top">
          <div class="fan-svg">${fanSvg(f.id)}</div>
          <div style="min-width:0">
            <div class="fan-name">${esc(f.name)}</div>
            <div class="fan-sub">${GROUPS[f.group] ?? f.group} · ${esc(f.hardware)}</div>
          </div>
        </div>
        <div class="row" style="justify-content:space-between">
          <div class="fan-rpm num"><b data-rpm="${esc(f.id)}">—</b><span>RPM</span></div>
          <span class="badge" data-mode="${esc(f.id)}"></span>
        </div>
        <div class="pct"><div class="bar"><i data-pctbar="${esc(f.id)}"></i></div><span class="num" data-pct="${esc(f.id)}"></span></div>
      </div>`).join('')}
    </div>
    <h2>Consumi</h2>
    <div class="glass card power-card reveal" id="powerCard">
      <div class="power-top">
        <div class="power-total">
          <small>Potenza del sistema</small>
          <div><b class="num" id="pwTotal">—</b><span>W</span></div>
          <div class="power-sub">Dalla presa ≈ <b class="num" id="pwWall">—</b> W <span class="fan-sub">· efficienza dell'alimentatore al
            <input type="number" id="pwEff" class="eff-input" min="50" max="99" value="${S.settings?.psuEfficiency ?? 90}" title="Efficienza del tuo alimentatore: circa 85 per Bronze, 90 per Gold, 92 per Platinum, 94 per Titanium">%</span></div>
        </div>
        <div class="power-side">
          <div class="stat"><small>Misurato dai sensori</small><b class="num" id="pwMeasured">—</b></div>
          <div class="stat"><small>Energia da avvio app</small><b class="num" id="pwEnergy">—</b></div>
        </div>
      </div>
      <div class="power-bar" id="pwBar"></div>
      <div class="power-list" id="pwList"></div>
      <p class="fan-sub" style="margin:14px 0 0">CPU e GPU sono letti dai sensori. Scheda madre, RAM, dischi e ventole non hanno sensori di potenza: i loro valori sono stime indicative, non misure: per i dischi riconosciuti si usano i consumi dichiarati dal produttore, per il resto valori tipici. Per il consumo reale serve un misuratore alla presa.</p>
    </div>`;
  liveUpdate();
}

const POWER_COLORS = { cpu: '#00e5ff', gpu: '#ff2e88', board: '#8b5cff', ram: '#3ddc97', storage: '#ffb020', fans: '#5ab8ff', other: '#8a94a6' };

function updatePower() {
  const p = S.state?.power, card = $('#powerCard');
  if (!card) return;
  if (!p) { card.classList.add('hidden'); return; }
  card.classList.remove('hidden');
  animateNumber($('#pwTotal'), p.dcTotal);
  $('#pwWall').textContent = fmt(p.wallEstimate);
  const eff = $('#pwEff');
  if (!eff.dataset.bound) {
    eff.dataset.bound = '1';
    eff.addEventListener('change', () => {
      const v = Math.max(50, Math.min(99, Math.round(+eff.value || 90)));
      eff.value = v;
      S.settings.psuEfficiency = v;
      api.send('setOptions', { options: { psuEfficiency: v } });
    });
  }
  if (document.activeElement !== eff) eff.value = Math.round(p.psuEfficiency * 100);
  const measured = p.items.filter(i => i.measured).reduce((a, i) => a + i.watts, 0);
  $('#pwMeasured').textContent = `${fmt(measured)} W · ${fmt(100 * measured / Math.max(1, p.dcTotal))}%`;
  $('#pwEnergy').textContent = p.sessionWh >= 1000 ? fmt(p.sessionWh / 1000, 2) + ' kWh' : fmt(p.sessionWh) + ' Wh';

  const bar = $('#pwBar'), list = $('#pwList');
  // Build once, then only resize, so widths animate smoothly.
  if (bar.childElementCount !== p.items.length) {
    bar.innerHTML = p.items.map(i => `<i data-pk="${i.key}" style="background:${POWER_COLORS[i.key] ?? '#8a94a6'}" title="${esc(i.name)}"></i>`).join('');
    list.innerHTML = p.items.map(i => `
      <div class="pw-row" data-pr="${i.key}">
        <span class="pw-dot" style="background:${POWER_COLORS[i.key] ?? '#8a94a6'}"></span>
        <div class="pw-name"><b>${esc(i.name)}</b><small>${esc(i.detail)}</small></div>
        <span class="badge ${i.measured ? 'live' : ''}">${i.measured ? 'Misurato' : 'Stimato'}</span>
        <b class="num pw-w"></b>
        <div class="pw-mini"><i style="background:${POWER_COLORS[i.key] ?? '#8a94a6'}"></i></div>
      </div>`).join('');
  }
  const max = Math.max(...p.items.map(i => i.watts), 1);
  for (const i of p.items) {
    const seg = $(`[data-pk="${i.key}"]`, bar);
    if (seg) seg.style.flexGrow = Math.max(0.001, i.watts);
    const row = $(`[data-pr="${i.key}"]`, list);
    if (row) {
      $('.pw-w', row).textContent = (i.measured ? '' : '≈ ') + fmt(i.watts) + ' W';
      $('.pw-mini i', row).style.width = (100 * i.watts / max) + '%';
    }
  }
}

function gaugeCard(key, label, name, l1, l2) {
  const r = 80, c = 2 * Math.PI * r, arc = c * 240 / 360;
  return `<div class="glass gauge-card reveal" style="animation-delay:${key === 'cpu' ? .04 : .08}s">
    <div class="label">${label}<b title="${esc(name)}">${esc(name)}</b></div>
    <div class="gauge" id="g-${key}">
      <svg viewBox="0 0 200 180">
        <defs><linearGradient id="gg-${key}" x1="0" x2="1"><stop offset="0" stop-color="${key === 'cpu' ? '#00e5ff' : '#ff2e88'}"/><stop offset="1" stop-color="#8b5cff"/></linearGradient></defs>
        <circle class="track" cx="100" cy="100" r="${r}" fill="none" stroke-width="14" stroke-linecap="round" stroke-dasharray="${arc} ${c}" transform="rotate(150 100 100)"/>
        <circle class="arc" cx="100" cy="100" r="${r}" fill="none" stroke="url(#gg-${key})" stroke-width="14" stroke-linecap="round" stroke-dasharray="0 ${c}" transform="rotate(150 100 100)" data-arc="${arc}" data-c="${c}"/>
        ${[0, 25, 50, 75, 100].map(p => { const ang = (150 + p / 100 * 240) * Math.PI / 180; return `<circle cx="${100 + 98 * Math.cos(ang)}" cy="${100 + 98 * Math.sin(ang)}" r="1.6" fill="#5b647d"/>`; }).join('')}
      </svg>
      <div class="value num"><b>—</b><span>°C</span><small></small></div>
    </div>
    <div class="gauge-stats">
      <div class="stat"><small>${l1}</small><b class="num" data-s="load">—</b><div class="bar"><i data-s="loadbar"></i></div></div>
      <div class="stat"><small>${l2}</small><b class="num" data-s="power">—</b><div class="bar"><i data-s="powbar"></i></div></div>
    </div>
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
  $('.value small', g).textContent = hotspot != null ? `Hotspot ${fmt(hotspot)}°` : '';
  const card = g.closest('.gauge-card');
  $('[data-s=load]', card).textContent = load == null ? '—' : fmt(load) + '%';
  $('[data-s=loadbar]', card).style.width = (load ?? 0) + '%';
  $('[data-s=power]', card).textContent = power == null ? '—' : fmt(power) + ' W';
  $('[data-s=powbar]', card).style.width = Math.min(100, (power ?? 0) / (key === 'cpu' ? 1.6 : 3.2)) + '%';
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
  ctx.font = '11px Segoe UI'; ctx.fillStyle = '#5b647d'; ctx.strokeStyle = 'rgba(255,255,255,.06)'; ctx.lineWidth = 1;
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
addEventListener('resize', () => S.page === 'dashboard' && drawChart());

/* ================= fans page ================= */
/* Applies a fan change locally at once (same rules as the host), then sends it: the echo then matches and nothing is redrawn. */
function sendFan(id, change) {
  const s = S.settings;
  if ('label' in change) { if (change.label) s.fanLabels[id] = change.label; else delete s.fanLabels[id]; }
  if ('group' in change) s.fanGroups[id] = change.group;
  if ('hidden' in change) { s.hiddenFans = s.hiddenFans.filter(x => x !== id); if (change.hidden) s.hiddenFans.push(id); }
  api.send('setFan', { id, ...change });
}

function renderFans() {
  const el = $('#page-fans'), st = S.state;
  if (!st) { el.innerHTML = '<div class="spinner"></div>'; return; }
  el.innerHTML = `
    <div class="head"><div><h1>Ventole</h1><p class="subtitle">Rinomina i canali, assegnali a un gruppo e usa <b>Identifica</b> per capire quale ventola è collegata a ogni header.</p></div></div>
    <div class="fan-list">${st.fans.map((f, i) => `
      <div class="glass fan-row reveal ${f.hidden ? 'hiddenfan' : ''}" style="animation-delay:${i * .03}s">
        <div class="fan-svg">${fanSvg(f.id)}</div>
        <div>
          <input type="text" value="${esc(f.name)}" data-label="${esc(f.id)}" placeholder="${esc(f.defaultName)}" style="width:100%">
          <div class="meta">${esc(f.hardware)} · ${esc(f.defaultName)} ${f.hasTach ? '' : '· <span style="color:var(--amber)">nessun segnale RPM</span>'} · ${fmt(f.min)}–${fmt(f.max)}%</div>
        </div>
        ${f.controllable ? `<select data-group="${esc(f.id)}">${Object.entries(GROUPS).map(([k, v]) => `<option value="${k}" ${f.group === k ? 'selected' : ''}>Gruppo ${v}</option>`).join('')}</select>`
          : `<span class="badge" title="Questa ventola espone la velocità ma non può essere comandata via software">Sola lettura</span>`}
        <div class="fan-live"><div class="fan-rpm num"><b data-rpm="${esc(f.id)}">—</b><span>RPM</span></div>
          <div class="pct"><div class="bar"><i data-pctbar="${esc(f.id)}"></i></div><span class="num" data-pct="${esc(f.id)}"></span></div></div>
        ${f.controllable ? `<button class="btn small" data-identify="${esc(f.id)}">${ICONS.bolt}Identifica</button>` : '<span></span>'}
        <label class="switch" title="Mostra nella dashboard"><input type="checkbox" data-hide="${esc(f.id)}" ${f.hidden ? '' : 'checked'}><span></span></label>
      </div>`).join('')}
    </div>`;
  $$('[data-label]', el).forEach(i => i.addEventListener('change', () => sendFan(i.dataset.label, { label: i.value.trim() })));
  $$('[data-group]', el).forEach(s => s.addEventListener('change', () => sendFan(s.dataset.group, { group: s.value })));
  $$('[data-hide]', el).forEach(c => c.addEventListener('change', () => {
    c.closest('.fan-row').classList.toggle('hiddenfan', !c.checked);
    sendFan(c.dataset.hide, { hidden: !c.checked });
  }));
  $$('[data-identify]', el).forEach(b => b.addEventListener('click', () => {
    api.send('identify', { id: b.dataset.identify });
    toast('Identificazione', 'Ventola al 100% per 6 secondi: ascolta quale accelera', '#ffb020', ICONS.bolt);
  }));
  liveUpdate();
}

/* ================= profiles ================= */
function renderProfiles(keepEditor) {
  const el = $('#page-profiles'), s = S.settings;
  if (!s) { el.innerHTML = '<div class="spinner"></div>'; return; }
  if (!S.draft) S.draft = clone(profileById(S.selProfile));
  const listHtml = s.profiles.map(p => `
    <div class="profile-item ${p.id === S.selProfile ? 'sel' : ''}" data-pid="${esc(p.id)}">
      <span class="sw" style="background:${p.color};color:${p.color}"></span>
      <span class="nm">${esc(p.name)}</span>
      ${s.defaultProfileId === p.id ? '<span class="tag">Desktop</span>' : ''}
    </div>`).join('') + `<button class="btn small" id="newProfile" style="margin:8px 4px 4px">${ICONS.plus}Nuovo profilo</button>`;

  if (keepEditor && $('#profileList')) { $('#profileList').innerHTML = listHtml; bindProfileList(); return; }

  el.innerHTML = `
    <div class="head"><div><h1>Profili</h1><p class="subtitle">Ogni profilo definisce come girano le ventole. Assegnali ai giochi o usane uno quando sei sul desktop.</p></div></div>
    <div class="profiles-layout">
      <div class="glass profile-list reveal" id="profileList">${listHtml}</div>
      <div class="glass editor reveal" id="editor" style="animation-delay:.06s"></div>
    </div>`;
  bindProfileList();
  renderEditor();
}

function bindProfileList() {
  $$('#profileList [data-pid]').forEach(it => it.addEventListener('click', () => {
    if (S.dirty && !confirm('Ci sono modifiche non salvate. Scartarle?')) return;
    S.selProfile = it.dataset.pid; S.draft = clone(profileById(S.selProfile)); S.dirty = false; S.target = 'g:cpu';
    renderProfiles(true); renderEditor();
  }));
  $('#newProfile').addEventListener('click', () => {
    if (S.dirty && !confirm('Ci sono modifiche non salvate. Scartarle?')) return;
    const base = clone(profileById('gaming') ?? S.settings.profiles[0]);
    const p = { ...base, id: Math.random().toString(36).slice(2, 10), name: 'Nuovo profilo', builtIn: false, color: COLORS[Math.floor(Math.random() * 6)] };
    S.selProfile = p.id; S.draft = p; S.dirty = true;
    api.send('saveProfile', { profile: p });
    S.dirty = false;
  });
}

function currentRule(create) {
  const d = S.draft, [kind, key] = [S.target.slice(0, 1), S.target.slice(2)];
  const bag = kind === 'g' ? (d.groups ??= {}) : (d.fans ??= {});
  if (!bag[key] && create) bag[key] = { mode: 'bios', fixed: 50, source: defaultSource(key), points: PRESETS['Bilanciata'].map(([t, p]) => ({ t, p })) };
  return bag[key];
}
function defaultSource(key) {
  const g = S.target.startsWith('g:') ? key : (S.state?.fans.find(f => f.id === key)?.group ?? 'cpu');
  return g === 'gpu' ? 'virtual/gpu' : g === 'case' ? 'virtual/max' : 'virtual/cpu';
}
function markDirty() { S.dirty = true; const b = $('#saveProfile'); if (b) b.disabled = false; }

const modeName = r => !r ? 'BIOS' : ({ bios: 'BIOS', fixed: `Fissa ${fmt(r.fixed)}%`, curve: 'Curva' })[r.mode];
function groupRpm(g) {
  const r = (S.state?.fans ?? []).filter(f => f.controllable && f.group === g && f.hasTach && f.rpm != null).map(f => f.rpm);
  return r.length ? ` · ${Math.round(r.reduce((a, b) => a + b, 0) / r.length)} RPM` : '';
}
/* The text under a target, e.g. "Curva" or "eredita": updated in place when the mode changes. */
function targetSub(key) {
  const d = S.draft, id = key.slice(2);
  if (key.startsWith('g:')) return modeName(d.groups?.[id]) + groupRpm(id);
  return d.fans?.[id] ? modeName(d.fans[id]) : 'eredita';
}
function updateTargetSub() {
  const t = document.querySelector(`#editor [data-target="${CSS.escape(S.target)}"] .tsub`);
  if (t) t.textContent = targetSub(S.target);
}

function renderEditor() {
  const ed = $('#editor'), d = S.draft;
  if (!ed || !d) return;
  const ro = d.builtIn;
  const isDefault = S.settings.defaultProfileId === d.id;
  const fans = S.state?.fans ?? [];
  const tgt = (key, title, sub, ovr, fanId) => `<div class="target ${S.target === key ? 'on' : ''} ${ovr ? 'ovr' : ''}" data-target="${esc(key)}"><b>${esc(title)}</b><small><span class="tsub">${esc(sub)}</span>${fanId ? ` · <span class="num" data-rpm="${esc(fanId)}">—</span> RPM` : ''}</small></div>`;

  ed.innerHTML = `
    <div class="editor-head">
      <span class="sw" style="width:18px;height:18px;border-radius:6px;background:${d.color};box-shadow:0 0 14px ${d.color}"></span>
      <input type="text" id="pName" value="${esc(d.name)}" ${ro ? 'disabled' : ''}>
      ${ro ? '' : `<div class="swatches">${COLORS.map(c => `<i style="background:${c};color:${c}" class="${c === d.color ? 'on' : ''}" data-color="${c}"></i>`).join('')}</div>`}
    </div>
    ${ro ? `<div class="bios-box">${ICONS.bios}<div><b>Profilo BIOS</b></div><p>GameFans non tocca le ventole: valgono le curve impostate nel BIOS (Smart Fan).<br>È il comportamento predefinito quando non giochi.</p></div>` : `
    <div class="targets">
      ${Object.entries(GROUPS).map(([k, v]) => tgt('g:' + k, 'Gruppo ' + v, modeName(d.groups?.[k]) + groupRpm(k))).join('')}
      ${fans.length ? '<div class="targets-label">Personalizza singola ventola</div>' : ''}
      ${fans.filter(f => !f.hidden && f.controllable).map(f => tgt('f:' + f.id, f.name, d.fans?.[f.id] ? modeName(d.fans[f.id]) : 'eredita', true, f.id)).join('')}
    </div>
    <div id="ruleBox"></div>`}
    <div class="editor-foot">
      <div class="row">
        ${isDefault ? '<span class="badge live">Profilo desktop attivo</span>' : `<button class="btn" id="setDefault">${ICONS.desk}Usa quando non giochi</button>`}
      </div>
      <div class="row">
        <button class="btn" id="dupProfile">Duplica</button>
        ${ro ? '' : `<button class="btn danger" id="delProfile">${ICONS.trash}Elimina</button>
        <button class="btn primary" id="saveProfile" ${S.dirty ? '' : 'disabled'}>Salva profilo</button>`}
      </div>
    </div>`;

  $('#pName')?.addEventListener('input', e => { d.name = e.target.value; markDirty(); });
  $$('[data-color]', ed).forEach(c => c.addEventListener('click', () => {
    d.color = c.dataset.color; markDirty();
    $$('[data-color]', ed).forEach(x => x.classList.toggle('on', x === c));
    for (const sw of [$('.editor-head > .sw', ed), $('#profileList .profile-item.sel .sw')])
      if (sw) { sw.style.background = d.color; sw.style.boxShadow = `0 0 14px ${d.color}`; }
  }));
  $$('[data-target]', ed).forEach(t => t.addEventListener('click', () => {
    S.target = t.dataset.target;
    $$('[data-target]', ed).forEach(x => x.classList.toggle('on', x === t));
    renderRule();
  }));
  $('#setDefault')?.addEventListener('click', () => api.send('setDefaultProfile', { id: d.id }));
  $('#saveProfile')?.addEventListener('click', () => {
    api.send('saveProfile', { profile: d }); S.dirty = false;
    toast('Profilo salvato', d.name, d.color, ICONS.bolt);
  });
  $('#delProfile')?.addEventListener('click', () => {
    if (!confirm(`Eliminare il profilo "${d.name}"? I giochi che lo usano torneranno al BIOS.`)) return;
    api.send('deleteProfile', { id: d.id }); S.dirty = false; S.selProfile = null; S.draft = null;
  });
  $('#dupProfile').addEventListener('click', () => {
    const p = { ...clone(d), id: Math.random().toString(36).slice(2, 10), name: d.name + ' (copia)', builtIn: false };
    if (d.builtIn) p.groups = {};
    S.selProfile = p.id; S.draft = p; S.dirty = false;
    api.send('saveProfile', { profile: p });
  });
  if (!ro) renderRule();
}

function renderRule() {
  const box = $('#ruleBox'); if (!box) return;
  const isFan = S.target.startsWith('f:');
  const rule = currentRule(false);
  const mode = rule ? rule.mode : (isFan ? 'inherit' : 'bios');
  const modes = isFan ? [['inherit', 'Eredita'], ['bios', 'BIOS'], ['fixed', 'Fissa'], ['curve', 'Curva']] : [['bios', 'BIOS'], ['fixed', 'Fissa'], ['curve', 'Curva']];

  let body = '';
  if (mode === 'inherit') {
    const g = S.state?.fans.find(f => f.id === S.target.slice(2))?.group ?? 'cpu';
    body = `<div class="bios-box">Questa ventola segue la regola del <b>gruppo ${GROUPS[g]}</b>.<br>Scegli un'altra modalità per personalizzarla.</div>`;
  } else if (mode === 'bios') {
    body = `<div class="bios-box">${ICONS.bios}<div>Controllo lasciato al <b>BIOS</b> con questo profilo.</div></div>`;
  } else if (mode === 'fixed') {
    body = `<div class="fixed-box"><div class="bigval num" id="fixedVal">${fmt(rule.fixed)}%</div>
      <input type="range" min="0" max="100" value="${rule.fixed}" id="fixedRange" style="margin-top:16px"></div>`;
  } else {
    body = `<div class="rule-grid">
      <div><div class="curve-wrap"><svg class="curve" id="curve" viewBox="0 0 640 340"></svg></div>
        <div class="curve-hint">Trascina i punti · doppio clic per aggiungere · clic destro per rimuovere</div></div>
      <div class="rule-side">
        <div class="field"><label>Sensore di temperatura</label><select id="srcSel">${sourceOptions(rule.source)}</select></div>
        <div class="field"><label>Aggressività</label>
          <div class="aggr">
            <button class="btn" data-aggr="-1" title="Curva più silenziosa (−5%)">−</button>
            <div class="aggr-meter"><i id="aggrFill"></i></div>
            <button class="btn" data-aggr="1" title="Curva più aggressiva (+5%)">+</button>
          </div></div>
        <div class="field"><label>Curve predefinite</label><div class="preset-row">${Object.keys(PRESETS).map(k => `<button class="btn small" data-preset="${k}">${k}</button>`).join('')}</div></div>
        <div class="stat"><small>Temperatura attuale</small><b class="num" id="nowTemp">—</b></div>
        <div class="stat"><small>Velocità risultante</small><b class="num" id="nowPct">—</b></div>
      </div></div>`;
  }
  box.innerHTML = `<div class="row" style="margin-bottom:16px"><div class="seg">${modes.map(([k, v]) => `<button data-mode-set="${k}" class="${k === mode ? 'on' : ''}">${v}</button>`).join('')}</div></div>${body}`;

  $$('[data-mode-set]', box).forEach(b => b.addEventListener('click', () => {
    const m = b.dataset.modeSet;
    if (m === 'inherit') delete S.draft.fans[S.target.slice(2)];
    else currentRule(true).mode = m;
    markDirty(); updateTargetSub(); renderRule();
  }));
  // Always resolve the rule at event time: the draft can be replaced after a save.
  $('#fixedRange')?.addEventListener('input', e => { currentRule(true).fixed = +e.target.value; $('#fixedVal').textContent = e.target.value + '%'; markDirty(); });
  $('#srcSel')?.addEventListener('change', e => { currentRule(true).source = e.target.value; markDirty(); updateCurveNow(); });
  $$('[data-preset]', box).forEach(b => b.addEventListener('click', () => { currentRule(true).points = PRESETS[b.dataset.preset].map(([t, p]) => ({ t, p })); markDirty(); drawCurve(); }));
  $$('[data-aggr]', box).forEach(b => b.addEventListener('click', () => {
    const rule = currentRule(true);
    const d = +b.dataset.aggr * 5;
    // Each point moves by 5% and stops on its own at 0% or 100%.
    const before = rule.points.map(p => p.p).join();
    rule.points.forEach(p => p.p = Math.max(0, Math.min(100, Math.round(p.p + d))));
    if (rule.points.map(p => p.p).join() === before) {
      toast('Limite raggiunto', d > 0 ? 'La curva è già al massimo' : 'La curva è già al minimo', '#ffb020', ICONS.bolt);
      return;
    }
    markDirty(); drawCurve();
  }));
  if (mode === 'curve') { drawCurve(); bindCurve(); }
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
const CV = { w: 640, h: 340, l: 44, r: 16, t: 16, b: 30, tmin: 20, tmax: 100 };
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
  const svg = $('#curve'), rule = currentRule(false); if (!svg || !rule) return;
  rule.points.sort((a, b) => a.t - b.t);
  const pts = rule.points;
  const fill = $('#aggrFill');
  if (fill && pts.length) fill.style.width = Math.round(pts.reduce((a, p) => a + p.p, 0) / pts.length) + '%';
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
    ${pts.map((p, i) => `<circle class="pt ${i === dragIdx ? 'drag' : ''}" data-i="${i}" cx="${cx(p.t)}" cy="${cy(p.p)}" r="7"/>`).join('')}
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
  const g = $('#nowG'), rule = currentRule(false);
  if (!g || !rule || rule.mode !== 'curve') return;
  const t = sourceTemp(rule.source);
  if (t == null) { g.innerHTML = ''; return; }
  const p = evalCurve(rule.points, t), x = cx(Math.max(CV.tmin, Math.min(CV.tmax, t)));
  g.innerHTML = `<line class="now-line" x1="${x}" x2="${x}" y1="${CV.t}" y2="${CV.h - CV.b}"/><circle class="now-dot" cx="${x}" cy="${cy(p)}" r="6"/>`;
  $('#nowTemp').textContent = fmt(t, 1) + ' °C';
  $('#nowPct').textContent = fmt(p) + ' %';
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
    const rule = currentRule(false), pts = rule.points, { x, y } = svgPoint(svg, e);
    const lo = dragIdx > 0 ? pts[dragIdx - 1].t + 1 : CV.tmin, hi = dragIdx < pts.length - 1 ? pts[dragIdx + 1].t - 1 : CV.tmax;
    pts[dragIdx].t = Math.round(Math.max(lo, Math.min(hi, ct(x))));
    pts[dragIdx].p = Math.round(Math.max(0, Math.min(100, cp(y))));
    markDirty(); drawCurve();
    const tip = $('#tip'); tip.setAttribute('x', cx(pts[dragIdx].t)); tip.setAttribute('y', cy(pts[dragIdx].p) - 16);
    tip.textContent = `${pts[dragIdx].t}° → ${pts[dragIdx].p}%`;
  });
  const end = () => { if (dragIdx >= 0) { dragIdx = -1; drawCurve(); } };
  svg.addEventListener('pointerup', end); svg.addEventListener('pointercancel', end);
  svg.addEventListener('dblclick', e => {
    const rule = currentRule(false), { x, y } = svgPoint(svg, e);
    const t = Math.round(ct(x)), p = Math.round(cp(y));
    if (t < CV.tmin || t > CV.tmax || rule.points.some(q => Math.abs(q.t - t) < 2)) return;
    rule.points.push({ t, p: Math.max(0, Math.min(100, p)) }); markDirty(); drawCurve();
  });
  svg.addEventListener('contextmenu', e => {
    e.preventDefault();
    const c = e.target.closest('.pt'), rule = currentRule(false);
    if (!c || rule.points.length <= 2) return;
    rule.points.splice(+c.dataset.i, 1); markDirty(); drawCurve();
  });
}

/* ================= games ================= */
function profileSelect(sel, attr) {
  return `<select ${attr}>${S.settings.profiles.map(p => `<option value="${esc(p.id)}" ${p.id === sel ? 'selected' : ''}>${esc(p.name)}</option>`).join('')}</select>`;
}
function gameIcon(src) { return `<div class="game-icon">${src ? `<img src="${src}">` : ICONS.game}</div>`; }
function saveGames(games) { S.settings.games = games; api.send('saveGames', { games }); }

function renderGames() {
  const el = $('#page-games'), s = S.settings;
  if (!s) { el.innerHTML = '<div class="spinner"></div>'; return; }
  const running = new Set((S.state?.runningGames ?? []).map(x => x.toLowerCase()));
  el.innerHTML = `
    <div class="head">
      <div><h1>Giochi</h1><p class="subtitle">Quando uno di questi giochi è in esecuzione, GameFans attiva il suo profilo. All'uscita torna al profilo desktop.</p></div>
      <div class="row">
        <button class="btn" id="addSteam">${ICONS.steam}Scansiona Steam</button>
        <button class="btn" id="addRunning">${ICONS.win}Dai processi aperti</button>
        <button class="btn primary" id="addBrowse">${ICONS.folder}Sfoglia .exe</button>
      </div>
    </div>
    ${s.games.length ? `<div class="game-grid">${s.games.map((g, i) => `
      <div class="glass game-card reveal ${running.has(g.exe.toLowerCase()) ? 'running' : ''} ${g.enabled ? '' : 'disabled'}" style="animation-delay:${i * .04}s">
        <div class="game-top">
          ${gameIcon(S.icons[g.exe])}
          <div style="min-width:0;flex:1">
            <div class="game-name">${esc(g.name)}</div>
            <div class="game-exe">${esc(g.exe)}</div>
          </div>
          ${running.has(g.exe.toLowerCase()) ? '<span class="badge live">In esecuzione</span>' : ''}
        </div>
        <div class="game-ctl">
          ${profileSelect(g.profileId, `data-gprof="${i}"`)}
          <label class="switch" title="Attivo"><input type="checkbox" data-gen="${i}" ${g.enabled ? 'checked' : ''}><span></span></label>
        </div>
        <div class="row" style="justify-content:space-between">
          <span class="fan-sub">Priorità ${i + 1}</span>
          <div class="row">
            ${i ? `<button class="btn small" data-gup="${i}" title="Aumenta priorità">${ICONS.up}</button>` : ''}
            <button class="btn small danger" data-gdel="${i}">${ICONS.trash}</button>
          </div>
        </div>
      </div>`).join('')}</div>`
    : `<div class="glass empty reveal">${ICONS.game}<h3>Nessun gioco collegato</h3><p>Aggiungi i tuoi giochi da Steam, dai processi aperti o scegliendo il file .exe.</p></div>`}`;

  const games = () => clone(S.settings.games);
  $$('[data-gprof]', el).forEach(x => x.addEventListener('change', () => { const g = games(); g[+x.dataset.gprof].profileId = x.value; saveGames(g); }));
  $$('[data-gen]', el).forEach(x => x.addEventListener('change', () => { const g = games(); g[+x.dataset.gen].enabled = x.checked; saveGames(g); }));
  $$('[data-gdel]', el).forEach(x => x.addEventListener('click', () => { const g = games(); g.splice(+x.dataset.gdel, 1); saveGames(g); }));
  $$('[data-gup]', el).forEach(x => x.addEventListener('click', () => { const g = games(), i = +x.dataset.gup;[g[i - 1], g[i]] = [g[i], g[i - 1]]; saveGames(g); }));
  $('#addSteam').addEventListener('click', pickSteam);
  $('#addRunning').addEventListener('click', pickRunning);
  $('#addBrowse').addEventListener('click', async () => {
    const r = await api.request('browseExe');
    if (r) addGame({ exe: r.exe, name: r.name, path: r.path });
  });
}

function defaultGameProfile() { return profileById('gaming') ? 'gaming' : S.settings.profiles.find(p => !p.builtIn)?.id ?? 'bios'; }
function hasGame(exe) { return S.settings.games.some(g => g.exe.toLowerCase() === exe.toLowerCase()); }
function addGame({ exe, name, path, profileId }) {
  if (hasGame(exe)) { toast('Già presente', name, '#ffb020', ICONS.game); return; }
  saveGames([...clone(S.settings.games), { exe, name, path, profileId: profileId ?? defaultGameProfile(), enabled: true }]);
  toast('Gioco aggiunto', name, '#3ddc97', ICONS.game);
}

function modal(html) {
  $('#modalBody').classList.remove('wide');
  $('#modalBody').innerHTML = html + `<div class="row" style="justify-content:flex-end;margin-top:16px"><button class="btn" id="modalClose">Chiudi</button></div>`;
  $('#modal').classList.remove('hidden');
  $('#modalClose').addEventListener('click', closeModal);
}
function closeModal() { $('#modal').classList.add('hidden'); render(); }
$('#modal').addEventListener('click', e => { if (e.target.id === 'modal') closeModal(); });

async function pickSteam() {
  modal(`<h3>Giochi Steam installati</h3><p class="subtitle" style="margin:0">Scegli l'eseguibile corretto e il profilo da usare.</p><div class="list"><div class="spinner"></div></div>`);
  const list = await api.request('scanSteam') ?? [];
  const box = $('#modalBody .list'); if (!box) return;
  box.innerHTML = list.length ? list.map((g, i) => `
    <div class="pick">
      ${gameIcon(g.icon)}
      <div class="info"><b>${esc(g.name)}</b>
        <select data-sexe="${i}" style="width:100%;margin-top:6px">${g.exes.map(e => `<option value="${esc(e.exe)}|${esc(e.path)}">${esc(e.exe)} · ${(e.size / 1048576).toFixed(0)} MB</option>`).join('')}</select></div>
      ${profileSelect(defaultGameProfile(), `data-sprof="${i}"`)}
      <button class="btn small primary" data-sadd="${i}" ${g.exes.some(e => hasGame(e.exe)) ? 'disabled' : ''}>${g.exes.some(e => hasGame(e.exe)) ? 'Aggiunto' : 'Aggiungi'}</button>
    </div>`).join('') : '<div class="empty">Nessun gioco Steam trovato.</div>';
  $$('[data-sadd]', box).forEach(b => b.addEventListener('click', () => {
    const i = b.dataset.sadd, [exe, path] = $(`[data-sexe="${i}"]`, box).value.split('|');
    addGame({ exe, path, name: list[i].name, profileId: $(`[data-sprof="${i}"]`, box).value });
    b.disabled = true; b.textContent = 'Aggiunto';
  }));
}

async function pickRunning() {
  modal(`<h3>Applicazioni aperte</h3><p class="subtitle" style="margin:0">Avvia il gioco, poi selezionalo qui.</p><div class="list"><div class="spinner"></div></div>`);
  const list = await api.request('runningApps') ?? [];
  const box = $('#modalBody .list'); if (!box) return;
  box.innerHTML = list.length ? list.map((a, i) => `
    <div class="pick">
      ${gameIcon(a.icon)}
      <div class="info"><b>${esc(a.title)}</b><div class="game-exe">${esc(a.exe)}</div></div>
      ${profileSelect(defaultGameProfile(), `data-rprof="${i}"`)}
      <button class="btn small primary" data-radd="${i}" ${hasGame(a.exe) ? 'disabled' : ''}>${hasGame(a.exe) ? 'Aggiunto' : 'Aggiungi'}</button>
    </div>`).join('') : '<div class="empty">Nessuna finestra trovata.</div>';
  $$('[data-radd]', box).forEach(b => b.addEventListener('click', () => {
    const a = list[b.dataset.radd];
    addGame({ exe: a.exe, path: a.path, name: a.title, profileId: $(`[data-rprof="${b.dataset.radd}"]`, box).value });
    b.disabled = true; b.textContent = 'Aggiunto';
  }));
}

/* ================= RGB ================= */
const RGB_HW_MODES = [
  ['off', 'Spento'], ['static', 'Statico'], ['breathing', 'Respiro'], ['flash', 'Lampeggio'], ['doubleflash', 'Doppio lampo'], ['cycle', 'Ciclo colori'],
];
const RGB_SW_MODES = [
  ['rainbow', 'Arcobaleno'], ['wave', 'Onda'], ['gradient', 'Sfumatura'], ['comet', 'Cometa'], ['temperature', 'Temperatura'], ['profile', 'Colore profilo'],
];
const RGB_SWATCHES = ['#FF0000', '#FF7A00', '#FFD400', '#3DDC97', '#00E5FF', '#0050FF', '#8B5CFF', '#FF2E88', '#FFFFFF'];
let rgbSendTimer = null;
const rgbDirty = new Set();

function rgbZoneCfg(id) {
  const zones = (S.settings.rgb.zones ??= []);
  let z = zones.find(x => x.id === id);
  if (!z) { z = { id, mode: 'static', color: '#00E5FF', color2: '#FF2E88', brightness: 100, speed: 5, ledCount: 30, tempSource: 'cpu' }; zones.push(z); }
  return z;
}

function rgbZones() { return S.rgb?.zones ?? []; }

/* Change one setting; in sync mode it applies to every zone (LED count stays per header). */
function rgbChange(zoneId, key, value) {
  const targets = S.settings.rgb.sync && key !== 'ledCount' ? rgbZones().map(z => z.id) : [zoneId];
  for (const id of targets) { rgbZoneCfg(id)[key] = value; rgbDirty.add(id); }
  clearTimeout(rgbSendTimer);
  rgbSendTimer = setTimeout(() => {
    api.send('setRgbZones', { zones: [...rgbDirty].map(id => rgbZoneCfg(id)) });
    rgbDirty.clear();
  }, 120);
}

function renderRgb() {
  const el = $('#page-rgb'), s = S.settings, st = S.rgb;
  if (!s) { el.innerHTML = '<div class="spinner"></div>'; return; }
  const r = s.rgb;
  const zones = rgbZones();
  let body;
  if (!r.enabled) {
    body = `<div class="glass empty reveal">${ICONS.bolt}<h3>Controllo RGB disattivato</h3>
      <p>Finché è spento, GameFans non tocca l'illuminazione: resta quella del BIOS o del software Gigabyte.<br>Le modifiche non vengono mai salvate nel controller: allo spegnimento del PC torna l'illuminazione di prima.</p>
      <button class="btn primary" id="rgbEnable">Attiva il controllo RGB</button></div>`;
  } else if (!st?.available) {
    body = `<div class="alert err"><div><b>Controller RGB non disponibile.</b> ${esc(st?.error ?? 'Ricerca in corso…')}
      <br><small>Se è aperto GIGABYTE Control Center (o RGB Fusion), chiudilo: un solo programma alla volta può comandare i LED.</small></div></div>`;
  } else {
    const cards = r.sync
      ? [rgbCard({ id: zones[0].id, name: 'Tutte le zone', addressable: zones.some(z => z.addressable), all: zones })]
      : zones.map(z => rgbCard(z));
    body = `
      ${st.windowsLighting ? `<div class="alert warn" style="justify-content:space-between;gap:16px"><div><b>L'Illuminazione dinamica di Windows sta comandando questi LED</b> e sovrascrive i colori di GameFans.
        <br><small>Nelle Impostazioni di Windows apri il controller Gigabyte (IT5701) e disattiva "Usa Illuminazione dinamica su questo dispositivo". GameFans riprende il controllo da solo entro pochi secondi.</small></div>
        <button class="btn primary small" id="rgbWinSettings">Apri Illuminazione dinamica</button></div>` : ''}
      <div class="glass card rgb-device reveal">
        <div><small>Controller</small><b>${esc(st.product)}</b></div>
        <div><small>Firmware</small><b>${esc(st.firmware)}</b></div>
        <div><small>Zone</small><b>${zones.length}</b></div>
        <div class="row" style="margin-left:auto"><span class="fan-sub">Stesse impostazioni per tutte le zone</span>
          <label class="switch"><input type="checkbox" id="rgbSync" ${r.sync ? 'checked' : ''}><span></span></label></div>
      </div>
      <div class="rgb-cards">${cards.join('')}</div>`;
  }

  el.innerHTML = `
    <div class="head"><div><h1>RGB</h1><p class="subtitle">LED della scheda madre e di tutto ciò che è collegato ai suoi header RGB e ARGB.</p></div>
      <label class="switch" style="transform:scale(1.25)"><input type="checkbox" id="rgbMaster" ${r.enabled ? 'checked' : ''}><span></span></label></div>
    ${body}`;

  $('#rgbMaster', el).addEventListener('change', e => { r.enabled = e.target.checked; api.send('setRgb', { options: { enabled: r.enabled } }); renderRgb(); });
  $('#rgbWinSettings', el)?.addEventListener('click', () => api.send('openLightingSettings'));
  $('#rgbEnable', el)?.addEventListener('click', () => { r.enabled = true; api.send('setRgb', { options: { enabled: true } }); renderRgb(); });
  $('#rgbSync', el)?.addEventListener('change', e => {
    r.sync = e.target.checked;
    api.send('setRgb', { options: { sync: r.sync } });
    if (r.sync && zones.length) {
      // Align every zone on the first one.
      const first = rgbZoneCfg(zones[0].id);
      for (const k of ['mode', 'color', 'color2', 'brightness', 'speed', 'tempSource']) rgbChange(zones[0].id, k, first[k]);
    }
    renderRgb();
  });
  bindRgbCards(el);
}

function rgbCard(z) {
  const c = rgbZoneCfg(z.id);
  const sw = RGB_SW_MODES.some(m => m[0] === c.mode);
  const usesColor = !['off', 'cycle', 'rainbow', 'temperature', 'profile'].includes(c.mode);
  const usesColor2 = ['wave', 'gradient', 'comet'].includes(c.mode);
  const usesSpeed = !['off', 'static', 'gradient', 'temperature'].includes(c.mode) || (c.mode === 'gradient' && !z.addressable);
  const chips = list => list.map(([k, v]) => `<button class="chip ${c.mode === k ? 'on' : ''}" data-rmode="${k}">${v}</button>`).join('');
  const colorRow = (key, label) => `<div class="field"><label>${label}</label><div class="rgb-colors">
      <label class="color-pick" style="background:${c[key]}"><input type="color" value="${c[key]}" data-rcolor="${key}"></label>
      ${RGB_SWATCHES.map(h => `<i class="sw-dot ${c[key].toUpperCase() === h ? 'on' : ''}" style="background:${h}" data-rsw="${key}" data-hex="${h}"></i>`).join('')}
    </div></div>`;
  const ledZones = (z.all ?? [z]).filter(x => x.addressable);

  return `<div class="glass card rgb-card reveal" data-rzone="${esc(z.id)}">
    <div class="rgb-card-head"><div><b>${esc(z.name)}</b><small>${z.all ? z.all.map(x => esc(x.name)).join(' · ') : z.addressable ? 'Striscia indirizzabile (ARGB 5V)' : 'Striscia RGB 12V (un colore)'}</small></div>
      ${sw ? '<span class="badge live">Animato dall\'app</span>' : '<span class="badge">Effetto del controller</span>'}</div>
    <div class="strip" data-strip="${esc(z.id)}" data-n="${z.addressable ? Math.min(60, c.ledCount) : 12}" data-solid="${z.addressable ? 0 : 1}"></div>
    <div class="field"><label>Effetti del controller</label><div class="chips">${chips(RGB_HW_MODES)}</div></div>
    <div class="field"><label>Effetti animati ${z.addressable ? '' : '<span class="fan-sub">(su RGB 12V tutta la striscia ha lo stesso colore)</span>'}</label><div class="chips">${chips(RGB_SW_MODES)}</div></div>
    <div class="rgb-grid">
      ${usesColor ? colorRow('color', usesColor2 ? 'Colore 1' : 'Colore') : ''}
      ${usesColor2 ? colorRow('color2', 'Colore 2') : ''}
      ${c.mode === 'temperature' ? `<div class="field"><label>Temperatura di riferimento</label><select data-rtemp>
          <option value="cpu" ${c.tempSource === 'cpu' ? 'selected' : ''}>CPU</option><option value="gpu" ${c.tempSource === 'gpu' ? 'selected' : ''}>GPU</option>
          <option value="max" ${c.tempSource === 'max' ? 'selected' : ''}>La più calda</option></select>
          <p class="fan-sub" style="margin:8px 0 0">Blu sotto 35°, verde intorno ai 60°, rosso oltre 85°.</p></div>` : ''}
      ${c.mode === 'profile' ? '<p class="fan-sub">Usa il colore del profilo ventole attivo: cambia da solo quando parte un gioco.</p>' : ''}
      ${['rainbow', 'cycle'].includes(c.mode) ? '<p class="fan-sub">Questo effetto passa da solo per tutti i colori. Per sceglierne uno usa Statico, Respiro, Lampeggio, Onda, Sfumatura o Cometa.</p>' : ''}
      ${c.mode !== 'off' ? `<div class="ov-slider"><div class="row" style="justify-content:space-between"><span>Intensità</span><b class="num" data-rv="brightness">${c.brightness}%</b></div>
        <input type="range" min="0" max="100" value="${c.brightness}" data-rr="brightness" data-unit="%"></div>` : ''}
      ${usesSpeed ? `<div class="ov-slider"><div class="row" style="justify-content:space-between"><span>Velocità</span><b class="num" data-rv="speed">${c.speed}</b></div>
        <input type="range" min="1" max="10" value="${c.speed}" data-rr="speed" data-unit=""></div>` : ''}
      ${ledZones.map(lz => { const lc = rgbZoneCfg(lz.id); return `<div class="ov-slider"><div class="row" style="justify-content:space-between"><span>LED su ${esc(lz.name)}</span><b class="num" data-rv="led-${esc(lz.id)}">${lc.ledCount}</b></div>
        <input type="range" min="1" max="${Math.min(lz.maxLeds, 300)}" value="${lc.ledCount}" data-rled="${esc(lz.id)}"></div>`; }).join('')}
    </div>
  </div>`;
}

function bindRgbCards(el) {
  $$('.rgb-card', el).forEach(bindRgbCard);
}

/* Only the card of the zone that changed is rebuilt (its controls depend on the mode); the page stays as it is. */
function refreshRgbCard(card) {
  const zones = rgbZones();
  const z = S.settings.rgb.sync
    ? { id: zones[0].id, name: 'Tutte le zone', addressable: zones.some(x => x.addressable), all: zones }
    : zones.find(x => x.id === card.dataset.rzone);
  if (!z) return;
  const tmp = document.createElement('div');
  tmp.innerHTML = rgbCard(z);
  const fresh = tmp.firstElementChild;
  fresh.classList.remove('reveal'); // no entrance animation: that would look like a flash
  card.replaceWith(fresh);
  bindRgbCard(fresh);
}

/* Colour swatch: repaint the picker in place. */
function paintSwatch(d, hex) {
  const row = d.closest('.field');
  row.querySelector('.color-pick').style.background = hex;
  row.querySelector('input[type=color]').value = hex;
  row.querySelectorAll('.sw-dot').forEach(x => x.classList.toggle('on', x === d));
}

function bindRgbCard(card) {
  {
    const id = card.dataset.rzone;
    $$('[data-rmode]', card).forEach(b => b.addEventListener('click', () => { rgbChange(id, 'mode', b.dataset.rmode); refreshRgbCard(card); }));
    $$('[data-rcolor]', card).forEach(i => i.addEventListener('input', () => {
      i.parentElement.style.background = i.value;
      rgbChange(id, i.dataset.rcolor, i.value.toUpperCase());
    }));
    $$('[data-rsw]', card).forEach(d => d.addEventListener('click', () => { rgbChange(id, d.dataset.rsw, d.dataset.hex); paintSwatch(d, d.dataset.hex); }));
    $$('[data-rr]', card).forEach(r => r.addEventListener('input', () => {
      $(`[data-rv="${r.dataset.rr}"]`, card).textContent = r.value + r.dataset.unit;
      rgbChange(id, r.dataset.rr, +r.value);
    }));
    $$('[data-rled]', card).forEach(r => r.addEventListener('input', () => {
      $(`[data-rv="led-${r.dataset.rled}"]`, card).textContent = r.value;
      rgbChange(r.dataset.rled, 'ledCount', +r.value);
      const strip = $('[data-strip]', card);
      if (strip && strip.dataset.solid === '0') { strip.dataset.n = Math.min(60, +r.value); strip.innerHTML = ''; }
    }));
    $('[data-rtemp]', card)?.addEventListener('change', e => rgbChange(id, 'tempSource', e.target.value));
  }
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
  if (uiActive && S.page === 'rgb' && now - lastRgbFrame >= 32) {
    lastRgbFrame = now;
    const t = now / 1000;
    $$('#page-rgb [data-strip]').forEach(strip => {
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

/* ================= stutter log ================= */
async function loadStutters() {
  S.stutters = await api.request('stutterLog') ?? [];
  renderStutterSummary();
}

function stutterTime(iso) {
  const d = new Date(iso), today = new Date();
  const time = d.toLocaleTimeString('it-IT', { hour: '2-digit', minute: '2-digit', second: '2-digit' });
  return d.toDateString() === today.toDateString() ? time : d.toLocaleDateString('it-IT', { day: '2-digit', month: '2-digit' }) + ' ' + time;
}

function renderStutterSummary() {
  const box = $('#stutterSummary'); if (!box) return;
  const list = S.stutters ?? [];
  if (!list.length) {
    box.innerHTML = `<div class="fan-sub">Nessuno scatto registrato. Gioca normalmente: qui comparirà ogni problema rilevato con la sua causa probabile.</div>`;
    return;
  }
  // Most frequent causes, ignoring "no evident cause".
  const counts = {};
  for (const e of list) for (const c of e.causes.slice(0, 1)) counts[c.title] = (counts[c.title] ?? 0) + 1;
  const top = Object.entries(counts).sort((a, b) => b[1] - a[1]).slice(0, 3);
  const last = list[0];
  box.innerHTML = `
    <div class="stutter-stats">
      <div class="stat"><small>Eventi registrati</small><b class="num">${list.length}</b></div>
      <div class="stat"><small>Scatti</small><b class="num">${list.filter(e => e.kind === 'stutter').reduce((a, e) => a + e.count, 0)}</b></div>
      <div class="stat"><small>Cali di FPS</small><b class="num">${list.filter(e => e.kind === 'drop').length}</b></div>
      <div class="stat"><small>Causa più frequente</small><b style="font-size:14px">${esc(top[0]?.[0] ?? '—')}</b></div>
    </div>
    <div class="row" style="justify-content:space-between;margin-top:14px">
      <span class="fan-sub">Ultimo: ${stutterTime(last.when)} · ${esc(last.game)} · ${esc(last.summary)}</span>
      <button class="btn primary small" id="openStutterLog">Apri registro</button>
    </div>`;
  $('#openStutterLog').addEventListener('click', openStutterLog);
}

function stutterRow(e) {
  const sn = e.snapshot ?? {};
  const kv = (l, v) => v == null || v === '' ? '' : `<div><small>${l}</small><b>${v}</b></div>`;
  const f = (v, d = 0) => v == null ? null : Number(v).toFixed(d);
  return `<div class="stutter-row ${e.kind}">
    <div class="stutter-row-head" data-toggle>
      <span class="stutter-kind">${e.kind === 'drop' ? 'Calo FPS' : e.count > 1 ? `${e.count} scatti` : 'Scatto'}</span>
      <div class="stutter-main"><b>${esc(e.summary)}</b><small>${stutterTime(e.when)} · ${esc(e.game)}</small></div>
      <div class="stutter-causes">${e.causes.map((c, i) => `<span class="cause ${i === 0 ? 'primary' : ''}">${esc(c.title)}</span>`).join('')}</div>
    </div>
    <div class="stutter-detail">
      ${e.causes.map(c => `<div class="cause-block">
        <p><b>${esc(c.title)}.</b> ${esc(c.detail)}</p>
        ${c.fixes?.length ? `<div class="fixes"><span class="fixes-title">Come risolvere</span><ul>${c.fixes.map(x => `<li>${esc(x)}</li>`).join('')}</ul>
          ${c.actions?.length ? `<div class="row">${c.actions.map(a => `<button class="btn small ${a.code.startsWith('fans:') ? 'primary' : ''}" data-fix="${esc(a.code)}" data-game="${esc(e.game)}">${esc(a.label)}</button>`).join('')}</div>` : ''}
        </div>` : ''}
      </div>`).join('')}
      <div class="stutter-snap">
        ${kv('FPS', f(sn.fps))}${kv('GPU', sn.gpuLoad != null ? f(sn.gpuLoad) + '%' : null)}${kv('CPU', sn.cpuLoad != null ? f(sn.cpuLoad) + '%' : null)}
        ${kv('Core CPU più carico', sn.cpuMaxCore != null ? f(sn.cpuMaxCore) + '%' : null)}
        ${kv('Temp. GPU', sn.gpuTemp != null ? f(sn.gpuTemp) + '°' : null)}${kv('Temp. CPU', sn.cpuTemp != null ? f(sn.cpuTemp) + '°' : null)}
        ${kv('Freq. GPU', sn.gpuClock != null ? f(sn.gpuClock) + ' MHz' : null)}${kv('Freq. CPU', sn.cpuClock != null ? f(sn.cpuClock) + ' MHz' : null)}
        ${kv('VRAM', sn.vramUsedMb != null ? f(sn.vramUsedMb) + (sn.vramTotalMb ? ' / ' + f(sn.vramTotalMb) : '') + ' MB' : null)}
        ${kv('RAM', sn.ramUsedGb != null ? f(sn.ramUsedGb, 1) + (sn.ramTotalGb ? ' / ' + f(sn.ramTotalGb, 1) : '') + ' GB' : null)}
        ${kv('Disco', sn.diskActivity != null ? f(sn.diskActivity) + '%' + (sn.disk ? ' · ' + esc(sn.disk) : '') : null)}
        ${kv('Processo più attivo', sn.topProcess ? esc(sn.topProcess) + ' · ' + f(sn.topProcessCpu, 1) + '%' : null)}
      </div>
    </div>
  </div>`;
}

function openStutterLog() {
  const list = S.stutters ?? [];
  modal(`<div class="row" style="justify-content:space-between"><div><h3>Registro scatti e cali</h3>
      <p class="subtitle" style="margin:0">Clicca un evento per vedere i dettagli e i valori dei sensori in quel momento.</p></div>
      <div class="row"><select id="stutterFilter"><option value="all">Tutti</option><option value="stutter">Solo scatti</option><option value="drop">Solo cali</option></select>
      <button class="btn small danger" id="clearStutters">${ICONS.trash}Svuota</button></div></div>
    <div class="list" id="stutterList">${list.map(stutterRow).join('') || '<div class="empty">Nessun evento.</div>'}</div>`);
  $('#modalBody').classList.add('wide');
  const bind = () => {
    $$('#stutterList [data-toggle]').forEach(h => h.addEventListener('click', () => h.parentElement.classList.toggle('open')));
    $$('#stutterList [data-fix]').forEach(b => b.addEventListener('click', async ev => {
      ev.stopPropagation();
      b.disabled = true;
      const r = await api.request('stutterFix', { code: b.dataset.fix, game: b.dataset.game });
      toast(r?.ok ? 'Fatto' : 'Non applicato', r?.message ?? '', r?.ok ? '#3ddc97' : '#ffb020', ICONS.bolt);
      // Fan boosts can be repeated; settings pages just open.
      setTimeout(() => b.disabled = false, 1200);
    }));
  };
  bind();
  $('#stutterFilter').addEventListener('change', e => {
    const k = e.target.value;
    $('#stutterList').innerHTML = list.filter(x => k === 'all' || x.kind === k).map(stutterRow).join('') || '<div class="empty">Nessun evento.</div>';
    bind();
  });
  $('#clearStutters').addEventListener('click', async () => {
    if (!confirm('Svuotare il registro di scatti e cali?')) return;
    await api.request('clearStutters');
    S.stutters = [];
    closeModal();
  });
}

/* ================= overlay ================= */
const OV_GROUPS = [
  ['GPU', '#ff4696', [['showGpuLoad', 'Utilizzo %'], ['showGpuTemp', 'Temperatura'], ['showVram', 'VRAM usata'], ['showGpuClock', 'Frequenza'], ['showGpuMemClock', 'Freq. memoria'], ['showGpuPower', 'Potenza (W e %)'], ['showGpuFan', 'Ventola %']]],
  ['CPU e memoria', '#00e5ff', [['showCpuLoad', 'Utilizzo %'], ['showCpuTemp', 'Temperatura'], ['showCpuClock', 'Frequenza'], ['showCpuPower', 'Potenza (W)'], ['showRam', 'RAM di sistema'], ['showGameRam', 'RAM del gioco']]],
  ['FPS', '#78ffaa', [['showFps', 'FPS attuali'], ['showFpsMin', 'FPS minimo'], ['showFrameTime', 'Frametime (ms)'], ['showGraph', 'Grafico stabilità']]],
];
let overlaySendTimer = null, overlayPending = {};
function sendOverlay(opts, immediate) {
  Object.assign(S.settings.overlay, opts);
  Object.assign(overlayPending, opts);
  updateOverlayPreview();
  // Sliders fire continuously: batch them so the overlay follows without flooding the host.
  clearTimeout(overlaySendTimer);
  overlaySendTimer = setTimeout(() => { api.send('setOverlay', { options: overlayPending }); overlayPending = {}; }, immediate ? 0 : 80);
}

function renderOverlay() {
  const el = $('#page-overlay'), s = S.settings;
  if (!s) { el.innerHTML = '<div class="spinner"></div>'; return; }
  const o = s.overlay;
  const sw = (k, label, sub) => `<div class="set-row"><div>${label}<small>${sub}</small></div><label class="switch"><input type="checkbox" data-ov="${k}" ${o[k] ? 'checked' : ''}><span></span></label></div>`;
  const slider = (k, label, min, max, unit) => `<div class="ov-slider"><div class="row" style="justify-content:space-between"><span>${label}</span><b class="num" data-ovv="${k}">${o[k]}${unit}</b></div>
    <input type="range" min="${min}" max="${max}" value="${o[k]}" data-ovr="${k}" data-unit="${unit}"></div>`;
  el.innerHTML = `
    <div class="head"><div><h1>Overlay</h1><p class="subtitle">Temperature e FPS sopra il gioco. Trascinalo con il mouse dove preferisci; <b>Ctrl+Shift+F</b> lo mostra o lo nasconde anche mentre giochi.</p></div>
      <label class="switch" style="transform:scale(1.25)"><input type="checkbox" data-ov="enabled" ${o.enabled ? 'checked' : ''}><span></span></label></div>
    <div class="glass card reveal ov-stage">
      <div class="ov-scene"><div class="ov-preview" id="ovPreview"></div></div>
      <div class="ov-status" id="ovStatus"></div>
    </div>
    <div class="glass card reveal stutter-card" style="margin-top:18px">
      <div class="stutter-head">
        <div><h3>Scatti e cali di FPS</h3><p class="fan-sub" style="margin:0">Durante i giochi GameFans riconosce scatti e cali e cerca di capirne la causa (disco, programmi in background, temperatura, VRAM, CPU o GPU al limite…).</p></div>
        <label class="switch"><input type="checkbox" id="stutterOn" ${s.stutterLog !== false ? 'checked' : ''}><span></span></label>
      </div>
      <div class="stutter-summary" id="stutterSummary"><div class="spinner" style="margin:10px auto"></div></div>
    </div>
    <div class="set-grid" style="margin-top:18px">
      <div class="glass card reveal" style="animation-delay:.05s">
        <h3>Contenuto</h3>
        <div class="set-row"><div>Formato<small>Riga: compatto su una linea · Pannello: elenco verticale</small></div>
          <div class="seg"><button data-ovlayout="row" class="${o.layout !== 'panel' ? 'on' : ''}">Riga</button><button data-ovlayout="panel" class="${o.layout === 'panel' ? 'on' : ''}">Pannello</button></div></div>
        <div class="set-row"><div>Cosa mostrare<small>Scegli le voci di ogni gruppo</small></div>
          <div class="row"><button class="btn small" data-ovpreset="basic">Essenziale</button><button class="btn small" data-ovpreset="all">Tutto</button><button class="btn small" data-ovpreset="fps">Solo FPS</button></div></div>
        ${OV_GROUPS.map(([title, color, items]) => `
          <div class="ov-group-title" style="color:${color}">${title}</div>
          <div class="ov-items">${items.map(([k, l]) => `<label class="ov-item ${k === 'showFpsMin' && !o.showFps ? 'disabled' : ''}"><input type="checkbox" data-ov="${k}" ${o[k] ? 'checked' : ''}><span>${l}</span></label>`).join('')}</div>`).join('')}
        <p class="fan-sub" style="margin:4px 0 12px">Grafico del frametime: una linea piatta vuol dire fotogrammi regolari, quindi gioco fluido; i picchi in rosso sono scatti.</p>
        <div class="set-row"><div>Aggiornamento del frametime<small>Quante volte al secondo si ridisegnano grafico e valore · più alto = più fluido, un po' più di CPU</small></div>
          <div class="seg">${[2, 10, 30, 60].map(hz => `<button data-ovhz="${hz}" class="${(o.graphHz ?? 2) === hz ? 'on' : ''}">${hz} Hz</button>`).join('')}</div></div>
        ${o.layout === 'panel' ? sw('showNames', 'Nomi di GPU e CPU', 'Nel pannello usa il modello come titolo di ogni gruppo') : ''}
        ${sw('onlyInGame', 'Solo durante i giochi', 'Si nasconde fuori dai giochi (collegati o a schermo intero)')}
        ${sw('locked', 'Blocca posizione', 'Non si sposta e i clic passano attraverso al gioco')}
        <div class="set-row"><div>FPS minimo<small>Si azzera da solo a ogni gioco · doppio clic sull'overlay per azzerarlo</small></div><button class="btn small" id="ovResetMin">Azzera ora</button></div>
        <div class="set-row"><div>Posizione<small>Riporta l'overlay in alto a sinistra sul monitor principale</small></div><button class="btn small" id="ovResetPos">Ripristina</button></div>
      </div>
      <div class="glass card reveal" style="animation-delay:.1s">
        <h3>Aspetto</h3>
        ${slider('width', 'Larghezza', 80, 800, ' px')}
        ${o.layout === 'panel' ? slider('height', 'Altezza di ogni riga', 16, 60, ' px') : slider('height', 'Altezza', 22, 160, ' px')}
        ${slider('depth', 'Profondità', 0, 100, '%')}
        ${slider('opacity', 'Opacità', 20, 100, '%')}
        <p class="fan-sub" style="margin:10px 0 0">Profondità: 0% = solo testo con contorno, 100% = pannello pieno con ombra e rilievo.</p>
      </div>
    </div>`;

  $$('[data-ov]', el).forEach(c => c.addEventListener('change', () => {
    sendOverlay({ [c.dataset.ov]: c.checked }, true);
    if (c.dataset.ov === 'showFps') $('[data-ov="showFpsMin"]', el).closest('.ov-item').classList.toggle('disabled', !c.checked);
  }));
  $$('[data-ovpreset]', el).forEach(b => b.addEventListener('click', () => {
    const keys = OV_GROUPS.flatMap(g => g[2].map(i => i[0]));
    const on = { basic: ['showGpuTemp', 'showGpuLoad', 'showCpuTemp', 'showCpuLoad', 'showFps', 'showFpsMin'], all: keys, fps: ['showFps'] }[b.dataset.ovpreset];
    sendOverlay(Object.fromEntries(keys.map(k => [k, on.includes(k)])), true);
    renderOverlay();
  }));
  $$('[data-ovlayout]', el).forEach(b => b.addEventListener('click', () => {
    const panel = b.dataset.ovlayout === 'panel';
    // Height means "whole overlay" in row mode and "one row" in panel mode: pick a sensible value.
    sendOverlay({ layout: b.dataset.ovlayout, height: panel ? 26 : 46, width: panel ? Math.min(o.width, 320) : Math.max(o.width, 300) }, true);
    renderOverlay();
  }));
  $$('[data-ovhz]', el).forEach(b => b.addEventListener('click', () => {
    sendOverlay({ graphHz: +b.dataset.ovhz }, true);
    $$('[data-ovhz]', el).forEach(x => x.classList.toggle('on', x === b));
  }));
  $$('[data-ovr]', el).forEach(r => r.addEventListener('input', () => {
    $(`[data-ovv="${r.dataset.ovr}"]`, el).textContent = r.value + r.dataset.unit;
    sendOverlay({ [r.dataset.ovr]: +r.value });
  }));
  $('#stutterOn').addEventListener('change', e => { s.stutterLog = e.target.checked; api.send('setOptions', { options: { stutterLog: e.target.checked } }); });
  loadStutters();
  $('#ovResetMin').addEventListener('click', () => { api.send('resetFpsMin'); toast('FPS minimo azzerato', 'Si riparte dal valore attuale', '#00e5ff', ICONS.bolt); });
  $('#ovResetPos').addEventListener('click', () => api.send('setOverlay', { options: { resetPosition: true } }));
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
  if (status) status.innerHTML = !o.enabled ? 'Overlay disattivato'
    : f?.error ? `<span style="color:var(--red)">Misura FPS non disponibile: ${esc(f.error)}</span>`
    : f?.process ? `Misuro gli FPS di <b>${esc(f.process)}</b> · overlay ${f.shown ? 'visibile'
      : o.onlyInGame && !f.linked ? `nascosto: comparirà quando ${esc(f.process)} è a schermo intero, oppure aggiungilo nella pagina Giochi`
      : 'nascosto'}`
    : o.onlyInGame ? "In attesa di un gioco DirectX… l'overlay comparirà quando parte un gioco a schermo intero o collegato"
    : `Overlay ${f?.shown ? 'visibile' : 'in avvio'} · gli FPS compariranno quando parte un gioco DirectX`;
}

/* ================= stress test ================= */
const stressChoice = { target: 'cpu', minutes: 5, profileId: '', autoStop: true };
function renderStress() {
  const el = $('#page-stress'), s = S.settings;
  if (!s) { el.innerHTML = '<div class="spinner"></div>'; return; }
  const seg = (key, options) => `<div class="seg">${options.map(([v, l]) => `<button data-st${key}="${v}" class="${String(stressChoice[key]) === String(v) ? 'on' : ''}">${l}</button>`).join('')}</div>`;
  if (!s.profiles.some(p => p.id === stressChoice.profileId)) stressChoice.profileId = '';
  const warning = () => `Il PC scalderà e consumerà molto. ${stressChoice.autoStop
    ? `Il test si ferma da solo a <b>${s.failsafeCpu}° (CPU)</b> e <b>${s.failsafeGpu}° (GPU)</b>, le soglie critiche delle Impostazioni.`
    : '<b>Lo stop a temperatura è disattivato</b>: il test continua anche oltre le soglie critiche.'} Chiudi i giochi prima di iniziare.`;
  el.innerHTML = `
    <div class="head"><div><h1>Stress test</h1><p class="subtitle">Porta CPU e GPU al massimo per controllare temperature, raffreddamento e stabilità.</p></div></div>
    <div class="alert warn"><div id="stressWarn">${warning()}</div></div>
    <div class="set-grid stress-grid">
      <div class="glass card">
        <h3>Test</h3>
        <div class="set-row"><div>Cosa mettere sotto carico</div>${seg('target', [['cpu', 'CPU'], ['gpu', 'GPU'], ['both', 'Entrambe']])}</div>
        <div class="set-row"><div>Durata</div>${seg('minutes', [[1, '1 min'], [5, '5 min'], [15, '15 min'], [30, '30 min']])}</div>
        <div class="set-row"><div>Profilo ventole<small>Applicato solo durante il test. Sopra le soglie critiche le ventole vanno comunque al 100%</small></div>
          <select id="stressProfile"><option value="">Quello attivo</option>${s.profiles.map(p => `<option value="${esc(p.id)}" ${p.id === stressChoice.profileId ? 'selected' : ''}>${esc(p.name)}</option>`).join('')}</select></div>
        <div class="set-row"><div>Ferma alle soglie critiche<small>${s.failsafeCpu}° CPU · ${s.failsafeGpu}° GPU, modificabili nelle Impostazioni</small></div><label class="switch"><input type="checkbox" id="stressAutoStop" ${stressChoice.autoStop ? 'checked' : ''}><span></span></label></div>
        <div class="set-row"><div></div><button class="btn primary" id="stressBtn">Avvia</button></div>
      </div>
      <div class="glass card"><h3>Andamento</h3><div id="stressLive"></div></div>
    </div>`;
  for (const key of ['target', 'minutes'])
    $$(`[data-st${key}]`, el).forEach(b => b.addEventListener('click', () => {
      stressChoice[key] = key === 'minutes' ? +b.dataset['st' + key] : b.dataset['st' + key];
      $$(`[data-st${key}]`, el).forEach(x => x.classList.toggle('on', x === b));
    }));
  $('#stressProfile').addEventListener('change', e => { stressChoice.profileId = e.target.value; });
  $('#stressAutoStop').addEventListener('change', e => { stressChoice.autoStop = e.target.checked; $('#stressWarn').innerHTML = warning(); });
  $('#stressBtn').addEventListener('click', async () => {
    if (S.stress?.running) { api.send('stressStop'); return; }
    const t = stressChoice.target;
    const r = await api.request('stressStart', { cpu: t !== 'gpu', gpu: t !== 'cpu', minutes: stressChoice.minutes, profileId: stressChoice.profileId, autoStop: stressChoice.autoStop });
    if (r?.error) toast('Test non avviato', r.error, '#ff4d5e', ICONS.fire);
  });
  updateStress();
  api.send('stressStatus');
}
function updateStress() {
  const box = $('#stressLive'); if (!box) return;
  const t = S.stress, btn = $('#stressBtn');
  btn.textContent = t?.running ? 'Ferma' : 'Avvia';
  btn.classList.toggle('danger', !!t?.running);
  btn.classList.toggle('primary', !t?.running);
  if (!t || (!t.running && !t.message)) { box.innerHTML = '<p class="fan-sub">Nessun test eseguito.</p>'; return; }
  const clock = n => `${Math.floor(n / 60)}:${String(n % 60).padStart(2, '0')}`;
  const row = (label, value, sub = '') => `<div class="set-row"><div>${label}<small>${sub}</small></div><b class="num">${value}</b></div>`;
  const tile = (label, value, sub) => `<div class="stat"><small>${label}</small><b class="num">${value}</b><small>${sub}</small></div>`;
  const part = (name, sub, p, limit) => {
    const temp = p.temp, margin = temp.max == null ? null : limit - temp.max;
    return `<div class="set-row"><div>${name}<small>${sub}</small></div></div><div class="stress-stats">`
      + tile('Temperatura', `${fmt(temp.now)}°`, `media ${fmt(temp.avg)}° · max ${fmt(temp.max)}°`)
      + tile('Salita', temp.max == null ? '—' : `+${fmt(temp.max - temp.start)}°`, `partenza ${fmt(temp.start)}°`)
      + tile('Margine dalla soglia', margin == null ? '—' : `${fmt(margin)}°`, margin <= 0 ? 'soglia raggiunta' : `soglia ${limit}°`)
      + (p.hotspot.max != null ? tile('Hotspot', `${fmt(p.hotspot.now)}°`, `max ${fmt(p.hotspot.max)}°`) : '')
      + tile('Potenza', `${fmt(p.power.now)} W`, `media ${fmt(p.power.avg)} · max ${fmt(p.power.max)} W`)
      + tile('Frequenza', `${fmt(p.clock.now)} MHz`, `media ${fmt(p.clock.avg)} · max ${fmt(p.clock.max)}`)
      + tile('Carico', `${fmt(p.load.now)}%`, `medio ${fmt(p.load.avg)}%`)
      + '</div>';
  };
  box.innerHTML =
    row(t.running ? 'In corso' : esc(t.message), `${clock(t.elapsedSec)} / ${clock(t.durationSec)}`)
    + `<div class="progress"><i style="width:${Math.min(100, 100 * t.elapsedSec / t.durationSec)}%"></i></div>`
    + (t.profileName ? row('Profilo testato', esc(t.profileName)) : '')
    + (t.failsafeHit ? '<p class="fan-sub">Soglia critica superata: le ventole sono andate al 100%, quindi i valori non riflettono solo il profilo.</p>' : '')
    + stressChart(t)
    + (t.cpu ? part('CPU', `${t.cpuThreads} thread · errori di calcolo: ${t.cpuErrors}`, t.cpuStats, S.settings.failsafeCpu) : '')
    + (t.gpu ? part('GPU', esc(t.gpuAdapter), t.gpuStats, S.settings.failsafeGpu) : '')
    + (t.fans.length ? '<div class="set-row"><div>Ventole</div></div><div class="stress-stats">'
      + t.fans.map(f => tile(esc(f.name), f.percent == null ? '—' : `${fmt(f.percent)}%`, f.rpm == null ? '' : `${fmt(f.rpm)} RPM`)).join('') + '</div>' : '');
}
/* Temperatures from the start of the test (cyan CPU, pink GPU, as in the dashboard). */
function stressChart(t) {
  const values = t.history.flatMap(h => [h[1], h[2]]).filter(v => v > 0);
  if (t.history.length < 2 || !values.length) return '';
  const lo = Math.floor(Math.min(...values) / 10) * 10, hi = Math.max(lo + 10, Math.ceil(Math.max(...values) / 10) * 10);
  const end = t.history[t.history.length - 1][0] || 1;
  const line = (i, color) => `<polyline fill="none" stroke="${color}" stroke-width="2" vector-effect="non-scaling-stroke" points="${t.history.filter(h => h[i] > 0).map(h => `${(600 * h[0] / end).toFixed(1)},${(120 - 120 * (h[i] - lo) / (hi - lo)).toFixed(1)}`).join(' ')}"/>`;
  return `<div class="stress-chart"><div class="fan-sub">Temperature · ${lo}–${hi}° · <span style="color:#00e5ff">CPU</span> · <span style="color:#ff2e88">GPU</span></div>`
    + `<svg viewBox="0 0 600 120" preserveAspectRatio="none">${line(1, '#00e5ff')}${line(2, '#ff2e88')}</svg></div>`;
}

/* ================= OLED protection ================= */
function sendOled(opts) {
  Object.assign(S.settings.oled, opts);
  api.send('setOled', { options: opts });
}

function renderOled() {
  const el = $('#page-oled'), s = S.settings;
  if (!s) { el.innerHTML = '<div class="spinner"></div>'; return; }
  const o = s.oled;
  const num = (k, label, sub, unit, min, max) => `<div class="set-row"><div>${label}<small>${sub}</small></div><div class="row"><input type="number" min="${min}" max="${max}" data-oled="${k}" value="${o[k]}"> <span class="fan-sub">${unit}</span></div></div>`;
  el.innerHTML = `
    <div class="head"><div><h1>Protezione OLED</h1><p class="subtitle">Quando ti allontani oscura lo schermo, poi lo rende nero (su un OLED i pixel neri sono spenti) e infine mette il monitor in standby. Per tornare muovi il mouse, premi un tasto o usa il controller.</p></div>
      <label class="switch" style="transform:scale(1.25)"><input type="checkbox" id="oledOn" ${o.enabled ? 'checked' : ''}><span></span></label></div>
    <div class="set-grid">
      <div class="glass card reveal">
        <h3>Quando sei via</h3>
        ${num('dimAfterMin', 'Oscura dopo', 'Minuti senza usare mouse, tastiera o controller', 'min', 1, 60)}
        ${num('dimPercent', 'Quanto oscurare', 'Intensità del primo passaggio', '%', 20, 90)}
        ${num('blackAfterMin', 'Schermo nero dopo', 'Nasconde anche il puntatore', 'min', 1, 120)}
        ${num('offAfterMin', 'Standby dopo', 'Spegne tutti i monitor, che così fanno la loro pulizia dei pixel; se qualche dispositivo li riaccende, resta lo schermo nero · 0 = mai', 'min', 0, 240)}
        <div class="set-row"><div>Mai durante i giochi<small>Con un gioco aperto lo schermo non viene toccato, nemmeno se ti allontani</small></div><label class="switch"><input type="checkbox" id="oledNever" ${o.neverInGame ? 'checked' : ''}><span></span></label></div>
        ${o.neverInGame ? '' : num('inGameAfterMin', 'Durante un gioco, aspetta almeno', 'Per menu e filmati: anche gli altri tempi si allungano', 'min', 1, 120)}
      </div>
      <div class="glass card reveal" style="animation-delay:.05s">
        <h3>Monitor da proteggere</h3>
        ${(S.screens ?? []).map(m => `<div class="set-row"><div>${esc(m.name)}<small>${esc(m.size)}</small></div><label class="switch"><input type="checkbox" data-screen="${esc(m.id)}" ${o.excludedScreens.includes(m.id) ? '' : 'checked'}><span></span></label></div>`).join('')}
        <div class="set-row"><div>Mi allontano<small>Premi <b>Win+L</b>: dopo 10 secondi la luminosità va a zero (se il monitor lo permette), anche con un gioco aperto. Allo sblocco torna com'era</small></div><button class="btn small" id="oledNow">Schermo nero ora</button></div>
        <p class="fan-sub" style="margin:12px 0 0">Mentre guardi un video non interviene. Collega i tuoi giochi nella pagina Giochi perché vengano riconosciuti. Nei giochi a schermo intero esclusivo funziona solo lo standby. La protezione riduce il rischio di burn-in, ma non ripara quello già presente.</p>
      </div>
    </div>`;
  $('#oledOn').addEventListener('change', e => sendOled({ enabled: e.target.checked }));
  $('#oledNever').addEventListener('change', e => { sendOled({ neverInGame: e.target.checked }); renderOled(); });
  $$('[data-oled]', el).forEach(c => c.addEventListener('change', () => sendOled({ [c.dataset.oled]: Math.round(+c.value) })));
  $$('[data-screen]', el).forEach(c => c.addEventListener('change', () => sendOled({ excludedScreens: $$('[data-screen]', el).filter(x => !x.checked).map(x => x.dataset.screen) })));
  $('#oledNow').addEventListener('click', () => api.send('oledNow'));
}

/* ================= optimization ================= */
const SEVERITY = { high: 'Impatto alto', medium: 'Impatto medio', low: 'Impatto basso', info: 'Da sapere', ok: 'A posto' };
const SEVERITY_ORDER = ['high', 'medium', 'low', 'info', 'ok'];

async function scanOptimize() {
  if (S.optScanning) return;
  S.optScanning = true;
  if (S.page === 'optimize') renderOptimize();
  const items = await api.request('optScan');
  S.optScanning = false;
  S.opt = items ?? S.opt;
  S.optFailed = !items;
  if (S.page === 'optimize') renderOptimize();
}

function optRow(i) {
  const buttons = [
    i.fix && i.severity !== 'ok' ? `<button class="btn small primary" data-opt-fix="${esc(i.id)}">${esc(i.fix)}</button>` : '',
    ...(i.severity !== 'ok' ? i.links ?? [] : []).map(l => `<button class="btn small" data-opt-link="${esc(l.code)}">${esc(l.label)}</button>`),
    i.canUndo ? `<button class="btn small" data-opt-undo="${esc(i.id)}">Annulla modifica</button>` : '',
  ].join('');
  return `<div class="opt-row ${i.severity}">
    <span class="opt-sev">${SEVERITY[i.severity]}</span>
    <div class="opt-text"><b>${esc(i.title)}</b><small>${esc(i.area)} · ${esc(i.detail)}</small></div>
    <div class="row opt-buttons">${buttons}</div>
  </div>`;
}

/* A new refresh rate can leave a screen black: without a confirmation it goes back by itself. */
function confirmRefresh(item) {
  let left = 15;
  modal(`<h3>Vedi bene lo schermo?</h3>
    <p class="subtitle">Se non confermi, torno alla frequenza di prima tra <b class="num" id="optLeft">${left}</b> secondi.</p>
    <div class="row" style="justify-content:flex-end"><button class="btn" id="optRevert">Torna indietro</button><button class="btn primary" id="optKeep">Tieni così</button></div>`);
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
  good: ['ok', 'Nessun driver rallenta il sistema', 'Tutti rispondono in tempi brevi.'],
  warn: ['medium', 'Qualche ritardo occasionale', 'Di solito non si nota. Se senti microscatti o l\'audio gracchia, parti dal primo driver della lista.'],
  bad: ['high', 'Un driver blocca il sistema troppo a lungo', 'È una causa tipica di microscatti e audio che gracchia. Parti dal primo driver della lista.'],
};
const dpcTime = us => us >= 1000 ? `${(us / 1000).toLocaleString('it-IT', { maximumFractionDigits: 1 })} ms` : `${Math.round(us)} µs`;

async function measureDpc() {
  if (S.dpcLeft) return;
  S.dpcLeft = DPC_SECONDS;
  renderOptimize();
  const timer = setInterval(() => {
    S.dpcLeft = Math.max(1, S.dpcLeft - 1);
    const count = $('#dpcLeft');
    if (count) count.textContent = S.dpcLeft;
  }, 1000);
  const r = await api.request('dpcMeasure', { seconds: DPC_SECONDS });
  clearInterval(timer);
  S.dpcLeft = 0;
  S.dpc = r ?? { error: 'Misura non riuscita. Riprova.' };
  if (S.page === 'optimize') renderOptimize();
}

function dpcCard() {
  const r = S.dpc;
  let body = '';
  if (S.dpcLeft) {
    body = `<p class="fan-sub dpc-note">Sto misurando, ancora <b class="num" id="dpcLeft">${S.dpcLeft}</b> secondi. Intanto usa il PC come quando senti gli scatti, per esempio con il gioco aperto.</p>`;
  } else if (r?.error) {
    body = `<p class="fan-sub dpc-note">${esc(r.error)}</p>`;
  } else if (r) {
    const [severity, title, text] = DPC_VERDICT[r.verdict];
    const row = (sev, label, name, detail) => `<div class="opt-row ${sev}"><span class="opt-sev">${label}</span><div class="opt-text"><b>${esc(name)}</b><small>${esc(detail)}</small></div></div>`;
    body = row(severity, `max ${dpcTime(r.maxUs)}`, title, text) + r.drivers.slice(0, 5).map(d => {
      const sev = d.maxUs >= 1000 ? 'high' : d.maxUs >= 500 ? 'medium' : 'ok';
      const slow = d.slow === 1 ? '1 ritardo oltre 0,5 ms' : `${d.slow} ritardi oltre 0,5 ms`;
      return row(sev, dpcTime(d.maxUs), d.name, sev === 'ok' ? d.file : `${d.file} · ${slow}. ${d.advice ?? ''}`);
    }).join('');
  }
  return `<h2>Latenza dei driver (DPC)</h2><div class="glass card opt-list">
    <div class="dpc-head"><span class="fan-sub">Trova il driver che causa microscatti e audio che gracchia. La misura dura ${DPC_SECONDS} secondi e non cambia niente.</span>
      <button class="btn small primary" id="dpcStart" ${S.dpcLeft ? 'disabled' : ''}>${S.dpcLeft ? 'Misuro…' : r ? 'Misura di nuovo' : 'Misura'}</button></div>
    ${body}</div>`;
}

function renderOptimize() {
  const el = $('#page-optimize');
  const head = `<div class="head"><div><h1>Ottimizzazione</h1><p class="subtitle">Cerca nel PC quello che toglie FPS o aggiunge ritardo ai comandi. La scansione non cambia niente.</p></div>
    <div class="row"><button class="btn" id="optScan" ${S.optScanning ? 'disabled' : ''}>${S.optScanning ? 'Scansione…' : 'Scansiona di nuovo'}</button></div></div>`;
  if (!S.opt) {
    el.innerHTML = head + (S.optFailed && !S.optScanning ? '<div class="glass card">La scansione non è riuscita. Riprova.</div>' : '<div class="spinner"></div>');
  } else {
    const sorted = [...S.opt].sort((a, b) => SEVERITY_ORDER.indexOf(a.severity) - SEVERITY_ORDER.indexOf(b.severity));
    const problems = sorted.filter(i => !['ok', 'info'].includes(i.severity));
    const notes = sorted.filter(i => i.severity === 'info');
    const fine = sorted.filter(i => i.severity === 'ok');
    const card = (title, list) => list.length ? `<h2>${title}</h2><div class="glass card opt-list">${list.map(optRow).join('')}</div>` : '';
    el.innerHTML = `${head}
      <div class="glass card opt-summary ${problems.length ? '' : 'clean'}">
        <b class="num">${problems.length}</b>
        <div><h3>${problems.length === 0 ? 'Tutto a posto' : problems.length === 1 ? 'Cosa da sistemare' : 'Cose da sistemare'}</h3>
        <span class="fan-sub">Controlli superati: ${fine.length}. Ogni modifica fatta da qui si può annullare.</span></div>
      </div>
      ${card('Da sistemare', problems)}${dpcCard()}${card('Da sapere', notes)}${card('A posto', fine)}`;
  }
  $('#optScan').addEventListener('click', scanOptimize);
  $('#dpcStart')?.addEventListener('click', measureDpc);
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

/* ================= devices: the wheel ================= */
const HAT = ['↑', '↗', '→', '↘', '↓', '↙', '←', '↖'];

/* The devices GameFans knows. Each one gets a tile on the home and a page of its own. */
const DEVICES = [
  {
    id: 'x29', name: 'GSI X-29', kind: 'Volante · LED dei tasti e prova dei comandi',
    icon: '<svg viewBox="0 0 120 80"><path d="M28 10h64c12 0 20 9 22 24l3 22c1 10-4 17-12 17-7 0-11-5-15-13l-4-8H34l-4 8c-4 8-8 13-15 13-8 0-13-7-12-17l3-22C8 19 16 10 28 10Z"/><circle cx="60" cy="35" r="9"/><circle cx="33" cy="25" r="3"/><circle cx="28" cy="36" r="3"/><circle cx="33" cy="47" r="3"/><circle cx="87" cy="25" r="3"/><circle cx="92" cy="36" r="3"/><circle cx="87" cy="47" r="3"/></svg>',
    connected: () => !!S.wheel?.connected,
    render: renderWheelPage,
  },
];

function openDevice(id) {
  S.device = id;
  renderDevices();
  $('#page-devices').scrollTop = 0;
}

function renderDevices() {
  const el = $('#page-devices');
  if (!S.wheel) { el.innerHTML = '<div class="spinner"></div>'; return; }
  const device = DEVICES.find(d => d.id === S.device);
  if (device) { device.render(); return; }
  el.innerHTML = `
    <div class="head"><div><h1>Dispositivi</h1><p class="subtitle">Le periferiche che puoi gestire con GameFans. Scegline una.</p></div></div>
    <div class="device-grid">${DEVICES.map(d => `<button class="glass card reveal device-tile" data-device="${d.id}">
      ${d.icon}
      <h3>${d.name}</h3>
      <span class="fan-sub">${d.kind}</span>
      <span class="badge ${d.connected() ? 'live' : ''}">${d.connected() ? 'Collegato' : 'Non collegato'}</span>
    </button>`).join('')}</div>`;
  $$('[data-device]', el).forEach(b => b.addEventListener('click', () => openDevice(b.dataset.device)));
}

function renderWheelPage() {
  const el = $('#page-devices'), w = S.wheel;
  const head = `<button class="btn small" id="deviceBack" style="margin-bottom:12px">← Dispositivi</button>
    <div class="head"><div><h1>GSI X-29</h1><p class="subtitle">Scegli i colori dei LED. Premi i tasti, gira gli encoder e muovi le palette per vedere cosa riceve il computer.</p></div></div>`;
  const bindBack = () => $('#deviceBack').addEventListener('click', () => openDevice(null));
  if (!w.connected) {
    el.innerHTML = `${head}<div class="glass card reveal" style="margin-bottom:18px"><h3>Nessun volante GSI trovato</h3>
      <p class="fan-sub">${w.error ? `Non riesco a leggerlo: ${esc(w.error)}` : 'Collegalo con il cavo USB: compare qui da solo.'}</p></div>${ledCard()}`;
    bindBack();
    bindLedCard();
    return;
  }
  el.innerHTML = `${head}
    ${ledCard()}
    <div class="glass card reveal" style="margin-bottom:18px">
      <div class="row" style="justify-content:space-between"><h3>${esc(w.name)}</h3><span class="badge live">Collegato</span></div>
      <div class="row" style="justify-content:space-between;margin:6px 0 12px">
        <span class="fan-sub">I tasti accesi sono premuti ora, quelli bordati li hai già provati.</span>
        <button class="btn small" id="wheelReset">Azzera prova</button>
      </div>
      <div class="wheel-keys">${Array.from({ length: w.buttons }, (_, i) => `<span class="num" data-key="${i + 1}">${i + 1}</span>`).join('')}</div>
    </div>
    <div class="glass card reveal" style="animation-delay:.1s">
      <h3>Assi</h3>
      ${w.axes.map((_, i) => `<div class="wheel-axis"><span>Asse ${i + 1}</span><div><i data-axis="${i}"></i></div><b class="num" data-axisv="${i}"></b></div>`).join('')}
      <div class="set-row"><div>Croce direzionale</div><b class="num" id="wheelHat"></b></div>
    </div>`;
  $('#wheelReset').addEventListener('click', () => { S.wheelSeen.clear(); updateWheel(); });
  bindBack();
  bindLedCard();
  updateWheel();
}

/* The LEDs: five buttons on each side of the wheel, the Miami gradient by default. */
const WHEEL_KEYS = ['Flash', 'Mute', 'Enable', 'Prev', 'X1', 'Pit Limit', 'Radio', 'Reset', 'Next', 'X2'];
const LIGHTS = {
  on: 'I LED del volante li sta gestendo GameFans.',
  simhub: 'SimHub è aperto e comanda lui i LED: chiudilo e GameFans subentra da solo in pochi secondi.',
  nowheel: 'Collega il volante per accendere i LED.',
  error: 'Non riesco a scrivere sul volante. Riprovo da solo.',
  off: 'Spento: GameFans non tocca i LED.',
};

function sendWheel(options) {
  Object.assign(S.settings.wheel, options);
  api.send('setWheel', { options });
}

function updateLightsStatus() {
  const el = $('#ledStatus');
  if (el) el.textContent = LIGHTS[S.lights] ?? '';
}

function ledCard() {
  const c = S.settings?.wheel;
  if (!c) return '';
  const button = i => `<label class="led-btn" data-led="${i}" style="--led:${esc(c.colors[i])};--press:${esc(c.pressColor)}">
    <input type="color" value="${esc(c.colors[i].toLowerCase())}" data-ledc="${i}"><span>${WHEEL_KEYS[i]}</span></label>`;
  return `<div class="glass card reveal" style="margin-bottom:18px">
    <div class="row" style="justify-content:space-between"><h3>LED del volante</h3>
      <label class="switch"><input type="checkbox" id="ledOn" ${c.enabled ? 'checked' : ''}><span></span></label></div>
    <p class="fan-sub" id="ledStatus"></p>
    <div class="led-sides">
      <div>${[0, 1, 2, 3, 4].map(button).join('')}</div>
      <div>${[5, 6, 7, 8, 9].map(button).join('')}</div>
    </div>
    <div class="set-row"><div>Colore alla pressione<small>Il lampeggio quando premi un tasto</small></div><input type="color" id="ledPress" value="${esc(c.pressColor.toLowerCase())}"></div>
    <div class="ov-slider"><div class="row" style="justify-content:space-between"><span>Luminosità</span><b class="num" id="ledBrightV">${c.brightness}%</b></div>
      <input type="range" min="0" max="100" value="${c.brightness}" id="ledBright"></div>
    <div class="row" style="margin-top:14px"><button class="btn small" id="ledReset">Ripristina colori Miami</button></div>
  </div>`;
}

function bindLedCard() {
  const el = $('#page-devices');
  if (!S.settings?.wheel) return;
  updateLightsStatus();
  $('#ledOn').addEventListener('change', e => sendWheel({ enabled: e.target.checked }));
  $$('[data-ledc]', el).forEach(input => {
    input.addEventListener('input', () => input.parentElement.style.setProperty('--led', input.value));
    input.addEventListener('change', () => {
      const colors = [...S.settings.wheel.colors];
      colors[+input.dataset.ledc] = input.value.toUpperCase();
      sendWheel({ colors });
    });
  });
  $('#ledPress').addEventListener('change', e => {
    $$('[data-led]', el).forEach(b => b.style.setProperty('--press', e.target.value));
    sendWheel({ pressColor: e.target.value.toUpperCase() });
  });
  $('#ledBright').addEventListener('input', e => { $('#ledBrightV').textContent = e.target.value + '%'; });
  $('#ledBright').addEventListener('change', e => sendWheel({ brightness: +e.target.value }));
  // The host answers with the new settings, which redraws the page.
  $('#ledReset').addEventListener('click', () => api.send('setWheel', { options: { reset: true } }));
}

function updateWheel() {
  const w = S.wheel, el = $('#page-devices');
  if (!w?.connected) return;
  const down = new Set(w.pressed);
  w.pressed.forEach(n => S.wheelSeen.add(n));
  $$('[data-key]', el).forEach(k => {
    k.classList.toggle('on', down.has(+k.dataset.key));
    k.classList.toggle('seen', S.wheelSeen.has(+k.dataset.key));
  });
  // The profile's buttons are the first ten of the wheel.
  $$('[data-led]', el).forEach(b => b.classList.toggle('on', down.has(+b.dataset.led + 1)));
  w.axes.forEach((v, i) => {
    const bar = $(`[data-axis="${i}"]`, el); if (!bar) return;
    bar.style.width = v + '%';
    $(`[data-axisv="${i}"]`, el).textContent = v + '%';
  });
  const hat = $('#wheelHat', el); if (hat) hat.textContent = w.hat == null ? '—' : HAT[w.hat];
}

/* ================= brightness by time of day ================= */
function sendBrightness(opts) {
  api.send('setBrightness', { options: opts });
}

function updateSensorStatus() {
  const el = $('#brSensor'); if (!el) return;
  const r = S.sensor;
  el.innerHTML = !r ? 'Cerco il sensore…'
    : r.connected ? `<b style="color:var(--green, #3ddc97)">Sensore collegato</b> · nella stanza ci sono <b class="num">${Math.round(r.lux)}</b> lux`
    : r.error ? `Non riesco a leggere il sensore: ${esc(r.error)}`
    : S.settings.brightness.useSensor ? 'Sensore non collegato: per ora regolo la luminosità in base all\'orario'
    : 'Nessun sensore collegato';
}

/* Shown before suggesting to buy a sensor: it is useless if no monitor can be adjusted from the PC. */
function sensorAdvice(monitors) {
  const ok = monitors.filter(m => m.current != null).length;
  const verdict = !ok ? 'Nessuno dei tuoi monitor permette di cambiare la luminosità dal PC: <b>non comprare il sensore</b>, non potrebbe regolare nulla. Prova prima ad attivare DDC/CI dal menu del monitor.'
    : ok < monitors.length ? `Il sensore potrà regolare ${ok} monitor su ${monitors.length}.`
    : ok === 1 ? 'Il tuo monitor è compatibile: il sensore potrà regolarlo.'
    : 'Tutti i tuoi monitor sono compatibili: il sensore potrà regolarli.';
  const rows = monitors.map(m => `<div class="set-row"><div>${esc(m.name)}<small>${esc(m.size)}</small></div>
    <b style="color:${m.current != null ? 'var(--green, #3ddc97)' : 'var(--red)'}">${m.current != null ? '✓ Compatibile' : '✗ Non compatibile'}</b></div>`).join('');
  return `<div class="set-row"><div>I tuoi monitor<small>${verdict}</small></div><button class="btn small" id="brRecheck">Controlla di nuovo</button></div>
    ${rows}
    ${ok ? '<div class="set-row"><div>Sensore consigliato: Yocto-Light-V4<small>USB, circa 31 €. Si collega e funziona, senza driver. Serve anche un cavo Micro-USB per dati (non di sola ricarica). Mettilo dove non riceve la luce dello schermo. Vanno bene anche gli altri modelli Yocto-Light.</small></div><button class="btn small" id="brShop">Dove comprarlo</button></div>' : ''}`;
}

function renderBrightness() {
  const el = $('#page-brightness'), s = S.settings;
  if (!s || !S.monitors) { el.innerHTML = '<div class="spinner"></div>'; return; }
  const b = s.brightness;
  const time = (k, label, sub) => `<div class="set-row"><div>${label}<small>${sub}</small></div><input type="time" data-bt="${k}" value="${esc(b[k])}"></div>`;
  const slider = (id, k, label, value) => `<div class="ov-slider"><div class="row" style="justify-content:space-between"><span>${label}</span><b class="num" data-blv="${esc(id)}|${k}">${value}%</b></div>
    <input type="range" min="0" max="100" value="${value}" data-bl="${esc(id)}" data-k="${k}"></div>`;
  const monitor = m => {
    const l = b.screens[m.id];
    return `<h3 style="margin-top:14px">${esc(m.name)} <span class="fan-sub">${esc(m.size)}</span></h3>` +
      (m.current == null ? '<p class="fan-sub">Questo monitor non permette di regolare la luminosità dal PC. Controlla che DDC/CI sia attivo nel suo menu.</p>'
        : !l ? '<div class="spinner"></div>'
        : slider(m.id, 'day', b.useSensor ? 'Con tanta luce' : 'Di giorno', l.day) + slider(m.id, 'night', b.useSensor ? 'Al buio' : 'Di sera', l.night));
  };
  el.innerHTML = `
    <div class="head"><div><h1>Luminosità</h1><p class="subtitle">I monitor si regolano da soli in base all'ora, o alla luce della stanza se hai un sensore: più luminosi di giorno, più tenui la sera. Se la cambi a mano dal monitor, resta così fino al prossimo cambio.</p></div>
      <label class="switch" style="transform:scale(1.25)"><input type="checkbox" id="brOn" ${b.enabled ? 'checked' : ''}><span></span></label></div>
    <div class="glass card reveal" style="margin-bottom:18px">
      <h3>Sensore di luce</h3>
      <div class="set-row"><div>Segui la luce della stanza<small id="brSensor"></small></div><label class="switch"><input type="checkbox" id="brUseSensor" ${b.useSensor ? 'checked' : ''}><span></span></label></div>
      ${b.useSensor ? `
      <div class="set-row"><div>Stanza buia<small>Con questa luce o meno si usano i valori "Al buio"</small></div><div class="row"><input type="number" min="0" max="1000" data-lux="darkLux" value="${b.darkLux}"> <span class="fan-sub">lux</span></div></div>
      <div class="set-row"><div>Stanza luminosa<small>Con questa luce o più si usano i valori "Con tanta luce"</small></div><div class="row"><input type="number" min="10" max="10000" data-lux="brightLux" value="${b.brightLux}"> <span class="fan-sub">lux</span></div></div>` : ''}
      ${sensorAdvice(S.monitors)}
    </div>
    <div class="set-grid">
      <div class="glass card reveal">
        <h3>Orari</h3>
        ${time('dayFrom', 'Il giorno inizia alle', 'Da qui valgono i valori di giorno')}
        ${time('nightFrom', 'La sera inizia alle', 'Da qui valgono i valori di sera')}
        <div class="set-row"><div>Passaggio graduale<small>Quanto dura il cambio · 0 = immediato</small></div><div class="row"><input type="number" min="0" max="180" id="brFade" value="${b.fadeMin}"> <span class="fan-sub">min</span></div></div>
      </div>
      <div class="glass card reveal" style="animation-delay:.05s">
        ${S.monitors.map(monitor).join('')}
        <p class="fan-sub" style="margin:12px 0 0">Con l'HDR attivo alcuni monitor ignorano questa regolazione.</p>
      </div>
    </div>`;
  updateSensorStatus();
  $('#brUseSensor').addEventListener('change', e => { b.useSensor = e.target.checked; sendBrightness({ useSensor: b.useSensor }); renderBrightness(); });
  $$('[data-lux]', el).forEach(c => c.addEventListener('change', () => { b[c.dataset.lux] = Math.round(+c.value); sendBrightness({ [c.dataset.lux]: b[c.dataset.lux] }); }));
  $('#brShop')?.addEventListener('click', () => api.send('openSensorShop'));
  $('#brRecheck').addEventListener('click', () => { S.monitors = null; renderBrightness(); api.send('brightnessPage'); });
  $('#brOn').addEventListener('change', e => { b.enabled = e.target.checked; sendBrightness({ enabled: b.enabled }); });
  $$('[data-bt]', el).forEach(c => c.addEventListener('change', () => { if (c.value) { b[c.dataset.bt] = c.value; sendBrightness({ [c.dataset.bt]: c.value }); } }));
  $('#brFade').addEventListener('change', e => { b.fadeMin = Math.round(+e.target.value); sendBrightness({ fadeMin: b.fadeMin }); });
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

/* ================= settings ================= */
function renderSettings() {
  const el = $('#page-settings'), s = S.settings;
  if (!s) { el.innerHTML = '<div class="spinner"></div>'; return; }
  const sw = (k, label, sub) => `<div class="set-row"><div>${label}<small>${sub}</small></div><label class="switch"><input type="checkbox" data-opt="${k}" ${s[k] ? 'checked' : ''}><span></span></label></div>`;
  const num = (k, label, sub, unit) => `<div class="set-row"><div>${label}<small>${sub}</small></div><div class="row"><input type="number" data-num="${k}" value="${s[k]}"> <span class="fan-sub">${unit}</span></div></div>`;
  el.innerHTML = `
    <div class="head"><div><h1>Impostazioni</h1><p class="subtitle">Comportamento dell'app, sicurezza termica e aggiornamenti.</p></div></div>
    <div class="set-grid">
      <div class="glass card reveal">
        <h3>Generale</h3>
        ${sw('startWithWindows', 'Avvia con Windows', 'Parte in background all\'accesso, senza richiesta UAC')}
        ${sw('minimizeToTray', 'Riduci nell\'area di notifica', 'Chiudere la finestra lascia attivo il controllo')}
        ${sw('notifications', 'Notifiche', 'Avvisa quando un gioco cambia profilo')}
        ${num('gameExitDelaySec', 'Ritardo uscita gioco', 'Mantiene il profilo per qualche secondo dopo la chiusura', 's')}
      </div>
      <div class="glass card reveal" style="animation-delay:.05s">
        <h3>Sicurezza e fluidità</h3>
        ${num('failsafeCpu', 'Soglia critica CPU', 'Sopra questa temperatura tutte le ventole vanno al 100%', '°C')}
        ${num('failsafeGpu', 'Soglia critica GPU', 'Idem per la scheda video', '°C')}
        ${num('rampUpPerSec', 'Accelerazione', 'Variazione massima in salita', '%/s')}
        ${num('rampDownPerSec', 'Decelerazione', 'Variazione massima in discesa (più bassa = meno sbalzi)', '%/s')}
      </div>
      <div class="glass card reveal" style="animation-delay:.1s" id="updCard"></div>
      <div class="glass card reveal" style="animation-delay:.15s">
        <h3>Informazioni</h3>
        <div class="set-row"><div>Scheda madre<small>${esc(S.state?.motherboard ?? '—')}</small></div></div>
        <div class="set-row"><div>CPU · GPU<small>${esc(S.state?.cpuName ?? '—')} · ${esc(S.state?.gpuName ?? '—')}</small></div></div>
        <div class="set-row"><div>Log e impostazioni<small>%AppData%\\GameFans</small></div><button class="btn small" id="openLogs">Apri cartella</button></div>
        <div class="set-row"><div>Progetto<small>Open source su GitHub · sensori via LibreHardwareMonitor</small></div><button class="btn small" id="openRepo">GitHub</button></div>
      </div>
    </div>`;
  $$('[data-opt]', el).forEach(c => c.addEventListener('change', () => sendOptions({ [c.dataset.opt]: c.checked })));
  $$('[data-num]', el).forEach(c => c.addEventListener('change', () => sendOptions({ [c.dataset.num]: +c.value })));
  $('#openLogs').addEventListener('click', () => api.send('openLogs'));
  $('#openRepo').addEventListener('click', () => api.send('openUrl', { url: S.app?.repo ?? 'https://github.com/marco-broccio/GameFans' }));
  renderUpdate();
}

function renderUpdate() {
  const u = S.update; if (!u) return;
  const chip = $('#updateChip');
  chip.classList.toggle('hidden', u.state !== 'ready');
  chip.innerHTML = `⬆ Versione ${esc(u.available)} pronta<br><small>${S.settings?.autoUpdate ? 'Si installa da sola · clicca per farlo ora' : 'Clicca per installare'}</small>`;
  chip.onclick = () => api.send('applyUpdate');

  const card = $('#updCard'); if (!card) return;
  const s = S.settings;
  const txt = {
    dev: 'Versione di sviluppo: gli aggiornamenti funzionano solo dopo l\'installazione da GitHub Releases.',
    idle: 'Pronto a controllare.', checking: 'Controllo in corso…', uptodate: 'Stai usando l\'ultima versione.',
    downloading: `Download della versione ${esc(u.available)}…`,
    ready: s?.autoUpdate ? `Versione ${esc(u.available)} pronta: si installa da sola appena non stai giocando e la finestra non è in primo piano.` : `Versione ${esc(u.available)} scaricata.`,
    error: 'Errore: ' + esc(u.error),
    blocked: `Windows ha bloccato l'installazione della versione ${esc(u.available)} (Smart App Control).`,
  }[u.state];
  // A version Windows refused earlier: say so instead of promising an automatic install.
  const wasBlocked = u.state === 'ready' && s?.updateBlockedVersion && s.updateBlockedVersion === u.available;
  const canApply = u.state === 'ready' || u.state === 'blocked';
  card.innerHTML = `<h3>Aggiornamenti</h3>
    <div class="set-row"><div>Versione installata <b class="num">${esc(u.current)}</b><small>${wasBlocked ? txt + ' L\'ultima volta Windows ne ha bloccato l\'installazione.' : txt}</small></div>
      ${canApply ? `<button class="btn primary" id="updApply">${u.state === 'blocked' ? 'Riprova' : 'Riavvia e aggiorna'}</button>` : `<button class="btn" id="updCheck" ${u.state === 'dev' || u.state === 'checking' || u.state === 'downloading' ? 'disabled' : ''}>Controlla ora</button>`}</div>
    ${u.state === 'downloading' ? `<div class="progress"><i style="width:${u.progress}%"></i></div>` : ''}
    <div class="set-row"><div>Aggiornamenti automatici<small>Scarica e installa da solo con un riavvio di pochi secondi, mai durante un gioco</small></div><label class="switch"><input type="checkbox" id="autoUpd" ${s?.autoUpdate ? 'checked' : ''}><span></span></label></div>
    ${u.state === 'blocked' || wasBlocked ? '<div class="set-row"><div>Smart App Control<small>Perché Windows blocca gli aggiornamenti e come risolvere</small></div><button class="btn small" id="updSac">Dettagli</button></div>' : ''}`;
  $('#updApply')?.addEventListener('click', () => api.send('applyUpdate'));
  $('#updSac')?.addEventListener('click', showSacBlocked);
  $('#updCheck')?.addEventListener('click', () => api.send('checkUpdate'));
  $('#autoUpd')?.addEventListener('change', e => sendOptions({ autoUpdate: e.target.checked }));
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
    <div class="row" style="gap:8px;margin-top:14px">
      <button class="btn" id="sacOpen">Apri Sicurezza di Windows</button>
      <button class="btn primary" id="sacInstall">Installa ora</button>
    </div>`);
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

/* ================= toasts ================= */
function toast(title, text, color, icon) {
  const t = document.createElement('div');
  t.className = 'toast';
  t.style.setProperty('--tc', color);
  t.innerHTML = `<div class="ti">${icon}</div><div><b>${esc(title)}</b><small>${esc(text)}</small></div>`;
  $('#toasts').appendChild(t);
  setTimeout(() => { t.classList.add('out'); setTimeout(() => t.remove(), 400); }, 3800);
}
let firstActive = true;
function onActiveToast(a) {
  if (firstActive) { firstActive = false; return; }
  if (a.reason === 'game') toast(`${a.game} rilevato`, `Profilo ${a.profileName} attivo`, a.color, a.gameExe && S.icons[a.gameExe] ? `<img src="${S.icons[a.gameExe]}">` : ICONS.game);
  else if (a.reason === 'failsafe') toast('Protezione termica', 'Ventole al 100%', '#ff4d5e', ICONS.fire);
  else if (a.reason === 'test') toast('Stress test', `Profilo ${a.profileName}`, a.color, ICONS.chip);
  else toast('Ritorno al desktop', a.profileId === 'bios' ? 'Ventole restituite al BIOS' : `Profilo ${a.profileName}`, a.color, ICONS.desk);
}

/* ================= browser preview mock ================= */
const Mock = {
  settings: null, t: 0, game: null,
  start() {
    this.settings = {
      version: 1, defaultProfileId: 'bios', startWithWindows: false, minimizeToTray: true, autoUpdate: true, notifications: true,
      rampUpPerSec: 10, rampDownPerSec: 3, failsafeCpu: 95, failsafeGpu: 87, gameExitDelaySec: 15, fanLabels: {}, fanGroups: {}, hiddenFans: [],
      rgb: { enabled: true, sync: false, zones: [
        { id: 'argb1', mode: 'rainbow', color: '#00E5FF', color2: '#FF2E88', brightness: 100, speed: 5, ledCount: 30, tempSource: 'cpu' },
        { id: 'argb2', mode: 'comet', color: '#FF2E88', color2: '#8B5CFF', brightness: 90, speed: 6, ledCount: 24, tempSource: 'cpu' },
        { id: 'ledc', mode: 'breathing', color: '#00E5FF', color2: '#FF2E88', brightness: 80, speed: 4, ledCount: 1, tempSource: 'cpu' }] },
      overlay: { enabled: true, onlyInGame: false, fpsOnly: false, showGpuTemp: true, showGpuLoad: false, showCpuTemp: true, showCpuLoad: false, showFps: true, showFpsMin: true, locked: false, x: 24, y: 24, width: 300, height: 46, depth: 60, opacity: 90 },
      wheel: { enabled: true, colors: ['#00956C', '#1D8475', '#4B6984', '#824995', '#DD14B1', '#00956C', '#1D8475', '#4B6984', '#824995', '#DD14B1'], pressColor: '#FFFF00', brightness: 60 },
      brightness: { enabled: false, useSensor: false, darkLux: 20, brightLux: 300, dayFrom: '08:00', nightFrom: '20:00', fadeMin: 30, screens: { DISPLAY1: { day: 70, night: 42 }, DISPLAY2: { day: 15, night: 9 } } },
      oled: { enabled: false, dimAfterMin: 2, blackAfterMin: 5, offAfterMin: 15, neverInGame: true, inGameAfterMin: 5, dimPercent: 60, excludedScreens: [] },
      profiles: [
        { id: 'bios', name: 'BIOS', color: '#8a94a6', builtIn: true, groups: {}, fans: {} },
        { id: 'gaming', name: 'Gaming', color: '#ff2e88', builtIn: false, fans: {}, groups: { cpu: { mode: 'curve', fixed: 50, source: 'virtual/cpu', points: PRESETS['Bilanciata'].map(([t, p]) => ({ t, p })) }, case: { mode: 'curve', fixed: 50, source: 'virtual/max', points: PRESETS['Aggressiva'].map(([t, p]) => ({ t, p })) }, gpu: { mode: 'curve', fixed: 50, source: 'virtual/gpu', points: PRESETS['Bilanciata'].map(([t, p]) => ({ t, p })) } } },
        { id: 'silent', name: 'Silenzioso', color: '#3ddc97', builtIn: false, fans: {}, groups: { cpu: { mode: 'curve', fixed: 50, source: 'virtual/cpu', points: PRESETS['Silenziosa'].map(([t, p]) => ({ t, p })) } } },
        { id: 'max', name: 'Massima potenza', color: '#ffb020', builtIn: false, fans: {}, groups: { cpu: { mode: 'fixed', fixed: 100, source: 'virtual/cpu', points: [] }, case: { mode: 'fixed', fixed: 100, source: 'virtual/cpu', points: [] }, gpu: { mode: 'fixed', fixed: 100, source: 'virtual/cpu', points: [] } } },
      ],
      games: [{ exe: 'Le Mans Ultimate.exe', name: 'Le Mans Ultimate', profileId: 'gaming', enabled: true }],
    };
    setTimeout(() => {
      onMessage({ type: 'app', data: { version: '0.1.0-preview', repo: 'https://github.com/marco-broccio/GameFans' } });
      onMessage({ type: 'update', data: { current: '0.1.0', state: 'dev', progress: 0, installed: false } });
      onMessage({ type: 'rgb', data: { enabled: true, available: true, error: null, product: 'IT5701-GIGABYTE V8.0.37.2', firmware: '8.0.37.2', zones: [
        { id: 'argb1', name: 'ARGB_V2_1 / ARGB_V2_3', addressable: true, maxLeds: 256 },
        { id: 'argb2', name: 'ARGB_V2_2', addressable: true, maxLeds: 256 },
        { id: 'ledc', name: 'LED_C (RGB 12V)', addressable: false, maxLeds: 1 }] } });
      onMessage({ type: 'screens', data: [{ id: 'DISPLAY1', name: 'Monitor 1 (principale)', size: '2560 × 1440' }, { id: 'DISPLAY2', name: 'Monitor 2', size: '1920 × 1080' }] });
      this.push();
    }, 50);
    setInterval(() => this.tick(), 1000);
    this.tick();
  },
  push() { onMessage({ type: 'settings', data: { settings: clone(this.settings), icons: {} } }); },
  tick() {
    this.t++;
    if (this.t % 20 === 10) { this.game = this.game ? null : this.settings.games[0]; }
    const g = this.game, p = g ? this.settings.profiles.find(x => x.id === g.profileId) : this.settings.profiles.find(x => x.id === this.settings.defaultProfileId);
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
        return { items, dcTotal: dc, wallEstimate: dc / eff, psuEfficiency: eff, sessionWh: this.t * 0.1 };
      })(),
    } });
    this.fpsMin = g ? Math.min(this.fpsMin ?? 999, 128 + Math.round(Math.random() * 14)) : null;
    onMessage({ type: 'fps', data: { fps: g ? 138 + Math.round(Math.random() * 8) : null, min: this.fpsMin, process: g ? 'Le Mans Ultimate' : null, running: true, error: null, shown: !!g } });
    if (this.t % 20 === 10) onMessage({ type: 'toast', data: { profileId: p.id, profileName: p.name, color: p.color, reason: g ? 'game' : 'default', game: g?.name, gameExe: g?.exe } });
  },
  handle(m) {
    const s = this.settings;
    switch (m.cmd) {
      case 'saveProfile': { const i = s.profiles.findIndex(p => p.id === m.profile.id); i >= 0 ? s.profiles[i] = clone(m.profile) : s.profiles.push(clone(m.profile)); break; }
      case 'deleteProfile': s.profiles = s.profiles.filter(p => p.id !== m.id); break;
      case 'setDefaultProfile': s.defaultProfileId = m.id; break;
      case 'saveGames': s.games = clone(m.games); break;
      case 'setFan': if (m.label != null) s.fanLabels[m.id] = m.label; if (m.group) s.fanGroups[m.id] = m.group; if (m.hidden != null) { s.hiddenFans = s.hiddenFans.filter(x => x !== m.id); if (m.hidden) s.hiddenFans.push(m.id); } break;
      case 'setOptions': Object.assign(s, m.options); break;
      case 'setOverlay': Object.assign(s.overlay, m.options); delete s.overlay.resetPosition; break;
      case 'setOled': Object.assign(s.oled, m.options); break;
      case 'setBrightness': { const { screen, ...rest } = m.options; Object.assign(s.brightness, rest); if (screen) s.brightness.screens[screen.id] = { day: screen.day, night: screen.night }; break; }
      case 'brightnessPage': onMessage({ type: 'lightSensor', data: { connected: false, lux: null, error: null } }); onMessage({ type: 'brightness', data: [{ id: 'DISPLAY1', name: 'Monitor 1 (principale)', size: '5120 × 1440', current: 70 }, { id: 'DISPLAY2', name: 'Monitor 2', size: '1920 × 1080', current: 15 }] }); return;
      case 'setWheel': if (m.options.reset) return; Object.assign(s.wheel, m.options); break;
      case 'devicesPage': if (m.open) { onMessage({ type: 'wheelLights', data: { status: 'on' } }); onMessage({ type: 'wheel', data: { connected: true, name: 'GSI X29 - simOS', buttons: 64, pressed: [3, 12], hat: 2, axes: [0, 45, 100, 0, 0], error: null } }); } return;
      case 'setRgb': Object.assign(s.rgb, m.options); break;
      case 'setRgbZones': for (const z of m.zones) { const i = s.rgb.zones.findIndex(x => x.id === z.id); i >= 0 ? s.rgb.zones[i] = clone(z) : s.rgb.zones.push(clone(z)); } break;
      case 'scanSteam': setTimeout(() => onMessage({ type: 'reply', id: m.id, data: [{ appId: '2399420', name: 'Le Mans Ultimate', exes: [{ exe: 'Le Mans Ultimate.exe', path: 'C:\\x', size: 9e7 }], icon: null }] }), 600); return;
      case 'runningApps': setTimeout(() => onMessage({ type: 'reply', id: m.id, data: [] }), 300); return;
      case 'browseExe': onMessage({ type: 'reply', id: m.id, data: null }); return;
      case 'stressStart': {
        const k = (now, start, avg, max) => ({ now, start, avg, max });
        onMessage({ type: 'reply', id: m.id, data: {} });
        onMessage({ type: 'stress', data: { running: true, cpu: m.cpu, gpu: m.gpu, elapsedSec: 42, durationSec: m.minutes * 60, cpuThreads: 16, cpuErrors: 0, gpuAdapter: 'NVIDIA GeForce RTX 5070 Ti', message: null, profileName: s.profiles.find(p => p.id === m.profileId)?.name ?? null, autoStop: m.autoStop, failsafeHit: false,
          cpuStats: { temp: k(78, 46, 72, 81), power: k(115, 32, 108, 118), load: k(100, 6, 98, 100), clock: k(5150, 5200, 5180, 5250), hotspot: k(null, null, null, null) },
          gpuStats: { temp: k(66, 40, 61, 68), power: k(280, 22, 262, 285), load: k(99, 3, 97, 100), clock: k(2760, 2805, 2775, 2820), hotspot: k(75, 49, 70, 77) },
          fans: [{ name: 'CPU Fan', percent: 70, rpm: 1540 }, { name: 'Sistema 1', percent: 60, rpm: 900 }],
          history: Array.from({ length: 43 }, (_, x) => [x, 81 - 35 * Math.exp(-x / 10), 68 - 28 * Math.exp(-x / 15)]) } });
        return;
      }
      case 'stressStop': case 'stressStatus': return;
      case 'sacState': onMessage({ type: 'reply', id: m.id, data: { state: 'on' } }); return;
      case 'stutterFix': onMessage({ type: 'reply', id: m.id, data: { ok: true, message: m.code.startsWith('fans:') ? 'Ventole GPU +10% nel profilo Gaming.' : 'Impostazioni aperte.' } }); return;
      case 'clearStutters': this.stutters = []; onMessage({ type: 'reply', id: m.id, data: true }); return;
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
render('dashboard');
if (host) api.send('ready'); else Mock.start();
