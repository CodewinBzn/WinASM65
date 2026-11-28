; WinASM65 C64 - expressions: 16-bit integers read from asm_line at zp_pos.
;
; The precedence levels are WinASM65's, highest last:
;   level 0: |      level 1: ^      level 2: &      level 3: << >>
;   level 4: + -    level 5: * / %  then the unary < > - + ~ and the atoms:
;   a number ($hex, %binary, decimal, 'c'), *, a name, or (expression).
; Each level is one recursion: lhs = next level, then while the operator
; at this level follows, rhs = next level and combine. The value is in
; zp_val; a missing operand or a bad character sets zp_err.

; Reads an expression. Carry set on error (zp_err says which).
expr_read:
        lda #0
        sta zp_fwd
        sta zp_level
        jsr expr_level
        lda zp_err
        bne @err
        clc
        rts
@err:
        sec
        rts

; Evaluates the level in zp_level.
expr_level:
        lda zp_level
        cmp #6
        bcc @binary
        jmp expr_unary
@binary:
        inc zp_level
        jsr expr_level          ; lhs
        dec zp_level
        lda zp_err
        bne @done
@more:
        jsr skip_spaces
        jsr peek_char
        ldx zp_level
        jsr operator_at_level   ; carry set: A = operator code, consumed
        bcc @done
        pha                     ; the operator
        lda zp_val
        pha
        lda zp_val+1
        pha                     ; lhs saved
        inc zp_level
        jsr expr_level          ; rhs
        dec zp_level
        pla
        sta zp_tmp+1
        pla
        sta zp_tmp              ; zp_tmp = lhs, zp_val = rhs
        pla
        tax                     ; the operator
        lda zp_err
        bne @done
        jsr apply_operator
        jmp @more
@done:
        rts

; The operator of level X at zp_pos, if any: consumed, carry set, A = code.
; Codes: 0 |, 1 ^, 2 &, 3 <<, 4 >>, 5 +, 6 -, 7 *, 8 /, 9 %.
operator_at_level:
        cpx #0
        bne @l1
        cmp #'|'
        bne @no
        lda #0
        beq @one
@l1:
        cpx #1
        bne @l2
        cmp #'^'
        bne @no
        lda #1
        bne @one
@l2:
        cpx #2
        bne @l3
        cmp #'&'
        bne @no
        lda #2
        bne @one
@l3:
        cpx #3
        bne @l4
        cmp #'<'
        beq @shl
        cmp #'>'
        bne @no
        jsr next_char
        jsr peek_char
        cmp #'>'
        bne @back
        jsr next_char
        lda #4
        sec
        rts
@shl:
        jsr next_char
        jsr peek_char
        cmp #'<'
        bne @back
        jsr next_char
        lda #3
        sec
        rts
@back:
        dec zp_pos              ; a lone < or >: not ours
        clc
        rts
@l4:
        cpx #4
        bne @l5
        cmp #'+'
        beq @plus
        cmp #'-'
        bne @no
        lda #6
        bne @one
@plus:
        lda #5
        bne @one
@l5:
        cmp #'*'
        beq @mul
        cmp #'/'
        beq @div
        cmp #'%'
        bne @no
        lda #9
        bne @one
@mul:
        lda #7
        bne @one
@div:
        lda #8
@one:
        pha
        jsr next_char
        pla
        sec
        rts
@no:
        clc
        rts

; zp_val = zp_tmp (lhs) <op X> zp_val (rhs).
apply_operator:
        cpx #0
        bne @x1
        lda zp_tmp
        ora zp_val
        sta zp_val
        lda zp_tmp+1
        ora zp_val+1
        sta zp_val+1
        rts
@x1:
        cpx #1
        bne @x2
        lda zp_tmp
        eor zp_val
        sta zp_val
        lda zp_tmp+1
        eor zp_val+1
        sta zp_val+1
        rts
@x2:
        cpx #2
        bne @x3
        lda zp_tmp
        and zp_val
        sta zp_val
        lda zp_tmp+1
        and zp_val+1
        sta zp_val+1
        rts
@x3:
        cpx #3
        bne @x4
        ; lhs << rhs
        ldx zp_val
        lda zp_tmp
        sta zp_val
        lda zp_tmp+1
        sta zp_val+1
        cpx #16
        bcs @zero
@shl:
        dex
        bmi @done
        asl zp_val
        rol zp_val+1
        jmp @shl
@x4:
        cpx #4
        bne @x5
        ldx zp_val
        lda zp_tmp
        sta zp_val
        lda zp_tmp+1
        sta zp_val+1
        cpx #16
        bcs @zero
@shr:
        dex
        bmi @done
        lsr zp_val+1
        ror zp_val
        jmp @shr
@zero:
        lda #0
        sta zp_val
        sta zp_val+1
@done:
        rts
@x5:
        cpx #5
        bne @x6
        lda zp_tmp
        clc
        adc zp_val
        sta zp_val
        lda zp_tmp+1
        adc zp_val+1
        sta zp_val+1
        rts
@x6:
        cpx #6
        bne @x7
        lda zp_tmp
        sec
        sbc zp_val
        sta zp_val
        lda zp_tmp+1
        sbc zp_val+1
        sta zp_val+1
        rts
@x7:
        cpx #7
        bne @x8
        jmp multiply
@x8:
        cpx #8
        bne @x9
        jsr divide
        lda zp_tmp+2            ; the quotient
        sta zp_val
        lda zp_tmp+3
        sta zp_val+1
        rts
@x9:
        jsr divide              ; the remainder stays in zp_tmp
        lda zp_tmp
        sta zp_val
        lda zp_tmp+1
        sta zp_val+1
        rts

; zp_val = zp_tmp * zp_val (low 16 bits).
multiply:
        lda #0
        sta zp_tmp+2
        sta zp_tmp+3
        ldx #16
@bit:
        lsr zp_val+1
        ror zp_val
        bcc @skip
        lda zp_tmp+2
        clc
        adc zp_tmp
        sta zp_tmp+2
        lda zp_tmp+3
        adc zp_tmp+1
        sta zp_tmp+3
@skip:
        asl zp_tmp
        rol zp_tmp+1
        dex
        bne @bit
        lda zp_tmp+2
        sta zp_val
        lda zp_tmp+3
        sta zp_val+1
        rts

; zp_tmp / zp_val: quotient in zp_tmp+2, remainder in zp_tmp. Division by
; zero is an error.
divide:
        lda zp_val
        ora zp_val+1
        beq @by_zero
        lda #0
        sta zp_tmp+2
        sta zp_tmp+3
        sta zp_num              ; the running remainder
        sta zp_num+1
        ldx #16
@bit:
        asl zp_tmp
        rol zp_tmp+1
        rol zp_num
        rol zp_num+1
        lda zp_num
        sec
        sbc zp_val
        tay
        lda zp_num+1
        sbc zp_val+1
        bcc @no
        sta zp_num+1
        sty zp_num
        inc zp_tmp+2
@no:
        asl zp_tmp+2
        rol zp_tmp+3
        dex
        bne @bit
        lsr zp_tmp+3            ; one shift too many above
        ror zp_tmp+2
        lda zp_num
        sta zp_tmp
        lda zp_num+1
        sta zp_tmp+1
        rts
@by_zero:
        lda #ERR_DIV_ZERO
        sta zp_err
        rts

; The unary operators and the atoms.
expr_unary:
        jsr skip_spaces
        jsr peek_char
        cmp #'<'
        beq @low
        cmp #'>'
        beq @high
        cmp #'-'
        beq @minus
        cmp #'+'
        beq @plus
        cmp #'~'
        beq @not
        jmp expr_atom
@minus:
        ldx #0
        beq @signs
@plus:
        ldx #1
@signs:
        ; a run of the same sign followed by nothing that starts a value
        ; is an anonymous label: - the previous one, + the next, -- and
        ; ++ the ones beyond
        stx zp_tmp+3
        sta zp_tmp+2
        lda #0
        sta zp_len              ; the run length (Y is peek_char's)
@run:
        inc zp_len
        jsr next_char
        jsr peek_char
        cmp zp_tmp+2
        beq @run
        jsr starts_value
        bcs @operators
        ldx zp_tmp+3
        ldy zp_len
        jmp anon_reference
@operators:
        ; back to the first sign: unary operators after all
        lda zp_pos
        sec
        sbc zp_len
        sta zp_pos
        jsr peek_char
        cmp #'-'
        beq @neg
        jmp @pos
@low:
        jsr next_char
        jsr expr_unary
        lda #0
        sta zp_val+1
        rts
@high:
        jsr next_char
        jsr expr_unary
        lda zp_val+1
        sta zp_val
        lda #0
        sta zp_val+1
        rts
@neg:
        jsr next_char
        jsr expr_unary
        lda #0
        sec
        sbc zp_val
        sta zp_val
        lda #0
        sbc zp_val+1
        sta zp_val+1
        rts
@pos:
        jsr next_char
        jmp expr_unary
@not:
        jsr next_char
        jsr expr_unary
        lda zp_val
        eor #$FF
        sta zp_val
        lda zp_val+1
        eor #$FF
        sta zp_val+1
        rts

; Carry set when A starts a value: a digit, $, %, ', *, (, a name, or a
; unary operator.
starts_value:
        cmp #'$'
        beq @yes
        cmp #'%'
        beq @yes
        cmp #$27
        beq @yes
        cmp #'*'
        beq @yes
        cmp #'('
        beq @yes
        cmp #'<'
        beq @yes
        cmp #'>'
        beq @yes
        cmp #'~'
        beq @yes
        cmp #'-'
        beq @yes
        cmp #'+'
        beq @yes
        jsr is_digit
        bcs @yes
        jsr is_name_char
        rts
@yes:
        sec
        rts

; A number, *, a name or a parenthesis.
expr_atom:
        jsr peek_char
        cmp #'$'
        beq @hex
        cmp #'%'
        beq @j_bin
        cmp #$27                ; '
        beq @char
        cmp #'*'
        beq @pc
        cmp #'('
        beq @paren
        jsr is_digit
        bcs @j_dec
        jsr is_name_char
        bcs @j_name
        lda #ERR_SYNTAX
        sta zp_err
        rts
@j_bin:
        jmp @bin
@j_dec:
        jmp @dec
@j_name:
        jmp @name

@pc:
        jsr next_char
        lda zp_pc
        sta zp_val
        lda zp_pc+1
        sta zp_val+1
        rts

@paren:
        jsr next_char
        inc zp_level            ; a fresh expression inside
        lda zp_level
        pha
        lda #0
        sta zp_level
        jsr expr_level
        pla
        sta zp_level
        dec zp_level
        jsr skip_spaces
        jsr peek_char
        cmp #')'
        bne @syntax
        jsr next_char
        rts
@syntax:
        lda #ERR_SYNTAX
        sta zp_err
        rts

@char:
        jsr next_char
        jsr peek_char
        jsr petscii_to_ascii    ; 'A' is $41 on both sides
        sta zp_val
        lda #0
        sta zp_val+1
        jsr next_char
        jsr peek_char
        cmp #$27
        bne @syntax
        jsr next_char
        rts

@hex:
        jsr next_char
        lda #0
        sta zp_val
        sta zp_val+1
        ldx #0                  ; digits read
@hexdigit:
        jsr peek_char
        jsr hex_digit_value
        bcc @hexend
        asl zp_val
        rol zp_val+1
        asl zp_val
        rol zp_val+1
        asl zp_val
        rol zp_val+1
        asl zp_val
        rol zp_val+1
        ora zp_val
        sta zp_val
        inx
        jsr next_char
        jmp @hexdigit
@hexend:
        cpx #0
        beq @syntax
        rts

@bin:
        jsr next_char
        lda #0
        sta zp_val
        sta zp_val+1
        ldx #0
@bindigit:
        jsr peek_char
        cmp #'0'
        beq @bin0
        cmp #'1'
        bne @binend
        sec
        bcs @binshift
@bin0:
        clc
@binshift:
        rol zp_val
        rol zp_val+1
        inx
        jsr next_char
        jmp @bindigit
@binend:
        cpx #0
        beq @syntax
        rts

@dec:
        lda #0
        sta zp_val
        sta zp_val+1
@decdigit:
        jsr peek_char
        jsr is_digit
        bcc @decend
        sec
        sbc #'0'
        pha
        ; val = val * 10
        lda zp_val
        sta zp_tmp
        lda zp_val+1
        sta zp_tmp+1
        asl zp_val
        rol zp_val+1
        asl zp_val
        rol zp_val+1
        lda zp_val
        clc
        adc zp_tmp
        sta zp_val
        lda zp_val+1
        adc zp_tmp+1
        sta zp_val+1
        asl zp_val
        rol zp_val+1
        pla
        clc
        adc zp_val
        sta zp_val
        bcc @decnext
        inc zp_val+1
@decnext:
        jsr next_char
        jmp @decdigit
@decend:
        rts

@name:
        jsr read_name           ; name_tmp, upper case; a @name is localised
        jsr sym_find_or_add
        bcs @memory
        jsr sym_value
        bcc @have
        ; undefined: 0 now; an error in pass 2
        lda #0
        sta zp_val
        sta zp_val+1
        lda zp_pass
        cmp #2
        bne @have
        lda #ERR_UNDEFINED
        sta zp_err
@have:
        rts
@memory:
        lda #ERR_MEMORY
        sta zp_err
        rts

; A = a hex digit -> carry set and A = its value.
hex_digit_value:
        jsr is_digit
        bcc @letter
        sec
        sbc #'0'
        sec
        rts
@letter:
        jsr fold_upper
        cmp #'A'
        bcc @no
        cmp #'G'
        bcs @no
        sec
        sbc #'A'-10
        sec
        rts
@no:
        clc
        rts

; ---------------------------------------------------------------- the line cursor

; A = the character at zp_pos, or 0 at the end of the line.
peek_char:
        ldy zp_pos
        cpy asm_line
        bcc @have
        beq @have
        lda #0
        rts
@have:
        lda asm_line,y
        rts

next_char:
        inc zp_pos
        rts

skip_spaces:
        jsr peek_char
        cmp #' '
        bne @done
        inc zp_pos
        jmp skip_spaces
@done:
        rts

; Reads a name at zp_pos into name_tmp, upper case, up to 15 letters (the
; rest is skipped). A name starting with @ becomes its local form.
read_name:
        lda #0
        sta name_tmp
        sta name_local
        jsr peek_char
        cmp #'@'
        bne @loop
        lda #1
        sta name_local
        jsr next_char           ; the @ itself is not part of the name
@loop:
        jsr peek_char
        jsr is_name_char
        bcc @end
        jsr fold_upper
        ldx name_tmp
        cpx #15
        bcs @skip
        inx
        sta name_tmp,x
        stx name_tmp
@skip:
        jsr next_char
        jmp @loop
@end:
        lda name_local
        beq @global
        jsr sym_localise
@global:
        rts

; the error codes
ERR_NONE      = 0
ERR_MNEMONIC  = 1
ERR_OPERAND   = 2
ERR_MODE      = 3
ERR_UNDEFINED = 4
ERR_DUPLICATE = 5
ERR_SYNTAX    = 6
ERR_BRANCH    = 7
ERR_RANGE     = 8
ERR_DIV_ZERO  = 9
ERR_DIRECTIVE = 10
ERR_NESTING   = 11
ERR_OVERLAP   = 12
ERR_MEMORY    = 13
ERR_FILE      = 14
ERR_MACRO     = 15
ERR_USER      = 16
