using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Switcher.UI {
	internal static class Theme {
		private sealed record Palette(
			Color Page,
			Color Sidebar,
			Color Card,
			Color CardBorder,
			Color Hover,
			Color Track,
			Color Keycap,
			Color KeycapBorder,
			Color Text,
			Color Secondary,
			Color Muted,
			Color Backdrop,
			Color BackdropEdge,
			Color Slice,
			Color SliceEdge,
			Color Hub,
			Color HubEdge,
			Color ShadowTint,
			Color Accent,
			Color AccentEnd,
			Color AccentSoft
		);

		private static readonly Palette DarkPalette = new(
			Page: Color.FromRgb(0x0F, 0x0F, 0x12),
			Sidebar: Color.FromRgb(0x14, 0x14, 0x18),
			Card: Color.FromRgb(0x18, 0x18, 0x1C),
			CardBorder: Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF),
			Hover: Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF),
			Track: Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF),
			Keycap: Color.FromRgb(0x22, 0x22, 0x28),
			KeycapBorder: Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF),
			Text: Color.FromRgb(0xF4, 0xF4, 0xF5),
			Secondary: Color.FromRgb(0xA1, 0xA1, 0xAA),
			Muted: Color.FromRgb(0x71, 0x71, 0x7A),
			Backdrop: Color.FromArgb(0xF4, 0x10, 0x10, 0x14),
			BackdropEdge: Color.FromArgb(0x42, 0x06, 0xB6, 0xD4),
			Slice: Color.FromRgb(0x22, 0x22, 0x28),
			SliceEdge: Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF),
			Hub: Color.FromRgb(0x12, 0x12, 0x16),
			HubEdge: Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF),
			ShadowTint: Color.FromArgb(0x88, 0x00, 0x00, 0x00),
			Accent: Color.FromRgb(0x06, 0xB6, 0xD4),
			AccentEnd: Color.FromRgb(0x08, 0x91, 0xB2),
			AccentSoft: Color.FromArgb(0x28, 0x06, 0xB6, 0xD4)
		);

		private static readonly Palette LightPalette = new(
			Page: Color.FromRgb(0xF4, 0xF6, 0xF8),
			Sidebar: Color.FromRgb(0xFA, 0xFB, 0xFC),
			Card: Color.FromRgb(0xFF, 0xFF, 0xFF),
			CardBorder: Color.FromArgb(0x1A, 0x0F, 0x17, 0x2A),
			Hover: Color.FromArgb(0x0E, 0x0F, 0x17, 0x2A),
			Track: Color.FromArgb(0x18, 0x0F, 0x17, 0x2A),
			Keycap: Color.FromRgb(0xF1, 0xF5, 0xF9),
			KeycapBorder: Color.FromArgb(0x26, 0x0F, 0x17, 0x2A),
			Text: Color.FromRgb(0x11, 0x18, 0x27),
			Secondary: Color.FromRgb(0x4B, 0x55, 0x63),
			Muted: Color.FromRgb(0x6B, 0x72, 0x80),
			Backdrop: Color.FromArgb(0xF6, 0xF1, 0xF5, 0xF9),
			BackdropEdge: Color.FromArgb(0x40, 0x08, 0x91, 0xB2),
			Slice: Color.FromRgb(0xFF, 0xFF, 0xFF),
			SliceEdge: Color.FromArgb(0x20, 0x0F, 0x17, 0x2A),
			Hub: Color.FromRgb(0xF8, 0xFA, 0xFC),
			HubEdge: Color.FromArgb(0x22, 0x0F, 0x17, 0x2A),
			ShadowTint: Color.FromArgb(0x36, 0x0F, 0x17, 0x2A),
			Accent: Color.FromRgb(0x08, 0x91, 0xB2),
			AccentEnd: Color.FromRgb(0x0E, 0x74, 0x90),
			AccentSoft: Color.FromArgb(0x1E, 0x08, 0x91, 0xB2)
		);

		private static Palette _palette = DarkPalette;
		private static int _revision = 1;
		private static Color? _customWheelAccent;
		private static Color? _customWheelBg;
		private static Color? _customWheelSlice;
		private static Color? _customWheelText;

		public static readonly FontFamily UiFont = new("Segoe UI Variable Text, Segoe UI");
		public static readonly FontFamily DisplayFont = new("Segoe UI Variable Display, Segoe UI");
		public static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas");
		public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

		public static readonly SolidColorBrush TextOnAccent = Freeze(new SolidColorBrush(Colors.White));
		public static readonly SolidColorBrush Success = Freeze(new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E)));
		public static readonly SolidColorBrush Warning = Freeze(new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)));
		public static readonly SolidColorBrush Error = Freeze(new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)));

		public static bool IsDark { get; private set; } = true;
		public static int Revision => _revision;

		public static Color AccentColor => _palette.Accent;
		public static Brush Page => Solid(_palette.Page);
		public static Brush Sidebar => Solid(_palette.Sidebar);
		public static Brush Card => Solid(_palette.Card);
		public static Brush CardBorder => Solid(_palette.CardBorder);
		public static Brush Hover => Solid(_palette.Hover);
		public static Brush Track => Solid(_palette.Track);
		public static Brush Keycap => Solid(_palette.Keycap);
		public static Brush KeycapBorder => Solid(_palette.KeycapBorder);
		public static Brush Text => Solid(_palette.Text);
		public static Brush Secondary => Solid(_palette.Secondary);
		public static Brush Muted => Solid(_palette.Muted);
		public static Brush Accent => Solid(_palette.Accent);
		public static Brush AccentSoft => Solid(_palette.AccentSoft);

		public static LinearGradientBrush AccentGradient => Freeze(new LinearGradientBrush(
			_palette.Accent,
			_palette.AccentEnd,
			new Point(0, 0),
			new Point(1, 1)
		));

		// Wheel-specific resolved colors (respect user custom overrides when configured).
		public static Color WheelAccentColorValue => _customWheelAccent ?? _palette.Accent;
		public static Color WheelBackgroundColorValue => _customWheelBg ?? Color.FromRgb(_palette.Backdrop.R, _palette.Backdrop.G, _palette.Backdrop.B);
		public static Color WheelSliceColorValue => _customWheelSlice ?? _palette.Slice;
		public static Color WheelTextColorValue => _customWheelText ?? (_customWheelSlice.HasValue ? ContrastText(_customWheelSlice.Value) : _palette.Text);

		public static Brush WheelBackdrop => Solid(Color.FromArgb(0xF4, WheelBackgroundColorValue.R, WheelBackgroundColorValue.G, WheelBackgroundColorValue.B));
		public static Brush WheelBackdropEdge => Solid(Color.FromArgb(0x48, WheelAccentColorValue.R, WheelAccentColorValue.G, WheelAccentColorValue.B));
		public static Brush WheelSlice => Solid(WheelSliceColorValue);
		public static Brush WheelSliceEdge => Solid(IsLightColor(WheelSliceColorValue)
			? Color.FromArgb(0x22, 0x0F, 0x17, 0x2A)
			: Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF));
		public static Brush WheelHub => Solid(ShiftBrightness(WheelBackgroundColorValue, IsLightColor(WheelBackgroundColorValue) ? 0.04 : 0.03));
		public static Brush WheelHubEdge => Solid(IsLightColor(WheelBackgroundColorValue)
			? Color.FromArgb(0x24, 0x0F, 0x17, 0x2A)
			: Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
		public static Brush WheelText => Solid(WheelTextColorValue);
		public static Brush WheelHubText => Solid(_customWheelText ?? (_customWheelBg.HasValue ? ContrastText(_customWheelBg.Value) : _palette.Text));
		public static Brush WheelHubSubText => Solid(Color.FromArgb(0xB8,
			(_customWheelText ?? (_customWheelBg.HasValue ? ContrastText(_customWheelBg.Value) : _palette.Secondary)).R,
			(_customWheelText ?? (_customWheelBg.HasValue ? ContrastText(_customWheelBg.Value) : _palette.Secondary)).G,
			(_customWheelText ?? (_customWheelBg.HasValue ? ContrastText(_customWheelBg.Value) : _palette.Secondary)).B));
		public static Brush WheelAccent => Solid(WheelAccentColorValue);
		public static Brush WheelTextOnAccent => Solid(ContrastText(WheelAccentColorValue));

		public static LinearGradientBrush WheelAccentGradient {
			get {
				Color c1 = WheelAccentColorValue;
				Color c2 = _customWheelAccent.HasValue ? ShiftBrightness(c1, -0.14) : _palette.AccentEnd;
				return Freeze(new LinearGradientBrush(c1, c2, new Point(0, 0), new Point(1, 1)));
			}
		}

		// Soft neutral radial backdrop halo rendered without DropShadowEffect so SoftwareOnly stays 60 FPS.
		public static RadialGradientBrush WheelShadowBrush {
			get {
				Color mid = Color.FromArgb((byte)(_palette.ShadowTint.A * 0.55), _palette.ShadowTint.R, _palette.ShadowTint.G, _palette.ShadowTint.B);
				Color clear = Color.FromArgb(0, _palette.ShadowTint.R, _palette.ShadowTint.G, _palette.ShadowTint.B);
				var stops = new GradientStopCollection([
					new GradientStop(_palette.ShadowTint, 0.72),
					new GradientStop(mid, 0.86),
					new GradientStop(clear, 1.0)
				]);
				return Freeze(new RadialGradientBrush(stops));
			}
		}

		public static void Apply(string? mode) {
			bool dark = mode?.Trim().ToLowerInvariant() switch {
				"dark" => true,
				"light" => false,
				_ => ReadSystemDark()
			};

			if (dark == IsDark && _palette == (dark ? DarkPalette : LightPalette))
				return;

			IsDark = dark;
			_palette = dark ? DarkPalette : LightPalette;
			_revision++;
		}

		public static void ApplyWheelColors(string? accentHex, string? bgHex, string? sliceHex, string? textHex) {
			Color? accent = TryParseHex(accentHex, out Color a) ? a : null;
			Color? bg = TryParseHex(bgHex, out Color b) ? b : null;
			Color? slice = TryParseHex(sliceHex, out Color s) ? s : null;
			Color? text = TryParseHex(textHex, out Color t) ? t : null;

			if (_customWheelAccent == accent && _customWheelBg == bg && _customWheelSlice == slice && _customWheelText == text)
				return;

			_customWheelAccent = accent;
			_customWheelBg = bg;
			_customWheelSlice = slice;
			_customWheelText = text;
			_revision++;
		}

		public static bool TryParseHex(string? hex, out Color color) {
			color = default;
			string? normalized = Services.ConfigService.NormalizeHexColor(hex);
			if (normalized == null)
				return false;

			byte r = Convert.ToByte(normalized.Substring(1, 2), 16);
			byte g = Convert.ToByte(normalized.Substring(3, 2), 16);
			byte b = Convert.ToByte(normalized.Substring(5, 2), 16);
			color = Color.FromRgb(r, g, b);
			return true;
		}

		public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

		public static bool ReadSystemDark() {
			try {
				using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
				return key?.GetValue("AppsUseLightTheme") is not int light || light == 0;
			} catch (Exception) {
				return true;
			}
		}

		public static void ApplyTitleBar(Window window) {
			void SetAttr() {
				IntPtr hwnd = new WindowInteropHelper(window).Handle;
				if (hwnd == IntPtr.Zero)
					return;

				int dark = IsDark ? 1 : 0;
				if (DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int)) != 0)
					DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref dark, sizeof(int));
			}

			if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
				SetAttr();
			else
				window.SourceInitialized += (_, _) => SetAttr();
		}

		private static bool IsLightColor(Color c) =>
			(0.299 * c.R + 0.587 * c.G + 0.114 * c.B) > 155;

		private static Color ContrastText(Color bg) =>
			IsLightColor(bg) ? Color.FromRgb(0x11, 0x18, 0x27) : Colors.White;

		private static Color ShiftBrightness(Color c, double delta) {
			byte Shift(byte ch) => (byte)Math.Clamp((int)Math.Round(ch + delta * 255), 0, 255);
			return Color.FromRgb(Shift(c.R), Shift(c.G), Shift(c.B));
		}

		private static SolidColorBrush Solid(Color c) => Freeze(new SolidColorBrush(c));

		private static T Freeze<T>(T freezable) where T : Freezable {
			freezable.Freeze();
			return freezable;
		}

		private const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;
		private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

		[DllImport("dwmapi.dll")]
		private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
	}
}
