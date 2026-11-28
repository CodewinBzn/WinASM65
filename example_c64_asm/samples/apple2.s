; apple2.s - a 65C02 program for the
; Apple IIe, at $0800 ("BRUN")
; golden: bin -cpu 65c02
        .cpu 65c02
COUT    = $FDED
HOME    = $FC58
PTR     = $06

        .org $0800
start:  jsr HOME
        stz PTR
        lda #>text
        sta PTR+1
        lda #<text
        sta PTR
        ldy #0
-       lda (PTR),y
        beq +
        ora #$80
        jsr COUT
        iny
        bra -
+       phx
        phy
        ldx #3
        inc a
        dec a
        bit #1
        stz $0400,x
        tsb PTR
        trb PTR
        ply
        plx
        jmp (table,x)
        rts
table:  .word start
text:   .byte "HELLO, APPLE", 0
