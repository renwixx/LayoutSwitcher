using Switcher.Models;
using Switcher.Services;
using Switcher.UI;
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

		[Theory]
		[InlineData("0", 150, 0)]
		[InlineData(" 250 ", 150, 250)]
		[InlineData("1500", 150, 1000)]
		[InlineData("-50", 150, 0)]
		[InlineData("abc", 150, 150)]
		[InlineData("", 1200, 1000)]
		[InlineData(null, -5, 0)]
		public void ParseWheelDelayMs_VariousInputs_ReturnsClampedValueOrClampedFallback(
			string? raw,
			int fallback,
			int expectedDelayMs
		) {
			// When
			int actualDelayMs = MainWindow.ParseWheelDelayMs(raw, fallback);

			// Then
			Assert.Equal(expectedDelayMs, actualDelayMs);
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
		[InlineData(0, -50, 0)]   // 0 deg (top, center of slice 0: 315..45)
		[InlineData(50, 0, 1)]    // 90 deg (right, center of slice 1: 45..135)
		[InlineData(0, 50, 2)]    // 180 deg (bottom, center of slice 2: 135..225)
		[InlineData(-50, 0, 3)]   // 270 deg (left, center of slice 3: 225..315)
		[InlineData(20, -40, 0)]  // ~26 deg -> top (slice 0)
		[InlineData(40, 20, 1)]   // ~117 deg -> right (slice 1)
		[InlineData(-20, 40, 2)]  // ~207 deg -> bottom (slice 2)
		[InlineData(-40, -20, 3)] // ~297 deg -> left (slice 3)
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
		[InlineData(0, -40, 2, 0)]      // 0 deg in 2-slice (top half: 270..90) -> slice 0
		[InlineData(0, 40, 2, 1)]       // 180 deg in 2-slice (bottom half: 90..270) -> slice 1
		[InlineData(0, -40, 3, 0)]      // 0 deg in 3-slice (300..60) -> slice 0
		[InlineData(40, 25, 3, 1)]      // ~122 deg in 3-slice (60..180) -> slice 1
		[InlineData(-40, 25, 3, 2)]     // ~238 deg in 3-slice (180..300) -> slice 2
		[InlineData(-1e-14, -50, 4, 0)] // Angle near 360 deg wraps cleanly to top slice 0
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

		[Theory]
		[InlineData(0, -40, "english")] // top half in 2-slice -> slice 0
		[InlineData(0, 40, "russian")]  // bottom half in 2-slice -> slice 1
		[InlineData(10, 0, null)]       // inside innerRadius (20) -> null
		public void ResolveClickSelection_VariousClickCoordinates_ReturnsExpectedLayoutOrNull(
			double dxDip,
			double dyDip,
			string? expectedLayout
		) {
			// Given
			List<RadialMenuItem> items = [new("english", "EN"), new("russian", "RU")];

			// When
			string? actualLayout = RadialMenuWindow.ResolveClickSelection(items, dxDip, dyDip, innerRadius: 20);

			// Then
			Assert.Equal(expectedLayout, actualLayout);
		}

		[Fact]
		public void ResolveClickSelection_EmptyItems_ReturnsNull() {
			// When
			string? actualLayout = RadialMenuWindow.ResolveClickSelection([], 50, 0, innerRadius: 20);

			// Then
			Assert.Null(actualLayout);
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

		#region Language Loop Helpers

		[Fact]
		public void PartitionLayouts_ValidLoopWithUnknownUpperCaseAndDuplicates_NormalizesToCanonicalCasingAndDeduplicates() {
			// Given: "RUSSIAN" appears BEFORE lowercase "russian" so canonical casing from availableLayouts is actually tested
			string[] configuredLoop = ["RUSSIAN", "russian", "nonexistent", "GERMAN"];
			string[] available = ["english", "russian", "german", "ukrainian"];

			// When
			var (actualActive, actualAvailable) = MainWindow.PartitionLayouts(configuredLoop, available);

			// Then
			Assert.Equal(["russian", "german"], actualActive);
			Assert.Equal(["english", "ukrainian"], actualAvailable);
		}

		[Fact]
		public void PartitionLayouts_NullConfiguredLoop_PlacesAllLayoutsInAvailable() {
			// Given
			string[] available = ["english", "russian"];

			// When
			var (actualActive, actualAvailable) = MainWindow.PartitionLayouts(null, available);

			// Then
			Assert.Empty(actualActive);
			Assert.Equal(["english", "russian"], actualAvailable);
		}

		[Fact]
		public void MoveItemUp_MiddleIndex_SwapsWithPreviousAndReturnsNewIndex() {
			// Given
			List<string> items = ["english", "russian", "german"];

			// When
			int actualNewIndex = MainWindow.MoveItemUp(items, 1);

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
			int actualIndex = MainWindow.MoveItemUp(items, index);

			// Then
			Assert.Equal(index, actualIndex);
			Assert.Equal(["english", "russian", "german"], items);
		}

		[Fact]
		public void MoveItemDown_MiddleIndex_SwapsWithNextAndReturnsNewIndex() {
			// Given
			List<string> items = ["english", "russian", "german"];

			// When
			int actualNewIndex = MainWindow.MoveItemDown(items, 1);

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
			int actualIndex = MainWindow.MoveItemDown(items, index);

			// Then
			Assert.Equal(index, actualIndex);
			Assert.Equal(["english", "russian", "german"], items);
		}

		#endregion

		#region Excluded Apps Helpers

		[Fact]
		public void TryAddProcess_ValidRawInputWithExeAndSpaces_NormalizesAddsAndReturnsTrue() {
			// Given
			List<string> items = ["cmd"];

			// When
			bool actualAdded = MainWindow.TryAddProcess(items, "  PowerShell.EXE  ");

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
			bool actualAdded = MainWindow.TryAddProcess(items, rawInput);

			// Then
			Assert.False(actualAdded);
			Assert.Equal(["cmd"], items);
		}

		[Fact]
		public void TryAddProcess_CaseInsensitiveDuplicate_ReturnsFalseWithoutModifyingList() {
			// Given
			List<string> items = ["cmd"];

			// When
			bool actualAdded = MainWindow.TryAddProcess(items, "CMD.exe");

			// Then
			Assert.False(actualAdded);
			Assert.Equal(["cmd"], items);
		}

		[Fact]
		public void ResetToDefaults_CustomList_ReplacesWithDefaultExcludedProcesses() {
			// Given
			List<string> items = ["notepad", "customapp"];

			// When
			MainWindow.ResetToDefaults(items);

			// Then
			Assert.Equal(AppConfig.DefaultExcludedProcesses, items);
		}

		[Fact]
		public void FilterRunningApps_ExcludesConfiguredDeduplicatesAndSortsAlphabetically() {
			// Given
			RunningAppInfo[] running = [
				new("Notepad.exe", "  notes.txt  "),
				new("Code", "MainWindow.xaml"),
				new("code.EXE", "Second Window"),
				new("WT", "Windows Terminal"),
				new("   ", "Empty Proc"),
				new("chrome", "GitHub")
			];
			string[] excluded = ["wt.exe", "CHROME"];

			// When
			List<RunningAppInfo> actualApps = MainWindow.FilterRunningApps(running, excluded);

			// Then
			Assert.Equal(
				[
					new RunningAppInfo("code", "MainWindow.xaml"),
					new RunningAppInfo("notepad", "notes.txt")
				],
				actualApps
			);
		}

		[Theory]
		[InlineData("code", "MainWindow.xaml", "code — MainWindow.xaml")]
		[InlineData("notepad", "   ", "notepad")]
		public void RunningAppInfo_ToString_FormatsWithOrWithoutWindowTitle(
			string processName,
			string title,
			string expectedDisplay
		) {
			// Given
			var info = new RunningAppInfo(processName, title);

			// When
			string actualDisplay = info.ToString();

			// Then
			Assert.Equal(expectedDisplay, actualDisplay);
		}

		#endregion

		#region Localization & Theme Helpers

		[Fact]
		public void Loc_ApplyEnglishAndRussian_TranslatesStringsAndLayoutNames() {
			// Given
			UiLanguage original = Loc.Current;
			try {
				// When
				Loc.Apply("en");
				string actualEn = Loc.T("Settings", "Настройки");
				string actualEnLayout = Loc.FormatLayoutName("russian");

				Loc.Apply("ru");
				string actualRu = Loc.T("Settings", "Настройки");
				string actualRuLayout = Loc.FormatLayoutName("german");
				string actualFallback = Loc.FormatLayoutName("custom layout");

				// Then
				Assert.Equal("Settings", actualEn);
				Assert.Equal("Russian", actualEnLayout);
				Assert.Equal("Настройки", actualRu);
				Assert.Equal("Немецкий", actualRuLayout);
				Assert.Equal("Custom Layout", actualFallback);
			} finally {
				Loc.Apply(original == UiLanguage.Russian ? "ru" : "en");
			}
		}

		[Fact]
		public void Theme_ApplyDarkAndLight_SwitchesModeAndIncrementsRevision() {
			// Given
			bool originalDark = Theme.IsDark;
			try {
				Theme.Apply("dark");
				int darkRev = Theme.Revision;
				Assert.True(Theme.IsDark);

				// When
				Theme.Apply("light");
				int lightRev = Theme.Revision;

				// Then
				Assert.False(Theme.IsDark);
				Assert.True(lightRev > darkRev);
			} finally {
				Theme.Apply(originalDark ? "dark" : "light");
			}
		}

		[Fact]
		public void GetLocalizedStatusForOutcome_RussianLocale_ReturnsLocalizedCopyTimeout() {
			// Given
			UiLanguage original = Loc.Current;
			try {
				Loc.Apply("ru");

				// When
				string actualTimeout = MainWindow.GetLocalizedStatusForOutcome(SwitchOutcome.CopyTimeout);
				string actualSwitched = MainWindow.GetLocalizedStatusForOutcome(SwitchOutcome.Switched);

				// Then
				Assert.Equal("Ничего не скопировано", actualTimeout);
				Assert.Equal("Текст заменён", actualSwitched);
				Assert.Contains("Ctrl+C", MainWindow.GetLocalizedStatusTooltipForOutcome(SwitchOutcome.CopyTimeout));
			} finally {
				Loc.Apply(original == UiLanguage.Russian ? "ru" : "en");
			}
		}

		[Theory]
		[InlineData(161, 340, true)]   // center of bottom buffer pill
		[InlineData(161, 161, false)]  // center of wheel disc
		[InlineData(300, 340, false)]  // flick right outside pill
		[InlineData(161, 420, false)]  // far below pill
		public void IsPointInBufferPill_VariousCanvasCoords_MatchesOnlyExactPillBounds(
			double canvasX,
			double canvasY,
			bool expectedInside
		) {
			// When
			bool actual = RadialMenuWindow.IsPointInBufferPill(canvasX, canvasY);

			// Then
			Assert.Equal(expectedInside, actual);
		}

		[Fact]
		public void ColorPicker_HsvRgbRoundTrip_PreservesColorWithinRounding() {
			// Given
			var original = System.Windows.Media.Color.FromRgb(0x06, 0xB6, 0xD4);

			// When
			ColorPickerControl.RgbToHsv(original, out double h, out double s, out double v);
			var actual = ColorPickerControl.HsvToRgb(h, s, v);

			// Then
			Assert.InRange(Math.Abs(actual.R - original.R), 0, 1);
			Assert.InRange(Math.Abs(actual.G - original.G), 0, 1);
			Assert.InRange(Math.Abs(actual.B - original.B), 0, 1);
		}

		[Theory]
		[InlineData("{\"tag_name\":\"v1.5.0\",\"html_url\":\"https://github.com/renwixx/LayoutSwitcher/releases/tag/v1.5.0\"}", "1.3.0", UpdateCheckStatus.UpdateAvailable, "1.5.0")]
		[InlineData("{\"tag_name\":\"1.3.0\",\"html_url\":\"https://example.com\"}", "1.3.0", UpdateCheckStatus.UpToDate, "1.3.0")]
		[InlineData("{\"tag_name\":\"1.2.1\",\"html_url\":\"https://example.com\"}", "1.3.0", UpdateCheckStatus.UpToDate, "1.2.1")]
		[InlineData("not-json", "1.3.0", UpdateCheckStatus.Error, null)]
		public void UpdateService_ParseLatestRelease_ReturnsExpectedStatus(
			string json,
			string currentVer,
			UpdateCheckStatus expectedStatus,
			string? expectedVersion
		) {
			// When
			var actual = UpdateService.ParseLatestRelease(json, Version.Parse(currentVer));

			// Then
			Assert.Equal(expectedStatus, actual.Status);
			Assert.Equal(expectedVersion, actual.LatestVersion);
		}

		#endregion
	}
}
