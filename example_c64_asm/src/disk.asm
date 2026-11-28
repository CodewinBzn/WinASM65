; WinASM65 C64 - the disk: SEQ text files through the KERNAL, device 8.
;
; A source is a SEQ file of PETSCII lines ended by CR. Loading reads it
; line by line straight into records before the gap; saving walks the
; document with the iterator. After each operation the drive's status
; channel is read and shown, so a "file not found" is a message, not a
; silence.

DEVICE   = 8
LF_DATA  = 2            ; logical file for the data channel
LF_CMD   = 15           ; the command and status channel

; Loads file_name as the document. Carry set on failure (the document is
; then empty, and the status line says why).
disk_load:
        jsr doc_new
        jsr name_with_suffix    ; name_buf = "name,s,r"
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
        jsr CHKIN
        bcs @fail
        lda #0
        sta line_buf
        sta long_line
        sta long_line+1
@char:
        jsr CHRIN
        sta zp_tmp+1
        jsr READST
        sta zp_tmp+2
        bne @last               ; EOF or error: this byte is the last one
        lda zp_tmp+1
        jsr take_char
        jmp @char
@last:
        lda zp_tmp+2
        and #$BF                ; bit 6 = EOF, the others are errors
        bne @error
        lda zp_tmp+1            ; the last byte: a CR closes the line, else data
        jsr take_char
        jsr end_file
        jsr CLRCHN
        lda #LF_DATA
        jsr CLOSE
        jsr drive_status
        lda long_line
        ora long_line+1
        beq @ok
        jsr say_long_line
@ok:
        clc
        rts

@error:
        jsr CLRCHN
        lda #LF_DATA
        jsr CLOSE
        jsr drive_status
        jsr doc_new
        sec
        rts
@fail:
        jsr CLRCHN
        lda #LF_DATA
        jsr CLOSE
        jsr drive_status
        sec
        rts

; The message "LINE nnnn CUT AT 40": a line of the file was longer.
say_long_line:
        ldx #0
@copy:
        lda msg_cut,x
        sta message,x
        inx
        cpx #5
        bne @copy
        lda long_line
        sta zp_num
        lda long_line+1
        sta zp_num+1
        jsr number_to_digits
        ldx #0
@digit:
        lda digits,x
        sta message+5,x
        inx
        cpx #4
        bne @digit
        ldx #0
@rest:
        lda msg_cut+5,x
        sta message+9,x
        inx
        cpx #10
        bne @rest
        lda #19
        sta message_len
        rts
; One byte read from the file: appended to the line, or CR closes the line.
take_char:
        cmp #$0D
        beq @eol
        cmp #$0A
        beq @eol
        ldy line_buf
        cpy #MAX_LINE
        bcs @drop               ; longer than 40: the rest is dropped
        sta line_buf+1,y
        inc line_buf
        rts
@drop:
        ; remembered, so the status line can say which line was cut
        lda long_line
        ora long_line+1
        bne @noted
        lda zp_count
        sta long_line
        lda zp_count+1
        sta long_line+1
@noted:
        rts
@eol:
        jsr push_loaded_line
        rts

; The current line committed as the next record, if there is room.
push_loaded_line:
        jsr doc_full
        bcs @full
        jsr commit_before
        inc zp_count
        bne @c
        inc zp_count+1
@c:
        lda #0
        sta line_buf
        rts
@full:
        ; out of memory: the file is cut here; said on the status line
        ldx #<msg_full
        ldy #>msg_full
        jsr message_at
        lda #0
        sta line_buf
        rts

; The end of the file: a pending partial line is pushed; then the cursor
; goes to line 1. zp_count counted the committed lines; the line buffer is
; line count+1 only when it holds something.
end_file:
        lda line_buf
        beq @no_tail
        jsr push_loaded_line
@no_tail:
        ; zp_count = the records before the gap + 1 for the line buffer, which
        ; is the last line and is empty here. The cursor is on it.
        lda zp_count
        sta zp_cur
        lda zp_count+1
        sta zp_cur+1
        ; A file ending in CR leaves that empty line: dropped unless it is the
        ; only one.
        lda zp_count
        cmp #1
        bne @drop_empty
        lda zp_count+1
        beq @go
@drop_empty:
        ; the empty line buffer at the end is removed: previous line comes in
        jsr load_before
        lda zp_cur
        bne @d
        dec zp_cur+1
@d:
        dec zp_cur
        lda zp_count
        bne @d2
        dec zp_count+1
@d2:
        dec zp_count
@go:
        lda #1
        sta zp_num
        lda #0
        sta zp_num+1
        jsr goto_line
        lda #0
        sta zp_col
        sta zp_modified
        rts

; Saves the document as file_name, overwriting. Carry set on failure.
disk_save:
        jsr name_with_at        ; name_buf = "@0:name,s,w"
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
        lda #1
        sta zp_it_line
        lda #0
        sta zp_it_line+1
        jsr iter_start
@line:
        jsr iter_next
        bcs @done
        lda zp_line_ptr
        ora zp_line_ptr+1
        bne @rec
        lda #<line_buf
        sta zp_line_ptr
        lda #>line_buf
        sta zp_line_ptr+1
@rec:
        ldy #0
        lda (zp_line_ptr),y
        sta zp_tmp
        beq @eol
        ldy #1
@char:
        lda (zp_line_ptr),y
        jsr CHROUT
        iny
        dec zp_tmp
        bne @char
@eol:
        lda #$0D
        jsr CHROUT
        jsr READST
        bne @fail
        jmp @line
@done:
        jsr CLRCHN
        lda #LF_DATA
        jsr CLOSE
        jsr drive_status
        lda #0
        sta zp_modified
        clc
        rts
@fail:
        jsr CLRCHN
        lda #LF_DATA
        jsr CLOSE
        jsr drive_status
        sec
        rts

; Reads the drive's status line into the message.
drive_status:
        lda #LF_CMD
        ldx #DEVICE
        ldy #LF_CMD
        jsr SETLFS
        lda #0
        jsr SETNAM
        jsr OPEN
        bcs @close
        ldx #LF_CMD
        jsr CHKIN
        bcs @close
        ldx #0
@char:
        jsr CHRIN
        cmp #$0D
        beq @end
        cpx #38
        bcs @skip
        sta message,x
        inx
@skip:
        jsr READST
        beq @char
@end:
        stx message_len
@close:
        jsr CLRCHN
        lda #LF_CMD
        jsr CLOSE
        rts

; name_buf = file_name + ",s,r"
name_with_suffix:
        ldx #0
        ldy #0
        jsr copy_name
        lda #','
        sta name_buf,y
        iny
        lda #'S'
        sta name_buf,y
        iny
        lda #','
        sta name_buf,y
        iny
        lda #'R'
        sta name_buf,y
        iny
        sty name_len
        rts

; name_buf = "@0:" + file_name + ",s,w"
name_with_at:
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
        lda #'S'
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

; file_name (from X) appended to name_buf at Y.
copy_name:
        lda file_name,x
        beq @done
        sta name_buf,y
        inx
        iny
        cpx #16
        bne copy_name
@done:
        rts

; X/Y -> a zero-ended text: becomes the status message.
message_at:
        stx zp_src
        sty zp_src+1
        ldy #0
@len:
        lda (zp_src),y
        beq @set
        iny
        bne @len
@set:
        tya
        tax
        jsr set_message
        rts

msg_full:       .byte "OUT OF MEMORY: FILE CUT", 0
msg_cut:        .byte "LINE ", " CUT AT 40"

; Loads the directory as the document: one line per entry, "blocks name
; type", read from the drive's "$" as a BASIC program.
disk_directory:
        jsr doc_new
        lda #LF_DATA
        ldx #DEVICE
        ldy #0
        jsr SETLFS
        lda #1
        ldx #<dollar
        ldy #>dollar
        jsr SETNAM
        jsr OPEN
        bcs @fail
        ldx #LF_DATA
        jsr CHKIN
        bcs @fail
        jsr CHRIN               ; the load address
        jsr CHRIN
@entry:
        jsr CHRIN               ; the link
        jsr CHRIN
        jsr READST
        bne @done
        jsr CHRIN               ; the block count, as a number
        sta zp_num
        jsr CHRIN
        sta zp_num+1
        jsr READST
        bne @done
        lda #0
        sta line_buf
        jsr number_to_digits
        ldx #0
@digits:
        lda digits,x
        sta line_buf+1,x
        inx
        cpx #4
        bne @digits
        lda #' '
        sta line_buf+5
        lda #5
        sta line_buf
@text:
        jsr CHRIN
        beq @end_entry
        ldx line_buf
        cpx #MAX_LINE
        bcs @text
        sta line_buf+1,x
        inc line_buf
        jmp @text
@end_entry:
        jsr push_loaded_line
        jsr READST
        beq @entry
@done:
        jsr end_file
        jsr CLRCHN
        lda #LF_DATA
        jsr CLOSE
        jsr drive_status
        lda #0
        sta file_name           ; the document is nobody's file
        clc
        rts
@fail:
        jsr CLRCHN
        lda #LF_DATA
        jsr CLOSE
        jsr drive_status
        sec
        rts

dollar: .byte "$"
