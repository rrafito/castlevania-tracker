// Convierte el ID de sala que manda el mod en una sala del mapa.
import DATA from './cv-wtd-data.js';

const keys = Object.keys(DATA.rooms);
const memo = new Map();
export function resolveRoom(...ids) {
  for (const id of ids) {
    if (!id) continue;
    if (memo.has(id)) {
      if (memo.get(id)) return memo.get(id);
      continue;
    }
    let hit = DATA.rooms[id] ? id : keys.find((r) => r.endsWith(id) || id.endsWith(r)) ?? keys.find((r) => r.includes(id) || id.includes(r)) ?? null;
    memo.set(id, hit);
    if (hit) return hit;
  }
  return null;
}
