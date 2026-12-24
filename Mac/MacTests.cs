#if LOCAL_TESTS
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Bridge;

/// <summary>
/// Self-tests of the Mac version (built only with -p:SelfTest=true, never into a release); they run on Windows (preview) and on a real Mac.
/// Only loopback addresses, a pretend clipboard, a pretend Moonlight / Tailscale / Sunshine and a sandbox folder.
///   --test=folder              protocol, pairing, files, settings, texts
///   --interop=folder           against the released Windows sources (folder from Tests\Mac\build-host.sh; Windows only)
///   --part=name / --part=-name only that section / all others (to run parts at the same time)
///   --start=folder             the whole app starts, is locked and unlocked, closed, opened from the menu bar and ended
///   --live=folder              on a real Mac with a screen: menus, their keys, the window, pictures of the desktop
///   --shots=folder --lang=tr   pictures of every screen
/// </summary>
static class MacTests
{
    static int fail, ok;
    static void Check(string name, bool good, object info = null) { if (good) ok++; else fail++; Console.WriteLine((good ? "PASS  " : "FAIL  ") + name + (info == null ? "" : "  [" + info + "]")); }
    static void Eq<T>(string name, T want, T got) => Check(name, Equals(want, got), Equals(want, got) ? null : "wanted " + want + ", got " + got);

    public static bool TryRun(string[] args, out int code)
    {
        code = 0; string V(string k) => args.FirstOrDefault(a => a.StartsWith(k))?[k.Length..];
        var tool = Environment.GetEnvironmentVariable("BRIDGE_TEST_TOOL");
        if (tool != null && args.Length > 0 && args[0] is "pair" or "stream" or "file" or "status") { code = Tool(tool, args); return true; }
        string test = V("--test="), interop = V("--interop="), shots = V("--shots="), start = V("--start="), live = V("--live=");
        if (test == null && interop == null && shots == null && start == null && live == null) return false;
        var box = Path.GetFullPath(test ?? shots ?? start ?? live ?? Path.Combine(Path.GetTempPath(), "bridge-interop-" + Environment.ProcessId));
        if (Directory.Exists(box) && Directory.EnumerateFileSystemEntries(box).Any()) { Console.WriteLine("The folder must be new or empty: " + box); code = 2; return true; }
        Directory.CreateDirectory(box);
        Eq("Sunshine's ports", (47989, 47990), (Sys.StreamPort, Sys.WebPort)); (Sys.StreamPort, Sys.WebPort) = (37989, 37990);   // a real Sunshine may run here
        Environment.SetEnvironmentVariable("CREAPS_DATA_DIR", Path.Combine(box, "data"));   // never the real settings, never the real keychain
        part = V("--part="); Sys.Offline = true; Loc.Init(V("--lang=") ?? "en");
        if (live != null) { code = Live(box); return true; }
        if (start != null) { try { Start(); } catch (Exception e) { Check("no exception", false, e); } Console.WriteLine($"{ok} passed, {fail} failed"); code = fail == 0 ? 0 : 1; return true; }
        AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithBridgeFont().SetupWithoutStarting();
        try { if (test != null) Engine(box); else if (interop != null) Interop(box, interop); else Shots(box, V("--lang=") ?? "en"); }
        catch (Exception e) { Check("no exception", false, e); }
        Console.WriteLine($"{ok} passed, {fail} failed"); code = fail == 0 ? 0 : 1;
        return true;
    }

    /// <summary>The whole app starts the way it does for the user (only without a screen): window, menu bar icon, menus, end.</summary>
    static void Start()
    {
        var life = new Avalonia.Controls.ApplicationLifetimes.ClassicDesktopStyleApplicationLifetime { Args = Array.Empty<string>() }; bool ended = false; life.Exit += (_, _) => ended = true;
        AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithBridgeFont().SetupWithLifetime(life); Pump(0.5);
        var app = (App)Application.Current; var w = life.Windows.OfType<MainWindow>().Single(); Check("window open", w.IsVisible); var icon = TrayIcon.GetIcons(app)?.SingleOrDefault(); var menu = app.TrayMenu; int locked = menu.Items.Count;
        Check("menu bar icon with its menu", icon != null && icon.Menu == menu && locked > 1, locked); Check("the app's own menu", NativeMenu.GetMenu(app)?.Items.Count == 4); Menus(app, w);
        foreach (var t in w.GetVisualDescendants().OfType<TextBox>()) t.Text = "test1234"; w.GetVisualDescendants().OfType<Button>().First(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == Loc.T("setup.go"))).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Pump(0.2);
        Check("unlocked: new items, still the same menu", !w.Locked && menu.Items.Count > locked && icon.Menu == menu, menu.Items.Count); w.Lock(); Pump(0.1); Check("locked again: still the same menu", icon.Menu == menu && menu.Items.Count == locked);
        Check("no full screen and no zoom", !w.CanMaximize); w.Width = 5000; w.Height = 4000; Pump(0.1);
        w.Close(); Pump(0.2); Check("closed: goes on in the menu bar", !w.IsVisible && !ended); var room = w.Screens.Primary.WorkingArea; Check("saved size fits the screen", w.Settings.MacWindow?.Split(',').Select(int.Parse).ToArray() is { Length: 4 } kept && kept[2] <= room.Width && kept[3] <= room.Height && kept[2] >= 500, w.Settings.MacWindow + ", room: " + room.Size); void Click(string text) => ((INativeMenuItemExporterEventsImplBridge)menu.Items.OfType<NativeMenuItem>().First(i => i.Header == text)).RaiseClicked(); Click(Loc.T("tray.open")); Pump(0.2); Check("opens again from the menu bar", w.IsVisible); Click(Loc.T("tray.exit")); Check("quits", ended);
    }

    /// <summary>Runs the app's real message loop (timers included) for a while, or until the condition holds.</summary>
    static bool Pump(double seconds, Func<bool> until = null, Action each = null)
    {
        var frame = new DispatcherFrame(); var end = DateTime.Now.AddSeconds(seconds); bool hit = false; int n = 0;
        var t = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Normal, (_, _) =>
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(); if (n++ % 5 == 0) each?.Invoke();
            if (until?.Invoke() == true) { hit = true; frame.Continue = false; } else if (DateTime.Now > end) frame.Continue = false;
        });
        t.Start(); Dispatcher.UIThread.PushFrame(frame); t.Stop(); return hit;
    }

    /// <summary>Waits for work on another thread while the message loop goes on.</summary>
    static T Wait<T>(Func<T> f, double seconds = 30) { var t = Task.Run(f); Pump(seconds, () => t.IsCompleted); return t.IsCompleted ? t.GetAwaiter().GetResult() : throw new TimeoutException(); }

    /// <summary>A loopback address of this process' own (a Mac only has 127.0.0.1).</summary>
    static string Ip(int n) { int id = Environment.ProcessId; return OperatingSystem.IsMacOS() ? "127.0.0.1" : $"127.{100 + id / 65536 % 100}.{id / 256 % 256}.{id % 256 / 4 * 4 + n}"; }

    /// <summary>The address a connection to this loopback address comes from.</summary>
    static string Me(string ip) { using var u = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp); u.Connect(ip, 9); return ((IPEndPoint)u.LocalEndPoint).Address.ToString(); }

    sealed class Pc
    {
        public string Text; public uint N = 100; public bool Locked; public int Pulls; public readonly ClipSync Sync;
        public void Copy(string t) { Text = t; N++; }
        public Pc(ClipSync s = null)
        {
            Sync = s ?? new ClipSync(new UiThread());
            Sync.Seq = () => N; Sync.ReadClip = () => Locked ? throw new Exception("locked") : Text;
            Sync.WriteClip = t => { if (Locked) throw new Exception("locked"); Text = t; N += 2; }; var old = Sync.Pulled; Sync.Pulled = n => { Pulls++; old?.Invoke(n); };
        }
    }

    // ---------- stand-ins ----------

    /// <summary>This program started again as Moonlight or Tailscale.</summary>
    static int Tool(string dir, string[] a)
    {
        string F(string n) => Path.Combine(dir, n);
        File.WriteAllText(F(a[0] + ".args"), string.Join("\n", a)); File.WriteAllText(F(a[0] + ".env"), Environment.GetEnvironmentVariable("TAILSCALE_BE_CLI") ?? "");
        if (a[0] == "status") { using var o = Console.OpenStandardOutput(); o.Write(File.ReadAllBytes(F("status.json"))); return 0; }
        if (a[0] == "file")
        {
            if (File.Exists(F("refuse"))) { Console.Error.WriteLine(File.ReadAllText(F("refuse"))); return 1; }
            Directory.CreateDirectory(F("received")); using var i = Console.OpenStandardInput(); using var f = File.Create(Path.Combine(F("received"), a[Array.IndexOf(a, "--name") + 1])); i.CopyTo(f); return 0;
        }
        var until = DateTime.Now.AddSeconds(40);
        while (DateTime.Now < until)
        {
            if (a[0] == "pair" && File.Exists(F("paired"))) return 0;
            if (a[0] == "stream" && File.Exists(F("drop"))) { File.Delete(F("drop")); File.WriteAllText(F("Moonlight-1.log"), "00:00:09 - SDL Error (0): Connection terminated: -1\n"); }   // and stays open with its message, like the real one
            Thread.Sleep(50);
        }
        return 3;
    }

    static readonly Encoding Lat = Encoding.Latin1;
    /// <summary>A pretend Sunshine: its settings page (https, own certificate) and its server info (http).</summary>
    sealed class Sunshine : IDisposable
    {
        public readonly List<string> Requests = new(); public string Password = "Abc-1234!"; public bool OldApi, Accept = true; public readonly string Dir;
        readonly TcpListener web, info; readonly X509Certificate2 cert; const string Id = "0123456789abcdef0123456789abcdef"; readonly string ip;
        public Sunshine(string ip, string dir)
        {
            Dir = dir; this.ip = ip;
            using var rsa = RSA.Create(2048); using var c = new CertificateRequest("CN=Sunshine Gamestream Host", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(1));
            cert = X509CertificateLoader.LoadPkcs12(c.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.Exportable);
            web = Listen(Sys.WebPort); info = Listen(Sys.StreamPort);   // throws when the address is taken: then nothing is sent anywhere
            Task.Run(() => Loop(web, true)); Task.Run(() => Loop(info, false));
        }
        TcpListener Listen(int port) { var l = new TcpListener(IPAddress.Parse(ip), port); l.Start(); return l; }
        void Loop(TcpListener l, bool tls)
        {
            while (true)
            {
                TcpClient c; try { c = l.AcceptTcpClient(); } catch { return; }
                Task.Run(() => { try { using (c) { Stream s = c.GetStream(); if (tls) { var x = new SslStream(s); x.AuthenticateAsServer(cert); s = x; } Answer(s, tls); } } catch { } });
            }
        }
        void Answer(Stream s, bool tls)
        {
            var sb = new StringBuilder(); int b; while (!sb.ToString().EndsWith("\r\n\r\n") && (b = s.ReadByte()) >= 0) sb.Append((char)b);
            var head = sb.ToString(); if (head.Length == 0) return; var line = head.Split("\r\n")[0].Split(' ');
            string H(string n) => head.Split("\r\n").FirstOrDefault(h => h.StartsWith(n + ":", StringComparison.OrdinalIgnoreCase))?[(n.Length + 1)..].Trim();
            var body = new byte[int.Parse(H("Content-Length") ?? "0")]; if (H("Expect") != null) s.Write(Lat.GetBytes("HTTP/1.1 100 Continue\r\n\r\n")); s.ReadExactly(body);
            int status = 200; string type = "application/json", answer;
            if (!tls) { type = "application/xml"; answer = "<root><hostname>OFFICE &amp; PC</hostname></root>"; }
            else
            {
                var text = Encoding.UTF8.GetString(body);
                lock (Requests) Requests.Add($"{line[0]} {line[1]} | {H("Authorization")} | {H("Content-Type")} | {H("Origin")}{H("Referer")}{H("Expect")} | {text}");
                if (H("Authorization") != "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("kopru:" + Password))) { status = 401; answer = "{\"status\":false}"; }
                else if (line[0] == "GET") { if (OldApi) { status = 404; answer = "{}"; } else answer = "{\"pairings\":[{\"id\":\"ffff\",\"name\":\"x\",\"address\":\"10.0.0.9\"}" + (File.Exists(Path.Combine(Dir, "pair.args")) ? ",{\"id\":\"" + Id + "\",\"name\":\"\",\"address\":\"127.0.0.1\"}" : "") + "]}"; }
                else { if (Accept) File.WriteAllText(Path.Combine(Dir, "paired"), ""); answer = Accept ? "{\"status\":true}" : "{\"status\":false}"; }
            }
            var a = Encoding.UTF8.GetBytes(answer); s.Write(Lat.GetBytes($"HTTP/1.1 {status} X\r\nContent-Type: {type}\r\nContent-Length: {a.Length}\r\nConnection: close\r\n\r\n")); s.Write(a); s.Flush();
        }
        public void Dispose() { web.Stop(); info.Stop(); }
    }

    /// <summary>Records what a client sends to port 47970 and gives a fixed answer.</summary>
    static string Record(string ip, byte[] answer, int expected, Action client)
    {
        var l = new TcpListener(IPAddress.Parse(ip), ClipSync.Port); l.Start();
        try
        {
            var t = Task.Run(() => { using var c = l.AcceptTcpClient(); var s = c.GetStream(); s.ReadTimeout = 4000; var got = new MemoryStream(); var b = new byte[4096]; while (got.Length < expected) { int n; try { n = s.Read(b); } catch { break; } if (n <= 0) break; got.Write(b, 0, n); } Thread.Sleep(60); while (s.DataAvailable) { int n = s.Read(b); got.Write(b, 0, n); } s.Write(answer); s.Flush(); return Convert.ToHexString(got.ToArray()); });
            var c = Task.Run(client); Pump(8, () => t.IsCompleted && c.IsCompleted); return t.IsCompletedSuccessfully ? t.Result : "nothing";
        }
        finally { l.Stop(); }
    }
    static string Hex(params object[] parts) => Convert.ToHexString(parts.SelectMany(p => p switch { string s => new[] { (byte)Encoding.UTF8.GetByteCount(s) }.Concat(Encoding.UTF8.GetBytes(s)), int i => BitConverter.GetBytes(i), byte[] b => b, _ => throw new ArgumentException() }).ToArray());
    static byte[] Raw(params object[] parts) => Convert.FromHexString(Hex(parts));

    // ---------- tests ----------

    static void Engine(string box)
    {
        var tool = Path.Combine(box, "tool"); Directory.CreateDirectory(tool); Environment.SetEnvironmentVariable("BRIDGE_TEST_TOOL", tool); MacSys.Setup();
        Section("texts", Texts); Section("settings", () => Settings(box)); Section("wire", Wire); Section("clipboard", Clipboard); Section("old peer", OldPeer); Section("mac serves", OnlyGot);
        Section("pairing", () => Pairing(box)); Section("files", () => Send(box, tool)); Section("mac rules", Rules); Section("policy", Policy); Section("update", Update); Section("update script", () => Swap(box)); Section("window", () => Whole(box, tool, null));
        if (OperatingSystem.IsMacOS()) Section("macOS", () => RealMac(box));
    }

    static string part;   // --part=pairing runs only that section, --part=-pairing everything else
    static void Section(string name, Action a) { if (part != null && (part[0] == '-' ? part[1..].Split(',').Contains(name) : !part.Split(',').Contains(name))) return; try { a(); } catch (Exception e) { Check(name + ": no exception", false, string.Join(" | ", e.ToString().Split("\n").Where((l, i) => i == 0 || l.Contains("Bridge.")).Take(4).Select(l => l.Trim()))); } finally { Sys.TestTool = null; Sys.Offline = true; } }

    static void Texts()
    {
        Dictionary<string, string> Own(string l) { var d = new Dictionary<string, string>(); using var r = new StreamReader(typeof(Loc).Assembly.GetManifestResourceStream($"Bridge.Strings.mac.{l}.txt"), Encoding.UTF8); Loc.Parse(r.ReadToEnd(), d); return d; }
        var en = Own("en"); var tr = Own("tr"); Dictionary<string, string> all = Loc.Load("en"), allTr = Loc.Load("tr");
        Check("mac texts: same keys", en.Keys.ToHashSet().SetEquals(tr.Keys), string.Join(" ", en.Keys.Except(tr.Keys).Concat(tr.Keys.Except(en.Keys)))); Check("all texts: same keys", all.Keys.ToHashSet().SetEquals(allTr.Keys));
        string Holes(string s) => string.Concat(System.Text.RegularExpressions.Regex.Matches(s, @"\{\d\}").Select(m => m.Value).Distinct().Order());
        Check("same {n} in both", all.All(k => Holes(k.Value) == Holes(allTr[k.Key])), string.Join(" ", all.Where(k => Holes(k.Value) != Holes(allTr[k.Key])).Select(k => k.Key)));
        Check("no empty text", all.Values.Concat(allTr.Values).All(v => v.Trim().Length > 0));
        var dir = new DirectoryInfo(AppContext.BaseDirectory); while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Mac", "MainWindow.cs"))) dir = dir.Parent;
        if (dir == null) { Console.WriteLine("skip  used keys (sources not found)"); return; }
        var shared = "Model Json Link ClipSync Files Notes Labels LinkStats StreamPolicy Loc Updates".Split(' ').Select(n => Path.Combine(dir.FullName, "src", n + ".cs"));
        var code = string.Join("\n", Directory.GetFiles(Path.Combine(dir.FullName, "Mac"), "*.cs").Where(f => !f.EndsWith("MacTests.cs")).Concat(shared).Select(File.ReadAllText));
        var used = System.Text.RegularExpressions.Regex.Matches(code, "\"((?:[a-z]+\\.)+[a-z0-9]+)\"").Select(m => m.Groups[1].Value).Where(k => k != "lock.txt" && (all.ContainsKey(k) || System.Text.RegularExpressions.Regex.IsMatch(k, @"^(mac|set|panel|card|main|add|files|note|upd|hk|pw|pwc|setup|lock|tray|stats|route|q|keys|pair|connect|recv|drop|clip|send|date|app|err|ts)\."))).ToHashSet();
        foreach (var id in new[] { "start", "keys", "limits", "files", "perm" }) { used.Add($"mac.help.{id}.title"); used.Add($"mac.help.{id}.body"); }
        Check("every used text exists (" + used.Count + ")", used.All(all.ContainsKey), string.Join(" ", used.Where(k => !all.ContainsKey(k))));
        Check("no unused mac text", en.Keys.All(used.Contains), string.Join(" ", en.Keys.Where(k => !used.Contains(k))));
        var never = new[] { "keys.alttab", "keys.winthere" };   // in the shared code, but no Mac screen shows them (nor host.*)
        var windowsWords = used.Where(all.ContainsKey).Where(k => System.Text.RegularExpressions.Regex.IsMatch(all[k], @"Start with Windows|right-click|\btray\b|Windows permission|this PC\b|Repair|\bCtrl\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && k != "mac.help.keys.body" && !k.StartsWith("host.")).ToList();
        Check("no Windows-only words in texts a Mac shows", windowsWords.Count == 0, string.Join(" ", windowsWords));
        foreach (var k in used.Where(k => !en.ContainsKey(k) && !never.Contains(k) && all.ContainsKey(k) && (all[k].Contains("Windows") || allTr[k].Contains("Windows")))) Check("Windows mentioned only on purpose: " + k, false, all[k]);
    }

    static void Settings(string box)
    {
        var c = new AppConfig { Quality = "hq", DisplayMode = "windowed", Language = "tr" }; c.SetPassword("Abc-1234!"); Check("password saved", Keychain.Save(c));
        c.Computers.Add(new Computer { Name = "ŞİRİN", Address = "192.168.1.20", Favorite = true, LineKbps = 15000, LineAt = DateTime.Now.ToString("o") }); c.Save();
        var text = File.ReadAllText(Path.Combine(box, "data", "config.json")); Check("the settings file never holds the password check value", !text.Contains(c.PassHash) && !text.Contains(c.PassSalt));
        var d = AppConfig.Load(); Check("read back", d.Quality == "hq" && d.DisplayMode == "windowed" && d.Computers.Single().Name == "ŞİRİN" && d.Computers[0].Favorite && d.Computers[0].KnownLine() == 15000);
        Check("password: right and wrong", d.CheckPassword("Abc-1234!") && !d.CheckPassword("abc-1234!") && !d.CheckPassword(null)); Eq("language before the rest", "tr", AppConfig.PeekLanguage());
        File.Delete(Path.Combine(box, "data", "config.json")); var e = AppConfig.Load(); var f = new AppConfig(); Keychain.Fill(f); Check("settings deleted: still locked", e == null && f.CheckPassword("Abc-1234!"));
        File.WriteAllText(Path.Combine(box, "data", "config.json"), "{\"PassHash\":\"forged\",\"PassSalt\":\"AAAA\",\"Quality\":\"weird\",\"DisplayMode\":\"x\"}"); d = AppConfig.Load(); Check("a password written into the file is ignored", d.CheckPassword("Abc-1234!")); Check("unknown values become the defaults", d.Quality == "auto" && d.DisplayMode == "fullscreen" && d.KeepInTray);
        File.WriteAllText(Path.Combine(box, "data", "config.json"), "{\"Computers\":[{\"Name\":\"PC\",\"Address\":\"1\"}]}"); File.Move(Path.Combine(box, "data", "lock.txt"), Path.Combine(box, "lock.away")); d = AppConfig.Load(); Check("password not readable: the computers stay", d.Computers.Count == 1 && string.IsNullOrEmpty(d.PassHash) && !d.CheckPassword("Abc-1234!")); File.Move(Path.Combine(box, "lock.away"), Path.Combine(box, "data", "lock.txt")); File.WriteAllText(Path.Combine(box, "data", "config.json"), "{broken"); Check("broken file: no crash", AppConfig.Load() == null); File.Delete(Path.Combine(box, "data", "config.json")); File.Delete(Path.Combine(box, "data", "lock.txt"));
        var j = (Dictionary<string, object>)Json.Parse("{\"a\":[1,\"x\",true,null],\"b\":{\"c\":2.5}}"); Check("JSON as on Windows", j["a"] is object[] { Length: 4 } l && l[0] is int && (string)l[1] == "x" && l[2] is true && l[3] == null);
    }

    /// <summary>Byte for byte what docs\PROTOCOL.md says. Tests\Mac checks the same bytes against the released Windows sources.</summary>
    static void Wire()
    {
        var ip = Ip(1); Sys.TestTool = "x"; const string me = "MACBOOK"; var pc = new Pc();
        Eq("port", 47970, ClipSync.Port); Eq("Sunshine user", "kopru", Sys.SunUser);
        Eq("PICK", Hex("PICK", me), Record(ip, Raw("OK"), 13, () => ClipSync.RequestPick(ip))); bool set = false; Eq("SCREEN", Hex("SCREEN", 2), Record(ip, Raw("OK"), 11, () => set = ClipSync.SetScreen(ip, 2))); Check("SCREEN answer", set);
        bool known = true; List<int[]> seen = null; Record(ip, Raw(2, 1, 2560, 1440, new byte[] { 0 }, 2, 1920, 1080, new byte[] { 1 }, 1), 8, () => seen = ClipSync.GetScreens(ip, out known)); Check("SCREENS since 0.0.10: the one in the picture is marked, not the main one", known && seen is { Count: 2 } && seen[0][3] == 1 && seen[1][3] == 0);
        List<int[]> l = null; Eq("SCREENS", Hex("SCREENS"), Record(ip, Raw(2, 1, 2560, 1440, new byte[] { 1 }, 2, 1920, 1080, new byte[] { 0 }), 8, () => l = ClipSync.GetScreens(ip))); Check("SCREENS answer", l is { Count: 2 } && l[0].SequenceEqual(new[] { 1, 2560, 1440, 1 }) && l[1].SequenceEqual(new[] { 2, 1920, 1080, 0 }));
        Eq("SPEED", Hex("SPEED"), Record(ip, Array.Empty<byte>(), 6, () => ClipSync.MeasureKbps(ip)));
        Eq("GOT", Hex("GOT", me, 2, "a.txt", "ş.zip"), Record(ip, Raw("OK"), 34, () => ClipSync.TellArrived(ip, new[] { "a.txt", "ş.zip" })));
        Eq("SYNC", Hex("SYNC", me, 125), Record(ip, Raw(7), 17, () => pc.Sync.Poll(ip, 125, false, false))); Pump(0.3);
        var text = "Merhaba\r\ndünya"; pc.Copy(text); Eq("PUT", Hex("PUT", Encoding.UTF8.GetByteCount(text), Encoding.UTF8.GetBytes(text)), Record(ip, Raw("OK"), 23, () => Dispatcher.UIThread.Post(() => pc.Sync.Push(ip))));
        pc.Sync.Dispose();
        var a = Sys.StreamArgs("192.168.1.5", true, 2560, 1440, 60, new AppConfig()); Eq("Moonlight's command line", "stream 192.168.1.5 Desktop --resolution 2560x1440 --fps 60 --display-mode windowed --capture-system-keys fullscreen --no-absolute-mouse --no-audio-on-host --keep-awake --quit-after", string.Join(" ", a));
    }

    static void Clipboard()
    {
        var ip = Ip(1); Sys.TestTool = "x"; ClipSync.ServesAll = true;
        try
        {
            Pc here = new(), there = new(); bool silent = false; here.Sync.PeerSilent = () => silent = true; void Poll() => here.Sync.Poll(ip, 125, true, false);
            here.Copy("first"); there.Copy("old text there"); here.Sync.StartPeer(ip);
            Check("other Bridge closed: noticed", Pump(15, () => silent, Poll)); there.Sync.ListenForTest(ip); Check("sent once it is back", Pump(5, () => there.Text == "first", Poll)); Pump(0.4, null, Poll); Eq("own paste isn't brought back", 0, here.Pulls);
            there.Copy("A"); Check("copied there -> here", Pump(4, () => here.Text == "A", Poll)); here.Copy("B"); here.Sync.Push(ip); Check("copied here -> there", Pump(4, () => there.Text == "B")); there.Copy("A"); Check("the same text again", Pump(4, () => here.Text == "A", Poll));
            there.Locked = true; here.Copy("E"); Poll(); Pump(0.5); there.Locked = false; Check("locked there for a moment: tried again", Pump(5, () => there.Text == "E", Poll)); there.Copy(null); Pump(0.6, null, Poll); Eq("a picture there leaves the text here", "E", here.Text);
            var big = new string('ş', 900_000); here.Copy(big); Check("large text", Pump(8, () => there.Text == big, Poll)); Check("who is connected", there.Sync.Viewer is { Name: "MACBOOK", IdleSeconds: 125 });
            var speed = Wait(() => ClipSync.MeasureKbps(ip)); Check("speed measured", speed > 10_000, speed + " kbps"); here.Sync.Dispose(); there.Sync.Dispose();
        }
        finally { ClipSync.ServesAll = false; }
    }

    static void OldPeer()
    {
        var ip = Ip(2); Sys.TestTool = "x"; string text = "before"; var l = new TcpListener(IPAddress.Parse(ip), ClipSync.Port); l.Start();
        Task.Run(() => { while (true) try { using var c = l.AcceptTcpClient(); var r = new BinaryReader(c.GetStream()); var w = new BinaryWriter(c.GetStream()); var cmd = r.ReadString(); if (cmd == "PUT") { text = Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32())); w.Write("OK"); } else if (cmd == "GET") { var b = Encoding.UTF8.GetBytes(text); w.Write(b.Length); w.Write(b); } w.Flush(); } catch (SocketException) { return; } catch (ObjectDisposedException) { return; } catch (InvalidOperationException) { return; } catch { } });
        var pc = new Pc(); pc.Copy("mine"); pc.Sync.StartPeer(ip); void Poll() => pc.Sync.Poll(ip, 0, true, false);
        Check("older Bridge: sending", Pump(4, () => text == "mine", Poll)); Pump(0.8, null, Poll); text = "from the old one"; Check("older Bridge: receiving", Pump(6, () => pc.Text == "from the old one", Poll)); pc.Sync.Dispose(); l.Stop();
    }

    /// <summary>A Mac answers "files have arrived" and nothing else.</summary>
    static void OnlyGot()
    {
        var ip = Ip(3); Sys.TestTool = "x"; var pc = new Pc(); pc.Copy("secret"); string got = null; pc.Sync.FilesArrived = (f, n) => got = f + ":" + string.Join(",", n); pc.Sync.ListenForTest(ip); Check("GOT nobody asked for", Ask("GOT", "X", 1, "a").Length == 0 && got == null); pc.Sync.Expect("100.64.0.1"); Check("GOT from another computer", Ask("GOT", "X", 1, "a").Length == 0); pc.Sync.Expect(Me(ip));
        byte[] Ask(params object[] q) => Wait(() => { using var c = new TcpClient(); c.Connect(ip, ClipSync.Port); var s = c.GetStream(); s.ReadTimeout = 3000; s.Write(Raw(q)); var m = new MemoryStream(); try { s.CopyTo(m); } catch (IOException) { } return m.ToArray(); });
        Check("GET, PUT, SYNC, SPEED, SCREENS, PICK: no answer", Ask("GET").Length == 0 && Ask("PUT", 3, new byte[] { 65, 66, 67 }).Length == 0 && Ask("SYNC", "X", 0).Length == 0 && Ask("SPEED").Length == 0 && Ask("SCREENS").Length == 0 && Ask("PICK", "X").Length == 0); Eq("clipboard untouched", "secret", pc.Text);
        Check("GOT", Ask("GOT", "OFFICE-PC", 1, "a.zip").SequenceEqual(Raw("OK")) && Pump(2, () => got == "OFFICE-PC:a.zip"), got); Check("one request, one answer", !pc.Sync.Listening && Ask("GOT", "X", 1, "b").Length == 0); pc.Sync.Expect(Me(ip)); Check("nonsense doesn't stop it", Ask(new byte[] { 255, 255, 255, 255, 255, 255 }).Length == 0 && Ask("GOT", "X", 0).Length == 3); pc.Sync.Dispose();
    }

    static void Pairing(string box)
    {
        string dir = Path.Combine(box, "tool-pair"), ip = Ip(1); Directory.CreateDirectory(dir); var old = Environment.GetEnvironmentVariable("BRIDGE_TEST_TOOL"); Environment.SetEnvironmentVariable("BRIDGE_TEST_TOOL", dir);
        void Clean() { foreach (var f in Directory.GetFiles(dir)) File.Delete(f); }
        Sys.TestTool = Environment.ProcessPath; Sys.Offline = false;
        try
        {
            using var s = new Sunshine(ip, dir); var steps = new List<string>();
            var auth = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("kopru:Abc-1234!"));
            Eq("paired", null, Wait(() => Sys.Pair(ip, "Abc-1234!", steps.Add), 60)); var a = File.ReadAllText(Path.Combine(dir, "pair.args")).Split('\n'); Check("Moonlight's pairing command", a.Length == 4 && a[1] == ip && a[2] == "--pin" && a[3].Length == 4 && a[3].All(char.IsDigit), string.Join(" ", a));
            Eq("first question to Sunshine", $"GET /api/pin | {auth} |  |  | ", s.Requests[0]); var body = (Dictionary<string, object>)Json.Parse(s.Requests[^1].Split(" | ")[4]);
            Check("the answer to Sunshine", s.Requests[^1].StartsWith($"POST /api/pin | {auth} | application/json |  | ") && (string)body["pairing_id"] == "0123456789abcdef0123456789abcdef" && (string)body["pin"] == a[3] && (string)body["name"] == Sys.MachineName && body.Count == 3, s.Requests[^1]); Eq("steps shown", 2, steps.Count);
            Clean(); s.Requests.Clear(); Eq("wrong password", Loc.T("pw.wrong"), Wait(() => Sys.Pair(ip, "nope", _ => { }))); Check("then Moonlight isn't started", !File.Exists(Path.Combine(dir, "pair.args")));
            s.Accept = false; Eq("refused", Loc.T("pair.rejected"), Wait(() => Sys.Pair(ip, "Abc-1234!", _ => { }), 60)); s.Accept = true; Clean();
            s.OldApi = true; s.Requests.Clear(); Eq("older Sunshine", null, Wait(() => Sys.Pair(ip, "Abc-1234!", _ => { }), 60)); body = (Dictionary<string, object>)Json.Parse(s.Requests[^1].Split(" | ")[4]); Check("older Sunshine: only PIN and name", body.Count == 2 && body.ContainsKey("pin") && body.ContainsKey("name"));
            Eq("computer's name", "OFFICE & PC", Wait(() => Sys.ServerName(ip)));
        }
        finally { Environment.SetEnvironmentVariable("BRIDGE_TEST_TOOL", old); Clean(); }
        Eq("nobody there", Loc.T("pair.unreachable"), Wait(() => Sys.Pair(OperatingSystem.IsMacOS() ? "127.0.0.1" : Ip(3), "x", _ => { })));
    }

    static void Send(string box, string tool)
    {
        Sys.TestTool = Environment.ProcessPath; var src = Path.Combine(box, "gönder"); Directory.CreateDirectory(Path.Combine(src, "Klasör", "alt", "boş")); var data = new byte[3_000_000]; new Random(5).NextBytes(data);
        File.WriteAllBytes(Path.Combine(src, "tatil fotoğrafı.jpg"), data); File.WriteAllText(Path.Combine(src, "Klasör", "ş.txt".Normalize(NormalizationForm.FormD)), "a"); File.WriteAllText(Path.Combine(src, "Klasör", ".DS_Store"), "x"); File.WriteAllText(Path.Combine(src, "Klasör", "alt", "b.txt"), "b"); if (OperatingSystem.IsMacOS()) { File.WriteAllText(Path.Combine(src, "Klasör", "a?.txt"), "1"); File.WriteAllText(Path.Combine(src, "Klasör", "a*.txt"), "2"); }
        bool link = false; var outside = Path.Combine(box, "outside"); Directory.CreateDirectory(outside); File.WriteAllText(Path.Combine(outside, "secret.txt"), "s"); try { Directory.CreateSymbolicLink(Path.Combine(src, "Klasör", "link"), outside); link = true; } catch { }
        File.WriteAllText(Path.Combine(tool, "status.json"), "{\"Peer\":{\"k1\":{\"HostName\":\"other\",\"DNSName\":\"other.tail.ts.net.\",\"TailscaleIPs\":[\"100.64.0.8\"],\"Online\":true,\"CurAddr\":\"\"},\"k2\":{\"HostName\":\"DESKTOP-9\",\"DNSName\":\"office-pc.tail.ts.net.\",\"TailscaleIPs\":[\"fd7a::1\",\"100.64.0.9\"],\"Online\":true,\"CurAddr\":\"1.2.3.4:5\"}}}");
        var c = new Computer { Name = "OFFICE-PC", Address = "192.168.1.20" }; long done = 0, total = 0;
        Eq("sent", null, Wait(() => Files.Send(c, new[] { Path.Combine(src, "tatil fotoğrafı.jpg"), Path.Combine(src, "Klasör") }, (_, d, t) => { done = d; total = t; }, CancellationToken.None), 60)); Check("progress ends at 100%", done == total && total > data.Length);
        var got = Path.Combine(tool, "received"); Check("file arrives unchanged", File.ReadAllBytes(Path.Combine(got, "tatil fotoğrafı.jpg")).AsSpan().SequenceEqual(data));
        var a = File.ReadAllText(Path.Combine(tool, "file.args")).Split('\n'); Eq("Tailscale's command", "file cp --name Klasör.zip - 100.64.0.9:", string.Join(" ", a)); Eq("Tailscale runs as a command line tool", "1", File.ReadAllText(Path.Combine(tool, "file.env")));
        using (var z = ZipFile.OpenRead(Path.Combine(got, "Klasör.zip"))) { var names = z.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal).ToList(); var want = new List<string> { "Klasör/alt/b.txt", "Klasör/alt/boş/", "Klasör/ş.txt" }; if (OperatingSystem.IsMacOS()) want.AddRange(new[] { "Klasör/a_.txt", "Klasör/a_ (2).txt" }); Check("folder as .zip: Windows names, no .DS_Store, links left out" + (link ? "" : " (no link rights here)"), names.ToHashSet().SetEquals(want), string.Join(" | ", names)); }
        File.WriteAllText(Path.Combine(tool, "refuse"), "can't send: Taildrop is not enabled"); Eq("Taildrop off: explained", Loc.T("files.taildropoff"), Wait(() => Files.Send(c, new[] { Path.Combine(src, "tatil fotoğrafı.jpg") }, (_, _, _) => { }, CancellationToken.None))); File.Delete(Path.Combine(tool, "refuse"));
        Eq("not on Tailscale", Loc.F("files.notonts", "X"), Wait(() => Files.Send(new Computer { Name = "X", Address = "192.168.1.9" }, new[] { src }, (_, _, _) => { }, CancellationToken.None))); var cts = new CancellationTokenSource(); Eq("cancelled", "", Wait(() => Files.Send(c, new[] { Path.Combine(src, "tatil fotoğrafı.jpg") }, (_, _, _) => cts.Cancel(), cts.Token)));
        Check("nothing left in the temp folder", !Directory.GetDirectories(Path.GetTempPath(), "Bridge-????????").Any(d => Directory.GetCreationTime(d) > DateTime.Now.AddMinutes(-2)));
    }

    static void Rules()
    {
        foreach (var (a, b) in new[] { ("a:b?.txt", "a_b_.txt"), ("son.", "son"), ("nul.txt", "_nul.txt"), ("com1", "_com1"), ("comic.txt", "comic.txt"), ("s\u0327.txt", "ş.txt"), ("...", "_") }) Eq("Windows name of " + a, b, MacFiles.WindowsName(a));
        Check("a received name is never a path", ClipSync.PlainName("../../x.app") == "x.app" && ClipSync.PlainName("/Applications/x.app") == "x.app" && ClipSync.PlainName(@"C:\Windows\a.exe") == "a.exe" && ClipSync.PlainName("..") == "_" && ClipSync.PlainName("tatil .jpg") == "tatil .jpg");
        Eq("clipboard to Windows", "a\r\nb\r\nc", MacClipboard.ToWindows("a\nb\r\nc")); Eq("clipboard to Mac", "a\nb", MacClipboard.ToMac("a\r\nb")); Eq("computer name", "Deniz-MacBook", MacSys.Clean("Deniz-MacBook.local")); Eq("long computer name", 40, MacSys.Clean(new string('x', 80)).Length);
        int w = 5120, h = 2880; Sys.FitVideo(ref w, ref h); Check("5K screen: 4K picture", w == 3840 && h == 2160, w + "x" + h); w = 3024; h = 1964; Sys.FitVideo(ref w, ref h); Check("MacBook screen as it is", w == 3024 && h == 1964); w = 5120; h = 1440; Sys.FitVideo(ref w, ref h); Check("very wide screen", w == 4096 && h == 1152, w + "x" + h);
        MacSys.Rect4 R(double x, double y, double ww, double hh) => new() { X = x, Y = y, W = ww, H = hh }; var d = R(0, 0, 1512, 982);
        Check("full screen", MacSys.Covers(d, d) && MacSys.Covers(R(0, 38, 1512, 944), d)); Check("a window", !MacSys.Covers(R(0, 38, 1512, 860), d) && !MacSys.Covers(R(100, 100, 1000, 700), d) && !MacSys.Covers(R(1512, 0, 1512, 982), d));
        var ww = new WindowWatch(); bool? F(int id, params bool[] m) { bool? x = null; foreach (var b in m) x = ww.Feed(id, b) ?? x; return x; } Check("Moonlight's own small window isn't a change", F(1, true, true, true) == null && F(2, false, false, false) == null && F(1, true, true) == null); Check("a real switch is, once it has settled", F(2, false, false) == null && F(2, true) == null && F(2, true) == true && F(2, true) == null && F(2, false, false) == false);
        Eq("panel shortcut", "⌃⇧X", Hotkey.Format(Hotkey.Default)); Eq("pressed keys", Hotkey.Default, Hotkey.From(Key.X, KeyModifiers.Control | KeyModifiers.Shift)); Check("not usable", Hotkey.From(Key.X, KeyModifiers.Shift) == 0 && Hotkey.From(Key.X, KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift) == 0 && Hotkey.From(Key.X, 0) == 0); Eq("F5 alone", "F5", Hotkey.Format(Hotkey.From(Key.F5, 0))); Eq("⌥⌘P", "⌥⌘P", Hotkey.Format(Hotkey.From(Key.P, KeyModifiers.Alt | KeyModifiers.Meta)));
        Check("login item is valid", System.Xml.Linq.XDocument.Parse(LoginItem.Plist("/Applications/A & B/Bridge.app")).Descendants("array").Single().Elements().Select(x => x.Value).SequenceEqual(new[] { "/usr/bin/open", "-g", "-a", "/Applications/A & B/Bridge.app", "--args", "--tray" })); Check("only from Applications", LoginItem.BundleOf("/Applications/Bridge.app/Contents/MacOS/") == "/Applications/Bridge.app" && LoginItem.BundleOf("/Users/x/Applications/Bridge.app/Contents/MacOS/") != null && LoginItem.BundleOf("/Volumes/Bridge 0.0.8/Bridge.app/Contents/MacOS/") == null && LoginItem.BundleOf("/private/var/folders/x/AppTranslocation/y/d/Bridge.app/Contents/MacOS/") == null);
        Check("feedback mail", MainWindow.FeedbackMail().StartsWith("mailto:creapsgame@gmail.com?subject=Bridge%20" + Sys.Version)); Check("version", System.Text.RegularExpressions.Regex.IsMatch(Sys.Version, @"^\d+\.\d+\.\d+$"), Sys.Version);
        Check("addresses", Sys.IsLocalAddress("192.168.1.5") && !Sys.IsLocalAddress("100.64.1.1") && Sys.IsTailscale("100.100.1.2") && !Sys.IsTailscale("192.168.1.1")); Eq("bitrate 1440p60", 40000, Sys.MoonlightDefaultKbps(2560, 1440, 60));
    }

    static void Policy()
    {
        var c = new Computer(); var p = new StreamPolicy(); Eq("nothing known", -1, p.CachedSpeed(c, 20000)); p.Measured(c, 40000); Eq("good measurement kept", 40000, p.CachedSpeed(c, 20000)); Eq("70% of the line", 28000, StreamPolicy.StartCap(c, 40000)); Eq("no measurement, no limit", 0, StreamPolicy.StartCap(c, 0));
        Check("first drop: again at the same speed", p.Ended(c, true, 20000, 4) && c.KbpsCap == 0); Eq("measured again after a drop", -1, p.CachedSpeed(c, 20000)); Check("second drop: slower", p.Ended(c, true, 20000, 1) && c.KbpsCap == 15000 && p.ProbeMinutes == 6); Eq("limit counts at the next start", 15000, StreamPolicy.StartCap(c, 40000));
        Check("third yes, fourth no", p.Ended(c, true, 15000, 1) && !p.Ended(c, true, 15000, 1)); c.KbpsCap = 15000; Check("a good session eases the limit", !p.Ended(c, false, 15000, 30) && c.KbpsCap == 18750); p.ClearCap(c); Eq("chosen by hand: no limit", 0, c.KbpsCap);
    }

    static void Update()
    {
        string Rel(string v, string arch, string host = "https://github.com/onuravci-github/Bridge/releases/download/v") => $"{{\"tag_name\":\"v{v}\",\"body\":\"## What's new\\n- Faster\\n\\n## Türkçe\\n- Daha hızlı\",\"assets\":[{{\"name\":\"Bridge-{v}-Setup.exe\",\"browser_download_url\":\"{host}{v}/Bridge-{v}-Setup.exe\"}}" + (arch == null ? "" : $",{{\"name\":\"Bridge-{v}-Mac-{arch}.zip\",\"browser_download_url\":\"{host}{v}/Bridge-{v}-Mac-{arch}.zip\"}},{{\"name\":\"Bridge-{v}-Mac-{arch}.zip.sha256\",\"browser_download_url\":\"{host}{v}/Bridge-{v}-Mac-{arch}.zip.sha256\"}}") + "]}";
        var a = Creaps.Updates.UpdateStatus.Available; var i = MacUpdate.Read(Rel("9.0.0", "arm64"), "arm64", "0.0.8"); Check("newer version found", i.Status == a && i.SetupName == "Bridge-9.0.0-Mac-arm64.zip" && i.Notes("tr") == "- Daha hızlı" && i.Notes("en").Contains("Faster"));
        Check("only for Windows: not offered", MacUpdate.Read(Rel("9.0.0", null), "arm64", "0.0.8").Status != a); Check("other processor: not offered", MacUpdate.Read(Rel("9.0.0", "x64"), "arm64", "0.0.8").Status != a); Check("same version: not offered", MacUpdate.Read(Rel("0.0.8", "arm64"), "arm64", "0.0.8").Status != a); Check("files from elsewhere: refused", MacUpdate.Read(Rel("9.0.0", "arm64", "https://example.com/v"), "arm64", "0.0.8").Status != a); Check("not installed: no update", !MacUpdate.CanUpdate);
    }

    /// <summary>Bridge's real window connects to a pretend computer: password, connect, clipboard, dropped line, end. host = a Windows Bridge, or null.</summary>
    static void Whole(string box, string tool, Host host)
    {
        var ip = Ip(1); Sys.TestTool = Environment.ProcessPath; ClipSync.ServesAll = true; Pc there = null; using var sun = new Sunshine(ip, tool); MainWindow w = null;
        try
        {
            if (host != null) host.Ask("listen\t" + ip); else { there = new Pc(); there.Sync.ListenForTest(ip); }
            string There() => host == null ? there.Text : host.Text(); void CopyThere(string t) { if (host == null) there.Copy(t); else host.Copy(t); }
            w = new MainWindow(null, null); w.BringUp(); Pump(0.3); T One<T>(string name) where T : Control => w.GetVisualDescendants().OfType<T>().First(x => x.Name == name); void Press(string text) => w.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text)).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            One<TextBox>("pw1").Text = "Abc-1234!"; One<TextBox>("pw2").Text = "Abc-1234"; Press(Loc.T("setup.go")); Check("setup: different passwords refused", w.Locked); One<TextBox>("pw2").Text = "Abc-1234!"; Press(Loc.T("setup.go")); Check("setup finished", !w.Locked);
            w.Lock(); Pump(0.2); One<TextBox>("pw").Text = "wrong"; Press(Loc.T("lock.open")); Check("wrong password", w.Locked); One<TextBox>("pw").Text = "Abc-1234!"; Press(Loc.T("lock.open")); Check("unlocked", !w.Locked);
            var here = new Pc(w.ClipForTest); here.Copy("from the Mac"); Sys.Offline = false; var c = new Computer { Name = "OFFICE-PC", Address = ip }; w.Settings.Computers.Add(c);
            _ = w.ConnectForTest(c); Check("picture started", Pump(25, () => w.Streaming && File.Exists(Path.Combine(tool, "stream.args")))); var a = File.ReadAllText(Path.Combine(tool, "stream.args")).Split('\n'); Check("with the right options", a[1] == ip && a.Contains("--quit-after") && a.Contains("borderless") && a.Contains("--bitrate"), string.Join(" ", a)); Check("line measured first", c.LineKbps > 0, c.LineKbps);
            Check("window hidden, menu knows", !w.IsVisible && w.MenuItems().Any(m => m.text == Loc.T("panel.quit"))); Check("text goes over", Pump(6, () => There() == "from the Mac")); /* what is copied there before the first question counts as "was there already" */ if (there != null) Pump(6, () => there.Sync.Viewer?.Name != null); Pump(there == null ? 1.5 : 0.3); CopyThere("from there"); Check("text comes over", Pump(6, () => here.Text == "from there")); if (host != null) Check("the other computer knows who is connected", host.Ask("viewer").Split('\t') is { Length: 4 } v && Host.U(v[2]) == Sys.MachineName, host.Ask("viewer"));
            int first = w.StreamPid; w.Lock(); File.WriteAllText(Path.Combine(tool, "drop"), ""); Check("line dropped: opens again by itself, also while locked", Pump(25, () => w.Streaming && w.StreamPid != first)); Eq("one drop: no limit", 0, c.KbpsCap); Check("still locked", w.Locked); w.BringUp(); Pump(0.2); One<TextBox>("pw").Text = "Abc-1234!"; Press(Loc.T("lock.open")); int again = w.StreamPid; w.Settings.Quality = "smooth"; File.Delete(Path.Combine(tool, "stream.args")); w.Reopen(); Check("new quality: opens again", Pump(25, () => w.Streaming && w.StreamPid != again && File.Exists(Path.Combine(tool, "stream.args")))); Pump(0.1); Check("at the new size", File.ReadAllText(Path.Combine(tool, "stream.args")).Contains("x1080"));
            if (there != null) { there.Sync.Dispose(); there = null; OtherScreen(w, ip, tool); }
            w.StopStream(); w.StopStream(); Check("disconnected, window back", Pump(12, () => !w.Streaming && w.IsVisible)); Check("last connection noted", c.LastUsedTime != null);
            sun.Dispose(); _ = w.ConnectForTest(c); Check("not reachable: says so", Pump(12, () => w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == Loc.F("connect.unreachable", c.Name).Split("\n\n")[0])));
        }
        finally { ClipSync.ServesAll = false; if (w is { Streaming: true }) { w.StopStream(); Pump(9, () => !w.Streaming); } w?.Quitting(); there?.Sync.Dispose(); Sys.Offline = true; }
    }

    /// <summary>Another screen of the other computer (a pretend one with two) while connected: the picture opens again with it, or Bridge says that it doesn't.</summary>
    static void OtherScreen(MainWindow w, string ip, string tool)
    {
        int main = 1, shown = 1, asked = 0; bool stuck = false, refuse = false; var args = Path.Combine(tool, "stream.args"); var l = new TcpListener(IPAddress.Parse(ip), ClipSync.Port); l.Start();
        Task.Run(() =>
        {
            while (true) try
            {
                using var c = l.AcceptTcpClient(); var r = new BinaryReader(c.GetStream()); var o = new BinaryWriter(c.GetStream()); var q = r.ReadString();
                if (q == "SCREEN") { int n = r.ReadInt32(); asked++; if (!refuse) { main = n; File.Delete(args); } o.Write(refuse ? "ERR" : "OK"); }
                if (q != "SCREENS") continue;
                if (!stuck && File.Exists(args)) shown = main;   // like Sunshine: looks for the main monitor when a stream starts
                o.Write(2); for (int i = 1; i <= 2; i++) { o.Write(i); o.Write(2560); o.Write(1440); o.Write(main == i); } o.Write(shown);
            }
            catch (SocketException) { return; } catch (ObjectDisposedException) { return; } catch (InvalidOperationException) { return; } catch { }
        });
        try
        {
            bool Said() => NoteWindow.All.Any(n => n.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == Loc.F("screen.fail.title", 2) || t.Text == Loc.F("screen.fail.title", 1)));
            foreach (int n in new[] { 2, 1, 2 })
            {
                int before = w.StreamPid; w.SwitchScreen(n); w.SwitchScreen(n);
                Check($"screen {n} chosen: the picture opens again with it", Pump(25, () => w.Streaming && w.StreamPid != before && shown == n) && main == n, $"main {main}, shown {shown}"); Pump(1.5); Check("and nothing is said", !Said());
            }
            Eq("asked once per choice", 3, asked); int pid = w.StreamPid; stuck = true; w.SwitchScreen(1); Check("the old picture stays: Bridge says so", Pump(45, Said) && w.StreamPid != pid); NoteWindow.DismissAll(); Pump(1);
            pid = w.StreamPid; refuse = true; w.SwitchScreen(2); Check("refused: says so, the picture stays open", Pump(5, Said) && w.StreamPid == pid && w.Streaming); NoteWindow.DismissAll(); Pump(1);
        }
        finally { l.Stop(); }
    }

    /// <summary>The update script on pretend apps; it needs a shell (on Windows: Git's, given in BRIDGE_TEST_SH).</summary>
    static void Swap(string box)
    {
        var sh = OperatingSystem.IsMacOS() ? "/bin/sh" : Environment.GetEnvironmentVariable("BRIDGE_TEST_SH"); if (sh == null) { Console.WriteLine("skip  update script (no shell)"); return; }
        foreach (var bad in new[] { false, true })
        {
            var d = Path.Combine(box, "swap" + bad); string P(string n) => Path.Combine(d, n).Replace('\\', '/'); Directory.CreateDirectory(P("Apps & co/Bridge.app")); File.WriteAllText(P("Apps & co/Bridge.app/v"), "old"); Directory.CreateDirectory(P("dl/Bridge.app")); File.WriteAllText(P("dl/Bridge.app/v"), "new");
            var psi = new ProcessStartInfo(sh) { UseShellExecute = false, CreateNoWindow = true }; foreach (var a in new[] { "-c", MacUpdate.Swap.Replace("\r", ""), "x", "999999", P("Apps & co/Bridge.app"), P("dl/Bridge.app"), P("dl"), P("update.log") }) psi.ArgumentList.Add(a);
            psi.Environment["COPY"] = bad ? "false" : OperatingSystem.IsMacOS() ? "/usr/bin/ditto" : "cp -R"; psi.Environment["OPEN"] = "echo opened"; using var p = Process.Start(psi); Wait(() => { p.WaitForExit(20000); return 0; });
            Check(bad ? "update fails: the old version stays and opens" : "update: new version in place, opened, nothing left behind", File.ReadAllText(P("Apps & co/Bridge.app/v")) == (bad ? "old" : "new") && Directory.GetFileSystemEntries(P("Apps & co")).Length == 1 && !Directory.Exists(P("dl")) && File.ReadAllText(P("update.log")).Contains("opened"), File.ReadAllText(P("update.log")).Trim());
        }
    }

    /// <summary>Only on a real Mac: the calls that can't run anywhere else. Reads only; the keychain entry is its own and removed again.</summary>
    static void RealMac(string box)
    {
        var s = "Creaps.Bridge.test-" + Guid.NewGuid().ToString("N")[..8];
        try { Check("keychain: nothing yet", Keychain.Read(s, "t", out _) == Keychain.Result.Missing); Check("keychain: write", Keychain.Write(s, "t", "bir:ş")); Check("keychain: read", Keychain.Read(s, "t", out var v) == Keychain.Result.Ok && v == "bir:ş", v); Check("keychain: change", Keychain.Write(s, "t", "iki") && Keychain.Read(s, "t", out v) == Keychain.Result.Ok && v == "iki"); }
        finally { Check("keychain: removed", Keychain.Delete(s, "t")); }
        Check("computer name", MacSys.ComputerName.Length > 0); int w = 0, h = 0, hz = 0; MacSys.MainScreen(ref w, ref h, ref hz); Check("screen size", w > 600 && h > 400, $"{w}x{h}@{hz}"); Check("idle time", MacSys.IdleSeconds >= 0, MacSys.IdleSeconds);
        Check("letters on this keyboard", MacNative.KeyCode('x', 999) < 128, MacNative.KeyCode('x', 999)); var mark = Path.Combine(box, "detached.txt"); MacNative.SpawnDetached("/bin/sh", "-c", "sleep 0.3; ps -o pgid= -p $$ > \"$1\"", "x", mark); Pump(3, () => File.Exists(mark) && new FileInfo(mark).Length > 0); Check("helper runs in a group of its own", File.Exists(mark) && File.ReadAllText(mark).Trim() != "", File.Exists(mark) ? File.ReadAllText(mark).Trim() : null);
        Check("clipboard counter", MacClipboard.Seq() == MacClipboard.Seq()); Check("app in front", MacSys.FrontApp >= 0, MacSys.FrontApp); _ = MacSys.Windowed(MacSys.FrontApp); Check("windows readable", true); Check("Finder found", MacSys.AppFolder("com.apple.finder")?.EndsWith("Finder.app") == true, MacSys.AppFolder("com.apple.finder")); _ = MacSys.ReduceMotion; Check("reduce motion readable", true); Sys.Offline = false; Check("own addresses", Sys.LocalIPv4().Count >= 0, Sys.LocalIPv4().Count);
    }

    // ---------- against the released Windows sources ----------

    sealed class Host : IDisposable
    {
        readonly Process p; readonly Queue<string> events = new(); readonly System.Collections.Concurrent.BlockingCollection<string> answers = new(); public readonly string Version;
        public static string B(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)); public static string U(string s) => Encoding.UTF8.GetString(Convert.FromBase64String(s));
        public Host(string exe, string data)
        {
            var psi = new ProcessStartInfo(exe, "--selftest-host") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = new UTF8Encoding(false) }; psi.Environment["CREAPS_DATA_DIR"] = data; Directory.CreateDirectory(data); p = Process.Start(psi);
            var ready = new TaskCompletionSource<string>(); Task.Run(() => { string l; while ((l = p.StandardOutput.ReadLine()) != null) { var k = l.Split('\t')[0]; if (k == "ready") ready.SetResult(l.Split('\t')[1]); else if (k is "pulled" or "pick" or "got" or "silent") lock (events) events.Enqueue(l); else answers.Add(l); } }); Version = ready.Task.WaitAsync(TimeSpan.FromSeconds(20)).Result;
        }
        /// <summary>One command, one answer. The window thread keeps running meanwhile: the other side may be asking it something.</summary>
        public string Ask(string line) => Wait(() => { lock (answers) { p.StandardInput.WriteLine(line); p.StandardInput.Flush(); return answers.TryTake(out var a, 20000) ? a : "no answer"; } });
        public void Copy(string t) => Ask("copy\t" + (t == null ? "-" : B(t))); string last; Task<string> asking;
        public string Text() { if (asking == null || asking.IsCompleted) { if (asking != null) last = asking.Result; asking = Task.Run(() => { lock (answers) { p.StandardInput.WriteLine("text"); p.StandardInput.Flush(); return answers.TryTake(out var a, 20000) ? a : null; } }); } return last == null || last == "text\t-" ? null : U(last.Split('\t')[1]); }
        public string Event(string kind) { string hit = null; Pump(5, () => { lock (events) while (events.Count > 0) { var e = events.Dequeue(); if (e.StartsWith(kind)) { hit = e; return true; } } return false; }); return hit; }
        public void Dispose() { try { p.StandardInput.Close(); if (!p.WaitForExit(4000)) p.Kill(); } catch { } }
    }

    static void Interop(string box, string folder)
    {
        var tool = Path.Combine(box, "tool"); Directory.CreateDirectory(tool); Environment.SetEnvironmentVariable("BRIDGE_TEST_TOOL", tool); MacSys.Setup();
        using (var win = new Host(Path.Combine(folder, "new", "App", "Bridge.exe"), Path.Combine(box, "win")))
        {
            Console.WriteLine("Windows side: Bridge " + win.Version);
            Section("password", () => { var c = new AppConfig(); c.SetPassword("Abc-1234!"); Eq("Mac's check value on Windows", "check\tTrue", win.Ask($"check\t{Host.B("Abc-1234!")}\t{c.PassSalt}\t{c.PassHash}")); var h = win.Ask("hash\t" + Host.B("x{y}~1")).Split('\t'); Check("Windows' check value on the Mac", new AppConfig { PassSalt = h[1], PassHash = h[2] }.CheckPassword("x{y}~1")); });
            Section("settings file", () => { var c = new AppConfig { SystemKeys = "never", Computers = { new Computer { Name = "Ş", Address = "1", KbpsCap = 5 } } }; c.Hotkeys["panel"] = 7; var back = Json.Read<AppConfig>(Host.U(win.Ask("config\t" + Host.B(Json.Write(c))).Split('\t')[1])); Check("both read each other's settings", back.SystemKeys == "never" && back.Computers.Single().Name == "Ş" && back.Computers[0].KbpsCap == 5 && back.Hotkeys["panel"] == 7); });
            Section("Moonlight options", () => { foreach (var k in MainWindow.KeyModes) foreach (var b in new[] { false, true }) Eq($"same command line ({k}, {b})", win.Ask($"args\t192.168.1.5\t2560\t1440\t60\t{k}\t{(b ? 1 : 0)}\t{(b ? 0 : 1)}\t{(b ? 1 : 0)}"), "args\t" + string.Join(" ", Sys.StreamArgs("192.168.1.5", b, 2560, 1440, 60, new AppConfig { SystemKeys = k, GameMouse = b, AudioOnHost = !b }))); });
            Section("same bytes", () => SameBytes(win)); Section("Mac asks Windows", () => MacAsks(win)); Section("Windows tells the Mac", () => WindowsTells(win));
        }
        using (var win = new Host(Path.Combine(folder, "new", "App", "Bridge.exe"), Path.Combine(box, "win2"))) Section("window", () => Whole(box, tool, win));
        using (var old = new Host(Path.Combine(folder, "old", "App", "Bridge.exe"), Path.Combine(box, "old")))
            Section("older Bridge", () =>
            {
                Console.WriteLine("Windows side: Bridge " + old.Version); var ip = Ip(3); Sys.TestTool = "x"; old.Ask("listen\t" + ip); old.Copy("before"); var pc = new Pc(); pc.Copy("mine"); pc.Sync.StartPeer(ip); void Poll() => pc.Sync.Poll(ip, 0, true, false);
                Check("older Bridge gets the text", Pump(8, () => old.Text() == "mine", Poll)); Pump(1.5, null, Poll); old.Copy("from the old one"); Check("older Bridge's text arrives", Pump(8, () => pc.Text == "from the old one", Poll)); Check("speed", Wait(() => ClipSync.MeasureKbps(ip)) > 10_000); pc.Sync.Dispose();
            });
    }

    /// <summary>The same questions from both programs, recorded byte for byte.</summary>
    static void SameBytes(Host win)
    {
        var ip = Ip(2); Sys.TestTool = "x"; var real = Hex(Environment.MachineName); string Neutral(string hex) => hex.Replace(real, "[me]").Replace(Hex("DESKTOP-PC"), "[me]").Replace(Hex("MACBOOK"), "[me]"); var pc = new Pc();
        void Same(string name, byte[] answer, int n, Action mac, string windows) { string a = Neutral(Record(ip, answer, n, mac)), b = Neutral(Record(ip, answer, n, () => win.AskPlain(windows))); Check("same bytes: " + name, a == b && a.Length > 4, a == b ? null : a + " / " + b); }
        Same("PICK", Raw("OK"), 13, () => ClipSync.RequestPick(ip), "pick\t" + ip); Same("SCREENS", Raw(0), 8, () => ClipSync.GetScreens(ip), "screens\t" + ip); Same("SCREEN", Raw("OK"), 11, () => ClipSync.SetScreen(ip, 3), $"screen\t{ip}\t3"); Same("SPEED", Array.Empty<byte>(), 6, () => ClipSync.MeasureKbps(ip), "speed\t" + ip); Same("GOT", Raw("OK"), 30, () => ClipSync.TellArrived(ip, new[] { "a", "ğ.zip" }), $"tell\t{ip}\t{Host.B("a")}\t{Host.B("ğ.zip")}");
        win.Copy("bir\r\niki ş"); win.Ask("peer\t" + ip); pc.Copy("bir\r\niki ş"); Same("PUT", Raw("OK"), 20, () => Dispatcher.UIThread.Post(() => pc.Sync.Push(ip)), "poll\t9"); Pump(0.5); pc.Sync.Dispose();
    }

    static void MacAsks(Host win)
    {
        var ip = Ip(1); Sys.TestTool = "x"; win.Ask("listen\t" + ip); win.Copy("old text"); var pc = new Pc(); void Poll() => pc.Sync.Poll(ip, 77, true, false); pc.Copy("Merhaba\r\ndünya"); pc.Sync.StartPeer(ip);
        Check("text to Windows", Pump(6, () => win.Text() == "Merhaba\r\ndünya", Poll)); Pump(0.5, null, Poll); Eq("own text isn't brought back", 0, pc.Pulls); win.Copy("Windows'tan ğüşiöç"); Check("text from Windows", Pump(6, () => pc.Text == "Windows'tan ğüşiöç", Poll)); var v = win.Ask("viewer").Split('\t'); Check("Windows shows who is connected and for how long idle", v.Length == 4 && Host.U(v[2]) == "MACBOOK" && v[3] == "77", string.Join(" ", v));
        var big = new string('ş', 900_000); pc.Copy(big); Check("large text", Pump(10, () => win.Text()?.Length == big.Length, Poll)); Check("file request reaches Windows", Wait(() => ClipSync.RequestPick(ip)) && win.Event("pick")?.Split('\t') is { Length: 3 } e && Host.U(e[2]) == "MACBOOK" && e[1].StartsWith("127."));
        var s = Wait(() => ClipSync.GetScreens(ip)); Check("Windows' screens", s is { Count: > 0 } && s.Count(m => m[3] == 1) == 1 && s.All(m => m[1] > 0 && m[2] > 0), s == null ? null : string.Join(" ", s.Select(m => string.Join(",", m)))); Check("a screen that doesn't exist: refused, nothing changed", !Wait(() => ClipSync.SetScreen(ip, 999))); var k = Wait(() => ClipSync.MeasureKbps(ip)); Check("speed", k > 10_000, k + " kbps"); pc.Sync.Dispose();
    }

    static void WindowsTells(Host win)
    {
        var ip = Ip(3); Sys.TestTool = "x"; string got = null; var pc = new Pc(); pc.Sync.FilesArrived = (f, n) => got = f + ":" + string.Join(",", n); pc.Sync.ListenForTest(ip); pc.Sync.Expect(Me(ip)); win.Ask($"tell\t{ip}\t{Host.B("tatil.zip")}\t{Host.B("ş.txt")}"); Check("\"files have arrived\" from Windows", Pump(4, () => got != null) && got == Environment.MachineName + ":tatil.zip,ş.txt", got?.Split(':')[1]);
        Eq("Windows can't pull anything from a Mac", "screens\t-", win.Ask("screens\t" + ip)); Eq("nor open windows on it", "pick-answer\tFalse", win.Ask("pick\t" + ip)); pc.Sync.Dispose();
    }

    static string AskPlain(this Host h, string line) => h.Ask(line);

    // ---------- how it looks and behaves on a Mac (_Brand\MAC-UI.md) ----------

    static double Light(Avalonia.Media.Color c) { double F(byte b) { double x = b / 255.0; return x <= .03928 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4); } return .2126 * F(c.R) + .7152 * F(c.G) + .0722 * F(c.B); }

    /// <summary>What can be measured on every screen: nothing to read below 12, nothing cut off, nothing to click below 28 x 28, enough contrast.</summary>
    static void Look(string screen, TopLevel top) { var bad = Faults(top); Check($"{screen}: readable, whole, large enough, enough contrast", bad.Count == 0, bad.Count == 0 ? null : string.Join(" | ", bad)); }

    static List<string> Faults(TopLevel top)
    {
        var small = new List<string>(); var cut = new List<string>(); var tiny = new List<string>(); var pale = new List<string>();
        foreach (var v in top.GetVisualDescendants().Where(v => v.IsEffectivelyVisible))
        {
            if (v is TextBlock { Text.Length: > 0 } t && t.Text.Trim().Length > 0)
            {
                string s = t.Text.Length > 30 ? t.Text[..30] : t.Text;
                if (t.FontSize < 12) small.Add(s + " " + t.FontSize); if (t.TextLayout.TextLines.Any(l => l.HasCollapsed)) cut.Add(s);
                if (t.IsEffectivelyEnabled && t.Foreground is Avalonia.Media.ISolidColorBrush f)
                {
                    var bg = t.GetVisualAncestors().Select(a => a switch { Border b => b.Background, Panel p => p.Background, Avalonia.Controls.Presenters.ContentPresenter p => p.Background, Avalonia.Controls.Primitives.TemplatedControl c => c.Background, _ => null }).Select(b => b is Avalonia.Media.IGradientBrush g ? g.GradientStops[^1].Color : (b as Avalonia.Media.ISolidColorBrush)?.Color).FirstOrDefault(c => c is { A: 255 });
                    if (bg != null) { double a = Light(f.Color), b = Light(bg.Value), k = (Math.Max(a, b) + .05) / (Math.Min(a, b) + .05); if (k < (t.FontSize >= 18 || t.FontWeight >= Avalonia.Media.FontWeight.SemiBold ? 3 : 4.5) - .01) pale.Add($"{s} {k:0.0}"); }
                }
            }
            if (v is Button or CheckBox or ComboBox or ListBoxItem or MenuItem && v is not RepeatButton && v is Control { IsHitTestVisible: true } c2 && (c2.Bounds.Width < 28 || c2.Bounds.Height < 28)) tiny.Add($"{v.GetType().Name} {(c2 as ContentControl)?.Content} {c2.Bounds.Width:0}x{c2.Bounds.Height:0}");
        }
return small.Select(x => "small: " + x).Concat(cut.Select(x => "cut: " + x)).Concat(tiny.Select(x => "tiny: " + x)).Concat(pale.Select(x => "pale: " + x)).Distinct().ToList();
    }

    static string Names(IEnumerable<NativeMenuItemBase> items) => string.Join(" | ", items.OfType<NativeMenuItem>().Where(i => i is not NativeMenuItemSeparator).Select(i => i.Header));

    /// <summary>All menus in one language, also the items Avalonia adds in English (put in by hand where there is no Mac).</summary>
    static void Menus(App app, MainWindow w)
    {
        var bar = NativeMenu.GetMenu(app); if (!bar.Items.OfType<NativeMenuItem>().Any(i => i.Header == "Services")) foreach (var h in new[] { "Services", "Hide Bridge", "Hide Others", "Show All", "Quit" }) bar.Add(new NativeMenuItem(h));
        var tops = NativeMenu.GetMenu(w).Items.OfType<NativeMenuItem>().ToList(); var was = Loc.Lang;
        foreach (var (l, first, second) in new[] { ("tr", "Bridge Hakkında | Ayarlar… | Güncellemeleri Denetle… | Servisler | Bridge'i Gizle | Diğerlerini Gizle | Tümünü Göster | Bridge'den çık", "Dosya | Düzen | Pencere | Yardım"), ("en", "About Bridge | Settings… | Check for Updates… | Services | Hide Bridge | Hide Others | Show All | Quit Bridge", "File | Edit | Window | Help") })
        { Loc.Init(l); app.NameMenu(); w.NameBar(); Eq("app menu, " + l, first, Names(bar.Items)); Eq("window menus, " + l, second, Names(tops)); }
        Loc.Init(was); app.NameMenu(); w.NameBar();
        var keys = tops.SelectMany(t => t.Menu.Items).Concat(bar.Items).OfType<NativeMenuItem>().Where(i => i.Gesture != null).Select(i => i.Gesture.ToString()).ToList(); Check("no key twice", keys.Count == keys.Distinct().Count() && keys.Count >= 10, string.Join(" ", keys));
        Check("locked: adding a computer is off", !tops[0].Menu.Items.OfType<NativeMenuItem>().First().IsEnabled);
    }

    /// <summary>Return and Esc in cards, and the usual keys, as they work without the menu bar.</summary>
    static void Keys(MainWindow w)
    {
        var cmd = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control; void K(Key k, PhysicalKey p, RawInputModifiers m = 0) { w.KeyPress(k, m, p, null); Pump(0.05); } int Cards() => ((System.Collections.ICollection)typeof(MainWindow).GetField("cards", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(w)).Count;
        var a = w.Ask("?", null, "Delete", danger: true); K(Key.Return, PhysicalKey.Enter); Check("can't be undone: Return does nothing", !a.IsCompleted && Cards() == 1); K(Key.Escape, PhysicalKey.Escape); Check("Esc cancels", a.IsCompleted && !a.Result && Cards() == 0);
        a = w.Ask("?", null, "Go"); K(Key.Return, PhysicalKey.Enter); Check("Return presses the action", a.IsCompleted && a.Result && Cards() == 0);
        K(Key.OemComma, PhysicalKey.Comma, cmd); Check("⌘, opens Settings", Cards() == 1); var list = w.GetVisualDescendants().OfType<ComboBox>().First(); list.IsDropDownOpen = true; Pump(0.1); K(Key.Escape, PhysicalKey.Escape); Check("Esc closes the open list first", Cards() == 1); list.IsDropDownOpen = false; Pump(0.05); K(Key.Escape, PhysicalKey.Escape); Check("then Settings", Cards() == 0);
        K(Key.N, PhysicalKey.N, cmd); Check("⌘N adds a computer", Cards() == 1); K(Key.Return, PhysicalKey.Enter); Check("Return there asks for what is missing", w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == Loc.T("add.needaddr"))); K(Key.Escape, PhysicalKey.Escape); Pump(0.5);
    }

    [System.Runtime.InteropServices.DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] static extern IntPtr KeyEvent(IntPtr cls, IntPtr sel, nuint type, double x, double y, nuint flags, double time, nint window, IntPtr context, IntPtr chars, IntPtr plain, byte repeat, ushort code);

    /// <summary>⌘ + a key, handed to the Mac's own menu bar. True when a menu item took it.</summary>
    static bool MenuKey(char c, ushort code, bool control = false) => ObjC.Pool(() =>
    {
        var s = ObjC.Str(c.ToString()); var e = KeyEvent(ObjC.Class("NSEvent"), ObjC.Selector("keyEventWithType:location:modifierFlags:timestamp:windowNumber:context:characters:charactersIgnoringModifiers:isARepeat:keyCode:"), 10, 0, 0, (nuint)((1 << 20) | (control ? 1 << 18 : 0)), 0, 0, IntPtr.Zero, s, s, 0, code);
        return ObjC.Is(ObjC.Call(ObjC.Call(ObjC.Class("NSApplication"), "sharedApplication"), "mainMenu"), "performKeyEquivalent:", e);
    });

    /// <summary>
    /// The real app on a real Mac screen, opened the way a user opens it (mac.yml), with its own data folder. Every step has its own limit
    /// and says what it waited for; a step that fails doesn't stop the others. The clipboard is only written with a word of the test's own.
    /// </summary>
    static int Live(string box)
    {
        if (!OperatingSystem.IsMacOS()) { Console.WriteLine("needs a Mac"); return 0; }
        string now = "start"; var since = Stopwatch.StartNew(); double limit = 30; var all = Stopwatch.StartNew(); bool told = false;
        void End() { Console.WriteLine($"{ok} passed, {fail} failed"); Console.Out.Flush(); Environment.Exit(fail == 0 ? 0 : 1); }
        // the app's own thread can't report that it hangs
        new Thread(() =>
        {
            while (true)
            {
                Thread.Sleep(500); double s = since.Elapsed.TotalSeconds;
                if (s > limit + 5 && !told) { told = true; Check("the app answers during: " + now, false, $"{s:0} s without an answer, still waiting"); }
                if (s > limit + 90 || all.Elapsed.TotalSeconds > 300) { Check("the test reached its end", false, "stopped at: " + now); End(); }
            }
        }) { IsBackground = true }.Start();
        void Turn(double s) { var f = new DispatcherFrame(); DispatcherTimer.RunOnce(() => f.Continue = false, TimeSpan.FromSeconds(s)); Dispatcher.UIThread.PushFrame(f); }
        // does something, then waits until the result is there
        bool Step(string name, double seconds, Action act, Func<bool> done, Func<object> state = null)
        {
            now = name; limit = seconds; since.Restart(); told = false; bool good = false; string error = null; double busy = 0;
            try { act?.Invoke(); busy = since.Elapsed.TotalSeconds; do { good = done(); if (!good) Turn(0.1); } while (!good && since.Elapsed.TotalSeconds < seconds); }
            catch (Exception e) { error = e.GetType().Name + ": " + e.Message; }
            string info = $"{since.Elapsed.TotalSeconds:0.0} s" + (busy > 1 ? $", the app was busy for {busy:0.0} s" : "") + (good ? "" : $", limit {seconds:0} s"); if (state != null) try { info += ", " + state(); } catch { }
            Check(name, good, error ?? info); return good;
        }
// an app needs the user's permission to photograph the screen, the shell on the build Mac has it: mac.yml takes the picture when asked
        void Picture(string n)
        {
            now = "picture " + n; limit = 20; since.Restart(); told = false; Turn(0.3); var want = Path.Combine(box, n + ".want"); File.WriteAllText(want, "");
            while (File.Exists(want) && since.Elapsed.TotalSeconds < 6) Turn(0.1); if (File.Exists(want)) { File.Delete(want); Console.WriteLine("no picture " + n + " (nobody took it)"); }
        }
        void Tool(string exe, params string[] a) { using var p = Process.Start(exe, a); }   // not waited for: "open" may itself be waiting for this app

        void Run()
        {
            var app = (App)Application.Current; if (app.ApplicationLifetime is not Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime life) return; var w = life.Windows.OfType<MainWindow>().Single();
            var bundle = AppContext.BaseDirectory; int cut = bundle.IndexOf(".app/", StringComparison.Ordinal); bundle = cut > 0 ? bundle[..(cut + 4)] : null;
            int Cards() => ((System.Collections.ICollection)typeof(MainWindow).GetField("cards", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(w)).Count;
            object Where() => (w.IsActive ? "active" : "not active") + ", in front: " + (MacSys.FrontApp == Environment.ProcessId ? "Bridge" : MacSys.FrontApp) + ", " + w.WindowState + " " + w.Position + " " + w.Bounds.Size;
            TextBox Field(string name) => w.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == name); void Press(string key) => w.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == Loc.T(key))).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            void Reopen() { if (bundle != null) Tool("/usr/bin/open", bundle); else w.BringUp(); }   // what a click on the Dock icon does

            Step("window open, inside the usable screen", 15, null, () => w.IsVisible && w.Screens.ScreenFromWindow(w) is { } s && s.WorkingArea.Contains(w.Position) && w.Position.Y + w.Bounds.Height * w.DesktopScaling <= s.WorkingArea.Bottom + 1, Where);
            Step("the window has the keyboard after the start", 10, null, () => w.IsActive, Where); if (!w.IsActive) { Reopen(); Turn(1); } Picture("1-setup");
            Eq("app menu", string.Join(" | ", new[] { "mac.bar.about", "mac.tray.settings", "mac.bar.check", "mac.bar.services", "mac.bar.hide", "mac.bar.hideothers", "mac.bar.showall", "tray.exit" }.Select(Loc.T)), Names(NativeMenu.GetMenu(app).Items)); Check("window menus are in the menu bar", NativeMenu.GetIsNativeMenuExported(w));
            bool taken = false; MacClipboard.SetText("test1234");
            Step("⌘V: the password arrives", 5, () => { Field("pw1").Focus(); taken = MenuKey('v', 9); }, () => Field("pw1").Text?.Length > 0, () => (taken ? "taken by the menu, " : "not taken by the menu, ") + Where()); Turn(0.4); Eq("⌘V pastes once", "test1234", Field("pw1").Text);
            Step("setup finishes", 5, () => { Field("pw1").Text = Field("pw2").Text = "test1234"; Press("setup.go"); }, () => !w.Locked);
            w.Settings.Computers.Add(new Computer { Name = "OFFICE-PC", Address = "192.168.1.20", Favorite = true, LastUsed = DateTime.Now.ToString("o") }); w.Settings.Computers.Add(new Computer { Name = "LAPTOP", Address = "192.168.1.31" });

            // another app is in front, the window is closed to the menu bar; then the user opens Bridge and pastes the password at once
            w.Lock(); Step("closed, Finder in front", 10, () => { w.Close(); Tool("/usr/bin/open", "-a", "Finder"); }, () => !w.IsVisible && MacSys.FrontApp != Environment.ProcessId, Where);
            Step("opened again from Finder: it has the keyboard", 10, Reopen, () => w.IsVisible && w.IsActive, Where);
            Step("⌘V works at once there", 5, () => { taken = MenuKey('v', 9); }, () => Field("pw").Text == "test1234", () => (taken ? "taken by the menu, " : "not taken by the menu, ") + "field has the focus: " + Field("pw").IsFocused + ", " + Where());
            Step("unlocked", 5, () => { Field("pw").Text = "test1234"; Press("lock.open"); }, () => !w.Locked); Picture("2-main");

            Step("⌘, opens Settings", 5, () => taken = MenuKey(',', 43), () => Cards() == 1, () => taken + ", cards: " + Cards()); Turn(0.5); Eq("once", 1, Cards()); Picture("3-settings");
            Step("a list opens", 5, () => w.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible).IsDropDownOpen = true, () => true); Picture("4-list"); w.GetVisualDescendants().OfType<ComboBox>().First().IsDropDownOpen = false; Turn(0.3); w.ShowHelp(); Picture("5-help"); w.Lock(); Turn(0.3);
            Step("notifications above the Dock, inside the screen", 5, () => { NoteWindow.Open(Notes.Received("OFFICE-PC", new[] { "tatil.zip" }, "/x")); NoteWindow.Open(Notes.Clipboard("OFFICE-PC")); }, () => NoteWindow.All.Count == 2 && NoteWindow.All.All(n => n.IsVisible && n.Screens.Primary.WorkingArea.Contains(n.Position + new PixelPoint((int)(60 * n.DesktopScaling), (int)(40 * n.DesktopScaling)))), () => string.Join(" ", NoteWindow.All.Select(n => n.Position))); Turn(0.5); Picture("6-notes"); NoteWindow.DismissAll();

            Step("About card opens", 5, w.ShowAbout, () => Cards() == 1); Picture("7-about"); Step("Esc closes it", 5, () => w.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape, Source = w }), () => Cards() == 0, Where);

            Step("⌘M minimizes", 15, () => taken = MenuKey('m', 46), () => w.WindowState == WindowState.Minimized, () => taken + ", " + Where()); Turn(1);
            Step("back from the Dock", 15, Reopen, () => w.WindowState == WindowState.Normal && w.IsActive, Where); Turn(1.5);
            // small window, no full screen: asked for in every way macOS has
            IntPtr Native() { var h = w.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero; return h == IntPtr.Zero || ObjC.Is(h, "isKindOfClass:", ObjC.Class("NSWindow")) ? h : ObjC.Call(h, "window"); }
            bool Full() => ((long)ObjC.Call(Native(), "styleMask") & (1 << 14)) != 0;
            int FullItems(IntPtr menu) { int n = 0; long c = (long)ObjC.Call(menu, "numberOfItems"); for (long i = 0; i < c; i++) { var item = ObjC.Call(menu, "itemAtIndex:", (IntPtr)i); if (ObjC.Call(item, "action") == ObjC.Selector("toggleFullScreen:")) n++; var sub = ObjC.Call(item, "submenu"); if (sub != IntPtr.Zero) n += FullItems(sub); } return n; }
            long kind = (long)ObjC.Call(Native(), "collectionBehavior"); Check("macOS knows the window has no full screen", (kind & (1 << 9)) != 0 && (kind & (1 << 7)) == 0, "0x" + kind.ToString("x"));
            Eq("no full screen item in the menus", 0, FullItems(ObjC.Call(ObjC.Call(ObjC.Class("NSApplication"), "sharedApplication"), "mainMenu"))); Check("the green button is off", !ObjC.Is(ObjC.Call(Native(), "standardWindowButton:", 2), "isEnabled"));
            now = "full screen can't be entered"; limit = 15; since.Restart(); told = false; taken = MenuKey('f', 3, control: true); ObjC.Call(Native(), "toggleFullScreen:", IntPtr.Zero); Turn(3);
            Check("full screen can't be entered", !Full() && w.WindowState == WindowState.Normal && Math.Abs(w.Bounds.Width - 600) < 3, (taken ? "⌃⌘F was taken, " : "") + (Full() ? "full screen, " : "a window, ") + Where()); Picture("8-window");

            Step("⌘W closes the window, not the app", 10, () => taken = MenuKey('w', 13), () => !w.IsVisible, () => taken + ", " + Where()); Check("size kept for the next start", w.Settings.MacWindow?.Split(',') is { Length: 4 } q && q[2] == "600" && q[3] == "720", w.Settings.MacWindow);
            Step("opens again", 10, Reopen, () => w.IsVisible && w.IsActive, Where); Picture("9-again");
        }
        Program.Build().AfterSetup(_ => DispatcherTimer.RunOnce(() => { try { Run(); } catch (Exception e) { Check("no exception", false, now + ": " + e); } End(); }, TimeSpan.FromSeconds(2))).StartWithClassicDesktopLifetime(Array.Empty<string>());
        return 1;
    }

    // ---------- pictures ----------

    static void Shots(string dir, string lang)
    {
        MacUpdate.Pretend = true; Sys.OfflineApps = false; int n = 0;
        void Shot(string name, TopLevel of, double wait = 0.35)
        {
            Pump(wait); using var b = of.CaptureRenderedFrame(); Check("picture " + name, b != null); Look(name, of);
#pragma warning disable CS0618
            b?.Save(Path.Combine(dir, $"{++n:00}-{name}-{lang}.png"));
#pragma warning restore CS0618
        }
        void Press(Window w, string text) => w.GetVisualDescendants().OfType<Button>().Last(b => b.IsEffectivelyVisible && b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text)).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); void Esc(Window w) { w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump(0.1); }
        // the measuring itself: a window with one fault of each kind
        var wrong = new Window { Width = 200, Height = 100, Content = Ui.Col(2, Ui.Text("small text", 11), new Border { Background = Ui.Res("Bg1"), Child = Ui.Text("pale", 13, "Line") }, new Button { Width = 20, Height = 20 }, new TextBlock { Text = "a text that is much too long for its place", Width = 60, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis }) }; wrong.Show(); Pump(0.2); var found = Faults(wrong); wrong.Close(); Check("faults are found", new[] { "small", "pale", "tiny", "cut" }.All(k => found.Any(f => f.StartsWith(k + ":"))), string.Join(" | ", found));
        var face = new Avalonia.Media.Typeface(Avalonia.Media.FontManager.Current.DefaultFontFamily, weight: Avalonia.Media.FontWeight.SemiBold); Check("font is Inter, with a real SemiBold", Avalonia.Media.FontManager.Current.TryGetGlyphTypeface(face, out var glyphs) && glyphs.FamilyName.StartsWith("Inter") && glyphs.Weight == Avalonia.Media.FontWeight.SemiBold, glyphs?.FamilyName + " " + glyphs?.Weight);
        var w = new MainWindow(new AppConfig { Language = lang }, null); w.BringUp(); Shot("setup", w); foreach (var t in w.GetVisualDescendants().OfType<TextBox>()) t.Text = "test1234"; Press(w, Loc.T("setup.go")); Shot("empty-nothing-installed", w); w.Quitting(); w.Hide(); Sys.OfflineApps = true;
        var cfg = AppConfig.Load(); cfg.Computers.Add(new Computer { Name = "OFFICE-PC", Address = "192.168.1.20", Favorite = true, LastUsed = DateTime.Now.AddHours(-2).ToString("o") }); cfg.Computers.Add(new Computer { Name = "LIVINGROOM-PC", Address = "100.64.10.30", LastUsed = DateTime.Now.AddDays(-3).ToString("o") }); cfg.Computers.Add(new Computer { Name = "LAPTOP", Address = "192.168.1.31" }); cfg.TrayHintShown = true;
        w = new MainWindow(cfg, null); w.BringUp(); Shot("lock", w); var pw = w.GetVisualDescendants().OfType<TextBox>().First(); pw.Text = "no"; Press(w, Loc.T("lock.open")); Shot("lock-wrong", w); pw.Text = "test1234"; Press(w, Loc.T("lock.open")); Shot("main", w, 1.2);
        w.ShowSettings(); Shot("settings", w); Press(w, Loc.T("set.advanced") + "  ▸"); Shot("settings-advanced", w); w.GetVisualDescendants().OfType<ScrollViewer>().Last().ScrollToEnd(); Shot("settings-advanced-end", w); Press(w, Loc.T("mac.set.key.change")); Shot("settings-keys", w); w.KeyPress(Key.P, RawInputModifiers.Control | RawInputModifiers.Alt, PhysicalKey.P, null); Pump(0.1); Eq("panel shortcut changed", "⌃⌥P", Hotkey.Format(Hotkey.Get(cfg))); Press(w, Loc.T("mac.set.key.default")); Press(w, Loc.T("pwc.title") + "…"); Shot("password", w); Esc(w); Esc(w);
        w.ShowAbout(); Shot("about", w); w.KeyPress(Key.Return, RawInputModifiers.None, PhysicalKey.Enter, null); Pump(0.1); w.ShowHelp(); Shot("help", w); w.GetVisualDescendants().OfType<ScrollViewer>().Last().ScrollToEnd(); Shot("help-end", w); Esc(w); Keys(w); Press(w, Loc.T("main.add") + "…"); Shot("add", w, 1); var add = w.GetVisualDescendants().OfType<ListBox>().First(); add.SelectedIndex = 0; w.GetVisualDescendants().OfType<TextBox>().Last().Text = "test1234"; Press(w, Loc.T("add.go")); Shot("add-unreachable", w, 0.8); Esc(w);
        _ = w.Ask(Loc.F("card.remove.ask", "LAPTOP"), null, Loc.T("card.remove"), true); Shot("question", w); Esc(w); var more = w.GetVisualDescendants().OfType<Button>().First(b => b.ContextMenu == null && b.Content is GlyphIcon { Glyph: "\uE712" }); more.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Shot("card-menu", w); Check("card menu opens", w.GetVisualDescendants().OfType<ContextMenu>().Any() || PopupMenu(w)); Esc(w);
        w.Width = w.MinWidth; w.Height = w.MinHeight; Shot("smallest", w); w.ShowSettings(); Shot("smallest-settings", w); Esc(w); w.ShowHelp(); Shot("smallest-help", w); Esc(w); Press(w, Loc.T("main.add") + "…"); Shot("smallest-add", w, 0.6); Esc(w); w.Width = 600; w.Height = 720; Pump(0.2);
        w.PretendStream(cfg.Computers[0], 40000); w.ShowPanel(); var p = (StreamPanel)typeof(MainWindow).GetField("panel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(w); Shot("panel", p); foreach (var o in new[] { "quality", "screen", "audio", "keys" }) { p.OpenForTest(o); Shot("panel-" + o, p); } p.Close();
        var st = new StatsWindow("192.168.1.20", "2K 60  ·  40 Mbps"); st.Show(); Shot("stats", st, 1.2); st.Close(); var tr = new TransferWindow("OFFICE-PC"); tr.Show(); Pump(0.7); tr.Report("holiday-photos.zip", 41L << 20, 100L << 20); Shot("transfer", tr); tr.Finish(null); Shot("transfer-done", tr); tr.Close(); tr = new TransferWindow("OFFICE-PC"); tr.Show(); tr.Finish(Loc.T("files.taildropoff")); Shot("transfer-error", tr); tr.Close();
        var upd = new Creaps.Updates.UpdateInfo { Version = "0.0.9", NotesEnglish = "- Faster reconnect after a dropped connection", NotesTurkish = "- Kopan bağlantıya daha hızlı yeniden bağlanma" }; int k = 0;
        foreach (var note in new[] { Notes.InTray(() => { }), Notes.Dropped(15), Notes.Disconnected("OFFICE-PC", TimeSpan.FromMinutes(83), () => { }), Notes.Received("OFFICE-PC", new[] { "holiday-photos.zip" }, "/x"), Notes.Received("OFFICE-PC", new[] { "a.jpg", "b.jpg", "c.pdf" }, "/x"), Notes.Clipboard("OFFICE-PC"), Notes.ClipSilent("OFFICE-PC"), Notes.ReceiveFailed("OFFICE-PC"), Updater.Notice(upd, () => { }, () => { }) }) { var nw = NoteWindow.Open(note); Shot("note-" + ++k, nw, 0.5); nw.Dismiss(true); }
        Notifier.StreamOnScreen = () => true; Notifier.Show(Notes.Clipboard("X")); Notifier.Show(Notes.ReceiveFailed("X")); Check("nothing pops up over the picture", NoteWindow.All.Count == 0 && Notifier.WaitingCount == 1); Notifier.Show(Notes.ScreenFailed("OFFICE-PC", 2)); Check("except about the picture itself", NoteWindow.All.Count == 1); NoteWindow.DismissAll(); Pump(1); Notifier.StreamOnScreen = () => false; Notifier.Flush(); Check("important ones afterwards", NoteWindow.All.Count == 1); NoteWindow.DismissAll(); w.Quitting();
    }
    static bool PopupMenu(Window w) => w.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.OverlayPopupHost>().Any() || Avalonia.Controls.Primitives.OverlayLayer.GetOverlayLayer(w)?.Children.Count > 0;
}
#endif
