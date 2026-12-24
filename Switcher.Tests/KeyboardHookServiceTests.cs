using Switcher.Services;
using Xunit;

namespace Switcher.Tests {
	public class KeyboardHookServiceTests {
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
			// Given
			const int vkKeyA = 0x41;

			// When
			int actualNormalized = KeyboardHookService.NormalizeKey(vkKeyA);

			// Then
			Assert.Equal(0x41, actualNormalized);
		}

		[Theory]
		[InlineData(0x08, "Backspace")]
		[InlineData(0x14, "CapsLock")]
		[InlineData(0x20, "Space")]
		[InlineData(0x31, "1")]
		[InlineData(0x41, "A")]
		[InlineData(0x5B, "LWin")]
		[InlineData(0x65, "Num5")]
		[InlineData(0x70, "F1")]
		[InlineData(0x87, "F24")]
		[InlineData(0xA2, "LCtrl")]
		[InlineData(0xC0, "`")]
		public void FormatVirtualKey_KnownVirtualKey_ReturnsHumanReadableLabel(int vkCode, string expectedLabel) {
			// When
			string actualLabel = KeyboardHookService.FormatVirtualKey(vkCode);

			// Then
			Assert.Equal(expectedLabel, actualLabel);
		}

		[Fact]
		public void FormatHotkey_MultipleKeys_JoinsReadableNamesWithPlus() {
			// Given
			int[] keys = [0xA2, 0xA0, 0xC0];

			// When
			string actualFormatted = KeyboardHookService.FormatHotkey(keys);

			// Then
			const string expectedFormatted = "LCtrl + LShift + `";
			Assert.Equal(expectedFormatted, actualFormatted);
		}

		[Fact]
		public void FormatHotkey_EmptyKeySequence_ReturnsEmptyString() {
			// Given
			int[] keys = [];

			// When
			string actualFormatted = KeyboardHookService.FormatHotkey(keys);

			// Then
			Assert.Equal("", actualFormatted);
		}

		[Fact]
		public void HotkeyContainsKey_ExactKeyPresent_ReturnsTrue() {
			// Given
			int[] hotkey = [0xA2, 0x20];

			// When
			bool actualContains = KeyboardHookService.HotkeyContainsKey(hotkey, 0x20);

			// Then
			Assert.True(actualContains);
		}

		[Fact]
		public void HotkeyContainsKey_OppositeSideOfSameModifier_ReturnsTrue() {
			// Given
			int[] hotkey = [0xA2, 0x20];

			// When
			bool actualContains = KeyboardHookService.HotkeyContainsKey(hotkey, 0xA3);

			// Then
			Assert.True(actualContains);
		}

		[Fact]
		public void HotkeyContainsKey_GenericModifierMatchingLeftModifier_ReturnsTrue() {
			// Given
			int[] hotkey = [0xA2, 0x20];

			// When
			bool actualContains = KeyboardHookService.HotkeyContainsKey(hotkey, 0x11);

			// Then
			Assert.True(actualContains);
		}

		[Fact]
		public void HotkeyContainsKey_UnrelatedKey_ReturnsFalse() {
			// Given
			int[] hotkey = [0xA2, 0x20];

			// When
			bool actualContains = KeyboardHookService.HotkeyContainsKey(hotkey, 0x09);

			// Then
			Assert.False(actualContains);
		}

		[Fact]
		public void HotkeyContainsKey_NullHotkey_ReturnsFalse() {
			// When
			bool actualContains = KeyboardHookService.HotkeyContainsKey(null, 0x20);

			// Then
			Assert.False(actualContains);
		}

		[Fact]
		public void HotkeyContainsKey_NullKey_ReturnsFalse() {
			// Given
			int[] hotkey = [0xA2, 0x20];

			// When
			bool actualContains = KeyboardHookService.HotkeyContainsKey(hotkey, null);

			// Then
			Assert.False(actualContains);
		}

		[Fact]
		public void IsWindowsLayoutHotkey_EmptyList_ReturnsFalse() {
			// Given
			List<int> keys = [];

			// When
			bool actualResult = KeyboardHookService.IsWindowsLayoutHotkey(keys);

			// Then
			Assert.False(actualResult);
		}

		[Fact]
		public void IsWindowsLayoutHotkey_LeftWinAndSpace_ReturnsTrue() {
			// Given
			List<int> keys = [0x5B, 0x20];

			// When
			bool actualResult = KeyboardHookService.IsWindowsLayoutHotkey(keys);

			// Then
			Assert.True(actualResult);
		}

		[Fact]
		public void IsWindowsLayoutHotkey_RightWinAndSpace_ReturnsTrue() {
			// Given
			List<int> keys = [0x5C, 0x20];

			// When
			bool actualResult = KeyboardHookService.IsWindowsLayoutHotkey(keys);

			// Then
			Assert.True(actualResult);
		}

		[Fact]
		public void IsWindowsLayoutHotkey_NonSystemSingleFunctionKey_ReturnsFalse() {
			// Given
			List<int> keys = [0x78]; // F9

			// When
			bool actualResult = KeyboardHookService.IsWindowsLayoutHotkey(keys);

			// Then
			Assert.False(actualResult);
		}
	}
}
