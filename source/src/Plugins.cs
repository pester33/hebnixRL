using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Mono.Cecil;
using UnityEngine;

namespace PPModLoader
{
    // Plugins are ready-made DLLs in PPModLoader/plugins, for mods that need more than ModAPI allows.
    // They can do anything a program can, so each one stays off until the player allows that exact file.
    [AttributeUsage(AttributeTargets.Class)]
    public class PPPluginAttribute : Attribute
    {
        public string Id, Name, Version;
        public PPPluginAttribute(string id, string name, string version) { Id = id; Name = name; Version = version; }
    }

    public abstract class PPPlugin : MonoBehaviour
    {
        public Settings Settings { get { return PluginHost.All.First(p => p.Assembly == GetType().Assembly).Settings; } }
    }

    public class LoadedPlugin
    {
        public string Id, Name, Version = "", File, TypeName, Hash, Error;
        public byte[] Dll;
        public Assembly Assembly;
        public Settings Settings;
        public bool Running;
    }

    public static class PluginHost
    {
        static string settingsDir;
        static StateStore store;
        static readonly List<LoadedPlugin> all = new List<LoadedPlugin>();
        public static LoadedPlugin[] All { get { return all.ToArray(); } }

        public static void Init(string folder, string settings, StateStore s)
        {
            settingsDir = settings; store = s; all.Clear();
            foreach (var f in Directory.GetFiles(folder, "*.dll", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                try { var p = Read(f); if (p != null) { if (all.Any(x => x.Id == p.Id)) p.Error = "Another copy of this plugin is already in the folder."; all.Add(p); } }
                catch (Exception e) { all.Add(new LoadedPlugin { Id = f, Name = Path.GetFileName(f), File = f, Hash = "", Error = "This DLL can't be read: " + e.Message }); }
            }
        }

        // looks at the file without running anything from it
        static LoadedPlugin Read(string file)
        {
            var p = new LoadedPlugin { File = file, Dll = System.IO.File.ReadAllBytes(file) };
            using (var sha = SHA256.Create()) p.Hash = BitConverter.ToString(sha.ComputeHash(p.Dll)).Replace("-", "").ToLowerInvariant();
            using (var m = ModuleDefinition.ReadModule(new MemoryStream(p.Dll)))
                foreach (var t in m.Types)
                    foreach (var a in t.CustomAttributes)
                    {
                        string n = a.AttributeType.FullName;
                        if (n != "PPModLoader.PPPluginAttribute" && n != "BepInEx.BepInPlugin") continue;
                        p.Id = (string)a.ConstructorArguments[0].Value; p.Name = (string)a.ConstructorArguments[1].Value; p.Version = (string)a.ConstructorArguments[2].Value; p.TypeName = t.FullName;
                        if (n == "BepInEx.BepInPlugin") p.Error = "This is a BepInEx plugin. Ask its maker for a PPModLoader version.";
                        return p;
                    }
            return null; // just a library
        }

        static ModChoice Choice(LoadedPlugin p) { return store.Get("plugin:" + p.Id); }
        public static bool Allowed(LoadedPlugin p) { var c = Choice(p); return p.Error == null && c.Enabled && c.TrustedHash == p.Hash; }
        public static bool WasChanged(LoadedPlugin p) { var c = Choice(p); return p.Error == null && c.Enabled && c.TrustedHash != p.Hash; }
        public static bool IsRunning(string name) { return all.Any(p => p.Running && p.Name == name); }

        public static void Set(LoadedPlugin p, bool on)
        {
            var c = Choice(p); c.Enabled = on; c.TrustedHash = on ? p.Hash : "";
            try { store.Save(); } catch (Exception e) { Log.Error("Could not save mod choices: " + e.Message); }
            if (on) StartPlugin(p);
        }

        public static void StartAll() { foreach (var p in all) if (Allowed(p)) StartPlugin(p); }

        public static GameObject NewObject(string name)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            return go;
        }

        static void StartPlugin(LoadedPlugin p)
        {
            if (p.Running) return;
            try
            {
                p.Assembly = Assembly.Load(p.Dll); // the same bytes that were allowed
                p.Settings = new Settings(Path.Combine(settingsDir, string.Join("_", p.Id.Split(Path.GetInvalidFileNameChars())) + ".cfg"));
                NewObject(p.Name).AddComponent(p.Assembly.GetType(p.TypeName, true));
                p.Running = true;
                Log.Info("Plugin started: " + p.Name + " " + p.Version);
            }
            catch (Exception e) { p.Error = "Could not start: " + e.Message; Log.Error(p.Name + ": " + e); }
        }
    }
}
