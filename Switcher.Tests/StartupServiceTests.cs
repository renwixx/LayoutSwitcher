using Switcher.Services;
using Switcher.Tests.TestSupport;
using Xunit;

namespace Switcher.Tests {
	public class StartupServiceTests {
		[Fact]
		public void IsEnabled_RegistryContainsExecutablePath_ReturnsTrue() {
			// Given
			var registry = new FakeStartupRegistry();
			registry.Seed("Switcher", "\"C:\\Apps\\Switcher.exe\"");

			// When
			bool actualEnabled = StartupService.IsEnabled(registry);

			// Then
			Assert.True(actualEnabled);
		}

		[Fact]
		public void IsEnabled_RegistryValueMissing_ReturnsFalse() {
			// Given
			var registry = new FakeStartupRegistry();

			// When
			bool actualEnabled = StartupService.IsEnabled(registry);

			// Then
			Assert.False(actualEnabled);
		}

		[Fact]
		public void IsEnabled_RegistryValueIsWhitespace_ReturnsFalse() {
			// Given
			var registry = new FakeStartupRegistry();
			registry.Seed("Switcher", "   ");

			// When
			bool actualEnabled = StartupService.IsEnabled(registry);

			// Then
			Assert.False(actualEnabled);
		}

		[Fact]
		public void IsEnabled_RegistryReadThrows_ReturnsFalse() {
			// Given
			var registry = new FakeStartupRegistry {
				GetException = new UnauthorizedAccessException("Access denied")
			};

			// When
			bool actualEnabled = StartupService.IsEnabled(registry);

			// Then
			Assert.False(actualEnabled);
		}

		[Fact]
		public void SetEnabled_TrueWithValidExePath_WritesQuotedPathAndReturnsTrue() {
			// Given
			var registry = new FakeStartupRegistry();
			const string exePath = @"C:\Apps\Switcher\Switcher.exe";

			// When
			bool actualSuccess = StartupService.SetEnabled(true, registry, exePath);

			// Then
			Assert.True(actualSuccess);
			Assert.Equal("\"C:\\Apps\\Switcher\\Switcher.exe\"", registry.Values["Switcher"]);
		}

		[Theory]
		[InlineData(null)]
		[InlineData("")]
		[InlineData("   ")]
		public void SetEnabled_TrueWithMissingExePath_ReturnsFalseWithoutWriting(string? exePath) {
			// Given
			var registry = new FakeStartupRegistry();

			// When
			bool actualSuccess = StartupService.SetEnabled(true, registry, exePath);

			// Then
			Assert.False(actualSuccess);
			Assert.Empty(registry.Values);
		}

		[Fact]
		public void SetEnabled_TrueWhenRegistryKeyUnavailable_ReturnsFalse() {
			// Given
			var registry = new FakeStartupRegistry { SetReturnsFalse = true };

			// When
			bool actualSuccess = StartupService.SetEnabled(true, registry, @"C:\Apps\Switcher.exe");

			// Then
			Assert.False(actualSuccess);
		}

		[Fact]
		public void SetEnabled_TrueWhenRegistryThrows_ReturnsFalse() {
			// Given
			var registry = new FakeStartupRegistry {
				SetException = new UnauthorizedAccessException("Registry locked")
			};

			// When
			bool actualSuccess = StartupService.SetEnabled(true, registry, @"C:\Apps\Switcher.exe");

			// Then
			Assert.False(actualSuccess);
		}

		[Fact]
		public void SetEnabled_FalseWhenValueExists_DeletesValueAndReturnsTrue() {
			// Given
			var registry = new FakeStartupRegistry();
			registry.Seed("Switcher", "\"C:\\Apps\\Switcher.exe\"");

			// When
			bool actualSuccess = StartupService.SetEnabled(false, registry, @"C:\Apps\Switcher.exe");

			// Then
			Assert.True(actualSuccess);
			Assert.DoesNotContain("Switcher", registry.Values.Keys);
		}

		[Fact]
		public void SetEnabled_FalseWhenValueAlreadyMissing_ReturnsTrue() {
			// Given
			var registry = new FakeStartupRegistry();

			// When
			bool actualSuccess = StartupService.SetEnabled(false, registry, null);

			// Then
			Assert.True(actualSuccess);
		}

		[Fact]
		public void SetEnabled_FalseWhenRegistryKeyUnavailable_ReturnsFalse() {
			// Given
			var registry = new FakeStartupRegistry { DeleteReturnsFalse = true };

			// When
			bool actualSuccess = StartupService.SetEnabled(false, registry, null);

			// Then
			Assert.False(actualSuccess);
		}

		[Fact]
		public void SetEnabled_FalseWhenRegistryThrows_ReturnsFalse() {
			// Given
			var registry = new FakeStartupRegistry {
				DeleteException = new UnauthorizedAccessException("Registry locked")
			};

			// When
			bool actualSuccess = StartupService.SetEnabled(false, registry, null);

			// Then
			Assert.False(actualSuccess);
		}
	}
}
