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

		private readonly List<Path> _slices = [];
		private readonly List<TextBlock> _labels = [];
		private readonly List<Canvas> _groups = [];
		private readonly DispatcherTimer _cursorTimer;
		private readonly ScaleTransform _canvasScale = new(1, 1);

		private TextBlock? _hubCodeText;
		private TextBlock? _hubNameText;
		private StackPanel? _hubPanel;

		private List<RadialMenuItem> _items = [];
		private string? _currentDisplayCode;
		private int _drawnThemeRevision = -1;
		private UiLanguage _drawnLanguage;
		private POINT _lastTarget;
		private POINT _screenCenter;
		private POINT _lastCursor;
		private POINT _initialCursor;
		private bool _openedAtAnchor;
		private bool _cursorActivated;
		private int _lastHighlightIndex = -1;
		private bool _hasLeftCenter;
		private bool _isMenuOpen;
		private bool _allowClose;

		public bool IsMenuOpen => _isMenuOpen;
		public string? SelectedLayoutName { get; private set; }
		public event Action<string>? LayoutSelected;
		public event Action? Canceled;

		public RadialMenuWindow() {
			InitializeComponent();
			Width = CanvasSize;
			Height = CanvasSize;
			Left = -32000;
			Top = -32000;
			FontFamily = Theme.UiFont;

			MainCanvas.RenderTransformOrigin = new Point(0.5, 0.5);
			MainCanvas.RenderTransform = _canvasScale;

			DpiChanged += (_, _) => {
				if (_isMenuOpen)
					PositionAt(_lastTarget);
			};

			_cursorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
			_cursorTimer.Tick += (_, _) => PollCursor();
		}

		public void ShowMenu(
			List<RadialMenuItem> items,
			(int X, int Y)? anchorScreenPos = null,
			string? currentDisplayCode = null
		) {
			if (items.Count == 0)
				return;

			_currentDisplayCode = currentDisplayCode;

			bool needsRedraw = !ItemsEqual(_items, items) ||
				_drawnThemeRevision != Theme.Revision ||
				_drawnLanguage != Loc.Current;
			if (needsRedraw) {
				_items = [.. items];
				DrawMenu();
			} else {
				ResetSliceVisuals();
			}

			_isMenuOpen = true;
			_hasLeftCenter = false;
			_lastHighlightIndex = -1;
			SelectedLayoutName = null;
			_openedAtAnchor = anchorScreenPos.HasValue;
			_cursorActivated = !anchorScreenPos.HasValue;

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
			_canvasScale.ScaleX = 0.92;
			_canvasScale.ScaleY = 0.92;

			Show();
			// First SetWindowPos moves the window to the target monitor (triggering WM_DPICHANGED if DPI differs);
			// second pass re-centers using the updated physical pixel dimensions.
			PositionAt(target);
			PositionAt(target);

			HighlightSlice(0, animate: false);
			AnimateOpen();
			_cursorTimer.Start();
		}

		public void HideMenu() {
			_cursorTimer.Stop();
			_isMenuOpen = false;
			_hasLeftCenter = false;
			_lastHighlightIndex = -1;
			SelectedLayoutName = null;

			BeginAnimation(OpacityProperty, null);
			if (IsVisible)
				Hide();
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
				string? selected = ResolveClickSelection(_items, pos.X - HalfSize, pos.Y - HalfSize, InnerRadius);
				if (!string.IsNullOrEmpty(selected)) {
					HideMenu();
					LayoutSelected?.Invoke(selected);
				}
			} else if (e.ChangedButton == MouseButton.Right) {
				HideMenu();
				Canceled?.Invoke();
			}
		}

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

			int leftPx = screenTarget.X - winWidthPx / 2;
			int topPx = screenTarget.Y - winHeightPx / 2;
			int centerX = screenTarget.X;
			int centerY = screenTarget.Y;

			IntPtr hMonitor = MonitorFromPoint(screenTarget, MONITOR_DEFAULTTONEAREST);
			if (hMonitor != IntPtr.Zero) {
				var monitorInfo = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
				if (GetMonitorInfo(hMonitor, ref monitorInfo)) {
					RECT work = monitorInfo.rcWork;
					(leftPx, topPx, centerX, centerY) = ComputeClampedWindowPosition(
						screenTarget.X, screenTarget.Y, winWidthPx, winHeightPx,
						work.left, work.top, work.right, work.bottom
					);
				}
			}

			SetWindowPos(hwnd, HWND_TOPMOST, leftPx, topPx, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
			_screenCenter = new POINT { X = centerX, Y = centerY };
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
					Fill = Theme.Slice,
					Stroke = Theme.SliceEdge,
					StrokeThickness = 1,
					Tag = _items[i].Name
				};

				var label = new TextBlock {
					Text = _items[i].DisplayCode,
					FontFamily = Theme.DisplayFont,
					FontWeight = FontWeights.SemiBold,
					FontSize = fontSize,
					Foreground = Theme.Text,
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

			(_hubCodeText, _hubNameText, _hubPanel) = AddHub(MainCanvas);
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
				Fill = Theme.Backdrop,
				Stroke = Theme.BackdropEdge,
				StrokeThickness = 1,
				IsHitTestVisible = false
			};
			Canvas.SetLeft(backdrop, Pad);
			Canvas.SetTop(backdrop, Pad);
			canvas.Children.Add(backdrop);
		}

		private static (TextBlock CodeText, TextBlock NameText, StackPanel Panel) AddHub(Canvas canvas) {
			double hubSize = 2 * (InnerRadius - 4);
			var hub = new Ellipse {
				Width = hubSize,
				Height = hubSize,
				Fill = Theme.Hub,
				Stroke = Theme.HubEdge,
				StrokeThickness = 1,
				IsHitTestVisible = false
			};
			Canvas.SetLeft(hub, HalfSize - hubSize / 2);
			Canvas.SetTop(hub, HalfSize - hubSize / 2);
			canvas.Children.Add(hub);

			var codeText = new TextBlock {
				FontFamily = Theme.DisplayFont,
				FontSize = 15,
				FontWeight = FontWeights.SemiBold,
				Foreground = Theme.Text,
				TextAlignment = TextAlignment.Center,
				HorizontalAlignment = HorizontalAlignment.Center,
				TextTrimming = TextTrimming.CharacterEllipsis,
				MaxWidth = hubSize - 14
			};
			var nameText = new TextBlock {
				FontFamily = Theme.UiFont,
				FontSize = 11,
				Foreground = Theme.Secondary,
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
			panel.Children.Add(codeText);
			panel.Children.Add(nameText);
			canvas.Children.Add(panel);

			return (codeText, nameText, panel);
		}

		private static void UpdateHubContent(
			TextBlock? codeText,
			TextBlock? nameText,
			StackPanel? panel,
			RadialMenuItem? item,
			string? currentDisplayCode
		) {
			if (codeText == null || nameText == null || panel == null)
				return;

			if (item.HasValue) {
				var active = item.Value;
				bool showArrow = !string.IsNullOrWhiteSpace(currentDisplayCode) &&
					!string.Equals(currentDisplayCode, active.DisplayCode, StringComparison.OrdinalIgnoreCase);

				codeText.Text = showArrow ? $"{currentDisplayCode} → {active.DisplayCode}" : active.DisplayCode;
				codeText.FontSize = showArrow ? 14 : 16;
				codeText.Foreground = Theme.Text;

				nameText.Text = string.IsNullOrWhiteSpace(active.DisplayName)
					? Loc.FormatLayoutName(active.Name)
					: active.DisplayName;
				nameText.Visibility = Visibility.Visible;
			} else {
				codeText.Text = Loc.T("Cancel", "Отмена");
				codeText.FontSize = 13;
				codeText.Foreground = Theme.Muted;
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
			Action<int>? onSliceSelected = null
		) {
			var canvas = new Canvas {
				Width = CanvasSize,
				Height = CanvasSize
			};
			AddBackdrop(canvas);

			int count = items.Count;
			var paths = new List<Path>(count);
			var labels = new List<TextBlock>(count);
			var groups = new List<Canvas>(count);

			if (count == 0) {
				canvas.Children.Add(new Path {
					Data = CreateRing(),
					Fill = Theme.Slice,
					Stroke = Theme.SliceEdge,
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
						Fill = Theme.Slice,
						Stroke = Theme.SliceEdge,
						StrokeThickness = 1,
						Cursor = Cursors.Hand
					};
					var label = new TextBlock {
						Text = items[i].DisplayCode,
						FontFamily = Theme.DisplayFont,
						FontWeight = FontWeights.SemiBold,
						FontSize = fontSize,
						Foreground = Theme.Text,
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

			var (hubCode, hubName, hubPanel) = AddHub(canvas);
			int activeIndex = count > 0 ? Math.Clamp(highlightIndex, 0, count - 1) : -1;

			void ApplyHighlight(int idx) {
				activeIndex = idx;
				for (int i = 0; i < paths.Count; i++) {
					bool on = i == activeIndex;
					paths[i].Fill = on ? Theme.AccentGradient : Theme.Slice;
					paths[i].Stroke = on ? Brushes.Transparent : Theme.SliceEdge;
					labels[i].Foreground = on ? Theme.TextOnAccent : Theme.Text;

					double dist = on && count > 1 ? PopOut : 0;
					double rad = (count <= 1 ? 0 : i * 360.0 / count) * Math.PI / 180.0;
					var move = (TranslateTransform)groups[i].RenderTransform;
					move.X = dist * Math.Sin(rad);
					move.Y = -dist * Math.Cos(rad);
				}

				UpdateHubContent(
					hubCode,
					hubName,
					hubPanel,
					activeIndex >= 0 && activeIndex < items.Count ? items[activeIndex] : null,
					currentDisplayCode
				);
			}

			for (int i = 0; i < paths.Count; i++) {
				int captured = i;
				paths[i].MouseEnter += (_, _) => ApplyHighlight(captured);
				paths[i].MouseLeftButtonUp += (_, e) => {
					e.Handled = true;
					ApplyHighlight(captured);
					onSliceSelected?.Invoke(captured);
				};
			}

			ApplyHighlight(activeIndex);

			return new Viewbox {
				Child = canvas,
				Stretch = Stretch.Uniform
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

			double scaleX;
			IntPtr hwnd = new WindowInteropHelper(this).Handle;
			if (hwnd != IntPtr.Zero && GetWindowRect(hwnd, out RECT rect) && rect.right > rect.left && Width > 0) {
				scaleX = (rect.right - rect.left) / Width;
			} else {
				var dpi = VisualTreeHelper.GetDpi(this);
				scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
			}

			int index = ComputeSliceIndexFromRay(dx, dy, scaleX, InnerRadius, count, out bool insideDeadZone);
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

			UpdateHubContent(_hubCodeText, _hubNameText, _hubPanel, null, _currentDisplayCode);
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
			UpdateHubContent(_hubCodeText, _hubNameText, _hubPanel, _items[index], _currentDisplayCode);
		}

		private void PaintSlice(int index, bool on, bool animate) {
			_slices[index].Fill = on ? Theme.AccentGradient : Theme.Slice;
			_slices[index].Stroke = on ? Brushes.Transparent : Theme.SliceEdge;
			_labels[index].Foreground = on ? Theme.TextOnAccent : Theme.Text;

			int count = _items.Count;
			double dist = on && count > 1 ? PopOut : 0;
			double rad = (count <= 1 ? 0 : index * 360.0 / count) * Math.PI / 180.0;
			double targetX = dist * Math.Sin(rad);
			double targetY = -dist * Math.Cos(rad);

			var move = (TranslateTransform)_groups[index].RenderTransform;
			if (animate && IsVisible) {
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
