using Switcher.Models;
using System.IO;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Switcher.Services {
	public class ConfigService {
		private static string DefaultConfigPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.yaml");

		public static AppConfig Load(string? filePath = null) {
			filePath ??= DefaultConfigPath;

			if (!File.Exists(filePath))
				return new AppConfig();

			try {
				var deserializer = new DeserializerBuilder()
					.WithNamingConvention(CamelCaseNamingConvention.Instance)
					.Build();

				var yamlContent = File.ReadAllText(filePath);
				return deserializer.Deserialize<AppConfig>(yamlContent) ?? new AppConfig();
			} catch (Exception) {

				return new AppConfig();
			}
		}

		public static bool Save(AppConfig config, string? filePath = null) {
			filePath ??= DefaultConfigPath;

			try {
				var serializer = new SerializerBuilder()
					.WithNamingConvention(CamelCaseNamingConvention.Instance)
					.WithIndentedSequences()
					.Build();

				var yamlContent = serializer.Serialize(config);
				File.WriteAllText(filePath, yamlContent);
				return true;
			} catch (Exception) {

				return false;
			}
		}
	}
}
