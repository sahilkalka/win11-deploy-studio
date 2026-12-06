using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Win11DeployStudio.Models;
using Win11DeployStudio.Services;
using Win11DeployStudio.UI;

namespace Win11DeployStudio
{
    public class MainWindow : Window
    {
        private readonly IsoBuilderService _isoService = new IsoBuilderService();
        private readonly UsbFlasherService _usbService = new UsbFlasherService();
        private readonly DeployLogger _logger;
        private readonly string _appDir;
        private readonly string _settingsPath;

        private CancellationTokenSource _cts;
        private bool _isDarkTheme = true;
        private bool _isBusy = false;
        private string _lastSha256 = "";
        private string _lastFlashedDrive = "";
        private string _activeDebloatCategory = "All";
        private bool _logExpanded = false;
        private bool _autoBuildOnLoad = false;
        private bool _exitOnComplete = false;

        private readonly ObservableCollection<DebloatItem> _debloatItems = new ObservableCollection<DebloatItem>();
        private readonly ObservableCollection<StagedAppItem> _stagedApps = new ObservableCollection<StagedAppItem>();
        private readonly ObservableCollection<EditionInfo> _editions = new ObservableCollection<EditionInfo>();
        private readonly ObservableCollection<UsbDiskInfo> _usbDisks = new ObservableCollection<UsbDiskInfo>();
        private readonly ObservableCollection<string> _recentIsos = new ObservableCollection<string>();
        private ICollectionView _debloatView;

        // Navigation & Layout
        private Grid _rootGrid;
        private RowDefinition _logRowDef;
        private Button _navBtnIso;
        private Button _navBtnUsb;
        private FrameworkElement _isoView;
        private FrameworkElement _usbView;
        private ScrollViewer _isoScroll;
        private ScrollViewer _usbScroll;
        private readonly List<Expander> _isoExpanders = new List<Expander>();
        private StackPanel _expControlsPanel;
        private int _activeTab = 0;

        // Header controls
        private Border _adkPill;
        private TextBlock _lblAdkStatus;
        private Button _btnInstallAdk;
        private Button _btnTheme;
        private ImageSource _appIconSource;
        private Button _btnBuildIso;
        private Button _btnValidateIso;
        private Button _btnCopySha;

        // Tab 1 controls
        private ComboBox _cmbSourceIso;
        private ComboBox _cmbEdition;
        private CheckBox _chkSingleEdition;
        private TextBox _txtOutputIso;
        private TextBox _txtDriverSource;
        private CheckBox _chkInjectInstall;
        private CheckBox _chkInjectBoot;
        private CheckBox _chkExcludeOldCodec;
        private CheckBox _chkProvisionUwp;
        private CheckBox _chkStageOemApps;
        private TextBox _txtAppFolder;
        private DataGrid _gridApps;
        private ComboBox _cmbOfficeProduct;
        private ComboBox _cmbOfficeChannel;
        private ComboBox _cmbOfficeLang;
        private CheckBox _chkRemoveEdge;
        private CheckBox _chkChromeDefault;
        private CheckBox _chkOemPostOobe;
        private TextBox _txtDebloatSearch;
        private ItemsControl _debloatListControl;
        private TextBlock _lblDebloatCount;
        private CheckBox _chkCustomDownloads;
        private TextBox _txtDownloadsPath;
        private CheckBox _chkShowExtHidden;
        private CheckBox _chkEndTask;
        private CheckBox _chkDarkModeWin;
        private CheckBox _chkSuppressBloat;
        private CheckBox _chkBypassMsa;
        private CheckBox _chkBypassTpm;
        private CheckBox _chkDisableBitLocker;
        private CheckBox _chkCleanupWork;
        private TextBlock _lblValidationSummary;

        // Tab 2 controls
        private DataGrid _gridUsbDisks;
        private TextBox _txtUsbIso;
        private RadioButton _radSecureBoot;
        private RadioButton _radNonSecureBoot;
        private CheckBox _chkUsbSingleFat32;
        private CheckBox _chkFormatUsb;
        private TextBlock _lblUsbFormatReason;
        private TextBox _txtUsbLabel;
        private TextBox _txtSplitSizeMB;
        private CheckBox _chkUsbPatchNro;
        private CheckBox _chkUsbPatchTpm;
        private Button _btnFlashUsb;
        private Button _btnEjectUsb;

        // Bottom Logger & Progress
        private TextBlock _lblStepStatus;
        private ProgressBar _progressBar;
        private Button _btnCancel;
        private Button _btnExpandLog;
        private TextBox _txtLog;
        private CheckBox _chkAutoScroll;
        private readonly ConcurrentQueue<string> _logQueue = new ConcurrentQueue<string>();
        private int _logFlushScheduled = 0;
        private ProgressState _pendingProgress;
        private int _progressScheduled = 0;
        private double _lastAnimatedPct = -1;

        public MainWindow() : this(false, false) { }
        public MainWindow(bool autoBuildOnLoad) : this(autoBuildOnLoad, false) { }

        public MainWindow(bool autoBuildOnLoad, bool exitOnComplete)
        {
            _autoBuildOnLoad = autoBuildOnLoad;
            _exitOnComplete = exitOnComplete;
            _appDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            _settingsPath = Path.Combine(_appDir, "Win11DeployStudio.settings.json");
            _logger = new DeployLogger(AppendLogUi);

            Title = "Win11 Deploy Studio — Portable ISO & Secure Boot USB Builder";
            Width = 1280;
            Height = 880;
            MinWidth = 940;
            MinHeight = 700;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI");
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            LoadEmbeddedIcon();

            ThemeManager.ApplyTheme(Resources, _isDarkTheme);
            ThemeManager.InstallModernStyles(Resources);
            if (Application.Current != null)
            {
                ThemeManager.ApplyTheme(Application.Current.Resources, _isDarkTheme);
                ThemeManager.InstallModernStyles(Application.Current.Resources);
            }
            SetResourceReference(BackgroundProperty, "BgBrush");
            SetResourceReference(ForegroundProperty, "FgBrush");

            BuildUi();

            SourceInitialized += delegate
            {
                ThemeManager.ApplyWindowTitleBarTheme(this, _isDarkTheme);
            };
            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;
        }

        private void LoadEmbeddedIcon()
        {
            try
            {
                string exePath = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                {
                    using (Icon ico = System.Drawing.Icon.ExtractAssociatedIcon(exePath))
                    {
                        if (ico != null)
                        {
                            BitmapSource bmp = Imaging.CreateBitmapSourceFromHIcon(
                                ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                            bmp.Freeze();
                            _appIconSource = bmp;
                            Icon = bmp;
                        }
                    }
                }
            }
            catch { }
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            LoadSettingsOrDefaults();
            AutoDetectWorkspaceArtifacts();
            RefreshAdkBadge();
            UpdateDebloatCounter();
            _logger.Log("Win11 Deploy Studio ready (Single standalone exe). Admin: " + IsAdmin());
            await RefreshUsbDisksAsync();
            if (_autoBuildOnLoad)
            {
                _logger.Log("[INFO] --auto-build requested; starting ISO build automatically...");
                bool ok = await BuildIsoClickAsync();
                if (_exitOnComplete)
                {
                    Application.Current.Shutdown(ok ? 0 : 1);
                }
            }
        }

        private void MainWindow_Closing(object sender, CancelEventArgs e)
        {
            if (_isBusy)
            {
                var r = MessageBox.Show("A task is currently running. Cancel it and exit?", "Task Running",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (r == MessageBoxResult.No)
                {
                    e.Cancel = true;
                    return;
                }
                if (_cts != null) { _cts.Cancel(); }
            }
            SaveSettings();
        }

        private static bool IsAdmin()
        {
            var id = WindowsIdentity.GetCurrent();
            var pr = new WindowsPrincipal(id);
            return pr.IsInRole(WindowsBuiltInRole.Administrator);
        }

        private void BuildUi()
        {
            _rootGrid = new Grid();
            _rootGrid.Margin = new Thickness(16, 12, 16, 14);
            _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 250 });
            _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _logRowDef = new RowDefinition { Height = new GridLength(200), MinHeight = 130 };
            _rootGrid.RowDefinitions.Add(_logRowDef);

            // Row 0: Header with Actions & Theme Icon
            var header = BuildHeader();
            Grid.SetRow(header, 0);
            _rootGrid.Children.Add(header);

            // Row 1: Nav Bar + Expand/Collapse All + Validation Summary Pill
            var navBar = BuildNavBar();
            Grid.SetRow(navBar, 1);
            _rootGrid.Children.Add(navBar);

            // Row 2: Active Tab Views
            var viewHost = new Grid { ClipToBounds = true };
            _isoView = BuildIsoTab();
            _usbView = BuildUsbTab();
            _usbView.Visibility = Visibility.Collapsed;
            viewHost.Children.Add(_isoView);
            viewHost.Children.Add(_usbView);
            Grid.SetRow(viewHost, 2);
            _rootGrid.Children.Add(viewHost);

            // Row 3: Resizable GridSplitter
            var splitter = new GridSplitter
            {
                Height = 6,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(40, 4, 40, 4),
                Cursor = System.Windows.Input.Cursors.SizeNS,
                Background = System.Windows.Media.Brushes.Transparent
            };
            var spGrip = new Border
            {
                Height = 3,
                Width = 64,
                CornerRadius = new CornerRadius(2),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            spGrip.SetResourceReference(BackgroundProperty, "BorderBrushTheme");
            Grid.SetRow(splitter, 3);
            Grid.SetRow(spGrip, 3);
            _rootGrid.Children.Add(splitter);
            _rootGrid.Children.Add(spGrip);

            // Row 4: Logger & Progress Drawer
            var bottom = BuildLoggerPanel();
            Grid.SetRow(bottom, 4);
            _rootGrid.Children.Add(bottom);

            Content = _rootGrid;
            UpdateNavPills();
            RefreshAdkBadge();
        }

        private UIElement BuildHeader()
        {
            var border = MakeCard();
            border.Padding = new Thickness(14, 10, 14, 10);
            border.Margin = new Thickness(0, 0, 0, 10);

            var hdrGrid = new Grid();
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Center };
            if (_appIconSource != null)
            {
                var img = new System.Windows.Controls.Image
                {
                    Source = _appIconSource,
                    Width = 34,
                    Height = 34,
                    Margin = new Thickness(0, 0, 12, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                DockPanel.SetDock(img, Dock.Left);
                left.Children.Add(img);
            }

            var leftWrap = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            titleStack.Children.Add(new TextBlock
            {
                Text = "Win11 Deploy Studio",
                FontSize = 18,
                FontWeight = FontWeights.Bold
            });
            var subTitle = new TextBlock
            {
                Text = "Standalone ISO Customizer & Secure Boot USB Studio",
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            subTitle.SetResourceReference(ForegroundProperty, "MutedBrush");
            titleStack.Children.Add(subTitle);
            leftWrap.Children.Add(titleStack);

            var badgeRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 0, 2) };
            var adminPill = MakePillBadge(IsAdmin() ? "Admin" : "Standard", IsAdmin() ? "AccentSoftBrush" : "SurfaceBrush", IsAdmin() ? "AccentHoverBrush" : "WarnBrush");
            adminPill.Margin = new Thickness(0, 0, 6, 0);
            badgeRow.Children.Add(adminPill);

            _lblAdkStatus = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.SemiBold };
            _adkPill = new Border
            {
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(10, 4, 10, 4),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
                Child = _lblAdkStatus
            };
            _adkPill.SetResourceReference(BackgroundProperty, "SurfaceBrush");
            badgeRow.Children.Add(_adkPill);

            _btnInstallAdk = MakeButton("Install ADK", false);
            _btnInstallAdk.Height = 28;
            _btnInstallAdk.Padding = new Thickness(10, 2, 10, 2);
            _btnInstallAdk.Click += async delegate { await InstallAdkClickAsync(); };
            badgeRow.Children.Add(_btnInstallAdk);

            leftWrap.Children.Add(badgeRow);
            left.Children.Add(leftWrap);

            Grid.SetColumn(left, 0);
            hdrGrid.Children.Add(left);

            // Header Action Buttons (2 per active task) + Icon Theme Toggle
            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };

            _btnBuildIso = MakeButton("Build & Validate ISO", true);
            _btnBuildIso.Padding = new Thickness(14, 4, 14, 4);
            _btnBuildIso.Click += async delegate { await BuildIsoClickAsync(); };

            _btnValidateIso = MakeButton("Validate ISO", false);
            _btnValidateIso.Margin = new Thickness(8, 0, 0, 0);
            _btnValidateIso.Click += async delegate { await ValidateIsoClickAsync(); };

            _btnFlashUsb = MakeButton("Flash Bootable USB", true);
            _btnFlashUsb.Padding = new Thickness(14, 4, 14, 4);
            _btnFlashUsb.Click += async delegate { await FlashUsbClickAsync(); };

            _btnEjectUsb = MakeButton("Safe Eject USB", false);
            _btnEjectUsb.Margin = new Thickness(8, 0, 0, 0);
            _btnEjectUsb.Click += async delegate { await EjectUsbClickAsync(); };

            _btnTheme = new Button
            {
                Width = 34,
                Height = 34,
                Padding = new Thickness(0),
                Margin = new Thickness(10, 0, 0, 0)
            };
            UpdateThemeIcon();
            _btnTheme.Click += delegate
            {
                _isDarkTheme = !_isDarkTheme;
                ThemeManager.ApplyTheme(Resources, _isDarkTheme);
                if (Application.Current != null) { ThemeManager.ApplyTheme(Application.Current.Resources, _isDarkTheme); }
                ThemeManager.ApplyWindowTitleBarTheme(this, _isDarkTheme);
                UpdateThemeIcon();
                SaveSettings();
            };

            right.Children.Add(_btnBuildIso);
            right.Children.Add(_btnValidateIso);
            right.Children.Add(_btnFlashUsb);
            right.Children.Add(_btnEjectUsb);
            right.Children.Add(_btnTheme);
            Grid.SetColumn(right, 1);
            hdrGrid.Children.Add(right);

            UpdateHeaderActions();
            border.Child = hdrGrid;
            return border;
        }

        private void UpdateHeaderActions()
        {
            Visibility isoVis = _activeTab == 0 ? Visibility.Visible : Visibility.Collapsed;
            Visibility usbVis = _activeTab == 1 ? Visibility.Visible : Visibility.Collapsed;
            if (_btnBuildIso != null) { _btnBuildIso.Visibility = isoVis; }
            if (_btnValidateIso != null) { _btnValidateIso.Visibility = isoVis; }
            if (_btnFlashUsb != null) { _btnFlashUsb.Visibility = usbVis; }
            if (_btnEjectUsb != null) { _btnEjectUsb.Visibility = usbVis; }
        }

        private void UpdateThemeIcon()
        {
            if (_btnTheme == null) { return; }
            if (_isDarkTheme)
            {
                // Sun vector icon (click to switch to Light Mode)
                string sunXaml =
                    "<Viewbox xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Width=\"16\" Height=\"16\">" +
                    "  <Canvas Width=\"24\" Height=\"24\">" +
                    "    <Ellipse Canvas.Left=\"7\" Canvas.Top=\"7\" Width=\"10\" Height=\"10\" Stroke=\"{DynamicResource FgBrush}\" StrokeThickness=\"2\"/>" +
                    "    <Path Data=\"M12,2 V4.5 M12,19.5 V22 M2,12 H4.5 M19.5,12 H22 M4.9,4.9 L6.7,6.7 M17.3,17.3 L19.1,19.1 M4.9,19.1 L6.7,17.3 M17.3,6.7 L19.1,4.9\" " +
                    "          Stroke=\"{DynamicResource FgBrush}\" StrokeThickness=\"2\" StrokeStartLineCap=\"Round\" StrokeEndLineCap=\"Round\"/>" +
                    "  </Canvas>" +
                    "</Viewbox>";
                _btnTheme.Content = XamlReader.Parse(sunXaml);
                _btnTheme.ToolTip = "Switch to Light Mode";
            }
            else
            {
                // Moon vector icon (click to switch to Dark Mode)
                string moonXaml =
                    "<Viewbox xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Width=\"15\" Height=\"15\">" +
                    "  <Path Data=\"M 13.5,2.5 A 8,8 0 1,0 21.5,14.5 A 6.5,6.5 0 1,1 13.5,2.5 Z\" " +
                    "        Fill=\"{DynamicResource FgBrush}\" Width=\"24\" Height=\"24\" Stretch=\"Uniform\"/>" +
                    "</Viewbox>";
                _btnTheme.Content = XamlReader.Parse(moonXaml);
                _btnTheme.ToolTip = "Switch to Dark Mode";
            }
        }

        private UIElement BuildNavBar()
        {
            var navGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            navGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            navGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            navGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var container = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4)
            };
            container.SetResourceReference(BackgroundProperty, "CardBrush");
            container.SetResourceReference(BorderBrushProperty, "BorderBrushTheme");

            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            _navBtnIso = MakeButton("  1. ISO Builder & Debloater  ", false);
            _navBtnIso.BorderThickness = new Thickness(0);
            _navBtnIso.Click += delegate { SwitchTab(0); };

            _navBtnUsb = MakeButton("  2. Bootable USB Flasher  ", false);
            _navBtnUsb.Margin = new Thickness(4, 0, 0, 0);
            _navBtnUsb.BorderThickness = new Thickness(0);
            _navBtnUsb.Click += delegate { SwitchTab(1); };

            sp.Children.Add(_navBtnIso);
            sp.Children.Add(_navBtnUsb);
            container.Child = sp;
            Grid.SetColumn(container, 0);
            navGrid.Children.Add(container);

            // Validation Summary Pill in middle
            var valPill = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 6, 12, 6),
                Margin = new Thickness(12, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            valPill.SetResourceReference(BackgroundProperty, "CardBrush");
            valPill.SetResourceReference(BorderBrushProperty, "BorderBrushTheme");
            _lblValidationSummary = new TextBlock
            {
                Text = "Ready — click Build & Validate ISO or Validate ISO",
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            _lblValidationSummary.SetResourceReference(ForegroundProperty, "MutedBrush");
            valPill.Child = _lblValidationSummary;
            Grid.SetColumn(valPill, 1);
            navGrid.Children.Add(valPill);

            // Expand All / Collapse All for Tab 1 sections
            _expControlsPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var btnExpAll = MakeButton("Expand All", false);
            btnExpAll.Height = 30;
            btnExpAll.Padding = new Thickness(10, 2, 10, 2);
            btnExpAll.Click += delegate { foreach (var ex in _isoExpanders) { ex.IsExpanded = true; } };

            var btnColAll = MakeButton("Collapse All", false);
            btnColAll.Height = 30;
            btnColAll.Padding = new Thickness(10, 2, 10, 2);
            btnColAll.Margin = new Thickness(6, 0, 0, 0);
            btnColAll.Click += delegate { foreach (var ex in _isoExpanders) { ex.IsExpanded = false; } };

            _expControlsPanel.Children.Add(btnExpAll);
            _expControlsPanel.Children.Add(btnColAll);
            Grid.SetColumn(_expControlsPanel, 2);
            navGrid.Children.Add(_expControlsPanel);

            return navGrid;
        }

        private void SwitchTab(int index)
        {
            if (_activeTab == index) { return; }
            _activeTab = index;
            UpdateNavPills();
            UpdateHeaderActions();
            if (_expControlsPanel != null)
            {
                _expControlsPanel.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_lblValidationSummary != null && _lblValidationSummary.Text.StartsWith("Ready —"))
            {
                _lblValidationSummary.Text = index == 0
                    ? "Ready — click Build & Validate ISO or Validate ISO"
                    : "Ready — select USB drive and click Flash Bootable USB";
            }

            FrameworkElement target = index == 0 ? _isoView : _usbView;
            FrameworkElement other = index == 0 ? _usbView : _isoView;
            other.Visibility = Visibility.Collapsed;
            target.Visibility = Visibility.Visible;

            AnimateViewIn(target, index == 0 ? -24 : 24);
        }

        private void UpdateNavPills()
        {
            if (_navBtnIso == null || _navBtnUsb == null) { return; }
            ApplyNavState(_navBtnIso, _activeTab == 0);
            ApplyNavState(_navBtnUsb, _activeTab == 1);
        }

        private void ApplyNavState(Button btn, bool active)
        {
            if (active)
            {
                btn.ClearValue(BackgroundProperty);
                btn.ClearValue(ForegroundProperty);
                btn.Style = (Style)Resources["PrimaryButtonStyle"];
                btn.Height = 34;
            }
            else
            {
                btn.Style = null;
                btn.SetResourceReference(BackgroundProperty, "CardBrush");
                btn.SetResourceReference(ForegroundProperty, "MutedBrush");
                btn.Height = 34;
            }
        }

        private void AnimateViewIn(FrameworkElement element, double fromX)
        {
            var tt = new TranslateTransform(fromX, 0);
            element.RenderTransform = tt;
            element.Opacity = 0;

            var sb = new Storyboard();
            var slide = new DoubleAnimation(fromX, 0, TimeSpan.FromMilliseconds(260));
            slide.EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.25 };
            Storyboard.SetTarget(slide, element);
            Storyboard.SetTargetProperty(slide, new PropertyPath("RenderTransform.(TranslateTransform.X)"));

            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220));
            fade.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            Storyboard.SetTarget(fade, element);
            Storyboard.SetTargetProperty(fade, new PropertyPath("Opacity"));

            sb.Children.Add(slide);
            sb.Children.Add(fade);
            sb.Begin();
        }

        private FrameworkElement BuildIsoTab()
        {
            _isoScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 8, 0) };
            AttachSmoothScroll(_isoScroll, null);

            var stack = new StackPanel { MaxWidth = 1380, HorizontalAlignment = HorizontalAlignment.Stretch };
            _isoExpanders.Clear();

            // Section 1: Source ISO & Edition
            var isoPanel = new StackPanel();
            var row1 = new Grid { Margin = new Thickness(0, 2, 0, 8) };
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(105) });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row1.Children.Add(MakeLabel("Source ISO:", 0));
            _cmbSourceIso = new ComboBox { IsEditable = true, ItemsSource = _recentIsos, Margin = new Thickness(4, 0, 8, 0) };
            Grid.SetColumn(_cmbSourceIso, 1);
            row1.Children.Add(_cmbSourceIso);
            var btnBrowseIso = MakeButton("Browse...", false);
            btnBrowseIso.Click += delegate { BrowseSourceIso(); };
            Grid.SetColumn(btnBrowseIso, 2);
            row1.Children.Add(btnBrowseIso);
            var btnDownloadIso = MakeButton("Download URL...", false);
            btnDownloadIso.Margin = new Thickness(8, 0, 0, 0);
            btnDownloadIso.Click += async delegate { await OpenDownloadIsoDialogAsync(); };
            Grid.SetColumn(btnDownloadIso, 3);
            row1.Children.Add(btnDownloadIso);
            var btnMsPortal = MakeButton("MS Official Site", false);
            btnMsPortal.Margin = new Thickness(8, 0, 0, 0);
            btnMsPortal.Click += delegate { Process.Start("https://www.microsoft.com/software-download/windows11"); };
            Grid.SetColumn(btnMsPortal, 4);
            row1.Children.Add(btnMsPortal);
            isoPanel.Children.Add(row1);

            var row2 = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(105) });
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row2.Children.Add(MakeLabel("Target Edition:", 0));
            _cmbEdition = new ComboBox { ItemsSource = _editions, DisplayMemberPath = "DisplayText", Margin = new Thickness(4, 0, 8, 0) };
            Grid.SetColumn(_cmbEdition, 1);
            row2.Children.Add(_cmbEdition);
            var btnInspectEd = MakeButton("Inspect Editions", false);
            btnInspectEd.Click += async delegate { await InspectSourceEditionsAsync(); };
            Grid.SetColumn(btnInspectEd, 2);
            row2.Children.Add(btnInspectEd);
            _chkSingleEdition = MakeCheck("Export single edition (/Compress:max)", true);
            _chkSingleEdition.Margin = new Thickness(12, 0, 0, 0);
            Grid.SetColumn(_chkSingleEdition, 3);
            row2.Children.Add(_chkSingleEdition);
            isoPanel.Children.Add(row2);

            var row3 = new Grid();
            row3.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(105) });
            row3.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row3.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row3.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row3.Children.Add(MakeLabel("Output ISO:", 0));
            _txtOutputIso = MakeTextBox("");
            _txtOutputIso.Margin = new Thickness(4, 0, 8, 0);
            Grid.SetColumn(_txtOutputIso, 1);
            row3.Children.Add(_txtOutputIso);
            var btnOutIso = MakeButton("Save As...", false);
            btnOutIso.Click += delegate { BrowseOutputIso(); };
            Grid.SetColumn(btnOutIso, 2);
            row3.Children.Add(btnOutIso);
            _btnCopySha = MakeButton("Copy SHA-256", false);
            _btnCopySha.Margin = new Thickness(8, 0, 0, 0);
            _btnCopySha.Click += delegate
            {
                if (!string.IsNullOrEmpty(_lastSha256))
                {
                    Clipboard.SetText(_lastSha256);
                    _logger.Log("[OK] Copied SHA-256 to clipboard: " + _lastSha256);
                }
                else
                {
                    _logger.Log("[INFO] Build or validate an ISO first to copy its SHA-256.");
                }
            };
            Grid.SetColumn(_btnCopySha, 3);
            row3.Children.Add(_btnCopySha);
            isoPanel.Children.Add(row3);

            stack.Children.Add(MakeExpanderSection("1. Source Windows 11 ISO & Target Edition", isoPanel, true));

            // Section 2: Hardware Driver Package
            var drvPanel = new StackPanel();
            var drvRow = new Grid { Margin = new Thickness(0, 2, 0, 8) };
            drvRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(105) });
            drvRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            drvRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            drvRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            drvRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            drvRow.Children.Add(MakeLabel("Driver Source:", 0));
            _txtDriverSource = MakeTextBox("");
            _txtDriverSource.Margin = new Thickness(4, 0, 8, 0);
            Grid.SetColumn(_txtDriverSource, 1);
            drvRow.Children.Add(_txtDriverSource);
            var btnDrvZip = MakeButton("Browse ZIP...", false);
            btnDrvZip.Click += delegate { BrowseDriverZip(); };
            Grid.SetColumn(btnDrvZip, 2);
            drvRow.Children.Add(btnDrvZip);
            var btnDrvDir = MakeButton("Browse Folder...", false);
            btnDrvDir.Margin = new Thickness(8, 0, 0, 0);
            btnDrvDir.Click += delegate { BrowseDriverFolder(); };
            Grid.SetColumn(btnDrvDir, 3);
            drvRow.Children.Add(btnDrvDir);
            var btnDrvClr = MakeButton("Clear", false);
            btnDrvClr.Margin = new Thickness(8, 0, 0, 0);
            btnDrvClr.Click += delegate { _txtDriverSource.Text = ""; };
            Grid.SetColumn(btnDrvClr, 4);
            drvRow.Children.Add(btnDrvClr);
            drvPanel.Children.Add(drvRow);

            var drvWrap = new WrapPanel();
            _chkInjectInstall = MakeCheck("Inject all subsystem drivers into install.wim", true);
            _chkInjectBoot = MakeCheck("Inject boot-critical (BKC / Storage / WIFI / LAN / TF) into boot.wim Index 2", true);
            _chkExcludeOldCodec = MakeCheck("Auto-exclude obsolete uninstall folders (e.g. 1---uninstall*)", true);
            _chkProvisionUwp = MakeCheck("Provision companion Audio/Driver UWP (.appx)", true);
            _chkStageOemApps = MakeCheck("Stage OEM APP\\ utilities from driver package", true);
            foreach (var c in new CheckBox[] { _chkInjectInstall, _chkInjectBoot, _chkExcludeOldCodec, _chkProvisionUwp, _chkStageOemApps })
            {
                drvWrap.Children.Add(c);
            }
            drvPanel.Children.Add(drvWrap);
            stack.Children.Add(MakeExpanderSection("2. Hardware Driver Package (.zip archive or .inf folder)", drvPanel, true));

            // Section 3: Additional Apps & Browser (No internal vertical scroll!)
            var appPanel = new StackPanel();
            var appRow = new Grid { Margin = new Thickness(0, 2, 0, 8) };
            appRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(105) });
            appRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            appRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            appRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            appRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            appRow.Children.Add(MakeLabel("Apps Folder:", 0));
            _txtAppFolder = MakeTextBox("");
            _txtAppFolder.Margin = new Thickness(4, 0, 8, 0);
            Grid.SetColumn(_txtAppFolder, 1);
            appRow.Children.Add(_txtAppFolder);
            var btnAppDir = MakeButton("Locate Folder...", false);
            btnAppDir.Click += delegate { BrowseAppFolder(); };
            Grid.SetColumn(btnAppDir, 2);
            appRow.Children.Add(btnAppDir);
            var btnAddApp = MakeButton("Add Installer...", false);
            btnAddApp.Margin = new Thickness(8, 0, 0, 0);
            btnAddApp.Click += delegate { AddSingleInstaller(); };
            Grid.SetColumn(btnAddApp, 3);
            appRow.Children.Add(btnAddApp);
            var btnRmApp = MakeButton("Remove", false);
            btnRmApp.Margin = new Thickness(8, 0, 0, 0);
            btnRmApp.Click += delegate
            {
                var sel = _gridApps.SelectedItem as StagedAppItem;
                if (sel != null) { _stagedApps.Remove(sel); }
            };
            Grid.SetColumn(btnRmApp, 4);
            appRow.Children.Add(btnRmApp);
            appPanel.Children.Add(appRow);

            _gridApps = new DataGrid
            {
                ItemsSource = _stagedApps,
                AutoGenerateColumns = false,
                CanUserAddRows = false,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                Margin = new Thickness(0, 0, 0, 10)
            };
            StyleGrid(_gridApps);
            var stageCol = new DataGridCheckBoxColumn { Header = "Stage", Binding = new Binding("IsEnabled"), Width = 62 };
            var cellChkStyle = new Style(typeof(CheckBox), (Style)FindResource(typeof(CheckBox)));
            cellChkStyle.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center));
            cellChkStyle.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
            cellChkStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0)));
            stageCol.ElementStyle = cellChkStyle;
            stageCol.EditingElementStyle = cellChkStyle;
            _gridApps.Columns.Add(stageCol);
            _gridApps.Columns.Add(new DataGridTextColumn { Header = "Installer File", Binding = new Binding("FileName"), IsReadOnly = true, Width = 220 });
            _gridApps.Columns.Add(new DataGridTextColumn { Header = "Type", Binding = new Binding("Kind"), IsReadOnly = true, Width = 95 });
            _gridApps.Columns.Add(new DataGridTextColumn { Header = "Silent Args (Editable)", Binding = new Binding("SilentArgs"), Width = 200 });
            _gridApps.Columns.Add(new DataGridTextColumn { Header = "Full Path", Binding = new Binding("FullPath"), IsReadOnly = true, MinWidth = 180, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            ForwardMouseWheelToOuter(_gridApps, _isoScroll);
            appPanel.Children.Add(_gridApps);

            var offRow = new WrapPanel { Margin = new Thickness(0, 2, 0, 8) };
            offRow.Children.Add(new TextBlock { Text = "Office Product:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            _cmbOfficeProduct = new ComboBox { Width = 185, IsEditable = true, Margin = new Thickness(0, 0, 16, 0) };
            foreach (string p in new string[] { "O365HomePremRetail", "O365ProPlusRetail", "ProPlus2024Retail", "HomeBusiness2024Retail" }) { _cmbOfficeProduct.Items.Add(p); }
            offRow.Children.Add(_cmbOfficeProduct);

            offRow.Children.Add(new TextBlock { Text = "Channel:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            _cmbOfficeChannel = new ComboBox { Width = 150, IsEditable = true, Margin = new Thickness(0, 0, 16, 0) };
            foreach (string c in new string[] { "Current", "MonthlyEnterprise", "SemiAnnual" }) { _cmbOfficeChannel.Items.Add(c); }
            offRow.Children.Add(_cmbOfficeChannel);

            offRow.Children.Add(new TextBlock { Text = "Language:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            _cmbOfficeLang = new ComboBox { Width = 115, IsEditable = true };
            foreach (string l in new string[] { "MatchOS", "en-gb", "en-us" }) { _cmbOfficeLang.Items.Add(l); }
            offRow.Children.Add(_cmbOfficeLang);
            appPanel.Children.Add(offRow);

            var brwRow = new WrapPanel();
            _chkRemoveEdge = MakeCheck("Remove Microsoft Edge (preserve WebView2 & block reinstall)", true);
            _chkChromeDefault = MakeCheck("Set Google Chrome as Default Browser (OEMDefaultAssociations.xml)", true);
            _chkOemPostOobe = MakeCheck("OEM Key Bypass (autounattend.xml -> PostOobe -> SetupComplete.cmd)", true);
            brwRow.Children.Add(_chkRemoveEdge);
            brwRow.Children.Add(_chkChromeDefault);
            brwRow.Children.Add(_chkOemPostOobe);
            appPanel.Children.Add(brwRow);

            stack.Children.Add(MakeExpanderSection("3. Additional Apps Folder, Office C2R & Browser Policy (Local — No Chrome Download)", appPanel, true));

            // Section 4: Windows 11 Debloater (No internal vertical scroll!)
            var debPanel = new StackPanel();
            var debTopRow = new DockPanel { Margin = new Thickness(0, 2, 0, 8) };
            var filterRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            filterRow.Children.Add(new TextBlock { Text = "Search:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 4) });
            _txtDebloatSearch = MakeTextBox("");
            _txtDebloatSearch.Width = 190;
            _txtDebloatSearch.Height = 30;
            _txtDebloatSearch.Margin = new Thickness(0, 0, 12, 4);
            _txtDebloatSearch.TextChanged += delegate { if (_debloatView != null) { _debloatView.Refresh(); } };
            filterRow.Children.Add(_txtDebloatSearch);

            foreach (string cat in new string[] { "All", "Games", "Bing/Ads", "Consumer", "Media", "Utilities", "Optional", "Capability" })
            {
                string captured = cat;
                var pill = MakeButton(cat, false);
                pill.Height = 28;
                pill.Padding = new Thickness(10, 2, 10, 2);
                pill.Margin = new Thickness(0, 0, 6, 4);
                pill.Click += delegate
                {
                    _activeDebloatCategory = captured;
                    if (_debloatView != null) { _debloatView.Refresh(); }
                };
                filterRow.Children.Add(pill);
            }
            DockPanel.SetDock(filterRow, Dock.Left);
            debTopRow.Children.Add(filterRow);

            var debBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var btnDevPreset = MakeButton("Dev Preset", false);
            btnDevPreset.Height = 28;
            btnDevPreset.Padding = new Thickness(10, 2, 10, 2);
            btnDevPreset.Click += delegate { foreach (var d in _debloatItems) { d.IsChecked = d.DefaultDevChecked; } UpdateDebloatCounter(); };
            var btnAllDeb = MakeButton("Check Visible", false);
            btnAllDeb.Height = 28;
            btnAllDeb.Padding = new Thickness(10, 2, 10, 2);
            btnAllDeb.Margin = new Thickness(6, 0, 0, 0);
            btnAllDeb.Click += delegate { foreach (DebloatItem d in _debloatView) { d.IsChecked = true; } UpdateDebloatCounter(); };
            var btnNoneDeb = MakeButton("Uncheck Visible", false);
            btnNoneDeb.Height = 28;
            btnNoneDeb.Padding = new Thickness(10, 2, 10, 2);
            btnNoneDeb.Margin = new Thickness(6, 0, 0, 0);
            btnNoneDeb.Click += delegate { foreach (DebloatItem d in _debloatView) { d.IsChecked = false; } UpdateDebloatCounter(); };
            debBtns.Children.Add(btnDevPreset);
            debBtns.Children.Add(btnAllDeb);
            debBtns.Children.Add(btnNoneDeb);
            DockPanel.SetDock(debBtns, Dock.Right);
            debTopRow.Children.Add(debBtns);
            debPanel.Children.Add(debTopRow);

            _debloatListControl = new ItemsControl { ItemsSource = _debloatItems };
            var wrapFactory = new FrameworkElementFactory(typeof(WrapPanel));
            _debloatListControl.ItemsPanel = new ItemsPanelTemplate(wrapFactory);
            _debloatListControl.ItemTemplate = CreateDebloatItemTemplate();
            debPanel.Children.Add(_debloatListControl);

            var protNote = new TextBlock
            {
                Text = "Protected (never removed): Windows Terminal, winget (DesktopAppInstaller), Microsoft Store, Windows Defender, Codecs, Runtimes.",
                FontSize = 11.5,
                Margin = new Thickness(0, 6, 0, 0)
            };
            protNote.SetResourceReference(ForegroundProperty, "MutedBrush");
            debPanel.Children.Add(protNote);

            var debHdrPanel = new StackPanel { Orientation = Orientation.Horizontal };
            debHdrPanel.Children.Add(MakeSectionTitleInline("4. Windows 11 Debloater"));
            _lblDebloatCount = new TextBlock { Margin = new Thickness(10, 0, 0, 0), FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            _lblDebloatCount.SetResourceReference(ForegroundProperty, "AccentHoverBrush");
            debHdrPanel.Children.Add(_lblDebloatCount);

            stack.Children.Add(MakeExpanderSectionHeaderObj(debHdrPanel, debPanel, true));

            // Section 5: Developer Defaults, Privacy & Market-Standard Options
            var twkPanel = new StackPanel();
            var dlRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 8) };
            _chkCustomDownloads = MakeCheck("Set Default Downloads Folder:", true);
            _txtDownloadsPath = MakeTextBox(@"D:\Downloads");
            _txtDownloadsPath.Width = 240;
            dlRow.Children.Add(_chkCustomDownloads);
            dlRow.Children.Add(_txtDownloadsPath);
            twkPanel.Children.Add(dlRow);

            var twkWrap = new WrapPanel();
            _chkShowExtHidden = MakeCheck("Show File Extensions & Hidden Files", true);
            _chkEndTask = MakeCheck("Taskbar Right-Click End Task", true);
            _chkDarkModeWin = MakeCheck("Windows 11 Dark Mode (Apps & System)", true);
            _chkSuppressBloat = MakeCheck("Block Consumer Auto-Apps, Widgets & Search Highlights", true);
            _chkBypassMsa = MakeCheck("Bypass Microsoft Account (OOBE\\BypassNRO)", false);
            _chkBypassTpm = MakeCheck("Bypass TPM 2.0 / Secure Boot / RAM Check (LabConfig)", false);
            _chkDisableBitLocker = MakeCheck("Disable BitLocker Auto Device Encryption", false);
            _chkCleanupWork = MakeCheck("Clean up Work temp folders after build (preserve build.log)", true);
            foreach (var c in new CheckBox[] { _chkShowExtHidden, _chkEndTask, _chkDarkModeWin, _chkSuppressBloat, _chkBypassMsa, _chkBypassTpm, _chkDisableBitLocker, _chkCleanupWork })
            {
                twkWrap.Children.Add(c);
            }
            twkPanel.Children.Add(twkWrap);
            stack.Children.Add(MakeExpanderSection("5. Developer Defaults, Privacy & Market-Standard Setup Options", twkPanel, true));

            _isoScroll.Content = stack;
            return _isoScroll;
        }

        private FrameworkElement BuildUsbTab()
        {
            _usbScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 8, 0) };
            AttachSmoothScroll(_usbScroll, null);

            var stack = new StackPanel { MaxWidth = 1380, HorizontalAlignment = HorizontalAlignment.Stretch };

            // Card 1: USB Stick Picker (No internal vertical scroll!)
            var usbCard = MakeCard();
            var usbPanel = new StackPanel();
            var usbHdr = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var usbTitle = MakeSectionTitle("1. Select Target USB Flash Drive (Internal & Boot Disks Excluded)");
            DockPanel.SetDock(usbTitle, Dock.Left);
            usbHdr.Children.Add(usbTitle);

            var btnRefreshUsb = MakeButton("Refresh USB Drives", false);
            btnRefreshUsb.Click += async delegate { await RefreshUsbDisksAsync(); };
            DockPanel.SetDock(btnRefreshUsb, Dock.Right);
            btnRefreshUsb.HorizontalAlignment = HorizontalAlignment.Right;
            usbHdr.Children.Add(btnRefreshUsb);
            usbPanel.Children.Add(usbHdr);

            _gridUsbDisks = new DataGrid
            {
                ItemsSource = _usbDisks,
                AutoGenerateColumns = false,
                MinHeight = 90,
                IsReadOnly = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                SelectionMode = DataGridSelectionMode.Single
            };
            StyleGrid(_gridUsbDisks);
            _gridUsbDisks.Columns.Add(new DataGridTextColumn { Header = "Disk #", Binding = new Binding("DiskNumber"), Width = 65 });
            _gridUsbDisks.Columns.Add(new DataGridTextColumn { Header = "Model / Friendly Name", Binding = new Binding("FriendlyName"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            _gridUsbDisks.Columns.Add(new DataGridTextColumn { Header = "Size (GB)", Binding = new Binding("SizeGB"), Width = 90 });
            _gridUsbDisks.Columns.Add(new DataGridTextColumn { Header = "Partition", Binding = new Binding("PartitionStyle"), Width = 90 });
            _gridUsbDisks.Columns.Add(new DataGridTextColumn { Header = "File System", Binding = new Binding("FileSystem"), Width = 100 });
            _gridUsbDisks.Columns.Add(new DataGridTextColumn { Header = "Drives", Binding = new Binding("DriveLetters"), Width = 95 });
            _gridUsbDisks.Columns.Add(new DataGridTextColumn { Header = "Read-Only", Binding = new Binding("IsReadOnly"), Width = 85 });
            _gridUsbDisks.SelectionChanged += delegate { UpdateUsbFormatReasonLabel(); };
            ForwardMouseWheelToOuter(_gridUsbDisks, _usbScroll);
            usbPanel.Children.Add(_gridUsbDisks);
            usbCard.Child = usbPanel;
            stack.Children.Add(usbCard);

            // Card 2: ISO Picker
            var isoCard = MakeCard();
            var isoPanel = new StackPanel();
            isoPanel.Children.Add(MakeSectionTitle("2. Select ISO Package to Flash"));
            var isoRow = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            isoRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            isoRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            isoRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            isoRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            isoRow.Children.Add(MakeLabel("ISO Package:", 0));
            _txtUsbIso = MakeTextBox("");
            _txtUsbIso.Margin = new Thickness(4, 0, 8, 0);
            Grid.SetColumn(_txtUsbIso, 1);
            isoRow.Children.Add(_txtUsbIso);

            var btnUsbIso = MakeButton("Browse ISO...", false);
            btnUsbIso.Click += delegate
            {
                var dlg = new OpenFileDialog { Filter = "Windows ISO (*.iso)|*.iso|All Files (*.*)|*.*" };
                if (dlg.ShowDialog() == true) { _txtUsbIso.Text = dlg.FileName; }
            };
            Grid.SetColumn(btnUsbIso, 2);
            isoRow.Children.Add(btnUsbIso);

            var btnUseBuilt = MakeButton("Use Output ISO", false);
            btnUseBuilt.Margin = new Thickness(8, 0, 0, 0);
            btnUseBuilt.Click += delegate { _txtUsbIso.Text = _txtOutputIso.Text; };
            Grid.SetColumn(btnUseBuilt, 3);
            isoRow.Children.Add(btnUseBuilt);
            isoPanel.Children.Add(isoRow);
            isoCard.Child = isoPanel;
            stack.Children.Add(isoCard);

            // Card 3: Boot Mode & Format
            var optCard = MakeCard();
            var optPanel = new StackPanel();
            optPanel.Children.Add(MakeSectionTitle("3. Boot Mode, Format & Market-Standard USB Options"));

            _radSecureBoot = new RadioButton
            {
                Content = "UEFI + Secure Boot (Recommended — Rufus-Speed Dual-Partition GPT: 1 GB FAT32 + NTFS, zero .swm split)",
                IsChecked = true
            };
            _radSecureBoot.Checked += delegate { UpdateUsbFormatReasonLabel(); };

            _radNonSecureBoot = new RadioButton
            {
                Content = "Legacy BIOS / Non-Secure Boot (MBR + Active NTFS + bootsect /nt60 — zero .swm split)",
                Margin = new Thickness(0, 4, 0, 8)
            };
            _radNonSecureBoot.Checked += delegate { UpdateUsbFormatReasonLabel(); };

            optPanel.Children.Add(_radSecureBoot);
            optPanel.Children.Add(_radNonSecureBoot);

            _chkUsbSingleFat32 = MakeCheck("Legacy UEFI compatibility: single FAT32 partition + split >4 GB install.wim (.swm — slower)", false);
            _chkUsbSingleFat32.Margin = new Thickness(22, 0, 0, 8);
            _chkUsbSingleFat32.Click += delegate { UpdateUsbFormatReasonLabel(); };
            optPanel.Children.Add(_chkUsbSingleFat32);

            _chkFormatUsb = MakeCheck("Format USB stick to required layout (Default: Required)", true);
            _chkFormatUsb.FontWeight = FontWeights.SemiBold;
            optPanel.Children.Add(_chkFormatUsb);

            _lblUsbFormatReason = new TextBlock { Margin = new Thickness(26, 0, 0, 10), FontSize = 12 };
            _lblUsbFormatReason.SetResourceReference(ForegroundProperty, "AccentHoverBrush");
            optPanel.Children.Add(_lblUsbFormatReason);

            var lblRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            lblRow.Children.Add(new TextBlock { Text = "Volume Label:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            _txtUsbLabel = MakeTextBox("WIN11_ACER");
            _txtUsbLabel.Width = 160;
            _txtUsbLabel.Margin = new Thickness(0, 0, 20, 0);
            lblRow.Children.Add(_txtUsbLabel);

            lblRow.Children.Add(new TextBlock { Text = "FAT32 Split Size (MB):", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            _txtSplitSizeMB = MakeTextBox("3800");
            _txtSplitSizeMB.Width = 90;
            lblRow.Children.Add(_txtSplitSizeMB);
            optPanel.Children.Add(lblRow);

            var patchRow = new WrapPanel();
            _chkUsbPatchNro = MakeCheck("Apply MSA Bypass (OOBE\\BypassNRO) if ISO has no autounattend.xml", false);
            _chkUsbPatchTpm = MakeCheck("Apply TPM/RAM Bypass if ISO has no autounattend.xml", false);
            patchRow.Children.Add(_chkUsbPatchNro);
            patchRow.Children.Add(_chkUsbPatchTpm);
            optPanel.Children.Add(patchRow);

            optCard.Child = optPanel;
            stack.Children.Add(optCard);

            _usbScroll.Content = stack;
            return _usbScroll;
        }

        private UIElement BuildLoggerPanel()
        {
            var card = MakeCard();
            card.Margin = new Thickness(0);
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var topBar = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _lblStepStatus = new TextBlock { Text = "Idle — Ready", FontWeight = FontWeights.SemiBold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(_lblStepStatus, 0);
            topBar.Children.Add(_lblStepStatus);

            var logBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10, 0, 0, 0) };
            _chkAutoScroll = MakeCheck("Auto-scroll", true);
            _chkAutoScroll.Margin = new Thickness(0, 0, 10, 0);

            _btnExpandLog = MakeButton("Expand Log", false);
            _btnExpandLog.Height = 30;
            _btnExpandLog.Padding = new Thickness(11, 2, 11, 2);
            _btnExpandLog.Click += delegate
            {
                _logExpanded = !_logExpanded;
                _logRowDef.Height = new GridLength(_logExpanded ? 360 : 200);
                _btnExpandLog.Content = _logExpanded ? "Compact Log" : "Expand Log";
            };

            var btnClearLog = MakeButton("Clear", false);
            btnClearLog.Height = 30;
            btnClearLog.Padding = new Thickness(11, 2, 11, 2);
            btnClearLog.Margin = new Thickness(6, 0, 0, 0);
            btnClearLog.Click += delegate
            {
                string ignored;
                while (_logQueue.TryDequeue(out ignored)) { }
                _txtLog.Clear();
            };

            var btnCopyLog = MakeButton("Copy", false);
            btnCopyLog.Height = 30;
            btnCopyLog.Padding = new Thickness(11, 2, 11, 2);
            btnCopyLog.Margin = new Thickness(6, 0, 0, 0);
            btnCopyLog.Click += delegate { Clipboard.SetText(_txtLog.Text ?? ""); };

            var btnSaveLog = MakeButton("Save Log...", false);
            btnSaveLog.Height = 30;
            btnSaveLog.Padding = new Thickness(11, 2, 11, 2);
            btnSaveLog.Margin = new Thickness(6, 0, 0, 0);
            btnSaveLog.Click += delegate
            {
                var dlg = new SaveFileDialog { Filter = "Log File (*.log;*.txt)|*.log;*.txt", FileName = "Win11DeployStudio.log" };
                if (dlg.ShowDialog() == true) { File.WriteAllText(dlg.FileName, _txtLog.Text ?? ""); }
            };

            _btnCancel = MakeButton("Cancel Task", false);
            _btnCancel.Height = 30;
            _btnCancel.Padding = new Thickness(11, 2, 11, 2);
            _btnCancel.Margin = new Thickness(8, 0, 0, 0);
            _btnCancel.IsEnabled = false;
            _btnCancel.Click += delegate
            {
                if (_cts != null && !_cts.IsCancellationRequested)
                {
                    _logger.Log("[WARN] Cancellation requested by user... cleaning up safely.");
                    _cts.Cancel();
                }
            };

            logBtns.Children.Add(_chkAutoScroll);
            logBtns.Children.Add(_btnExpandLog);
            logBtns.Children.Add(btnClearLog);
            logBtns.Children.Add(btnCopyLog);
            logBtns.Children.Add(btnSaveLog);
            logBtns.Children.Add(_btnCancel);
            Grid.SetColumn(logBtns, 1);
            topBar.Children.Add(logBtns);
            Grid.SetRow(topBar, 0);
            grid.Children.Add(topBar);

            _progressBar = new ProgressBar { Minimum = 0, Maximum = 100, Value = 0, Margin = new Thickness(0, 0, 0, 8) };
            Grid.SetRow(_progressBar, 1);
            grid.Children.Add(_progressBar);

            _txtLog = new TextBox
            {
                IsReadOnly = true,
                Height = double.NaN,
                VerticalAlignment = VerticalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Top,
                Padding = new Thickness(8, 6, 8, 6),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"),
                FontSize = 12,
                TextWrapping = TextWrapping.NoWrap
            };
            _txtLog.SetResourceReference(BackgroundProperty, "LogBgBrush");
            _txtLog.SetResourceReference(ForegroundProperty, "LogFgBrush");
            Grid.SetRow(_txtLog, 2);
            grid.Children.Add(_txtLog);

            card.Child = grid;
            return card;
        }

        private DataTemplate CreateDebloatItemTemplate()
        {
            string xaml =
                "<DataTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">" +
                "  <Border Width=\"355\" Margin=\"0,0,10,8\" Padding=\"10,7\" CornerRadius=\"8\" " +
                "          Background=\"{DynamicResource SurfaceBrush}\" BorderBrush=\"{DynamicResource BorderBrushTheme}\" BorderThickness=\"1\" " +
                "          ToolTip=\"{Binding Description}\">" +
                "    <CheckBox IsChecked=\"{Binding IsChecked, Mode=TwoWay}\" Margin=\"0\">" +
                "      <StackPanel>" +
                "        <TextBlock Text=\"{Binding FriendlyName}\" FontWeight=\"SemiBold\" FontSize=\"12.5\" TextTrimming=\"CharacterEllipsis\"/>" +
                "        <TextBlock Text=\"{Binding Category}\" FontSize=\"11\" Foreground=\"{DynamicResource MutedBrush}\"/>" +
                "      </StackPanel>" +
                "    </CheckBox>" +
                "  </Border>" +
                "</DataTemplate>";
            return (DataTemplate)XamlReader.Parse(xaml);
        }

        private void ForwardMouseWheelToOuter(UIElement inner, ScrollViewer outer)
        {
            if (inner == null || outer == null) { return; }
            inner.PreviewMouseWheel += delegate(object sender, System.Windows.Input.MouseWheelEventArgs e)
            {
                if (!e.Handled)
                {
                    e.Handled = true;
                    outer.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
                    {
                        RoutedEvent = UIElement.PreviewMouseWheelEvent,
                        Source = outer
                    });
                }
            };
        }

        private void AttachSmoothScroll(ScrollViewer sv, ScrollViewer parentSv)
        {
            if (sv == null) { return; }
            double targetOffset = 0;
            double currentOffset = 0;
            bool animating = false;

            EventHandler renderHandler = null;
            renderHandler = delegate
            {
                double diff = targetOffset - currentOffset;
                if (Math.Abs(diff) < 0.35)
                {
                    sv.ScrollToVerticalOffset(targetOffset);
                    currentOffset = targetOffset;
                    animating = false;
                    CompositionTarget.Rendering -= renderHandler;
                }
                else
                {
                    currentOffset += diff * 0.22;
                    sv.ScrollToVerticalOffset(currentOffset);
                }
            };

            sv.PreviewMouseWheel += delegate(object s, System.Windows.Input.MouseWheelEventArgs e)
            {
                if (parentSv != null)
                {
                    bool scrollingUp = e.Delta > 0;
                    bool atTop = sv.VerticalOffset <= 0.5;
                    bool atBottom = sv.VerticalOffset >= (sv.ScrollableHeight - 0.5);
                    if ((scrollingUp && atTop) || (!scrollingUp && atBottom) || sv.ScrollableHeight <= 0.5)
                    {
                        return;
                    }
                }

                e.Handled = true;
                if (!animating)
                {
                    currentOffset = sv.VerticalOffset;
                    targetOffset = currentOffset;
                    animating = true;
                    CompositionTarget.Rendering += renderHandler;
                }
                double step = -(e.Delta / 120.0) * 95.0;
                targetOffset = Math.Max(0, Math.Min(sv.ScrollableHeight, targetOffset + step));
            };
        }

        // -------------------------------------------------------------------
        // Helpers & Auto-Detection
        // -------------------------------------------------------------------
        private void LoadSettingsOrDefaults()
        {
            foreach (var item in DebloatCatalog.CreateDefaultCatalog())
            {
                item.PropertyChanged += delegate { UpdateDebloatCounter(); };
                _debloatItems.Add(item);
            }
            _debloatView = CollectionViewSource.GetDefaultView(_debloatItems);
            _debloatView.Filter = FilterDebloatItem;

            _cmbOfficeProduct.Text = "O365HomePremRetail";
            _cmbOfficeChannel.Text = "Current";
            _cmbOfficeLang.Text = "MatchOS";

            if (File.Exists(_settingsPath))
            {
                try
                {
                    var ser = new JavaScriptSerializer();
                    var s = ser.Deserialize<AppPresetSettings>(File.ReadAllText(_settingsPath));
                    if (s != null) { ApplySettings(s); }
                }
                catch { }
            }
        }

        private bool FilterDebloatItem(object obj)
        {
            var item = obj as DebloatItem;
            if (item == null) { return false; }

            if (!string.Equals(_activeDebloatCategory, "All", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(item.Category, _activeDebloatCategory, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string q = _txtDebloatSearch != null ? (_txtDebloatSearch.Text ?? "").Trim() : "";
            if (q.Length > 0)
            {
                return item.DisplayLabel.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                       item.Description.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            return true;
        }

        private void UpdateDebloatCounter()
        {
            if (_lblDebloatCount == null) { return; }
            int checkedCount = _debloatItems.Count(d => d.IsChecked);
            _lblDebloatCount.Text = string.Format("({0} / {1} selected)", checkedCount, _debloatItems.Count);
        }

        private void ApplySettings(AppPresetSettings s)
        {
            _isDarkTheme = s.IsDarkTheme;
            ThemeManager.ApplyTheme(Resources, _isDarkTheme);
            if (Application.Current != null) { ThemeManager.ApplyTheme(Application.Current.Resources, _isDarkTheme); }
            ThemeManager.ApplyWindowTitleBarTheme(this, _isDarkTheme);
            UpdateThemeIcon();

            if (s.RecentIsoPaths != null)
            {
                foreach (string p in s.RecentIsoPaths)
                {
                    if (!string.IsNullOrWhiteSpace(p) && !_recentIsos.Contains(p)) { _recentIsos.Add(p); }
                }
            }
            if (!string.IsNullOrWhiteSpace(s.LastSourceIso)) { _cmbSourceIso.Text = s.LastSourceIso; }
            if (!string.IsNullOrWhiteSpace(s.LastOutputIso)) { _txtOutputIso.Text = s.LastOutputIso; }
            if (!string.IsNullOrWhiteSpace(s.LastDriverPath)) { _txtDriverSource.Text = s.LastDriverPath; }
            if (!string.IsNullOrWhiteSpace(s.LastAppFolder)) { _txtAppFolder.Text = s.LastAppFolder; }
            if (!string.IsNullOrWhiteSpace(s.DownloadsFolder)) { _txtDownloadsPath.Text = s.DownloadsFolder; }
            if (!string.IsNullOrWhiteSpace(s.OfficeProductId)) { _cmbOfficeProduct.Text = s.OfficeProductId; }
            if (!string.IsNullOrWhiteSpace(s.OfficeChannel)) { _cmbOfficeChannel.Text = s.OfficeChannel; }
            if (!string.IsNullOrWhiteSpace(s.OfficeLanguage)) { _cmbOfficeLang.Text = s.OfficeLanguage; }

            _chkSingleEdition.IsChecked = s.ExportSingleEdition;
            _chkRemoveEdge.IsChecked = s.RemoveEdge;
            _chkChromeDefault.IsChecked = s.SetChromeDefault;
            _chkShowExtHidden.IsChecked = s.ShowFileExtAndHidden;
            _chkEndTask.IsChecked = s.EnableTaskbarEndTask;
            _chkDarkModeWin.IsChecked = s.EnableDarkMode;
            _chkSuppressBloat.IsChecked = s.SuppressConsumerBloat;
            _chkBypassTpm.IsChecked = s.BypassTpmAndRam;
            _chkBypassMsa.IsChecked = s.BypassMicrosoftAccount;
            _chkDisableBitLocker.IsChecked = s.DisableBitLocker;

            if (s.CheckedDebloatPackages != null)
            {
                var set = new HashSet<string>(s.CheckedDebloatPackages, StringComparer.OrdinalIgnoreCase);
                foreach (var d in _debloatItems) { d.IsChecked = set.Contains(d.PackageName); }
            }
            UpdateDebloatCounter();
        }

        private AppPresetSettings CaptureSettings()
        {
            var s = new AppPresetSettings();
            s.IsDarkTheme = _isDarkTheme;
            s.RecentIsoPaths = _recentIsos.ToList();
            s.LastSourceIso = _cmbSourceIso.Text;
            s.LastOutputIso = _txtOutputIso.Text;
            s.LastDriverPath = _txtDriverSource.Text;
            s.LastAppFolder = _txtAppFolder.Text;
            s.DownloadsFolder = _txtDownloadsPath.Text;
            s.OfficeProductId = _cmbOfficeProduct.Text;
            s.OfficeChannel = _cmbOfficeChannel.Text;
            s.OfficeLanguage = _cmbOfficeLang.Text;
            s.ExportSingleEdition = _chkSingleEdition.IsChecked == true;
            s.RemoveEdge = _chkRemoveEdge.IsChecked == true;
            s.SetChromeDefault = _chkChromeDefault.IsChecked == true;
            s.ShowFileExtAndHidden = _chkShowExtHidden.IsChecked == true;
            s.EnableTaskbarEndTask = _chkEndTask.IsChecked == true;
            s.EnableDarkMode = _chkDarkModeWin.IsChecked == true;
            s.SuppressConsumerBloat = _chkSuppressBloat.IsChecked == true;
            s.BypassTpmAndRam = _chkBypassTpm.IsChecked == true;
            s.BypassMicrosoftAccount = _chkBypassMsa.IsChecked == true;
            s.DisableBitLocker = _chkDisableBitLocker.IsChecked == true;
            s.CheckedDebloatPackages = _debloatItems.Where(d => d.IsChecked).Select(d => d.PackageName).ToList();
            return s;
        }

        private void SaveSettings()
        {
            try
            {
                var ser = new JavaScriptSerializer();
                File.WriteAllText(_settingsPath, ser.Serialize(CaptureSettings()));
            }
            catch { }
        }

        private void AutoDetectWorkspaceArtifacts()
        {
            if (string.IsNullOrWhiteSpace(_cmbSourceIso.Text))
            {
                string[] isos = Directory.GetFiles(_appDir, "*.iso")
                    .Where(f => !f.EndsWith("_AcerUpdated.iso", StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                if (isos.Length > 0) { SetSourceIso(isos[0]); }
            }
            if (string.IsNullOrWhiteSpace(_txtOutputIso.Text) && !string.IsNullOrWhiteSpace(_cmbSourceIso.Text))
            {
                string dir = Path.GetDirectoryName(_cmbSourceIso.Text) ?? _appDir;
                string name = Path.GetFileNameWithoutExtension(_cmbSourceIso.Text);
                _txtOutputIso.Text = Path.Combine(dir, name + "_AcerUpdated.iso");
            }
            if (string.IsNullOrWhiteSpace(_txtDriverSource.Text))
            {
                string[] zips = Directory.GetFiles(_appDir, "*Driver*.zip");
                if (zips.Length > 0) { _txtDriverSource.Text = zips[0]; }
            }
            if (string.IsNullOrWhiteSpace(_txtAppFolder.Text))
            {
                string appDir = Path.Combine(_appDir, "app");
                string optDir = Path.Combine(_appDir, "OptionalApps");
                if (Directory.Exists(appDir)) { _txtAppFolder.Text = appDir; }
                else if (Directory.Exists(optDir)) { _txtAppFolder.Text = optDir; }
            }
            ScanAppFolder(_txtAppFolder.Text);

            if (string.IsNullOrWhiteSpace(_txtUsbIso.Text) && !string.IsNullOrWhiteSpace(_txtOutputIso.Text))
            {
                _txtUsbIso.Text = _txtOutputIso.Text;
            }
        }

        private void SetSourceIso(string path)
        {
            _cmbSourceIso.Text = path;
            if (!string.IsNullOrWhiteSpace(path) && !_recentIsos.Contains(path))
            {
                _recentIsos.Insert(0, path);
            }
            string dir = Path.GetDirectoryName(path) ?? _appDir;
            string name = Path.GetFileNameWithoutExtension(path);
            _txtOutputIso.Text = Path.Combine(dir, name + "_AcerUpdated.iso");
        }

        private void ScanAppFolder(string folder)
        {
            _stagedApps.Clear();
            var dirs = new List<string>();
            if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder)) { dirs.Add(folder); }
            dirs.Add(_appDir);

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string d in dirs)
            {
                foreach (string f in Directory.GetFiles(d))
                {
                    string ext = Path.GetExtension(f);
                    if (!ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) &&
                        !ext.Equals(".msi", StringComparison.OrdinalIgnoreCase)) { continue; }
                    string fname = Path.GetFileName(f);
                    if (fname.Equals(Path.GetFileName(Assembly.GetExecutingAssembly().Location), StringComparison.OrdinalIgnoreCase)) { continue; }
                    if (!seen.Add(fname)) { continue; }
                    AddInstallerItem(f);
                }
            }
        }

        private void AddInstallerItem(string fullPath)
        {
            string fname = Path.GetFileName(fullPath);
            bool isOffice = fname.Equals("OfficeSetup.exe", StringComparison.OrdinalIgnoreCase);
            bool isChrome = fname.IndexOf("chrome", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isMsi = fname.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);

            var item = new StagedAppItem
            {
                FileName = fname,
                FullPath = fullPath,
                IsOffice = isOffice,
                IsChrome = isChrome,
                IsEnabled = true
            };
            if (isOffice) { item.Kind = "Office C2R"; item.SilentArgs = "/configure configuration.xml"; }
            else if (isChrome) { item.Kind = isMsi ? "Chrome MSI" : "Chrome EXE"; item.SilentArgs = isMsi ? "/qn /norestart" : "/silent /install"; }
            else { item.Kind = isMsi ? "MSI" : "EXE"; item.SilentArgs = isMsi ? "/qn /norestart" : "/S"; }
            _stagedApps.Add(item);
        }

        private void RefreshAdkBadge()
        {
            string osc = IsoBuilderService.FindOscdimg();
            if (osc != null)
            {
                _lblAdkStatus.Text = "ADK Ready";
                _lblAdkStatus.SetResourceReference(ForegroundProperty, "SuccessBrush");
                _btnInstallAdk.Visibility = Visibility.Collapsed;
            }
            else
            {
                _lblAdkStatus.Text = "ADK Missing";
                _lblAdkStatus.SetResourceReference(ForegroundProperty, "WarnBrush");
                _btnInstallAdk.Visibility = Visibility.Visible;
            }
        }

        // -------------------------------------------------------------------
        // UI Actions
        // -------------------------------------------------------------------
        private void BrowseSourceIso()
        {
            var dlg = new OpenFileDialog { Filter = "Windows ISO (*.iso)|*.iso|All Files (*.*)|*.*" };
            if (dlg.ShowDialog() == true) { SetSourceIso(dlg.FileName); }
        }

        private void BrowseOutputIso()
        {
            var dlg = new SaveFileDialog { Filter = "Windows ISO (*.iso)|*.iso", FileName = Path.GetFileName(_txtOutputIso.Text) };
            if (dlg.ShowDialog() == true) { _txtOutputIso.Text = dlg.FileName; }
        }

        private void BrowseDriverZip()
        {
            var dlg = new OpenFileDialog { Filter = "Driver Archive (*.zip)|*.zip|All Files (*.*)|*.*" };
            if (dlg.ShowDialog() == true) { _txtDriverSource.Text = dlg.FileName; }
        }

        private void BrowseDriverFolder()
        {
            string selected = NativeFolderPicker.ShowDialog(this, "Select extracted driver folder containing .inf packages", _txtDriverSource.Text);
            if (!string.IsNullOrEmpty(selected))
            {
                _txtDriverSource.Text = selected;
            }
        }

        private void BrowseAppFolder()
        {
            string selected = NativeFolderPicker.ShowDialog(this, "Select folder containing OfficeSetup.exe, Chrome MSI, and optional installers", _txtAppFolder.Text);
            if (!string.IsNullOrEmpty(selected))
            {
                _txtAppFolder.Text = selected;
                ScanAppFolder(selected);
            }
        }

        private void AddSingleInstaller()
        {
            var dlg = new OpenFileDialog { Filter = "Installers (*.exe;*.msi)|*.exe;*.msi", Multiselect = true };
            if (dlg.ShowDialog() == true)
            {
                foreach (string f in dlg.FileNames) { AddInstallerItem(f); }
            }
        }

        private sealed class TaskOutcome
        {
            public string Summary;
            public string ActionLabel;
            public Action ActionCallback;
            public bool SuppressSuccessPopup;
        }

        private async Task InstallAdkClickAsync()
        {
            await RunTaskWithOutcomeAsync("Install Windows ADK", async delegate(CancellationToken ct)
            {
                await _isoService.InstallAdkAsync(_logger, ct);
                Dispatcher.Invoke(new Action(RefreshAdkBadge));
                return new TaskOutcome
                {
                    Summary = "Windows ADK Deployment Tools (oscdimg.exe) are installed and verified."
                };
            });
        }

        private async Task OpenDownloadIsoDialogAsync()
        {
            var win = new Window
            {
                Title = "Download Windows ISO from Direct URL",
                Width = 580,
                Height = 275,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ResizeMode = ResizeMode.NoResize
            };
            win.SetResourceReference(BackgroundProperty, "BgBrush");
            win.SetResourceReference(ForegroundProperty, "FgBrush");
            ThemeManager.ApplyWindowTitleBarTheme(win, _isDarkTheme);

            var p = new StackPanel { Margin = new Thickness(18) };
            p.Children.Add(new TextBlock { Text = "Direct ISO Download URL (HTTPS):", Margin = new Thickness(0, 0, 0, 6) });
            var txtUrl = MakeTextBox("");
            p.Children.Add(txtUrl);

            p.Children.Add(new TextBlock { Text = "Save Destination Path:", Margin = new Thickness(0, 12, 0, 6) });
            var txtDest = MakeTextBox(Path.Combine(_appDir, "Windows11_Downloaded.iso"));
            p.Children.Add(txtDest);

            p.Children.Add(new TextBlock { Text = "Expected SHA-256 (Optional):", Margin = new Thickness(0, 12, 0, 6) });
            var txtSha = MakeTextBox("");
            p.Children.Add(txtSha);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            var btnOk = MakeButton("Download", true);
            btnOk.Click += delegate { win.DialogResult = true; win.Close(); };
            var btnCancel = MakeButton("Cancel", false);
            btnCancel.Margin = new Thickness(10, 0, 0, 0);
            btnCancel.Click += delegate { win.DialogResult = false; win.Close(); };
            btns.Children.Add(btnOk);
            btns.Children.Add(btnCancel);
            p.Children.Add(btns);
            win.Content = p;

            if (win.ShowDialog() == true && !string.IsNullOrWhiteSpace(txtUrl.Text))
            {
                string url = txtUrl.Text.Trim();
                string dest = txtDest.Text.Trim();
                string sha = txtSha.Text.Trim();
                await RunTaskWithOutcomeAsync("Download Windows ISO", async delegate(CancellationToken ct)
                {
                    await _isoService.DownloadIsoAsync(url, dest, sha, _logger, ct);
                    Dispatcher.Invoke(new Action(delegate { SetSourceIso(dest); }));
                    return new TaskOutcome
                    {
                        Summary = "Downloaded ISO to:\n" + dest
                    };
                });
            }
        }

        private Task InspectSourceEditionsAsync()
        {
            return InspectSourceEditionsAsync(true);
        }

        private async Task InspectSourceEditionsAsync(bool showSuccessPopup)
        {
            string iso = _cmbSourceIso.Text.Trim();
            await RunTaskWithOutcomeAsync("Inspect ISO Editions", async delegate(CancellationToken ct)
            {
                var list = await _isoService.InspectIsoEditionsAsync(iso, _logger, ct);
                int count = 0;
                Dispatcher.Invoke(new Action(delegate
                {
                    _editions.Clear();
                    EditionInfo match = null;
                    foreach (var ed in list)
                    {
                        _editions.Add(ed);
                        if (ed.MatchesHost && match == null) { match = ed; }
                    }
                    if (match != null) { _cmbEdition.SelectedItem = match; }
                    else if (_editions.Count > 0) { _cmbEdition.SelectedIndex = 0; }
                    count = _editions.Count;
                }));
                return new TaskOutcome
                {
                    SuppressSuccessPopup = !showSuccessPopup,
                    Summary = string.Format("Found {0} Windows edition(s) in:\n{1}", count, iso)
                };
            });
        }

        private async Task<bool> BuildIsoClickAsync()
        {
            if (_editions.Count == 0 && File.Exists(_cmbSourceIso.Text.Trim()))
            {
                await InspectSourceEditionsAsync(false);
            }

            var selEd = _cmbEdition.SelectedItem as EditionInfo;
            var cfg = new IsoBuildConfig
            {
                SourceIsoPath = _cmbSourceIso.Text.Trim(),
                OutputIsoPath = _txtOutputIso.Text.Trim(),
                TargetEditionIndex = selEd != null ? selEd.Index : 1,
                TargetEditionName = selEd != null ? selEd.Name : "Index 1",
                ExportSingleEdition = _chkSingleEdition.IsChecked == true,
                DriverSourcePath = _txtDriverSource.Text.Trim(),
                InjectInstallWimDrivers = _chkInjectInstall.IsChecked == true,
                InjectBootWimDrivers = _chkInjectBoot.IsChecked == true,
                ExcludeCodecUninstall = _chkExcludeOldCodec.IsChecked == true,
                ProvisionDriverUwp = _chkProvisionUwp.IsChecked == true,
                StageOEMDriverApps = _chkStageOemApps.IsChecked == true,
                StagedApps = _stagedApps.ToList(),
                OfficeProductId = _cmbOfficeProduct.Text.Trim(),
                OfficeChannel = _cmbOfficeChannel.Text.Trim(),
                OfficeLanguage = _cmbOfficeLang.Text.Trim(),
                RemoveEdge = _chkRemoveEdge.IsChecked == true,
                SetChromeDefault = _chkChromeDefault.IsChecked == true,
                IncludeOemPostOobeBypass = _chkOemPostOobe.IsChecked == true,
                DebloatPackageNames = _debloatItems.Where(d => d.IsChecked && !d.IsCapability).Select(d => d.PackageName).ToList(),
                DebloatCapabilityPatterns = _debloatItems.Where(d => d.IsChecked && d.IsCapability).Select(d => d.PackageName).ToList(),
                ConfigureDownloadsFolder = _chkCustomDownloads.IsChecked == true,
                DownloadsFolderPath = _txtDownloadsPath.Text.Trim(),
                ShowFileExtensionsAndHidden = _chkShowExtHidden.IsChecked == true,
                EnableTaskbarEndTask = _chkEndTask.IsChecked == true,
                EnableDarkMode = _chkDarkModeWin.IsChecked == true,
                SuppressConsumerBloat = _chkSuppressBloat.IsChecked == true,
                BypassMicrosoftAccount = _chkBypassMsa.IsChecked == true,
                BypassTpmAndRam = _chkBypassTpm.IsChecked == true,
                DisableBitLocker = _chkDisableBitLocker.IsChecked == true,
                CleanupWorkAfterBuild = _chkCleanupWork.IsChecked == true
            };

            SaveSettings();

            bool ok = false;
            await RunTaskWithOutcomeAsync("Build Custom Windows 11 ISO", async delegate(CancellationToken ct)
            {
                var rep = await _isoService.BuildIsoAsync(cfg, _logger, UpdateProgressUi, ct);
                ok = rep != null && rep.Passed;
                Dispatcher.Invoke(new Action(delegate
                {
                    _lastSha256 = rep.Sha256;
                    _lblValidationSummary.Text = rep.Summary;
                    _lblValidationSummary.SetResourceReference(ForegroundProperty, "SuccessBrush");
                    _txtUsbIso.Text = cfg.OutputIsoPath;
                }));
                return new TaskOutcome
                {
                    Summary = string.Format("{0}\n\nOutput ISO: {1}\nSHA-256: {2}", rep.Summary, cfg.OutputIsoPath, rep.Sha256),
                    ActionLabel = "Open USB Flasher",
                    ActionCallback = delegate
                    {
                        _txtUsbIso.Text = cfg.OutputIsoPath;
                        SwitchTab(1);
                    }
                };
            });
            return ok;
        }

        private async Task ValidateIsoClickAsync()
        {
            string iso = _txtOutputIso.Text.Trim();
            if (!File.Exists(iso))
            {
                var dlg = new OpenFileDialog { Filter = "Windows ISO (*.iso)|*.iso" };
                if (dlg.ShowDialog() == true) { iso = dlg.FileName; }
                else { return; }
            }

            await RunTaskWithOutcomeAsync("Validate ISO Package", async delegate(CancellationToken ct)
            {
                var rep = await _isoService.ValidateIsoAsync(iso, _logger, UpdateProgressUi, ct);
                Dispatcher.Invoke(new Action(delegate
                {
                    _lastSha256 = rep.Sha256;
                    _lblValidationSummary.Text = rep.Summary;
                    _lblValidationSummary.SetResourceReference(ForegroundProperty, "SuccessBrush");
                }));
                return new TaskOutcome
                {
                    Summary = string.Format("{0}\n\nISO: {1}\nSHA-256: {2}", rep.Summary, iso, rep.Sha256),
                    ActionLabel = "Copy SHA-256",
                    ActionCallback = delegate
                    {
                        if (!string.IsNullOrEmpty(rep.Sha256)) { Clipboard.SetText(rep.Sha256); }
                    }
                };
            });
        }

        private async Task RefreshUsbDisksAsync()
        {
            try
            {
                var list = await _usbService.GetUsbDisksAsync(CancellationToken.None);
                _usbDisks.Clear();
                foreach (var d in list) { _usbDisks.Add(d); }
                if (_usbDisks.Count > 0) { _gridUsbDisks.SelectedIndex = 0; }
                UpdateUsbFormatReasonLabel();
                _logger.Log(string.Format("[INFO] Detected {0} eligible USB flash drive(s).", _usbDisks.Count));
            }
            catch (Exception ex)
            {
                _logger.Log("[WARN] USB enumeration error: " + ex.Message);
            }
        }

        private void UpdateUsbFormatReasonLabel()
        {
            var disk = _gridUsbDisks.SelectedItem as UsbDiskInfo;
            bool secure = _radSecureBoot.IsChecked == true;
            bool singleFat32 = _chkUsbSingleFat32 != null && _chkUsbSingleFat32.IsChecked == true;
            if (_chkUsbSingleFat32 != null) { _chkUsbSingleFat32.IsEnabled = secure; }
            if (_txtSplitSizeMB != null) { _txtSplitSizeMB.IsEnabled = secure && singleFat32; }
            var check = UsbFlasherService.CheckFormatRequirement(disk, secure, singleFat32);
            _lblUsbFormatReason.Text = check.Reason;
            if (check.NeedsFormat) { _chkFormatUsb.IsChecked = true; }
        }

        private async Task FlashUsbClickAsync()
        {
            var disk = _gridUsbDisks.SelectedItem as UsbDiskInfo;
            if (disk == null)
            {
                MessageBox.Show("Select a USB flash drive first.", "No USB Selected", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string iso = _txtUsbIso.Text.Trim();
            if (!File.Exists(iso))
            {
                MessageBox.Show("Select a valid ISO file to flash.", "ISO Missing", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            bool secure = _radSecureBoot.IsChecked == true;
            bool singleFat32 = _chkUsbSingleFat32 != null && _chkUsbSingleFat32.IsChecked == true;
            bool format = _chkFormatUsb.IsChecked == true;
            var fmtCheck = UsbFlasherService.CheckFormatRequirement(disk, secure, singleFat32);
            if (!format && fmtCheck.NeedsFormat)
            {
                MessageBox.Show(fmtCheck.Reason + "\n\nEnable 'Format USB stick to required layout' to proceed.",
                    "Format Required", MessageBoxButton.OK, MessageBoxImage.Warning);
                _chkFormatUsb.IsChecked = true;
                return;
            }

            string modeText = secure
                ? (singleFat32 ? "UEFI + Secure Boot (Single FAT32 Split .swm)" : "UEFI + Secure Boot (Dual-Partition GPT: FAT32 Boot + NTFS Payload)")
                : "Legacy / Non-Secure Boot (MBR NTFS)";

            if (format)
            {
                string msg = string.Format(
                    "WARNING: ALL DATA ON THIS USB DRIVE WILL BE PERMANENTLY ERASED!\n\n" +
                    "Disk {0}: {1}\nSize: {2:F2} GB\nCurrent Layout: {3} / {4}\nDrive Letters: {5}\n\n" +
                    "Target Boot Mode: {6}\n\nProceed?",
                    disk.DiskNumber, disk.FriendlyName, disk.SizeGB, disk.PartitionStyle, disk.FileSystem, disk.DriveLetters,
                    modeText);
                if (MessageBox.Show(msg, "Confirm USB Format & Flash", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                {
                    return;
                }
            }

            int splitMB = 3800;
            int.TryParse(_txtSplitSizeMB.Text, out splitMB);
            var cfg = new UsbFlashConfig
            {
                DiskNumber = disk.DiskNumber,
                IsoPath = iso,
                SecureBootMode = secure,
                UseSingleFat32Split = singleFat32,
                FormatDrive = format,
                VolumeLabel = _txtUsbLabel.Text.Trim(),
                SplitSizeMB = splitMB > 500 ? splitMB : 3800,
                PatchOobeBypassOnUsb = _chkUsbPatchNro.IsChecked == true,
                PatchTpmBypassOnUsb = _chkUsbPatchTpm.IsChecked == true
            };

            await RunTaskWithOutcomeAsync("Flash Bootable USB", async delegate(CancellationToken ct)
            {
                _lastFlashedDrive = await _usbService.FlashUsbAsync(cfg, disk, _logger, UpdateProgressUi, ct).ConfigureAwait(false);
                var refreshOp = Dispatcher.BeginInvoke(new Action(delegate { FireAndForget(RefreshUsbDisksAsync()); }));
                if (refreshOp == null) { }
                return new TaskOutcome
                {
                    Summary = string.Format("Bootable Windows 11 USB is ready on {0}\nDisk {1}: {2}\nMode: {3}\nISO: {4}",
                        _lastFlashedDrive, disk.DiskNumber, disk.FriendlyName, modeText, Path.GetFileName(iso)),
                    ActionLabel = "Safe Eject USB",
                    ActionCallback = delegate { FireAndForget(EjectUsbClickAsync()); }
                };
            });
        }

        private static void FireAndForget(Task task)
        {
            if (task != null)
            {
                task.ContinueWith(delegate(Task t) { var err = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            }
        }

        private async Task EjectUsbClickAsync()
        {
            string dl = _lastFlashedDrive;
            if (string.IsNullOrEmpty(dl))
            {
                var disk = _gridUsbDisks.SelectedItem as UsbDiskInfo;
                if (disk != null && !string.IsNullOrEmpty(disk.DriveLetters) && disk.DriveLetters != "(none)")
                {
                    dl = disk.DriveLetters.Split(',')[0].Trim();
                }
            }
            if (string.IsNullOrEmpty(dl)) { return; }
            await _usbService.EjectUsbAsync(dl, _logger, CancellationToken.None);
            await RefreshUsbDisksAsync();
        }

        private async Task RunTaskWithOutcomeAsync(string taskLabel, Func<CancellationToken, Task<TaskOutcome>> work)
        {
            if (_isBusy)
            {
                MessageBox.Show("Another operation is already running.", "Busy", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            SetBusy(true);
            _cts = new CancellationTokenSource();
            _lblStepStatus.Text = taskLabel + "...";
            _lastAnimatedPct = -1;
            AnimateProgress(0);
            var taskSw = Stopwatch.StartNew();

            try
            {
                TaskOutcome outcome = await Task.Run(async delegate
                {
                    return await work(_cts.Token).ConfigureAwait(false);
                }, _cts.Token);
                taskSw.Stop();
                if (!_exitOnComplete && (outcome == null || !outcome.SuppressSuccessPopup))
                {
                    string details = (outcome != null && !string.IsNullOrEmpty(outcome.Summary))
                        ? outcome.Summary
                        : (taskLabel + " completed successfully.");
                    ShowTaskResultDialog(taskLabel, true, false, details, taskSw.Elapsed,
                        outcome != null ? outcome.ActionLabel : null,
                        outcome != null ? outcome.ActionCallback : null);
                }
            }
            catch (OperationCanceledException)
            {
                taskSw.Stop();
                _logger.Log("[WARN] Task cancelled.");
                _lblStepStatus.Text = "Cancelled";
                if (!_exitOnComplete)
                {
                    ShowTaskResultDialog(taskLabel, false, true,
                        "The operation was cancelled cleanly before completion. Inspect the log drawer below for details.",
                        taskSw.Elapsed, null, null);
                }
            }
            catch (Exception ex)
            {
                taskSw.Stop();
                _logger.Log("[ERROR] " + ex.Message);
                _lblStepStatus.Text = "Failed: " + ex.Message;
                if (!_exitOnComplete)
                {
                    string errDetails = ex.Message + "\n\nCheck the bottom Log drawer or Save Log for full diagnostics.";
                    ShowTaskResultDialog(taskLabel, false, false, errDetails, taskSw.Elapsed,
                        "Copy Error", delegate { Clipboard.SetText(ex.Message); });
                }
            }
            finally
            {
                if (_cts != null) { _cts.Dispose(); _cts = null; }
                SetBusy(false);
            }
        }

        private void ShowTaskResultDialog(
            string taskLabel,
            bool success,
            bool cancelled,
            string details,
            TimeSpan elapsed,
            string optionalActionLabel,
            Action optionalAction)
        {
            var dlg = new Window
            {
                Title = success ? (taskLabel + " — Completed") : (cancelled ? (taskLabel + " — Cancelled") : (taskLabel + " — Failed")),
                Width = 540,
                SizeToContent = SizeToContent.Height,
                MaxHeight = 520,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize
            };
            if (IsLoaded && IsVisible) { dlg.Owner = this; }
            else { dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen; }
            if (_appIconSource != null) { dlg.Icon = _appIconSource; }
            dlg.Resources = Resources;
            dlg.SetResourceReference(BackgroundProperty, "BgBrush");
            dlg.SetResourceReference(ForegroundProperty, "FgBrush");
            ThemeManager.ApplyWindowTitleBarTheme(dlg, _isDarkTheme);

            var root = new StackPanel { Margin = new Thickness(20, 18, 20, 18) };

            // Header badge + Title
            var topRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            string statusText = success ? "COMPLETED" : (cancelled ? "CANCELLED" : "FAILED");
            string statusColorKey = success ? "SuccessBrush" : (cancelled ? "WarnBrush" : "DangerBrush");

            var statusPill = MakePillBadge(statusText, "SurfaceBrush", statusColorKey);
            statusPill.Margin = new Thickness(0, 0, 12, 0);
            topRow.Children.Add(statusPill);

            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(new TextBlock
            {
                Text = taskLabel,
                FontSize = 16,
                FontWeight = FontWeights.Bold
            });
            var elapsedTxt = new TextBlock
            {
                Text = "Duration: " + elapsed.ToString(@"hh\:mm\:ss"),
                FontSize = 11.5
            };
            elapsedTxt.SetResourceReference(ForegroundProperty, "MutedBrush");
            titleStack.Children.Add(elapsedTxt);
            topRow.Children.Add(titleStack);
            root.Children.Add(topRow);

            // Details Card
            var detailsCard = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 16)
            };
            detailsCard.SetResourceReference(BackgroundProperty, "CardBrush");
            detailsCard.SetResourceReference(BorderBrushProperty, "BorderBrushTheme");

            var detailsBox = new TextBox
            {
                Style = null,
                Text = details ?? "",
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                BorderThickness = new Thickness(0),
                Background = System.Windows.Media.Brushes.Transparent,
                Padding = new Thickness(0),
                Height = double.NaN,
                VerticalContentAlignment = VerticalAlignment.Top,
                MaxHeight = 260,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontSize = 12.5
            };
            detailsBox.SetResourceReference(ForegroundProperty, "FgBrush");
            detailsCard.Child = detailsBox;
            root.Children.Add(detailsCard);

            // Action Buttons (explicit user confirmation)
            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            if (!string.IsNullOrEmpty(optionalActionLabel) && optionalAction != null)
            {
                var btnExtra = MakeButton(optionalActionLabel, false);
                btnExtra.Margin = new Thickness(0, 0, 10, 0);
                btnExtra.Click += delegate
                {
                    optionalAction();
                    if (success && optionalActionLabel != "Copy SHA-256")
                    {
                        dlg.DialogResult = true;
                        dlg.Close();
                    }
                };
                btnRow.Children.Add(btnExtra);
            }

            var btnConfirm = MakeButton("OK", true);
            btnConfirm.MinWidth = 96;
            btnConfirm.IsDefault = true;
            btnConfirm.IsCancel = true;
            btnConfirm.Click += delegate
            {
                dlg.DialogResult = true;
                dlg.Close();
            };
            btnRow.Children.Add(btnConfirm);
            root.Children.Add(btnRow);

            dlg.Content = root;
            dlg.ShowDialog();
        }

        private void SetBusy(bool busy)
        {
            _isBusy = busy;
            _btnBuildIso.IsEnabled = !busy;
            _btnValidateIso.IsEnabled = !busy;
            _btnFlashUsb.IsEnabled = !busy;
            _btnEjectUsb.IsEnabled = !busy;
            _btnCancel.IsEnabled = busy;
        }

        private void AnimateProgress(double targetPct)
        {
            if (Math.Abs(targetPct - _lastAnimatedPct) < 0.5) { return; }
            _lastAnimatedPct = targetPct;
            var anim = new DoubleAnimation(targetPct, TimeSpan.FromMilliseconds(200));
            anim.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            _progressBar.BeginAnimation(ProgressBar.ValueProperty, anim);
        }

        private void UpdateProgressUi(ProgressState st)
        {
            if (st == null) { return; }
            Interlocked.Exchange(ref _pendingProgress, st);
            if (Interlocked.CompareExchange(ref _progressScheduled, 1, 0) == 0)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                {
                    Interlocked.Exchange(ref _progressScheduled, 0);
                    ProgressState latest = Interlocked.Exchange(ref _pendingProgress, null);
                    if (latest != null)
                    {
                        AnimateProgress(latest.PercentComplete);
                        _lblStepStatus.Text = string.Format("Step {0}/{1} | Remaining: {2} | Elapsed: {3} — {4}",
                            latest.CurrentStep, latest.TotalSteps, latest.RemainingSteps, latest.Elapsed.ToString(@"hh\:mm\:ss"), latest.Title);
                    }
                }));
            }
        }

        private void AppendLogUi(string line)
        {
            _logQueue.Enqueue(line ?? "");
            ScheduleLogFlush();
        }

        private void ScheduleLogFlush()
        {
            if (Interlocked.CompareExchange(ref _logFlushScheduled, 1, 0) == 0)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                {
                    Interlocked.Exchange(ref _logFlushScheduled, 0);
                    var sb = new System.Text.StringBuilder();
                    string item;
                    int count = 0;
                    while (count < 200 && _logQueue.TryDequeue(out item))
                    {
                        sb.AppendLine(item);
                        count++;
                    }
                    if (sb.Length > 0)
                    {
                        _txtLog.AppendText(sb.ToString());
                        if (_chkAutoScroll.IsChecked == true) { _txtLog.ScrollToEnd(); }
                    }
                    if (!_logQueue.IsEmpty)
                    {
                        ScheduleLogFlush();
                    }
                }));
            }
        }

        // -------------------------------------------------------------------
        // UI Control Factories
        // -------------------------------------------------------------------
        private Expander MakeExpanderSection(string title, UIElement content, bool expanded)
        {
            return MakeExpanderSectionHeaderObj(MakeSectionTitleInline(title), content, expanded);
        }

        private Expander MakeExpanderSectionHeaderObj(object headerObj, UIElement content, bool expanded)
        {
            var exp = new Expander
            {
                Header = headerObj,
                Content = content,
                IsExpanded = expanded
            };
            _isoExpanders.Add(exp);
            return exp;
        }

        private TextBlock MakeSectionTitleInline(string text)
        {
            var tb = new TextBlock { Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            tb.SetResourceReference(ForegroundProperty, "FgBrush");
            return tb;
        }

        private Border MakeCard()
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(16),
                Margin = new Thickness(0, 0, 0, 10)
            };
            b.SetResourceReference(BackgroundProperty, "CardBrush");
            b.SetResourceReference(BorderBrushProperty, "BorderBrushTheme");
            return b;
        }

        private Border MakePillBadge(string text, string bgKey, string fgKey)
        {
            var tb = new TextBlock { Text = text, FontSize = 11.5, FontWeight = FontWeights.SemiBold };
            tb.SetResourceReference(ForegroundProperty, fgKey);
            var b = new Border
            {
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(10, 4, 10, 4),
                VerticalAlignment = VerticalAlignment.Center,
                Child = tb
            };
            b.SetResourceReference(BackgroundProperty, bgKey);
            return b;
        }

        private TextBlock MakeSectionTitle(string text)
        {
            var tb = new TextBlock { Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
            tb.SetResourceReference(ForegroundProperty, "FgBrush");
            return tb;
        }

        private TextBlock MakeLabel(string text, int col)
        {
            var tb = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 };
            tb.SetResourceReference(ForegroundProperty, "MutedBrush");
            Grid.SetColumn(tb, col);
            return tb;
        }

        private TextBox MakeTextBox(string initial)
        {
            return new TextBox { Text = initial };
        }

        private CheckBox MakeCheck(string text, bool isChecked)
        {
            return new CheckBox { Content = text, IsChecked = isChecked, Margin = new Thickness(0, 4, 16, 4) };
        }

        private Button MakeButton(string text, bool isPrimary)
        {
            var btn = new Button { Content = text };
            if (isPrimary) { btn.Style = (Style)Resources["PrimaryButtonStyle"]; }
            return btn;
        }

        private void StyleGrid(DataGrid g)
        {
            g.SetResourceReference(BackgroundProperty, "InputBrush");
            g.SetResourceReference(ForegroundProperty, "FgBrush");
            g.SetResourceReference(BorderBrushProperty, "BorderBrushTheme");
            g.SetResourceReference(DataGrid.RowBackgroundProperty, "CardBrush");
        }
    }
}
