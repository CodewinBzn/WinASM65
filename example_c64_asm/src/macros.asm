; WinASM65 C64 - where the lines come from: the document, a macro body,
; a repeated block, an included file. A stack of frames, the top one
; feeding fetch_line; plus the conditionals and the anonymous labels.
;
; A macro body is not copied: the table remembers the document line its
; body starts on, and an expansion is the document iterator pointed there,
; the caller's position saved in the frame. A .rep is the same iterator
; sent back to the block's first line. An include is a run of records in
; the arena, which grows down from the top of the gap.

FRAME_SIZE  = 16
MAX_FRAMES  = 6
F_NONE   = 0
F_MACRO  = 1
F_REP    = 2
F_ARENA  = 3
; frame layout
FR_KIND   = 0
FR_IT_PTR = 1           ; the caller's iterator, 2 bytes
FR_IT_LINE = 3          ; 2 bytes
FR_START  = 5           ; the block's first line (rep), the include's line (arena)
FR_COUNT  = 7           ; iterations left (rep)
FR_SCOPE  = 9           ; the caller's @ scope
FR_PTR    = 11          ; the arena cursor
FR_END    = 13          ; the arena end
FR_LEVEL  = 15          ; the macro level (argument set)

MAX_MACROS = 16
MAC_SIZE   = 18         ; [len][name 15][line 2]
MAX_PARAMS = 4
MAX_LEVELS = 4
ARG_SIZE   = 24         ; [len][chars 23]
PARAM_SIZE = 16         ; [len][chars 15]
MAX_COND   = 8
MAX_ANON   = 64

; ---------------------------------------------------------------- reset

; At the start of a pass: no frames, no conditionals, no anonymous labels;
; the macro table and the arena are kept across the passes (they are
; filled in pass 1 and read in pass 2), and emptied before pass 1.
source_reset:
        lda #0
        sta frame_depth
        sta cond_depth
        sta cond_off
        sta skip_depth
        sta skip_kind
        sta zp_seq
        sta zp_seq+1
        sta expansions
        sta expansions+1
        rts

; Before pass 1: the tables are empty too.
tables_reset:
        lda #0
        sta macro_count
        sta include_count
        sta anon_count          ; filled in pass 1, read in both
        lda zp_gap_hi
        sta arena_low
        lda zp_gap_hi+1
        sta arena_low+1
        rts

; ---------------------------------------------------------------- fetch

; The next line into asm_line, zp_asm_line = its document line, zp_seq
; one more. Carry set at the end of the document. An end inside a macro
; body is an error.
fetch_line:
        lda frame_depth
        beq @document
        jsr top_frame           ; zp_src -> the top frame
        ldy #FR_KIND
        lda (zp_src),y
        cmp #F_ARENA
        beq @arena
        ; a macro body or a repeated block: the document iterator
        jsr iter_next
        bcs @unexpected_end
        jsr set_doc_line
        jsr copy_line
        ldy #FR_KIND
        lda (zp_src),y
        cmp #F_MACRO
        bne @counted
        jsr substitute_params
        jmp @counted
@document:
        jsr iter_next
        bcs @end
        jsr set_doc_line
        jsr copy_line
@counted:
        inc zp_seq
        bne @ok
        inc zp_seq+1
@ok:
        clc
        rts
@end:
        sec
        rts
@unexpected_end:
        lda #ERR_NESTING
        sta zp_err
        sec
        rts
@arena:
        ldy #FR_PTR
        lda (zp_src),y
        sta zp_line_ptr
        iny
        lda (zp_src),y
        sta zp_line_ptr+1
        ; at the end of the include?
        ldy #FR_END
        lda zp_line_ptr
        cmp (zp_src),y
        bne @more
        iny
        lda zp_line_ptr+1
        cmp (zp_src),y
        bne @more
        jsr pop_frame
        jmp fetch_line
@more:
        jsr copy_line
        ; the cursor past the record
        lda asm_line
        clc
        adc #REC_OVERHEAD
        adc zp_line_ptr
        ldy #FR_PTR
        sta (zp_src),y
        lda zp_line_ptr+1
        adc #0
        iny
        sta (zp_src),y
        ; the line reported is the .include's
        ldy #FR_START
        lda (zp_src),y
        sta zp_asm_line
        iny
        lda (zp_src),y
        sta zp_asm_line+1
        jmp @counted

; zp_asm_line = the line the iterator just returned.
set_doc_line:
        lda zp_it_line
        sec
        sbc #1
        sta zp_asm_line
        lda zp_it_line+1
        sbc #0
        sta zp_asm_line+1
        rts

; zp_src -> the top frame.
top_frame:
        lda frame_depth
        sec
        sbc #1
        jsr frame_address
        rts

; A = a frame index -> zp_src.
frame_address:
        asl
        asl
        asl
        asl                     ; * 16
        clc
        adc #<frames
        sta zp_src
        lda #>frames
        adc #0
        sta zp_src+1
        rts

; A new top frame of kind A, zeroed. Carry set when the stack is full.
push_frame:
        pha
        lda frame_depth
        cmp #MAX_FRAMES
        bcs @full
        jsr frame_address
        inc frame_depth
        ldy #FRAME_SIZE-1
        lda #0
@zero:
        sta (zp_src),y
        dey
        bpl @zero
        pla
        ldy #FR_KIND
        sta (zp_src),y
        clc
        rts
@full:
        pla
        lda #ERR_NESTING
        sta zp_err
        sec
        rts

; The top frame dropped; a macro frame restores the iterator and the scope.
pop_frame:
        jsr top_frame
        ldy #FR_KIND
        lda (zp_src),y
        cmp #F_MACRO
        bne @dropped
        ldy #FR_IT_PTR
        lda (zp_src),y
        sta zp_it_ptr
        iny
        lda (zp_src),y
        sta zp_it_ptr+1
        iny
        lda (zp_src),y
        sta zp_it_line
        iny
        lda (zp_src),y
        sta zp_it_line+1
        ldy #FR_SCOPE
        lda (zp_src),y
        sta zp_scope
        iny
        lda (zp_src),y
        sta zp_scope+1
@dropped:
        dec frame_depth
        rts

; ---------------------------------------------------------------- macros

; .macro name p1, p2: registered in pass 1 (its body starts on the next
; document line); the body is then skipped, in both passes.
dir_macro:
        lda frame_depth
        bne @not_here           ; a macro in an include or a macro: no
        jsr skip_spaces
        jsr peek_char
        jsr is_name_char
        bcc @syntax
        jsr read_name
        lda zp_pass
        cmp #1
        bne @skip
        jsr macro_find
        bcs @duplicate
        lda macro_count
        cmp #MAX_MACROS
        bcs @too_many
        jsr macro_address       ; zp_dst -> the new entry
        inc macro_count
        ldy #0
@copy:
        lda name_tmp,y
        sta (zp_dst),y
        iny
        cpy #16
        bne @copy
        lda zp_asm_line
        clc
        adc #1
        sta (zp_dst),y
        iny
        lda zp_asm_line+1
        adc #0
        sta (zp_dst),y
@skip:
        lda #1
        sta skip_depth
        lda #F_MACRO
        sta skip_kind
        rts
@syntax:
        lda #ERR_SYNTAX
        sta zp_err
        rts
@duplicate:
        lda #ERR_DUPLICATE
        sta zp_err
        rts
@too_many:
@not_here:
        lda #ERR_MACRO
        sta zp_err
        rts

; A = a macro index -> zp_dst.
macro_address:
        tax
        lda #<macros
        sta zp_dst
        lda #>macros
        sta zp_dst+1
        cpx #0
        beq @done
@add:
        lda zp_dst
        clc
        adc #MAC_SIZE
        sta zp_dst
        bcc @c
        inc zp_dst+1
@c:
        dex
        bne @add
@done:
        rts

; Looks name_tmp up among the macros. Carry set and zp_dst -> the entry.
macro_find:
        lda #<macros
        sta zp_dst
        lda #>macros
        sta zp_dst+1
        ldx macro_count
        beq @none
@entry:
        ldy #0
        lda (zp_dst),y
        cmp name_tmp
        bne @next
        ldy #1
@cmp:
        lda (zp_dst),y
        cmp name_tmp,y
        bne @next
        iny
        cpy name_tmp
        bcc @cmp
        beq @cmp
        sec
        rts
@next:
        lda zp_dst
        clc
        adc #MAC_SIZE
        sta zp_dst
        bcc @same
        inc zp_dst+1
@same:
        dex
        bne @entry
@none:
        clc
        rts

; A macro named name_tmp is called with the rest of the line as arguments.
; zp_dst -> its entry.
macro_call:
        ; the entry's body line, before name_tmp and zp_dst get reused
        ldy #16
        lda (zp_dst),y
        sta zp_num
        iny
        lda (zp_dst),y
        sta zp_num+1
        ; the level: how many macro frames are open
        jsr macro_level
        cmp #MAX_LEVELS
        bcs @too_deep
        sta zp_tmp+2            ; the new level
        jsr read_args           ; into args[level]
        lda zp_err
        bne @done
        jsr read_params         ; from the .macro line into params[level]
        lda zp_err
        bne @done
        lda #F_MACRO
        jsr push_frame
        bcs @done
        ; save the caller's iterator and scope
        ldy #FR_IT_PTR
        lda zp_it_ptr
        sta (zp_src),y
        iny
        lda zp_it_ptr+1
        sta (zp_src),y
        iny
        lda zp_it_line
        sta (zp_src),y
        iny
        lda zp_it_line+1
        sta (zp_src),y
        ldy #FR_SCOPE
        lda zp_scope
        sta (zp_src),y
        iny
        lda zp_scope+1
        sta (zp_src),y
        ldy #FR_LEVEL
        lda zp_tmp+2
        sta (zp_src),y
        ; a fresh @ scope for the expansion
        inc expansions
        bne @e
        inc expansions+1
@e:
        lda expansions
        sta zp_scope
        lda expansions+1
        ora #$80
        sta zp_scope+1
        ; the iterator on the body
        lda zp_num
        sta zp_it_line
        lda zp_num+1
        sta zp_it_line+1
        jsr iter_start
@done:
        rts
@too_deep:
        lda #ERR_NESTING
        sta zp_err
        rts

; A = the number of macro frames open.
macro_level:
        lda #0
        sta zp_tmp+3
        ldx frame_depth
        beq @done
@frame:
        txa
        sec
        sbc #1
        jsr frame_address
        ldy #FR_KIND
        lda (zp_src),y
        cmp #F_MACRO
        bne @next
        inc zp_tmp+3
@next:
        dex
        bne @frame
@done:
        lda zp_tmp+3
        rts

; The arguments at zp_pos, separated by commas, into args[zp_tmp+2].
; More arguments than fit: the last one takes the rest, as on the PC.
read_args:
        lda zp_tmp+2
        jsr args_address        ; zp_dst -> args[level]
        ldx #0                  ; the argument number
@arg:
        jsr skip_spaces
        ldy #0
        sty zp_tmp+3            ; its length
@char:
        jsr peek_char
        beq @end_arg
        cmp #';'
        beq @end_arg
        cmp #','
        bne @keep
        cpx #MAX_PARAMS-1
        bcc @end_arg            ; the last argument keeps its commas
@keep:
        ldy zp_tmp+3
        cpy #ARG_SIZE-1
        bcs @over
        iny
        sta (zp_dst),y
        sty zp_tmp+3
@over:
        jsr next_char
        jmp @char
@end_arg:
        ; trailing blanks off
        ldy zp_tmp+3
@trim:
        beq @store
        lda (zp_dst),y
        cmp #' '
        bne @store
        dey
        jmp @trim
@store:
        tya
        ldy #0
        sta (zp_dst),y
        ; next argument slot
        lda zp_dst
        clc
        adc #ARG_SIZE
        sta zp_dst
        bcc @s
        inc zp_dst+1
@s:
        inx
        cpx #MAX_PARAMS
        bcs @done
        jsr peek_char
        cmp #','
        bne @empty_rest
        jsr next_char
        jmp @arg
@empty_rest:
        ; the slots left are empty
        lda #0
        ldy #0
        sta (zp_dst),y
        lda zp_dst
        clc
        adc #ARG_SIZE
        sta zp_dst
        bcc @s2
        inc zp_dst+1
@s2:
        inx
        cpx #MAX_PARAMS
        bcc @empty_rest
@done:
        rts

; A = level -> zp_dst = args + level * 96.
args_address:
        tax
        lda #<args
        sta zp_dst
        lda #>args
        sta zp_dst+1
        cpx #0
        beq @done
@add:
        lda zp_dst
        clc
        adc #ARG_SIZE*MAX_PARAMS
        sta zp_dst
        bcc @c
        inc zp_dst+1
@c:
        dex
        bne @add
@done:
        rts

; A = level -> zp_dst = params + level * 64.
params_address:
        tax
        lda #<params
        sta zp_dst
        lda #>params
        sta zp_dst+1
        cpx #0
        beq @done
@add:
        lda zp_dst
        clc
        adc #PARAM_SIZE*MAX_PARAMS
        sta zp_dst
        bcc @c
        inc zp_dst+1
@c:
        dex
        bne @add
@done:
        rts

; The parameter names of the macro whose body starts on line zp_num, read
; from the .macro line before it (document line zp_num - 1) into
; params[zp_tmp+2]. asm_line and the iterator are borrowed and restored.
read_params:
        ; save the iterator and the current line
        lda zp_it_ptr
        pha
        lda zp_it_ptr+1
        pha
        lda zp_it_line
        pha
        lda zp_it_line+1
        pha
        ldx #0
@save:
        lda asm_line,x
        sta line_save,x
        inx
        cpx #81
        bne @save
        lda zp_pos
        pha
        ; the .macro line
        lda zp_num
        sec
        sbc #1
        sta zp_it_line
        lda zp_num+1
        sbc #0
        sta zp_it_line+1
        jsr iter_start
        jsr iter_next
        jsr copy_line
        ; past ".macro name"
        lda #1
        sta zp_pos
        jsr skip_spaces
        jsr next_char           ; the dot
        jsr read_name           ; MACRO
        jsr skip_spaces
        jsr read_name           ; the macro's name
        ; the parameters
        lda zp_tmp+2
        jsr params_address
        ldx #0
@param:
        jsr skip_spaces
        jsr peek_char
        jsr is_name_char
        bcc @no_more
        stx zp_tmp+3            ; (read_name uses X)
        jsr read_name
        ldx zp_tmp+3
        ldy #0
@copy:
        lda name_tmp,y
        sta (zp_dst),y
        iny
        cpy #PARAM_SIZE
        bne @copy
        lda zp_dst
        clc
        adc #PARAM_SIZE
        sta zp_dst
        bcc @c
        inc zp_dst+1
@c:
        inx
        cpx #MAX_PARAMS
        bcs @restore
        jsr skip_spaces
        jsr peek_char
        cmp #','
        bne @no_more
        jsr next_char
        jmp @param
@no_more:
        ; the slots left are empty
        cpx #MAX_PARAMS
        bcs @restore
        lda #0
        ldy #0
        sta (zp_dst),y
        lda zp_dst
        clc
        adc #PARAM_SIZE
        sta zp_dst
        bcc @c2
        inc zp_dst+1
@c2:
        inx
        jmp @no_more
@restore:
        pla
        sta zp_pos
        ldx #0
@back:
        lda line_save,x
        sta asm_line,x
        inx
        cpx #81
        bne @back
        pla
        sta zp_it_line+1
        pla
        sta zp_it_line
        pla
        sta zp_it_ptr+1
        pla
        sta zp_it_ptr
        rts

; asm_line with every parameter name of the top macro level replaced by
; its argument, as whole words. The line grows into line_save first.
substitute_params:
        ldy #FR_LEVEL
        lda (zp_src),y
        sta zp_tmp+2            ; the level
        lda #0
        sta line_save           ; the output length
        lda #1
        sta zp_pos
@scan:
        ldy zp_pos
        cpy asm_line
        beq @copy_char
        bcc @far693_9
        jmp @done
@far693_9:
@copy_char:
        lda asm_line,y
        jsr is_name_char
        bcs @word
        jsr out_char
        inc zp_pos
        jmp @scan
@word:
        ; read the word into name_tmp (raw, folded) and look for it
        lda zp_pos
        sta zp_tmp+3            ; where the word starts
        lda #0
        sta name_tmp
@wchar:
        ldy zp_pos
        cpy asm_line
        beq @w1
        bcs @wend
@w1:
        lda asm_line,y
        jsr is_name_char
        bcc @wend
        jsr fold_upper
        ldx name_tmp
        cpx #15
        bcs @wskip
        inx
        sta name_tmp,x
        stx name_tmp
@wskip:
        inc zp_pos
        jmp @wchar
@wend:
        jsr param_index         ; carry set: X = the parameter's number
        bcc @not_param
        ; copy the argument
        stx zp_hash             ; (args_address uses X)
        lda zp_tmp+2
        jsr args_address
        ldx zp_hash
        beq @arg0
@argn:
        lda zp_dst
        clc
        adc #ARG_SIZE
        sta zp_dst
        bcc @a
        inc zp_dst+1
@a:
        dex
        bne @argn
@arg0:
        ldy #0
        lda (zp_dst),y
        sta zp_len
        beq @scan
        ldy #1
@acopy:
        lda (zp_dst),y
        sty zp_len+1
        jsr out_char
        ldy zp_len+1
        iny
        dec zp_len
        bne @acopy
        jmp @scan
@not_param:
        ; copy the word as it was
        ldy zp_tmp+3
@wcopy:
        cpy zp_pos
        bne @far764_8
        jmp @scan
@far764_8:
        lda asm_line,y
        sty zp_len+1
        jsr out_char
        ldy zp_len+1
        iny
        jmp @wcopy
@done:
        ; line_save -> asm_line
        ldx line_save
        stx asm_line
        beq @empty
        ldx #0
@back:
        inx
        lda line_save,x
        sta asm_line,x
        cpx line_save
        bne @back
@empty:
        rts

; A appended to line_save, up to 80 characters.
out_char:
        ldx line_save
        cpx #80
        bcs @full
        inx
        sta line_save,x
        stx line_save
@full:
        rts

; name_tmp among params[zp_tmp+2]: carry set, X = its index.
param_index:
        lda zp_tmp+2
        jsr params_address
        ldx #0
@param:
        ldy #0
        lda (zp_dst),y
        beq @next               ; an empty slot
        cmp name_tmp
        bne @next
        ldy #1
@cmp:
        lda (zp_dst),y
        cmp name_tmp,y
        bne @next
        iny
        cpy name_tmp
        bcc @cmp
        beq @cmp
        sec
        rts
@next:
        lda zp_dst
        clc
        adc #PARAM_SIZE
        sta zp_dst
        bcc @c
        inc zp_dst+1
@c:
        inx
        cpx #MAX_PARAMS
        bne @param
        clc
        rts

; .endmacro: the end of an expansion (or of a skipped definition, handled
; by the skipping).
dir_endmacro:
        lda frame_depth
        beq @stray
        jsr top_frame
        ldy #FR_KIND
        lda (zp_src),y
        cmp #F_MACRO
        bne @stray
        jsr pop_frame
        rts
@stray:
        lda #ERR_NESTING
        sta zp_err
        rts

; ---------------------------------------------------------------- .rep

; .rep n: the block up to .endrep assembled n times.
dir_rep:
        jsr expr_read
        bcs @err
        lda frame_depth
        beq @push
        jsr top_frame
        ldy #FR_KIND
        lda (zp_src),y
        cmp #F_ARENA
        beq @not_here
@push:
        lda zp_val
        ora zp_val+1
        beq @zero
        lda #F_REP
        jsr push_frame
        bcs @err
        ldy #FR_START
        lda zp_it_line          ; the iterator is on the next line already
        sta (zp_src),y
        iny
        lda zp_it_line+1
        sta (zp_src),y
        ldy #FR_COUNT
        lda zp_val
        sta (zp_src),y
        iny
        lda zp_val+1
        sta (zp_src),y
        jmp end_of_line
@zero:
        lda #1
        sta skip_depth
        lda #F_REP
        sta skip_kind
        jmp end_of_line
@not_here:
        lda #ERR_NESTING
        sta zp_err
@err:
        rts

; .endrep: one more iteration, or the end of the block.
dir_endrep:
        lda frame_depth
        beq @stray
        jsr top_frame
        ldy #FR_KIND
        lda (zp_src),y
        cmp #F_REP
        bne @stray
        ldy #FR_COUNT
        lda (zp_src),y
        sec
        sbc #1
        sta (zp_src),y
        iny
        lda (zp_src),y
        sbc #0
        sta (zp_src),y
        dey
        ora (zp_src),y
        beq @finished
        ; back to the block's first line
        ldy #FR_START
        lda (zp_src),y
        sta zp_it_line
        iny
        lda (zp_src),y
        sta zp_it_line+1
        jsr iter_start
        rts
@finished:
        jsr pop_frame
        rts
@stray:
        lda #ERR_NESTING
        sta zp_err
        rts

; ---------------------------------------------------------------- skipping

; Lines inside a macro definition, or a .rep 0, are skipped up to the
; matching end. Called on each line while skip_depth is not 0; the line
; is only looked at for its directive.
skip_line:
        lda #1
        sta zp_pos
        jsr skip_spaces
        jsr peek_char
        cmp #'.'
        bne @done
        jsr next_char
        jsr read_name
        jsr directive_lookup
        bcc @done
        ldx skip_kind
        cpx #F_MACRO
        beq @macro
        ; a rep: nested reps count
        cmp #D_REP
        beq @deeper
        cmp #D_ENDREP
        beq @shallower
        rts
@macro:
        cmp #D_MACRO
        beq @deeper
        cmp #D_ENDMACRO
        beq @shallower
        rts
@deeper:
        inc skip_depth
        rts
@shallower:
        dec skip_depth
@done:
        rts

; ---------------------------------------------------------------- conditionals

; .if expr
dir_if:
        jsr expr_read
        bcs @err
        lda zp_val
        ora zp_val+1
        beq @false
        lda #1
@false:
        jmp cond_push
@err:
        rts

; .ifdef name / .ifndef name: whether the name is defined above this line.
dir_ifdef:
        jsr defined_here
        jmp cond_push

dir_ifndef:
        jsr defined_here
        eor #1
        jmp cond_push

; A = 1 when the name at zp_pos is defined on an earlier line.
defined_here:
        jsr skip_spaces
        jsr read_name
        jsr sym_find
        bcc @no
        ldy #0
        lda (zp_sym),y
        bpl @no
        ; defined: before now?
        ldy #18
        lda (zp_sym),y
        sta zp_tmp
        iny
        lda (zp_sym),y
        cmp zp_seq+1
        bcc @yes
        bne @no
        lda zp_tmp
        cmp zp_seq
        bcc @yes
@no:
        lda #0
        rts
@yes:
        lda #1
        rts

; A = the condition (0 or 1): a new level. Inside a false block the whole
; level is dead.
cond_push:
        ldx cond_depth
        cpx #MAX_COND
        bcs @too_deep
        ldy cond_off
        beq @live
        lda #0                  ; dead: nothing emits, nothing can be taken later
        sta cond_emit,x
        lda #1
        sta cond_taken,x
        inc cond_off
        jmp @pushed
@live:
        sta cond_emit,x
        sta cond_taken,x
        cmp #0
        bne @pushed
        inc cond_off
@pushed:
        inc cond_depth
        jmp end_of_line
@too_deep:
        lda #ERR_NESTING
        sta zp_err
        rts

; .else: the other branch, when none was taken yet.
dir_else:
        ldx cond_depth
        beq @stray
        dex
        lda cond_emit,x
        beq @was_off
        ; was emitting: now off
        lda #0
        sta cond_emit,x
        inc cond_off
        jmp end_of_line
@was_off:
        lda cond_taken,x
        bne @stays_off          ; dead level, or a branch was taken
        lda #1
        sta cond_emit,x
        sta cond_taken,x
        dec cond_off
@stays_off:
        jmp end_of_line
@stray:
        lda #ERR_NESTING
        sta zp_err
        rts

dir_endif:
        ldx cond_depth
        beq @stray
        dex
        stx cond_depth
        lda cond_emit,x
        bne @done
        dec cond_off
@done:
        jmp end_of_line
@stray:
        lda #ERR_NESTING
        sta zp_err
        rts

; Inside a false block: only the conditional directives are read.
cond_line:
        lda #1
        sta zp_pos
        jsr skip_spaces
        jsr peek_char
        cmp #'.'
        bne @done
        jsr next_char
        jsr read_name
        jsr directive_lookup
        bcc @done
        cmp #D_IF
        beq @if
        cmp #D_IFDEF
        beq @if
        cmp #D_IFNDEF
        beq @if
        cmp #D_ELSE
        beq @else
        cmp #D_ENDIF
        beq @endif
@done:
        rts
@if:
        lda #0
        jmp cond_push           ; a dead level
@else:
        jmp dir_else
@endif:
        jmp dir_endif

; .error "message": stops with the user's text.
dir_error:
        lda #ERR_USER
        sta zp_err
        rts

; ---------------------------------------------------------------- anonymous labels

; - or + at column 0: one more anonymous label at the PC. A = the sign,
; Y = how many of it ("--" is another label than "-", as on the PC).
anon_define:
        sta zp_tmp+3            ; the sign
        lda zp_pass
        cmp #1
        bne @done               ; the table is pass 1's; pass 2 reads it
        ldx anon_count
        cpx #MAX_ANON
        bcs @full
        sty zp_tmp+2
        lda zp_tmp+3
        cmp #'+'
        bne @minus_kind
        tya
        ora #$80                ; the + labels are another set than the -
        sta zp_tmp+2
@minus_kind:
        txa
        asl
        asl
        adc anon_count          ; * 5
        tax
        lda zp_seq
        sta anon_table,x
        lda zp_seq+1
        sta anon_table+1,x
        lda zp_pc
        sta anon_table+2,x
        lda zp_pc+1
        sta anon_table+3,x
        lda zp_tmp+2
        sta anon_table+4,x
        inc anon_count
@done:
        rts
@full:
        lda #ERR_MEMORY
        sta zp_err
        rts

; A reference: Y = the run length (1 for -, 2 for --...), X = 1 for +
; (the next such label), 0 for - (the previous one). zp_val = its
; address; a forward one not seen yet (pass 1) is a forward reference.
anon_reference:
        sty zp_tmp+2            ; the run length wanted
        cpx #0
        beq @backward
        tya
        ora #$80                ; a + label
        sta zp_tmp+2
        jmp @forward
@backward:
        ; backwards: the last definition of that run with seq <= now
        ldx anon_count
@back:
        cpx #0
        beq @none
        dex
        jsr anon_entry          ; Y = entry offset
        lda anon_table+4,y
        cmp zp_tmp+2
        bne @back
        lda anon_table+1,y
        cmp zp_seq+1
        bcc @found
        bne @back               ; defined later: skip
        lda anon_table,y
        cmp zp_seq
        bcc @found
        beq @found
        bne @back
@forward:
        ldx #0
@fwd:
        cpx anon_count
        bcs @not_yet
        jsr anon_entry
        lda anon_table+4,y
        cmp zp_tmp+2
        bne @fwd_next
        lda anon_table+1,y
        cmp zp_seq+1
        bcc @fwd_next
        bne @found
        lda anon_table,y
        cmp zp_seq
        bcc @fwd_next
        beq @fwd_next
        bne @found
@fwd_next:
        inx
        jmp @fwd
@found:
        lda anon_table+2,y
        sta zp_val
        lda anon_table+3,y
        sta zp_val+1
        ; forward references are those defined after now
        lda anon_table+1,y
        cmp zp_seq+1
        bcc @done
        bne @is_fwd
        lda anon_table,y
        cmp zp_seq
        bcc @done
        beq @done
@is_fwd:
        lda #1
        sta zp_fwd
@done:
        rts
@not_yet:
        ; pass 1: unknown yet; pass 2: there is none
        lda #1
        sta zp_fwd
        lda #0
        sta zp_val
        sta zp_val+1
        lda zp_pass
        cmp #2
        bne @done
@none:
        lda #ERR_UNDEFINED
        sta zp_err
        rts

; X = an entry index -> Y = its offset in the table (5 bytes each).
anon_entry:
        txa
        asl
        asl
        stx zp_tmp+3
        adc zp_tmp+3
        tay
        rts

; ---------------------------------------------------------------- includes

; .include "name": the file's lines, from the arena (loaded in pass 1).
dir_include:
        ; the document's file name is kept: the include borrows file_name
        ldx #16
@keep:
        lda file_name,x
        sta tail_buf,x
        dex
        bpl @keep
        jsr read_filename
        bcs @restore
        jsr include_find
        bcs @found
        lda zp_pass
        cmp #1
        bne @missing
        jsr include_load
        lda zp_err
        bne @restore
        jsr include_find        ; zp_dst -> the entry just made
@found:
        ldx #16
@back:
        lda tail_buf,x
        sta file_name,x
        dex
        bpl @back
        jmp @have
@restore:
        ldx #16
@back2:
        lda tail_buf,x
        sta file_name,x
        dex
        bpl @back2
        rts
@have:
        ; zp_dst -> the include entry: push an arena frame on it
        lda #F_ARENA
        jsr push_frame
        bcs @restore
        ldy #17
        lda (zp_dst),y
        pha
        iny
        lda (zp_dst),y
        pha
        iny
        lda (zp_dst),y
        pha
        iny
        lda (zp_dst),y
        ldy #FR_END+1
        sta (zp_src),y
        pla
        dey
        sta (zp_src),y
        pla
        ldy #FR_PTR+1
        sta (zp_src),y
        pla
        dey
        sta (zp_src),y
        ldy #FR_START
        lda zp_asm_line
        sta (zp_src),y
        iny
        lda zp_asm_line+1
        sta (zp_src),y
        rts
@missing:
        lda #ERR_FILE
        sta zp_err
        jmp @restore

; "name" at zp_pos -> file_name (zero ended). Carry set when malformed.
read_filename:
        jsr skip_spaces
        jsr peek_char
        cmp #'"'
        bne @bad
        jsr next_char
        ldx #0
@char:
        jsr peek_char
        beq @bad
        cmp #'"'
        beq @end
        cpx #16
        bcs @skip
        sta file_name,x
        inx
@skip:
        jsr next_char
        jmp @char
@end:
        jsr next_char
        lda #0
        sta file_name,x
        clc
        rts
@bad:
        lda #ERR_SYNTAX
        sta zp_err
        sec
        rts

; file_name among the includes: carry set, zp_dst -> the entry
; ([name 16][name len 1][start 2][end 2] = 21 bytes).
include_find:
        lda #<includes
        sta zp_dst
        lda #>includes
        sta zp_dst+1
        ldx include_count
        beq @none
@entry:
        ldy #0
@cmp:
        lda (zp_dst),y
        cmp file_name,y
        bne @next
        cmp #0
        beq @match
        iny
        cpy #16
        bne @cmp
@match:
        sec
        rts
@next:
        lda zp_dst
        clc
        adc #21
        sta zp_dst
        bcc @same
        inc zp_dst+1
@same:
        dex
        bne @entry
@none:
        clc
        rts

; Reads file_name as records into the arena (down from arena_low) and
; registers it. zp_dst -> the entry.
include_load:
        lda include_count
        cmp #8
        bcc @far1372_7
        jmp @too_many
@far1372_7:
        jsr name_with_suffix
        lda #LF_DATA
        ldx #DEVICE
        ldy #LF_DATA
        jsr SETLFS
        lda name_len
        ldx #<name_buf
        ldy #>name_buf
        jsr SETNAM
        jsr OPEN
        bcc @far1383_6
        jmp @fail
@far1383_6:
        ldx #LF_DATA
        jsr CHKIN
        bcc @far1386_5
        jmp @fail
@far1386_5:
        ; the records are written upwards from a start we do not know yet:
        ; read into the line buffer, push each line as a record at
        ; arena_cursor, which starts where the arena will end... Simpler:
        ; the file is read into line_buf one line at a time and appended
        ; below arena_low; the records of one file run downwards in file
        ; order, so the frame walks them with a decreasing cursor. To keep
        ; the frame simple (increasing cursor), the file's size is first
        ; measured, then it is read again into place.
        lda #0
        sta zp_num              ; the size in bytes, pass A
        sta zp_num+1
        sta line_save           ; current line length
@measure:
        jsr CHRIN
        sta zp_tmp+1
        jsr READST
        sta zp_tmp+2
        and #$BF
        beq @far1405_4
        jmp @fail
@far1405_4:
        lda zp_tmp+1
        jsr measure_char
        lda zp_tmp+2
        beq @measure
        ; a last line without CR
        lda line_save
        beq @measured
        jsr measure_eol
@measured:
        jsr CLRCHN
        lda #LF_DATA
        jsr CLOSE
        ; room? start = arena_low - size, must stay above the symbols
        lda arena_low
        sec
        sbc zp_num
        sta zp_tmp+2
        lda arena_low+1
        sbc zp_num+1
        sta zp_tmp+3
        bcs @far1426_3
        jmp @memory
@far1426_3:
        cmp zp_sym_top+1
        bcs @far1428_2
        jmp @memory
@far1428_2:
        bne @room
        lda zp_tmp+2
        cmp zp_sym_top
        bcs @far1432_1
        jmp @memory
@far1432_1:
@room:
        ; the entry
        lda include_count
        jsr include_address
        ldy #0
@name:
        lda file_name,y
        sta (zp_dst),y
        iny
        cpy #16
        bne @name
        ldy #17
        lda zp_tmp+2
        sta (zp_dst),y
        iny
        lda zp_tmp+3
        sta (zp_dst),y
        iny
        lda arena_low
        sta (zp_dst),y
        iny
        lda arena_low+1
        sta (zp_dst),y
        lda zp_tmp+2
        sta arena_low
        sta zp_tmp              ; the write cursor
        lda zp_tmp+3
        sta arena_low+1
        sta zp_tmp+1
        inc include_count
        ; read again, into place
        jsr name_with_suffix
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
        sta line_save
@read:
        jsr CHRIN
        sta zp_tmp+2
        jsr READST
        sta zp_tmp+3
        and #$BF
        bne @fail
        lda zp_tmp+2
        jsr place_char
        lda zp_tmp+3
        beq @read
        lda line_save
        beq @placed
        jsr place_eol
@placed:
        jsr CLRCHN
        lda #LF_DATA
        jsr CLOSE
        jsr drive_status
        rts
@too_many:
        lda #ERR_MACRO
        sta zp_err
        rts
@memory:
        lda #ERR_MEMORY
        sta zp_err
        rts
@fail:
        jsr CLRCHN
        lda #LF_DATA
        jsr CLOSE
        jsr drive_status
        lda #ERR_FILE
        sta zp_err
        rts

; A = include index -> zp_dst.
include_address:
        ldx #0
        stx zp_dst+1
        sta zp_dst
        asl
        asl
        clc
        adc zp_dst              ; * 5
        asl
        asl                     ; * 20
        clc
        adc zp_dst              ; * 21
        clc
        adc #<includes
        sta zp_dst
        lda #>includes
        adc #0
        sta zp_dst+1
        rts

; Measuring: a character of a line, up to 40, then CR -> len + 2 bytes.
measure_char:
        cmp #$0D
        beq measure_eol
        cmp #$0A
        beq measure_eol
        ldx line_save
        cpx #MAX_LINE
        bcs @done
        inc line_save
@done:
        rts
measure_eol:
        lda line_save
        clc
        adc #REC_OVERHEAD
        adc zp_num
        sta zp_num
        bcc @c
        inc zp_num+1
@c:
        lda #0
        sta line_save
        rts

; Placing: the line gathers in line_buf, then goes to the cursor zp_tmp.
place_char:
        cmp #$0D
        beq place_eol
        cmp #$0A
        beq place_eol
        ldx line_save
        cpx #MAX_LINE
        bcs @done
        inx
        sta line_save,x
        stx line_save
@done:
        rts
place_eol:
        ; line_save ([len][chars]) -> a record at the cursor zp_tmp
        ; (through zp_line_ptr: zp_dst holds the include's entry)
        lda zp_tmp
        sta zp_line_ptr
        lda zp_tmp+1
        sta zp_line_ptr+1
        ldy #0
        lda line_save
        sta (zp_line_ptr),y
        tax
        beq @tail
        ldy #1
@copy:
        lda line_save,y
        sta (zp_line_ptr),y
        iny
        dex
        bne @copy
        jmp @trail
@tail:
        ldy #1
@trail:
        lda line_save
        sta (zp_line_ptr),y
        clc
        adc #REC_OVERHEAD
        adc zp_tmp
        sta zp_tmp
        bcc @c
        inc zp_tmp+1
@c:
        lda #0
        sta line_save
        rts

; .incbin "name"[,skip[,length]]: the file's bytes at the PC.
dir_incbin:
        jsr read_filename
        bcs @err
        lda #0
        sta zp_num              ; skip
        sta zp_num+1
        lda #$FF
        sta incbin_len
        sta incbin_len+1        ; length: all
        jsr skip_spaces
        jsr peek_char
        cmp #','
        bne @open
        jsr next_char
        jsr expr_read
        bcs @err
        lda zp_val
        sta zp_num
        lda zp_val+1
        sta zp_num+1
        jsr skip_spaces
        jsr peek_char
        cmp #','
        bne @open
        jsr next_char
        jsr expr_read
        bcs @err
        lda zp_val
        sta incbin_len
        lda zp_val+1
        sta incbin_len+1
@open:
        ; a PRG first, then a SEQ
        jsr name_with_prg_r
        jsr incbin_read
        bcc @done
        jsr name_with_suffix
        jsr incbin_read
        bcc @done
        lda #ERR_FILE
        sta zp_err
@done:
        jmp end_of_line
@err:
        rts

; name_buf = file_name + ",p,r"
name_with_prg_r:
        jsr name_with_suffix
        ldy name_len
        dey
        dey
        lda #'P'
        sta name_buf,y
        rts

; The file in name_buf: zp_num bytes skipped, incbin_len emitted. Carry
; set when the file could not be opened.
incbin_read:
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
        ; the first byte tells whether the file exists: status 62 is
        ; "file not found", read from the command channel after
        jsr CHRIN
        sta zp_tmp+2
        jsr READST
        and #$BF
        bne @fail_close
        jsr drive_status_code
        cmp #0
        bne @fail_close
        ldx #LF_DATA
        jsr CHKIN               ; the status read switched the input away
        lda zp_tmp+2
@byte:
        pha
        jsr READST
        sta zp_tmp+3
        pla
        ; skip?
        ldx zp_num
        bne @skip
        ldx zp_num+1
        bne @skip
        ; length?
        ldx incbin_len
        bne @take
        ldx incbin_len+1
        beq @end
@take:
        jsr emit_byte
        lda incbin_len
        bne @d
        dec incbin_len+1
@d:
        dec incbin_len
        jmp @next
@skip:
        lda zp_num
        bne @d2
        dec zp_num+1
@d2:
        dec zp_num
@next:
        lda zp_tmp+3
        bne @end
        lda zp_err
        bne @end
        jsr CHRIN
        jmp @byte
@end:
        jsr CLRCHN
        lda #LF_DATA
        jsr CLOSE
        clc
        rts
@fail_close:
@fail:
        jsr CLRCHN
        lda #LF_DATA
        jsr CLOSE
        sec
        rts

; The drive's status code (the first two digits), the message set too.
drive_status_code:
        jsr drive_status
        lda message
        sec
        sbc #'0'
        asl
        sta zp_tmp+3
        asl
        asl
        adc zp_tmp+3            ; * 10
        sta zp_tmp+3
        lda message+1
        sec
        sbc #'0'
        clc
        adc zp_tmp+3
        rts

; ---------------------------------------------------------------- storage

