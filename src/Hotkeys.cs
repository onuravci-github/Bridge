using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Bridge
{
    /// <summary>
    /// Moonlight's in-stream shortcuts are fixed to Ctrl+Alt+Shift+letter. To let the user pick other keys, Bridge
    /// watches the keyboard with a low-level hook while a Moonlight window is in front and turns the user's combo
    /// into Moonlight's own combo (see KeyRouter).
    /// </summary>
    public static class Hotkeys
    {
        public static readonly string[][] Actions =
        {
            new[] { "panel", "hk.panel", "" },
            new[] { "quit", "hk.quit", "Q" },
            new[] { "fullscreen", "hk.fullscreen", "X" },
            new[] { "mouse", "hk.mouse", "Z" },
            new[] { "mousemode", "hk.mousemode", "M" },
            new[] { "stats", "hk.stats", "S" },
            new[] { "minimize", "hk.minimize", "D" },
        };

        const Keys Mods = Keys.Control | Keys.Alt | Keys.Shift;

        public static Keys Default(string action)
        {
            var a = Actions.First(x => x[0] == action);
            if (a[2] == "") return Keys.Control | Keys.Shift | Keys.X;  // Bridge's own panel, not a Moonlight combo
            return Mods | (Keys)Enum.Parse(typeof(Keys), a[2]);
        }

        public static Keys Get(AppConfig cfg, string action)
        {
            int v;
            return cfg.Hotkeys != null && cfg.Hotkeys.TryGetValue(action, out v) && v != 0 ? (Keys)v : Default(action);
        }

        public static string Format(Keys k)
        {
            var parts = new List<string>();
            if ((k & Keys.Control) != 0) parts.Add("Ctrl");
            if ((k & Keys.Alt) != 0) parts.Add("Alt");
            if ((k & Keys.Shift) != 0) parts.Add("Shift");
            var code = k & Keys.KeyCode;
            string name;
            if (code >= Keys.D0 && code <= Keys.D9) name = ((int)(code - Keys.D0)).ToString();
            else if (code >= Keys.NumPad0 && code <= Keys.NumPad9) name = "Num" + (int)(code - Keys.NumPad0);
            else if (code == Keys.Return) name = "Enter";
            else if (code == Keys.Escape) name = "Esc";
            else if (code == Keys.Back) name = "Backspace";
            else if (code == Keys.Next) name = "PageDown";
            else if (code == Keys.Prior) name = "PageUp";
            else name = code.ToString();
            parts.Add(name);
            return string.Join("+", parts);
        }

        public static bool IsModifier(Keys code)
        {
            return code == Keys.ControlKey || code == Keys.ShiftKey || code == Keys.Menu ||
                   code == Keys.LControlKey || code == Keys.RControlKey || code == Keys.LShiftKey ||
                   code == Keys.RShiftKey || code == Keys.LMenu || code == Keys.RMenu || code == Keys.LWin || code == Keys.RWin;
        }

        /// <summary>A usable combo needs a modifier, or must be a function key (F1-F24) on its own.</summary>
        public static bool IsValid(Keys k)
        {
            var code = k & Keys.KeyCode;
            if (code == Keys.None || IsModifier(code)) return false;
            if ((k & Mods) != 0) return true;
            return code >= Keys.F1 && code <= Keys.F24;
        }
    }

    /// <summary>
    /// Decides, key by key, what Bridge's keyboard hook does while a Moonlight window is in front. Pure logic (no hook),
    /// so the self-test can feed it key sequences.
    ///
    /// One source per shortcut:
    /// - Moonlight's own combos (Ctrl+Alt+Shift+Q/X/Z/M/S/D) on their default keys are never touched here: Moonlight
    ///   handles them itself, exactly once. Bridge only watches what happened (for example the window mode).
    /// - A shortcut the user changed: the new combo is swallowed here and Moonlight's own combo is pressed instead
    ///   (Bridge's injected keys are ignored by this router). The default combo keeps working through Moonlight.
    /// - Bridge's own panel combo: swallowed here, Moonlight never sees the letter.
    ///
    /// Moonlight's keyboard grab (SDL) has its own low-level hook that swallows Ctrl, Alt, Win, Tab and Esc when it was
    /// installed after ours. So a modifier's key-up can go missing: modifiers that weren't seen for a while are dropped,
    /// so a stale Ctrl can never turn a plain key into a shortcut.
    /// </summary>
    public class KeyRouter
    {
        public const int ModifierTimeoutMs = 3000;
        Dictionary<Keys, string> map = new Dictionary<Keys, string>();
        readonly Dictionary<int, long> down = new Dictionary<int, long>();   // vk -> last key-down (or repeat) time
        readonly HashSet<int> swallowed = new HashSet<int>();

        public struct Result
        {
            public bool Swallow;
            /// <summary>null, "panel" (Bridge's own), or "send:X" (press Moonlight's Ctrl+Alt+Shift+X).</summary>
            public string Action;
        }

        public int Count { get { return map.Count; } }

        /// <summary>Which combos Bridge handles: its own panel always, Moonlight's actions only when changed from the default.</summary>
        public void Load(AppConfig cfg)
        {
            var m = new Dictionary<Keys, string>();
            foreach (var a in Hotkeys.Actions)
            {
                var k = Hotkeys.Get(cfg, a[0]);
                if (a[0] == "panel") { m[k] = "panel"; continue; }
                if (k == Hotkeys.Default(a[0])) continue;   // Moonlight's own key: Moonlight alone handles it
                if (!m.ContainsKey(k)) m[k] = "send:" + a[2];
            }
            map = m;
            LocalWin = cfg.SystemKeys == "alttab";
            LocalAltTab = cfg.SystemKeys == "winthere";
        }

        public void Reset() { down.Clear(); swallowed.Clear(); winDown = false; winUsed = false; }

        /// <summary>"alttab" setting: Moonlight takes both keys, the Windows key is kept on this PC here.</summary>
        public bool LocalWin { get; private set; }
        /// <summary>"winthere" setting: Moonlight takes both keys, Alt+Tab is kept on this PC here.</summary>
        public bool LocalAltTab { get; private set; }
        bool winDown, winUsed;

        /// <summary>
        /// Extra actions for the split settings: "start" (the Windows key alone: open this PC's Start),
        /// "win:N" (Windows key + the key combo N, a Keys value with Ctrl/Alt/Shift: run it on this PC),
        /// "alttab" / "alttab:back" (this PC's task switcher, Alt is still held by the user).
        /// </summary>
        public Result Feed(int vk, bool up, bool injected, long nowMs)
        {
            var r = new Result();
            if (injected) return r;                       // Bridge's own presses for Moonlight
            if (vk == 0x5B || vk == 0x5C)                 // Windows key: Moonlight's capture setting decides...
            {
                if (!LocalWin) return r;
                r.Swallow = true;                         // ...except "Windows key here": Moonlight never sees it
                if (!up) { if (!winDown) { winDown = true; winUsed = false; } return r; }
                if (winDown && !winUsed) r.Action = "start";
                winDown = false;
                return r;
            }
            if (up)
            {
                down.Remove(vk);
                r.Swallow = swallowed.Remove(vk);
                return r;
            }
            bool first = !down.ContainsKey(vk);
            down[vk] = nowMs;
            if (swallowed.Contains(vk) && !(LocalAltTab && vk == 0x09)) { r.Swallow = true; return r; }   // auto-repeat of a key we took
            if (!first && !(LocalAltTab && vk == 0x09)) return r;
            if (Hotkeys.IsModifier((Keys)vk)) return r;
            foreach (var old in down.Where(kv => kv.Key != vk && nowMs - kv.Value > ModifierTimeoutMs).Select(kv => kv.Key).ToList()) down.Remove(old);
            var combo = (Keys)vk;
            if (Has(0x11, 0xA2, 0xA3)) combo |= Keys.Control;
            if (Has(0x12, 0xA4, 0xA5)) combo |= Keys.Alt;
            if (Has(0x10, 0xA0, 0xA1)) combo |= Keys.Shift;
            if (LocalWin && winDown)                      // Windows key + something: all of it on this PC
            {
                winUsed = true;
                swallowed.Add(vk);
                r.Swallow = true;
                if (first) r.Action = "win:" + (int)combo;
                return r;
            }
            if (LocalAltTab && vk == 0x09 && (combo & Keys.Alt) != 0 && (combo & Keys.Control) == 0)
            {
                swallowed.Add(vk);                        // every Tab (also auto-repeat) moves this PC's switcher on
                r.Swallow = true;
                r.Action = (combo & Keys.Shift) != 0 ? "alttab:back" : "alttab";
                return r;
            }
            if (!first) return r;
            string action;
            if (!map.TryGetValue(combo, out action)) return r;
            swallowed.Add(vk);
            r.Swallow = true;
            r.Action = action;
            return r;
        }

        bool Has(params int[] vks) { return vks.Any(down.ContainsKey); }
    }

    /// <summary>
    /// The low-level keyboard hook around KeyRouter. Only active while a Moonlight window is in front, and re-installed
    /// often so it usually runs before Moonlight's own hook (hooks run newest-first).
    /// </summary>
    public class HotkeyEngine : IDisposable
    {
        readonly AppConfig cfg;
        readonly Control ui;
        readonly Action<string> own;  // "panel", "front" (Moonlight came to the front), "away" (it left)
        readonly LowLevelKeyboardProc proc;
        readonly System.Windows.Forms.Timer timer;
        readonly Stopwatch clock = Stopwatch.StartNew();
        public readonly KeyRouter Router = new KeyRouter();
        IntPtr hook;
        IntPtr frontWindow;   // the Moonlight window while it is in front
        bool wasFront;

        public HotkeyEngine(AppConfig cfg, Control ui, Action<string> own)
        {
            this.cfg = cfg; this.ui = ui; this.own = own;
            proc = OnKey;
            Reload();
            timer = new System.Windows.Forms.Timer { Interval = 250 };
            timer.Tick += delegate { Tick(); };
            timer.Start();
        }

        public void Reload() { Router.Load(cfg); }

        void Tick()
        {
            if (MoonlightInFront())
            {
                if (!wasFront) { wasFront = true; Router.Reset(); own("front"); }
                frontWindow = GetForegroundWindow();
                Unhook();   // re-install so ours stays ahead of Moonlight's hook, which SDL re-adds on focus and grab changes
                hook = SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(null), 0);
                if (hook == IntPtr.Zero) Log.Write("hook failed: " + Marshal.GetLastWin32Error());
            }
            else
            {
                if (wasFront) { wasFront = false; own("away"); }
                Unhook();
                Router.Reset();
            }
        }

        void Unhook()
        {
            if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
        }

        IntPtr OnKey(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0)
                {
                    var k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                    int msg = wParam.ToInt32();
                    // after a local Alt+Tab / Windows key Moonlight is no longer in front: until the next tick unhooks
                    // us, everything belongs to this PC already
                    if ((Router.LocalWin || Router.LocalAltTab) && GetForegroundWindow() != frontWindow)
                        return CallNextHookEx(hook, nCode, wParam, lParam);
                    var r = Router.Feed((int)k.vkCode, msg == WM_KEYUP || msg == WM_SYSKEYUP, (k.flags & LLKHF_INJECTED) != 0, clock.ElapsedMilliseconds);
                    if (r.Action != null)
                    {
                        var act = r.Action;
                        if (act.StartsWith("send:")) { var letter = act[5]; ui.BeginInvoke((Action)(() => Send(letter))); }
                        else if (act == "start" || act.StartsWith("win:") || act.StartsWith("alttab")) ui.BeginInvoke((Action)(() => Local(act)));
                        else ui.BeginInvoke((Action)(() => own(act)));
                    }
                    if (r.Swallow) return (IntPtr)1;
                }
            }
            catch (Exception ex) { Log.Write("hotkey: " + ex.Message); }
            return CallNextHookEx(hook, nCode, wParam, lParam);
        }

        public static bool MoonlightInFront()
        {
            var w = GetForegroundWindow();
            if (w == IntPtr.Zero) return false;
            uint pid;
            GetWindowThreadProcessId(w, out pid);
            try { using (var p = Process.GetProcessById((int)pid)) return p.ProcessName.Equals("Moonlight", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        /// <summary>Presses Moonlight's own Ctrl+Alt+Shift+letter combo (Moonlight then does that action once).</summary>
        public static void Send(char letter)
        {
            var seq = Combo(letter);
            SendInput((uint)seq.Count, seq.ToArray(), Marshal.SizeOf(typeof(INPUT)));
        }

        /// <summary>The key presses Send() makes, as (virtual key, up) pairs - for the self-test.</summary>
        public static List<Tuple<int, bool>> ComboKeys(char letter)
        {
            return Combo(letter).Select(i => Tuple.Create((int)i.U.ki.wVk, (i.U.ki.dwFlags & 2u) != 0)).ToList();
        }

        static List<INPUT> Combo(char letter)
        {
            ushort vk = (ushort)char.ToUpperInvariant(letter);
            var seq = new List<INPUT>();
            foreach (ushort m in new ushort[] { 0xA2, 0xA4, 0xA0 }) seq.Add(Key(m, false));
            seq.Add(Key(vk, false));
            seq.Add(Key(vk, true));
            foreach (ushort m in new ushort[] { 0xA0, 0xA4, 0xA2 }) seq.Add(Key(m, true));
            return seq;
        }

        static INPUT Key(ushort vk, bool up)
        {
            return new INPUT
            {
                type = 1,
                U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = (ushort)MapVirtualKey(vk, 0), dwFlags = up ? 2u : 0u } }
            };
        }

        /// <summary>
        /// Runs a key the split settings keep on this PC. Moonlight's grab (SDL's own hook) would take any key Bridge
        /// presses while its window is in front, so this PC's taskbar is brought to the front first; Moonlight then lets
        /// go of the keyboard and the keys reach Windows.
        /// </summary>
        void Local(string act)
        {
            try
            {
                var tray = FindWindow("Shell_TrayWnd", null);
                if (act == "start")
                {
                    // opens Start without any key press (Moonlight can't take it)
                    PostMessage(tray, WM_SYSCOMMAND, (IntPtr)SC_TASKLIST, IntPtr.Zero);
                    return;
                }
                if (act.StartsWith("win:"))
                {
                    var combo = (Keys)int.Parse(act.Substring(4));
                    if ((combo & Keys.KeyCode) == Keys.L && (combo & (Keys.Control | Keys.Alt | Keys.Shift)) == 0)
                    {
                        LockWorkStation();   // Windows+L can't be pressed by a program
                        return;
                    }
                    ToFront(tray);
                    Later(() => SendKeys(WinCombo(combo)));
                    return;
                }
                // Alt+Tab: the user still holds Alt, so a Tab on this PC opens its switcher and Alt's release picks
                bool back = act.EndsWith(":back");
                if (GetForegroundWindow() == frontWindow) { ToFront(tray); Later(() => SendKeys(TabKeys(back))); }
                else SendKeys(TabKeys(back));
            }
            catch (Exception ex) { Log.Write("local key: " + ex.Message); }
        }

        void Later(Action a)
        {
            var t = new System.Windows.Forms.Timer { Interval = 60 };
            t.Tick += delegate { t.Stop(); t.Dispose(); a(); };
            t.Start();
        }

        static void ToFront(IntPtr w)
        {
            // Windows only lets the app that got the last input take the front: a tap of an unused key makes that us
            SendKeys(new List<INPUT> { Key(0x87 /*F24*/, false), Key(0x87, true) });
            SetForegroundWindow(w);
        }

        static void SendKeys(List<INPUT> seq) { SendInput((uint)seq.Count, seq.ToArray(), Marshal.SizeOf(typeof(INPUT))); }

        /// <summary>Windows key + combo as key presses (for the self-test too).</summary>
        public static List<Tuple<int, bool>> WinComboKeys(Keys combo)
        {
            return WinCombo(combo).Select(i => Tuple.Create((int)i.U.ki.wVk, (i.U.ki.dwFlags & 2u) != 0)).ToList();
        }

        static List<INPUT> WinCombo(Keys combo)
        {
            var mods = new List<ushort> { 0x5B };
            if ((combo & Keys.Control) != 0) mods.Add(0xA2);
            if ((combo & Keys.Alt) != 0) mods.Add(0xA4);
            if ((combo & Keys.Shift) != 0) mods.Add(0xA0);
            ushort vk = (ushort)(combo & Keys.KeyCode);
            var seq = new List<INPUT>();
            foreach (var m in mods) seq.Add(Key(m, false));
            seq.Add(Key(vk, false)); seq.Add(Key(vk, true));
            for (int i = mods.Count - 1; i >= 0; i--) seq.Add(Key(mods[i], true));
            return seq;
        }

        static List<INPUT> TabKeys(bool back)
        {
            var seq = new List<INPUT>();
            if (back) seq.Add(Key(0xA0, false));
            seq.Add(Key(0x09, false)); seq.Add(Key(0x09, true));
            if (back) seq.Add(Key(0xA0, true));
            return seq;
        }

        public void Dispose() { timer.Stop(); timer.Dispose(); Unhook(); }

        // ---- interop
        const int WH_KEYBOARD_LL = 13;
        const int WM_KEYUP = 0x0101, WM_SYSKEYUP = 0x0105;
        const uint LLKHF_INJECTED = 0x10;

        delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        struct INPUT { public uint type; public InputUnion U; }

        [StructLayout(LayoutKind.Explicit)]
        struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }

        [StructLayout(LayoutKind.Sequential)]
        struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc fn, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint mapType);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool LockWorkStation();
        const int WM_SYSCOMMAND = 0x0112, SC_TASKLIST = 0xF130;
    }

    /// <summary>
    /// Follows whether the Moonlight window is fullscreen or a window, whoever switched it (Moonlight's own
    /// Ctrl+Alt+Shift+X, the panel, a changed shortcut). Reports each real change once.
    /// </summary>
    public class WindowModeTracker
    {
        bool? mode;
        public WindowModeTracker(bool windowed) { mode = windowed; }
        public bool Windowed { get { return mode == true; } }

        /// <summary>windowed = the window's state now, null = no window (ignored). True when it changed.</summary>
        public bool Feed(bool? windowed)
        {
            if (windowed == null || windowed == mode) return false;
            mode = windowed;
            return true;
        }

        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int index);

        /// <summary>A real window has a title bar; borderless fullscreen has none. null when there is no window.</summary>
        public static bool? IsWindowed(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return null;
            return (GetWindowLong(hwnd, -16 /*GWL_STYLE*/) & 0x00C00000 /*WS_CAPTION*/) == 0x00C00000;
        }
    }
    // ---------------------------------------------------------------- editor
    public class HotkeyForm : Form
    {
        readonly AppConfig cfg;
        readonly Dictionary<string, Keys> values = new Dictionary<string, Keys>();
        readonly Dictionary<string, TextBox> boxes = new Dictionary<string, TextBox>();
        readonly Label err;

        public HotkeyForm(AppConfig cfg)
        {
            this.cfg = cfg;
            Theme.Style(this, Loc.T("hk.title"), 460, 560);
            Theme.Dialog(this);
            KeyPreview = false;
            var s = new Stack(this, 28, 22, 404);
            s.Add(Theme.Lbl(Loc.T("hk.title"), 16, Theme.Text, System.Drawing.FontStyle.Bold), 4);
            s.Add(Theme.Wrap(Loc.T("hk.intro"), 9.5f, Theme.Muted, Theme.P(404)), 14);
            foreach (var a in Hotkeys.Actions)
            {
                var id = a[0];
                values[id] = Hotkeys.Get(cfg, id);
                s.Add(Theme.Lbl(Loc.T(a[1]), 9.5f, Theme.Muted), 3);
                var tb = s.Add(Theme.Txt(false), 10);
                tb.ReadOnly = true;
                tb.BackColor = Theme.Input;
                tb.Cursor = Cursors.Hand;
                tb.ShortcutsEnabled = false;
                tb.Text = Hotkeys.Format(values[id]);
                tb.Enter += delegate { tb.Text = Loc.T("hk.press"); };
                tb.Leave += delegate { tb.Text = Hotkeys.Format(values[id]); };
                tb.PreviewKeyDown += (o, e) => e.IsInputKey = true;
                tb.KeyDown += (o, e) =>
                {
                    e.SuppressKeyPress = true; e.Handled = true;
                    if (Hotkeys.IsModifier(e.KeyCode)) return;
                    if (!Hotkeys.IsValid(e.KeyData)) { err.Text = Loc.T("hk.invalid"); return; }
                    var dup = values.FirstOrDefault(kv => kv.Key != id && kv.Value == e.KeyData);
                    if (dup.Key != null) { err.Text = Loc.T("hk.dup"); return; }
                    err.Text = "";
                    values[id] = e.KeyData;
                    tb.Text = Hotkeys.Format(e.KeyData);
                    SelectNextControl(tb, true, true, false, true);
                };
                boxes[id] = tb;
            }
            err = s.Add(Theme.Wrap("", 9.5f, Theme.Red, Theme.P(404)), 8);
            var save = s.Add(Theme.Btn(Loc.T("btn.save")), 8);
            var reset = s.Add(Theme.Btn(Loc.T("hk.reset"), false));
            save.Click += delegate
            {
                cfg.Hotkeys = values.ToDictionary(kv => kv.Key, kv => (int)kv.Value);
                cfg.Save();
                DialogResult = DialogResult.OK;
            };
            reset.Click += delegate
            {
                foreach (var a in Hotkeys.Actions) { values[a[0]] = Hotkeys.Default(a[0]); boxes[a[0]].Text = Hotkeys.Format(values[a[0]]); }
                err.Text = "";
            };
            ClientSize = new System.Drawing.Size(ClientSize.Width, reset.Bottom + Theme.P(22));
            Shown += delegate { ActiveControl = save; };
        }
    }
}
