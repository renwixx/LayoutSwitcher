using Switcher.Services;

namespace Switcher.Tests.TestSupport {
	internal sealed class FakeStartupRegistry : IStartupRegistry {
		private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

		public Exception? GetException { get; set; }
		public Exception? SetException { get; set; }
		public Exception? DeleteException { get; set; }
		public bool SetReturnsFalse { get; set; }
		public bool DeleteReturnsFalse { get; set; }

		public IReadOnlyDictionary<string, string> Values => _values;

		public void Seed(string name, string value) => _values[name] = value;

		public string? GetValue(string name) {
			if (GetException != null)
				throw GetException;
			return _values.TryGetValue(name, out string? value) ? value : null;
		}

		public bool SetValue(string name, string value) {
			if (SetException != null)
				throw SetException;
			if (SetReturnsFalse)
				return false;
			_values[name] = value;
			return true;
		}

		public bool DeleteValue(string name) {
			if (DeleteException != null)
				throw DeleteException;
			if (DeleteReturnsFalse)
				return false;
			_values.Remove(name);
			return true;
		}
	}
}
