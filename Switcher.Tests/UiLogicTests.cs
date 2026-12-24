using Switcher.Models;
using Switcher.Services;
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

		[Theory]
		[InlineData("1.2.0+abc123def", "1.0.0.0", "v1.2.0")]
		[InlineData("1.2.0-beta.1", null, "v1.2.0-beta.1")]
		[InlineData("   ", "2.3.4.0", "v2.3.4")]
		[InlineData(null, null, "v1.0.0")]
		public void FormatVersionString_VariousVersionSources_ReturnsExpectedDisplayVersion(
			string? informationalVersion,
			string? assemblyVersionStr,
			string expectedVersion
		) {
			// Given
			Version? assemblyVersion = assemblyVersionStr != null ? Version.Parse(assemblyVersionStr) : null;

			// When
			string actualVersion = MainWindow.FormatVersionString(informationalVersion, assemblyVersion);

			// Then
			Assert.Equal(expectedVersion, actualVersion);
		}

		[Theory]
		[InlineData(SwitchOutcome.Switched, "Switched")]
		[InlineData(SwitchOutcome.NoSelection, "No text selected")]
		[InlineData(SwitchOutcome.CopyTimeout, "Copy timed out")]
		[InlineData(SwitchOutcome.NoChange, "Already in target layout")]
		[InlineData(SwitchOutcome.ExcludedProcess, "Skipped (excluded app)")]
		[InlineData(SwitchOutcome.ElevatedWindow, "Skipped (admin window)")]
		[InlineData(SwitchOutcome.ModifiersTimeout, "Aborted (keys held)")]
		[InlineData(SwitchOutcome.ClipboardBusy, "Clipboard busy")]
		[InlineData(SwitchOutcome.Failed, "Switch failed (see log)")]
		[InlineData(SwitchOutcome.Busy, "Idling...")]
		[InlineData(SwitchOutcome.NoActiveWindow, "Idling...")]
		public void GetStatusTextForOutcome_AllSwitchOutcomes_ReturnsExpectedStatusLabel(
			SwitchOutcome outcome,
			string expectedStatus
		) {
			// When
			string actualStatus = MainWindow.GetStatusTextForOutcome(outcome);

			// Then
			Assert.Equal(expectedStatus, actualStatus);
		}

		[Fact]
		public void EvaluateCapturedMainHotkey_WindowsLayoutHotkey_RejectsWithoutClearingNavKey() {
			// When
			var (actualAccepted, actualClearNav) = MainWindow.EvaluateCapturedMainHotkey(
				[0x5B, 0x20],
				0x09,
				_ => true
			);

			// Then
			Assert.False(actualAccepted);
			Assert.False(actualClearNav);
		}

		[Fact]
		public void EvaluateCapturedMainHotkey_OverlapsExistingNavigationKey_AcceptsAndFlagsNavKeyClear() {
			// Given: main hotkey [LCtrl, Tab] overlaps NavigationKey = Tab
			// When
			var (actualAccepted, actualClearNav) = MainWindow.EvaluateCapturedMainHotkey(
				[0xA2, 0x09],
				0x09,
				_ => false
			);

			// Then
			Assert.True(actualAccepted);
			Assert.True(actualClearNav);
		}

		[Fact]
		public void EvaluateCapturedMainHotkey_ValidNonOverlappingHotkey_AcceptsWithoutClearingNavKey() {
			// When
			var (actualAccepted, actualClearNav) = MainWindow.EvaluateCapturedMainHotkey(
				[0xA2, 0x51],
				0x09,
				_ => false
			);

			// Then
			Assert.True(actualAccepted);
			Assert.False(actualClearNav);
		}

		#endregion

		#region RadialMenuWindow Pure Helpers

		[Theory]
		[InlineData(15, 0, 1.0, true, -1)]  // 15 < 20 (dead zone)
		[InlineData(20, 0, 1.0, false, 1)]  // 20 == 20 (boundary, not dead zone)
		[InlineData(30, 0, 2.0, true, -1)]  // 30px / 2.0 DPI = 15 < 20 (dead zone)
		public void ComputeSliceIndexFromRay_DeadZoneBoundaryAndDpi_ReturnsExpectedDeadZoneState(
			double dx,
			double dy,
			double scaleX,
			bool expectedDeadZone,
			int expectedIndex
		) {
			// When
			int actualIndex = RadialMenuWindow.ComputeSliceIndexFromRay(dx, dy, scaleX, 20, 4, out bool actualDeadZone);

			// Then
			Assert.Equal(expectedDeadZone, actualDeadZone);
			Assert.Equal(expectedIndex, actualIndex);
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

		[Theory]
		[InlineData(-40, 40, 1, 0)]     // Single slice always selects 0
		[InlineData(40, 0, 2, 0)]       // 90 deg in 2-slice (0..180) -> slice 0
		[InlineData(-40, 0, 2, 1)]      // 270 deg in 2-slice (180..360) -> slice 1
		[InlineData(40, -20, 3, 0)]     // ~63 deg in 3-slice (0..120) -> slice 0
		[InlineData(0, 50, 3, 1)]       // 180 deg in 3-slice (120..240) -> slice 1
		[InlineData(-40, -20, 3, 2)]    // ~297 deg in 3-slice (240..360) -> slice 2
		[InlineData(-1e-14, -50, 4, 3)] // Angle rounding to 360.0 -> clamped to count - 1
		public void ComputeSliceIndexFromRay_VariousSliceCountsAndBoundaries_SelectsExpectedSlice(
			double dx,
			double dy,
			int sliceCount,
			int expectedSliceIndex
		) {
			// When
			int actualIndex = RadialMenuWindow.ComputeSliceIndexFromRay(dx, dy, 1.0, 20, sliceCount, out bool actualDeadZone);

			// Then
			Assert.False(actualDeadZone);
			Assert.Equal(expectedSliceIndex, actualIndex);
		}

		[Theory]
		[InlineData(0)]
		[InlineData(-3)]
		public void ComputeSliceIndexFromRay_ZeroOrNegativeSlices_ReturnsDeadZone(int sliceCount) {
			// When
			int actualIndex = RadialMenuWindow.ComputeSliceIndexFromRay(50, 50, 1.0, 20, sliceCount, out bool actualDeadZone);

			// Then
			Assert.True(actualDeadZone);
			Assert.Equal(-1, actualIndex);
		}

		[Theory]
		[InlineData(500, 400, 0, 0, 1920, 1040, 390, 290, 500, 400)]         // Inside work area
		[InlineData(20, 10, 0, 0, 1920, 1040, 0, 0, 110, 110)]               // Top-left clamp
		[InlineData(1910, 1030, 0, 0, 1920, 1040, 1700, 820, 1810, 930)]     // Bottom-right clamp
		[InlineData(-1910, 50, -1920, 0, 0, 1080, -1920, 0, -1810, 110)]     // Secondary monitor negative X
		[InlineData(100, 100, 10, 20, 160, 170, 10, 20, 120, 130)]           // Work area smaller than window
		public void ComputeClampedWindowPosition_VariousMonitorBounds_ClampsAndUpdatesCenter(
			int targetX, int targetY,
			int workLeft, int workTop, int workRight, int workBottom,
			int expectedLeft, int expectedTop, int expectedCenterX, int expectedCenterY
		) {
			// When
			var (actualLeft, actualTop, actualCenterX, actualCenterY) = RadialMenuWindow.ComputeClampedWindowPosition(
				targetX, targetY, winWidthPx: 220, winHeightPx: 220,
				workLeft, workTop, workRight, workBottom
			);

			// Then
			Assert.Equal(expectedLeft, actualLeft);
			Assert.Equal(expectedTop, actualTop);
			Assert.Equal(expectedCenterX, actualCenterX);
			Assert.Equal(expectedCenterY, actualCenterY);
		}

		[Theory]
		[InlineData(100, 100, 107, 100, false)] // 7 px < 8 px threshold
		[InlineData(100, 100, 108, 100, true)]  // 8 px == threshold
		[InlineData(100, 100, 106, 106, true)]  // hypot(6, 6) = 8.48 px >= 8 px
		public void ShouldActivateAnchorCursor_DistanceRelativeToThreshold_ReturnsExpectedActivation(
			int initialX,
			int initialY,
			int currentX,
			int currentY,
			bool expectedActivate
		) {
			// When
			bool actualActivate = RadialMenuWindow.ShouldActivateAnchorCursor(initialX, initialY, currentX, currentY);

			// Then
			Assert.Equal(expectedActivate, actualActivate);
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
		public void PartitionLayouts_ValidLoopWithUnknownUpperCaseAndDuplicates_NormalizesToCanonicalCasingAndDeduplicates() {
			// Given: "RUSSIAN" appears BEFORE lowercase "russian" so canonical casing from availableLayouts is actually tested
			string[] configuredLoop = ["RUSSIAN", "russian", "nonexistent", "GERMAN"];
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
