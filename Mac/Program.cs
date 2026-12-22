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
        return Build().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder Build() => AppBuilder.Configure<App>().UsePlatformDetect();
}
