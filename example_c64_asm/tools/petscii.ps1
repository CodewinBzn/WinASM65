# ASCII <-> PETSCII for the SEQ source files the IDE reads and writes.
#
# A C64 stores an unshifted letter as $41-$5A and a shifted one as $C1-$DA; in
# the lowercase character set the first range shows as lowercase. So an ASCII
# source is converted by swapping the case of its letters, and line endings
# become a single CR. The reverse direction undoes both.
#
#   petscii.ps1 -To   source.s   out.seq
#   petscii.ps1 -From file.seq   out.s
param(
    [switch] $To,
    [switch] $From,
    [Parameter(Mandatory = $true, Position = 0)] [string] $Source,
    [Parameter(Mandatory = $true, Position = 1)] [string] $Destination
)

$bytes = [System.IO.File]::ReadAllBytes($Source)
$out = New-Object System.Collections.Generic.List[byte]

if ($To) {
    foreach ($b in $bytes) {
        if ($b -eq 10) { $out.Add(13); continue }
        if ($b -eq 13) { continue }
        if ($b -ge 0x61 -and $b -le 0x7A) { $out.Add($b - 0x20); continue }   # a-z -> $41-$5A
        if ($b -ge 0x41 -and $b -le 0x5A) { $out.Add($b + 0x80); continue }   # A-Z -> $C1-$DA
        $out.Add($b)
    }
} elseif ($From) {
    foreach ($b in $bytes) {
        if ($b -eq 13) { $out.Add(13); $out.Add(10); continue }
        if ($b -ge 0x41 -and $b -le 0x5A) { $out.Add($b + 0x20); continue }   # $41-$5A -> a-z
        if ($b -ge 0xC1 -and $b -le 0xDA) { $out.Add($b - 0x80); continue }   # $C1-$DA -> A-Z
        $out.Add($b)
    }
} else {
    throw "petscii.ps1: say -To (ASCII to PETSCII) or -From (PETSCII to ASCII)"
}

[System.IO.File]::WriteAllBytes($Destination, $out.ToArray())
