using Switcher.Services;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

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

			DispatcherUnhandledException += OnDispatcherUnhandledException;
			AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
			TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

			bool waitRestart = e.Args.Any(a => string.Equals(a, "--wait-restart", StringComparison.OrdinalIgnoreCase));
			_instanceMutex = new Mutex(true, MutexName, out bool isNewInstance);
			if (!isNewInstance && waitRestart) {
				try {
					isNewInstance = _instanceMutex.WaitOne(TimeSpan.FromSeconds(4));
				} catch (AbandonedMutexException) {
					isNewInstance = true;
				}
			}

			if (!isNewInstance) {
				try {
					using var evt = EventWaitHandle.OpenExisting(ActivateEventName);
					evt.Set();
				} catch (Exception ex) {
					LogService.Warn($"Failed to signal existing instance: {ex.Message}");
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

			LogService.Info("Switcher starting");
			base.OnStartup(e);

			var mainWindow = new MainWindow();
			MainWindow = mainWindow;
			mainWindow.InitializeStartup();
		}

		private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e) {
			LogService.Error("Unhandled UI exception", e.Exception);
			e.Handled = true;
		}

		private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e) {
			LogService.Error($"Unhandled AppDomain exception (IsTerminating={e.IsTerminating})", e.ExceptionObject as Exception);
		}

		private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e) {
			LogService.Error("Unobserved task exception", e.Exception);
			e.SetObserved();
		}

		internal bool RestartAsAdministrator() {
			string? exePath = Environment.ProcessPath;
			if (string.IsNullOrWhiteSpace(exePath))
				return false;

			try {
				Process.Start(new ProcessStartInfo(exePath, "--wait-restart") {
					UseShellExecute = true,
					Verb = "runas"
				});
			} catch (Exception ex) {
				LogService.Warn($"Elevated restart canceled or failed: {ex.Message}");
				return false;
			}

			if (MainWindow is MainWindow main)
				main.PrepareForExit();

			Shutdown();
			return true;
		}

		protected override void OnExit(ExitEventArgs e) {
			LogService.Info("Switcher exiting");
			DispatcherUnhandledException -= OnDispatcherUnhandledException;
			AppDomain.CurrentDomain.UnhandledException -= OnDomainUnhandledException;
			TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;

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
