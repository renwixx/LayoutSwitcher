using System.IO;

namespace Switcher.Tests.TestSupport {
	internal sealed class TempDirectoryScope : IDisposable {
		public string RootPath { get; }

		public TempDirectoryScope() {
			RootPath = Path.Combine(Path.GetTempPath(), $"switcher_test_{Guid.NewGuid():N}");
			Directory.CreateDirectory(RootPath);
		}

		public string GetPath(string fileName) => Path.Combine(RootPath, fileName);

		public string WriteFile(string fileName, string content) {
			string path = GetPath(fileName);
			string? dir = Path.GetDirectoryName(path);
			if (!string.IsNullOrEmpty(dir))
				Directory.CreateDirectory(dir);

			File.WriteAllText(path, content);
			return path;
		}

		public void Dispose() {
			if (Directory.Exists(RootPath))
				Directory.Delete(RootPath, recursive: true);
		}
	}
}
