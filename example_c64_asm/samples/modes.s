; modes.s - every addressing mode, the
; forward-reference rule, expressions
; and the data directives

ZP      = $FB
ABS     = $1234
TEN     = 10

        .org $0801
start:  lda #TEN+2
        lda #<ABS
        lda #>ABS
        lda ZP
        lda ZP,x
        ldx ZP,y
        lda ABS
        lda ABS,x
        lda ABS,y
        lda (ZP,x)
        lda (ZP),y
        jmp (ABS)
        asl
        asl a
        asl ZP
        rol ABS,x
        bit ZP
        bit ABS
        stx ZP,y
        sty ZP,x
        cpx #1
        cpy ABS
        inc ZP,x
        dec ABS,x
        nop
        rts
        ; a later label assembles
        ; absolute, as WinASM65 does
        lda later
        lda later,x
        jsr later
        beq later
        bne start
later:  lda #$10 ; zero page constant
        lda before
        sta before
before = $80
        lda before
        lda ZP+1
        lda (ZP*2)&$FF
        lda ABS/2|1
        lda #(TEN*TEN)%7
        lda #TEN<<2
        lda #ABS>>8
        lda #-1
        lda #'A'
        lda #%1010
        lda #~0
@loop:  dex
        bne @loop
table:  .word start, later, ABS
        .byte 1, 2, 3, "ab", 'c'
        .dsb 3, $EA
        .align 16
        .pad $0880, $FF
        .res 4
        .byte $FF
        .end
        .byte "not assembled"
