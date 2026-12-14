using Microsoft.Win32;
using Switcher.Models;
using Switcher.Services;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Switcher {
	public partial class MainWindow : Window {
		private readonly KeyboardHookService _keyboardHook;
		private readonly LayoutConverterService _layoutConverter;
		private readonly TextSwitchService _textSwitchService;

		private static readonly SolidColorBrush BrushIdling = CreateBrush("#18181B");
		private static readonly SolidColorBrush BrushCapturing = CreateBrush("#27272A");

		private AppConfig _config = new();
		private string _originalBindingText = "";
		private string _originalNavigationBindingText = "";
		private bool _isExiting = false;
		private bool _isCapturingMain = false;
		private bool _isCapturingNav = false;
		private RadialMenuWindow? _radialMenu;

		private static SolidColorBrush CreateBrush(string hex) {
			var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
			brush.Freeze();
			return brush;
		}

		public MainWindow() {
			InitializeComponent();

			_layoutConverter = new LayoutConverterService();
			_textSwitchService = new TextSwitchService(_layoutConverter);
			_keyboardHook = new KeyboardHookService();

			_keyboardHook.OnDisplayUpdated += UpdateBindingText;
			_keyboardHook.OnStatusUpdated += UpdateStatusText;
			_keyboardHook.OnListeningCanceled += RestoreOriginalText;
			_keyboardHook.OnListeningStopped += ResetUI;
			_keyboardHook.OnHotkeyCaptured += HandleHotkeyCaptured;
			_keyboardHook.OnSingleKeyCaptured += HandleSingleKeyCaptured;
			_keyboardHook.OnSingleKeyCleared += HandleSingleKeyCleared;
			_keyboardHook.OnNavigationHotkeyPressed += HandleNavigationHotkeyPressed;
			_keyboardHook.OnHotkeyHeldDown += HandleHotkeyHeldDown;
			_keyboardHook.OnHotkeyReleased += HandleHotkeyReleased;
			_keyboardHook.OnHotkeyCanceled += HandleHotkeyCanceled;

			Closing += Window_Closing;
			StateChanged += MainWindow_StateChanged;

			SystemEvents.PowerModeChanged += OnPowerModeChanged;
		}

		public void InitializeStartup() {
			MyNotifyIcon.ForceCreate(enablesEfficiencyMode: false);
			_config = ConfigService.Load();
			_keyboardHook.SetConfig(_config);

			string? currentBinding = _keyboardHook.GetCurrentBindingText();
			if (currentBinding != null)
				BindSelectedTextBox.Text = currentBinding;
			else {
				BindSelectedTextBox.Text = "Click to set main hot key...";
				Show();
			}

			if (_config.NavigationKey.HasValue)
				BindNavigationTextBox.Text = KeyInterop.KeyFromVirtualKey(_config.NavigationKey.Value).ToString();
			else
				BindNavigationTextBox.Text = "Click to set navigation key...";

			IsChangeLanguage.IsChecked = _config.ChangeLanguageToTarget;
		}

		private void Window_Closing(object? sender, CancelEventArgs e) {
			if (!_isExiting) {
				e.Cancel = true;
				Hide();
				_keyboardHook.StopCapturing();
			}
		}

		protected override void OnSourceInitialized(EventArgs e) {
			base.OnSourceInitialized(e);
			var hwnd = new WindowInteropHelper(this).Handle;
			if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is HwndTarget target)
				target.RenderMode = RenderMode.SoftwareOnly;
		}

		protected override void OnClosed(EventArgs e) {
			SystemEvents.PowerModeChanged -= OnPowerModeChanged;
			MyNotifyIcon?.Dispose();
			_keyboardHook?.Dispose();
			base.OnClosed(e);
		}

		private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e) {
			// SystemEvents fires on a background thread; WH_KEYBOARD_LL must be installed on the UI thread with a message loop.
			if (e.Mode == PowerModes.Suspend)
				Dispatcher.InvokeAsync(() => {
					_radialMenu?.Close();
					_radialMenu = null;
					_keyboardHook.ClearPressedKeys();
				});
			else if (e.Mode == PowerModes.Resume)
				Dispatcher.InvokeAsync(() => _keyboardHook.Reinstall());
		}

		private void BindSelectedTextBox_Click(object sender, MouseButtonEventArgs e) {
			if (_isCapturingNav) {
				BindNavigationTextBox.Text = _originalNavigationBindingText;
				BindNavigationTextBox.Background = BrushIdling;
				_isCapturingNav = false;
			}

			if (!_isCapturingMain)
				_originalBindingText = BindSelectedTextBox.Text;

			BindSelectedTextBox.Background = BrushCapturing;
			_isCapturingMain = true;
			_keyboardHook.StartCapturing(singleKey: false);
		}

		private void BindNavigationTextBox_Click(object sender, MouseButtonEventArgs e) {
			if (e.ChangedButton == MouseButton.Right) {
				_keyboardHook.StopCapturing();
				ClearNavigationKey();
				e.Handled = true;
				return;
			}

			if (_isCapturingMain) {
				BindSelectedTextBox.Text = _originalBindingText;
				BindSelectedTextBox.Background = BrushIdling;
				_isCapturingMain = false;
			}

			if (!_isCapturingNav)
				_originalNavigationBindingText = BindNavigationTextBox.Text;

			BindNavigationTextBox.Background = BrushCapturing;
			_isCapturingNav = true;
			_keyboardHook.StartCapturing(singleKey: true);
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
			Dispatcher.InvokeAsync(() => StatusLabel.Text = status);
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
				StatusLabel.Text = "Idling...";
				_isCapturingMain = false;
				_isCapturingNav = false;
			});
		}

		private void HandleHotkeyCaptured(List<int> keys) {
			if (!_isCapturingMain)
				return;

			_isCapturingMain = false;

			if (IsWindowsLayoutHotkey(keys)) {
				_keyboardHook.ClearPressedKeys();
				Dispatcher.InvokeAsync(() => {
					BindSelectedTextBox.Text = _originalBindingText;
					MyNotifyIcon.ShowNotification(
						"Switcher",
						"This hotkey is already used by Windows to switch keyboard layouts. Please choose another."
					);
				});
				return;
			}

			_config.HotkeyKeys = keys;
			ConfigService.Save(_config);
			_keyboardHook.SetConfig(_config);
			_keyboardHook.ClearPressedKeys();

			string? text = _keyboardHook.GetCurrentBindingText();
			Dispatcher.InvokeAsync(() => {
				BindSelectedTextBox.Text = text ?? "Click to set main hot key...";
				MyNotifyIcon.ShowNotification(
					"Switcher",
					$"New hotkey saved: {text}"
				);
			});
		}

		private void HandleSingleKeyCaptured(int key) {
			if (!_isCapturingNav)
				return;

			_isCapturingNav = false;

			_config.NavigationKey = key;
			ConfigService.Save(_config);
			_keyboardHook.SetConfig(_config);
			_keyboardHook.ClearPressedKeys();

			string text = KeyInterop.KeyFromVirtualKey(key).ToString();
			Dispatcher.InvokeAsync(() => {
				BindNavigationTextBox.Text = text;
				MyNotifyIcon.ShowNotification(
					"Switcher",
					$"New navigation key saved: {text}"
				);
			});
		}

		private void HandleSingleKeyCleared() {
			if (!_isCapturingNav)
				return;

			_isCapturingNav = false;
			ClearNavigationKey();
		}

		private void ClearNavigationKey() {
			_config.NavigationKey = null;
			ConfigService.Save(_config);
			_keyboardHook.SetConfig(_config);
			_keyboardHook.ClearPressedKeys();

			Dispatcher.InvokeAsync(() => {
				BindNavigationTextBox.Text = "Click to set navigation key...";
				MyNotifyIcon.ShowNotification(
					"Switcher",
					"Navigation key cleared"
				);
			});
		}

		private static bool IsWindowsLayoutHotkey(List<int> keys) {
			if (keys == null || keys.Count == 0)
				return false;

			var normalized = keys.Select(KeyboardHookService.NormalizeKey).ToHashSet();

			try {
				using var key = Registry.CurrentUser.OpenSubKey(@"Keyboard Layout\Toggle");
				if (key != null) {
					string? hotkeyStr = key.GetValue("Hotkey") as string;
					string? langHotkeyStr = key.GetValue("Language Hotkey") as string;

					bool isAltShift = hotkeyStr == "1" || langHotkeyStr == "1";
					bool isCtrlShift = hotkeyStr == "2" || langHotkeyStr == "2";
					bool isTilde = hotkeyStr == "4" || langHotkeyStr == "4";

					if (isAltShift && normalized.SetEquals([0x12, 0x10]))
						return true;
					if (isCtrlShift && normalized.SetEquals([0x11, 0x10]))
						return true;
					if (isTilde && normalized.SetEquals([0xC0]))
						return true;
				}
			} catch { }

			if (normalized.SetEquals([0x5B, 0x20]) || normalized.SetEquals([0x5C, 0x20]))
				return true;

			return false;
		}

		private void IsChangeLanguage_Click(object sender, RoutedEventArgs e) {
			_config.ChangeLanguageToTarget = IsChangeLanguage.IsChecked ?? false;
			ConfigService.Save(_config);
			_keyboardHook.SetConfig(_config);
		}

		private void LanguageSettings_Click(object sender, RoutedEventArgs e) {
			var window = new LanguageSettingsWindow(_config, _layoutConverter) {
				Owner = this
			};
			window.ShowDialog();
		}

		private void HandleNavigationHotkeyPressed() {
			Dispatcher.InvokeAsync(() => _radialMenu?.NextItem());
		}

		private void HandleHotkeyHeldDown() {
			Dispatcher.InvokeAsync(() => {
				_radialMenu?.Close();
				_radialMenu = null;

				if (_config.LayoutLoop == null || _config.LayoutLoop.Count == 0)
					return;

				var currentLayoutName = _textSwitchService.GetCurrentLayoutName();
				var menuLayouts = new List<string>(_config.LayoutLoop.Count);
				int curIdx = currentLayoutName != null
					? _config.LayoutLoop.FindIndex(l => string.Equals(l, currentLayoutName, StringComparison.OrdinalIgnoreCase))
					: -1;

				if (curIdx >= 0)
					for (int i = 1; i <= _config.LayoutLoop.Count; i++)
						menuLayouts.Add(_config.LayoutLoop[(curIdx + i) % _config.LayoutLoop.Count]);
				else
					menuLayouts.AddRange(_config.LayoutLoop);

				if (menuLayouts.Count == 0)
					return;

				_radialMenu = new RadialMenuWindow(menuLayouts);
				_radialMenu.OnLayoutSelected += targetLayout => _ = ExecuteSwitch(targetLayout);
				_radialMenu.Show();
			});
		}

		private void HandleHotkeyCanceled() {
			Dispatcher.InvokeAsync(() => {
				_radialMenu?.Close();
				_radialMenu = null;
			});
		}

		private void HandleHotkeyReleased() {
			Dispatcher.InvokeAsync(() => {
				if (_radialMenu == null)
					return;

				string? targetLayout = _radialMenu.SelectedLayoutName;

				if (!string.IsNullOrEmpty(targetLayout))
					_ = ExecuteSwitch(targetLayout);
				else {
					_radialMenu.Close();
					_radialMenu = null;
				}
			});
		}

		private async Task ExecuteSwitch(string targetLayout) {
			try {
				_radialMenu?.Close();
				_radialMenu = null;

				_keyboardHook.ClearPressedKeys();
				await _textSwitchService.SwitchToSpecificLayoutAsync(
					targetLayout,
					_config.ChangeLanguageToTarget,
					_config.LayoutLoop
				);
			} catch (Exception) {
			}
		}

		private void MainWindow_StateChanged(object? sender, EventArgs e) {
			if (WindowState == WindowState.Minimized)
				Hide();
		}

		private void MyNotifyIcon_TrayMouseDoubleClick(object sender, RoutedEventArgs e) {
			ToggleWindowVisibility();
		}

		private void MenuItem_Show_Click(object sender, RoutedEventArgs e) {
			ShowAndActivate();
		}

		private void MenuItem_Exit_Click(object sender, RoutedEventArgs e) {
			_isExiting = true;
			SystemEvents.PowerModeChanged -= OnPowerModeChanged;
			MyNotifyIcon.Dispose();
			_keyboardHook?.Dispose();
			Application.Current.Shutdown();
		}

		private void ToggleWindowVisibility() {
			if (IsVisible && WindowState != WindowState.Minimized)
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
