using Switcher.UI;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Switcher {
	public readonly record struct RadialMenuItem(string Name, string DisplayCode, string DisplayName = "");

	public partial class RadialMenuWindow : Window {
		private const double OuterRadius = 136;
		private const double InnerRadius = 56;
		private const double Rim = 7;
		private const double Gap = 5;
		private const double Corner = 9;
		private const double PopOut = 6;
		private const double Pad = 18;
		private const double CanvasSize = 2 * (OuterRadius + Rim + Pad);
		private const double HalfSize = CanvasSize / 2;
		private const double BottomBarHeight = 44;
		private const double TotalHeight = CanvasSize + BottomBarHeight;

		private const double PillWidth = 136;
		private const double PillHeight = 30;
		private const double PillTop = CanvasSize + 6;
		private const double PillLeft = (CanvasSize - PillWidth) / 2;

		private readonly List<Path> _slices = [];
		private readonly List<TextBlock> _labels = [];
		private readonly List<Canvas> _groups = [];
		private readonly DispatcherTimer _cursorTimer;
		private readonly ScaleTransform _canvasScale = new(1, 1);

		private TextBlock? _hubModeText;
		private TextBlock? _hubCodeText;
		private TextBlock? _hubNameText;
		private StackPanel? _hubPanel;
		private Border? _bufferPill;
		private TextBlock? _bufferPillIcon;
		private TextBlock? _bufferPillText;
		private TextBlock? _bufferPillHint;

		private List<RadialMenuItem> _items = [];
		private string? _currentDisplayCode;
		private string? _bufferHintKey;
		private int _wheelSizePercent = 100;
		private bool _animationsEnabled = true;
		private int _drawnThemeRevision = -1;
		private UiLanguage _drawnLanguage;
		private POINT _lastTarget;
		private POINT _screenCenter;
		private POINT _lastCursor;
		private POINT _initialCursor;
		private bool _openedAtAnchor;
		private bool _cursorActivated;
		private bool _hoverClipboardMode;
		private bool _keyboardClipboardMode;
		private int _lastHighlightIndex = -1;
		private bool _hasLeftCenter;
		private bool _isMenuOpen;
		private bool _allowClose;

		public bool IsMenuOpen => _isMenuOpen;
		public bool IsClipboardMode => _hoverClipboardMode || _keyboardClipboardMode;
		public string? SelectedLayoutName { get; private set; }
		public event Action<string, bool>? LayoutSelected;
		public event Action? Canceled;

		public RadialMenuWindow() {
			InitializeComponent();
			ApplyWindowSize(100);
			Left = -32000;
			Top = -32000;
			FontFamily = Theme.UiFont;

			MainCanvas.RenderTransformOrigin = new Point(0.5, HalfSize / TotalHeight);
			MainCanvas.RenderTransform = _canvasScale;

			DpiChanged += (_, _) => {
				if (_isMenuOpen)
					PositionAt(_lastTarget);
			};

			_cursorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
			_cursorTimer.Tick += (_, _) => PollCursor();
		}

		private void ApplyWindowSize(int sizePercent) {
			_wheelSizePercent = Math.Clamp(sizePercent, 70, 150);
			double factor = _wheelSizePercent / 100.0;
			Width = Math.Round(CanvasSize * factor);
			Height = Math.Round(TotalHeight * factor);
		}

		public void ShowMenu(
			List<RadialMenuItem> items,
			(int X, int Y)? anchorScreenPos = null,
			string? currentDisplayCode = null,
			int sizePercent = 100,
			bool animationsEnabled = true,
			string? bufferHintKey = null
		) {
			if (items.Count == 0)
				return;

			_currentDisplayCode = currentDisplayCode;
			_animationsEnabled = animationsEnabled;
			bool hintChanged = !string.Equals(_bufferHintKey, bufferHintKey, StringComparison.Ordinal);
			_bufferHintKey = bufferHintKey;

			ApplyWindowSize(sizePercent);

			bool needsRedraw = !ItemsEqual(_items, items) ||
				_drawnThemeRevision != Theme.Revision ||
				_drawnLanguage != Loc.Current ||
				hintChanged;
			if (needsRedraw) {
				_items = [.. items];
				DrawMenu();
			} else {
				ResetSliceVisuals();
			}

			_isMenuOpen = true;
			_hoverClipboardMode = false;
			_keyboardClipboardMode = false;
			_hasLeftCenter = false;
			_lastHighlightIndex = -1;
			SelectedLayoutName = null;
			_openedAtAnchor = anchorScreenPos.HasValue;
			_cursorActivated = !anchorScreenPos.HasValue;

			UpdateBufferPillVisual();

			GetCursorPos(out _initialCursor);
			_lastCursor = _initialCursor;

			POINT target = anchorScreenPos.HasValue
				? new POINT { X = anchorScreenPos.Value.X, Y = anchorScreenPos.Value.Y }
				: _initialCursor;
			_lastTarget = target;

			BeginAnimation(OpacityProperty, null);
			_canvasScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
			_canvasScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
			Opacity = 0;
			_canvasScale.ScaleX = _animationsEnabled ? 0.92 : 1.0;
			_canvasScale.ScaleY = _animationsEnabled ? 0.92 : 1.0;

			Show();
			// First SetWindowPos moves the window to the target monitor (triggering WM_DPICHANGED if DPI differs);
			// second pass re-centers using the updated physical pixel dimensions.
			PositionAt(target);
			PositionAt(target);

			HighlightSlice(0, animate: false);
			if (_animationsEnabled) {
				AnimateOpen();
			} else {
				Opacity = 1;
				_canvasScale.ScaleX = 1;
				_canvasScale.ScaleY = 1;
			}
			_cursorTimer.Start();
		}

		public void HideMenu() {
			_cursorTimer.Stop();
			_isMenuOpen = false;
			_hoverClipboardMode = false;
			_keyboardClipboardMode = false;
			_hasLeftCenter = false;
			_lastHighlightIndex = -1;
			SelectedLayoutName = null;

			BeginAnimation(OpacityProperty, null);
			if (IsVisible)
				Hide();
		}

		public void ToggleClipboardMode() {
			if (!_isMenuOpen)
				return;

			_keyboardClipboardMode = !_keyboardClipboardMode;
			UpdateBufferPillVisual();
			UpdateHub();
		}

		public void ForceClose() {
			_allowClose = true;
			_cursorTimer.Stop();
			Close();
		}

		internal static bool ItemsEqual(List<RadialMenuItem> a, List<RadialMenuItem> b) {
			if (a.Count != b.Count)
				return false;

			for (int i = 0; i < a.Count; i++) {
				if (a[i] != b[i])
					return false;
			}
			return true;
		}

		private void AnimateOpen() {
			var duration = TimeSpan.FromMilliseconds(110);
			var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
			BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
			_canvasScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.92, 1, duration) { EasingFunction = ease });
			_canvasScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.92, 1, duration) { EasingFunction = ease });
		}

		private void Window_MouseDown(object sender, MouseButtonEventArgs e) {
			if (!_isMenuOpen)
				return;

			if (e.ChangedButton == MouseButton.Left) {
				Point pos = e.GetPosition(MainCanvas);
				if (IsPointInBufferPill(pos.X, pos.Y)) {
					if (!string.IsNullOrEmpty(SelectedLayoutName)) {
						string selected = SelectedLayoutName;
						HideMenu();
						LayoutSelected?.Invoke(selected, true);
					}
					return;
				}

				string? selectedSlice = ResolveClickSelection(_items, pos.X - HalfSize, pos.Y - HalfSize, InnerRadius);
				if (!string.IsNullOrEmpty(selectedSlice)) {
					bool clipboardMode = IsClipboardMode;
					HideMenu();
					LayoutSelected?.Invoke(selectedSlice, clipboardMode);
				}
			} else if (e.ChangedButton == MouseButton.Right) {
				HideMenu();
				Canceled?.Invoke();
			}
		}

		internal static bool IsPointInBufferPill(double canvasX, double canvasY) =>
			canvasX >= PillLeft && canvasX <= PillLeft + PillWidth &&
			canvasY >= PillTop && canvasY <= PillTop + PillHeight;

		internal static string? ResolveClickSelection(
			IReadOnlyList<RadialMenuItem> items,
			double dxDip,
			double dyDip,
			double innerRadius
		) {
			int index = ComputeSliceIndexFromRay(dxDip, dyDip, 1.0, innerRadius, items.Count, out bool insideDeadZone);
			if (insideDeadZone || index < 0 || index >= items.Count)
				return null;

			return items[index].Name;
		}

		protected override void OnSourceInitialized(EventArgs e) {
			base.OnSourceInitialized(e);

			var hwnd = new WindowInteropHelper(this).Handle;
			int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
			SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);

			if (HwndSource.FromHwnd(hwnd) is HwndSource source)
				source.AddHook(WndProc);
		}

		protected override void OnClosing(CancelEventArgs e) {
			if (!_allowClose) {
				e.Cancel = true;
				HideMenu();
				return;
			}

			_cursorTimer.Stop();
			base.OnClosing(e);
		}

		private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) {
			if (msg == WM_MOUSEACTIVATE) {
				handled = true;
				return new IntPtr(MA_NOACTIVATE);
			}

			return IntPtr.Zero;
		}

		private void PositionAt(POINT screenTarget) {
			IntPtr hwnd = new WindowInteropHelper(this).Handle;
			if (hwnd == IntPtr.Zero)
				return;

			int winWidthPx;
			int winHeightPx;
			if (GetWindowRect(hwnd, out RECT rect) && rect.right > rect.left && rect.bottom > rect.top) {
				winWidthPx = rect.right - rect.left;
				winHeightPx = rect.bottom - rect.top;
			} else {
				var dpi = VisualTreeHelper.GetDpi(this);
				double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
				double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
				winWidthPx = (int)Math.Round(Width * scaleX);
				winHeightPx = (int)Math.Round(Height * scaleY);
			}

			// Align the circular disc center (not the bottom buffer pill) to screenTarget.
			int discCenterOffsetY = (int)Math.Round(winHeightPx * (HalfSize / TotalHeight));
			int targetForBoxY = screenTarget.Y - discCenterOffsetY + winHeightPx / 2;

			int leftPx = screenTarget.X - winWidthPx / 2;
			int topPx = screenTarget.Y - discCenterOffsetY;

			IntPtr hMonitor = MonitorFromPoint(screenTarget, MONITOR_DEFAULTTONEAREST);
			if (hMonitor != IntPtr.Zero) {
				var monitorInfo = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
				if (GetMonitorInfo(hMonitor, ref monitorInfo)) {
					RECT work = monitorInfo.rcWork;
					(leftPx, topPx, _, _) = ComputeClampedWindowPosition(
						screenTarget.X, targetForBoxY, winWidthPx, winHeightPx,
						work.left, work.top, work.right, work.bottom
					);
				}
			}

			SetWindowPos(hwnd, HWND_TOPMOST, leftPx, topPx, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
			_screenCenter = new POINT {
				X = leftPx + winWidthPx / 2,
				Y = topPx + discCenterOffsetY
			};
		}

		internal static (int LeftPx, int TopPx, int CenterX, int CenterY) ComputeClampedWindowPosition(
			int targetX,
			int targetY,
			int winWidthPx,
			int winHeightPx,
			int workLeft,
			int workTop,
			int workRight,
			int workBottom
		) {
			int leftPx = targetX - winWidthPx / 2;
			int topPx = targetY - winHeightPx / 2;
			int maxLeft = Math.Max(workLeft, workRight - winWidthPx);
			int maxTop = Math.Max(workTop, workBottom - winHeightPx);
			leftPx = Math.Clamp(leftPx, workLeft, maxLeft);
			topPx = Math.Clamp(topPx, workTop, maxTop);
			return (leftPx, topPx, leftPx + winWidthPx / 2, topPx + winHeightPx / 2);
		}

		private void DrawMenu() {
			MainCanvas.Children.Clear();
			_slices.Clear();
			_labels.Clear();
			_groups.Clear();

			_drawnThemeRevision = Theme.Revision;
			_drawnLanguage = Loc.Current;

			int count = _items.Count;
			if (count == 0)
				return;

			AddBackdrop(MainCanvas);

			double step = 360.0 / count;
			double labelRadius = InnerRadius + (OuterRadius - InnerRadius) * 0.52;
			double fontSize = count > 8 ? 13 : count > 5 ? 15 : 17;

			for (int i = 0; i < count; i++) {
				double a0 = i * step - step / 2.0;
				var path = new Path {
					Data = count == 1 ? CreateRing() : CreateSector(a0, a0 + step),
					Fill = Theme.WheelSlice,
					Stroke = Theme.WheelSliceEdge,
					StrokeThickness = 1,
					Tag = _items[i].Name
				};

				var label = new TextBlock {
					Text = _items[i].DisplayCode,
					FontFamily = Theme.DisplayFont,
					FontWeight = FontWeights.SemiBold,
					FontSize = fontSize,
					Foreground = Theme.WheelText,
					IsHitTestVisible = false
				};
				label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

				Point mid = count == 1
					? new Point(HalfSize, HalfSize - labelRadius)
					: Polar(labelRadius, i * step);
				Canvas.SetLeft(label, mid.X - label.DesiredSize.Width / 2);
				Canvas.SetTop(label, mid.Y - label.DesiredSize.Height / 2);

				var group = new Canvas {
					Width = CanvasSize,
					Height = CanvasSize,
					RenderTransform = new TranslateTransform()
				};
				group.Children.Add(path);
				group.Children.Add(label);

				_slices.Add(path);
				_labels.Add(label);
				_groups.Add(group);
				MainCanvas.Children.Add(group);
			}

			(_hubModeText, _hubCodeText, _hubNameText, _hubPanel) = AddHub(MainCanvas);
			(_bufferPill, _bufferPillIcon, _bufferPillText, _bufferPillHint) = AddBufferPill(MainCanvas, _bufferHintKey);
		}

		private void ResetSliceVisuals() {
			for (int i = 0; i < _slices.Count; i++)
				PaintSlice(i, on: false, animate: false);
		}

		private static void AddBackdrop(Canvas canvas) {
			var shadow = new Ellipse {
				Width = CanvasSize,
				Height = CanvasSize,
				Fill = Theme.WheelShadowBrush,
				IsHitTestVisible = false
			};
			Canvas.SetLeft(shadow, 0);
			Canvas.SetTop(shadow, 0);
			canvas.Children.Add(shadow);

			double discSize = 2 * (OuterRadius + Rim);
			var backdrop = new Ellipse {
				Width = discSize,
				Height = discSize,
				Fill = Theme.WheelBackdrop,
				Stroke = Theme.WheelBackdropEdge,
				StrokeThickness = 1,
				IsHitTestVisible = false
			};
			Canvas.SetLeft(backdrop, Pad);
			Canvas.SetTop(backdrop, Pad);
			canvas.Children.Add(backdrop);
		}

		private static (TextBlock ModeText, TextBlock CodeText, TextBlock NameText, StackPanel Panel) AddHub(Canvas canvas) {
			double hubSize = 2 * (InnerRadius - 4);
			var hub = new Ellipse {
				Width = hubSize,
				Height = hubSize,
				Fill = Theme.WheelHub,
				Stroke = Theme.WheelHubEdge,
				StrokeThickness = 1,
				IsHitTestVisible = false
			};
			Canvas.SetLeft(hub, HalfSize - hubSize / 2);
			Canvas.SetTop(hub, HalfSize - hubSize / 2);
			canvas.Children.Add(hub);

			var modeText = new TextBlock {
				FontFamily = Theme.UiFont,
				FontSize = 10,
				FontWeight = FontWeights.SemiBold,
				Foreground = Theme.WheelAccent,
				TextAlignment = TextAlignment.Center,
				HorizontalAlignment = HorizontalAlignment.Center,
				Visibility = Visibility.Collapsed,
				Margin = new Thickness(0, 0, 0, 1)
			};
			var codeText = new TextBlock {
				FontFamily = Theme.DisplayFont,
				FontSize = 15,
				FontWeight = FontWeights.SemiBold,
				Foreground = Theme.WheelHubText,
				TextAlignment = TextAlignment.Center,
				HorizontalAlignment = HorizontalAlignment.Center,
				TextTrimming = TextTrimming.CharacterEllipsis,
				MaxWidth = hubSize - 14
			};
			var nameText = new TextBlock {
				FontFamily = Theme.UiFont,
				FontSize = 11,
				Foreground = Theme.WheelHubSubText,
				TextAlignment = TextAlignment.Center,
				HorizontalAlignment = HorizontalAlignment.Center,
				TextTrimming = TextTrimming.CharacterEllipsis,
				MaxWidth = hubSize - 14,
				Margin = new Thickness(0, 2, 0, 0)
			};

			var panel = new StackPanel {
				Width = hubSize - 12,
				IsHitTestVisible = false
			};
			panel.Children.Add(modeText);
			panel.Children.Add(codeText);
			panel.Children.Add(nameText);
			canvas.Children.Add(panel);

			return (modeText, codeText, nameText, panel);
		}

		private static (Border Pill, TextBlock Icon, TextBlock Label, TextBlock Hint) AddBufferPill(Canvas canvas, string? hintKey) {
			var icon = new TextBlock {
				Text = "\uE77F",
				FontFamily = Theme.Icons,
				FontSize = 12,
				Foreground = Theme.WheelHubSubText,
				VerticalAlignment = VerticalAlignment.Center,
				Margin = new Thickness(0, 1, 6, 0)
			};
			var label = new TextBlock {
				Text = Loc.T("Clipboard", "Буфер"),
				FontFamily = Theme.UiFont,
				FontSize = 12,
				FontWeight = FontWeights.Medium,
				Foreground = Theme.WheelHubText,
				VerticalAlignment = VerticalAlignment.Center
			};
			var hint = new TextBlock {
				Text = string.IsNullOrEmpty(hintKey) ? "" : hintKey,
				FontFamily = Theme.MonoFont,
				FontSize = 10,
				Foreground = Theme.WheelHubSubText,
				VerticalAlignment = VerticalAlignment.Center,
				Margin = new Thickness(6, 1, 0, 0),
				Visibility = string.IsNullOrEmpty(hintKey) ? Visibility.Collapsed : Visibility.Visible
			};

			var row = new StackPanel {
				Orientation = Orientation.Horizontal,
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center
			};
			row.Children.Add(icon);
			row.Children.Add(label);
			row.Children.Add(hint);

			var pill = new Border {
				Width = PillWidth,
				Height = PillHeight,
				CornerRadius = new CornerRadius(15),
				Background = Theme.WheelBackdrop,
				BorderBrush = Theme.WheelHubEdge,
				BorderThickness = new Thickness(1),
				Cursor = Cursors.Hand,
				Child = row
			};
			Canvas.SetLeft(pill, PillLeft);
			Canvas.SetTop(pill, PillTop);
			canvas.Children.Add(pill);

			return (pill, icon, label, hint);
		}

		private void UpdateBufferPillVisual() {
			if (_bufferPill == null || _bufferPillIcon == null || _bufferPillText == null || _bufferPillHint == null)
				return;

			if (IsClipboardMode) {
				_bufferPill.Background = Theme.WheelAccentGradient;
				_bufferPill.BorderBrush = Brushes.Transparent;
				_bufferPillIcon.Foreground = Theme.WheelTextOnAccent;
				_bufferPillText.Foreground = Theme.WheelTextOnAccent;
				_bufferPillHint.Foreground = Theme.WheelTextOnAccent;
			} else {
				_bufferPill.Background = Theme.WheelBackdrop;
				_bufferPill.BorderBrush = Theme.WheelHubEdge;
				_bufferPillIcon.Foreground = Theme.WheelHubSubText;
				_bufferPillText.Foreground = Theme.WheelHubText;
				_bufferPillHint.Foreground = Theme.WheelHubSubText;
			}
		}

		private void UpdateHub() {
			RadialMenuItem? active = _lastHighlightIndex >= 0 && _lastHighlightIndex < _items.Count
				? _items[_lastHighlightIndex]
				: null;
			UpdateHubContent(_hubModeText, _hubCodeText, _hubNameText, _hubPanel, active, _currentDisplayCode, IsClipboardMode);
		}

		private static void UpdateHubContent(
			TextBlock? modeText,
			TextBlock? codeText,
			TextBlock? nameText,
			StackPanel? panel,
			RadialMenuItem? item,
			string? currentDisplayCode,
			bool clipboardMode
		) {
			if (modeText == null || codeText == null || nameText == null || panel == null)
				return;

			if (item.HasValue) {
				var active = item.Value;
				bool showArrow = !string.IsNullOrWhiteSpace(currentDisplayCode) &&
					!string.Equals(currentDisplayCode, active.DisplayCode, StringComparison.OrdinalIgnoreCase);

				modeText.Text = Loc.T("CLIPBOARD", "БУФЕР");
				modeText.Visibility = clipboardMode ? Visibility.Visible : Visibility.Collapsed;

				codeText.Text = showArrow ? $"{currentDisplayCode} → {active.DisplayCode}" : active.DisplayCode;
				codeText.FontSize = showArrow ? 14 : 16;
				codeText.Foreground = Theme.WheelHubText;

				nameText.Text = string.IsNullOrWhiteSpace(active.DisplayName)
					? Loc.FormatLayoutName(active.Name)
					: active.DisplayName;
				nameText.Visibility = Visibility.Visible;
			} else {
				modeText.Visibility = Visibility.Collapsed;
				codeText.Text = Loc.T("Cancel", "Отмена");
				codeText.FontSize = 13;
				codeText.Foreground = Theme.WheelHubSubText;
				nameText.Text = "";
				nameText.Visibility = Visibility.Collapsed;
			}

			panel.Measure(new Size(panel.Width, double.PositiveInfinity));
			Canvas.SetLeft(panel, HalfSize - panel.Width / 2);
			Canvas.SetTop(panel, HalfSize - panel.DesiredSize.Height / 2);
		}

		internal static FrameworkElement CreatePreview(
			IReadOnlyList<RadialMenuItem> items,
			int highlightIndex,
			string? currentDisplayCode = null,
			int sizePercent = 100,
			Action<int>? onSliceSelected = null
		) {
			var canvas = new Canvas {
				Width = CanvasSize,
				Height = TotalHeight
			};
			AddBackdrop(canvas);

			int count = items.Count;
			var paths = new List<Path>(count);
			var labels = new List<TextBlock>(count);
			var groups = new List<Canvas>(count);

			if (count == 0) {
				canvas.Children.Add(new Path {
					Data = CreateRing(),
					Fill = Theme.WheelSlice,
					Stroke = Theme.WheelSliceEdge,
					StrokeThickness = 1,
					Opacity = 0.5
				});
			} else {
				double step = 360.0 / count;
				double labelRadius = InnerRadius + (OuterRadius - InnerRadius) * 0.52;
				double fontSize = count > 8 ? 13 : count > 5 ? 15 : 17;

				for (int i = 0; i < count; i++) {
					double a0 = i * step - step / 2.0;
					var path = new Path {
						Data = count == 1 ? CreateRing() : CreateSector(a0, a0 + step),
						Fill = Theme.WheelSlice,
						Stroke = Theme.WheelSliceEdge,
						StrokeThickness = 1,
						Cursor = Cursors.Hand
					};
					var label = new TextBlock {
						Text = items[i].DisplayCode,
						FontFamily = Theme.DisplayFont,
						FontWeight = FontWeights.SemiBold,
						FontSize = fontSize,
						Foreground = Theme.WheelText,
						IsHitTestVisible = false
					};
					label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

					Point mid = count == 1
						? new Point(HalfSize, HalfSize - labelRadius)
						: Polar(labelRadius, i * step);
					Canvas.SetLeft(label, mid.X - label.DesiredSize.Width / 2);
					Canvas.SetTop(label, mid.Y - label.DesiredSize.Height / 2);

					var group = new Canvas {
						Width = CanvasSize,
						Height = CanvasSize,
						RenderTransform = new TranslateTransform()
					};
					group.Children.Add(path);
					group.Children.Add(label);

					paths.Add(path);
					labels.Add(label);
					groups.Add(group);
					canvas.Children.Add(group);
				}
			}

			var (hubMode, hubCode, hubName, hubPanel) = AddHub(canvas);
			var (pill, pillIcon, pillLabel, pillHint) = AddBufferPill(canvas, "Tab");
			bool previewClipboard = false;
			int activeIndex = count > 0 ? Math.Clamp(highlightIndex, 0, count - 1) : -1;

			void PaintPreviewPill() {
				pill.Background = previewClipboard ? Theme.WheelAccentGradient : Theme.WheelBackdrop;
				pill.BorderBrush = previewClipboard ? Brushes.Transparent : Theme.WheelHubEdge;
				pillIcon.Foreground = previewClipboard ? Theme.WheelTextOnAccent : Theme.WheelHubSubText;
				pillLabel.Foreground = previewClipboard ? Theme.WheelTextOnAccent : Theme.WheelHubText;
				pillHint.Foreground = previewClipboard ? Theme.WheelTextOnAccent : Theme.WheelHubSubText;
			}

			void ApplyHighlight(int idx) {
				activeIndex = idx;
				for (int i = 0; i < paths.Count; i++) {
					bool on = i == activeIndex;
					paths[i].Fill = on ? Theme.WheelAccentGradient : Theme.WheelSlice;
					paths[i].Stroke = on ? Brushes.Transparent : Theme.WheelSliceEdge;
					labels[i].Foreground = on ? Theme.WheelTextOnAccent : Theme.WheelText;

					double dist = on && count > 1 ? PopOut : 0;
					double rad = (count <= 1 ? 0 : i * 360.0 / count) * Math.PI / 180.0;
					var move = (TranslateTransform)groups[i].RenderTransform;
					move.X = dist * Math.Sin(rad);
					move.Y = -dist * Math.Cos(rad);
				}

				UpdateHubContent(
					hubMode,
					hubCode,
					hubName,
					hubPanel,
					activeIndex >= 0 && activeIndex < items.Count ? items[activeIndex] : null,
					currentDisplayCode,
					previewClipboard
				);
			}

			pill.MouseLeftButtonUp += (_, e) => {
				e.Handled = true;
				previewClipboard = !previewClipboard;
				PaintPreviewPill();
				ApplyHighlight(activeIndex);
			};

			for (int i = 0; i < paths.Count; i++) {
				int captured = i;
				paths[i].MouseEnter += (_, _) => ApplyHighlight(captured);
				paths[i].MouseLeftButtonUp += (_, e) => {
					e.Handled = true;
					ApplyHighlight(captured);
					onSliceSelected?.Invoke(captured);
				};
			}

			PaintPreviewPill();
			ApplyHighlight(activeIndex);

			double visualScale = Math.Clamp(sizePercent, 70, 150) / 150.0;
			var view = new Viewbox {
				Child = canvas,
				Stretch = Stretch.Uniform,
				Width = 280 * visualScale,
				Height = 318 * visualScale,
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center
			};

			return new Grid {
				Height = 318,
				Children = { view }
			};
		}

		private static Point Polar(double radius, double degrees) {
			double rad = degrees * Math.PI / 180.0;
			return new Point(HalfSize + radius * Math.Sin(rad), HalfSize - radius * Math.Cos(rad));
		}

		private static double Deg(double radians) => radians * 180.0 / Math.PI;
		private static double Rad(double degrees) => degrees * Math.PI / 180.0;

		// Constant-width gap between neighbouring slices and quadratic rounded corners (Sweetch geometry).
		private static Geometry CreateSector(double a0, double a1) {
			static double Edge(double r, double a, int side) =>
				a + side * Deg(Math.Asin(Math.Clamp(Gap / 2.0 / r, -1.0, 1.0)));

			double outerStart = Edge(OuterRadius, a0, 1);
			double outerEnd = Edge(OuterRadius, a1, -1);
			double innerStart = Edge(InnerRadius, a0, 1);
			double innerEnd = Edge(InnerRadius, a1, -1);

			if (outerEnd <= outerStart || innerEnd <= innerStart)
				return Geometry.Empty;

			double cOut = Math.Min(Corner, Rad(outerEnd - outerStart) * OuterRadius * 0.45);
			double cIn = Math.Min(Corner * 0.7, Rad(innerEnd - innerStart) * InnerRadius * 0.45);
			double dOut = Deg(cOut / OuterRadius);
			double dIn = Deg(cIn / InnerRadius);

			Point start = Polar(OuterRadius, outerStart + dOut);
			var figure = new PathFigure { StartPoint = start, IsClosed = true, IsFilled = true };
			figure.Segments.Add(new ArcSegment(
				Polar(OuterRadius, outerEnd - dOut),
				new Size(OuterRadius, OuterRadius),
				0,
				outerEnd - outerStart - 2 * dOut > 180,
				SweepDirection.Clockwise,
				true
			));
			figure.Segments.Add(new QuadraticBezierSegment(
				Polar(OuterRadius, outerEnd),
				Polar(OuterRadius - cOut, Edge(OuterRadius - cOut, a1, -1)),
				true
			));
			figure.Segments.Add(new LineSegment(
				Polar(InnerRadius + cIn, Edge(InnerRadius + cIn, a1, -1)),
				true
			));
			figure.Segments.Add(new QuadraticBezierSegment(
				Polar(InnerRadius, innerEnd),
				Polar(InnerRadius, innerEnd - dIn),
				true
			));
			figure.Segments.Add(new ArcSegment(
				Polar(InnerRadius, innerStart + dIn),
				new Size(InnerRadius, InnerRadius),
				0,
				innerEnd - innerStart - 2 * dIn > 180,
				SweepDirection.Counterclockwise,
				true
			));
			figure.Segments.Add(new QuadraticBezierSegment(
				Polar(InnerRadius, innerStart),
				Polar(InnerRadius + cIn, Edge(InnerRadius + cIn, a0, 1)),
				true
			));
			figure.Segments.Add(new LineSegment(
				Polar(OuterRadius - cOut, Edge(OuterRadius - cOut, a0, 1)),
				true
			));
			figure.Segments.Add(new QuadraticBezierSegment(
				Polar(OuterRadius, outerStart),
				start,
				true
			));

			var geometry = new PathGeometry([figure]);
			geometry.Freeze();
			return geometry;
		}

		private static Geometry CreateRing() {
			var center = new Point(HalfSize, HalfSize);
			var ring = new CombinedGeometry(
				GeometryCombineMode.Exclude,
				new EllipseGeometry(center, OuterRadius, OuterRadius),
				new EllipseGeometry(center, InnerRadius, InnerRadius)
			);
			ring.Freeze();
			return ring;
		}

		private void PollCursor() {
			if (!_isMenuOpen || !GetCursorPos(out POINT p))
				return;

			if (p.X == _lastCursor.X && p.Y == _lastCursor.Y)
				return;

			_lastCursor = p;

			// When anchored at caret, require deliberate mouse movement before engaging ray selection.
			if (_openedAtAnchor && !_cursorActivated) {
				if (!ShouldActivateAnchorCursor(_initialCursor.X, _initialCursor.Y, p.X, p.Y))
					return;
				_cursorActivated = true;
			}

			UpdateSelectionByRay(p);
		}

		internal static bool ShouldActivateAnchorCursor(
			int initialX,
			int initialY,
			int currentX,
			int currentY,
			double thresholdPx = 8.0
		) => double.Hypot(currentX - initialX, currentY - initialY) >= thresholdPx;

		private void UpdateSelectionByRay(POINT cursor) {
			int count = _items.Count;
			if (count == 0)
				return;

			double dx = cursor.X - _screenCenter.X;
			double dy = cursor.Y - _screenCenter.Y;

			double canvasToPx;
			IntPtr hwnd = new WindowInteropHelper(this).Handle;
			if (hwnd != IntPtr.Zero && GetWindowRect(hwnd, out RECT rect) && rect.right > rect.left) {
				canvasToPx = (rect.right - rect.left) / CanvasSize;
			} else {
				var dpi = VisualTreeHelper.GetDpi(this);
				canvasToPx = (dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0) * (_wheelSizePercent / 100.0);
			}

			// Exact hit test on the bottom clipboard pill: active only while cursor stays over the pill
			// (moving off clears hover mode immediately; keyboard Tab/Space toggles persistently).
			double canvasX = HalfSize + dx / canvasToPx;
			double canvasY = HalfSize + dy / canvasToPx;
			bool inPill = IsPointInBufferPill(canvasX, canvasY);
			if (inPill != _hoverClipboardMode) {
				_hoverClipboardMode = inPill;
				UpdateBufferPillVisual();
				UpdateHub();
			}
			if (inPill)
				return;

			int index = ComputeSliceIndexFromRay(dx, dy, canvasToPx, InnerRadius, count, out bool insideDeadZone);
			if (insideDeadZone) {
				if (_hasLeftCenter)
					ClearSelection();
				return;
			}

			_hasLeftCenter = true;
			HighlightSlice(index, animate: true);
		}

		internal static int ComputeSliceIndexFromRay(
			double dx,
			double dy,
			double scaleX,
			double innerRadius,
			int count,
			out bool insideDeadZone
		) {
			if (count <= 0) {
				insideDeadZone = true;
				return -1;
			}

			double effectiveScale = scaleX > 0 ? scaleX : 1.0;
			double distance = double.Hypot(dx, dy) / effectiveScale;
			if (distance < innerRadius) {
				insideDeadZone = true;
				return -1;
			}

			insideDeadZone = false;

			// Slice 0 is centered at 12 o'clock (0 deg), slices proceed clockwise.
			double angle = Math.Atan2(dy, dx) * 180.0 / Math.PI + 90.0;
			if (angle < 0)
				angle += 360.0;

			double step = 360.0 / count;
			return (int)(((angle + step / 2.0) % 360.0) / step) % count;
		}

		private void ClearSelection() {
			if (_lastHighlightIndex == -1)
				return;

			int prev = _lastHighlightIndex;
			_lastHighlightIndex = -1;
			SelectedLayoutName = null;
			if (prev >= 0 && prev < _slices.Count)
				PaintSlice(prev, on: false, animate: true);

			UpdateHub();
		}

		public void NextItem() {
			int count = _items.Count;
			if (!_isMenuOpen || count == 0)
				return;

			_hasLeftCenter = false;
			HighlightSlice(ComputeNextItemIndex(_lastHighlightIndex, count), animate: true);
		}

		internal static int ComputeNextItemIndex(int currentIndex, int count) {
			if (count <= 0)
				return -1;

			int nextIndex = currentIndex + 1;
			return nextIndex >= count || nextIndex < 0 ? 0 : nextIndex;
		}

		private void HighlightSlice(int index, bool animate) {
			if (index == _lastHighlightIndex || index < 0 || index >= _items.Count)
				return;

			int prev = _lastHighlightIndex;
			_lastHighlightIndex = index;
			SelectedLayoutName = _items[index].Name;

			if (prev >= 0 && prev < _slices.Count)
				PaintSlice(prev, on: false, animate);

			PaintSlice(index, on: true, animate);
			UpdateHub();
		}

		private void PaintSlice(int index, bool on, bool animate) {
			_slices[index].Fill = on ? Theme.WheelAccentGradient : Theme.WheelSlice;
			_slices[index].Stroke = on ? Brushes.Transparent : Theme.WheelSliceEdge;
			_labels[index].Foreground = on ? Theme.WheelTextOnAccent : Theme.WheelText;

			int count = _items.Count;
			double dist = on && count > 1 ? PopOut : 0;
			double rad = (count <= 1 ? 0 : index * 360.0 / count) * Math.PI / 180.0;
			double targetX = dist * Math.Sin(rad);
			double targetY = -dist * Math.Cos(rad);

			var move = (TranslateTransform)_groups[index].RenderTransform;
			if (animate && _animationsEnabled && IsVisible) {
				var duration = TimeSpan.FromMilliseconds(110);
				var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
				move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(targetX, duration) { EasingFunction = ease });
				move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(targetY, duration) { EasingFunction = ease });
			} else {
				move.BeginAnimation(TranslateTransform.XProperty, null);
				move.BeginAnimation(TranslateTransform.YProperty, null);
				move.X = targetX;
				move.Y = targetY;
			}
		}

		private const int GWL_EXSTYLE = -20;
		private const int WS_EX_TOOLWINDOW = 0x00000080;
		private const int WS_EX_NOACTIVATE = 0x08000000;
		private const int WM_MOUSEACTIVATE = 0x0021;
		private const int MA_NOACTIVATE = 3;
		private const uint MONITOR_DEFAULTTONEAREST = 2;
		private static readonly IntPtr HWND_TOPMOST = new(-1);
		private const uint SWP_NOSIZE = 0x0001;
		private const uint SWP_NOACTIVATE = 0x0010;

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool GetCursorPos(out POINT lpPoint);

		[DllImport("user32.dll", SetLastError = true)]
		private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

		[DllImport("user32.dll", SetLastError = true)]
		private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

		[DllImport("user32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

		[DllImport("user32.dll")]
		private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

		[DllImport("user32.dll", CharSet = CharSet.Auto)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

		[StructLayout(LayoutKind.Sequential)]
		private struct POINT {
			public int X;
			public int Y;
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct RECT {
			public int left;
			public int top;
			public int right;
			public int bottom;
		}

		[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
		private struct MONITORINFO {
			public int cbSize;
			public RECT rcMonitor;
			public RECT rcWork;
			public uint dwFlags;
		}
	}
}
