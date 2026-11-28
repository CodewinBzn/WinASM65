; WinASM65 C64 - the assembler: two passes over the document.
;
; Pass 1 defines the labels and measures every instruction; pass 2 emits
; the bytes and reports what is still undefined. A reference to a symbol
; defined on a later line is a forward reference in both passes, and
; assembles absolute as WinASM65's single pass does, so the bytes are the
; same on both sides. A line is read from asm_line, a copy of the record,
; through zp_pos.

DEFAULT_ORG = $0801

; ---------------------------------------------------------------- the commands

; F1 or <-A: assembles the document; the result on the status line, the
; cursor on the first error.
cmd_assemble:
        lda #0
        sta asm_ok
        sta out_mode
        jsr sym_reset
        bcc @room
        lda #ERR_MEMORY
        sta zp_err
        jmp @failed
@room:
        jsr tables_reset
        lda #1
        sta zp_pass
        jsr run_pass
        lda zp_err
        bne @failed
        lda #2
        sta zp_pass
        jsr run_pass
        lda zp_err
        bne @failed
        lda #1
        sta asm_ok
        jsr say_ok
        jmp scroll_to_cursor
@failed:
        jsr say_error
        lda zp_asm_line
        sta zp_num
        lda zp_asm_line+1
        sta zp_num+1
        jsr goto_line
        lda #0
        sta zp_col
        jmp scroll_to_cursor

; zp_num = the address to start at: what a BASIC "10 SYS nnnn" line at
; the program's start says, else the first byte written.
run_address:
        lda zp_out_lo
        sta zp_num
        lda zp_out_lo+1
        sta zp_num+1
        ; a BASIC line at $0801: link, number, then the SYS token $9E
        lda zp_out_lo
        cmp #$01
        bne @done
        lda zp_out_lo+1
        cmp #$08
        bne @done
        lda $0805
        cmp #$9E
        bne @done
        lda #0
        sta zp_num
        sta zp_num+1
        ldx #0
@digit:
        lda $0806,x
        cmp #' '
        beq @next
        jsr is_digit
        bcc @done
        sec
        sbc #'0'
        pha
        ; num = num * 10 + digit
        lda zp_num
        sta zp_tmp
        lda zp_num+1
        sta zp_tmp+1
        asl zp_num
        rol zp_num+1
        asl zp_num
        rol zp_num+1
        lda zp_num
        clc
        adc zp_tmp
        sta zp_num
        lda zp_num+1
        adc zp_tmp+1
        sta zp_num+1
        asl zp_num
        rol zp_num+1
        pla
        clc
        adc zp_num
        sta zp_num
        bcc @next
        inc zp_num+1
@next:
        inx
        cpx #8
        bne @digit
@done:
        rts

TRAMP_ADDR = $0340
trampoline:
        sei
        lda #BANK_ALL
        sta BANK_REG
        cli
tramp_jsr:
        jsr $0000               ; patched with the program's first address
        sei
        lda #BANK_IDE
        sta BANK_REG
        cli
        rts
trampoline_end:

; F3 or <-R: runs the assembled program, with the ROMs as BASIC leaves them.
; A trampoline in the KERNAL's spare page banks BASIC in, calls, banks it
; out again and returns here. A program that never returns needs a reset.
cmd_run:
        lda asm_ok
        beq @nothing
        lda asm_in_ram
        bne @runnable
        ldx #<msg_not_in_ram
        ldy #>msg_not_in_ram
        jmp message_at
@runnable:
        ldx #0
@copy:
        lda trampoline,x
        sta TRAMP_ADDR,x
        inx
        cpx #trampoline_end - trampoline
        bne @copy
        jsr run_address         ; zp_num = where to start
        lda zp_num
        sta TRAMP_ADDR + (tramp_jsr + 1 - trampoline)
        lda zp_num+1
        sta TRAMP_ADDR + (tramp_jsr + 2 - trampoline)
        jsr TRAMP_ADDR
        ; back: the screen may be anything now
        lda #$17
        sta VIC_MEMPTR
        lda #0
        sta VIC_BORDER
        sta VIC_BACKGR
        jsr clear_screen
        jmp redraw_all
@nothing:
say_nothing:
        ldx #<msg_nothing
        ldy #>msg_nothing
        jmp message_at


; <-W: writes the assembled bytes as a PRG, with their load address.
cmd_write:
        lda asm_ok
        beq say_nothing
        ldx #<msg_write
        ldy #>msg_write
        jsr prompt_name
        bcs @cancel
        ; the format: P (PRG, the load address first) or B (raw bytes)
        ldx #<msg_format
        ldy #>msg_format
        jsr prompt_text
        bcs @cancel
        lda answer+1
        jsr fold_upper
        cmp #'B'
        beq @format_ok
        cmp #'P'
        bne @cancel
@format_ok:
        sta out_format
        jsr name_with_at_prg    ; "@0:name,P,W"
        lda #LF_DATA
        ldx #DEVICE
        ldy #LF_DATA
        jsr SETLFS
        lda name_len
        ldx #<name_buf
        ldy #>name_buf
        jsr SETNAM
        jsr OPEN
        bcs @fail
        ldx #LF_DATA
        jsr CHKOUT
        bcs @fail
        lda out_format
        cmp #'P'
        bne @body
        lda out_first
        jsr CHROUT
        lda out_first+1
        jsr CHROUT
@body:
        ; pass 2 again, every byte to the file
        lda #1
        sta out_mode
        lda #2
        sta zp_pass
        jsr run_pass
        lda #0
        sta out_mode
        jsr CLRCHN
        lda #LF_DATA
        jsr CLOSE
        jsr drive_status
        lda zp_err
        beq @written
        jsr say_error
        rts
@written:
        ; the message: the drive's answer, then the size
        rts
@fail:
        jsr CLRCHN
        lda #LF_DATA
        jsr CLOSE
        jsr drive_status
@cancel:
        rts

; name_buf = "@0:" + file_name + ",P,W"
name_with_at_prg:
        lda #'@'
        sta name_buf
        lda #'0'
        sta name_buf+1
        lda #':'
        sta name_buf+2
        ldx #0
        ldy #3
        jsr copy_name
        lda #','
        sta name_buf,y
        iny
        lda #'P'
        sta name_buf,y
        iny
        lda #','
        sta name_buf,y
        iny
        lda #'W'
        sta name_buf,y
        iny
        sty name_len
        rts

; ---------------------------------------------------------------- a pass

run_pass:
        lda #0
        sta asm_stop
        sta cpu_65c02
        sta out_any
        sta out_count
        sta out_count+1
        sta out_count+2
        lda #1
        sta asm_in_ram
        sta zp_memarea
        sta zp_memarea+1
        lda #<DEFAULT_ORG
        sta zp_pc
        lda #>DEFAULT_ORG
        sta zp_pc+1
        lda #$FF
        sta zp_out_lo
        sta zp_out_lo+1
        lda #0
        sta zp_out_hi
        sta zp_out_hi+1
        sta zp_scope
        sta zp_scope+1
        sta zp_err
        jsr source_reset
        lda #1
        sta zp_it_line
        lda #0
        sta zp_it_line+1
        jsr iter_start
@line:
        jsr fetch_line
        bcs @end
        lda skip_depth
        beq @not_skipping
        jsr skip_line
        jmp @line
@not_skipping:
        lda cond_off
        beq @live
        jsr cond_line
        jmp @next
@live:
        jsr asm_line_do
@next:
        lda zp_err
        bne @done
        lda asm_stop
        beq @line
        rts
@end:
        lda zp_err
        bne @done
        ; everything opened must be closed
        lda frame_depth
        ora cond_depth
        ora skip_depth
        beq @done
        lda #ERR_NESTING
        sta zp_err
@done:
        rts

; The record at zp_line_ptr (or the line buffer) -> asm_line.
copy_line:
        lda zp_line_ptr
        ora zp_line_ptr+1
        bne @ptr
        lda #<line_buf
        sta zp_line_ptr
        lda #>line_buf
        sta zp_line_ptr+1
@ptr:
        ldy #0
        lda (zp_line_ptr),y
        sta asm_line
        tax
        beq @done
        ldy #1
@copy:
        lda (zp_line_ptr),y
        sta asm_line,y
        iny
        dex
        bne @copy
@done:
        rts

; ---------------------------------------------------------------- one line

asm_line_do:
        lda #1
        sta zp_pos
        jsr peek_char
        beq @j_end0
        cmp #';'
        beq @j_end0
        cmp #' '
        beq @field
        cmp #'.'
        beq @field              ; a directive at column 0
        cmp #'*'
        bne @far238_1
        jmp @star
@far238_1:
        cmp #'-'
        beq @anon
        cmp #'+'
        beq @anon
        jsr is_name_char
        bcs @col0_name
        jmp @syntax
@j_end0:
        jmp @end
@anon:
        ; the run of signs: "-" and "--" are different labels
        sta zp_tmp+2
        lda #0
        sta zp_len              ; the run length (Y is peek_char's)
@signs:
        inc zp_len
        jsr next_char
        jsr peek_char
        cmp zp_tmp+2
        beq @signs
        lda zp_tmp+2
        ldy zp_len
        jsr anon_define
        jmp @field
@col0_name:
        ; a label, NAME = expr, or NAME .res n
        jsr read_name
        jsr skip_spaces
        jsr peek_char
        cmp #'='
        beq @constant
        cmp #':'
        bne @not_colon
        jsr next_char
        jmp @label
@not_colon:
        jsr is_res
        bcc @label
        jmp named_res
@label:
        jsr define_label
        lda zp_err
        bne @j_end
@field:
        jsr skip_spaces
        jsr peek_char
        beq @j_end
        cmp #';'
        beq @j_end
        cmp #'.'
        beq @directive
        cmp #'*'
        beq @star
        jsr is_name_char
        bcc @syntax
        jmp @instruction
@j_end:
        jmp @end
@instruction:
        jsr read_name
        jsr macro_find          ; a macro first, as on the PC
        bcc @not_macro
        jmp macro_call
@not_macro:
        lda name_tmp
        cmp #3
        bne @mnemonic_err
        jsr opcode_lookup
        bcc @mnemonic_err
        jmp encode_instruction
@constant:
        jsr next_char
        jsr expr_read
        bcs @end
        jsr define_constant
        jmp @end_of_line
@star:
        jsr next_char
        jsr skip_spaces
        jsr peek_char
        cmp #'='
        bne @syntax
        jsr next_char
        jsr expr_read
        bcs @end
        jsr set_org
        jmp @end_of_line
@directive:
        jsr next_char
        jsr read_name
        jsr directive_lookup
        bcc @directive_err
        jmp run_directive
@syntax:
        lda #ERR_SYNTAX
        sta zp_err
        rts
@mnemonic_err:
        lda #ERR_MNEMONIC
        sta zp_err
        rts
@directive_err:
        lda #ERR_DIRECTIVE
        sta zp_err
        rts
@end_of_line:
        jmp end_of_line
@end:
        rts

; Nothing but blanks or a comment may follow.
end_of_line:
        jsr skip_spaces
        jsr peek_char
        beq @ok
        cmp #';'
        beq @ok
        lda #ERR_SYNTAX
        sta zp_err
@ok:
        rts

; name_tmp becomes a label at the PC. A global one opens a new @ scope.
define_label:
        lda name_tmp+1          ; (a local name starts with the scope bytes;
        pha                     ;  tell them apart by the flag the lookup sets)
        pla
        jsr sym_find_or_add
        bcs @memory
        lda zp_pass
        cmp #1
        bne @pass2
        ldy #0
        lda (zp_sym),y
        bmi @duplicate
        lda zp_pc
        sta zp_val
        lda zp_pc+1
        sta zp_val+1
        jsr sym_define
        jmp @scope
@pass2:
@scope:
        lda name_local
        bne @done
        inc zp_scope
        bne @done
        inc zp_scope+1
@done:
        rts
@duplicate:
        lda #ERR_DUPLICATE
        sta zp_err
        rts
@memory:
        lda #ERR_MEMORY
        sta zp_err
        rts

; NAME = expr: defined (or redefined) with zp_val, in both passes.
define_constant:
        lda zp_val
        pha
        lda zp_val+1
        pha
        jsr sym_find_or_add
        pla
        sta zp_val+1
        pla
        sta zp_val
        bcs @memory
        ; the defining line is the first one, so a use before it is forward
        ldy #0
        lda (zp_sym),y
        bmi @redefine
        jsr sym_define
        rts
@redefine:
        ldy #16
        lda zp_val
        sta (zp_sym),y
        iny
        lda zp_val+1
        sta (zp_sym),y
        rts
@memory:
        lda #ERR_MEMORY
        sta zp_err
        rts

; .org / *= : the PC moves to zp_val.
set_org:
        lda zp_val
        sta zp_pc
        lda zp_val+1
        sta zp_pc+1
        rts

; ---------------------------------------------------------------- instructions

; zp_opc -> the entry; the operand follows at zp_pos.
encode_instruction:
        jsr skip_spaces
        lda zp_pos
        sta zp_opstart
        jsr peek_char
        beq @implied
        cmp #';'
        beq @implied
        cmp #'#'
        beq @immediate
        cmp #'('
        beq @indirect
        ; "A" alone is the accumulator
        jsr fold_upper
        cmp #'A'
        bne @j_address
        ldy zp_pos
        iny
        cpy asm_line
        beq @acc_end            ; A is the last character
        bcs @acc_end
        lda asm_line,y
        cmp #' '
        beq @acc_maybe
        cmp #';'
        beq @acc_maybe
@j_address:
        jmp @address
@acc_maybe:
        ; "A" then only blanks or a comment
        jsr next_char
        jsr end_of_line
        lda zp_err
        beq @acc
        lda #0
        sta zp_err
        dec zp_pos
        jmp @address
@acc_end:
        jsr next_char
@acc:
        lda #MODE_ACC
        sta zp_mode
        jmp encode_mode
@implied:
        ldy #5
        lda (zp_opc),y
        and #M_ACC
        beq @imp
        lda #MODE_ACC
        sta zp_mode
        jmp encode_mode
@imp:
        lda #MODE_IMP
        sta zp_mode
        jmp encode_mode
@immediate:
        jsr next_char
        jsr expr_read
        bcs @j_err2
        lda #MODE_IMM
        sta zp_mode
        jmp encode_mode
@indirect:
        jsr next_char
        jsr expr_read
        bcs @j_err
        jsr skip_spaces
        jsr peek_char
        cmp #','
        beq @indx
        cmp #')'
        beq @closed
        jmp @syntax
@j_err:
@j_err2:
        rts
@closed:
        jsr next_char
        jsr skip_spaces
        jsr peek_char
        cmp #','
        beq @indy
        cmp #0
        beq @ind
        cmp #';'
        beq @ind
        ; "(expr)" followed by more: a parenthesised expression, not an
        ; indirect operand. Read the operand again as an address.
        lda zp_opstart
        sta zp_pos
        jmp @address
@ind:
        ; (expr): the JMP indirect; for the others, the 65C02 (zp)
        ldy #3
        lda (zp_opc),y
        cmp #C_JMP
        beq @jmp_ind
        lda #MODE_INDZ
        sta zp_mode
        jmp encode_mode
@jmp_ind:
        lda #MODE_IND
        sta zp_mode
        jmp encode_mode
@indx:
        jsr next_char
        jsr skip_spaces
        jsr peek_char
        jsr fold_upper
        cmp #'X'
        bne @j_syntax
        jsr next_char
        jsr skip_spaces
        jsr peek_char
        cmp #')'
        bne @j_syntax
        jsr next_char
        lda #MODE_INDX
        sta zp_mode
        ldy #3
        lda (zp_opc),y
        cmp #C_JMP
        bne @indx_done
        lda #MODE_ABSXI         ; JMP (abs,x), 65C02
        sta zp_mode
@indx_done:
        jmp encode_mode
@indy:
        jsr next_char
        jsr skip_spaces
        jsr peek_char
        jsr fold_upper
        cmp #'Y'
        bne @j_syntax
        jsr next_char
        lda #MODE_INDY
        sta zp_mode
        jmp encode_mode
@j_syntax:
        jmp @syntax
@address:
        jsr expr_read
        bcs @err
        jsr skip_spaces
        jsr peek_char
        cmp #','
        bne @plain
        jsr next_char
        jsr skip_spaces
        jsr peek_char
        jsr fold_upper
        cmp #'X'
        beq @by_x
        cmp #'Y'
        bne @syntax
        jsr next_char
        lda #MODE_ZPY
        ldx #MODE_ABSY
        jmp choose_width
@by_x:
        jsr next_char
        lda #MODE_ZPX
        ldx #MODE_ABSX
        jmp choose_width
@plain:
        lda #MODE_ZP
        ldx #MODE_ABS
        jmp choose_width
@syntax:
        lda #ERR_SYNTAX
        sta zp_err
@err:
        rts

; A = the zero-page mode, X = the absolute one: the zero-page one when the
; instruction has it, the value is below $100 and no forward reference was
; read; else the absolute one. A branch takes neither: it is relative.
choose_width:
        sta zp_mode
        stx zp_tmp+2
        ldy #3
        lda (zp_opc),y
        cmp #C_BRANCH
        beq @branch
        jsr mode_allowed
        bcc @absolute
        lda zp_fwd
        bne @absolute
        lda zp_val+1
        bne @absolute
        jmp encode_mode
@absolute:
        lda zp_tmp+2
        sta zp_mode
        jmp encode_mode
@branch:
        lda #MODE_REL
        sta zp_mode
        jmp encode_mode

; Carry set when zp_mode is in the entry's mask, or in the 65C02 table.
mode_allowed:
        jsr mode_in_mask
        bcs @yes
        jsr opcode_65c02
        rts
@yes:
        rts

; Carry set when zp_mode is in the entry's mask.
mode_in_mask:
        ldx zp_mode
        cpx #8
        bcs @high
        lda mode_bits,x
        ldy #5
        and (zp_opc),y
        bne @yes
        clc
        rts
@high:
        lda mode_bits,x
        ldy #6
        and (zp_opc),y
        bne @yes
        clc
        rts
@yes:
        sec
        rts

mode_bits:
        .byte 1, 2, 4, 8, 16, 32, 64, 128, 1, 2, 4, 8, 16, 32, 64

; zp_mode and zp_val decided: the opcode and its operand are emitted.
encode_mode:
        jsr mode_allowed
        bcs @allowed
        jmp @bad_mode
@allowed:
        ; the mask first; a mode it lacks is the 65C02's
        jsr mode_in_mask
        bcs @regular
        jsr opcode_65c02
        sta zp_tmp
        jmp @single
@regular:
        ldy #4
        lda (zp_opc),y
        sta zp_tmp              ; the base
        ldy #3
        lda (zp_opc),y          ; the class
        cmp #C_G1
        beq @g1
        cmp #C_G2
        beq @g23
        cmp #C_G3
        beq @g23
        cmp #C_JMP
        bne @single
        lda zp_mode
        cmp #MODE_IND
        bne @single
        lda #$6C
        sta zp_tmp
        jmp @single
@g1:
        ldx zp_mode
        lda bbb_g1,x
        jmp @fold
@g23:
        ldx zp_mode
        lda bbb_g23,x
@fold:
        asl
        asl
        ora zp_tmp
        sta zp_tmp
@single:
        lda zp_tmp
        jsr emit_byte
        ldx zp_mode
        lda mode_size,x
        cmp #1
        beq @done
        cmp #2
        beq @one_byte
        lda zp_val
        jsr emit_byte
        lda zp_val+1
        jsr emit_byte
        jmp @done
@one_byte:
        lda zp_mode
        cmp #MODE_REL
        beq @relative
        cmp #MODE_IMM
        bne @low
        ; an immediate must fit a byte, -128..255 (unless unknown yet)
        lda zp_val+1
        beq @low
        cmp #$FF
        beq @low
        lda zp_fwd
        bne @low
        lda #ERR_RANGE
        sta zp_err
        rts
@low:
        lda zp_val
        jsr emit_byte
        jmp @done
@relative:
        ; displacement = target - (pc + 1), pc being at the operand now
        lda zp_val
        sec
        sbc zp_pc
        sta zp_tmp
        lda zp_val+1
        sbc zp_pc+1
        sta zp_tmp+1
        lda zp_tmp
        sec
        sbc #1
        sta zp_tmp
        bcs @range
        dec zp_tmp+1
@range:
        lda zp_pass
        cmp #2
        bne @emit_disp          ; pass 1: the target may be unknown
        lda zp_tmp+1
        beq @forward
        cmp #$FF
        bne @too_far
        lda zp_tmp
        bmi @emit_disp
        bpl @too_far
@forward:
        lda zp_tmp
        bmi @too_far
@emit_disp:
        lda zp_tmp
        jsr emit_byte
@done:
        jmp end_of_line
@too_far:
        lda #ERR_BRANCH
        sta zp_err
        rts
@bad_mode:
        lda #ERR_MODE
        sta zp_err
        rts

; ---------------------------------------------------------------- emitting

; A = the byte at the PC. Written in pass 2 only, and only where the PC may
; go: $0800-$3FFF, the RAM the IDE leaves free. The PC always moves on.
emit_byte:
        ldx zp_pass
        cpx #2
        beq @far904_1
        jmp @advance
@far904_1:
        pha
        ; the first byte's address: the PRG's load address
        lda out_any
        bne @not_first
        lda zp_pc
        sta out_first
        lda zp_pc+1
        sta out_first+1
        lda #1
        sta out_any
@not_first:
        inc out_count
        bne @counted
        inc out_count+1
        bne @counted
        inc out_count+2
@counted:
        lda out_mode
        bne @to_file
        ; to memory, when the address is in the RAM the IDE leaves free;
        ; elsewhere the byte is dropped and the program is not runnable
        lda zp_pc+1
        cmp #$08
        bcc @elsewhere
        cmp #$40
        bcs @elsewhere
        ldy #0
        pla
        sta (zp_pc),y
        jmp @range
@elsewhere:
        pla
        lda #0
        sta asm_in_ram
        jmp @range
@to_file:
        pla
        jsr CHROUT
        jsr READST
        beq @range
        lda #ERR_FILE
        sta zp_err
@range:
        ; the range written
        lda zp_pc+1
        cmp zp_out_lo+1
        bcc @new_lo
        bne @check_hi
        lda zp_pc
        cmp zp_out_lo
        bcs @check_hi
@new_lo:
        lda zp_pc
        sta zp_out_lo
        lda zp_pc+1
        sta zp_out_lo+1
@check_hi:
        lda zp_pc+1
        cmp zp_out_hi+1
        bcc @advance
        bne @new_hi
        lda zp_pc
        cmp zp_out_hi
        bcc @advance
@new_hi:
        lda zp_pc
        clc
        adc #1
        sta zp_out_hi
        lda zp_pc+1
        adc #0
        sta zp_out_hi+1
@advance:
        inc zp_pc
        bne @ok
        inc zp_pc+1
@ok:
        rts

; ---------------------------------------------------------------- directives

; A = the directive number.
run_directive:
        cmp #D_CPU+1
        bcs @unknown
        asl
        tax
        lda directive_handlers,x
        sta zp_tmp+2
        lda directive_handlers+1,x
        sta zp_tmp+3
        jmp (zp_tmp+2)
@unknown:
        lda #ERR_DIRECTIVE
        sta zp_err
        rts

directive_handlers:
        .word dir_org, dir_byte, dir_word, dir_dsb, dir_res, dir_align, dir_pad
        .word dir_include, dir_incbin
        .word dir_if, dir_else, dir_endif, dir_ifdef, dir_ifndef
        .word dir_rep, dir_endrep, dir_macro, dir_endmacro, dir_error
        .word dir_end, dir_memarea, dir_cpu

dir_org:
        jsr expr_read
        bcs @err
        jsr set_org
        jmp end_of_line
@err:
        rts

dir_end:
        lda #1
        sta asm_stop
        rts

; .byte: values or "strings", separated by commas.
dir_byte:
        jsr skip_spaces
        jsr peek_char
        cmp #'"'
        beq @string
        jsr expr_read
        bcs @err
        lda zp_val+1
        beq @fits
        cmp #$FF                ; -128..-1 is fine too
        bne @range
@fits:
        lda zp_val
        jsr emit_byte
@next:
        jsr skip_spaces
        jsr peek_char
        cmp #','
        bne @done
        jsr next_char
        jmp dir_byte
@string:
        jsr next_char
@char:
        jsr peek_char
        beq @unterminated
        cmp #'"'
        beq @close
        jsr petscii_to_ascii    ; the same bytes as WinASM65 gives the string
        jsr emit_byte
        jsr next_char
        jmp @char
@close:
        jsr next_char
        jmp @next
@done:
        jmp end_of_line
@range:
        lda #ERR_RANGE
        sta zp_err
@err:
        rts
@unterminated:
        lda #ERR_SYNTAX
        sta zp_err
        rts

; .word: 16-bit values, low byte first.
dir_word:
        jsr expr_read
        bcs @err
        lda zp_val
        jsr emit_byte
        lda zp_val+1
        jsr emit_byte
        jsr skip_spaces
        jsr peek_char
        cmp #','
        bne @done
        jsr next_char
        jmp dir_word
@done:
        jmp end_of_line
@err:
        rts

; .dsb n[,value]: n bytes of the value (0 by default).
dir_dsb:
        jsr expr_read
        bcs @err
        lda zp_val
        sta zp_num
        lda zp_val+1
        sta zp_num+1
        jsr optional_fill       ; zp_val = the fill byte
        bcs @err
        jmp fill_bytes
@err:
        rts

; A second argument after a comma, else 0: zp_val.
optional_fill:
        jsr skip_spaces
        jsr peek_char
        cmp #','
        beq @given
        lda #0
        sta zp_val
        sta zp_val+1
        clc
        rts
@given:
        jsr next_char
        jmp expr_read

; zp_num bytes of zp_val, then the end of the line.
fill_bytes:
        lda zp_num
        ora zp_num+1
        beq @done
        lda zp_val
        jsr emit_byte
        lda zp_err
        bne @err
        lda zp_num
        bne @dec
        dec zp_num+1
@dec:
        dec zp_num
        jmp fill_bytes
@done:
        jmp end_of_line
@err:
        rts

; .res n: n bytes of RAM reserved at the .memarea pointer, which moves on.
; Nothing is emitted and the PC does not move, as on the PC.
dir_res:
        jsr expr_read
        bcs @err
        lda zp_memarea
        clc
        adc zp_val
        sta zp_memarea
        lda zp_memarea+1
        adc zp_val+1
        sta zp_memarea+1
        jmp end_of_line
@err:
        rts

; NAME .res n: the name is the reservation's address.
named_res:
        lda zp_memarea
        sta zp_val
        lda zp_memarea+1
        sta zp_val+1
        jsr define_constant
        lda zp_err
        bne @err
        jmp dir_res
@err:
        rts

; .cpu 6502 | 65c02: the instruction set from here on.
dir_cpu:
        jsr skip_spaces
        jsr read_name
        lda name_tmp
        cmp #4
        beq @plain
        cmp #5
        bne @bad
        lda name_tmp+3
        cmp #'C'
        bne @bad
        lda #1
        sta cpu_65c02
        jmp end_of_line
@plain:
        lda #0
        sta cpu_65c02
        jmp end_of_line
@bad:
        lda #ERR_SYNTAX
        sta zp_err
        rts

; .memarea address: where the next .res goes.
dir_memarea:
        jsr expr_read
        bcs @err
        lda zp_val
        sta zp_memarea
        lda zp_val+1
        sta zp_memarea+1
        jmp end_of_line
@err:
        rts

; Carry set when ".res" is at zp_pos (it is then consumed).
is_res:
        ldy zp_pos
        lda asm_line,y
        cmp #'.'
        bne @no
        iny
        lda asm_line,y
        jsr fold_upper
        cmp #'R'
        bne @no
        iny
        lda asm_line,y
        jsr fold_upper
        cmp #'E'
        bne @no
        iny
        lda asm_line,y
        jsr fold_upper
        cmp #'S'
        bne @no
        iny
        cpy asm_line
        beq @yes                ; the line ends right after
        bcs @yes
        lda asm_line,y
        cmp #' '
        bne @no
@yes:
        sty zp_pos
        sec
        rts
@no:
        clc
        rts

; .align n[,value]: fill up to the next multiple of n (a power of two).
dir_align:
        jsr expr_read
        bcs @err
        ; count = (n - pc % n) % n, with n a power of two: (-pc) & (n-1)
        lda zp_val
        sec
        sbc #1
        sta zp_tmp+2
        lda zp_val+1
        sbc #0
        sta zp_tmp+3
        lda #0
        sec
        sbc zp_pc
        and zp_tmp+2
        sta zp_num
        lda #0
        sbc zp_pc+1
        and zp_tmp+3
        sta zp_num+1
        jsr optional_fill
        bcs @err
        jmp fill_bytes
@err:
        rts

; .pad address[,value]: fill up to the address.
dir_pad:
        jsr expr_read
        bcs @err
        lda zp_val
        sec
        sbc zp_pc
        sta zp_num
        lda zp_val+1
        sbc zp_pc+1
        sta zp_num+1
        bcc @backwards
        jsr optional_fill
        bcs @err
        jmp fill_bytes
@backwards:
        lda #ERR_RANGE
        sta zp_err
@err:
        rts

; A letter typed on the C64 as the ASCII the PC would have stored for it:
; a shifted letter ($C1-$DA, shown upper case) is upper-case ASCII, an
; unshifted one ($41-$5A, shown lower case) is lower-case ASCII. So a
; string assembles to the same bytes on both sides.
petscii_to_ascii:
        cmp #$C1
        bcc @not_shifted
        cmp #$DB
        bcs @done
        and #$7F
        rts
@not_shifted:
        cmp #$41
        bcc @done
        cmp #$5B
        bcs @done
        ora #$20
@done:
        rts

; ---------------------------------------------------------------- messages

; "OK $0801-$0C3F" on the status line.
say_ok:
        lda #0
        sta message_len
        ldx #0
        lda #'O'
        sta message,x
        inx
        lda #'K'
        sta message,x
        inx
        lda #' '
        sta message,x
        inx
        lda zp_out_lo+1
        cmp #$FF
        bne @range
        lda zp_out_lo
        cmp #$FF
        bne @range
        ; nothing was written
        lda #'-'
        sta message,x
        inx
        stx message_len
        rts
@range:
        lda #'$'
        sta message,x
        inx
        lda zp_out_lo+1
        jsr message_hex
        lda zp_out_lo
        jsr message_hex
        lda #'-'
        sta message,x
        inx
        lda #'$'
        sta message,x
        inx
        ; one past the last byte, shown as the last byte
        lda zp_out_hi
        sec
        sbc #1
        sta zp_num
        lda zp_out_hi+1
        sbc #0
        jsr message_hex
        lda zp_num
        jsr message_hex
        stx message_len
        rts

; A as two hex digits into message at X.
message_hex:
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
        adc #6
@num:
        adc #'0'
        sta message,x
        inx
        rts

; "ERR nn: text L nnnn" on the status line.
say_error:
        ldx #0
        lda zp_err
        asl
        asl
        asl
        asl                     ; 16 bytes per message
        tay
@copy:
        lda error_texts,y
        beq @copied
        sta message,x
        inx
        iny
        txa
        and #$0F
        bne @copy
@copied:
        lda #' '
        sta message,x
        inx
        lda #'L'
        sta message,x
        inx
        lda zp_asm_line
        sta zp_num
        lda zp_asm_line+1
        sta zp_num+1
        jsr number_to_digits
        ldy #0
@digits:
        lda digits,y
        sta message,x
        inx
        iny
        cpy #4
        bne @digits
        stx message_len
        rts

; 16 bytes each, zero ended, in the order of the error codes.
error_texts:
        .byte "NO ERROR", 0, 0, 0, 0, 0, 0, 0, 0
        .byte "BAD MNEMONIC", 0, 0, 0, 0
        .byte "BAD OPERAND", 0, 0, 0, 0, 0
        .byte "BAD ADDR MODE", 0, 0, 0
        .byte "UNDEFINED", 0, 0, 0, 0, 0, 0, 0
        .byte "DUPLICATE", 0, 0, 0, 0, 0, 0, 0
        .byte "SYNTAX", 0, 0, 0, 0, 0, 0, 0, 0, 0, 0
        .byte "BRANCH TOO FAR", 0, 0
        .byte "OUT OF RANGE", 0, 0, 0, 0
        .byte "DIVIDE BY ZERO", 0, 0
        .byte "BAD DIRECTIVE", 0, 0, 0
        .byte "NESTING", 0, 0, 0, 0, 0, 0, 0, 0, 0
        .byte "ORG OVERLAPS IDE", 0
        .byte "OUT OF MEMORY", 0, 0, 0
        .byte "FILE ERROR", 0, 0, 0, 0, 0, 0
        .byte "MACRO ERROR", 0, 0, 0, 0, 0
        .byte "USER ERROR", 0, 0, 0, 0, 0, 0

msg_nothing: .byte "ASSEMBLE FIRST (F1)", 0
msg_not_in_ram: .byte "NOT IN RAM: WRITE IT (F2)", 0
msg_write:   .byte "WRITE: ", 0
msg_format:  .byte "FORMAT (P=PRG, B=BIN): ", 0

