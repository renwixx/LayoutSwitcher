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
		public void Write_ExistingLogBelowMaxBytes_DoesNotRotate() {
			// Given
			LogService.ScopedMaxLogBytes.Value = 10_000;
			LogService.Info("Short line one");

			// When
			LogService.Info("Short line two");

			// Then
			Assert.False(File.Exists(_temp.GetPath("log.old.txt")));
			string actualContent = File.ReadAllText(LogService.LogFilePath);
			Assert.Contains("Short line one", actualContent);
			Assert.Contains("Short line two", actualContent);
		}

		[Fact]
		public void Write_ExistingLogExactlyEqualToMaxBytes_RotatesToLogOldTxt() {
			// Given: write first entry, then set maxBytes to exact file length
			LogService.Info("Exact boundary line");
			long exactSize = new FileInfo(LogService.LogFilePath).Length;
			LogService.ScopedMaxLogBytes.Value = exactSize;

			// When
			LogService.Info("Line after exact boundary");

			// Then
			string oldLogPath = _temp.GetPath("log.old.txt");
			Assert.True(File.Exists(oldLogPath));
			Assert.Contains("Exact boundary line", File.ReadAllText(oldLogPath));
			Assert.Contains("Line after exact boundary", File.ReadAllText(LogService.LogFilePath));
		}

		[Fact]
		public void Write_NestedNonExistentLogDirectory_CreatesDirectoryAndWritesFile() {
			// Given
			string nestedDir = Path.Combine(_temp.RootPath, "sub", "logs");
			LogService.ScopedLogDirectory.Value = nestedDir;

			// When
			LogService.Info("Nested dir message");

			// Then
			Assert.True(Directory.Exists(nestedDir));
			Assert.Contains("Nested dir message", File.ReadAllText(Path.Combine(nestedDir, "log.txt")));
		}

		[Fact]
		public void ResolveLogDirectory_PriorityOrder_PrefersScopedThenDefaultThenAppDataSwitcher() {
			// Given
			string expectedAppDataDir = Path.Combine(
				Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
				"Switcher"
			);

			// When
			string actualScoped = LogService.ResolveLogDirectory(@"C:\Scoped", @"C:\Default");
			string actualDefault = LogService.ResolveLogDirectory(null, @"C:\Default");
			string actualFallback = LogService.ResolveLogDirectory(null, null);

			// Then
			Assert.Equal(@"C:\Scoped", actualScoped);
			Assert.Equal(@"C:\Default", actualDefault);
			Assert.Equal(expectedAppDataDir, actualFallback);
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
		public async Task Write_ConcurrentCallsFromMultipleThreads_PersistsEveryUniqueEntry() {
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

			// Then: verify every single one of the 80 unique markers was written cleanly
			string[] actualLines = File.ReadAllLines(LogService.LogFilePath);
			var actualMarkers = actualLines
				.Select(line => line.Split("[INFO] ").Last())
				.ToHashSet();
			var expectedMarkers = Enumerable.Range(0, 8)
				.SelectMany(w => Enumerable.Range(0, 10).Select(i => $"worker-{w}-msg-{i}"))
				.ToHashSet();

			Assert.Equal(80, actualLines.Length);
			Assert.Equal(expectedMarkers, actualMarkers);
		}

		[Fact]
		public async Task Write_ConcurrentCallsWithFrequentRotation_DoesNotThrowAndMaintainsValidFiles() {
			// Given
			string scopedDir = _temp.RootPath;
			Task[] writers = Enumerable.Range(0, 8)
				.Select(workerId => Task.Run(() => {
					LogService.ScopedLogDirectory.Value = scopedDir;
					LogService.ScopedMaxLogBytes.Value = 80;
					for (int i = 0; i < 10; i++)
						LogService.Info($"rot-worker-{workerId}-msg-{i}-padding-text");
				}))
				.ToArray();

			// When
			Exception? actualException = await Record.ExceptionAsync(() => Task.WhenAll(writers));

			// Then: both files exist, are non-empty, and every line is intact (no interleaved/corrupt writes)
			Assert.Null(actualException);
			string currentPath = LogService.LogFilePath;
			string oldPath = _temp.GetPath("log.old.txt");
			Assert.True(File.Exists(currentPath));
			Assert.True(File.Exists(oldPath));

			string[] currentLines = File.ReadAllLines(currentPath);
			string[] oldLines = File.ReadAllLines(oldPath);
			Assert.NotEmpty(currentLines);
			Assert.NotEmpty(oldLines);

			const string linePattern = @"^\[\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3}\] \[INFO\] rot-worker-\d+-msg-\d+-padding-text$";
			Assert.All(currentLines, line => Assert.Matches(linePattern, line));
			Assert.All(oldLines, line => Assert.Matches(linePattern, line));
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
