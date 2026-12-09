// Save compartido: checklist, mapa y "What to do?" leen/escriben lo mismo.
// - Misma clave de localStorage que usa atma.gg para el checklist y el mapa.
// - Importa un .sav una vez, o lo vigila en vivo (servidor.py o permiso del navegador).

export const NS = 'castlevania-belmonts-curse';
export const KEYS = {
  completed: `${NS}:map:completed`,
  save: `${NS}:wtd:save`,
  live: `${NS}:wtd:live`,
  abilities: `${NS}:wtd:abilities`,
  deferred: `${NS}:wtd:deferred`,
  here: `${NS}:wtd:here`,
  filters: `${NS}:wtd:filters`,
  mod: `${NS}:wtd:mod`,
  fileIds: `${NS}:wtd:file-ids`,
};

// Posición en vivo del mod CV Live Tracker (si está instalado). Fresca = menos de 15 s.
export function modLive() {
  const m = store.get(KEYS.mod, null);
  if (!m || !m.room || Date.now() - (m.seen ?? 0) > 15000) return null;
  return m;
}
export const SAVE_PATH = "%USERPROFILE%\\AppData\\LocalLow\\KONAMI\\Castlevania Belmont's Curse";

// ---------- almacenamiento seguro ----------
export const store = {
  get(key, fallback) {
    try {
      const raw = localStorage.getItem(key);
      return raw == null ? fallback : JSON.parse(raw);
    } catch {
      return fallback;
    }
  },
  set(key, value, notify = true) {
    try {
      const raw = JSON.stringify(value);
      localStorage.setItem(key, raw);
      if (notify) announce(key, raw);
      return true;
    } catch {
      return false;
    }
  },
};

// Los scripts de atma.gg solo escuchan el evento "storage", que el navegador no dispara
// en la misma pestaña. Lo simulamos para que checklist/mapa se repinten al instante.
export function announce(key, newValue = null) {
  try {
    window.dispatchEvent(new StorageEvent('storage', { key, newValue }));
  } catch {
    window.dispatchEvent(new CustomEvent('cv:storage', { detail: { key } }));
  }
}

export function loadCompleted() {
  const v = store.get(KEYS.completed, []);
  return new Set(Array.isArray(v) ? v.filter((x) => typeof x === 'string') : []);
}
export function saveCompleted(set) {
  return store.set(KEYS.completed, [...set]);
}

// ---------- lector del .sav (misma lógica que el checklist de atma.gg) ----------
function asMap(o, label) {
  if (!Array.isArray(o?.m_keys) || !Array.isArray(o?.m_values) || o.m_keys.length !== o.m_values.length ||
      o.m_keys.some((k) => typeof k !== 'string' || !k) || new Set(o.m_keys).size !== o.m_keys.length) {
    throw Error(`Invalid save data: ${label}.`);
  }
  return new Map(o.m_keys.map((k, i) => [k, o.m_values[i]]));
}
function asObj(v, label) {
  try {
    const o = typeof v === 'string' ? JSON.parse(v) : v;
    if (!o || typeof o !== 'object' || Array.isArray(o)) throw Error();
    return o;
  } catch {
    throw Error(`Invalid save data: ${label}.`);
  }
}

export function parseSaveText(text) {
  try {
    return JSON.parse(String(text).replace(/^﻿/, ''));
  } catch {
    throw Error("This file could not be read. Choose a valid Castlevania: Belmont's Curse .sav file.");
  }
}

export function parseSave(save, areas) {
  if (!save?.playerSave) throw Error("Choose a Castlevania: Belmont's Curse save file.");
  const ps = save.playerSave;
  if (!Number.isFinite(ps.playTimeInSeconds) || ps.playTimeInSeconds < 0) throw Error('Invalid save data: playtime.');
  const steps = asMap(ps.characterProgressionSteps, 'characterProgressionSteps');
  if ([...steps.values()].some((v) => !Number.isInteger(v) || v < 0 || v > 4)) throw Error('Invalid save data: character progression.');
  for (const k of ['unlockedFastTravelLevels', 'usedBiomeTransitions', 'itemsInInventory']) {
    if (!Array.isArray(ps[k]) || ps[k].some((v) => typeof v !== 'string')) throw Error(`Invalid save data: ${k}.`);
  }
  const inventory = new Set(ps.itemsInInventory);
  const areaById = new Map(areas.map((a) => [a.gameId, a]));
  const entityStates = new Map();
  let completionCount = 0;
  for (const [gameId, raw] of asMap(save.worldSaves, 'worldSaves')) {
    const area = areaById.get(gameId);
    if (!area) throw Error('This save contains an unsupported area.');
    const w = asObj(raw, gameId);
    const hasTotal = area.completionTotal > 0;
    if (!Number.isInteger(w.currentCompletionItemCount) || w.currentCompletionItemCount < 0 ||
        (hasTotal && w.currentCompletionItemCount > area.completionTotal)) throw Error('Invalid save data: completion count.');
    if (hasTotal) completionCount += w.currentCompletionItemCount;
    entityStates.set(gameId, asMap(w.savableEntityStates, `${gameId}.savableEntityStates`));
  }
  const rooms = new Map();
  const roomSigs = {};
  for (const [roomId, raw] of asMap(ps.worldRoomExplorationStates, 'worldRoomExplorationStates')) {
    const r = asObj(raw, roomId);
    if (typeof r.usedRoomSavePoint !== 'boolean') throw Error('Invalid save data: save points.');
    for (const k of ['discoveredSecretZones', 'enteredZDoorIDs']) {
      if (!Array.isArray(r[k]) || r[k].some((v) => !Number.isInteger(v))) throw Error(`Invalid save data: ${k}.`);
    }
    for (const k of ['gpeSpecialActivated', 'discoveredBiomeTransitionsSerializable']) {
      if (!Array.isArray(r[k]) || r[k].some((v) => typeof v !== 'string')) throw Error(`Invalid save data: ${k}.`);
    }
    rooms.set(roomId, r);
    roomSigs[roomId] = hash(typeof raw === 'string' ? raw : JSON.stringify(raw));
  }
  const itemUse = new Map();
  for (const p of areas.flatMap((a) => a.points)) for (const id of new Set(p.itemIds ?? [])) itemUse.set(id, (itemUse.get(id) ?? 0) + 1);

  const completedIds = [];
  const counts = {};
  for (const area of areas) {
    const ents = entityStates.get(area.gameId);
    for (const p of area.points) {
      const room = rooms.get(p.roomId);
      let done = false;
      if (p.saveId && ents?.has(p.saveId)) {
        const e = asObj(ents.get(p.saveId), p.saveId);
        if (typeof e.activated !== 'boolean') throw Error('Invalid save data: pickup state.');
        done = e.activated;
      } else if (!p.saveId && p.itemIds?.length) done = p.itemIds.every((id) => itemUse.get(id) === 1 && inventory.has(id));
      else if (p.type === 'save-point') done = room?.usedRoomSavePoint === true;
      else if (p.type === 'secret-zone') done = room?.discoveredSecretZones.includes(p.secretZoneId) === true;
      else if (p.type === 'boss') done = steps.get(p.characterSaveId) === 4;
      else if (p.type === 'biome-transition') done = ps.usedBiomeTransitions.includes(p.transitionId) || room?.discoveredBiomeTransitionsSerializable.includes(p.transitionId) === true;
      else if (p.type === 'fast-travel') done = ps.unlockedFastTravelLevels.includes(area.levelId);
      else if (['z-door', 'boss-door'].includes(p.type)) done = room?.enteredZDoorIDs.includes(p.doorId) === true;
      else if (p.type === 'elevator') done = room?.enteredZDoorIDs.some((d) => d === p.entranceDoorId || d === p.exitDoorId) === true;
      else if (p.guid) done = room?.gpeSpecialActivated.includes(p.guid) === true;
      if (done && p.saveId && p.roomId) roomSigs[p.roomId] = hash(`${roomSigs[p.roomId] ?? ''}+${p.saveId}`);
      if (done) {
        completedIds.push(p.id);
        counts[p.type] = (counts[p.type] ?? 0) + 1;
      }
    }
  }
  return {
    playtime: ps.playTimeInSeconds,
    completionCount,
    completionTotal: areas.reduce((s, a) => s + a.completionTotal, 0),
    completedIds,
    counts,
    ...guessHere(ps, areas, new Set([...rooms.keys(), ...areas.flatMap((a) => a.points.map((p) => p.roomId))])),
    roomSigs,
    savedRooms: [...rooms].filter(([, r]) => r.usedRoomSavePoint).map(([id]) => id),
  };
}

function hash(str) {
  let h = 5381;
  for (let i = 0; i < str.length; i++) h = ((h << 5) + h + str.charCodeAt(i)) | 0;
  return (h >>> 0).toString(36);
}

// Busca en playerSave un campo tipo "nivel/sala actual" para saber dónde estás.
function guessHere(ps, areas, roomIds) {
  const games = areas.map((a) => a.gameId).sort((a, b) => b.length - a.length);
  const levels = new Map(areas.map((a) => [a.levelId, a.gameId]));
  const skip = new Set(['worldRoomExplorationStates', 'characterProgressionSteps', 'itemsInInventory',
    'usedBiomeTransitions', 'unlockedFastTravelLevels']);
  let best = null;
  let room = null;
  const consider = (key, value) => {
    if (roomIds.has(value)) {
      const sc = /current|last|respawn|checkpoint|spawn|active/i.test(key) ? 3 : 1;
      if (!room || sc > room.score) room = { roomId: value, key, score: sc };
    }
    let gameId = levels.get(value) ?? games.find((g) => value.startsWith(g) || value.includes(g));
    if (!gameId) return;
    const score = /current|last|respawn|checkpoint|spawn|active/i.test(key) ? 3 : /level|world|biome|room|save/i.test(key) ? 2 : 1;
    if (!best || score > best.score) best = { gameId, key, score };
  };
  const walk = (o, depth) => {
    if (!o || typeof o !== 'object' || depth > 3) return;
    for (const [k, v] of Object.entries(o)) {
      if (skip.has(k)) continue;
      if (typeof v === 'string') consider(k, v);
      else if (v && typeof v === 'object' && !Array.isArray(v)) walk(v, depth + 1);
    }
  };
  walk(ps, 0);
  return { hereHint: best ? best.gameId : null, hereRoom: room ? room.roomId : null, hereKey: room?.key ?? best?.key ?? null };
}

export function fmtTime(sec) {
  const t = Math.floor(sec);
  return [Math.floor(t / 3600), Math.floor(t / 60) % 60, t % 60].map((n) => String(n).padStart(2, '0')).join(':');
}
export function fmtPct(n, d) {
  const v = Math.floor((n * 1000) / Math.max(1, d));
  return `${Math.floor(v / 10)}.${v % 10}%`;
}

// Importa el texto de un .sav: reemplaza la completación (igual que "Import" del checklist).
export function importSave(text, meta, areas) {
  const result = parseSave(parseSaveText(text), areas);
  const before = loadCompleted();
  const prev = store.get(KEYS.save, null);
  const where = locate(result, prev);
  const after = new Set(result.completedIds);
  const fromMod = meta.source === 'mod';
  if (fromMod) {
    // lo que ya está en el archivo de guardado nunca se desmarca por una foto en vivo
    for (const id of store.get(KEYS.fileIds, []) || []) after.add(id);
    // la foto en vivo solo suma: nunca desmarca lo que ya estaba marcado
    for (const id of before) after.add(id);
    if (prev && after.size === before.size && [...after].every((id) => before.has(id))) {
      // nada nuevo: solo recordar la foto, sin repintar todo
      store.set(KEYS.save, { ...prev, snapHash: meta.snapHash ?? prev.snapHash }, false);
      return { summary: prev, added: [] };
    }
  } else {
    store.set(KEYS.fileIds, result.completedIds, false);
  }
  const added = [...after].filter((id) => !before.has(id));
  const summary = {
    fileName: meta.fileName ?? 'save',
    mtime: meta.mtime ?? null,
    source: meta.source ?? 'file',
    snapHash: meta.snapHash ?? null,
    importedAt: Date.now(),
    playtime: result.playtime,
    completionCount: result.completionCount,
    completionTotal: result.completionTotal,
    counts: result.counts,
    hereHint: result.hereHint,
    hereRoom: result.hereRoom,
    roomSigs: result.roomSigs,
    where,
    added: added.slice(0, 40),
    addedCount: added.length,
  };
  if (!saveCompleted(after)) throw Error('Completion could not be saved. Allow browser storage and try again.');
  store.set(KEYS.save, summary);
  window.dispatchEvent(new CustomEvent('cv:save-imported', { detail: { summary, added } }));
  return { summary, added };
}

// Dónde estás según el save:
// 1) un campo del save que nombra la sala actual (exacto)
// 2) la sala que cambió desde el save anterior (preferimos la del Mirror of Life donde guardaste)
// 3) lo último que sabíamos
function locate(res, prev) {
  const at = Date.now();
  if (res.hereRoom) return { roomId: res.hereRoom, how: 'save', field: res.hereKey, at };
  const old = prev?.roomSigs;
  if (old) {
    const changed = Object.keys(res.roomSigs).filter((id) => old[id] !== res.roomSigs[id]);
    if (changed.length) {
      const mirror = changed.find((id) => res.savedRooms.includes(id));
      return { roomId: mirror ?? changed[changed.length - 1], how: mirror ? 'mirror' : 'changed', changed: changed.length, at };
    }
    if (prev?.where) return prev.where;
  }
  return prev?.where ?? null;
}

// ---------- IndexedDB para recordar el archivo elegido (modo navegador) ----------
function idb() {
  return new Promise((resolve, reject) => {
    const req = indexedDB.open('cv-wtd', 1);
    req.onupgradeneeded = () => req.result.createObjectStore('kv');
    req.onsuccess = () => resolve(req.result);
    req.onerror = () => reject(req.error);
  });
}
async function idbGet(key) {
  try {
    const db = await idb();
    return await new Promise((res) => {
      const r = db.transaction('kv').objectStore('kv').get(key);
      r.onsuccess = () => res(r.result ?? null);
      r.onerror = () => res(null);
    });
  } catch {
    return null;
  }
}
async function idbSet(key, val) {
  try {
    const db = await idb();
    await new Promise((res) => {
      const tx = db.transaction('kv', 'readwrite');
      tx.objectStore('kv').put(val, key);
      tx.oncomplete = tx.onerror = () => res();
    });
  } catch {}
}

// ---------- conexión en vivo ----------
// mode "server": servidor.py lee la carpeta de saves (cualquier navegador, sin permisos)
// mode "handle": el navegador recuerda el archivo (Chrome/Edge)
export class LiveSave extends EventTarget {
  constructor(areas, { interval = 1000 } = {}) {
    super();
    this.areas = areas;
    this.interval = interval;
    this.state = 'off'; // off | checking | live | needs-permission | error
    this.mode = null;
    this.message = '';
    this.server = null; // {folder, found, saves}
    this.timer = null;
    this.handle = null;
    this.busy = false;
    this.lastSeen = null;
    this.supportsHandle = 'showOpenFilePicker' in window;
  }

  _set(state, message = '') {
    this.state = state;
    this.message = message;
    this.dispatchEvent(new CustomEvent('change'));
  }

  async probeServer() {
    try {
      const r = await fetch('/api/save/info', { cache: 'no-store' });
      if (!r.ok) return null;
      const j = await r.json();
      this.server = j.ok ? j : null;
      return this.server;
    } catch {
      return null;
    }
  }

  // Al cargar cualquier página: reanuda si estaba activo.
  async resume() {
    const pref = store.get(KEYS.live, null);
    const server = await this.probeServer();
    // en la app de escritorio, conectar solo la primera vez
    if (!pref && server && (window.cvApp || document.documentElement.classList.contains('cv-app'))) return this.startServer(null);
    if (!pref?.enabled) return this._set('off');
    if (pref.mode === 'server') {
      if (server) return this.startServer(pref.name ?? null);
      return this._set('off', 'Open the CV Databook app to resume live sync.');
    }
    if (pref.mode === 'handle' && this.supportsHandle) {
      const h = await idbGet('save-handle');
      if (!h) return this._set('off');
      this.handle = h;
      this.mode = 'handle';
      const perm = await h.queryPermission?.({ mode: 'read' });
      if (perm === 'granted') return this._startTimer();
      return this._set('needs-permission', h.name);
    }
    this._set('off');
  }

  async startServer(name = null) {
    const server = this.server ?? (await this.probeServer());
    if (!server) return this._set('error', 'The CV Databook app is not running.');
    this.mode = 'server';
    this.serverName = name;
    store.set(KEYS.live, { enabled: true, mode: 'server', name }, false);
    return this._startTimer();
  }

  async pickFile() {
    if (!this.supportsHandle) throw Error('This browser cannot keep a file connected. Use Chrome or Edge, or open the CV Databook app.');
    const [h] = await window.showOpenFilePicker({
      id: 'cv-belmonts-curse-save',
      types: [{ description: "Belmont's Curse save", accept: { 'application/octet-stream': ['.sav'] } }],
      excludeAcceptAllOption: false,
      multiple: false,
    });
    this.handle = h;
    this.mode = 'handle';
    await idbSet('save-handle', h);
    store.set(KEYS.live, { enabled: true, mode: 'handle' }, false);
    this.lastSeen = null;
    return this._startTimer();
  }

  async reconnect() {
    if (!this.handle) return this.pickFile();
    const perm = await this.handle.requestPermission?.({ mode: 'read' });
    if (perm !== 'granted') return this._set('needs-permission', this.handle.name);
    return this._startTimer();
  }

  stop() {
    clearInterval(this.timer);
    clearInterval(this.modTimer);
    this.timer = null;
    this.modTimer = null;
    store.set(KEYS.live, { ...(store.get(KEYS.live, {}) ?? {}), enabled: false }, false);
    this._set('off');
  }

  _startTimer() {
    clearInterval(this.timer);
    clearInterval(this.modTimer);
    this._set('checking');
    this.tick(true);
    this.timer = setInterval(() => this.tick(false), this.interval);
    if (this.mode === 'server') this.modTimer = setInterval(() => this.pollMod(), 400);
  }

  // Progreso en vivo desde el mod 1.1: la misma estructura que el .sav, sin esperar a que el juego guarde
  async pollSnapshot(snap) {
    const fresh = snap && snap.ageMs != null && snap.ageMs < 15000;
    this.snapOnline = !!fresh;
    if (!fresh) return;
    const last = store.get(KEYS.save, null);
    if (last?.snapHash === snap.hash) return; // otra página ya lo importó
    const r = await fetch('/api/livesave', { cache: 'no-store' });
    if (!r.ok) return;
    const hash = r.headers.get('X-Hash') || snap.hash;
    try {
      importSave(await r.text(), { fileName: 'Live game', mtime: Date.now(), source: 'mod', snapHash: hash }, this.areas);
    } catch (e) {
      // una foto incompleta no debe borrar el progreso: se ignora
      console.warn('live snapshot ignored:', e?.message);
    }
  }

  // Sala en vivo desde el mod (servidor.py la recibe por /api/live)
  async pollMod() {
    if (this.modBusy) return;
    this.modBusy = true;
    try {
      const r = await fetch('/api/live', { cache: 'no-store' });
      const j = r.ok ? await r.json() : null;
      const live = j?.live;
      const fresh = live && j.ageMs != null && j.ageMs < 8000;
      const prev = store.get(KEYS.mod, null);
      if (!fresh) {
        if (this.modOnline) {
          this.modOnline = false;
          this.dispatchEvent(new CustomEvent('change'));
        }
        return;
      }
      await this.pollSnapshot(j.snapshot);
      // 1.1.9: lista de salas de la zona con su rectángulo en la cuadrícula del juego (para el mapa)
      if (live.worldRooms) {
        const wr = live.worldRooms;
        delete live.worldRooms;
        const k = `${KEYS.live}:rooms:${wr.world}`;
        const prevR = store.get(k, null);
        if (!prevR || prevR.rooms?.length !== wr.rooms?.length || !prevR.cw) store.set(k, { ...wr, cw: live.cw ?? prevR?.cw, ch: live.ch ?? prevR?.ch, at: Date.now() });
      }
      const cam = live.camera ? live.camera.map((v) => Math.round(v * 2) / 2).join(',') : '';
      const pl = live.player ? live.player.map((v) => Math.round(v * 2) / 2).join(',') : '';
      const key = `${live.room}|${live.roomName}|${cam}|${pl}`;
      const now = Date.now();
      if (!prev || prev.key !== key || now - (prev.seen ?? 0) > 5000) {
        store.set(KEYS.mod, { ...live, key, seen: now, at: prev?.key === key ? prev.at : now - j.ageMs });
      }
      if (!this.modOnline) {
        this.modOnline = true;
        this.dispatchEvent(new CustomEvent('change'));
      }
    } catch {
      // servidor viejo sin /api/live: no pasa nada
    } finally {
      this.modBusy = false;
    }
  }

  async tick(force) {
    if (this.busy) return;
    this.busy = true;
    try {
      const last = store.get(KEYS.save, null);
      if (this.mode === 'server') {
        const info = await this.probeServer();
        if (!info) throw Error('The CV Databook app stopped responding.');
        const pick = (this.serverName && info.saves.find((s) => s.name === this.serverName)) || info.saves[0];
        if (!pick) {
          this._set('live', info.found ? 'Waiting for the game to create a save…' : 'Save folder not found yet.');
          return;
        }
        const key = `${pick.name}@${pick.mtime}`;
        const already = last && last.source === 'server' && `${last.fileName}@${last.mtime}` === key;
        // el archivo se importa siempre que cambie (es lo que el juego guardó de verdad)
        const seenFile = this.lastFileKey === key || store.get(KEYS.fileIds + ':key', null) === key;
        if (!already && !seenFile) {
          this.lastFileKey = key;
          store.set(KEYS.fileIds + ':key', key, false);
          const r = await fetch(`/api/save/file?name=${encodeURIComponent(pick.name)}`, { cache: 'no-store' });
          if (!r.ok) throw Error('Could not read the save file.');
          importSave(await r.text(), { fileName: pick.name, mtime: pick.mtime, source: 'server' }, this.areas);
        }
        this.lastSeen = key;
        this._set('live', pick.name);
      } else if (this.mode === 'handle') {
        const f = await this.handle.getFile();
        const key = `${f.name}@${f.lastModified}`;
        const already = last && last.source === 'handle' && `${last.fileName}@${last.mtime}` === key;
        if (!already) importSave(await f.text(), { fileName: f.name, mtime: f.lastModified, source: 'handle' }, this.areas);
        this.lastSeen = key;
        this._set('live', f.name);
      }
    } catch (e) {
      if (e?.name === 'NotAllowedError' || e?.name === 'SecurityError') {
        clearInterval(this.timer);
        this._set('needs-permission', this.handle?.name ?? '');
      } else {
        this._set('error', e?.message || String(e));
      }
    } finally {
      this.busy = false;
    }
  }
}
