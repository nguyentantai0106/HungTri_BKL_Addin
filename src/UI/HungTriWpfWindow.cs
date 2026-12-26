using System;
using System.Collections.Generic;
using System.Globalization;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Geometry;
using HungTri.BklAddin.Core;
using HungTri.BklAddin.Export;
using Microsoft.Win32;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace HungTri.BklAddin.UI
{
    public class DetailRowVm
    {
        public TakeoffItem Source { get; set; }
        public string SourceType { get; set; }
        public string SizeSpec { get; set; }
        public string ShapeKindLabel { get; set; }
        public string GeomWidthText { get; set; }
        public string ElevationText { get; set; }
        public string LengthText { get; set; }
        public string VerticalHeightText { get; set; }
        public string AreaText { get; set; }
        public string StatusLabel { get; set; }
        public string Handle { get; set; }
        public string QaState { get; set; }
    }

    public class SummaryRowVm
    {
        public TakeoffSummaryRow Source { get; set; }
        public string SystemLabel { get; set; }
        public string MaterialName { get; set; }
        public string ShapeKindLabel { get; set; }
        public string SizeSpec { get; set; }
        public string ThicknessText { get; set; }
        public string UnitText { get; set; }
        public int Count { get; set; }
        public string LengthText { get; set; }
        public string AreaText { get; set; }
        public string WithWasteText { get; set; }
    }

    /// <summary>
    /// Modern Linear/Fluent GPU-Accelerated WPF Standalone Modeless Window for AutoCAD.
    /// Strict compliance with autocad_ui_ux_animation_rules2.md:
    ///   - AllowsTransparency="False" + WindowChrome + Windows 11 DWM rounded corners
    ///   - 3-Tier Dark Elevation (#18181B / #222226 / #2A2A30) + Single Accent (#3B82F6)
    ///   - Clean 3-Zone Layout: 56px Compact Icon Sidebar | Card-Based Content | Sticky Footer
    ///   - Staggered 60fps CubicEase transitions + Virtualized DataGrids + 200ms Search Debounce + Ghost Mode Pick
    /// </summary>
    public class HungTriWpfWindow : Window
    {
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
            public double DefaultH = 300.0;
            public double TolW = 15.0;
            public double TextRadius = 1800.0;
            public double Waste = 0.0;
            public int UnitIndex = 0;
            public bool Propagate = true;
            public bool IncludeBlocks = true;
            public bool IncludeAccessories = true;
            public double TmcStickLengthM = 2.5;
            public bool IncludeTmcAccessories = true;
            public bool OnlyQa = false;
            public string SearchQuery = "";
            public string BatchSpec = "600x300";
            public int ActiveViewTab = 0; // 0 = Details & QA, 1 = Summary 4 & 5
            public bool AdvancedExpanded = false;
            public TakeoffConfig LastConfig = new TakeoffConfig();
            public TakeoffResult LastResult = new TakeoffResult();

            public static SystemSessionState CreateDefault(MepSystemType sys)
            {
                SystemSessionState st = new SystemSessionState();
                st.SystemType = sys;
                string[] mats = SystemPresets.GetMaterialPresets(sys);
                st.MaterialName = mats.Length > 0 ? mats[0] : "Vật tư MEP";
                st.TargetLayer = SystemPresets.GetDefaultTargetLayer(sys);
                st.DefaultH = SystemPresets.GetDefaultHeightForSystem(sys);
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
                    case MepSystemType.Electrical: return "D20";
                    case MepSystemType.Plumbing: return "D34";
                    default: return "DN50";
                }
            }
        }

        private class SidebarSlot
        {
            public Button Button;
            public Border ActiveIndicator;
            public Border BadgePill;
            public TextBlock BadgeText;
            public Viewbox IconBox;
            public string IconPath;
            public string TooltipTitle;
        }

        public bool ForceClose { get; set; }

        // Theme & State
        private bool _isDark = true;
        private bool _isBasketMode = false;
        private int _activeViewTab = 0;
        private bool _isLoadingState = false;
        private bool _suppressSelectionZoom = false;
        private string _lastZoomSignature = "";
        private DateTime _lastZoomTimeUtc = DateTime.MinValue;
        private SourceToolMode _currentToolMode = SourceToolMode.NttTools;
        private MepSystemType _currentSystem = MepSystemType.HvacDuct;
        private Button _btnToolHtools;
        private Button _btnToolNtt;
        private Button _btnToolLispNam;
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
        private List<BasketEntry> _basket = new List<BasketEntry>();

        // Collections
        private ObservableCollection<DetailRowVm> _detailRows = new ObservableCollection<DetailRowVm>();
        private ObservableCollection<SummaryRowVm> _mainSummaryRows = new ObservableCollection<SummaryRowVm>();
        private ObservableCollection<SummaryRowVm> _fittingSummaryRows = new ObservableCollection<SummaryRowVm>();
        private ObservableCollection<SummaryRowVm> _basketSummaryRows = new ObservableCollection<SummaryRowVm>();

        // Sidebar Controls
        private Dictionary<MepSystemType, SidebarSlot> _sysSlots = new Dictionary<MepSystemType, SidebarSlot>();
        private SidebarSlot _basketSlot;
        private Button _btnTheme;
        private Viewbox _icoTheme;

        // Top Header Controls
        private TextBlock _lblPageTitle;
        private TextBlock _lblDocSub;
        private Border _segTabContainer;
        private Button _btnTabDetails;
        private Button _btnTabSummary;

        // Guided Stepper Card Controls
        private Border _cardStepper;
        private Button _btnStep1Window;
        private Button _btnStep1Full;
        private Button _btnStep2PickCad;
        private Button _btnStep2ListLayer;
        private Button _btnStep2ClearLayer;
        private Button _btnStep3Scan;
        private StackPanel _pnlTmcStickOptions;
        private ComboBox _cboTmcStickLen;
        private CheckBox _chkTmcVtp;
        private ComboBox _cboMaterial;
        private TextBlock _lblSelectedLayers;
        private Button _btnToggleAdvanced;
        private Border _pnlAdvanced;

        // Advanced Settings Controls (inside Collapsible Drawer)
        private TextBox _txtTargetLayer;
        private TextBox _txtPrefix;
        private CheckBox _chkTurnOffSource;
        private TextBox _txtDefaultH;
        private TextBox _txtTolW;
        private TextBox _txtTextRadius;
        private TextBox _txtWaste;
        private ComboBox _cboUnits;
        private CheckBox _chkPropagate;
        private CheckBox _chkIncludeBlocks;
        private CheckBox _chkIncludeAccessories;

        // Workspace Views
        private Grid _pnlSystemHost;
        private Grid _pnlBasketHost;
        private Border _cardDetails;
        private Grid _pnlSummaryHost;
        private Border _cardSummaryMain;
        private Border _cardSummaryFitting;

        // Detail & QA Controls
        private TextBox _txtSearchDetail;
        private DispatcherTimer _searchDebounce;
        private CheckBox _chkOnlyQa;
        private Button _btnMarkQa;
        private Button _btnPickFromCad;
        private TextBox _txtBatchSpec;
        private Button _btnApplyBatch;
        private DataGrid _dgvDetails;

        // Summary 4 & 5 Controls
        private TextBlock _lblMainTotal;
        private DataGrid _dgvMainSummary;
        private TextBlock _lblFittingTotal;
        private DataGrid _dgvFittingSummary;

        // Basket Controls
        private TextBlock _lblBasketTotals;
        private ListBox _lstBasketEntries;
        private DataGrid _dgvBasketSummary;

        // Sticky Footer Controls
        private TextBlock _lblStatus;
        private Button _btnFooterExcel;
        private Button _btnFooterCadTable;
        private Button _btnFooterSaveBasket;
        private Button _btnFooterConvert;

        public HungTriWpfWindow()
        {
            _isDark = WpfThemeManager.LoadSavedDarkPref();
            this.Resources.MergedDictionaries.Add(WpfThemeManager.BuildThemeResources(_isDark));

            this.Title = "HƯNG TRÍ — Bốc Khối Lượng Dự Thầu (HTS / VCS)";
            this.WindowStyle = WindowStyle.None;
            this.AllowsTransparency = false; // Rule 1: GPU acceleration, never CPU Layered Window!
            this.ResizeMode = ResizeMode.CanResize;
            this.SetResourceReference(BackgroundProperty, "BrushBase");
            this.FontFamily = new FontFamily("Segoe UI");

            Rect wa = SystemParameters.WorkArea;
            this.Width = Math.Min(1080, Math.Max(820, wa.Width * 0.68));
            this.Height = Math.Min(760, Math.Max(580, wa.Height * 0.80));
            this.MinWidth = 740;
            this.MinHeight = 520;
            this.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            WindowChrome wc = new WindowChrome();
            wc.CaptionHeight = 46;
            wc.ResizeBorderThickness = new Thickness(6);
            wc.GlassFrameThickness = new Thickness(0);
            wc.CornerRadius = new CornerRadius(0);
            WindowChrome.SetWindowChrome(this, wc);

            _searchDebounce = new DispatcherTimer();
            _searchDebounce.Interval = TimeSpan.FromMilliseconds(200);
            _searchDebounce.Tick += delegate
            {
                _searchDebounce.Stop();
                BindDetailsGrid();
            };

            BuildUi();

            this.SourceInitialized += delegate { WpfNativeEffects.ApplyDwmRoundedCorners(this, true); };
            this.StateChanged += delegate { WpfNativeEffects.ApplyDwmRoundedCorners(this, this.WindowState != WindowState.Maximized); };
            this.Closing += delegate(object s, CancelEventArgs e)
            {
                if (!ForceClose)
                {
                    e.Cancel = true;
                    this.Hide();
                }
            };

            LoadSystemState(MepSystemType.HvacDuct, false);
            RefreshActiveDocument();
        }

        public void OnActiveDocumentChanged()
        {
            if (!this.Dispatcher.CheckAccess())
            {
                this.Dispatcher.BeginInvoke(new Action(OnActiveDocumentChanged));
                return;
            }
            RefreshActiveDocument();
        }

        // =========================================================================
        // 3-ZONE LAYOUT CONSTRUCTION
        // =========================================================================
        private void BuildUi()
        {
            Border outerFrame = new Border();
            outerFrame.BorderThickness = new Thickness(1);
            outerFrame.SetResourceReference(Border.BorderBrushProperty, "BrushBorder");

            Grid rootGrid = new Grid();
            rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) }); // Zone 1: Compact Icon Sidebar
            rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // Zone 2 & 3

            // ZONE 1: Left Compact Icon Sidebar (56px)
            Border sidebar = BuildCompactIconSidebar();
            Grid.SetColumn(sidebar, 0);
            rootGrid.Children.Add(sidebar);

            // RIGHT SHELL: Top Header + Zone 2 Content + Zone 3 Sticky Footer
            Grid rightShell = new Grid();
            rightShell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
            rightShell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            rightShell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(50) });

            Border topHeader = BuildTopHeader();
            Grid.SetRow(topHeader, 0);
            rightShell.Children.Add(topHeader);

            Grid centerHost = new Grid();
            centerHost.Margin = new Thickness(14, 10, 14, 10);

            _pnlSystemHost = BuildSystemContentZone();
            _pnlBasketHost = BuildBasketContentZone();
            _pnlBasketHost.Visibility = Visibility.Collapsed;

            centerHost.Children.Add(_pnlSystemHost);
            centerHost.Children.Add(_pnlBasketHost);
            Grid.SetRow(centerHost, 1);
            rightShell.Children.Add(centerHost);

            Border footer = BuildStickyFooter();
            Grid.SetRow(footer, 2);
            rightShell.Children.Add(footer);

            Grid.SetColumn(rightShell, 1);
            rootGrid.Children.Add(rightShell);

            outerFrame.Child = rootGrid;
            this.Content = outerFrame;
        }

        // ZONE 1: COMPACT 56px ICON SIDEBAR
        private Border BuildCompactIconSidebar()
        {
            Border side = new Border();
            side.SetResourceReference(Border.BackgroundProperty, "BrushSurface");
            side.SetResourceReference(Border.BorderBrushProperty, "BrushBorder");
            side.BorderThickness = new Thickness(0, 0, 1, 0);

            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Top Brand Emblem (Embedded Hung Tri Logo)
            Border logoBox = new Border();
            logoBox.Width = 40;
            logoBox.Height = 32;
            logoBox.CornerRadius = new CornerRadius(7);
            logoBox.Background = Brushes.White;
            logoBox.BorderThickness = new Thickness(1);
            logoBox.SetResourceReference(Border.BorderBrushProperty, "BrushBorder");
            logoBox.Padding = new Thickness(3, 2, 3, 2);
            logoBox.VerticalAlignment = VerticalAlignment.Center;
            logoBox.HorizontalAlignment = HorizontalAlignment.Center;
            logoBox.ToolTip = "HƯNG TRÍ — Bốc Khối Lượng Dự Thầu MEP (HTS / VCS)";
            WindowChrome.SetIsHitTestVisibleInChrome(logoBox, true);

            ImageSource logoImg = LoadEmbeddedLogo();
            if (logoImg != null)
            {
                Image img = new Image();
                img.Source = logoImg;
                img.Stretch = Stretch.Uniform;
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                logoBox.Child = img;
            }
            else
            {
                TextBlock tb = new TextBlock { Text = "HT", FontWeight = FontWeights.Bold, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(38, 43, 133)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                logoBox.Child = tb;
            }
            Grid.SetRow(logoBox, 0);
            g.Children.Add(logoBox);

            // Middle: 7 MEP Systems + Basket
            StackPanel navStack = new StackPanel();
            navStack.VerticalAlignment = VerticalAlignment.Top;
            navStack.Margin = new Thickness(0, 6, 0, 0);

            AddSystemNavSlot(navStack, MepSystemType.HvacDuct, SvgIcons.Wind, "HVAC — Ống gió & Thông gió");
            AddSystemNavSlot(navStack, MepSystemType.RefAndCondensate, SvgIcons.Snowflake, "GAS & NƯỚC NGƯNG — Ống đồng VRV/VRF & Bộ chia gas");
            AddSystemNavSlot(navStack, MepSystemType.ChillerPipe, SvgIcons.Chiller, "CHILLER — Ống nước lạnh");
            AddSystemNavSlot(navStack, MepSystemType.FireProtection, SvgIcons.Flame, "PCCC — Chữa cháy & Hút khói");
            AddSystemNavSlot(navStack, MepSystemType.CableTray, SvgIcons.Bolt, "ĐIỆN — Thang / Máng cáp & Ống luồn dây PVC/EMT/IMC/FMC (NTT)");
            AddSystemNavSlot(navStack, MepSystemType.Electrical, SvgIcons.Plug, "ĐIỆN — Chiếu sáng, Tủ điện, Ổ cắm & ELV (NTT)");
            AddSystemNavSlot(navStack, MepSystemType.Plumbing, SvgIcons.Droplet, "CTN — Cấp thoát nước");
            AddSystemNavSlot(navStack, MepSystemType.Custom, SvgIcons.Sliders, "KHÁC — Hệ MEP tùy chỉnh");

            Border sep = new Border();
            sep.Height = 1;
            sep.Margin = new Thickness(12, 8, 12, 8);
            sep.SetResourceReference(Border.BackgroundProperty, "BrushBorder");
            navStack.Children.Add(sep);

            _basketSlot = CreateIconNavSlot(SvgIcons.Layers, "GIỎ TỔNG HỢP ĐA HỆ MEP", delegate { ShowBasketView(); });
            navStack.Children.Add(_basketSlot.Button);

            Grid.SetRow(navStack, 1);
            g.Children.Add(navStack);

            // Bottom Utility Icons (Theme, Refresh DWG, Clear QA)
            StackPanel utilStack = new StackPanel();
            utilStack.Margin = new Thickness(0, 6, 0, 10);

            _btnTheme = new Button();
            _btnTheme.Style = (Style)this.FindResource("BtnGhostIcon");
            _btnTheme.Margin = new Thickness(0, 2, 0, 2);
            _btnTheme.ToolTip = "Đổi giao diện Sáng / Tối";
            _icoTheme = SvgIcons.CreateIcon(_isDark ? SvgIcons.Sun : SvgIcons.Moon, 17, (Brush)this.FindResource("BrushTextMuted"), 1.6);
            _btnTheme.Content = _icoTheme;
            _btnTheme.Click += OnToggleThemeClick;
            utilStack.Children.Add(_btnTheme);

            Button btnRef = new Button();
            btnRef.Style = (Style)this.FindResource("BtnGhostIcon");
            btnRef.Margin = new Thickness(0, 2, 0, 2);
            btnRef.ToolTip = "Làm mới danh sách Layer từ bản vẽ CAD";
            btnRef.Content = SvgIcons.CreateIcon(SvgIcons.Refresh, 16, (Brush)this.FindResource("BrushTextMuted"), 1.6);
            btnRef.Click += delegate { RefreshActiveDocument(); };
            utilStack.Children.Add(btnRef);

            Button btnClrQa = new Button();
            btnClrQa.Style = (Style)this.FindResource("BtnGhostIcon");
            btnClrQa.Margin = new Thickness(0, 2, 0, 2);
            btnClrQa.ToolTip = "Xóa toàn bộ vòng đánh dấu lỗi QA trên bản vẽ CAD";
            btnClrQa.Content = SvgIcons.CreateIcon(SvgIcons.ClearQa, 16, (Brush)this.FindResource("BrushTextMuted"), 1.6);
            btnClrQa.Click += OnClearQaClick;
            utilStack.Children.Add(btnClrQa);

            Grid.SetRow(utilStack, 2);
            g.Children.Add(utilStack);

            side.Child = g;
            return side;
        }

        private void AddSystemNavSlot(StackPanel parent, MepSystemType sys, string iconPath, string tooltip)
        {
            SidebarSlot slot = CreateIconNavSlot(iconPath, tooltip, delegate { SelectSystem(sys); });
            _sysSlots[sys] = slot;
            parent.Children.Add(slot.Button);
        }

        private SidebarSlot CreateIconNavSlot(string iconPath, string tooltip, RoutedEventHandler onClick)
        {
            SidebarSlot slot = new SidebarSlot();
            slot.IconPath = iconPath;
            slot.TooltipTitle = tooltip;

            Button btn = new Button();
            btn.Style = (Style)this.FindResource("BtnGhostIcon");
            btn.Width = 55;
            btn.Height = 40;
            btn.Margin = new Thickness(0, 1, 0, 1);
            btn.ToolTip = tooltip;
            btn.Click += onClick;

            Grid content = new Grid();
            content.Width = 55;
            content.Height = 40;

            Border indicator = new Border();
            indicator.Width = 3;
            indicator.Height = 20;
            indicator.CornerRadius = new CornerRadius(1.5);
            indicator.HorizontalAlignment = HorizontalAlignment.Left;
            indicator.VerticalAlignment = VerticalAlignment.Center;
            indicator.Margin = new Thickness(2, 0, 0, 0);
            indicator.SetResourceReference(Border.BackgroundProperty, "BrushAccent");
            indicator.Opacity = 0.0;
            content.Children.Add(indicator);

            Viewbox ico = SvgIcons.CreateIcon(iconPath, 18, (Brush)this.FindResource("BrushTextMuted"), 1.6);
            ico.HorizontalAlignment = HorizontalAlignment.Center;
            ico.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(ico);

            Border badge = new Border();
            badge.CornerRadius = new CornerRadius(7);
            badge.MinWidth = 15;
            badge.Height = 14;
            badge.Padding = new Thickness(3, 0, 3, 0);
            badge.HorizontalAlignment = HorizontalAlignment.Right;
            badge.VerticalAlignment = VerticalAlignment.Top;
            badge.Margin = new Thickness(0, 4, 6, 0);
            badge.SetResourceReference(Border.BackgroundProperty, "BrushAccent");
            badge.Visibility = Visibility.Collapsed;

            TextBlock bTxt = new TextBlock();
            bTxt.FontSize = 9;
            bTxt.FontWeight = FontWeights.Bold;
            bTxt.Foreground = Brushes.White;
            bTxt.HorizontalAlignment = HorizontalAlignment.Center;
            bTxt.VerticalAlignment = VerticalAlignment.Center;
            badge.Child = bTxt;
            content.Children.Add(badge);

            btn.Content = content;

            slot.Button = btn;
            slot.ActiveIndicator = indicator;
            slot.BadgePill = badge;
            slot.BadgeText = bTxt;
            slot.IconBox = ico;
            return slot;
        }

        // SLIM TOP HEADER (DRAGGABLE VIA WINDOWCHROME + SEGMENTED VIEW TABS + WINDOW CONTROLS)
        private Border BuildTopHeader()
        {
            Border hdr = new Border();
            hdr.BorderThickness = new Thickness(0, 0, 0, 1);
            hdr.SetResourceReference(Border.BorderBrushProperty, "BrushBorder");
            hdr.SetResourceReference(Border.BackgroundProperty, "BrushBase");
            hdr.Padding = new Thickness(16, 0, 10, 0);

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Left: Page Header (16px SemiBold) + Active DWG filename (11px Muted)
            StackPanel titleStack = new StackPanel();
            titleStack.VerticalAlignment = VerticalAlignment.Center;
            titleStack.Margin = new Thickness(0, 0, 12, 0);

            _lblPageTitle = new TextBlock();
            _lblPageTitle.Text = "HVAC — Ống gió & Thông gió";
            _lblPageTitle.FontSize = 15;
            _lblPageTitle.FontWeight = FontWeights.SemiBold;
            _lblPageTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            _lblPageTitle.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            titleStack.Children.Add(_lblPageTitle);

            _lblDocSub = new TextBlock();
            _lblDocSub.Text = "Chưa mở bản vẽ AutoCAD";
            _lblDocSub.FontSize = 11;
            _lblDocSub.TextTrimming = TextTrimming.CharacterEllipsis;
            _lblDocSub.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextMuted");
            titleStack.Children.Add(_lblDocSub);

            Grid.SetColumn(titleStack, 0);
            g.Children.Add(titleStack);

            // Center-Left: 3-Tool Source Mode Switcher (Htools | NTT Tools | Lips NAM)
            Border toolSegBox = new Border();
            toolSegBox.CornerRadius = new CornerRadius(7);
            toolSegBox.BorderThickness = new Thickness(1);
            toolSegBox.Padding = new Thickness(3);
            toolSegBox.VerticalAlignment = VerticalAlignment.Center;
            toolSegBox.Margin = new Thickness(0, 0, 10, 0);
            toolSegBox.SetResourceReference(Border.BackgroundProperty, "BrushSurface");
            toolSegBox.SetResourceReference(Border.BorderBrushProperty, "BrushBorder");
            WindowChrome.SetIsHitTestVisibleInChrome(toolSegBox, true);

            StackPanel toolStack = new StackPanel { Orientation = Orientation.Horizontal };
            _btnToolHtools = new Button();
            _btnToolHtools.Style = (Style)this.FindResource("BtnSegTab");
            _btnToolHtools.Content = "Htools";
            _btnToolHtools.ToolTip = SystemPresets.GetToolModeDescription(SourceToolMode.Htools);
            _btnToolHtools.Tag = _currentToolMode == SourceToolMode.Htools ? "ACTIVE" : "INACTIVE";
            _btnToolHtools.Click += delegate { SelectToolMode(SourceToolMode.Htools); };
            toolStack.Children.Add(_btnToolHtools);

            _btnToolNtt = new Button();
            _btnToolNtt.Style = (Style)this.FindResource("BtnSegTab");
            _btnToolNtt.Content = "NTT Tools";
            _btnToolNtt.ToolTip = SystemPresets.GetToolModeDescription(SourceToolMode.NttTools);
            _btnToolNtt.Margin = new Thickness(3, 0, 0, 0);
            _btnToolNtt.Tag = _currentToolMode == SourceToolMode.NttTools ? "ACTIVE" : "INACTIVE";
            _btnToolNtt.Click += delegate { SelectToolMode(SourceToolMode.NttTools); };
            toolStack.Children.Add(_btnToolNtt);

            _btnToolLispNam = new Button();
            _btnToolLispNam.Style = (Style)this.FindResource("BtnSegTab");
            _btnToolLispNam.Content = "Lips NAM";
            _btnToolLispNam.ToolTip = SystemPresets.GetToolModeDescription(SourceToolMode.LispNam);
            _btnToolLispNam.Margin = new Thickness(3, 0, 0, 0);
            _btnToolLispNam.Tag = _currentToolMode == SourceToolMode.LispNam ? "ACTIVE" : "INACTIVE";
            _btnToolLispNam.Click += delegate { SelectToolMode(SourceToolMode.LispNam); };
            toolStack.Children.Add(_btnToolLispNam);

            toolSegBox.Child = toolStack;
            Grid.SetColumn(toolSegBox, 1);
            g.Children.Add(toolSegBox);

            // Center-Right: Clean Segmented View Switcher (Chi tiết & QA | Tổng hợp 4 & 5)
            _segTabContainer = new Border();
            _segTabContainer.CornerRadius = new CornerRadius(7);
            _segTabContainer.BorderThickness = new Thickness(1);
            _segTabContainer.Padding = new Thickness(3);
            _segTabContainer.VerticalAlignment = VerticalAlignment.Center;
            _segTabContainer.Margin = new Thickness(0, 0, 14, 0);
            _segTabContainer.SetResourceReference(Border.BackgroundProperty, "BrushSurface");
            _segTabContainer.SetResourceReference(Border.BorderBrushProperty, "BrushBorder");
            WindowChrome.SetIsHitTestVisibleInChrome(_segTabContainer, true);

            StackPanel segStack = new StackPanel { Orientation = Orientation.Horizontal };
            _btnTabDetails = new Button();
            _btnTabDetails.Style = (Style)this.FindResource("BtnSegTab");
            _btnTabDetails.Content = "Chi tiết & QA (0)";
            _btnTabDetails.Tag = "ACTIVE";
            _btnTabDetails.Click += delegate { SwitchViewTab(0); };
            segStack.Children.Add(_btnTabDetails);

            _btnTabSummary = new Button();
            _btnTabSummary.Style = (Style)this.FindResource("BtnSegTab");
            _btnTabSummary.Content = "Tổng hợp 4 & 5";
            _btnTabSummary.Tag = "INACTIVE";
            _btnTabSummary.Margin = new Thickness(3, 0, 0, 0);
            _btnTabSummary.Click += delegate { SwitchViewTab(1); };
            segStack.Children.Add(_btnTabSummary);

            _segTabContainer.Child = segStack;
            Grid.SetColumn(_segTabContainer, 2);
            g.Children.Add(_segTabContainer);

            // Far Right: Window Controls (Min / Max / Close)
            StackPanel winBtns = new StackPanel();
            winBtns.Orientation = Orientation.Horizontal;
            winBtns.VerticalAlignment = VerticalAlignment.Center;
            WindowChrome.SetIsHitTestVisibleInChrome(winBtns, true);

            Button bMin = new Button();
            bMin.Style = (Style)this.FindResource("BtnGhostIcon");
            bMin.Width = 30; bMin.Height = 28;
            bMin.Content = SvgIcons.CreateIcon(SvgIcons.WinMin, 12, (Brush)this.FindResource("BrushTextMuted"), 1.8);
            bMin.Click += delegate { this.WindowState = WindowState.Minimized; };
            winBtns.Children.Add(bMin);

            Button bMax = new Button();
            bMax.Style = (Style)this.FindResource("BtnGhostIcon");
            bMax.Width = 30; bMax.Height = 28;
            bMax.Margin = new Thickness(2, 0, 2, 0);
            bMax.Content = SvgIcons.CreateIcon(SvgIcons.WinMax, 11, (Brush)this.FindResource("BrushTextMuted"), 1.8);
            bMax.Click += delegate
            {
                this.WindowState = (this.WindowState == WindowState.Maximized) ? WindowState.Normal : WindowState.Maximized;
            };
            winBtns.Children.Add(bMax);

            Button bClose = new Button();
            bClose.Style = (Style)this.FindResource("BtnWinClose");
            bClose.Content = SvgIcons.CreateIcon(SvgIcons.WinClose, 12, (Brush)this.FindResource("BrushTextMuted"), 1.8);
            bClose.Click += delegate { this.Hide(); };
            winBtns.Children.Add(bClose);

            Grid.SetColumn(winBtns, 3);
            g.Children.Add(winBtns);

            hdr.Child = g;
            return hdr;
        }

        // ZONE 2: SYSTEM CONTENT (TIGHT GUIDED STEPPER CARD + FULL-HEIGHT VIEW AREA)
        private Grid BuildSystemContentZone()
        {
            Grid host = new Grid();
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _cardStepper = BuildGuidedStepperCard();
            Grid.SetRow(_cardStepper, 0);
            host.Children.Add(_cardStepper);

            Grid viewStack = new Grid();
            viewStack.Margin = new Thickness(0, 10, 0, 0);

            _cardDetails = BuildDetailsViewCard();
            _pnlSummaryHost = BuildSummaryViewHost();
            _pnlSummaryHost.Visibility = Visibility.Collapsed;

            viewStack.Children.Add(_cardDetails);
            viewStack.Children.Add(_pnlSummaryHost);

            Grid.SetRow(viewStack, 1);
            host.Children.Add(viewStack);
            return host;
        }

        private Border BuildGuidedStepperCard()
        {
            Border card = CreateSurfaceCard();
            card.Padding = new Thickness(12, 10, 12, 10);

            StackPanel stack = new StackPanel();

            // Row 1: Clean 3-Step Guided Flow (ZERO text clipping because WPF auto-sizes!)
            WrapPanel stepRow = new WrapPanel();
            stepRow.Orientation = Orientation.Horizontal;
            stepRow.VerticalAlignment = VerticalAlignment.Center;

            _btnStep1Window = new Button();
            _btnStep1Window.Content = "1. Pick vùng";
            _btnStep1Window.Style = (Style)this.FindResource("BtnPrimary");
            _btnStep1Window.Margin = new Thickness(0, 0, 6, 4);
            _btnStep1Window.Click += OnPickWindowClick;
            stepRow.Children.Add(_btnStep1Window);

            _btnStep1Full = new Button();
            _btnStep1Full.Content = "Toàn bản vẽ";
            _btnStep1Full.Style = (Style)this.FindResource("BtnSecondary");
            _btnStep1Full.Margin = new Thickness(0, 0, 6, 4);
            _btnStep1Full.Click += OnChooseFullDrawingClick;
            stepRow.Children.Add(_btnStep1Full);

            stepRow.Children.Add(CreateStepChevron());

            _btnStep2PickCad = new Button();
            _btnStep2PickCad.Content = "2. Pick mẫu CAD";
            _btnStep2PickCad.Style = (Style)this.FindResource("BtnSecondary");
            _btnStep2PickCad.Margin = new Thickness(0, 0, 6, 4);
            _btnStep2PickCad.Click += OnPickLayersClick;
            stepRow.Children.Add(_btnStep2PickCad);

            _btnStep2ListLayer = new Button();
            _btnStep2ListLayer.Content = "DS Layer";
            _btnStep2ListLayer.Style = (Style)this.FindResource("BtnSecondary");
            _btnStep2ListLayer.Margin = new Thickness(0, 0, 4, 4);
            _btnStep2ListLayer.Click += OnOpenLayerPickerClick;
            stepRow.Children.Add(_btnStep2ListLayer);

            _btnStep2ClearLayer = new Button();
            _btnStep2ClearLayer.Content = "✕";
            _btnStep2ClearLayer.Style = (Style)this.FindResource("BtnSecondary");
            _btnStep2ClearLayer.Padding = new Thickness(8, 0, 8, 0);
            _btnStep2ClearLayer.Margin = new Thickness(0, 0, 6, 4);
            _btnStep2ClearLayer.ToolTip = "Bỏ chọn Layer của hệ hiện tại";
            _btnStep2ClearLayer.Click += OnClearSelectedLayersClick;
            stepRow.Children.Add(_btnStep2ClearLayer);

            stepRow.Children.Add(CreateStepChevron());

            _btnStep3Scan = new Button();
            _btnStep3Scan.Content = "3. Quét BKL";
            _btnStep3Scan.Style = (Style)this.FindResource("BtnPrimary");
            _btnStep3Scan.Margin = new Thickness(0, 0, 8, 4);
            _btnStep3Scan.Click += OnScanClick;
            stepRow.Children.Add(_btnStep3Scan);

            // TMC-specific quick options: Stick length (2.5m / 3m) + Auxiliary Materials (VTP)
            _pnlTmcStickOptions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 4),
                Visibility = Visibility.Collapsed
            };
            Border tmcSep = new Border
            {
                Width = 1,
                Height = 20,
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            tmcSep.SetResourceReference(Border.BackgroundProperty, "BrushBorder");
            _pnlTmcStickOptions.Children.Add(tmcSep);

            TextBlock lblStick = CreateSectionLabel("CÂY");
            lblStick.VerticalAlignment = VerticalAlignment.Center;
            lblStick.Margin = new Thickness(0, 0, 6, 0);
            _pnlTmcStickOptions.Children.Add(lblStick);

            _cboTmcStickLen = new ComboBox
            {
                Width = 72,
                Height = 30,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                ToolTip = "Chiều dài 1 cây thang / khay / máng cáp tiêu chuẩn (2.5m hoặc 3m) để tính Bát nối, Bát te & Bulong M8"
            };
            _cboTmcStickLen.Items.Add("2.5 m");
            _cboTmcStickLen.Items.Add("3.0 m");
            _cboTmcStickLen.SelectedIndex = 0;
            _cboTmcStickLen.SelectionChanged += OnTmcAuxOptionChanged;
            _pnlTmcStickOptions.Children.Add(_cboTmcStickLen);

            _chkTmcVtp = new CheckBox
            {
                Content = "Bốc VTP",
                IsChecked = true,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Tự động bốc Vật tư phụ: Bát nối (cặp), Bát te đầu máng cáp (cái), Bulon kẽm M8 + Tán + Vòng đệm (bộ)"
            };
            _chkTmcVtp.Checked += OnTmcAuxOptionChanged;
            _chkTmcVtp.Unchecked += OnTmcAuxOptionChanged;
            _pnlTmcStickOptions.Children.Add(_chkTmcVtp);
            stepRow.Children.Add(_pnlTmcStickOptions);

            stack.Children.Add(stepRow);

            // Row 2: Tight 1-line Material + Selected Layers + Collapsible Advanced Settings Toggle
            Grid metaRow = new Grid();
            metaRow.Margin = new Thickness(0, 6, 0, 0);
            metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
            metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock lblMat = CreateSectionLabel("VẬT TƯ");
            lblMat.VerticalAlignment = VerticalAlignment.Center;
            lblMat.Margin = new Thickness(0, 0, 8, 0);
            Grid.SetColumn(lblMat, 0);
            metaRow.Children.Add(lblMat);

            _cboMaterial = new ComboBox();
            _cboMaterial.IsEditable = true;
            Grid.SetColumn(_cboMaterial, 1);
            metaRow.Children.Add(_cboMaterial);

            _lblSelectedLayers = new TextBlock();
            _lblSelectedLayers.Text = "Layer nguồn: chưa chọn";
            _lblSelectedLayers.FontSize = 12;
            _lblSelectedLayers.VerticalAlignment = VerticalAlignment.Center;
            _lblSelectedLayers.TextTrimming = TextTrimming.CharacterEllipsis;
            _lblSelectedLayers.Margin = new Thickness(12, 0, 10, 0);
            _lblSelectedLayers.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextMuted");
            Grid.SetColumn(_lblSelectedLayers, 2);
            metaRow.Children.Add(_lblSelectedLayers);

            _btnToggleAdvanced = new Button();
            _btnToggleAdvanced.Style = (Style)this.FindResource("BtnSecondary");
            _btnToggleAdvanced.Height = 30;
            _btnToggleAdvanced.Padding = new Thickness(10, 0, 10, 0);
            _btnToggleAdvanced.Content = "Tùy chọn nâng cao ▾";
            _btnToggleAdvanced.Click += OnToggleAdvancedClick;
            Grid.SetColumn(_btnToggleAdvanced, 3);
            metaRow.Children.Add(_btnToggleAdvanced);

            stack.Children.Add(metaRow);

            // Collapsible Advanced Parameters Drawer (Hidden by default per Rule 3!)
            _pnlAdvanced = BuildAdvancedSettingsDrawer();
            _pnlAdvanced.Visibility = Visibility.Collapsed;
            stack.Children.Add(_pnlAdvanced);

            card.Child = stack;
            return card;
        }

        private Border BuildAdvancedSettingsDrawer()
        {
            Border box = new Border();
            box.Margin = new Thickness(0, 10, 0, 0);
            box.Padding = new Thickness(0, 10, 0, 2);
            box.BorderThickness = new Thickness(0, 1, 0, 0);
            box.SetResourceReference(Border.BorderBrushProperty, "BrushBorder");

            StackPanel sp = new StackPanel();

            // Row A: Target Layer + Prefix + Default H + Tol W
            Grid g1 = new Grid();
            g1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
            g1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.7, GridUnitType.Star) });
            g1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.8, GridUnitType.Star) });
            g1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.8, GridUnitType.Star) });
            g1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.9, GridUnitType.Star) });
            g1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.7, GridUnitType.Star) });
            g1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.7, GridUnitType.Star) });

            _txtTargetLayer = new TextBox { Text = "HTS-HVAC-OG", Height = 30 };
            _txtPrefix = new TextBox { Text = "HTS", Height = 30 };
            _txtDefaultH = new TextBox { Text = "300", Height = 30 };
            _txtTolW = new TextBox { Text = "15", Height = 30 };
            _txtTextRadius = new TextBox { Text = "1800", Height = 30 };
            _txtWaste = new TextBox { Text = "0", Height = 30 };
            _cboUnits = new ComboBox();
            _cboUnits.Items.Add("mm");
            _cboUnits.Items.Add("m");
            _cboUnits.SelectedIndex = 0;

            AddLabeledField(g1, 0, "LAYER ĐÍCH HTS", _txtTargetLayer, true);
            AddLabeledField(g1, 1, "TIỀN TỐ", _txtPrefix, true);
            AddLabeledField(g1, 2, "H MẶC ĐỊNH", _txtDefaultH, true);
            AddLabeledField(g1, 3, "SAI SỐ W", _txtTolW, true);
            AddLabeledField(g1, 4, "BK TEXT", _txtTextRadius, true);
            AddLabeledField(g1, 5, "HAO HỤT %", _txtWaste, true);
            AddLabeledField(g1, 6, "ĐƠN VỊ", _cboUnits, false);
            sp.Children.Add(g1);

            // Row B: Checkboxes
            WrapPanel checks = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            _chkTurnOffSource = new CheckBox { Content = "Tự tắt Layer gốc khi chuyển HTS", IsChecked = true, Margin = new Thickness(0, 0, 18, 4) };
            _chkPropagate = new CheckBox { Content = "Tự lan truyền kích thước", IsChecked = true, Margin = new Thickness(0, 0, 18, 4) };
            _chkIncludeBlocks = new CheckBox { Content = "Đếm Block", IsChecked = true, Margin = new Thickness(0, 0, 18, 4) };
            _chkIncludeAccessories = new CheckBox { Content = "Tự nhận diện Miệng gió / Van / Refnet", IsChecked = true, Margin = new Thickness(0, 0, 0, 4) };
            checks.Children.Add(_chkTurnOffSource);
            checks.Children.Add(_chkPropagate);
            checks.Children.Add(_chkIncludeBlocks);
            checks.Children.Add(_chkIncludeAccessories);
            sp.Children.Add(checks);

            box.Child = sp;
            return box;
        }

        private void AddLabeledField(Grid g, int col, string label, FrameworkElement input, bool rightMargin)
        {
            StackPanel sp = new StackPanel();
            sp.Margin = rightMargin ? new Thickness(0, 0, 8, 0) : new Thickness(0);
            TextBlock lbl = CreateSectionLabel(label);
            lbl.Margin = new Thickness(0, 0, 0, 4);
            sp.Children.Add(lbl);
            sp.Children.Add(input);
            Grid.SetColumn(sp, col);
            g.Children.Add(sp);
        }

        // TAB 0: DETAILS & QA CARD (FULL HEIGHT, VIRTUALIZED DATAGRID)
        private Border BuildDetailsViewCard()
        {
            Border card = CreateSurfaceCard();
            card.Padding = new Thickness(0);

            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Clean Compact Toolbar
            Border toolBar = new Border();
            toolBar.Padding = new Thickness(12, 8, 12, 8);
            toolBar.BorderThickness = new Thickness(0, 0, 0, 1);
            toolBar.SetResourceReference(Border.BorderBrushProperty, "BrushBorder");

            Grid tg = new Grid();
            tg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            WrapPanel leftTools = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

            _txtSearchDetail = new TextBox();
            _txtSearchDetail.Width = 185;
            _txtSearchDetail.Height = 28;
            _txtSearchDetail.Margin = new Thickness(0, 0, 12, 0);
            _txtSearchDetail.ToolTip = "Lọc nhanh theo quy cách, phân loại, trạng thái hoặc Handle (debounce 200ms)";
            _txtSearchDetail.TextChanged += delegate
            {
                if (_isLoadingState) return;
                _searchDebounce.Stop();
                _searchDebounce.Start();
            };
            leftTools.Children.Add(_txtSearchDetail);

            _chkOnlyQa = new CheckBox();
            _chkOnlyQa.Content = "Chỉ lỗi QA";
            _chkOnlyQa.VerticalAlignment = VerticalAlignment.Center;
            _chkOnlyQa.Margin = new Thickness(0, 0, 10, 0);
            _chkOnlyQa.Checked += delegate { if (!_isLoadingState) BindDetailsGrid(); };
            _chkOnlyQa.Unchecked += delegate { if (!_isLoadingState) BindDetailsGrid(); };
            leftTools.Children.Add(_chkOnlyQa);

            _btnMarkQa = new Button();
            _btnMarkQa.Style = (Style)this.FindResource("BtnSecondary");
            _btnMarkQa.Height = 28;
            _btnMarkQa.Padding = new Thickness(10, 0, 10, 0);
            _btnMarkQa.Margin = new Thickness(0, 0, 6, 0);
            _btnMarkQa.Content = "Khoanh QA";
            _btnMarkQa.Click += OnMarkQaClick;
            leftTools.Children.Add(_btnMarkQa);

            _btnPickFromCad = new Button();
            _btnPickFromCad.Style = (Style)this.FindResource("BtnSecondary");
            _btnPickFromCad.Height = 28;
            _btnPickFromCad.Padding = new Thickness(10, 0, 10, 0);
            _btnPickFromCad.Content = "Pick trên CAD";
            _btnPickFromCad.ToolTip = "Bấm 1 đối tượng trên bản vẽ AutoCAD để tự động tìm & chọn đúng dòng trong bảng";
            _btnPickFromCad.Click += OnPickEntityToFindRowClick;
            leftTools.Children.Add(_btnPickFromCad);

            Grid.SetColumn(leftTools, 0);
            tg.Children.Add(leftTools);

            StackPanel rightTools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            TextBlock lblG = CreateSectionLabel("GÁN QUY CÁCH");
            lblG.VerticalAlignment = VerticalAlignment.Center;
            lblG.Margin = new Thickness(8, 0, 6, 0);
            rightTools.Children.Add(lblG);

            _txtBatchSpec = new TextBox { Text = "600x300", Width = 92, Height = 28, Margin = new Thickness(0, 0, 6, 0) };
            rightTools.Children.Add(_txtBatchSpec);

            _btnApplyBatch = new Button();
            _btnApplyBatch.Style = (Style)this.FindResource("BtnSecondary");
            _btnApplyBatch.Height = 28;
            _btnApplyBatch.Padding = new Thickness(10, 0, 10, 0);
            _btnApplyBatch.Content = "Gán chọn";
            _btnApplyBatch.Click += OnApplyBatchSpecClick;
            rightTools.Children.Add(_btnApplyBatch);

            Grid.SetColumn(rightTools, 1);
            tg.Children.Add(rightTools);

            toolBar.Child = tg;
            Grid.SetRow(toolBar, 0);
            g.Children.Add(toolBar);

            // Virtualized Detail DataGrid
            _dgvDetails = new DataGrid();
            _dgvDetails.ItemsSource = _detailRows;
            _dgvDetails.SelectionMode = DataGridSelectionMode.Extended;
            _dgvDetails.IsReadOnly = false;
            _dgvDetails.Columns.Add(CreateGridCol("LOẠI", "SourceType", 0.9, true));
            _dgvDetails.Columns.Add(CreateGridCol("QUY CÁCH *", "SizeSpec", 1.35, false));
            _dgvDetails.Columns.Add(CreateGridCol("PHÂN LOẠI", "ShapeKindLabel", 1.4, true));
            _dgvDetails.Columns.Add(CreateGridCol("W ĐO", "GeomWidthText", 0.65, true));
            _dgvDetails.Columns.Add(CreateGridCol("EL / BOP", "ElevationText", 1.35, true));
            _dgvDetails.Columns.Add(CreateGridCol("DÀI (m)", "LengthText", 0.72, true));
            _dgvDetails.Columns.Add(CreateGridCol("CAO ĐỘ H (m) *", "VerticalHeightText", 0.95, false));
            _dgvDetails.Columns.Add(CreateGridCol("DT (m²)", "AreaText", 0.72, true));
            _dgvDetails.Columns.Add(CreateGridCol("TRẠNG THÁI QA", "StatusLabel", 1.5, true));
            _dgvDetails.Columns.Add(CreateGridCol("HANDLE", "Handle", 0.85, true));

            _dgvDetails.SelectionChanged += OnDetailSelectionChanged;
            _dgvDetails.PreviewMouseLeftButtonUp += delegate
            {
                this.Dispatcher.BeginInvoke(new Action(TriggerZoomSelectedDetails), DispatcherPriority.Input);
            };
            _dgvDetails.CellEditEnding += OnDetailCellEditEnding;

            Grid.SetRow(_dgvDetails, 1);
            g.Children.Add(_dgvDetails);

            card.Child = g;
            return card;
        }

        // TAB 1: DEDICATED FULL-WIDTH SUMMARY VIEW (CARDS 4 & 5)
        private Grid BuildSummaryViewHost()
        {
            Grid host = new Grid();
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 120 });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 120 });

            // Card 4: Main Straight / Pipe Summary
            _cardSummaryMain = CreateSurfaceCard();
            _cardSummaryMain.Padding = new Thickness(0);
            Grid g4 = new Grid();
            g4.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g4.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _lblMainTotal = new TextBlock { Text = "0.00 m  |  0.00 m²", FontSize = 12, FontWeight = FontWeights.SemiBold };
            _lblMainTotal.SetResourceReference(TextBlock.ForegroundProperty, "BrushAccent");
            Border h4 = BuildCardHeader("4. PHẦN ỐNG THẲNG / TUYẾN CHÍNH", _lblMainTotal);
            Grid.SetRow(h4, 0);
            g4.Children.Add(h4);

            _dgvMainSummary = new DataGrid();
            _dgvMainSummary.ItemsSource = _mainSummaryRows;
            _dgvMainSummary.IsReadOnly = true;
            _dgvMainSummary.SelectionMode = DataGridSelectionMode.Single;
            _dgvMainSummary.Columns.Add(CreateGridCol("LOẠI TUYẾN", "ShapeKindLabel", 1.2, true));
            _dgvMainSummary.Columns.Add(CreateGridCol("KÍCH THƯỚC", "SizeSpec", 1.3, true));
            _dgvMainSummary.Columns.Add(CreateGridCol("DÀY TÔN", "ThicknessText", 0.75, true));
            _dgvMainSummary.Columns.Add(CreateGridCol("SỐ ĐOẠN", "Count", 0.7, true));
            _dgvMainSummary.Columns.Add(CreateGridCol("TỔNG DÀI (m)", "LengthText", 1.0, true));
            _dgvMainSummary.Columns.Add(CreateGridCol("DT TÔN (m²)", "AreaText", 1.0, true));
            _dgvMainSummary.Columns.Add(CreateGridCol("CÓ HAO HỤT", "WithWasteText", 1.0, true));
            _dgvMainSummary.SelectionChanged += OnMainSummarySelectionChanged;
            _dgvMainSummary.PreviewMouseLeftButtonUp += delegate
            {
                this.Dispatcher.BeginInvoke(new Action(delegate
                {
                    SummaryRowVm vm = _dgvMainSummary.SelectedItem as SummaryRowVm;
                    if (vm != null && vm.Source != null) ZoomToSummaryGroup(vm.Source);
                }), DispatcherPriority.Input);
            };
            Grid.SetRow(_dgvMainSummary, 1);
            g4.Children.Add(_dgvMainSummary);
            _cardSummaryMain.Child = g4;
            Grid.SetRow(_cardSummaryMain, 0);
            host.Children.Add(_cardSummaryMain);

            // Clean GridSplitter
            GridSplitter splitter = new GridSplitter();
            splitter.Height = 8;
            splitter.HorizontalAlignment = HorizontalAlignment.Stretch;
            splitter.VerticalAlignment = VerticalAlignment.Center;
            splitter.Background = Brushes.Transparent;
            splitter.ResizeDirection = GridResizeDirection.Rows;
            Grid.SetRow(splitter, 1);
            host.Children.Add(splitter);

            // Card 5: Fittings, Refnet, Boxes, Grilles & Equipment
            _cardSummaryFitting = CreateSurfaceCard();
            _cardSummaryFitting.Padding = new Thickness(0);
            Grid g5 = new Grid();
            g5.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g5.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _lblFittingTotal = new TextBlock { Text = "0 cái/bộ  |  0.00 m²", FontSize = 12, FontWeight = FontWeights.SemiBold };
            _lblFittingTotal.SetResourceReference(TextBlock.ForegroundProperty, "BrushDoneFg");
            Border h5 = BuildCardHeader("5. PHẦN PHỤ KIỆN, BỘ CHIA GAS & THIẾT BỊ", _lblFittingTotal);
            Grid.SetRow(h5, 0);
            g5.Children.Add(h5);

            _dgvFittingSummary = new DataGrid();
            _dgvFittingSummary.ItemsSource = _fittingSummaryRows;
            _dgvFittingSummary.IsReadOnly = true;
            _dgvFittingSummary.SelectionMode = DataGridSelectionMode.Single;
            _dgvFittingSummary.Columns.Add(CreateGridCol("PHÂN LOẠI", "ShapeKindLabel", 1.35, true));
            _dgvFittingSummary.Columns.Add(CreateGridCol("QUY CÁCH / MODEL / BLOCK", "SizeSpec", 1.7, true));
            _dgvFittingSummary.Columns.Add(CreateGridCol("ĐVT", "UnitText", 0.55, true));
            _dgvFittingSummary.Columns.Add(CreateGridCol("SL", "Count", 0.6, true));
            _dgvFittingSummary.Columns.Add(CreateGridCol("DÀI TIM (m)", "LengthText", 0.9, true));
            _dgvFittingSummary.Columns.Add(CreateGridCol("DT TÔN (m²)", "AreaText", 0.9, true));
            _dgvFittingSummary.SelectionChanged += OnFittingSummarySelectionChanged;
            _dgvFittingSummary.PreviewMouseLeftButtonUp += delegate
            {
                this.Dispatcher.BeginInvoke(new Action(delegate
                {
                    SummaryRowVm vm = _dgvFittingSummary.SelectedItem as SummaryRowVm;
                    if (vm != null && vm.Source != null) ZoomToSummaryGroup(vm.Source);
                }), DispatcherPriority.Input);
            };
            Grid.SetRow(_dgvFittingSummary, 1);
            g5.Children.Add(_dgvFittingSummary);
            _cardSummaryFitting.Child = g5;
            Grid.SetRow(_cardSummaryFitting, 2);
            host.Children.Add(_cardSummaryFitting);

            return host;
        }

        // BASKET VIEW
        private Grid BuildBasketContentZone()
        {
            Grid host = new Grid();
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(150) });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Top card: saved runs
            Border topCard = CreateSurfaceCard();
            topCard.Padding = new Thickness(0);
            Grid tg = new Grid();
            tg.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            tg.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _lblBasketTotals = new TextBlock { Text = "0 lượt đã lưu", FontSize = 12, FontWeight = FontWeights.SemiBold };
            _lblBasketTotals.SetResourceReference(TextBlock.ForegroundProperty, "BrushAccent");
            Border basketHdr = BuildCardHeader("CÁC LƯỢT QUÉT ĐÃ LƯU TRONG GIỎ TỔNG HỢP", _lblBasketTotals);
            Grid.SetRow(basketHdr, 0);
            tg.Children.Add(basketHdr);

            Grid body = new Grid { Margin = new Thickness(10, 8, 10, 8) };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _lstBasketEntries = new ListBox();
            _lstBasketEntries.Background = Brushes.Transparent;
            _lstBasketEntries.BorderThickness = new Thickness(0);
            _lstBasketEntries.SetResourceReference(ListBox.ForegroundProperty, "BrushTextBody");
            VirtualizingStackPanel.SetIsVirtualizing(_lstBasketEntries, true);
            VirtualizingStackPanel.SetVirtualizationMode(_lstBasketEntries, VirtualizationMode.Recycling);
            Grid.SetColumn(_lstBasketEntries, 0);
            body.Children.Add(_lstBasketEntries);

            StackPanel bBtns = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            Button bDel = new Button { Content = "Xóa lượt chọn", Style = (Style)this.FindResource("BtnSecondary"), Margin = new Thickness(0, 0, 0, 6), MinWidth = 112 };
            bDel.Click += OnRemoveBasketEntryClick;
            bBtns.Children.Add(bDel);

            Button bClr = new Button { Content = "Xóa sạch Giỏ", Style = (Style)this.FindResource("BtnSecondary"), MinWidth = 112 };
            bClr.Click += OnClearBasketClick;
            bBtns.Children.Add(bClr);
            Grid.SetColumn(bBtns, 1);
            body.Children.Add(bBtns);

            Grid.SetRow(body, 1);
            tg.Children.Add(body);
            topCard.Child = tg;
            Grid.SetRow(topCard, 0);
            host.Children.Add(topCard);

            // Bottom card: merged table
            Border botCard = CreateSurfaceCard();
            botCard.Padding = new Thickness(0);
            _dgvBasketSummary = new DataGrid();
            _dgvBasketSummary.ItemsSource = _basketSummaryRows;
            _dgvBasketSummary.IsReadOnly = true;
            _dgvBasketSummary.Columns.Add(CreateGridCol("HỆ", "SystemLabel", 0.8, true));
            _dgvBasketSummary.Columns.Add(CreateGridCol("VẬT TƯ", "MaterialName", 1.5, true));
            _dgvBasketSummary.Columns.Add(CreateGridCol("PHÂN LOẠI", "ShapeKindLabel", 1.2, true));
            _dgvBasketSummary.Columns.Add(CreateGridCol("QUY CÁCH", "SizeSpec", 1.2, true));
            _dgvBasketSummary.Columns.Add(CreateGridCol("ĐVT", "UnitText", 0.55, true));
            _dgvBasketSummary.Columns.Add(CreateGridCol("SL", "Count", 0.6, true));
            _dgvBasketSummary.Columns.Add(CreateGridCol("TỔNG DÀI (m)", "LengthText", 0.9, true));
            _dgvBasketSummary.Columns.Add(CreateGridCol("DT TÔN (m²)", "AreaText", 0.9, true));
            _dgvBasketSummary.Columns.Add(CreateGridCol("CÓ HH", "WithWasteText", 0.9, true));
            botCard.Child = _dgvBasketSummary;
            Grid.SetRow(botCard, 2);
            host.Children.Add(botCard);

            return host;
        }

        // ZONE 3: STICKY FOOTER ACTION BAR (CONCISE STATUS LEFT + SINGLE ACCENT PRIMARY CTA RIGHT)
        private Border BuildStickyFooter()
        {
            Border foot = new Border();
            foot.BorderThickness = new Thickness(0, 1, 0, 0);
            foot.SetResourceReference(Border.BorderBrushProperty, "BrushBorder");
            foot.SetResourceReference(Border.BackgroundProperty, "BrushSurface");
            foot.Padding = new Thickness(16, 0, 14, 0);

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _lblStatus = new TextBlock();
            _lblStatus.Text = "Sẵn sàng. Bước 1: Pick vùng (hoặc Toàn bản vẽ) -> Bước 2: Pick mẫu CAD -> Bước 3: Quét BKL.";
            _lblStatus.FontSize = 12;
            _lblStatus.VerticalAlignment = VerticalAlignment.Center;
            _lblStatus.TextTrimming = TextTrimming.CharacterEllipsis;
            _lblStatus.Margin = new Thickness(0, 0, 14, 0);
            _lblStatus.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextMuted");
            Grid.SetColumn(_lblStatus, 0);
            g.Children.Add(_lblStatus);

            StackPanel actions = new StackPanel();
            actions.Orientation = Orientation.Horizontal;
            actions.VerticalAlignment = VerticalAlignment.Center;

            _btnFooterExcel = new Button { Content = "Xuất Excel", Style = (Style)this.FindResource("BtnSecondary"), Margin = new Thickness(0, 0, 8, 0) };
            _btnFooterExcel.Click += OnExportExcelSmartClick;
            actions.Children.Add(_btnFooterExcel);

            _btnFooterCadTable = new Button { Content = "Bảng CAD", Style = (Style)this.FindResource("BtnSecondary"), Margin = new Thickness(0, 0, 8, 0) };
            _btnFooterCadTable.Click += OnExportCadTableSmartClick;
            actions.Children.Add(_btnFooterCadTable);

            _btnFooterSaveBasket = new Button { Content = "+ Lưu Giỏ (0)", Style = (Style)this.FindResource("BtnSecondary"), Margin = new Thickness(0, 0, 8, 0) };
            _btnFooterSaveBasket.Click += OnAddToBasketClick;
            actions.Children.Add(_btnFooterSaveBasket);

            // Single Accent Primary CTA per Rule 2!
            _btnFooterConvert = new Button { Content = "Chuyển HTS / VCS", Style = (Style)this.FindResource("BtnPrimary") };
            _btnFooterConvert.Click += OnConvertHtsClick;
            actions.Children.Add(_btnFooterConvert);

            Grid.SetColumn(actions, 1);
            g.Children.Add(actions);

            foot.Child = g;
            return foot;
        }

        // =========================================================================
        // PROGRESSIVE STEP-BY-STEP WORKFLOW HIGHLIGHTING (SINGLE ACCENT RULE)
        // =========================================================================
        private void UpdateWorkflowButtonStates()
        {
            bool step1Done = (_useWindow && _hasWindow) || _fullDrawingChosen;
            bool step2Done = (_checkedLayers.Count > 0);
            bool hasResults = (_lastResult != null && _lastResult.Items.Count > 0);
            bool hasWarnings = (_lastResult != null && _lastResult.WarningCount > 0);

            Style sPrimary = (Style)this.FindResource("BtnPrimary");
            Style sSecondary = (Style)this.FindResource("BtnSecondary");
            Style sDone = (Style)this.FindResource("BtnDone");

            // Step 1
            _btnStep1Window.Content = (_useWindow && _hasWindow) ? ("✓ Vùng " + _windowLabel) : "1. Pick vùng";
            _btnStep1Full.Content = (_fullDrawingChosen && !_useWindow) ? "✓ Toàn bản vẽ" : "Toàn bản vẽ";

            if (!step1Done && !step2Done)
            {
                _btnStep1Window.Style = sPrimary;
                _btnStep1Full.Style = sSecondary;
            }
            else if (_useWindow && _hasWindow)
            {
                _btnStep1Window.Style = sDone;
                _btnStep1Full.Style = sSecondary;
            }
            else
            {
                _btnStep1Window.Style = sSecondary;
                _btnStep1Full.Style = sDone;
            }

            // Step 2
            _btnStep2PickCad.Content = step2Done ? string.Format("✓ 2. Đã chọn ({0})", _checkedLayers.Count) : "2. Pick mẫu CAD";
            _btnStep2ClearLayer.Visibility = step2Done ? Visibility.Visible : Visibility.Collapsed;
            if (step1Done && !step2Done) _btnStep2PickCad.Style = sPrimary;
            else if (step2Done) _btnStep2PickCad.Style = sDone;
            else _btnStep2PickCad.Style = sSecondary;

            // Step 3
            _btnStep3Scan.IsEnabled = step2Done;
            _btnStep3Scan.Content = hasResults ? "↻ Quét lại" : "3. Quét BKL";
            _btnStep3Scan.Style = (step2Done && !hasResults) ? sPrimary : sSecondary;

            // QA & Batch edit
            _btnMarkQa.IsEnabled = hasWarnings;
            _btnPickFromCad.IsEnabled = hasResults;
            _btnApplyBatch.IsEnabled = hasResults;

            // Step 4 Footer Output Actions (disabled until results exist)
            bool canExport = _isBasketMode ? (_basket.Count > 0) : hasResults;
            _btnFooterExcel.IsEnabled = canExport;
            _btnFooterCadTable.IsEnabled = canExport;
            _btnFooterSaveBasket.IsEnabled = !_isBasketMode && hasResults;
            _btnFooterConvert.IsEnabled = !_isBasketMode && hasResults;

            // View Tab Badges
            int itemCount = _lastResult != null ? _lastResult.Items.Count : 0;
            int warnCount = _lastResult != null ? _lastResult.WarningCount : 0;
            int sumGroups = _mainSummaryRows.Count + _fittingSummaryRows.Count;

            _btnTabDetails.Content = warnCount > 0
                ? string.Format("Chi tiết & QA ({0} | {1} lỗi)", itemCount, warnCount)
                : string.Format("Chi tiết & QA ({0})", itemCount);
            _btnTabSummary.Content = sumGroups > 0
                ? string.Format("Tổng hợp 4 & 5 ({0})", sumGroups)
                : "Tổng hợp 4 & 5";

            // Sidebar Badge for active system
            SidebarSlot slot;
            if (_sysSlots.TryGetValue(_currentSystem, out slot))
            {
                slot.BadgeText.Text = itemCount > 999 ? "999+" : itemCount.ToString();
                slot.BadgePill.Visibility = itemCount > 0 ? Visibility.Visible : Visibility.Collapsed;
                slot.Button.ToolTip = itemCount > 0
                    ? string.Format("{0} ({1} đối tượng)", slot.TooltipTitle, itemCount)
                    : slot.TooltipTitle;
            }
        }

        // =========================================================================
        // PER-SYSTEM ISOLATED SESSION STATE & STAGGERED 60FPS ANIMATIONS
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
            st.MaterialName = _cboMaterial.Text ?? "";
            st.TargetLayer = _txtTargetLayer.Text ?? "";
            st.HtsPrefix = _txtPrefix.Text ?? "HTS";
            st.TurnOffSource = _chkTurnOffSource.IsChecked == true;
            st.DefaultH = ParseNum(_txtDefaultH.Text, 300.0);
            st.TolW = ParseNum(_txtTolW.Text, 15.0);
            st.TextRadius = ParseNum(_txtTextRadius.Text, 1800.0);
            st.Waste = ParseNum(_txtWaste.Text, 0.0);
            st.UnitIndex = _cboUnits.SelectedIndex >= 0 ? _cboUnits.SelectedIndex : 0;
            st.Propagate = _chkPropagate.IsChecked == true;
            st.IncludeBlocks = _chkIncludeBlocks.IsChecked == true;
            st.IncludeAccessories = _chkIncludeAccessories.IsChecked == true;
            st.TmcStickLengthM = (_cboTmcStickLen != null && _cboTmcStickLen.SelectedIndex == 1) ? 3.0 : 2.5;
            st.IncludeTmcAccessories = (_chkTmcVtp == null || _chkTmcVtp.IsChecked == true);
            st.OnlyQa = _chkOnlyQa.IsChecked == true;
            st.SearchQuery = _txtSearchDetail.Text ?? "";
            st.BatchSpec = _txtBatchSpec.Text ?? "";
            st.ActiveViewTab = _activeViewTab;
            st.AdvancedExpanded = (_pnlAdvanced.Visibility == Visibility.Visible);
            st.LastConfig = _lastConfig ?? new TakeoffConfig();
            st.LastResult = _lastResult ?? new TakeoffResult();
        }

        private void LoadSystemState(MepSystemType sys, bool savePrevious)
        {
            if (savePrevious) SaveCurrentSystemState();

            _isLoadingState = true;
            _currentSystem = sys;
            _isBasketMode = false;

            _pnlBasketHost.Visibility = Visibility.Collapsed;
            _pnlSystemHost.Visibility = Visibility.Visible;
            _segTabContainer.Visibility = Visibility.Visible;

            UpdateSidebarActiveVisual(sys, false);

            SystemSessionState st = GetOrCreateSystemState(sys);
            _checkedLayers = new HashSet<string>(st.SelectedLayers, StringComparer.OrdinalIgnoreCase);
            _useWindow = st.UseWindow;
            _hasWindow = st.HasWindow;
            _fullDrawingChosen = st.FullDrawingChosen;
            _winMin = st.WinMin;
            _winMax = st.WinMax;
            _windowLabel = st.WindowLabel ?? "";
            _lastConfig = st.LastConfig ?? new TakeoffConfig();
            _lastResult = st.LastResult ?? new TakeoffResult();

            _lblPageTitle.Text = SystemPresets.GetSystemDisplayName(sys);

            string[] mats = SystemPresets.GetMaterialPresets(sys);
            _cboMaterial.Items.Clear();
            foreach (string m in mats) _cboMaterial.Items.Add(m);
            _cboMaterial.Text = string.IsNullOrEmpty(st.MaterialName) && mats.Length > 0 ? mats[0] : st.MaterialName;

            _txtTargetLayer.Text = string.IsNullOrEmpty(st.TargetLayer) ? SystemPresets.GetDefaultTargetLayer(sys) : st.TargetLayer;
            _txtPrefix.Text = string.IsNullOrEmpty(st.HtsPrefix) ? "HTS" : st.HtsPrefix;
            _chkTurnOffSource.IsChecked = st.TurnOffSource;
            _txtDefaultH.Text = st.DefaultH.ToString("0");
            _txtTolW.Text = st.TolW.ToString("0");
            _txtTextRadius.Text = st.TextRadius.ToString("0");
            _txtWaste.Text = st.Waste.ToString("0.#");
            _cboUnits.SelectedIndex = st.UnitIndex == 1 ? 1 : 0;
            _chkPropagate.IsChecked = st.Propagate;
            _chkIncludeBlocks.IsChecked = st.IncludeBlocks;
            _chkIncludeAccessories.IsChecked = st.IncludeAccessories;
            if (_cboTmcStickLen != null)
            {
                _cboTmcStickLen.SelectedIndex = (st.TmcStickLengthM >= 2.9) ? 1 : 0;
            }
            if (_chkTmcVtp != null)
            {
                _chkTmcVtp.IsChecked = st.IncludeTmcAccessories;
            }
            if (_pnlTmcStickOptions != null)
            {
                _pnlTmcStickOptions.Visibility = (sys == MepSystemType.CableTray) ? Visibility.Visible : Visibility.Collapsed;
            }
            _chkOnlyQa.IsChecked = st.OnlyQa;
            _txtSearchDetail.Text = st.SearchQuery ?? "";
            _txtBatchSpec.Text = st.BatchSpec ?? "";

            _pnlAdvanced.Visibility = st.AdvancedExpanded ? Visibility.Visible : Visibility.Collapsed;
            _btnToggleAdvanced.Content = st.AdvancedExpanded ? "Tùy chọn nâng cao ▴" : "Tùy chọn nâng cao ▾";

            if (sys == MepSystemType.RefAndCondensate)
            {
                _chkIncludeAccessories.Content = "Tự nhận diện Bộ chia gas (Refnet), Bẫy dầu & Bơm nước ngưng";
            }
            else if (sys == MepSystemType.HvacDuct || sys == MepSystemType.FireProtection)
            {
                _chkIncludeAccessories.Content = "Tự nhận diện Miệng gió (SAG/RAG), Van gió (VCD/FD) & Tiêu âm";
            }
            else
            {
                _chkIncludeAccessories.Content = "Tự nhận diện phụ kiện & ký hiệu nhãn kèm theo";
            }

            UpdateSelectedLayersText();
            BindSplitSummaries();
            BindDetailsGrid();

            _activeViewTab = st.ActiveViewTab;
            ApplyViewTabVisibility();

            _isLoadingState = false;
            UpdateWorkflowButtonStates();

            // Staggered 60fps CubicEase entrance animation (Rule 4)
            FrameworkElement activeCard = (_activeViewTab == 0) ? (FrameworkElement)_cardDetails : (FrameworkElement)_pnlSummaryHost;
            WpfNativeEffects.AnimateStaggeredEntrance(_cardStepper, activeCard);

            if (_lastResult.Items.Count > 0)
            {
                SetStatus(string.Format("[{0}] Đã khôi phục {1} đối tượng | Dài: {2:0.00} m | DT: {3:0.00} m².",
                    SystemPresets.GetSystemCode(sys), _lastResult.Items.Count, _lastResult.GrandTotalLengthM, _lastResult.GrandTotalAreaM2));
            }
            else
            {
                string nttHint = "";
                if (sys == MepSystemType.HvacDuct || sys == MepSystemType.RefAndCondensate ||
                    sys == MepSystemType.CableTray || sys == MepSystemType.Electrical)
                {
                    if (NttLibraryCatalog.IsAvailable)
                    {
                        nttHint = string.Format(" | NTT Sync: {0} DHKK + {1} Điện",
                            NttLibraryCatalog.DhkkCount, NttLibraryCatalog.ElectricalCount);
                    }
                }
                SetStatus(string.Format("[{0}] Bước 1: Pick vùng (hoặc Toàn bản vẽ) -> Bước 2: Pick mẫu CAD -> Bước 3: Quét BKL{1}.",
                    SystemPresets.GetSystemCode(sys), nttHint));
            }
        }

        private void SelectToolMode(SourceToolMode mode)
        {
            _currentToolMode = mode;
            if (_btnToolHtools != null) _btnToolHtools.Tag = (mode == SourceToolMode.Htools) ? "ACTIVE" : "INACTIVE";
            if (_btnToolNtt != null) _btnToolNtt.Tag = (mode == SourceToolMode.NttTools) ? "ACTIVE" : "INACTIVE";
            if (_btnToolLispNam != null) _btnToolLispNam.Tag = (mode == SourceToolMode.LispNam) ? "ACTIVE" : "INACTIVE";

            // Prune layers belonging to a different tool mode so Htools never scans NTT layers & vice versa
            HashSet<string> kept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string l in _checkedLayers)
            {
                if (SystemPresets.IsLayerAllowedForToolMode(l, mode)) kept.Add(l);
            }
            if (kept.Count != _checkedLayers.Count)
            {
                _checkedLayers = kept;
                UpdateSelectedLayersText();
                UpdateWorkflowButtonStates();
            }

            SetStatus(string.Format("[{0}] {1}", SystemPresets.GetToolModeLabel(mode), SystemPresets.GetToolModeDescription(mode)));
        }

        private void SelectSystem(MepSystemType sys)
        {
            if (!_isBasketMode && sys == _currentSystem) return;
            LoadSystemState(sys, true);
        }

        private void SwitchViewTab(int tabIndex)
        {
            if (_activeViewTab == tabIndex) return;
            _activeViewTab = tabIndex;
            ApplyViewTabVisibility();

            if (tabIndex == 0)
            {
                WpfNativeEffects.AnimateStaggeredEntrance(_cardDetails);
            }
            else
            {
                WpfNativeEffects.AnimateStaggeredEntrance(_cardSummaryMain, _cardSummaryFitting);
            }
        }

        private void ApplyViewTabVisibility()
        {
            _cardDetails.Visibility = (_activeViewTab == 0) ? Visibility.Visible : Visibility.Collapsed;
            _pnlSummaryHost.Visibility = (_activeViewTab == 1) ? Visibility.Visible : Visibility.Collapsed;
            _btnTabDetails.Tag = (_activeViewTab == 0) ? "ACTIVE" : "INACTIVE";
            _btnTabSummary.Tag = (_activeViewTab == 1) ? "ACTIVE" : "INACTIVE";
        }

        private void ShowBasketView()
        {
            if (!_isBasketMode) SaveCurrentSystemState();
            _isBasketMode = true;

            UpdateSidebarActiveVisual(_currentSystem, true);
            _lblPageTitle.Text = "Giỏ Tổng Hợp Đa Hệ MEP";
            _segTabContainer.Visibility = Visibility.Collapsed;
            _pnlSystemHost.Visibility = Visibility.Collapsed;
            _pnlBasketHost.Visibility = Visibility.Visible;

            BindBasketView();
            UpdateWorkflowButtonStates();
            WpfNativeEffects.AnimateStaggeredEntrance(_pnlBasketHost);
        }

        private void UpdateSidebarActiveVisual(MepSystemType activeSys, bool isBasket)
        {
            Brush accentBrush = (Brush)this.FindResource("BrushAccent");
            Brush mutedBrush = (Brush)this.FindResource("BrushTextMuted");

            foreach (KeyValuePair<MepSystemType, SidebarSlot> kv in _sysSlots)
            {
                bool active = !isBasket && kv.Key == activeSys;
                SetSlotActive(kv.Value, active, accentBrush, mutedBrush);
            }
            SetSlotActive(_basketSlot, isBasket, accentBrush, mutedBrush);
        }

        private static void SetSlotActive(SidebarSlot slot, bool active, Brush accentBrush, Brush mutedBrush)
        {
            slot.ActiveIndicator.Opacity = active ? 1.0 : 0.0;
            System.Windows.Shapes.Path p = slot.IconBox.Child as System.Windows.Shapes.Path;
            if (p != null) p.Stroke = active ? accentBrush : mutedBrush;
        }

        private void OnToggleThemeClick(object sender, RoutedEventArgs e)
        {
            _isDark = !_isDark;
            WpfThemeManager.SaveDarkPref(_isDark);
            this.Resources.MergedDictionaries.Clear();
            this.Resources.MergedDictionaries.Add(WpfThemeManager.BuildThemeResources(_isDark));

            Brush muted = (Brush)this.FindResource("BrushTextMuted");
            _icoTheme = SvgIcons.CreateIcon(_isDark ? SvgIcons.Sun : SvgIcons.Moon, 17, muted, 1.6);
            _btnTheme.Content = _icoTheme;

            UpdateSidebarActiveVisual(_currentSystem, _isBasketMode);
            UpdateWorkflowButtonStates();
            BindDetailsGrid();
        }

        private void OnToggleAdvancedClick(object sender, RoutedEventArgs e)
        {
            bool show = (_pnlAdvanced.Visibility != Visibility.Visible);
            _pnlAdvanced.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            _btnToggleAdvanced.Content = show ? "Tùy chọn nâng cao ▴" : "Tùy chọn nâng cao ▾";
            if (show) WpfNativeEffects.AnimateStaggeredEntrance(_pnlAdvanced);
        }

        // =========================================================================
        // AUTOCAD INTERACTION WITH GPU-SAFE GHOST MODE (RULE 5)
        // =========================================================================
        public void RefreshActiveDocument()
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                _lblDocSub.Text = "Chưa mở bản vẽ AutoCAD";
                _allLayers.Clear();
                UpdateSelectedLayersText();
                return;
            }
            string file = Path.GetFileName(doc.Name);
            _lblDocSub.Text = file;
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
            if (_checkedLayers.Count == 0)
            {
                _lblSelectedLayers.Text = "Layer nguồn: chưa chọn";
                _lblSelectedLayers.ToolTip = null;
                _lblSelectedLayers.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextMuted");
            }
            else
            {
                List<string> list = new List<string>(_checkedLayers);
                list.Sort(StringComparer.OrdinalIgnoreCase);
                string joined = string.Join(", ", list.ToArray());
                _lblSelectedLayers.Text = string.Format("Layer ({0}): {1}", list.Count, joined);
                _lblSelectedLayers.ToolTip = joined;
                _lblSelectedLayers.SetResourceReference(TextBlock.ForegroundProperty, "BrushAccent");
            }
        }

        private void OnPickWindowClick(object sender, RoutedEventArgs e)
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) { SetStatus("Chưa có bản vẽ AutoCAD nào đang mở."); return; }

            Point3d p1 = Point3d.Origin, p2 = Point3d.Origin;
            bool ok = false;
            try
            {
                WpfNativeEffects.SetGhostMode(this, true);
                ok = CadActionsService.PickWindowRegion(doc, out p1, out p2);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Lỗi chọn vùng: " + ex.Message, "Hưng Trí BKL");
            }
            finally
            {
                WpfNativeEffects.SetGhostMode(this, false);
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
                SetStatus("Đã khoanh vùng " + _windowLabel + ". Tiếp theo bấm Bước 2: Pick mẫu CAD.");
            }
        }

        private void OnChooseFullDrawingClick(object sender, RoutedEventArgs e)
        {
            _useWindow = false;
            _hasWindow = false;
            _fullDrawingChosen = true;
            _windowLabel = "";
            UpdateWorkflowButtonStates();
            SetStatus("Phạm vi: Toàn bản vẽ. Tiếp theo bấm Bước 2: Pick mẫu CAD.");
        }

        private void OnPickLayersClick(object sender, RoutedEventArgs e)
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) { SetStatus("Chưa có bản vẽ AutoCAD nào đang mở."); return; }

            List<string> picked = new List<string>();
            try
            {
                WpfNativeEffects.SetGhostMode(this, true);
                picked = CadActionsService.PickLayersFromEntities(doc);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Lỗi Pick mẫu CAD: " + ex.Message, "Hưng Trí BKL");
            }
            finally
            {
                WpfNativeEffects.SetGhostMode(this, false);
            }

            if (picked.Count == 0)
            {
                SetStatus("Đã hủy chọn mẫu trên CAD.");
                return;
            }
            if (!_hasWindow && !_fullDrawingChosen) _fullDrawingChosen = true;
            _allLayers = GeometryEngine.GetAllLayerNames(doc);

            List<string> rejected = new List<string>();
            int autoAddedCompanions = 0;
            foreach (string l in picked)
            {
                if (!SystemPresets.IsLayerAllowedForToolMode(l, _currentToolMode) ||
                    !SystemPresets.IsLayerAllowedForSystem(l, _currentSystem, false))
                {
                    rejected.Add(l);
                    continue;
                }
                _checkedLayers.Add(l);
                if (_currentToolMode == SourceToolMode.NttTools)
                {
                    foreach (string comp in SystemPresets.GetCompanionNttLayers(l, _allLayers, _currentSystem))
                    {
                        if (_checkedLayers.Add(comp)) autoAddedCompanions++;
                    }
                }
            }

            UpdateSelectedLayersText();
            UpdateWorkflowButtonStates();

            if (rejected.Count > 0)
            {
                MepSystemType? firstOther = SystemPresets.DetectLayerSystem(rejected[0]);
                string otherLabel = firstOther.HasValue ? SystemPresets.GetSystemCode(firstOther.Value) : "hệ khác";
                SetStatus(string.Format("[{0}] Bỏ qua {1} Layer thuộc hệ {2} ({3}). Hãy chuyển đúng tab hệ để quét!",
                    SystemPresets.GetSystemCode(_currentSystem), rejected.Count, otherLabel, rejected[0]));
            }
            else if (autoAddedCompanions > 0)
            {
                SetStatus(string.Format("Đã chọn {0} Layer (tự kèm {1} Layer phụ kiện NTT). Bấm Bước 3: Quét BKL!",
                    _checkedLayers.Count, autoAddedCompanions));
            }
            else
            {
                SetStatus(string.Format("Đã chọn {0} Layer. Bấm Bước 3: Quét BKL để chạy!", _checkedLayers.Count));
            }
        }

        private void OnOpenLayerPickerClick(object sender, RoutedEventArgs e)
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc != null)
            {
                try { _allLayers = GeometryEngine.GetAllLayerNames(doc); } catch { }
            }
            WpfLayerPickerDialog dlg = new WpfLayerPickerDialog(_allLayers, _checkedLayers, _isDark, _currentSystem, _currentToolMode);
            dlg.Owner = this;
            if (dlg.ShowDialog() == true)
            {
                HashSet<string> next = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string l in dlg.SelectedLayers)
                {
                    next.Add(l);
                    foreach (string comp in SystemPresets.GetCompanionNttLayers(l, _allLayers, _currentSystem))
                    {
                        next.Add(comp);
                    }
                }
                _checkedLayers = next;
                if (_checkedLayers.Count > 0 && !_hasWindow && !_fullDrawingChosen) _fullDrawingChosen = true;
                UpdateSelectedLayersText();
                UpdateWorkflowButtonStates();
            }
        }

        private void OnClearSelectedLayersClick(object sender, RoutedEventArgs e)
        {
            _checkedLayers.Clear();
            UpdateSelectedLayersText();
            UpdateWorkflowButtonStates();
            SetStatus("Đã bỏ chọn toàn bộ Layer nguồn của hệ hiện tại.");
        }

        private TakeoffConfig BuildCurrentConfig()
        {
            TakeoffConfig cfg = new TakeoffConfig();
            cfg.ToolMode = _currentToolMode;
            cfg.SystemType = _currentSystem;
            cfg.SystemLabel = SystemPresets.GetSystemCode(_currentSystem);
            cfg.MaterialName = string.IsNullOrWhiteSpace(_cboMaterial.Text) ? "Vật tư MEP" : _cboMaterial.Text.Trim();
            cfg.TargetLayer = string.IsNullOrWhiteSpace(_txtTargetLayer.Text)
                ? SystemPresets.GetDefaultTargetLayer(_currentSystem)
                : _txtTargetLayer.Text.Trim();
            cfg.HtsPrefix = string.IsNullOrWhiteSpace(_txtPrefix.Text) ? "HTS" : _txtPrefix.Text.Trim();
            cfg.TurnOffSourceLayers = _chkTurnOffSource.IsChecked == true;
            cfg.SelectedLayers = new List<string>(_checkedLayers);
            cfg.UseWindowSelection = _useWindow && _hasWindow;
            cfg.WindowMin = _winMin;
            cfg.WindowMax = _winMax;
            cfg.DefaultHeightMm = ParseNum(_txtDefaultH.Text, SystemPresets.GetDefaultHeightForSystem(_currentSystem));
            cfg.WidthToleranceMm = Math.Max(1.0, ParseNum(_txtTolW.Text, 15.0));
            cfg.TextSearchRadiusMm = Math.Max(100.0, ParseNum(_txtTextRadius.Text, 1800.0));
            cfg.WasteFactorPercent = Math.Max(0.0, ParseNum(_txtWaste.Text, 0.0));
            cfg.UnitScaleToMeter = (_cboUnits.SelectedIndex == 1) ? 1.0 : 0.001;
            cfg.EnablePropagation = _chkPropagate.IsChecked == true;
            cfg.IncludeBlocksOnLayer = _chkIncludeBlocks.IsChecked == true;
            cfg.IncludeHvacGrillesAndDampers = _chkIncludeAccessories.IsChecked == true;
            cfg.TmcStickLengthM = (_cboTmcStickLen != null && _cboTmcStickLen.SelectedIndex == 1) ? 3.0 : 2.5;
            cfg.IncludeTmcAccessories = (_chkTmcVtp == null || _chkTmcVtp.IsChecked == true);
            return cfg;
        }

        private void OnTmcAuxOptionChanged(object sender, RoutedEventArgs e)
        {
            if (_isLoadingState) return;
            double stickM = (_cboTmcStickLen != null && _cboTmcStickLen.SelectedIndex == 1) ? 3.0 : 2.5;
            bool incVtp = (_chkTmcVtp == null || _chkTmcVtp.IsChecked == true);
            if (_lastConfig != null)
            {
                _lastConfig.TmcStickLengthM = stickM;
                _lastConfig.IncludeTmcAccessories = incVtp;
            }
            if (_lastResult != null && _lastResult.Items != null && _lastResult.Items.Count > 0 && _lastConfig != null)
            {
                GeometryEngine.RebuildSummary(_lastResult, _lastConfig);
                BindSplitSummaries();
                SaveCurrentSystemState();
                SetStatus(incVtp
                    ? string.Format("[TMC] Đã cập nhật Vật tư phụ theo cây tiêu chuẩn {0:0.#} m.", stickM)
                    : "[TMC] Đã tắt tự động bốc Vật tư phụ.");
            }
            else
            {
                SaveCurrentSystemState();
            }
        }

        private void OnScanClick(object sender, RoutedEventArgs e)
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null || _checkedLayers.Count == 0) return;

            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                _lastConfig = BuildCurrentConfig();
                _lastResult = GeometryEngine.RunTakeoff(doc, _lastConfig);

                BindSplitSummaries();
                BindDetailsGrid();
                SaveCurrentSystemState();
                UpdateWorkflowButtonStates();

                SetStatus(string.Format("[{0}] Quét xong {1} đối tượng | Dài: {2:0.00} m | DT: {3:0.00} m² | QA: {4} cảnh báo.",
                    _lastConfig.SystemLabel, _lastResult.Items.Count, _lastResult.GrandTotalLengthM, _lastResult.GrandTotalAreaM2, _lastResult.WarningCount));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Lỗi khi quét bản vẽ: " + ex.Message, "Hưng Trí BKL", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        }

        // =========================================================================
        // VIRTUALIZED DATAGRID BINDING & 1-CLICK AUTOCAD ZOOM + PICK
        // =========================================================================
        private void BindSplitSummaries()
        {
            _suppressSelectionZoom = true;
            _mainSummaryRows.Clear();
            _fittingSummaryRows.Clear();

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

                SummaryRowVm vm = new SummaryRowVm
                {
                    Source = r,
                    SystemLabel = r.SystemLabel,
                    MaterialName = r.MaterialName,
                    ShapeKindLabel = r.ShapeKindLabel,
                    SizeSpec = r.SizeSpec,
                    ThicknessText = r.SheetThicknessMm > 0 ? r.SheetThicknessMm.ToString("0.00") : "-",
                    UnitText = string.IsNullOrEmpty(r.PrimaryUnit) ? (isMain ? "m" : "cái") : r.PrimaryUnit,
                    Count = r.Count,
                    LengthText = r.TotalLengthM.ToString("0.00"),
                    AreaText = r.TotalAreaM2.ToString("0.00"),
                    WithWasteText = r.TotalAreaWithWasteM2 > 0 ? r.TotalAreaWithWasteM2.ToString("0.00") : r.TotalLengthWithWasteM.ToString("0.00")
                };

                if (isMain)
                {
                    _mainSummaryRows.Add(vm);
                    mainLen += r.TotalLengthM;
                    mainArea += r.TotalAreaM2;
                }
                else
                {
                    _fittingSummaryRows.Add(vm);
                    fitCount += r.Count;
                    fitArea += r.TotalAreaM2;
                }
            }

            _lblMainTotal.Text = string.Format("{0:0.00} m  |  {1:0.00} m²", mainLen, mainArea);
            _lblFittingTotal.Text = string.Format("{0} cái/bộ  |  {1:0.00} m²", fitCount, fitArea);
            _suppressSelectionZoom = false;
        }

        private void BindDetailsGrid()
        {
            _suppressSelectionZoom = true;
            _detailRows.Clear();

            bool onlyWarn = _chkOnlyQa.IsChecked == true;
            string q = (_txtSearchDetail.Text ?? "").Trim();

            foreach (TakeoffItem it in _lastResult.Items)
            {
                if (onlyWarn && !it.IsWarning) continue;
                if (!string.IsNullOrEmpty(q))
                {
                    bool hit = (it.SizeSpec != null && it.SizeSpec.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                               (it.ShapeKindLabel != null && it.ShapeKindLabel.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                               (it.StatusLabel != null && it.StatusLabel.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                               (it.Handle != null && it.Handle.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!hit) continue;
                }

                string qaTag = "";
                if (it.Status == MatchStatus.MissingText) qaTag = "MISSING";
                else if (it.Status == MatchStatus.SizeMismatch) qaTag = "MISMATCH";
                else if (it.Status == MatchStatus.ManualEdited) qaTag = "EDITED";

                bool isPureVertical = it.VerticalHeightM > 0.001 && Math.Abs(it.LengthM - it.VerticalHeightM) < 0.05;
                _detailRows.Add(new DetailRowVm
                {
                    Source = it,
                    SourceType = it.SourceEntityType,
                    SizeSpec = it.SizeSpec,
                    ShapeKindLabel = it.ShapeKindLabel,
                    GeomWidthText = it.GeomWidthMm > 0 ? it.GeomWidthMm.ToString("0") : "-",
                    ElevationText = it.ElevationText,
                    LengthText = isPureVertical ? "-" : it.LengthM.ToString("0.00"),
                    VerticalHeightText = it.VerticalHeightText,
                    AreaText = it.AreaM2.ToString("0.00"),
                    StatusLabel = it.StatusLabel,
                    Handle = it.Handle,
                    QaState = qaTag
                });
            }

            _dgvDetails.SelectedItem = null;
            _suppressSelectionZoom = false;
        }

        private void OnPickEntityToFindRowClick(object sender, RoutedEventArgs e)
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null || _lastResult == null || _lastResult.Items.Count == 0) return;

            Autodesk.AutoCAD.DatabaseServices.ObjectId pickedId = Autodesk.AutoCAD.DatabaseServices.ObjectId.Null;
            try
            {
                WpfNativeEffects.SetGhostMode(this, true);
                pickedId = CadActionsService.PickSingleEntityOnCad(doc);
            }
            catch (Exception ex)
            {
                SetStatus("Lỗi Pick đối tượng trên CAD: " + ex.Message);
            }
            finally
            {
                WpfNativeEffects.SetGhostMode(this, false);
            }

            if (pickedId.IsNull) return;

            // Find matching TakeoffItem (either direct ObjectId or inside ChildObjectIds)
            TakeoffItem matchedItem = null;
            foreach (TakeoffItem it in _lastResult.Items)
            {
                if (it.ObjectId == pickedId)
                {
                    matchedItem = it;
                    break;
                }
                if (it.ChildObjectIds != null && it.ChildObjectIds.Contains(pickedId))
                {
                    matchedItem = it;
                    break;
                }
            }

            if (matchedItem == null)
            {
                SetStatus("Đối tượng vừa chọn không nằm trong kết quả quét của hệ hiện tại.");
                return;
            }

            // Ensure visible in current grid (clear QA/search filter if hidden)
            DetailRowVm targetRow = FindDetailRow(matchedItem);
            if (targetRow == null)
            {
                _isLoadingState = true;
                _chkOnlyQa.IsChecked = false;
                _txtSearchDetail.Text = "";
                _isLoadingState = false;
                BindDetailsGrid();
                targetRow = FindDetailRow(matchedItem);
            }

            if (targetRow != null)
            {
                _suppressSelectionZoom = true;
                _dgvDetails.SelectedItem = targetRow;
                _dgvDetails.ScrollIntoView(targetRow);
                _dgvDetails.Focus();
                _suppressSelectionZoom = false;
                SetStatus(string.Format("Đã tìm thấy trên bảng: Handle={0} ({1} | {2} | Dài {3:0.00}m)",
                    matchedItem.Handle, matchedItem.ShapeKindLabel, matchedItem.SizeSpec, matchedItem.LengthM));
            }
        }

        private DetailRowVm FindDetailRow(TakeoffItem item)
        {
            foreach (DetailRowVm vm in _detailRows)
            {
                if (vm != null && object.ReferenceEquals(vm.Source, item)) return vm;
            }
            return null;
        }

        private void OnDetailSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSelectionZoom) return;
            TriggerZoomSelectedDetails();
        }

        private void TriggerZoomSelectedDetails()
        {
            if (_suppressSelectionZoom) return;
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            List<TakeoffItem> selected = new List<TakeoffItem>();
            foreach (object obj in _dgvDetails.SelectedItems)
            {
                DetailRowVm vm = obj as DetailRowVm;
                if (vm != null && vm.Source != null) selected.Add(vm.Source);
            }
            if (selected.Count == 0) return;

            string sig = "D|" + selected[0].Handle + "|" + selected.Count;
            DateTime now = DateTime.UtcNow;
            if (sig == _lastZoomSignature && (now - _lastZoomTimeUtc).TotalMilliseconds < 150.0) return;
            _lastZoomSignature = sig;
            _lastZoomTimeUtc = now;

            string err = CadActionsService.ZoomAndHighlightEntities(doc, selected);
            if (!string.IsNullOrEmpty(err))
            {
                SetStatus("Lỗi Zoom & chọn CAD: " + err);
                return;
            }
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

        private void OnMainSummarySelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSelectionZoom) return;
            SummaryRowVm vm = _dgvMainSummary.SelectedItem as SummaryRowVm;
            if (vm != null && vm.Source != null) ZoomToSummaryGroup(vm.Source);
        }

        private void OnFittingSummarySelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSelectionZoom) return;
            SummaryRowVm vm = _dgvFittingSummary.SelectedItem as SummaryRowVm;
            if (vm != null && vm.Source != null) ZoomToSummaryGroup(vm.Source);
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
            if (matches.Count == 0)
            {
                if (!string.IsNullOrEmpty(row.FormulaDetail))
                {
                    SetStatus(string.Format("[{0}] {1}: {2}", row.ShapeKindLabel, row.SizeSpec, row.FormulaDetail));
                }
                return;
            }

            string sig = "S|" + row.ShapeKindLabel + "|" + row.SizeSpec;
            DateTime now = DateTime.UtcNow;
            if (sig == _lastZoomSignature && (now - _lastZoomTimeUtc).TotalMilliseconds < 150.0) return;
            _lastZoomSignature = sig;
            _lastZoomTimeUtc = now;

            string err = CadActionsService.ZoomAndHighlightEntities(doc, matches);
            if (!string.IsNullOrEmpty(err))
            {
                SetStatus("Lỗi Zoom nhóm CAD: " + err);
                return;
            }
            SetStatus(string.Format("Đã Zoom & chọn nhóm [{0} | {1}] ({2} đối tượng trên CAD).",
                row.ShapeKindLabel, row.SizeSpec, matches.Count));
        }

        private void OnDetailCellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            if (e.EditAction != DataGridEditAction.Commit) return;
            DetailRowVm vm = e.Row.Item as DetailRowVm;
            TextBox tb = e.EditingElement as TextBox;
            if (vm == null || vm.Source == null || tb == null) return;

            string raw = (tb.Text ?? "").Trim();
            if (string.IsNullOrEmpty(raw)) return;

            string header = e.Column != null && e.Column.Header != null ? e.Column.Header.ToString() : "";
            if (header.IndexOf("CAO ĐỘ H", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                double newH;
                if (!TryParseVerticalHeightMeters(raw, out newH))
                {
                    SetStatus("Giá trị Cao độ H không hợp lệ (ví dụ: 2.8 hoặc 2800mm).");
                    return;
                }
                ApplyManualVerticalHeightToItem(vm.Source, newH);
                this.Dispatcher.BeginInvoke(new Action(delegate
                {
                    GeometryEngine.RebuildSummary(_lastResult, _lastConfig);
                    BindSplitSummaries();
                    BindDetailsGrid();
                    UpdateWorkflowButtonStates();
                    SetStatus(string.Format(CultureInfo.InvariantCulture, "Đã cập nhật Cao độ H = {0:0.00} m (Tổng dài: {1:0.00} m).", newH, vm.Source.LengthM));
                }), DispatcherPriority.Background);
                return;
            }

            ApplyManualSpecToItem(vm.Source, raw);
            this.Dispatcher.BeginInvoke(new Action(delegate
            {
                GeometryEngine.RebuildSummary(_lastResult, _lastConfig);
                BindSplitSummaries();
                BindDetailsGrid();
                UpdateWorkflowButtonStates();
                SetStatus("Đã cập nhật quy cách '" + raw + "'.");
            }), DispatcherPriority.Background);
        }

        private static bool TryParseVerticalHeightMeters(string raw, out double meters)
        {
            meters = 0.0;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim().ToLowerInvariant().Replace(",", ".");
            bool isMm = s.EndsWith("mm");
            if (isMm) s = s.Substring(0, s.Length - 2).Trim();
            else if (s.EndsWith("m")) s = s.Substring(0, s.Length - 1).Trim();
            if (s.StartsWith("h=") || s.StartsWith("h:")) s = s.Substring(2).Trim();

            double v;
            if (!double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out v) || v < 0.0) return false;
            if (isMm || v > 30.0) v = v / 1000.0;
            meters = v;
            return true;
        }

        private static void ApplyManualVerticalHeightToItem(TakeoffItem it, double newH)
        {
            if (it == null) return;
            double oldH = it.VerticalHeightM;
            double baseHorizM = Math.Max(0.0, it.LengthM - oldH);
            it.VerticalHeightM = newH;
            it.LengthM = baseHorizM + newH;
            it.GeomLengthMm = it.LengthM * 1000.0;
        }

        private void OnApplyBatchSpecClick(object sender, RoutedEventArgs e)
        {
            string spec = (_txtBatchSpec.Text ?? "").Trim();
            if (string.IsNullOrEmpty(spec)) return;

            List<TakeoffItem> targets = new List<TakeoffItem>();
            foreach (object obj in _dgvDetails.SelectedItems)
            {
                DetailRowVm vm = obj as DetailRowVm;
                if (vm != null && vm.Source != null) targets.Add(vm.Source);
            }
            if (targets.Count == 0)
            {
                SetStatus("Chọn 1 hoặc nhiều dòng trong bảng trước khi bấm Gán chọn.");
                return;
            }

            if (spec.StartsWith("H=", StringComparison.OrdinalIgnoreCase) ||
                spec.StartsWith("H:", StringComparison.OrdinalIgnoreCase))
            {
                double batchH;
                if (TryParseVerticalHeightMeters(spec, out batchH))
                {
                    foreach (TakeoffItem it in targets) ApplyManualVerticalHeightToItem(it, batchH);
                    GeometryEngine.RebuildSummary(_lastResult, _lastConfig);
                    BindSplitSummaries();
                    BindDetailsGrid();
                    UpdateWorkflowButtonStates();
                    SetStatus(string.Format(CultureInfo.InvariantCulture, "Đã gán Cao độ H = {0:0.00} m cho {1} dòng chọn.", batchH, targets.Count));
                    return;
                }
            }

            foreach (TakeoffItem it in targets) ApplyManualSpecToItem(it, spec);
            GeometryEngine.RebuildSummary(_lastResult, _lastConfig);
            BindSplitSummaries();
            BindDetailsGrid();
            UpdateWorkflowButtonStates();
            SetStatus(string.Format("Đã gán quy cách '{0}' cho {1} đối tượng.", spec, targets.Count));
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

        // =========================================================================
        // QA, BASKET, EXCEL, CAD TABLE & HTS/VCS EXPORT
        // =========================================================================
        private void OnMarkQaClick(object sender, RoutedEventArgs e)
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null || _lastResult == null) return;
            int cnt = CadActionsService.DrawQaErrorMarkers(doc, _lastResult.Items, _lastConfig);
            SetStatus(cnt > 0
                ? string.Format("Đã khoanh {0} vòng cảnh báo QA trên layer '{1}'.", cnt, CadActionsService.QaLayerName)
                : "Không có lỗi QA nào cần khoanh!");
        }

        private void OnClearQaClick(object sender, RoutedEventArgs e)
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            int erased = CadActionsService.ClearQaErrorMarkers(doc);
            SetStatus(string.Format("Đã xóa {0} đối tượng đánh dấu QA trên CAD.", erased));
        }

        private void OnAddToBasketClick(object sender, RoutedEventArgs e)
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
            _basketSlot.BadgeText.Text = _basket.Count.ToString();
            _basketSlot.BadgePill.Visibility = _basket.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            _btnFooterSaveBasket.Content = string.Format("+ Lưu Giỏ ({0})", _basket.Count);
        }

        private void BindBasketView()
        {
            _lstBasketEntries.Items.Clear();
            foreach (BasketEntry be in _basket)
            {
                _lstBasketEntries.Items.Add(string.Format("[{0}] {1}  |  {2}  ({3} đối tượng | Layer: {4})",
                    be.AddedAt.ToString("HH:mm:ss"), be.SystemLabel, be.MaterialName, be.Items.Count, be.SourceLayersText));
            }
            List<TakeoffSummaryRow> merged = BuildMergedBasketSummary();
            _basketSummaryRows.Clear();
            double totLen = 0, totArea = 0;
            foreach (TakeoffSummaryRow r in merged)
            {
                _basketSummaryRows.Add(new SummaryRowVm
                {
                    Source = r,
                    SystemLabel = r.SystemLabel,
                    MaterialName = r.MaterialName,
                    ShapeKindLabel = r.ShapeKindLabel,
                    SizeSpec = r.SizeSpec,
                    UnitText = string.IsNullOrEmpty(r.PrimaryUnit) ? "m" : r.PrimaryUnit,
                    Count = r.Count,
                    LengthText = r.TotalLengthM.ToString("0.00"),
                    AreaText = r.TotalAreaM2.ToString("0.00"),
                    WithWasteText = r.TotalAreaWithWasteM2 > 0 ? r.TotalAreaWithWasteM2.ToString("0.00") : r.TotalLengthWithWasteM.ToString("0.00")
                });
                totLen += r.TotalLengthM;
                totArea += r.TotalAreaM2;
            }
            _lblBasketTotals.Text = string.Format("{0} lượt  |  {1:0.00} m  |  {2:0.00} m²", _basket.Count, totLen, totArea);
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
                        acc = new TakeoffSummaryRow
                        {
                            SystemLabel = r.SystemLabel,
                            MaterialName = r.MaterialName,
                            ShapeKindLabel = r.ShapeKindLabel,
                            SizeSpec = r.SizeSpec,
                            SheetThicknessMm = r.SheetThicknessMm,
                            PrimaryUnit = r.PrimaryUnit,
                            FormulaDetail = r.FormulaDetail
                        };
                        map[key] = acc;
                    }
                    else if (!string.IsNullOrEmpty(r.FormulaDetail))
                    {
                        acc.FormulaDetail = string.IsNullOrEmpty(acc.FormulaDetail)
                            ? r.FormulaDetail
                            : (acc.FormulaDetail + " | " + r.FormulaDetail);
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

        private void OnRemoveBasketEntryClick(object sender, RoutedEventArgs e)
        {
            int idx = _lstBasketEntries.SelectedIndex;
            if (idx < 0 || idx >= _basket.Count) return;
            _basket.RemoveAt(idx);
            BindBasketView();
            UpdateWorkflowButtonStates();
        }

        private void OnClearBasketClick(object sender, RoutedEventArgs e)
        {
            if (_basket.Count == 0) return;
            if (MessageBox.Show(this, "Xóa sạch tất cả lượt trong Giỏ Tổng Hợp?", "Hưng Trí BKL", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            {
                _basket.Clear();
                BindBasketView();
                UpdateWorkflowButtonStates();
            }
        }

        private void OnExportExcelSmartClick(object sender, RoutedEventArgs e)
        {
            bool useBasket = _isBasketMode;
            List<TakeoffSummaryRow> rows = useBasket ? BuildMergedBasketSummary() : (_lastResult != null ? _lastResult.Summary : new List<TakeoffSummaryRow>());
            List<TakeoffItem> items = new List<TakeoffItem>();
            if (useBasket) { foreach (BasketEntry be in _basket) items.AddRange(be.Items); }
            else if (_lastResult != null) items = _lastResult.Items;

            if (rows.Count == 0) return;

            string docName = (_lastResult != null && !string.IsNullOrEmpty(_lastResult.DrawingName)) ? _lastResult.DrawingName : "BanVe_DuThau";
            string scope = useBasket ? "TongHop_DaHe_MEP" : (_lastConfig.SystemLabel + "_" + _lastConfig.MaterialName);

            SaveFileDialog sfd = new SaveFileDialog();
            sfd.Title = "Xuất file Excel Bóc Khối Lượng Dự Thầu — HƯNG TRÍ";
            sfd.Filter = "Excel Workbook (*.xlsx)|*.xlsx";
            sfd.FileName = string.Format("HungTri_BKL_{0}_{1:yyyyMMdd_HHmm}.xlsx", Path.GetFileNameWithoutExtension(docName), DateTime.Now);
            if (sfd.ShowDialog(this) != true) return;

            try
            {
                SimpleXlsxWriter.ExportTakeoffToXlsx(sfd.FileName, docName, rows, items, ParseNum(_txtWaste.Text, 0.0), scope);
                SetStatus("Đã xuất Excel thành công: " + sfd.FileName);
                if (MessageBox.Show(this, "Đã xuất Excel thành công!\n" + sfd.FileName + "\n\nMở file ngay?", "Hưng Trí — Export Excel", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                {
                    System.Diagnostics.Process.Start(sfd.FileName);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Lỗi xuất Excel: " + ex.Message, "Hưng Trí BKL", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OnExportCadTableSmartClick(object sender, RoutedEventArgs e)
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            bool useBasket = _isBasketMode;
            List<TakeoffSummaryRow> rows = useBasket ? BuildMergedBasketSummary() : (_lastResult != null ? _lastResult.Summary : new List<TakeoffSummaryRow>());
            if (rows.Count == 0) return;

            bool ok = false;
            try
            {
                WpfNativeEffects.SetGhostMode(this, true);
                string suffix = useBasket ? "TỔNG HỢP ĐA HỆ MEP" : (_lastConfig.SystemLabel + " - " + _lastConfig.MaterialName);
                ok = CadActionsService.InsertBoqTableOnCad(doc, rows, ParseNum(_txtWaste.Text, 0.0), _lastConfig.UnitScaleToMeter, suffix);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Lỗi tạo Bảng CAD: " + ex.Message, "Hưng Trí BKL");
            }
            finally
            {
                WpfNativeEffects.SetGhostMode(this, false);
            }
            if (ok) SetStatus("Đã tạo Bảng Bóc Khối Lượng trên AutoCAD.");
        }

        private void OnConvertHtsClick(object sender, RoutedEventArgs e)
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null || _lastResult == null || _lastResult.Items.Count == 0) return;

            _lastConfig = BuildCurrentConfig();
            string warnMsg = _lastResult.WarningCount > 0
                ? string.Format("\n(Lưu ý: Còn {0} cảnh báo QA — bạn có thể Cancel để sửa trước nếu muốn.)", _lastResult.WarningCount)
                : "";

            if (MessageBox.Show(this,
                string.Format("Chuyển {0} đối tượng sang định dạng chuẩn HTS/VCS trên Layer '{1}'?\nNét vẽ gốc được giữ nguyên an toàn; Layer gốc sẽ {2}.{3}",
                    _lastResult.Items.Count,
                    _lastConfig.TargetLayer,
                    _lastConfig.TurnOffSourceLayers ? "tự động Tắt (Off)" : "giữ nguyên",
                    warnMsg),
                "Hưng Trí — Chuyển chuẩn HTS/VCS",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Question) != MessageBoxResult.OK)
            {
                return;
            }

            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                ConversionReport rep = HtsVcsConverter.ConvertToHtsVcsFormat(doc, _lastResult.Items, _lastConfig);
                RefreshActiveDocument();
                SetStatus(rep.SummaryMessage);
                MessageBox.Show(this, rep.SummaryMessage + "\n\nBạn có thể dùng VCS của Htools quét ngay trên layer '" + rep.TargetLayer + "'!",
                    "Hưng Trí — Hoàn tất chuyển HTS/VCS", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Lỗi chuyển đổi HTS/VCS: " + ex.Message, "Hưng Trí BKL", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        }

        // =========================================================================
        // UI FACTORIES & HELPERS
        // =========================================================================
        private Border CreateSurfaceCard()
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(8);
            b.BorderThickness = new Thickness(1);
            b.SetResourceReference(Border.BackgroundProperty, "BrushSurface");
            b.SetResourceReference(Border.BorderBrushProperty, "BrushBorder");
            return b;
        }

        private Border BuildCardHeader(string uppercaseTitle, UIElement rightBadge)
        {
            Border hdr = new Border();
            hdr.Padding = new Thickness(12, 8, 12, 8);
            hdr.BorderThickness = new Thickness(0, 0, 0, 1);
            hdr.SetResourceReference(Border.BorderBrushProperty, "BrushBorder");

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock t = CreateSectionLabel(uppercaseTitle);
            t.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(t, 0);
            g.Children.Add(t);

            if (rightBadge != null)
            {
                Grid.SetColumn(rightBadge, 1);
                g.Children.Add(rightBadge);
            }

            hdr.Child = g;
            return hdr;
        }

        private TextBlock CreateSectionLabel(string text)
        {
            TextBlock tb = new TextBlock();
            tb.Text = text;
            tb.FontSize = 11;
            tb.FontWeight = FontWeights.SemiBold;
            tb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextMuted");
            return tb;
        }

        private TextBlock CreateStepChevron()
        {
            TextBlock tb = new TextBlock();
            tb.Text = "›";
            tb.FontSize = 15;
            tb.FontWeight = FontWeights.Bold;
            tb.VerticalAlignment = VerticalAlignment.Center;
            tb.Margin = new Thickness(2, 0, 8, 4);
            tb.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextDisabled");
            return tb;
        }

        private static DataGridTextColumn CreateGridCol(string header, string bindingProp, double starWeight, bool isReadOnly)
        {
            DataGridTextColumn col = new DataGridTextColumn();
            col.Header = header;
            col.Binding = new Binding(bindingProp);
            col.Width = new DataGridLength(starWeight, DataGridLengthUnitType.Star);
            col.IsReadOnly = isReadOnly;
            return col;
        }

        private static double ParseNum(string s, double fallback)
        {
            double v;
            if (!string.IsNullOrWhiteSpace(s) &&
                double.TryParse(s.Trim().Replace(",", "."), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out v))
            {
                return v;
            }
            return fallback;
        }

        private static ImageSource LoadEmbeddedLogo()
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
                            if (s != null)
                            {
                                BitmapImage bi = new BitmapImage();
                                bi.BeginInit();
                                bi.CacheOption = BitmapCacheOption.OnLoad;
                                bi.StreamSource = s;
                                bi.EndInit();
                                bi.Freeze();
                                return bi;
                            }
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        private void SetStatus(string msg)
        {
            _lblStatus.Text = msg;
            _lblStatus.ToolTip = msg;
        }
    }
}
