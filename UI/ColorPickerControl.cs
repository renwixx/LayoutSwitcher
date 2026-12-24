using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using static Switcher.UI.Loc;
using static Switcher.UI.UiControls;

namespace Switcher.UI {
	internal static class ColorPickerControl {
		public static UIElement BuildModalOverlay(
			string title,
			Color initialColor,
			bool hasCustomValue,
			Func<FrameworkElement> buildMiniPreview,
			Action<string?> onChanged,
			Action onClose
		) {
			const int svWidth = 228;
			const int svHeight = 152;
			const int hueWidth = 228;
			const int hueHeight = 14;

			RgbToHsv(initialColor, out double hue, out double sat, out double val);

			var previewHost = new ContentControl {
				Width = 156,
				Height = 176,
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center,
				Content = buildMiniPreview()
			};

			var svBitmap = new WriteableBitmap(svWidth, svHeight, 96, 96, PixelFormats.Bgra32, null);
			var svImage = new Image { Source = svBitmap, Width = svWidth, Height = svHeight };
			var svThumb = new Ellipse {
				Width = 12,
				Height = 12,
				Stroke = Brushes.White,
				StrokeThickness = 2,
				IsHitTestVisible = false
			};
			var svCanvas = new Canvas { Width = svWidth, Height = svHeight, ClipToBounds = true, Cursor = Cursors.Cross };
			svCanvas.Children.Add(svImage);
			svCanvas.Children.Add(svThumb);

			var hueBitmap = BuildHueStrip(hueWidth, hueHeight);
			var hueThumb = new Border {
				Width = 6,
				Height = hueHeight + 2,
				CornerRadius = new CornerRadius(3),
				Background = Brushes.White,
				BorderBrush = Brushes.Black,
				BorderThickness = new Thickness(1),
				IsHitTestVisible = false
			};
			var hueCanvas = new Canvas {
				Width = hueWidth,
				Height = hueHeight,
				Cursor = Cursors.Hand,
				Margin = new Thickness(0, 10, 0, 0)
			};
			hueCanvas.Children.Add(new Image { Source = hueBitmap, Width = hueWidth, Height = hueHeight });
			hueCanvas.Children.Add(hueThumb);

			var hexBox = TextField(Theme.ToHex(initialColor), maxLength: 7);
			hexBox.Width = 94;
			hexBox.Height = 30;
			hexBox.FontFamily = Theme.MonoFont;
			hexBox.FontSize = 12.5;

			var swatch = new Border {
				Width = 30,
				Height = 30,
				CornerRadius = new CornerRadius(6),
				BorderBrush = Theme.CardBorder,
				BorderThickness = new Thickness(1),
				Background = new SolidColorBrush(initialColor),
				Margin = new Thickness(0, 0, 8, 0)
			};

			bool updatingBox = false;

			void RenderSv() {
				byte[] pixels = new byte[svWidth * svHeight * 4];
				for (int y = 0; y < svHeight; y++) {
					double v = 1.0 - y / (double)(svHeight - 1);
					for (int x = 0; x < svWidth; x++) {
						double s = x / (double)(svWidth - 1);
						Color c = HsvToRgb(hue, s, v);
						int idx = (y * svWidth + x) * 4;
						pixels[idx] = c.B;
						pixels[idx + 1] = c.G;
						pixels[idx + 2] = c.R;
						pixels[idx + 3] = 255;
					}
				}
				svBitmap.WritePixels(new Int32Rect(0, 0, svWidth, svHeight), pixels, svWidth * 4, 0);
			}

			void SyncVisuals(bool emit) {
				Color c = HsvToRgb(hue, sat, val);
				Canvas.SetLeft(svThumb, sat * (svWidth - 1) - 6);
				Canvas.SetTop(svThumb, (1.0 - val) * (svHeight - 1) - 6);
				Canvas.SetLeft(hueThumb, (hue / 360.0) * (hueWidth - 1) - 3);
				Canvas.SetTop(hueThumb, -1);

				swatch.Background = new SolidColorBrush(c);
				updatingBox = true;
				hexBox.Text = Theme.ToHex(c);
				updatingBox = false;

				if (emit) {
					onChanged(Theme.ToHex(c));
					previewHost.Content = buildMiniPreview();
				}
			}

			void PickSv(Point p) {
				sat = Math.Clamp(p.X / (svWidth - 1), 0, 1);
				val = 1.0 - Math.Clamp(p.Y / (svHeight - 1), 0, 1);
				SyncVisuals(emit: true);
			}

			void PickHue(Point p) {
				hue = Math.Clamp(p.X / (hueWidth - 1), 0, 1) * 359.9;
				RenderSv();
				SyncVisuals(emit: true);
			}

			svCanvas.MouseLeftButtonDown += (_, e) => {
				e.Handled = true;
				svCanvas.CaptureMouse();
				PickSv(e.GetPosition(svCanvas));
			};
			svCanvas.MouseMove += (_, e) => {
				if (svCanvas.IsMouseCaptured)
					PickSv(e.GetPosition(svCanvas));
			};
			svCanvas.MouseLeftButtonUp += (_, e) => {
				if (!svCanvas.IsMouseCaptured)
					return;
				e.Handled = true;
				svCanvas.ReleaseMouseCapture();
			};

			hueCanvas.MouseLeftButtonDown += (_, e) => {
				e.Handled = true;
				hueCanvas.CaptureMouse();
				PickHue(e.GetPosition(hueCanvas));
			};
			hueCanvas.MouseMove += (_, e) => {
				if (hueCanvas.IsMouseCaptured)
					PickHue(e.GetPosition(hueCanvas));
			};
			hueCanvas.MouseLeftButtonUp += (_, e) => {
				if (!hueCanvas.IsMouseCaptured)
					return;
				e.Handled = true;
				hueCanvas.ReleaseMouseCapture();
			};

			hexBox.TextChanged += (_, _) => {
				if (updatingBox)
					return;
				if (Theme.TryParseHex(hexBox.Text, out Color parsed)) {
					RgbToHsv(parsed, out hue, out sat, out val);
					RenderSv();
					swatch.Background = new SolidColorBrush(parsed);
					Canvas.SetLeft(svThumb, sat * (svWidth - 1) - 6);
					Canvas.SetTop(svThumb, (1.0 - val) * (svHeight - 1) - 6);
					Canvas.SetLeft(hueThumb, (hue / 360.0) * (hueWidth - 1) - 3);
					onChanged(Theme.ToHex(parsed));
					previewHost.Content = buildMiniPreview();
				}
			};
			hexBox.KeyDown += (_, e) => {
				if (e.Key == Key.Enter) {
					e.Handled = true;
					onClose();
				}
			};

			RenderSv();
			SyncVisuals(emit: false);

			var header = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
			var closeBtn = IconButton("\uE711", T("Close", "Закрыть"), onClose);
			DockPanel.SetDock(closeBtn, Dock.Right);
			header.Children.Add(closeBtn);
			var headerTitle = Text(title, 15, FontWeights.SemiBold);
			headerTitle.FontFamily = Theme.DisplayFont;
			headerTitle.VerticalAlignment = VerticalAlignment.Center;
			header.Children.Add(headerTitle);

			var pickerCol = new StackPanel();
			pickerCol.Children.Add(new Border {
				CornerRadius = new CornerRadius(8),
				BorderBrush = Theme.CardBorder,
				BorderThickness = new Thickness(1),
				HorizontalAlignment = HorizontalAlignment.Left,
				Child = svCanvas
			});
			pickerCol.Children.Add(hueCanvas);

			var hexRow = new StackPanel {
				Orientation = Orientation.Horizontal,
				Margin = new Thickness(0, 12, 0, 0),
				VerticalAlignment = VerticalAlignment.Center
			};
			hexRow.Children.Add(swatch);
			hexRow.Children.Add(hexBox);
			pickerCol.Children.Add(hexRow);

			var body = new Grid();
			body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
			body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			body.Children.Add(pickerCol);

			var previewBox = new Border {
				Background = Theme.Page,
				BorderBrush = Theme.CardBorder,
				BorderThickness = new Thickness(1),
				CornerRadius = new CornerRadius(10),
				Padding = new Thickness(6),
				VerticalAlignment = VerticalAlignment.Center,
				Child = previewHost
			};
			Grid.SetColumn(previewBox, 2);
			body.Children.Add(previewBox);

			var footer = new DockPanel { Margin = new Thickness(0, 16, 0, 0), LastChildFill = false };
			if (hasCustomValue) {
				var resetBtn = UiControls.Button(T("Reset color", "Сбросить цвет"), () => {
					onChanged(null);
					onClose();
				}, glyph: "\uE777");
				footer.Children.Add(resetBtn);
			}
			var doneBtn = UiControls.Button(T("Done", "Готово"), onClose, primary: true);
			DockPanel.SetDock(doneBtn, Dock.Right);
			footer.Children.Add(doneBtn);

			var dialogContent = new StackPanel();
			dialogContent.Children.Add(header);
			dialogContent.Children.Add(body);
			dialogContent.Children.Add(footer);

			var dialogCard = new Border {
				Background = Theme.Card,
				BorderBrush = Theme.CardBorder,
				BorderThickness = new Thickness(1),
				CornerRadius = new CornerRadius(14),
				Padding = new Thickness(20),
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center,
				Child = dialogContent
			};
			dialogCard.MouseDown += (_, e) => e.Handled = true;

			var scrimBrush = new SolidColorBrush(Color.FromArgb(Theme.IsDark ? (byte)0xB0 : (byte)0x78, 0, 0, 0));
			scrimBrush.Freeze();

			var overlay = new Grid {
				Background = scrimBrush
			};
			overlay.MouseLeftButtonDown += (_, e) => {
				e.Handled = true;
				onClose();
			};
			overlay.Children.Add(dialogCard);
			return overlay;
		}

		private static WriteableBitmap BuildHueStrip(int width, int height) {
			var bmp = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
			byte[] pixels = new byte[width * height * 4];
			for (int x = 0; x < width; x++) {
				Color c = HsvToRgb(x / (double)(width - 1) * 360.0, 1.0, 1.0);
				for (int y = 0; y < height; y++) {
					int idx = (y * width + x) * 4;
					pixels[idx] = c.B;
					pixels[idx + 1] = c.G;
					pixels[idx + 2] = c.R;
					pixels[idx + 3] = 255;
				}
			}
			bmp.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
			bmp.Freeze();
			return bmp;
		}

		internal static Color HsvToRgb(double h, double s, double v) {
			h = ((h % 360.0) + 360.0) % 360.0;
			double c = v * s;
			double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
			double m = v - c;

			var (r, g, b) = h switch {
				< 60 => (c, x, 0.0),
				< 120 => (x, c, 0.0),
				< 180 => (0.0, c, x),
				< 240 => (0.0, x, c),
				< 300 => (x, 0.0, c),
				_ => (c, 0.0, x)
			};

			return Color.FromRgb(
				(byte)Math.Round((r + m) * 255),
				(byte)Math.Round((g + m) * 255),
				(byte)Math.Round((b + m) * 255)
			);
		}

		internal static void RgbToHsv(Color color, out double h, out double s, out double v) {
			double r = color.R / 255.0;
			double g = color.G / 255.0;
			double b = color.B / 255.0;
			double max = Math.Max(r, Math.Max(g, b));
			double min = Math.Min(r, Math.Min(g, b));
			double delta = max - min;

			v = max;
			s = max == 0 ? 0 : delta / max;

			if (delta == 0) {
				h = 0;
			} else if (max == r) {
				h = 60.0 * (((g - b) / delta) % 6.0);
			} else if (max == g) {
				h = 60.0 * ((b - r) / delta + 2.0);
			} else {
				h = 60.0 * ((r - g) / delta + 4.0);
			}

			if (h < 0)
				h += 360.0;
		}
	}
}
