using Microsoft.Win32;
using Switcher.Models;
using Switcher.Services;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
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
		private bool _isExiting = false;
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
			_keyboardHook.OnHotkeyHeldDown += HandleHotkeyHeldDown;
			_keyboardHook.OnHotkeyReleased += HandleHotkeyReleased;

			Closing += Window_Closing;
			StateChanged += MainWindow_StateChanged;
		}

		private void MainWindow_Loaded(object sender, RoutedEventArgs e) {

			Hide();

			_config = ConfigService.Load();
			_keyboardHook.SetConfig(_config);

			string? currentBinding = _keyboardHook.GetCurrentBindingText();
			if (currentBinding != null)

				BindSelectedTextBox.Text = currentBinding;

			else

				BindSelectedTextBox.Text = "Click to set hot key...";


			IsChangeLanguage.IsChecked = _config.ChangeLanguageToTarget;
		}

		private void Window_Closing(object? sender, CancelEventArgs e) {
			if (!_isExiting) {

				e.Cancel = true;
				Hide();
				_keyboardHook.StopCapturing();
			}
		}

		protected override void OnClosed(EventArgs e) {
			_keyboardHook?.Dispose();
			base.OnClosed(e);
		}

		private void BindSelectedTextBox_Click(object sender, MouseButtonEventArgs e) {
			_originalBindingText = BindSelectedTextBox.Text;
			BindSelectedTextBox.Background = BrushCapturing;
			_keyboardHook.StartCapturing();
		}

		private void UpdateBindingText(string text) {
			Dispatcher.InvokeAsync(() => BindSelectedTextBox.Text = text);
		}

		private void UpdateStatusText(string status) {
			Dispatcher.InvokeAsync(() => StatusLabel.Text = status);
		}

		private void RestoreOriginalText() {
			Dispatcher.InvokeAsync(() => BindSelectedTextBox.Text = _originalBindingText);
		}

		private void ResetUI() {
			Dispatcher.InvokeAsync(() => {
				BindSelectedTextBox.Background = BrushIdling;
				StatusLabel.Text = "Idling...";
			});
		}

		private void HandleHotkeyCaptured(List<int> keys) {
			if (IsWindowsLayoutHotkey(keys)) {
				_keyboardHook.ClearPressedKeys();
				RestoreOriginalText();
				Dispatcher.InvokeAsync(() => {
					MyNotifyIcon.ShowNotification(
						"Switcher",
						"Этот хоткей уже используется в Windows для переключения раскладки! Выберите другой."
					);
				});
				return;
			}

			_config.HotkeyKeys = keys;
			ConfigService.Save(_config);
			_keyboardHook.SetConfig(_config);
			_keyboardHook.ClearPressedKeys();

			string? text = _keyboardHook.GetCurrentBindingText();
			UpdateBindingText(text ?? "Click to set hot key...");

			Dispatcher.InvokeAsync(() => {
				MyNotifyIcon.ShowNotification(
					"Switcher",
					$"Новое сочетание клавиш сохранено: {text}"
				);
			});
		}

		private static bool IsWindowsLayoutHotkey(List<int> keys) {
			if (keys == null || keys.Count == 0)
				return false;

			var normalized = keys.Select(k => KeyboardHookService.NormalizeKey(k)).ToHashSet();

			try {
				using var key = Registry.CurrentUser.OpenSubKey(@"Keyboard Layout\Toggle");
				if (key != null) {
					string? hotkeyStr = key.GetValue("Hotkey") as string;
					string? langHotkeyStr = key.GetValue("Language Hotkey") as string;

					bool isAltShift = (hotkeyStr == "1" || langHotkeyStr == "1");
					bool isCtrlShift = (hotkeyStr == "2" || langHotkeyStr == "2");
					bool isTilde = (hotkeyStr == "4" || langHotkeyStr == "4");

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

		private void HandleHotkeyHeldDown() {
			Dispatcher.InvokeAsync(() => {
				_radialMenu?.Close();
				_radialMenu = null;

				if (_config.LayoutLoop == null || _config.LayoutLoop.Count == 0)
					return;

				var currentLayoutName = _textSwitchService.GetCurrentLayoutName();
				var menuLayouts = new List<string>(_config.LayoutLoop);
				if (currentLayoutName != null && menuLayouts.Contains(currentLayoutName))

					menuLayouts.Remove(currentLayoutName);


				if (menuLayouts.Count == 0)
					return;

				_radialMenu = new RadialMenuWindow(menuLayouts);
				_radialMenu.OnLayoutSelected += (targetLayout) => {
					_ = ExecuteSwitch(targetLayout);
				};
				_radialMenu.Show();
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
				await _textSwitchService.SwitchToSpecificLayoutAsync(targetLayout, _config.ChangeLanguageToTarget);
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

		private void ShowAndActivate() {
			Show();
			WindowState = WindowState.Normal;
			Activate();
		}
	}
}
