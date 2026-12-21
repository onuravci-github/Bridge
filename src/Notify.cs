using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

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
        /// <summary>A small one-line pill without buttons, gone after a moment (clipboard).</summary>
        public bool Subtle;
        public Action Click;
        public List<NoteButton> Buttons = new List<NoteButton>();
        public double Seconds = 6;
    }

    /// <summary>
    /// Decides whether a notification shows now, later or not at all. Nothing pops up while a stream picture is on screen
    /// (Moonlight in front here, or this PC being streamed); important ones wait until it isn't. While a fullscreen app,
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
            if (StreamOnScreen())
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
    }

    /// <summary>Where things are in a rendered notification (bitmap pixels).</summary>
    public class NoteLayout
    {
        public Size Size;
        public Rectangle Card, Close;
        public List<Rectangle> Buttons = new List<Rectangle>();
    }

    /// <summary>Draws a notification into a 32-bit bitmap with real transparency: shadow, rounded card, badge, text, buttons.</summary>
    public static class NoteArt
    {
        public const int HoverNone = -3, HoverCard = -1, HoverClose = -2;
        static readonly Color CardTop = Color.FromArgb(34, 38, 49), CardBottom = Color.FromArgb(25, 28, 36);
        static readonly Color TextMuted = Color.FromArgb(162, 168, 186);

        public static Color KindColor(NoteKind k)
        {
            switch (k)
            {
                case NoteKind.Connected: return Theme.Green;
                case NoteKind.Disconnected: return Color.FromArgb(104, 112, 134);
                case NoteKind.Dropped: return Color.FromArgb(245, 166, 35);
                case NoteKind.FileReceived: return Color.FromArgb(38, 186, 164);
                case NoteKind.Clipboard: return Color.FromArgb(140, 118, 255);
                case NoteKind.Warning: return Theme.Red;
                default: return Theme.Accent;
            }
        }

        static Font Px(float px, FontStyle st, string family = "Segoe UI")
        {
            try { return new Font(family, px, st, GraphicsUnit.Pixel); }
            catch { return new Font("Segoe UI", px, st, GraphicsUnit.Pixel); }
        }

        public static Bitmap Render(Note n, float s, int hover, double frac, out NoteLayout lay)
        {
            lay = new NoteLayout();
            int padL = P(20, s), padT = P(14, s), padR = P(20, s), padB = P(28, s);
            using (var title = Px(n.Subtle ? 13 * s : 14.5f * s, FontStyle.Regular, "Segoe UI Semibold"))
            using (var body = Px(12.5f * s, FontStyle.Regular))
            using (var small = Px(11.5f * s, FontStyle.Regular, "Segoe UI Semibold"))
            using (var btnFont = Px(12.5f * s, FontStyle.Regular, "Segoe UI Semibold"))
            using (var measureBmp = new Bitmap(1, 1))
            using (var mg = Graphics.FromImage(measureBmp))
            {
                mg.TextRenderingHint = TextRenderingHint.AntiAlias;
                var fmt = StringFormat.GenericTypographic;
                int cardW, cardH;
                if (n.Subtle)
                {
                    var ts = mg.MeasureString(n.Title ?? "", title, P(420, s), fmt);
                    cardH = P(40, s);
                    cardW = P(8 + 24 + 10, s) + (int)Math.Ceiling(ts.Width) + P(18, s);
                }
                else
                {
                    cardW = P(352, s);
                    if (n.Buttons.Count > 0)
                    {
                        float row = P(64 + 16, s) + P(8, s) * (n.Buttons.Count - 1);
                        foreach (var nb in n.Buttons) row += (float)Math.Ceiling(mg.MeasureString(nb.Text, btnFont, 1000, fmt).Width) + P(26, s);
                        cardW = Math.Max(cardW, (int)Math.Ceiling(row));
                    }
                    int textW = cardW - P(64 + 16, s);
                    float th = mg.MeasureString(n.Title ?? "", title, textW, fmt).Height;
                    float bh = string.IsNullOrEmpty(n.Text) ? 0 : Math.Min(mg.MeasureString(n.Text, body, textW, fmt).Height, body.GetHeight() * 3.2f);
                    int y = P(40, s) + (int)Math.Ceiling(th) + (bh > 0 ? P(3, s) + (int)Math.Ceiling(bh) : 0);
                    y = Math.Max(y, P(40 + 40, s));
                    if (n.Buttons.Count > 0) y += P(12 + 30, s);
                    cardH = y + P(16, s);
                }
                lay.Card = new Rectangle(padL, padT, cardW, cardH);
                lay.Size = new Size(padL + cardW + padR, padT + cardH + padB);
                if (n.Subtle) lay.Size = new Size(padL + cardW + padR, padT + cardH + P(22, s));

                var bmp = new Bitmap(lay.Size.Width, lay.Size.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.TextRenderingHint = TextRenderingHint.AntiAlias;
                    g.Clear(Color.Transparent);
                    float radius = n.Subtle ? cardH / 2f : P(14, s);
                    Shadow(g, lay.Card, radius, s);

                    var card = new RectangleF(lay.Card.X, lay.Card.Y, lay.Card.Width, lay.Card.Height);
                    using (var path = Round(card, radius))
                    {
                        using (var br = new LinearGradientBrush(card, CardTop, CardBottom, 90f)) g.FillPath(br, path);
                        if (hover != HoverNone && !n.Subtle)
                            using (var hb = new SolidBrush(Color.FromArgb(8, 255, 255, 255))) g.FillPath(hb, path);
                        // a faint stripe of the kind's colour along the left edge
                        var kc = KindColor(n.Kind);
                        var clip = g.Clip;
                        g.SetClip(path);
                        using (var glow = new LinearGradientBrush(new RectangleF(card.X, card.Y, P(90, s), card.Height), Color.FromArgb(40, kc), Color.FromArgb(0, kc), 0f))
                            g.FillRectangle(glow, card.X, card.Y, P(90, s), card.Height);
                        if (!n.Subtle && frac > 0)
                            using (var pb = new SolidBrush(Color.FromArgb(170, kc)))
                                g.FillRectangle(pb, card.X, card.Bottom - P(2, s) - 0.5f, (float)(card.Width * Math.Min(1, frac)), P(2, s) + 0.5f);
                        g.Clip = clip;
                        using (var pen = new Pen(Color.FromArgb(26, 255, 255, 255), Math.Max(1f, s))) g.DrawPath(pen, path);
                    }

                    if (n.Subtle)
                    {
                        var badge = new RectangleF(card.X + P(8, s), card.Y + (card.Height - P(24, s)) / 2f, P(24, s), P(24, s));
                        Badge(g, badge, n.Kind, s * 0.66f);
                        using (var tb = new SolidBrush(Theme.Text))
                            g.DrawString(n.Title ?? "", title, tb, new PointF(badge.Right + P(10, s), card.Y + (card.Height - title.GetHeight()) / 2f - P(1, s)), fmt);
                        return bmp;
                    }

                    // header: brand mark + "Bridge", close cross on hover
                    var mark = new RectangleF(card.X + P(13, s), card.Y + P(10, s), P(18, s), P(18, s));
                    Brand(g, mark, s);
                    using (var mb = new SolidBrush(TextMuted)) g.DrawString("Bridge", small, mb, new PointF(mark.Right + P(6, s), mark.Y + (mark.Height - small.GetHeight()) / 2f - P(0.5f, s)), fmt);
                    lay.Close = new Rectangle(lay.Card.Right - P(34, s), lay.Card.Y + P(6, s), P(26, s), P(26, s));
                    if (hover != HoverNone)
                    {
                        if (hover == HoverClose) using (var cb = new SolidBrush(Color.FromArgb(30, 255, 255, 255))) g.FillEllipse(cb, lay.Close);
                        float c = P(4.5f, s), cx = lay.Close.X + lay.Close.Width / 2f, cy = lay.Close.Y + lay.Close.Height / 2f;
                        using (var xp = new Pen(hover == HoverClose ? Theme.Text : TextMuted, 1.6f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        {
                            g.DrawLine(xp, cx - c, cy - c, cx + c, cy + c);
                            g.DrawLine(xp, cx - c, cy + c, cx + c, cy - c);
                        }
                    }

                    var bigBadge = new RectangleF(card.X + P(14, s), card.Y + P(40, s), P(40, s), P(40, s));
                    Badge(g, bigBadge, n.Kind, s);
                    float x = card.X + P(64, s), yy = card.Y + P(38, s);
                    int w = (int)card.Width - P(64 + 16, s);
                    using (var tb = new SolidBrush(Theme.Text))
                    {
                        var r = new RectangleF(x, yy, w, mg.MeasureString(n.Title ?? "", title, w, fmt).Height + 1);
                        g.DrawString(n.Title ?? "", title, tb, r, fmt);
                        yy = r.Bottom + P(3, s);
                    }
                    if (!string.IsNullOrEmpty(n.Text))
                        using (var bb = new SolidBrush(TextMuted))
                        using (var f2 = new StringFormat(fmt) { Trimming = StringTrimming.EllipsisCharacter })
                        {
                            float h = Math.Min(mg.MeasureString(n.Text, body, w, fmt).Height, body.GetHeight() * 3.2f);
                            g.DrawString(n.Text, body, bb, new RectangleF(x, yy, w, h + 1), f2);
                        }

                    if (n.Buttons.Count > 0)
                    {
                        float bx = x, by = lay.Card.Bottom - P(16 + 30, s);
                        for (int i = 0; i < n.Buttons.Count; i++)
                        {
                            var b = n.Buttons[i];
                            float tw = mg.MeasureString(b.Text, btnFont, 1000, fmt).Width;
                            var rect = new Rectangle((int)bx, (int)by, (int)Math.Ceiling(tw) + P(26, s), P(30, s));
                            lay.Buttons.Add(rect);
                            bool hot = hover == i;
                            Color fill = b.Primary ? (hot ? ControlPaint.Light(Theme.Accent, 0.25f) : Theme.Accent)
                                                   : Color.FromArgb(hot ? 44 : 24, 255, 255, 255);
                            using (var bp = Round(rect, P(8, s)))
                            using (var fb = new SolidBrush(fill)) g.FillPath(fb, bp);
                            using (var tbr = new SolidBrush(b.Primary ? Color.White : Theme.Text))
                                g.DrawString(b.Text, btnFont, tbr, new PointF(rect.X + P(13, s), rect.Y + (rect.Height - btnFont.GetHeight()) / 2f), fmt);
                            bx = rect.Right + P(8, s);
                        }
                    }
                }
                return bmp;
            }
        }

        static int P(float v, float s) { return (int)Math.Round(v * s); }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>Soft shadow: the card shape drawn small and scaled back up (a cheap blur), a little below the card.</summary>
        static void Shadow(Graphics g, Rectangle card, float radius, float s)
        {
            const int k = 6;
            int pad = P(16, s);
            int w = (card.Width + pad * 2) / k + 2, h = (card.Height + pad * 2) / k + 2;
            using (var small = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var sg = Graphics.FromImage(small))
                {
                    sg.SmoothingMode = SmoothingMode.AntiAlias;
                    sg.Clear(Color.Transparent);
                    var r = new RectangleF((float)pad / k + 0.5f, (float)pad / k + 0.5f, (float)card.Width / k, (float)card.Height / k);
                    using (var p = Round(r, radius / k))
                    using (var b = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) sg.FillPath(b, p);
                }
                var old = g.InterpolationMode;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(small, new Rectangle(card.X - pad, card.Y - pad + P(6, s), w * k, h * k), 0, 0, w, h, GraphicsUnit.Pixel);
                g.InterpolationMode = old;
            }
        }

        /// <summary>Bridge's own mark: the app icon itself (its nearest frame), drawn at the header's size.</summary>
        static void Brand(Graphics g, RectangleF r, float s)
        {
            int px = (int)Math.Round(r.Width);
            Bitmap icon;
            lock (icons) if (!icons.TryGetValue(px, out icon)) icons[px] = icon = Theme.IconBitmap(px);
            if (icon == null) return;
            var old = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(icon, r);
            g.InterpolationMode = old;
        }
        static readonly Dictionary<int, Bitmap> icons = new Dictionary<int, Bitmap>();

        /// <summary>Two screens, the front one with a cursor: the app icon's motif as a white line drawing.</summary>
        static void ScreensGlyph(Graphics g, Pen pen, RectangleF r, Color fill, bool cut)
        {
            float x = r.X, y = r.Y, w = r.Width;
            var back = new RectangleF(x + w * 0.34f, y + w * 0.10f, w * 0.62f, w * 0.44f);
            var front = new RectangleF(x + w * 0.04f, y + w * 0.40f, w * 0.62f, w * 0.44f);
            using (var p = Round(back, w * 0.08f)) g.DrawPath(pen, p);
            using (var p = Round(front, w * 0.08f))
            using (var f = new SolidBrush(fill)) { g.FillPath(f, p); g.DrawPath(pen, p); }
            var tip = new PointF(front.X + front.Width * 0.50f, front.Y + front.Height * 0.22f);
            var cursor = new[] { tip, new PointF(tip.X, tip.Y + w * 0.24f), new PointF(tip.X + w * 0.065f, tip.Y + w * 0.17f), new PointF(tip.X + w * 0.16f, tip.Y + w * 0.17f) };
            using (var wb = new SolidBrush(Color.White)) g.FillPolygon(wb, cursor);
            if (cut)
                using (var c = new Pen(Color.White, pen.Width) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    using (var under = new Pen(fill, pen.Width * 2.6f)) g.DrawLine(under, x + w * 0.10f, y + w * 0.06f, x + w * 0.90f, y + w * 0.94f);
                    g.DrawLine(c, x + w * 0.10f, y + w * 0.06f, x + w * 0.90f, y + w * 0.94f);
                }
        }

        /// <summary>Round badge in the kind's colour with a white line drawing.</summary>
        static void Badge(Graphics g, RectangleF r, NoteKind kind, float s)
        {
            var c = KindColor(kind);
            using (var br = new LinearGradientBrush(r, ControlPaint.Light(c, 0.18f), c, 90f)) g.FillEllipse(br, r);
            using (var ring = new Pen(Color.FromArgb(60, 255, 255, 255), Math.Max(1f, s))) g.DrawEllipse(ring, r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1);
            var i = RectangleF.Inflate(r, -r.Width * 0.22f, -r.Height * 0.22f);
            float w = i.Width;
            using (var pen = new Pen(Color.White, Math.Max(1.3f, r.Width * 0.065f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                switch (kind)
                {
                    case NoteKind.FileReceived:
                        g.DrawLine(pen, i.X + w * 0.5f, i.Y + w * 0.08f, i.X + w * 0.5f, i.Y + w * 0.62f);
                        g.DrawLines(pen, new[] { new PointF(i.X + w * 0.27f, i.Y + w * 0.40f), new PointF(i.X + w * 0.5f, i.Y + w * 0.63f), new PointF(i.X + w * 0.73f, i.Y + w * 0.40f) });
                        g.DrawLines(pen, new[] { new PointF(i.X + w * 0.08f, i.Y + w * 0.66f), new PointF(i.X + w * 0.08f, i.Y + w * 0.90f), new PointF(i.X + w * 0.92f, i.Y + w * 0.90f), new PointF(i.X + w * 0.92f, i.Y + w * 0.66f) });
                        break;
                    case NoteKind.Clipboard:
                        using (var p = Round(new RectangleF(i.X + w * 0.16f, i.Y + w * 0.12f, w * 0.68f, w * 0.82f), w * 0.1f)) g.DrawPath(pen, p);
                        using (var p = Round(new RectangleF(i.X + w * 0.34f, i.Y + w * 0.02f, w * 0.32f, w * 0.2f), w * 0.06f))
                        using (var fill = new SolidBrush(c)) { g.FillPath(fill, p); g.DrawPath(pen, p); }
                        g.DrawLine(pen, i.X + w * 0.32f, i.Y + w * 0.48f, i.X + w * 0.68f, i.Y + w * 0.48f);
                        g.DrawLine(pen, i.X + w * 0.32f, i.Y + w * 0.68f, i.X + w * 0.58f, i.Y + w * 0.68f);
                        break;
                    case NoteKind.HostEnded:
                        using (var p = Round(new RectangleF(i.X + w * 0.04f, i.Y + w * 0.12f, w * 0.92f, w * 0.6f), w * 0.07f)) g.DrawPath(pen, p);
                        g.DrawLine(pen, i.X + w * 0.5f, i.Y + w * 0.72f, i.X + w * 0.5f, i.Y + w * 0.88f);
                        g.DrawLine(pen, i.X + w * 0.3f, i.Y + w * 0.9f, i.X + w * 0.7f, i.Y + w * 0.9f);
                        break;
                    case NoteKind.Warning:
                        g.DrawLine(pen, i.X + w * 0.5f, i.Y + w * 0.12f, i.X + w * 0.5f, i.Y + w * 0.6f);
                        using (var dot = new SolidBrush(Color.White)) g.FillEllipse(dot, i.X + w * 0.5f - pen.Width * 0.8f, i.Y + w * 0.8f - pen.Width * 0.8f, pen.Width * 1.6f, pen.Width * 1.6f);
                        break;
                    case NoteKind.Dropped:
                        // the bridge with its middle broken out
                        g.DrawArc(pen, i.X + w * 0.1f, i.Y + w * 0.22f, w * 0.8f, w * 0.7f, 200, 50);
                        g.DrawArc(pen, i.X + w * 0.1f, i.Y + w * 0.22f, w * 0.8f, w * 0.7f, 290, 50);
                        g.DrawLine(pen, i.X + w * 0.04f, i.Y + w * 0.68f, i.X + w * 0.38f, i.Y + w * 0.68f);
                        g.DrawLine(pen, i.X + w * 0.62f, i.Y + w * 0.68f, i.X + w * 0.96f, i.Y + w * 0.68f);
                        g.DrawLine(pen, i.X + w * 0.5f, i.Y + w * 0.5f, i.X + w * 0.44f, i.Y + w * 0.62f);
                        g.DrawLine(pen, i.X + w * 0.44f, i.Y + w * 0.62f, i.X + w * 0.56f, i.Y + w * 0.74f);
                        break;
                    case NoteKind.Update:
                        // arrow up out of a tray: a new version to install
                        g.DrawLine(pen, i.X + w * 0.5f, i.Y + w * 0.62f, i.X + w * 0.5f, i.Y + w * 0.08f);
                        g.DrawLines(pen, new[] { new PointF(i.X + w * 0.27f, i.Y + w * 0.31f), new PointF(i.X + w * 0.5f, i.Y + w * 0.08f), new PointF(i.X + w * 0.73f, i.Y + w * 0.31f) });
                        g.DrawLines(pen, new[] { new PointF(i.X + w * 0.08f, i.Y + w * 0.66f), new PointF(i.X + w * 0.08f, i.Y + w * 0.90f), new PointF(i.X + w * 0.92f, i.Y + w * 0.90f), new PointF(i.X + w * 0.92f, i.Y + w * 0.66f) });
                        break;
                    default:
                        ScreensGlyph(g, pen, new RectangleF(i.X - w * 0.04f, i.Y - w * 0.02f, w * 1.08f, w * 1.08f), ControlPaint.Light(c, 0.08f), kind == NoteKind.Disconnected);
                        break;
                }
            }
        }
    }

    /// <summary>
    /// The notification window: a layered window (per-pixel alpha) that never takes focus, sits bottom-right above the
    /// taskbar on the active monitor, stacks with the others, slides and fades in and out, pauses while hovered.
    /// </summary>
    public sealed class NoteWindow : Form
    {
        static readonly List<NoteWindow> shown = new List<NoteWindow>();
        public static int OpenCount { get { return shown.Count; } }
        public static IEnumerable<NoteWindow> All { get { return shown.ToList(); } }

        public readonly Note Note;
        readonly float scale;
        readonly Screen screen;
        readonly Timer tick = new Timer { Interval = 15 };
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly bool animate;
        Bitmap canvas;
        IntPtr hbmp;
        NoteLayout lay;
        int hover = NoteArt.HoverNone, drawnHover = int.MinValue;
        double drawnFrac = -1;
        double life, enter, leave, last;
        bool leaving, closed;
        float y = float.NaN, targetY;

        NoteWindow(Note n)
        {
            Note = n;
            scale = Theme.Scale;
            animate = Notifier.Animate;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Text = "Bridge";
            life = n.Seconds * 1000;
            screen = ActiveScreen();
            Redraw();
            tick.Tick += delegate { Step(); };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEACTIVATE) { m.Result = (IntPtr)MA_NOACTIVATE; return; }   // a click never takes focus
            base.WndProc(ref m);
        }

        public static NoteWindow Open(Note n)
        {
            while (shown.Count >= 4) shown[0].Dismiss();
            var w = new NoteWindow(n);
            shown.Add(w);
            Restack();
            w.y = w.targetY + (n.Subtle ? Theme.P(10) : 0);
            w.CreateHandle();
            w.Push(0);
            w.Show();   // SW_SHOWNOACTIVATE
            w.tick.Start();
            w.Step();
            return w;
        }

        public static void DismissAll() { foreach (var w in shown.ToList()) w.Dismiss(true); }

        public void Dismiss(bool fast = false)
        {
            if (leaving) return;
            leaving = true;
            if (fast || !animate) leave = 1;
            shown.Remove(this);
            Restack();
        }

        static Screen ActiveScreen()
        {
            try
            {
                var fg = GetForegroundWindow();
                if (fg != IntPtr.Zero) return Screen.FromHandle(fg);
            }
            catch { }
            return Screen.FromPoint(Cursor.Position);
        }

        /// <summary>Newest at the bottom; the older ones move up above it.</summary>
        static void Restack()
        {
            var groups = shown.GroupBy(w => w.screen.DeviceName);
            foreach (var grp in groups)
            {
                var list = grp.ToList();
                float bottom = grp.First().screen.WorkingArea.Bottom - Theme.P(10);
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    var w = list[i];
                    w.targetY = bottom - w.lay.Card.Bottom;
                    bottom -= w.lay.Card.Height + Theme.P(10);
                }
            }
        }

        int BaseX { get { return Notifier.Offscreen ? -30000 : screen.WorkingArea.Right - Theme.P(10) - lay.Card.Right; } }

        void Redraw()
        {
            double frac = Note.Subtle ? 0 : life / (Note.Seconds * 1000);
            var bmp = NoteArt.Render(Note, scale, hover, frac, out lay);
            if (canvas != null) canvas.Dispose();
            canvas = bmp;
            if (hbmp != IntPtr.Zero) DeleteObject(hbmp);
            hbmp = canvas.GetHbitmap(Color.FromArgb(0));
            drawnHover = hover; drawnFrac = frac;
        }

        void Step()
        {
            if (closed) return;
            double now = clock.Elapsed.TotalMilliseconds, dt = Math.Min(100, now - last);
            last = now;
            if (enter < 1) enter = animate ? Math.Min(1, enter + dt / 260) : 1;
            else if (!leaving && hover == NoteArt.HoverNone) { life -= dt; if (life <= 0) Dismiss(); }
            if (leaving) { leave = Math.Min(1, leave + dt / 180); if (leave >= 1) { CloseNow(); return; } }

            if (float.IsNaN(y)) y = targetY;
            y = animate ? y + (targetY - y) * (float)Math.Min(1, dt / 70) : targetY;

            double frac = Note.Subtle ? 0 : life / (Note.Seconds * 1000);
            if (hover != drawnHover || Math.Abs(frac - drawnFrac) * lay.Card.Width >= 1) Redraw();

            double e = 1 - Math.Pow(1 - enter, 3);
            double alpha = e * (1 - leave);
            float slide = Note.Subtle ? 0 : (float)((1 - e) * Theme.P(34) + leave * Theme.P(16));
            float rise = Note.Subtle ? (float)((1 - e) * Theme.P(8)) : 0;
            Push((byte)Math.Round(255 * Math.Max(0, Math.Min(1, alpha))), BaseX + (int)slide, (int)Math.Round(y + rise));
        }

        int curX, curY;
        void Push(byte alpha) { Push(alpha, BaseX + Theme.P(34), (int)targetY); }

        void Push(byte alpha, int x, int yy)
        {
            curX = x; curY = yy;
            IntPtr screenDc = GetDC(IntPtr.Zero), memDc = CreateCompatibleDC(screenDc), old = SelectObject(memDc, hbmp);
            try
            {
                var size = new SIZE { cx = canvas.Width, cy = canvas.Height };
                var src = new POINT();
                var dst = new POINT { x = x, y = yy };
                var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = alpha, AlphaFormat = 1 };
                UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2 /*ULW_ALPHA*/);
            }
            finally
            {
                SelectObject(memDc, old);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        void CloseNow()
        {
            if (closed) return;
            closed = true;
            tick.Stop();
            shown.Remove(this);
            Restack();
            Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { tick.Dispose(); if (canvas != null) canvas.Dispose(); }
            if (hbmp != IntPtr.Zero) { DeleteObject(hbmp); hbmp = IntPtr.Zero; }
            base.Dispose(disposing);
        }

        int HitTest(Point p)
        {
            if (!lay.Card.Contains(p)) return NoteArt.HoverNone;
            if (!Note.Subtle && lay.Close.Contains(p)) return NoteArt.HoverClose;
            for (int i = 0; i < lay.Buttons.Count; i++) if (lay.Buttons[i].Contains(p)) return i;
            return NoteArt.HoverCard;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            hover = HitTest(e.Location);
            Cursor = hover >= 0 || hover == NoteArt.HoverClose || (hover == NoteArt.HoverCard && Note.Click != null) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hover = NoteArt.HoverNone;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (leaving) return;
            int h = HitTest(e.Location);
            if (h == NoteArt.HoverNone) return;
            if (e.Button == MouseButtons.Right || h == NoteArt.HoverClose) { Dismiss(); return; }
            Action run = h >= 0 ? Note.Buttons[h].Run : Note.Click;
            Dismiss();
            if (run != null) try { run(); } catch (Exception ex) { Log.Write("notification action: " + ex.Message); }
        }

        /// <summary>For the self-test: where the window is now (screen pixels).</summary>
        public Point ScreenPos { get { return new Point(curX, curY); } }

        /// <summary>For the self-test: the window's extended style.</summary>
        public int ExStyle { get { return GetWindowLong(Handle, -20); } }

        // ---- interop
        const int WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x8000000, WS_EX_TOPMOST = 0x8;
        public const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;

        [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int index);
    }
}

namespace Bridge
{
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
                if (System.IO.File.Exists(first) || System.IO.Directory.Exists(first)) Process.Start("explorer.exe", "/select,\"" + first + "\"");
                else Process.Start(folder);
            };
            if (names.Length == 1)
            {
                n.Title = Loc.F("note.recv.one", from);
                n.Text = names[0];
                Action open = delegate { Process.Start(System.IO.File.Exists(first) ? first : folder); };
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

        public static Note ReceiveFailed(string who)
        {
            return new Note { Kind = NoteKind.Warning, Important = true, Title = Loc.T("recv.fail.title"), Text = Loc.F("recv.fail.text", who), Seconds = 9 };
        }
    }
}
