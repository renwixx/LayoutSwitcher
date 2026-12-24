using Switcher.Services;

namespace Switcher.Tests.TestSupport {
	internal sealed class FakeSystemLayoutProvider : ISystemLayoutProvider {
		private readonly List<IntPtr> _hkls = [];
		private readonly Dictionary<IntPtr, (Dictionary<char, char> BaseToLayout, Dictionary<char, char> LayoutToBase, HashSet<char> ExtraChars)> _maps = [];
		private readonly Dictionary<IntPtr, string?> _variants = [];

		public Exception? EnumerateException { get; set; }

		public FakeSystemLayoutProvider AddLayout(
			IntPtr hkl,
			Dictionary<char, char> baseToLayout,
			string? variantName = null,
			IEnumerable<char>? extraChars = null
		) {
			_hkls.Add(hkl);
			var layoutToBase = new Dictionary<char, char>(baseToLayout.Count);
			foreach (var kvp in baseToLayout)
				layoutToBase.TryAdd(kvp.Value, kvp.Key);

			HashSet<char> extras = extraChars != null ? [.. extraChars] : [];
			_maps[hkl] = (baseToLayout, layoutToBase, extras);
			_variants[hkl] = variantName;
			return this;
		}

		public static Dictionary<char, char> CreateAsciiIdentityMap(params (char BaseChar, char TargetChar)[] overrides) {
			var map = new Dictionary<char, char>();
			for (char c = 'a'; c <= 'z'; c++)
				map[c] = c;
			for (char c = 'A'; c <= 'Z'; c++)
				map[c] = c;
			map[' '] = ' ';

			foreach (var (baseChar, targetChar) in overrides)
				map[baseChar] = targetChar;

			return map;
		}

		public IntPtr[] GetInstalledHkls() {
			if (EnumerateException != null)
				throw EnumerateException;
			return [.. _hkls];
		}

		public (Dictionary<char, char> BaseToLayout, Dictionary<char, char> LayoutToBase, HashSet<char> ExtraChars) ExtractHklCharacterMap(IntPtr hkl) =>
			_maps.TryGetValue(hkl, out var map) ? map : ([], [], []);

		public string? ResolveLayoutVariantName(IntPtr hkl, ushort langId) =>
			_variants.TryGetValue(hkl, out string? name) ? name : null;
	}
}
