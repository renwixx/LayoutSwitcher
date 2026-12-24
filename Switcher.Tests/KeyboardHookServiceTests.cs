using Switcher.Models;
using Switcher.Services;
using Switcher.Tests.TestSupport;
using Xunit;

namespace Switcher.Tests {
	public class KeyboardHookServiceTests {
		private const int WM_KEYDOWN = 0x0100;
		private const int WM_KEYUP = 0x0101;
		private const int WM_SYSKEYDOWN = 0x0104;
		private const int WM_SYSKEYUP = 0x0105;

		private const int VK_BACK = 0x08;
		private const int VK_TAB = 0x09;
		private const int VK_CAPS = 0x14;
		private const int VK_ESC = 0x1B;
		private const int VK_SPACE = 0x20;
		private const int VK_DELETE = 0x2E;
		private const int VK_A = 0x41;
		private const int VK_B = 0x42;
		private const int VK_C = 0x43;
		private const int VK_D = 0x44;
		private const int VK_E = 0x45;
		private const int VK_Q = 0x51;
		private const int VK_LWIN = 0x5B;
		private const int VK_LSHIFT = 0xA0;
		private const int VK_LCTRL = 0xA2;
		private const int VK_LALT = 0xA4;

		private static (KeyboardHookService Service, FakeKeyboardPlatform Platform) CreateService(AppConfig? config = null) {
			var platform = new FakeKeyboardPlatform();
			var service = new KeyboardHookService(platform, installHook: false);
			if (config != null)
				service.SetConfig(config);
			return (service, platform);
		}

		private static bool PressKey(KeyboardHookService service, FakeKeyboardPlatform platform, int vk, int msg = WM_KEYDOWN) {
			platform.PhysicallyDownKeys.Add(vk);
			return service.ProcessKeyEvent(0, msg, vk, IntPtr.Zero);
		}

		private static bool ReleaseKey(KeyboardHookService service, FakeKeyboardPlatform platform, int vk, int msg = WM_KEYUP) {
			platform.PhysicallyDownKeys.Remove(vk);
			return service.ProcessKeyEvent(0, msg, vk, IntPtr.Zero);
		}

		#region Static Helpers

		[Theory]
		[InlineData(0xA0, 0x10)]
		[InlineData(0xA1, 0x10)]
		[InlineData(0xA2, 0x11)]
		[InlineData(0xA3, 0x11)]
		[InlineData(0xA4, 0x12)]
		[InlineData(0xA5, 0x12)]
		public void NormalizeKey_LeftOrRightModifier_ReturnsGenericModifierVirtualKey(int vkCode, int expectedNormalized) {
			// When
			int actualNormalized = KeyboardHookService.NormalizeKey(vkCode);

			// Then
			Assert.Equal(expectedNormalized, actualNormalized);
		}

		[Fact]
		public void NormalizeKey_NonModifierKey_ReturnsSameVirtualKey() {
			// When
			int actualNormalized = KeyboardHookService.NormalizeKey(VK_A);

			// Then
			Assert.Equal(VK_A, actualNormalized);
		}

		[Theory]
		[InlineData(0x08, "Backspace")]
		[InlineData(0x09, "Tab")]
		[InlineData(0x0D, "Enter")]
		[InlineData(0x13, "Pause")]
		[InlineData(0x14, "CapsLock")]
		[InlineData(0x1B, "Esc")]
		[InlineData(0x20, "Space")]
		[InlineData(0x21, "PageUp")]
		[InlineData(0x25, "Left")]
		[InlineData(0x28, "Down")]
		[InlineData(0x2D, "Insert")]
		[InlineData(0x2E, "Delete")]
		[InlineData(0x31, "1")]
		[InlineData(0x41, "A")]
		[InlineData(0x5B, "LWin")]
		[InlineData(0x65, "Num5")]
		[InlineData(0x6A, "Num*")]
		[InlineData(0x6B, "Num+")]
		[InlineData(0x6F, "Num/")]
		[InlineData(0x70, "F1")]
		[InlineData(0x87, "F24")]
		[InlineData(0x91, "ScrollLock")]
		[InlineData(0xA2, "LCtrl")]
		[InlineData(0xBA, ";")]
		[InlineData(0xBB, "=")]
		[InlineData(0xBC, ",")]
		[InlineData(0xBD, "-")]
		[InlineData(0xBE, ".")]
		[InlineData(0xBF, "/")]
		[InlineData(0xC0, "`")]
		[InlineData(0xDB, "[")]
		[InlineData(0xDC, "\\")]
		[InlineData(0xDD, "]")]
		[InlineData(0xDE, "'")]
		[InlineData(0xAF, "VolumeUp")]
		public void FormatVirtualKey_KnownAndFallbackVirtualKeys_ReturnsHumanReadableLabel(int vkCode, string expectedLabel) {
			// When
			string actualLabel = KeyboardHookService.FormatVirtualKey(vkCode);

			// Then
			Assert.Equal(expectedLabel, actualLabel);
		}

		[Fact]
		public void FormatHotkey_MultipleKeys_JoinsReadableNamesWithPlus() {
			// Given
			int[] keys = [VK_LCTRL, VK_LSHIFT, 0xC0];

			// When
			string actualFormatted = KeyboardHookService.FormatHotkey(keys);

			// Then
			Assert.Equal("LCtrl + LShift + `", actualFormatted);
		}

		[Fact]
		public void FormatHotkey_EmptyKeySequence_ReturnsEmptyString() {
			// When
			string actualFormatted = KeyboardHookService.FormatHotkey([]);

			// Then
			Assert.Equal("", actualFormatted);
		}

		[Fact]
		public void HotkeyContainsKey_ExactKeyPresent_ReturnsTrue() {
			// When
			bool actualContains = KeyboardHookService.HotkeyContainsKey([VK_LCTRL, VK_SPACE], VK_SPACE);

			// Then
			Assert.True(actualContains);
		}

		[Fact]
		public void HotkeyContainsKey_OppositeSideOfSameModifier_ReturnsTrue() {
			// When
			bool actualContains = KeyboardHookService.HotkeyContainsKey([VK_LCTRL, VK_SPACE], 0xA3);

			// Then
			Assert.True(actualContains);
		}

		[Fact]
		public void HotkeyContainsKey_GenericModifierMatchingLeftModifier_ReturnsTrue() {
			// When
			bool actualContains = KeyboardHookService.HotkeyContainsKey([VK_LCTRL, VK_SPACE], 0x11);

			// Then
			Assert.True(actualContains);
		}

		[Fact]
		public void HotkeyContainsKey_UnrelatedKey_ReturnsFalse() {
			// When
			bool actualContains = KeyboardHookService.HotkeyContainsKey([VK_LCTRL, VK_SPACE], VK_TAB);

			// Then
			Assert.False(actualContains);
		}

		[Fact]
		public void HotkeyContainsKey_NullHotkey_ReturnsFalse() {
			// When
			bool actualContains = KeyboardHookService.HotkeyContainsKey(null, VK_SPACE);

			// Then
			Assert.False(actualContains);
		}

		[Fact]
		public void HotkeyContainsKey_NullKey_ReturnsFalse() {
			// When
			bool actualContains = KeyboardHookService.HotkeyContainsKey([VK_LCTRL, VK_SPACE], null);

			// Then
			Assert.False(actualContains);
		}

		[Fact]
		public void IsWindowsLayoutHotkey_NullOrEmptyKeys_ReturnsFalse() {
			// When
			bool actualNull = KeyboardHookService.IsWindowsLayoutHotkey(null, "1", "2");
			bool actualEmpty = KeyboardHookService.IsWindowsLayoutHotkey([], "1", "2");

			// Then
			Assert.False(actualNull);
			Assert.False(actualEmpty);
		}

		[Theory]
		[InlineData("1", null)]
		[InlineData(null, "1")]
		public void IsWindowsLayoutHotkey_AltShiftWhenToggleIsOne_ReturnsTrue(string? hotkeyStr, string? langHotkeyStr) {
			// Given: left Alt + right Shift normalized to generic Alt + Shift
			List<int> keys = [0xA4, 0xA1];

			// When
			bool actualResult = KeyboardHookService.IsWindowsLayoutHotkey(keys, hotkeyStr, langHotkeyStr);

			// Then
			Assert.True(actualResult);
		}

		[Theory]
		[InlineData("2", null)]
		[InlineData(null, "2")]
		public void IsWindowsLayoutHotkey_CtrlShiftWhenToggleIsTwo_ReturnsTrue(string? hotkeyStr, string? langHotkeyStr) {
			// Given
			List<int> keys = [0xA2, 0xA0];

			// When
			bool actualResult = KeyboardHookService.IsWindowsLayoutHotkey(keys, hotkeyStr, langHotkeyStr);

			// Then
			Assert.True(actualResult);
		}

		[Theory]
		[InlineData("4", null)]
		[InlineData(null, "4")]
		public void IsWindowsLayoutHotkey_TildeWhenToggleIsFour_ReturnsTrue(string? hotkeyStr, string? langHotkeyStr) {
			// Given
			List<int> keys = [0xC0];

			// When
			bool actualResult = KeyboardHookService.IsWindowsLayoutHotkey(keys, hotkeyStr, langHotkeyStr);

			// Then
			Assert.True(actualResult);
		}

		[Fact]
		public void IsWindowsLayoutHotkey_AltShiftWhenToggleDisabled_ReturnsFalse() {
			// Given
			List<int> keys = [0xA4, 0xA0];

			// When
			bool actualResult = KeyboardHookService.IsWindowsLayoutHotkey(keys, "3", "3");

			// Then
			Assert.False(actualResult);
		}

		[Theory]
		[InlineData(0x5B)]
		[InlineData(0x5C)]
		public void IsWindowsLayoutHotkey_WinAndSpace_AlwaysReturnsTrue(int winVk) {
			// Given
			List<int> keys = [winVk, VK_SPACE];

			// When
			bool actualResult = KeyboardHookService.IsWindowsLayoutHotkey(keys, "3", "3");

			// Then
			Assert.True(actualResult);
		}

		#endregion

		#region Instance Config & Lifecycle

		[Fact]
		public void GetCurrentBindingText_NoHotkeyConfigured_ReturnsNull() {
			// Given
			using var service = CreateService(new AppConfig { HotkeyKeys = null }).Service;

			// When
			string? actualText = service.GetCurrentBindingText();

			// Then
			Assert.Null(actualText);
		}

		[Fact]
		public void GetCurrentBindingText_HotkeyConfigured_ReturnsFormattedString() {
			// Given
			using var service = CreateService(new AppConfig { HotkeyKeys = [VK_LCTRL, VK_Q] }).Service;

			// When
			string? actualText = service.GetCurrentBindingText();

			// Then
			Assert.Equal("LCtrl + Q", actualText);
		}

		[Fact]
		public void OverlapsMainHotkey_KeyNormalizedMatchesMainHotkey_ReturnsTrue() {
			// Given
			using var service = CreateService(new AppConfig { HotkeyKeys = [VK_LALT, VK_Q] }).Service;

			// When
			bool actualOverlapsRightAlt = service.OverlapsMainHotkey(0xA5);
			bool actualOverlapsTab = service.OverlapsMainHotkey(VK_TAB);

			// Then
			Assert.True(actualOverlapsRightAlt);
			Assert.False(actualOverlapsTab);
		}

		[Fact]
		public void Dispose_CalledTwice_DoesNotThrow() {
			// Given
			var (service, _) = CreateService();

			// When
			service.Dispose();
			Exception? actualException = Record.Exception(() => service.Dispose());

			// Then
			Assert.Null(actualException);
		}

		#endregion

		#region State Machine - Filtering, Hotkey Hold, Release, Cancel & Masking

		[Fact]
		public void ProcessKeyEvent_NegativeHookCode_PassesEventThrough() {
			// Given
			var (service, _) = CreateService(new AppConfig { HotkeyKeys = [VK_CAPS] });
			using var _ = service;
			int heldCount = 0;
			service.HotkeyHeldDown += () => heldCount++;

			// When
			bool actualEaten = service.ProcessKeyEvent(-1, WM_KEYDOWN, VK_CAPS, IntPtr.Zero);

			// Then
			Assert.False(actualEaten);
			Assert.Equal(0, heldCount);
		}

		[Fact]
		public void ProcessKeyEvent_NativeInputMarkerPresent_IgnoresOwnInjectedEvent() {
			// Given
			var (service, _) = CreateService(new AppConfig { HotkeyKeys = [VK_CAPS] });
			using var _ = service;
			int heldCount = 0;
			service.HotkeyHeldDown += () => heldCount++;

			// When
			bool actualEaten = service.ProcessKeyEvent(0, WM_KEYDOWN, VK_CAPS, KeyboardHookService.NativeInputMarker);

			// Then
			Assert.False(actualEaten);
			Assert.Equal(0, heldCount);
		}

		[Fact]
		public void ProcessKeyEvent_ExactSingleNonModifierHotkeyPressedAndReleased_EatsKeyAndFiresHoldThenRelease() {
			// Given
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_CAPS] });
			using var _ = service;
			var events = new List<string>();
			service.HotkeyHeldDown += () => events.Add("held");
			service.HotkeyReleased += () => events.Add("released");

			// When
			bool actualDownEaten = PressKey(service, platform, VK_CAPS);
			bool actualUpEaten = ReleaseKey(service, platform, VK_CAPS);

			// Then
			Assert.True(actualDownEaten);
			Assert.True(actualUpEaten);
			Assert.Equal(["held", "released"], events);
			Assert.Equal(0, platform.MenuMaskSendCount);
		}

		[Fact]
		public void ProcessKeyEvent_ExtraUnrelatedKeyHeldDown_DoesNotTriggerHotkey() {
			// Given
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_LCTRL, VK_Q] });
			using var _ = service;
			int heldCount = 0;
			service.HotkeyHeldDown += () => heldCount++;

			// When
			PressKey(service, platform, VK_A);
			PressKey(service, platform, VK_LCTRL);
			bool actualEaten = PressKey(service, platform, VK_Q);

			// Then
			Assert.False(actualEaten);
			Assert.Equal(0, heldCount);
		}

		[Fact]
		public void ProcessKeyEvent_AltComboTriggeredWithSysKeyDown_SendsMenuMaskKey() {
			// Given
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_LALT, VK_Q] });
			using var _ = service;
			int heldCount = 0;
			service.HotkeyHeldDown += () => heldCount++;

			// When
			bool actualAltEaten = PressKey(service, platform, VK_LALT, WM_SYSKEYDOWN);
			bool actualQEaten = PressKey(service, platform, VK_Q, WM_SYSKEYDOWN);

			// Then
			Assert.False(actualAltEaten);
			Assert.True(actualQEaten);
			Assert.Equal(1, heldCount);
			Assert.Equal(1, platform.MenuMaskSendCount);
		}

		[Fact]
		public void ProcessKeyEvent_WinComboTriggered_SendsMenuMaskKey() {
			// Given
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_LWIN, VK_Q] });
			using var _ = service;

			// When
			PressKey(service, platform, VK_LWIN);
			bool actualQEaten = PressKey(service, platform, VK_Q);

			// Then
			Assert.True(actualQEaten);
			Assert.Equal(1, platform.MenuMaskSendCount);
		}

		[Fact]
		public void ProcessKeyEvent_NavigationKeyPressedWhileHotkeyHeld_EatsNavKeyAndFiresNavigationEvent() {
			// Given
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_CAPS], NavigationKey = VK_TAB });
			using var _ = service;
			int navCount = 0;
			service.NavigationHotkeyPressed += () => navCount++;
			PressKey(service, platform, VK_CAPS);

			// When
			bool actualNavDownEaten = PressKey(service, platform, VK_TAB);
			bool actualNavUpEaten = ReleaseKey(service, platform, VK_TAB);

			// Then
			Assert.True(actualNavDownEaten);
			Assert.True(actualNavUpEaten);
			Assert.Equal(1, navCount);
		}

		[Fact]
		public void ProcessKeyEvent_AutoRepeatOfHotkeyKeyWhileHeld_EatsNonModifierRepeatWithoutRefiring() {
			// Given
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_LCTRL, VK_Q] });
			using var _ = service;
			int heldCount = 0;
			service.HotkeyHeldDown += () => heldCount++;
			PressKey(service, platform, VK_LCTRL);
			PressKey(service, platform, VK_Q);

			// When
			bool actualModifierRepeatEaten = PressKey(service, platform, VK_LCTRL);
			bool actualQRepeatEaten = PressKey(service, platform, VK_Q);

			// Then
			Assert.False(actualModifierRepeatEaten);
			Assert.True(actualQRepeatEaten);
			Assert.Equal(1, heldCount);
		}

		[Fact]
		public void ProcessKeyEvent_EscapePressedWhileHotkeyHeld_CancelsHotkeyAndEatsEscape() {
			// Given
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_CAPS] });
			using var _ = service;
			int cancelCount = 0;
			service.HotkeyCanceled += () => cancelCount++;
			PressKey(service, platform, VK_CAPS);

			// When
			bool actualEscDownEaten = PressKey(service, platform, VK_ESC);
			bool actualEscUpEaten = ReleaseKey(service, platform, VK_ESC);

			// Then
			Assert.True(actualEscDownEaten);
			Assert.True(actualEscUpEaten);
			Assert.Equal(1, cancelCount);
		}

		[Fact]
		public void ProcessKeyEvent_UnrelatedKeyPressedWhileHotkeyHeld_CancelsHotkeyAndPassesKeyThrough() {
			// Given
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_CAPS] });
			using var _ = service;
			int cancelCount = 0;
			service.HotkeyCanceled += () => cancelCount++;
			PressKey(service, platform, VK_CAPS);

			// When
			bool actualAEaten = PressKey(service, platform, VK_A);

			// Then
			Assert.False(actualAEaten);
			Assert.Equal(1, cancelCount);
		}

		[Fact]
		public void ProcessKeyEvent_ModifierReleasedBeforeMainKey_SuppressesMainKeyAutoRepeatUntilKeyUp() {
			// Given: Ctrl+Q held, user releases Ctrl first while Q remains physically down
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_LCTRL, VK_Q] });
			using var _ = service;
			int releasedCount = 0;
			service.HotkeyReleased += () => releasedCount++;
			PressKey(service, platform, VK_LCTRL);
			PressKey(service, platform, VK_Q);

			// When: Ctrl released -> Q auto-repeats -> Q finally released
			bool actualCtrlUpEaten = ReleaseKey(service, platform, VK_LCTRL);
			bool actualQRepeatEaten = PressKey(service, platform, VK_Q);
			bool actualQUpEaten = ReleaseKey(service, platform, VK_Q);
			bool actualNextQDownEaten = PressKey(service, platform, VK_Q);

			// Then: Q repeat and keyup are eaten; subsequent fresh Q press passes through
			Assert.Equal(1, releasedCount);
			Assert.False(actualCtrlUpEaten);
			Assert.True(actualQRepeatEaten);
			Assert.True(actualQUpEaten);
			Assert.False(actualNextQDownEaten);
		}

		[Fact]
		public void ProcessKeyEvent_StalePressedKeyPhysicallyReleased_PrunesStaleKeyBeforeMatchingHotkey() {
			// Given: 'A' keydown was recorded without keyup (e.g. UAC/Win+L), but physically 'A' is now up
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_CAPS] });
			using var _ = service;
			int heldCount = 0;
			service.HotkeyHeldDown += () => heldCount++;
			PressKey(service, platform, VK_A);
			platform.PhysicallyDownKeys.Remove(VK_A);

			// When
			bool actualCapsEaten = PressKey(service, platform, VK_CAPS);

			// Then: stale 'A' was pruned so exact match succeeds
			Assert.True(actualCapsEaten);
			Assert.Equal(1, heldCount);
		}

		[Fact]
		public void IsPaused_SetTrueWhileIdle_IgnoresHotkeyPresses() {
			// Given
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_CAPS] });
			using var _ = service;
			int heldCount = 0;
			service.HotkeyHeldDown += () => heldCount++;
			service.IsPaused = true;

			// When
			bool actualEaten = PressKey(service, platform, VK_CAPS);

			// Then
			Assert.False(actualEaten);
			Assert.Equal(0, heldCount);
		}

		[Fact]
		public void IsPaused_SetTrueWhileHotkeyHeld_ImmediatelyFiresHotkeyCanceled() {
			// Given
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_CAPS] });
			using var _ = service;
			int cancelCount = 0;
			service.HotkeyCanceled += () => cancelCount++;
			PressKey(service, platform, VK_CAPS);

			// When
			service.IsPaused = true;

			// Then
			Assert.Equal(1, cancelCount);
		}

		#endregion

		#region Capture Mode

		[Fact]
		public void StartCapturing_SingleKeyPressed_FiresSingleKeyCapturedAndStopsCapturing() {
			// Given
			var (service, platform) = CreateService();
			using var _ = service;
			platform.DelayHandler = (_, token) => Task.Delay(Timeout.Infinite, token);
			int? actualCapturedKey = null;
			int stoppedCount = 0;
			service.SingleKeyCaptured += k => actualCapturedKey = k;
			service.ListeningStopped += () => stoppedCount++;
			service.StartCapturing(singleKey: true);

			// When
			bool actualEaten = PressKey(service, platform, VK_TAB);

			// Then
			Assert.True(actualEaten);
			Assert.Equal(VK_TAB, actualCapturedKey);
			Assert.Equal(1, stoppedCount);
		}

		[Theory]
		[InlineData(VK_BACK)]
		[InlineData(VK_DELETE)]
		public void StartCapturing_SingleKeyBackspaceOrDelete_FiresSingleKeyCleared(int clearVk) {
			// Given
			var (service, platform) = CreateService();
			using var _ = service;
			platform.DelayHandler = (_, token) => Task.Delay(Timeout.Infinite, token);
			int clearedCount = 0;
			service.SingleKeyCleared += () => clearedCount++;
			service.StartCapturing(singleKey: true);

			// When
			bool actualEaten = PressKey(service, platform, clearVk);

			// Then
			Assert.True(actualEaten);
			Assert.Equal(1, clearedCount);
		}

		[Fact]
		public void StartCapturing_EscapePressed_CancelsListeningAndStops() {
			// Given
			var (service, platform) = CreateService();
			using var _ = service;
			platform.DelayHandler = (_, token) => Task.Delay(Timeout.Infinite, token);
			int canceledCount = 0;
			int stoppedCount = 0;
			service.ListeningCanceled += () => canceledCount++;
			service.ListeningStopped += () => stoppedCount++;
			service.StartCapturing(singleKey: false);

			// When
			bool actualEaten = PressKey(service, platform, VK_ESC);

			// Then
			Assert.True(actualEaten);
			Assert.Equal(1, canceledCount);
			Assert.Equal(1, stoppedCount);
		}

		[Fact]
		public void StartCapturing_TwoKeyComboPressedAndReleased_CapturesComboAndUpdatesDisplay() {
			// Given
			var (service, platform) = CreateService();
			using var _ = service;
			platform.DelayHandler = (_, token) => Task.Delay(Timeout.Infinite, token);
			List<int>? actualCombo = null;
			var displays = new List<string>();
			service.DisplayUpdated += d => displays.Add(d);
			service.HotkeyCaptured += c => actualCombo = c;
			service.StartCapturing(singleKey: false);

			// When
			PressKey(service, platform, VK_LCTRL);
			PressKey(service, platform, VK_LCTRL); // duplicate auto-repeat ignored
			PressKey(service, platform, VK_Q);
			ReleaseKey(service, platform, VK_Q);
			ReleaseKey(service, platform, VK_LCTRL);

			// Then
			Assert.Equal(["LCtrl", "LCtrl + Q"], displays);
			Assert.Equal([VK_LCTRL, VK_Q], actualCombo);
		}

		[Fact]
		public void StartCapturing_AllowedSingleHotkeyCapsLockReleased_CapturesSingleKey() {
			// Given
			var (service, platform) = CreateService();
			using var _ = service;
			platform.DelayHandler = (_, token) => Task.Delay(Timeout.Infinite, token);
			List<int>? actualCombo = null;
			service.HotkeyCaptured += c => actualCombo = c;
			service.StartCapturing(singleKey: false);

			// When
			PressKey(service, platform, VK_CAPS);
			ReleaseKey(service, platform, VK_CAPS);

			// Then
			Assert.Equal([VK_CAPS], actualCombo);
		}

		[Fact]
		public void StartCapturing_DisallowedSingleLetterReleased_ClearsCapturedWithoutCommitting() {
			// Given
			var (service, platform) = CreateService();
			using var _ = service;
			platform.DelayHandler = (_, token) => Task.Delay(Timeout.Infinite, token);
			List<int>? actualCombo = null;
			service.HotkeyCaptured += c => actualCombo = c;
			service.StartCapturing(singleKey: false);

			// When: press and release 'A' alone -> rejected -> then press CapsLock -> succeeds alone
			PressKey(service, platform, VK_A);
			ReleaseKey(service, platform, VK_A);
			Assert.Null(actualCombo);

			PressKey(service, platform, VK_CAPS);
			ReleaseKey(service, platform, VK_CAPS);

			// Then
			Assert.Equal([VK_CAPS], actualCombo);
		}

		[Fact]
		public void StartCapturing_FiveKeysPressed_AutoCompletesOnFifthKey() {
			// Given
			var (service, platform) = CreateService();
			using var _ = service;
			platform.DelayHandler = (_, token) => Task.Delay(Timeout.Infinite, token);
			List<int>? actualCombo = null;
			service.HotkeyCaptured += c => actualCombo = c;
			service.StartCapturing(singleKey: false);

			// When
			PressKey(service, platform, VK_A);
			PressKey(service, platform, VK_B);
			PressKey(service, platform, VK_C);
			PressKey(service, platform, VK_D);
			PressKey(service, platform, VK_E);

			// Then
			Assert.Equal([VK_A, VK_B, VK_C, VK_D, VK_E], actualCombo);
		}

		[Fact]
		public async Task StartCapturing_TimeoutElapsesWithNoKeys_FiresListeningCanceledAndIdling() {
			// Given: DelayAsync completes immediately so 5-second countdown finishes instantly
			var (service, _) = CreateService();
			using var _ = service;
			var canceledTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var stoppedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var statuses = new List<string>();
			service.StatusUpdated += s => { lock (statuses) statuses.Add(s); };
			service.ListeningCanceled += () => canceledTcs.TrySetResult();
			service.ListeningStopped += () => stoppedTcs.TrySetResult();

			// When
			service.StartCapturing(singleKey: false);
			await Task.WhenAll(canceledTcs.Task, stoppedTcs.Task).WaitAsync(TimeSpan.FromSeconds(3));

			// Then
			Assert.Contains("Listening... (5)", statuses);
			Assert.Contains("Listening... (1)", statuses);
			Assert.Equal("Idling...", statuses[^1]);
		}

		[Fact]
		public async Task StartCapturing_TimeoutElapsesWhileValidComboHeld_CommitsCapturedCombo() {
			// Given: pause countdown on first tick until combo is pressed, then release countdown
			var (service, platform) = CreateService();
			using var _ = service;
			var allowCountdown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			platform.DelayHandler = async (_, token) => await allowCountdown.Task.WaitAsync(token);

			var capturedTcs = new TaskCompletionSource<List<int>>(TaskCreationOptions.RunContinuationsAsynchronously);
			service.HotkeyCaptured += c => capturedTcs.TrySetResult(c);

			service.StartCapturing(singleKey: false);
			PressKey(service, platform, VK_LCTRL);
			PressKey(service, platform, VK_Q);

			// When: allow timeout task to run through remaining ticks while keys stay held
			allowCountdown.SetResult();
			List<int> actualCombo = await capturedTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));

			// Then
			Assert.Equal([VK_LCTRL, VK_Q], actualCombo);
		}

		[Fact]
		public void StopCapturing_WhileCapturingActive_NotifiesIdlingAndStoppedOnce() {
			// Given
			var (service, platform) = CreateService();
			using var _ = service;
			platform.DelayHandler = (_, token) => Task.Delay(Timeout.Infinite, token);
			int stoppedCount = 0;
			string? lastStatus = null;
			service.StatusUpdated += s => lastStatus = s;
			service.ListeningStopped += () => stoppedCount++;
			service.StartCapturing(singleKey: true);

			// When
			service.StopCapturing();
			service.StopCapturing();

			// Then
			Assert.Equal(1, stoppedCount);
			Assert.Equal("Idling...", lastStatus);
		}

		#endregion
	}
}
