using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using WinASM65.Graphics.Assets;

namespace WinASM65.Graphics.Export
{
    /// <summary>
    /// Lays out an <see cref="EntityAsset"/> as the asset's <see cref="EntityExport"/>
    /// asks, and writes it as an <c>.asm</c> source of tables and constants.
    ///
    /// <para>
    /// The same build checks the asset (a value wider than its column, a symbol in a
    /// column that spans two bytes…), so what validates exports, and the size the
    /// editor shows is the size the source assembles to.
    /// </para>
    /// </summary>
    public static class EntityExporter
    {
        private static readonly Regex Identifier = new Regex(@"^[A-Za-z_@.][A-Za-z0-9_@.]*$", RegexOptions.CultureInvariant);

        /// <summary>The <c>.entities.asm</c> source of an asset; an asset with errors throws.</summary>
        public static string Source(EntityAsset asset, string sourceName)
        {
            AssetValidator check = new AssetValidator(sourceName);
            EntityLayout layout = Build(asset, check);
            if (AssetDiagnostic.AnyErrors(check.Diagnostics))
                throw new InvalidOperationException(string.Join("; ", check.Diagnostics.Select(d => d.ToString())));
            return Write(layout, sourceName);
        }

        /// <summary>Bytes the export takes, and bytes with one byte (or two) per column, for the editor's readout.</summary>
        public static EntityLayout Measure(EntityAsset asset, string file, List<AssetDiagnostic> diagnostics)
        {
            AssetValidator check = new AssetValidator(file);
            EntityLayout layout = Build(asset, check);
            diagnostics.AddRange(check.Diagnostics);
            return layout;
        }

        /// <summary>The pointer table over several entity lists: <c>name_lo</c> and <c>name_hi</c>.</summary>
        public static string PointerSource(string table, IList<string> labels, string sourceName)
        {
            AsmWriter asm = new AsmWriter(sourceName);
            asm.Blank();
            asm.Label(table + "_lo");
            asm.Directive(".lobytes", labels);
            asm.Label(table + "_hi");
            asm.Directive(".hibytes", labels);
            asm.Blank();
            asm.Constant(table.ToUpperInvariant() + "_COUNT", labels.Count);
            return asm.ToString();
        }

        /// <summary>The label of an asset's list.</summary>
        public static string TableName(EntityAsset asset)
        {
            return string.IsNullOrWhiteSpace(asset.Export.Table)
                ? AsmNames.Label(asset.Prefix, AsmNames.Snake(asset.Name) + "_entities")
                : asset.Export.Table;
        }

        #region Build

        internal static EntityLayout Build(EntityAsset asset, AssetValidator check)
        {
            EntityExport export = asset.Export;
            EntityLayout layout = new EntityLayout { Table = TableName(asset), Asset = asset };

            if (export.Grid <= 0)
                check.Error("$.export.grid", "the grid is at least 1 pixel");
            if (export.Order != "none" && export.Order != "x" && export.Order != "y")
                check.Error("$.export.order", "order is none, x or y");
            if (export.Position != "absolute" && export.Position != "delta")
                check.Error("$.export.position", "position is absolute or delta");
            if (export.Position == "delta" && export.Order == "none")
                check.Error("$.export.position", "delta positions need an order (x or y): the gap is along that axis");
            if (export.Split != "none" && export.Split != "screen")
                check.Error("$.export.split", "split is none or screen");
            if (export.Terminator.HasValue)
                check.Range("$.export.terminator", export.Terminator.Value, 0, 255, "terminator byte");
            check.Range("$.export.typeBits", export.TypeBits, 1, 16, "type width");
            check.Range("$.export.xBits", export.XBits, 1, 16, "x width");
            check.Range("$.export.yBits", export.YBits, 1, 16, "y width");
            if (export.Layout == null || export.Layout.Count == 0)
                check.Error("$.export.layout", "the layout names at least one column");
            if (AssetDiagnostic.AnyErrors(check.Diagnostics))
                return layout;

            foreach (string column in export.Layout)
                KnownColumn(asset, check, "$.export.layout", column, false);
            foreach (string column in export.Header ?? new List<string>())
            {
                if (column != EntityExport.Count && column != EntityExport.Groups)
                    check.Error("$.export.header", "a header column is count or groups, not '" + column + "'");
            }
            List<string> groupBy = export.GroupBy ?? new List<string>();
            foreach (string column in groupBy)
                KnownColumn(asset, check, "$.export.groupBy", column, false);
            List<string> groupHeader = export.GroupHeader ?? (groupBy.Count > 0 ? new List<string> { EntityExport.Count }.Concat(groupBy).ToList() : new List<string>());
            foreach (string column in groupHeader)
            {
                if (column != EntityExport.Count && !groupBy.Contains(column))
                    check.Error("$.export.groupHeader", "a group opens with count and the grouping columns, not '" + column + "'");
            }
            if (AssetDiagnostic.AnyErrors(check.Diagnostics))
                return layout;

            // Resolve every entity's columns.
            List<Placed> placed = new List<Placed>();
            for (int e = 0; e < asset.Entities.Count; e++)
            {
                EntityInstance entity = asset.Entities[e];
                string at = "$.entities[" + e + "]";
                Placed p = new Placed { Index = e, At = at };
                EntityType type = asset.TypeNamed(entity.Type);
                p.Values[EntityExport.Type] = TypeOperand(asset, type, check, at + ".type");
                int x = entity.X, y = entity.Y;
                if (export.Split == "screen")
                {
                    p.Screen = x / 256;
                    x %= 256;
                }
                if (x % export.Grid != 0 || y % export.Grid != 0)
                    check.Error(at, "position " + entity.X + "," + entity.Y + " is not on the " + export.Grid + "-pixel grid");
                p.X = x / export.Grid;
                p.Y = y / export.Grid;
                foreach (EntityField field in asset.Fields)
                    p.Values[field.Name] = FieldOperand(asset, field, type, entity, check, at + ".values." + field.Name);
                placed.Add(p);
            }
            if (AssetDiagnostic.AnyErrors(check.Diagnostics))
                return layout;

            // Templates: the non-position columns, once per combination.
            List<string> entryColumns = new List<string>(export.Layout);
            if (export.Templates)
            {
                layout.TemplateColumns = export.Layout.Where(c => c != EntityExport.X && c != EntityExport.Y && c != EntityExport.Template).ToList();
                if (layout.TemplateColumns.Count == 0)
                {
                    check.Error("$.export.templates", "templates need a column other than x and y in the layout");
                    return layout;
                }
                Dictionary<string, int> keys = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (Placed p in placed)
                {
                    string key = string.Join("|", layout.TemplateColumns.Select(c => p.Values[c].ToString()));
                    if (!keys.TryGetValue(key, out int index))
                    {
                        index = keys.Count;
                        keys[key] = index;
                        layout.Templates.Add(p);
                    }
                    p.Values[EntityExport.Template] = Operand.Of(index);
                }
                layout.TemplateBits = Math.Max(1, (int)Math.Ceiling(Math.Log(Math.Max(2, keys.Count), 2)));
                int first = entryColumns.FindIndex(c => layout.TemplateColumns.Contains(c));
                entryColumns.RemoveAll(c => layout.TemplateColumns.Contains(c));
                if (!entryColumns.Contains(EntityExport.Template))
                    entryColumns.Insert(Math.Min(first < 0 ? 0 : first, entryColumns.Count), EntityExport.Template);
            }
            else if (entryColumns.Contains(EntityExport.Template))
            {
                check.Error("$.export.layout", "the template column needs templates: true");
                return layout;
            }
            layout.EntryColumns = entryColumns;
            layout.GroupHeader = groupHeader;

            // Lists: one, or one per screen.
            int screens = export.Split == "screen" ? (placed.Count == 0 ? 1 : placed.Max(p => p.Screen) + 1) : 1;
            for (int s = 0; s < screens; s++)
            {
                List<Placed> members = placed.Where(p => p.Screen == s).ToList();
                if (export.Order == "x")
                    members = members.OrderBy(p => p.X).ThenBy(p => p.Index).ToList();
                else if (export.Order == "y")
                    members = members.OrderBy(p => p.Y).ThenBy(p => p.Index).ToList();

                List<List<Placed>> records = new List<List<Placed>>();
                if (groupBy.Count > 0)
                {
                    Dictionary<string, List<Placed>> groups = new Dictionary<string, List<Placed>>(StringComparer.Ordinal);
                    foreach (Placed p in members)
                    {
                        string key = string.Join("|", groupBy.Select(c => ColumnOperand(p, c).ToString()));
                        if (!groups.TryGetValue(key, out List<Placed> group))
                        {
                            group = new List<Placed>();
                            groups[key] = group;
                            records.Add(group);
                        }
                        group.Add(p);
                    }
                }
                else
                {
                    records.AddRange(members.Select(p => new List<Placed> { p }));
                }

                // Positions are set in writing order, so a delta is the gap to the entity written before.
                int previous = 0;
                foreach (Placed p in records.SelectMany(r => r))
                {
                    p.OutX = p.X;
                    p.OutY = p.Y;
                    if (export.Position == "delta")
                    {
                        int coordinate = export.Order == "x" ? p.X : p.Y;
                        if (export.Order == "x")
                            p.OutX = coordinate - previous;
                        else
                            p.OutY = coordinate - previous;
                        previous = coordinate;
                    }
                }

                EntityList list = new EntityList { Label = screens > 1 || export.Split == "screen" ? layout.Table + "_s" + s : layout.Table };
                foreach (string column in export.Header ?? new List<string>())
                {
                    int value = column == EntityExport.Count ? members.Count : records.Count;
                    list.Rows.Add(Pack(new[] { column }, c => Operand.Of(value), c => 8, check, "$.export.header", column + " " + value));
                }
                foreach (List<Placed> record in records)
                {
                    if (groupBy.Count > 0)
                    {
                        int size = record.Count;
                        list.Rows.Add(Pack(groupHeader, c => c == EntityExport.Count ? Operand.Of(size) : ColumnOperand(record[0], c),
                            c => c == EntityExport.Count ? 8 : layout.Bits(c), check, record[0].At, "group of " + size));
                    }
                    foreach (Placed p in record)
                    {
                        Placed entity = p;
                        list.Rows.Add(Pack(entryColumns, c => ColumnOperand(entity, c), layout.Bits, check, entity.At, null));
                    }
                }
                if (export.Terminator.HasValue)
                    list.Rows.Add(Pack(new[] { "end" }, c => Operand.Of(export.Terminator.Value), c => 8, check, "$.export.terminator", "end"));
                layout.Lists.Add(list);
            }

            foreach (Placed t in layout.Templates)
            {
                Placed template = t;
                layout.TemplateRows.Add(Pack(layout.TemplateColumns, c => template.Values[c], layout.Bits, check, template.At, null));
            }
            layout.EntityCount = placed.Count;
            return layout;
        }

        private static void KnownColumn(EntityAsset asset, AssetValidator check, string at, string column, bool headerOnly)
        {
            if (column == EntityExport.Type || column == EntityExport.X || column == EntityExport.Y || column == EntityExport.Template)
                return;
            if (asset.FieldNamed(column) == null)
                check.Error(at, "unknown column '" + column + "' (type, x, y, template or a field)");
        }

        private static Operand ColumnOperand(Placed p, string column)
        {
            if (column == EntityExport.X)
                return Operand.Of(p.OutX ?? p.X);
            if (column == EntityExport.Y)
                return Operand.Of(p.OutY ?? p.Y);
            return p.Values[column];
        }

        private static Operand TypeOperand(EntityAsset asset, EntityType type, AssetValidator check, string at)
        {
            if (type == null)
                return Operand.Of(0);
            if (!type.Id.HasValue || type.Id.Value.ValueKind == JsonValueKind.Null)
                return Operand.Of(asset.Types.IndexOf(type));
            return Literal(type.Id.Value, check, at.Replace(".type", "") + " (type " + type.Name + " id)");
        }

        private static Operand FieldOperand(EntityAsset asset, EntityField field, EntityType type, EntityInstance entity, AssetValidator check, string at)
        {
            JsonElement value;
            if (entity.Values != null && entity.Values.TryGetValue(field.Name, out value))
                return Value(field, value, check, at);
            if (type != null && type.Defaults != null && type.Defaults.TryGetValue(field.Name, out value))
                return Value(field, value, check, "$.types[" + asset.Types.IndexOf(type) + "].defaults." + field.Name);
            if (field.Default.HasValue)
                return Value(field, field.Default.Value, check, "$.fields[" + asset.Fields.IndexOf(field) + "].default");
            return Operand.Of(0);
        }

        // A field value: a number, a value name of the field, or a symbol.
        private static Operand Value(EntityField field, JsonElement value, AssetValidator check, string at)
        {
            if (value.ValueKind == JsonValueKind.String && field.Values != null)
            {
                int index = field.Values.FindIndex(v => v != null && v.Name == value.GetString());
                if (index >= 0)
                {
                    EntityValue named = field.Values[index];
                    return named.Value.HasValue && named.Value.Value.ValueKind != JsonValueKind.Null
                        ? Literal(named.Value.Value, check, at)
                        : Operand.Of(index);
                }
            }
            return Literal(value, check, at);
        }

        private static Operand Literal(JsonElement value, AssetValidator check, string at)
        {
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number))
                return Operand.Of(number);
            if (value.ValueKind == JsonValueKind.String)
            {
                string text = value.GetString().Trim();
                if (TryNumber(text, out number))
                    return Operand.Of(number);
                if (Identifier.IsMatch(text))
                    return Operand.Symbol(text);
            }
            check.Error(at, "a value is a number, a value name or a symbol, not " + value.GetRawText());
            return Operand.Of(0);
        }

        private static bool TryNumber(string text, out int number)
        {
            if (text.StartsWith("$", StringComparison.Ordinal))
                return int.TryParse(text.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out number);
            if (text.StartsWith("%", StringComparison.Ordinal))
            {
                number = 0;
                foreach (char c in text.Substring(1))
                {
                    if (c != '0' && c != '1')
                        return false;
                    number = number * 2 + (c - '0');
                }
                return text.Length > 1;
            }
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
        }

        /// <summary>
        /// Packs columns MSB first into whole bytes. A number must fit its width; a
        /// symbol must sit inside one byte, where it is masked and shifted by the assembler.
        /// </summary>
        private static Row Pack(IEnumerable<string> columns, Func<string, Operand> operand, Func<string, int> bits, AssetValidator check, string at, string comment)
        {
            List<string> list = columns.ToList();
            int total = list.Sum(bits);
            int size = (total + 7) / 8;
            int[] numbers = new int[size];
            List<string>[] terms = new List<string>[size];
            int offset = 0;
            List<string> described = new List<string>();
            foreach (string column in list)
            {
                int width = bits(column);
                Operand value = operand(column);
                described.Add(column + "=" + value);
                if (value.IsSymbol)
                {
                    int firstByte = offset / 8, lastByte = (offset + width - 1) / 8;
                    if (firstByte != lastByte)
                    {
                        check.Error(at, "column " + column + " holds the symbol " + value.Name + " but spans two bytes; give it a width and place that stay inside one byte, or a number");
                    }
                    else
                    {
                        int shift = 8 - (offset % 8) - width;
                        int mask = (1 << width) - 1;
                        string term = width == 8 ? value.Name : shift == 0 ? "(" + value.Name + " & " + mask + ")" : "((" + value.Name + " & " + mask + ") << " + shift + ")";
                        (terms[firstByte] ?? (terms[firstByte] = new List<string>())).Add(term);
                    }
                }
                else
                {
                    if (value.Number < 0 || value.Number >= (1 << width))
                        check.Error(at, "column " + column + " is " + value.Number + ", which does not fit " + width + " bits (0.." + ((1 << width) - 1) + ")");
                    for (int b = 0; b < width; b++)
                    {
                        int bit = (value.Number >> (width - 1 - b)) & 1;
                        int position = offset + b;
                        if (bit != 0)
                            numbers[position / 8] |= 1 << (7 - position % 8);
                    }
                }
                offset += width;
            }

            Row row = new Row { Comment = comment ?? string.Join(" ", described) };
            for (int i = 0; i < size; i++)
            {
                if (terms[i] == null)
                    row.Bytes.Add(AsmWriter.Hex(numbers[i]));
                else if (numbers[i] == 0)
                    row.Bytes.Add(string.Join(" | ", terms[i]));
                else
                    row.Bytes.Add(AsmWriter.Hex(numbers[i]) + " | " + string.Join(" | ", terms[i]));
            }
            return row;
        }

        #endregion

        #region Writing

        private static string Write(EntityLayout layout, string sourceName)
        {
            EntityAsset asset = layout.Asset;
            AsmWriter asm = new AsmWriter(sourceName);
            asm.Comment(layout.Describe());
            asm.Comment(layout.EntityCount + " entities, " + layout.Size + " bytes (" + layout.UnpackedSize + " with one byte per column)");

            if (layout.Lists.Count > 1 || asset.Export.Split == "screen")
            {
                asm.Blank();
                asm.Label(layout.Table + "_lo");
                asm.Directive(".lobytes", layout.Lists.Select(l => l.Label));
                asm.Label(layout.Table + "_hi");
                asm.Directive(".hibytes", layout.Lists.Select(l => l.Label));
            }
            foreach (EntityList list in layout.Lists)
            {
                asm.Blank();
                asm.Label(list.Label);
                foreach (Row row in list.Rows)
                    asm.Directive(".byte", row.Bytes, row.Comment);
            }
            if (layout.TemplateRows.Count > 0)
            {
                asm.Blank();
                asm.Label(layout.Table + "_templates");
                foreach (Row row in layout.TemplateRows)
                    asm.Directive(".byte", row.Bytes, row.Comment);
            }

            if (asset.Export.EmitConstants)
            {
                string table = layout.Table.ToUpperInvariant();
                asm.Blank();
                for (int t = 0; t < asset.Types.Count; t++)
                {
                    EntityType type = asset.Types[t];
                    int? id = !type.Id.HasValue || type.Id.Value.ValueKind == JsonValueKind.Null ? t : NumberOf(type.Id.Value);
                    if (id.HasValue)
                        asm.Constant(AsmNames.Constant(asset.Prefix, "type_" + AsmNames.Snake(type.Name)), id.Value);
                }
                foreach (EntityField field in asset.Fields)
                {
                    for (int v = 0; v < (field.Values == null ? 0 : field.Values.Count); v++)
                    {
                        EntityValue value = field.Values[v];
                        int? number = !value.Value.HasValue || value.Value.Value.ValueKind == JsonValueKind.Null ? v : NumberOf(value.Value.Value);
                        if (number.HasValue)
                            asm.Constant(AsmNames.Constant(asset.Prefix, AsmNames.Snake(field.Name) + "_" + AsmNames.Snake(value.Name)), number.Value);
                    }
                }
                asm.Constant(table + "_COUNT", layout.EntityCount);
                asm.Constant(table + "_ENTRY_SIZE", layout.EntrySize);
                WriteColumns(asm, table, layout.EntryColumns, layout.Bits);
                if (layout.TemplateRows.Count > 0)
                {
                    asm.Constant(table + "_TEMPLATE_COUNT", layout.TemplateRows.Count);
                    asm.Constant(table + "_TEMPLATE_SIZE", (layout.TemplateColumns.Sum(layout.Bits) + 7) / 8);
                    WriteColumns(asm, table + "_TEMPLATE", layout.TemplateColumns, layout.Bits);
                }
            }
            return asm.ToString();
        }

        // Where each column sits: its byte in the entry, the shift to bring it down, its mask.
        private static void WriteColumns(AsmWriter asm, string prefix, IList<string> columns, Func<string, int> bits)
        {
            int offset = 0;
            foreach (string column in columns)
            {
                int width = bits(column);
                if (offset / 8 == (offset + width - 1) / 8)
                {
                    string name = prefix + "_" + AsmNames.Snake(column).ToUpperInvariant();
                    asm.Constant(name + "_BYTE", offset / 8);
                    asm.Constant(name + "_SHIFT", 8 - offset % 8 - width);
                    asm.Constant(name + "_MASK", (1 << width) - 1);
                }
                offset += width;
            }
        }

        private static int? NumberOf(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number))
                return number;
            if (value.ValueKind == JsonValueKind.String && TryNumber(value.GetString().Trim(), out number))
                return number;
            return null;
        }

        #endregion

        #region Model

        private sealed class Placed
        {
            public int Index;
            public string At;
            public int Screen;
            public int X, Y;
            public int? OutX, OutY;
            public readonly Dictionary<string, Operand> Values = new Dictionary<string, Operand>(StringComparer.Ordinal);
        }

        internal sealed class Row
        {
            public readonly List<string> Bytes = new List<string>();
            public string Comment;
        }

        internal sealed class EntityList
        {
            public string Label;
            public readonly List<Row> Rows = new List<Row>();
        }

        #endregion
    }

    /// <summary>A number, or the name of a symbol the game defines.</summary>
    internal struct Operand
    {
        public int Number;
        public string Name;

        public bool IsSymbol { get { return Name != null; } }

        public static Operand Of(int number)
        {
            return new Operand { Number = number };
        }

        public static Operand Symbol(string name)
        {
            return new Operand { Name = name };
        }

        public override string ToString()
        {
            return Name ?? Number.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>An asset laid out for export: its lists, templates and sizes.</summary>
    public sealed class EntityLayout
    {
        internal EntityAsset Asset;
        internal string Table;
        internal List<string> EntryColumns = new List<string>();
        internal List<string> TemplateColumns = new List<string>();
        internal List<string> GroupHeader = new List<string>();
        internal int TemplateBits = 1;
        internal readonly List<EntityExporter.EntityList> Lists = new List<EntityExporter.EntityList>();
        internal readonly List<EntityExporter.Row> TemplateRows = new List<EntityExporter.Row>();
        internal readonly List<object> Templates = new List<object>();

        public int EntityCount { get; internal set; }

        /// <summary>Bytes the tables take: every list, plus the templates.</summary>
        public int Size
        {
            get { return Lists.Sum(l => l.Rows.Sum(r => r.Bytes.Count)) + TemplateRows.Sum(r => r.Bytes.Count) + (Lists.Count > 1 || Asset.Export.Split == "screen" ? 2 * Lists.Count : 0); }
        }

        /// <summary>Bytes with every column of the layout in whole bytes and no grouping or templates.</summary>
        public int UnpackedSize
        {
            get
            {
                int perEntity = Asset.Export.Layout.Where(c => c != EntityExport.Template).Sum(c => (RawBits(c) + 7) / 8);
                return EntityCount * perEntity + (Asset.Export.Header == null ? 0 : Asset.Export.Header.Count) + (Asset.Export.Terminator.HasValue ? 1 : 0);
            }
        }

        public int EntrySize
        {
            get { return (EntryColumns.Sum(Bits) + 7) / 8; }
        }

        internal int Bits(string column)
        {
            if (column == EntityExport.Template)
                return TemplateBits;
            return RawBits(column);
        }

        private int RawBits(string column)
        {
            EntityExport export = Asset.Export;
            switch (column)
            {
                case EntityExport.Type: return export.TypeBits;
                case EntityExport.X: return export.XBits;
                case EntityExport.Y: return export.YBits;
                case EntityExport.Count: return 8;
                case EntityExport.Groups: return 8;
                default:
                    EntityField field = Asset.FieldNamed(column);
                    return field == null ? 8 : field.Bits;
            }
        }

        /// <summary>One line describing the byte layout, written at the top of the source.</summary>
        public string Describe()
        {
            EntityExport export = Asset.Export;
            StringBuilder text = new StringBuilder();
            if (export.Header != null && export.Header.Count > 0)
                text.Append("header: ").Append(string.Join(", ", export.Header)).Append("; ");
            if (export.GroupBy != null && export.GroupBy.Count > 0)
                text.Append("per group: ").Append(Columns(GroupHeader)).Append(", then per entity: ");
            else
                text.Append("per entity: ");
            text.Append(Columns(EntryColumns)).Append(" = ").Append(EntrySize).Append(EntrySize == 1 ? " byte" : " bytes");
            if (TemplateColumns.Count > 0 && TemplateRows.Count > 0)
                text.Append("; template: ").Append(Columns(TemplateColumns));
            if (export.Grid > 1)
                text.Append("; positions in ").Append(export.Grid).Append("-pixel units");
            if (export.Position == "delta")
                text.Append("; ").Append(export.Order).Append(" as the gap from the previous entity");
            if (export.Terminator.HasValue)
                text.Append("; ends with ").Append(AsmWriter.Hex(export.Terminator.Value));
            return text.ToString();
        }

        private string Columns(IEnumerable<string> columns)
        {
            return string.Join(" ", columns.Select(c => c + "(" + (c == EntityExport.Count ? 8 : Bits(c)) + ")"));
        }
    }
}
