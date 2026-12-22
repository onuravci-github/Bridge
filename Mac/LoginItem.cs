using System.IO;
using System.Security;

namespace Bridge;

public static partial class Sys
{
    /// <summary>"Start at login": a launch agent in the user's Library, written and removed only by this switch.</summary>
    public static bool AutoStart
    {
        get => !Offline && MacSys.Mac && File.Exists(LoginItem.FilePath);
        set { if (!Offline && MacSys.Mac) LoginItem.Set(value); }
    }
}

public static class LoginItem
{
    public static string FilePath => Path.Combine(MacSys.Home, "Library", "LaunchAgents", Sys.AppId + ".plist");

    /// <summary>"/Applications/Bridge.app", or null when Bridge runs from somewhere else (the disk image, Downloads, a test).</summary>
    public static string Bundle => MacSys.Mac ? BundleOf(AppContext.BaseDirectory) : null;
    public static string BundleOf(string baseDir)
    {
        int i = baseDir.IndexOf(".app/", StringComparison.Ordinal);
        return i > 0 && baseDir.Contains("/Applications/") && !baseDir.Contains("/AppTranslocation/") ? baseDir[..(i + 4)] : null;
    }

    public static bool Set(bool on)
    {
        try
        {
            if (!on) { File.Delete(FilePath); return true; }
            if (Bundle == null) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(FilePath, Plist(Bundle));
            // switched off in the system settings once: that would outlive the file
            Task.Run(() => MacFiles.Tool("/bin/launchctl", 10_000, "enable", "gui/" + MacNative.UserId + "/" + Sys.AppId)).GetAwaiter().GetResult();
            return true;
        }
        catch (Exception e) { Log.Write("autostart: " + e.Message); return false; }
    }

    /// <summary>
    /// At every start: like on Windows, Bridge is ready after each login until the user says otherwise. This waits for the first
    /// start from Applications, because many people open an app inside the disk image first. An existing file follows Bridge to its new place.
    /// </summary>
    public static void AtStart(AppConfig cfg)
    {
        if (Sys.Offline || Bundle == null || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CREAPS_DATA_DIR"))) return;
        try
        {
            if (File.Exists(FilePath)) { if (File.ReadAllText(FilePath) != Plist(Bundle)) File.WriteAllText(FilePath, Plist(Bundle)); }
            else if (!cfg.LoginDefaultDone) Set(true);
            else return;
            if (!cfg.LoginDefaultDone) { cfg.LoginDefaultDone = true; cfg.Save(); }
        }
        catch (Exception e) { Log.Write("autostart: " + e.Message); }
    }

    /// <summary>Through "open": started by launchd itself, everything Bridge starts (Moonlight, the update helper) would end together with it.</summary>
    public static string Plist(string bundle) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0"><dict>
          <key>Label</key><string>{Sys.AppId}</string>
          <key>ProgramArguments</key><array><string>/usr/bin/open</string><string>-g</string><string>-a</string><string>{SecurityElement.Escape(bundle)}</string><string>--args</string><string>--tray</string></array>
          <key>RunAtLoad</key><true/>
          <key>AbandonProcessGroup</key><true/>
          <key>AssociatedBundleIdentifiers</key><string>{Sys.AppId}</string>
          <key>ProcessType</key><string>Interactive</string>
        </dict></plist>
        """;
}
