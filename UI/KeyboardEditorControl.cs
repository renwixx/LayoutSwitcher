using Switcher.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using static Switcher.UI.Loc;
using static Switcher.UI.UiControls;

namespace Switcher.UI {
	internal static class KeyboardEditorControl {
		private readonly record struct KeySpec(
			double WidthUnits,
			uint ScanCode = 0,
			char BaseUnshifted = '\0',
			char BaseShifted = '\0',
			string? FixedLabel = null
		) {
			public bool IsEditable => ScanCode != 0 && BaseUnshifted != ' ';
		}

		private static readonly KeySpec[][] Rows = [
			[
				new(1.0, 0x29, '`', '~'), new(1.0, 0x02, '1', '!'), new(1.0, 0x03, '2', '@'),
				new(1.0, 0x04, '3', '#'), new(1.0, 0x05, '4', '$'), new(1.0, 0x06, '5', '%'),
				new(1.0, 0x07, '6', '^'), new(1.0, 0x08, '7', '&'), new(1.0, 0x09, '8', '*'),
				new(1.0, 0x0A, '9', '('), new(1.0, 0x0B, '0', ')'), new(1.0, 0x0C, '-', '_'),
				new(1.0, 0x0D, '=', '+'), new(2.0, FixedLabel: "Bksp")
			],
			[
				new(1.5, FixedLabel: "Tab"),
				new(1.0, 0x10, 'q', 'Q'), new(1.0, 0x11, 'w', 'W'), new(1.0, 0x12, 'e', 'E'),
				new(1.0, 0x13, 'r', 'R'), new(1.0, 0x14, 't', 'T'), new(1.0, 0x15, 'y', 'Y'),
				new(1.0, 0x16, 'u', 'U'), new(1.0, 0x17, 'i', 'I'), new(1.0, 0x18, 'o', 'O'),
				new(1.0, 0x19, 'p', 'P'), new(1.0, 0x1A, '[', '{'), new(1.0, 0x1B, ']', '}'),
				new(1.5, 0x2B, '\\', '|')
			],
			[
				new(1.75, FixedLabel: "Caps"),
				new(1.0, 0x1E, 'a', 'A'), new(1.0, 0x1F, 's', 'S'), new(1.0, 0x20, 'd', 'D'),
				new(1.0, 0x21, 'f', 'F'), new(1.0, 0x22, 'g', 'G'), new(1.0, 0x23, 'h', 'H'),
				new(1.0, 0x24, 'j', 'J'), new(1.0, 0x25, 'k', 'K'), new(1.0, 0x26, 'l', 'L'),
				new(1.0, 0x27, ';', ':'), new(1.0, 0x28, '\'', '"'),
				new(2.25, FixedLabel: "Enter")
			],
			[
				new(1.25, FixedLabel: "Shift"),
				new(1.0, 0x56, '\uE056', '\uE156'),
				new(1.0, 0x2C, 'z', 'Z'), new(1.0, 0x2D, 'x', 'X'), new(1.0, 0x2E, 'c', 'C'),
				new(1.0, 0x2F, 'v', 'V'), new(1.0, 0x30, 'b', 'B'), new(1.0, 0x31, 'n', 'N'),
				new(1.0, 0x32, 'm', 'M'), new(1.0, 0x33, ',', '<'), new(1.0, 0x34, '.', '>'),
				new(1.0, 0x35, '/', '?'),
				new(2.75, FixedLabel: "Shift")
			],
			[
				new(1.25, FixedLabel: "Ctrl"), new(1.25, FixedLabel: "Win"), new(1.25, FixedLabel: "Alt"),
				new(6.25, 0x39, ' ', ' ', "Space"),
				new(1.25, FixedLabel: "AltGr"), new(1.25, FixedLabel: "Fn"), new(1.25, FixedLabel: "Menu"), new(1.25, FixedLabel: "Ctrl")
			]
		];

		public static FrameworkElement Build(
			Dictionary<char, char> baseToLayout,
			Dictionary<char, char> keyOverrides,
			bool showShiftLayer,
			uint? selectedScanCode,
			Action<uint> onSelectKey,
			Action<char, char, char?, char?> onSaveKey,
			Action<char, char> onResetKey
		) {
			const double unitPx = 42;
			const double keyGap = 4;
			const double keyHeight = 42;

			var board = new StackPanel();
			KeySpec? selectedSpec = null;

			foreach (var row in Rows) {
				var rowPanel = new StackPanel {
					Orientation = Orientation.Horizontal,
					Margin = new Thickness(0, 0, 0, keyGap)
				};

				for (int i = 0; i < row.Length; i++) {
					var spec = row[i];
					double width = spec.WidthUnits * unitPx + (spec.WidthUnits - 1.0) * keyGap;
					bool isSelected = spec.IsEditable && selectedScanCode == spec.ScanCode;
					if (isSelected)
						selectedSpec = spec;

					bool hasOverride = spec.IsEditable &&
						(keyOverrides.ContainsKey(spec.BaseUnshifted) || keyOverrides.ContainsKey(spec.BaseShifted));

					var keycap = BuildKeycap(
						spec,
						width,
						keyHeight,
						baseToLayout,
						showShiftLayer,
						isSelected,
						hasOverride,
						i < row.Length - 1 ? keyGap : 0,
						() => onSelectKey(spec.ScanCode)
					);
					rowPanel.Children.Add(keycap);
				}

				board.Children.Add(rowPanel);
			}

			var boardBox = new Border {
				Background = Theme.Page,
				BorderBrush = Theme.CardBorder,
				BorderThickness = new Thickness(1),
				CornerRadius = new CornerRadius(10),
				Padding = new Thickness(12, 12, 12, 8),
				Child = new Viewbox {
					Child = board,
					Stretch = Stretch.Uniform,
					StretchDirection = StretchDirection.DownOnly
				}
			};

			var wrapper = new StackPanel();
			wrapper.Children.Add(boardBox);

			if (selectedSpec is { } active) {
				wrapper.Children.Add(BuildKeyEditorBar(active, baseToLayout, keyOverrides, onSaveKey, onResetKey));
			} else {
				var hint = Text(
					T("Click any character key on the keyboard above to edit its mapping (before → after).", "Нажмите на любую символьную клавишу на клавиатуре выше, чтобы изменить сопоставление (до → после)."),
					12,
					brush: Theme.Muted
				);
				hint.Margin = new Thickness(4, 10, 4, 0);
				wrapper.Children.Add(hint);
			}

			return wrapper;
		}

		private static Border BuildKeycap(
			KeySpec spec,
			double width,
			double height,
			Dictionary<char, char> baseToLayout,
			bool showShiftLayer,
			bool isSelected,
			bool hasOverride,
			double rightMargin,
			Action onClick
		) {
			var border = new Border {
				Width = width,
				Height = height,
				CornerRadius = new CornerRadius(6),
				BorderThickness = new Thickness(isSelected ? 1.5 : 1),
				BorderBrush = isSelected ? Theme.Accent : Theme.KeycapBorder,
				Background = isSelected ? Theme.AccentSoft : (spec.IsEditable ? Theme.Keycap : Theme.Card),
				Margin = new Thickness(0, 0, rightMargin, 0),
				Cursor = spec.IsEditable ? Cursors.Hand : Cursors.Arrow,
				Opacity = spec.IsEditable ? 1.0 : 0.65
			};

			if (!spec.IsEditable) {
				border.Child = new TextBlock {
					Text = spec.FixedLabel ?? "",
					FontFamily = Theme.UiFont,
					FontSize = 10.5,
					Foreground = Theme.Muted,
					HorizontalAlignment = HorizontalAlignment.Center,
					VerticalAlignment = VerticalAlignment.Center
				};
				return border;
			}

			char baseChar = showShiftLayer ? spec.BaseShifted : spec.BaseUnshifted;
			string baseLabel = FormatBaseLabel(baseChar);
			string mappedLabel = baseToLayout.TryGetValue(baseChar, out char mapped) ? mapped.ToString() : "—";

			var grid = new Grid { Margin = new Thickness(4, 2, 4, 2) };
			grid.Children.Add(new TextBlock {
				Text = baseLabel,
				FontFamily = Theme.MonoFont,
				FontSize = 9.5,
				Foreground = Theme.Muted,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top
			});

			grid.Children.Add(new TextBlock {
				Text = mappedLabel,
				FontFamily = Theme.DisplayFont,
				FontSize = 14,
				FontWeight = FontWeights.SemiBold,
				Foreground = isSelected ? Theme.Accent : Theme.Text,
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Bottom,
				Margin = new Thickness(0, 0, 0, 2)
			});

			if (hasOverride) {
				grid.Children.Add(new Ellipse {
					Width = 5,
					Height = 5,
					Fill = Theme.Accent,
					HorizontalAlignment = HorizontalAlignment.Right,
					VerticalAlignment = VerticalAlignment.Top,
					Margin = new Thickness(0, 2, 1, 0)
				});
			}

			border.Child = grid;
			if (!isSelected) {
				border.MouseEnter += (_, _) => border.Background = Theme.Hover;
				border.MouseLeave += (_, _) => border.Background = Theme.Keycap;
			}
			border.MouseLeftButtonUp += (_, e) => {
				e.Handled = true;
				onClick();
			};
			return border;
		}

		private static Border BuildKeyEditorBar(
			KeySpec spec,
			Dictionary<char, char> baseToLayout,
			Dictionary<char, char> keyOverrides,
			Action<char, char, char?, char?> onSaveKey,
			Action<char, char> onResetKey
		) {
			string currentNormal = baseToLayout.TryGetValue(spec.BaseUnshifted, out char n) ? n.ToString() : "";
			string currentShift = baseToLayout.TryGetValue(spec.BaseShifted, out char s) ? s.ToString() : "";
			bool hasOverride = keyOverrides.ContainsKey(spec.BaseUnshifted) || keyOverrides.ContainsKey(spec.BaseShifted);

			var normalBox = TextField(currentNormal, maxLength: 1);
			normalBox.Width = 44;
			normalBox.Height = 30;
			normalBox.TextAlignment = TextAlignment.Center;
			normalBox.FontFamily = Theme.MonoFont;
			normalBox.FontSize = 14;

			var shiftBox = TextField(currentShift, maxLength: 1);
			shiftBox.Width = 44;
			shiftBox.Height = 30;
			shiftBox.TextAlignment = TextAlignment.Center;
			shiftBox.FontFamily = Theme.MonoFont;
			shiftBox.FontSize = 14;

			void Apply() {
				char? nextNormal = normalBox.Text.Length == 1 ? normalBox.Text[0] : null;
				char? nextShift = shiftBox.Text.Length == 1 ? shiftBox.Text[0] : null;
				onSaveKey(spec.BaseUnshifted, spec.BaseShifted, nextNormal, nextShift);
			}

			normalBox.KeyDown += (_, e) => {
				if (e.Key == Key.Enter) {
					e.Handled = true;
					Apply();
				}
			};
			shiftBox.KeyDown += (_, e) => {
				if (e.Key == Key.Enter) {
					e.Handled = true;
					Apply();
				}
			};

			var row = new DockPanel { LastChildFill = false };

			var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
			var keyTitle = Text(
				$"{T("Key", "Клавиша")}  {FormatBaseLabel(spec.BaseUnshifted)} / {FormatBaseLabel(spec.BaseShifted)}",
				13,
				FontWeights.SemiBold,
				wrap: false
			);
			keyTitle.FontFamily = Theme.MonoFont;
			keyTitle.VerticalAlignment = VerticalAlignment.Center;
			left.Children.Add(keyTitle);

			var normalLabel = Text(T("Normal →", "Обычный →"), 12, brush: Theme.Secondary, wrap: false);
			normalLabel.VerticalAlignment = VerticalAlignment.Center;
			normalLabel.Margin = new Thickness(18, 0, 6, 0);
			left.Children.Add(normalLabel);
			left.Children.Add(normalBox);

			var shiftLabel = Text("Shift →", 12, brush: Theme.Secondary, wrap: false);
			shiftLabel.VerticalAlignment = VerticalAlignment.Center;
			shiftLabel.Margin = new Thickness(14, 0, 6, 0);
			left.Children.Add(shiftLabel);
			left.Children.Add(shiftBox);

			row.Children.Add(left);

			var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
			if (hasOverride) {
				var resetBtn = UiControls.Button(T("Reset key", "Сбросить"), () => onResetKey(spec.BaseUnshifted, spec.BaseShifted), compact: true);
				resetBtn.Margin = new Thickness(0, 0, 8, 0);
				right.Children.Add(resetBtn);
			}
			right.Children.Add(UiControls.Button(T("Apply", "Применить"), Apply, primary: true, compact: true));
			DockPanel.SetDock(right, Dock.Right);
			row.Children.Add(right);

			return new Border {
				Background = Theme.Card,
				BorderBrush = Theme.Accent,
				BorderThickness = new Thickness(1),
				CornerRadius = new CornerRadius(10),
				Padding = new Thickness(14, 10, 14, 10),
				Margin = new Thickness(0, 10, 0, 0),
				Child = row
			};
		}

		private static string FormatBaseLabel(char c) => c switch {
			'\uE056' => "ISO",
			'\uE156' => "ISO⇧",
			_ => c.ToString()
		};
	}
}
