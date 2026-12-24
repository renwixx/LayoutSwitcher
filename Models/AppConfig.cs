namespace Switcher.Models {
	public class AppConfig {
		public static readonly string[] DefaultExcludedProcesses = [
			"cmd",
			"powershell",
			"pwsh",
			"windowsterminal",
			"wt",
			"conhost",
			"mintty",
			"bash",
			"wsl"
		];

		public List<int>? HotkeyKeys { get; set; }
		public int? NavigationKey { get; set; }
		public bool ChangeLanguageToTarget { get; set; } = true;
		public bool StartWithWindows { get; set; } = false;
		public bool OpenMenuAtCaret { get; set; } = false;
		public bool DistinguishLeftRightModifiers { get; set; } = false;
		public bool UseDynamicSystemLayouts { get; set; } = true;
		public int CopyTimeoutMs { get; set; } = 600;
		public int PasteRestoreDelayMs { get; set; } = 200;
		public int WheelDelayMs { get; set; } = 150;
		public string Theme { get; set; } = "system";
		public string Language { get; set; } = "system";
		public List<string> LayoutLoop { get; set; } = ["english", "russian"];
		public List<string>? ExcludedProcesses { get; set; } = [.. DefaultExcludedProcesses];
	}
}
