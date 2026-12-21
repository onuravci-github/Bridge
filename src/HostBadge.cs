using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Bridge
{
    /// <summary>
    /// "HOOK is connected to this PC": a small label at the bottom of the main screen while another PC streams this one.
    /// Only the person sitting here sees it: Windows leaves it out of screen capture, so it is not in the streamed picture.
    /// Clicks go through it (the other side can't see that something is there), and it never takes focus.
    /// </summary>
    public sealed class HostBadge : Form
    {
        string line = "";
        bool? hidden;   // left out of screen capture? (Windows 10 2004 and newer)

        public HostBadge()
        {
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.Card;
            Font = Theme.F(9.5f, FontStyle.Bold);
            DoubleBuffered = true;
            Opacity = 0.92;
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

        public void Say(string text)
        {
            if (!HiddenFromCapture) return;
            if (text != line || !Visible)
            {
                line = text;
                var size = TextRenderer.MeasureText(line, Font);
                Size = new Size(size.Width + Theme.P(44), Theme.P(32));
                using (var p = NoteArt.Round(new RectangleF(0, 0, Width, Height), Height / 2f))
                {
                    var old = Region;
                    Region = new Region(p);
                    if (old != null) old.Dispose();
                }
                Invalidate();
            }
            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Bottom - Height - Theme.P(10));
            if (!Visible) Show();
            // other always-on-top windows may have covered it meanwhile
            SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10 /*NOSIZE, NOMOVE, NOACTIVATE*/);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float d = Theme.P(10);
            using (var b = new SolidBrush(Theme.Green)) g.FillEllipse(b, Theme.P(15), (Height - d) / 2f, d, d);
            TextRenderer.DrawText(g, line, Font, new Rectangle(Theme.P(30), 0, Width - Theme.P(36), Height), Theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        }

        [DllImport("user32.dll", SetLastError = true)] static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    }
}
