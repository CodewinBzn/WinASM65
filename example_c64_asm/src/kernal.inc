; WinASM65 C64 - the KERNAL entry points and the few hardware cells the IDE uses.

CHROUT   = $FFD2        ; A = PETSCII character to print
CHRIN    = $FFCF        ; A = character read from the input channel
GETIN    = $FFE4        ; A = key from the keyboard buffer, 0 when none
SETLFS   = $FFBA        ; A = logical file, X = device, Y = secondary address
SETNAM   = $FFBD        ; A = name length, X/Y = name address
OPEN     = $FFC0
CLOSE    = $FFC3        ; A = logical file
CHKIN    = $FFC6        ; X = logical file, becomes the input channel
CHKOUT   = $FFC9        ; X = logical file, becomes the output channel
CLRCHN   = $FFCC        ; back to keyboard and screen
LOAD     = $FFD5
SAVE     = $FFD8
READST   = $FFB7        ; A = status byte of the last transfer
PLOT     = $FFF0        ; carry clear: set the cursor to X = row, Y = column
SCNKEY   = $FF9F

BANK_REG = $01          ; the 6510 port: which ROMs are visible
BANK_IDE = $36          ; BASIC ROM out, KERNAL and I/O in
BANK_ALL = $37          ; everything in: what BASIC expects

KEY_REPEAT = $028A      ; $80: every key repeats
VIC_MEMPTR = $D018      ; $17: lowercase character set, screen at $0400
VIC_BORDER = $D020
VIC_BACKGR = $D021
TEXT_COLOR = $0286      ; the colour CHROUT writes with

STATUS_ST  = $90        ; KERNAL status, mirrors READST
