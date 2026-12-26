using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using HungTri.BklAddin.Core;

namespace HungTri.BklAddin.UI
{
    /// <summary>
    /// Modern Linear/Fluent WPF Layer Picker Dialog with 180ms debounced search and virtualized ListBox.
    /// </summary>
    public class WpfLayerPickerDialog : Window
    {
        private TextBox _txtSearch;
        private CheckBox _chkShowAll;
        private ListBox _lstLayers;
        private TextBlock _lblCount;
        private List<string> _allLayers;
        private HashSet<string> _selected;
        private MepSystemType _currentSystem;
        private SourceToolMode _currentToolMode;
        private DispatcherTimer _searchDebounce;

        public List<string> SelectedLayers
        {
            get { return new List<string>(_selected); }
        }

        public WpfLayerPickerDialog(List<string> allLayers, HashSet<string> preselected, bool isDark, MepSystemType currentSystem = MepSystemType.Custom, SourceToolMode toolMode = SourceToolMode.NttTools)
        {
            _allLayers = allLayers ?? new List<string>();
            _selected = new HashSet<string>(preselected ?? new HashSet<string>(), StringComparer.OrdinalIgnoreCase);
            _currentSystem = currentSystem;
            _currentToolMode = toolMode;

            this.Resources.MergedDictionaries.Add(WpfThemeManager.BuildThemeResources(isDark));
            this.Title = "HƯNG TRÍ — Chọn Layer nguồn";
            this.Width = 460;
            this.Height = 540;
            this.MinWidth = 380;
            this.MinHeight = 400;
            this.WindowStyle = WindowStyle.None;
            this.AllowsTransparency = false;
            this.ResizeMode = ResizeMode.CanResize;
            this.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            this.SetResourceReference(BackgroundProperty, "BrushBase");
            this.FontFamily = new FontFamily("Segoe UI");

            WindowChrome wc = new WindowChrome();
            wc.CaptionHeight = 40;
            wc.ResizeBorderThickness = new Thickness(5);
            wc.GlassFrameThickness = new Thickness(0);
            wc.CornerRadius = new CornerRadius(0);
            WindowChrome.SetWindowChrome(this, wc);

            this.SourceInitialized += delegate { WpfNativeEffects.ApplyDwmRoundedCorners(this, true); };

            _searchDebounce = new DispatcherTimer();
            _searchDebounce.Interval = TimeSpan.FromMilliseconds(180);
            _searchDebounce.Tick += delegate
            {
                _searchDebounce.Stop();
                PopulateList();
            };

            BuildLayout();
            PopulateList();
        }

        private void BuildLayout()
        {
            Border rootBorder = new Border();
            rootBorder.BorderThickness = new Thickness(1);
            rootBorder.SetResourceReference(Border.BorderBrushProperty, "BrushBorder");

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(42) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });

            // Header
            Grid hdr = new Grid();
            hdr.Margin = new Thickness(16, 0, 8, 0);
            TextBlock title = new TextBlock();
            title.Text = _currentSystem == MepSystemType.Custom
                ? "Chọn Layer bản vẽ dự thầu"
                : string.Format("Chọn Layer hệ {0} (chỉ hiện đúng hệ)", SystemPresets.GetSystemCode(_currentSystem));
            title.FontSize = 14;
            title.FontWeight = FontWeights.SemiBold;
            title.VerticalAlignment = VerticalAlignment.Center;
            title.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
            hdr.Children.Add(title);

            Button btnX = new Button();
            btnX.Style = (Style)this.FindResource("BtnWinClose");
            btnX.HorizontalAlignment = HorizontalAlignment.Right;
            btnX.Content = SvgIcons.CreateIcon(SvgIcons.WinClose, 13, (Brush)this.FindResource("BrushTextMuted"), 1.8);
            WindowChrome.SetIsHitTestVisibleInChrome(btnX, true);
            btnX.Click += delegate { this.DialogResult = false; this.Close(); };
            hdr.Children.Add(btnX);
            Grid.SetRow(hdr, 0);
            root.Children.Add(hdr);

            // Search bar + Show All toggle + count
            Grid searchBar = new Grid();
            searchBar.Margin = new Thickness(16, 4, 16, 10);
            searchBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            searchBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            searchBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _txtSearch = new TextBox();
            _txtSearch.Height = 32;
            _txtSearch.ToolTip = "Nhập tên Layer để lọc nhanh...";
            _txtSearch.TextChanged += delegate
            {
                _searchDebounce.Stop();
                _searchDebounce.Start();
            };
            Grid.SetColumn(_txtSearch, 0);
            searchBar.Children.Add(_txtSearch);

            _chkShowAll = new CheckBox();
            _chkShowAll.Content = "Hiện tất cả";
            _chkShowAll.IsChecked = (_currentSystem == MepSystemType.Custom);
            _chkShowAll.VerticalAlignment = VerticalAlignment.Center;
            _chkShowAll.Margin = new Thickness(10, 0, 0, 0);
            _chkShowAll.FontSize = 11.5;
            _chkShowAll.ToolTip = "Bật để xem cả các Layer hệ khác hoặc Layer không theo chuẩn tên";
            _chkShowAll.Checked += delegate { PopulateList(); };
            _chkShowAll.Unchecked += delegate { PopulateList(); };
            Grid.SetColumn(_chkShowAll, 1);
            searchBar.Children.Add(_chkShowAll);

            _lblCount = new TextBlock();
            _lblCount.FontSize = 12;
            _lblCount.FontWeight = FontWeights.SemiBold;
            _lblCount.VerticalAlignment = VerticalAlignment.Center;
            _lblCount.Margin = new Thickness(10, 0, 0, 0);
            _lblCount.SetResourceReference(TextBlock.ForegroundProperty, "BrushAccent");
            Grid.SetColumn(_lblCount, 2);
            searchBar.Children.Add(_lblCount);

            Grid.SetRow(searchBar, 1);
            root.Children.Add(searchBar);

            // Virtualized Layer List Card
            Border listCard = new Border();
            listCard.Margin = new Thickness(16, 0, 16, 12);
            listCard.CornerRadius = new CornerRadius(8);
            listCard.BorderThickness = new Thickness(1);
            listCard.SetResourceReference(Border.BackgroundProperty, "BrushSurface");
            listCard.SetResourceReference(Border.BorderBrushProperty, "BrushBorder");
            listCard.Padding = new Thickness(4);

            _lstLayers = new ListBox();
            _lstLayers.Background = Brushes.Transparent;
            _lstLayers.BorderThickness = new Thickness(0);
            VirtualizingStackPanel.SetIsVirtualizing(_lstLayers, true);
            VirtualizingStackPanel.SetVirtualizationMode(_lstLayers, VirtualizationMode.Recycling);
            ScrollViewer.SetCanContentScroll(_lstLayers, true);
            listCard.Child = _lstLayers;

            Grid.SetRow(listCard, 2);
            root.Children.Add(listCard);

            // Footer Bar
            Border foot = new Border();
            foot.BorderThickness = new Thickness(0, 1, 0, 0);
            foot.SetResourceReference(Border.BorderBrushProperty, "BrushBorder");
            foot.SetResourceReference(Border.BackgroundProperty, "BrushSurface");
            foot.Padding = new Thickness(16, 0, 16, 0);

            Grid fg = new Grid();
            StackPanel leftBtns = new StackPanel();
            leftBtns.Orientation = Orientation.Horizontal;
            leftBtns.HorizontalAlignment = HorizontalAlignment.Left;

            Button btnSelectAll = new Button();
            btnSelectAll.Content = "Chọn tất cả";
            btnSelectAll.Style = (Style)this.FindResource("BtnSecondary");
            btnSelectAll.Margin = new Thickness(0, 0, 8, 0);
            btnSelectAll.ToolTip = "Chọn toàn bộ các Layer đang hiển thị trong danh sách";
            btnSelectAll.Click += delegate
            {
                foreach (object obj in _lstLayers.Items)
                {
                    CheckBox cb = obj as CheckBox;
                    if (cb != null && cb.Content is string)
                    {
                        _selected.Add((string)cb.Content);
                    }
                }
                PopulateList();
            };
            leftBtns.Children.Add(btnSelectAll);

            Button btnClear = new Button();
            btnClear.Content = "Bỏ chọn hết";
            btnClear.Style = (Style)this.FindResource("BtnSecondary");
            btnClear.Click += delegate
            {
                _selected.Clear();
                PopulateList();
            };
            leftBtns.Children.Add(btnClear);
            fg.Children.Add(leftBtns);

            StackPanel rightBtns = new StackPanel();
            rightBtns.Orientation = Orientation.Horizontal;
            rightBtns.HorizontalAlignment = HorizontalAlignment.Right;

            Button btnCancel = new Button();
            btnCancel.Content = "Hủy";
            btnCancel.Style = (Style)this.FindResource("BtnSecondary");
            btnCancel.Margin = new Thickness(0, 0, 8, 0);
            btnCancel.Click += delegate { this.DialogResult = false; this.Close(); };
            rightBtns.Children.Add(btnCancel);

            Button btnOk = new Button();
            btnOk.Content = "Xác nhận chọn";
            btnOk.Style = (Style)this.FindResource("BtnPrimary");
            btnOk.Click += delegate { this.DialogResult = true; this.Close(); };
            rightBtns.Children.Add(btnOk);

            fg.Children.Add(rightBtns);
            foot.Child = fg;

            Grid.SetRow(foot, 3);
            root.Children.Add(foot);

            rootBorder.Child = root;
            this.Content = rootBorder;
        }

        private void PopulateList()
        {
            string q = (_txtSearch.Text ?? "").Trim();
            bool showAll = _chkShowAll != null && _chkShowAll.IsChecked == true;
            _lstLayers.Items.Clear();

            // Check if drawing has any strict-matching layers for current system
            bool hasStrictMatches = false;
            if (!showAll && _currentSystem != MepSystemType.Custom)
            {
                foreach (string ln in _allLayers)
                {
                    if (SystemPresets.IsLayerAllowedForSystem(ln, _currentSystem, true))
                    {
                        hasStrictMatches = true;
                        break;
                    }
                }
            }

            foreach (string layerName in _allLayers)
            {
                if (!showAll)
                {
                    if (!SystemPresets.IsLayerAllowedForToolMode(layerName, _currentToolMode) && !_selected.Contains(layerName))
                    {
                        continue;
                    }
                    if (_currentSystem != MepSystemType.Custom &&
                        !SystemPresets.IsLayerAllowedForSystem(layerName, _currentSystem, hasStrictMatches) &&
                        !_selected.Contains(layerName))
                    {
                        continue;
                    }
                }

                if (!string.IsNullOrEmpty(q) && layerName.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                string captured = layerName;
                CheckBox cb = new CheckBox();
                cb.Content = captured;
                cb.IsChecked = _selected.Contains(captured);
                cb.Margin = new Thickness(6, 5, 6, 5);
                cb.Checked += delegate { _selected.Add(captured); UpdateCount(); };
                cb.Unchecked += delegate { _selected.Remove(captured); UpdateCount(); };
                _lstLayers.Items.Add(cb);
            }
            UpdateCount();
        }

        private void UpdateCount()
        {
            _lblCount.Text = string.Format("Chọn: {0} / {1}", _selected.Count, _lstLayers.Items.Count);
        }
    }
}
