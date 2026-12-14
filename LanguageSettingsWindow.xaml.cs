using Switcher.Models;
using Switcher.Services;
using System.Collections.ObjectModel;
using System.Windows;

namespace Switcher {
	public partial class LanguageSettingsWindow : Window {
		private readonly AppConfig _config;
		private readonly LayoutConverterService _layoutConverter;

		public ObservableCollection<string> AvailableLayouts { get; set; } = [];
		public ObservableCollection<string> ActiveLayouts { get; set; } = [];

		public LanguageSettingsWindow(AppConfig config, LayoutConverterService layoutConverter) {
			InitializeComponent();
			_config = config;
			_layoutConverter = layoutConverter;

			AvailableListBox.ItemsSource = AvailableLayouts;
			ActiveListBox.ItemsSource = ActiveLayouts;
		}

		private void Window_Loaded(object sender, RoutedEventArgs e) {
			// _config is the shared reference from MainWindow; ActiveLayouts is the
			// working copy — mutations here don't touch _config until Save is confirmed.
			if (_config.LayoutLoop != null)
				foreach (var layout in _config.LayoutLoop)
					ActiveLayouts.Add(layout);

			foreach (var layout in _layoutConverter.AvailableLayouts)
				if (!ActiveLayouts.Contains(layout, StringComparer.OrdinalIgnoreCase))
					AvailableLayouts.Add(layout);
		}

		private void Add_Click(object sender, RoutedEventArgs e) {
			if (AvailableListBox.SelectedItem is string selected) {
				AvailableLayouts.Remove(selected);
				ActiveLayouts.Add(selected);
			}
		}

		private void Remove_Click(object sender, RoutedEventArgs e) {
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
			Close();
		}

		private void Save_Click(object sender, RoutedEventArgs e) {
			if (ActiveLayouts.Count < 2) {
				MessageBox.Show(this, "Please add at least two languages to the loop.", "Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
				return;
			}

			// Apply working copy to the config only on confirmed Save.
			_config.LayoutLoop = [.. ActiveLayouts];
			ConfigService.Save(_config);

			DialogResult = true;
			Close();
		}
	}
}
