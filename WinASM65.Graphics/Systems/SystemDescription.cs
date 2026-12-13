using System.Collections.Generic;

namespace WinASM65.Graphics.Systems
{
    /// <summary>
    /// A machine's video hardware as a description file (<c>*.gfxsys.json</c>)
    /// gives it: the data <see cref="DescribedGraphicsSystem"/> turns into an
    /// <see cref="IGraphicsSystem"/>. Adding a machine is writing one of these
    /// files; the schema is <c>schemas/gfxsys.schema.json</c>.
    /// </summary>
    public sealed class SystemDescription
    {
        /// <summary>The id asset files name in their <c>system</c> field, such as <c>nes</c>.</summary>
        public string Id { get; set; }

        /// <summary>Other ids that name the same machine, such as <c>famicom</c>.</summary>
        public List<string> Aliases { get; set; }

        public string DisplayName { get; set; }

        /// <summary>The colours the machine can show, as <c>#RRGGBB</c>.</summary>
        public List<string> MasterPalette { get; set; }

        /// <summary>Master palette indexes an importer must not pick (repeats of black, unsafe colours).</summary>
        public List<int> AvoidColors { get; set; }

        public TileDescription Tile { get; set; }
        public ColorDescription Colors { get; set; }
        public ScreenDescription Screen { get; set; }
        public SpriteDescription Sprites { get; set; }
    }

    public sealed class TileDescription
    {
        public int Width { get; set; } = 8;
        public int Height { get; set; } = 8;

        /// <summary>Tiles one tile table addresses.</summary>
        public int MaxTiles { get; set; } = 256;

        /// <summary>The ways a tile can be stored; the first one is the default.</summary>
        public List<TileMode> Modes { get; set; }
    }

    /// <summary>One way of storing a tile: its bits per pixel and their layout in memory.</summary>
    public sealed class TileMode
    {
        public string Name { get; set; }
        public int Bpp { get; set; } = 1;

        /// <summary>One of <see cref="TileCodec"/>'s layouts: packed, planar-sequential, planar-interleaved, planar-row, apple2-hires.</summary>
        public string Layout { get; set; } = TileCodec.Packed;

        /// <summary>Width of a pixel in screen pixels: 2 for the C64's multicolour.</summary>
        public int PixelAspect { get; set; } = 1;

        /// <summary>Width in screen pixels when not the tile's (a C64 sprite: 24); divided by pixelAspect for the pixels stored.</summary>
        public int? Width { get; set; }

        /// <summary>Height when not the tile's (a C64 sprite: 21).</summary>
        public int? Height { get; set; }

        /// <summary>Bytes from one tile to the next when more than its pixels take (a C64 sprite: 64 for 63).</summary>
        public int? Bytes { get; set; }

        /// <summary>
        /// Where each colour index of a pixel takes its colour, for machines
        /// without palettes: <c>transparent</c>, <c>cell</c> (the colour of the cell
        /// or of the sprite), or <c>register:N</c> (entry N of the palette file, a
        /// colour register). Absent: colour c of the cell's palette (NES).
        /// </summary>
        public List<string> ColorSources { get; set; }

        /// <summary>Bits of the cell colour that <c>cell</c> uses (7 in C64 multicolour).</summary>
        public int? CellMask { get; set; }

        /// <summary>
        /// A cell colour bit that switches this mode on per cell (8: the C64's
        /// multicolour bit of colour RAM); cells without it are drawn in
        /// <see cref="Otherwise"/>, reading the same bytes.
        /// </summary>
        public int? CellModeBit { get; set; }

        /// <summary>The mode of cells without <see cref="CellModeBit"/>.</summary>
        public string Otherwise { get; set; }
    }

    public sealed class ColorDescription
    {
        /// <summary><c>palettes</c> (NES), <c>cells</c> (C64: a colour per cell plus shared registers) or <c>artifact</c> (Apple II).</summary>
        public string Model { get; set; } = "palettes";

        public int ColorsPerPalette { get; set; } = 4;

        /// <summary>The palettes in memory order: background ones, then sprite ones.</summary>
        public List<PaletteGroup> Groups { get; set; }

        /// <summary>The byte palette memory holds where no colour is given.</summary>
        public int Fill { get; set; }

        /// <summary>Bits of a colour index palette memory keeps, as a mask.</summary>
        public int ColorMask { get; set; } = 0xFF;

        /// <summary>For <c>cells</c>: bits of the colour each cell takes (colour RAM).</summary>
        public int CellColorBits { get; set; }

        /// <summary>
        /// For <c>artifact</c> (the Apple II): per colour group (bit 1 of a pixel),
        /// the master colour of a lone lit pixel in an even then an odd screen column.
        /// Two lit pixels side by side show <see cref="ArtifactWhite"/>, unlit ones <see cref="ArtifactBlack"/>.
        /// </summary>
        public List<List<int>> ArtifactColors { get; set; }

        public int ArtifactWhite { get; set; }
        public int ArtifactBlack { get; set; }
    }

    /// <summary>Palettes of one kind, one after the other in palette memory.</summary>
    public sealed class PaletteGroup
    {
        public string Name { get; set; }

        /// <summary><c>background</c>, <c>sprite</c> or <c>shared</c> (a colour register both use).</summary>
        public string Kind { get; set; } = "background";

        public int Count { get; set; }

        /// <summary>Where the hardware holds them, as the program writes it (<c>$3F00</c>), for the docs and exports.</summary>
        public string Address { get; set; }
    }

    public sealed class ScreenDescription
    {
        /// <summary><c>tiles</c> (a tile index per cell) or <c>bitmap</c>.</summary>
        public string Model { get; set; } = "tiles";

        /// <summary>Width and height in tiles.</summary>
        public int Width { get; set; }
        public int Height { get; set; }

        /// <summary>Tiles across and down the area that shares one attribute.</summary>
        public List<int> AttributeBlock { get; set; }

        public AttributePacking AttributePacking { get; set; }

        /// <summary>Bytes of a screen image, padded with zeros; 0 for exactly the tiles then the attributes.</summary>
        public int Size { get; set; }

        /// <summary>
        /// For <c>bitmap</c>: where pixel row y starts in the screen image, as a
        /// mixed-radix sum. Each [radix, weight] takes the next digit of y: the
        /// Apple II's <c>[[8, 1024], [8, 128], [3, 40]]</c> is
        /// (y % 8) * $400 + ((y / 8) % 8) * $80 + (y / 64) * $28. Absent: rows one after the other.
        /// </summary>
        public List<List<int>> RowOffset { get; set; }
    }

    /// <summary>
    /// How attributes are packed: one byte covers <c>byteCovers</c> blocks, each
    /// <c>bitsPerBlock</c> bits, left to right then top to bottom from bit 0.
    /// </summary>
    public sealed class AttributePacking
    {
        public List<int> ByteCovers { get; set; }
        public int BitsPerBlock { get; set; } = 8;
    }

    public sealed class SpriteDescription
    {
        /// <summary><c>tiles</c> (sprites made of tiles), <c>bitmap</c> (hardware bitmaps) or <c>software</c>.</summary>
        public string Model { get; set; } = "tiles";

        public int Width { get; set; }
        public int Height { get; set; }
        public int Bytes { get; set; }
        public int PerScanline { get; set; }

        /// <summary>Where each field sits in a sprite's attribute byte.</summary>
        public SpriteAttributeBits AttributeBits { get; set; }
    }

    /// <summary>Bit positions; <c>palette</c> is [lowest bit, bit count]. A missing field is not encoded.</summary>
    public sealed class SpriteAttributeBits
    {
        public List<int> Palette { get; set; }
        public int? Behind { get; set; }
        public int? FlipH { get; set; }
        public int? FlipV { get; set; }
    }
}
