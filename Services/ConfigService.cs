using Switcher.Models;
using System.IO;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Switcher.Services {
	public class ConfigService {
		private static string LocalConfigPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.yaml");
		private static string AppDataConfigPath => Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
			"Switcher",
			"config.yaml"
		);

		private static string ResolveLoadPath(string? filePath) {
			if (filePath != null)
				return filePath;

			if (File.Exists(LocalConfigPath))
				return LocalConfigPath;

			if (File.Exists(AppDataConfigPath))
				return AppDataConfigPath;

			return LocalConfigPath;
		}

		public static AppConfig Load(string? filePath = null) {
			string path = ResolveLoadPath(filePath);

			if (!File.Exists(path))
				return new AppConfig();

			try {
				var deserializer = new DeserializerBuilder()
					.WithNamingConvention(CamelCaseNamingConvention.Instance)
					.IgnoreUnmatchedProperties()
					.Build();

				var yamlContent = File.ReadAllText(path);
				var config = deserializer.Deserialize<AppConfig>(yamlContent) ?? new AppConfig();
				if (config.LayoutLoop == null || config.LayoutLoop.Count < 2)
					config.LayoutLoop = ["english", "russian"];

				return config;
			} catch (Exception) {
				return new AppConfig();
			}
		}

		public static bool Save(AppConfig config, string? filePath = null) {
			try {
				var serializer = new SerializerBuilder()
					.WithNamingConvention(CamelCaseNamingConvention.Instance)
					.WithIndentedSequences()
					.Build();

				var yamlContent = serializer.Serialize(config);

				if (filePath != null) {
					File.WriteAllText(filePath, yamlContent);
					return true;
				}

				try {
					File.WriteAllText(LocalConfigPath, yamlContent);
					return true;
				} catch (Exception) {
					var dir = Path.GetDirectoryName(AppDataConfigPath)!;
					Directory.CreateDirectory(dir);
					File.WriteAllText(AppDataConfigPath, yamlContent);
					return true;
				}
			} catch (Exception) {
				return false;
			}
		}
	}
}
