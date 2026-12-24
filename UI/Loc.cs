using System.Globalization;

namespace Switcher.UI {
	public enum UiLanguage {
		English,
		Russian
	}

	public static class Loc {
		public static UiLanguage Current { get; private set; } = DetectSystem();

		public static UiLanguage DetectSystem() =>
			CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("ru", StringComparison.OrdinalIgnoreCase)
				? UiLanguage.Russian
				: UiLanguage.English;

		public static void Apply(string? setting) {
			Current = setting?.Trim().ToLowerInvariant() switch {
				"ru" => UiLanguage.Russian,
				"en" => UiLanguage.English,
				_ => DetectSystem()
			};
		}

		public static string T(string en, string ru) =>
			Current == UiLanguage.Russian ? ru : en;

		public static string FormatLayoutName(string layoutName) {
			if (string.IsNullOrWhiteSpace(layoutName))
				return "";

			string key = layoutName.Trim().ToLowerInvariant();
			return key switch {
				"english" => T("English", "Английский"),
				"russian" => T("Russian", "Русский"),
				"german" => T("German", "Немецкий"),
				"ukrainian" => T("Ukrainian", "Украинский"),
				"french" => T("French", "Французский"),
				"spanish" => T("Spanish", "Испанский"),
				"polish" => T("Polish", "Польский"),
				"italian" => T("Italian", "Итальянский"),
				"portuguese" => T("Portuguese", "Португальский"),
				"belarusian" => T("Belarusian", "Белорусский"),
				"kazakh" => T("Kazakh", "Казахский"),
				"turkish" => T("Turkish", "Турецкий"),
				"czech" => T("Czech", "Чешский"),
				"dutch" => T("Dutch", "Нидерландский"),
				"swedish" => T("Swedish", "Шведский"),
				_ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(layoutName.Trim())
			};
		}
	}
}
