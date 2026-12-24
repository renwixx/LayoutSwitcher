using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Switcher.UI {
	internal enum BadgeTone {
		Neutral,
		Accent,
		Success,
		Warning,
		Error
	}

	internal static class UiControls {
		public static TextBlock Text(
			string text,
			double size = 13.5,
			FontWeight? weight = null,
			Brush? brush = null,
			bool wrap = true
		) => new() {
			Text = text,
			FontSize = size,
			FontWeight = weight ?? FontWeights.Normal,
			Foreground = brush ?? Theme.Text,
			TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
			TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis
		};

		public static void AddPageHeader(Panel root, string title, string subtitle) {
			var t = Text(title, 24, FontWeights.SemiBold);
			t.FontFamily = Theme.DisplayFont;
			root.Children.Add(t);

			var s = Text(subtitle, 13, brush: Theme.Secondary);
			s.Margin = new Thickness(0, 4, 0, 8);
			root.Children.Add(s);
		}

		public static TextBlock SectionHeader(string text, double topMargin = 20) => new() {
			Text = text,
			FontFamily = Theme.DisplayFont,
			FontSize = 14,
			FontWeight = FontWeights.SemiBold,
			Foreground = Theme.Text,
			Margin = new Thickness(2, topMargin, 0, 8)
		};

		public static Border Card(
			string title,
			string? description,
			UIElement? control,
			UIElement? below = null,
			string? glyph = null
		) {
			var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
			left.Children.Add(Text(title, 13.5, FontWeights.Medium));
			if (!string.IsNullOrEmpty(description)) {
				var d = Text(description, 12, brush: Theme.Secondary);
				d.Margin = new Thickness(0, 2, 0, 0);
				left.Children.Add(d);
			}

			var row = new DockPanel { LastChildFill = true };
			if (glyph != null) {
				var icon = new TextBlock {
					Text = glyph,
					FontFamily = Theme.Icons,
					FontSize = 16,
					Foreground = Theme.Secondary,
					Width = 20,
					TextAlignment = TextAlignment.Center,
					VerticalAlignment = VerticalAlignment.Center,
					Margin = new Thickness(0, 0, 12, 0)
				};
				DockPanel.SetDock(icon, Dock.Left);
				row.Children.Add(icon);
			}

			if (control is FrameworkElement fe) {
				fe.VerticalAlignment = VerticalAlignment.Center;
				fe.Margin = new Thickness(16, 0, 0, 0);
				DockPanel.SetDock(fe, Dock.Right);
				row.Children.Add(fe);
			}

			row.Children.Add(left);

			var content = new StackPanel();
			content.Children.Add(row);
			if (below != null)
				content.Children.Add(below);

			return new Border {
				Background = Theme.Card,
				BorderBrush = Theme.CardBorder,
				BorderThickness = new Thickness(1),
				CornerRadius = new CornerRadius(10),
				Padding = new Thickness(16, 12, 16, 12),
				Margin = new Thickness(0, 0, 0, 8),
				Child = content
			};
		}

		public static Border NoticeBanner(string message, BadgeTone tone) {
			Color c = ToneColor(tone);
			var fg = new SolidColorBrush(c);
			fg.Freeze();
			var bg = new SolidColorBrush(Color.FromArgb(Theme.IsDark ? (byte)0x22 : (byte)0x18, c.R, c.G, c.B));
			bg.Freeze();
			var border = new SolidColorBrush(Color.FromArgb(0x55, c.R, c.G, c.B));
			border.Freeze();

			return new Border {
				Background = bg,
				BorderBrush = border,
				BorderThickness = new Thickness(1),
				CornerRadius = new CornerRadius(8),
				Padding = new Thickness(12, 8, 12, 8),
				Margin = new Thickness(0, 0, 0, 12),
				Child = Text(message, 12.5, FontWeights.Medium, fg)
			};
		}

		public static Border Segmented<T>(
			IReadOnlyList<(string Label, T Value)> options,
			T selected,
			Action<T> changed
		) {
			var panel = new StackPanel { Orientation = Orientation.Horizontal };
			var pills = new List<(Border Pill, TextBlock Text, T Value)>();

			void Select(T value) {
				foreach (var (pill, text, v) in pills) {
					bool on = EqualityComparer<T>.Default.Equals(v, value);
					pill.Background = on ? Theme.AccentGradient : Brushes.Transparent;
					text.Foreground = on ? Theme.TextOnAccent : Theme.Text;
					text.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
				}
			}

			foreach (var (label, value) in options) {
				var text = new TextBlock {
					Text = label,
					FontSize = 12.5,
					VerticalAlignment = VerticalAlignment.Center
				};
				var pill = new Border {
					CornerRadius = new CornerRadius(6),
					Padding = new Thickness(12, 4, 12, 5),
					Background = Brushes.Transparent,
					Cursor = Cursors.Hand,
					Child = text
				};
				T captured = value;
				pill.MouseLeftButtonUp += (_, e) => {
					e.Handled = true;
					Select(captured);
					changed(captured);
				};
				pills.Add((pill, text, value));
				panel.Children.Add(pill);
			}

			Select(selected);

			return new Border {
				Background = Theme.Track,
				CornerRadius = new CornerRadius(8),
				Padding = new Thickness(2),
				Child = panel
			};
		}

		public static FrameworkElement Toggle(bool value, Action<bool> changed, bool enabled = true) {
			const double trackW = 44;
			const double trackH = 24;
			const double knobSize = 18;
			const double offX = 2.0;
			const double onX = 21.0;
			const double offScale = 0.72;
			const double onScale = 1.0;

			Color accent = Theme.AccentColor;
			Color offTrackColor = Theme.IsDark ? Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x10, 0x0F, 0x17, 0x2A);
			Color offBorderColor = Theme.IsDark ? Color.FromRgb(0x71, 0x71, 0x7A) : Color.FromRgb(0x94, 0xA3, 0xB8);
			Color offKnobColor = Theme.IsDark ? Color.FromRgb(0xA1, 0xA1, 0xAA) : Color.FromRgb(0x64, 0x74, 0x8B);

			var trackBrush = new SolidColorBrush(value ? accent : offTrackColor);
			var borderBrush = new SolidColorBrush(value ? accent : offBorderColor);
			var knobBrush = new SolidColorBrush(value ? Colors.White : offKnobColor);

			var translate = new TranslateTransform(value ? onX : offX, 0);
			var scale = new ScaleTransform(value ? onScale : offScale, value ? onScale : offScale, knobSize / 2, knobSize / 2);
			var transformGroup = new TransformGroup();
			transformGroup.Children.Add(scale);
			transformGroup.Children.Add(translate);

			var knob = new Ellipse {
				Width = knobSize,
				Height = knobSize,
				Fill = knobBrush,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Center,
				RenderTransform = transformGroup
			};

			var track = new Border {
				Width = trackW,
				Height = trackH,
				CornerRadius = new CornerRadius(trackH / 2),
				BorderThickness = new Thickness(1.5),
				Background = trackBrush,
				BorderBrush = borderBrush,
				Cursor = enabled ? Cursors.Hand : Cursors.Arrow,
				Opacity = enabled ? 1.0 : 0.45,
				Child = knob
			};

			bool on = value;

			// Material 3 emphasized-decelerate curve (~230ms), transform/color only (no layout passes).
			void AnimateState() {
				var duration = TimeSpan.FromMilliseconds(230);
				var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };

				double targetX = on ? onX : offX;
				double targetScale = on ? onScale : offScale;

				translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(targetX, duration) { EasingFunction = ease });
				scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(targetScale, duration) { EasingFunction = ease });
				scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(targetScale, duration) { EasingFunction = ease });
				trackBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(on ? accent : offTrackColor, duration) { EasingFunction = ease });
				borderBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(on ? accent : offBorderColor, duration) { EasingFunction = ease });
				knobBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(on ? Colors.White : offKnobColor, duration) { EasingFunction = ease });
			}

			if (enabled) {
				track.MouseLeftButtonDown += (_, e) => {
					e.Handled = true;
					double pressScale = on ? 1.08 : 0.84;
					var pressDur = TimeSpan.FromMilliseconds(90);
					scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(pressScale, pressDur));
					scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(pressScale, pressDur));
				};
				track.MouseLeave += (_, _) => {
					double restScale = on ? onScale : offScale;
					var restDur = TimeSpan.FromMilliseconds(120);
					scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(restScale, restDur));
					scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(restScale, restDur));
				};
				track.MouseLeftButtonUp += (_, e) => {
					e.Handled = true;
					on = !on;
					AnimateState();
					changed(on);
				};
			}

			return track;
		}

		public static FrameworkElement Slider(
			int min,
			int max,
			int step,
			int value,
			Func<int, string> format,
			Action<int> changed,
			Action committed
		) {
			const double width = 180;
			var label = new TextBlock {
				Width = 68,
				FontSize = 12.5,
				FontFamily = Theme.MonoFont,
				Foreground = Theme.Text,
				TextAlignment = TextAlignment.Right,
				VerticalAlignment = VerticalAlignment.Center
			};
			var fill = new Border {
				Height = 4,
				CornerRadius = new CornerRadius(2),
				Background = Theme.AccentGradient,
				HorizontalAlignment = HorizontalAlignment.Left
			};
			var thumb = new Ellipse {
				Width = 16,
				Height = 16,
				Fill = Brushes.White,
				Stroke = Theme.Accent,
				StrokeThickness = 1.5,
				HorizontalAlignment = HorizontalAlignment.Left
			};
			var surface = new Grid {
				Width = width,
				Height = 24,
				Background = Brushes.Transparent,
				Cursor = Cursors.Hand
			};
			surface.Children.Add(new Border {
				Height = 4,
				CornerRadius = new CornerRadius(2),
				Background = Theme.Track
			});
			surface.Children.Add(fill);
			surface.Children.Add(thumb);

			int current = Math.Clamp(value, min, max);

			void Show() {
				double t = max > min ? (current - min) / (double)(max - min) : 0;
				fill.Width = Math.Max(0, t * width);
				thumb.Margin = new Thickness(t * (width - 16), 0, 0, 0);
				label.Text = format(current);
			}

			void SetFrom(Point p) {
				double t = Math.Clamp((p.X - 8) / (width - 16), 0, 1);
				int raw = (int)Math.Round(min + t * (max - min));
				int snapped = step > 1 ? Math.Clamp((int)Math.Round((raw - min) / (double)step) * step + min, min, max) : raw;
				if (snapped == current)
					return;

				current = snapped;
				Show();
				changed(snapped);
			}

			surface.MouseLeftButtonDown += (_, e) => {
				e.Handled = true;
				surface.CaptureMouse();
				SetFrom(e.GetPosition(surface));
			};
			surface.MouseMove += (_, e) => {
				if (surface.IsMouseCaptured)
					SetFrom(e.GetPosition(surface));
			};
			surface.MouseLeftButtonUp += (_, e) => {
				if (!surface.IsMouseCaptured)
					return;
				e.Handled = true;
				surface.ReleaseMouseCapture();
				committed();
			};

			Show();

			var row = new StackPanel { Orientation = Orientation.Horizontal };
			row.Children.Add(surface);
			row.Children.Add(label);
			return row;
		}

		public static Border Button(
			string text,
			Action click,
			bool primary = false,
			string? glyph = null,
			bool compact = false
		) {
			var content = new StackPanel {
				Orientation = Orientation.Horizontal,
				HorizontalAlignment = HorizontalAlignment.Center
			};
			Brush fg = primary ? Theme.TextOnAccent : Theme.Text;

			if (glyph != null) {
				content.Children.Add(new TextBlock {
					Text = glyph,
					FontFamily = Theme.Icons,
					FontSize = compact ? 11 : 12,
					Foreground = fg,
					VerticalAlignment = VerticalAlignment.Center,
					Margin = new Thickness(0, 1, string.IsNullOrEmpty(text) ? 0 : 6, 0)
				});
			}

			if (!string.IsNullOrEmpty(text)) {
				content.Children.Add(new TextBlock {
					Text = text,
					FontSize = compact ? 12 : 12.5,
					Foreground = fg,
					FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
					VerticalAlignment = VerticalAlignment.Center
				});
			}

			var normalBg = primary ? Theme.AccentGradient : Theme.Card;
			var btn = new Border {
				Background = normalBg,
				BorderBrush = primary ? Brushes.Transparent : Theme.CardBorder,
				BorderThickness = new Thickness(1),
				CornerRadius = new CornerRadius(7),
				Padding = compact ? new Thickness(8, 4, 8, 5) : new Thickness(12, 6, 12, 7),
				Cursor = Cursors.Hand,
				Child = content,
				HorizontalAlignment = HorizontalAlignment.Left
			};
			btn.MouseEnter += (_, _) => btn.Background = primary ? Theme.AccentGradient : Theme.Hover;
			btn.MouseEnter += (_, _) => {
				if (primary)
					btn.Opacity = 0.9;
			};
			btn.MouseLeave += (_, _) => {
				btn.Background = normalBg;
				btn.Opacity = 1;
			};
			btn.MouseLeftButtonUp += (_, e) => {
				e.Handled = true;
				click();
			};
			return btn;
		}

		public static Border IconButton(string glyph, string tooltip, Action click, bool enabled = true) {
			var btn = new Border {
				Width = 28,
				Height = 28,
				CornerRadius = new CornerRadius(6),
				Background = Brushes.Transparent,
				Cursor = enabled ? Cursors.Hand : Cursors.Arrow,
				Opacity = enabled ? 1.0 : 0.35,
				ToolTip = tooltip,
				Child = new TextBlock {
					Text = glyph,
					FontFamily = Theme.Icons,
					FontSize = 12,
					Foreground = Theme.Secondary,
					HorizontalAlignment = HorizontalAlignment.Center,
					VerticalAlignment = VerticalAlignment.Center
				}
			};
			if (enabled) {
				btn.MouseEnter += (_, _) => btn.Background = Theme.Hover;
				btn.MouseLeave += (_, _) => btn.Background = Brushes.Transparent;
				btn.MouseLeftButtonUp += (_, e) => {
					e.Handled = true;
					click();
				};
			}
			return btn;
		}

		public static Border Badge(string text, BadgeTone tone = BadgeTone.Neutral) {
			Color c = ToneColor(tone);
			var fg = tone == BadgeTone.Neutral ? Theme.Secondary : Freeze(new SolidColorBrush(c));
			var bg = tone == BadgeTone.Neutral
				? Theme.Track
				: Freeze(new SolidColorBrush(Color.FromArgb(Theme.IsDark ? (byte)0x26 : (byte)0x1C, c.R, c.G, c.B)));

			return new Border {
				CornerRadius = new CornerRadius(6),
				Padding = new Thickness(8, 2, 8, 3),
				Background = bg,
				Child = new TextBlock {
					Text = text,
					FontSize = 11.5,
					FontWeight = FontWeights.SemiBold,
					Foreground = fg
				}
			};
		}

		public static Border HotkeyField(
			string? bindingText,
			string placeholder,
			bool isCapturing,
			Action onLeftClick,
			Action onRightClick
		) {
			var inner = new StackPanel {
				Orientation = Orientation.Horizontal,
				VerticalAlignment = VerticalAlignment.Center
			};

			if (!string.IsNullOrWhiteSpace(bindingText)) {
				string[] parts = bindingText.Split(" + ", StringSplitOptions.RemoveEmptyEntries);
				for (int i = 0; i < parts.Length; i++) {
					if (i > 0) {
						inner.Children.Add(new TextBlock {
							Text = "+",
							FontSize = 11.5,
							Foreground = Theme.Muted,
							VerticalAlignment = VerticalAlignment.Center,
							Margin = new Thickness(5, 0, 5, 0)
						});
					}

					inner.Children.Add(new Border {
						Background = Theme.Keycap,
						BorderBrush = Theme.KeycapBorder,
						BorderThickness = new Thickness(1),
						CornerRadius = new CornerRadius(5),
						Padding = new Thickness(8, 3, 8, 4),
						Child = new TextBlock {
							Text = parts[i],
							FontFamily = Theme.MonoFont,
							FontSize = 12,
							FontWeight = FontWeights.SemiBold,
							Foreground = Theme.Text
						}
					});
				}
			} else {
				inner.Children.Add(Text(placeholder, 12.5, brush: isCapturing ? Theme.Accent : Theme.Muted, wrap: false));
			}

			var box = new Border {
				MinWidth = 176,
				Height = 34,
				Background = isCapturing ? Theme.AccentSoft : Theme.Page,
				BorderBrush = isCapturing ? Theme.Accent : Theme.CardBorder,
				BorderThickness = new Thickness(1),
				CornerRadius = new CornerRadius(8),
				Padding = new Thickness(10, 0, 10, 0),
				Cursor = Cursors.Hand,
				Child = inner
			};
			box.MouseDown += (_, e) => {
				if (e.ChangedButton == MouseButton.Left) {
					e.Handled = true;
					onLeftClick();
				} else if (e.ChangedButton == MouseButton.Right) {
					e.Handled = true;
					onRightClick();
				}
			};
			return box;
		}

		public static Style CreateThinScrollBarStyle() {
			string thumbRest = Theme.IsDark ? "#33FFFFFF" : "#280F172A";
			string thumbHover = Theme.IsDark ? "#66FFFFFF" : "#550F172A";
			string thumbDrag = Theme.IsDark ? "#88FFFFFF" : "#770F172A";

			string xaml = $$"""
				<Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
				       xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
				       TargetType="ScrollBar">
				  <Setter Property="Width" Value="10"/>
				  <Setter Property="MinWidth" Value="10"/>
				  <Setter Property="Background" Value="Transparent"/>
				  <Setter Property="Template">
				    <Setter.Value>
				      <ControlTemplate TargetType="ScrollBar">
				        <Grid Background="Transparent">
				          <Track x:Name="PART_Track" IsDirectionReversed="True">
				            <Track.DecreaseRepeatButton>
				              <RepeatButton Command="ScrollBar.PageUpCommand" Focusable="False" Opacity="0"/>
				            </Track.DecreaseRepeatButton>
				            <Track.IncreaseRepeatButton>
				              <RepeatButton Command="ScrollBar.PageDownCommand" Focusable="False" Opacity="0"/>
				            </Track.IncreaseRepeatButton>
				            <Track.Thumb>
				              <Thumb>
				                <Thumb.Template>
				                  <ControlTemplate TargetType="Thumb">
				                    <Border x:Name="pill" Background="{{thumbRest}}" CornerRadius="3" Margin="3,2,3,2"/>
				                    <ControlTemplate.Triggers>
				                      <Trigger Property="IsMouseOver" Value="True">
				                        <Setter TargetName="pill" Property="Background" Value="{{thumbHover}}"/>
				                        <Setter TargetName="pill" Property="Margin" Value="2,2,2,2"/>
				                      </Trigger>
				                      <Trigger Property="IsDragging" Value="True">
				                        <Setter TargetName="pill" Property="Background" Value="{{thumbDrag}}"/>
				                        <Setter TargetName="pill" Property="Margin" Value="2,2,2,2"/>
				                      </Trigger>
				                    </ControlTemplate.Triggers>
				                  </ControlTemplate>
				                </Thumb.Template>
				              </Thumb>
				            </Track.Thumb>
				          </Track>
				        </Grid>
				      </ControlTemplate>
				    </Setter.Value>
				  </Setter>
				</Style>
				""";

			return (Style)XamlReader.Parse(xaml);
		}

		public static TextBox TextField(string text = "", int maxLength = 120) => new() {
			Text = text,
			MaxLength = maxLength,
			Height = 34,
			Padding = new Thickness(10, 0, 10, 0),
			FontSize = 13,
			Background = Theme.Page,
			Foreground = Theme.Text,
			CaretBrush = Theme.Accent,
			BorderBrush = Theme.CardBorder,
			BorderThickness = new Thickness(1),
			VerticalContentAlignment = VerticalAlignment.Center
		};

		private static Color ToneColor(BadgeTone tone) => tone switch {
			BadgeTone.Accent => Theme.AccentColor,
			BadgeTone.Success => Color.FromRgb(0x22, 0xC5, 0x5E),
			BadgeTone.Warning => Color.FromRgb(0xF5, 0x9E, 0x0B),
			BadgeTone.Error => Color.FromRgb(0xEF, 0x44, 0x44),
			_ => Color.FromRgb(0xA1, 0xA1, 0xAA)
		};

		private static T Freeze<T>(T freezable) where T : Freezable {
			freezable.Freeze();
			return freezable;
		}
	}
}
