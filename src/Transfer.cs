using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace Bridge
{
    /// <summary>Small box in the bottom-right corner while files go out: name, bar, speed, time left. Doesn't take focus from the stream.</summary>
    public class TransferForm : Form
    {
        readonly Label title, file, info;
        readonly Panel bar;
        float frac;
        readonly Stopwatch clock = Stopwatch.StartNew();
        long lastShown = -1000;
        public event Action Cancelled;

        protected override bool ShowWithoutActivation { get { return true; } }

        public TransferForm(string target)
        {
            Theme.Style(this, "Bridge", 340, 104);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Theme.Card;
            StartPosition = FormStartPosition.Manual;
            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - Theme.P(16), wa.Bottom - Height - Theme.P(16));

            title = Theme.Lbl(Loc.F("files.sending", target), 9.5f, Theme.Text, FontStyle.Bold);
            title.Location = new Point(Theme.P(14), Theme.P(10));
            file = Theme.Lbl("", 9, Theme.Muted);
            file.AutoSize = false; file.AutoEllipsis = true;
            file.SetBounds(Theme.P(14), Theme.P(34), Theme.P(312), Theme.P(18));
            bar = new Panel { BackColor = Theme.Input };
            bar.SetBounds(Theme.P(14), Theme.P(58), Theme.P(312), Theme.P(6));
            bar.Paint += (o, e) =>
            {
                using (var b = new SolidBrush(Theme.Accent))
                    e.Graphics.FillRectangle(b, 0, 0, (int)(bar.Width * Math.Max(0, Math.Min(1, frac))), bar.Height);
            };
            info = Theme.Lbl("", 8.5f, Theme.Muted);
            info.Location = new Point(Theme.P(14), Theme.P(74));
            var close = new Label { Text = "✕", ForeColor = Theme.Muted, Font = Theme.F(10), AutoSize = true, Cursor = Cursors.Hand };
            close.Location = new Point(Theme.P(316), Theme.P(8));
            close.Click += delegate { if (Cancelled != null) Cancelled(); Close(); };
            Controls.AddRange(new Control[] { title, file, bar, info, close });
        }

        static string Fmt(long b)
        {
            if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.0", Loc.Culture) + " GB";
            if (b >= 1L << 20) return (b / (double)(1L << 20)).ToString("0.0", Loc.Culture) + " MB";
            return Math.Max(1, b / 1024) + " KB";
        }

        /// <summary>Thread-safe; repaints at most 6 times a second.</summary>
        public void Report(string name, long done, long total)
        {
            var now = clock.ElapsedMilliseconds;
            if (total > 0 && done < total && now - lastShown < 160) return;
            lastShown = now;
            Theme.Ui(this, () =>
            {
                file.Text = name;
                if (total <= 0) { info.Text = ""; return; }
                frac = (float)done / total;
                bar.Invalidate();
                double secs = clock.Elapsed.TotalSeconds;
                double rate = secs > 0.5 ? done / secs : 0;
                var left = rate > 0 ? TimeSpan.FromSeconds((total - done) / rate) : TimeSpan.Zero;
                info.Text = Fmt(done) + " / " + Fmt(total) +
                    (rate > 0 ? "   ·   " + Loc.F("files.rate", Fmt((long)rate)) + "   ·   " +
                        (left.TotalMinutes >= 1 ? Loc.F("files.left.min", (int)left.TotalMinutes, left.Seconds) : Loc.F("files.left.sec", left.Seconds)) : "");
            });
        }


        /// <summary>null = done, "" = cancelled, else the error to show.</summary>
        public void Finish(string error)
        {
            Theme.Ui(this, () =>
            {
                if (error == "") { Close(); return; }
                if (error == null)
                {
                    frac = 1; bar.Invalidate();
                    title.Text = "✓ " + Loc.T("files.sent");
                    title.ForeColor = Theme.Green;
                    info.Text = Loc.F("files.sent.info", clock.Elapsed.TotalSeconds.ToString("0.0", Loc.Culture));
                    var t = new System.Windows.Forms.Timer { Interval = 4000 };
                    t.Tick += delegate { t.Stop(); t.Dispose(); Close(); };
                    t.Start();
                }
                else
                {
                    title.Text = Loc.T("files.failed");
                    title.ForeColor = Theme.Red;
                    file.Text = error.Replace("\n\n", "  ").Replace("\n", " ");
                    info.Text = "";
                }
            });
        }
    }
}
