; demo.s - hello, then a flashing border
; assembles on the C64 and on the PC

CHROUT  = $FFD2
BORDER  = $D020

        .org $0801
        .word next, 10
        .byte $9E, "2061", 0
next:   .word 0

start:  ldx #0
loop:   lda text,x
        beq flash
        jsr CHROUT
        inx
        bne loop
flash:  inc BORDER
        jmp flash

text:   .byte $0D, "HELLO FROM THE C64"
        .byte $0D, 0
