using Switcher.Models;
using Switcher.Services;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;

namespace Switcher {
	public partial class ExcludedAppsWindow : Window {
		private readonly AppConfig _config;

		public ObservableCollection<string> ExcludedProcesses { get; } = [];

		public ExcludedAppsWindow(AppConfig config) {
			InitializeComponent();
			_config = config;
			ExcludedListBox.ItemsSource = ExcludedProcesses;
		}

		private void Window_Loaded(object sender, RoutedEventArgs e) {
			if (_config.ExcludedProcesses != null) {
				foreach (string proc in _config.ExcludedProcesses)
					ExcludedProcesses.Add(proc);
			}
		}

		internal static bool TryAddProcess(IList<string> items, string rawInput) {
			string normalized = ConfigService.NormalizeProcessName(rawInput);
			if (string.IsNullOrWhiteSpace(normalized))
				return false;

			if (items.Any(existing => string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase)))
				return false;

			items.Add(normalized);
			return true;
		}

		internal static void ResetToDefaults(IList<string> items) {
			items.Clear();
			foreach (string proc in AppConfig.DefaultExcludedProcesses)
				items.Add(proc);
		}

		private void ProcessNameTextBox_KeyDown(object sender, KeyEventArgs e) {
			if (e.Key == Key.Enter) {
				AddCurrentInput();
				e.Handled = true;
			}
		}

		private void Add_Click(object sender, RoutedEventArgs e) {
			AddCurrentInput();
		}

		private void AddCurrentInput() {
			TryAddProcess(ExcludedProcesses, ProcessNameTextBox.Text);
			ProcessNameTextBox.Clear();
			ProcessNameTextBox.Focus();
		}

		private void Remove_Click(object sender, RoutedEventArgs e) {
			if (ExcludedListBox.SelectedItem is string selected)
				ExcludedProcesses.Remove(selected);
		}

		private void ResetDefaults_Click(object sender, RoutedEventArgs e) {
			ResetToDefaults(ExcludedProcesses);
		}

		private void Cancel_Click(object sender, RoutedEventArgs e) {
			DialogResult = false;
		}

		private void Save_Click(object sender, RoutedEventArgs e) {
			_config.ExcludedProcesses = [.. ExcludedProcesses];
			if (!ConfigService.Save(_config)) {
				MessageBox.Show(this, "Failed to save configuration. Check log for details.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
				return;
			}

			DialogResult = true;
		}
	}
}
