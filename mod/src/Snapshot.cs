// Foto en vivo de la partida: arma el mismo JSON que el .sav con el estado actual del juego,
// sin esperar a que el juego guarde. Solo lee: nunca escribe el save ni cambia la partida.
//
// Usa SaveLogic del juego:
//   _currentSave        -> la partida tal como se guardó por última vez (GlobalSave)
//   GeneratePlayerSave() -> el estado actual del jugador (jefes, objetos, salas, puertas, secretos)
//   RuntimeWorldSave    -> el estado actual del mundo donde estás (objetos recogidos, estatuas…)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;

namespace CVLiveTracker;

public static class Snapshot
{
    static Type tSaveLogic, tJson, tWorldVar, tRedWine, tExplorer, tProgress, tObject;
    static MethodInfo mFindOfType;
    static object explorer, progress;
    static Type tSavable;
    static MethodInfo mKeyState;
    static float playerScan = -99;
    static MethodInfo mToJson, mGenerate, mWorldKey;
    static object saveLogic;
    static float lastRun = -99;
    static string lastHash = "";
    static bool sending, diagDone, warnedNoLogic;
    static int errors;
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(3) };

    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    public static void Init(Harmony harmony)
    {
        tSaveLogic = Tracker.FindType("SaveLogic");
        tJson = Tracker.FindType("JsonUtility", "UnityEngine");
        mToJson = tJson?.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .FirstOrDefault(m => m.Name == "ToJson" && m.GetParameters().Length == 1 && !m.IsGenericMethod);
        Tracker.Diag($"snapshot: SaveLogic={(tSaveLogic == null ? "MISSING" : tSaveLogic.FullName)} JsonUtility.ToJson={(mToJson != null ? "OK" : "MISSING")}");
        if (tSaveLogic == null) return;

        foreach (var m in tSaveLogic.GetMethods(All).Where(m => m.Name.Contains("GeneratePlayerSave") || m.Name.Contains("WorldSaveKey") || m.Name == "get_CurrentSave" || m.Name == "get_RuntimeWorldSave"))
            Tracker.Diag($"  SaveLogic.{m.Name}({string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name))}) -> {m.ReturnType.Name}{(m.IsStatic ? " [static]" : "")}");

        mGenerate = tSaveLogic.GetMethods(All).FirstOrDefault(m => m.Name == "GeneratePlayerSave" && m.GetParameters().Length == 0 && !m.IsStatic);
        mWorldKey = tSaveLogic.GetMethods(All).FirstOrDefault(m => m.Name == "GetCurrentWorldSaveKey" && m.GetParameters().Length == 0);

        // 1.1.1: sin parches sobre SaveLogic (la 1.1 cerraba el juego al cargar).
        // La instancia se busca leyendo, desde el hilo principal, la variable del mundo actual.
        tWorldVar = Tracker.FindType("WorldInstanceVariable", "MotherBase.RoomDesigner");
        tRedWine = Tracker.FindType("RedWineWorldInstance", "RoomManager");
        tExplorer = Tracker.FindType("ExplorerComponent");
        tProgress = Tracker.FindType("CharacterProgressionComponent");
        tObject = Tracker.FindType("Object", "UnityEngine");
        tSavable = Tracker.FindType("SavableEntityBase");
        mKeyState = tSavable?.GetMethods(All).FirstOrDefault(m => m.Name == "GetSaveKeyAndState");
        if (mKeyState != null)
            Tracker.Diag($"snapshot: SavableEntityBase.GetSaveKeyAndState({string.Join(", ", mKeyState.GetParameters().Select(p => (p.IsOut ? "out " : "") + p.ParameterType.Name))}) -> {mKeyState.ReturnType.Name}");
        else Tracker.Diag("snapshot: SavableEntityBase.GetSaveKeyAndState MISSING");
        mFindOfType = tObject?.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .FirstOrDefault(m => m.Name == "FindObjectsOfType" && !m.IsGenericMethod && m.GetParameters().Length == 1);
        Tracker.Diag($"snapshot: WorldInstanceVariable={(tWorldVar != null ? "OK" : "MISSING")} RedWineWorldInstance={(tRedWine != null ? "OK" : "MISSING")} Explorer={(tExplorer != null ? "OK" : "MISSING")} Progression={(tProgress != null ? "OK" : "MISSING")} FindObjectsOfType={(mFindOfType != null ? "OK" : "MISSING")}");
    }

    // se llama desde Tracker.Tick (hilo principal del juego)
    public static void Tick(float now)
    {
        if (!Plugin.LiveCompletion.Value || mToJson == null || tSaveLogic == null) return;
        if (now - lastRun < Plugin.SnapshotSeconds.Value) return;
        lastRun = now;
        // nada durante cargas: la sala tiene que llevar al menos 4 s igual
        if (string.IsNullOrEmpty(Tracker.CurrentRoom) || now - Tracker.RoomSince < 4f) return;
        if (saveLogic == null)
        {
            TryFindInstance();
            if (saveLogic == null)
            {
                if (!warnedNoLogic && now > 60) { warnedNoLogic = true; Tracker.Diag("snapshot: SaveLogic instance not found yet"); Tracker.FlushPublic(); }
                return;
            }
        }
        try
        {
            var json = Build();
            if (json == null) return;
            var forHash = System.Text.RegularExpressions.Regex.Replace(json, "\"(playTimeInSeconds|totalPlaytime|saveDate)\":[^,}]*", "");
            var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(forHash)))[..16];
            if (hash == lastHash) return;
            lastHash = hash;
            Post(json, hash);
        }
        catch (Exception e)
        {
            if (errors++ < 5) { Tracker.Diag("snapshot error: " + e); Tracker.FlushPublic(); }
        }
    }

    static void TryFindInstance()
    {
        try
        {
            foreach (var v in Tracker.FindAllPublic(tWorldVar))
            {
                var wi = Get(v, "CurrentValue");
                if (wi is not Il2CppObjectBase b || b.Pointer == IntPtr.Zero || tRedWine == null) continue;
                var rw = tRedWine.GetConstructor(new[] { typeof(IntPtr) })?.Invoke(new object[] { b.Pointer });
                var sl = Get(rw, "saveLogic");
                if (sl != null) { saveLogic = sl; Tracker.Diag($"snapshot: SaveLogic found via world instance ('{Get(v, "name")}')"); Tracker.FlushPublic(); return; }
            }
        }
        catch (Exception e) { if (errors++ < 5) Tracker.Diag("find SaveLogic failed: " + e.Message); }
    }

    static object FindLive(Type t)
    {
        if (t == null || mFindOfType == null) return null;
        try
        {
            var il2 = typeof(Il2CppInterop.Runtime.Il2CppType).GetMethod("From", new[] { typeof(Type) })?.Invoke(null, new object[] { t });
            if (mFindOfType.Invoke(null, new[] { il2 }) is System.Collections.IEnumerable arr)
            {
                var ctor = t.GetConstructor(new[] { typeof(IntPtr) });
                foreach (var o in arr) if (o is Il2CppObjectBase b && ctor != null) return ctor.Invoke(new object[] { b.Pointer });
            }
        }
        catch { }
        return null;
    }

    // reemplaza playerSave[key] por el campo en vivo del componente, si se puede serializar igual que en el save
    static readonly HashSet<string> diagFields = new();
    static void DiagOnce(string key, string msg)
    {
        if (diagFields.Add(key)) { Tracker.Diag(msg); Tracker.FlushPublic(); }
    }

    // reemplaza playerSave[key] por el campo en vivo del componente.
    // 1.1.3: si el campo es un Dictionary del juego (JsonUtility no lo serializa), se recorre a mano.
    static bool ReplaceFromComponent(JsonObject ps, object comp, string field, string key)
    {
        try
        {
            var val = Get(comp, field);
            if (val == null) { DiagOnce(field, $"live {field}: null on {comp.GetType().Name}"); return false; }
            JsonObject node = null;
            var j = ToJson(val);
            if (!string.IsNullOrEmpty(j) && JsonNode.Parse(j) is JsonObject n1 && n1["m_keys"] is JsonArray) node = n1;
            string how = "JsonUtility";
            if (node == null) { node = FromDictionary(val, ps[key] as JsonObject); how = "dictionary"; }
            if (node == null || node["m_keys"] is not JsonArray k || node["m_values"] is not JsonArray)
            {
                DiagOnce(field, $"live {field}: unreadable ({val.GetType().FullName}) json='{(j ?? "").Substring(0, Math.Min(80, (j ?? "").Length))}'");
                return false;
            }
            if (ps[key] is JsonObject old && old["m_keys"] is JsonArray ok && k.Count < ok.Count / 2)
            {
                DiagOnce(field + "small", $"live {field}: {k.Count} entries vs {ok.Count} saved, ignored");
                return false;
            }
            DiagOnce(field + "ok", $"live {field}: OK via {how} ({k.Count} entries, {val.GetType().Name})");
            ps[key] = node;
            return true;
        }
        catch (Exception e) { DiagOnce(field + "err", $"live {field}: error {e.GetType().Name}: {e.Message}"); return false; }
    }

    // Il2CppSystem.Collections.Generic.Dictionary<K,V> -> { m_keys, m_values } con el mismo formato que el save
    static JsonObject FromDictionary(object dict, JsonObject saved)
    {
        var t = dict.GetType();
        var mEnum = t.GetMethod("GetEnumerator", Type.EmptyTypes);
        if (mEnum == null) return null;
        var en = mEnum.Invoke(dict, null);
        if (en == null) return null;
        var mNext = en.GetType().GetMethod("MoveNext", Type.EmptyTypes);
        var pCur = en.GetType().GetProperty("Current");
        if (mNext == null || pCur == null) return null;
        // ¿el save guarda los valores como texto JSON o como número?
        bool valuesAsString = saved?["m_values"] is JsonArray sv && sv.Count > 0 && sv[0] is JsonValue v0 && v0.TryGetValue<string>(out _);
        var keys = new JsonArray();
        var vals = new JsonArray();
        int guard = 0;
        while ((bool)mNext.Invoke(en, null) && guard++ < 100000)
        {
            var kv = pCur.GetValue(en);
            var k = Get(kv, "Key") ?? Get(kv, "key");
            var v = Get(kv, "Value") ?? Get(kv, "value");
            if (k == null) continue;
            keys.Add(k.ToString());
            if (v == null) { vals.Add(null); continue; }
            var vt = v.GetType();
            if (vt.IsPrimitive || vt.IsEnum) vals.Add(Convert.ToInt32(v));
            else if (v is string str) vals.Add(str);
            else
            {
                var vj = ToJson(v);
                if (string.IsNullOrEmpty(vj)) return null;
                vals.Add(valuesAsString ? JsonValue.Create(vj) : JsonNode.Parse(vj));
            }
        }
        return new JsonObject { ["m_keys"] = keys, ["m_values"] = vals };
    }

    static object Get(object o, string name)
    {
        if (o == null) return null;
        var t = o.GetType();
        var p = t.GetProperty(name, All);
        if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(o);
        var f = t.GetField(name, All);
        return f?.GetValue(o);
    }

    static string ToJson(object o) => o == null ? null : mToJson.Invoke(null, new[] { o }) as string;

    static string Build()
    {
        var cur = Get(saveLogic, "CurrentSave") ?? Get(saveLogic, "_currentSave");
        if (cur == null) return null; // aún en el menú
        var baseJson = ToJson(cur);
        if (string.IsNullOrEmpty(baseJson)) return null;
        var root = JsonNode.Parse(baseJson) as JsonObject;
        if (root == null) return null;

        // jugador: estado actual
        string psJson = null;
        if (mGenerate != null && Plugin.UseGeneratePlayerSave.Value)
        {
            try { psJson = ToJson(mGenerate.Invoke(saveLogic, null)); }
            catch (Exception e) { if (errors++ < 5) Tracker.Diag("GeneratePlayerSave failed: " + (e.InnerException ?? e).Message); }
        }
        if (!string.IsNullOrEmpty(psJson))
        {
            var ps = JsonNode.Parse(psJson);
            if (ps is JsonObject pso && pso.ContainsKey("playTimeInSeconds")) root["playerSave"] = ps;
        }
        // salas/secretos/puertas y jefes en vivo, leyendo los componentes del personaje
        string liveParts = "";
        if (root["playerSave"] is JsonObject psObj)
        {
            if (lastRun - playerScan > 10f || explorer == null || progress == null)
            {
                playerScan = lastRun;
                explorer = FindLive(tExplorer) ?? explorer;
                progress = FindLive(tProgress) ?? progress;
                DiagOnce("comps", $"live components: explorer={(explorer != null ? "found" : "not found")} progression={(progress != null ? "found" : "not found")}");
            }
            if (explorer != null && ReplaceFromComponent(psObj, explorer, "worldRoomExplorationStates", "worldRoomExplorationStates")) liveParts += " rooms";
            if (progress != null && ReplaceFromComponent(psObj, progress, "characterProgressionSteps", "characterProgressionSteps")) liveParts += " bosses";
        }

        // mundo actual: estado en vivo
        var rws = Get(saveLogic, "RuntimeWorldSave") ?? Get(saveLogic, "_runtimeWorldSave");
        string key = null;
        try { key = mWorldKey?.Invoke(saveLogic, null) as string; } catch { }
        if (rws != null && !string.IsNullOrEmpty(key) && root["worldSaves"] is JsonObject ws &&
            ws["m_keys"] is JsonArray keys && ws["m_values"] is JsonArray vals)
        {
            var rwsJson = ToJson(rws);
            if (!string.IsNullOrEmpty(rwsJson))
            {
                int idx = -1;
                for (int i = 0; i < keys.Count; i++) if (keys[i]?.GetValue<string>() == key) { idx = i; break; }
                // 1.1.2: el mundo en vivo se SUMA al guardado (antes lo reemplazaba y se perdían objetos)
                bool asString = idx >= 0 && vals[idx] is JsonValue jv && jv.TryGetValue<string>(out _);
                var live = JsonNode.Parse(rwsJson) as JsonObject;
                JsonObject merged;
                if (idx >= 0)
                {
                    var baseNode = asString ? JsonNode.Parse(vals[idx]!.GetValue<string>()) : Clone(vals[idx]);
                    merged = baseNode as JsonObject ?? new JsonObject();
                    MergeEntities(merged, live);
                }
                else merged = live ?? new JsonObject();
                JsonNode val = asString ? JsonValue.Create(merged.ToJsonString()) : merged;
                // sobreponer las entidades vivas de la sala actual
                var liveEnts = LiveRoomEntities();
                if (liveEnts.Count > 0 && merged["savableEntityStates"] is JsonObject se && se["m_keys"] is JsonArray sk && se["m_values"] is JsonArray svs)
                {
                    bool strVals = svs.Count > 0 && svs[0] is JsonValue sv0 && sv0.TryGetValue<string>(out _);
                    var pos = new Dictionary<string, int>();
                    for (int q = 0; q < sk.Count; q++) { var kk = sk[q]?.GetValue<string>(); if (kk != null) pos[kk] = q; }
                    foreach (var (ek, est) in liveEnts)
                    {
                        JsonNode nv;
                        try { nv = strVals ? JsonValue.Create(est) : JsonNode.Parse(est); } catch { continue; }
                        if (pos.TryGetValue(ek, out var at)) svs[at] = nv; else { sk.Add(ek); svs.Add(nv); }
                    }
                    if (asString) val = JsonValue.Create(merged.ToJsonString());
                }
                if (idx >= 0) vals[idx] = val;
                else { keys.Add(key); vals.Add(val); }
            }
        }

        if (!diagDone)
        {
            diagDone = true;
            Tracker.Diag($"snapshot: first build OK · base {baseJson.Length} chars · playerSave {(psJson == null ? "from last save" : "live")} · live parts:{(liveParts == "" ? " none" : liveParts)} · world key '{key}' · runtime world {(rws != null ? "yes" : "no")}");
            Tracker.FlushPublic();
        }
        return root.ToJsonString();
    }

    // 1.1.4: el juego solo pasa al mundo lo de la sala cuando sales de ella.
    // Aquí se leen las entidades vivas de la sala actual (cofres, libros, fragmentos…).
    static List<(string key, string state)> LiveRoomEntities()
    {
        var list = new List<(string, string)>();
        if (tSavable == null || mFindOfType == null || mKeyState == null) return list;
        System.Collections.IEnumerable arr;
        try
        {
            var il2 = typeof(Il2CppInterop.Runtime.Il2CppType).GetMethod("From", new[] { typeof(Type) })?.Invoke(null, new object[] { tSavable });
            arr = mFindOfType.Invoke(null, new[] { il2 }) as System.Collections.IEnumerable;
        }
        catch (Exception e) { DiagOnce("savfind", "live entities: find failed " + e.Message); return list; }
        if (arr == null) return list;
        var ctor = tSavable.GetConstructor(new[] { typeof(IntPtr) });
        var ps = mKeyState.GetParameters();
        int n = 0, bad = 0;
        foreach (var o in arr)
        {
            if (o is not Il2CppObjectBase b || ctor == null) continue;
            var ent = ctor.Invoke(new object[] { b.Pointer });
            try
            {
                string key = null, state = null;
                if (ps.Length == 2 && ps[0].IsOut && ps[1].IsOut)
                {
                    var args = new object[2];
                    mKeyState.Invoke(ent, args);
                    key = args[0]?.ToString(); state = args[1]?.ToString();
                }
                else if (ps.Length == 0)
                {
                    var r = mKeyState.Invoke(ent, null);
                    key = (Get(r, "Item1") ?? Get(r, "Key") ?? Get(r, "key"))?.ToString();
                    state = (Get(r, "Item2") ?? Get(r, "Value") ?? Get(r, "value"))?.ToString();
                }
                if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(state)) { bad++; continue; }
                list.Add((key, state));
                n++;
            }
            catch (Exception e) { bad++; DiagOnce("savcall", "live entities: call failed " + (e.InnerException ?? e).Message); }
        }
        DiagOnce("savok", $"live entities: {n} read, {bad} skipped (example: {(list.Count > 0 ? list[0].Item1 + " = " + list[0].Item2 : "none")})");
        return list;
    }

    static JsonNode Clone(JsonNode n) => n == null ? null : JsonNode.Parse(n.ToJsonString());

    static void MergeEntities(JsonObject into, JsonObject live)
    {
        if (live == null) return;
        if (into["savableEntityStates"] is not JsonObject a || live["savableEntityStates"] is not JsonObject b) return;
        if (a["m_keys"] is not JsonArray ak || a["m_values"] is not JsonArray av || b["m_keys"] is not JsonArray bk || b["m_values"] is not JsonArray bv) return;
        var pos = new Dictionary<string, int>();
        for (int i = 0; i < ak.Count; i++) { var k = ak[i]?.GetValue<string>(); if (k != null) pos[k] = i; }
        for (int i = 0; i < bk.Count && i < bv.Count; i++)
        {
            var k = bk[i]?.GetValue<string>();
            if (k == null) continue;
            var v = Clone(bv[i]);
            if (pos.TryGetValue(k, out var at)) av[at] = v;
            else { ak.Add(k); av.Add(v); pos[k] = ak.Count - 1; }
        }
        // el contador de completado: el mayor de los dos (nunca menos que lo guardado)
        try
        {
            int c1 = into["currentCompletionItemCount"]?.GetValue<int>() ?? 0;
            int c2 = live["currentCompletionItemCount"]?.GetValue<int>() ?? 0;
            into["currentCompletionItemCount"] = Math.Max(c1, c2);
        }
        catch { }
    }

    static void Post(string json, string hash)
    {
        if (sending) return;
        sending = true;
        var port = Tracker.PortPublic;
        Task.Run(async () =>
        {
            try
            {
                var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/api/livesave")
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
                req.Headers.Add("X-Hash", hash);
                await http.SendAsync(req);
            }
            catch { lastHash = ""; }
            finally { sending = false; }
        });
    }
}
