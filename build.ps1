# Build TaskbarMeter with the .NET Framework compiler that ships with Windows.
# No Visual Studio / .NET SDK required.
#
#   .\build.ps1            开发构建：dist\ 里包含 exe + lib 目录
#   .\build.ps1 -Package   发布打包：release\ 里只有一个自包含 exe（依赖已嵌入）
param(
    [switch]$NoIcon,
    [switch]$Package
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $root 'src'
$dist = Join-Path $root 'dist'
$libDir = Join-Path $dist 'lib'
$packaging = Join-Path $root 'packaging'
$vendor = Join-Path $root 'vendor'

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw 'csc.exe not found (.NET Framework 4.x required)' }

New-Item -ItemType Directory -Force -Path $dist | Out-Null
New-Item -ItemType Directory -Force -Path $libDir | Out-Null

$sources = @(Get-ChildItem (Join-Path $src '*.cs') | ForEach-Object { $_.FullName })
$out = Join-Path $dist 'TaskbarMeter.exe'

$cscArgs = @()
$cscArgs += '/nologo'
$cscArgs += '/target:winexe'
$cscArgs += '/platform:anycpu'
$cscArgs += '/optimize+'
$cscArgs += '/codepage:65001'
$cscArgs += ('/out:' + $out)
$cscArgs += '/main:TaskbarMeter.Program'
$cscArgs += '/r:System.dll'
$cscArgs += '/r:System.Core.dll'
$cscArgs += '/r:System.Drawing.dll'
$cscArgs += '/r:System.Windows.Forms.dll'

$icon = Join-Path $src 'app.ico'
if (-not $NoIcon -and (Test-Path $icon)) { $cscArgs += ('/win32icon:' + $icon) }

$manifest = Join-Path $src 'app.manifest'
if (Test-Path $manifest) { $cscArgs += ('/win32manifest:' + $manifest) }

# 把运行库作为嵌入资源打进 exe，这样单文件也能读温度
if (Test-Path $vendor) {
    Get-ChildItem (Join-Path $vendor '*.dll') | ForEach-Object {
        $cscArgs += ('/resource:' + $_.FullName + ',TaskbarMeter.Libs.' + $_.Name)
    }
}

$cscArgs += $sources

& $csc $cscArgs
if ($LASTEXITCODE -ne 0) { throw ('compile failed, exit ' + $LASTEXITCODE) }

# 开发构建同时放一份 lib 目录（存在时优先用 lib，便于替换调试）
if (Test-Path $vendor) {
    Get-ChildItem (Join-Path $vendor '*.dll') | Copy-Item -Destination $libDir -Force
}

$exe = Get-Item $out
Write-Host ('built: ' + $exe.FullName + '  (' + [math]::Round($exe.Length / 1KB) + ' KB)')

if ($Package) {
    $release = Join-Path $root 'release'
    if (Test-Path $release) { Remove-Item $release -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $release | Out-Null

    Copy-Item $out $release -Force
    foreach ($f in @('install.ps1', 'README.md', 'THIRD-PARTY-NOTICES.txt', 'preview.png', 'TaskbarMeter.ini')) {
        # 发布模板（install.ps1、默认 ini）取自 packaging；根目录 README / 第三方声明优先
        $p = Join-Path $root $f
        if (-not (Test-Path $p)) { $p = Join-Path $packaging $f }
        if (Test-Path $p) { Copy-Item $p $release -Force }
    }
    # Include project + third-party license texts in the distributable package.
    foreach ($f in @('LICENSE')) {
        $p = Join-Path $root $f
        if (Test-Path $p) { Copy-Item $p $release -Force }
    }
    $licenses = Join-Path $root 'licenses'
    if (Test-Path $licenses) { Copy-Item $licenses (Join-Path $release 'licenses') -Recurse -Force }
    # 单文件发布不需要 lib 目录
    Write-Host ''
    Write-Host 'packaged: release\'
    Get-ChildItem $release | ForEach-Object {
        Write-Host ('  ' + $_.Name + '  (' + [math]::Round($_.Length / 1KB) + ' KB)')
    }
}
