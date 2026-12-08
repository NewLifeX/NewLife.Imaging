#Requires -Version 5.1
# 命令行工具冒烟：逐子命令跑一遍，检查产物存在
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent | Split-Path -Parent
$tool = Join-Path $root 'Tools\Imaging.Tool\bin\Release\net10.0\Imaging.Tool.dll'
if (-not (Test-Path $tool)) {
    & dotnet build (Join-Path $root 'Tools\Imaging.Tool\Imaging.Tool.csproj') -c Release --nologo -v q | Out-Null
}
$work = Join-Path $root '.tmp\cli-smoke'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Path $work -Force | Out-Null

# 先用示例程序生成一张输入图
& dotnet (Join-Path $root 'Samples\ImagingDemo\bin\Release\net10.0\ImagingDemo.dll') *> $null
$input = Join-Path $root 'Samples\ImagingDemo\output\cover.png'
if (-not (Test-Path $input)) { throw "Missing sample output: $input" }

$failures = 0
function Check([string]$name, [string]$path) {
    if (Test-Path $path) { Write-Host "[OK] $name"; return 0 }
    Write-Host "[FAIL] $name -> $path"; return 1
}

& dotnet $tool cover --out "$work\covers" --width 200 --height 120 --thumb 60 $input | Out-Null
$failures += Check 'cover' "$work\covers\index.json"

& dotnet $tool slice --out "$work\slices" --height 100 $input | Out-Null
$failures += Check 'slice' "$work\slices\cover.json"

& dotnet $tool collage --out "$work\collage.png" --width 300 --height 180 --columns 2 $input $input | Out-Null
$failures += Check 'collage' "$work\collage.png"

& dotnet $tool watermark --out "$work\mark.png" --image $input --position Center --opacity 0.4 $input | Out-Null
$failures += Check 'watermark' "$work\mark.png"

& dotnet $tool pipeline --steps "resize:120x80|grayscale" --out "$work\pipe.png" $input | Out-Null
$failures += Check 'pipeline' "$work\pipe.png"

& dotnet $tool animate --out "$work\anim.gif" --width 160 --height 100 --fps 5 $input | Out-Null
$failures += Check 'animate' "$work\anim.gif"

& dotnet $tool tile --out "$work\tiles" --size 128 $input | Out-Null
$failures += Check 'tile' "$work\tiles\0\0_0.png"

& dotnet $tool vector --out "$work\scene.pdf" --width 160 --height 100 --text 标题 $input | Out-Null
$failures += Check 'vector' "$work\scene.pdf"

if ($failures -gt 0) { Write-Host "CLI smoke failures=$failures"; exit 1 }
Write-Host 'CLI smoke failures=0'
