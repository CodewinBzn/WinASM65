using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WinASM65.Graphics.Assets;
using WinASM65.Graphics.Export;

namespace WinASM65.Graphics.Tests
{
    [TestClass]
    public class EntityTests
    {
        private static JsonElement J(object value)
        {
            return JsonSerializer.SerializeToElement(value);
        }

        private static EntityInstance At(string type, int x, int y, params (string, object)[] values)
        {
            return new EntityInstance
            {
                Type = type, X = x, Y = y,
                Values = values.Length == 0 ? null : values.ToDictionary(v => v.Item1, v => J(v.Item2)),
            };
        }

        /// <summary>
        /// A game's own table, written today by hand: a total count, then per group a
        /// count, the type, a strategy and a direction, then x and y of each member;
        /// types and directions are the game's symbols.
        /// </summary>
        private static EntityAsset GroupedLevel()
        {
            return new EntityAsset
            {
                Name = "level1",
                Fields = new List<EntityField>
                {
                    new EntityField { Name = "strategy", Bits = 8 },
                    new EntityField
                    {
                        Name = "dir", Bits = 8,
                        Values = new List<EntityValue>
                        {
                            new EntityValue { Name = "down", Value = J("DIR_DOWN") },
                            new EntityValue { Name = "up", Value = J("DIR_UP") },
                            new EntityValue { Name = "right", Value = J("DIR_RIGHT") },
                            new EntityValue { Name = "left", Value = J("DIR_LEFT") },
                        },
                    },
                },
                Types = new List<EntityType>
                {
                    new EntityType { Name = "canon", Id = J("CANON_ID") },
                    new EntityType { Name = "jellyfish", Id = J("JELLYFISH_ID") },
                },
                Entities = new List<EntityInstance>
                {
                    At("canon", 0x08, 0x98, ("strategy", 1), ("dir", "left")),
                    At("canon", 0x00, 0xD8, ("strategy", 1), ("dir", "left")),
                    At("jellyfish", 0xD0, 0x00, ("strategy", 2), ("dir", "right")),
                    At("jellyfish", 0x04, 0xA8, ("strategy", 2), ("dir", "right")),
                },
                Export = new EntityExport
                {
                    Table = "enemies_level1",
                    Header = new List<string> { "count" },
                    GroupBy = new List<string> { "type", "strategy", "dir" },
                    GroupHeader = new List<string> { "count", "type", "strategy", "dir" },
                    Layout = new List<string> { "x", "y" },
                    EmitConstants = false,
                },
            };
        }

        private const string GameSymbols = "CANON_ID = 1\nJELLYFISH_ID = 2\nDIR_DOWN = 0\nDIR_UP = 1\nDIR_RIGHT = 2\nDIR_LEFT = 3\n";

        private static byte[] AssembleWith(TempFolder folder, string asmFile, string symbols, string extra = "")
        {
            File.WriteAllText(folder.File("level_test.asm"), symbols + ".include \"" + asmFile + "\"\n");
            return TestKit.Assemble(folder.Path, "level_test.asm", extra);
        }

        [TestMethod]
        public void AGroupedTableWithTheGamesSymbolsIsReproducedByteForByte()
        {
            using (TempFolder folder = new TempFolder())
            {
                EntityAsset asset = GroupedLevel();
                Assert.AreEqual(0, asset.Validate("level1.entities.json").Count, TestKit.Describe(asset.Validate("level1.entities.json")));
                string path = folder.File("level1.entities.json");
                asset.Save(path);

                ExportResult result = AssetExporter.Export(path);
                Assert.IsFalse(result.HasErrors, TestKit.Describe(result.Diagnostics));
                string source = File.ReadAllText(folder.File("level1.entities.asm"));
                StringAssert.Contains(source, "\nenemies_level1:\n");
                StringAssert.Contains(source, ".byte $02, CANON_ID, $01, DIR_LEFT");
                Assert.IsFalse(source.Contains("TYPE_CANON"), "no constant of its own: the game's are used");

                // The hand-written table it replaces.
                File.WriteAllText(folder.File("hand.asm"),
                    ".byte 4\n.byte 2, CANON_ID, 1, DIR_LEFT, $08, $98, $00, $D8\n.byte 2, JELLYFISH_ID, 2, DIR_RIGHT, $d0, $00, $04, $a8\n");
                byte[] generated = AssembleWith(folder, "level1.entities.asm", GameSymbols);
                byte[] hand = AssembleWith(folder, "hand.asm", GameSymbols);
                CollectionAssert.AreEqual(hand, generated);
                Assert.AreEqual("04 02 01 01 03 08 98 00 D8 02 02 02 02 D0 00 04 A8", TestKit.Hex(generated));
            }
        }

        [TestMethod]
        public void LevelsNamingOnePointerTableGetItsLowAndHighBytes()
        {
            using (TempFolder folder = new TempFolder())
            {
                EntityAsset one = GroupedLevel();
                one.Export.PointerTable = "enemies_level";
                one.Save(folder.File("level1.entities.json"));
                EntityAsset two = GroupedLevel();
                two.Name = "level2";
                two.Export.Table = "enemies_level2";
                two.Export.PointerTable = "enemies_level";
                two.Export.PointerIndex = 1;
                two.Save(folder.File("level2.entities.json"));

                ExportResult result = AssetExporter.ExportAll(folder.Path);

                Assert.IsFalse(result.HasErrors, TestKit.Describe(result.Diagnostics));
                string pointers = File.ReadAllText(folder.File("enemies_level.ptr.asm"));
                StringAssert.Contains(pointers, "enemies_level_lo:\n        .lobytes enemies_level1, enemies_level2\n");
                StringAssert.Contains(pointers, "enemies_level_hi:\n        .hibytes enemies_level1, enemies_level2\n");
                File.WriteAllText(folder.File("all.asm"), GameSymbols + ".include \"level1.entities.asm\"\n.include \"level2.entities.asm\"\n.include \"enemies_level.ptr.asm\"\n");
                byte[] bytes = TestKit.Assemble(folder.Path, "all.asm");
                Assert.AreEqual(17 * 2 + 4, bytes.Length);
                Assert.AreEqual(0x00, bytes[34]);
                Assert.AreEqual(0x11, bytes[35]);
                Assert.AreEqual(0x80, bytes[36]);
            }
        }

        /// <summary>Narrow columns share bytes: 4-bit type, x and y in 16-pixel units, a 2-bit direction.</summary>
        private static EntityAsset PackedLevel()
        {
            return new EntityAsset
            {
                Name = "stage",
                Fields = new List<EntityField>
                {
                    new EntityField
                    {
                        Name = "dir", Bits = 2,
                        Values = new List<EntityValue> { new EntityValue { Name = "down" }, new EntityValue { Name = "up" }, new EntityValue { Name = "right" }, new EntityValue { Name = "left" } },
                    },
                },
                Types = new List<EntityType> { new EntityType { Name = "bat" }, new EntityType { Name = "slime" } },
                Entities = new List<EntityInstance>
                {
                    At("slime", 0x30, 0x80, ("dir", "left")),
                    At("bat", 0xF0, 0x10),
                },
                Export = new EntityExport { Grid = 16, TypeBits = 4, XBits = 4, YBits = 4, Layout = new List<string> { "type", "x", "y", "dir" } },
            };
        }

        [TestMethod]
        public void NarrowColumnsArePackedMostSignificantBitFirst()
        {
            using (TempFolder folder = new TempFolder())
            {
                EntityAsset asset = PackedLevel();
                string path = folder.File("stage.entities.json");
                asset.Save(path);
                Assert.IsFalse(AssetExporter.Export(path).HasErrors);
                string source = File.ReadAllText(folder.File("stage.entities.asm"));

                // slime(1) x=3 y=8 left(3): 0001 0011 | 1000 11.. ; bat(0) x=15 y=1 down(0): 0000 1111 | 0001 00..
                byte[] bytes = TestKit.Assemble(folder.Path, "stage.entities.asm");
                Assert.AreEqual("13 8C 0F 10", TestKit.Hex(bytes));
                StringAssert.Contains(source, "STAGE_ENTITIES_ENTRY_SIZE = 2\n");
                StringAssert.Contains(source, "STAGE_ENTITIES_Y_BYTE = 1\nSTAGE_ENTITIES_Y_SHIFT = 4\nSTAGE_ENTITIES_Y_MASK = 15\n");
                StringAssert.Contains(source, "STAGE_ENTITIES_DIR_SHIFT = 2\n");
                StringAssert.Contains(source, "TYPE_SLIME = 1\n");
                StringAssert.Contains(source, "DIR_LEFT = 3\n");
                StringAssert.Contains(source, "; 2 entities, 4 bytes (8 with one byte per column)\n");
            }
        }

        [TestMethod]
        public void ASymbolInANarrowColumnIsMaskedAndShiftedByTheAssembler()
        {
            using (TempFolder folder = new TempFolder())
            {
                EntityAsset asset = PackedLevel();
                asset.Fields[0].Values[3].Value = J("FACING_LEFT");
                asset.Save(folder.File("stage.entities.json"));
                Assert.IsFalse(AssetExporter.Export(folder.File("stage.entities.json")).HasErrors);
                StringAssert.Contains(File.ReadAllText(folder.File("stage.entities.asm")), "$80 | ((FACING_LEFT & 3) << 2)");
                byte[] bytes = AssembleWith(folder, "stage.entities.asm", "FACING_LEFT = 3\n");
                Assert.AreEqual("13 8C 0F 10", TestKit.Hex(bytes));
            }
        }

        [TestMethod]
        public void ASymbolAcrossTwoBytesIsRefused()
        {
            EntityAsset asset = PackedLevel();
            asset.Export.Layout = new List<string> { "type", "dir", "x", "y" };
            asset.Export.TypeBits = 7;
            asset.Fields[0].Values[3].Value = J("FACING_LEFT");
            List<AssetDiagnostic> diagnostics = asset.Validate("stage.entities.json");
            Assert.IsTrue(diagnostics.Any(d => d.Message.Contains("spans two bytes")), TestKit.Describe(diagnostics));
        }

        [TestMethod]
        public void TemplatesStoreEachCombinationOnce()
        {
            using (TempFolder folder = new TempFolder())
            {
                EntityAsset asset = PackedLevel();
                asset.Entities.Add(At("slime", 0x50, 0x80, ("dir", "left")));
                asset.Export.Templates = true;
                asset.Save(folder.File("stage.entities.json"));
                Assert.IsFalse(AssetExporter.Export(folder.File("stage.entities.json")).HasErrors);
                string source = File.ReadAllText(folder.File("stage.entities.asm"));

                StringAssert.Contains(source, "STAGE_ENTITIES_TEMPLATE_COUNT = 2\n");
                // entries: template(1) x(4) y(4) = 9 bits -> 2 bytes; templates: type(4) dir(2) -> 1 byte
                byte[] bytes = TestKit.Assemble(folder.Path, "stage.entities.asm");
                // slime t0 x3 y8: 0 0011 1000 -> 1C 00; bat t1 x15 y1 -> F8 80; slime t0 x5 y8 -> 2C 00;
                // templates: slime left 0001 11.. -> 1C, bat down -> 00
                Assert.AreEqual("1C 00 F8 80 2C 00 1C 00", TestKit.Hex(bytes));
            }
        }

        [TestMethod]
        public void DeltaPositionsAreGapsInScrollOrder()
        {
            EntityAsset asset = PackedLevel();
            asset.Export = new EntityExport { Order = "x", Position = "delta", Layout = new List<string> { "x", "y" } };
            asset.Entities.Add(At("bat", 0x40, 0x20));
            string source = EntityExporter.Source(asset, "stage.entities.json");
            // sorted by x: 0x30, 0x40, 0xF0 -> gaps 0x30, 0x10, 0xB0
            StringAssert.Contains(source, ".byte $30, $80");
            StringAssert.Contains(source, ".byte $10, $20");
            StringAssert.Contains(source, ".byte $B0, $10");
        }

        [TestMethod]
        public void SplittingByScreenGivesOneListPerScreenAndPointers()
        {
            using (TempFolder folder = new TempFolder())
            {
                EntityAsset asset = PackedLevel();
                asset.Export = new EntityExport { Split = "screen", Layout = new List<string> { "x", "y" }, Terminator = 255 };
                asset.Entities.Add(At("bat", 0x120, 0x20));
                asset.Save(folder.File("stage.entities.json"));
                Assert.IsFalse(AssetExporter.Export(folder.File("stage.entities.json")).HasErrors);
                string source = File.ReadAllText(folder.File("stage.entities.asm"));
                StringAssert.Contains(source, "stage_entities_lo:\n        .lobytes stage_entities_s0, stage_entities_s1\n");
                StringAssert.Contains(source, "stage_entities_s1:\n        .byte $20, $20");
                TestKit.Assemble(folder.Path, "stage.entities.asm");
            }
        }

        [TestMethod]
        public void ValuesThatDoNotFitAreErrors()
        {
            EntityAsset asset = PackedLevel();
            asset.Entities.Add(At("ghost", 0x07, 0x00));
            List<AssetDiagnostic> diagnostics = asset.Validate("stage.entities.json");
            Assert.IsTrue(diagnostics.Any(d => d.Message.Contains("unknown type 'ghost'")), TestKit.Describe(diagnostics));

            asset = PackedLevel();
            asset.Entities.Add(At("bat", 0x07, 0x00));
            diagnostics = asset.Validate("stage.entities.json");
            Assert.IsTrue(diagnostics.Any(d => d.Message.Contains("not on the 16-pixel grid")), TestKit.Describe(diagnostics));

            asset = PackedLevel();
            asset.Export.XBits = 3;
            diagnostics = asset.Validate("stage.entities.json");
            Assert.IsTrue(diagnostics.Any(d => d.Message.Contains("does not fit 3 bits")), TestKit.Describe(diagnostics));

            asset = PackedLevel();
            asset.Fields.Add(new EntityField { Name = "x" });
            diagnostics = asset.Validate("stage.entities.json");
            Assert.IsTrue(diagnostics.Any(d => d.Message.Contains("built-in column")), TestKit.Describe(diagnostics));
        }

        [TestMethod]
        public void TheKindIsToldByItsExtension()
        {
            Assert.AreEqual(AssetKind.Entities, AssetKinds.Of("levels/one.entities.json"));
            Assert.AreEqual("levels/one", AssetKinds.BasePath("levels/one.entities.json"));
        }

        [TestMethod]
        public void TheFileRoundTrips()
        {
            using (TempFolder folder = new TempFolder())
            {
                EntityAsset asset = GroupedLevel();
                string path = folder.File("level1.entities.json");
                asset.Save(path);
                AssetLoadResult<EntityAsset> loaded = EntityAsset.Load(path);
                Assert.AreEqual(0, loaded.Diagnostics.Count, TestKit.Describe(loaded.Diagnostics));
                Assert.AreEqual(File.ReadAllText(path), AssetJson.Serialize(loaded.Asset, p => 0));
                Assert.AreEqual("left", loaded.Asset.Entities[0].Values["dir"].GetString());
            }
        }
    }
}
