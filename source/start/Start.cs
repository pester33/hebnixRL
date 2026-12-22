using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;

// winhttp.dll (Unity Doorstop) calls Doorstop.Entrypoint.Start before Unity has started.
namespace Doorstop
{
    public static class Entrypoint
    {
        public static void Start() { PPModLoader.Boot.Begin(); }
    }
}

namespace PPModLoader
{
    public static class Boot
    {
        public static string Core, Root, Managed;
        static bool ready;

        public static void Begin()
        {
            try
            {
                Core = Path.GetDirectoryName(Path.GetFullPath(Environment.GetEnvironmentVariable("DOORSTOP_INVOKE_DLL_PATH") ?? typeof(Boot).Assembly.Location));
                Root = Path.GetDirectoryName(Core);
                try { File.WriteAllText(Path.Combine(Root, "log.txt"), ""); } catch { }
                string exe = Environment.GetEnvironmentVariable("DOORSTOP_PROCESS_PATH") ?? "";
                Managed = Environment.GetEnvironmentVariable("DOORSTOP_MANAGED_FOLDER_DIR");
                if (string.IsNullOrEmpty(Managed) || !Directory.Exists(Managed))
                    Managed = Path.Combine(Path.Combine(Path.GetDirectoryName(exe), Path.GetFileNameWithoutExtension(exe) + "_Data"), "Managed");
                Write("Starting. Game files: " + Managed);
                AppDomain.CurrentDomain.AssemblyResolve += Resolve;
                HookUnity(); // its own method, so Cecil is only looked for once Resolve is in place
                Write("Waiting for Unity.");
            }
            catch (Exception e) { Write("PPModLoader could not start, so the game runs without mods. " + e); }
        }

        static Assembly Resolve(object sender, ResolveEventArgs a)
        {
            string name = new AssemblyName(a.Name).Name;
            var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == name);
            if (loaded != null) return loaded;
            string file = Path.Combine(Core, name + ".dll");
            return File.Exists(file) ? Assembly.LoadFrom(file) : null;
        }

        // Unity only lets mods in once it is running. So the copy of UnityEngine.CoreModule in memory gets one extra
        // line: the first time the game uses Application, it calls UnityReady. The file on disk isn't changed.
        static void HookUnity()
        {
            var resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory(Managed);
            using (var asm = AssemblyDefinition.ReadAssembly(Path.Combine(Managed, "UnityEngine.CoreModule.dll"), new ReaderParameters { AssemblyResolver = resolver }))
            using (var ms = new MemoryStream())
            {
                var m = asm.MainModule;
                var app = m.GetType("UnityEngine.Application");
                var cctor = app.Methods.FirstOrDefault(x => x.IsConstructor && x.IsStatic);
                if (cctor == null)
                {
                    cctor = new MethodDefinition(".cctor", Mono.Cecil.MethodAttributes.Static | Mono.Cecil.MethodAttributes.Private | Mono.Cecil.MethodAttributes.HideBySig | Mono.Cecil.MethodAttributes.SpecialName | Mono.Cecil.MethodAttributes.RTSpecialName, m.TypeSystem.Void);
                    cctor.Body.GetILProcessor().Emit(OpCodes.Ret);
                    app.Methods.Add(cctor);
                }
                var il = cctor.Body.GetILProcessor();
                il.InsertBefore(cctor.Body.Instructions[0], il.Create(OpCodes.Call, m.ImportReference(typeof(Boot).GetMethod("UnityReady"))));
                asm.Write(ms);
                Assembly.Load(ms.ToArray());
            }
        }

        public static void UnityReady()
        {
            if (ready) return;
            ready = true;
            try { Launch(); }
            catch (Exception e) { Write("PPModLoader could not start. " + e); }
        }

        static void Launch()
        {
            var main = Assembly.LoadFrom(Path.Combine(Core, "PPModLoader.dll")).GetType("PPModLoader.Main", true);
            main.GetMethod("Run").Invoke(null, new object[] { Root, Core, Managed, new Action<string>(Write) });
        }

        static readonly object gate = new object();
        public static void Write(string s)
        {
            try { lock (gate) File.AppendAllText(Path.Combine(Root, "log.txt"), "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + s + Environment.NewLine); }
            catch { }
        }
    }
}
