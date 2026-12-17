using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using WinASM65.Graphics.Assets;
using WinASM65.Graphics.Systems;

namespace WinASM65.Graphics.Export
{
    /// <summary>What an export wrote and what it found wrong.</summary>
    public sealed class ExportResult
    {
        public ExportResult()
        {
            Written = new List<string>();
            Diagnostics = new List<AssetDiagnostic>();
        }

        /// <summary>Full paths of the files written, in the order they were written.</summary>
        public List<string> Written { get; private set; }

        public List<AssetDiagnostic> Diagnostics { get; private set; }

        public bool HasErrors { get { return AssetDiagnostic.AnyErrors(Diagnostics); } }
    }

    /// <summary>
    /// Turns assets into what a program includes: <c>.asm</c> sources of tables and
    /// constants, and binary files for <c>.incbin</c>.
    ///
    /// <para>
    /// Every output is written next to its asset (<c>title.screen.json</c> gives
    /// <c>title.nam</c> and <c>title.screen.asm</c>) and depends on nothing but the
    /// asset: same asset, same bytes, so generated files can be committed and
    /// diffed. An asset with errors exports nothing; its diagnostics say why.
    /// </para>
    /// </summary>
    public static class AssetExporter
    {
        /// <summary>Exports one asset file. A tile set needs no export and writes nothing.</summary>
        public static ExportResult Export(string path)
        {
            ExportResult result = new ExportResult();
            string full = Path.GetFullPath(path);
            AssetDocument document = AssetDocument.Load(full);
            result.Diagnostics.AddRange(document.Diagnostics);
            if (document.Asset == null || document.HasErrors || document.Kind == AssetKind.Chr)
                return result;

            string basePath = AssetKinds.BasePath(full);
            string sourceName = Path.GetFileName(full);
            switch (document.Kind)
            {
                case AssetKind.Palette:
                    PaletteAsset palette = (PaletteAsset)document.Asset;
                    WriteBytes(result, basePath + ".pal.bin", PaletteBinary(palette));
                    WriteText(result, basePath + ".pal.asm", PaletteSource(palette, sourceName));
                    break;
                case AssetKind.Metasprite:
                    WriteText(result, basePath + ".msprite.asm", MetaspriteSource((MetaspriteAsset)document.Asset, sourceName));
                    break;
                case AssetKind.Screen:
                    ScreenAsset screen = (ScreenAsset)document.Asset;
                    byte[] data = ScreenBinary(screen, ChrNextTo(full, screen.Chr, screen.System));
                    string dataPath = basePath + (IsRle(screen) ? ".rle" : ScreenExtension(SystemOf(screen.System)));
                    WriteBytes(result, dataPath, data);
                    WriteText(result, basePath + ".screen.asm", ScreenSource(screen, sourceName, Path.GetFileName(dataPath), data.Length));
                    break;
                case AssetKind.Map:
                    WriteText(result, basePath + ".map.asm", MapSource((MapAsset)document.Asset, sourceName));
                    break;
                case AssetKind.Entities:
                    EntityAsset entities = (EntityAsset)document.Asset;
                    WriteText(result, basePath + ".entities.asm", EntityExporter.Source(entities, sourceName));
                    if (!string.IsNullOrWhiteSpace(entities.Export.PointerTable))
                        WritePointerTable(result, Path.GetDirectoryName(full), entities.Export.PointerTable);
                    break;
            }
            return result;
        }

        /// <summary>
        /// <c>table.ptr.asm</c> next to the entity files: the address of every list of
        /// the folder that names this pointer table, in their pointer index order.
        /// </summary>
        private static void WritePointerTable(ExportResult result, string folder, string table)
        {
            List<KeyValuePair<int, string>> entries = new List<KeyValuePair<int, string>>();
            List<string> names = new List<string>();
            foreach (string file in Directory.GetFiles(folder, "*" + AssetKinds.EntitiesExtension))
            {
                AssetLoadResult<EntityAsset> loaded = EntityAsset.Load(file);
                if (loaded.Asset == null || loaded.Asset.Export == null || loaded.Asset.Export.PointerTable != table)
                    continue;
                entries.Add(new KeyValuePair<int, string>(loaded.Asset.Export.PointerIndex, EntityExporter.TableName(loaded.Asset)));
                names.Add(Path.GetFileName(file));
            }
            entries.Sort((a, b) => a.Key != b.Key ? a.Key.CompareTo(b.Key) : string.CompareOrdinal(a.Value, b.Value));
            names.Sort(StringComparer.Ordinal);
            List<string> labels = entries.ConvertAll(e => e.Value);
            WriteText(result, Path.Combine(folder, table + ".ptr.asm"), EntityExporter.PointerSource(table, labels, string.Join(", ", names)));
        }

        /// <summary>
        /// Exports every asset under a folder, subfolders included, in ordinal order
        /// of their paths. One asset's errors do not stop the others.
        /// </summary>
        public static ExportResult ExportAll(string folder)
        {
            ExportResult result = new ExportResult();
            string root = Path.GetFullPath(folder);
            if (!Directory.Exists(root))
            {
                result.Diagnostics.Add(AssetDiagnostic.Error(root, "$", "folder not found"));
                return result;
            }
            List<string> files = new List<string>(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
            files.Sort(StringComparer.Ordinal);
            foreach (string file in files)
            {
                AssetKind kind = AssetKinds.Of(file);
                if (kind == AssetKind.Unknown || kind == AssetKind.Chr)
                    continue;
                ExportResult one = Export(file);
                result.Written.AddRange(one.Written);
                result.Diagnostics.AddRange(one.Diagnostics);
            }
            return result;
        }

        #region Palettes

        /// <summary>The palette memory image: 32 bytes on the NES, background palettes first.</summary>
        public static byte[] PaletteBinary(PaletteAsset palette)
        {
            return SystemOf(palette.System).EncodePalettes(palette.ColorLists());
        }

        /// <summary>
        /// <c>prefix + palettes:</c> and one <c>.byte</c> row per palette, then a
        /// constant per palette name with its index (<c>PAL_TEXT = 0</c>).
        /// </summary>
        public static string PaletteSource(PaletteAsset palette, string sourceName)
        {
            IGraphicsSystem system = SystemOf(palette.System);
            byte[] ram = system.EncodePalettes(palette.ColorLists());
            AsmWriter asm = new AsmWriter(sourceName);
            asm.Comment("The palette memory as the machine holds it: one row per palette, each value a colour number of the master palette.");
            if (system.Id == NesGraphics.SystemId)
                asm.Comment("  Copy the 32 bytes to $3F00. Colour 0 is the shared background colour (transparent in sprites). PAL_<NAME> = row number (sprites: subtract 4 for the attribute bits).");
            asm.Blank();
            asm.Label(AsmNames.Label(palette.Prefix, "palettes"));
            int per = system.ColorsPerPalette;
            for (int p = 0; p * per < ram.Length; p++)
            {
                List<int> row = new List<int>();
                for (int c = 0; c < per; c++)
                    row.Add(ram[p * per + c]);
                string kind = p < system.BackgroundPaletteCount ? "background " + p : "sprite " + (p - system.BackgroundPaletteCount);
                string name = p < palette.Palettes.Count ? palette.Palettes[p].Name : null;
                asm.HexBytes(row, string.IsNullOrEmpty(name) ? kind : kind + ": " + name);
            }
            asm.Blank();
            for (int p = 0; p < palette.Palettes.Count; p++)
                asm.Constant(AsmNames.Constant(palette.Prefix, "pal_" + AsmNames.Snake(palette.Palettes[p].Name)), p);

            // The cycles: per cycle, its first colour's offset in palette RAM, how
            // many colours turn, and the frames between two steps.
            if (palette.Cycles != null && palette.Cycles.Count > 0)
            {
                asm.Blank();
                asm.Comment("Colour cycles, one row each: offset of the first colour in palette memory, how many colours turn, frames between two steps.");
                asm.Label(AsmNames.Label(palette.Prefix, "palette_cycles"));
                foreach (PaletteCycle cycle in palette.Cycles)
                    asm.HexBytes(new[] { cycle.Palette * per + cycle.First, cycle.Last - cycle.First + 1, cycle.Frames }, cycle.Name);
                asm.Blank();
                for (int k = 0; k < palette.Cycles.Count; k++)
                    asm.Constant(AsmNames.Constant(palette.Prefix, "cycle_" + AsmNames.Snake(palette.Cycles[k].Name)), k);
                asm.Constant(AsmNames.Constant(palette.Prefix, "palette_cycle_count"), palette.Cycles.Count);
            }
            return asm.ToString();
        }

        #endregion

        #region Metasprites

        /// <summary>
        /// One table per metasprite, rows of <c>.byte dy, tile, attributes, dx</c>
        /// (offsets from the origin, as unsigned bytes) ended by <c>.byte $80</c>;
        /// address tables split in low and high bytes, an index constant per
        /// metasprite; per animation, rows of <c>.byte metasprite, duration</c>
        /// ended by <c>.byte $FF, loop</c>, and when its frames move, mirror or
        /// recolour the metasprite, rows of <c>.byte dx, dy, flags</c> at
        /// <c>name_anim_fx</c> (flags as OAM attributes: bit 7 flip V, bit 6 flip
        /// H, bit 4 set when bits 0-1 give the palette); per metasprite with a
        /// hitbox, <c>.byte x, y, width, height</c> at <c>name_hitbox</c>.
        /// </summary>
        /// <remarks>
        /// The row order is OAM's (Y, tile, attributes, X), so a drawing loop adds
        /// the position and copies four bytes. $80 can end the list because -128 is
        /// refused as a Y offset by validation.
        /// </remarks>
        public static string MetaspriteSource(MetaspriteAsset asset, string sourceName)
        {
            IGraphicsSystem system = SystemOf(asset.System);
            AsmWriter asm = new AsmWriter(sourceName);
            asm.Comment("Each metasprite is a list of hardware sprites, one row each: dy, tile, attributes, dx.");
            asm.Comment("  dy, dx: offset from the origin (signed: $F8 is -8); tile: tile number;");
            if (system.Id == NesGraphics.SystemId)
                asm.Comment("  attributes: bits 1-0 sprite palette, bit 5 behind the background, bit 6 flip H, bit 7 flip V.");
            asm.Comment("  $80 ends the list. metasprites_lo/_hi: the address of metasprite number MS_<NAME>.");
            if (asset.Animations != null && asset.Animations.Count > 0)
                asm.Comment("Animations (_anim): rows of metasprite number, duration in frames (1/60 s); $FF ends, then 1 = loop, 0 = stay.");
            List<string> labels = new List<string>();
            foreach (Metasprite sprite in asset.Metasprites)
            {
                string label = AsmNames.Label(asset.Prefix, sprite.Name);
                labels.Add(label);
                asm.Blank();
                asm.Label(label);
                foreach (MetaspriteTile tile in sprite.Tiles)
                {
                    int attributes = system.EncodeSpriteAttributes(tile.Palette, tile.FlipH, tile.FlipV, tile.Behind);
                    asm.HexBytes(new[] { tile.Y - sprite.OriginY, tile.Tile, attributes, tile.X - sprite.OriginX });
                }
                asm.HexBytes(new[] { 0x80 });
            }

            if (labels.Count > 0)
            {
                asm.Blank();
                asm.Label(AsmNames.Label(asset.Prefix, "metasprites_lo"));
                asm.Directive(".lobytes", labels);
                asm.Label(AsmNames.Label(asset.Prefix, "metasprites_hi"));
                asm.Directive(".hibytes", labels);
            }

            asm.Blank();
            for (int m = 0; m < asset.Metasprites.Count; m++)
                asm.Constant(AsmNames.Constant(asset.Prefix, "ms_" + AsmNames.Snake(asset.Metasprites[m].Name)), m);
            asm.Constant(AsmNames.Constant(asset.Prefix, "metasprite_count"), asset.Metasprites.Count);

            foreach (MetaspriteAnimation animation in asset.Animations ?? new List<MetaspriteAnimation>())
            {
                asm.Blank();
                asm.Label(AsmNames.Label(asset.Prefix, AsmNames.Snake(animation.Name) + "_anim"));
                foreach (AnimationFrame frame in animation.Frames)
                    asm.DecimalBytes(new[] { asset.IndexOf(frame.Metasprite), frame.Duration });
                asm.Directive(".byte", new[] { "$FF", animation.Loop ? "1" : "0" });
                if (animation.Frames.Exists(f => f != null && f.ChangesSprite))
                {
                    asm.Label(AsmNames.Label(asset.Prefix, AsmNames.Snake(animation.Name) + "_anim_fx"));
                    foreach (AnimationFrame frame in animation.Frames)
                    {
                        int flags = system.EncodeSpriteAttributes(frame.Palette ?? 0, frame.FlipH == true, frame.FlipV == true, false)
                            | (frame.Palette.HasValue ? 0x10 : 0);
                        asm.HexBytes(new[] { frame.Dx ?? 0, frame.Dy ?? 0, flags });
                    }
                }
            }

            foreach (Metasprite sprite in asset.Metasprites)
            {
                if (sprite.Hitbox == null)
                    continue;
                asm.Blank();
                asm.Comment("x, y from the origin (signed), width, height");
                asm.Label(AsmNames.Label(asset.Prefix, AsmNames.Snake(sprite.Name) + "_hitbox"));
                asm.HexBytes(new[] { sprite.Hitbox.X, sprite.Hitbox.Y, sprite.Hitbox.Width, sprite.Hitbox.Height });
            }
            return asm.ToString();
        }

        #endregion

        #region Screens

        /// <summary>A screen's file: .hgr for a hi-res page, .gr for a lo-res one (a byte holds more than a row), .nam for a name table.</summary>
        private static string ScreenExtension(IGraphicsSystem system)
        {
            if (system.ScreenModel != "bitmap")
                return ".nam";
            return system.BytesPerTile < system.TileHeight ? ".gr" : ".hgr";
        }

        /// <summary>The screen as the video chip reads it, run-length encoded when the asset asks for it.</summary>
        public static byte[] ScreenBinary(ScreenAsset screen, ChrFile chr = null)
        {
            IGraphicsSystem system = SystemOf(screen.System);
            // A bitmap screen (Apple II) is the picture itself: every cell's tile copied in.
            byte[] table = system.ScreenModel == "bitmap"
                ? system.EncodeBitmapScreen(screen.Tiles, tile => chr == null ? new byte[system.BytesPerTile] : chr.GetTileBytes(tile))
                : system.EncodeScreen(screen.Tiles, screen.Attributes);
            return IsRle(screen) ? Rle.Encode(table) : table;
        }

        /// <summary>
        /// Every tile of a set shifted right by 0 to (pixels per byte - 1) pixels, for
        /// a program that draws software sprites at any column without shifting
        /// (the Apple II). Per tile and shift: each row as the bytes of a row twice the
        /// tile's width, then the same rows as a mask, a bit set where the shape has no
        /// pixel (AND it with the screen, then OR the shape). The colour group of a row
        /// goes to both its bytes. Shift tables: <c>name_shapes</c>, <c>name_shape_size</c>.
        /// </summary>
        public static string PreshiftedShapes(ChrFile chr, string name, string sourceName)
        {
            IGraphicsSystem system = chr.GraphicsSystem;
            DescribedGraphicsSystem described = system as DescribedGraphicsSystem;
            string layout = described != null ? described.Mode.Layout : TileCodec.PlanarSequential;
            int width = system.TileWidth;
            int height = system.TileHeight;
            int bpp = system.BitsPerPixel;
            int shifts = layout == TileCodec.Apple2Hires ? 7 : 8;
            int rowBytes = TileCodec.BytesPerTile(layout, width * 2, 1, bpp);

            AsmWriter asm = new AsmWriter(sourceName);
            asm.Comment(chr.TileCount + " shapes of " + width + "x" + height + ", " + shifts + " shifts each; per shift "
                + height + " rows of " + rowBytes + " bytes, then the mask (bits set where the shape has no pixel).");
            asm.Blank();
            asm.Label(AsmNames.Label(string.Empty, name + "_shapes"));
            for (int t = 0; t < chr.TileCount; t++)
            {
                byte[] pixels = chr.GetTile(t);
                for (int s = 0; s < shifts; s++)
                {
                    List<int> data = new List<int>();
                    List<int> mask = new List<int>();
                    for (int y = 0; y < height; y++)
                    {
                        byte[] row = new byte[width * 2];
                        byte[] holes = new byte[width * 2];
                        int group = 0;
                        for (int x = 0; x < width; x++)
                            group |= pixels[y * width + x] & ~1;
                        for (int x = 0; x < width * 2; x++)
                        {
                            row[x] = (byte)(layout == TileCodec.Apple2Hires ? group : 0);
                            holes[x] = 1;
                        }
                        for (int x = 0; x < width; x++)
                        {
                            int value = pixels[y * width + x];
                            row[x + s] = (byte)(layout == TileCodec.Apple2Hires ? (value & 1) | group : value);
                            holes[x + s] = (byte)(value == 0 || (layout == TileCodec.Apple2Hires && (value & 1) == 0) ? 1 : 0);
                        }
                        foreach (byte b in TileCodec.Encode(layout, width * 2, 1, bpp, row))
                            data.Add(b);
                        foreach (byte b in TileCodec.Encode(layout, width * 2, 1, layout == TileCodec.Apple2Hires ? 2 : 1, holes))
                            mask.Add(layout == TileCodec.Apple2Hires ? b & 0x7F : b);
                    }
                    asm.HexBytes(data, "shape " + t + ", shift " + s);
                    asm.HexBytes(mask, "mask");
                }
            }
            asm.Blank();
            asm.Constant(AsmNames.Constant(string.Empty, name + "_shape_size"), height * rowBytes * 2);
            asm.Constant(AsmNames.Constant(string.Empty, name + "_shape_shifts"), shifts);
            asm.Constant(AsmNames.Constant(string.Empty, name + "_shape_count"), chr.TileCount);
            return asm.ToString();
        }

        /// <summary>The tile set an asset names, next to it; null when it names none or it is missing.</summary>
        private static ChrFile ChrNextTo(string assetPath, string chr, string systemId)
        {
            if (string.IsNullOrWhiteSpace(chr))
                return null;
            string path = Path.Combine(Path.GetDirectoryName(assetPath), chr);
            return File.Exists(path) ? ChrFile.Load(path, SystemOf(systemId)) : null;
        }

        /// <summary><c>prefix + name:</c> with the data file included, and its size as a constant.</summary>
        public static string ScreenSource(ScreenAsset screen, string sourceName, string dataFileName, int size)
        {
            AsmWriter asm = new AsmWriter(sourceName);
            IGraphicsSystem system = SystemOf(screen.System);
            if (system.Id == NesGraphics.SystemId)
                asm.Comment("The nametable as the PPU holds it: 960 tile numbers (32 a row, 30 rows), then 64 attribute bytes"
                    + " (8 a row; each covers 32x32 pixels, 2 bits a 16x16 block: 1-0 top left, 3-2 top right, 5-4 bottom left, 7-6 bottom right).");
            if (IsRle(screen))
                asm.Comment("Run-length encoded: pairs of count (1-255) and value, ended by a count of 0.");
            asm.Blank();
            asm.Label(AsmNames.Label(screen.Prefix, screen.Name));
            asm.Directive(".incbin", new[] { "\"" + dataFileName + "\"" });
            asm.Blank();
            asm.Constant(AsmNames.Constant(screen.Prefix, AsmNames.Snake(screen.Name) + "_size"), size);
            return asm.ToString();
        }

        private static bool IsRle(ScreenAsset screen)
        {
            return string.Equals(screen.Compression, ScreenAsset.CompressionRle, StringComparison.Ordinal);
        }

        #endregion

        #region Maps

        /// <summary>
        /// One table per corner of the metatiles and one of their palettes (a
        /// metatile's parts are at the same index in each), the cells one row per
        /// map row, and the map's dimensions.
        /// </summary>
        public static string MapSource(MapAsset map, string sourceName)
        {
            AsmWriter asm = new AsmWriter(sourceName);
            int size = map.Size;
            string tables = size == 2 ? "metatile_tl, _tr, _bl, _br (top left, top right, bottom left, bottom right)"
                : size == 1 ? "metatile_tile" : "metatile_t0 to _t15 (row by row)";
            asm.Comment("Blocks (metatiles) of " + size + "x" + size + " tiles. Block n is entry n of every table:");
            asm.Comment("  " + tables + ": its tile numbers" + (string.IsNullOrEmpty(map.Chr) ? "" : " in " + map.Chr) + ";");
            asm.Comment(size == 4
                ? "  metatile_pal: its attribute byte (2 bits a 2x2 quarter: 1-0 top left, 3-2 top right, 5-4 bottom left, 7-6 bottom right)."
                : "  metatile_pal: its background palette (0-3).");
            for (int m = 0; m < map.Metatiles.Count; m++)
            {
                Metatile metatile = map.Metatiles[m];
                string tiles = string.Join(" ", metatile.Tiles.Select(t => "$" + t.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));
                string palette = size == 4 && metatile.Palettes != null ? "palettes " + string.Join(" ", metatile.Palettes) : "palette " + metatile.Palette;
                asm.Comment("  block " + m + (string.IsNullOrWhiteSpace(metatile.Name) ? "" : " \"" + metatile.Name + "\"") + ": tiles " + tiles + ", " + palette);
            }
            asm.Comment("The map, " + AsmNames.Label(map.Prefix, AsmNames.Snake(map.Name) + "_map") + ": " + map.Width + " x " + map.Height + " blocks, one row of block numbers per map row;");
            asm.Comment("  the block at column x, row y is byte y * " + map.Width + " + x.");
            string[] corners = size == 2 ? new[] { "tl", "tr", "bl", "br" }
                : size == 1 ? new[] { "tile" }
                : Enumerable.Range(0, size * size).Select(i => "t" + i).ToArray();
            for (int corner = 0; corner < corners.Length; corner++)
            {
                List<int> column = new List<int>();
                foreach (Metatile metatile in map.Metatiles)
                    column.Add(corner < metatile.Tiles.Count ? metatile.Tiles[corner] : 0);
                asm.Blank();
                asm.Label(AsmNames.Label(map.Prefix, "metatile_" + corners[corner]));
                asm.DecimalByteRows(column, 16);
            }
            // 4x4: one palette per 2x2 quarter, packed as an NES attribute byte
            // (bits 1-0 top left, 3-2 top right, 5-4 bottom left, 7-6 bottom right).
            List<int> palettes = new List<int>();
            foreach (Metatile metatile in map.Metatiles)
            {
                if (size != 4)
                {
                    palettes.Add(metatile.Palette);
                    continue;
                }
                int packed = 0;
                for (int q = 0; q < 4; q++)
                    packed |= (MapAsset.PaletteOf(metatile, 4, (q % 2) * 2, (q / 2) * 2) & 3) << (q * 2);
                palettes.Add(packed);
            }
            asm.Blank();
            asm.Label(AsmNames.Label(map.Prefix, "metatile_pal"));
            asm.DecimalByteRows(palettes, 16);

            asm.Blank();
            asm.Label(AsmNames.Label(map.Prefix, AsmNames.Snake(map.Name) + "_map"));
            for (int row = 0; row < map.Height; row++)
            {
                List<int> cells = new List<int>();
                for (int column = 0; column < map.Width; column++)
                    cells.Add(map.CellAt(column, row));
                asm.DecimalBytes(cells);
            }

            asm.Blank();
            string name = AsmNames.Snake(map.Name);
            asm.Constant(AsmNames.Constant(map.Prefix, name + "_width"), map.Width);
            asm.Constant(AsmNames.Constant(map.Prefix, name + "_height"), map.Height);
            asm.Constant(AsmNames.Constant(map.Prefix, "metatile_count"), map.Metatiles.Count);
            if (map.MetatileSize.HasValue)
                asm.Constant(AsmNames.Constant(map.Prefix, "metatile_size"), size);
            return asm.ToString();
        }

        #endregion

        private static IGraphicsSystem SystemOf(string id)
        {
            IGraphicsSystem system = GraphicsSystems.For(id);
            if (system == null)
                throw new ArgumentException("unknown graphics system '" + id + "'", nameof(id));
            return system;
        }

        private static void WriteText(ExportResult result, string path, string text)
        {
            File.WriteAllText(path, text, new UTF8Encoding(false));
            result.Written.Add(path);
        }

        private static void WriteBytes(ExportResult result, string path, byte[] data)
        {
            File.WriteAllBytes(path, data);
            result.Written.Add(path);
        }
    }
}
