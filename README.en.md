# TaskbarMeter

**A tiny, always-on system monitor that lives right in your Windows taskbar.**

A translucent pill docked to the left of the system tray shows live **CPU temperature, RAM usage, CPU package power, network throughput (↑/↓) and disk I/O (R/W)**. Values turn green / yellow / red for normal / warning / critical.

![TaskbarMeter](docs/images/banner.png)

![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4?logo=windows&logoColor=white)
![C#](https://img.shields.io/badge/C%23-.NET%20Framework%204.x-512BD4?logo=dotnet&logoColor=white)
![License](https://img.shields.io/github/license/QGuo2020/TaskbarMeter)

[简体中文](README.md) | English

## Screenshots

Real taskbar captures:

| Live view (5 metrics) | Warning state (temperature ≥ threshold) |
| --- | --- |
| ![live](docs/images/widget-live.png) | ![warning](docs/images/widget-warning.png) |

| Still visible after switching virtual desktop | High-resolution capture |
| --- | --- |
| ![virtual desktop](docs/images/widget-virtual-desktop.png) | ![HD](docs/images/widget-hd.png) |

## Highlights

- **Single exe, ~2.8 MB**: runtime dependencies are embedded; no .NET install and no extra `lib` folder required.
- **Actually in the taskbar**: borderless, topmost, per-pixel-alpha capsule that scans for free space left of the tray so it does not cover tray icons, weather or the clock.
- **Five metrics at a glance**: CPU temperature, CPU package power, memory usage, network up/down and disk read/write.
- **Threshold colors**: green = normal, yellow = warning, red = critical.
- **Lives on every virtual desktop**: the widget is pinned to all desktops (`IVirtualDesktopPinnedApps.PinView`, the same mechanism as Task View's "Show this window on all desktops"), so `Win+Ctrl+←/→` no longer makes it vanish. Tested on Windows 10 and Windows 11.
- **Hard to accidentally hide**: normal maximized windows, focus loss, moving the mouse away, IME switch overlays and tooltips do not hide the widget. Only a genuine full-monitor foreground app temporarily hides it, and it returns when you leave full screen.
- **Lightweight and stable**: samples every 1.5 s; hardware sensors initialize in the background; widths are reserved per magnitude so numbers do not clip or jitter.
- **Desktop toggle + logon autostart**: `install.ps1` installs to `%LOCALAPPDATA%\TaskbarMeter`, registers a highest-privilege logon task and creates a desktop toggle.
- **Graceful offline fallback**: optional weather chip hides itself when offline and returns when the network is back.

## Install

### Download

Get the latest zip from [Releases](../../releases/latest), extract it and run:

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

The script copies the app to `%LOCALAPPDATA%\TaskbarMeter`, registers a highest-privilege logon task (`TaskbarMeter`), creates a desktop toggle and starts the widget.

Uninstall:

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1 -Uninstall
```

Use `-KeepConfig` to keep your ini, or `-NoAutostart` to skip the logon task.

### Run directly

Double-click `TaskbarMeter.exe`. For temperature and power, right-click the widget → **Restart as administrator**, or just run the installer.

```powershell
TaskbarMeter.exe --toggle     # start elevated, or cleanly stop the running instance
```

> CPU temperature and package power require administrator rights. Without elevation those two chips are hidden instead of showing fake 0°C / 0W values. The current release is not code-signed, so SmartScreen may warn on first launch. Source is fully available for audit or local rebuild.

## Why PawnIO for temperature / power?

Reading CPU temperature and package power requires MSR access, which a normal user-mode process cannot do. TaskbarMeter uses [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) with [PawnIO](https://pawnio.eu/), a Microsoft-signed general-purpose hardware access driver.

- If PawnIO is installed, it is used. If not, the widget degrades gracefully: temperature/power chips are hidden and everything else keeps working.
- Install PawnIO with `winget install -e --id namazso.PawnIO`, or from <https://pawnio.eu/>.
- TaskbarMeter does **not** modify, bundle, install or redistribute PawnIO.

Sensor names are matched for both Intel and AMD:

- Intel: `CPU Package`, `Core Max`, `CPU Cores`
- AMD Ryzen: `Core (Tctl/Tdie)`, `Package`, per-core `Core #N (SMU)` (summed when no package sensor exists)

## Usage

- **Right-click the widget**: data-source status, autostart, reposition, reload config, edit config, restart as administrator, exit.
- **Hover**: detailed values (max core temperature, core power, used/total RAM, up/down rates, disk read/write).
- **Desktop toggle**: `TaskbarMeter.exe --toggle`.

## Configuration

`TaskbarMeter.ini` sits next to the exe (generated on first run). After editing, right-click the widget → **Reload config**, or restart the app.

```ini
[General]
IntervalMs=1500                      ; sampling interval in ms
Chips=temp,mem,power,net,disk        ; any order/subset of: temp mem power cpu net disk weather
HideOnFullscreen=1                   ; 1 = hide only for real full-monitor foreground apps; 0 = always show
ShowLabels=0                         ; 1 = prefix values with single-character Chinese labels

[Thresholds]
TempWarn=75
TempBad=88
MemWarn=75
MemBad=90
PowerWarn=35
PowerBad=55
CpuWarn=70
CpuBad=90

[Colors]
Background=#0B0C0E
Label=#B4BAC4
Normal=#4ADE92
Warn=#FFC53D
Bad=#FF5F56
Unknown=#8A8F98
Neutral=#C7CDD8

[Appearance]
BackAlpha=180        ; capsule background opacity 0-255
FontScale=0.22       ; font size = taskbar height × FontScale (readability floor under high DPI)
PaddingX=5
ChipGap=5
CornerRadius=-1      ; -1 = automatic pill radius
EdgeMargin=6         ; minimum gap from taskbar icons / tray in px
ScanIntervalMs=8000  ; how often to rescan for free taskbar space
```

Optional weather chip: `Chips=temp,mem,power,net,disk,weather`. Data comes from <https://wttr.in> (IP geolocation, no API key). The default configuration makes **no network requests** except optional weather. There is no telemetry or auto-update component.

## Data sources

| Metric | Source | Admin required |
| --- | --- | --- |
| CPU temperature / power | LibreHardwareMonitorLib + PawnIO | Yes |
| Memory | `GlobalMemoryStatusEx` | No |
| CPU usage | `GetSystemTimes` deltas | No |
| Network | `GetIfTable` per-adapter deltas | No |
| Disk throughput | `PhysicalDisk` performance counters | No |
| Weather (optional) | wttr.in | No |

## Command-line options

| Option | Purpose |
| --- | --- |
| none | start the widget; exit if an instance is already running |
| `--toggle` | stop a running instance, or start one (scheduled task if available, otherwise UAC elevation) |
| `--force` | ignore single-instance mutex |
| `--diag` | write diagnostics to `%TEMP%\TaskbarMeter-diag.log` |
| `--selftest` | verify embedded dependencies, result in `%TEMP%\TaskbarMeter-selftest.log` |
| `--shot <path>` | save current rendering to PNG |
| `--preview` | use demo values (with `--shot`) |

## Build from source

Requires only Windows' built-in **.NET Framework 4.x** (`csc.exe`). No Visual Studio, .NET SDK or package manager is needed:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1            # dev build: dist\ (exe + lib)
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Package   # release: release\ (single exe + installer templates)
```

- `src/` — C# 5 source (compiles with the csc that ships with Windows 10)
- `vendor/` — third-party DLLs embedded as resources at build time (see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt))
- `packaging/` — installer and default configuration templates
- `docs/images/` — README screenshots

## Compatibility and limitations

- Tested on Windows 10 (19045) and Windows 11. Targets the primary bottom taskbar; a vertical taskbar falls back to bottom-docked placement.
- Virtual-desktop persistence relies on shell COM interfaces. `PinView` is the primary mechanism; if unavailable, a version-aware fallback tries to move the window to the current desktop. All calls are guarded and never crash the app; failures only appear in `--diag`.
- Fullscreen detection hides only when a real foreground/topmost window covers the whole monitor that owns the taskbar. Special borderless apps that do not cover the monitor stay visible by design; set `HideOnFullscreen=0` to disable hiding completely.
- On some managed/RDP machines Task Scheduler rejects on-demand interactive tasks (`0x800710E0`); the toggle then falls back to UAC elevation. Logon autostart depends on the machine's task-scheduler policy.
- Multi-monitor: only the primary taskbar is used. Optional weather depends on the third-party wttr.in service.

## Credits

- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) — hardware sensors
- [HidSharp](https://github.com/IntergatedCircuits/HidSharp) — HID enumeration
- [PawnIO](https://github.com/namazso/PawnIO) — signed hardware access driver
- [wttr.in](https://github.com/chubin/wttr.in) — optional weather data
- Authors of the .NET runtime assemblies and NuGet dependencies

## License

Project source is released under the [MIT License](LICENSE). Embedded third-party components remain under their own licenses; see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) and [licenses/](licenses/).

Issues, forks and pull requests are welcome.
