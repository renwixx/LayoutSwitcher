using Switcher.Models;
using Switcher.Services;
using Switcher.Tests.TestSupport;
using Xunit;

namespace Switcher.Tests {
	public class TextSwitchServiceTests {
		private static (TextSwitchService Service, FakeTextSwitchPlatform Platform) CreateService(
			LayoutConverterService? converter = null
		) {
			var layoutConverter = converter ?? new LayoutConverterService(LayoutConverterService.GetFallbackDefinitions());
			var platform = new FakeTextSwitchPlatform();
			var service = new TextSwitchService(layoutConverter, platform);
			return (service, platform);
		}

		#region SwitchOutcome Scenarios

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_ValidSelection_ConvertsPastesChangesLayoutAndRestoresClipboard() {
			// Given
			var (service, platform) = CreateService();
			platform.CopiedTextOnCtrlC = "ghbdtn";
			platform.InitialClipboardBackup = "BACKUP_DATA";
			platform.FocusedWindow = new IntPtr(0x2002);
			platform.ForegroundWindow = new IntPtr(0x1001);

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync(
				"russian",
				changeLanguage: true,
				activeLayouts: ["english", "russian"]
			);

			// Then
			Assert.Equal(SwitchOutcome.Switched, actualOutcome);
			Assert.Equal(1, platform.CtrlCCount);
			Assert.Equal(1, platform.CtrlVCount);
			Assert.Equal("привет", platform.LastWrittenClipboardText);
			Assert.Equal("BACKUP_DATA", platform.LastRestoredBackup);
			Assert.Equal(2, platform.PostedLangRequests.Count);
			Assert.Equal(new IntPtr(0x2002), platform.PostedLangRequests[0].Hwnd);
			Assert.Equal(new IntPtr(0x1001), platform.PostedLangRequests[1].Hwnd);
			Assert.Equal(new IntPtr(0x04190419), platform.PostedLangRequests[0].Hkl);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_ChangeLanguageFalse_DoesNotPostLayoutChange() {
			// Given
			var (service, platform) = CreateService();
			platform.CopiedTextOnCtrlC = "ghbdtn";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync(
				"russian",
				changeLanguage: false,
				activeLayouts: ["english", "russian"]
			);

			// Then
			Assert.Equal(SwitchOutcome.Switched, actualOutcome);
			Assert.Empty(platform.PostedLangRequests);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_ConcurrentCallWhileBusy_ReturnsBusyImmediately() {
			// Given
			var (service, platform) = CreateService();
			var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			platform.OnBeforeCtrlC = () => entered.TrySetResult();
			platform.DelayHandler = async (_, _) => {
				if (entered.Task.IsCompleted)
					await gate.Task;
			};

			Task<SwitchOutcome> firstCall = service.SwitchToSpecificLayoutAsync("russian", false, ["english", "russian"]);
			await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));

			// When
			SwitchOutcome actualSecondOutcome = await service.SwitchToSpecificLayoutAsync("russian", false, ["english", "russian"]);

			// Then
			gate.SetResult();
			await firstCall.WaitAsync(TimeSpan.FromSeconds(2));
			Assert.Equal(SwitchOutcome.Busy, actualSecondOutcome);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_ModifiersStayPressedPastTimeout_ReturnsModifiersTimeoutWithoutTouchingClipboard() {
			// Given
			var (service, platform) = CreateService();
			platform.ModifierReleaseTimeoutMs = 20;
			platform.ModifierPressedHandler = () => true;

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", true);

			// Then
			Assert.Equal(SwitchOutcome.ModifiersTimeout, actualOutcome);
			Assert.Equal(0, platform.CtrlCCount);
			Assert.Equal(0, platform.BackupAttempts);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_NoForegroundWindow_ReturnsNoActiveWindow() {
			// Given
			var (service, platform) = CreateService();
			platform.ForegroundWindow = IntPtr.Zero;

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", true);

			// Then
			Assert.Equal(SwitchOutcome.NoActiveWindow, actualOutcome);
			Assert.Equal(0, platform.CtrlCCount);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_ForegroundProcessIsExcluded_ReturnsExcludedProcessWithoutCtrlC() {
			// Given
			var (service, platform) = CreateService();
			platform.ProcessName = "windowsterminal";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync(
				"russian",
				true,
				excludedProcesses: ["CMD.exe", "WindowsTerminal.EXE"]
			);

			// Then
			Assert.Equal(SwitchOutcome.ExcludedProcess, actualOutcome);
			Assert.Equal(0, platform.CtrlCCount);
			Assert.Equal(0, platform.ClearCount);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_TargetProcessElevatedWhileCurrentIsNot_ReturnsElevatedWindow() {
			// Given
			var (service, platform) = CreateService();
			platform.IsCurrentProcessElevated = false;
			platform.TargetProcessElevated = true;

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", true);

			// Then
			Assert.Equal(SwitchOutcome.ElevatedWindow, actualOutcome);
			Assert.Equal(0, platform.CtrlCCount);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_TargetElevatedAndCurrentAlsoElevated_ProceedsWithSwitch() {
			// Given
			var (service, platform) = CreateService();
			platform.IsCurrentProcessElevated = true;
			platform.TargetProcessElevated = true;
			platform.CopiedTextOnCtrlC = "ghbdtn";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", false, ["english", "russian"]);

			// Then
			Assert.Equal(SwitchOutcome.Switched, actualOutcome);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_UiaConfirmsEmptySelection_ReturnsNoSelectionWithoutCtrlC() {
			// Given
			var (service, platform) = CreateService();
			platform.UiaSelection = UiaSelectionState.ConfirmedEmpty;

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", true);

			// Then
			Assert.Equal(SwitchOutcome.NoSelection, actualOutcome);
			Assert.Equal(0, platform.CtrlCCount);
			Assert.Equal(0, platform.BackupAttempts);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_ClipboardBackupFailsAllRetries_ReturnsClipboardBusyWithoutClearing() {
			// Given
			var (service, platform) = CreateService();
			platform.BackupFailCount = 5;

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", true);

			// Then
			Assert.Equal(SwitchOutcome.ClipboardBusy, actualOutcome);
			Assert.Equal(5, platform.BackupAttempts);
			Assert.Equal(0, platform.ClearCount);
			Assert.Equal(0, platform.RestoreAttempts);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_ClipboardClearFailsAllRetries_ReturnsClipboardBusyWithoutRestoring() {
			// Given
			var (service, platform) = CreateService();
			platform.ClearFailCount = 5;

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", true);

			// Then
			Assert.Equal(SwitchOutcome.ClipboardBusy, actualOutcome);
			Assert.Equal(5, platform.ClearCount);
			Assert.Equal(0, platform.RestoreAttempts);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_CopyTimesOutInNormalWindow_ReturnsCopyTimeoutAndRestoresClipboard() {
			// Given
			var (service, platform) = CreateService();
			platform.IncrementClipboardSequenceOnCtrlC = false;
			platform.TargetProcessElevated = false;
			platform.InitialClipboardBackup = "KEEP_ME";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", true, copyTimeoutMs: 100);

			// Then
			Assert.Equal(SwitchOutcome.CopyTimeout, actualOutcome);
			Assert.Equal("KEEP_ME", platform.LastRestoredBackup);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_CopyTimesOutWithUnknownTargetElevation_ReturnsElevatedWindowAndRestoresClipboard() {
			// Given
			var (service, platform) = CreateService();
			platform.IncrementClipboardSequenceOnCtrlC = false;
			platform.IsCurrentProcessElevated = false;
			platform.TargetProcessElevated = null;
			platform.InitialClipboardBackup = "KEEP_ME";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", true, copyTimeoutMs: 100);

			// Then
			Assert.Equal(SwitchOutcome.ElevatedWindow, actualOutcome);
			Assert.Equal("KEEP_ME", platform.LastRestoredBackup);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_ClipboardHasNoTextAfterCopy_ReturnsNoSelectionAndRestoresClipboard() {
			// Given
			var (service, platform) = CreateService();
			platform.CopiedTextOnCtrlC = "";
			platform.InitialClipboardBackup = "KEEP_ME";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", true);

			// Then
			Assert.Equal(SwitchOutcome.NoSelection, actualOutcome);
			Assert.Equal(0, platform.CtrlVCount);
			Assert.Equal("KEEP_ME", platform.LastRestoredBackup);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_SelectedTextAlreadyInTargetLayout_ReturnsNoChangeAndRestoresClipboard() {
			// Given
			var (service, platform) = CreateService();
			platform.CopiedTextOnCtrlC = "привет";
			platform.InitialClipboardBackup = "KEEP_ME";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", true, ["english", "russian"]);

			// Then
			Assert.Equal(SwitchOutcome.NoChange, actualOutcome);
			Assert.Equal(0, platform.CtrlVCount);
			Assert.Equal("KEEP_ME", platform.LastRestoredBackup);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_SetClipboardTextThrowsAllRetries_ReturnsFailedAndStillRestoresBackup() {
			// Given
			var (service, platform) = CreateService();
			platform.CopiedTextOnCtrlC = "ghbdtn";
			platform.SetTextFailCount = 5;
			platform.InitialClipboardBackup = "KEEP_ME";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", true, ["english", "russian"]);

			// Then
			Assert.Equal(SwitchOutcome.Failed, actualOutcome);
			Assert.Equal(5, platform.SetTextAttempts);
			Assert.Equal(0, platform.CtrlVCount);
			Assert.Equal("KEEP_ME", platform.LastRestoredBackup);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_InitialClipboardWasEmpty_SkipsRestoreOnFinish() {
			// Given
			var (service, platform) = CreateService();
			platform.InitialClipboardBackup = null;
			platform.CopiedTextOnCtrlC = "ghbdtn";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", false, ["english", "russian"]);

			// Then
			Assert.Equal(SwitchOutcome.Switched, actualOutcome);
			Assert.Equal(0, platform.RestoreAttempts);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_TransientClipboardLockErrors_RetriesAndSucceeds() {
			// Given: every clipboard operation fails twice before succeeding on attempt 3
			var (service, platform) = CreateService();
			platform.BackupFailCount = 2;
			platform.ClearFailCount = 2;
			platform.GetTextFailCount = 2;
			platform.SetTextFailCount = 2;
			platform.RestoreFailCount = 2;
			platform.OpenClipboardWindowSequence.Enqueue(new IntPtr(0x9999));
			platform.OpenClipboardWindowSequence.Enqueue(IntPtr.Zero);
			platform.CopiedTextOnCtrlC = "ghbdtn";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", false, ["english", "russian"]);

			// Then
			Assert.Equal(SwitchOutcome.Switched, actualOutcome);
			Assert.Equal(3, platform.BackupAttempts);
			Assert.Equal(3, platform.ClearCount);
			Assert.Equal(3, platform.GetTextAttempts);
			Assert.Equal(3, platform.SetTextAttempts);
			Assert.Equal(3, platform.RestoreAttempts);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_RestoreClipboardFailsAllRetries_StillReturnsSwitched() {
			// Given
			var (service, platform) = CreateService();
			platform.CopiedTextOnCtrlC = "ghbdtn";
			platform.RestoreFailCount = 5;

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", false, ["english", "russian"]);

			// Then
			Assert.Equal(SwitchOutcome.Switched, actualOutcome);
			Assert.Equal(5, platform.RestoreAttempts);
		}

		#endregion

		#region Helpers, Layout Resolution & Caret

		[Fact]
		public void GetCurrentLayoutName_NoFocusedWindow_ReturnsNull() {
			// Given
			var (service, platform) = CreateService();
			platform.FocusedWindow = IntPtr.Zero;

			// When
			string? actualLayout = service.GetCurrentLayoutName();

			// Then
			Assert.Null(actualLayout);
		}

		[Fact]
		public void GetCurrentLayoutName_FocusedWindowHasRussianHkl_ReturnsRussian() {
			// Given
			var (service, platform) = CreateService();
			platform.CurrentThreadKeyboardLayout = new IntPtr(0x04190419);

			// When
			string? actualLayout = service.GetCurrentLayoutName();

			// Then
			Assert.Equal("russian", actualLayout);
		}

		[Fact]
		public void TryGetCaretScreenPosition_DelegatesToPlatformAndReturnsCoordinates() {
			// Given
			var (service, platform) = CreateService();
			platform.CaretAvailable = true;
			platform.CaretPosition = (420, 310);

			// When
			bool actualFound = service.TryGetCaretScreenPosition(out int actualX, out int actualY);

			// Then
			Assert.True(actualFound);
			Assert.Equal(420, actualX);
			Assert.Equal(310, actualY);
		}

		[Fact]
		public void IsProcessExcluded_NullList_ReturnsFalse() {
			// When
			bool actualExcluded = TextSwitchService.IsProcessExcluded("cmd", null);

			// Then
			Assert.False(actualExcluded);
		}

		[Fact]
		public void IsProcessExcluded_MatchingEntryWithExeAndDifferentCase_ReturnsTrue() {
			// When
			bool actualExcluded = TextSwitchService.IsProcessExcluded("pwsh", ["CMD.exe", "  PWSH.EXE "]);

			// Then
			Assert.True(actualExcluded);
		}

		[Fact]
		public void ResolveHkl_ExactLangIdMatchPresent_ReturnsExactHkl() {
			// Given
			var (service, platform) = CreateService();
			platform.InstalledHkls = [new IntPtr(0x08090809), new IntPtr(0x04090409)];

			// When
			IntPtr actualHkl = service.ResolveHkl(0x0409);

			// Then
			Assert.Equal(new IntPtr(0x04090409), actualHkl);
		}

		[Fact]
		public void ResolveHkl_OnlyPrimaryLangIdMatches_ReturnsPrimaryMatchHkl() {
			// Given
			var (service, platform) = CreateService();
			platform.InstalledHkls = [new IntPtr(0x08090809)];

			// When
			IntPtr actualHkl = service.ResolveHkl(0x0409);

			// Then
			Assert.Equal(new IntPtr(0x08090809), actualHkl);
		}

		[Fact]
		public void ResolveHkl_EmptyInstalledList_ReturnsZero() {
			// Given
			var (service, platform) = CreateService();
			platform.InstalledHkls = [];

			// When
			IntPtr actualHkl = service.ResolveHkl(0x0409);

			// Then
			Assert.Equal(IntPtr.Zero, actualHkl);
		}

		[Fact]
		public void ResolveHkl_NoMatchingLanguage_ReturnsZero() {
			// Given
			var (service, platform) = CreateService();
			platform.InstalledHkls = [new IntPtr(0x04090409)];

			// When
			IntPtr actualHkl = service.ResolveHkl(0x0419);

			// Then
			Assert.Equal(IntPtr.Zero, actualHkl);
		}

		[Fact]
		public void ChangeKeyboardLayout_PreferredHklProvided_UsesPreferredHklWithoutFallback() {
			// Given
			var (service, platform) = CreateService();
			var preferredHkl = new IntPtr(0xF0020409);
			var targetWindow = new IntPtr(0x1001);
			platform.FocusedWindow = targetWindow;
			platform.InstalledHkls = [];

			// When
			service.ChangeKeyboardLayout(targetWindow, 0x0409, preferredHkl);

			// Then: focused == target -> single PostMessage with preferredHkl
			var posted = Assert.Single(platform.PostedLangRequests);
			Assert.Equal(targetWindow, posted.Hwnd);
			Assert.Equal(preferredHkl, posted.Hkl);
		}

		[Fact]
		public void ChangeKeyboardLayout_NoPreferredHklAndUnresolvedLangId_PostsNothing() {
			// Given
			var (service, platform) = CreateService();
			platform.InstalledHkls = [];

			// When
			service.ChangeKeyboardLayout(new IntPtr(0x1001), 0x0419, IntPtr.Zero);

			// Then
			Assert.Empty(platform.PostedLangRequests);
		}

		#endregion
	}
}
