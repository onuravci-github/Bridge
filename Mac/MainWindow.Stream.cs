using System.Diagnostics;
using Avalonia.Threading;

namespace Bridge;

/// <summary>Connecting and everything that happens while the other computer's picture is on screen.</summary>
public partial class MainWindow
{
    readonly StreamPolicy policy = new();
    readonly ClipSync clip;
#if LOCAL_TESTS
    public ClipSync ClipForTest => clip;
    public Task ConnectForTest(Computer c) => Connect(c);
    public void SendForTest(Computer c, string[] paths) => SendFiles(c, paths);
    public void PretendStream(Computer c, int kbps) { current = c; streamKbps = kbps; ShowStatus(); }
#endif
    Computer current;
    string currentMode, clipIp;
    Process streamProc;
    bool connecting, reconnecting, stopAsked, panelKeyWorks = true;
    int streamKbps, wantedKbps;
    DateTime lastInStream, nextProbe, speedBackAt, streamStarted;
    bool probing, speedBack, wasFront, dropSeen;
    StreamPanel panel; StatsWindow stats; NoteWindow connectingNote;
    DispatcherTimer second, quarter;

    public bool Streaming { get { try { return streamProc != null && !streamProc.HasExited; } catch { return false; } } }
    bool StreamInFront => Streaming && MacSys.FrontApp == streamProc.Id;
    string PeerName => current?.Name ?? Loc.T("recv.otherpc");
    public string PeerIp => clipIp;
    public AppConfig Settings => cfg;
    public int StreamPid => Streaming ? streamProc.Id : 0;
    public bool InWindow => (currentMode ?? cfg.DisplayMode) == "windowed";
    public bool HasDropCap => current != null && current.KbpsCap > 0;
    /// <summary>"OFFICE-PC · 40 Mbps", shown in the panel.</summary>
    public string StreamTitle => PeerName + (streamKbps > 0 ? "  ·  " + streamKbps / 1000 + " Mbps" : "");

    async Task Connect(Computer c, string mode = null)
    {
        if (locked && !reconnecting) { BringUp(); return; }   // a picture that was open already goes on, locked or not
        if (connecting) return;
        if (Sys.FindMoonlight() == null)
        {
            reconnecting = false; BringUp();
            if (await Ask(Loc.T("mac.status.nomoonlight"), Loc.T("err.nomoonlight"), Loc.T("mac.ml.get"))) MacFiles.OpenUrl(Links.Moonlight);
            return;
        }
        connecting = true;
        ShowConnecting(c);
        int screen = reconnecting ? wantedScreen : 0; wantedScreen = 0;   // reopened to show this monitor
        bool again = reconnecting, remote = !Sys.IsLocalAddress(c.Address), wasVisible = IsVisible || again;
        string failure = null, title = null;
        try
        {
            int wanted = Sys.WantedKbps(cfg.Quality, remote), cached = policy.CachedSpeed(c, wanted);
            // Over the internet, measure first how fast the other computer can send here: the picture's speed is fixed when the
            // stream starts, so starting above what the line carries makes it pile up and break off a few minutes later.
            var (ok, speed) = await Task.Run(() =>
            {
                bool open = Sys.TcpOpen(c.Address, Sys.StreamPort, 2000);
                for (var wait = Stopwatch.StartNew(); !open && again && wait.Elapsed.TotalSeconds < 30; open = Sys.TcpOpen(c.Address, Sys.StreamPort, 2000)) Thread.Sleep(1000);
                int s = 0;
                if (open && remote) s = cached >= 0 ? cached : ClipSync.MeasureBest(Sys.IsTailscale(c.Address) ? c.Address : Files.TailscaleAddress(c), wanted);
                return (open, s);
            });
            if (!ok) { failure = Loc.F("connect.unreachable", c.Name); return; }
            if (remote && cached < 0 && speed > 0) { policy.Measured(c, speed); c.LineKbps = speed; c.LineAt = DateTime.Now.ToString("o"); Log.Write("line speed to here: " + speed + " kbps"); }
            if (remote && speed == 0)
            {
                // Bridge there doesn't answer: the last known speed is a better guess than none
                speed = c.KnownLine();
                Log.Write("line speed can't be measured now" + (speed > 0 ? "; using the last one, " + speed + " kbps" : ""));
            }
            Process p = null; int used = 0;
            streamProc = null;   // a picture still open is closed by Stream: its end is no "disconnected"
            var err = await Task.Run(() => Sys.Stream(c.Address, cfg, mode, StreamPolicy.StartCap(c, speed), out p, out used));
            if (err != null) { failure = err; title = Loc.T("connect.busy").Replace("{0}", c.Name); return; }
            Started(c, mode, p, used, wanted, again, wasVisible);
            if (screen > 0) CheckScreen(c, p, screen);
        }
        catch (Exception e) { Log.Write("connect: " + e); failure = Loc.F("pair.connerror", e.Message); }
        finally
        {
            connecting = false; reconnecting = false;
            if (failure != null)
            {
                connectingNote?.Dismiss(); stats?.Close(); streamProc = null; StreamOver(); BringUp();
                _ = Tell(title, failure);
            }
        }
    }

    void Started(Computer c, string mode, Process p, int used, int wanted, bool again, bool wasVisible)
    {
        var started = DateTime.Now;
        streamKbps = used; wantedKbps = wanted; speedBack = false; stopAsked = false;
        if (!again) policy.ProbeMinutes = 3;
        nextProbe = started.AddMinutes(policy.ProbeMinutes); lastInStream = started;
        c.LastUsed = started.ToString("o"); cfg.Save();
        bool samePeer = current == c && clipIp != null;
        current = c; currentMode = Sys.LaunchMode(mode, cfg); streamProc = p; wasFront = false; windowWatch = new(); streamStarted = started; dropSeen = false;
        RegisterPanelKey();
        second ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, (_, _) => EverySecond());
        quarter ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Normal, (_, _) => EveryQuarter());
        second.Start(); quarter.Start();
        if (!samePeer) ResolvePeer(c);
        RebuildList(); ShowStatus();
        if (cfg.KeepInTray) HideAway(); else WindowState = Avalonia.Controls.WindowState.Minimized;
        p.EnableRaisingEvents = true;
        p.Exited += (_, _) => Dispatcher.UIThread.Post(() => Ended(c, p, used, started, wasVisible));
        if (p.HasExited) Ended(c, p, used, started, wasVisible);
    }

    /// <summary>Only while connected: Bridge takes no shortcut from other apps at any other time.</summary>
    public void RegisterPanelKey() { if (Streaming) panelKeyWorks = Hotkey.Register(Hotkey.Get(cfg), ShowPanel); }

    void Ended(Computer c, Process p, int used, DateTime started, bool wasVisible)
    {
        if (streamProc != p) return;       // told twice, or a newer stream runs already
        panel?.Close(); connectingNote?.Dismiss();
        if (reconnecting) return;          // Reopen goes on from here
        stats?.Close();
        bool dropped = !stopAsked && !exiting && Sys.LastStreamEnd(started) == "drop";
        streamProc = null;
        bool again = policy.Ended(c, dropped, used, (DateTime.Now - started).TotalMinutes);
        cfg.Save();
        if (again)
        {
            Notifier.Show(Notes.Dropped(c.KbpsCap / 1000));
            reconnecting = true; _ = Connect(c, currentMode);
            return;
        }
        StreamOver();
        // Bring Bridge back when the stream window closes; from the menu bar, just say it ended.
        if (exiting) return;
        if (wasVisible && !locked) BringUp(); else { var mode = currentMode; Notifier.Show(Notes.Disconnected(c.Name, DateTime.Now - started, () => _ = Connect(c, mode))); }
        Notifier.Flush();
    }

    void StreamOver()
    {
        second?.Stop(); quarter?.Stop(); Hotkey.Clear(); clipIp = null; panelKeyWorks = true;
        RebuildList(); ShowStatus(); MenuChanged?.Invoke();
    }

    void ShowConnecting(Computer c)
    {
        connectingNote?.Dismiss();
        connectingNote = NoteWindow.Open(new Note { Kind = NoteKind.Info, Title = Loc.F("connect.busy", c.Name), Text = Loc.T("connect.busy.text"), Seconds = 40 });
    }

    // ---------------- while connected
    /// <summary>Follows the stream window: whether it is in front, a window or full screen; hands copied text over at once.</summary>
    void EveryQuarter()
    {
        if (!Streaming) return;
        var windowed = MacSys.Windowed(streamProc.Id, out int window);
        if (windowed != null)
        {
            if (connectingNote != null) { connectingNote.Dismiss(); connectingNote = null; }
            // the next connection starts the same way, whoever switched it
            if (windowWatch.Feed(window, windowed.Value) is bool changed)
            {
                currentMode = changed ? "windowed" : "fullscreen"; Log.Write("stream window is now " + currentMode);
                if (cfg.DisplayMode != currentMode) { cfg.DisplayMode = currentMode; cfg.Save(); }
            }
        }
        bool front = StreamInFront;
        if (front && !wasFront) Notifier.HideAll();
        if (!front && wasFront) { Notifier.Flush(); if (cfg.ClipShare) clip.Poll(clipIp, InStreamIdle, true, true); }
        wasFront = front;
        if (cfg.ClipShare) clip.Push(clipIp);   // does nothing until something new was copied here
    }
    WindowWatch windowWatch = new();

    int InStreamIdle => (int)Math.Max(0, (DateTime.Now - lastInStream).TotalSeconds);

    void EverySecond()
    {
        if (!Streaming) return;
        double idle = MacSys.IdleSeconds;
        if (idle < 2 && StreamInFront) lastInStream = DateTime.Now;
        clip.Poll(clipIp, InStreamIdle, cfg.ClipShare, false);
        // when the line breaks, Moonlight stays open with a message until someone presses OK: close it, so Ended can reopen the picture
        if (!dropSeen && !reconnecting && !stopAsked && Sys.BrokenOff(streamStarted)) { dropSeen = true; Close(streamProc); }
        _ = WatchSpeed(idle);
    }

    /// <summary>
    /// A stream that had to start slow stays slow, because Moonlight fixes the speed at the start. So the line is measured again
    /// every few minutes; once it is fast again the picture is reopened at full speed, in a moment when nobody types or moves the mouse.
    /// </summary>
    async Task WatchSpeed(double idle)
    {
        if (current == null || reconnecting || probing || clipIp == null || streamKbps >= wantedKbps * 0.9) return;
        if (speedBack)
        {
            if ((DateTime.Now - speedBackAt).TotalMinutes > 10) { speedBack = false; return; }   // measured too long ago
            if (idle < 8) return;
            speedBack = false;
            Log.Write("speed is back: reopening at full speed (was " + streamKbps + " kbps)");
            current.KbpsCap = 0; current.KbpsCapAt = null; cfg.Save();
            Reopen();
            return;
        }
        if (DateTime.Now < nextProbe) return;
        probing = true;
        var c = current; var ip = clipIp; int used = streamKbps, wanted = wantedKbps, speed = 0;
        try { speed = await Task.Run(() => ClipSync.MeasureKbps(ip)); } catch { }
        probing = false; nextProbe = DateTime.Now.AddMinutes(policy.ProbeMinutes);
        if (current != c || !Streaming || speed <= 0) return;
        Log.Write("line speed during the slow stream: " + speed + " kbps");
        if (!Sys.SpeedIsBack(used, wanted, speed)) return;
        policy.Measured(c, speed); speedBack = true; speedBackAt = DateTime.Now;
    }

    async void ResolvePeer(Computer c)
    {
        clipIp = null; string ip = null;
        try { ip = await Task.Run(() => Files.TailscaleAddress(c)); } catch (Exception e) { Log.Write("peer: " + e.Message); }
        if (current != c || !Streaming) return;
        clipIp = ip;
        Log.Write("clipboard peer: " + (ip ?? "none (no Tailscale)"));
        clip.StartPeer(ip);
        clip.Poll(ip, InStreamIdle, cfg.ClipShare, true);
    }

    public void FocusStream() { if (Streaming) MacSys.BringToFront(streamProc.Id); }

    // ---------------- panel actions
    public void ShowPanel()
    {
        if (!Streaming && !Sys.Offline || locked) return;
        if (panel != null) { panel.Close(); return; }
        // over a full-screen picture Bridge has to be only a menu bar icon, or macOS switches to its other window
        if (StreamInFront) { if (IsVisible) HideAway(); else MacSys.DockIcon(false); }
        int before = MacSys.FrontApp;   // Esc gives the keyboard back to the app it was opened over
        panel = new StreamPanel(this, () => MacSys.BringToFront(before == Environment.ProcessId ? StreamPid : before)); panel.Closed += (_, _) => panel = null;
        panel.Show(); panel.Activate();
    }

    public void ToggleStats()
    {
        if (stats != null) { stats.Close(); FocusStream(); return; }
        if (!Streaming || current == null) return;
        stats = new StatsWindow(current.Address, Bridge.Theme.QualityShort()[Math.Max(0, Array.IndexOf(Sys.Profiles, cfg.Quality))] + "  ·  " + streamKbps / 1000 + " Mbps");
        stats.Closed += (_, _) => stats = null;
        stats.Show(); FocusStream();
    }

    /// <summary>Ends the picture the way Moonlight does itself; the session on the other computer closes with it.</summary>
    public void StopStream()
    {
        // a second signal would cut Moonlight off before it has closed the session on the other computer
        if (stopAsked || !Streaming) return;
        stopAsked = true; var p = streamProc;
        if (reconnecting) return;   // Reopen has asked already and stops there
        Close(p);
    }

    /// <summary>Asks Moonlight to finish; if it doesn't within a few seconds (it may still be testing the network), it is closed.</summary>
    static void Close(Process p)
    {
        MacSys.AskToQuit(p);
        _ = Task.Run(() => { if (!p.WaitForExit(8000)) try { p.Kill(); } catch { } });
    }

    /// <summary>The user chose a quality by hand: forget the limit from a drop and measure again.</summary>
    public void ClearCap() { if (current == null) return; policy.ClearCap(current); cfg.Save(); }

    /// <summary>Starts the picture again with the current settings (quality, sound, keys or window changed).</summary>
    public async void Reopen(string mode = null)
    {
        if (!Streaming || current == null || reconnecting || connecting) return;
        var c = current; var p = streamProc; mode ??= currentMode;
        reconnecting = true;
        MacSys.AskToQuit(p);
        await Task.Run(() => { if (!p.WaitForExit(8000)) try { p.Kill(); p.WaitForExit(2000); } catch { } });
        if (stopAsked) { reconnecting = false; streamProc = null; stats?.Close(); StreamOver(); BringUp(); return; }   // disconnected meanwhile
        await Connect(c, mode);
    }

    bool switchingScreen; int wantedScreen;

    /// <summary>
    /// Another monitor of the other computer, chosen in the panel. It becomes the main one there, and the picture is opened again:
    /// Sunshine looks for the main monitor only when a stream starts, until then it goes on sending the old one.
    /// </summary>
    public async void SwitchScreen(int number)
    {
        if (!Streaming || current == null || clipIp == null || switchingScreen || reconnecting || connecting || stopAsked) return;
        var ip = clipIp; var c = current; var p = streamProc;
        switchingScreen = true; Log.Write("screen " + number + " of " + c.Name + " chosen");
        bool ok = await Task.Run(() => ClipSync.SetScreen(ip, number));
        if (!ok) await Task.Delay(700);   // the panel has just closed, and the stream coming to the front clears notifications
        switchingScreen = false;
        if (streamProc != p || !Streaming || reconnecting || connecting || stopAsked) return;   // closed meanwhile
        if (!ok) { Log.Write("screen " + number + ": refused or no answer"); Notifier.Show(Notes.ScreenFailed(c.Name, number)); return; }
        wantedScreen = number; Reopen();
    }

    /// <summary>The picture is open again: says so if it still isn't the chosen monitor.</summary>
    async void CheckScreen(Computer c, Process p, int number)
    {
        var ip = clipIp; if (ip == null) return;
        bool there = await Task.Run(() => ClipSync.ScreenArrived(ip, number, () => { try { return streamProc == p && !p.HasExited; } catch { return false; } }));
        if (!there && streamProc == p) Notifier.Show(Notes.ScreenFailed(c.Name, number));
    }

    public void SwitchWindow()
    {
        var mode = InWindow ? "fullscreen" : "windowed";
        cfg.DisplayMode = mode; cfg.Save(); Reopen(mode);
    }

    /// <summary>The other computer opens its file window (seen in the picture), the user picks there, the files come here.</summary>
    public async void ReceiveFiles()
    {
        if (!Streaming) return;
        clip.Expect(clipIp);   // it will say when they have arrived
        var ip = clipIp; var who = PeerName; FocusStream();
        if (!await Task.Run(() => ip != null && ClipSync.RequestPick(ip))) Notifier.Show(Notes.ReceiveFailed(who));
    }

    // ---------------- sending files
    public async Task PickAndSend(Computer c, bool folder)
    {
        c ??= current;
        if (c == null || locked) return;
        string[] paths;
        if (!IsVisible) { paths = MacSys.PickFiles(Loc.F("send.pickfiles", c.Name)); if (Streaming && current == c) FocusStream(); }
        else if (folder)
            paths = Paths(await StorageProvider.OpenFolderPickerAsync(new() { Title = Loc.F("send.pickfolder", c.Name) }));
        else paths = Paths(await StorageProvider.OpenFilePickerAsync(new() { Title = Loc.F("send.pickfiles", c.Name), AllowMultiple = true }));
        if (paths is { Length: > 0 }) SendFiles(c, paths);
    }

    static string[] Paths(IEnumerable<Avalonia.Platform.Storage.IStorageItem> items) => items.Select(Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath).Where(p => p != null).ToArray();

    async void SendFiles(Computer c, string[] paths)
    {
        var box = new TransferWindow(c.Name); var stop = new CancellationTokenSource();
        box.Cancelled = stop.Cancel; box.Show();
        string error;
        try { error = await Task.Run(() => Files.Send(c, paths, box.Report, stop.Token)); } catch (Exception e) { error = Loc.F("files.failed.detail", e.Message); }
        box.Finish(error);
    }
}
