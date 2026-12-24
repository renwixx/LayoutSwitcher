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
		public void Write_SecondRotationWhenLogOldExists_OverwritesExistingLogOldTxt() {
			// Given
			LogService.ScopedMaxLogBytes.Value = 64;
			LogService.Info("Entry one exceeding sixty-four bytes to trigger first rotation cleanly");
			LogService.Info("Entry two exceeding sixty-four bytes to trigger second rotation cleanly");

			// When
			LogService.Info("Entry three in fresh log");

			// Then
			string oldLogPath = _temp.GetPath("log.old.txt");
			string actualOldLog = File.ReadAllText(oldLogPath);
			Assert.Contains("Entry two", actualOldLog);
			Assert.DoesNotContain("Entry one", actualOldLog);
			Assert.Contains("Entry three in fresh log", File.ReadAllText(LogService.LogFilePath));
		}

		[Fact]
		public async Task Write_ConcurrentCallsFromMultipleThreads_PersistsAllEntriesWithoutLoss() {
			// Given
			string scopedDir = _temp.RootPath;
			Task[] writers = Enumerable.Range(0, 8)
				.Select(workerId => Task.Run(() => {
					LogService.ScopedLogDirectory.Value = scopedDir;
					for (int i = 0; i < 10; i++)
						LogService.Info($"worker-{workerId}-msg-{i}");
				}))
				.ToArray();

			// When
			await Task.WhenAll(writers);

			// Then
			string[] actualLines = File.ReadAllLines(LogService.LogFilePath);
			Assert.Equal(80, actualLines.Length);
			Assert.Contains(actualLines, l => l.Contains("worker-0-msg-0"));
			Assert.Contains(actualLines, l => l.Contains("worker-7-msg-9"));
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
