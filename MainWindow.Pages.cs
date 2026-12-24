using Switcher.Models;
using Switcher.Services;
using Switcher.UI;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static Switcher.UI.Loc;
using static Switcher.UI.UiControls;

namespace Switcher {
	public readonly record struct RunningAppInfo(string ProcessName, string WindowTitle) {
		public override string ToString() =>
			string.IsNullOrWhiteSpace(WindowTitle) ? ProcessName : $"{ProcessName} — {WindowTitle}";
	}

	public partial class MainWindow {
		private void BuildGeneralPage(Panel root) {
			AddPageHeader(
				root,
				T("General", "Основные"),
				T("Interface language, color theme, and startup behavior.", "Язык интерфейса, цветовая тема и параметры запуска.")
			);

			root.Children.Add(SectionHeader(T("Appearance & language", "Оформление и язык"), topMargin: 12));
			root.Children.Add(Card(
				T("Interface language", "Язык интерфейса"),
				null,
				Segmented<string>(
					[(T("System", "Как в системе"), "system"), ("English", "en"), ("Русский", "ru")],
					_config.Language,
					value => {
						_config.Language = value;
						ApplyAppearanceAndLocale();
						SaveConfigWithNotice();
						RebuildTrayContextMenu();
						RebuildUi();
					}
				),
				glyph: "\uE774"
			));

			root.Children.Add(Card(
				T("Color theme", "Цветовая тема"),
				null,
				Segmented<string>(
					[(T("System", "Как в системе"), "system"), (T("Dark", "Тёмная"), "dark"), (T("Light", "Светлая"), "light")],
					_config.Theme,
					value => {
						_config.Theme = value;
						ApplyAppearanceAndLocale();
						SaveConfigWithNotice();
						RebuildTrayContextMenu();
						RebuildUi();
					}
				),
				glyph: "\uE790"
			));

			root.Children.Add(SectionHeader(T("Behavior", "Поведение")));
			root.Children.Add(Card(
				T("Switch input layout after conversion", "Переключать раскладку после замены"),
				T("Sets the active window keyboard layout to the chosen target.", "Переводит раскладку активного окна на выбранный язык."),
				Toggle(_config.ChangeLanguageToTarget, v => {
					_config.ChangeLanguageToTarget = v;
					SaveConfigWithNotice();
				}),
				glyph: "\uE8AB"
			));

			root.Children.Add(Card(
				T("Open wheel at text caret", "Открывать колесо у текстового курсора"),
				T("Falls back to mouse cursor when caret position is unavailable.", "Если позиция каретки недоступна, открывается у курсора мыши."),
				Toggle(_config.OpenMenuAtCaret, v => {
					_config.OpenMenuAtCaret = v;
					SaveConfigWithNotice();
				}),
				glyph: "\uE8B0"
			));

			root.Children.Add(Card(
				T("Start with Windows", "Запускать вместе с Windows"),
				null,
				Toggle(_config.StartWithWindows, v => {
					if (!StartupService.SetEnabled(v)) {
						ShowInlineNotice(T("Failed to update Windows startup setting.", "Не удалось обновить автозапуск Windows."), BadgeTone.Error);
						return;
					}
					_config.StartWithWindows = v;
					SaveConfigWithNotice();
				}),
				glyph: "\uE7E8"
			));

			root.Children.Add(Card(
				T("Pause Switcher", "Приостановить Switcher"),
				T("Temporarily ignores the global hotkey without closing the app.", "Временно отключает перехват хоткея без выхода из программы."),
				Toggle(_keyboardHook?.IsPaused == true, _ => TogglePause()),
				glyph: "\uE769"
			));
		}

		private void BuildHotkeysPage(Panel root) {
			AddPageHeader(
				root,
				T("Hotkeys", "Клавиши"),
				T("Hold the main hotkey to open the wheel, or tap quickly to switch to the next layout.", "Удерживайте комбинацию для открытия колеса или коротко нажмите для быстрой смены раскладки.")
			);

			if (!string.IsNullOrEmpty(_inlineNoticeText))
				root.Children.Add(NoticeBanner(_inlineNoticeText, _inlineNoticeTone));

			root.Children.Add(SectionHeader(T("Bindings", "Назначение клавиш"), topMargin: 12));

			string? mainText = _isCapturingMain ? _capturePreviewText : _keyboardHook?.GetCurrentBindingText();
			var mainControls = new StackPanel { Orientation = Orientation.Horizontal };
			mainControls.Children.Add(HotkeyField(
				mainText,
				_isCapturingMain ? T("Press combination...", "Нажмите комбинацию...") : T("Click to set", "Нажмите для записи"),
				_isCapturingMain,
				StartMainHotkeyCapture,
				ClearMainHotkey
			));
			if (!string.IsNullOrEmpty(_keyboardHook?.GetCurrentBindingText()) && !_isCapturingMain) {
				var clearBtn = IconButton("\uE711", T("Clear", "Очистить"), ClearMainHotkey);
				clearBtn.Margin = new Thickness(6, 0, 0, 0);
				mainControls.Children.Add(clearBtn);
			}
			root.Children.Add(Card(
				T("Main hotkey combination", "Главная комбинация"),
				T("Left-click to record, right-click to clear. Esc cancels.", "ЛКМ — запись, ПКМ — очистка. Esc отменяет запись."),
				mainControls,
				glyph: "\uE765"
			));

			string? navText = _isCapturingNav
				? _capturePreviewText
				: (_config.NavigationKey.HasValue ? KeyboardHookService.FormatVirtualKey(_config.NavigationKey.Value) : null);
			var navControls = new StackPanel { Orientation = Orientation.Horizontal };
			navControls.Children.Add(HotkeyField(
				navText,
				_isCapturingNav ? T("Press a key...", "Нажмите клавишу...") : T("Not set", "Не назначена"),
				_isCapturingNav,
				StartNavHotkeyCapture,
				ClearNavigationKey
			));
			if (_config.NavigationKey.HasValue && !_isCapturingNav) {
				var clearNav = IconButton("\uE711", T("Clear", "Очистить"), ClearNavigationKey);
				clearNav.Margin = new Thickness(6, 0, 0, 0);
				navControls.Children.Add(clearNav);
			}
			root.Children.Add(Card(
				T("Wheel navigation key", "Клавиша навигации по колесу"),
				T("Optional single key to cycle slices while holding the main hotkey.", "Опциональная клавиша для перебора секторов при удержании хоткея."),
				navControls,
				glyph: "\uE8AB"
			));

			root.Children.Add(SectionHeader(T("Timing & modifiers", "Задержка и модификаторы")));

			root.Children.Add(Card(
				T("Wheel open delay", "Задержка показа колеса"),
				T("Quick taps below this threshold switch immediately without showing the wheel.", "Короткое нажатие быстрее порога сразу меняет раскладку без показа колеса."),
				Slider(
					0,
					1000,
					10,
					_config.WheelDelayMs,
					v => v == 0 ? T("Instant", "Сразу") : $"{v} ms",
					v => _config.WheelDelayMs = v,
					() => SaveConfigWithNotice()
				),
				glyph: "\uE916"
			));

			root.Children.Add(Card(
				T("Distinguish left and right modifiers", "Различать левые и правые модификаторы"),
				T("Treats LCtrl/RCtrl, LShift/RShift, and LAlt/RAlt as distinct keys.", "Разделяет LCtrl/RCtrl, LShift/RShift и LAlt/RAlt как разные клавиши."),
				Toggle(_config.DistinguishLeftRightModifiers, v => {
					CancelActiveCapture();
					_config.DistinguishLeftRightModifiers = v;
					ConfigService.Normalize(_config);
					SaveConfigWithNotice();
					_keyboardHook?.SetConfig(_config);
					_keyboardHook?.ClearPressedKeys();
					RebuildUi();
				}),
				glyph: "\uE92E"
			));
		}

		private void BuildWheelPage(Panel root) {
			AddPageHeader(
				root,
				T("Wheel & languages", "Колесо и языки"),
				T("Choose active languages and their order. The first slice after your current layout is selected by default.", "Выберите активные языки и их порядок. Первый сектор после текущей раскладки выбран по умолчанию.")
			);

			if (_layoutConverter == null)
				return;

			var toolbar = new StackPanel {
				Orientation = Orientation.Horizontal,
				Margin = new Thickness(0, 6, 0, 14)
			};
			toolbar.Children.Add(UiControls.Button(
				T("Refresh Windows layouts", "Обновить раскладки Windows"),
				() => {
					_layoutConverter.Reload(_config.UseDynamicSystemLayouts);
					_config.LayoutLoop = _layoutConverter.SanitizeLayoutLoop(_config.LayoutLoop);
					SaveConfigWithNotice();
					RebuildUi();
				},
				glyph: "\uE72C"
			));

			var openLayouts = UiControls.Button(
				T("Open layouts.yaml", "Открыть layouts.yaml"),
				OpenLayoutsYaml,
				glyph: "\uE8A5"
			);
			openLayouts.Margin = new Thickness(8, 0, 0, 0);
			toolbar.Children.Add(openLayouts);
			root.Children.Add(toolbar);

			var (active, available) = PartitionLayouts(_config.LayoutLoop, _layoutConverter.AvailableLayouts);
			var previewItems = active
				.Select(name => new RadialMenuItem(name, _layoutConverter.GetDisplayCode(name), Loc.FormatLayoutName(name)))
				.ToList();
			string? previewSourceCode = previewItems.Count >= 2 ? previewItems[^1].DisplayCode : null;

			var split = new Grid();
			split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 280 });
			split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
			split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star), MinWidth = 300 });

			var leftCol = new StackPanel();
			var preview = RadialMenuWindow.CreatePreview(
				previewItems,
				_previewSliceIndex,
				previewSourceCode,
				idx => _previewSliceIndex = idx
			);
			preview.MaxWidth = 310;
			preview.MaxHeight = 310;

			leftCol.Children.Add(new Border {
				Background = Theme.Card,
				BorderBrush = Theme.CardBorder,
				BorderThickness = new Thickness(1),
				CornerRadius = new CornerRadius(12),
				Padding = new Thickness(12),
				Child = preview
			});

			var hint = Text(
				T("Hover a slice to preview the hub. At least 2 languages stay active.", "Наведите на сектор для предпросмотра центра. Активно должно быть минимум 2 языка."),
				12,
				brush: Theme.Muted
			);
			hint.Margin = new Thickness(4, 10, 4, 0);
			leftCol.Children.Add(hint);
			split.Children.Add(leftCol);

			var rightCol = new StackPanel();
			var rowsPanel = new StackPanel();
			bool canRemove = active.Count > 2;

			for (int i = 0; i < active.Count; i++) {
				rowsPanel.Children.Add(BuildLanguageRow(active[i], isActive: true, index: i, activeCount: active.Count, canRemove, separator: i > 0));
			}
			for (int i = 0; i < available.Count; i++) {
				rowsPanel.Children.Add(BuildLanguageRow(available[i], isActive: false, index: -1, activeCount: active.Count, canRemove: true, separator: active.Count + i > 0));
			}

			rightCol.Children.Add(new Border {
				Background = Theme.Card,
				BorderBrush = Theme.CardBorder,
				BorderThickness = new Thickness(1),
				CornerRadius = new CornerRadius(12),
				Padding = new Thickness(6, 4, 6, 4),
				Child = rowsPanel
			});
			Grid.SetColumn(rightCol, 2);
			split.Children.Add(rightCol);

			root.Children.Add(split);
		}

		private Border BuildLanguageRow(
			string layoutName,
			bool isActive,
			int index,
			int activeCount,
			bool canRemove,
			bool separator
		) {
			string code = _layoutConverter!.GetDisplayCode(layoutName);
			bool isHkl = _layoutConverter.IsSystemLayout(layoutName);

			var row = new DockPanel {
				Margin = new Thickness(8, 6, 4, 6),
				Opacity = isActive ? 1.0 : 0.65
			};

			var codeChip = new Border {
				Background = isActive ? Theme.AccentSoft : Theme.Track,
				CornerRadius = new CornerRadius(6),
				MinWidth = 34,
				Padding = new Thickness(6, 3, 6, 4),
				VerticalAlignment = VerticalAlignment.Center,
				Margin = new Thickness(0, 0, 10, 0),
				Child = new TextBlock {
					Text = code,
					FontFamily = Theme.MonoFont,
					FontSize = 11.5,
					FontWeight = FontWeights.SemiBold,
					Foreground = isActive ? Theme.Accent : Theme.Secondary,
					HorizontalAlignment = HorizontalAlignment.Center
				}
			};
			DockPanel.SetDock(codeChip, Dock.Left);
			row.Children.Add(codeChip);

			var rightControls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
			if (isActive) {
				rightControls.Children.Add(IconButton("\uE70E", T("Move up", "Выше"), () => {
					var loop = _config.LayoutLoop.ToList();
					MoveItemUp(loop, index);
					_config.LayoutLoop = loop;
					SaveConfigWithNotice();
					RebuildUi();
				}, enabled: index > 0));

				rightControls.Children.Add(IconButton("\uE70D", T("Move down", "Ниже"), () => {
					var loop = _config.LayoutLoop.ToList();
					MoveItemDown(loop, index);
					_config.LayoutLoop = loop;
					SaveConfigWithNotice();
					RebuildUi();
				}, enabled: index < activeCount - 1));
			}

			var toggle = Toggle(isActive, enabledState => {
				var loop = _config.LayoutLoop.ToList();
				if (enabledState) {
					if (!loop.Contains(layoutName, StringComparer.OrdinalIgnoreCase))
						loop.Add(layoutName);
				} else if (loop.Count > 2) {
					loop.RemoveAll(l => string.Equals(l, layoutName, StringComparison.OrdinalIgnoreCase));
				}

				_config.LayoutLoop = loop;
				SaveConfigWithNotice();
				Dispatcher.BeginInvoke(RebuildUi, System.Windows.Threading.DispatcherPriority.Background);
			}, enabled: !isActive || canRemove);
			toggle.Margin = new Thickness(6, 0, 4, 0);
			rightControls.Children.Add(toggle);

			DockPanel.SetDock(rightControls, Dock.Right);
			row.Children.Add(rightControls);

			var sourceBadge = Badge(isHkl ? "HKL" : "YAML", isHkl ? BadgeTone.Accent : BadgeTone.Neutral);
			sourceBadge.VerticalAlignment = VerticalAlignment.Center;
			sourceBadge.Margin = new Thickness(8, 0, 4, 0);
			DockPanel.SetDock(sourceBadge, Dock.Right);
			row.Children.Add(sourceBadge);

			var nameStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
			nameStack.Children.Add(Text(Loc.FormatLayoutName(layoutName), 13, isActive ? FontWeights.Medium : FontWeights.Normal, wrap: false));
			if (!string.Equals(Loc.FormatLayoutName(layoutName), layoutName, StringComparison.OrdinalIgnoreCase))
				nameStack.Children.Add(Text(layoutName, 11, brush: Theme.Muted, wrap: false));
			row.Children.Add(nameStack);

			return new Border {
				BorderBrush = Theme.CardBorder,
				BorderThickness = new Thickness(0, separator ? 1 : 0, 0, 0),
				Child = row
			};
		}

		private void BuildExcludedPage(Panel root) {
			AddPageHeader(
				root,
				T("Excluded apps", "Исключения"),
				T("Switcher skips text conversion when any of these processes is focused.", "Switcher не выполняет замену текста, когда активно окно одного из этих процессов.")
			);

			var excluded = _config.ExcludedProcesses ?? [];
			var input = TextField();
			input.Width = 220;

			void AddManual() {
				var list = (_config.ExcludedProcesses ?? []).ToList();
				if (TryAddProcess(list, input.Text)) {
					_config.ExcludedProcesses = list;
					SaveConfigWithNotice();
					RebuildUi();
				}
			}

			input.KeyDown += (_, e) => {
				if (e.Key == Key.Enter) {
					e.Handled = true;
					AddManual();
				}
			};

			var addRow = new StackPanel { Orientation = Orientation.Horizontal };
			addRow.Children.Add(input);
			var addBtn = UiControls.Button(T("Add", "Добавить"), AddManual, primary: true);
			addBtn.Margin = new Thickness(8, 0, 0, 0);
			addRow.Children.Add(addBtn);

			root.Children.Add(Card(
				T("Add process by name", "Добавить процесс вручную"),
				T("Without .exe extension (for example: wt, code, cmd).", "Без расширения .exe (например: wt, code, cmd)."),
				addRow,
				glyph: "\uE710"
			));

			var headerRow = new DockPanel { Margin = new Thickness(2, 16, 0, 8) };
			var resetBtn = UiControls.Button(T("Reset defaults", "Сбросить по умолчанию"), () => {
				var list = new List<string>();
				ResetToDefaults(list);
				_config.ExcludedProcesses = list;
				SaveConfigWithNotice();
				RebuildUi();
			}, compact: true, glyph: "\uE777");
			DockPanel.SetDock(resetBtn, Dock.Right);
			headerRow.Children.Add(resetBtn);
			var excTitle = Text(T($"Excluded processes ({excluded.Count})", $"Исключённые процессы ({excluded.Count})"), 14, FontWeights.SemiBold);
			excTitle.FontFamily = Theme.DisplayFont;
			excTitle.VerticalAlignment = VerticalAlignment.Center;
			headerRow.Children.Add(excTitle);
			root.Children.Add(headerRow);

			var excludedRows = new StackPanel();
			if (excluded.Count == 0) {
				var empty = Text(T("No excluded processes", "Список исключений пуст"), 12.5, brush: Theme.Muted);
				empty.Margin = new Thickness(12, 10, 12, 10);
				excludedRows.Children.Add(empty);
			} else {
				for (int i = 0; i < excluded.Count; i++) {
					string proc = excluded[i];
					var row = new DockPanel { Margin = new Thickness(12, 6, 8, 6) };
					var removeBtn = IconButton("\uE711", T("Remove", "Удалить"), () => {
						var list = (_config.ExcludedProcesses ?? []).ToList();
						list.RemoveAll(p => string.Equals(p, proc, StringComparison.OrdinalIgnoreCase));
						_config.ExcludedProcesses = list;
						SaveConfigWithNotice();
						RebuildUi();
					});
					DockPanel.SetDock(removeBtn, Dock.Right);
					row.Children.Add(removeBtn);

					var label = Text(proc, 13, FontWeights.Normal, wrap: false);
					label.FontFamily = Theme.MonoFont;
					label.VerticalAlignment = VerticalAlignment.Center;
					row.Children.Add(label);

					excludedRows.Children.Add(new Border {
						BorderBrush = Theme.CardBorder,
						BorderThickness = new Thickness(0, i > 0 ? 1 : 0, 0, 0),
						Child = row
					});
				}
			}

			root.Children.Add(new Border {
				Background = Theme.Card,
				BorderBrush = Theme.CardBorder,
				BorderThickness = new Thickness(1),
				CornerRadius = new CornerRadius(10),
				Child = excludedRows
			});

			var openHeader = new DockPanel { Margin = new Thickness(2, 20, 0, 8) };
			var refreshBtn = UiControls.Button(T("Refresh", "Обновить"), () => {
				_runningApps = EnumerateOpenWindowApps();
				RebuildUi();
			}, compact: true, glyph: "\uE72C");
			DockPanel.SetDock(refreshBtn, Dock.Right);
			openHeader.Children.Add(refreshBtn);
			var openTitle = Text(T("Open windows", "Открытые окна"), 14, FontWeights.SemiBold);
			openTitle.FontFamily = Theme.DisplayFont;
			openTitle.VerticalAlignment = VerticalAlignment.Center;
			openHeader.Children.Add(openTitle);
			root.Children.Add(openHeader);

			var filtered = FilterRunningApps(_runningApps, excluded);
			var runningRows = new StackPanel();
			if (filtered.Count == 0) {
				var empty = Text(T("No additional open windows found", "Нет других открытых окон"), 12.5, brush: Theme.Muted);
				empty.Margin = new Thickness(12, 10, 12, 10);
				runningRows.Children.Add(empty);
			} else {
				for (int i = 0; i < filtered.Count; i++) {
					var app = filtered[i];
					var row = new DockPanel { Margin = new Thickness(12, 6, 8, 6) };
					var excludeBtn = UiControls.Button(T("Exclude", "Исключить"), () => {
						var list = (_config.ExcludedProcesses ?? []).ToList();
						if (TryAddProcess(list, app.ProcessName)) {
							_config.ExcludedProcesses = list;
							SaveConfigWithNotice();
							RebuildUi();
						}
					}, compact: true);
					DockPanel.SetDock(excludeBtn, Dock.Right);
					row.Children.Add(excludeBtn);

					var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
					var pName = Text(app.ProcessName, 13, FontWeights.Medium, wrap: false);
					pName.FontFamily = Theme.MonoFont;
					info.Children.Add(pName);
					if (!string.IsNullOrWhiteSpace(app.WindowTitle))
						info.Children.Add(Text(app.WindowTitle, 11.5, brush: Theme.Muted, wrap: false));
					row.Children.Add(info);

					runningRows.Children.Add(new Border {
						BorderBrush = Theme.CardBorder,
						BorderThickness = new Thickness(0, i > 0 ? 1 : 0, 0, 0),
						Child = row
					});
				}
			}

			root.Children.Add(new Border {
				Background = Theme.Card,
				BorderBrush = Theme.CardBorder,
				BorderThickness = new Thickness(1),
				CornerRadius = new CornerRadius(10),
				Child = runningRows
			});
		}

		private void BuildAdvancedPage(Panel root) {
			AddPageHeader(
				root,
				T("Advanced", "Дополнительно"),
				T("Clipboard timing, Windows layout extraction, data files, and diagnostics.", "Тайминги буфера обмена, чтение системных раскладок, файлы и диагностика.")
			);

			root.Children.Add(SectionHeader(T("Engine & timings", "Движок и тайминги"), topMargin: 12));

			root.Children.Add(Card(
				T("Use installed Windows layouts (ToUnicodeEx)", "Читать системные раскладки Windows (ToUnicodeEx)"),
				T("Extracts exact physical key maps from installed HKL layouts, including AltGr.", "Автоматически считывает карты клавиш из установленных раскладок, включая AltGr."),
				Toggle(_config.UseDynamicSystemLayouts, v => {
					_config.UseDynamicSystemLayouts = v;
					_layoutConverter?.Reload(v);
					if (_layoutConverter != null)
						_config.LayoutLoop = _layoutConverter.SanitizeLayoutLoop(_config.LayoutLoop);
					SaveConfigWithNotice();
				}),
				glyph: "\uE92E"
			));

			root.Children.Add(Card(
				T("Copy wait timeout", "Таймаут ожидания копирования"),
				T("Maximum time to wait for the target app to respond to Ctrl+C.", "Сколько ждать ответа целевого окна на Ctrl+C."),
				Slider(
					100,
					5000,
					50,
					_config.CopyTimeoutMs,
					v => $"{v} ms",
					v => _config.CopyTimeoutMs = v,
					() => SaveConfigWithNotice()
				),
				glyph: "\uE8C8"
			));

			root.Children.Add(Card(
				T("Clipboard restore delay", "Задержка восстановления буфера"),
				T("Wait time after Ctrl+V before restoring your original clipboard.", "Пауза после Ctrl+V перед возвратом исходного буфера обмена."),
				Slider(
					50,
					3000,
					10,
					_config.PasteRestoreDelayMs,
					v => $"{v} ms",
					v => _config.PasteRestoreDelayMs = v,
					() => SaveConfigWithNotice()
				),
				glyph: "\uE77F"
			));

			root.Children.Add(SectionHeader(T("Files & diagnostics", "Файлы и диагностика")));

			var fileButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
			fileButtons.Children.Add(UiControls.Button(T("Open data folder", "Папка данных"), () => OpenPath(LogService.LogDirectory), glyph: "\uE8B7"));

			var openConfig = UiControls.Button("config.yaml", () => OpenPath(ConfigService.AppDataConfigPath), glyph: "\uE8A5");
			openConfig.Margin = new Thickness(8, 0, 0, 0);
			fileButtons.Children.Add(openConfig);

			var openLog = UiControls.Button("log.txt", () => OpenPath(LogService.LogFilePath), glyph: "\uE9F9");
			openLog.Margin = new Thickness(8, 0, 0, 0);
			fileButtons.Children.Add(openLog);

			root.Children.Add(Card(
				T("Configuration & logs", "Конфигурация и журнал"),
				LogService.LogDirectory,
				null,
				below: fileButtons,
				glyph: "\uE8B7"
			));

			bool hookOk = _keyboardHook?.IsHookInstalled == true;
			bool paused = _keyboardHook?.IsPaused == true;
			BadgeTone hookTone = !hookOk ? BadgeTone.Error : paused ? BadgeTone.Warning : BadgeTone.Success;
			string hookText = !hookOk ? T("Error", "Ошибка") : paused ? T("Paused", "На паузе") : T("Active", "Активен");

			bool isAdmin = IsProcessElevated();
			var statusBadges = new StackPanel { Orientation = Orientation.Horizontal };
			statusBadges.Children.Add(Badge(hookText, hookTone));
			var adminBadge = Badge(isAdmin ? T("Administrator", "Администратор") : T("Standard", "Обычный"), isAdmin ? BadgeTone.Accent : BadgeTone.Neutral);
			adminBadge.Margin = new Thickness(6, 0, 0, 0);
			statusBadges.Children.Add(adminBadge);

			root.Children.Add(Card(
				$"Switcher {_versionText}",
				T(
					"Runs locally without network requests. Elevated target windows require running Switcher as Administrator.",
					"Работает полностью локально. Для окон с правами администратора требуется запуск Switcher от имени администратора."
				),
				statusBadges,
				glyph: "\uE946"
			));
		}

		private static void OpenLayoutsYaml() {
			string appData = Path.Combine(LogService.LogDirectory, "layouts.yaml");
			string local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "layouts.yaml");
			OpenPath(File.Exists(appData) ? appData : local);
		}

		private static void OpenPath(string path) {
			try {
				if (Directory.Exists(path)) {
					Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
				} else if (File.Exists(path)) {
					Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
				} else {
					Directory.CreateDirectory(LogService.LogDirectory);
					Process.Start(new ProcessStartInfo("explorer.exe", $"\"{LogService.LogDirectory}\"") { UseShellExecute = true });
				}
			} catch (Exception ex) {
				LogService.Warn($"Failed to open path '{path}': {ex.Message}");
			}
		}

		private static bool IsProcessElevated() {
			try {
				using var identity = WindowsIdentity.GetCurrent();
				return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
			} catch (Exception) {
				return false;
			}
		}

		internal static (List<string> Active, List<string> Available) PartitionLayouts(
			IEnumerable<string>? configuredLoop,
			IEnumerable<string> availableLayouts
		) {
			var availableList = availableLayouts.ToList();
			var canonicalByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			foreach (string layout in availableList)
				canonicalByName.TryAdd(layout, layout);

			var active = new List<string>();
			if (configuredLoop != null) {
				foreach (string layout in configuredLoop) {
					if (canonicalByName.TryGetValue(layout, out string? canonical) &&
						!active.Contains(canonical, StringComparer.OrdinalIgnoreCase)) {
						active.Add(canonical);
					}
				}
			}

			var available = new List<string>();
			foreach (string layout in availableList) {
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

		internal static bool TryAddProcess(IList<string> items, string rawInput) {
			string normalized = ConfigService.NormalizeProcessName(rawInput);
			if (string.IsNullOrWhiteSpace(normalized))
				return false;

			if (items.Any(existing => string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase)))
				return false;

			items.Add(normalized);
			return true;
		}

		internal static void ResetToDefaults(IList<string> items) {
			items.Clear();
			foreach (string proc in AppConfig.DefaultExcludedProcesses)
				items.Add(proc);
		}

		internal static List<RunningAppInfo> FilterRunningApps(
			IEnumerable<RunningAppInfo> running,
			IEnumerable<string> excluded
		) {
			var excludedSet = new HashSet<string>(
				excluded.Select(ConfigService.NormalizeProcessName).Where(s => !string.IsNullOrWhiteSpace(s)),
				StringComparer.OrdinalIgnoreCase
			);

			var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var result = new List<RunningAppInfo>();

			foreach (var app in running) {
				string normalized = ConfigService.NormalizeProcessName(app.ProcessName);
				if (string.IsNullOrWhiteSpace(normalized) || excludedSet.Contains(normalized) || !seen.Add(normalized))
					continue;

				result.Add(new RunningAppInfo(normalized, app.WindowTitle.Trim()));
			}

			result.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.ProcessName, b.ProcessName));
			return result;
		}

		private static List<RunningAppInfo> EnumerateOpenWindowApps() {
			var apps = new List<RunningAppInfo>();
			uint currentPid = (uint)Environment.ProcessId;

			EnumWindows((hwnd, lParam) => {
				if (!IsWindowVisible(hwnd))
					return true;

				int titleLen = GetWindowTextLength(hwnd);
				if (titleLen <= 0)
					return true;

				_ = GetWindowThreadProcessId(hwnd, out uint pid);
				if (pid == 0 || pid == currentPid)
					return true;

				string? procName = TryGetProcessName(pid);
				if (string.IsNullOrWhiteSpace(procName))
					return true;

				var titleBuilder = new StringBuilder(titleLen + 1);
				if (GetWindowText(hwnd, titleBuilder, titleBuilder.Capacity) <= 0)
					return true;

				apps.Add(new RunningAppInfo(procName, titleBuilder.ToString()));
				return true;
			}, IntPtr.Zero);

			return apps;
		}

		private static string? TryGetProcessName(uint pid) {
			IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
			if (hProc == IntPtr.Zero)
				return null;

			try {
				var sb = new StringBuilder(512);
				uint size = (uint)sb.Capacity;
				if (QueryFullProcessImageName(hProc, 0, sb, ref size) && size > 0)
					return Path.GetFileNameWithoutExtension(sb.ToString()).ToLowerInvariant();
			} finally {
				CloseHandle(hProc);
			}

			return null;
		}

		private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

		private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool IsWindowVisible(IntPtr hWnd);

		[DllImport("user32.dll", CharSet = CharSet.Unicode)]
		private static extern int GetWindowTextLength(IntPtr hWnd);

		[DllImport("user32.dll", CharSet = CharSet.Unicode)]
		private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

		[DllImport("user32.dll")]
		private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

		[DllImport("kernel32.dll", SetLastError = true)]
		private static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool QueryFullProcessImageName(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

		[DllImport("kernel32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool CloseHandle(IntPtr hObject);
	}
}
