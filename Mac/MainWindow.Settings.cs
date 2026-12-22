using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Creaps.Updates;

namespace Bridge;

/// <summary>Settings, password, help, updates and the feedback mail.</summary>
public partial class MainWindow
{
    /// <summary>The system key choices Moonlight can do by itself; splitting ⌘Tab from the rest would need to watch every key press.</summary>
    public static readonly string[] KeyModes = AppConfig.SystemKeyModes.Take(3).ToArray();
    static readonly string[] Languages = { "en", "tr" };
    bool advancedOpen;

    /// <summary>A label and its list on one line; stacked = the label above a full-width list.</summary>
    static Control Choice(string label, string hint, string[] items, int selected, Action<int> set, bool stacked = false)
    {
        var box = new ComboBox { ItemsSource = items, SelectedIndex = Math.Clamp(selected, 0, items.Length - 1) };
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) set(box.SelectedIndex); };
        var l = Ui.Text(label, 13, "TextDim"); if (hint != null) { ToolTip.SetTip(l, hint); ToolTip.SetTip(box, hint); }
        if (stacked) { l.Margin = new Thickness(0, 4, 0, 6); return Ui.Col(0, l, box); }
        return Ui.Grid("128,*", "Auto", (l, 0, 0), (box, 1, 0));
    }

    static Control Check(string text, bool on, Action<bool> set)
    {
        var c = new CheckBox { Content = text, IsChecked = on }; c.IsCheckedChanged += (_, _) => set(c.IsChecked == true); return c;
    }

    Control StartAtLogin()
    {
        bool can = LoginItem.Bundle != null || Sys.Offline;
        var c = Check(Loc.T(can ? "set.autostart" : "mac.set.autostart.move"), Sys.AutoStart, v => { Sys.AutoStart = v; cfg.LoginDefaultDone = true; cfg.Save(); });
        c.IsEnabled = can; return c;
    }

    static TextBlock Dot2() => Ui.Text("·", 12, "TextDim", margin: new Thickness(6, 0));

    public void ShowSettings()
    {
        if (locked || cards.Any(c => Equals(c.layer.Tag, "settings"))) return;
        Action close = null; var b = Ui.Col(9);
        b.Children.Add(Choice("Language / Dil", null, new[] { "English", "Türkçe" }, Array.IndexOf(Languages, Loc.Lang), i =>
        {
            if (Languages[i] == Loc.Lang) return;
            cfg.Language = Languages[i]; cfg.Save(); Loc.Init(cfg.Language);
            close(); ShowPage(); ShowSettings();   // no restart needed on a Mac
        }));
        b.Children.Add(Choice(Loc.T("set.picture"), Loc.F("set.picture.hint", Hotkey.Format(Hotkey.Get(cfg))), Bridge.Theme.QualityItems(), Array.IndexOf(Sys.Profiles, cfg.Quality), i => { cfg.Quality = Sys.Profiles[i]; cfg.Save(); }));
        b.Children.Add(Choice(Loc.T("set.mode"), Loc.F("set.mode.hint", "⌃⌥⇧X"), new[] { Loc.T("set.mode.full"), Loc.T("set.mode.window") }, cfg.DisplayMode == "windowed" ? 1 : 0, i => { cfg.DisplayMode = i == 1 ? "windowed" : "fullscreen"; cfg.Save(); }));
        b.Children.Add(Choice(Loc.T("set.audio"), null, new[] { Loc.T("set.audio.here"), Loc.T("set.audio.both") }, cfg.AudioOnHost ? 1 : 0, i => { cfg.AudioOnHost = i == 1; cfg.Save(); }));
        b.Children.Add(Ui.Col(0, StartAtLogin(), Check(Loc.T("set.clip"), cfg.ClipShare, v => { cfg.ClipShare = v; cfg.Save(); }), Check(Loc.T("set.notify"), !cfg.MuteNotifications, v => { cfg.MuteNotifications = !v; cfg.Save(); })));

        var adv = Ui.Col(9); adv.IsVisible = advancedOpen;
        adv.Children.Add(Choice(Loc.T("set.keys"), Loc.F("set.keys.hint", "⌃⌥⇧Z"), AppConfig.SystemKeyNames.Take(3).ToArray(), Array.IndexOf(KeyModes, cfg.SystemKeys), i => { cfg.SystemKeys = KeyModes[i]; cfg.Save(); }, true));
        adv.Children.Add(Ui.Text(Loc.F("set.keys.hint", "⌃⌥⇧Z"), 11.5, "TextDim", wrap: true));
        adv.Children.Add(PanelKeyRow());
        var checks = Ui.Col(0, Check(Loc.T("set.gamemouse"), cfg.GameMouse, v => { cfg.GameMouse = v; cfg.Save(); }), Check(Loc.T("set.tray"), cfg.KeepInTray, v => { cfg.KeepInTray = v; cfg.Save(); }));
        if (MacUpdate.CanUpdate) checks.Children.Add(Check(Loc.T("upd.auto"), !cfg.UpdateCheckOff, v => { cfg.UpdateCheckOff = !v; cfg.Save(); }));
        adv.Children.Add(checks);
        Button link = null; string Arrow() => Loc.T("set.advanced") + (advancedOpen ? "  ▾" : "  ▸");
        link = Ui.Button(null, Arrow(), () => { advancedOpen = !advancedOpen; adv.IsVisible = advancedOpen; ((TextBlock)link.Content).Text = Arrow(); }, "link"); link.HorizontalAlignment = HorizontalAlignment.Left;
        b.Children.Add(link); b.Children.Add(adv);

        var status = Ui.Text("", 12, "TextDim"); status.IsVisible = false;
        Button Small(string text, Action act) { var x = Ui.Button(null, text, act, "link"); x.FontSize = 12; return x; }
        var foot = new WrapPanel(); foot.Children.Add(Ui.Text(Loc.F("app.version", Sys.Version), 12, "TextDim"));
        void Foot(Button x) => foot.Children.Add(Ui.Row(0, Dot2(), x));   // the dot stays with its link when the line wraps
        if (MacUpdate.CanUpdate) Foot(Small(Loc.T("upd.check"), () => _ = CheckForUpdates(true, t => { status.Text = t; status.IsVisible = t.Length > 0; })));
        Foot(Small(Loc.T("pwc.title"), ChangePassword));
        Foot(Small(Loc.T("creaps.feedback"), SendFeedback));
        var ok = Ui.Button(null, Loc.T("mac.close"), () => close()); ok.MinWidth = 96; ok.HorizontalAlignment = HorizontalAlignment.Right;
        b.Margin = new Thickness(0, 0, 14, 0);
        var g = Ui.Grid("*", "Auto,*,Auto", (Ui.Text(Loc.T("main.settings"), 19, weight: FontWeight.SemiBold, margin: new Thickness(0, 0, 0, 14)), 0, 0), (new ScrollViewer { Content = b }, 0, 1),
            (Ui.Col(4, new Border { Height = 1, Background = Ui.Res("Line"), Margin = new Thickness(0, 12, 0, 6) }, foot, status, ok), 0, 2));
        close = Overlay(g, 500); cards[^1].layer.Tag = "settings";
    }

    Control PanelKeyRow()
    {
        var text = Ui.Text("", 14, weight: FontWeight.SemiBold); var note = Ui.Text("", 11.5, "TextDim", wrap: true); Button change = null;
        void Now() { text.Text = Hotkey.Format(Hotkey.Get(cfg)); note.Text = Loc.T(panelKeyWorks ? "mac.set.panelkey.hint" : "mac.set.panelkey.taken"); note.Foreground = Ui.Res(panelKeyWorks ? "TextDim" : "Warn"); }
        void Set(int v)
        {
            cfg.Hotkeys ??= new(); if (v == Hotkey.Default) cfg.Hotkeys.Remove("panel"); else cfg.Hotkeys["panel"] = v;
            cfg.Save(); RegisterPanelKey(); Now(); MenuChanged?.Invoke();
        }
        void Pressed(object s, KeyEventArgs e)
        {
            if (e.PhysicalKey is PhysicalKey.ControlLeft or PhysicalKey.ControlRight or PhysicalKey.ShiftLeft or PhysicalKey.ShiftRight or PhysicalKey.AltLeft or PhysicalKey.AltRight or PhysicalKey.MetaLeft or PhysicalKey.MetaRight) return;
            e.Handled = true;
            if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None) { Stop(); Now(); return; }
            int v = Hotkey.From(e.Key, e.KeyModifiers);
            if (v == 0) { note.Text = Loc.T("hk.invalid"); note.Foreground = Ui.Res("Danger"); return; }
            Stop(); Set(v);
        }
        void Stop() { change.Focusable = false; change.RemoveHandler(KeyDownEvent, Pressed); change.LostFocus -= Lost; }
        void Lost(object s, EventArgs e) { Stop(); Now(); }
        change = Ui.Button(null, Loc.T("mac.set.key.change"), () => { Stop(); text.Text = Loc.T("hk.press"); change.Focusable = true; change.AddHandler(KeyDownEvent, Pressed, Avalonia.Interactivity.RoutingStrategies.Tunnel); change.LostFocus += Lost; change.Focus(); });
        var reset = Ui.Button(null, Loc.T("mac.set.key.default"), () => Set(Hotkey.Default), "ghost");
        Now();
        return Ui.Col(5, Ui.Grid("*,Auto", "Auto", (Ui.Col(3, Ui.Text(Loc.T("mac.set.panelkey"), 13, "TextDim"), text), 0, 0), (Ui.Row(4, reset, change), 1, 0)), note);
    }

    void ChangePassword()
    {
        Action close = null; TextBox old = Secret(), a = Secret(), b = Secret(); var err = Error();
        void Go()
        {
            var v = !cfg.CheckPassword(old.Text) ? Loc.T("pwc.wrong") : AppConfig.ValidatePassword(a.Text) ?? (a.Text != b.Text ? Loc.T("pwc.mismatch") : null);
            if (v != null) { Say(err, v); return; }
            string hash = cfg.PassHash, salt = cfg.PassSalt;
            cfg.SetPassword(a.Text);
            if (!Keychain.Save(cfg)) { cfg.PassHash = hash; cfg.PassSalt = salt; Say(err, Loc.T("mac.keychain.save")); return; }
            close();
        }
        b.KeyDown += (_, e) => { if (e.Key == Key.Return) Go(); };
        var row = Ui.Row(10, Ui.Button(null, Loc.T("mac.cancel"), () => close()), Ui.Button(null, Loc.T("pwc.go"), Go, "accent")); row.HorizontalAlignment = HorizontalAlignment.Right; row.Margin = new Thickness(0, 8, 0, 0);
        close = Overlay(Ui.Col(0, Ui.Text(Loc.T("pwc.title"), 19, weight: FontWeight.SemiBold, margin: new Thickness(0, 0, 0, 14)), Label(Loc.T("pwc.current")), old, Label(Loc.T("pwc.new")), a, Label(Loc.T("pwc.new2")), b, err, row), 420, light: false);
        old.Focus();
    }

    // ---------------- updates
    bool updateBusy;
    UpdateInfo pendingUpdate;   // found by itself; offered again whenever the window opens until the user decides
    string failedUpdate;        // this version should have been installed before this start
    bool UpdateCheckDue => MacUpdate.CanUpdate && !updateBusy && UpdateCheck.ShouldCheckAutomatically(Updater.LastCheck(cfg), !cfg.UpdateCheckOff);

    /// <summary>Returns the answer as text, "" when a notification says it.</summary>
    async Task<string> CheckForUpdates(bool manual, Action<string> report = null)
    {
        string Say(string t) { report?.Invoke(t); return t; }
        if (!MacUpdate.CanUpdate) return Say(Loc.T("mac.upd.move"));
        if (updateBusy) return Say(Loc.T("upd.checking"));
        updateBusy = true; Say(Loc.T("upd.checking"));
        var info = await MacUpdate.Check();
        updateBusy = false;
        Log.Write("update check (" + (manual ? "manual" : "auto") + "): " + info.Status + " - " + info.Message);
        if (!manual) { cfg.LastUpdateCheck = DateTime.UtcNow.ToString("o"); cfg.Save(); }
        switch (Updater.Decide(info, manual, cfg.SkippedVersion))
        {
            case Updater.Outcome.Notify: pendingUpdate = info; Offer(); return Say("");
            case Updater.Outcome.UpToDate: return Say(Loc.F("upd.uptodate", Sys.Version));
            case Updater.Outcome.Failed: return Say(Loc.T("upd.failed"));
            default: return Say("");
        }
    }

    void Offer()
    {
        var info = pendingUpdate; if (info == null) return;
        Notifier.Show(Updater.Notice(info, () => _ = Update(info), () => { pendingUpdate = null; cfg.SkippedVersion = info.Version; cfg.Save(); }));
    }

    async Task Update(UpdateInfo info)
    {
        pendingUpdate = null;
        if (updateBusy) return;
        updateBusy = true;
        try
        {
            string why = null, text = Loc.T("mac.upd.norights");
            if (MacUpdate.MayReplace) { why = await MacUpdate.Install(info, cfg, Quit); if (why == null) return; text = Loc.T("upd.launchfail"); }
            BringUp();
            if (await Ask(Loc.F("upd.ready", "Bridge", info.Version), text + (why == null ? "" : "\n\n" + why), Loc.T("mac.upd.page"))) MacFiles.OpenUrl(MacUpdate.Page);
        }
        finally { updateBusy = false; }
    }

    /// <summary>What had to wait for an open window: an update that didn't arrive (once), a new version.</summary>
    async void ShowPending()
    {
        if (locked || !IsVisible) return;
        if (failedUpdate != null)
        {
            var v = failedUpdate; failedUpdate = null; string why = null;
            try { why = System.IO.File.ReadAllText(System.IO.Path.Combine(AppConfig.Dir, "update.log")).Trim(); } catch { }
            if (await Ask(Loc.F("mac.upd.notarrived", v), Loc.T("upd.launchfail") + (string.IsNullOrEmpty(why) ? "" : "\n\n" + why), Loc.T("mac.upd.page"))) MacFiles.OpenUrl(MacUpdate.Page);
        }
        else if (pendingUpdate != null && !Streaming && !NoteWindow.All.Any(n => n.Note.Kind == NoteKind.Update)) Offer();
    }

    /// <summary>"Check for updates" in the app's menu: always ends with an answer on the screen.</summary>
    public async void CheckFromMenu()
    {
        BringUp();
        var answer = await CheckForUpdates(true);
        if (answer.Length > 0) await Tell(Loc.T("upd.check"), answer);
    }

    // ---------------- help
    static void SendFeedback() => MacFiles.OpenUrl(FeedbackMail());
    public static string FeedbackMail() => "mailto:creapsgame@gmail.com?subject=" + Uri.EscapeDataString(Loc.F("mac.feedback.subject", Sys.Version)) + "&body="
        + Uri.EscapeDataString(Loc.F("mac.feedback.body", Sys.Version, Environment.OSVersion.Version, System.Runtime.InteropServices.RuntimeInformation.OSArchitecture).Replace("\n", "\r\n"));

    public void ShowHelp()
    {
        if (locked || cards.Any(c => Equals(c.layer.Tag, "help"))) return;
        Action close = null; var b = Ui.Col(6); b.Margin = new Thickness(0, 0, 14, 0);
        void Part(string id, params object[] args)
        {
            b.Children.Add(Ui.Text(Loc.T("mac.help." + id + ".title"), 14, weight: FontWeight.SemiBold, margin: new Thickness(0, b.Children.Count == 0 ? 0 : 12, 0, 0)));
            b.Children.Add(Ui.Text(Loc.F("mac.help." + id + ".body", args), 12.5, "TextDim", wrap: true));
        }
        Part("start"); Part("keys", "⌃⌥⇧Z");
        foreach (var (k, t) in new[] { (Hotkey.Format(Hotkey.Get(cfg)), "hk.panel"), ("⌃⌥⇧Q", "mac.help.key.quit"), ("⌃⌥⇧X", "mac.help.key.full"), ("⌃⌥⇧Z", "mac.help.key.mouse"), ("⌃⌥⇧M", "mac.help.key.mode"), ("⌃⌥⇧S", "mac.help.key.stats"), ("⌃⌥⇧D", "mac.help.key.min") })
            b.Children.Add(Ui.Grid("92,*", "Auto", (Ui.Text(k, 12.5, weight: FontWeight.SemiBold), 0, 0), (Ui.Text(Loc.T(t), 12.5, "TextDim"), 1, 0)));
        Part("limits"); Part("files"); Part("perm");
        var open = Ui.Button(null, Loc.T("mac.help.perm.open"), () => MacFiles.OpenUrl("x-apple.systempreferences:com.apple.preference.security?Privacy_LocalNetwork"), "link"); open.HorizontalAlignment = HorizontalAlignment.Left; b.Children.Add(open);
        var ok = Ui.Button(null, Loc.T("mac.close"), () => close()); ok.MinWidth = 96; ok.HorizontalAlignment = HorizontalAlignment.Right; ok.Margin = new Thickness(0, 14, 0, 0);
        close = Overlay(Ui.Grid("*", "Auto,*,Auto", (Ui.Text(Loc.T("mac.help"), 19, weight: FontWeight.SemiBold, margin: new Thickness(0, 0, 0, 12)), 0, 0), (new ScrollViewer { Content = b }, 0, 1), (ok, 0, 2)), 520);
        cards[^1].layer.Tag = "help";
    }
}
