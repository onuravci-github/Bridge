using System.IO;
using Avalonia.Threading;

namespace Bridge;

/// <summary>
/// One Bridge per user. Finder already brings a running app forward by itself; launchd, "open -n" and a second copy of the app don't.
/// The first Bridge holds a lock file (macOS lets go of it however Bridge ends); a later one leaves a file for the first and quits.
/// </summary>
static class OneInstance
{
    const int Locked = 35;   // EWOULDBLOCK on macOS; .NET hands it over as HResult
    static readonly string Signal = Path.Combine(AppConfig.Dir, "open.signal");
    static FileStream _lock; static FileSystemWatcher _watch;

    /// <param name="quiet">Started at login: never opens the window of a Bridge that already runs.</param>
    public static bool First(bool quiet)
    {
        if (!OperatingSystem.IsMacOS()) return true;
        try { Directory.CreateDirectory(AppConfig.Dir); } catch { return true; }
        if (Lock()) { Take(); return true; }
        if (quiet) return false;
        try { File.WriteAllText(Signal, ""); } catch { return false; }
        // normally the first Bridge takes the file at once; if it was just closing, this one takes its place
        for (int i = 0; i < 50; i++)
        {
            Thread.Sleep(100);
            if (!File.Exists(Signal)) return false;
            if (Lock()) { Take(); return true; }
        }
        return false;
    }

    static bool Lock()
    {
        try { _lock = new FileStream(Path.Combine(AppConfig.Dir, "bridge.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); return true; }
        catch (IOException e) when (e.HResult == Locked) { return false; }
        catch { return true; }   // never a reason not to start
    }

    static bool Take() { try { if (!File.Exists(Signal)) return false; File.Delete(Signal); return true; } catch { return false; } }

    /// <summary>Calls back (on the UI thread) when Bridge was started a second time.</summary>
    public static void Watch(Action open)
    {
        if (_lock == null) return;
        void Look() { if (Take()) Dispatcher.UIThread.Post(open); }
        try
        {
            _watch = new FileSystemWatcher(AppConfig.Dir, Path.GetFileName(Signal));
            _watch.Created += (_, _) => Look(); _watch.Changed += (_, _) => Look();
            _watch.EnableRaisingEvents = true;
            Look();   // one that came while this Bridge was still starting
        }
        catch (Exception e) { Log.Write("one instance: " + e.Message); }
    }
}
