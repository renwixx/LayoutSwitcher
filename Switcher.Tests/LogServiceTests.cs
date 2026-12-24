using Switcher.Services;
using Switcher.Tests.TestSupport;
using System.IO;
using Xunit;

namespace Switcher.Tests {
	public class LogServiceTests : IDisposable {
		private readonly TempDirectoryScope _temp = new();

		public LogServiceTests() {
			LogService.ScopedLogDirectory.Value = _temp.RootPath;
			LogService.ScopedMaxLogBytes.Value = null;
		}

		public void Dispose() {
			LogService.ScopedLogDirectory.Value = null;
			LogService.ScopedMaxLogBytes.Value = null;
			_temp.Dispose();
		}

		[Fact]
		public void Info_ValidMessage_WritesInfoEntryToLogFile() {
			// When
			LogService.Info("Switcher started");

			// Then
			string actualContent = File.ReadAllText(LogService.LogFilePath);
			Assert.Contains("[INFO] Switcher started", actualContent);
		}

		[Fact]
		public void Warn_ValidMessage_WritesWarnEntryToLogFile() {
			// When
			LogService.Warn("Clipboard busy");

			// Then
			string actualContent = File.ReadAllText(LogService.LogFilePath);
			Assert.Contains("[WARN] Clipboard busy", actualContent);
		}

		[Fact]
		public void Error_WithoutException_WritesErrorMessageOnly() {
			// When
			LogService.Error("Hook failed");

			// Then
			string actualContent = File.ReadAllText(LogService.LogFilePath);
			Assert.Contains("[ERROR] Hook failed", actualContent);
		}

		[Fact]
		public void Error_WithException_IncludesExceptionTypeAndMessage() {
			// Given
			var exception = new InvalidOperationException("Disk unavailable");

			// When
			LogService.Error("Save failed", exception);

			// Then
			string actualContent = File.ReadAllText(LogService.LogFilePath);
			Assert.Contains("[ERROR] Save failed: System.InvalidOperationException: Disk unavailable", actualContent);
		}

		[Fact]
		public void Write_ExistingLogReachesMaxBytes_RotatesToLogOldTxt() {
			// Given
			LogService.ScopedMaxLogBytes.Value = 64;
			LogService.Info("First log entry long enough to exceed the sixty-four byte rotation threshold");

			// When
			LogService.Info("Second entry after rotation");

			// Then
			string oldLogPath = _temp.GetPath("log.old.txt");
			Assert.True(File.Exists(oldLogPath));
			Assert.Contains("First log entry", File.ReadAllText(oldLogPath));
			string actualCurrentLog = File.ReadAllText(LogService.LogFilePath);
			Assert.Contains("Second entry after rotation", actualCurrentLog);
			Assert.DoesNotContain("First log entry", actualCurrentLog);
		}

		[Fact]
		public void Write_LogDirectoryBlockedByExistingFile_DoesNotThrow() {
			// Given
			string blockingFile = _temp.WriteFile("not_a_directory", "content");
			LogService.ScopedLogDirectory.Value = blockingFile;

			// When
			Exception? actualException = Record.Exception(() => LogService.Error("Should not throw"));

			// Then
			Assert.Null(actualException);
		}
	}
}
