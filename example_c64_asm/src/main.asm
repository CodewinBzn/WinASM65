; WinASM65 C64 - an assembler with its editor, running on the Commodore 64.
;
; One unit. The PRG loads at $0801 as any BASIC program: a SYS line, then a
; boot that copies the IDE body up to $A000 (under the BASIC ROM, which is
; then banked out) and jumps to it. The body is emitted right after the boot
; in the file, at its final addresses: WinASM65 does not pad on a .org, so
; the bytes that follow body_src in the file are the bytes meant for $A000.

        .include "kernal.inc"
        .include "zp.inc"

IDE_BASE = $A000

; ---------------------------------------------------------------- boot

        .org $0801

basic_line:
        .word basic_end         ; link to the next line
        .word 10                ; line number
        .byte $9E               ; SYS
        .byte "2061"            ; = $080D: boot
        .byte 0                 ; end of line
basic_end:
        .word 0                 ; end of program

boot:
        sei
        lda #<body_src
        sta zp_src
        lda #>body_src
        sta zp_src+1
        lda #<IDE_BASE
        sta zp_dst
        lda #>IDE_BASE
        sta zp_dst+1
        lda #<body_len
        sta zp_len
        lda #>body_len
        sta zp_len+1
        ldy #0
@copy:
        lda (zp_src),y
        sta (zp_dst),y
        iny
        bne @next
        inc zp_src+1
        inc zp_dst+1
@next:
        ; count down the length, one byte per loop
        lda zp_len
        bne @dec_lo
        dec zp_len+1
@dec_lo:
        dec zp_len
        lda zp_len
        ora zp_len+1
        bne @copy

        lda #BANK_IDE
        sta BANK_REG
        cli
        jmp ide_start

body_src:

; ---------------------------------------------------------------- body

        .org IDE_BASE

ide_start:
        lda #$80
        sta KEY_REPEAT
        lda #0
        sta VIC_BORDER
        sta VIC_BACKGR
        lda #1
        sta TEXT_COLOR
        lda #$93                ; clear the screen
        jsr CHROUT

        ldx #0
@print:
        lda banner,x
        beq @wait
        jsr CHROUT
        inx
        bne @print

@wait:
        jsr GETIN
        beq @wait
        cmp #$51                ; Q: back to BASIC
        bne @wait
        sei
        lda #BANK_ALL
        sta BANK_REG
        cli
        jmp $FCE2               ; KERNAL reset: a clean BASIC

banner:
        .byte $0D, "  WINASM65 C64  -  M0 BOOT", $0D, $0D
        .byte "  IDE BODY AT $A000, BASIC BANKED OUT", $0D
        .byte "  PRESS Q TO RESET", $0D, 0

ide_end:

body_len = ide_end - IDE_BASE
