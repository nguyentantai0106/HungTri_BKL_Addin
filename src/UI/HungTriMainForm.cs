using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Geometry;
using HungTri.BklAddin.Core;
using HungTri.BklAddin.Export;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace HungTri.BklAddin.UI
{
    /// <summary>
    /// Standalone Resizable Modeless Floating Window (v2.2):
    ///   - Side-Rail Header & 7 MEP Systems (including Gas & Condensate + Refnet)
    ///   - Independent Per-System Session State (switching tabs isolates layers & scan results)
    ///   - Progressive Step-by-Step Guided Workflow (1. Pick vùng -> 2. Pick mẫu -> 3. Quét -> 4. Xuất)
    ///   - Dedicated Full-Width View Tabs separating Detail/QA (2), Summary (4 & 5), and Settings (3)
    ///   - Dual Themes: White & Hung Tri Blue (#262B85) + Pure Pitch Black (#000000)
    /// </summary>
    public class HungTriMainForm : Form
    {
        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();
        [DllImport("user32.dll")]
        private static extern int SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);
        private const int WM_NCLBUTTONDOWN = 0xA1;
        private const int HT_CAPTION = 0x2;
        private const int HT_LEFT = 10;
        private const int HT_RIGHT = 11;
        private const int HT_TOP = 12;
        private const int HT_TOPLEFT = 13;
        private const int HT_TOPRIGHT = 14;
        private const int HT_BOTTOM = 15;
        private const int HT_BOTTOMLEFT = 16;
        private const int HT_BOTTOMRIGHT = 17;
        private const int WM_NCHITTEST = 0x84;

        private const int FormCornerRadius = 14;
        private List<Panel> _resizeHandles = new List<Panel>();

        // Per-system isolated state snapshot
        private class SystemSessionState
        {
            public MepSystemType SystemType;
            public HashSet<string> SelectedLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public bool UseWindow = false;
            public bool HasWindow = false;
            public bool FullDrawingChosen = false;
            public Point3d WinMin = Point3d.Origin;
            public Point3d WinMax = Point3d.Origin;
            public string WindowLabel = "";
            public string MaterialName = "";
            public string TargetLayer = "";
            public string HtsPrefix = "HTS";
            public bool TurnOffSource = true;
            public decimal DefaultH = 300m;
            public decimal TolW = 15m;
            public decimal TextRadius = 1800m;
            public decimal Waste = 0m;
            public int UnitIndex = 0;
            public bool Propagate = true;
            public bool IncludeBlocks = true;
            public bool IncludeAccessories = true;
            public bool OnlyQa = false;
            public string BatchSpec = "600x300";
            public int ActiveViewTab = 0; // 0=Details(2), 1=Summary(4&5), 2=Params(3)
            public TakeoffConfig LastConfig = new TakeoffConfig();
            public TakeoffResult LastResult = new TakeoffResult();

            public static SystemSessionState CreateDefault(MepSystemType sys)
            {
                SystemSessionState st = new SystemSessionState();
                st.SystemType = sys;
                string[] mats = SystemPresets.GetMaterialPresets(sys);
                st.MaterialName = mats.Length > 0 ? mats[0] : "Vật tư MEP";
                st.TargetLayer = SystemPresets.GetDefaultTargetLayer(sys);
                st.DefaultH = (decimal)SystemPresets.GetDefaultHeightForSystem(sys);
                st.BatchSpec = GetDefaultBatchSpec(sys);
                st.LastConfig = new TakeoffConfig();
                st.LastConfig.SystemType = sys;
                st.LastConfig.SystemLabel = SystemPresets.GetSystemCode(sys);
                st.LastConfig.MaterialName = st.MaterialName;
                st.LastConfig.TargetLayer = st.TargetLayer;
                return st;
            }

            private static string GetDefaultBatchSpec(MepSystemType sys)
            {
                switch (sys)
                {
                    case MepSystemType.HvacDuct: return "600x300";
                    case MepSystemType.RefAndCondensate: return "Ø9.5/Ø15.9";
                    case MepSystemType.ChillerPipe: return "DN65";
                    case MepSystemType.FireProtection: return "DN50";
                    case MepSystemType.CableTray: return "300x100";
                    case MepSystemType.Plumbing: return "D34";
                    default: return "DN50";
                }
            }
        }

        // Main layout containers
        private Panel pnlBodyWrap;
        private Panel pnlSidebar;
        private Panel pnlSidebarDivider;
        private RoundedCardPanel pnlLogoCard;
        private Label lblSideDocName;
        private Label lblSideCopy;
        private RoundedButton btnThemeToggle;
        private RoundedButton btnSideRefresh;
        private RoundedButton btnSideClearQa;

        private Panel pnlRightRoot;
        private Panel pnlTopTabBar;
        private Panel pnlTopTabDivider;
        private Button btnToggleSide;
        private FlowLayoutPanel flpViewTabs;
        private Label lblBasketHeaderTitle;
        private ViewTabButton tabDetails;
        private ViewTabButton tabSummary;
        private ViewTabButton tabSettings;
        private Button btnWinMin;
        private Button btnWinMax;
        private Button btnWinClose;

        private Panel pnlMainContainer;
        private Panel pnlFooterBar;
        private Panel pnlStatusStrip;
        private Label lblStatus;
        private Label lblResizeGrip;

        // Sidebar Navigation
        private SidebarNavButton navHvac;
        private SidebarNavButton navGasCond;
        private SidebarNavButton navChiller;
        private SidebarNavButton navPccc;
        private SidebarNavButton navTmc;
        private SidebarNavButton navCtn;
        private SidebarNavButton navCustom;
        private SidebarNavButton navBasket;
        private List<SidebarNavButton> _sysNavs = new List<SidebarNavButton>();
        private Dictionary<MepSystemType, SidebarNavButton> _sysNavMap = new Dictionary<MepSystemType, SidebarNavButton>();
        private List<Label> _navGroupLabels = new List<Label>();

        // Theme tracking lists
        private List<RoundedCardPanel> _allCards = new List<RoundedCardPanel>();
        private List<Panel> _cardHeaderBands = new List<Panel>();
        private List<Label> _cardHeaderLabels = new List<Label>();
        private List<Label> _fieldLabels = new List<Label>();
        private List<Control> _inputControls = new List<Control>();
        private List<CheckBox> _checkBoxes = new List<CheckBox>();
        private List<DataGridView> _allGrids = new List<DataGridView>();
        private List<RoundedButton> _secondaryButtons = new List<RoundedButton>();

        // Workspace Views
        private Panel pnlSystemHost;
        private Panel pnlBasketView;
        private Panel pnlViewDetails;
        private Panel pnlViewSummary;
        private Panel pnlViewSettings;
        private SplitContainer splitSummaryCards;

        // Guided Workflow Bar Controls
        private RoundedButton btnStep1Window;
        private RoundedButton btnStep1Full;
        private Label lblArrow12;
        private RoundedButton btnStep2PickCad;
        private RoundedButton btnStep2ListLayer;
        private RoundedButton btnStep2ClearLayer;
        private Label lblArrow23;
        private RoundedButton btnStep3Scan;
        private ComboBox cboMaterial;
        private Label lblSelectedLayers;

        // Detail Table & QA (View Tab 0 - Card 2)
        private CheckBox chkOnlyQa;
        private TextBox txtBatchSpec;
        private RoundedButton btnApplyBatch;
        private DataGridView dgvDetails;
        private Label lblDetailTitle;
        private RoundedButton btnCheckQa;

        // Summary View (View Tab 1 - Cards 4 & 5)
        private DataGridView dgvMainSummary;
        private Label lblMainTotal;
        private DataGridView dgvFittingSummary;
        private Label lblFittingTotal;

        // Settings View (View Tab 2 - Card 3 + Export Layer Config)
        private TextBox txtTargetLayer;
        private TextBox txtPrefix;
        private CheckBox chkTurnOffSource;
        private NumericUpDown numDefaultH;
        private NumericUpDown numTolW;
        private NumericUpDown numTextRadius;
        private NumericUpDown numWaste;
        private ComboBox cboUnits;
        private CheckBox chkPropagate;
        private CheckBox chkIncludeBlocks;
        private CheckBox chkIncludeGrillesDampers;

        // Basket View Controls
        private ListBox lstBasketEntries;
        private DataGridView dgvBasketSummary;
        private Label lblBasketTotals;

        // Footer Output Action Buttons (Step 4)
        private RoundedButton btnFooterExcel;
        private RoundedButton btnFooterCadTable;
        private RoundedButton btnFooterSaveBasket;
        private RoundedButton btnFooterConvert;

        // State
        private bool _isDarkMode = false;
        private bool _sidebarCollapsed = false;
        private bool _isBasketMode = false;
        private int _activeViewTab = 0;
        private MepSystemType _currentSystem = MepSystemType.HvacDuct;
        private Dictionary<MepSystemType, SystemSessionState> _systemStates = new Dictionary<MepSystemType, SystemSessionState>();

        private List<string> _allLayers = new List<string>();
        private HashSet<string> _checkedLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool _hasWindow = false;
        private bool _useWindow = false;
        private bool _fullDrawingChosen = false;
        private Point3d _winMin = Point3d.Origin;
        private Point3d _winMax = Point3d.Origin;
        private string _windowLabel = "";
        private TakeoffConfig _lastConfig = new TakeoffConfig();
        private TakeoffResult _lastResult = new TakeoffResult();
        private List<TakeoffItem> _displayedDetails = new List<TakeoffItem>();
        private List<TakeoffSummaryRow> _displayedMainRows = new List<TakeoffSummaryRow>();
        private List<TakeoffSummaryRow> _displayedFittingRows = new List<TakeoffSummaryRow>();
        private List<BasketEntry> _basket = new List<BasketEntry>();
        private bool _suppressCellEvent = false;
        private bool _suppressSelectionZoom = false;
        private bool _isLoadingState = false;

        public HungTriMainForm()
        {
            _isDarkMode = ThemeManager.LoadSavedDarkPref();
            ThemeManager.Current = _isDarkMode ? ThemeManager.PureBlackDark : ThemeManager.LightBlueWhite;

            InitializeWindow();
            ApplyCurrentTheme();
            LoadSystemState(MepSystemType.HvacDuct, false);
            RefreshActiveDocument();
        }

        public void OnActiveDocumentChanged()
        {
            if (this.IsDisposed) return;
            if (this.InvokeRequired)
            {
                this.BeginInvoke(new MethodInvoker(OnActiveDocumentChanged));
                return;
            }
            RefreshActiveDocument();
        }

        private void InitializeWindow()
        {
            this.SuspendLayout();
            this.AutoScaleMode = AutoScaleMode.None;
            this.FormBorderStyle = FormBorderStyle.None;
            this.StartPosition = FormStartPosition.CenterScreen;

            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int initW = Math.Min(1160, Math.Max(860, (int)(wa.Width * 0.72)));
            int initH = Math.Min(780, Math.Max(600, (int)(wa.Height * 0.82)));
            this.Size = new Size(initW, initH);
            this.MinimumSize = new Size(760, 520);
            this.MaximizedBounds = wa;

            this.Font = new Font("Segoe UI", 9.0f, FontStyle.Regular);
            this.Text = "HƯNG TRÍ - BỐC KL DỰ THẦU (HTS / VCS)";
            this.DoubleBuffered = true;
            this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            pnlStatusStrip = BuildStatusStrip();

            pnlBodyWrap = new Panel();
            pnlBodyWrap.Dock = DockStyle.Fill;

            pnlSidebar = BuildSidebar();

            pnlRightRoot = new Panel();
            pnlRightRoot.Dock = DockStyle.Fill;

            pnlTopTabBar = BuildTopTabBar();

            pnlMainContainer = new Panel();
            pnlMainContainer.Dock = DockStyle.Fill;
            pnlMainContainer.Padding = new Padding(10, 8, 10, 4);

            pnlFooterBar = BuildFooterBar();
            pnlSystemHost = BuildSystemWorkspace();
            pnlBasketView = BuildBasketView();
            pnlBasketView.Visible = false;

            Panel viewHost = new Panel();
            viewHost.Dock = DockStyle.Fill;
            viewHost.Controls.Add(pnlSystemHost);
            viewHost.Controls.Add(pnlBasketView);

            pnlMainContainer.Controls.Add(viewHost);
            pnlMainContainer.Controls.Add(pnlFooterBar);

            pnlRightRoot.Controls.Add(pnlMainContainer);
            pnlRightRoot.Controls.Add(pnlTopTabBar);

            pnlBodyWrap.Controls.Add(pnlRightRoot);
            pnlBodyWrap.Controls.Add(pnlSidebar);

            this.Controls.Add(pnlBodyWrap);
            this.Controls.Add(pnlStatusStrip);

            AttachEdgeResizeHandles();

            this.HandleCreated += delegate { UpdateWindowRoundedRegion(); PositionResizeHandles(); };
            this.Shown += delegate { UpdateWindowRoundedRegion(); PositionResizeHandles(); UpdateSummarySplit(); };
            this.Resize += delegate { PositionResizeHandles(); UpdateWindowRoundedRegion(); };
            this.ResizeEnd += delegate { UpdateWindowRoundedRegion(); };
            this.Paint += OnFormPaintBorder;

            this.ResumeLayout(true);
        }

        private void UpdateWindowRoundedRegion()
        {
            if (this.IsDisposed || !this.IsHandleCreated) return;
            if (this.WindowState == FormWindowState.Maximized)
            {
                this.Region = null;
                ThemeManager.TryApplyNativeRoundedCorners(this.Handle, false);
                if (btnWinMax != null) btnWinMax.Text = "❐";
            }
            else
            {
                Rectangle r = new Rectangle(0, 0, this.Width, this.Height);
                using (GraphicsPath path = ThemeManager.CreateRoundRect(r, FormCornerRadius))
                {
                    this.Region = new Region(path);
                }
                ThemeManager.TryApplyNativeRoundedCorners(this.Handle, true);
                if (btnWinMax != null) btnWinMax.Text = "□";
            }
            this.Invalidate();
        }

        private void UpdateSummarySplit()
        {
            try
            {
                if (splitSummaryCards != null && splitSummaryCards.Height > 220)
                {
                    int targetY = (int)(splitSummaryCards.Height * 0.48);
                    int min1 = splitSummaryCards.Panel1MinSize;
                    int max1 = splitSummaryCards.Height - splitSummaryCards.Panel2MinSize - splitSummaryCards.SplitterWidth;
                    if (targetY >= min1 && targetY <= max1)
                    {
                        splitSummaryCards.SplitterDistance = targetY;
                    }
                }
            }
            catch { }
        }

        private void OnFormPaintBorder(object sender, PaintEventArgs e)
        {
            if (this.WindowState == FormWindowState.Maximized) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, this.Width - 1, this.Height - 1);
            using (GraphicsPath path = ThemeManager.CreateRoundRect(r, FormCornerRadius))
            using (Pen pen = new Pen(ThemeManager.Current.CardBorder, 1.6f))
            {
                e.Graphics.DrawPath(pen, path);
            }
        }

        // =========================================================================
        // LEFT SIDEBAR: MOVED HEADER (LOGO + DOC + THEME + TOOLS) + 7 MEP SYSTEMS
        // =========================================================================
        private Panel BuildSidebar()
        {
            Panel side = new Panel();
            side.Dock = DockStyle.Left;
            side.Width = 212;

            pnlSidebarDivider = new Panel();
            pnlSidebarDivider.Dock = DockStyle.Right;
            pnlSidebarDivider.Width = 1;
            side.Controls.Add(pnlSidebarDivider);

            // Top Header Area moved to Sidebar (draggable!)
            Panel topArea = new Panel();
            topArea.Dock = DockStyle.Top;
            topArea.Height = 136;
            topArea.Padding = new Padding(10, 10, 10, 6);
            topArea.MouseDown += OnTitleBarMouseDown;
            topArea.DoubleClick += OnToggleMaximize;

            pnlLogoCard = new RoundedCardPanel();
            pnlLogoCard.Dock = DockStyle.Top;
            pnlLogoCard.Height = 56;
            pnlLogoCard.CornerRadius = 9;
            pnlLogoCard.Padding = new Padding(6, 4, 6, 4);
            pnlLogoCard.MouseDown += OnTitleBarMouseDown;

            PictureBox pic = new PictureBox();
            pic.Dock = DockStyle.Fill;
            pic.SizeMode = PictureBoxSizeMode.Zoom;
            pic.BackColor = Color.White;
            pic.Image = LoadLogoImage();
            pic.MouseDown += OnTitleBarMouseDown;
            pic.DoubleClick += OnToggleMaximize;
            pnlLogoCard.Controls.Add(pic);

            lblSideDocName = new Label();
            lblSideDocName.UseMnemonic = false;
            lblSideDocName.Text = "Chưa mở bản vẽ";
            lblSideDocName.Dock = DockStyle.Top;
            lblSideDocName.Height = 24;
            lblSideDocName.TextAlign = ContentAlignment.MiddleCenter;
            lblSideDocName.Font = new Font("Segoe UI", 7.75f, FontStyle.Bold);
            lblSideDocName.AutoEllipsis = true;
            lblSideDocName.MouseDown += OnTitleBarMouseDown;

            // Compact Utility Row inside Sidebar Header: Theme Toggle + Refresh + Clear QA
            TableLayoutPanel utilRow = new TableLayoutPanel();
            utilRow.Dock = DockStyle.Bottom;
            utilRow.Height = 30;
            utilRow.ColumnCount = 3;
            utilRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54f));
            utilRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 23f));
            utilRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 23f));
            utilRow.RowCount = 1;
            utilRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            btnThemeToggle = new RoundedButton();
            btnThemeToggle.Dock = DockStyle.Fill;
            btnThemeToggle.CornerRadius = 7;
            btnThemeToggle.Font = new Font("Segoe UI", 7.75f, FontStyle.Bold);
            btnThemeToggle.Margin = new Padding(0, 1, 4, 1);
            btnThemeToggle.DrawBorder = true;
            btnThemeToggle.Click += OnToggleThemeClick;
            utilRow.Controls.Add(btnThemeToggle, 0, 0);

            btnSideRefresh = CreateSecondaryBtn("↻", 0, 26);
            btnSideRefresh.Dock = DockStyle.Fill;
            btnSideRefresh.CornerRadius = 7;
            btnSideRefresh.Margin = new Padding(0, 1, 4, 1);
            btnSideRefresh.Font = new Font("Segoe UI", 9.0f, FontStyle.Bold);
            btnSideRefresh.Click += delegate { RefreshActiveDocument(); };
            ToolTip tt = new ToolTip();
            tt.SetToolTip(btnSideRefresh, "Làm mới danh sách Layer từ bản vẽ CAD");
            utilRow.Controls.Add(btnSideRefresh, 1, 0);

            btnSideClearQa = CreateSecondaryBtn("✕QA", 0, 26);
            btnSideClearQa.Dock = DockStyle.Fill;
            btnSideClearQa.CornerRadius = 7;
            btnSideClearQa.Margin = new Padding(0, 1, 0, 1);
            btnSideClearQa.Font = new Font("Segoe UI", 7.25f, FontStyle.Bold);
            btnSideClearQa.Click += OnClearQaClick;
            tt.SetToolTip(btnSideClearQa, "Xóa các vòng tròn đánh dấu lỗi QA trên CAD");
            utilRow.Controls.Add(btnSideClearQa, 2, 0);

            topArea.Controls.Add(utilRow);
            topArea.Controls.Add(lblSideDocName);
            topArea.Controls.Add(pnlLogoCard);

            // Bottom version label
            Panel bottomArea = new Panel();
            bottomArea.Dock = DockStyle.Bottom;
            bottomArea.Height = 26;
            bottomArea.Padding = new Padding(8, 2, 8, 4);

            lblSideCopy = new Label();
            lblSideCopy.Text = "v2.2  |  © HƯNG TRÍ MEP";
            lblSideCopy.Dock = DockStyle.Fill;
            lblSideCopy.TextAlign = ContentAlignment.MiddleCenter;
            lblSideCopy.Font = new Font("Segoe UI", 7.5f);
            bottomArea.Controls.Add(lblSideCopy);

            // Middle System Navigation Rail (7 MEP Systems + Basket)
            Panel navHost = new Panel();
            navHost.Dock = DockStyle.Fill;
            navHost.AutoScroll = true;
            navHost.Padding = new Padding(0, 2, 0, 4);

            navBasket = CreateNavBtn("GIỎ TỔNG HỢP", "▤", delegate { ShowBasketView(); });
            Panel lblTools = CreateNavGroupTitle("TỔNG HỢP ĐA HỆ");

            navCustom = CreateNavBtn("KHÁC / TÙY CHỈNH", "⚙", delegate { SelectSystem(MepSystemType.Custom); });
            navCtn = CreateNavBtn("CTN — CẤP THOÁT NƯỚC", "◈", delegate { SelectSystem(MepSystemType.Plumbing); });
            navTmc = CreateNavBtn("TMC — THANG MÁNG CÁP", "⚡", delegate { SelectSystem(MepSystemType.CableTray); });
            navPccc = CreateNavBtn("PCCC — CHỮA CHÁY", "▲", delegate { SelectSystem(MepSystemType.FireProtection); });
            navChiller = CreateNavBtn("CHILLER — NƯỚC LẠNH", "●", delegate { SelectSystem(MepSystemType.ChillerPipe); });
            navGasCond = CreateNavBtn("GAS & NƯỚC NGƯNG", "❄", delegate { SelectSystem(MepSystemType.RefAndCondensate); });
            navHvac = CreateNavBtn("HVAC — ỐNG GIÓ", "≡", delegate { SelectSystem(MepSystemType.HvacDuct); });
            Panel lblCat = CreateNavGroupTitle("HỆ THỐNG MEP");

            _sysNavMap[MepSystemType.HvacDuct] = navHvac;
            _sysNavMap[MepSystemType.RefAndCondensate] = navGasCond;
            _sysNavMap[MepSystemType.ChillerPipe] = navChiller;
            _sysNavMap[MepSystemType.FireProtection] = navPccc;
            _sysNavMap[MepSystemType.CableTray] = navTmc;
            _sysNavMap[MepSystemType.Plumbing] = navCtn;
            _sysNavMap[MepSystemType.Custom] = navCustom;

            _sysNavs.Add(navHvac);
            _sysNavs.Add(navGasCond);
            _sysNavs.Add(navChiller);
            _sysNavs.Add(navPccc);
            _sysNavs.Add(navTmc);
            _sysNavs.Add(navCtn);
            _sysNavs.Add(navCustom);
            _sysNavs.Add(navBasket);

            navHost.Controls.Add(navBasket);
            navHost.Controls.Add(lblTools);
            navHost.Controls.Add(navCustom);
            navHost.Controls.Add(navCtn);
            navHost.Controls.Add(navTmc);
            navHost.Controls.Add(navPccc);
            navHost.Controls.Add(navChiller);
            navHost.Controls.Add(navGasCond);
            navHost.Controls.Add(navHvac);
            navHost.Controls.Add(lblCat);

            side.Controls.Add(navHost);
            side.Controls.Add(bottomArea);
            side.Controls.Add(topArea);
            return side;
        }

        private SidebarNavButton CreateNavBtn(string text, string icon, EventHandler onClick)
        {
            SidebarNavButton b = new SidebarNavButton();
            b.Text = text;
            b.IconText = icon;
            b.Click += onClick;
            return b;
        }

        private Panel CreateNavGroupTitle(string title)
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Top;
            p.Height = 24;
            Label l = new Label();
            l.Text = title;
            l.Font = new Font("Segoe UI", 7.25f, FontStyle.Bold);
            l.Location = new Point(14, 7);
            l.AutoSize = true;
            _navGroupLabels.Add(l);
            p.Controls.Add(l);
            return p;
        }

        // =========================================================================
        // SLIM TOP TAB BAR (SIDEBAR TOGGLE + VIEW TABS [2] [4&5] [3] + WINDOW BTNS)
        // =========================================================================
        private Panel BuildTopTabBar()
        {
            Panel bar = new Panel();
            bar.Dock = DockStyle.Top;
            bar.Height = 40;
            bar.Padding = new Padding(8, 0, 8, 0);
            bar.MouseDown += OnTitleBarMouseDown;
            bar.DoubleClick += OnToggleMaximize;

            // Left: Sidebar collapse toggle
            btnToggleSide = new Button();
            btnToggleSide.Text = "«";
            btnToggleSide.FlatStyle = FlatStyle.Flat;
            btnToggleSide.FlatAppearance.BorderSize = 0;
            btnToggleSide.BackColor = Color.Transparent;
            btnToggleSide.Font = new Font("Segoe UI", 11.0f, FontStyle.Bold);
            btnToggleSide.Size = new Size(30, 30);
            btnToggleSide.Location = new Point(6, 5);
            btnToggleSide.Cursor = Cursors.Hand;
            btnToggleSide.Click += delegate
            {
                _sidebarCollapsed = !_sidebarCollapsed;
                pnlSidebar.Visible = !_sidebarCollapsed;
                btnToggleSide.Text = _sidebarCollapsed ? "»" : "«";
            };
            bar.Controls.Add(btnToggleSide);

            // Right: Window controls (Min / Max / Close)
            FlowLayoutPanel rightWin = new FlowLayoutPanel();
            rightWin.Dock = DockStyle.Right;
            rightWin.FlowDirection = FlowDirection.LeftToRight;
            rightWin.AutoSize = true;
            rightWin.WrapContents = false;
            rightWin.Padding = new Padding(4, 6, 2, 0);
            rightWin.BackColor = Color.Transparent;

            btnWinMin = CreateTitleWinBtn("—", delegate { this.WindowState = FormWindowState.Minimized; });
            btnWinMax = CreateTitleWinBtn("□", OnToggleMaximize);
            btnWinClose = CreateTitleWinBtn("✕", delegate { this.Hide(); });
            rightWin.Controls.Add(btnWinMin);
            rightWin.Controls.Add(btnWinMax);
            rightWin.Controls.Add(btnWinClose);
            bar.Controls.Add(rightWin);

            // Center: Segmented View Tabs (Detail 2 | Summary 4&5 | Settings 3)
            Panel centerHost = new Panel();
            centerHost.Dock = DockStyle.Fill;
            centerHost.Padding = new Padding(36, 4, 4, 4);
            centerHost.MouseDown += OnTitleBarMouseDown;
            centerHost.DoubleClick += OnToggleMaximize;

            flpViewTabs = new FlowLayoutPanel();
            flpViewTabs.Dock = DockStyle.Left;
            flpViewTabs.AutoSize = true;
            flpViewTabs.WrapContents = false;
            flpViewTabs.BackColor = Color.Transparent;
            flpViewTabs.MouseDown += OnTitleBarMouseDown;

            tabDetails = CreateViewTabBtn("Chi tiết & QA (0)", 156, delegate { SwitchViewTab(0); });
            tabSummary = CreateViewTabBtn("Tổng hợp KL 4 & 5", 162, delegate { SwitchViewTab(1); });
            tabSettings = CreateViewTabBtn("⚙ Thông số", 104, delegate { SwitchViewTab(2); });

            flpViewTabs.Controls.Add(tabDetails);
            flpViewTabs.Controls.Add(tabSummary);
            flpViewTabs.Controls.Add(tabSettings);

            lblBasketHeaderTitle = new Label();
            lblBasketHeaderTitle.UseMnemonic = false;
            lblBasketHeaderTitle.Text = "GIỎ BỐC KHỐI LƯỢNG TỔNG HỢP ĐA HỆ MEP";
            lblBasketHeaderTitle.Dock = DockStyle.Fill;
            lblBasketHeaderTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblBasketHeaderTitle.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            lblBasketHeaderTitle.Visible = false;
            lblBasketHeaderTitle.MouseDown += OnTitleBarMouseDown;

            centerHost.Controls.Add(lblBasketHeaderTitle);
            centerHost.Controls.Add(flpViewTabs);
            bar.Controls.Add(centerHost);

            pnlTopTabDivider = new Panel();
            pnlTopTabDivider.Dock = DockStyle.Bottom;
            pnlTopTabDivider.Height = 1;
            bar.Controls.Add(pnlTopTabDivider);

            return bar;
        }

        private ViewTabButton CreateViewTabBtn(string text, int width, EventHandler onClick)
        {
            ViewTabButton b = new ViewTabButton();
            b.Text = text;
            b.Size = new Size(width, 30);
            b.Margin = new Padding(0, 1, 6, 0);
            b.Click += onClick;
            return b;
        }

        private Button CreateTitleWinBtn(string text, EventHandler onClick)
        {
            Button b = new Button();
            b.Text = text;
            b.Size = new Size(26, 26);
            b.Margin = new Padding(3, 1, 0, 0);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.ForeColor = Color.White;
            b.Font = new Font("Segoe UI", 8.75f, FontStyle.Bold);
            b.Cursor = Cursors.Hand;
            b.Click += onClick;
            return b;
        }

        // =========================================================================
        // SYSTEM WORKSPACE: GUIDED 3-STEP WORKFLOW STRIP + 3 FULL-WIDTH VIEW TABS
        // =========================================================================
        private Panel BuildSystemWorkspace()
        {
            Panel host = new Panel();
            host.Dock = DockStyle.Fill;

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.ColumnCount = 1;
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.RowCount = 2;
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            layout.Controls.Add(BuildGuidedWorkflowBar(), 0, 0);

            Panel tabBodyHost = new Panel();
            tabBodyHost.Dock = DockStyle.Fill;

            pnlViewDetails = BuildTabViewDetails();
            pnlViewSummary = BuildTabViewSummary();
            pnlViewSettings = BuildTabViewSettings();

            pnlViewSummary.Visible = false;
            pnlViewSettings.Visible = false;

            tabBodyHost.Controls.Add(pnlViewDetails);
            tabBodyHost.Controls.Add(pnlViewSummary);
            tabBodyHost.Controls.Add(pnlViewSettings);

            layout.Controls.Add(tabBodyHost, 0, 1);
            host.Controls.Add(layout);
            return host;
        }

        private Control BuildGuidedWorkflowBar()
        {
            RoundedCardPanel card = RegisterCard();
            card.Dock = DockStyle.Top;
            card.AutoSize = true;
            card.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            card.Margin = new Padding(0, 0, 0, 8);
            card.Padding = new Padding(10, 8, 10, 8);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Top;
            t.AutoSize = true;
            t.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            t.ColumnCount = 1;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            t.RowCount = 2;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // Row 1: Step 1 (Pick vùng) -> Step 2 (Pick mẫu) -> Step 3 (Quét BKL)
            FlowLayoutPanel stepRow = new FlowLayoutPanel();
            stepRow.Dock = DockStyle.Top;
            stepRow.AutoSize = true;
            stepRow.WrapContents = true;
            stepRow.Margin = new Padding(0, 0, 0, 6);

            btnStep1Window = new RoundedButton();
            btnStep1Window.Text = "1. Pick vùng";
            btnStep1Window.Size = new Size(124, 32);
            btnStep1Window.CornerRadius = 8;
            btnStep1Window.Margin = new Padding(0, 0, 4, 2);
            btnStep1Window.Click += OnPickWindowClick;
            stepRow.Controls.Add(btnStep1Window);

            btnStep1Full = new RoundedButton();
            btnStep1Full.Text = "Toàn bản vẽ";
            btnStep1Full.Size = new Size(92, 32);
            btnStep1Full.CornerRadius = 8;
            btnStep1Full.Font = new Font("Segoe UI", 8.0f, FontStyle.Bold);
            btnStep1Full.Margin = new Padding(0, 0, 4, 2);
            btnStep1Full.Click += OnChooseFullDrawingClick;
            stepRow.Controls.Add(btnStep1Full);

            lblArrow12 = CreateStepArrow();
            stepRow.Controls.Add(lblArrow12);

            btnStep2PickCad = new RoundedButton();
            btnStep2PickCad.Text = "2. Pick mẫu CAD";
            btnStep2PickCad.Size = new Size(134, 32);
            btnStep2PickCad.CornerRadius = 8;
            btnStep2PickCad.Margin = new Padding(0, 0, 4, 2);
            btnStep2PickCad.Click += OnPickLayersClick;
            stepRow.Controls.Add(btnStep2PickCad);

            btnStep2ListLayer = CreateSecondaryBtn("DS Layer", 78, 32);
            btnStep2ListLayer.Font = new Font("Segoe UI", 8.0f, FontStyle.Bold);
            btnStep2ListLayer.Margin = new Padding(0, 0, 4, 2);
            btnStep2ListLayer.Click += OnOpenLayerPickerClick;
            stepRow.Controls.Add(btnStep2ListLayer);

            btnStep2ClearLayer = CreateSecondaryBtn("✕", 30, 32);
            btnStep2ClearLayer.Font = new Font("Segoe UI", 8.25f, FontStyle.Bold);
            btnStep2ClearLayer.Margin = new Padding(0, 0, 4, 2);
            btnStep2ClearLayer.Click += OnClearSelectedLayersClick;
            ToolTip ttClr = new ToolTip();
            ttClr.SetToolTip(btnStep2ClearLayer, "Bỏ chọn toàn bộ Layer nguồn của hệ hiện tại");
            stepRow.Controls.Add(btnStep2ClearLayer);

            lblArrow23 = CreateStepArrow();
            stepRow.Controls.Add(lblArrow23);

            btnStep3Scan = new RoundedButton();
            btnStep3Scan.Text = "3. QUÉT BÓC KL";
            btnStep3Scan.Size = new Size(138, 32);
            btnStep3Scan.CornerRadius = 8;
            btnStep3Scan.Margin = new Padding(0, 0, 0, 2);
            btnStep3Scan.Click += OnScanClick;
            stepRow.Controls.Add(btnStep3Scan);

            t.Controls.Add(stepRow, 0, 0);

            // Row 2: Material + Selected Layers status (clean 1 line)
            TableLayoutPanel ctxRow = new TableLayoutPanel();
            ctxRow.Dock = DockStyle.Top;
            ctxRow.AutoSize = true;
            ctxRow.ColumnCount = 3;
            ctxRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            ctxRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 250f));
            ctxRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            ctxRow.Margin = new Padding(0);

            ctxRow.Controls.Add(CreateFieldLabel("Vật tư:"), 0, 0);

            cboMaterial = new ComboBox();
            cboMaterial.Dock = DockStyle.Fill;
            cboMaterial.DropDownStyle = ComboBoxStyle.DropDown;
            cboMaterial.FlatStyle = FlatStyle.Flat;
            cboMaterial.Margin = new Padding(4, 2, 12, 0);
            _inputControls.Add(cboMaterial);
            ctxRow.Controls.Add(cboMaterial, 1, 0);

            lblSelectedLayers = new Label();
            lblSelectedLayers.UseMnemonic = false;
            lblSelectedLayers.Text = "Layer nguồn: chưa chọn";
            lblSelectedLayers.Font = new Font("Segoe UI", 8.25f, FontStyle.Italic);
            lblSelectedLayers.Dock = DockStyle.Fill;
            lblSelectedLayers.TextAlign = ContentAlignment.MiddleLeft;
            lblSelectedLayers.AutoEllipsis = true;
            ctxRow.Controls.Add(lblSelectedLayers, 2, 0);

            t.Controls.Add(ctxRow, 0, 1);

            card.Controls.Add(t);
            return card;
        }

        private Label CreateStepArrow()
        {
            Label l = new Label();
            l.Text = "→";
            l.AutoSize = true;
            l.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
            l.Margin = new Padding(2, 6, 4, 0);
            _fieldLabels.Add(l);
            return l;
        }

        // TAB 0: FULL-WIDTH DETAIL TABLE & QA (PHẦN 2)
        private Panel BuildTabViewDetails()
        {
            RoundedCardPanel card = RegisterCard();
            card.Dock = DockStyle.Fill;
            card.Padding = new Padding(10, 8, 10, 10);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = 1;
            t.RowCount = 3;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            btnCheckQa = new RoundedButton();
            btnCheckQa.Text = "⚑ Khoanh QA";
            btnCheckQa.Size = new Size(116, 26);
            btnCheckQa.CornerRadius = 7;
            btnCheckQa.Font = new Font("Segoe UI", 8.0f, FontStyle.Bold);
            btnCheckQa.Click += OnMarkQaClick;

            Panel hdrBand = BuildCardHeaderBand("BẢNG CHI TIẾT ĐỐI TƯỢNG & KIỂM LỖI QA (0)", btnCheckQa, out lblDetailTitle);
            t.Controls.Add(hdrBand, 0, 0);

            FlowLayoutPanel qaBar = new FlowLayoutPanel();
            qaBar.Dock = DockStyle.Top;
            qaBar.AutoSize = true;
            qaBar.WrapContents = true;
            qaBar.Margin = new Padding(0, 6, 0, 6);

            chkOnlyQa = CreateThemedCheckBox("Chỉ lỗi QA", false);
            chkOnlyQa.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            chkOnlyQa.Margin = new Padding(0, 5, 10, 2);
            chkOnlyQa.CheckedChanged += delegate { if (!_isLoadingState) BindDetailsGrid(); };
            qaBar.Controls.Add(chkOnlyQa);

            Label lBatch = CreateFieldLabel("Gán quy cách:");
            lBatch.Margin = new Padding(0, 5, 4, 2);
            qaBar.Controls.Add(lBatch);

            txtBatchSpec = CreateThemedTextBox("600x300");
            txtBatchSpec.Dock = DockStyle.None;
            txtBatchSpec.Size = new Size(98, 24);
            txtBatchSpec.Margin = new Padding(0, 2, 6, 2);
            qaBar.Controls.Add(txtBatchSpec);

            btnApplyBatch = CreateSecondaryBtn("Gán dòng chọn", 108, 26);
            btnApplyBatch.Click += OnApplyBatchSpecClick;
            qaBar.Controls.Add(btnApplyBatch);

            Label lZoom = CreateFieldLabel("*Click / ↑↓ tự Zoom & chọn đối tượng trên CAD");
            lZoom.Font = new Font("Segoe UI", 7.75f, FontStyle.Italic);
            lZoom.Margin = new Padding(8, 6, 0, 0);
            qaBar.Controls.Add(lZoom);

            t.Controls.Add(qaBar, 0, 1);

            dgvDetails = CreateThemedGrid();
            dgvDetails.MultiSelect = true;
            dgvDetails.EditMode = DataGridViewEditMode.EditProgrammatically;
            AddFillCol(dgvDetails, "dType", "Loại CAD", 64);
            AddFillCol(dgvDetails, "dSpec", "Quy cách*", 110);
            AddFillCol(dgvDetails, "dKind", "Phân loại", 108);
            AddFillCol(dgvDetails, "dW", "W đo", 52);
            AddFillCol(dgvDetails, "dLen", "Dài (m)", 60);
            AddFillCol(dgvDetails, "dArea", "DT (m²)", 60);
            AddFillCol(dgvDetails, "dStatus", "Trạng thái QA", 118);
            AddFillCol(dgvDetails, "dHandle", "Handle", 60);

            for (int i = 0; i < dgvDetails.Columns.Count; i++)
            {
                dgvDetails.Columns[i].ReadOnly = (i != 1);
            }
            dgvDetails.CellClick += OnDetailCellClick;
            dgvDetails.SelectionChanged += OnDetailSelectionChanged;
            dgvDetails.CellDoubleClick += OnDetailDoubleClick;
            dgvDetails.CellEndEdit += OnDetailCellEndEdit;
            t.Controls.Add(dgvDetails, 0, 2);

            card.Controls.Add(t);
            return card;
        }

        // TAB 1: FULL-WIDTH DEDICATED SUMMARY VIEW (PHẦN 4 & PHẦN 5)
        private Panel BuildTabViewSummary()
        {
            Panel host = new Panel();
            host.Dock = DockStyle.Fill;

            splitSummaryCards = new SplitContainer();
            splitSummaryCards.Size = new Size(760, 520);
            splitSummaryCards.Orientation = Orientation.Horizontal;
            splitSummaryCards.SplitterWidth = 8;
            splitSummaryCards.Panel1MinSize = 110;
            splitSummaryCards.Panel2MinSize = 110;
            splitSummaryCards.SplitterDistance = 250;
            splitSummaryCards.Dock = DockStyle.Fill;
            splitSummaryCards.BackColor = Color.Transparent;

            splitSummaryCards.Panel1.Controls.Add(BuildCardMainSummary());
            splitSummaryCards.Panel2.Controls.Add(BuildCardFittingSummary());

            host.Controls.Add(splitSummaryCards);
            return host;
        }

        private Control BuildCardMainSummary()
        {
            RoundedCardPanel card = RegisterCard();
            card.Dock = DockStyle.Fill;
            card.Padding = new Padding(10, 8, 10, 10);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = 1;
            t.RowCount = 2;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            lblMainTotal = new Label();
            lblMainTotal.Text = "0.00 m  |  0.00 m²";
            lblMainTotal.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            lblMainTotal.AutoSize = true;
            lblMainTotal.Anchor = AnchorStyles.Right;
            t.Controls.Add(BuildCardHeaderBand("4. PHẦN ỐNG THẲNG / TUYẾN CHÍNH (Click dòng để chọn cả nhóm trên CAD)", lblMainTotal), 0, 0);

            dgvMainSummary = CreateThemedGrid();
            dgvMainSummary.ReadOnly = true;
            dgvMainSummary.Margin = new Padding(0, 6, 0, 0);
            AddFillCol(dgvMainSummary, "mKind", "Loại tuyến", 95);
            AddFillCol(dgvMainSummary, "mSpec", "Kích thước / Quy cách", 110);
            AddFillCol(dgvMainSummary, "mThk", "Dày tôn", 60);
            AddFillCol(dgvMainSummary, "mQty", "Số đoạn", 54);
            AddFillCol(dgvMainSummary, "mLen", "Tổng dài (m)", 84);
            AddFillCol(dgvMainSummary, "mArea", "DT tôn (m²)", 84);
            AddFillCol(dgvMainSummary, "mAreaW", "Có hao hụt", 80);
            dgvMainSummary.CellClick += OnMainSummaryCellClick;
            t.Controls.Add(dgvMainSummary, 0, 1);

            card.Controls.Add(t);
            return card;
        }

        private Control BuildCardFittingSummary()
        {
            RoundedCardPanel card = RegisterCard();
            card.Dock = DockStyle.Fill;
            card.Padding = new Padding(10, 8, 10, 10);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = 1;
            t.RowCount = 2;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            lblFittingTotal = new Label();
            lblFittingTotal.Text = "0 cái/bộ  |  0.00 m²";
            lblFittingTotal.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            lblFittingTotal.AutoSize = true;
            lblFittingTotal.Anchor = AnchorStyles.Right;
            t.Controls.Add(BuildCardHeaderBand("5. PHẦN PHỤ KIỆN, BỘ CHIA GAS & THIẾT BỊ (Click dòng để chọn cả nhóm)", lblFittingTotal), 0, 0);

            dgvFittingSummary = CreateThemedGrid();
            dgvFittingSummary.ReadOnly = true;
            dgvFittingSummary.Margin = new Padding(0, 6, 0, 0);
            AddFillCol(dgvFittingSummary, "fKind", "Phân loại", 112);
            AddFillCol(dgvFittingSummary, "fSpec", "Quy cách / Model / Block", 145);
            AddFillCol(dgvFittingSummary, "fUnit", "ĐVT", 46);
            AddFillCol(dgvFittingSummary, "fQty", "SL", 48);
            AddFillCol(dgvFittingSummary, "fLen", "Dài tim (m)", 74);
            AddFillCol(dgvFittingSummary, "fArea", "DT tôn (m²)", 74);
            dgvFittingSummary.CellClick += OnFittingSummaryCellClick;
            t.Controls.Add(dgvFittingSummary, 0, 1);

            card.Controls.Add(t);
            return card;
        }

        // TAB 2: CLEAN DEDICATED SETTINGS TAB (PHẦN 3 + EXPORT CONFIG)
        private Panel BuildTabViewSettings()
        {
            RoundedCardPanel card = RegisterCard();
            card.Dock = DockStyle.Fill;
            card.Padding = new Padding(14, 10, 14, 14);
            card.AutoScroll = true;

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Top;
            t.AutoSize = true;
            t.ColumnCount = 1;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            t.RowCount = 5;
            for (int i = 0; i < 5; i++) t.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            t.Controls.Add(BuildCardHeaderBand("CÀI ĐẶT THÔNG SỐ QUÉT & CHUYỂN ĐỔI HTS / VCS (LƯU RIÊNG THEO HỆ)", null), 0, 0);

            // Row 1: Target layer + Prefix + Turn off source
            TableLayoutPanel rExp = new TableLayoutPanel();
            rExp.Dock = DockStyle.Top;
            rExp.AutoSize = true;
            rExp.ColumnCount = 5;
            rExp.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            rExp.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55f));
            rExp.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            rExp.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84f));
            rExp.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45f));
            rExp.Margin = new Padding(0, 12, 0, 8);

            rExp.Controls.Add(CreateFieldLabel("Layer đích HTS:"), 0, 0);
            txtTargetLayer = CreateThemedTextBox("HTS-HVAC-OG");
            rExp.Controls.Add(txtTargetLayer, 1, 0);

            rExp.Controls.Add(CreateFieldLabel("Tiền tố Block:"), 2, 0);
            txtPrefix = CreateThemedTextBox("HTS");
            rExp.Controls.Add(txtPrefix, 3, 0);

            chkTurnOffSource = CreateThemedCheckBox("Tự tắt Layer gốc khi chuyển HTS/VCS", true);
            chkTurnOffSource.Margin = new Padding(12, 5, 0, 0);
            rExp.Controls.Add(chkTurnOffSource, 4, 0);
            t.Controls.Add(rExp, 0, 1);

            // Row 2: Default H + Tol W + Search Radius
            TableLayoutPanel rGeo = new TableLayoutPanel();
            rGeo.Dock = DockStyle.Top;
            rGeo.AutoSize = true;
            rGeo.ColumnCount = 6;
            rGeo.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            rGeo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33f));
            rGeo.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            rGeo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33f));
            rGeo.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            rGeo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34f));
            rGeo.Margin = new Padding(0, 4, 0, 8);

            rGeo.Controls.Add(CreateFieldLabel("H mặc định (mm):"), 0, 0);
            numDefaultH = CreateThemedNum(0, 5000, 300, 0);
            rGeo.Controls.Add(numDefaultH, 1, 0);

            rGeo.Controls.Add(CreateFieldLabel("Sai số W (±mm):"), 2, 0);
            numTolW = CreateThemedNum(1, 200, 15, 0);
            rGeo.Controls.Add(numTolW, 3, 0);

            rGeo.Controls.Add(CreateFieldLabel("Bán kính tìm Text (mm):"), 4, 0);
            numTextRadius = CreateThemedNum(100, 20000, 1800, 0);
            rGeo.Controls.Add(numTextRadius, 5, 0);
            t.Controls.Add(rGeo, 0, 2);

            // Row 3: Waste % + Drawing Units
            TableLayoutPanel rUnit = new TableLayoutPanel();
            rUnit.Dock = DockStyle.Top;
            rUnit.AutoSize = true;
            rUnit.ColumnCount = 4;
            rUnit.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            rUnit.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120f));
            rUnit.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            rUnit.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120f));
            rUnit.Margin = new Padding(0, 4, 0, 10);

            rUnit.Controls.Add(CreateFieldLabel("Hệ số hao hụt (%):"), 0, 0);
            numWaste = CreateThemedNum(0, 100, 0, 1);
            rUnit.Controls.Add(numWaste, 1, 0);

            rUnit.Controls.Add(CreateFieldLabel("Đơn vị bản vẽ CAD:"), 2, 0);
            cboUnits = new ComboBox();
            cboUnits.Dock = DockStyle.Fill;
            cboUnits.DropDownStyle = ComboBoxStyle.DropDownList;
            cboUnits.FlatStyle = FlatStyle.Flat;
            cboUnits.Items.AddRange(new object[] { "mm", "m" });
            cboUnits.SelectedIndex = 0;
            cboUnits.Margin = new Padding(4, 3, 0, 2);
            _inputControls.Add(cboUnits);
            rUnit.Controls.Add(cboUnits, 3, 0);
            t.Controls.Add(rUnit, 0, 3);

            // Row 4: Smart detection toggles
            FlowLayoutPanel rChk = new FlowLayoutPanel();
            rChk.Dock = DockStyle.Top;
            rChk.AutoSize = true;
            rChk.FlowDirection = FlowDirection.TopDown;
            rChk.Margin = new Padding(0, 6, 0, 0);

            chkPropagate = CreateThemedCheckBox("Tự động lan truyền kích thước (W×H / DN / Ø) sang các đoạn ống nối tiếp", true);
            chkPropagate.Margin = new Padding(0, 3, 0, 5);
            rChk.Controls.Add(chkPropagate);

            chkIncludeBlocks = CreateThemedCheckBox("Đếm các Block thiết bị / phụ kiện nằm trên Layer nguồn", true);
            chkIncludeBlocks.Margin = new Padding(0, 3, 0, 5);
            rChk.Controls.Add(chkIncludeBlocks);

            chkIncludeGrillesDampers = CreateThemedCheckBox("Tự nhận diện Miệng gió, Van gió (HVAC) & Bộ chia gas Refnet (Ống Gas)", true);
            chkIncludeGrillesDampers.Margin = new Padding(0, 3, 0, 5);
            rChk.Controls.Add(chkIncludeGrillesDampers);
            t.Controls.Add(rChk, 0, 4);

            card.Controls.Add(t);
            return card;
        }

        private Panel BuildBasketView()
        {
            RoundedCardPanel card = RegisterCard();
            card.Dock = DockStyle.Fill;
            card.Padding = new Padding(12, 10, 12, 12);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = 1;
            t.RowCount = 3;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 118f));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            lblBasketTotals = new Label();
            lblBasketTotals.Text = "0 lượt quét";
            lblBasketTotals.Font = new Font("Segoe UI", 8.75f, FontStyle.Bold);
            lblBasketTotals.AutoSize = true;
            t.Controls.Add(BuildCardHeaderBand("DANH SÁCH CÁC HỆ ĐÃ LƯU VÀO GIỎ TỔNG HỢP", lblBasketTotals), 0, 0);

            TableLayoutPanel topArea = new TableLayoutPanel();
            topArea.Dock = DockStyle.Fill;
            topArea.ColumnCount = 2;
            topArea.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            topArea.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 148f));
            topArea.Margin = new Padding(0, 8, 0, 8);

            lstBasketEntries = new ListBox();
            lstBasketEntries.Dock = DockStyle.Fill;
            lstBasketEntries.BorderStyle = BorderStyle.FixedSingle;
            lstBasketEntries.Font = new Font("Segoe UI", 9.0f);
            _inputControls.Add(lstBasketEntries);
            topArea.Controls.Add(lstBasketEntries, 0, 0);

            FlowLayoutPanel bBtns = new FlowLayoutPanel();
            bBtns.Dock = DockStyle.Fill;
            bBtns.FlowDirection = FlowDirection.TopDown;
            bBtns.Padding = new Padding(8, 0, 0, 0);

            RoundedButton btnDelOne = new RoundedButton();
            btnDelOne.Text = "Xóa lượt chọn";
            btnDelOne.Size = new Size(132, 32);
            btnDelOne.NormalColor = Color.FromArgb(185, 28, 28);
            btnDelOne.HoverColor = Color.FromArgb(220, 38, 38);
            btnDelOne.ForeColor = Color.White;
            btnDelOne.Margin = new Padding(0, 0, 0, 6);
            btnDelOne.Click += OnRemoveBasketEntryClick;
            bBtns.Controls.Add(btnDelOne);

            RoundedButton btnDelAll = CreateSecondaryBtn("Xóa sạch Giỏ", 132, 32);
            btnDelAll.Click += OnClearBasketClick;
            bBtns.Controls.Add(btnDelAll);

            topArea.Controls.Add(bBtns, 1, 0);
            t.Controls.Add(topArea, 0, 1);

            dgvBasketSummary = CreateThemedGrid();
            dgvBasketSummary.ReadOnly = true;
            AddFillCol(dgvBasketSummary, "bSys", "Hệ", 72);
            AddFillCol(dgvBasketSummary, "bMat", "Loại vật tư", 160);
            AddFillCol(dgvBasketSummary, "bKind", "Phân loại", 104);
            AddFillCol(dgvBasketSummary, "bSpec", "Quy cách", 104);
            AddFillCol(dgvBasketSummary, "bUnit", "ĐVT", 44);
            AddFillCol(dgvBasketSummary, "bQty", "SL", 48);
            AddFillCol(dgvBasketSummary, "bLen", "Tổng dài (m)", 78);
            AddFillCol(dgvBasketSummary, "bArea", "DT tôn (m²)", 78);
            AddFillCol(dgvBasketSummary, "bAreaW", "DT + HH", 74);
            t.Controls.Add(dgvBasketSummary, 0, 2);

            card.Controls.Add(t);
            return card;
        }

        // =========================================================================
        // CLEAN FOOTER BAR (STEP 4: OUTPUT ACTIONS ONLY - AUTO-ENABLED AFTER SCAN!)
        // =========================================================================
        private Panel BuildFooterBar()
        {
            Panel footer = new Panel();
            footer.Dock = DockStyle.Bottom;
            footer.AutoSize = true;
            footer.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            footer.Padding = new Padding(0, 6, 0, 2);

            TableLayoutPanel bar = new TableLayoutPanel();
            bar.Dock = DockStyle.Top;
            bar.Height = 38;
            bar.ColumnCount = 4;
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24f));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24f));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26f));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26f));
            bar.RowCount = 1;
            bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            btnFooterExcel = new RoundedButton();
            btnFooterExcel.Text = "⬇  XUẤT EXCEL";
            btnFooterExcel.Dock = DockStyle.Fill;
            btnFooterExcel.Margin = new Padding(0, 0, 6, 0);
            btnFooterExcel.Click += OnExportExcelSmartClick;
            bar.Controls.Add(btnFooterExcel, 0, 0);

            btnFooterCadTable = new RoundedButton();
            btnFooterCadTable.Text = "▤  TẠO BẢNG CAD";
            btnFooterCadTable.Dock = DockStyle.Fill;
            btnFooterCadTable.Margin = new Padding(0, 0, 6, 0);
            btnFooterCadTable.Click += OnExportCadTableSmartClick;
            bar.Controls.Add(btnFooterCadTable, 1, 0);

            btnFooterSaveBasket = new RoundedButton();
            btnFooterSaveBasket.Text = "+  LƯU GIỎ TỔNG (0)";
            btnFooterSaveBasket.Dock = DockStyle.Fill;
            btnFooterSaveBasket.Margin = new Padding(0, 0, 6, 0);
            btnFooterSaveBasket.Click += OnAddToBasketClick;
            bar.Controls.Add(btnFooterSaveBasket, 2, 0);

            btnFooterConvert = new RoundedButton();
            btnFooterConvert.Text = "⚡  CHUYỂN HTS / VCS";
            btnFooterConvert.Dock = DockStyle.Fill;
            btnFooterConvert.Margin = new Padding(0);
            btnFooterConvert.Click += OnConvertHtsClick;
            bar.Controls.Add(btnFooterConvert, 3, 0);

            footer.Controls.Add(bar);
            return footer;
        }

        private Panel BuildStatusStrip()
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Bottom;
            p.Height = 25;
            p.Padding = new Padding(12, 0, 4, 0);

            lblResizeGrip = new Label();
            lblResizeGrip.Text = "◢";
            lblResizeGrip.Dock = DockStyle.Right;
            lblResizeGrip.Width = 22;
            lblResizeGrip.TextAlign = ContentAlignment.BottomRight;
            lblResizeGrip.Cursor = Cursors.SizeNWSE;
            lblResizeGrip.Font = new Font("Segoe UI", 9.0f);
            lblResizeGrip.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && this.WindowState == FormWindowState.Normal)
                {
                    ReleaseCapture();
                    SendMessage(this.Handle, WM_NCLBUTTONDOWN, HT_BOTTOMRIGHT, 0);
                }
            };
            p.Controls.Add(lblResizeGrip);

            lblStatus = new Label();
            lblStatus.Dock = DockStyle.Fill;
            lblStatus.Font = new Font("Segoe UI", 8.25f);
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            lblStatus.AutoEllipsis = true;
            lblStatus.Text = "Bước 1: Chọn vùng cần bóc (hoặc Toàn bản vẽ) -> Bước 2: Pick mẫu CAD -> Bước 3: Quét BKL.";
            p.Controls.Add(lblStatus);
            return p;
        }

        // =========================================================================
        // PROGRESSIVE WORKFLOW STATE ENGINE (LIGHT UP CURRENT STEP, DISABLE INVALID)
        // =========================================================================
        private void UpdateWorkflowButtonStates()
        {
            ThemePalette p = ThemeManager.Current;
            bool step1Done = (_useWindow && _hasWindow) || _fullDrawingChosen;
            bool step2Done = (_checkedLayers.Count > 0);
            bool hasResults = (_lastResult != null && _lastResult.Items.Count > 0);
            bool hasWarnings = (_lastResult != null && _lastResult.WarningCount > 0);

            // Step 1 labels
            if (_useWindow && _hasWindow)
            {
                btnStep1Window.Text = "✓ Vùng " + _windowLabel;
            }
            else
            {
                btnStep1Window.Text = "1. Pick vùng";
            }
            btnStep1Full.Text = (_fullDrawingChosen && !_useWindow) ? "✓ Toàn bản vẽ" : "Toàn bản vẽ";

            // Step 2 labels
            btnStep2PickCad.Text = step2Done
                ? string.Format("✓ 2. Đã chọn ({0})", _checkedLayers.Count)
                : "2. Pick mẫu CAD";
            btnStep2ClearLayer.Visible = step2Done;

            // Step 3 labels & enabled state
            btnStep3Scan.Enabled = step2Done;
            btnStep3Scan.Text = hasResults ? "↻ 3. Quét lại" : "▶ 3. QUÉT BÓC KL";

            // Color styling by active phase
            Color doneBg = p.IsDark ? Color.FromArgb(14, 52, 42) : Color.FromArgb(209, 250, 229);
            Color doneHover = p.IsDark ? Color.FromArgb(18, 72, 58) : Color.FromArgb(167, 243, 208);
            Color doneFg = p.IsDark ? Color.FromArgb(110, 231, 183) : Color.FromArgb(6, 95, 70);
            Color doneBorder = p.AccentGreen;

            // Step 1 button visual
            if (!step1Done && !step2Done)
            {
                // Phase 1: Highlight Step 1!
                StyleBtnAccent(btnStep1Window, p.PrimaryBlue, p.PrimaryBlueHover, Color.White);
                StyleBtnSecondary(btnStep1Full, p);
            }
            else if (_useWindow && _hasWindow)
            {
                StyleBtnCompleted(btnStep1Window, doneBg, doneHover, doneFg, doneBorder);
                StyleBtnSecondary(btnStep1Full, p);
            }
            else
            {
                StyleBtnSecondary(btnStep1Window, p);
                StyleBtnCompleted(btnStep1Full, doneBg, doneHover, doneFg, doneBorder);
            }

            // Step 2 button visual
            if (step1Done && !step2Done)
            {
                // Phase 2: Highlight Step 2!
                StyleBtnAccent(btnStep2PickCad, p.PrimaryBlue, p.PrimaryBlueHover, Color.White);
            }
            else if (step2Done)
            {
                StyleBtnCompleted(btnStep2PickCad, doneBg, doneHover, doneFg, doneBorder);
            }
            else
            {
                StyleBtnSecondary(btnStep2PickCad, p);
            }

            // Step 3 button visual
            if (step2Done && !hasResults)
            {
                // Phase 3: Highlight Step 3!
                StyleBtnAccent(btnStep3Scan, p.PrimaryBlue, p.PrimaryBlueHover, Color.White);
            }
            else if (step2Done && hasResults)
            {
                StyleBtnSecondary(btnStep3Scan, p);
            }
            else
            {
                StyleBtnAccent(btnStep3Scan, p.PrimaryBlue, p.PrimaryBlueHover, Color.White); // Painted disabled automatically
            }

            // QA & Batch edit controls (enabled only when results exist)
            btnCheckQa.Enabled = hasWarnings;
            btnApplyBatch.Enabled = hasResults;

            // Step 4 Footer Export Buttons: Enabled ONLY when there is data to export/convert!
            bool canExport = _isBasketMode ? (_basket.Count > 0) : hasResults;
            btnFooterExcel.Enabled = canExport;
            btnFooterCadTable.Enabled = canExport;
            btnFooterSaveBasket.Enabled = !_isBasketMode && hasResults;
            btnFooterConvert.Enabled = !_isBasketMode && hasResults;

            StyleBtnAccent(btnFooterExcel, p.PrimaryBlue, p.PrimaryBlueHover, Color.White);
            StyleBtnAccent(btnFooterCadTable, p.AccentCyan, p.IsDark ? Color.FromArgb(14, 165, 233) : Color.FromArgb(3, 105, 161), Color.White);
            StyleBtnAccent(btnFooterSaveBasket, p.AccentGreen, p.IsDark ? Color.FromArgb(34, 211, 153) : Color.FromArgb(15, 118, 110), Color.White);
            StyleBtnAccent(btnFooterConvert, p.AccentOrange, p.IsDark ? Color.FromArgb(251, 146, 60) : Color.FromArgb(194, 65, 12), Color.White);

            // Resize step buttons smoothly if text grew
            btnStep1Window.Width = Math.Max(112, TextRenderer.MeasureText(btnStep1Window.Text, btnStep1Window.Font).Width + 24);
            btnStep2PickCad.Width = Math.Max(128, TextRenderer.MeasureText(btnStep2PickCad.Text, btnStep2PickCad.Font).Width + 24);

            // Update View Tab badges
            int itemCount = _lastResult != null ? _lastResult.Items.Count : 0;
            int warnCount = _lastResult != null ? _lastResult.WarningCount : 0;
            int sumGroups = _displayedMainRows.Count + _displayedFittingRows.Count;

            tabDetails.Text = warnCount > 0
                ? string.Format("Chi tiết & QA ({0} | {1}!)", itemCount, warnCount)
                : string.Format("Chi tiết & QA ({0})", itemCount);
            tabSummary.Text = sumGroups > 0
                ? string.Format("Tổng hợp 4 & 5 ({0})", sumGroups)
                : "Tổng hợp KL 4 & 5";
            tabDetails.Width = Math.Max(148, TextRenderer.MeasureText(tabDetails.Text, tabDetails.Font).Width + 24);
            tabSummary.Width = Math.Max(152, TextRenderer.MeasureText(tabSummary.Text, tabSummary.Font).Width + 24);
            tabDetails.Invalidate();
            tabSummary.Invalidate();

            // Update Sidebar badge for current system
            SidebarNavButton curNav;
            if (_sysNavMap.TryGetValue(_currentSystem, out curNav))
            {
                curNav.BadgeText = itemCount > 0 ? itemCount.ToString() : "";
                curNav.Invalidate();
            }
        }

        private static void StyleBtnAccent(RoundedButton b, Color normal, Color hover, Color fg)
        {
            b.NormalColor = normal;
            b.HoverColor = hover;
            b.ForeColor = fg;
            b.DrawBorder = false;
            b.Invalidate();
        }

        private static void StyleBtnSecondary(RoundedButton b, ThemePalette p)
        {
            b.NormalColor = p.SecondaryBtnBg;
            b.HoverColor = p.SecondaryBtnHover;
            b.ForeColor = p.SecondaryBtnFg;
            b.DrawBorder = true;
            b.BorderCol = p.CardBorder;
            b.Invalidate();
        }

        private static void StyleBtnCompleted(RoundedButton b, Color bg, Color hover, Color fg, Color border)
        {
            b.NormalColor = bg;
            b.HoverColor = hover;
            b.ForeColor = fg;
            b.DrawBorder = true;
            b.BorderCol = border;
            b.Invalidate();
        }

        // =========================================================================
        // PER-SYSTEM ISOLATED STATE SAVE / LOAD
        // =========================================================================
        private SystemSessionState GetOrCreateSystemState(MepSystemType sys)
        {
            SystemSessionState st;
            if (!_systemStates.TryGetValue(sys, out st))
            {
                st = SystemSessionState.CreateDefault(sys);
                _systemStates[sys] = st;
            }
            return st;
        }

        private void SaveCurrentSystemState()
        {
            SystemSessionState st = GetOrCreateSystemState(_currentSystem);
            st.SelectedLayers = new HashSet<string>(_checkedLayers, StringComparer.OrdinalIgnoreCase);
            st.UseWindow = _useWindow;
            st.HasWindow = _hasWindow;
            st.FullDrawingChosen = _fullDrawingChosen;
            st.WinMin = _winMin;
            st.WinMax = _winMax;
            st.WindowLabel = _windowLabel;
            st.MaterialName = cboMaterial.Text ?? "";
            st.TargetLayer = txtTargetLayer.Text ?? "";
            st.HtsPrefix = txtPrefix.Text ?? "HTS";
            st.TurnOffSource = chkTurnOffSource.Checked;
            st.DefaultH = numDefaultH.Value;
            st.TolW = numTolW.Value;
            st.TextRadius = numTextRadius.Value;
            st.Waste = numWaste.Value;
            st.UnitIndex = cboUnits.SelectedIndex >= 0 ? cboUnits.SelectedIndex : 0;
            st.Propagate = chkPropagate.Checked;
            st.IncludeBlocks = chkIncludeBlocks.Checked;
            st.IncludeAccessories = chkIncludeGrillesDampers.Checked;
            st.OnlyQa = chkOnlyQa.Checked;
            st.BatchSpec = txtBatchSpec.Text ?? "";
            st.ActiveViewTab = _activeViewTab;
            st.LastConfig = _lastConfig ?? new TakeoffConfig();
            st.LastResult = _lastResult ?? new TakeoffResult();
        }

        private void LoadSystemState(MepSystemType sys, bool savePrevious)
        {
            if (savePrevious)
            {
                SaveCurrentSystemState();
            }

            _isLoadingState = true;
            _currentSystem = sys;
            _isBasketMode = false;

            pnlBasketView.Visible = false;
            pnlSystemHost.Visible = true;
            flpViewTabs.Visible = true;
            lblBasketHeaderTitle.Visible = false;

            foreach (SidebarNavButton nb in _sysNavs) nb.IsActive = false;
            SidebarNavButton activeNav;
            if (_sysNavMap.TryGetValue(sys, out activeNav)) activeNav.IsActive = true;
            foreach (SidebarNavButton nb in _sysNavs) nb.Invalidate();

            SystemSessionState st = GetOrCreateSystemState(sys);

            // Restore layers & region (COMPLETELY INDEPENDENT per system!)
            _checkedLayers = new HashSet<string>(st.SelectedLayers, StringComparer.OrdinalIgnoreCase);
            _useWindow = st.UseWindow;
            _hasWindow = st.HasWindow;
            _fullDrawingChosen = st.FullDrawingChosen;
            _winMin = st.WinMin;
            _winMax = st.WinMax;
            _windowLabel = st.WindowLabel ?? "";
            _lastConfig = st.LastConfig ?? new TakeoffConfig();
            _lastResult = st.LastResult ?? new TakeoffResult();

            // Populate material presets for this system
            string[] mats = SystemPresets.GetMaterialPresets(sys);
            cboMaterial.Items.Clear();
            cboMaterial.Items.AddRange(mats);
            cboMaterial.Text = string.IsNullOrEmpty(st.MaterialName) && mats.Length > 0 ? mats[0] : st.MaterialName;

            txtTargetLayer.Text = string.IsNullOrEmpty(st.TargetLayer) ? SystemPresets.GetDefaultTargetLayer(sys) : st.TargetLayer;
            txtPrefix.Text = string.IsNullOrEmpty(st.HtsPrefix) ? "HTS" : st.HtsPrefix;
            chkTurnOffSource.Checked = st.TurnOffSource;
            numDefaultH.Value = Math.Max(numDefaultH.Minimum, Math.Min(numDefaultH.Maximum, st.DefaultH));
            numTolW.Value = Math.Max(numTolW.Minimum, Math.Min(numTolW.Maximum, st.TolW));
            numTextRadius.Value = Math.Max(numTextRadius.Minimum, Math.Min(numTextRadius.Maximum, st.TextRadius));
            numWaste.Value = Math.Max(numWaste.Minimum, Math.Min(numWaste.Maximum, st.Waste));
            cboUnits.SelectedIndex = (st.UnitIndex == 1) ? 1 : 0;
            chkPropagate.Checked = st.Propagate;
            chkIncludeBlocks.Checked = st.IncludeBlocks;
            chkIncludeGrillesDampers.Checked = st.IncludeAccessories;
            chkOnlyQa.Checked = st.OnlyQa;
            txtBatchSpec.Text = st.BatchSpec;

            // Update accessories checkbox caption contextually for the selected system
            if (sys == MepSystemType.RefAndCondensate)
            {
                chkIncludeGrillesDampers.Text = "Tự nhận diện Bộ chia gas (Refnet), Bẫy dầu & Bơm nước ngưng";
            }
            else if (sys == MepSystemType.HvacDuct || sys == MepSystemType.FireProtection)
            {
                chkIncludeGrillesDampers.Text = "Tự nhận diện Miệng gió (SAG/RAG), Van gió (VCD/FD) & Tiêu âm";
            }
            else
            {
                chkIncludeGrillesDampers.Text = "Tự nhận diện phụ kiện & ký hiệu nhãn kèm theo";
            }

            UpdateSelectedLayersText();
            BindSplitSummaries();
            BindDetailsGrid();

            lblDetailTitle.Text = string.Format("BẢNG CHI TIẾT ĐỐI TƯỢNG & QA ({0} mục | {1} cảnh báo)",
                _lastResult.Items.Count, _lastResult.WarningCount);

            SwitchViewTab(st.ActiveViewTab);
            _isLoadingState = false;
            UpdateWorkflowButtonStates();

            if (_lastResult.Items.Count > 0)
            {
                SetStatus(string.Format("[{0}] Đã khôi phục {1} đối tượng đã quét | Dài: {2:0.00} m | DT: {3:0.00} m².",
                    SystemPresets.GetSystemCode(sys), _lastResult.Items.Count, _lastResult.GrandTotalLengthM, _lastResult.GrandTotalAreaM2));
            }
            else
            {
                SetStatus(string.Format("[{0}] Sẵn sàng — Bước 1: Pick vùng (hoặc Toàn bản vẽ) -> Bước 2: Pick mẫu CAD -> Bước 3: Quét.",
                    SystemPresets.GetSystemDisplayName(sys)));
            }
        }

        private void SelectSystem(MepSystemType sys)
        {
            if (!_isBasketMode && sys == _currentSystem) return;
            LoadSystemState(sys, true);
        }

        private void SwitchViewTab(int tabIndex)
        {
            _activeViewTab = tabIndex;
            pnlViewDetails.Visible = (tabIndex == 0);
            pnlViewSummary.Visible = (tabIndex == 1);
            pnlViewSettings.Visible = (tabIndex == 2);

            tabDetails.IsActive = (tabIndex == 0);
            tabSummary.IsActive = (tabIndex == 1);
            tabSettings.IsActive = (tabIndex == 2);
            tabDetails.Invalidate();
            tabSummary.Invalidate();
            tabSettings.Invalidate();

            if (tabIndex == 1)
            {
                UpdateSummarySplit();
            }
        }

        private void ShowBasketView()
        {
            if (!_isBasketMode) SaveCurrentSystemState();
            _isBasketMode = true;

            foreach (SidebarNavButton nb in _sysNavs) nb.IsActive = false;
            navBasket.IsActive = true;
            foreach (SidebarNavButton nb in _sysNavs) nb.Invalidate();

            pnlSystemHost.Visible = false;
            pnlBasketView.Visible = true;
            flpViewTabs.Visible = false;
            lblBasketHeaderTitle.Visible = true;
            BindBasketView();
            UpdateWorkflowButtonStates();
        }

        // =========================================================================
        // DUAL THEME ENGINE
        // =========================================================================
        private void OnToggleThemeClick(object sender, EventArgs e)
        {
            _isDarkMode = !_isDarkMode;
            ThemeManager.Current = _isDarkMode ? ThemeManager.PureBlackDark : ThemeManager.LightBlueWhite;
            ThemeManager.SaveDarkPref(_isDarkMode);
            ApplyCurrentTheme();
        }

        private void ApplyCurrentTheme()
        {
            ThemePalette p = ThemeManager.Current;
            this.SuspendLayout();

            this.BackColor = p.WindowBg;
            this.ForeColor = p.TextPrimary;

            pnlBodyWrap.BackColor = p.WindowBg;
            pnlRightRoot.BackColor = p.WindowBg;
            pnlMainContainer.BackColor = p.WindowBg;
            pnlFooterBar.BackColor = p.WindowBg;
            pnlSidebar.BackColor = p.SidebarBg;
            pnlSidebarDivider.BackColor = p.CardBorder;
            if (splitSummaryCards != null) splitSummaryCards.BackColor = p.WindowBg;

            // Top Tab Bar
            pnlTopTabBar.BackColor = p.IsDark ? Color.FromArgb(10, 11, 14) : Color.White;
            pnlTopTabDivider.BackColor = p.CardBorder;
            btnToggleSide.ForeColor = p.IsDark ? Color.White : ThemeManager.BrandNavy;
            lblBasketHeaderTitle.ForeColor = p.IsDark ? Color.White : ThemeManager.BrandNavy;

            Color winBtnBg = p.IsDark ? Color.FromArgb(26, 29, 38) : Color.FromArgb(52, 59, 156);
            btnWinMin.BackColor = winBtnBg;
            btnWinMax.BackColor = winBtnBg;
            btnWinClose.BackColor = Color.FromArgb(200, 45, 55);

            // Sidebar Header & Logo
            pnlLogoCard.FillColor = Color.White;
            pnlLogoCard.BorderColor = p.IsDark ? p.AccentCyan : ThemeManager.BrandNavy;
            pnlLogoCard.BackColor = Color.White;
            pnlLogoCard.Invalidate();

            lblSideDocName.ForeColor = p.IsDark ? p.AccentCyan : ThemeManager.BrandNavy;
            lblSideCopy.ForeColor = p.TextMuted;

            btnThemeToggle.Text = p.IsDark ? "☀ Sáng" : "☾ Đen";
            btnThemeToggle.NormalColor = p.IsDark ? Color.FromArgb(28, 32, 44) : Color.FromArgb(238, 244, 255);
            btnThemeToggle.HoverColor = p.IsDark ? Color.FromArgb(44, 50, 68) : Color.FromArgb(219, 234, 254);
            btnThemeToggle.ForeColor = p.IsDark ? Color.FromArgb(250, 204, 21) : ThemeManager.BrandNavy;
            btnThemeToggle.BorderCol = p.IsDark ? Color.FromArgb(70, 76, 98) : p.CardBorder;
            btnThemeToggle.Invalidate();

            foreach (Label gl in _navGroupLabels) gl.ForeColor = p.TextMuted;
            foreach (SidebarNavButton nb in _sysNavs) nb.Invalidate();
            tabDetails.Invalidate();
            tabSummary.Invalidate();
            tabSettings.Invalidate();

            // Cards & Labels
            foreach (RoundedCardPanel card in _allCards) card.ApplyPalette(p);
            foreach (Panel hb in _cardHeaderBands) hb.BackColor = p.CardHeaderBg;
            foreach (Label hl in _cardHeaderLabels) hl.ForeColor = p.IsDark ? Color.White : ThemeManager.BrandNavy;
            foreach (Label fl in _fieldLabels) fl.ForeColor = p.TextMuted;
            foreach (CheckBox cb in _checkBoxes) cb.ForeColor = p.TextPrimary;

            lblMainTotal.ForeColor = p.AccentCyan;
            lblFittingTotal.ForeColor = p.AccentGreen;
            lblBasketTotals.ForeColor = p.AccentGreen;
            chkOnlyQa.ForeColor = p.AccentYellow;
            UpdateSelectedLayersText();

            foreach (Control inp in _inputControls)
            {
                inp.BackColor = p.InputBg;
                inp.ForeColor = p.TextPrimary;
            }

            foreach (RoundedButton b in _secondaryButtons)
            {
                StyleBtnSecondary(b, p);
            }

            btnCheckQa.NormalColor = p.IsDark ? Color.FromArgb(46, 36, 10) : Color.FromArgb(254, 243, 199);
            btnCheckQa.HoverColor = p.IsDark ? Color.FromArgb(68, 52, 14) : Color.FromArgb(253, 230, 138);
            btnCheckQa.ForeColor = p.AccentYellow;
            btnCheckQa.DrawBorder = true;
            btnCheckQa.BorderCol = p.AccentYellow;
            btnCheckQa.Invalidate();

            // Grids
            foreach (DataGridView g in _allGrids)
            {
                g.BackgroundColor = p.GridBg;
                g.GridColor = p.CardBorder;
                g.ColumnHeadersDefaultCellStyle.BackColor = p.GridHeaderBg;
                g.ColumnHeadersDefaultCellStyle.ForeColor = p.GridHeaderFg;
                g.ColumnHeadersDefaultCellStyle.SelectionBackColor = p.GridHeaderBg;
                g.DefaultCellStyle.BackColor = p.GridRowBg;
                g.DefaultCellStyle.ForeColor = p.TextPrimary;
                g.DefaultCellStyle.SelectionBackColor = p.GridSelectBg;
                g.DefaultCellStyle.SelectionForeColor = p.GridSelectFg;
                g.AlternatingRowsDefaultCellStyle.BackColor = p.GridRowAlt;
            }
            if (_lastResult != null && _lastResult.Items.Count > 0) BindDetailsGrid();

            UpdateWorkflowButtonStates();

            pnlStatusStrip.BackColor = p.StatusBarBg;
            lblStatus.ForeColor = p.StatusBarFg;
            lblResizeGrip.ForeColor = p.StatusBarFg;

            this.ResumeLayout(true);
            this.Invalidate(true);
        }

        // =========================================================================
        // DOCUMENT SYNC & GUIDED WORKFLOW HANDLERS
        // =========================================================================
        public void RefreshActiveDocument()
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                lblSideDocName.Text = "Chưa mở bản vẽ";
                _allLayers.Clear();
                UpdateSelectedLayersText();
                return;
            }
            string file = Path.GetFileName(doc.Name);
            lblSideDocName.Text = file;
            try
            {
                _allLayers = GeometryEngine.GetAllLayerNames(doc);
                SetStatus(string.Format("Đã đồng bộ {0} Layer từ '{1}'.", _allLayers.Count, file));
            }
            catch (Exception ex)
            {
                SetStatus("Lỗi nạp Layer: " + ex.Message);
            }
        }

        private void UpdateSelectedLayersText()
        {
            ThemePalette p = ThemeManager.Current;
            if (_checkedLayers.Count == 0)
            {
                lblSelectedLayers.Text = "Layer nguồn: chưa chọn (bấm Bước 2: Pick mẫu CAD)";
                lblSelectedLayers.ForeColor = p.TextMuted;
            }
            else
            {
                List<string> list = new List<string>(_checkedLayers);
                list.Sort(StringComparer.OrdinalIgnoreCase);
                lblSelectedLayers.Text = string.Format("Layer ({0}): {1}", list.Count, string.Join(", ", list.ToArray()));
                lblSelectedLayers.ForeColor = p.AccentCyan;
            }
        }

        private void OnPickWindowClick(object sender, EventArgs e)
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) { SetStatus("Chưa có bản vẽ AutoCAD nào đang mở."); return; }

            Point3d p1 = Point3d.Origin, p2 = Point3d.Origin;
            bool ok = false;
            try
            {
                this.Hide();
                ok = CadActionsService.PickWindowRegion(doc, out p1, out p2);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi chọn vùng: " + ex.Message, "Hưng Trí BKL");
            }
            finally
            {
                this.Show();
                this.BringToFront();
            }

            if (ok)
            {
                _hasWindow = true;
                _useWindow = true;
                _fullDrawingChosen = false;
                _winMin = p1;
                _winMax = p2;
                double dx = Math.Abs(p2.X - p1.X);
                double dy = Math.Abs(p2.Y - p1.Y);
                _windowLabel = (dx > 1000 && dy > 1000)
                    ? string.Format("{0:0.#}×{1:0.#}m", dx / 1000.0, dy / 1000.0)
                    : string.Format("{0:0}×{1:0}", dx, dy);
                UpdateWorkflowButtonStates();
                SetStatus("Bước 1 hoàn tất (Đã khoanh vùng " + _windowLabel + "). Tiếp theo bấm Bước 2: Pick mẫu CAD.");
            }
        }

        private void OnChooseFullDrawingClick(object sender, EventArgs e)
        {
            _useWindow = false;
            _hasWindow = false;
            _fullDrawingChosen = true;
            _windowLabel = "";
            UpdateWorkflowButtonStates();
            SetStatus("Bước 1 hoàn tất (Phạm vi: Toàn bản vẽ). Tiếp theo bấm Bước 2: Pick mẫu CAD.");
        }

        private void OnPickLayersClick(object sender, EventArgs e)
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) { SetStatus("Chưa có bản vẽ AutoCAD nào đang mở."); return; }

            List<string> picked = new List<string>();
            try
            {
                this.Hide();
                picked = CadActionsService.PickLayersFromEntities(doc);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi Pick mẫu CAD: " + ex.Message, "Hưng Trí BKL");
            }
            finally
            {
                this.Show();
                this.BringToFront();
            }

            if (picked.Count == 0)
            {
                SetStatus("Đã hủy chọn mẫu trên CAD.");
                return;
            }
            if (!_hasWindow && !_fullDrawingChosen)
            {
                _fullDrawingChosen = true;
            }
            _allLayers = GeometryEngine.GetAllLayerNames(doc);
            foreach (string l in picked) _checkedLayers.Add(l);
            UpdateSelectedLayersText();
            UpdateWorkflowButtonStates();
            SetStatus(string.Format("Bước 2 hoàn tất ({0} Layer). Bấm Bước 3: QUÉT BÓC KL để chạy!", _checkedLayers.Count));
        }

        private void OnOpenLayerPickerClick(object sender, EventArgs e)
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc != null)
            {
                try { _allLayers = GeometryEngine.GetAllLayerNames(doc); } catch { }
            }
            using (DarkLayerPickerDialog dlg = new DarkLayerPickerDialog(_allLayers, _checkedLayers))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _checkedLayers = new HashSet<string>(dlg.SelectedLayers, StringComparer.OrdinalIgnoreCase);
                    if (_checkedLayers.Count > 0 && !_hasWindow && !_fullDrawingChosen)
                    {
                        _fullDrawingChosen = true;
                    }
                    UpdateSelectedLayersText();
                    UpdateWorkflowButtonStates();
                }
            }
        }

        private void OnClearSelectedLayersClick(object sender, EventArgs e)
        {
            _checkedLayers.Clear();
            UpdateSelectedLayersText();
            UpdateWorkflowButtonStates();
            SetStatus("Đã bỏ chọn Layer nguồn của hệ hiện tại.");
        }

        private TakeoffConfig BuildCurrentConfig()
        {
            TakeoffConfig cfg = new TakeoffConfig();
            cfg.SystemType = _currentSystem;
            cfg.SystemLabel = SystemPresets.GetSystemCode(_currentSystem);
            cfg.MaterialName = string.IsNullOrWhiteSpace(cboMaterial.Text) ? "Vật tư MEP" : cboMaterial.Text.Trim();
            cfg.TargetLayer = string.IsNullOrWhiteSpace(txtTargetLayer.Text)
                ? SystemPresets.GetDefaultTargetLayer(_currentSystem)
                : txtTargetLayer.Text.Trim();
            cfg.HtsPrefix = string.IsNullOrWhiteSpace(txtPrefix.Text) ? "HTS" : txtPrefix.Text.Trim();
            cfg.TurnOffSourceLayers = chkTurnOffSource.Checked;
            cfg.SelectedLayers = new List<string>(_checkedLayers);
            cfg.UseWindowSelection = _useWindow && _hasWindow;
            cfg.WindowMin = _winMin;
            cfg.WindowMax = _winMax;
            cfg.DefaultHeightMm = (double)numDefaultH.Value;
            cfg.WidthToleranceMm = (double)numTolW.Value;
            cfg.TextSearchRadiusMm = (double)numTextRadius.Value;
            cfg.WasteFactorPercent = (double)numWaste.Value;
            cfg.UnitScaleToMeter = (cboUnits.SelectedIndex == 1) ? 1.0 : 0.001;
            cfg.EnablePropagation = chkPropagate.Checked;
            cfg.IncludeBlocksOnLayer = chkIncludeBlocks.Checked;
            cfg.IncludeHvacGrillesAndDampers = chkIncludeGrillesDampers.Checked;
            return cfg;
        }

        private void OnScanClick(object sender, EventArgs e)
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null || _checkedLayers.Count == 0) return;

            try
            {
                Cursor.Current = Cursors.WaitCursor;
                _lastConfig = BuildCurrentConfig();
                _lastResult = GeometryEngine.RunTakeoff(doc, _lastConfig);

                BindSplitSummaries();
                BindDetailsGrid();

                lblDetailTitle.Text = string.Format("BẢNG CHI TIẾT ĐỐI TƯỢNG & QA ({0} mục | {1} cảnh báo)",
                    _lastResult.Items.Count, _lastResult.WarningCount);

                if (_activeViewTab == 2) SwitchViewTab(0);
                SaveCurrentSystemState();
                UpdateWorkflowButtonStates();

                SetStatus(string.Format("[{0}] Quét xong {1} đối tượng | Dài: {2:0.00} m | DT: {3:0.00} m² | QA: {4} cảnh báo.",
                    _lastConfig.SystemLabel, _lastResult.Items.Count, _lastResult.GrandTotalLengthM, _lastResult.GrandTotalAreaM2, _lastResult.WarningCount));
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi khi quét bản vẽ: " + ex.Message, "Hưng Trí BKL", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor.Current = Cursors.Default;
            }
        }

        // =========================================================================
        // DATA GRID BINDING & 1-CLICK AUTOCAD ZOOM + PICK
        // =========================================================================
        private void BindSplitSummaries()
        {
            _suppressSelectionZoom = true;
            dgvMainSummary.Rows.Clear();
            dgvFittingSummary.Rows.Clear();
            _displayedMainRows.Clear();
            _displayedFittingRows.Clear();

            double mainLen = 0, mainArea = 0;
            int fitCount = 0;
            double fitArea = 0;

            string straightLabel = SystemPresets.GetShapeKindLabel(EntityShapeKind.Straight);
            string pipeLabel = SystemPresets.GetShapeKindLabel(EntityShapeKind.PipeLine);
            string gasLabel = SystemPresets.GetShapeKindLabel(EntityShapeKind.CopperGasPipe);
            string condLabel = SystemPresets.GetShapeKindLabel(EntityShapeKind.CondensatePipe);

            foreach (TakeoffSummaryRow r in _lastResult.Summary)
            {
                bool isMain = string.Equals(r.ShapeKindLabel, straightLabel, StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(r.ShapeKindLabel, pipeLabel, StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(r.ShapeKindLabel, gasLabel, StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(r.ShapeKindLabel, condLabel, StringComparison.OrdinalIgnoreCase);

                if (isMain)
                {
                    _displayedMainRows.Add(r);
                    dgvMainSummary.Rows.Add(
                        r.ShapeKindLabel,
                        r.SizeSpec,
                        r.SheetThicknessMm > 0 ? r.SheetThicknessMm.ToString("0.00") : "-",
                        r.Count,
                        r.TotalLengthM.ToString("0.00"),
                        r.TotalAreaM2.ToString("0.00"),
                        r.TotalAreaWithWasteM2 > 0 ? r.TotalAreaWithWasteM2.ToString("0.00") : r.TotalLengthWithWasteM.ToString("0.00"));
                    mainLen += r.TotalLengthM;
                    mainArea += r.TotalAreaM2;
                }
                else
                {
                    _displayedFittingRows.Add(r);
                    dgvFittingSummary.Rows.Add(
                        r.ShapeKindLabel,
                        r.SizeSpec,
                        string.IsNullOrEmpty(r.PrimaryUnit) ? "cái" : r.PrimaryUnit,
                        r.Count,
                        r.TotalLengthM.ToString("0.00"),
                        r.TotalAreaM2.ToString("0.00"));
                    fitCount += r.Count;
                    fitArea += r.TotalAreaM2;
                }
            }

            dgvMainSummary.ClearSelection();
            dgvFittingSummary.ClearSelection();
            lblMainTotal.Text = string.Format("{0:0.00} m  |  {1:0.00} m²", mainLen, mainArea);
            lblFittingTotal.Text = string.Format("{0} cái/bộ  |  {1:0.00} m²", fitCount, fitArea);
            _suppressSelectionZoom = false;
        }

        private void BindDetailsGrid()
        {
            ThemePalette p = ThemeManager.Current;
            _suppressCellEvent = true;
            _suppressSelectionZoom = true;
            dgvDetails.Rows.Clear();
            _displayedDetails.Clear();

            bool onlyWarn = chkOnlyQa.Checked;
            foreach (TakeoffItem it in _lastResult.Items)
            {
                if (onlyWarn && !it.IsWarning) continue;
                _displayedDetails.Add(it);

                int idx = dgvDetails.Rows.Add(
                    it.SourceEntityType,
                    it.SizeSpec,
                    it.ShapeKindLabel,
                    it.GeomWidthMm > 0 ? it.GeomWidthMm.ToString("0") : "-",
                    it.LengthM.ToString("0.00"),
                    it.AreaM2.ToString("0.00"),
                    it.StatusLabel,
                    it.Handle);

                if (it.Status == MatchStatus.MissingText)
                {
                    dgvDetails.Rows[idx].DefaultCellStyle.BackColor = p.WarnMissingBg;
                    dgvDetails.Rows[idx].DefaultCellStyle.ForeColor = p.WarnMissingFg;
                }
                else if (it.Status == MatchStatus.SizeMismatch)
                {
                    dgvDetails.Rows[idx].DefaultCellStyle.BackColor = p.WarnMismatchBg;
                    dgvDetails.Rows[idx].DefaultCellStyle.ForeColor = p.WarnMismatchFg;
                }
                else if (it.Status == MatchStatus.ManualEdited)
                {
                    dgvDetails.Rows[idx].DefaultCellStyle.BackColor = p.EditedBg;
                    dgvDetails.Rows[idx].DefaultCellStyle.ForeColor = p.EditedFg;
                }
            }
            dgvDetails.ClearSelection();
            _suppressCellEvent = false;
            _suppressSelectionZoom = false;
        }

        private void OnDetailCellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _displayedDetails.Count) return;
            ZoomToSelectedDetailRows();
        }

        private void OnDetailSelectionChanged(object sender, EventArgs e)
        {
            if (_suppressSelectionZoom) return;
            ZoomToSelectedDetailRows();
        }

        private void ZoomToSelectedDetailRows()
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            List<TakeoffItem> selected = new List<TakeoffItem>();
            HashSet<int> indices = new HashSet<int>();
            foreach (DataGridViewRow r in dgvDetails.SelectedRows) indices.Add(r.Index);
            if (indices.Count == 0 && dgvDetails.CurrentRow != null) indices.Add(dgvDetails.CurrentRow.Index);

            foreach (int idx in indices)
            {
                if (idx >= 0 && idx < _displayedDetails.Count) selected.Add(_displayedDetails[idx]);
            }
            if (selected.Count == 0) return;

            CadActionsService.ZoomAndHighlightEntities(doc, selected);
            if (selected.Count == 1)
            {
                TakeoffItem it = selected[0];
                SetStatus(string.Format("Đã Zoom & chọn: Handle={0} ({1} | {2} | Dài {3:0.00}m)",
                    it.Handle, it.ShapeKindLabel, it.SizeSpec, it.LengthM));
            }
            else
            {
                SetStatus(string.Format("Đã Zoom & chọn {0} đối tượng trên CAD.", selected.Count));
            }
        }

        private void OnMainSummaryCellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _displayedMainRows.Count) return;
            ZoomToSummaryGroup(_displayedMainRows[e.RowIndex]);
        }

        private void OnFittingSummaryCellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _displayedFittingRows.Count) return;
            ZoomToSummaryGroup(_displayedFittingRows[e.RowIndex]);
        }

        private void ZoomToSummaryGroup(TakeoffSummaryRow row)
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null || row == null || _lastResult == null) return;

            List<TakeoffItem> matches = new List<TakeoffItem>();
            foreach (TakeoffItem it in _lastResult.Items)
            {
                if (string.Equals(it.ShapeKindLabel, row.ShapeKindLabel, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(it.SizeSpec, row.SizeSpec, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(it);
                }
            }
            if (matches.Count == 0) return;

            CadActionsService.ZoomAndHighlightEntities(doc, matches);
            SetStatus(string.Format("Đã Zoom & chọn nhóm [{0} | {1}] ({2} đối tượng trên CAD).",
                row.ShapeKindLabel, row.SizeSpec, matches.Count));
        }

        private void OnDetailDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _displayedDetails.Count) return;
            if (e.ColumnIndex == 1)
            {
                dgvDetails.CurrentCell = dgvDetails.Rows[e.RowIndex].Cells[1];
                dgvDetails.BeginEdit(true);
                return;
            }
            ZoomToSelectedDetailRows();
        }

        private void OnDetailCellEndEdit(object sender, DataGridViewCellEventArgs e)
        {
            if (_suppressCellEvent) return;
            if (e.ColumnIndex != 1 || e.RowIndex < 0 || e.RowIndex >= _displayedDetails.Count) return;

            object val = dgvDetails.Rows[e.RowIndex].Cells[1].Value;
            string newSpec = val == null ? "" : val.ToString().Trim();
            if (string.IsNullOrEmpty(newSpec)) return;

            ApplyManualSpecToItem(_displayedDetails[e.RowIndex], newSpec);
            GeometryEngine.RebuildSummary(_lastResult, _lastConfig);
            BindSplitSummaries();
            BindDetailsGrid();
            lblDetailTitle.Text = string.Format("BẢNG CHI TIẾT ĐỐI TƯỢNG & QA ({0} mục | {1} cảnh báo)",
                _lastResult.Items.Count, _lastResult.WarningCount);
            UpdateWorkflowButtonStates();
            SetStatus("Đã cập nhật quy cách '" + newSpec + "'.");
        }

        private void OnApplyBatchSpecClick(object sender, EventArgs e)
        {
            string spec = (txtBatchSpec.Text ?? "").Trim();
            if (string.IsNullOrEmpty(spec)) return;

            HashSet<int> rows = new HashSet<int>();
            foreach (DataGridViewRow r in dgvDetails.SelectedRows) rows.Add(r.Index);
            foreach (DataGridViewCell c in dgvDetails.SelectedCells) rows.Add(c.RowIndex);
            if (rows.Count == 0)
            {
                SetStatus("Chọn 1 hoặc nhiều dòng trong bảng trước khi bấm Gán dòng chọn.");
                return;
            }

            foreach (int ri in rows)
            {
                if (ri >= 0 && ri < _displayedDetails.Count)
                {
                    ApplyManualSpecToItem(_displayedDetails[ri], spec);
                }
            }
            GeometryEngine.RebuildSummary(_lastResult, _lastConfig);
            BindSplitSummaries();
            BindDetailsGrid();
            lblDetailTitle.Text = string.Format("BẢNG CHI TIẾT ĐỐI TƯỢNG & QA ({0} mục | {1} cảnh báo)",
                _lastResult.Items.Count, _lastResult.WarningCount);
            UpdateWorkflowButtonStates();
            SetStatus(string.Format("Đã gán quy cách '{0}' cho {1} đối tượng.", spec, rows.Count));
        }

        private void ApplyManualSpecToItem(TakeoffItem item, string newSpec)
        {
            ParsedSizeInfo parsed = TextSizeParser.Parse(newSpec);
            if (parsed.IsValid)
            {
                item.IsRound = parsed.IsRound;
                item.WidthMm = parsed.WidthMm;
                item.HeightMm = parsed.HeightMm;
                item.DiameterMm = parsed.DiameterMm;
                item.SizeSpec = parsed.NormalizedSpec;
            }
            else
            {
                item.SizeSpec = newSpec;
            }
            item.Status = MatchStatus.ManualEdited;
            item.StatusNote = "Kỹ sư sửa thủ công trên bảng QA";
            TextSizeParser.RecalculateItemMetrics(item, _lastConfig);
        }

        private void OnMarkQaClick(object sender, EventArgs e)
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null || _lastResult == null) return;
            int cnt = CadActionsService.DrawQaErrorMarkers(doc, _lastResult.Items, _lastConfig);
            SetStatus(cnt > 0
                ? string.Format("Đã khoanh {0} vòng cảnh báo QA trên layer '{1}'.", cnt, CadActionsService.QaLayerName)
                : "Không có lỗi QA nào cần khoanh!");
        }

        private void OnClearQaClick(object sender, EventArgs e)
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            int erased = CadActionsService.ClearQaErrorMarkers(doc);
            SetStatus(string.Format("Đã xóa {0} đối tượng đánh dấu QA trên CAD.", erased));
        }

        private void OnConvertHtsClick(object sender, EventArgs e)
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null || _lastResult == null || _lastResult.Items.Count == 0) return;

            _lastConfig = BuildCurrentConfig();
            string warnMsg = _lastResult.WarningCount > 0
                ? string.Format("\n(Lưu ý: Còn {0} cảnh báo QA — bạn có thể Cancel để sửa trước nếu muốn.)", _lastResult.WarningCount)
                : "";

            if (MessageBox.Show(
                string.Format("Chuyển {0} đối tượng sang định dạng chuẩn HTS/VCS trên Layer '{1}'?\nNét vẽ gốc được giữ nguyên an toàn; Layer gốc sẽ {2}.{3}",
                    _lastResult.Items.Count,
                    _lastConfig.TargetLayer,
                    _lastConfig.TurnOffSourceLayers ? "tự động Tắt (Off)" : "giữ nguyên",
                    warnMsg),
                "Hưng Trí — Chuyển chuẩn HTS/VCS",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Question) != DialogResult.OK)
            {
                return;
            }

            try
            {
                Cursor.Current = Cursors.WaitCursor;
                ConversionReport rep = HtsVcsConverter.ConvertToHtsVcsFormat(doc, _lastResult.Items, _lastConfig);
                RefreshActiveDocument();
                SetStatus(rep.SummaryMessage);
                MessageBox.Show(rep.SummaryMessage + "\n\nBạn có thể dùng VCS của Htools quét ngay trên layer '" + rep.TargetLayer + "'!",
                    "Hưng Trí — Hoàn tất chuyển HTS/VCS", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi chuyển đổi HTS/VCS: " + ex.Message, "Hưng Trí BKL", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor.Current = Cursors.Default;
            }
        }

        private void OnAddToBasketClick(object sender, EventArgs e)
        {
            if (_lastResult == null || _lastResult.Summary.Count == 0) return;
            BasketEntry entry = new BasketEntry();
            entry.DrawingName = _lastResult.DrawingName;
            entry.SystemLabel = _lastConfig.SystemLabel;
            entry.MaterialName = _lastConfig.MaterialName;
            entry.SourceLayersText = string.Join(", ", _lastConfig.SelectedLayers.ToArray());
            entry.WasteFactorPercent = _lastConfig.WasteFactorPercent;
            entry.SummaryRows = new List<TakeoffSummaryRow>(_lastResult.Summary);
            entry.Items = new List<TakeoffItem>(_lastResult.Items);

            _basket.Add(entry);
            UpdateBasketBadges();
            SetStatus(string.Format("Đã lưu [{0} - {1}] vào Giỏ Tổng Hợp ({2} lượt).",
                entry.SystemLabel, entry.MaterialName, _basket.Count));
        }

        private void UpdateBasketBadges()
        {
            navBasket.BadgeText = _basket.Count > 0 ? _basket.Count.ToString() : "";
            navBasket.Invalidate();
            btnFooterSaveBasket.Text = string.Format("+  LƯU GIỎ TỔNG ({0})", _basket.Count);
            btnFooterSaveBasket.Invalidate();
        }

        private void BindBasketView()
        {
            lstBasketEntries.Items.Clear();
            foreach (BasketEntry be in _basket)
            {
                lstBasketEntries.Items.Add(string.Format("[{0}] {1}  |  {2}  ({3} đối tượng | Layer: {4})",
                    be.AddedAt.ToString("HH:mm:ss"), be.SystemLabel, be.MaterialName, be.Items.Count, be.SourceLayersText));
            }
            List<TakeoffSummaryRow> merged = BuildMergedBasketSummary();
            dgvBasketSummary.Rows.Clear();
            double totLen = 0, totArea = 0;
            foreach (TakeoffSummaryRow r in merged)
            {
                dgvBasketSummary.Rows.Add(
                    r.SystemLabel, r.MaterialName, r.ShapeKindLabel, r.SizeSpec,
                    string.IsNullOrEmpty(r.PrimaryUnit) ? "m" : r.PrimaryUnit,
                    r.Count, r.TotalLengthM.ToString("0.00"), r.TotalAreaM2.ToString("0.00"),
                    r.TotalAreaWithWasteM2 > 0 ? r.TotalAreaWithWasteM2.ToString("0.00") : r.TotalLengthWithWasteM.ToString("0.00"));
                totLen += r.TotalLengthM;
                totArea += r.TotalAreaM2;
            }
            lblBasketTotals.Text = string.Format("{0} lượt  |  {1:0.00} m  |  {2:0.00} m²", _basket.Count, totLen, totArea);
            UpdateBasketBadges();
        }

        private List<TakeoffSummaryRow> BuildMergedBasketSummary()
        {
            Dictionary<string, TakeoffSummaryRow> map = new Dictionary<string, TakeoffSummaryRow>(StringComparer.OrdinalIgnoreCase);
            foreach (BasketEntry be in _basket)
            {
                foreach (TakeoffSummaryRow r in be.SummaryRows)
                {
                    string key = string.Format("{0}|{1}|{2}|{3}|{4:0.00}",
                        r.SystemLabel, r.MaterialName, r.ShapeKindLabel, r.SizeSpec, r.SheetThicknessMm);
                    TakeoffSummaryRow acc;
                    if (!map.TryGetValue(key, out acc))
                    {
                        acc = new TakeoffSummaryRow();
                        acc.SystemLabel = r.SystemLabel;
                        acc.MaterialName = r.MaterialName;
                        acc.ShapeKindLabel = r.ShapeKindLabel;
                        acc.SizeSpec = r.SizeSpec;
                        acc.SheetThicknessMm = r.SheetThicknessMm;
                        acc.PrimaryUnit = r.PrimaryUnit;
                        map[key] = acc;
                    }
                    acc.Count += r.Count;
                    acc.TotalLengthM += r.TotalLengthM;
                    acc.TotalAreaM2 += r.TotalAreaM2;
                    acc.TotalLengthWithWasteM += r.TotalLengthWithWasteM;
                    acc.TotalAreaWithWasteM2 += r.TotalAreaWithWasteM2;
                }
            }
            List<TakeoffSummaryRow> list = new List<TakeoffSummaryRow>(map.Values);
            list.Sort(delegate(TakeoffSummaryRow a, TakeoffSummaryRow b)
            {
                int c = string.Compare(a.SystemLabel, b.SystemLabel, StringComparison.OrdinalIgnoreCase);
                if (c != 0) return c;
                c = string.Compare(a.MaterialName, b.MaterialName, StringComparison.OrdinalIgnoreCase);
                if (c != 0) return c;
                return string.Compare(a.SizeSpec, b.SizeSpec, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        private void OnRemoveBasketEntryClick(object sender, EventArgs e)
        {
            int idx = lstBasketEntries.SelectedIndex;
            if (idx < 0 || idx >= _basket.Count) return;
            _basket.RemoveAt(idx);
            BindBasketView();
            UpdateWorkflowButtonStates();
        }

        private void OnClearBasketClick(object sender, EventArgs e)
        {
            if (_basket.Count == 0) return;
            if (MessageBox.Show("Xóa sạch tất cả lượt trong Giỏ Tổng Hợp?", "Hưng Trí BKL", MessageBoxButtons.YesNo) == DialogResult.Yes)
            {
                _basket.Clear();
                BindBasketView();
                UpdateWorkflowButtonStates();
            }
        }

        private void OnExportExcelSmartClick(object sender, EventArgs e)
        {
            bool useBasket = _isBasketMode;
            List<TakeoffSummaryRow> rows = useBasket ? BuildMergedBasketSummary() : (_lastResult != null ? _lastResult.Summary : new List<TakeoffSummaryRow>());
            List<TakeoffItem> items = new List<TakeoffItem>();
            if (useBasket) { foreach (BasketEntry be in _basket) items.AddRange(be.Items); }
            else if (_lastResult != null) items = _lastResult.Items;

            if (rows.Count == 0) return;

            string docName = (_lastResult != null && !string.IsNullOrEmpty(_lastResult.DrawingName)) ? _lastResult.DrawingName : "BanVe_DuThau";
            string scope = useBasket ? "TongHop_DaHe_MEP" : (_lastConfig.SystemLabel + "_" + _lastConfig.MaterialName);

            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Title = "Xuất file Excel Bóc Khối Lượng Dự Thầu — HƯNG TRÍ";
                sfd.Filter = "Excel Workbook (*.xlsx)|*.xlsx";
                sfd.FileName = string.Format("HungTri_BKL_{0}_{1:yyyyMMdd_HHmm}.xlsx", Path.GetFileNameWithoutExtension(docName), DateTime.Now);
                if (sfd.ShowDialog(this) != DialogResult.OK) return;

                try
                {
                    SimpleXlsxWriter.ExportTakeoffToXlsx(sfd.FileName, docName, rows, items, (double)numWaste.Value, scope);
                    SetStatus("Đã xuất Excel thành công: " + sfd.FileName);
                    if (MessageBox.Show("Đã xuất Excel thành công!\n" + sfd.FileName + "\n\nMở file ngay?", "Hưng Trí — Export Excel", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    {
                        System.Diagnostics.Process.Start(sfd.FileName);
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Lỗi xuất Excel: " + ex.Message, "Hưng Trí BKL", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void OnExportCadTableSmartClick(object sender, EventArgs e)
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            bool useBasket = _isBasketMode;
            List<TakeoffSummaryRow> rows = useBasket ? BuildMergedBasketSummary() : (_lastResult != null ? _lastResult.Summary : new List<TakeoffSummaryRow>());
            if (rows.Count == 0) return;

            bool ok = false;
            try
            {
                this.Hide();
                string suffix = useBasket ? "TỔNG HỢP ĐA HỆ MEP" : (_lastConfig.SystemLabel + " - " + _lastConfig.MaterialName);
                ok = CadActionsService.InsertBoqTableOnCad(doc, rows, (double)numWaste.Value, _lastConfig.UnitScaleToMeter, suffix);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi tạo Bảng CAD: " + ex.Message, "Hưng Trí BKL");
            }
            finally
            {
                this.Show();
                this.BringToFront();
            }
            if (ok) SetStatus("Đã tạo Bảng Bóc Khối Lượng trên AutoCAD.");
        }

        // =========================================================================
        // DRAG WINDOW & 8-WAY SMOOTH RESIZING
        // =========================================================================
        private void OnToggleMaximize(object sender, EventArgs e)
        {
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            this.MaximizedBounds = new Rectangle(0, 0, wa.Width, wa.Height);
            this.WindowState = (this.WindowState == FormWindowState.Maximized)
                ? FormWindowState.Normal
                : FormWindowState.Maximized;
            PositionResizeHandles();
            UpdateWindowRoundedRegion();
        }

        private void OnTitleBarMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && e.Clicks == 1)
            {
                ReleaseCapture();
                SendMessage(this.Handle, WM_NCLBUTTONDOWN, HT_CAPTION, 0);
            }
        }

        private void AttachEdgeResizeHandles()
        {
            AddResizeStrip(HT_LEFT, Cursors.SizeWE);
            AddResizeStrip(HT_RIGHT, Cursors.SizeWE);
            AddResizeStrip(HT_TOP, Cursors.SizeNS);
            AddResizeStrip(HT_BOTTOM, Cursors.SizeNS);
            AddResizeStrip(HT_TOPLEFT, Cursors.SizeNWSE);
            AddResizeStrip(HT_TOPRIGHT, Cursors.SizeNESW);
            AddResizeStrip(HT_BOTTOMLEFT, Cursors.SizeNESW);
            AddResizeStrip(HT_BOTTOMRIGHT, Cursors.SizeNWSE);
        }

        private void AddResizeStrip(int hitCode, Cursor cursor)
        {
            Panel strip = new Panel();
            strip.Tag = hitCode;
            strip.Cursor = cursor;
            strip.BackColor = Color.Transparent;
            strip.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && this.WindowState == FormWindowState.Normal)
                {
                    ReleaseCapture();
                    SendMessage(this.Handle, WM_NCLBUTTONDOWN, hitCode, 0);
                }
            };
            this.Controls.Add(strip);
            strip.BringToFront();
            _resizeHandles.Add(strip);
        }

        private void PositionResizeHandles()
        {
            if (_resizeHandles.Count != 8) return;
            bool visible = (this.WindowState == FormWindowState.Normal);
            int e = 7;
            int c = 16;
            int w = this.ClientSize.Width;
            int h = this.ClientSize.Height;

            foreach (Panel p in _resizeHandles)
            {
                p.Visible = visible;
                if (!visible) continue;
                int code = (int)p.Tag;
                if (code == HT_LEFT) p.SetBounds(0, c, e, Math.Max(0, h - 2 * c));
                else if (code == HT_RIGHT) p.SetBounds(w - e, c, e, Math.Max(0, h - 2 * c));
                else if (code == HT_TOP) p.SetBounds(c, 0, Math.Max(0, w - 2 * c), e);
                else if (code == HT_BOTTOM) p.SetBounds(c, h - e, Math.Max(0, w - 2 * c), e);
                else if (code == HT_TOPLEFT) p.SetBounds(0, 0, c, c);
                else if (code == HT_TOPRIGHT) p.SetBounds(w - c, 0, c, c);
                else if (code == HT_BOTTOMLEFT) p.SetBounds(0, h - c, c, c);
                else if (code == HT_BOTTOMRIGHT) p.SetBounds(w - c, h - c, c, c);
                p.BringToFront();
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST && this.WindowState == FormWindowState.Normal)
            {
                base.WndProc(ref m);
                Point pt = this.PointToClient(new Point(m.LParam.ToInt32()));
                int grip = 10;
                bool left = pt.X <= grip;
                bool right = pt.X >= this.ClientSize.Width - grip;
                bool top = pt.Y <= grip;
                bool bottom = pt.Y >= this.ClientSize.Height - grip;

                if (pt.X >= this.ClientSize.Width - 22 && pt.Y >= this.ClientSize.Height - 22)
                {
                    m.Result = (IntPtr)17;
                    return;
                }
                if (top && left) { m.Result = (IntPtr)13; return; }
                if (top && right) { m.Result = (IntPtr)14; return; }
                if (bottom && left) { m.Result = (IntPtr)16; return; }
                if (bottom && right) { m.Result = (IntPtr)17; return; }
                if (left) { m.Result = (IntPtr)10; return; }
                if (right) { m.Result = (IntPtr)11; return; }
                if (top) { m.Result = (IntPtr)12; return; }
                if (bottom) { m.Result = (IntPtr)15; return; }
                return;
            }
            base.WndProc(ref m);
        }

        // =========================================================================
        // COMPONENT FACTORIES
        // =========================================================================
        private RoundedCardPanel RegisterCard()
        {
            RoundedCardPanel c = new RoundedCardPanel();
            c.CornerRadius = 11;
            _allCards.Add(c);
            return c;
        }

        private Panel BuildCardHeaderBand(string title, Control rightCtrl)
        {
            Label dummy;
            return BuildCardHeaderBand(title, rightCtrl, out dummy);
        }

        private Panel BuildCardHeaderBand(string title, Control rightCtrl, out Label titleLabel)
        {
            Panel band = new Panel();
            band.Dock = DockStyle.Top;
            band.Height = 32;
            band.Padding = new Padding(8, 2, 6, 2);
            band.Margin = new Padding(0, 0, 0, 2);
            _cardHeaderBands.Add(band);

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = rightCtrl != null ? 2 : 1;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            if (rightCtrl != null) t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.RowCount = 1;
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            titleLabel = new Label();
            titleLabel.UseMnemonic = false;
            titleLabel.Text = title;
            titleLabel.Font = new Font("Segoe UI", 8.75f, FontStyle.Bold);
            titleLabel.Dock = DockStyle.Fill;
            titleLabel.TextAlign = ContentAlignment.MiddleLeft;
            titleLabel.AutoEllipsis = true;
            _cardHeaderLabels.Add(titleLabel);
            t.Controls.Add(titleLabel, 0, 0);

            if (rightCtrl != null)
            {
                rightCtrl.Anchor = AnchorStyles.Right;
                t.Controls.Add(rightCtrl, 1, 0);
            }

            band.Controls.Add(t);
            return band;
        }

        private Label CreateFieldLabel(string text)
        {
            Label l = new Label();
            l.UseMnemonic = false;
            l.Text = text;
            l.AutoSize = true;
            l.Anchor = AnchorStyles.Left;
            l.Margin = new Padding(0, 5, 4, 2);
            _fieldLabels.Add(l);
            return l;
        }

        private TextBox CreateThemedTextBox(string initial)
        {
            TextBox tb = new TextBox();
            tb.Dock = DockStyle.Fill;
            tb.Text = initial;
            tb.BorderStyle = BorderStyle.FixedSingle;
            tb.Margin = new Padding(4, 3, 6, 2);
            _inputControls.Add(tb);
            return tb;
        }

        private NumericUpDown CreateThemedNum(decimal min, decimal max, decimal val, int dec)
        {
            NumericUpDown n = new NumericUpDown();
            n.Dock = DockStyle.Fill;
            n.Minimum = min;
            n.Maximum = max;
            n.DecimalPlaces = dec;
            n.Value = val;
            n.BorderStyle = BorderStyle.FixedSingle;
            n.Margin = new Padding(4, 3, 8, 2);
            _inputControls.Add(n);
            return n;
        }

        private CheckBox CreateThemedCheckBox(string text, bool isChecked)
        {
            CheckBox cb = new CheckBox();
            cb.UseMnemonic = false;
            cb.Text = text;
            cb.Checked = isChecked;
            cb.AutoSize = true;
            _checkBoxes.Add(cb);
            return cb;
        }

        private RoundedButton CreateSecondaryBtn(string text, int w, int h)
        {
            RoundedButton b = new RoundedButton();
            b.Text = text;
            if (w > 0)
            {
                int measured = TextRenderer.MeasureText(text, b.Font).Width + 20;
                b.Size = new Size(Math.Max(w, measured), h);
            }
            else b.Height = h;
            b.CornerRadius = 8;
            b.DrawBorder = true;
            b.Margin = new Padding(0, 0, 6, 2);
            _secondaryButtons.Add(b);
            return b;
        }

        private DataGridView CreateThemedGrid()
        {
            DataGridView g = new DataGridView();
            g.Dock = DockStyle.Fill;
            g.AllowUserToAddRows = false;
            g.AllowUserToDeleteRows = false;
            g.RowHeadersVisible = false;
            g.BorderStyle = BorderStyle.None;
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            g.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            g.EnableHeadersVisualStyles = false;
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            g.ColumnHeadersHeight = 34;
            g.RowTemplate.Height = 27;
            g.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.True;
            g.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 8.25f, FontStyle.Bold);
            _allGrids.Add(g);
            return g;
        }

        private static void AddFillCol(DataGridView g, string name, string header, float weight)
        {
            DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn();
            c.Name = name;
            c.HeaderText = header;
            c.FillWeight = weight;
            c.MinimumWidth = 38;
            g.Columns.Add(c);
        }

        private Image LoadLogoImage()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                foreach (string rn in asm.GetManifestResourceNames())
                {
                    if (rn.EndsWith("hungtri_logo.png", StringComparison.OrdinalIgnoreCase))
                    {
                        using (Stream s = asm.GetManifestResourceStream(rn))
                        {
                            if (s != null) return Image.FromStream(s);
                        }
                    }
                }
            }
            catch { }
            Bitmap bmp = new Bitmap(180, 54);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                using (SolidBrush b = new SolidBrush(ThemeManager.BrandNavy))
                using (Font f = new Font("Segoe UI", 16f, FontStyle.Bold))
                {
                    g.DrawString("HUNG TRI", f, b, 12, 10);
                }
            }
            return bmp;
        }

        private void SetStatus(string msg)
        {
            lblStatus.Text = msg;
        }
    }
}
