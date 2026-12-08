#!/usr/bin/env python3
"""Genera assets/cv-shell-data.js: menú (con iconos del sitio) e índice de páginas para la búsqueda.
Uso: python build_shell.py <carpeta que contiene castlevania-belmonts-curse/>"""
import glob, html, json, os, re, sys

ROOT = os.path.join(os.path.abspath(sys.argv[1]), 'castlevania-belmonts-curse')
s = open(os.path.join(ROOT, 'index.html'), encoding='utf8').read()
a = s.find('data-sidebar="menu"'); b = s.find('</aside>', a)
nav = s[a:b]
groups = [{'title': None, 'items': []}]
for m in re.finditer(r'<summary[^>]*>\s*<span[^>]*>([^<]+)</span>|<a href="\./([^"]+)"[^>]*>(<svg.*?</svg>)?([^<]*)</a>', nav, re.S):
    if m.group(1):
        groups.append({'title': html.unescape(m.group(1)).strip().title(), 'items': []})
        continue
    path = m.group(2).replace('index.html', '')
    if path == '':
        continue  # Home del sitio: lo reemplaza "What to do?" en la app
    svg = re.sub(r'\s+', ' ', (m.group(3) or '')).replace('class="size-6 shrink-0"', '')
    groups[-1]['items'].append({'path': '/castlevania-belmonts-curse/' + path, 'label': html.unescape(m.group(4)).strip(), 'icon': svg})

pages = []
for f in glob.glob(os.path.join(ROOT, '**', 'index.html'), recursive=True):
    rel = os.path.relpath(f, ROOT).replace('\\', '/')
    if rel.startswith('app/'):
        continue
    t = open(f, encoding='utf8').read(4000)
    m = re.search(r'<title>(.*?)</title>', t, re.S)
    title = html.unescape(m.group(1)).replace(" | Castlevania: Belmont's Curse Databook", '').strip() if m else rel
    if title.startswith("Castlevania: Belmont's Curse Databook"):
        title = 'Home'
    sec = rel.split('/')[0] if '/' in rel else ''
    pages.append({'t': title, 'p': '/castlevania-belmonts-curse/' + rel.replace('index.html', ''), 's': sec})
pages.sort(key=lambda p: (p['p'].count('/'), p['t']))
out = os.path.join(ROOT, 'assets', 'cv-shell-data.js')
open(out, 'w', encoding='utf8').write('export default ' + json.dumps({'nav': groups, 'pages': pages}, ensure_ascii=False, separators=(',', ':')) + ';\n')
print('nav groups', len(groups), 'pages', len(pages), 'KB', os.path.getsize(out) // 1024)
