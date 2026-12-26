// HTTPS 域名选路助手 - 原生 Windows 界面（WinForms，GDI+ 自绘，浅色简约风，非网页）
// 编译：csc /target:winexe /codepage:65001 /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /out:CCSwitchIpGuardUi.exe CCSwitchIpGuardUi.cs
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace CCGuard
{
    // ---------------- 数据模型（字段名与 guard 输出的 JSON 一致，全小写）----------------
    public class RootState
    {
        public bool paused { get; set; }
        public string version { get; set; }
        public string startedAt { get; set; }
        public string updatedAt { get; set; }
        public bool elevated { get; set; }
        public int tickCount { get; set; }
        public string[] dnsServers { get; set; }
        public Dictionary<string, DomainState> domains { get; set; }
        public string[] hostsBlock { get; set; }
        public Dictionary<string, string> manualPins { get; set; }
        public HistoryItem[] history { get; set; }
    }
    public class DomainState
    {
        public bool active { get; set; }
        public bool custom { get; set; }
        public bool enabled { get; set; }
        public bool manual { get; set; }
        public string[] providers { get; set; }
        public string[] sources { get; set; }
        public int candidateCount { get; set; }
        public int healthyCount { get; set; }
        public Candidate[] candidates { get; set; }
        public bool systemRoute { get; set; }
        public string systemIp { get; set; }
        public int? systemMs { get; set; }
        public string routeReason { get; set; }
        public bool smartMode { get; set; }
        public string pinnedIp { get; set; }
        public string pinnedSince { get; set; }
        public int? pinnedMs { get; set; }
        public string routeSummary { get; set; }
        public string note { get; set; }
    }
    public class Candidate
    {
        public string ip { get; set; }
        public bool ok { get; set; }
        public int? ms { get; set; }
        public string error { get; set; }
        public int? score { get; set; }
        public int failStreak { get; set; }
        public long? checkedAt { get; set; }
    }
    public class HistoryItem
    {
        public string time { get; set; }
        public string host { get; set; }
        public string from { get; set; }
        public string to { get; set; }
        public string reason { get; set; }
        public int? ms { get; set; }
    }

    // ---------------- 浅色简约配色 ----------------
    static class P
    {
        public static readonly Color Bg = Color.FromArgb(0xF6, 0xF5, 0xF2);        // 暖白纸感
        public static readonly Color Panel = Color.FromArgb(0xFF, 0xFF, 0xFF);
        public static readonly Color SideBg = Color.FromArgb(0xFC, 0xFB, 0xF9);
        public static readonly Color CardOff = Color.FromArgb(0xF1, 0xEF, 0xEB);
        public static readonly Color Line = Color.FromArgb(0xE7, 0xE3, 0xDB);
        public static readonly Color Line2 = Color.FromArgb(0xD3, 0xCE, 0xC4);
        public static readonly Color Track = Color.FromArgb(0xEC, 0xE9, 0xE3);
        public static readonly Color Txt = Color.FromArgb(0x24, 0x22, 0x1E);
        public static readonly Color Dim = Color.FromArgb(0x78, 0x73, 0x69);
        public static readonly Color Dim2 = Color.FromArgb(0xA6, 0xA1, 0x97);
        public static readonly Color Ok = Color.FromArgb(0x2E, 0x7D, 0x4F);
        public static readonly Color OkTxt = Color.FromArgb(0x1F, 0x6B, 0x41);
        public static readonly Color OkBg = Color.FromArgb(0xEA, 0xF4, 0xEE);
        public static readonly Color OkLine = Color.FromArgb(0x9C, 0xC7, 0xAE);
        public static readonly Color Bad = Color.FromArgb(0xC2, 0x45, 0x3C);
        public static readonly Color BadTxt = Color.FromArgb(0xA8, 0x36, 0x2E);
        public static readonly Color BadBg = Color.FromArgb(0xFB, 0xEC, 0xEA);
        public static readonly Color BadLine = Color.FromArgb(0xE2, 0xAE, 0xA8);
        public static readonly Color BadCard = Color.FromArgb(0xFB, 0xF6, 0xF5);
        public static readonly Color Warn = Color.FromArgb(0xB0, 0x7A, 0x1E);
        public static readonly Color WarnTxt = Color.FromArgb(0x8C, 0x61, 0x16);
        public static readonly Color WarnBg = Color.FromArgb(0xFB, 0xF3, 0xE2);
        public static readonly Color WarnLine = Color.FromArgb(0xE3, 0xCB, 0x95);
        public static readonly Color Acc = Color.FromArgb(0x4A, 0x7C, 0x59);      // 低饱和绿（选中/强调）
        public static readonly Color AccTxt = Color.FromArgb(0x33, 0x57, 0x3D);
        public static readonly Color AccBg = Color.FromArgb(0xEE, 0xF5, 0xEF);
        public static readonly Color AccLine = Color.FromArgb(0xA9, 0xC9, 0xB2);
        public static readonly Color Ink = Color.FromArgb(0x2B, 0x2A, 0x26);       // 主按钮：深炭色（不是蓝黑）
        public static readonly Color InkHover = Color.FromArgb(0x3D, 0x3B, 0x35);
        public static readonly Color BarMid = Color.FromArgb(0xBF, 0x8A, 0x30);
        public static readonly Color BarSlow = Color.FromArgb(0xC2, 0x6A, 0x3A);
    }

    // ---------------- 画图小工具 ----------------
    static class Gfx
    {
        static readonly Dictionary<int, SolidBrush> brushes = new Dictionary<int, SolidBrush>();
        public static SolidBrush B(Color c)
        {
            SolidBrush b;
            if (!brushes.TryGetValue(c.ToArgb(), out b)) { b = new SolidBrush(c); brushes[c.ToArgb()] = b; }
            return b;
        }
        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
        public static void FillRound(Graphics g, RectangleF r, float rad, Color c)
        {
            using (var p = Round(r, rad)) g.FillPath(B(c), p);
        }
        public static void FillRoundBorder(Graphics g, RectangleF r, float rad, Color fill, Color border, float bw)
        {
            using (var p = Round(r, rad))
            {
                g.FillPath(B(fill), p);
                if (bw > 0) using (var pen = new Pen(border, bw)) g.DrawPath(pen, p);
            }
        }
        public static float TW(Graphics g, string s, Font f)
        {
            if (string.IsNullOrEmpty(s)) return 0f;
            return g.MeasureString(s, f, 10000, StringFormat.GenericTypographic).Width;
        }
        public static void T(Graphics g, string s, Font f, Color c, float x, float y)
        {
            if (string.IsNullOrEmpty(s)) return;
            g.DrawString(s, f, B(c), x, y, StringFormat.GenericTypographic);
        }
        public static void TR(Graphics g, string s, Font f, Color c, float right, float y)
        {
            if (string.IsNullOrEmpty(s)) return;
            T(g, s, f, c, right - TW(g, s, f), y);
        }
        public static void TC(Graphics g, string s, Font f, Color c, float centerX, float y)
        {
            if (string.IsNullOrEmpty(s)) return;
            T(g, s, f, c, centerX - TW(g, s, f) / 2f, y);
        }
        static readonly StringFormat sfCenter = CreateCenterFormat();
        static StringFormat CreateCenterFormat()
        {
            StringFormat sf = new StringFormat();
            sf.Alignment = StringAlignment.Center;
            sf.LineAlignment = StringAlignment.Center;
            sf.FormatFlags = StringFormatFlags.NoWrap;
            return sf;
        }
        // 在矩形内水平垂直居中绘制（用于圆环中心文字）
        public static void TC2(Graphics g, string s, Font f, Color c, float cx, float cy, float w, float h)
        {
            if (string.IsNullOrEmpty(s)) return;
            g.DrawString(s, f, B(c), new RectangleF(cx - w / 2f, cy - h / 2f, w, h), sfCenter);
        }
        public static void Dot(Graphics g, float cx, float cy, float r, Color c)
        {
            g.FillEllipse(B(c), cx - r, cy - r, r * 2, r * 2);
        }
        public static string Clip(Graphics g, string s, Font f, float maxW)
        {
            if (string.IsNullOrEmpty(s) || TW(g, s, f) <= maxW) return s;
            string t = s;
            while (t.Length > 1 && TW(g, t + "…", f) > maxW) t = t.Substring(0, t.Length - 1);
            return t + "…";
        }
    }

    // ---------------- 应用图标（程序内绘制，无需外部图片） ----------------
static class AppIcon
{
    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr hIcon);
    public static Icon Make(int size)
    {
        using (Bitmap bmp = new Bitmap(size, size))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (GraphicsPath p = Gfx.Round(new RectangleF(0, 0, size, size), size * 0.22f))
                    g.FillPath(Gfx.B(P.Ink), p);
                using (Pen pen = new Pen(Color.White, size * 0.085f))
                {
                    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, new PointF[] {
                        new PointF(size * 0.24f, size * 0.53f),
                        new PointF(size * 0.43f, size * 0.72f),
                        new PointF(size * 0.77f, size * 0.30f) });
                }
            }
            IntPtr h = bmp.GetHicon();
            try
            {
                using (Icon tmp = Icon.FromHandle(h)) return (Icon)tmp.Clone();
            }
            finally { DestroyIcon(h); }
        }
    }
}

class Hit
    {
        public RectangleF R;
        public string Key;
        public bool Enabled = true;
    }

    // ---------------- 自绘面板：左侧多选列表 + 右侧详情 ----------------
    class Board : ScrollableControl
    {
        public RootState st;
        public string err;
        public bool busy;
        public string pinning;

        // 事件
        public event Action CheckClicked;
        public event Action<string, string> PinClicked;      // host, ip
        public event Action<string> AutoClicked;             // host
        public event Action<string, bool> EnableClicked;     // host, enabled
        public event Action AddDomainClicked;
        public event Action<string> RemoveDomainClicked;     // host
        public event Action SettingsClicked;

        readonly Font fTitle = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
        readonly Font fH1 = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold);
        readonly Font fH2 = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
        readonly Font fBody = new Font("Microsoft YaHei UI", 9f);
        readonly Font fSmall = new Font("Microsoft YaHei UI", 8.25f);
        readonly Font fTiny = new Font("Microsoft YaHei UI", 8f);
        readonly Font fTag = new Font("Microsoft YaHei UI", 8f);
        readonly Font fTagB = new Font("Microsoft YaHei UI", 8f, FontStyle.Bold);
        readonly Font fMonoDomain = new Font("Consolas", 10.5f, FontStyle.Bold);
        readonly Font fMonoSm = new Font("Consolas", 8.25f);
        readonly Font fMonoCard = new Font("Consolas", 11.5f, FontStyle.Bold);
        readonly Font fBigIp = new Font("Consolas", 21f, FontStyle.Bold);
        readonly Font fRatio = new Font("Segoe UI", 9.5f, FontStyle.Bold);

        readonly List<Hit> hits = new List<Hit>();       // 内容区（随滚动）
        readonly List<Hit> fixedHits = new List<Hit>();  // 顶栏（固定不动）
        string hoverKey;
        float dpiScale = 1f;

        const float TopH = 62f;
        const float SideW = 360f;

        static void DrawAddress(Graphics g, string address, Font font, Color color, float x, float y, float width)
        {
            float scale = Math.Min(1f, width / Math.Max(1f, Gfx.TW(g, address, font)));
            using (Font fitted = new Font(font.FontFamily, font.Size * Math.Max(0.1f, scale), font.Style, font.Unit))
                Gfx.T(g, address, fitted, color, x, y + (font.GetHeight(g) - fitted.GetHeight(g)) / 2f);
        }

        public Board()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            AutoScroll = true;
            TabStop = true;
            BackColor = P.Bg;
            Font = fBody;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { using (Graphics g = CreateGraphics()) dpiScale = g.DpiX / 96f; } catch (Exception) { dpiScale = 1f; }
            if (dpiScale <= 0) dpiScale = 1f;
        }

        public void SetState(RootState s, string errMsg) { st = s; err = errMsg; Invalidate(); }
        public void SetBusy(bool b, string pin) { busy = b; pinning = pin; Invalidate(); }

        // ---------- 鼠标 ----------
        PointF ToContent(Point p) { return new PointF(p.X / dpiScale, (p.Y - AutoScrollPosition.Y) / dpiScale); }
        PointF ToFixed(Point p) { return new PointF(p.X / dpiScale, p.Y / dpiScale); }
        Hit FindHit(Point p)
        {
            PointF f = ToFixed(p);
            for (int i = fixedHits.Count - 1; i >= 0; i--)
                if (fixedHits[i].R.Contains(f)) return fixedHits[i];
            PointF q = ToContent(p);
            // 按添加顺序查找：小按钮（如 ×、设为固定）先于整卡片命中
            for (int i = 0; i < hits.Count; i++)
                if (hits[i].R.Contains(q)) return hits[i];
            return null;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Hit h = FindHit(e.Location);
            string k = (h != null && h.Enabled) ? h.Key : null;
            if (k != hoverKey)
            {
                hoverKey = k;
                Cursor = k != null ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverKey != null) { hoverKey = null; Cursor = Cursors.Default; Invalidate(); }
        }
        // 滚动时系统默认只重绘“新露出来的条带”（ScrollWindowEx 位图搬移），
        // 自绘内容 + 固定顶栏会出现残影/重复条带。每次滚动后强制整窗重绘即可消除。
        protected override void OnScroll(ScrollEventArgs se)
        {
            base.OnScroll(se);
            Invalidate();
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            Invalidate();
        }
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x0115 /* WM_VSCROLL */ || m.Msg == 0x020A /* WM_MOUSEWHEEL */ || m.Msg == 0x0114 /* WM_HSCROLL */)
                Invalidate();
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            Hit h = FindHit(e.Location);
            if (h == null || !h.Enabled) return;
            string key = h.Key;
            if (key == "check") { if (!busy && CheckClicked != null) CheckClicked(); return; }
            if (key == "settings") { if (SettingsClicked != null) SettingsClicked(); return; }
            if (key == "add") { if (AddDomainClicked != null) AddDomainClicked(); return; }
            if (key.StartsWith("auto:")) { if (!busy && AutoClicked != null) AutoClicked(key.Substring(5)); return; }
            // en:host 的另一种编码：set:1:host / set:0:host
            if (key.StartsWith("set:"))
            {
                string rest = key.Substring(4);
                int c = rest.IndexOf(':');
                if (c > 0 && EnableClicked != null) EnableClicked(rest.Substring(c + 1), rest.Substring(0, c) == "1");
                return;
            }
            if (key.StartsWith("rm:")) { if (RemoveDomainClicked != null) RemoveDomainClicked(key.Substring(3)); return; }
            if (key.StartsWith("pin:"))
            {
                string rest = key.Substring(4);
                int c = rest.IndexOf('|');
                if (c > 0 && !busy && pinning == null && PinClicked != null) PinClicked(rest.Substring(0, c), rest.Substring(c + 1));
                return;
            }
        }
        // ---------- 绘制辅助 ----------
        void AddHit(List<Hit> list, float x, float y, float w, float h, string key, bool enabled)
        {
            Hit hit = new Hit(); hit.R = new RectangleF(x, y, w, h); hit.Key = key; hit.Enabled = enabled;
            list.Add(hit);
        }
        float PillW(Graphics g, string text, bool withDot) { return Gfx.TW(g, text, fTag) + (withDot ? 22f : 18f); }
        float DrawPill(Graphics g, string text, float x, float y, float h, Color fg, Color bg, Color border, bool withDot)
        {
            float w = PillW(g, text, withDot);
            Gfx.FillRoundBorder(g, new RectangleF(x, y, w, h), h / 2f, bg, border, 1f);
            if (withDot) Gfx.Dot(g, x + 11f, y + h / 2f, 3f, fg);
            Gfx.T(g, text, fTag, fg, x + (withDot ? 18f : 9f), y + (h - 16f) / 2f);
            return w;
        }
        float DrawTag(Graphics g, string text, float x, float y, Color fg, Color bg, Color border)
        {
            float w = Gfx.TW(g, text, fTagB) + 16f;
            float h = 19f;
            Gfx.FillRoundBorder(g, new RectangleF(x, y, w, h), 9.5f, bg, border, 1f);
            Gfx.T(g, text, fTagB, fg, x + 8f, y + 2f);
            return w;
        }
        float DrawTagR(Graphics g, string text, float right, float y, Color fg, Color bg, Color border)
        {
            float w = Gfx.TW(g, text, fTagB) + 16f;
            return DrawTag(g, text, right - w, y, fg, bg, border);
        }
        float DrawButton(Graphics g, List<Hit> list, string text, float x, float y, float h, bool primary, bool enabled, string key, Font f)
        {
            f = f ?? fBody;
            float w = Gfx.TW(g, text, f) + 24f;
            RectangleF r = new RectangleF(x, y, w, h);
            bool hov = enabled && hoverKey == key;
            Color fill = primary ? (hov ? P.InkHover : P.Ink) : (hov ? P.AccBg : P.Panel);
            Color border = primary ? P.Ink : (hov ? P.Acc : P.Line2);
            Color fg = primary ? Color.White : (enabled ? P.Txt : P.Dim2);
            Gfx.FillRoundBorder(g, r, 7f, fill, border, 1f);
            Gfx.T(g, text, f, fg, x + 12f, y + (h - 17f) / 2f - 1f);
            if (list != null && enabled) AddHit(list, x, y, w, h, key, true);
            return w;
        }
        void DrawCheckbox(Graphics g, float x, float y, bool on)
        {
            RectangleF r = new RectangleF(x, y, 17f, 17f);
            if (on)
            {
                Gfx.FillRoundBorder(g, r, 4.5f, P.Acc, P.Acc, 1f);
                using (var pen = new Pen(Color.White, 2f))
                {
                    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, new PointF[] { new PointF(x + 4f, y + 8.8f), new PointF(x + 7.4f, y + 12f), new PointF(x + 13f, y + 5.4f) });
                }
            }
            else
            {
                Gfx.FillRoundBorder(g, r, 4.5f, P.Panel, P.Line2, 1.2f);
            }
        }

        static string FmtDur(double sec)
        {
            if (sec < 0) sec = 0;
            int s = (int)Math.Round(sec);
            int d = s / 86400, h = (s % 86400) / 3600, m = (s % 3600) / 60, ss = s % 60;
            if (d > 0) return string.Format("{0} 天 {1} 小时", d, h);
            if (h > 0) return string.Format("{0} 小时 {1} 分", h, m);
            if (m > 0) return string.Format("{0} 分 {1} 秒", m, ss);
            return string.Format("{0} 秒", ss);
        }
        static DateTime ParseIso(string iso)
        {
            if (string.IsNullOrEmpty(iso)) return DateTime.MinValue;
            DateTime dt;
            if (DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dt)) return dt.Kind == DateTimeKind.Utc ? dt.ToLocalTime() : dt;
            return DateTime.MinValue;
        }
        static string FmtClock(string iso)
        {
            DateTime d = ParseIso(iso);
            if (d == DateTime.MinValue) return "--:--:--";
            return d.ToString("HH:mm:ss");
        }
        static string FmtDateTime(string iso)
        {
            DateTime d = ParseIso(iso);
            if (d == DateTime.MinValue) return "-";
            return d.ToString("M/d HH:mm:ss");
        }
        static string Ago(long? ms)
        {
            if (!ms.HasValue) return "-";
            double s = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - ms.Value) / 1000.0;
            if (s < 0) s = 0;
            if (s < 60) return ((int)s) + " 秒前";
            if (s < 3600) return ((int)(s / 60)) + " 分钟前";
            return ((int)(s / 3600)) + " 小时前";
        }
        static string CleanProvider(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            return p.Replace("（当前）", "").Replace("(当前)", "").Trim();
        }
        static string ProvList(DomainState d)
        {
            if (d.providers != null && d.providers.Length > 0)
            {
                List<string> xs = new List<string>();
                for (int i = 0; i < d.providers.Length; i++) { string c = CleanProvider(d.providers[i]); if (c.Length > 0) xs.Add(c); }
                return string.Join(" ｜ ", xs.ToArray());
            }
            if (d.sources != null && d.sources.Length > 0) return string.Join(" ｜ ", d.sources);
            return "";
        }
        static List<string> SortedHosts(Dictionary<string, DomainState> doms)
        {
            List<string> hosts = new List<string>(doms.Keys);
            hosts.Sort(delegate (string a, string b)
            {
                DomainState da = doms[a], db = doms[b];
                int c = db.enabled.CompareTo(da.enabled); if (c != 0) return c;
                c = db.active.CompareTo(da.active); if (c != 0) return c;
                return string.CompareOrdinal(a, b);
            });
            return hosts;
        }

        // ---------- 主绘制 ----------
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(P.Bg);
            hits.Clear();
            fixedHits.Clear();

            float viewW = ClientSize.Width / dpiScale;

            // ===== 内容区（可滚动）=====
            g.TranslateTransform(0, AutoScrollPosition.Y);
            g.ScaleTransform(dpiScale, dpiScale);

            float contentH = TopH + 18f;

            // 左侧栏背景（一直铺到底）
            using (GraphicsPath clip = new GraphicsPath())
            {
                clip.AddRectangle(new RectangleF(0, TopH, SideW, 6000f));
                g.FillPath(Gfx.B(P.SideBg), clip);
            }
            using (var pen = new Pen(P.Line, 1f)) g.DrawLine(pen, SideW + 0.5f, TopH, SideW + 0.5f, 6000f);

            if (st == null)
            {
                if (string.IsNullOrEmpty(err)) Gfx.T(g, "正在连接守护进程（127.0.0.1:17891）…", fBody, P.Dim, 24, TopH + 26);
                else
                {
                    Gfx.T(g, "无法连接守护进程（127.0.0.1:17891）", fH2, P.BadTxt, 24, TopH + 22);
                    Gfx.T(g, err, fSmall, P.Dim, 24, TopH + 50);
                    Gfx.T(g, "请重新双击 CCSwitchIpGuard.exe 启动守护。", fSmall, P.Dim, 24, TopH + 70);
                }
                g.ResetTransform(); g.ScaleTransform(dpiScale, dpiScale);
                DrawTopBar(g, viewW);
                FinishPaint(g, TopH + 120);
                base.OnPaint(e);
                return;
            }

            Dictionary<string, DomainState> doms = st.domains ?? new Dictionary<string, DomainState>();
            List<string> hosts = SortedHosts(doms);

            // ===== 左侧：监控列表 =====
            float sx = 18f, sRight = SideW - 18f;
            float sy = TopH + 18f;
            Gfx.T(g, "监控列表", fH2, P.Txt, sx, sy);
            Gfx.TR(g, hosts.Count + " 个域名", fTiny, P.Dim, sRight, sy + 3);
            sy += 24f;
            Gfx.T(g, "勾选启用监控，智能模式仅在需要时接管", fTiny, P.Dim2, sx, sy);
            sy += 22f;

            if (hosts.Count == 0)
            {
                Gfx.T(g, "没有发现可监控的域名", fBody, P.Dim, sx, sy);
                sy += 24f;
                Gfx.T(g, "可在设置中开启自动发现，", fTiny, P.Dim2, sx, sy);
                sy += 18f;
                Gfx.T(g, "也可以点下方「+ 添加域名」手动添加。", fTiny, P.Dim2, sx, sy);
                sy += 24f;
            }

            float cardX = 12f, cardW = SideW - 24f, cardH = 86f, gap = 10f;
            for (int i = 0; i < hosts.Count; i++)
            {
                string h = hosts[i];
                DomainState d = doms[h];
                bool en = d.enabled;
                bool hasOk = d.healthyCount > 0;
                bool hov = hoverKey == "set:" + (en ? "0" : "1") + ":" + h;
                RectangleF r = new RectangleF(cardX, sy, cardW, cardH);
                Gfx.FillRoundBorder(g, r, 11f, en ? P.Panel : P.CardOff, en ? (hov ? P.Line2 : P.Line) : P.Line, 1f);
                DrawCheckbox(g, cardX + 14f, sy + 14f, en);

                Gfx.T(g, Gfx.Clip(g, h, fMonoDomain, cardW - 42f - 84f), fMonoDomain, en ? P.Txt : P.Dim, cardX + 42f, sy + 11f);

                // 状态（右上）
                float statRight = cardX + cardW - 12f;
                if (!en)
                {
                    Gfx.TR(g, "已停用", fTag, P.Dim2, statRight, sy + 15f);
                }
                else if (hasOk)
                {
                    Gfx.TR(g, "有效 " + d.healthyCount + "/" + d.candidateCount, fTagB, P.OkTxt, statRight, sy + 14f);
                }
                else
                {
                    bool probing = d.candidateCount == 0 && d.note != null && d.note.IndexOf("探测", StringComparison.Ordinal) >= 0;
                    Gfx.TR(g, probing ? "探测中…" : "无可用 IP", fTagB, probing ? P.Dim : P.BadTxt, statRight, sy + 14f);
                }

                // 大模型 / 来源
                string prov = ProvList(d);
                if (d.custom && prov.IndexOf("手动添加", StringComparison.Ordinal) < 0) prov = prov.Length > 0 ? prov + " ｜ 手动添加" : "手动添加";
                string provLine = Gfx.Clip(g, prov, fSmall, cardW - 42f - 14f);
                Gfx.T(g, provLine, fSmall, en ? P.Dim : P.Dim2, cardX + 42f, sy + 32f);

                // 当前固定 IP
                bool pinMono = false;
                Color pinColor;
                string pinLine;
                if (!en) { pinLine = "未监控（不探测、不写 hosts）"; pinColor = P.Dim2; }
                else if (!string.IsNullOrEmpty(d.pinnedIp))
                {
                    Candidate pc = null;
                    Candidate[] cs = d.candidates ?? new Candidate[0];
                    for (int k = 0; k < cs.Length; k++) if (cs[k].ip == d.pinnedIp) pc = cs[k];
                    bool okp = pc != null && pc.ok;
                    int? msv = pc != null && pc.ms.HasValue ? pc.ms : d.pinnedMs;
                    pinLine = "固定 " + d.pinnedIp + (msv.HasValue ? " · " + msv.Value + "ms" : "");
                    pinColor = okp ? P.OkTxt : P.BadTxt;
                    pinMono = true;
                }
                else { pinLine = d.note != null && d.note.Length > 0 ? d.note : "未固定 · 未写入 hosts"; pinColor = P.Dim2; }
                Font pinFont = pinMono ? fMonoSm : fSmall;
                pinLine = Gfx.Clip(g, pinLine, pinFont, cardW - 42f - (d.custom ? 46f : 14f));
                Gfx.T(g, pinLine, pinFont, pinColor, cardX + 42f, sy + 52f);

                // 自定义域名：移除按钮 ×
                if (d.custom)
                {
                    RectangleF xr = new RectangleF(cardX + cardW - 34f, sy + cardH - 32f, 24f, 24f);
                    bool xh = hoverKey == "rm:" + h;
                    Gfx.FillRoundBorder(g, xr, 6f, xh ? P.BadBg : (en ? P.Panel : P.CardOff), xh ? P.BadLine : P.Line, 1f);
                    Gfx.TC(g, "×", fBody, xh ? P.BadTxt : P.Dim, xr.X + 12f, xr.Y + 2f);
                    AddHit(hits, xr.X, xr.Y, xr.Width, xr.Height, "rm:" + h, true);
                }

                // 整卡片点击 = 勾选/取消勾选（后添加，倒序命中里会优先命中上面的 ×）
                AddHit(hits, r.X, r.Y, r.Width, r.Height, "set:" + (en ? "0" : "1") + ":" + h, true);
                sy += cardH + gap;
            }

            // + 添加域名 按钮
            {
                RectangleF addR = new RectangleF(cardX, sy, cardW, 36f);
                bool hov = hoverKey == "add";
                Gfx.FillRoundBorder(g, addR, 9f, hov ? P.AccBg : P.Panel, hov ? P.Acc : P.Line2, 1f);
                string t = "+ 添加域名";
                Gfx.TC(g, t, fBody, hov ? P.AccTxt : P.Txt, addR.X + addR.Width / 2f, addR.Y + 8f);
                AddHit(hits, addR.X, addR.Y, addR.Width, addR.Height, "add", true);
                sy += 36f + 14f;
            }

            // 统计
            {
                HashSet<string> provSet = new HashSet<string>();
                foreach (var kv in doms)
                    if (kv.Value.providers != null) foreach (var p in kv.Value.providers) provSet.Add(CleanProvider(p));
                string sum = "共 " + hosts.Count + " 个域名" + (provSet.Count > 0 ? " · " + provSet.Count + " 个配置来源" : "");
                Gfx.T(g, sum, fTiny, P.Dim2, sx, sy);
                sy += 20f;
            }
            float sideEnd = sy + 10f;

            // ===== 右侧：勾选域名的详情 =====
            float x0 = SideW + 26f, x1 = viewW - 24f, cw = x1 - x0;
            if (cw < 300f) cw = 300f;
            float y = TopH + 18f;
            List<string> enabledHosts = new List<string>();
            for (int i = 0; i < hosts.Count; i++) if (doms[hosts[i]].enabled) enabledHosts.Add(hosts[i]);

            if (enabledHosts.Count == 0)
            {
                RectangleF box = new RectangleF(x0, y, cw, 130f);
                Gfx.FillRoundBorder(g, box, 14f, P.Panel, P.Line, 1f);
                Gfx.T(g, "未勾选任何域名", fH2, P.Txt, x0 + 22f, y + 22f);
                Gfx.T(g, "在左侧列表勾选要监控的域名（可多选）；取消勾选的域名不会探测、也不会写入 hosts。", fSmall, P.Dim, x0 + 22f, y + 52f);
                Gfx.T(g, "点击「+ 添加域名」即可监控自己的 HTTPS 服务。", fSmall, P.Dim, x0 + 22f, y + 74f);
                y += 130f;
            }

            for (int hi = 0; hi < enabledHosts.Count; hi++)
            {
                string host = enabledHosts[hi];
                DomainState d = doms[host];
                Candidate[] cands = d.candidates ?? new Candidate[0];
                int okCount = 0; float maxMs = 1000f;
                for (int i = 0; i < cands.Length; i++) if (cands[i].ok) { okCount++; if ((cands[i].ms ?? 0) > maxMs) maxMs = (float)(cands[i].ms ?? 0); }
                int badCount = cands.Length - okCount;

                // ---- 标题行 ----
                float hy = y;
                Gfx.T(g, host, fH1, P.Txt, x0, hy);
                float hx = x0 + Gfx.TW(g, host, fH1) + 12f;
                if (d.active) hx += DrawTag(g, "当前使用", hx, hy + 4f, P.OkTxt, P.OkBg, P.OkLine) + 6f;
                else hx += DrawTag(g, "备用", hx, hy + 4f, P.Dim, P.Panel, P.Line) + 6f;
                hx += DrawTag(g, "有效 " + okCount + "/" + cands.Length, hx, hy + 4f, okCount > 0 ? P.OkTxt : P.BadTxt, okCount > 0 ? P.OkBg : P.BadBg, okCount > 0 ? P.OkLine : P.BadLine) + 6f;
                if (d.manual) hx += DrawTag(g, "手动固定", hx, hy + 4f, P.WarnTxt, P.WarnBg, P.WarnLine) + 6f;
                if (d.custom) hx += DrawTag(g, "手动添加", hx, hy + 4f, P.Dim, P.Panel, P.Line) + 6f;
                y += 32f;

                // ---- 当前选中 IP 卡片 ----
                RectangleF hero = new RectangleF(x0, y, cw, 120f);
                Gfx.FillRoundBorder(g, hero, 13f, P.Panel, P.Line, 1f);
                float lx = x0 + 20f;
                Gfx.T(g, d.systemRoute ? "系统解析 · 未接管" : string.IsNullOrEmpty(d.pinnedIp) ? "直连 TLS 检测 · 未固定" : (d.manual ? "手动固定" : d.smartMode ? "智能接管" : "自动固定") + " · 已写入 HOSTS", fTiny, P.Dim2, lx, y + 12f);
                float pillY;
                if (!string.IsNullOrEmpty(d.pinnedIp))
                {
                    DrawAddress(g, d.pinnedIp, fBigIp, P.OkTxt, lx, y + 24f, cw - 184f);
                    pillY = y + 64f;
                }
                else
                {
                    Gfx.T(g, Gfx.Clip(g, d.note ?? "未固定", fH2, cw - 184f), fH2, d.systemRoute ? P.AccTxt : P.BadTxt, lx, y + 36f);
                    pillY = y + 66f;
                }
                float px = lx;
                float ph = 22f;
                if (!string.IsNullOrEmpty(d.pinnedIp))
                {
                    Candidate pc = null;
                    for (int i = 0; i < cands.Length; i++) if (cands[i].ip == d.pinnedIp) pc = cands[i];
                    bool okp = pc != null && pc.ok;
                    int? msv = pc != null && pc.ms.HasValue ? pc.ms : d.pinnedMs;
                    if (okp) px += DrawPill(g, "当前有效" + (msv.HasValue ? " · " + msv.Value + " ms" : ""), px, pillY, ph, P.OkTxt, P.OkBg, P.OkLine, true) + 6f;
                    else px += DrawPill(g, "当前探测无效", px, pillY, ph, P.BadTxt, P.BadBg, P.BadLine, true) + 6f;
                }
                if (d.manual)
                {
                    px += DrawPill(g, "手动固定", px, pillY, ph, P.WarnTxt, P.WarnBg, P.WarnLine, false) + 6f;
                    // 恢复自动选路 按钮（小号）
                    float abw = Gfx.TW(g, "恢复自动选路", fTag) + 20f;
                    RectangleF abr = new RectangleF(px, pillY - 1f, abw, 24f);
                    bool ah = !busy && hoverKey == "auto:" + host;
                    Gfx.FillRoundBorder(g, abr, 7f, ah ? P.AccBg : P.Panel, ah ? P.Acc : P.Line2, 1f);
                    Gfx.T(g, "恢复自动选路", fTag, busy ? P.Dim2 : P.Txt, px + 10f, pillY + 3f);
                    if (!busy) AddHit(hits, abr.X, abr.Y, abr.Width, abr.Height, "auto:" + host, true);
                    px = abr.Right + 6f;
                }
                else px += DrawPill(g, d.smartMode ? "智能模式" : "自动选路", px, pillY, ph, P.AccTxt, P.AccBg, P.AccLine, false) + 6f;

                // 元信息一行
                string sinceTxt = "-";
                if (!string.IsNullOrEmpty(d.pinnedSince))
                {
                    DateTime ps = ParseIso(d.pinnedSince);
                    sinceTxt = FmtDateTime(d.pinnedSince) + " · 已用 " + FmtDur((DateTime.Now - ps).TotalSeconds);
                }
                string upAgo = "-";
                if (!string.IsNullOrEmpty(st.updatedAt)) upAgo = Ago(new DateTimeOffset(ParseIso(st.updatedAt)).ToUnixTimeMilliseconds());
                string srcTxt = "";
                string srcList = ProvList(d);
                if (srcList.Length > 0) srcTxt = " · 来源：" + srcList;
                string meta = (string.IsNullOrEmpty(d.pinnedSince) ? "尚未固定" : "固定时间 " + sinceTxt) + " · 最近检测 " + upAgo + srcTxt;
                if (!string.IsNullOrEmpty(d.routeSummary)) meta = d.routeSummary + "  |  " + meta;
                if (d.smartMode && !d.manual) {
                    string basis = String.IsNullOrEmpty(d.systemIp) ? "" : "系统候选 " + d.systemIp + " · " + d.systemMs + " ms";
                    string why = d.systemRoute ? "" : (d.routeReason ?? "");
                    meta = (why + "  " + basis).Trim() + "  " + meta;
                }
                meta = Gfx.Clip(g, meta, fSmall, cw - 190f);
                Gfx.T(g, meta, fSmall, P.Dim, lx, y + 96f);

                // 环形图（右侧）
                float cx = x1 - 70f, cy = y + 56f, rad = 30f, thick = 8f;
                using (var tp = new Pen(P.Track, thick)) g.DrawEllipse(tp, cx - rad, cy - rad, rad * 2, rad * 2);
                if (cands.Length > 0 && okCount > 0)
                {
                    using (var op = new Pen(P.Ok, thick))
                    {
                        op.StartCap = LineCap.Round; op.EndCap = LineCap.Round;
                        float sweep = 360f * okCount / cands.Length;
                        if (sweep >= 359.9f) g.DrawEllipse(op, cx - rad, cy - rad, rad * 2, rad * 2);
                        else g.DrawArc(op, cx - rad, cy - rad, rad * 2, rad * 2, -90f, sweep);
                    }
                }
                else if (cands.Length > 0)
                {
                    using (var bp = new Pen(P.BadLine, thick)) g.DrawEllipse(bp, cx - rad, cy - rad, rad * 2, rad * 2);
                }
                Gfx.TC2(g, okCount + "/" + cands.Length, fRatio, P.Txt, cx, cy - 9f, rad * 2f - 8f, 22f);
                Gfx.TC2(g, "有效", fTiny, P.Dim, cx, cy + 8f, rad * 2f - 8f, 14f);

                y += 120f + 14f;

                // ---- 候选 IP ----
                Gfx.T(g, "候选 IP", fH2, P.Txt, x0, y);
                string cnt = "共 " + cands.Length + " 个 · 有效 " + okCount + " · 无效 " + badCount;
                Gfx.T(g, cnt, fTiny, P.Dim, x0 + Gfx.TW(g, "候选 IP", fH2) + 10f, y + 4f);
                // 右侧图例
                {
                    float lr = x1;
                    string t = "当前选中";
                    float w = Gfx.TW(g, t, fTiny);
                    Gfx.TR(g, t, fTiny, P.Dim, lr, y + 3f); lr -= w + 6f;
                    Gfx.FillRoundBorder(g, new RectangleF(lr - 15f, y + 5f, 15f, 11f), 3f, P.AccBg, P.Acc, 1.5f); lr -= 24f;
                    string t2 = "无效"; float w2 = Gfx.TW(g, t2, fTiny);
                    Gfx.TR(g, t2, fTiny, P.Dim, lr, y + 3f); lr -= w2 + 4f; Gfx.Dot(g, lr - 4f, y + 10f, 3.5f, P.Bad); lr -= 16f;
                    string t3 = "有效"; float w3 = Gfx.TW(g, t3, fTiny);
                    Gfx.TR(g, t3, fTiny, P.Dim, lr, y + 3f); lr -= w3 + 4f; Gfx.Dot(g, lr - 4f, y + 10f, 3.5f, P.Ok);
                }
                y += 24f;

                if (cands.Length == 0)
                {
                    Gfx.T(g, !string.IsNullOrEmpty(d.note) ? d.note : "还没有候选 IP（DNS 查询中…）", fSmall, P.Dim, x0 + 2f, y + 4f);
                    y += 28f;
                }
                else
                {
                    // 排序：有效在前（按延迟升序），无效在后；无效候选最多展示 8 个，其余折叠
                    List<Candidate> good = new List<Candidate>();
                    List<Candidate> bad = new List<Candidate>();
                    for (int i = 0; i < cands.Length; i++) { if (cands[i].ok) good.Add(cands[i]); else bad.Add(cands[i]); }
                    good.Sort(delegate (Candidate a, Candidate b) { return (a.ms ?? 999999).CompareTo(b.ms ?? 999999); });
                    int showBad = bad.Count > 8 ? 8 : bad.Count;
                    int hiddenBad = bad.Count - showBad;
                    List<Candidate> shown = new List<Candidate>();
                    shown.AddRange(good); for (int i = 0; i < showBad; i++) shown.Add(bad[i]);
                    // 若当前固定的 IP 不在展示集合里（例如已失效且排在后面），也补进来
                    if (!string.IsNullOrEmpty(d.pinnedIp))
                    {
                        bool inShown = false;
                        for (int i = 0; i < shown.Count; i++) if (shown[i].ip == d.pinnedIp) inShown = true;
                        if (!inShown)
                        {
                            for (int i = 0; i < bad.Count; i++) if (bad[i].ip == d.pinnedIp) { shown.Add(bad[i]); hiddenBad = bad.Count - showBad - 1; if (hiddenBad < 0) hiddenBad = 0; break; }
                        }
                    }

                    int cols = cw >= 720f ? 2 : 1;
                    if (shown.Exists(cand => cand.ip.Length > 27) && cw < 950f) cols = 1;
                    float cgap = 10f, ccw = (cw - cgap * (cols - 1)) / cols, cch = 84f;
                    for (int i = 0; i < shown.Count; i++)
                    {
                        Candidate c = shown[i];
                        int col = i % cols, row = i / cols;
                        float bx = x0 + col * (ccw + cgap), by = y + row * (cch + cgap);
                        RectangleF r = new RectangleF(bx, by, ccw, cch);
                        bool isSel = !string.IsNullOrEmpty(d.pinnedIp) && c.ip == d.pinnedIp;
                        bool hov = hoverKey == "pin:" + host + "|" + c.ip;

                        Color fill, border;
                        float bw;
                        if (isSel) { fill = P.AccBg; border = P.Acc; bw = 1.6f; }
                        else if (c.ok) { fill = P.Panel; border = hov ? P.Acc : P.Line; bw = 1f; }
                        else { fill = P.BadCard; border = P.BadLine; bw = 1f; }
                        Gfx.FillRoundBorder(g, r, 11f, fill, border, bw);
                        if (isSel)
                        {
                            using (var clipPath = Gfx.Round(r, 11f))
                            {
                                Region oldR = g.Clip; g.SetClip(clipPath);
                                g.FillRectangle(Gfx.B(P.Acc), bx, by, 3.5f, cch);
                                g.Clip = oldR;
                            }
                        }

                        // 第一行
                        DrawAddress(g, c.ip, fMonoCard, c.ok ? P.Txt : P.BadTxt, bx + 15f, by + 10f, ccw - 92f);
                        if (c.ok) DrawTagR(g, "有效", bx + ccw - 12f, by + 11f, P.OkTxt, P.OkBg, P.OkLine);
                        else DrawTagR(g, "无效", bx + ccw - 12f, by + 11f, P.BadTxt, P.BadBg, P.BadLine);

                        // 第二行：延迟条 + 数字
                        float barX = bx + 15f, barY = by + 38f, barH = 6f, msW = 74f;
                        float barW = ccw - 15f - 12f - msW;
                        Gfx.FillRound(g, new RectangleF(barX, barY, barW, barH), 3f, P.Track);
                        if (c.ok)
                        {
                            float pct = (float)(c.ms ?? 0) / maxMs;
                            if (pct < 0.06f) pct = 0.06f; if (pct > 1f) pct = 1f;
                            int mv = c.ms ?? 0;
                            Color bc = mv > 1000 ? P.BarSlow : (mv > 400 ? P.BarMid : P.Ok);
                            Gfx.FillRound(g, new RectangleF(barX, barY, Math.Max(barW * pct, 4f), barH), 3f, bc);
                            Gfx.TR(g, (c.ms != null ? c.ms.Value.ToString() : "-") + " ms", fMonoSm, P.OkTxt, bx + ccw - 12f, by + 31f);
                        }
                        else
                        {
                            Gfx.FillRound(g, new RectangleF(barX, barY, barW, barH), 3f, Color.FromArgb(0xEA, 0xD5, 0xD2));
                            Gfx.TR(g, "超时/失败", fTiny, P.BadTxt, bx + ccw - 12f, by + 31f);
                        }

                        // 第三行：事实 + 操作
                        string actTxt = isSel ? "✓ 当前选中" : (c.ok ? (pinning == c.ip ? "切换中…" : "设为固定") : "不可用");
                        float actW;
                        if (isSel || !c.ok) actW = Gfx.TW(g, actTxt, fTagB) + 16f;
                        else actW = Gfx.TW(g, actTxt, fSmall) + 24f;
                        float factsMaxW = ccw - 15f - 12f - actW - 10f;
                        string ff, fs;
                        if (c.ok) { fs = "综合耗时 " + (c.score ?? c.ms ?? 0) + " ms"; ff = fs + " · " + Ago(c.checkedAt); }
                        else { ff = "连续失败 " + c.failStreak + " 次（" + (c.error ?? "探测失败") + "） · " + Ago(c.checkedAt); fs = "失败 " + c.failStreak + " 次（" + (c.error ?? "探测失败") + "）"; }
                        string facts = Gfx.TW(g, ff, fSmall) <= factsMaxW ? ff : fs;
                        while (Gfx.TW(g, facts, fSmall) > factsMaxW && facts.Length > 6) facts = facts.Substring(0, facts.Length - 2);
                        Gfx.T(g, facts, fSmall, P.Dim, bx + 15f, by + 56f);

                        float ry = by + 53f;
                        if (isSel)
                        {
                            float sw2 = Gfx.TW(g, actTxt, fTagB) + 16f;
                            Gfx.FillRoundBorder(g, new RectangleF(bx + ccw - 12f - sw2, ry, sw2, 21f), 10.5f, P.AccBg, P.AccLine, 1f);
                            Gfx.T(g, actTxt, fTagB, P.AccTxt, bx + ccw - 12f - sw2 + 8f, ry + 2.5f);
                        }
                        else if (c.ok)
                        {
                            float bwd = Gfx.TW(g, actTxt, fSmall) + 22f;
                            float abx = bx + ccw - 12f - bwd;
                            bool canClick = !busy && pinning == null;
                            bool hovB = canClick && hoverKey == "pin:" + host + "|" + c.ip;
                            RectangleF rb = new RectangleF(abx, ry, bwd, 23f);
                            Gfx.FillRoundBorder(g, rb, 7f, hovB ? P.AccBg : P.Panel, hovB ? P.Acc : P.Line2, 1f);
                            Gfx.T(g, actTxt, fSmall, canClick ? P.Txt : P.Dim2, abx + 11f, ry + 3f);
                            if (canClick) AddHit(hits, abx, ry, bwd, 23f, "pin:" + host + "|" + c.ip, true);
                        }
                        else
                        {
                            float bwd = Gfx.TW(g, actTxt, fTagB) + 16f;
                            Gfx.FillRoundBorder(g, new RectangleF(bx + ccw - 12f - bwd, ry, bwd, 20f), 10f, P.BadBg, P.BadLine, 1f);
                            Gfx.T(g, actTxt, fTagB, P.BadTxt, bx + ccw - 12f - bwd + 8f, ry + 2.5f);
                        }
                    }
                    int rows = (shown.Count + cols - 1) / cols;
                    y += rows * (cch + cgap) - cgap + 10f;
                    if (hiddenBad > 0)
                    {
                        Gfx.T(g, "另有 " + hiddenBad + " 个无效候选已折叠（全部探测结果见 guard.log）", fTiny, P.Dim2, x0 + 2f, y);
                        y += 22f;
                    }
                    y += 6f;
                }

                // ---- 最近切换记录（最多 3 条）----
                List<HistoryItem> hist = new List<HistoryItem>();
                if (st.history != null)
                {
                    for (int i = st.history.Length - 1; i >= 0 && hist.Count < 3; i--)
                        if (st.history[i].host == host) hist.Add(st.history[i]);
                }
                if (hist.Count > 0)
                {
                    float rowH = 26f;
                    float boxH = hist.Count * rowH + 12f;
                    Gfx.FillRoundBorder(g, new RectangleF(x0, y, cw, boxH), 11f, P.Panel, P.Line, 1f);
                    for (int i = 0; i < hist.Count; i++)
                    {
                        HistoryItem it = hist[i];
                        float ry = y + 6f + i * rowH;
                        bool man = !string.IsNullOrEmpty(it.reason) && it.reason.IndexOf("手动", StringComparison.Ordinal) >= 0;
                        Gfx.T(g, FmtClock(it.time), fMonoSm, P.Dim, x0 + 14f, ry + 6f);
                        Gfx.Dot(g, x0 + 96f, ry + 12f, 3.5f, man ? P.Warn : P.Acc);
                        float tx = x0 + 110f;
                        if (!string.IsNullOrEmpty(it.from)) { Gfx.T(g, it.from, fMonoSm, P.Dim, tx, ry + 6f); tx += Gfx.TW(g, it.from, fMonoSm) + 6f; }
                        if (!string.IsNullOrEmpty(it.from) && !string.IsNullOrEmpty(it.to)) { Gfx.T(g, "→", fSmall, P.Dim, tx, ry + 5f); tx += Gfx.TW(g, "→", fSmall) + 6f; }
                        if (!string.IsNullOrEmpty(it.to)) { Gfx.T(g, it.to, fMonoSm, P.OkTxt, tx, ry + 6f); tx += Gfx.TW(g, it.to, fMonoSm) + 6f; }
                        if (it.ms.HasValue) { string mst = "(" + it.ms.Value + " ms)"; Gfx.T(g, mst, fTiny, P.Dim, tx, ry + 5f); tx += Gfx.TW(g, mst, fTiny) + 8f; }
                        if (!string.IsNullOrEmpty(it.reason))
                        {
                            float rw = Gfx.TW(g, it.reason, fTag) + 14f;
                            if (man) Gfx.FillRoundBorder(g, new RectangleF(tx, ry + 4f, rw, 18f), 9f, P.WarnBg, P.WarnLine, 1f);
                            else Gfx.FillRoundBorder(g, new RectangleF(tx, ry + 4f, rw, 18f), 9f, P.Bg, P.Line, 1f);
                            Gfx.T(g, it.reason, fTag, man ? P.WarnTxt : P.Dim, tx + 7f, ry + 6f);
                        }
                    }
                    y += boxH + 10f;
                }

                y += 18f;
            }

            contentH = Math.Max(sideEnd, y) + 26f;

            // ===== 顶栏（固定，不随滚动）=====
            g.ResetTransform();
            g.ScaleTransform(dpiScale, dpiScale);
            DrawTopBar(g, viewW);

            FinishPaint(g, contentH);
            base.OnPaint(e);
        }

        void DrawTopBar(Graphics g, float viewW)
        {
            // 覆盖背景
            g.FillRectangle(Gfx.B(P.Bg), 0, 0, viewW, TopH);
            g.FillRectangle(Gfx.B(P.SideBg), 0, 0, Math.Min(SideW, viewW), TopH);
            using (var pen = new Pen(P.Line, 1f))
            {
                g.DrawLine(pen, 0, TopH - 0.5f, viewW, TopH - 0.5f);
                g.DrawLine(pen, SideW + 0.5f, 0, SideW + 0.5f, TopH);
            }

            // 左：标识 + 标题
            RectangleF logo = new RectangleF(18f, 18f, 26f, 26f);
            Gfx.FillRoundBorder(g, logo, 7f, P.Ink, P.Ink, 1f);
            using (var pen = new Pen(Color.White, 2f))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new PointF[] { new PointF(24.5f, 31f), new PointF(28.8f, 35.4f), new PointF(36.5f, 26f) });
            }
            Gfx.T(g, "HTTPS 域名选路助手", fTitle, P.Txt, 53f, 9f);
            float tw = 53f + Gfx.TW(g, "HTTPS 域名选路助手", fTitle);
            string ver = "v" + (st != null && !string.IsNullOrEmpty(st.version) ? st.version : "?");
            Gfx.FillRoundBorder(g, new RectangleF(tw + 8f, 15f, Gfx.TW(g, ver, fTag) + 14f, 18f), 9f, P.Panel, P.Line, 1f);
            Gfx.T(g, ver, fTag, P.Dim, tw + 15f, 16.5f);
            Gfx.T(g, "本地 hosts 智能选路", fTiny, P.Dim2, 53f, 35f);

            // 右：状态 + 按钮
            float rx = viewW - 22f;
            float by = 15f, bh = 31f;
            string chk = busy ? "检测中…" : "立即检测";
            float bw = Gfx.TW(g, chk, fBody) + 24f;
            rx -= bw;
            DrawButton(g, fixedHits, chk, rx, by, bh, true, !busy, "check", fBody);
            rx -= 10f;
            string stTxt = "设置";
            float stw = Gfx.TW(g, stTxt, fBody) + 24f;
            rx -= stw;
            DrawButton(g, fixedHits, stTxt, rx, by, bh, false, true, "settings", fBody);
            rx -= 18f;

            if (st != null)
            {
                // 权限
                string el = st.paused ? "已暂停守护" : st.elevated ? "管理员权限" : "只读模式（无管理员权限）";
                float ew = Gfx.TW(g, el, fSmall) + 14f;
                rx -= ew;
                Gfx.Dot(g, rx + 4f, by + bh / 2f, 3.5f, st.elevated ? P.Ok : P.Bad);
                Gfx.T(g, el, fSmall, st.elevated ? P.OkTxt : P.BadTxt, rx + 14f, by + 7f);
                rx -= 16f;
                // 轮次
                string tk = "已检测 " + st.tickCount + " 轮";
                float kw = Gfx.TW(g, tk, fSmall);
                Gfx.TR(g, tk, fSmall, P.Dim, rx, by + 7f);
                rx -= kw + 16f;
                // 最近检测
                if (!string.IsNullOrEmpty(st.updatedAt))
                {
                    string ago = "最近检测 " + Ago(new DateTimeOffset(ParseIso(st.updatedAt)).ToUnixTimeMilliseconds());
                    float aw = Gfx.TW(g, ago, fSmall);
                    Gfx.TR(g, ago, fSmall, P.Dim, rx, by + 7f);
                }
            }
        }

        void FinishPaint(Graphics g, float contentH)
        {
            int need = (int)Math.Ceiling(contentH * dpiScale);
            if (AutoScrollMinSize.Height != need) AutoScrollMinSize = new Size(0, need);
        }
    }

    // ---------------- HTTP ----------------
    static class Net
    {
        public static string Get(string url, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET"; req.Timeout = timeoutMs; req.ReadWriteTimeout = timeoutMs; req.Proxy = null;
            using (HttpWebResponse r = (HttpWebResponse)req.GetResponse())
            using (Stream s = r.GetResponseStream())
            using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
                return sr.ReadToEnd();
        }
        public static string Post(string url, string json, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Headers["X-Guard-Desktop"] = "1"; req.AllowAutoRedirect = false;
            req.Method = "POST"; req.ContentType = "application/json; charset=utf-8";
            req.Timeout = timeoutMs; req.ReadWriteTimeout = timeoutMs; req.Proxy = null;
            byte[] b = Encoding.UTF8.GetBytes(json ?? "{}");
            req.ContentLength = b.Length;
            using (Stream s = req.GetRequestStream()) s.Write(b, 0, b.Length);
            try
            {
                using (HttpWebResponse r = (HttpWebResponse)req.GetResponse())
                using (Stream st = r.GetResponseStream())
                using (StreamReader sr = new StreamReader(st, Encoding.UTF8))
                    return sr.ReadToEnd();
            }
            catch (WebException we)
            {
                if (we.Response != null)
                {
                    using (Stream st = we.Response.GetResponseStream())
                    using (StreamReader sr = new StreamReader(st, Encoding.UTF8))
                        return sr.ReadToEnd();
                }
                throw;
            }
        }
        // 统一解析守护返回的 { ok:false, error:"..." }；成功返回 null
        public static string Err(string json)
        {
            try
            {
                var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
                if (d == null) return null;
                object ok, er;
                if (d.TryGetValue("ok", out ok) && ok is bool && !(bool)ok)
                    return d.TryGetValue("error", out er) && er != null ? er.ToString() : "操作失败";
            }
            catch (Exception) { }
            return null;
        }
    }

    // ---------------- 设置页数据模型（字段名与 /api/settings 返回一致） ----------------
    public class SettingsRoot
    {
        public bool ok { get; set; }
        public string version { get; set; }
        public string dir { get; set; }
        public string logFile { get; set; }
        public string configFile { get; set; }
        public bool elevated { get; set; }
        public SettingsData settings { get; set; }
        public AutoStartData autostart { get; set; }
    }
    public class SettingsData
    {
        public int intervalMs { get; set; }
        public int fastRetryMs { get; set; }
        public int netWatchMs { get; set; }
        public bool smartMode { get; set; }
        public bool ipv6 { get; set; }
        public bool autoDiscover { get; set; }
        public bool apiDiagnostics { get; set; }
        public bool proxyDiagnostics { get; set; }
        public bool autoNetworkSwitch { get; set; }
        public int dnsQueriesPerTick { get; set; }
    }
    public class AutoStartData
    {
        public bool task { get; set; }
        public bool run { get; set; }
        public string mode { get; set; }
        public bool enabled { get; set; }
    }

    // 圆角白卡片面板
    class CardPanel : Panel
    {
        public float Radius = 10f;
        public CardPanel()
        {
            BackColor = P.Panel;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            UpdateRegion();
        }
        void UpdateRegion()
        {
            if (Width > 4 && Height > 4)
            {
                Region old = Region;
                Region = new Region(Gfx.Round(new RectangleF(0, 0, Width, Height), Radius));
                if (old != null) old.Dispose();
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath gp = Gfx.Round(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), Radius))
            using (Pen pen = new Pen(P.Line, 1f))
                e.Graphics.DrawPath(pen, gp);
        }
    }

    // ---------------- 设置对话框 ----------------
    class SettingsDialog : Form
    {
        const string BaseUrl = "http://127.0.0.1:17891";
        readonly float sc;
        readonly JavaScriptSerializer js = new JavaScriptSerializer();
        SettingsRoot data;
        CheckBox cbAuto, cbNet, cbApi, cbProxy, cbDiscover, cbSmart, cbIpv6;
        RadioButton rbTask, rbRun;
        NumericUpDown nudInterval, nudRetry;
        Label lblAbout, lblStatus;
        Button btnSave, btnCancel;

        Point Pt(float x, float y) { return new Point((int)Math.Round(x * sc), (int)Math.Round(y * sc)); }
        Size S(float w, float h) { return new Size((int)Math.Round(w * sc), (int)Math.Round(h * sc)); }
        static int ClampInt(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }

        public SettingsDialog(float scale)
        {
            sc = scale;
            Text = "设置";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = P.Bg; AutoScaleMode = AutoScaleMode.None;
            ClientSize = S(620, 678);
            Font = new Font("Microsoft YaHei UI", 9f);

            Label title = new Label();
            title.Text = "设置";
            title.Font = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold);
            title.ForeColor = P.Txt; title.BackColor = P.Bg; title.AutoSize = true;
            title.Location = Pt(24, 16);
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "更改后立即生效，自动保存在安装目录的 config.json";
            sub.ForeColor = P.Dim; sub.BackColor = P.Bg; sub.AutoSize = true;
            sub.Location = Pt(26, 52);
            Controls.Add(sub);

            // ---- 卡片 A：开机自启 ----
            CardPanel cardA = new CardPanel();
            cardA.Radius = 10f * sc;
            cardA.Location = Pt(24, 82); cardA.Size = S(572, 150);
            Controls.Add(cardA);

            cbAuto = MakeCheck(cardA, "登录 Windows 时自动启动 HTTPS 域名选路助手", 20, 14);
            rbTask = MakeRadio(cardA, "计划任务（推荐）：最高权限静默启动，写 hosts 不弹 UAC", 40, 46);
            rbRun = MakeRadio(cardA, "当前用户登录启动（注册表 Run）：写 hosts 时会请求管理员权限", 40, 74);
            Label hintA = new Label();
            hintA.Text = "只保留选中的一种自启方式；卸载软件时会自动清理。";
            hintA.ForeColor = P.Dim2; hintA.BackColor = P.Panel; hintA.AutoSize = true;
            hintA.Font = new Font("Microsoft YaHei UI", 8.5f);
            hintA.Location = Pt(21, 108);
            cardA.Controls.Add(hintA);

            cbAuto.CheckedChanged += delegate { rbTask.Enabled = rbRun.Enabled = cbAuto.Checked; };

            // ---- 卡片 B：守护设置 ----
            CardPanel cardB = new CardPanel();
            cardB.Radius = 10f * sc;
            cardB.Location = Pt(24, 246); cardB.Size = S(572, 220);
            Controls.Add(cardB);

            Label l1 = MakeCardLabel(cardB, "检测周期", 20, 14);
            nudInterval = MakeNud(cardB, 20, 38, 5, 120);
            Label d1 = MakeDesc(cardB, "秒 · 每隔多久重新探测一次候选 IP 并重新选路（5–120）", 112, 42);
            Label l2 = MakeCardLabel(cardB, "加快重试间隔", 20, 78);
            nudRetry = MakeNud(cardB, 20, 102, 2, 15);
            Label d2 = MakeDesc(cardB, "秒 · 有域名没有健康 IP 时的重试频率，如校园网认证中（2–15）", 112, 106);
            cbNet = MakeCheck(cardB, "换网后重新选路", 20, 146);
            cbDiscover = MakeCheck(cardB, "自动发现 CC Switch / Claude / Codex 域名", 190, 146);

            cbSmart = MakeCheck(cardB, "智能接管（优先系统解析）", 20, 180);
            cbIpv6 = MakeCheck(cardB, "启用 IPv6 候选地址", 302, 180);

            // ---- 卡片 C：关于 ----
            CardPanel cardC = new CardPanel();
            cardC.Radius = 10f * sc;
            cardC.Location = Pt(24, 480); cardC.Size = S(572, 128);
            Controls.Add(cardC);

            lblAbout = new Label();
            lblAbout.Text = "HTTPS 域名选路助手";
            lblAbout.Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold);
            lblAbout.ForeColor = P.Txt; lblAbout.BackColor = P.Panel; lblAbout.AutoSize = true;
            lblAbout.Location = Pt(20, 14);
            cardC.Controls.Add(lblAbout);

            cbApi = MakeCheck(cardC, "API 响应检测（不发密钥）", 20, 49);
            cbProxy = MakeCheck(cardC, "同时测试本机代理", 302, 49);
            cbApi.CheckedChanged += delegate { cbProxy.Enabled = cbApi.Checked; };

            lblStatus = new Label();
            lblStatus.Text = "正在读取守护状态…";
            lblStatus.ForeColor = P.Dim2; lblStatus.BackColor = P.Panel;
            lblStatus.Font = new Font("Microsoft YaHei UI", 8.5f);
            lblStatus.Location = Pt(21, 84); lblStatus.Size = S(532, 40);
            cardC.Controls.Add(lblStatus);

            // ---- 底部按钮 ----
            btnSave = new Button();
            btnSave.Text = "保存"; btnSave.Size = S(104, 34); btnSave.Location = Pt(492, 626);
            btnSave.BackColor = P.Ink; btnSave.ForeColor = Color.White; btnSave.FlatStyle = FlatStyle.Flat;
            btnSave.FlatAppearance.BorderSize = 0;
            btnSave.Click += delegate { SaveAll(); };
            Controls.Add(btnSave);

            btnCancel = new Button();
            btnCancel.Text = "取消"; btnCancel.Size = S(88, 34); btnCancel.Location = Pt(394, 626);
            btnCancel.BackColor = P.Panel; btnCancel.ForeColor = P.Txt; btnCancel.FlatStyle = FlatStyle.Flat;
            btnCancel.FlatAppearance.BorderColor = P.Line2;
            btnCancel.DialogResult = DialogResult.Cancel;
            Controls.Add(btnCancel);

            AcceptButton = btnSave; CancelButton = btnCancel;
            LoadSettings();
        }

        CheckBox MakeCheck(Control parent, string text, float x, float y)
        {
            CheckBox cb = new CheckBox();
            cb.Text = text;
            cb.AutoSize = true;
            cb.ForeColor = P.Txt; cb.BackColor = P.Panel;
            cb.Location = Pt(x, y);
            parent.Controls.Add(cb);
            return cb;
        }
        RadioButton MakeRadio(Control parent, string text, float x, float y)
        {
            RadioButton rb = new RadioButton();
            rb.Text = text;
            rb.AutoSize = true;
            rb.ForeColor = P.Txt; rb.BackColor = P.Panel;
            rb.Location = Pt(x, y);
            parent.Controls.Add(rb);
            return rb;
        }
        Label MakeCardLabel(Control parent, string text, float x, float y)
        {
            Label l = new Label();
            l.Text = text;
            l.ForeColor = P.Txt; l.BackColor = P.Panel; l.AutoSize = true;
            l.Location = Pt(x, y);
            parent.Controls.Add(l);
            return l;
        }
        Label MakeDesc(Control parent, string text, float x, float y)
        {
            Label l = new Label();
            l.Text = text;
            l.ForeColor = P.Dim; l.BackColor = P.Panel;
            l.Font = new Font("Microsoft YaHei UI", 8.5f);
            l.AutoSize = true;
            l.Location = Pt(x, y);
            parent.Controls.Add(l);
            return l;
        }
        NumericUpDown MakeNud(Control parent, float x, float y, int min, int max)
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min; n.Maximum = max; n.DecimalPlaces = 0;
            n.Location = Pt(x, y); n.Size = S(82, 27);
            n.BackColor = P.Panel; n.ForeColor = P.Txt;
            n.BorderStyle = BorderStyle.FixedSingle;
            n.Font = new Font("Microsoft YaHei UI", 10f);
            n.TextAlign = HorizontalAlignment.Center;
            parent.Controls.Add(n);
            return n;
        }

        void LoadSettings()
        {
            try
            {
                string raw = Net.Get(BaseUrl + "/api/settings", 8000);
                data = js.Deserialize<SettingsRoot>(raw);
                if (data == null || !data.ok || data.settings == null) throw new Exception("返回数据异常");
                nudInterval.Value = ClampInt((int)Math.Round(data.settings.intervalMs / 1000.0), 5, 120);
                nudRetry.Value = ClampInt((int)Math.Round(data.settings.fastRetryMs / 1000.0), 2, 15);
                cbNet.Checked = data.settings.autoNetworkSwitch;
                cbDiscover.Checked = data.settings.autoDiscover;
                cbSmart.Checked = data.settings.smartMode;
                cbIpv6.Checked = data.settings.ipv6;
                cbApi.Checked = data.settings.apiDiagnostics;
                cbProxy.Checked = data.settings.proxyDiagnostics;
                cbProxy.Enabled = cbApi.Checked;
                bool auto = data.autostart != null && data.autostart.enabled;
                bool runMode = data.autostart != null && data.autostart.mode == "run";
                cbAuto.Checked = auto;
                rbRun.Checked = runMode; rbTask.Checked = !runMode;
                rbTask.Enabled = rbRun.Enabled = auto;
                lblAbout.Text = "HTTPS 域名选路助手  v" + (data.version ?? "?");
                lblStatus.Text = "守护状态：在线" + (data.elevated ? " · 管理员权限" : " · 只读模式（无管理员权限）")
                    + "\r\n安装目录：" + (data.dir ?? "-");
                btnSave.Enabled = true;
            }
            catch (Exception ex)
            {
                data = null;
                lblStatus.Text = "无法连接守护进程（127.0.0.1:17891）：" + ex.Message;
                btnSave.Enabled = false;
            }
        }

        void SaveAll()
        {
            if (data == null) { Close(); return; }
            try
            {
                Cursor = Cursors.WaitCursor;
                Application.DoEvents();
                Dictionary<string, object> patch = new Dictionary<string, object>();
                patch["intervalMs"] = (int)nudInterval.Value * 1000;
                patch["fastRetryMs"] = (int)nudRetry.Value * 1000;
                patch["autoNetworkSwitch"] = cbNet.Checked;
                patch["autoDiscover"] = cbDiscover.Checked;
                patch["smartMode"] = cbSmart.Checked;
                patch["ipv6"] = cbIpv6.Checked;
                patch["apiDiagnostics"] = cbApi.Checked;
                patch["proxyDiagnostics"] = cbProxy.Checked;
                string r1 = Net.Post(BaseUrl + "/api/settings", js.Serialize(patch), 10000);
                string e1 = Net.Err(r1);
                if (e1 != null) throw new Exception(e1);

                bool wantAuto = cbAuto.Checked;
                string wantMode = rbRun.Checked ? "run" : "task";
                bool curAuto = data.autostart != null && data.autostart.enabled;
                string curMode = data.autostart != null ? data.autostart.mode : "off";
                if (wantAuto != curAuto || (wantAuto && wantMode != curMode))
                {
                    Dictionary<string, object> ap = new Dictionary<string, object>();
                    ap["enabled"] = wantAuto;
                    ap["mode"] = wantMode;
                    string r2 = Net.Post(BaseUrl + "/api/autostart", js.Serialize(ap), 20000);
                    string e2 = Net.Err(r2);
                    if (e2 != null) throw new Exception(e2);
                }
                Cursor = Cursors.Default;
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                Cursor = Cursors.Default;
                MessageBox.Show(this, "保存失败：" + ex.Message, "HTTPS 域名选路助手", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    // ---------------- 添加域名对话框 ----------------
    class AddDomainDialog : Form
    {
        readonly TextBox tb = new TextBox();
        public string Host = null;

        public AddDomainDialog(float sc)
        {
            Text = "添加监控域名";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = P.Bg;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size((int)(430 * sc), (int)(168 * sc));
            Font = new Font("Microsoft YaHei UI", 9f);

            Label title = new Label();
            title.Text = "添加要监控的域名";
            title.Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold);
            title.ForeColor = P.Txt; title.BackColor = P.Bg; title.AutoSize = true;
            title.Location = new Point((int)(20 * sc), (int)(16 * sc));
            Controls.Add(title);

            Label hint = new Label();
            hint.Text = "只填域名，例如 api.example.com（不要带 https:// 和路径）";
            hint.ForeColor = P.Dim; hint.BackColor = P.Bg; hint.AutoSize = true;
            hint.Location = new Point((int)(21 * sc), (int)(48 * sc));
            Controls.Add(hint);

            tb.Location = new Point((int)(21 * sc), (int)(74 * sc));
            tb.Size = new Size((int)(388 * sc), (int)(26 * sc));
            tb.BackColor = P.Panel; tb.ForeColor = P.Txt;
            tb.BorderStyle = BorderStyle.FixedSingle;
            tb.TextChanged += delegate { };
            Controls.Add(tb);

            Button ok = new Button();
            ok.Text = "添加"; ok.Size = new Size((int)(84 * sc), (int)(30 * sc));
            ok.Location = new Point((int)(325 * sc), (int)(118 * sc));
            ok.BackColor = P.Ink; ok.ForeColor = Color.White; ok.FlatStyle = FlatStyle.Flat;
            ok.FlatAppearance.BorderSize = 0;
            ok.Click += delegate
            {
                string h = tb.Text.Trim().ToLowerInvariant();
                h = h.Replace("https://", "").Replace("http://", "");
                int slash = h.IndexOf('/'); if (slash >= 0) h = h.Substring(0, slash);
                if (h.Length == 0) { MessageBox.Show(this, "请输入域名", "HTTPS 域名选路助手", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                Host = h;
                DialogResult = DialogResult.OK;
            };
            Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = "取消"; cancel.Size = new Size((int)(84 * sc), (int)(30 * sc));
            cancel.Location = new Point((int)(231 * sc), (int)(118 * sc));
            cancel.BackColor = P.Panel; cancel.ForeColor = P.Txt; cancel.FlatStyle = FlatStyle.Flat;
            cancel.FlatAppearance.BorderColor = P.Line2;
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = ok; CancelButton = cancel;
        }
        protected override void OnShown(EventArgs e) { base.OnShown(e); tb.Focus(); }
    }

    // ---------------- 主窗口 ----------------
    class MainForm : Form
    {
        const string BaseUrl = "http://127.0.0.1:17891";
        readonly Board board = new Board();
        readonly Timer timer = new Timer();
        readonly JavaScriptSerializer js = new JavaScriptSerializer();
        TaskScheduler uiSched;
        float uiScale = 1f;
        bool refreshing;
        bool busy;
        string pinning;
        ToolStripItem pauseItem, checkItem;
        bool paused, exiting;
        NotifyIcon tray;
        ContextMenuStrip trayMenu;
        Icon appIcon;
        bool reallyExit;
        bool trayTipShown;

        public MainForm()
        {
            Text = "HTTPS 域名选路助手";
            AutoScaleMode = AutoScaleMode.None;
            BackColor = P.Bg;
            ClientSize = new Size(1200, 840);
            MinimumSize = new Size(900, 620);
            StartPosition = FormStartPosition.CenterScreen;
            board.Dock = DockStyle.Fill;
            Controls.Add(board);
            board.CheckClicked += delegate { DoCheck(); };
            board.PinClicked += delegate (string h, string ip) { DoPin(h, ip); };
            board.AutoClicked += delegate (string h) { DoAuto(h); };
            board.EnableClicked += delegate (string h, bool en) { DoEnable(h, en); };
            board.RemoveDomainClicked += delegate (string h) { DoRemove(h); };
            board.AddDomainClicked += delegate { ShowAddDialog(); };
            board.SettingsClicked += delegate { ShowSettings(); };
            timer.Interval = 1500;
            timer.Tick += delegate { if (!busy && pinning == null) RefreshAsync(); };
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            try
            {
                using (Graphics g = CreateGraphics()) uiScale = g.DpiX / 96f;
                if (uiScale <= 0.5f || uiScale >= 4f) uiScale = 1f;
                Rectangle wa = Screen.FromControl(this).WorkingArea;
                int cw2 = Math.Min((int)(1200 * uiScale), wa.Width - 40);
                int ch2 = Math.Min((int)(840 * uiScale), wa.Height - 90);
                ClientSize = new Size(cw2, ch2);
                MinimumSize = new Size((int)(900 * uiScale), (int)(620 * uiScale));
                StartPosition = FormStartPosition.Manual;
                Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + (wa.Height - Height) / 2);
            }
            catch (Exception) { }
            uiSched = TaskScheduler.FromCurrentSynchronizationContext();
            RefreshAsync();
            timer.Start();
            SetupTray();
        }

        void SetupTray()
        {
            try
            {
                appIcon = AppIcon.Make(32);
                Icon = appIcon;
                trayMenu = new ContextMenuStrip();
                trayMenu.Items.Add("打开主界面", null, delegate { ShowFromTray(); });
                checkItem = trayMenu.Items.Add("立即检测", null, delegate { if (!busy && pinning == null) DoCheck(); });
                pauseItem = trayMenu.Items.Add("暂停守护", null, delegate {
                    PostAction(paused ? "/api/resume" : "/api/pause", "{}", "操作失败", true);
                });
                trayMenu.Items.Add("设置", null, delegate { ShowFromTray(); ShowSettings(); });
                trayMenu.Items.Add(new ToolStripSeparator());
                trayMenu.Items.Add("退出界面（后台继续守护）", null, delegate { reallyExit = true; Close(); });
                trayMenu.Items.Add("完全退出（停止守护并清理 hosts）", null, delegate { ExitAll(); });
                tray = new NotifyIcon();
                tray.Icon = appIcon;
                tray.Text = "HTTPS 域名选路助手";
                tray.ContextMenuStrip = trayMenu;
                tray.Visible = true;
                tray.DoubleClick += delegate { ShowFromTray(); };
            }
            catch (Exception ex)
            {
                try { System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ccguard_ui_tray.log"), DateTime.Now.ToString("s") + " tray error: " + ex + "\r\n"); }
                catch (Exception) { }
            }
        }

        void ExitAll()
        {
            if (exiting) return;
            exiting = true;
            trayMenu.Enabled = false;
            Task.Run(delegate { return Net.Post(BaseUrl + "/api/shutdown", "{}", 20000); }).ContinueWith(delegate (Task<string> t)
            {
                try
                {
                    var reply = js.Deserialize<Dictionary<string,object>>(t.Result);
                    if (!(bool)reply["ok"]) throw new Exception(ExtractErr(t.Result));
                    reallyExit = true;
                    Close();
                }
                catch (Exception ex)
                {
                    exiting = false;
                    trayMenu.Enabled = true;
                    ShowErr("无法确认后台已退出。" + ex.GetBaseException().Message);
                }
            }, uiSched);
        }

        public void ShowFromTray()
        {
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // 关窗（× / Alt+F4）一律最小化到托盘，后台守护不受影响；
            // 只有托盘菜单“退出界面”才真正关闭窗口；系统关机/任务管理器结束则放行
            if (!reallyExit && tray != null && e.CloseReason != CloseReason.WindowsShutDown && e.CloseReason != CloseReason.TaskManagerClosing)
            {
                e.Cancel = true;
                Hide();
                if (!trayTipShown)
                {
                    trayTipShown = true;
                    try { tray.ShowBalloonTip(2500, "HTTPS 域名选路助手", "已最小化到系统托盘，后台继续守护。双击托盘图标可重新打开。", ToolTipIcon.Info); }
                    catch (Exception) { }
                }
                return;
            }
            if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
            base.OnFormClosing(e);
        }

        void ShowSettings()
        {
            using (var dlg = new SettingsDialog(uiScale))
            {
                dlg.ShowDialog(this);
            }
            RefreshAsync();
        }

        void RefreshAsync()
        {
            if (refreshing) return;
            refreshing = true;
            Task.Run(delegate { return Net.Get(BaseUrl + "/api/state", 6000); }).ContinueWith(delegate (Task<string> t)
            {
                refreshing = false;
                if (t.IsFaulted || t.IsCanceled)
                {
                    Exception ex = t.Exception != null ? t.Exception.GetBaseException() : null;
                    board.SetState(null, ex != null ? ex.Message : "连接失败");
                }
                else
                {
                    try
                    {
                        RootState s = js.Deserialize<RootState>(t.Result);
                        paused = s.paused;
                        if (pauseItem != null) pauseItem.Text = paused ? "恢复守护" : "暂停守护";
                        if (checkItem != null) checkItem.Enabled = !paused;
                        if (tray != null) tray.Text = paused ? "HTTPS 域名选路助手（已暂停）" : "HTTPS 域名选路助手";
                        board.SetState(s, null);
                    }
                    catch (Exception ex) { board.SetState(null, "状态解析失败：" + ex.Message); }
                }
            }, uiSched);
        }

        void SetBusy(bool b, string pin) { busy = b; pinning = pin; board.SetBusy(b, pin); }

        string ExtractErr(string json)
        {
            try
            {
                var d = js.Deserialize<Dictionary<string, object>>(json);
                if (d == null) return null;
                object ok, er;
                if (d.TryGetValue("ok", out ok) && ok is bool && !(bool)ok)
                    return d.TryGetValue("error", out er) && er != null ? er.ToString() : "未知错误";
            }
            catch (Exception) { }
            return null;
        }

        void PostAction(string path, string json, string failPrefix, bool useBusy)
        {
            if (useBusy) { if (busy) return; SetBusy(true, null); }
            Task.Run(delegate { return Net.Post(BaseUrl + path, json, 60000); }).ContinueWith(delegate (Task<string> t)
            {
                if (useBusy) SetBusy(false, null);
                if (t.IsFaulted) ShowErr(failPrefix + "：" + t.Exception.GetBaseException().Message);
                else { string er = ExtractErr(t.Result); if (er != null) ShowErr(failPrefix + "：" + er); }
                RefreshAsync();
            }, uiSched);
        }

        void DoCheck() { PostAction("/api/check", "{}", "检测失败", true); }

        void DoPin(string host, string ip)
        {
            if (busy || host == null) return;
            SetBusy(true, ip);
            string body = "{\"host\":" + js.Serialize(host) + ",\"ip\":" + js.Serialize(ip) + "}";
            Task.Run(delegate { return Net.Post(BaseUrl + "/api/pin", body, 60000); }).ContinueWith(delegate (Task<string> t)
            {
                SetBusy(false, null);
                if (t.IsFaulted) ShowErr("设置失败：" + t.Exception.GetBaseException().Message);
                else { string er = ExtractErr(t.Result); if (er != null) ShowErr("设置失败：" + er); }
                RefreshAsync();
            }, uiSched);
        }

        void DoAuto(string host)
        {
            PostAction("/api/auto", "{\"host\":" + js.Serialize(host ?? "") + "}", "操作失败", true);
        }

        void DoEnable(string host, bool enabled)
        {
            PostAction("/api/domain/enable", "{\"host\":" + js.Serialize(host) + ",\"enabled\":" + (enabled ? "true" : "false") + "}", "切换监控失败", false);
        }

        void DoRemove(string host)
        {
            DialogResult r = MessageBox.Show(this, "从监控列表移除 " + host + "？（同时会从 hosts 移除它的固定映射）", "HTTPS 域名选路助手", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (r != DialogResult.OK) return;
            PostAction("/api/domains/remove", "{\"host\":" + js.Serialize(host) + "}", "移除失败", false);
        }

        void ShowAddDialog()
        {
            using (var dlg = new AddDomainDialog(uiScale))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || string.IsNullOrEmpty(dlg.Host)) return;
                PostAction("/api/domains/add", "{\"host\":" + js.Serialize(dlg.Host) + "}", "添加失败", false);
            }
        }

        void ShowErr(string msg) { MessageBox.Show(this, msg, "HTTPS 域名选路助手", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    static class Program
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main()
        {
            try { SetProcessDPIAware(); } catch (Exception) { }
            ServicePointManager.Expect100Continue = false;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            using (var activate = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset,
                @"Local\CCSwitchIpGuardUi.Activate", out first))
            {
                if (!first) { activate.Set(); return; }
                if (System.Diagnostics.Process.GetProcessesByName("CCSwitchIpGuard").Length == 0)
                {
                    try
                    {
                        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(Application.StartupPath,"CCSwitchIpGuard.exe"), "--silent");
                        start.UseShellExecute = true;
                        start.Verb = "runas";
                        start.WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden;
                        System.Diagnostics.Process.Start(start);
                    }
                    catch (Exception ex) { MessageBox.Show("后台未启动。" + ex.Message); return; }
                }
                using (var form = new MainForm())
                using (var wake = new Timer())
                {
                    wake.Interval = 300;
                    wake.Tick += delegate { if (activate.WaitOne(0)) form.ShowFromTray(); };
                    wake.Start();
                    Application.Run(form);
                }
            }
        }
    }
}