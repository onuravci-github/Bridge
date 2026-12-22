using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

// Shared by the Windows version (C# 5, .NET Framework) and the Mac version (Mac\Bridge.Mac.csproj, which defines MAC).
namespace Bridge
{
    public class Computer
    {
        public string Name { get; set; }
        public string Address { get; set; }
        public string LastUsed { get; set; }   // ISO 8601
        public bool Favorite { get; set; }
        public int KbpsCap { get; set; }       // speed limit after a stream broke off (0 = none); eased after good sessions, ignored once old
        public string KbpsCapAt { get; set; }  // when it was set (ISO 8601)

        public int LineKbps { get; set; }      // last measured line speed from there to here (0 = never measured)
        public string LineAt { get; set; }     // when (ISO 8601)

        /// <summary>The last measured speed, for when the other PC's Bridge can't answer now; forgotten after a week.</summary>
        public int KnownLine()
        {
            DateTime at;
            if (LineKbps <= 0 || LineAt == null || !DateTime.TryParse(LineAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out at)) return 0;
            return (DateTime.Now - at).TotalDays < 7 ? LineKbps : 0;
        }

        /// <summary>The drop limit if it still counts: for 15 minutes when the line can be measured, else for 2 hours.</summary>
        public int FreshCap(bool measured)
        {
            DateTime at;
            if (KbpsCap <= 0 || KbpsCapAt == null || !DateTime.TryParse(KbpsCapAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out at)) return 0;
            return (DateTime.Now - at).TotalMinutes < (measured ? 15 : 120) ? KbpsCap : 0;
        }

        public DateTime? LastUsedTime
        {
            get
            {
                DateTime d;
                return LastUsed != null && DateTime.TryParse(LastUsed, null, System.Globalization.DateTimeStyles.RoundtripKind, out d) ? d : (DateTime?)null;
            }
        }
    }

    public class AppConfig
    {
        public string PassHash { get; set; }
        public string PassSalt { get; set; }
        public List<Computer> Computers { get; set; }
        public string Quality { get; set; }      // auto | quality | smooth
        public bool GameMouse { get; set; }
        public bool AudioOnHost { get; set; }
        public string DisplayMode { get; set; }  // fullscreen | windowed: the last mode used (Settings, Ctrl+Alt+Shift+X, panel)
        public string WindowRect { get; set; }   // last stream window "x,y,w,h" (screen pixels), null = not known yet
        public int SetupLevel { get; set; }      // last one-time host setup this PC completed
        // Where Alt+Tab and the Windows key go. Moonlight decides it itself (--capture-system-keys), so it is consistent:
        // fullscreen = the other PC in fullscreen, this PC in a window | always = the other PC | never = this PC.
        // alttab = Alt+Tab to the other PC, Windows key here | winthere = the Windows key to the other PC, Alt+Tab here.
        // Moonlight can't split the two, so for those it runs with "always" and Bridge's keyboard hook keeps the
        // other key on this PC (KeyRouter.LocalWin / LocalAltTab).
        // While the mouse is released (Ctrl+Alt+Shift+Z) they always stay on this PC.
        public string SystemKeys { get; set; }
        public static readonly string[] SystemKeyModes = { "fullscreen", "always", "never", "alttab", "winthere" };
        public static string[] SystemKeyNames
        {
            get { return new[] { Loc.T("keys.fullscreen"), Loc.T("keys.always"), Loc.T("keys.never"), Loc.T("keys.alttab"), Loc.T("keys.winthere") }; }
        }

        /// <summary>The value Moonlight gets for --capture-system-keys.</summary>
        public static string MoonlightKeys(string mode)
        {
            if (mode == "alttab" || mode == "winthere") return "always";
            return Array.IndexOf(SystemKeyModes, mode) >= 0 ? mode : "fullscreen";
        }
        // Kopru 3.5's older per-mode choice: only read once, to carry the user's choice over (see Load).
        public string WindowKeys { get; set; }
        public string FullKeys { get; set; }
        public bool KeysChosen { get; set; }

        /// <summary>Kopru's "WindowKeys"/"FullKeys" choice turned into the new setting (its key tricks are gone).</summary>
        public static string SystemKeysFrom(bool chosen, string windowKeys, string fullKeys)
        {
            if (!chosen) return "fullscreen";
            bool fullThere = fullKeys != "local";
            bool windowThere = windowKeys == "remote";
            if (fullThere && windowThere) return "always";
            if (!fullThere && windowKeys == "local") return "never";
            if (fullKeys == windowKeys && (fullKeys == "alttab" || fullKeys == "winthere")) return fullKeys;
            return "fullscreen";
        }
        public bool KeepInTray { get; set; }
        public bool TrayHintShown { get; set; }
        public bool ClipShare { get; set; }     // copy on one PC, paste on the other
        public Dictionary<string, int> Hotkeys { get; set; }  // action -> System.Windows.Forms.Keys value
        public string Language { get; set; }    // "en" | "tr" | null = the Windows language
        public bool MuteNotifications { get; set; }  // Settings > notifications off (missing in older files = on)
        public bool UpdateCheckOff { get; set; }     // Settings > automatic update check off (missing = on)
        public bool HostBadgeOff { get; set; }       // Settings > "show on screen when someone is connected" off (missing = on)
        public string LastUpdateCheck { get; set; }  // last automatic check, ISO 8601 UTC
        public string SkippedVersion { get; set; }   // "Skip this version"

#if MAC
        /// <summary>"Start at login" was switched on once by itself, or the user has decided.</summary>
        public bool LoginDefaultDone { get; set; }
        /// <summary>Where Bridge's own window was: "x,y,width,height".</summary>
        public string MacWindow { get; set; }
        /// <summary>The version being installed; still set and still newer at the next start = it didn't work.</summary>
        public string Updating { get; set; }
#endif

        public AppConfig()
        {
            Computers = new List<Computer>();
            Quality = "auto";
            GameMouse = true;
            DisplayMode = "fullscreen";
            KeepInTray = true;
            ClipShare = true;
            SystemKeys = "fullscreen";
            Hotkeys = new Dictionary<string, int>();
        }

        static string dir;
        /// <summary>Set when this start copied Kopru's settings over (for the log).</summary>
        public static string MigratedFrom;

        /// <summary>
        /// %LOCALAPPDATA%\Creaps\Bridge. On the first start Kopru's folder (%LOCALAPPDATA%\Kopru) is copied there, so the
        /// password and the computer list carry over; the old folder stays as it is. CREAPS_DATA_DIR (tests) overrides it
        /// and then nothing is copied. On a Mac: ~/Library/Application Support/Creaps/Bridge.
        /// </summary>
        public static string Dir
        {
            get
            {
                if (dir != null) return dir;
                var env = Environment.GetEnvironmentVariable("CREAPS_DATA_DIR");
                if (!string.IsNullOrEmpty(env)) return dir = env;
#if MAC
                return dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "Creaps", "Bridge");
#else
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var d = Path.Combine(local, "Creaps", "Bridge");
                var old = Path.Combine(local, "Kopru");
                if (!File.Exists(Path.Combine(d, "config.json")) && MigrateFrom(old, d)) MigratedFrom = old;
                return dir = d;
#endif
            }
        }

        /// <summary>Copies the old settings folder (files and subfolders) without overwriting anything. True when config.json came over.</summary>
        public static bool MigrateFrom(string oldDir, string newDir)
        {
            try
            {
                if (!File.Exists(Path.Combine(oldDir, "config.json"))) return false;
                foreach (var f in Directory.GetFiles(oldDir, "*", SearchOption.AllDirectories))
                {
                    var rel = f.Substring(oldDir.TrimEnd(Path.DirectorySeparatorChar).Length + 1);
                    var to = Path.Combine(newDir, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    if (!File.Exists(to)) File.Copy(f, to);
                }
                return File.Exists(Path.Combine(newDir, "config.json"));
            }
            catch { return false; }
        }

        static string FilePath { get { return Path.Combine(Dir, "config.json"); } }

        /// <summary>True once any settings file exists (Bridge's own, or Kopru's copied over): the user is not new.</summary>
        public static bool FileExists
        {
            get { try { return File.Exists(FilePath); } catch { return false; } }
        }

        /// <summary>The saved language, read before the rest of the settings (null = none saved).</summary>
        public static string PeekLanguage()
        {
            try
            {
                if (!File.Exists(FilePath)) return null;
                var d = Json.Parse(File.ReadAllText(FilePath)) as Dictionary<string, object>;
                object v;
                return d != null && d.TryGetValue("Language", out v) ? v as string : null;
            }
            catch { return null; }
        }

        public static AppConfig Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return null;
                var c = Json.Read<AppConfig>(File.ReadAllText(FilePath));
#if MAC
                if (c != null) Keychain.Fill(c);   // the password hash lives in the Keychain there, not in the file
#endif
#if MAC
                if (c == null) return null;   // no password yet, or macOS didn't let Bridge read it: the computers must not get lost
#else
                if (c == null || string.IsNullOrEmpty(c.PassHash)) return null;
#endif
                if (c.Computers == null) c.Computers = new List<Computer>();
                if (Array.IndexOf(Sys.Profiles, c.Quality) < 0) c.Quality = "auto"; // older versions stored "WxH@FPS"
                if (c.DisplayMode != "windowed") c.DisplayMode = "fullscreen";
                if (c.Hotkeys == null) c.Hotkeys = new Dictionary<string, int>();
                // a file without the field (Kopru 3.5) gets the constructor's default here, so look at the text itself
                if (Array.IndexOf(SystemKeyModes, c.SystemKeys) < 0 || !File.ReadAllText(FilePath).Contains("\"SystemKeys\""))
                {
                    c.SystemKeys = SystemKeysFrom(c.KeysChosen, c.WindowKeys, c.FullKeys);
                    c.WindowKeys = null; c.FullKeys = null; c.KeysChosen = false;
                }
                // KeepInTray was added later; older configs lack the key and should get the default (true).
                if (!File.ReadAllText(FilePath).Contains("\"KeepInTray\"")) c.KeepInTray = true;
                return c;
            }
            catch (Exception ex) { Log.Write("config load: " + ex.Message); return null; }
        }

        public void Save()
        {
            Directory.CreateDirectory(Dir);
#if MAC
            string hash = PassHash, salt = PassSalt;
            PassHash = PassSalt = null;
            try { File.WriteAllText(FilePath, Json.Write(this)); } finally { PassHash = hash; PassSalt = salt; }
#else
            File.WriteAllText(FilePath, Json.Write(this));
#endif
        }

        public void SetPassword(string pw)
        {
            var salt = new byte[16];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(salt);
            PassSalt = Convert.ToBase64String(salt);
            PassHash = Hash(pw, salt);
        }

        public bool CheckPassword(string pw)
        {
            if (pw == null || string.IsNullOrEmpty(PassHash) || string.IsNullOrEmpty(PassSalt)) return false;
            var a = Hash(pw, Convert.FromBase64String(PassSalt));
            int diff = a.Length ^ PassHash.Length;
            for (int i = 0; i < Math.Min(a.Length, PassHash.Length); i++) diff |= a[i] ^ PassHash[i];
            return diff == 0;
        }

        static string Hash(string pw, byte[] salt)
        {
#if MAC
            return Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pw), salt, 150000, HashAlgorithmName.SHA256, 32));
#else
            using (var k = new Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(pw), salt, 150000, HashAlgorithmName.SHA256))
                return Convert.ToBase64String(k.GetBytes(32));
#endif
        }

        // Sunshine reads its argv in the ANSI code page, so keep passwords plain ASCII.
        public static string ValidatePassword(string pw)
        {
            if (pw == null || pw.Length < 4) return Loc.T("pw.short");
            foreach (char ch in pw)
                if (ch < 33 || ch > 126) return Loc.T("pw.ascii");
            return null;
        }
    }

    public static class Log
    {
        static readonly object L = new object();
        public static void Write(string s)
        {
            try
            {
                lock (L)
                {
                    Directory.CreateDirectory(AppConfig.Dir);
                    File.AppendAllText(Path.Combine(AppConfig.Dir, "bridge.log"),
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + s + Environment.NewLine);
                }
            }
            catch { }
        }
    }

    public class Found
    {
        public string Name;
        public string Address;
        public override string ToString() { return Name == Address ? Address : Name + "   (" + Address + ")"; }
    }

    public class ApiResult
    {
        public int Status;
        public string Body;
    }
}
