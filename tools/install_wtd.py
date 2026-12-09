#!/usr/bin/env python3
"""Instala "What to do?" en la copia offline del databook.

Uso:  python install_wtd.py <carpeta que contiene castlevania-belmonts-curse/>

- Crea castlevania-belmonts-curse/what-to-do/index.html (plantilla = página del checklist)
- Añade "What to do?" al menú lateral de todas las páginas
- Añade la sincronización en vivo al checklist y al mapa interactivo
Se puede ejecutar varias veces sin duplicar nada.
"""
import glob
import os
import re
import sys

SITE = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else '.')
ROOT = os.path.join(SITE, 'castlevania-belmonts-curse')

INACTIVE = 'flex gap-x-4 rounded-lg p-2 text-sm/6 text-base-content hover:bg-base-300 hover:text-base-header'
ACTIVE = INACTIVE + ' bg-base-300 text-base-header'
ICON = ('<svg width="24" height="24" viewBox="0 0 24 24" class="size-6 shrink-0">\n\t<path fill="currentColor" '
        'd="M12 10.9c-.61 0-1.1.49-1.1 1.1s.49 1.1 1.1 1.1s1.1-.49 1.1-1.1s-.49-1.1-1.1-1.1M12 2C6.48 2 2 6.48 2 12s4.48 '
        '10 10 10s10-4.48 10-10S17.52 2 12 2m2.19 12.19L6 18l3.81-8.19L18 6z"></path>\n</svg>')
LINK_RX = re.compile(r'(<li><a href="([^"]*?)completion-checklist/index\.html" class="[^"]*">)(<svg.*?</svg>)Completion Checklist</a></li>', re.S)


def rd(p):
    with open(p, encoding='utf8') as f:
        return f.read()


def wr(p, s):
    os.makedirs(os.path.dirname(p), exist_ok=True)
    with open(p, 'w', encoding='utf8', newline='') as f:
        f.write(s)


def add_menu_link(s, active=False):
    if 'data-wtd-link' in s:
        return s

    def rep(m):
        prefix = m.group(2)
        li = '<li><a href="%swhat-to-do/index.html" class="%s" data-wtd-link>%sWhat to do?</a></li>' % (
            prefix, ACTIVE if active else INACTIVE, ICON)
        return m.group(0) + li
    return LINK_RX.sub(rep, s, count=1)


MAIN = '''<main data-pagefind-body="" class="flex flex-col flex-1 min-w-0 order-2 mx-auto px-4 wtd-main"><section id="what-to-do" class="wtd pt-12 pb-36"><nav class="flex mb-12"><ol class="flex items-center space-x-3"><li><div class="flex"><a href="../index.html" class="text-sm font-medium text-base-content/60 hover:text-base-header">Home</a></div></li><li><div class="flex items-center"><svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" class="size-4 shrink-0 text-base-content/60 -rotate-90">
	<path d="m6 9 6 6 6-6"></path>
</svg><span class="ml-3 text-sm font-medium text-base-content">What to do?</span></div></li></ol></nav>
<h1>What to do?</h1>
<p class="wtd-lede">What you can do right now with what you have.</p>
<section id="wtd-save" class="wtd-save scroll-mt-6" aria-live="polite"></section>
<input id="wtd-file" type="file" accept=".sav" hidden>
<div class="wtd-layout">
  <div class="wtd-col">
    <section id="wtd-hero" class="wtd-hero scroll-mt-6"></section>
    <section id="wtd-kit" class="wtd-kit scroll-mt-6"></section>
    <section id="wtd-filters" class="wtd-filters scroll-mt-6" aria-label="Filters"></section>
    <div id="wtd-regions" class="wtd-regions scroll-mt-6"></div>
  </div>
  <aside id="wtd-detail" class="wtd-detail" aria-live="polite"></aside>
</div>
<div id="wtd-toast" class="wtd-toast" role="status" hidden></div>
<noscript><p>This page needs JavaScript. Open it through the local server (iniciar-servidor.bat).</p></noscript>
</section>%s</main>'''

TOC = '''<nav><h2 class="mb-5 text-lg/6 font-bold text-base-content">Table of Content</h2><ul class="toc-links ml-2 opacity-80 border-l border-slate-700"><li><a href="#wtd-save" data-toc="wtd-save">Your save</a></li><li><a href="#wtd-hero" data-toc="wtd-hero">You are here</a></li><li><a href="#wtd-kit" data-toc="wtd-kit">Your kit</a></li><li><a href="#wtd-regions" data-toc="wtd-regions">By region (<span id="wtd-toc-count">0</span>)</a></li></ul></nav>'''


def build_page():
    s = rd(os.path.join(ROOT, 'completion-checklist', 'index.html'))
    head, body = s.split('</head>', 1)
    title = "What to do? | Castlevania: Belmont's Curse Databook"
    desc = "What you can do right now in Castlevania: Belmont's Curse, based on your save file: objectives within reach, by region, with maps and guides."
    head = re.sub(r'<title>.*?</title>', '<title>%s</title>' % title, head)
    head = re.sub(r'(<meta (?:name|property)="(?:title|og:title|twitter:title)" content=")[^"]*', r'\g<1>' + title.replace('\\', ''), head)
    head = re.sub(r'(<meta (?:name|property)="(?:description|og:description|twitter:description)" content=")[^"]*', r'\g<1>' + desc, head)
    head = head.replace('completion-checklist/index.html', 'what-to-do/index.html').replace('/completion-checklist"', '/what-to-do"')
    head = head.replace('<link rel="stylesheet" href="../assets/Base.FDofeug_.css">',
                        '<link rel="stylesheet" href="../assets/Base.FDofeug_.css"><link rel="stylesheet" href="../assets/cv-wtd.css">')
    body = body.replace('<body>', '<body class="wtd-page">', 1)
    footer = re.search(r'<footer.*?</footer>', body, re.S).group(0)
    body = re.sub(r'<main.*?</main>', lambda m: MAIN % footer, body, count=1, flags=re.S)
    body = re.sub(r'(<aside[^>]*data-sidebar="toc"><div[^>]*>)<nav>.*?</nav>', lambda m: m.group(1) + TOC, body, count=1, flags=re.S)
    body = body.replace('<script type="module" src="../assets/cv-live-addon.js"></script>', '')
    body = re.sub(r'<script type="module" src="\.\./assets/completion-checklist[^"]*"></script>',
                  '<script type="module" src="../assets/cv-wtd.js"></script>', body)
    # menú: checklist inactivo, What to do? activo
    body = body.replace('href="../completion-checklist/index.html" class="%s"' % ACTIVE,
                        'href="../completion-checklist/index.html" class="%s"' % INACTIVE)
    body = add_menu_link(body, active=True)
    wr(os.path.join(ROOT, 'what-to-do', 'index.html'), add_app_support(head + '</head>' + body))


ABOUT_MAIN = """<main data-pagefind-body="" class="flex flex-col flex-1 min-w-0 order-2 mx-auto px-4 wtd-main"><section id="about" class="cva pt-12 pb-36">
<h1>About Castlevania Tracker</h1>
<p class="cva-lede">An unofficial companion tracker for <b>Castlevania: Belmont's Curse</b>, built on top of the atma.gg guide.</p>
<div id="cva-root"></div>
<noscript><p>This page needs JavaScript.</p></noscript>
</section>%s</main>"""


def build_about():
    s = rd(os.path.join(ROOT, 'completion-checklist', 'index.html'))
    head, body = s.split('</head>', 1)
    title = "About | Castlevania Tracker"
    head = re.sub(r'<title>.*?</title>', '<title>%s</title>' % title, head)
    head = head.replace('completion-checklist/index.html', 'about/index.html').replace('/completion-checklist"', '/about"')
    head = head.replace('<link rel="stylesheet" href="../assets/Base.FDofeug_.css">',
                        '<link rel="stylesheet" href="../assets/Base.FDofeug_.css"><link rel="stylesheet" href="../assets/cv-about.css">')
    body = body.replace('<body>', '<body class="cva-page">', 1)
    footer = re.search(r'<footer.*?</footer>', body, re.S).group(0)
    body = re.sub(r'<main.*?</main>', lambda m: ABOUT_MAIN % footer, body, count=1, flags=re.S)
    body = re.sub(r'<aside[^>]*data-sidebar="toc">.*?</aside>', '', body, count=1, flags=re.S)
    body = body.replace('<script type="module" src="../assets/cv-live-addon.js"></script>', '')
    body = re.sub(r'<script type="module" src="\.\./assets/completion-checklist[^"]*"></script>',
                  '<script type="module" src="../assets/cv-about.js"></script>', body)
    body = body.replace('href="../completion-checklist/index.html" class="%s"' % ACTIVE,
                        'href="../completion-checklist/index.html" class="%s"' % INACTIVE)
    body = add_menu_link(body)
    wr(os.path.join(ROOT, 'about', 'index.html'), add_app_support(head + '</head>' + body))


def patch_map_bundle():
    """Expone el mapa Leaflet del sitio para poder dibujar "estás aquí"."""
    for f in glob.glob(os.path.join(ROOT, 'assets', 'InteractiveMap.astro_astro_type_script_index_0_lang.*.js')):
        s = rd(f)
        if '__cvMap' in s:
            continue
        anchor = 'wheelPxPerZoomLevel:180});'
        if s.count(anchor) != 1:
            print('AVISO: no se pudo enganchar el mapa en', f)
            continue
        hook = 'window.__cvMap={map:$,Marker:Rt,DivIcon:rn,current:()=>Vn,show:e=>Qn(e)};window.dispatchEvent(new Event(`cv:map-ready`));'
        wr(f, s.replace(anchor, anchor + hook))


EMBED_RX = re.compile(r'<link rel="stylesheet" href="((?:\.\./)*|\./)assets/Base\.[^"]+\.css">')


def add_app_support(s):
    """cv-app.css + cv-embed.js en el <head>: solo actúan dentro de la app de escritorio."""
    if 'cv-embed.js' in s:
        return s
    m = EMBED_RX.search(s)
    if not m:
        return s
    pre = m.group(1)
    tag = '<link rel="stylesheet" href="%sassets/cv-app.css"><script src="%sassets/cv-embed.js"></script>' % (pre, pre)
    return s[:m.end()] + tag + s[m.end():]


def patch_pages():
    patch_map_bundle()
    n = 0
    for f in glob.glob(os.path.join(ROOT, '**', 'index.html'), recursive=True):
        if os.sep + 'what-to-do' + os.sep in f or os.sep + 'app' + os.sep in f or os.sep + 'about' + os.sep in f:
            continue
        s = rd(f)
        t = add_app_support(add_menu_link(s))
        rel = os.path.relpath(f, ROOT).replace('\\', '/')
        if rel in ('completion-checklist/index.html', 'interactive-map/index.html') and 'cv-live-addon.js' not in t:
            t = t.replace('</body>', '<script type="module" src="../assets/cv-live-addon.js"></script></body>', 1)
        if t != s:
            wr(f, t)
            n += 1
    return n


LEEME = """Copia offline de https://atma.gg/castlevania-belmonts-curse + "What to do?"

CÓMO ABRIRLA
  Doble clic en iniciar-servidor.bat (necesita Python).
  Abre http://localhost:8000/castlevania-belmonts-curse/what-to-do/index.html

WHAT TO DO?
  Menú lateral > What to do?
  - Te dice qué puedes hacer ahora con lo que tienes, región por región,
    con mapa ampliado, imágenes, cómo conseguirlo, requisitos y recompensas.
  - "Connect save (live)": servidor.py lee tu carpeta de saves
      %USERPROFILE%\\AppData\\LocalLow\\KONAMI\\Castlevania Belmont's Curse
    y actualiza What to do?, el Completion Checklist y el Interactive Map
    cada vez que el juego guarda (los tres comparten el mismo progreso).
  - "Load save once": importa un .sav una sola vez (como el botón del checklist).
  - Si abres el sitio con "python -m http.server" en vez de servidor.py,
    Chrome/Edge pueden conectar el .sav directamente (te pedirán permiso).

  Otra carpeta de saves:  python servidor.py --saves "D:\\ruta\\a\\saves"
  Otro puerto:            python servidor.py --port 8080

LIMITACIONES
  - La guía de atma.gg casi nunca dice qué habilidad hace falta para cada objeto.
    Las áreas se abren siguiendo el grafo de Progression Routes del sitio. Si algo
    sale "within reach" y aún no puedes llegar, pulsa "Can't reach it yet": se oculta
    hasta que consigas una habilidad nueva.
  - "You are here" sale del save si trae la sala actual; si no, se estima por tu
    progreso. Puedes elegirla a mano con "I'm here".

tools/  Scripts para regenerar los datos (build_wtd.py) y reinstalar (install_wtd.py).
Se quitaron los scripts de anuncios y analítica del sitio original.
"""

BAT = '@echo off\r\ncd /d "%~dp0"\r\nwhere python >nul 2>nul && (python servidor.py) || (py servidor.py)\r\nif errorlevel 1 pause\r\n'

if __name__ == '__main__':
    build_page()
    build_about()
    n = patch_pages()
    wr(os.path.join(SITE, 'LEEME.txt'), LEEME.replace('\n', '\r\n'))
    with open(os.path.join(SITE, 'iniciar-servidor.bat'), 'w', encoding='ascii', newline='') as f:
        f.write(BAT)
    print('what-to-do/index.html creado; páginas actualizadas:', n)
