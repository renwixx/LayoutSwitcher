using Microsoft.Win32;
using Switcher.Models;
using System.Runtime.InteropServices;
using System.Windows.Input;

namespace Switcher.Services {
	internal interface IKeyboardPlatform {
		bool IsKeyPhysicallyDown(int vk);
		void SendMenuMaskKey();
		Task DelayAsync(TimeSpan delay, CancellationToken token);
	}

	public sealed class KeyboardHookService : IDisposable {
		// Unique marker embedded in dwExtraInfo of Switcher's own SendInput calls so the hook
		// ignores only Switcher-injected keys while still working with AHK / key remappers.
		public static readonly IntPtr NativeInputMarker = new(0x53574954);

		public event Action<string>? DisplayUpdated;
		public event Action<string>? StatusUpdated;
		public event Action? ListeningStopped;
		public event Action? ListeningCanceled;
		public event Action<List<int>>? HotkeyCaptured;
		public event Action<int>? SingleKeyCaptured;
		public event Action? SingleKeyCleared;
		public event Action? NavigationHotkeyPressed;
		public event Action? BufferModeTogglePressed;
		public event Action? HotkeyHeldDown;
		public event Action? HotkeyReleased;
		public event Action? HotkeyCanceled;
		public event Action<int>? HookInstallFailed;

		private readonly Lock _stateLock = new();
		private readonly IKeyboardPlatform _platform;
		private readonly LowLevelKeyboardProc _proc;
		private readonly ManualResetEventSlim? _threadReady;
		private readonly Thread? _hookThread;
		private readonly Timer? _watchdogTimer;

		private IntPtr _hookId = IntPtr.Zero;
		private uint _hookThreadId;
		private volatile bool _disposed;
		private volatile bool _isPaused;
		private volatile bool _isHookInstalled;

		private bool _isCapturing;
		private bool _captureSingle;
		private long _captureGeneration;
		private bool _isHotkeyHeld;

		private readonly List<int> _capturedVkCodes = [];
		private readonly HashSet<int> _pressedKeys = [];
		private readonly HashSet<int> _eatenKeys = [];
		private readonly HashSet<int> _suppressedUntilUp = [];
		private HashSet<int> _activeHotkey = [];
		private bool _distinguishLeftRight;

		private AppConfig _config = new();
		private CancellationTokenSource? _listenCts;
		internal Task? CaptureTimeoutTask { get; private set; }

		public bool IsHookInstalled => _isHookInstalled;

		public bool IsPaused {
			get => _isPaused;
			set {
				bool shouldCancelHeld = false;
				lock (_stateLock) {
					_isPaused = value;
					if (value && _isHotkeyHeld) {
						_isHotkeyHeld = false;
						MoveStillHeldEatenKeysToSuppressedLocked();
						shouldCancelHeld = true;
					}
				}

				if (shouldCancelHeld)
					HotkeyCanceled?.Invoke();
			}
		}

		public KeyboardHookService() : this(Win32KeyboardPlatform.Instance, installHook: true) {
		}

		internal KeyboardHookService(IKeyboardPlatform platform, bool installHook = false) {
			_platform = platform;
			_proc = HookCallback;

			if (!installHook)
				return;

			_threadReady = new ManualResetEventSlim(false);
			_hookThread = new Thread(HookThreadLoop) {
				Name = "KeyboardHookThread",
				IsBackground = true,
				Priority = ThreadPriority.AboveNormal
			};
			_hookThread.Start();
			_threadReady.Wait(TimeSpan.FromSeconds(3));

			// Periodically refresh the hook while idle to self-heal if Windows ever drops WH_KEYBOARD_LL silently.
			_watchdogTimer = new Timer(WatchdogTick, null, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5));
		}

		private void HookThreadLoop() {
			// Force creation of a Win32 message queue before signaling readiness.
			PeekMessage(out _, IntPtr.Zero, 0, 0, PM_NOREMOVE);
			_hookThreadId = GetCurrentThreadId();

			InstallHookOnCurrentThread();
			_threadReady?.Set();

			while (GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0) {
				if (msg.message == WM_APP_REINSTALL) {
					ReinstallHookOnCurrentThread();
					continue;
				}

				TranslateMessage(ref msg);
				DispatchMessage(ref msg);
			}

			UninstallHookOnCurrentThread();
		}

		private void InstallHookOnCurrentThread() {
			_hookId = SetHook(_proc);
			if (_hookId == IntPtr.Zero) {
				int err = Marshal.GetLastWin32Error();
				_isHookInstalled = false;
				LogService.Error($"SetWindowsHookEx(WH_KEYBOARD_LL) failed with Win32 error {err}");
				HookInstallFailed?.Invoke(err);
			} else {
				_isHookInstalled = true;
				LogService.Info("WH_KEYBOARD_LL installed on dedicated hook thread");
			}
		}

		private void UninstallHookOnCurrentThread() {
			if (_hookId != IntPtr.Zero) {
				UnhookWindowsHookEx(_hookId);
				_hookId = IntPtr.Zero;
			}
			_isHookInstalled = false;
		}

		private void ReinstallHookOnCurrentThread() {
			UninstallHookOnCurrentThread();
			InstallHookOnCurrentThread();
			ClearPressedKeys();
		}

		private void WatchdogTick(object? state) {
			TryTriggerWatchdog();
		}

		internal bool TryTriggerWatchdog() {
			if (_disposed)
				return false;

			bool idle;
			lock (_stateLock)
				idle = !_isHotkeyHeld && !_isCapturing && _pressedKeys.Count == 0;

			if (!idle)
				return false;

			Reinstall();
			return true;
		}

		public void SetConfig(AppConfig config) {
			lock (_stateLock) {
				_config = config;
				_distinguishLeftRight = config.DistinguishLeftRightModifiers;
				_activeHotkey = _config.HotkeyKeys == null
					? []
					: (_distinguishLeftRight
						? _config.HotkeyKeys.ToHashSet()
						: _config.HotkeyKeys.Select(NormalizeKey).ToHashSet());
			}
		}

		public string? GetCurrentBindingText() {
			lock (_stateLock) {
				if (_config.HotkeyKeys == null || _config.HotkeyKeys.Count == 0)
					return null;

				IEnumerable<int> displayKeys = _distinguishLeftRight
					? _config.HotkeyKeys
					: _config.HotkeyKeys.Select(NormalizeKey).Distinct();
				return FormatHotkey(displayKeys);
			}
		}

		public int? GetBufferToggleVirtualKey() {
			lock (_stateLock)
				return GetBufferToggleVirtualKeyLocked();
		}

		private int? GetBufferToggleVirtualKeyLocked() {
			const int vkTab = 0x09;
			const int vkSpace = 0x20;

			if (!IsKeyUsedByBindingsLocked(vkTab))
				return vkTab;

			if (!IsKeyUsedByBindingsLocked(vkSpace))
				return vkSpace;

			return null;
		}

		private bool IsKeyUsedByBindingsLocked(int vk) {
			if (_config.NavigationKey.HasValue && NormalizeKey(_config.NavigationKey.Value) == vk)
				return true;

			return _activeHotkey.Any(k => NormalizeKey(k) == vk);
		}

		public bool OverlapsMainHotkey(int vk) {
			lock (_stateLock)
				return _activeHotkey.Any(k => KeysMatch(k, vk, _distinguishLeftRight) || KeysMatch(vk, k, _distinguishLeftRight));
		}

		public static bool HotkeyContainsKey(IEnumerable<int>? hotkey, int? key, bool distinguishLeftRight = false) {
			if (hotkey == null || !key.HasValue)
				return false;

			int target = key.Value;
			foreach (int k in hotkey) {
				if (KeysMatch(k, target, distinguishLeftRight) || KeysMatch(target, k, distinguishLeftRight))
					return true;
			}
			return false;
		}

		internal static bool KeysMatch(int configuredKey, int incomingVk, bool distinguishLeftRight) {
			if (!distinguishLeftRight)
				return NormalizeKey(configuredKey) == NormalizeKey(incomingVk);

			if (configuredKey == incomingVk)
				return true;

			// Generic Ctrl/Shift/Alt saved before enabling L/R distinction still matches both sides.
			return configuredKey is 0x10 or 0x11 or 0x12 && NormalizeKey(incomingVk) == configuredKey;
		}

		internal static bool IsValidHotkeySequence(IReadOnlyCollection<int>? keys, bool distinguishLeftRight) {
			if (keys == null || keys.Count == 0)
				return false;

			int distinctCount = distinguishLeftRight
				? keys.Distinct().Count()
				: keys.Select(NormalizeKey).Distinct().Count();

			return distinctCount >= 2 || (distinctCount == 1 && IsAllowedSingleHotkey(keys.First()));
		}

		public void StartCapturing(bool singleKey = false) {
			lock (_stateLock) {
				StopCapturingLocked(notify: false, out _);

				_isCapturing = true;
				_captureSingle = singleKey;
				_captureGeneration++;
				_capturedVkCodes.Clear();
				_pressedKeys.Clear();
				_eatenKeys.Clear();
				_suppressedUntilUp.Clear();
				_isHotkeyHeld = false;

				ResetCaptureTimeoutLocked(_captureGeneration);
			}
		}

		public void StopCapturing() {
			bool notify;
			lock (_stateLock)
				StopCapturingLocked(notify: true, out notify);

			if (notify) {
				StatusUpdated?.Invoke("Idling...");
				ListeningStopped?.Invoke();
			}
		}

		private void StopCapturingLocked(bool notify, out bool shouldNotify) {
			shouldNotify = false;
			if (!_isCapturing)
				return;

			_isCapturing = false;
			_captureGeneration++;
			_listenCts?.Cancel();
			_listenCts?.Dispose();
			_listenCts = null;
			shouldNotify = notify;
		}

		private void ResetCaptureTimeoutLocked(long generation) {
			_listenCts?.Cancel();
			_listenCts?.Dispose();
			_listenCts = new CancellationTokenSource();
			var token = _listenCts.Token;

			CaptureTimeoutTask = Task.Run(async () => {
				try {
					for (int i = 5; i > 0; i--) {
						token.ThrowIfCancellationRequested();

						bool stillValid;
						lock (_stateLock)
							stillValid = _isCapturing && _captureGeneration == generation && !token.IsCancellationRequested;

						if (!stillValid)
							return;

						StatusUpdated?.Invoke($"Listening... ({i})");
						await _platform.DelayAsync(TimeSpan.FromSeconds(1), token);
					}

					List<int>? capturedCombo = null;
					bool canceled = false;
					bool shouldNotify = false;

					lock (_stateLock) {
						if (_isCapturing && _captureGeneration == generation && !token.IsCancellationRequested) {
							if (!_captureSingle && IsValidCapturedHotkeyLocked())
								capturedCombo = [.. _capturedVkCodes];
							else
								canceled = true;

							StopCapturingLocked(notify: true, out shouldNotify);
						}
					}

					if (capturedCombo != null)
						HotkeyCaptured?.Invoke(capturedCombo);
					else if (canceled)
						ListeningCanceled?.Invoke();

					if (shouldNotify) {
						StatusUpdated?.Invoke("Idling...");
						ListeningStopped?.Invoke();
					}
				} catch (OperationCanceledException) {
				} catch (Exception ex) {
					LogService.Error("Capture timeout task error", ex);
				}
			}, token);
		}

		private bool IsValidCapturedHotkeyLocked() =>
			IsValidHotkeySequence(_capturedVkCodes, _distinguishLeftRight);

		private static bool IsAllowedSingleHotkey(int vk) {
			return vk is 0x14 or 0x13 or 0x91 or 0x2D or (>= 0x70 and <= 0x87);
		}

		private static bool IsModifierKey(int vk) {
			return vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or (>= 0xA0 and <= 0xA5);
		}

		private void PruneReleasedKeysLocked(int currentVk) {
			if (_isHotkeyHeld || _isCapturing)
				return;

			_pressedKeys.RemoveWhere(vk => vk != currentVk && !_platform.IsKeyPhysicallyDown(vk));
			_eatenKeys.RemoveWhere(vk => vk != currentVk && !_platform.IsKeyPhysicallyDown(vk));
			_suppressedUntilUp.RemoveWhere(vk => vk != currentVk && !_platform.IsKeyPhysicallyDown(vk));
		}

		private void MoveStillHeldEatenKeysToSuppressedLocked() {
			foreach (int vk in _eatenKeys) {
				if (!IsModifierKey(vk) && _platform.IsKeyPhysicallyDown(vk))
					_suppressedUntilUp.Add(vk);
			}
			_eatenKeys.Clear();
		}

		private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam) {
			if (nCode < 0)
				return CallNextHookEx(_hookId, nCode, wParam, lParam);

			var hookStruct = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
			bool eatKey = ProcessKeyEvent(nCode, (int)wParam, (int)hookStruct.vkCode, hookStruct.dwExtraInfo);
			return eatKey ? (IntPtr)1 : CallNextHookEx(_hookId, nCode, wParam, lParam);
		}

		internal bool ProcessKeyEvent(int nCode, int msg, int vkCode, IntPtr dwExtraInfo) {
			if (nCode < 0)
				return false;

			if (dwExtraInfo == NativeInputMarker)
				return false;

			bool isKeyDown = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
			bool isKeyUp = msg == WM_KEYUP || msg == WM_SYSKEYUP;

			bool eatKey = false;
			bool sendMenuMask = false;
			string? displayUpdate = null;
			bool notifyStop = false;
			bool fireCanceled = false;
			bool fireSingleCleared = false;
			int? fireSingleCaptured = null;
			List<int>? fireHotkeyCaptured = null;
			bool fireNav = false;
			bool fireBufferToggle = false;
			bool fireHeld = false;
			bool fireReleased = false;
			bool fireHotkeyCanceled = false;

			lock (_stateLock) {
				if (isKeyDown && _suppressedUntilUp.Contains(vkCode)) {
					eatKey = true;
				} else if (isKeyUp && _suppressedUntilUp.Remove(vkCode)) {
					_pressedKeys.Remove(vkCode);
					eatKey = true;
				} else if (isKeyUp && _eatenKeys.Remove(vkCode)) {
					_pressedKeys.Remove(vkCode);

					if (_isCapturing && !_captureSingle && _pressedKeys.Count == 0) {
						if (IsValidCapturedHotkeyLocked()) {
							fireHotkeyCaptured = [.. _capturedVkCodes];
							StopCapturingLocked(notify: true, out notifyStop);
						} else {
							_capturedVkCodes.Clear();
							displayUpdate = "";
						}
					}

					if (_isHotkeyHeld && !IsHotkeyStillHeldLocked()) {
						_isHotkeyHeld = false;
						MoveStillHeldEatenKeysToSuppressedLocked();
						fireReleased = true;
					}

					eatKey = !IsModifierKey(vkCode);
				} else if (isKeyDown) {
					PruneReleasedKeysLocked(vkCode);
					_pressedKeys.Add(vkCode);

					if (_isCapturing) {
						_eatenKeys.Add(vkCode);
						eatKey = true;

						if (vkCode == 0x1B) {
							fireCanceled = true;
							StopCapturingLocked(notify: true, out notifyStop);
						} else if (_captureSingle && vkCode is 0x08 or 0x2E) {
							fireSingleCleared = true;
							StopCapturingLocked(notify: true, out notifyStop);
						} else {
							int capturedVk = _distinguishLeftRight ? vkCode : NormalizeKey(vkCode);
							if (!_capturedVkCodes.Contains(capturedVk) && _capturedVkCodes.Count < 5) {
								_capturedVkCodes.Add(capturedVk);
								displayUpdate = FormatHotkey(_capturedVkCodes);

								if (_captureSingle) {
									fireSingleCaptured = capturedVk;
									StopCapturingLocked(notify: true, out notifyStop);
								} else if (_capturedVkCodes.Count >= 5) {
									fireHotkeyCaptured = [.. _capturedVkCodes];
									StopCapturingLocked(notify: true, out notifyStop);
								}
							}

							if (_isCapturing)
								ResetCaptureTimeoutLocked(_captureGeneration);
						}
					} else if (!_isPaused) {
						if (_isHotkeyHeld) {
							int? bufferToggleVk = GetBufferToggleVirtualKeyLocked();
							if (_config.NavigationKey.HasValue && KeysMatch(_config.NavigationKey.Value, vkCode, _distinguishLeftRight)) {
								_eatenKeys.Add(vkCode);
								fireNav = true;
								eatKey = true;
							} else if (bufferToggleVk.HasValue && NormalizeKey(vkCode) == bufferToggleVk.Value) {
								_eatenKeys.Add(vkCode);
								fireBufferToggle = true;
								eatKey = true;
							} else if (_activeHotkey.Any(k => KeysMatch(k, vkCode, _distinguishLeftRight))) {
								if (!IsModifierKey(vkCode)) {
									_eatenKeys.Add(vkCode);
									eatKey = true;
								}
							} else {
								_isHotkeyHeld = false;
								MoveStillHeldEatenKeysToSuppressedLocked();
								fireHotkeyCanceled = true;
								if (vkCode == 0x1B) {
									_eatenKeys.Add(vkCode);
									eatKey = true;
								}
							}
						} else if (_activeHotkey.Count > 0 && IsHotkeyExactMatchLocked()) {
							_isHotkeyHeld = true;
							fireHeld = true;
							sendMenuMask = _activeHotkey.Any(k => NormalizeKey(k) is 0x12 or 0x5B or 0x5C);

							if (!IsModifierKey(vkCode)) {
								_eatenKeys.Add(vkCode);
								eatKey = true;
							}
						}
					}
				} else if (isKeyUp) {
					_pressedKeys.Remove(vkCode);

					if (_isHotkeyHeld && !IsHotkeyStillHeldLocked()) {
						_isHotkeyHeld = false;
						MoveStillHeldEatenKeysToSuppressedLocked();
						fireReleased = true;
					}
				}
			}

			// Fire all side effects outside _stateLock to prevent lock inversion / re-entrancy.
			if (sendMenuMask)
				_platform.SendMenuMaskKey();

			if (displayUpdate != null)
				DisplayUpdated?.Invoke(displayUpdate);

			if (fireCanceled)
				ListeningCanceled?.Invoke();
			if (fireSingleCleared)
				SingleKeyCleared?.Invoke();
			if (fireSingleCaptured.HasValue)
				SingleKeyCaptured?.Invoke(fireSingleCaptured.Value);
			if (fireHotkeyCaptured != null)
				HotkeyCaptured?.Invoke(fireHotkeyCaptured);
			if (notifyStop) {
				StatusUpdated?.Invoke("Idling...");
				ListeningStopped?.Invoke();
			}

			if (fireNav)
				NavigationHotkeyPressed?.Invoke();
			if (fireBufferToggle)
				BufferModeTogglePressed?.Invoke();
			if (fireHeld)
				HotkeyHeldDown?.Invoke();
			if (fireReleased)
				HotkeyReleased?.Invoke();
			if (fireHotkeyCanceled)
				HotkeyCanceled?.Invoke();

			return eatKey;
		}

		private bool IsHotkeyStillHeldLocked() {
			if (_activeHotkey.Count == 0)
				return false;

			foreach (int key in _activeHotkey) {
				bool isFound = false;
				foreach (int pk in _pressedKeys) {
					if (KeysMatch(key, pk, _distinguishLeftRight)) {
						isFound = true;
						break;
					}
				}

				if (!isFound)
					return false;
			}

			return true;
		}

		private bool IsHotkeyExactMatchLocked() {
			if (!IsHotkeyStillHeldLocked())
				return false;

			foreach (int pk in _pressedKeys) {
				bool matched = false;
				foreach (int key in _activeHotkey) {
					if (KeysMatch(key, pk, _distinguishLeftRight)) {
						matched = true;
						break;
					}
				}

				if (!matched)
					return false;
			}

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

		public static string FormatHotkey(IEnumerable<int> keys) {
			return string.Join(" + ", keys.Select(FormatVirtualKey));
		}

		public static string FormatVirtualKey(int vk) {
			return vk switch {
				0x08 => "Backspace",
				0x09 => "Tab",
				0x0D => "Enter",
				0x10 => "Shift",
				0x11 => "Ctrl",
				0x12 => "Alt",
				0x13 => "Pause",
				0x14 => "CapsLock",
				0x1B => "Esc",
				0x20 => "Space",
				0x21 => "PageUp",
				0x22 => "PageDown",
				0x23 => "End",
				0x24 => "Home",
				0x25 => "Left",
				0x26 => "Up",
				0x27 => "Right",
				0x28 => "Down",
				0x2C => "PrintScreen",
				0x2D => "Insert",
				0x2E => "Delete",
				>= 0x30 and <= 0x39 => ((char)vk).ToString(),
				>= 0x41 and <= 0x5A => ((char)vk).ToString(),
				0x5B => "LWin",
				0x5C => "RWin",
				0x5D => "Apps",
				>= 0x60 and <= 0x69 => $"Num{vk - 0x60}",
				0x6A => "Num*",
				0x6B => "Num+",
				0x6D => "Num-",
				0x6E => "Num.",
				0x6F => "Num/",
				>= 0x70 and <= 0x87 => $"F{vk - 0x6F}",
				0x90 => "NumLock",
				0x91 => "ScrollLock",
				0xA0 => "LShift",
				0xA1 => "RShift",
				0xA2 => "LCtrl",
				0xA3 => "RCtrl",
				0xA4 => "LAlt",
				0xA5 => "RAlt",
				0xBA => ";",
				0xBB => "=",
				0xBC => ",",
				0xBD => "-",
				0xBE => ".",
				0xBF => "/",
				0xC0 => "`",
				0xDB => "[",
				0xDC => "\\",
				0xDD => "]",
				0xDE => "'",
				_ => KeyInterop.KeyFromVirtualKey(vk).ToString()
			};
		}

		public static bool IsWindowsLayoutHotkey(List<int> keys) {
			var (hotkeyStr, langHotkeyStr) = ReadWindowsLayoutToggleSettings();
			return IsWindowsLayoutHotkey(keys, hotkeyStr, langHotkeyStr);
		}

		private static (string? Hotkey, string? LanguageHotkey) ReadWindowsLayoutToggleSettings() {
			try {
				using var key = Registry.CurrentUser.OpenSubKey(@"Keyboard Layout\Toggle");
				if (key != null)
					return (key.GetValue("Hotkey") as string, key.GetValue("Language Hotkey") as string);
			} catch (Exception ex) {
				LogService.Warn($"Failed to read Windows layout toggle registry key: {ex.Message}");
			}

			return (null, null);
		}

		internal static bool IsWindowsLayoutHotkey(List<int>? keys, string? hotkeyStr, string? langHotkeyStr) {
			if (keys == null || keys.Count == 0)
				return false;

			var normalized = keys.Select(NormalizeKey).ToHashSet();

			bool isAltShift = hotkeyStr == "1" || langHotkeyStr == "1";
			bool isCtrlShift = hotkeyStr == "2" || langHotkeyStr == "2";
			bool isTilde = hotkeyStr == "4" || langHotkeyStr == "4";

			if (isAltShift && normalized.SetEquals([0x12, 0x10]))
				return true;
			if (isCtrlShift && normalized.SetEquals([0x11, 0x10]))
				return true;
			if (isTilde && normalized.SetEquals([0xC0]))
				return true;

			if (normalized.SetEquals([0x5B, 0x20]) || normalized.SetEquals([0x5C, 0x20]))
				return true;

			return false;
		}

		public void ClearPressedKeys() {
			lock (_stateLock) {
				MoveStillHeldEatenKeysToSuppressedLocked();
				_pressedKeys.Clear();
				_isHotkeyHeld = false;
			}
		}

		public void Reinstall() {
			if (_disposed || _hookThreadId == 0)
				return;

			PostThreadMessage(_hookThreadId, WM_APP_REINSTALL, IntPtr.Zero, IntPtr.Zero);
		}

		public void Dispose() {
			if (_disposed)
				return;

			_disposed = true;
			_watchdogTimer?.Dispose();
			StopCapturing();

			if (_hookThreadId != 0 && _hookThread != null) {
				PostThreadMessage(_hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
				_hookThread.Join(TimeSpan.FromMilliseconds(500));
			}

			_threadReady?.Dispose();
		}

		private sealed class Win32KeyboardPlatform : IKeyboardPlatform {
			public static readonly Win32KeyboardPlatform Instance = new();

			public bool IsKeyPhysicallyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

			public void SendMenuMaskKey() => KeyboardHookService.SendMenuMaskKey();

			public Task DelayAsync(TimeSpan delay, CancellationToken token) => Task.Delay(delay, token);
		}

		// Injects an unassigned virtual key (0xE8) while Win/Alt is held so Windows does not
		// interpret the modifier release as a solo Win (Start Menu) or Alt (Menu Bar) press.
		private static void SendMenuMaskKey() {
			SendInput((uint)MenuMaskInputs.Length, MenuMaskInputs, Marshal.SizeOf<INPUT>());
		}

		private const ushort VK_MENU_MASK = 0xE8;
		private const uint KEYEVENTF_KEYUP = 0x0002;
		private const uint INPUT_KEYBOARD = 1;

		private static readonly INPUT[] MenuMaskInputs = [
			new INPUT {
				type = INPUT_KEYBOARD,
				u = new InputUnion {
					ki = new KEYBDINPUT {
						wVk = VK_MENU_MASK,
						dwFlags = 0,
						dwExtraInfo = NativeInputMarker
					}
				}
			},
			new INPUT {
				type = INPUT_KEYBOARD,
				u = new InputUnion {
					ki = new KEYBDINPUT {
						wVk = VK_MENU_MASK,
						dwFlags = KEYEVENTF_KEYUP,
						dwExtraInfo = NativeInputMarker
					}
				}
			}
		];

		private const int WH_KEYBOARD_LL = 13;
		private const int WM_KEYDOWN = 0x0100;
		private const int WM_KEYUP = 0x0101;
		private const int WM_SYSKEYDOWN = 0x0104;
		private const int WM_SYSKEYUP = 0x0105;
		private const uint WM_QUIT = 0x0012;
		private const uint WM_APP_REINSTALL = 0x8001;
		private const uint PM_NOREMOVE = 0x0000;

		private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

		private static IntPtr SetHook(LowLevelKeyboardProc proc) {
			return SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(null), 0);
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct KBDLLHOOKSTRUCT {
			public uint vkCode;
			public uint scanCode;
			public uint flags;
			public uint time;
			public IntPtr dwExtraInfo;
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct MSG {
			public IntPtr hwnd;
			public uint message;
			public IntPtr wParam;
			public IntPtr lParam;
			public uint time;
			public int ptX;
			public int ptY;
		}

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

		[DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
		private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

		[DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool UnhookWindowsHookEx(IntPtr hhk);

		[DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
		private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
		private static extern IntPtr GetModuleHandle(string? lpModuleName);

		[DllImport("kernel32.dll")]
		private static extern uint GetCurrentThreadId();

		[DllImport("user32.dll")]
		private static extern short GetAsyncKeyState(int vKey);

		[DllImport("user32.dll")]
		private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

		[DllImport("user32.dll")]
		private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool TranslateMessage(ref MSG lpMsg);

		[DllImport("user32.dll")]
		private static extern IntPtr DispatchMessage(ref MSG lpMsg);

		[DllImport("user32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool PostThreadMessage(uint idThread, uint Msg, IntPtr wParam, IntPtr lParam);
	}
}
