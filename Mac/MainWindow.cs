using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Bridge;

/// <summary>Bridge's window: first start, lock and the list of computers are pages in it; everything else lies over it as a card.</summary>
public partial class MainWindow : Window
{
    AppConfig cfg;
    readonly Action shutdown;
    readonly UiThread ui = new();
    readonly Panel page = new(), root = new();
    bool locked = true, exiting;
    public bool Locked => locked;
    /// <summary>The menu bar icon's menu has to be built again.</summary>
    public event Action MenuChanged;

    readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromSeconds(5) }, updateTimer = new() { Interval = TimeSpan.FromSeconds(8) };

    public MainWindow(AppConfig loaded, Action shutdown)
    {
        this.shutdown = shutdown;
        cfg = loaded ?? new AppConfig();
        if (loaded == null) Keychain.Fill(cfg);   // no settings file, but there may still be a password
        Title = "Bridge"; Width = 560; Height = 660; MinWidth = 500; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        root.Children.Add(page); Content = root;

        clip = new ClipSync(ui)
        {
            FilesArrived = (from, names) => Notifier.Show(Notes.Received(from, names.Select(PlainName).ToArray(), Files.Downloads())),
            PeerSilent = () => Notifier.Show(Notes.ClipSilent(PeerName)),
            Pulled = _ => Notifier.Show(Notes.Clipboard(PeerName)),
        };
        Notifier.Muted = () => cfg.MuteNotifications;
        Notifier.StreamOnScreen = () => StreamInFront;
        statusTimer.Tick += (_, _) => RefreshStatus();
        updateTimer.Tick += (_, _) => { updateTimer.Interval = TimeSpan.FromHours(1); if (UpdateCheckDue) _ = CheckForUpdates(false); };
        if (!Sys.Offline) updateTimer.Start();
        ShowPage();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && cards.Count > 0) { cards[^1].close(); e.Handled = true; }
            else if (e.Key == Key.W && Ui.Cmd(e.KeyModifiers)) { Close(); e.Handled = true; }
            else if (e.Key == Key.OemComma && Ui.Cmd(e.KeyModifiers)) { ShowSettings(); e.Handled = true; }
        };
    }

    /// <summary>A name sent by another computer is only a name, never a path.</summary>
    static string PlainName(string n) { n = n.Replace('\\', '/'); n = n[(n.LastIndexOf('/') + 1)..]; return n is "" or "." or ".." ? "_" : n; }

    // ---------------- window
    public void BringUp()
    {
        leavingFull = false;   // opened again before it was hidden
        MacSys.DockIcon(true);
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (!locked) { RefreshStatus(); if (!Sys.Offline) statusTimer.Start(); }
        lockBox?.Focus();
        ShowPending();
    }

    bool leavingFull;
    void HideAway()
    {
        statusTimer.Stop();
        if (!IsVisible || leavingFull) return;
        if (WindowState != WindowState.FullScreen) { Hide(); MacSys.DockIcon(false); return; }
        // hiding a full-screen window leaves its empty black Space on screen: back to a normal window first. Nothing tells when that
        // animation (under a second) is over, so wait a little longer than it takes
        leavingFull = true; WindowState = WindowState.Normal;
        DispatcherTimer.RunOnce(() => { if (leavingFull) { leavingFull = false; Hide(); MacSys.DockIcon(false); } }, TimeSpan.FromSeconds(1.5));
    }

    /// <summary>Once at the start of the app: the login item, and whether an update arrived.</summary>
    public void AtStart()
    {
        if (!string.IsNullOrEmpty(cfg.PassHash)) LoginItem.AtStart(cfg);
        if (cfg.Updating == null) return;
        if (Creaps.Updates.UpdateCheck.CompareVersions(Sys.Version, cfg.Updating) < 0) { failedUpdate = cfg.Updating; cfg.SkippedVersion = cfg.Updating; }   // not offered by itself again: it would fail the same way
        cfg.Updating = null; cfg.Save();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (exiting) return;
        if (e.CloseReason == WindowCloseReason.ApplicationShutdown || e.CloseReason == WindowCloseReason.OSShutdown) return;
        e.Cancel = true;
        if (!cfg.KeepInTray && !Streaming) { Quit(); return; }
        HideAway();
        if (!cfg.TrayHintShown && !locked) { cfg.TrayHintShown = true; cfg.Save(); Notifier.Show(Notes.InTray(BringUp)); }
    }

    public void Quitting() { exiting = true; Hotkey.Clear(); clip.Dispose(); NoteWindow.DismissAll(); }
    public void Quit() { Quitting(); shutdown?.Invoke(); }

    // ---------------- menu bar
    public string StatusLine => Streaming && current != null ? Loc.F("mac.status.streaming", current.Name) : "Bridge";

    public IEnumerable<(string text, Action act)> MenuItems()
    {
        if (Streaming && current != null)
        {
            yield return (Loc.T("mac.tray.panel") + "  " + Hotkey.Format(Hotkey.Get(cfg)), ShowPanel);
            yield return (Loc.T("panel.quit"), StopStream);
            yield return (null, null);
        }
        else if (!locked)
        {
            foreach (var c in Ordered().Take(6)) { var pc = c; yield return ((c.Favorite ? "★ " : "") + Loc.F("tray.connect", c.Name), () => _ = Connect(pc)); }
            if (cfg.Computers.Count > 0) yield return (null, null);
        }
        yield return (Loc.T("tray.open"), BringUp);
        if (!locked) { yield return (Loc.T("mac.tray.settings"), () => { BringUp(); ShowSettings(); }); yield return (Loc.T("main.lock"), Lock); }
        yield return (null, null);
        yield return (Loc.T("tray.exit"), Quit);
    }

    // ---------------- pages
    TextBox lockBox;

    void ShowPage()
    {
        page.Children.Clear(); lockBox = null; statusText = null;
        bool hasPassword = !string.IsNullOrEmpty(cfg.PassHash);
        page.Children.Add(Keychain.Last == Keychain.Result.Refused && !hasPassword ? RefusedPage() : !hasPassword ? SetupPage() : locked ? LockPage() : MainPage());
        MenuChanged?.Invoke();
    }

    static StackPanel Narrow(params Control[] children)
    {
        var p = Ui.Col(0, children); p.MaxWidth = 390; p.Margin = new Thickness(28); p.VerticalAlignment = VerticalAlignment.Center; return p;
    }

    static Image Logo(double size) => new() { Source = Pictures.App, Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Left };
    static TextBlock Error() => new() { Foreground = Ui.Res("Danger"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, IsVisible = false, Margin = new Thickness(0, 0, 0, 10) };
    static void Say(TextBlock t, string text, bool error = true) { t.Text = text; t.IsVisible = !string.IsNullOrEmpty(text); t.Foreground = Ui.Res(error ? "Danger" : "TextDim"); }
    static TextBox Secret() => new() { PasswordChar = '•', Margin = new Thickness(0, 4, 0, 12) };
    static Control Label(string text) => Ui.Text(text, 12.5, "TextDim");
    static Button Wide(Button b) { b.HorizontalAlignment = HorizontalAlignment.Stretch; b.Height = 38; return b; }

    /// <summary>macOS asked whether Bridge may read its keychain entry and the answer was no.</summary>
    Control RefusedPage() => Narrow(
        Ui.Text(Loc.T("mac.keychain.title"), 18, weight: FontWeight.SemiBold, wrap: true),
        Ui.Text(Loc.T("mac.keychain.text"), 13, "TextDim", margin: new Thickness(0, 10, 0, 20), wrap: true),
        Wide(Ui.Button(null, Loc.T("mac.keychain.retry"), () => { Keychain.Fill(cfg); ShowPage(); }, "accent")));

    Control SetupPage()
    {
        TextBox a = Secret(), b = Secret(); var err = Error();
        a.Name = "pw1"; b.Name = "pw2";
        Control Part(string text, bool there, string url)
        {
            var state = there ? (Control)Ui.Text("✓ " + Loc.T("mac.setup.found"), 12.5, "Green") : Ui.Button(null, Loc.T("mac.ml.get"), () => MacFiles.OpenUrl(url), "link");
            var g = Ui.Grid("*,Auto", "Auto", (Ui.Text(text, 12.5, wrap: true), 0, 0), (state, 1, 0)); g.ColumnSpacing = 12; g.Margin = new Thickness(0, 6, 0, 0); return g;
        }
        void Go()
        {
            var v = AppConfig.ValidatePassword(a.Text) ?? (a.Text != b.Text ? Loc.T("setup.mismatch") : null);
            if (v != null) { Say(err, v); return; }
            cfg.SetPassword(a.Text);
            if (!Keychain.Save(cfg)) { cfg.PassHash = cfg.PassSalt = null; Say(err, Loc.T("mac.keychain.save")); return; }
            cfg.Save();
            LoginItem.AtStart(cfg);
            locked = false; ShowPage(); RefreshStatus(); if (!Sys.Offline) statusTimer.Start();
        }
        var go = Wide(Ui.Button(null, Loc.T("setup.go"), Go, "accent"));
        a.KeyDown += (_, e) => { if (e.Key == Key.Return) b.Focus(); };
        b.KeyDown += (_, e) => { if (e.Key == Key.Return) Go(); };
        lockBox = a;
        return Narrow(Logo(64), Ui.Text(Loc.T("setup.welcome"), 22, weight: FontWeight.Bold, margin: new Thickness(0, 12, 0, 6)),
            Ui.Text(Loc.T(cfg.Computers.Count > 0 ? "mac.setup.again" : "setup.intro"), 13, "TextDim", margin: new Thickness(0, 0, 0, 18), wrap: true),
            Label(Loc.T("setup.pw")), a, Label(Loc.T("setup.pw2")), b, err,
            Ui.Card(Ui.Col(2, Ui.Text(Loc.T("mac.setup.parts"), 12, "TextDim", FontWeight.SemiBold), Part(Loc.T("mac.setup.ml"), Sys.FindMoonlight() != null, Links.Moonlight), Part(Loc.T("mac.setup.ts"), Sys.FindTailscale() != null, Links.Tailscale)), new Thickness(14, 12)),
            new Border { Height = 16 }, go);
    }

    int fails;
    Control LockPage()
    {
        var pw = Secret(); var err = Error(); Button go = null; pw.Name = "pw";
        async void Try()
        {
            if (cfg.CheckPassword(pw.Text)) { fails = 0; locked = false; ShowPage(); RefreshStatus(); if (!Sys.Offline) statusTimer.Start(); ShowPending(); return; }
            fails++; Say(err, Loc.T("pw.wrong")); pw.SelectAll();
            if (fails < 3) return;
            go.IsEnabled = pw.IsEnabled = false;
            await Task.Delay(Math.Min(fails, 10) * 400);
            go.IsEnabled = pw.IsEnabled = true; pw.Focus();
        }
        go = Wide(Ui.Button(null, Loc.T("lock.open"), Try, "accent"));
        pw.KeyDown += (_, e) => { if (e.Key == Key.Return && go.IsEnabled) Try(); };
        lockBox = pw;
        pw.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => pw.Focus());
        return Narrow(Logo(72), Ui.Text("Bridge", 24, weight: FontWeight.Bold, margin: new Thickness(0, 12, 0, 4)), Ui.Text(Loc.T("lock.prompt"), 13.5, "TextDim", margin: new Thickness(0, 0, 0, 12)), pw, err, go);
    }

    public void Lock()
    {
        while (cards.Count > 0) cards[^1].close();
        panel?.Close();
        locked = true; statusTimer.Stop(); ShowPage(); BringUp();
    }

    // ---------------- list of computers
    readonly Dictionary<Computer, Ellipse> dots = new();
    readonly Dictionary<Computer, bool> online = new();
    StackPanel list, notices;
    TextBlock statusText; Ellipse statusDot; Button streamButton;
    TailscaleState tailscale = TailscaleState.Ready;
    public enum TailscaleState { Ready, Missing, NotConnected }

    IEnumerable<Computer> Ordered() => cfg.Computers.OrderByDescending(c => c.Favorite).ThenByDescending(c => c.LastUsedTime ?? DateTime.MinValue).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase);

    static string Friendly(DateTime d)
    {
        var local = d.ToLocalTime();
        if (local.Date == DateTime.Today) return Loc.F("date.today", local.ToString("HH:mm"));
        if (local.Date == DateTime.Today.AddDays(-1)) return Loc.F("date.yesterday", local.ToString("HH:mm"));
        return local.ToString(Loc.T("date.format"), Loc.Culture);
    }

    static Ellipse Dot(double size = 9) => new() { Width = size, Height = size, Fill = Ui.Res("TextDim"), VerticalAlignment = VerticalAlignment.Center };

    Control MainPage()
    {
        statusDot = Dot(); statusText = Ui.Text("", 14);
        streamButton = Ui.Button(null, Loc.T("mac.connected.panel"), ShowPanel, "link");
        var help = Ui.Button("\uE897", null, ShowHelp, "icon", Loc.T("mac.help"));
        var title = Ui.Grid("*,Auto", "Auto", (Ui.Text("Bridge", 28, weight: FontWeight.Bold), 0, 0), (help, 1, 0));
        var line = Ui.Grid("Auto,*,Auto", "Auto", (statusDot, 0, 0), (statusText, 1, 0), (streamButton, 2, 0)); line.ColumnSpacing = 10;
        notices = Ui.Col(10); list = Ui.Col(10);
        var head = Ui.Col(6, title, line, Ui.Text(Loc.T("mac.status.sub"), 12.5, "TextDim", margin: new Thickness(19, 0, 0, 10)), notices,
            Ui.Text(Loc.T("main.mycomputers"), 12.5, "TextDim", FontWeight.SemiBold, new Thickness(0, 10, 0, 4)));
        var add = Ui.Button("\uE710", Loc.T("main.add"), () => AddComputer(null), "accent"); add.HorizontalAlignment = HorizontalAlignment.Stretch;
        Button set = Ui.Button(null, Loc.T("main.settings"), ShowSettings), lck = Ui.Button(null, Loc.T("main.lock"), Lock);
        foreach (var b in new[] { add, set, lck }) { b.Height = 40; b.FontWeight = FontWeight.SemiBold; }
        set.MinWidth = lck.MinWidth = 104;
        var buttons = Ui.Grid("*,Auto,Auto", "Auto", (add, 0, 0), (set, 1, 0), (lck, 2, 0)); buttons.ColumnSpacing = 10;
        var hint = Ui.Text(Loc.F("main.hint", "⌃⌥⇧Q", "⌃⌥⇧X", "⌃⌥⇧Z"), 11.5, "TextDim", margin: new Thickness(0, 10, 0, 0));
        var g = Ui.Grid("*", "Auto,*,Auto", (head, 0, 0), (new ScrollViewer { Content = list, Margin = new Thickness(0, 0, 0, 12) }, 0, 1), (Ui.Col(0, buttons, hint), 0, 2));
        g.Margin = new Thickness(22, 16, 22, 16);
        RebuildList(); ShowStatus();
        return g;
    }

    void RebuildList()
    {
        if (list == null) return;
        list.Children.Clear(); dots.Clear();
        foreach (var c in Ordered()) list.Children.Add(Card(c));
        if (cfg.Computers.Count == 0) list.Children.Add(Ui.Text(Loc.T("main.empty"), 13.5, "TextDim", margin: new Thickness(0, 6), wrap: true));
        MenuChanged?.Invoke();
    }

    Control Card(Computer c)
    {
        var dot = dots[c] = Dot(10); dot.Fill = Ui.Res(online.GetValueOrDefault(c) ? "Green" : "TextDim");
        var last = c.LastUsedTime;
        string subText = c.Address + (last.HasValue ? "   ·   " + Loc.F("card.last", Friendly(last.Value)) : "");
        var sub = Ui.Text(subText, 12, "TextDim");
        var go = Ui.Button(null, Loc.T("card.connect"), () => _ = Connect(c), "accent"); go.Height = 36; go.MinWidth = 96;
        var more = Ui.Button("\uE712", null, null); more.Height = 36; more.Width = 44; more.Padding = default; ((GlyphIcon)more.Content).Brush = Ui.Res("Text"); ((GlyphIcon)more.Content).Size = 18;
        var menu = new ContextMenu { Placement = PlacementMode.BottomEdgeAlignedRight, PlacementTarget = more };
        void M(string text, Action act) { var i = new MenuItem { Header = text }; i.Click += (_, _) => act(); menu.Items.Add(i); }
        M(Loc.T(c.Favorite ? "card.unfav" : "card.fav"), () => { c.Favorite = !c.Favorite; cfg.Save(); RebuildList(); });
        menu.Items.Add(new Separator());
        M(Loc.T("card.full"), () => _ = Connect(c, "fullscreen")); M(Loc.T("card.window"), () => _ = Connect(c, "windowed"));
        menu.Items.Add(new Separator());
        M(Loc.T("card.sendfiles"), () => _ = PickAndSend(c, false)); M(Loc.T("card.sendfolder"), () => _ = PickAndSend(c, true));
        menu.Items.Add(new Separator());
        M(Loc.T("card.pairagain"), () => AddComputer(c));
        M(Loc.T("card.remove"), async () => { if (await Ask(Loc.F("card.remove.ask", c.Name), null, Loc.T("card.remove"), true)) { cfg.Computers.Remove(c); cfg.Save(); RebuildList(); } });
        more.Click += (_, _) => menu.Open();
        var name = Ui.Row(6, Ui.Text(c.Name, 15.5, weight: FontWeight.SemiBold)); if (c.Favorite) name.Children.Insert(0, Ui.Text("★", 14, "Warn"));
        var g = Ui.Grid("Auto,*,Auto,Auto", "Auto", (dot, 0, 0), (Ui.Col(3, name, sub), 1, 0), (more, 2, 0), (go, 3, 0)); g.ColumnSpacing = 10;
        ((Control)g.Children[1]).VerticalAlignment = VerticalAlignment.Center; ((Control)g.Children[1]).Margin = new Thickness(4, 0, 0, 0);
        var card = Ui.Card(g, new Thickness(16, 14)); card.BorderThickness = new Thickness(1.5); card.BorderBrush = Brushes.Transparent; card.Tag = c;
        card.ContextMenu = menu;
        card.DoubleTapped += (_, e) => { if (e.Source is not Button) _ = Connect(c); };
        // drop files or folders on the card to send them to that computer
        DragDrop.SetAllowDrop(card, true);
        void Hot(bool on) { card.BorderBrush = on ? Ui.Res("Accent") : Brushes.Transparent; card.Background = Ui.Res(on ? "Bg2" : "Bg1"); sub.Text = on ? Loc.F("mac.drop", c.Name) : subText; }
        card.AddHandler(DragDrop.DragOverEvent, (_, e) => { bool files = e.DataTransfer.Contains(DataFormat.File); e.DragEffects = files ? DragDropEffects.Copy : DragDropEffects.None; if (files) Hot(true); e.Handled = true; });
        card.AddHandler(DragDrop.DragLeaveEvent, (_, _) => Hot(false));
        card.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            Hot(false); e.Handled = true;
            var paths = e.DataTransfer.TryGetFiles()?.Select(f => Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(f)).Where(p => p != null).ToArray();
            if (paths is { Length: > 0 }) SendFiles(c, paths);
        });
        return card;
    }

    /// <summary>First line and notices, from what is known right now.</summary>
    void ShowStatus()
    {
        if (statusText == null) return;
        bool ml = Sys.FindMoonlight() != null;
        statusText.Text = Streaming && current != null ? Loc.F("mac.status.streaming", current.Name) : Loc.T(ml ? "mac.status.ready" : "mac.status.nomoonlight");
        statusDot.Fill = Ui.Res(ml ? "Green" : "Warn");
        streamButton.IsVisible = Streaming;
        notices.Children.Clear();
        if (!ml) notices.Children.Add(Notice(Loc.T("mac.ml.missing"), Loc.T("mac.ml.get"), () => MacFiles.OpenUrl(Links.Moonlight)));
        if (tailscale != TailscaleState.Ready)
        {
            bool missing = tailscale == TailscaleState.Missing;
            notices.Children.Add(Notice(Loc.T(missing ? "main.ts.missing" : "main.ts.off"), Loc.T(missing ? "main.ts.install" : "main.ts.open"), () =>
            {
                if (missing) { MacFiles.OpenUrl(Links.Tailscale); return; }
                var app = Sys.FindTailscale() ?? ""; int i = app.IndexOf(".app/", StringComparison.Ordinal);
                if (i > 0) MacFiles.OpenApp(app[..(i + 4)]);
                _ = Tell(Loc.T("ts.title"), Loc.T("ts.howto"));
            }));
        }
    }

    static Control Notice(string text, string button, Action act)
    {
        var b = Ui.Button(null, button, act, "accent"); b.MinWidth = 88;
        var g = Ui.Grid("4,*,Auto", "Auto", (new Border { Background = Ui.Res("Warn") }, 0, 0), (Ui.Text(text, 12.5, margin: new Thickness(14, 12), wrap: true), 1, 0), (b, 2, 0));
        b.Margin = new Thickness(0, 0, 14, 0);
        return Ui.Card(g);
    }

    bool refreshing;
    async void RefreshStatus()
    {
        if (refreshing || locked || !IsVisible) return;
        refreshing = true;
        try
        {
            var comps = cfg.Computers.ToList();
            var (on, ts) = await Task.Run(() =>
            {
                var o = comps.AsParallel().ToDictionary(c => c, c => Sys.TcpOpen(c.Address, Sys.StreamPort, 900));
                return (o, Sys.LocalIPv4().Any(Sys.IsTailscale) ? TailscaleState.Ready : Sys.FindTailscale() == null ? TailscaleState.Missing : TailscaleState.NotConnected);
            });
            foreach (var (c, v) in on) { online[c] = v; if (dots.TryGetValue(c, out var d)) d.Fill = Ui.Res(v ? "Green" : "TextDim"); }
            tailscale = ts; ShowStatus();
        }
        catch (Exception e) { Log.Write("status: " + e.Message); }
        finally { refreshing = false; }
    }

    // ---------------- cards over the page
    readonly List<(Control layer, Action close)> cards = new();

    /// <summary>Shows a card over the page. Returns what closes it.</summary>
    Action Overlay(Control content, double width, Action closed = null, bool light = true)
    {
        var card = new Border { Background = Ui.Res("Bg1"), BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(24, 20), MaxWidth = width, Margin = new Thickness(20), VerticalAlignment = VerticalAlignment.Center, Child = content };
        var shade = new Border { Background = new SolidColorBrush(Color.FromArgb(170, 8, 9, 12)) };
        var layer = new Panel { Children = { shade, card } };
        bool done = false;
        void Close_() { if (done) return; done = true; cards.RemoveAll(x => x.layer == layer); root.Children.Remove(layer); closed?.Invoke(); }
        if (light) shade.PointerPressed += (_, _) => Close_();
        cards.Add((layer, Close_)); root.Children.Add(layer);
        return Close_;
    }

    public Task<bool> Ask(string title, string text, string ok, bool danger = false, bool cancel = true)
    {
        var done = new TaskCompletionSource<bool>(); bool yes = false; Action close = null;
        var b = Ui.Button(null, ok, () => { yes = true; close(); }, danger ? "danger" : "accent"); b.MinWidth = 96;
        var no = Ui.Button(null, Loc.T("mac.cancel"), () => close()); no.MinWidth = 96; no.IsVisible = cancel;
        var row = Ui.Row(10, no, b); row.HorizontalAlignment = HorizontalAlignment.Right; row.Margin = new Thickness(0, 20, 0, 0);
        var col = Ui.Col(8, Ui.Text(title, 15.5, weight: FontWeight.SemiBold, wrap: true));
        if (text != null) col.Children.Add(Ui.Text(text, 13, "TextDim", wrap: true));
        col.Children.Add(row);
        close = Overlay(col, 440, () => done.TrySetResult(yes));
        return done.Task;
    }

    /// <summary>A message; its first paragraph is the title when none is given.</summary>
    Task Tell(string title, string text)
    {
        if (title == null) { var i = text.IndexOf("\n\n", StringComparison.Ordinal); title = i < 0 ? text : text[..i]; text = i < 0 ? null : text[(i + 2)..]; }
        return Ask(title, text, Loc.T("mac.ok"), cancel: false);
    }

    // ---------------- add a computer
    void AddComputer(Computer replace)
    {
        Action close = null; string scanned = replace?.Name; bool busy = false, gone = false;
        var found = new ListBox { Height = 132, Background = Ui.Res("Bg2"), CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 4, 0, 12) };
        var searching = Ui.Text(Loc.T("add.searching"), 13, "TextDim", margin: new Thickness(12, 14, 0, 0)); searching.VerticalAlignment = VerticalAlignment.Top; searching.IsHitTestVisible = false;
        var addr = new TextBox { Text = replace?.Address ?? "", Margin = new Thickness(0, 4, 0, 12), Name = "addr" }; var pw = Secret(); pw.Name = "pw"; var state = Error();
        found.SelectionChanged += (_, _) => { if (found.SelectedItem is ListBoxItem { Tag: Found f }) { addr.Text = f.Address; scanned = f.Name; pw.Focus(); } };
        addr.TextChanged += (_, _) => { if (found.SelectedItem is not ListBoxItem { Tag: Found f } || f.Address != addr.Text) scanned = replace != null && addr.Text == replace.Address ? replace.Name : null; };
        Button go = null;
        async void Go()
        {
            var host = (addr.Text ?? "").Trim(); var pass = pw.Text ?? "";
            if (host.Length == 0) { Say(state, Loc.T("add.needaddr")); return; }
            if (pass.Length == 0) { Say(state, Loc.T("add.needpw")); return; }
            busy = true; go.IsEnabled = addr.IsEnabled = pw.IsEnabled = found.IsEnabled = false;
            var known = scanned; string error, name = known;
            try
            {
                (error, name) = await Task.Run(() =>
                {
                    var e = Sys.Pair(host, pass, m => Dispatcher.UIThread.Post(() => { if (busy) Say(state, m, false); }));
                    return (e, e == null && (known == null || known == host) ? Sys.ServerName(host) ?? host : known);
                });
            }
            catch (Exception e) { error = Loc.F("add.error", e.GetBaseException().Message); }
            busy = false; go.IsEnabled = addr.IsEnabled = pw.IsEnabled = found.IsEnabled = true;
            if (gone) return;   // closed meanwhile: nothing is added
            if (error != null) { Say(state, error); return; }
            var c = replace ?? cfg.Computers.FirstOrDefault(x => string.Equals(x.Address, host, StringComparison.OrdinalIgnoreCase));
            if (c == null) cfg.Computers.Add(c = new Computer());
            c.Address = host; c.Name = name;
            cfg.Save(); close(); RebuildList(); BringUp();
        }
        go = Ui.Button(null, Loc.T("add.go"), Go, "accent"); go.MinWidth = 96;
        foreach (var t in new[] { addr, pw }) t.KeyDown += (_, e) => { if (e.Key == Key.Return && go.IsEnabled) Go(); };
        var row = Ui.Row(10, Ui.Button(null, Loc.T("mac.cancel"), () => close()), go); row.HorizontalAlignment = HorizontalAlignment.Right; row.Margin = new Thickness(0, 8, 0, 0);
        close = Overlay(Ui.Col(0, Ui.Text(Loc.T("main.add"), 19, weight: FontWeight.SemiBold), Ui.Text(Loc.T("add.intro"), 12.5, "TextDim", margin: new Thickness(0, 6, 0, 14), wrap: true),
            Label(Loc.T("add.found")), new Panel { Children = { found, searching } }, Label(Loc.T("add.address")), addr, Label(Loc.T("add.pw")), pw, state, row), 460, () => { busy = false; gone = true; }, light: false);
        if (replace != null) pw.Focus();
        _ = Scan();
        async Task Scan()
        {
            List<Found> l; try { l = await Task.Run(Sys.Scan); } catch (Exception e) { Log.Write("scan: " + e.Message); l = new(); }
            searching.IsVisible = l.Count == 0; searching.Text = Loc.T("add.none");
            foreach (var f in l) found.Items.Add(new ListBoxItem { Tag = f, Content = Ui.Text(f.ToString(), 13.5), Padding = new Thickness(10, 7) });
        }
    }
}

/// <summary>Official pages; Bridge never downloads or installs these itself.</summary>
public static class Links
{
    public const string Moonlight = "https://github.com/moonlight-stream/moonlight-qt/releases/latest", Tailscale = "https://tailscale.com/download/mac";
}

public static class Pictures
{
    static Avalonia.Media.Imaging.Bitmap app;
    public static Avalonia.Media.Imaging.Bitmap App
    {
        get
        {
            if (app != null) return app;
            using var s = Avalonia.Platform.AssetLoader.Open(new Uri("avares://Bridge/Assets/Bridge-512.png"));
            return app = Avalonia.Media.Imaging.Bitmap.DecodeToWidth(s, 256);
        }
    }
}
