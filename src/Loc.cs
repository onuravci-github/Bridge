using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Bridge
{
    /// <summary>
    /// English / Turkish texts. Localization\Strings.en.txt and Strings.tr.txt are embedded in the exe
    /// (UTF-8, one "key=value" per line, \n = new line, # = comment). Missing keys fall back to English, then to the key.
    /// </summary>
    public static class Loc
    {
        static Dictionary<string, string> cur = new Dictionary<string, string>();
        static Dictionary<string, string> en = new Dictionary<string, string>();

        /// <summary>"en" or "tr".</summary>
        public static string Lang { get; private set; }
        public static CultureInfo Culture { get; private set; }

        static Loc() { Lang = "en"; Culture = CultureInfo.GetCultureInfo("en-US"); }

        /// <summary>The language Windows shows its own menus in: Turkish gets "tr", everything else "en".</summary>
        public static string SystemLanguage()
        {
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? "tr" : "en";
        }

        /// <summary>lang = "en", "tr", or null/"" for the Windows language.</summary>
        public static void Init(string lang)
        {
            if (lang != "en" && lang != "tr") lang = SystemLanguage();
            Lang = lang;
            Culture = CultureInfo.GetCultureInfo(lang == "tr" ? "tr-TR" : "en-US");
            en = Load("en");
            cur = lang == "en" ? en : Load(lang);
        }

        public static string T(string key)
        {
            string v;
            if (cur.TryGetValue(key, out v)) return v;
            if (en.TryGetValue(key, out v)) return v;
            return key;
        }

        public static string F(string key, params object[] args)
        {
            try { return string.Format(Culture, T(key), args); }
            catch (FormatException) { return T(key); }
        }

        /// <summary>Reads one embedded language file; empty when it is missing.</summary>
        public static Dictionary<string, string> Load(string lang)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            LoadInto(d, "Bridge.Strings." + lang + ".txt");
#if MAC
            LoadInto(d, "Bridge.Strings.mac." + lang + ".txt");   // Finder, menu bar, this Mac... instead of the Windows words
#endif
            return d;
        }

        static void LoadInto(Dictionary<string, string> d, string resource)
        {
            try
            {
                using (var s = typeof(Loc).Assembly.GetManifestResourceStream(resource))
                {
                    if (s == null) return;
                    using (var r = new StreamReader(s, Encoding.UTF8)) Parse(r.ReadToEnd(), d);
                }
            }
            catch { }
        }

        public static void Parse(string text, Dictionary<string, string> d)
        {
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (line.Length == 0 || line[0] == '#') continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                d[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Replace("\\n", "\n");
            }
        }
    }
}
