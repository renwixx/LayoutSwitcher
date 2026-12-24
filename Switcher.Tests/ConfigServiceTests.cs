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
			Assert.Equal(150, actualConfig.WheelDelayMs);
			Assert.False(actualConfig.DistinguishLeftRightModifiers);
			Assert.Equal(["english", "russian"], actualConfig.LayoutLoop);
			Assert.Equal(AppConfig.DefaultExcludedProcesses, actualConfig.ExcludedProcesses);
		}

		[Theory]
		[InlineData("")]
		[InlineData("# Switcher config\n   \n# end\n")]
		public void Load_EmptyOrCommentOnlyYamlFile_ReturnsAllDefaultFieldsWithoutWarning(string yamlContent) {
			// Given
			using var temp = new TempDirectoryScope();
			string filePath = temp.WriteFile("config.yaml", yamlContent);

			// When
			AppConfig actualConfig = ConfigService.Load(out string? actualWarning, filePath);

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
			Assert.Equal(150, actualConfig.WheelDelayMs);
			Assert.False(actualConfig.DistinguishLeftRightModifiers);
			Assert.Equal(["english", "russian"], actualConfig.LayoutLoop);
			Assert.Equal(AppConfig.DefaultExcludedProcesses, actualConfig.ExcludedProcesses);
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
				WheelDelayMs = 220,
				DistinguishLeftRightModifiers = true,
				LayoutLoop = ["english", "ukrainian"],
				ExcludedProcesses = ["cmd", "wt"]
			};
			bool actualSaved = ConfigService.Save(configToSave, configPath);
			Assert.True(actualSaved);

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
			Assert.Equal(220, actualConfig.WheelDelayMs);
			Assert.True(actualConfig.DistinguishLeftRightModifiers);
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

		[Theory]
		[InlineData("hotkeyKeys: [[[ broken")]
		[InlineData("copyTimeoutMs: \"not_a_number\"")]
		public void Load_InvalidYamlContent_BacksUpExactContentAndReturnsDefaultsWithWarning(string invalidYaml) {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", invalidYaml);

			// When
			AppConfig actualConfig = ConfigService.Load(out string? actualWarning, configPath);

			// Then
			Assert.NotNull(actualWarning);
			Assert.False(File.Exists(configPath));
			string[] actualBackups = Directory.GetFiles(temp.RootPath, "config.yaml.corrupt.*.bak");
			Assert.Single(actualBackups);
			Assert.Equal(invalidYaml, File.ReadAllText(actualBackups[0]));
			Assert.Equal(["english", "russian"], actualConfig.LayoutLoop);
			Assert.Equal(600, actualConfig.CopyTimeoutMs);
		}

		[Fact]
		public void Load_UnreadableLockedConfigFile_ReturnsDefaultsAndWarning() {
			// Given: exclusive FileShare.None lock blocks File.ReadAllText
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", "copyTimeoutMs: 900");
			using var exclusiveLock = new FileStream(configPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

			// When
			AppConfig actualConfig = ConfigService.Load(out string? actualWarning, configPath);

			// Then
			Assert.NotNull(actualWarning);
			Assert.Equal(600, actualConfig.CopyTimeoutMs);
		}

		[Fact]
		public void Load_CorruptYamlLockedByOpenHandle_StillResetsToDefaultsWithWarning() {
			// Given: open handle without FileShare.Delete blocks File.Move in BackupCorruptFile
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", "hotkeyKeys: [[[ broken");
			using var lockStream = new FileStream(configPath, FileMode.Open, FileAccess.Read, FileShare.Read);

			// When
			AppConfig actualConfig = ConfigService.Load(out string? actualWarning, configPath);

			// Then
			Assert.NotNull(actualWarning);
			Assert.True(File.Exists(configPath));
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

		[Theory]
		[InlineData(-10, 0)]
		[InlineData(0, 0)]
		[InlineData(150, 150)]
		[InlineData(1000, 1000)]
		[InlineData(1001, 1000)]
		public void Load_WheelDelayBoundary_ClampsWithinAllowedRange(int configuredDelayMs, int expectedDelayMs) {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", $"wheelDelayMs: {configuredDelayMs}");

			// When
			AppConfig actualConfig = ConfigService.Load(configPath);

			// Then
			Assert.Equal(expectedDelayMs, actualConfig.WheelDelayMs);
		}

		[Theory]
		[InlineData("#06b6d4", "#06B6D4")]
		[InlineData("  06b6d4 ", "#06B6D4")]
		[InlineData("#FFF", null)]
		[InlineData("#ZZZZZZ", null)]
		[InlineData("", null)]
		[InlineData(null, null)]
		public void NormalizeHexColor_VariousInputs_ReturnsNormalizedHexOrNull(string? raw, string? expected) {
			// When
			string? actual = ConfigService.NormalizeHexColor(raw);

			// Then
			Assert.Equal(expected, actual);
		}

		[Theory]
		[InlineData(50, 70)]
		[InlineData(70, 70)]
		[InlineData(120, 120)]
		[InlineData(150, 150)]
		[InlineData(200, 150)]
		public void Load_WheelSizePercentBoundary_ClampsWithinAllowedRange(int rawSize, int expectedSize) {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", $"wheelSizePercent: {rawSize}");

			// When
			AppConfig actual = ConfigService.Load(configPath);

			// Then
			Assert.Equal(expectedSize, actual.WheelSizePercent);
		}

		[Fact]
		public void DetectPortableMode_MarkerFileOrPortableConfig_ReturnsExpectedMode() {
			// Given
			using var normalDir = new TempDirectoryScope();
			using var markerDir = new TempDirectoryScope();
			markerDir.WriteFile("portable", "");
			using var configDir = new TempDirectoryScope();
			configDir.WriteFile("config.yaml", "portableMode: true\n");

			// When / Then
			Assert.False(ConfigService.DetectPortableMode(normalDir.RootPath));
			Assert.True(ConfigService.DetectPortableMode(markerDir.RootPath));
			Assert.True(ConfigService.DetectPortableMode(configDir.RootPath));
		}

		[Theory]
		[InlineData("DARK", "RU", "dark", "ru")]
		[InlineData(" light ", " en ", "light", "en")]
		[InlineData("invalid", "fr", "system", "system")]
		[InlineData("", null, "system", "system")]
		public void Load_ThemeAndLanguageNormalization_ClampsToAllowedOptionsOrSystem(
			string rawTheme,
			string? rawLanguage,
			string expectedTheme,
			string expectedLanguage
		) {
			// Given
			using var temp = new TempDirectoryScope();
			string langLine = rawLanguage == null ? "language: null" : $"language: \"{rawLanguage}\"";
			string configPath = temp.WriteFile("config.yaml", $"theme: \"{rawTheme}\"\n{langLine}\n");

			// When
			AppConfig actualConfig = ConfigService.Load(configPath);

			// Then
			Assert.Equal(expectedTheme, actualConfig.Theme);
			Assert.Equal(expectedLanguage, actualConfig.Language);
		}

		[Theory]
		[InlineData("layoutLoop: null")]
		[InlineData("layoutLoop: []")]
		[InlineData("layoutLoop:\n  - german")]
		[InlineData("layoutLoop:\n  - german\n  - GERMAN\n  - \"   \"")]
		public void Load_InvalidOrTooShortLayoutLoop_ResetsToDefaultLoop(string yamlContent) {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", yamlContent);

			// When
			AppConfig actualConfig = ConfigService.Load(configPath);

			// Then
			Assert.Equal(["english", "russian"], actualConfig.LayoutLoop);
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
			Assert.Equal(["english", "ukrainian"], actualConfig.LayoutLoop);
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
			Assert.Equal(["cmd", "wt"], actualConfig.ExcludedProcesses);
		}

		[Fact]
		public void Load_BothAppDataAndLocalExist_PrefersAppDataConfig() {
			// Given
			using var temp = new TempDirectoryScope();
			string appDataPath = temp.WriteFile(Path.Combine("appdata", "config.yaml"), "copyTimeoutMs: 900");
			string localPath = temp.WriteFile(Path.Combine("local", "config.yaml"), "copyTimeoutMs: 300");

			// When
			AppConfig actualConfig = ConfigService.Load(out string? actualWarning, null, appDataPath, localPath);

			// Then
			Assert.Null(actualWarning);
			Assert.Equal(900, actualConfig.CopyTimeoutMs);
		}

		[Fact]
		public void Load_OnlyLocalConfigExists_MigratesToAppDataAndLoadsIt() {
			// Given
			using var temp = new TempDirectoryScope();
			string appDataPath = Path.Combine(temp.RootPath, "appdata", "Switcher", "config.yaml");
			string localPath = temp.WriteFile(Path.Combine("local", "config.yaml"), "copyTimeoutMs: 450");

			// When
			AppConfig actualConfig = ConfigService.Load(out string? actualWarning, null, appDataPath, localPath);

			// Then
			Assert.Null(actualWarning);
			Assert.True(File.Exists(appDataPath));
			Assert.Equal(450, actualConfig.CopyTimeoutMs);
		}

		[Fact]
		public void Load_MigrationCopyToAppDataFails_FallsBackToLocalConfig() {
			// Given
			using var temp = new TempDirectoryScope();
			// Existing directory at appDataPath makes File.Copy fail while File.Exists(appDataPath) is false.
			string blockingAppDataDir = temp.GetPath("appdata_dir");
			Directory.CreateDirectory(blockingAppDataDir);
			string localPath = temp.WriteFile(Path.Combine("local", "config.yaml"), "copyTimeoutMs: 520");

			// When
			AppConfig actualConfig = ConfigService.Load(out string? actualWarning, null, blockingAppDataDir, localPath);

			// Then
			Assert.Null(actualWarning);
			Assert.Equal(520, actualConfig.CopyTimeoutMs);
		}

		[Fact]
		public void Load_NeitherAppDataNorLocalExists_ReturnsDefaultConfig() {
			// Given
			using var temp = new TempDirectoryScope();
			string appDataPath = Path.Combine(temp.RootPath, "missing_appdata", "config.yaml");
			string localPath = Path.Combine(temp.RootPath, "missing_local", "config.yaml");

			// When
			AppConfig actualConfig = ConfigService.Load(out string? actualWarning, null, appDataPath, localPath);

			// Then
			Assert.Null(actualWarning);
			Assert.False(File.Exists(appDataPath));
			Assert.Equal(600, actualConfig.CopyTimeoutMs);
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
		public void Save_ExistingFile_OverwritesWithUpdatedContent() {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", "copyTimeoutMs: 300");
			var updatedConfig = new AppConfig { CopyTimeoutMs = 1200 };

			// When
			bool actualSaved = ConfigService.Save(updatedConfig, configPath);
			AppConfig actualReloaded = ConfigService.Load(configPath);

			// Then
			Assert.True(actualSaved);
			Assert.Equal(1200, actualReloaded.CopyTimeoutMs);
		}

		[Fact]
		public void Save_InvalidConfigValues_NormalizesInPlaceAndPersistsNormalizedValues() {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.GetPath("config.yaml");
			var config = new AppConfig {
				CopyTimeoutMs = 99999,
				PasteRestoreDelayMs = 10,
				LayoutLoop = ["onlyone"],
				ExcludedProcesses = ["CMD.EXE", "cmd"]
			};

			// When
			bool actualSaved = ConfigService.Save(config, configPath);
			AppConfig actualReloaded = ConfigService.Load(configPath);

			// Then: both in-memory config and persisted file contain normalized values
			Assert.True(actualSaved);
			Assert.Equal(5000, config.CopyTimeoutMs);
			Assert.Equal(50, config.PasteRestoreDelayMs);
			Assert.Equal(["english", "russian"], config.LayoutLoop);
			Assert.Equal(["cmd"], config.ExcludedProcesses);
			Assert.Equal(5000, actualReloaded.CopyTimeoutMs);
			Assert.Equal(50, actualReloaded.PasteRestoreDelayMs);
			Assert.Equal(["english", "russian"], actualReloaded.LayoutLoop);
			Assert.Equal(["cmd"], actualReloaded.ExcludedProcesses);
		}

		[Fact]
		public void Save_NullFilePath_WritesToDefaultAppDataPath() {
			// Given
			using var temp = new TempDirectoryScope();
			string fakeAppDataPath = temp.GetPath(Path.Combine("appdata", "Switcher", "config.yaml"));
			var config = new AppConfig { CopyTimeoutMs = 850 };

			// When
			bool actualSaved = ConfigService.Save(config, null, temp.RootPath, fakeAppDataPath);
			AppConfig actualReloaded = ConfigService.Load(fakeAppDataPath);

			// Then
			Assert.True(actualSaved);
			Assert.True(File.Exists(fakeAppDataPath));
			Assert.Equal(850, actualReloaded.CopyTimeoutMs);
		}

		[Fact]
		public void Save_OverwriteFailsOnLockedTarget_ReturnsFalseCleansUpTempAndPreservesOriginalFile() {
			// Given: existing config locked with FileShare.None prevents atomic File.Move overwrite
			using var temp = new TempDirectoryScope();
			const string originalYaml = "copyTimeoutMs: 333";
			string configPath = temp.WriteFile("config.yaml", originalYaml);
			bool actualSaved;

			using (var exclusiveLock = new FileStream(configPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
				// When
				actualSaved = ConfigService.Save(new AppConfig { CopyTimeoutMs = 999 }, configPath);
			}

			// Then
			Assert.False(actualSaved);
			Assert.False(File.Exists(configPath + ".tmp"));
			Assert.Equal(originalYaml, File.ReadAllText(configPath));
		}

		[Fact]
		public void Save_RelativeFileNameWithTempBaseDirectory_SavesInsideTempAndRemovesTempFile() {
			// Given: purely relative filename resolved against TempDirectoryScope works regardless of drive layout
			using var temp = new TempDirectoryScope();
			const string relativeFileName = "rel_config.yaml";
			string expectedAbsolutePath = temp.GetPath(relativeFileName);
			var config = new AppConfig { CopyTimeoutMs = 700 };

			// When
			bool actualSaved = ConfigService.Save(config, relativeFileName, temp.RootPath);

			// Then
			Assert.False(Path.IsPathRooted(relativeFileName));
			Assert.True(actualSaved);
			Assert.True(File.Exists(expectedAbsolutePath));
			Assert.False(File.Exists(expectedAbsolutePath + ".tmp"));
		}

		[Fact]
		public void Save_TargetPathIsExistingDirectory_ReturnsFalseAndCleansUpTempFile() {
			// Given
			using var temp = new TempDirectoryScope();
			string nestedDir = temp.GetPath("occupied_dir");
			Directory.CreateDirectory(nestedDir);
			var config = new AppConfig();

			// When
			bool actualSaved = ConfigService.Save(config, nestedDir);

			// Then
			Assert.False(actualSaved);
			Assert.False(File.Exists(nestedDir + ".tmp"));
		}

		[Fact]
		public void Load_InvalidDuplicateAndExcessHotkeyKeys_FiltersDeduplicatesAndCapsToFive() {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", """
				hotkeyKeys:
				  - 0
				  - -5
				  - 162
				  - 162
				  - 65
				  - 66
				  - 67
				  - 68
				  - 69
				  - 999
				""");

			// When
			AppConfig actualConfig = ConfigService.Load(configPath);

			// Then
			Assert.Equal([17, 65, 66, 67, 68], actualConfig.HotkeyKeys);
		}

		[Fact]
		public void Load_LeftAndRightSameModifierWithDefaultMode_CollapsesAndClearsInvalidSingleModifier() {
			// Given: LCtrl (162) + RCtrl (163) with default distinguishLeftRightModifiers=false
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", """
				hotkeyKeys:
				  - 162
				  - 163
				""");

			// When
			AppConfig actualConfig = ConfigService.Load(configPath);

			// Then
			Assert.Null(actualConfig.HotkeyKeys);
		}

		[Fact]
		public void Load_LeftAndRightModifiersWithDistinguishEnabled_PreservesSidesAndAllowsOppositeSideNavKey() {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", """
				distinguishLeftRightModifiers: true
				hotkeyKeys:
				  - 162
				  - 81
				navigationKey: 163
				""");

			// When
			AppConfig actualConfig = ConfigService.Load(configPath);

			// Then
			Assert.True(actualConfig.DistinguishLeftRightModifiers);
			Assert.Equal([162, 81], actualConfig.HotkeyKeys);
			Assert.Equal(163, actualConfig.NavigationKey);
		}

		[Fact]
		public void Load_AllInvalidHotkeyKeys_NormalizesToNull() {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", """
				hotkeyKeys:
				  - 0
				  - -1
				  - 255
				""");

			// When
			AppConfig actualConfig = ConfigService.Load(configPath);

			// Then
			Assert.Null(actualConfig.HotkeyKeys);
		}

		[Theory]
		[InlineData(0)]
		[InlineData(-10)]
		[InlineData(255)]
		[InlineData(163)] // RCtrl overlaps LCtrl (162) in hotkeyKeys
		public void Load_InvalidOrOverlappingNavigationKey_ClearsNavigationKey(int navKey) {
			// Given
			using var temp = new TempDirectoryScope();
			string configPath = temp.WriteFile("config.yaml", $"""
				hotkeyKeys:
				  - 162
				  - 81
				navigationKey: {navKey}
				""");

			// When
			AppConfig actualConfig = ConfigService.Load(configPath);

			// Then
			Assert.Null(actualConfig.NavigationKey);
		}

		[Theory]
		[InlineData("PowerShell.EXE", "powershell")]
		[InlineData("  wt.exe  ", "wt")]
		[InlineData("Code", "code")]
		[InlineData("my.app.exe", "my.app")]
		[InlineData("cmd.exe.exe", "cmd.exe")]
		[InlineData(".exe", "")]
		[InlineData("", "")]
		[InlineData("   ", "")]
		public void NormalizeProcessName_RawProcessInput_ReturnsLowercaseNameWithoutTrailingExe(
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
