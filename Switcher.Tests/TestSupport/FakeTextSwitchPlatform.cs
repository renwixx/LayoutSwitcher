using Switcher.Services;

namespace Switcher.Tests.TestSupport {
	internal sealed class FakeTextSwitchPlatform : ITextSwitchPlatform {
		public bool IsCurrentProcessElevated { get; set; }
		public int ModifierReleaseTimeoutMs { get; set; } = 30;
		public long CurrentTimestampMs { get; set; } = 1000;
		public Func<bool> ModifierPressedHandler { get; set; } = () => false;
		public IntPtr ForegroundWindow { get; set; } = new(0x1001);
		public IntPtr FocusedWindow { get; set; } = new(0x1001);
		public uint FocusedThreadId { get; set; } = 42;
		public uint WindowProcessId { get; set; } = 1234;
		public string? ProcessName { get; set; } = "notepad";
		public bool? TargetProcessElevated { get; set; } = false;
		public IntPtr CurrentThreadKeyboardLayout { get; set; } = new(0x04090409);
		public IntPtr[] InstalledHkls { get; set; } = [new(0x04090409), new(0x04190419)];
		public UiaSelectionState UiaSelection { get; set; } = UiaSelectionState.Unknown;
		public bool CaretAvailable { get; set; }
		public (int X, int Y) CaretPosition { get; set; }

		public uint ClipboardSequence { get; set; } = 1;
		public Queue<IntPtr> OpenClipboardWindowSequence { get; } = new();
		public object? InitialClipboardBackup { get; set; } = "ORIGINAL_CLIPBOARD";
		public string? CopiedTextOnCtrlC { get; set; } = "ghbdtn";
		public bool IncrementClipboardSequenceOnCtrlC { get; set; } = true;

		public int BackupFailCount { get; set; }
		public int ClearFailCount { get; set; }
		public int ContainsTextFailCount { get; set; }
		public int ContainsTextFalseCount { get; set; }
		public int GetTextFailCount { get; set; }
		public int SetTextFailCount { get; set; }
		public int RestoreFailCount { get; set; }
		public int DelayClipboardChangeByPolls { get; set; }

		public Exception? CheckSelectionException { get; set; }
		public Action? OnBeforeCtrlC { get; set; }
		public Func<int, CancellationToken, Task>? DelayHandler { get; set; }

		public int CtrlCCount { get; private set; }
		public int CtrlVCount { get; private set; }
		public int ClearCount { get; private set; }
		public int BackupAttempts { get; private set; }
		public int ContainsTextAttempts { get; private set; }
		public int GetTextAttempts { get; private set; }
		public int SetTextAttempts { get; private set; }
		public int RestoreAttempts { get; private set; }
		public int ClipboardSequenceReads { get; private set; }
		public string? LastWrittenClipboardText { get; private set; }
		public object? LastRestoredBackup { get; private set; }
		public List<(IntPtr Hwnd, IntPtr Hkl)> PostedLangRequests { get; } = [];
		public List<int> RecordedDelays { get; } = [];

		private string? _clipboardText;
		private int _remainingPollsBeforeChange;
		private bool _pendingDelayedCopy;

		public bool IsModifierPressed() => ModifierPressedHandler();

		public IntPtr GetForegroundWindow() => ForegroundWindow;

		public IntPtr GetFocusedOrForegroundWindow(out uint threadId) {
			threadId = FocusedThreadId;
			return FocusedWindow;
		}

		public uint GetWindowProcessId(IntPtr hwnd) => WindowProcessId;

		public string? GetProcessName(uint pid) => ProcessName;

		public bool? TryIsProcessElevated(uint pid) => TargetProcessElevated;

		public IntPtr GetKeyboardLayout(uint threadId) => CurrentThreadKeyboardLayout;

		public IntPtr[] GetKeyboardLayoutList() => InstalledHkls;

		public bool PostInputLangChangeRequest(IntPtr hwnd, IntPtr hkl) {
			PostedLangRequests.Add((hwnd, hkl));
			return true;
		}

		public bool TryGetCaretScreenPosition(out int screenX, out int screenY) {
			screenX = CaretPosition.X;
			screenY = CaretPosition.Y;
			return CaretAvailable;
		}

		public Task<UiaSelectionState> CheckSelectionViaUiaAsync(uint targetPid, int timeoutMs) {
			if (CheckSelectionException != null)
				return Task.FromException<UiaSelectionState>(CheckSelectionException);
			return Task.FromResult(UiaSelection);
		}

		public uint GetClipboardSequenceNumber() {
			ClipboardSequenceReads++;
			if (_pendingDelayedCopy) {
				if (_remainingPollsBeforeChange > 0) {
					_remainingPollsBeforeChange--;
				} else {
					_pendingDelayedCopy = false;
					ClipboardSequence++;
					_clipboardText = CopiedTextOnCtrlC;
				}
			}
			return ClipboardSequence;
		}

		public IntPtr GetOpenClipboardWindow() =>
			OpenClipboardWindowSequence.Count > 0 ? OpenClipboardWindowSequence.Dequeue() : IntPtr.Zero;

		public void SendCtrlC() {
			OnBeforeCtrlC?.Invoke();
			CtrlCCount++;
			if (IncrementClipboardSequenceOnCtrlC) {
				if (DelayClipboardChangeByPolls > 0) {
					_pendingDelayedCopy = true;
					_remainingPollsBeforeChange = DelayClipboardChangeByPolls;
				} else {
					ClipboardSequence++;
					_clipboardText = CopiedTextOnCtrlC;
				}
			}
		}

		public void SendCtrlV() => CtrlVCount++;

		public void ClearClipboard() {
			ClearCount++;
			if (ClearCount <= ClearFailCount)
				throw new InvalidOperationException("Clipboard locked on clear");
			_clipboardText = null;
		}

		public bool ClipboardContainsText() {
			ContainsTextAttempts++;
			if (ContainsTextAttempts <= ContainsTextFailCount)
				throw new InvalidOperationException("Clipboard locked on ContainsText");
			if (ContainsTextAttempts <= ContainsTextFailCount + ContainsTextFalseCount)
				return false;
			return !string.IsNullOrEmpty(_clipboardText);
		}

		public string GetClipboardText() {
			GetTextAttempts++;
			if (GetTextAttempts <= GetTextFailCount)
				throw new InvalidOperationException("Clipboard locked on read");
			return _clipboardText ?? "";
		}

		public void SetClipboardText(string text) {
			SetTextAttempts++;
			if (SetTextAttempts <= SetTextFailCount)
				throw new InvalidOperationException("Clipboard locked on write");
			_clipboardText = text;
			LastWrittenClipboardText = text;
		}

		public object? CaptureClipboardBackup() {
			BackupAttempts++;
			if (BackupAttempts <= BackupFailCount)
				throw new InvalidOperationException("Clipboard locked on backup");
			return InitialClipboardBackup;
		}

		public void RestoreClipboardBackup(object backup) {
			RestoreAttempts++;
			if (RestoreAttempts <= RestoreFailCount)
				throw new InvalidOperationException("Clipboard locked on restore");
			LastRestoredBackup = backup;
		}

		public Task DelayAsync(int milliseconds, CancellationToken cancellationToken = default) {
			RecordedDelays.Add(milliseconds);
			if (DelayHandler != null)
				return DelayHandler(milliseconds, cancellationToken);

			cancellationToken.ThrowIfCancellationRequested();
			return Task.CompletedTask;
		}
	}
}
