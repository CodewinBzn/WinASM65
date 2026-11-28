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
