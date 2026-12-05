; nes_rom.s - a whole NES cartridge:
; the iNES header, 16 KB of program at
; $C000 with its vectors, 8 KB of tiles.
; golden: bin
        .include "nes.inc"

        .org $0000
        .byte "NES", $1A
        .byte 1                ; PRG 16K
        .byte 1                 ; CHR 8K
        .byte 0, 0              ; NROM
        .dsb 8, 0

        .org $C000
reset:  sei
        cld
        ldx #$40
        stx APUFRAME
        ldx #$FF
        txs
        inx
        stx PPUCTRL
        stx PPUMASK
-       bit PPUSTATUS
        bpl -
-       bit PPUSTATUS
        bpl -
        ; the background colour
        lda #$3F
        sta PPUADDR
        lda #$00
        sta PPUADDR
        lda #$21
        sta PPUDATA
        lda #%00001000
        sta PPUMASK
loop:   jmp loop

nmi:    rti
irq:    rti

        .pad $FFFA
        .word nmi, reset, irq

        .dsb 8192, 0            ; tiles
