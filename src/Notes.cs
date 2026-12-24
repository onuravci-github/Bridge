using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace Bridge
{
    public enum NoteKind { Connected, Disconnected, Dropped, HostEnded, FileReceived, Clipboard, Info, Warning, Update }

    public class NoteButton
    {
        public string Text;
        public bool Primary;
        public Action Run;
        public NoteButton(string text, bool primary, Action run) { Text = text; Primary = primary; Run = run; }
    }

    /// <summary>One notification: what it says and what clicking it does.</summary>
    public class Note
    {
        public NoteKind Kind;
        public string Title, Text;
        /// <summary>Kept for later (instead of dropped) while a stream is on screen; still shown when a fullscreen app runs.</summary>
        public bool Important;
        /// <summary>About the picture itself: shown over it, where the user is looking.</summary>
        public bool OverStream;
        /// <summary>A small one-line pill without buttons, gone after a moment (clipboard).</summary>
        public bool Subtle;
        public Action Click;
        public List<NoteButton> Buttons = new List<NoteButton>();
        public double Seconds = 6;
    }

    /// <summary>
    /// Decides whether a notification shows now, later or not at all. Nothing pops up while a stream picture is on screen
    /// (Moonlight in front here, or this PC being streamed), except what is about the picture itself; important ones wait until it isn't. While a fullscreen app,
    /// a presentation or quiet time is on, only important ones show. The whole thing can be switched off in Settings.
    /// </summary>
    public static class Notifier
    {
        public static Func<bool> Muted = () => false;
        public static Func<bool> StreamOnScreen = () => false;
        /// <summary>Self-test: open the windows far off screen.</summary>
        public static bool Offscreen;
        static readonly List<Note> waiting = new List<Note>();
        public static int WaitingCount { get { return waiting.Count; } }

        public static void Show(Note n)
        {
            if (Muted()) return;
            if (!n.OverStream && StreamOnScreen())
            {
                if (n.Important)
                {
                    waiting.RemoveAll(w => w.Kind == n.Kind && w.Title == n.Title);
                    waiting.Add(n);
                    if (waiting.Count > 4) waiting.RemoveAt(0);
                }
                return;
            }
            if (!n.Important && ScreenBusy()) return;
            NoteWindow.Open(n);
        }

        /// <summary>Shows what waited for the stream to leave the screen.</summary>
        public static void Flush()
        {
            if (Muted()) { waiting.Clear(); return; }
            if (waiting.Count == 0 || StreamOnScreen()) return;
            var list = waiting.ToList();
            waiting.Clear();
            foreach (var n in list) NoteWindow.Open(n);
        }

        /// <summary>The stream came to the front: everything on screen goes away at once.</summary>
        public static void HideAll() { NoteWindow.DismissAll(); }

#if MAC
        public static bool ScreenBusy() { return !Sys.Offline && MacSys.OtherAppFullScreen(); }

        /// <summary>System Settings > Accessibility > Reduce motion; on = no motion.</summary>
        public static bool Animate { get { return !MacSys.ReduceMotion; } }
#else
        // QUNS_BUSY = 2 (fullscreen app), QUNS_RUNNING_D3D_FULL_SCREEN = 3, QUNS_PRESENTATION_MODE = 4, QUNS_QUIET_TIME = 6
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

        public static bool ScreenBusy()
        {
            if (Sys.Offline) return false;
            try
            {
                int s;
                if (SHQueryUserNotificationState(out s) != 0) return false;
                return s == 2 || s == 3 || s == 4 || s == 6;
            }
            catch { return false; }
        }

        [DllImport("user32.dll")] static extern bool SystemParametersInfo(int action, int param, ref bool value, int ini);

        /// <summary>Windows' "Show animations" setting (SPI_GETCLIENTAREAANIMATION); off = no motion.</summary>
        public static bool Animate
        {
            get
            {
                bool on = true;
                try { SystemParametersInfo(0x1042, 0, ref on, 0); } catch { }
                return on;
            }
        }
#endif
    }

    /// <summary>The notifications Bridge shows, built in one place (the self-test draws the same ones).</summary>
    public static class Notes
    {
        public static string Duration(TimeSpan t)
        {
            if (t.TotalMinutes < 1) return Loc.T("note.dur.short");
            if (t.TotalHours < 1) return Loc.F("note.dur.min", (int)t.TotalMinutes);
            return Loc.F("note.dur.hour", (int)t.TotalHours, t.Minutes);
        }

        /// <summary>Files from the other PC landed in Downloads (Taildrop): open it, or show it in its folder.</summary>
        public static Note Received(string from, string[] names, string folder)
        {
            var n = new Note { Kind = NoteKind.FileReceived, Important = true, Seconds = 9 };
            string first = names.Length > 0 ? System.IO.Path.Combine(folder, names[0]) : folder;
            Action show = delegate
            {
#if MAC
                if (System.IO.File.Exists(first) || System.IO.Directory.Exists(first)) MacFiles.Reveal(first); else MacFiles.Open(folder);
#else
                if (System.IO.File.Exists(first) || System.IO.Directory.Exists(first)) Process.Start("explorer.exe", "/select,\"" + first + "\"");
                else Process.Start(folder);
#endif
            };
            if (names.Length == 1)
            {
                n.Title = Loc.F("note.recv.one", from);
                n.Text = names[0];
#if MAC
                Action open = delegate { MacFiles.Open(System.IO.File.Exists(first) ? first : folder); };
#else
                Action open = delegate { Process.Start(System.IO.File.Exists(first) ? first : folder); };
#endif
                n.Click = open;
                n.Buttons.Add(new NoteButton(Loc.T("note.open"), true, open));
                n.Buttons.Add(new NoteButton(Loc.T("note.showfolder"), false, show));
            }
            else
            {
                n.Title = Loc.F("note.recv.many", names.Length, from);
                n.Text = string.Join(", ", names);
                n.Click = show;
                n.Buttons.Add(new NoteButton(Loc.T("note.showfolder"), true, show));
            }
            return n;
        }

        public static Note Disconnected(string name, TimeSpan length, Action again)
        {
            var n = new Note { Kind = NoteKind.Disconnected, Title = Loc.F("note.disc.title", name), Text = Loc.F("note.disc.text", Duration(length)), Seconds = 7 };
            if (again != null) n.Buttons.Add(new NoteButton(Loc.T("note.again"), true, again));
            return n;
        }

        /// <summary>mbps 0 = reconnecting at the same speed.</summary>
        public static Note Dropped(int mbps)
        {
            return new Note { Kind = NoteKind.Dropped, Title = Loc.T("drop.title"), Text = mbps > 0 ? Loc.F("drop.text", mbps) : Loc.T("drop.text.same"), Seconds = 5 };
        }

        /// <summary>Who is connected to this PC, for how long, and since when nothing was done there (idleSeconds -1 = unknown).</summary>
        public static string HostLine(string name, TimeSpan length, int idleSeconds)
        {
            var s = Loc.F("host.viewer", name ?? Loc.T("host.viewer.unknown"));
            if (length.TotalMinutes >= 1) s += "  \u00B7  " + Duration(length);
            if (idleSeconds >= 60) s += "  \u00B7  " + Loc.F("host.viewer.idle", Duration(TimeSpan.FromSeconds(idleSeconds)));
            return s;
        }

        /// <summary>The same in two parts, for the large card on the screen.</summary>
        public static string HostTitle(string name) { return Loc.F("host.viewer", name ?? Loc.T("host.viewer.unknown")); }
        public static string HostDetail(TimeSpan length, int idleSeconds)
        {
            var s = Duration(length);
            if (idleSeconds >= 60) s += "  \u00B7  " + Loc.F("host.viewer.idle", Duration(TimeSpan.FromSeconds(idleSeconds)));
            return s;
        }

        public static Note ClipSilent(string who)
        {
            return new Note { Kind = NoteKind.Warning, Important = true, Title = Loc.T("clip.silent.title"), Text = Loc.F("clip.silent.text", who), Seconds = 9 };
        }

        public static Note HostEnded(TimeSpan length)
        {
            return new Note { Kind = NoteKind.HostEnded, Title = Loc.T("note.host.title"), Text = Loc.F("note.host.text", Duration(length)), Seconds = 7 };
        }

        public static Note Clipboard(string from)
        {
            return new Note { Kind = NoteKind.Clipboard, Subtle = true, Title = Loc.F("note.clip", from), Seconds = 1.8 };
        }

        public static Note InTray(Action open)
        {
            return new Note { Kind = NoteKind.Info, Title = Loc.T("tray.bg.title"), Text = Loc.T("tray.bg.text"), Click = open, Seconds = 7 };
        }

        /// <summary>Another monitor of the other PC was chosen, but the picture still shows the old one.</summary>
        public static Note ScreenFailed(string who, int number)
        {
            return new Note { Kind = NoteKind.Warning, Important = true, OverStream = true, Title = Loc.F("screen.fail.title", number), Text = Loc.F("screen.fail.text", who), Seconds = 12 };
        }

        public static Note ReceiveFailed(string who)
        {
            return new Note { Kind = NoteKind.Warning, Important = true, Title = Loc.T("recv.fail.title"), Text = Loc.F("recv.fail.text", who), Seconds = 9 };
        }
    }
}
