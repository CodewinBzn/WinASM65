using System;
using System.Collections.Generic;
using System.Globalization;
using WinASM65.Graphics.Assets;

namespace WinASM65.Graphics.Systems
{
    /// <summary>
    /// An <see cref="IGraphicsSystem"/> made from a <see cref="SystemDescription"/>:
    /// every machine whose tiles, palettes, screens and sprite attributes a
    /// description file can state, with no code of its own.
    /// </summary>
    public sealed class DescribedGraphicsSystem : IGraphicsSystem
    {
        private readonly SystemDescription _d;
        private readonly TileMode _mode;
        private readonly int[] _master;
        private readonly int[] _selectable;
        private readonly int _attributeWidth;
        private readonly int _attributeHeight;

        private readonly string _id;

        private DescribedGraphicsSystem(SystemDescription description, TileMode mode, string id)
        {
            _d = description;
            _mode = mode;
            _id = id;
            _master = new int[description.MasterPalette.Count];
            for (int i = 0; i < _master.Length; i++)
                _master[i] = ParseColour(description.MasterPalette[i]);
            HashSet<int> avoided = new HashSet<int>(description.AvoidColors ?? new List<int>());
            List<int> selectable = new List<int>();
            for (int i = 0; i < _master.Length; i++)
            {
                if (!avoided.Contains(i))
                    selectable.Add(i);
            }
            _selectable = selectable.ToArray();
            List<int> block = description.Screen.AttributeBlock;
            _attributeWidth = block != null && block.Count == 2 ? block[0] : 1;
            _attributeHeight = block != null && block.Count == 2 ? block[1] : 1;
        }

        /// <summary>
        /// The system a description gives, or null with error diagnostics when it
        /// is incomplete or names something the engine does not know.
        /// </summary>
        public static DescribedGraphicsSystem Create(SystemDescription d, string file, List<AssetDiagnostic> diagnostics)
        {
            int before = diagnostics.Count;
            void Error(string path, string message) { diagnostics.Add(AssetDiagnostic.Error(file, path, message)); }

            if (d == null) { Error("$", "no description"); return null; }
            if (string.IsNullOrWhiteSpace(d.Id)) Error("$.id", "missing id");
            if (d.MasterPalette == null || d.MasterPalette.Count == 0)
                Error("$.masterPalette", "missing master palette");
            else
            {
                for (int i = 0; i < d.MasterPalette.Count; i++)
                {
                    if (ParseColour(d.MasterPalette[i]) < 0)
                        Error("$.masterPalette[" + i + "]", "not a #RRGGBB colour: " + d.MasterPalette[i]);
                }
            }
            if (d.Tile == null || d.Tile.Modes == null || d.Tile.Modes.Count == 0)
                Error("$.tile.modes", "missing tile modes");
            else
            {
                if (d.Tile.Width < 1 || d.Tile.Height < 1) Error("$.tile", "tile width and height must be at least 1");
                for (int m = 0; m < d.Tile.Modes.Count; m++)
                {
                    TileMode mode = d.Tile.Modes[m];
                    string at = "$.tile.modes[" + m + "]";
                    if (mode == null) { Error(at, "missing mode"); continue; }
                    if (!TileCodec.IsKnown(mode.Layout)) Error(at + ".layout", "unknown layout " + mode.Layout);
                    if (mode.Bpp < 1 || mode.Bpp > 8) Error(at + ".bpp", "bits per pixel must be 1 to 8");
                    if (mode.Layout == TileCodec.Packed && 8 % mode.Bpp != 0) Error(at + ".bpp", "a packed layout needs 1, 2, 4 or 8 bits per pixel");
                    if (mode.Layout == TileCodec.Apple2Hires && mode.Bpp != 2) Error(at + ".bpp", "apple2-hires tiles are 2 bits per pixel (pixel, colour group)");
                    if (mode.ColorSources != null)
                    {
                        if (mode.ColorSources.Count != 1 << mode.Bpp)
                            Error(at + ".colorSources", "one source per colour index: " + (1 << mode.Bpp));
                        for (int s = 0; s < mode.ColorSources.Count; s++)
                        {
                            string source = mode.ColorSources[s] ?? "";
                            if (source != "transparent" && source != "cell"
                                && !(source.StartsWith("register:", StringComparison.Ordinal) && int.TryParse(source.Substring(9), out int r) && r >= 0)
                                && !(source.StartsWith("master:", StringComparison.Ordinal) && int.TryParse(source.Substring(7), out int fixedIndex) && fixedIndex >= 0))
                                Error(at + ".colorSources[" + s + "]", "not transparent, cell, register:N or master:N: " + source);
                        }
                    }
                    if (mode.Otherwise != null && !d.Tile.Modes.Exists(o => o != null && o.Name == mode.Otherwise))
                        Error(at + ".otherwise", "no mode named " + mode.Otherwise);
                }
            }
            if (d.Colors == null) Error("$.colors", "missing colors");
            else if (d.Colors.Groups == null || (d.Colors.Groups.Count == 0 && d.Colors.Model != "artifact" && d.Colors.Model != "fixed"))
                Error("$.colors.groups", "missing palette groups");
            if (d.Colors != null && d.Colors.Groups == null && (d.Colors.Model == "artifact" || d.Colors.Model == "fixed"))
                d.Colors.Groups = new List<PaletteGroup>();
            if (d.Screen != null && d.Screen.Model == "bitmap" && d.Screen.RowOffset != null
                && d.Screen.RowOffset.Exists(digit => digit == null || digit.Count != 2 || digit[0] < 1 || digit[1] < 0))
                Error("$.screen.rowOffset", "rowOffset is a list of [radix, weight], radix at least 1");
            if (d.Screen == null || d.Screen.Width < 1 || d.Screen.Height < 1) Error("$.screen", "missing screen width and height");
            else if (d.Screen.AttributeBlock != null && (d.Screen.AttributeBlock.Count != 2 || d.Screen.AttributeBlock[0] < 1 || d.Screen.AttributeBlock[1] < 1))
                Error("$.screen.attributeBlock", "attributeBlock is [width, height] in tiles");
            AttributePacking packing = d.Screen?.AttributePacking;
            if (packing != null)
            {
                int covered = packing.ByteCovers != null && packing.ByteCovers.Count == 2 ? packing.ByteCovers[0] * packing.ByteCovers[1] : 1;
                if (packing.BitsPerBlock < 1 || covered * packing.BitsPerBlock > 8)
                    Error("$.screen.attributePacking", "the blocks one byte covers must fit in 8 bits");
            }
            if (d.Sprites == null) d.Sprites = new SpriteDescription();
            return diagnostics.Count == before ? new DescribedGraphicsSystem(d, d.Tile.Modes[0], d.Id) : null;
        }

        /// <summary>0xRRGGBB of <c>#RRGGBB</c>, or -1.</summary>
        private static int ParseColour(string hex)
        {
            if (hex == null || hex.Length != 7 || hex[0] != '#')
                return -1;
            int value;
            return int.TryParse(hex.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value) ? value : -1;
        }

        public SystemDescription Description { get { return _d; } }

        /// <summary>
        /// The machine drawing in another of its tile modes, under the id
        /// <c>machine:mode</c> (<c>c64:multicolor</c>): an asset names it in its
        /// <c>system</c> field to be drawn that way.
        /// </summary>
        public DescribedGraphicsSystem WithMode(TileMode mode)
        {
            return new DescribedGraphicsSystem(_d, mode, mode == _d.Tile.Modes[0] ? _d.Id : _d.Id + ":" + mode.Name);
        }

        /// <summary>The machine in each of its named tile modes but the default one.</summary>
        public IEnumerable<DescribedGraphicsSystem> Variants()
        {
            for (int m = 1; m < _d.Tile.Modes.Count; m++)
            {
                if (!string.IsNullOrWhiteSpace(_d.Tile.Modes[m].Name))
                    yield return WithMode(_d.Tile.Modes[m]);
            }
        }

        public TileMode Mode { get { return _mode; } }
        public string Id { get { return _id; } }

        public string DisplayName
        {
            get
            {
                string name = _d.DisplayName ?? _d.Id;
                return _id == _d.Id ? name : name + " (" + _mode.Name + ")";
            }
        }

        /// <summary>Other ids of the machine; none for a mode variant.</summary>
        public IReadOnlyList<string> Aliases
        {
            get { return _id == _d.Id && _d.Aliases != null ? _d.Aliases : new List<string>(); }
        }

        public int TileWidth { get { return ModeWidth(_mode); } }
        public int TileHeight { get { return ModeHeight(_mode); } }
        public int BitsPerPixel { get { return _mode.Bpp; } }
        public int BytesPerTile { get { return ModeBytes(_mode); } }
        public int MaxTiles { get { return _d.Tile.MaxTiles; } }
        public int ColorsPerPalette { get { return _d.Colors.ColorsPerPalette; } }
        public int BackgroundPaletteCount { get { return CountOf("background") + CountOf("shared"); } }
        public int SpritePaletteCount { get { return CountOf("sprite"); } }
        public IReadOnlyList<int> MasterPalette { get { return _master; } }
        public IReadOnlyList<int> SelectableColors { get { return _selectable; } }
        public int ScreenWidthTiles { get { return _d.Screen.Width; } }
        public int ScreenHeightTiles { get { return _d.Screen.Height; } }
        public int AttributeBlockWidth { get { return _attributeWidth; } }
        public int AttributeBlockHeight { get { return _attributeHeight; } }
        public int SpritesPerScanline { get { return _d.Sprites.PerScanline; } }
        public string ColorModel { get { return _d.Colors.Model ?? "palettes"; } }
        public string SpriteModel { get { return _d.Sprites.Model ?? "tiles"; } }
        public int PixelAspect { get { return _mode.PixelAspect; } }
        public string ScreenModel { get { return _d.Screen.Model ?? "tiles"; } }

        /// <summary>Where pixel row y starts in a bitmap screen image (see <see cref="ScreenDescription.RowOffset"/>).</summary>
        public int RowOffset(int y)
        {
            List<List<int>> digits = _d.Screen.RowOffset;
            if (digits == null || digits.Count == 0)
                return y * _d.Screen.Width * (ModeBytes(_mode) / Math.Max(1, TileHeight));
            int offset = 0;
            foreach (List<int> digit in digits)
            {
                offset += (y % digit[0]) * digit[1];
                y /= digit[0];
            }
            return offset;
        }

        /// <summary>
        /// A bitmap screen: every cell's tile, row by row of pixels, each row of a tile
        /// its bytes (a tile stores its rows one after the other), at <see cref="RowOffset"/>.
        /// </summary>
        public byte[] EncodeBitmapScreen(IReadOnlyList<int> tiles, Func<int, byte[]> tileBytes)
        {
            if (ScreenModel != "bitmap")
                return null;
            int rowBytes = ModeBytes(_mode) / Math.Max(1, TileHeight);
            if (rowBytes == 0)
            {
                // Fewer bytes than rows (Apple II lo-res): a tile is stored whole,
                // and the row offsets count rows of cells.
                int cellBytes = ModeBytes(_mode);
                int cellSize = _d.Screen.Size > 0 ? _d.Screen.Size : RowOffset(ScreenHeightTiles - 1) + ScreenWidthTiles * cellBytes;
                byte[] cells = new byte[cellSize];
                for (int row = 0; row < ScreenHeightTiles; row++)
                {
                    for (int column = 0; column < ScreenWidthTiles; column++)
                    {
                        int index = row * ScreenWidthTiles + column;
                        byte[] data = tileBytes(tiles != null && index < tiles.Count ? tiles[index] : 0);
                        int at = RowOffset(row) + column * cellBytes;
                        for (int b = 0; b < cellBytes && at + b < cells.Length && b < data.Length; b++)
                            cells[at + b] = data[b];
                    }
                }
                return cells;
            }
            int size = _d.Screen.Size;
            int height = ScreenHeightTiles * TileHeight;
            if (size <= 0)
                size = RowOffset(height - 1) + ScreenWidthTiles * rowBytes;
            byte[] image = new byte[size];
            for (int row = 0; row < ScreenHeightTiles; row++)
            {
                for (int column = 0; column < ScreenWidthTiles; column++)
                {
                    int index = row * ScreenWidthTiles + column;
                    byte[] data = tileBytes(tiles != null && index < tiles.Count ? tiles[index] : 0);
                    for (int ty = 0; ty < TileHeight; ty++)
                    {
                        int at = RowOffset(row * TileHeight + ty) + column * rowBytes;
                        for (int b = 0; b < rowBytes && at + b < image.Length && ty * rowBytes + b < data.Length; b++)
                            image[at + b] = data[ty * rowBytes + b];
                    }
                }
            }
            return image;
        }

        public int AttributeValueCount
        {
            get { return ColorModel == "cells" && _d.Colors.CellColorBits > 0 ? 1 << _d.Colors.CellColorBits : Math.Max(1, BackgroundPaletteCount); }
        }

        private int CountOf(string kind)
        {
            int count = 0;
            foreach (PaletteGroup group in _d.Colors.Groups)
            {
                if (string.Equals(group.Kind, kind, StringComparison.OrdinalIgnoreCase))
                    count += group.Count;
            }
            return count;
        }

        /// <summary>The tile mode of that name, or null.</summary>
        public TileMode ModeNamed(string name)
        {
            foreach (TileMode mode in _d.Tile.Modes)
            {
                if (string.Equals(mode.Name, name, StringComparison.OrdinalIgnoreCase))
                    return mode;
            }
            return null;
        }

        public byte[] EncodeTile(byte[] pixels)
        {
            return EncodeTile(_mode, pixels);
        }

        public byte[] DecodeTile(byte[] data, int offset)
        {
            return DecodeTile(_mode, data, offset);
        }

        /// <summary>
        /// Pixels across a tile in a mode: wide pixels (pixelAspect 2) make fewer
        /// of them, as the C64's multicolour 4x8 in an 8x8 cell.
        /// </summary>
        public int ModeWidth(TileMode mode)
        {
            return (mode.Width ?? _d.Tile.Width) / Math.Max(1, mode.PixelAspect);
        }

        public int ModeHeight(TileMode mode)
        {
            return mode.Height ?? _d.Tile.Height;
        }

        /// <summary>Bytes from one tile to the next in a mode: its pixels, or more when the mode pads them.</summary>
        public int ModeBytes(TileMode mode)
        {
            int bytes = TileCodec.BytesPerTile(mode.Layout, ModeWidth(mode), ModeHeight(mode), mode.Bpp);
            return Math.Max(bytes, mode.Bytes ?? 0);
        }

        /// <summary>Width of a tile on screen, in screen pixels: its pixels times their width.</summary>
        public int CellWidth { get { return TileWidth * Math.Max(1, _mode.PixelAspect); } }

        public byte[] EncodeTile(TileMode mode, byte[] pixels)
        {
            byte[] data = TileCodec.Encode(mode.Layout, ModeWidth(mode), ModeHeight(mode), mode.Bpp, pixels);
            int stride = ModeBytes(mode);
            if (data.Length == stride)
                return data;
            byte[] padded = new byte[stride];
            Array.Copy(data, padded, data.Length);
            return padded;
        }

        public byte[] DecodeTile(TileMode mode, byte[] data, int offset)
        {
            return TileCodec.Decode(mode.Layout, ModeWidth(mode), ModeHeight(mode), mode.Bpp, data, offset);
        }

        /// <summary>
        /// The mode a cell is drawn in: this one, or its <c>otherwise</c> mode when
        /// the cell colour lacks the <c>cellModeBit</c> (a C64 hires cell on a
        /// multicolour screen).
        /// </summary>
        public TileMode ModeOfCell(int cell)
        {
            if (_mode.CellModeBit.HasValue && (cell & _mode.CellModeBit.Value) == 0 && _mode.Otherwise != null)
                return ModeNamed(_mode.Otherwise) ?? _mode;
            return _mode;
        }

        /// <summary>
        /// For a mode with colour sources: per colour index, the master colour index,
        /// or -1 for transparent. <paramref name="register"/> gives entry N of the
        /// palette file; <paramref name="cell"/> is the cell's (or sprite's) colour.
        /// </summary>
        public int[] SourceColours(TileMode mode, int cell, Func<int, int> register)
        {
            int count = 1 << mode.Bpp;
            int[] colours = new int[count];
            for (int c = 0; c < count; c++)
            {
                string source = mode.ColorSources != null && c < mode.ColorSources.Count ? mode.ColorSources[c] : "cell";
                if (source == "transparent")
                    colours[c] = -1;
                else if (source.StartsWith("master:", StringComparison.Ordinal)
                    && int.TryParse(source.Substring(7), NumberStyles.Integer, CultureInfo.InvariantCulture, out int fixedColour))
                    colours[c] = fixedColour;
                else if (source == "cell")
                    colours[c] = cell & (mode.CellMask ?? 0xFF);
                else if (source.StartsWith("register:", StringComparison.Ordinal)
                    && int.TryParse(source.Substring(9), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
                    colours[c] = register(n);
                else
                    colours[c] = 0;
            }
            return colours;
        }

        /// <summary>The groups in order, each palette its colours, missing ones <c>fill</c>.</summary>
        public byte[] EncodePalettes(IReadOnlyList<IReadOnlyList<int>> palettes)
        {
            int count = BackgroundPaletteCount + SpritePaletteCount;
            int per = ColorsPerPalette;
            byte[] ram = new byte[count * per];
            for (int i = 0; i < ram.Length; i++)
                ram[i] = (byte)_d.Colors.Fill;
            for (int p = 0; p < count && palettes != null && p < palettes.Count; p++)
            {
                IReadOnlyList<int> colours = palettes[p];
                for (int c = 0; c < per && colours != null && c < colours.Count; c++)
                    ram[p * per + c] = (byte)(colours[c] & _d.Colors.ColorMask);
            }
            return ram;
        }

        public int EncodeSpriteAttributes(int palette, bool flipH, bool flipV, bool behind)
        {
            SpriteAttributeBits bits = _d.Sprites.AttributeBits;
            if (bits == null)
                return 0;
            int value = 0;
            if (bits.Palette != null && bits.Palette.Count == 2)
                value |= (palette & ((1 << bits.Palette[1]) - 1)) << bits.Palette[0];
            if (behind && bits.Behind.HasValue) value |= 1 << bits.Behind.Value;
            if (flipH && bits.FlipH.HasValue) value |= 1 << bits.FlipH.Value;
            if (flipV && bits.FlipV.HasValue) value |= 1 << bits.FlipV.Value;
            return value;
        }

        /// <summary>
        /// The tile indexes, then the attribute bytes: one per <c>byteCovers</c>
        /// blocks, each block <c>bitsPerBlock</c> bits from bit 0, left to right
        /// then top to bottom; blocks off the screen are 0. Padded to <c>size</c>.
        /// </summary>
        public byte[] EncodeScreen(IReadOnlyList<int> tiles, IReadOnlyList<int> attributes)
        {
            int cells = ScreenWidthTiles * ScreenHeightTiles;
            int blocksWide = (ScreenWidthTiles + _attributeWidth - 1) / _attributeWidth;
            int blocksHigh = (ScreenHeightTiles + _attributeHeight - 1) / _attributeHeight;
            AttributePacking packing = _d.Screen.AttributePacking ?? new AttributePacking();
            int coversW = packing.ByteCovers != null && packing.ByteCovers.Count == 2 ? packing.ByteCovers[0] : 1;
            int coversH = packing.ByteCovers != null && packing.ByteCovers.Count == 2 ? packing.ByteCovers[1] : 1;
            int bytesWide = (blocksWide + coversW - 1) / coversW;
            int bytesHigh = (blocksHigh + coversH - 1) / coversH;
            int size = Math.Max(_d.Screen.Size, cells + bytesWide * bytesHigh);
            byte[] table = new byte[size];
            for (int i = 0; i < cells && tiles != null && i < tiles.Count; i++)
                table[i] = (byte)tiles[i];

            int mask = (1 << packing.BitsPerBlock) - 1;
            for (int ay = 0; ay < bytesHigh; ay++)
            {
                for (int ax = 0; ax < bytesWide; ax++)
                {
                    int value = 0;
                    for (int dy = 0; dy < coversH; dy++)
                    {
                        for (int dx = 0; dx < coversW; dx++)
                        {
                            int bx = ax * coversW + dx;
                            int by = ay * coversH + dy;
                            int index = by * blocksWide + bx;
                            if (attributes == null || bx >= blocksWide || by >= blocksHigh || index >= attributes.Count)
                                continue;
                            value |= (attributes[index] & mask) << ((dy * coversW + dx) * packing.BitsPerBlock);
                        }
                    }
                    table[cells + ay * bytesWide + ax] = (byte)value;
                }
            }
            return table;
        }
    }
}
