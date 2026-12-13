using System.Collections.Generic;
using System.Text.Json.Nodes;
using WinASM65.Graphics.Assets;
using WinASM65.Graphics.Import;
using WinASM65.Graphics.Systems;

namespace WinASM65.Graphics
{
    /// <summary>
    /// The JSON shapes the designer's front ends exchange (the CLI, the stdio
    /// server, editor and MCP tools), kept in the library so they are the same
    /// everywhere.
    /// </summary>
    public static class GraphicsJson
    {
        /// <summary>
        /// A graphics system: <c>{ id, displayName, tileWidth, tileHeight, bitsPerPixel,
        /// bytesPerTile, maxTiles, colorsPerPalette, backgroundPaletteCount,
        /// spritePaletteCount, screenWidthTiles, screenHeightTiles, attributeBlockWidth,
        /// attributeBlockHeight, spritesPerScanline, masterPalette: ["#RRGGBB", ...],
        /// selectableColors: [indexes] }</c>.
        /// </summary>
        public static JsonObject Describe(IGraphicsSystem system)
        {
            JsonArray master = new JsonArray();
            foreach (int rgb in system.MasterPalette)
                master.Add("#" + rgb.ToString("X6"));
            JsonArray selectable = new JsonArray();
            foreach (int index in system.SelectableColors)
                selectable.Add(index);
            return new JsonObject
            {
                ["id"] = system.Id,
                ["displayName"] = system.DisplayName,
                ["tileWidth"] = system.TileWidth,
                ["tileHeight"] = system.TileHeight,
                ["bitsPerPixel"] = system.BitsPerPixel,
                ["bytesPerTile"] = system.BytesPerTile,
                ["maxTiles"] = system.MaxTiles,
                ["colorsPerPalette"] = system.ColorsPerPalette,
                ["backgroundPaletteCount"] = system.BackgroundPaletteCount,
                ["spritePaletteCount"] = system.SpritePaletteCount,
                ["screenWidthTiles"] = system.ScreenWidthTiles,
                ["screenHeightTiles"] = system.ScreenHeightTiles,
                ["attributeBlockWidth"] = system.AttributeBlockWidth,
                ["attributeBlockHeight"] = system.AttributeBlockHeight,
                ["spritesPerScanline"] = system.SpritesPerScanline,
                ["masterPalette"] = master,
                ["selectableColors"] = selectable,
                ["colorModel"] = system.ColorModel,
                ["spriteModel"] = system.SpriteModel,
                ["pixelAspect"] = system.PixelAspect,
                ["attributeValueCount"] = system.AttributeValueCount,
                ["tileLayout"] = system is DescribedGraphicsSystem described ? described.Mode.Layout : TileCodec.PlanarSequential,
                ["paletteGroups"] = PaletteGroups(system),
                ["tileMode"] = system is DescribedGraphicsSystem current ? current.Mode.Name : null,
                ["tileModes"] = TileModes(system),
                ["screenModel"] = system.ScreenModel,
                ["artifact"] = Artifact(system),
            };
        }

        /// <summary><c>{ colors: [[even, odd] per group], white, black }</c> for the artifact colour model (Apple II); null otherwise.</summary>
        private static JsonObject Artifact(IGraphicsSystem system)
        {
            if (!(system is DescribedGraphicsSystem described) || described.ColorModel != "artifact")
                return null;
            ColorDescription colours = described.Description.Colors;
            JsonArray groups = new JsonArray();
            foreach (List<int> group in colours.ArtifactColors ?? new List<List<int>>())
                groups.Add(new JsonArray(group[0], group[1]));
            return new JsonObject { ["colors"] = groups, ["white"] = colours.ArtifactWhite, ["black"] = colours.ArtifactBlack };
        }

        /// <summary>
        /// <c>[{ name, bpp, layout, width, height, bytes, pixelAspect, colorSources?, cellMask?, cellModeBit?, otherwise? }]</c>:
        /// every mode of a described machine, width being the pixels stored; empty otherwise.
        /// </summary>
        private static JsonArray TileModes(IGraphicsSystem system)
        {
            JsonArray modes = new JsonArray();
            if (!(system is DescribedGraphicsSystem described))
                return modes;
            foreach (TileMode mode in described.Description.Tile.Modes)
            {
                JsonArray sources = null;
                if (mode.ColorSources != null)
                {
                    sources = new JsonArray();
                    foreach (string source in mode.ColorSources)
                        sources.Add(source);
                }
                modes.Add(new JsonObject
                {
                    ["name"] = mode.Name,
                    ["bpp"] = mode.Bpp,
                    ["layout"] = mode.Layout,
                    ["width"] = described.ModeWidth(mode),
                    ["height"] = described.ModeHeight(mode),
                    ["bytes"] = described.ModeBytes(mode),
                    ["pixelAspect"] = mode.PixelAspect,
                    ["colorSources"] = sources,
                    ["cellMask"] = mode.CellMask,
                    ["cellModeBit"] = mode.CellModeBit,
                    ["otherwise"] = mode.Otherwise,
                });
            }
            return modes;
        }

        /// <summary>
        /// <c>[{ name, kind, count, address }]</c>: the palettes in memory order, as
        /// the palette editor groups them; background then sprites when the system
        /// does not say.
        /// </summary>
        private static JsonArray PaletteGroups(IGraphicsSystem system)
        {
            JsonArray groups = new JsonArray();
            if (system is DescribedGraphicsSystem described)
            {
                foreach (PaletteGroup group in described.Description.Colors.Groups)
                {
                    groups.Add(new JsonObject
                    {
                        ["name"] = group.Name ?? group.Kind,
                        ["kind"] = group.Kind,
                        ["count"] = group.Count,
                        ["address"] = group.Address,
                    });
                }
                return groups;
            }
            groups.Add(new JsonObject { ["name"] = "Background", ["kind"] = "background", ["count"] = system.BackgroundPaletteCount });
            groups.Add(new JsonObject { ["name"] = "Sprites", ["kind"] = "sprite", ["count"] = system.SpritePaletteCount });
            return groups;
        }

        /// <summary>Every graphics system, as an array of <see cref="Describe"/>.</summary>
        public static JsonArray DescribeAll()
        {
            JsonArray all = new JsonArray();
            foreach (IGraphicsSystem system in GraphicsSystems.All)
                all.Add(Describe(system));
            return all;
        }

        /// <summary><c>{ severity: "error"|"warning", message, path, file }</c>.</summary>
        public static JsonObject Diagnostic(AssetDiagnostic diagnostic)
        {
            return new JsonObject
            {
                ["severity"] = diagnostic.IsError ? "error" : "warning",
                ["message"] = diagnostic.Message,
                ["path"] = diagnostic.Path,
                ["file"] = diagnostic.File,
            };
        }

        public static JsonArray Diagnostics(IEnumerable<AssetDiagnostic> diagnostics)
        {
            JsonArray array = new JsonArray();
            foreach (AssetDiagnostic diagnostic in diagnostics)
                array.Add(Diagnostic(diagnostic));
            return array;
        }

        public static JsonArray Paths(IEnumerable<string> paths)
        {
            JsonArray array = new JsonArray();
            foreach (string path in paths)
                array.Add(path);
            return array;
        }

        /// <summary><c>{ cells, newTiles, reusedTiles, tileCount, palettes, colors, warnings }</c>.</summary>
        public static JsonObject Statistics(ImportStatistics statistics)
        {
            return new JsonObject
            {
                ["cells"] = statistics.Cells,
                ["newTiles"] = statistics.NewTiles,
                ["reusedTiles"] = statistics.ReusedTiles,
                ["tileCount"] = statistics.TileCount,
                ["palettes"] = statistics.Palettes,
                ["colors"] = statistics.Colors,
                ["warnings"] = statistics.Warnings,
            };
        }
    }
}
