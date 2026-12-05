# Starts the IDE in VICE from the D64 build.ps1 made.
Set-Location $PSScriptRoot
$x64sc = $env:VICE_PATH
if ([string]::IsNullOrWhiteSpace($x64sc)) {
	$viceCommand = Get-Command x64sc.exe -ErrorAction SilentlyContinue
	if ($viceCommand) { $x64sc = $viceCommand.Source }
}
if ([string]::IsNullOrWhiteSpace($x64sc) -or -not (Test-Path -LiteralPath $x64sc)) {
	throw 'Set VICE_PATH to the full path of x64sc.exe, or add x64sc.exe to PATH.'
}
Start-Process -FilePath $x64sc -ArgumentList '-autostart', (Resolve-Path 'build\c64asm.d64')
