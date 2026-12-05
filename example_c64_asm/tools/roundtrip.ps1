# The round trip: VICE starts the IDE from a copy of the D64, loads a sample
# source, saves it under another name; the saved file is read back with c1541,
# converted to ASCII and compared with the original. Exit code 0 when identical.
#
#   tools\roundtrip.ps1 [demo.s]
param([string] $Sample = 'demo.s')
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot)

$x64sc = (Get-Content config.json | ConvertFrom-Json).Emulator.Path
$c1541 = Join-Path (Split-Path $x64sc) 'c1541.exe'
$disk = 'build\roundtrip.d64'
Copy-Item build\c64asm.d64 $disk -Force

$keys = "_l$Sample\n_sout.s\n"
$shot = Join-Path $PWD 'build\roundtrip.png'
$p = Start-Process $x64sc -ArgumentList '-silent', '-warp', '-limitcycles', '150000000',
    '-exitscreenshot', "`"$shot`"", '-keybuf', "`"$keys`"", '-autostart', "`"$PWD\$disk`"" -PassThru
if (-not $p.WaitForExit(240000)) { $p.Kill(); throw 'VICE did not finish' }

Remove-Item build\roundtrip.seq -ErrorAction SilentlyContinue
& $c1541 $disk -read 'out.s,s' build\roundtrip.seq | Out-Null
if (-not (Test-Path build\roundtrip.seq)) { throw 'the IDE did not save out.s' }
& powershell -NoProfile -File tools\petscii.ps1 -From build\roundtrip.seq build\roundtrip.s

$original = (Get-Content "samples\$Sample" -Raw) -replace "`r`n", "`n"
$saved = (Get-Content build\roundtrip.s -Raw) -replace "`r`n", "`n"
if ($original.TrimEnd("`n") -eq $saved.TrimEnd("`n")) {
    Write-Host "round trip OK: $Sample"
    exit 0
}
Write-Host "round trip DIFFERS: $Sample"
Compare-Object ($original -split "`n") ($saved -split "`n") | Select-Object -First 10
exit 1
