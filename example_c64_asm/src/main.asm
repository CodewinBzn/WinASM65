; WinASM65 C64 - an assembler with its editor, running on the Commodore 64.
;
; One unit. The PRG loads at $0801 as any BASIC program: a SYS line, then a
; boot that copies the IDE body up to $9000 (and under the BASIC ROM, which is
; then banked out) and jumps to it. The body is emitted right after the boot
; in the file, at its final addresses: WinASM65 does not pad on a .org, so
; the bytes that follow body_src in the file are the bytes meant for $9000.
; The buffers the IDE writes to are not in the file: they are reserved
; after the code, up to $CFFF.

        .include "kernal.inc"
        .include "zp.inc"

IDE_BASE = $9000

; the keys
K_DOWN   = $11
K_UP     = $91
K_RIGHT  = $1D
K_LEFT   = $9D
K_HOME   = $13
K_CLR    = $93
K_DEL    = $14
K_INS    = $94
K_RETURN = $0D
K_SRETURN = $8D
K_F1     = $85
K_F3     = $86
K_F5     = $87
K_F7     = $88
K_F2     = $89
K_F4     = $8A
K_F6     = $8B
K_F8     = $8C
K_STOP   = $03
K_PREFIX = $5F        ; the left arrow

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
        lda #$17                ; lowercase character set
        sta VIC_MEMPTR
        lda #0
        sta VIC_BORDER
        sta VIC_BACKGR
        sta file_name
        sta message_len
        ; a BRK (a jump into nothing) shows where it came from instead of
        ; falling back into BASIC
        lda #<brk_trap
        sta $0316
        lda #>brk_trap
        sta $0317
        jsr doc_new
        lda #0
        sta asm_ok
        sta asm_stop
        sta block_start
        sta block_start+1
        sta block_end
        sta block_end+1
        jsr clear_screen
        ldx #<msg_hello
        ldy #>msg_hello
        jsr message_at
        jsr redraw_all

main_loop:
        jsr status_line
@key:
        jsr GETIN
        beq @key
        sta zp_key
        jsr handle_key
        jmp main_loop

; ---------------------------------------------------------------- keys

handle_key:
        lda zp_key
        ldx #<key_table
        ldy #>key_table
        jsr dispatch
        bcc @unknown
        jmp call_handler
@unknown:
        jsr is_printable
        bcc @far140_1
        jmp key_type
@far140_1:
        rts

; The handler dispatch found, called so that its return comes back here
; and not to whoever called dispatch (a handler's carry means nothing).
call_handler:
        jmp (zp_tmp+1)

; A = a key, X/Y -> a table of [key][address] ended by a 0 key. Carry set
; and zp_tmp+1 = the handler's address when the key is in the table.
dispatch:
        stx zp_src
        sty zp_src+1
        sta zp_tmp
        ldy #0
@scan:
        lda (zp_src),y
        beq @unknown
        cmp zp_tmp
        beq @hit
        iny
        iny
        iny
        bne @scan
@hit:
        iny
        lda (zp_src),y
        sta zp_tmp+1
        iny
        lda (zp_src),y
        sta zp_tmp+2
        sec
        rts
@unknown:
        clc
        rts

key_table:
        .byte K_PREFIX
        .word command
        .byte K_DOWN
        .word key_down
        .byte K_UP
        .word key_up
        .byte K_RIGHT
        .word key_right
        .byte K_LEFT
        .word key_left
        .byte K_HOME
        .word key_home
        .byte K_DEL
        .word key_del
        .byte K_INS
        .word key_ins
        .byte K_RETURN
        .word key_return
        .byte K_SRETURN
        .word key_sreturn
        .byte K_F1
        .word cmd_assemble
        .byte K_F3
        .word cmd_run
        .byte K_F5
        .word cmd_load
        .byte K_F7
        .word cmd_save
        .byte K_CLR
        .word key_top
        .byte K_F2
        .word cmd_write
        .byte K_F4
        .word cmd_help
        .byte K_F6
        .word cmd_find
        .byte K_F8
        .word cmd_quit
        .byte 0

cmd_table:
        .byte 'L'
        .word cmd_load
        .byte 'S'
        .word cmd_save
        .byte 'N'
        .word cmd_new
        .byte 'J'
        .word cmd_goto
        .byte 'F'
        .word cmd_find
        .byte 'G'
        .word cmd_find_again
        .byte 'K'
        .word cmd_kill
        .byte 'A'
        .word cmd_assemble
        .byte 'R'
        .word cmd_run
        .byte 'W'
        .word cmd_write
        .byte 'Q'
        .word cmd_quit
        .byte 'B'
        .word cmd_block_start
        .byte 'E'
        .word cmd_block_end
        .byte 'C'
        .word cmd_block_copy
        .byte 'D'
        .word cmd_block_delete
        .byte 'M'
        .word cmd_memory
        .byte 'U'
        .word cmd_case
        .byte '?'
        .word cmd_help
        .byte 0

key_type:
        lda zp_key
        jsr insert_char
        bcs @full
        jsr redraw_current
        rts
@full:
        jsr beep
        rts

key_down:
        jsr cursor_down
        bcs @end
        jsr scroll_to_cursor
        rts
@end:
        rts

key_up:
        jsr cursor_up
        bcs @end
        jsr scroll_to_cursor
        rts
@end:
        rts

key_right:
        lda zp_col
        cmp line_buf
        bcs @end                ; at the end: nothing (no wrap)
        inc zp_col
        jsr redraw_current
@end:
        rts

key_left:
        lda zp_col
        beq @end
        dec zp_col
        jsr redraw_current
@end:
        rts

key_home:
        lda zp_col
        beq @top
        lda #0
        sta zp_col
        jsr redraw_current
        rts
@top:
        ; HOME at column 0: the top of the document
key_top:
        lda #1
        sta zp_num
        lda #0
        sta zp_num+1
        jsr goto_line
        lda #0
        sta zp_col
        jsr scroll_to_cursor
        rts

key_del:
        jsr delete_char
        bcs @join
        jsr redraw_current
        rts
@join:
        jsr join_previous
        bcs @no
        jsr scroll_to_cursor
        rts
@no:
        jsr beep
        rts

key_ins:
        lda zp_insert
        eor #1
        sta zp_insert
        rts

key_return:
        jsr split_line
        bcs @full
        jsr scroll_to_cursor
        rts
@full:
        jsr beep
        rts

; SHIFT+RETURN: a new empty line below, the line left whole.
key_sreturn:
        lda zp_col
        pha
        lda line_buf
        sta zp_col
        jsr split_line
        bcs @full
        pla
        lda #0
        sta zp_col
        jsr scroll_to_cursor
        rts
@full:
        pla
        jsr beep
        rts

; Carry set when the key is a character that goes into the text.
is_printable:
        lda zp_key
        cmp #$20
        bcc @no
        cmp #$80
        bcc @yes
        cmp #$A0
        bcc @no
@yes:
        sec
        rts
@no:
        clc
        rts

; The screen follows the cursor; redrawn whole when it scrolls, else the row.
scroll_to_cursor:
        ; cur < top ? top = cur
        lda zp_cur+1
        cmp zp_top+1
        bcc @above
        bne @check_below
        lda zp_cur
        cmp zp_top
        bcc @above
@check_below:
        ; cur > top + 23 ? top = cur - 23
        lda zp_top
        clc
        adc #TEXT_ROWS-1
        sta zp_tmp
        lda zp_top+1
        adc #0
        sta zp_tmp+1
        lda zp_cur+1
        cmp zp_tmp+1
        bcc @inside
        bne @below
        lda zp_cur
        cmp zp_tmp
        bcc @inside
        beq @inside
@below:
        lda zp_cur
        sec
        sbc #TEXT_ROWS-1
        sta zp_top
        lda zp_cur+1
        sbc #0
        sta zp_top+1
        jmp redraw_all
@above:
        lda zp_cur
        sta zp_top
        lda zp_cur+1
        sta zp_top+1
        jmp redraw_all
@inside:
        jmp redraw_all          ; v1: the rows around may have changed too

; ---------------------------------------------------------------- commands

; The left arrow was pressed: the next key names the command.
command:
        ldx #<msg_cmd
        ldy #>msg_cmd
        jsr message_at
        jsr status_line
@key:
        jsr GETIN
        beq @key
        jsr fold_upper
        ldx #<cmd_table
        ldy #>cmd_table
        jsr dispatch
        bcc @unknown
        jmp call_handler
@unknown:
        jsr beep
        rts

cmd_load:
        ldx #<msg_load
        ldy #>msg_load
        jsr prompt_name
        bcs @cancel
        lda file_name
        cmp #'$'
        bne @file
        jsr disk_directory      ; "$": the disk's directory as the document
        jsr scroll_to_cursor
        rts
@file:
        jsr disk_load
        jsr scroll_to_cursor
        rts
@cancel:
        rts

cmd_block_start:
        lda zp_cur
        sta block_start
        lda zp_cur+1
        sta block_start+1
        ldx #<msg_block_start
        ldy #>msg_block_start
        jmp message_at

cmd_block_end:
        lda zp_cur
        sta block_end
        lda zp_cur+1
        sta block_end+1
        ldx #<msg_block_end
        ldy #>msg_block_end
        jmp message_at

cmd_block_copy:
        jsr block_copy
        bcs no_block
        jmp scroll_to_cursor

cmd_block_delete:
        jsr block_delete
        bcs no_block
        jmp scroll_to_cursor

no_block:
        ldx #<msg_no_block
        ldy #>msg_no_block
        jsr message_at
        jmp beep

; <-M: the bytes free between the lines and the top of the text area,
; which the symbol table and the includes share at assembly time.
cmd_memory:
        lda zp_gap_hi
        sec
        sbc zp_gap_lo
        sta zp_num
        lda zp_gap_hi+1
        sbc zp_gap_lo+1
        sta zp_num+1
        jsr number_to_digits5
        ldx #0
@copy:
        lda msg_free,x
        sta message,x
        inx
        cpx #5
        bne @copy
        ldx #0
@digits:
        lda digits,x
        sta message+5,x
        inx
        cpx #5
        bne @digits
        ldx #0
@rest:
        lda msg_free+5,x
        sta message+10,x
        inx
        cpx #6
        bne @rest
        lda #16
        sta message_len
        rts

; <-U: the other character set (upper case and graphics, or lower case).
cmd_case:
        lda VIC_MEMPTR
        eor #$02
        sta VIC_MEMPTR
        rts

; <-?: the help over the text, until a key.
cmd_help:
        jsr clear_screen
        lda #<help_text
        sta zp_src
        lda #>help_text
        sta zp_src+1
        lda #0
        sta zp_row
@row:
        jsr row_address
        ldy #0
@char:
        lda (zp_src),y
        beq @end_row
        tax
        lda petscii_screen,x
        sta (zp_scr),y
        lda #COL_TEXT
        sta (zp_colp),y
        iny
        bne @char
@end_row:
        ; past the zero
        tya
        sec
        adc zp_src
        sta zp_src
        bcc @same
        inc zp_src+1
@same:
        inc zp_row
        ldy #0
        lda (zp_src),y
        cmp #$FF
        bne @row
@wait:
        jsr GETIN
        beq @wait
        jsr clear_screen
        jmp redraw_all

help_text:
        .byte "WINASM65 C64", 0
        .byte 0
        .byte "F1 ASSEMBLE  F3 RUN  F5 LOAD  F7 SAVE", 0
        .byte "F2 WRITE PRG F4 HELP F6 FIND  F8 BASIC", 0
        .byte 0
        .byte $5F, " THEN A LETTER:", 0
        .byte " L LOAD ($ = DIRECTORY)   S SAVE", 0
        .byte " N NEW          J GO TO A LINE", 0
        .byte " F FIND         G FIND AGAIN", 0
        .byte " K KILL LINE", 0
        .byte " B BLOCK START  E BLOCK END", 0
        .byte " C COPY BLOCK AFTER THE CURSOR LINE", 0
        .byte " D DELETE BLOCK", 0
        .byte " A ASSEMBLE     R RUN   W WRITE PRG", 0
        .byte " M FREE MEMORY  U CHARACTER SET", 0
        .byte " Q BACK TO BASIC", 0
        .byte 0
        .byte "INS INSERT/OVERWRITE  DEL JOINS LINES", 0
        .byte "RETURN SPLITS, SHIFT+RETURN OPENS A LINE", 0
        .byte "HOME: LINE START, TWICE: TOP   CLR: TOP", 0
        .byte 0
        .byte "LINES ARE 40 COLUMNS. SOURCES ARE SEQ.", 0
        .byte "PROGRAMS GO TO $0801-$3FFF.", 0
        .byte 0
        .byte "ANY KEY TO GO BACK", 0
        .byte $FF

cmd_save:
        ldx #<msg_save
        ldy #>msg_save
        jsr prompt_name
        bcs @cancel
        jsr disk_save
        rts
@cancel:
        rts

cmd_new:
        jsr doc_new
        lda #0
        sta file_name
        jsr redraw_all
        rts

cmd_goto:
        ldx #<msg_goto
        ldy #>msg_goto
        jsr prompt_number
        bcs @cancel
        jsr goto_line
        lda #0
        sta zp_col
        jsr scroll_to_cursor
@cancel:
        rts

cmd_find:
        ldx #<msg_find
        ldy #>msg_find
        jsr prompt_text
        bcc @ok
        rts
@ok:
        ; the answer becomes the pattern
        ldx #0
@copy:
        lda answer,x
        sta find_buf,x
        inx
        cpx #41
        bne @copy
cmd_find_again:
        jsr find_next
        bcs @none
        jsr scroll_to_cursor
        rts
@none:
        ldx #<msg_notfound
        ldy #>msg_notfound
        jsr message_at
        jsr beep
        rts

cmd_kill:
        jsr kill_line
        jsr scroll_to_cursor
        rts

cmd_quit:
        sei
        lda #BANK_ALL
        sta BANK_REG
        cli
        jmp $FCE2               ; KERNAL reset: a clean BASIC

; ---------------------------------------------------------------- prompts

; X/Y -> the prompt text. The answer (up to 16 chars) goes to file_name.
; Carry set when cancelled with STOP or empty.
prompt_name:
        jsr prompt_text
        bcs @cancel
        ldx #0
@copy:
        lda answer+1,x
        sta file_name,x
        inx
        cpx answer
        bne @copy
        lda #0
        sta file_name,x
        clc
        rts
@cancel:
        rts

; X/Y -> the prompt text. The answer parsed as a decimal number into zp_num.
prompt_number:
        jsr prompt_text
        bcs @cancel
        lda #0
        sta zp_num
        sta zp_num+1
        ldx #0
@digit:
        cpx answer
        beq @done
        lda answer+1,x
        jsr is_digit
        bcc @done
        sec
        sbc #'0'
        sta zp_tmp
        ; num = num * 10 + digit
        lda zp_num
        sta zp_tmp+1
        lda zp_num+1
        sta zp_tmp+2
        asl zp_num
        rol zp_num+1            ; *2
        asl zp_num
        rol zp_num+1            ; *4
        lda zp_num
        clc
        adc zp_tmp+1
        sta zp_num
        lda zp_num+1
        adc zp_tmp+2
        sta zp_num+1            ; *5
        asl zp_num
        rol zp_num+1            ; *10
        lda zp_num
        clc
        adc zp_tmp
        sta zp_num
        bcc @next
        inc zp_num+1
@next:
        inx
        bne @digit
@done:
        clc
@cancel:
        rts

; X/Y -> the prompt text, shown on the status line; the typed answer lands
; in answer ([len][chars], up to 40 minus the prompt). Carry set on STOP.
prompt_text:
        stx zp_src
        sty zp_src+1
        ldx #STATUS_ROW
        jsr blank_row
        ldy #0
@prompt:
        lda (zp_src),y
        beq @typed
        jsr status_char         ; (Y moves on by itself)
        jmp @prompt
@typed:
        sty zp_tmp+3            ; where the answer starts
        lda #0
        sta answer
@key:
        jsr GETIN
        beq @key
        cmp #K_STOP
        beq @cancel
        cmp #K_RETURN
        beq @enter
        cmp #K_DEL
        beq @del
        sta zp_key
        jsr is_printable
        bcc @key
        ldx answer
        cpx #16
        bcs @key
        lda zp_key
        sta answer+1,x
        inc answer
        ldy zp_tmp+3
        txa
        clc
        adc zp_tmp+3
        tay
        lda zp_key
        jsr status_char
        jmp @key
@del:
        ldx answer
        beq @key
        dec answer
        txa
        clc
        adc zp_tmp+3
        tay
        dey
        lda #' '
        jsr status_char
        jmp @key
@enter:
        lda answer
        beq @cancel             ; an empty answer cancels
        clc
        rts
@cancel:
        sec
        rts

; ---------------------------------------------------------------- the BRK trap

; Entered from the KERNAL's BRK path with A, X, Y and the status pushed
; after the return address. Shows "BRK nnnn" (the address after the BRK)
; on the status line and stops.
brk_trap:
        tsx
        lda $0106,x             ; PCH
        sta zp_num+1
        lda $0105,x             ; PCL
        sta zp_num
        cli
        ldx #STATUS_ROW
        jsr blank_row
        ldy #0
        lda #'B'
        jsr status_char
        lda #'R'
        jsr status_char
        lda #'K'
        jsr status_char
        lda #' '
        jsr status_char
        lda zp_num+1
        jsr status_hex
        lda zp_num
        jsr status_hex
        lda #2
        sta VIC_BORDER
@halt:
        jmp @halt

; A printed as two hex digits at the status row, Y = column.
status_hex:
        pha
        lsr
        lsr
        lsr
        lsr
        jsr @digit
        pla
        and #$0F
@digit:
        cmp #10
        bcc @num
        adc #6                  ; carry set: +7 -> 'A'..'F' from ':'+...
@num:
        adc #'0'
        jmp status_char

; ---------------------------------------------------------------- texts

msg_hello:    .byte "WINASM65 C64  F4=HELP", 0
msg_cmd:      .byte "CMD: ? FOR HELP", 0
msg_load:     .byte "LOAD: ", 0
msg_save:     .byte "SAVE: ", 0
msg_goto:     .byte "LINE: ", 0
msg_find:     .byte "FIND: ", 0
msg_notfound: .byte "NOT FOUND", 0
msg_block_start: .byte "BLOCK START HERE", 0
msg_block_end:   .byte "BLOCK END HERE", 0
msg_no_block:    .byte "NO BLOCK, OR CURSOR IN IT", 0
msg_free:     .byte "FREE ", " BYTES"


        .include "screen.asm"
        .include "lexer.asm"
        .include "editor.asm"
        .include "disk.asm"
        .include "opcodes.asm"
        .include "symbols.asm"
        .include "expr.asm"
        .include "asm.asm"
        .include "macros.asm"

ide_end:

body_len = ide_end - IDE_BASE

; ---------------------------------------------------------------- the buffers

        .memarea ide_end
line_buf       .res 41
tail_buf       .res 41
find_buf       .res 41
file_name      .res 17
digits         .res 5
message        .res 40
message_len    .res 1
long_line      .res 2
name_buf       .res 24
name_len       .res 1
answer         .res 41
asm_line       .res 81
asm_ok         .res 1
asm_stop       .res 1
name_local     .res 1
name_tmp       .res 17
frame_depth    .res 1
frames         .res FRAME_SIZE * MAX_FRAMES
macro_count    .res 1
macros         .res MAC_SIZE * MAX_MACROS
args           .res ARG_SIZE * MAX_PARAMS * MAX_LEVELS
params         .res PARAM_SIZE * MAX_PARAMS * MAX_LEVELS
line_save      .res 81
skip_depth     .res 1
skip_kind      .res 1
cond_depth     .res 1
cond_off       .res 1
cond_emit      .res MAX_COND
cond_taken     .res MAX_COND
anon_count     .res 1
anon_table     .res 5 * MAX_ANON
expansions     .res 2
include_count  .res 1
includes       .res 21 * 8
arena_low      .res 2
incbin_len     .res 2
block_start    .res 2
block_end      .res 2
block_dest     .res 2
block_line     .res 2
out_mode       .res 1
out_format     .res 1
out_any        .res 1
out_first      .res 2
out_count      .res 3
asm_in_ram     .res 1
cpu_65c02      .res 1
bss_end        .res 0
