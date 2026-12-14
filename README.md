# Switcher

**Switcher** is a lightweight Windows (WPF / .NET 10) tray utility for fixing text typed in the wrong keyboard layout (for example, `ghbdtn` → `привет`).

## Features

- **Hold-to-open Radial Menu:** Hold the main hotkey to open a non-activating radial selector showing short layout codes (`EN`, `RU`, `DE`, `UA`, etc.), move the mouse or tap the navigation key to choose a target layout, and release to convert. Right-click or press `Esc` to cancel.
- **Dynamic System Layouts (`ToUnicodeEx`):** Automatically reads exact physical-key mappings from your installed Windows keyboard layouts (including Dvorak, Colemak, Russian Typewriter, Ukrainian Legacy/Enhanced, etc.) and combines them with `layouts.yaml`.
- **Per-Word Detection:** Converts only the words in the wrong layout when working with mixed-language text, preserving whitespace and punctuation.
- **Clipboard Protection:** Saves and restores clipboard contents in a `finally` block and marks temporary conversion text to avoid cluttering Windows Clipboard History (`Win+V`).
- **Selection & App Safety:** Uses UI Automation (`TextPattern`) to skip `Ctrl+C` when an empty selection is confirmed, and excludes terminal emulators (`cmd`, `powershell`, `pwsh`, `wt`, `wsl`, etc.) by default. Configurable via **Excluded Apps...**.
- **Tray Controls & Autostart:** Pause/Resume from the system tray, optional Windows startup, and optional caret-anchored radial menu positioning.

## Usage

1. Launch **Switcher**. On first run (when no main hotkey is set), the settings window opens automatically.
2. Left-click **Main hot key combination** and press your desired combo (e.g. `Ctrl + Shift + Space`, `CapsLock`, or `F9`). Right-click to clear.
   - Combinations already reserved by Windows for layout switching (`Win + Space`, configured `Alt + Shift` / `Ctrl + Shift`) are rejected.
3. *(Optional)* Set a **Menu navigation hot key** to cycle through radial menu items without moving the mouse. Left-click to set, right-click or press `Backspace`/`Delete` to clear.
4. Select text in any editor, hold the main hotkey, pick the target language (a quick tap selects the next layout in the loop), and release.

## Configuration & Logs

Configuration and logs are stored in `%AppData%\Switcher\`:

- `config.yaml` — hotkeys, language loop, excluded process names, `copyTimeoutMs`, `pasteRestoreDelayMs`, `useDynamicSystemLayouts`, `openMenuAtCaret`, `startWithWindows`. Legacy `config.yaml` next to the executable is migrated automatically on first launch.
- `layouts.yaml` — optional custom layout definitions (overrides the shipped `layouts.yaml` next to the executable if placed in `%AppData%\Switcher\`).
- `log.txt` — diagnostic log (rotated at 1 MB).

### `layouts.yaml` Format

```yaml
layouts:
  - name: english
    displayCode: EN
    isBase: true
    langIds: [0x0409]

  - name: russian
    displayCode: RU
    parent: english
    langIds: [0x0419]
    baseChars:   '`qwertyuiop[]asdfghjkl;''zxcvbnm,./~QWERTYUIOP{}ASDFGHJKL:"ZXCVBNM<>?@#$^&|'
    targetChars: 'ёйцукенгшщзхъфывапролджэячсмитьбю.ЁЙЦУКЕНГШЩЗХЪФЫВАПРОЛДЖЭЯЧСМИТЬБЮ,"№;:?/'
```

## Known Limitations

- **Elevated (Administrator) Windows:** Windows UIPI blocks `SendInput` and `PostMessage` from a standard process to elevated windows. Run Switcher as Administrator if you need conversion inside elevated apps.
- **OLE Clipboard Formats:** Complex Office OLE formats (`Embed Source` / `Link Source`) cannot be cloned via WPF `DataObject`; standard text, HTML, images, and file lists are preserved.
- **Clipboard History (`Win+V`):** The target app's own `Ctrl+C` response is written by that app and may still appear in Windows Clipboard History; Switcher's temporary converted text and restored backup are excluded.

## Requirements & Build

- Windows 10 / 11
- [.NET 10 SDK](https://dotnet.microsoft.com/) (or .NET 10 Desktop Runtime for framework-dependent builds)

```powershell
# Build
dotnet build Switcher.slnx -c Release

# Run unit tests
dotnet test Switcher.slnx -c Release

# Publish self-contained single-file executable (win-x64)
dotnet publish Switcher.csproj -p:PublishProfile=SelfContainedSingleFile
```
