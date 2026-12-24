using Switcher.Models;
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

		[Fact]
		public void BuildOrderedLayouts_EmptyLoop_ReturnsEmptyList() {
			// When
			List<string> actualOrdered = MainWindow.BuildOrderedLayouts([], "english");

			// Then
			Assert.Empty(actualOrdered);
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
			// When
			int actualIndex = RadialMenuWindow.ComputeSliceIndexFromRay(15, 0, 1.0, 20, 4, out bool actualDeadZone);

			// Then
			Assert.True(actualDeadZone);
			Assert.Equal(-1, actualIndex);
		}

		[Fact]
		public void ComputeSliceIndexFromRay_ExactlyOnInnerRadiusBoundary_IsNotDeadZone() {
			// Given: distance = 20 == innerRadius 20 -> not < innerRadius
			// When
			int actualIndex = RadialMenuWindow.ComputeSliceIndexFromRay(20, 0, 1.0, 20, 4, out bool actualDeadZone);

			// Then
			Assert.False(actualDeadZone);
			Assert.Equal(1, actualIndex);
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
		[InlineData(0.0)]
		[InlineData(-1.5)]
		public void ComputeSliceIndexFromRay_NonPositiveDpiScale_FallsBackToScaleOne(double invalidScaleX) {
			// Given: distance 25 >= innerRadius 20 when scale falls back to 1.0
			// When
			int actualIndex = RadialMenuWindow.ComputeSliceIndexFromRay(25, 0, invalidScaleX, 20, 4, out bool actualDeadZone);

			// Then
			Assert.False(actualDeadZone);
			Assert.Equal(1, actualIndex);
		}

		[Theory]
		[InlineData(0, -50, 0)]  // 0 deg (top)
		[InlineData(50, 0, 1)]   // 90 deg (right)
		[InlineData(0, 50, 2)]   // 180 deg (bottom)
		[InlineData(-50, 0, 3)]  // 270 deg (left)
		[InlineData(20, -40, 0)] // Top-right
		[InlineData(40, 20, 1)]  // Bottom-right
		[InlineData(-20, 40, 2)] // Bottom-left
		[InlineData(-40, -20, 3)] // Top-left
		public void ComputeSliceIndexFromRay_FourSlicesAxialAndDiagonalAngles_SelectsExpectedQuadrant(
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
		public void ComputeSliceIndexFromRay_SingleSlice_AlwaysSelectsIndexZero() {
			// When
			int actualIndex = RadialMenuWindow.ComputeSliceIndexFromRay(-40, 40, 1.0, 20, 1, out bool actualDeadZone);

			// Then
			Assert.False(actualDeadZone);
			Assert.Equal(0, actualIndex);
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
		[InlineData(-5, 3, 0)]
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
		public void ItemsEqual_BothEmptyLists_ReturnsTrue() {
			// When
			bool actualEqual = RadialMenuWindow.ItemsEqual([], []);

			// Then
			Assert.True(actualEqual);
		}

		[Fact]
		public void ItemsEqual_DifferentLengthNameOrDisplayCode_ReturnsFalse() {
			// Given
			List<RadialMenuItem> baseList = [new("english", "EN"), new("russian", "RU")];
			List<RadialMenuItem> shorterList = [new("english", "EN")];
			List<RadialMenuItem> differentCodeList = [new("english", "US"), new("russian", "RU")];
			List<RadialMenuItem> differentNameList = [new("english-uk", "EN"), new("russian", "RU")];

			// When
			bool actualDiffLength = RadialMenuWindow.ItemsEqual(baseList, shorterList);
			bool actualDiffCode = RadialMenuWindow.ItemsEqual(baseList, differentCodeList);
			bool actualDiffName = RadialMenuWindow.ItemsEqual(baseList, differentNameList);

			// Then
			Assert.False(actualDiffLength);
			Assert.False(actualDiffCode);
			Assert.False(actualDiffName);
		}

		#endregion

		#region LanguageSettingsWindow Pure Helpers

		[Fact]
		public void PartitionLayouts_ValidLoopWithUnknownAndDuplicates_SeparatesActiveAndRemainingAvailable() {
			// Given
			string[] configuredLoop = ["russian", "RUSSIAN", "nonexistent", "german"];
			string[] available = ["english", "russian", "german", "ukrainian"];

			// When
			var (actualActive, actualAvailable) = LanguageSettingsWindow.PartitionLayouts(configuredLoop, available);

			// Then
			Assert.Equal(["russian", "german"], actualActive);
			Assert.Equal(["english", "ukrainian"], actualAvailable);
		}

		[Fact]
		public void PartitionLayouts_NullConfiguredLoop_PlacesAllLayoutsInAvailable() {
			// Given
			string[] available = ["english", "russian"];

			// When
			var (actualActive, actualAvailable) = LanguageSettingsWindow.PartitionLayouts(null, available);

			// Then
			Assert.Empty(actualActive);
			Assert.Equal(["english", "russian"], actualAvailable);
		}

		[Fact]
		public void MoveItemUp_MiddleIndex_SwapsWithPreviousAndReturnsNewIndex() {
			// Given
			List<string> items = ["english", "russian", "german"];

			// When
			int actualNewIndex = LanguageSettingsWindow.MoveItemUp(items, 1);

			// Then
			Assert.Equal(0, actualNewIndex);
			Assert.Equal(["russian", "english", "german"], items);
		}

		[Theory]
		[InlineData(0)]
		[InlineData(-1)]
		[InlineData(3)]
		public void MoveItemUp_BoundaryOrInvalidIndex_LeavesListUnchanged(int index) {
			// Given
			List<string> items = ["english", "russian", "german"];

			// When
			int actualIndex = LanguageSettingsWindow.MoveItemUp(items, index);

			// Then
			Assert.Equal(index, actualIndex);
			Assert.Equal(["english", "russian", "german"], items);
		}

		[Fact]
		public void MoveItemDown_MiddleIndex_SwapsWithNextAndReturnsNewIndex() {
			// Given
			List<string> items = ["english", "russian", "german"];

			// When
			int actualNewIndex = LanguageSettingsWindow.MoveItemDown(items, 1);

			// Then
			Assert.Equal(2, actualNewIndex);
			Assert.Equal(["english", "german", "russian"], items);
		}

		[Theory]
		[InlineData(2)]
		[InlineData(-1)]
		[InlineData(5)]
		public void MoveItemDown_LastOrInvalidIndex_LeavesListUnchanged(int index) {
			// Given
			List<string> items = ["english", "russian", "german"];

			// When
			int actualIndex = LanguageSettingsWindow.MoveItemDown(items, index);

			// Then
			Assert.Equal(index, actualIndex);
			Assert.Equal(["english", "russian", "german"], items);
		}

		#endregion

		#region ExcludedAppsWindow Pure Helpers

		[Fact]
		public void TryAddProcess_ValidRawInputWithExeAndSpaces_NormalizesAddsAndReturnsTrue() {
			// Given
			List<string> items = ["cmd"];

			// When
			bool actualAdded = ExcludedAppsWindow.TryAddProcess(items, "  PowerShell.EXE  ");

			// Then
			Assert.True(actualAdded);
			Assert.Equal(["cmd", "powershell"], items);
		}

		[Theory]
		[InlineData("")]
		[InlineData("   ")]
		[InlineData(".exe")]
		public void TryAddProcess_BlankOrExtensionOnlyInput_ReturnsFalseWithoutModifyingList(string rawInput) {
			// Given
			List<string> items = ["cmd"];

			// When
			bool actualAdded = ExcludedAppsWindow.TryAddProcess(items, rawInput);

			// Then
			Assert.False(actualAdded);
			Assert.Equal(["cmd"], items);
		}

		[Fact]
		public void TryAddProcess_CaseInsensitiveDuplicate_ReturnsFalseWithoutModifyingList() {
			// Given
			List<string> items = ["cmd"];

			// When
			bool actualAdded = ExcludedAppsWindow.TryAddProcess(items, "CMD.exe");

			// Then
			Assert.False(actualAdded);
			Assert.Equal(["cmd"], items);
		}

		[Fact]
		public void ResetToDefaults_CustomList_ReplacesWithDefaultExcludedProcesses() {
			// Given
			List<string> items = ["notepad", "customapp"];

			// When
			ExcludedAppsWindow.ResetToDefaults(items);

			// Then
			Assert.Equal(AppConfig.DefaultExcludedProcesses, items);
		}

		#endregion
	}
}
