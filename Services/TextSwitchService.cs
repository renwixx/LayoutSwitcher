using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Windows;
using System.Windows.Automation;

namespace Switcher.Services {
	public enum SwitchOutcome {
		Switched,
		Busy,
		NoActiveWindow,
		ExcludedProcess,
		ElevatedWindow,
		ModifiersTimeout,
		NoSelection,
		ClipboardBusy,
		CopyTimeout,
		NoChange,
		Failed
	}

	internal enum UiaSelectionState {
		Unknown,
		HasSelection,
		ConfirmedEmpty
	}

	internal interface ITextSwitchPlatform {
		bool IsCurrentProcessElevated { get; }
		int ModifierReleaseTimeoutMs { get; }
		long CurrentTimestampMs { get; }
		bool IsModifierPressed();
		IntPtr GetForegroundWindow();
		IntPtr GetFocusedOrForegroundWindow(out uint threadId);
		uint GetWindowProcessId(IntPtr hwnd);
		string? GetProcessName(uint pid);
		bool? TryIsProcessElevated(uint pid);
		IntPtr GetKeyboardLayout(uint threadId);
		IntPtr[] GetKeyboardLayoutList();
		bool PostInputLangChangeRequest(IntPtr hwnd, IntPtr hkl);
		Task<(bool Found, int X, int Y)> TryGetCaretScreenPositionAsync();
		Task<UiaSelectionState> CheckSelectionViaUiaAsync(uint targetPid, int timeoutMs);
		uint GetClipboardSequenceNumber();
		IntPtr GetOpenClipboardWindow();
		void SendCtrlC();
		void SendCtrlV();
		void ClearClipboard();
		bool ClipboardContainsText();
		string GetClipboardText();
		void SetClipboardText(string text);
		object? CaptureClipboardBackup();
		void RestoreClipboardBackup(object backup);
		Task DelayAsync(int milliseconds, CancellationToken cancellationToken = default);
	}

	public class TextSwitchService {
		private readonly LayoutConverterService _layoutConverter;
		private readonly ITextSwitchPlatform _platform;
		private readonly SemaphoreSlim _switchLock = new(1, 1);

		public TextSwitchService(LayoutConverterService layoutConverter)
			: this(layoutConverter, Win32TextSwitchPlatform.Instance) {
		}

		internal TextSwitchService(LayoutConverterService layoutConverter, ITextSwitchPlatform platform) {
			_layoutConverter = layoutConverter;
			_platform = platform;
		}

		public string? GetCurrentLayoutName() {
			IntPtr targetWindow = _platform.GetFocusedOrForegroundWindow(out uint threadId);
			if (targetWindow == IntPtr.Zero)
				return null;

			IntPtr layout = _platform.GetKeyboardLayout(threadId);
			return _layoutConverter.GetLayoutNameByHkl(layout);
		}

		public Task<(bool Found, int X, int Y)> TryGetCaretScreenPositionAsync() =>
			_platform.TryGetCaretScreenPositionAsync();

		public async Task<SwitchOutcome> SwitchClipboardTextAsync(
			string targetLayoutName,
			IEnumerable<string>? activeLayouts = null
		) {
			if (!await _switchLock.WaitAsync(0))
				return SwitchOutcome.Busy;

			try {
				string text = await GetClipboardTextWithRetryAsync();
				if (string.IsNullOrEmpty(text))
					return SwitchOutcome.NoSelection;

				string converted = _layoutConverter.ConvertToTarget(
					text,
					targetLayoutName,
					out _,
					out _,
					activeLayouts,
					currentLayoutName: null
				);

				if (converted == text)
					return SwitchOutcome.NoChange;

				await SetClipboardTextWithRetryAsync(converted);
				return SwitchOutcome.Switched;
			} catch (Exception ex) {
				LogService.Error("Error during clipboard text switch", ex);
				return SwitchOutcome.Failed;
			} finally {
				_switchLock.Release();
			}
		}

		public async Task<SwitchOutcome> SwitchToSpecificLayoutAsync(
			string targetLayoutName,
			bool changeLanguage,
			IEnumerable<string>? activeLayouts = null,
			int copyTimeoutMs = 600,
			int pasteRestoreDelayMs = 200,
			IEnumerable<string>? excludedProcesses = null
		) {
			// Drop concurrent calls immediately — don't queue them.
			if (!await _switchLock.WaitAsync(0))
				return SwitchOutcome.Busy;

			object? oldClipboardData = null;
			bool clipboardTouched = false;

			try {
				if (!await WaitUntilModifiersReleasedAsync()) {
					LogService.Warn("Aborted switch: modifier keys still pressed after timeout");
					return SwitchOutcome.ModifiersTimeout;
				}

				IntPtr activeWindow = _platform.GetForegroundWindow();
				if (activeWindow == IntPtr.Zero)
					return SwitchOutcome.NoActiveWindow;

				uint targetPid = _platform.GetWindowProcessId(activeWindow);
				string? processName = _platform.GetProcessName(targetPid);
				if (processName != null && IsProcessExcluded(processName, excludedProcesses)) {
					LogService.Info($"Skipped switch in excluded process '{processName}'");
					return SwitchOutcome.ExcludedProcess;
				}

				bool? targetElevated = _platform.TryIsProcessElevated(targetPid);
				if (targetElevated == true && !_platform.IsCurrentProcessElevated) {
					LogService.Warn($"Skipped switch: target process '{processName ?? targetPid.ToString()}' is elevated (UIPI)");
					return SwitchOutcome.ElevatedWindow;
				}

				// If UI Automation confirms the focused text control has an empty selection,
				// abort before touching the clipboard or sending Ctrl+C (prevents IDE whole-line copy).
				var uiaState = await _platform.CheckSelectionViaUiaAsync(targetPid, timeoutMs: 150);
				if (uiaState == UiaSelectionState.ConfirmedEmpty) {
					LogService.Info("UIA confirmed empty selection; aborting switch");
					return SwitchOutcome.NoSelection;
				}

				string? currentLayoutName = GetCurrentLayoutName();

				var (backupOk, backup) = await TryBackupClipboardAsync();
				if (!backupOk) {
					LogService.Warn("Aborted switch: clipboard locked and could not be backed up");
					return SwitchOutcome.ClipboardBusy;
				}
				oldClipboardData = backup;

				if (!await ClearClipboardWithRetryAsync()) {
					LogService.Warn("Aborted switch: failed to clear clipboard");
					return SwitchOutcome.ClipboardBusy;
				}
				clipboardTouched = true;

				uint seqBefore = _platform.GetClipboardSequenceNumber();
				_platform.SendCtrlC();

				bool isChanged = await WaitForClipboardChangeAsync(seqBefore, Math.Clamp(copyTimeoutMs, 100, 5000));
				if (!isChanged) {
					if (targetElevated == null && !_platform.IsCurrentProcessElevated) {
						LogService.Warn($"Copy timed out in '{processName ?? targetPid.ToString()}' (window may be elevated)");
						return SwitchOutcome.ElevatedWindow;
					}
					LogService.Info($"Copy timed out after {copyTimeoutMs}ms in '{processName ?? "unknown"}'");
					return SwitchOutcome.CopyTimeout;
				}

				string selectedText = await GetClipboardTextWithRetryAsync();
				if (string.IsNullOrEmpty(selectedText))
					return SwitchOutcome.NoSelection;

				string convertedText = _layoutConverter.ConvertToTarget(
					selectedText,
					targetLayoutName,
					out ushort targetLangId,
					out IntPtr targetHkl,
					activeLayouts,
					currentLayoutName
				);

				if (convertedText == selectedText)
					return SwitchOutcome.NoChange;

				await SetClipboardTextWithRetryAsync(convertedText);

				long pasteStartMs = _platform.CurrentTimestampMs;
				_platform.SendCtrlV();

				await _platform.DelayAsync(60);
				await WaitForClipboardUnlockedAsync(maxWaitMs: 120);

				if (changeLanguage && (targetHkl != IntPtr.Zero || targetLangId != 0))
					ChangeKeyboardLayout(activeWindow, targetLangId, targetHkl);

				int remainingDelay = Math.Clamp(pasteRestoreDelayMs, 50, 3000) - (int)(_platform.CurrentTimestampMs - pasteStartMs);
				if (remainingDelay > 0)
					await _platform.DelayAsync(remainingDelay);

				return SwitchOutcome.Switched;
			} catch (Exception ex) {
				LogService.Error("Error during text switch", ex);
				return SwitchOutcome.Failed;
			} finally {
				if (clipboardTouched) {
					await WaitForClipboardUnlockedAsync(maxWaitMs: 100);
					if (oldClipboardData != null)
						await RestoreClipboardWithRetryAsync(oldClipboardData);
					else
						await ClearClipboardWithRetryAsync();
				}
				_switchLock.Release();
			}
		}

		internal static bool IsProcessExcluded(string processName, IEnumerable<string>? excludedProcesses) {
			if (excludedProcesses == null)
				return false;

			foreach (string entry in excludedProcesses) {
				if (string.Equals(ConfigService.NormalizeProcessName(entry), processName, StringComparison.OrdinalIgnoreCase))
					return true;
			}
			return false;
		}

		private async Task<bool> WaitForClipboardChangeAsync(uint initialSeq, int timeoutMs) {
			int elapsed = 0;
			const int stepMs = 10;
			while (elapsed < timeoutMs) {
				await _platform.DelayAsync(stepMs);
				elapsed += stepMs;
				if (_platform.GetClipboardSequenceNumber() != initialSeq) {
					await _platform.DelayAsync(10);
					return true;
				}
			}

			return false;
		}

		private async Task WaitForClipboardUnlockedAsync(int maxWaitMs) {
			int elapsed = 0;
			const int stepMs = 10;
			while (elapsed < maxWaitMs && _platform.GetOpenClipboardWindow() != IntPtr.Zero) {
				await _platform.DelayAsync(stepMs);
				elapsed += stepMs;
			}
		}

		private async Task<bool> WaitUntilModifiersReleasedAsync() {
			int timeoutMs = _platform.ModifierReleaseTimeoutMs;
			int elapsed = 0;
			const int stepMs = 10;
			while (_platform.IsModifierPressed()) {
				if (elapsed >= timeoutMs)
					return false;

				await _platform.DelayAsync(stepMs);
				elapsed += stepMs;
			}

			return true;
		}

		private async Task<bool> ClearClipboardWithRetryAsync(int retries = 5, int delayMs = 20) {
			for (int i = 0; i < retries; i++) {
				try {
					_platform.ClearClipboard();
					return true;
				} catch (Exception) {
					if (i < retries - 1)
						await _platform.DelayAsync(delayMs);
				}
			}
			return false;
		}

		private async Task<string> GetClipboardTextWithRetryAsync(int retries = 5, int delayMs = 20) {
			for (int i = 0; i < retries; i++) {
				try {
					if (_platform.ClipboardContainsText())
						return _platform.GetClipboardText();
				} catch (Exception) {
				}

				if (i < retries - 1)
					await _platform.DelayAsync(delayMs);
			}

			return "";
		}

		private async Task SetClipboardTextWithRetryAsync(string text, int retries = 5, int delayMs = 20) {
			for (int i = 0; i < retries; i++) {
				try {
					_platform.SetClipboardText(text);
					return;
				} catch (Exception) {
					if (i == retries - 1)
						throw;
					await _platform.DelayAsync(delayMs);
				}
			}
		}

		private async Task<(bool Success, object? Backup)> TryBackupClipboardAsync(int retries = 5, int delayMs = 20) {
			Exception? lastError = null;
			for (int i = 0; i < retries; i++) {
				try {
					return (true, _platform.CaptureClipboardBackup());
				} catch (Exception ex) {
					lastError = ex;
					if (i < retries - 1)
						await _platform.DelayAsync(delayMs);
				}
			}

			if (lastError != null)
				LogService.Warn($"Failed to read clipboard for backup: {lastError.Message}");
			return (false, null);
		}

		private async Task RestoreClipboardWithRetryAsync(object data, int retries = 5, int delayMs = 20) {
			for (int i = 0; i < retries; i++) {
				try {
					_platform.RestoreClipboardBackup(data);
					return;
				} catch (Exception ex) {
					if (i == retries - 1) {
						LogService.Warn($"Failed to restore clipboard: {ex.Message}");
						return;
					}

					await _platform.DelayAsync(delayMs);
				}
			}
		}

		internal void ChangeKeyboardLayout(IntPtr hwnd, ushort targetLangId, IntPtr preferredHkl) {
			IntPtr hkl = preferredHkl != IntPtr.Zero ? preferredHkl : ResolveHkl(targetLangId);
			if (hkl == IntPtr.Zero)
				return;

			IntPtr focusHwnd = _platform.GetFocusedOrForegroundWindow(out _);
			if (focusHwnd != IntPtr.Zero && focusHwnd != hwnd)
				_platform.PostInputLangChangeRequest(focusHwnd, hkl);

			_platform.PostInputLangChangeRequest(hwnd, hkl);
		}

		internal IntPtr ResolveHkl(ushort targetLangId) {
			IntPtr[] hkls = _platform.GetKeyboardLayoutList();
			if (hkls.Length == 0)
				return IntPtr.Zero;

			foreach (var h in hkls) {
				if ((h.ToInt64() & 0xFFFF) == targetLangId)
					return h;
			}

			ushort primary = (ushort)(targetLangId & 0x03FF);
			foreach (var h in hkls) {
				if ((h.ToInt64() & 0x03FF) == primary)
					return h;
			}

			return IntPtr.Zero;
		}

		private static readonly HashSet<string> ClipboardMetaFormats = new(StringComparer.OrdinalIgnoreCase) {
			"ExcludeClipboardContentFromMonitorProcessing",
			"CanIncludeInClipboardHistory",
			"CanUploadToCloudClipboard"
		};

		internal static void ApplyClipboardHistoryExclusion(DataObject data) {
			// Windows expects raw 4-byte DWORDs for Cloud Clipboard / Clipboard History exclusion formats.
			data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(BitConverter.GetBytes(1)));
			data.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0)));
			data.SetData("CanUploadToCloudClipboard", new MemoryStream(BitConverter.GetBytes(0)));
		}

		internal static DataObject? CloneDataObjectForBackup(IDataObject? current) {
			if (current == null)
				return null;

			var formats = current.GetFormats(false);
			if (formats == null || formats.Length == 0)
				return null;

			var backup = new DataObject();
			int copiedCount = 0;

			foreach (var format in formats) {
				if (ClipboardMetaFormats.Contains(format))
					continue;

				try {
					var data = current.GetData(format, false);
					if (data != null) {
						backup.SetData(format, data, false);
						copiedCount++;
					}
				} catch (Exception) {
				}
			}

			if (copiedCount == 0) {
				LogService.Warn("Clipboard contained only unreadable formats; backup skipped");
				return null;
			}

			ApplyClipboardHistoryExclusion(backup);
			return backup;
		}

		private sealed class Win32TextSwitchPlatform : ITextSwitchPlatform {
			public static readonly Win32TextSwitchPlatform Instance = new();

			private static readonly bool CurrentProcessElevated = CheckCurrentProcessElevated();

			public bool IsCurrentProcessElevated => CurrentProcessElevated;
			public int ModifierReleaseTimeoutMs => 2000;
			public long CurrentTimestampMs => Environment.TickCount64;

			public bool IsModifierPressed() {
				return (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0 ||
					(GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0 ||
					(GetAsyncKeyState(VK_MENU) & 0x8000) != 0 ||
					(GetAsyncKeyState(0x5B) & 0x8000) != 0 ||
					(GetAsyncKeyState(0x5C) & 0x8000) != 0;
			}

			public IntPtr GetForegroundWindow() => TextSwitchService.GetForegroundWindow();

			public IntPtr GetFocusedOrForegroundWindow(out uint threadId) {
				IntPtr foreground = TextSwitchService.GetForegroundWindow();
				if (foreground == IntPtr.Zero) {
					threadId = 0;
					return IntPtr.Zero;
				}

				threadId = GetWindowThreadProcessId(foreground, out _);
				var guiInfo = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
				if (GetGUIThreadInfo(threadId, ref guiInfo) && guiInfo.hwndFocus != IntPtr.Zero) {
					uint focusThread = GetWindowThreadProcessId(guiInfo.hwndFocus, out _);
					if (focusThread != 0)
						threadId = focusThread;
					return guiInfo.hwndFocus;
				}

				return foreground;
			}

			public uint GetWindowProcessId(IntPtr hwnd) {
				_ = GetWindowThreadProcessId(hwnd, out uint pid);
				return pid;
			}

			public string? GetProcessName(uint pid) {
				if (pid == 0)
					return null;

				IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
				if (hProc == IntPtr.Zero)
					return null;

				try {
					var sb = new StringBuilder(512);
					uint size = (uint)sb.Capacity;
					if (QueryFullProcessImageName(hProc, 0, sb, ref size) && size > 0)
						return Path.GetFileNameWithoutExtension(sb.ToString()).ToLowerInvariant();
				} finally {
					CloseHandle(hProc);
				}

				return null;
			}

			public bool? TryIsProcessElevated(uint pid) {
				if (pid == 0 || pid == (uint)Environment.ProcessId)
					return CurrentProcessElevated;

				IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
				if (hProc == IntPtr.Zero)
					return Marshal.GetLastWin32Error() == ERROR_ACCESS_DENIED ? null : false;

				try {
					if (!OpenProcessToken(hProc, TOKEN_QUERY, out IntPtr hToken))
						return Marshal.GetLastWin32Error() == ERROR_ACCESS_DENIED ? null : false;

					try {
						int size = Marshal.SizeOf<TOKEN_ELEVATION>();
						IntPtr buffer = Marshal.AllocHGlobal(size);
						try {
							if (GetTokenInformation(hToken, TokenElevationClass, buffer, size, out _)) {
								var elevation = Marshal.PtrToStructure<TOKEN_ELEVATION>(buffer);
								return elevation.TokenIsElevated != 0;
							}
						} finally {
							Marshal.FreeHGlobal(buffer);
						}
					} finally {
						CloseHandle(hToken);
					}
				} finally {
					CloseHandle(hProc);
				}

				return null;
			}

			public IntPtr GetKeyboardLayout(uint threadId) => TextSwitchService.GetKeyboardLayout(threadId);

			public IntPtr[] GetKeyboardLayoutList() {
				int count = TextSwitchService.GetKeyboardLayoutList(0, null);
				if (count <= 0)
					return [];

				var hkls = new IntPtr[count];
				int fetched = TextSwitchService.GetKeyboardLayoutList(count, hkls);
				return fetched == count ? hkls : hkls[..fetched];
			}

			public bool PostInputLangChangeRequest(IntPtr hwnd, IntPtr hkl) =>
				PostMessage(hwnd, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl);

			public async Task<(bool Found, int X, int Y)> TryGetCaretScreenPositionAsync() {
				IntPtr foreground = TextSwitchService.GetForegroundWindow();
				if (foreground == IntPtr.Zero)
					return (false, 0, 0);

				uint threadId = GetWindowThreadProcessId(foreground, out uint pid);
				var guiInfo = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
				if (GetGUIThreadInfo(threadId, ref guiInfo) && guiInfo.hwndCaret != IntPtr.Zero) {
					bool hasSize = guiInfo.rcCaret.right > guiInfo.rcCaret.left || guiInfo.rcCaret.bottom > guiInfo.rcCaret.top;
					if (hasSize) {
						var pt = new POINT { X = guiInfo.rcCaret.left, Y = guiInfo.rcCaret.bottom };
						if (ClientToScreen(guiInfo.hwndCaret, ref pt))
							return (true, pt.X, pt.Y);
					}
				}

				// Fallback for modern editors (WPF, Edge, Chrome, Electron) that do not expose Win32 caret.
				try {
					var task = Task.Run(() => TryGetUiaSelectionPoint(pid));
					var completed = await Task.WhenAny(task, Task.Delay(80));
					if (completed == task && await task is { } uiaPt)
						return (true, uiaPt.X, uiaPt.Y);
				} catch (Exception) {
				}

				return (false, 0, 0);
			}

			public async Task<UiaSelectionState> CheckSelectionViaUiaAsync(uint targetPid, int timeoutMs) {
				try {
					var checkTask = Task.Run(() => QueryUiaSelectionState(targetPid));
					var completed = await Task.WhenAny(checkTask, Task.Delay(timeoutMs));
					if (completed == checkTask)
						return await checkTask;
				} catch (Exception) {
				}

				return UiaSelectionState.Unknown;
			}

			public uint GetClipboardSequenceNumber() => TextSwitchService.GetClipboardSequenceNumber();
			public IntPtr GetOpenClipboardWindow() => TextSwitchService.GetOpenClipboardWindow();
			public void SendCtrlC() => SendInput((uint)_ctrlC.Length, _ctrlC, Marshal.SizeOf<INPUT>());
			public void SendCtrlV() => SendInput((uint)_ctrlV.Length, _ctrlV, Marshal.SizeOf<INPUT>());
			public void ClearClipboard() => Clipboard.Clear();
			public bool ClipboardContainsText() => Clipboard.ContainsText();
			public string GetClipboardText() => Clipboard.GetText();

			public void SetClipboardText(string text) {
				var data = new DataObject();
				data.SetText(text);
				ApplyClipboardHistoryExclusion(data);
				Clipboard.SetDataObject(data, false);
			}

			public object? CaptureClipboardBackup() =>
				CloneDataObjectForBackup(Clipboard.GetDataObject());

			public void RestoreClipboardBackup(object backup) =>
				Clipboard.SetDataObject((IDataObject)backup, true);

			public Task DelayAsync(int milliseconds, CancellationToken cancellationToken = default) =>
				Task.Delay(milliseconds, cancellationToken);

			private static bool CheckCurrentProcessElevated() {
				try {
					using var identity = WindowsIdentity.GetCurrent();
					var principal = new WindowsPrincipal(identity);
					return principal.IsInRole(WindowsBuiltInRole.Administrator);
				} catch (Exception) {
					return false;
				}
			}

			private static UiaSelectionState QueryUiaSelectionState(uint targetPid) {
				try {
					var focused = AutomationElement.FocusedElement;
					if (focused == null)
						return UiaSelectionState.Unknown;

					if (targetPid != 0 && focused.Current.ProcessId != (int)targetPid)
						return UiaSelectionState.Unknown;

					if (!focused.TryGetCurrentPattern(TextPattern.Pattern, out object patternObj) ||
						patternObj is not TextPattern textPattern) {
						return UiaSelectionState.Unknown;
					}

					if (textPattern.SupportedTextSelection == SupportedTextSelection.None)
						return UiaSelectionState.ConfirmedEmpty;

					var ranges = textPattern.GetSelection();
					if (ranges == null || ranges.Length == 0)
						return UiaSelectionState.ConfirmedEmpty;

					foreach (var range in ranges) {
						if (!string.IsNullOrEmpty(range.GetText(1)))
							return UiaSelectionState.HasSelection;
					}

					return UiaSelectionState.ConfirmedEmpty;
				} catch (Exception) {
					return UiaSelectionState.Unknown;
				}
			}

			private static POINT? TryGetUiaSelectionPoint(uint targetPid) {
				try {
					var focused = AutomationElement.FocusedElement;
					if (focused == null)
						return null;

					if (targetPid != 0 && focused.Current.ProcessId != (int)targetPid)
						return null;

					if (focused.TryGetCurrentPattern(TextPattern.Pattern, out object patternObj) &&
						patternObj is TextPattern textPattern) {
						var ranges = textPattern.GetSelection();
						if (ranges is { Length: > 0 }) {
							var rects = ranges[0].GetBoundingRectangles();
							if (rects is { Length: > 0 } && !rects[0].IsEmpty) {
								var r = rects[0];
								return new POINT {
									X = (int)Math.Round(r.Left + r.Width / 2),
									Y = (int)Math.Round(r.Bottom)
								};
							}
						}
					}
				} catch (Exception) {
				}

				return null;
			}
		}

		private const byte VK_SHIFT = 0x10;
		private const byte VK_CONTROL = 0x11;
		private const byte VK_MENU = 0x12;
		private const byte VK_C = 0x43;
		private const byte VK_V = 0x56;
		private const uint KEYEVENTF_KEYUP = 0x0002;
		private const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;
		private const uint INPUT_KEYBOARD = 1;
		private const uint MAPVK_VK_TO_VSC = 0;
		private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
		private const uint TOKEN_QUERY = 0x0008;
		private const int TokenElevationClass = 20;
		private const int ERROR_ACCESS_DENIED = 5;

		[StructLayout(LayoutKind.Sequential)]
		private struct INPUT {
			public uint type;
			public InputUnion u;
		}

		[StructLayout(LayoutKind.Explicit)]
		private struct InputUnion {
			[FieldOffset(0)]
			public KEYBDINPUT ki;
			[FieldOffset(0)]
			public MOUSEINPUT mi;
			[FieldOffset(0)]
			public HARDWAREINPUT hi;
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct MOUSEINPUT {
			public int dx;
			public int dy;
			public uint mouseData;
			public uint dwFlags;
			public uint time;
			public IntPtr dwExtraInfo;
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct HARDWAREINPUT {
			public uint uMsg;
			public ushort wParamL;
			public ushort wParamH;
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct KEYBDINPUT {
			public ushort wVk;
			public ushort wScan;
			public uint dwFlags;
			public uint time;
			public IntPtr dwExtraInfo;
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct POINT {
			public int X;
			public int Y;
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct RECT {
			public int left;
			public int top;
			public int right;
			public int bottom;
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct GUITHREADINFO {
			public int cbSize;
			public int flags;
			public IntPtr hwndActive;
			public IntPtr hwndFocus;
			public IntPtr hwndCapture;
			public IntPtr hwndMenuOwner;
			public IntPtr hwndMoveSize;
			public IntPtr hwndCaret;
			public RECT rcCaret;
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct TOKEN_ELEVATION {
			public int TokenIsElevated;
		}

		private static INPUT CreateInput(ushort vk, bool isKeyUp) {
			return new INPUT {
				type = INPUT_KEYBOARD,
				u = new InputUnion {
					ki = new KEYBDINPUT {
						wVk = vk,
						wScan = (ushort)MapVirtualKey(vk, MAPVK_VK_TO_VSC),
						dwFlags = isKeyUp ? KEYEVENTF_KEYUP : 0,
						dwExtraInfo = KeyboardHookService.NativeInputMarker
					}
				}
			};
		}

		private static readonly INPUT[] _ctrlC = [
			CreateInput(VK_CONTROL, false),
			CreateInput(VK_C, false),
			CreateInput(VK_C, true),
			CreateInput(VK_CONTROL, true)
		];

		private static readonly INPUT[] _ctrlV = [
			CreateInput(VK_CONTROL, false),
			CreateInput(VK_V, false),
			CreateInput(VK_V, true),
			CreateInput(VK_CONTROL, true)
		];

		[DllImport("user32.dll")]
		private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

		[DllImport("user32.dll")]
		private static extern uint MapVirtualKey(uint uCode, uint uMapType);

		[DllImport("user32.dll")]
		private static extern short GetAsyncKeyState(int vKey);

		[DllImport("user32.dll")]
		private static extern IntPtr GetForegroundWindow();

		[DllImport("user32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

		[DllImport("user32.dll")]
		private static extern int GetKeyboardLayoutList(int nBuff, IntPtr[]? lpList);

		[DllImport("user32.dll")]
		private static extern IntPtr GetKeyboardLayout(uint idThread);

		[DllImport("user32.dll")]
		private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

		[DllImport("user32.dll")]
		private static extern uint GetClipboardSequenceNumber();

		[DllImport("user32.dll")]
		private static extern IntPtr GetOpenClipboardWindow();

		[DllImport("kernel32.dll", SetLastError = true)]
		private static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool QueryFullProcessImageName(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

		[DllImport("kernel32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool CloseHandle(IntPtr hObject);

		[DllImport("advapi32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

		[DllImport("advapi32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool GetTokenInformation(IntPtr TokenHandle, int TokenInformationClass, IntPtr TokenInformation, int TokenInformationLength, out int ReturnLength);
	}
}
