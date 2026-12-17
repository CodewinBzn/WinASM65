using System;
using System.Collections.Generic;
using WinASM65.Graphics.Systems;

namespace WinASM65.Graphics.Assets
{
    /// <summary>
    /// A map of metatiles (<c>*.map.json</c>): blocks of 1x1, 2x2 (the default)
    /// or 4x4 tiles (<c>metatileSize</c>), laid on a grid of any size.
    ///
    /// <para>
    /// A 2x2 metatile is the size of an NES attribute block, so a map never asks
    /// for two palettes in one block, and a screen of it is 16x15 metatiles; a 4x4
    /// one is an attribute byte (a palette per quarter, 8x8 a screen); 1x1 is a
    /// tile per cell, its palettes checked against the attribute blocks. Width and
    /// height count metatiles; cells are metatile indexes, row-major.
    /// </para>
    /// <code>
    /// { "version": 1, "system": "nes", "chr": "tiles.chr", "palettes": "game.pal.json", "prefix": "",
    ///   "name": "level1",
    ///   "metatiles": [ { "name": "sky", "tiles": [0, 0, 0, 0], "palette": 0 } ],
    ///   "width": 32, "height": 15, "cells": [ width * height metatile indexes ] }
    /// </code>
    /// </summary>
    public sealed class MapAsset
    {
        public int Version { get; set; } = AssetJson.CurrentVersion;
        public string System { get; set; } = NesGraphics.SystemId;
        public string Chr { get; set; }
        public string Palettes { get; set; }
        public string Prefix { get; set; } = string.Empty;
        public string Name { get; set; }
        public List<Metatile> Metatiles { get; set; } = new List<Metatile>();

        /// <summary>Tiles across and down a metatile: 1, 2 or 4; absent means 2.</summary>
        public int? MetatileSize { get; set; }

        /// <summary>The metatile size in effect: 2 when the file does not say.</summary>
        public int Size { get { return MetatileSize ?? 2; } }

        /// <summary>The palette of the tile at (column, row) inside a metatile.</summary>
        public static int PaletteOf(Metatile metatile, int size, int column, int row)
        {
            if (metatile == null) return 0;
            if (size == 4 && metatile.Palettes != null && metatile.Palettes.Count == 4)
                return metatile.Palettes[(row / 2) * 2 + column / 2];
            return metatile.Palette;
        }

        /// <summary>Metatiles across.</summary>
        public int Width { get; set; }

        /// <summary>Metatiles down.</summary>
        public int Height { get; set; }

        public List<int> Cells { get; set; } = new List<int>();

        public static AssetLoadResult<MapAsset> Load(string path)
        {
            List<AssetDiagnostic> diagnostics = new List<AssetDiagnostic>();
            MapAsset asset = AssetJson.Read<MapAsset>(path, diagnostics);
            if (asset != null)
                diagnostics.AddRange(asset.Validate(path));
            return new AssetLoadResult<MapAsset>(asset, diagnostics);
        }

        /// <summary>Writes the file with one map row per line of cells.</summary>
        public void Save(string path)
        {
            int width = Width;
            AssetJson.Write(path, this, property => property == "cells" ? width : 0);
        }

        /// <summary>The metatile index of a cell, 0 outside the map.</summary>
        public int CellAt(int column, int row)
        {
            int index = row * Width + column;
            return Cells != null && column >= 0 && column < Width && index >= 0 && index < Cells.Count ? Cells[index] : 0;
        }

        public List<AssetDiagnostic> Validate(string path)
        {
            AssetValidator check = new AssetValidator(path);
            IGraphicsSystem system = check.Header(Version, System);
            int tileCount = check.TileCount(path, Chr, system);
            check.PaletteReference(path, Palettes);
            if (string.IsNullOrWhiteSpace(Name))
                check.Error("$.name", "the map has no name");

            int size = Size;
            if (size != 1 && size != 2 && size != 4)
            {
                check.Error("$.metatileSize", "a metatile is 1, 2 or 4 tiles across, not " + size);
                size = 2;
            }

            if (Metatiles == null)
            {
                check.Error("$.metatiles", "missing metatiles");
            }
            else
            {
                if (Metatiles.Count > 256)
                    check.Error("$.metatiles", Metatiles.Count + " metatiles: a cell is one byte, 256 at most");
                HashSet<string> names = new HashSet<string>();
                for (int m = 0; m < Metatiles.Count; m++)
                {
                    string at = "$.metatiles[" + m + "]";
                    Metatile metatile = Metatiles[m];
                    if (metatile == null)
                    {
                        check.Error(at, "missing metatile");
                        continue;
                    }
                    if (!string.IsNullOrWhiteSpace(metatile.Name))
                        check.Name(at + ".name", metatile.Name, names, "metatile");
                    if (system != null)
                        check.Range(at + ".palette", metatile.Palette, 0, system.AttributeValueCount - 1, system.ColorModel == "cells" ? "cell colour" : "background palette");
                    if (size == 4 && metatile.Palettes != null)
                    {
                        if (check.Length(at + ".palettes", metatile.Palettes, 4, "palettes (one per 2x2 quarter)") && system != null)
                            for (int q = 0; q < 4; q++)
                                check.Range(at + ".palettes[" + q + "]", metatile.Palettes[q], 0, system.AttributeValueCount - 1, "background palette");
                    }
                    if (!check.Length(at + ".tiles", metatile.Tiles, size * size, size == 2 ? "tiles (top left, top right, bottom left, bottom right)" : "tiles (" + size + "x" + size + ", row by row)"))
                        continue;
                    for (int t = 0; t < size * size; t++)
                        check.Tile(at + ".tiles[" + t + "]", metatile.Tiles[t], tileCount, system);
                }
            }

            if (Width <= 0 || Height <= 0)
            {
                check.Error(Width <= 0 ? "$.width" : "$.height", "a map is at least one metatile wide and high");
                return check.Diagnostics;
            }
            if (check.Length("$.cells", Cells, Width * Height, "cells"))
            {
                int count = Metatiles == null ? 0 : Metatiles.Count;
                for (int i = 0; i < Cells.Count; i++)
                    check.Range("$.cells[" + i + "]", Cells[i], 0, count - 1, "metatile");
                if (size == 1 && system != null && system.ColorModel != "cells" && Metatiles != null)
                    CheckAttributeClashes(check, system);
            }
            return check.Diagnostics;
        }

        /// <summary>
        /// 1x1 maps give each tile a palette, but the machine has one per
        /// attribute block: a block whose tiles disagree shows only one of them.
        /// </summary>
        private void CheckAttributeClashes(AssetValidator check, IGraphicsSystem system)
        {
            int bw = Math.Max(1, system.AttributeBlockWidth), bh = Math.Max(1, system.AttributeBlockHeight);
            int reported = 0;
            for (int by = 0; by < Height && reported < 10; by += bh)
                for (int bx = 0; bx < Width && reported < 10; bx += bw)
                {
                    HashSet<int> seen = new HashSet<int>();
                    for (int y = by; y < Math.Min(Height, by + bh); y++)
                        for (int x = bx; x < Math.Min(Width, bx + bw); x++)
                        {
                            int index = CellAt(x, y);
                            if (index >= 0 && index < Metatiles.Count && Metatiles[index] != null) seen.Add(Metatiles[index].Palette);
                        }
                    if (seen.Count > 1)
                    {
                        reported++;
                        check.Warning("$.cells", "the " + bw + "x" + bh + " block at x " + bx + ", y " + by + " mixes palettes " + string.Join(", ", seen) + ": the machine shows one palette per block");
                    }
                }
        }
    }

    /// <summary>Four tiles and the background palette they share.</summary>
    public sealed class Metatile
    {
        public string Name { get; set; }

        /// <summary>Top left, top right, bottom left, bottom right.</summary>
        public List<int> Tiles { get; set; } = new List<int>();

        public int Palette { get; set; }

        /// <summary>4x4 metatiles only: one background palette per 2x2 quarter (top left, top right, bottom left, bottom right).</summary>
        public List<int> Palettes { get; set; }
    }
}
