using Switcher.Models;
using System.Runtime.InteropServices;
using System.Windows.Input;

namespace Switcher.Services {
	public class KeyboardHookService : IDisposable {
		public event Action<string>? OnDisplayUpdated;
		public event Action<string>? OnStatusUpdated;
		public event Action? OnListeningStopped;
		public event Action? OnListeningCanceled;
		public event Action<List<int>>? OnHotkeyCaptured;
		public event Action? OnHotkeyHeldDown;
		public event Action? OnHotkeyReleased;

		private IntPtr _hookId = IntPtr.Zero;
		private readonly LowLevelKeyboardProc _proc;
		private bool _isCapturing = false;
		private readonly Lock _captureLock = new();

		private readonly List<int> _capturedVkCodes = [];
		private readonly HashSet<int> _pressedKeys = [];
		private readonly HashSet<int> _eatenKeys = [];
		private HashSet<int> _normalizedHotkey = [];

		private AppConfig _config = new();
		private CancellationTokenSource? _listenCts;
		private bool _isHotkeyHeld = false;

		public KeyboardHookService() {
			_proc = HookCallback;
			_hookId = SetHook(_proc);
		}

		public void SetConfig(AppConfig config) {
			_config = config;
			_normalizedHotkey = _config.HotkeyKeys?.Select(NormalizeKey).ToHashSet() ?? [];
		}

		public string? GetCurrentBindingText() {
			if (_config.HotkeyKeys == null || _config.HotkeyKeys.Count == 0)
				return null;

			var keyNames = _config.HotkeyKeys
							.Select(vk => KeyInterop.KeyFromVirtualKey(vk).ToString());
			return string.Join(" + ", keyNames);
		}

		public void StartCapturing() {
			lock (_captureLock) {
				StopCapturingLocked();

				_isCapturing = true;
				_capturedVkCodes.Clear();
				_pressedKeys.Clear();
				_eatenKeys.Clear();
				_isHotkeyHeld = false;

				ResetCaptureTimeoutLocked();
			}
		}

		public void StopCapturing() {
			lock (_captureLock) {
				StopCapturingLocked();
			}
		}

		private void StopCapturingLocked() {
			if (!_isCapturing)
				return;

			_isCapturing = false;
			_listenCts?.Cancel();
			_listenCts?.Dispose();
			_listenCts = null;

			OnStatusUpdated?.Invoke("Idling...");
			OnListeningStopped?.Invoke();
		}

		private void ResetCaptureTimeout() {
			lock (_captureLock) {
				ResetCaptureTimeoutLocked();
			}
		}

		private void ResetCaptureTimeoutLocked() {
			_listenCts?.Cancel();
			_listenCts?.Dispose();
			_listenCts = new CancellationTokenSource();
			var token = _listenCts.Token;

			_ = Task.Run(async () => {
				try {
					for (int i = 5; i > 0; i--) {
						token.ThrowIfCancellationRequested();
						OnStatusUpdated?.Invoke($"Listening... ({i})");
						await Task.Delay(TimeSpan.FromSeconds(1), token);
					}

					lock (_captureLock) {
						if (_isCapturing && !token.IsCancellationRequested) {
							if (_capturedVkCodes.Count >= 2 || (_capturedVkCodes.Count == 1 && _capturedVkCodes[0] == 0x14))

								OnHotkeyCaptured?.Invoke([.. _capturedVkCodes]);

							else

								OnListeningCanceled?.Invoke();


							StopCapturingLocked();
						}
					}
				} catch (OperationCanceledException) { }
			}, token);
		}

		private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam) {
			if (nCode >= 0) {
				var hookStruct = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
				int vkCode = (int)hookStruct.vkCode;

				if ((hookStruct.flags & 0x10) != 0)

					return CallNextHookEx(_hookId, nCode, wParam, lParam);


				bool isKeyDown = wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN;
				bool isKeyUp = wParam == (IntPtr)WM_KEYUP || wParam == (IntPtr)WM_SYSKEYUP;

				if (isKeyUp && _eatenKeys.Contains(vkCode)) {
					_eatenKeys.Remove(vkCode);
					_pressedKeys.Remove(vkCode);

					if (_isHotkeyHeld && !IsHotkeyMatch()) {
						_isHotkeyHeld = false;
						OnHotkeyReleased?.Invoke();
					}

					return (IntPtr)1;
				}

				if (isKeyDown) {
					_pressedKeys.Add(vkCode);

					lock (_captureLock) {
						if (_isCapturing) {
							_eatenKeys.Add(vkCode);

							if (vkCode == 0x1B) {
								if (_capturedVkCodes.Count >= 2 || (_capturedVkCodes.Count == 1 && _capturedVkCodes[0] == 0x14))
									OnHotkeyCaptured?.Invoke([.. _capturedVkCodes]);
								else
									OnListeningCanceled?.Invoke();

								StopCapturingLocked();
								return (IntPtr)1;
							}

							if (!_capturedVkCodes.Contains(vkCode) && _capturedVkCodes.Count < 5) {
								_capturedVkCodes.Add(vkCode);
								InvokeUpdateDisplay();

								if (_capturedVkCodes.Count >= 5) {
									OnHotkeyCaptured?.Invoke([.. _capturedVkCodes]);
									StopCapturingLocked();
									return (IntPtr)1;
								}
							}

							ResetCaptureTimeoutLocked();
							return (IntPtr)1;
						}
					}

					if (_config.HotkeyKeys != null && _config.HotkeyKeys.Count > 0)

						if (IsHotkeyMatch()) {
							if (!_isHotkeyHeld) {
								_isHotkeyHeld = true;
								OnHotkeyHeldDown?.Invoke();
							}
							_eatenKeys.Add(vkCode);
							return (IntPtr)1;
						}

				} else if (isKeyUp) {
					_pressedKeys.Remove(vkCode);

					if (_isHotkeyHeld && !IsHotkeyMatch()) {
						_isHotkeyHeld = false;
						OnHotkeyReleased?.Invoke();
					}
				}
			}

			return CallNextHookEx(_hookId, nCode, wParam, lParam);
		}

		private bool IsHotkeyMatch() {
			if (_normalizedHotkey.Count == 0)
				return false;

			int matchCount = 0;
			foreach (var key in _normalizedHotkey) {
				bool found = false;
				foreach (var pk in _pressedKeys)

					if (NormalizeKey(pk) == key) {
						found = true;
						break;
					}


				if (found)

					matchCount++;

				else

					return false;

			}

			foreach (var pk in _pressedKeys)

				if (!_normalizedHotkey.Contains(NormalizeKey(pk)))
					return false;


			return true;
		}

		public static int NormalizeKey(int vkCode) {
			return vkCode switch {

				0xA0 or 0xA1 => 0x10,

				0xA2 or 0xA3 => 0x11,

				0xA4 or 0xA5 => 0x12,
				_ => vkCode,
			};
		}

		private void InvokeUpdateDisplay() {
			var keyNames = _capturedVkCodes
				.Select(vk => KeyInterop.KeyFromVirtualKey(vk).ToString());
			var combined = string.Join(" + ", keyNames);
			OnDisplayUpdated?.Invoke(combined);
		}

		public void ClearPressedKeys() {
			_pressedKeys.Clear();
			_eatenKeys.Clear();
			_isHotkeyHeld = false;
		}

		protected virtual void Dispose(bool disposing) {
			if (disposing)

				StopCapturing();

			if (_hookId != IntPtr.Zero) {
				UnhookWindowsHookEx(_hookId);
				_hookId = IntPtr.Zero;
			}
		}

		public void Dispose() {
			Dispose(true);
			GC.SuppressFinalize(this);
		}

		~KeyboardHookService() {
			Dispose(false);
		}

		[StructLayout(LayoutKind.Sequential)]
		public struct KBDLLHOOKSTRUCT {
			public uint vkCode;
			public uint scanCode;
			public uint flags;
			public uint time;
			public IntPtr dwExtraInfo;
		}

		private const int WH_KEYBOARD_LL = 13;
		private const int WM_KEYDOWN = 0x0100;
		private const int WM_KEYUP = 0x0101;
		private const int WM_SYSKEYDOWN = 0x0104;
		private const int WM_SYSKEYUP = 0x0105;

		private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

		private static IntPtr SetHook(LowLevelKeyboardProc proc) {
			using var curProcess = System.Diagnostics.Process.GetCurrentProcess();
			using var curModule = curProcess.MainModule!;
			return SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(curModule.ModuleName), 0);
		}

		[DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
		private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

		[DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool UnhookWindowsHookEx(IntPtr hhk);

		[DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
		private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
		private static extern IntPtr GetModuleHandle(string lpModuleName);

		[DllImport("user32.dll")]
		private static extern short GetAsyncKeyState(int vKey);
	}
}
