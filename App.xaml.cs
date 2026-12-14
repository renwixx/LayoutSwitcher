using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Switcher {
	public partial class App : Application {
		private const string MutexName = @"Local\Switcher_SingleInstance_Mutex";
		private const string ActivateEventName = @"Local\Switcher_ActivateWindow_Event";

		private Mutex? _instanceMutex;
		private EventWaitHandle? _activateEvent;
		private RegisteredWaitHandle? _registeredWait;

		protected override void OnStartup(StartupEventArgs e) {
			// Force CPU software rendering before any WPF visuals or windows are created so wpfgfx
			// never initializes a Direct3D9 device or triggers a GPU driver TDR after sleep/resume.
			RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

			_instanceMutex = new Mutex(true, MutexName, out bool isNewInstance);
			if (!isNewInstance) {
				try {
					using var evt = EventWaitHandle.OpenExisting(ActivateEventName);
					evt.Set();
				} catch (Exception) {
				}
				Shutdown();
				return;
			}

			_activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
			_registeredWait = ThreadPool.RegisterWaitForSingleObject(
				_activateEvent,
				(_, _) => Dispatcher.InvokeAsync(() => (MainWindow as MainWindow)?.ShowAndActivate()),
				null,
				Timeout.Infinite,
				false
			);

			base.OnStartup(e);

			var mainWindow = new MainWindow();
			MainWindow = mainWindow;
			mainWindow.InitializeStartup();
		}

		protected override void OnExit(ExitEventArgs e) {
			_registeredWait?.Unregister(null);
			_activateEvent?.Dispose();
			if (_instanceMutex != null) {
				try {
					_instanceMutex.ReleaseMutex();
				} catch (Exception) {
				}
				_instanceMutex.Dispose();
			}
			base.OnExit(e);
		}
	}
}
