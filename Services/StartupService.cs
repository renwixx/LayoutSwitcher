using Microsoft.Win32;

namespace Switcher.Services {
	internal interface IStartupRegistry {
		string? GetValue(string name);
		bool SetValue(string name, string value);
		bool DeleteValue(string name);
	}

	public static class StartupService {
		private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
		private const string ValueName = "Switcher";

		private static readonly IStartupRegistry DefaultRegistry = new Win32StartupRegistry();

		public static bool IsEnabled() => IsEnabled(DefaultRegistry);

		public static bool SetEnabled(bool enabled) => SetEnabled(enabled, DefaultRegistry, Environment.ProcessPath);

		internal static bool IsEnabled(IStartupRegistry registry) {
			try {
				return !string.IsNullOrWhiteSpace(registry.GetValue(ValueName));
			} catch (Exception ex) {
				LogService.Error("Failed to read autostart registry key", ex);
				return false;
			}
		}

		internal static bool SetEnabled(bool enabled, IStartupRegistry registry, string? exePath) {
			try {
				if (enabled) {
					if (string.IsNullOrWhiteSpace(exePath))
						return false;

					if (!registry.SetValue(ValueName, $"\"{exePath}\""))
						return false;

					LogService.Info($"Autostart enabled: {exePath}");
				} else {
					if (!registry.DeleteValue(ValueName))
						return false;

					LogService.Info("Autostart disabled");
				}

				return true;
			} catch (Exception ex) {
				LogService.Error($"Failed to set autostart={enabled}", ex);
				return false;
			}
		}

		private sealed class Win32StartupRegistry : IStartupRegistry {
			public string? GetValue(string name) {
				using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
				return key?.GetValue(name) as string;
			}

			public bool SetValue(string name, string value) {
				using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
					?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
				if (key == null)
					return false;

				key.SetValue(name, value);
				return true;
			}

			public bool DeleteValue(string name) {
				using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
					?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
				if (key == null)
					return false;

				key.DeleteValue(name, throwOnMissingValue: false);
				return true;
			}
		}
	}
}
