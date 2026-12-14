using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;

namespace Switcher.Services {
	public class TextSwitchService(LayoutConverterService layoutConverter) {
		private readonly SemaphoreSlim _switchLock = new(1, 1);

		public string? GetCurrentLayoutName() {
			IntPtr targetWindow = GetFocusedOrForegroundWindow(out uint threadId);
			if (targetWindow == IntPtr.Zero)
				return null;

			IntPtr layout = GetKeyboardLayout(threadId);
			ushort langId = (ushort)(layout.ToInt64() & 0xFFFF);

			return layoutConverter.GetLayoutNameByLangId(langId);
		}

		public async Task SwitchToSpecificLayoutAsync(
			string targetLayoutName,
			bool changeLanguage,
			IEnumerable<string>? activeLayouts = null
		) {
			// Drop concurrent calls immediately — don't queue them
			if (!await _switchLock.WaitAsync(0))
				return;

			try {
				await WaitUntilModifiersReleased();

				IntPtr activeWindow = GetForegroundWindow();
				if (activeWindow == IntPtr.Zero)
					return;

				string? currentLayoutName = GetCurrentLayoutName();
				IDataObject? oldClipboardData = await GetClipboardDataObjectWithRetryAsync();

				try {
					Clipboard.Clear();
				} catch (Exception) {
				}

				uint seqBefore = GetClipboardSequenceNumber();
				SendInput((uint)_ctrlC.Length, _ctrlC, Marshal.SizeOf<INPUT>());
				bool isChanged = await WaitForClipboardChangeAsync(seqBefore, timeoutMs: 300);
				if (!isChanged) {
					if (oldClipboardData != null)
						await SetClipboardDataObjectWithRetryAsync(oldClipboardData);
					return;
				}

				string selectedText = await GetClipboardTextWithRetryAsync();
				if (string.IsNullOrEmpty(selectedText)) {
					if (oldClipboardData != null)
						await SetClipboardDataObjectWithRetryAsync(oldClipboardData);
					return;
				}

				string convertedText = layoutConverter.ConvertToTarget(
					selectedText,
					targetLayoutName,
					out ushort targetLangId,
					activeLayouts,
					currentLayoutName
				);

				if (convertedText == selectedText) {
					if (oldClipboardData != null)
						await SetClipboardDataObjectWithRetryAsync(oldClipboardData);
					return;
				}

				await SetClipboardTextWithRetryAsync(convertedText);

				SendInput((uint)_ctrlV.Length, _ctrlV, Marshal.SizeOf<INPUT>());
				await Task.Delay(60);

				SelectLastInputCharacters(convertedText);

				if (changeLanguage && targetLangId != 0)
					ChangeKeyboardLayout(activeWindow, targetLangId);

				if (oldClipboardData != null) {
					await Task.Delay(120);
					await SetClipboardDataObjectWithRetryAsync(oldClipboardData);
				}
			} catch (Exception) {
			} finally {
				_switchLock.Release();
			}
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

		private static async Task WaitUntilModifiersReleased() {
			using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
			try {
				while (IsModifierPressed()) {
					if (cts.Token.IsCancellationRequested)
						break;
					await Task.Delay(10, cts.Token);
				}
			} catch (TaskCanceledException) { }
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

		private static async Task SetClipboardTextWithRetryAsync(string text, int retries = 5, int delayMs = 20) {
			for (int i = 0; i < retries; i++)
				try {
					var data = new DataObject();
					data.SetText(text);
					// Prevent temporary conversion text from polluting Windows Clipboard History (Win+V) and Cloud Sync
					data.SetData("ExcludeClipboardContentFromMonitorProcessing", true);
					data.SetData("CanIncludeInClipboardHistory", 0);
					data.SetData("CanUploadToCloudClipboard", 0);
					Clipboard.SetDataObject(data, false);
					return;
				} catch (Exception) {
					if (i == retries - 1)
						throw;
					await Task.Delay(delayMs);
				}
		}

		private static async Task<IDataObject?> GetClipboardDataObjectWithRetryAsync(int retries = 5, int delayMs = 20) {
			for (int i = 0; i < retries; i++)
				try {
					var current = Clipboard.GetDataObject();
					if (current == null)
						return null;

					var backup = new DataObject();
					var formats = current.GetFormats(false);

					foreach (var format in formats)
						try {
							var data = current.GetData(format, false);
							if (data != null)
								backup.SetData(format, data, false);
						} catch (Exception) {
						}

					backup.SetData("ExcludeClipboardContentFromMonitorProcessing", true);
					backup.SetData("CanIncludeInClipboardHistory", 0);
					backup.SetData("CanUploadToCloudClipboard", 0);

					return backup;
				} catch (Exception) {
					if (i == retries - 1)
						return null;

					await Task.Delay(delayMs);
				}

			return null;
		}

		private static async Task SetClipboardDataObjectWithRetryAsync(IDataObject data, int retries = 5, int delayMs = 20) {
			for (int i = 0; i < retries; i++)
				try {
					Clipboard.SetDataObject(data, true);
					return;
				} catch (Exception) {
					if (i == retries - 1)
						return;

					await Task.Delay(delayMs);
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
				CreateInput(VK_SHIFT, false)
			};

			for (int i = 0; i < count; i++) {
				inputs.Add(CreateInput(VK_LEFT, false));
				inputs.Add(CreateInput(VK_LEFT, true));
			}

			inputs.Add(CreateInput(VK_SHIFT, true));

			var _ = SendInput((uint)inputs.Count, [.. inputs], Marshal.SizeOf<INPUT>());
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

		private static void ChangeKeyboardLayout(IntPtr hwnd, ushort targetLangId) {
			IntPtr hkl = ResolveHkl(targetLangId);
			if (hkl == IntPtr.Zero)
				return;

			IntPtr focusHwnd = GetFocusedOrForegroundWindow(out _);
			if (focusHwnd != IntPtr.Zero && focusHwnd != hwnd)
				PostMessage(focusHwnd, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl);

			PostMessage(hwnd, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl);
			PostMessage(hwnd, WM_INPUTLANGCHANGE, IntPtr.Zero, hkl);
		}

		// Returns a valid HKL for the given langId, or Zero if the layout is not available.
		private static IntPtr ResolveHkl(ushort targetLangId) {
			int count = GetKeyboardLayoutList(0, null);
			if (count <= 0)
				return IntPtr.Zero;

			var hkls = new IntPtr[count];
			GetKeyboardLayoutList(count, hkls);

			foreach (var h in hkls)
				if ((h.ToInt64() & 0xFFFF) == targetLangId)
					return h;

			ushort primary = (ushort)(targetLangId & 0x03FF);
			foreach (var h in hkls)
				if ((h.ToInt64() & 0x03FF) == primary)
					return h;

			return IntPtr.Zero;
		}

		private const byte VK_SHIFT = 0x10;
		private const byte VK_CONTROL = 0x11;
		private const byte VK_MENU = 0x12;
		private const byte VK_LEFT = 0x25;
		private const byte VK_C = 0x43;
		private const byte VK_V = 0x56;
		private const uint KEYEVENTF_KEYUP = 0x0002;
		private const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;
		private const uint WM_INPUTLANGCHANGE = 0x0051;
		private const uint INPUT_KEYBOARD = 1;

		[StructLayout(LayoutKind.Sequential)]
		public struct INPUT {
			public uint type;
			public InputUnion u;
		}

		[StructLayout(LayoutKind.Explicit)]
		public struct InputUnion {
			[FieldOffset(0)]
			public KEYBDINPUT ki;
			[FieldOffset(0)]
			public MOUSEINPUT mi;
			[FieldOffset(0)]
			public HARDWAREINPUT hi;
		}

		[StructLayout(LayoutKind.Sequential)]
		public struct MOUSEINPUT {
			public int dx;
			public int dy;
			public uint mouseData;
			public uint dwFlags;
			public uint time;
			public IntPtr dwExtraInfo;
		}

		[StructLayout(LayoutKind.Sequential)]
		public struct HARDWAREINPUT {
			public uint uMsg;
			public ushort wParamL;
			public ushort wParamH;
		}

		[StructLayout(LayoutKind.Sequential)]
		public struct KEYBDINPUT {
			public ushort wVk;
			public ushort wScan;
			public uint dwFlags;
			public uint time;
			public IntPtr dwExtraInfo;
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

		private static INPUT CreateInput(ushort vk, bool isKeyUp) {
			return new INPUT {
				type = INPUT_KEYBOARD,
				u = new InputUnion {
					ki = new KEYBDINPUT {
						wVk = vk,
						dwFlags = isKeyUp ? KEYEVENTF_KEYUP : 0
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
		private static extern uint GetClipboardSequenceNumber();
	}
}
