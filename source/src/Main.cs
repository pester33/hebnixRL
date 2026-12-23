using System;
using System.IO;
using HarmonyLib;
using UnityEngine;

namespace PPModLoader
{
    public static class Log
    {
        public static Action<string> Out = s => { };
        public static void Info(string s) { Out(s); }
        public static void Error(string s) { Out("ERROR " + s); }
    }

    public static class Main
    {
        public const string Version = "2.0.2";
        public static float UiScale = 1f;       // plugins can make our windows bigger, for small screens
        static LoaderWindow window;
        public static void ToggleWindow() { if (window) window.Toggle(); }
        internal static Setting<KeyCode> WindowKey;
        internal static Setting<bool> KeepOnAfterEdit;
        static int crashes; static readonly System.Collections.Generic.HashSet<string> seen = new System.Collections.Generic.HashSet<string>();

        // called by PPModLoader.Start.dll on Unity's main thread
        public static void Run(string root, string core, string managed, Action<string> log)
        {
            Log.Out = log;
            string settings = Path.Combine(root, "settings"), plugins = Path.Combine(root, "plugins");
            Directory.CreateDirectory(settings); Directory.CreateDirectory(plugins);
            var s = new Settings(Path.Combine(settings, "PPModLoader.cfg"));
            WindowKey = s.Bind("General", "WindowKey", KeyCode.F7, "Opens the PPModLoader window");
            KeepOnAfterEdit = s.Bind("General", "KeepModsOnAfterEdit", false,
                "For making your own mods: a mod stays on after its code changes. Leave this off if you use other people's mods. Code that fails the safety check still needs trusting.");

            Application.logMessageReceived += (text, stack, type) => { if (type == LogType.Exception && seen.Add(stack) && crashes++ < 100) Log.Error("In game (shown once): " + text + "\n" + stack); };

            var store = new StateStore(Path.Combine(settings, "mods.json"));
            PluginHost.Init(plugins, settings, store);
            var loader = new CSharpModLoader(Path.Combine(core, "mcs.exe"), Path.Combine(core, "PPModLoader.dll"), managed, store, Path.Combine(root, "cache"));
            CSharpModLoader.Instance = loader;
            ModLoaderRegistry.AddLoader(loader);
            Patches.Apply(new Harmony("pester.ppmodloader"));
            window = PluginHost.NewObject("PPModLoader").AddComponent<LoaderWindow>();
            PluginHost.StartAll();
            Log.Info("PPModLoader " + Version + " ready. " + WindowKey.Value + " opens the window.");
        }
    }
}
