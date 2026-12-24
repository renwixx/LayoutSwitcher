using Microsoft.Win32;
using Switcher.Models;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Switcher.Services {
	internal interface ISystemLayoutProvider {
		IntPtr[] GetInstalledHkls();
		(Dictionary<char, char> BaseToLayout, Dictionary<char, char> LayoutToBase, HashSet<char> ExtraChars) ExtractHklCharacterMap(IntPtr hkl);
		string? ResolveLayoutVariantName(IntPtr hkl, ushort langId);
	}

	public class CompiledLayout {
		public string Name { get; set; } = "";
		public string DisplayCode { get; set; } = "";
		public List<int> LangIds { get; set; } = [];
		public List<IntPtr> Hkls { get; set; } = [];
		public Dictionary<char, char> BaseToLayout { get; set; } = [];
		public Dictionary<char, char> LayoutToBase { get; set; } = [];
		public HashSet<char> ExtraChars { get; set; } = [];
		public Dictionary<char, char> KeyOverrides { get; set; } = [];

		internal bool ContainsChar(char c) => LayoutToBase.ContainsKey(c) || ExtraChars.Contains(c);
	}

	public class LayoutConverterService {
		private static string LocalLayoutsPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "layouts.yaml");
		private static string AppDataLayoutsPath => Path.Combine(ConfigService.DataDirectory, "layouts.yaml");

		internal static readonly (uint ScanCode, char Unshifted, char Shifted)[] StandardKeyMap = [
			(0x29, '`', '~'),
			(0x02, '1', '!'),
			(0x03, '2', '@'),
			(0x04, '3', '#'),
			(0x05, '4', '$'),
			(0x06, '5', '%'),
			(0x07, '6', '^'),
			(0x08, '7', '&'),
			(0x09, '8', '*'),
			(0x0A, '9', '('),
			(0x0B, '0', ')'),
			(0x0C, '-', '_'),
			(0x0D, '=', '+'),
			(0x10, 'q', 'Q'),
			(0x11, 'w', 'W'),
			(0x12, 'e', 'E'),
			(0x13, 'r', 'R'),
			(0x14, 't', 'T'),
			(0x15, 'y', 'Y'),
			(0x16, 'u', 'U'),
			(0x17, 'i', 'I'),
			(0x18, 'o', 'O'),
			(0x19, 'p', 'P'),
			(0x1A, '[', '{'),
			(0x1B, ']', '}'),
			(0x2B, '\\', '|'),
			(0x1E, 'a', 'A'),
			(0x1F, 's', 'S'),
			(0x20, 'd', 'D'),
			(0x21, 'f', 'F'),
			(0x22, 'g', 'G'),
			(0x23, 'h', 'H'),
			(0x24, 'j', 'J'),
			(0x25, 'k', 'K'),
			(0x26, 'l', 'L'),
			(0x27, ';', ':'),
			(0x28, '\'', '"'),
			(0x2C, 'z', 'Z'),
			(0x2D, 'x', 'X'),
			(0x2E, 'c', 'C'),
			(0x2F, 'v', 'V'),
			(0x30, 'b', 'B'),
			(0x31, 'n', 'N'),
			(0x32, 'm', 'M'),
			(0x33, ',', '<'),
			(0x34, '.', '>'),
			(0x35, '/', '?'),
			// ISO OEM_102 key (between Left Shift and Z on European keyboards)
			(0x56, '\uE056', '\uE156'),
			(0x39, ' ', ' ')
		];

		private readonly Dictionary<string, CompiledLayout> _compiledLayouts = new(StringComparer.OrdinalIgnoreCase);
		private readonly List<string> _loadWarnings = [];
		private List<LayoutDefinition> _loadedDefinitions = [];
		private CompiledLayout _baseLayout = new();

		private readonly ISystemLayoutProvider _systemLayoutProvider;
		private bool _loadSystemLayouts;
		private readonly string? _customPath;
		private readonly string? _appDataPath;
		private readonly string? _localPath;
		private readonly List<LayoutDefinition>? _staticDefinitions;
		private IntPtr[] _lastSystemHkls = [];

		public IEnumerable<string> AvailableLayouts => _compiledLayouts.Keys;
		public string BaseLayoutName => _baseLayout.Name;
		public IReadOnlyList<string> LoadWarnings => _loadWarnings;

		public LayoutConverterService(bool loadSystemLayouts = true, string? layoutsPath = null)
			: this(loadSystemLayouts, layoutsPath, AppDataLayoutsPath, LocalLayoutsPath, Win32SystemLayoutProvider.Instance) {
		}

		internal LayoutConverterService(
			bool loadSystemLayouts,
			string? customPath,
			string appDataPath,
			string localPath,
			ISystemLayoutProvider? systemLayoutProvider = null
		) {
			_systemLayoutProvider = systemLayoutProvider ?? Win32SystemLayoutProvider.Instance;
			_loadSystemLayouts = loadSystemLayouts;
			_customPath = customPath;
			_appDataPath = appDataPath;
			_localPath = localPath;
			LoadAndCompileLayouts(loadSystemLayouts, customPath, appDataPath, localPath);
		}

		internal LayoutConverterService(List<LayoutDefinition> definitions, ISystemLayoutProvider? systemLayoutProvider = null) {
			_systemLayoutProvider = systemLayoutProvider ?? Win32SystemLayoutProvider.Instance;
			_staticDefinitions = definitions;
			_loadedDefinitions = definitions;
			_loadSystemLayouts = systemLayoutProvider != null;
			Compile(definitions);
			if (_loadSystemLayouts)
				OverlayInstalledWindowsLayouts();
			ApplyAllKeyOverrides(definitions);
		}

		public bool IsSystemLayout(string layoutName) =>
			_compiledLayouts.TryGetValue(layoutName, out var layout) && layout.Hkls.Count > 0;

		public (string DisplayCode, Dictionary<char, char> BaseToLayout, Dictionary<char, char> KeyOverrides, bool IsSystemLayout)? GetLayoutSnapshot(string layoutName) {
			if (!_compiledLayouts.TryGetValue(layoutName, out var layout))
				return null;

			return (
				layout.DisplayCode,
				new Dictionary<char, char>(layout.BaseToLayout),
				new Dictionary<char, char>(layout.KeyOverrides),
				layout.Hkls.Count > 0
			);
		}

		public bool SaveLayoutCustomization(string layoutName, string displayCode, Dictionary<char, char> keyOverrides) {
			if (!_compiledLayouts.TryGetValue(layoutName, out var compiled))
				return false;

			string cleanCode = string.IsNullOrWhiteSpace(displayCode)
				? MakeDefaultDisplayCode(layoutName)
				: displayCode.Trim().ToUpperInvariant();
			if (cleanCode.Length > 4)
				cleanCode = cleanCode[..4];

			var serializedOverrides = new Dictionary<string, string>();
			foreach (var kvp in keyOverrides)
				serializedOverrides[kvp.Key.ToString()] = kvp.Value.ToString();

			var defs = _loadedDefinitions.Count > 0
				? [.. _loadedDefinitions]
				: GetFallbackDefinitions();

			var existing = defs.FirstOrDefault(d => string.Equals(d.Name, compiled.Name, StringComparison.OrdinalIgnoreCase));
			if (existing != null) {
				existing.DisplayCode = cleanCode;
				existing.KeyOverrides = serializedOverrides.Count > 0 ? serializedOverrides : null;
			} else {
				defs.Add(new LayoutDefinition {
					Name = compiled.Name,
					DisplayCode = cleanCode,
					Parent = _baseLayout.Name,
					LangIds = [.. compiled.LangIds],
					KeyOverrides = serializedOverrides.Count > 0 ? serializedOverrides : null
				});
			}

			string targetPath = _customPath ?? _appDataPath ?? AppDataLayoutsPath;
			if (!SaveLayoutsFile(defs, targetPath))
				return false;

			if (_staticDefinitions != null) {
				_staticDefinitions.Clear();
				_staticDefinitions.AddRange(defs);
			}

			Reload();
			return true;
		}

		public bool ResetLayoutCustomization(string layoutName) {
			if (!_compiledLayouts.TryGetValue(layoutName, out var compiled))
				return false;

			var fallback = GetFallbackDefinitions()
				.FirstOrDefault(d => string.Equals(d.Name, compiled.Name, StringComparison.OrdinalIgnoreCase));
			string defaultCode = fallback?.DisplayCode ?? MakeDefaultDisplayCode(compiled.Name);

			return SaveLayoutCustomization(compiled.Name, defaultCode, []);
		}

		public void Reload(bool? loadSystemLayouts = null) {
			if (loadSystemLayouts.HasValue)
				_loadSystemLayouts = loadSystemLayouts.Value;

			_loadWarnings.Clear();
			_lastSystemHkls = [];

			if (_staticDefinitions != null) {
				Compile(_staticDefinitions);
				if (_loadSystemLayouts)
					OverlayInstalledWindowsLayouts();
				ApplyAllKeyOverrides(_staticDefinitions);
			} else {
				LoadAndCompileLayouts(_loadSystemLayouts, _customPath, _appDataPath!, _localPath!);
			}
		}

		public bool ReloadIfSystemLayoutsChanged() {
			if (!_loadSystemLayouts)
				return false;

			IntPtr[] current = _systemLayoutProvider.GetInstalledHkls();
			if (current.AsSpan().SequenceEqual(_lastSystemHkls))
				return false;

			_loadWarnings.Clear();
			if (_staticDefinitions != null) {
				Compile(_staticDefinitions);
				OverlayInstalledWindowsLayouts(current);
				ApplyAllKeyOverrides(_staticDefinitions);
			} else {
				LoadAndCompileLayouts(true, _customPath, _appDataPath!, _localPath!, current);
			}

			return true;
		}

		public string GetDisplayCode(string layoutName) {
			if (_compiledLayouts.TryGetValue(layoutName, out var layout) && !string.IsNullOrWhiteSpace(layout.DisplayCode))
				return layout.DisplayCode;

			return MakeDefaultDisplayCode(layoutName);
		}

		public List<string> SanitizeLayoutLoop(IEnumerable<string>? loop) {
			var valid = new List<string>();
			if (loop != null) {
				foreach (var name in loop) {
					if (_compiledLayouts.TryGetValue(name, out var layout) &&
						!valid.Contains(layout.Name, StringComparer.OrdinalIgnoreCase)) {
						valid.Add(layout.Name);
					}
				}
			}

			if (valid.Count < 2) {
				foreach (var name in _compiledLayouts.Keys) {
					if (!valid.Contains(name, StringComparer.OrdinalIgnoreCase))
						valid.Add(name);
					if (valid.Count >= 2)
						break;
				}
			}

			return valid;
		}

		private void LoadAndCompileLayouts(
			bool loadSystemLayouts,
			string? customPath,
			string appDataPath,
			string localPath,
			IntPtr[]? preloadedHkls = null
		) {
			List<LayoutDefinition> definitions;

			try {
				string? path = customPath != null
					? (File.Exists(customPath) ? customPath : null)
					: File.Exists(appDataPath)
						? appDataPath
						: File.Exists(localPath) ? localPath : null;

				if (path != null) {
					var deserializer = new DeserializerBuilder()
						.WithNamingConvention(CamelCaseNamingConvention.Instance)
						.IgnoreUnmatchedProperties()
						.Build();

					var content = File.ReadAllText(path);
					var container = deserializer.Deserialize<LayoutContainer>(content);
					if (container?.Layouts is { Count: > 0 }) {
						definitions = container.Layouts;
					} else {
						AddWarning($"layouts.yaml at '{path}' contains no layouts; using built-in defaults.");
						definitions = GetFallbackDefinitions();
					}
				} else {
					definitions = GetFallbackDefinitions();
					if (customPath == null)
						SaveDefaultLayoutsFile(definitions, appDataPath);
				}
			} catch (Exception ex) {
				LogService.Error("Failed to parse layouts.yaml", ex);
				AddWarning($"Failed to parse layouts.yaml ({ex.Message}); using built-in defaults.");
				definitions = GetFallbackDefinitions();
			}

			_loadedDefinitions = definitions;
			Compile(definitions);

			if (loadSystemLayouts)
				OverlayInstalledWindowsLayouts(preloadedHkls);

			ApplyAllKeyOverrides(definitions);
		}

		private void ApplyAllKeyOverrides(List<LayoutDefinition> definitions) {
			foreach (var def in definitions) {
				if (def.KeyOverrides == null || def.KeyOverrides.Count == 0)
					continue;
				if (!_compiledLayouts.TryGetValue(def.Name, out var compiled))
					continue;

				ApplyKeyOverrides(compiled, def.KeyOverrides);
			}
		}

		private static void ApplyKeyOverrides(CompiledLayout compiled, Dictionary<string, string> overrides) {
			compiled.KeyOverrides.Clear();
			foreach (var kvp in overrides) {
				if (kvp.Key.Length != 1 || kvp.Value.Length != 1)
					continue;

				char baseChar = kvp.Key[0];
				char targetChar = kvp.Value[0];
				compiled.BaseToLayout[baseChar] = targetChar;
				compiled.KeyOverrides[baseChar] = targetChar;
			}

			compiled.LayoutToBase.Clear();
			foreach (var kvp in compiled.BaseToLayout)
				compiled.LayoutToBase.TryAdd(kvp.Value, kvp.Key);
		}

		private void Compile(List<LayoutDefinition> definitions) {
			_compiledLayouts.Clear();

			var validated = new List<LayoutDefinition>();
			var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			int baseCount = 0;

			foreach (var def in definitions) {
				if (string.IsNullOrWhiteSpace(def.Name)) {
					AddWarning("Skipped layout with empty name in layouts.yaml.");
					continue;
				}

				if (!seenNames.Add(def.Name)) {
					AddWarning($"Skipped duplicate layout '{def.Name}' in layouts.yaml.");
					continue;
				}

				if (def.IsBase) {
					baseCount++;
					if (baseCount > 1)
						AddWarning($"Multiple layouts marked isBase=true; ignoring isBase on '{def.Name}'.");
				}

				if (def.BaseChars.Length != def.TargetChars.Length) {
					AddWarning(
						$"Layout '{def.Name}' has mismatched baseChars ({def.BaseChars.Length}) and targetChars ({def.TargetChars.Length}); truncating to shorter length."
					);
				}

				validated.Add(def);
			}

			var baseDef = validated.FirstOrDefault(d => d.IsBase) ?? validated.FirstOrDefault();
			if (baseDef == null)
				return;

			_baseLayout = new CompiledLayout {
				Name = baseDef.Name,
				DisplayCode = string.IsNullOrWhiteSpace(baseDef.DisplayCode)
					? MakeDefaultDisplayCode(baseDef.Name)
					: baseDef.DisplayCode.Trim().ToUpperInvariant(),
				LangIds = [.. baseDef.LangIds]
			};

			for (char c = (char)32; c <= (char)126; c++) {
				_baseLayout.BaseToLayout[c] = c;
				_baseLayout.LayoutToBase[c] = c;
			}

			_compiledLayouts[baseDef.Name] = _baseLayout;

			var remaining = validated.Where(d => d != baseDef).ToList();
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

			if (remaining.Count > 0) {
				string skipped = string.Join(", ", remaining.Select(r => $"{r.Name} (parent: {r.Parent})"));
				AddWarning($"Skipped layouts with unresolved or cyclic parent: {skipped}.");
			}
		}

		private static CompiledLayout CompileLayout(LayoutDefinition def, CompiledLayout parent) {
			var compiled = new CompiledLayout {
				Name = def.Name,
				DisplayCode = string.IsNullOrWhiteSpace(def.DisplayCode)
					? MakeDefaultDisplayCode(def.Name)
					: def.DisplayCode.Trim().ToUpperInvariant(),
				LangIds = [.. def.LangIds],
				BaseToLayout = new Dictionary<char, char>(parent.BaseToLayout),
				LayoutToBase = new Dictionary<char, char>(parent.LayoutToBase)
			};

			int minLen = Math.Min(def.BaseChars.Length, def.TargetChars.Length);
			for (int i = 0; i < minLen; i++) {
				char parentChar = def.BaseChars[i];
				char childChar = def.TargetChars[i];

				if (parent.LayoutToBase.TryGetValue(parentChar, out char baseChar))
					compiled.BaseToLayout[baseChar] = childChar;
				else
					compiled.BaseToLayout[parentChar] = childChar;
			}

			compiled.LayoutToBase.Clear();
			foreach (var kvp in compiled.BaseToLayout)
				compiled.LayoutToBase.TryAdd(kvp.Value, kvp.Key);

			return compiled;
		}

		// Extracts exact physical-key mappings from installed Windows keyboard layouts (HKLs)
		// so non-standard variants (Dvorak, Colemak, Russian Typewriter, Ukrainian Legacy, etc.) work automatically.
		private void OverlayInstalledWindowsLayouts(IntPtr[]? preloadedHkls = null) {
			try {
				IntPtr[] hkls = preloadedHkls ?? _systemLayoutProvider.GetInstalledHkls();
				_lastSystemHkls = [.. hkls];
				if (hkls.Length == 0)
					return;

				var boundLayouts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				var seenHkls = new HashSet<IntPtr>();

				for (int i = 0; i < hkls.Length; i++) {
					IntPtr hkl = hkls[i];
					if (!seenHkls.Add(hkl))
						continue;
					ushort langId = (ushort)(hkl.ToInt64() & 0xFFFF);

					var (baseToLayout, layoutToBase, extraChars) = _systemLayoutProvider.ExtractHklCharacterMap(hkl);
					if (baseToLayout.Count < 20)
						continue;

					CompiledLayout? existing = FindUnboundLayoutByLangId(langId, boundLayouts);
					if (existing != null) {
						existing.BaseToLayout = new Dictionary<char, char>(baseToLayout);
						existing.LayoutToBase = new Dictionary<char, char>(layoutToBase);
						existing.ExtraChars = new HashSet<char>(extraChars);
						if (!existing.LangIds.Contains(langId))
							existing.LangIds.Add(langId);
						if (!existing.Hkls.Contains(hkl))
							existing.Hkls.Add(hkl);
						boundLayouts.Add(existing.Name);
						LogService.Info($"Bound system HKL 0x{hkl.ToInt64():X8} to layout '{existing.Name}' ({baseToLayout.Count} chars, {extraChars.Count} AltGr)");
					} else {
						var (name, code) = BuildSystemLayoutIdentity(hkl, langId);
						var dynamicLayout = new CompiledLayout {
							Name = name,
							DisplayCode = code,
							LangIds = [langId],
							Hkls = [hkl],
							BaseToLayout = baseToLayout,
							LayoutToBase = layoutToBase,
							ExtraChars = extraChars
						};
						_compiledLayouts[name] = dynamicLayout;
						boundLayouts.Add(name);
						LogService.Info($"Registered dynamic system layout '{name}' (code={code}, HKL=0x{hkl.ToInt64():X8})");
					}
				}
			} catch (Exception ex) {
				LogService.Error("Failed to enumerate installed Windows keyboard layouts", ex);
			}
		}

		private CompiledLayout? FindUnboundLayoutByLangId(ushort langId, HashSet<string> boundLayouts) {
			foreach (var kvp in _compiledLayouts) {
				if (!boundLayouts.Contains(kvp.Key) && kvp.Value.LangIds.Contains(langId))
					return kvp.Value;
			}

			ushort primary = (ushort)(langId & 0x03FF);
			foreach (var kvp in _compiledLayouts) {
				if (boundLayouts.Contains(kvp.Key))
					continue;
				foreach (int id in kvp.Value.LangIds) {
					if ((id & 0x03FF) == primary)
						return kvp.Value;
				}
			}

			return null;
		}

		private (string Name, string DisplayCode) BuildSystemLayoutIdentity(IntPtr hkl, ushort langId) {
			string baseName = $"layout_{langId:x4}";
			string displayCode = "??";

			try {
				var culture = CultureInfo.GetCultureInfo(langId);
				string langName = culture.IsNeutralCulture ? culture.EnglishName : culture.Parent.EnglishName;
				if (!string.IsNullOrWhiteSpace(langName))
					baseName = langName.ToLowerInvariant();

				if (!string.IsNullOrWhiteSpace(culture.TwoLetterISOLanguageName))
					displayCode = culture.TwoLetterISOLanguageName.ToUpperInvariant();
			} catch (CultureNotFoundException) {
			}

			if (!_compiledLayouts.ContainsKey(baseName))
				return (baseName, displayCode);

			string? variant = _systemLayoutProvider.ResolveLayoutVariantName(hkl, langId);
			string candidate = !string.IsNullOrWhiteSpace(variant)
				? $"{baseName} ({variant.ToLowerInvariant()})"
				: $"{baseName} ({((hkl.ToInt64() >> 16) & 0xFFFF):x4})";

			int suffix = 2;
			string uniqueName = candidate;
			while (_compiledLayouts.ContainsKey(uniqueName)) {
				uniqueName = $"{candidate} #{suffix}";
				suffix++;
			}

			return (uniqueName, displayCode);
		}

		private static string? ResolveLayoutVariantName(IntPtr hkl, ushort langId) {
			try {
				const string layoutsKeyPath = @"SYSTEM\CurrentControlSet\Control\Keyboard Layouts";
				using var root = Registry.LocalMachine.OpenSubKey(layoutsKeyPath);
				if (root == null)
					return null;

				return ResolveLayoutVariantName(
					hkl,
					langId,
					klid => {
						using var sub = root.OpenSubKey(klid);
						return sub?.GetValue("Layout Text") as string;
					},
					targetLayoutId => {
						foreach (string subName in root.GetSubKeyNames()) {
							using var sub = root.OpenSubKey(subName);
							if (string.Equals(sub?.GetValue("Layout Id") as string, targetLayoutId, StringComparison.OrdinalIgnoreCase))
								return sub?.GetValue("Layout Text") as string;
						}
						return null;
					}
				);
			} catch (Exception) {
				return null;
			}
		}

		internal static string? ResolveLayoutVariantName(
			IntPtr hkl,
			ushort langId,
			Func<string, string?> lookupByKlid,
			Func<string, string?> lookupByLayoutId
		) {
			ushort hiWord = (ushort)((hkl.ToInt64() >> 16) & 0xFFFF);
			if ((hiWord & 0xF000) == 0xF000) {
				string targetLayoutId = (hiWord & 0x0FFF).ToString("X4");
				string? byId = lookupByLayoutId(targetLayoutId);
				return string.IsNullOrWhiteSpace(byId) ? null : byId;
			}

			string[] candidateKlids = [
				$"{hiWord:X4}{langId:X4}",
				$"0000{hiWord:X4}",
				$"0000{langId:X4}"
			];
			foreach (string klid in candidateKlids) {
				string? text = lookupByKlid(klid);
				if (!string.IsNullOrWhiteSpace(text))
					return text;
			}

			return null;
		}

		private static (Dictionary<char, char> BaseToLayout, Dictionary<char, char> LayoutToBase, HashSet<char> ExtraChars) ExtractHklCharacterMap(IntPtr hkl) {
			var baseToLayout = new Dictionary<char, char>(StandardKeyMap.Length * 2);
			var unshiftedState = new byte[256];
			var shiftedState = new byte[256];
			shiftedState[VK_SHIFT] = 0x80;
			// AltGr on Windows is represented as Ctrl+Alt in the keyboard state array.
			var altGrState = new byte[256];
			altGrState[VK_CONTROL] = 0x80;
			altGrState[VK_MENU] = 0x80;
			var altGrShiftedState = new byte[256];
			altGrShiftedState[VK_CONTROL] = 0x80;
			altGrShiftedState[VK_MENU] = 0x80;
			altGrShiftedState[VK_SHIFT] = 0x80;
			var altGrCandidates = new List<char>();
			var buffer = new StringBuilder(8);

			foreach (var (scanCode, baseUnshifted, baseShifted) in StandardKeyMap) {
				if (scanCode == 0x39) {
					baseToLayout[' '] = ' ';
					continue;
				}

				uint vk = MapVirtualKeyEx(scanCode, MAPVK_VSC_TO_VK_EX, hkl);
				if (vk == 0)
					continue;

				if (TryQueryChar(vk, scanCode, unshiftedState, buffer, hkl, out char unshiftedChar))
					baseToLayout[baseUnshifted] = unshiftedChar;

				if (TryQueryChar(vk, scanCode, shiftedState, buffer, hkl, out char shiftedChar))
					baseToLayout[baseShifted] = shiftedChar;

				if (TryQueryChar(vk, scanCode, altGrState, buffer, hkl, out char altGrChar))
					altGrCandidates.Add(altGrChar);

				if (TryQueryChar(vk, scanCode, altGrShiftedState, buffer, hkl, out char altGrShiftedChar))
					altGrCandidates.Add(altGrShiftedChar);
			}

			var layoutToBase = new Dictionary<char, char>(baseToLayout.Count);
			foreach (var kvp in baseToLayout)
				layoutToBase.TryAdd(kvp.Value, kvp.Key);

			var extraChars = new HashSet<char>();
			foreach (char c in altGrCandidates) {
				if (!layoutToBase.ContainsKey(c))
					extraChars.Add(c);
			}

			return (baseToLayout, layoutToBase, extraChars);
		}

		private static bool TryQueryChar(uint vk, uint scanCode, byte[] keyState, StringBuilder buffer, IntPtr hkl, out char result) {
			result = '\0';
			buffer.Clear();

			// Bit 2 (0x04) tells Windows 10 1607+ not to mutate dead-key keyboard state.
			int rc = ToUnicodeEx(vk, scanCode, keyState, buffer, buffer.Capacity, 0x04, hkl);
			if ((rc == 1 || rc == -1) && buffer.Length > 0 && !char.IsControl(buffer[0])) {
				result = buffer[0];
				return true;
			}

			return false;
		}

		public string? GetLayoutNameByHkl(IntPtr hkl) {
			if (hkl == IntPtr.Zero)
				return null;

			foreach (var layout in _compiledLayouts) {
				if (layout.Value.Hkls.Contains(hkl))
					return layout.Key;
			}

			ushort langId = (ushort)(hkl.ToInt64() & 0xFFFF);
			return GetLayoutNameByLangId(langId);
		}

		public string? GetLayoutNameByLangId(ushort langId) {
			foreach (var layout in _compiledLayouts) {
				if (layout.Value.LangIds.Contains(langId))
					return layout.Key;
			}

			ushort primary = (ushort)(langId & 0x03FF);
			foreach (var layout in _compiledLayouts) {
				foreach (int id in layout.Value.LangIds) {
					if ((id & 0x03FF) == primary)
						return layout.Key;
				}
			}

			return null;
		}

		public string ConvertToTarget(
			string input,
			string targetLayoutName,
			out ushort targetLangId,
			IEnumerable<string>? activeLayouts = null,
			string? currentLayoutName = null
		) => ConvertToTarget(input, targetLayoutName, out targetLangId, out _, activeLayouts, currentLayoutName);

		public string ConvertToTarget(
			string input,
			string targetLayoutName,
			out ushort targetLangId,
			out IntPtr targetHkl,
			IEnumerable<string>? activeLayouts = null,
			string? currentLayoutName = null
		) {
			targetLangId = 0;
			targetHkl = IntPtr.Zero;

			if (string.IsNullOrEmpty(input) || _compiledLayouts.Count <= 1 || string.IsNullOrEmpty(targetLayoutName))
				return input;

			if (!_compiledLayouts.TryGetValue(targetLayoutName, out var targetLayout))
				return input;

			if (targetLayout.LangIds.Count > 0)
				targetLangId = (ushort)targetLayout.LangIds[0];

			if (targetLayout.Hkls.Count > 0)
				targetHkl = targetLayout.Hkls[0];

			var candidates = BuildCandidates(activeLayouts, targetLayout, currentLayoutName);
			var activeSet = activeLayouts != null
				? new HashSet<string>(activeLayouts, StringComparer.OrdinalIgnoreCase)
				: null;
			bool targetIsCurrentLayout = currentLayoutName != null &&
				string.Equals(targetLayout.Name, currentLayoutName, StringComparison.OrdinalIgnoreCase);

			// Whole-text dominant non-target layout serves as a soft tie-breaker when individual
			// words are ambiguous between two non-target Latin layouts (e.g. "über zpsr").
			CompiledLayout? wholeTextSource = DetectDominantNonTarget(input, candidates, targetLayout);

			var result = new StringBuilder(input.Length);
			int i = 0;
			while (i < input.Length) {
				if (char.IsWhiteSpace(input[i])) {
					int wsStart = i;
					while (i < input.Length && char.IsWhiteSpace(input[i]))
						i++;
					result.Append(input, wsStart, i - wsStart);
					continue;
				}

				int tokenStart = i;
				while (i < input.Length && !char.IsWhiteSpace(input[i]))
					i++;

				string token = input.Substring(tokenStart, i - tokenStart);
				string convertedToken = ConvertToken(
					token,
					candidates,
					activeSet,
					targetLayout,
					currentLayoutName,
					targetIsCurrentLayout,
					wholeTextSource
				);
				result.Append(convertedToken);
			}

			return result.ToString();
		}

		private List<CompiledLayout> BuildCandidates(
			IEnumerable<string>? activeLayouts,
			CompiledLayout targetLayout,
			string? currentLayoutName
		) {
			var candidates = new List<CompiledLayout>();
			if (activeLayouts != null) {
				foreach (var name in activeLayouts) {
					if (_compiledLayouts.TryGetValue(name, out var l) && !candidates.Contains(l))
						candidates.Add(l);
				}

				if (!candidates.Contains(targetLayout))
					candidates.Add(targetLayout);
			}

			// Always include the focused window's active layout and any installed Windows layouts
			// so text typed in an installed layout outside LayoutLoop still converts accurately.
			if (!string.IsNullOrEmpty(currentLayoutName) &&
				_compiledLayouts.TryGetValue(currentLayoutName, out var currentLayout) &&
				!candidates.Contains(currentLayout)) {
				candidates.Add(currentLayout);
			}

			foreach (var layout in _compiledLayouts.Values) {
				if (layout.Hkls.Count > 0 && !candidates.Contains(layout))
					candidates.Add(layout);
			}

			if (candidates.Count < 2)
				candidates = [.. _compiledLayouts.Values];

			return candidates;
		}

		private CompiledLayout? DetectDominantNonTarget(
			string input,
			List<CompiledLayout> candidates,
			CompiledLayout targetLayout
		) {
			int sampleLen = Math.Min(input.Length, 200);
			var coverage = ComputeCharCoverage(input, sampleLen, candidates);

			CompiledLayout? best = null;
			double bestScore = 0;
			double secondScore = 0;

			foreach (var layout in candidates) {
				if (layout == targetLayout)
					continue;

				double score = ScoreSpan(input, sampleLen, layout, coverage);
				if (score > bestScore + 1e-9) {
					secondScore = bestScore;
					bestScore = score;
					best = layout;
				} else if (score > secondScore + 1e-9) {
					secondScore = score;
				}
			}

			// Only use whole-text context when one non-target layout strictly beats every other non-target layout.
			return best != null && bestScore > secondScore + 1e-9 ? best : null;
		}

		private string ConvertToken(
			string token,
			List<CompiledLayout> candidates,
			HashSet<string>? activeSet,
			CompiledLayout targetLayout,
			string? currentLayoutName,
			bool targetIsCurrentLayout,
			CompiledLayout? wholeTextSource
		) {
			int sampleLen = Math.Min(token.Length, 100);
			var effectiveCandidates = candidates;
			var charCoverage = ComputeCharCoverage(token, sampleLen, effectiveCandidates);

			// If any character is unrecognized by the primary candidate set (e.g. Ukrainian 'і' when
			// Ukrainian isn't in LayoutLoop), expand to all known layouts for this token.
			if (effectiveCandidates.Count < _compiledLayouts.Count && HasUnrecognizedLetter(token, sampleLen, charCoverage)) {
				effectiveCandidates = [.. _compiledLayouts.Values];
				charCoverage = ComputeCharCoverage(token, sampleLen, effectiveCandidates);
			}

			CompiledLayout? detectedSourceLayout = null;
			double maxScore = 0;
			int bestTieRank = -1;
			double targetScore = 0;

			foreach (var layout in effectiveCandidates) {
				double score = ScoreSpan(token, sampleLen, layout, charCoverage);
				if (layout == targetLayout) {
					targetScore = score;
					continue;
				}

				if (score <= 0)
					continue;

				int tieRank = GetTieBreakRank(layout, activeSet, currentLayoutName, wholeTextSource);
				if (score > maxScore + 1e-9 || (Math.Abs(score - maxScore) <= 1e-9 && tieRank > bestTieRank)) {
					maxScore = score;
					bestTieRank = tieRank;
					detectedSourceLayout = layout;
				}
			}

			if (detectedSourceLayout == null || maxScore <= 0)
				return token;

			if (targetScore > maxScore + 1e-9)
				return token;

			if (Math.Abs(targetScore - maxScore) <= 1e-9 && targetIsCurrentLayout)
				return token;

			return TranslateBetween(token, detectedSourceLayout, targetLayout);
		}

		private static bool HasUnrecognizedLetter(string token, int length, Dictionary<char, int> coverage) {
			for (int i = 0; i < length; i++) {
				char c = token[i];
				if (char.IsLetter(c) && coverage.TryGetValue(c, out int cov) && cov == 0)
					return true;
			}
			return false;
		}

		private int GetTieBreakRank(
			CompiledLayout layout,
			HashSet<string>? activeSet,
			string? currentLayoutName,
			CompiledLayout? wholeTextSource
		) {
			int rank = 0;
			if (currentLayoutName != null && string.Equals(layout.Name, currentLayoutName, StringComparison.OrdinalIgnoreCase))
				rank += 8;
			if (activeSet != null && activeSet.Contains(layout.Name))
				rank += 4;
			if (layout == wholeTextSource)
				rank += 2;
			if (layout == _baseLayout)
				rank += 1;
			return rank;
		}

		private static Dictionary<char, int> ComputeCharCoverage(string text, int length, List<CompiledLayout> candidates) {
			var coverage = new Dictionary<char, int>(length);
			for (int i = 0; i < length; i++) {
				char c = text[i];
				if (char.IsWhiteSpace(c) || coverage.ContainsKey(c))
					continue;

				int count = 0;
				foreach (var l in candidates) {
					if (l.ContainsChar(c))
						count++;
				}
				coverage[c] = count;
			}
			return coverage;
		}

		private static double ScoreSpan(string text, int length, CompiledLayout layout, Dictionary<char, int> coverage) {
			double score = 0;
			for (int i = 0; i < length; i++) {
				char c = text[i];
				if (coverage.TryGetValue(c, out int cov) && cov > 0 && layout.ContainsChar(c))
					score += 1.0 / cov;
			}
			return score;
		}

		private static string TranslateBetween(string input, CompiledLayout source, CompiledLayout target) {
			var sb = new StringBuilder(input.Length);
			foreach (char c in input) {
				if (!source.LayoutToBase.TryGetValue(c, out char baseChar)) {
					sb.Append(c);
					continue;
				}

				if (target.BaseToLayout.TryGetValue(baseChar, out char converted))
					sb.Append(converted);
				else if (baseChar is >= '\uE000' and <= '\uF8FF')
					sb.Append(c);
				else
					sb.Append(baseChar);
			}
			return sb.ToString();
		}

		private void AddWarning(string message) {
			_loadWarnings.Add(message);
			LogService.Warn(message);
		}

		private static string MakeDefaultDisplayCode(string name) {
			if (string.IsNullOrWhiteSpace(name))
				return "??";

			string clean = name.Trim();
			return clean.Length <= 2 ? clean.ToUpperInvariant() : clean[..2].ToUpperInvariant();
		}

		internal static List<LayoutDefinition> GetFallbackDefinitions() {
			return [
				new() { Name = "english", DisplayCode = "EN", IsBase = true, LangIds = [0x0409] },
				new() {
					Name = "russian",
					DisplayCode = "RU",
					Parent = "english",
					LangIds = [0x0419],
					BaseChars = "`qwertyuiop[]asdfghjkl;'zxcvbnm,./~QWERTYUIOP{}ASDFGHJKL:\"ZXCVBNM<>?@#$^&|",
					TargetChars = "ёйцукенгшщзхъфывапролджэячсмитьбю.ЁЙЦУКЕНГШЩЗХЪФЫВАПРОЛДЖЭЯЧСМИТЬБЮ,\"№;:?/"
				},
				new() {
					Name = "german",
					DisplayCode = "DE",
					Parent = "english",
					LangIds = [0x0407],
					BaseChars = "yYzZ[];'\\/{}:\"|<>?`-=~@#^&*()_+",
					TargetChars = "zZyYü+öä#-Ü*ÖÄ';:_^ß´°\"§&/()=?`"
				},
				new() {
					Name = "ukrainian",
					DisplayCode = "UA",
					Parent = "russian",
					LangIds = [0x0422],
					BaseChars = "ыъэёЫЪЭЁ\\/",
					TargetChars = "іїє'ІЇЄ₴ґҐ"
				}
			];
		}

		private static void SaveDefaultLayoutsFile(List<LayoutDefinition> definitions, string destinationPath) {
			SaveLayoutsFile(definitions, destinationPath);
		}

		private static bool SaveLayoutsFile(List<LayoutDefinition> definitions, string destinationPath) {
			string tmpPath = destinationPath + ".tmp";
			try {
				var serializer = new SerializerBuilder()
					.WithNamingConvention(CamelCaseNamingConvention.Instance)
					.WithIndentedSequences()
					.ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
					.Build();

				var container = new LayoutContainer { Layouts = definitions };
				var yaml = serializer.Serialize(container);

				string? dir = Path.GetDirectoryName(destinationPath);
				if (!string.IsNullOrEmpty(dir))
					Directory.CreateDirectory(dir);
				File.WriteAllText(tmpPath, yaml);
				File.Move(tmpPath, destinationPath, overwrite: true);
				return true;
			} catch (Exception ex) {
				try {
					if (File.Exists(tmpPath))
						File.Delete(tmpPath);
				} catch (Exception) {
				}
				LogService.Error($"Failed to save layouts.yaml to {destinationPath}", ex);
				return false;
			}
		}

		private sealed class Win32SystemLayoutProvider : ISystemLayoutProvider {
			public static readonly Win32SystemLayoutProvider Instance = new();

			public IntPtr[] GetInstalledHkls() {
				int count = GetKeyboardLayoutList(0, null);
				if (count <= 0)
					return [];

				var hkls = new IntPtr[count];
				int fetched = GetKeyboardLayoutList(count, hkls);
				return fetched == count ? hkls : hkls[..fetched];
			}

			public (Dictionary<char, char> BaseToLayout, Dictionary<char, char> LayoutToBase, HashSet<char> ExtraChars) ExtractHklCharacterMap(IntPtr hkl) =>
				LayoutConverterService.ExtractHklCharacterMap(hkl);

			public string? ResolveLayoutVariantName(IntPtr hkl, ushort langId) =>
				LayoutConverterService.ResolveLayoutVariantName(hkl, langId);
		}

		private const byte VK_SHIFT = 0x10;
		private const byte VK_CONTROL = 0x11;
		private const byte VK_MENU = 0x12;
		private const uint MAPVK_VSC_TO_VK_EX = 3;

		[DllImport("user32.dll")]
		private static extern int GetKeyboardLayoutList(int nBuff, IntPtr[]? lpList);

		[DllImport("user32.dll")]
		private static extern uint MapVirtualKeyEx(uint uCode, uint uMapType, IntPtr dwhkl);

		[DllImport("user32.dll", CharSet = CharSet.Unicode)]
		private static extern int ToUnicodeEx(
			uint wVirtKey,
			uint wScanCode,
			byte[] lpKeyState,
			[Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pwszBuff,
			int cchBuff,
			uint wFlags,
			IntPtr dwhkl
		);
	}
}
