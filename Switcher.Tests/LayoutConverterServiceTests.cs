using Switcher.Models;
using Switcher.Services;
using Switcher.Tests.TestSupport;
using System.IO;
using Xunit;

namespace Switcher.Tests {
	public class LayoutConverterServiceTests {
		private static LayoutConverterService CreateStaticConverter() =>
			new(LayoutConverterService.GetFallbackDefinitions());

		private static LayoutDefinition CreateBaseEnglishLayout() =>
			new() { Name = "english", DisplayCode = "EN", IsBase = true, LangIds = [0x0409] };

		[Fact]
		public void ConvertToTarget_EmptyInput_ReturnsEmptyAndZeroTargetIds() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget("", "russian", out ushort actualLangId, out IntPtr actualHkl);

			// Then
			Assert.Equal("", actualText);
			Assert.Equal((ushort)0, actualLangId);
			Assert.Equal(IntPtr.Zero, actualHkl);
		}

		[Fact]
		public void ConvertToTarget_EmptyTargetLayoutName_ReturnsInputUnchanged() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget("ghbdtn", "", out ushort actualLangId);

			// Then
			Assert.Equal("ghbdtn", actualText);
			Assert.Equal((ushort)0, actualLangId);
		}

		[Fact]
		public void ConvertToTarget_UnknownTargetLayoutName_ReturnsInputUnchanged() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget("ghbdtn", "klingon", out ushort actualLangId);

			// Then
			Assert.Equal("ghbdtn", actualText);
			Assert.Equal((ushort)0, actualLangId);
		}

		[Fact]
		public void ConvertToTarget_OnlySingleCompiledLayout_ReturnsInputUnchanged() {
			// Given
			var converter = new LayoutConverterService([CreateBaseEnglishLayout()]);

			// When
			string actualText = converter.ConvertToTarget("ghbdtn", "english", out ushort actualLangId);

			// Then
			Assert.Equal("ghbdtn", actualText);
			Assert.Equal((ushort)0, actualLangId);
		}

		[Fact]
		public void ConvertToTarget_InputAlreadyInTargetLayout_ReturnsInputUnchanged() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget("привет", "russian", out _, ["english", "russian"]);

			// Then
			Assert.Equal("привет", actualText);
		}

		[Theory]
		[InlineData("ghbdtn", "привет")]
		[InlineData(",fyfy", "банан")]
		[InlineData("b.km", "июль")]
		[InlineData(";bpym", "жизнь")]
		[InlineData("[jhjij", "хорошо")]
		[InlineData("ghbdtn&", "привет?")]
		public void ConvertToTarget_EnglishTextToRussian_ConvertsToRussian(string input, string expectedText) {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget(input, "russian", out ushort actualLangId, ["english", "russian"]);

			// Then
			Assert.Equal(expectedText, actualText);
			Assert.Equal((ushort)0x0419, actualLangId);
		}

		[Theory]
		[InlineData("привет", "ghbdtn")]
		[InlineData("руддщ", "hello")]
		public void ConvertToTarget_RussianTextToEnglish_ConvertsToEnglish(string input, string expectedText) {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget(input, "english", out ushort actualLangId, ["english", "russian"]);

			// Then
			Assert.Equal(expectedText, actualText);
			Assert.Equal((ushort)0x0409, actualLangId);
		}

		[Fact]
		public void ConvertToTarget_EnglishPipeToRussian_ConvertsPipeToSlash() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget("a|b", "russian", out _, ["english", "russian"], "english");

			// Then
			Assert.Equal("ф/и", actualText);
		}

		[Fact]
		public void ConvertToTarget_RussianSlashToEnglish_ConvertsSlashToPipe() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget("ф/и", "english", out _, ["english", "russian"], "russian");

			// Then
			Assert.Equal("a|b", actualText);
		}

		[Fact]
		public void ConvertToTarget_EnglishToGerman_ConvertsSwappedAndUmlautKeys() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget("yYzZ[;'\\/", "german", out ushort actualLangId, ["english", "german"], "english");

			// Then
			Assert.Equal("zZyYüöä#-", actualText);
			Assert.Equal((ushort)0x0407, actualLangId);
		}

		[Fact]
		public void ConvertToTarget_GermanToEnglish_RestoresOriginalEnglishKeys() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget("zZyYüöä#-", "english", out ushort actualLangId, ["english", "german"], "german");

			// Then
			Assert.Equal("yYzZ[;'\\/", actualText);
			Assert.Equal((ushort)0x0409, actualLangId);
		}

		[Fact]
		public void ConvertToTarget_EnglishToUkrainian_ConvertsInheritedAndSpecialKeys() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget("s]'`~\\|", "ukrainian", out ushort actualLangId, ["english", "ukrainian"], "english");

			// Then
			Assert.Equal("іїє'₴ґҐ", actualText);
			Assert.Equal((ushort)0x0422, actualLangId);
		}

		[Fact]
		public void ConvertToTarget_UkrainianToEnglish_RestoresOriginalEnglishKeys() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget("іїє'₴ґҐ", "english", out ushort actualLangId, ["english", "ukrainian"], "ukrainian");

			// Then
			Assert.Equal("s]'`~\\|", actualText);
			Assert.Equal((ushort)0x0409, actualLangId);
		}

		[Fact]
		public void ConvertToTarget_RussianToUkrainian_ConvertsUkrainianSpecificKeys() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget("ыъэёЫЪЭЁ\\/", "ukrainian", out _, ["russian", "ukrainian"], "russian");

			// Then
			Assert.Equal("іїє'ІЇЄ₴ґҐ", actualText);
		}

		[Fact]
		public void ConvertToTarget_UkrainianToRussian_RestoresRussianSpecificKeys() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget("іїє'ІЇЄ₴ґҐ", "russian", out _, ["russian", "ukrainian"], "ukrainian");

			// Then
			Assert.Equal("ыъэёЫЪЭЁ\\/", actualText);
		}

		[Fact]
		public void ConvertToTarget_MixedEnglishAndRussianTargetingRussian_ConvertsOnlyEnglishWord() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget(
				"ghbdtn мир как дела",
				"russian",
				out _,
				["english", "russian"],
				"russian"
			);

			// Then
			Assert.Equal("привет мир как дела", actualText);
		}

		[Fact]
		public void ConvertToTarget_RussianWordWithCommaAndEnglishWordTargetingRussian_PreservesRussianComma() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget(
				"привет, ghbdtn",
				"russian",
				out _,
				["english", "russian"],
				"english"
			);

			// Then
			Assert.Equal("привет, привет", actualText);
		}

		[Fact]
		public void ConvertToTarget_MixedRussianAndEnglishTargetingEnglish_ConvertsOnlyRussianWord() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget(
				"руддщ world how are you",
				"english",
				out _,
				["english", "russian"],
				"english"
			);

			// Then
			Assert.Equal("hello world how are you", actualText);
		}

		[Fact]
		public void ConvertToTarget_WhitespaceEmojiAndDigits_PreservesNonLayoutCharacters() {
			// Given
			var converter = CreateStaticConverter();
			const string input = "ghbdtn  \t\r\n  vbh 🙂 123";

			// When
			string actualText = converter.ConvertToTarget(input, "russian", out _, ["english", "russian"], "english");

			// Then
			Assert.Equal("привет  \t\r\n  мир 🙂 123", actualText);
		}

		[Fact]
		public void ConvertToTarget_TiedLatinWordWithUnknownWindowLayout_PrefersBaseLayoutOverLoopOrder() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget(
				"zpsr",
				"russian",
				out _,
				["german", "english", "russian"],
				currentLayoutName: null
			);

			// Then
			Assert.Equal("язык", actualText);
		}

		[Fact]
		public void ConvertToTarget_TiedLatinWordWithGermanWindowLayout_PrefersCurrentWindowLayout() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget(
				"zpsr",
				"russian",
				out _,
				["english", "german", "russian"],
				currentLayoutName: "german"
			);

			// Then
			Assert.Equal("нзык", actualText);
		}

		[Fact]
		public void ConvertToTarget_TiedLatinWordWithGermanContextWord_PrefersWholeTextDominantLayout() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget(
				"über zpsr",
				"russian",
				out _,
				["english", "german", "russian"],
				currentLayoutName: null
			);

			// Then
			Assert.Equal("хиук нзык", actualText);
		}

		[Fact]
		public void ConvertToTarget_TiedPunctuationWhenTargetMatchesCurrentLayout_LeavesPunctuationUnchanged() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget(
				"ghbdtn .",
				"russian",
				out _,
				["english", "russian"],
				currentLayoutName: "russian"
			);

			// Then
			Assert.Equal("привет .", actualText);
		}

		[Fact]
		public void ConvertToTarget_TiedLatinWordWhenCurrentDiffersFromTarget_ConvertsToTarget() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget(
				"ywei",
				"german",
				out _,
				["english", "german"],
				currentLayoutName: "english"
			);

			// Then
			Assert.Equal("zwei", actualText);
		}

		[Fact]
		public void ConvertToTarget_UkrainianOutsideLoopWithUkrainianWindowLayout_ConvertsAllCharacters() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget(
				"огіе еуіештп іщьу ірше акак",
				"english",
				out _,
				["english", "russian", "german"],
				currentLayoutName: "ukrainian"
			);

			// Then
			Assert.Equal("just testing some shit frfr", actualText);
		}

		[Fact]
		public void ConvertToTarget_UkrainianOutsideLoopWithEnglishWindowLayout_ExpandsCandidatesOnUnrecognizedLetter() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget(
				"огіе еуіештп іщьу ірше акак",
				"english",
				out _,
				["english", "russian", "german"],
				currentLayoutName: "english"
			);

			// Then
			Assert.Equal("just testing some shit frfr", actualText);
		}

		[Fact]
		public void ConvertToTarget_ActiveLayoutsWithFewerThanTwoValidEntries_FallsBackToAllCompiledLayouts() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget("ghbdtn", "russian", out _, ["unknown"]);

			// Then
			Assert.Equal("привет", actualText);
		}

		[Fact]
		public void GetLayoutNameByLangId_ExactLangIdMatch_ReturnsLayoutName() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string? actualName = converter.GetLayoutNameByLangId(0x0419);

			// Then
			Assert.Equal("russian", actualName);
		}

		[Fact]
		public void GetLayoutNameByLangId_DifferentSublanguageWithSamePrimaryId_ReturnsMatchingLayout() {
			// Given
			var converter = CreateStaticConverter();
			const ushort ukEnglishLangId = 0x0809;

			// When
			string? actualName = converter.GetLayoutNameByLangId(ukEnglishLangId);

			// Then
			Assert.Equal("english", actualName);
		}

		[Fact]
		public void GetLayoutNameByLangId_UnknownLangId_ReturnsNull() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string? actualName = converter.GetLayoutNameByLangId(0x0411);

			// Then
			Assert.Null(actualName);
		}

		[Fact]
		public void GetLayoutNameByHkl_ZeroHandle_ReturnsNull() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string? actualName = converter.GetLayoutNameByHkl(IntPtr.Zero);

			// Then
			Assert.Null(actualName);
		}

		[Fact]
		public void GetLayoutNameByHkl_HandleWithKnownLangIdInLowWord_ReturnsLayoutName() {
			// Given
			var converter = CreateStaticConverter();
			var russianHkl = new IntPtr(0x04190419);

			// When
			string? actualName = converter.GetLayoutNameByHkl(russianHkl);

			// Then
			Assert.Equal("russian", actualName);
		}

		[Theory]
		[InlineData("english", "EN")]
		[InlineData("russian", "RU")]
		[InlineData("german", "DE")]
		[InlineData("ukrainian", "UA")]
		public void GetDisplayCode_ConfiguredLayout_ReturnsConfiguredCode(string layoutName, string expectedCode) {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualCode = converter.GetDisplayCode(layoutName);

			// Then
			Assert.Equal(expectedCode, actualCode);
		}

		[Fact]
		public void GetDisplayCode_LayoutWithoutConfiguredCode_ReturnsFirstTwoLettersUppercase() {
			// Given
			var converter = new LayoutConverterService([
				CreateBaseEnglishLayout(),
				new() { Name = "french", BaseChars = "a", TargetChars = "q" }
			]);

			// When
			string actualCode = converter.GetDisplayCode("french");

			// Then
			Assert.Equal("FR", actualCode);
		}

		[Fact]
		public void GetDisplayCode_UnknownSingleCharLayoutName_ReturnsSingleCharUppercase() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualCode = converter.GetDisplayCode("x");

			// Then
			Assert.Equal("X", actualCode);
		}

		[Fact]
		public void GetDisplayCode_WhitespaceLayoutName_ReturnsPlaceholder() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualCode = converter.GetDisplayCode("   ");

			// Then
			Assert.Equal("??", actualCode);
		}

		[Fact]
		public void SanitizeLayoutLoop_UnknownAndDuplicateEntries_RemovesInvalidAndDeduplicates() {
			// Given
			var converter = CreateStaticConverter();

			// When
			List<string> actualLoop = converter.SanitizeLayoutLoop(["nonexistent", "russian", "RUSSIAN", "german"]);

			// Then
			string[] expectedLoop = ["russian", "german"];
			Assert.Equal(expectedLoop, actualLoop);
		}

		[Fact]
		public void SanitizeLayoutLoop_OnlyOneValidEntry_PadsToTwoFromAvailableLayouts() {
			// Given
			var converter = CreateStaticConverter();

			// When
			List<string> actualLoop = converter.SanitizeLayoutLoop(["nonexistent", "russian"]);

			// Then
			string[] expectedLoop = ["russian", "english"];
			Assert.Equal(expectedLoop, actualLoop);
		}

		[Fact]
		public void SanitizeLayoutLoop_NullLoop_ReturnsTwoDistinctAvailableLayouts() {
			// Given
			var converter = CreateStaticConverter();

			// When
			List<string> actualLoop = converter.SanitizeLayoutLoop(null);

			// Then
			Assert.Equal(2, actualLoop.Count);
			Assert.Equal(2, actualLoop.Distinct(StringComparer.OrdinalIgnoreCase).Count());
			Assert.All(actualLoop, name => Assert.Contains(name, converter.AvailableLayouts));
		}

		[Fact]
		public void Compile_EmptyLayoutName_SkipsEntryAndRecordsWarning() {
			// Given
			var definitions = new List<LayoutDefinition> {
				new() { Name = "   ", IsBase = true },
				CreateBaseEnglishLayout()
			};

			// When
			var converter = new LayoutConverterService(definitions);

			// Then
			Assert.Equal(["english"], converter.AvailableLayouts);
			Assert.Single(converter.LoadWarnings);
		}

		[Fact]
		public void Compile_DuplicateLayoutName_SkipsDuplicateAndRecordsWarning() {
			// Given
			var definitions = new List<LayoutDefinition> {
				CreateBaseEnglishLayout(),
				new() { Name = "ENGLISH", DisplayCode = "E2" }
			};

			// When
			var converter = new LayoutConverterService(definitions);

			// Then
			Assert.Equal(["english"], converter.AvailableLayouts);
			Assert.Equal("EN", converter.GetDisplayCode("english"));
			Assert.Single(converter.LoadWarnings);
		}

		[Fact]
		public void Compile_MultipleBaseLayouts_KeepsFirstBaseAndRecordsWarning() {
			// Given
			var definitions = new List<LayoutDefinition> {
				CreateBaseEnglishLayout(),
				new() { Name = "custom", IsBase = true, BaseChars = "a", TargetChars = "b" }
			};

			// When
			var converter = new LayoutConverterService(definitions);

			// Then
			Assert.Equal("english", converter.BaseLayoutName);
			Assert.Contains("custom", converter.AvailableLayouts);
			Assert.Single(converter.LoadWarnings);
		}

		[Fact]
		public void Compile_MismatchedBaseAndTargetCharLengths_TruncatesToShorterLengthAndRecordsWarning() {
			// Given
			var definitions = new List<LayoutDefinition> {
				CreateBaseEnglishLayout(),
				new() { Name = "short", BaseChars = "abc", TargetChars = "xy" }
			};

			// When
			var converter = new LayoutConverterService(definitions);
			string actualConverted = converter.ConvertToTarget("abc", "short", out _, ["english", "short"], "english");

			// Then
			Assert.Equal("xyc", actualConverted);
			Assert.Single(converter.LoadWarnings);
		}

		[Fact]
		public void Compile_UnresolvedParentLayout_SkipsOrphanAndRecordsWarning() {
			// Given
			var definitions = new List<LayoutDefinition> {
				CreateBaseEnglishLayout(),
				new() { Name = "orphan", Parent = "missingParent", BaseChars = "a", TargetChars = "b" }
			};

			// When
			var converter = new LayoutConverterService(definitions);

			// Then
			Assert.DoesNotContain("orphan", converter.AvailableLayouts);
			Assert.Single(converter.LoadWarnings);
		}

		[Fact]
		public void Compile_CyclicParentLayouts_SkipsCycleAndRecordsWarning() {
			// Given
			var definitions = new List<LayoutDefinition> {
				CreateBaseEnglishLayout(),
				new() { Name = "cycleA", Parent = "cycleB", BaseChars = "a", TargetChars = "b" },
				new() { Name = "cycleB", Parent = "cycleA", BaseChars = "b", TargetChars = "a" }
			};

			// When
			var converter = new LayoutConverterService(definitions);

			// Then
			Assert.DoesNotContain("cycleA", converter.AvailableLayouts);
			Assert.DoesNotContain("cycleB", converter.AvailableLayouts);
			Assert.Single(converter.LoadWarnings);
		}

		[Fact]
		public void Constructor_YamlWithEmptyLayoutsList_FallsBackToDefaultsWithWarning() {
			// Given
			using var temp = new TempDirectoryScope();
			string yamlPath = temp.WriteFile("layouts.yaml", "layouts: []");

			// When
			var converter = new LayoutConverterService(loadSystemLayouts: false, layoutsPath: yamlPath);

			// Then
			Assert.Single(converter.LoadWarnings);
			Assert.Contains("english", converter.AvailableLayouts);
			Assert.Contains("russian", converter.AvailableLayouts);
		}

		[Fact]
		public void Constructor_CorruptYamlFile_FallsBackToDefaultsWithWarning() {
			// Given
			using var temp = new TempDirectoryScope();
			string yamlPath = temp.WriteFile("layouts.yaml", "layouts: [[[ invalid yaml");

			// When
			var converter = new LayoutConverterService(loadSystemLayouts: false, layoutsPath: yamlPath);

			// Then
			Assert.Single(converter.LoadWarnings);
			Assert.Contains("english", converter.AvailableLayouts);
			Assert.Contains("russian", converter.AvailableLayouts);
		}

		[Fact]
		public void Constructor_ShippedLayoutsYaml_LoadsAllDefaultLayoutsWithoutWarnings() {
			// Given
			string yamlPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "layouts.yaml");

			// When
			var converter = new LayoutConverterService(loadSystemLayouts: false, layoutsPath: yamlPath);

			// Then
			Assert.Empty(converter.LoadWarnings);
			HashSet<string> expectedLayouts = ["english", "russian", "german", "ukrainian"];
			Assert.Equal(expectedLayouts, converter.AvailableLayouts.ToHashSet());
		}

		[Fact]
		public void Constructor_LoadSystemLayoutsEnabled_LoadsAtLeastTwoLayouts() {
			// When
			var converter = new LayoutConverterService(loadSystemLayouts: true);

			// Then
			int actualCount = converter.AvailableLayouts.Count();
			Assert.True(actualCount >= 2);
		}
	}
}
