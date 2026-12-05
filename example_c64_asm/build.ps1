# Builds the IDE: WinASM65 -> build\c64asm.prg, then a D64 holding the PRG and
# the sample sources as SEQ files, written with VICE's c1541.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
New-Item -ItemType Directory -Force build | Out-Null

$vicePath = $env:VICE_PATH
if ([string]::IsNullOrWhiteSpace($vicePath)) {
    $viceCommand = Get-Command x64sc.exe -ErrorAction SilentlyContinue
    if ($viceCommand) { $vicePath = $viceCommand.Source }
}
if ([string]::IsNullOrWhiteSpace($vicePath) -or -not (Test-Path -LiteralPath $vicePath)) {
    throw 'Set VICE_PATH to the full path of x64sc.exe, or add x64sc.exe to PATH.'
}
$vice = Split-Path -Parent $vicePath
$c1541 = Join-Path $vice 'c1541.exe'
if (-not (Test-Path $c1541)) { throw "c1541 not found beside the emulator: $c1541" }

$winasm65 = if ($env:WINASM65_EXE) { $env:WINASM65_EXE } else { 'WinASM65' }
& $winasm65 -l -c config.json
if ($LASTEXITCODE -ne 0) { throw "WinASM65 failed" }

$writes = @('-write', 'build\c64asm.prg', 'c64asm')
Get-ChildItem samples -Include *.s,*.inc -Recurse | ForEach-Object {
    $seq = Join-Path 'build' ($_.BaseName + '.seq')
    & powershell -NoProfile -File tools\petscii.ps1 -To $_.FullName $seq
    $writes += @('-write', $seq, ($_.Name + ',s'))
}

$d64 = 'build\c64asm.d64'
if (Test-Path $d64) { Remove-Item $d64 }
& $c1541 -format 'winasm65 c64,01' d64 $d64 @writes | Out-Null
if ($LASTEXITCODE -ne 0) { throw "c1541 failed" }
& $c1541 $d64 -dir
