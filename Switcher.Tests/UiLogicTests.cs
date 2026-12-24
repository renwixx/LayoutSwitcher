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

		[Theory]
		[InlineData(40, 0, 2, 0)]   // 90 deg in 2-slice (0..180) -> slice 0
		[InlineData(-40, 0, 2, 1)]  // 270 deg in 2-slice (180..360) -> slice 1
		[InlineData(40, -20, 3, 0)] // ~63 deg in 3-slice (0..120) -> slice 0
		[InlineData(0, 50, 3, 1)]   // 180 deg in 3-slice (120..240) -> slice 1
		[InlineData(-40, -20, 3, 2)] // ~297 deg in 3-slice (240..360) -> slice 2
		public void ComputeSliceIndexFromRay_TwoAndThreeSlices_SelectsExpectedSlice(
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

		[Fact]
		public void ComputeSliceIndexFromRay_AngleRoundingTo360Degrees_ClampsToLastSliceIndex() {
			// Given: Atan2(-50, -1e-14)*180/PI + 90 is ~ -1.14e-14 (< 0), so + 360.0 rounds to exact 360.0 -> index == 4 -> clamped to 3
			// When
			int actualIndex = RadialMenuWindow.ComputeSliceIndexFromRay(-1e-14, -50, 1.0, 20, 4, out bool actualDeadZone);

			// Then
			Assert.False(actualDeadZone);
			Assert.Equal(3, actualIndex);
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

		[Fact]
		public void ComputeClampedWindowPosition_TargetInsideMonitorWorkArea_CentersWindowAtTarget() {
			// When
			var (actualLeft, actualTop, actualCenterX, actualCenterY) = RadialMenuWindow.ComputeClampedWindowPosition(
				targetX: 500, targetY: 400, winWidthPx: 220, winHeightPx: 220,
				workLeft: 0, workTop: 0, workRight: 1920, workBottom: 1040
			);

			// Then
			Assert.Equal(390, actualLeft);
			Assert.Equal(290, actualTop);
			Assert.Equal(500, actualCenterX);
			Assert.Equal(400, actualCenterY);
		}

		[Fact]
		public void ComputeClampedWindowPosition_TargetNearTopLeftEdge_ClampsToWorkAreaOriginAndUpdatesCenter() {
			// When
			var (actualLeft, actualTop, actualCenterX, actualCenterY) = RadialMenuWindow.ComputeClampedWindowPosition(
				targetX: 20, targetY: 10, winWidthPx: 220, winHeightPx: 220,
				workLeft: 0, workTop: 0, workRight: 1920, workBottom: 1040
			);

			// Then
			Assert.Equal(0, actualLeft);
			Assert.Equal(0, actualTop);
			Assert.Equal(110, actualCenterX);
			Assert.Equal(110, actualCenterY);
		}

		[Fact]
		public void ComputeClampedWindowPosition_TargetNearBottomRightEdge_ClampsInsideWorkAreaAndUpdatesCenter() {
			// When
			var (actualLeft, actualTop, actualCenterX, actualCenterY) = RadialMenuWindow.ComputeClampedWindowPosition(
				targetX: 1910, targetY: 1030, winWidthPx: 220, winHeightPx: 220,
				workLeft: 0, workTop: 0, workRight: 1920, workBottom: 1040
			);

			// Then
			Assert.Equal(1700, actualLeft);
			Assert.Equal(820, actualTop);
			Assert.Equal(1810, actualCenterX);
			Assert.Equal(930, actualCenterY);
		}

		[Fact]
		public void ComputeClampedWindowPosition_SecondaryMonitorWithNegativeCoordinates_ClampsWithinMonitorWorkArea() {
			// Given: secondary monitor to the left of primary with x in [-1920, 0)
			// When
			var (actualLeft, actualTop, actualCenterX, actualCenterY) = RadialMenuWindow.ComputeClampedWindowPosition(
				targetX: -1910, targetY: 50, winWidthPx: 220, winHeightPx: 220,
				workLeft: -1920, workTop: 0, workRight: 0, workBottom: 1080
			);

			// Then
			Assert.Equal(-1920, actualLeft);
			Assert.Equal(0, actualTop);
			Assert.Equal(-1810, actualCenterX);
			Assert.Equal(110, actualCenterY);
		}

		[Fact]
		public void ComputeClampedWindowPosition_WorkAreaSmallerThanWindow_PinsToWorkAreaOrigin() {
			// Given: work area 150x150 smaller than 220x220 window -> maxLeft = workLeft, maxTop = workTop
			// When
			var (actualLeft, actualTop, actualCenterX, actualCenterY) = RadialMenuWindow.ComputeClampedWindowPosition(
				targetX: 100, targetY: 100, winWidthPx: 220, winHeightPx: 220,
				workLeft: 10, workTop: 20, workRight: 160, workBottom: 170
			);

			// Then
			Assert.Equal(10, actualLeft);
			Assert.Equal(20, actualTop);
			Assert.Equal(120, actualCenterX);
			Assert.Equal(130, actualCenterY);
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
