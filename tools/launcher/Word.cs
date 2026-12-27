// Word documents (.docx): writes new ones from Markdown, and changes a passage of one without touching the rest of the file
// or its look. Documents.cs reads them.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Perlia
{
    static class Word
    {
        const string Types = "application/vnd.openxmlformats-officedocument.wordprocessingml.";
        const int Levels = 6;  // of titles and of lists
        static readonly XNamespace Main = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

        static XElement Node(string name, params object[] content) { return new XElement(Main + name, content); }
        static XAttribute With(string name, object value) { return new XAttribute(Main + name, value); }
        static XElement Value(string name, object value) { return Node(name, With("val", value)); }

        // ---- Writing ----

        // How a piece of text looks.
        struct Look { public bool Bold, Italic, Struck, Code; }

        // A list with numbers, at one level: its number in the file, and the last one it has written.
        sealed class Count { public int Id, Last; }

        // The numbered lists of a document, each with the number where it starts.
        sealed class Lists
        {
            public readonly List<KeyValuePair<int, int>> Starts = new List<KeyValuePair<int, int>>();  // level, start
            readonly Count[] open = new Count[Levels];

            // The list that an item belongs to: the one that is open if the numbers follow each other.
            public int Of(int level, int number)
            {
                Close(level + 1);
                if (open[level] == null || open[level].Last + 1 != number)
                {
                    Starts.Add(new KeyValuePair<int, int>(level, number));
                    open[level] = new Count { Id = Starts.Count + 1 };  // the first one is for bullets
                }
                open[level].Last = number;
                return open[level].Id;
            }

            public void Close(int level) { for (; level < Levels; level++) open[level] = null; }
        }

        // "sources" are the titles and addresses of pages to list at the end, which become links.
        public static byte[] Write(string markdown, IEnumerable<KeyValuePair<string, string>> sources = null)
        {
            var lists = new Lists();
            var pictures = new List<byte[]>();
            var body = Node("body", Blocks(markdown, lists, pictures));
            bool metric = RegionInfo.CurrentRegion.IsMetric;
            using (var file = new MemoryStream())
            {
                using (var package = Package.Open(file, FileMode.Create, FileAccess.ReadWrite))
                {
                    var main = Office.Add(package, "/word/document.xml", Types + "document.main+xml");
                    package.CreateRelationship(main.Uri, TargetMode.Internal, Office.Relations + "/officeDocument", "rId1");
                    Office.Sign(package);
                    for (int i = 0; i < pictures.Count; i++)
                    {
                        var picture = Office.Add(package, "/word/media/image" + (i + 1) + ".png", "image/png");
                        using (var stream = picture.GetStream()) stream.Write(pictures[i], 0, pictures[i].Length);
                        main.CreateRelationship(picture.Uri, TargetMode.Internal, Office.Relations + "/image", "picture" + (i + 1));
                    }
                    foreach (var source in sources ?? new KeyValuePair<string, string>[0])
                    {
                        var link = main.CreateRelationship(new Uri(source.Value), TargetMode.External, Office.Relations + "/hyperlink");
                        body.Add(Node("p", Node("pPr", Node("spacing", With("after", 60))), Runs(source.Key + " ", new Look()),
                            Node("hyperlink", new XAttribute((XNamespace)Office.Relations + "id", link.Id), Node("r", Node("rPr", Value("color", "0563C1"), Value("u", "single")), Words(source.Value)))));
                    }
                    // A table cannot be the last thing in a document.
                    if (!body.Elements().Any() || body.Elements().Last().Name.LocalName == "tbl") body.Add(Node("p"));
                    body.Add(Node("sectPr", Node("pgSz", With("w", metric ? 11906 : 12240), With("h", metric ? 16838 : 15840)),
                        Node("pgMar", With("top", 1417), With("right", 1417), With("bottom", 1417), With("left", 1417), With("header", 708), With("footer", 708), With("gutter", 0))));
                    Office.Save(main, new XDocument(Node("document", new XAttribute(XNamespace.Xmlns + "w", Main), new XAttribute(XNamespace.Xmlns + "r", Office.Relations), body)));
                    var styles = Office.Add(package, "/word/styles.xml", Types + "styles+xml");
                    main.CreateRelationship(new Uri("styles.xml", UriKind.Relative), TargetMode.Internal, Office.Relations + "/styles");
                    Office.Save(styles, new XDocument(Styles()));
                    var numbering = Office.Add(package, "/word/numbering.xml", Types + "numbering+xml");
                    main.CreateRelationship(new Uri("numbering.xml", UriKind.Relative), TargetMode.Internal, Office.Relations + "/numbering");
                    Office.Save(numbering, new XDocument(Numbering(lists)));
                }
                return file.ToArray();
            }
        }

        const string Item = @"^(\s*)([-*+•]|\d{1,4}[.)])\s+(.*)$", Heading = @"^\s{0,3}(#{1,6})\s+(.*?)\s*#*$";

        // A paragraph with a PNG picture, no larger than the page.
        static XElement Picture(byte[] png, int number)
        {
            const string Place = "http://schemas.openxmlformats.org/drawingml/2006/";
            XNamespace word = Place + "wordprocessingDrawing", art = Place + "main", picture = Place + "picture";
            double width = png[18] << 8 | png[19], height = png[22] << 8 | png[23], scale = Math.Min(5040000 / width, 5760000 / height);  // 14 by 16 cm, 360,000 units each
            object[] size = { new XAttribute("cx", (long)(width * scale)), new XAttribute("cy", (long)(height * scale)) };
            var name = new[] { new XAttribute("id", number), new XAttribute("name", Lang.T("Dessin") + " " + number) };
            return Node("p", Node("r", Node("drawing", new XElement(word + "inline", new XElement(word + "extent", size), new XElement(word + "docPr", name),
                new XElement(art + "graphic", new XElement(art + "graphicData", new XAttribute("uri", picture.NamespaceName),
                    new XElement(picture + "pic",
                        new XElement(picture + "nvPicPr", new XElement(picture + "cNvPr", name), new XElement(picture + "cNvPicPr")),
                        new XElement(picture + "blipFill", new XElement(art + "blip", new XAttribute((XNamespace)Office.Relations + "embed", "picture" + number)), new XElement(art + "stretch", new XElement(art + "fillRect"))),
                        new XElement(picture + "spPr", new XElement(art + "xfrm", new XElement(art + "off", new XAttribute("x", 0), new XAttribute("y", 0)), new XElement(art + "ext", size)),
                            new XElement(art + "prstGeom", new XAttribute("prst", "rect"), new XElement(art + "avLst"))))))))));
        }

        static bool Barred(string line) { return Regex.IsMatch(line, @"^\s*\|.*[^\\\s].*\|.*\|\s*$"); }

        // The same subset of Markdown as the window shows (Launcher.Markdown), and a little more.
        static IEnumerable<XElement> Blocks(string markdown, Lists lists, List<byte[]> pictures)
        {
            var lines = markdown.Replace("\r", "").Split('\n');
            var margins = new List<int>();  // of the open lists, from the left
            var plain = new List<string>();
            for (int i = 0; i <= lines.Length; i++)
            {
                var line = i < lines.Length ? lines[i].TrimEnd() : "";
                Match fence = Regex.Match(line, @"^\s*(`{3,}|~{3,})[^`]*$"), item = Regex.Match(line, Item), heading = Regex.Match(line, Heading), quote = Regex.Match(line, @"^\s{0,3}>\s?(.*)$");
                bool bare = Barred(line) && i + 1 < lines.Length && Barred(lines[i + 1]) && !Office.Ruled(lines[i + 1]);  // the line under the titles was forgotten
                bool table = bare || line.Contains("|") && i + 1 < lines.Length && Office.Ruled(lines[i + 1]), rule = Regex.IsMatch(line, @"^\s*([-*_])(\s*\1){2,}$");
                if (plain.Count > 0 && (line.Length == 0 || fence.Success || item.Success || heading.Success || quote.Success || table || rule))
                {
                    // Lines without an empty one between them, such as those of an address, are one paragraph.
                    bool inside = margins.Count > 0 && Regex.IsMatch(plain[0], @"^\s{2,}");
                    if (!inside) { margins.Clear(); lists.Close(0); }
                    yield return Node("p", inside ? Node("pPr", Value("pStyle", "ListParagraph"), Node("ind", With("left", 720 * Math.Min(margins.Count, Levels)))) : null, Lines(plain.Select(l => l.Trim()), new Look()));
                    plain.Clear();
                }
                if (line.Length == 0) continue;
                if (fence.Success)
                {
                    var end = new Regex(@"^\s*" + fence.Groups[1].Value[0] + "{" + fence.Groups[1].Length + @",}\s*$");
                    int margin = line.Length - line.TrimStart().Length;
                    var code = new List<string>();
                    for (i++; i < lines.Length && !end.IsMatch(lines[i]); i++) code.Add(Regex.Replace(lines[i], @"^\s{0," + margin + "}", ""));
                    while (code.Count > 0 && code.Last().Trim().Length == 0) code.RemoveAt(code.Count - 1);
                    var drawn = Drawing.Starts(Regex.Match(line, @"^\s*[`~]+\s*(\S*)").Groups[1].Value, code) ? Drawing.In(code) : null;
                    var drawing = drawn == null ? null : Drawing.Of(drawn).Result;
                    if (drawing != null)
                    {
                        pictures.Add(drawing.Picture);
                        yield return Picture(drawing.Picture, pictures.Count);
                    }
                    else yield return Node("p", Node("pPr", Value("pStyle", "Code")), Lines(code, new Look { Code = true }, true));
                }
                else if (table)
                {
                    var rows = new List<string> { line };
                    var ruled = bare ? Office.Bars(line).Select(c => "---").ToList() : Office.Bars(lines[i + 1]);
                    for (i += bare ? 1 : 2; i < lines.Length && lines[i].Contains("|"); i++) rows.Add(lines[i]);
                    i--;
                    yield return Table(rows.Select(Office.Bars).ToList(), ruled);
                    yield return Node("p", Node("pPr", Node("spacing", With("after", 60))));  // or two tables would become one
                }
                else if (rule) yield return Node("p", Node("pPr", Node("pBdr", Node("bottom", With("val", "single"), With("sz", 6), With("space", 1), With("color", "BFBFBF")))));
                else if (heading.Success)
                {
                    margins.Clear();
                    lists.Close(0);
                    yield return Node("p", Node("pPr", Value("pStyle", "Heading" + heading.Groups[1].Length)), Runs(heading.Groups[2].Value, new Look()));
                }
                else if (quote.Success)
                {
                    var said = new List<string> { quote.Groups[1].Value };
                    for (; i + 1 < lines.Length && Regex.IsMatch(lines[i + 1], @"^\s{0,3}>"); i++) said.Add(Regex.Replace(lines[i + 1], @"^\s{0,3}>\s?", ""));
                    yield return Node("p", Node("pPr", Value("pStyle", "Quote")), Lines(said, new Look()));
                }
                else if (item.Success)
                {
                    int margin = item.Groups[1].Value.Replace("\t", "    ").Length;
                    while (margins.Count > 0 && margins.Last() > margin) margins.RemoveAt(margins.Count - 1);
                    if (margins.Count == 0 || margins.Last() < margin) margins.Add(margin);
                    int level = Math.Min(margins.Count, Levels) - 1, number;
                    int id = int.TryParse(item.Groups[2].Value.TrimEnd('.', ')'), out number) ? lists.Of(level, number) : 1;
                    if (id == 1) lists.Close(level + 1);
                    var text = Regex.Replace(Regex.Replace(item.Groups[3].Value, @"^\[ \]\s", "☐ "), @"^\[[xX]\]\s", "☑ ");
                    yield return Node("p", Node("pPr", Value("pStyle", "ListParagraph"), Node("numPr", Value("ilvl", level), Value("numId", id))), Runs(text, new Look()));
                }
                else plain.Add(line);
            }
        }

        static XElement Table(List<List<string>> rows, List<string> ruled)
        {
            int columns = rows.Max(r => r.Count);
            var table = Node("tbl", Node("tblPr", Value("tblStyle", "TableGrid"), Node("tblW", With("w", 5000), With("type", "pct")), Node("tblLook", With("firstRow", 1), With("noHBand", 1), With("noVBand", 1))),
                Node("tblGrid", Enumerable.Range(0, columns).Select(c => Node("gridCol", With("w", 9072 / columns)))));
            for (int i = 0; i < rows.Count; i++)
            {
                var row = Node("tr", Node("trPr", Node("cantSplit"), i == 0 ? Node("tblHeader") : null));
                for (int column = 0; column < columns; column++)
                {
                    var rule = column < ruled.Count ? ruled[column] : "";
                    var side = rule.EndsWith(":", StringComparison.Ordinal) ? rule.StartsWith(":", StringComparison.Ordinal) ? "center" : "right" : null;
                    row.Add(Node("tc", Node("tcPr", Node("tcW", With("w", 0), With("type", "auto")), i == 0 ? Node("shd", With("val", "clear"), With("color", "auto"), With("fill", "EDEFF2")) : null),
                        Node("p", Node("pPr", Node("spacing", With("before", 40), With("after", 40)), side == null ? null : Value("jc", side)), Runs(column < rows[i].Count ? rows[i][column] : "", new Look { Bold = i == 0 }))));
                }
                table.Add(row);
            }
            return table;
        }

        static IEnumerable<XElement> Lines(IEnumerable<string> lines, Look look, bool exact = false)
        {
            bool first = true;
            foreach (var line in lines)
            {
                if (!first) yield return Node("r", Node("br"));
                first = false;
                if (exact) foreach (var run in Run(line, look)) yield return run;
                else foreach (var run in Runs(line, look)) yield return run;
            }
        }

        // Bold, italic, struck and code. A link keeps its text and its address: the model may have made the address up.
        static IEnumerable<XElement> Runs(string text, Look look)
        {
            foreach (var part in Regex.Split(text, @"(\*\*\*[^*]+\*\*\*|\*\*.+?\*\*|~~.+?~~|``.+?``|`[^`]+`|\[[^\[\]]+\]\(https?://[^\s()]+(?:\([^\s()]*\)[^\s()]*)*\)|(?<![\w*])\*[^*\s][^*]*\*(?![\w*])|<br\s*/?>)", RegexOptions.IgnoreCase))
            {
                if (part.Length == 0) continue;
                Match m;
                var inner = look;
                if ((m = Regex.Match(part, @"^(\*{1,3}|~~)([^*\s].*?|[^*\s])\1$")).Success)
                {
                    var mark = m.Groups[1].Value;
                    inner.Struck |= mark == "~~";
                    inner.Bold |= mark == "**" || mark == "***";
                    inner.Italic |= mark == "*" || mark == "***";
                    foreach (var run in Runs(m.Groups[2].Value, inner)) yield return run;
                }
                else if ((m = Regex.Match(part, "^(`+)(.+)\\1$")).Success)
                {
                    inner.Code = true;
                    foreach (var run in Run(m.Groups[2].Value.Trim(), inner)) yield return run;
                }
                else if ((m = Regex.Match(part, @"^\[([^\[\]]+)\]\((.+)\)$")).Success)
                    foreach (var run in Run(m.Groups[1].Value == m.Groups[2].Value ? m.Groups[1].Value : m.Groups[1].Value + " (" + m.Groups[2].Value + ")", look)) yield return run;
                else if (part[0] == '<' && Regex.IsMatch(part, @"^<br\s*/?>$", RegexOptions.IgnoreCase)) yield return Node("r", Node("br"));
                else foreach (var run in Run(Regex.Replace(part, @"\\([*_`~#|\[\]])", "$1"), look)) yield return run;
            }
        }

        // Word shows emoji in color with their own font.
        static IEnumerable<XElement> Run(string text, Look look)
        {
            int start = 0;
            foreach (Match m in Emoji.Of(text))
            {
                if (m.Index > start) yield return Plain(text.Substring(start, m.Index - start), look);
                yield return Node("r", Node("rPr", Node("rFonts", With("ascii", "Segoe UI Emoji"), With("hAnsi", "Segoe UI Emoji"), With("eastAsia", "Segoe UI Emoji"), With("cs", "Segoe UI Emoji"))), Words(m.Value));
                start = m.Index + m.Length;
            }
            if (start < text.Length) yield return Plain(text.Substring(start), look);
        }

        static XElement Plain(string text, Look look)
        {
            var how = Node("rPr", look.Code ? Node("rFonts", With("ascii", "Consolas"), With("hAnsi", "Consolas"), With("cs", "Consolas")) : null, look.Bold ? Node("b") : null, look.Italic ? Node("i") : null, look.Struck ? Node("strike") : null,
                look.Code ? Node("noProof") : null, look.Code ? Value("sz", 20) : null);
            return Node("r", how.HasElements ? how : null, Words(text));
        }

        // The text of a run, where tabs and new lines have their own elements.
        static IEnumerable<XElement> Words(string text)
        {
            foreach (var part in Regex.Split(Office.Clean(text), "(\t|\n)"))
                if (part == "\t") yield return Node("tab");
                else if (part == "\n") yield return Node("br");
                else if (part.Length > 0) yield return Node("t", new XAttribute(XNamespace.Xml + "space", "preserve"), part);
        }

        static XElement Styles()
        {
            // The first content is the style of the next paragraph, if it is another one.
            Func<string, string, string, object[], XElement> style = (id, name, parent, content) => Node("style", With("type", "paragraph"), With("styleId", id), Value("name", name), parent == null ? null : Value("basedOn", parent), content[0], Value("qFormat", 1), content.Skip(1));
            var sizes = new[] { 32, 27, 24, 22, 22, 22 };  // in half points
            var side = new[] { "top", "left", "bottom", "right", "insideH", "insideV" };
            var normal = style("Normal", "Normal", null, new object[1]);
            normal.Add(With("default", 1));
            return Node("styles",
                Node("docDefaults",
                    Node("rPrDefault", Node("rPr", Node("rFonts", With("ascii", "Calibri"), With("hAnsi", "Calibri"), With("eastAsia", "Calibri"), With("cs", "Calibri")), Value("sz", 22), Value("szCs", 22), Node("lang", With("val", Lang.Culture.Name)))),
                    Node("pPrDefault", Node("pPr", Node("spacing", With("after", 160), With("line", 264), With("lineRule", "auto"))))),
                normal,
                Enumerable.Range(1, Levels).Select(n => style("Heading" + n, "heading " + n, "Normal", new object[] { Value("next", "Normal"),
                    Node("pPr", Node("keepNext"), Node("keepLines"), Node("spacing", With("before", n < 3 ? 320 : 240), With("after", n < 3 ? 120 : 80)), Value("outlineLvl", n - 1)),
                    Node("rPr", Node("b"), n > 4 ? Node("i") : null, Value("color", "1F3A5F"), Value("sz", sizes[n - 1])) })),
                style("ListParagraph", "List Paragraph", "Normal", new object[] { null, Node("pPr", Node("contextualSpacing")) }),
                style("Quote", "Quote", "Normal", new object[] { null, Node("pPr", Node("pBdr", Node("left", With("val", "single"), With("sz", 18), With("space", 10), With("color", "C5CAD1"))), Node("ind", With("left", 340))), Node("rPr", Value("color", "4A5058")) }),
                style("Code", "Code", "Normal", new object[] { null, Node("pPr", Node("shd", With("val", "clear"), With("color", "auto"), With("fill", "F3F4F6")), Node("spacing", With("line", 240), With("lineRule", "auto"))) }),
                Node("style", With("type", "table"), With("default", 1), With("styleId", "TableNormal"), Value("name", "Normal Table"),
                    Node("tblPr", Node("tblInd", With("w", 0), With("type", "dxa")), Node("tblCellMar", Node("top", With("w", 0), With("type", "dxa")), Node("left", With("w", 108), With("type", "dxa")), Node("bottom", With("w", 0), With("type", "dxa")), Node("right", With("w", 108), With("type", "dxa"))))),
                Node("style", With("type", "table"), With("styleId", "TableGrid"), Value("name", "Table Grid"), Value("basedOn", "TableNormal"),
                    Node("pPr", Node("spacing", With("after", 0), With("line", 240), With("lineRule", "auto"))),
                    Node("tblPr", Node("tblBorders", side.Select(s => Node(s, With("val", "single"), With("sz", 4), With("space", 0), With("color", "BFC4CA")))))));
        }

        static XElement Numbering(Lists lists)
        {
            var bullets = new[] { "•", "◦", "▪" };
            var signs = new[] { "decimal", "lowerLetter", "lowerRoman" };
            Func<bool, int, XElement> level = (number, i) => Node("lvl", With("ilvl", i), Value("start", 1), Value("numFmt", number ? signs[i % 3] : "bullet"), Value("lvlText", number ? "%" + (i + 1) + "." : bullets[i % 3]), Value("lvlJc", "left"),
                Node("pPr", Node("ind", With("left", 720 * (i + 1)), With("hanging", 360))));
            Func<int, bool, XElement> model = (id, number) => Node("abstractNum", With("abstractNumId", id), Value("multiLevelType", "hybridMultilevel"), Enumerable.Range(0, Levels).Select(i => level(number, i)));
            return Node("numbering", model(0, false), model(1, true), Node("num", With("numId", 1), Value("abstractNumId", 0)),
                lists.Starts.Select((start, i) => Node("num", With("numId", i + 2), Value("abstractNumId", 1), Node("lvlOverride", With("ilvl", start.Key), Value("startOverride", start.Value)))));
        }

        // ---- Changing a passage ----

        // A piece of a paragraph: a text, or the sign that stands for a tab or a new line.
        sealed class Piece { public XElement Element; public string Text; public int At; }

        // Quotes, dashes and spaces that the model writes in another way than Word does.
        static string Alike(string text)
        {
            const string from = "\u00A0\u202F\u2007’‘“”\u2011", to = "   ''\"\"-";
            return new string(text.Select(c => from.IndexOf(c) < 0 ? c : to[from.IndexOf(c)]).ToArray());
        }

        static readonly string[] hidden = { "del", "moveFrom", "Fallback", "pPrChange", "rPrChange" };

        static List<Piece> Pieces(XElement paragraph)
        {
            var pieces = new List<Piece>();
            int at = 0;
            Action<XElement> walk = null;
            walk = element =>
            {
                foreach (var each in element.Elements())
                {
                    var name = each.Name.LocalName;
                    if (hidden.Contains(name) || name == "p" || name == "pPr") continue;  // the text of a frame has its own paragraphs
                    var text = each.Name.Namespace != paragraph.Name.Namespace || name != "t" && element.Name.LocalName != "r" ? null : name == "t" ? each.Value : name == "tab" ? "\t" : name == "br" || name == "cr" ? "\n" : name == "noBreakHyphen" ? "-" : null;
                    if (text == null) { walk(each); continue; }
                    pieces.Add(new Piece { Element = each, Text = text, At = at });
                    at += text.Length;
                }
            };
            walk(paragraph);
            return pieces;
        }

        // Replaces a passage of one paragraph. What does not change in it keeps its look. New lines after the end of the
        // paragraph become paragraphs like it.
        public static byte[] Edit(byte[] bytes, string old, string fresh)
        {
            // The marks that Documents.cs adds when it reads the file.
            const string Marks = @"^\s*(?:#{1,6}|-)\s+";
            old = (old ?? "").Replace("\r", "").Trim('\n');
            fresh = (fresh ?? "").Replace("\r", "").Trim('\n');
            if (old.Trim().Length == 0) throw new FileProblem(Lang.T("old_text est vide : recopie le passage à remplacer"));
            using (var file = new MemoryStream())
            {
                file.Write(bytes, 0, bytes.Length);
                using (var package = Package.Open(file, FileMode.Open, FileAccess.ReadWrite))
                {
                    var link = package.GetRelationships().First(r => r.RelationshipType.EndsWith("/officeDocument", StringComparison.Ordinal));
                    var part = package.GetPart(PackUriHelper.ResolvePartUri(new Uri("/", UriKind.Relative), link.TargetUri));
                    var root = Office.Load(part);
                    var paragraphs = Office.All(root, "p").Where(p => p.Name.Namespace == root.Root.Name.Namespace && !p.Ancestors().Any(a => hidden.Contains(a.Name.LocalName))).ToList();
                    int at;
                    var found = Search(paragraphs, old, out at);
                    if (found == null && Regex.IsMatch(old, Marks))
                    {
                        found = Search(paragraphs, old = Regex.Replace(old, Marks, ""), out at);
                        fresh = Regex.Replace(fresh, Marks, "");
                    }
                    if (found == null)
                        throw new FileProblem(Lang.T("old_text est introuvable dans le document. Recopie à l’identique un passage d’un seul paragraphe, ou d’une seule case d’un tableau, sans les barres"));

                    var pieces = Pieces(found);
                    var text = string.Concat(pieces.Select(p => p.Text));
                    // The lines after the first become paragraphs if the passage ends its own.
                    var more = new string[0];
                    if (at + old.Length == text.TrimEnd().Length && fresh.Contains("\n") && !old.Contains("\n"))
                    {
                        more = fresh.Split('\n').Skip(1).Where(l => l.Trim().Length > 0).ToArray();
                        fresh = fresh.Substring(0, fresh.IndexOf('\n')).TrimEnd();
                    }
                    int start = 0, end = 0;
                    while (start < old.Length && start < fresh.Length && Alike(old[start].ToString()) == Alike(fresh[start].ToString())) start++;
                    while (end < old.Length - start && end < fresh.Length - start && Alike(old[old.Length - 1 - end].ToString()) == Alike(fresh[fresh.Length - 1 - end].ToString())) end++;
                    Replace(pieces, at + start, at + old.Length - end, fresh.Substring(start, fresh.Length - start - end));
                    if (more.Length > 0) Continue(part, found, more);
                    Office.Save(part, root);
                }
                return file.ToArray();
            }
        }

        // The only paragraph with these words, and where they start in it. Null if there is none.
        static XElement Search(List<XElement> paragraphs, string words, out int at)
        {
            XElement found = null;
            words = Alike(words);
            at = -1;
            foreach (var paragraph in paragraphs)
            {
                var text = Alike(string.Concat(Pieces(paragraph).Select(p => p.Text)));
                int first = text.IndexOf(words, StringComparison.Ordinal);
                if (first < 0) continue;
                if (found != null || text.IndexOf(words, first + 1, StringComparison.Ordinal) >= 0) throw new FileProblem(Lang.T("old_text apparaît plusieurs fois. Ajoute les mots voisins, dans le même paragraphe, pour désigner un seul passage"));
                found = paragraph;
                at = first;
            }
            return found;
        }

        static void Replace(List<Piece> pieces, int from, int to, string text)
        {
            if (from == to && text.Length == 0) return;
            // New words look like those they replace, or like those just before.
            var host = pieces.FirstOrDefault(p => p.At + p.Text.Length > from && p.At < to && p.Element.Name.LocalName == "t") ??
                       pieces.LastOrDefault(p => p.At < Math.Max(from, 1) && p.Element.Name.LocalName == "t") ?? pieces.First();
            foreach (var piece in pieces.Where(p => p.At <= to && p.At + p.Text.Length >= from))
            {
                int left = Math.Max(0, Math.Min(piece.Text.Length, from - piece.At)), right = Math.Max(left, Math.Min(piece.Text.Length, to - piece.At));
                if (piece != host && left == right) continue;
                string before = piece.Text.Substring(0, left), after = piece.Text.Substring(right);
                if (piece.Element.Name.LocalName != "t")
                {
                    if (piece == host) piece.Element.AddBeforeSelf(Words(text).Select(w => Same(w, piece.Element)));
                    if (left < right) piece.Element.Remove();
                    continue;
                }
                piece.Element.ReplaceWith(Words(before + (piece == host ? text : "") + after).Select(w => Same(w, piece.Element)));
            }
        }

        // Files in the strict form have other names for the same elements.
        static XElement Same(XElement element, XElement model)
        {
            element.Name = model.Name.Namespace + element.Name.LocalName;
            return element;
        }

        // Adds paragraphs after one.
        static void Continue(PackagePart part, XElement paragraph, string[] lines)
        {
            var main = paragraph.Name.Namespace;
            var styles = Office.Linked(part, "styles");
            var known = styles == null ? new List<XElement>() : Office.All(Office.Load(styles), "style").ToList();
            var after = paragraph;
            var model = paragraph.Elements(main + "pPr").FirstOrDefault();
            bool list = model != null && Office.All(model, "numPr").Any();
            var run = Office.All(paragraph, "r").Where(r => r.Elements(main + "t").Any()).Select(r => r.Elements(main + "rPr").FirstOrDefault()).LastOrDefault();
            foreach (var line in lines)
            {
                var how = model == null ? null : new XElement(model);
                if (how != null) how.Elements(main + "sectPr").Remove();  // the end of a section stays where it is
                var look = run == null ? null : new XElement(run);
                var words = Regex.Replace(line.Trim(), @"\*\*(.+?)\*\*", "$1");
                var heading = Regex.Match(words, Heading);
                if (heading.Success)
                {
                    words = heading.Groups[2].Value;
                    var style = known.FirstOrDefault(s => s.Elements().Any(e => e.Name.LocalName == "name" && (Office.Of(e, "val") ?? "").Equals("heading " + heading.Groups[1].Length, StringComparison.OrdinalIgnoreCase)));
                    how = style == null ? null : new XElement(main + "pPr", new XElement(main + "pStyle", new XAttribute(main + "val", Office.Of(style, "styleId") ?? "")));
                    look = style != null ? null : new XElement(main + "rPr", new XElement(main + "b"));
                }
                else if (Regex.IsMatch(words, @"^[-*•]\s+")) words = Regex.Replace(words, @"^[-*•]\s+", list ? "" : "• ");
                var fresh = new XElement(main + "p", how, new XElement(main + "r", look, Words(words).Select(w => Same(w, paragraph))));
                after.AddAfterSelf(fresh);
                after = fresh;
            }
            // The mark of a section belongs to its last paragraph.
            var section = model == null ? null : model.Elements(main + "sectPr").FirstOrDefault();
            if (section == null) return;
            section.Remove();
            if (after.Elements(main + "pPr").FirstOrDefault() == null) after.AddFirst(new XElement(main + "pPr"));
            after.Element(main + "pPr").Add(section);
        }
    }
}
