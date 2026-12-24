using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text;

namespace Switcher.Services {
	internal interface IStartupRegistry {
		string? GetValue(string name);
		bool SetValue(string name, string value);
		bool DeleteValue(string name);
	}

	internal interface IStartupTaskRunner {
		int RunSchtasks(string arguments);
	}

	public static class StartupService {
		private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
		private const string ValueName = "Switcher";
		private const string TaskName = "Switcher_ElevatedAutostart";

		private static readonly IStartupRegistry DefaultRegistry = new Win32StartupRegistry();
		private static readonly IStartupTaskRunner DefaultTaskRunner = new Win32TaskRunner();

		public static bool IsEnabled() => IsEnabled(DefaultRegistry);

		public static bool SetEnabled(bool enabled) => SetEnabled(enabled, DefaultRegistry, Environment.ProcessPath);

		public static bool IsElevatedEnabled() => IsElevatedEnabled(DefaultTaskRunner);

		public static bool SetElevatedEnabled(bool enabled) =>
			SetElevatedEnabled(enabled, DefaultTaskRunner, DefaultRegistry, Environment.ProcessPath);

		internal static bool IsEnabled(IStartupRegistry registry) {
			try {
				return !string.IsNullOrWhiteSpace(registry.GetValue(ValueName));
			} catch (Exception ex) {
				LogService.Error("Failed to read autostart registry key", ex);
				return false;
			}
		}

		internal static bool SetEnabled(bool enabled, IStartupRegistry registry, string? exePath) {
			try {
				if (enabled) {
					if (string.IsNullOrWhiteSpace(exePath))
						return false;

					if (!registry.SetValue(ValueName, $"\"{exePath}\""))
						return false;

					LogService.Info($"Autostart enabled: {exePath}");
				} else {
					if (!registry.DeleteValue(ValueName))
						return false;

					LogService.Info("Autostart disabled");
				}

				return true;
			} catch (Exception ex) {
				LogService.Error($"Failed to set autostart={enabled}", ex);
				return false;
			}
		}

		internal static bool IsElevatedEnabled(IStartupTaskRunner runner) {
			try {
				return runner.RunSchtasks($"/Query /TN \"{TaskName}\"") == 0;
			} catch (Exception ex) {
				LogService.Warn($"Failed to query elevated startup task: {ex.Message}");
				return false;
			}
		}

		internal static bool SetElevatedEnabled(
			bool enabled,
			IStartupTaskRunner runner,
			IStartupRegistry registry,
			string? exePath
		) {
			string? tempXml = null;
			try {
				if (enabled) {
					if (string.IsNullOrWhiteSpace(exePath))
						return false;

					tempXml = Path.Combine(Path.GetTempPath(), $"switcher-task-{Guid.NewGuid():N}.xml");
					File.WriteAllText(tempXml, BuildElevatedTaskXml(exePath), Encoding.Unicode);

					int exitCode = runner.RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{tempXml}\" /F");
					if (exitCode != 0)
						return false;

					// Remove standard Run key so Windows does not launch a second non-elevated instance.
					registry.DeleteValue(ValueName);
					LogService.Info($"Elevated autostart enabled via Task Scheduler: {exePath}");
					return true;
				} else {
					int exitCode = runner.RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
					if (exitCode != 0 && IsElevatedEnabled(runner))
						return false;

					LogService.Info("Elevated autostart disabled");
					return true;
				}
			} catch (Exception ex) {
				LogService.Error($"Failed to set elevated autostart={enabled}", ex);
				return false;
			} finally {
				if (tempXml != null) {
					try {
						if (File.Exists(tempXml))
							File.Delete(tempXml);
					} catch (Exception) {
					}
				}
			}
		}

		internal static string BuildElevatedTaskXml(string exePath) {
			string escapedExe = SecurityElement.Escape(exePath) ?? exePath;
			string workDir = Path.GetDirectoryName(exePath) ?? "";
			string escapedWorkDir = SecurityElement.Escape(workDir) ?? workDir;

			return $"""
				<?xml version="1.0" encoding="UTF-16"?>
				<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
				  <Triggers>
				    <LogonTrigger>
				      <Enabled>true</Enabled>
				    </LogonTrigger>
				  </Triggers>
				  <Principals>
				    <Principal id="Author">
				      <LogonType>InteractiveToken</LogonType>
				      <RunLevel>HighestAvailable</RunLevel>
				    </Principal>
				  </Principals>
				  <Settings>
				    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
				    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
				    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
				    <AllowHardTerminate>true</AllowHardTerminate>
				    <StartWhenAvailable>true</StartWhenAvailable>
				    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
				    <Enabled>true</Enabled>
				  </Settings>
				  <Actions Context="Author">
				    <Exec>
				      <Command>{escapedExe}</Command>
				      <WorkingDirectory>{escapedWorkDir}</WorkingDirectory>
				    </Exec>
				  </Actions>
				</Task>
				""";
		}

		private sealed class Win32StartupRegistry : IStartupRegistry {
			public string? GetValue(string name) {
				using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
				return key?.GetValue(name) as string;
			}

			public bool SetValue(string name, string value) {
				using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
					?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
				if (key == null)
					return false;

				key.SetValue(name, value);
				return true;
			}

			public bool DeleteValue(string name) {
				using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
					?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
				if (key == null)
					return false;

				key.DeleteValue(name, throwOnMissingValue: false);
				return true;
			}
		}

		private sealed class Win32TaskRunner : IStartupTaskRunner {
			public int RunSchtasks(string arguments) {
				var psi = new ProcessStartInfo("schtasks.exe", arguments) {
					CreateNoWindow = true,
					UseShellExecute = false,
					RedirectStandardOutput = true,
					RedirectStandardError = true
				};
				using var proc = Process.Start(psi);
				if (proc == null)
					return -1;

				proc.WaitForExit(10000);
				return proc.HasExited ? proc.ExitCode : -1;
			}
		}
	}
}
