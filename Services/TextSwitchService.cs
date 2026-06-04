using System.Runtime.InteropServices;
using System.Windows;

namespace Switcher.Services {
	public class TextSwitchService(LayoutConverterService layoutConverter) {
		public string? GetCurrentLayoutName() {
			IntPtr activeWindow = GetForegroundWindow();
			if (activeWindow == IntPtr.Zero)
				return null;

			uint threadId = GetWindowThreadProcessId(activeWindow, out _);
			IntPtr layout = GetKeyboardLayout(threadId);

			ushort langId = (ushort)(layout.ToInt64() & 0xFFFF);
			return layoutConverter.GetLayoutNameByLangId(langId);
		}

		public async Task SwitchToSpecificLayoutAsync(string targetLayoutName, bool changeLanguage) {

			await WaitUntilModifiersReleased();

			IntPtr activeWindow = GetForegroundWindow();
			if (activeWindow == IntPtr.Zero)


				return;


			try {

				IDataObject? oldClipboardData = await GetClipboardDataObjectWithRetryAsync();

				Clipboard.Clear();

				await SendCtrlCAsync();

				await Task.Delay(50);

				string selectedText = await GetClipboardTextWithRetryAsync();
				if (string.IsNullOrEmpty(selectedText)) {

					if (oldClipboardData != null)
						await SetClipboardDataObjectWithRetryAsync(oldClipboardData);
					return;
				}

				string convertedText = layoutConverter.ConvertToTarget(selectedText, targetLayoutName, out ushort targetLangId);

				if (convertedText == selectedText) {

					if (oldClipboardData != null)
						await SetClipboardDataObjectWithRetryAsync(oldClipboardData);
					return;
				}

				await SetClipboardTextWithRetryAsync(convertedText);

				await SendCtrlVAsync();

				await Task.Delay(50);

				SelectLastInputCharacters(convertedText.Length);

				if (changeLanguage && targetLangId != 0)


					ChangeKeyboardLayout(activeWindow, targetLangId);


				if (oldClipboardData != null)


					_ = Task.Run(async () => {
						await Task.Delay(200);

						await Application.Current.Dispatcher.InvokeAsync(async () => {

							await SetClipboardDataObjectWithRetryAsync(oldClipboardData);

						});
					});

				else {

				}
			} catch (Exception) {

			}
		}

		private static async Task WaitUntilModifiersReleased() {
			var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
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
					Clipboard.SetText(text);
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

		private static async Task SendCtrlCAsync() {
			keybd_event(VK_CONTROL, 0, 0, 0);
			keybd_event(VK_C, 0, 0, 0);
			await Task.Delay(100);
			keybd_event(VK_C, 0, KEYEVENTF_KEYUP, 0);
			keybd_event(VK_CONTROL, 0, KEYEVENTF_KEYUP, 0);
		}

		private static async Task SendCtrlVAsync() {
			keybd_event(VK_CONTROL, 0, 0, 0);
			keybd_event(VK_V, 0, 0, 0);
			await Task.Delay(100);
			keybd_event(VK_V, 0, KEYEVENTF_KEYUP, 0);
			keybd_event(VK_CONTROL, 0, KEYEVENTF_KEYUP, 0);
		}

		private static bool IsModifierPressed() {
			return (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0 ||
				   (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0 ||
				   (GetAsyncKeyState(VK_MENU) & 0x8000) != 0 ||
				   (GetAsyncKeyState(0x5B) & 0x8000) != 0 ||
				   (GetAsyncKeyState(0x5C) & 0x8000) != 0;
		}

		private static void SelectLastInputCharacters(int count) {
			if (count <= 0)
				return;

			var inputs = new System.Collections.Generic.List<INPUT>();

			for (int i = 0; i < count; i++) {
				inputs.Add(CreateInput(VK_LEFT, false));
				inputs.Add(CreateInput(VK_LEFT, true));
			}

			inputs.Add(CreateInput(VK_SHIFT, false));

			for (int i = 0; i < count; i++) {
				inputs.Add(CreateInput(VK_RIGHT, false));
				inputs.Add(CreateInput(VK_RIGHT, true));
			}

			inputs.Add(CreateInput(VK_SHIFT, true));

			var _ = SendInput((uint)inputs.Count, [.. inputs], Marshal.SizeOf<INPUT>());
		}

		private static void ChangeKeyboardLayout(IntPtr hwnd, ushort targetLangId) {
			IntPtr targetLayout = (IntPtr)((targetLangId << 16) | targetLangId);
			PostMessage(hwnd, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, targetLayout);
		}

		private const byte VK_SHIFT = 0x10;
		private const byte VK_CONTROL = 0x11;
		private const byte VK_MENU = 0x12;
		private const byte VK_LEFT = 0x25;
		private const byte VK_RIGHT = 0x27;
		private const byte VK_C = 0x43;
		private const byte VK_V = 0x56;
		private const uint KEYEVENTF_KEYUP = 0x0002;
		private const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;
		private const uint INPUT_KEYBOARD = 1;

		[StructLayout(LayoutKind.Sequential)]
		public struct INPUT {
			public uint type;
			public KEYBDINPUT ki;
		}

		[StructLayout(LayoutKind.Sequential)]
		public struct KEYBDINPUT {
			public ushort wVk;
			public ushort wScan;
			public uint dwFlags;
			public uint time;
			public IntPtr dwExtraInfo;
		}

		private static INPUT CreateInput(ushort vk, bool isKeyUp) {
			return new INPUT {
				type = INPUT_KEYBOARD,
				ki = new KEYBDINPUT {
					wVk = vk,
					dwFlags = isKeyUp ? KEYEVENTF_KEYUP : 0
				}
			};
		}

		[DllImport("user32.dll")]
		private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, int dwExtraInfo);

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
		private static extern IntPtr GetKeyboardLayout(uint idThread);

		[DllImport("user32.dll")]
		private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
	}
}
