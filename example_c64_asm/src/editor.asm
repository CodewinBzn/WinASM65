; WinASM65 C64 - the document: a gap buffer of line records.
;
; A record is [len][chars...][len]: the length twice, so the records can be
; walked in both directions. The lines before the cursor's line sit packed
; from TEXT_BASE up to zp_gap_lo; the lines after it sit packed from
; zp_gap_hi up to TEXT_TOP. The cursor's line itself is not in the buffer:
; it lives in line_buf while the cursor is on it, and goes back into the
; buffer, before or after the gap, when the cursor leaves it. So typing
; never moves more than one line, and moving the cursor moves one record.

TEXT_BASE = $4000
TEXT_TOP  = $9000
MAX_LINE  = 40
REC_OVERHEAD = 2

; An empty document: one empty line, the cursor on it.
doc_new:
        lda #<TEXT_BASE
        sta zp_gap_lo
        lda #>TEXT_BASE
        sta zp_gap_lo+1
        lda #<TEXT_TOP
        sta zp_gap_hi
        lda #>TEXT_TOP
        sta zp_gap_hi+1
        lda #1
        sta zp_cur
        sta zp_count
        sta zp_top
        lda #0
        sta zp_cur+1
        sta zp_count+1
        sta zp_top+1
        sta zp_col
        sta zp_modified
        sta line_buf
        lda #1
        sta zp_insert
        rts

; Carry set when there is no room for one more full line.
doc_full:
        lda zp_gap_hi
        sec
        sbc zp_gap_lo
        tay
        lda zp_gap_hi+1
        sbc zp_gap_lo+1
        bne @room               ; more than 255 bytes free
        cpy #MAX_LINE + REC_OVERHEAD + 1
        bcc @full
@room:
        clc
        rts
@full:
        sec
        rts

; ---------------------------------------------------------------- the line buffer in and out

; Writes line_buf as a record at zp_gap_lo (it becomes the line before the cursor).
commit_before:
        lda zp_gap_lo
        sta zp_dst
        lda zp_gap_lo+1
        sta zp_dst+1
        jsr write_record
        ; zp_gap_lo += len + 2
        lda line_buf
        clc
        adc #REC_OVERHEAD
        adc zp_gap_lo
        sta zp_gap_lo
        bcc @done
        inc zp_gap_lo+1
@done:
        rts

; Writes line_buf as a record ending at zp_gap_hi (it becomes the line after the cursor).
commit_after:
        lda zp_gap_hi
        sec
        sbc line_buf
        sta zp_dst
        lda zp_gap_hi+1
        sbc #0
        sta zp_dst+1
        lda zp_dst
        sec
        sbc #REC_OVERHEAD
        sta zp_dst
        bcs @hi
        dec zp_dst+1
@hi:
        lda zp_dst
        sta zp_gap_hi
        lda zp_dst+1
        sta zp_gap_hi+1
        jsr write_record
        rts

; line_buf -> record at zp_dst.
write_record:
        ldy #0
        lda line_buf
        sta (zp_dst),y
        tax                     ; X = len
        beq @empty
        ldy #1
@copy:
        lda line_buf,y
        sta (zp_dst),y
        iny
        dex
        bne @copy
        jmp @tail
@empty:
        ldy #1
@tail:
        lda line_buf
        sta (zp_dst),y          ; Y = len + 1: the trailing length
        rts

; The record at zp_gap_hi -> line_buf; zp_gap_hi moves past it.
load_after:
        lda zp_gap_hi
        sta zp_src
        lda zp_gap_hi+1
        sta zp_src+1
        jsr read_record
        lda line_buf
        clc
        adc #REC_OVERHEAD
        adc zp_gap_hi
        sta zp_gap_hi
        bcc @done
        inc zp_gap_hi+1
@done:
        rts

; The record ending at zp_gap_lo -> line_buf; zp_gap_lo moves before it.
load_before:
        ; the trailing length is at gap_lo - 1
        lda zp_gap_lo
        sec
        sbc #1
        sta zp_src
        lda zp_gap_lo+1
        sbc #0
        sta zp_src+1
        ldy #0
        lda (zp_src),y          ; len
        clc
        adc #1                  ; len + 1 more bytes back to the head
        sta zp_tmp
        lda zp_src
        sec
        sbc zp_tmp
        sta zp_src
        bcs @hi
        dec zp_src+1
@hi:
        lda zp_src
        sta zp_gap_lo
        lda zp_src+1
        sta zp_gap_lo+1
        jsr read_record
        rts

; record at zp_src -> line_buf.
read_record:
        ldy #0
        lda (zp_src),y
        sta line_buf
        tax
        beq @done
        ldy #1
@copy:
        lda (zp_src),y
        sta line_buf,y
        iny
        dex
        bne @copy
@done:
        rts

; ---------------------------------------------------------------- cursor moves

; The cursor one line down. Carry set when already on the last line.
cursor_down:
        lda zp_cur
        cmp zp_count
        bne @move
        lda zp_cur+1
        cmp zp_count+1
        bne @move
        sec
        rts
@move:
        jsr commit_before
        jsr load_after
        inc zp_cur
        bne @ok
        inc zp_cur+1
@ok:
        jsr clamp_col
        clc
        rts

; The cursor one line up. Carry set when already on the first line.
cursor_up:
        lda zp_cur
        cmp #1
        bne @move
        lda zp_cur+1
        bne @move
        sec
        rts
@move:
        jsr commit_after
        jsr load_before
        lda zp_cur
        bne @dec
        dec zp_cur+1
@dec:
        dec zp_cur
        jsr clamp_col
        clc
        rts

; The column kept inside the line.
clamp_col:
        lda zp_col
        cmp line_buf
        bcc @ok
        beq @ok
        lda line_buf
        sta zp_col
@ok:
        rts

; The cursor on line zp_num (1..count), moving one line at a time.
goto_line:
        lda zp_num
        ora zp_num+1
        bne @check
        lda #1                  ; 0 means 1
        sta zp_num
@check:
        ; clamp to count
        lda zp_num+1
        cmp zp_count+1
        bcc @loop
        bne @clamp
        lda zp_num
        cmp zp_count
        bcc @loop
        beq @loop
@clamp:
        lda zp_count
        sta zp_num
        lda zp_count+1
        sta zp_num+1
@loop:
        lda zp_cur
        cmp zp_num
        bne @differ
        lda zp_cur+1
        cmp zp_num+1
        bne @differ
        rts
@differ:
        ; cur < num ? down : up
        lda zp_cur+1
        cmp zp_num+1
        bcc @down
        bne @up
        lda zp_cur
        cmp zp_num
        bcc @down
@up:
        jsr cursor_up
        jmp @loop
@down:
        jsr cursor_down
        jmp @loop

; ---------------------------------------------------------------- editing the line buffer

; A = character to put at the cursor. Carry set when the line is full.
insert_char:
        sta zp_tmp
        lda zp_insert
        beq @overwrite
        lda line_buf
        cmp #MAX_LINE
        bcs @full
        ; shift [col, len) right by one
        ldy line_buf
@shift:
        cpy zp_col
        beq @place
        lda line_buf,y          ; char at index y (1-based), moving to y+1
        sta line_buf+1,y
        dey
        jmp @shift
@place:
        inc line_buf
        jmp @store
@overwrite:
        lda zp_col
        cmp #MAX_LINE
        bcs @full
        cmp line_buf
        bcc @store
        inc line_buf            ; typing at the end extends the line
@store:
        ldy zp_col
        lda zp_tmp
        sta line_buf+1,y
        inc zp_col
        lda #1
        sta zp_modified
        clc
        rts
@full:
        sec
        rts

; The character before the cursor removed. Carry set when at column 0.
delete_char:
        lda zp_col
        beq @at_start
        ; shift [col, len) left by one
        ldy zp_col
@shift:
        cpy line_buf
        beq @done
        lda line_buf+1,y
        sta line_buf,y
        iny
        jmp @shift
@done:
        dec line_buf
        dec zp_col
        lda #1
        sta zp_modified
        clc
        rts
@at_start:
        sec
        rts

; The line joined to the previous one, when both fit. Carry set when not done.
join_previous:
        lda zp_cur
        cmp #1
        bne @check
        lda zp_cur+1
        beq @no
@check:
        ; previous length is at gap_lo - 1
        lda zp_gap_lo
        sec
        sbc #1
        sta zp_src
        lda zp_gap_lo+1
        sbc #0
        sta zp_src+1
        ldy #0
        lda (zp_src),y
        sta zp_tmp+2            ; previous len
        clc
        adc line_buf
        cmp #MAX_LINE+1
        bcs @no
        ; move line_buf right by prev len, from the end: dst[i + prev] = src[i]
        ldy line_buf
        beq @moved
@mv:
        tya
        clc
        adc zp_tmp+2
        tax                     ; X = i + prev
        lda line_buf,y
        sta line_buf,x
        dey
        bne @mv
@moved:
        ; bring the previous line in front
        lda line_buf
        clc
        adc zp_tmp+2
        sta line_buf            ; new len
        jsr load_before_into_front
        lda zp_tmp+2
        sta zp_col
        lda zp_cur
        bne @dec
        dec zp_cur+1
@dec:
        dec zp_cur
        lda zp_count
        bne @dec2
        dec zp_count+1
@dec2:
        dec zp_count
        lda #1
        sta zp_modified
        clc
        rts
@no:
        sec
        rts

; The record ending at zp_gap_lo copied to line_buf+1 .. +prev (without
; touching the length byte), and removed from the buffer.
load_before_into_front:
        lda zp_gap_lo
        sec
        sbc #1
        sta zp_src
        lda zp_gap_lo+1
        sbc #0
        sta zp_src+1
        ldy #0
        lda (zp_src),y          ; prev len
        clc
        adc #1
        sta zp_tmp
        lda zp_src
        sec
        sbc zp_tmp
        sta zp_src
        bcs @hi
        dec zp_src+1
@hi:
        lda zp_src
        sta zp_gap_lo
        lda zp_src+1
        sta zp_gap_lo+1
        ldy #0
        lda (zp_src),y
        tax                     ; X = prev len
        beq @done
        ldy #1
@copy:
        lda (zp_src),y
        sta line_buf,y
        iny
        dex
        bne @copy
@done:
        rts

; RETURN: the line split at the cursor; the cursor at the start of the new line.
split_line:
        jsr doc_full
        bcs @full
        ; tail = [col, len) -> saved in tail_buf
        ldy zp_col
        ldx #0
@tail:
        cpy line_buf
        beq @cut
        lda line_buf+1,y
        sta tail_buf+1,x
        iny
        inx
        jmp @tail
@cut:
        stx tail_buf
        lda zp_col
        sta line_buf            ; the head keeps [0, col)
        jsr commit_before
        ; the tail becomes the line buffer
        ldx tail_buf
        stx line_buf
        beq @copied
        ldy #1
@copy:
        lda tail_buf,y
        sta line_buf,y
        iny
        dex
        bne @copy
@copied:
        lda #0
        sta zp_col
        inc zp_cur
        bne @c1
        inc zp_cur+1
@c1:
        inc zp_count
        bne @c2
        inc zp_count+1
@c2:
        lda #1
        sta zp_modified
        clc
        rts
@full:
        sec
        rts

; The cursor's line removed; the next one (or the previous, at the end) takes its place.
kill_line:
        lda #1
        sta zp_modified
        lda zp_count
        cmp #1
        bne @many
        lda zp_count+1
        bne @many
        lda #0                  ; the only line: emptied
        sta line_buf
        sta zp_col
        rts
@many:
        lda zp_cur
        cmp zp_count
        bne @next
        lda zp_cur+1
        cmp zp_count+1
        bne @next
        ; last line: the previous one comes in
        jsr load_before
        lda zp_cur
        bne @d
        dec zp_cur+1
@d:
        dec zp_cur
        jmp @count
@next:
        jsr load_after
@count:
        lda zp_count
        bne @d2
        dec zp_count+1
@d2:
        dec zp_count
        jsr clamp_col
        rts

; ---------------------------------------------------------------- the iterator

; Starts the iterator at line zp_it_line.
iter_start:
        ; is it before, at, or after the cursor's line?
        lda zp_it_line+1
        cmp zp_cur+1
        bcc @before
        bne @after
        lda zp_it_line
        cmp zp_cur
        bcc @before
        beq @at
@after:
        ; walk from gap_hi, (it_line - cur - 1) records
        lda zp_gap_hi
        sta zp_it_ptr
        lda zp_gap_hi+1
        sta zp_it_ptr+1
        lda zp_it_line
        sec
        sbc zp_cur
        sta zp_tmp
        lda zp_it_line+1
        sbc zp_cur+1
        sta zp_tmp+1
        ; skip tmp-1 records
        lda zp_tmp
        bne @s1
        dec zp_tmp+1
@s1:
        dec zp_tmp
        jmp @skip
@before:
        lda #<TEXT_BASE
        sta zp_it_ptr
        lda #>TEXT_BASE
        sta zp_it_ptr+1
        lda zp_it_line
        sec
        sbc #1
        sta zp_tmp
        lda zp_it_line+1
        sbc #0
        sta zp_tmp+1
@skip:
        lda zp_tmp
        ora zp_tmp+1
        beq @done
        jsr iter_advance_ptr
        lda zp_tmp
        bne @s2
        dec zp_tmp+1
@s2:
        dec zp_tmp
        jmp @skip
@at:
        lda #0
        sta zp_it_ptr
        sta zp_it_ptr+1
@done:
        rts

; zp_it_ptr past the record it points to.
iter_advance_ptr:
        ldy #0
        lda (zp_it_ptr),y
        clc
        adc #REC_OVERHEAD
        adc zp_it_ptr
        sta zp_it_ptr
        bcc @ok
        inc zp_it_ptr+1
@ok:
        rts

; The next line: zp_line_ptr -> record, or 0 for the line buffer. Carry set
; past the last line. zp_it_line counts up.
iter_next:
        ; past the end?
        lda zp_it_line+1
        cmp zp_count+1
        bcc @have
        bne @end
        lda zp_it_line
        cmp zp_count
        bcc @have
        bne @end
@have:
        ; the cursor's line?
        lda zp_it_line
        cmp zp_cur
        bne @record
        lda zp_it_line+1
        cmp zp_cur+1
        bne @record
        lda #0
        sta zp_line_ptr
        sta zp_line_ptr+1
        ; after it, the records resume at gap_hi
        lda zp_gap_hi
        sta zp_it_ptr
        lda zp_gap_hi+1
        sta zp_it_ptr+1
        jmp @count
@record:
        lda zp_it_ptr
        sta zp_line_ptr
        lda zp_it_ptr+1
        sta zp_line_ptr+1
        jsr iter_advance_ptr
@count:
        inc zp_it_line
        bne @ok
        inc zp_it_line+1
@ok:
        clc
        rts
@end:
        sec
        rts

; ---------------------------------------------------------------- find

; Looks for find_buf from the line after the cursor; carry clear and the
; cursor on the match when found.
find_next:
        lda find_buf
        beq @none
        lda zp_cur
        sta zp_tmp+2
        lda zp_cur+1
        sta zp_tmp+3            ; where we started
@step:
        jsr cursor_down
        bcs @wrap
@test:
        jsr line_contains
        bcc @step
        clc
        rts
@wrap:
        ; back to the top and search down to the start line
        lda #1
        sta zp_num
        lda #0
        sta zp_num+1
        jsr goto_line
@from_top:
        jsr line_contains
        bcs @found
        lda zp_cur
        cmp zp_tmp+2
        bne @more
        lda zp_cur+1
        cmp zp_tmp+3
        beq @none
@more:
        jsr cursor_down
        bcs @none
        jmp @from_top
@found:
        clc
        rts
@none:
        sec
        rts

; Carry set when line_buf contains find_buf; zp_col at the match.
line_contains:
        lda line_buf
        sec
        sbc find_buf
        bcc @no                 ; shorter than the pattern
        sta zp_tmp              ; last start index
        lda #0
        sta zp_tmp+1            ; start index
@start:
        ldy #0                  ; offset in the pattern
@cmp:
        tya
        clc
        adc zp_tmp+1
        tax
        lda line_buf+1,x
        jsr fold_upper
        sta zp_tmp+2
        lda find_buf+1,y
        jsr fold_upper
        cmp zp_tmp+2
        bne @next
        iny
        cpy find_buf
        bne @cmp
        lda zp_tmp+1
        sta zp_col
        sec
        rts
@next:
        inc zp_tmp+1
        lda zp_tmp+1
        cmp zp_tmp
        bcc @start
        beq @start
@no:
        clc
        rts

; ---------------------------------------------------------------- buffers


; ---------------------------------------------------------------- blocks

; A block is a range of whole lines, block_start..block_end, marked with
; <-B and <-E. <-C copies it after the cursor's line; <-D deletes it.

; Carry set when no block is marked or the marks are reversed.
block_valid:
        lda block_start
        ora block_start+1
        beq @no
        lda block_end
        ora block_end+1
        beq @no
        ; start <= end
        lda block_end+1
        cmp block_start+1
        bcc @no
        bne @yes
        lda block_end
        cmp block_start
        bcc @no
@yes:
        ; both within the document
        lda block_end+1
        cmp zp_count+1
        bcc @ok
        bne @no
        lda block_end
        cmp zp_count
        bcc @ok
        beq @ok
@no:
        sec
        rts
@ok:
        clc
        rts

; The block's lines deleted. The cursor lands where the block was.
block_delete:
        jsr block_valid
        bcs @no
        ; how many lines
        lda block_end
        sec
        sbc block_start
        sta zp_tmp+2
        lda block_end+1
        sbc block_start+1
        sta zp_tmp+3
        inc zp_tmp+2
        bne @count
        inc zp_tmp+3
@count:
        lda block_start
        sta zp_num
        lda block_start+1
        sta zp_num+1
        jsr goto_line
@kill:
        jsr kill_line
        lda zp_tmp+2
        bne @dec
        dec zp_tmp+3
@dec:
        dec zp_tmp+2
        lda zp_tmp+2
        ora zp_tmp+3
        bne @kill
        lda #0
        sta block_start
        sta block_start+1
        sta block_end
        sta block_end+1
        clc
        rts
@no:
        sec
        rts

; The block's lines copied after the cursor's line, which must be outside
; the block. The cursor ends on the last copied line.
block_copy:
        jsr block_valid
        bcc @far840_5
        jmp @no
@far840_5:
        ; the destination: the cursor's line, outside the block
        lda zp_cur
        sta block_dest
        lda zp_cur+1
        sta block_dest+1
        ; dest < start or dest > end
        lda zp_cur+1
        cmp block_start+1
        bcc @outside
        bne @check_end
        lda zp_cur
        cmp block_start
        bcc @outside
@check_end:
        lda block_end+1
        cmp zp_cur+1
        bcc @outside
        beq @far858_4
        jmp @no
@far858_4:
        lda block_end
        cmp zp_cur
        bcc @far861_3
        jmp @no
@far861_3:
@outside:
        ; count = end - start + 1; from the end down
        lda block_end
        sec
        sbc block_start
        sta zp_tmp+2
        lda block_end+1
        sbc block_start+1
        sta zp_tmp+3
        inc zp_tmp+2
        bne @c
        inc zp_tmp+3
@c:
        lda block_end
        sta block_line
        lda block_end+1
        sta block_line+1
@one:
        jsr doc_full
        bcc @far881_2
        jmp @full
@far881_2:
        ; take the line
        lda block_line
        sta zp_num
        lda block_line+1
        sta zp_num+1
        jsr goto_line
        ldx #0
@take:
        lda line_buf,x
        sta tail_buf,x
        inx
        cpx #41
        bne @take
        ; to the destination, then a new line after it holding the copy
        lda block_dest
        sta zp_num
        lda block_dest+1
        sta zp_num+1
        jsr goto_line
        jsr commit_before       ; the destination line goes before the gap
        ldx #0
@put:
        lda tail_buf,x
        sta line_buf,x
        inx
        cpx #41
        bne @put
        inc zp_cur
        bne @c1
        inc zp_cur+1
@c1:
        inc zp_count
        bne @c2
        inc zp_count+1
@c2:
        ; the block moved down by one when it was after the destination
        lda block_start+1
        cmp block_dest+1
        bcc @before_dest
        bne @after_dest
        lda block_start
        cmp block_dest
        bcc @before_dest
@after_dest:
        inc block_start
        bne @a1
        inc block_start+1
@a1:
        inc block_end
        bne @a2
        inc block_end+1
@a2:
        inc block_line
        bne @before_dest
        inc block_line+1
@before_dest:
        ; the next line of the block to copy: the one before
        lda block_line
        bne @d
        dec block_line+1
@d:
        dec block_line
        lda zp_tmp+2
        bne @d2
        dec zp_tmp+3
@d2:
        dec zp_tmp+2
        lda zp_tmp+2
        ora zp_tmp+3
        beq @far951_1
        jmp @one
@far951_1:
        lda #1
        sta zp_modified
        lda #0
        sta zp_col
        clc
        rts
@full:
@no:
        sec
        rts
