namespace Switcher.Models {
	public class AppConfig {
		public List<int>? HotkeyKeys { get; set; }
		public int? NavigationKey { get; set; }
		public bool ChangeLanguageToTarget { get; set; } = true;
		public List<string> LayoutLoop { get; set; } = ["english", "russian"];
	}
}
