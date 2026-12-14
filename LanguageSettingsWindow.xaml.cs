using Switcher.Models;
using Switcher.Services;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;

namespace Switcher {
	public partial class LanguageSettingsWindow : Window {
		private readonly AppConfig _config;
		private readonly LayoutConverterService _layoutConverter;

		public ObservableCollection<string> AvailableLayouts { get; } = [];
		public ObservableCollection<string> ActiveLayouts { get; } = [];

		public LanguageSettingsWindow(AppConfig config, LayoutConverterService layoutConverter) {
			InitializeComponent();
			_config = config;
			_layoutConverter = layoutConverter;

			AvailableListBox.ItemsSource = AvailableLayouts;
			ActiveListBox.ItemsSource = ActiveLayouts;
		}

		private void Window_Loaded(object sender, RoutedEventArgs e) {
			var knownLayouts = _layoutConverter.AvailableLayouts.ToHashSet(StringComparer.OrdinalIgnoreCase);

			if (_config.LayoutLoop != null) {
				foreach (var layout in _config.LayoutLoop) {
					if (knownLayouts.Contains(layout) && !ActiveLayouts.Contains(layout, StringComparer.OrdinalIgnoreCase))
						ActiveLayouts.Add(layout);
				}
			}

			foreach (var layout in _layoutConverter.AvailableLayouts) {
				if (!ActiveLayouts.Contains(layout, StringComparer.OrdinalIgnoreCase))
					AvailableLayouts.Add(layout);
			}
		}

		private void Add_Click(object sender, RoutedEventArgs e) => AddSelected();

		private void Remove_Click(object sender, RoutedEventArgs e) => RemoveSelected();

		private void AvailableListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e) => AddSelected();

		private void ActiveListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e) => RemoveSelected();

		private void AddSelected() {
			if (AvailableListBox.SelectedItem is string selected) {
				AvailableLayouts.Remove(selected);
				ActiveLayouts.Add(selected);
			}
		}

		private void RemoveSelected() {
			if (ActiveListBox.SelectedItem is string selected) {
				ActiveLayouts.Remove(selected);
				AvailableLayouts.Add(selected);
			}
		}

		private void MoveUp_Click(object sender, RoutedEventArgs e) {
			int index = ActiveListBox.SelectedIndex;
			if (index > 0) {
				string item = ActiveLayouts[index];
				ActiveLayouts.RemoveAt(index);
				ActiveLayouts.Insert(index - 1, item);
				ActiveListBox.SelectedIndex = index - 1;
			}
		}

		private void MoveDown_Click(object sender, RoutedEventArgs e) {
			int index = ActiveListBox.SelectedIndex;
			if (index >= 0 && index < ActiveLayouts.Count - 1) {
				string item = ActiveLayouts[index];
				ActiveLayouts.RemoveAt(index);
				ActiveLayouts.Insert(index + 1, item);
				ActiveListBox.SelectedIndex = index + 1;
			}
		}

		private void Cancel_Click(object sender, RoutedEventArgs e) {
			DialogResult = false;
		}

		private void Save_Click(object sender, RoutedEventArgs e) {
			if (ActiveLayouts.Count < 2) {
				MessageBox.Show(this, "Please add at least two languages to the loop.", "Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
				return;
			}

			_config.LayoutLoop = [.. ActiveLayouts];
			if (!ConfigService.Save(_config)) {
				MessageBox.Show(this, "Failed to save configuration. Check log for details.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
				return;
			}

			DialogResult = true;
		}
	}
}
