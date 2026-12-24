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

		[Theory]
		[InlineData(null)]
		[InlineData("   ")]
		public void IsEnabled_RegistryValueMissingOrWhitespace_ReturnsFalse(string? seededValue) {
			// Given
			var registry = new FakeStartupRegistry();
			if (seededValue != null)
				registry.Seed("Switcher", seededValue);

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

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void SetEnabled_RegistryKeyUnavailable_ReturnsFalse(bool enabled) {
			// Given
			var registry = new FakeStartupRegistry { SetReturnsFalse = true, DeleteReturnsFalse = true };

			// When
			bool actualSuccess = StartupService.SetEnabled(enabled, registry, @"C:\Apps\Switcher.exe");

			// Then
			Assert.False(actualSuccess);
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void SetEnabled_RegistryThrows_ReturnsFalse(bool enabled) {
			// Given
			var exception = new UnauthorizedAccessException("Registry locked");
			var registry = new FakeStartupRegistry { SetException = exception, DeleteException = exception };

			// When
			bool actualSuccess = StartupService.SetEnabled(enabled, registry, @"C:\Apps\Switcher.exe");

			// Then
			Assert.False(actualSuccess);
		}

		private sealed class FakeTaskRunner : IStartupTaskRunner {
			public Func<string, int> Handler { get; set; } = _ => 0;
			public List<string> Invocations { get; } = [];

			public int RunSchtasks(string arguments) {
				Invocations.Add(arguments);
				return Handler(arguments);
			}
		}

		[Theory]
		[InlineData(0, true)]
		[InlineData(1, false)]
		public void IsElevatedEnabled_TaskQueryExitCode_ReturnsExpectedState(int exitCode, bool expected) {
			// Given
			var runner = new FakeTaskRunner { Handler = _ => exitCode };

			// When
			bool actual = StartupService.IsElevatedEnabled(runner);

			// Then
			Assert.Equal(expected, actual);
		}

		[Fact]
		public void SetElevatedEnabled_True_CreatesScheduledTaskAndRemovesStandardRunKey() {
			// Given
			var runner = new FakeTaskRunner { Handler = _ => 0 };
			var registry = new FakeStartupRegistry();
			registry.Seed("Switcher", "\"C:\\Apps\\Switcher.exe\"");

			// When
			bool actual = StartupService.SetElevatedEnabled(true, runner, registry, @"C:\Apps\Switcher.exe");

			// Then
			Assert.True(actual);
			Assert.Single(runner.Invocations);
			Assert.Contains("/Create", runner.Invocations[0]);
			Assert.DoesNotContain("Switcher", registry.Values.Keys);
		}

		[Fact]
		public void SetElevatedEnabled_False_DeletesScheduledTask() {
			// Given
			var runner = new FakeTaskRunner { Handler = _ => 0 };
			var registry = new FakeStartupRegistry();

			// When
			bool actual = StartupService.SetElevatedEnabled(false, runner, registry, @"C:\Apps\Switcher.exe");

			// Then
			Assert.True(actual);
			Assert.Contains("/Delete", runner.Invocations[0]);
		}

		[Fact]
		public void BuildElevatedTaskXml_EscapesPathAndSetsHighestAvailableLogonTrigger() {
			// When
			string xml = StartupService.BuildElevatedTaskXml(@"C:\Program Files\A & B\Switcher.exe");

			// Then
			Assert.Contains("<RunLevel>HighestAvailable</RunLevel>", xml);
			Assert.Contains("<LogonTrigger>", xml);
			Assert.Contains(@"C:\Program Files\A &amp; B\Switcher.exe", xml);
		}
	}
}
