using System.IO;

namespace Switcher.Services {
	public static class LogService {
		private const long DefaultMaxLogBytes = 1024 * 1024;
		private static readonly Lock WriteLock = new();

		internal static string? DefaultLogDirectoryOverride { get; set; }
		internal static AsyncLocal<string?> ScopedLogDirectory { get; } = new();
		internal static AsyncLocal<long?> ScopedMaxLogBytes { get; } = new();

		public static string LogDirectory =>
			ResolveLogDirectory(ScopedLogDirectory.Value, DefaultLogDirectoryOverride);

		internal static string ResolveLogDirectory(string? scopedOverride, string? defaultOverride) =>
			scopedOverride
			?? defaultOverride
			?? Path.Combine(
				Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
				"Switcher"
			);

		public static string LogFilePath => Path.Combine(LogDirectory, "log.txt");

		public static void Info(string message) => Write("INFO", message);

		public static void Warn(string message) => Write("WARN", message);

		public static void Error(string message, Exception? ex = null) {
			string full = ex == null ? message : $"{message}: {ex}";
			Write("ERROR", full);
		}

		private static void Write(string level, string message) {
			try {
				string logDir = LogDirectory;
				string logPath = Path.Combine(logDir, "log.txt");
				long maxBytes = ScopedMaxLogBytes.Value ?? DefaultMaxLogBytes;

				lock (WriteLock) {
					Directory.CreateDirectory(logDir);

					if (File.Exists(logPath)) {
						var info = new FileInfo(logPath);
						if (info.Length >= maxBytes) {
							string oldPath = Path.Combine(logDir, "log.old.txt");
							File.Move(logPath, oldPath, overwrite: true);
						}
					}

					string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}{Environment.NewLine}";
					File.AppendAllText(logPath, line);
				}
			} catch (Exception) {
			}
		}
	}
}
