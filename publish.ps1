# 发布脚本：把 GUI + CLI 发布成一个可直接拷给别人的目录
# 用法： .\publish.ps1                  -> 输出到 dist\
#        .\publish.ps1 -Out D:\release  -> 指定输出目录
param(
    [string]$Out = "dist",
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

if (-not (Test-Path $Out)) { New-Item -ItemType Directory -Path $Out -Force | Out-Null }
$Out = (Resolve-Path $Out).Path

Write-Host "发布 GUI -> $Out" -ForegroundColor Cyan
dotnet publish "src\CsConvert.Gui\CsConvert.Gui.csproj" -c $Configuration -o $Out | Out-Host

Write-Host "发布 CLI -> $Out" -ForegroundColor Cyan
dotnet publish "src\CsConvert.Cli\CsConvert.Cli.csproj" -c $Configuration -o $Out | Out-Host

# 文档
$docs = @("使用说明.html", "风险提示.html", "快速上手.txt", "screenshot-main.png")
foreach ($d in $docs) {
    $src = Join-Path "docs" $d
    if (Test-Path $src) { Copy-Item $src $Out -Force }
}

# 样例
if (Test-Path "samples") {
    $dst = Join-Path $Out "samples"
    New-Item -ItemType Directory -Path $dst -Force | Out-Null
    Get-ChildItem "samples" -Directory | ForEach-Object {
        $target = Join-Path $dst $_.Name
        New-Item -ItemType Directory -Path $target -Force | Out-Null
        Get-ChildItem $_.FullName -File | Copy-Item -Destination $target -Force
        Get-ChildItem $_.FullName -Directory | Where-Object { $_.Name -notin @("bin", "obj") } | ForEach-Object {
            Copy-Item $_.FullName -Destination $target -Recurse -Force
        }
    }
}

Copy-Item "README.md" $Out -Force

# 启动脚本（检测 .NET 4.8）
$bat = @'
@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"
set "REL="
for /f "tokens=3" %%v in ('reg query "HKLM\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" /v Release 2^>nul ^| find "Release"') do set "REL=%%v"
if "%REL%"=="" goto need48
if %REL% LSS 528040 goto need48
start "" "CsConvertGui.exe"
exit /b 0
:need48
echo.
echo  [!] 未检测到 .NET Framework 4.8，CSharpConvert 需要它才能运行。
echo      Windows 10 1903 以上 / Windows 11 一般自带；Windows 7 SP1 需要手动安装。
echo      即将打开官方下载页，安装完成后重新双击本文件即可。
echo.
pause
start "" "https://dotnet.microsoft.com/download/dotnet-framework/net48"
exit /b 1
'@
$batPath = Join-Path $Out "启动.bat"
[System.IO.File]::WriteAllText($batPath, $bat, (New-Object System.Text.UTF8Encoding($false)))

$stats = Get-ChildItem $Out -Recurse -File | Measure-Object -Property Length -Sum
Write-Host ("完成：{0} 个文件，{1:N1} MB -> {2}" -f $stats.Count, ($stats.Sum / 1MB), $Out) -ForegroundColor Green