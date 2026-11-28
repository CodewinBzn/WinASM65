; WinASM65 C64 - the zero page the IDE owns: $02-$8F, BASIC's own, which is
; never re-entered while the IDE runs. $90-$FF belongs to the KERNAL.

        .memarea $02

zp_src      .res 2     ; generic source pointer
zp_dst      .res 2     ; generic destination pointer
zp_tmp      .res 4     ; scratch, four bytes
zp_len      .res 2     ; a byte count for copies
