// Página "About": versiones, estado, enlaces y créditos.
import { APP_VERSION, MOD_VERSION, GAME_VERSION, RELEASED, REPO, ATMA } from './cv-version.js';
import { KEYS, store, modLive } from './cv-save.js';

const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
const GH = '<svg viewBox="0 0 24 24"><path fill="currentColor" d="M12 2A10 10 0 0 0 2 12c0 4.42 2.87 8.17 6.84 9.5c.5.08.66-.23.66-.5v-1.69c-2.77.6-3.36-1.34-3.36-1.34c-.46-1.16-1.11-1.47-1.11-1.47c-.91-.62.07-.6.07-.6c1 .07 1.53 1.03 1.53 1.03c.87 1.52 2.34 1.07 2.91.83c.09-.65.35-1.09.63-1.34c-2.22-.25-4.55-1.11-4.55-4.92c0-1.11.38-2 1.03-2.71c-.1-.25-.45-1.29.1-2.64c0 0 .84-.27 2.75 1.02c.79-.22 1.65-.33 2.5-.33s1.71.11 2.5.33c1.91-1.29 2.75-1.02 2.75-1.02c.55 1.35.2 2.39.1 2.64c.65.71 1.03 1.6 1.03 2.71c0 3.82-2.34 4.66-4.57 4.91c.36.31.69.92.69 1.85V21c0 .27.16.59.67.5C19.14 20.16 22 16.42 22 12A10 10 0 0 0 12 2"/></svg>';
const BUG = '<svg viewBox="0 0 24 24"><path fill="currentColor" d="M14 12h-4v-2h4m0 6h-4v-2h4m6-6h-2.81a6 6 0 0 0-1.82-1.96L17 4.41L15.59 3l-2.17 2.17a6 6 0 0 0-2.83 0L8.41 3L7 4.41l1.62 1.63C7.88 6.55 7.26 7.22 6.81 8H4v2h2.09c-.05.33-.09.66-.09 1v1H4v2h2v1c0 .34.04.67.09 1H4v2h2.81c1.04 1.79 2.97 3 5.19 3s4.15-1.21 5.19-3H20v-2h-2.09c.05-.33.09-.66.09-1v-1h2v-2h-2v-1c0-.34-.04-.67-.09-1H20z"/></svg>';
const IDEA = '<svg viewBox="0 0 24 24"><path fill="currentColor" d="M12 2a7 7 0 0 1 7 7c0 2.38-1.19 4.47-3 5.74V17a1 1 0 0 1-1 1H9a1 1 0 0 1-1-1v-2.26C6.19 13.47 5 11.38 5 9a7 7 0 0 1 7-7M9 21v-1h6v1a1 1 0 0 1-1 1h-4a1 1 0 0 1-1-1"/></svg>';

function ago(t) {
  if (!t) return '';
  const s = Math.round((Date.now() - t) / 1000);
  if (s < 60) return 'just now';
  if (s < 3600) return `${Math.round(s / 60)} min ago`;
  if (s < 86400) return `${Math.round(s / 3600)} h ago`;
  return new Date(t).toLocaleDateString();
}

function render() {
  const inApp = !!window.cvApp || document.documentElement.classList.contains('cv-app');
  const ml = modLive();
  const sv = store.get(KEYS.save, null);
  const live = store.get(KEYS.live, null);
  const modVer = ml?.mod ?? null;
  const modOld = modVer && modVer !== MOD_VERSION;
  const pct = sv ? Math.floor((sv.completionCount * 1000) / Math.max(1, sv.completionTotal)) / 10 : null;
  const fileLabel = sv ? (sv.source === 'mod' ? 'Connected (updated live from the game)' : sv.fileName) : null;

  document.getElementById('cva-root').innerHTML = `
  <div class="cva-grid">
    <section class="cva-card">
      <h2>Version</h2>
      <dl class="cva-rows">
        <dt>Tracker</dt><dd>${esc(APP_VERSION)} <span style="opacity:.5;font-weight:400">· ${esc(RELEASED)}</span></dd>
        <dt>Game version</dt><dd>Built for ${esc(GAME_VERSION)}</dd>
        <dt>Live mod (bundled)</dt><dd>CVLiveTracker ${esc(MOD_VERSION)}</dd>
        <dt>Live mod (in game)</dt><dd><span class="cva-dot${modVer ? ' on' : ''}"></span>${modVer ? `CVLiveTracker ${esc(modVer)}${modOld ? ' · <span style="color:var(--color-warning)">different from bundled</span>' : ''}` : 'Not detected (open the game)'}</dd>
        <dt>Running as</dt><dd>${inApp ? 'Desktop app (Windows)' : 'Web page'}</dd>
      </dl>
    </section>

    <section class="cva-card">
      <h2>Your setup</h2>
      <dl class="cva-rows">
        <dt>Save file</dt><dd><span class="cva-dot${sv ? ' on' : ''}"></span>${sv ? esc(fileLabel) : 'Not connected'}</dd>
        ${sv?.playtime ? `<dt>Playtime</dt><dd>${esc(sv.playtime)}</dd>` : ''}
        ${sv ? `<dt>Last update</dt><dd>${esc(ago(sv.importedAt))}</dd>` : ''}
        ${pct != null ? `<dt>Completion</dt><dd>${esc(pct)}%</dd>` : ''}
        <dt>Live sync</dt><dd><span class="cva-dot${live?.enabled ? ' on' : ''}"></span>${live?.enabled ? (ml ? `In game · ${esc(ml.roomName ?? ml.room ?? '')}` : 'On, waiting for the game') : 'Off'}</dd>
      </dl>
    </section>

    <section class="cva-card wide">
      <h2>Issues &amp; requests</h2>
      <p>Found a bug, something marked wrong, or have an idea? Open an issue on GitHub. Screenshots and the file <code>BepInEx\\cv-live-diagnostics.txt</code> help a lot with live-sync problems.</p>
      <div class="cva-btns">
        <a class="cva-btn primary" href="${REPO}/issues/new" target="_blank" rel="noopener">${BUG}Report an issue</a>
        <a class="cva-btn" href="${REPO}/issues/new?labels=enhancement" target="_blank" rel="noopener">${IDEA}Request a feature</a>
        <a class="cva-btn" href="${REPO}" target="_blank" rel="noopener">${GH}rrafito/castlevania-tracker</a>
      </div>
    </section>

    <section class="cva-card wide">
      <h2>Credits</h2>
      <p><b>Guide content by <a href="${ATMA}" target="_blank" rel="noopener">atma.gg</a>, used with permission.</b> The interactive map, completion checklist, database pages, item and boss data, map art and icons all come from the atma.gg guide for Castlevania: Belmont's Curse. This tracker would not exist without their work — please visit and support them.</p>
      <p>Tracker, <i>What to do?</i>, save reading, live sync, desktop app and the CVLiveTracker mod by <a href="https://github.com/rrafito" target="_blank" rel="noopener">rrafito</a>.</p>
      <div class="cva-btns">
        <a class="cva-btn" href="${ATMA}" target="_blank" rel="noopener">Visit atma.gg</a>
      </div>
    </section>

    <section class="cva-card wide">
      <h2>Shortcuts</h2>
      <div class="cva-keys">
        <kbd>Ctrl K</kbd><span>Search the guide</span>
        <kbd>1</kbd><span>What to do?</span>
        <kbd>2</kbd><span>Interactive Map</span>
        <kbd>3</kbd><span>Completion Checklist</span>
        <kbd>Alt ← / Alt →</kbd><span>Back / forward</span>
        <kbd>F5</kbd><span>Reload the current page</span>
      </div>
    </section>
  </div>
  <p class="cva-fine">Castlevania Tracker is an unofficial fan project. It is not affiliated with Konami. Guide content from atma.gg is used with their permission. Castlevania is a trademark of Konami Digital Entertainment. The tracker only reads your save file and the game's memory; it never changes your save.</p>`;
}

render();
window.addEventListener('storage', (e) => { if (!e.key || e.key === KEYS.save || e.key === KEYS.mod || e.key === KEYS.live) render(); });
setInterval(render, 5000);
