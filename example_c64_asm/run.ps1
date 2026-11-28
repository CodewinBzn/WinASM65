# Starts the IDE in VICE from the D64 build.ps1 made.
Set-Location $PSScriptRoot
$x64sc = (Get-Content config.json | ConvertFrom-Json).Emulator.Path
Start-Process $x64sc -ArgumentList '-autostart', (Resolve-Path 'build\c64asm.d64')
