; inc.s - included by macros.s
helper: lda included
        rts
included: .byte $42
        lda helper
