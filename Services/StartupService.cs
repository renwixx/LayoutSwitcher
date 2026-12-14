using Microsoft.Win32;

namespace Switcher.Services {
	public static class StartupService {
		private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
		private const string ValueName = "Switcher";

		public static bool IsEnabled() {
			try {
				using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
				return key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
			} catch (Exception ex) {
				LogService.Error("Failed to read autostart registry key", ex);
				return false;
			}
		}

		public static bool SetEnabled(bool enabled) {
			try {
				using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
					?? Registry.CurrentUser.CreateSubKey(RunKeyPath);

				if (key == null)
					return false;

				if (enabled) {
					string? exePath = Environment.ProcessPath;
					if (string.IsNullOrWhiteSpace(exePath))
						return false;

					key.SetValue(ValueName, $"\"{exePath}\"");
					LogService.Info($"Autostart enabled: {exePath}");
				} else {
					key.DeleteValue(ValueName, throwOnMissingValue: false);
					LogService.Info("Autostart disabled");
				}

				return true;
			} catch (Exception ex) {
				LogService.Error($"Failed to set autostart={enabled}", ex);
				return false;
			}
		}
	}
}
