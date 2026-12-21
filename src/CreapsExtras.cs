using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;
using Creaps.Updates;

namespace Bridge
{
    /// <summary>
    /// Bridge's side of the shared Creaps links (CreapsLinks.cs is the shared, unchanged part): open or install Creaps Hub,
    /// the feedback mail, and the "Buy me a coffee" button (hidden until CreapsLinks.CoffeeEnabled is switched on).
    /// Used by the Settings footer and the tray menu.
    /// </summary>
    public static class CreapsExtras
    {
        static volatile bool hubBusy;

        /// <summary>A Hub download is running (from Settings or the tray).</summary>
        public static bool HubBusy { get { return hubBusy; } }

        public static string UserAgent { get { return "Creaps-Bridge/" + Sys.Version; } }

        /// <summary>Screenshots only: show the coffee button although it is switched off.</summary>
        public static bool ShowCoffeeAnyway;

        public static bool CoffeeVisible { get { return CreapsLinks.CoffeeEnabled || ShowCoffeeAnyway; } }

        /// <summary>"Open Creaps Hub", "Install Creaps Hub" or "Installing Creaps Hub...", for a link or a menu item.</summary>
        public static string HubText()
        {
            if (hubBusy) return Loc.F("creaps.hub.installing", "").TrimEnd();
            if (Sys.Offline) return Loc.T("creaps.hub.install");   // screenshots: the same picture on every PC
            return CreapsLinks.HubInstalled ? Loc.T("creaps.hub.open") : Loc.T("creaps.hub.install");
        }

        /// <summary>
        /// Opens Creaps Hub, or downloads and installs it in the background (the Hub starts itself when ready).
        /// progress: short status text while it downloads (may be null). done: null = fine, else a calm, translated message.
        /// Both run on ui's thread. Nothing happens while a download is already running.
        /// </summary>
        public static void HubClicked(Control ui, Action<string> progress, Action<string> done)
        {
            if (hubBusy) return;
            if (Sys.Offline) { if (done != null) done(null); return; }
            if (CreapsLinks.HubInstalled)
            {
                bool ok = CreapsLinks.OpenHub();
                if (!ok) Log.Write("creaps hub: could not start " + CreapsLinks.FindHub());
                if (done != null) done(ok ? null : Loc.T("creaps.hub.openfail"));
                return;
            }
            hubBusy = true;
            Log.Write("creaps hub: installing");
            if (progress != null) progress(HubText());
            int lastPct = -1;
            Action<long, long> onBytes = (got, total) =>
            {
                if (progress == null || total <= 0) return;
                int pct = (int)Math.Min(100, got * 100 / total);
                if (pct == lastPct) return;
                lastPct = pct;
                Theme.Ui(ui, () => progress(Loc.F("creaps.hub.installing", pct + "%")));
            };
            Task.Factory.StartNew(() => CreapsLinks.InstallHub(UserAgent, onBytes, null)).ContinueWith(t =>
            {
                string reason = t.Exception != null ? t.Exception.GetBaseException().Message : t.Result;
                hubBusy = false;
                Log.Write(reason == null ? "creaps hub: installed and started" : "creaps hub install failed: " + reason);
                Theme.Ui(ui, () =>
                {
                    if (progress != null) progress("");
                    if (done != null) done(reason == null ? null : Loc.T("creaps.hub.failed"));
                });
            });
        }

        /// <summary>A ready feedback mail to Creaps: the mail app if there is one, else Gmail in the browser.</summary>
        public static void SendFeedback()
        {
            if (Sys.Offline) return;
            bool tr = Loc.Lang == "tr";
            bool ok = CreapsLinks.HasMailApp() && CreapsLinks.OpenUrl(CreapsLinks.FeedbackMailto("Bridge", Sys.Version, tr));
            if (!ok) ok = CreapsLinks.OpenUrl(CreapsLinks.FeedbackGmailUrl("Bridge", Sys.Version, tr));
            if (!ok) Log.Write("feedback: nothing could open the mail draft");
        }

        public static void OpenCoffee()
        {
            if (Sys.Offline || string.IsNullOrEmpty(CreapsLinks.CoffeeUrl)) return;
            if (!CreapsLinks.OpenUrl(CreapsLinks.CoffeeUrl)) Log.Write("coffee: the link could not be opened");
        }
    }

    /// <summary>
    /// "Buy me a coffee": a small warm pill with a drawn cup (steam, handle, saucer) and the text, a little brighter under
    /// the mouse. Drawn by hand so it looks the same on every PC (no emoji font needed).
    /// </summary>
    public class CoffeeButton : Control
    {
        static readonly Color Warm = Color.FromArgb(255, 184, 92);
        static readonly Color WarmText = Color.FromArgb(255, 211, 150);
        bool hot;

        public CoffeeButton(string text)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Text = text;
            AccessibleName = text;
            AccessibleRole = AccessibleRole.PushButton;
            Font = Theme.F(8.5f, FontStyle.Bold);
            Cursor = Cursors.Hand;
            BackColor = Theme.Bg;
            var size = TextRenderer.MeasureText(text, Font);
            Size = new Size(Theme.P(10) + Theme.P(14) + Theme.P(7) + size.Width + Theme.P(12), Theme.P(26));
            MouseEnter += delegate { hot = true; Invalidate(); };
            MouseLeave += delegate { hot = false; Invalidate(); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var pill = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = NoteArt.Round(pill, pill.Height / 2f))
            {
                using (var fill = new SolidBrush(Color.FromArgb(hot ? 56 : 30, Warm))) g.FillPath(fill, path);
                using (var pen = new Pen(Color.FromArgb(hot ? 220 : 130, Warm), Math.Max(1f, Theme.Scale))) g.DrawPath(pen, path);
            }
            float s = Theme.P(14), x = Theme.P(10), y = (Height - s) / 2f;
            Cup(g, x, y, s, hot ? WarmText : Warm);
            var textRect = new Rectangle((int)(x + s + Theme.P(7)), 0, Width - (int)(x + s + Theme.P(7)), Height);
            TextRenderer.DrawText(g, Text, Font, textRect, hot ? Color.White : WarmText, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
        }

        /// <summary>A coffee cup in an s x s box: two steam curls, a filled cup with a handle, a saucer.</summary>
        static void Cup(Graphics g, float x, float y, float s, Color c)
        {
            float w = Math.Max(1.2f, s * 0.1f);
            using (var pen = new Pen(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var steam = new Pen(Color.FromArgb(190, c), w * 0.85f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var fill = new SolidBrush(c))
            {
                foreach (var cx in new[] { x + s * 0.24f, x + s * 0.48f })
                    g.DrawBezier(steam, cx, y + s * 0.30f, cx - s * 0.09f, y + s * 0.21f, cx + s * 0.09f, y + s * 0.12f, cx, y + s * 0.02f);
                using (var body = new GraphicsPath())
                {
                    float top = y + s * 0.40f, bottom = y + s * 0.86f, l = x + s * 0.02f, r = x + s * 0.70f, rad = s * 0.16f;
                    body.AddLine(l, top, r, top);
                    body.AddLine(r, top, r, bottom - rad);
                    body.AddArc(r - rad * 2, bottom - rad * 2, rad * 2, rad * 2, 0, 90);
                    body.AddArc(l, bottom - rad * 2, rad * 2, rad * 2, 90, 90);
                    body.CloseFigure();
                    g.FillPath(fill, body);
                }
                g.DrawArc(pen, x + s * 0.56f, y + s * 0.47f, s * 0.30f, s * 0.26f, -90, 180);
                g.DrawLine(pen, x - s * 0.04f, y + s * 0.97f, x + s * 0.78f, y + s * 0.97f);
            }
        }
    }
}
