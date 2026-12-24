using Microsoft.Win32;
using Switcher.Models;
using Switcher.Services;
using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Switcher {
	public partial class MainWindow : Window {
		private const string MainHotkeyPlaceholder = "Click to set main hot key...";
		private const string NavHotkeyPlaceholder = "Click to set navigation key...";

		private static readonly SolidColorBrush BrushIdling = CreateBrush("#18181B");
		private static readonly SolidColorBrush BrushCapturing = CreateBrush("#27272A");

		private KeyboardHookService? _keyboardHook;
		private LayoutConverterService? _layoutConverter;
		private TextSwitchService? _textSwitchService;
		private RadialMenuWindow? _radialMenu;

		private AppConfig _config = new();
		private string _originalBindingText = "";
		private string _originalNavigationBindingText = "";
		private bool _isExiting;
		private bool _cleanedUp;
		private bool _isCapturingMain;
		private bool _isCapturingNav;
		private bool _elevatedNoticeShown;

		private static SolidColorBrush CreateBrush(string hex) {
			var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
			brush.Freeze();
			return brush;
		}

		public MainWindow() {
			InitializeComponent();
			VersionLabel.Text = GetVersionString();

			Closing += Window_Closing;
			Deactivated += Window_Deactivated;
			SystemEvents.PowerModeChanged += OnPowerModeChanged;
			SystemEvents.SessionSwitch += OnSessionSwitch;
		}

		public void InitializeStartup() {
			InitializeTrayIcon();

			_config = ConfigService.Load(out string? configWarning);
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
			_radialMenu.LayoutSelected += targetLayout => _ = ExecuteSwitchAsync(targetLayout);
			_radialMenu.Canceled += () => _keyboardHook.ClearPressedKeys();

			string? currentBinding = _keyboardHook.GetCurrentBindingText();
			if (currentBinding != null) {
				BindSelectedTextBox.Text = currentBinding;
			} else {
				BindSelectedTextBox.Text = MainHotkeyPlaceholder;
				Show();
			}

			BindNavigationTextBox.Text = _config.NavigationKey.HasValue
				? KeyboardHookService.FormatVirtualKey(_config.NavigationKey.Value)
				: NavHotkeyPlaceholder;

			IsChangeLanguage.IsChecked = _config.ChangeLanguageToTarget;
			OpenMenuAtCaretCheckBox.IsChecked = _config.OpenMenuAtCaret;

			bool autostartActual = StartupService.IsEnabled();
			_config.StartWithWindows = autostartActual;
			StartWithWindowsCheckBox.IsChecked = autostartActual;

			if (!_keyboardHook.IsHookInstalled)
				HandleHookInstallFailed(0);

			if (configWarning != null)
				MyNotifyIcon.ShowNotification("Switcher", configWarning);

			if (_layoutConverter.LoadWarnings.Count > 0)
				MyNotifyIcon.ShowNotification("Switcher", _layoutConverter.LoadWarnings[0]);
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
			// Cancel hotkey capture if user switches away (e.g. Alt+Tab) so system navigation is not captured.
			CancelActiveCapture();
		}

		private void CancelActiveCapture() {
			if (!_isCapturingMain && !_isCapturingNav)
				return;

			RestoreOriginalText();
			_keyboardHook?.StopCapturing();
		}

		protected override void OnClosed(EventArgs e) {
			Cleanup();
			base.OnClosed(e);
		}

		private void Cleanup() {
			if (_cleanedUp)
				return;

			_cleanedUp = true;
			SystemEvents.PowerModeChanged -= OnPowerModeChanged;
			SystemEvents.SessionSwitch -= OnSessionSwitch;
			_radialMenu?.ForceClose();
			MyNotifyIcon?.Dispose();
			_keyboardHook?.Dispose();
		}

		private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e) {
			if (e.Mode == PowerModes.Suspend) {
				Dispatcher.InvokeAsync(() => {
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
					_radialMenu?.HideMenu();
					_keyboardHook?.ClearPressedKeys();
				});
			} else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.RemoteConnect or SessionSwitchReason.ConsoleConnect) {
				Dispatcher.InvokeAsync(() => _keyboardHook?.Reinstall());
			}
		}

		private void HandleHookInstallFailed(int win32Error) {
			Dispatcher.InvokeAsync(() => {
				StatusLabel.Text = "Hook failed (check log)";
				MyNotifyIcon.ShowNotification(
					"Switcher",
					win32Error != 0
						? $"Keyboard hook failed to install (error {win32Error})."
						: "Keyboard hook failed to install. Check log for details."
				);
			});
		}

		private void BindSelectedTextBox_Click(object sender, MouseButtonEventArgs e) {
			if (e.ChangedButton == MouseButton.Right) {
				_keyboardHook?.StopCapturing();
				ClearMainHotkey();
				e.Handled = true;
				return;
			}

			if (e.ChangedButton != MouseButton.Left)
				return;

			if (_isCapturingNav) {
				BindNavigationTextBox.Text = _originalNavigationBindingText;
				BindNavigationTextBox.Background = BrushIdling;
				_isCapturingNav = false;
			}

			if (!_isCapturingMain)
				_originalBindingText = BindSelectedTextBox.Text;

			BindSelectedTextBox.Background = BrushCapturing;
			_isCapturingMain = true;
			_keyboardHook?.StartCapturing(singleKey: false);
		}

		private void BindNavigationTextBox_Click(object sender, MouseButtonEventArgs e) {
			if (e.ChangedButton == MouseButton.Right) {
				_keyboardHook?.StopCapturing();
				ClearNavigationKey();
				e.Handled = true;
				return;
			}

			if (e.ChangedButton != MouseButton.Left)
				return;

			if (_isCapturingMain) {
				BindSelectedTextBox.Text = _originalBindingText;
				BindSelectedTextBox.Background = BrushIdling;
				_isCapturingMain = false;
			}

			if (!_isCapturingNav)
				_originalNavigationBindingText = BindNavigationTextBox.Text;

			BindNavigationTextBox.Background = BrushCapturing;
			_isCapturingNav = true;
			_keyboardHook?.StartCapturing(singleKey: true);
		}

		private void UpdateBindingText(string text) {
			Dispatcher.InvokeAsync(() => {
				if (_isCapturingMain)
					BindSelectedTextBox.Text = text;
				else if (_isCapturingNav)
					BindNavigationTextBox.Text = text;
			});
		}

		private void UpdateStatusText(string status) {
			Dispatcher.InvokeAsync(() => {
				if (status == "Idling..." && _keyboardHook?.IsPaused == true)
					StatusLabel.Text = "Paused";
				else
					StatusLabel.Text = status;
			});
		}

		private void RestoreOriginalText() {
			Dispatcher.InvokeAsync(() => {
				if (_isCapturingMain)
					BindSelectedTextBox.Text = _originalBindingText;
				else if (_isCapturingNav)
					BindNavigationTextBox.Text = _originalNavigationBindingText;
			});
		}

		private void ResetUI() {
			Dispatcher.InvokeAsync(() => {
				BindSelectedTextBox.Background = BrushIdling;
				BindNavigationTextBox.Background = BrushIdling;
				StatusLabel.Text = _keyboardHook?.IsPaused == true ? "Paused" : "Idling...";
				_isCapturingMain = false;
				_isCapturingNav = false;
			});
		}

		internal static (bool Accepted, bool ClearNavKey) EvaluateCapturedMainHotkey(
			List<int> keys,
			int? currentNavigationKey,
			Func<List<int>, bool> isWindowsLayoutHotkey
		) {
			if (isWindowsLayoutHotkey(keys))
				return (false, false);

			bool clearNav = KeyboardHookService.HotkeyContainsKey(keys, currentNavigationKey);
			return (true, clearNav);
		}

		private void HandleHotkeyCaptured(List<int> keys) {
			Dispatcher.InvokeAsync(() => {
				if (!_isCapturingMain)
					return;

				_isCapturingMain = false;

				var (accepted, clearNav) = EvaluateCapturedMainHotkey(keys, _config.NavigationKey, KeyboardHookService.IsWindowsLayoutHotkey);
				if (!accepted) {
					_keyboardHook?.ClearPressedKeys();
					BindSelectedTextBox.Text = _originalBindingText;
					MyNotifyIcon.ShowNotification(
						"Switcher",
						"This hotkey is already used by Windows to switch keyboard layouts. Please choose another."
					);
					return;
				}

				if (clearNav) {
					_config.NavigationKey = null;
					BindNavigationTextBox.Text = NavHotkeyPlaceholder;
				}

				_config.HotkeyKeys = keys;
				bool saved = SaveConfigWithNotice();
				_keyboardHook?.SetConfig(_config);
				_keyboardHook?.ClearPressedKeys();

				string? text = _keyboardHook?.GetCurrentBindingText();
				BindSelectedTextBox.Text = text ?? MainHotkeyPlaceholder;

				if (saved) {
					string message = clearNav
						? $"New hotkey saved: {text} (overlapping navigation key cleared)"
						: $"New hotkey saved: {text}";
					MyNotifyIcon.ShowNotification("Switcher", message);
				}
			});
		}

		private void HandleSingleKeyCaptured(int key) {
			Dispatcher.InvokeAsync(() => {
				if (!_isCapturingNav)
					return;

				_isCapturingNav = false;

				if (_keyboardHook != null && _keyboardHook.OverlapsMainHotkey(key)) {
					_keyboardHook.ClearPressedKeys();
					BindNavigationTextBox.Text = _originalNavigationBindingText;
					MyNotifyIcon.ShowNotification(
						"Switcher",
						"Navigation key cannot be part of the main hotkey combination."
					);
					return;
				}

				_config.NavigationKey = key;
				bool saved = SaveConfigWithNotice();
				_keyboardHook?.SetConfig(_config);
				_keyboardHook?.ClearPressedKeys();

				string text = KeyboardHookService.FormatVirtualKey(key);
				BindNavigationTextBox.Text = text;
				if (saved)
					MyNotifyIcon.ShowNotification("Switcher", $"New navigation key saved: {text}");
			});
		}

		private void HandleSingleKeyCleared() {
			Dispatcher.InvokeAsync(() => {
				if (!_isCapturingNav)
					return;

				_isCapturingNav = false;
				ClearNavigationKey();
			});
		}

		private void ClearMainHotkey() {
			_config.HotkeyKeys = null;
			bool saved = SaveConfigWithNotice();
			_keyboardHook?.SetConfig(_config);
			_keyboardHook?.ClearPressedKeys();

			BindSelectedTextBox.Text = MainHotkeyPlaceholder;
			if (saved)
				MyNotifyIcon.ShowNotification("Switcher", "Main hotkey cleared");
		}

		private void ClearNavigationKey() {
			_config.NavigationKey = null;
			bool saved = SaveConfigWithNotice();
			_keyboardHook?.SetConfig(_config);
			_keyboardHook?.ClearPressedKeys();

			BindNavigationTextBox.Text = NavHotkeyPlaceholder;
			if (saved)
				MyNotifyIcon.ShowNotification("Switcher", "Navigation key cleared");
		}

		private bool SaveConfigWithNotice() {
			if (ConfigService.Save(_config))
				return true;

			MyNotifyIcon.ShowNotification("Switcher", "Failed to save configuration. Check log for details.");
			return false;
		}

		private void IsChangeLanguage_Click(object sender, RoutedEventArgs e) {
			_config.ChangeLanguageToTarget = IsChangeLanguage.IsChecked ?? false;
			SaveConfigWithNotice();
		}

		private void StartWithWindows_Click(object sender, RoutedEventArgs e) {
			bool desired = StartWithWindowsCheckBox.IsChecked ?? false;
			if (!StartupService.SetEnabled(desired)) {
				StartWithWindowsCheckBox.IsChecked = !desired;
				MyNotifyIcon.ShowNotification("Switcher", "Failed to update Windows startup setting.");
				return;
			}

			_config.StartWithWindows = desired;
			SaveConfigWithNotice();
		}

		private void OpenMenuAtCaret_Click(object sender, RoutedEventArgs e) {
			_config.OpenMenuAtCaret = OpenMenuAtCaretCheckBox.IsChecked ?? false;
			SaveConfigWithNotice();
		}

		private void LanguageSettings_Click(object sender, RoutedEventArgs e) {
			if (_layoutConverter == null)
				return;

			var window = new LanguageSettingsWindow(_config, _layoutConverter) {
				Owner = this
			};
			window.ShowDialog();
		}

		private void ExcludedApps_Click(object sender, RoutedEventArgs e) {
			var window = new ExcludedAppsWindow(_config) {
				Owner = this
			};
			window.ShowDialog();
		}

		private void HandleNavigationHotkeyPressed() {
			Dispatcher.InvokeAsync(() => _radialMenu?.NextItem());
		}

		private void HandleHotkeyHeldDown() {
			Dispatcher.InvokeAsync(() => {
				if (_layoutConverter == null || _textSwitchService == null || _radialMenu == null)
					return;

				var sanitizedLoop = _layoutConverter.SanitizeLayoutLoop(_config.LayoutLoop);
				if (sanitizedLoop.Count == 0)
					return;

				string? currentLayoutName = _textSwitchService.GetCurrentLayoutName();
				var ordered = BuildOrderedLayouts(sanitizedLoop, currentLayoutName);

				var menuItems = ordered
					.Select(name => new RadialMenuItem(name, _layoutConverter.GetDisplayCode(name)))
					.ToList();

				(int X, int Y)? anchor = null;
				if (_config.OpenMenuAtCaret && _textSwitchService.TryGetCaretScreenPosition(out int cx, out int cy))
					anchor = (cx, cy);

				_radialMenu.ShowMenu(menuItems, anchor);
			});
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
			Dispatcher.InvokeAsync(() => _radialMenu?.HideMenu());
		}

		private void HandleHotkeyReleased() {
			Dispatcher.InvokeAsync(() => {
				if (_radialMenu == null || !_radialMenu.IsMenuOpen)
					return;

				string? targetLayout = _radialMenu.SelectedLayoutName;
				_radialMenu.HideMenu();

				if (!string.IsNullOrEmpty(targetLayout))
					_ = ExecuteSwitchAsync(targetLayout);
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

			StatusLabel.Text = GetStatusTextForOutcome(outcome);

			if (outcome == SwitchOutcome.ElevatedWindow && !_elevatedNoticeShown) {
				_elevatedNoticeShown = true;
				MyNotifyIcon.ShowNotification(
					"Switcher",
					"Cannot switch text in an elevated (Administrator) window unless Switcher also runs as Administrator."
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

		private void MyNotifyIcon_TrayMouseDoubleClick(object sender, RoutedEventArgs e) {
			ToggleWindowVisibility();
		}

		private void MenuItem_Settings_Click(object sender, RoutedEventArgs e) {
			ShowAndActivate();
		}

		private void MenuItem_Pause_Click(object sender, RoutedEventArgs e) {
			if (_keyboardHook == null)
				return;

			bool paused = !_keyboardHook.IsPaused;
			_keyboardHook.IsPaused = paused;
			PauseMenuItem.Header = paused ? "Resume" : "Pause";
			MyNotifyIcon.ToolTipText = paused ? "Switcher (Paused)" : "Switcher";

			if (!_isCapturingMain && !_isCapturingNav)
				StatusLabel.Text = paused ? "Paused" : "Idling...";
		}

		private void MenuItem_Exit_Click(object sender, RoutedEventArgs e) {
			_isExiting = true;
			Cleanup();
			Application.Current.Shutdown();
		}

		private void ToggleWindowVisibility() {
			if (IsVisible)
				Hide();
			else
				ShowAndActivate();
		}

		public void ShowAndActivate() {
			Show();
			WindowState = WindowState.Normal;
			Activate();
		}
	}
}
