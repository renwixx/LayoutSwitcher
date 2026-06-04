using Switcher.Models;
using System.IO;
using System.Text;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Switcher.Services {
	public class CompiledLayout {
		public string Name { get; set; } = "";
		public List<int> LangIds { get; set; } = [];
		public Dictionary<char, char> EnToLayout { get; set; } = [];
		public Dictionary<char, char> LayoutToEn { get; set; } = [];
	}

	public class LayoutConverterService {
		private static string DefaultLayoutsPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "layouts.yaml");

		private readonly Dictionary<string, CompiledLayout> _compiledLayouts = new(StringComparer.OrdinalIgnoreCase);
		private CompiledLayout _baseLayout = new();

		public IEnumerable<string> AvailableLayouts => _compiledLayouts.Keys;
		public string BaseLayoutName => _baseLayout.Name;

		public LayoutConverterService() {
			LoadAndCompileLayouts();
		}

		private void LoadAndCompileLayouts() {
			List<LayoutDefinition> definitions;

			try {
				if (File.Exists(DefaultLayoutsPath)) {
					var deserializer = new DeserializerBuilder()
						.WithNamingConvention(CamelCaseNamingConvention.Instance)
						.Build();

					var content = File.ReadAllText(DefaultLayoutsPath);
					var container = deserializer.Deserialize<LayoutContainer>(content);
					definitions = container?.Layouts ?? GetFallbackDefinitions();
				} else {
					definitions = GetFallbackDefinitions();
					SaveDefaultLayoutsFile(definitions);
				}
			} catch (Exception) {

				definitions = GetFallbackDefinitions();
			}

			Compile(definitions);
		}

		private void Compile(List<LayoutDefinition> definitions) {
			_compiledLayouts.Clear();

			var baseDef = definitions.FirstOrDefault(d => d.IsBase) ?? definitions.FirstOrDefault();
			if (baseDef == null)
				return;

			_baseLayout = new CompiledLayout {
				Name = baseDef.Name,
				LangIds = baseDef.LangIds
			};

			for (char c = (char)32; c <= (char)126; c++) {
				_baseLayout.EnToLayout[c] = c;
				_baseLayout.LayoutToEn[c] = c;
			}

			_compiledLayouts[baseDef.Name] = _baseLayout;

			var remaining = definitions.Where(d => d != baseDef).ToList();
			int prevCount = -1;

			while (remaining.Count > 0 && remaining.Count != prevCount) {
				prevCount = remaining.Count;

				for (int i = remaining.Count - 1; i >= 0; i--) {
					var def = remaining[i];
					string parentName = string.IsNullOrEmpty(def.Parent) ? _baseLayout.Name : def.Parent;

					if (_compiledLayouts.TryGetValue(parentName, out var parentCompiled)) {
						var compiled = CompileLayout(def, parentCompiled);
						_compiledLayouts[def.Name] = compiled;
						remaining.RemoveAt(i);
					}
				}
			}
		}

		private static CompiledLayout CompileLayout(LayoutDefinition def, CompiledLayout parent) {
			var compiled = new CompiledLayout {
				Name = def.Name,
				LangIds = def.LangIds,
				EnToLayout = new Dictionary<char, char>(parent.EnToLayout),
				LayoutToEn = new Dictionary<char, char>(parent.LayoutToEn)
			};

			int minLen = Math.Min(def.BaseChars.Length, def.TargetChars.Length);
			for (int i = 0; i < minLen; i++) {
				char parentChar = def.BaseChars[i];
				char childChar = def.TargetChars[i];

				if (parent.LayoutToEn.TryGetValue(parentChar, out char enChar))
					compiled.EnToLayout[enChar] = childChar;
				else
					compiled.EnToLayout[parentChar] = childChar;
			}

			compiled.LayoutToEn.Clear();
			foreach (var kvp in compiled.EnToLayout)

				compiled.LayoutToEn[kvp.Value] = kvp.Key;


			return compiled;
		}

		public string? GetLayoutNameByLangId(ushort langId) {
			foreach (var layout in _compiledLayouts)

				if (layout.Value.LangIds.Contains(langId))

					return layout.Key;


			return null;
		}

		public string ConvertToTarget(string input, string targetLayoutName, out ushort targetLangId) {
			targetLangId = 0;

			if (string.IsNullOrEmpty(input) || _compiledLayouts.Count <= 1 || string.IsNullOrEmpty(targetLayoutName))

				return input;


			if (!_compiledLayouts.TryGetValue(targetLayoutName, out var targetLayout))

				return input;


			if (targetLayout.LangIds.Count > 0)

				targetLangId = (ushort)targetLayout.LangIds[0];


			CompiledLayout? detectedSourceLayout = null;
			int maxMatchCount = 0;

			int sampleLength = Math.Min(input.Length, 100);

			foreach (var layout in _compiledLayouts.Values) {
				if (layout == targetLayout)
					continue;

				int matchCount = 0;
				for (int i = 0; i < sampleLength; i++)

					if (layout.LayoutToEn.ContainsKey(input[i]))

						matchCount++;



				if (matchCount > maxMatchCount) {
					maxMatchCount = matchCount;
					detectedSourceLayout = layout;
				}
			}

			detectedSourceLayout ??= _baseLayout;

			if (detectedSourceLayout == targetLayout)
				return input;

			string englishText = input;
			if (detectedSourceLayout != _baseLayout)

				englishText = Translate(input, detectedSourceLayout.LayoutToEn);


			string finalText = englishText;
			if (targetLayout != _baseLayout)

				finalText = Translate(englishText, targetLayout.EnToLayout);


			return finalText;
		}

		private static string Translate(string input, Dictionary<char, char> map) {
			var sb = new StringBuilder(input.Length);
			foreach (char c in input)

				if (map.TryGetValue(c, out char converted))

					sb.Append(converted);

				else

					sb.Append(c);


			return sb.ToString();
		}

		private static List<LayoutDefinition> GetFallbackDefinitions() {
			return
			[
				new() { Name = "english", IsBase = true, LangIds = [0x0409] },
				new() {
					Name = "russian",
					Parent = "english",
					LangIds = [0x0419],
					BaseChars = "`qwertyuiop[]asdfghjkl;'zxcvbnm,./~QWERTYUIOP{}ASDFGHJKL:\"ZXCVBNM<>?@#$^&",
					TargetChars = "ёйцукенгшщзхъфывапролджэячсмитьбю.ЁЙЦУКЕНГШЩЗХЪФЫВАПРОЛДЖЭЯЧСМИТЬБЮ,\"№;:?"
				},
				new LayoutDefinition
				{
					Name = "german",
					Parent = "english",
					LangIds = [0x0407],
					BaseChars = "yYzZ[];'\\/{}:\"|<>?`-=~@#^&*()_+",
					TargetChars = "zZyYü+öä#-Ü*ÖÄ';:_^ß´°\"§&/()=?`"
				},
				new LayoutDefinition
				{
					Name = "ukrainian",
					Parent = "russian",
					LangIds = [0x0422],
					BaseChars = "ыъэёЫЪЭЁ",
					TargetChars = "іїє'ІЇЄ'"
				}
			];
		}

		private static void SaveDefaultLayoutsFile(List<LayoutDefinition> definitions) {
			try {
				var serializer = new SerializerBuilder()
					.WithNamingConvention(CamelCaseNamingConvention.Instance)
					.WithIndentedSequences()
					.Build();

				var container = new LayoutContainer { Layouts = definitions };
				var yaml = serializer.Serialize(container);
				File.WriteAllText(DefaultLayoutsPath, yaml);
			} catch (Exception) {

			}
		}
	}
}
