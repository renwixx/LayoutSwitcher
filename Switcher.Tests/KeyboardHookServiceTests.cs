using Switcher.Models;
using Switcher.Services;
using Switcher.Tests.TestSupport;
using System.IO;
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
		[InlineData(VK_A, VK_A)]
		public void NormalizeKey_ModifiersAndRegularKeys_ReturnsExpectedVirtualKey(int vkCode, int expectedNormalized) {
			// When
			int actualNormalized = KeyboardHookService.NormalizeKey(vkCode);

			// Then
			Assert.Equal(expectedNormalized, actualNormalized);
		}

		[Theory]
		[InlineData(0x08, "Backspace")]
		[InlineData(0x09, "Tab")]
		[InlineData(0x0D, "Enter")]
		[InlineData(0x10, "Shift")]
		[InlineData(0x11, "Ctrl")]
		[InlineData(0x12, "Alt")]
		[InlineData(0x13, "Pause")]
		[InlineData(0x14, "CapsLock")]
		[InlineData(0x1B, "Esc")]
		[InlineData(0x20, "Space")]
		[InlineData(0x21, "PageUp")]
		[InlineData(0x22, "PageDown")]
		[InlineData(0x23, "End")]
		[InlineData(0x24, "Home")]
		[InlineData(0x25, "Left")]
		[InlineData(0x26, "Up")]
		[InlineData(0x27, "Right")]
		[InlineData(0x28, "Down")]
		[InlineData(0x2C, "PrintScreen")]
		[InlineData(0x2D, "Insert")]
		[InlineData(0x2E, "Delete")]
		[InlineData(0x31, "1")]
		[InlineData(0x41, "A")]
		[InlineData(0x5B, "LWin")]
		[InlineData(0x5C, "RWin")]
		[InlineData(0x5D, "Apps")]
		[InlineData(0x65, "Num5")]
		[InlineData(0x6A, "Num*")]
		[InlineData(0x6B, "Num+")]
		[InlineData(0x6D, "Num-")]
		[InlineData(0x6E, "Num.")]
		[InlineData(0x6F, "Num/")]
		[InlineData(0x70, "F1")]
		[InlineData(0x87, "F24")]
		[InlineData(0x90, "NumLock")]
		[InlineData(0x91, "ScrollLock")]
		[InlineData(0xA0, "LShift")]
		[InlineData(0xA1, "RShift")]
		[InlineData(0xA2, "LCtrl")]
		[InlineData(0xA3, "RCtrl")]
		[InlineData(0xA4, "LAlt")]
		[InlineData(0xA5, "RAlt")]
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

		[Theory]
		[InlineData(new[] { VK_LCTRL, VK_SPACE }, VK_SPACE, true)] // Exact match
		[InlineData(new[] { VK_LCTRL, VK_SPACE }, 0xA3, true)]     // Opposite side of same modifier (RCtrl)
		[InlineData(new[] { VK_LCTRL, VK_SPACE }, 0x11, true)]     // Generic Ctrl matching LCtrl
		[InlineData(new[] { VK_LCTRL, VK_SPACE }, VK_TAB, false)]  // Unrelated key
		[InlineData(null, VK_SPACE, false)]                        // Null hotkey
		[InlineData(new[] { VK_LCTRL, VK_SPACE }, null, false)]    // Null key
		public void HotkeyContainsKey_VariousInputs_ReturnsExpectedMatch(int[]? hotkey, int? key, bool expectedContains) {
			// When
			bool actualContains = KeyboardHookService.HotkeyContainsKey(hotkey, key);

			// Then
			Assert.Equal(expectedContains, actualContains);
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
		[InlineData(new[] { 0xA4, 0xA1 }, "1", null, true)]  // Alt+Shift via Hotkey=1
		[InlineData(new[] { 0xA4, 0xA1 }, null, "1", true)]  // Alt+Shift via Language Hotkey=1
		[InlineData(new[] { 0xA2, 0xA0 }, "2", null, true)]  // Ctrl+Shift via Hotkey=2
		[InlineData(new[] { 0xA2, 0xA0 }, null, "2", true)]  // Ctrl+Shift via Language Hotkey=2
		[InlineData(new[] { 0xC0 }, "4", null, true)]        // Tilde via Hotkey=4
		[InlineData(new[] { 0xC0 }, null, "4", true)]        // Tilde via Language Hotkey=4
		[InlineData(new[] { 0xA4, 0xA0 }, "3", "3", false)]  // Alt+Shift when toggle disabled
		[InlineData(new[] { 0x5B, VK_SPACE }, "3", "3", true)] // LWin+Space always reserved
		[InlineData(new[] { 0x5C, VK_SPACE }, "3", "3", true)] // RWin+Space always reserved
		public void IsWindowsLayoutHotkey_VariousCombosAndToggleSettings_ReturnsExpectedResult(
			int[] keys,
			string? hotkeyStr,
			string? langHotkeyStr,
			bool expectedResult
		) {
			// When
			bool actualResult = KeyboardHookService.IsWindowsLayoutHotkey([.. keys], hotkeyStr, langHotkeyStr);

			// Then
			Assert.Equal(expectedResult, actualResult);
		}

		#endregion

		#region Instance Config & Lifecycle

		[Theory]
		[InlineData(null)]
		[InlineData(new int[0])]
		public void GetCurrentBindingText_NoOrEmptyHotkeyConfigured_ReturnsNull(int[]? configuredKeys) {
			// Given
			using var service = CreateService(new AppConfig { HotkeyKeys = configuredKeys?.ToList() }).Service;

			// When
			string? actualText = service.GetCurrentBindingText();

			// Then
			Assert.Null(actualText);
		}

		[Fact]
		public void GetCurrentBindingText_HotkeyConfigured_ReturnsNormalizedStringByDefaultAndRawWhenDistinguishEnabled() {
			// Given
			using var defaultService = CreateService(new AppConfig { HotkeyKeys = [VK_LCTRL, VK_Q] }).Service;
			using var strictService = CreateService(new AppConfig {
				HotkeyKeys = [VK_LCTRL, VK_Q],
				DistinguishLeftRightModifiers = true
			}).Service;

			// When
			string? actualDefault = defaultService.GetCurrentBindingText();
			string? actualStrict = strictService.GetCurrentBindingText();

			// Then
			Assert.Equal("Ctrl + Q", actualDefault);
			Assert.Equal("LCtrl + Q", actualStrict);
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
		public void Reinstall_WithoutHookThreadOrAfterDispose_DoesNotThrow() {
			// Given
			var (service, _) = CreateService();

			// When
			Exception? actualBeforeDispose = Record.Exception(() => service.Reinstall());
			service.Dispose();
			Exception? actualAfterDispose = Record.Exception(() => service.Reinstall());

			// Then
			Assert.Null(actualBeforeDispose);
			Assert.Null(actualAfterDispose);
		}

		[Fact]
		public void ClearPressedKeys_WhileHotkeyHeld_ResetsHoldAndSuppressesStillHeldMainKeyUntilKeyUp() {
			// Given
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_LCTRL, VK_Q] });
			using var _ = service;
			int releasedCount = 0;
			service.HotkeyReleased += () => releasedCount++;
			PressKey(service, platform, VK_LCTRL);
			PressKey(service, platform, VK_Q);

			// When: ClearPressedKeys called while Q is still physically down
			service.ClearPressedKeys();
			bool actualQRepeatEaten = PressKey(service, platform, VK_Q);
			bool actualQUpEaten = ReleaseKey(service, platform, VK_Q);
			bool actualFreshQDownEaten = PressKey(service, platform, VK_Q);

			// Then: no HotkeyReleased fired, Q suppressed until keyup, next fresh Q passes through
			Assert.Equal(0, releasedCount);
			Assert.True(actualQRepeatEaten);
			Assert.True(actualQUpEaten);
			Assert.False(actualFreshQDownEaten);
		}

		[Fact]
		public void ProcessKeyEvent_BufferToggleKeyPressedWhileHeld_FiresBufferModeToggleAndFallsBackToSpaceWhenTabBusy() {
			// Given: main hotkey LCtrl+Q, NavigationKey not set -> Tab toggles buffer mode
			var config = new AppConfig { HotkeyKeys = [VK_LCTRL, VK_Q] };
			var (service, platform) = CreateService(config);
			using var _ = service;
			int bufferToggleCount = 0;
			service.BufferModeTogglePressed += () => bufferToggleCount++;

			Assert.Equal(VK_TAB, service.GetBufferToggleVirtualKey());

			// When: hold Ctrl+Q and tap Tab
			PressKey(service, platform, VK_LCTRL);
			PressKey(service, platform, VK_Q);
			bool actualTabEaten = PressKey(service, platform, VK_TAB);
			ReleaseKey(service, platform, VK_TAB);
			ReleaseKey(service, platform, VK_Q);
			ReleaseKey(service, platform, VK_LCTRL);

			// Then
			Assert.True(actualTabEaten);
			Assert.Equal(1, bufferToggleCount);

			// When: NavigationKey is Tab -> buffer toggle falls back to Space
			config.NavigationKey = VK_TAB;
			service.SetConfig(config);
			Assert.Equal(VK_SPACE, service.GetBufferToggleVirtualKey());

			PressKey(service, platform, VK_LCTRL);
			PressKey(service, platform, VK_Q);
			bool actualSpaceEaten = PressKey(service, platform, VK_SPACE);
			ReleaseKey(service, platform, VK_SPACE);
			ReleaseKey(service, platform, VK_Q);
			ReleaseKey(service, platform, VK_LCTRL);

			Assert.True(actualSpaceEaten);
			Assert.Equal(2, bufferToggleCount);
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

		[Theory]
		[InlineData(0x5B)] // LWin
		[InlineData(0x5C)] // RWin
		public void ProcessKeyEvent_WinComboTriggered_SendsMenuMaskKey(int winVk) {
			// Given
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [winVk, VK_Q] });
			using var _ = service;

			// When
			PressKey(service, platform, winVk);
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
		public void ProcessKeyEvent_StaleSuppressedKeyPhysicallyReleased_PrunesSuppressedKeyBeforeNextPress() {
			// Given: Q moved to _suppressedUntilUp via ClearPressedKeys, then physically released without hook keyup
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_LCTRL, VK_Q] });
			using var _ = service;
			PressKey(service, platform, VK_LCTRL);
			PressKey(service, platform, VK_Q);
			service.ClearPressedKeys();
			platform.PhysicallyDownKeys.Clear();

			// When: another key press triggers prune, then fresh Q is pressed
			PressKey(service, platform, VK_A);
			ReleaseKey(service, platform, VK_A);
			bool actualQDownEaten = PressKey(service, platform, VK_Q);

			// Then: stale Q in _suppressedUntilUp was pruned so fresh Q passes through
			Assert.False(actualQDownEaten);
		}

		[Fact]
		public void ProcessKeyEvent_StaleEatenKeyPhysicallyReleased_PrunesEatenKeyBeforeNextPress() {
			// Given: CapsLock held, Esc cancels hotkey and stays in _eatenKeys; Esc keyup is lost (e.g. UAC)
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_CAPS] });
			using var _ = service;
			PressKey(service, platform, VK_CAPS);
			bool actualEscDownEaten = PressKey(service, platform, VK_ESC);
			Assert.True(actualEscDownEaten);
			platform.PhysicallyDownKeys.Clear();

			// When: next keydown prunes stale Esc from _eatenKeys, then late Esc keyup arrives
			PressKey(service, platform, VK_A);
			bool actualLateEscUpEaten = ReleaseKey(service, platform, VK_ESC);

			// Then: because Esc was pruned from _eatenKeys, the late keyup is NOT eaten
			Assert.False(actualLateEscUpEaten);
		}

		[Fact]
		public void ProcessKeyEvent_ModifierOnlyHotkey_DoesNotEatKeysAndFiresHoldThenRelease() {
			// Given
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_LCTRL, VK_LALT] });
			using var _ = service;
			var events = new List<string>();
			service.HotkeyHeldDown += () => events.Add("held");
			service.HotkeyReleased += () => events.Add("released");

			// When
			bool actualCtrlDown = PressKey(service, platform, VK_LCTRL);
			bool actualAltDown = PressKey(service, platform, VK_LALT, WM_SYSKEYDOWN);
			bool actualAltUp = ReleaseKey(service, platform, VK_LALT, WM_SYSKEYUP);
			bool actualCtrlUp = ReleaseKey(service, platform, VK_LCTRL);

			// Then
			Assert.False(actualCtrlDown);
			Assert.False(actualAltDown);
			Assert.False(actualAltUp);
			Assert.False(actualCtrlUp);
			Assert.Equal(["held", "released"], events);
			Assert.Equal(1, platform.MenuMaskSendCount);
		}

		[Fact]
		public void ProcessKeyEvent_RightModifierMatchingLeftModifierInConfig_TriggersHotkey() {
			// Given: config specifies LCtrl + Q, user presses RCtrl + Q
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_LCTRL, VK_Q] });
			using var _ = service;
			int heldCount = 0;
			service.HotkeyHeldDown += () => heldCount++;

			// When
			PressKey(service, platform, 0xA3); // RCtrl
			bool actualQEaten = PressKey(service, platform, VK_Q);

			// Then
			Assert.True(actualQEaten);
			Assert.Equal(1, heldCount);
		}

		[Fact]
		public void ProcessKeyEvent_BothLeftAndRightModifiersHeld_ReleasingOneKeepsHotkeyHeld() {
			// Given: LCtrl + RCtrl + Q held; hotkey is [LCtrl, Q]
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_LCTRL, VK_Q] });
			using var _ = service;
			int releasedCount = 0;
			service.HotkeyReleased += () => releasedCount++;
			PressKey(service, platform, VK_LCTRL);
			PressKey(service, platform, 0xA3); // RCtrl
			PressKey(service, platform, VK_Q);

			// When: release LCtrl while RCtrl + Q remain held, then release RCtrl
			ReleaseKey(service, platform, VK_LCTRL);
			Assert.Equal(0, releasedCount);

			ReleaseKey(service, platform, 0xA3);

			// Then
			Assert.Equal(1, releasedCount);
		}

		[Fact]
		public void ProcessKeyEvent_NavigationKeyMatchesOppositeSideModifier_FiresNavigationEvent() {
			// Given: NavigationKey is LShift (0xA0), user presses RShift (0xA1) while CapsLock held
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_CAPS], NavigationKey = VK_LSHIFT });
			using var _ = service;
			int navCount = 0;
			service.NavigationHotkeyPressed += () => navCount++;
			PressKey(service, platform, VK_CAPS);

			// When
			bool actualRShiftDownEaten = PressKey(service, platform, 0xA1);
			bool actualRShiftUpEaten = ReleaseKey(service, platform, 0xA1);

			// Then: RShift down is eaten (nav triggered), modifier keyup is passed through
			Assert.True(actualRShiftDownEaten);
			Assert.False(actualRShiftUpEaten);
			Assert.Equal(1, navCount);
		}

		[Fact]
		public void ProcessKeyEvent_MainKeyReleasedBeforeModifierInTwoKeyCombo_FiresReleaseAndEatsMainKeyUp() {
			// Given
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_LCTRL, VK_Q] });
			using var _ = service;
			var events = new List<string>();
			service.HotkeyHeldDown += () => events.Add("held");
			service.HotkeyReleased += () => events.Add("released");

			// When
			PressKey(service, platform, VK_LCTRL);
			PressKey(service, platform, VK_Q);
			bool actualQUpEaten = ReleaseKey(service, platform, VK_Q);
			bool actualCtrlUpEaten = ReleaseKey(service, platform, VK_LCTRL);

			// Then
			Assert.True(actualQUpEaten);
			Assert.False(actualCtrlUpEaten);
			Assert.Equal(["held", "released"], events);
		}

		[Fact]
		public void ProcessKeyEvent_MultipleEatenKeysStillHeldOnModifierRelease_SuppressesAllUntilKeyUp() {
			// Given: LCtrl + Q held, Tab (nav) also held while LCtrl is released
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_LCTRL, VK_Q], NavigationKey = VK_TAB });
			using var _ = service;
			PressKey(service, platform, VK_LCTRL);
			PressKey(service, platform, VK_Q);
			PressKey(service, platform, VK_TAB);

			// When: release LCtrl while both Q and Tab are still physically down
			ReleaseKey(service, platform, VK_LCTRL);
			bool actualQRepeatEaten = PressKey(service, platform, VK_Q);
			bool actualTabRepeatEaten = PressKey(service, platform, VK_TAB);
			bool actualQUpEaten = ReleaseKey(service, platform, VK_Q);
			bool actualTabUpEaten = ReleaseKey(service, platform, VK_TAB);

			// Then
			Assert.True(actualQRepeatEaten);
			Assert.True(actualTabRepeatEaten);
			Assert.True(actualQUpEaten);
			Assert.True(actualTabUpEaten);
		}

		[Fact]
		public void ProcessKeyEvent_ConfigClearedWhileHotkeyHeld_ReleasesOnNextKeyUp() {
			// Given
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_LCTRL, VK_Q] });
			using var _ = service;
			int releasedCount = 0;
			service.HotkeyReleased += () => releasedCount++;
			PressKey(service, platform, VK_LCTRL);
			PressKey(service, platform, VK_Q);

			// When: config hotkey cleared while held, then LCtrl released
			service.SetConfig(new AppConfig { HotkeyKeys = null });
			ReleaseKey(service, platform, VK_LCTRL);

			// Then
			Assert.Equal(1, releasedCount);
		}

		[Fact]
		public void ProcessKeyEvent_UnknownWindowMessage_PassesThroughWithoutChangingState() {
			// Given
			var (service, _) = CreateService(new AppConfig { HotkeyKeys = [VK_CAPS] });
			using var _ = service;
			int heldCount = 0;
			service.HotkeyHeldDown += () => heldCount++;

			// When: WM_MOUSEMOVE (0x0200) is neither keydown nor keyup
			bool actualEaten = service.ProcessKeyEvent(0, 0x0200, VK_CAPS, IntPtr.Zero);

			// Then
			Assert.False(actualEaten);
			Assert.Equal(0, heldCount);
		}

		[Fact]
		public void TryTriggerWatchdog_IdleNotDisposed_ReturnsTrue() {
			// Given
			var (service, _) = CreateService(new AppConfig { HotkeyKeys = [VK_CAPS] });
			using var _ = service;

			// When
			bool actualTriggered = service.TryTriggerWatchdog();

			// Then
			Assert.True(actualTriggered);
		}

		[Fact]
		public void TryTriggerWatchdog_WhileKeyPressedOrCapturingOrHeldOrDisposed_ReturnsFalse() {
			// Given
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_CAPS] });
			using var _ = service;
			platform.DelayHandler = (_, token) => Task.Delay(Timeout.Infinite, token);

			// When / Then: key pressed
			PressKey(service, platform, VK_A);
			Assert.False(service.TryTriggerWatchdog());
			ReleaseKey(service, platform, VK_A);

			// Hotkey held
			PressKey(service, platform, VK_CAPS);
			Assert.False(service.TryTriggerWatchdog());
			ReleaseKey(service, platform, VK_CAPS);

			// Capturing
			service.StartCapturing(singleKey: true);
			Assert.False(service.TryTriggerWatchdog());
			service.StopCapturing();

			// Disposed
			service.Dispose();
			Assert.False(service.TryTriggerWatchdog());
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
		public void IsPaused_SetTrueWhileHotkeyHeld_CancelsHotkeySetsFlagAndSuppressesHeldKeyUntilKeyUp() {
			// Given
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_CAPS] });
			using var _ = service;
			int cancelCount = 0;
			service.HotkeyCanceled += () => cancelCount++;
			PressKey(service, platform, VK_CAPS);

			// When
			service.IsPaused = true;
			bool actualRepeatEaten = PressKey(service, platform, VK_CAPS);
			bool actualUpEaten = ReleaseKey(service, platform, VK_CAPS);
			bool actualNextPressEaten = PressKey(service, platform, VK_CAPS);

			// Then
			Assert.True(service.IsPaused);
			Assert.Equal(1, cancelCount);
			Assert.True(actualRepeatEaten);
			Assert.True(actualUpEaten);
			Assert.False(actualNextPressEaten);
		}

		[Fact]
		public void IsPaused_SetFalseAfterPause_ResumesHotkeyDetection() {
			// Given
			var (service, platform) = CreateService(new AppConfig { HotkeyKeys = [VK_CAPS] });
			using var _ = service;
			int heldCount = 0;
			service.HotkeyHeldDown += () => heldCount++;
			service.IsPaused = true;
			PressKey(service, platform, VK_CAPS);
			ReleaseKey(service, platform, VK_CAPS);

			// When
			service.IsPaused = false;
			bool actualEaten = PressKey(service, platform, VK_CAPS);

			// Then
			Assert.False(service.IsPaused);
			Assert.True(actualEaten);
			Assert.Equal(1, heldCount);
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

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void StartCapturing_EscapePressed_CancelsListeningStopsAndEatsKeyUp(bool singleKey) {
			// Given
			var (service, platform) = CreateService();
			using var _ = service;
			platform.DelayHandler = (_, token) => Task.Delay(Timeout.Infinite, token);
			int canceledCount = 0;
			int stoppedCount = 0;
			service.ListeningCanceled += () => canceledCount++;
			service.ListeningStopped += () => stoppedCount++;
			service.StartCapturing(singleKey: singleKey);

			// When
			bool actualEscDownEaten = PressKey(service, platform, VK_ESC);
			bool actualEscUpEaten = ReleaseKey(service, platform, VK_ESC);

			// Then
			Assert.True(actualEscDownEaten);
			Assert.True(actualEscUpEaten);
			Assert.Equal(1, canceledCount);
			Assert.Equal(1, stoppedCount);
		}

		[Fact]
		public void StartCapturing_TwoKeyComboPressedAndReleased_CapturesComboEatsMainKeyUpAndPassesModifierKeyUp() {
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
			bool actualCtrlDownEaten = PressKey(service, platform, VK_LCTRL);
			bool actualCtrlRepeatEaten = PressKey(service, platform, VK_LCTRL);
			bool actualQDownEaten = PressKey(service, platform, VK_Q);
			bool actualQUpEaten = ReleaseKey(service, platform, VK_Q);
			Assert.Null(actualCombo);
			bool actualCtrlUpEaten = ReleaseKey(service, platform, VK_LCTRL);

			// Then
			Assert.True(actualCtrlDownEaten);
			Assert.True(actualCtrlRepeatEaten);
			Assert.True(actualQDownEaten);
			Assert.True(actualQUpEaten);
			Assert.False(actualCtrlUpEaten);
			Assert.Equal(["Ctrl", "Ctrl + Q"], displays);
			Assert.Equal([0x11, VK_Q], actualCombo);
		}

		[Fact]
		public void StartCapturing_LeftAndRightSameModifierWithDefaultMode_RejectedAsSingleModifier() {
			// Given
			var (service, platform) = CreateService();
			using var _ = service;
			platform.DelayHandler = (_, token) => Task.Delay(Timeout.Infinite, token);
			List<int>? actualCombo = null;
			List<string> displays = [];
			service.HotkeyCaptured += c => actualCombo = c;
			service.DisplayUpdated += d => displays.Add(d);
			service.StartCapturing(singleKey: false);

			// When: LCtrl + RCtrl pressed and released without DistinguishLeftRightModifiers
			PressKey(service, platform, VK_LCTRL);
			PressKey(service, platform, 0xA3);
			ReleaseKey(service, platform, 0xA3);
			ReleaseKey(service, platform, VK_LCTRL);

			// Then: collapsed to single generic Ctrl -> rejected and display cleared
			Assert.Null(actualCombo);
			Assert.Equal(["Ctrl", ""], displays);
		}

		[Fact]
		public void StartCapturing_DistinguishLeftRightEnabled_CapturesDistinctLeftAndRightModifiersAndTriggersOnlyExactSide() {
			// Given
			var config = new AppConfig { DistinguishLeftRightModifiers = true };
			var (service, platform) = CreateService(config);
			using var _ = service;
			platform.DelayHandler = (_, token) => Task.Delay(Timeout.Infinite, token);
			List<int>? actualCombo = null;
			List<string> displays = [];
			service.HotkeyCaptured += c => actualCombo = c;
			service.DisplayUpdated += d => displays.Add(d);
			service.StartCapturing(singleKey: false);

			// When: capture LCtrl + RCtrl
			PressKey(service, platform, VK_LCTRL);
			PressKey(service, platform, 0xA3);
			ReleaseKey(service, platform, 0xA3);
			ReleaseKey(service, platform, VK_LCTRL);

			// Then
			Assert.Equal(["LCtrl", "LCtrl + RCtrl"], displays);
			Assert.Equal([VK_LCTRL, 0xA3], actualCombo);

			// When: configure LCtrl + Q with DistinguishLeftRightModifiers=true and press RCtrl + Q vs LCtrl + Q
			config.HotkeyKeys = [VK_LCTRL, VK_Q];
			config.NavigationKey = 0xA3; // RCtrl does not overlap LCtrl in strict mode
			service.SetConfig(config);
			int heldCount = 0;
			int navCount = 0;
			service.HotkeyHeldDown += () => heldCount++;
			service.NavigationHotkeyPressed += () => navCount++;

			Assert.False(service.OverlapsMainHotkey(0xA3));
			Assert.True(service.OverlapsMainHotkey(VK_LCTRL));

			// RCtrl + Q must NOT trigger LCtrl + Q
			PressKey(service, platform, 0xA3);
			PressKey(service, platform, VK_Q);
			ReleaseKey(service, platform, VK_Q);
			ReleaseKey(service, platform, 0xA3);
			Assert.Equal(0, heldCount);

			// LCtrl + Q triggers, and tapping RCtrl navigates while held
			PressKey(service, platform, VK_LCTRL);
			PressKey(service, platform, VK_Q);
			bool actualNavEaten = PressKey(service, platform, 0xA3);
			ReleaseKey(service, platform, 0xA3);
			ReleaseKey(service, platform, VK_Q);
			ReleaseKey(service, platform, VK_LCTRL);

			Assert.Equal(1, heldCount);
			Assert.Equal(1, navCount);
			Assert.True(actualNavEaten);
		}

		[Fact]
		public void ProcessKeyEvent_GenericModifierSavedBeforeEnablingDistinguishMode_StillMatchesEitherSide() {
			// Given: generic Ctrl (0x11) + Q saved before user enabled DistinguishLeftRightModifiers
			var config = new AppConfig {
				HotkeyKeys = [0x11, VK_Q],
				DistinguishLeftRightModifiers = true
			};
			var (service, platform) = CreateService(config);
			using var _ = service;
			int heldCount = 0;
			service.HotkeyHeldDown += () => heldCount++;

			// When: press RCtrl + Q
			PressKey(service, platform, 0xA3);
			PressKey(service, platform, VK_Q);
			ReleaseKey(service, platform, VK_Q);
			ReleaseKey(service, platform, 0xA3);

			// Then
			Assert.Equal(1, heldCount);
		}

		[Fact]
		public void StartCapturing_ComboModeBackspaceAndDelete_RecordedAsComboKeysInsteadOfClearing() {
			// Given
			var (service, platform) = CreateService();
			using var _ = service;
			platform.DelayHandler = (_, token) => Task.Delay(Timeout.Infinite, token);
			int singleClearedCount = 0;
			List<int>? actualCombo = null;
			service.SingleKeyCleared += () => singleClearedCount++;
			service.HotkeyCaptured += c => actualCombo = c;
			service.StartCapturing(singleKey: false);

			// When
			PressKey(service, platform, VK_BACK);
			PressKey(service, platform, VK_DELETE);
			ReleaseKey(service, platform, VK_DELETE);
			ReleaseKey(service, platform, VK_BACK);

			// Then
			Assert.Equal(0, singleClearedCount);
			Assert.Equal([VK_BACK, VK_DELETE], actualCombo);
		}

		[Fact]
		public void StartCapturing_WhileServiceIsPaused_StillCapturesHotkey() {
			// Given
			var (service, platform) = CreateService();
			using var _ = service;
			platform.DelayHandler = (_, token) => Task.Delay(Timeout.Infinite, token);
			int? actualKey = null;
			service.SingleKeyCaptured += k => actualKey = k;
			service.IsPaused = true;
			service.StartCapturing(singleKey: true);

			// When
			bool actualDownEaten = PressKey(service, platform, VK_TAB);
			bool actualUpEaten = ReleaseKey(service, platform, VK_TAB);

			// Then: single key captured and its subsequent keyup is eaten
			Assert.True(actualDownEaten);
			Assert.True(actualUpEaten);
			Assert.Equal(VK_TAB, actualKey);
		}

		[Fact]
		public void StartCapturing_KeyPressedBeforeCaptureStartedReleasedDuringCapture_DoesNotCommitOrEatKeyUp() {
			// Given: 'A' was pressed before StartCapturing
			var (service, platform) = CreateService();
			using var _ = service;
			platform.DelayHandler = (_, token) => Task.Delay(Timeout.Infinite, token);
			List<int>? actualCombo = null;
			service.HotkeyCaptured += c => actualCombo = c;
			PressKey(service, platform, VK_A);

			// When: capture starts, then pre-held 'A' is released
			service.StartCapturing(singleKey: false);
			bool actualAUpEaten = ReleaseKey(service, platform, VK_A);

			// Then
			Assert.False(actualAUpEaten);
			Assert.Null(actualCombo);
		}

		[Theory]
		[InlineData(0x13)] // Pause
		[InlineData(0x14)] // CapsLock
		[InlineData(0x2D)] // Insert
		[InlineData(0x91)] // ScrollLock
		[InlineData(0x70)] // F1 (lower bound)
		[InlineData(0x87)] // F24 (upper bound)
		public void StartCapturing_AllowedSingleHotkeyReleased_CapturesSingleKey(int allowedVk) {
			// Given
			var (service, platform) = CreateService();
			using var _ = service;
			platform.DelayHandler = (_, token) => Task.Delay(Timeout.Infinite, token);
			List<int>? actualCombo = null;
			service.HotkeyCaptured += c => actualCombo = c;
			service.StartCapturing(singleKey: false);

			// When
			PressKey(service, platform, allowedVk);
			ReleaseKey(service, platform, allowedVk);

			// Then
			Assert.Equal([allowedVk], actualCombo);
		}

		[Theory]
		[InlineData(0x41)] // A
		[InlineData(0x6F)] // Num/ (just below F1)
		[InlineData(0x88)] // Unassigned (just above F24)
		public void StartCapturing_DisallowedSingleKeyReleased_ClearsCapturedAndDisplayWithoutCommitting(int disallowedVk) {
			// Given
			var (service, platform) = CreateService();
			using var _ = service;
			platform.DelayHandler = (_, token) => Task.Delay(Timeout.Infinite, token);
			List<int>? actualCombo = null;
			List<string> displays = [];
			service.HotkeyCaptured += c => actualCombo = c;
			service.DisplayUpdated += d => displays.Add(d);
			service.StartCapturing(singleKey: false);

			// When: disallowed key released alone -> rejected & display cleared -> then CapsLock captured alone
			PressKey(service, platform, disallowedVk);
			ReleaseKey(service, platform, disallowedVk);
			Assert.Null(actualCombo);
			Assert.Equal("", displays[^1]);

			PressKey(service, platform, VK_CAPS);
			ReleaseKey(service, platform, VK_CAPS);

			// Then
			Assert.Equal([VK_CAPS], actualCombo);
		}

		[Fact]
		public void StartCapturing_FiveKeysPressed_AutoCompletesOnFifthKeyAndEatsSubsequentKeyUp() {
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
			bool actualEUpEaten = ReleaseKey(service, platform, VK_E);

			// Then
			Assert.Equal([VK_A, VK_B, VK_C, VK_D, VK_E], actualCombo);
			Assert.True(actualEUpEaten);
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public async Task StartCapturing_TimeoutElapsesWithNoKeys_FiresListeningCanceledAndIdling(bool singleKey) {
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
			service.StartCapturing(singleKey: singleKey);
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
			Assert.Equal([0x11, VK_Q], actualCombo);
		}

		[Fact]
		public async Task StartCapturing_ComboTimeoutWithDisallowedSingleKeyHeld_FiresListeningCanceled() {
			// Given: 'A' stays held down until timeout elapses
			var (service, platform) = CreateService();
			using var _ = service;
			var allowCountdown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			platform.DelayHandler = async (_, token) => await allowCountdown.Task.WaitAsync(token);

			var canceledTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			int capturedCount = 0;
			service.HotkeyCaptured += _ => capturedCount++;
			service.ListeningCanceled += () => canceledTcs.TrySetResult();

			service.StartCapturing(singleKey: false);
			PressKey(service, platform, VK_A);

			// When
			allowCountdown.SetResult();
			await canceledTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));

			// Then
			Assert.Equal(0, capturedCount);
		}

		[Fact]
		public async Task StartCapturing_RestartedWhileActive_CancelsOldTimerWithoutFiringStopped() {
			// Given: first capture waits on gate1; second capture waits indefinitely
			var (service, platform) = CreateService();
			using var _ = service;
			int delayCalls = 0;
			var firstDelayStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			platform.DelayHandler = async (_, token) => {
				if (Interlocked.Increment(ref delayCalls) == 1)
					firstDelayStarted.TrySetResult();
				await Task.Delay(Timeout.Infinite, token);
			};

			int stoppedCount = 0;
			int? actualSingle = null;
			service.ListeningStopped += () => stoppedCount++;
			service.SingleKeyCaptured += k => actualSingle = k;

			service.StartCapturing(singleKey: false);
			await firstDelayStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

			// When: restart capture as singleKey without firing ListeningStopped for the first session
			service.StartCapturing(singleKey: true);
			Assert.Equal(0, stoppedCount);

			PressKey(service, platform, VK_TAB);

			// Then
			Assert.Equal(VK_TAB, actualSingle);
			Assert.Equal(1, stoppedCount);
		}

		[Fact]
		public async Task StartCapturing_StaleTimerCompletesFifthTickAfterRestart_IgnoredByPostLoopGenerationGuard() {
			// Given: ticks 1..4 pass immediately; tick 5 blocks until after StartCapturing restarts so execution reaches the post-loop lock check
			var (service, platform) = CreateService();
			using var _ = service;
			var fifthDelayEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var fifthTickRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			int callNum = 0;
			platform.DelayHandler = async (_, token) => {
				int current = Interlocked.Increment(ref callNum);
				if (current < 5)
					return;
				if (current == 5) {
					fifthDelayEntered.TrySetResult();
					await fifthTickRelease.Task;
				} else {
					await Task.Delay(Timeout.Infinite, token);
				}
			};

			int canceledCount = 0;
			int stoppedCount = 0;
			service.ListeningCanceled += () => canceledCount++;
			service.ListeningStopped += () => stoppedCount++;

			service.StartCapturing(singleKey: false);
			Task firstTask = service.CaptureTimeoutTask!;
			await fifthDelayEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));

			service.StartCapturing(singleKey: true);

			// When: release tick 5 so the stale loop finishes and enters the post-loop generation guard
			fifthTickRelease.SetResult();
			await firstTask.WaitAsync(TimeSpan.FromSeconds(2));

			// Then: stale task exited cleanly without canceling or stopping the active second capture
			Assert.Equal(0, canceledCount);
			Assert.Equal(0, stoppedCount);
		}

		[Fact]
		public async Task StartCapturing_DelayThrowsUnexpectedException_LogsErrorAndStopsCleanlyOnStopCapturing() {
			// Given
			using var tempLogs = new TempDirectoryScope();
			LogService.ScopedLogDirectory.Value = tempLogs.RootPath;
			try {
				var (service, platform) = CreateService();
				using var _ = service;
				platform.DelayHandler = (_, _) => throw new InvalidOperationException("Simulated timer failure");
				int canceledCount = 0;
				int stoppedCount = 0;
				service.ListeningCanceled += () => canceledCount++;
				service.ListeningStopped += () => stoppedCount++;

				// When: wait for CaptureTimeoutTask to finish catch block before calling StopCapturing
				service.StartCapturing(singleKey: false);
				await service.CaptureTimeoutTask!.WaitAsync(TimeSpan.FromSeconds(2));
				Assert.Equal(0, stoppedCount);

				service.StopCapturing();

				// Then
				Assert.Equal(0, canceledCount);
				Assert.Equal(1, stoppedCount);
				string actualLog = File.ReadAllText(Path.Combine(tempLogs.RootPath, "log.txt"));
				Assert.Contains("Capture timeout task error", actualLog);
				Assert.Contains("Simulated timer failure", actualLog);
			} finally {
				LogService.ScopedLogDirectory.Value = null;
			}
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
