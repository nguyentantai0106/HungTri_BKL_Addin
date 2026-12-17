using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HungTri.BklAddin.UI
{
    public class ThemePalette
    {
        public bool IsDark { get; set; }
        public Color WindowBg { get; set; }
        public Color TitleBarBg { get; set; }
        public Color SidebarBg { get; set; }
        public Color CardBg { get; set; }
        public Color CardHeaderBg { get; set; }
        public Color CardBorder { get; set; }
        public Color InputBg { get; set; }
        public Color InputBorder { get; set; }
        public Color GridBg { get; set; }
        public Color GridHeaderBg { get; set; }
        public Color GridHeaderFg { get; set; }
        public Color GridRowBg { get; set; }
        public Color GridRowAlt { get; set; }
        public Color GridSelectBg { get; set; }
        public Color GridSelectFg { get; set; }
        public Color PrimaryBlue { get; set; }
        public Color PrimaryBlueHover { get; set; }
        public Color SecondaryBtnBg { get; set; }
        public Color SecondaryBtnHover { get; set; }
        public Color SecondaryBtnFg { get; set; }
        public Color AccentCyan { get; set; }
        public Color AccentGreen { get; set; }
        public Color AccentOrange { get; set; }
        public Color AccentYellow { get; set; }
        public Color TextPrimary { get; set; }
        public Color TextMuted { get; set; }
        public Color NavActiveBg { get; set; }
        public Color NavHoverBg { get; set; }
        public Color NavActiveBar { get; set; }
        public Color NavActiveFg { get; set; }
        public Color WarnMissingBg { get; set; }
        public Color WarnMissingFg { get; set; }
        public Color WarnMismatchBg { get; set; }
        public Color WarnMismatchFg { get; set; }
        public Color EditedBg { get; set; }
        public Color EditedFg { get; set; }
        public Color StatusBarBg { get; set; }
        public Color StatusBarFg { get; set; }
    }

    public static class ThemeManager
    {
        public static readonly Color BrandNavy = Color.FromArgb(38, 43, 133); // #262B85 Hung Tri

        public static readonly ThemePalette LightBlueWhite = new ThemePalette
        {
            IsDark = false,
            WindowBg = Color.FromArgb(241, 245, 251),        // #F1F5FB soft cool white
            TitleBarBg = Color.FromArgb(38, 43, 133),        // #262B85 Hung Tri signature blue
            SidebarBg = Color.FromArgb(255, 255, 255),       // Pure white sidebar
            CardBg = Color.FromArgb(255, 255, 255),          // Pure white cards
            CardHeaderBg = Color.FromArgb(237, 243, 252),    // #EDF3FC crisp light blue header band
            CardBorder = Color.FromArgb(211, 222, 238),      // #D3DEEE subtle blue-gray border
            InputBg = Color.FromArgb(248, 250, 254),
            InputBorder = Color.FromArgb(186, 202, 226),
            GridBg = Color.FromArgb(255, 255, 255),
            GridHeaderBg = Color.FromArgb(38, 43, 133),      // Hung Tri Navy header
            GridHeaderFg = Color.White,
            GridRowBg = Color.White,
            GridRowAlt = Color.FromArgb(246, 249, 254),
            GridSelectBg = Color.FromArgb(219, 234, 254),
            GridSelectFg = Color.FromArgb(24, 34, 88),
            PrimaryBlue = Color.FromArgb(37, 99, 235),       // #2563EB vibrant blue
            PrimaryBlueHover = Color.FromArgb(29, 78, 216),
            SecondaryBtnBg = Color.FromArgb(238, 244, 255),
            SecondaryBtnHover = Color.FromArgb(219, 234, 254),
            SecondaryBtnFg = Color.FromArgb(30, 58, 138),
            AccentCyan = Color.FromArgb(2, 132, 199),        // #0284C7
            AccentGreen = Color.FromArgb(13, 148, 136),      // #0D9488
            AccentOrange = Color.FromArgb(234, 88, 12),      // #EA580C
            AccentYellow = Color.FromArgb(180, 83, 9),       // Deep amber for contrast on light
            TextPrimary = Color.FromArgb(20, 30, 56),
            TextMuted = Color.FromArgb(95, 110, 138),
            NavActiveBg = Color.FromArgb(232, 240, 254),
            NavHoverBg = Color.FromArgb(243, 247, 254),
            NavActiveBar = Color.FromArgb(38, 43, 133),
            NavActiveFg = Color.FromArgb(38, 43, 133),
            WarnMissingBg = Color.FromArgb(254, 226, 226),
            WarnMissingFg = Color.FromArgb(153, 27, 27),
            WarnMismatchBg = Color.FromArgb(254, 243, 199),
            WarnMismatchFg = Color.FromArgb(146, 64, 14),
            EditedBg = Color.FromArgb(209, 250, 229),
            EditedFg = Color.FromArgb(6, 95, 70),
            StatusBarBg = Color.FromArgb(38, 43, 133),
            StatusBarFg = Color.White
        };

        public static readonly ThemePalette PureBlackDark = new ThemePalette
        {
            IsDark = true,
            WindowBg = Color.FromArgb(0, 0, 0),              // #000000 Pure Pitch Black
            TitleBarBg = Color.FromArgb(8, 8, 10),           // #08080A
            SidebarBg = Color.FromArgb(7, 7, 9),             // #070709
            CardBg = Color.FromArgb(14, 15, 18),             // #0E0F12 sleek obsidian card
            CardHeaderBg = Color.FromArgb(21, 23, 29),       // #15171D subtle elevated header
            CardBorder = Color.FromArgb(42, 45, 56),         // #2A2D38 crisp thin border
            InputBg = Color.FromArgb(6, 6, 8),               // #060608
            InputBorder = Color.FromArgb(56, 60, 74),
            GridBg = Color.FromArgb(6, 6, 8),
            GridHeaderBg = Color.FromArgb(22, 25, 34),
            GridHeaderFg = Color.FromArgb(96, 165, 250),     // #60A5FA crisp blue text
            GridRowBg = Color.FromArgb(12, 13, 16),
            GridRowAlt = Color.FromArgb(18, 20, 25),
            GridSelectBg = Color.FromArgb(37, 99, 235),
            GridSelectFg = Color.White,
            PrimaryBlue = Color.FromArgb(59, 130, 246),      // #3B82F6
            PrimaryBlueHover = Color.FromArgb(96, 165, 250),
            SecondaryBtnBg = Color.FromArgb(24, 27, 36),
            SecondaryBtnHover = Color.FromArgb(36, 40, 54),
            SecondaryBtnFg = Color.FromArgb(226, 232, 240),
            AccentCyan = Color.FromArgb(56, 189, 248),       // #38BDF8
            AccentGreen = Color.FromArgb(16, 185, 129),      // #10B981
            AccentOrange = Color.FromArgb(249, 115, 22),     // #F97316
            AccentYellow = Color.FromArgb(250, 204, 21),     // #FACC15
            TextPrimary = Color.FromArgb(244, 246, 250),
            TextMuted = Color.FromArgb(152, 160, 178),
            NavActiveBg = Color.FromArgb(24, 28, 38),
            NavHoverBg = Color.FromArgb(18, 20, 26),
            NavActiveBar = Color.FromArgb(59, 130, 246),
            NavActiveFg = Color.White,
            WarnMissingBg = Color.FromArgb(62, 16, 20),
            WarnMissingFg = Color.FromArgb(254, 202, 202),
            WarnMismatchBg = Color.FromArgb(58, 42, 10),
            WarnMismatchFg = Color.FromArgb(254, 240, 138),
            EditedBg = Color.FromArgb(10, 52, 38),
            EditedFg = Color.FromArgb(167, 243, 208),
            StatusBarBg = Color.FromArgb(10, 11, 14),
            StatusBarFg = Color.FromArgb(180, 190, 210)
        };

        public static ThemePalette Current = LightBlueWhite;

        public static bool LoadSavedDarkPref()
        {
            try
            {
                string path = GetPrefPath();
                if (File.Exists(path))
                {
                    string txt = File.ReadAllText(path).Trim();
                    return string.Equals(txt, "DARK", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { }
            return false; // Default: White & Blue Hung Tri
        }

        public static void SaveDarkPref(bool isDark)
        {
            try
            {
                string path = GetPrefPath();
                string dir = Path.GetDirectoryName(path);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, isDark ? "DARK" : "LIGHT");
            }
            catch { }
        }

        private static string GetPrefPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(Path.Combine(appData, "HungTri_BKL"), "theme.cfg");
        }

        public static GraphicsPath CreateRoundRect(Rectangle rect, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int r = Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2);
            int d = r * 2;
            if (d <= 0)
            {
                path.AddRectangle(rect);
                return path;
            }
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        // Windows 11 native smooth DWM rounded corners (silently ignored on Windows 10)
        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static void TryApplyNativeRoundedCorners(IntPtr hwnd, bool rounded)
        {
            try
            {
                int preference = rounded ? 2 : 1; // DWMWCP_ROUND = 2, DWMWCP_DONOTROUND = 1
                DwmSetWindowAttribute(hwnd, 33, ref preference, sizeof(int));
            }
            catch { }
        }
    }

    public class RoundedCardPanel : Panel
    {
        public int CornerRadius { get; set; }
        public Color FillColor { get; set; }
        public Color BorderColor { get; set; }

        public RoundedCardPanel()
        {
            CornerRadius = 12;
            FillColor = ThemeManager.Current.CardBg;
            BorderColor = ThemeManager.Current.CardBorder;
            this.DoubleBuffered = true;
            this.BackColor = FillColor;
            this.Padding = new Padding(10);
            this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public void ApplyPalette(ThemePalette p)
        {
            FillColor = p.CardBg;
            BorderColor = p.CardBorder;
            this.BackColor = p.CardBg;
            this.Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color parentBg = this.Parent != null ? this.Parent.BackColor : ThemeManager.Current.WindowBg;
            if (parentBg == Color.Transparent) parentBg = ThemeManager.Current.WindowBg;
            g.Clear(parentBg);

            Rectangle rect = new Rectangle(0, 0, this.Width - 1, this.Height - 1);
            using (GraphicsPath path = ThemeManager.CreateRoundRect(rect, CornerRadius))
            using (SolidBrush brush = new SolidBrush(FillColor))
            using (Pen pen = new Pen(BorderColor, 1.0f))
            {
                g.FillPath(brush, path);
                g.DrawPath(pen, path);
            }
        }
    }

    public class RoundedButton : Button
    {
        public int CornerRadius { get; set; }
        public Color NormalColor { get; set; }
        public Color HoverColor { get; set; }
        public Color BorderCol { get; set; }
        public bool DrawBorder { get; set; }
        private bool _isHovered = false;

        public RoundedButton()
        {
            CornerRadius = 8;
            NormalColor = ThemeManager.Current.PrimaryBlue;
            HoverColor = ThemeManager.Current.PrimaryBlueHover;
            BorderCol = ThemeManager.Current.CardBorder;
            DrawBorder = false;
            this.FlatStyle = FlatStyle.Flat;
            this.FlatAppearance.BorderSize = 0;
            this.BackColor = Color.Transparent;
            this.ForeColor = Color.White;
            this.Font = new Font("Segoe UI", 8.75f, FontStyle.Bold);
            this.Cursor = Cursors.Hand;
            this.DoubleBuffered = true;
            this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { if (this.Enabled) { _isHovered = true; this.Invalidate(); } base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _isHovered = false; this.Invalidate(); base.OnMouseLeave(e); }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            this.Cursor = this.Enabled ? Cursors.Hand : Cursors.Default;
            if (!this.Enabled) _isHovered = false;
            this.Invalidate();
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            Graphics g = pevent.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            ThemePalette p = ThemeManager.Current;
            Color bgParent = this.Parent != null ? this.Parent.BackColor : p.CardBg;
            if (bgParent == Color.Transparent) bgParent = p.CardBg;
            g.Clear(bgParent);

            Rectangle rect = new Rectangle(1, 1, this.Width - 3, this.Height - 3);
            Color fill;
            Color textCol;
            Color bCol;
            bool drawB;

            if (!this.Enabled)
            {
                fill = p.IsDark ? Color.FromArgb(18, 20, 26) : Color.FromArgb(232, 237, 246);
                textCol = p.IsDark ? Color.FromArgb(78, 86, 104) : Color.FromArgb(148, 160, 182);
                bCol = p.IsDark ? Color.FromArgb(32, 36, 46) : Color.FromArgb(212, 220, 234);
                drawB = true;
            }
            else
            {
                fill = _isHovered ? HoverColor : NormalColor;
                textCol = this.ForeColor;
                bCol = BorderCol;
                drawB = DrawBorder;
            }

            using (GraphicsPath path = ThemeManager.CreateRoundRect(rect, CornerRadius))
            using (SolidBrush br = new SolidBrush(fill))
            {
                g.FillPath(br, path);
                if (drawB)
                {
                    using (Pen pen = new Pen(bCol, 1.0f))
                    {
                        g.DrawPath(pen, path);
                    }
                }
            }

            TextRenderer.DrawText(
                g,
                this.Text,
                this.Font,
                rect,
                textCol,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    public class ViewTabButton : Button
    {
        public bool IsActive { get; set; }
        private bool _hover = false;

        public ViewTabButton()
        {
            this.FlatStyle = FlatStyle.Flat;
            this.FlatAppearance.BorderSize = 0;
            this.Height = 30;
            this.Cursor = Cursors.Hand;
            this.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; this.Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; this.Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            ThemePalette p = ThemeManager.Current;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color parentBg = this.Parent != null ? this.Parent.BackColor : p.WindowBg;
            if (parentBg == Color.Transparent) parentBg = p.WindowBg;
            g.Clear(parentBg);

            Rectangle rect = new Rectangle(1, 1, this.Width - 3, this.Height - 3);
            Color fill;
            Color fg;
            if (IsActive)
            {
                fill = p.IsDark ? p.PrimaryBlue : ThemeManager.BrandNavy;
                fg = Color.White;
            }
            else if (_hover)
            {
                fill = p.SecondaryBtnHover;
                fg = p.TextPrimary;
            }
            else
            {
                fill = p.IsDark ? Color.FromArgb(18, 20, 26) : Color.FromArgb(232, 238, 249);
                fg = p.TextMuted;
            }

            using (GraphicsPath path = ThemeManager.CreateRoundRect(rect, 8))
            using (SolidBrush br = new SolidBrush(fill))
            {
                g.FillPath(br, path);
                if (!IsActive)
                {
                    using (Pen pen = new Pen(p.CardBorder, 1.0f))
                    {
                        g.DrawPath(pen, path);
                    }
                }
            }

            TextRenderer.DrawText(
                g,
                this.Text,
                this.Font,
                rect,
                fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    public class SidebarNavButton : Button
    {
        public bool IsActive { get; set; }
        public string IconText { get; set; }
        public string BadgeText { get; set; }
        private bool _hover = false;

        public SidebarNavButton()
        {
            IconText = "•";
            BadgeText = "";
            this.FlatStyle = FlatStyle.Flat;
            this.FlatAppearance.BorderSize = 0;
            this.Height = 36;
            this.Dock = DockStyle.Top;
            this.Cursor = Cursors.Hand;
            this.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; this.Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; this.Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            ThemePalette p = ThemeManager.Current;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(p.SidebarBg);

            Rectangle rect = new Rectangle(8, 2, this.Width - 16, this.Height - 4);
            if (IsActive || _hover)
            {
                Color bg = IsActive ? p.NavActiveBg : p.NavHoverBg;
                using (GraphicsPath path = ThemeManager.CreateRoundRect(rect, 8))
                using (SolidBrush br = new SolidBrush(bg))
                {
                    g.FillPath(br, path);
                }
            }

            if (IsActive)
            {
                Rectangle bar = new Rectangle(10, 8, 4, this.Height - 16);
                using (GraphicsPath bp = ThemeManager.CreateRoundRect(bar, 2))
                using (SolidBrush br = new SolidBrush(p.NavActiveBar))
                {
                    g.FillPath(br, bp);
                }
            }

            Color fg = IsActive ? p.NavActiveFg : (_hover ? p.TextPrimary : p.TextMuted);
            Color iconCol = IsActive ? p.NavActiveBar : p.TextMuted;

            Rectangle iconRect = new Rectangle(18, 2, 22, this.Height - 4);
            TextRenderer.DrawText(g, IconText, new Font("Segoe UI Symbol", 10.0f, FontStyle.Regular), iconRect, iconCol,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            int badgeReserve = 0;
            if (!string.IsNullOrEmpty(BadgeText))
            {
                Font bf = new Font("Segoe UI", 7.25f, FontStyle.Bold);
                int bw = Math.Max(22, TextRenderer.MeasureText(BadgeText, bf).Width + 10);
                int bh = 18;
                Rectangle bRect = new Rectangle(this.Width - bw - 14, (this.Height - bh) / 2, bw, bh);
                Color bBg = IsActive ? p.NavActiveBar : (p.IsDark ? Color.FromArgb(30, 36, 48) : Color.FromArgb(224, 234, 250));
                Color bFg = IsActive ? Color.White : (p.IsDark ? p.AccentCyan : ThemeManager.BrandNavy);
                using (GraphicsPath bp = ThemeManager.CreateRoundRect(bRect, 9))
                using (SolidBrush br = new SolidBrush(bBg))
                {
                    g.FillPath(br, bp);
                }
                TextRenderer.DrawText(g, BadgeText, bf, bRect, bFg,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                badgeReserve = bw + 10;
            }

            Rectangle textRect = new Rectangle(42, 2, Math.Max(20, this.Width - 52 - badgeReserve), this.Height - 4);
            TextRenderer.DrawText(g, this.Text, this.Font, textRect, fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    public class DarkLayerPickerDialog : Form
    {
        private TextBox txtSearch;
        private CheckedListBox lstLayers;
        private Label lblCount;
        private List<string> _allLayers;
        private HashSet<string> _selected;

        public List<string> SelectedLayers
        {
            get { return new List<string>(_selected); }
        }

        public DarkLayerPickerDialog(List<string> allLayers, HashSet<string> preselected)
        {
            ThemePalette p = ThemeManager.Current;
            _allLayers = allLayers ?? new List<string>();
            _selected = new HashSet<string>(preselected ?? new HashSet<string>(), StringComparer.OrdinalIgnoreCase);

            this.Text = "HƯNG TRÍ — Chọn Layer bản vẽ dự thầu";
            this.Size = new Size(480, 560);
            this.MinimumSize = new Size(380, 420);
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = p.WindowBg;
            this.ForeColor = p.TextPrimary;
            this.Font = new Font("Segoe UI", 9.0f);
            this.FormBorderStyle = FormBorderStyle.Sizable;
            this.MaximizeBox = false;
            this.MinimizeBox = false;

            TableLayoutPanel tlp = new TableLayoutPanel();
            tlp.Dock = DockStyle.Fill;
            tlp.Padding = new Padding(12);
            tlp.ColumnCount = 1;
            tlp.RowCount = 4;
            tlp.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tlp.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tlp.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            tlp.RowStyles.Add(new RowStyle(SizeType.Absolute, 44f));

            Label lblTitle = new Label();
            lblTitle.Text = "Tìm kiếm và chọn các Layer cần bóc khối lượng:";
            lblTitle.ForeColor = p.IsDark ? p.AccentCyan : ThemeManager.BrandNavy;
            lblTitle.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            lblTitle.AutoSize = true;
            lblTitle.Margin = new Padding(0, 0, 0, 6);
            tlp.Controls.Add(lblTitle, 0, 0);

            TableLayoutPanel searchRow = new TableLayoutPanel();
            searchRow.Dock = DockStyle.Fill;
            searchRow.AutoSize = true;
            searchRow.ColumnCount = 2;
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            searchRow.Margin = new Padding(0, 0, 0, 8);

            txtSearch = new TextBox();
            txtSearch.Dock = DockStyle.Fill;
            txtSearch.BackColor = p.InputBg;
            txtSearch.ForeColor = p.TextPrimary;
            txtSearch.BorderStyle = BorderStyle.FixedSingle;
            txtSearch.TextChanged += delegate { PopulateList(); };
            searchRow.Controls.Add(txtSearch, 0, 0);

            lblCount = new Label();
            lblCount.AutoSize = true;
            lblCount.ForeColor = p.AccentGreen;
            lblCount.Font = new Font("Segoe UI", 9.0f, FontStyle.Bold);
            lblCount.Anchor = AnchorStyles.Right;
            lblCount.Margin = new Padding(8, 4, 0, 0);
            searchRow.Controls.Add(lblCount, 1, 0);
            tlp.Controls.Add(searchRow, 0, 1);

            lstLayers = new CheckedListBox();
            lstLayers.Dock = DockStyle.Fill;
            lstLayers.CheckOnClick = true;
            lstLayers.IntegralHeight = false;
            lstLayers.BackColor = p.CardBg;
            lstLayers.ForeColor = p.TextPrimary;
            lstLayers.BorderStyle = BorderStyle.FixedSingle;
            lstLayers.Font = new Font("Segoe UI", 9.5f);
            lstLayers.ItemCheck += OnItemCheck;
            tlp.Controls.Add(lstLayers, 0, 2);

            FlowLayoutPanel btnBar = new FlowLayoutPanel();
            btnBar.Dock = DockStyle.Fill;
            btnBar.FlowDirection = FlowDirection.RightToLeft;
            btnBar.Padding = new Padding(0, 8, 0, 0);

            RoundedButton btnOk = new RoundedButton();
            btnOk.Text = "Xác nhận chọn";
            btnOk.Size = new Size(128, 32);
            btnOk.NormalColor = p.PrimaryBlue;
            btnOk.HoverColor = p.PrimaryBlueHover;
            btnOk.ForeColor = Color.White;
            btnOk.Click += delegate { this.DialogResult = DialogResult.OK; this.Close(); };
            btnBar.Controls.Add(btnOk);

            RoundedButton btnClear = new RoundedButton();
            btnClear.Text = "Bỏ chọn hết";
            btnClear.Size = new Size(105, 32);
            btnClear.NormalColor = p.SecondaryBtnBg;
            btnClear.HoverColor = p.SecondaryBtnHover;
            btnClear.ForeColor = p.SecondaryBtnFg;
            btnClear.DrawBorder = true;
            btnClear.BorderCol = p.CardBorder;
            btnClear.Click += delegate { _selected.Clear(); PopulateList(); };
            btnBar.Controls.Add(btnClear);

            RoundedButton btnCancel = new RoundedButton();
            btnCancel.Text = "Hủy";
            btnCancel.Size = new Size(76, 32);
            btnCancel.NormalColor = p.SecondaryBtnBg;
            btnCancel.HoverColor = p.SecondaryBtnHover;
            btnCancel.ForeColor = p.SecondaryBtnFg;
            btnCancel.DrawBorder = true;
            btnCancel.BorderCol = p.CardBorder;
            btnCancel.Click += delegate { this.DialogResult = DialogResult.Cancel; this.Close(); };
            btnBar.Controls.Add(btnCancel);

            tlp.Controls.Add(btnBar, 0, 3);
            this.Controls.Add(tlp);

            PopulateList();
        }

        private void PopulateList()
        {
            string q = (txtSearch.Text ?? "").Trim();
            lstLayers.BeginUpdate();
            lstLayers.ItemCheck -= OnItemCheck;
            lstLayers.Items.Clear();
            foreach (string l in _allLayers)
            {
                if (string.IsNullOrEmpty(q) || l.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    lstLayers.Items.Add(l, _selected.Contains(l));
                }
            }
            lstLayers.ItemCheck += OnItemCheck;
            lstLayers.EndUpdate();
            UpdateCount();
        }

        private void OnItemCheck(object sender, ItemCheckEventArgs e)
        {
            if (e.Index < 0 || e.Index >= lstLayers.Items.Count) return;
            string name = lstLayers.Items[e.Index].ToString();
            if (e.NewValue == CheckState.Checked) _selected.Add(name);
            else _selected.Remove(name);
            this.BeginInvoke(new MethodInvoker(UpdateCount));
        }

        private void UpdateCount()
        {
            lblCount.Text = string.Format("Đã chọn: {0} / {1}", _selected.Count, _allLayers.Count);
        }
    }
}
