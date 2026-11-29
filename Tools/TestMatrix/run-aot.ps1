<#
.SYNOPSIS
NativeAOT 发布与运行冒烟：win-x64 / linux-x64 / linux-arm64 / linux-arm。

.DESCRIPTION
1. 在 WSL 中交叉发布 linux-x64、linux-arm64 与 linux-arm AotSmoke（NativeAOT）；
2. 在本机发布 win-x64 AotSmoke；
3. 发布日志要求 0 条 IL 告警；
4. 把产物分别在本机、WSL、sh14、10.0.0.1、A2、A4、A6 上运行并汇总。

.PARAMETER Machines
只运行指定机器（名称匹配 machines.json）。

.PARAMETER ResultDir
结果目录，默认 .tmp/test-matrix/aot-results/<timestamp>。

.PARAMETER SkipBuild
跳过发布，直接使用 .tmp/test-matrix/artifacts/aot-* 下已有产物。
#>
[CmdletBinding()]
param(
    [String[]]$Machines = @(),
    [String]$ResultDir = '',
    [Switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$RepoRoot = [System.IO.Path]::GetFullPath((Split-Path -Parent (Split-Path -Parent $PSScriptRoot)))
$TestRoot = Join-Path $RepoRoot '.tmp/test-matrix'
$ArtifactRoot = Join-Path $TestRoot 'artifacts'
if (-not $ResultDir) { $ResultDir = Join-Path $TestRoot ("aot-results/" + (Get-Date -Format 'yyyyMMdd-HHmmss')) }
$ResultDir = [System.IO.Path]::GetFullPath($ResultDir)
New-Item -ItemType Directory -Path $ResultDir -Force | Out-Null

$Config = Get-Content (Join-Path $PSScriptRoot 'machines.json') -Raw | ConvertFrom-Json
$AllMachines = @($Config.machines | Where-Object { -not $_.PSObject.Properties['enabled'] -or $_.enabled -ne $false })
if ($Machines.Count -gt 0) {
    $AllMachines = @($AllMachines | Where-Object { $Machines -contains $_.name })
    if ($AllMachines.Count -eq 0) { throw "没有匹配的机器：$($Machines -join ', ')" }
}

function Convert-ToWslPath([String]$path) {
    $full = [System.IO.Path]::GetFullPath($path)
    if ($full -match '^([A-Za-z]):\\(.*)$') {
        return "/mnt/$($Matches[1].ToLowerInvariant())/$($Matches[2].Replace('\', '/'))"
    }

    return $full.Replace('\', '/')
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

function Publish-LinuxAot([String]$arch) {
    $rid = "linux-$arch"
    $outDir = Join-Path $ArtifactRoot "aot-$rid"
    $log = Join-Path $ArtifactRoot "aot-$rid.log"
    if (Test-Path $outDir) { Remove-Item -LiteralPath $outDir -Recurse -Force }

    $wslRepo = Convert-ToWslPath $RepoRoot
    $wslOut = Convert-ToWslPath $outDir
    $wslLog = Convert-ToWslPath $log
    $extra = ''
    if ($arch -eq 'arm64') {
        $extra = '-p:CppCompilerAndLinker=clang -p:LinkerFlavor=lld -p:ObjCopyName=aarch64-linux-gnu-objcopy'
    }
    elseif ($arch -eq 'arm') {
        # armv7 必须显式用 lld，默认 x86 ld.bfd 不认 armelf_linux_eabi。
        $extra = '-p:CppCompilerAndLinker=clang -p:LinkerFlavor=lld -p:ObjCopyName=arm-linux-gnueabihf-objcopy'
    }

    Write-Host "==> 发布 $rid NativeAOT"
    $script = "export DOTNET_ROOT=/root/.dotnet; export PATH=`$DOTNET_ROOT:`$PATH; cd '$wslRepo'; dotnet publish AotSmoke/AotSmoke.csproj -c Release -f net10.0 -r $rid --self-contained true -p:TargetFrameworks=net10.0 -p:PublishAot=true -p:StripSymbols=true $extra -o '$wslOut' > '$wslLog' 2>&1"
    $result = Invoke-Native 'wsl' @('-e', 'bash', '-lc', $script)
    $logText = if (Test-Path $log) { Get-Content $log -Raw } else { $result.Output }
    $ilWarnings = ([regex]::Matches($logText, 'warning IL\d+')).Count
    $binary = Join-Path $outDir 'AotSmoke'
    $ok = $result.Code -eq 0 -and (Test-Path $binary) -and $ilWarnings -eq 0
    Write-Host "    exit=$($result.Code) IL告警=$ilWarnings binary=$(Test-Path $binary)"

    return [pscustomobject]@{ Rid = $rid; Path = $binary; Ok = $ok; Log = $log; IlWarnings = $ilWarnings }
}

function Publish-WindowsAot {
    $outDir = Join-Path $ArtifactRoot 'aot-win-x64'
    $log = Join-Path $ArtifactRoot 'aot-win-x64.log'
    if (Test-Path $outDir) { Remove-Item -LiteralPath $outDir -Recurse -Force }

    Write-Host '==> 发布 win-x64 NativeAOT'
    $result = Invoke-Native 'dotnet' @(
        'publish', 'AotSmoke/AotSmoke.csproj', '-c', 'Release', '-f', 'net10.0', '-r', 'win-x64',
        '--self-contained', 'true', '-p:TargetFrameworks=net10.0', '-p:PublishAot=true', '-p:StripSymbols=true',
        '-o', $outDir
    )
    [System.IO.File]::WriteAllText($log, $result.Output, [System.Text.UTF8Encoding]::new($false))
    $ilWarnings = ([regex]::Matches($result.Output, 'warning IL\d+')).Count
    $binary = Join-Path $outDir 'AotSmoke.exe'
    $ok = $result.Code -eq 0 -and (Test-Path $binary) -and $ilWarnings -eq 0
    Write-Host "    exit=$($result.Code) IL告警=$ilWarnings binary=$(Test-Path $binary)"

    return [pscustomobject]@{ Rid = 'win-x64'; Path = $binary; Ok = $ok; Log = $log; IlWarnings = $ilWarnings }
}

function Run-Aot([Object]$machine, [String]$localBinary) {
    $dir = Join-Path $ResultDir $machine.name
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    $log = Join-Path $dir 'aot.log'

    if ($machine.kind -eq 'windows') {
        $result = Invoke-Native $localBinary @()
        [System.IO.File]::WriteAllText($log, $result.Output, [System.Text.UTF8Encoding]::new($false))
        return [pscustomobject]@{ Pass = ($result.Code -eq 0); Output = $result.Output }
    }

    if ($machine.kind -eq 'wsl' -or $machine.kind -eq 'wsl-qemu') {
        $wslBinary = Convert-ToWslPath $localBinary
        $script = "cp '$wslBinary' /tmp/AotSmoke && chmod +x /tmp/AotSmoke && /tmp/AotSmoke"
        $result = Invoke-Native 'wsl' @('-e', 'bash', '-lc', $script)
        [System.IO.File]::WriteAllText($log, $result.Output, [System.Text.UTF8Encoding]::new($false))
        return [pscustomobject]@{ Pass = ($result.Code -eq 0); Output = $result.Output }
    }

    $remote = '/tmp/AotSmoke'
    $copy = Invoke-Native 'scp' @('-q', $localBinary, "$($machine.host):$remote")
    if ($copy.Code -ne 0) {
        [System.IO.File]::WriteAllText($log, $copy.Output, [System.Text.UTF8Encoding]::new($false))
        return [pscustomobject]@{ Pass = $false; Output = $copy.Output }
    }

    $result = Invoke-Native 'ssh' @('-o', 'BatchMode=yes', '-o', 'ConnectTimeout=15', $machine.host, "chmod +x $remote && $remote")
    [System.IO.File]::WriteAllText($log, $result.Output, [System.Text.UTF8Encoding]::new($false))
    return [pscustomobject]@{ Pass = ($result.Code -eq 0); Output = $result.Output }
}

$artifacts = @{}
if (-not $SkipBuild) {
    $artifacts['linux-x64'] = Publish-LinuxAot 'x64'
    $artifacts['linux-arm64'] = Publish-LinuxAot 'arm64'
    $artifacts['linux-arm'] = Publish-LinuxAot 'arm'
    $artifacts['win-x64'] = Publish-WindowsAot
}
else {
    foreach ($rid in @('linux-x64', 'linux-arm64', 'linux-arm', 'win-x64')) {
        $binary = if ($rid -eq 'win-x64') { Join-Path $ArtifactRoot "aot-$rid/AotSmoke.exe" } else { Join-Path $ArtifactRoot "aot-$rid/AotSmoke" }
        $artifacts[$rid] = [pscustomobject]@{ Rid = $rid; Path = $binary; Ok = (Test-Path $binary); Log = $null; IlWarnings = 0 }
    }
}

$summary = @()
foreach ($machine in $AllMachines) {
    $artifact = $artifacts[$machine.rid]
    if ($null -eq $artifact -or -not $artifact.Ok -or -not (Test-Path $artifact.Path)) {
        Write-Warning "$($machine.name) 跳过：$($machine.rid) 产物不可用"
        $summary += [pscustomobject]@{ Name = $machine.name; Rid = $machine.rid; Pass = $false; Note = '产物不可用' }
        continue
    }

    Write-Host "==> 运行 $($machine.name) ($($machine.rid))"
    $run = Run-Aot $machine $artifact.Path
    $summary += [pscustomobject]@{ Name = $machine.name; Rid = $machine.rid; Pass = $run.Pass; Note = '' }
    Write-Host (($run.Output -split "`n" | Select-Object -Last 3) -join ' ')
}

$jsonPath = Join-Path $ResultDir 'summary.json'
$summary | ConvertTo-Json -Depth 5 | Set-Content -Path $jsonPath -Encoding UTF8

$lines = New-Object System.Collections.Generic.List[String]
$lines.Add('# NativeAOT 冒烟结果')
$lines.Add('')
$lines.Add('| 平台 | RID | 结果 | 备注 |')
$lines.Add('|---|---|:--:|---|')
foreach ($item in $summary) {
    $lines.Add("| $($item.Name) | $($item.Rid) | $(if ($item.Pass) { '通过' } else { '失败' }) | $($item.Note) |")
}
$lines.Add('')
$lines.Add('产物：')
foreach ($key in $artifacts.Keys) {
    $status = if (-not $artifacts[$key].Ok) { '产物缺失' } elseif ($artifacts[$key].Log) { '发布成功' } else { '使用已有产物' }
    $lines.Add("- $key：IL 告警 $($artifacts[$key].IlWarnings)，$status")
}
$summaryPath = Join-Path $ResultDir 'summary.md'
[System.IO.File]::WriteAllLines($summaryPath, $lines, [System.Text.UTF8Encoding]::new($false))
Write-Host "汇总：$summaryPath"
