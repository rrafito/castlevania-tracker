#!/usr/bin/env python3
"""Servidor local del databook de Castlevania: Belmont's Curse + lector de save en vivo.

- Sirve esta carpeta en http://localhost:8000/castlevania-belmonts-curse/
- Expone /api/save/info y /api/save/file para que "What to do?", el checklist y el mapa
  lean tu partida automáticamente cada vez que el juego guarda.

Uso:  python servidor.py            (o doble clic en iniciar-servidor.bat)
      python servidor.py --port 8080
      python servidor.py --saves "D:\\otra\\carpeta\\de\\saves"
"""
import argparse
import json
import mimetypes
import os
import socket
import sys
import threading
import webbrowser
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urlparse, parse_qs

HERE = os.path.dirname(os.path.abspath(__file__))
DEFAULT_SAVES = os.path.join(os.path.expandvars('%USERPROFILE%'), 'AppData', 'LocalLow', 'KONAMI',
                             "Castlevania Belmont's Curse")

# Windows a veces registra .js como text/plain y el navegador bloquea los módulos.
TYPES = {'.js': 'text/javascript', '.mjs': 'text/javascript', '.css': 'text/css', '.avif': 'image/avif',
         '.webp': 'image/webp', '.svg': 'image/svg+xml', '.png': 'image/png', '.json': 'application/json',
         '.xml': 'application/xml', '.html': 'text/html; charset=utf-8'}
for ext, t in TYPES.items():
    mimetypes.add_type(t.split(';')[0], ext)

_cache = {}  # ruta -> (mtime, es_partida)
_live = {'data': None, 'at': 0}  # último reporte del mod CV Live Tracker
_snap = {'text': None, 'hash': '', 'at': 0}  # foto en vivo de la partida (mod 1.1)


def is_player_save(path, mtime):
    hit = _cache.get(path)
    if hit and hit[0] == mtime:
        return hit[1]
    try:
        with open(path, 'rb') as f:
            ok = b'"playerSave"' in f.read()
    except OSError:
        ok = False
    _cache[path] = (mtime, ok)
    return ok


def list_saves(folder):
    out = []
    if not os.path.isdir(folder):
        return out
    for root, _dirs, files in os.walk(folder):
        for name in files:
            if not name.lower().endswith('.sav'):
                continue
            p = os.path.join(root, name)
            try:
                st = os.stat(p)
            except OSError:
                continue
            if is_player_save(p, st.st_mtime_ns):
                out.append(dict(name=os.path.relpath(p, folder).replace('\\', '/'), path=p,
                                mtime=st.st_mtime_ns // 1_000_000, size=st.st_size))
    out.sort(key=lambda s: s['mtime'], reverse=True)
    return out


class Handler(SimpleHTTPRequestHandler):
    extensions_map = {**SimpleHTTPRequestHandler.extensions_map, **TYPES}
    saves_dir = DEFAULT_SAVES

    def log_message(self, fmt, *args):
        if '/api/' not in (args[0] if args else ''):
            super().log_message(fmt, *args)

    def end_headers(self):
        if self.path.startswith('/api/'):
            self.send_header('Cache-Control', 'no-store')
        super().end_headers()

    def _json(self, code, obj):
        body = json.dumps(obj, ensure_ascii=False).encode('utf8')
        self.send_response(code)
        self.send_header('Content-Type', 'application/json; charset=utf-8')
        self.send_header('Content-Length', str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_POST(self):
        u = urlparse(self.path)
        if u.path == '/api/livesave':
            if self.client_address[0] not in ('127.0.0.1', '::1'):
                return self._json(403, dict(ok=False))
            import time
            n = int(self.headers.get('Content-Length') or 0)
            if n < 20 or n > 20_000_000:
                return self._json(400, dict(ok=False))
            _snap['text'] = self.rfile.read(n)
            _snap['hash'] = self.headers.get('X-Hash') or str(n)
            _snap['at'] = int(time.time() * 1000)
            return self._json(200, dict(ok=True))
        if u.path != '/api/live':
            return self._json(404, dict(ok=False))
        # solo el mod en esta misma PC
        if self.client_address[0] not in ('127.0.0.1', '::1'):
            return self._json(403, dict(ok=False))
        n = min(int(self.headers.get('Content-Length') or 0), 65536)
        try:
            data = json.loads(self.rfile.read(n).decode('utf8'))
        except Exception:
            return self._json(400, dict(ok=False, error='bad json'))
        import time
        first = _live['data'] is None
        _live['data'] = data
        _live['at'] = int(time.time() * 1000)
        if first:
            print('Mod CV Live Tracker conectado:', data.get('room'))
        return self._json(200, dict(ok=True))

    def do_GET(self):
        u = urlparse(self.path)
        if u.path == '/api/live':
            import time
            age = int(time.time() * 1000) - _live['at'] if _live['data'] else None
            snap = dict(hash=_snap['hash'], ageMs=int(time.time() * 1000) - _snap['at']) if _snap['text'] else None
            return self._json(200, dict(ok=True, live=_live['data'], ageMs=age, snapshot=snap))
        if u.path == '/api/livesave':
            if not _snap['text']:
                return self._json(404, dict(ok=False))
            self.send_response(200)
            self.send_header('Content-Type', 'text/plain; charset=utf-8')
            self.send_header('X-Hash', _snap['hash'])
            self.send_header('Content-Length', str(len(_snap['text'])))
            self.end_headers()
            self.wfile.write(_snap['text'])
            return
        if u.path == '/api/save/info':
            saves = list_saves(self.saves_dir)
            return self._json(200, dict(ok=True, folder=self.saves_dir, found=os.path.isdir(self.saves_dir),
                                        saves=[{k: v for k, v in s.items() if k != 'path'} for s in saves]))
        if u.path == '/api/save/file':
            want = parse_qs(u.query).get('name', [None])[0]
            saves = list_saves(self.saves_dir)
            pick = next((s for s in saves if s['name'] == want), None) if want else (saves[0] if saves else None)
            if not pick:
                return self._json(404, dict(ok=False, error='No save file found.'))
            try:
                with open(pick['path'], 'rb') as f:
                    data = f.read()
            except OSError as e:
                return self._json(500, dict(ok=False, error=str(e)))
            self.send_response(200)
            self.send_header('Content-Type', 'text/plain; charset=utf-8')
            self.send_header('X-Save-Name', pick['name'].encode('ascii', 'replace').decode())
            self.send_header('X-Save-Mtime', str(pick['mtime']))
            self.send_header('Content-Length', str(len(data)))
            self.end_headers()
            self.wfile.write(data)
            return
        return super().do_GET()


def free_port(start):
    for port in range(start, start + 20):
        with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as s:
            if s.connect_ex(('127.0.0.1', port)) != 0:
                return port
    return start


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--port', type=int, default=8000)
    ap.add_argument('--saves', default=DEFAULT_SAVES)
    ap.add_argument('--no-browser', action='store_true')
    a = ap.parse_args()
    Handler.saves_dir = os.path.abspath(os.path.expandvars(a.saves))
    port = free_port(a.port)
    httpd = ThreadingHTTPServer(('127.0.0.1', port), partial(Handler, directory=HERE))
    url = 'http://localhost:%d/castlevania-belmonts-curse/what-to-do/index.html' % port
    print('Databook:    ', url)
    print('Saves:       ', Handler.saves_dir, '' if os.path.isdir(Handler.saves_dir) else '(no existe todavia)')
    found = list_saves(Handler.saves_dir)
    print('Partidas:    ', ', '.join(s['name'] for s in found) or 'ninguna encontrada')
    print('Ctrl+C para cerrar.')
    if not a.no_browser:
        threading.Timer(0.6, webbrowser.open, [url]).start()
    try:
        httpd.serve_forever()
    except KeyboardInterrupt:
        pass


if __name__ == '__main__':
    sys.exit(main())
