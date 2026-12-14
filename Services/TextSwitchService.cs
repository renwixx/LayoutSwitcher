using System.Diagnostics;
using System.Globalization;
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

	public class TextSwitchService(LayoutConverterService layoutConverter) {
		private enum UiaSelectionState {
			Unknown,
			HasSelection,
			ConfirmedEmpty
		}

		private static readonly bool IsCurrentProcessElevated = CheckCurrentProcessElevated();
		private readonly SemaphoreSlim _switchLock = new(1, 1);

		public string? GetCurrentLayoutName() {
			IntPtr targetWindow = GetFocusedOrForegroundWindow(out uint threadId);
			if (targetWindow == IntPtr.Zero)
				return null;

			IntPtr layout = GetKeyboardLayout(threadId);
			return layoutConverter.GetLayoutNameByHkl(layout);
		}

		public bool TryGetCaretScreenPosition(out int screenX, out int screenY) {
			screenX = 0;
			screenY = 0;

			IntPtr foreground = GetForegroundWindow();
			if (foreground == IntPtr.Zero)
				return false;

			uint threadId = GetWindowThreadProcessId(foreground, out uint pid);
			var guiInfo = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
			if (GetGUIThreadInfo(threadId, ref guiInfo) && guiInfo.hwndCaret != IntPtr.Zero) {
				bool hasSize = guiInfo.rcCaret.right > guiInfo.rcCaret.left || guiInfo.rcCaret.bottom > guiInfo.rcCaret.top;
				if (hasSize) {
					var pt = new POINT { X = guiInfo.rcCaret.left, Y = guiInfo.rcCaret.bottom };
					if (ClientToScreen(guiInfo.hwndCaret, ref pt)) {
						screenX = pt.X;
						screenY = pt.Y;
						return true;
					}
				}
			}

			// Fallback for modern editors (WPF, Edge, Chrome, Electron) that do not expose Win32 caret.
			try {
				var task = Task.Run(() => TryGetUiaSelectionPoint(pid));
				if (task.Wait(80) && task.Result is { } uiaPt) {
					screenX = uiaPt.X;
					screenY = uiaPt.Y;
					return true;
				}
			} catch (Exception) {
			}

			return false;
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

			IDataObject? oldClipboardData = null;
			bool clipboardTouched = false;

			try {
				if (!await WaitUntilModifiersReleasedAsync()) {
					LogService.Warn("Aborted switch: modifier keys still pressed after timeout");
					return SwitchOutcome.ModifiersTimeout;
				}

				IntPtr activeWindow = GetForegroundWindow();
				if (activeWindow == IntPtr.Zero)
					return SwitchOutcome.NoActiveWindow;

				GetWindowThreadProcessId(activeWindow, out uint targetPid);
				string? processName = GetProcessName(targetPid);
				if (processName != null && IsProcessExcluded(processName, excludedProcesses)) {
					LogService.Info($"Skipped switch in excluded process '{processName}'");
					return SwitchOutcome.ExcludedProcess;
				}

				bool? targetElevated = TryIsProcessElevated(targetPid);
				if (targetElevated == true && !IsCurrentProcessElevated) {
					LogService.Warn($"Skipped switch: target process '{processName ?? targetPid.ToString()}' is elevated (UIPI)");
					return SwitchOutcome.ElevatedWindow;
				}

				// If UI Automation confirms the focused text control has an empty selection,
				// abort before touching the clipboard or sending Ctrl+C (prevents IDE whole-line copy).
				var uiaState = await CheckSelectionViaUiaAsync(targetPid, timeoutMs: 150);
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

				uint seqBefore = GetClipboardSequenceNumber();
				SendInput((uint)_ctrlC.Length, _ctrlC, Marshal.SizeOf<INPUT>());

				bool isChanged = await WaitForClipboardChangeAsync(seqBefore, Math.Clamp(copyTimeoutMs, 100, 5000));
				if (!isChanged) {
					if (targetElevated == null && !IsCurrentProcessElevated) {
						LogService.Warn($"Copy timed out in '{processName ?? targetPid.ToString()}' (window may be elevated)");
						return SwitchOutcome.ElevatedWindow;
					}
					LogService.Info($"Copy timed out after {copyTimeoutMs}ms in '{processName ?? "unknown"}'");
					return SwitchOutcome.CopyTimeout;
				}

				string selectedText = await GetClipboardTextWithRetryAsync();
				if (string.IsNullOrEmpty(selectedText))
					return SwitchOutcome.NoSelection;

				string convertedText = layoutConverter.ConvertToTarget(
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

				var pasteSw = Stopwatch.StartNew();
				SendInput((uint)_ctrlV.Length, _ctrlV, Marshal.SizeOf<INPUT>());

				await Task.Delay(60);
				await WaitForClipboardUnlockedAsync(maxWaitMs: 120);

				SelectLastInputCharacters(convertedText);

				if (changeLanguage && (targetHkl != IntPtr.Zero || targetLangId != 0))
					ChangeKeyboardLayout(activeWindow, targetLangId, targetHkl);

				int remainingDelay = Math.Clamp(pasteRestoreDelayMs, 50, 3000) - (int)pasteSw.ElapsedMilliseconds;
				if (remainingDelay > 0)
					await Task.Delay(remainingDelay);

				return SwitchOutcome.Switched;
			} catch (Exception ex) {
				LogService.Error("Error during text switch", ex);
				return SwitchOutcome.Failed;
			} finally {
				if (clipboardTouched && oldClipboardData != null) {
					await WaitForClipboardUnlockedAsync(maxWaitMs: 100);
					await SetClipboardDataObjectWithRetryAsync(oldClipboardData);
				}
				_switchLock.Release();
			}
		}

		private static bool IsProcessExcluded(string processName, IEnumerable<string>? excludedProcesses) {
			if (excludedProcesses == null)
				return false;

			foreach (string entry in excludedProcesses) {
				if (string.Equals(ConfigService.NormalizeProcessName(entry), processName, StringComparison.OrdinalIgnoreCase))
					return true;
			}
			return false;
		}

		private static string? GetProcessName(uint pid) {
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

		private static bool CheckCurrentProcessElevated() {
			try {
				using var identity = WindowsIdentity.GetCurrent();
				var principal = new WindowsPrincipal(identity);
				return principal.IsInRole(WindowsBuiltInRole.Administrator);
			} catch (Exception) {
				return false;
			}
		}

		private static bool? TryIsProcessElevated(uint pid) {
			if (pid == 0 || pid == (uint)Environment.ProcessId)
				return IsCurrentProcessElevated;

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

		private static async Task<UiaSelectionState> CheckSelectionViaUiaAsync(uint targetPid, int timeoutMs) {
			try {
				var checkTask = Task.Run(() => QueryUiaSelectionState(targetPid));
				var completed = await Task.WhenAny(checkTask, Task.Delay(timeoutMs));
				if (completed == checkTask)
					return await checkTask;
			} catch (Exception) {
			}

			return UiaSelectionState.Unknown;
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

		private static async Task<bool> WaitForClipboardChangeAsync(uint initialSeq, int timeoutMs) {
			int elapsed = 0;
			const int stepMs = 10;
			while (elapsed < timeoutMs) {
				await Task.Delay(stepMs);
				elapsed += stepMs;
				if (GetClipboardSequenceNumber() != initialSeq) {
					await Task.Delay(10);
					return true;
				}
			}

			return false;
		}

		private static async Task WaitForClipboardUnlockedAsync(int maxWaitMs) {
			int elapsed = 0;
			const int stepMs = 10;
			while (elapsed < maxWaitMs && GetOpenClipboardWindow() != IntPtr.Zero) {
				await Task.Delay(stepMs);
				elapsed += stepMs;
			}
		}

		private static async Task<bool> WaitUntilModifiersReleasedAsync() {
			using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
			try {
				while (IsModifierPressed()) {
					if (cts.Token.IsCancellationRequested)
						return false;
					await Task.Delay(10, cts.Token);
				}
				return true;
			} catch (TaskCanceledException) {
				return !IsModifierPressed();
			}
		}

		private static async Task<bool> ClearClipboardWithRetryAsync(int retries = 5, int delayMs = 20) {
			for (int i = 0; i < retries; i++) {
				try {
					Clipboard.Clear();
					return true;
				} catch (Exception) {
					if (i < retries - 1)
						await Task.Delay(delayMs);
				}
			}
			return false;
		}

		private static async Task<string> GetClipboardTextWithRetryAsync(int retries = 5, int delayMs = 20) {
			for (int i = 0; i < retries; i++) {
				try {
					if (Clipboard.ContainsText())
						return Clipboard.GetText();
				} catch (Exception) {
				}

				if (i < retries - 1)
					await Task.Delay(delayMs);
			}

			return "";
		}

		private static void ApplyClipboardHistoryExclusion(DataObject data) {
			// Windows expects raw 4-byte DWORDs for Cloud Clipboard / Clipboard History exclusion formats.
			data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(BitConverter.GetBytes(1)));
			data.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0)));
			data.SetData("CanUploadToCloudClipboard", new MemoryStream(BitConverter.GetBytes(0)));
		}

		private static async Task SetClipboardTextWithRetryAsync(string text, int retries = 5, int delayMs = 20) {
			for (int i = 0; i < retries; i++) {
				try {
					var data = new DataObject();
					data.SetText(text);
					ApplyClipboardHistoryExclusion(data);
					Clipboard.SetDataObject(data, false);
					return;
				} catch (Exception) {
					if (i == retries - 1)
						throw;
					await Task.Delay(delayMs);
				}
			}
		}

		private static readonly HashSet<string> ClipboardMetaFormats = new(StringComparer.OrdinalIgnoreCase) {
			"ExcludeClipboardContentFromMonitorProcessing",
			"CanIncludeInClipboardHistory",
			"CanUploadToCloudClipboard"
		};

		private static async Task<(bool Success, IDataObject? Backup)> TryBackupClipboardAsync(int retries = 5, int delayMs = 20) {
			for (int i = 0; i < retries; i++) {
				try {
					var current = Clipboard.GetDataObject();
					if (current == null)
						return (true, null);

					var formats = current.GetFormats(false);
					if (formats == null || formats.Length == 0)
						return (true, null);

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
						return (true, null);
					}

					ApplyClipboardHistoryExclusion(backup);
					return (true, backup);
				} catch (Exception ex) {
					if (i == retries - 1) {
						LogService.Warn($"Failed to read clipboard for backup: {ex.Message}");
						return (false, null);
					}

					await Task.Delay(delayMs);
				}
			}

			return (false, null);
		}

		private static async Task SetClipboardDataObjectWithRetryAsync(IDataObject data, int retries = 5, int delayMs = 20) {
			for (int i = 0; i < retries; i++) {
				try {
					Clipboard.SetDataObject(data, true);
					return;
				} catch (Exception ex) {
					if (i == retries - 1) {
						LogService.Warn($"Failed to restore clipboard: {ex.Message}");
						return;
					}

					await Task.Delay(delayMs);
				}
			}
		}

		private static bool IsModifierPressed() {
			return (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0 ||
				(GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0 ||
				(GetAsyncKeyState(VK_MENU) & 0x8000) != 0 ||
				(GetAsyncKeyState(0x5B) & 0x8000) != 0 ||
				(GetAsyncKeyState(0x5C) & 0x8000) != 0;
		}

		private static void SelectLastInputCharacters(string text) {
			// Normalize CRLF to LF because text editors traverse a line break with a single arrow keystroke.
			// StringInfo counts grapheme clusters (surrogates and combining diacritics collapse to 1 each).
			string normalized = text.Replace("\r\n", "\n");
			int count = new StringInfo(normalized).LengthInTextElements;
			if (count <= 0 || count > 300)
				return;

			var inputs = new List<INPUT>(count * 2 + 2) {
				CreateInput(VK_SHIFT, isKeyUp: false)
			};

			for (int i = 0; i < count; i++) {
				inputs.Add(CreateInput(VK_LEFT, isKeyUp: false, isExtended: true));
				inputs.Add(CreateInput(VK_LEFT, isKeyUp: true, isExtended: true));
			}

			inputs.Add(CreateInput(VK_SHIFT, isKeyUp: true));

			_ = SendInput((uint)inputs.Count, [.. inputs], Marshal.SizeOf<INPUT>());
		}

		private static IntPtr GetFocusedOrForegroundWindow(out uint threadId) {
			IntPtr foreground = GetForegroundWindow();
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

		private static void ChangeKeyboardLayout(IntPtr hwnd, ushort targetLangId, IntPtr preferredHkl) {
			IntPtr hkl = preferredHkl != IntPtr.Zero ? preferredHkl : ResolveHkl(targetLangId);
			if (hkl == IntPtr.Zero)
				return;

			IntPtr focusHwnd = GetFocusedOrForegroundWindow(out _);
			if (focusHwnd != IntPtr.Zero && focusHwnd != hwnd)
				PostMessage(focusHwnd, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl);

			PostMessage(hwnd, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl);
		}

		private static IntPtr ResolveHkl(ushort targetLangId) {
			int count = GetKeyboardLayoutList(0, null);
			if (count <= 0)
				return IntPtr.Zero;

			var hkls = new IntPtr[count];
			GetKeyboardLayoutList(count, hkls);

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

		private const byte VK_SHIFT = 0x10;
		private const byte VK_CONTROL = 0x11;
		private const byte VK_MENU = 0x12;
		private const byte VK_LEFT = 0x25;
		private const byte VK_C = 0x43;
		private const byte VK_V = 0x56;
		private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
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

		private static INPUT CreateInput(ushort vk, bool isKeyUp, bool isExtended = false) {
			uint flags = (isKeyUp ? KEYEVENTF_KEYUP : 0) | (isExtended ? KEYEVENTF_EXTENDEDKEY : 0);
			return new INPUT {
				type = INPUT_KEYBOARD,
				u = new InputUnion {
					ki = new KEYBDINPUT {
						wVk = vk,
						wScan = (ushort)MapVirtualKey(vk, MAPVK_VK_TO_VSC),
						dwFlags = flags,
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
