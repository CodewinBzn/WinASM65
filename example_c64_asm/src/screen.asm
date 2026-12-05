; WinASM65 C64 - the screen: 24 rows of text and a status line, drawn by
; hand into screen RAM and colour RAM. Nothing here goes through CHROUT,
; so a row costs what its 40 cells cost and the colours are per cell.

SCREEN_RAM = $0400
COLOUR_RAM = $D800
TEXT_ROWS  = 24
STATUS_ROW = 24

; zp_scr and zp_colp = the addresses of row zp_row.
row_address:
        ldx zp_row
        lda row_lo,x
        sta zp_scr
        sta zp_colp
        lda row_hi,x
        sta zp_scr+1
        clc
        adc #>(COLOUR_RAM - SCREEN_RAM)
        sta zp_colp+1
        rts

; A = PETSCII -> A and zp_tmp+1 = screen code.
petscii_to_screen:
        stx zp_tmp+2
        tax
        lda petscii_screen,x
        sta zp_tmp+1
        ldx zp_tmp+2
        rts

; Draws every text row from the document, then the cursor.
redraw_all:
        lda zp_top
        sta zp_it_line
        lda zp_top+1
        sta zp_it_line+1
        jsr iter_start
        ldx #0
@row:
        stx zp_row
        jsr iter_next           ; zp_line_ptr, or carry set at the end
        bcs @empty
        ldx zp_row
        jsr draw_row
        jmp @next
@empty:
        ldx zp_row
        jsr blank_row
@next:
        ldx zp_row
        inx
        cpx #TEXT_ROWS
        bne @row
        jsr draw_cursor
        rts

; Draws the row the cursor is on, from the line buffer, and the cursor.
redraw_current:
        jsr cursor_row
        tax
        lda #0
        sta zp_line_ptr
        sta zp_line_ptr+1
        jsr draw_row
        jsr draw_cursor
        rts

; A = the screen row of the cursor (zp_cur - zp_top).
cursor_row:
        lda zp_cur
        sec
        sbc zp_top
        rts

; Inverts the cell under the cursor.
draw_cursor:
        jsr cursor_row
        sta zp_row
        jsr row_address
        ldy zp_col
        cpy #40
        bcc @ok
        ldy #39
@ok:
        lda (zp_scr),y
        eor #$80
        sta (zp_scr),y
        rts

; Row X filled with spaces in the text colour.
blank_row:
        stx zp_row
        jsr row_address
        ldy #39
        lda #$20
@fill:
        sta (zp_scr),y
        dey
        bpl @fill
        ldy #39
        lda #COL_TEXT
@col:
        sta (zp_colp),y
        dey
        bpl @col
        rts

; The whole screen blank, in the text colour.
clear_screen:
        ldx #STATUS_ROW
@row:
        jsr blank_row
        dex
        bpl @row
        rts

; ---------------------------------------------------------------- status line

; Writes the status line: L:nnnn C:nn [I|O] [*] name   message
status_line:
        ldx #STATUS_ROW
        jsr blank_row
        ldy #0
        lda #'L'
        jsr status_char
        lda #':'
        jsr status_char
        lda zp_cur
        sta zp_num
        lda zp_cur+1
        sta zp_num+1
        jsr status_number
        lda #' '
        jsr status_char
        lda #'C'
        jsr status_char
        lda #':'
        jsr status_char
        lda zp_col
        clc
        adc #1
        sta zp_num
        lda #0
        sta zp_num+1
        jsr status_number2
        lda #' '
        jsr status_char
        lda zp_insert
        beq @over
        lda #'I'
        bne @mode
@over:
        lda #'O'
@mode:
        jsr status_char
        lda #' '
        jsr status_char
        lda zp_modified
        beq @clean
        lda #'*'
        bne @mark
@clean:
        lda #' '
@mark:
        jsr status_char
        lda #' '
        jsr status_char
        ; the file name
        ldx #0
@name:
        lda file_name,x
        beq @after_name
        jsr status_char
        inx
        cpx #16
        bne @name
@after_name:
        ; the message, right after two spaces, when there is one
        lda message_len
        beq @done
        lda #' '
        jsr status_char
        jsr status_char
        ldx #0
@msg:
        lda message,x
        jsr status_char
        inx
        cpx message_len
        bne @msg
        lda #0
        sta message_len         ; shown once
@done:
        ; colour the row
        lda #STATUS_ROW
        sta zp_row
        jsr row_address
        ldy #39
        lda #COL_STATUS
@col:
        sta (zp_colp),y
        dey
        bpl @col
        rts

; A = PETSCII, Y = column: writes the screen code at the status row, Y++.
status_char:
        cpy #40
        bcs @full
        stx zp_tmp+2
        tax
        lda petscii_screen,x
        sta SCREEN_RAM + STATUS_ROW*40,y
        ldx zp_tmp+2
        iny
@full:
        rts

; zp_num printed as four decimal digits at the status row, Y = column.
status_number:
        sty zp_tmp+3
        jsr number_to_digits
        ldy zp_tmp+3
        lda digits
        jsr status_char
        lda digits+1
        jsr status_char
        lda digits+2
        jsr status_char
        lda digits+3
        jsr status_char
        rts

; zp_num (0..99) printed as two digits.
status_number2:
        sty zp_tmp+3
        jsr number_to_digits
        ldy zp_tmp+3
        lda digits+2
        jsr status_char
        lda digits+3
        jsr status_char
        rts

; zp_num -> digits: 5 PETSCII digits with leading zeros (up to 65535), or
; 4 (the thousands first) for the line numbers and the columns.
number_to_digits5:
        ldx #0
@digit:
        lda #'0'
        sta digits,x
@sub:
        lda zp_num
        sec
        sbc powers_lo,x
        sta zp_tmp+2            ; (zp_tmp+3 keeps the caller's column)
        lda zp_num+1
        sbc powers_hi,x
        bcc @next
        sta zp_num+1
        lda zp_tmp+2
        sta zp_num
        inc digits,x
        jmp @sub
@next:
        inx
        cpx #5
        bne @digit
        rts

number_to_digits:
        jsr number_to_digits5
        ldx #0
@shift:
        lda digits+1,x
        sta digits,x
        inx
        cpx #4
        bne @shift
        rts

powers_lo: .byte <10000, <1000, <100, <10, <1
powers_hi: .byte >10000, >1000, >100, >10, >1

; Puts a message on the status line at its next refresh. X = length, zp_src -> text.
set_message:
        stx message_len
        ldy #0
@copy:
        cpy message_len
        beq @done
        lda (zp_src),y
        sta message,y
        iny
        bne @copy
@done:
        rts

; A short beep: the border flashes once. No SID in v1.
beep:
        lda VIC_BORDER
        pha
        lda #2
        sta VIC_BORDER
        ldx #0
        ldy #40
@wait:
        dex
        bne @wait
        dey
        bne @wait
        pla
        sta VIC_BORDER
        rts

; ---------------------------------------------------------------- tables

row_lo:
i = 0
        .rep 25
        .byte <(SCREEN_RAM + i*40)
i = i + 1
        .endrep
row_hi:
i = 0
        .rep 25
        .byte >(SCREEN_RAM + i*40)
i = i + 1
        .endrep

; PETSCII to screen code, the usual folding of the eight 32-byte ranges.
petscii_screen:
i = 0
        .rep 32
        .byte i + $80           ; $00-$1F: control codes, shown reversed
i = i + 1
        .endrep
i = $20
        .rep 32
        .byte i                 ; $20-$3F
i = i + 1
        .endrep
i = $40
        .rep 32
        .byte i - $40           ; $40-$5F
i = i + 1
        .endrep
i = $60
        .rep 32
        .byte i - $20           ; $60-$7F
i = i + 1
        .endrep
i = $80
        .rep 32
        .byte i + $40           ; $80-$9F
i = i + 1
        .endrep
i = $A0
        .rep 32
        .byte i - $40           ; $A0-$BF
i = i + 1
        .endrep
i = $C0
        .rep 32
        .byte i - $80           ; $C0-$DF
i = i + 1
        .endrep
i = $E0
        .rep 32
        .byte i - $80           ; $E0-$FF
i = i + 1
        .endrep

