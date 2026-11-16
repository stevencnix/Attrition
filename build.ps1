# Builds Attrition.dll from Source\ against your copy of 7 Days To Die (Windows).
# Easiest: double-click build.cmd. Or from a terminal:
#   .\build.cmd                              find the game automatically
#   .\build.cmd "D:\Games\7 Days To Die"     use this game (or dedicated server) folder
# Needs the .NET SDK (any version 6 or newer): https://dotnet.microsoft.com/download
param([string]$Game = $env:ATTRITION_GAME)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot

function Test-Game([string]$p) {
    if (-not $p) { return $false }
    return (Test-Path -LiteralPath (Join-Path $p '7DaysToDie_Data\Managed\Assembly-CSharp.dll')) -or
           (Test-Path -LiteralPath (Join-Path $p '7DaysToDieServer_Data\Managed\Assembly-CSharp.dll'))
}

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
$sdks = $null
if ($dotnet) { try { $sdks = & dotnet --list-sdks 2>$null } catch {} }
if (-not $sdks) {
    Write-Host "The .NET SDK isn't installed. Install it, then run this again:"
    Write-Host "  winget install Microsoft.DotNet.SDK.8"
    Write-Host "  or download it from https://dotnet.microsoft.com/download"
    Write-Host "(Open a new window after installing so 'dotnet' is found.)"
    exit 1
}

if (-not $Game) {
    # This mod inside the game's Mods folder?
    $up = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
    if (Test-Game $up) { $Game = $up }
}
if (-not $Game) {
    # Every Steam library, other drives included.
    $steam = $null
    try { $steam = (Get-ItemProperty -Path 'HKCU:\Software\Valve\Steam' -ErrorAction Stop).SteamPath } catch {}
    if (-not $steam) { $steam = Join-Path ${env:ProgramFiles(x86)} 'Steam' }
    $libs = @($steam)
    $vdf = Join-Path $steam 'steamapps\libraryfolders.vdf'
    if (Test-Path -LiteralPath $vdf) {
        foreach ($m in [regex]::Matches((Get-Content -LiteralPath $vdf -Raw), '"path"\s+"([^"]+)"')) {
            $libs += $m.Groups[1].Value -replace '\\\\', '\'
        }
    }
    foreach ($lib in $libs) {
        foreach ($name in '7 Days To Die', '7 Days to Die Dedicated Server') {
            $p = Join-Path $lib "steamapps\common\$name"
            if (-not $Game -and (Test-Game $p)) { $Game = $p }
        }
    }
}
if (-not $Game) {
    Write-Host 'Can''t find 7 Days To Die. Run:  .\build.cmd "C:\path\to\7 Days To Die"'
    exit 1
}
if (-not (Test-Game $Game)) {
    Write-Host "'$Game' doesn't look like 7 Days To Die (no 7DaysToDie_Data\Managed\Assembly-CSharp.dll)."
    exit 1
}

Write-Host "Building Attrition against: $Game"
& dotnet build Source -c Release -nologo -v q "-p:GamePath=$Game"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host ""
Write-Host "Done: $(Join-Path $PSScriptRoot 'Attrition.dll')"
Write-Host "Restart the game (or server) to load it."
