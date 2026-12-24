using Xunit;

namespace Switcher.Tests {
	public class UiLogicTests {
		#region MainWindow.BuildOrderedLayouts

		[Fact]
		public void BuildOrderedLayouts_CurrentLayoutFoundInMiddle_RotatesSoNextLayoutIsFirst() {
			// Given
			List<string> loop = ["english", "russian", "german", "ukrainian"];

			// When
			List<string> actualOrdered = MainWindow.BuildOrderedLayouts(loop, "RUSSIAN");

			// Then
			Assert.Equal(["german", "ukrainian", "english", "russian"], actualOrdered);
		}

		[Fact]
		public void BuildOrderedLayouts_CurrentLayoutIsLast_WrapsFirstLayoutToFront() {
			// Given
			List<string> loop = ["english", "russian"];

			// When
			List<string> actualOrdered = MainWindow.BuildOrderedLayouts(loop, "russian");

			// Then
			Assert.Equal(["english", "russian"], actualOrdered);
		}

		[Fact]
		public void BuildOrderedLayouts_CurrentLayoutNullOrNotInLoop_PreservesOriginalOrder() {
			// Given
			List<string> loop = ["english", "russian", "german"];

			// When
			List<string> actualWithNull = MainWindow.BuildOrderedLayouts(loop, null);
			List<string> actualWithUnknown = MainWindow.BuildOrderedLayouts(loop, "ukrainian");

			// Then
			Assert.Equal(["english", "russian", "german"], actualWithNull);
			Assert.Equal(["english", "russian", "german"], actualWithUnknown);
		}

		#endregion

		#region MainWindow.FormatVersionString

		[Fact]
		public void FormatVersionString_InformationalVersionWithMetadataHash_StripsPlusSuffix() {
			// When
			string actualVersion = MainWindow.FormatVersionString("1.2.0+abc123def", new Version(1, 0, 0, 0));

			// Then
			Assert.Equal("v1.2.0", actualVersion);
		}

		[Fact]
		public void FormatVersionString_InformationalVersionWithoutPlus_PrependsV() {
			// When
			string actualVersion = MainWindow.FormatVersionString("1.2.0-beta.1", null);

			// Then
			Assert.Equal("v1.2.0-beta.1", actualVersion);
		}

		[Fact]
		public void FormatVersionString_EmptyInformationalVersion_UsesAssemblyVersion() {
			// When
			string actualVersion = MainWindow.FormatVersionString("   ", new Version(2, 3, 4, 0));

			// Then
			Assert.Equal("v2.3.4", actualVersion);
		}

		[Fact]
		public void FormatVersionString_BothVersionsMissing_ReturnsFallbackV100() {
			// When
			string actualVersion = MainWindow.FormatVersionString(null, null);

			// Then
			Assert.Equal("v1.0.0", actualVersion);
		}

		#endregion

		#region RadialMenuWindow Pure Helpers

		[Fact]
		public void ComputeSliceIndexFromRay_InsideDeadZone_ReturnsNegativeOneAndSetsDeadZoneFlag() {
			// Given: distance = 15 / 1.0 = 15 < innerRadius 20
			// When
			int actualIndex = RadialMenuWindow.ComputeSliceIndexFromRay(15, 0, 1.0, 20, 4, out bool actualDeadZone);

			// Then
			Assert.True(actualDeadZone);
			Assert.Equal(-1, actualIndex);
		}

		[Fact]
		public void ComputeSliceIndexFromRay_ScaledDpiInsideDeadZone_AccountsForDpiScale() {
			// Given: physical distance = 30px at 200% DPI -> 15 DIP < innerRadius 20
			// When
			int actualIndex = RadialMenuWindow.ComputeSliceIndexFromRay(30, 0, 2.0, 20, 4, out bool actualDeadZone);

			// Then
			Assert.True(actualDeadZone);
			Assert.Equal(-1, actualIndex);
		}

		[Theory]
		[InlineData(20, -40, 0)]  // Top-right (0..90 deg) -> slice 0
		[InlineData(40, 20, 1)]   // Bottom-right (90..180 deg) -> slice 1
		[InlineData(-20, 40, 2)]  // Bottom-left (180..270 deg) -> slice 2
		[InlineData(-40, -20, 3)] // Top-left (270..360 deg) -> slice 3
		public void ComputeSliceIndexFromRay_FourSlicesOutsideDeadZone_SelectsExpectedQuadrant(
			double dx,
			double dy,
			int expectedSliceIndex
		) {
			// When
			int actualIndex = RadialMenuWindow.ComputeSliceIndexFromRay(dx, dy, 1.0, 20, 4, out bool actualDeadZone);

			// Then
			Assert.False(actualDeadZone);
			Assert.Equal(expectedSliceIndex, actualIndex);
		}

		[Fact]
		public void ComputeSliceIndexFromRay_ZeroSlices_ReturnsDeadZone() {
			// When
			int actualIndex = RadialMenuWindow.ComputeSliceIndexFromRay(50, 50, 1.0, 20, 0, out bool actualDeadZone);

			// Then
			Assert.True(actualDeadZone);
			Assert.Equal(-1, actualIndex);
		}

		[Theory]
		[InlineData(-1, 3, 0)]
		[InlineData(0, 3, 1)]
		[InlineData(1, 3, 2)]
		[InlineData(2, 3, 0)]
		[InlineData(0, 0, -1)]
		public void ComputeNextItemIndex_ValidAndBoundaryIndices_WrapsAroundCount(
			int currentIndex,
			int count,
			int expectedNextIndex
		) {
			// When
			int actualNextIndex = RadialMenuWindow.ComputeNextItemIndex(currentIndex, count);

			// Then
			Assert.Equal(expectedNextIndex, actualNextIndex);
		}

		[Fact]
		public void ItemsEqual_IdenticalLists_ReturnsTrue() {
			// Given
			List<RadialMenuItem> left = [new("english", "EN"), new("russian", "RU")];
			List<RadialMenuItem> right = [new("english", "EN"), new("russian", "RU")];

			// When
			bool actualEqual = RadialMenuWindow.ItemsEqual(left, right);

			// Then
			Assert.True(actualEqual);
		}

		[Fact]
		public void ItemsEqual_DifferentLengthOrDifferentDisplayCode_ReturnsFalse() {
			// Given
			List<RadialMenuItem> baseList = [new("english", "EN"), new("russian", "RU")];
			List<RadialMenuItem> shorterList = [new("english", "EN")];
			List<RadialMenuItem> renamedCodeList = [new("english", "US"), new("russian", "RU")];

			// When
			bool actualDiffLength = RadialMenuWindow.ItemsEqual(baseList, shorterList);
			bool actualDiffCode = RadialMenuWindow.ItemsEqual(baseList, renamedCodeList);

			// Then
			Assert.False(actualDiffLength);
			Assert.False(actualDiffCode);
		}

		#endregion
	}
}
