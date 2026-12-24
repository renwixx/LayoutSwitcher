using Switcher.Models;
using Switcher.Services;
using Switcher.Tests.TestSupport;
using System.IO;
using Xunit;

namespace Switcher.Tests {
	public class ConfigServiceTests {
		[Fact]
		public void Load_NonExistentFile_ReturnsDefaultConfigWithoutWarning() {
			// Given
			using var temp = new TempDirectoryScope();
			string missingPath = temp.GetPath("missing-config.yaml");

			// When
			AppConfig actualConfig = ConfigService.Load(out string? actualWarning, missingPath);

			// Then
			Assert.Null(actualWarning);
			Assert.Null(actualConfig.HotkeyKeys);
			Assert.Null(actualConfig.NavigationKey);
			Assert.True(actualConfig.ChangeLanguageToTarget);
			Assert.False(actualConfig.StartWithWindows);
			Assert.False(actualConfig.OpenMenuAtCaret);
			Assert.True(actualConfig.UseDynamicSystemLayouts);
			Assert.Equal(600, actualConfig.CopyTimeoutMs);
			Assert.Equal(200, actualConfig.PasteRestoreDelayMs);
			Assert.Equal(["english", "russian"], actualConfig.LayoutLoop);
		}

		[Fact]
		public void Load_EmptyYamlFile_ReturnsDefaultConfigWithoutWarning() {
			// Given
			using var temp = new TempDirectoryScope();
			string emptyPath = temp.WriteFile("config.yaml", "");

			// When
			AppConfig actualConfig = ConfigService.Load(out string? actualWarning, emptyPath);

			// Then
			Assert.Null(actualWarning);
			Assert.Equal(["english", "russian"], actualConfig.LayoutLoop);
			Assert.Equal(600, actualConfig.CopyTimeoutMs);
			Assert.Equal(200, actualConfig.PasteRestoreDelayMs);
		}

		[Fact]
		public void Load_ValidSavedConfig_RestoresSubmittedSettings() {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.GetPath("config.yaml");
			var configToSave = new AppConfig {
				HotkeyKeys = [0x12, 0x51],
				NavigationKey = 0x09,
				ChangeLanguageToTarget = false,
				StartWithWindows = true,
				OpenMenuAtCaret = true,
				UseDynamicSystemLayouts = false,
				CopyTimeoutMs = 800,
				PasteRestoreDelayMs = 350,
				LayoutLoop = ["english", "ukrainian"],
				ExcludedProcesses = ["cmd", "wt"]
			};
			ConfigService.Save(configToSave, configPath);

			// When
			AppConfig actualConfig = ConfigService.Load(out string? actualWarning, configPath);

			// Then
			Assert.Null(actualWarning);
			Assert.Equal([0x12, 0x51], actualConfig.HotkeyKeys);
			Assert.Equal(0x09, actualConfig.NavigationKey);
			Assert.False(actualConfig.ChangeLanguageToTarget);
			Assert.True(actualConfig.StartWithWindows);
			Assert.True(actualConfig.OpenMenuAtCaret);
			Assert.False(actualConfig.UseDynamicSystemLayouts);
			Assert.Equal(800, actualConfig.CopyTimeoutMs);
			Assert.Equal(350, actualConfig.PasteRestoreDelayMs);
			Assert.Equal(["english", "ukrainian"], actualConfig.LayoutLoop);
			Assert.Equal(["cmd", "wt"], actualConfig.ExcludedProcesses);
		}

		[Fact]
		public void Load_UnknownYamlProperties_IgnoresUnmatchedFields() {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", """
				unknownFutureSetting: true
				copyTimeoutMs: 750
				""");

			// When
			AppConfig actualConfig = ConfigService.Load(out string? actualWarning, configPath);

			// Then
			Assert.Null(actualWarning);
			Assert.Equal(750, actualConfig.CopyTimeoutMs);
		}

		[Fact]
		public void Load_CorruptYamlFile_BacksUpFileAndReturnsWarning() {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", "hotkeyKeys: [[[ broken");

			// When
			AppConfig actualConfig = ConfigService.Load(out string? actualWarning, configPath);

			// Then
			Assert.NotNull(actualWarning);
			Assert.False(File.Exists(configPath));
			string[] actualBackups = Directory.GetFiles(temp.RootPath, "config.yaml.corrupt.*.bak");
			Assert.Single(actualBackups);
			Assert.Equal(["english", "russian"], actualConfig.LayoutLoop);
		}

		[Theory]
		[InlineData(99, 100)]
		[InlineData(100, 100)]
		[InlineData(5000, 5000)]
		[InlineData(5001, 5000)]
		public void Load_CopyTimeoutBoundary_ClampsWithinAllowedRange(int configuredTimeoutMs, int expectedTimeoutMs) {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", $"copyTimeoutMs: {configuredTimeoutMs}");

			// When
			AppConfig actualConfig = ConfigService.Load(configPath);

			// Then
			Assert.Equal(expectedTimeoutMs, actualConfig.CopyTimeoutMs);
		}

		[Theory]
		[InlineData(49, 50)]
		[InlineData(50, 50)]
		[InlineData(3000, 3000)]
		[InlineData(3001, 3000)]
		public void Load_PasteRestoreDelayBoundary_ClampsWithinAllowedRange(int configuredDelayMs, int expectedDelayMs) {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", $"pasteRestoreDelayMs: {configuredDelayMs}");

			// When
			AppConfig actualConfig = ConfigService.Load(configPath);

			// Then
			Assert.Equal(expectedDelayMs, actualConfig.PasteRestoreDelayMs);
		}

		[Fact]
		public void Load_LayoutLoopWithSingleEntry_ResetsToDefaultLoop() {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", """
				layoutLoop:
				  - german
				""");

			// When
			AppConfig actualConfig = ConfigService.Load(configPath);

			// Then
			string[] expectedLoop = ["english", "russian"];
			Assert.Equal(expectedLoop, actualConfig.LayoutLoop);
		}

		[Fact]
		public void Load_LayoutLoopWithOnlyDuplicatesOfOneLanguage_ResetsToDefaultLoop() {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", """
				layoutLoop:
				  - german
				  - GERMAN
				  - "   "
				""");

			// When
			AppConfig actualConfig = ConfigService.Load(configPath);

			// Then
			string[] expectedLoop = ["english", "russian"];
			Assert.Equal(expectedLoop, actualConfig.LayoutLoop);
		}

		[Fact]
		public void Load_LayoutLoopWithDuplicatesAndWhitespace_TrimsAndDeduplicates() {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", """
				layoutLoop:
				  - " english "
				  - ""
				  - ukrainian
				  - ENGLISH
				""");

			// When
			AppConfig actualConfig = ConfigService.Load(configPath);

			// Then
			string[] expectedLoop = ["english", "ukrainian"];
			Assert.Equal(expectedLoop, actualConfig.LayoutLoop);
		}

		[Fact]
		public void Load_NullExcludedProcesses_UsesDefaultExcludedProcesses() {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", "excludedProcesses: null");

			// When
			AppConfig actualConfig = ConfigService.Load(configPath);

			// Then
			Assert.Equal(AppConfig.DefaultExcludedProcesses, actualConfig.ExcludedProcesses);
		}

		[Fact]
		public void Load_ExplicitEmptyExcludedProcesses_PreservesEmptyList() {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", "excludedProcesses: []");

			// When
			AppConfig actualConfig = ConfigService.Load(configPath);

			// Then
			Assert.NotNull(actualConfig.ExcludedProcesses);
			Assert.Empty(actualConfig.ExcludedProcesses);
		}

		[Fact]
		public void Load_ExcludedProcessesWithCasingAndExeSuffix_NormalizesAndDeduplicates() {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", """
				excludedProcesses:
				  - CMD.exe
				  - "  wt.EXE  "
				  - cmd
				  - "   "
				""");

			// When
			AppConfig actualConfig = ConfigService.Load(configPath);

			// Then
			string[] expectedProcesses = ["cmd", "wt"];
			Assert.Equal(expectedProcesses, actualConfig.ExcludedProcesses);
		}

		[Fact]
		public void Save_NestedNonExistentDirectory_CreatesDirectoryAndRemovesTempFile() {
			// Given
			using var temp = new TempDirectoryScope();
			string nestedPath = Path.Combine(temp.RootPath, "nested", "dir", "config.yaml");
			var config = new AppConfig { CopyTimeoutMs = 500 };

			// When
			bool actualSaved = ConfigService.Save(config, nestedPath);

			// Then
			Assert.True(actualSaved);
			Assert.True(File.Exists(nestedPath));
			Assert.False(File.Exists(nestedPath + ".tmp"));
		}

		[Fact]
		public void Save_TargetPathIsExistingDirectory_ReturnsFalse() {
			// Given
			using var temp = new TempDirectoryScope();
			var config = new AppConfig();

			// When
			bool actualSaved = ConfigService.Save(config, temp.RootPath);

			// Then
			Assert.False(actualSaved);
		}

		[Theory]
		[InlineData("PowerShell.EXE", "powershell")]
		[InlineData("  wt.exe  ", "wt")]
		[InlineData("Code", "code")]
		[InlineData("my.app.exe", "my.app")]
		public void NormalizeProcessName_RawProcessInput_ReturnsLowercaseNameWithoutExeSuffix(
			string rawName,
			string expectedName
		) {
			// When
			string actualName = ConfigService.NormalizeProcessName(rawName);

			// Then
			Assert.Equal(expectedName, actualName);
		}
	}
}
