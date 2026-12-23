# TaskbarMeter

[简体中文](README.md) | [English](README.en.md)

**一个常驻 Windows 任务栏的轻量实时监控小挂件。**

在任务栏托盘左侧显示一枚半透明胶囊：CPU 温度、内存占用、CPU 功率、实时网速（↑/↓）和磁盘读写（R/W），用绿 / 黄 / 红区分正常、注意、异常。

![TaskbarMeter](docs/images/banner.png)

![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4?logo=windows&logoColor=white)
![C#](https://img.shields.io/badge/C%23-.NET%20Framework%204.x-512BD4?logo=dotnet&logoColor=white)
![License](https://img.shields.io/github/license/QGuo2020/TaskbarMeter)

## 效果截图

都是实机任务栏截图：

| 实时监控（5 项） | 高温提醒（阈值变色） |
| --- | --- |
| ![实时监控](docs/images/widget-live.png) | ![高温提醒](docs/images/widget-warning.png) |

| 切到另一个虚拟桌面后仍常驻 | 高分辨率实际效果 |
| --- | --- |
| ![虚拟桌面常驻](docs/images/widget-virtual-desktop.png) | ![高清截图](docs/images/widget-hd.png) |

## 特性

- **单文件 exe，约 2.8 MB**：运行库全部嵌入，不需要安装 .NET，也不需要额外的 `lib` 目录。
- **真的在任务栏里**：无边框、置顶、逐像素透明的胶囊，自动扫描并停靠在托盘左侧空位，不挡天气、图标和时钟。
- **5 项指标**：CPU 温度、CPU 功率、内存占用、上传/下载网速、磁盘读写速率。
- **颜色阈值**：绿 = 正常，黄 = 注意，红 = 异常；网速、磁盘为中性灰白色。
- **常驻所有虚拟桌面**：启动后把挂件固定到所有虚拟桌面，`Win+Ctrl+←/→` 切桌面不会消失；Win10 / Win11 均已实测。
- **不会被普通浮层误隐藏**：普通窗口最大化、失焦、鼠标移开、输入法切换浮层、任务栏提示都不会让挂件消失；只有真正铺满显示器的全屏应用在前台时临时让路，退出全屏自动恢复。
- **轻量、稳定**：每 1.5 秒采样一次；硬件传感器在后台初始化；窗口宽度按数量级预留，数值变化不抖动、不裁切。
- **桌面开关 + 登录自启**：安装脚本注册「登录时以最高权限运行」的计划任务，桌面生成「任务栏监控开关」，一键开 / 关。
- **断网降级**：启用天气且网络不可用时，天气项自动隐藏，只保留本机指标，网络恢复后自动回来。

## 安装

### 下载发布包（推荐）

到 [Releases](../../releases/latest) 下载最新 zip，解压后运行：

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

安装脚本会：

1. 复制程序到 `%LOCALAPPDATA%\TaskbarMeter`
2. 注册登录时最高权限运行的计划任务 `TaskbarMeter`（开机自启且不再弹 UAC）
3. 在桌面创建「任务栏监控开关」快捷方式
4. 立即启动挂件

卸载：

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1 -Uninstall
```

想保留配置再加 `-KeepConfig`；只想复制文件不注册自启可用 `-NoAutostart`。

### 直接运行

双击 `TaskbarMeter.exe` 即可（需要温度 / 功率时请右键挂件 → **以管理员身份重启**，或直接运行安装脚本）。命令行：

```powershell
TaskbarMeter.exe --toggle     # 没运行就提权启动，在运行就干净退出
```

> 温度、功率需要管理员权限。非提权运行时这两项自动隐藏，不会显示假的 0°C / 0W。

> 本项目暂未做代码签名，首次运行可能出现 SmartScreen 提示。源码完全公开，可自行审计或从源码构建。

## 温度 / 功率为什么要 PawnIO

读取 CPU 温度、功率需要访问 MSR，普通用户态程序做不到。本项目使用
[LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) +
[PawnIO](https://pawnio.eu/)（微软签名的通用硬件访问驱动）读取传感器。

- 已装 PawnIO 则直接使用；未装时挂件自动降级（隐藏温度 / 功率，其余正常，不报错）。
- 安装 PawnIO：`winget install -e --id namazso.PawnIO`，或到 <https://pawnio.eu/> 下载。
- 本项目**不修改、不捆绑、不分发** PawnIO，也不安装驱动。

传感器兼容 Intel 与 AMD：

- Intel：`CPU Package` / `Core Max` / `CPU Cores`
- AMD Ryzen：`Core (Tctl/Tdie)` / `Package` / `Core #N (SMU)`；没有 `Package` 时对每核心功率求和兜底

## 交互

- **右键挂件**：数据源状态 / 开机自启 / 重新定位 / 重新加载配置 / 编辑配置 / 以管理员身份重启 / 退出
- **悬停**：查看详细数值（核心最高温度、核心功率、已用 / 总内存、上下行、读写速率）
- **桌面开关**：`TaskbarMeter.exe --toggle`

## 配置

配置文件 `TaskbarMeter.ini` 与 exe 同目录（首次运行自动生成）。修改后在挂件右键选「重新加载配置」，或重启程序。

```ini
[General]
IntervalMs=1500                      ; 采样间隔（毫秒）
Chips=temp,mem,power,net,disk        ; 显示哪些指标，可删减/排序
                                     ; temp mem power cpu net disk weather
HideOnFullscreen=1                   ; 1 = 真正的全屏应用前台时临时隐藏；0 = 始终显示
ShowLabels=0                         ; 1 = 数值前加「温/存/功」单字标签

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
BackAlpha=180        ; 胶囊底色不透明度 0~255，越小越通透
FontScale=0.22       ; 字号 = 任务栏高度 × 该系数（高 DPI 下有易读下限）
PaddingX=5
ChipGap=5
CornerRadius=-1      ; -1 = 自动胶囊圆角
EdgeMargin=6         ; 与托盘 / 任务栏图标的最小间距（像素）
ScanIntervalMs=8000  ; 重新寻找任务栏空位的间隔
```

可选天气项：`Chips=temp,mem,power,net,disk,weather`。数据来自 <https://wttr.in>（按 IP 定位，无需 API key），失败或断网自动隐藏。

## 数据来源

| 指标 | 来源 | 需要提权 |
| --- | --- | --- |
| CPU 温度 / 功率 | LibreHardwareMonitorLib + PawnIO | 是 |
| 内存 | `GlobalMemoryStatusEx` | 否 |
| CPU 使用率 | `GetSystemTimes` 差值 | 否 |
| 网速 | `GetIfTable`（按网卡索引差分） | 否 |
| 磁盘读写 | 性能计数器 `PhysicalDisk` | 否 |
| 天气 | wttr.in | 否 |

## 命令行参数

| 参数 | 作用 |
| --- | --- |
| 无 | 启动挂件，已有实例则退出 |
| `--toggle` | 开关：在跑就关，没跑就启动（优先计划任务提权，无任务时回退 UAC） |
| `--force` | 忽略单实例限制，强制启动新实例 |
| `--diag` | 写诊断日志到 `%TEMP%\TaskbarMeter-diag.log` |
| `--selftest` | 自检内嵌依赖，结果写 `%TEMP%\TaskbarMeter-selftest.log` |
| `--shot <path>` | 把当前渲染结果保存为 PNG（调试 / 生成预览用） |
| `--preview` | 预览模式：用演示数值渲染（配合 `--shot`） |

## 从源码构建

只需要 Windows 自带的 **.NET Framework 4.x**（`csc.exe`），不需要安装 Visual Studio、.NET SDK 或任何包管理器：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1            # 开发构建：dist\（exe + lib）
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Package   # 发布打包：release\（单个 exe + 安装文件）
```

- `src/`：C# 源码（C# 5 语法，兼容 Windows 10 自带的 csc）
- `vendor/`：构建时嵌入 exe 的第三方 DLL（来源与许可见 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)）
- `packaging/`：安装脚本、默认配置等发布模板
- `docs/images/`：README 截图

发布包目录结构：`TaskbarMeter.exe`、`install.ps1`、`TaskbarMeter.ini`、`README.md`、`THIRD-PARTY-NOTICES.txt`。

## 兼容性与已知限制

- **系统**：Windows 10（19045）/ Windows 11 均已实机验证；面向底部主任务栏，竖排任务栏会退化为贴底显示。
- **虚拟桌面常驻**：使用外壳的 `IVirtualDesktopPinnedApps.PinView`（与 Task View「在所有桌面上显示此窗口」同一机制）。若系统版本不支持固定，会按版本探测内部桌面接口尝试跟随；所有调用均有容错，失败只写 `--diag` 日志，不崩溃。
- **全屏判定**：只在真正覆盖整个显示器的全屏应用前台时隐藏。若某个特殊应用以非标准方式全屏但未覆盖整个显示器，会按「常驻」策略保持可见；可设 `HideOnFullscreen=0` 完全关闭隐藏。
- **计划任务**：个别受管控 / RDP 环境的 Task Scheduler 会拒绝交互式按需启动（`0x800710E0`），此时桌面开关会自动回退 UAC 提权启动；注销重登后的自启需按实际环境验证。
- **多显示器**：只停靠主任务栏；副屏全屏不会误隐藏主任务栏挂件。
- **天气**：使用第三方免费接口 wttr.in，可用性取决于网络环境。

## 致谢

- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) — 硬件传感器读取
- [HidSharp](https://github.com/IntergatedCircuits/HidSharp) — HID 设备枚举
- [PawnIO](https://github.com/namazso/PawnIO) — 签名硬件访问驱动
- [wttr.in](https://github.com/chubin/wttr.in) — 天气数据
- .NET 运行时相关程序集与 NuGet 依赖的作者

## 许可

本项目自有源码以 [MIT License](LICENSE) 开源。内嵌的第三方组件仍受各自许可约束，详见 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) 和 [licenses/](licenses/)。

欢迎 Issue、Fork 和 PR。
