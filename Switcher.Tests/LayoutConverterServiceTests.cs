using Switcher.Models;
using Switcher.Services;
using System.IO;
using Xunit;

namespace Switcher.Tests {
	public class LayoutConverterServiceTests {
		private static LayoutConverterService CreateStaticConverter() =>
			new(LayoutConverterService.GetFallbackDefinitions());

		[Theory]
		[InlineData("ghbdtn", "russian", "привет")]
		[InlineData("привет", "english", "ghbdtn")]
		[InlineData("руддщ", "english", "hello")]
		[InlineData("hello", "russian", "руддщ")]
		[InlineData(",fyfy", "russian", "банан")]
		[InlineData("b.km", "russian", "июль")]
		[InlineData(";bpym", "russian", "жизнь")]
		[InlineData("[jhjij", "russian", "хорошо")]
		[InlineData("ghbdtn&", "russian", "привет?")]
		public void BasicEnglishRussianConversion(string input, string target, string expected) {
			var converter = CreateStaticConverter();
			string actual = converter.ConvertToTarget(input, target, out ushort langId, ["english", "russian"]);

			Assert.Equal(expected, actual);
			Assert.Equal(target == "russian" ? (ushort)0x0419 : (ushort)0x0409, langId);
		}

		[Fact]
		public void RussianPipeToSlashMappingRoundTrips() {
			var converter = CreateStaticConverter();

			string toRu = converter.ConvertToTarget("a|b", "russian", out _, ["english", "russian"], "english");
			Assert.Equal("ф/и", toRu);

			string backToEn = converter.ConvertToTarget(toRu, "english", out _, ["english", "russian"], "russian");
			Assert.Equal("a|b", backToEn);
		}

		[Fact]
		public void UkrainianInheritsFromRussianAndMapsSpecialKeys() {
			var converter = CreateStaticConverter();

			// English -> Ukrainian: s->і, ]->ї, '->є, `->', ~->₴, \->ґ, |->Ґ
			string toUa = converter.ConvertToTarget("s]'`~\\|", "ukrainian", out ushort langId, ["english", "ukrainian"], "english");
			Assert.Equal("іїє'₴ґҐ", toUa);
			Assert.Equal((ushort)0x0422, langId);

			string backToEn = converter.ConvertToTarget(toUa, "english", out _, ["english", "ukrainian"], "ukrainian");
			Assert.Equal("s]'`~\\|", backToEn);

			// Russian -> Ukrainian: ыъэёЫЪЭЁ\/ -> іїє'ІЇЄ₴ґҐ
			string ruToUa = converter.ConvertToTarget("ыъэёЫЪЭЁ\\/", "ukrainian", out _, ["russian", "ukrainian"], "russian");
			Assert.Equal("іїє'ІЇЄ₴ґҐ", ruToUa);

			string uaToRu = converter.ConvertToTarget(ruToUa, "russian", out _, ["russian", "ukrainian"], "ukrainian");
			Assert.Equal("ыъэёЫЪЭЁ\\/", uaToRu);
		}

		[Fact]
		public void GermanConversionRoundTrips() {
			var converter = CreateStaticConverter();

			string toDe = converter.ConvertToTarget("yYzZ[;'\\/", "german", out ushort langId, ["english", "german"], "english");
			Assert.Equal("zZyYüöä#-", toDe);
			Assert.Equal((ushort)0x0407, langId);

			string backToEn = converter.ConvertToTarget(toDe, "english", out _, ["english", "german"], "german");
			Assert.Equal("yYzZ[;'\\/", backToEn);
		}

		[Fact]
		public void PerWordDetectionConvertsOnlyWrongLanguageWords() {
			var converter = CreateStaticConverter();

			string result1 = converter.ConvertToTarget(
				"ghbdtn мир как дела",
				"russian",
				out _,
				["english", "russian"],
				"russian"
			);
			Assert.Equal("привет мир как дела", result1);

			// Comma attached to an already-Russian word must NOT be corrupted to 'б'
			string result2 = converter.ConvertToTarget(
				"привет, ghbdtn",
				"russian",
				out _,
				["english", "russian"],
				"english"
			);
			Assert.Equal("привет, привет", result2);

			string result3 = converter.ConvertToTarget(
				"руддщ world how are you",
				"english",
				out _,
				["english", "russian"],
				"english"
			);
			Assert.Equal("hello world how are you", result3);
		}

		[Fact]
		public void PreservesExactWhitespaceAndEmoji() {
			var converter = CreateStaticConverter();

			string input = "ghbdtn  \t\r\n  vbh 🙂 123";
			string actual = converter.ConvertToTarget(input, "russian", out _, ["english", "russian"], "english");

			Assert.Equal("привет  \t\r\n  мир 🙂 123", actual);
		}

		[Fact]
		public void TieBreakPrefersBaseLayoutOverLoopOrder() {
			var converter = CreateStaticConverter();

			// German listed BEFORE English; with unknown current layout, English (base) must win on "zpsr" -> "язык"
			string actual = converter.ConvertToTarget(
				"zpsr",
				"russian",
				out _,
				["german", "english", "russian"],
				currentLayoutName: null
			);
			Assert.Equal("язык", actual);
		}

		[Fact]
		public void TieBreakPrefersCurrentWindowLayout() {
			var converter = CreateStaticConverter();

			// If active window layout IS German, 'z' is on QWERTY 'y' key -> Russian 'н'
			string actual = converter.ConvertToTarget(
				"zpsr",
				"russian",
				out _,
				["english", "german", "russian"],
				currentLayoutName: "german"
			);
			Assert.Equal("нзык", actual);
		}

		[Fact]
		public void TieBreakUsesWholeTextContextWhenCurrentLayoutUnknown() {
			var converter = CreateStaticConverter();

			// "über" contains 'ü' exclusive to German, resolving ambiguity on "zpsr" in favor of German
			string actual = converter.ConvertToTarget(
				"über zpsr",
				"russian",
				out _,
				["english", "german", "russian"],
				currentLayoutName: null
			);
			Assert.Equal("хиук нзык", actual);
		}

		[Fact]
		public void AmbiguousPunctuationUnchangedWhenTargetEqualsCurrentLayout() {
			var converter = CreateStaticConverter();

			string actual = converter.ConvertToTarget(
				"ghbdtn .",
				"russian",
				out _,
				["english", "russian"],
				currentLayoutName: "russian"
			);
			Assert.Equal("привет .", actual);
		}

		[Fact]
		public void EnglishToGermanConvertsTiedLatinWordWhenCurrentIsEnglish() {
			var converter = CreateStaticConverter();

			string actual = converter.ConvertToTarget(
				"ywei",
				"german",
				out _,
				["english", "german"],
				currentLayoutName: "english"
			);
			Assert.Equal("zwei", actual);
		}

		[Fact]
		public void ValidatesMalformedLayoutDefinitionsAndReportsWarnings() {
			var defs = new List<LayoutDefinition> {
				new() { Name = "", IsBase = true },
				new() { Name = "english", DisplayCode = "EN", IsBase = true, LangIds = [0x0409] },
				new() { Name = "english", DisplayCode = "EN2", LangIds = [0x0409] },
				new() { Name = "secondBase", IsBase = true, BaseChars = "abc", TargetChars = "xy" },
				new() { Name = "orphan", Parent = "missingParent", BaseChars = "a", TargetChars = "b" },
				new() { Name = "cycleA", Parent = "cycleB", BaseChars = "a", TargetChars = "b" },
				new() { Name = "cycleB", Parent = "cycleA", BaseChars = "a", TargetChars = "b" }
			};

			var converter = new LayoutConverterService(defs);

			Assert.Contains("english", converter.AvailableLayouts);
			Assert.Contains("secondBase", converter.AvailableLayouts);
			Assert.DoesNotContain("orphan", converter.AvailableLayouts);
			Assert.DoesNotContain("cycleA", converter.AvailableLayouts);
			Assert.True(converter.LoadWarnings.Count >= 5);
		}

		[Fact]
		public void CorruptYamlFileFallsBackToDefaultsWithWarning() {
			string tmpFile = Path.Combine(Path.GetTempPath(), $"switcher_bad_layouts_{Guid.NewGuid():N}.yaml");
			try {
				File.WriteAllText(tmpFile, "layouts: [[[ invalid yaml");
				var converter = new LayoutConverterService(loadSystemLayouts: false, layoutsPath: tmpFile);

				Assert.NotEmpty(converter.LoadWarnings);
				Assert.Contains("english", converter.AvailableLayouts);
				Assert.Contains("russian", converter.AvailableLayouts);
			} finally {
				if (File.Exists(tmpFile))
					File.Delete(tmpFile);
			}
		}

		[Fact]
		public void SanitizeLayoutLoopRemovesUnknownAndGuaranteesMinimumTwo() {
			var converter = CreateStaticConverter();

			var sanitized = converter.SanitizeLayoutLoop(["nonexistent", "russian", "russian"]);
			Assert.Equal(2, sanitized.Count);
			Assert.Equal("russian", sanitized[0]);
			Assert.All(sanitized, name => Assert.Contains(name, converter.AvailableLayouts));
		}

		[Fact]
		public void DisplayCodesReturnExpectedShortLabels() {
			var converter = CreateStaticConverter();

			Assert.Equal("EN", converter.GetDisplayCode("english"));
			Assert.Equal("RU", converter.GetDisplayCode("russian"));
			Assert.Equal("DE", converter.GetDisplayCode("german"));
			Assert.Equal("UA", converter.GetDisplayCode("ukrainian"));
		}

		[Fact]
		public void ShippedLayoutsYamlLoadsCleanlyWithoutWarnings() {
			string yamlPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "layouts.yaml");
			Assert.True(File.Exists(yamlPath), $"Expected layouts.yaml at {yamlPath}");

			var converter = new LayoutConverterService(loadSystemLayouts: false, layoutsPath: yamlPath);
			Assert.Empty(converter.LoadWarnings);
			Assert.Contains("english", converter.AvailableLayouts);
			Assert.Contains("russian", converter.AvailableLayouts);
			Assert.Contains("german", converter.AvailableLayouts);
			Assert.Contains("ukrainian", converter.AvailableLayouts);

			Assert.Equal("ф/и", converter.ConvertToTarget("a|b", "russian", out _, ["english", "russian"], "english"));
			Assert.Equal("іїє'₴ґҐ", converter.ConvertToTarget("s]'`~\\|", "ukrainian", out _, ["english", "ukrainian"], "english"));
		}

		[Fact]
		public void UkrainianTextConvertsEvenWhenUkrainianIsNotInLayoutLoop() {
			var converter = CreateStaticConverter();

			// User's layoutLoop only contains [english, russian, german], without ukrainian
			string withCurrentUa = converter.ConvertToTarget(
				"огіе еуіештп іщьу ірше акак",
				"english",
				out _,
				["english", "russian", "german"],
				currentLayoutName: "ukrainian"
			);
			Assert.Equal("just testing some shit frfr", withCurrentUa);

			// Even if user already switched Windows layout to english before converting
			string withCurrentEn = converter.ConvertToTarget(
				"огіе еуіештп іщьу ірше акак",
				"english",
				out _,
				["english", "russian", "german"],
				currentLayoutName: "english"
			);
			Assert.Equal("just testing some shit frfr", withCurrentEn);
		}

		[Fact]
		public void DynamicSystemLayoutsLoadWithoutThrowing() {
			var converter = new LayoutConverterService(loadSystemLayouts: true);
			Assert.True(converter.AvailableLayouts.Count() >= 2);

			if (converter.AvailableLayouts.Contains("ukrainian", StringComparer.OrdinalIgnoreCase) &&
				converter.AvailableLayouts.Contains("english", StringComparer.OrdinalIgnoreCase)) {
				string converted = converter.ConvertToTarget(
					"огіе еуіештп іщьу ірше акак",
					"english",
					out _,
					["english", "russian", "german"],
					currentLayoutName: "ukrainian"
				);
				Assert.Equal("just testing some shit frfr", converted);
			}
		}
	}
}
