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
			string normalized = ConfigService.NormalizeProcessName(ProcessNameTextBox.Text);
			if (string.IsNullOrWhiteSpace(normalized))
				return;

			if (!ExcludedProcesses.Contains(normalized, StringComparer.OrdinalIgnoreCase))
				ExcludedProcesses.Add(normalized);

			ProcessNameTextBox.Clear();
			ProcessNameTextBox.Focus();
		}

		private void Remove_Click(object sender, RoutedEventArgs e) {
			if (ExcludedListBox.SelectedItem is string selected)
				ExcludedProcesses.Remove(selected);
		}

		private void ResetDefaults_Click(object sender, RoutedEventArgs e) {
			ExcludedProcesses.Clear();
			foreach (string proc in AppConfig.DefaultExcludedProcesses)
				ExcludedProcesses.Add(proc);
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
