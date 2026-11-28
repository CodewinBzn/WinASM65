; WinASM65 C64 - the zero page the IDE owns: $02-$8F, BASIC's own, which is
; never re-entered while the IDE runs. $90-$FF belongs to the KERNAL.

        .memarea $02

zp_src      .res 2     ; generic source pointer
zp_dst      .res 2     ; generic destination pointer
zp_tmp      .res 4     ; scratch, four bytes
zp_len      .res 2     ; a byte count for copies

; ---- the text buffer: a gap buffer of line records, see editor.asm
zp_gap_lo   .res 2     ; first free byte: the lines before the cursor end here
zp_gap_hi   .res 2     ; first byte of the lines after the cursor
zp_cur      .res 2     ; number of the line in the line buffer, from 1
zp_count    .res 2     ; number of lines in the document, at least 1
zp_top      .res 2     ; number of the line on screen row 0
zp_col      .res 1     ; cursor column in the line buffer, 0..40
zp_modified .res 1     ; not 0: the document changed since it was loaded or saved
zp_insert   .res 1     ; not 0: typing inserts, else it overwrites

; ---- drawing
zp_line_ptr .res 2     ; the record being drawn or scanned
zp_row      .res 1     ; screen row being drawn
zp_scr      .res 2     ; screen address of the row
zp_colp     .res 2     ; colour RAM address of the row
zp_state    .res 1     ; the colourer's state within the line
zp_colour   .res 1     ; the colour of the cell being drawn

; ---- the line iterator: walks the document in order across the gap
zp_it_ptr   .res 2     ; pointer to the next record, or 0 when the next line is the line buffer
zp_it_line  .res 2     ; number of the line the iterator will return next

; ---- numbers and prompts
zp_num      .res 2     ; a 16-bit number to print or parse
zp_key      .res 1     ; the last key read

; ---- the assembler
zp_pos      .res 1     ; index of the next character in asm_line (1-based)
zp_pc       .res 2     ; the address being assembled
zp_pass     .res 1     ; 1 or 2
zp_fwd      .res 1     ; not 0: the expression just read used a symbol defined later
zp_err      .res 1     ; the error code, 0 when none
zp_asm_line .res 2     ; the source line being assembled
zp_val      .res 2     ; the expression evaluator's value
zp_sym      .res 2     ; a symbol entry
zp_sym_top  .res 2     ; the first free byte of the symbol area
zp_sym_base .res 2     ; the hash heads (512 bytes), then the entries
zp_scope    .res 2     ; the ordinal of the last global label, for @names
zp_out_lo   .res 2     ; the lowest address written
zp_out_hi   .res 2     ; one past the highest address written
zp_mode     .res 1     ; the addressing mode found
zp_opc      .res 2     ; the opcode entry
zp_level    .res 1     ; the expression evaluator's precedence level
zp_hash     .res 1     ; a name's hash
zp_opstart  .res 1     ; where the operand began, to read it again
zp_memarea  .res 2     ; the .res pointer: RAM reserved by name, not emitted
zp_seq      .res 2     ; the line's sequence number in the pass: the forward rule
