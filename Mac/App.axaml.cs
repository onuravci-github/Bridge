using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Bridge;

public partial class App : Application
{
    MainWindow main;
    TrayIcon tray;

    readonly NativeMenuItem menuSettings = new(), menuUpdates = new(), menuHelp = new();

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        // the app's own menu at the top left of the screen. Avalonia looks for it only once, right after this method; later it would
        // show "About Avalonia" instead. The object stays the same, only its texts change with the language
        menuSettings.Click += (_, _) => { main?.BringUp(); main?.ShowSettings(); };
        menuUpdates.Click += (_, _) => main?.CheckFromMenu();
        menuHelp.Click += (_, _) => { main?.BringUp(); main?.ShowHelp(); };
        MenuTexts();
        NativeMenu.SetMenu(this, new NativeMenu { menuSettings, menuUpdates, menuHelp });
    }

    void MenuTexts() { menuSettings.Header = Loc.T("mac.tray.settings"); menuUpdates.Header = Loc.T("upd.check"); menuHelp.Header = Loc.T("mac.help"); }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime life)
        {
            Dispatcher.UIThread.UnhandledException += (_, e) => { Log.Write("ui: " + e.Exception); e.Handled = true; };
            TaskScheduler.UnobservedTaskException += (_, e) => { Log.Write("task: " + e.Exception); e.SetObserved(); };
            life.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            bool hidden = life.Args?.Contains("--tray") == true;
            Log.Write("Bridge " + Sys.Version + " for Mac, macOS " + Environment.OSVersion.Version);
            main = new MainWindow(AppConfig.Load(), () => { tray?.Dispose(); life.Shutdown(); });
            main.MenuChanged += BuildMenu;
            BuildMenu();
            main.AtStart();
            OneInstance.Watch(main.BringUp);   // started a second time: show this one
            MacNative.WatchKeyboardLayout(main.RegisterPanelKey);   // the shortcut's letter may be on another key now
            // at login: ask for the password a moment later, so it isn't forgotten in the menu bar
            if (hidden) DispatcherTimer.RunOnce(main.BringUp, TimeSpan.FromSeconds(4)); else main.BringUp();
            // a click on the Dock icon while the window is hidden
            if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime act) act.Activated += (_, e) => { if (e.Kind == ActivationKind.Reopen) main.BringUp(); };
            life.ShutdownRequested += (_, e) => main.Quitting();
        }
        base.OnFrameworkInitializationCompleted();
    }

    static NativeMenuItem Item(string text, Action act) { var i = new NativeMenuItem(text); i.Click += (_, _) => act(); return i; }

    /// <summary>
    /// The menu bar icon's one and only menu. Avalonia ties the icon to the menu it has when it is attached and ends the app when it
    /// is given another one later ("The menu being updated does not match"): so it is set before SetIcons, then only its items change.
    /// </summary>
    readonly NativeMenu trayMenu = new();
    public NativeMenu TrayMenu => trayMenu;

    void BuildMenu()
    {
        trayMenu.Items.Clear();
        foreach (var (text, act) in main.MenuItems()) if (text == null) trayMenu.Add(new NativeMenuItemSeparator()); else trayMenu.Add(Item(text, act));
        if (tray == null)
        {
            using var s = AssetLoader.Open(new Uri("avares://Bridge/Assets/menubar.png"));
            tray = new TrayIcon { Icon = new WindowIcon(s), ToolTipText = main.StatusLine, Menu = trayMenu };
            MacOSProperties.SetIsTemplateIcon(tray, true);
            if (!MacSys.Mac) tray.Clicked += (_, _) => main.BringUp();
            TrayIcon.SetIcons(this, new TrayIcons { tray });
        }
        tray.ToolTipText = main.StatusLine;
        MenuTexts();
    }
}
