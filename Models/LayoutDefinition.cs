namespace Switcher.Models {
	public class LayoutDefinition {
		public string Name { get; set; } = "";
		public string DisplayCode { get; set; } = "";
		public string Parent { get; set; } = "";
		public bool IsBase { get; set; }
		public List<int> LangIds { get; set; } = [];
		public string BaseChars { get; set; } = "";
		public string TargetChars { get; set; } = "";
		public Dictionary<string, string>? KeyOverrides { get; set; }
	}

	public class LayoutContainer {
		public List<LayoutDefinition> Layouts { get; set; } = [];
	}
}
