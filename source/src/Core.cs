using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Mono.Cecil;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace PPModLoader
{
    // ------------------------------------------------------------------
    //  mod.json
    // ------------------------------------------------------------------
    public class ModJson
    {
        public string Name, Author, Description, ModVersion, GameVersion, ThumbnailPath, EntryPoint;
        public string UGCIdentity, CreatorUGCIdentity;
        public string[] Tags, Scripts;

        public static ModJson Read(string file)
        {
            var o = JObject.Parse(File.ReadAllText(file));
            Func<string, string> s = k => { var t = o.GetValue(k, StringComparison.OrdinalIgnoreCase); return t == null || t.Type == JTokenType.Null ? null : t.ToString(); };
            Func<string, string[]> a = k => { var t = o.GetValue(k, StringComparison.OrdinalIgnoreCase) as JArray; return t == null ? new string[0] : t.Select(x => x.ToString()).ToArray(); };
            return new ModJson
            {
                Name = s("Name"), Author = s("Author") ?? "unknown", Description = s("Description") ?? "", ModVersion = s("ModVersion") ?? "1.0",
                GameVersion = s("GameVersion") ?? "", ThumbnailPath = s("ThumbnailPath"), EntryPoint = s("EntryPoint") ?? "Mod.Mod",
                UGCIdentity = s("UGCIdentity"), CreatorUGCIdentity = s("CreatorUGCIdentity"), Tags = a("Tags"), Scripts = a("Scripts")
            };
        }
    }

    // ------------------------------------------------------------------
    //  What the player has switched on. A choice only counts for the exact
    //  code that was there when it was made.
    // ------------------------------------------------------------------
    public class ModChoice { public bool Enabled; public string EnabledHash = ""; public string TrustedHash = ""; }

    public class StateStore
    {
        readonly string path;
        readonly object gate = new object();
        Dictionary<string, ModChoice> data = new Dictionary<string, ModChoice>();
        public StateStore(string file)
        {
            path = file;
            try { if (File.Exists(path)) data = JsonConvert.DeserializeObject<Dictionary<string, ModChoice>>(File.ReadAllText(path)) ?? data; }
            catch { }
        }
        public ModChoice Get(string id)
        {
            lock (gate) { ModChoice c; if (!data.TryGetValue(id, out c) || c == null) data[id] = c = new ModChoice(); return c; }
        }
        public void Save()
        {
            lock (gate) { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllText(path, JsonConvert.SerializeObject(data, Formatting.Indented)); }
        }
    }

    // ------------------------------------------------------------------
    //  Source files
    // ------------------------------------------------------------------
    public static class ModSource
    {
        // Every script must be a .cs file inside the mod's own folder.
        public static List<string> Resolve(string folder, string[] scripts)
        {
            string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var list = new List<string>();
            foreach (var s in scripts)
            {
                string rel = s.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
                if (rel.IndexOf('*') >= 0)
                {
                    string sub = Path.GetDirectoryName(rel) ?? "";
                    string dir = Path.GetFullPath(Path.Combine(root, sub));
                    if (!(dir + Path.DirectorySeparatorChar).StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new Exception("Script path leaves the mod folder: " + s);
                    if (Directory.Exists(dir)) list.AddRange(Directory.GetFiles(dir, "*.cs", rel.Contains("**") ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly).OrderBy(x => x, StringComparer.Ordinal));
                    continue;
                }
                string full = Path.GetFullPath(Path.Combine(root, rel));
                if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new Exception("Script path leaves the mod folder: " + s);
                if (!full.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) throw new Exception("Only .cs scripts are allowed: " + s);
                if (!File.Exists(full)) throw new Exception("Script not found: " + s);
                list.Add(full);
            }
            return list.Distinct().ToList();
        }

        public static string Hash(IEnumerable<KeyValuePair<string, byte[]>> files, string entryPoint)
        {
            using (var sha = SHA256.Create())
            using (var ms = new MemoryStream())
            {
                Action<byte[]> put = b => { var len = BitConverter.GetBytes(b.Length); ms.Write(len, 0, 4); ms.Write(b, 0, b.Length); };
                put(Encoding.UTF8.GetBytes(entryPoint ?? ""));
                foreach (var f in files) { put(Encoding.UTF8.GetBytes(f.Key)); put(f.Value); }
                return BitConverter.ToString(sha.ComputeHash(ms.ToArray())).Replace("-", "").ToLowerInvariant();
            }
        }
    }

    // ------------------------------------------------------------------
    //  Compiler (Mono's C# compiler, run inside the game)
    // ------------------------------------------------------------------
    public class ModCompiler
    {
        readonly string compilerExe, tempDir;
        readonly string[] references;
        MethodInfo invoke, reset;
        static readonly object gate = new object();

        public ModCompiler(string compilerExe, string tempDir, IEnumerable<string> references)
        {
            this.compilerExe = compilerExe; this.tempDir = tempDir; this.references = references.ToArray();
        }

        public static IEnumerable<string> GameReferences(string managedDir)
        {
            return Directory.GetFiles(managedDir, "*.dll").OrderBy(f => f, StringComparer.Ordinal);
        }

        // files: display name -> contents that were hashed. Those exact bytes get compiled.
        public byte[] Compile(string assemblyName, List<KeyValuePair<string, byte[]>> files, out string errors)
        {
            byte[] result = null; string err = null; Exception crash = null;
            var th = new Thread(() => { try { lock (gate) result = Run(assemblyName, files, out err); } catch (Exception e) { crash = e; } }, 16 * 1024 * 1024);
            th.IsBackground = true;
            th.Start(); th.Join();
            if (crash != null) { errors = "The compiler crashed: " + (crash.InnerException ?? crash).Message; return null; }
            errors = err;
            return result;
        }

        byte[] Run(string assemblyName, List<KeyValuePair<string, byte[]>> files, out string errors)
        {
            if (invoke == null)
            {
                var t = Assembly.LoadFrom(compilerExe).GetType("Mono.CSharp.CompilerCallableEntryPoint", true);
                invoke = t.GetMethod("InvokeCompiler"); reset = t.GetMethod("Reset", Type.EmptyTypes);
            }
            string work = Path.Combine(tempDir, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                var names = new Dictionary<string, string>();
                var args = new List<string> { "-target:library", "-noconfig", "-nostdlib", "-debug-", "-optimize+", "-langversion:latest", "-warn:0", "-out:" + Path.Combine(work, assemblyName + ".dll") };
                foreach (var r in references) args.Add("-r:" + r);
                for (int i = 0; i < files.Count; i++)
                {
                    string p = Path.Combine(work, "src" + i + ".cs");
                    File.WriteAllBytes(p, files[i].Value);
                    names[p] = files[i].Key; args.Add(p);
                }
                var output = new StringWriter();
                bool ok = (bool)invoke.Invoke(null, new object[] { args.ToArray(), output });
                if (reset != null) reset.Invoke(null, null);
                string dll = Path.Combine(work, assemblyName + ".dll");
                if (ok && File.Exists(dll)) { errors = null; return File.ReadAllBytes(dll); }
                var lines = output.ToString().Split('\n').Select(l => l.Trim()).Where(l => l.Contains("error")).ToList();
                for (int i = 0; i < lines.Count; i++) foreach (var n in names) lines[i] = lines[i].Replace(n.Key, n.Value);
                errors = lines.Count == 0 ? "Compile failed: " + output : string.Join("\n", lines.Take(12).ToArray());
                return null;
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }
    }

    // ------------------------------------------------------------------
    //  Safety check. Works as an allowlist: whatever isn't known to be
    //  harmless is reported, and the mod stays off until the player
    //  trusts that exact version.
    // ------------------------------------------------------------------
    public static class Scanner
    {
        static readonly HashSet<string> SafeSystemTypes = new HashSet<string>(("Object String Int32 UInt32 Int64 UInt64 Int16 UInt16 Byte SByte Boolean Char Single Double Decimal Void IntPtr UIntPtr Enum ValueType Array Nullable`1 " +
            "Math MathF Random DateTime DateTimeOffset DateTimeKind DayOfWeek TimeSpan Guid Convert BitConverter Tuple Version Lazy`1 WeakReference WeakReference`1 Buffer StringComparer StringComparison StringSplitOptions MidpointRounding TypeCode " +
            "Exception ApplicationException ArgumentException ArgumentNullException ArgumentOutOfRangeException InvalidOperationException NotSupportedException NotImplementedException NullReferenceException IndexOutOfRangeException DivideByZeroException FormatException OverflowException ArithmeticException InvalidCastException TimeoutException SystemException AggregateException ObjectDisposedException OperationCanceledException " +
            "EventArgs EventHandler EventHandler`1 AsyncCallback IAsyncResult IDisposable ICloneable IComparable IComparable`1 IEquatable`1 IFormattable IFormatProvider IConvertible Attribute AttributeUsageAttribute AttributeTargets FlagsAttribute ObsoleteAttribute SerializableAttribute NonSerializedAttribute ParamArrayAttribute ThreadStaticAttribute CLSCompliantAttribute " +
            "RuntimeTypeHandle RuntimeFieldHandle RuntimeMethodHandle Console Uri IProgress`1 Progress`1 Index Range HashCode ArraySegment`1 IObservable`1 IObserver`1 GC").Split(' '));

        static readonly HashSet<string> SafeTypeMembers = new HashSet<string>("get_Name get_FullName get_Namespace GetTypeFromHandle op_Equality op_Inequality Equals GetHashCode ToString IsAssignableFrom IsSubclassOf IsInstanceOfType get_BaseType get_IsEnum get_IsClass get_IsArray get_IsValueType get_IsGenericType GetElementType GetTypeCode EmptyTypes".Split(' '));
        static readonly HashSet<string> SafeDelegateMembers = new HashSet<string>("Combine Remove op_Equality op_Inequality Equals GetHashCode Invoke BeginInvoke EndInvoke GetInvocationList .ctor".Split(' '));

        // the game's own classes that write files, use the internet, start programs or publish to Steam
        static readonly HashSet<string> RiskyGameTypes = new HashSet<string>(("ContraptionFolderSource ContraptionOutlineSerialiser ContraptionSerialiser DeleteContraptionButtonBehaviour DiscordLinkButtonBehaviour DiskLogger DoNotReuploadSign ExportGameDebugInfoBehaviour ItemPersistence " +
            "ModCompilerPipes ModCompilerSockets CompilerServerBehaviour CompilerClient IModCompiler ModCompilerCoroutine ModFolderSource ModHasher ModLoader ModLoaderRegistry ModSteamSource ModWorkshopManager ModificationManager ModEntryBehaviour ModEntryUiBehaviour ModListBehaviour ModListUiBehaviour ModLoadStep IModLoader IModSource EmptyModLoader " +
            "MonoBehaviourPrototype PreferenceExtensions SteamContraptionLoadStep SteamWorkshopController TextMeshProHyperlink TrustCache URLOpenBehaviour VGFtcGVyQ2hlY2s HappyTypeBinder NonSteamStatManager").Split(' '));

        public static List<string> Scan(byte[] dll)
        {
            var found = new Dictionary<string, SortedSet<string>>();
            Action<string, string> flag = (why, what) => { SortedSet<string> s; if (!found.TryGetValue(why, out s)) found[why] = s = new SortedSet<string>(); s.Add(what); };
            using (var ms = new MemoryStream(dll))
            using (var m = ModuleDefinition.ReadModule(ms))
            {
                foreach (var t in m.GetTypeReferences()) CheckType(t, flag);
                foreach (var r in m.GetMemberReferences()) CheckMember(r, flag);
                foreach (var t in AllTypes(m.Types))
                    foreach (var me in t.Methods)
                    {
                        if (me.HasPInvokeInfo || me.IsPInvokeImpl) flag("runs native Windows code", me.HasPInvokeInfo ? me.PInvokeInfo.Module.Name + "!" + me.Name : me.Name);
                        else if (me.IsNative || me.IsUnmanaged) flag("runs native Windows code", me.Name);
                        if (me.HasBody && me.Body.Instructions.Any(i => i.OpCode.Code == Mono.Cecil.Cil.Code.Calli)) flag("runs native Windows code", me.Name);
                    }
                if (m.HasResources) flag("hides files inside itself", m.Resources[0].Name);
            }
            return found.Select(k => k.Key + " (" + string.Join(", ", k.Value.Take(4).ToArray()) + (k.Value.Count > 4 ? ", ..." : "") + ")").ToList();
        }

        static IEnumerable<TypeDefinition> AllTypes(IEnumerable<TypeDefinition> ts)
        {
            foreach (var t in ts) { yield return t; foreach (var n in AllTypes(t.NestedTypes)) yield return n; }
        }

        static TypeReference Outer(TypeReference t) { while (t.DeclaringType != null) t = t.DeclaringType; return t; }
        static bool IsSystem(string scope) { return scope == "mscorlib" || scope == "netstandard" || scope == "System" || scope.StartsWith("System.") || scope == "Microsoft.CSharp"; }
        static string Scope(TypeReference t) { var s = t.Scope == null ? "" : t.Scope.Name; return s.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? s.Substring(0, s.Length - 4) : s; }

        static void CheckType(TypeReference t, Action<string, string> flag)
        {
            var o = Outer(t);
            string ns = o.Namespace ?? "", n = o.Name, scope = Scope(o);

            if (scope == "PPModLoader") { if (o.FullName != "Modification") flag("tampers with the mod loader", o.FullName); return; }
            if (scope == "Assembly-CSharp" || scope == "Assembly-CSharp-firstpass")
            {
                if (RiskyGameTypes.Contains(n) || ns.StartsWith("LegacyMods") || ns.StartsWith("Modding.Lua")) flag("uses game parts that can touch files, Steam or other mods", n);
                return;
            }
            if (scope.StartsWith("UnityEngine") || scope.StartsWith("Unity."))
            {
                if (ns.StartsWith("UnityEngine.Networking") || n == "WWW" || n == "WWWForm" || ns.StartsWith("UnityEngine.Analytics")) flag("uses the internet", o.FullName);
                else if (ns.StartsWith("UnityEngine.Windows") || n == "ScreenCapture" || n == "AssetBundle" || ns.StartsWith("UnityEngine.AddressableAssets") || ns.StartsWith("UnityEngine.ResourceManagement")) flag("reads or writes files on your PC", o.FullName);
                else if (n.StartsWith("AndroidJ") || ns.StartsWith("Unity.Collections.LowLevel") || ns.StartsWith("UnityEngineInternal") || ns.StartsWith("UnityEngine.Diagnostics")) flag("uses low-level engine code", o.FullName);
                return;
            }
            if (IsSystem(scope))
            {
                if (ns == "System")
                {
                    if (SafeSystemTypes.Contains(n) || n.StartsWith("Action") || n.StartsWith("Func`") || n.StartsWith("Tuple") || n.StartsWith("ValueTuple") || n == "Predicate`1" || n == "Comparison`1" || n == "Converter`2") return;
                    if (n == "Type" || n == "Delegate" || n == "MulticastDelegate" || n == "Environment" || n == "Activator") return; // checked per member
                    flag("uses system features mods don't need", o.FullName); return;
                }
                if (ns.StartsWith("System.Collections") || ns == "System.Linq" || ns == "System.Text" || ns == "System.Text.RegularExpressions" || ns == "System.Globalization" || ns == "System.Numerics" || ns == "System.Threading" || ns == "System.Threading.Tasks") return;
                if (ns == "System.ComponentModel" && (n.EndsWith("Attribute") || n == "EditorBrowsableState")) return;
                if (ns == "System.Runtime.CompilerServices" && n != "Unsafe" && n != "RuntimeHelpers") return;
                if (ns == "System.Runtime.CompilerServices" && n == "RuntimeHelpers") return; // member checked
                if (ns == "System.Diagnostics" && (n == "Stopwatch" || n == "Debug" || n.EndsWith("Attribute") || n == "DebuggerBrowsableState")) return;
                if (ns == "System.Reflection" && (n.EndsWith("Attribute") || n == "MemberInfo")) return; // MemberInfo checked per member
                if (ns == "System.Runtime.InteropServices" && (n.EndsWith("Attribute") && n != "DllImportAttribute" || n == "LayoutKind")) return;
                if (ns == "System.Runtime.Serialization" && n.EndsWith("Attribute")) return;
                if (ns == "System.Security" && n.EndsWith("Attribute")) return;
                if (ns == "System.Security.Permissions") return; // only shows up as compiler-made attributes
                if (ns == "System.IO")
                {
                    if (n == "Path" || n == "MemoryStream" || n == "Stream" || n == "StringReader" || n == "StringWriter" || n == "TextReader" || n == "TextWriter" || n == "BinaryReader" || n == "BinaryWriter" || n == "SeekOrigin" || n == "IOException" || n == "FileNotFoundException") return;
                    flag("reads or writes files on your PC", n); return;
                }
                if (ns.StartsWith("System.Net") || ns.StartsWith("System.Web")) { flag("uses the internet", o.FullName); return; }
                if (ns == "System.Diagnostics") { flag("starts or inspects programs", n); return; }
                if (ns.StartsWith("System.Reflection") || ns.StartsWith("System.Linq.Expressions") || ns.StartsWith("System.CodeDom") || ns == "Microsoft.CSharp") { flag("can run hidden code", o.FullName); return; }
                if (ns.StartsWith("Microsoft.Win32")) { flag("reads or changes the Windows registry", o.FullName); return; }
                if (ns == "System.Runtime.InteropServices") { flag("runs native Windows code", n); return; }
                flag("uses system features mods don't need", o.FullName); return;
            }
            if (scope == "Newtonsoft.Json")
            {
                if (ns == "Newtonsoft.Json.Serialization" || n == "TypeNameHandling" || n == "JsonSerializer") flag("can run hidden code", o.FullName);
                return;
            }
            if (scope.StartsWith("Facepunch.Steamworks")) { flag("uses your Steam account", o.FullName); return; }
            flag("uses " + scope, o.FullName);
        }

        static void CheckMember(MemberReference r, Action<string, string> flag)
        {
            var d = r.DeclaringType; if (d == null) return;
            var o = d.GetElementType(); string full = o.FullName, n = r.Name;
            switch (full)
            {
                case "System.Type": if (!SafeTypeMembers.Contains(n)) flag("can run hidden code", "Type." + n); break;
                case "System.Activator": { var mr = r as MethodReference; if (mr == null || n != "CreateInstance" || mr.Parameters.Count != 0) flag("can run hidden code", "Activator." + n); break; } // "new T()" is fine
                case "System.Reflection.MemberInfo": if (n != "get_Name") flag("can run hidden code", "MemberInfo." + n); break;
                case "System.Delegate": case "System.MulticastDelegate": if (!SafeDelegateMembers.Contains(n)) flag("can run hidden code", "Delegate." + n); break;
                case "System.Environment": if (n != "get_NewLine" && n != "get_TickCount") flag("reads information about your PC", "Environment." + n); break;
                case "System.Runtime.CompilerServices.RuntimeHelpers": if (n != "InitializeArray" && n != "GetHashCode" && n != "get_OffsetToStringData") flag("can run hidden code", n); break;
                case "UnityEngine.Application": if (n == "OpenURL") flag("opens web pages or programs", n); else if (n == "Quit" || n == "Unload") flag("can close the game", n); break;
                case "UnityEngine.ImageConversion": break;
                case "Utils": if (n.StartsWith("Http") || n == "OpenURL") flag("uses the internet", "Utils." + n); break;
                case "InputSystem": case "UserPreferenceManager": if (n == "Save") flag("changes your game settings", full); break;
                case "Newtonsoft.Json.JsonSerializerSettings": if (n.Contains("TypeName") || n.Contains("Binder") || n.Contains("ContractResolver")) flag("can run hidden code", n); break;
            }
        }
    }
}
