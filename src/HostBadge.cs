using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Bridge
{
    /// <summary>
    /// "HOOK is connected to this PC": a large card, drawn like Bridge's notifications, in the bottom right corner of the main screen, on top of everything for as long as another PC streams this one.
    /// Only the person sitting here sees it: Windows leaves it out of screen capture, so it is not in the streamed picture.
    /// Clicks go through it (the other side can't see that something is there), and it never takes focus.
    /// </summary>
    public sealed class HostBadge : Form
    {
        const float Larger = 1.5f;   // than a notification
        string line = "", more = "";
        Bitmap picture;
        NoteLayout lay;
        readonly Timer keep = new Timer { Interval = 1000 };
        bool? hidden;   // left out of screen capture? (Windows 10 2004 and newer)

        public HostBadge()
        {
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            // The card's own picture, cut out along its edge: Windows can't keep a window with per-pixel transparency
            // (what the notifications use, for their shadow) out of screen capture.
            BackColor = Theme.Card;
            DoubleBuffered = true;
            Opacity = 0.97;
            keep.Tick += delegate { Keep(); };
            Text = "Bridge";
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80000 /*LAYERED*/ | 0x20 /*TRANSPARENT*/ | 0x80 /*TOOLWINDOW*/ | 0x8000000 /*NOACTIVATE*/ | 0x8 /*TOPMOST*/;
                return cp;
            }
        }

        /// <summary>False when this Windows can't keep it out of the streamed picture (then it is not shown at all).</summary>
        public bool HiddenFromCapture
        {
            get
            {
                if (hidden == null)
                {
                    hidden = SetWindowDisplayAffinity(Handle, 0x11 /*WDA_EXCLUDEFROMCAPTURE*/);
                    if (hidden == false) Log.Write("host label: can't be kept out of the picture (" + Marshal.GetLastWin32Error() + "), not shown");
                }
                return hidden == true;
            }
        }

        /// <summary>title: who is connected (large); detail: for how long, and whether they are idle.</summary>
        public void Say(string title, string detail)
        {
            if (!HiddenFromCapture) return;
            if (title != line || detail != more || picture == null)
            {
                line = title; more = detail;
                Clear();
                picture = NoteArt.Render(new Note { Kind = NoteKind.Connected, Title = line, Text = more }, Theme.Scale * Larger, NoteArt.HoverNone, 1, out lay);
                Size = lay.Card.Size;
                using (var p = NoteArt.Round(new RectangleF(0, 0, Width, Height), Theme.Scale * Larger * 14))
                {
                    var old = Region;
                    Region = new Region(p);
                    if (old != null) old.Dispose();
                }
                Invalidate();
            }
            if (!Visible) Show();
            Keep();
            keep.Start();
        }

        /// <summary>Bottom right of the main screen, above everything: full-screen windows, "show desktop" and other always-on-top windows may have covered it.</summary>
        void Keep()
        {
            var at = Place();
            SetWindowPos(Handle, (IntPtr)(-1), at.X, at.Y, 0, 0, 0x1 | 0x10 | 0x40 /*NOSIZE, NOACTIVATE, SHOWWINDOW*/);
        }

        Point Place()
        {
            var wa = Screen.PrimaryScreen.WorkingArea;
            return new Point(wa.Right - Theme.P(10) - Width, wa.Bottom - Theme.P(10) - Height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (picture != null) e.Graphics.DrawImage(picture, new Rectangle(0, 0, Width, Height), lay.Card, GraphicsUnit.Pixel);
        }

        void Clear() { if (picture != null) { picture.Dispose(); picture = null; } }

        /// <summary>Nobody is connected any more. The only way it goes away: hidden by anything else, it comes back within a second.</summary>
        public void Away() { keep.Stop(); Hide(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) keep.Dispose();
            Clear();
            base.Dispose(disposing);
        }

        [DllImport("user32.dll", SetLastError = true)] static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    }
}
