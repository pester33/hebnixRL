using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace PPModLoader
{
    // Puts back the steps that were removed from the game. Each patch is applied on its own, so if an
    // update moves something, only that feature stops and the log says which one.
    static class Patches
    {
        public static readonly List<string> Failed = new List<string>();
        static CSharpModLoader L { get { return CSharpModLoader.Instance; } }

        static HarmonyMethod H(string n) { return new HarmonyMethod(AccessTools.Method(typeof(Patches), n)); }

        public static void Apply(Harmony h)
        {
            Action<string, MethodBase, string, string, string> p = (what, target, pre, post, trans) =>
            {
                try
                {
                    if (target == null) throw new Exception("not found in this game version");
                    h.Patch(target, pre == null ? null : H(pre), post == null ? null : H(post), trans == null ? null : H(trans), null, null);
                }
                catch (Exception e) { Failed.Add(what); Log.Error("Patch failed, " + what + ": " + (e.InnerException ?? e).Message); }
            };
            var cat = typeof(CatalogBehaviour);
            p("starting mods", AccessTools.Method(cat, "Populate"), null, "Populated", null);
            p("spawning the right item", AccessTools.Method(cat, "PerformInstantiation"), "Instantiate", "Instantiated", null);
            p("spawning modded items", AccessTools.Method(cat, "Spawn", new[] { typeof(SpawnableAsset), typeof(bool) }), "SpawnItem", null, null);
            p("pasting modded items", AccessTools.Method(typeof(ObjectState), "CreateNew"), null, null, "PasteTranspiler");
            foreach (var n in new[] { "LoadSprite", "LoadTexture", "LoadSound", "RegisterInput" }) p("ModAPI." + n, AccessTools.Method(typeof(ModAPI), n), n, null, null);
            p("Mods screen list", AccessTools.Method(typeof(ModListBehaviour), "Generate"), "FillOldList", null, null);
            p("Mods screen switches", AccessTools.Method(typeof(ModLoader), "SetModActive"), "SetActive", null, null);
            p("Mods screen toggle", AccessTools.Method(typeof(ModEntryBehaviour), "ToggleMod"), "Toggle", null, null);
            p("Mods screen pictures", AccessTools.Method(typeof(ModLoader), "GetThumbnail"), "Thumb", null, null);
            p("Mods screen trust button", AccessTools.Method(typeof(ModEntryBehaviour), "TrustMod"), "TrustClick", null, null);
            p("Mods screen update button", AccessTools.Method(typeof(ModEntryBehaviour), "UpdateMod"), "UpdateClick", null, null);
            p("Mods screen recompile button", AccessTools.Method(typeof(ModEntryBehaviour), "ForceReload"), "RecompileClick", null, null);
            p("Mods screen upload button", AccessTools.Method(typeof(ModEntryBehaviour), "UpdateUi"), null, "HideUpload", null);
        }

        // ---- spawn menu ----
        static void Populated(CatalogBehaviour __instance)
        {
            try { L.OnCatalogPopulated(__instance); } catch (Exception e) { Log.Error("Starting mods: " + e); }
        }

        // The game ignores the item it is asked for and clones whatever is selected. Use the right one.
        static bool Instantiate(SpawnableAsset __0, Vector3 __1, float __3, ref GameObject __result)
        {
            if (__0 == null || __0.InstantiateOverride != null) return true;
            __result = UnityEngine.Object.Instantiate(__0.Prefab, __1, Quaternion.Euler(0f, 0f, __3));
            return false;
        }

        static bool spawning; static GameObject spawned;
        static readonly MethodInfo spawn = AccessTools.Method(typeof(CatalogBehaviour), "Spawn", new[] { typeof(SpawnableAsset), typeof(bool) });
        static void Instantiated(SpawnableAsset __0, GameObject __result)
        {
            if (spawning) spawned = __result; else L.AfterSpawn(__0, __result);   // from the menu: wait until it has been flipped
        }
        static bool SpawnItem(CatalogBehaviour __instance, SpawnableAsset __0, bool __1)
        {
            if (spawning) return true;      // our own call below
            spawning = true; spawned = null;
            GameObject go;
            try { spawn.Invoke(__instance, new object[] { __0, __1 }); }
            catch (TargetInvocationException e) { Debug.LogException(e.InnerException ?? e); return false; }
            finally { go = spawned; spawning = false; spawned = null; }
            L.AfterSpawn(__0, go);
            return false;
        }

        // Pasted things and contraptions: run AfterSpawn right after the clone, before the saved state is restored
        static IEnumerable<CodeInstruction> PasteTranspiler(IEnumerable<CodeInstruction> code)
        {
            int hits = 0;
            foreach (var c in code)
            {
                yield return c;
                var m = c.operand as MethodInfo;
                if (hits == 0 && m != null && m.Name == "Instantiate" && m.DeclaringType == typeof(UnityEngine.Object))
                {
                    hits++;
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(Patches), "Pasted"));
                }
            }
            if (hits == 0) throw new Exception("clone step not found");
        }
        static GameObject Pasted(GameObject go, ObjectState state)
        {
            try { L.AfterSpawn(CatalogBehaviour.Main.GetSpawnable(state.SpawnableAssetName), go); } catch (Exception e) { Log.Error("Paste: " + e); }
            return go;
        }

        // ---- ModAPI ----
        // Outside Main/AfterSpawn the game refuses these calls. Work out which mod is asking and answer for it.
        static bool AsCaller(Action again)
        {
            if (CSharpModLoader.InScope) return true;
            var m = L.CallingMod();
            if (m == null) return true;
            var s = CSharpModLoader.Enter(m.Meta);
            try { again(); } finally { CSharpModLoader.Exit(s); }
            return false;
        }
        static bool LoadSprite(string __0, float __1, bool __2, ref Sprite __result)
        {
            Sprite r = null; bool run = AsCaller(() => r = ModAPI.LoadSprite(__0, __1, __2)); if (!run) __result = r; return run;
        }
        static bool LoadTexture(string __0, bool __1, ref Texture2D __result)
        {
            Texture2D r = null; bool run = AsCaller(() => r = ModAPI.LoadTexture(__0, __1)); if (!run) __result = r; return run;
        }
        static bool LoadSound(string __0, ref AudioClip __result)
        {
            AudioClip r = null; bool run = AsCaller(() => r = ModAPI.LoadSound(__0)); if (!run) __result = r; return run;
        }
        static bool RegisterInput(string __0, string __1, KeyCode __2) { return AsCaller(() => ModAPI.RegisterInput(__0, __1, __2)); }

        // ---- the Mods screen ----
        static readonly FieldInfo oldList = AccessTools.Field(typeof(ModLoader), "LoadedMods");
        static bool logged;
        static void FillOldList(ModListBehaviour __instance)
        {
            var list = (List<ModMetaData>)oldList.GetValue(null);
            list.Clear();
            var fresh = Resources.FindObjectsOfTypeAll<ModListUiBehaviour>().Any(u => u.gameObject.scene.IsValid() && u.isActiveAndEnabled && u.Container && u.Container.gameObject.activeInHierarchy);
            if (!logged) { logged = true; Log.Info("Mods screen: using the " + (fresh ? "new" : "old") + " list."); }
            if (!fresh) foreach (var m in L.All) { L.SyncMeta(m); list.Add(m.Meta); }
        }
        static bool SetActive(ModMetaData __0, bool __1) { var m = L.Find(__0); if (m != null) L.SetEnabled(m, __1); return false; }
        static bool Toggle(ModEntryBehaviour __instance)
        {
            var m = L.Find(__instance.ModMeta); if (m != null) L.SetEnabled(m, L.StateOf(m) != ModState.On);
            __instance.UpdateUi(); return false;
        }
        static bool Thumb(ModMetaData __0, ref Sprite __result) { var m = L.Find(__0); __result = m == null ? null : L.Thumbnail(m); return false; }
        static bool TrustClick(ModEntryBehaviour __instance)
        {
            var m = L.Find(__instance.ModMeta); if (m != null) L.AskTrust(m, () => { if (__instance) __instance.UpdateUi(); });
            return false;
        }
        static bool UpdateClick(ModEntryBehaviour __instance) { var m = L.Find(__instance.ModMeta); if (m != null) L.SetEnabled(m, true); __instance.UpdateUi(); return false; }
        static bool RecompileClick(ModEntryBehaviour __instance) { var m = L.Find(__instance.ModMeta); if (m != null) L.Reload(m.GameMod); return false; }
        static void HideUpload(ModEntryBehaviour __instance) { if (__instance.UploadButton) __instance.UploadButton.SetActive(false); }
    }
}
