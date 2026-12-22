using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PPModLoader
{
    public class Setting<T> { public T Value; }

    // A plain "Key = value" text file. Missing keys are added with their default.
    public class Settings
    {
        readonly string file;
        readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public Settings(string path)
        {
            file = path;
            if (!File.Exists(path)) return;
            string section = "";
            foreach (var raw in File.ReadAllLines(path))
            {
                string l = raw.Trim();
                if (l.Length == 0 || l[0] == '#') continue;
                if (l[0] == '[') { section = l.Trim(new[] { '[', ']' }); continue; }
                int i = l.IndexOf('=');
                if (i > 0) values[section + "." + l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
            }
        }

        public Setting<T> Bind<T>(string section, string key, T fallback, string description)
        {
            var s = new Setting<T> { Value = fallback };
            string v;
            if (values.TryGetValue(section + "." + key, out v))
            {
                try { s.Value = typeof(T).IsEnum ? (T)Enum.Parse(typeof(T), v, true) : (T)Convert.ChangeType(v, typeof(T), CultureInfo.InvariantCulture); }
                catch { Log.Error("\"" + v + "\" isn't a valid " + key + " in " + Path.GetFileName(file) + ", using " + fallback + "."); }
                return s;
            }
            var b = new StringBuilder();
            b.AppendLine("[" + section + "]").AppendLine("# " + description).AppendLine(key + " = " + Convert.ToString(fallback, CultureInfo.InvariantCulture)).AppendLine();
            try { File.AppendAllText(file, b.ToString()); values[section + "." + key] = Convert.ToString(fallback, CultureInfo.InvariantCulture); }
            catch (Exception e) { Log.Error("Could not save " + Path.GetFileName(file) + ": " + e.Message); }
            return s;
        }
    }
}
