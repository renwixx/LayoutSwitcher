using Switcher.Models;
using System.IO;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Switcher.Services {
	public static class ConfigService {
		public static string LocalConfigPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.yaml");
		public static string PortableMarkerPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "portable");

		public static string AppDataDirectory => Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
			"Switcher"
		);

		public static string AppDataConfigPath => Path.Combine(AppDataDirectory, "config.yaml");

		public static bool IsPortableMode => DetectPortableMode(AppDomain.CurrentDomain.BaseDirectory);

		public static string DataDirectory => IsPortableMode
			? AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
			: AppDataDirectory;

		public static string ActiveConfigPath => IsPortableMode ? LocalConfigPath : AppDataConfigPath;

		internal static bool DetectPortableMode(string baseDirectory) {
			try {
				if (File.Exists(Path.Combine(baseDirectory, "portable")))
					return true;

				string localCfg = Path.Combine(baseDirectory, "config.yaml");
				if (File.Exists(localCfg)) {
					string content = File.ReadAllText(localCfg);
					foreach (string line in content.Split('\n')) {
						string trimmed = line.Trim();
						if (trimmed.StartsWith("portableMode:", StringComparison.OrdinalIgnoreCase) &&
							trimmed["portableMode:".Length..].Trim().Equals("true", StringComparison.OrdinalIgnoreCase)) {
							return true;
						}
					}
				}
			} catch (Exception) {
			}

			return false;
		}

		public static AppConfig Load(out string? warning, string? filePath = null) =>
			Load(out warning, filePath, ActiveConfigPath, LocalConfigPath);

		internal static AppConfig Load(out string? warning, string? filePath, string appDataPath, string localPath) {
			warning = null;
			string path = ResolveLoadPath(filePath, appDataPath, localPath);

			if (!File.Exists(path))
				return Normalize(new AppConfig());

			try {
				var deserializer = new DeserializerBuilder()
					.WithNamingConvention(CamelCaseNamingConvention.Instance)
					.IgnoreUnmatchedProperties()
					.Build();

				var yamlContent = File.ReadAllText(path);
				var config = deserializer.Deserialize<AppConfig>(yamlContent) ?? new AppConfig();
				return Normalize(config);
			} catch (Exception ex) {
				LogService.Error($"Failed to load config from {path}", ex);
				BackupCorruptFile(path);
				warning = "Config file was corrupted, backed up, and reset to defaults.";
				return Normalize(new AppConfig());
			}
		}

		public static AppConfig Load(string? filePath = null) => Load(out _, filePath);

		public static bool Save(AppConfig config, string? filePath = null) =>
			Save(config, filePath, Environment.CurrentDirectory, ActiveConfigPath);

		internal static bool Save(AppConfig config, string? filePath, string baseDirectory) =>
			Save(config, filePath, baseDirectory, ActiveConfigPath);

		internal static bool Save(AppConfig config, string? filePath, string baseDirectory, string defaultAppDataPath) {
			string targetPath = filePath == null
				? defaultAppDataPath
				: Path.GetFullPath(filePath, baseDirectory);
			string tmpPath = targetPath + ".tmp";
			try {
				var serializer = new SerializerBuilder()
					.WithNamingConvention(CamelCaseNamingConvention.Instance)
					.WithIndentedSequences()
					.Build();

				var yamlContent = serializer.Serialize(Normalize(config));

				string? dir = Path.GetDirectoryName(targetPath);
				if (!string.IsNullOrEmpty(dir))
					Directory.CreateDirectory(dir);

				File.WriteAllText(tmpPath, yamlContent);
				File.Move(tmpPath, targetPath, overwrite: true);
				return true;
			} catch (Exception ex) {
				try {
					if (File.Exists(tmpPath))
						File.Delete(tmpPath);
				} catch (Exception) {
				}

				LogService.Error($"Failed to save config to {targetPath}", ex);
				return false;
			}
		}

		internal static string ResolveLoadPath(string? filePath, string appDataPath, string localPath) {
			if (filePath != null)
				return filePath;

			if (File.Exists(appDataPath))
				return appDataPath;

			// Migrate legacy config stored next to the executable into %AppData%\Switcher
			if (File.Exists(localPath)) {
				try {
					string? dir = Path.GetDirectoryName(appDataPath);
					if (!string.IsNullOrEmpty(dir))
						Directory.CreateDirectory(dir);
					File.Copy(localPath, appDataPath, overwrite: false);
					LogService.Info($"Migrated config from {localPath} to {appDataPath}");
					return appDataPath;
				} catch (Exception ex) {
					LogService.Error("Failed to migrate local config to AppData", ex);
					return localPath;
				}
			}

			return appDataPath;
		}

		private static void BackupCorruptFile(string path) {
			try {
				string backupPath = $"{path}.corrupt.{DateTime.Now:yyyyMMddHHmmss}.bak";
				File.Move(path, backupPath, overwrite: true);
				LogService.Warn($"Backed up corrupt config to {backupPath}");
			} catch (Exception ex) {
				LogService.Error($"Failed to back up corrupt config {path}", ex);
			}
		}

		internal static AppConfig Normalize(AppConfig config) {
			config.CopyTimeoutMs = Math.Clamp(config.CopyTimeoutMs, 100, 5000);
			config.PasteRestoreDelayMs = Math.Clamp(config.PasteRestoreDelayMs, 50, 3000);
			config.WheelDelayMs = Math.Clamp(config.WheelDelayMs, 0, 1000);
			config.WheelSizePercent = Math.Clamp(config.WheelSizePercent, 70, 150);
			config.WheelAccentColor = NormalizeHexColor(config.WheelAccentColor);
			config.WheelBackgroundColor = NormalizeHexColor(config.WheelBackgroundColor);
			config.WheelSliceColor = NormalizeHexColor(config.WheelSliceColor);
			config.WheelTextColor = NormalizeHexColor(config.WheelTextColor);
			config.Theme = NormalizeChoice(config.Theme, "system", "dark", "light");
			config.Language = NormalizeChoice(config.Language, "system", "en", "ru");

			if (config.HotkeyKeys != null) {
				IEnumerable<int> keys = config.HotkeyKeys.Where(vk => vk is >= 1 and <= 0xFE);
				if (!config.DistinguishLeftRightModifiers)
					keys = keys.Select(KeyboardHookService.NormalizeKey);

				var validKeys = keys.Distinct().Take(5).ToList();
				config.HotkeyKeys = KeyboardHookService.IsValidHotkeySequence(validKeys, config.DistinguishLeftRightModifiers)
					? validKeys
					: null;
			}

			if (config.NavigationKey is < 1 or > 0xFE) {
				config.NavigationKey = null;
			} else if (config.NavigationKey.HasValue) {
				int navKey = config.DistinguishLeftRightModifiers
					? config.NavigationKey.Value
					: KeyboardHookService.NormalizeKey(config.NavigationKey.Value);
				config.NavigationKey = KeyboardHookService.HotkeyContainsKey(
					config.HotkeyKeys,
					navKey,
					config.DistinguishLeftRightModifiers
				) ? null : navKey;
			}

			if (config.LayoutLoop == null || config.LayoutLoop.Count < 2)
				config.LayoutLoop = ["english", "russian"];
			else
				config.LayoutLoop = config.LayoutLoop
					.Where(s => !string.IsNullOrWhiteSpace(s))
					.Select(s => s.Trim())
					.Distinct(StringComparer.OrdinalIgnoreCase)
					.ToList();

			if (config.LayoutLoop.Count < 2)
				config.LayoutLoop = ["english", "russian"];

			config.ExcludedProcesses = config.ExcludedProcesses == null
				? [.. AppConfig.DefaultExcludedProcesses]
				: config.ExcludedProcesses
					.Where(s => !string.IsNullOrWhiteSpace(s))
					.Select(NormalizeProcessName)
					.Distinct(StringComparer.OrdinalIgnoreCase)
					.ToList();

			return config;
		}

		public static string? NormalizeHexColor(string? value) {
			if (string.IsNullOrWhiteSpace(value))
				return null;

			string clean = value.Trim();
			if (clean.StartsWith('#'))
				clean = clean[1..];

			if (clean.Length != 6)
				return null;

			foreach (char c in clean) {
				if (!Uri.IsHexDigit(c))
					return null;
			}

			return "#" + clean.ToUpperInvariant();
		}

		private static string NormalizeChoice(string? value, params string[] allowed) {
			string clean = value?.Trim().ToLowerInvariant() ?? "";
			foreach (string option in allowed) {
				if (clean == option)
					return option;
			}

			return allowed[0];
		}

		public static string NormalizeProcessName(string name) {
			string trimmed = name.Trim();
			if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
				trimmed = trimmed[..^4];
			return trimmed.ToLowerInvariant();
		}
	}
}
