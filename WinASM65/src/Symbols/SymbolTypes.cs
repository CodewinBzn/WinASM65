// CodewinBzn / Refactored to Pure OOP
// WinASM65 - Symbol and Scope Types

using System;
using System.Collections.Generic;
using WinASM65.Core;
using WinASM65.Cpu;

namespace WinASM65.Symbols
{
    public enum SymbolType
    {
        Byte = 0,
        Word = 1
    }

    public class UnresolvedSymbol
    {
        public List<string> DependingList { get; set; }
        public List<ushort> ExprList { get; set; }
        public string Expr { get; set; }
        public int NbrUndefinedSymb { get; set; }

        public UnresolvedSymbol()
        {
            DependingList = new List<string>();
            ExprList = new List<ushort>();
        }
    }

    public class UnresolvedExpr
    {
        public string Expr { get; set; }
        public int NbrUndefinedSymb { get; set; }
        public ushort Position { get; set; }

        /// <summary>
        /// Offset of the field inside the emitted buffer. Unlike <see cref="Position"/>,
        /// which is an address made relative to the current OriginAddress, this does not
        /// move when a later <c>.org</c> changes the origin.
        /// </summary>
        public int BufferOffset { get; set; }

        /// <summary>
        /// The address of the field itself, fixed when the instruction was emitted.
        /// A branch displacement counts from it, and from the origin in force then,
        /// not from whatever origin a later <c>.org</c> set.
        /// </summary>
        public ushort Address { get; set; }

        public SymbolType Type { get; set; }
        public AddressingMode AddrMode { get; set; }

        /// <summary>
        /// The line the expression was written on. A pending expression is evaluated
        /// long after its line has gone, so without this an error found then (a branch
        /// out of range, a division by zero) was reported at the end of the file.
        /// </summary>
        public SourceLocation Location { get; set; }

        public bool HasLocation
        {
            get { return !string.IsNullOrEmpty(Location.FilePath); }
        }

        public UnresolvedExpr()
        {
        }
    }

    public class LexicalScopeData
    {
        public Dictionary<string, long> SymbolTable { get; set; }
        public Dictionary<string, UnresolvedSymbol> UnsolvedSymbols { get; set; }
        public ushort MemArea { get; set; }

        public LexicalScopeData()
        {
            // Case-insensitive, as on any 6502 assembler: "lda PPU_CTRL" has to
            // find PPU_CTRL. This used to be left to the operand being upper-cased
            // on its way in, which worked for the common case and then lost the
            // spelling the source actually used, so a symbol the source defined in
            // lower case stopped matching and an imported one stopped matching the
            // export table. Comparing the names as written, here, fixes both
            // without touching what reaches the relocation records.
            SymbolTable = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            UnsolvedSymbols = new Dictionary<string, UnresolvedSymbol>(StringComparer.OrdinalIgnoreCase);
            MemArea = 0;
        }
    }
}
