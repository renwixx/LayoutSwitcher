using Switcher.Services;

namespace Switcher.Tests.TestSupport {
	internal sealed class FakeKeyboardPlatform : IKeyboardPlatform {
		public HashSet<int> PhysicallyDownKeys { get; } = [];
		public int MenuMaskSendCount { get; private set; }
		public Func<TimeSpan, CancellationToken, Task>? DelayHandler { get; set; }

		public bool IsKeyPhysicallyDown(int vk) => PhysicallyDownKeys.Contains(vk);

		public void SendMenuMaskKey() => MenuMaskSendCount++;

		public Task DelayAsync(TimeSpan delay, CancellationToken token) {
			if (DelayHandler != null)
				return DelayHandler(delay, token);

			token.ThrowIfCancellationRequested();
			return Task.CompletedTask;
		}
	}
}
