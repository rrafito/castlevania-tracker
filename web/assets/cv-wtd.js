import DATA from './cv-wtd-data.js';
import { KEYS, SAVE_PATH, store, loadCompleted, saveCompleted, importSave, LiveSave, fmtTime, fmtPct, modLive } from './cv-save.js';
import { resolveRoom } from './cv-live-addon-core.js';

// ---------- utilidades ----------
const $ = (s, r = document) => r.querySelector(s);
const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
const asset = (p) => (p ? p.replace(/^\/castlevania-belmonts-curse\//, '../') : '');
const pageUrl = (href) => {
  if (!href) return null;
  const [path, hash] = href.replace(/^\/castlevania-belmonts-curse\//, '../').split('#');
  return `${path.replace(/\/$/, '')}/index.html${hash ? `#${hash}` : ''}`;
};
const plural = (n, one, many) => `${n} ${n === 1 ? one : many}`;
const ago = (t) => {
  const s = Math.round((Date.now() - t) / 1000);
  if (s < 45) return 'just now';
  if (s < 3600) return `${Math.round(s / 60)} min ago`;
  if (s < 86400) return `${Math.round(s / 3600)} h ago`;
  return new Date(t).toLocaleDateString();
};

// ---------- índices ----------
const regions = DATA.regions;
const regionById = new Map(regions.map((r) => [r.id, r]));
const objById = new Map(DATA.objectives.map((o) => [o.id, o]));
const objectives = DATA.objectives.filter((o) => !o.dupOf); // un solo renglón por grupo del checklist
const groupOf = (id) => DATA.groups.find((g) => g.includes(id)) ?? [id];
const nodes = DATA.progression;
const nodeById = new Map(nodes.map((n) => [n.id, n]));
const abilities = DATA.abilities;
const abilityById = new Map(abilities.map((a) => [a.id, a]));
const typeName = (t) => DATA.types[t]?.name ?? t;
const typeIcon = (t) => asset(DATA.types[t]?.icon);

const regionIdsByLength = regions.map((r) => r.id).sort((a, b) => b.length - a.length);
const regionOfPoint = (pid) => regionIdsByLength.find((r) => pid.startsWith(`${r}-`)) ?? null;
const regionOfGame = new Map(DATA.checklist.map((a) => [a.gameId, a.points[0] ? regionOfPoint(a.points[0].id) : 'masters-quarters']));
const allPointsByRegion = new Map(regions.map((r) => [r.id, []]));
for (const a of DATA.checklist) for (const p of a.points) allPointsByRegion.get(regionOfPoint(p.id))?.push(p.id);

const TYPE_ORDER = DATA.objectiveTypes;
const TYPE_SHORT = { 'attack-upgrade-book': 'ATK Book', 'defense-upgrade-book': 'DEF Book', 'hp-fragment': 'Brave Heart', 'mp-fragment': 'Wise Heart', boss: 'Boss', 'save-point': 'Mirror of Life', 'fast-travel': 'Wharf' };

// ---------- estado ----------
const S = {
  completed: loadCompleted(),
  overrides: store.get(KEYS.abilities, {}) || {},
  deferred: store.get(KEYS.deferred, {}) || {},
  here: store.get(KEYS.here, null),
  save: store.get(KEYS.save, null),
  filters: Object.assign({ off: DATA.defaultOff, later: false, q: '' }, store.get(KEYS.filters, {}) || {}),
  selected: null,
  zoom: 0.5,
  gallery: 0,
};
let C = null; // estado calculado

function compute() {
  const done = S.completed;
  const owned = new Set();
  const derived = {};
  for (const a of abilities) {
    derived[a.id] = done.has(a.bossPoint);
    const ov = S.overrides[a.id];
    if (ov ?? derived[a.id]) owned.add(a.id);
  }
  const visited = new Set(regions.filter((r) => r.id === 'paris-streets' || allPointsByRegion.get(r.id).some((id) => done.has(id))).map((r) => r.id));
  const memo = new Map();
  const nodeDone = (n) => {
    if (memo.has(n.id)) return memo.get(n.id);
    memo.set(n.id, false);
    let v;
    if (n.id === 'castle') v = visited.has('main-hall') || n.preds.every((p) => nodeDone(nodeById.get(p)));
    else if (n.points.length) v = n.points.some((id) => done.has(id));
    else v = n.region === null && n.preds.length > 0 && !/ending/.test(n.id) && n.preds.every((p) => nodeDone(nodeById.get(p)));
    memo.set(n.id, v);
    return v;
  };
  const nodeAvail = (n) => !nodeDone(n) && n.preds.every((p) => nodeDone(nodeById.get(p)));
  for (const n of nodes) nodeDone(n);

  const gateOpen = (rid) => {
    const g = DATA.gates[rid];
    return !g || visited.has(rid) || g.bossPoints.every((id) => done.has(id));
  };
  const regionOpen = (rid) => {
    if (visited.has(rid)) return true;
    if (!gateOpen(rid)) return false;
    return nodes.some((n) => n.region === rid && (nodeDone(n) || nodeAvail(n)));
  };
  const open = new Set(regions.filter((r) => regionOpen(r.id)).map((r) => r.id));
  const ownedKey = [...owned].sort();

  const status = new Map();
  for (const o of objectives) {
    let st = 'reach';
    let why = '';
    if (groupOf(o.id).some((id) => done.has(id))) st = 'done';
    else if (!open.has(o.r)) st = 'locked';
    else if (o.t === 'boss' && o.node) {
      const n = nodeById.get(o.node);
      if (n && !nodeDone(n) && !nodeAvail(n)) {
        st = 'later';
        const miss = n.preds.map((p) => nodeById.get(p)).filter((p) => !nodeDone(p));
        why = `After ${miss.map((p) => p.who || p.title).join(', ')}`;
      }
    }
    if (st === 'reach' && o.after) {
      const pend = o.after.map((id) => nodeById.get(id)).filter((n) => n && !nodeDone(n));
      const blocked = pend.filter((n) => !(o.t !== 'boss' && nodeAvail(n)));
      if (blocked.length) {
        st = 'later';
        why = o.t === 'boss' ? `Needs ${blocked.map((n) => `${n.title}'s arcana`).join(', ')}` : `After ${blocked.map((n) => n.who || n.title).join(', ')}`;
      } else if (pend.length) why = `Defeat ${pend.map((n) => n.who || n.title).join(', ')}`;
    }
    if (st === 'reach') {
      const miss = (o.needs || []).filter((a) => !owned.has(a));
      if (miss.length) {
        st = 'needs';
        why = `Needs ${miss.map((a) => abilityById.get(a)?.name ?? a).join(', ')}`;
      } else if (S.deferred[o.id]) {
        const snap = S.deferred[o.id];
        if (ownedKey.every((a) => snap.includes(a))) {
          st = 'deferred';
          why = 'Marked as not reachable yet';
        }
      }
    }
    status.set(o.id, { st, why });
  }

  // ¿dónde estás?
  let here = null;
  let hereSource = null;
  const ml = modLive();
  const liveId = ml ? resolveRoom(ml.room, ml.roomName) : null;
  const whereRoom = liveId ? DATA.rooms[liveId] : S.save?.where?.roomId ? DATA.rooms[S.save.where.roomId] : null;
  const saveHere = whereRoom?.r ?? (S.save?.hereHint ? regionOfGame.get(S.save.hereHint) : null);
  if (liveId) {
    here = whereRoom.r;
    hereSource = 'live';
  } else if (S.here?.region && (!S.save || !saveHere || (S.here.at ?? 0) > (S.save.importedAt ?? 0))) {
    here = S.here.region;
    hereSource = 'manual';
  } else if (saveHere) {
    here = saveHere;
    hereSource = 'save';
  }
  if (!here || !open.has(here)) {
    const next = nodes.find((n) => n.kind === 'main' && n.region && nodeAvail(n) && open.has(n.region));
    here = next?.region ?? [...open][0] ?? 'paris-streets';
    hereSource = 'guess';
  }

  const me = whereRoom ? (liveId ? { ...whereRoom, how: 'live', at: ml.at } : { ...whereRoom, how: S.save.where.how, at: S.save.importedAt }) : null;
  C = { owned, derived, visited, open, status, nodeDone, nodeAvail, here, hereSource, gateOpen, me };
}

const isShownType = (t) => !S.filters.off.includes(t);
const matchesQuery = (o) => {
  const q = S.filters.q.trim().toLowerCase();
  if (!q) return true;
  return `${o.n} ${o.loc ?? ''} ${typeName(o.t)} ${regionById.get(o.r).name}`.toLowerCase().includes(q);
};
const visibleReach = (o) => C.status.get(o.id).st === 'reach' && isShownType(o.t) && matchesQuery(o);
const visibleLater = (o) => ['needs', 'deferred', 'later'].includes(C.status.get(o.id).st) && isShownType(o.t) && matchesQuery(o);
const sortObjs = (a, b) => TYPE_ORDER.indexOf(a.t) - TYPE_ORDER.indexOf(b.t) || a.x - b.x;

// ---------- render: barra del save ----------
const live = new LiveSave(DATA.checklist);

function renderSave() {
  const el = $('#wtd-save');
  const sv = S.save;
  const server = live.server;
  const st = live.state;
  let dot = 'off';
  let line = 'No save connected. Mark things by hand, or connect your save.';
  if (st === 'live') {
    dot = 'live';
    line = `Live · ${esc(live.message || sv?.fileName || 'save')}${sv?.importedAt ? ` · updated ${ago(sv.importedAt)}` : ''}`;
  } else if (st === 'checking') {
    dot = 'busy';
    line = 'Connecting…';
  } else if (st === 'needs-permission') {
    dot = 'warn';
    line = `Click Reconnect so the browser can read ${esc(live.message || 'your save')} again.`;
  } else if (st === 'error') {
    dot = 'warn';
    line = esc(live.message);
  } else if (sv) {
    dot = 'file';
    line = `Loaded ${esc(sv.fileName)} · ${ago(sv.importedAt)}`;
  }
  if (st === 'off' && live.message) line = `${line} ${esc(live.message)}`;

  const stats = sv
    ? `<dl class="wtd-save-stats"><div><dt>Playtime</dt><dd>${fmtTime(sv.playtime)}</dd></div><div><dt>Completion</dt><dd>${fmtPct(sv.completionCount, sv.completionTotal)}</dd></div></dl>`
    : '';

  const btns = [];
  if (st === 'live' || st === 'checking') btns.push('<button type="button" class="wtd-btn" data-act="live-stop">Stop live sync</button>');
  else if (st === 'needs-permission') btns.push('<button type="button" class="wtd-btn wtd-btn-primary" data-act="live-reconnect">Reconnect</button>');
  else if (server) btns.push('<button type="button" class="wtd-btn wtd-btn-primary" data-act="live-server">Connect save (live)</button>');
  else if (live.supportsHandle) btns.push('<button type="button" class="wtd-btn wtd-btn-primary" data-act="live-file">Connect save file (live)</button>');
  btns.push('<button type="button" class="wtd-btn" data-act="load-once">Load save once</button>');

  let slots = '';
  if (server?.saves?.length > 1) {
    const cur = store.get(KEYS.live, {})?.name ?? '';
    slots = `<label class="wtd-slot">Save file <select data-act="slot"><option value="">Newest</option>${server.saves
      .map((s) => `<option value="${esc(s.name)}" ${s.name === cur ? 'selected' : ''}>${esc(s.name)}</option>`)
      .join('')}</select></label>`;
  }
  const hint = server
    ? `Watching <code>${esc(server.folder)}</code>${server.found ? '' : ' (folder not found yet)'}.`
    : live.supportsHandle
      ? 'Live sync: open the <b>CV Databook</b> app (it reads the save folder by itself), or connect the .sav file directly.'
      : 'Live sync needs the <b>CV Databook</b> app running, or Chrome/Edge.';

  el.innerHTML = `
    <div class="wtd-save-main">
      <p class="wtd-save-line"><span class="wtd-dot" data-state="${dot}"></span><span>${line}</span></p>
      ${stats}
    </div>
    <div class="wtd-save-actions">${btns.join('')}${slots}</div>
    <p class="wtd-save-hint">${hint} Progress is shared with the <a href="../completion-checklist/index.html">Completion Checklist</a> and the <a href="../interactive-map/index.html">Interactive Map</a>; loading a save replaces what is tracked there.</p>
    <button type="button" class="wtd-path" data-act="copy-path" title="Copy save folder path"><span>Save folder</span><code>${esc(SAVE_PATH)}</code></button>
    <p class="wtd-save-error" id="wtd-save-error" hidden></p>`;
}

// ---------- render: kit de habilidades ----------
function renderKit() {
  const el = $('#wtd-kit');
  const keys = DATA.gates['catacombs-of-paris'];
  const tiles = abilities
    .map((a) => {
      const has = C.owned.has(a.id);
      const manual = S.overrides[a.id] !== undefined;
      const from = C.derived[a.id] ? `From your progress: ${a.boss} absorbed.` : `Absorb ${a.boss} to get it.`;
      return `<button type="button" class="wtd-ability" data-ability="${a.id}" aria-pressed="${has}" title="${esc(`${a.name}. ${from}${manual ? ' Set by hand — click to change.' : ' Click to set by hand.'}`)}">
        <img src="${asset(a.icon)}" alt="" width="40" height="40"><span>${esc(a.name)}</span>${manual ? '<i class="wtd-manual" aria-label="set by hand"></i>' : ''}</button>`;
    })
    .join('');
  const keyCount = keys.bossPoints.filter((id) => S.completed.has(id)).length;
  el.innerHTML = `<div class="wtd-kit-head"><h2>Your kit</h2><p>${plural(C.owned.size, 'traversal upgrade', 'traversal upgrades')} · Catacomb keys ${keyCount}/3${
    Object.keys(S.overrides).length ? ' · <button type="button" class="wtd-link" data-act="reset-kit">Use save only</button>' : ''
  }</p></div><div class="wtd-abilities">${tiles}</div>`;
}

// ---------- render: héroe "estás aquí" ----------
function renderHero() {
  const r = regionById.get(C.here);
  const inRegion = objectives.filter((o) => o.r === r.id && visibleReach(o)).sort(sortObjs);
  const allReach = objectives.filter(visibleReach);
  const regionCount = new Set(allReach.map((o) => o.r)).size;
  const chips = inRegion
    .slice(0, 8)
    .map((o) => `<button type="button" class="wtd-chip" data-select="${o.id}"><img src="${asset(o.icon)}" alt="" width="22" height="22">${esc(o.n)}</button>`)
    .join('');
  const more = inRegion.length > 8 ? `<span class="wtd-chip wtd-chip-more">+${inRegion.length - 8} more</span>` : '';
  const src = { live: 'Live from the game.', manual: 'You picked this region.', save: C.me ? 'From your last save.' : 'From your save.', guess: 'Best guess from your progress. Pick your region below.' }[C.hereSource];
  const story = nodes.filter((n) => n.region && C.nodeAvail(n) && n.kind !== 'bad');
  const storyHtml = story.length
    ? `<div class="wtd-story"><h3>Next on the story</h3><ul>${story
        .map((n) => {
          const o = objectives.find((x) => x.node === n.id || (n.points.includes(x.id)));
          const reg = regionById.get(n.region);
          const lock = !C.open.has(n.region) ? ' data-locked' : '';
          return `<li><button type="button" class="wtd-step" data-kind="${n.kind}" ${o ? `data-select="${o.id}"` : ''}${lock}>
            ${n.icon ? `<img src="${asset(n.icon)}" alt="" width="40" height="40">` : '<span class="wtd-step-blank"></span>'}
            <span><b>${esc(n.who ? `${n.title}: ${n.who}` : n.title)}</b><small>${esc(reg?.name ?? n.where ?? '')}${n.unlocks ? ` · unlocks ${esc(n.unlocks)}` : ''}${
              n.kind === 'true' ? ' · true ending route' : n.kind === 'optional' ? ' · optional' : ''
            }</small></span></button></li>`;
        })
        .join('')}</ul></div>`
    : '';
  $('#wtd-hero').innerHTML = `
    <div class="wtd-hero-art" style="background-image:url('${asset(r.thumb)}')"></div>
    <div class="wtd-hero-body">
      <p class="wtd-pill">You are here</p>
      <h2>${esc(r.name)}</h2>
      ${C.me && C.me.r === r.id ? `<p class="wtd-lastseen"><span class="wtd-dot" data-state="live"></span>${esc(C.me.n ?? 'Unknown room')} · ${C.me.how === 'live' ? 'live from the game' : `${{ save: 'room stored in your save', mirror: 'the Mirror of Life you saved at', changed: 'where your last save changed things' }[C.me.how] ?? 'last save'} · ${ago(C.me.at)}`} · <a href="../interactive-map/index.html?map=${encodeURIComponent(C.me.r)}&amp;me=1">Show me on the map</a></p>` : ''}
      <p class="wtd-hero-count">${inRegion.length ? `${plural(inRegion.length, 'objective', 'objectives')} within reach in this region` : 'Nothing left within reach here with the current filters'}</p>
      <div class="wtd-chips">${chips}${more}</div>
      <p class="wtd-hero-total">${plural(allReach.length, 'objective', 'objectives')} within reach with what you have, in ${plural(regionCount, 'region', 'regions')}. <span>${src}</span></p>
    </div>
    ${storyHtml}`;
}

// ---------- render: filtros ----------
function renderFilters() {
  const counts = {};
  for (const o of objectives) if (C.status.get(o.id).st === 'reach' && matchesQuery(o)) counts[o.t] = (counts[o.t] ?? 0) + 1;
  const chips = TYPE_ORDER.map(
    (t) => `<button type="button" class="wtd-filter" data-type="${t}" aria-pressed="${isShownType(t)}" title="${esc(typeName(t))}">
      <img src="${typeIcon(t)}" alt="" width="20" height="20"><span>${esc(TYPE_SHORT[t] ?? typeName(t))}</span><b>${counts[t] ?? 0}</b></button>`,
  ).join('');
  const el = $('#wtd-filters');
  const q = el.querySelector('input[type=search]');
  const focused = document.activeElement === q;
  el.innerHTML = `<div class="wtd-filter-row">${chips}</div>
    <div class="wtd-filter-row wtd-filter-tools">
      <label class="wtd-search"><span class="sr-only">Search objectives</span><input type="search" placeholder="Search name or room" value="${esc(S.filters.q)}"></label>
      <label class="wtd-toggle"><input type="checkbox" data-act="later" ${S.filters.later ? 'checked' : ''}> Show what's not reachable yet</label>
    </div>`;
  if (focused) {
    const nq = el.querySelector('input[type=search]');
    nq.focus();
    nq.setSelectionRange(nq.value.length, nq.value.length);
  }
}

// ---------- render: regiones ----------
function rowHtml(o) {
  const { st, why } = C.status.get(o.id);
  const sub = [typeName(o.t), o.loc].filter(Boolean).join(' · ');
  return `<li><button type="button" class="wtd-row" data-select="${o.id}" data-st="${st}" aria-pressed="${S.selected === o.id}">
    <span class="wtd-row-icon"><img src="${asset(o.icon)}" alt="" width="34" height="34" loading="lazy"></span>
    <span class="wtd-row-text"><b>${esc(o.n)}</b><small>${esc(sub)}</small></span>
    ${why ? `<span class="wtd-row-why">${esc(why)}</span>` : ''}${o.gives ? `<span class="wtd-row-gives">${esc(abilityById.get(o.gives).name)}</span>` : ''}
  </button></li>`;
}

function renderRegions() {
  const order = [C.here, ...regions.map((r) => r.id).filter((id) => id !== C.here)];
  const openHtml = [];
  const lockedHtml = [];
  for (const rid of order) {
    const r = regionById.get(rid);
    const reach = objectives.filter((o) => o.r === rid && visibleReach(o)).sort(sortObjs);
    const later = objectives.filter((o) => o.r === rid && visibleLater(o)).sort(sortObjs);
    const isHere = rid === C.here;
    if (!C.open.has(rid)) {
      const gate = DATA.gates[rid];
      const firstNode = nodes.find((n) => n.region === rid);
      const missing = firstNode ? firstNode.preds.map((p) => nodeById.get(p)).filter((p) => !C.nodeDone(p)).map((p) => p.who || p.title) : [];
      const gateMissing = gate && !C.gateOpen(rid) ? gate.bossNames.filter((_, i) => !S.completed.has(gate.bossPoints[i])) : [];
      const reasons = [];
      if (missing.length) reasons.push(`Opens on the story after ${missing.join(', ')}`);
      if (gateMissing.length) reasons.push(`${gate.label}: still missing ${gateMissing.join(', ')}`);
      const total = objectives.filter((o) => o.r === rid && C.status.get(o.id).st !== 'done' && isShownType(o.t)).length;
      lockedHtml.push(`<li class="wtd-locked"><img src="${asset(r.thumb)}" alt="" width="52" height="52" loading="lazy">
        <div><b>${esc(r.name)}</b><small>${esc(reasons.join(' · ') || 'Not reached yet')}${r.entrances.length ? ` · Entrances from ${esc(r.entrances.join(', '))}` : ''}</small></div>
        <span>${total}</span><button type="button" class="wtd-link" data-here="${rid}">I'm here</button></li>`);
      continue;
    }
    if (!reach.length && !(S.filters.later && later.length) && !isHere) continue;
    const fresh = !C.visited.has(rid);
    const laterBlock = S.filters.later && later.length ? `<p class="wtd-later-head">Not reachable yet · ${later.length}</p><ul class="wtd-rows wtd-rows-later">${later.map(rowHtml).join('')}</ul>` : '';
    openHtml.push(`<section class="wtd-region" ${isHere ? 'data-here' : ''} id="region-${rid}">
      <header>
        <img class="wtd-region-thumb" src="${asset(r.thumb)}" alt="" width="64" height="40" loading="lazy">
        <div><h3>${esc(r.name)}</h3><p>${plural(reach.length, 'objective', 'objectives')}${later.length ? ` · ${later.length} not reachable yet` : ''}${fresh ? ' · not visited yet' : ''}</p></div>
        ${isHere ? '<span class="wtd-here-tag">You are here</span>' : `<button type="button" class="wtd-link" data-here="${rid}">I'm here</button>`}
      </header>
      ${reach.length ? `<ul class="wtd-rows">${reach.map(rowHtml).join('')}</ul>` : '<p class="wtd-empty">Nothing left here with the current filters.</p>'}
      ${laterBlock}
    </section>`);
  }
  $('#wtd-regions').innerHTML = openHtml.join('') +
    (lockedHtml.length ? `<section class="wtd-locked-list"><h3>Areas you can't reach yet</h3><ul>${lockedHtml.join('')}</ul></section>` : '');
}

// ---------- render: tarjeta de detalle ----------
function renderDetail() {
  const box = $('#wtd-detail');
  const o = objById.get(S.selected);
  if (!o) {
    box.innerHTML = `<div class="wtd-detail-empty"><img src="../assets/T_UI_System_Castle.BHa0Uyox_Z1Y4s25.avif" alt="" width="160" height="160"><p>Pick an objective to see where it is and how to get it.</p></div>`;
    document.body.removeAttribute('data-wtd-sheet');
    return;
  }
  const r = regionById.get(o.r);
  const { st, why } = C.status.get(o.id);
  const done = st === 'done';
  const gallery = [...(o.shots || []), ...(o.art ? [o.art] : [])];
  if (S.gallery >= gallery.length) S.gallery = 0;
  const g = gallery[S.gallery];
  const needs = (o.needs || []).map((a) => {
    const ab = abilityById.get(a);
    return `<span class="wtd-need" data-has="${C.owned.has(a)}"><img src="${asset(ab.icon)}" alt="" width="22" height="22">${esc(ab.name)}</span>`;
  });
  const rewards = (o.rewards || []).map((rw) => `<li><img src="${asset(rw.icon)}" alt="" width="36" height="36" loading="lazy"><span><b>${esc(rw.name)}</b><small>${esc(rw.kind)}</small></span></li>`).join('');
  const stats = (o.stats || []).map(([k, v]) => `<span><small>${esc(k)}</small>${esc(v)}</span>`).join('');
  const guide = pageUrl(o.href);
  const how = (o.how || '').split('\n').map((p) => `<p>${esc(p)}</p>`).join('');
  const deferred = !!S.deferred[o.id];
  const nodeNote = o.node && st === 'later' ? `<p class="wtd-note">${esc(why)} on the story route.</p>` : '';

  box.innerHTML = `<article class="wtd-card" data-st="${st}">
    <button type="button" class="wtd-close" data-act="close" aria-label="Close">×</button>
    <p class="wtd-eyebrow"><img src="${typeIcon(o.t)}" alt="" width="18" height="18">${esc(typeName(o.t))}${done ? ' · <em>Completed</em>' : ''}</p>
    <h2>${esc(r.name)}: ${esc(o.n)}</h2>
    <p class="wtd-where">${esc([r.name, o.loc].filter(Boolean).join(' · '))}</p>
    <div class="wtd-map" data-w="${r.w}" data-h="${r.h}">
      <div class="wtd-map-canvas"><img src="${asset(r.image)}" alt="${esc(r.name)} map" draggable="false"></div>
      <span class="wtd-map-label">${esc(r.name)}</span>
      <div class="wtd-map-zoom"><button type="button" data-zoom="-1" aria-label="Zoom out">−</button><button type="button" data-zoom="1" aria-label="Zoom in">+</button></div>
    </div>
    ${g ? `<figure class="wtd-gallery" data-kind="${o.shots && S.gallery < o.shots.length ? 'shot' : 'art'}">
      <div class="wtd-gallery-frame"><img src="${asset(g.src)}" alt="${esc(g.cap)}">
      ${gallery.length > 1 ? `<button type="button" class="wtd-gal-btn" data-gal="-1" aria-label="Previous image">‹</button><button type="button" class="wtd-gal-btn" data-gal="1" aria-label="Next image">›</button><span class="wtd-gal-count">${S.gallery + 1}/${gallery.length}</span>` : ''}</div>
      ${g.cap && g.cap !== o.n ? `<figcaption>${esc(g.cap)}</figcaption>` : ''}</figure>` : ''}
    ${stats ? `<div class="wtd-stats">${stats}</div>` : ''}
    <h3>How to get it</h3>
    <div class="wtd-how">${how}</div>
    ${o.desc ? `<p class="wtd-desc">${esc(o.desc)}</p>` : ''}
    ${nodeNote}
    ${needs.length ? `<h3>You'll need</h3><div class="wtd-needs">${needs.join('')}</div>` : ''}
    ${rewards ? `<h3>${o.t === 'boss' ? 'Absorbing gives you' : 'Rewards'}</h3><ul class="wtd-rewards">${rewards}</ul>` : ''}
    <div class="wtd-actions">
      <a class="wtd-btn wtd-btn-primary" href="../completion-checklist/index.html#loc=${encodeURIComponent(o.id)}">View in checklist</a>
      <a class="wtd-btn" href="../interactive-map/index.html?map=${encodeURIComponent(o.r)}&amp;location=${encodeURIComponent(o.id)}">View on map</a>
      ${guide ? `<a class="wtd-btn wtd-btn-quiet" href="${guide}">Full guide</a>` : ''}
    </div>
    <div class="wtd-actions wtd-actions-small">
      <button type="button" class="wtd-mini" data-act="toggle-done">${done ? 'Mark not completed' : 'Mark complete'}</button>
      ${!done && ['reach', 'deferred'].includes(st) ? `<button type="button" class="wtd-mini" data-act="toggle-defer">${deferred ? 'I can reach it now' : "Can't reach it yet"}</button>` : ''}
    </div>
    ${st === 'deferred' ? '<p class="wtd-note">Hidden from “within reach” until you get a new traversal upgrade.</p>' : ''}
  </article>`;
  placeMap();
  if (matchMedia('(max-width: 1099px)').matches) document.body.setAttribute('data-wtd-sheet', '');
}

function placeMap() {
  const box = $('#wtd-detail .wtd-map');
  const o = objById.get(S.selected);
  if (!box || !o) return;
  const r = regionById.get(o.r);
  const canvas = box.querySelector('.wtd-map-canvas');
  const img = canvas.querySelector('img');
  const cw = box.clientWidth;
  const ch = box.clientHeight;
  const s = S.zoom;
  const w = r.w * s;
  const h = r.h * s;
  const fit = (view, size, at) => (size <= view ? (view - size) / 2 : Math.min(0, Math.max(view - size, view / 2 - at)));
  const left = fit(cw, w, o.x * s);
  const top = fit(ch, h, o.y * s);
  img.style.width = `${w}px`;
  img.style.height = `${h}px`;
  canvas.style.transform = `translate(${left}px, ${top}px)`;
  canvas.querySelectorAll('.wtd-pin').forEach((p) => p.remove());
  const others = objectives.filter((x) => x.r === o.r && x.id !== o.id && C.status.get(x.id).st === 'reach' && isShownType(x.t));
  for (const x of others) {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'wtd-pin wtd-pin-other';
    b.style.left = `${x.x * s}px`;
    b.style.top = `${x.y * s}px`;
    b.dataset.select = x.id;
    b.title = x.n;
    b.setAttribute('aria-label', x.n);
    canvas.append(b);
  }
  if (C.me && C.me.r === o.r) {
    const me = document.createElement('span');
    me.className = 'wtd-pin wtd-pin-me';
    me.style.left = `${C.me.x * s}px`;
    me.style.top = `${C.me.y * s}px`;
    me.title = `You: ${C.me.n ?? ''}`;
    canvas.append(me);
  }
  const pin = document.createElement('span');
  pin.className = 'wtd-pin wtd-pin-main';
  pin.style.left = `${o.x * s}px`;
  pin.style.top = `${o.y * s}px`;
  canvas.append(pin);
}

function renderToc() {
  const n = objectives.filter(visibleReach).length;
  const t = $('#wtd-toc-count');
  if (t) t.textContent = n;
}

function render() {
  compute();
  renderSave();
  renderKit();
  renderHero();
  renderFilters();
  renderRegions();
  renderDetail();
  renderToc();
}

// ---------- acciones ----------
function select(id, { scroll = false } = {}) {
  if (!objById.has(id)) return;
  if (S.selected !== id) S.gallery = 0;
  S.selected = id;
  document.querySelectorAll('.wtd-row[aria-pressed="true"]').forEach((b) => b.setAttribute('aria-pressed', 'false'));
  document.querySelectorAll(`.wtd-row[data-select="${CSS.escape(id)}"]`).forEach((b) => b.setAttribute('aria-pressed', 'true'));
  renderDetail();
  try {
    history.replaceState(null, '', `#obj=${encodeURIComponent(id)}`);
  } catch {}
  if (scroll) document.querySelector(`.wtd-row[data-select="${CSS.escape(id)}"]`)?.scrollIntoView({ block: 'center', behavior: 'smooth' });
}

function setCompleted(id, on) {
  const set = loadCompleted();
  // Doppelganger tiene dos puntos con un solo checkbox: se marcan juntos, como en el checklist
  for (const x of groupOf(id)) on ? set.add(x) : set.delete(x);
  saveCompleted(set);
  S.completed = set;
  render();
}

let toastTimer;
function toast(msg) {
  const t = $('#wtd-toast');
  t.innerHTML = msg;
  t.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => (t.hidden = true), 6000);
}

function showError(msg) {
  const e = $('#wtd-save-error');
  if (!e) return;
  e.textContent = msg;
  e.hidden = !msg;
}

document.addEventListener('click', async (ev) => {
  const t = ev.target.closest('[data-select],[data-act],[data-ability],[data-type],[data-here],[data-zoom],[data-gal]');
  if (!t) return;
  if (t.dataset.select) return select(t.dataset.select, { scroll: !t.classList.contains('wtd-row') });
  if (t.dataset.ability) {
    const id = t.dataset.ability;
    const cur = C.owned.has(id);
    const want = !cur;
    if (want === C.derived[id]) delete S.overrides[id];
    else S.overrides[id] = want;
    store.set(KEYS.abilities, S.overrides);
    return render();
  }
  if (t.dataset.type) {
    const ty = t.dataset.type;
    S.filters.off = S.filters.off.includes(ty) ? S.filters.off.filter((x) => x !== ty) : [...S.filters.off, ty];
    store.set(KEYS.filters, S.filters, false);
    return render();
  }
  if (t.dataset.here) {
    S.here = { region: t.dataset.here, at: Date.now() };
    store.set(KEYS.here, S.here, false);
    render();
    return window.scrollTo({ top: $('#wtd-hero').getBoundingClientRect().top + scrollY - 24, behavior: 'smooth' });
  }
  if (t.dataset.zoom) {
    const steps = [0.25, 0.5, 1];
    const i = Math.max(0, Math.min(steps.length - 1, steps.indexOf(S.zoom) + Number(t.dataset.zoom)));
    S.zoom = steps[i];
    return placeMap();
  }
  if (t.dataset.gal) {
    const o = objById.get(S.selected);
    const n = (o.shots?.length ?? 0) + (o.art ? 1 : 0);
    S.gallery = (S.gallery + Number(t.dataset.gal) + n) % n;
    return renderDetail();
  }
  const act = t.dataset.act;
  try {
    if (act === 'toggle-done') setCompleted(S.selected, C.status.get(S.selected).st !== 'done');
    else if (act === 'toggle-defer') {
      if (S.deferred[S.selected]) delete S.deferred[S.selected];
      else S.deferred[S.selected] = [...C.owned].sort();
      store.set(KEYS.deferred, S.deferred, false);
      render();
    } else if (act === 'close') {
      document.body.removeAttribute('data-wtd-sheet');
    } else if (act === 'reset-kit') {
      S.overrides = {};
      store.set(KEYS.abilities, {});
      render();
    } else if (act === 'load-once') $('#wtd-file').click();
    else if (act === 'live-server') await live.startServer(store.get(KEYS.live, {})?.name ?? null);
    else if (act === 'live-file') await live.pickFile();
    else if (act === 'live-reconnect') await live.reconnect();
    else if (act === 'live-stop') live.stop();
    else if (act === 'copy-path') {
      await navigator.clipboard.writeText(SAVE_PATH);
      t.dataset.copied = 'true';
      setTimeout(() => delete t.dataset.copied, 1200);
    }
  } catch (e) {
    if (e?.name !== 'AbortError') showError(e?.message || String(e));
  }
});

document.addEventListener('change', async (ev) => {
  const t = ev.target;
  if (t.matches('[data-act=later]')) {
    S.filters.later = t.checked;
    store.set(KEYS.filters, S.filters, false);
    render();
  } else if (t.matches('[data-act=slot]')) {
    store.set(KEYS.live, { ...(store.get(KEYS.live, {}) || {}), name: t.value || null }, false);
    if (live.state === 'live') await live.startServer(t.value || null);
  } else if (t.id === 'wtd-file') {
    const f = t.files[0];
    if (!f) return;
    try {
      const { added } = importSave(await f.text(), { fileName: f.name, mtime: f.lastModified, source: 'file' }, DATA.checklist);
      toast(`Loaded <b>${esc(f.name)}</b>${added.length ? ` · ${added.length} newly completed` : ''}`);
    } catch (e) {
      showError(e.message);
    } finally {
      t.value = '';
    }
  }
});

let qTimer;
document.addEventListener('input', (ev) => {
  if (!ev.target.matches('#wtd-filters input[type=search]')) return;
  clearTimeout(qTimer);
  qTimer = setTimeout(() => {
    S.filters.q = ev.target.value;
    render();
  }, 120);
});

document.addEventListener('keydown', (ev) => {
  if (ev.key === 'Escape') document.body.removeAttribute('data-wtd-sheet');
});

let lastToastAt = S.save?.importedAt ?? 0;
function maybeToast(sv) {
  if (!sv || !sv.importedAt || sv.importedAt <= lastToastAt || sv.source === 'file') return;
  lastToastAt = sv.importedAt;
  if (!sv.addedCount) return;
  const names = (sv.added || []).map((id) => objById.get(id)?.n).filter(Boolean);
  if (sv.source === 'mod') {
    toast(`Got <b>${esc(names.slice(0, 3).join(', ') || `${sv.addedCount} new`)}</b>${names.length > 3 ? ` +${names.length - 3}` : ''} · checklist updated`);
    return;
  }
  toast(`Save updated · <b>${sv.addedCount}</b> newly completed${names.length ? `: ${esc(names.slice(0, 4).join(', '))}${names.length > 4 ? '…' : ''}` : ''}`);
}
function refreshFromStorage() {
  S.completed = loadCompleted();
  S.save = store.get(KEYS.save, null);
  S.overrides = store.get(KEYS.abilities, {}) || {};
  render();
  maybeToast(S.save);
}
let lastModRoom = null;
window.addEventListener('storage', (e) => {
  if (e.key === KEYS.mod) {
    const ml = modLive();
    const room = ml ? resolveRoom(ml.room, ml.roomName) : null;
    if (room === lastModRoom) return; // solo repintar al cambiar de sala
    lastModRoom = room;
  }
  if (!e.key || e.key.startsWith('castlevania-belmonts-curse:')) refreshFromStorage();
});
setInterval(() => {
  // si el mod deja de hablar, volver a la posición del save
  const room = modLive() ? lastModRoom : null;
  if (lastModRoom && !room) { lastModRoom = null; refreshFromStorage(); }
}, 5000);
window.addEventListener('pageshow', (e) => e.persisted && refreshFromStorage());
live.addEventListener('change', () => {
  renderSave();
});
window.addEventListener('resize', () => placeMap());
setInterval(() => live.state !== 'off' || S.save ? renderSave() : null, 30000);

// ---------- arranque ----------
render();
const m = location.hash.match(/obj=([^&]+)/);
if (m) select(decodeURIComponent(m[1]), { scroll: true });
live.resume().then(renderSave);
