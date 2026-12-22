// JumpShip UI: choose old PC or new PC, pair with a code, tick what comes along, watch it board.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("JumpShip")]
[assembly: AssemblyProduct("JumpShip")]
[assembly: AssemblyDescription("Moves your apps and settings to a new PC over Wi-Fi")]
[assembly: AssemblyCompany("Se.To. aka Succuby")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace JumpShip
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--deckhand") { try { Deckhand.Serve(args[1]); } catch { } return; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Theme.S = g.DpiX / 96f;
            Application.Run(new MainForm());
        }
    }

    static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(6, 13, 27), Panel = Color.FromArgb(12, 23, 43), Panel2 = Color.FromArgb(18, 33, 60),
            Line = Color.FromArgb(32, 54, 90), Cyan = Color.FromArgb(0, 229, 255), Amber = Color.FromArgb(255, 181, 71), Red = Color.FromArgb(255, 110, 120),
            Good = Color.FromArgb(80, 220, 140), Text = Color.FromArgb(232, 226, 208), Muted = Color.FromArgb(143, 163, 191);
        public static float S = 1f;
        public static int D(float v) { return (int)Math.Round(v * S); }
        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        public static Font F(float pt, string family = "Segoe UI")
        {
            Font f; string k = family + pt; if (!fonts.TryGetValue(k, out f)) fonts[k] = f = new Font(family, pt); return f;
        }
        public static Font Semi(float pt) { return F(pt, "Segoe UI Semibold"); }
        public static void Hq(Graphics g) { g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit; }
        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath(); float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }
        public static void Fill(Graphics g, RectangleF r, float rad, Color fill, Color line)
        {
            using (var p = Round(r, rad)) using (var b = new SolidBrush(fill)) using (var pen = new Pen(line, 1.2f * S)) { g.FillPath(b, p); g.DrawPath(pen, p); }
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string a, string b);
        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint f);
        public static void DarkTitle(IntPtr h) { try { int v = 1; DwmSetWindowAttribute(h, 20, ref v, 4); } catch { } }
        public static void DarkBars(IntPtr h) { try { SetWindowTheme(h, "DarkMode_Explorer", null); } catch { } }
        /// <summary>Keeps the PC from falling asleep halfway. Call from the UI thread.</summary>
        public static void Awake(bool on) { SetThreadExecutionState(on ? 0x80000001u : 0x80000000u); }

        /// <summary>Opens web pages and Steam installs only; the link may come from the other PC.</summary>
        public static void Open(string url)
        {
            Uri u; if (url == null) return;
            bool web = Uri.TryCreate(url, UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https");
            if (!web && !Regex.IsMatch(url, @"^steam://install/\d+\z") && url != MainForm.StoreWinget) return;
            try { Process.Start(new ProcessStartInfo(web ? u.AbsoluteUri : url) { UseShellExecute = true }); } catch { }
        }
    }

    // ---------------------------------------------------------------- controls
    class Pill : Control
    {
        bool hover; public bool Quiet;
        public Pill() { DoubleBuffered = true; Cursor = Cursors.Hand; SetStyle(ControlStyles.Selectable, true); TabStop = true; Font = Theme.Semi(11f); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) OnClick(EventArgs.Empty); base.OnKeyDown(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Hq(g); g.Clear(Parent.BackColor);
            Color fill = !Enabled ? Theme.Panel2 : Quiet ? (hover ? Theme.Panel2 : Theme.Panel) : hover ? Color.FromArgb(110, 242, 255) : Theme.Cyan;
            Theme.Fill(g, new RectangleF(1, 1, Width - 3, Height - 3), Height / 2f, fill, Focused && Enabled ? Theme.Text : Quiet || !Enabled ? Theme.Line : fill);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, !Enabled ? Theme.Muted : Quiet ? Theme.Text : Theme.Bg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    class BigChoice : Control
    {
        bool hover; public string Title, Sub; public bool Leaving;
        public BigChoice() { DoubleBuffered = true; Cursor = Cursors.Hand; ResizeRedraw = true; SetStyle(ControlStyles.Selectable, true); TabStop = true; }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) OnClick(EventArgs.Empty); base.OnKeyDown(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Hq(g); g.Clear(Parent.BackColor); int D = Theme.D(1);
            Theme.Fill(g, new RectangleF(1, 1, Width - 3, Height - 3), Theme.D(14), hover ? Theme.Panel2 : Theme.Panel, hover || Focused ? Theme.Cyan : Theme.Line);
            // a small ship: the old one heels over, the new one stands straight under full sail
            var st = g.Save(); g.TranslateTransform(Width / 2f, Theme.D(92)); g.ScaleTransform(Theme.S, Theme.S); if (Leaving) g.RotateTransform(-9);
            using (var hull = new SolidBrush(Leaving ? Color.FromArgb(112, 80, 52) : Color.FromArgb(196, 150, 96))) g.FillPolygon(hull, new[] { P(-52, 8), P(52, 8), P(36, 34), P(-38, 34) });
            using (var mast = new Pen(Theme.Text, 3)) g.DrawLine(mast, 0, 8, 0, -58);
            using (var sail = new SolidBrush(Leaving ? Theme.Muted : Theme.Text)) { g.FillPolygon(sail, new[] { P(5, -54), P(5, -4), P(40, -4) }); if (!Leaving) g.FillPolygon(sail, new[] { P(-5, -46), P(-5, -4), P(-34, -4) }); }
            g.Restore(st);
            using (var sea = new Pen(Theme.Cyan, 2 * Theme.S))
                for (int x = Width / 2 - Theme.D(90); x < Width / 2 + Theme.D(84); x += Theme.D(20)) g.DrawArc(sea, x, Theme.D(120), Theme.D(20), Theme.D(10), 0, 180);
            var c = TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak;
            TextRenderer.DrawText(g, Title, Theme.Semi(16f), new Rectangle(D * 14, Theme.D(146), Width - D * 28, Theme.D(34)), Theme.Text, c);
            TextRenderer.DrawText(g, Sub, Theme.F(10f), new Rectangle(D * 22, Theme.D(184), Width - D * 44, Height - Theme.D(190)), Theme.Muted, c);
        }
        static PointF P(float x, float y) { return new PointF(x, y); }
    }

    class Row
    {
        public Item It; public Verdict V = new Verdict(); public bool Checked, Aboard; public string Status; public Color StatusColor = Theme.Muted;
        public bool Tickable { get { return It.Kind != "manual" && !V.Blocked && !Aboard; } }
    }

    /// <summary>The scrolling pick list.</summary>
    class CrewList : ScrollableControl
    {
        List<Row> rows = new List<Row>(); int hot = -1, cur = -1; public bool Locked; public string Empty = ""; public event Action<Row> Toggled;
        static int H { get { return Theme.D(52); } }
        public CrewList() { DoubleBuffered = true; ResizeRedraw = true; AutoScroll = true; BackColor = Theme.Panel; SetStyle(ControlStyles.Selectable, true); TabStop = true; }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkBars(Handle); }
        public List<Row> Rows { get { return rows; } }
        public void Show(List<Row> r) { rows = r; hot = cur = -1; AutoScrollPosition = Point.Empty; AutoScrollMinSize = new Size(0, r.Count * H); Invalidate(); }
        int At(int y) { int i = (y - AutoScrollPosition.Y) / H; return i >= 0 && i < rows.Count ? i : -1; }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = At(e.Y); if (h == hot) return; hot = h; Invalidate();
            Cursor = h >= 0 && (rows[h].It.Kind == "manual" || (rows[h].Tickable && !Locked)) ? Cursors.Hand : Cursors.Default;
        }
        protected override void OnMouseLeave(EventArgs e) { hot = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); int i = At(e.Y); if (i >= 0 && e.Button == MouseButtons.Left) { cur = i; Act(i); } base.OnMouseDown(e); }
        protected override void OnScroll(ScrollEventArgs e) { base.OnScroll(e); Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Invalidate(); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (rows.Count == 0) return;
            if (e.KeyCode == Keys.Down) cur = Math.Min(rows.Count - 1, cur + 1);
            else if (e.KeyCode == Keys.Up) cur = Math.Max(0, cur - 1);
            else if (e.KeyCode == Keys.Space && cur >= 0) { Act(cur); return; }
            else { base.OnKeyDown(e); return; }
            int top = cur * H, view = -AutoScrollPosition.Y;
            if (top < view) AutoScrollPosition = new Point(0, top); else if (top + H > view + ClientSize.Height) AutoScrollPosition = new Point(0, top + H - ClientSize.Height);
            Invalidate();
        }
        void Act(int i)
        {
            var r = rows[i];
            if (r.It.Kind == "manual") { Theme.Open(MainForm.LinkFor(r.It)); return; }
            if (Locked || !r.Tickable) return;
            r.Checked = !r.Checked; if (Toggled != null) Toggled(r); Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Hq(g); g.Clear(BackColor); int w = ClientSize.Width, h = H, D8 = Theme.D(8);
            if (rows.Count == 0) { TextRenderer.DrawText(g, Empty, Theme.F(11f), ClientRectangle, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak); return; }
            int first = Math.Max(0, -AutoScrollPosition.Y / h), last = Math.Min(rows.Count - 1, (-AutoScrollPosition.Y + ClientSize.Height) / h);
            var one = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
            for (int i = first; i <= last; i++)
            {
                var r = rows[i]; int y = i * h + AutoScrollPosition.Y; bool manual = r.It.Kind == "manual";
                if (i == hot || (i == cur && Focused)) using (var b = new SolidBrush(Theme.Panel2)) g.FillRectangle(b, 0, y, w, h);
                using (var p = new Pen(Theme.Line)) g.DrawLine(p, D8 * 2, y + h - 1, w - D8 * 2, y + h - 1);
                var box = new RectangleF(D8 * 2, y + (h - Theme.D(20)) / 2f, Theme.D(20), Theme.D(20));
                if (!manual)
                {
                    Theme.Fill(g, box, Theme.D(5), r.Checked ? Theme.Cyan : Theme.Bg, r.Checked ? Theme.Cyan : r.Tickable ? Theme.Muted : Theme.Line);
                    if (r.Checked) using (var p = new Pen(Theme.Bg, 2.4f * Theme.S))
                        g.DrawLines(p, new[] { new PointF(box.X + box.Width * .24f, box.Y + box.Height * .52f), new PointF(box.X + box.Width * .43f, box.Y + box.Height * .72f), new PointF(box.X + box.Width * .78f, box.Y + box.Height * .3f) });
                }
                int x = manual ? D8 * 2 : D8 * 6, right = Theme.D(250), tw = Math.Max(40, w - x - right - D8 * 2);
                Color name = manual || r.Tickable ? Theme.Text : Theme.Muted;
                TextRenderer.DrawText(g, r.It.Name, Theme.Semi(10.5f), new Rectangle(x, y + Theme.D(5), tw, Theme.D(22)), name, one);
                TextRenderer.DrawText(g, Detail(r), Theme.F(8.5f), new Rectangle(x, y + Theme.D(27), tw, Theme.D(18)), Theme.Muted, one);
                string tag = r.Status; Color tc = r.StatusColor;
                if (tag == null && r.V.Why != null) { tag = r.V.Why; tc = r.V.Blocked ? Theme.Red : Theme.Amber; }
                else if (tag == null && r.Aboard) { tag = "Already here"; tc = Theme.Good; }
                else if (tag == null && manual) { tag = r.It.Link != null && r.It.Link.StartsWith("steam:") ? "Install with Steam \u203a" : "Get it yourself \u203a"; tc = Theme.Cyan; }
                if (tag != null) TextRenderer.DrawText(g, tag, Theme.F(9f), new Rectangle(w - right - D8 * 2, y, right, h), tc, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            }
        }
        static string Detail(Row r)
        {
            var p = new List<string>();
            if (r.It.Size > 0) p.Add(Util.Size(r.It.Size));
            if (!string.IsNullOrEmpty(r.It.Publisher) && r.It.Kind != "settings" && r.It.Kind != "cache") p.Add(r.It.Publisher);
            if (r.It.Kind == "app" && !string.IsNullOrEmpty(r.It.Version)) p.Add("old PC has " + r.It.Version);
            if (!string.IsNullOrEmpty(r.It.Note)) p.Add(r.It.Note);
            return string.Join("  \u00b7  ", p);
        }
    }

    // ---------------------------------------------------------------- the window
    class MainForm : Form
    {
        public const string StoreWinget = "ms-windows-store://pdp/?productid=9NBLGGH4NNS1";
        readonly Panel home = Page(), oldPage = Page(), pairPage = Page(), listPage = Page();
        readonly Bitmap logo;
        Panel current;

        // old PC
        OldShip ship; Label oldStatus, codeLabel, oldHint, oldLog; CheckBox shareLogins, shareWifi; Pill oldBack;
        // pairing on the new PC
        ComboBox ships; TextBox codeBox; Label pairStatus; Pill connect, lookAgain, pairBack; List<Ship> found = new List<Ship>();
        // pick list
        CrewList list; readonly List<Row> all = new List<Row>(); string tab = "app"; readonly Dictionary<string, Pill> tabs = new Dictionary<string, Pill>();
        TextBox search; Pill tickAll, tickNone, go, listBack; Label listTitle, listInfo; ProgressBarLite bar;
        NewShip source; volatile bool cancel, working;

        static Panel Page() { return new BufferedPanel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Visible = false }; }
        class BufferedPanel : Panel { public BufferedPanel() { DoubleBuffered = true; } }
        class ProgressBarLite : Control
        {
            float v; public float Value { get { return v; } set { v = value; Invalidate(); } }
            public ProgressBarLite() { DoubleBuffered = true; }
            protected override void OnPaint(PaintEventArgs e)
            {
                Theme.Hq(e.Graphics); e.Graphics.Clear(Parent.BackColor);
                Theme.Fill(e.Graphics, new RectangleF(1, 1, Width - 3, Height - 3), Height / 2f, Theme.Panel2, Theme.Line);
                if (v > 0) Theme.Fill(e.Graphics, new RectangleF(1, 1, Math.Max(Height, (Width - 3) * Math.Min(1, v)), Height - 3), Height / 2f, Theme.Cyan, Theme.Cyan);
            }
        }

        static int D(float v) { return Theme.D(v); }

        public MainForm()
        {
            Text = "JumpShip"; BackColor = Theme.Bg; ForeColor = Theme.Text; Font = Theme.F(10f); StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None; ClientSize = new Size(D(960), D(700)); MinimumSize = new Size(D(820), D(620));
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("jumpship.ico")) Icon = new Icon(s);
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("jumpship.png")) logo = new Bitmap(s);
            BuildHome(); BuildOld(); BuildPair(); BuildList();
            Controls.AddRange(new Control[] { home, oldPage, pairPage, listPage });
            Go(home);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitle(Handle); }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (working && e.CloseReason == CloseReason.UserClosing && MessageBox.Show(this, "Things are still coming aboard. Close anyway?", "JumpShip", MessageBoxButtons.YesNo) == DialogResult.No) { e.Cancel = true; return; }
            cancel = true; if (ship != null) { ship.Dispose(); Scanner.ClearWifi(); }
            base.OnFormClosing(e);
        }

        void Go(Panel p) { foreach (var x in new[] { home, oldPage, pairPage, listPage }) x.Visible = x == p; current = p; }
        void Ui(Action a) { try { if (!IsDisposed && IsHandleCreated) BeginInvoke(a); } catch { } }
        static void Work(ThreadStart a) { new Thread(a) { IsBackground = true }.Start(); }

        static Label L(Control parent, string text, Font f, Color c, ContentAlignment al = ContentAlignment.TopLeft)
        {
            var l = new Label { Text = text, Font = f, ForeColor = c, BackColor = parent.BackColor, TextAlign = al, AutoSize = false, UseMnemonic = false };
            parent.Controls.Add(l); return l;
        }
        static Pill B(Control parent, string text, bool quiet, Action click)
        {
            var b = new Pill { Text = text, Quiet = quiet }; b.Click += (s, e) => { if (b.Enabled) click(); }; parent.Controls.Add(b); return b;
        }
        static void Lay(Panel p, Action a) { p.Resize += (s, e) => a(); a(); }

        // ------------------------------------------------ home
        void BuildHome()
        {
            var pic = new PictureBox { Image = logo, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Bg }; home.Controls.Add(pic);
            var t = L(home, "JumpShip", Theme.Semi(28f), Theme.Text);
            var s = L(home, "Your apps jump ship from the old PC to the new one, over your own Wi-Fi.", Theme.F(11.5f), Theme.Muted);
            var a = new BigChoice { Leaving = true, Title = "This is the old PC", Sub = "Takes stock of your apps, settings, logins and caches, then shows a pairing code." };
            var b = new BigChoice { Title = "This is the new PC", Sub = "Type the code from the old PC, tick what you want, leave the rest behind." };
            a.Click += (x, e) => StartOld(); b.Click += (x, e) => StartPair(); home.Controls.Add(a); home.Controls.Add(b);
            var n = L(home, "Open JumpShip on both PCs, connected to the same Wi-Fi. Nothing goes through the internet except the app downloads.", Theme.F(9.5f), Theme.Muted, ContentAlignment.TopCenter);
            Lay(home, () =>
            {
                int w = home.Width, m = D(40), cw = (w - m * 2 - D(24)) / 2, ch = Math.Min(D(300), Math.Max(D(250), home.Height - D(290)));
                pic.SetBounds(m, D(34), D(96), D(96)); t.SetBounds(m + D(114), D(42), w - m * 2 - D(114), D(52)); s.SetBounds(m + D(117), D(98), w - m * 2 - D(117), D(30));
                a.SetBounds(m, D(170), cw, ch); b.SetBounds(m + cw + D(24), D(170), cw, ch); n.SetBounds(m, D(170) + ch + D(24), w - m * 2, D(44));
            });
        }

        // ------------------------------------------------ old PC
        void BuildOld()
        {
            oldBack = B(oldPage, "\u2039 Back", true, StopOld);
            var t = L(oldPage, "Old PC", Theme.Semi(20f), Theme.Text);
            oldStatus = L(oldPage, "", Theme.F(11f), Theme.Muted);
            codeLabel = L(oldPage, "", Theme.F(52f, "Consolas"), Theme.Cyan, ContentAlignment.MiddleCenter);
            oldHint = L(oldPage, "", Theme.F(11f), Theme.Text, ContentAlignment.TopCenter);
            shareLogins = Check(oldPage, "Offer logins (Firefox and Thunderbird profiles, SSH keys and the like)"); shareLogins.Checked = true;
            shareLogins.CheckedChanged += (s, e) => { if (ship != null) ship.ShareLogins = shareLogins.Checked; if (!shareLogins.Checked) shareWifi.Checked = false; shareWifi.Enabled = shareLogins.Checked; };
            shareWifi = Check(oldPage, "Offer saved Wi-Fi networks and passwords (Windows asks for admin)");
            shareWifi.CheckedChanged += (s, e) => Wifi();
            oldLog = L(oldPage, "", Theme.F(9.5f), Theme.Muted);
            Lay(oldPage, () =>
            {
                int w = oldPage.Width, m = D(40), cw = w - m * 2;
                oldBack.SetBounds(m, D(24), D(100), D(36)); t.SetBounds(m, D(76), cw, D(40)); oldStatus.SetBounds(m + D(2), D(120), cw, D(48));
                codeLabel.SetBounds(m, D(180), cw, D(110)); oldHint.SetBounds(m, D(296), cw, D(56));
                shareLogins.SetBounds(m, D(366), cw, D(30)); shareWifi.SetBounds(m, D(398), cw, D(30)); oldLog.SetBounds(m, D(446), cw, Math.Max(D(40), oldPage.Height - D(466)));
            });
        }

        static CheckBox Check(Control parent, string text)
        {
            var c = new CheckBox { Text = text, ForeColor = Theme.Text, BackColor = parent.BackColor, Font = Theme.F(10.5f), UseMnemonic = false, Visible = false }; parent.Controls.Add(c); return c;
        }

        int run;     // counts visits to the old PC page, so a scan that was left behind does not open the port later

        void StartOld()
        {
            Go(oldPage); int mine = ++run; var log = new List<string>();
            codeLabel.Text = ""; oldHint.Text = "This takes a minute or two. You can keep using the PC."; oldLog.Text = ""; shareLogins.Visible = shareWifi.Visible = false; oldStatus.Text = "Taking stock...";
            Work(() =>
            {
                Manifest m;
                try { m = Scanner.Scan(s => Ui(() => { if (mine == run) oldStatus.Text = s + "..."; })); }
                catch (Exception ex) { Ui(() => { if (mine == run) { oldStatus.Text = "The scan failed: " + ex.Message; oldHint.Text = ""; } }); return; }
                Ui(() =>
                {
                    if (mine != run) return;
                    var s = new OldShip(m) { ShareLogins = shareLogins.Checked };
                    s.CodeChanged += () => Ui(ShowCode);
                    s.Log += line => Ui(() => { log.Insert(0, DateTime.Now.ToString("HH:mm") + "  " + line); if (log.Count > 12) log.RemoveAt(12); oldLog.Text = string.Join("\n", log); });
                    try { s.Start(); }
                    catch (Exception ex) { oldStatus.Text = "Could not open the gangway: " + ex.Message + " Is JumpShip already running?"; oldHint.Text = ""; return; }
                    ship = s; Theme.Awake(true); ShowCode();
                    Func<string, int> n = k => m.Items.Count(i => i.Kind == k);
                    oldStatus.Text = n("app") + " apps can be installed for you, " + n("manual") + " need doing by hand, " + n("settings") + " settings folders, " + n("login") + " logins, " + n("cache") + " caches."
                        + (m.NoWinget ? "\nWindows Package Manager is missing here, so apps are listed for doing by hand." : "");
                    oldHint.Text = "Type this code into JumpShip on the new PC and keep this window open.\nThis PC is " + Environment.MachineName + " at " + Finder.MyAddress() + ".";
                    shareLogins.Visible = shareWifi.Visible = true;
                });
            });
        }

        void ShowCode() { if (ship != null) codeLabel.Text = ship.Code.Substring(0, 4) + "-" + ship.Code.Substring(4); }

        void Wifi()
        {
            if (ship == null) return;
            if (!shareWifi.Checked) { ship.Withdraw("login|W|wifi"); Scanner.ClearWifi(); return; }
            var s = ship; shareWifi.Enabled = false;
            Work(() =>
            {
                Item it = null; try { it = Scanner.ExportWifi(); } catch { }
                Ui(() =>
                {
                    shareWifi.Enabled = shareLogins.Checked;
                    if (it != null && ship == s && shareWifi.Checked) s.Offer(it); else { Scanner.ClearWifi(); shareWifi.Checked = false; }
                });
            });
        }

        void StopOld()
        {
            run++; var s = ship; ship = null; if (s != null) s.Dispose();
            shareWifi.Checked = false; Scanner.ClearWifi(); Theme.Awake(false); Go(home);
        }

        // ------------------------------------------------ pairing
        void BuildPair()
        {
            pairBack = B(pairPage, "\u2039 Back", true, () => Go(home));
            var t = L(pairPage, "New PC", Theme.Semi(20f), Theme.Text);
            var a = L(pairPage, "Old PC (found on your Wi-Fi, or type its address)", Theme.F(10.5f), Theme.Muted);
            ships = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, FlatStyle = FlatStyle.Flat, BackColor = Theme.Panel, ForeColor = Theme.Text, Font = Theme.F(13f) }; pairPage.Controls.Add(ships);
            lookAgain = B(pairPage, "Look again", true, Look);
            var c = L(pairPage, "Code shown on the old PC", Theme.F(10.5f), Theme.Muted);
            codeBox = new TextBox { BackColor = Theme.Panel, ForeColor = Theme.Cyan, BorderStyle = BorderStyle.FixedSingle, Font = Theme.F(28f, "Consolas"), CharacterCasing = CharacterCasing.Upper, MaxLength = 9, TextAlign = HorizontalAlignment.Center };
            codeBox.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; if (connect.Enabled) Connect(); } }; pairPage.Controls.Add(codeBox);
            connect = B(pairPage, "Come alongside", false, Connect);
            pairStatus = L(pairPage, "", Theme.F(10.5f), Theme.Amber);
            Lay(pairPage, () =>
            {
                int m = D(40), cw = Math.Min(D(560), pairPage.Width - m * 2);
                pairBack.SetBounds(m, D(24), D(100), D(36)); t.SetBounds(m, D(76), cw, D(40));
                a.SetBounds(m, D(138), cw, D(24)); ships.SetBounds(m, D(166), cw - D(142), D(36)); lookAgain.SetBounds(m + cw - D(130), D(164), D(130), D(38));
                c.SetBounds(m, D(228), cw, D(24)); codeBox.SetBounds(m, D(256), cw, D(60)); connect.SetBounds(m, D(338), cw, D(52)); pairStatus.SetBounds(m, D(406), cw, D(120));
            });
        }

        void StartPair() { Go(pairPage); pairStatus.Text = ""; codeBox.Text = ""; Look(); codeBox.Focus(); }

        void Look()
        {
            lookAgain.Enabled = false; lookAgain.Text = "Looking...";
            Work(() =>
            {
                List<Ship> f; try { f = Finder.Look(2500); } catch { f = new List<Ship>(); }
                Ui(() =>
                {
                    lookAgain.Enabled = true; lookAgain.Text = "Look again"; found = f; string typed = ships.Text; ships.Items.Clear();
                    foreach (var s in f) ships.Items.Add(s.Name + "  (" + s.Address + ")");
                    if (f.Count > 0) { ships.SelectedIndex = 0; pairStatus.Text = ""; }
                    else { ships.Text = typed; pairStatus.Text = "No old PC in sight yet. It shows up once its code is on screen. You can also type the address shown there."; }
                });
            });
        }

        void Connect()
        {
            string code = Channel.Clean(codeBox.Text), host = ships.Text.Trim();
            var pick = found.FirstOrDefault(s => host == s.Name + "  (" + s.Address + ")"); if (pick != null) host = pick.Address;
            if (host.Length == 0) { pairStatus.Text = "Pick the old PC or type its address first."; return; }
            if (code.Length != 8) { pairStatus.Text = "The code has 8 letters and numbers."; return; }
            connect.Enabled = pairBack.Enabled = false; pairStatus.Text = "Coming alongside...";
            Work(() =>
            {
                try
                {
                    var src = new NewShip(host, code); var m = src.Fetch();
                    Ui(() => pairStatus.Text = "Paired with " + m.Pc + ". Checking what fits this PC and what is already here...");
                    var hw = Hardware.Detect(); var mine = Winget.Available() ? Winget.Installed() : new List<Item>();
                    var ids = new HashSet<string>(mine.Select(i => i.PackageId), StringComparer.OrdinalIgnoreCase);
                    var names = new HashSet<string>(Scanner.Registered().Select(i => Util.Norm(i.Name)));
                    var rows = Sort(m, hw, ids, names);
                    Ui(() => { connect.Enabled = pairBack.Enabled = true; pairStatus.Text = ""; source = src; ShowList(m, hw, rows); });
                }
                catch (Exception ex) { Ui(() => { connect.Enabled = pairBack.Enabled = true; pairStatus.Text = ex.Message; }); }
            });
        }

        static List<Row> Sort(Manifest m, Hardware hw, HashSet<string> ids, HashSet<string> names)
        {
            var rows = new List<Row>(); var apps = new Dictionary<string, Row>();
            foreach (var it in m.Items.Where(i => i != null && i.Id != null && i.Name != null))
            {
                var r = new Row { It = it, V = Compat.Check(it, hw) }; rows.Add(r);
                if (it.Kind == "app" || it.Kind == "manual") { r.Aboard = it.Kind == "app" ? ids.Contains(it.PackageId ?? "") : names.Contains(Util.Norm(it.Name)); apps[it.Id] = r; }
            }
            foreach (var r in rows)
            {
                if (r.It.Kind == "app") r.Checked = r.Tickable && !r.V.Warn;
                Row app;
                if (r.It.ForApp != null && apps.TryGetValue(r.It.ForApp, out app) && app.V.Blocked && !r.V.Blocked) r.V = app.V;
            }
            // Settings come along by default with an app that is boarding now. Logins (the whole point) are all ticked; untick to leave one.
            foreach (var r in rows.Where(x => x.It.Kind == "settings")) { Row app; r.Checked = r.Tickable && r.It.ForApp != null && apps.TryGetValue(r.It.ForApp, out app) && app.Checked; }
            foreach (var r in rows.Where(x => x.It.Kind == "login")) r.Checked = r.Tickable;
            return rows.Where(r => !(r.It.Kind == "manual" && r.Aboard)).ToList();
        }

        // ------------------------------------------------ pick list
        void BuildList()
        {
            listBack = B(listPage, "\u2039 Back", true, () => { if (working) return; Theme.Awake(false); Go(pairPage); });
            listTitle = L(listPage, "", Theme.Semi(18f), Theme.Text); listInfo = L(listPage, "", Theme.F(9.5f), Theme.Muted);
            foreach (var t in new[] { "app", "settings", "login", "manual" }) { string k = t; var b = B(listPage, "", true, () => Tab(k)); b.Font = Theme.Semi(9.5f); tabs[t] = b; }
            search = new TextBox { BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = Theme.F(11f) }; search.TextChanged += (s, e) => Filter(); listPage.Controls.Add(search);
            var find = L(listPage, "Search", Theme.F(10f), Theme.Muted, ContentAlignment.MiddleLeft);
            tickAll = B(listPage, "Tick all", true, () => TickAll(true)); tickNone = B(listPage, "Tick none", true, () => TickAll(false)); tickAll.Font = tickNone.Font = Theme.Semi(9.5f);
            list = new CrewList(); list.Toggled += r => { Follow(r); Count(); }; listPage.Controls.Add(list);
            bar = new ProgressBarLite { Visible = false }; listPage.Controls.Add(bar);
            go = B(listPage, "", false, () => { if (working) { cancel = true; go.Enabled = false; go.Text = "Stopping after this one..."; } else Board(); });
            Lay(listPage, () =>
            {
                int w = listPage.Width, h = listPage.Height, m = D(28), cw = w - m * 2, tw = (cw - D(24)) / 4;
                listBack.SetBounds(m, D(18), D(92), D(34)); listTitle.SetBounds(m + D(106), D(14), cw - D(106), D(38)); listInfo.SetBounds(m, D(60), cw, D(40));
                int i = 0; foreach (var b in tabs.Values) b.SetBounds(m + (tw + D(8)) * i++, D(104), tw, D(36));
                find.SetBounds(m, D(152), D(56), D(28)); search.SetBounds(m + D(58), D(152), D(260), D(28));
                tickNone.SetBounds(m + cw - D(104), D(149), D(104), D(34)); tickAll.SetBounds(m + cw - D(214), D(149), D(104), D(34));
                list.SetBounds(m, D(192), cw, h - D(192) - D(92)); bar.SetBounds(m, h - D(84), cw, D(12)); go.SetBounds(m, h - D(66), cw, D(50));
            });
        }

        void ShowList(Manifest m, Hardware hw, List<Row> rows)
        {
            all.Clear(); all.AddRange(rows); search.Text = ""; bar.Visible = false; list.Locked = false; Go(listPage);
            listTitle.Text = "Who comes aboard from " + m.Pc + "?";
            listInfo.Text = "This PC: " + hw.Summary + "\nOld PC: " + m.Hardware; Tab("app");
        }

        void Tab(string k) { tab = k; Filter(); }

        void Filter()
        {
            string q = search.Text.Trim();
            list.Empty = q.Length > 0 ? "Nothing by that name here." : tab == "login" ? "No logins on offer. The old PC can switch logins off, or none were found." : tab == "settings" ? "No app data folders found." : "Nothing here.";
            list.Show(all.Where(r => r.It.Kind == tab && (q.Length == 0 || (r.It.Name + " " + r.It.Publisher).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0)).ToList());
            Count();
        }

        void Count()
        {
            var title = new Dictionary<string, string> { { "app", "Apps" }, { "settings", "App data" }, { "login", "Logins" }, { "manual", "By hand" } };
            foreach (var t in tabs)
            {
                int n = all.Count(r => r.It.Kind == t.Key), c = all.Count(r => r.It.Kind == t.Key && r.Checked);
                t.Value.Text = title[t.Key] + "  " + (t.Key == "manual" ? n.ToString() : c + "/" + n); t.Value.Quiet = t.Key != tab; t.Value.Invalidate();
            }
            bool can = tab != "manual" && !list.Locked; tickAll.Enabled = tickNone.Enabled = can;
            if (working) return;
            int total = all.Count(r => r.Checked); long size = all.Where(r => r.Checked).Sum(r => r.It.Size);
            go.Enabled = total > 0; go.Text = total == 0 ? "Tick something to bring aboard" : "Bring " + total + " aboard" + (size > 0 ? "  (" + Util.Size(size) + " to copy, plus app downloads)" : "");
        }

        /// <summary>An app's settings follow its tick.</summary>
        void Follow(Row r)
        {
            if (r.It.Kind == "app") foreach (var s in all.Where(x => x.It.Kind == "settings" && x.It.ForApp == r.It.Id && x.Tickable)) s.Checked = r.Checked;
        }

        void TickAll(bool on)
        {
            if (list.Locked) return;
            foreach (var r in list.Rows.Where(x => x.Tickable)) { r.Checked = on && !r.V.Warn; Follow(r); }
            list.Invalidate(); Count();
        }

        // ------------------------------------------------ boarding
        void Board()
        {
            var order = new[] { "app", "settings", "login" };
            var todo = all.Where(r => r.Checked).OrderBy(r => Array.IndexOf(order, r.It.Kind)).ToList(); bool apps = todo.Any(r => r.It.Kind == "app");
            if (apps && MessageBox.Show(this, "JumpShip installs the ticked apps with Windows Package Manager and accepts each app's licence terms for you.\n\nWindows asks for admin once. Files that settings replace are backed up first.\n\nGo ahead?",
                "JumpShip", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            working = true; cancel = false; list.Locked = true; listBack.Enabled = false; bar.Visible = true; bar.Value = 0; go.Text = "Stop"; Theme.Awake(true); Count();
            foreach (var r in todo) { r.Status = "Waiting"; r.StatusColor = Theme.Muted; }
            list.Invalidate(); var src = source;
            Work(() =>
            {
                int ok = 0, bad = 0, at = 0; Deckhand hand = null; bool noWinget = false;
                try
                {
                    if (apps)
                    {
                        noWinget = !Winget.Available();
                        if (!noWinget) hand = Deckhand.Start();     // null means no: then each app asks for itself
                    }
                    foreach (var row in todo)
                    {
                        var r = row; int i = at++;
                        if (cancel) { Mark(r, "Left ashore", Theme.Muted); r.Checked = true; continue; }
                        try
                        {
                            if (r.It.Kind == "app")
                            {
                                if (noWinget) throw new Exception("Windows Package Manager is missing");
                                Mark(r, "Installing...", Theme.Cyan); int c;
                                try { c = hand != null ? hand.Install(r.It.Source, r.It.PackageId) : Winget.Install(r.It.Source, r.It.PackageId); }
                                catch (IOException) { hand.Dispose(); hand = null; c = Winget.Install(r.It.Source, r.It.PackageId); }
                                if (Winget.ProhibitsAdmin(c)) c = Winget.Install(r.It.Source, r.It.PackageId);     // a few apps refuse an admin install
                                if (!Winget.Ok(c)) throw new Exception(Winget.Explain(c));
                                Done(r, Winget.Explain(c));
                            }
                            else
                            {
                                Mark(r, "Copying...", Theme.Cyan); int last = -1; long size = Math.Max(1, r.It.Size);
                                int skipped = src.Bring(r.It, n =>
                                {
                                    int pc = (int)Math.Min(99, n * 100 / size); if (pc == last) return; last = pc;
                                    Mark(r, "Copying " + pc + "%", Theme.Cyan); Ui(() => bar.Value = (i + pc / 100f) / todo.Count);
                                }, () => cancel);
                                Done(r, skipped == 0 ? "Aboard" : "Aboard, " + skipped + (skipped == 1 ? " file" : " files") + " in use or unreadable");
                            }
                            ok++;
                        }
                        catch (OperationCanceledException) { Mark(r, "Stopped halfway", Theme.Amber); }
                        catch (Exception ex) { bad++; Mark(r, ex.Message, Theme.Red); }
                        Ui(() => bar.Value = (i + 1f) / todo.Count);
                    }
                }
                finally
                {
                    if (hand != null) hand.Dispose();
                    Ui(() =>
                    {
                        working = false; list.Locked = false; listBack.Enabled = true; Theme.Awake(false); Count(); list.Invalidate();
                        int hands = all.Count(r => r.It.Kind == "manual");
                        string end = ok + " came aboard" + (bad > 0 ? ", " + bad + " did not (still ticked, so you can try again)" : "") + ".";
                        if (hands > 0) end += "\n\n" + hands + " more need installing by hand: see the By hand tab.";
                        if (Directory.Exists(src.Backup)) end += "\n\nReplaced files are kept in " + src.Backup;
                        if (noWinget) { end += "\n\nWindows Package Manager is missing on this PC. Open the Microsoft Store to get it (App Installer)?"; if (MessageBox.Show(this, end, "JumpShip", MessageBoxButtons.YesNo) == DialogResult.Yes) Theme.Open(StoreWinget); }
                        else MessageBox.Show(this, end, "JumpShip");
                    });
                }
            });
        }

        void Mark(Row r, string s, Color c) { Ui(() => { r.Status = s; r.StatusColor = c; list.Invalidate(); }); }
        void Done(Row r, string s) { Ui(() => { r.Status = s; r.StatusColor = Theme.Good; r.Checked = false; if (r.It.Kind == "app") r.Aboard = true; list.Invalidate(); }); }

        public static string LinkFor(Item i)
        {
            if (i.Link != null && Regex.IsMatch(i.Link, @"^(https?://|steam://install/\d+\z)", RegexOptions.IgnoreCase)) return i.Link;
            return "https://duckduckgo.com/?q=" + Uri.EscapeDataString(i.Name + " download");
        }
    }
}
