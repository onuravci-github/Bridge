using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace Bridge;

/// <summary>The Mac-only part of Sys: where Moonlight and Tailscale are, the screen's size. The rest is shared (src\Link.cs).</summary>
public static partial class Sys
{
    const string MoonlightId = "com.moonlight-stream.Moonlight";
    static string moonlight, tailscale;

#if LOCAL_TESTS
    /// <summary>Self-test: a stand-in for both programs, and this computer's own loopback addresses count as Tailscale ones.</summary>
    public static string TestTool;
#endif

    public static string FindMoonlight()
    {
#if LOCAL_TESTS
        if (TestTool != null) return TestTool;
#endif
        if (Offline) return OfflineApps ? "/Applications/Moonlight.app/Contents/MacOS/Moonlight" : null;
        if (moonlight != null && File.Exists(moonlight)) return moonlight;
        var bundles = new List<string> { "/Applications/Moonlight.app", Path.Combine(MacSys.Home, "Applications", "Moonlight.app") };
        var other = MacSys.AppFolder(MoonlightId);
        if (other != null) bundles.Add(other);
        return moonlight = bundles.Select(b => Path.Combine(b, "Contents", "MacOS", "Moonlight")).FirstOrDefault(File.Exists);
    }

    /// <summary>The command line tool inside the Tailscale app (App Store or website version), or the one installed by itself.</summary>
    public static string FindTailscale()
    {
#if LOCAL_TESTS
        if (TestTool != null) return TestTool;
#endif
        if (Offline) return OfflineApps ? "/Applications/Tailscale.app/Contents/MacOS/Tailscale" : null;
        if (tailscale != null && File.Exists(tailscale)) return tailscale;
        return tailscale = new[]
        {
            "/Applications/Tailscale.app/Contents/MacOS/Tailscale", Path.Combine(MacSys.Home, "Applications/Tailscale.app/Contents/MacOS/Tailscale"),
            "/usr/local/bin/tailscale", "/opt/homebrew/bin/tailscale",
        }.FirstOrDefault(File.Exists);
    }

    /// <summary>Self-test: whether Moonlight and Tailscale look installed.</summary>
    public static bool OfflineApps = true;

    /// <summary>The main screen in real pixels. More than 4K (5K and 6K displays) is asked for as 4K: that is what video encoders do.</summary>
    public static void NativeMode(out int w, out int h, out int hz)
    {
        w = 2560; h = 1440; hz = 60;
        if (!Offline) MacSys.MainScreen(ref w, ref h, ref hz);
        FitVideo(ref w, ref h);
    }

    public static void FitVideo(ref int w, ref int h)
    {
        if (h > 2160) { w = (int)(w * 2160L / h); h = 2160; }
        if (w > 4096) { h = (int)(h * 4096L / w); w = 4096; }
        w &= ~1; h &= ~1;
    }
}

/// <summary>Questions to macOS. On any other system (development preview, self-test) they answer with safe defaults.</summary>
public static unsafe class MacSys
{
    public static readonly bool Mac = OperatingSystem.IsMacOS();
    public static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Once at the start: the Tailscale app then answers as a command line tool instead of opening its window.</summary>
    public static void Setup() => Environment.SetEnvironmentVariable("TAILSCALE_BE_CLI", "1");

    static string name;
    /// <summary>"Deniz's MacBook Pro" as in System Settings > General > Sharing; the other computers show this name.</summary>
    public static string ComputerName => name ??= Clean((Mac ? Try(() => ObjC.Pool(() => ObjC.Text(ObjC.Call(ObjC.Call(ObjC.Class("NSHost"), "currentHost"), "localizedName"))), null) : null) ?? Environment.MachineName);

    public static string Clean(string n)
    {
        n = (n ?? "").Trim();
        if (n.EndsWith(".local", StringComparison.OrdinalIgnoreCase)) n = n[..^6];
        return n.Length == 0 ? "Mac" : n.Length > 40 ? n[..40] : n;   // Bridge on Windows keeps 40 characters
    }

    static T Try<T>(Func<T> f, T otherwise) { try { return f(); } catch (Exception e) { Log.Write("macOS: " + e.Message); return otherwise; } }

    static IntPtr Workspace => ObjC.Call(ObjC.Class("NSWorkspace"), "sharedWorkspace");

    /// <summary>Folder of an installed app by its identifier, or null.</summary>
    public static string AppFolder(string id) => !Mac ? null : Try(() => ObjC.Pool(() =>
        ObjC.Text(ObjC.Call(ObjC.Call(Workspace, "URLForApplicationWithBundleIdentifier:", ObjC.Str(id)), "path"))), null);

    /// <summary>Process number of the app in front, 0 = unknown.</summary>
    public static int FrontApp => !Mac ? 0 : Try(() => ObjC.Pool(() => (int)ObjC.Call(ObjC.Call(Workspace, "frontmostApplication"), "processIdentifier")), 0);

    public static void BringToFront(int pid)
    {
        if (!Mac || pid <= 0) return;
        Try(() => ObjC.Pool(() =>
        {
            var app = ObjC.Call(ObjC.Class("NSRunningApplication"), "runningApplicationWithProcessIdentifier:", pid);
            if (app == IntPtr.Zero) return false;
            // since macOS 14 the app in front has to agree before another one may come forward
            var self = ObjC.Call(ObjC.Class("NSApplication"), "sharedApplication");
            if (ObjC.Is(self, "respondsToSelector:", ObjC.Selector("yieldActivationToApplication:"))) ObjC.Call(self, "yieldActivationToApplication:", app);
            return ObjC.Is(app, "activateWithOptions:", 2);
        }), false);
    }

    public static bool ReduceMotion => Mac && Try(() => ObjC.Pool(() => ObjC.Is(Workspace, "accessibilityDisplayShouldReduceMotion")), false);

    // ---- mouse and keyboard, screens, windows (none of these needs a permission)
    const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics", CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    [StructLayout(LayoutKind.Sequential)] public struct Rect4 { public double X, Y, W, H; }
    [DllImport(CG)] static extern double CGEventSourceSecondsSinceLastEventType(int state, uint type);
    [DllImport(CG)] static extern uint CGMainDisplayID();
    [DllImport(CG)] static extern int CGGetActiveDisplayList(uint max, uint* list, uint* count);
    [DllImport(CG)] static extern Rect4 CGDisplayBounds(uint display);
    [DllImport(CG)] static extern IntPtr CGDisplayCopyDisplayMode(uint display);
    [DllImport(CG)] static extern nuint CGDisplayModeGetPixelWidth(IntPtr mode);
    [DllImport(CG)] static extern nuint CGDisplayModeGetPixelHeight(IntPtr mode);
    [DllImport(CG)] static extern double CGDisplayModeGetRefreshRate(IntPtr mode);
    [DllImport(CG)] static extern void CGDisplayModeRelease(IntPtr mode);
    [DllImport(CG)] static extern IntPtr CGWindowListCopyWindowInfo(uint option, uint window);
    [DllImport(CF)] static extern void CFRelease(IntPtr o);

    /// <summary>Seconds since the last key press or mouse move.</summary>
    public static double IdleSeconds => !Mac ? 0 : Try(() => CGEventSourceSecondsSinceLastEventType(0, uint.MaxValue), 0);

    public static void MainScreen(ref int w, ref int h, ref int hz)
    {
        if (!Mac) return;
        try
        {
            var m = CGDisplayCopyDisplayMode(CGMainDisplayID());
            if (m == IntPtr.Zero) return;
            int pw = (int)CGDisplayModeGetPixelWidth(m), ph = (int)CGDisplayModeGetPixelHeight(m);
            double r = CGDisplayModeGetRefreshRate(m);   // 0 on some built-in displays: 60
            CGDisplayModeRelease(m);
            if (pw > 0 && ph > 0) { w = pw; h = ph; }
            if (r > 1) hz = (int)Math.Round(r);
        }
        catch (Exception e) { Log.Write("screen: " + e.Message); }
    }

    /// <summary>The largest normal window of a process (screen points), or null.</summary>
    static (Rect4 at, int id)? Window(int pid) => ObjC.Pool<(Rect4, int)?>(() =>
    {
        var list = CGWindowListCopyWindowInfo(1 | 16 /* on screen, without the desktop */, 0);
        if (list == IntPtr.Zero) return null;
        (Rect4 at, int id)? best = null;
        long n = (long)ObjC.Call(list, "count");
        IntPtr kPid = ObjC.Str("kCGWindowOwnerPID"), kBounds = ObjC.Str("kCGWindowBounds"), kId = ObjC.Str("kCGWindowNumber");
        for (long i = 0; i < n; i++)
        {
            var d = ObjC.Call(list, "objectAtIndex:", (IntPtr)i);
            if ((int)ObjC.Call(ObjC.Call(d, "objectForKey:", kPid), "intValue") != pid) continue;
            var b = ObjC.Call(d, "objectForKey:", kBounds);
            double V(string k) => ObjC.Num(ObjC.Call(b, "objectForKey:", ObjC.Str(k)), "doubleValue");
            var r = new Rect4 { X = V("X"), Y = V("Y"), W = V("Width"), H = V("Height") };
            if (r.W < 200 || r.H < 150) continue;   // tooltips, menus
            if (best == null || r.W * r.H > best.Value.at.W * best.Value.at.H) best = (r, (int)ObjC.Call(ObjC.Call(d, "objectForKey:", kId), "intValue"));
        }
        CFRelease(list);
        return best;
    });

    static List<Rect4> Displays()
    {
        uint count = 0; var ids = stackalloc uint[16];
        CGGetActiveDisplayList(16, ids, &count);
        var l = new List<Rect4>();
        for (int i = 0; i < count; i++) l.Add(CGDisplayBounds(ids[i]));
        return l;
    }

    /// <summary>
    /// Full screen = the window covers a whole display. Next to a camera notch macOS leaves the strip at the top free, so up to
    /// 45 points there are allowed when the window reaches the other three edges; a normal window has its title bar there and the
    /// Dock or a gap below.
    /// </summary>
    public static bool Covers(Rect4 w, Rect4 display)
    {
        const double e = 1.5;
        return Math.Abs(w.X - display.X) < e && Math.Abs(w.W - display.W) < e && Math.Abs(w.Y + w.H - display.Y - display.H) < e && w.Y - display.Y < 45;
    }

    /// <summary>True = a window, false = full screen, null = nothing on screen (yet).</summary>
    public static bool? Windowed(int pid) => Windowed(pid, out _);
    public static bool? Windowed(int pid, out int id)
    {
        id = 0;
        if (!Mac || pid <= 0) return null;
        try { var w = Window(pid); if (w == null) return null; id = w.Value.id; return !Displays().Any(d => Covers(w.Value.at, d)); }
        catch (Exception e) { Log.Write("macOS: " + e.Message); return null; }
    }

    /// <summary>Another app (a film, a presentation, a game) fills a screen: only important notifications then.</summary>
    public static bool OtherAppFullScreen() { int p = FrontApp; return p > 0 && p != Environment.ProcessId && Windowed(p) == false; }

    // ---- Bridge's own windows
    /// <summary>Keeps a small window (panel, stream info, notification) above everything, also over an app in full screen.</summary>
    public static void Float(Window w)
    {
        if (!Mac) return;
        Try(() => ObjC.Pool(() =>
        {
            var h = w.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (h == IntPtr.Zero) return false;
            if (!ObjC.Is(h, "isKindOfClass:", ObjC.Class("NSWindow"))) h = ObjC.Call(h, "window");
            ObjC.Call(h, "setLevel:", 25 /* status window */);
            ObjC.Call(h, "setCollectionBehavior:", 1 | 256 | 16 /* every space, next to full-screen apps, stays put */);
            return true;
        }), false);
    }

    /// <summary>While a stream runs and Bridge's window is hidden, Bridge is only a menu bar icon: its panel may then lie over the full-screen picture.</summary>
    public static void DockIcon(bool on)
    {
        if (!Mac) return;
        Try(() => ObjC.Pool(() => ObjC.Is(ObjC.Call(ObjC.Class("NSApplication"), "sharedApplication"), "setActivationPolicy:", on ? 0 : 1)), false);
    }

    static IntPtr aboutOptions;

    /// <summary>
    /// The system's own About window. Everything it shows is handed over: left to look for it by itself (icon, credits, version), it
    /// kept the whole app waiting for 45 seconds on a real Mac.
    /// </summary>
    public static void ShowAbout()
    {
        if (!Mac) return;
        var clock = Stopwatch.StartNew();
        Try(() => ObjC.Pool(() =>
        {
            if (aboutOptions == IntPtr.Zero)
            {
                var d = ObjC.Call(ObjC.Call(ObjC.Class("NSMutableDictionary"), "alloc"), "init");
                void Put(string key, IntPtr value) { if (value != IntPtr.Zero) ObjC.Call(d, "setObject:forKey:", value, ObjC.Str(key)); }
                Put("ApplicationName", ObjC.Str("Bridge")); Put("ApplicationVersion", ObjC.Str(Sys.Version)); Put("Version", ObjC.Str(""));
                Put("Copyright", ObjC.Str("© 2026 Onur AVCI")); Put("Credits", ObjC.Call(ObjC.Call(ObjC.Class("NSAttributedString"), "alloc"), "initWithString:", ObjC.Str("")));
                using var png = Avalonia.Platform.AssetLoader.Open(new Uri("avares://Bridge/Assets/Bridge-512.png")); using var m = new MemoryStream(); png.CopyTo(m); var bytes = m.ToArray();
                fixed (byte* b = bytes) Put("ApplicationIcon", ObjC.Call(ObjC.Call(ObjC.Class("NSImage"), "alloc"), "initWithData:", ObjC.Call(ObjC.Class("NSData"), "dataWithBytes:length:", (IntPtr)b, bytes.Length)));
                aboutOptions = d;
            }
            var app = ObjC.Call(ObjC.Class("NSApplication"), "sharedApplication");
            ObjC.Call(app, "activateIgnoringOtherApps:", 1);
            return ObjC.Call(app, "orderFrontStandardAboutPanelWithOptions:", aboutOptions);
        }), IntPtr.Zero);
        if (clock.ElapsedMilliseconds > 1000) Log.Write("About window: " + clock.ElapsedMilliseconds + " ms");
    }

    /// <summary>macOS' own file window, for the moments Bridge's window is hidden (during a stream). Files and folders, several at once.</summary>
    public static string[] PickFiles(string title)
    {
        if (!Mac) return null;
        return Try(() => ObjC.Pool(() =>
        {
            ObjC.Call(ObjC.Call(ObjC.Class("NSApplication"), "sharedApplication"), "activateIgnoringOtherApps:", 1);
            var p = ObjC.Call(ObjC.Class("NSOpenPanel"), "openPanel");
            ObjC.Call(p, "setCanChooseFiles:", 1); ObjC.Call(p, "setCanChooseDirectories:", 1); ObjC.Call(p, "setAllowsMultipleSelection:", 1);
            ObjC.Call(p, "setMessage:", ObjC.Str(title));
            ObjC.Call(p, "setCollectionBehavior:", 1 | 256);
            ObjC.Call(p, "setLevel:", 26);
            if ((long)ObjC.Call(p, "runModal") != 1) return null;
            var urls = ObjC.Call(p, "URLs");
            return Enumerable.Range(0, (int)ObjC.Call(urls, "count")).Select(i => ObjC.Text(ObjC.Call(ObjC.Call(urls, "objectAtIndex:", i), "path"))).ToArray();
        }), null);
    }

    // ---- processes
    [DllImport("libc")] static extern int kill(int pid, int signal);

    /// <summary>Asks a program to finish (SIGTERM). Moonlight then ends the stream properly, also on the other computer.</summary>
    public static void AskToQuit(Process p)
    {
        try { if (p.HasExited) return; if (Mac) kill(p.Id, 15); else p.Kill(); } catch (Exception e) { Log.Write("quit: " + e.Message); }
    }
}

/// <summary>
/// Notices when the user switches the picture between window and full screen. Moonlight also has a small window of its own (while
/// connecting and while it quits): only a change of one and the same window counts, seen twice because macOS animates it.
/// </summary>
public sealed class WindowWatch
{
    int id; bool? settled, last;
    /// <summary>Null = nothing changed, else the new mode (true = a window).</summary>
    public bool? Feed(int window, bool windowed)
    {
        if (window != id) { id = window; settled = last = null; }
        bool twice = last == windowed; last = windowed;
        if (!twice || settled == windowed) return null;
        bool first = settled == null; settled = windowed;
        return first ? null : windowed;
    }
}

/// <summary>Text on the Mac's clipboard. The other computers get Windows line ends and the Mac its own.</summary>
public static class MacClipboard
{
    static IntPtr Board => ObjC.Call(ObjC.Class("NSPasteboard"), "generalPasteboard");
    const string Utf8 = "public.utf8-plain-text";

    public static uint Seq() => !MacSys.Mac ? 0 : ObjC.Pool(() => (uint)(long)ObjC.Call(Board, "changeCount"));
    public static string Read() => !MacSys.Mac ? null : ToWindows(ObjC.Pool(() =>
    {
        var b = Board;
        // files copied in Finder also carry their names as text: that is not a text the user copied
        if (ObjC.Is(ObjC.Call(b, "types"), "containsObject:", ObjC.Str("public.file-url"))) return null;
        return ObjC.Text(ObjC.Call(b, "stringForType:", ObjC.Str(Utf8)));
    }));
    public static void Write(string t) { if (MacSys.Mac) SetText(ToMac(t)); }

    public static void SetText(string t)
    {
        if (!MacSys.Mac) return;
        if (!ObjC.Pool(() => { var b = Board; ObjC.Call(b, "clearContents"); return (ObjC.Call(b, "setString:forType:", ObjC.Str(t), ObjC.Str(Utf8)) & 0xFF) != 0; })) throw new InvalidOperationException("The clipboard didn't take the text.");
    }

    public static string ToWindows(string t) => t?.Replace("\r\n", "\n").Replace("\n", "\r\n");
    public static string ToMac(string t) => t?.Replace("\r\n", "\n");
}
