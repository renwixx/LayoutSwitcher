using Switcher.Models;
using Switcher.Services;
using System.IO;
using Xunit;

namespace Switcher.Tests {
	public class ConfigServiceTests {
		[Fact]
		public void SaveAndLoadRoundTripsAndClampsValues() {
			string dir = Path.Combine(Path.GetTempPath(), $"switcher_cfg_{Guid.NewGuid():N}");
			string path = Path.Combine(dir, "config.yaml");

			try {
				var original = new AppConfig {
					HotkeyKeys = [0x12, 0x51],
					NavigationKey = 0x09,
					ChangeLanguageToTarget = false,
					OpenMenuAtCaret = true,
					CopyTimeoutMs = 99999,
					PasteRestoreDelayMs = 10,
					LayoutLoop = ["english", "ukrainian", "english"],
					ExcludedProcesses = ["CMD.exe", " wt ", "cmd"]
				};

				Assert.True(ConfigService.Save(original, path));

				var loaded = ConfigService.Load(out string? warning, path);
				Assert.Null(warning);
				Assert.Equal([0x12, 0x51], loaded.HotkeyKeys);
				Assert.Equal(0x09, loaded.NavigationKey);
				Assert.False(loaded.ChangeLanguageToTarget);
				Assert.True(loaded.OpenMenuAtCaret);
				Assert.Equal(5000, loaded.CopyTimeoutMs);
				Assert.Equal(50, loaded.PasteRestoreDelayMs);
				Assert.Equal(["english", "ukrainian"], loaded.LayoutLoop);
				Assert.Equal(["cmd", "wt"], loaded.ExcludedProcesses);
			} finally {
				if (Directory.Exists(dir))
					Directory.Delete(dir, recursive: true);
			}
		}

		[Fact]
		public void CorruptConfigIsBackedUpInsteadOfSilentlyOverwritten() {
			string dir = Path.Combine(Path.GetTempPath(), $"switcher_cfg_corrupt_{Guid.NewGuid():N}");
			string path = Path.Combine(dir, "config.yaml");

			try {
				Directory.CreateDirectory(dir);
				File.WriteAllText(path, "hotkeyKeys: [[[ broken");

				var loaded = ConfigService.Load(out string? warning, path);

				Assert.NotNull(warning);
				Assert.NotNull(loaded);
				Assert.False(File.Exists(path));
				var backups = Directory.GetFiles(dir, "config.yaml.corrupt.*.bak");
				Assert.Single(backups);
			} finally {
				if (Directory.Exists(dir))
					Directory.Delete(dir, recursive: true);
			}
		}

		[Theory]
		[InlineData("PowerShell.EXE", "powershell")]
		[InlineData("  wt.exe  ", "wt")]
		[InlineData("Code", "code")]
		public void NormalizeProcessNameStripsExtensionAndLowercases(string input, string expected) {
			Assert.Equal(expected, ConfigService.NormalizeProcessName(input));
		}
	}
}
