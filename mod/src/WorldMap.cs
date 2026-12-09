// 1.1.9: posición exacta en el mapa.
// El juego arma cada zona con una cuadrícula de "chunks" (un pedazo de pantalla). Cada sala sabe en qué
// chunk empieza (positionCoord) y cuántos chunks mide. Aquí se manda:
//   - "pc": la posición del personaje en chunks (con decimales)
//   - "worldRooms": la lista de salas de la zona con su rectángulo en chunks (cada 20 s o al cambiar de zona)
// Con eso el programa sabe exactamente dónde cae cada sala en el mapa de la guía.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using Il2CppInterop.Runtime.InteropTypes;

namespace CVLiveTracker;

public static class WorldMap
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;
    static Type tWorldVar;
    static List<object> worldVars = new();
    static float lastFind = -99, lastRooms = -99;
    static string roomsWorld, roomsJson;
    static double cw, ch;
    static object settings;
    static bool diagRooms, diagPc;

    static string F(double d) => d.ToString("0.###", CultureInfo.InvariantCulture);

    static object Get(object o, string name)
    {
        if (o == null) return null;
        try
        {
            var t = o.GetType();
            var p = t.GetProperty(name, All);
            if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(o);
            return t.GetField(name, All)?.GetValue(o);
        }
        catch { return null; }
    }

    static object Call(object o, string name, params object[] args)
    {
        if (o == null) return null;
        try
        {
            var m = o.GetType().GetMethods(All).FirstOrDefault(x => x.Name == name && x.GetParameters().Length == args.Length && !x.ContainsGenericParameters);
            return m?.Invoke(o, args);
        }
        catch { return null; }
    }

    static double[] Vec(object v)
    {
        object x = Get(v, "x"), y = Get(v, "y");
        if (x == null || y == null) return null;
        try { return new[] { Convert.ToDouble(x), Convert.ToDouble(y) }; } catch { return null; }
    }

    // recorre listas del juego (Il2Cpp) o de .NET
    static IEnumerable<object> Iter(object coll)
    {
        if (coll == null) yield break;
        if (coll is IEnumerable e && coll is not string)
        {
            foreach (var x in e) yield return x;
            yield break;
        }
        var t = coll.GetType();
        var count = t.GetProperty("Count", All) ?? t.GetProperty("Length", All);
        var item = t.GetMethod("get_Item", new[] { typeof(int) });
        if (count != null && item != null)
        {
            int n = Convert.ToInt32(count.GetValue(coll));
            for (int i = 0; i < n && i < 20000; i++) yield return item.Invoke(coll, new object[] { i });
            yield break;
        }
        var en = t.GetMethod("GetEnumerator", Type.EmptyTypes)?.Invoke(coll, null);
        if (en == null) yield break;
        var next = en.GetType().GetMethod("MoveNext", Type.EmptyTypes);
        var cur = en.GetType().GetProperty("Current");
        int guard = 0;
        while (next != null && cur != null && (bool)next.Invoke(en, null) && guard++ < 20000) yield return cur.GetValue(en);
    }

    static object WorldInstance(float now)
    {
        tWorldVar ??= Tracker.FindType("WorldInstanceVariable", "MotherBase.RoomDesigner");
        if (tWorldVar == null) return null;
        if (worldVars.Count == 0 && now - lastFind > 5f) { lastFind = now; worldVars = Tracker.FindAllPublic(tWorldVar); }
        foreach (var v in worldVars)
        {
            var wi = Get(v, "CurrentValue");
            if (wi is Il2CppObjectBase b && b.Pointer != IntPtr.Zero) return wi;
        }
        return null;
    }

    static int Int(object o) { try { return Convert.ToInt32(o); } catch { return 0; } }

    // devuelve el pedazo de JSON extra para /api/live
    public static string Extra(float now, object roomInstance, double[] player)
    {
        var sb = new StringBuilder();
        try
        {
            var wrd = Get(roomInstance, "worldRoomData") ?? roomInstance;
            var wi = WorldInstance(now);
            var world = Get(wi, "world");
            var ws = Get(world, "worldSettings") ?? Get(world, "settings");
            if (ws != null)
            {
                settings = ws;
                var w = Get(ws, "chunkWidth"); var h = Get(ws, "chunkHeight");
                if (w != null && h != null) { cw = Convert.ToDouble(w); ch = Convert.ToDouble(h); }
            }

            // posición del personaje en chunks
            var coord = Vec(Get(wrd, "positionCoord"));
            if (player != null && coord != null && cw > 0 && ch > 0)
            {
                double[] origin = null;
                if (settings != null) origin = Vec(Call(wrd, "GetWorldPosition", settings));
                double px, py;
                if (origin != null) { px = coord[0] + (player[0] - origin[0]) / cw; py = coord[1] + (player[1] - origin[1]) / ch; }
                else { px = player[0] / cw; py = player[1] / ch; }
                sb.Append($"\"pc\":[{F(px)},{F(py)}],\"cw\":{F(cw)},\"ch\":{F(ch)},");
                if (!diagPc)
                {
                    diagPc = true;
                    var rd = Get(wrd, "roomData");
                    Tracker.Diag($"map: chunk {F(cw)}x{F(ch)} · room coord {F(coord[0])},{F(coord[1])} size {Int(Call(rd, "GetWidth"))}x{Int(Call(rd, "GetHeight"))} · room origin {(origin == null ? "n/a" : F(origin[0]) + "," + F(origin[1]))} · player {F(player[0])},{F(player[1])} -> chunk {F(px)},{F(py)}");
                    Tracker.FlushPublic();
                }
            }

            // salas de la zona (cada 20 s, o al cambiar de zona)
            var worldName = Get(wrd, "worldName")?.ToString();
            if (world != null && worldName != null && (worldName != roomsWorld || now - lastRooms > 20f))
            {
                if (worldName != roomsWorld || roomsJson == null)
                {
                    var rs = new StringBuilder();
                    int n = 0;
                    foreach (var r in Iter(Call(world, "GetRooms") ?? Get(world, "_rooms")))
                    {
                        var id = Get(r, "id")?.ToString();
                        var c = Vec(Get(r, "positionCoord"));
                        var rd = Get(r, "roomData");
                        if (id == null || c == null || rd == null) continue;
                        int rw = Int(Call(rd, "GetWidth")), rh = Int(Call(rd, "GetHeight"));
                        if (n++ > 0) rs.Append(',');
                        rs.Append($"[\"{id.Replace("\"", "")}\",{F(c[0])},{F(c[1])},{rw},{rh}]");
                    }
                    roomsJson = n > 0 ? $"{{\"world\":\"{worldName}\",\"rooms\":[{rs}]}}" : null;
                    roomsWorld = worldName;
                    if (!diagRooms || n == 0) { diagRooms = true; Tracker.Diag($"map: {n} rooms in {worldName}"); Tracker.FlushPublic(); }
                }
                lastRooms = now;
                if (roomsJson != null) sb.Append($"\"worldRooms\":{roomsJson},");
            }
        }
        catch (Exception e)
        {
            if (!diagPc) { diagPc = true; Tracker.Diag("map: error " + e.Message); Tracker.FlushPublic(); }
        }
        return sb.ToString();
    }
}
