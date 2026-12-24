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
			var (active, available) = PartitionLayouts(_config.LayoutLoop, _layoutConverter.AvailableLayouts);
			foreach (var layout in active)
				ActiveLayouts.Add(layout);
			foreach (var layout in available)
				AvailableLayouts.Add(layout);
		}

		internal static (List<string> Active, List<string> Available) PartitionLayouts(
			IEnumerable<string>? configuredLoop,
			IEnumerable<string> availableLayouts
		) {
			var availableList = availableLayouts.ToList();
			var canonicalByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			foreach (var layout in availableList)
				canonicalByName.TryAdd(layout, layout);

			var active = new List<string>();
			if (configuredLoop != null) {
				foreach (var layout in configuredLoop) {
					if (canonicalByName.TryGetValue(layout, out string? canonical) &&
						!active.Contains(canonical, StringComparer.OrdinalIgnoreCase)) {
						active.Add(canonical);
					}
				}
			}

			var available = new List<string>();
			foreach (var layout in availableList) {
				if (!active.Contains(layout, StringComparer.OrdinalIgnoreCase))
					available.Add(layout);
			}

			return (active, available);
		}

		internal static int MoveItemUp(IList<string> items, int index) {
			if (index <= 0 || index >= items.Count)
				return index;

			string item = items[index];
			items.RemoveAt(index);
			items.Insert(index - 1, item);
			return index - 1;
		}

		internal static int MoveItemDown(IList<string> items, int index) {
			if (index < 0 || index >= items.Count - 1)
				return index;

			string item = items[index];
			items.RemoveAt(index);
			items.Insert(index + 1, item);
			return index + 1;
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
			int newIndex = MoveItemUp(ActiveLayouts, ActiveListBox.SelectedIndex);
			if (newIndex != ActiveListBox.SelectedIndex)
				ActiveListBox.SelectedIndex = newIndex;
		}

		private void MoveDown_Click(object sender, RoutedEventArgs e) {
			int newIndex = MoveItemDown(ActiveLayouts, ActiveListBox.SelectedIndex);
			if (newIndex != ActiveListBox.SelectedIndex)
				ActiveListBox.SelectedIndex = newIndex;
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
