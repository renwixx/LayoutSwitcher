using Switcher.Services;
using Xunit;

namespace Switcher.Tests {
	public class KeyboardHookHelperTests {
		[Theory]
		[InlineData(0xA0, 0x10)]
		[InlineData(0xA1, 0x10)]
		[InlineData(0xA2, 0x11)]
		[InlineData(0xA3, 0x11)]
		[InlineData(0xA4, 0x12)]
		[InlineData(0xA5, 0x12)]
		[InlineData(0x41, 0x41)]
		public void NormalizeKeyMapsLeftRightModifiers(int vk, int expected) {
			Assert.Equal(expected, KeyboardHookService.NormalizeKey(vk));
		}

		[Theory]
		[InlineData(0x14, "CapsLock")]
		[InlineData(0xC0, "`")]
		[InlineData(0x31, "1")]
		[InlineData(0xA2, "LCtrl")]
		[InlineData(0x70, "F1")]
		[InlineData(0x20, "Space")]
		public void FormatVirtualKeyProducesReadableLabels(int vk, string expected) {
			Assert.Equal(expected, KeyboardHookService.FormatVirtualKey(vk));
		}

		[Fact]
		public void FormatHotkeyJoinsReadableNames() {
			Assert.Equal("LCtrl + LShift + `", KeyboardHookService.FormatHotkey([0xA2, 0xA0, 0xC0]));
		}

		[Fact]
		public void HotkeyContainsKeyMatchesNormalizedModifiers() {
			Assert.True(KeyboardHookService.HotkeyContainsKey([0xA2, 0x20], 0xA3));
			Assert.True(KeyboardHookService.HotkeyContainsKey([0xA2, 0x20], 0x11));
			Assert.False(KeyboardHookService.HotkeyContainsKey([0xA2, 0x20], 0x09));
		}
	}
}
