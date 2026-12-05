# WinASM65 C64

An assembler with its own editor, running on the Commodore 64, for any
6502 or 65C02 machine: the C64 itself, the NES, the Apple II, the Atari,
the BBC. It reads a subset of WinASM65's syntax, so a source written for
it assembles to the same bytes on the C64 and with WinASM65 on the PC: the
PC is the oracle, and `tools\golden.ps1` checks the two agree.

A program for the C64 can be assembled in memory and run on the spot. A
program for another machine (or a big one) is written to the disk as a
PRG or as raw bytes, at any address and of any size the disk holds: a
whole NES cartridge, header and tiles included, is one `F2` away, to be
read back on the PC and run in an emulator.

It is written in WinASM65 syntax for the 6502, built on the PC, put on a
D64 with VICE's `c1541`, and run in VICE (`x64sc`) or on a real machine.

## Build and run

```
build.ps1      WinASM65 -> build\c64asm.prg, then build\c64asm.d64 with the
               PRG and every samples\*.s as a SEQ file (PETSCII)
run.ps1        VICE, autostarting the D64
```

Set `VICE_PATH` to your local `x64sc.exe` before running `build.ps1` or
`run.ps1`; `c1541.exe` is taken from the same folder. For VS Code debugging,
set the user setting `winasm65.emulatorPath` to that executable. Keep local
executable paths out of the tracked `config.json`. `WINASM65_EXE` can name the
assembler when it is not on the PATH.

## The editor

40 columns by 24 rows, one colour per cell:

| colour | what |
|---|---|
| light green | a label at column 0, `@local`, `-`, `+` |
| white | a mnemonic |
| yellow | a directive, `*=` |
| cyan | a number, `'c'` |
| orange | a string |
| grey | a comment |
| light blue | an operator |
| light grey | a name in an operand |

The status line shows the line, the column, `I` (insert) or `O` (overwrite),
`*` when the document changed, the file name, and the last message.

Keys: the cursor keys, HOME (start of the line; twice, or CLR: the top),
INS (insert or overwrite), DEL (joins the line to the previous one at
column 0), RETURN (splits the line), SHIFT+RETURN (opens a line below).
F1 assembles, F3 runs, F5 loads, F7 saves; F2 writes the PRG, F4 shows
the help, F6 finds, F8 goes back to BASIC.

The left arrow (`←`) then a letter:

| key | command |
|---|---|
| L | load a SEQ file (`$` loads the disk's directory) |
| S | save as a SEQ file (overwriting) |
| N | new document |
| J | go to a line |
| F, G | find, find again (from the next line, wrapping) |
| K | kill the line |
| B, E | mark the block's first and last line |
| C | copy the block after the cursor's line |
| D | delete the block |
| A | assemble |
| R | run the assembled program, when it fits the C64's free RAM (its `SYS` address when it has a BASIC line, else its first byte) |
| W | write the assembled program to the disk, as a PRG (load address first) or as raw bytes (BIN) |
| M | the free bytes |
| U | the other character set |
| ? | help |
| Q | back to BASIC |

Lines are 40 characters at most. A longer line in a file is cut on load and
the status line says which. Device 8 only.

## The assembler

Two passes. Pass 1 defines the labels and sizes the instructions; pass 2
emits. A symbol defined on a later line is a forward reference in both
passes and assembles absolute, which is what WinASM65's single pass does,
so the bytes are the same.

Accepted:

- `[label[:]] mnemonic|directive|macro [operand] [; comment]`
- `NAME = expr` (redefinable), `NAME .res n` (reserves RAM at the
  `.memarea` pointer, emits nothing), `*= expr`
- numbers `$hex`, `%binary`, decimal, `'c'`; strings in `.byte`; `*` is
  the PC; `(` `)`; the operators `+ - * / % & | ^ << >>` and the unary
  `< > - + ~`, with WinASM65's precedence
- the 56 instructions of the 6502, every addressing mode; `A` for the
  accumulator; zero page when the value is below $100 and known
- `.cpu 65c02`: the 65C02 additions too (`bra`, `phx`/`phy`/`plx`/`ply`,
  `stz`, `tsb`/`trb`, `inc a`/`dec a`, `bit #`, `bit zp,x`/`abs,x`,
  `(zp)` for the group-1 instructions, `jmp (abs,x)`); `.cpu 6502` goes
  back
- `@local` labels (local to the last global label; each macro or `.rep`
  expansion has its own), `-` and `+` anonymous labels, with `--` and
  `++` as other labels
- `.org`, `.byte`/`.db`, `.word`/`.dw`, `.dsb`/`.fill`, `.res`, `.memarea`,
  `.align`, `.pad`, `.include "file"`, `.incbin "file"[,skip[,length]]`,
  `.if`/`.ifdef`/`.ifndef`/`.else`/`.endif` (8 deep), `.rep n`/`.endrep`,
  `.macro name p1, p2`/`.endmacro` (4 parameters, whole-word replacement,
  the last parameter takes the extra arguments), `.error`, `.end`

Not accepted: `.elseif`, `.export`/`.import`, `{ }` scopes, comparisons
and `&&`/`||` in expressions, a macro defined in an included file, `.rep`
inside an included file. An unknown directive stops the assembly.

Strings and `'c'` assemble to ASCII, as on the PC: a letter typed
unshifted (shown lower case) is lower-case ASCII, shifted is upper case.

Assembling (F1) puts the bytes in memory when they fall in `$0801-$3FFF`,
the RAM the IDE leaves free; then F3 runs them. Bytes elsewhere (a NES
program at `$C000`, say) are counted but not kept, and F3 says so: F2
writes them instead, running the second pass again straight to the disk.
The IDE owns `$9000` upwards; the text sits in `$4000-$8FFF`, with the
symbol table and the included files in the gap of the text buffer.

An error stops the assembly, names itself on the status line with its
line, and puts the cursor there. `OK $0801-$0C3F` says what was written.

## Checks

```
tools\golden.ps1 modes.s    the sample assembled on the PC and in the IDE: same bytes
                            (a "; golden: bin -cpu 65c02" comment in the sample
                            chooses raw bytes and WinASM65's options)
tools\roundtrip.ps1 demo.s  the sample loaded and saved by the IDE: same text
tools\vice_probe.py "keys" 0002-0040   memory after typing keys, through VICE's monitor
```

`WinASM65.Tests\C64AssemblerTests.cs` builds the image, assembles the
samples on the PC, and runs the golden check for each one in VICE when it
is found (`WINASM65_VICE`, or the path in `config.json`).

## Files

```
src\main.asm     the boot ($0801), the key loop, the commands, the prompts, the buffers
src\editor.asm   the gap buffer of line records, the cursor, blocks, find
src\screen.asm   rows, the status line, the tables
src\lexer.asm    the colours of a line, the mnemonic names
src\disk.asm     SEQ load and save, the directory, the drive status
src\asm.asm      the two passes, instructions, directives, messages
src\expr.asm     expressions
src\symbols.asm  the symbol table
src\opcodes.asm  the instruction and directive tables
src\macros.asm   macros, .rep, conditionals, anonymous labels, includes
samples\         the golden corpus: demo.s, modes.s, macros.s (+ inc.s) for the
                 C64; nes_rom.s, a whole NES cartridge; apple2.s, 65C02;
                 nes.inc and c64.inc, the registers of each machine
tools\           petscii.ps1, golden.ps1, roundtrip.ps1, vice_probe.py
```
