# TaskbarMeter 安装 / 卸载脚本
#
#   安装（复制 + 开机自启 + 桌面开关）：  powershell -ExecutionPolicy Bypass -File .\install.ps1
#   只复制不注册自启：                    powershell -ExecutionPolicy Bypass -File .\install.ps1 -NoAutostart
#   卸载：                                powershell -ExecutionPolicy Bypass -File .\install.ps1 -Uninstall
param(
    [switch]$NoAutostart,
    [switch]$Uninstall,
    [switch]$KeepConfig
)

$ErrorActionPreference = 'Stop'
$source = Split-Path -Parent $MyInvocation.MyCommand.Path
$target = Join-Path $env:LOCALAPPDATA 'TaskbarMeter'
$taskName = 'TaskbarMeter'
$exe = Join-Path $target 'TaskbarMeter.exe'
$desktop = [Environment]::GetFolderPath('Desktop')
$shortcut = Join-Path $desktop '任务栏监控开关.lnk'

function Test-Admin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    return (New-Object Security.Principal.WindowsPrincipal($id)).IsInRole(
        [Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Stop-Running {
    # 用标志文件让已运行的实例自行退出（比 taskkill 干净，也不受提权影响）
    $flag = Join-Path $env:TEMP 'TaskbarMeter.quit'
    Set-Content -Path $flag -Value '1' -Encoding ASCII
    Start-Sleep -Seconds 2
    Get-Process TaskbarMeter -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Remove-Item $flag -Force -ErrorAction SilentlyContinue
}

function New-DesktopSwitch {
    try {
        $ws = New-Object -ComObject WScript.Shell
        $lnk = $ws.CreateShortcut($shortcut)
        $lnk.TargetPath = $exe
        $lnk.Arguments = '--toggle'
        $lnk.WorkingDirectory = $target
        $lnk.IconLocation = "$exe,0"
        $lnk.Description = '打开 / 关闭任务栏监控（会自动提权）'
        $lnk.WindowStyle = 7
        $lnk.Save()
        Write-Host "已创建桌面开关: $shortcut"
    } catch {
        Write-Host "创建桌面快捷方式失败: $($_.Exception.Message)"
    }
}

function Register-Autostart {
    # 原设计：schtasks /Create /TN TaskbarMeter /TR "\"exe\"" /SC ONLOGON /RL HIGHEST /F
    # 注意：PowerShell 5.1 把整串参数当字符串传给原生 exe 时会当成单个参数，导致
    # “Invalid argument/option”，必须用数组逐个传参。
    $createArgs = @('/Create', '/TN', $taskName, '/TR', ('"' + $exe + '"'),
                    '/SC', 'ONLOGON', '/RL', 'HIGHEST', '/F')
    $out = & schtasks.exe @createArgs 2>&1
    if ($LASTEXITCODE -ne 0) {
        Write-Host '注册开机自启失败：'
        Write-Host $out
        return $false
    }
    Write-Host '已注册开机自启（最高权限，无 UAC 弹窗）。'

    # schtasks 默认“使用电池时不启动/切换到电池时停止”，并且默认有 72 小时运行上限；
    # 对笔记本和需要常驻的挂件不合适，用系统自带 ScheduledTasks 模块补充设置。
    try {
        Import-Module ScheduledTasks -ErrorAction Stop
        $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
            -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -StartWhenAvailable
        Set-ScheduledTask -TaskName $taskName -Settings $settings -ErrorAction Stop | Out-Null
        Write-Host '已设置计划任务：允许电池供电启动、不限制运行时长。'
    } catch {
        Write-Host ("提示：未能调整计划任务高级设置（不影响基本自启）: " + $_.Exception.Message)
    }
    return $true
}

if ($Uninstall) {
    Write-Host '正在卸载 TaskbarMeter...'
    Stop-Running
    if (Test-Path $shortcut) { Remove-Item $shortcut -Force -ErrorAction SilentlyContinue }
    & schtasks.exe /Delete /TN $taskName /F 2>&1 | Out-Null
    if (Test-Path $target) {
        if ($KeepConfig -and (Test-Path (Join-Path $target 'TaskbarMeter.ini'))) {
            Copy-Item (Join-Path $target 'TaskbarMeter.ini') (Join-Path $source 'TaskbarMeter.ini') -Force
        }
        Remove-Item $target -Recurse -Force
    }
    Write-Host '已卸载（桌面开关、计划任务、安装目录都已清理）。'
    Write-Host '注意: PawnIO 驱动未删除，如需移除请到“设置 → 应用”卸载 PawnIO。'
    return
}

if (-not (Test-Path (Join-Path $source 'TaskbarMeter.exe'))) {
    throw "找不到 TaskbarMeter.exe，请在本脚本所在目录运行。"
}

Write-Host "安装到: $target"
Stop-Running

New-Item -ItemType Directory -Force -Path $target | Out-Null
Copy-Item (Join-Path $source 'TaskbarMeter.exe') $target -Force
if (Test-Path (Join-Path $source 'lib')) {
    New-Item -ItemType Directory -Force -Path (Join-Path $target 'lib') | Out-Null
    Copy-Item (Join-Path $source 'lib\*.dll') (Join-Path $target 'lib') -Force
}
# 配置只在不存在时复制，避免覆盖你自己的设置
if (-not (Test-Path (Join-Path $target 'TaskbarMeter.ini'))) {
    Copy-Item (Join-Path $source 'TaskbarMeter.ini') $target -Force -ErrorAction SilentlyContinue
}

if (-not $NoAutostart) {
    if (-not (Test-Admin)) {
        Write-Host '需要管理员权限才能注册“开机自启”，请以管理员身份重新运行；'
        Write-Host '也可以稍后在挂件上右键 → “开机自启动”。'
    } else {
        Register-Autostart | Out-Null
    }
}

New-DesktopSwitch

Write-Host '启动挂件...'
if (Test-Admin) {
    Start-Process -FilePath $exe
} else {
    Start-Process -FilePath $exe -Verb RunAs -ErrorAction SilentlyContinue
}
Write-Host ''
Write-Host '完成。以后用桌面上的「任务栏监控开关」就能一键打开/关闭。'
