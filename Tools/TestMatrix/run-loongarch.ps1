<#
.SYNOPSIS
在 LoongArch64 环境（系统态 QEMU 虚拟机或真机）上运行 NewLife.Imaging 认证套件。

.DESCRIPTION
1. 以可移植方式发布认证程序：本仓库代码全部纯托管，认证程序只引用 ImageSharp，
   因此不需要 linux-loongarch64 运行时包，直接发布 IL 交给目标机的 .NET 运行时即可；
2. 通过 SSH 把发布产物拷到目标机；
3. 执行 info / selftest / manifest，并在给出基线清单时执行 verify；
4. 把 JSON 结果取回本地结果目录。

系统态 QEMU 场景先把虚拟机 22 端口映射到宿主机，例如：
  qemu-system-loongarch64 ... -netdev user,id=n1,hostfwd=tcp::10022-:22 -device virtio-net-pci,netdev=n1
随后用 `-HostName 127.0.0.1 -Port 10022` 调用本脚本；真机直接给地址即可。

.PARAMETER HostName
目标机地址；系统态 QEMU 用 127.0.0.1 配合 -Port。

.PARAMETER Port
SSH 端口，默认 22。

.PARAMETER User
SSH 用户，默认 root。

.PARAMETER RemoteDir
目标机工作目录，默认 /root/test-matrix/imaging。

.PARAMETER Framework
认证程序的发布目标框架，默认 net8.0（LoongArch 社区运行时以 8/9 为主）。

.PARAMETER Baseline
本地基线清单（x64 上运行 `manifest --out manifest.json` 的产物）；给出时执行 verify。

.PARAMETER ResultDir
本地结果目录，默认 .tmp/test-matrix/results/loongarch-<时间戳>。

.PARAMETER SkipBuild
跳过发布，直接部署已有产物。

.PARAMETER DryRun
只打印将要执行的命令，不做任何远端操作。

.EXAMPLE
pwsh Tools/TestMatrix/run-loongarch.ps1 -HostName 127.0.0.1 -Port 10022 -Baseline .tmp/test-matrix/results/x64/manifest.json
#>
[CmdletBinding()]
param(
    [String]$HostName = '',
    [Int32]$Port = 22,
    [String]$User = 'root',
    [String]$RemoteDir = '/root/test-matrix/imaging',
    [String]$Framework = 'net8.0',
    [String]$Baseline = '',
    [String]$ResultDir = '',
    [Switch]$SkipBuild,
    [Switch]$DryRun,
    [Switch]$Vm
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# -Vm：在本机 WSL 里用 QEMU 系统态虚拟机运行，无需外部机器
if ($Vm) {
    $Wrapper = Join-Path $PSScriptRoot 'run-loongarch-vm.ps1'
    & $Wrapper -Framework $Framework -Baseline $Baseline -ResultDir $ResultDir -SkipBuild:$SkipBuild -DryRun:$DryRun
    exit $LASTEXITCODE
}

if (-not $HostName) {
    throw '请给出 -HostName（真机或已装好的 VM），或改用 -Vm 在本机 WSL 自建虚拟机运行'
}

$RepoRoot = [System.IO.Path]::GetFullPath((Split-Path -Parent (Split-Path -Parent $PSScriptRoot)))
$PublishDir = Join-Path $RepoRoot '.tmp/test-matrix/loongarch-publish'
if (-not $ResultDir) {
    $ResultDir = Join-Path $RepoRoot ('.tmp/test-matrix/results/loongarch-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
}
New-Item -ItemType Directory -Path $ResultDir -Force | Out-Null

$Target = "$User@$HostName"
$SshOptions = @('-o', 'BatchMode=yes', '-o', 'StrictHostKeyChecking=accept-new')
# LoongArch 社区运行时多为 9.x，允许跨主版本滚动到 net8.0 目标
$RollForward = 'DOTNET_ROLL_FORWARD=Major'

function Invoke-Remote([String]$Command) {
    if ($DryRun) {
        Write-Host "    ssh -p $Port $Target `"$Command`""
        return
    }
    & ssh -p $Port @SshOptions $Target $Command
    if ($LASTEXITCODE -ne 0) { throw "远端命令失败（退出码 $LASTEXITCODE）：$Command" }
}

function Copy-ToRemote([String]$Source, [String]$Destination, [Switch]$Recursive) {
    if ($DryRun) {
        Write-Host "    scp -P $Port $Source $Target`:$Destination"
        return
    }
    $options = @('-P', "$Port") + $SshOptions
    if ($Recursive) { $options += '-r' }
    & scp @options $Source "$Target`:$Destination"
    if ($LASTEXITCODE -ne 0) { throw "拷贝到目标机失败（退出码 $LASTEXITCODE）：$Source" }
}

function Copy-FromRemote([String]$Source, [String]$Destination) {
    if ($DryRun) {
        Write-Host "    scp -P $Port $Target`:$Source $Destination"
        return
    }
    $options = @('-P', "$Port") + $SshOptions
    & scp @options "$Target`:$Source" $Destination
    if ($LASTEXITCODE -ne 0) { Write-Warning "未能取回 $Source" }
}

Write-Host "==> 发布认证程序（$Framework，可移植 IL）"
if ($SkipBuild) {
    Write-Host '    已跳过'
}
elseif ($DryRun) {
    Write-Host "    dotnet publish Tools/TestMatrix/Imaging.Certification -c Release -f $Framework --self-contained false -o $PublishDir"
}
else {
    if (Test-Path $PublishDir) { Remove-Item $PublishDir -Recurse -Force }
    & dotnet publish (Join-Path $RepoRoot 'Tools/TestMatrix/Imaging.Certification/Imaging.Certification.csproj') `
        -c Release -f $Framework --self-contained false --nologo -o $PublishDir
    if ($LASTEXITCODE -ne 0) { throw "发布失败（退出码 $LASTEXITCODE）" }
}

Write-Host "==> 部署到 $Target`:$RemoteDir"
Invoke-Remote "mkdir -p $RemoteDir"
Copy-ToRemote (Join-Path $PublishDir '*') "$RemoteDir/" -Recursive

Write-Host '==> 确认目标环境'
Invoke-Remote "uname -m; cd $RemoteDir && $RollForward dotnet --info | head -n 12"

Write-Host '==> selftest'
Invoke-Remote "cd $RemoteDir && $RollForward dotnet Imaging.Certification.dll selftest"

Write-Host '==> manifest'
Invoke-Remote "cd $RemoteDir && $RollForward dotnet Imaging.Certification.dll manifest --out manifest.json"
Copy-FromRemote "$RemoteDir/manifest.json" $ResultDir

if ($Baseline) {
    Write-Host "==> verify（基线 $Baseline）"
    if (-not $DryRun -and -not (Test-Path $Baseline)) { throw "基线清单不存在：$Baseline" }
    Copy-ToRemote ([System.IO.Path]::GetFullPath($Baseline)) "$RemoteDir/baseline.json"
    Invoke-Remote "cd $RemoteDir && $RollForward dotnet Imaging.Certification.dll verify --baseline baseline.json --current manifest.json"
}
else {
    Write-Host '==> 未提供 -Baseline，跳过 verify；跨平台对比可稍后用 manifest.json 与本机清单执行'
}

Write-Host ''
Write-Host "LoongArch64 认证完成，结果目录：$ResultDir"
Write-Host '跨平台一致性：把 manifest.json 与 x64/arm64 的清单逐项比对（Doc/功能与兼容性测试.md §2.7）'
