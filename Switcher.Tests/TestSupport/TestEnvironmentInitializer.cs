using Switcher.Services;
using System.IO;
using System.Runtime.CompilerServices;

namespace Switcher.Tests.TestSupport {
	internal static class TestEnvironmentInitializer {
		private static string? _testLogRoot;

		[ModuleInitializer]
		internal static void Initialize() {
			_testLogRoot = Path.Combine(Path.GetTempPath(), $"switcher_test_logs_{Guid.NewGuid():N}");
			LogService.DefaultLogDirectoryOverride = _testLogRoot;

			AppDomain.CurrentDomain.ProcessExit += (_, _) => {
				try {
					if (_testLogRoot != null && Directory.Exists(_testLogRoot))
						Directory.Delete(_testLogRoot, recursive: true);
				} catch (Exception) {
				}
			};
		}
	}
}
