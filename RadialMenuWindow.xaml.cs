using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Switcher {
	public partial class RadialMenuWindow : Window {
		private static readonly SolidColorBrush BrushBg = CreateBrush("#18181B");
		private static readonly SolidColorBrush BrushSlice = CreateBrush("#27272A");
		private static readonly SolidColorBrush BrushHighlight = CreateBrush("#06B6D4");
		private static readonly SolidColorBrush BrushStroke = CreateBrush("#3F3F46");

		private readonly List<string> _layouts;
		private readonly double _outerRadius = 100;
		private readonly double _innerRadius = 20;
		private Point _center;
		private POINT _screenCenter;
		private POINT _lastCursor;
		private DispatcherTimer? _cursorTimer;
		private readonly List<Path> _slices = [];
		private int _lastHighlightIndex = -1;
		private bool _hasLeftCenter = false;

		private static SolidColorBrush CreateBrush(string hex) {
			var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
			brush.Freeze();
			return brush;
		}

		public string? SelectedLayoutName { get; private set; }
		public event Action<string>? OnLayoutSelected;

		public RadialMenuWindow(List<string> layouts) {
			InitializeComponent();
			_layouts = layouts;
		}

		private void Window_MouseDown(object sender, MouseButtonEventArgs e) {
			if (e.LeftButton == MouseButtonState.Pressed && !string.IsNullOrEmpty(SelectedLayoutName))
				OnLayoutSelected?.Invoke(SelectedLayoutName);
			else if (e.RightButton == MouseButtonState.Pressed)
				Close();
		}

		protected override void OnSourceInitialized(EventArgs e) {
			base.OnSourceInitialized(e);

			var hwnd = new WindowInteropHelper(this).Handle;
			int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
			SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);

			if (HwndSource.FromHwnd(hwnd) is HwndSource source) {
				if (source.CompositionTarget != null)
					source.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
				source.AddHook(WndProc);
			}

			_center = new Point(Width / 2, Height / 2);
			PositionAtCursor();
		}

		private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) {
			if (msg == WM_MOUSEACTIVATE) {
				handled = true;
				return new IntPtr(MA_NOACTIVATE);
			}

			return IntPtr.Zero;
		}

		private void Window_Loaded(object sender, RoutedEventArgs e) {
			DrawMenu();

			if (_layouts.Count > 0)
				HighlightSlice(0);

			_cursorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
			_cursorTimer.Tick += (_, _) => PollCursor();
			_cursorTimer.Start();
		}

		protected override void OnClosed(EventArgs e) {
			_cursorTimer?.Stop();
			_cursorTimer = null;
			base.OnClosed(e);
		}

		private void PositionAtCursor() {
			if (!GetCursorPos(out POINT p))
				return;

			_screenCenter = p;
			_lastCursor = p;

			var dpi = VisualTreeHelper.GetDpi(this);
			Left = (p.X / dpi.DpiScaleX) - (Width / 2);
			Top = (p.Y / dpi.DpiScaleY) - (Height / 2);

			// Refine position if the window moved to a monitor with different DPI scaling
			Point actualScreenCenter = PointToScreen(_center);
			dpi = VisualTreeHelper.GetDpi(this);
			Left += (p.X - actualScreenCenter.X) / dpi.DpiScaleX;
			Top += (p.Y - actualScreenCenter.Y) / dpi.DpiScaleY;
		}

		private void DrawMenu() {
			int count = _layouts.Count;
			if (count == 0)
				return;

			double angleStep = 360.0 / count;

			for (int i = 0; i < count; i++) {
				double startAngle = i * angleStep;
				double endAngle = (i + 1) * angleStep;

				double gap = count > 1 ? 2.0 : 0;
				startAngle += gap / 2;
				endAngle -= gap / 2;

				var path = CreateSlice(startAngle, endAngle, _layouts[i]);
				_slices.Add(path);
				MainCanvas.Children.Add(path);

				double midAngle = (startAngle + endAngle) / 2;
				double textRadius = _innerRadius + (_outerRadius - _innerRadius) / 2;
				double rad = (midAngle - 90) * Math.PI / 180.0;

				var textBlock = new TextBlock {
					Text = _layouts[i].ToUpper(),
					Foreground = Brushes.White,
					FontWeight = FontWeights.Bold,
					FontSize = 14,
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

			var path = new Path {
				Data = data,
				Fill = BrushSlice,
				Stroke = BrushStroke,
				StrokeThickness = 1,
				Tag = layoutName
			};

			return path;
		}

		private void PollCursor() {
			if (!GetCursorPos(out POINT p))
				return;

			if (p.X == _lastCursor.X && p.Y == _lastCursor.Y)
				return;

			_lastCursor = p;
			UpdateSelectionByRay(p);
		}

		private void UpdateSelectionByRay(POINT cursor) {
			int count = _layouts.Count;
			if (count == 0)
				return;

			double dx = cursor.X - _screenCenter.X;
			double dy = cursor.Y - _screenCenter.Y;

			var dpi = VisualTreeHelper.GetDpi(this);
			double distance = Math.Sqrt(dx * dx + dy * dy) / dpi.DpiScaleX;

			if (distance < _innerRadius) {
				if (_hasLeftCenter)
					ClearSelection();
				return;
			}

			_hasLeftCenter = true;

			// Ray angle from menu center to cursor (0 deg = top, clockwise)
			double angle = Math.Atan2(dy, dx) * 180.0 / Math.PI + 90.0;
			if (angle < 0)
				angle += 360.0;

			double angleStep = 360.0 / count;
			int index = (int)(angle / angleStep);
			if (index >= count)
				index = count - 1;

			HighlightSlice(index);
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
			int count = _layouts.Count;
			if (count == 0)
				return;

			_hasLeftCenter = false;

			int nextIndex = _lastHighlightIndex + 1;
			if (nextIndex >= count)
				nextIndex = 0;

			HighlightSlice(nextIndex);
		}

		private void HighlightSlice(int index) {
			if (index == _lastHighlightIndex)
				return;

			_lastHighlightIndex = index;
			SelectedLayoutName = _layouts[index];
			for (int i = 0; i < _slices.Count; i++)
				_slices[i].Fill = i == index ? BrushHighlight : BrushSlice;
		}

		private const int GWL_EXSTYLE = -20;
		private const int WS_EX_TOOLWINDOW = 0x00000080;
		private const int WS_EX_NOACTIVATE = 0x08000000;
		private const int WM_MOUSEACTIVATE = 0x0021;
		private const int MA_NOACTIVATE = 3;

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool GetCursorPos(out POINT lpPoint);

		[DllImport("user32.dll", SetLastError = true)]
		private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

		[DllImport("user32.dll", SetLastError = true)]
		private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

		[StructLayout(LayoutKind.Sequential)]
		private struct POINT {
			public int X;
			public int Y;
		}
	}
}
