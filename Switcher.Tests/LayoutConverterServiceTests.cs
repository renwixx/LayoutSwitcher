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

		#region ConvertToTarget - Guards & Core Mapping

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

		[Theory]
		[InlineData("")]
		[InlineData("klingon")]
		public void ConvertToTarget_EmptyOrUnknownTargetLayoutName_ReturnsInputUnchanged(string targetLayoutName) {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget("ghbdtn", targetLayoutName, out ushort actualLangId);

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

		[Fact]
		public void ConvertToTarget_TargetWithoutLangIds_OutputsZeroTargetLangId() {
			// Given
			var converter = new LayoutConverterService([
				CreateBaseEnglishLayout(),
				new() { Name = "custom", BaseChars = "abc", TargetChars = "xyz" }
			]);

			// When
			string actualText = converter.ConvertToTarget("abc", "custom", out ushort actualLangId, ["english", "custom"], "english");

			// Then
			Assert.Equal("xyz", actualText);
			Assert.Equal((ushort)0, actualLangId);
		}

		[Fact]
		public void ConvertToTarget_CaseInsensitiveLayoutParameters_ConvertsCorrectly() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget(
				"ghbdtn",
				"RUSSIAN",
				out ushort actualLangId,
				["ENGLISH", "RUSSIAN"],
				"ENGLISH"
			);

			// Then
			Assert.Equal("привет", actualText);
			Assert.Equal((ushort)0x0419, actualLangId);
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

		[Theory]
		[InlineData("a|b", "english", "russian", "ф/и", (ushort)0x0419)]
		[InlineData("ф/и", "russian", "english", "a|b", (ushort)0x0409)]
		[InlineData("yYzZ[;'\\/", "english", "german", "zZyYüöä#-", (ushort)0x0407)]
		[InlineData("zZyYüöä#-", "german", "english", "yYzZ[;'\\/", (ushort)0x0409)]
		[InlineData("s]'`~\\|", "english", "ukrainian", "іїє'₴ґҐ", (ushort)0x0422)]
		[InlineData("іїє'₴ґҐ", "ukrainian", "english", "s]'`~\\|", (ushort)0x0409)]
		[InlineData("ыъэёЫЪЭЁ\\/", "russian", "ukrainian", "іїє'ІЇЄ₴ґҐ", (ushort)0x0422)]
		[InlineData("іїє'ІЇЄ₴ґҐ", "ukrainian", "russian", "ыъэёЫЪЭЁ\\/", (ushort)0x0419)]
		public void ConvertToTarget_BidirectionalSpecialKeys_ConvertsExpectedCharactersAndLangId(
			string input,
			string sourceLayout,
			string targetLayout,
			string expectedText,
			ushort expectedLangId
		) {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget(
				input,
				targetLayout,
				out ushort actualLangId,
				[sourceLayout, targetLayout],
				sourceLayout
			);

			// Then
			Assert.Equal(expectedText, actualText);
			Assert.Equal(expectedLangId, actualLangId);
		}

		#endregion

		#region ConvertToTarget - Per-Word Detection, Edge Cases & Tie-Breaking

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
		public void ConvertToTarget_OnlyUnrecognizedSymbols_ReturnsInputUnchanged() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget("🙂🔥", "russian", out _, ["english", "russian"]);

			// Then
			Assert.Equal("🙂🔥", actualText);
		}

		[Fact]
		public void ConvertToTarget_TokenExceeding100CharScoringSample_ConvertsEntireToken() {
			// Given
			var converter = CreateStaticConverter();
			string longInput = new string('a', 120);
			string expectedOutput = new string('ф', 120);

			// When
			string actualText = converter.ConvertToTarget(longInput, "russian", out _, ["english", "russian"], "english");

			// Then
			Assert.Equal(expectedOutput, actualText);
		}

		[Fact]
		public void ConvertToTarget_MultiWordTextExceeding200CharContextSample_ConvertsAllWords() {
			// Given
			var converter = CreateStaticConverter();
			string prefix = new string('a', 210);
			string input = $"{prefix} ghbdtn";
			string expected = $"{new string('ф', 210)} привет";

			// When
			string actualText = converter.ConvertToTarget(input, "russian", out _, ["english", "russian"], "english");

			// Then
			Assert.Equal(expected, actualText);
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
		public void ConvertToTarget_TiedNonTargetInstalledLayouts_PrefersLayoutInActiveLoop() {
			// Given: both Russian and Ukrainian installed as HKLs; 'ф' maps to 'a' in Russian and 'z' in Ukrainian
			var provider = new FakeSystemLayoutProvider()
				.AddLayout(new IntPtr(0x04090409), FakeSystemLayoutProvider.CreateAsciiIdentityMap())
				.AddLayout(new IntPtr(0x04190419), FakeSystemLayoutProvider.CreateAsciiIdentityMap(('a', 'ф')))
				.AddLayout(new IntPtr(0x04220422), FakeSystemLayoutProvider.CreateAsciiIdentityMap(('z', 'ф')));
			var converter = new LayoutConverterService(
				[
					CreateBaseEnglishLayout(),
					new() { Name = "russian", DisplayCode = "RU", LangIds = [0x0419] },
					new() { Name = "ukrainian", DisplayCode = "UA", LangIds = [0x0422] }
				],
				provider
			);

			// When: 'ф' scores equally on russian and ukrainian, only russian is in activeLayouts
			string actualText = converter.ConvertToTarget(
				"ф",
				"english",
				out _,
				activeLayouts: ["english", "russian"],
				currentLayoutName: null
			);

			// Then: activeLayouts tie-break picks russian ('a'), not ukrainian ('z')
			Assert.Equal("a", actualText);
		}

		[Fact]
		public void ConvertToTarget_WholeTextNonTargetDominantTie_FallsBackToBaseLayoutOnAmbiguousToken() {
			// Given: layoutA and layoutB have equal exclusive chars across input so DetectDominantNonTarget returns null
			var definitions = new List<LayoutDefinition> {
				CreateBaseEnglishLayout(),
				new() { Name = "german", DisplayCode = "DE", Parent = "english", LangIds = [0x0407], BaseChars = "yz[", TargetChars = "zyü" },
				new() { Name = "russian", DisplayCode = "RU", Parent = "english", LangIds = [0x0419], BaseChars = "yzp", TargetChars = "няз" }
			};
			var converter = new LayoutConverterService(definitions);

			// When: "z" is tied between english and german (neither strictly wins whole-text because no unique chars)
			string actualText = converter.ConvertToTarget(
				"z",
				"russian",
				out _,
				["german", "english", "russian"],
				currentLayoutName: null
			);

			// Then: base layout (english) breaks tie -> 'z' -> 'я' (whereas german would map 'z' -> 'y' -> 'н')
			Assert.Equal("я", actualText);
		}

		[Fact]
		public void ConvertToTarget_BaseCharMissingFromTargetMap_PassesCharacterThroughUnchanged() {
			// Given: source maps '★' -> '§' (non-ASCII sentinel), target has no mapping for '§'
			var converter = new LayoutConverterService([
				CreateBaseEnglishLayout(),
				new() { Name = "source", BaseChars = "§a", TargetChars = "★α" },
				new() { Name = "target", BaseChars = "a", TargetChars = "β" }
			]);

			// When
			string actualText = converter.ConvertToTarget("★α", "target", out _, ["source", "target"], "source");

			// Then: '★' -> '§' (unmapped in target -> stays '§'), 'α' -> 'a' -> 'β'
			Assert.Equal("§β", actualText);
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
		public void ConvertToTarget_WhitespaceOnlyString_ReturnsWhitespaceUnchanged() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget("   \t  ", "russian", out _, ["english", "russian"]);

			// Then
			Assert.Equal("   \t  ", actualText);
		}

		[Fact]
		public void ConvertToTarget_LeadingAndTrailingWhitespace_PreservesOuterWhitespace() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget("  ghbdtn  ", "russian", out _, ["english", "russian"]);

			// Then
			Assert.Equal("  привет  ", actualText);
		}

		[Fact]
		public void ConvertToTarget_ActiveLayoutsMissingTargetAndContainingDuplicates_AddsTargetAndConverts() {
			// Given: activeLayouts does not include "russian" and duplicates "english"; currentLayoutName is unknown
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget(
				"ghbdtn",
				"russian",
				out ushort actualLangId,
				["english", "ENGLISH", "german"],
				currentLayoutName: "unknownLayout"
			);

			// Then
			Assert.Equal("привет", actualText);
			Assert.Equal((ushort)0x0419, actualLangId);
		}

		[Fact]
		public void ConvertToTarget_NullActiveLayouts_UsesAllCompiledLayoutsAndConverts() {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget("ghbdtn", "russian", out _, activeLayouts: null, currentLayoutName: null);

			// Then
			Assert.Equal("привет", actualText);
		}

		[Fact]
		public void ConvertToTarget_CurrentWindowLayoutBeatsWholeTextDominantContext_UsesCurrentWindowLayoutOnTiedWord() {
			// Given: "über" has German 'ü' (wholeTextSource = german, +2), but currentLayoutName = "english" (+8)
			var converter = CreateStaticConverter();

			// When
			string actualText = converter.ConvertToTarget(
				"über zpsr",
				"russian",
				out _,
				["english", "german", "russian"],
				currentLayoutName: "english"
			);

			// Then: "über" converts via german ("хиук"), while tied "zpsr" uses currentLayout "english" ("язык")
			Assert.Equal("хиук язык", actualText);
		}

		[Fact]
		public void ConvertToTarget_ActiveLoopLayoutBeatsBaseLayoutOutsideActiveLoop_UsesActiveLoopLayout() {
			// Given: english (base, +1) is installed via HKL so it enters candidates, while activeLayouts is [german, russian] (+4)
			var enHkl = new IntPtr(0x04090409);
			var provider = new FakeSystemLayoutProvider()
				.AddLayout(enHkl, FakeSystemLayoutProvider.CreateAsciiIdentityMap());
			var converter = new LayoutConverterService(LayoutConverterService.GetFallbackDefinitions(), provider);

			// When: "zpsr" ties between english (+1) and german (+4)
			string actualText = converter.ConvertToTarget(
				"zpsr",
				"russian",
				out _,
				activeLayouts: ["german", "russian"],
				currentLayoutName: null
			);

			// Then: german (in activeSet) beats english (base outside activeSet) -> "нзык"
			Assert.Equal("нзык", actualText);
		}

		[Fact]
		public void ConvertToTarget_TextInInstalledHklOutsideActiveLoopAndDifferentFromCurrentLayout_ConvertsDirectly() {
			// Given: French AZERTY (0x040C) installed via HKL ('a' -> 'q', 'q' -> 'a', 'é' unique to French);
			// activeLayouts = [english, russian], currentLayout = english
			var frHkl = new IntPtr(0x040C040C);
			var provider = new FakeSystemLayoutProvider()
				.AddLayout(frHkl, FakeSystemLayoutProvider.CreateAsciiIdentityMap(('q', 'a'), ('a', 'q'), ('2', 'é')));
			var converter = new LayoutConverterService(
				[
					CreateBaseEnglishLayout(),
					new() { Name = "russian", DisplayCode = "RU", LangIds = [0x0419], BaseChars = "a", TargetChars = "ф" }
				],
				provider
			);

			// When: "éa" contains 'é' exclusive to dynamic French HKL -> translates French -> base -> English ("2q")
			string actualText = converter.ConvertToTarget(
				"éa",
				"english",
				out _,
				activeLayouts: ["english", "russian"],
				currentLayoutName: "english"
			);

			// Then
			Assert.Equal("2q", actualText);
		}

		[Fact]
		public void ConvertToTarget_TokenWithUnrecognizedNonLetterSymbol_DoesNotExpandCandidatesToOtherLayouts() {
			// Given: '★' is non-letter and unrecognized in [english, russian]; 'z' is in both english and german,
			// while '★' is mapped ONLY in an extra layout outside activeLayouts
			var converter = new LayoutConverterService([
				CreateBaseEnglishLayout(),
				new() { Name = "russian", DisplayCode = "RU", Parent = "english", LangIds = [0x0419], BaseChars = "z", TargetChars = "я" },
				new() { Name = "extra", DisplayCode = "EX", Parent = "english", BaseChars = "az", TargetChars = "★w" }
			]);

			// When: activeLayouts is [english, russian]; token "★z" has non-letter '★' so candidates stay [english, russian]
			string actualText = converter.ConvertToTarget("★z", "russian", out _, ["english", "russian"], "english");

			// Then: english maps 'z' -> 'я' (if expanded to 'extra', 'extra' would score higher on '★' and fail to convert 'z' to 'я')
			Assert.Equal("★я", actualText);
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

		#endregion

		#region Dynamic System Layouts & HKL Resolution

		[Fact]
		public void OverlayInstalledWindowsLayouts_MatchingYamlLangId_BindsHklAndReplacesCharacterMap() {
			// Given: Dvorak HKL bound to "english" swaps 's' -> 'o' and 'd' -> 'e'
			var dvorakHkl = new IntPtr(0xF0020409);
			var russianHkl = new IntPtr(0x04190419);
			var provider = new FakeSystemLayoutProvider()
				.AddLayout(dvorakHkl, FakeSystemLayoutProvider.CreateAsciiIdentityMap(('s', 'o'), ('o', 'r')))
				.AddLayout(russianHkl, FakeSystemLayoutProvider.CreateAsciiIdentityMap(('s', 'ы'), ('o', 'щ')));

			var converter = new LayoutConverterService(
				[
					CreateBaseEnglishLayout(),
					new() { Name = "russian", DisplayCode = "RU", LangIds = [0x0419] }
				],
				provider
			);

			// When: converting 'o' (on physical 's' key in Dvorak) -> russian yields 'ы' and outputs russian HKL
			string actualText = converter.ConvertToTarget(
				"o",
				"russian",
				out ushort actualLangId,
				out IntPtr actualHkl,
				["english", "russian"],
				"english"
			);

			// Then
			Assert.Equal("ы", actualText);
			Assert.Equal((ushort)0x0419, actualLangId);
			Assert.Equal(russianHkl, actualHkl);
			Assert.Equal("english", converter.GetLayoutNameByHkl(dvorakHkl));
		}

		[Fact]
		public void OverlayInstalledWindowsLayouts_PrimaryLangIdMatch_BindsUkEnglishHklToEnglishLayout() {
			// Given
			var ukEnglishHkl = new IntPtr(0x08090809);
			var provider = new FakeSystemLayoutProvider()
				.AddLayout(ukEnglishHkl, FakeSystemLayoutProvider.CreateAsciiIdentityMap());

			// When
			var converter = new LayoutConverterService([CreateBaseEnglishLayout()], provider);

			// Then
			Assert.Equal("english", converter.GetLayoutNameByHkl(ukEnglishHkl));
		}

		[Fact]
		public void OverlayInstalledWindowsLayouts_NewLanguageNotInYaml_RegistersDynamicLayoutWithIsoDisplayCode() {
			// Given: French (0x040C) is not in definitions
			var frenchHkl = new IntPtr(0x040C040C);
			var provider = new FakeSystemLayoutProvider()
				.AddLayout(frenchHkl, FakeSystemLayoutProvider.CreateAsciiIdentityMap(('q', 'a'), ('a', 'q')));

			// When
			var converter = new LayoutConverterService([CreateBaseEnglishLayout()], provider);

			// Then
			Assert.Contains("french", converter.AvailableLayouts);
			Assert.Equal("FR", converter.GetDisplayCode("french"));
			Assert.Equal("french", converter.GetLayoutNameByHkl(frenchHkl));
		}

		[Fact]
		public void OverlayInstalledWindowsLayouts_SecondVariantOfSameLanguage_DistinguishesByExactHklAndVariantName() {
			// Given: two en-US HKLs (QWERTY and Dvorak)
			var qwertyHkl = new IntPtr(0x04090409);
			var dvorakHkl = new IntPtr(0xF0020409);
			var provider = new FakeSystemLayoutProvider()
				.AddLayout(qwertyHkl, FakeSystemLayoutProvider.CreateAsciiIdentityMap(), "US")
				.AddLayout(dvorakHkl, FakeSystemLayoutProvider.CreateAsciiIdentityMap(('s', 'o'), ('o', 'r')), "United States-Dvorak");

			// When
			var converter = new LayoutConverterService([CreateBaseEnglishLayout()], provider);

			// Then
			Assert.Equal("english", converter.GetLayoutNameByHkl(qwertyHkl));
			Assert.Equal("english (united states-dvorak)", converter.GetLayoutNameByHkl(dvorakHkl));
		}

		[Fact]
		public void OverlayInstalledWindowsLayouts_SecondVariantWithoutRegistryName_UsesHexHiWordAndDeduplicatesSuffix() {
			// Given: three en-US HKLs, second and third resolve identical variant name or null
			var hkl1 = new IntPtr(0x04090409);
			var hkl2 = new IntPtr(0x12340409);
			var hkl3 = new IntPtr(0x56780409);
			var provider = new FakeSystemLayoutProvider()
				.AddLayout(hkl1, FakeSystemLayoutProvider.CreateAsciiIdentityMap(), null)
				.AddLayout(hkl2, FakeSystemLayoutProvider.CreateAsciiIdentityMap(), "Custom")
				.AddLayout(hkl3, FakeSystemLayoutProvider.CreateAsciiIdentityMap(), "Custom");

			// When
			var converter = new LayoutConverterService([CreateBaseEnglishLayout()], provider);

			// Then
			Assert.Equal("english (custom)", converter.GetLayoutNameByHkl(hkl2));
			Assert.Equal("english (custom) #2", converter.GetLayoutNameByHkl(hkl3));
		}

		[Fact]
		public void OverlayInstalledWindowsLayouts_SecondVariantWithNullVariantName_FallsBackToHiWordHex() {
			// Given
			var hkl1 = new IntPtr(0x04090409);
			var hkl2 = new IntPtr(0x1A2B0409);
			var provider = new FakeSystemLayoutProvider()
				.AddLayout(hkl1, FakeSystemLayoutProvider.CreateAsciiIdentityMap(), null)
				.AddLayout(hkl2, FakeSystemLayoutProvider.CreateAsciiIdentityMap(), null);

			// When
			var converter = new LayoutConverterService([CreateBaseEnglishLayout()], provider);

			// Then
			Assert.Equal("english (1a2b)", converter.GetLayoutNameByHkl(hkl2));
		}

		[Fact]
		public void OverlayInstalledWindowsLayouts_HklWithFewerThan20Chars_SkipsInvalidCharacterMap() {
			// Given: French HKL returns only 5 characters (< 20 threshold)
			var brokenHkl = new IntPtr(0x040C040C);
			var tinyMap = new Dictionary<char, char> { ['a'] = 'a', ['b'] = 'b' };
			var provider = new FakeSystemLayoutProvider().AddLayout(brokenHkl, tinyMap);

			// When
			var converter = new LayoutConverterService([CreateBaseEnglishLayout()], provider);

			// Then
			Assert.DoesNotContain("french", converter.AvailableLayouts);
		}

		[Fact]
		public void OverlayInstalledWindowsLayouts_EmptyInstalledHkls_PreservesYamlLayouts() {
			// Given
			var provider = new FakeSystemLayoutProvider();

			// When
			var converter = new LayoutConverterService(LayoutConverterService.GetFallbackDefinitions(), provider);

			// Then
			Assert.Equal(4, converter.AvailableLayouts.Count());
			Assert.Contains("english", converter.AvailableLayouts);
		}

		[Fact]
		public void OverlayInstalledWindowsLayouts_InvalidLangIdCausingCultureNotFound_UsesHexNameAndPlaceholderCode() {
			// Given: 0xFFFF is not a valid CultureInfo LCID
			var invalidLangHkl = new IntPtr(0x0001FFFF);
			var provider = new FakeSystemLayoutProvider()
				.AddLayout(invalidLangHkl, FakeSystemLayoutProvider.CreateAsciiIdentityMap());

			// When
			var converter = new LayoutConverterService([CreateBaseEnglishLayout()], provider);

			// Then
			Assert.Contains("layout_ffff", converter.AvailableLayouts);
			Assert.Equal("??", converter.GetDisplayCode("layout_ffff"));
			Assert.Equal("layout_ffff", converter.GetLayoutNameByHkl(invalidLangHkl));
		}

		[Fact]
		public void OverlayInstalledWindowsLayouts_NeutralCultureLangId_UsesNeutralEnglishNameAndCode() {
			// Given: LCID 0x000C is neutral French (culture.IsNeutralCulture == true)
			var neutralFrenchHkl = new IntPtr(0x000C000C);
			var provider = new FakeSystemLayoutProvider()
				.AddLayout(neutralFrenchHkl, FakeSystemLayoutProvider.CreateAsciiIdentityMap());

			// When
			var converter = new LayoutConverterService([CreateBaseEnglishLayout()], provider);

			// Then
			Assert.Contains("french", converter.AvailableLayouts);
			Assert.Equal("FR", converter.GetDisplayCode("french"));
		}

		[Fact]
		public void OverlayInstalledWindowsLayouts_DuplicateHklFromProvider_IgnoresDuplicateHandle() {
			// Given: same French HKL returned twice by GetInstalledHkls()
			var frenchHkl = new IntPtr(0x040C040C);
			var map = FakeSystemLayoutProvider.CreateAsciiIdentityMap();
			var provider = new FakeSystemLayoutProvider()
				.AddLayout(frenchHkl, map)
				.AddLayout(frenchHkl, map);

			// When
			var converter = new LayoutConverterService([CreateBaseEnglishLayout()], provider);

			// Then: only "english" and "french" exist (no duplicate "french (040c)")
			Assert.Equal(2, converter.AvailableLayouts.Count());
			Assert.Contains("french", converter.AvailableLayouts);
		}

		[Fact]
		public void ResolveLayoutVariantName_DeviceLayoutIdMaskReturnsNullOrWhitespace_ReturnsNull() {
			// Given
			var dvorakHkl = new IntPtr(0xF0020409);

			// When
			string? actualNull = LayoutConverterService.ResolveLayoutVariantName(dvorakHkl, 0x0409, _ => null, _ => null);
			string? actualWhitespace = LayoutConverterService.ResolveLayoutVariantName(dvorakHkl, 0x0409, _ => null, _ => "   ");

			// Then
			Assert.Null(actualNull);
			Assert.Null(actualWhitespace);
		}

		[Fact]
		public void ResolveLayoutVariantName_DeviceLayoutIdMask_LooksUpByLayoutId() {
			// Given: hiWord = 0xF002 -> (hiWord & 0xF000) == 0xF000 -> targetLayoutId = "0002"
			var dvorakHkl = new IntPtr(0xF0020409);

			// When
			string? actualVariant = LayoutConverterService.ResolveLayoutVariantName(
				dvorakHkl,
				0x0409,
				lookupByKlid: _ => null,
				lookupByLayoutId: id => id == "0002" ? "United States-Dvorak" : null
			);

			// Then
			Assert.Equal("United States-Dvorak", actualVariant);
		}

		[Theory]
		[InlineData("Full Match", "HiWord Match", "LangId Match", "Full Match")]
		[InlineData(null, "HiWord Match", "LangId Match", "HiWord Match")]
		[InlineData(null, null, "LangId Match", "LangId Match")]
		[InlineData("   ", "   ", "   ", null)]
		public void ResolveLayoutVariantName_StandardHkl_AppliesKlidFallbackPriority(
			string? fullMatch,
			string? hiWordMatch,
			string? langIdMatch,
			string? expectedVariant
		) {
			// Given
			var hkl = new IntPtr(0x00010409);

			// When
			string? actualVariant = LayoutConverterService.ResolveLayoutVariantName(
				hkl,
				0x0409,
				lookupByKlid: klid => klid switch {
					"00010409" => fullMatch,
					"00000001" => hiWordMatch,
					"00000409" => langIdMatch,
					_ => null
				},
				lookupByLayoutId: _ => null
			);

			// Then
			Assert.Equal(expectedVariant, actualVariant);
		}

		[Fact]
		public void OverlayInstalledWindowsLayouts_ProviderThrows_PreservesCompiledYamlLayouts() {
			// Given
			var provider = new FakeSystemLayoutProvider {
				EnumerateException = new InvalidOperationException("Win32 failure")
			};

			// When
			var converter = new LayoutConverterService(LayoutConverterService.GetFallbackDefinitions(), provider);

			// Then
			Assert.Contains("english", converter.AvailableLayouts);
			Assert.Contains("russian", converter.AvailableLayouts);
		}

		#endregion

		#region LangId, HKL, DisplayCode & SanitizeLayoutLoop

		[Theory]
		[InlineData((ushort)0x0419, "russian")]
		[InlineData((ushort)0x0809, "english")]
		[InlineData((ushort)0x0411, null)]
		public void GetLayoutNameByLangId_ExactSublanguageOrUnknown_ReturnsExpectedLayout(
			ushort langId,
			string? expectedName
		) {
			// Given
			var converter = CreateStaticConverter();

			// When
			string? actualName = converter.GetLayoutNameByLangId(langId);

			// Then
			Assert.Equal(expectedName, actualName);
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
		public void GetLayoutNameByHkl_UnboundHandleWithKnownLangIdInLowWord_ReturnsLayoutName() {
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
		[InlineData("UKRAINIAN", "UA")]
		public void GetDisplayCode_ConfiguredLayout_ReturnsConfiguredCodeCaseInsensitively(
			string layoutName,
			string expectedCode
		) {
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

		[Theory]
		[InlineData("  spanish  ", "SP")]
		[InlineData("x", "X")]
		[InlineData("   ", "??")]
		public void GetDisplayCode_UnconfiguredLayoutName_ReturnsFallbackCode(
			string layoutName,
			string expectedCode
		) {
			// Given
			var converter = CreateStaticConverter();

			// When
			string actualCode = converter.GetDisplayCode(layoutName);

			// Then
			Assert.Equal(expectedCode, actualCode);
		}

		[Fact]
		public void SanitizeLayoutLoop_UnknownAndDuplicateEntries_ReturnsCanonicalCasedDeduplicatedList() {
			// Given
			var converter = CreateStaticConverter();

			// When
			List<string> actualLoop = converter.SanitizeLayoutLoop(["nonexistent", "RUSSIAN", "russian", "GERMAN"]);

			// Then
			Assert.Equal(["russian", "german"], actualLoop);
		}

		[Fact]
		public void SanitizeLayoutLoop_OnlyOneValidEntry_PadsToTwoFromAvailableLayouts() {
			// Given
			var converter = CreateStaticConverter();

			// When
			List<string> actualLoop = converter.SanitizeLayoutLoop(["nonexistent", "russian"]);

			// Then
			Assert.Equal(["russian", "english"], actualLoop);
		}

		[Theory]
		[InlineData(new object[] { new string[0] })]
		[InlineData((object?)null)]
		public void SanitizeLayoutLoop_EmptyOrNullLoop_ReturnsTwoDistinctAvailableLayouts(string[]? configuredLoop) {
			// Given
			var converter = CreateStaticConverter();

			// When
			List<string> actualLoop = converter.SanitizeLayoutLoop(configuredLoop);

			// Then
			Assert.Equal(2, actualLoop.Count);
			Assert.Equal(2, actualLoop.Distinct(StringComparer.OrdinalIgnoreCase).Count());
			Assert.All(actualLoop, name => Assert.Contains(name, converter.AvailableLayouts));
		}

		[Fact]
		public void SanitizeLayoutLoop_OnlyOneLayoutCompiled_ReturnsSingleAvailableLayout() {
			// Given
			var converter = new LayoutConverterService([CreateBaseEnglishLayout()]);

			// When
			List<string> actualLoop = converter.SanitizeLayoutLoop(null);

			// Then
			Assert.Equal(["english"], actualLoop);
		}

		#endregion

		#region Compilation & YAML Loading

		[Fact]
		public void Compile_EmptyDefinitionsList_LeavesAvailableLayoutsEmpty() {
			// When
			var converter = new LayoutConverterService([]);

			// Then
			Assert.Empty(converter.AvailableLayouts);
			Assert.Empty(converter.LoadWarnings);
		}

		[Fact]
		public void Compile_OnlyEmptyLayoutNames_SkipsAllAndLeavesLayoutsEmpty() {
			// Given
			var definitions = new List<LayoutDefinition> {
				new() { Name = "", IsBase = true },
				new() { Name = "   " }
			};

			// When
			var converter = new LayoutConverterService(definitions);

			// Then
			Assert.Empty(converter.AvailableLayouts);
			Assert.Equal(2, converter.LoadWarnings.Count);
		}

		[Fact]
		public void Compile_BaseLayoutWithEmptyDisplayCode_GeneratesDefaultTwoCharDisplayCode() {
			// Given
			var definitions = new List<LayoutDefinition> {
				new() { Name = "english", DisplayCode = "", IsBase = true, LangIds = [0x0409] }
			};

			// When
			var converter = new LayoutConverterService(definitions);

			// Then
			Assert.Equal("EN", converter.GetDisplayCode("english"));
		}

		[Fact]
		public void Compile_NoLayoutMarkedIsBase_SelectsFirstLayoutAsBase() {
			// Given
			var definitions = new List<LayoutDefinition> {
				new() { Name = "alpha", DisplayCode = "  al " },
				new() { Name = "beta", BaseChars = "a", TargetChars = "b" }
			};

			// When
			var converter = new LayoutConverterService(definitions);

			// Then
			Assert.Equal("alpha", converter.BaseLayoutName);
			Assert.Equal("AL", converter.GetDisplayCode("alpha"));
			Assert.Empty(converter.LoadWarnings);
		}

		[Fact]
		public void Compile_MultiLevelInheritanceInReverseOrder_ResolvesAllDescendants() {
			// Given: child C -> parent B -> base A declared in reverse order
			var definitions = new List<LayoutDefinition> {
				new() { Name = "level3", Parent = "level2", BaseChars = "β", TargetChars = "γ" },
				new() { Name = "level2", Parent = "base", BaseChars = "a", TargetChars = "β" },
				new() { Name = "base", IsBase = true }
			};

			// When
			var converter = new LayoutConverterService(definitions);
			string actualText = converter.ConvertToTarget("a", "level3", out _, ["base", "level3"], "base");

			// Then
			Assert.Equal("γ", actualText);
			Assert.Empty(converter.LoadWarnings);
		}

		[Fact]
		public void Compile_ParentCharMissingFromParentLayoutToBase_MapsDirectlyAsBaseChar() {
			// Given: 'Ω' is not in base ASCII 32..126, so parent.LayoutToBase does not contain it
			var definitions = new List<LayoutDefinition> {
				CreateBaseEnglishLayout(),
				new() { Name = "derived", Parent = "english", BaseChars = "Ω", TargetChars = "Ψ" }
			};

			// When
			var converter = new LayoutConverterService(definitions);
			string actualText = converter.ConvertToTarget("Ψ", "english", out _, ["english", "derived"], "derived");

			// Then: 'Ψ' translates back to 'Ω' in base space
			Assert.Equal("Ω", actualText);
		}

		[Fact]
		public void Compile_DuplicateTargetCharCollision_PreservesFirstReverseMapping() {
			// Given: both 'a' and 'b' map to 'x' in child layout
			var definitions = new List<LayoutDefinition> {
				CreateBaseEnglishLayout(),
				new() { Name = "colliding", BaseChars = "ab", TargetChars = "xx" }
			};

			// When
			var converter = new LayoutConverterService(definitions);
			string actualReverse = converter.ConvertToTarget("x", "english", out _, ["english", "colliding"], "colliding");

			// Then: LayoutToBase.TryAdd keeps the first base key ('a')
			Assert.Equal("a", actualReverse);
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
			string actualWarning = Assert.Single(converter.LoadWarnings);
			Assert.Contains("empty name", actualWarning, StringComparison.OrdinalIgnoreCase);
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
			string actualWarning = Assert.Single(converter.LoadWarnings);
			Assert.Contains("duplicate", actualWarning, StringComparison.OrdinalIgnoreCase);
		}

		[Fact]
		public void Compile_MultipleBaseLayouts_KeepsFirstBaseCompilesSecondAndRecordsWarning() {
			// Given
			var definitions = new List<LayoutDefinition> {
				CreateBaseEnglishLayout(),
				new() { Name = "custom", IsBase = true, BaseChars = "a", TargetChars = "ж" }
			};

			// When
			var converter = new LayoutConverterService(definitions);
			string actualConverted = converter.ConvertToTarget("a", "custom", out _, ["english", "custom"], "english");

			// Then
			Assert.Equal("english", converter.BaseLayoutName);
			Assert.Equal("ж", actualConverted);
			string actualWarning = Assert.Single(converter.LoadWarnings);
			Assert.Contains("isBase=true", actualWarning);
		}

		[Theory]
		[InlineData("shortTarget", "abc", "xy")]
		[InlineData("shortBase", "ab", "xyz")]
		public void Compile_MismatchedBaseAndTargetCharLengths_TruncatesToShorterLengthAndRecordsWarning(
			string layoutName,
			string baseChars,
			string targetChars
		) {
			// Given
			var definitions = new List<LayoutDefinition> {
				CreateBaseEnglishLayout(),
				new() { Name = layoutName, BaseChars = baseChars, TargetChars = targetChars }
			};

			// When
			var converter = new LayoutConverterService(definitions);
			string actualConverted = converter.ConvertToTarget("abc", layoutName, out _, ["english", layoutName], "english");

			// Then
			Assert.Equal("xyc", actualConverted);
			string actualWarning = Assert.Single(converter.LoadWarnings);
			Assert.Contains("mismatched", actualWarning, StringComparison.OrdinalIgnoreCase);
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
			string actualWarning = Assert.Single(converter.LoadWarnings);
			Assert.Contains("orphan", actualWarning);
			Assert.Contains("missingParent", actualWarning);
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
			string actualWarning = Assert.Single(converter.LoadWarnings);
			Assert.Contains("cycleA", actualWarning);
			Assert.Contains("cycleB", actualWarning);
		}

		[Fact]
		public void Constructor_NonExistentCustomLayoutsPath_UsesDefaultsWithoutWarningOrCreatingFile() {
			// Given
			using var temp = new TempDirectoryScope();
			string missingPath = temp.GetPath("missing_layouts.yaml");

			// When
			var converter = new LayoutConverterService(loadSystemLayouts: false, layoutsPath: missingPath);

			// Then
			Assert.Empty(converter.LoadWarnings);
			Assert.False(File.Exists(missingPath));
			Assert.Contains("english", converter.AvailableLayouts);
			Assert.Contains("russian", converter.AvailableLayouts);
		}

		[Theory]
		[InlineData("otherKey: 123")]
		[InlineData("layouts: []")]
		[InlineData("   \n  ")]
		public void Constructor_YamlWithMissingOrEmptyLayouts_FallsBackToDefaultsWithWarning(string yamlContent) {
			// Given
			using var temp = new TempDirectoryScope();
			string yamlPath = temp.WriteFile("layouts.yaml", yamlContent);

			// When
			var converter = new LayoutConverterService(loadSystemLayouts: false, layoutsPath: yamlPath);

			// Then
			string actualWarning = Assert.Single(converter.LoadWarnings);
			Assert.Contains("contains no layouts", actualWarning);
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
			string actualWarning = Assert.Single(converter.LoadWarnings);
			Assert.Contains("Failed to parse layouts.yaml", actualWarning);
			Assert.Contains("english", converter.AvailableLayouts);
			Assert.Contains("russian", converter.AvailableLayouts);
		}

		[Fact]
		public void Constructor_AppDataAndLocalLayoutsBothExist_PrefersAppDataFile() {
			// Given
			using var temp = new TempDirectoryScope();
			string appDataPath = temp.WriteFile(Path.Combine("appdata", "layouts.yaml"), """
				layouts:
				  - name: fromAppData
				    displayCode: AD
				    isBase: true
				""");
			string localPath = temp.WriteFile(Path.Combine("local", "layouts.yaml"), """
				layouts:
				  - name: fromLocal
				    displayCode: LC
				    isBase: true
				""");

			// When
			var converter = new LayoutConverterService(false, null, appDataPath, localPath);

			// Then
			Assert.Equal(["fromAppData"], converter.AvailableLayouts);
			Assert.Equal("AD", converter.GetDisplayCode("fromAppData"));
		}

		[Fact]
		public void Constructor_OnlyLocalLayoutsExists_LoadsLocalFile() {
			// Given
			using var temp = new TempDirectoryScope();
			string appDataPath = temp.GetPath(Path.Combine("appdata", "layouts.yaml"));
			string localPath = temp.WriteFile(Path.Combine("local", "layouts.yaml"), """
				layouts:
				  - name: fromLocal
				    displayCode: LC
				    isBase: true
				""");

			// When
			var converter = new LayoutConverterService(false, null, appDataPath, localPath);

			// Then
			Assert.Equal(["fromLocal"], converter.AvailableLayouts);
			Assert.False(File.Exists(appDataPath));
		}

		[Fact]
		public void Constructor_NeitherAppDataNorLocalLayoutsExists_SavesDefaultLayoutsFileToAppData() {
			// Given
			using var temp = new TempDirectoryScope();
			string appDataPath = temp.GetPath(Path.Combine("appdata", "Switcher", "layouts.yaml"));
			string localPath = temp.GetPath(Path.Combine("local", "layouts.yaml"));

			// When
			var converter = new LayoutConverterService(false, null, appDataPath, localPath);

			// Then
			Assert.True(File.Exists(appDataPath));
			Assert.Empty(converter.LoadWarnings);
			Assert.Contains("english", converter.AvailableLayouts);
			Assert.Contains("russian", converter.AvailableLayouts);
		}

		[Fact]
		public void Constructor_DefaultLayoutsSaveDestinationBlocked_StillCompilesFallbackDefaults() {
			// Given: directory at appDataPath makes File.WriteAllText fail cleanly inside SaveDefaultLayoutsFile
			using var temp = new TempDirectoryScope();
			string blockingAppDataDir = temp.GetPath("appdata_dir");
			Directory.CreateDirectory(blockingAppDataDir);
			string localPath = temp.GetPath("missing_local.yaml");

			// When
			var converter = new LayoutConverterService(false, null, blockingAppDataDir, localPath);

			// Then
			Assert.Empty(converter.LoadWarnings);
			Assert.Contains("english", converter.AvailableLayouts);
			Assert.Contains("russian", converter.AvailableLayouts);
		}

		[Fact]
		public void Constructor_YamlFileWithLoadSystemLayoutsEnabled_CompilesYamlAndOverlaysSystemLayouts() {
			// Given
			using var temp = new TempDirectoryScope();
			string yamlPath = temp.WriteFile("layouts.yaml", """
				layouts:
				  - name: english
				    displayCode: EN
				    isBase: true
				    langIds: [0x0409]
				""");
			var frenchHkl = new IntPtr(0x040C040C);
			var provider = new FakeSystemLayoutProvider()
				.AddLayout(frenchHkl, FakeSystemLayoutProvider.CreateAsciiIdentityMap(('q', 'a'), ('a', 'q')));

			// When
			var converter = new LayoutConverterService(
				loadSystemLayouts: true,
				customPath: yamlPath,
				appDataPath: temp.GetPath("unused_appdata.yaml"),
				localPath: temp.GetPath("unused_local.yaml"),
				systemLayoutProvider: provider
			);

			// Then
			Assert.Empty(converter.LoadWarnings);
			Assert.Contains("english", converter.AvailableLayouts);
			Assert.Contains("french", converter.AvailableLayouts);
			Assert.Equal("french", converter.GetLayoutNameByHkl(frenchHkl));
		}

		[Fact]
		public void Constructor_ShippedLayoutsYaml_LoadsAllLayoutsCodesLangIdsAndMappingsWithoutWarnings() {
			// Given
			string yamlPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "layouts.yaml");

			// When
			var converter = new LayoutConverterService(loadSystemLayouts: false, layoutsPath: yamlPath);

			// Then
			Assert.Empty(converter.LoadWarnings);
			HashSet<string> expectedLayouts = ["english", "russian", "german", "ukrainian"];
			Assert.Equal(expectedLayouts, converter.AvailableLayouts.ToHashSet());
			Assert.Equal("EN", converter.GetDisplayCode("english"));
			Assert.Equal("RU", converter.GetDisplayCode("russian"));
			Assert.Equal("DE", converter.GetDisplayCode("german"));
			Assert.Equal("UA", converter.GetDisplayCode("ukrainian"));
			Assert.Equal("english", converter.GetLayoutNameByLangId(0x0409));
			Assert.Equal("russian", converter.GetLayoutNameByLangId(0x0419));
			Assert.Equal("german", converter.GetLayoutNameByLangId(0x0407));
			Assert.Equal("ukrainian", converter.GetLayoutNameByLangId(0x0422));
			Assert.Equal("привет", converter.ConvertToTarget("ghbdtn", "russian", out _, ["english", "russian"], "english"));
			Assert.Equal("ф/и", converter.ConvertToTarget("a|b", "russian", out _, ["english", "russian"], "english"));
			Assert.Equal("zZyYüöä#-", converter.ConvertToTarget("yYzZ[;'\\/", "german", out _, ["english", "german"], "english"));
			Assert.Equal("іїє'₴ґҐ", converter.ConvertToTarget("s]'`~\\|", "ukrainian", out _, ["english", "ukrainian"], "english"));
		}

		[Fact]
		public void ReloadIfSystemLayoutsChanged_UnchangedHkls_ReturnsFalse() {
			// Given
			var provider = new FakeSystemLayoutProvider()
				.AddLayout(new IntPtr(0x04090409), FakeSystemLayoutProvider.CreateAsciiIdentityMap());
			var converter = new LayoutConverterService([CreateBaseEnglishLayout()], provider);

			// When
			bool actualReloaded = converter.ReloadIfSystemLayoutsChanged();

			// Then
			Assert.False(actualReloaded);
		}

		[Fact]
		public void ReloadIfSystemLayoutsChanged_NewSystemHklInstalled_ReloadsAndRegistersLayout() {
			// Given
			var provider = new FakeSystemLayoutProvider()
				.AddLayout(new IntPtr(0x04090409), FakeSystemLayoutProvider.CreateAsciiIdentityMap());
			var converter = new LayoutConverterService([CreateBaseEnglishLayout()], provider);
			Assert.DoesNotContain("french", converter.AvailableLayouts);

			IntPtr frenchHkl = new(0x040C040C);
			provider.AddLayout(frenchHkl, FakeSystemLayoutProvider.CreateAsciiIdentityMap(('q', 'a'), ('a', 'q')));

			// When
			bool actualReloaded = converter.ReloadIfSystemLayoutsChanged();
			bool actualSecondReload = converter.ReloadIfSystemLayoutsChanged();

			// Then
			Assert.True(actualReloaded);
			Assert.False(actualSecondReload);
			Assert.Contains("french", converter.AvailableLayouts);
			Assert.Equal("french", converter.GetLayoutNameByHkl(frenchHkl));
		}

		[Fact]
		public void ReloadIfSystemLayoutsChanged_DynamicSystemLayoutsDisabled_ReturnsFalse() {
			// Given
			var converter = new LayoutConverterService([CreateBaseEnglishLayout()]);

			// When
			bool actualReloaded = converter.ReloadIfSystemLayoutsChanged();

			// Then
			Assert.False(actualReloaded);
		}

		[Fact]
		public void ConvertToTarget_AltGrExtraCharsInGermanLayout_RecognizesGermanAndPreservesAltGrSymbols() {
			// Given: German layout with '@' and '€' on AltGr (ExtraChars, not BaseToLayout/LayoutToBase)
			IntPtr enHkl = new(0x04090409);
			IntPtr deHkl = new(0x04070407);
			IntPtr ruHkl = new(0x04190419);

			var enMap = FakeSystemLayoutProvider.CreateAsciiIdentityMap(('@', '@'), ('.', '.'));
			var deMap = FakeSystemLayoutProvider.CreateAsciiIdentityMap(('y', 'z'), ('z', 'y'), ('[', 'ü'), ('@', '"'), ('.', '.'));
			var ruMap = FakeSystemLayoutProvider.CreateAsciiIdentityMap(
				('g', 'п'), ('h', 'р'), ('b', 'и'), ('d', 'в'), ('t', 'е'), ('n', 'т'),
				('@', '"'), ('.', 'ю')
			);

			var provider = new FakeSystemLayoutProvider()
				.AddLayout(enHkl, enMap)
				.AddLayout(deHkl, deMap, extraChars: ['@', '€', '\\'])
				.AddLayout(ruHkl, ruMap);

			var converter = new LayoutConverterService(
				[
					CreateBaseEnglishLayout(),
					new() { Name = "german", DisplayCode = "DE", Parent = "english", LangIds = [0x0407] },
					new() { Name = "russian", DisplayCode = "RU", Parent = "english", LangIds = [0x0419] }
				],
				provider
			);

			// When: "ü@" is already German (AltGr '@' must not give English a unique-char advantage over 'ü')
			string actualGermanUnchanged = converter.ConvertToTarget("ü@", "german", out _, ["english", "german"], "english");
			// And: German text containing AltGr '@' converted to Russian preserves '@' instead of mapping to Russian '"'
			string actualWithPreservedAt = converter.ConvertToTarget("gh@b", "russian", out _, ["english", "german", "russian"], "german");

			// Then
			Assert.Equal("ü@", actualGermanUnchanged);
			Assert.Equal("пр@и", actualWithPreservedAt);
		}

		[Fact]
		public void ConvertToTarget_IsoOem102PuaBaseCharMissingFromTarget_PreservesOriginalCharacterInsteadOfLeakingPua() {
			// Given: German has ISO OEM_102 ('\uE056' -> '<'), English does not have '\uE056'
			IntPtr enHkl = new(0x04090409);
			IntPtr deHkl = new(0x04070407);
			var enMap = FakeSystemLayoutProvider.CreateAsciiIdentityMap();
			var deMap = FakeSystemLayoutProvider.CreateAsciiIdentityMap(('\uE056', '<'), ('[', 'ü'));

			var provider = new FakeSystemLayoutProvider()
				.AddLayout(enHkl, enMap)
				.AddLayout(deHkl, deMap);

			var converter = new LayoutConverterService(
				[
					CreateBaseEnglishLayout(),
					new() { Name = "german", DisplayCode = "DE", Parent = "english", LangIds = [0x0407] }
				],
				provider
			);

			// When
			string actualConverted = converter.ConvertToTarget("<ü", "english", out _, ["english", "german"], "german");

			// Then: '<' is preserved (not turned into PUA '\uE056'), while 'ü' converts to '['
			Assert.Equal("<[", actualConverted);
		}

		[Fact]
		public void Reload_ToggleDynamicSystemLayouts_UpdatesIsSystemLayoutAndDynamicEntries() {
			// Given
			IntPtr enHkl = new(0x04090409);
			IntPtr frHkl = new(0x040C040C);
			var provider = new FakeSystemLayoutProvider()
				.AddLayout(enHkl, FakeSystemLayoutProvider.CreateAsciiIdentityMap())
				.AddLayout(frHkl, FakeSystemLayoutProvider.CreateAsciiIdentityMap(('q', 'a'), ('a', 'q')));
			var converter = new LayoutConverterService([CreateBaseEnglishLayout()], provider);

			Assert.True(converter.IsSystemLayout("english"));
			Assert.True(converter.IsSystemLayout("french"));

			// When: disable dynamic layouts
			converter.Reload(loadSystemLayouts: false);

			// Then
			Assert.False(converter.IsSystemLayout("english"));
			Assert.DoesNotContain("french", converter.AvailableLayouts);

			// When: re-enable dynamic layouts
			converter.Reload(loadSystemLayouts: true);

			// Then
			Assert.True(converter.IsSystemLayout("english"));
			Assert.True(converter.IsSystemLayout("french"));
		}

		[Fact]
		public void SaveLayoutCustomization_DisplayCodeAndKeyOverrideOverDynamicHkl_PersistsAppliesAndResets() {
			// Given
			using var temp = new TempDirectoryScope();
			string yamlPath = temp.GetPath("layouts.yaml");
			IntPtr enHkl = new(0x04090409);
			IntPtr ruHkl = new(0x04190419);
			var provider = new FakeSystemLayoutProvider()
				.AddLayout(enHkl, FakeSystemLayoutProvider.CreateAsciiIdentityMap())
				.AddLayout(ruHkl, FakeSystemLayoutProvider.CreateAsciiIdentityMap(('q', 'й'), ('w', 'ц')));

			var converter = new LayoutConverterService(true, yamlPath, yamlPath, yamlPath, provider);

			// When: customize Russian display code and remap 'q' -> 'Ж'
			bool actualSaved = converter.SaveLayoutCustomization("russian", "рф", new Dictionary<char, char> { ['q'] = 'Ж' });
			string actualConverted = converter.ConvertToTarget("qw", "russian", out _, ["english", "russian"], "english");

			// Reload from disk to confirm YAML persistence over HKL
			var reloaded = new LayoutConverterService(true, yamlPath, yamlPath, yamlPath, provider);
			string actualReloadedCode = reloaded.GetDisplayCode("russian");
			string actualReloadedConverted = reloaded.ConvertToTarget("qw", "russian", out _, ["english", "russian"], "english");

			// Reset customization
			bool actualReset = reloaded.ResetLayoutCustomization("russian");
			string actualAfterReset = reloaded.ConvertToTarget("qw", "russian", out _, ["english", "russian"], "english");

			// Then
			Assert.True(actualSaved);
			Assert.Equal("РФ", converter.GetDisplayCode("russian"));
			Assert.Equal("Жц", actualConverted);
			Assert.Equal("РФ", actualReloadedCode);
			Assert.Equal("Жц", actualReloadedConverted);
			Assert.True(actualReset);
			Assert.Equal("RU", reloaded.GetDisplayCode("russian"));
			Assert.Equal("йц", actualAfterReset);
		}

		#endregion
	}
}
