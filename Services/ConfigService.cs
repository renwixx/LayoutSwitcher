using Switcher.Models;
using System.IO;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Switcher.Services {
	public static class ConfigService {
		public static string LocalConfigPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.yaml");

		public static string AppDataConfigPath => Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
			"Switcher",
			"config.yaml"
		);

		public static AppConfig Load(out string? warning, string? filePath = null) {
			warning = null;
			string path = ResolveLoadPath(filePath);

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

		public static bool Save(AppConfig config, string? filePath = null) {
			string targetPath = filePath ?? AppDataConfigPath;
			try {
				var serializer = new SerializerBuilder()
					.WithNamingConvention(CamelCaseNamingConvention.Instance)
					.WithIndentedSequences()
					.Build();

				var yamlContent = serializer.Serialize(Normalize(config));

				string? dir = Path.GetDirectoryName(targetPath);
				if (!string.IsNullOrEmpty(dir))
					Directory.CreateDirectory(dir);

				string tmpPath = targetPath + ".tmp";
				File.WriteAllText(tmpPath, yamlContent);
				File.Move(tmpPath, targetPath, overwrite: true);
				return true;
			} catch (Exception ex) {
				LogService.Error($"Failed to save config to {targetPath}", ex);
				return false;
			}
		}

		private static string ResolveLoadPath(string? filePath) {
			if (filePath != null)
				return filePath;

			if (File.Exists(AppDataConfigPath))
				return AppDataConfigPath;

			// Migrate legacy config stored next to the executable into %AppData%\Switcher
			if (File.Exists(LocalConfigPath)) {
				try {
					string dir = Path.GetDirectoryName(AppDataConfigPath)!;
					Directory.CreateDirectory(dir);
					File.Copy(LocalConfigPath, AppDataConfigPath, overwrite: false);
					LogService.Info($"Migrated config from {LocalConfigPath} to {AppDataConfigPath}");
					return AppDataConfigPath;
				} catch (Exception ex) {
					LogService.Error("Failed to migrate local config to AppData", ex);
					return LocalConfigPath;
				}
			}

			return AppDataConfigPath;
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

		private static AppConfig Normalize(AppConfig config) {
			config.CopyTimeoutMs = Math.Clamp(config.CopyTimeoutMs, 100, 5000);
			config.PasteRestoreDelayMs = Math.Clamp(config.PasteRestoreDelayMs, 50, 3000);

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

		public static string NormalizeProcessName(string name) {
			string trimmed = name.Trim();
			if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
				trimmed = trimmed[..^4];
			return trimmed.ToLowerInvariant();
		}
	}
}
