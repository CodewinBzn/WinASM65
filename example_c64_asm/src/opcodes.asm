; WinASM65 C64 - the 6502 instruction set, as a table.
;
; An entry is 7 bytes: the three letters, a class, the base opcode, and a
; 16-bit mask of the addressing modes the instruction accepts. The class says
; how the mode's bits are folded into the opcode: for the three regular
; groups the mode gives the bbb bits, opcode = base | bbb << 2; the others
; are a single opcode, or two for JMP. Every irregularity of the 6502 (STA
; without immediate, LDX indexed by Y, BIT with two modes) lives in the
; mask alone, which keeps the encoder free of special cases.

; the addressing modes, as bit numbers and as masks
MODE_IMP  = 0
MODE_ACC  = 1
MODE_IMM  = 2
MODE_ZP   = 3
MODE_ZPX  = 4
MODE_ZPY  = 5
MODE_ABS  = 6
MODE_ABSX = 7
MODE_ABSY = 8
MODE_IND  = 9
MODE_INDX = 10
MODE_INDY = 11
MODE_REL  = 12

M_IMP  = 1
M_ACC  = 2
M_IMM  = 4
M_ZP   = 8
M_ZPX  = 16
M_ZPY  = 32
M_ABS  = 64
M_ABSX = 128
M_ABSY = 256
M_IND  = 512
M_INDX = 1024
M_INDY = 2048
M_REL  = 4096

; the classes
C_IMP    = 0            ; one opcode, no operand
C_BRANCH = 1            ; one opcode, a relative operand
C_G1     = 2            ; cc = 01: ORA AND EOR ADC STA LDA CMP SBC
C_G2     = 3            ; cc = 10: ASL ROL LSR ROR STX LDX DEC INC
C_G3     = 4            ; cc = 00: BIT STY LDY CPY CPX
C_JMP    = 5            ; $4C absolute, $6C indirect
C_JSR    = 6            ; $20 absolute

OP_SIZE = 7
OP_COUNT = 56

M_G1    = M_IMM | M_ZP | M_ZPX | M_ABS | M_ABSX | M_ABSY | M_INDX | M_INDY
M_SHIFT = M_ACC | M_ZP | M_ZPX | M_ABS | M_ABSX
M_RMW   = M_ZP | M_ZPX | M_ABS | M_ABSX

opcode_table:
        .byte "ADC", C_G1, $61
        .word M_G1
        .byte "AND", C_G1, $21
        .word M_G1
        .byte "ASL", C_G2, $02
        .word M_SHIFT
        .byte "BCC", C_BRANCH, $90
        .word M_REL
        .byte "BCS", C_BRANCH, $B0
        .word M_REL
        .byte "BEQ", C_BRANCH, $F0
        .word M_REL
        .byte "BIT", C_G3, $20
        .word M_ZP | M_ABS
        .byte "BMI", C_BRANCH, $30
        .word M_REL
        .byte "BNE", C_BRANCH, $D0
        .word M_REL
        .byte "BPL", C_BRANCH, $10
        .word M_REL
        .byte "BRK", C_IMP, $00
        .word M_IMP
        .byte "BVC", C_BRANCH, $50
        .word M_REL
        .byte "BVS", C_BRANCH, $70
        .word M_REL
        .byte "CLC", C_IMP, $18
        .word M_IMP
        .byte "CLD", C_IMP, $D8
        .word M_IMP
        .byte "CLI", C_IMP, $58
        .word M_IMP
        .byte "CLV", C_IMP, $B8
        .word M_IMP
        .byte "CMP", C_G1, $C1
        .word M_G1
        .byte "CPX", C_G3, $E0
        .word M_IMM | M_ZP | M_ABS
        .byte "CPY", C_G3, $C0
        .word M_IMM | M_ZP | M_ABS
        .byte "DEC", C_G2, $C2
        .word M_RMW
        .byte "DEX", C_IMP, $CA
        .word M_IMP
        .byte "DEY", C_IMP, $88
        .word M_IMP
        .byte "EOR", C_G1, $41
        .word M_G1
        .byte "INC", C_G2, $E2
        .word M_RMW
        .byte "INX", C_IMP, $E8
        .word M_IMP
        .byte "INY", C_IMP, $C8
        .word M_IMP
        .byte "JMP", C_JMP, $4C
        .word M_ABS | M_IND
        .byte "JSR", C_JSR, $20
        .word M_ABS
        .byte "LDA", C_G1, $A1
        .word M_G1
        .byte "LDX", C_G2, $A2
        .word M_IMM | M_ZP | M_ZPY | M_ABS | M_ABSY
        .byte "LDY", C_G3, $A0
        .word M_IMM | M_ZP | M_ZPX | M_ABS | M_ABSX
        .byte "LSR", C_G2, $42
        .word M_SHIFT
        .byte "NOP", C_IMP, $EA
        .word M_IMP
        .byte "ORA", C_G1, $01
        .word M_G1
        .byte "PHA", C_IMP, $48
        .word M_IMP
        .byte "PHP", C_IMP, $08
        .word M_IMP
        .byte "PLA", C_IMP, $68
        .word M_IMP
        .byte "PLP", C_IMP, $28
        .word M_IMP
        .byte "ROL", C_G2, $22
        .word M_SHIFT
        .byte "ROR", C_G2, $62
        .word M_SHIFT
        .byte "RTI", C_IMP, $40
        .word M_IMP
        .byte "RTS", C_IMP, $60
        .word M_IMP
        .byte "SBC", C_G1, $E1
        .word M_G1
        .byte "SEC", C_IMP, $38
        .word M_IMP
        .byte "SED", C_IMP, $F8
        .word M_IMP
        .byte "SEI", C_IMP, $78
        .word M_IMP
        .byte "STA", C_G1, $81
        .word M_G1 & ~M_IMM
        .byte "STX", C_G2, $82
        .word M_ZP | M_ZPY | M_ABS
        .byte "STY", C_G3, $80
        .word M_ZP | M_ZPX | M_ABS
        .byte "TAX", C_IMP, $AA
        .word M_IMP
        .byte "TAY", C_IMP, $A8
        .word M_IMP
        .byte "TSX", C_IMP, $BA
        .word M_IMP
        .byte "TXA", C_IMP, $8A
        .word M_IMP
        .byte "TXS", C_IMP, $9A
        .word M_IMP
        .byte "TYA", C_IMP, $98
        .word M_IMP

; bbb for each mode, in group 1 (cc = 01), $FF when the mode has no code
bbb_g1:
        .byte $FF, $FF, 2, 1, 5, $FF, 3, 7, 6, $FF, 0, 4, $FF
; bbb for each mode in groups 2 and 3 (cc = 10 and 00); ZPY and ABSY take
; the codes of ZPX and ABSX, which is how LDX and STX are encoded
bbb_g23:
        .byte $FF, 2, 0, 1, 5, 5, 3, 7, 7, $FF, $FF, $FF, $FF
; the size of an instruction in each mode
mode_size:
        .byte 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 2, 2, 2

; Looks the three letters in name_tmp (upper case) up. Carry set and
; zp_opc -> the entry when found.
opcode_lookup:
        lda #<opcode_table
        sta zp_opc
        lda #>opcode_table
        sta zp_opc+1
        ldx #OP_COUNT
@entry:
        ldy #0
        lda (zp_opc),y
        cmp name_tmp+1
        bne @next
        iny
        lda (zp_opc),y
        cmp name_tmp+2
        bne @next
        iny
        lda (zp_opc),y
        cmp name_tmp+3
        bne @next
        sec
        rts
@next:
        lda zp_opc
        clc
        adc #OP_SIZE
        sta zp_opc
        bcc @same
        inc zp_opc+1
@same:
        dex
        bne @entry
        clc
        rts

; ---------------------------------------------------------------- directives

; The directive names, each [len][chars], ended by a 0 length; the handler
; addresses follow in the same order (asm.asm). Looked up on name_tmp.
D_ORG    = 0
D_BYTE   = 1
D_WORD   = 2
D_DSB    = 3
D_RES    = 4
D_ALIGN  = 5
D_PAD    = 6
D_INCLUDE = 7
D_INCBIN = 8
D_IF     = 9
D_ELSE   = 10
D_ENDIF  = 11
D_IFDEF  = 12
D_IFNDEF = 13
D_REP    = 14
D_ENDREP = 15
D_MACRO  = 16
D_ENDMACRO = 17
D_ERROR  = 18
D_END    = 19
D_MEMAREA = 20

directive_names:
        .byte 3, "ORG"
        .byte 4, "BYTE"
        .byte 4, "WORD"
        .byte 3, "DSB"
        .byte 3, "RES"
        .byte 5, "ALIGN"
        .byte 3, "PAD"
        .byte 7, "INCLUDE"
        .byte 6, "INCBIN"
        .byte 2, "IF"
        .byte 4, "ELSE"
        .byte 5, "ENDIF"
        .byte 5, "IFDEF"
        .byte 6, "IFNDEF"
        .byte 3, "REP"
        .byte 6, "ENDREP"
        .byte 5, "MACRO"
        .byte 8, "ENDMACRO"
        .byte 5, "ERROR"
        .byte 3, "END"
        .byte 7, "MEMAREA"
        .byte 0
; the aliases, each mapped to a number above
directive_aliases:
        .byte 2, "DB", D_BYTE
        .byte 3, "BYT", D_BYTE
        .byte 2, "DW", D_WORD
        .byte 4, "ADDR", D_WORD
        .byte 2, "DS", D_DSB
        .byte 4, "FILL", D_DSB
        .byte 4, "REPT", D_REP
        .byte 4, "ENDR", D_ENDREP
        .byte 4, "ENDM", D_ENDMACRO
        .byte 0

; name_tmp (without the dot) -> A = directive number, carry set; or carry clear.
directive_lookup:
        lda #<directive_names
        sta zp_src
        lda #>directive_names
        sta zp_src+1
        lda #0
        sta zp_tmp+2            ; the number
@entry:
        ldy #0
        lda (zp_src),y
        beq @aliases
        cmp name_tmp
        bne @skip
        ; compare the letters
        tax
        ldy #1
@cmp:
        lda (zp_src),y
        cmp name_tmp,y
        bne @skip
        iny
        dex
        bne @cmp
        lda zp_tmp+2
        sec
        rts
@skip:
        ldy #0
        lda (zp_src),y
        clc
        adc #1
        adc zp_src
        sta zp_src
        bcc @s
        inc zp_src+1
@s:
        inc zp_tmp+2
        jmp @entry
@aliases:
        lda #<directive_aliases
        sta zp_src
        lda #>directive_aliases
        sta zp_src+1
@alias:
        ldy #0
        lda (zp_src),y
        beq @none
        cmp name_tmp
        bne @askip
        tax
        ldy #1
@acmp:
        lda (zp_src),y
        cmp name_tmp,y
        bne @askip
        iny
        dex
        bne @acmp
        lda (zp_src),y          ; the number after the letters
        sec
        rts
@askip:
        ldy #0
        lda (zp_src),y
        clc
        adc #2
        adc zp_src
        sta zp_src
        bcc @as
        inc zp_src+1
@as:
        jmp @alias
@none:
        clc
        rts
