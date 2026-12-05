# The golden check: a sample is assembled by WinASM65 on the PC and by the
# IDE in VICE (loaded, assembled with <-A, written with <-W); the two PRGs
# must be identical. Exit code 0 when they are.
#
#   tools\golden.ps1 [demo.s]
param([string] $Sample = 'demo.s')
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot)

$x64sc = (Get-Content config.json | ConvertFrom-Json).Emulator.Path
$c1541 = Join-Path (Split-Path $x64sc) 'c1541.exe'
$base = [System.IO.Path]::GetFileNameWithoutExtension($Sample)

# A sample may say how it is compared, in a comment near its top:
#   ; golden: bin -cpu 65c02      raw bytes, and extra arguments for WinASM65
#   ; golden: prg                  a PRG with its load address (the default)
$format = 'prg'
$hostArgs = @()
foreach ($line in (Get-Content "samples\$Sample" -TotalCount 8)) {
    if ($line -match '^;\s*golden:\s*(\S+)\s*(.*)$') {
        $format = $Matches[1]
        if ($Matches[2]) { $hostArgs = $Matches[2].Trim() -split '\s+' }
    }
}
$winasm65 = if ($env:WINASM65_EXE) { $env:WINASM65_EXE } else { 'WinASM65' }
if ($format -eq 'prg') {
    & $winasm65 -f "samples\$Sample" -t c64 -o "build\$base.host.prg" @hostArgs | Out-Null
} else {
    & $winasm65 -f "samples\$Sample" -o "build\$base.host.prg" @hostArgs | Out-Null
}
if ($LASTEXITCODE -ne 0) { throw "WinASM65 could not assemble $Sample" }
$answer = if ($format -eq 'prg') { 'p' } else { 'b' }

$disk = 'build\golden.d64'
Copy-Item build\c64asm.d64 $disk -Force
$keys = "_l$Sample\n_a_wout\n$answer\n"
$shot = Join-Path $PWD 'build\golden.png'
$p = Start-Process $x64sc -ArgumentList '-silent', '-warp', '-limitcycles', '600000000',
    '-exitscreenshot', "`"$shot`"", '-keybuf', "`"$keys`"", '-autostart', "`"$PWD\$disk`"" -PassThru
if (-not $p.WaitForExit(300000)) { $p.Kill(); throw 'VICE did not finish' }

Remove-Item build\golden.prg -ErrorAction SilentlyContinue
& $c1541 $disk -read 'out' build\golden.prg | Out-Null
if (-not (Test-Path build\golden.prg)) { throw "the IDE did not write out (see build\golden.png)" }

$host_bytes = [System.IO.File]::ReadAllBytes("build\$base.host.prg")
$c64_bytes = [System.IO.File]::ReadAllBytes('build\golden.prg')
if ($host_bytes.Length -eq $c64_bytes.Length) {
    $same = $true
    for ($i = 0; $i -lt $host_bytes.Length; $i++) {
        if ($host_bytes[$i] -ne $c64_bytes[$i]) {
            Write-Host ("golden DIFFERS at offset {0}: host {1:X2}, c64 {2:X2}" -f $i, $host_bytes[$i], $c64_bytes[$i])
            $same = $false
            break
        }
    }
    if ($same) { Write-Host "golden OK: $Sample ($($host_bytes.Length) bytes)"; exit 0 }
} else {
    Write-Host "golden DIFFERS: host $($host_bytes.Length) bytes, c64 $($c64_bytes.Length) bytes"
}
exit 1
