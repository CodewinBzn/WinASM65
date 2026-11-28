; WinASM65 C64 - classifying the characters of a line, for the colours.
;
; One pass over a line record gives each cell a colour. The states follow
; the shape of a line: a label at column 0, then a mnemonic or a directive,
; then the operand, where numbers, strings, names and operators alternate,
; until a comment takes the rest. The same shape is what the assembler
; reads; this is its colour-only reading.
;
; Input:  zp_line_ptr -> [len][chars...] (or the line buffer), X = row
; Output: the row's 40 screen cells and colour cells

; the colours
COL_LABEL   = 13        ; light green
COL_MNEMO   = 1         ; white
COL_DIRECT  = 7         ; yellow
COL_NUMBER  = 3         ; cyan
COL_STRING  = 8         ; orange
COL_COMMENT = 12        ; grey
COL_OPERATOR = 14       ; light blue
COL_SYMBOL  = 15        ; light grey
COL_TEXT    = 15        ; plain text, prompts
COL_STATUS  = 12        ; the status line
COL_ERROR   = 2         ; red

; the colourer's states
ST_START    = 0         ; column 0: a label or blanks
ST_AFTER_LABEL = 1      ; blanks before the instruction
ST_INSTR    = 2         ; inside the mnemonic or directive word
ST_OPERAND  = 3         ; blanks or operators in the operand
ST_WORD     = 4         ; inside a name in the operand
ST_NUMBER   = 5         ; inside a number
ST_STRING   = 6         ; inside "..."
ST_COMMENT  = 7         ; after ;
ST_LABEL    = 8         ; inside the label word

; Draws one line record on screen row X with its colours.
; zp_line_ptr -> record. A pointer of 0 means the line buffer.
draw_row:
        stx zp_row
        jsr row_address         ; zp_scr, zp_colp
        lda zp_line_ptr
        ora zp_line_ptr+1
        bne @from_ptr
        lda #<line_buf
        sta zp_line_ptr
        lda #>line_buf
        sta zp_line_ptr+1
@from_ptr:
        ldy #0
        lda (zp_line_ptr),y     ; the length
        sta zp_len
        lda #ST_START
        sta zp_state
        lda #COL_TEXT
        sta zp_colour
        ldx #0                  ; X = column
@cell:
        cpx zp_len
        bcs @blank
        txa
        tay
        iny                     ; chars start at +1
        lda (zp_line_ptr),y
        sta zp_tmp              ; the character
        jsr classify            ; sets zp_colour, may change zp_state
        lda zp_tmp
        jsr petscii_to_screen   ; A = screen code
        txa
        tay
        lda zp_tmp+1
        sta (zp_scr),y
        lda zp_colour
        sta (zp_colp),y
        inx
        cpx #40
        bne @cell
        rts
@blank:
        txa
        tay
        lda #$20
        sta (zp_scr),y
        lda #COL_TEXT
        sta (zp_colp),y
        inx
        cpx #40
        bne @blank
        rts

; One character in zp_tmp, at column X of the line: decides its colour from
; the state, then the state after it. A character that opens a comment or a
; string is coloured with what it opens.
classify:
        lda zp_tmp
        cmp #';'
        bne @not_comment
        lda zp_state
        cmp #ST_STRING
        beq @in_string
        lda #ST_COMMENT
        sta zp_state
@comment:
        lda #COL_COMMENT
        sta zp_colour
        rts
@not_comment:
        lda zp_state            ; (Y is free here; X is the column being drawn)
        asl
        tay
        lda @state_table,y
        sta zp_tmp+2
        lda @state_table+1,y
        sta zp_tmp+3
        jmp (zp_tmp+2)

@state_table:
        .word @at_start         ; ST_START
        .word @before_instr     ; ST_AFTER_LABEL
        .word @in_instr         ; ST_INSTR
        .word @operand          ; ST_OPERAND
        .word @in_word          ; ST_WORD
        .word @in_number        ; ST_NUMBER
        .word @in_string        ; ST_STRING
        .word @comment          ; ST_COMMENT
        .word @in_label         ; ST_LABEL

@in_string:
        lda #COL_STRING
        sta zp_colour
        lda zp_tmp
        cmp #'"'
        bne @rts
        lda zp_state
        cmp #ST_STRING
        bne @open_string
        lda #ST_OPERAND         ; the closing quote
        sta zp_state
@rts:
        rts
@open_string:
        lda #ST_STRING
        sta zp_state
        rts

@at_start:
        lda zp_tmp
        cmp #' '
        bne @not_blank
        jmp @to_after_label
@not_blank:
        cmp #'.'
        beq @col0_instr         ; a directive at column 0
        cmp #'*'
        bne @col0_label         ; *= at column 0
@col0_instr:
        jmp @start_instr
@col0_label:
        lda #ST_LABEL
        sta zp_state
        lda #COL_LABEL
        sta zp_colour
        rts
@to_after_label:
        lda #ST_AFTER_LABEL
        sta zp_state
        lda #COL_TEXT
        sta zp_colour
        rts

@in_label:
        lda #COL_LABEL
        sta zp_colour
        lda zp_tmp
        cmp #' '
        beq @to_after_label
        cmp #'='
        beq @label_equals
        rts
@label_equals:
        lda #ST_OPERAND         ; NAME = expr: the rest is an operand
        sta zp_state
        lda #COL_OPERATOR
        sta zp_colour
        rts

@before_instr:
        lda zp_tmp
        cmp #' '
        beq @plain
        cmp #'='
        beq @label_equals
@start_instr:
        lda #ST_INSTR
        sta zp_state
        jsr instr_colour
        rts
@plain:
        lda #COL_TEXT
        sta zp_colour
        rts

@in_instr:
        lda zp_tmp
        cmp #' '
        beq @to_operand
        jsr instr_colour
        rts
@to_operand:
        lda #ST_OPERAND
        sta zp_state
        lda #COL_TEXT
        sta zp_colour
        rts

@operand:
        lda zp_tmp
        cmp #'"'
        bne @not_quote
        jmp @in_string
@not_quote:
        jsr is_digit_start
        bcs @start_number
        jsr is_name_char
        bcs @start_word
        cmp #' '
        beq @plain
        lda #COL_OPERATOR
        sta zp_colour
        rts
@start_number:
        lda #ST_NUMBER
        sta zp_state
        lda #COL_NUMBER
        sta zp_colour
        rts
@start_word:
        lda #ST_WORD
        sta zp_state
        lda #COL_SYMBOL
        sta zp_colour
        rts

@in_word:
        lda zp_tmp
        jsr is_name_char
        bcs @symbol
        lda #ST_OPERAND
        sta zp_state
        jmp @operand
@symbol:
        lda #COL_SYMBOL
        sta zp_colour
        rts

@in_number:
        lda zp_tmp
        jsr is_number_char
        bcs @number
        lda #ST_OPERAND
        sta zp_state
        jmp @operand
@number:
        lda #COL_NUMBER
        sta zp_colour
        rts

; The colour of the instruction word: the whole word is read from the line
; at the first character, so a known mnemonic is white from its first letter.
; X = column of the current character.
instr_colour:
        lda zp_tmp
        cmp #'.'
        beq @directive
        cmp #'*'
        beq @directive
        ; find the start of the word: scan back while name chars
        jsr word_is_mnemonic
        bcs @mnemonic
        lda #COL_SYMBOL         ; an unknown word: a macro call, say
        sta zp_colour
        rts
@directive:
        lda #COL_DIRECT
        sta zp_colour
        rts
@mnemonic:
        lda #COL_MNEMO
        sta zp_colour
        rts

; Carry set when the three characters starting at the word around column X
; form a mnemonic. The word starts where the instruction state began: the
; colourer enters ST_INSTR on the first character, so the start is X minus
; the characters already classified in this state; they are counted in
; zp_tmp+1 by the caller. Simpler: scan back from X to the previous space.
word_is_mnemonic:
        txa
        pha
        tay                     ; Y = X: index of the char at column X-1
@back:
        cpy #0
        beq @at_word
        lda (zp_line_ptr),y     ; column Y-1 (chars start at +1)
        cmp #' '
        beq @at_word
        dey
        jmp @back
@at_word:
        ; Y = start column; the word is 3 letters then a space or the end
        iny
        lda (zp_line_ptr),y
        jsr fold_upper
        sta zp_tmp+1
        iny
        lda (zp_line_ptr),y
        jsr fold_upper
        sta zp_tmp+2
        iny
        lda (zp_line_ptr),y
        jsr fold_upper
        sta zp_tmp+3
        ; the character after must end the word
        iny
        tya
        sec
        sbc #1
        cmp zp_len              ; index of 4th char >= len: end of line
        bcs @lookup
        lda (zp_line_ptr),y
        jsr is_name_char
        bcs @no
@lookup:
        ldy #0
@scan:
        lda mnemonics,y
        beq @no
        cmp zp_tmp+1
        bne @skip
        lda mnemonics+1,y
        cmp zp_tmp+2
        bne @skip
        lda mnemonics+2,y
        cmp zp_tmp+3
        bne @skip
        pla
        tax
        sec
        rts
@skip:
        iny
        iny
        iny
        bne @scan
@no:
        pla
        tax
        clc
        rts

; A shifted PETSCII letter ($C1-$DA) folded to its unshifted code ($41-$5A).
fold_upper:
        cmp #$C1
        bcc @done
        cmp #$DB
        bcs @done
        and #$7F
@done:
        rts

; Carry set when A can be part of a name: a letter, a digit, _ or @.
is_name_char:
        cmp #'_'
        beq @yes
        cmp #'@'
        beq @yes
        jsr is_letter
        bcs @yes
        jsr is_digit
        bcs @yes
        clc
        rts
@yes:
        sec
        rts

; Carry set for a letter: $41-$5A unshifted or $C1-$DA shifted.
is_letter:
        cmp #$41
        bcc @no
        cmp #$5B
        bcc @yes
        cmp #$C1
        bcc @no
        cmp #$DB
        bcc @yes
@no:
        clc
        rts
@yes:
        sec
        rts

is_digit:
        cmp #'0'
        bcc @no
        cmp #'9'+1
        bcs @no
        sec
        rts
@no:
        clc
        rts

; Carry set when A starts a number: a digit, $, % or a quote for 'c'.
is_digit_start:
        cmp #'$'
        beq @yes
        cmp #'%'
        beq @yes
        cmp #$27                ; '
        beq @yes
        jsr is_digit
        rts
@yes:
        sec
        rts

; Carry set when A continues a number: a digit, a letter (hex), or a quote.
is_number_char:
        cmp #$27
        beq @yes
        jsr is_letter
        bcs @yes
        jsr is_digit
        rts
@yes:
        sec
        rts

; The 56 mnemonics of the 6502, three letters each, ended by a zero.
mnemonics:
        .byte "ADC", "AND", "ASL", "BCC", "BCS", "BEQ", "BIT", "BMI"
        .byte "BNE", "BPL", "BRK", "BVC", "BVS", "CLC", "CLD", "CLI"
        .byte "CLV", "CMP", "CPX", "CPY", "DEC", "DEX", "DEY", "EOR"
        .byte "INC", "INX", "INY", "JMP", "JSR", "LDA", "LDX", "LDY"
        .byte "LSR", "NOP", "ORA", "PHA", "PHP", "PLA", "PLP", "ROL"
        .byte "ROR", "RTI", "RTS", "SBC", "SEC", "SED", "SEI", "STA"
        .byte "STX", "STY", "TAX", "TAY", "TSX", "TXA", "TXS", "TYA"
        .byte 0
