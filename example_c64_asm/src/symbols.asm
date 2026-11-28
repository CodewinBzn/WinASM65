; WinASM65 C64 - the symbol table: a chained hash in the gap of the text
; buffer, rebuilt at every assembly.
;
; 256 heads of 2 bytes, then entries of 22 bytes:
;   +0  flags and length: bit 7 defined, bit 6 local (@name), bits 0-4 length
;   +1  name, 15 bytes, upper case, zero padded; a local name is the scope
;       ordinal (2 bytes) then up to 13 letters
;   +16 value
;   +18 the line that defines it (for the forward-reference rule)
;   +20 the next entry of the chain, 0 at the end
; A symbol gets an entry the first time it is met, defined or not; pass 2
; reports the ones still undefined.

SYM_SIZE  = 22
SYM_DEFINED = $80
SYM_LOCAL = $40
SYM_LENMASK = $1F
SYM_HEADS = 512

; Empties the table at the current gap. Carry set when there is no room.
sym_reset:
        ; base = gap_lo rounded up to 16
        lda zp_gap_lo
        clc
        adc #15
        and #$F0
        sta zp_sym_base
        lda zp_gap_lo+1
        adc #0
        sta zp_sym_base+1
        lda zp_sym_base
        clc
        adc #<SYM_HEADS
        sta zp_sym_top
        lda zp_sym_base+1
        adc #>SYM_HEADS
        sta zp_sym_top+1
        jsr sym_room
        bcs @full
        ; clear the heads
        lda zp_sym_base
        sta zp_dst
        lda zp_sym_base+1
        sta zp_dst+1
        lda #0
        ldy #0
@clear:
        sta (zp_dst),y
        iny
        bne @clear
        inc zp_dst+1
@clear2:
        sta (zp_dst),y
        iny
        bne @clear2
        clc
        rts
@full:
        sec
        rts

; Carry set when one more entry would reach the lines after the gap.
sym_room:
        lda zp_sym_top
        clc
        adc #SYM_SIZE
        tay
        lda zp_sym_top+1
        adc #0
        cmp zp_gap_hi+1
        bcc @ok
        bne @full
        cpy zp_gap_hi
        bcc @ok
@full:
        sec
        rts
@ok:
        clc
        rts

; The hash of name_tmp (len at +0, letters from +1): sum of the letters
; added to the length, one byte. zp_hash.
sym_hash:
        lda name_tmp
        ldx name_tmp
        beq @done
        ldy #1
@add:
        clc
        adc name_tmp,y
        iny
        dex
        bne @add
@done:
        sta zp_hash
        rts

; Looks name_tmp up. Carry set and zp_sym -> the entry when found.
sym_find:
        jsr sym_hash
        lda zp_hash
        asl
        sta zp_src
        lda #0
        rol
        clc
        adc zp_sym_base+1
        sta zp_src+1
        lda zp_src
        clc
        adc zp_sym_base
        sta zp_src
        bcc @head
        inc zp_src+1
@head:
        ldy #0
        lda (zp_src),y
        sta zp_sym
        iny
        lda (zp_src),y
        sta zp_sym+1
@walk:
        lda zp_sym
        ora zp_sym+1
        beq @none
        ldy #0
        lda (zp_sym),y
        and #SYM_LENMASK
        cmp name_tmp
        bne @next
        ; the letters
        ldx name_tmp
        ldy #1
@cmp:
        lda (zp_sym),y
        cmp name_tmp,y
        bne @next
        iny
        dex
        bne @cmp
        sec
        rts
@next:
        ldy #20
        lda (zp_sym),y
        tax
        iny
        lda (zp_sym),y
        sta zp_sym+1
        stx zp_sym
        jmp @walk
@none:
        clc
        rts

; Adds name_tmp as a new, undefined entry at the head of its chain.
; zp_sym -> it. Carry set when out of memory. (sym_find must have been
; called just before: zp_src still points at the head.)
sym_add:
        jsr sym_room
        bcs @full
        lda zp_sym_top
        sta zp_sym
        lda zp_sym_top+1
        sta zp_sym+1
        ; flags/len, name
        ldy #0
        lda name_tmp
        sta (zp_sym),y
        ldx #15
        ldy #1
@name:
        cpy name_tmp
        bcc @copy
        beq @copy
        lda #0
        beq @put
@copy:
        lda name_tmp,y
@put:
        sta (zp_sym),y
        iny
        dex
        bne @name
        ; value, line: 0
        lda #0
        ldy #16
@zero:
        sta (zp_sym),y
        iny
        cpy #20
        bne @zero
        ; chain: next = old head, head = this
        ldy #0
        lda (zp_src),y
        ldy #20
        sta (zp_sym),y
        ldy #1
        lda (zp_src),y
        ldy #21
        sta (zp_sym),y
        ldy #0
        lda zp_sym
        sta (zp_src),y
        iny
        lda zp_sym+1
        sta (zp_src),y
        ; the top moves
        lda zp_sym_top
        clc
        adc #SYM_SIZE
        sta zp_sym_top
        bcc @ok
        inc zp_sym_top+1
@ok:
        clc
        rts
@full:
        sec
        rts

; name_tmp found or added: zp_sym -> the entry. Carry set when out of memory.
sym_find_or_add:
        jsr sym_find
        bcs @found
        jsr sym_add
        rts
@found:
        clc
        rts

; Defines zp_sym with the value in zp_val at line zp_asm_line.
sym_define:
        ldy #16
        lda zp_val
        sta (zp_sym),y
        iny
        lda zp_val+1
        sta (zp_sym),y
        iny
        lda zp_asm_line
        sta (zp_sym),y
        iny
        lda zp_asm_line+1
        sta (zp_sym),y
        ldy #0
        lda (zp_sym),y
        ora #SYM_DEFINED
        sta (zp_sym),y
        rts

; The value of zp_sym into zp_val; carry set when the entry is undefined.
; zp_fwd is set when the entry is defined on a later line than the current
; one, which is what makes a forward reference assemble as the PC does.
sym_value:
        ldy #0
        lda (zp_sym),y
        bpl @undefined
        ldy #16
        lda (zp_sym),y
        sta zp_val
        iny
        lda (zp_sym),y
        sta zp_val+1
        ; defined later than the current line?
        iny
        lda (zp_sym),y
        sta zp_tmp
        iny
        lda (zp_sym),y
        sta zp_tmp+1
        lda zp_tmp+1
        cmp zp_asm_line+1
        bcc @ok
        bne @later
        lda zp_tmp
        cmp zp_asm_line
        bcc @ok
        beq @ok
@later:
        lda #1
        sta zp_fwd
@ok:
        clc
        rts
@undefined:
        lda #1
        sta zp_fwd
        sec
        rts

; The local form of name_tmp: the scope ordinal goes in front of the name,
; which is cut to 13 letters.
sym_localise:
        lda name_tmp
        cmp #14
        bcc @len
        lda #13
@len:
        sta zp_tmp
        tax
        ; shift the letters right by two, from the end
        ldy zp_tmp
@shift:
        lda name_tmp,y
        sta name_tmp+2,y
        dey
        bne @shift
        lda zp_scope
        sta name_tmp+1
        lda zp_scope+1
        sta name_tmp+2
        lda zp_tmp
        clc
        adc #2
        sta name_tmp
        rts

name_tmp: .dsb 17               ; [len][up to 16 chars]
