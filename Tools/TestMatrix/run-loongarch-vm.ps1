<#
.SYNOPSIS
在本机 WSL 里用 QEMU 系统态虚拟机运行 NewLife.Imaging 的 LoongArch64 认证。

.DESCRIPTION
1. 以可移植 IL 发布认证程序（不需要 linux-loongarch64 原生资产）；
2. 调用 WSL 里的 Tools/TestMatrix/run-loongarch-vm.sh：注入载荷、启动 QEMU、取回结果；
3. 生成 x64 基线清单（若不存在）并与 LoongArch 结果做 verify 对比。

前置条件（脚本会检查并提示）：
- WSL 可用（默认 Ubuntu-24.04）；
- QEMU ≥ 9.0 的 qemu-system-loongarch64（系统包 8.2 不支持 LoongArch pflash，需源码编译 10.x）；
- qemu-efi-loongarch64 固件、Debian loong64 根磁盘与 ESP 引导镜像。

首次搭建基础环境的完整步骤见 Doc/功能与兼容性测试.md §2.7。

.PARAMETER Framework
认证程序发布目标框架，默认 net8.0（LoongArch 运行时 9.x 用 DOTNET_ROLL_FORWARD=Major 运行）。

.PARAMETER Baseline
x64 基线清单；默认 .tmp/test-matrix/results/x64-manifest.json，缺失时自动生成。

.PARAMETER ResultDir
结果目录，默认 .tmp/test-matrix/results/loongarch-vm-<时间戳>。

.PARAMETER Distro
WSL 发行版，默认 Ubuntu-24.04。

.PARAMETER Timeout
QEMU 运行超时（秒），默认 1800。

.PARAMETER DryRun
只打印将要执行的命令。

.EXAMPLE
pwsh Tools/TestMatrix/run-loongarch-vm.ps1
#>
[CmdletBinding()]
param(
    [String]$Framework = 'net8.0',
    [String]$Baseline = '',
    [String]$ResultDir = '',
    [String]$Distro = 'Ubuntu-24.04',
    [Int32]$Timeout = 1800,
    [Switch]$SkipBuild,
    [Switch]$DryRun
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$RepoRoot = [System.IO.Path]::GetFullPath((Split-Path -Parent (Split-Path -Parent $PSScriptRoot)))
$PublishDir = Join-Path $RepoRoot '.tmp/test-matrix/loongarch-publish'
if (-not $ResultDir) {
    $ResultDir = Join-Path $RepoRoot ('.tmp/test-matrix/results/loongarch-vm-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
}
New-Item -ItemType Directory -Path $ResultDir -Force | Out-Null
if (-not $Baseline) {
    $Baseline = Join-Path $RepoRoot '.tmp/test-matrix/results/x64-manifest.json'
}

function Invoke-Wsl([String]$Command) {
    if ($DryRun) {
        Write-Host "    wsl -d $Distro -u root bash -lc `"$Command`""
        return
    }
    & wsl -d $Distro -u root bash -lc $Command
    if ($LASTEXITCODE -ne 0) { throw "WSL 命令失败（退出码 $LASTEXITCODE）：$Command" }
}

function ConvertTo-WslPath([String]$Path) {
    $full = [System.IO.Path]::GetFullPath($Path)
    if ($DryRun) {
        # 与 wslpath -a 一致：C:\x\y → /mnt/c/x/y
        if ($full -match '^([A-Za-z]):\\?(.*)$') {
            $drive = $Matches[1].ToLowerInvariant()
            $rest = $Matches[2].Replace('\', '/')

            return "/mnt/$drive/$rest"
        }

        return $full.Replace('\', '/')
    }

    $converted = & wsl -d $Distro wslpath -a ($full.Replace('\', '/'))
    if ($LASTEXITCODE -ne 0) { throw "wslpath 转换失败：$full" }

    return $converted.Trim()
}

# 1. 发布认证程序
if (-not $SkipBuild) {
    Write-Host "==> 发布认证程序（$Framework，可移植 IL）"
    if ($DryRun) {
        Write-Host "    dotnet publish Tools/TestMatrix/Imaging.Certification -c Release -f $Framework --self-contained false -o $PublishDir"
    }
    else {
        if (Test-Path $PublishDir) { Remove-Item $PublishDir -Recurse -Force }
        & dotnet publish (Join-Path $RepoRoot 'Tools/TestMatrix/Imaging.Certification/Imaging.Certification.csproj') `
            -c Release -f $Framework --self-contained false --nologo -o $PublishDir
        if ($LASTEXITCODE -ne 0) { throw "发布失败（退出码 $LASTEXITCODE）" }
    }
}

# 2. 在 WSL 里跑 QEMU
$scriptPath = ConvertTo-WslPath (Join-Path $PSScriptRoot 'run-loongarch-vm.sh')
$payload = ConvertTo-WslPath $PublishDir
$out = ConvertTo-WslPath $ResultDir
Write-Host '==> 依赖检查'
Invoke-Wsl "bash $scriptPath --check"

Write-Host '==> 注入载荷并启动 QEMU 虚拟机'
Invoke-Wsl "cd $(ConvertTo-WslPath $RepoRoot) && bash $scriptPath --payload $payload --out $out --timeout $Timeout"

if ($DryRun) {
    Write-Host ''
    Write-Host '（DryRun：跳过基线生成与 verify）'
    exit 0
}

# 3. 与 x64 基线对比
if (-not (Test-Path $Baseline)) {
    Write-Host "==> 生成 x64 基线清单：$Baseline"
    & dotnet run -c Release -f net10.0 --project (Join-Path $RepoRoot 'Tools/TestMatrix/Imaging.Certification/Imaging.Certification.csproj') -- manifest --out $Baseline
    if ($LASTEXITCODE -ne 0) { throw "基线清单生成失败（退出码 $LASTEXITCODE）" }
}

$current = $null
foreach ($name in 'manifest.json', 'cert-manifest.json') {
    $candidate = Join-Path $ResultDir $name
    if (Test-Path $candidate) { $current = $candidate; break }
}
if (-not $current) { throw "结果目录里没有 manifest.json：$ResultDir" }

Write-Host '==> 与 x64 基线对比（解码像素必须一致）'
& dotnet run -c Release -f net10.0 --project (Join-Path $RepoRoot 'Tools/TestMatrix/Imaging.Certification/Imaging.Certification.csproj') -- verify --baseline $Baseline --current $current
$verifyCode = $LASTEXITCODE

Write-Host ''
Write-Host "结果目录：$ResultDir"
Write-Host "基线：$Baseline"
exit $verifyCode
