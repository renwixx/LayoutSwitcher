using Switcher.Models;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;

namespace Switcher.Services {
	public class KeyboardHookService : IDisposable {
		public event Action<string>? OnDisplayUpdated;
		public event Action<string>? OnStatusUpdated;
		public event Action? OnListeningStopped;
		public event Action? OnListeningCanceled;
		public event Action<List<int>>? OnHotkeyCaptured;
		public event Action<int>? OnSingleKeyCaptured;
		public event Action? OnSingleKeyCleared;
		public event Action? OnNavigationHotkeyPressed;
		public event Action? OnHotkeyHeldDown;
		public event Action? OnHotkeyReleased;
		public event Action? OnHotkeyCanceled;

		private IntPtr _hookId = IntPtr.Zero;
		private readonly LowLevelKeyboardProc _proc;
		private bool _isCapturing = false;
		private bool _captureSingle = false;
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

		public void StartCapturing(bool singleKey = false) {
			lock (_captureLock) {
				StopCapturingLocked(notify: false);

				_isCapturing = true;
				_captureSingle = singleKey;
				_capturedVkCodes.Clear();
				_pressedKeys.Clear();
				_eatenKeys.Clear();
				_isHotkeyHeld = false;

				ResetCaptureTimeoutLocked();
			}
		}

		public void StopCapturing() {
			lock (_captureLock)
				StopCapturingLocked(notify: true);
		}

		private void StopCapturingLocked(bool notify = true) {
			if (!_isCapturing)
				return;

			_isCapturing = false;
			_listenCts?.Cancel();
			_listenCts?.Dispose();
			_listenCts = null;

			if (notify) {
				OnStatusUpdated?.Invoke("Idling...");
				OnListeningStopped?.Invoke();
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

					// Dispatcher.InvokeAsync guarantees UI-thread execution — sequentially
					// with the hook callback. No cross-thread contention, no lock needed.
					await Application.Current.Dispatcher.InvokeAsync(() => {
						lock (_captureLock) {
							if (_isCapturing && !token.IsCancellationRequested) {
								if (_captureSingle) {
									if (_capturedVkCodes.Count > 0)
										OnSingleKeyCaptured?.Invoke(_capturedVkCodes[0]);
									else
										OnListeningCanceled?.Invoke();
								} else {
									if (IsValidCapturedHotkey())
										OnHotkeyCaptured?.Invoke([.. _capturedVkCodes]);
									else
										OnListeningCanceled?.Invoke();
								}
								StopCapturingLocked(notify: true);
							}
						}
					});
				} catch (OperationCanceledException) { }
			}, token);
		}

		private bool IsValidCapturedHotkey() {
			return _capturedVkCodes.Count >= 2 ||
				(_capturedVkCodes.Count == 1 && IsAllowedSingleHotkey(_capturedVkCodes[0]));
		}

		private static bool IsAllowedSingleHotkey(int vk) {
			return vk is 0x14 or 0x13 or 0x91 or 0x2D or (>= 0x70 and <= 0x87);
		}

		private static bool IsModifierKey(int vk) {
			return vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or (>= 0xA0 and <= 0xA5);
		}

		private void PruneReleasedKeys(int currentVk) {
			if (_isHotkeyHeld || _isCapturing)
				return;

			_pressedKeys.RemoveWhere(vk => vk != currentVk && !_eatenKeys.Contains(vk) && (GetAsyncKeyState(vk) & 0x8000) == 0);
		}

		private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam) {
			if (nCode >= 0) {
				var hookStruct = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
				int vkCode = (int)hookStruct.vkCode;

				if ((hookStruct.flags & 0x10) != 0)
					return CallNextHookEx(_hookId, nCode, wParam, lParam);

				bool isKeyDown = wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN;
				bool isKeyUp = wParam == (IntPtr)WM_KEYUP || wParam == (IntPtr)WM_SYSKEYUP;

				if (isKeyUp && _eatenKeys.Remove(vkCode)) {
					_pressedKeys.Remove(vkCode);

					lock (_captureLock) {
						if (_isCapturing && !_captureSingle && _pressedKeys.Count == 0)
							if (IsValidCapturedHotkey()) {
								OnHotkeyCaptured?.Invoke([.. _capturedVkCodes]);
								StopCapturingLocked(notify: true);
							} else
								_capturedVkCodes.Clear();
					}

					if (_isHotkeyHeld && !IsHotkeyStillHeld()) {
						_isHotkeyHeld = false;
						OnHotkeyReleased?.Invoke();
					}

					if (!IsModifierKey(vkCode))
						return (IntPtr)1;

					return CallNextHookEx(_hookId, nCode, wParam, lParam);
				}

				if (isKeyDown) {
					PruneReleasedKeys(vkCode);
					_pressedKeys.Add(vkCode);

					// All capture state lives on the UI thread; the timer now dispatches
					// via Dispatcher.InvokeAsync, so there is no background-thread contention.
					lock (_captureLock) {
						if (_isCapturing) {
							_eatenKeys.Add(vkCode);

							if (vkCode == 0x1B) {
								OnListeningCanceled?.Invoke();
								StopCapturingLocked(notify: true);
								return (IntPtr)1;
							}

							if (_captureSingle && vkCode is 0x08 or 0x2E) {
								OnSingleKeyCleared?.Invoke();
								StopCapturingLocked(notify: true);
								return (IntPtr)1;
							}

							if (!_capturedVkCodes.Contains(vkCode) && _capturedVkCodes.Count < 5) {
								_capturedVkCodes.Add(vkCode);
								InvokeUpdateDisplay();

								if (_captureSingle) {
									OnSingleKeyCaptured?.Invoke(vkCode);
									StopCapturingLocked(notify: true);
									return (IntPtr)1;
								}

								if (_capturedVkCodes.Count >= 5) {
									OnHotkeyCaptured?.Invoke([.. _capturedVkCodes]);
									StopCapturingLocked(notify: true);
									return (IntPtr)1;
								}
							}

							ResetCaptureTimeoutLocked();
							return (IntPtr)1;
						}
					}

					if (_isHotkeyHeld) {
						if (_config.NavigationKey.HasValue && NormalizeKey(vkCode) == NormalizeKey(_config.NavigationKey.Value)) {
							_eatenKeys.Add(vkCode);
							OnNavigationHotkeyPressed?.Invoke();
							return (IntPtr)1;
						}

						if (_normalizedHotkey.Contains(NormalizeKey(vkCode))) {
							if (!IsModifierKey(vkCode)) {
								_eatenKeys.Add(vkCode);
								return (IntPtr)1;
							}
							return CallNextHookEx(_hookId, nCode, wParam, lParam);
						}

						_isHotkeyHeld = false;
						OnHotkeyCanceled?.Invoke();
						if (vkCode == 0x1B) {
							_eatenKeys.Add(vkCode);
							return (IntPtr)1;
						}
					} else if (_normalizedHotkey.Count > 0 && IsHotkeyExactMatch()) {
						_isHotkeyHeld = true;
						OnHotkeyHeldDown?.Invoke();
						if (!IsModifierKey(vkCode)) {
							_eatenKeys.Add(vkCode);
							return (IntPtr)1;
						}
					}
				} else if (isKeyUp) {
					_pressedKeys.Remove(vkCode);

					if (_isHotkeyHeld && !IsHotkeyStillHeld()) {
						_isHotkeyHeld = false;
						OnHotkeyReleased?.Invoke();
					}
				}
			}

			return CallNextHookEx(_hookId, nCode, wParam, lParam);
		}

		private bool IsHotkeyStillHeld() {
			if (_normalizedHotkey.Count == 0)
				return false;

			foreach (var key in _normalizedHotkey) {
				bool isFound = false;
				foreach (var pk in _pressedKeys)
					if (NormalizeKey(pk) == key) {
						isFound = true;
						break;
					}

				if (!isFound)
					return false;
			}

			return true;
		}

		private bool IsHotkeyExactMatch() {
			if (!IsHotkeyStillHeld())
				return false;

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

		// WH_KEYBOARD_LL invalidates on sleep/resume — reinstall the hook after wake
		public void Reinstall() {
			if (_hookId != IntPtr.Zero) {
				UnhookWindowsHookEx(_hookId);
				_hookId = IntPtr.Zero;
			}
			_hookId = SetHook(_proc);
			ClearPressedKeys();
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
