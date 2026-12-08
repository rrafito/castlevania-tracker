// Páginas dentro del shell de la app: sin menú propio, enlaces y teclas van al shell.
(() => {
  let shell = null;
  try { shell = window.top !== window && window.top.cvShell ? window.top.cvShell : null; } catch {}
  if (!shell) {
    // el shell puede no estar listo aún: reintenta al cargar
    window.addEventListener('DOMContentLoaded', () => {
      try { shell = window.top !== window ? window.top.cvShell : null; } catch {}
    });
  }
  const mark = () => {
    if (!document.documentElement) return false;
    document.documentElement.classList.add('cv-app', 'cv-embed');
    return true;
  };
  if (!mark()) new MutationObserver((m, o) => { if (mark()) o.disconnect(); }).observe(document, { childList: true });

  const S = () => shell || (() => { try { return window.top.cvShell; } catch { return null; } })();

  document.addEventListener('click', (e) => {
    if (e.defaultPrevented || e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
    const a = e.target.closest('a[href]');
    if (!a || a.hasAttribute('download')) return;
    const raw = a.getAttribute('href');
    if (!raw || raw.startsWith('#') || raw.startsWith('javascript:')) return;
    let url;
    try { url = new URL(a.href, location.href); } catch { return; }
    if (url.origin !== location.origin) return; // externos: la app los abre en el navegador
    const here = location.pathname.replace(/index\.html$/, '');
    const there = url.pathname.replace(/index\.html$/, '');
    if (there === here && url.search === location.search && url.hash) return; // ancla en la misma página
    const sh = S();
    if (!sh) return;
    e.preventDefault();
    sh.open(url.href);
  }, true);

  document.addEventListener('keydown', (e) => {
    const sh = S();
    if (sh && sh.key(e)) e.stopPropagation();
  }, true);
  document.addEventListener('mouseup', (e) => {
    const sh = S();
    if (!sh) return;
    if (e.button === 3) { e.preventDefault(); sh.back(); }
    if (e.button === 4) { e.preventDefault(); sh.forward(); }
  });
  window.addEventListener('load', () => S()?.title());
})();
