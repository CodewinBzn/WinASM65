using System.Collections.Generic;
using WinASM65.Monitor.Abstractions;

namespace WinASM65.Systems
{
    /// <summary>
    /// The Commodore 64: a 6510 seeing 64 KB of RAM, with the BASIC and KERNAL ROMs
    /// and the I/O chips (VIC-II, SID, colour RAM, CIAs) banked over parts of it.
    /// A program is a PRG loaded into memory (at $0801 behind a BASIC line, by
    /// default) and run; the build image is the program without the PRG's two
    /// address bytes, so it has no header to skip.
    /// </summary>
    public sealed class C64System : SystemDefinition
    {
        public const string Id = "c64";

        // The VIC-II colours as Pepto measured them, the ones the designer's
        // c64.gfxsys.json uses: colour n is what a colour register holding n shows.
        private static readonly int[] Palette =
        {
            0x000000, 0xFFFFFF, 0x68372B, 0x70A4B2, 0x6F3D86, 0x588D43, 0x352879, 0xB8C76F,
            0x6F4F25, 0x433900, 0x9A6759, 0x444444, 0x6C6C6C, 0x9AD284, 0x6C5EB5, 0x959595,
        };

        private static readonly MemoryRegion[] Regions =
        {
            new MemoryRegion("RAM", 0x0000, 0xA000, true, false, 1),
            new MemoryRegion("BASIC ROM", 0xA000, 0x2000, true, true, 2),
            new MemoryRegion("RAM", 0xC000, 0x1000, true, false, 1),
            new MemoryRegion("I/O", 0xD000, 0x1000, true, true, 3),
            new MemoryRegion("KERNAL ROM", 0xE000, 0x2000, true, true, 2),
        };

        private static readonly MemoryView[] DefaultViews =
        {
            new MemoryView("Zero page and stack", CpuSpace, 0x0000, 0x0200, true),
            new MemoryView("Program", CpuSpace, 0x0801, 0x1000, true),
            new MemoryView("Screen RAM", CpuSpace, 0x0400, 0x03E8, true),
            new MemoryView("Colour RAM", CpuSpace, 0xD800, 0x03E8, true),
            new MemoryView("VIC-II", CpuSpace, 0xD000, 0x0040, true),
            new MemoryView("SID", CpuSpace, 0xD400, 0x0020, true),
            new MemoryView("CIA 1 and 2", CpuSpace, 0xDC00, 0x0200, true),
        };

        private static readonly TileLayout[] Tiles =
        {
            new TileLayout("characters", 8, 8, 256, 1, 1),
            new TileLayout("sprite", 24, 21, 256, 1, 1),
        };

        private static readonly NameTableLayout[] Tables =
        {
            new NameTableLayout("screen", 0x0400, 40, 25),
        };

        public override string SystemId { get { return Id; } }
        public override string DisplayName { get { return "Commodore 64"; } }
        public override CpuDescription Cpu { get { return new CpuDescription("6502", "6510", 985248); } }
        public override IReadOnlyList<MemoryRegion> AddressSpace { get { return Regions; } }
        public override IReadOnlyList<TileLayout> TileLayouts { get { return Tiles; } }
        public override IReadOnlyList<NameTableLayout> NameTables { get { return Tables; } }
        public override BootKind Boot { get { return BootKind.LoadAndRun; } }
        public override IReadOnlyList<MemoryView> Views { get { return DefaultViews; } }
        public override IReadOnlyList<int> MasterPalette { get { return Palette; } }
        public override int? ScratchAddress { get { return 0xC000; } }

        public override string ProgramMemoryName { get { return "program"; } }
    }
}
