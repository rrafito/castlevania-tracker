// Servidor local del databook (equivale a servidor.py):
//  - sirve la carpeta "site" en http://localhost:PUERTO/
//  - /api/save/info, /api/save/file  -> lee la carpeta de saves del juego
//  - /api/live (POST desde el mod CV Live Tracker, GET desde el navegador)
// Solo escucha en 127.0.0.1.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace CVDatabook;

public sealed class DatabookServer
{
    public string SiteRoot { get; }
    public string SavesDir { get; set; }
    public int Port { get; private set; }
    public Action<string> Log { get; set; } = _ => { };

    TcpListener listener;
    CancellationTokenSource cts;
    string liveJson;
    long liveAt;
    byte[] snapText;
    string snapHash;
    long snapAt;
    readonly ConcurrentDictionary<string, (long mtime, bool ok)> saveCache = new();

    static readonly Dictionary<string, string> Mime = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8", [".htm"] = "text/html; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8", [".mjs"] = "text/javascript; charset=utf-8",
        [".css"] = "text/css; charset=utf-8", [".json"] = "application/json; charset=utf-8",
        [".avif"] = "image/avif", [".webp"] = "image/webp", [".png"] = "image/png", [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg", [".gif"] = "image/gif", [".svg"] = "image/svg+xml", [".ico"] = "image/x-icon",
        [".xml"] = "application/xml", [".txt"] = "text/plain; charset=utf-8", [".woff2"] = "font/woff2",
    };

    public DatabookServer(string siteRoot, string savesDir)
    {
        SiteRoot = Path.GetFullPath(siteRoot);
        SavesDir = savesDir;
    }

    public static string DefaultSavesDir() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "KONAMI", "Castlevania Belmont's Curse");

    // ¿ya hay un databook corriendo? (para no abrir dos)
    public static int? FindRunning(int start = 8000, int count = 20)
    {
        using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMilliseconds(400) };
        for (int p = start; p < start + count; p++)
        {
            try
            {
                var r = http.GetAsync($"http://127.0.0.1:{p}/api/hello").Result;
                if (r.IsSuccessStatusCode && r.Content.ReadAsStringAsync().Result.Contains("cv-databook")) return p;
            }
            catch { }
        }
        return null;
    }

    public int Start(int preferred = 8000)
    {
        for (int p = preferred; p < preferred + 20; p++)
        {
            try
            {
                var l = new TcpListener(IPAddress.Loopback, p);
                l.Start();
                listener = l;
                Port = p;
                break;
            }
            catch (SocketException) { }
        }
        if (listener == null) throw new InvalidOperationException("No free port between 8000 and 8019.");
        cts = new CancellationTokenSource();
        _ = Task.Run(() => AcceptLoop(cts.Token));
        Log($"Databook en http://localhost:{Port}/  ·  saves: {SavesDir}");
        return Port;
    }

    public void Stop()
    {
        try { cts?.Cancel(); listener?.Stop(); } catch { }
    }

    public string Url(string path = "castlevania-belmonts-curse/what-to-do/index.html") => $"http://localhost:{Port}/{path}";

    async Task AcceptLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await listener.AcceptTcpClientAsync(ct); }
            catch { break; }
            _ = Task.Run(() => Handle(c));
        }
    }

    sealed class Req
    {
        public string Method, Path, Query;
        public Dictionary<string, string> Headers = new(StringComparer.OrdinalIgnoreCase);
        public byte[] Body = Array.Empty<byte>();
    }

    async Task Handle(TcpClient c)
    {
        using (c)
        {
            c.ReceiveTimeout = 5000;
            c.SendTimeout = 10000;
            var s = c.GetStream();
            try
            {
                // keep-alive sencillo: varias peticiones por conexión
                for (int n = 0; n < 100; n++)
                {
                    var req = await ReadRequest(s);
                    if (req == null) return;
                    bool keep = !(req.Headers.TryGetValue("Connection", out var cv) && cv.Equals("close", StringComparison.OrdinalIgnoreCase));
                    await Route(req, s, keep);
                    if (!keep) return;
                }
            }
            catch { }
        }
    }

    static async Task<Req> ReadRequest(NetworkStream s)
    {
        var buf = new List<byte>(1024);
        var one = new byte[1];
        while (true)
        {
            int r;
            try { r = await s.ReadAsync(one, 0, 1); } catch { return null; }
            if (r == 0) return null;
            buf.Add(one[0]);
            int k = buf.Count;
            if (k >= 4 && buf[k - 4] == 13 && buf[k - 3] == 10 && buf[k - 2] == 13 && buf[k - 1] == 10) break;
            if (k > 32768) return null;
        }
        var head = Encoding.ASCII.GetString(buf.ToArray()).Split("\r\n");
        var first = head[0].Split(' ');
        if (first.Length < 2) return null;
        var req = new Req { Method = first[0] };
        var target = first[1];
        int q = target.IndexOf('?');
        req.Path = Uri.UnescapeDataString(q >= 0 ? target[..q] : target);
        req.Query = q >= 0 ? target[(q + 1)..] : "";
        foreach (var h in head.Skip(1))
        {
            int i = h.IndexOf(':');
            if (i > 0) req.Headers[h[..i].Trim()] = h[(i + 1)..].Trim();
        }
        if (req.Headers.TryGetValue("Content-Length", out var cl) && int.TryParse(cl, out var len) && len > 0)
        {
            len = Math.Min(len, 20_000_000);
            req.Body = new byte[len];
            int got = 0;
            while (got < len)
            {
                int r = await s.ReadAsync(req.Body, got, len - got);
                if (r == 0) break;
                got += r;
            }
        }
        return req;
    }

    static async Task Send(NetworkStream s, int code, string type, byte[] body, bool keep, bool head = false, Dictionary<string, string> extra = null)
    {
        var reason = code switch { 200 => "OK", 304 => "Not Modified", 400 => "Bad Request", 403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed", _ => "Error" };
        var sb = new StringBuilder();
        sb.Append($"HTTP/1.1 {code} {reason}\r\n");
        sb.Append($"Content-Type: {type}\r\nContent-Length: {body.Length}\r\n");
        sb.Append(keep ? "Connection: keep-alive\r\n" : "Connection: close\r\n");
        if (extra != null) foreach (var kv in extra) sb.Append($"{kv.Key}: {kv.Value}\r\n");
        sb.Append("\r\n");
        var h = Encoding.ASCII.GetBytes(sb.ToString());
        await s.WriteAsync(h);
        if (!head && body.Length > 0) await s.WriteAsync(body);
        await s.FlushAsync();
    }

    public sealed record Resp(int Status, string Type, byte[] Body, Dictionary<string, string> Headers = null);

    static Resp JsonResp(int code, object o) =>
        new(code, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(o), new() { ["Cache-Control"] = "no-store" });

    static Resp Text(int code, string type, string text) => new(code, type, Encoding.UTF8.GetBytes(text));

    async Task Route(Req r, NetworkStream s, bool keep)
    {
        var resp = await HandleAsync(r.Method, r.Path, r.Query, r.Headers, r.Body);
        await Send(s, resp.Status, resp.Type, resp.Body, keep, r.Method == "HEAD", resp.Headers);
    }

    // Atiende una petición (la usan el servidor TCP y la ventana de la app)
    public async Task<Resp> HandleAsync(string method, string path, string query, IDictionary<string, string> headers, byte[] body)
    {
        path = string.IsNullOrEmpty(path) ? "/" : path;
        if (path == "/api/hello") return JsonResp(200, new { ok = true, app = "cv-databook", port = Port });
        if (path == "/api/livesave")
        {
            if (method == "POST")
            {
                if (body.Length < 20 || body.Length > 20_000_000) return JsonResp(400, new { ok = false });
                snapText = body;
                snapHash = headers != null && headers.TryGetValue("X-Hash", out var hh) ? hh : body.Length.ToString();
                snapAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                return JsonResp(200, new { ok = true });
            }
            if (snapText == null) return JsonResp(404, new { ok = false });
            return new Resp(200, "text/plain; charset=utf-8", snapText, new() { ["Cache-Control"] = "no-store", ["X-Hash"] = snapHash ?? "" });
        }
        if (path == "/api/live")
        {
            if (method == "POST")
            {
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    bool first = liveJson == null;
                    liveJson = Encoding.UTF8.GetString(body);
                    liveAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    if (first) Log("Mod CV Live Tracker conectado.");
                    LiveReceived?.Invoke();
                    return JsonResp(200, new { ok = true });
                }
                catch { return JsonResp(400, new { ok = false, error = "bad json" }); }
            }
            var lj = liveJson;
            long? age = lj == null ? null : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - liveAt;
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var snap = snapText == null ? "null" : $"{{\"hash\":{JsonSerializer.Serialize(snapHash)},\"ageMs\":{now - snapAt}}}";
            var txt = $"{{\"ok\":true,\"live\":{lj ?? "null"},\"ageMs\":{(age?.ToString() ?? "null")},\"snapshot\":{snap}}}";
            return new Resp(200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(txt), new() { ["Cache-Control"] = "no-store" });
        }
        if (path == "/api/save/info")
        {
            var saves = ListSaves();
            return JsonResp(200, new
            {
                ok = true, folder = SavesDir, found = Directory.Exists(SavesDir),
                saves = saves.Select(x => new { name = x.name, mtime = x.mtime, size = x.size }),
            });
        }
        if (path == "/api/save/file")
        {
            var want = QueryValue(query, "name");
            var saves = ListSaves();
            var pick = want != null ? saves.FirstOrDefault(x => x.name == want) : saves.FirstOrDefault();
            if (pick.name == null) return JsonResp(404, new { ok = false, error = "No save file found." });
            try
            {
                var data = await ReadShared(pick.path);
                return new Resp(200, "text/plain; charset=utf-8", data, new() { ["Cache-Control"] = "no-store", ["X-Save-Mtime"] = pick.mtime.ToString() });
            }
            catch (Exception e) { return JsonResp(500, new { ok = false, error = e.Message }); }
        }
        if (method != "GET" && method != "HEAD") return new Resp(405, "text/plain", Array.Empty<byte>());
        return await FileResp(path, headers);
    }

    public event Action LiveReceived;

    static string QueryValue(string query, string key)
    {
        foreach (var part in (query ?? "").Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            if (kv[0] == key) return kv.Length > 1 ? Uri.UnescapeDataString(kv[1].Replace('+', ' ')) : "";
        }
        return null;
    }

    async Task<Resp> FileResp(string path, IDictionary<string, string> headers)
    {
        var rel = path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
        var full = Path.GetFullPath(Path.Combine(SiteRoot, rel));
        if (!full.StartsWith(SiteRoot, StringComparison.OrdinalIgnoreCase)) return new Resp(403, "text/plain", Array.Empty<byte>());
        if (Directory.Exists(full))
        {
            if (!path.EndsWith("/")) return Text(200, "text/html", $"<meta http-equiv=refresh content=\"0;url={path}/\">");
            full = Path.Combine(full, "index.html");
        }
        if (!File.Exists(full))
        {
            if (path == "/") return Text(200, "text/html", "<meta http-equiv=refresh content=\"0;url=/castlevania-belmonts-curse/what-to-do/index.html\">");
            return Text(404, "text/plain; charset=utf-8", "Not found");
        }
        var fi = new FileInfo(full);
        var etag = $"\"{fi.Length:x}-{fi.LastWriteTimeUtc.Ticks:x}\"";
        if (headers != null && headers.TryGetValue("If-None-Match", out var inm) && inm == etag)
            return new Resp(304, "text/plain", Array.Empty<byte>(), new() { ["ETag"] = etag });
        Mime.TryGetValue(fi.Extension, out var type);
        var bytes = await ReadCached(full, fi);
        // los assets con hash en el nombre no cambian nunca: que el motor los guarde en caché
        bool immutable = path.Contains("/assets/") && !Path.GetFileName(full).StartsWith("cv-") && Path.GetFileName(full).Contains('.') && Path.GetFileName(full).Split('.').Length >= 3;
        return new Resp(200, type ?? "application/octet-stream", bytes, new()
        {
            ["ETag"] = etag,
            ["Cache-Control"] = immutable ? "public, max-age=31536000, immutable" : "no-cache",
        });
    }

    // caché en memoria de archivos del sitio (las páginas abren decenas de imágenes)
    readonly ConcurrentDictionary<string, (long ticks, byte[] data)> fileCache = new();
    long cacheBytes;
    async Task<byte[]> ReadCached(string full, FileInfo fi)
    {
        long ticks = fi.LastWriteTimeUtc.Ticks;
        if (fileCache.TryGetValue(full, out var hit) && hit.ticks == ticks) return hit.data;
        var data = await File.ReadAllBytesAsync(full);
        if (data.Length < 4_000_000 && Interlocked.Read(ref cacheBytes) < 200_000_000)
        {
            fileCache[full] = (ticks, data);
            Interlocked.Add(ref cacheBytes, data.Length);
        }
        return data;
    }

    static async Task<byte[]> ReadShared(string path)
    {
        // el juego puede estar escribiendo: abrir compartido y reintentar
        for (int i = 0; ; i++)
        {
            try
            {
                using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var ms = new MemoryStream();
                await f.CopyToAsync(ms);
                return ms.ToArray();
            }
            catch (IOException) when (i < 5) { await Task.Delay(120); }
        }
    }

    List<(string name, string path, long mtime, long size)> ListSaves()
    {
        var list = new List<(string, string, long, long)>();
        if (string.IsNullOrEmpty(SavesDir) || !Directory.Exists(SavesDir)) return list;
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(SavesDir, "*.sav", SearchOption.AllDirectories); } catch { return list; }
        foreach (var p in files)
        {
            try
            {
                var fi = new FileInfo(p);
                long mtime = new DateTimeOffset(fi.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                if (!IsPlayerSave(p, mtime)) continue;
                var name = Path.GetRelativePath(SavesDir, p).Replace('\\', '/');
                list.Add((name, p, mtime, fi.Length));
            }
            catch { }
        }
        return list.OrderByDescending(x => x.Item3).ToList();
    }

    bool IsPlayerSave(string path, long mtime)
    {
        if (saveCache.TryGetValue(path, out var hit) && hit.mtime == mtime) return hit.ok;
        bool ok = false;
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(f, Encoding.UTF8);
            var text = sr.ReadToEnd();
            ok = text.Contains("\"playerSave\"");
        }
        catch { }
        saveCache[path] = (mtime, ok);
        return ok;
    }
}
