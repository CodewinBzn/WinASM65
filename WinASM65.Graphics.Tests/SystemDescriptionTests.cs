using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WinASM65.Graphics.Assets;
using WinASM65.Graphics.Export;
using WinASM65.Graphics.Imaging;
using WinASM65.Graphics.Import;
using WinASM65.Graphics.Rendering;
using WinASM65.Graphics.Systems;

namespace WinASM65.Graphics.Tests
{
    [TestClass]
    public class SystemDescriptionTests
    {
        private static readonly NesGraphics Reference = new NesGraphics();

        private static IGraphicsSystem Nes { get { return GraphicsSystems.For("nes"); } }

        [TestMethod]
        public void TheNesIsADescriptionFile()
        {
            Assert.IsInstanceOfType(Nes, typeof(DescribedGraphicsSystem));
            Assert.AreSame(Nes, GraphicsSystems.For("famicom"));
            List<AssetDiagnostic> builtin = new List<AssetDiagnostic>(GraphicsSystems.Diagnostics).FindAll(d => d.File.StartsWith("builtin:"));
            Assert.AreEqual(0, builtin.Count, TestKit.Describe(builtin));
        }

        [TestMethod]
        public void TheDescribedNesHasTheReferenceShape()
        {
            IGraphicsSystem nes = Nes;
            Assert.AreEqual(Reference.DisplayName, nes.DisplayName);
            Assert.AreEqual(Reference.TileWidth, nes.TileWidth);
            Assert.AreEqual(Reference.TileHeight, nes.TileHeight);
            Assert.AreEqual(Reference.BitsPerPixel, nes.BitsPerPixel);
            Assert.AreEqual(Reference.BytesPerTile, nes.BytesPerTile);
            Assert.AreEqual(Reference.MaxTiles, nes.MaxTiles);
            Assert.AreEqual(Reference.ColorsPerPalette, nes.ColorsPerPalette);
            Assert.AreEqual(Reference.BackgroundPaletteCount, nes.BackgroundPaletteCount);
            Assert.AreEqual(Reference.SpritePaletteCount, nes.SpritePaletteCount);
            Assert.AreEqual(Reference.ScreenWidthTiles, nes.ScreenWidthTiles);
            Assert.AreEqual(Reference.ScreenHeightTiles, nes.ScreenHeightTiles);
            Assert.AreEqual(Reference.AttributeBlockWidth, nes.AttributeBlockWidth);
            Assert.AreEqual(Reference.AttributeBlockHeight, nes.AttributeBlockHeight);
            Assert.AreEqual(Reference.SpritesPerScanline, nes.SpritesPerScanline);
            CollectionAssert.AreEqual(new List<int>(Reference.MasterPalette), new List<int>(nes.MasterPalette));
            CollectionAssert.AreEqual(new List<int>(Reference.SelectableColors), new List<int>(nes.SelectableColors));
        }

        [TestMethod]
        public void TheDescribedNesEncodesAsTheReference()
        {
            Random random = new Random(6502);
            for (int t = 0; t < 50; t++)
            {
                byte[] pixels = new byte[64];
                for (int i = 0; i < pixels.Length; i++)
                    pixels[i] = (byte)random.Next(4);
                byte[] data = Reference.EncodeTile(pixels);
                CollectionAssert.AreEqual(data, Nes.EncodeTile(pixels));
                CollectionAssert.AreEqual(pixels, Nes.DecodeTile(data, 0));
            }

            List<IReadOnlyList<int>> palettes = new List<IReadOnlyList<int>>();
            for (int p = 0; p < 7; p++)
                palettes.Add(new[] { random.Next(256), random.Next(64), random.Next(64) });
            CollectionAssert.AreEqual(Reference.EncodePalettes(palettes), Nes.EncodePalettes(palettes));

            for (int a = 0; a < 32; a++)
            {
                bool h = (a & 1) != 0, v = (a & 2) != 0, b = (a & 4) != 0;
                Assert.AreEqual(Reference.EncodeSpriteAttributes(a >> 3, h, v, b), Nes.EncodeSpriteAttributes(a >> 3, h, v, b));
            }

            List<int> tiles = new List<int>();
            for (int i = 0; i < 960; i++)
                tiles.Add(random.Next(256));
            List<int> attributes = new List<int>();
            for (int i = 0; i < 16 * 15; i++)
                attributes.Add(random.Next(4));
            CollectionAssert.AreEqual(Reference.EncodeScreen(tiles, attributes), Nes.EncodeScreen(tiles, attributes));
        }

        [TestMethod]
        public void EveryLayoutRoundTrips()
        {
            Random random = new Random(64);
            foreach (string layout in new[] { TileCodec.Packed, TileCodec.PlanarSequential, TileCodec.PlanarInterleaved, TileCodec.PlanarRow })
            {
                foreach (int bpp in new[] { 1, 2, 4 })
                {
                    byte[] pixels = new byte[64];
                    for (int i = 0; i < pixels.Length; i++)
                        pixels[i] = (byte)random.Next(1 << bpp);
                    byte[] data = TileCodec.Encode(layout, 8, 8, bpp, pixels);
                    Assert.AreEqual(8 * bpp, data.Length, layout + " " + bpp);
                    CollectionAssert.AreEqual(pixels, TileCodec.Decode(layout, 8, 8, bpp, data, 0), layout + " " + bpp);
                }
            }
        }

        [TestMethod]
        public void LayoutsPutBitsWhereTheHardwareReadsThem()
        {
            // Pixel 0 of row 0 has colour 3, the rest 0.
            byte[] pixels = new byte[64];
            pixels[0] = 3;
            // Game Boy: row 0 plane 0, row 0 plane 1.
            CollectionAssert.AreEqual(new byte[] { 0x80, 0x80 }, Slice(TileCodec.Encode(TileCodec.PlanarInterleaved, 8, 8, 2, pixels), 0, 2));
            // C64 multicolour, 4 wide pixels per row: 2 bits from the top.
            byte[] multicolor = new byte[32];
            multicolor[0] = 3;
            Assert.AreEqual(0xC0, TileCodec.Encode(TileCodec.Packed, 4, 8, 2, multicolor)[0]);
            // Apple II hi-res: 7 pixels per byte, leftmost in bit 0, bit 7 the colour group.
            byte[] hires = new byte[56];
            hires[0] = 3;
            hires[6] = 1;
            Assert.AreEqual(0x80 | 0x40 | 0x01, TileCodec.Encode(TileCodec.Apple2Hires, 7, 8, 2, hires)[0]);
        }

        [TestMethod]
        public void TheC64EncodesCharactersScreenAndColourRam()
        {
            DescribedGraphicsSystem c64 = (DescribedGraphicsSystem)GraphicsSystems.For("commodore64");
            Assert.AreEqual("c64", c64.Id);
            Assert.AreEqual("cells", c64.ColorModel);
            Assert.AreEqual("bitmap", c64.SpriteModel);
            Assert.AreEqual(16, c64.MasterPalette.Count);
            Assert.AreEqual(8, c64.BytesPerTile);

            // Hires: one byte per row, leftmost pixel in bit 7.
            byte[] hires = new byte[64];
            hires[0] = 1;
            hires[7] = 1;
            Assert.AreEqual(0x81, c64.EncodeTile(hires)[0]);

            // Multicolour: 4 wide pixels per row, 2 bits each, still 8 bytes.
            TileMode multicolor = c64.ModeNamed("multicolor");
            Assert.AreEqual(4, c64.ModeWidth(multicolor));
            byte[] wide = new byte[32];
            wide[0] = 1; wide[1] = 2; wide[2] = 3; wide[3] = 0;
            byte[] data = c64.EncodeTile(multicolor, wide);
            Assert.AreEqual(8, data.Length);
            Assert.AreEqual(0b01_10_11_00, data[0]);
            CollectionAssert.AreEqual(wide, c64.DecodeTile(multicolor, data, 0));

            // Screen RAM (1000 bytes) then colour RAM (1000 bytes, one colour per cell).
            List<int> tiles = new List<int>();
            List<int> colours = new List<int>();
            for (int i = 0; i < 1000; i++) { tiles.Add(i & 0xFF); colours.Add(i % 16); }
            byte[] screen = c64.EncodeScreen(tiles, colours);
            Assert.AreEqual(2000, screen.Length);
            Assert.AreEqual(0x2A, screen[0x2A]);
            Assert.AreEqual(7, screen[1000 + 39]);

            // Shared colour registers $D021-$D023, $D025-$D026, one byte each.
            List<IReadOnlyList<int>> registers = new List<IReadOnlyList<int>> { new[] { 6 }, new[] { 14 }, new[] { 0x13 }, new[] { 1 }, new[] { 2 } };
            CollectionAssert.AreEqual(new byte[] { 6, 14, 3, 1, 2 }, c64.EncodePalettes(registers));
        }

        [TestMethod]
        public void TheC64MulticolourVariantRendersCellColours()
        {
            IGraphicsSystem mc = GraphicsSystems.For("c64:multicolor");
            Assert.IsNotNull(mc);
            Assert.AreEqual(4, mc.TileWidth);
            Assert.AreEqual(2, mc.PixelAspect);
            Assert.AreEqual(2, mc.BitsPerPixel);
            Assert.AreEqual(8, mc.BytesPerTile);
            Assert.AreEqual(16, mc.AttributeValueCount);
            Assert.IsTrue(new List<IGraphicsSystem>(GraphicsSystems.All).Exists(s => s.Id == "c64:multicolor"));

            // Registers: background blue, multicolour 1 light blue, multicolour 2 grey.
            PaletteAsset palettes = PaletteAsset.Blank(mc, "c64", 0);
            Assert.AreEqual("background", palettes.Palettes[0].Name);
            Assert.AreEqual("multicolour_1", palettes.Palettes[1].Name);
            Assert.AreEqual(5, palettes.Palettes.Count);
            palettes.Palettes[0].Colors[0] = 6;
            palettes.Palettes[1].Colors[0] = 14;
            palettes.Palettes[2].Colors[0] = 12;
            Assert.AreEqual(0, palettes.Validate("c64.pal.json").Count, TestKit.Describe(palettes.Validate("c64.pal.json")));

            // Tile 0: one pixel of each colour on its first row.
            ChrFile chr = new ChrFile(mc, mc.EncodeTile(new byte[] { 0, 1, 2, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }));
            ScreenAsset screen = ScreenAsset.Blank(mc, "title");
            Assert.AreEqual(1000, screen.Attributes.Count);
            screen.Attributes[0] = 2 | 8; // red, multicolour bit set
            Assert.AreEqual(0, screen.Validate("title.screen.json").FindAll(d => d.IsError && d.Path.StartsWith("$.attributes")).Count);

            RgbaImage image = AssetRenderer.RenderScreen(screen, chr, palettes);
            Assert.AreEqual(320, image.Width, "multicolour pixels are drawn two wide");
            Assert.AreEqual(mc.MasterPalette[6], image.GetRgb(0, 0));
            Assert.AreEqual(mc.MasterPalette[6], image.GetRgb(1, 0));
            Assert.AreEqual(mc.MasterPalette[14], image.GetRgb(2, 0));
            Assert.AreEqual(mc.MasterPalette[12], image.GetRgb(4, 0));
            Assert.AreEqual(mc.MasterPalette[2], image.GetRgb(6, 0));

            // A cell without the multicolour bit reads the same bytes as 8 hires pixels:
            // 0b00_01_10_11 → pixels 0 0 0 1 1 0 1 1 in background / cell colour.
            screen.Attributes[1] = 5; // green, hires
            screen.Tiles[1] = 0;
            image = AssetRenderer.RenderScreen(screen, chr, palettes);
            int[] expected = { 6, 6, 6, 5, 5, 6, 5, 5 };
            for (int x = 0; x < 8; x++)
                Assert.AreEqual(mc.MasterPalette[expected[x]], image.GetRgb(8 + x, 0), "hires pixel " + x);
        }

        [TestMethod]
        public void AC64PictureImportsAndRendersBackTheSame()
        {
            foreach (string id in new[] { "c64", "c64:multicolor" })
            {
                IGraphicsSystem system = GraphicsSystems.For(id);
                // A picture the machine can show: random tiles, cell colours and registers.
                Random random = new Random(64);
                PaletteAsset palettes = PaletteAsset.Blank(system, "p", 0);
                palettes.Palettes[0].Colors[0] = 6;
                palettes.Palettes[1].Colors[0] = 14;
                palettes.Palettes[2].Colors[0] = 3;
                ChrFile chr = new ChrFile(system);
                for (int t = 0; t < 16; t++)
                {
                    byte[] pixels = new byte[system.TileWidth * system.TileHeight];
                    for (int i = 0; i < pixels.Length; i++)
                        pixels[i] = (byte)random.Next(1 << system.BitsPerPixel);
                    chr.AddTile(pixels);
                }
                ScreenAsset screen = ScreenAsset.Blank(system, "s");
                int[] own = { 1, 2, 5, 7, 0 }; // none of the registers' colours
                for (int i = 0; i < screen.Tiles.Count; i++)
                {
                    screen.Tiles[i] = random.Next(16);
                    screen.Attributes[i] = own[random.Next(4)] | (id == "c64" ? 0 : 8);
                }
                RgbaImage picture = AssetRenderer.RenderScreen(screen, chr, palettes);

                ImportResult imported = PngImporter.Import(picture, new ImportOptions { System = system, Name = "s" });
                Assert.IsFalse(imported.HasErrors, TestKit.Describe(imported.Diagnostics));
                RgbaImage again = AssetRenderer.RenderScreen(imported.Screen, imported.Chr, imported.Palettes);
                Assert.AreEqual(picture.Width, again.Width);
                for (int y = 0; y < picture.Height; y++)
                    for (int x = 0; x < picture.Width; x++)
                        Assert.AreEqual(picture.GetRgb(x, y), again.GetRgb(x, y), id + " pixel " + x + "," + y);
            }
        }

        [TestMethod]
        public void TheAppleIIWritesAnInterleavedHiresPage()
        {
            DescribedGraphicsSystem apple = (DescribedGraphicsSystem)GraphicsSystems.For("appleii");
            Assert.AreEqual("apple2", apple.Id);
            Assert.AreEqual("bitmap", apple.ScreenModel);
            Assert.AreEqual(7, apple.TileWidth);
            Assert.AreEqual(8, apple.BytesPerTile);
            // The hi-res row addresses, from $2000.
            Assert.AreEqual(0x0000, apple.RowOffset(0));
            Assert.AreEqual(0x0400, apple.RowOffset(1));
            Assert.AreEqual(0x0080, apple.RowOffset(8));
            Assert.AreEqual(0x0028, apple.RowOffset(64));
            Assert.AreEqual(0x1FD0, apple.RowOffset(191));

            // Tile 1: row y is byte $80 | y (colour group 2, pixels of y's bits).
            byte[] shape = new byte[8];
            for (int y = 0; y < 8; y++) shape[y] = (byte)(0x80 | y);
            ChrFile chr = new ChrFile(apple, new byte[8]);
            chr.SetTile(1, apple.DecodeTile(shape, 0));
            CollectionAssert.AreEqual(shape, chr.GetTileBytes(1));

            using (TempFolder folder = new TempFolder())
            {
                chr.Save(folder.File("shapes.chr"));
                ScreenAsset screen = ScreenAsset.Blank(apple, "title");
                screen.Chr = "shapes.chr";
                screen.Tiles[8 * 40 + 3] = 1; // cell row 8 (pixel row 64), column 3
                Assert.AreEqual(0, screen.Validate("title.screen.json").FindAll(d => d.IsError).Count, TestKit.Describe(screen.Validate("title.screen.json")));
                screen.Save(folder.File("title.screen.json"));
                ExportResult result = AssetExporter.Export(folder.File("title.screen.json"));
                Assert.IsFalse(AssetDiagnostic.AnyErrors(result.Diagnostics), TestKit.Describe(result.Diagnostics));
                byte[] page = File.ReadAllBytes(folder.File("title.hgr"));
                Assert.AreEqual(8192, page.Length);
                for (int y = 0; y < 8; y++)
                    Assert.AreEqual(0x80 | y, page[apple.RowOffset(64 + y) + 3], "row " + y);
                Assert.AreEqual(8, Array.FindAll(page, b => b != 0).Length, "only the shape's 8 rows");
            }
        }

        [TestMethod]
        public void AppleIIColoursComeFromNeighboursAndColumns()
        {
            IGraphicsSystem apple = GraphicsSystems.For("apple2");
            // Row 0 of tile 1: pixels 0, 3 and 4 lit, group 1 ($80): 0b1001_1001 → bit0, bit3, bit4.
            byte[] bytes = new byte[8];
            bytes[0] = 0x80 | 0x01 | 0x08 | 0x10;
            ChrFile chr = new ChrFile(apple, new byte[8]);
            chr.SetTile(1, apple.DecodeTile(bytes, 0));
            ScreenAsset screen = ScreenAsset.Blank(apple, "s");
            screen.Tiles[0] = 1;
            RgbaImage image = AssetRenderer.RenderScreen(screen, chr, null);
            Assert.AreEqual(280, image.Width);
            Assert.AreEqual(192, image.Height);
            Assert.AreEqual(apple.MasterPalette[3], image.GetRgb(0, 0), "lone pixel, group 2, even column: blue");
            Assert.AreEqual(apple.MasterPalette[0], image.GetRgb(1, 0), "unlit: black");
            Assert.AreEqual(apple.MasterPalette[5], image.GetRgb(3, 0), "lit neighbours: white");
            Assert.AreEqual(apple.MasterPalette[5], image.GetRgb(4, 0));
        }

        [TestMethod]
        public void C64SpriteSheetsImportWithTheirColours()
        {
            foreach (string id in new[] { "c64:sprite", "c64:sprite-mc" })
            {
                DescribedGraphicsSystem sprites = (DescribedGraphicsSystem)GraphicsSystems.For(id);
                int wide = sprites.PixelAspect;
                int w = sprites.TileWidth, h = sprites.TileHeight;
                // Two frames side by side on a transparent sheet: frame 0 in red (2), frame 1 in cyan (3);
                // in multicolour, also light blue (14, $D025) and grey (12, $D026), the most frequent colours.
                RgbaImage sheet = new RgbaImage(2 * w * wide, h);
                Random random = new Random(21);
                int[] own = { 2, 3 };
                for (int f = 0; f < 2; f++)
                {
                    for (int y = 0; y < h; y++)
                    {
                        for (int x = 0; x < w; x++)
                        {
                            int pick = random.Next(wide == 1 ? 2 : 4);
                            int colour = pick == 0 ? -1 : pick == 1 ? own[f] : pick == 2 ? 14 : 12;
                            if (wide > 1 && y == 0 && x < 2) colour = 14; // make $D025 the most frequent for sure
                            for (int k = 0; k < wide; k++)
                            {
                                if (colour >= 0)
                                    sheet.SetPixel((f * w + x) * wide + k, y, sprites.MasterPalette[colour]);
                            }
                        }
                    }
                }
                ImportResult result = PngImporter.Import(sheet, new ImportOptions { Mode = ImportMode.Sprites, System = sprites, Name = "hero" });
                Assert.IsFalse(result.HasErrors, TestKit.Describe(result.Diagnostics));
                Assert.AreEqual(2, result.Chr.TileCount, id);
                CollectionAssert.AreEqual(new List<int> { 2, 3 }, result.SpriteColours, id);
                Assert.AreEqual(64 * 2, result.Chr.ToArray().Length);
                // Every pixel comes back: transparent stays 0, colours their sources.
                for (int f = 0; f < 2; f++)
                {
                    byte[] pixels = result.Chr.GetTile(f);
                    int[] slots = sprites.SourceColours(sprites.Mode, result.SpriteColours[f], r => result.Palettes.ColorOr(r, 0, 0));
                    for (int y = 0; y < h; y++)
                    {
                        for (int x = 0; x < w; x++)
                        {
                            int expected = sheet.GetAlpha((f * w + x) * wide, y) < 128 ? -1 : Array.IndexOf(sprites.MasterPalette as int[] ?? new List<int>(sprites.MasterPalette).ToArray(), sheet.GetRgb((f * w + x) * wide, y));
                            Assert.AreEqual(expected, slots[pixels[y * w + x]], id + " frame " + f + " pixel " + x + "," + y);
                        }
                    }
                }
                using (TempFolder folder = new TempFolder())
                {
                    result.WriteTo(folder.Path);
                    string asm = File.ReadAllText(folder.File("hero.sprites.asm"));
                    StringAssert.Contains(asm, "hero_colors:");
                    StringAssert.Contains(asm, "$02, $03");
                }
            }
        }

        [TestMethod]
        public void AnAppleIIPictureImportsAndRendersBackTheSame()
        {
            IGraphicsSystem apple = GraphicsSystems.For("apple2");
            Random random = new Random(1977);
            ChrFile chr = new ChrFile(apple);
            for (int t = 0; t < 12; t++)
            {
                byte[] bytes = new byte[8];
                for (int i = 0; i < 8; i++) bytes[i] = (byte)random.Next(256);
                chr.AddTile(apple.DecodeTile(bytes, 0));
            }
            ScreenAsset screen = ScreenAsset.Blank(apple, "s");
            for (int i = 0; i < screen.Tiles.Count; i++) screen.Tiles[i] = random.Next(12);
            RgbaImage picture = AssetRenderer.RenderScreen(screen, chr, null);

            ImportResult imported = PngImporter.Import(picture, new ImportOptions { System = apple, Name = "s" });
            Assert.IsFalse(imported.HasErrors, TestKit.Describe(imported.Diagnostics));
            RgbaImage again = AssetRenderer.RenderScreen(imported.Screen, imported.Chr, imported.Palettes);
            for (int y = 0; y < picture.Height; y++)
                for (int x = 0; x < picture.Width; x++)
                    Assert.AreEqual(picture.GetRgb(x, y), again.GetRgb(x, y), "pixel " + x + "," + y);
        }

        [TestMethod]
        public void AppleIIShapesArePreshiftedWithMasks()
        {
            IGraphicsSystem apple = GraphicsSystems.For("apple2");
            // One shape: row 0 is pixels 0 and 6 lit, colour group 2 ($80 | $41).
            byte[] bytes = new byte[8];
            bytes[0] = 0x80 | 0x41;
            ChrFile chr = new ChrFile(apple);
            chr.AddTile(apple.DecodeTile(bytes, 0));
            string asm = AssetExporter.PreshiftedShapes(chr, "ship", "ship.shapes.asm");
            StringAssert.Contains(asm, "ship_shapes:");
            StringAssert.Contains(asm, "SHIP_SHAPE_SIZE = 32");
            StringAssert.Contains(asm, "SHIP_SHAPE_SHIFTS = 7");
            // Shift 0: row 0 is $C1 $80 (both bytes keep the group), its mask $3E $7F; empty rows are $00.
            StringAssert.Contains(asm, "$C1, $80, $00, $00");
            StringAssert.Contains(asm, "$3E, $7F, $7F, $7F");
            // Shift 1: pixel 0 → 1, pixel 6 → 7, the first of the next byte: $82 $81.
            StringAssert.Contains(asm, "$82, $81, $00, $00");
        }

        [TestMethod]
        public void C64SpritesAre64ByteBitmaps()
        {
            DescribedGraphicsSystem sprite = (DescribedGraphicsSystem)GraphicsSystems.For("c64:sprite");
            Assert.AreEqual(24, sprite.TileWidth);
            Assert.AreEqual(21, sprite.TileHeight);
            Assert.AreEqual(64, sprite.BytesPerTile);
            byte[] pixels = new byte[24 * 21];
            pixels[0] = 1;
            pixels[23] = 1;
            pixels[24 * 20 + 8] = 1;
            byte[] data = sprite.EncodeTile(pixels);
            Assert.AreEqual(64, data.Length);
            CollectionAssert.AreEqual(new byte[] { 0x80, 0x00, 0x01 }, new[] { data[0], data[1], data[2] });
            Assert.AreEqual(0x80, data[60 + 1]);
            Assert.AreEqual(0, data[63], "the 64th byte pads");
            CollectionAssert.AreEqual(pixels, sprite.DecodeTile(data, 0));

            DescribedGraphicsSystem mc = (DescribedGraphicsSystem)GraphicsSystems.For("c64:sprite-mc");
            Assert.AreEqual(12, mc.TileWidth);
            Assert.AreEqual(64, mc.BytesPerTile);
            // 01 = $D025 (register 3), 10 = sprite colour, 11 = $D026 (register 4), 00 transparent.
            CollectionAssert.AreEqual(new[] { -1, 30, 7, 40 }, mc.SourceColours(mc.Mode, 7, r => r * 10));

            // A sheet of two sprites renders transparent where colour 0 is.
            ChrFile chr = new ChrFile(sprite, data);
            RgbaImage sheet = AssetRenderer.RenderTileSheet(chr, null, 1);
            Assert.AreEqual(sprite.MasterPalette[1], sheet.GetRgb(0, 0));
        }

        [TestMethod]
        public void AppleIILoResCellsAreTwoBlocksOnTheTextPage()
        {
            IGraphicsSystem lores = GraphicsSystems.For("apple2lores");
            Assert.AreEqual(1, lores.BytesPerTile);
            byte[] pixels = new byte[7 * 8];
            for (int i = 0; i < 28; i++) pixels[i] = 9;       // top block: orange
            for (int i = 28; i < 56; i++) pixels[i] = 6;      // bottom block: medium blue
            CollectionAssert.AreEqual(new byte[] { 0x69 }, lores.EncodeTile(pixels));
            CollectionAssert.AreEqual(pixels, lores.DecodeTile(new byte[] { 0x69 }, 0));

            ChrFile chr = new ChrFile(lores);
            chr.AddTile(new byte[56]);
            chr.AddTile(pixels);
            using (TempFolder folder = new TempFolder())
            {
                chr.Save(folder.File("blocks.chr"));
                ScreenAsset screen = ScreenAsset.Blank(lores, "title");
                screen.Chr = "blocks.chr";
                screen.Tiles[8 * 40 + 3] = 1; // text row 8: $0428 + 3
                screen.Save(folder.File("title.screen.json"));
                ExportResult result = AssetExporter.Export(folder.File("title.screen.json"));
                Assert.IsFalse(AssetDiagnostic.AnyErrors(result.Diagnostics), TestKit.Describe(result.Diagnostics));
                byte[] page = File.ReadAllBytes(folder.File("title.gr"));
                Assert.AreEqual(1024, page.Length);
                Assert.AreEqual(0x69, page[0x28 + 3]);
                Assert.AreEqual(1, Array.FindAll(page, b => b != 0).Length);

                RgbaImage picture = AssetRenderer.RenderScreen(screen, chr, null);
                Assert.AreEqual(lores.MasterPalette[9], picture.GetRgb(3 * 7, 64));
                Assert.AreEqual(lores.MasterPalette[6], picture.GetRgb(3 * 7 + 6, 64 + 7));
                ImportResult imported = PngImporter.Import(picture, new ImportOptions { System = lores, Name = "title" });
                Assert.IsFalse(imported.HasErrors, TestKit.Describe(imported.Diagnostics));
                RgbaImage again = AssetRenderer.RenderScreen(imported.Screen, imported.Chr, imported.Palettes);
                for (int y = 0; y < picture.Height; y++)
                    for (int x = 0; x < picture.Width; x++)
                        Assert.AreEqual(picture.GetRgb(x, y), again.GetRgb(x, y), "pixel " + x + "," + y);
            }
        }

        [TestMethod]
        public void C64MetaspritesUseTheSpritesOwnColour()
        {
            IGraphicsSystem sprite = GraphicsSystems.For("c64:sprite");
            ChrFile chr = new ChrFile(sprite);
            byte[] pixels = new byte[24 * 21];
            pixels[0] = 1;
            chr.AddTile(pixels);
            MetaspriteAsset asset = new MetaspriteAsset { System = "c64:sprite" };
            asset.Metasprites.Add(new Metasprite { Name = "stand", Tiles = new List<MetaspriteTile> { new MetaspriteTile { Tile = 0, Palette = 7, X = 0, Y = 0 } } });
            Assert.AreEqual(0, asset.Validate("hero.metasprites.json").FindAll(d => d.IsError).Count, TestKit.Describe(asset.Validate("hero.metasprites.json")));
            RenderResult drawn = AssetRenderer.RenderMetasprite(asset, "stand", chr, null, 1, false);
            Assert.AreEqual(24, drawn.Image.Width);
            Assert.AreEqual(sprite.MasterPalette[7], drawn.Image.GetRgb(0, 0), "colour 7: the sprite's own colour");
        }

        [TestMethod]
        public void AFolderAddsAndReplacesMachines()
        {
            string folder = Path.Combine(Path.GetTempPath(), "gfxsys-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                File.WriteAllText(Path.Combine(folder, "gameboy-test.gfxsys.json"), @"{
                    ""id"": ""gb-test"", ""displayName"": ""Test Game Boy"",
                    ""masterPalette"": [""#E0F8D0"", ""#88C070"", ""#346856"", ""#081820""],
                    ""tile"": { ""modes"": [ { ""name"": ""2bpp"", ""bpp"": 2, ""layout"": ""planar-interleaved"" } ] },
                    ""colors"": { ""groups"": [ { ""kind"": ""background"", ""count"": 1 }, { ""kind"": ""sprite"", ""count"": 2 } ] },
                    ""screen"": { ""width"": 20, ""height"": 18 } }");
                File.WriteAllText(Path.Combine(folder, "broken.gfxsys.json"), @"{ ""id"": ""broken"", ""masterPalette"": [""red""],
                    ""tile"": { ""modes"": [ { ""bpp"": 2, ""layout"": ""zigzag"" } ] } }");

                List<AssetDiagnostic> diagnostics = GraphicsSystems.LoadDirectory(folder);

                IGraphicsSystem gb = GraphicsSystems.For("gb-test");
                Assert.IsNotNull(gb);
                Assert.AreEqual(16, gb.BytesPerTile);
                Assert.AreEqual(1, gb.BackgroundPaletteCount);
                Assert.AreEqual(2, gb.SpritePaletteCount);
                Assert.IsNull(GraphicsSystems.For("broken"));
                Assert.IsTrue(diagnostics.Exists(d => d.IsError && d.Message.Contains("zigzag")), TestKit.Describe(diagnostics));
                Assert.IsTrue(diagnostics.Exists(d => d.IsError && d.Path == "$.masterPalette[0]"), TestKit.Describe(diagnostics));
                Assert.IsNotNull(GraphicsSystems.For("nes"), "a broken file leaves the others");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private static byte[] Slice(byte[] data, int start, int length)
        {
            byte[] part = new byte[length];
            Array.Copy(data, start, part, 0, length);
            return part;
        }
    }
}
