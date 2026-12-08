#!/usr/bin/env python3
"""Genera los datos de "What to do?" a partir de la copia offline de atma.gg.

Uso:
    python build_wtd.py <carpeta que contiene castlevania-belmonts-curse/>

Escribe castlevania-belmonts-curse/assets/cv-wtd-data.js

Opcional: <carpeta>/tools/requirements.json con requisitos manuales:
    { "paris-streets-room-62-scene-11136": {"needs": ["double-jump"], "note": "texto extra"} }
"""
import re, json, html, os, sys

SITE = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else '.')
ROOT = os.path.join(SITE, 'castlevania-belmonts-curse')
BASE = '/castlevania-belmonts-curse'


def read(p):
    with open(os.path.join(ROOT, p), encoding='utf8') as f:
        return f.read()


def attr_json(s, element_id):
    m = re.search(r'id="%s"[^>]*?data-config="([^"]*)"' % re.escape(element_id), s)
    return json.loads(html.unescape(m.group(1)))


def clean_html_text(frag):
    frag = re.sub(r'<img[^>]*>', '', frag)
    frag = re.sub(r'<a [^>]*>\s*View on interactive map\s*</a>', '', frag)
    frag = re.sub(r'</(p|li|div|h[1-6])>', '\n\n', frag)
    frag = re.sub(r'<br\s*/?>', '\n', frag)
    frag = re.sub(r'<[^>]+>', '', frag)
    frag = html.unescape(frag)
    paras = [re.sub(r'\s+', ' ', p).strip() for p in re.split(r'\n\s*\n', frag)]
    return '\n'.join(p for p in paras if p)


def how_to(path):
    s = read(path)
    m = re.search(r'<section id="how-to-obtain".*?</section>', s, re.S)
    if not m:
        return None
    frag = re.sub(r'<h2[^>]*>.*?</h2>', '', m.group(0), flags=re.S)
    return clean_html_text(frag) or None


map_cfg = attr_json(read('interactive-map/index.html'), 'interactive-map')
chk_cfg = attr_json(read('completion-checklist/index.html'), 'completion-checklist')
types = {t['id']: t for t in map_cfg['types']}

# ---- habilidades de travesía (items/) ---------------------------------------
items_html = read('items/index.html')


def item_art(alt):
    m = re.search(r'<img[^>]*src="\.\./(assets/[^"]+)"[^>]*alt="%s"' % re.escape(alt), items_html)
    if not m:
        m = re.search(r'<img[^>]*alt="%s"[^>]*src="\.\./(assets/[^"]+)"' % re.escape(alt), items_html)
    return BASE + '/' + m.group(1) if m else None


ABILITIES = [
    # id,          nombre,        punto del jefe que la da,  jefe
    ('arcane-whip', 'Arcane Whip', 'paris-streets-4603', 'Leon'),
    ('holy-light', 'Holy Light', 'paris-streets-4997', 'Joan'),
    ('smash', 'Smash', 'clock-tower-2311', 'Talos'),
    ('aerial-rush', 'Aerial Rush', 'library-1752', 'Carmilla'),
    ('double-jump', 'Double Jump', 'notre-dame-3528', 'Death'),
]
abilities = [dict(id=a, name=n, bossPoint=bp, boss=b, icon=item_art(n),
                  how=how_to('items/%s/index.html' % a)) for a, n, bp, b in ABILITIES]

# Puerta sellada de las Catacumbas: 3 llaves (The Fallen, The Warrior, The Prophetess)
GATES = {
    'catacombs-of-paris': dict(
        label='Sealed door to the Catacombs (3 keys)',
        bossPoints=['paris-streets-4603', 'paris-streets-4997', 'holy-innocents-cemetery-2019'],
        bossNames=['Leon', 'Joan', 'Medusa'],
    )
}

howto_cache = {}


def howto_for_href(href):
    if not href:
        return None
    path = href.replace(BASE + '/', '').split('#')[0].strip('/')
    if path in howto_cache:
        return howto_cache[path]
    f = os.path.join(path, 'index.html')
    val = how_to(f) if os.path.exists(os.path.join(ROOT, f)) else None
    howto_cache[path] = val
    return val


OBJECTIVE_TYPES = ['boss', 'weapon', 'relic', 'chest', 'attack-upgrade-book', 'defense-upgrade-book',
                   'hp-fragment', 'mp-fragment', 'save-point', 'fast-travel', 'mirror', 'exp-statue']
DEFAULT_OFF = ['save-point', 'fast-travel', 'mirror', 'exp-statue']

GENERIC = {
    'attack-upgrade-book': "Attack Upgrade Book: permanently increases Rose's ATK by 1.",
    'defense-upgrade-book': "Defense Upgrade Book: permanently increases Rose's DEF by 1.",
    'hp-fragment': "Brave Heart Fragment: collect 4 to permanently increase Rose's max HP by 20.",
    'mp-fragment': "Wise Heart Fragment: collect 4 to permanently increase Rose's max MP by 20.",
    'save-point': 'Mirror of Life (save point). Use it once to count it as visited.',
    'fast-travel': "Ferryman's Wharf: reach it to unlock fast travel.",
    'mirror': 'Mirror.',
    'exp-statue': 'EXP Statue.',
    'chest': 'Open the chest.',
    'relic': 'Relic.',
    'weapon': 'Weapon.',
    'boss': 'Boss / character encounter.',
}

ABILITY_PATTERNS = [
    ('arcane-whip', re.compile(r'arcane whip|whip hook', re.I)),
    ('holy-light', re.compile(r'holy light', re.I)),
    ('smash', re.compile(r'\bsmash\b|destructible block', re.I)),
    ('aerial-rush', re.compile(r'aerial rush', re.I)),
    ('double-jump', re.compile(r'double[- ]jump', re.I)),
]


def needs_from_text(txt):
    return [a for a, rx in ABILITY_PATTERNS if txt and rx.search(txt)]


def location_from_howto(txt, region_name):
    """'Open the chest in Paris Streets (Roof of the Tower).' -> 'Roof of the Tower'"""
    if not txt:
        return None
    first = txt.split('\n')[0]
    m = re.search(r'%s \(([^()]+)\)' % re.escape(region_name), first) or re.search(r'\(([^()]+)\)', first)
    return m.group(1) if m else None


# overrides manuales
overrides = {}
ov_path = os.path.join(SITE, 'tools', 'requirements.json')
if os.path.exists(ov_path):
    with open(ov_path, encoding='utf8') as f:
        overrides = {k: v for k, v in json.load(f).items() if not k.startswith('_')}

# ---- nombres de sala del checklist: "Paris Streets · Central Sewer Drain" ---------
chk_html = read('completion-checklist/index.html')
room_of = {}
for li in re.finditer(r'<li class="flex items-center gap-4 py-2">(.*?)</li>', chk_html, re.S):
    body = li.group(1)
    ids = re.findall(r'data-location-id="([^"]+)"', body)
    lab = re.search(r'<a [^>]*>(.*?)</a>', body, re.S)
    if not ids or not lab:
        continue
    label = html.unescape(re.sub(r'<[^>]+>', '', lab.group(1))).strip()
    room = label.split(' · ', 1)[1] if ' · ' in label else None
    extra = re.search(r'data-location-ids="([^"]+)"', body)
    all_ids = json.loads(html.unescape(extra.group(1))) if extra else ids
    for i in all_ids:
        if room and i not in room_of:
            room_of[i] = room

# ---- miniaturas de región (cartas de bioma de areas/) -----------------------------
areas_html = read('areas/index.html')
thumb_of = {}
for m_ in re.finditer(r'<img src="\.\./(assets/T_UI_Save_BiomeCard_[^"]+)" alt="([^"]+)"', areas_html):
    thumb_of[html.unescape(m_.group(2))] = BASE + '/' + m_.group(1)

# ---- detalles de cada página enlazada (arte, capturas, stats, recompensas) --------
SKIP_IMG = re.compile(r'Frame|Slot|Holder|T_UI_System_|GenericCharm|ArcanaCardBack|CommonUI_|Token_Frame', re.I)
detail_cache = {}


def page_details(href):
    if not href:
        return {}
    path = href.replace(BASE + '/', '').split('#')[0].strip('/')
    if path in detail_cache:
        return detail_cache[path]
    f = os.path.join(ROOT, path, 'index.html')
    if not os.path.exists(f) or path in ('items',):
        detail_cache[path] = {}
        return {}
    s = read(os.path.join(path, 'index.html'))
    main = re.search(r'<main.*?</main>', s, re.S).group(0)
    main = re.sub(r'<aside.*?</aside>|<script.*?</script>|<footer.*?</footer>', '', main, flags=re.S)
    d = {}

    def to_abs(src):
        src = src.split('assets/', 1)[1]
        return BASE + '/assets/' + src

    imgs = [(m_.group(0), m_.group(1)) for m_ in re.finditer(r'<img[^>]*src="([^"]+)"[^>]*>', main)]
    howto = re.search(r'<section id="how-to-obtain".*?</section>', main, re.S)
    shots = []
    if howto:
        for tag, src in re.findall(r'(<img[^>]*src="([^"]+)"[^>]*>)', howto.group(0)):
            alt = html.unescape((re.search(r'alt="([^"]*)"', tag) or [None, ''])[1])
            w = int((re.search(r'width="(\d+)"', tag) or [0, 0])[1])
            if not SKIP_IMG.search(src) and w >= 400:
                shots.append(dict(src=to_abs(src), cap=alt))
    cut = re.search(r'<section id="', main)
    head = main[:cut.start()] if cut else main
    art = None
    for tag, src in [(t, s_) for t, s_ in imgs if t in head]:
        alt = html.unescape((re.search(r'alt="([^"]*)"', tag) or [None, ''])[1])
        if alt and not SKIP_IMG.search(src):
            art = dict(src=to_abs(src), cap=alt)
            break
    if shots:
        d['shots'] = shots
    if art:
        d['art'] = art
    # texto de cabecera: tipo + descripción
    htxt = re.sub(r'<img[^>]*>', '', head)
    htxt = re.sub(r'<(/?)(p|li|div|h\d|dt|dd|span)[^>]*>', '\n', htxt)
    lines = [re.sub(r'\s+', ' ', html.unescape(x)).strip() for x in re.sub(r'<[^>]+>', '', htxt).split('\n')]
    lines = [x for x in lines if x and x not in ('Home',)]
    # quita las migas de pan (las 2 primeras: sección y nombre)
    crumbs = re.findall(r'<nav class="flex mb-12">.*?</nav>', main, re.S)
    nb = len(re.findall(r'<li>', crumbs[0])) if crumbs else 0
    lines = lines[max(0, nb - 1):]
    stats = []
    i = 0
    while i < len(lines) - 1:
        if lines[i] in ('HP', 'ATK', 'DEF', 'EXP', 'MP') and re.fullmatch(r'[\d.,]+', lines[i + 1]):
            stats.append([lines[i], lines[i + 1]])
            i += 2
            continue
        m2 = re.fullmatch(r'(ATK|DEF|HP|MP)\s*([\d.,]+)', lines[i])
        if m2:
            stats.append([m2.group(1), m2.group(2)])
        i += 1
    if stats:
        d['stats'] = stats
    prose = [x for x in lines if len(x) > 25 and not x.startswith('—')]
    if prose:
        d['desc'] = prose[0]
    lore = [x for x in lines if x.startswith('—')]
    if lore:
        d['lore'] = lore[0].lstrip('— ').strip()
    # recompensas (jefes)
    drops = re.search(r'<section id="drops".*?</section>', main, re.S)
    if drops:
        rewards = []
        for a in re.finditer(r'<a href="([^"]+)"[^>]*>(.*?)</a>', drops.group(0), re.S):
            body = a.group(2)
            ic = [src for tag, src in re.findall(r'(<img[^>]*src="([^"]+)"[^>]*>)', body) if not SKIP_IMG.search(src)]
            kind = re.search(r'<p class="mb-2[^"]*">(.*?)</p>', body, re.S)
            name = re.search(r'<h3[^>]*>(.*?)</h3>', body, re.S)
            if name:
                rewards.append(dict(
                    name=html.unescape(re.sub(r'<[^>]+>', '', name.group(1))).strip(),
                    kind=html.unescape(re.sub(r'<[^>]+>', '', kind.group(1))).strip() if kind else '',
                    icon=to_abs(ic[0]) if ic else None))
        if rewards:
            d['rewards'] = rewards
    detail_cache[path] = d
    return d


# ---- grafo de progresión (progression-routes) ------------------------------------
prog_html = read('progression-routes/index.html')
EDGE_KIND = {'text-primary': 'main', 'text-secondary': 'true', 'text-base-content/60': 'optional'}
nodes = {}
for m_ in re.finditer(r'<(a|div) id="([^"]+)" data-progress-node="[^"]+"(?: href="([^"]+)")? style="grid-column:(\d+);grid-row:(\d+)"(.*?)</\1>', prog_html, re.S):
    tag, nid, href, col, row, body = m_.groups()
    title = re.search(r'<h2[^>]*>(.*?)</h2>', body, re.S)
    ps = [html.unescape(re.sub(r'<[^>]+>', '', p_)).strip() for p_ in re.findall(r'<p[^>]*>(.*?)</p>', body, re.S)]
    unlock = re.search(r'Unlocks ([^<]+)</span>', body)
    nodes[nid] = dict(id=nid, title=html.unescape(title.group(1)).strip() if title else nid,
                      who=ps[0] if len(ps) > 1 else None, where=ps[-1] if ps else None,
                      unlocks=unlock.group(1).strip() if unlock else None, row=int(row), col=int(col),
                      preds=[], kind=None)
for m_ in re.finditer(r'<path data-from="([^"]+)" data-to="([^"]+)"(?: data-route="[^"]+")? class="([^"]+)"', prog_html):
    a, b, cls = m_.groups()
    kind = next((v for k, v in EDGE_KIND.items() if k in cls), 'bad' if 'rose' in cls else 'main')
    if b in nodes:
        nodes[b]['preds'].append(a)
        if nodes[b]['kind'] in (None, 'optional') or kind == 'main':
            nodes[b]['kind'] = kind
for n in nodes.values():
    n['kind'] = n['kind'] or 'main'
    if n['id'] == 'the-judge':
        n['kind'] = 'true'

regions, objectives = [], []
region_names = {m['id']: m['name'] for m in map_cfg['maps']}
for order, m in enumerate(map_cfg['maps']):
    entrances = sorted({region_names.get(mm['id']) for mm in map_cfg['maps'] for p in mm['points']
                        if p['type'] == 'biome-transition' and p.get('targetWorldId') == m['id']} - {None})
    regions.append(dict(id=m['id'], name=m['name'], image=m['image'], w=m['width'], h=m['height'], order=order,
                        thumb=thumb_of.get(m['name']), entrances=entrances))
    counts = {}
    for p in m['points']:
        if p['type'] in OBJECTIVE_TYPES:
            k = (p['type'], p['name'])
            counts[k] = counts.get(k, 0) + 1
    seen = {}
    for p in m['points']:
        t = p['type']
        if t not in OBJECTIVE_TYPES:
            continue
        key = (t, p['name'])
        seen[key] = seen.get(key, 0) + 1
        how = howto_for_href(p.get('href'))
        name = p['name']
        if counts[key] > 1:
            name = '%s (%d/%d)' % (name, seen[key], counts[key])
        o = dict(
            id=p['id'], r=m['id'], t=t, n=name, x=p['x'], y=p['y'],
            icon=p.get('popupIcon') or p.get('icon') or types.get(t, {}).get('icon'),
            href=p.get('href'),
            how=how or GENERIC.get(t),
            hasGuide=bool(how),
            loc=room_of.get(p['id']) or location_from_howto(how, m['name']),
            needs=[] if t == 'boss' else needs_from_text(how),
        )
        det = page_details(p.get('href'))
        for k in ('art', 'shots', 'stats', 'desc', 'lore', 'rewards'):
            if det.get(k):
                o[k] = det[k]
        if t == 'boss' and p.get('href'):
            slug = p['href'].rstrip('/').split('/')[-1]
            o['node'] = 'dracula-normal' if slug == 'dracula' else slug
        ov = overrides.get(p['id'])
        if ov:
            if 'needs' in ov:
                o['needs'] = ov['needs']
            if ov.get('note'):
                o['note'] = ov['note']
        objectives.append(o)

boss_gives = {a['bossPoint']: a['id'] for a in abilities}
for o in objectives:
    if o['id'] in boss_gives:
        o['gives'] = boss_gives[o['id']]

# grupos del checklist (un checkbox para varios puntos, p.ej. Doppelganger)
groups = []
for g in re.findall(r'data-location-ids="([^"]+)"', chk_html):
    ids = json.loads(html.unescape(g))
    if ids not in groups:
        groups.append(ids)
for ids in groups:
    members = [o for o in objectives if o['id'] in ids]
    if len(members) > 1:
        first = members[0]
        first['n'] = re.sub(r' \(\d+/\d+\)$', '', first['n'])
        for o in members[1:]:
            o['dupOf'] = first['id']

# nodo -> puntos de jefe y región
for n in nodes.values():
    pts = [o for o in objectives if o.get('node') == n['id']]
    if n['id'] == 'dracula-true':
        pts = [o for o in objectives if o.get('node') == 'dracula-normal']
    n['points'] = [o['id'] for o in pts]
    n['region'] = pts[0]['r'] if pts else ('main-hall' if n['id'] == 'castle' else None)
    n['icon'] = pts[0]['icon'] if pts else None
progression = sorted(nodes.values(), key=lambda n: (n['row'], n['col']))

# objetos que dependen de un jefe ("Defeat Isaac…", "Equip The Builder's arcana…")
for o in objectives:
    req = []
    txt = o.get('how') or ''
    for n in nodes.values():
        if n['who'] and o['t'] != 'boss' and re.search(r'\b(?:Defeat|Absorb) %s\b' % re.escape(n['who']), txt):
            req.append(n['id'])
        if re.search(r"%s's arcana" % re.escape(n['title']), txt) and o.get('node') != n['id']:
            req.append(n['id'])
    if req:
        o['after'] = sorted(set(req))

# posición de cada sala en su mapa (promedio de sus puntos) para "estás aquí" en el mapa
map_pts = {p['id']: (m['id'], p['x'], p['y']) for m in map_cfg['maps'] for p in m['points']}
acc = {}
for a in chk_cfg:
    for p in a['points']:
        mp = map_pts.get(p['id'])
        if not mp:
            continue
        e = acc.setdefault(p['roomId'], dict(r=mp[0], xs=[], ys=[], n=None))
        e['xs'].append(mp[1])
        e['ys'].append(mp[2])
        e['n'] = e['n'] or room_of.get(p['id'])
rooms = {rid: dict(r=e['r'], x=round(sum(e['xs']) / len(e['xs'])), y=round(sum(e['ys']) / len(e['ys'])), n=e['n'],
                   b=[min(e['xs']), min(e['ys']), max(e['xs']), max(e['ys'])])
         for rid, e in acc.items()}
# posición de cada punto del checklist en su mapa (para calibrar la posición en vivo del personaje)
pos = {p['id']: [map_pts[p['id']][1], map_pts[p['id']][2]] for a in chk_cfg for p in a['points'] if p['id'] in map_pts}

data = dict(
    base=BASE, regions=regions,
    types={k: dict(name=v['name'], icon=v.get('icon')) for k, v in types.items()},
    objectiveTypes=OBJECTIVE_TYPES, defaultOff=DEFAULT_OFF,
    abilities=abilities, gates=GATES, objectives=objectives, checklist=chk_cfg,
    progression=progression, groups=groups, rooms=rooms, pos=pos,
)

out = os.path.join(ROOT, 'assets', 'cv-wtd-data.js')
with open(out, 'w', encoding='utf8') as f:
    f.write('// Generado por tools/build_wtd.py - no editar a mano\n')
    f.write('export default ')
    json.dump(data, f, ensure_ascii=False, separators=(',', ':'))
    f.write(';\n')

print('objectives:', len(objectives), '| con guia:', sum(1 for o in objectives if o['hasGuide']),
      '| con requisitos:', sum(1 for o in objectives if o['needs']), '| KB:', os.path.getsize(out) // 1024)
