// What Word.cs and Excel.cs share. The files of Office are ZIP packages of XML parts, which the .NET Framework opens by itself:
// Office does not have to be installed.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Perlia
{
    static class Office
    {
        public const string Relations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        // The limit is for files made to fill the memory once unpacked.
        public static XmlReaderSettings Safe { get { return new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 400L << 20 }; } }

        public static XDocument Load(PackagePart part)
        {
            using (var stream = part.GetStream(FileMode.Open, FileAccess.Read))
            using (var xml = XmlReader.Create(stream, Safe)) return XDocument.Load(xml, LoadOptions.PreserveWhitespace);
        }

        public static void Save(PackagePart part, XDocument content)
        {
            using (var stream = part.GetStream(FileMode.Create, FileAccess.Write))
            using (var xml = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) })) content.Save(xml);
        }

        public static PackagePart Linked(PackagePart part, string kind)
        {
            var link = part.GetRelationships().FirstOrDefault(r => r.TargetMode == TargetMode.Internal && r.RelationshipType.EndsWith("/" + kind, StringComparison.Ordinal));
            return link == null ? null : part.Package.GetPart(PackUriHelper.ResolvePartUri(part.Uri, link.TargetUri));
        }

        public static string Of(XElement element, string attribute)
        {
            var found = element.Attributes().FirstOrDefault(a => a.Name.LocalName == attribute);
            return found == null ? null : found.Value;
        }

        public static IEnumerable<XElement> All(XContainer from, string name) { return from.Descendants().Where(e => e.Name.LocalName == name); }

        public static PackagePart Add(Package package, string path, string type) { return package.CreatePart(new Uri(path, UriKind.Relative), type, CompressionOption.Normal); }

        // Leaves the name of this program in a file, where Office leaves its own.
        public static void Sign(Package package)
        {
            XNamespace about = "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties";
            var part = Add(package, "/docProps/app.xml", "application/vnd.openxmlformats-officedocument.extended-properties+xml");
            package.CreateRelationship(part.Uri, TargetMode.Internal, Relations + "/extended-properties", "rId2");
            Save(part, new XDocument(new XElement(about + "Properties", new XElement(about + "Application", "Perlia"))));
        }

        // Whether this program wrote a file, and no other has saved it since.
        public static bool Signed(byte[] bytes)
        {
            try
            {
                using (var package = Package.Open(new MemoryStream(bytes), FileMode.Open, FileAccess.Read))
                {
                    var link = package.GetRelationships().FirstOrDefault(r => r.RelationshipType.EndsWith("/extended-properties", StringComparison.Ordinal));
                    return link != null && All(Load(package.GetPart(PackUriHelper.ResolvePartUri(new Uri("/", UriKind.Relative), link.TargetUri))), "Application").Any(a => a.Value == "Perlia");
                }
            }
            catch (FileFormatException) { return false; }
            catch (XmlException) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        // What a file cannot hold is taken out.
        public static string Clean(string text) { return Regex.Replace(text, @"[\x00-\x08\x0B\x0C\x0E-\x1F\uFFFE\uFFFF]|[\uD800-\uDBFF](?![\uDC00-\uDFFF])|(?<![\uD800-\uDBFF])[\uDC00-\uDFFF]", ""); }

        // The cells of a row between bars. A bar with a backslash before it belongs to the text.
        public static List<string> Bars(string row)
        {
            row = row.Trim();
            if (row.StartsWith("|", StringComparison.Ordinal)) row = row.Substring(1);
            if (Regex.IsMatch(row, @"(?<!\\)\|$")) row = row.Substring(0, row.Length - 1);
            return Regex.Split(row, @"(?<!\\)\|").Select(c => c.Replace("\\|", "|").Trim()).ToList();
        }

        public static bool Ruled(string line) { return line.Contains("|") && Regex.IsMatch(line, @"^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?\s*$"); }
    }
}
