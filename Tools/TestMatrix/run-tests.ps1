<#
.SYNOPSIS
NewLife.Imaging 功能与兼容性测试矩阵执行器。

.DESCRIPTION
在 machines.json 描述的本机、WSL 与 SSH Linux 机器上：
1. 探测 OS/架构/磁盘/.NET/工具；
2. 普通机器安装 .NET SDK 10 与运行时 8 到 /root/.dotnet（不改系统包）；
3. A4/A6 等 `runtimeOnly` 机器不装 SDK，改用预构建测试包 + Imaging.XunitRunner；
4. 部署工作区源码、认证程序与兼容测试程序；
5. 运行全量 xUnit、认证 selftest/manifest、多竞品 compat、SIMD 回退与 GPU 加速；
6. 收集结果、生成汇总并做跨平台 manifest 对比。

.PARAMETER Machines
只运行指定机器（名称匹配 machines.json）。

.PARAMETER Suite
all / probe / full / cert / compat / simd / gpu；AOT 请使用 run-aot.ps1。

.PARAMETER ResultDir
结果目录，默认 .tmp/test-matrix/results/<timestamp>。

.PARAMETER SkipBuild
跳过构建与打包。

.PARAMETER SkipDeploy
跳过部署（目标机保留上次内容）。

.PARAMETER SkipInstall
跳过 .NET 安装。

.PARAMETER KeepRemote
保留远端工作目录，默认保留以便排查；设置为 false 时清理。
#>
[CmdletBinding()]
param(
    [String[]]$Machines = @(),
    [ValidateSet('all', 'probe', 'full', 'cert', 'compat', 'simd', 'gpu')]
    [String]$Suite = 'all',
    [String]$ResultDir = '',
    [Switch]$SkipBuild,
    [Switch]$SkipDeploy,
    [Switch]$SkipInstall,
    [Boolean]$KeepRemote = $true
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$RepoRoot = [System.IO.Path]::GetFullPath((Split-Path -Parent (Split-Path -Parent $PSScriptRoot)))
$TestRoot = Join-Path $RepoRoot '.tmp/test-matrix'
$ArtifactRoot = Join-Path $TestRoot 'artifacts'
$PackRoot = Join-Path $TestRoot 'pack'
$RemoteRoot = Join-Path $TestRoot 'remote'
if (-not $ResultDir) { $ResultDir = Join-Path $TestRoot ("results/" + (Get-Date -Format 'yyyyMMdd-HHmmss')) }
$ResultDir = [System.IO.Path]::GetFullPath($ResultDir)

foreach ($dir in $ArtifactRoot, $PackRoot, $RemoteRoot, $ResultDir) {
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
}

$ConfigPath = Join-Path $PSScriptRoot 'machines.json'
$Config = Get-Content $ConfigPath -Raw | ConvertFrom-Json
$AllMachines = @($Config.machines | Where-Object { -not $_.PSObject.Properties['enabled'] -or $_.enabled -ne $false })
if ($Machines.Count -gt 0) {
    $AllMachines = @($AllMachines | Where-Object { $Machines -contains $_.name })
    if ($AllMachines.Count -eq 0) { throw "没有匹配的机器：$($Machines -join ', ')" }
}

$Summary = @()
$GitCommit = 'unknown'
try { $GitCommit = (& git -C $RepoRoot rev-parse --short HEAD 2>$null) } catch { }

function Write-Step([String]$message) {
    Write-Host ''
    Write-Host "==> $message" -ForegroundColor Cyan
}

function Get-MachineLabel([Object]$machine) {
    return "$($machine.name) [$($machine.kind)/$($machine.rid)]"
}

function Invoke-Native([String]$file, [String[]]$arguments, [String]$workingDirectory = $RepoRoot) {
    Push-Location $workingDirectory
    try {
        $output = & $file @arguments 2>&1
        $code = $LASTEXITCODE
        return [pscustomobject]@{ Code = $code; Output = ($output -join "`n") }
    }
    finally {
        Pop-Location
    }
}

function Convert-ToWslPath([String]$path) {
    $full = [System.IO.Path]::GetFullPath($path)
    if ($full -match '^([A-Za-z]):\\(.*)$') {
        return "/mnt/$($Matches[1].ToLowerInvariant())/$($Matches[2].Replace('\', '/'))"
    }

    return $full.Replace('\', '/')
}

function Invoke-MachineBash([Object]$machine, [String[]]$lines, [Switch]$AllowFail) {
    $script = ($lines -join "`n") -replace "`r`n", "`n"
    switch ($machine.kind) {
        'wsl' {
            $result = Invoke-Native 'wsl' @('-e', 'bash', '-lc', $script)
        }
        'wsl-qemu' {
            $result = Invoke-Native 'wsl' @('-e', 'bash', '-lc', $script)
        }
        'ssh' {
            $result = Invoke-Native 'ssh' @('-o', 'BatchMode=yes', '-o', 'ConnectTimeout=15', $machine.host, $script)
        }
        default {
            throw "不支持的 Linux 机器类型：$($machine.kind)"
        }
    }

    if ($result.Code -ne 0 -and -not $AllowFail) {
        throw "命令失败（$($machine.name), exit $($result.Code)）：`n$($result.Output)"
    }

    return $result
}

function Invoke-Windows([String]$script, [Switch]$AllowFail) {
    $result = Invoke-Native 'powershell' @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command', $script)
    if ($result.Code -ne 0 -and -not $AllowFail) {
        throw "Windows 命令失败（exit $($result.Code)）：`n$($result.Output)"
    }

    return $result
}

function Copy-ToMachine([Object]$machine, [String]$localPath, [String]$remotePath) {
    switch ($machine.kind) {
        'wsl' {
            $wslPath = Convert-ToWslPath $localPath
            Invoke-MachineBash $machine @(
                "mkdir -p '$(Split-Path -Parent $remotePath)'",
                "cp '$wslPath' '$remotePath'"
            ) | Out-Null
        }
        'wsl-qemu' {
            $wslPath = Convert-ToWslPath $localPath
            Invoke-MachineBash $machine @(
                "mkdir -p '$(Split-Path -Parent $remotePath)'",
                "cp '$wslPath' '$remotePath'"
            ) | Out-Null
        }
        'ssh' {
            $result = Invoke-Native 'scp' @('-q', $localPath, "$($machine.host):$remotePath")
            if ($result.Code -ne 0) { throw "scp 失败：$localPath -> $($machine.host):$remotePath`n$($result.Output)" }
        }
        default {
            Copy-Item -LiteralPath $localPath -Destination $remotePath -Force
        }
    }
}

function Copy-FromMachine([Object]$machine, [String]$remotePath, [String]$localPath) {
    $parent = Split-Path -Parent $localPath
    if ($parent) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
    if (Test-Path $localPath) { Remove-Item -LiteralPath $localPath -Recurse -Force }

    switch ($machine.kind) {
        'wsl' {
            $wslPath = Convert-ToWslPath $localPath
            Invoke-MachineBash $machine @("cp -r '$remotePath' '$wslPath'") | Out-Null
        }
        'wsl-qemu' {
            $wslPath = Convert-ToWslPath $localPath
            Invoke-MachineBash $machine @("cp -r '$remotePath' '$wslPath'") | Out-Null
        }
        'ssh' {
            $result = Invoke-Native 'scp' @('-q', '-r', "$($machine.host):$remotePath", $localPath)
            if ($result.Code -ne 0) { throw "scp 下载失败：$($machine.host):$remotePath`n$($result.Output)" }
        }
        default {
            Copy-Item -LiteralPath $remotePath -Destination $localPath -Recurse -Force
        }
    }
}

function Probe-Machine([Object]$machine) {
    $label = Get-MachineLabel $machine
    Write-Step "探测 $label"

    if ($machine.kind -eq 'windows') {
        $result = Invoke-Windows @'
$os = Get-CimInstance Win32_OperatingSystem
[pscustomobject]@{
  arch = $env:PROCESSOR_ARCHITECTURE
  os = $os.Caption
  version = $os.Version
  cpu = (Get-CimInstance Win32_Processor | Select-Object -First 1 -ExpandProperty Name)
  cores = [Environment]::ProcessorCount
  diskFreeGB = [Math]::Round((Get-PSDrive C).Free / 1GB, 1)
  dotnet = ((& dotnet --list-sdks 2>$null) -join '; ')
} | ConvertTo-Json -Compress
'@
    }
    else {
        $result = Invoke-MachineBash $machine @(
            'printf "{\n";',
            'printf "  \"arch\": \"%s\",\n" "$(uname -m)";',
            'printf "  \"os\": \"%s\",\n" "$(. /etc/os-release 2>/dev/null; echo $PRETTY_NAME)";',
            'printf "  \"cores\": %s,\n" "$(nproc)";',
            'printf "  \"diskFreeGB\": %s,\n" "$(df -Pk /root 2>/dev/null | awk ''NR==2 {printf "%.1f", $4/1024/1024}'')";',
            'printf "  \"dotnet\": \"%s\",\n" "$(command -v dotnet || echo none)";',
            'printf "  \"sdks\": \"%s\",\n" "$(dotnet --list-sdks 2>/dev/null | tr ''\n'' '';'')";',
            'printf "  \"runtimes\": \"%s\",\n" "$(dotnet --list-runtimes 2>/dev/null | tr ''\n'' '';'')";',
            'printf "  \"qemuLoongArch\": \"%s\",\n" "$(command -v qemu-loongarch64-static || command -v qemu-loongarch64 || echo none)";',
            'printf "  \"docker\": \"%s\",\n" "$(command -v docker || echo none)";',
            'printf "  \"magick\": \"%s\",\n" "$(command -v magick || command -v convert || echo none)";',
            'printf "  \"dwebp\": \"%s\",\n" "$(command -v dwebp || echo none)";',
            'printf "  \"ffmpeg\": \"%s\"\n" "$(command -v ffmpeg || echo none)";',
            'printf "}\n"'
        )
    }

    $dir = Join-Path $ResultDir $machine.name
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    Set-Content -Path (Join-Path $dir 'probe.json') -Value $result.Output -Encoding UTF8
    Write-Host $result.Output

    return $result.Output
}

function Get-DotNetEnvLines([Object]$machine) {
    if ($machine.PSObject.Properties['runtimeOnly'] -and $machine.runtimeOnly) {
        # 系统只带运行时；net8.0 认证程序在只有 .NET 10 的机器上需要 Major 前滚。
        return @(
            'export DOTNET_ROOT=/usr/share/dotnet',
            'export PATH=$PATH:/usr/share/dotnet',
            'export DOTNET_ROLL_FORWARD=Major'
        )
    }

    return @(
        'export DOTNET_ROOT=/root/.dotnet',
        'export PATH=$DOTNET_ROOT:$PATH'
    )
}

function Ensure-DotNet([Object]$machine) {
    if ($machine.kind -eq 'windows') { return }

    if ($machine.PSObject.Properties['runtimeOnly'] -and $machine.runtimeOnly) {
        Write-Step "检查系统 .NET 运行时（$($machine.name)）"
        $check = Invoke-MachineBash $machine @(
            'command -v dotnet >/dev/null && dotnet --list-runtimes 2>/dev/null | grep -Eq "^Microsoft.NETCore.App (8|10)\." && echo READY || echo MISSING'
        ) -AllowFail
        if ($check.Output -notmatch 'READY') { throw "$($machine.name) 需要系统 .NET 8/10 运行时（32 位 ARM 无 SDK）" }
        Write-Host '已就绪：系统 .NET 运行时'
        return
    }

    Write-Step "检查 .NET（$($machine.name)）"
    $check = Invoke-MachineBash $machine @(
        'if [ -x /root/.dotnet/dotnet ] && /root/.dotnet/dotnet --list-sdks 2>/dev/null | grep -q "^10\." && /root/.dotnet/dotnet --list-runtimes 2>/dev/null | grep -q "^Microsoft.NETCore.App 8\."; then echo READY; else echo MISSING; fi'
    ) -AllowFail

    if ($check.Output -match 'READY') {
        Write-Host '已就绪：/root/.dotnet SDK 10 + runtime 8'
        return
    }

    if ($SkipInstall) { throw "$($machine.name) 缺少 .NET 8/10，且已指定 -SkipInstall" }

    if ($machine.PSObject.Properties['minimalSdk'] -and $machine.minimalSdk) {
        # 小容量 eMMC 设备只解压 host/sdk/packs/shared，避免完整 SDK 占满根分区。
        $script = Join-Path $PSScriptRoot 'setup-a2-dotnet.sh'
        Copy-ToMachine $machine $script '/root/setup-a2-dotnet.sh'
        # Windows 工作区脚本是 CRLF，直接交给 bash 会把 \r 当成参数。
        Invoke-MachineBash $machine @("sed -i 's/\r`$//' /root/setup-a2-dotnet.sh", 'bash /root/setup-a2-dotnet.sh') | Out-Null
        Write-Host '已安装：最小 .NET SDK 10 + 运行时 8'
        return
    }

    $disk = Invoke-MachineBash $machine @(
        'df -Pk /root 2>/dev/null | awk ''NR==2 {print $4}'''
    ) -AllowFail
    $freeKb = 0
    [Int64]::TryParse(($disk.Output.Trim() -split "`n")[-1], [ref]$freeKb) | Out-Null
    if ($freeKb -gt 0 -and $freeKb -lt 2 * 1024 * 1024) {
        throw "$($machine.name) /root 可用空间不足 2GB（$([Math]::Round($freeKb / 1024 / 1024, 1)) GB），停止安装 .NET"
    }

    Invoke-MachineBash $machine @(
        'set -e',
        'if [ ! -f /root/dotnet-install.sh ]; then curl -fsSL https://dot.net/v1/dotnet-install.sh -o /root/dotnet-install.sh; fi',
        'if [ ! -x /root/.dotnet/dotnet ]; then bash /root/dotnet-install.sh --channel 10.0 --install-dir /root/.dotnet --no-path; fi',
        'if ! /root/.dotnet/dotnet --list-runtimes 2>/dev/null | grep -q "^Microsoft.NETCore.App 8\."; then bash /root/dotnet-install.sh --channel 8.0 --runtime dotnet --install-dir /root/.dotnet --no-path; fi',
        '/root/.dotnet/dotnet --info | head -25'
    ) | Out-Null

    Write-Host '已安装：/root/.dotnet SDK 10 + runtime 8'
}

function New-SourceArchive {
    Write-Step '打包工作区源码'
    $list = Join-Path $ArtifactRoot "source-files-$PID.txt"
    $files = & git -C $RepoRoot -c core.quotepath=false ls-files -co --exclude-standard
    if ($LASTEXITCODE -ne 0) { throw 'git ls-files 失败' }
    # .tmp 未纳入 .gitignore 时也会被 ls-files -o 列出；构建产物与打包目录一并排除。
    $files = @($files | Where-Object {
        $_ -notmatch '^\.tmp/' -and
        $_ -notmatch '^Bin/' -and
        $_ -notmatch '^BenchmarkDotNet\.Artifacts/' -and
        $_ -notmatch '(^|/)(bin|obj)/' -and
        # Windows bsdtar 按 ANSI 代码页读取 -T 文件，非 ASCII 路径会失败；
        # 测试构建不依赖中文文档，因此只打包 ASCII 路径。
        $_ -match '^[\x00-\x7F]+$'
    })
    # bsdtar 的 -T 按 LF 解析；CRLF 会把 \r 当成文件名的一部分。
    [System.IO.File]::WriteAllText($list, (($files -join "`n") + "`n"), [System.Text.UTF8Encoding]::new($false))

    $tgz = Join-Path $PackRoot "imaging-source-$PID.tgz"
    if (Test-Path $tgz) { Remove-Item -LiteralPath $tgz -Force }
    $result = Invoke-Native 'tar.exe' @('-czf', $tgz, '-C', $RepoRoot, '-T', $list)
    if ($result.Code -ne 0) { throw "源码打包失败：$($result.Output)" }

    return $tgz
}

function Publish-Certification {
    Write-Step '发布跨平台认证程序（net8.0，框架依赖）'
    $dir = Join-Path $ArtifactRoot 'cert-net8.0'
    if (Test-Path $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
    $result = Invoke-Native 'dotnet' @(
        'publish', 'Tools/TestMatrix/Imaging.Certification/Imaging.Certification.csproj',
        '-c', 'Release', '-f', 'net8.0', '--nologo', '-o', $dir
    )
    if ($result.Code -ne 0) { throw "认证程序发布失败：$($result.Output)" }
    if (-not (Test-Path (Join-Path $dir 'Assets'))) { throw '认证程序发布缺少 Assets 目录' }

    $tgz = Join-Path $PackRoot 'cert-net8.0.tgz'
    if (Test-Path $tgz) { Remove-Item -LiteralPath $tgz -Force }
    $result = Invoke-Native 'tar.exe' @('-czf', $tgz, '-C', $dir, '.')
    if ($result.Code -ne 0) { throw "认证程序打包失败：$($result.Output)" }

    return $tgz
}

function Publish-TestBundle([String]$rid) {
    Write-Step "发布无 SDK 全量测试包（$rid）"
    $dir = Join-Path $ArtifactRoot "xunit-$rid"
    $testDir = Join-Path $dir 'app'
    $runnerDir = Join-Path $dir 'runner'
    if (Test-Path $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
    New-Item -ItemType Directory -Path $testDir, $runnerDir -Force | Out-Null

    $result = Invoke-Native 'dotnet' @(
        'publish', 'XUnitTest/XUnitTest.csproj',
        '-c', 'Release', '-f', 'net10.0', '-r', $rid, '--self-contained', 'false',
        '--nologo', '-o', $testDir
    )
    if ($result.Code -ne 0) { throw "测试程序集发布失败（$rid）：$($result.Output)" }

    $result = Invoke-Native 'dotnet' @(
        'publish', 'Tools/TestMatrix/Imaging.XunitRunner/Imaging.XunitRunner.csproj',
        '-c', 'Release', '-f', 'net10.0', '-r', $rid, '--self-contained', 'false',
        '--nologo', '-o', $runnerDir
    )
    if ($result.Code -ne 0) { throw "xUnit 执行器发布失败（$rid）：$($result.Output)" }

    # 执行器与测试程序集放在同一目录，测试依赖按应用目录探测，无需在目标机安装 SDK。
    Get-ChildItem -Path $runnerDir -File | Copy-Item -Destination $testDir -Force
    Remove-Item -LiteralPath $runnerDir -Recurse -Force

    $tgz = Join-Path $PackRoot "xunit-$rid.tgz"
    if (Test-Path $tgz) { Remove-Item -LiteralPath $tgz -Force }
    $result = Invoke-Native 'tar.exe' @('-czf', $tgz, '-C', $testDir, '.')
    if ($result.Code -ne 0) { throw "测试包打包失败（$rid）：$($result.Output)" }

    return $tgz
}

function Publish-Compat([String]$rid) {
    $dir = Join-Path $ArtifactRoot "compat-$rid"
    if (Test-Path $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }

    Write-Step "发布多竞品兼容程序（$rid）"
    $result = Invoke-Native 'dotnet' @(
        'publish', 'Benchmarks/NewLife.Imaging.Benchmarks/NewLife.Imaging.Benchmarks.csproj',
        '-c', 'Release', '-f', 'net10.0', '-r', $rid, '--self-contained', 'false',
        '--nologo', '-o', $dir
    )
    if ($result.Code -ne 0) { throw "兼容程序发布失败（$rid）：$($result.Output)" }

    $tgz = Join-Path $PackRoot "compat-$rid.tgz"
    if (Test-Path $tgz) { Remove-Item -LiteralPath $tgz -Force }
    $result = Invoke-Native 'tar.exe' @('-czf', $tgz, '-C', $dir, '.')
    if ($result.Code -ne 0) { throw "兼容程序打包失败（$rid）：$($result.Output)" }

    return $tgz
}

function Deploy-Machine([Object]$machine, [String]$sourceTgz, [String]$certTgz, [String]$compatTgz, [String]$xunitTgz) {
    Write-Step "部署 $($machine.name)"
    $workDir = $machine.workDir

    if ($machine.kind -eq 'windows') {
        # Windows 直接使用仓库工作区与本地发布目录，不需要复制源码。
        return
    }

    Invoke-MachineBash $machine @("mkdir -p '$workDir'", "rm -rf '$workDir/src' '$workDir/cert' '$workDir/compat' '$workDir/xunit' '$workDir/results'", "mkdir -p '$workDir/src' '$workDir/results'") | Out-Null

    $remoteTgz = '/tmp/imaging-source.tgz'
    Copy-ToMachine $machine $sourceTgz $remoteTgz
    Invoke-MachineBash $machine @("tar -xzf '$remoteTgz' -C '$workDir/src'", "rm -f '$remoteTgz'") | Out-Null

    if ($certTgz) {
        $remoteCert = '/tmp/imaging-cert.tgz'
        Copy-ToMachine $machine $certTgz $remoteCert
        Invoke-MachineBash $machine @("mkdir -p '$workDir/cert'", "tar -xzf '$remoteCert' -C '$workDir/cert'", "rm -f '$remoteCert'") | Out-Null
    }

    if ($compatTgz) {
        $remoteCompat = '/tmp/imaging-compat.tgz'
        Copy-ToMachine $machine $compatTgz $remoteCompat
        Invoke-MachineBash $machine @("mkdir -p '$workDir/compat'", "tar -xzf '$remoteCompat' -C '$workDir/compat'", "rm -f '$remoteCompat'") | Out-Null
    }

    if ($xunitTgz) {
        $remoteXunit = '/tmp/imaging-xunit.tgz'
        Copy-ToMachine $machine $xunitTgz $remoteXunit
        Invoke-MachineBash $machine @("mkdir -p '$workDir/xunit'", "tar -xzf '$remoteXunit' -C '$workDir/xunit'", "rm -f '$remoteXunit'") | Out-Null
    }
}

function Run-PrebuiltTests([Object]$machine) {
    $dir = Join-Path $ResultDir $machine.name
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    Write-Step "全量 xUnit（预构建，$($machine.name)）"

    $envLines = Get-DotNetEnvLines $machine
    $script = @('set -o pipefail') + $envLines + @(
        "cd '$($machine.workDir)/xunit'",
        'mkdir -p ../results',
        'dotnet Imaging.XunitRunner.dll XUnitTest.dll --timeout 120 --max-parallel 1 2>&1 | tee ../results/test-net10.log',
        'code=${PIPESTATUS[0]}',
        'echo $code > ../results/net10.code',
        'exit $code'
    )
    $result = Invoke-MachineBash $machine $script -AllowFail
    $outFile = Join-Path $dir 'full-tests.log'
    [System.IO.File]::WriteAllText($outFile, $result.Output, [System.Text.UTF8Encoding]::new($false))
    Write-Host ($result.Output | Select-Object -Last 20)

    $localResults = Join-Path $dir 'results'
    if (Test-Path $localResults) { Remove-Item -LiteralPath $localResults -Recurse -Force }
    Copy-FromMachine $machine "$($machine.workDir)/results" $localResults

    $net10 = $false
    $codeFile = Join-Path $localResults 'net10.code'
    if (Test-Path $codeFile) { $net10 = ((Get-Content $codeFile -Raw).Trim() -eq '0') }

    return [pscustomobject]@{ Net8 = $null; Net10 = $net10; Log = $outFile }
}

function Run-FullTests([Object]$machine) {
    $dir = Join-Path $ResultDir $machine.name
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    Write-Step "全量 xUnit（$($machine.name)）"

    if ($machine.kind -eq 'windows') {
        $net8 = Join-Path $dir 'test-net8.log'
        $net10 = Join-Path $dir 'test-net10.log'
        $result8 = Invoke-Native 'dotnet' @('test', 'XUnitTest/XUnitTest.csproj', '-c', 'Release', '-f', 'net8.0', '--nologo', '--blame-hang-timeout', '30m', '--logger', 'trx;LogFileName=net8.trx', '--results-directory', $dir)
        [System.IO.File]::WriteAllText($net8, $result8.Output, [System.Text.UTF8Encoding]::new($false))
        $result10 = Invoke-Native 'dotnet' @('test', 'XUnitTest/XUnitTest.csproj', '-c', 'Release', '-f', 'net10.0', '--nologo', '--blame-hang-timeout', '30m', '--logger', 'trx;LogFileName=net10.trx', '--results-directory', $dir)
        [System.IO.File]::WriteAllText($net10, $result10.Output, [System.Text.UTF8Encoding]::new($false))
        Write-Host ($result8.Output | Select-Object -Last 5)
        Write-Host ($result10.Output | Select-Object -Last 5)
        return [pscustomobject]@{ Net8 = ($result8.Code -eq 0); Net10 = ($result10.Code -eq 0) }
    }

    if ($machine.PSObject.Properties['runtimeOnly'] -and $machine.runtimeOnly) {
        return Run-PrebuiltTests $machine
    }

    $settings = ''
    $msbuild = ''
    if ($machine.maxParallelThreads -eq 1) {
        $settings = ' --settings Tools/TestMatrix/arm64.runsettings'
        # 小内存机器（A2 约 1 GB）限制 MSBuild 并行，避免 4 个节点同时还原/编译把内存打满。
        $msbuild = ' -m:1 -p:RestoreDisableParallel=true'
    }
    $script = @(
        'set -o pipefail',
        'export DOTNET_ROOT=/root/.dotnet',
        'export PATH=$DOTNET_ROOT:$PATH',
        'export DOTNET_CLI_TELEMETRY_OPTOUT=1',
        "cd '$($machine.workDir)/src'",
        'mkdir -p ../results',
        "dotnet test XUnitTest/XUnitTest.csproj -c Release -f net8.0 --nologo --blame-hang-timeout 30m --logger 'trx;LogFileName=net8.trx' --results-directory ../results$settings$msbuild 2>&1 | tee ../results/test-net8.log",
        'code8=${PIPESTATUS[0]}',
        'echo $code8 > ../results/net8.code',
        "dotnet test XUnitTest/XUnitTest.csproj -c Release -f net10.0 --nologo --blame-hang-timeout 30m --logger 'trx;LogFileName=net10.trx' --results-directory ../results$settings$msbuild 2>&1 | tee ../results/test-net10.log",
        'code10=${PIPESTATUS[0]}',
        'echo $code10 > ../results/net10.code',
        'exit $((code8 || code10))'
    )
    $result = Invoke-MachineBash $machine $script -AllowFail
    $outFile = Join-Path $dir 'full-tests.log'
    [System.IO.File]::WriteAllText($outFile, $result.Output, [System.Text.UTF8Encoding]::new($false))
    Write-Host ($result.Output | Select-Object -Last 20)
    $localResults = Join-Path $dir 'results'
    if (Test-Path $localResults) { Remove-Item -LiteralPath $localResults -Recurse -Force }
    Copy-FromMachine $machine "$($machine.workDir)/results" $localResults

    $net8 = $false
    $net10 = $false
    $code8File = Join-Path $localResults 'net8.code'
    $code10File = Join-Path $localResults 'net10.code'
    if (Test-Path $code8File) { $net8 = ((Get-Content $code8File -Raw).Trim() -eq '0') }
    if (Test-Path $code10File) { $net10 = ((Get-Content $code10File -Raw).Trim() -eq '0') }

    return [pscustomobject]@{ Net8 = $net8; Net10 = $net10; Log = $outFile }
}

function Set-CertEnv([String]$name, [String]$value) {
    if ($null -eq $value -or $value -eq '') {
        Remove-Item -Path "Env:$name" -ErrorAction SilentlyContinue
    }
    else {
        Set-Item -Path "Env:$name" -Value $value
    }
}

function Run-Certification([Object]$machine, [Switch]$Simd) {
    $dir = Join-Path $ResultDir $machine.name
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    $label = if ($Simd) { 'SIMD 回退' } else { '认证' }
    Write-Step "$label（$($machine.name)）"

    if ($machine.kind -eq 'windows') {
        $certDir = Join-Path $ArtifactRoot 'cert-net8.0'
        $dll = Join-Path $certDir 'Imaging.Certification.dll'
        $manifest = Join-Path $dir 'manifest.json'
        if ($Simd) { $manifest = Join-Path $dir 'manifest-baseline.json' }

        $selftest = Invoke-Native 'dotnet' @($dll, 'selftest') $certDir
        [System.IO.File]::WriteAllText((Join-Path $dir 'cert-selftest.log'), $selftest.Output, [System.Text.UTF8Encoding]::new($false))
        $manifestResult = Invoke-Native 'dotnet' @($dll, 'manifest', '--out', $manifest) $certDir
        [System.IO.File]::WriteAllText((Join-Path $dir 'cert-manifest.log'), $manifestResult.Output, [System.Text.UTF8Encoding]::new($false))
        if (-not $Simd -and $manifestResult.Code -eq 0) {
            # 单机运行没有 PC 结果目录时，用最近一次 PC 基线做跨平台对比。
            $baselineDir = Join-Path $TestRoot 'baseline'
            New-Item -ItemType Directory -Path $baselineDir -Force | Out-Null
            Copy-Item -LiteralPath $manifest -Destination (Join-Path $baselineDir 'manifest.json') -Force
        }

        $simdOk = $true
        if ($Simd) {
            $variants = @(
                @{ Name = 'hwintrinsic0'; Env = @{ DOTNET_EnableHWIntrinsic = '0' } },
                @{ Name = 'avx2off'; Env = @{ DOTNET_EnableAVX2 = '0' } },
                @{ Name = 'avx512off'; Env = @{ DOTNET_EnableAVX512F = '0' } }
            )
            $saved = @{
                DOTNET_EnableHWIntrinsic = $env:DOTNET_EnableHWIntrinsic
                DOTNET_EnableAVX2 = $env:DOTNET_EnableAVX2
                DOTNET_EnableAVX512F = $env:DOTNET_EnableAVX512F
            }
            try {
                foreach ($variant in $variants) {
                    Set-CertEnv 'DOTNET_EnableHWIntrinsic' $null
                    Set-CertEnv 'DOTNET_EnableAVX2' $null
                    Set-CertEnv 'DOTNET_EnableAVX512F' $null
                    foreach ($key in $variant.Env.Keys) { Set-CertEnv $key $variant.Env[$key] }

                    $current = Join-Path $dir "manifest-simd-$($variant.Name).json"
                    $m = Invoke-Native 'dotnet' @($dll, 'manifest', '--out', $current) $certDir
                    [System.IO.File]::WriteAllText((Join-Path $dir "cert-simd-$($variant.Name)-manifest.log"), $m.Output, [System.Text.UTF8Encoding]::new($false))
                    if ($m.Code -ne 0) { $simdOk = $false; continue }

                    $v = Invoke-Native 'dotnet' @($dll, 'verify', '--baseline', $manifest, '--current', $current) $certDir
                    [System.IO.File]::WriteAllText((Join-Path $dir "cert-simd-$($variant.Name)-verify.log"), $v.Output, [System.Text.UTF8Encoding]::new($false))
                    if ($v.Code -ne 0) { $simdOk = $false }
                    Write-Host "SIMD $($variant.Name)：$(if ($v.Code -eq 0) { '通过' } else { '失败' })"
                }
            }
            finally {
                foreach ($key in $saved.Keys) { Set-CertEnv $key $saved[$key] }
            }
        }

        $compat = Invoke-Native 'dotnet' @($dll, 'compat', '--out', (Join-Path $dir 'compat-imageSharp.csv')) $certDir
        [System.IO.File]::WriteAllText((Join-Path $dir 'cert-compat.log'), $compat.Output, [System.Text.UTF8Encoding]::new($false))

        $ok = $selftest.Code -eq 0 -and $manifestResult.Code -eq 0 -and $compat.Code -eq 0 -and $simdOk
        return [pscustomobject]@{ Exit = if ($ok) { 0 } else { 1 }; Log = (Join-Path $dir 'cert.log') }
    }

    $manifestName = if ($Simd) { 'manifest-baseline.json' } else { 'manifest.json' }
    $simdBlock = @()
    if ($Simd) {
        $simdBlock = @(
            'simd_ok=0',
            'for variant in hwintrinsic0 avx2off avx512off; do',
            '  case $variant in',
            '    hwintrinsic0) envs="DOTNET_EnableHWIntrinsic=0";;',
            '    avx2off) envs="DOTNET_EnableAVX2=0";;',
            '    avx512off) envs="DOTNET_EnableAVX512F=0";;',
            '  esac',
            '  env $envs dotnet Imaging.Certification.dll manifest --out ../results/manifest-simd-$variant.json 2>&1 | tee ../results/cert-simd-$variant-manifest.log',
            '  code=${PIPESTATUS[0]}',
            '  if [ $code -eq 0 ]; then dotnet Imaging.Certification.dll verify --baseline ../results/manifest-baseline.json --current ../results/manifest-simd-$variant.json 2>&1 | tee ../results/cert-simd-$variant-verify.log; code=${PIPESTATUS[0]}; fi',
            '  echo "SIMD $variant exit=$code"',
            '  if [ $code -ne 0 ]; then simd_ok=1; fi',
            'done'
        )
    }
    $script = @('set -o pipefail') + (Get-DotNetEnvLines $machine) + @(
        "cd '$($machine.workDir)/cert'",
        'mkdir -p ../results',
        'dotnet Imaging.Certification.dll selftest 2>&1 | tee ../results/cert-selftest.log',
        'code1=${PIPESTATUS[0]}',
        "dotnet Imaging.Certification.dll manifest --out ../results/$manifestName 2>&1 | tee ../results/cert-manifest.log",
        'code2=${PIPESTATUS[0]}'
    ) + $simdBlock + @(
        'dotnet Imaging.Certification.dll compat --out ../results/compat-imageSharp.csv 2>&1 | tee ../results/cert-compat.log',
        'code3=${PIPESTATUS[0]}',
        'if [ "$simd_ok" != "" ] && [ "$simd_ok" -ne 0 ]; then code2=1; fi',
        'exit $((code1 || code2 || code3))'
    )
    $result = Invoke-MachineBash $machine $script -AllowFail
    $outFile = Join-Path $dir $(if ($Simd) { 'cert-simd.log' } else { 'cert.log' })
    [System.IO.File]::WriteAllText($outFile, $result.Output, [System.Text.UTF8Encoding]::new($false))
    Write-Host ($result.Output | Select-Object -Last 15)
    Copy-FromMachine $machine "$($machine.workDir)/results" (Join-Path $dir 'results')

    return [pscustomobject]@{ Exit = $result.Code; Log = $outFile }
}

function Run-Compat([Object]$machine) {
    $dir = Join-Path $ResultDir $machine.name
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    Write-Step "多竞品 compat（$($machine.name)）"

    $libs = 'NewLife,ImageSharp,Sdcb,Skia,Stb,Magick'
    if ($machine.rid -eq 'linux-arm') {
        # 32 位 ARM 上 Magick.NET 没有原生资产；Sdcb/Skia 的原生库也未必覆盖 armv7。
        # 这里只做纯托管 ImageSharp 交叉验证，原生库兼容性由 arm64 的 A2/A4 覆盖。
        $libs = 'NewLife,ImageSharp'
    }

    if ($machine.kind -eq 'windows') {
        $compatDir = Join-Path $ArtifactRoot 'compat-win-x64'
        $dll = Join-Path $compatDir 'NewLife.Imaging.Benchmarks.dll'
        $result = Invoke-Native 'dotnet' @($dll, 'compare', 'compat', '--out', $dir, '--libs', $libs, '--require', 'NewLife,ImageSharp') $compatDir
        [System.IO.File]::WriteAllText((Join-Path $dir 'compat.log'), $result.Output, [System.Text.UTF8Encoding]::new($false))
        Write-Host ($result.Output | Select-Object -Last 8)
        return [pscustomobject]@{ Pass = ($result.Code -eq 0); Log = (Join-Path $dir 'compat.log') }
    }

    $script = @('set -o pipefail') + (Get-DotNetEnvLines $machine) + @(
        "cd '$($machine.workDir)/compat'",
        'mkdir -p ../results',
        "dotnet NewLife.Imaging.Benchmarks.dll compare compat --out ../results --libs '$libs' --require NewLife,ImageSharp 2>&1 | tee ../results/compat.log",
        'exit ${PIPESTATUS[0]}'
    )
    $result = Invoke-MachineBash $machine $script -AllowFail
    [System.IO.File]::WriteAllText((Join-Path $dir 'compat.log'), $result.Output, [System.Text.UTF8Encoding]::new($false))
    Write-Host ($result.Output | Select-Object -Last 12)
    Copy-FromMachine $machine "$($machine.workDir)/results" (Join-Path $dir 'results')

    return [pscustomobject]@{ Pass = ($result.Code -eq 0); Log = (Join-Path $dir 'compat.log') }
}

function Run-Gpu([Object]$machine) {
    $dir = Join-Path $ResultDir $machine.name
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    Write-Step "GPU 加速（$($machine.name)）"

    if ($machine.kind -eq 'windows') {
        $certDir = Join-Path $ArtifactRoot 'cert-net8.0'
        $dll = Join-Path $certDir 'Imaging.Certification.dll'
        $result = Invoke-Native 'dotnet' @($dll, 'gpu', '--out', (Join-Path $dir 'gpu.json')) $certDir
        [System.IO.File]::WriteAllText((Join-Path $dir 'gpu.log'), $result.Output, [System.Text.UTF8Encoding]::new($false))
        Write-Host ($result.Output | Select-Object -Last 10)
        $status = if ($result.Code -eq 0) { '通过' } elseif ($result.Code -eq 2) { '跳过' } else { '失败' }
        return [pscustomobject]@{ Status = $status; Exit = $result.Code; Log = (Join-Path $dir 'gpu.log') }
    }

    $envLines = @(Get-DotNetEnvLines $machine)
    if ($machine.PSObject.Properties['gpuLdPath'] -and $machine.gpuLdPath) {
        $envLines += "export LD_LIBRARY_PATH='$($machine.gpuLdPath)':`$LD_LIBRARY_PATH"
    }
    $script = @('set -o pipefail') + $envLines + @(
        "cd '$($machine.workDir)/cert'",
        'mkdir -p ../results',
        'dotnet Imaging.Certification.dll gpu --out ../results/gpu.json 2>&1 | tee ../results/gpu.log',
        'code=${PIPESTATUS[0]}',
        'exit $code'
    )
    $result = Invoke-MachineBash $machine $script -AllowFail
    [System.IO.File]::WriteAllText((Join-Path $dir 'gpu.log'), $result.Output, [System.Text.UTF8Encoding]::new($false))
    Write-Host ($result.Output | Select-Object -Last 10)
    Copy-FromMachine $machine "$($machine.workDir)/results" (Join-Path $dir 'results')

    $status = if ($result.Code -eq 0) { '通过' } elseif ($result.Code -eq 2) { '跳过' } else { '失败' }
    return [pscustomobject]@{ Status = $status; Exit = $result.Code; Log = (Join-Path $dir 'gpu.log') }
}

function Verify-Manifests([Object]$machine) {
    $baseline = Join-Path $ResultDir 'PC(Win10)/manifest.json'
    if (-not (Test-Path $baseline)) { $baseline = Join-Path $ResultDir 'PC(Win10)/manifest-baseline.json' }
    if (-not (Test-Path $baseline)) {
        $candidate = Get-ChildItem -Path $ResultDir -Filter 'manifest*.json' -Recurse -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -in @('manifest.json', 'manifest-baseline.json') -and $_.FullName -notmatch [regex]::Escape($machine.name) } |
            Select-Object -First 1
        if ($candidate) { $baseline = $candidate.FullName }
    }
    if (-not (Test-Path $baseline)) {
        $persistent = Join-Path $TestRoot 'baseline/manifest.json'
        if (Test-Path $persistent) { $baseline = $persistent }
    }

    $current = Join-Path $ResultDir $machine.name 'manifest.json'
    if (-not (Test-Path $current)) { $current = Join-Path $ResultDir $machine.name 'manifest-baseline.json' }
    if (-not (Test-Path $current)) { $current = Join-Path $ResultDir $machine.name 'results/manifest.json' }
    if (-not (Test-Path $current)) { $current = Join-Path $ResultDir $machine.name 'results/manifest-baseline.json' }
    if (-not (Test-Path $baseline) -or -not (Test-Path $current)) { return $null }

    $certDir = Join-Path $ArtifactRoot 'cert-net8.0'
    $dll = Join-Path $certDir 'Imaging.Certification.dll'
    $result = Invoke-Native 'dotnet' @($dll, 'verify', '--baseline', $baseline, '--current', $current) $certDir
    [System.IO.File]::WriteAllText((Join-Path $ResultDir $machine.name 'manifest-verify.log'), $result.Output, [System.Text.UTF8Encoding]::new($false))

    return ($result.Code -eq 0)
}

function Write-Summary {
    $lines = New-Object System.Collections.Generic.List[String]
    $lines.Add('# NewLife.Imaging 功能与兼容性测试结果')
    $lines.Add('')
    $lines.Add("> 时间：$((Get-Date).ToString('yyyy-MM-dd HH:mm:ss')) | 提交：$GitCommit")
    $lines.Add('')
    $lines.Add('| 平台 | 架构 | 全量 net8 | 全量 net10 | 认证 | 多竞品 | GPU | 跨平台 manifest |')
    $lines.Add('|---|---|:--:|:--:|:--:|:--:|:--:|:--:|')

    foreach ($item in $Summary) {
        $lines.Add("| $($item.Name) | $($item.Rid) | $($item.FullNet8) | $($item.FullNet10) | $($item.Cert) | $($item.Compat) | $($item.Gpu) | $($item.Manifest) |")
    }

    $lines.Add('')
    $lines.Add('说明：`-` 表示未运行；`跳过` 表示环境缺少对应能力，详见各机器目录日志。')
    $path = Join-Path $ResultDir 'summary.md'
    [System.IO.File]::WriteAllLines($path, $lines, [System.Text.UTF8Encoding]::new($false))
    Write-Host "汇总：$path"
}

# ---------------------------------------------------------------------------
# 主流程
# ---------------------------------------------------------------------------
Write-Host "仓库：$RepoRoot"
Write-Host "结果：$ResultDir"
Write-Host "机器：$($AllMachines.name -join ', ')"

$sourceTgz = $null
$certTgz = $null
$compatTgz = @{}
$xunitTgz = @{}

if ($Suite -in @('all', 'full', 'cert', 'compat', 'simd', 'gpu') -and -not $SkipBuild) {
    $sourceTgz = New-SourceArchive
    if ($Suite -in @('all', 'cert', 'simd', 'gpu')) { $certTgz = Publish-Certification }
    if ($Suite -in @('all', 'compat')) {
        $compatRids = @($AllMachines |
            ForEach-Object { $_.rid } |
            Where-Object { $_ -in @('win-x64', 'linux-x64', 'linux-arm64', 'linux-arm') } |
            Select-Object -Unique)
        foreach ($rid in $compatRids) {
            $compatTgz[$rid] = Publish-Compat $rid
        }
    }
    if ($Suite -in @('all', 'full')) {
        $runtimeRids = @($AllMachines |
            Where-Object { $_.PSObject.Properties['runtimeOnly'] -and $_.runtimeOnly } |
            ForEach-Object { $_.rid } |
            Select-Object -Unique)
        foreach ($rid in $runtimeRids) {
            $xunitTgz[$rid] = Publish-TestBundle $rid
        }
    }
}

foreach ($machine in $AllMachines) {
    $entry = [ordered]@{
        Name = $machine.name
        Rid = $machine.rid
        FullNet8 = '-'
        FullNet10 = '-'
        Cert = '-'
        Compat = '-'
        Gpu = '-'
        Manifest = '-'
    }

    try {
        Probe-Machine $machine | Out-Null

        if ($Suite -in @('all', 'full', 'cert', 'compat', 'simd', 'gpu')) {
            Ensure-DotNet $machine
        }

        if (-not $SkipDeploy -and $machine.kind -ne 'windows') {
            $machineCompat = $null
            if ($compatTgz.ContainsKey($machine.rid)) { $machineCompat = $compatTgz[$machine.rid] }
            $machineXunit = $null
            if ($xunitTgz.ContainsKey($machine.rid)) { $machineXunit = $xunitTgz[$machine.rid] }
            Deploy-Machine $machine $sourceTgz $certTgz $machineCompat $machineXunit
        }

        if ($Suite -in @('all', 'full')) {
            $full = Run-FullTests $machine
            $entry.FullNet8 = if ($null -eq $full.Net8) { '跳过' } elseif ($full.Net8) { '通过' } else { '失败' }
            $entry.FullNet10 = if ($full.Net10) { '通过' } else { '失败' }
        }

        if ($Suite -in @('all', 'cert')) {
            $cert = Run-Certification $machine
            $entry.Cert = if ($cert.Exit -eq 0) { '通过' } else { '失败' }
        }

        if ($Suite -in @('all', 'simd')) {
            $simd = Run-Certification $machine -Simd
            $entry.Cert = if ($simd.Exit -eq 0) { '通过' } else { '失败(SIMD)' }
        }

        if ($Suite -in @('all', 'compat')) {
            $compat = Run-Compat $machine
            $entry.Compat = if ($compat.Pass) { '通过' } else { '失败' }
        }

        if ($Suite -in @('all', 'gpu')) {
            $gpu = Run-Gpu $machine
            $entry.Gpu = $gpu.Status
        }

        if ($Suite -in @('all', 'cert', 'simd') -and $machine.name -ne 'PC(Win10)') {
            $verify = Verify-Manifests $machine
            if ($null -ne $verify) { $entry.Manifest = if ($verify) { '通过' } else { '失败' } }
        }

        if ($machine.kind -ne 'windows' -and -not $KeepRemote) {
            Invoke-MachineBash $machine @("rm -rf '$($machine.workDir)'") -AllowFail | Out-Null
        }
    }
    catch {
        Write-Warning "$($machine.name) 执行失败：$($_.Exception.Message)"
        $entry.Cert = '异常'
        if ($Suite -in @('all', 'gpu')) { $entry.Gpu = '异常' }
    }

    $Summary += [pscustomobject]$entry
    $Summary | ConvertTo-Json -Depth 5 | Set-Content -Path (Join-Path $ResultDir 'summary.json') -Encoding UTF8
}

Write-Summary
Write-Host ''
Write-Host "完成：$ResultDir"
