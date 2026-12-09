// CV Live Tracker — mod de BepInEx 6 (IL2CPP) para Castlevania: Belmont's Curse.
// Le dice al servidor del databook (servidor.py) en qué sala estás, en vivo.
// No modifica el juego: solo lee la sala actual y la posición de la cámara.
//
// Todo lo del juego se busca por nombre al arrancar (reflexión), así que si una
// actualización cambia algo, el mod sigue cargando y lo explica en el log.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;

namespace CVLiveTracker;

[BepInPlugin("cv.belmontscurse.livetracker", "CV Live Tracker", "1.2.0")]
public class Plugin : BasePlugin
{
    internal static ManualLogSource L;
    internal static ConfigEntry<string> Ports;
    internal static ConfigEntry<float> Interval;
    internal static ConfigEntry<bool> Verbose;
    internal static ConfigEntry<bool> LiveCompletion;
    internal static ConfigEntry<bool> UseGeneratePlayerSave;
    internal static ConfigEntry<float> SnapshotSeconds;

    public override void Load()
    {
        L = Log;
        Ports = Config.Bind("Server", "Ports", "8000,8001,8002,8003,8004,8005", "Puertos donde buscar servidor.py (localhost).");
        Interval = Config.Bind("Server", "IntervalSeconds", 0.25f, "Cada cuánto revisar la sala (segundos).");
        Verbose = Config.Bind("Debug", "Verbose", false, "Escribe cada lectura en el log.");
        LiveCompletion = Config.Bind("Live", "LiveCompletion", true, "Manda tu progreso al tracker al instante (sin esperar a que el juego guarde).");
        UseGeneratePlayerSave = Config.Bind("Live", "UseGeneratePlayerSave", false, "Lee jefes, objetos y salas en vivo. Ponlo en false si notas algo raro en el juego.");
        SnapshotSeconds = Config.Bind("Live", "SnapshotSeconds", 1.5f, "Cada cuánto revisar tu progreso (segundos).");
        try
        {
            Tracker.Init(Path.Combine(Paths.BepInExRootPath, "cv-live-diagnostics.txt"), Path.Combine(Paths.BepInExRootPath, "cv-live.json"));
            var harmony = new Harmony("cv.belmontscurse.livetracker");
            int hooked = 0;
            foreach (var (type, method) in new[] { ("PlayerLifeBar", "Update"), ("FollowCameraPositionner", "Update"), ("HUDGaugeVisualController", "Update") })
            {
                var t = Tracker.FindType(type);
                var m = t?.GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                if (m == null) { Tracker.Diag($"hook {type}.{method}: not found"); continue; }
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(Tracker).GetMethod(nameof(Tracker.Tick))));
                Tracker.Diag($"hook {type}.{method}: OK");
                hooked++;
            }
            Snapshot.Init(harmony);
            Tracker.FlushPublic();
            Log.LogInfo($"CV Live Tracker listo ({hooked} hooks). Diagnóstico: BepInEx/cv-live-diagnostics.txt");
        }
        catch (Exception e)
        {
            Log.LogError("CV Live Tracker no pudo iniciar: " + e);
        }
    }
}

public static class Tracker
{
    public static string CurrentRoom;
    public static float RoomSince;
    static string diagPath, jsonPath;
    static readonly StringBuilder diag = new();
    static readonly Dictionary<string, Type> typeCache = new();
    static Assembly[] asms;
    static float lastTick;
    static int frame;
    static string lastSentKey = "";
    static DateTime lastSentAt = DateTime.MinValue;
    static bool sending;
    static int portIndex;
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(1.5) };
    static bool dumpedVars;
    static int errors;

    // reflexión resuelta una vez
    static Type tRoomVar, tLevelVar, tResources, tCamera, tTime;
    static MethodInfo mFindAll;
    static object il2TypeRoomVar, il2TypeLevelVar;
    static List<object> roomVars = new(), levelVars = new();
    static float lastScan = -99;

    public static void Init(string diagFile, string jsonFile)
    {
        diagPath = diagFile;
        jsonPath = jsonFile;
        Diag($"CV Live Tracker 1.2.0 — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        asms = AppDomain.CurrentDomain.GetAssemblies();
        tRoomVar = FindType("RoomVariable");
        tLevelVar = FindType("LevelIDVariable");
        tResources = FindType("Resources", "UnityEngine");
        tCamera = FindType("Camera", "UnityEngine");
        tTime = FindType("Time", "UnityEngine");
        Diag($"types: RoomVariable={Name(tRoomVar)} LevelIDVariable={Name(tLevelVar)} Resources={Name(tResources)} Camera={Name(tCamera)} Time={Name(tTime)}");
        mFindAll = tResources?.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .FirstOrDefault(m => m.Name == "FindObjectsOfTypeAll" && !m.IsGenericMethod && m.GetParameters().Length == 1);
        Diag($"Resources.FindObjectsOfTypeAll: {(mFindAll != null ? "OK" : "not found")}");
        if (tRoomVar != null) il2TypeRoomVar = Il2CppTypeOf(tRoomVar);
        if (tLevelVar != null) il2TypeLevelVar = Il2CppTypeOf(tLevelVar);
        if (tRoomVar != null)
        {
            var chain = new List<string>();
            for (var b = tRoomVar; b != null; b = b.BaseType) chain.Add(b.FullName);
            Diag("RoomVariable base chain: " + string.Join(" -> ", chain));
        }
        Flush();
    }

    static string Name(Type t) => t == null ? "MISSING" : t.FullName + " @" + t.Assembly.GetName().Name;

    public static Type FindType(string name, string ns = null)
    {
        string key = ns + "|" + name;
        if (typeCache.TryGetValue(key, out var hit)) return hit;
        asms ??= AppDomain.CurrentDomain.GetAssemblies();
        Type found = null;
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type[] ts;
            try { ts = a.GetTypes(); } catch (ReflectionTypeLoadException e) { ts = e.Types.Where(x => x != null).ToArray(); } catch { continue; }
            foreach (var t in ts)
            {
                if (t.Name != name) continue;
                var tns = t.Namespace ?? "";
                if (ns != null && tns != ns && tns != "Il2Cpp" + ns && !tns.EndsWith("." + ns)) continue;
                if (ns == null && !(tns == "" || tns == "Il2Cpp")) continue;
                if (!typeof(Il2CppObjectBase).IsAssignableFrom(t)) continue;
                found = t;
                break;
            }
            if (found != null) break;
        }
        typeCache[key] = found;
        return found;
    }

    static object Il2CppTypeOf(Type t)
    {
        var m = typeof(Il2CppType).GetMethod("From", new[] { typeof(Type) });
        return m?.Invoke(null, new object[] { t });
    }

    // ---------------- tick (hilo principal del juego) ----------------
    public static void Tick()
    {
        try
        {
            frame++;
            float now = Now();
            if (now - lastTick < Plugin.Interval.Value) return;
            lastTick = now;
            Snapshot.Tick(now);
            if (now - lastScan > 5f || roomVars.Count == 0) Scan(now);

            string room = null, level = null, roomVarName = null;
            Dictionary<string, object> roomInfo = null;
            object roomObj = null;
            foreach (var rv in roomVars)
            {
                var val = Get(rv, "CurrentValue");
                if (val == null) continue;
                var info = Describe(val);
                var id = info.TryGetValue("id", out var x) ? x as string : null;
                if (string.IsNullOrEmpty(id)) continue;
                // preferimos la variable que suena a "actual"
                var n = Get(rv, "name") as string ?? "";
                if (room == null || n.IndexOf("current", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    room = id; roomVarName = n; roomInfo = info; roomObj = val;
                }
            }
            foreach (var lv in levelVars)
            {
                var v = Get(lv, "CurrentValue");
                var s = Stringify(v);
                if (!string.IsNullOrEmpty(s)) { level = s; break; }
            }
            if (room != CurrentRoom) { CurrentRoom = room; RoomSince = now; }
            var cam = CameraPos();
            double[] me = null; // 1.2: sin posición exacta del personaje
            var key = $"{room}|{level}|{(cam == null ? "" : $"{Math.Round(cam.Value.x)}:{Math.Round(cam.Value.y)}")}|{(me == null ? "" : $"{Math.Round(me[0] * 2)}:{Math.Round(me[1] * 2)}")}";
            var extra = ""; // 1.2: sin cuadrícula del mapa
            if (key == lastSentKey && !extra.Contains("worldRooms") && (DateTime.UtcNow - lastSentAt).TotalSeconds < 5) return;
            lastSentKey = key;
            lastSentAt = DateTime.UtcNow;
            var json = Json(room, level, roomVarName, roomInfo, cam, me, extra);
            if (Plugin.Verbose.Value) Plugin.L.LogInfo(json);
            try { File.WriteAllText(jsonPath, json); } catch { }
            Send(json);
        }
        catch (Exception e)
        {
            if (errors++ < 5) { Diag("tick error: " + e); Flush(); }
        }
    }

    static float Now()
    {
        try { return (float)(tTime?.GetProperty("realtimeSinceStartup")?.GetValue(null) ?? (Environment.TickCount / 1000f)); }
        catch { return Environment.TickCount / 1000f; }
    }

    static void Scan(float now)
    {
        lastScan = now;
        roomVars = FindAll(tRoomVar, il2TypeRoomVar);
        levelVars = FindAll(tLevelVar, il2TypeLevelVar);
        if (!dumpedVars && (roomVars.Count > 0 || levelVars.Count > 0))
        {
            dumpedVars = true;
            Diag($"RoomVariable assets: {roomVars.Count}");
            foreach (var rv in roomVars)
            {
                var val = Get(rv, "CurrentValue");
                Diag($"  '{Get(rv, "name")}' -> {(val == null ? "null" : val.GetType().FullName)} {DescribeText(val)}");
            }
            Diag($"LevelIDVariable assets: {levelVars.Count}");
            foreach (var lv in levelVars)
            {
                var val = Get(lv, "CurrentValue");
                Diag($"  '{Get(lv, "name")}' -> {(val == null ? "null" : val.GetType().FullName)} {Stringify(val)}");
            }
            Flush();
        }
    }

    static List<object> FindAll(Type t, object il2Type)
    {
        var list = new List<object>();
        if (t == null || il2Type == null || mFindAll == null) return list;
        var arr = mFindAll.Invoke(null, new[] { il2Type }) as IEnumerable;
        if (arr == null) return list;
        var ctor = t.GetConstructor(new[] { typeof(IntPtr) });
        foreach (var o in arr)
        {
            if (o is Il2CppObjectBase b && ctor != null) list.Add(ctor.Invoke(new object[] { b.Pointer }));
        }
        return list;
    }

    // ---------------- lectura de objetos del juego ----------------
    static object Get(object o, string name)
    {
        if (o == null) return null;
        var t = o.GetType();
        try
        {
            var p = t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);
            if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(o);
            var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);
            if (f != null) return f.GetValue(o);
        }
        catch { }
        return null;
    }

    static readonly string[] IdNames = { "id", "_id", "instanceName", "_instanceName", "roomId", "Id", "ID", "name" };

    static Dictionary<string, object> Describe(object v)
    {
        var d = new Dictionary<string, object>();
        if (v == null) return d;
        if (v is string s) { d["id"] = s; return d; }
        object wrd = Get(v, "worldRoomData") ?? v; // RoomInstance -> WorldRoomData
        foreach (var n in IdNames)
        {
            var x = Stringify(Get(wrd, n));
            if (!string.IsNullOrEmpty(x)) { d["id"] = x; d["idField"] = n; break; }
        }
        var inst = Stringify(Get(wrd, "instanceName"));
        if (!string.IsNullOrEmpty(inst)) d["instanceName"] = inst;
        var world = Stringify(Get(wrd, "worldName"));
        if (!string.IsNullOrEmpty(world)) d["world"] = world;
        var coord = Vec(Get(wrd, "positionCoord"));
        if (coord != null) d["coord"] = coord;
        try
        {
            var m = wrd.GetType().GetMethod("GetWorldPosition", Type.EmptyTypes);
            var wp = Vec(m?.Invoke(wrd, null));
            if (wp != null) d["worldPos"] = wp;
        }
        catch { }
        var rd = Get(wrd, "roomData");
        if (rd != null)
        {
            try
            {
                var w = rd.GetType().GetMethod("GetWidth", Type.EmptyTypes)?.Invoke(rd, null);
                var h = rd.GetType().GetMethod("GetHeight", Type.EmptyTypes)?.Invoke(rd, null);
                var cs = Get(rd, "chunkSize");
                d["size"] = new[] { Convert.ToDouble(w ?? 0), Convert.ToDouble(h ?? 0) };
                var csv = Vec(cs);
                if (csv != null) d["chunkSize"] = csv; else if (cs != null) d["chunkSize"] = new[] { Convert.ToDouble(cs) };
            }
            catch { }
        }
        return d;
    }

    static string DescribeText(object v)
    {
        if (v == null) return "";
        var sb = new StringBuilder();
        foreach (var kv in Describe(v)) sb.Append($"{kv.Key}={(kv.Value is double[] a ? string.Join(",", a) : kv.Value)} ");
        // propiedades visibles, para poder ajustar el mod si hace falta
        try
        {
            var target = Get(v, "worldRoomData") ?? v;
            var names = target.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public).Select(p => p.Name).Take(40);
            sb.Append(" [props: " + string.Join(",", names) + "]");
        }
        catch { }
        return sb.ToString();
    }

    static string Stringify(object v)
    {
        if (v == null) return null;
        if (v is string s) return s;
        if (v is Il2CppObjectBase)
        {
            foreach (var n in new[] { "value", "id", "_id", "ID", "Id", "name" })
            {
                var x = Get(v, n);
                if (x is string xs && xs.Length > 0) return xs;
            }
            try { return v.ToString(); } catch { return null; }
        }
        return v.ToString();
    }

    static double[] Vec(object v)
    {
        if (v == null) return null;
        var t = v.GetType();
        object x = Get(v, "x"), y = Get(v, "y");
        if (x == null || y == null) return null;
        try { return new[] { Convert.ToDouble(x), Convert.ToDouble(y) }; } catch { return null; }
    }

    static (double x, double y)? CameraPos()
    {
        try
        {
            var cam = tCamera?.GetProperty("main", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            var tr = Get(cam, "transform");
            var p = Vec(Get(tr, "position"));
            return p == null ? null : (p[0], p[1]);
        }
        catch { return null; }
    }

    static string Json(string room, string level, string varName, Dictionary<string, object> info, (double x, double y)? cam, double[] player, string extra)
    {
        string S(string s) => s == null ? "null" : "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        string A(double[] a) => a == null ? "null" : "[" + string.Join(",", a.Select(d => d.ToString(System.Globalization.CultureInfo.InvariantCulture))) + "]";
        var sb = new StringBuilder("{");
        sb.Append($"\"room\":{S(room)},\"level\":{S(level)},\"var\":{S(varName)},");
        sb.Append($"\"roomName\":{S(info != null && info.TryGetValue("instanceName", out var inn) ? inn as string : null)},\"world\":{S(info != null && info.TryGetValue("world", out var wn) ? wn as string : null)},");
        sb.Append($"\"camera\":{(cam == null ? "null" : A(new[] { cam.Value.x, cam.Value.y }))},");
        sb.Append($"\"player\":{A(player)},");
        sb.Append(extra ?? "");
        sb.Append($"\"roomWorldPos\":{A(info != null && info.TryGetValue("worldPos", out var wp) ? wp as double[] : null)},");
        sb.Append($"\"roomCoord\":{A(info != null && info.TryGetValue("coord", out var c) ? c as double[] : null)},");
        sb.Append($"\"roomSize\":{A(info != null && info.TryGetValue("size", out var sz) ? sz as double[] : null)},");
        sb.Append($"\"t\":{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()},\"mod\":\"1.2.0\"}}");
        return sb.ToString();
    }

    public static void FlushPublic() => Flush();
    public static List<object> FindAllPublic(Type t) => FindAll(t, t == null ? null : Il2CppTypeOf(t));
    public static string PortPublic
    {
        get
        {
            var ports = Plugin.Ports.Value.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
            return ports.Length == 0 ? "8000" : ports[portIndex % ports.Length];
        }
    }

    static void Send(string json)
    {
        if (sending) return;
        sending = true;
        var ports = Plugin.Ports.Value.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
        Task.Run(async () =>
        {
            try
            {
                for (int i = 0; i < ports.Length; i++)
                {
                    var port = ports[(portIndex + i) % ports.Length];
                    try
                    {
                        var r = await http.PostAsync($"http://127.0.0.1:{port}/api/live", new StringContent(json, Encoding.UTF8, "application/json"));
                        if (r.IsSuccessStatusCode) { portIndex = (portIndex + i) % ports.Length; return; }
                    }
                    catch { }
                }
            }
            finally { sending = false; }
        });
    }

    // ---------------- diagnóstico ----------------
    public static void Diag(string s)
    {
        diag.AppendLine(s);
        Plugin.L?.LogInfo(s);
    }

    static void Flush()
    {
        try { File.WriteAllText(diagPath, diag.ToString()); } catch { }
    }
}
