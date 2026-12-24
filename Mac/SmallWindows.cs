using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Bridge;

/// <summary>A small window without a frame that lies above everything, also above a full-screen picture.</summary>
public abstract class FloatWindow : Window
{
    protected const double Shadow = 18;   // room around the card for its shadow
    protected readonly Border Box = new() { Margin = new Thickness(Shadow), CornerRadius = new CornerRadius(12), Background = Ui.Res("Bg1"), BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(1), BoxShadow = BoxShadows.Parse("0 5 16 0 #90000000") };

    protected FloatWindow()
    {
        Title = "Bridge"; WindowDecorations = WindowDecorations.None; CanResize = false; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
        Background = Brushes.Transparent; TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        WindowStartupLocation = WindowStartupLocation.Manual; Content = Box;
        MacSys.Float(this);   // before it is shown, or macOS may leave the full-screen picture for it; showing resets the level
        Opened += (_, _) => { MacSys.Float(this); Place(); };
    }

    /// <summary>Sets the window to exactly what the card needs (SizeToContent can't be trusted without a frame).</summary>
    protected void Fit(double maxWidth = double.PositiveInfinity)
    {
        // everything inside may have changed: without this the old size would be kept
        void Again(Control c) { foreach (var k in Avalonia.VisualTree.VisualExtensions.GetVisualChildren(c).OfType<Control>()) Again(k); c.InvalidateMeasure(); }
        Again(Box);
        Box.Measure(new Size(maxWidth, double.PositiveInfinity));
        Width = Math.Ceiling(Box.DesiredSize.Width); Height = Math.Ceiling(Box.DesiredSize.Height);
    }

    protected abstract void Place();
    /// <summary>right, bottom: which edges; margins in points from the usable area to the card.</summary>
    protected void Corner(bool right, bool bottom, double mx, double my, bool wholeScreen = false)
    {
        var s = Screens.Primary ?? Screens.All.FirstOrDefault(); if (s == null) return;
        var a = wholeScreen ? s.Bounds : s.WorkingArea; double k = DesktopScaling;
        double x = right ? a.Right - (Width - Shadow + mx) * k : a.X + (mx - Shadow) * k, y = bottom ? a.Bottom - (Height - Shadow + my) * k : a.Y + (my - Shadow) * k;
        Position = new PixelPoint((int)x, (int)y);
    }
}

/// <summary>Thin row of icons during a stream. Choices open inside the panel itself, so nothing can end up behind the picture.</summary>
public sealed class StreamPanel : FloatWindow
{
    readonly MainWindow main; readonly StackPanel options = Ui.Col(1); readonly TextBlock hint = Ui.Text("", 12, "TextDim", margin: new Thickness(10, 2, 10, 4));
    string open, title;

    public StreamPanel(MainWindow main, Action back)
    {
        this.main = main; ShowActivated = true; var cfg = main.Settings;
        var bar = Ui.Row(2);
        void Add(Button b, string text) { b.PointerEntered += (_, _) => { if (open == null) hint.Text = text; }; b.PointerExited += (_, _) => { if (open == null) hint.Text = title; }; Avalonia.Automation.AutomationProperties.SetName(b, text); bar.Children.Add(b); }
        Button Icon(string glyph, Action act) { var b = Ui.Button(glyph, null, act, "icon"); b.Width = 40; b.Height = 36; b.Foreground = Ui.Res("Text"); return b; }
        void Leave(Action act) { Close(); act(); }
        bool win = main.InWindow; hint.Text = title = main.StreamTitle;
        Add(Icon(win ? "\uE740" : "\uE73F", () => Leave(main.SwitchWindow)), Loc.T(win ? "panel.tofull" : "panel.towindow"));
        Add(Icon("\uE9D2", () => Leave(main.ToggleStats)), Loc.T("panel.stats"));
        Add(Icon("\uE898", () => Leave(() => _ = main.PickAndSend(null, false))), Loc.T("panel.send"));
        Add(Icon("\uE896", () => Leave(main.ReceiveFiles)), Loc.T("panel.receive"));
        bar.Children.Add(Ui.Divider(4));
        int qi = Math.Max(0, Array.IndexOf(Sys.Profiles, cfg.Quality));
        var quality = Ui.Button(null, Bridge.Theme.QualityShort()[qi] + "  ▾", null, "ghost"); quality.Height = 36; quality.FontWeight = FontWeight.SemiBold; quality.Foreground = Ui.Res("Text");
        quality.Click += (_, _) => Options("quality", () =>
        {
            var l = Bridge.Theme.QualityItems().Select((t, i) => (t, i == qi, (Action)(() => { cfg.Quality = Sys.Profiles[i]; cfg.Save(); main.ClearCap(); main.Reopen(); }))).ToList();
            if (main.HasDropCap) l.Add((Loc.T("panel.liftcap"), false, () => { main.ClearCap(); main.Reopen(); }));
            return l;
        });
        Add(quality, Loc.T("panel.quality"));
        // monitors of the other computer: the picked one becomes its main monitor for the stream, and the picture opens again with it
        Add(Icon("\uE7F4", PickScreen), Loc.T("panel.screen"));
        Add(Icon(cfg.AudioOnHost ? "\uE7F5" : "\uE767", () => Options("audio", () => new() { (Loc.T("panel.audio.menu.here"), !cfg.AudioOnHost, () => Audio(false)), (Loc.T("panel.audio.menu.both"), cfg.AudioOnHost, () => Audio(true)) })), Loc.T(cfg.AudioOnHost ? "panel.audio.both" : "panel.audio.here"));
        Add(Icon("\uE765", () => Options("keys", () => MainWindow.KeyModes.Select((id, i) => (AppConfig.SystemKeyNames[i], cfg.SystemKeys == id, (Action)(() => { if (cfg.SystemKeys == id) return; cfg.SystemKeys = id; cfg.Save(); main.Reopen(); }))).ToList())), Loc.T("set.keys"));
        bar.Children.Add(Ui.Divider(4));
        var quit = Icon("\uE711", () => Leave(main.StopStream)); quit.Classes.Add("quit"); Add(quit, Loc.T("panel.quit"));
        void Audio(bool both) { if (cfg.AudioOnHost == both) return; cfg.AudioOnHost = both; cfg.Save(); main.Reopen(); }

        options.Margin = new Thickness(0, 4, 0, 4);
        Box.Padding = new Thickness(5); Box.Child = Ui.Col(0, bar, hint, options);
        KeyDown += (_, e) => { if (e.Key != Key.Escape) return; if (open != null) Shut(); else { Close(); back(); } };
        Deactivated += (_, _) => Dispatcher.UIThread.Post(Close);
        Fit();
    }

    /// <summary>Self-test: open one of the lists.</summary>
    public void OpenForTest(string which) => ((StackPanel)((StackPanel)Box.Child).Children[0]).Children.OfType<Button>().ElementAt(which == "quality" ? 4 : which == "screen" ? 5 : which == "audio" ? 6 : 7).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    void Shut() { open = null; options.Children.Clear(); hint.Text = title; Fit(); Place(); }

    void Options(string id, Func<List<(string text, bool on, Action act)>> items)
    {
        if (open == id) { Shut(); return; }
        open = id; Fill(items());
    }

    void Fill(List<(string text, bool on, Action act)> items)
    {
        options.Children.Clear(); hint.Text = Loc.T(open switch { "quality" => "panel.quality", "screen" => "panel.screen", "keys" => "set.keys", _ => "set.audio" });
        foreach (var (text, on, act) in items)
        {
            var b = new Button { Content = Ui.Row(8, new Panel { Width = 16, Children = { Ui.Icon(on ? "\uE73E" : "", 14, "Accent") } }, Ui.Text(text, 13, act == null ? "TextDim" : "Text")) };
            b.Classes.Add("option"); b.IsHitTestVisible = act != null;
            if (act != null) b.Click += (_, _) => { Close(); act(); main.FocusStream(); };
            options.Children.Add(b);
        }
        Fit(); Place();
    }

    async void PickScreen()
    {
        if (open == "screen") { Shut(); return; }
        open = "screen"; options.Children.Clear();
        var ip = main.PeerIp;
        var l = Sys.Offline ? new List<int[]> { new[] { 1, 2560, 1440, 1 }, new[] { 2, 1920, 1080, 0 } } : await Task.Run(() => ip == null ? null : ClipSync.GetScreens(ip));
        if (open != "screen" || !IsVisible) return;
        Fill(l == null ? new() { (Loc.T("panel.screen.old"), false, null) }
            : l.Select(m => (Loc.F("panel.screen.item", m[0], m[1], m[2]), m[3] == 1, (Action)(() => { if (m[3] != 1) main.SwitchScreen(m[0]); }))).ToList());
    }

    protected override void Place() => Corner(false, false, 16, 16);
}

/// <summary>Bridge's own simple stream info (top right). Moonlight's detailed overlay stays on ⌃⌥⇧S. A click closes it.</summary>
public sealed class StatsWindow : FloatWindow
{
    readonly LinkStats link; readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly TextBlock head = Ui.Text("", 14.5, weight: FontWeight.SemiBold), delay = Ui.Text(""), data = Ui.Text(""), route = Ui.Text("");
    const string Yellow = "#FFC43D";

    public StatsWindow(string host, string picture)
    {
        link = new LinkStats(host); Opacity = 0.94;
        Box.Padding = new Thickness(16, 13); Box.Child = Ui.Col(7, head, delay, data, Ui.Text(Loc.F("stats.picture", picture)), route); Box.Width = 262 + 2;
        PointerPressed += (_, _) => Close();
        timer.Tick += (_, _) => Tick(); timer.Start(); Tick(); Fit();
        Closed += (_, _) => { timer.Stop(); link.Dispose(); };
    }

    void Tick()
    {
        link.Tick(); int p = link.PingMs; var yellow = Brush.Parse(Yellow);
        var c = p < 0 ? Ui.Res("TextDim") : p <= 40 ? Ui.Res("Green") : p <= 90 ? yellow : Ui.Res("Danger");
        head.Text = "● " + Loc.T(p < 0 ? "stats.measuring" : p <= 40 ? "stats.good" : p <= 90 ? "stats.ok" : "stats.slow"); head.Foreground = c;
        delay.Text = Loc.F("stats.delay", p < 0 ? "—" : p + " ms"); delay.Foreground = c;
        data.Text = Loc.F("stats.data", link.Mbps < 0 ? "—" : link.Mbps.ToString("0.0", Loc.Culture) + " Mbps");
        route.Text = Loc.F("stats.route", link.RouteText); route.Foreground = link.Relayed ? yellow : Ui.Res("Text");
    }

    protected override void Place() => Corner(true, false, 16, 16);
}

/// <summary>Small box while files go out: name, bar, speed, time left. Doesn't take the focus from the stream.</summary>
public sealed class TransferWindow : FloatWindow
{
    static readonly List<TransferWindow> open = new();
    /// <summary>What the boxes on screen need at the bottom right; notifications go above them.</summary>
    public static double Room => open.Sum(w => w.Height - 2 * Shadow + 10);
    public Action Cancelled;
    readonly TextBlock title, file = Ui.Text(" ", 13, "TextDim"), info = Ui.Text(" ", 12, "TextDim");
    readonly ProgressBar bar = new() { Minimum = 0, Maximum = 1, Margin = new Thickness(0, 4) };
    readonly Stopwatch clock = Stopwatch.StartNew(); long lastShown = -1000; bool finished;

    public TransferWindow(string target)
    {
        title = Ui.Text(Loc.F("files.sending", target), 13, weight: FontWeight.SemiBold);
        var close = Ui.Button("\uE711", null, () => { if (!finished) Cancelled?.Invoke(); Close(); }, "icon"); close.Width = close.Height = 28; ((GlyphIcon)close.Content).Size = 13;
        Box.Padding = new Thickness(16, 10, 10, 12); Box.Width = 350;
        Box.Child = Ui.Col(3, Ui.Grid("*,Auto", "Auto", (title, 0, 0), (close, 1, 0)), file, bar, info);
        foreach (var c in new Control[] { file, bar, info }) c.Margin = new Thickness(c.Margin.Left, c.Margin.Top, 6, c.Margin.Bottom);
        Fit();
        Opened += (_, _) => { open.Add(this); All(); }; Closed += (_, _) => { open.Remove(this); All(); };
        static void All() { foreach (var w in open) w.Place(); NoteWindow.Restack(); }
    }

    static string Size(long b) => b >= 1L << 30 ? (b / (double)(1L << 30)).ToString("0.0", Loc.Culture) + " GB" : b >= 1L << 20 ? (b / (double)(1L << 20)).ToString("0.0", Loc.Culture) + " MB" : Math.Max(1, b / 1024) + " KB";

    /// <summary>Called from the sending thread; shown at most 6 times a second.</summary>
    public void Report(string name, long done, long total)
    {
        var now = clock.ElapsedMilliseconds;
        if (total > 0 && done < total && now - lastShown < 160) return;
        lastShown = now;
        Dispatcher.UIThread.Post(() =>
        {
            if (finished) return;
            file.Text = name; if (total <= 0) { info.Text = " "; return; }
            bar.Value = done / (double)total;
            double secs = clock.Elapsed.TotalSeconds, rate = secs > 0.5 ? done / secs : 0;
            var left = rate > 0 ? TimeSpan.FromSeconds((total - done) / rate) : TimeSpan.Zero;
            info.Text = Size(done) + " / " + Size(total) + (rate > 0 ? "   ·   " + Loc.F("files.rate", Size((long)rate)) + "   ·   " + (left.TotalMinutes >= 1 ? Loc.F("files.left.min", (int)left.TotalMinutes, left.Seconds) : Loc.F("files.left.sec", left.Seconds)) : "");
        });
    }

    /// <summary>null = done, "" = cancelled, else the error to show.</summary>
    public void Finish(string error)
    {
        finished = true;
        if (error == "") { Close(); return; }
        if (error == null)
        {
            bar.Value = 1; title.Text = "✓ " + Loc.T("files.sent"); title.Foreground = Ui.Res("Green");
            info.Text = Loc.F("files.sent.info", clock.Elapsed.TotalSeconds.ToString("0.0", Loc.Culture));
            DispatcherTimer.RunOnce(Close, TimeSpan.FromSeconds(4)); return;
        }
        title.Text = Loc.T("files.failed"); title.Foreground = Ui.Res("Danger"); bar.IsVisible = info.IsVisible = false;
        file.TextWrapping = TextWrapping.Wrap; file.Text = error.StartsWith(Loc.T("files.failed.detail").Split('\n')[0]) ? error[(error.IndexOf('\n') + 1)..].Trim() : error.Replace("\n\n", "\n");
        Fit(); Place();
    }

    protected override void Place() { int i = Math.Max(0, open.IndexOf(this)); Corner(true, true, 16, 16 + open.Take(i).Sum(w => w.Height - 2 * Shadow + 10)); }
}

/// <summary>
/// Bridge's notifications: bottom right, above the Dock, like those of the other Creaps apps. They never take the focus, stack, wait
/// while the mouse is on them and go away by themselves.
/// </summary>
public sealed class NoteWindow : FloatWindow
{
    static readonly List<NoteWindow> shown = new();
    public static IReadOnlyList<NoteWindow> All => shown;
    public readonly Note Note;
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(15) }; readonly Stopwatch clock = Stopwatch.StartNew();
    readonly bool animate = Notifier.Animate; readonly Border life; readonly TranslateTransform slide = new();
    double left, enter, leave, last; bool leaving, over;

    static string Glyph(NoteKind k) => k switch { NoteKind.FileReceived => "\uE896", NoteKind.Update => "\uE898", NoteKind.Warning => "\uE783", NoteKind.Clipboard => "\uF003", NoteKind.Dropped => "\uF004", NoteKind.Disconnected => "\uF002", _ => "\uF001" };
    static Color Colour(NoteKind k) => Color.Parse(k switch { NoteKind.Connected => "#3DDC84", NoteKind.Disconnected => "#687086", NoteKind.Dropped => "#F5A623", NoteKind.FileReceived => "#26BAA4", NoteKind.Clipboard => "#8C76FF", NoteKind.Warning => "#FF6363", _ => "#4F8CFF" });

    NoteWindow(Note n)
    {
        Note = n; left = n.Seconds * 1000; var c = Colour(n.Kind);
        Border Badge(double size) => new() { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = new SolidColorBrush(c), Child = Ui.Icon(Glyph(n.Kind), size * 0.56, "Text"), VerticalAlignment = VerticalAlignment.Top };
        life = new Border { Height = 2, Background = new SolidColorBrush(c, 0.7), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, IsVisible = !n.Subtle };
        Box.Background = new LinearGradientBrush { StartPoint = RelativePoint.TopLeft, EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative), GradientStops = { new GradientStop(Mix(c), 0), new GradientStop(Color.Parse("#1D2029"), 0.35) } };
        Box.RenderTransform = slide; Box.ClipToBounds = false;
        if (n.Subtle)
        {
            Box.CornerRadius = new CornerRadius(20); Box.Padding = new Thickness(8, 7, 18, 7);
            var b = Badge(25); b.VerticalAlignment = VerticalAlignment.Center;
            Box.Child = Ui.Row(10, b, Ui.Text(n.Title, 13, weight: FontWeight.SemiBold)); Fit();
        }
        else
        {
            var close = Ui.Button("\uE711", null, () => Dismiss(), "icon"); close.Width = close.Height = 28; ((GlyphIcon)close.Content).Size = 13; close.Foreground = Ui.Res("TextDim"); close.VerticalAlignment = VerticalAlignment.Top;
            var text = Ui.Col(3, Ui.Text(n.Title, 14, weight: FontWeight.SemiBold, wrap: true));
            if (!string.IsNullOrEmpty(n.Text)) { var t = Ui.Text(n.Text, 13, "TextDim", wrap: true); t.MaxLines = 3; t.TextTrimming = TextTrimming.CharacterEllipsis; text.Children.Add(t); }
            if (n.Buttons.Count > 0)
            {
                var row = new WrapPanel { Margin = new Thickness(0, 9, 0, 0) };
                foreach (var nb in n.Buttons) { var b = Ui.Button(null, nb.Text, () => Run(nb.Run), nb.Primary ? "accent" : ""); b.Height = 30; b.Margin = new Thickness(0, 0, 8, 4); row.Children.Add(b); }
                text.Children.Add(row);
            }
            var head = Ui.Row(7, new Image { Source = Pictures.App, Width = 17, Height = 17 }, Ui.Text("Bridge", 12, "TextDim", FontWeight.SemiBold));
            var g = Ui.Grid("Auto,*,Auto", "Auto,Auto", (Badge(40), 0, 1), (text, 1, 1), (close, 2, 0)); Grid.SetColumnSpan(head, 2); g.Children.Add(head); Grid.SetColumnSpan(text, 2);
            g.ColumnSpacing = 12; g.RowSpacing = 7; g.Margin = new Thickness(14, 9, 10, 14);
            Box.Width = 372; Box.Child = new Panel { Children = { g, new Border { ClipToBounds = true, CornerRadius = new CornerRadius(0, 0, 11, 11), VerticalAlignment = VerticalAlignment.Bottom, Height = 11, Child = life } } }; Fit();
        }
        PointerEntered += (_, _) => over = true; PointerExited += (_, _) => over = false;
        PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Right) Dismiss(); else if (n.Click != null) Run(n.Click); else Dismiss(); };
        if (n.Click != null) Cursor = new Cursor(StandardCursorType.Hand);
        tick.Tick += (_, _) => Step(); Opacity = 0;
        static Color Mix(Color k) => Color.FromRgb((byte)(29 + (k.R - 29) * .22), (byte)(32 + (k.G - 32) * .22), (byte)(41 + (k.B - 41) * .22));
    }

    void Run(Action a) { if (leaving) return; Dismiss(); try { a?.Invoke(); } catch (Exception e) { Log.Write("notification action: " + e.Message); } }

    public static NoteWindow Open(Note n)
    {
        while (shown.Count >= 4) shown[0].Dismiss();
        var w = new NoteWindow(n); shown.Add(w); w.Show(); w.tick.Start(); w.Step(); Restack();
        return w;
    }

    public static void DismissAll() { foreach (var w in shown.ToList()) w.Dismiss(true); }

    public void Dismiss(bool fast = false)
    {
        if (leaving) return;
        leaving = true; if (fast || !animate) leave = 1;
        shown.Remove(this); Restack(); if (leave >= 1) { tick.Stop(); Close(); }
    }

    public static void Restack() { foreach (var w in shown) w.Place(); }

    /// <summary>Newest at the bottom, the older ones above it; files being sent stay below them all.</summary>
    protected override void Place()
    {
        int i = shown.IndexOf(this); if (i < 0) return;
        Corner(true, true, 16, 16 + TransferWindow.Room + shown.Skip(i + 1).Sum(w => w.Height - 2 * Shadow + 10));
    }

    void Step()
    {
        double now = clock.Elapsed.TotalMilliseconds, dt = Math.Min(100, now - last); last = now;
        if (enter < 1) enter = animate ? Math.Min(1, enter + dt / 260) : 1; else if (!leaving && !over) { left -= dt; if (left <= 0) Dismiss(); }
        if (leaving) { leave = Math.Min(1, leave + dt / 180); if (leave >= 1) { tick.Stop(); Close(); return; } }
        double e = 1 - Math.Pow(1 - enter, 3);
        Opacity = e * (1 - leave); slide.X = animate ? (1 - e) * 16 : 0;
        life.Width = Math.Max(0, (Box.Width - 2) * left / (Note.Seconds * 1000) is var v && double.IsNaN(v) ? 0 : v);
    }
}
