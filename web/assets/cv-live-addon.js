// Añadido al checklist y al mapa: sincroniza el save en vivo y abre enlaces #loc=<id>.
import DATA from './cv-wtd-data.js';
import { KEYS, store, LiveSave, modLive } from './cv-save.js';
import { resolveRoom } from './cv-live-addon-core.js';
import { project, sampleRoom, samplePick, sampleExact } from './cv-pos.js';

const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
const live = new LiveSave(DATA.checklist);
const isChecklist = !!document.getElementById('completion-checklist');

const style = document.createElement('style');
style.textContent = `
.cvl-pill{display:inline-flex;align-items:center;gap:.5em;font-size:.8rem;color:var(--color-base-header)}
.cvl-dot{width:.6em;height:.6em;border-radius:50%;background:var(--color-base-300);flex:none}
.cvl-dot[data-s=live]{background:var(--color-secondary);box-shadow:0 0 0 4px oklch(77% .152 181.9 / .18)}
.cvl-dot[data-s=warn]{background:var(--color-error)}
.cvl-btn{cursor:pointer;min-height:2.5rem;border-radius:.5rem;padding:.6rem 1rem;font-weight:700;background:var(--color-base-300);color:var(--color-base-header)}
.cvl-btn:hover{background:var(--color-base-200)}
.cvl-status{margin:.75rem 0 0;text-align:center;font-size:.8rem}
.cvl-float{position:fixed;right:1rem;top:1rem;z-index:30;display:flex;align-items:center;gap:.6rem;padding:.45rem .55rem .45rem .8rem;border-radius:999px;background:var(--color-base-200);border:1px solid oklch(100% 0 0 / .1);box-shadow:0 8px 24px oklch(0% 0 0 / .45)}
.cvl-float a{font-size:.75rem;color:var(--color-primary)}
.cvl-float button{cursor:pointer;font-size:.75rem;border-radius:999px;padding:.25rem .7rem;background:var(--color-base-300);color:var(--color-base-header)}
@media (width < 760px){.cvl-float{top:auto;bottom:5rem;right:.5rem;left:.5rem;flex-wrap:wrap;border-radius:1rem}}
li.cvl-flash{animation:cvl-flash 2.4s ease-out 1;border-radius:.5rem}

.cvl-me-wrap{background:none;border:0}
.cvl-me{position:absolute;inset:0;display:grid;place-items:center}
.cvl-me i{width:20px;height:20px;border-radius:50%;background:oklch(77% .152 181.9);border:3px solid oklch(14% .02 255);box-shadow:0 0 0 5px oklch(77% .152 181.9 / .3),0 2px 10px #000a;z-index:1}
.cvl-me::before,.cvl-me::after{content:"";position:absolute;inset:4px;border-radius:50%;border:2px solid oklch(77% .152 181.9 / .8);animation:cvl-ping 2s ease-out infinite}
.cvl-me::after{animation-delay:1s}
.cvl-me b{position:absolute;top:100%;margin-top:2px;white-space:nowrap;padding:1px 7px;border-radius:6px;background:oklch(14% .02 255 / .9);color:oklch(77% .152 181.9);font:700 11px/1.5 Int,sans-serif;letter-spacing:.04em}
.cvl-trail{display:block;width:8px;height:8px;border-radius:50%;background:oklch(77% .152 181.9);box-shadow:0 0 6px oklch(77% .152 181.9 / .8)}
.cvl-follow{display:inline-flex;align-items:center;gap:.3rem;font-size:.75rem;color:var(--color-base-header);cursor:pointer}
.cvl-follow input{accent-color:var(--color-secondary)}
@keyframes cvl-ping{from{transform:scale(.6);opacity:1}to{transform:scale(2.2);opacity:0}}
@media (prefers-reduced-motion:reduce){.cvl-me::before,.cvl-me::after{animation:none}}
@keyframes cvl-flash{0%,40%{background:oklch(60% .12 73 / .22);box-shadow:inset 3px 0 0 var(--color-primary)}100%{background:transparent}}
`;
document.head.append(style);

// ---------- "estás aquí" ----------
const ago = (t) => {
  const s = Math.round((Date.now() - t) / 1000);
  if (s < 45) return 'just now';
  if (s < 3600) return `${Math.round(s / 60)} min ago`;
  if (s < 86400) return `${Math.round(s / 3600)} h ago`;
  return new Date(t).toLocaleDateString();
};
const regionName = (id) => DATA.regions.find((r) => r.id === id)?.name ?? id;
// ---------- 1.2.2: por dónde entraste a la sala ----------
// Al cambiar de sala, el punto se pone en la puerta por la que entraste:
//  1) puertas de fondo (z-door) con el mismo doorId en las dos salas
//  2) transiciones de zona con el mismo transitionId
//  3) si no, la puerta/elevador de la sala nueva más cercana a la sala de donde vienes
//  4) si no hay puerta cerca (pasaste caminando por un borde), el borde de la sala más cercano
const ENTRY_KEY = `${KEYS.live}:entry`;
const DOORS = new Set(['z-door', 'blocking-door', 'biome-transition', 'elevator']);
const PTS = (() => {
  const m = {};
  for (const a of DATA.checklist) for (const q of a.points) {
    const xy = DATA.pos?.[q.id];
    if (xy && q.roomId) (m[q.roomId] ||= []).push({ ...q, x: xy[0], y: xy[1] });
  }
  return m;
})();
const dist = (a, b) => Math.hypot(a.x - b.x, a.y - b.y);

function entryPoint(prev, cur) {
  const C = DATA.rooms[cur];
  const P = DATA.rooms[prev];
  const curPts = PTS[cur] ?? [];
  const prevPts = PTS[prev] ?? [];
  const curDoors = curPts.filter((q) => DOORS.has(q.type));
  // 1) misma puerta de fondo
  for (const d of curDoors) {
    if (d.type !== 'z-door' || d.doorId == null) continue;
    if (prevPts.some((q) => q.type === 'z-door' && (q.doorId === d.doorId || q.exitDoorId === d.doorId))) return { x: d.x, y: d.y, via: 'door' };
  }
  // 2) misma transición de zona
  for (const d of curDoors) {
    if (d.type !== 'biome-transition' || !d.transitionId) continue;
    if (prevPts.some((q) => q.transitionId === d.transitionId)) return { x: d.x, y: d.y, via: 'door' };
  }
  if (!P || !C || P.r !== C.r) {
    // vienes de otra zona: la transición de zona de esta sala, si hay una sola
    const bt = curDoors.filter((q) => q.type === 'biome-transition');
    return bt.length === 1 ? { x: bt[0].x, y: bt[0].y, via: 'door' } : null;
  }
  const from = prevPts.length ? prevPts : [P];
  const near = (q) => Math.min(...from.map((f) => dist(f, q)));
  // 3) la puerta más cercana a la sala anterior
  let best = null;
  for (const d of curDoors) {
    const k = near(d);
    if (!best || k < best.k) best = { k, d };
  }
  if (best && best.k <= 260) return { x: best.d.x, y: best.d.y, via: 'door' };
  // 4) el borde de esta sala más cercano a la anterior
  const b = C.b;
  if (!b) return null;
  let f = from[0], fk = Infinity;
  for (const q of from) {
    const k = dist(q, C);
    if (k < fk) { fk = k; f = q; }
  }
  return { x: Math.min(Math.max(f.x, b[0]), b[2]), y: Math.min(Math.max(f.y, b[1]), b[3]), via: 'edge' };
}

function liveEntry(mid) {
  let e = store.get(ENTRY_KEY, null);
  if (e?.room === mid) return e;
  const prev = e?.room ?? null;
  const pt = prev && DATA.rooms[prev] ? entryPoint(prev, mid) : null;
  e = { room: mid, prev, at: Date.now(), ...(pt ?? {}) };
  store.set(ENTRY_KEY, e, false);
  return e;
}

export function whereAmI() {
  const ml = modLive();
  const mid = ml ? resolveRoom(ml.room, ml.roomName) : null;
  if (mid) {
    const base = { ...DATA.rooms[mid], roomId: mid, at: ml.at, how: 'game, live', exact: true, live: true };
    // guardaste en el espejo de esta sala después de entrar: el punto va al espejo
    const sv = store.get(KEYS.save, null);
    const e = liveEntry(mid);
    if (sv?.where?.how === 'mirror' && sv.where.roomId === mid && (sv.mtime ?? sv.importedAt ?? 0) > e.at) {
      const m = (PTS[mid] ?? []).find((q) => q.type === 'save-point');
      if (m) return { ...base, x: m.x, y: m.y, how: 'Mirror of Life, live' };
    }
    return e.x != null ? { ...base, x: e.x, y: e.y, how: e.via === 'door' ? 'door you came in, live' : 'game, live' } : base;
  }
  const sv = store.get(KEYS.save, null);
  const w = sv?.where;
  const room = w?.roomId ? DATA.rooms[w.roomId] : null;
  if (!room) return null;
  const how = { save: 'room stored in your save', mirror: 'Mirror of Life you saved at', changed: 'room that changed in your last save' }[w.how] ?? 'last save';
  return { ...room, roomId: w.roomId, at: sv.importedAt, how, exact: w.how === 'save' };
}

let meMarker = null;
let meRegion = null;
let meSeen = null; // `${roomId}@${at}` ya mostrado
let trailLayer = null;
let trailKey = '';
let anim = null;
const FOLLOW_KEY = `${KEYS.live}:follow`;
const TRAIL_KEY = `${KEYS.live}:trail`;
const follow = () => store.get(FOLLOW_KEY, true) !== false;
try { localStorage.removeItem(TRAIL_KEY); } catch {}

// historial de salas (para la estela)
function recordTrail(me) {
  const t = store.get(TRAIL_KEY, []) || [];
  const last = t[t.length - 1];
  if (!last || last.roomId !== me.roomId) {
    t.push({ roomId: me.roomId, at: me.at });
    store.set(TRAIL_KEY, t.slice(-40), false);
  }
  return t;
}

function popupHtml(me) {
  return `<div style="font-size:.8rem"><b style="color:var(--color-base-header);font-weight:700">You are here</b><br>${esc(me.n ?? 'Unknown room')} · ${esc(regionName(me.r))}<br><span style="opacity:.7">${me.live ? 'Live from the game' : `From the ${me.how} · ${ago(me.at)}`}</span></div>`;
}

function glide(marker, to, ms = 900) {
  cancelAnimationFrame(anim);
  const from = marker.getLatLng();
  const t0 = performance.now();
  const ease = (k) => 1 - (1 - k) ** 3;
  const step = (now) => {
    const k = Math.min(1, (now - t0) / ms);
    const e = ease(k);
    marker.setLatLng([from.lat + (to[0] - from.lat) * e, from.lng + (to[1] - from.lng) * e]);
    if (k < 1) anim = requestAnimationFrame(step);
  };
  if (matchMedia('(prefers-reduced-motion: reduce)').matches) marker.setLatLng(to);
  else anim = requestAnimationFrame(step);
}

function paintTrail(M, cur) {
  const t = (store.get(TRAIL_KEY, []) || []).map((e) => DATA.rooms[e.roomId]).filter(Boolean);
  const pts = [];
  for (const r of t) if (r.r === cur.id) pts.push([cur.height - r.y, r.x]);
  const key = `${cur.id}|${pts.join(';')}`;
  if (key === trailKey) return;
  trailKey = key;
  trailLayer?.remove();
  trailLayer = null;
  if (pts.length < 2) return;
  const ns = 'http://www.w3.org/2000/svg';
  // la estela se dibuja como un marcador SVG por tramo para no depender de Polyline
  const group = [];
  for (let i = 1; i < pts.length; i++) {
    const a = pts[i - 1];
    const b = pts[i];
    const n = 6;
    for (let k = 1; k < n; k++) {
      const ll = [a[0] + ((b[0] - a[0]) * k) / n, a[1] + ((b[1] - a[1]) * k) / n];
      const age = (i / pts.length) * 0.8 + 0.2;
      const icon = new M.DivIcon({ className: 'cvl-me-wrap', html: `<span class="cvl-trail" style="opacity:${age.toFixed(2)}"></span>`, iconSize: [8, 8], iconAnchor: [4, 4] });
      group.push(new M.Marker(ll, { icon, interactive: false, keyboard: false }).addTo(M.map));
    }
  }
  trailLayer = { remove: () => group.forEach((g) => g.remove()) };
  void ns;
}

function paintMe() {
  const M = window.__cvMap;
  if (!M) return;
  const me = whereAmI();
  if (!me) {
    meMarker?.remove();
    meMarker = null;
    return;
  }
  const seen = me.live ? `live:${me.roomId}:${me.x},${me.y}` : `${me.roomId}@${me.at}`;
  const sameRoom = meSeen !== null && meSeen.split(':').slice(0, 2).join(':') === `live:${me.roomId}`;
  const moved = meSeen !== null && seen !== meSeen;
  const first = meSeen === null;
  meSeen = seen;

  // seguir: si cambiaste de región en el juego, el mapa cambia solo
  if (moved && follow() && M.current()?.id !== me.r) {
    meMarker?.remove();
    meMarker = null;
    M.show(me.r);
  }
  const cur = M.current();
  if (!cur || cur.id !== me.r) {
    meMarker?.remove();
    meMarker = null;
    meRegion = null;
    return;
  }
  const to = [cur.height - me.y, me.x];
  if (!meMarker || meRegion !== cur.id) {
    meMarker?.remove();
    const icon = new M.DivIcon({ className: 'cvl-me-wrap', html: '<span class="cvl-me"><i></i><b>YOU</b></span>', iconSize: [44, 44], iconAnchor: [22, 22] });
    meMarker = new M.Marker(to, { icon, zIndexOffset: 2000, keyboard: false, title: 'You are here' }).addTo(M.map);
    meRegion = cur.id;
    if (moved && follow()) M.map.setView(to, Math.max(M.map.getZoom(), -0.5), { animate: false });
  } else if (moved && sameRoom && me.live) {
    // dentro de la misma sala: se desliza suave y la cámara solo se mueve si te acercas al borde
    glide(meMarker, to, 420);
    if (follow()) {
      const b = M.map.getBounds();
      const pad = 0.28;
      const dLat = (b.getNorth() - b.getSouth()) * pad;
      const dLng = (b.getEast() - b.getWest()) * pad;
      if (to[0] > b.getNorth() - dLat || to[0] < b.getSouth() + dLat || to[1] > b.getEast() - dLng || to[1] < b.getWest() + dLng) {
        M.map.panTo(to, { animate: true, duration: 0.6 });
      }
    }
  } else if (moved) {
    glide(meMarker, to);
    if (follow()) setTimeout(() => M.map.setView(to, M.map.getZoom(), { animate: true }), 50);
  }
  if (!meMarker.isPopupOpen?.()) meMarker.bindPopup(popupHtml(me));
}

// ---------- calibración de la posición en vivo ----------
let calRoom = null;
let calSince = 0;
function learnFromMod() {
  const ml = modLive();
  if (!ml?.player) return;
  const rid = resolveRoom(ml.room, ml.roomName);
  if (!rid) return;
  const now = Date.now();
  if (rid !== calRoom) {
    calRoom = rid;
    calSince = now;
    return;
  }
  if (now - calSince < 1500) return; // recién entrado: la sala aún puede estar cambiando
  sampleRoom(rid, ml.player);
}
// guardaste en un espejo: el personaje está parado frente a él
let fileSeen = null;
function learnFromMirror(summary) {
  if (!summary || summary.source === 'mod' || !summary.mtime) return;
  if (fileSeen === summary.mtime) return;
  const first = fileSeen === null;
  fileSeen = summary.mtime;
  if (first || Date.now() - summary.mtime > 20000) return; // solo un guardado recién hecho
  const ml = modLive();
  if (!ml?.player) return;
  const rid = resolveRoom(ml.room, ml.roomName);
  if (!rid) return;
  const area = DATA.checklist.find((a) => a.points.some((q) => q.roomId === rid));
  const mirror = area?.points.find((q) => q.roomId === rid && q.type === 'save-point');
  const xy = mirror && DATA.pos?.[mirror.id];
  if (xy) sampleExact(rid, ml.player, xy[0], xy[1], `mirror:${mirror.id}`, 120, ml.pc);
}

// "Ajustar": tocas en el mapa dónde estás de verdad
let fixing = false;
function startFix() {
  const M = window.__cvMap;
  const ml = modLive();
  if (!M || !ml?.player) return;
  fixing = true;
  M.map.getContainer().style.cursor = 'crosshair';
  paint();
  M.map.once('click', (e) => {
    fixing = false;
    M.map.getContainer().style.cursor = '';
    const now = modLive();
    const rid = now && resolveRoom(now.room, now.roomName);
    const cur = M.current();
    if (rid && cur && DATA.rooms[rid]?.r === cur.id && now.player) {
      sampleExact(rid, now.player, e.latlng.lng, cur.height - e.latlng.lat, `manual:${rid}`, 200, now.pc);
      meSeen = null;
      paintMe();
    }
    paint();
  });
}

let pickSeen = null;
function learnFromPick(summary, added) {
  if (!summary || summary.source !== 'mod' || !added?.length) return;
  if (pickSeen === summary.snapHash) return;
  pickSeen = summary.snapHash;
  const ml = modLive();
  if (!ml?.player) return;
  const rid = resolveRoom(ml.room, ml.roomName);
  if (!rid) return;
  // solo cuando es una sola cosa nueva: así se sabe con seguridad dónde estabas
  if (added.length === 1) samplePick(added[0], ml.player, rid, ml.pc);
}

function findMe() {
  const M = window.__cvMap;
  const me = whereAmI();
  if (!M || !me) return;
  if (M.current()?.id !== me.r) {
    meMarker?.remove();
    meMarker = null;
    M.show(me.r);
  }
  paintMe();
  const cur = M.current();
  M.map.setView([cur.height - me.y, me.x], Math.max(M.map.getZoom(), 0), { animate: true });
  meMarker?.openPopup();
}

function stateBits() {
  const s = live.state;
  if (s === 'live' && live.modOnline) {
    const me = whereAmI();
    return { dot: 'live', text: `Live in-game${me?.live ? ` · ${esc(me.n ?? '')}` : ''}` };
  }
  if (s === 'live') return { dot: 'live', text: `Live save · ${esc(live.message)}` };
  if (s === 'checking') return { dot: '', text: 'Connecting to your save…' };
  if (s === 'needs-permission') return { dot: 'warn', text: 'Live save paused — click Reconnect' };
  if (s === 'error') return { dot: 'warn', text: esc(live.message) };
  return { dot: '', text: live.server ? 'Live save is off' : '' };
}

function actionButton() {
  const s = live.state;
  if (s === 'live' || s === 'checking') return { act: 'stop', label: 'Stop live sync' };
  if (s === 'needs-permission') return { act: 'reconnect', label: 'Reconnect' };
  if (live.server) return { act: 'server', label: 'Connect save (live)' };
  if (live.supportsHandle) return { act: 'file', label: 'Connect save (live)' };
  return null;
}

async function run(act) {
  try {
    if (act === 'stop') live.stop();
    else if (act === 'reconnect') await live.reconnect();
    else if (act === 'server') await live.startServer(store.get(KEYS.live, {})?.name ?? null);
    else if (act === 'file') await live.pickFile();
  } catch (e) {
    if (e?.name !== 'AbortError') alertLine(e.message);
  }
}

let statusEl;
let btnEl;
let floatEl;
function alertLine(msg) {
  if (statusEl) statusEl.textContent = msg;
}

function paint() {
  const { dot, text } = stateBits();
  const b = actionButton();
  if (isChecklist) {
    if (btnEl) {
      btnEl.hidden = !b;
      if (b) {
        btnEl.textContent = b.label;
        btnEl.dataset.act = b.act;
      }
    }
    if (statusEl) statusEl.innerHTML = text ? `<span class="cvl-pill"><span class="cvl-dot" data-s="${dot}"></span>${text}</span>` : '';
  } else if (floatEl) {
    floatEl.hidden = !text && !b;
    floatEl.innerHTML = `<span class="cvl-pill"><span class="cvl-dot" data-s="${dot}"></span>${text || 'Save'}</span>${
      b ? `<button type="button" data-act="${b.act}">${b.label.replace(' (live)', '')}</button>` : ''
    }${whereAmI() ? `<button type="button" data-act="find-me">Find me</button>${
      ''
    }<label class="cvl-follow"><input type="checkbox" data-act="follow" ${follow() ? 'checked' : ''}> Follow</label>` : ''}<a href="../what-to-do/index.html">What to do?</a>`;
    floatEl.hidden = false;
  }
}

if (isChecklist) {
  const loadBtn = document.getElementById('load-save');
  btnEl = document.createElement('button');
  btnEl.type = 'button';
  btnEl.className = 'cvl-btn';
  btnEl.hidden = true;
  btnEl.addEventListener('click', () => run(btnEl.dataset.act));
  loadBtn?.after(btnEl);
  statusEl = document.createElement('p');
  statusEl.className = 'cvl-status';
  document.getElementById('save-file-name')?.after(statusEl);

  // enlace a "What to do?" en la intro
  const intro = document.querySelector('#completion-checklist .mt-8 p');
  if (intro && !intro.querySelector('[data-cvl-wtd]')) {
    intro.insertAdjacentHTML('beforeend', ' See what you can do next on <a data-cvl-wtd href="../what-to-do/index.html" class="text-primary underline decoration-white/20 underline-offset-4 hover:text-base-header">What to do?</a>');
  }

  // #loc=<id>: abre su grupo, centra y resalta
  const focusLoc = () => {
    const m = location.hash.match(/loc=([^&]+)/);
    if (!m) return;
    const id = decodeURIComponent(m[1]);
    const inputs = [...document.querySelectorAll('#completion-checklist input[data-location-id]')];
    const match = (i) => i.dataset.locationId === id || (i.dataset.locationIds && JSON.parse(i.dataset.locationIds).includes(id));
    const input = inputs.find((i) => match(i) && i.closest('[data-completion-view="category"]')) || inputs.find(match);
    if (!input) return;
    const det = input.closest('details');
    if (det) det.open = true;
    const li = input.closest('li');
    requestAnimationFrame(() => {
      li.scrollIntoView({ block: 'center', behavior: 'smooth' });
      li.classList.remove('cvl-flash');
      void li.offsetWidth;
      li.classList.add('cvl-flash');
      input.focus({ preventScroll: true });
    });
  };
  window.addEventListener('hashchange', focusLoc);
  setTimeout(focusLoc, 60);
} else {
  floatEl = document.createElement('div');
  floatEl.className = 'cvl-float';
  floatEl.hidden = true;
  floatEl.addEventListener('click', (e) => {
    const b = e.target.closest('button[data-act]');
    if (!b) return;
    if (b.dataset.act === 'find-me') findMe();
    else if (b.dataset.act === 'fix') startFix();
    else if (b.dataset.act === 'follow') return;
    else run(b.dataset.act);
  });
  floatEl.addEventListener('change', (e) => {
    if (e.target.matches('[data-act=follow]')) {
      store.set(FOLLOW_KEY, e.target.checked, false);
      if (e.target.checked) findMe();
    }
  });
  document.body.append(floatEl);
  const startMe = () => {
    paintMe();
    setInterval(paintMe, 700); // sigue al mapa cuando cambias de región
    if (/[?&]me=1/.test(location.search)) setTimeout(findMe, 300);
  };
  if (window.__cvMap) startMe();
  else window.addEventListener('cv:map-ready', startMe, { once: true });
  window.addEventListener('storage', (e) => {

    if (e.key === KEYS.save) {
      try {
        const sv = JSON.parse(e.newValue || 'null');
        void sv;
      } catch {}
    }
    if (!e.key || e.key === KEYS.save || e.key === KEYS.mod) {
      paintMe();
      paint();
    }
  });
  window.addEventListener('cv:save-imported', (e) => {

  });

}

live.addEventListener('change', paint);
live.resume().then(paint);
