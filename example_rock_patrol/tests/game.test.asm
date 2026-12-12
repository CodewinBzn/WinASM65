; Routine tests for Rock Patrol, run on the built-in 6502 (no emulator):
;   VS Code: the Testing view, or WinASM65.Tooling --test tests/game.test.asm
; A build never sees this file: config.json does not list it.

        .include "../src/data.asm"
        .include "../src/game.asm"

; Time the tests for an NTSC NES: its clock and the cycles in one frame.
.testclock 1789773, 29780.5

; Every test starts from cleared memory.
.setup
        lda #0
        ldx #3
-       sta score,x
        dex
        bpl -
.endsetup

.test "add_point counts in decimal"
        jsr add_point
        .expect [score+3] == 1 && [score+2] == 0
.endtest

.test "add_point carries 9 into the tens"
        lda #9
        sta score+3
        jsr add_point
        .log "score={[score]}{[score+1]}{[score+2]}{[score+3]} after {cycles} cycles"
        .expect [score+3] == 0, "units back to 0"
        .expect [score+2] == 1, "one ten"
.endtest

.test "add_point keeps X"
        ldx #$42
        jsr add_point
        .expect X == $42
.endtest

.test "seven tens is the top speed"
        lda #7
        sta score+2
        jsr set_speed
        .expect [speed] == 7
.endtest

.test "clear_sprites empties OAM within its budget"
        jsr clear_sprites
        .expect [OAM] == $FF && [OAM+255] == $FF && [oam_at] == 0
        ; It fills the copy of OAM in RAM, not the PPU: no need to fit in the
        ; vertical blank (2273 cycles), but it runs every frame.
        .expect cycles < 2700, "more than 9 % of a frame"
.endtest

.bench "add_point, 50 points in a row", 50
        jsr add_point
.endbench
