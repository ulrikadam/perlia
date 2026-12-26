// Workbooks (.xlsx): reads them as text, writes new ones from tables, and changes cells of one without touching the rest
// of the file. Excel works every formula out again when it opens a file. The usual ones are also worked out here, so that
// their results can be shown to the user and to the model before that.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace Perlia
{
    static class Excel
    {
        const string Types = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
        const int LastRow = 1048576, LastColumn = 16384, MostCells = 250000;  // the last for a file to change
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        // What a cell with an error holds, such as #DIV/0!. Thrown while a formula is worked out.
        sealed class Fault : Exception { public Fault(string text) : base(text) { } }

        // A formula that only Excel can work out.
        sealed class Unknown : Exception { }

        // Rows and columns count from 1. The value is a double, a string, a bool, a Fault, or null.
        sealed class Cell
        {
            public int Row, Column, Style, Group = -1;  // Group: of cells that share one formula
            public object Value;
            public string Formula, Range;  // Range: the cells it was written for, if more than one
            public bool Odd;               // a formula of a kind that is not worked out here
            public Formula Parsed;
            public bool? Stale;            // whether its value must be worked out again
            public bool Running, Lost;     // Lost: its value is not known until Excel opens the file
        }

        sealed class Sheet
        {
            public string Name;
            public PackagePart Part;
            public bool Hidden;
            public readonly Dictionary<long, Cell> Cells = new Dictionary<long, Cell>();
            public int Rows, Columns;  // the last ones in use

            public Cell At(int row, int column) { Cell cell; return Cells.TryGetValue((long)row * LastColumn + column, out cell) ? cell : null; }

            public void Add(Cell cell)
            {
                Cells[(long)cell.Row * LastColumn + cell.Column] = cell;
                Rows = Math.Max(Rows, cell.Row);
                Columns = Math.Max(Columns, cell.Column);
            }
        }

        // How a cell shows a number.
        sealed class Format { public string Before = "", After = ""; public int Decimals = -1, Digits = 1; public bool Percent, Day, Hour, Length, Seconds; }

        // A range that Excel treats as a table, whose columns have names in formulas.
        sealed class Grid
        {
            public string Name;
            public PackagePart Part;
            public Sheet Sheet;
            public int Top, Left, Bottom, Right, Head = 1, Totals;  // Head and Totals: rows of titles and of totals
            public List<string> Columns;
            public string Range { get { return Excel.Name(Top, Left) + ":" + Excel.Name(Bottom, Right); } }
        }

        sealed class Book
        {
            public PackagePart Part;
            public XDocument Root;
            public List<Sheet> Sheets = new List<Sheet>();
            public List<string> Texts = new List<string>();
            public List<Format> Formats = new List<Format>();  // of each style
            public bool From1904;  // where its days start
            public Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);  // with their formulas
            public List<Grid> Grids = new List<Grid>();
        }

        // ---- Opening ----

        static Book Open(PackagePart part)
        {
            var book = new Book { Part = part, Root = Office.Load(part) };
            var strings = Office.Linked(part, "sharedStrings");
            if (strings != null)
                using (var stream = strings.GetStream(FileMode.Open, FileAccess.Read))
                using (var xml = XmlReader.Create(stream, Office.Safe))
                    while (xml.Read())
                        if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "si") book.Texts.Add(Rich(xml));
            var styles = Office.Linked(part, "styles");
            if (styles != null)
            {
                var root = Office.Load(styles).Root;
                var codes = Office.All(root, "numFmts").Elements().ToDictionary(f => Office.Of(f, "numFmtId") ?? "", f => Office.Of(f, "formatCode") ?? "");
                foreach (var style in Office.All(root, "cellXfs").Elements().Where(e => e.Name.LocalName == "xf"))
                {
                    string id = Office.Of(style, "numFmtId") ?? "0", code;
                    if (!codes.TryGetValue(id, out code)) usual.TryGetValue(int.Parse(id, Invariant), out code);
                    book.Formats.Add(FormatOf(code ?? ""));
                }
            }
            var first = Office.All(book.Root, "workbookPr").FirstOrDefault();
            var from = first == null ? null : Office.Of(first, "date1904");
            book.From1904 = from == "1" || from == "true";
            foreach (var name in Office.All(book.Root, "definedName"))
            {
                // One that only a sheet knows may have another meaning in the others.
                var key = Office.Of(name, "name") ?? "";
                book.Names[key] = book.Names.ContainsKey(key) || Office.Of(name, "localSheetId") != null ? null : name.Value;
            }
            foreach (var sheet in Office.All(book.Root, "sheet"))
            {
                var link = part.GetRelationship(Office.Of(sheet, "id"));
                // Sheets that are only a chart, and those of the old macros, have no cells to read.
                if (!link.RelationshipType.EndsWith("/worksheet", StringComparison.Ordinal)) continue;
                book.Sheets.Add(new Sheet { Name = Office.Of(sheet, "name") ?? "", Hidden = (Office.Of(sheet, "state") ?? "visible") != "visible", Part = part.Package.GetPart(PackUriHelper.ResolvePartUri(part.Uri, link.TargetUri)) });
            }
            foreach (var sheet in book.Sheets)
                foreach (var link in sheet.Part.GetRelationships().Where(r => r.RelationshipType.EndsWith("/table", StringComparison.Ordinal)))
                {
                    var grid = new Grid { Sheet = sheet, Part = part.Package.GetPart(PackUriHelper.ResolvePartUri(sheet.Part.Uri, link.TargetUri)) };
                    var root = Office.Load(grid.Part).Root;
                    var ends = (Office.Of(root, "ref") ?? "").Split(':');
                    if (!Place(ends[0], out grid.Top, out grid.Left) || !Place(ends[ends.Length - 1], out grid.Bottom, out grid.Right)) continue;
                    grid.Name = Office.Of(root, "displayName") ?? "";
                    grid.Head = Office.Of(root, "headerRowCount") == "0" ? 0 : 1;
                    grid.Totals = int.Parse(Office.Of(root, "totalsRowCount") ?? "0", Invariant);
                    grid.Columns = Office.All(root, "tableColumn").Select(c => Escaped(Office.Of(c, "name") ?? "")).ToList();
                    book.Grids.Add(grid);
                }
            return book;
        }

        // The text of the element where the reader is, without what only tells how to pronounce it.
        static string Rich(XmlReader xml)
        {
            var text = new StringBuilder();
            int depth = xml.Depth;
            if (!xml.IsEmptyElement)
                for (xml.Read(); xml.Depth > depth; )
                {
                    if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "rPh") xml.Skip();
                    else if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "t") text.Append(xml.ReadElementContentAsString());
                    else xml.Read();
                }
            return Escaped(text.ToString());
        }

        static string Escaped(string text) { return Regex.Replace(text, "_x([0-9A-Fa-f]{4})_", m => ((char)int.Parse(m.Groups[1].Value, NumberStyles.HexNumber, Invariant)).ToString()); }

        static IEnumerable<Cell> Read(Book book, Sheet sheet)
        {
            var shared = new Dictionary<int, Cell>();  // the first cell of each shared formula
            using (var stream = sheet.Part.GetStream(FileMode.Open, FileAccess.Read))
            using (var xml = XmlReader.Create(stream, Office.Safe))
            {
                int row = 0, column = 0;
                Cell cell = null;
                string kind = null;
                bool more = xml.Read();
                while (more)
                {
                    if (xml.NodeType == XmlNodeType.Element)
                        switch (xml.LocalName)
                        {
                            case "row":
                                row = xml.GetAttribute("r") == null ? row + 1 : int.Parse(xml.GetAttribute("r"), Invariant);
                                column = 0;
                                break;
                            case "c":
                                int at;
                                if (xml.GetAttribute("r") == null) column++; else Place(xml.GetAttribute("r"), out at, out column);
                                cell = new Cell { Row = row, Column = column, Style = int.Parse(xml.GetAttribute("s") ?? "0", Invariant) };
                                kind = xml.GetAttribute("t");
                                if (!xml.IsEmptyElement) break;
                                yield return cell;
                                cell = null;
                                break;
                            case "f":
                                if (cell == null) break;
                                cell.Range = xml.GetAttribute("ref");
                                cell.Odd = xml.GetAttribute("t") == "array" || xml.GetAttribute("t") == "dataTable";
                                if (xml.GetAttribute("t") == "shared") cell.Group = int.Parse(xml.GetAttribute("si") ?? "0", Invariant);
                                cell.Formula = xml.ReadElementContentAsString();
                                Cell first;
                                if (cell.Group < 0) { if (cell.Formula.Length == 0) cell.Odd = true; }
                                else if (cell.Formula.Length > 0) shared[cell.Group] = cell;
                                else if (shared.TryGetValue(cell.Group, out first)) cell.Formula = Shift(first.Formula, row - first.Row, column - first.Column);
                                else cell.Odd = true;
                                more = !xml.EOF;
                                continue;
                            case "v":
                                if (cell == null) break;
                                cell.Value = ValueOf(book, kind, xml.ReadElementContentAsString());
                                more = !xml.EOF;
                                continue;
                            case "is":
                                if (cell != null) cell.Value = Rich(xml);
                                break;
                        }
                    else if (xml.NodeType == XmlNodeType.EndElement && xml.LocalName == "c" && cell != null)
                    {
                        yield return cell;
                        cell = null;
                    }
                    else if (xml.NodeType == XmlNodeType.EndElement && xml.LocalName == "sheetData") yield break;
                    more = xml.Read();
                }
            }
        }

        static object ValueOf(Book book, string kind, string text)
        {
            int index;
            double number;
            switch (kind)
            {
                case "s": return int.TryParse(text, NumberStyles.Integer, Invariant, out index) && index >= 0 && index < book.Texts.Count ? book.Texts[index] : null;
                case "b": return text.Trim() == "1" || text.Trim() == "true";
                case "e": return new Fault(text);
                case "str": case "inlineStr": case "d": return text;
                default: return double.TryParse(text, NumberStyles.Float, Invariant, out number) ? (object)number : text.Length > 0 ? text : null;
            }
        }

        // ---- Addresses ----

        static string Letters(int column)
        {
            var name = "";
            for (; column > 0; column = (column - 1) / 26) name = (char)('A' + (column - 1) % 26) + name;
            return name;
        }

        static int Column(string letters) { return letters.ToUpperInvariant().Aggregate(0, (sum, c) => sum * 26 + c - 'A' + 1); }

        static bool Place(string address, out int row, out int column)
        {
            var m = Regex.Match(address, @"^\$?([A-Za-z]{1,3})\$?(\d{1,7})$");
            row = m.Success ? int.Parse(m.Groups[2].Value, Invariant) : 0;
            column = m.Success ? Column(m.Groups[1].Value) : 0;
            return row > 0 && row <= LastRow && column <= LastColumn && m.Success;
        }

        static string Name(int row, int column) { return Letters(column) + row; }

        // Runs something on what is outside of the quotes of a formula.
        static string Outside(string formula, Func<string, string> change)
        {
            return string.Concat(Regex.Split(formula, "(\"(?:[^\"]|\"\")*\"|'(?:[^']|'')*'!)").Select((part, i) => i % 2 == 1 ? part : change(part)));
        }

        const string Address = @"(?<![\p{L}\p{N}_.$])(\$?)([A-Za-z]{1,3})(\$?)(\d{1,7})(?![\p{L}\p{N}_(.!])";

        // The same formula for another cell.
        static string Shift(string formula, int down, int across)
        {
            return Outside(formula, part => Regex.Replace(part, Address, m =>
            {
                int column = Column(m.Groups[2].Value) + (m.Groups[1].Length > 0 ? 0 : across), row = int.Parse(m.Groups[4].Value, Invariant) + (m.Groups[3].Length > 0 ? 0 : down);
                return column < 1 || row < 1 ? "#REF!" : m.Groups[1].Value + Letters(column) + m.Groups[3].Value + row;
            }));
        }

        // A form that is the same for all the cells where a formula was copied.
        static string Pattern(Cell cell)
        {
            return Outside(cell.Formula, part => Regex.Replace(part, Address, m =>
                (m.Groups[1].Length > 0 ? m.Groups[2].Value : "C[" + (Column(m.Groups[2].Value) - cell.Column) + "]") + (m.Groups[3].Length > 0 ? m.Groups[4].Value : "R[" + (int.Parse(m.Groups[4].Value, Invariant) - cell.Row) + "]")));
        }

        // ---- Numbers as they are shown ----

        static readonly Dictionary<int, string> usual = new Dictionary<int, string>
        {
            { 1, "0" }, { 2, "0.00" }, { 3, "#,##0" }, { 4, "#,##0.00" }, { 9, "0%" }, { 10, "0.00%" }, { 14, "yyyy-mm-dd" }, { 15, "d-mmm-yy" }, { 16, "d-mmm" }, { 17, "mmm-yy" },
            { 18, "h:mm" }, { 19, "h:mm:ss" }, { 20, "h:mm" }, { 21, "h:mm:ss" }, { 22, "yyyy-mm-dd h:mm" }, { 37, "#,##0" }, { 38, "#,##0" }, { 39, "#,##0.00" }, { 40, "#,##0.00" },
            { 41, "#,##0" }, { 42, "#,##0" }, { 43, "#,##0.00" }, { 44, "#,##0.00" }, { 45, "mm:ss" }, { 46, "[h]:mm:ss" }, { 47, "mm:ss" }
        };

        static Format FormatOf(string code)
        {
            var format = new Format();
            code = Regex.Match(code, "^(?:\"[^\"]*\"|\\\\.|[^;])*").Value;  // for positive numbers
            code = Regex.Replace(Regex.Replace(code, @"\[\$([^\]-]*)[^\]]*\]", "\"$1\""), @"[_*](\\.|.)", "");
            var bare = Regex.Replace(code, "\"[^\"]*\"|\\\\.", "");
            bool conditions = Regex.IsMatch(bare, @"\[[<>=]");
            format.Seconds = Regex.IsMatch(bare, "[sS]");
            format.Length = Regex.IsMatch(bare, @"\[(h+|m+|s+)\]", RegexOptions.IgnoreCase);
            bare = Regex.Replace(bare, @"\[[^\]]*\]|general", "", RegexOptions.IgnoreCase);
            format.Hour = !format.Length && Regex.IsMatch(bare, "[hHsS]");
            format.Day = !format.Length && (Regex.IsMatch(bare, "[yYdD]") || !format.Hour && Regex.IsMatch(bare, "[mM]"));
            if (format.Day || format.Hour || format.Length) return format;
            code = Regex.Replace(code, @"\[[^\]]*\]", "");
            var digits = Regex.Match(code, @"[#0?](?:[#0?,. ]*[#0?])?");
            // Fractions, powers of ten, thousands left out and formats with conditions keep the plain number.
            if (!digits.Success || conditions || Regex.IsMatch(bare, @"[/eE@]|[#0?],+(?![#0?])")) return format;
            Func<string, string> plain = text => Regex.Replace(text.Replace("\"", ""), @"\\(.)", "$1");
            format.Before = plain(code.Substring(0, digits.Index));
            format.After = plain(code.Substring(digits.Index + digits.Length));
            format.Percent = bare.Contains("%");
            int point = digits.Value.IndexOf('.');
            format.Decimals = point < 0 ? 0 : digits.Length - point - 1;
            format.Digits = Math.Max(1, (point < 0 ? digits.Value : digits.Value.Substring(0, point)).Count(c => c == '0'));  // such as 00000 for a postcode
            return format;
        }

        // Excel counts in fifteen digits.
        static string Plain(double value) { return value.ToString("G15", Lang.Culture); }

        static double Round(double value, int decimals)
        {
            if (Math.Abs(value) > 1e13 || decimals > 15) return value;
            if (decimals >= 0) return (double)Math.Round((decimal)value, decimals, MidpointRounding.AwayFromZero);
            double unit = Math.Pow(10, -decimals);
            return Math.Round(value / unit, MidpointRounding.AwayFromZero) * unit;
        }

        static string Show(Book book, Cell cell)
        {
            if (cell.Formula != null && (cell.Value == null || cell.Lost)) return "=" + Spelled(cell.Formula);
            if (cell.Value == null) return "";
            if (cell.Value is bool) return (bool)cell.Value ? "TRUE" : "FALSE";
            var fault = cell.Value as Fault;
            if (fault != null) return fault.Message;
            if (!(cell.Value is double)) return Regex.Replace((string)cell.Value, @"\s+", " ").Trim().Replace("|", "\\|");
            double value = (double)cell.Value;
            var format = cell.Style < book.Formats.Count ? book.Formats[cell.Style] : new Format();
            if (format.Length)
            {
                double seconds = Math.Abs(Math.Round(value * 86400));
                return (value < 0 ? "-" : "") + Math.Floor(seconds / 3600) + ":" + Math.Floor(seconds % 3600 / 60).ToString("00") + (format.Seconds ? ":" + (seconds % 60).ToString("00") : "");
            }
            if ((format.Day || format.Hour) && value >= 0 && value < 2958465)
            {
                // Excel has a 29 February 1900 that did not exist.
                var date = DateTime.FromOADate(Math.Round((book.From1904 ? value + 1462 : value < 60 && format.Day ? value + 1 : value) * 86400) / 86400);
                return date.ToString((format.Day ? "yyyy-MM-dd" : "") + (format.Day && format.Hour ? " " : "") + (format.Hour ? format.Seconds ? "HH:mm:ss" : "HH:mm" : ""), Invariant);
            }
            if (format.Decimals < 0) return Plain(value);
            var text = Round(format.Percent ? value * 100 : value, format.Decimals).ToString(new string('0', format.Digits) + (format.Decimals > 0 ? "." + new string('0', Math.Min(format.Decimals, 15)) : ""), Lang.Culture);
            return ((value < 0 && format.Before.Length > 0 ? "-" + format.Before + text.TrimStart('-') : format.Before + text) + format.After).Trim();
        }

        // ---- As text ----

        const int Longest = 20 << 20, MostFormulas = 60;  // characters, and formulas listed for each sheet

        // Each sheet with the number of its rows, then its formulas.
        public static string Text(PackagePart part)
        {
            const int Gap = 8;
            var book = Open(part);
            var text = new StringBuilder();
            foreach (var sheet in book.Sheets)
            {
                text.Append("\n\n[").Append(sheet.Hidden ? Lang.T("Feuille masquée « {0} »", sheet.Name) : Lang.T("Feuille « {0} »", sheet.Name)).Append("]\n");
                int start = text.Length, row = 0, last = 0, columns = 0;
                var formulas = new List<Cell>();
                bool cut = false;
                foreach (var cell in Read(book, sheet))
                {
                    if (cell.Formula != null && !cell.Odd && (cell.Group < 0 || cell.Range != null) && formulas.Count < 20000) formulas.Add(cell);
                    var shown = Show(book, cell);
                    if (shown.Length == 0) continue;
                    if (text.Length > Longest) { cut = true; break; }
                    if (cell.Row != row)
                    {
                        text.Append(row > 0 ? "\n" : "").Append(cell.Row).Append(": ");
                        last = 0;
                        row = cell.Row;
                        if (cell.Column <= Gap) { text.Append(string.Concat(Enumerable.Repeat("| ", cell.Column - 1))); last = cell.Column; }
                    }
                    else if (cell.Column - last <= Gap) { text.Append(string.Concat(Enumerable.Repeat(" |", cell.Column - last))).Append(' '); last = cell.Column; }
                    if (cell.Column != last) text.Append(last > 0 ? " | … " : "… ").Append(Letters(cell.Column)).Append(": ");
                    last = cell.Column;
                    columns = Math.Max(columns, cell.Column);
                    text.Append(shown);
                }
                if (row == 0) { text.Append(Lang.T("(Feuille vide.)")); continue; }
                text.Insert(start, Lang.T("Colonnes : {0}", string.Join(" | ", Enumerable.Range(1, Math.Min(columns, 40)).Select(Letters))) + (columns > 40 ? " | …" : "") + "\n");
                foreach (var grid in book.Grids.Where(g => g.Sheet == sheet)) text.Append("\n").Append(Lang.T("Tableau Excel « {0} » : {1}", grid.Name, grid.Range));
                if (cut) text.Append("\n").Append(Lang.T("(La suite du classeur est trop longue pour être lue.)"));
                else if (formulas.Count > 0) text.Append("\n").Append(Lang.T("Formules : {0}", string.Join(" ; ", Grouped(formulas))));
                if (cut) break;
            }
            var names = book.Names.Where(n => n.Value != null && !n.Key.StartsWith("_xl", StringComparison.Ordinal)).Take(MostFormulas).Select(n => n.Key + " =" + n.Value).ToList();
            if (names.Count > 0) text.Append("\n\n").Append(Lang.T("Noms utilisés dans les formules : {0}", string.Join(" ; ", names)));
            int charts = part.Package.GetParts().Count(p => p.ContentType.EndsWith("drawingml.chart+xml", StringComparison.Ordinal));
            if (charts > 0) text.Append("\n\n").Append(Lang.T("(Ce classeur contient aussi des graphiques, que tu ne vois pas : {0}.)", charts));
            return book.Sheets.Count > 0 ? text.ToString() : "";
        }

        // A formula copied down or across is told once, with its cells.
        static IEnumerable<string> Grouped(List<Cell> cells)
        {
            var groups = cells.GroupBy(c => Pattern(c)).ToList();
            foreach (var group in groups.Take(MostFormulas))
            {
                var ranges = new List<string>();
                Cell first = null, last = null;
                foreach (var cell in group.OrderBy(c => c.Column).ThenBy(c => c.Row).Concat(new Cell[] { null }))
                {
                    if (first != null && cell != null && cell.Column == last.Column && cell.Row == last.Row + 1 && last.Range == null && cell.Range == null) { last = cell; continue; }
                    if (first != null) ranges.Add(first.Range ?? Name(first.Row, first.Column) + (first == last ? "" : ":" + Name(last.Row, last.Column)));
                    first = last = cell;
                }
                // A total under each column makes many short ranges.
                yield return string.Join(", ", ranges.Take(12)) + (ranges.Count > 12 ? ", …" : "") + " =" + group.OrderBy(c => c.Column).ThenBy(c => c.Row).Select(c => Spelled(c.Formula)).First();
            }
            if (groups.Count > MostFormulas) yield return "…";
        }

        // ---- Formulas ----

        sealed class Area { public Sheet Sheet; public int Top, Left, Bottom, Right; }

        sealed class Formula
        {
            public Func<object> Value;
            public readonly List<Area> Areas = new List<Area>();
            public bool Loose;  // it may use cells that are not in Areas
        }

        // Works formulas out in the way of Excel. Reads the notation of the files: English names, commas and points.
        sealed class Reckoner
        {
            readonly Book book;
            Sheet sheet;
            string text;
            int at, row, names;  // row: of the cell, and names: how many are being read, one inside the other
            long steps;
            Formula formula;
            readonly Dictionary<string, Regex> patterns = new Dictionary<string, Regex>();

            public Reckoner(Book book) { this.book = book; }

            // ---- Reading a formula ----

            // Throws a FormatException if Excel would not accept it, or if it is of a rare kind.
            public Formula Parse(Sheet where, int line, string source)
            {
                sheet = where;
                row = line;
                text = source;
                at = names = 0;
                formula = new Formula();
                formula.Value = Comparison();
                Skip();
                if (at < text.Length) throw new FormatException();
                return formula;
            }

            void Skip() { while (at < text.Length && char.IsWhiteSpace(text[at])) at++; }

            bool Take(string sign)
            {
                Skip();
                if (string.CompareOrdinal(text, at, sign, 0, sign.Length) != 0) return false;
                at += sign.Length;
                return true;
            }

            Match Next(string pattern)
            {
                Regex regex;
                if (!patterns.TryGetValue(pattern, out regex)) patterns[pattern] = regex = new Regex(@"\G(?:" + pattern + ")", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                Skip();
                var m = regex.Match(text, at);
                if (m.Success) at += m.Length;
                return m;
            }

            Func<object> Comparison()
            {
                var left = Joined();
                for (; ; )
                {
                    var sign = new[] { "<>", "<=", ">=", "<", ">", "=" }.FirstOrDefault(Take);
                    if (sign == null) return left;
                    Func<object> a = left, b = Joined();
                    left = () =>
                    {
                        int order = Order(Single(a()), Single(b()));
                        return sign == "=" ? order == 0 : sign == "<>" ? order != 0 : sign == "<" ? order < 0 : sign == ">" ? order > 0 : sign == "<=" ? order <= 0 : order >= 0;
                    };
                }
            }

            Func<object> Joined()
            {
                var left = Sum();
                while (Take("&"))
                {
                    Func<object> a = left, b = Sum();
                    left = () => Words(a()) + Words(b());
                }
                return left;
            }

            Func<object> Sum()
            {
                var left = Product();
                for (; ; )
                {
                    bool plus = Take("+");
                    if (!plus && !Take("-")) return left;
                    Func<object> a = left, b = Product();
                    left = () => Result(plus ? Number(a()) + Number(b()) : Number(a()) - Number(b()));
                }
            }

            Func<object> Product()
            {
                var left = Power();
                for (; ; )
                {
                    bool times = Take("*");
                    if (!times && !Take("/")) return left;
                    Func<object> a = left, b = Power();
                    left = () => Result(times ? Number(a()) * Number(b()) : Divide(Number(a()), Number(b())));
                }
            }

            Func<object> Power()
            {
                var left = Signed();
                while (Take("^"))
                {
                    Func<object> a = left, b = Signed();
                    left = () => Result(Math.Pow(Number(a()), Number(b())));
                }
                return left;
            }

            Func<object> Signed()
            {
                if (Take("+")) return Signed();
                if (Take("-")) { var a = Signed(); return () => -Number(a()); }
                var value = One();
                while (Take("%")) { var a = value; value = () => Number(a()) / 100; }
                return value;
            }

            Func<object> One()
            {
                Match m;
                if (Take("("))
                {
                    var inside = Comparison();
                    if (!Take(")")) throw new FormatException();
                    return inside;
                }
                if ((m = Next("\"((?:[^\"]|\"\")*)\"")).Success) { var words = m.Groups[1].Value.Replace("\"\"", "\""); return () => words; }
                if ((m = Next(@"#(?:N/A|DIV/0!|VALUE!|REF!|NAME\?|NUM!|NULL!)")).Success) { var fault = m.Value; return () => { throw new Fault(fault); }; }

                var other = sheet;
                bool elsewhere = (m = Next(@"(?:'((?:[^']|'')+)'|([\p{L}_][\p{L}\p{N}_.]*))!")).Success;
                if (elsewhere)
                {
                    var name = m.Groups[1].Success ? m.Groups[1].Value.Replace("''", "'") : m.Groups[2].Value;
                    other = book.Sheets.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (other == null) throw new FormatException();
                }
                const string End = @"(?![\p{L}\p{N}_(.!])";
                if ((m = Next(@"\$?([A-Z]{1,3})\$?(\d{1,7})(?::\$?([A-Z]{1,3})\$?(\d{1,7}))?" + End)).Success)
                {
                    int row = int.Parse(m.Groups[2].Value, Invariant), column = Column(m.Groups[1].Value);
                    return Cells(other, row, column, m.Groups[4].Success ? int.Parse(m.Groups[4].Value, Invariant) : row, m.Groups[3].Success ? Column(m.Groups[3].Value) : column);
                }
                if ((m = Next(@"\$?([A-Z]{1,3}):\$?([A-Z]{1,3})" + End)).Success) return Cells(other, 1, Column(m.Groups[1].Value), LastRow, Column(m.Groups[2].Value));
                if ((m = Next(@"\$?(\d{1,7}):\$?(\d{1,7})" + End)).Success) return Cells(other, int.Parse(m.Groups[1].Value, Invariant), 1, int.Parse(m.Groups[2].Value, Invariant), LastColumn);
                if (elsewhere) throw new FormatException();

                if ((m = Next(@"(?:\d+\.?\d*|\.\d+)(?:E[+-]?\d+)?" + End)).Success) { double number = double.Parse(m.Value, NumberStyles.Float, Invariant); return () => number; }
                if ((m = Next(@"([\p{L}_][\p{L}\p{N}_.]*)\s*\(")).Success)
                {
                    var name = Spelled(m.Groups[1].Value).ToUpperInvariant();
                    var given = new List<Func<object>>();
                    if (!Take(")"))
                        do
                        {
                            Skip();
                            bool empty = at < text.Length && (text[at] == ',' || text[at] == ')');
                            given.Add(empty ? () => null : Comparison());
                        }
                        while (Take(",") || !Take(")") && Fail());
                    if (!Fits(name, given.Count)) throw new FormatException();
                    return () => Call(name, given);
                }
                if ((m = Next("(TRUE|FALSE)" + End)).Success) { bool yes = m.Value.Equals("TRUE", StringComparison.OrdinalIgnoreCase); return () => yes; }
                if ((m = Next(@"([\p{L}_][\p{L}\p{N}_.]*)?\[")).Success) return Titled(m.Groups[1].Value);
                m = Next(@"[\p{L}_][\p{L}\p{N}_.]*" + End);
                var grid = book.Grids.FirstOrDefault(g => m.Success && g.Name.Equals(m.Value, StringComparison.OrdinalIgnoreCase));
                if (grid != null) return Cells(grid.Sheet, grid.Top + grid.Head, grid.Left, grid.Bottom - grid.Totals, grid.Right);
                string meaning;
                if (!m.Success || !book.Names.TryGetValue(m.Value, out meaning)) throw new FormatException();
                return Named(meaning) ?? Loose();
            }

            Func<object> Loose()
            {
                formula.Loose = true;
                return () => { throw new Unknown(); };
            }

            // What a name stands for. Null if it depends on the cell that uses it, or if it is of a rare kind.
            Func<object> Named(string meaning)
            {
                bool moves = false;
                if (meaning == null || names > 9) return null;
                Outside(meaning, part => { moves |= Regex.Matches(part, Address).Cast<Match>().Any(a => a.Groups[1].Length == 0 || a.Groups[3].Length == 0); return part; });
                if (moves) return null;
                var outer = text;
                int back = at;
                text = meaning;
                at = 0;
                names++;
                Func<object> value = null;
                try
                {
                    value = Comparison();
                    Skip();
                    if (at < text.Length) value = null;
                }
                catch (FormatException) { }
                names--;
                text = outer;
                at = back;
                return value;
            }

            // Columns of a table, in the notation of the files: Table[Price], Table[[#This Row],[Price]]
            Func<object> Titled(string name)
            {
                const string Title = @"((?:[^\[\]#'@]|'.)+)";
                var m = Next(@"(?:(?:\[(\#This\ Row|\#Data|\#All|\#Headers)\],)?\[" + Title + @"\](?::\[" + Title + @"\])?|" + Title + @")\]");
                var grid = book.Grids.FirstOrDefault(g => name.Length > 0 ? g.Name.Equals(name, StringComparison.OrdinalIgnoreCase) : g.Sheet == sheet && row >= g.Top && row <= g.Bottom);
                if (!m.Success || grid == null) throw new FormatException();
                Func<string, int> find = title => grid.Columns.FindIndex(c => c.Equals(Regex.Replace(title, "'(.)", "$1"), StringComparison.OrdinalIgnoreCase));
                int first = find(m.Groups[2].Value + m.Groups[4].Value), last = m.Groups[3].Success ? find(m.Groups[3].Value) : first;
                if (first < 0 || last < 0) throw new FormatException();
                int top = grid.Top + grid.Head, bottom = grid.Bottom - grid.Totals;
                switch (m.Groups[1].Value.ToUpperInvariant())
                {
                    case "#THIS ROW": top = bottom = row; break;
                    case "#ALL": top = grid.Top; bottom = grid.Bottom; break;
                    case "#HEADERS": top = bottom = grid.Top; break;
                }
                return Cells(grid.Sheet, top, grid.Left + first, bottom, grid.Left + last);
            }

            static bool Fail() { throw new FormatException(); }

            // Excel finds a file damaged if a formula has too few values, or too many. The least and the most for the usual ones.
            static bool Fits(string name, int count)
            {
                var m = Regex.Match(" IF2-3 IFERROR2-2 ROUND2-2 ROUNDUP2-2 ROUNDDOWN2-2 INT1-1 ABS1-1 SQRT1-1 MOD2-2 NOT1-1 SUMIF2-3 COUNTIF2-2 AVERAGEIF2-3 VLOOKUP3-4 HLOOKUP3-4 INDEX2-4 MATCH2-3 LEFT1-2 RIGHT1-2 MID3-3 LEN1-1 " +
                    "TEXT2-2 PMT3-5 PV3-5 FV3-5 NPER3-5 IPMT4-6 PPMT4-6 DATE3-3 YEAR1-1 MONTH1-1 DAY1-1 XLOOKUP3-6 TODAY0-0 NOW0-0 PI0-0 RAND0-0 NA0-0 TRUE0-0 FALSE0-0 ROW0-1 COLUMN0-1 ", " " + Regex.Escape(name) + @"(\d)-(\d) ");
                return m.Success ? count >= m.Groups[1].Value[0] - '0' && count <= m.Groups[2].Value[0] - '0' : count > 0;
            }

            Func<object> Cells(Sheet where, int top, int left, int bottom, int right)
            {
                if (top < 1 || bottom < 1 || top > LastRow || bottom > LastRow || left > LastColumn || right > LastColumn) throw new FormatException();
                var area = new Area { Sheet = where, Top = Math.Min(top, bottom), Bottom = Math.Max(top, bottom), Left = Math.Min(left, right), Right = Math.Max(left, right) };
                formula.Areas.Add(area);
                return () => area;
            }

            // ---- Values ----

            static double Divide(double a, double b) { if (b == 0) throw new Fault("#DIV/0!"); return a / b; }

            static object Result(double value) { if (double.IsNaN(value) || double.IsInfinity(value)) throw new Fault("#NUM!"); return value; }

            object Single(object value)
            {
                var area = value as Area;
                if (area == null) return value;
                if (area.Top != area.Bottom || area.Left != area.Right) throw new Unknown();
                return ValueAt(area.Sheet, area.Top, area.Left);
            }

            double Number(object value)
            {
                value = Single(value);
                if (value == null) return 0;
                if (value is bool) return (bool)value ? 1 : 0;
                if (value is double) return (double)value;
                double number;
                if (double.TryParse((string)value, NumberStyles.Float, Lang.Culture, out number)) return number;
                throw new Fault("#VALUE!");
            }

            string Words(object value)
            {
                value = Single(value);
                return value == null ? "" : value is double ? Plain((double)value) : value is bool ? (bool)value ? "TRUE" : "FALSE" : (string)value;
            }

            bool True(object value)
            {
                value = Single(value);
                if (value is string) throw new Fault("#VALUE!");
                return Number(value) != 0;
            }

            // Numbers come before words, and words before TRUE and FALSE.
            static int Order(object a, object b)
            {
                if (a == null) a = b is string ? "" : b is bool ? (object)false : 0.0;
                if (b == null) b = a is string ? "" : a is bool ? (object)false : 0.0;
                Func<object, int> rank = value => value is double ? 0 : value is string ? 1 : 2;
                return rank(a) != rank(b) ? rank(a) - rank(b) : a is string ? string.Compare((string)a, (string)b, StringComparison.CurrentCultureIgnoreCase) : ((IComparable)a).CompareTo(b);
            }

            // The values of a range, row by row, no further than the cells in use.
            IEnumerable<object> Each(Area area)
            {
                for (int row = area.Top; row <= Math.Min(area.Bottom, area.Sheet.Rows); row++)
                    for (int column = area.Left; column <= Math.Min(area.Right, area.Sheet.Columns); column++)
                        yield return ValueAt(area.Sheet, row, column);
            }

            // Words and empty cells do not count in a range.
            IEnumerable<double> Numbers(IEnumerable<Func<object>> given)
            {
                foreach (var each in given)
                {
                    var value = each();
                    var area = value as Area;
                    if (area == null) yield return Number(value);
                    else foreach (var number in Each(area).OfType<double>()) yield return number;
                }
            }

            // Whether a value meets a condition such as ">5" or "Pa*".
            Func<object, bool> Condition(object wanted)
            {
                wanted = Single(wanted);
                var words = wanted as string;
                if (words == null) return value => value != null && Order(value, wanted) == 0;
                var m = Regex.Match(words, @"^(<>|<=|>=|<|>|=)?(.*)$", RegexOptions.Singleline);
                string sign = m.Groups[1].Value, rest = m.Groups[2].Value;
                double number;
                bool numeric = double.TryParse(rest, NumberStyles.Float, Lang.Culture, out number) || double.TryParse(rest, NumberStyles.Float, Invariant, out number);
                if (sign == "" || sign == "=" || sign == "<>")
                {
                    var like = new Regex("^" + Regex.Escape(rest).Replace(@"\*", ".*").Replace(@"\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                    Func<object, bool> same = value => numeric && value is double ? (double)value == number : rest.Length == 0 ? value == null || value as string == "" : value is string && like.IsMatch((string)value);
                    return value => same(value) != (sign == "<>");
                }
                object limit = numeric ? (object)number : rest;
                return value => value != null && value.GetType() == limit.GetType() && (sign == "<" ? Order(value, limit) < 0 : sign == ">" ? Order(value, limit) > 0 : sign == "<=" ? Order(value, limit) <= 0 : Order(value, limit) >= 0);
            }

            // The values to count beside those that meet a condition.
            List<object> Matching(List<Func<object>> given)
            {
                var from = given[0]() as Area;
                var take = given.Count > 2 ? given[2]() as Area : from;
                if (from == null || take == null) throw new Unknown();
                var good = Condition(given[1]());
                var values = new List<object>();
                for (int row = from.Top; row <= Math.Min(from.Bottom, from.Sheet.Rows); row++)
                    for (int column = from.Left; column <= Math.Min(from.Right, from.Sheet.Columns); column++)
                        if (good(ValueAt(from.Sheet, row, column))) values.Add(ValueAt(take.Sheet, take.Top + row - from.Top, take.Left + column - from.Left));
                return values;
            }

            // What a loan costs each time, and what is left of it. What is paid is below zero, as in Excel.
            static double Payment(double rate, double times, double loan, double left, double early)
            {
                if (times == 0) throw new Fault("#NUM!");
                if (rate == 0) return -(loan + left) / times;
                double grown = Math.Pow(1 + rate, times);
                return (double)Result(-(loan * grown + left) * rate / ((1 + (early != 0 ? rate : 0)) * (grown - 1)));
            }

            static double Future(double rate, double times, double payment, double loan, double early)
            {
                if (rate == 0) return -(loan + payment * times);
                double grown = Math.Pow(1 + rate, times);
                return (double)Result(-(loan * grown + payment * (1 + (early != 0 ? rate : 0)) * (grown - 1) / rate));
            }

            object Call(string name, List<Func<object>> given)
            {
                Func<int, double> number = i => i < given.Count ? Number(given[i]()) : 0;
                Action<int> need = count => { if (given.Count < count) throw new Unknown(); };
                switch (name)
                {
                    case "SUM": return Result(Numbers(given).Sum());
                    case "PRODUCT": return Result(Numbers(given).Aggregate(1.0, (a, b) => a * b));
                    case "MIN": return Numbers(given).DefaultIfEmpty(0).Min();
                    case "MAX": return Numbers(given).DefaultIfEmpty(0).Max();
                    case "AVERAGE": var all = Numbers(given).ToList(); return Result(Divide(all.Sum(), all.Count));
                    case "COUNT": return (double)given.Select(g => g()).Sum(v => v is Area ? Each((Area)v).Count(e => e is double) : v is double ? 1 : 0);
                    case "COUNTA": return (double)given.Select(g => g()).Sum(v => v is Area ? Each((Area)v).Count(e => e != null) : 1);
                    case "ROUND": need(2); return Round(number(0), (int)number(1));
                    case "ROUNDUP": case "ROUNDDOWN":
                        need(1);
                        double value = number(0), unit = Math.Pow(10, (int)number(1)), whole = Round(Math.Abs(value) * unit, 9);
                        return Math.Sign(value) * (name == "ROUNDUP" ? Math.Ceiling(whole) : Math.Floor(whole)) / unit;
                    case "PMT": need(3); return Payment(number(0), number(1), number(2), number(3), number(4));
                    case "FV": need(3); return Future(number(0), number(1), number(2), number(3), number(4));
                    case "PV":
                        need(3);
                        return Result(number(0) == 0 ? -number(3) - number(2) * number(1) : Future(number(0), number(1), number(2), 0, number(4)) / Math.Pow(1 + number(0), number(1)) - number(3) / Math.Pow(1 + number(0), number(1)));
                    case "NPER":
                        need(3);
                        double rate = number(0), paid = number(1) * (1 + rate * number(4));
                        return Result(rate == 0 ? -Divide(number(2) + number(3), number(1)) : Math.Log(Divide(paid - number(3) * rate, number(2) * rate + paid)) / Math.Log(1 + rate));
                    case "IPMT": case "PPMT":
                        need(4);
                        if (number(5) != 0) throw new Unknown();
                        if (number(1) < 1 || number(1) > number(2)) throw new Fault("#NUM!");
                        double due = Payment(number(0), number(2), number(3), number(4), 0), interest = Future(number(0), number(1) - 1, due, number(3), 0) * number(0);
                        return Result(name == "IPMT" ? interest : due - interest);
                    case "INT": need(1); return Math.Floor(number(0));
                    case "ABS": need(1); return Math.Abs(number(0));
                    case "SQRT": need(1); return Result(Math.Sqrt(number(0)));
                    case "MOD": need(2); return number(0) - number(1) * Math.Floor(Divide(number(0), number(1)));
                    case "IF": need(2); return Single(True(given[0]()) ? given[1]() : given.Count > 2 ? given[2]() : false) ?? 0.0;
                    case "IFERROR": need(2); try { return Single(given[0]()) ?? 0.0; } catch (Fault) { return Single(given[1]()) ?? 0.0; }
                    case "AND": need(1); return given.Select(g => True(g())).ToList().All(v => v);
                    case "OR": need(1); return given.Select(g => True(g())).ToList().Any(v => v);
                    case "NOT": need(1); return !True(given[0]());
                    case "SUMIF": need(2); return Result(Matching(given).OfType<double>().Sum());
                    case "COUNTIF": need(2); return (double)Matching(given.Take(2).ToList()).Count;
                    case "AVERAGEIF": need(2); var some = Matching(given).OfType<double>().ToList(); return Result(Divide(some.Sum(), some.Count));
                    case "VLOOKUP":
                        need(3);
                        var wanted = Single(given[0]());
                        var table = given[1]() as Area;
                        int index = (int)number(2), hit = 0;
                        bool near = given.Count < 4 || True(given[3]());
                        if (table == null || wanted is string && Regex.IsMatch((string)wanted, "[*?]")) throw new Unknown();
                        if (index < 1 || index > table.Right - table.Left + 1) throw new Fault(index < 1 ? "#VALUE!" : "#REF!");
                        for (int row = table.Top; row <= Math.Min(table.Bottom, table.Sheet.Rows); row++)
                        {
                            var key = ValueAt(table.Sheet, row, table.Left);
                            if (key == null || wanted == null || key.GetType() != wanted.GetType()) continue;
                            int order = Order(key, wanted);
                            if (order == 0 || near && order < 0) hit = row;
                            if (near ? order > 0 : order == 0) break;
                        }
                        if (hit == 0) throw new Fault("#N/A");
                        return ValueAt(table.Sheet, hit, table.Left + index - 1) ?? 0.0;
                    case "SUMPRODUCT":
                        var areas = given.Select(g => g() as Area).ToList();
                        if (areas.Count == 0 || areas.Any(a => a == null)) throw new Unknown();
                        var first = areas[0];
                        if (areas.Any(a => a.Bottom - a.Top != first.Bottom - first.Top || a.Right - a.Left != first.Right - first.Left)) throw new Fault("#VALUE!");
                        double sum = 0;
                        for (int row = 0; row <= first.Bottom - first.Top && row <= areas.Max(a => a.Sheet.Rows - a.Top); row++)
                            for (int column = 0; column <= first.Right - first.Left && column <= areas.Max(a => a.Sheet.Columns - a.Left); column++)
                                sum += areas.Aggregate(1.0, (product, a) => product * (ValueAt(a.Sheet, a.Top + row, a.Left + column) as double? ?? 0));
                        return Result(sum);
                    default: throw new Unknown();
                }
            }

            const long MostSteps = 60000000;  // a few seconds

            object ValueAt(Sheet where, int row, int column)
            {
                if (++steps > MostSteps) throw new Unknown();
                var cell = where.At(row, column);
                if (cell == null) return null;
                Work(where, cell);
                if (cell.Lost) throw new Unknown();
                var fault = cell.Value as Fault;
                if (fault != null) throw new Fault(fault.Message);
                return cell.Value;
            }

            // ---- A whole workbook ----

            Formula ParsedOf(Sheet where, Cell cell)
            {
                if (cell.Parsed != null) return cell.Parsed;
                try
                {
                    cell.Parsed = Parse(where, cell.Row, cell.Formula);
                    if (cell.Odd) cell.Parsed.Value = null;
                    return cell.Parsed;
                }
                catch (FormatException) { return cell.Parsed = new Formula { Loose = true }; }
            }

            // Whether a cell depends on one that changed.
            bool Stale(Sheet where, Cell cell)
            {
                if (cell.Stale != null) return cell.Stale.Value;
                cell.Stale = false;  // for now, in case it depends on itself
                if (cell.Formula == null) return false;
                var parsed = ParsedOf(where, cell);
                bool stale = parsed.Loose || cell.Value == null;  // some programs leave the results out
                foreach (var area in parsed.Areas)
                    for (int row = area.Top; !stale && row <= Math.Min(area.Bottom, area.Sheet.Rows); row++)
                        for (int column = area.Left; !stale && column <= Math.Min(area.Right, area.Sheet.Columns); column++)
                        {
                            if (++steps > MostSteps) { stale = true; break; }
                            var other = area.Sheet.At(row, column);
                            stale = other != null && Stale(area.Sheet, other);
                        }
                cell.Stale = stale;
                return stale;
            }

            void Work(Sheet where, Cell cell)
            {
                if (cell.Formula == null || cell.Stale != true) return;
                if (cell.Running) throw new FileProblem(Lang.T("la formule de {0} dépend d’elle-même", Name(cell.Row, cell.Column)));
                cell.Running = true;
                var parsed = ParsedOf(where, cell);
                try
                {
                    if (parsed.Value == null) throw new Unknown();
                    cell.Value = Single(parsed.Value()) ?? 0.0;
                }
                catch (Fault fault) { cell.Value = fault; }
                catch (Unknown) { cell.Lost = true; }
                cell.Running = false;
                cell.Stale = false;
            }

            // Works out again what depends on the changed cells, whose Stale is true, and returns those cells.
            public Dictionary<Sheet, List<Cell>> Update()
            {
                var changed = new Dictionary<Sheet, List<Cell>>();
                Exception problem = null;
                // A column where each cell adds to the one above goes thousands of calls deep.
                var thread = new Thread(() =>
                {
                    try
                    {
                        foreach (var where in book.Sheets) changed[where] = where.Cells.Values.Where(c => Stale(where, c) && c.Formula != null).ToList();
                        steps = 0;
                        foreach (var pair in changed) foreach (var cell in pair.Value) { cell.Stale = true; cell.Running = cell.Lost = false; }
                        foreach (var pair in changed) foreach (var cell in pair.Value) Work(pair.Key, cell);
                    }
                    catch (Exception e) { problem = e; }
                }, 512 << 20);
                thread.Start();
                thread.Join();
                if (problem is FileProblem) throw new FileProblem(problem.Message);
                if (problem != null) throw new InvalidOperationException(problem.Message, problem);
                return changed;
            }
        }

        // ---- What is typed in a cell ----

        static readonly Dictionary<string, string> english = new[]
        {
            "SUM SOMME SUMME SOM SUMA", "AVERAGE MOYENNE MITTELWERT GEMIDDELDE PROMEDIO", "IF SI WENN ALS", "ROUND ARRONDI RUNDEN AFRONDEN REDONDEAR", "COUNT NB ANZAHL AANTAL CONTAR",
            "COUNTA NBVAL ANZAHL2 AANTALARG CONTARA", "IFERROR SIERREUR WENNFEHLER ALS.FOUT SI.ERROR", "SUMIF SOMME.SI SUMMEWENN SOM.ALS SUMAR.SI", "COUNTIF NB.SI ZÄHLENWENN AANTAL.ALS CONTAR.SI",
            "AVERAGEIF MOYENNE.SI MITTELWERTWENN GEMIDDELDE.ALS PROMEDIO.SI", "PRODUCT PRODUIT PRODUKT PRODUCTO", "SUMPRODUCT SOMMEPROD SUMMENPRODUKT SOMPRODUCT SUMAPRODUCTO", "AND ET UND EN Y", "OR OU ODER OF O",
            "NOT NON NICHT NIET NO", "PMT VPM RMZ BET PAGO", "IPMT INTPER ZINSZ IBET PAGOINT", "PPMT PRINCPER KAPZ PBET PAGOPRIN", "PV VA BW HW", "FV VC ZW TW VF", "NPER NPM ZZR", "ROUNDUP ARRONDI.SUP AUFRUNDEN AFRONDEN.NAAR.BOVEN REDONDEAR.MAS", "ROUNDDOWN ARRONDI.INF ABRUNDEN AFRONDEN.NAAR.BENEDEN REDONDEAR.MENOS", "INT ENT GANZZAHL INTEGER ENTERO",
            "VLOOKUP RECHERCHEV SVERWEIS VERT.ZOEKEN BUSCARV", "XLOOKUP RECHERCHEX XVERWEIS X.ZOEKEN BUSCARX", "TODAY AUJOURDHUI HEUTE VANDAAG HOY", "NOW MAINTENANT JETZT NU AHORA", "YEAR ANNEE JAHR JAAR AÑO", "MONTH MOIS MONAT MAAND MES",
            "DAY JOUR TAG DAG DIA", "DATE DATUM FECHA", "SUMIFS SOMME.SI.ENS SUMMEWENNS SOMMEN.ALS SUMAR.SI.CONJUNTO", "COUNTIFS NB.SI.ENS ZÄHLENWENNS AANTALLEN.ALS CONTAR.SI.CONJUNTO", "COUNTBLANK NB.VIDE ANZAHLLEEREZELLEN AANTAL.LEGE.CELLEN CONTAR.BLANCO",
            "MEDIAN MEDIANE MEDIAAN MEDIANA", "MATCH EQUIV VERGLEICH VERGELIJKEN COINCIDIR", "INDEX INDICE", "RANK RANG JERARQUIA", "SUBTOTAL SOUS.TOTAL TEILERGEBNIS SUBTOTAAL SUBTOTALES", "SQRT RACINE WURZEL WORTEL RAIZ", "MOD REST RESIDUO",
            "LEFT GAUCHE LINKS IZQUIERDA", "RIGHT DROITE RECHTS DERECHA", "LEN NBCAR LÄNGE LENGTE LARGO", "TEXT TEXTE TEKST TEXTO", "CONCATENATE CONCATENER VERKETTEN TEKST.SAMENVOEGEN CONCATENAR"
        }.Select(line => line.Split(' ')).SelectMany(names => names.Skip(1).Select(n => new { n, first = names[0] })).ToDictionary(p => p.n, p => p.first);

        // Those that came after the format of the files was set carry a mark in them.
        static readonly string[] later = { "CONCAT", "TEXTJOIN", "IFS", "SWITCH", "MAXIFS", "MINIFS", "XLOOKUP", "XMATCH" };

        // A formula of the model in the notation of the files. It may have written it as people type it in their language.
        static string Notation(string typed)
        {
            bool local = false;
            Outside(typed, part => { local |= part.Contains(";"); return part; });
            return Outside(typed.Trim(), part =>
            {
                if (local) part = Regex.Replace(part, @"(?<=\d),(?=\d)", ".").Replace(';', ',');
                part = Regex.Replace(part, @"(?<![\p{L}\p{N}_.])(?:(VRAI|WAHR|WAAR|VERDADERO)|FAUX|FALSCH|ONWAAR|FALSO)(?![\p{L}\p{N}_.(!])", m => m.Groups[1].Success ? "TRUE" : "FALSE", RegexOptions.IgnoreCase);
                return Regex.Replace(part, @"[\p{L}_][\p{L}\p{N}_.]*(?=\s*\()", m =>
                {
                    string name = m.Value.ToUpperInvariant(), known;
                    return english.TryGetValue(name, out known) ? known : name;
                });
            });
        }

        static string Spelled(string formula) { return formula.Replace("_xlfn.", "").Replace("_xlws.", ""); }

        static string Stored(string formula) { return Outside(formula, part => Regex.Replace(part, @"(?<![\p{L}\p{N}_.])(" + string.Join("|", later) + @")(?=\s*\()", "_xlfn.$1")); }

        // A number as people write it, or null. "0475 12 34 56" and "01000" are none.
        static double? NumberOf(string text, out int decimals)
        {
            const string Space = "[ \u00A0\u202F'’]";
            decimals = 0;
            string point = Lang.Culture.NumberFormat.NumberDecimalSeparator, group = point == "," ? "." : ",";
            bool dots = Lang.Code != "fr";  // French has no other sign than the space between thousands
            text = Regex.IsMatch(text, @"^\d{1,3}(?:" + Space + @"\d{3})+(?:[.,]\d+)?$") ? Regex.Replace(text, Space, "")
                 : Regex.IsMatch(text, @"^\d{1,3}(?:\.\d{3})+,\d+$") ? text.Replace(".", "")
                 : Regex.IsMatch(text, @"^\d{1,3}(?:,\d{3})+\.\d+$") ? text.Replace(",", "")
                 : dots && Regex.IsMatch(text, @"^\d{1,3}(?:" + Regex.Escape(group) + @"\d{3})+$") ? text.Replace(group, "") : text;
            if (!Regex.IsMatch(text, @"^(?:0|[1-9]\d{0,14})(?:[.,]\d{1,15})?$")) return null;
            text = text.Replace(',', '.');
            if (text.Contains(".")) decimals = text.Length - text.IndexOf('.') - 1;
            return double.Parse(text, Invariant);
        }

        // The value that a text stands for in a cell, and the code of its format, null for a plain one.
        static object Typed(string text, bool from1904, out string code)
        {
            code = null;
            text = text.Trim();
            if (text.Length == 0) return null;
            var m = Regex.Match(text, @"^([-−]?)\s*([€$£¥]|CHF|EUR|USD|GBP)?\s*([-−]?)(\d[\d \u00A0\u202F.,'’]*?)\s*([€$£¥%]|CHF|EUR|USD|GBP)?$");
            int decimals;
            double? number = m.Success && !(m.Groups[2].Success && m.Groups[5].Success) && !(m.Groups[1].Length > 0 && m.Groups[3].Length > 0) ? NumberOf(m.Groups[4].Value, out decimals) : NumberOf("", out decimals);
            if (number != null)
            {
                string before = m.Groups[2].Value, after = m.Groups[5].Value;
                double value = m.Groups[1].Length + m.Groups[3].Length > 0 ? -number.Value : number.Value;
                if (after == "%") { code = "0" + (decimals > 0 ? "." + new string('0', Math.Min(decimals, 6)) : "") + "%"; return (double)((decimal)value / 100); }
                if (before.Length + after.Length > 0) code = (before.Length > 1 ? "\"" + before + "\"\\ " : before.Length > 0 ? "\"" + before + "\"" : "") + "#,##0.00" + (after.Length > 0 ? "\\ \"" + after + "\"" : "");
                else if (decimals == 2) code = "#,##0.00";
                else if (decimals == 0 && Regex.IsMatch(m.Groups[4].Value, @"\D")) code = "#,##0";
                return value;
            }
            var time = Regex.Match(text, @"^([01]?\d|2[0-3]):([0-5]\d)$");
            if (time.Success) { code = Time; return (int.Parse(time.Groups[1].Value, Invariant) * 60 + int.Parse(time.Groups[2].Value, Invariant)) / 1440.0; }
            DateTime date;
            var numbers = Regex.Replace(text, @"[/.-]", "/");
            if (Regex.IsMatch(text, @"^\d{4}-\d\d-\d\d$") ? DateTime.TryParseExact(text, "yyyy-MM-dd", Invariant, DateTimeStyles.None, out date)
                : DateTime.TryParseExact(numbers, Lang.Code == "en" ? "M/d/yyyy" : "d/M/yyyy", Invariant, DateTimeStyles.None, out date))
                if (date.Year > 1904 && date.Year < 9999) { code = Date; return date.ToOADate() - (from1904 ? 1462 : 0); }
            return text;
        }

        const string Date = "date";  // the usual format of the country, which has a number and no code
        const string Time = "hh:mm", Length = "[h]:mm";

        // Reads what the model wrote in a cell. A formula that Excel would refuse throws a FileProblem, or with "loose" stays a text.
        static Cell Make(Book book, Reckoner reckoner, Sheet sheet, int row, int column, string text, bool loose, out string code)
        {
            var cell = new Cell { Row = row, Column = column, Stale = true };
            code = null;
            text = text.Trim();
            if (text.StartsWith("=", StringComparison.Ordinal) && text.Length > 1)
            {
                cell.Formula = Notation(text.Substring(1));
                try { cell.Parsed = reckoner.Parse(sheet, row, cell.Formula); }
                catch (FormatException)
                {
                    if (loose) return new Cell { Row = row, Column = column, Value = text };
                    throw new FileProblem(Lang.T("la formule « {0} » de {1} n’est pas valable. Écris-la comme en anglais, par exemple =SUM(B2:B9) ou ='Mon budget'!B4*0.21, avec des feuilles qui existent", text, Name(row, column)));
                }
            }
            else cell.Value = Typed(text, book.From1904, out code);
            return cell;
        }

        // ---- Tables ----

        // Without the marks for bold and the like.
        static string Unmarked(string text)
        {
            if (text.StartsWith("=", StringComparison.Ordinal)) return text;
            text = Regex.Replace(Regex.Replace(text, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase), @"(\*\*|~~|`)(.+?)\1", "$2");
            return Regex.Replace(Regex.Replace(text, @"(?<![\w*])\*([^*\s][^*]*)\*(?![\w*])", "$1"), @"\[([^\[\]]+)\]\((https?://[^\s()]+)\)", "$1 ($2)");
        }

        sealed class Table { public string Name = ""; public List<List<string>> Rows = new List<List<string>>(); }

        public static bool HasTable(string markdown) { return Tables(markdown).Count > 0; }

        // The tables of a text in Markdown, each with the title above it.
        static List<Table> Tables(string markdown)
        {
            string stray;
            return Tables(markdown, false, out stray);
        }

        // "stray" is the first line that belongs to none. A model that writes a file forgets the line under the titles about
        // one time in three, or goes on with commas: "free" takes these too. In an answer, they are only text.
        static List<Table> Tables(string markdown, bool free, out string stray)
        {
            var tables = new List<Table>();
            var lines = markdown.Replace("\r", "").Split('\n');
            string title = "";
            stray = null;
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                bool fence = line.StartsWith("```", StringComparison.Ordinal);
                if (fence && free) continue;
                if (fence) { for (i++; i < lines.Length && !lines[i].Trim().StartsWith("```", StringComparison.Ordinal); i++) { } stray = stray ?? line; continue; }
                var heading = Regex.Match(line, SheetTitle);
                if (heading.Success) { title = Unmarked(heading.Groups[1].Value + heading.Groups[2].Value).Trim(' ', ':', '\u00A0'); continue; }
                if (line.Contains("|") && i + 1 < lines.Length && Office.Ruled(lines[i + 1]))
                {
                    var table = new Table { Name = title };
                    table.Rows.Add(Office.Bars(line));
                    for (i += 2; i < lines.Length && lines[i].Contains("|"); i++) table.Rows.Add(Office.Bars(lines[i]));
                    i--;
                    tables.Add(table);
                    title = "";
                }
                else if (line.Length > 0)
                {
                    int end = i + 1;
                    bool bars = line.Contains("|");
                    while (end < lines.Length && lines[end].Trim().Length > 0 && lines[end].Contains("|") == bars && !lines[end].TrimStart().StartsWith("```", StringComparison.Ordinal) && !Regex.IsMatch(lines[end].Trim(), SheetTitle)) end++;
                    var rows = lines.Skip(i).Take(end - i).ToList();
                    var table = !free || rows.Count < 2 ? null : bars ? new Table { Rows = rows.Select(Office.Bars).ToList() } : Separated(string.Join("\n", rows));
                    if (table == null) { stray = stray ?? line; continue; }
                    table.Name = title;
                    tables.Add(table);
                    title = "";
                    i = end - 1;
                }
            }
            return tables;
        }

        const string SheetTitle = @"^#{1,6}\s+(.*)$|^\*\*([^*]+)\*\*\s*:?$";

        // Rows separated by one sign, as in a CSV file. Null if this is not one.
        static Table Separated(string text)
        {
            var sign = new[] { ';', '\t', ',' }.Where(c => text.Split('\n').Where(l => l.Trim().Length > 0).All(l => l.Contains(c))).Select(c => (char?)c).FirstOrDefault();
            if (sign == null || text.Trim().Length == 0) return null;
            var table = new Table();
            var fields = Regex.Matches(text.Replace("\r", "").TrimEnd('\n') + "\n", "(?:\"((?:[^\"]|\"\")*)\"|([^" + sign + "\n]*))([" + sign + "\n])");
            var row = new List<string>();
            foreach (Match field in fields)
            {
                row.Add(field.Groups[1].Success ? field.Groups[1].Value.Replace("\"\"", "\"") : field.Groups[2].Value.Trim());
                if (field.Groups[3].Value != "\n") continue;
                table.Rows.Add(row);
                row = new List<string>();
            }
            // A row wider than the titles: 850,50 was cut in two.
            if (table.Rows.Any(r => r.Count > table.Rows[0].Count)) return null;
            return table;
        }

        // ---- Writing ----

        static XElement Node(string name, params object[] content) { return new XElement(Main + name, content); }
        static XAttribute With(string name, object value) { return new XAttribute(name, value); }
        static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

        // Puts a value in the element of a cell, in place of what it had.
        static void Fill(XElement place, Cell cell)
        {
            var main = place.Name.Namespace;
            place.Elements().Where(e => e.Name.LocalName == "f" || e.Name.LocalName == "v" || e.Name.LocalName == "is").Remove();
            place.SetAttributeValue("t", null);
            // They link the cell to data that only suits its old value.
            place.SetAttributeValue("vm", null);
            place.SetAttributeValue("cm", null);
            var added = new List<XElement>();
            if (cell.Formula != null) added.Add(new XElement(main + "f", Stored(Office.Clean(cell.Formula))));
            var words = cell.Value as string;
            var fault = cell.Value as Fault;
            if (cell.Lost || cell.Value == null) { }
            else if (words != null && cell.Formula == null)
            {
                place.SetAttributeValue("t", "inlineStr");
                added.Add(new XElement(main + "is", new XElement(main + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), Office.Clean(Cut(words)))));
            }
            else
            {
                if (!(cell.Value is double)) place.SetAttributeValue("t", words != null ? "str" : fault != null ? "e" : "b");
                added.Add(new XElement(main + "v", words != null ? Office.Clean(Cut(words)) : fault != null ? fault.Message : cell.Value is bool ? (bool)cell.Value ? "1" : "0" : ((double)cell.Value).ToString("R", Invariant)));
            }
            place.AddFirst(added);
        }

        static string Cut(string text) { return text.Length > 32767 ? text.Substring(0, 32767) : text; }  // as much as a cell can hold

        // A name that Excel accepts and that no other sheet has.
        static string Unique(string name, IEnumerable<string> taken)
        {
            name = Regex.Replace(Office.Clean(name), @"[\[\]:*?/\\\s]+", " ").Trim(' ', '\'');
            if (name.Length > 31) name = name.Substring(0, 31).Trim();
            if (name.Length == 0) name = Lang.T("Feuille {0}", taken.Count() + 1);
            var free = name;
            for (int i = 2; taken.Contains(free, StringComparer.OrdinalIgnoreCase); i++) free = name.Substring(0, Math.Min(name.Length, 28)) + " " + i;
            return free;
        }

        // The results of formulas, for the model.
        static string Results(Book book, IEnumerable<KeyValuePair<Sheet, Cell>> cells)
        {
            const int Most = 30;
            var all = cells.Where(c => c.Value.Formula != null).ToList();
            if (all.Count == 0) return null;
            // The words at the start of the row show a formula that took the wrong one. A long column says no more than its ends.
            var some = all.Where(c => !c.Value.Lost).GroupBy(c => c.Key.Name + "!" + c.Value.Column + Pattern(c.Value)).SelectMany(g => g.Count() > 4 ? g.Take(2).Concat(new[] { g.Last() }) : g).ToList();
            var known = some.OrderBy(c => c.Value.Value is Fault ? 0 : 1).Take(Most).Select(c =>
            {
                var start = c.Value.Column == 1 ? null : c.Key.At(c.Value.Row, 1);
                var label = start == null ? "" : Show(book, start).Replace("\n", " ").Trim();
                return (book.Sheets.Count > 1 ? c.Key.Name + "!" : "") + Name(c.Value.Row, c.Value.Column) + (label.Length == 0 ? "" : " (" + (label.Length > 30 ? label.Substring(0, 30) + "…" : label) + ")") + " = " + Show(book, c.Value);
            }).ToList();
            return (known.Count > 0 ? Lang.T("Résultats des formules : {0}.", string.Join(" ; ", known) + (all.Count(c => !c.Value.Lost) > known.Count ? " ; …" : "")) : "") +
                   (some.Any(c => c.Value.Value is Fault) ? " " + Lang.T("Corrige avec edit_file les formules en erreur.") : "") +
                   (all.Any(c => c.Value.Lost) ? (known.Count > 0 ? " " : "") + Lang.T("Excel calculera les autres formules à l’ouverture : tu n’en connais pas le résultat.") : "");
        }

        // A new workbook with a sheet for each table, or null if the text has none. "loose" lets other text around the tables be left out.
        public static byte[] Write(string content, bool loose, out string results)
        {
            string stray;
            results = null;
            var one = loose || content.Contains("|") ? null : Separated(content);
            var tables = Tables(one == null ? content : "", !loose, out stray);
            if (one != null) tables.Add(one);
            if (stray != null && !loose)
                throw new FileProblem(Lang.T("un classeur ne contient que des tableaux Markdown, chacun après une ligne « # Nom de la feuille ». Cette ligne n’a pas sa place : « {0} »", stray.Length > 60 ? stray.Substring(0, 60) + "…" : stray));
            if (tables.Count == 0) return null;

            var book = new Book();
            foreach (var table in tables) book.Sheets.Add(new Sheet { Name = Unique(table.Name, book.Sheets.Select(s => s.Name).ToList()) });
            var reckoner = new Reckoner(book);
            var codes = new Dictionary<Cell, string>();
            var bold = new HashSet<Cell>();
            for (int i = 0; i < tables.Count; i++)
                for (int row = 0; row < tables[i].Rows.Count; row++)
                    for (int column = 0; column < tables[i].Rows[row].Count; column++)
                    {
                        string text = tables[i].Rows[row][column], code;
                        if (text.Length == 0) continue;
                        var cell = Make(book, reckoner, book.Sheets[i], row + 1, column + 1, Unmarked(Regex.Replace(text, @"^\*\*(=.*)\*\*$", "$1")), loose, out code);
                        if (code != null) codes[cell] = code;
                        if (row == 0 || Regex.IsMatch(text, @"^\*\*.+\*\*$")) bold.Add(cell);
                        book.Sheets[i].Add(cell);
                    }
            try { reckoner.Update(); }
            catch (FileProblem)
            {
                if (!loose) throw;
                foreach (var cell in book.Sheets.SelectMany(s => s.Cells.Values).Where(c => c.Formula != null))
                {
                    cell.Value = "=" + cell.Formula;
                    cell.Formula = null;
                    cell.Lost = false;
                }
            }

            // The model finds these errors normal, and the user would see a sheet full of them.
            if (!loose)
                foreach (var cell in book.Sheets.SelectMany(s => s.Cells.Values).Where(c => c.Parsed != null && c.Value is Fault))
                    foreach (var area in cell.Parsed.Areas)
                    {
                        var hole = area.Sheet.Cells.Values.FirstOrDefault(c => c.Row >= area.Top && c.Row <= area.Bottom && c.Column >= area.Left && c.Column <= area.Right && Regex.IsMatch(c.Value as string ?? "", @"^\[[^\]]+\]\s?\S{0,3}$"));
                        if (hole != null) throw new FileProblem(Lang.T("la case {0} contient « {1} », et les formules qui l’utilisent donnent une erreur. Laisse vides les nombres à compléter, et récris le fichier", (book.Sheets.Count > 1 ? area.Sheet.Name + "!" : "") + Name(hole.Row, hole.Column), hole.Value));
                    }

            // A total looks like what it adds.
            foreach (var sheet in book.Sheets)
                foreach (var cell in sheet.Cells.Values.Where(c => c.Formula != null).OrderBy(c => c.Row).ThenBy(c => c.Column))
                {
                    var used = cell.Parsed.Areas.Select(a => Enumerable.Range(a.Top, Math.Min(50, a.Bottom - a.Top + 1)).Select(r => a.Sheet.At(r, a.Left)).FirstOrDefault(c => c != null && codes.ContainsKey(c)))
                                   .Where(c => c != null).Select(c => codes[c]).ToList();
                    Cell above = sheet.At(cell.Row - 1, cell.Column), head = sheet.At(1, cell.Column);
                    bool ratio = cell.Formula.Contains("/");
                    // A date and some days make a date, two dates make a number of days.
                    bool date = Regex.IsMatch(cell.Formula, @"^(TODAY|DATE|EDATE|EOMONTH)\(") && cell.Formula.IndexOf('-') < 0 || used.Count(c => c == Date) == 1 && Regex.IsMatch(cell.Formula, @"^[^(*/&]*$|^(MIN|MAX)\(");
                    // One amount over the total below it, as in B2/$B$6, is a share.
                    bool share = Regex.IsMatch(cell.Formula, @"^([A-Z]+)\d+/\$?\1\$\d+$") || ratio && head != null && Regex.IsMatch(head.Value as string ?? "", "%|pourcent|percent|procent|prozent|porcentaje", RegexOptions.IgnoreCase) && !cell.Formula.Contains("100");
                    // A yearly rate over twelve is a rate too, and a small one.
                    bool rate = Regex.IsMatch(cell.Formula, @"^[^()*+/-]+/\d+$") && cell.Parsed.Areas.Count == 1 && used.Any(c => c.Contains("%"));
                    var code = date ? Date : rate ? "0.00%" : share && !(above != null && codes.ContainsKey(above) && codes[above].Contains("%")) ? "0.0%" : above != null && codes.ContainsKey(above) ? codes[above]
                             : ratio ? null
                             : used.FirstOrDefault(c => c.Contains("\"")) ?? used.FirstOrDefault(c => c != Date && !c.Contains("%"));
                    if (cell.Value is string || cell.Value is bool || cell.Formula.StartsWith("COUNT", StringComparison.Ordinal)) code = null;
                    else if (code == null && cell.Value is double && (double)cell.Value != Math.Floor((double)cell.Value)) code = "#,##0.00";
                    if (code != null) codes[cell] = code == Time ? Length : code;
                }

            // Styles: 0 is plain, and each pair of a format and a weight gets its own.
            var formats = codes.Values.Where(c => c != Date).Distinct().ToList();
            var styles = new List<string> { "|" };
            foreach (var sheet in book.Sheets)
                foreach (var cell in sheet.Cells.Values)
                {
                    string code;
                    var words = cell.Value as string;
                    var key = (codes.TryGetValue(cell, out code) ? code : "") + "|" + (cell.Row == 1 ? "head" : (bold.Contains(cell) ? "bold" : "") + (words != null && (words.Length > 60 || words.Contains("\n")) ? "wrap" : ""));
                    if (!styles.Contains(key)) styles.Add(key);
                    cell.Style = styles.IndexOf(key);
                }
            book.Formats = styles.Select(key => key.Split('|')[0]).Select(code => FormatOf(code == Date ? usual[14] : code)).ToList();
            results = Results(book, book.Sheets.SelectMany(s => s.Cells.Values.OrderBy(c => c.Row).ThenBy(c => c.Column).Select(c => new KeyValuePair<Sheet, Cell>(s, c))));

            using (var file = new MemoryStream())
            {
                using (var package = Package.Open(file, FileMode.Create, FileAccess.ReadWrite))
                {
                    var main = Office.Add(package, "/xl/workbook.xml", Types + "sheet.main+xml");
                    package.CreateRelationship(main.Uri, TargetMode.Internal, Office.Relations + "/officeDocument", "rId1");
                    Office.Sign(package);
                    var sheets = Node("sheets");
                    for (int i = 0; i < book.Sheets.Count; i++)
                    {
                        var part = Office.Add(package, "/xl/worksheets/sheet" + (i + 1) + ".xml", Types + "worksheet+xml");
                        main.CreateRelationship(new Uri("worksheets/sheet" + (i + 1) + ".xml", UriKind.Relative), TargetMode.Internal, Office.Relations + "/worksheet", "rId" + (i + 1));
                        sheets.Add(Node("sheet", With("name", book.Sheets[i].Name), With("sheetId", i + 1), new XAttribute((XNamespace)Office.Relations + "id", "rId" + (i + 1))));
                        Office.Save(part, new XDocument(SheetOf(book, book.Sheets[i], i == 0)));
                    }
                    Office.Save(main, new XDocument(Node("workbook", new XAttribute(XNamespace.Xmlns + "r", Office.Relations), Node("bookViews", Node("workbookView", With("activeTab", 0))), sheets, Node("calcPr", With("calcId", 191029), With("fullCalcOnLoad", 1)))));
                    var look = Office.Add(package, "/xl/styles.xml", Types + "styles+xml");
                    main.CreateRelationship(new Uri("styles.xml", UriKind.Relative), TargetMode.Internal, Office.Relations + "/styles", "rId" + (book.Sheets.Count + 1));
                    Office.Save(look, new XDocument(Styles(styles, formats)));
                }
                return file.ToArray();
            }
        }

        static XElement SheetOf(Book book, Sheet sheet, bool shown)
        {
            var view = Node("sheetView", shown ? With("tabSelected", 1) : null, With("workbookViewId", 0));
            if (sheet.Rows > 1) view.Add(Node("pane", With("ySplit", 1), With("topLeftCell", "A2"), With("activePane", "bottomLeft"), With("state", "frozen")));
            var widths = Node("cols");
            for (int column = 1; column <= sheet.Columns; column++)
            {
                int longest = sheet.Cells.Values.Where(c => c.Column == column).Select(c => Show(book, c).Length + (c.Value is double ? 2 : 0)).DefaultIfEmpty(0).Max();
                widths.Add(Node("col", With("min", column), With("max", column), With("width", Math.Max(9, Math.Min(60, longest * 1.05 + 2.5)).ToString("0.##", Invariant)), With("customWidth", 1)));
            }
            var rows = Node("sheetData");
            foreach (var group in sheet.Cells.Values.GroupBy(c => c.Row).OrderBy(g => g.Key))
            {
                var row = Node("row", With("r", group.Key));
                foreach (var cell in group.OrderBy(c => c.Column))
                {
                    var place = Node("c", With("r", Name(cell.Row, cell.Column)), cell.Style > 0 ? With("s", cell.Style) : null);
                    Fill(place, cell);
                    row.Add(place);
                }
                rows.Add(row);
            }
            return Node("worksheet", Node("sheetViews", view), Node("sheetFormatPr", With("defaultRowHeight", 15)), widths, rows);
        }

        static XElement Styles(List<string> styles, List<string> formats)
        {
            const int First = 164;  // the numbers below belong to Excel
            var each = Node("cellXfs", With("count", styles.Count));
            foreach (var key in styles)
            {
                string code = key.Split('|')[0], kind = key.Split('|')[1];
                bool head = kind == "head", heavy = head || kind.Contains("bold"), wrap = head || kind.Contains("wrap");
                int number = code == "" ? 0 : code == Date ? 14 : First + formats.IndexOf(code);
                each.Add(Node("xf", With("numFmtId", number), With("fontId", heavy ? 1 : 0), With("fillId", head ? 2 : 0), With("borderId", head ? 1 : 0), With("xfId", 0),
                    number > 0 ? With("applyNumberFormat", 1) : null, heavy ? With("applyFont", 1) : null, head ? With("applyFill", 1) : null, head ? With("applyBorder", 1) : null,
                    wrap ? With("applyAlignment", 1) : null, wrap ? Node("alignment", With("vertical", head ? "center" : "top"), With("wrapText", 1)) : null));
            }
            Func<bool, XElement> font = heavy => Node("font", heavy ? Node("b") : null, Node("sz", With("val", 11)), Node("name", With("val", "Calibri")), Node("family", With("val", 2)));
            Func<string, XElement> side = name => Node(name, name == "bottom" ? new object[] { With("style", "thin"), Node("color", With("rgb", "FF9AA0A6")) } : null);
            return Node("styleSheet",
                formats.Count > 0 ? Node("numFmts", With("count", formats.Count), formats.Select((code, i) => Node("numFmt", With("numFmtId", First + i), With("formatCode", code)))) : null,
                Node("fonts", With("count", 2), font(false), font(true)),
                Node("fills", With("count", 3), Node("fill", Node("patternFill", With("patternType", "none"))), Node("fill", Node("patternFill", With("patternType", "gray125"))),
                    Node("fill", Node("patternFill", With("patternType", "solid"), Node("fgColor", With("rgb", "FFEDEFF2")), Node("bgColor", With("indexed", 64))))),
                Node("borders", With("count", 2), Node("border", Node("left"), Node("right"), Node("top"), Node("bottom"), Node("diagonal")), Node("border", Node("left"), Node("right"), Node("top"), side("bottom"), Node("diagonal"))),
                Node("cellStyleXfs", With("count", 1), Node("xf", With("numFmtId", 0), With("fontId", 0), With("fillId", 0), With("borderId", 0))),
                each,
                Node("cellStyles", With("count", 1), Node("cellStyle", With("name", "Normal"), With("xfId", 0), With("builtinId", 0))));
        }

        // ---- Changing cells ----

        // Puts new contents from a cell on, such as Budget!B5: a line for each row, bars between cells. All the rest stays as it is.
        public static byte[] Edit(byte[] bytes, string address, string content, out string results)
        {
            using (var file = new MemoryStream())
            {
                file.Write(bytes, 0, bytes.Length);
                using (var package = Package.Open(file, FileMode.Open, FileAccess.ReadWrite))
                {
                    var link = package.GetRelationships().First(r => r.RelationshipType.EndsWith("/officeDocument", StringComparison.Ordinal));
                    var part = package.GetPart(PackUriHelper.ResolvePartUri(new Uri("/", UriKind.Relative), link.TargetUri));
                    var book = Open(part);
                    int row, column;
                    var sheet = Find(book, address, out row, out column);
                    foreach (var each in book.Sheets)
                        foreach (var cell in Read(book, each))
                        {
                            each.Add(cell);
                            if (each.Cells.Count > MostCells) throw new FileProblem(Lang.T("ce classeur est trop gros pour être modifié ici"));
                        }

                    var root = Office.Load(sheet.Part);
                    var reckoner = new Reckoner(book);
                    var changed = new List<KeyValuePair<Sheet, Cell>>();
                    var lines = content.Replace("\r", "").TrimEnd('\n').Split('\n').Where((line, i) => !(i == 1 && Office.Ruled(line))).ToList();
                    // A table goes on with the rows written just below it, as in Excel.
                    var grown = book.Grids.FirstOrDefault(g => g.Sheet == sheet && g.Totals == 0 && row > g.Top && row <= g.Bottom + 1 && row + lines.Count - 1 > g.Bottom && column >= g.Left && column <= g.Right);
                    if (grown != null && !book.Grids.Any(g => g != grown && g.Sheet == sheet && g.Top > grown.Bottom && g.Top < row + lines.Count && g.Left <= grown.Right && g.Right >= grown.Left))
                    {
                        grown.Bottom = row + lines.Count - 1;
                        var table = Office.Load(grown.Part);
                        table.Root.SetAttributeValue("ref", grown.Range);
                        foreach (var filter in table.Root.Elements().Where(e => e.Name.LocalName == "autoFilter")) filter.SetAttributeValue("ref", grown.Range);
                        Office.Save(grown.Part, table);
                    }
                    for (int i = 0; i < lines.Count; i++)
                    {
                        // A single content may hold a bar.
                        var cells = lines.Count == 1 && !lines[0].Trim().StartsWith("|", StringComparison.Ordinal) && !lines[0].Contains(" | ") ? new List<string> { lines[0] } : Office.Bars(lines[i]);
                        for (int j = 0; j < cells.Count; j++)
                        {
                            if (row + i > LastRow || column + j > LastColumn) throw new FileProblem(Lang.T("cette cellule n’existe pas"));
                            Check(book, sheet, root, row + i, column + j);
                            Unshare(sheet, root, sheet.At(row + i, column + j));
                            string code;
                            var cell = Make(book, reckoner, sheet, row + i, column + j, Unmarked(cells[j]), false, out code);
                            var place = PlaceOf(sheet, root, cell);
                            int style;
                            int.TryParse(Office.Of(place, "s") ?? "0", out style);
                            if (cell.Formula == null && Restyled(style < book.Formats.Count ? book.Formats[style] : new Format(), cell.Value, ref code)) place.SetAttributeValue("s", style = Restyle(book, style, code));
                            cell.Style = style;
                            sheet.Add(cell);
                            Fill(place, cell);
                            changed.Add(new KeyValuePair<Sheet, Cell>(sheet, cell));
                        }
                    }

                    var again = reckoner.Update();
                    foreach (var pair in again)
                    {
                        if (pair.Value.Count == 0 && pair.Key != sheet) continue;
                        var content2 = pair.Key == sheet ? root : Office.Load(pair.Key.Part);
                        var places = pair.Value.Count == 0 ? null : Office.All(content2, "c").Where(c => Office.Of(c, "r") != null).GroupBy(c => Office.Of(c, "r")).ToDictionary(g => g.Key, g => g.First());
                        foreach (var cell in pair.Value)
                        {
                            XElement place;
                            if (!places.TryGetValue(Name(cell.Row, cell.Column), out place)) continue;
                            var formula = place.Elements().FirstOrDefault(e => e.Name.LocalName == "f");
                            var kept = formula == null ? null : new XElement(formula);
                            Fill(place, cell);
                            // A formula that did not change keeps its links with others.
                            if (kept != null && !changed.Any(c => c.Value == cell)) place.Elements().First(e => e.Name.LocalName == "f").ReplaceWith(kept);
                        }
                        Office.Save(pair.Key.Part, content2);
                    }
                    Recalculate(book);
                    results = Results(book, changed);
                }
                return file.ToArray();
            }
        }

        static Sheet Find(Book book, string address, out int row, out int column)
        {
            var m = Regex.Match((address ?? "").Trim(), @"^(?:'?(.+?)'?!)?(\$?[A-Za-z]{1,3}\$?\d{1,7})(?::\$?[A-Za-z]{1,3}\$?\d{1,7})?$");
            var names = string.Join(", ", book.Sheets.Select(s => s.Name));
            row = column = 0;
            if (!m.Success || !Place(m.Groups[2].Value, out row, out column))
                throw new FileProblem(Lang.T("dans un classeur, old_text est l’adresse d’une cellule, par exemple {0}!B5, et new_text son nouveau contenu", book.Sheets.Count > 0 ? book.Sheets[0].Name : "Feuil1"));
            var visible = book.Sheets.Where(s => !s.Hidden).ToList();
            var name = m.Groups[1].Value.Replace("''", "'");
            var sheet = m.Groups[1].Success ? book.Sheets.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) : visible.Count == 1 ? visible[0] : null;
            if (sheet == null) throw new FileProblem(m.Groups[1].Success ? Lang.T("la feuille « {0} » n’existe pas. Feuilles : {1}", name, names) : Lang.T("ce classeur a plusieurs feuilles : écris par exemple {0}!B5. Feuilles : {1}", book.Sheets[0].Name, names));
            return sheet;
        }

        static bool Inside(string range, int row, int column, out bool first)
        {
            int top, left, bottom, right;
            var ends = range.Split(':');
            first = false;
            if (!Place(ends[0], out top, out left) || !Place(ends[ends.Length - 1], out bottom, out right)) return false;
            first = row == top && column == left;
            return row >= top && row <= bottom && column >= left && column <= right;
        }

        // Refuses the cells that Excel ties to others: a change there would be lost, or would spoil the file.
        static void Check(Book book, Sheet sheet, XDocument root, int row, int column)
        {
            bool first;
            var name = Name(row, column);
            foreach (var merged in Office.All(root, "mergeCell"))
                if (Inside(Office.Of(merged, "ref") ?? "", row, column, out first) && !first) throw new FileProblem(Lang.T("{0} fait partie des cellules fusionnées {1} : écris dans la première", name, Office.Of(merged, "ref")));
            foreach (var cell in sheet.Cells.Values)
                if (cell.Odd && cell.Range != null && cell.Range.Contains(":") && Inside(cell.Range, row, column, out first))
                    throw new FileProblem(Lang.T("la formule de {0} sert à d’autres cellules ({1}) : seul Excel peut la changer", name, cell.Range));
            if (book.Grids.Any(g => g.Sheet == sheet && g.Head > 0 && row == g.Top && column >= g.Left && column <= g.Right))
                throw new FileProblem(Lang.T("{0} est le titre d’une colonne d’un tableau Excel : seul Excel peut le changer", name));
        }

        // Gives each cell that shares the formula of this one its own copy of it.
        static void Unshare(Sheet sheet, XDocument root, Cell first)
        {
            if (first == null || first.Group < 0 || first.Range == null) return;
            var group = sheet.Cells.Values.Where(c => c.Group == first.Group).ToDictionary(c => Name(c.Row, c.Column));
            foreach (var place in Office.All(root, "c"))
            {
                Cell cell;
                var formula = place.Elements().FirstOrDefault(e => e.Name.LocalName == "f");
                if (formula == null || !group.TryGetValue(Office.Of(place, "r") ?? "", out cell)) continue;
                formula.ReplaceWith(new XElement(formula.Name, cell.Formula));
                cell.Group = -1;
                cell.Range = null;
            }
        }

        // The element of a cell, made in its place if it is missing. A new one looks like the cell above.
        static XElement PlaceOf(Sheet sheet, XDocument root, Cell cell)
        {
            var data = Office.All(root, "sheetData").First();
            var main = data.Name.Namespace;
            int next = 0;
            XElement row = null, after = null;
            foreach (var each in data.Elements().Where(e => e.Name.LocalName == "row"))
            {
                next = Office.Of(each, "r") == null ? next + 1 : int.Parse(Office.Of(each, "r"), Invariant);
                if (next == cell.Row) row = each;
                if (next >= cell.Row) break;
                after = each;
            }
            if (row == null)
            {
                row = new XElement(main + "row", new XAttribute("r", cell.Row));
                if (after == null) data.AddFirst(row); else after.AddAfterSelf(row);
            }
            row.SetAttributeValue("spans", null);
            XElement place = null, left = null;
            next = 0;
            foreach (var each in row.Elements().Where(e => e.Name.LocalName == "c"))
            {
                int ignored;
                if (Office.Of(each, "r") == null) next++; else Place(Office.Of(each, "r"), out ignored, out next);
                if (Office.Of(each, "r") == null) each.SetAttributeValue("r", Name(cell.Row, next));
                if (next == cell.Column) place = each;
                if (next >= cell.Column) break;
                left = each;
            }
            if (place != null) return place;
            place = new XElement(main + "c", new XAttribute("r", Name(cell.Row, cell.Column)));
            var above = sheet.At(cell.Row - 1, cell.Column);
            // The first row of data does not look like the titles above it.
            if (above != null && above.Style > 0 && cell.Row > 2) place.SetAttributeValue("s", above.Style);
            if (left == null) row.AddFirst(place); else left.AddAfterSelf(place);
            foreach (var size in Office.All(root, "dimension").ToList()) size.Remove();  // it is optional, and may be wrong now
            return place;
        }

        // Whether a value needs another format than the one of its cell: a number would show as a date in the place of a date.
        static bool Restyled(Format now, object value, ref string code)
        {
            bool time = now.Day || now.Hour || now.Length;
            if (!(value is double)) return false;
            if (code == Date || code == Time) return code == Date ? !now.Day : !now.Hour && !now.Length;
            if (time || now.Percent && code != null && !code.EndsWith("%", StringComparison.Ordinal)) { code = code ?? "General"; return true; }
            return code != null && (now.Decimals < 0 || code.EndsWith("%", StringComparison.Ordinal) && !now.Percent);
        }

        // The number of a style like this one, with another format for numbers.
        static int Restyle(Book book, int style, string code)
        {
            var part = Office.Linked(book.Part, "styles");
            if (part == null) return style;
            var root = Office.Load(part);
            var main = root.Root.Name.Namespace;
            int number = code == "General" ? 0 : 14;
            if (code != Date && code != "General")
            {
                var formats = Office.All(root, "numFmts").FirstOrDefault();
                if (formats == null) root.Root.AddFirst(formats = new XElement(main + "numFmts"));
                var same = formats.Elements().FirstOrDefault(f => Office.Of(f, "formatCode") == code);
                number = same != null ? int.Parse(Office.Of(same, "numFmtId"), Invariant) : Math.Max(163, formats.Elements().Select(f => int.Parse(Office.Of(f, "numFmtId") ?? "0", Invariant)).DefaultIfEmpty(0).Max()) + 1;
                if (same == null) formats.Add(new XElement(main + "numFmt", new XAttribute("numFmtId", number), new XAttribute("formatCode", code)));
                formats.SetAttributeValue("count", formats.Elements().Count());
            }
            var all = Office.All(root, "cellXfs").First();
            var styles = all.Elements().Where(e => e.Name.LocalName == "xf").ToList();
            var copy = style < styles.Count ? new XElement(styles[style]) : new XElement(main + "xf");
            copy.SetAttributeValue("numFmtId", number);
            copy.SetAttributeValue("applyNumberFormat", 1);
            int found = styles.FindIndex(s => XNode.DeepEquals(s, copy));
            if (found >= 0) return found;
            styles.Last().AddAfterSelf(copy);
            all.SetAttributeValue("count", styles.Count + 1);
            Office.Save(part, root);
            book.Formats.Add(FormatOf(code == Date ? usual[14] : code));
            return styles.Count;
        }

        // Asks Excel to work everything out again when it opens the file. Its list of formulas may be wrong now, and it makes another.
        static void Recalculate(Book book)
        {
            var list = book.Part.GetRelationships().FirstOrDefault(r => r.RelationshipType.EndsWith("/calcChain", StringComparison.Ordinal));
            if (list != null)
            {
                var uri = PackUriHelper.ResolvePartUri(book.Part.Uri, list.TargetUri);
                book.Part.DeleteRelationship(list.Id);
                if (book.Part.Package.PartExists(uri)) book.Part.Package.DeletePart(uri);
            }
            var how = Office.All(book.Root, "calcPr").FirstOrDefault();
            if (how == null)
            {
                how = new XElement(book.Root.Root.Name.Namespace + "calcPr");
                book.Root.Root.Elements().Last(e => new[] { "sheets", "functionGroups", "externalReferences", "definedNames" }.Contains(e.Name.LocalName)).AddAfterSelf(how);
            }
            how.SetAttributeValue("fullCalcOnLoad", 1);
            Office.Save(book.Part, book.Root);
        }
    }
}
