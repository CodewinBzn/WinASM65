; macros.s - macros, .rep, .if, @names,
; anonymous labels and .include

        .org $0801

.macro store value, where
        lda #value
        sta where
.endmacro

.macro delay count
        ldx #count
@loop:  dex
        bne @loop
.endmacro

.macro twice
        inx
        inx
.endmacro

start:
        store 1, $D020
        store 2, $D021
        delay 10
        delay 20
        twice
i = 0
        .rep 3
        .byte i
i = i + 1
        .endrep
        .rep 2
        nop
        .endrep
VERBOSE = 1
        .if VERBOSE
        lda #'V'
        .else
        lda #'Q'
        .endif
        .if VERBOSE-1
        .byte 1, 2, 3
        .else
        .byte 9
        .endif
        .ifdef VERBOSE
        inc $D020
        .endif
        .ifndef NOPE
        dec $D020
        .endif
        .ifdef NOPE
        .error "never here"
        .endif
-       dex
        bne -
        beq +
        nop
+       ldy #4
--      dey
        bne --
        bne -
one:    nop
@skip:  inx
        bne @skip
two:    nop
@skip:  dex
        bne @skip
        .include "inc.s"
        .byte "end"
