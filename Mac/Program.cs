using Avalonia;

namespace Bridge;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        MacSys.Setup();
#if LOCAL_TESTS
        if (MacTests.TryRun(args, out int code)) return code;
#endif
        Loc.Init(AppConfig.PeekLanguage());
        if (!OneInstance.First(quiet: args.Contains("--tray"))) return 0;
        // a Mac app has no console: what ends it has to be readable in the log afterwards
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("fatal: " + e.ExceptionObject);
        try { return Build().StartWithClassicDesktopLifetime(args); }
        catch (Exception e) { Log.Write("fatal: " + e); Console.Error.WriteLine(e); return 1; }
    }

    public static AppBuilder Build() => AppBuilder.Configure<App>().UsePlatformDetect();
}
