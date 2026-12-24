using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Switcher {
	public readonly record struct RadialMenuItem(string Name, string DisplayCode);

	public partial class RadialMenuWindow : Window {
		private static readonly SolidColorBrush BrushBg = CreateBrush("#18181B");
		private static readonly SolidColorBrush BrushSlice = CreateBrush("#27272A");
		private static readonly SolidColorBrush BrushHighlight = CreateBrush("#06B6D4");
		private static readonly SolidColorBrush BrushStroke = CreateBrush("#3F3F46");

		private readonly double _outerRadius = 100;
		private readonly double _innerRadius = 20;
		private readonly List<Path> _slices = [];
		private readonly DispatcherTimer _cursorTimer;

		private List<RadialMenuItem> _items = [];
		private Point _center;
		private POINT _screenCenter;
		private POINT _lastCursor;
		private POINT _initialCursor;
		private bool _openedAtAnchor;
		private bool _cursorActivated;
		private int _lastHighlightIndex = -1;
		private bool _hasLeftCenter;
		private bool _isMenuOpen;
		private bool _allowClose;

		private static SolidColorBrush CreateBrush(string hex) {
			var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
			brush.Freeze();
			return brush;
		}

		public bool IsMenuOpen => _isMenuOpen;
		public string? SelectedLayoutName { get; private set; }
		public event Action<string>? LayoutSelected;
		public event Action? Canceled;

		public RadialMenuWindow() {
			InitializeComponent();
			_center = new Point(Width / 2, Height / 2);

			_cursorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
			_cursorTimer.Tick += (_, _) => PollCursor();
		}

		public void ShowMenu(List<RadialMenuItem> items, (int X, int Y)? anchorScreenPos = null) {
			if (items.Count == 0)
				return;

			bool needsRedraw = !ItemsEqual(_items, items);
			if (needsRedraw) {
				_items = [.. items];
				DrawMenu();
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

			PositionAt(target);
			Show();
			// Refine once visible in case the window moved to a monitor with different DPI scaling.
			PositionAt(target);

			HighlightSlice(0);
			_cursorTimer.Start();
		}

		public void HideMenu() {
			_cursorTimer.Stop();
			_isMenuOpen = false;
			_hasLeftCenter = false;
			_lastHighlightIndex = -1;
			SelectedLayoutName = null;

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

		private void Window_MouseDown(object sender, MouseButtonEventArgs e) {
			if (!_isMenuOpen)
				return;

			if (e.ChangedButton == MouseButton.Left && !string.IsNullOrEmpty(SelectedLayoutName)) {
				string selected = SelectedLayoutName;
				HideMenu();
				LayoutSelected?.Invoke(selected);
			} else if (e.ChangedButton == MouseButton.Right) {
				HideMenu();
				Canceled?.Invoke();
			}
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
			var dpi = VisualTreeHelper.GetDpi(this);
			double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
			double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

			int winWidthPx = (int)Math.Round(Width * scaleX);
			int winHeightPx = (int)Math.Round(Height * scaleY);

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

			Left = leftPx / scaleX;
			Top = topPx / scaleY;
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

			int count = _items.Count;
			if (count == 0)
				return;

			double angleStep = 360.0 / count;
			double fontSize = count > 6 ? 12 : 14;

			for (int i = 0; i < count; i++) {
				double startAngle = i * angleStep;
				double endAngle = (i + 1) * angleStep;

				double gap = count > 1 ? 2.0 : 0;
				startAngle += gap / 2;
				endAngle -= gap / 2;

				var path = CreateSlice(startAngle, endAngle, _items[i].Name);
				_slices.Add(path);
				MainCanvas.Children.Add(path);

				double midAngle = (startAngle + endAngle) / 2;
				double textRadius = _innerRadius + (_outerRadius - _innerRadius) / 2;
				double rad = (midAngle - 90) * Math.PI / 180.0;

				var textBlock = new TextBlock {
					Text = _items[i].DisplayCode,
					Foreground = Brushes.White,
					FontWeight = FontWeights.Bold,
					FontSize = fontSize,
					IsHitTestVisible = false
				};

				textBlock.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
				double tx = _center.X + textRadius * Math.Cos(rad) - textBlock.DesiredSize.Width / 2;
				double ty = _center.Y + textRadius * Math.Sin(rad) - textBlock.DesiredSize.Height / 2;

				Canvas.SetLeft(textBlock, tx);
				Canvas.SetTop(textBlock, ty);
				MainCanvas.Children.Add(textBlock);
			}

			var centerCircle = new Ellipse {
				Width = _innerRadius * 2,
				Height = _innerRadius * 2,
				Fill = BrushBg,
				Stroke = BrushSlice,
				StrokeThickness = 2,
				IsHitTestVisible = false
			};
			Canvas.SetLeft(centerCircle, _center.X - _innerRadius);
			Canvas.SetTop(centerCircle, _center.Y - _innerRadius);
			MainCanvas.Children.Add(centerCircle);
		}

		private Path CreateSlice(double startAngle, double endAngle, string layoutName) {
			Geometry data;

			if (Math.Abs(endAngle - startAngle - 360.0) < 0.1) {
				var outerCircle = new EllipseGeometry(_center, _outerRadius, _outerRadius);
				var innerCircle = new EllipseGeometry(_center, _innerRadius, _innerRadius);
				data = new CombinedGeometry(GeometryCombineMode.Exclude, outerCircle, innerCircle);
			} else {
				var geometry = new StreamGeometry();
				using (var ctx = geometry.Open()) {
					double startRad = (startAngle - 90) * Math.PI / 180.0;
					double endRad = (endAngle - 90) * Math.PI / 180.0;

					Point p1 = new(_center.X + _innerRadius * Math.Cos(startRad), _center.Y + _innerRadius * Math.Sin(startRad));
					Point p2 = new(_center.X + _outerRadius * Math.Cos(startRad), _center.Y + _outerRadius * Math.Sin(startRad));
					Point p3 = new(_center.X + _outerRadius * Math.Cos(endRad), _center.Y + _outerRadius * Math.Sin(endRad));
					Point p4 = new(_center.X + _innerRadius * Math.Cos(endRad), _center.Y + _innerRadius * Math.Sin(endRad));

					bool isLargeArc = (endAngle - startAngle) > 180.0;

					ctx.BeginFigure(p1, true, true);
					ctx.LineTo(p2, true, false);
					ctx.ArcTo(p3, new Size(_outerRadius, _outerRadius), 0, isLargeArc, SweepDirection.Clockwise, true, false);
					ctx.LineTo(p4, true, false);
					ctx.ArcTo(p1, new Size(_innerRadius, _innerRadius), 0, isLargeArc, SweepDirection.Counterclockwise, true, false);
				}
				geometry.Freeze();
				data = geometry;
			}

			return new Path {
				Data = data,
				Fill = BrushSlice,
				Stroke = BrushStroke,
				StrokeThickness = 1,
				Tag = layoutName
			};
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

			var dpi = VisualTreeHelper.GetDpi(this);
			double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
			int index = ComputeSliceIndexFromRay(dx, dy, scaleX, _innerRadius, count, out bool insideDeadZone);

			if (insideDeadZone) {
				if (_hasLeftCenter)
					ClearSelection();
				return;
			}

			_hasLeftCenter = true;
			HighlightSlice(index);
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

			// Ray angle from menu center to cursor (0 deg = top, clockwise)
			double angle = Math.Atan2(dy, dx) * 180.0 / Math.PI + 90.0;
			if (angle < 0)
				angle += 360.0;

			double angleStep = 360.0 / count;
			int index = (int)(angle / angleStep);
			if (index >= count)
				index = count - 1;

			return index;
		}

		private void ClearSelection() {
			if (_lastHighlightIndex == -1)
				return;

			_lastHighlightIndex = -1;
			SelectedLayoutName = null;
			foreach (var slice in _slices)
				slice.Fill = BrushSlice;
		}

		public void NextItem() {
			int count = _items.Count;
			if (!_isMenuOpen || count == 0)
				return;

			_hasLeftCenter = false;
			HighlightSlice(ComputeNextItemIndex(_lastHighlightIndex, count));
		}

		internal static int ComputeNextItemIndex(int currentIndex, int count) {
			if (count <= 0)
				return -1;

			int nextIndex = currentIndex + 1;
			return nextIndex >= count || nextIndex < 0 ? 0 : nextIndex;
		}

		private void HighlightSlice(int index) {
			if (index == _lastHighlightIndex || index < 0 || index >= _items.Count)
				return;

			_lastHighlightIndex = index;
			SelectedLayoutName = _items[index].Name;
			for (int i = 0; i < _slices.Count; i++)
				_slices[i].Fill = i == index ? BrushHighlight : BrushSlice;
		}

		private const int GWL_EXSTYLE = -20;
		private const int WS_EX_TOOLWINDOW = 0x00000080;
		private const int WS_EX_NOACTIVATE = 0x08000000;
		private const int WM_MOUSEACTIVATE = 0x0021;
		private const int MA_NOACTIVATE = 3;
		private const uint MONITOR_DEFAULTTONEAREST = 2;

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool GetCursorPos(out POINT lpPoint);

		[DllImport("user32.dll", SetLastError = true)]
		private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

		[DllImport("user32.dll", SetLastError = true)]
		private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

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
