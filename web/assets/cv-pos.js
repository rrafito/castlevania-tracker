// Posición en vivo del personaje sobre el mapa.
// El mod manda la posición del personaje en el mundo del juego; aquí se aprende sola la
// relación mundo -> píxeles de cada mapa, con dos tipos de pistas:
//   1) la posición media del personaje en cada sala vs. el centro de esa sala en el mapa
//   2) dónde estaba el personaje justo cuando recogió algo (pista exacta)
import DATA from './cv-wtd-data.js';
import { KEYS, store } from './cv-save.js';

const CAL_KEY = `${KEYS.live}:cal`;
const MAX_ROOM_N = 400;
let cal = store.get(CAL_KEY, null) || {};
// v3: se descarta lo aprendido antes (el mod 1.1.6 a veces mandaba la posición de un personaje viejo)
if (cal.v !== 3) cal = { v: 3, regions: {}, scale: null };
let dirty = 0;
let lastSave = 0;
const fits = new Map(); // región -> { fit, at }

function save(force = false) {
  const now = Date.now();
  if (!force && now - lastSave < 3000) return;
  lastSave = now;
  dirty = 0;
  store.set(CAL_KEY, cal, false);
}
function reg(r) {
  return (cal.regions[r] ||= { rooms: {}, picks: [] });
}

// 1) muestra de "estoy en esta sala en esta posición"
export function sampleRoom(roomId, p) {
  const room = DATA.rooms[roomId];
  if (!room || !p) return;
  const e = (reg(room.r).rooms[roomId] ||= [0, 0, 0]);
  if (e[2] >= MAX_ROOM_N) {
    // media móvil: conserva el peso sin crecer sin fin
    e[0] *= 0.99;
    e[1] *= 0.99;
    e[2] *= 0.99;
  }
  e[0] += p[0];
  e[1] += p[1];
  e[2] += 1;
  dirty++;
  fits.delete(room.r);
  save();
}

// 2) recogiste algo: el personaje estaba encima de ese punto
export function samplePick(id, p, roomId) {
  const xy = DATA.pos?.[id];
  const room = DATA.rooms[roomId];
  if (!xy || !p || !room) return;
  const pt = DATA.checklist.flatMap((a) => a.points).find((q) => q.id === id);
  if (pt && pt.roomId !== roomId) return; // solo si es de la sala donde estás
  const picks = reg(room.r).picks;
  if (picks.some((k) => k[4] === id)) return;
  picks.push([p[0], p[1], xy[0], xy[1], id]);
  if (picks.length > 60) picks.shift();
  fits.delete(room.r);
  save(true);
}

// 3) pista exacta con posición en el mapa (espejo donde guardaste, o la que marcas tú en el mapa)
export function sampleExact(roomId, p, mx, my, tag, w = 25) {
  const room = DATA.rooms[roomId];
  if (!room || !p) return;
  const picks = reg(room.r).picks;
  // una sola por etiqueta (p. ej. el ajuste manual de esta sala se reemplaza)
  for (let i = picks.length - 1; i >= 0; i--) if (picks[i][4] === tag) picks.splice(i, 1);
  picks.push([p[0], p[1], mx, my, tag, w]);
  if (picks.length > 60) picks.shift();
  fits.delete(room.r);
  save(true);
}

export function exactCount(r) {
  return cal.regions[r]?.picks.length ?? 0;
}

function pairsFor(r) {
  const g = cal.regions[r];
  if (!g) return [];
  const out = [];
  for (const [rid, e] of Object.entries(g.rooms)) {
    const room = DATA.rooms[rid];
    if (!room || e[2] < 3) continue;
    out.push({ wx: e[0] / e[2], wy: e[1] / e[2], mx: room.x, my: room.y, w: 1 });
  }
  const exact = g.picks.map((k) => ({ wx: k[0], wy: k[1], mx: k[2], my: k[3], w: k[5] ?? 10, exact: true }));
  // con suficientes pistas exactas repartidas, las medias por sala (menos precisas) ya no hacen falta
  if (exact.length >= 2 && Math.max(spread(exact.map((e) => e.wx)), spread(exact.map((e) => e.wy))) > 8) return exact;
  return out.concat(exact);
}

const spread = (a) => (a.length ? Math.max(...a) - Math.min(...a) : 0);

function lin(xs, ys, ws) {
  // mínimos cuadrados ponderados y = a*x + b
  let sw = 0, sx = 0, sy = 0;
  for (let i = 0; i < xs.length; i++) { sw += ws[i]; sx += ws[i] * xs[i]; sy += ws[i] * ys[i]; }
  const mx = sx / sw, my = sy / sw;
  let sxx = 0, sxy = 0;
  for (let i = 0; i < xs.length; i++) { sxx += ws[i] * (xs[i] - mx) ** 2; sxy += ws[i] * (xs[i] - mx) * (ys[i] - my); }
  if (sxx <= 1e-9) return null;
  const a = sxy / sxx;
  return { a, b: my - a * mx };
}

function rms(P, f) {
  let s = 0, w = 0;
  for (const p of P) {
    const [x, y] = apply(f, p.wx, p.wy);
    s += p.w * ((x - p.mx) ** 2 + (y - p.my) ** 2);
    w += p.w;
  }
  return Math.sqrt(s / w);
}
function apply(f, wx, wy) {
  return [f.ax * wx + f.bx, f.ay * wy + f.by];
}

function fitRegion(r) {
  const P0 = pairsFor(r);
  if (!P0.length) return null;
  const R = P0.filter((p) => !p.exact);
  const P = R.length >= 2 && P0.length - R.length < 2 ? R : P0; // para la escala
  const W = P.map((p) => p.w);
  const sx = spread(P.map((p) => p.wx));
  const sy = spread(P.map((p) => p.wy));
  let f = null;
  // a) cada eje por separado cuando hay suficientes salas repartidas
  if (P.length >= 4 && sx > 8 && sy > 8) {
    const fx = lin(P.map((p) => p.wx), P.map((p) => p.mx), W);
    const fy = lin(P.map((p) => p.wy), P.map((p) => p.my), W);
    if (fx && fy) {
      const ratio = Math.abs(fx.a / fy.a);
      if (ratio > 0.6 && ratio < 1.6 && Math.abs(fx.a) > 0.5) f = { ax: fx.a, bx: fx.b, ay: fy.a, by: fy.b, kind: 'axes' };
    }
  }
  // b) misma escala en los dos ejes (y del juego hacia arriba, y del mapa hacia abajo)
  if (!f) {
    let s = null;
    if (P.length >= 2 && Math.max(sx, sy) > 8) {
      let num = 0, den = 0, sw = 0, mwx = 0, mwy = 0, mmx = 0, mmy = 0;
      for (const p of P) { sw += p.w; mwx += p.w * p.wx; mwy += p.w * p.wy; mmx += p.w * p.mx; mmy += p.w * p.my; }
      mwx /= sw; mwy /= sw; mmx /= sw; mmy /= sw;
      for (const p of P) {
        const dx = p.wx - mwx, dy = p.wy - mwy;
        num += p.w * (dx * (p.mx - mmx) - dy * (p.my - mmy));
        den += p.w * (dx * dx + dy * dy);
      }
      if (den > 0 && num / den > 0.5) s = num / den;
    }
    s ??= cal.scale;
    if (!s) return null;
    let sw = 0, bx = 0, by = 0;
    for (const p of P) { sw += p.w; bx += p.w * (p.mx - s * p.wx); by += p.w * (p.my + s * p.wy); }
    f = { ax: s, bx: bx / sw, ay: -s, by: by / sw, kind: 'uniform' };
  }
  // la escala sale de todas las pistas, pero el desplazamiento de las exactas (si hay):
  // las medias por sala tienen un sesgo fijo que las pistas exactas corrigen
  const E = P0.filter((p) => p.exact);
  if (E.length && P !== E) {
    let sw = 0, bx = 0, by = 0;
    for (const p of E) { sw += p.w; bx += p.w * (p.mx - f.ax * p.wx); by += p.w * (p.my - f.ay * p.wy); }
    f.bx = bx / sw;
    f.by = by / sw;
  }
  f.err = rms(E.length ? E : P, f);
  f.n = P0.length;
  if (f.err > 420) return null; // no cuadra: mejor quedarse con el centro de la sala
  if (f.kind === 'axes' && P.length >= 6 && f.err < 200) {
    cal.scale = (Math.abs(f.ax) + Math.abs(f.ay)) / 2;
    save();
  }
  return f;
}

function fitFor(r) {
  const hit = fits.get(r);
  if (hit && Date.now() - hit.at < 5000) return hit.fit;
  const fit = fitRegion(r);
  fits.set(r, { fit, at: Date.now() });
  return fit;
}

// posición en el mapa (píxeles del mapa de atma) o null si aún no se puede saber
export function project(roomId, p) {
  const room = DATA.rooms[roomId];
  if (!room || !p) return null;
  const f = fitFor(room.r);
  if (!f) return null;
  let [x, y] = apply(f, p[0], p[1]);
  // seguridad: nunca lejos de la sala donde el juego dice que estás
  const [x0, y0, x1, y1] = room.b ?? [room.x, room.y, room.x, room.y];
  const pad = 260;
  if (x < x0 - pad * 2 || x > x1 + pad * 2 || y < y0 - pad * 2 || y > y1 + pad * 2) return null;
  x = Math.min(x1 + pad, Math.max(x0 - pad, x));
  y = Math.min(y1 + pad, Math.max(y0 - pad, y));
  return [Math.round(x), Math.round(y)];
}

export function calibrationInfo(r) {
  const f = fitFor(r);
  return f ? { kind: f.kind, err: Math.round(f.err), n: f.n } : null;
}

export function resetCalibration() {
  cal = { v: 3, regions: {}, scale: null };
  fits.clear();
  save(true);
}
void dirty;
