using Microsoft.Win32;
using Switcher.Models;
using Switcher.Services;
using Switcher.UI;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using static Switcher.UI.Loc;
using static Switcher.UI.UiControls;

namespace Switcher {
	internal enum SettingsPage {
		General,
		Hotkeys,
		Wheel,
		Keyboard,
		Excluded,
		Advanced
	}

	public partial class MainWindow : Window {
		private static readonly Lazy<BitmapImage> ActiveIconImage = new(() => LoadIcon("pack://application:,,,/ico/icon.ico"));
		private static readonly Lazy<BitmapImage> PausedIconImage = new(() => LoadIcon("pack://application:,,,/ico/icon-paused.ico"));

		private ScrollViewer? _scroll;
		private int _scrollThemeRevision = -1;
		private readonly string _versionText;

		private KeyboardHookService? _keyboardHook;
		private LayoutConverterService? _layoutConverter;
		private TextSwitchService? _textSwitchService;
		private RadialMenuWindow? _radialMenu;

		private AppConfig _config = new();
		private SettingsPage _page = SettingsPage.General;
		private int _previewSliceIndex;
		private long _deferredRebuildGeneration;
		private ContentControl? _wheelPreviewHost;
		private StackPanel? _languageRowsPanel;
		private Dictionary<string, double>? _pendingLanguageRowY;
		private string? _animatedLanguageName;

		private string? _selectedEditorLayout;
		private bool _editorShiftLayer;
		private uint? _selectedEditorScanCode;

		private List<RunningAppInfo> _runningApps = [];
		private bool _isCheckingUpdates;
		private UpdateCheckResult? _lastUpdateCheck;

		private TextBlock? _sidebarStatusText;
		private Ellipse? _sidebarStatusDot;
		private StackPanel? _sidebarStatusRow;
		private string _statusText = "Idling...";
		private string? _statusTooltip;
		private BadgeTone _statusTone = BadgeTone.Accent;

		private string? _inlineNoticeText;
		private BadgeTone _inlineNoticeTone = BadgeTone.Accent;

		private string? _capturePreviewText;
		private bool _isCapturingMain;
		private bool _isCapturingNav;
		private bool _isExiting;
		private bool _cleanedUp;
		private bool _elevatedNoticeShown;

		private long _menuShowGeneration;
		private bool _isHotkeySessionActive;
		private string? _pendingDefaultLayout;
		private int _pendingNavSteps;
		private bool _pendingClipboardToggle;
		private CancellationTokenSource? _wheelDelayCts;

		public MainWindow() {
			InitializeComponent();
			_versionText = GetVersionString();

			Closing += Window_Closing;
			Deactivated += Window_Deactivated;
			PreviewKeyDown += (_, e) => {
				if (e.Key == Key.Escape && ModalHost.Content != null) {
					CloseModal();
					e.Handled = true;
				}
			};
			SystemEvents.PowerModeChanged += OnPowerModeChanged;
			SystemEvents.SessionSwitch += OnSessionSwitch;
			SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
		}

		public void InitializeStartup() {
			InitializeTrayIcon();

			_config = ConfigService.Load(out string? configWarning);
			_config.PortableMode = ConfigService.IsPortableMode;
			ApplyAppearanceAndLocale();

			_layoutConverter = new LayoutConverterService(_config.UseDynamicSystemLayouts);
			_config.LayoutLoop = _layoutConverter.SanitizeLayoutLoop(_config.LayoutLoop);
			_textSwitchService = new TextSwitchService(_layoutConverter);

			_keyboardHook = new KeyboardHookService();
			_keyboardHook.DisplayUpdated += UpdateBindingText;
			_keyboardHook.StatusUpdated += UpdateStatusText;
			_keyboardHook.ListeningCanceled += RestoreOriginalText;
			_keyboardHook.ListeningStopped += ResetUI;
			_keyboardHook.HotkeyCaptured += HandleHotkeyCaptured;
			_keyboardHook.SingleKeyCaptured += HandleSingleKeyCaptured;
			_keyboardHook.SingleKeyCleared += HandleSingleKeyCleared;
			_keyboardHook.NavigationHotkeyPressed += HandleNavigationHotkeyPressed;
			_keyboardHook.BufferModeTogglePressed += HandleBufferModeTogglePressed;
			_keyboardHook.HotkeyHeldDown += HandleHotkeyHeldDown;
			_keyboardHook.HotkeyReleased += HandleHotkeyReleased;
			_keyboardHook.HotkeyCanceled += HandleHotkeyCanceled;
			_keyboardHook.HookInstallFailed += HandleHookInstallFailed;
			_keyboardHook.SetConfig(_config);

			_radialMenu = new RadialMenuWindow();
			_radialMenu.LayoutSelected += (targetLayout, clipboardMode) => {
				CancelPendingHotkeySession();
				if (clipboardMode)
					_ = ExecuteClipboardSwitchAsync(targetLayout);
				else
					_ = ExecuteSwitchAsync(targetLayout);
			};
			_radialMenu.Canceled += () => {
				CancelPendingHotkeySession();
				_keyboardHook.ClearPressedKeys();
			};

			bool elevatedAutostart = StartupService.IsElevatedEnabled();
			_config.StartElevated = elevatedAutostart;
			_config.StartWithWindows = elevatedAutostart || StartupService.IsEnabled();
			_statusText = T("Ready", "Ожидание");
			_statusTooltip = T("Select text and hold your hotkey", "Выделите текст и зажмите хоткей");
			_statusTone = BadgeTone.Success;

			RebuildTrayContextMenu();

			if (!_keyboardHook.IsHookInstalled)
				HandleHookInstallFailed(0);

			if (_keyboardHook.GetCurrentBindingText() == null) {
				_page = SettingsPage.Hotkeys;
				RebuildUi();
				Show();
			} else {
				_ = Dispatcher.InvokeAsync(TrimProcessMemory, DispatcherPriority.ApplicationIdle);
			}

			if (configWarning != null)
				MyNotifyIcon.ShowNotification("Switcher", configWarning);

			if (_layoutConverter.LoadWarnings.Count > 0)
				MyNotifyIcon.ShowNotification("Switcher", _layoutConverter.LoadWarnings[0]);
		}

		private void ApplyAppearanceAndLocale() {
			Loc.Apply(_config.Language);
			Theme.Apply(_config.Theme);
			Theme.ApplyWheelColors(
				_config.WheelAccentColor,
				_config.WheelBackgroundColor,
				_config.WheelSliceColor,
				_config.WheelTextColor
			);
			Background = Theme.Page;
			Foreground = Theme.Text;
			FontFamily = Theme.UiFont;
			Title = T("Switcher — Settings", "Switcher — Настройки");
			if (_scroll != null && _scrollThemeRevision != Theme.Revision) {
				_scroll.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = CreateThinScrollBarStyle();
				_scrollThemeRevision = Theme.Revision;
			}
			Theme.ApplyTitleBar(this);
		}

		private void InitializeTrayIcon() {
			try {
				MyNotifyIcon.ForceCreate(enablesEfficiencyMode: false);
				return;
			} catch (Exception ex) {
				LogService.Warn($"Initial tray icon creation failed ({ex.Message}); attempting stale icon recovery");
			}

			// If a previous instance crashed or was force-killed, Windows Explorer may still hold an
			// orphaned tray icon with the deterministic path-based GUID. Try removing it, then fall back to a fresh GUID.
			try {
				MyNotifyIcon.TrayIcon?.TryRemove();
				MyNotifyIcon.ForceCreate(enablesEfficiencyMode: false);
				LogService.Info("Tray icon created after removing stale icon");
				return;
			} catch (Exception) {
			}

			try {
				MyNotifyIcon.Id = Guid.NewGuid();
				MyNotifyIcon.ForceCreate(enablesEfficiencyMode: false);
				LogService.Info("Tray icon created using fallback GUID");
			} catch (Exception ex) {
				LogService.Error("Failed to create tray icon after fallback", ex);
			}
		}

		private static BitmapImage LoadIcon(string packUri) {
			var bmp = new BitmapImage();
			bmp.BeginInit();
			bmp.UriSource = new Uri(packUri);
			bmp.CacheOption = BitmapCacheOption.OnLoad;
			bmp.EndInit();
			bmp.Freeze();
			return bmp;
		}

		private void RebuildTrayContextMenu() {
			bool paused = _keyboardHook?.IsPaused == true;
			MyNotifyIcon.IconSource = paused ? PausedIconImage.Value : ActiveIconImage.Value;
			MyNotifyIcon.ToolTipText = paused ? T("Switcher (Paused)", "Switcher (На паузе)") : "Switcher";

			var menu = new ContextMenu {
				Background = Theme.Card,
				Foreground = Theme.Text,
				BorderBrush = Theme.CardBorder,
				BorderThickness = new Thickness(1),
				Padding = new Thickness(4),
				Template = CreateContextMenuTemplate()
			};

			menu.Items.Add(CreateTrayMenuItem(T("Settings", "Настройки"), (_, _) => ShowAndActivate()));

			if (_layoutConverter != null) {
				var clipMenu = CreateTraySubmenu(T("Convert clipboard", "Буфер обмена"));
				foreach (string layout in _layoutConverter.SanitizeLayoutLoop(_config.LayoutLoop)) {
					string target = layout;
					string label = $"{_layoutConverter.GetDisplayCode(layout)} — {Loc.FormatLayoutName(layout)}";
					clipMenu.Items.Add(CreateTrayMenuItem(label, (_, _) => _ = ExecuteClipboardSwitchAsync(target)));
				}
				if (clipMenu.Items.Count > 0)
					menu.Items.Add(clipMenu);
			}

			menu.Items.Add(CreateTrayMenuItem(paused ? T("Resume", "Возобновить") : T("Pause", "Пауза"), (_, _) => TogglePause()));
			menu.Items.Add(CreateTraySeparator());
			menu.Items.Add(CreateTrayMenuItem(T("Exit", "Выход"), (_, _) => ExitApp()));

			MyNotifyIcon.ContextMenu = menu;
		}

		private static ControlTemplate CreateContextMenuTemplate() {
			var template = new ControlTemplate(typeof(ContextMenu));
			var border = new FrameworkElementFactory(typeof(Border));
			border.SetValue(Border.BackgroundProperty, Theme.Card);
			border.SetValue(Border.BorderBrushProperty, Theme.CardBorder);
			border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
			border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
			border.SetValue(Border.PaddingProperty, new Thickness(4));

			var stack = new FrameworkElementFactory(typeof(StackPanel));
			stack.SetValue(Panel.IsItemsHostProperty, true);
			border.AppendChild(stack);
			template.VisualTree = border;
			return template;
		}

		private static MenuItem CreateTraySubmenu(string header) {
			var template = new ControlTemplate(typeof(MenuItem));
			var root = new FrameworkElementFactory(typeof(Grid));
			var border = new FrameworkElementFactory(typeof(Border), "itemBorder");
			border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
			border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
			border.SetValue(Border.PaddingProperty, new Thickness(12, 6, 10, 6));

			var dock = new FrameworkElementFactory(typeof(DockPanel));
			var arrow = new FrameworkElementFactory(typeof(TextBlock));
			arrow.SetValue(TextBlock.TextProperty, "›");
			arrow.SetValue(TextBlock.ForegroundProperty, Theme.Muted);
			arrow.SetValue(FrameworkElement.MarginProperty, new Thickness(12, 0, 0, 0));
			arrow.SetValue(DockPanel.DockProperty, Dock.Right);
			dock.AppendChild(arrow);

			var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
			presenter.SetValue(ContentPresenter.ContentSourceProperty, "Header");
			presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
			dock.AppendChild(presenter);
			border.AppendChild(dock);
			root.AppendChild(border);

			var popup = new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.Popup), "PART_Popup");
			popup.SetValue(System.Windows.Controls.Primitives.Popup.AllowsTransparencyProperty, true);
			popup.SetValue(System.Windows.Controls.Primitives.Popup.PlacementProperty, System.Windows.Controls.Primitives.PlacementMode.Right);
			popup.SetBinding(System.Windows.Controls.Primitives.Popup.IsOpenProperty, new System.Windows.Data.Binding("IsSubmenuOpen") {
				RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
			});

			var popBorder = new FrameworkElementFactory(typeof(Border));
			popBorder.SetValue(Border.BackgroundProperty, Theme.Card);
			popBorder.SetValue(Border.BorderBrushProperty, Theme.CardBorder);
			popBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
			popBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
			popBorder.SetValue(Border.PaddingProperty, new Thickness(4));

			var itemsHost = new FrameworkElementFactory(typeof(StackPanel));
			itemsHost.SetValue(Panel.IsItemsHostProperty, true);
			popBorder.AppendChild(itemsHost);
			popup.AppendChild(popBorder);
			root.AppendChild(popup);
			template.VisualTree = root;

			var hoverTrigger = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
			hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, Theme.Hover, "itemBorder"));
			template.Triggers.Add(hoverTrigger);

			return new MenuItem {
				Header = header,
				Foreground = Theme.Text,
				FontFamily = Theme.UiFont,
				FontSize = 13,
				Cursor = Cursors.Hand,
				Template = template
			};
		}

		private static MenuItem CreateTrayMenuItem(string header, RoutedEventHandler onClick) {
			var template = new ControlTemplate(typeof(MenuItem));
			var border = new FrameworkElementFactory(typeof(Border), "itemBorder");
			border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
			border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
			border.SetValue(Border.PaddingProperty, new Thickness(12, 6, 12, 6));

			var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
			presenter.SetValue(ContentPresenter.ContentSourceProperty, "Header");
			presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
			border.AppendChild(presenter);
			template.VisualTree = border;

			var hoverTrigger = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
			hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, Theme.Hover, "itemBorder"));
			template.Triggers.Add(hoverTrigger);

			var item = new MenuItem {
				Header = header,
				Foreground = Theme.Text,
				FontFamily = Theme.UiFont,
				FontSize = 13,
				Cursor = Cursors.Hand,
				Template = template
			};
			item.Click += onClick;
			return item;
		}

		private static Separator CreateTraySeparator() {
			var template = new ControlTemplate(typeof(Separator));
			var line = new FrameworkElementFactory(typeof(Border));
			line.SetValue(FrameworkElement.HeightProperty, 1.0);
			line.SetValue(Border.BackgroundProperty, Theme.CardBorder);
			template.VisualTree = line;

			return new Separator {
				Height = 1,
				Margin = new Thickness(6, 4, 6, 4),
				Template = template
			};
		}

		private void SelectPage(SettingsPage page) {
			if (page == _page)
				return;

			CancelActiveCapture();
			_inlineNoticeText = null;
			CloseModal();
			_page = page;

			if (page is SettingsPage.Wheel or SettingsPage.Keyboard &&
				_layoutConverter?.ReloadIfSystemLayoutsChanged() == true) {
				_config.LayoutLoop = _layoutConverter.SanitizeLayoutLoop(_config.LayoutLoop);
			}

			if (page == SettingsPage.Excluded)
				_runningApps = EnumerateOpenWindowApps();

			RebuildUi();
			_scroll?.ScrollToTop();
		}

		private void CloseModal() {
			if (ModalHost.Content == null)
				return;

			ModalHost.Content = null;
			SaveConfigWithNotice();
			RebuildUi();
		}

		private void OpenColorPickerModal(
			string title,
			string? configuredHex,
			Color effectiveColor,
			Action<string?> setter
		) {
			ModalHost.Content = ColorPickerControl.BuildModalOverlay(
				title,
				effectiveColor,
				configuredHex != null,
				BuildMiniWheelPreview,
				hex => {
					setter(hex);
					Theme.ApplyWheelColors(
						_config.WheelAccentColor,
						_config.WheelBackgroundColor,
						_config.WheelSliceColor,
						_config.WheelTextColor
					);
					RefreshWheelPreview();
				},
				CloseModal
			);
		}

		private FrameworkElement BuildMiniWheelPreview() {
			if (_layoutConverter == null)
				return new Grid();

			var (active, _) = PartitionLayouts(_config.LayoutLoop, _layoutConverter.AvailableLayouts);
			var items = active
				.Select(name => new RadialMenuItem(name, _layoutConverter.GetDisplayCode(name), Loc.FormatLayoutName(name)))
				.ToList();
			string? sourceCode = items.Count >= 2 ? items[^1].DisplayCode : null;

			return new Viewbox {
				Stretch = Stretch.Uniform,
				Child = RadialMenuWindow.CreatePreview(items, _previewSliceIndex, sourceCode, 150)
			};
		}

		private void ScheduleDeferredRebuild(int delayMs = 260, bool captureLanguageRows = false) {
			long gen = ++_deferredRebuildGeneration;
			SettingsPage targetPage = _page;
			_ = Dispatcher.InvokeAsync(async () => {
				await Task.Delay(delayMs);
				if (gen == _deferredRebuildGeneration && _page == targetPage && IsVisible && ModalHost.Content == null) {
					if (captureLanguageRows)
						CaptureLanguageRowPositions();
					RebuildUi();
				}
			});
		}

		private void CaptureLanguageRowPositions() {
			if (_languageRowsPanel == null || !_languageRowsPanel.IsLoaded)
				return;

			var positions = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
			foreach (UIElement child in _languageRowsPanel.Children) {
				if (child is FrameworkElement fe && fe.Tag is string name) {
					Point pt = fe.TranslatePoint(new Point(0, 0), _languageRowsPanel);
					positions[name] = pt.Y;
				}
			}

			if (positions.Count > 0)
				_pendingLanguageRowY = positions;
		}

		private void RebuildUi() {
			_deferredRebuildGeneration++;
			double offset = _scroll?.VerticalOffset ?? 0;
			_wheelPreviewHost = null;
			_languageRowsPanel = null;

			if (_scroll == null) {
				_scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
				_scrollThemeRevision = -1;
			}
			if (_scrollThemeRevision != Theme.Revision) {
				_scroll.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = CreateThinScrollBarStyle();
				_scrollThemeRevision = Theme.Revision;
			}

			var grid = new Grid();
			grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(224) });
			grid.ColumnDefinitions.Add(new ColumnDefinition());

			grid.Children.Add(BuildSidebar());

			var pagePanel = new StackPanel {
				Margin = new Thickness(32, 28, 32, 32),
				MaxWidth = _page is SettingsPage.Wheel or SettingsPage.Keyboard ? 940 : 680,
				HorizontalAlignment = HorizontalAlignment.Stretch
			};

			switch (_page) {
				case SettingsPage.General:
					BuildGeneralPage(pagePanel);
					break;
				case SettingsPage.Hotkeys:
					BuildHotkeysPage(pagePanel);
					break;
				case SettingsPage.Wheel:
					BuildWheelPage(pagePanel);
					break;
				case SettingsPage.Keyboard:
					BuildKeyboardPage(pagePanel);
					break;
				case SettingsPage.Excluded:
					BuildExcludedPage(pagePanel);
					break;
				case SettingsPage.Advanced:
					BuildAdvancedPage(pagePanel);
					break;
			}

			_scroll.Content = pagePanel;
			(_scroll.Parent as Grid)?.Children.Remove(_scroll);
			Grid.SetColumn(_scroll, 1);
			grid.Children.Add(_scroll);

			RootHost.Content = grid;
			_scroll.UpdateLayout();
			_scroll.ScrollToVerticalOffset(offset);
		}

		private Border BuildSidebar() {
			var dock = new DockPanel { Margin = new Thickness(14, 20, 14, 16) };

			var brand = new DockPanel { Margin = new Thickness(6, 0, 0, 22) };
			var logo = new Image {
				Source = ActiveIconImage.Value,
				Width = 32,
				Height = 32,
				Margin = new Thickness(0, 0, 10, 0),
				VerticalAlignment = VerticalAlignment.Center
			};
			DockPanel.SetDock(logo, Dock.Left);
			brand.Children.Add(logo);

			var brandText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
			var appName = Text("Switcher", 17, FontWeights.SemiBold, wrap: false);
			appName.FontFamily = Theme.DisplayFont;
			brandText.Children.Add(appName);
			brandText.Children.Add(Text(T("Layout utility", "Смена раскладки"), 11.5, brush: Theme.Muted, wrap: false));
			brand.Children.Add(brandText);
			DockPanel.SetDock(brand, Dock.Top);
			dock.Children.Add(brand);

			var footer = new StackPanel { Margin = new Thickness(6, 12, 6, 0) };
			_sidebarStatusRow = new StackPanel {
				Orientation = Orientation.Horizontal,
				VerticalAlignment = VerticalAlignment.Center,
				ToolTip = _statusTooltip
			};
			_sidebarStatusDot = new Ellipse {
				Width = 7,
				Height = 7,
				Fill = StatusBrush(_statusTone),
				VerticalAlignment = VerticalAlignment.Center,
				Margin = new Thickness(0, 1, 8, 0)
			};
			_sidebarStatusText = Text(_statusText, 12, FontWeights.Medium, Theme.Secondary, wrap: false);
			_sidebarStatusRow.Children.Add(_sidebarStatusDot);
			_sidebarStatusRow.Children.Add(_sidebarStatusText);
			footer.Children.Add(_sidebarStatusRow);

			var ver = Text(_versionText, 11.5, brush: Theme.Muted, wrap: false);
			ver.FontFamily = Theme.MonoFont;
			ver.Margin = new Thickness(15, 4, 0, 0);
			footer.Children.Add(ver);

			DockPanel.SetDock(footer, Dock.Bottom);
			dock.Children.Add(footer);

			var nav = new StackPanel();
			foreach (SettingsPage page in Enum.GetValues<SettingsPage>())
				nav.Children.Add(BuildNavItem(page));
			dock.Children.Add(nav);

			return new Border {
				Background = Theme.Sidebar,
				BorderBrush = Theme.CardBorder,
				BorderThickness = new Thickness(0, 0, 1, 0),
				Child = dock
			};
		}

		private Border BuildNavItem(SettingsPage page) {
			bool active = page == _page;
			var row = new StackPanel { Orientation = Orientation.Horizontal };
			row.Children.Add(new TextBlock {
				Text = PageGlyph(page),
				FontFamily = Theme.Icons,
				FontSize = 15,
				Width = 20,
				TextAlignment = TextAlignment.Center,
				Foreground = active ? Theme.Accent : Theme.Secondary,
				VerticalAlignment = VerticalAlignment.Center,
				Margin = new Thickness(0, 0, 10, 0)
			});
			row.Children.Add(Text(PageName(page), 13.5, active ? FontWeights.SemiBold : FontWeights.Normal, active ? Theme.Text : Theme.Secondary, wrap: false));

			var item = new Border {
				Background = active ? Theme.AccentSoft : Brushes.Transparent,
				CornerRadius = new CornerRadius(8),
				Padding = new Thickness(10, 8, 10, 8),
				Margin = new Thickness(0, 0, 0, 2),
				Cursor = Cursors.Hand,
				Child = row
			};
			if (!active) {
				item.MouseEnter += (_, _) => item.Background = Theme.Hover;
				item.MouseLeave += (_, _) => item.Background = Brushes.Transparent;
			}
			item.MouseLeftButtonUp += (_, e) => {
				e.Handled = true;
				SelectPage(page);
			};
			return item;
		}

		private static string PageName(SettingsPage page) => page switch {
			SettingsPage.General => T("General", "Основные"),
			SettingsPage.Hotkeys => T("Hotkeys", "Клавиши"),
			SettingsPage.Wheel => T("Wheel & languages", "Колесо и языки"),
			SettingsPage.Keyboard => T("Keyboard layouts", "Клавиатура"),
			SettingsPage.Excluded => T("Excluded apps", "Исключения"),
			_ => T("Advanced", "Дополнительно")
		};

		private static string PageGlyph(SettingsPage page) => page switch {
			SettingsPage.General => "\uE713",
			SettingsPage.Hotkeys => "\uE765",
			SettingsPage.Wheel => "\uE8EE",
			SettingsPage.Keyboard => "\uE92E",
			SettingsPage.Excluded => "\uE711",
			_ => "\uE90F"
		};

		private static Brush StatusBrush(BadgeTone tone) => tone switch {
			BadgeTone.Success => Theme.Success,
			BadgeTone.Warning => Theme.Warning,
			BadgeTone.Error => Theme.Error,
			BadgeTone.Accent => Theme.Accent,
			_ => Theme.Muted
		};

		private void SetStatus(string text, BadgeTone tone, string? tooltip = null) {
			_statusText = text;
			_statusTone = tone;
			_statusTooltip = tooltip;
			if (_sidebarStatusText != null)
				_sidebarStatusText.Text = text;
			if (_sidebarStatusDot != null)
				_sidebarStatusDot.Fill = StatusBrush(tone);
			if (_sidebarStatusRow != null)
				_sidebarStatusRow.ToolTip = tooltip;
		}

		private void ShowInlineNotice(string message, BadgeTone tone) {
			_inlineNoticeText = message;
			_inlineNoticeTone = tone;
			if (IsVisible)
				RebuildUi();
		}

		private static Version GetCurrentVersion() {
			var asm = Assembly.GetExecutingAssembly();
			string? info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
			if (UpdateService.TryParseSemVer(info, out Version? parsed) && parsed != null)
				return parsed;

			return asm.GetName().Version ?? new Version(1, 0, 0);
		}

		private static string GetVersionString() {
			var asm = Assembly.GetExecutingAssembly();
			string? info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
			return FormatVersionString(info, asm.GetName().Version);
		}

		internal static string FormatVersionString(string? informationalVersion, Version? assemblyVersion) {
			if (!string.IsNullOrWhiteSpace(informationalVersion)) {
				int plus = informationalVersion.IndexOf('+');
				return "v" + (plus >= 0 ? informationalVersion[..plus] : informationalVersion);
			}

			return assemblyVersion != null
				? $"v{assemblyVersion.Major}.{assemblyVersion.Minor}.{assemblyVersion.Build}"
				: "v1.0.0";
		}

		internal void PrepareForExit() {
			_isExiting = true;
			Cleanup();
		}

		private void Window_Closing(object? sender, CancelEventArgs e) {
			if (!_isExiting) {
				e.Cancel = true;
				HideAndReleaseUi();
			}
		}

		private void HideAndReleaseUi() {
			CancelActiveCapture(rebuild: false);
			_deferredRebuildGeneration++;
			if (ModalHost.Content != null)
				SaveConfigWithNotice();

			Hide();
			ReleaseSettingsUi();
			_ = Dispatcher.InvokeAsync(TrimProcessMemory, DispatcherPriority.ApplicationIdle);
		}

		private void ReleaseSettingsUi() {
			ModalHost.Content = null;
			RootHost.Content = null;
			if (_scroll != null) {
				_scroll.Content = null;
				_scroll = null;
				_scrollThemeRevision = -1;
			}
			_wheelPreviewHost = null;
			_languageRowsPanel = null;
			_pendingLanguageRowY = null;
			_animatedLanguageName = null;
			_sidebarStatusText = null;
			_sidebarStatusDot = null;
			_sidebarStatusRow = null;
			_runningApps.Clear();
		}

		[DllImport("kernel32.dll", SetLastError = true)]
		private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

		private static void TrimProcessMemory() {
			GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
			GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
			GC.WaitForPendingFinalizers();
			GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
			GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);

			// Return unused cold pages (startup/WPF software buffers) back to the OS while hidden in tray.
			try {
				using var proc = Process.GetCurrentProcess();
				SetProcessWorkingSetSize(proc.Handle, new IntPtr(-1), new IntPtr(-1));
			} catch (Exception) {
			}
		}

		private void Window_Deactivated(object? sender, EventArgs e) {
			CancelActiveCapture();
		}

		private void CancelActiveCapture(bool rebuild = true) {
			if (!_isCapturingMain && !_isCapturingNav)
				return;

			_isCapturingMain = false;
			_isCapturingNav = false;
			_capturePreviewText = null;
			_keyboardHook?.StopCapturing();
			if (rebuild && IsVisible)
				RebuildUi();
		}

		protected override void OnClosed(EventArgs e) {
			Cleanup();
			base.OnClosed(e);
		}

		private void Cleanup() {
			if (_cleanedUp)
				return;

			_cleanedUp = true;
			CancelPendingHotkeySession();
			SystemEvents.PowerModeChanged -= OnPowerModeChanged;
			SystemEvents.SessionSwitch -= OnSessionSwitch;
			SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
			_radialMenu?.ForceClose();
			MyNotifyIcon?.Dispose();
			_keyboardHook?.Dispose();
		}

		private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) {
			if (e.Category != UserPreferenceCategory.General || _config.Theme != "system")
				return;

			Dispatcher.InvokeAsync(() => {
				int prevRev = Theme.Revision;
				ApplyAppearanceAndLocale();
				if (Theme.Revision != prevRev) {
					RebuildTrayContextMenu();
					if (IsVisible)
						RebuildUi();
				}
			});
		}

		private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e) {
			if (e.Mode == PowerModes.Suspend) {
				Dispatcher.InvokeAsync(() => {
					CancelPendingHotkeySession();
					_radialMenu?.HideMenu();
					_keyboardHook?.ClearPressedKeys();
				});
			} else if (e.Mode == PowerModes.Resume) {
				Dispatcher.InvokeAsync(() => _keyboardHook?.Reinstall());
			}
		}

		private void OnSessionSwitch(object sender, SessionSwitchEventArgs e) {
			if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.RemoteDisconnect or SessionSwitchReason.ConsoleDisconnect) {
				Dispatcher.InvokeAsync(() => {
					CancelPendingHotkeySession();
					_radialMenu?.HideMenu();
					_keyboardHook?.ClearPressedKeys();
				});
			} else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.RemoteConnect or SessionSwitchReason.ConsoleConnect) {
				Dispatcher.InvokeAsync(() => _keyboardHook?.Reinstall());
			}
		}

		private void HandleHookInstallFailed(int win32Error) {
			Dispatcher.InvokeAsync(() => {
				SetStatus(T("Hook failed", "Ошибка хука"), BadgeTone.Error);
				MyNotifyIcon.ShowNotification(
					"Switcher",
					win32Error != 0
						? T($"Keyboard hook failed to install (error {win32Error}).", $"Не удалось установить хук клавиатуры (ошибка {win32Error}).")
						: T("Keyboard hook failed to install. Check log for details.", "Не удалось установить хук клавиатуры. Подробности в логе.")
				);
			});
		}

		private void StartMainHotkeyCapture() {
			_isCapturingNav = false;
			_isCapturingMain = true;
			_capturePreviewText = null;
			_inlineNoticeText = null;
			_keyboardHook?.StartCapturing(singleKey: false);
			RebuildUi();
		}

		private void StartNavHotkeyCapture() {
			_isCapturingMain = false;
			_isCapturingNav = true;
			_capturePreviewText = null;
			_inlineNoticeText = null;
			_keyboardHook?.StartCapturing(singleKey: true);
			RebuildUi();
		}

		private void UpdateBindingText(string text) {
			Dispatcher.InvokeAsync(() => {
				if (!_isCapturingMain && !_isCapturingNav)
					return;

				_capturePreviewText = string.IsNullOrEmpty(text) ? null : text;
				if (IsVisible && _page == SettingsPage.Hotkeys)
					RebuildUi();
			});
		}

		private void UpdateStatusText(string status) {
			Dispatcher.InvokeAsync(() => {
				if (status == "Idling...") {
					if (_keyboardHook?.IsPaused == true)
						SetStatus(T("Paused", "На паузе"), BadgeTone.Warning);
					else
						SetStatus(T("Idling", "Ожидание"), BadgeTone.Success);
				} else {
					string localized = status.StartsWith("Listening...", StringComparison.Ordinal)
						? T(status, status.Replace("Listening...", "Ожидание клавиш...", StringComparison.Ordinal))
						: status;
					SetStatus(localized, BadgeTone.Accent);
				}
			});
		}

		private void RestoreOriginalText() {
			Dispatcher.InvokeAsync(() => {
				_capturePreviewText = null;
				if (IsVisible && _page == SettingsPage.Hotkeys)
					RebuildUi();
			});
		}

		private void ResetUI() {
			Dispatcher.InvokeAsync(() => {
				_isCapturingMain = false;
				_isCapturingNav = false;
				_capturePreviewText = null;
				if (_keyboardHook?.IsPaused == true)
					SetStatus(T("Paused", "На паузе"), BadgeTone.Warning);
				else
					SetStatus(T("Idling", "Ожидание"), BadgeTone.Success);

				if (IsVisible && _page == SettingsPage.Hotkeys)
					RebuildUi();
			});
		}

		internal static (bool Accepted, bool ClearNavKey) EvaluateCapturedMainHotkey(
			List<int> keys,
			int? currentNavigationKey,
			Func<List<int>, bool> isWindowsLayoutHotkey,
			bool distinguishLeftRight = false
		) {
			if (isWindowsLayoutHotkey(keys))
				return (false, false);

			bool clearNav = KeyboardHookService.HotkeyContainsKey(keys, currentNavigationKey, distinguishLeftRight);
			return (true, clearNav);
		}

		private void HandleHotkeyCaptured(List<int> keys) {
			Dispatcher.InvokeAsync(() => {
				if (!_isCapturingMain)
					return;

				_isCapturingMain = false;
				_capturePreviewText = null;

				var (accepted, clearNav) = EvaluateCapturedMainHotkey(
					keys,
					_config.NavigationKey,
					KeyboardHookService.IsWindowsLayoutHotkey,
					_config.DistinguishLeftRightModifiers
				);
				if (!accepted) {
					_keyboardHook?.ClearPressedKeys();
					ShowInlineNotice(
						T("This hotkey is already used by Windows to switch layouts. Choose another.", "Это сочетание уже используется Windows для смены раскладки. Выберите другое."),
						BadgeTone.Warning
					);
					return;
				}

				if (clearNav)
					_config.NavigationKey = null;

				_config.HotkeyKeys = keys;
				bool saved = SaveConfigWithNotice();
				_keyboardHook?.SetConfig(_config);
				_keyboardHook?.ClearPressedKeys();

				string? text = _keyboardHook?.GetCurrentBindingText();
				if (saved) {
					string message = clearNav
						? T($"Saved: {text} (overlapping navigation key cleared)", $"Сохранено: {text} (пересекающаяся клавиша навигации очищена)")
						: T($"Saved: {text}", $"Сохранено: {text}");
					ShowInlineNotice(message, BadgeTone.Success);
				} else {
					RebuildUi();
				}
			});
		}

		private void HandleSingleKeyCaptured(int key) {
			Dispatcher.InvokeAsync(() => {
				if (!_isCapturingNav)
					return;

				_isCapturingNav = false;
				_capturePreviewText = null;

				if (_keyboardHook != null && _keyboardHook.OverlapsMainHotkey(key)) {
					_keyboardHook.ClearPressedKeys();
					ShowInlineNotice(
						T("Navigation key cannot overlap the main hotkey combination.", "Клавиша навигации не может совпадать с главной комбинацией."),
						BadgeTone.Warning
					);
					return;
				}

				_config.NavigationKey = key;
				bool saved = SaveConfigWithNotice();
				_keyboardHook?.SetConfig(_config);
				_keyboardHook?.ClearPressedKeys();

				string text = KeyboardHookService.FormatVirtualKey(key);
				if (saved)
					ShowInlineNotice(T($"Navigation key saved: {text}", $"Клавиша навигации сохранена: {text}"), BadgeTone.Success);
				else
					RebuildUi();
			});
		}

		private void HandleSingleKeyCleared() {
			Dispatcher.InvokeAsync(() => {
				if (!_isCapturingNav)
					return;

				_isCapturingNav = false;
				_capturePreviewText = null;
				ClearNavigationKey();
			});
		}

		private void ClearMainHotkey() {
			CancelActiveCapture();
			_config.HotkeyKeys = null;
			bool saved = SaveConfigWithNotice();
			_keyboardHook?.SetConfig(_config);
			_keyboardHook?.ClearPressedKeys();

			if (saved)
				ShowInlineNotice(T("Main hotkey cleared", "Главная комбинация очищена"), BadgeTone.Neutral);
			else
				RebuildUi();
		}

		private void ClearNavigationKey() {
			CancelActiveCapture();
			_config.NavigationKey = null;
			bool saved = SaveConfigWithNotice();
			_keyboardHook?.SetConfig(_config);
			_keyboardHook?.ClearPressedKeys();

			if (saved)
				ShowInlineNotice(T("Navigation key cleared", "Клавиша навигации очищена"), BadgeTone.Neutral);
			else
				RebuildUi();
		}

		private bool SaveConfigWithNotice() {
			if (ConfigService.Save(_config))
				return true;

			string err = T("Failed to save configuration. Check log for details.", "Не удалось сохранить настройки. Подробности в логе.");
			if (IsVisible)
				ShowInlineNotice(err, BadgeTone.Error);
			else
				MyNotifyIcon.ShowNotification("Switcher", err);
			return false;
		}

		internal static int ParseWheelDelayMs(string? raw, int fallback) {
			if (int.TryParse(raw?.Trim(), out int parsed))
				return Math.Clamp(parsed, 0, 1000);

			return Math.Clamp(fallback, 0, 1000);
		}

		private void HandleNavigationHotkeyPressed() {
			Dispatcher.InvokeAsync(() => {
				if (_radialMenu?.IsMenuOpen == true) {
					_radialMenu.NextItem();
				} else if (_isHotkeySessionActive) {
					_pendingNavSteps++;
					try {
						_wheelDelayCts?.Cancel();
					} catch (ObjectDisposedException) {
					}
				}
			});
		}

		private void HandleBufferModeTogglePressed() {
			Dispatcher.InvokeAsync(() => {
				if (_radialMenu?.IsMenuOpen == true) {
					_radialMenu.ToggleClipboardMode();
				} else if (_isHotkeySessionActive) {
					_pendingClipboardToggle = !_pendingClipboardToggle;
					try {
						_wheelDelayCts?.Cancel();
					} catch (ObjectDisposedException) {
					}
				}
			});
		}

		private void CancelPendingHotkeySession() {
			_menuShowGeneration++;
			_isHotkeySessionActive = false;
			_pendingDefaultLayout = null;
			_pendingNavSteps = 0;
			_pendingClipboardToggle = false;

			if (_wheelDelayCts != null) {
				try {
					_wheelDelayCts.Cancel();
				} catch (ObjectDisposedException) {
				}
				_wheelDelayCts.Dispose();
				_wheelDelayCts = null;
			}
		}

		private void HandleHotkeyHeldDown() {
			_ = Dispatcher.InvokeAsync(HandleHotkeyHeldDownAsync);
		}

		private async Task HandleHotkeyHeldDownAsync() {
			if (_layoutConverter == null || _textSwitchService == null || _radialMenu == null)
				return;

			if (_config.Theme == "system")
				Theme.Apply(_config.Theme);

			if (_layoutConverter.ReloadIfSystemLayoutsChanged()) {
				_config.LayoutLoop = _layoutConverter.SanitizeLayoutLoop(_config.LayoutLoop);
				RebuildTrayContextMenu();
			}

			var sanitizedLoop = _layoutConverter.SanitizeLayoutLoop(_config.LayoutLoop);
			if (sanitizedLoop.Count == 0)
				return;

			string? currentLayoutName = _textSwitchService.GetCurrentLayoutName();
			string? currentDisplayCode = currentLayoutName != null
				? _layoutConverter.GetDisplayCode(currentLayoutName)
				: null;
			var ordered = BuildOrderedLayouts(sanitizedLoop, currentLayoutName);

			var menuItems = ordered
				.Select(name => new RadialMenuItem(name, _layoutConverter.GetDisplayCode(name), Loc.FormatLayoutName(name)))
				.ToList();

			CancelPendingHotkeySession();
			long generation = ++_menuShowGeneration;
			_isHotkeySessionActive = true;
			_pendingDefaultLayout = ordered[0];

			Task<(bool Found, int X, int Y)> caretTask = _config.OpenMenuAtCaret
				? _textSwitchService.TryGetCaretScreenPositionAsync()
				: Task.FromResult((false, 0, 0));

			if (_config.WheelDelayMs > 0) {
				_wheelDelayCts = new CancellationTokenSource();
				CancellationToken token = _wheelDelayCts.Token;
				try {
					await Task.Delay(_config.WheelDelayMs, token);
				} catch (OperationCanceledException) {
				}
			}

			if (generation != _menuShowGeneration || !_isHotkeySessionActive)
				return;

			(int X, int Y)? anchor = null;
			var (found, cx, cy) = await caretTask;
			if (generation != _menuShowGeneration || !_isHotkeySessionActive)
				return;

			if (found)
				anchor = (cx, cy);

			int? bufferVk = _keyboardHook?.GetBufferToggleVirtualKey();
			string? bufferHint = bufferVk.HasValue ? KeyboardHookService.FormatVirtualKey(bufferVk.Value) : null;

			_radialMenu.ShowMenu(
				menuItems,
				anchor,
				currentDisplayCode,
				_config.WheelSizePercent,
				_config.WheelAnimations,
				bufferHint
			);

			int queuedSteps = _pendingNavSteps;
			bool toggleClip = _pendingClipboardToggle;
			_pendingNavSteps = 0;
			_pendingClipboardToggle = false;
			for (int i = 0; i < queuedSteps; i++)
				_radialMenu.NextItem();
			if (toggleClip)
				_radialMenu.ToggleClipboardMode();
		}

		internal static List<string> BuildOrderedLayouts(List<string> sanitizedLoop, string? currentLayoutName) {
			var ordered = new List<string>(sanitizedLoop.Count);
			int curIdx = currentLayoutName != null
				? sanitizedLoop.FindIndex(l => string.Equals(l, currentLayoutName, StringComparison.OrdinalIgnoreCase))
				: -1;

			if (curIdx >= 0) {
				for (int i = 1; i <= sanitizedLoop.Count; i++)
					ordered.Add(sanitizedLoop[(curIdx + i) % sanitizedLoop.Count]);
			} else {
				ordered.AddRange(sanitizedLoop);
			}

			return ordered;
		}

		private void HandleHotkeyCanceled() {
			Dispatcher.InvokeAsync(() => {
				CancelPendingHotkeySession();
				_radialMenu?.HideMenu();
			});
		}

		private void HandleHotkeyReleased() {
			Dispatcher.InvokeAsync(() => {
				bool wasActive = _isHotkeySessionActive;
				string? pendingDefault = _pendingDefaultLayout;
				bool pendingClipboard = _pendingClipboardToggle;
				CancelPendingHotkeySession();

				if (_radialMenu != null && _radialMenu.IsMenuOpen) {
					string? targetLayout = _radialMenu.SelectedLayoutName;
					bool clipboardMode = _radialMenu.IsClipboardMode;
					_radialMenu.HideMenu();

					if (!string.IsNullOrEmpty(targetLayout)) {
						if (clipboardMode)
							_ = ExecuteClipboardSwitchAsync(targetLayout);
						else
							_ = ExecuteSwitchAsync(targetLayout);
					}
					return;
				}

				if (wasActive && !string.IsNullOrEmpty(pendingDefault)) {
					if (pendingClipboard)
						_ = ExecuteClipboardSwitchAsync(pendingDefault);
					else
						_ = ExecuteSwitchAsync(pendingDefault);
				}
			});
		}

		private async Task ExecuteSwitchAsync(string targetLayout) {
			if (_textSwitchService == null)
				return;

			try {
				_radialMenu?.HideMenu();
				_keyboardHook?.ClearPressedKeys();

				var outcome = await _textSwitchService.SwitchToSpecificLayoutAsync(
					targetLayout,
					_config.ChangeLanguageToTarget,
					_config.LayoutLoop,
					_config.CopyTimeoutMs,
					_config.PasteRestoreDelayMs,
					_config.ExcludedProcesses
				);

				UpdateStatusForOutcome(outcome);
			} catch (Exception ex) {
				LogService.Error("Unhandled error in ExecuteSwitchAsync", ex);
			}
		}

		private async Task ExecuteClipboardSwitchAsync(string targetLayout) {
			if (_textSwitchService == null)
				return;

			try {
				_radialMenu?.HideMenu();
				_keyboardHook?.ClearPressedKeys();

				var outcome = await _textSwitchService.SwitchClipboardTextAsync(targetLayout, _config.LayoutLoop);
				if (outcome == SwitchOutcome.Switched) {
					SetStatus(T("Clipboard converted", "Буфер конвертирован"), BadgeTone.Success);
					string code = _layoutConverter?.GetDisplayCode(targetLayout) ?? targetLayout;
					MyNotifyIcon.ShowNotification("Switcher", T($"Clipboard converted to {code}.", $"Буфер обмена переведён в {code}."));
				} else if (outcome == SwitchOutcome.NoSelection) {
					SetStatus(T("Clipboard is empty", "Буфер пуст"), BadgeTone.Warning);
				} else {
					UpdateStatusForOutcome(outcome);
				}
			} catch (Exception ex) {
				LogService.Error("Unhandled error in ExecuteClipboardSwitchAsync", ex);
			}
		}

		private void UpdateStatusForOutcome(SwitchOutcome outcome) {
			if (_isCapturingMain || _isCapturingNav || _keyboardHook?.IsPaused == true)
				return;

			BadgeTone tone = outcome switch {
				SwitchOutcome.Switched => BadgeTone.Success,
				SwitchOutcome.Failed or SwitchOutcome.ElevatedWindow => BadgeTone.Error,
				SwitchOutcome.NoSelection or SwitchOutcome.CopyTimeout or SwitchOutcome.ClipboardBusy or SwitchOutcome.ModifiersTimeout => BadgeTone.Warning,
				_ => BadgeTone.Neutral
			};
			SetStatus(GetLocalizedStatusForOutcome(outcome), tone, GetLocalizedStatusTooltipForOutcome(outcome));

			if (outcome == SwitchOutcome.ElevatedWindow && !_elevatedNoticeShown) {
				_elevatedNoticeShown = true;
				MyNotifyIcon.ShowNotification(
					"Switcher",
					T(
						"Cannot switch text in an elevated (Administrator) window unless Switcher also runs as Administrator.",
						"Нельзя конвертировать текст в окне с правами администратора, пока Switcher не запущен от имени администратора."
					)
				);
			}
		}

		internal static string GetLocalizedStatusForOutcome(SwitchOutcome outcome) {
			return outcome switch {
				SwitchOutcome.Switched => T("Switched", "Текст заменён"),
				SwitchOutcome.NoSelection => T("No text selected", "Текст не выделен"),
				SwitchOutcome.CopyTimeout => T("Nothing copied", "Ничего не скопировано"),
				SwitchOutcome.NoChange => T("Already in target layout", "Уже в нужной раскладке"),
				SwitchOutcome.ExcludedProcess => T("App excluded", "Окно в исключениях"),
				SwitchOutcome.ElevatedWindow => T("Admin rights required", "Нужны права админа"),
				SwitchOutcome.ModifiersTimeout => T("Keys still held", "Клавиши не отпущены"),
				SwitchOutcome.ClipboardBusy => T("Clipboard busy", "Буфер обмена занят"),
				SwitchOutcome.Failed => T("Switch failed", "Ошибка замены"),
				_ => T("Ready", "Ожидание")
			};
		}

		internal static string GetLocalizedStatusTooltipForOutcome(SwitchOutcome outcome) {
			return outcome switch {
				SwitchOutcome.Switched => T("Selected text converted successfully.", "Выделенный текст успешно переведён."),
				SwitchOutcome.NoSelection => T("Select text first, or switch to Clipboard mode.", "Сначала выделите текст или используйте режим «Буфер»."),
				SwitchOutcome.CopyTimeout => T("No text was selected, or the active app did not respond to Ctrl+C within the timeout.", "Текст не выделен, либо активное окно не ответило на Ctrl+C за отведённый таймаут."),
				SwitchOutcome.NoChange => T("Selected text already matches the target layout.", "В тексте нет символов для конвертации в выбранный язык."),
				SwitchOutcome.ExcludedProcess => T("Active window belongs to an excluded process.", "Активное окно находится в списке исключений."),
				SwitchOutcome.ElevatedWindow => T("Target window runs as Administrator. Restart Switcher as Administrator to convert text there.", "Целевое окно запущено от администратора. Перезапустите Switcher от администратора."),
				SwitchOutcome.ModifiersTimeout => T("Release Ctrl/Shift/Alt so Switcher can paste the converted text.", "Отпустите Ctrl/Shift/Alt, чтобы Switcher смог выполнить замену."),
				SwitchOutcome.ClipboardBusy => T("Another app is locking the clipboard.", "Другая программа заблокировала доступ к буферу обмена."),
				SwitchOutcome.Failed => T("Unexpected error during switch. Check log.txt for details.", "Непредвиденная ошибка. Подробности записаны в log.txt."),
				_ => T("Select text and hold your hotkey.", "Выделите текст и зажмите хоткей.")
			};
		}

		internal static string GetStatusTextForOutcome(SwitchOutcome outcome) {
			return outcome switch {
				SwitchOutcome.Switched => "Switched",
				SwitchOutcome.NoSelection => "No text selected",
				SwitchOutcome.CopyTimeout => "Copy timed out",
				SwitchOutcome.NoChange => "Already in target layout",
				SwitchOutcome.ExcludedProcess => "Skipped (excluded app)",
				SwitchOutcome.ElevatedWindow => "Skipped (admin window)",
				SwitchOutcome.ModifiersTimeout => "Aborted (keys held)",
				SwitchOutcome.ClipboardBusy => "Clipboard busy",
				SwitchOutcome.Failed => "Switch failed (see log)",
				_ => "Idling..."
			};
		}

		private void TogglePause(bool deferRebuild = false) {
			if (_keyboardHook == null)
				return;

			bool paused = !_keyboardHook.IsPaused;
			_keyboardHook.IsPaused = paused;
			RebuildTrayContextMenu();

			if (!_isCapturingMain && !_isCapturingNav)
				SetStatus(paused ? T("Paused", "На паузе") : T("Ready", "Ожидание"), paused ? BadgeTone.Warning : BadgeTone.Success);

			if (IsVisible) {
				if (deferRebuild)
					ScheduleDeferredRebuild(260);
				else
					RebuildUi();
			}
		}

		private void ExitApp() {
			PrepareForExit();
			Application.Current.Shutdown();
		}

		private void MyNotifyIcon_TrayMouseDoubleClick(object sender, RoutedEventArgs e) {
			if (IsVisible)
				HideAndReleaseUi();
			else
				ShowAndActivate();
		}

		public void ShowAndActivate() {
			ApplyAppearanceAndLocale();
			if (_page is SettingsPage.Wheel or SettingsPage.Keyboard &&
				_layoutConverter?.ReloadIfSystemLayoutsChanged() == true) {
				_config.LayoutLoop = _layoutConverter.SanitizeLayoutLoop(_config.LayoutLoop);
			}
			if (_page == SettingsPage.Excluded)
				_runningApps = EnumerateOpenWindowApps();

			RebuildTrayContextMenu();
			RebuildUi();
			Show();
			WindowState = WindowState.Normal;
			Activate();
		}
	}
}
