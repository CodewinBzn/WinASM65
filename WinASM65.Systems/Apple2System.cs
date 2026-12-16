using System.Collections.Generic;
using WinASM65.Monitor.Abstractions;

namespace WinASM65.Systems
{
    /// <summary>
    /// The Apple II: 48 KB of RAM holding the text and hi-res pages, the soft
    /// switches at $C000, slot ROMs, and the Monitor and BASIC ROM at $D000 (the
    /// language card's RAM behind it). A program is a binary file loaded at its
    /// address ($0800 by default) and run; the build image is the program
    /// without the file's address and length, so it has no header to skip.
    /// The 65C02 of the Apple IIe enhanced is <see cref="Enhanced"/>.
    /// </summary>
    public sealed class Apple2System : SystemDefinition
    {
        public const string Id = "apple2";
        public const string EnhancedId = "apple2e";

        private static readonly MemoryRegion[] Regions =
        {
            new MemoryRegion("RAM", 0x0000, 0xC000, true, false, 1),
            new MemoryRegion("I/O", 0xC000, 0x0100, true, false, 1),
            new MemoryRegion("Slot ROM", 0xC100, 0x0F00, false, false, 1),
            new MemoryRegion("ROM", 0xD000, 0x3000, true, true, 2),
        };

        private static readonly MemoryView[] DefaultViews =
        {
            new MemoryView("Zero page and stack", CpuSpace, 0x0000, 0x0200, true),
            new MemoryView("Program", CpuSpace, 0x0800, 0x1000, true),
            new MemoryView("Text page 1", CpuSpace, 0x0400, 0x0400, true),
            new MemoryView("Hi-res page 1", CpuSpace, 0x2000, 0x2000, true),
            new MemoryView("Hi-res page 2", CpuSpace, 0x4000, 0x2000, true),
            new MemoryView("Soft switches", CpuSpace, 0xC000, 0x0100, true),
        };

        private static readonly TileLayout[] Tiles =
        {
            new TileLayout("hi-res shape", 7, 8, 256, 1, 1),
        };

        private readonly bool _enhanced;

        public Apple2System()
            : this(false)
        {
        }

        private Apple2System(bool enhanced)
        {
            _enhanced = enhanced;
        }

        /// <summary>The Apple IIe enhanced: the same machine with a 65C02.</summary>
        public static Apple2System Enhanced { get { return new Apple2System(true); } }

        public override string SystemId { get { return _enhanced ? EnhancedId : Id; } }
        public override string DisplayName { get { return _enhanced ? "Apple IIe (enhanced)" : "Apple II"; } }
        public override CpuDescription Cpu { get { return new CpuDescription("6502", _enhanced ? "65C02" : "6502", 1023000); } }
        public override IReadOnlyList<MemoryRegion> AddressSpace { get { return Regions; } }
        public override IReadOnlyList<TileLayout> TileLayouts { get { return Tiles; } }
        public override BootKind Boot { get { return BootKind.LoadAndRun; } }
        public override IReadOnlyList<MemoryView> Views { get { return DefaultViews; } }
        public override int? ScratchAddress { get { return 0x0300; } }

        public override string ProgramMemoryName { get { return "program"; } }
    }
}
