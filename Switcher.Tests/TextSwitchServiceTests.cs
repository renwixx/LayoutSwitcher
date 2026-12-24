using Switcher.Models;
using Switcher.Services;
using Switcher.Tests.TestSupport;
using System.IO;
using System.Windows;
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
		public async Task SwitchToSpecificLayoutAsync_ConcurrentCallWhileBusy_ReturnsBusyAndReleasesLockAfterCompletion() {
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

			// When: second call hits busy lock, first finishes, third call runs after lock released
			SwitchOutcome actualSecondOutcome = await service.SwitchToSpecificLayoutAsync("russian", false, ["english", "russian"]);
			gate.SetResult();
			SwitchOutcome actualFirstOutcome = await firstCall.WaitAsync(TimeSpan.FromSeconds(2));
			SwitchOutcome actualThirdOutcome = await service.SwitchToSpecificLayoutAsync("russian", false, ["english", "russian"]);

			// Then
			Assert.Equal(SwitchOutcome.Busy, actualSecondOutcome);
			Assert.Equal(SwitchOutcome.Switched, actualFirstOutcome);
			Assert.Equal(SwitchOutcome.Switched, actualThirdOutcome);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_ModifiersPressedThenReleased_WaitsAndCompletesSwitch() {
			// Given: modifiers stay pressed for 2 polls, then release on poll 3
			var (service, platform) = CreateService();
			int pollCount = 0;
			platform.ModifierPressedHandler = () => ++pollCount <= 2;
			platform.CopiedTextOnCtrlC = "ghbdtn";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", false, ["english", "russian"]);

			// Then
			Assert.Equal(SwitchOutcome.Switched, actualOutcome);
			Assert.Equal(3, pollCount);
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
		public async Task SwitchToSpecificLayoutAsync_ProcessNameNull_ProceedsWithoutExcluding() {
			// Given
			var (service, platform) = CreateService();
			platform.ProcessName = null;
			platform.CopiedTextOnCtrlC = "ghbdtn";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync(
				"russian",
				false,
				["english", "russian"],
				excludedProcesses: ["cmd", "wt"]
			);

			// Then
			Assert.Equal(SwitchOutcome.Switched, actualOutcome);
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
		public async Task SwitchToSpecificLayoutAsync_CopyTimesOutWithUnknownElevationWhenCurrentElevated_ReturnsCopyTimeout() {
			// Given
			var (service, platform) = CreateService();
			platform.IncrementClipboardSequenceOnCtrlC = false;
			platform.IsCurrentProcessElevated = true;
			platform.TargetProcessElevated = null;
			platform.InitialClipboardBackup = "KEEP_ME";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", true, copyTimeoutMs: 100);

			// Then
			Assert.Equal(SwitchOutcome.CopyTimeout, actualOutcome);
			Assert.Equal("KEEP_ME", platform.LastRestoredBackup);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_ClipboardHasNoTextAfterCopy_RetriesFiveTimesReturnsNoSelectionAndRestoresClipboard() {
			// Given
			var (service, platform) = CreateService();
			platform.CopiedTextOnCtrlC = "";
			platform.InitialClipboardBackup = "KEEP_ME";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", true);

			// Then
			Assert.Equal(SwitchOutcome.NoSelection, actualOutcome);
			Assert.Equal(5, platform.ContainsTextAttempts);
			Assert.Equal(0, platform.CtrlVCount);
			Assert.Equal("KEEP_ME", platform.LastRestoredBackup);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_UiaConfirmsHasSelection_ProceedsAndSwitches() {
			// Given
			var (service, platform) = CreateService();
			platform.UiaSelection = UiaSelectionState.HasSelection;
			platform.CopiedTextOnCtrlC = "ghbdtn";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", false, ["english", "russian"]);

			// Then
			Assert.Equal(SwitchOutcome.Switched, actualOutcome);
			Assert.Equal("привет", platform.LastWrittenClipboardText);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_ExceptionThrownBeforeClipboardTouched_ReturnsFailedSkipsRestoreAndReleasesLock() {
			// Given: UIA check throws before clipboard backup/clear
			var (service, platform) = CreateService();
			platform.CheckSelectionException = new InvalidOperationException("UIA COM crash");
			platform.InitialClipboardBackup = "UNTOUCHED";

			// When
			SwitchOutcome actualFirstOutcome = await service.SwitchToSpecificLayoutAsync("russian", false, ["english", "russian"]);
			int actualRestoreAttemptsAfterFailure = platform.RestoreAttempts;

			platform.CheckSelectionException = null;
			SwitchOutcome actualSecondOutcome = await service.SwitchToSpecificLayoutAsync("russian", false, ["english", "russian"]);

			// Then
			Assert.Equal(SwitchOutcome.Failed, actualFirstOutcome);
			Assert.Equal(0, actualRestoreAttemptsAfterFailure);
			Assert.Equal(SwitchOutcome.Switched, actualSecondOutcome);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_WindowLayoutResolvesAmbiguousText_PassesCurrentLayoutToConverter() {
			// Given: active window is German (0x0407); "zpsr" converts from German -> "нзык" (English would yield "язык")
			var (service, platform) = CreateService();
			platform.CurrentThreadKeyboardLayout = new IntPtr(0x04070407);
			platform.CopiedTextOnCtrlC = "zpsr";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync(
				"russian",
				false,
				["english", "german", "russian"]
			);

			// Then
			Assert.Equal(SwitchOutcome.Switched, actualOutcome);
			Assert.Equal("нзык", platform.LastWrittenClipboardText);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_DynamicTargetHklPresent_PostsDynamicHklDirectly() {
			// Given: dynamic layout has exact HKL bound while InstalledHkls is empty (proving targetHkl was used directly)
			var customHkl = new IntPtr(0xF0990409);
			var provider = new FakeSystemLayoutProvider()
				.AddLayout(customHkl, FakeSystemLayoutProvider.CreateAsciiIdentityMap(('a', 'ж')));
			var converter = new LayoutConverterService(
				[
					new() { Name = "english", IsBase = true, LangIds = [0x0409] },
					new() { Name = "russian", LangIds = [0x0419], BaseChars = "a", TargetChars = "ф" }
				],
				provider
			);
			var (service, platform) = CreateService(converter);
			platform.CopiedTextOnCtrlC = "ф";
			platform.InstalledHkls = [];
			platform.FocusedWindow = platform.ForegroundWindow;

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("english", changeLanguage: true, ["english", "russian"]);

			// Then
			Assert.Equal(SwitchOutcome.Switched, actualOutcome);
			var posted = Assert.Single(platform.PostedLangRequests);
			Assert.Equal(customHkl, posted.Hkl);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_DelayedClipboardSequenceChange_PollsMultipleTicksAndStabilizes() {
			// Given: sequence updates on poll #3 after SendCtrlC
			var (service, platform) = CreateService();
			platform.DelayClipboardChangeByPolls = 2;
			platform.CopiedTextOnCtrlC = "ghbdtn";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", false, ["english", "russian"]);

			// Then: 1 initial read + 3 poll reads = 4 reads; WaitForClipboardChangeAsync adds 3 poll delays + 10ms settle delay = 4 delays of 10ms
			Assert.Equal(SwitchOutcome.Switched, actualOutcome);
			Assert.Equal(4, platform.ClipboardSequenceReads);
			Assert.Equal(4, platform.RecordedDelays.Count(d => d == 10));
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_ContainsTextThrowsThenReturnsFalseThenTrue_RetriesAndSwitches() {
			// Given: attempt 1 throws, attempt 2 returns false, attempt 3 returns true
			var (service, platform) = CreateService();
			platform.ContainsTextFailCount = 1;
			platform.ContainsTextFalseCount = 1;
			platform.CopiedTextOnCtrlC = "ghbdtn";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", false, ["english", "russian"]);

			// Then
			Assert.Equal(SwitchOutcome.Switched, actualOutcome);
			Assert.Equal(3, platform.ContainsTextAttempts);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_GetClipboardTextThrowsAllRetries_ReturnsNoSelectionAndRestoresBackup() {
			// Given: clipboard contains text, but GetClipboardText throws on all 5 retries
			var (service, platform) = CreateService();
			platform.CopiedTextOnCtrlC = "ghbdtn";
			platform.GetTextFailCount = 5;
			platform.InitialClipboardBackup = "KEEP_ME";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", false, ["english", "russian"]);

			// Then
			Assert.Equal(SwitchOutcome.NoSelection, actualOutcome);
			Assert.Equal(5, platform.GetTextAttempts);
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
		public async Task SwitchToSpecificLayoutAsync_AfterFailedSwitch_ReleasesLockForNextCall() {
			// Given
			var (service, platform) = CreateService();
			platform.CopiedTextOnCtrlC = "ghbdtn";
			platform.SetTextFailCount = 5;
			SwitchOutcome firstOutcome = await service.SwitchToSpecificLayoutAsync("russian", false, ["english", "russian"]);
			Assert.Equal(SwitchOutcome.Failed, firstOutcome);

			// When: fix failure condition and invoke again
			platform.SetTextFailCount = 0;
			SwitchOutcome actualSecondOutcome = await service.SwitchToSpecificLayoutAsync("russian", false, ["english", "russian"]);

			// Then
			Assert.Equal(SwitchOutcome.Switched, actualSecondOutcome);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_ChangeLanguageTrueButTargetHasNoLangIdOrHkl_DoesNotPostLayoutChange() {
			// Given
			var converter = new LayoutConverterService([
				new() { Name = "english", IsBase = true, LangIds = [0x0409] },
				new() { Name = "custom", BaseChars = "abc", TargetChars = "xyz" }
			]);
			var (service, platform) = CreateService(converter);
			platform.CopiedTextOnCtrlC = "abc";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("custom", changeLanguage: true, ["english", "custom"]);

			// Then
			Assert.Equal(SwitchOutcome.Switched, actualOutcome);
			Assert.Empty(platform.PostedLangRequests);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_ClipboardStaysLockedPastUnlockTimeout_CapsPollsAndCompletesSwitch() {
			// Given: GetOpenClipboardWindow always reports locked -> 12 polls (120 ms) post-paste + 10 polls (100 ms) pre-restore = 22 polls
			var (service, platform) = CreateService();
			for (int i = 0; i < 30; i++)
				platform.OpenClipboardWindowSequence.Enqueue(new IntPtr(0xBEEF));
			platform.CopiedTextOnCtrlC = "ghbdtn";

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", false, ["english", "russian"]);

			// Then: exactly 22 unlock polls consumed out of 30 (8 remaining), plus 2 copy delays of 10 ms = 24 total 10 ms delays
			Assert.Equal(SwitchOutcome.Switched, actualOutcome);
			Assert.Equal(8, platform.OpenClipboardWindowSequence.Count);
			Assert.Equal(24, platform.RecordedDelays.Count(d => d == 10));
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_CopyTimeoutBelowLowerBound_ClampsPollingTo100Ms() {
			// Given: copyTimeoutMs = 10 should clamp to 100 ms (10 ticks of 10 ms)
			var (service, platform) = CreateService();
			platform.IncrementClipboardSequenceOnCtrlC = false;
			platform.InitialClipboardBackup = null;

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", false, copyTimeoutMs: 10);

			// Then
			Assert.Equal(SwitchOutcome.CopyTimeout, actualOutcome);
			Assert.Equal(10, platform.RecordedDelays.Count(d => d == 10));
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_CopyTimeoutAboveUpperBound_ClampsPollingTo5000Ms() {
			// Given: copyTimeoutMs = 99999 should clamp to 5000 ms (500 ticks of 10 ms)
			var (service, platform) = CreateService();
			platform.IncrementClipboardSequenceOnCtrlC = false;
			platform.InitialClipboardBackup = null;

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync("russian", false, copyTimeoutMs: 99999);

			// Then
			Assert.Equal(SwitchOutcome.CopyTimeout, actualOutcome);
			Assert.Equal(500, platform.RecordedDelays.Count(d => d == 10));
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_PasteElapsedPartiallyConsumed_WaitsExactRemainingDelay() {
			// Given: pasteRestoreDelayMs = 200 and 60 ms elapsed during post-paste delay -> remaining = 140 ms
			var (service, platform) = CreateService();
			platform.CopiedTextOnCtrlC = "ghbdtn";
			platform.CurrentTimestampMs = 1000;
			platform.DelayHandler = (ms, _) => {
				if (ms == 60)
					platform.CurrentTimestampMs += 60;
				return Task.CompletedTask;
			};

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync(
				"russian",
				false,
				["english", "russian"],
				pasteRestoreDelayMs: 200
			);

			// Then
			Assert.Equal(SwitchOutcome.Switched, actualOutcome);
			Assert.Equal(140, platform.RecordedDelays[^1]);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_PasteRestoreDelayAboveUpperBound_ClampsRemainingDelayTo3000Ms() {
			// Given: fixed platform clock (0 ms elapsed) isolates clamping of pasteRestoreDelayMs = 99999 -> 3000 ms
			var (service, platform) = CreateService();
			platform.CopiedTextOnCtrlC = "ghbdtn";
			platform.CurrentTimestampMs = 1000;

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync(
				"russian",
				false,
				["english", "russian"],
				pasteRestoreDelayMs: 99999
			);

			// Then
			Assert.Equal(SwitchOutcome.Switched, actualOutcome);
			Assert.Equal(3000, platform.RecordedDelays[^1]);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_PasteRestoreDelayBelowLowerBound_ClampsRemainingDelayTo50Ms() {
			// Given: fixed platform clock (0 ms elapsed) isolates clamping of pasteRestoreDelayMs = 10 -> 50 ms
			var (service, platform) = CreateService();
			platform.CopiedTextOnCtrlC = "ghbdtn";
			platform.CurrentTimestampMs = 1000;

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync(
				"russian",
				false,
				["english", "russian"],
				pasteRestoreDelayMs: 10
			);

			// Then
			Assert.Equal(SwitchOutcome.Switched, actualOutcome);
			Assert.Equal(50, platform.RecordedDelays[^1]);
		}

		[Fact]
		public async Task SwitchToSpecificLayoutAsync_PasteElapsedExceedsRestoreDelay_SkipsExtraFinalDelay() {
			// Given: clock advances by 200 ms during the 60 ms post-paste wait, exceeding pasteRestoreDelayMs = 100
			var (service, platform) = CreateService();
			platform.CopiedTextOnCtrlC = "ghbdtn";
			platform.CurrentTimestampMs = 1000;
			platform.DelayHandler = (ms, _) => {
				if (ms == 60)
					platform.CurrentTimestampMs += 200;
				return Task.CompletedTask;
			};

			// When
			SwitchOutcome actualOutcome = await service.SwitchToSpecificLayoutAsync(
				"russian",
				false,
				["english", "russian"],
				pasteRestoreDelayMs: 100
			);

			// Then: last delay recorded is the 60 ms post-paste delay (no extra remainingDelay call)
			Assert.Equal(SwitchOutcome.Switched, actualOutcome);
			Assert.Equal(60, platform.RecordedDelays[^1]);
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
			Assert.Empty(platform.OpenClipboardWindowSequence);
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
		public void IsProcessExcluded_ProcessNotInNonEmptyList_ReturnsFalse() {
			// When
			bool actualExcluded = TextSwitchService.IsProcessExcluded("notepad", ["cmd", "powershell", "wt"]);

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
		public void ChangeKeyboardLayout_FocusedWindowIsZero_PostsOnlyToTargetWindow() {
			// Given
			var (service, platform) = CreateService();
			var targetWindow = new IntPtr(0x1001);
			platform.FocusedWindow = IntPtr.Zero;

			// When
			service.ChangeKeyboardLayout(targetWindow, 0x0419, new IntPtr(0x04190419));

			// Then
			var posted = Assert.Single(platform.PostedLangRequests);
			Assert.Equal(targetWindow, posted.Hwnd);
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

		#region Clipboard Backup Cloning

		[Fact]
		public void CloneDataObjectForBackup_NullOrEmptyFormats_ReturnsNull() {
			// Given
			var emptyData = new StubDataObject([]);

			// When
			DataObject? actualFromNull = TextSwitchService.CloneDataObjectForBackup(null);
			DataObject? actualFromEmpty = TextSwitchService.CloneDataObjectForBackup(emptyData);

			// Then
			Assert.Null(actualFromNull);
			Assert.Null(actualFromEmpty);
		}

		[Fact]
		public void CloneDataObjectForBackup_NullFormatsOrNullDataValues_ReturnsNull() {
			// Given
			var nullFormatsData = new StubDataObject(null);
			var nullValueData = new StubDataObject(["UnicodeText"], _ => null);

			// When
			DataObject? actualFromNullFormats = TextSwitchService.CloneDataObjectForBackup(nullFormatsData);
			DataObject? actualFromNullValue = TextSwitchService.CloneDataObjectForBackup(nullValueData);

			// Then
			Assert.Null(actualFromNullFormats);
			Assert.Null(actualFromNullValue);
		}

		[Fact]
		public void CloneDataObjectForBackup_OnlyUnreadableAndMetaFormats_ReturnsNull() {
			// Given
			var data = new StubDataObject(
				["ExcludeClipboardContentFromMonitorProcessing", "Embed Source"],
				format => throw new InvalidOperationException($"Cannot read {format}")
			);

			// When
			DataObject? actualBackup = TextSwitchService.CloneDataObjectForBackup(data);

			// Then
			Assert.Null(actualBackup);
		}

		[Fact]
		public void CloneDataObjectForBackup_ValidAndUnreadableAndMetaFormats_ClonesReadableAndAttachesDwordExclusion() {
			// Given
			var source = new StubDataObject(
				["UnicodeText", "Embed Source", "CanIncludeInClipboardHistory"],
				format => format switch {
					"UnicodeText" => "saved clipboard text",
					"Embed Source" => throw new InvalidOperationException("Unreadable OLE"),
					_ => 1
				}
			);

			// When
			DataObject? actualBackup = TextSwitchService.CloneDataObjectForBackup(source);

			// Then
			Assert.NotNull(actualBackup);
			Assert.Equal("saved clipboard text", actualBackup.GetData("UnicodeText", false));
			Assert.Null(actualBackup.GetData("Embed Source", false));

			var excludeStream = Assert.IsType<MemoryStream>(actualBackup.GetData("ExcludeClipboardContentFromMonitorProcessing", false));
			Assert.Equal([1, 0, 0, 0], excludeStream.ToArray());

			var historyStream = Assert.IsType<MemoryStream>(actualBackup.GetData("CanIncludeInClipboardHistory", false));
			Assert.Equal([0, 0, 0, 0], historyStream.ToArray());

			var cloudStream = Assert.IsType<MemoryStream>(actualBackup.GetData("CanUploadToCloudClipboard", false));
			Assert.Equal([0, 0, 0, 0], cloudStream.ToArray());
		}

		private sealed class StubDataObject(string[]? formats, Func<string, object?>? getData = null) : IDataObject {
			public string[] GetFormats() => formats!;
			public string[] GetFormats(bool autoConvert) => formats!;
			public object? GetData(string format) => getData?.Invoke(format);
			public object? GetData(string format, bool autoConvert) => getData?.Invoke(format);
			public object? GetData(Type format) => null;
			public bool GetDataPresent(string format) => formats?.Contains(format) == true;
			public bool GetDataPresent(string format, bool autoConvert) => formats?.Contains(format) == true;
			public bool GetDataPresent(Type format) => false;
			public void SetData(object data) { }
			public void SetData(string format, object data) { }
			public void SetData(Type format, object data) { }
			public void SetData(string format, object data, bool autoConvert) { }
		}

		#endregion
	}
}
