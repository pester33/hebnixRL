using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;

namespace PPModLoader
{
    public enum ModState { Off, On, Changed, Blocked, Error }

    public class LoadedMod : IModInfo
    {
        public string Folder, Id, Hash = "";
        public ModJson Json;
        public ModMetaData Meta;
        public Mod GameMod;
        public byte[] Dll;
        public Assembly Assembly;
        public Type Entry;
        public bool OnLoadDone;
        public string Error;                                   // compile/load problem
        public string RuntimeError;                            // last crash while running
        public List<string> Findings = new List<string>();     // safety check results
        public Sprite Thumb; public bool ThumbTried;

        public string Name { get { return Json.Name ?? Id; } }
        public string Identifier { get { return !string.IsNullOrEmpty(Json.UGCIdentity) ? Json.UGCIdentity : Name; } }
        public string[] Authors { get { return new[] { Json.Author }; } }
        public string Summary { get { return Json.Description; } }
        public string Version { get { return Json.ModVersion; } }
        public string GameVersion { get { return Json.GameVersion; } }
        public string[] Tags { get { return Json.Tags; } }
        public string[] Dependencies { get { return new string[0]; } }
        public string[] LoadBefore { get { return new string[0]; } }
        public string[] LoadAfter { get { return new string[0]; } }
    }

    // Registers with the game's own ModLoaderRegistry, next to the (still empty) Lua loader.
    public class CSharpModLoader : IModLoader
    {
        public static CSharpModLoader Instance;
        readonly object gate = new object();
        readonly List<LoadedMod> mods = new List<LoadedMod>();
        readonly ModCompiler compiler;
        readonly StateStore store;
        volatile bool listDirty;
        public bool MapHasRun;         // mods have started on a map this session
        public string LastMessage = "";

        public CSharpModLoader(string compilerExe, string self, string managed, StateStore choices, string temp)
        {
            compiler = new ModCompiler(compilerExe, temp, ModCompiler.GameReferences(managed).Concat(new[] { self }));
            store = choices;
        }

        static void Info(string s) { Log.Info(s); }
        static void Fail(string s) { Log.Error(s); }

        public LoadedMod[] All { get { lock (gate) return mods.ToArray(); } }
        public LoadedMod Find(Mod m) { return m == null ? null : All.FirstOrDefault(x => x.GameMod == m); }
        public LoadedMod Find(ModMetaData m) { return m == null ? null : All.FirstOrDefault(x => x.Meta == m); }
        public LoadedMod Find(Assembly a) { return a == null ? null : All.FirstOrDefault(x => x.Assembly == a); }

        // --------------------------------------------------------------
        //  State
        // --------------------------------------------------------------
        public ModState StateOf(LoadedMod m)
        {
            if (m.Error != null) return ModState.Error;
            var c = store.Get(m.Id);
            if (m.Findings.Count > 0 && c.TrustedHash != m.Hash) return ModState.Blocked;
            if (!c.Enabled) return ModState.Off;
            if (c.EnabledHash == m.Hash || (PPModLoader.Main.KeepOnAfterEdit.Value && c.EnabledHash != "")) return ModState.On;
            return ModState.Changed;
        }

        public bool SetEnabled(LoadedMod m, bool on)
        {
            var st = StateOf(m);
            if (on && (st == ModState.Error || st == ModState.Blocked)) { LastMessage = m.Name + (st == ModState.Error ? " has errors, so it can't be turned on." : " is blocked by the safety check."); return false; }
            var c = store.Get(m.Id);
            c.Enabled = on; if (on) c.EnabledHash = m.Hash;
            Save(); SyncMeta(m);
            LastMessage = m.Name + (on ? " is on." : " is off.") + (CatalogBehaviour.Main ? " Reload the map to apply it." : "");
            return true;
        }

        public void Trust(LoadedMod m)
        {
            var c = store.Get(m.Id); c.TrustedHash = m.Hash; Save(); SyncMeta(m);
            Info("Player trusted " + m.Name + " " + m.Hash.Substring(0, 12) + ": " + string.Join("; ", m.Findings.ToArray()));
            LastMessage = m.Name + " is trusted. You can turn it on now.";
        }

        void Save() { try { store.Save(); } catch (Exception e) { Fail("Could not save mod choices: " + e.Message); } }

        static readonly PropertyInfo suspicious = AccessTools.Property(typeof(ModMetaData), "Suspicious"), needsApproval = AccessTools.Property(typeof(ModMetaData), "NeedsUpdateApproval");

        // mirrors our state into the fields the old Mods screen shows
        public void SyncMeta(LoadedMod m)
        {
            var st = StateOf(m);
            m.Meta.Active = st == ModState.On;
            m.Meta.HasErrors = st == ModState.Error || st == ModState.Blocked;
            m.Meta.Errors = st == ModState.Error ? m.Error : st == ModState.Blocked ? "It " + string.Join("\nIt ", m.Findings.ToArray()) : null;
            try { suspicious.SetValue(m.Meta, st == ModState.Blocked, null); needsApproval.SetValue(m.Meta, st == ModState.Changed, null); } catch { }
            m.GameMod.Errors = m.Meta.HasErrors ? new[] { m.Meta.Errors } : new string[0];
            m.GameMod.Status = st.ToString();
        }

        // --------------------------------------------------------------
        //  Loading a folder (runs on a background thread: no Unity calls)
        // --------------------------------------------------------------
        public Task<bool> TryLoadAsync(IModSource source, DirectoryInfo directory)
        {
            return Task.Run(() => LoadFolder(source, directory.FullName, false));
        }

        bool LoadFolder(IModSource source, string folder, bool force)
        {
            string file = Path.Combine(folder, "mod.json");
            if (!File.Exists(file)) return false;
            string id = Path.GetFileName(folder.TrimEnd('\\', '/'));
            var m = new LoadedMod { Folder = folder, Id = id };
            try
            {
                m.Json = ModJson.Read(file);
                if (m.Json.Scripts.Length == 0) return false; // not a C# mod, leave it for the Lua loader
                var files = ModSource.Resolve(folder, m.Json.Scripts).Select(f => new KeyValuePair<string, byte[]>(f.Substring(folder.TrimEnd('\\', '/').Length + 1), File.ReadAllBytes(f))).ToList();
                if (files.Count == 0) throw new Exception("mod.json lists no scripts that exist.");
                m.Hash = ModSource.Hash(files, m.Json.EntryPoint);
                LoadedMod old; lock (gate) old = mods.FirstOrDefault(x => x.Id == id);
                if (old != null && old.Hash == m.Hash && !force) return true;

                if (PluginHost.IsRunning(m.Json.Name))
                    m.Error = "Already running as a plugin, so this copy isn't needed.";
                else
                {
                    var sw = Stopwatch.StartNew();
                    string asmName = "PPML_" + new string(id.Where(ch => ch < 128 && char.IsLetterOrDigit(ch)).ToArray()) + "_" + m.Hash.Substring(0, 10) + (force ? "_" + DateTime.UtcNow.Ticks.ToString("x") : "");
                    string err;
                    m.Dll = compiler.Compile(asmName, files, out err);
                    m.Error = m.Dll == null ? err : null;
                    if (m.Dll != null) m.Findings = Scanner.Scan(m.Dll);
                    Info((m.Error != null ? "Could not compile " : "Compiled ") + m.Name + " (" + sw.ElapsedMilliseconds + " ms)" + (m.Error != null ? ":\n" + m.Error : m.Findings.Count > 0 ? ", blocked by the safety check: it " + string.Join("; it ", m.Findings.ToArray()) : ""));
                }
            }
            catch (Exception e)
            {
                if (m.Json == null) m.Json = new ModJson { Name = id, Author = "unknown", Description = "", ModVersion = "", GameVersion = "", EntryPoint = "", Tags = new string[0], Scripts = new string[0] };
                m.Error = e.Message;
                Fail(id + ": " + e.Message);
            }
            m.Meta = new ModMetaData
            {
                Name = m.Name, Author = m.Json.Author, Description = m.Json.Description, ModVersion = m.Json.ModVersion, GameVersion = m.Json.GameVersion,
                ThumbnailPath = m.Json.ThumbnailPath, EntryPoint = m.Json.EntryPoint, Tags = m.Json.Tags, Scripts = m.Json.Scripts,
                MetaLocation = folder, MetaPath = file, UGCIdentity = m.Json.UGCIdentity, CreatorUGCIdentity = m.Json.CreatorUGCIdentity
            };
            m.GameMod = new Mod(m, this, source, new FileInfo(file));
            SyncMeta(m);
            lock (gate) { int i = mods.FindIndex(x => x.Id == id); if (i >= 0) mods[i] = m; else mods.Add(m); }
            listDirty = true;
            return true;
        }

        public void ReloadAll() { foreach (var m in All) Reload(m.GameMod); }

        // --------------------------------------------------------------
        //  Running mods
        // --------------------------------------------------------------
        static readonly FieldInfo metaValid = AccessTools.Field(typeof(ModAPI), "metaDataIsValid"), metaField = AccessTools.Field(typeof(ModAPI), "metadata");
        static readonly Type manager = AccessTools.TypeByName("ModificationManager");
        static readonly IDictionary modifications = (IDictionary)AccessTools.Field(manager, "Modifications").GetValue(null);
        static readonly IList backgroundScripts = (IList)AccessTools.Field(manager, "BackgroundScripts").GetValue(null);
        static readonly MethodInfo clearEvents = AccessTools.Method(typeof(ModAPI), "ClearEvents");

        public struct Scope { public bool Valid; public object Meta; }
        // ModAPI only answers while it knows which mod is asking
        public static Scope Enter(ModMetaData meta)
        {
            var s = new Scope { Valid = (bool)metaValid.GetValue(null), Meta = metaField.GetValue(null) };
            metaField.SetValue(null, meta); metaValid.SetValue(null, true);
            return s;
        }
        public static void Exit(Scope s) { metaField.SetValue(null, s.Meta); metaValid.SetValue(null, s.Valid); }
        public static bool InScope { get { return (bool)metaValid.GetValue(null); } }

        public void Run(LoadedMod m, string what, Action body)
        {
            var s = Enter(m.Meta);
            try { body(); }
            catch (Exception e)
            {
                if (e is TargetInvocationException && e.InnerException != null) e = e.InnerException;
                m.RuntimeError = what + ": " + e.Message;
                Fail(m.Name + " crashed in " + what + ": " + e);
            }
            finally { Exit(s); }
        }

        bool Prepare(LoadedMod m)
        {
            if (m.Entry != null) return true;
            try
            {
                m.Assembly = Assembly.Load(m.Dll);     // the same bytes the safety check read
                m.Entry = m.Assembly.GetType(m.Json.EntryPoint);
                if (m.Entry == null) throw new Exception("mod.json says the entry point is \"" + m.Json.EntryPoint + "\", but no class has that name.");
                return true;
            }
            catch (Exception e) { m.Error = e.Message; Fail(m.Name + ": " + e.Message); SyncMeta(m); listDirty = true; return false; }
        }

        static MethodInfo Hook(LoadedMod m, string name)
        {
            return m.Entry.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, Type.EmptyTypes, null);
        }

        readonly Dictionary<SpawnableAsset, KeyValuePair<LoadedMod, SpawnableModification>> assetMods = new Dictionary<SpawnableAsset, KeyValuePair<LoadedMod, SpawnableModification>>();

        // called while the spawn menu of a new map is being filled
        public void OnCatalogPopulated(CatalogBehaviour catalog)
        {
            clearEvents.Invoke(null, null);
            modifications.Clear(); backgroundScripts.Clear(); assetMods.Clear();
            int count = 0;
            foreach (var m in All)
            {
                if (StateOf(m) != ModState.On || !Prepare(m)) continue;
                m.RuntimeError = null;
                var load = Hook(m, "OnLoad"); var main = Hook(m, "Main");
                if (!m.OnLoadDone) { m.OnLoadDone = true; if (load != null) Run(m, "OnLoad", () => load.Invoke(null, null)); }
                if (main != null) Run(m, "Main", () => main.Invoke(null, null));
                count++;
            }
            int items = 0;
            foreach (DictionaryEntry e in modifications)
            {
                var m = Find((ModMetaData)e.Value);
                if (m == null) continue;
                try { AddItem(catalog, m, (SpawnableModification)e.Key); items++; }
                catch (Exception ex) { m.RuntimeError = "Adding an item: " + ex.Message; Fail(m.Name + ": " + ex.Message); }
            }
            foreach (Type t in backgroundScripts)
            {
                var m = Find(t.Assembly); if (m == null) continue;
                Run(m, t.Name, () => new GameObject(m.Name + " / " + t.Name).AddComponent(t));
            }
            MapHasRun = true;
            Info("Map started with " + count + " mod(s) and " + items + " modded item(s).");
        }

        void AddItem(CatalogBehaviour catalog, LoadedMod m, SpawnableModification mod)
        {
            var original = mod.OriginalItem;
            if (!original) throw new Exception("\"" + mod.NameOverride + "\" is based on an item this game version doesn't have.");
            if (string.IsNullOrEmpty(mod.NameOverride)) throw new Exception("An item has no NameOverride.");
            var t = Traverse.Create(catalog);
            var byName = t.Field("spawnableByName").GetValue<Dictionary<string, SpawnableAsset>>();
            if (byName.ContainsKey(mod.NameOverride)) throw new Exception("Something called \"" + mod.NameOverride + "\" is already in the spawn menu.");
            var a = ScriptableObject.CreateInstance<SpawnableAsset>();
            a.name = mod.NameOverride;
            a.Description = mod.DescriptionOverride ?? original.Description;
            a.Category = mod.CategoryOverride ? mod.CategoryOverride : original.Category;
            a.ViewSprite = mod.ThumbnailOverride ? mod.ThumbnailOverride : original.ViewSprite;
            a.DragSprite = original.DragSprite;
            a.NameToOrderBy = mod.NameToOrderByOverride ?? "";
            a.Prefab = original.Prefab;
            a.VisibleInCatalog = true;
            a.InstantiateOverride = mod.InstantiateOverride ?? original.InstantiateOverride;
            Traverse.Create(a).Field("RelevantModMetadata").SetValue(m);
            byName[a.name] = a;
            t.Field("spawnableSet").GetValue<HashSet<SpawnableAsset>>().Add(a);
            t.Field("spawnableByMod").GetValue<Dictionary<SpawnableAsset, IModInfo>>()[a] = m;
            assetMods[a] = new KeyValuePair<LoadedMod, SpawnableModification>(m, mod);
        }

        static readonly FieldInfo removeExtras = AccessTools.Field(typeof(CatalogBehaviour), "ShouldRemoveToRemoveWhenModded");
        public void AfterSpawn(SpawnableAsset asset, GameObject instance)
        {
            KeyValuePair<LoadedMod, SpawnableModification> p;
            if (!asset || !instance || !assetMods.TryGetValue(asset, out p)) return;
            removeExtras.SetValue(null, true);
            if (p.Value.BeforeSpawn != null) Run(p.Key, "BeforeSpawn of " + asset.name, () => p.Value.BeforeSpawn(instance));
            if (p.Value.AfterSpawn != null) Run(p.Key, "AfterSpawn of " + asset.name, () => p.Value.AfterSpawn(instance));
            if ((bool)removeExtras.GetValue(null) && instance)
                foreach (var r in instance.GetComponentsInChildren<RemoveWhenModded>()) UnityEngine.Object.Destroy(r.gameObject);
        }

        // Finds which mod is calling ModAPI, for calls made outside Main/AfterSpawn (collisions, Update...)
        public LoadedMod CallingMod()
        {
            var frames = new StackTrace(2, false).GetFrames();
            if (frames == null) return null;
            foreach (var f in frames)
            {
                var me = f.GetMethod(); if (me == null || me.DeclaringType == null) continue;
                var m = Find(me.DeclaringType.Assembly); if (m != null) return m;
            }
            return null;
        }

        public Sprite Thumbnail(LoadedMod m)
        {
            if (m.ThumbTried) return m.Thumb;
            m.ThumbTried = true;
            try
            {
                if (string.IsNullOrEmpty(m.Json.ThumbnailPath)) return null;
                string root = Path.GetFullPath(m.Folder) + Path.DirectorySeparatorChar, p = Path.GetFullPath(Path.Combine(root, m.Json.ThumbnailPath));
                if (p.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(p)) m.Thumb = Utils.LoadSprite(p, FilterMode.Bilinear, 100f, false);
            }
            catch (Exception e) { Fail(m.Name + " thumbnail: " + e.Message); }
            return m.Thumb;
        }

        public static string ExplainBlocked(LoadedMod m)
        {
            return "\"" + m.Name + "\" was blocked because it:\n- " + string.Join("\n- ", m.Findings.ToArray()) +
                   "\n\nMods run with full access to your PC. Only trust it if you wrote it or read its code. If the code changes later you'll be asked again.";
        }

        public void AskTrust(LoadedMod m, Action after)
        {
            DialogBoxManager.Dialog(ExplainBlocked(m),
                new DialogButton("Trust this version", true, new UnityEngine.Events.UnityAction[] { () => { Trust(m); if (after != null) after(); } }),
                new DialogButton("Keep blocked", true, new UnityEngine.Events.UnityAction[0])).SetWidth(900f);
        }

        // --------------------------------------------------------------
        //  IModLoader
        // --------------------------------------------------------------
        public IEnumerable<Mod> GetMods() { return All.Select(x => x.GameMod).ToArray(); }
        public bool HasModWithId(string id) { return All.Any(x => x.Identifier == id); }
        public bool TryGetModById(string id, out Mod mod) { var m = All.FirstOrDefault(x => x.Identifier == id); mod = m == null ? null : m.GameMod; return m != null; }
        public Sprite GetThumbnail(Mod mod) { var m = Find(mod); return m == null ? null : Thumbnail(m); }
        public void Reload(Mod mod) { var m = Find(mod); if (m != null) { LastMessage = "Recompiling " + m.Name + "..."; Task.Run(() => LoadFolder(m.GameMod.Source, m.Folder, true)); } }
        public void Unload(Mod mod) { var m = Find(mod); if (m != null) { lock (gate) mods.Remove(m); listDirty = true; } }
        public void Enable(Mod mod) { var m = Find(mod); if (m == null) return; if (StateOf(m) == ModState.Blocked) AskTrust(m, () => listDirty = true); else SetEnabled(m, true); }
        public void Disable(Mod mod) { var m = Find(mod); if (m != null) SetEnabled(m, false); }
        public bool IsEnabled(Mod mod) { var m = Find(mod); return m != null && StateOf(m) == ModState.On; }
        public void OnLoadMap(Map map) { }
        public void Dispose()
        {
            foreach (var m in All) if (m.OnLoadDone && m.Entry != null) { var u = Hook(m, "OnUnload"); if (u != null) Run(m, "OnUnload", () => u.Invoke(null, null)); }
        }

        public void OnCreateModEntryUi(Mod mod, ModEntryUiBehaviour ui)
        {
            var m = Find(mod); if (m == null) return;
            var st = StateOf(m);
            if (st == ModState.Error) { ui.StatusText.text = "ERROR"; ui.StatusText.color = Color.red; ui.AddButton("Show error", () => DialogBoxManager.Notification(m.Error)); }
            else if (st == ModState.Blocked) { ui.StatusText.text = "BLOCKED"; ui.StatusText.color = Color.yellow; }
            else if (st == ModState.Changed) { ui.StatusText.text = "CODE CHANGED"; ui.StatusText.color = Color.yellow; }
            ui.AddButton("Recompile", () => Reload(mod));
        }

        static readonly MethodInfo raiseListChange = AccessTools.Method(typeof(ModLoader), "InvokeModListChange");
        public void OnUpdate()
        {
            if (!listDirty) return;
            listDirty = false;
            lock (gate) mods.RemoveAll(m => !Directory.Exists(m.Folder));
            try { ModLoaderRegistry.OnModLoaded.Invoke(); } catch (Exception e) { Fail("New mod list: " + e.Message); }
            try { raiseListChange.Invoke(null, raiseListChange.GetParameters().Length == 0 ? null : new object[raiseListChange.GetParameters().Length]); } catch (Exception e) { Fail("Old mod list: " + (e.InnerException ?? e).Message); }
        }
    }
}
