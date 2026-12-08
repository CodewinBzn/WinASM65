using System.Collections.Generic;
using System.Text.Json;
using WinASM65.Graphics.Export;
using WinASM65.Graphics.Systems;

namespace WinASM65.Graphics.Assets
{
    /// <summary>
    /// Entities placed on a level (<c>*.entities.json</c>): the objects a game
    /// spawns, with the types and fields the asset itself declares.
    ///
    /// <para>
    /// Nothing here knows a game: a type is a name, an optional id and an optional
    /// metasprite to draw it with; a field is a name, a width in bits and an
    /// optional list of named values. Each value (a type id, a field value) is a
    /// number or the name of a symbol the game already defines, which the export
    /// writes as is. How the entities are laid out in ROM is chosen in
    /// <see cref="Export"/> (see <see cref="EntityExport"/>).
    /// </para>
    /// <code>
    /// { "version": 1, "system": "nes", "prefix": "", "name": "level1",
    ///   "background": "level1.map.json", "sprites": "actors.msprite.json",
    ///   "fields": [ { "name": "dir", "bits": 2, "values": [ { "name": "left", "value": "DIR_LEFT" } ] } ],
    ///   "types": [ { "name": "jellyfish", "id": "JELLYFISH_ID", "metasprite": "jelly_0" } ],
    ///   "entities": [ { "type": "jellyfish", "x": 96, "y": 40, "values": { "dir": "left" } } ],
    ///   "export": { "layout": ["type", "x", "y", "dir"] } }
    /// </code>
    /// </summary>
    public sealed class EntityAsset
    {
        public int Version { get; set; } = AssetJson.CurrentVersion;
        public string System { get; set; } = NesGraphics.SystemId;
        public string Prefix { get; set; } = string.Empty;
        public string Name { get; set; }

        /// <summary>The map or screen the entities stand on (display and bounds only); optional.</summary>
        public string Background { get; set; }

        /// <summary>The metasprite file the types draw with; optional.</summary>
        public string Sprites { get; set; }

        public List<EntityField> Fields { get; set; } = new List<EntityField>();
        public List<EntityType> Types { get; set; } = new List<EntityType>();
        public List<EntityInstance> Entities { get; set; } = new List<EntityInstance>();
        public EntityExport Export { get; set; } = new EntityExport();

        public static AssetLoadResult<EntityAsset> Load(string path)
        {
            List<AssetDiagnostic> diagnostics = new List<AssetDiagnostic>();
            EntityAsset asset = AssetJson.Read<EntityAsset>(path, diagnostics);
            if (asset != null)
                diagnostics.AddRange(asset.Validate(path));
            return new AssetLoadResult<EntityAsset>(asset, diagnostics);
        }

        public void Save(string path)
        {
            AssetJson.Write(path, this, property => 0);
        }

        public EntityField FieldNamed(string name)
        {
            return Fields == null ? null : Fields.Find(f => f != null && f.Name == name);
        }

        public EntityType TypeNamed(string name)
        {
            return Types == null ? null : Types.Find(t => t != null && t.Name == name);
        }

        /// <summary>
        /// Checks the header, the names, and every entity; then builds the export,
        /// whose own errors (a value too wide for its bits, a symbol where bits are
        /// packed across bytes…) are the asset's errors too.
        /// </summary>
        public List<AssetDiagnostic> Validate(string path)
        {
            AssetValidator check = new AssetValidator(path);
            check.Header(Version, System);
            if (string.IsNullOrWhiteSpace(Name))
                check.Error("$.name", "the entity list has no name");
            if (Export == null)
                check.Error("$.export", "missing export settings");

            HashSet<string> fieldNames = new HashSet<string>();
            for (int f = 0; f < (Fields == null ? 0 : Fields.Count); f++)
            {
                string at = "$.fields[" + f + "]";
                EntityField field = Fields[f];
                if (field == null)
                {
                    check.Error(at, "missing field");
                    continue;
                }
                check.Name(at + ".name", field.Name, fieldNames, "field");
                if (EntityExport.IsBuiltIn(field.Name))
                    check.Error(at + ".name", "'" + field.Name + "' is a built-in column (type, x, y, count, groups, template)");
                check.Range(at + ".bits", field.Bits, 1, 16, "width in bits");
                HashSet<string> valueNames = new HashSet<string>();
                for (int v = 0; v < (field.Values == null ? 0 : field.Values.Count); v++)
                {
                    EntityValue value = field.Values[v];
                    if (value == null)
                        check.Error(at + ".values[" + v + "]", "missing value");
                    else
                        check.Name(at + ".values[" + v + "].name", value.Name, valueNames, "value");
                }
            }

            HashSet<string> typeNames = new HashSet<string>();
            for (int t = 0; t < (Types == null ? 0 : Types.Count); t++)
            {
                EntityType type = Types[t];
                if (type == null)
                    check.Error("$.types[" + t + "]", "missing type");
                else
                    check.Name("$.types[" + t + "].name", type.Name, typeNames, "type");
            }

            for (int e = 0; e < (Entities == null ? 0 : Entities.Count); e++)
            {
                string at = "$.entities[" + e + "]";
                EntityInstance entity = Entities[e];
                if (entity == null)
                {
                    check.Error(at, "missing entity");
                    continue;
                }
                if (TypeNamed(entity.Type) == null)
                    check.Error(at + ".type", "unknown type '" + entity.Type + "'");
                if (entity.X < 0 || entity.Y < 0)
                    check.Error(at, "a position is never negative");
                if (entity.Values != null)
                {
                    foreach (string key in entity.Values.Keys)
                    {
                        if (FieldNamed(key) == null)
                            check.Error(at + ".values." + key, "unknown field '" + key + "'");
                    }
                }
            }

            if (!AssetDiagnostic.AnyErrors(check.Diagnostics) && Export != null)
                EntityExporter.Build(this, check);
            return check.Diagnostics;
        }
    }

    /// <summary>A field every entity has, of a given width.</summary>
    public sealed class EntityField
    {
        public string Name { get; set; }

        /// <summary>Width in the exported entry, 1 to 16 bits.</summary>
        public int Bits { get; set; } = 8;

        /// <summary>The value when neither the entity nor its type gives one: a number, a value name or a symbol.</summary>
        public JsonElement? Default { get; set; }

        /// <summary>Named values; each is a number or a symbol the game defines.</summary>
        public List<EntityValue> Values { get; set; }
    }

    /// <summary>A named value of a field.</summary>
    public sealed class EntityValue
    {
        public string Name { get; set; }

        /// <summary>A number or a symbol; when left out, the value's index in the list.</summary>
        public JsonElement? Value { get; set; }
    }

    /// <summary>A kind of entity.</summary>
    public sealed class EntityType
    {
        public string Name { get; set; }

        /// <summary>What the export writes for the type: a number or a symbol; when left out, the type's index.</summary>
        public JsonElement? Id { get; set; }

        /// <summary>The metasprite of <see cref="EntityAsset.Sprites"/> drawn for it in the editor.</summary>
        public string Metasprite { get; set; }

        /// <summary>Field values its entities take when they give none.</summary>
        public Dictionary<string, JsonElement> Defaults { get; set; }
    }

    /// <summary>One placed entity: a type, a position in pixels, and field values.</summary>
    public sealed class EntityInstance
    {
        public string Type { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public Dictionary<string, JsonElement> Values { get; set; }
    }

    /// <summary>
    /// How the entities are laid out in ROM. Columns are written MSB first and
    /// packed into whole bytes per entry: eight 8-bit columns are plain bytes,
    /// and narrower ones share bytes.
    /// </summary>
    public sealed class EntityExport
    {
        public const string Type = "type";
        public const string X = "x";
        public const string Y = "y";
        public const string Count = "count";
        public const string Groups = "groups";
        public const string Template = "template";

        /// <summary>The label of the list; <c>name_entities</c> when left out.</summary>
        public string Table { get; set; }

        /// <summary>Columns of each entry, in order: <c>type</c>, <c>x</c>, <c>y</c>, <c>template</c> or a field.</summary>
        public List<string> Layout { get; set; } = new List<string> { Type, X, Y };

        /// <summary>Bytes before the list: <c>count</c> (entities), <c>groups</c> (records).</summary>
        public List<string> Header { get; set; }

        /// <summary>Byte written after the list; none when left out.</summary>
        public int? Terminator { get; set; }

        /// <summary>Positions are written in units of this many pixels (1, 2, 4, 8, 16…).</summary>
        public int Grid { get; set; } = 1;

        public int TypeBits { get; set; } = 8;
        public int XBits { get; set; } = 8;
        public int YBits { get; set; } = 8;

        /// <summary><c>none</c> (as placed), <c>x</c> or <c>y</c>: sort the entities before writing them.</summary>
        public string Order { get; set; } = "none";

        /// <summary><c>absolute</c>, or <c>delta</c>: the coordinate of <see cref="Order"/> as the gap from the previous entity.</summary>
        public string Position { get; set; } = "absolute";

        /// <summary>
        /// Entities equal in these columns form one record: its <see cref="GroupHeader"/>,
        /// then the <see cref="Layout"/> of each member.
        /// </summary>
        public List<string> GroupBy { get; set; }

        /// <summary>The columns opening a group: <c>count</c> and the grouping fields; <c>count</c> then <see cref="GroupBy"/> when left out.</summary>
        public List<string> GroupHeader { get; set; }

        /// <summary>
        /// Write the non-position columns of the layout once per distinct combination in
        /// <c>table_templates</c>, and a <c>template</c> index in each entry instead.
        /// </summary>
        public bool Templates { get; set; }

        /// <summary><c>none</c>, or <c>screen</c>: one list per 256-pixel-wide screen and a pointer table.</summary>
        public string Split { get; set; } = "none";

        /// <summary>Write constants (type ids, value numbers, column positions).</summary>
        public bool EmitConstants { get; set; } = true;

        /// <summary>
        /// The pointer table this list belongs to: every entity file of the folder naming
        /// the same table gets one entry, in <see cref="PointerIndex"/> order.
        /// </summary>
        public string PointerTable { get; set; }

        public int PointerIndex { get; set; }

        internal static bool IsBuiltIn(string name)
        {
            return name == Type || name == X || name == Y || name == Count || name == Groups || name == Template;
        }
    }
}
