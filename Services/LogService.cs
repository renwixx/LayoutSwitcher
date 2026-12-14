using System.IO;

namespace Switcher.Services {
	public static class LogService {
		private const long MaxLogBytes = 1024 * 1024;
		private static readonly Lock WriteLock = new();

		public static string LogDirectory => Path.Combine(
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
				lock (WriteLock) {
					Directory.CreateDirectory(LogDirectory);

					if (File.Exists(LogFilePath)) {
						var info = new FileInfo(LogFilePath);
						if (info.Length >= MaxLogBytes) {
							string oldPath = Path.Combine(LogDirectory, "log.old.txt");
							File.Move(LogFilePath, oldPath, overwrite: true);
						}
					}

					string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}{Environment.NewLine}";
					File.AppendAllText(LogFilePath, line);
				}
			} catch (Exception) {
			}
		}
	}
}
