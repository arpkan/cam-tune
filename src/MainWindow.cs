using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Path = System.Windows.Shapes.Path;

namespace CamTune
{
    public sealed class MainWindow : Window
    {
        private const double DefaultWidthDip = 380.0;
        private const double MinWidthDip = 340.0;
        private const double MaxWidthDip = 760.0;
        private const double MinHeightDip = 250.0;
        private const double DefaultPreviewWidthDip = 280.0;
        private const double MinPreviewWidthDip = 200.0;
        private const double MaxPreviewWidthDip = 480.0;
        private const double PreviewGapDip = 8.0;
        private const double OuterShadowMarginDip = 10.0;
        private const double AutoFitTuningBodyHeightDip = 152.0;
        private const double WideAllLayoutThresholdDip = 560.0;

        private readonly CameraEngine _camera;
        private readonly MediaFoundationPreview _preview;
        private readonly WidgetSettings _settings;
        private readonly TrayIconManager? _tray;
        private readonly bool _isEmbeddedHost;
        private Grid? _embeddedMainHost;
        private Border? _embeddedSideHost;
        private Border? _embeddedSettingsHost;

        public event Action<int, string?, string?, bool>? EmbeddedBadgeChanged;
        public event Action? EmbeddedCloseSettingsRequested;
        public event Action? EmbeddedSideDrawerToggleRequested;
        public event Action<string, string?, Action?, int>? EmbeddedToastRequested;
        private readonly HotkeyManager _hotkeys;

        private readonly DispatcherTimer _savePosTimer;
        private readonly DispatcherTimer _toastTimer;
        private readonly DispatcherTimer _autoReadbackTimer;
        private readonly DispatcherTimer _saveCameraValuesTimer;
        private readonly DispatcherTimer _wakeRestoreTimer;
        private DispatcherTimer? _aliasSaveTimer;
        private bool _aliasEditDirty;
        private bool _cameraValuesDirty;
        private readonly HashSet<string> _restoredCamerasThisSession = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private IntPtr _hwnd;
        private HwndSource? _wndSource;

        private List<CameraDeviceInfo> _allCameras = new List<CameraDeviceInfo>();
        private CameraDeviceInfo? _activeCamera;
        private CameraSnapshot? _activeSnapshot;
        private string? _activePresetName;
        private string _activeTab = "Lens";

        private bool _isLightTheme;
        private bool _settingsOpen;
        private bool _previewOpen;
        private bool _previewOnLeft = true;
        private bool _presetPopoverOpen;
        private bool _updatingUi;
        private bool _allowClose;
        private bool _isWideAllLayout;
        private bool _isMovingWindow;
        private bool _isRestoringPosition;

        // Sizing & per-monitor scaling state
        private double _widthDip;
        private double? _customHeightDip;
        private double _previewWidthDip;
        private double _lockedSubViewHeight = double.NaN;
        private int _currentScalePercent = 100;
        private string _currentMonitorKey = "DEFAULT";

        // Undo preset delete state
        private (CameraPreset Preset, int Index)? _pendingPresetUndo;

        // Live preview bitmap state (coalesced latest-frame delivery to UI thread)
        private WriteableBitmap? _previewBitmap;
        private MediaFoundationPreview.FrameData? _latestFrame;
        private int _frameDispatchPending;

        // Root shell & sidecar preview elements
        private readonly ScaleTransform _uiScale = new ScaleTransform(1.0, 1.0);
        private Grid _shellGrid = null!;
        private ColumnDefinition _shellGapCol = null!;
        private Grid _previewDrawerHost = null!;
        private Border _previewDrawer = null!;
        private DropShadowEffect _previewShadow = null!;
        private Thumb _previewOuterResizeThumb = null!;
        private Border _previewViewport = null!;
        private Image _previewImage = null!;
        private ScaleTransform _previewMirrorTransform = null!;
        private TextBlock _previewCamBadgeText = null!;
        private TextBlock _previewStatusText = null!;
        private TextBlock _previewResText = null!;
        private Button _previewCropBtn = null!;
        private TextBlock _previewCropLabel = null!;
        private Button _previewMirrorBtn = null!;
        private TextBlock _previewMirrorLabel = null!;

        // Main floating controls card elements
        private Grid _controlsCardHost = null!;
        private Border _controlsCard = null!;
        private DropShadowEffect _cardShadow = null!;
        private Border _titleDragArea = null!;
        private Ellipse _statusDot = null!;
        private Button _livePill = null!;
        private Button _previewBtn = null!;
        private Button? _embeddedPreviewBtn;
        private Path _previewBtnIcon = null!;
        private Button _pinBtn = null!;
        private Path _pinBtnIcon = null!;
        private Button _settingsBtn = null!;
        private Path _settingsBtnIcon = null!;

        private Grid _mainView = null!;
        private ScrollViewer _settingsScroll = null!;
        private Border _settingsView = null!;

        // Unified Top Card (Cameras + Presets)
        private WrapPanel _cameraChipsPanel = null!;
        private WrapPanel _presetsPanel = null!;

        // Floating Save Preset overlay
        private Border _presetPopoverScrim = null!;
        private Border _presetPopover = null!;
        private TextBox _presetNameInput = null!;
        private TextBlock _presetNamePlaceholder = null!;

        // Tabbed Tuning Card
        private Border _topCard = null!;
        private Border _tuningCard = null!;
        private bool _embeddedCompactMode;
        private readonly Dictionary<string, (Button Btn, TextBlock Label, Ellipse Dot)> _tabButtons =
            new Dictionary<string, (Button, TextBlock, Ellipse)>(StringComparer.OrdinalIgnoreCase);
        private ScrollViewer _tuningScroll = null!;
        private Grid _tuningContentHost = null!;
        private readonly Dictionary<CameraPropertyId, PropertyRowHandles> _rowHandles =
            new Dictionary<CameraPropertyId, PropertyRowHandles>();

        // Settings view elements
        private TextBlock _settingsCameraCountText = null!;
        private StackPanel _settingsCamerasPanel = null!;
        private CheckBox _chkRestoreValues = null!;
        private CheckBox _chkMirror = null!;
        private CheckBox _chkStartup = null!;
        private CheckBox _chkStartMin = null!;
        private CheckBox _chkHotkeys = null!;
        private TextBlock _scaleMonitorTag = null!;
        private TextBlock _scalePercentText = null!;
        private readonly List<(int Percent, Button Btn, TextBlock Label)> _scalePresetButtons = new();
        private TextBlock _themeStatusTag = null!;
        private readonly List<(string Mode, Button Btn, TextBlock Label)> _themeButtons = new();

        // Non-resizing floating toast overlay (with optional Undo pill)
        private Border _toastBorder = null!;
        private TextBlock _toastText = null!;
        private Button _toastUndoBtn = null!;

        // Free 2-axis resizing state
        [Flags]
        private enum ResizeEdge
        {
            None = 0,
            Left = 1,
            Right = 2,
            Top = 4,
            Bottom = 8,
            PreviewOuter = 16
        }

        private sealed class ResizeDragSession
        {
            public ResizeEdge Edges { get; init; }
            public WinPoint StartCursorPx { get; init; }
            public WinRect StartRectPx { get; init; }
            public WinRect WorkAreaPx { get; init; }
            public double StartWidthDip { get; init; }
            public double StartHeightDip { get; init; }
            public double StartPreviewWidthDip { get; init; }
            public double DpiScaleX { get; init; }
            public double DpiScaleY { get; init; }
            public double UiScale { get; init; }
        }

        private ResizeDragSession? _activeResize;
        private bool _isResizing;
        private Path _resizeGripVisual = null!;
        private readonly List<Thumb> _resizeThumbs = new List<Thumb>();

        // Unified mouse + touch drag-to-reorder session (Settings camera list)
        private sealed class DragReorderSession
        {
            public StackPanel Panel { get; init; } = null!;
            public Border DraggedItem { get; init; } = null!;
            public Border Handle { get; init; } = null!;
            public int StartIndex { get; init; }
            public int TargetIndex { get; set; }
            public double StartY { get; init; }
            public double DraggedHeight { get; init; }
            public double[] SlotMids { get; init; } = Array.Empty<double>();
            public double MinDy { get; init; }
            public double MaxDy { get; init; }
            public TranslateTransform DragTransform { get; } = new TranslateTransform();
            public Action<int, int> OnCommit { get; init; } = null!;
            public Action OnRestoreStyle { get; init; } = null!;
        }

        private DragReorderSession? _activeDrag;

        private sealed class PropertyRowHandles
        {
            public CameraPropertyState State { get; set; } = null!;
            public Slider Slider { get; init; } = null!;
            public TextBlock ValueText { get; init; } = null!;
            public Button? AutoBtn { get; init; }
            public TextBlock? AutoLabel { get; init; }
            public string AccentResKey { get; init; } = "BrushAccent";
        }

        private static readonly FontFamily UiFont = new FontFamily("Segoe UI Variable Text, Segoe UI");
        private static readonly Style KeyboardFocusStyle = CreateKeyboardFocusStyle();

        // Crisp 24x24 vector icon paths (AudioRoute & CalQuick suite geometry; v2.2 smooth 8-tooth Fluent gear)
        private const string GeoCamera = "M3,7.5 C3,6.4 3.9,5.5 5,5.5 L14.5,5.5 C15.6,5.5 16.5,6.4 16.5,7.5 L16.5,16.5 C16.5,17.6 15.6,18.5 14.5,18.5 L5,18.5 C3.9,18.5 3,17.6 3,16.5 Z M16.5,10 L21,7.5 L21,16.5 L16.5,14 Z";
        private const string GeoPin = "M12,17 L12,22 M9,10.8 C9,11.6 8.5,12.2 7.9,12.5 L6.1,13.4 C5.4,13.8 5,14.5 5,15.2 L5,16 L19,16 L19,15.2 C19,14.5 18.6,13.8 17.9,13.4 L16.1,12.5 C15.5,12.2 15,11.6 15,10.8 L15,6 L16,5 L16,4 L8,4 L8,5 L9,6 Z";
        private const string GeoGear = "M12,8.8 A3.2,3.2 0 1,0 12,15.2 A3.2,3.2 0 1,0 12,8.8 Z M19.4,15 a1.65,1.65 0 0,0 .33,1.82 l.06,.06 a2,2 0 1,1 -2.83,2.83 l-.06,-.06 a1.65,1.65 0 0,0 -1.82,-.33 a1.65,1.65 0 0,0 -1,1.51 V21 a2,2 0 1,1 -4,0 v-.09 A1.65,1.65 0 0,0 9,19.4 a1.65,1.65 0 0,0 -1.82,.33 l-.06,.06 a2,2 0 1,1 -2.83,-2.83 l.06,-.06 a1.65,1.65 0 0,0 .33,-1.82 a1.65,1.65 0 0,0 -1.51,-1 H3 a2,2 0 1,1 0,-4 h.09 A1.65,1.65 0 0,0 4.6,9 a1.65,1.65 0 0,0 -.33,-1.82 l-.06,-.06 a2,2 0 1,1 2.83,-2.83 l.06,.06 a1.65,1.65 0 0,0 1.82,.33 h.01 a1.65,1.65 0 0,0 1,-1.51 V3 a2,2 0 1,1 4,0 v.09 a1.65,1.65 0 0,0 1,1.51 h.01 a1.65,1.65 0 0,0 1.82,-.33 l.06,-.06 a2,2 0 1,1 2.83,2.83 l-.06,.06 a1.65,1.65 0 0,0 -.33,1.82 v.01 a1.65,1.65 0 0,0 1.51,1 H21 a2,2 0 1,1 0,4 h-.09 a1.65,1.65 0 0,0 -1.51,1 Z";
        private const string GeoMinimize = "M6,12 L18,12";
        private const string GeoRefresh = "M19.5,12 A7.5,7.5 0 1,1 17.3,6.7 M19.5,4 L19.5,8.2 L15.3,8.2";
        private const string GeoReset = "M4.5,12 A7.5,7.5 0 1,0 6.7,6.7 M4.5,4 L4.5,8.2 L8.7,8.2";

        public MainWindow() : this(isEmbeddedHost: false) { }

        internal MainWindow(bool isEmbeddedHost)
        {
            _isEmbeddedHost = isEmbeddedHost;
            _settings = SettingsManager.Load();
            _widthDip = Math.Clamp(_settings.WidthDip, MinWidthDip, MaxWidthDip);
            _customHeightDip = _settings.CustomHeightDip.HasValue
                ? Math.Max(MinHeightDip, _settings.CustomHeightDip.Value)
                : null;
            _previewWidthDip = Math.Clamp(_settings.PreviewWidthDip, MinPreviewWidthDip, MaxPreviewWidthDip);
            _activeTab = SettingsManager.NormalizeActiveTab(_settings.ActiveTab);

            _camera = new CameraEngine();
            _preview = new MediaFoundationPreview();
            _tray = isEmbeddedHost ? null : new TrayIconManager();
            _hotkeys = new HotkeyManager();

            _savePosTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _savePosTimer.Tick += (_, _) =>
            {
                _savePosTimer.Stop();
                SavePositionNow();
            };

            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2300) };
            _toastTimer.Tick += (_, _) =>
            {
                _toastTimer.Stop();
                HideToast();
            };

            _autoReadbackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
            _autoReadbackTimer.Tick += (_, _) =>
            {
                _autoReadbackTimer.Stop();
                SyncValuesFromHardware();
            };

            _saveCameraValuesTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _saveCameraValuesTimer.Tick += (_, _) =>
            {
                _saveCameraValuesTimer.Stop();
                FlushPendingCameraValuesSave();
            };

            _wakeRestoreTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            _wakeRestoreTimer.Tick += (_, _) =>
            {
                _wakeRestoreTimer.Stop();
                RestoreActiveCameraAfterWake();
            };

            ConfigureWindow();
            ApplyThemeResources();
            ApplyScrollBarResources();
            BuildUi();
            ApplyThemeVisuals();
            WireEvents();
            RefreshCameras(selectSaved: true);
        }

        private void ConfigureWindow()
        {
            Title = "CamTune";
            WindowStartupLocation = WindowStartupLocation.Manual;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = _settings.AlwaysOnTop;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            Icon = LoadEmbeddedWindowIcon();
        }

        private static ImageSource? LoadEmbeddedPngImage(string resourceName)
        {
            try
            {
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
                if (stream == null) return null;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = stream;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        private static ImageSource? LoadEmbeddedWindowIcon()
        {
            try
            {
                using var stream = Assembly.GetExecutingAssembly()
                    .GetManifestResourceStream("CamTune.assets.camtune.ico");
                if (stream == null) return null;
                var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                frame.Freeze();
                return frame;
            }
            catch
            {
                return null;
            }
        }

        private void ApplyThemeResources()
        {
            _isLightTheme = ThemePalette.ResolveIsLight(_settings.ThemePreference);
            ThemePalette.ApplyToResources(Resources, _isLightTheme);
        }

        private void ApplyThemeVisuals()
        {
            var palette = _isLightTheme ? ThemePalette.Light : ThemePalette.Dark;
            if (_cardShadow != null) _cardShadow.Opacity = palette.ShadowOpacity;
            if (_previewShadow != null) _previewShadow.Opacity = palette.ShadowOpacity;
            UpdateHeaderButtonStates();
            UpdateThemeButtonsUi();
            UpdateScaleUi();
            UpdateTabVisuals();
        }

        #region UI Construction

        private void BuildUi()
        {
            var outer = new Grid { Margin = new Thickness(OuterShadowMarginDip) };
            var scaleHost = new Grid { LayoutTransform = _uiScale };

            _shellGrid = new Grid();
            _shellGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _shellGapCol = new ColumnDefinition { Width = new GridLength(0) };
            _shellGrid.ColumnDefinitions.Add(_shellGapCol);
            _shellGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // 1. Floating Controls Card (pinned motionless on screen!)
            _controlsCardHost = BuildControlsCardHost();
            Grid.SetColumn(_controlsCardHost, 0);
            _shellGrid.Children.Add(_controlsCardHost);

            // 2. Side-Docked Live Preview Drawer (opens outward Left or Right — 0 px shift to controls!)
            _previewDrawerHost = BuildPreviewDrawerHost();
            _previewDrawerHost.Visibility = Visibility.Collapsed;
            Grid.SetColumn(_previewDrawerHost, 2);
            _shellGrid.Children.Add(_previewDrawerHost);

            scaleHost.Children.Add(_shellGrid);
            outer.Children.Add(scaleHost);
            Content = outer;
        }

        private Grid BuildControlsCardHost()
        {
            var host = new Grid();

            _cardShadow = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 20,
                ShadowDepth = 5,
                Direction = 270,
                Opacity = _isLightTheme ? ThemePalette.Light.ShadowOpacity : ThemePalette.Dark.ShadowOpacity
            };

            _controlsCard = new Border
            {
                Width = _widthDip,
                Height = _customHeightDip ?? double.NaN,
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(1),
                Effect = _cardShadow,
                SnapsToDevicePixels = true
            };
            BindRes(_controlsCard, Border.BackgroundProperty, "BrushCardBg");
            BindRes(_controlsCard, Border.BorderBrushProperty, "BrushCardBorder");

            // Overlay Grid inside _controlsCard so Save Preset popover and Floating Toast cause 0 px shift
            var cardOverlayRoot = new Grid();

            var cardGrid = new Grid
            {
                Margin = new Thickness(11, 9, 11, 10)
            };
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Row 0: Header bar
            var header = BuildHeaderBar();
            Grid.SetRow(header, 0);
            cardGrid.Children.Add(header);

            // Row 1: Main View OR Locked-Height Settings Subview
            var bodySlot = new Grid();

            _mainView = BuildMainView();
            bodySlot.Children.Add(_mainView);

            _settingsScroll = new ScrollViewer
            {
                Visibility = Visibility.Collapsed,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                PanningMode = PanningMode.VerticalOnly
            };
            _settingsScroll.ManipulationStarting += (_, e) =>
            {
                if (_activeDrag != null)
                {
                    e.Cancel();
                    e.Handled = true;
                }
            };
            _settingsView = BuildSettingsView();
            _settingsScroll.Content = _settingsView;
            bodySlot.Children.Add(_settingsScroll);

            Grid.SetRow(bodySlot, 1);
            cardGrid.Children.Add(bodySlot);

            cardOverlayRoot.Children.Add(cardGrid);

            // Floating Save Preset Popover + click-away dim scrim
            BuildSavePresetOverlay(cardOverlayRoot);

            // Non-resizing floating Toast Overlay (with optional 4.5 s Undo pill)
            BuildToastOverlay(cardOverlayRoot);

            _controlsCard.Child = cardOverlayRoot;
            host.Children.Add(_controlsCard);

            // Subtle 10x10 two-stroke diagonal resize grip mark in bottom-right corner (§2.1)
            _resizeGripVisual = new Path
            {
                Data = Geometry.Parse("M 9,4.5 L 4.5,9 M 9,7.8 L 7.8,9"),
                Width = 10,
                Height = 10,
                StrokeThickness = 1.35,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 5, 5),
                Opacity = 0.5,
                IsHitTestVisible = false
            };
            BindRes(_resizeGripVisual, Shape.StrokeProperty, "BrushTextSecondary");
            Panel.SetZIndex(_resizeGripVisual, 15);
            host.Children.Add(_resizeGripVisual);

            // Edge & Corner 2-axis WPF Thumb resize grips
            AttachControlCardResizeGrips(host);

            return host;
        }

        private Grid BuildPreviewDrawerHost()
        {
            var host = new Grid
            {
                VerticalAlignment = VerticalAlignment.Top
            };

            _previewShadow = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 20,
                ShadowDepth = 5,
                Direction = 270,
                Opacity = _isLightTheme ? ThemePalette.Light.ShadowOpacity : ThemePalette.Dark.ShadowOpacity
            };

            _previewDrawer = new Border
            {
                Width = _previewWidthDip,
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9),
                Effect = _previewShadow,
                SnapsToDevicePixels = true
            };
            BindRes(_previewDrawer, Border.BackgroundProperty, "BrushCardBg");
            BindRes(_previewDrawer, Border.BorderBrushProperty, "BrushCardBorder");

            // Bind preview drawer height strictly to _controlsCard.ActualHeight so preview never shifts card height!
            _previewDrawer.SetBinding(FrameworkElement.HeightProperty, new Binding("ActualHeight")
            {
                Source = _controlsCard,
                Mode = BindingMode.OneWay
            });

            _previewViewport = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Background = Brushes.Black,
                ClipToBounds = true
            };
            BindRes(_previewViewport, Border.BorderBrushProperty, "BrushSectionBorder");

            var innerClipGrid = new Grid { ClipToBounds = true };
            innerClipGrid.SizeChanged += (_, _) =>
            {
                if (innerClipGrid.ActualWidth > 0 && innerClipGrid.ActualHeight > 0)
                {
                    innerClipGrid.Clip = new RectangleGeometry(
                        new Rect(0, 0, innerClipGrid.ActualWidth, innerClipGrid.ActualHeight),
                        9, 9);
                }
            };

            _previewMirrorTransform = new ScaleTransform(_settings.MirrorPreview ? -1 : 1, 1);
            var previewImageHost = new Grid
            {
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = _previewMirrorTransform
            };
            _previewImage = new Image
            {
                Stretch = _settings.PreviewFillCrop ? Stretch.UniformToFill : Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(_previewImage, BitmapScalingMode.HighQuality);
            previewImageHost.Children.Add(_previewImage);
            innerClipGrid.Children.Add(previewImageHost);

            _previewStatusText = new TextBlock
            {
                Text = "Starting live preview...",
                FontFamily = UiFont,
                FontSize = 11.5,
                Foreground = new SolidColorBrush(Color.FromArgb(215, 238, 241, 247)),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(14)
            };
            innerClipGrid.Children.Add(_previewStatusText);

            // Top overlay strip: Camera alias badge + compact ✕ close button
            var topOverlay = new Grid
            {
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(8, 8, 8, 0)
            };
            topOverlay.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topOverlay.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var camBadge = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(7, 3, 8, 3),
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromArgb(184, 15, 18, 26)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)),
                BorderThickness = new Thickness(1)
            };
            var camBadgeStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            camBadgeStack.Children.Add(new Ellipse
            {
                Width = 6,
                Height = 6,
                Fill = new SolidColorBrush(Color.FromArgb(255, 110, 231, 183)),
                Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            _previewCamBadgeText = new TextBlock
            {
                Text = "Camera",
                FontFamily = UiFont,
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(Color.FromArgb(240, 238, 241, 247)),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 140
            };
            camBadgeStack.Children.Add(_previewCamBadgeText);
            camBadge.Child = camBadgeStack;
            Grid.SetColumn(camBadge, 0);
            topOverlay.Children.Add(camBadge);

            var closeX = new TextBlock
            {
                Text = "✕",
                FontFamily = UiFont,
                FontSize = 10.5,
                Foreground = new SolidColorBrush(Color.FromArgb(238, 238, 241, 247)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var closePreviewBtn = CreateRoundedButton(closeX, cornerRadius: 6, padding: new Thickness(0));
            closePreviewBtn.Width = 24;
            closePreviewBtn.Height = 24;
            closePreviewBtn.Background = new SolidColorBrush(Color.FromArgb(184, 15, 18, 26));
            closePreviewBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(52, 255, 255, 255));
            closePreviewBtn.ToolTip = "Close Live Preview (releases camera LED)";
            closePreviewBtn.Click += (_, _) => TogglePreview();
            Grid.SetColumn(closePreviewBtn, 1);
            topOverlay.Children.Add(closePreviewBtn);

            innerClipGrid.Children.Add(topOverlay);

            // Bottom overlay strip: Resolution pill + Fit/Fill toggle + Mirror pill
            var bottomOverlay = new Grid
            {
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(8, 0, 8, 8)
            };
            bottomOverlay.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bottomOverlay.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bottomOverlay.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var resPill = new Border
            {
                Padding = new Thickness(7, 3, 7, 3),
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromArgb(184, 15, 18, 26))
            };
            _previewResText = new TextBlock
            {
                Text = "LIVE",
                FontFamily = new FontFamily("Cascadia Code, Consolas, Segoe UI"),
                FontSize = 10.5,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(Color.FromArgb(235, 238, 241, 247))
            };
            resPill.Child = _previewResText;
            Grid.SetColumn(resPill, 0);
            bottomOverlay.Children.Add(resPill);

            var rightPills = new StackPanel { Orientation = Orientation.Horizontal };

            _previewCropLabel = new TextBlock
            {
                Text = _settings.PreviewFillCrop ? "Fill" : "Fit",
                FontFamily = UiFont,
                FontSize = 10.5,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(Color.FromArgb(238, 238, 241, 247))
            };
            _previewCropBtn = CreateRoundedButton(_previewCropLabel, cornerRadius: 6, padding: new Thickness(7, 3, 7, 3));
            _previewCropBtn.Background = new SolidColorBrush(Color.FromArgb(184, 15, 18, 26));
            _previewCropBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(56, 255, 255, 255));
            _previewCropBtn.ToolTip = "Toggle Fit / Fill aspect crop";
            _previewCropBtn.Click += (_, _) => TogglePreviewCrop();
            rightPills.Children.Add(_previewCropBtn);

            _previewMirrorLabel = new TextBlock
            {
                Text = "Mirror",
                FontFamily = UiFont,
                FontSize = 10.5,
                FontWeight = FontWeights.Medium
            };
            _previewMirrorBtn = CreateRoundedButton(_previewMirrorLabel, cornerRadius: 6, padding: new Thickness(7, 3, 7, 3));
            _previewMirrorBtn.Margin = new Thickness(4, 0, 0, 0);
            _previewMirrorBtn.Background = new SolidColorBrush(Color.FromArgb(184, 15, 18, 26));
            _previewMirrorBtn.ToolTip = "Flip preview horizontally";
            _previewMirrorBtn.Click += (_, _) => ToggleMirrorPreview(showToast: true);
            UpdatePreviewMirrorButtonVisual();
            rightPills.Children.Add(_previewMirrorBtn);

            Grid.SetColumn(rightPills, 2);
            bottomOverlay.Children.Add(rightPills);
            innerClipGrid.Children.Add(bottomOverlay);

            _previewViewport.Child = innerClipGrid;
            _previewDrawer.Child = _previewViewport;
            host.Children.Add(_previewDrawer);

            // Outer edge resize Thumb for preview width (200–480 px)
            _previewOuterResizeThumb = CreateResizeThumb(
                ResizeEdge.PreviewOuter,
                Cursors.SizeWE,
                width: 7,
                height: double.NaN,
                HorizontalAlignment.Left,
                VerticalAlignment.Stretch,
                new Thickness(0, 12, 0, 12),
                tooltip: "Drag outer edge to resize Live Preview width");
            Panel.SetZIndex(_previewOuterResizeThumb, 30);
            host.Children.Add(_previewOuterResizeThumb);
            _resizeThumbs.Add(_previewOuterResizeThumb);

            return host;
        }

        private Grid BuildHeaderBar()
        {
            var header = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Left title-only drag area (strictly scoped for DragMove & WM_NCHITTEST -> HTCAPTION)
            _titleDragArea = new Border
            {
                Background = Brushes.Transparent,
                Padding = new Thickness(2, 3, 6, 3),
                Cursor = Cursors.SizeAll,
                ToolTip = "Drag here to move widget"
            };

            var titleGrid = new Grid { VerticalAlignment = VerticalAlignment.Center };
            titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var headerLogoHost = new Grid
            {
                Width = 22,
                Height = 20,
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };

            var headerLogoSrc = LoadEmbeddedPngImage("CamTune.assets.camtune.png");
            if (headerLogoSrc != null)
            {
                var headerLogoImg = new Image
                {
                    Source = headerLogoSrc,
                    Width = 20,
                    Height = 20,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    SnapsToDevicePixels = true
                };
                RenderOptions.SetBitmapScalingMode(headerLogoImg, BitmapScalingMode.HighQuality);
                headerLogoHost.Children.Add(headerLogoImg);
            }

            _statusDot = new Ellipse
            {
                Width = 8,
                Height = 8,
                StrokeThickness = 1.5,
                HorizontalAlignment = headerLogoSrc != null ? HorizontalAlignment.Right : HorizontalAlignment.Center,
                VerticalAlignment = headerLogoSrc != null ? VerticalAlignment.Top : VerticalAlignment.Center,
                Margin = headerLogoSrc != null ? new Thickness(0, -1, -1, 0) : new Thickness(0)
            };
            BindRes(_statusDot, Shape.FillProperty, "BrushSuccess");
            BindRes(_statusDot, Shape.StrokeProperty, "BrushCardBg");
            headerLogoHost.Children.Add(_statusDot);
            Grid.SetColumn(headerLogoHost, 0);
            titleGrid.Children.Add(headerLogoHost);

            var titleText = new TextBlock
            {
                Text = "CamTune",
                FontFamily = UiFont,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(titleText, TextBlock.ForegroundProperty, "BrushTextPrimary");
            Grid.SetColumn(titleText, 1);
            titleGrid.Children.Add(titleText);

            // Compact clickable cyan LIVE pill (visible ONLY while Live Preview is streaming)
            var liveContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var liveDot = new Ellipse
            {
                Width = 5.5,
                Height = 5.5,
                Margin = new Thickness(0, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(liveDot, Shape.FillProperty, "BrushAccent");
            var liveLbl = new TextBlock
            {
                Text = "LIVE",
                FontFamily = UiFont,
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(liveLbl, TextBlock.ForegroundProperty, "BrushAccent");
            liveContent.Children.Add(liveDot);
            liveContent.Children.Add(liveLbl);

            _livePill = CreateRoundedButton(liveContent, cornerRadius: 9, padding: new Thickness(7, 2, 7, 2));
            BindRes(_livePill, Control.BackgroundProperty, "BrushAccentBg");
            BindRes(_livePill, Control.BorderBrushProperty, "BrushAccent");
            _livePill.Margin = new Thickness(8, 0, 0, 0);
            _livePill.VerticalAlignment = VerticalAlignment.Center;
            _livePill.ToolTip = "Live Preview active — click to close and turn off webcam LED";
            _livePill.Visibility = Visibility.Collapsed;
            _livePill.Click += (_, _) => TogglePreview();
            Grid.SetColumn(_livePill, 2);
            titleGrid.Children.Add(_livePill);

            _titleDragArea.Child = titleGrid;
            _titleDragArea.MouseLeftButtonDown += (_, e) =>
            {
                if (_livePill.Visibility == Visibility.Visible && _livePill.IsMouseOver) return;
                if (e.LeftButton == MouseButtonState.Pressed)
                {
                    try { DragMove(); } catch { }
                }
            };
            Grid.SetColumn(_titleDragArea, 0);
            header.Children.Add(_titleDragArea);

            // 4 unmistakable right-aligned header icon buttons (30x30 DIP)
            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            (_previewBtn, _previewBtnIcon) = CreateHeaderIconButton(GeoCamera, "Toggle Side-Docked Live Preview");
            _previewBtn.Click += (_, _) => TogglePreview();

            (_pinBtn, _pinBtnIcon) = CreateHeaderIconButton(GeoPin, "Always on Top");
            _pinBtn.Margin = new Thickness(4, 0, 0, 0);
            _pinBtn.Click += (_, _) => ToggleTopmost();

            (_settingsBtn, _settingsBtnIcon) = CreateHeaderIconButton(GeoGear, "Settings, Cameras & UI Size");
            _settingsBtn.Margin = new Thickness(4, 0, 0, 0);
            _settingsBtn.Click += (_, _) => ToggleSettings();

            var (hideBtn, _) = CreateHeaderIconButton(GeoMinimize, "Hide to System Tray (Ctrl+Alt+N)");
            hideBtn.Margin = new Thickness(4, 0, 0, 0);
            hideBtn.Click += (_, _) => HideToTray();

            btnRow.Children.Add(_previewBtn);
            btnRow.Children.Add(_pinBtn);
            btnRow.Children.Add(_settingsBtn);
            btnRow.Children.Add(hideBtn);

            Grid.SetColumn(btnRow, 1);
            header.Children.Add(btnRow);

            return header;
        }

        private Grid BuildMainView()
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // 1. Unified 2-Row Top Card (Cameras + Presets) (§3.2)
            _topCard = BuildUnifiedTopCard();
            Grid.SetRow(_topCard, 0);
            grid.Children.Add(_topCard);

            // 2. Compact Zero-Jump Tabbed Tuning Card (§3.3)
            _tuningCard = BuildTabbedTuningCard();
            Grid.SetRow(_tuningCard, 1);
            grid.Children.Add(_tuningCard);

            return grid;
        }

        private Border BuildUnifiedTopCard()
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 7, 8, 7),
                Margin = new Thickness(0, 0, 0, 8)
            };
            BindRes(card, Border.BackgroundProperty, "BrushSystemSectionBg");
            BindRes(card, Border.BorderBrushProperty, "BrushSectionBorder");

            var stack = new StackPanel();

            // Row 1: Camera icon + 1-Tap Camera Alias Chips + Refresh button
            var row1 = new Grid();
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var camIcon = CreateVectorIcon(GeoCamera, 14, "BrushAccent", strokeWidth: 1.85);
            if (_isEmbeddedHost)
            {
                // PopDeck does not show CamTune's header, so this icon is the Live Preview button there
                _embeddedPreviewBtn = CreateRoundedButton(camIcon, cornerRadius: 6, padding: new Thickness(0));
                _embeddedPreviewBtn.Width = 26;
                _embeddedPreviewBtn.Height = 24;
                _embeddedPreviewBtn.Margin = new Thickness(0, 0, 6, 0);
                _embeddedPreviewBtn.VerticalAlignment = VerticalAlignment.Center;
                _embeddedPreviewBtn.Click += (_, _) => TogglePreview();
                Grid.SetColumn(_embeddedPreviewBtn, 0);
                row1.Children.Add(_embeddedPreviewBtn);
                UpdateEmbeddedPreviewButton();
            }
            else
            {
                camIcon.Margin = new Thickness(1, 0, 6, 0);
                camIcon.ToolTip = "Active Camera";
                Grid.SetColumn(camIcon, 0);
                row1.Children.Add(camIcon);
            }

            _cameraChipsPanel = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_cameraChipsPanel, 1);
            row1.Children.Add(_cameraChipsPanel);

            var refreshIcon = CreateVectorIcon(GeoRefresh, 12.5, "BrushTextSecondary", strokeWidth: 1.85);
            var refreshBtn = CreateRoundedButton(refreshIcon, cornerRadius: 6, padding: new Thickness(0));
            refreshBtn.Width = 24;
            refreshBtn.Height = 24;
            refreshBtn.Margin = new Thickness(4, 0, 0, 0);
            refreshBtn.VerticalAlignment = VerticalAlignment.Center;
            refreshBtn.ToolTip = "Refresh connected cameras";
            BindRes(refreshBtn, Control.BackgroundProperty, "BrushControlBg");
            BindRes(refreshBtn, Control.BorderBrushProperty, "BrushSectionBorder");
            refreshBtn.Click += (_, _) =>
            {
                _camera.InvalidateCache();
                RefreshCameras(selectSaved: false);
                ShowToast("Cameras refreshed");
            };
            Grid.SetColumn(refreshBtn, 2);
            row1.Children.Add(refreshBtn);

            stack.Children.Add(row1);

            // Hairline divider
            var divider = new Border
            {
                Height = 1,
                Margin = new Thickness(0, 6, 0, 6)
            };
            BindRes(divider, Border.BackgroundProperty, "BrushSectionBorder");
            stack.Children.Add(divider);

            // Row 2: Saved 1-Tap Preset Pills + (+ Save) & (Reset)
            var row2 = new Grid();
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _presetsPanel = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_presetsPanel, 0);
            row2.Children.Add(_presetsPanel);

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };

            var saveLbl = new TextBlock
            {
                Text = "+ Save",
                FontFamily = UiFont,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(saveLbl, TextBlock.ForegroundProperty, "BrushAccentFg");
            var saveBtn = CreateRoundedButton(saveLbl, cornerRadius: 6, padding: new Thickness(8, 0, 8, 0));
            saveBtn.Height = 22;
            saveBtn.ToolTip = "Save current camera adjustments as a 1-tap preset";
            BindRes(saveBtn, Control.BackgroundProperty, "BrushAccent");
            BindRes(saveBtn, Control.BorderBrushProperty, "BrushAccent");
            saveBtn.Click += (_, _) => OpenPresetPopover();

            var resetIcon = CreateVectorIcon(GeoReset, 12, "BrushTextSecondary", strokeWidth: 1.85);
            var resetBtn = CreateRoundedButton(resetIcon, cornerRadius: 6, padding: new Thickness(0));
            resetBtn.Width = 24;
            resetBtn.Height = 22;
            resetBtn.Margin = new Thickness(4, 0, 0, 0);
            resetBtn.ToolTip = "Reset all camera controls to hardware defaults";
            BindRes(resetBtn, Control.BackgroundProperty, "BrushControlBg");
            BindRes(resetBtn, Control.BorderBrushProperty, "BrushControlBorder");
            resetBtn.Click += (_, _) => ResetActiveCamera();

            actions.Children.Add(saveBtn);
            actions.Children.Add(resetBtn);
            Grid.SetColumn(actions, 1);
            row2.Children.Add(actions);

            stack.Children.Add(row2);
            card.Child = stack;
            return card;
        }

        private Border BuildTabbedTuningCard()
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 8, 8, 7)
            };
            BindRes(card, Border.BackgroundProperty, "BrushSectionBg");
            BindRes(card, Border.BorderBrushProperty, "BrushSectionBorder");

            var cardGrid = new Grid();
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // 4-Tab Segmented Bar: Lens | Image | More | All
            var tabBarBorder = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(3),
                Margin = new Thickness(0, 0, 0, 6)
            };
            BindRes(tabBarBorder, Border.BackgroundProperty, "BrushControlBg");
            BindRes(tabBarBorder, Border.BorderBrushProperty, "BrushSectionBorder");

            var tabGrid = new UniformGrid { Rows = 1 };
            string[] tabIds = { "Lens", "Image", "More", "All" };
            foreach (string tabId in tabIds)
            {
                string capturedTab = tabId;
                var inner = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var lbl = new TextBlock
                {
                    Text = capturedTab,
                    FontFamily = UiFont,
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var dot = new Ellipse
                {
                    Width = 5,
                    Height = 5,
                    Margin = new Thickness(4, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Visibility = Visibility.Collapsed
                };
                BindRes(dot, Shape.FillProperty, capturedTab == "Image" ? "BrushSuccess" : "BrushAccent");

                inner.Children.Add(lbl);
                inner.Children.Add(dot);

                var btn = CreateRoundedButton(inner, cornerRadius: 6, padding: new Thickness(4, 3.5, 4, 3.5));
                btn.Click += (_, _) => SelectTab(capturedTab, save: true);

                _tabButtons[capturedTab] = (btn, lbl, dot);
                tabGrid.Children.Add(btn);
            }

            tabBarBorder.Child = tabGrid;
            Grid.SetRow(tabBarBorder, 0);
            cardGrid.Children.Add(tabBarBorder);

            // Steady-height scrollable viewport (152 px in Auto-Fit -> ZERO height jump across tabs!)
            _tuningScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                PanningMode = PanningMode.VerticalOnly,
                Height = _customHeightDip.HasValue ? double.NaN : AutoFitTuningBodyHeightDip,
                MinHeight = 96
            };

            _tuningContentHost = new Grid { Margin = new Thickness(0, 0, 2, 0) };
            _tuningScroll.Content = _tuningContentHost;

            Grid.SetRow(_tuningScroll, 1);
            cardGrid.Children.Add(_tuningScroll);

            card.Child = cardGrid;
            return card;
        }

        private void BuildSavePresetOverlay(Grid cardOverlayRoot)
        {
            // Dim click-away scrim over card body
            _presetPopoverScrim = new Border
            {
                Visibility = Visibility.Collapsed,
                CornerRadius = new CornerRadius(14),
                Cursor = Cursors.Arrow
            };
            BindRes(_presetPopoverScrim, Border.BackgroundProperty, "BrushScrimBg");
            _presetPopoverScrim.MouseLeftButtonDown += (_, e) =>
            {
                ClosePresetPopover();
                e.Handled = true;
            };
            Panel.SetZIndex(_presetPopoverScrim, 20);
            cardOverlayRoot.Children.Add(_presetPopoverScrim);

            // Floating Save Preset Popover card (anchored near top — 0 px layout shift!)
            _presetPopover = new Border
            {
                Visibility = Visibility.Collapsed,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(12, 42, 12, 0),
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(11, 10, 11, 11),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 18,
                    ShadowDepth = 4,
                    Opacity = 0.45
                }
            };
            BindRes(_presetPopover, Border.BackgroundProperty, "BrushPopoverBg");
            BindRes(_presetPopover, Border.BorderBrushProperty, "BrushAccent");

            var popStack = new StackPanel();

            // Header row
            var popHdr = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            popHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            popHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var popTitle = new TextBlock
            {
                Text = "Save Camera Preset",
                FontFamily = UiFont,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(popTitle, TextBlock.ForegroundProperty, "BrushTextPrimary");
            Grid.SetColumn(popTitle, 0);
            popHdr.Children.Add(popTitle);

            var closeLbl = new TextBlock
            {
                Text = "✕",
                FontFamily = UiFont,
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(closeLbl, TextBlock.ForegroundProperty, "BrushTextSecondary");
            var closeBtn = CreateRoundedButton(closeLbl, cornerRadius: 6, padding: new Thickness(0));
            closeBtn.Width = 24;
            closeBtn.Height = 24;
            closeBtn.Background = Brushes.Transparent;
            closeBtn.BorderBrush = Brushes.Transparent;
            closeBtn.ToolTip = "Cancel (Esc)";
            closeBtn.Click += (_, _) => ClosePresetPopover();
            Grid.SetColumn(closeBtn, 1);
            popHdr.Children.Add(closeBtn);
            popStack.Children.Add(popHdr);

            // Input row: rounded Fluent TextBox + Save accent button
            var inputRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var inputFrame = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 0, 8, 0)
            };
            BindRes(inputFrame, Border.BackgroundProperty, "BrushControlBg");
            BindRes(inputFrame, Border.BorderBrushProperty, "BrushAccent");

            var inputHost = new Grid { VerticalAlignment = VerticalAlignment.Center };
            _presetNameInput = new TextBox
            {
                FontFamily = UiFont,
                FontSize = 12,
                MaxLength = 24,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0, 5, 0, 5),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            BindRes(_presetNameInput, Control.ForegroundProperty, "BrushTextPrimary");
            BindRes(_presetNameInput, TextBoxBase.CaretBrushProperty, "BrushAccent");

            _presetNamePlaceholder = new TextBlock
            {
                Text = "Preset name (e.g. Studio)…",
                FontFamily = UiFont,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Opacity = 0.65
            };
            BindRes(_presetNamePlaceholder, TextBlock.ForegroundProperty, "BrushTextSecondary");

            _presetNameInput.TextChanged += (_, _) =>
            {
                _presetNamePlaceholder.Visibility = string.IsNullOrEmpty(_presetNameInput.Text)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            };
            _presetNameInput.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    CommitSavePreset();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    ClosePresetPopover();
                    e.Handled = true;
                }
            };

            inputHost.Children.Add(_presetNameInput);
            inputHost.Children.Add(_presetNamePlaceholder);
            inputFrame.Child = inputHost;
            Grid.SetColumn(inputFrame, 0);
            inputRow.Children.Add(inputFrame);

            var saveConfirmLbl = new TextBlock
            {
                Text = "Save",
                FontFamily = UiFont,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(saveConfirmLbl, TextBlock.ForegroundProperty, "BrushAccentFg");
            var saveConfirmBtn = CreateRoundedButton(saveConfirmLbl, cornerRadius: 7, padding: new Thickness(12, 5, 12, 5));
            saveConfirmBtn.Margin = new Thickness(6, 0, 0, 0);
            BindRes(saveConfirmBtn, Control.BackgroundProperty, "BrushAccent");
            BindRes(saveConfirmBtn, Control.BorderBrushProperty, "BrushAccent");
            saveConfirmBtn.Click += (_, _) => CommitSavePreset();
            Grid.SetColumn(saveConfirmBtn, 1);
            inputRow.Children.Add(saveConfirmBtn);

            popStack.Children.Add(inputRow);

            // Quick 1-tap name chips
            var quickLbl = new TextBlock
            {
                Text = "Quick 1-tap names:",
                FontFamily = UiFont,
                FontSize = 11,
                Margin = new Thickness(0, 0, 0, 5)
            };
            BindRes(quickLbl, TextBlock.ForegroundProperty, "BrushTextSecondary");
            popStack.Children.Add(quickLbl);

            var quickRow = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (string quickName in new[] { "Day", "Night", "Close-up", "Meeting" })
            {
                string capturedName = quickName;
                var qLbl = new TextBlock
                {
                    Text = capturedName,
                    FontFamily = UiFont,
                    FontSize = 11,
                    FontWeight = FontWeights.Medium
                };
                BindRes(qLbl, TextBlock.ForegroundProperty, "BrushTextPrimary");
                var qBtn = CreateRoundedButton(qLbl, cornerRadius: 6, padding: new Thickness(8, 3.5, 8, 3.5));
                qBtn.Margin = new Thickness(0, 0, 5, 0);
                BindRes(qBtn, Control.BackgroundProperty, "BrushControlBg");
                BindRes(qBtn, Control.BorderBrushProperty, "BrushControlBorder");
                qBtn.Click += (_, _) =>
                {
                    _presetNameInput.Text = capturedName;
                    CommitSavePreset();
                };
                quickRow.Children.Add(qBtn);
            }
            popStack.Children.Add(quickRow);

            _presetPopover.Child = popStack;
            Panel.SetZIndex(_presetPopover, 25);
            cardOverlayRoot.Children.Add(_presetPopover);
        }

        private void BuildToastOverlay(Grid cardOverlayRoot)
        {
            _toastBorder = new Border
            {
                Visibility = Visibility.Collapsed,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(10, 0, 10, 10),
                Padding = new Thickness(11, 6, 9, 6),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                IsHitTestVisible = false,
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 12,
                    ShadowDepth = 2,
                    Opacity = 0.4
                }
            };
            BindRes(_toastBorder, Border.BackgroundProperty, "BrushToastBg");
            BindRes(_toastBorder, Border.BorderBrushProperty, "BrushAccent");

            var toastGrid = new Grid();
            toastGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            toastGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _toastText = new TextBlock
            {
                FontFamily = UiFont,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(_toastText, TextBlock.ForegroundProperty, "BrushToastText");
            Grid.SetColumn(_toastText, 0);
            toastGrid.Children.Add(_toastText);

            var undoLbl = new TextBlock
            {
                Text = "Undo",
                FontFamily = UiFont,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(undoLbl, TextBlock.ForegroundProperty, "BrushAccentFg");
            _toastUndoBtn = CreateRoundedButton(undoLbl, cornerRadius: 6, padding: new Thickness(8, 2.5, 8, 2.5));
            _toastUndoBtn.Margin = new Thickness(8, 0, 0, 0);
            _toastUndoBtn.Visibility = Visibility.Collapsed;
            BindRes(_toastUndoBtn, Control.BackgroundProperty, "BrushAccent");
            BindRes(_toastUndoBtn, Control.BorderBrushProperty, "BrushAccent");
            _toastUndoBtn.Click += (_, _) => UndoDeletePreset();
            Grid.SetColumn(_toastUndoBtn, 1);
            toastGrid.Children.Add(_toastUndoBtn);

            _toastBorder.Child = toastGrid;
            Panel.SetZIndex(_toastBorder, 40);
            cardOverlayRoot.Children.Add(_toastBorder);
        }

        private Border BuildSettingsView()
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10)
            };
            BindRes(card, Border.BackgroundProperty, "BrushSectionBg");
            BindRes(card, Border.BorderBrushProperty, "BrushSectionBorder");

            var stack = new StackPanel();

            // 1. Top Navigation Bar: ← Back | SETTINGS
            var topNav = new Grid { Margin = new Thickness(0, 0, 0, 9) };
            topNav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topNav.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topNav.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });

            var backLbl = new TextBlock
            {
                Text = "← Back",
                FontFamily = UiFont,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium
            };
            BindRes(backLbl, TextBlock.ForegroundProperty, "BrushTextPrimary");
            var backBtn = CreateRoundedButton(backLbl, cornerRadius: 6, padding: new Thickness(8, 4.5, 8, 4.5));
            BindRes(backBtn, Control.BackgroundProperty, "BrushControlBg");
            BindRes(backBtn, Control.BorderBrushProperty, "BrushSectionBorder");
            backBtn.Click += (_, _) => ToggleSettings();
            Grid.SetColumn(backBtn, 0);
            topNav.Children.Add(backBtn);

            var navTitle = new TextBlock
            {
                Text = "SETTINGS",
                FontFamily = UiFont,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(navTitle, TextBlock.ForegroundProperty, "BrushTextSecondary");
            Grid.SetColumn(navTitle, 1);
            topNav.Children.Add(navTitle);
            stack.Children.Add(topNav);

            // 2. Cameras & Aliases Card
            var camsGroup = CreateSettingsGroupCard();
            var camsStack = new StackPanel();
            var camsHdr = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            camsHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            camsHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var camsTitle = new TextBlock
            {
                Text = "CAMERAS & ALIASES",
                FontFamily = UiFont,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold
            };
            BindRes(camsTitle, TextBlock.ForegroundProperty, "BrushAccent");
            Grid.SetColumn(camsTitle, 0);
            camsHdr.Children.Add(camsTitle);

            _settingsCameraCountText = new TextBlock
            {
                Text = "0/0 shown",
                FontFamily = UiFont,
                FontSize = 10.5
            };
            BindRes(_settingsCameraCountText, TextBlock.ForegroundProperty, "BrushTextSecondary");
            Grid.SetColumn(_settingsCameraCountText, 1);
            camsHdr.Children.Add(_settingsCameraCountText);
            camsStack.Children.Add(camsHdr);

            var camsDiv = new Border { Height = 1, Margin = new Thickness(0, 0, 0, 6) };
            BindRes(camsDiv, Border.BackgroundProperty, "BrushSectionBorder");
            camsStack.Children.Add(camsDiv);

            _settingsCamerasPanel = new StackPanel();
            camsStack.Children.Add(_settingsCamerasPanel);
            camsGroup.Child = camsStack;
            stack.Children.Add(camsGroup);

            // 3. General Toggles Card (Fluent Pill Toggle Switches)
            var genGroup = CreateSettingsGroupCard();
            var genStack = new StackPanel();

            _chkRestoreValues = CreateFluentToggleSwitch(
                CreateToggleLabelStack("Restore last camera values", "Re-apply last tuning on startup & wake"),
                _settings.RestoreLastCameraValues,
                "BrushAccent");
            _chkRestoreValues.Margin = new Thickness(0, 2, 0, 6);
            _chkRestoreValues.Click += (_, _) =>
            {
                if (_updatingUi) return;
                _settings.RestoreLastCameraValues = _chkRestoreValues.IsChecked == true;
                if (_settings.RestoreLastCameraValues)
                {
                    CaptureActiveCameraValuesIntoSettings();
                }
                SettingsManager.Save(_settings);
                ShowToast(_settings.RestoreLastCameraValues
                    ? "Last camera values will restore on startup"
                    : "Startup camera restore disabled");
            };
            genStack.Children.Add(_chkRestoreValues);

            genStack.Children.Add(CreateHairlineDivider());

            _chkMirror = CreateFluentToggleSwitch(
                CreateToggleLabelStack("Mirror Live Preview", "Flip preview horizontally like a mirror"),
                _settings.MirrorPreview,
                "BrushAccent");
            _chkMirror.Margin = new Thickness(0, 6, 0, 6);
            _chkMirror.Click += (_, _) =>
            {
                if (_updatingUi) return;
                SetMirrorPreview(_chkMirror.IsChecked == true, showToast: true);
            };
            genStack.Children.Add(_chkMirror);

            if (!_isEmbeddedHost)
            {
                genStack.Children.Add(CreateHairlineDivider());

                _chkStartup = CreateFluentToggleSwitch(
                    CreateToggleLabelStack("Start with Windows", null),
                    SettingsManager.IsStartWithWindowsEnabled(),
                    "BrushAccent");
                _chkStartup.Margin = new Thickness(0, 6, 0, 6);
                _chkStartup.Click += (_, _) =>
                {
                    if (_updatingUi) return;
                    bool desired = _chkStartup.IsChecked == true;
                    bool ok = SettingsManager.SetStartWithWindows(desired);
                    bool actual = SettingsManager.IsStartWithWindowsEnabled();
                    _updatingUi = true;
                    try { _chkStartup.IsChecked = actual; }
                    finally { _updatingUi = false; }
                    if (!ok)
                        ShowToast("Could not update Windows startup entry");
                    else
                        ShowToast(actual ? "Start with Windows enabled" : "Start with Windows disabled");
                };
                genStack.Children.Add(_chkStartup);

                genStack.Children.Add(CreateHairlineDivider());

                _chkStartMin = CreateFluentToggleSwitch(
                    CreateToggleLabelStack("Start Minimized to Tray", "Start hidden in tray; otherwise remember last state"),
                    _settings.StartMinimized,
                    "BrushAccent");
                _chkStartMin.Margin = new Thickness(0, 6, 0, 6);
                _chkStartMin.Click += (_, _) =>
                {
                    if (_updatingUi) return;
                    _settings.StartMinimized = _chkStartMin.IsChecked == true;
                    SettingsManager.Save(_settings);
                    ShowToast(_settings.StartMinimized ? "Start minimized enabled" : "Start minimized disabled (remembers last state)");
                };
                genStack.Children.Add(_chkStartMin);

                genStack.Children.Add(CreateHairlineDivider());

                _chkHotkeys = CreateFluentToggleSwitch(
                    CreateToggleLabelStack("Global Hotkey", "Ctrl+Alt+N to show / hide"),
                    _settings.HotkeysEnabled,
                    "BrushAccent");
                _chkHotkeys.Margin = new Thickness(0, 6, 0, 2);
                _chkHotkeys.Click += (_, _) =>
                {
                    if (_updatingUi) return;
                    _settings.HotkeysEnabled = _chkHotkeys.IsChecked == true;
                    SettingsManager.Save(_settings);
                    ApplyHotkeys(reportConflict: true);
                    if (!_settings.HotkeysEnabled)
                    {
                        ShowToast("Global hotkey disabled");
                    }
                };
                genStack.Children.Add(_chkHotkeys);
            }

            genGroup.Child = genStack;
            stack.Children.Add(genGroup);

            // 4. UI Size (This Monitor) Card (AudioRoute Parity: [ - ] % [ + ] + 100%/125%/145%)
            var scaleGroup = CreateSettingsGroupCard();
            var scaleStack = new StackPanel();

            var scaleHdr = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            scaleHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            scaleHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var scaleTitle = new TextBlock
            {
                Text = "UI SIZE (THIS MONITOR)",
                FontFamily = UiFont,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold
            };
            BindRes(scaleTitle, TextBlock.ForegroundProperty, "BrushAccent");
            Grid.SetColumn(scaleTitle, 0);
            scaleHdr.Children.Add(scaleTitle);

            _scaleMonitorTag = new TextBlock
            {
                Text = "Display",
                FontFamily = UiFont,
                FontSize = 10.5
            };
            BindRes(_scaleMonitorTag, TextBlock.ForegroundProperty, "BrushTextSecondary");
            Grid.SetColumn(_scaleMonitorTag, 1);
            scaleHdr.Children.Add(_scaleMonitorTag);
            scaleStack.Children.Add(scaleHdr);

            // Stepper row: [ - ]  100%  [ + ]
            var stepperGrid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            stepperGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            stepperGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            stepperGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });

            var minusLbl = new TextBlock { Text = "−", FontFamily = UiFont, FontSize = 15, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            BindRes(minusLbl, TextBlock.ForegroundProperty, "BrushTextPrimary");
            var minusBtn = CreateRoundedButton(minusLbl, cornerRadius: 7, padding: new Thickness(0));
            minusBtn.Height = 30;
            minusBtn.ToolTip = "Smaller (Ctrl -)";
            BindRes(minusBtn, Control.BackgroundProperty, "BrushSectionBg");
            BindRes(minusBtn, Control.BorderBrushProperty, "BrushSectionBorder");
            minusBtn.Click += (_, _) => AdjustCurrentMonitorScale(-10);
            Grid.SetColumn(minusBtn, 0);
            stepperGrid.Children.Add(minusBtn);

            _scalePercentText = new TextBlock
            {
                Text = "100%",
                FontFamily = UiFont,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Typography.SetNumeralAlignment(_scalePercentText, FontNumeralAlignment.Tabular);
            BindRes(_scalePercentText, TextBlock.ForegroundProperty, "BrushTextPrimary");
            var resetScaleBtn = CreateRoundedButton(_scalePercentText, cornerRadius: 7, padding: new Thickness(0));
            resetScaleBtn.Height = 30;
            resetScaleBtn.Margin = new Thickness(6, 0, 6, 0);
            resetScaleBtn.Background = Brushes.Transparent;
            BindRes(resetScaleBtn, Control.BorderBrushProperty, "BrushSectionBorder");
            resetScaleBtn.ToolTip = "Tap to reset to 100% (Ctrl 0)";
            resetScaleBtn.Click += (_, _) => SetCurrentMonitorScale(100, save: true, toast: true);
            Grid.SetColumn(resetScaleBtn, 1);
            stepperGrid.Children.Add(resetScaleBtn);

            var plusLbl = new TextBlock { Text = "+", FontFamily = UiFont, FontSize = 15, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            BindRes(plusLbl, TextBlock.ForegroundProperty, "BrushTextPrimary");
            var plusBtn = CreateRoundedButton(plusLbl, cornerRadius: 7, padding: new Thickness(0));
            plusBtn.Height = 30;
            plusBtn.ToolTip = "Larger (Ctrl +)";
            BindRes(plusBtn, Control.BackgroundProperty, "BrushSectionBg");
            BindRes(plusBtn, Control.BorderBrushProperty, "BrushSectionBorder");
            plusBtn.Click += (_, _) => AdjustCurrentMonitorScale(10);
            Grid.SetColumn(plusBtn, 2);
            stepperGrid.Children.Add(plusBtn);

            scaleStack.Children.Add(stepperGrid);

            // 3 Quick Presets: 100% Normal | 125% Touch | 145% Large
            var scalePresetsGrid = new UniformGrid { Columns = 3 };
            (int Pct, string Label)[] scalePresets =
            {
                (100, "100% Normal"),
                (125, "125% Touch"),
                (145, "145% Large")
            };
            for (int i = 0; i < scalePresets.Length; i++)
            {
                int pct = scalePresets[i].Pct;
                var lbl = new TextBlock
                {
                    Text = scalePresets[i].Label,
                    FontFamily = UiFont,
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var btn = CreateRoundedButton(lbl, cornerRadius: 6, padding: new Thickness(4, 5, 4, 5));
                btn.Margin = new Thickness(0, 0, i == scalePresets.Length - 1 ? 0 : 5, 0);
                btn.Click += (_, _) => SetCurrentMonitorScale(pct, save: true, toast: true);
                _scalePresetButtons.Add((pct, btn, lbl));
                scalePresetsGrid.Children.Add(btn);
            }
            scaleStack.Children.Add(scalePresetsGrid);
            scaleGroup.Child = scaleStack;
            if (!_isEmbeddedHost) stack.Children.Add(scaleGroup);

            // 5. Appearance (Theme Sync) Card
            var themeGroup = CreateSettingsGroupCard();
            var themeStack = new StackPanel();
            var themeHdr = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            themeHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            themeHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var themeLbl = new TextBlock
            {
                Text = "APPEARANCE",
                FontFamily = UiFont,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold
            };
            BindRes(themeLbl, TextBlock.ForegroundProperty, "BrushAccent");
            Grid.SetColumn(themeLbl, 0);
            themeHdr.Children.Add(themeLbl);

            _themeStatusTag = new TextBlock { FontFamily = UiFont, FontSize = 10.5 };
            BindRes(_themeStatusTag, TextBlock.ForegroundProperty, "BrushTextSecondary");
            Grid.SetColumn(_themeStatusTag, 1);
            themeHdr.Children.Add(_themeStatusTag);
            themeStack.Children.Add(themeHdr);

            var themeGrid = new UniformGrid { Columns = 3 };
            foreach (string mode in new[] { "Auto", "Dark", "Light" })
            {
                string m = mode;
                var lbl = new TextBlock
                {
                    Text = m,
                    FontFamily = UiFont,
                    FontSize = 11.5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var btn = CreateRoundedButton(lbl, cornerRadius: 6, padding: new Thickness(6, 5, 6, 5));
                btn.Margin = new Thickness(0, 0, m == "Light" ? 0 : 5, 0);
                btn.Click += (_, _) => SetThemePreference(m);
                _themeButtons.Add((m, btn, lbl));
                themeGrid.Children.Add(btn);
            }
            themeStack.Children.Add(themeGrid);
            themeGroup.Child = themeStack;
            if (!_isEmbeddedHost) stack.Children.Add(themeGroup);

            // 6. Utility Footer Row
            var winCamLbl = new TextBlock { Text = "Win Camera", FontFamily = UiFont, FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center };
            BindRes(winCamLbl, TextBlock.ForegroundProperty, "BrushTextPrimary");
            var winCamBtn = CreateRoundedButton(winCamLbl, cornerRadius: 7, padding: new Thickness(6, 5.5, 6, 5.5));
            winCamBtn.ToolTip = "Open Windows Camera Settings (ms-settings:camera)";
            BindRes(winCamBtn, Control.BackgroundProperty, "BrushControlBg");
            BindRes(winCamBtn, Control.BorderBrushProperty, "BrushSectionBorder");
            winCamBtn.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo("ms-settings:camera") { UseShellExecute = true }); }
                catch { ShowToast("Could not open Windows Camera Settings"); }
            };

            if (!_isEmbeddedHost)
            {
                var footerGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 2, 0, 0) };

                var resetSizeLbl = new TextBlock { Text = "Reset Size", FontFamily = UiFont, FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center };
                BindRes(resetSizeLbl, TextBlock.ForegroundProperty, "BrushTextPrimary");
                var resetSizeBtn = CreateRoundedButton(resetSizeLbl, cornerRadius: 7, padding: new Thickness(6, 5.5, 6, 5.5));
                resetSizeBtn.Margin = new Thickness(0, 0, 5, 0);
                resetSizeBtn.ToolTip = "Reset Position & Size (380 px × Auto-fit)";
                BindRes(resetSizeBtn, Control.BackgroundProperty, "BrushControlBg");
                BindRes(resetSizeBtn, Control.BorderBrushProperty, "BrushSectionBorder");
                resetSizeBtn.Click += (_, _) => ResetPositionAndSize(showToast: true);

                winCamBtn.Margin = new Thickness(0, 0, 5, 0);

                var quitLbl = new TextBlock { Text = "Quit App", FontFamily = UiFont, FontSize = 11.5, FontWeight = FontWeights.Medium, HorizontalAlignment = HorizontalAlignment.Center };
                BindRes(quitLbl, TextBlock.ForegroundProperty, "BrushError");
                var quitBtn = CreateRoundedButton(quitLbl, cornerRadius: 7, padding: new Thickness(6, 5.5, 6, 5.5));
                BindRes(quitBtn, Control.BackgroundProperty, "BrushControlBg");
                BindRes(quitBtn, Control.BorderBrushProperty, "BrushSectionBorder");
                quitBtn.Click += (_, _) => QuitApp();

                footerGrid.Children.Add(resetSizeBtn);
                footerGrid.Children.Add(winCamBtn);
                footerGrid.Children.Add(quitBtn);
                stack.Children.Add(footerGrid);
            }
            else
            {
                winCamBtn.Margin = new Thickness(0, 2, 0, 6);
                stack.Children.Add(winCamBtn);

                var hostNote = new TextBlock
                {
                    Text = "Window behavior, appearance, hotkeys, and UI size are managed in PopDeck Settings.",
                    FontFamily = UiFont,
                    FontSize = 10.5,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(2, 2, 2, 0)
                };
                BindRes(hostNote, TextBlock.ForegroundProperty, "BrushTextSecondary");
                stack.Children.Add(hostNote);
            }

            stack.Children.Add(CreateVersionLine());
            card.Child = stack;
            return card;
        }

        /// <summary>Last line of Settings: the version that is running.</summary>
        private static string VersionText => $"CamTune version {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}";

        private static TextBlock CreateVersionLine()
        {
            var line = new TextBlock
            {
                Text = VersionText,
                FontFamily = UiFont,
                FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 8, 0, 0)
            };
            BindRes(line, TextBlock.ForegroundProperty, "BrushTextSecondary");
            return line;
        }

        private static Border CreateSettingsGroupCard()
        {
            var group = new Border
            {
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 8, 9, 8),
                Margin = new Thickness(0, 0, 0, 8)
            };
            BindRes(group, Border.BackgroundProperty, "BrushControlBg");
            BindRes(group, Border.BorderBrushProperty, "BrushSectionBorder");
            return group;
        }

        private static StackPanel CreateToggleLabelStack(string title, string? subtitle)
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var t = new TextBlock
            {
                Text = title,
                FontFamily = UiFont,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium
            };
            BindRes(t, TextBlock.ForegroundProperty, "BrushTextPrimary");
            sp.Children.Add(t);
            if (!string.IsNullOrWhiteSpace(subtitle))
            {
                var sub = new TextBlock
                {
                    Text = subtitle,
                    FontFamily = UiFont,
                    FontSize = 10.5
                };
                BindRes(sub, TextBlock.ForegroundProperty, "BrushTextSecondary");
                sp.Children.Add(sub);
            }
            return sp;
        }

        private static Border CreateHairlineDivider()
        {
            var b = new Border { Height = 1 };
            BindRes(b, Border.BackgroundProperty, "BrushSectionBorder");
            return b;
        }

        #endregion

        #region Event Wiring & Global Hotkeys

        public bool ShouldStartMinimized => _settings.StartMinimized || !_settings.LastWindowVisible;

        public void StartHiddenInTray()
        {
            // Ensure Win32 HWND is created so SourceInitialized attaches WndProc and registers global hotkey
            // immediately with zero visual flash.
            new WindowInteropHelper(this).EnsureHandle();
        }

        private void WireEvents()
        {
            SourceInitialized += (_, _) =>
            {
                var helper = new WindowInteropHelper(this);
                _hwnd = helper.EnsureHandle();
                _wndSource = HwndSource.FromHwnd(_hwnd);
                _wndSource?.AddHook(WindowWndProc);
                _hotkeys.Attach(this);
                ApplyHotkeys(reportConflict: false);
                RestorePosition();
            };

            ContentRendered += (_, _) =>
            {
                if (_settings.HasPixelPosition && _hwnd != IntPtr.Zero)
                {
                    _isRestoringPosition = true;
                    try
                    {
                        SetWindowPos(_hwnd, IntPtr.Zero, _settings.LeftPx, _settings.TopPx, 0, 0,
                            SwpNoSize | SwpNoZOrder | SwpNoActivate);
                        SyncScaleForCurrentMonitor(force: false);
                        ClampToCurrentMonitorWorkArea();
                    }
                    finally
                    {
                        _isRestoringPosition = false;
                    }
                }
            };

            LocationChanged += (_, _) =>
            {
                if (!IsLoaded || _isRestoringPosition || _isMovingWindow || _isResizing) return;
                _savePosTimer.Stop();
                _savePosTimer.Start();
            };

            SizeChanged += (_, _) =>
            {
                if (!IsLoaded || _isRestoringPosition || _isMovingWindow || _isResizing) return;
                ClampToCurrentMonitorWorkArea();
            };

            PreviewKeyDown += OnWindowPreviewKeyDown;

            Closing += (_, e) =>
            {
                if (!_allowClose)
                {
                    e.Cancel = true;
                    HideToTray();
                    return;
                }
                Cleanup();
            };

            if (Application.Current != null)
            {
                Application.Current.SessionEnding += (_, _) =>
                {
                    _allowClose = true;
                    Cleanup();
                };
            }

            SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            _hotkeys.HotkeyPressed += id => Dispatcher.BeginInvoke(() =>
            {
                if (id == HotkeyManager.HotkeyToggleShow)
                {
                    ToggleShowHide();
                }
            });

            _preview.FrameArrived += OnPreviewFrameArrived;
            _preview.PreviewError += msg => Dispatcher.BeginInvoke(() =>
            {
                if (!_previewOpen) return;
                _previewStatusText.Text = msg;
                _previewStatusText.Visibility = Visibility.Visible;
            });

            if (_tray != null)
            {
                _tray.ToggleShowRequested += () => Dispatcher.BeginInvoke(ToggleShowHide);
                _tray.TogglePreviewRequested += () => Dispatcher.BeginInvoke(() =>
                {
                    if (!IsVisible) BringToFront();
                    TogglePreview();
                });
                _tray.ResetCameraRequested += () => Dispatcher.BeginInvoke(ResetActiveCamera);
                _tray.ToggleTopmostRequested += () => Dispatcher.BeginInvoke(ToggleTopmost);
                _tray.ToggleStartupRequested += () => Dispatcher.BeginInvoke(() =>
                {
                    bool target = !SettingsManager.IsStartWithWindowsEnabled();
                    bool ok = SettingsManager.SetStartWithWindows(target);
                    bool actual = SettingsManager.IsStartWithWindowsEnabled();
                    if (_chkStartup != null)
                    {
                        _updatingUi = true;
                        try { _chkStartup.IsChecked = actual; }
                        finally { _updatingUi = false; }
                    }
                    if (!ok) ShowToast("Could not update Windows startup entry");
                });
                _tray.ToggleStartMinimizedRequested += () => Dispatcher.BeginInvoke(() =>
                {
                    _settings.StartMinimized = !_settings.StartMinimized;
                    SettingsManager.Save(_settings);
                    if (_chkStartMin != null)
                    {
                        _updatingUi = true;
                        try { _chkStartMin.IsChecked = _settings.StartMinimized; }
                        finally { _updatingUi = false; }
                    }
                });
                _tray.ResetPositionRequested += () => Dispatcher.BeginInvoke(() => ResetPositionAndSize(showToast: true));
                _tray.SelectCameraRequested += path => Dispatcher.BeginInvoke(() => SelectCamera(path));
                _tray.ApplyPresetRequested += name => Dispatcher.BeginInvoke(() => ApplyPresetByName(name));
                _tray.ExitRequested += () => Dispatcher.BeginInvoke(QuitApp);

                _tray.GetCameras = () => GetVisibleCameras()
                    .Select(c => (c.DevicePath, GetCameraAlias(c), _activeCamera != null && string.Equals(c.DevicePath, _activeCamera.DevicePath, StringComparison.OrdinalIgnoreCase)))
                    .ToList();
                _tray.GetPresetsForActiveCamera = () => GetPresetsForActiveCamera()
                    .Select(p => (p.Name, string.Equals(_activePresetName, p.Name, StringComparison.OrdinalIgnoreCase)))
                    .ToList();
                _tray.GetPreviewState = () => _previewOpen;
                _tray.GetTopmostState = () => Topmost;
                _tray.GetStartupState = SettingsManager.IsStartWithWindowsEnabled;
                _tray.GetStartMinimizedState = () => _settings.StartMinimized;
            }
        }

        private void ApplyHotkeys(bool reportConflict)
        {
            var failed = _hotkeys.SetEnabled(_settings.HotkeysEnabled);
            if (reportConflict && _settings.HotkeysEnabled)
            {
                if (failed.Count > 0)
                    ShowToast($"Hotkey conflict: {string.Join(", ", failed)}");
                else
                    ShowToast("Global hotkey enabled (Ctrl+Alt+N)");
            }
        }

        private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                if (_presetPopoverOpen)
                {
                    ClosePresetPopover();
                    e.Handled = true;
                    return;
                }
                if (_settingsOpen)
                {
                    ToggleSettings();
                    e.Handled = true;
                    return;
                }
            }

            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control &&
                (Keyboard.Modifiers & ModifierKeys.Alt) == 0)
            {
                if (e.Key == Key.OemPlus || e.Key == Key.Add)
                {
                    AdjustCurrentMonitorScale(10);
                    e.Handled = true;
                }
                else if (e.Key == Key.OemMinus || e.Key == Key.Subtract)
                {
                    AdjustCurrentMonitorScale(-10);
                    e.Handled = true;
                }
                else if (e.Key == Key.D0 || e.Key == Key.NumPad0)
                {
                    SetCurrentMonitorScale(100, save: true, toast: true);
                    e.Handled = true;
                }
            }
        }

        private void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category != UserPreferenceCategory.General) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (string.Equals(_settings.ThemePreference, "Auto", StringComparison.OrdinalIgnoreCase))
                {
                    ApplyThemeResources();
                    ApplyThemeVisuals();
                }
            });
        }

        private void OnDisplaySettingsChanged(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(() =>
            {
                SyncScaleForCurrentMonitor(force: true);
                ClampToCurrentMonitorWorkArea();
            });
        }

        private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode != PowerModes.Resume) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (!_settings.RestoreLastCameraValues || _activeCamera == null) return;
                _wakeRestoreTimer.Stop();
                _wakeRestoreTimer.Start();
            });
        }

        private void RestoreActiveCameraAfterWake()
        {
            if (!_settings.RestoreLastCameraValues || _activeCamera == null) return;
            if (!_settings.LastCameraValues.TryGetValue(_activeCamera.DevicePath, out var saved) || saved.Count == 0)
                return;

            _camera.InvalidateCache();
            var updated = _camera.ApplyPropertyValues(_activeCamera.DevicePath, saved);
            if (updated != null)
            {
                _activeSnapshot = updated;
                SyncSnapshotToRows(updated);
                UpdateTabIndicators();
            }
        }

        #endregion

        #region Camera Enumeration, Custom Ordering & Tabbed Tuning Controls

        private void RefreshCameras(bool selectSaved)
        {
            var enumerated = _camera.EnumerateCameras();
            _allCameras = ApplyCustomCameraOrder(enumerated);

            // Auto-hide IR cameras on first run if at least one standard webcam is present
            if (_settings.HiddenCameraPaths.Count == 0 && _allCameras.Any(c => !c.IsLikelyIrCamera))
            {
                bool changed = false;
                foreach (var cam in _allCameras.Where(c => c.IsLikelyIrCamera))
                {
                    _settings.HiddenCameraPaths.Add(cam.DevicePath);
                    changed = true;
                }
                if (changed) SettingsManager.Save(_settings);
            }

            var visible = GetVisibleCameras();
            string? targetPath = selectSaved ? _settings.SelectedCameraPath : _activeCamera?.DevicePath;
            var chosen = visible.FirstOrDefault(c => string.Equals(c.DevicePath, targetPath, StringComparison.OrdinalIgnoreCase))
                         ?? visible.FirstOrDefault()
                         ?? _allCameras.FirstOrDefault();

            RebuildCameraChips();
            RebuildSettingsCameraList();

            if (chosen != null)
            {
                SelectCamera(chosen.DevicePath, saveSelection: !selectSaved);
            }
            else
            {
                _activeCamera = null;
                _activeSnapshot = null;
                if (_previewOpen) TogglePreview();
                RebuildPropertyControls();
                RebuildPresetChips();
                UpdateStatusIndicator();
            }
        }

        private List<CameraDeviceInfo> ApplyCustomCameraOrder(List<CameraDeviceInfo> cameras)
        {
            if (_settings.CameraOrder.Count == 0) return cameras;
            var orderIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _settings.CameraOrder.Count; i++)
            {
                if (!orderIndex.ContainsKey(_settings.CameraOrder[i]))
                    orderIndex[_settings.CameraOrder[i]] = i;
            }
            return cameras
                .Select((cam, idx) => (cam, idx))
                .OrderBy(x => orderIndex.TryGetValue(x.cam.DevicePath, out int ord) ? ord : int.MaxValue)
                .ThenBy(x => x.idx)
                .Select(x => x.cam)
                .ToList();
        }

        private List<CameraDeviceInfo> GetVisibleCameras()
        {
            var visible = _allCameras
                .Where(c => !_settings.HiddenCameraPaths.Contains(c.DevicePath, StringComparer.OrdinalIgnoreCase))
                .ToList();
            return visible.Count > 0 ? visible : _allCameras;
        }

        private string GetCameraAlias(CameraDeviceInfo cam)
        {
            if (_settings.CameraAliases.TryGetValue(cam.DevicePath, out string? alias) && !string.IsNullOrWhiteSpace(alias))
                return alias.Trim();
            return ThemePalette.GenerateDefaultAlias(cam.FriendlyName);
        }

        private void SelectCamera(string devicePath, bool saveSelection = true)
        {
            var cam = _allCameras.FirstOrDefault(c => string.Equals(c.DevicePath, devicePath, StringComparison.OrdinalIgnoreCase));
            if (cam == null) return;

            bool changedCamera = _activeCamera == null ||
                                 !string.Equals(_activeCamera.DevicePath, cam.DevicePath, StringComparison.OrdinalIgnoreCase);

            _activeCamera = cam;
            _activePresetName = null;

            bool shouldRestore = _settings.RestoreLastCameraValues &&
                                 _restoredCamerasThisSession.Add(cam.DevicePath) &&
                                 _settings.LastCameraValues.TryGetValue(cam.DevicePath, out var savedValues) &&
                                 savedValues != null && savedValues.Count > 0;

            if (shouldRestore && _settings.LastCameraValues.TryGetValue(cam.DevicePath, out var toApply))
            {
                _activeSnapshot = _camera.ApplyPropertyValues(cam.DevicePath, toApply)
                                  ?? _camera.GetCameraSnapshot(cam.DevicePath);

                if (_settings.LastActivePresets.TryGetValue(cam.DevicePath, out string? savedPreset) &&
                    !string.IsNullOrWhiteSpace(savedPreset) &&
                    _settings.Presets.Any(p =>
                        string.Equals(p.CameraKey, cam.DevicePath, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(p.Name, savedPreset, StringComparison.OrdinalIgnoreCase)))
                {
                    _activePresetName = savedPreset;
                }
            }
            else
            {
                _activeSnapshot = _camera.GetCameraSnapshot(cam.DevicePath);
                // Seed initial values for this camera if none have been recorded yet
                if (_activeSnapshot != null && _activeSnapshot.Properties.Count > 0 &&
                    !_settings.LastCameraValues.ContainsKey(cam.DevicePath))
                {
                    CaptureActiveCameraValuesIntoSettings();
                    SettingsManager.Save(_settings);
                }
            }

            if (saveSelection)
            {
                _settings.SelectedCameraPath = cam.DevicePath;
                SettingsManager.Save(_settings);
            }

            if (_previewCamBadgeText != null)
                _previewCamBadgeText.Text = GetCameraAlias(cam);

            RebuildCameraChips();
            RebuildPresetChips();
            RebuildPropertyControls();
            UpdateStatusIndicator();

            if (_previewOpen && changedCamera)
            {
                StartPreviewForActiveCamera();
            }
        }

        private void RebuildCameraChips()
        {
            _cameraChipsPanel.Children.Clear();
            var visible = GetVisibleCameras();

            if (visible.Count == 0)
            {
                var empty = new TextBlock
                {
                    Text = "No webcams detected",
                    FontFamily = UiFont,
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center
                };
                BindRes(empty, TextBlock.ForegroundProperty, "BrushTextSecondary");
                _cameraChipsPanel.Children.Add(empty);
                return;
            }

            foreach (var cam in visible)
            {
                bool active = _activeCamera != null &&
                              string.Equals(_activeCamera.DevicePath, cam.DevicePath, StringComparison.OrdinalIgnoreCase);
                string path = cam.DevicePath;
                var chip = CreateCameraChip(GetCameraAlias(cam), cam.FriendlyName, active);
                chip.Margin = new Thickness(0, 1, 5, 1);
                chip.Click += (_, _) => SelectCamera(path);
                _cameraChipsPanel.Children.Add(chip);
            }
        }

        private void SelectTab(string tabId, bool save)
        {
            string normalized = SettingsManager.NormalizeActiveTab(tabId);
            _activeTab = normalized;
            if (save)
            {
                _settings.ActiveTab = normalized;
                SettingsManager.Save(_settings);
            }
            RebuildPropertyControls();
            _tuningScroll?.ScrollToTop();
        }

        private void RebuildPropertyControls()
        {
            _tuningContentHost.Children.Clear();
            _rowHandles.Clear();

            bool hasMore = _activeSnapshot != null &&
                           _activeSnapshot.Properties.Any(p => p.Section == PropertySection.More);

            if (_tabButtons.TryGetValue("More", out var moreTab))
            {
                moreTab.Btn.Visibility = hasMore ? Visibility.Visible : Visibility.Collapsed;
            }
            if (!hasMore && string.Equals(_activeTab, "More", StringComparison.OrdinalIgnoreCase))
            {
                _activeTab = "Lens";
            }

            UpdateTabVisuals();
            UpdateTabIndicators();

            if (_activeCamera == null)
            {
                _tuningContentHost.Children.Add(CreateInfoBox("Connect a webcam and tap Refresh to begin tuning."));
                return;
            }

            if (_activeSnapshot == null || _activeSnapshot.Properties.Count == 0)
            {
                _tuningContentHost.Children.Add(CreateInfoBox(
                    $"\"{GetCameraAlias(_activeCamera)}\" does not expose standard UVC/DirectShow adjustment controls."));
                return;
            }

            var lensProps = _activeSnapshot.Properties.Where(p => p.Section == PropertySection.FocusAndLens).ToList();
            var imageProps = _activeSnapshot.Properties.Where(p => p.Section == PropertySection.ImageBasics).ToList();
            var moreProps = _activeSnapshot.Properties.Where(p => p.Section == PropertySection.More).ToList();

            if (string.Equals(_activeTab, "All", StringComparison.OrdinalIgnoreCase))
            {
                _isWideAllLayout = _widthDip >= WideAllLayoutThresholdDip;
                if (_isWideAllLayout && lensProps.Count > 0 && imageProps.Count > 0)
                {
                    var twoCol = new Grid();
                    twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
                    twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                    var leftStack = new StackPanel();
                    AddSectionGroup(leftStack, "FOCUS & LENS", lensProps, "BrushAccent", topMargin: 0);
                    if (moreProps.Count > 0)
                        AddSectionGroup(leftStack, "MORE", moreProps, "BrushAccent", topMargin: 6);
                    Grid.SetColumn(leftStack, 0);
                    twoCol.Children.Add(leftStack);

                    var rightStack = new StackPanel();
                    AddSectionGroup(rightStack, "IMAGE", imageProps, "BrushSuccess", topMargin: 0);
                    Grid.SetColumn(rightStack, 2);
                    twoCol.Children.Add(rightStack);

                    _tuningContentHost.Children.Add(twoCol);
                }
                else
                {
                    var allStack = new StackPanel();
                    double top = 0;
                    if (lensProps.Count > 0) { AddSectionGroup(allStack, "FOCUS & LENS", lensProps, "BrushAccent", top); top = 6; }
                    if (imageProps.Count > 0) { AddSectionGroup(allStack, "IMAGE", imageProps, "BrushSuccess", top); top = 6; }
                    if (moreProps.Count > 0) { AddSectionGroup(allStack, "MORE", moreProps, "BrushAccent", top); }
                    _tuningContentHost.Children.Add(allStack);
                }
                return;
            }

            var stack = new StackPanel();
            List<CameraPropertyState> targetProps;
            string accentKey;
            if (string.Equals(_activeTab, "Image", StringComparison.OrdinalIgnoreCase))
            {
                targetProps = imageProps;
                accentKey = "BrushSuccess";
            }
            else if (string.Equals(_activeTab, "More", StringComparison.OrdinalIgnoreCase))
            {
                targetProps = moreProps;
                accentKey = "BrushAccent";
            }
            else
            {
                targetProps = lensProps;
                accentKey = "BrushAccent";
            }

            if (targetProps.Count == 0)
            {
                stack.Children.Add(CreateInfoBox($"No {_activeTab} controls exposed by this camera."));
            }
            else
            {
                foreach (var prop in targetProps)
                {
                    stack.Children.Add(CreatePropertyRow(prop, accentKey));
                }

                // Subtle micro-hint on Lens tab when <= 3 controls are present (§3.3)
                if (string.Equals(_activeTab, "Lens", StringComparison.OrdinalIgnoreCase) && targetProps.Count <= 3)
                {
                    var hint = new TextBlock
                    {
                        Text = "Drag any Auto slider to take manual control · Double-click label to reset · Scroll wheel steps value.",
                        FontFamily = UiFont,
                        FontSize = 10.5,
                        TextWrapping = TextWrapping.Wrap,
                        LineHeight = 14.5,
                        Margin = new Thickness(2, 8, 2, 2),
                        Opacity = 0.85
                    };
                    BindRes(hint, TextBlock.ForegroundProperty, "BrushTextSecondary");
                    stack.Children.Add(hint);
                }
            }

            _tuningContentHost.Children.Add(stack);
        }

        private void AddSectionGroup(StackPanel host, string title, List<CameraPropertyState> props, string accentKey, double topMargin)
        {
            var hdr = new TextBlock
            {
                Text = title,
                FontFamily = UiFont,
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(1, topMargin, 0, 2)
            };
            BindRes(hdr, TextBlock.ForegroundProperty, accentKey);
            host.Children.Add(hdr);

            foreach (var prop in props)
            {
                host.Children.Add(CreatePropertyRow(prop, accentKey));
            }
        }

        private void UpdateTabVisuals()
        {
            foreach (var kv in _tabButtons)
            {
                string tabId = kv.Key;
                var (btn, lbl, _) = kv.Value;
                bool active = string.Equals(_activeTab, tabId, StringComparison.OrdinalIgnoreCase);
                string accentKey = tabId == "Image" ? "BrushSuccess" : "BrushAccent";
                string accentBgKey = tabId == "Image" ? "BrushSuccessBg" : "BrushAccentBg";

                if (active)
                {
                    BindRes(btn, Control.BackgroundProperty, accentBgKey);
                    BindRes(btn, Control.BorderBrushProperty, accentKey);
                    BindRes(lbl, TextBlock.ForegroundProperty, accentKey);
                    lbl.FontWeight = FontWeights.SemiBold;
                }
                else
                {
                    btn.Background = Brushes.Transparent;
                    btn.BorderBrush = Brushes.Transparent;
                    BindRes(lbl, TextBlock.ForegroundProperty, "BrushTextSecondary");
                    lbl.FontWeight = FontWeights.Medium;
                }
            }
        }

        private void UpdateTabIndicators()
        {
            if (_activeSnapshot == null)
            {
                foreach (var kv in _tabButtons) kv.Value.Dot.Visibility = Visibility.Collapsed;
                return;
            }

            int CountModified(PropertySection sec) =>
                _activeSnapshot.Properties.Count(p =>
                    p.Section == sec &&
                    !p.IsAuto &&
                    (p.Value != p.Default || p.DefaultAuto));

            SetTabDot("Lens", CountModified(PropertySection.FocusAndLens));
            SetTabDot("Image", CountModified(PropertySection.ImageBasics));
            SetTabDot("More", CountModified(PropertySection.More));
            SetTabDot("All", 0);
        }

        private void SetTabDot(string tabId, int count)
        {
            if (!_tabButtons.TryGetValue(tabId, out var tab)) return;
            tab.Dot.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
            tab.Btn.ToolTip = count > 0 ? $"{tabId} ({count} manual override{(count == 1 ? "" : "s")})" : tabId;
        }

        private Grid CreatePropertyRow(CameraPropertyState prop, string accentResKey)
        {
            // Spec §3.3: Ultra-compact 28 px row: 86 px Label | * Slider | 44 px Tabular Readout | 40 px Auto Pill
            var row = new Grid
            {
                Height = 28,
                Margin = new Thickness(0, 0.5, 0, 0.5),
                Background = Brushes.Transparent
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });

            // 1. Property Label (double-click to reset single property)
            var labelText = new TextBlock
            {
                Text = prop.Label,
                FontFamily = UiFont,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Cursor = Cursors.Hand,
                ToolTip = $"Double-click to reset {prop.Label} to default ({FormatValue(prop.Id, prop.Default)})"
            };
            BindRes(labelText, TextBlock.ForegroundProperty, "BrushTextPrimary");
            labelText.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2)
                {
                    ResetSingleProperty(prop.Id);
                    e.Handled = true;
                }
            };
            Grid.SetColumn(labelText, 0);
            row.Children.Add(labelText);

            // 2. Full-Band Touch & Mouse Slider
            var slider = CreateSlimSlider(accentResKey, height: 26, thumbVisualSize: 14);
            slider.Minimum = prop.Min;
            slider.Maximum = prop.Max;
            slider.TickFrequency = Math.Max(1, prop.Step);
            slider.SmallChange = Math.Max(1, prop.Step);
            slider.LargeChange = Math.Max(1, (prop.Max - prop.Min) / 10);
            slider.Value = Math.Clamp(prop.Value, prop.Min, prop.Max);
            slider.Opacity = prop.IsAuto ? 0.55 : 1.0;
            Grid.SetColumn(slider, 1);
            row.Children.Add(slider);

            // 3. Tabular Numeric Value Readout
            var valText = new TextBlock
            {
                Text = FormatValue(prop.Id, prop.Value),
                FontFamily = UiFont,
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 4, 0)
            };
            Typography.SetNumeralAlignment(valText, FontNumeralAlignment.Tabular);
            BindRes(valText, TextBlock.ForegroundProperty, "BrushTextSecondary");
            Grid.SetColumn(valText, 2);
            row.Children.Add(valText);

            // 4. Optional Auto Toggle Pill
            Button? autoBtn = null;
            TextBlock? autoLbl = null;
            if (prop.SupportsAuto)
            {
                autoLbl = new TextBlock
                {
                    Text = "Auto",
                    FontFamily = UiFont,
                    FontSize = 10,
                    FontWeight = prop.IsAuto ? FontWeights.SemiBold : FontWeights.Medium,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                autoBtn = CreateRoundedButton(autoLbl, cornerRadius: 5, padding: new Thickness(4, 0, 4, 0));
                autoBtn.Height = 21;
                autoBtn.Margin = new Thickness(2, 0, 0, 0);
                autoBtn.ToolTip = $"Toggle automatic {prop.Label.ToLowerInvariant()}";
                ApplyAutoButtonVisual(autoBtn, autoLbl, prop.IsAuto, accentResKey);

                Grid.SetColumn(autoBtn, 3);
                row.Children.Add(autoBtn);
            }

            var handle = new PropertyRowHandles
            {
                State = prop,
                Slider = slider,
                ValueText = valText,
                AutoBtn = autoBtn,
                AutoLabel = autoLbl,
                AccentResKey = accentResKey
            };
            _rowHandles[prop.Id] = handle;

            if (autoBtn != null && autoLbl != null)
            {
                autoBtn.Click += (_, _) =>
                {
                    if (_activeCamera == null) return;
                    var cur = handle.State;
                    bool nextAuto = !cur.IsAuto;
                    cur.IsAuto = nextAuto;
                    SyncPropertyValueIntoActiveSnapshot(cur.Id, cur.Value, nextAuto);
                    _activePresetName = null;
                    RebuildPresetChips();

                    ApplyAutoButtonVisual(autoBtn, autoLbl, nextAuto, accentResKey);
                    slider.Opacity = nextAuto ? 0.55 : 1.0;
                    UpdateTabIndicators();

                    _camera.SetPropertyAsync(_activeCamera.DevicePath, cur.Id, cur.Value, nextAuto);
                    ScheduleSaveLastCameraValues();
                    if (nextAuto)
                    {
                        _autoReadbackTimer.Stop();
                        _autoReadbackTimer.Start();
                    }
                };
            }

            // Mouse-wheel stepping on the row (§3.3): steps by Max(step, (max-min)/20), e.Handled = true
            row.PreviewMouseWheel += (_, e) =>
            {
                if (_activeCamera == null) return;
                var cur = handle.State;
                int wheelStep = Math.Max(cur.Step, (cur.Max - cur.Min) / 20);
                int delta = e.Delta > 0 ? wheelStep : -wheelStep;
                int target = Math.Clamp(cur.Value + delta, cur.Min, cur.Max);
                if (target != (int)Math.Round(slider.Value))
                {
                    slider.Value = target;
                }
                else if (cur.IsAuto)
                {
                    // Even if already at edge value, wheel interaction hands off from Auto to Manual
                    ApplyManualSliderChange(cur, target, slider, valText, autoBtn, autoLbl, accentResKey);
                }
                e.Handled = true;
            };

            slider.ValueChanged += (_, e) =>
            {
                if (_updatingUi || _activeCamera == null) return;
                var cur = handle.State;
                int newVal = Math.Clamp((int)Math.Round(e.NewValue), cur.Min, cur.Max);
                ApplyManualSliderChange(cur, newVal, slider, valText, autoBtn, autoLbl, accentResKey);
            };

            return row;
        }

        private void SyncPropertyValueIntoActiveSnapshot(CameraPropertyId propId, int value, bool isAuto)
        {
            if (_activeSnapshot == null) return;
            var live = _activeSnapshot.Properties.FirstOrDefault(p => p.Id == propId);
            if (live != null)
            {
                live.Value = value;
                live.IsAuto = isAuto;
            }
        }

        private void ApplyManualSliderChange(
            CameraPropertyState prop,
            int newVal,
            Slider slider,
            TextBlock valText,
            Button? autoBtn,
            TextBlock? autoLbl,
            string accentResKey)
        {
            if (_activeCamera == null) return;

            if (prop.IsAuto)
            {
                prop.IsAuto = false;
                slider.Opacity = 1.0;
                if (autoBtn != null && autoLbl != null)
                    ApplyAutoButtonVisual(autoBtn, autoLbl, false, accentResKey);
            }

            prop.Value = newVal;
            SyncPropertyValueIntoActiveSnapshot(prop.Id, newVal, isAuto: false);
            valText.Text = FormatValue(prop.Id, newVal);

            if (_activePresetName != null)
            {
                _activePresetName = null;
                RebuildPresetChips();
            }

            UpdateTabIndicators();
            _camera.SetPropertyAsync(_activeCamera.DevicePath, prop.Id, newVal, isAuto: false);
            ScheduleSaveLastCameraValues();
        }

        private void ResetSingleProperty(CameraPropertyId propId)
        {
            if (_activeCamera == null) return;
            var updated = _camera.ResetPropertyToDefault(_activeCamera.DevicePath, propId);
            if (updated == null) return;

            SyncSinglePropertyToSnapshotAndRow(updated);
            _activePresetName = null;
            RebuildPresetChips();
            UpdateTabIndicators();
            SaveLastCameraValuesNow();
            ShowToast($"{updated.Label} reset to default");
        }

        private void ResetActiveCamera()
        {
            if (_activeCamera == null) return;
            var snapshot = _camera.ResetAllToDefault(_activeCamera.DevicePath);
            if (snapshot == null) return;

            _activeSnapshot = snapshot;
            _activePresetName = null;
            SyncSnapshotToRows(snapshot);
            RebuildPresetChips();
            UpdateTabIndicators();
            SaveLastCameraValuesNow();
            ShowToast("Reset camera to hardware defaults");
        }

        private void SyncValuesFromHardware()
        {
            if (_activeCamera == null) return;
            var snapshot = _camera.GetCameraSnapshot(_activeCamera.DevicePath);
            if (snapshot == null) return;
            _activeSnapshot = snapshot;
            SyncSnapshotToRows(snapshot);
            UpdateTabIndicators();
            ScheduleSaveLastCameraValues();
        }

        private void ScheduleSaveLastCameraValues()
        {
            if (_activeCamera == null || _activeSnapshot == null || _activeSnapshot.Properties.Count == 0)
                return;
            _cameraValuesDirty = true;
            _saveCameraValuesTimer.Stop();
            _saveCameraValuesTimer.Start();
        }

        private void FlushPendingCameraValuesSave()
        {
            _saveCameraValuesTimer.Stop();
            if (!_cameraValuesDirty) return;
            _cameraValuesDirty = false;
            SaveLastCameraValuesNow();
        }

        private void SaveLastCameraValuesNow()
        {
            _saveCameraValuesTimer.Stop();
            _cameraValuesDirty = false;
            if (!CaptureActiveCameraValuesIntoSettings()) return;
            SettingsManager.Save(_settings);
        }

        private bool CaptureActiveCameraValuesIntoSettings()
        {
            if (_activeCamera == null || _activeSnapshot == null || _activeSnapshot.Properties.Count == 0)
                return false;

            var values = new Dictionary<string, PresetPropertyValue>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in _activeSnapshot.Properties)
            {
                values[p.Id.ToString()] = new PresetPropertyValue
                {
                    Value = p.Value,
                    IsAuto = p.IsAuto
                };
            }

            _settings.LastCameraValues[_activeCamera.DevicePath] = values;
            if (!string.IsNullOrWhiteSpace(_activePresetName))
                _settings.LastActivePresets[_activeCamera.DevicePath] = _activePresetName;
            else
                _settings.LastActivePresets.Remove(_activeCamera.DevicePath);

            return true;
        }

        private void SyncSinglePropertyToSnapshotAndRow(CameraPropertyState updated)
        {
            if (_activeSnapshot != null)
            {
                var existing = _activeSnapshot.Properties.FirstOrDefault(p => p.Id == updated.Id);
                if (existing != null)
                {
                    existing.Value = updated.Value;
                    existing.IsAuto = updated.IsAuto;
                }
            }
            ApplyUpdatedPropertyToRow(updated);
        }

        private void SyncSnapshotToRows(CameraSnapshot snapshot)
        {
            _updatingUi = true;
            try
            {
                foreach (var p in snapshot.Properties)
                {
                    ApplyUpdatedPropertyToRow(p);
                }
            }
            finally
            {
                _updatingUi = false;
            }
        }

        private void ApplyUpdatedPropertyToRow(CameraPropertyState p)
        {
            if (!_rowHandles.TryGetValue(p.Id, out var handle)) return;
            bool prev = _updatingUi;
            _updatingUi = true;
            try
            {
                // Rebind handle.State to the live CameraPropertyState inside _activeSnapshot
                // so subsequent slider/Auto edits always mutate _activeSnapshot rather than an orphaned copy.
                handle.State = p;
                handle.Slider.Value = Math.Clamp(p.Value, p.Min, p.Max);
                handle.Slider.Opacity = p.IsAuto ? 0.55 : 1.0;
                handle.ValueText.Text = FormatValue(p.Id, p.Value);
                if (handle.AutoBtn != null && handle.AutoLabel != null)
                {
                    ApplyAutoButtonVisual(handle.AutoBtn, handle.AutoLabel, p.IsAuto, handle.AccentResKey);
                }
            }
            finally
            {
                _updatingUi = prev;
            }
        }

        private static string FormatValue(CameraPropertyId id, int val)
        {
            if (id == CameraPropertyId.WhiteBalance && val >= 2000 && val <= 10000)
                return $"{val}K";
            return val.ToString(CultureInfo.InvariantCulture);
        }

        #endregion

        #region Presets, Floating Save Overlay & Undo Delete

        private List<CameraPreset> GetPresetsForActiveCamera()
        {
            if (_activeCamera == null) return new List<CameraPreset>();
            return _settings.Presets
                .Where(p => string.Equals(p.CameraKey, _activeCamera.DevicePath, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        private void OpenPresetPopover()
        {
            if (_activeCamera == null || _activeSnapshot == null || _activeSnapshot.Properties.Count == 0)
            {
                ShowToast("Select a camera with controls first");
                return;
            }

            _presetPopoverOpen = true;
            _presetNameInput.Text = string.Empty;
            _presetNamePlaceholder.Visibility = Visibility.Visible;
            _presetPopoverScrim.Visibility = Visibility.Visible;
            _presetPopover.Visibility = Visibility.Visible;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                _presetNameInput.Focus();
                Keyboard.Focus(_presetNameInput);
            });
        }

        private void ClosePresetPopover()
        {
            if (!_presetPopoverOpen) return;
            _presetPopoverOpen = false;
            _presetPopoverScrim.Visibility = Visibility.Collapsed;
            _presetPopover.Visibility = Visibility.Collapsed;
        }

        private void CommitSavePreset()
        {
            if (_activeCamera == null || _activeSnapshot == null) return;
            string name = (_presetNameInput.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                ShowToast("Enter a preset name");
                _presetNameInput.Focus();
                return;
            }
            if (name.Length > 24) name = name.Substring(0, 24).Trim();

            // Save ALL properties from _activeSnapshot (across all tabs, not just the active tab!)
            var values = new Dictionary<string, PresetPropertyValue>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in _activeSnapshot.Properties)
            {
                values[p.Id.ToString()] = new PresetPropertyValue
                {
                    Value = p.Value,
                    IsAuto = p.IsAuto
                };
            }

            var existing = _settings.Presets.FirstOrDefault(p =>
                string.Equals(p.CameraKey, _activeCamera.DevicePath, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

            if (existing != null)
            {
                existing.Values = values;
            }
            else
            {
                _settings.Presets.Add(new CameraPreset
                {
                    Name = name,
                    CameraKey = _activeCamera.DevicePath,
                    Values = values
                });
            }

            _activePresetName = name;
            CaptureActiveCameraValuesIntoSettings();
            SettingsManager.Save(_settings);
            ClosePresetPopover();
            RebuildPresetChips();
            ShowToast($"Saved preset \"{name}\"");
        }

        private void ApplyPresetByName(string name)
        {
            if (_activeCamera == null) return;
            var preset = _settings.Presets.FirstOrDefault(p =>
                string.Equals(p.CameraKey, _activeCamera.DevicePath, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            if (preset == null) return;

            _autoReadbackTimer.Stop();
            var updated = _camera.ApplyPreset(_activeCamera.DevicePath, preset);
            if (updated != null)
            {
                _activeSnapshot = updated;
                SyncSnapshotToRows(updated);
                UpdateTabIndicators();
            }

            _activePresetName = preset.Name;
            SaveLastCameraValuesNow();
            RebuildPresetChips();
            ShowToast($"Applied \"{preset.Name}\"");
        }

        private void DeletePreset(CameraPreset preset)
        {
            int idx = _settings.Presets.IndexOf(preset);
            if (idx < 0) return;

            _settings.Presets.RemoveAt(idx);
            if (string.Equals(_activePresetName, preset.Name, StringComparison.OrdinalIgnoreCase))
                _activePresetName = null;

            _pendingPresetUndo = (preset, idx);
            SettingsManager.Save(_settings);
            RebuildPresetChips();
            ShowToast($"Deleted \"{preset.Name}\"", canUndo: true);
        }

        private void UndoDeletePreset()
        {
            if (!_pendingPresetUndo.HasValue) return;
            var (preset, index) = _pendingPresetUndo.Value;
            _pendingPresetUndo = null;

            int insertAt = Math.Clamp(index, 0, _settings.Presets.Count);
            _settings.Presets.Insert(insertAt, preset);
            SettingsManager.Save(_settings);
            RebuildPresetChips();
            ShowToast($"Restored \"{preset.Name}\"");
        }

        private void RebuildPresetChips()
        {
            _presetsPanel.Children.Clear();
            var list = GetPresetsForActiveCamera();

            if (list.Count == 0)
            {
                var hint = new TextBlock
                {
                    Text = "No presets — tap + Save",
                    FontFamily = UiFont,
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(2, 0, 0, 0)
                };
                BindRes(hint, TextBlock.ForegroundProperty, "BrushTextSecondary");
                _presetsPanel.Children.Add(hint);
                return;
            }

            foreach (var preset in list)
            {
                bool active = string.Equals(_activePresetName, preset.Name, StringComparison.OrdinalIgnoreCase);
                var pill = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    BorderThickness = new Thickness(1),
                    Height = 22,
                    Margin = new Thickness(0, 1, 5, 1)
                };
                BindRes(pill, Border.BackgroundProperty, active ? "BrushAccentBg" : "BrushControlBg");
                BindRes(pill, Border.BorderBrushProperty, active ? "BrushAccent" : "BrushControlBorder");

                var inner = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

                var applyLbl = new TextBlock
                {
                    Text = preset.Name,
                    FontFamily = UiFont,
                    FontSize = 11,
                    FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium,
                    VerticalAlignment = VerticalAlignment.Center
                };
                BindRes(applyLbl, TextBlock.ForegroundProperty, active ? "BrushAccent" : "BrushTextPrimary");

                var applyBtn = CreateRoundedButton(applyLbl, cornerRadius: 5, padding: new Thickness(7, 0, 4, 0));
                applyBtn.Background = Brushes.Transparent;
                applyBtn.BorderThickness = new Thickness(0);
                applyBtn.Height = 20;
                string presetName = preset.Name;
                applyBtn.Click += (_, _) => ApplyPresetByName(presetName);

                var delLbl = new TextBlock
                {
                    Text = "×",
                    FontFamily = UiFont,
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Opacity = 0.72
                };
                BindRes(delLbl, TextBlock.ForegroundProperty, "BrushTextSecondary");

                var delBtn = CreateRoundedButton(delLbl, cornerRadius: 5, padding: new Thickness(3, 0, 6, 0));
                delBtn.Background = Brushes.Transparent;
                delBtn.BorderThickness = new Thickness(0);
                delBtn.Height = 20;
                delBtn.ToolTip = $"Delete preset \"{preset.Name}\"";
                delBtn.MouseEnter += (_, _) => delLbl.Opacity = 1.0;
                delBtn.MouseLeave += (_, _) => delLbl.Opacity = 0.72;
                var captured = preset;
                delBtn.Click += (_, _) => DeletePreset(captured);

                inner.Children.Add(applyBtn);
                inner.Children.Add(delBtn);
                pill.Child = inner;
                _presetsPanel.Children.Add(pill);
            }
        }

        #endregion

        #region Side-Docked Live Preview (§3.1)

        private void TogglePreview()
        {
            if (_isEmbeddedHost)
            {
                EmbeddedSideDrawerToggleRequested?.Invoke();
                return;
            }
            if (_previewOpen)
            {
                StopPreviewAnchored();
            }
            else
            {
                if (_activeCamera == null)
                {
                    ShowToast("No webcam selected");
                    return;
                }
                if (_settingsOpen) ToggleSettings();
                OpenPreviewAnchored();
            }
            UpdateHeaderButtonStates();
            UpdateStatusIndicator();
        }

        private void OpenPreviewAnchored()
        {
            double controlsScreenXBefore = double.NaN;
            WinRect oldWinRect = default;
            bool hasHwndRect = _hwnd != IntPtr.Zero && GetWindowRect(_hwnd, out oldWinRect);
            if (_controlsCard.ActualWidth > 0 && PresentationSource.FromVisual(_controlsCard) != null)
            {
                try { controlsScreenXBefore = _controlsCard.PointToScreen(new Point(0, 0)).X; }
                catch { }
            }

            // Decide sidecar dock side based on active monitor work area (§3.1)
            bool placeOnLeft = true;
            var dpi = VisualTreeHelper.GetDpi(this);
            double dpiX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
            double uiScale = Math.Max(0.85, _currentScalePercent / 100.0);
            int expectedExtraPx = (int)Math.Round((_previewWidthDip + PreviewGapDip) * uiScale * dpiX);

            if (hasHwndRect && TryGetCurrentMonitorInfo(out MonitorInfoEx mi))
            {
                int spaceLeft = oldWinRect.Left - mi.rcWork.Left;
                int spaceRight = mi.rcWork.Right - oldWinRect.Right;

                if (spaceLeft >= expectedExtraPx)
                {
                    placeOnLeft = true;
                }
                else if (spaceRight >= expectedExtraPx)
                {
                    placeOnLeft = false;
                }
                else
                {
                    placeOnLeft = spaceLeft >= spaceRight;
                }
            }

            _previewOpen = true;
            _previewOnLeft = placeOnLeft;

            if (placeOnLeft)
            {
                Grid.SetColumn(_previewDrawerHost, 0);
                Grid.SetColumn(_controlsCardHost, 2);
                _previewOuterResizeThumb.HorizontalAlignment = HorizontalAlignment.Left;
            }
            else
            {
                Grid.SetColumn(_controlsCardHost, 0);
                Grid.SetColumn(_previewDrawerHost, 2);
                _previewOuterResizeThumb.HorizontalAlignment = HorizontalAlignment.Right;
            }

            _shellGapCol.Width = new GridLength(PreviewGapDip);
            _previewDrawer.Width = _previewWidthDip;
            _previewDrawerHost.Visibility = Visibility.Visible;

            UpdateLayout();

            // Atomically shift window left by added preview width so _controlsCard stays at exact same pixel X!
            if (hasHwndRect && placeOnLeft && GetWindowRect(_hwnd, out WinRect newWinRect))
            {
                int oldW = oldWinRect.Right - oldWinRect.Left;
                int newW = newWinRect.Right - newWinRect.Left;
                int addedPx = newW > oldW ? (newW - oldW) : expectedExtraPx;
                int targetX = oldWinRect.Left - addedPx;
                if (TryGetCurrentMonitorInfo(out MonitorInfoEx mi2))
                {
                    targetX = Math.Max(mi2.rcWork.Left, targetX);
                }
                SetWindowPos(_hwnd, IntPtr.Zero, targetX, oldWinRect.Top, 0, 0,
                    SwpNoSize | SwpNoZOrder | SwpNoActivate);
            }

            // Second-pass pixel verification after WPF completes layout pass
            if (!double.IsNaN(controlsScreenXBefore))
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
                {
                    CorrectControlsAnchorDrift(controlsScreenXBefore);
                });
            }

            StartPreviewForActiveCamera();
        }

        private void StopPreviewAnchored()
        {
            double controlsScreenXBefore = double.NaN;
            WinRect oldWinRect = default;
            bool hasHwndRect = _hwnd != IntPtr.Zero && GetWindowRect(_hwnd, out oldWinRect);
            bool wasOnLeft = _previewOnLeft;
            if (_controlsCard.ActualWidth > 0 && PresentationSource.FromVisual(_controlsCard) != null)
            {
                try { controlsScreenXBefore = _controlsCard.PointToScreen(new Point(0, 0)).X; }
                catch { }
            }

            var dpi = VisualTreeHelper.GetDpi(this);
            double dpiX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
            double uiScale = Math.Max(0.85, _currentScalePercent / 100.0);
            int expectedRemovedPx = (int)Math.Round((_previewWidthDip + PreviewGapDip) * uiScale * dpiX);

            StopPreviewInternal();

            UpdateLayout();

            if (hasHwndRect && wasOnLeft && GetWindowRect(_hwnd, out WinRect newWinRect))
            {
                int oldW = oldWinRect.Right - oldWinRect.Left;
                int newW = newWinRect.Right - newWinRect.Left;
                int removedPx = oldW > newW ? (oldW - newW) : expectedRemovedPx;
                int targetX = oldWinRect.Left + removedPx;
                SetWindowPos(_hwnd, IntPtr.Zero, targetX, oldWinRect.Top, 0, 0,
                    SwpNoSize | SwpNoZOrder | SwpNoActivate);
            }

            if (!double.IsNaN(controlsScreenXBefore))
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
                {
                    CorrectControlsAnchorDrift(controlsScreenXBefore);
                    ClampToCurrentMonitorWorkArea();
                });
            }
        }

        private void CorrectControlsAnchorDrift(double desiredControlsScreenX)
        {
            if (_hwnd == IntPtr.Zero || !IsVisible || _controlsCard.ActualWidth <= 0) return;
            try
            {
                double currentX = _controlsCard.PointToScreen(new Point(0, 0)).X;
                int driftPx = (int)Math.Round(currentX - desiredControlsScreenX);
                if (driftPx != 0 && GetWindowRect(_hwnd, out WinRect wr) && TryGetCurrentMonitorInfo(out MonitorInfoEx mi))
                {
                    int w = wr.Right - wr.Left;
                    int newLeft = wr.Left - driftPx;
                    // Only apply anchor correction if it stays inside work area
                    if (newLeft >= mi.rcWork.Left && newLeft + w <= mi.rcWork.Right)
                    {
                        SetWindowPos(_hwnd, IntPtr.Zero, newLeft, wr.Top, 0, 0,
                            SwpNoSize | SwpNoZOrder | SwpNoActivate);
                    }
                }
            }
            catch { }
        }

        private void StartPreviewForActiveCamera()
        {
            if (_activeCamera == null)
            {
                _previewStatusText.Text = "No webcam selected";
                _previewStatusText.Visibility = Visibility.Visible;
                return;
            }
            _previewImage.Source = null;
            _previewBitmap = null;
            _previewCamBadgeText.Text = GetCameraAlias(_activeCamera);
            _previewStatusText.Text = "Starting live preview...";
            _previewStatusText.Visibility = Visibility.Visible;
            _previewResText.Text = "LIVE";
            _tray?.SetPreviewActive(true);
            _preview.Start(_activeCamera.DevicePath, _activeCamera.FriendlyName);
            if (_isEmbeddedHost)
            {
                EmbeddedBadgeChanged?.Invoke(1, "LIVE", $"Live preview active ({GetCameraAlias(_activeCamera)})", false);
            }
        }

        private void StopPreviewInternal()
        {
            _previewOpen = false;
            _preview.Stop();
            _tray?.SetPreviewActive(false);
            if (_isEmbeddedHost)
            {
                EmbeddedBadgeChanged?.Invoke(_activeCamera != null ? 1 : 0, null, _activeCamera != null ? GetCameraAlias(_activeCamera) : "No camera", false);
            }
            if (_previewDrawerHost != null) _previewDrawerHost.Visibility = Visibility.Collapsed;
            if (_shellGapCol != null) _shellGapCol.Width = new GridLength(0);
            if (_controlsCardHost != null) Grid.SetColumn(_controlsCardHost, 0);
            if (_previewImage != null) _previewImage.Source = null;
            _previewBitmap = null;
        }

        private void TogglePreviewCrop()
        {
            _settings.PreviewFillCrop = !_settings.PreviewFillCrop;
            _previewImage.Stretch = _settings.PreviewFillCrop ? Stretch.UniformToFill : Stretch.Uniform;
            _previewCropLabel.Text = _settings.PreviewFillCrop ? "Fill" : "Fit";
            SettingsManager.Save(_settings);
        }

        private void ToggleMirrorPreview(bool showToast)
        {
            SetMirrorPreview(!_settings.MirrorPreview, showToast);
        }

        private void SetMirrorPreview(bool mirror, bool showToast)
        {
            _settings.MirrorPreview = mirror;
            if (_previewMirrorTransform != null) _previewMirrorTransform.ScaleX = mirror ? -1 : 1;
            UpdatePreviewMirrorButtonVisual();
            if (_chkMirror != null)
            {
                _updatingUi = true;
                try { _chkMirror.IsChecked = mirror; }
                finally { _updatingUi = false; }
            }
            SettingsManager.Save(_settings);
            if (showToast) ShowToast(mirror ? "Preview mirrored" : "Preview unmirrored");
        }

        private void UpdatePreviewMirrorButtonVisual()
        {
            if (_previewMirrorBtn == null || _previewMirrorLabel == null) return;
            if (_settings.MirrorPreview)
            {
                _previewMirrorBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(255, 96, 205, 255));
                _previewMirrorLabel.Foreground = new SolidColorBrush(Color.FromArgb(255, 96, 205, 255));
            }
            else
            {
                _previewMirrorBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(56, 255, 255, 255));
                _previewMirrorLabel.Foreground = new SolidColorBrush(Color.FromArgb(238, 238, 241, 247));
            }
        }

        private void OnPreviewFrameArrived(MediaFoundationPreview.FrameData frame)
        {
            Volatile.Write(ref _latestFrame, frame);
            if (Interlocked.Exchange(ref _frameDispatchPending, 1) == 0)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Render, RenderLatestFrame);
            }
        }

        private void RenderLatestFrame()
        {
            Interlocked.Exchange(ref _frameDispatchPending, 0);
            if (!_previewOpen) return;

            var frame = Volatile.Read(ref _latestFrame);
            if (frame == null || frame.Width <= 0 || frame.Height <= 0) return;

            try
            {
                if (_previewBitmap == null ||
                    _previewBitmap.PixelWidth != frame.Width ||
                    _previewBitmap.PixelHeight != frame.Height)
                {
                    _previewBitmap = new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr32, null);
                    _previewImage.Source = _previewBitmap;
                    _previewResText.Text = $"{frame.Width}×{frame.Height}";
                }

                _previewBitmap.WritePixels(
                    new Int32Rect(0, 0, frame.Width, frame.Height),
                    frame.BgraPixels,
                    frame.Stride,
                    0);

                if (_previewStatusText.Visibility != Visibility.Collapsed)
                    _previewStatusText.Visibility = Visibility.Collapsed;
            }
            catch { }
        }

        #endregion

        #region Settings Subview, Camera Drag-Reorder & Aliases (§4)

        private void LockHeightToMainView()
        {
            if (_customHeightDip.HasValue)
            {
                _lockedSubViewHeight = double.NaN;
                _settingsScroll.Height = double.NaN;
                _settingsScroll.ScrollToTop();
                return;
            }

            if (double.IsNaN(_lockedSubViewHeight))
            {
                double currentMain = _mainView.ActualHeight > 0 ? _mainView.ActualHeight : 254.0;
                _lockedSubViewHeight = Math.Max(200.0, currentMain);
            }
            _settingsScroll.Height = _lockedSubViewHeight;
            _settingsScroll.ScrollToTop();
        }

        private void ReleaseSubViewHeightLock()
        {
            _lockedSubViewHeight = double.NaN;
            _settingsScroll.Height = double.NaN;
        }

        private void ToggleSettings()
        {
            ClosePresetPopover();
            if (_isEmbeddedHost)
            {
                FlushPendingAliasSave(rebuildMainChips: true);
                EmbeddedCloseSettingsRequested?.Invoke();
                return;
            }
            _settingsOpen = !_settingsOpen;
            if (_settingsOpen)
            {
                LockHeightToMainView();
                _updatingUi = true;
                try
                {
                    _chkRestoreValues.IsChecked = _settings.RestoreLastCameraValues;
                    _chkMirror.IsChecked = _settings.MirrorPreview;
                    _chkStartup.IsChecked = SettingsManager.IsStartWithWindowsEnabled();
                    _chkHotkeys.IsChecked = _settings.HotkeysEnabled;
                }
                finally
                {
                    _updatingUi = false;
                }
                UpdateThemeButtonsUi();
                UpdateScaleUi();
                RebuildSettingsCameraList();
                _mainView.Visibility = Visibility.Collapsed;
                _settingsScroll.Visibility = Visibility.Visible;
            }
            else
            {
                FlushPendingAliasSave(rebuildMainChips: true);
                _settingsScroll.Visibility = Visibility.Collapsed;
                _mainView.Visibility = Visibility.Visible;
                ReleaseSubViewHeightLock();
            }
            UpdateHeaderButtonStates();
        }

        private void RebuildSettingsCameraList()
        {
            if (_settingsCamerasPanel == null) return;
            _settingsCamerasPanel.Children.Clear();

            int shownCount = _allCameras.Count(c => !_settings.HiddenCameraPaths.Contains(c.DevicePath, StringComparer.OrdinalIgnoreCase));
            if (_settingsCameraCountText != null)
            {
                _settingsCameraCountText.Text = $"{shownCount}/{_allCameras.Count} shown";
            }

            if (_allCameras.Count == 0)
            {
                _settingsCamerasPanel.Children.Add(CreateInfoBox("No cameras detected."));
                return;
            }

            foreach (var cam in _allCameras)
            {
                var rowContainer = new Border
                {
                    CornerRadius = new CornerRadius(7),
                    BorderThickness = new Thickness(1),
                    BorderBrush = Brushes.Transparent,
                    Background = Brushes.Transparent,
                    Padding = new Thickness(2, 3, 2, 3),
                    Margin = new Thickness(0, 1, 0, 1)
                };

                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // ⋮⋮ drag handle
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // visibility checkbox
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // name + subtitle
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) }); // alias box

                // 1. Unified mouse + touch drag handle (⋮⋮)
                var handleTxt = new TextBlock
                {
                    Text = "⋮⋮",
                    FontFamily = UiFont,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                BindRes(handleTxt, TextBlock.ForegroundProperty, "BrushTextSecondary");
                var dragHandle = new Border
                {
                    Background = Brushes.Transparent,
                    Padding = new Thickness(3, 4, 6, 4),
                    Cursor = Cursors.SizeNS,
                    ToolTip = "Drag with mouse or finger to reorder camera chips",
                    Child = handleTxt
                };
                Grid.SetColumn(dragHandle, 0);
                row.Children.Add(dragHandle);

                // 2. Fluent Cyan Accent Visibility Checkbox (enforces >= 1 visible camera)
                bool isVisible = !_settings.HiddenCameraPaths.Contains(cam.DevicePath, StringComparer.OrdinalIgnoreCase);
                var chk = new CheckBox
                {
                    IsChecked = isVisible,
                    VerticalAlignment = VerticalAlignment.Center,
                    Cursor = Cursors.Hand,
                    FocusVisualStyle = KeyboardFocusStyle,
                    ToolTip = isVisible ? "Hide camera chip" : "Show camera chip",
                    Template = CreateFluentCheckBoxTemplate("BrushAccent")
                };

                // 3. Full FriendlyName + metadata subtitle
                var nameCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
                var fullName = new TextBlock
                {
                    Text = cam.FriendlyName,
                    FontFamily = UiFont,
                    FontSize = 11.5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    ToolTip = cam.FriendlyName,
                    TextDecorations = isVisible ? null : TextDecorations.Strikethrough
                };
                BindRes(fullName, TextBlock.ForegroundProperty, isVisible ? "BrushTextPrimary" : "BrushTextSecondary");

                var sub = new TextBlock
                {
                    Text = cam.IsLikelyIrCamera
                        ? $"IR sensor · {cam.SupportedControlCount} controls"
                        : $"{cam.SupportedControlCount} controls",
                    FontFamily = UiFont,
                    FontSize = 10
                };
                BindRes(sub, TextBlock.ForegroundProperty, "BrushTextSecondary");
                nameCol.Children.Add(fullName);
                nameCol.Children.Add(sub);

                string path = cam.DevicePath;
                chk.Click += (_, _) =>
                {
                    bool wantVisible = chk.IsChecked == true;
                    if (!wantVisible)
                    {
                        int currentVisible = _allCameras.Count(c =>
                            !_settings.HiddenCameraPaths.Contains(c.DevicePath, StringComparer.OrdinalIgnoreCase));
                        if (currentVisible <= 1)
                        {
                            chk.IsChecked = true;
                            ShowToast("At least one camera must stay visible");
                            return;
                        }
                        if (!_settings.HiddenCameraPaths.Contains(path, StringComparer.OrdinalIgnoreCase))
                            _settings.HiddenCameraPaths.Add(path);
                    }
                    else
                    {
                        _settings.HiddenCameraPaths.RemoveAll(x => string.Equals(x, path, StringComparison.OrdinalIgnoreCase));
                    }

                    SettingsManager.Save(_settings);
                    RebuildCameraChips();
                    RebuildSettingsCameraList();
                };

                Grid.SetColumn(chk, 1);
                row.Children.Add(chk);
                Grid.SetColumn(nameCol, 2);
                row.Children.Add(nameCol);

                // 4. Compact editable Alias TextBox (78 px wide, MaxLength 16)
                var aliasFrame = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    BorderThickness = new Thickness(1),
                    VerticalAlignment = VerticalAlignment.Center,
                    Padding = new Thickness(4, 0, 4, 0)
                };
                BindRes(aliasFrame, Border.BackgroundProperty, "BrushSectionBg");
                BindRes(aliasFrame, Border.BorderBrushProperty, "BrushControlBorder");

                var aliasBox = new TextBox
                {
                    Text = GetCameraAlias(cam),
                    FontFamily = UiFont,
                    FontSize = 11,
                    FontWeight = FontWeights.Medium,
                    TextAlignment = TextAlignment.Center,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(0, 3.5, 0, 3.5),
                    VerticalContentAlignment = VerticalAlignment.Center,
                    MaxLength = 16,
                    ToolTip = "Short camera chip alias"
                };
                BindRes(aliasBox, Control.ForegroundProperty, "BrushTextPrimary");
                BindRes(aliasBox, TextBoxBase.CaretBrushProperty, "BrushAccent");
                aliasBox.GotKeyboardFocus += (_, _) => BindRes(aliasFrame, Border.BorderBrushProperty, "BrushAccent");
                aliasBox.LostKeyboardFocus += (_, _) =>
                {
                    BindRes(aliasFrame, Border.BorderBrushProperty, "BrushControlBorder");
                    FlushPendingAliasSave(rebuildMainChips: true);
                };
                aliasBox.TextChanged += (_, _) =>
                {
                    string val = aliasBox.Text.Trim();
                    if (string.IsNullOrWhiteSpace(val))
                        _settings.CameraAliases.Remove(path);
                    else
                        _settings.CameraAliases[path] = val;

                    if (_activeCamera != null && string.Equals(_activeCamera.DevicePath, path, StringComparison.OrdinalIgnoreCase))
                    {
                        _previewCamBadgeText.Text = GetCameraAlias(_activeCamera);
                    }
                    ScheduleAliasSave();
                };

                aliasFrame.Child = aliasBox;
                Grid.SetColumn(aliasFrame, 3);
                row.Children.Add(aliasFrame);

                rowContainer.Child = row;
                WireDragReorderHandle(
                    dragHandle,
                    _settingsCamerasPanel,
                    rowContainer,
                    "BrushAccent",
                    onCommit: CommitCameraReorder,
                    onRestoreStyle: () =>
                    {
                        rowContainer.BorderBrush = Brushes.Transparent;
                        rowContainer.Background = Brushes.Transparent;
                    },
                    highlightBg: true);

                _settingsCamerasPanel.Children.Add(rowContainer);
            }
        }

        private void CommitCameraReorder(int fromIdx, int toIdx)
        {
            if (fromIdx < 0 || fromIdx >= _allCameras.Count || toIdx < 0 || toIdx >= _allCameras.Count || fromIdx == toIdx)
                return;

            var moved = _allCameras[fromIdx];
            _allCameras.RemoveAt(fromIdx);
            _allCameras.Insert(toIdx, moved);

            _settings.CameraOrder = _allCameras.Select(c => c.DevicePath).ToList();
            SettingsManager.Save(_settings);

            RebuildCameraChips();
            RebuildSettingsCameraList();
            ShowToast("Camera order updated");
        }

        private void ScheduleAliasSave()
        {
            _aliasEditDirty = true;
            if (_aliasSaveTimer == null)
            {
                _aliasSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                _aliasSaveTimer.Tick += (_, _) => FlushPendingAliasSave(rebuildMainChips: true);
            }
            _aliasSaveTimer.Stop();
            _aliasSaveTimer.Start();
        }

        private void FlushPendingAliasSave(bool rebuildMainChips)
        {
            _aliasSaveTimer?.Stop();
            if (!_aliasEditDirty) return;
            _aliasEditDirty = false;
            SettingsManager.Save(_settings);
            if (rebuildMainChips)
            {
                RebuildCameraChips();
            }
        }

        private void WireDragReorderHandle(
            Border dragHandle,
            StackPanel hostPanel,
            Border itemContainer,
            string accentResKey,
            Action<int, int> onCommit,
            Action onRestoreStyle,
            bool highlightBg)
        {
            DisableTouchGestures(dragHandle);

            void BeginDrag(double startY, TouchDevice? touchDevice)
            {
                int startIdx = hostPanel.Children.IndexOf(itemContainer);
                if (startIdx < 0 || hostPanel.Children.Count <= 1) return;

                _settingsScroll.PanningMode = PanningMode.None;

                int count = hostPanel.Children.Count;
                var mids = new double[count];
                double yAccum = 0;
                double draggedH = itemContainer.ActualHeight + itemContainer.Margin.Top + itemContainer.Margin.Bottom;
                double itemTop = 0;
                for (int i = 0; i < count; i++)
                {
                    if (hostPanel.Children[i] is FrameworkElement child)
                    {
                        double h = child.ActualHeight + child.Margin.Top + child.Margin.Bottom;
                        if (i == startIdx) itemTop = yAccum;
                        mids[i] = yAccum + (h / 2.0);
                        yAccum += h;
                    }
                }

                var session = new DragReorderSession
                {
                    Panel = hostPanel,
                    DraggedItem = itemContainer,
                    Handle = dragHandle,
                    StartIndex = startIdx,
                    TargetIndex = startIdx,
                    StartY = startY,
                    DraggedHeight = draggedH,
                    SlotMids = mids,
                    MinDy = -itemTop - 6,
                    MaxDy = Math.Max(6, (yAccum - (itemTop + draggedH)) + 6),
                    OnCommit = onCommit,
                    OnRestoreStyle = onRestoreStyle
                };

                _activeDrag = session;
                BindRes(itemContainer, Border.BorderBrushProperty, accentResKey);
                if (highlightBg) BindRes(itemContainer, Border.BackgroundProperty, "BrushSectionBg");
                Panel.SetZIndex(itemContainer, 100);
                itemContainer.RenderTransform = session.DragTransform;

                if (touchDevice != null) dragHandle.CaptureTouch(touchDevice);
                else dragHandle.CaptureMouse();
            }

            dragHandle.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (e.StylusDevice != null) return;
                BeginDrag(e.GetPosition(hostPanel).Y, touchDevice: null);
                e.Handled = true;
            };
            dragHandle.PreviewMouseMove += (_, e) =>
            {
                if (_activeDrag?.DraggedItem == itemContainer && dragHandle.IsMouseCaptured)
                {
                    UpdateDragSession(e.GetPosition(hostPanel).Y);
                    e.Handled = true;
                }
            };
            dragHandle.PreviewMouseLeftButtonUp += (_, e) =>
            {
                if (_activeDrag?.DraggedItem == itemContainer)
                {
                    FinishDragSession();
                    e.Handled = true;
                }
            };
            dragHandle.LostMouseCapture += (_, _) =>
            {
                if (_activeDrag?.DraggedItem == itemContainer) FinishDragSession();
            };

            dragHandle.PreviewTouchDown += (_, e) =>
            {
                BeginDrag(e.GetTouchPoint(hostPanel).Position.Y, e.TouchDevice);
                e.Handled = true;
            };
            dragHandle.PreviewTouchMove += (_, e) =>
            {
                if (_activeDrag?.DraggedItem == itemContainer)
                {
                    UpdateDragSession(e.GetTouchPoint(hostPanel).Position.Y);
                    e.Handled = true;
                }
            };
            dragHandle.PreviewTouchUp += (_, e) =>
            {
                if (_activeDrag?.DraggedItem == itemContainer)
                {
                    dragHandle.ReleaseTouchCapture(e.TouchDevice);
                    FinishDragSession();
                    e.Handled = true;
                }
            };
            dragHandle.LostTouchCapture += (_, _) =>
            {
                if (_activeDrag?.DraggedItem == itemContainer) FinishDragSession();
            };
        }

        private void UpdateDragSession(double currentYInPanel)
        {
            var s = _activeDrag;
            if (s == null) return;

            double dy = Math.Clamp(currentYInPanel - s.StartY, s.MinDy, s.MaxDy);
            s.DragTransform.Y = dy;

            double draggedMid = s.SlotMids[s.StartIndex] + dy;
            int target = s.StartIndex;
            if (dy > 0)
            {
                for (int i = s.StartIndex + 1; i < s.SlotMids.Length; i++)
                {
                    if (draggedMid > s.SlotMids[i]) target = i;
                }
            }
            else if (dy < 0)
            {
                for (int i = s.StartIndex - 1; i >= 0; i--)
                {
                    if (draggedMid < s.SlotMids[i]) target = i;
                }
            }

            if (target != s.TargetIndex)
            {
                s.TargetIndex = target;
                for (int i = 0; i < s.Panel.Children.Count; i++)
                {
                    if (i == s.StartIndex) continue;
                    if (s.Panel.Children[i] is UIElement sibling)
                    {
                        double shift = 0;
                        if (target > s.StartIndex && i > s.StartIndex && i <= target)
                            shift = -s.DraggedHeight;
                        else if (target < s.StartIndex && i >= target && i < s.StartIndex)
                            shift = s.DraggedHeight;

                        if (sibling.RenderTransform is TranslateTransform tt) tt.Y = shift;
                        else sibling.RenderTransform = new TranslateTransform(0, shift);
                    }
                }
            }
        }

        private void FinishDragSession()
        {
            var s = _activeDrag;
            if (s == null) return;
            _activeDrag = null;

            _settingsScroll.PanningMode = PanningMode.VerticalOnly;

            for (int i = 0; i < s.Panel.Children.Count; i++)
            {
                if (s.Panel.Children[i] is UIElement child)
                {
                    child.RenderTransform = null;
                    Panel.SetZIndex(child, 0);
                }
            }

            s.OnRestoreStyle();
            if (s.Handle.IsMouseCaptured) s.Handle.ReleaseMouseCapture();

            if (s.TargetIndex != s.StartIndex)
            {
                s.OnCommit(s.StartIndex, s.TargetIndex);
            }
        }

        #endregion

        #region Free 2-Axis Resizing (§2.1)

        private void AttachControlCardResizeGrips(Grid host)
        {
            // 4 Edges (7 DIP thick, inset 12 DIP from corners)
            AddControlCardThumb(host, ResizeEdge.Left, Cursors.SizeWE, width: 7, height: double.NaN,
                HorizontalAlignment.Left, VerticalAlignment.Stretch, new Thickness(0, 12, 0, 12));
            AddControlCardThumb(host, ResizeEdge.Right, Cursors.SizeWE, width: 7, height: double.NaN,
                HorizontalAlignment.Right, VerticalAlignment.Stretch, new Thickness(0, 12, 0, 12));
            AddControlCardThumb(host, ResizeEdge.Top, Cursors.SizeNS, width: double.NaN, height: 7,
                HorizontalAlignment.Stretch, VerticalAlignment.Top, new Thickness(12, 0, 12, 0));
            AddControlCardThumb(host, ResizeEdge.Bottom, Cursors.SizeNS, width: double.NaN, height: 7,
                HorizontalAlignment.Stretch, VerticalAlignment.Bottom, new Thickness(12, 0, 12, 0),
                allowDoubleClickAutoFit: true);

            // 4 Corners (12x12 DIP)
            AddControlCardThumb(host, ResizeEdge.Left | ResizeEdge.Top, Cursors.SizeNWSE, width: 12, height: 12,
                HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(0));
            AddControlCardThumb(host, ResizeEdge.Right | ResizeEdge.Top, Cursors.SizeNESW, width: 12, height: 12,
                HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0));
            AddControlCardThumb(host, ResizeEdge.Left | ResizeEdge.Bottom, Cursors.SizeNESW, width: 12, height: 12,
                HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(0));
            AddControlCardThumb(host, ResizeEdge.Right | ResizeEdge.Bottom, Cursors.SizeNWSE, width: 12, height: 12,
                HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0),
                allowDoubleClickAutoFit: true, highlightCornerVisual: true);
        }

        private void AddControlCardThumb(
            Grid host,
            ResizeEdge edges,
            Cursor cursor,
            double width,
            double height,
            HorizontalAlignment hAlign,
            VerticalAlignment vAlign,
            Thickness margin,
            bool allowDoubleClickAutoFit = false,
            bool highlightCornerVisual = false)
        {
            string? tooltip = allowDoubleClickAutoFit
                ? "Drag to resize · Double-click to reset height to Auto-fit"
                : null;
            var thumb = CreateResizeThumb(edges, cursor, width, height, hAlign, vAlign, margin, tooltip, allowDoubleClickAutoFit, highlightCornerVisual);
            Panel.SetZIndex(thumb, 30);
            host.Children.Add(thumb);
            _resizeThumbs.Add(thumb);
        }

        private Thumb CreateResizeThumb(
            ResizeEdge edges,
            Cursor cursor,
            double width,
            double height,
            HorizontalAlignment hAlign,
            VerticalAlignment vAlign,
            Thickness margin,
            string? tooltip = null,
            bool allowDoubleClickAutoFit = false,
            bool highlightCornerVisual = false)
        {
            const string thumbXaml =
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Thumb'>" +
                "  <Border Background='Transparent'/>" +
                "</ControlTemplate>";

            var thumb = new Thumb
            {
                Cursor = cursor,
                HorizontalAlignment = hAlign,
                VerticalAlignment = vAlign,
                Margin = margin,
                Focusable = false,
                Template = (ControlTemplate)XamlReader.Parse(thumbXaml)
            };
            if (!double.IsNaN(width)) thumb.Width = width;
            if (!double.IsNaN(height)) thumb.Height = height;
            if (!string.IsNullOrEmpty(tooltip)) thumb.ToolTip = tooltip;

            DisableTouchGestures(thumb);

            if (highlightCornerVisual)
            {
                thumb.MouseEnter += (_, _) =>
                {
                    if (!_isResizing && _resizeGripVisual != null)
                    {
                        _resizeGripVisual.Opacity = 1.0;
                        BindRes(_resizeGripVisual, Shape.StrokeProperty, "BrushAccent");
                    }
                };
                thumb.MouseLeave += (_, _) =>
                {
                    if (!_isResizing && _resizeGripVisual != null)
                    {
                        _resizeGripVisual.Opacity = 0.5;
                        BindRes(_resizeGripVisual, Shape.StrokeProperty, "BrushTextSecondary");
                    }
                };
            }

            if (allowDoubleClickAutoFit)
            {
                thumb.PreviewMouseLeftButtonDown += (_, e) =>
                {
                    if (e.ClickCount == 2)
                    {
                        ResetHeightToAutoFit(showToast: true);
                        e.Handled = true;
                    }
                };
            }

            thumb.DragStarted += (_, _) => OnResizeDragStarted(edges);
            thumb.DragDelta += (_, _) => OnResizeDragDelta();
            thumb.DragCompleted += (_, _) => OnResizeDragCompleted();
            return thumb;
        }

        private void OnResizeDragStarted(ResizeEdge edges)
        {
            if (_hwnd == IntPtr.Zero) return;
            if (!GetCursorPos(out WinPoint cursorPx)) return;
            if (!GetWindowRect(_hwnd, out WinRect startRect)) return;

            WinRect workRect;
            if (TryGetCurrentMonitorInfo(out MonitorInfoEx mi))
            {
                workRect = mi.rcWork;
            }
            else
            {
                var dpiFallback = VisualTreeHelper.GetDpi(this);
                Rect wa = SystemParameters.WorkArea;
                workRect = new WinRect
                {
                    Left = (int)Math.Round(wa.Left * dpiFallback.DpiScaleX),
                    Top = (int)Math.Round(wa.Top * dpiFallback.DpiScaleY),
                    Right = (int)Math.Round(wa.Right * dpiFallback.DpiScaleX),
                    Bottom = (int)Math.Round(wa.Bottom * dpiFallback.DpiScaleY)
                };
            }

            var dpi = VisualTreeHelper.GetDpi(this);
            double dpiX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
            double dpiY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
            double uiScale = Math.Max(0.85, _currentScalePercent / 100.0);

            double startW = _controlsCard.ActualWidth > 0 ? _controlsCard.ActualWidth : _widthDip;
            double startH = _controlsCard.ActualHeight > 0 ? _controlsCard.ActualHeight : (_customHeightDip ?? 318.0);
            double startPW = _previewDrawer.ActualWidth > 0 ? _previewDrawer.ActualWidth : _previewWidthDip;

            _activeResize = new ResizeDragSession
            {
                Edges = edges,
                StartCursorPx = cursorPx,
                StartRectPx = startRect,
                WorkAreaPx = workRect,
                StartWidthDip = startW,
                StartHeightDip = startH,
                StartPreviewWidthDip = startPW,
                DpiScaleX = dpiX,
                DpiScaleY = dpiY,
                UiScale = uiScale
            };

            _isResizing = true;
            if (edges == ResizeEdge.PreviewOuter)
            {
                BindRes(_previewDrawer, Border.BorderBrushProperty, "BrushAccent");
            }
            else
            {
                BindRes(_controlsCard, Border.BorderBrushProperty, "BrushAccent");
                if (_resizeGripVisual != null)
                {
                    _resizeGripVisual.Opacity = 1.0;
                    BindRes(_resizeGripVisual, Shape.StrokeProperty, "BrushAccent");
                }
            }
        }

        private void OnResizeDragDelta()
        {
            var s = _activeResize;
            if (s == null || _hwnd == IntPtr.Zero) return;
            if (!GetCursorPos(out WinPoint curPx)) return;

            double dxLogical = (curPx.X - s.StartCursorPx.X) / (s.DpiScaleX * s.UiScale);
            double dyLogical = (curPx.Y - s.StartCursorPx.Y) / (s.DpiScaleY * s.UiScale);

            if (s.Edges == ResizeEdge.PreviewOuter)
            {
                double availPx = _previewOnLeft
                    ? (s.StartRectPx.Right - s.WorkAreaPx.Left)
                    : (s.WorkAreaPx.Right - s.StartRectPx.Left);
                double maxTotalLogical = ((availPx / s.DpiScaleX) - (2.0 * OuterShadowMarginDip)) / s.UiScale;
                double maxPreviewFromWork = Math.Max(MinPreviewWidthDip, maxTotalLogical - _widthDip - PreviewGapDip);
                double maxPW = Math.Min(MaxPreviewWidthDip, maxPreviewFromWork);

                double rawPW = _previewOnLeft ? (s.StartPreviewWidthDip - dxLogical) : (s.StartPreviewWidthDip + dxLogical);
                double nextPW = Math.Round(Math.Clamp(rawPW, MinPreviewWidthDip, maxPW));

                _previewWidthDip = nextPW;
                _previewDrawer.Width = nextPW;

                if (_previewOnLeft)
                {
                    UpdateLayout();
                    if (GetWindowRect(_hwnd, out WinRect curRect))
                    {
                        int curW = curRect.Right - curRect.Left;
                        int targetLeft = Math.Max(s.WorkAreaPx.Left, s.StartRectPx.Right - curW);
                        if (targetLeft != curRect.Left)
                        {
                            SetWindowPos(_hwnd, IntPtr.Zero, targetLeft, curRect.Top, 0, 0,
                                SwpNoSize | SwpNoZOrder | SwpNoActivate);
                        }
                    }
                }
                return;
            }

            double workWidthDips = (s.WorkAreaPx.Right - s.WorkAreaPx.Left) / s.DpiScaleX;
            double workHeightDips = (s.WorkAreaPx.Bottom - s.WorkAreaPx.Top) / s.DpiScaleY;
            double previewReserve = _previewOpen ? (_previewWidthDip + PreviewGapDip) : 0.0;
            double maxWorkW = Math.Clamp(((workWidthDips - 24.0) / s.UiScale) - previewReserve, MinWidthDip, MaxWidthDip);
            double maxWorkH = Math.Max(MinHeightDip, (workHeightDips - 24.0) / s.UiScale);

            bool adjustW = (s.Edges & (ResizeEdge.Left | ResizeEdge.Right)) != 0;
            bool adjustH = (s.Edges & (ResizeEdge.Top | ResizeEdge.Bottom)) != 0;

            if (adjustW)
            {
                bool isLeft = (s.Edges & ResizeEdge.Left) != 0;
                double availPx = isLeft
                    ? (s.StartRectPx.Right - s.WorkAreaPx.Left)
                    : (s.WorkAreaPx.Right - s.StartRectPx.Left);
                double maxFromAnchor = Math.Max(MinWidthDip, (((availPx / s.DpiScaleX) - 20.0) / s.UiScale) - previewReserve);
                double maxW = Math.Min(maxWorkW, maxFromAnchor);

                double rawW = isLeft ? (s.StartWidthDip - dxLogical) : (s.StartWidthDip + dxLogical);
                double nextW = Math.Round(Math.Clamp(rawW, MinWidthDip, maxW));

                _widthDip = nextW;
                _controlsCard.Width = nextW;

                if (string.Equals(_activeTab, "All", StringComparison.OrdinalIgnoreCase) &&
                    (_widthDip >= WideAllLayoutThresholdDip) != _isWideAllLayout)
                {
                    RebuildPropertyControls();
                }
            }

            if (adjustH)
            {
                bool isTop = (s.Edges & ResizeEdge.Top) != 0;
                double availPx = isTop
                    ? (s.StartRectPx.Bottom - s.WorkAreaPx.Top)
                    : (s.WorkAreaPx.Bottom - s.StartRectPx.Top);
                double maxFromAnchor = Math.Max(MinHeightDip, ((availPx / s.DpiScaleY) - 20.0) / s.UiScale);
                double maxH = Math.Min(maxWorkH, maxFromAnchor);

                double rawH = isTop ? (s.StartHeightDip - dyLogical) : (s.StartHeightDip + dyLogical);
                double nextH = Math.Round(Math.Clamp(rawH, MinHeightDip, maxH));

                _customHeightDip = nextH;
                _lockedSubViewHeight = double.NaN;
                _settingsScroll.Height = double.NaN;
                _tuningScroll.Height = double.NaN;
                _controlsCard.Height = nextH;
            }

            if ((s.Edges & (ResizeEdge.Left | ResizeEdge.Top)) != 0)
            {
                UpdateLayout();
                if (GetWindowRect(_hwnd, out WinRect curRect))
                {
                    int curW = curRect.Right - curRect.Left;
                    int curH = curRect.Bottom - curRect.Top;
                    int targetLeft = (s.Edges & ResizeEdge.Left) != 0
                        ? Math.Max(s.WorkAreaPx.Left, s.StartRectPx.Right - curW)
                        : curRect.Left;
                    int targetTop = (s.Edges & ResizeEdge.Top) != 0
                        ? Math.Max(s.WorkAreaPx.Top, s.StartRectPx.Bottom - curH)
                        : curRect.Top;

                    if (targetLeft != curRect.Left || targetTop != curRect.Top)
                    {
                        SetWindowPos(_hwnd, IntPtr.Zero, targetLeft, targetTop, 0, 0,
                            SwpNoSize | SwpNoZOrder | SwpNoActivate);
                    }
                }
            }
        }

        private void OnResizeDragCompleted()
        {
            if (!_isResizing && _activeResize == null) return;
            _activeResize = null;
            _isResizing = false;

            BindRes(_controlsCard, Border.BorderBrushProperty, "BrushCardBorder");
            BindRes(_previewDrawer, Border.BorderBrushProperty, "BrushCardBorder");
            if (_resizeGripVisual != null)
            {
                _resizeGripVisual.Opacity = 0.5;
                BindRes(_resizeGripVisual, Shape.StrokeProperty, "BrushTextSecondary");
            }

            _settings.WidthDip = Math.Round(_widthDip, 1);
            _settings.CustomHeightDip = _customHeightDip.HasValue ? Math.Round(_customHeightDip.Value, 1) : null;
            _settings.PreviewWidthDip = Math.Round(_previewWidthDip, 1);
            ClampToCurrentMonitorWorkArea();
            SavePositionNow();
        }

        private void ResetHeightToAutoFit(bool showToast)
        {
            if (!_customHeightDip.HasValue) return;
            _customHeightDip = null;
            _settings.CustomHeightDip = null;
            ApplyMonitorConstraintsAndDimensions(_currentScalePercent / 100.0);
            if (_settingsOpen)
            {
                _lockedSubViewHeight = double.NaN;
                LockHeightToMainView();
            }
            else
            {
                ReleaseSubViewHeightLock();
            }
            UpdateLayout();
            ClampToCurrentMonitorWorkArea();
            SavePositionNow();
            if (showToast) ShowToast("Height reset to Auto-fit");
        }

        #endregion

        #region Theme, Per-Monitor Scaling, Multi-Monitor Positioning & Lifecycle (§2.2, §5)

        private void SetThemePreference(string mode)
        {
            _settings.ThemePreference = SettingsManager.NormalizeThemePreference(mode);
            SettingsManager.Save(_settings);
            ApplyThemeResources();
            ApplyThemeVisuals();
            string detail = _settings.ThemePreference == "Auto"
                ? $"Auto ({(_isLightTheme ? "Light" : "Dark")})"
                : _settings.ThemePreference;
            ShowToast($"Theme: {detail}");
        }

        private void UpdateThemeButtonsUi()
        {
            string pref = SettingsManager.NormalizeThemePreference(_settings.ThemePreference);
            if (_themeStatusTag != null)
            {
                _themeStatusTag.Text = pref == "Auto"
                    ? $"Windows {(_isLightTheme ? "Light" : "Dark")}"
                    : pref;
            }
            foreach (var item in _themeButtons)
            {
                bool active = string.Equals(item.Mode, pref, StringComparison.OrdinalIgnoreCase);
                BindRes(item.Btn, Control.BackgroundProperty, active ? "BrushAccentBg" : "BrushSectionBg");
                BindRes(item.Btn, Control.BorderBrushProperty, active ? "BrushAccent" : "BrushSectionBorder");
                BindRes(item.Label, TextBlock.ForegroundProperty, active ? "BrushAccent" : "BrushTextSecondary");
                item.Label.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }

        private void AdjustCurrentMonitorScale(int deltaPercent)
        {
            SetCurrentMonitorScale(_currentScalePercent + deltaPercent, save: true, toast: true);
        }

        private void SetCurrentMonitorScale(int percent, bool save, bool toast)
        {
            int clamped = Math.Clamp(percent, 85, 160);
            _currentScalePercent = clamped;
            double factor = clamped / 100.0;

            _uiScale.ScaleX = factor;
            _uiScale.ScaleY = factor;

            ApplyMonitorConstraintsAndDimensions(factor);
            UpdateScaleUi();

            if (save)
            {
                _settings.MonitorScalePercent[_currentMonitorKey] = clamped;
                SettingsManager.Save(_settings);
            }

            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(ClampToCurrentMonitorWorkArea));
            if (toast) ShowToast($"UI Size: {clamped}% ({FormatMonitorLabel(_currentMonitorKey)})");
        }

        private void UpdateScaleUi()
        {
            if (_scalePercentText != null) _scalePercentText.Text = _currentScalePercent + "%";
            if (_scaleMonitorTag != null) _scaleMonitorTag.Text = FormatMonitorLabel(_currentMonitorKey);
            foreach (var preset in _scalePresetButtons)
            {
                bool active = preset.Percent == _currentScalePercent;
                BindRes(preset.Btn, Control.BackgroundProperty, active ? "BrushAccentBg" : "BrushSectionBg");
                BindRes(preset.Btn, Control.BorderBrushProperty, active ? "BrushAccent" : "BrushSectionBorder");
                BindRes(preset.Label, TextBlock.ForegroundProperty, active ? "BrushAccent" : "BrushTextSecondary");
                preset.Label.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }

        private void SyncScaleForCurrentMonitor(bool force)
        {
            string monKey = GetCurrentMonitorKey();
            if (!force && string.Equals(monKey, _currentMonitorKey, StringComparison.OrdinalIgnoreCase))
            {
                ApplyMonitorConstraintsAndDimensions(_currentScalePercent / 100.0);
                return;
            }

            _currentMonitorKey = monKey;
            int defaultScale = _settings.MigratedDefaultScalePercent > 0 ? _settings.MigratedDefaultScalePercent : 100;
            bool hadEntry = _settings.MonitorScalePercent.TryGetValue(monKey, out int pct);
            int savedPct = hadEntry ? pct : defaultScale;
            SetCurrentMonitorScale(savedPct, save: !hadEntry && defaultScale != 100, toast: false);
        }

        private void ApplyMonitorConstraintsAndDimensions(double scaleFactor)
        {
            if (_controlsCard == null || _tuningScroll == null) return;
            double safeScale = Math.Max(0.85, scaleFactor);
            double workWidthDips = SystemParameters.WorkArea.Width;
            double workHeightDips = SystemParameters.WorkArea.Height;
            if (TryGetCurrentMonitorInfo(out MonitorInfoEx mi))
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                double dpiScaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
                double dpiScaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
                workWidthDips = (mi.rcWork.Right - mi.rcWork.Left) / dpiScaleX;
                workHeightDips = (mi.rcWork.Bottom - mi.rcWork.Top) / dpiScaleY;
            }

            double maxLogicalW = Math.Clamp((workWidthDips - 24.0) / safeScale, MinWidthDip, MaxWidthDip);
            double maxLogicalH = Math.Max(MinHeightDip, (workHeightDips - 24.0) / safeScale);

            double clampedW = Math.Clamp(_widthDip, MinWidthDip, maxLogicalW);
            _controlsCard.Width = clampedW;
            _previewDrawer.Width = Math.Clamp(_previewWidthDip, MinPreviewWidthDip, MaxPreviewWidthDip);

            if (_customHeightDip.HasValue)
            {
                double clampedH = Math.Clamp(_customHeightDip.Value, MinHeightDip, maxLogicalH);
                _controlsCard.Height = clampedH;
                _tuningScroll.Height = double.NaN;
                _lockedSubViewHeight = double.NaN;
                _settingsScroll.Height = double.NaN;
            }
            else
            {
                _controlsCard.Height = double.NaN;
                _tuningScroll.Height = AutoFitTuningBodyHeightDip;
            }

            if (string.Equals(_activeTab, "All", StringComparison.OrdinalIgnoreCase) &&
                (clampedW >= WideAllLayoutThresholdDip) != _isWideAllLayout)
            {
                RebuildPropertyControls();
            }
        }

        private void ToggleTopmost()
        {
            Topmost = !Topmost;
            _settings.AlwaysOnTop = Topmost;
            SettingsManager.Save(_settings);
            UpdateHeaderButtonStates();
            ShowToast(Topmost ? "Pinned Always on Top" : "Unpinned");
        }

        private void UpdateHeaderButtonStates()
        {
            ApplyHeaderToggleStyle(_previewBtn, _previewBtnIcon, _previewOpen);
            ApplyHeaderToggleStyle(_pinBtn, _pinBtnIcon, Topmost);
            ApplyHeaderToggleStyle(_settingsBtn, _settingsBtnIcon, _settingsOpen);
            if (_livePill != null)
                _livePill.Visibility = _previewOpen ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateEmbeddedPreviewButton()
        {
            if (_embeddedPreviewBtn == null) return;
            BindRes(_embeddedPreviewBtn, Control.BackgroundProperty, _previewOpen ? "BrushAccentBg" : "BrushControlBg");
            BindRes(_embeddedPreviewBtn, Control.BorderBrushProperty, _previewOpen ? "BrushAccent" : "BrushSectionBorder");
            string tip = _previewOpen ? "Close live video" : "Show live video";
            _embeddedPreviewBtn.ToolTip = tip;
            System.Windows.Automation.AutomationProperties.SetName(_embeddedPreviewBtn, tip);
        }

        private static void ApplyHeaderToggleStyle(Button? btn, Path? icon, bool active)
        {
            if (btn == null || icon == null) return;
            if (active)
            {
                BindRes(btn, Control.BackgroundProperty, "BrushAccentBg");
                BindRes(btn, Control.BorderBrushProperty, "BrushAccent");
                BindRes(icon, Shape.StrokeProperty, "BrushAccent");
            }
            else
            {
                btn.Background = Brushes.Transparent;
                btn.BorderBrush = Brushes.Transparent;
                BindRes(icon, Shape.StrokeProperty, "BrushTextSecondary");
            }
        }

        private void UpdateStatusIndicator()
        {
            if (_statusDot == null) return;
            if (_activeCamera == null)
                BindRes(_statusDot, Shape.FillProperty, "BrushError");
            else if (_previewOpen)
                BindRes(_statusDot, Shape.FillProperty, "BrushAccent");
            else
                BindRes(_statusDot, Shape.FillProperty, "BrushSuccess");
        }

        public void BringToFront()
        {
            if (!_settings.LastWindowVisible)
            {
                _settings.LastWindowVisible = true;
                SettingsManager.Save(_settings);
            }
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            ClampToCurrentMonitorWorkArea();
        }

        private void HideToTray()
        {
            SavePositionNow();
            if (_settings.LastWindowVisible)
            {
                _settings.LastWindowVisible = false;
                SettingsManager.Save(_settings);
            }
            ClosePresetPopover();
            if (_settingsOpen)
            {
                FlushPendingAliasSave(rebuildMainChips: true);
                _settingsOpen = false;
                _settingsScroll.Visibility = Visibility.Collapsed;
                _mainView.Visibility = Visibility.Visible;
                ReleaseSubViewHeightLock();
            }
            if (_previewOpen)
            {
                StopPreviewAnchored();
            }
            UpdateHeaderButtonStates();
            UpdateStatusIndicator();
            Hide();
        }

        private void ToggleShowHide()
        {
            if (IsVisible) HideToTray();
            else BringToFront();
        }

        private void RestorePosition()
        {
            if (_hwnd == IntPtr.Zero) return;

            _isRestoringPosition = true;
            try
            {
                if (_settings.HasPixelPosition)
                {
                    int targetX = _settings.LeftPx;
                    int targetY = _settings.TopPx;
                    SetWindowPos(_hwnd, IntPtr.Zero, targetX, targetY, 0, 0,
                        SwpNoSize | SwpNoZOrder | SwpNoActivate);
                    SyncScaleForCurrentMonitor(force: true);
                    UpdateLayout();
                    SetWindowPos(_hwnd, IntPtr.Zero, targetX, targetY, 0, 0,
                        SwpNoSize | SwpNoZOrder | SwpNoActivate);
                    ClampToCurrentMonitorWorkArea();
                }
                else if (_settings.HasPosition && _settings.Left.HasValue && _settings.Top.HasValue)
                {
                    Left = _settings.Left.Value;
                    Top = _settings.Top.Value;
                    SyncScaleForCurrentMonitor(force: true);
                    UpdateLayout();
                    ClampToCurrentMonitorWorkArea();
                    _isRestoringPosition = false;
                    SavePositionNow();
                }
                else
                {
                    SyncScaleForCurrentMonitor(force: true);
                    _isRestoringPosition = false;
                    ResetPositionAndSize(showToast: false);
                }
            }
            finally
            {
                _isRestoringPosition = false;
            }
        }

        private void ResetPositionAndSize(bool showToast)
        {
            _widthDip = DefaultWidthDip;
            _customHeightDip = null;
            _previewWidthDip = DefaultPreviewWidthDip;
            _settings.WidthDip = DefaultWidthDip;
            _settings.CustomHeightDip = null;
            _settings.PreviewWidthDip = DefaultPreviewWidthDip;

            ApplyMonitorConstraintsAndDimensions(_currentScalePercent / 100.0);
            if (_settingsOpen)
            {
                _lockedSubViewHeight = double.NaN;
                LockHeightToMainView();
            }
            else
            {
                ReleaseSubViewHeightLock();
            }
            UpdateLayout();

            if (_hwnd != IntPtr.Zero && TryGetCurrentMonitorInfo(out MonitorInfoEx mi) && GetWindowRect(_hwnd, out WinRect wr))
            {
                int w = Math.Max(1, wr.Right - wr.Left);
                int h = Math.Max(1, wr.Bottom - wr.Top);
                int x = Math.Max(mi.rcWork.Left, mi.rcWork.Right - w - 16);
                int y = Math.Max(mi.rcWork.Top + 16, mi.rcWork.Bottom - h - 16);
                SetWindowPos(_hwnd, IntPtr.Zero, x, y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
                SavePositionNow();
                if (showToast) ShowToast("Position & size reset (380 px × Auto)");
                return;
            }

            Rect work = SystemParameters.WorkArea;
            Left = Math.Max(work.Left + 12, work.Right - ActualWidth - 16);
            Top = Math.Max(work.Top + 16, work.Bottom - 360);
            SavePositionNow();
            if (showToast) ShowToast("Position & size reset (380 px × Auto)");
        }

        private void ClampToCurrentMonitorWorkArea()
        {
            if (_hwnd == IntPtr.Zero) return;
            if (!GetWindowRect(_hwnd, out WinRect wr)) return;
            if (!TryGetCurrentMonitorInfo(out MonitorInfoEx mi)) return;

            int w = wr.Right - wr.Left;
            int h = wr.Bottom - wr.Top;
            int newX = wr.Left;
            int newY = wr.Top;

            if (newX < mi.rcWork.Left) newX = mi.rcWork.Left;
            if (newY < mi.rcWork.Top) newY = mi.rcWork.Top;
            if (newX + w > mi.rcWork.Right) newX = Math.Max(mi.rcWork.Left, mi.rcWork.Right - w);
            if (newY + h > mi.rcWork.Bottom) newY = Math.Max(mi.rcWork.Top, mi.rcWork.Bottom - h);

            if (newX != wr.Left || newY != wr.Top)
            {
                SetWindowPos(_hwnd, IntPtr.Zero, newX, newY, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
            }
        }

        private void SavePositionNow()
        {
            if (_isRestoringPosition || !IsVisible || WindowState == WindowState.Minimized) return;

            if (_hwnd != IntPtr.Zero && GetWindowRect(_hwnd, out WinRect wr) &&
                wr.Left > -30000 && wr.Top > -30000 && (wr.Right - wr.Left) > 50 && (wr.Bottom - wr.Top) > 50)
            {
                // Persist the control-card anchor pixel coordinates (independent of open left-side preview!)
                int anchorLeftPx = wr.Left;
                if (_previewOpen && _previewOnLeft)
                {
                    var dpi = VisualTreeHelper.GetDpi(this);
                    double dpiX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
                    double uiScale = Math.Max(0.85, _currentScalePercent / 100.0);
                    anchorLeftPx = wr.Left + (int)Math.Round((_previewWidthDip + PreviewGapDip) * uiScale * dpiX);
                }

                _settings.LeftPx = anchorLeftPx;
                _settings.TopPx = wr.Top;
                _settings.HasPixelPosition = true;
            }
            if (!double.IsNaN(Left) && !double.IsNaN(Top))
            {
                _settings.Left = Left;
                _settings.Top = Top;
                _settings.HasPosition = true;
            }
            _settings.WidthDip = Math.Round(_widthDip, 1);
            _settings.CustomHeightDip = _customHeightDip.HasValue ? Math.Round(_customHeightDip.Value, 1) : null;
            _settings.PreviewWidthDip = Math.Round(_previewWidthDip, 1);
            SettingsManager.Save(_settings);
        }

        private string GetCurrentMonitorKey()
        {
            if (TryGetCurrentMonitorInfo(out MonitorInfoEx mi) && !string.IsNullOrWhiteSpace(mi.szDevice))
                return mi.szDevice.Trim();
            return "DEFAULT";
        }

        private static string FormatMonitorLabel(string monitorKey)
        {
            if (string.IsNullOrWhiteSpace(monitorKey) || monitorKey == "DEFAULT") return "Display";
            return monitorKey.Replace(@"\\.\", string.Empty).Replace("DISPLAY", "Display ").Trim();
        }

        private bool TryGetCurrentMonitorInfo(out MonitorInfoEx info)
        {
            info = new MonitorInfoEx { cbSize = Marshal.SizeOf<MonitorInfoEx>() };
            if (_hwnd == IntPtr.Zero) return false;
            IntPtr hMon = MonitorFromWindow(_hwnd, MonitorDefaultToNearest);
            if (hMon == IntPtr.Zero) return false;
            return GetMonitorInfo(hMon, ref info);
        }

        private void ShowToast(string message, bool canUndo = false)
        {
            if (_isEmbeddedHost && EmbeddedToastRequested != null)
            {
                Action? undoCb = canUndo ? UndoDeletePreset : null;
                EmbeddedToastRequested.Invoke(
                    message,
                    canUndo ? "Undo" : null,
                    undoCb,
                    canUndo ? 4500 : 2300);
                return;
            }
            if (_toastBorder == null || _toastText == null) return;
            _toastText.Text = message;
            _toastUndoBtn.Visibility = canUndo ? Visibility.Visible : Visibility.Collapsed;
            _toastBorder.IsHitTestVisible = canUndo;
            _toastBorder.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Interval = TimeSpan.FromMilliseconds(canUndo ? 4500 : 2300);
            _toastTimer.Start();
        }

        private void HideToast()
        {
            if (_toastBorder != null)
            {
                _toastBorder.Visibility = Visibility.Collapsed;
                _toastBorder.IsHitTestVisible = false;
            }
            _pendingPresetUndo = null;
        }

        public void RequestGracefulExit() => QuitApp();

        internal FrameworkElement DetachEmbeddedMainView()
        {
            if (_embeddedMainHost != null) return _embeddedMainHost;

            if (_mainView.Parent is Panel p1) p1.Children.Remove(_mainView);
            if (_presetPopoverScrim.Parent is Panel p2) p2.Children.Remove(_presetPopoverScrim);
            if (_presetPopover.Parent is Panel p3) p3.Children.Remove(_presetPopover);
            if (_toastBorder.Parent is Panel p4) p4.Children.Remove(_toastBorder);

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                PanningMode = PanningMode.VerticalOnly,
                Content = _mainView
            };

            _embeddedMainHost = new Grid();
            System.Windows.Documents.TextElement.SetFontFamily(_embeddedMainHost, UiFont);
            _embeddedMainHost.Children.Add(scroll);
            _embeddedMainHost.Children.Add(_presetPopoverScrim);
            _embeddedMainHost.Children.Add(_presetPopover);
            _embeddedMainHost.Children.Add(_toastBorder);
            ThemePalette.ApplyToResources(_embeddedMainHost.Resources, _isLightTheme);
            return _embeddedMainHost;
        }

        internal FrameworkElement DetachEmbeddedSideDrawerView()
        {
            if (_embeddedSideHost != null) return _embeddedSideHost;

            if (_previewDrawer.Child is UIElement child)
            {
                _previewDrawer.Child = null;
                _embeddedSideHost = new Border
                {
                    MinHeight = 320,
                    Child = child
                };
            }
            else
            {
                _embeddedSideHost = new Border { MinHeight = 320, Child = _previewViewport };
            }

            ThemePalette.ApplyToResources(_embeddedSideHost.Resources, _isLightTheme);
            _embeddedSideHost.IsVisibleChanged += (_, e) =>
            {
                if (e.NewValue is bool visible)
                {
                    if (visible)
                    {
                        _previewOpen = true;
                        StartPreviewForActiveCamera();
                    }
                    else
                    {
                        StopPreviewInternal();
                    }
                    UpdateEmbeddedPreviewButton();
                }
            };
            return _embeddedSideHost;
        }

        internal FrameworkElement DetachEmbeddedSettingsView()
        {
            if (_embeddedSettingsHost != null) return _embeddedSettingsHost;

            if (_settingsScroll.Content != null) _settingsScroll.Content = null;
            _settingsView.Visibility = Visibility.Visible;
            RebuildSettingsCameraList();

            _embeddedSettingsHost = new Border { Child = _settingsView };
            ThemePalette.ApplyToResources(_embeddedSettingsHost.Resources, _isLightTheme);
            return _embeddedSettingsHost;
        }

        internal void ApplyEmbeddedTheme(bool isLight)
        {
            _isLightTheme = isLight;
            ThemePalette.ApplyToResources(Resources, isLight);
            if (_embeddedMainHost != null) ThemePalette.ApplyToResources(_embeddedMainHost.Resources, isLight);
            if (_embeddedSideHost != null) ThemePalette.ApplyToResources(_embeddedSideHost.Resources, isLight);
            if (_embeddedSettingsHost != null) ThemePalette.ApplyToResources(_embeddedSettingsHost.Resources, isLight);
            ApplyThemeVisuals();
        }

        internal void SetEmbeddedCompactMode(bool isCompact)
        {
            if (!_isEmbeddedHost) return;
            _embeddedCompactMode = isCompact;
            if (_tuningCard != null)
                _tuningCard.Visibility = isCompact ? Visibility.Collapsed : Visibility.Visible;
            if (_topCard != null)
                _topCard.Margin = isCompact ? new Thickness(0) : new Thickness(0, 0, 0, 8);
        }

        internal void DisposeEmbeddedHost()
        {
            _allowClose = true;
            Cleanup();
            try { Close(); } catch { }
        }

        private void QuitApp()
        {
            _allowClose = true;
            Close();
            Application.Current?.Shutdown();
        }

        private void Cleanup()
        {
            SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            _savePosTimer.Stop();
            _toastTimer.Stop();
            _autoReadbackTimer.Stop();
            _saveCameraValuesTimer.Stop();
            _wakeRestoreTimer.Stop();
            FlushPendingAliasSave(rebuildMainChips: false);
            if (_cameraValuesDirty)
            {
                _cameraValuesDirty = false;
                CaptureActiveCameraValuesIntoSettings();
            }
            SavePositionNow();
            StopPreviewInternal();
            _wndSource?.RemoveHook(WindowWndProc);
            _hotkeys.Dispose();
            _preview.Dispose();
            _camera.Dispose();
            _tray?.Dispose();
        }

        private IntPtr WindowWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WmNcHitTest = 0x0084;
            const int WmEnterSizeMove = 0x0231;
            const int WmExitSizeMove = 0x0232;
            const int HtCaption = 2;

            if (msg == WmEnterSizeMove)
            {
                _isMovingWindow = true;
            }
            else if (msg == WmExitSizeMove)
            {
                _isMovingWindow = false;
                SyncScaleForCurrentMonitor(force: false);
                ClampToCurrentMonitorWorkArea();
                SavePositionNow();
            }
            else if (msg == WmNcHitTest && _titleDragArea != null)
            {
                int screenX = unchecked((short)(lParam.ToInt64() & 0xFFFF));
                int screenY = unchecked((short)((lParam.ToInt64() >> 16) & 0xFFFF));
                var screenPt = new Point(screenX, screenY);
                try
                {
                    foreach (var thumb in _resizeThumbs)
                    {
                        if (!thumb.IsVisible || thumb.ActualWidth <= 0 || thumb.ActualHeight <= 0) continue;
                        Point gripPt = thumb.PointFromScreen(screenPt);
                        if (gripPt.X >= 0 && gripPt.Y >= 0 && gripPt.X <= thumb.ActualWidth && gripPt.Y <= thumb.ActualHeight)
                            return IntPtr.Zero;
                    }

                    if (_livePill != null && _livePill.Visibility == Visibility.Visible)
                    {
                        Point pillPt = _livePill.PointFromScreen(screenPt);
                        if (pillPt.X >= 0 && pillPt.Y >= 0 && pillPt.X <= _livePill.ActualWidth && pillPt.Y <= _livePill.ActualHeight)
                            return IntPtr.Zero;
                    }

                    Point pt = _titleDragArea.PointFromScreen(screenPt);
                    if (pt.X >= 0 && pt.Y >= 0 && pt.X <= _titleDragArea.ActualWidth && pt.Y <= _titleDragArea.ActualHeight)
                    {
                        handled = true;
                        return new IntPtr(HtCaption);
                    }
                }
                catch { }
            }

            return IntPtr.Zero;
        }

        #endregion

        #region Multi-Monitor Win32 Interop

        private const uint MonitorDefaultToNearest = 2;
        private const uint SwpNoSize = 0x0001;
        private const uint SwpNoZOrder = 0x0004;
        private const uint SwpNoActivate = 0x0010;

        [StructLayout(LayoutKind.Sequential)]
        private struct WinPoint
        {
            public int X, Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WinRect
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MonitorInfoEx
        {
            public int cbSize;
            public WinRect rcMonitor;
            public WinRect rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szDevice;
        }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out WinPoint lpPoint);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetWindowRect(IntPtr hWnd, out WinRect lpRect);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfoEx lpmi);

        #endregion

        #region Reusable AudioRoute-Unified UI Builders (§6.2)

        private static void BindRes(FrameworkElement el, DependencyProperty prop, string resKey)
        {
            el.SetResourceReference(prop, resKey);
        }

        private static void DisableTouchGestures(DependencyObject el)
        {
            Stylus.SetIsPressAndHoldEnabled(el, false);
            Stylus.SetIsFlicksEnabled(el, false);
            Stylus.SetIsTapFeedbackEnabled(el, false);
        }

        private static Path CreateVectorIcon(string geometry, double size, string strokeResKey, double strokeWidth = 1.75)
        {
            var p = new Path
            {
                Data = Geometry.Parse(geometry),
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                StrokeThickness = strokeWidth,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(p, Shape.StrokeProperty, strokeResKey);
            return p;
        }

        private static (Button Btn, Path Icon) CreateHeaderIconButton(string geo, string tooltip, double size = 32)
        {
            var icon = new Path
            {
                Data = Geometry.Parse(geo),
                StrokeThickness = 2.0,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            };
            BindRes(icon, Shape.StrokeProperty, "BrushTextSecondary");

            var canvas = new Canvas { Width = 24, Height = 24 };
            canvas.Children.Add(icon);
            var viewbox = new Viewbox
            {
                Width = 14.5,
                Height = 14.5,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = canvas
            };

            var btn = CreateRoundedButton(viewbox, cornerRadius: 8, padding: new Thickness(0));
            btn.Width = size;
            btn.Height = size;
            btn.Background = Brushes.Transparent;
            btn.BorderBrush = Brushes.Transparent;
            btn.ToolTip = tooltip;
            return (btn, icon);
        }

        private static Button CreateCameraChip(string alias, string tooltip, bool active)
        {
            var lbl = new TextBlock
            {
                Text = alias,
                FontFamily = UiFont,
                FontSize = 11.5,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 130,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(lbl, TextBlock.ForegroundProperty, active ? "BrushAccentFg" : "BrushTextPrimary");

            var btn = CreateRoundedButton(lbl, cornerRadius: 6, padding: new Thickness(9, 0, 9, 0));
            btn.Height = 24;
            btn.ToolTip = tooltip;
            BindRes(btn, Control.BackgroundProperty, active ? "BrushAccent" : "BrushControlBg");
            BindRes(btn, Control.BorderBrushProperty, active ? "BrushAccent" : "BrushControlBorder");
            return btn;
        }

        private static void ApplyAutoButtonVisual(Button btn, TextBlock lbl, bool isAuto, string accentResKey)
        {
            string bgKey = accentResKey == "BrushSuccess" ? "BrushSuccessBg" : "BrushAccentBg";
            BindRes(btn, Control.BackgroundProperty, isAuto ? bgKey : "BrushControlBg");
            BindRes(btn, Control.BorderBrushProperty, isAuto ? accentResKey : "BrushControlBorder");
            BindRes(lbl, TextBlock.ForegroundProperty, isAuto ? accentResKey : "BrushTextSecondary");
            lbl.FontWeight = isAuto ? FontWeights.SemiBold : FontWeights.Medium;
        }

        private static Border CreateInfoBox(string message)
        {
            var box = new Border
            {
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 14, 12, 14),
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(box, Border.BackgroundProperty, "BrushControlBg");
            BindRes(box, Border.BorderBrushProperty, "BrushSectionBorder");
            var txt = new TextBlock
            {
                Text = message,
                FontFamily = UiFont,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center
            };
            BindRes(txt, TextBlock.ForegroundProperty, "BrushTextSecondary");
            box.Child = txt;
            return box;
        }

        private static CheckBox CreateFluentToggleSwitch(object labelContent, bool isChecked, string accentResKey)
        {
            string xaml =
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'>" +
                "<Grid Background='Transparent'>" +
                "  <Grid.ColumnDefinitions>" +
                "    <ColumnDefinition Width='*'/>" +
                "    <ColumnDefinition Width='Auto'/>" +
                "  </Grid.ColumnDefinitions>" +
                "  <ContentPresenter Grid.Column='0' VerticalAlignment='Center' Margin='0,0,10,0'/>" +
                "  <Border x:Name='Track' Grid.Column='1' Width='38' Height='20' CornerRadius='10' " +
                "          Background='{DynamicResource BrushSwitchTrackOff}' BorderBrush='{DynamicResource BrushSwitchBorderOff}' BorderThickness='1' VerticalAlignment='Center'>" +
                "    <Ellipse x:Name='Knob' Width='14' Height='14' Fill='{DynamicResource BrushSwitchKnobOff}' HorizontalAlignment='Left' VerticalAlignment='Center' Margin='2,0,2,0'/>" +
                "  </Border>" +
                "</Grid>" +
                "<ControlTemplate.Triggers>" +
                "  <Trigger Property='IsChecked' Value='True'>" +
                "    <Setter TargetName='Track' Property='Background' Value='{DynamicResource " + accentResKey + "}'/>" +
                "    <Setter TargetName='Track' Property='BorderBrush' Value='{DynamicResource " + accentResKey + "}'/>" +
                "    <Setter TargetName='Knob' Property='Fill' Value='{DynamicResource BrushAccentFg}'/>" +
                "    <Setter TargetName='Knob' Property='HorizontalAlignment' Value='Right'/>" +
                "  </Trigger>" +
                "  <Trigger Property='IsMouseOver' Value='True'>" +
                "    <Setter TargetName='Track' Property='BorderBrush' Value='{DynamicResource " + accentResKey + "}'/>" +
                "  </Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate>";

            return new CheckBox
            {
                Content = labelContent,
                IsChecked = isChecked,
                Cursor = Cursors.Hand,
                FocusVisualStyle = KeyboardFocusStyle,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Template = (ControlTemplate)XamlReader.Parse(xaml)
            };
        }

        private static ControlTemplate CreateFluentCheckBoxTemplate(string accentResKey)
        {
            string xaml =
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'>" +
                "<Grid Background='Transparent'>" +
                "  <Border x:Name='Box' Width='18' Height='18' CornerRadius='5' Background='{DynamicResource BrushControlBg}' BorderBrush='{DynamicResource BrushCheckBoxBorder}' BorderThickness='1.2' VerticalAlignment='Center' Margin='0,0,7,0'>" +
                "    <Path x:Name='CheckMark' Data='M 3.5,8.5 L 7,12 L 13.5,4.5' Stroke='{DynamicResource BrushAccentFg}' StrokeThickness='2' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Visibility='Collapsed'/>" +
                "  </Border>" +
                "</Grid>" +
                "<ControlTemplate.Triggers>" +
                "  <Trigger Property='IsChecked' Value='True'>" +
                "    <Setter TargetName='Box' Property='Background' Value='{DynamicResource " + accentResKey + "}'/>" +
                "    <Setter TargetName='Box' Property='BorderBrush' Value='{DynamicResource " + accentResKey + "}'/>" +
                "    <Setter TargetName='CheckMark' Property='Visibility' Value='Visible'/>" +
                "  </Trigger>" +
                "  <Trigger Property='IsMouseOver' Value='True'>" +
                "    <Setter TargetName='Box' Property='BorderBrush' Value='{DynamicResource " + accentResKey + "}'/>" +
                "  </Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate>";
            return (ControlTemplate)XamlReader.Parse(xaml);
        }

        private static Button CreateRoundedButton(object content, double cornerRadius, Thickness padding)
        {
            string cr = cornerRadius.ToString(CultureInfo.InvariantCulture);
            string innerCr = Math.Max(0, cornerRadius - 1).ToString(CultureInfo.InvariantCulture);
            string xaml =
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>" +
                "<Border x:Name='bd' CornerRadius='" + cr + "' Background='{TemplateBinding Background}' " +
                "BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' SnapsToDevicePixels='True'>" +
                "  <Grid>" +
                "    <Border x:Name='ov' CornerRadius='" + innerCr + "' Background='Transparent' IsHitTestVisible='False'/>" +
                "    <ContentPresenter Margin='{TemplateBinding Padding}' HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='{TemplateBinding VerticalContentAlignment}'/>" +
                "  </Grid>" +
                "</Border>" +
                "<ControlTemplate.Triggers>" +
                "  <Trigger Property='IsMouseOver' Value='True'>" +
                "    <Setter TargetName='ov' Property='Background' Value='{DynamicResource BrushHoverOverlay}'/>" +
                "  </Trigger>" +
                "  <Trigger Property='IsPressed' Value='True'>" +
                "    <Setter TargetName='ov' Property='Background' Value='{DynamicResource BrushPressOverlay}'/>" +
                "  </Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate>";

            return new Button
            {
                Content = content,
                Padding = padding,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                FocusVisualStyle = KeyboardFocusStyle,
                Template = (ControlTemplate)XamlReader.Parse(xaml)
            };
        }

        private static Style CreateKeyboardFocusStyle()
        {
            const string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Control'>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate>" +
                "        <Border Margin='-2' CornerRadius='7' BorderThickness='1.5' BorderBrush='{DynamicResource BrushFocusRing}' SnapsToDevicePixels='True'/>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";
            return (Style)XamlReader.Parse(xaml);
        }

        private void ApplyScrollBarResources()
        {
            const string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>" +
                "  <Setter Property='Width' Value='7'/>" +
                "  <Setter Property='MinWidth' Value='7'/>" +
                "  <Setter Property='Background' Value='Transparent'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='ScrollBar'>" +
                "        <Grid Background='Transparent' Margin='1,2,0,2'>" +
                "          <Track x:Name='PART_Track' IsDirectionReversed='True'>" +
                "            <Track.DecreaseRepeatButton>" +
                "              <RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0' Focusable='False'/>" +
                "            </Track.DecreaseRepeatButton>" +
                "            <Track.IncreaseRepeatButton>" +
                "              <RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0' Focusable='False'/>" +
                "            </Track.IncreaseRepeatButton>" +
                "            <Track.Thumb>" +
                "              <Thumb Focusable='False'>" +
                "                <Thumb.Template>" +
                "                  <ControlTemplate TargetType='Thumb'>" +
                "                    <Border x:Name='t' CornerRadius='3' Background='{DynamicResource BrushScrollThumb}'/>" +
                "                    <ControlTemplate.Triggers>" +
                "                      <Trigger Property='IsMouseOver' Value='True'>" +
                "                        <Setter TargetName='t' Property='Background' Value='{DynamicResource BrushScrollThumbHover}'/>" +
                "                      </Trigger>" +
                "                      <Trigger Property='IsDragging' Value='True'>" +
                "                        <Setter TargetName='t' Property='Background' Value='{DynamicResource BrushScrollThumbDrag}'/>" +
                "                      </Trigger>" +
                "                    </ControlTemplate.Triggers>" +
                "                  </ControlTemplate>" +
                "                </Thumb.Template>" +
                "              </Thumb>" +
                "            </Track.Thumb>" +
                "          </Track>" +
                "        </Grid>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";
            Resources[typeof(ScrollBar)] = (Style)XamlReader.Parse(xaml);
        }

        private static Slider CreateSlimSlider(string accentResKey, double height, double thumbVisualSize)
        {
            double halfThumb = thumbVisualSize / 2.0;
            string hStr = height.ToString(CultureInfo.InvariantCulture);
            string tv = thumbVisualSize.ToString(CultureInfo.InvariantCulture);
            string hr = halfThumb.ToString(CultureInfo.InvariantCulture);

            string xaml =
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Slider'>" +
                "<Grid Background='Transparent' Height='" + hStr + "' VerticalAlignment='Center'>" +
                "  <Border Height='4' Margin='1,0' CornerRadius='2' Background='{DynamicResource BrushSliderTrack}' VerticalAlignment='Center' IsHitTestVisible='False'/>" +
                "  <Track x:Name='PART_Track' IsHitTestVisible='False'>" +
                "    <Track.DecreaseRepeatButton>" +
                "      <RepeatButton Command='Slider.DecreaseLarge' Focusable='False' IsHitTestVisible='False'>" +
                "        <RepeatButton.Template>" +
                "          <ControlTemplate TargetType='RepeatButton'>" +
                "            <Border Height='4' Margin='1,0,0,0' CornerRadius='2,0,0,2' Background='{DynamicResource " + accentResKey + "}' VerticalAlignment='Center'/>" +
                "          </ControlTemplate>" +
                "        </RepeatButton.Template>" +
                "      </RepeatButton>" +
                "    </Track.DecreaseRepeatButton>" +
                "    <Track.IncreaseRepeatButton>" +
                "      <RepeatButton Command='Slider.IncreaseLarge' Focusable='False' IsHitTestVisible='False'>" +
                "        <RepeatButton.Template>" +
                "          <ControlTemplate TargetType='RepeatButton'>" +
                "            <Border Height='" + hStr + "' Background='Transparent'/>" +
                "          </ControlTemplate>" +
                "        </RepeatButton.Template>" +
                "      </RepeatButton>" +
                "    </Track.IncreaseRepeatButton>" +
                "    <Track.Thumb>" +
                "      <Thumb x:Name='PART_Thumb' Focusable='False' IsHitTestVisible='False' RenderTransformOrigin='0.5,0.5'>" +
                "        <Thumb.RenderTransform><ScaleTransform x:Name='ThumbScale' ScaleX='1' ScaleY='1'/></Thumb.RenderTransform>" +
                "        <Thumb.Template>" +
                "          <ControlTemplate TargetType='Thumb'>" +
                "            <Grid Width='" + tv + "' Height='" + hStr + "' Background='Transparent'>" +
                "              <Border Width='" + tv + "' Height='" + tv + "' CornerRadius='" + hr + "' Background='{DynamicResource BrushSliderThumbBg}' BorderBrush='{DynamicResource " + accentResKey + "}' BorderThickness='2.6'/>" +
                "            </Grid>" +
                "          </ControlTemplate>" +
                "        </Thumb.Template>" +
                "      </Thumb>" +
                "    </Track.Thumb>" +
                "  </Track>" +
                "</Grid>" +
                "<ControlTemplate.Triggers>" +
                "  <Trigger Property='IsMouseOver' Value='True'>" +
                "    <Setter TargetName='PART_Thumb' Property='RenderTransform'>" +
                "      <Setter.Value><ScaleTransform ScaleX='1.15' ScaleY='1.15'/></Setter.Value>" +
                "    </Setter>" +
                "  </Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate>";

            var slider = new Slider
            {
                Minimum = 0,
                Maximum = 100,
                IsSnapToTickEnabled = true,
                TickFrequency = 1,
                IsMoveToPointEnabled = false,
                Cursor = Cursors.Hand,
                FocusVisualStyle = KeyboardFocusStyle,
                Height = height,
                Template = (ControlTemplate)XamlReader.Parse(xaml)
            };

            DisableTouchGestures(slider);

            void UpdateValueFromX(double x)
            {
                double pad = Math.Min(halfThumb, slider.ActualWidth * 0.25);
                double usable = Math.Max(1.0, slider.ActualWidth - (2.0 * pad));
                double ratio = Math.Clamp((x - pad) / usable, 0.0, 1.0);
                double step = Math.Max(1.0, slider.TickFrequency);
                double raw = slider.Minimum + ratio * (slider.Maximum - slider.Minimum);
                double snapped = slider.Minimum + Math.Round((raw - slider.Minimum) / step) * step;
                slider.Value = Math.Clamp(snapped, slider.Minimum, slider.Maximum);
            }

            slider.PreviewTouchDown += (_, e) =>
            {
                if (!slider.IsEnabled) return;
                slider.CaptureTouch(e.TouchDevice);
                UpdateValueFromX(e.GetTouchPoint(slider).Position.X);
                e.Handled = true;
            };
            slider.PreviewTouchMove += (_, e) =>
            {
                if (!slider.AreAnyTouchesCaptured) return;
                UpdateValueFromX(e.GetTouchPoint(slider).Position.X);
                e.Handled = true;
            };
            slider.PreviewTouchUp += (_, e) =>
            {
                if (!slider.AreAnyTouchesCaptured) return;
                UpdateValueFromX(e.GetTouchPoint(slider).Position.X);
                slider.ReleaseTouchCapture(e.TouchDevice);
                e.Handled = true;
            };

            slider.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (e.StylusDevice != null || !slider.IsEnabled) return;
                slider.CaptureMouse();
                UpdateValueFromX(e.GetPosition(slider).X);
                e.Handled = true;
            };
            slider.PreviewMouseMove += (_, e) =>
            {
                if (e.StylusDevice != null || !slider.IsMouseCaptured) return;
                UpdateValueFromX(e.GetPosition(slider).X);
                e.Handled = true;
            };
            slider.PreviewMouseLeftButtonUp += (_, e) =>
            {
                if (e.StylusDevice != null || !slider.IsMouseCaptured) return;
                slider.ReleaseMouseCapture();
                e.Handled = true;
            };

            return slider;
        }

        #endregion
    }
}
