using Microsoft.Win32;
using Switcher.Models;
using Switcher.Services;
using Switcher.UI;
using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using static Switcher.UI.Loc;
using static Switcher.UI.UiControls;

namespace Switcher {
	internal enum SettingsPage {
		General,
		Hotkeys,
		Wheel,
		Excluded,
		Advanced
	}

	public partial class MainWindow : Window {
		private static readonly Lazy<BitmapImage> ActiveIconImage = new(() => LoadIcon("pack://application:,,,/ico/icon.ico"));
		private static readonly Lazy<BitmapImage> PausedIconImage = new(() => LoadIcon("pack://application:,,,/ico/icon-paused.ico"));

		private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
		private readonly string _versionText;

		private KeyboardHookService? _keyboardHook;
		private LayoutConverterService? _layoutConverter;
		private TextSwitchService? _textSwitchService;
		private RadialMenuWindow? _radialMenu;

		private AppConfig _config = new();
		private SettingsPage _page = SettingsPage.General;
		private int _previewSliceIndex;
		private List<RunningAppInfo> _runningApps = [];

		private TextBlock? _sidebarStatusText;
		private Ellipse? _sidebarStatusDot;
		private string _statusText = "Idling...";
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
		private CancellationTokenSource? _wheelDelayCts;

		public MainWindow() {
			InitializeComponent();
			_versionText = GetVersionString();

			Closing += Window_Closing;
			Deactivated += Window_Deactivated;
			SystemEvents.PowerModeChanged += OnPowerModeChanged;
			SystemEvents.SessionSwitch += OnSessionSwitch;
			SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
		}

		public void InitializeStartup() {
			InitializeTrayIcon();

			_config = ConfigService.Load(out string? configWarning);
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
			_keyboardHook.HotkeyHeldDown += HandleHotkeyHeldDown;
			_keyboardHook.HotkeyReleased += HandleHotkeyReleased;
			_keyboardHook.HotkeyCanceled += HandleHotkeyCanceled;
			_keyboardHook.HookInstallFailed += HandleHookInstallFailed;
			_keyboardHook.SetConfig(_config);

			_radialMenu = new RadialMenuWindow();
			_radialMenu.LayoutSelected += targetLayout => {
				CancelPendingHotkeySession();
				_ = ExecuteSwitchAsync(targetLayout);
			};
			_radialMenu.Canceled += () => {
				CancelPendingHotkeySession();
				_keyboardHook.ClearPressedKeys();
			};

			_config.StartWithWindows = StartupService.IsEnabled();
			_statusText = T("Idling", "Ожидание");
			_statusTone = BadgeTone.Success;

			RebuildTrayContextMenu();
			RebuildUi();

			if (!_keyboardHook.IsHookInstalled)
				HandleHookInstallFailed(0);

			if (_keyboardHook.GetCurrentBindingText() == null) {
				_page = SettingsPage.Hotkeys;
				RebuildUi();
				Show();
			}

			if (configWarning != null)
				MyNotifyIcon.ShowNotification("Switcher", configWarning);

			if (_layoutConverter.LoadWarnings.Count > 0)
				MyNotifyIcon.ShowNotification("Switcher", _layoutConverter.LoadWarnings[0]);
		}

		private void ApplyAppearanceAndLocale() {
			Loc.Apply(_config.Language);
			Theme.Apply(_config.Theme);
			Background = Theme.Page;
			Foreground = Theme.Text;
			FontFamily = Theme.UiFont;
			Title = T("Switcher — Settings", "Switcher — Настройки");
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
			_page = page;

			if (page == SettingsPage.Wheel && _layoutConverter?.ReloadIfSystemLayoutsChanged() == true)
				_config.LayoutLoop = _layoutConverter.SanitizeLayoutLoop(_config.LayoutLoop);

			if (page == SettingsPage.Excluded)
				_runningApps = EnumerateOpenWindowApps();

			RebuildUi();
			_scroll.ScrollToTop();
		}

		private void RebuildUi() {
			double offset = _scroll.VerticalOffset;

			var grid = new Grid();
			grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(224) });
			grid.ColumnDefinitions.Add(new ColumnDefinition());

			grid.Children.Add(BuildSidebar());

			var pagePanel = new StackPanel {
				Margin = new Thickness(32, 28, 32, 32),
				MaxWidth = _page == SettingsPage.Wheel ? 920 : 680,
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
			var statusRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
			_sidebarStatusDot = new Ellipse {
				Width = 7,
				Height = 7,
				Fill = StatusBrush(_statusTone),
				VerticalAlignment = VerticalAlignment.Center,
				Margin = new Thickness(0, 1, 8, 0)
			};
			_sidebarStatusText = Text(_statusText, 12, FontWeights.Medium, Theme.Secondary, wrap: false);
			statusRow.Children.Add(_sidebarStatusDot);
			statusRow.Children.Add(_sidebarStatusText);
			footer.Children.Add(statusRow);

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
			SettingsPage.Excluded => T("Excluded apps", "Исключения"),
			_ => T("Advanced", "Дополнительно")
		};

		private static string PageGlyph(SettingsPage page) => page switch {
			SettingsPage.General => "\uE713",
			SettingsPage.Hotkeys => "\uE765",
			SettingsPage.Wheel => "\uE8EE",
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

		private void SetStatus(string text, BadgeTone tone) {
			_statusText = text;
			_statusTone = tone;
			if (_sidebarStatusText != null)
				_sidebarStatusText.Text = text;
			if (_sidebarStatusDot != null)
				_sidebarStatusDot.Fill = StatusBrush(tone);
		}

		private void ShowInlineNotice(string message, BadgeTone tone) {
			_inlineNoticeText = message;
			_inlineNoticeTone = tone;
			if (IsVisible)
				RebuildUi();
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

		private void Window_Closing(object? sender, CancelEventArgs e) {
			if (!_isExiting) {
				e.Cancel = true;
				CancelActiveCapture();
				Hide();
			}
		}

		private void Window_Deactivated(object? sender, EventArgs e) {
			CancelActiveCapture();
		}

		private void CancelActiveCapture() {
			if (!_isCapturingMain && !_isCapturingNav)
				return;

			_isCapturingMain = false;
			_isCapturingNav = false;
			_capturePreviewText = null;
			_keyboardHook?.StopCapturing();
			if (IsVisible)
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

		private void CancelPendingHotkeySession() {
			_menuShowGeneration++;
			_isHotkeySessionActive = false;
			_pendingDefaultLayout = null;
			_pendingNavSteps = 0;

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

			if (_layoutConverter.ReloadIfSystemLayoutsChanged())
				_config.LayoutLoop = _layoutConverter.SanitizeLayoutLoop(_config.LayoutLoop);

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

			_radialMenu.ShowMenu(menuItems, anchor, currentDisplayCode);
			int queuedSteps = _pendingNavSteps;
			_pendingNavSteps = 0;
			for (int i = 0; i < queuedSteps; i++)
				_radialMenu.NextItem();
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
				CancelPendingHotkeySession();

				if (_radialMenu != null && _radialMenu.IsMenuOpen) {
					string? targetLayout = _radialMenu.SelectedLayoutName;
					_radialMenu.HideMenu();

					if (!string.IsNullOrEmpty(targetLayout))
						_ = ExecuteSwitchAsync(targetLayout);
					return;
				}

				if (wasActive && !string.IsNullOrEmpty(pendingDefault))
					_ = ExecuteSwitchAsync(pendingDefault);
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

		private void UpdateStatusForOutcome(SwitchOutcome outcome) {
			if (_isCapturingMain || _isCapturingNav || _keyboardHook?.IsPaused == true)
				return;

			BadgeTone tone = outcome switch {
				SwitchOutcome.Switched => BadgeTone.Success,
				SwitchOutcome.Failed or SwitchOutcome.ElevatedWindow => BadgeTone.Error,
				SwitchOutcome.NoSelection or SwitchOutcome.CopyTimeout or SwitchOutcome.ClipboardBusy or SwitchOutcome.ModifiersTimeout => BadgeTone.Warning,
				_ => BadgeTone.Neutral
			};
			SetStatus(GetStatusTextForOutcome(outcome), tone);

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

		private void TogglePause() {
			if (_keyboardHook == null)
				return;

			bool paused = !_keyboardHook.IsPaused;
			_keyboardHook.IsPaused = paused;
			RebuildTrayContextMenu();

			if (!_isCapturingMain && !_isCapturingNav)
				SetStatus(paused ? T("Paused", "На паузе") : T("Idling", "Ожидание"), paused ? BadgeTone.Warning : BadgeTone.Success);

			if (IsVisible)
				RebuildUi();
		}

		private void ExitApp() {
			_isExiting = true;
			Cleanup();
			Application.Current.Shutdown();
		}

		private void MyNotifyIcon_TrayMouseDoubleClick(object sender, RoutedEventArgs e) {
			if (IsVisible)
				Hide();
			else
				ShowAndActivate();
		}

		public void ShowAndActivate() {
			ApplyAppearanceAndLocale();
			if (_page == SettingsPage.Wheel && _layoutConverter?.ReloadIfSystemLayoutsChanged() == true)
				_config.LayoutLoop = _layoutConverter.SanitizeLayoutLoop(_config.LayoutLoop);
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
