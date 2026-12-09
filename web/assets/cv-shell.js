// Shell de la app: menú fijo + páginas en paneles que se cargan una vez y no parpadean.
import SHELL from './cv-shell-data.js';
import WTD from './cv-wtd-data.js';
import { KEYS, store, modLive } from './cv-save.js';
import { resolveRoom } from './cv-live-addon-core.js';

const BASE = '/castlevania-belmonts-curse/';
const LAST = 'castlevania-belmonts-curse:shell:last';
const $ = (s) => document.querySelector(s);
const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
const cleanTitle = (t) => (t || '').replace(" | Castlevania: Belmont's Curse Databook", '').replace(/^Castlevania: Belmont's Curse Databook.*/, 'Home').trim();

// páginas que se quedan cargadas (cambiar entre ellas es instantáneo)
const KEEP = [
  { id: 'wtd', path: BASE + 'what-to-do/', label: 'What to do?', key: '1' },
  { id: 'map', path: BASE + 'interactive-map/', label: 'Interactive Map', key: '2' },
  { id: 'checklist', path: BASE + 'completion-checklist/', label: 'Completion Checklist', key: '3' },
];

const norm = (u) => {
  const url = new URL(u, location.href);
  if (url.pathname.endsWith('/index.html')) url.pathname = url.pathname.slice(0, -10);
  if (!url.pathname.endsWith('/') && !/\.[a-z0-9]+$/i.test(url.pathname)) url.pathname += '/';
  return url;
};
const frameUrl = (url) => url.pathname + 'index.html' + url.search + url.hash;

// ---------- paneles con doble buffer ----------
class Pane {
  constructor(id, persistent) {
    this.id = id;
    this.persistent = persistent;
    this.el = document.createElement('section');
    this.el.className = 'sh-pane';
    this.el.dataset.pane = id;
    this.frames = [0, 1].map(() => {
      const f = document.createElement('iframe');
      f.className = 'sh-frame';
      f.setAttribute('title', id);
      this.el.append(f);
      return f;
    });
    this.cur = 0;
    this.url = null; // URL cargada en el frame visible
    this.loading = null;
    $('#sh-panes').append(this.el);
  }
  get frame() { return this.frames[this.cur]; }
  get win() { try { return this.frame.contentWindow; } catch { return null; } }
  title() { try { return cleanTitle(this.frame.contentDocument?.title); } catch { return ''; } }

  go(url, { silent = false } = {}) {
    const same = this.url && this.url.pathname === url.pathname && this.url.search === url.search;
    if (same) {
      if (url.hash && url.hash !== this.url.hash) {
        try { this.win.location.hash = url.hash; } catch {}
      }
      this.url = url;
      return Promise.resolve();
    }
    if (this.loading && this.loading.url.href === url.href) return this.loading.p;
    const spareIdx = 1 - this.cur;
    const spare = this.frames[spareIdx];
    const token = Symbol('load');
    if (!silent) progress.start();
    const p = new Promise((resolve) => {
      const done = () => {
        spare.removeEventListener('load', done);
        if (this.loading?.token !== token) return resolve();
        this.loading = null;
        const old = this.frame;
        this.cur = spareIdx;
        this.url = url;
        spare.classList.add('on');
        old.classList.remove('on');
        // libera memoria del frame viejo cuando termina la transición
        setTimeout(() => { if (old !== this.frame) old.src = 'about:blank'; }, 260);
        if (!silent) progress.done();
        resolve();
      };
      spare.addEventListener('load', done);
    });
    this.loading = { url, token, p };
    spare.src = frameUrl(url);
    return p;
  }
  reload() {
    const u = this.url;
    this.url = null;
    if (u) this.go(u);
  }
}

const progress = {
  n: 0,
  start() {
    this.n++;
    const el = $('#sh-progress');
    el.classList.remove('done');
    el.classList.add('run');
  },
  done() {
    this.n = Math.max(0, this.n - 1);
    if (this.n) return;
    const el = $('#sh-progress');
    el.classList.add('done');
    setTimeout(() => el.classList.remove('run', 'done'), 350);
  },
};

const panes = {};
for (const k of KEEP) panes[k.id] = new Pane(k.id, true);
panes.browse = new Pane('browse', false);
let active = null;
const hist = [];
let histPos = -1;

function paneFor(url) {
  const k = KEEP.find((k) => url.pathname === k.path);
  return k ? panes[k.id] : panes.browse;
}

function show(pane) {
  if (active === pane) return;
  for (const p of Object.values(panes)) p.el.classList.toggle('on', p === pane);
  active = pane;
}

async function open(href, { push = true } = {}) {
  let url;
  try { url = norm(href); } catch { return; }
  if (url.origin !== location.origin) return;
  if (url.pathname === BASE + 'app/' || url.pathname === '/' ) url = norm(KEEP[0].path);
  const pane = paneFor(url);
  if (push) {
    hist.splice(histPos + 1);
    hist.push(url.href);
    histPos = hist.length - 1;
  }
  markNav(url);
  const p = pane.go(url);
  // si ya está cargada se ve al instante; si no, seguimos viendo la anterior hasta que termine
  if (pane.url && !pane.loading) show(pane);
  await p;
  if (paneFor(norm(hist[histPos])) !== pane) return;
  show(pane);
  updateTitle();
  try { localStorage.setItem(LAST, url.pathname + url.search + url.hash); } catch {}
}

function back() { if (histPos > 0) open(hist[--histPos], { push: false }); }
function forward() { if (histPos < hist.length - 1) open(hist[++histPos], { push: false }); }

function updateTitle() {
  const t = active?.title();
  document.title = t || 'Castlevania Tracker';
}

// ---------- menú ----------
const ICONS = {
  wtd: '<svg viewBox="0 0 24 24"><path fill="currentColor" d="M12 10.9c-.61 0-1.1.49-1.1 1.1s.49 1.1 1.1 1.1s1.1-.49 1.1-1.1s-.49-1.1-1.1-1.1M12 2C6.48 2 2 6.48 2 12s4.48 10 10 10s10-4.48 10-10S17.52 2 12 2m2.19 12.19L6 18l3.81-8.19L18 6z"/></svg>',
  home: '<svg viewBox="0 0 24 24"><path fill="currentColor" d="M10 20v-6h4v6h5v-8h3L12 3L2 12h3v8z"/></svg>',
  about: '<svg viewBox="0 0 24 24"><path fill="currentColor" d="M11 17h2v-6h-2zm1-8q.425 0 .713-.288T13 8t-.288-.712T12 7t-.712.288T11 8t.288.713T12 9m0 13q-2.075 0-3.9-.788t-3.175-2.137T2.788 15.9T2 12t.788-3.9t2.137-3.175T8.1 2.788T12 2t3.9.788t3.175 2.137T21.213 8.1T22 12t-.788 3.9t-2.137 3.175t-3.175 2.138T12 22"/></svg>',
};
function navItem(path, label, icon, extra = '') {
  return `<a href="${esc(path)}" class="sh-link" data-path="${esc(path)}">${icon}<span>${esc(label)}</span>${extra}</a>`;
}
function buildNav() {
  const first = SHELL.nav[0].items;
  const iconOf = (p) => first.find((i) => i.path === p)?.icon ?? '';
  let h = '<div class="sh-group">';
  h += navItem(BASE, 'Home', ICONS.home);
  h += navItem(KEEP[0].path, 'What to do?', ICONS.wtd, '<kbd>1</kbd>');
  h += navItem(KEEP[1].path, 'Interactive Map', iconOf(KEEP[1].path), '<kbd>2</kbd>');
  h += navItem(KEEP[2].path, 'Completion Checklist', iconOf(KEEP[2].path), '<kbd>3</kbd>');
  h += '</div>';
  const groups = SHELL.nav.slice(1);
  groups.forEach((g, gi) => {
    let items = g.items.map((i) => navItem(i.path, i.label, i.icon)).join('');
    // al final del último grupo (Game System): versión, enlaces y créditos
    if (gi === groups.length - 1) items += navItem(BASE + 'about/', 'About & Credits', ICONS.about);
    h += `<details class="sh-group" open><summary>${esc(g.title)}</summary>${items}</details>`;
  });
  $('#sh-nav').innerHTML = h;
}
function markNav(url) {
  let best = null;
  for (const a of document.querySelectorAll('.sh-link')) {
    const p = a.dataset.path;
    const hit = p === BASE ? url.pathname === BASE : url.pathname.startsWith(p);
    if (hit && (!best || p.length > best.dataset.path.length)) best = a;
  }
  document.querySelectorAll('.sh-link.on').forEach((a) => a.classList.remove('on'));
  best?.classList.add('on');
  best?.scrollIntoView({ block: 'nearest' });
}

// ---------- estado en vivo (abajo del menú) ----------
function renderStatus() {
  const sv = store.get(KEYS.save, null);
  const ml = modLive();
  const room = ml ? resolveRoom(ml.room, ml.roomName) : sv?.where?.roomId;
  const r = room ? WTD.rooms[room] : null;
  const region = r ? WTD.regions.find((x) => x.id === r.r)?.name : null;
  const liveOn = store.get(KEYS.live, null)?.enabled;
  const pct = sv ? `${Math.floor((sv.completionCount * 1000) / Math.max(1, sv.completionTotal)) / 10}%` : null;
  const dot = ml ? 'game' : liveOn ? 'live' : sv ? 'file' : 'off';
  const line1 = ml ? 'Live in-game' : liveOn ? 'Save connected' : sv ? 'Save loaded' : 'No save yet';
  $('#sh-status').innerHTML = `
    <button type="button" class="sh-status-btn" data-sh="where" ${r ? '' : 'disabled'}>
      <span class="sh-dot" data-s="${dot}"></span>
      <span class="sh-status-text"><b>${esc(line1)}</b><small>${r ? esc(`${r.n ?? 'Unknown room'} · ${region}`) : esc(sv ? sv.fileName : 'Connect it in What to do?')}</small></span>
      ${pct ? `<span class="sh-pct">${pct}</span>` : ''}
    </button>
    <a class="sh-credit" href="https://atma.gg/castlevania-belmonts-curse" target="_blank" rel="noopener" title="Guide content used with permission">Guide content by <b>atma.gg</b></a>`;
}

// ---------- búsqueda rápida ----------
const sbox = $('#sh-search');
const sinput = $('#sh-search-input');
const slist = $('#sh-search-results');
let sres = [];
let ssel = 0;
const SEC = { weapons: 'Weapon', relics: 'Relic', arcanas: 'Arcana', 'bosses-and-characters': 'Boss / character', enemies: 'Enemy', items: 'Item', 'tarot-clues': 'Tarot clue', dialogues: 'Dialogue', 'character-skins': 'Skin', achievements: 'Achievement' };
function searchOpen() {
  sbox.hidden = false;
  sinput.value = '';
  searchRun();
  sinput.focus();
}
function searchClose() { sbox.hidden = true; }
function searchRun() {
  const q = sinput.value.trim().toLowerCase();
  const words = q.split(/\s+/).filter(Boolean);
  const all = [...KEEP.map((k) => ({ t: k.label, p: k.path, s: 'app' })), ...SHELL.pages];
  sres = (words.length ? all.filter((p) => words.every((w) => p.t.toLowerCase().includes(w))) : all.slice(0, 3).concat(SHELL.pages.filter((p) => p.p.split('/').length === 4)))
    .map((p) => ({ ...p, score: p.t.toLowerCase().startsWith(q) ? 0 : p.p.split('/').length }))
    .sort((a, b) => a.score - b.score || a.t.localeCompare(b.t))
    .slice(0, 40);
  ssel = 0;
  slist.innerHTML = sres.map((p, i) => `<li role="option" data-i="${i}" aria-selected="${i === 0}"><b>${esc(p.t)}</b><small>${esc(p.s === 'app' ? 'Tracker' : SEC[p.s] ?? (p.s ? p.s.replace(/-/g, ' ') : 'Guide'))}</small></li>`).join('') || '<li class="sh-none">No pages match.</li>';
}
function searchMove(d) {
  if (!sres.length) return;
  ssel = (ssel + d + sres.length) % sres.length;
  slist.querySelectorAll('li').forEach((li, i) => li.setAttribute('aria-selected', i === ssel));
  slist.children[ssel]?.scrollIntoView({ block: 'nearest' });
}
sinput.addEventListener('input', searchRun);
sinput.addEventListener('keydown', (e) => {
  if (e.key === 'ArrowDown') { e.preventDefault(); searchMove(1); }
  else if (e.key === 'ArrowUp') { e.preventDefault(); searchMove(-1); }
  else if (e.key === 'Enter') { const p = sres[ssel]; if (p) { searchClose(); open(p.p); } }
  else if (e.key === 'Escape') searchClose();
});
slist.addEventListener('click', (e) => {
  const li = e.target.closest('li[data-i]');
  if (li) { searchClose(); open(sres[+li.dataset.i].p); }
});
sbox.addEventListener('mousedown', (e) => { if (e.target === sbox) searchClose(); });

// ---------- teclado y clics ----------
function onKey(e) {
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') { e.preventDefault(); searchOpen(); return true; }
  if (e.ctrlKey && ['1', '2', '3'].includes(e.key)) { e.preventDefault(); open(KEEP[+e.key - 1].path); return true; }
  if (e.altKey && e.key === 'ArrowLeft') { e.preventDefault(); back(); return true; }
  if (e.altKey && e.key === 'ArrowRight') { e.preventDefault(); forward(); return true; }
  if (e.key === 'F5' || (e.ctrlKey && e.key.toLowerCase() === 'r')) { e.preventDefault(); active?.reload(); return true; }
  return false;
}
document.addEventListener('keydown', onKey);
document.addEventListener('mouseup', (e) => { if (e.button === 3) back(); if (e.button === 4) forward(); });
document.addEventListener('click', (e) => {
  const a = e.target.closest('a.sh-link');
  if (a) { e.preventDefault(); open(a.dataset.path); return; }
  const b = e.target.closest('[data-sh]');
  if (!b) return;
  if (b.dataset.sh === 'search') searchOpen();
  if (b.dataset.sh === 'where') {
    const sv = store.get(KEYS.save, null);
    const ml = modLive();
    const room = ml ? resolveRoom(ml.room, ml.roomName) : sv?.where?.roomId;
    const r = room ? WTD.rooms[room] : null;
    if (r) open(`${KEEP[1].path}?map=${encodeURIComponent(r.r)}&me=1`);
  }
});

// lo usan las páginas de dentro (cv-embed.js)
window.cvShell = {
  open: (href) => open(href),
  back,
  forward,
  search: searchOpen,
  key: onKey,
  title: () => updateTitle(),
};

window.addEventListener('storage', (e) => {
  if (!e.key || e.key === KEYS.save || e.key === KEYS.mod || e.key === KEYS.live) renderStatus();
});
setInterval(renderStatus, 5000);

// ---------- arranque ----------
buildNav();
renderStatus();
let start = KEEP[0].path;
try {
  const qs = new URLSearchParams(location.search).get('open');
  start = qs || localStorage.getItem(LAST) || start;
} catch {}
open(start).then(() => {
  // precarga el resto en segundo plano para que cambiar sea instantáneo
  const idle = window.requestIdleCallback || ((f) => setTimeout(f, 600));
  idle(() => {
    for (const k of KEEP) if (!panes[k.id].url && !panes[k.id].loading) panes[k.id].go(norm(k.path), { silent: true });
  });
});
