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
    static Type tSavable, tEntity, tComponent;
    static MethodInfo mKeyState, mFindOfType2, mGetComp, mGetCompParent;
    static object il2Savable, il2Entity;
    static Type tWorldSave;
    static MethodInfo mSaveSav;
    static float lastStatus = -999;
    static bool activeOnly;
    static int genFails;
    static float explorerScan = -99;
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
        // 1.1.5: también los objetos desactivados (el juego apaga los que no están en cámara)
        mFindOfType2 = tObject?.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .FirstOrDefault(m => m.Name == "FindObjectsOfType" && !m.IsGenericMethod && m.GetParameters().Length == 2 && m.GetParameters()[1].ParameterType == typeof(bool));
        tEntity = Tracker.FindType("Entity", "MotherBase.EntityFramework");
        tComponent = Tracker.FindType("Component", "UnityEngine");
        bool IsTypeArg(ParameterInfo p) => p.ParameterType.Name == "Type" && p.ParameterType != typeof(Type);
        mGetComp = tComponent?.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(m => m.Name == "GetComponent" && !m.IsGenericMethod && m.GetParameters().Length == 1 && IsTypeArg(m.GetParameters()[0]));
        mGetCompParent = tComponent?.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(m => m.Name == "GetComponentInParent" && !m.IsGenericMethod && m.GetParameters().Length >= 1 && IsTypeArg(m.GetParameters()[0]));
        il2Savable = tSavable == null ? null : Il2Of(tSavable);
        // 1.1.6: la función del juego que pasa las entidades al mundo (la que corre al salir de una sala),
        // apuntada a un WorldSave nuevo y vacío: así se lee el estado real sin tocar la partida
        tWorldSave = Tracker.FindType("WorldSave");
        mSaveSav = tSaveLogic.GetMethods(All).FirstOrDefault(m => m.Name == "SaveSavableEntities" && m.GetParameters().Length == 2);
        if (mSaveSav != null) Tracker.Diag($"snapshot: SaveLogic.SaveSavableEntities({string.Join(", ", mSaveSav.GetParameters().Select(p => p.ParameterType.FullName + " " + p.Name))}) WorldSave={(tWorldSave != null ? "OK" : "MISSING")}");
        else Tracker.Diag("snapshot: SaveSavableEntities MISSING");
        foreach (var n in new[] { "SavableEntityBase", "SavableEntity", "RuntimeSavableEntity" })
        {
            var t = Tracker.FindType(n);
            var chain = new List<string>();
            for (var b = t; b != null && chain.Count < 6; b = b.BaseType) chain.Add(b.Name);
            Tracker.Diag($"  {n}: {string.Join(" -> ", chain)}");
        }
        il2Entity = tEntity == null ? null : Il2Of(tEntity);
        Tracker.Diag($"snapshot: Entity={(tEntity != null ? tEntity.FullName : "MISSING")} GetComponent={(mGetComp != null ? "OK" : "MISSING")} GetComponentInParent={(mGetCompParent != null ? "OK" : "MISSING")} FindObjectsOfType(includeInactive)={(mFindOfType2 != null ? "OK" : "MISSING")}");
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

    static object Il2Of(Type t) => typeof(Il2CppInterop.Runtime.Il2CppType).GetMethod("From", new[] { typeof(Type) })?.Invoke(null, new object[] { t });

    // 1.1.5: posición real del personaje (el ExplorerComponent va en el personaje)
    public static double[] PlayerPos(float now)
    {
        try
        {
            if (explorer == null && now - explorerScan > 3f && !string.IsNullOrEmpty(Tracker.CurrentRoom) && now - Tracker.RoomSince > 2f) { explorerScan = now; explorer = FindLive(tExplorer); }
            if (explorer == null) return null;
            var tr = Get(explorer, "transform");
            var p = Get(tr, "position");
            object x = Get(p, "x"), y = Get(p, "y");
            if (x == null || y == null) return null;
            return new[] { Convert.ToDouble(x), Convert.ToDouble(y) };
        }
        catch { explorer = null; return null; }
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
                // el componente quedó viejo (cambio de escena): se vuelve a buscar
                if (ReferenceEquals(comp, explorer)) explorer = null;
                if (ReferenceEquals(comp, progress)) progress = null;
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
                // 1.1.5: el juego pasa sus listas internas al formato del save justo antes de guardar
                try { vt.GetMethod("PrepareForSerialization", Type.EmptyTypes)?.Invoke(v, null); } catch { }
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
                // 1.2: lo de la sala se lee cuando el juego lo pasa al mundo (al guardar o al cruzar una puerta)
                var liveEnts = new List<(string key, string state)>();
                if (liveEnts.Count > 0 && merged["savableEntityStates"] is JsonObject se && se["m_keys"] is JsonArray sk && se["m_values"] is JsonArray svs)
                {
                    bool strVals = svs.Count > 0 && svs[0] is JsonValue sv0 && sv0.TryGetValue<string>(out _);
                    var pos = new Dictionary<string, int>();
                    for (int q = 0; q < sk.Count; q++) { var kk = sk[q]?.GetValue<string>(); if (kk != null) pos[kk] = q; }
                    foreach (var (ek, est) in liveEnts)
                    {
                        // solo se suma lo conseguido: una sala vecina a medio cargar no debe desmarcar nada
                        bool isOn = est.Replace(" ", "").Contains("\"activated\":true");
                        bool known = pos.TryGetValue(ek, out var at);
                        if (!isOn && known) continue;
                        JsonNode nv;
                        try { nv = strVals ? JsonValue.Create(est) : JsonNode.Parse(est); } catch { continue; }
                        if (known) svs[at] = nv; else { sk.Add(ek); svs.Add(nv); pos[ek] = sk.Count - 1; }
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

    // El juego solo pasa al mundo lo de la sala cuando sales de ella.
    // Aquí se leen las entidades vivas (cofres, libros, fragmentos…) con la misma función que usa el juego al guardar.
    // 1.1.5: GetSaveKeyAndState recibe la Entity del objeto, y se incluyen los objetos desactivados.
    static List<(string key, string state)> LiveRoomEntities()
    {
        var list = new List<(string, string)>();
        if (tSavable == null || mKeyState == null || il2Savable == null) return list;
        System.Collections.IEnumerable arr;
        try
        {
            if (mFindOfType2 != null) arr = mFindOfType2.Invoke(null, new[] { il2Savable, (object)true }) as System.Collections.IEnumerable;
            else arr = mFindOfType?.Invoke(null, new[] { il2Savable }) as System.Collections.IEnumerable;
        }
        catch (Exception e) { DiagOnce("savfind", "live entities: find failed " + (e.InnerException ?? e).Message); return list; }
        if (arr == null) return list;
        var ctor = tSavable.GetConstructor(new[] { typeof(IntPtr) });
        var entCtor = tEntity?.GetConstructor(new[] { typeof(IntPtr) });
        var ps = mKeyState.GetParameters();
        int n = 0, bad = 0, noEnt = 0, on = 0, total = 0;
        string firstErr = null;
        foreach (var o in arr)
        {
            if (o is not Il2CppObjectBase b || ctor == null) continue;
            total++;
            var sav = ctor.Invoke(new object[] { b.Pointer });
            try
            {
                object r;
                if (ps.Length == 1)
                {
                    var ent = FindEntity(sav, entCtor);
                    if (ent == null) { noEnt++; continue; }
                    r = mKeyState.Invoke(sav, new[] { ent });
                }
                else if (ps.Length == 0) r = mKeyState.Invoke(sav, null);
                else if (ps.Length == 2 && ps[0].IsOut && ps[1].IsOut)
                {
                    var args = new object[2];
                    mKeyState.Invoke(sav, args);
                    r = null;
                    var k2 = Text(args[0]); var s2 = Text(args[1]);
                    if (!string.IsNullOrEmpty(k2) && !string.IsNullOrEmpty(s2)) { list.Add((k2, s2)); n++; if (s2.Contains("true")) on++; }
                    else bad++;
                    continue;
                }
                else { bad++; continue; }
                var key = Text(Get(r, "Item1") ?? Get(r, "Key") ?? Get(r, "key"));
                var state = Text(Get(r, "Item2") ?? Get(r, "Value") ?? Get(r, "value"));
                if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(state)) { bad++; continue; }
                list.Add((key, state));
                n++;
                if (state.Replace(" ", "").Contains("\"activated\":true")) on++;
            }
            catch (Exception e) { bad++; firstErr ??= (e.InnerException ?? e).GetType().Name + ": " + (e.InnerException ?? e).Message; }
        }
        DiagOnce("savok", $"live entities: {total} found, {n} read ({on} activated), {noEnt} without entity, {bad} skipped{(firstErr != null ? " · first error: " + firstErr : "")} (example: {(list.Count > 0 ? list[0].Item1 + " = " + list[0].Item2 : "none")})");
        if (on > 0) DiagOnce("savon", $"live entities: activated example {list.First(x => x.Item2.Contains("true")).Item1}");
        return list;
    }

    // 1.1.6: estado real de todas las entidades guardables cargadas, calculado por el propio juego
    static List<(string key, string state)> GameSavableStates()
    {
        var list = new List<(string, string)>();
        if (mSaveSav == null || tWorldSave == null || tEntity == null || il2Entity == null || mFindOfType2 == null) return list;
        int ents = 0, on = 0;
        try
        {
            // 1.1.7: el juego espera un EntityCacheReadOnly; se arma con los conjuntos de entidades del propio juego
            var ctx = Get(saveLogic, "_entityContext");
            var pt = mSaveSav.GetParameters()[0].ParameterType;
            if (ctx == null) { DiagOnce("ssectx", "game states: entity context missing"); return list; }
            var ws = Activator.CreateInstance(tWorldSave);
            int calls = 0;
            // 1.1.8: el contexto ya da sus listas como EntityCacheReadOnly (entities / disabledEntities)
            foreach (var propName in activeOnly ? new[] { "entities" } : new[] { "entities", "disabledEntities" })
            {
                object coll = null;
                var gm = ctx.GetType().GetMethod("get_" + propName, Type.EmptyTypes);
                if (gm != null) coll = gm.Invoke(ctx, null);
                if (coll == null) { DiagOnce("ssenull" + propName, $"game states: {propName} null"); continue; }
                if (!pt.IsInstanceOfType(coll))
                {
                    // 1.1.9: es un EntityQuery: él mismo da su versión de solo lectura
                    var ro = coll.GetType().GetMethod("GetReadOnly", Type.EmptyTypes);
                    if (ro != null) { try { var r2 = ro.Invoke(coll, null); if (r2 != null && pt.IsInstanceOfType(r2)) coll = r2; } catch { } }
                }
                if (!pt.IsInstanceOfType(coll))
                {
                    DiagOnce("ssetype" + propName, $"game states: {propName} is {coll.GetType().FullName}, expected {pt.FullName}");
                    if (coll is Il2CppObjectBase cb) coll = pt.GetConstructor(new[] { typeof(IntPtr) })?.Invoke(new object[] { cb.Pointer });
                    if (coll == null) continue;
                }
                try { ents += Convert.ToInt32(Get(ctx, propName == "entities" ? "enabledEntityCount" : "disabledEntityCount") ?? 0); } catch { }
                // 1.1.10: es genérica <T: SavableEntityBase>; el juego la usa con las clases concretas
                if (mSaveSav == null) break;
                if (mSaveSav.IsGenericMethodDefinition)
                {
                    foreach (var tn in new[] { "SavableEntity", "RuntimeSavableEntity" })
                    {
                        var tt = Tracker.FindType(tn);
                        if (tt == null) continue;
                        try
                        {
                            var call = mSaveSav.MakeGenericMethod(tt);
                            call.Invoke(call.IsStatic ? null : saveLogic, new[] { coll, ws });
                            calls++;
                        }
                        catch (Exception ge) { if (++genFails >= 8) { mSaveSav = null; DiagOnce("ssegenoff", "game states: turned off (the game's function doesn't work from outside); pickups update when you save or change rooms"); } DiagOnce("ssegen" + tn + propName, $"game states: <{tn}> on {propName}: {(ge.InnerException ?? ge).Message.Split('\n')[0]}"); }
                    }
                }
                else
                {
                    mSaveSav.Invoke(mSaveSav.IsStatic ? null : saveLogic, new[] { coll, ws });
                    calls++;
                }
            }
            if (calls == 0) { DiagOnce("ssesets", "game states: entity sets not found"); return list; }
            var j = ToJson(ws);
            if (string.IsNullOrEmpty(j) || JsonNode.Parse(j) is not JsonObject w || w["savableEntityStates"] is not JsonObject se ||
                se["m_keys"] is not JsonArray k || se["m_values"] is not JsonArray v)
            { DiagOnce("ssejson", "game states: no savableEntityStates in result " + (j ?? "").Substring(0, Math.Min(120, (j ?? "").Length))); return list; }
            for (int i = 0; i < k.Count && i < v.Count; i++)
            {
                var key = k[i]?.GetValue<string>();
                var val = v[i] is JsonValue jv && jv.TryGetValue<string>(out var sv) ? sv : v[i]?.ToJsonString();
                if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(val)) continue;
                list.Add((key, val));
                if (val.Replace(" ", "").Contains("\"activated\":true")) on++;
            }
            DiagOnce("sseok", $"game states: OK · {ents} entities -> {list.Count} states ({on} activated) · example: {(list.Count > 0 ? list[0].Item1 + " = " + list[0].Item2 : "none")}");
        }
        catch (Exception e)
        {
            var ex = e.InnerException ?? e;
            var at = (ex.StackTrace ?? "").Split('\n').FirstOrDefault()?.Trim();
            DiagOnce(activeOnly ? "sseerr2" : "sseerr", $"game states: error {ex.GetType().Name}: {ex.Message} ({ents} entities{(activeOnly ? ", active only" : "")}) at {at}");
            // con las entidades apagadas falló: se intenta solo con las activas
            if (!activeOnly) activeOnly = true;
            // nota: activeOnly ahora significa "solo entidades activas" (_enabledEntities)
        }
        if (lastRun - lastStatus > 120f)
        {
            lastStatus = lastRun;
            Tracker.Diag($"[{DateTime.Now:HH:mm:ss}] room {Tracker.CurrentRoom} · game states {list.Count} ({on} activated) from {ents} entities");
            Tracker.FlushPublic();
        }
        return list;
    }

    static object MakeCollection(Type pt, List<object> items)
    {
        try
        {
            // arreglo del juego (Il2CppReferenceArray<Entity>)
            if (pt.Name.StartsWith("Il2CppReferenceArray"))
            {
                var arr = Array.CreateInstance(tEntity, items.Count);
                for (int i = 0; i < items.Count; i++) arr.SetValue(items[i], i);
                return Activator.CreateInstance(pt, new object[] { arr });
            }
            // lista concreta (List<Entity>, HashSet<Entity>…)
            if (!pt.IsInterface && !pt.IsAbstract && pt.GetConstructor(Type.EmptyTypes) != null)
            {
                var add = pt.GetMethod("Add", new[] { tEntity });
                if (add != null)
                {
                    var c = Activator.CreateInstance(pt);
                    foreach (var it in items) add.Invoke(c, new[] { it });
                    return c;
                }
            }
            // interfaz (IEnumerable<Entity>, IList<Entity>…): una List<Entity> convertida
            var tList = Tracker.FindType("List`1", "System.Collections.Generic")?.MakeGenericType(tEntity);
            if (tList == null) return null;
            var list = Activator.CreateInstance(tList);
            var ladd = tList.GetMethod("Add", new[] { tEntity });
            foreach (var it in items) ladd.Invoke(list, new[] { it });
            if (pt.IsAssignableFrom(tList)) return list;
            var cast = typeof(Il2CppObjectBase).GetMethod("Cast")?.MakeGenericMethod(pt);
            return cast?.Invoke(list, null);
        }
        catch (Exception e) { DiagOnce("ssemk", "game states: collection error " + (e.InnerException ?? e).Message); return null; }
    }

    static object FindEntity(object comp, ConstructorInfo entCtor)
    {
        if (entCtor == null || il2Entity == null) return null;
        object c = null;
        try { c = mGetComp?.Invoke(comp, new[] { il2Entity }); } catch { }
        if (c is not Il2CppObjectBase cb || cb.Pointer == IntPtr.Zero)
        {
            try
            {
                var pars = mGetCompParent?.GetParameters();
                if (pars != null) c = mGetCompParent.Invoke(comp, pars.Length == 1 ? new[] { il2Entity } : new[] { il2Entity, (object)true });
            }
            catch { }
        }
        if (c is not Il2CppObjectBase pb || pb.Pointer == IntPtr.Zero) return null;
        return entCtor.Invoke(new object[] { pb.Pointer });
    }

    static string Text(object v)
    {
        if (v == null) return null;
        if (v is string s) return s;
        if (v is Il2CppObjectBase && v.GetType().Name != "String")
        {
            try { var j = ToJson(v); if (!string.IsNullOrEmpty(j) && j != "{}") return j; } catch { }
        }
        return v.ToString();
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
