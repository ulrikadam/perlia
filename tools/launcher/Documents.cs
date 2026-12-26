// Reads the text of the files attached to a question. Word files are unpacked here, and workbooks by Excel.cs. PDF files go through
// the reader that Windows uses for its own search, so that nothing has to be installed. Ocr.cs reads their
// scanned pages, and prepares pictures for the model.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace Perlia
{
    // The message completes "name : ...".
    sealed class FileProblem : Exception { public FileProblem(string message) : base(message) { } }

    static class Documents
    {
        const int Largest = 100 << 20;  // bytes

        // A name is enough for the pictures: Windows tells their formats apart.
        public static bool Picture(string name)
        {
            return Regex.IsMatch(name, @"\.(png|jpe?g|jfif|gif|webp|bmp|tiff?|heic|heif|avif)$", RegexOptions.IgnoreCase);
        }

        // Can take seconds: not for the thread of the window. The path is only a name if the content is given.
        // For scanned pages, the caller adds what About tells, with the pictures if it shows some.
        public static string Read(string path, Scan scan = null, byte[] content = null)
        {
            try
            {
                scan = scan ?? new Scan();
                var text = TextOf(path, scan, content);
                text = Regex.Replace(text.Replace("\r\n", "\n"), @"[\r\f\v\u0085\u2028\u2029]", "\n");
                text = Regex.Replace(Regex.Replace(text, @"[\x00-\x08\x0E-\x1F]", " "), @"[ \t\u00A0]*\n(?:[ \t\u00A0]*\n){2,}", "\n\n").Trim('\n', ' ');
                if (text.Length == 0 && scan.Image == null) throw new FileProblem(Lang.T("le fichier ne contient pas de texte"));
                return text;
            }
            catch (UnauthorizedAccessException) { throw new FileProblem(Lang.T("Windows refuse l’accès à ce fichier")); }
            catch (FileNotFoundException) { throw new FileProblem(Lang.T("le fichier est introuvable")); }
            catch (DirectoryNotFoundException) { throw new FileProblem(Lang.T("le fichier est introuvable")); }
            catch (IOException e) { throw new FileProblem(e.Message.TrimEnd('.')); }
            catch (Exception e)
            {
                // Files come from anywhere, and the readers fail in many ways on damaged ones.
                if (e is FileProblem || e is OperationCanceledException) throw;
                throw new FileProblem(Lang.T("le fichier est abîmé"));
            }
        }

        public static byte[] Load(string path)
        {
            // Word keeps the files it shows open for writing.
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (file.Length > Largest) throw new FileProblem(Lang.T("le fichier dépasse 100 Mo"));
                var bytes = new byte[file.Length];
                for (int at = 0, got; at < bytes.Length; at += got)
                    if ((got = file.Read(bytes, at, bytes.Length - at)) == 0) throw new EndOfStreamException();
                return bytes;
            }
        }

        static string TextOf(string path, Scan scan, byte[] content)
        {
            if (content == null && Directory.Exists(path)) throw new FileProblem(Lang.T("c’est un dossier. Ouvrez-le et déposez ses fichiers"));
            var bytes = content ?? Load(path);
            Encoding encoding;
            if (bytes.Length == 0) throw new FileProblem(Lang.T("le fichier est vide"));
            var kind = Path.GetExtension(path).ToLowerInvariant();
            var start = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 5));
            string text = start == "%PDF-" || kind == ".pdf" ? Pdf(bytes, scan) : Picture(path) ? Seen(bytes, scan) : start.StartsWith("PK", StringComparison.Ordinal) ? Unpacked(bytes)
                        : start == "{\\rtf" ? null : Decode(bytes, out encoding);
            if (text != null) return text;
            switch (kind)
            {
                case ".docx": case ".docm": case ".xlsx": case ".xlsm":
                    // An encrypted file has the envelope of the older formats.
                    throw new FileProblem(bytes[0] == 0xD0 && bytes[1] == 0xCF ? Lang.T("le fichier est protégé par un mot de passe") : Lang.T("le fichier est abîmé"));
                case ".doc": case ".rtf": case ".odt":
                    throw new FileProblem(Lang.T("ce format ne se lit pas ici. Ouvrez-le dans Word et enregistrez-le en .docx"));
                case ".xls": case ".xlsb": case ".ods":
                    throw new FileProblem(Lang.T("ce format ne se lit pas ici. Ouvrez-le dans Excel et enregistrez-le en .xlsx"));
                case ".pptx": case ".ppt": case ".odp":
                    throw new FileProblem(Lang.T("les présentations ne se lisent pas ici. Enregistrez-la en PDF"));
                default: throw new FileProblem(Lang.T("ce n’est ni un texte, ni un document Word ou Excel, ni un PDF, ni une image"));
            }
        }

        // Returns null if this is not text. The encoding is the one to write the file again, with its mark if it had one.
        public static string Decode(byte[] bytes, out Encoding encoding)
        {
            encoding = bytes.Length > 1 && bytes[0] == 0xFF && bytes[1] == 0xFE ? new UnicodeEncoding(false, true)
                     : bytes.Length > 1 && bytes[0] == 0xFE && bytes[1] == 0xFF ? new UnicodeEncoding(true, true)
                     : (Encoding)new UTF8Encoding(bytes.Length > 2 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, true);
            int mark = encoding.GetPreamble().Length;
            if (encoding is UTF8Encoding && Array.IndexOf(bytes, (byte)0) >= 0) return null;
            string text;
            try { text = encoding.GetString(bytes, mark, bytes.Length - mark); }
            catch (DecoderFallbackException)
            {
                encoding = Encoding.Default;  // Excel still writes CSV files this way
                text = encoding.GetString(bytes);
            }
            int odd = text.Count(c => c < ' ' && c != '\t' && c != '\n' && c != '\r' && c != '\f');
            return odd > text.Length / 100 ? null : text;
        }

        // An estimate of the tokens in a text, rather high than low. Stops at the limit and tells where.
        public static int Tokens(string text, int limit, out int end)
        {
            double count = 0;
            char before = ' ';
            bool inside = false;  // a word in Latin letters
            for (end = 0; end < text.Length; end++)
            {
                char c = text[end];
                bool letter = char.IsLetter(c), latin = letter && c < 0x250;
                double cost = latin ? (!inside ? 0.9 : char.IsUpper(c) ? 0.5 : 0.1)
                            : letter ? 0.6
                            : c == '\n' ? (before == '\n' ? 0 : 0.9)
                            : char.IsWhiteSpace(c) ? (char.IsWhiteSpace(before) ? 0.03 : 0)
                            : 1;  // each digit is a token
                if (count + cost > limit) break;
                count += cost;
                inside = latin;
                before = c;
            }
            return (int)Math.Ceiling(count);
        }

        // The start of a text, up to a number of tokens, cut between two words.
        public static string Start(string text, int tokens)
        {
            int end;
            Tokens(text, tokens, out end);
            if (end == text.Length) return text;
            int space = end == 0 ? -1 : text.LastIndexOfAny(new[] { ' ', '\n' }, end - 1);
            if (space > end / 2) end = space;
            else if (end > 0 && char.IsHighSurrogate(text[end - 1])) end--;
            return text.Substring(0, end);
        }

        // ---- Word ----

        // The text of a Word document or of a workbook. Null if the package holds something else.
        static string Unpacked(byte[] bytes)
        {
            Package package;
            try { package = Package.Open(new MemoryStream(bytes), FileMode.Open, FileAccess.Read); }
            catch (FileFormatException) { return null; }
            using (package)
            {
                var link = package.GetRelationships().FirstOrDefault(r => r.RelationshipType.EndsWith("/officeDocument", StringComparison.Ordinal));
                if (link == null) return null;
                var part = package.GetPart(PackUriHelper.ResolvePartUri(new Uri("/", UriKind.Relative), link.TargetUri));
                if (part.ContentType.Contains("spreadsheetml") || part.ContentType.Contains("ms-excel") && part.ContentType.Contains("xml")) return Excel.Text(part);
                if (!part.ContentType.Contains("wordprocessingml") && !part.ContentType.Contains("ms-word")) return null;
                using (var stream = part.GetStream(FileMode.Open, FileAccess.Read))
                using (var xml = XmlReader.Create(stream, Office.Safe)) return Paragraphs(xml);
            }
        }

        // One line for each paragraph and each table row. Titles and lists keep a mark, as in Markdown.
        static string Paragraphs(XmlReader xml)
        {
            var text = new StringBuilder();
            var cells = new Stack<int>();  // where the open table cells start
            string mark = "";
            bool more = xml.Read();
            while (more)
            {
                var name = xml.LocalName;
                if (xml.NodeType == XmlNodeType.Element)
                {
                    switch (name)
                    {
                        // Deleted or moved text, the settings before a change, tab stops, and the second copy of a text box.
                        case "del": case "moveFrom": case "pPrChange": case "tabs": case "Fallback":
                            xml.Skip();
                            more = !xml.EOF;
                            continue;
                        case "t":
                            text.Append(xml.ReadElementContentAsString());
                            more = !xml.EOF;
                            continue;
                        case "tab": text.Append('\t'); break;
                        case "br": case "cr": text.Append('\n'); break;
                        case "noBreakHyphen": text.Append('-'); break;
                        case "pStyle":
                            var title = Regex.Match(Value(xml), @"^(?:Heading|Titre|Title)(\d?)$");
                            if (title.Success) mark = new string('#', title.Groups[1].Length == 0 ? 1 : Math.Max(1, Math.Min(6, title.Groups[1].Value[0] - '0'))) + " ";
                            break;
                        case "numPr": if (mark.Length == 0) mark = "- "; break;
                        case "tc": cells.Push(text.Length); break;
                        case "p": if (xml.IsEmptyElement) text.Append('\n'); break;
                    }
                }
                else if (xml.NodeType == XmlNodeType.EndElement)
                {
                    switch (name)
                    {
                        case "pPr":
                            text.Append(mark);
                            mark = "";
                            break;
                        case "p": text.Append('\n'); break;
                        case "tc":
                            int start = cells.Pop();
                            var cell = Regex.Replace(text.ToString(start, text.Length - start), @"\s+", " ").Trim();
                            text.Length = start;
                            text.Append(cell).Append(" | ");
                            break;
                        case "tr":
                            while (text.Length > 0 && (text[text.Length - 1] == ' ' || text[text.Length - 1] == '|')) text.Length--;
                            text.Append('\n');
                            break;
                    }
                }
                more = xml.Read();
            }
            return text.ToString();
        }

        static string Value(XmlReader xml) { return xml.GetAttribute("val", xml.NamespaceURI) ?? ""; }

        // ---- PDF ----

        [ComImport, Guid("89BCB740-6119-101A-BCB7-00DD010655AF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFilter
        {
            [PreserveSig] uint Init(uint flags, uint count, IntPtr attributes, out uint result);
            [PreserveSig] uint GetChunk(out Chunk chunk);
            [PreserveSig] uint GetText(ref uint length, [Out, MarshalAs(UnmanagedType.LPArray)] char[] text);
            [PreserveSig] uint GetValue(out IntPtr value);
            [PreserveSig] uint BindRegion();
        }

        [ComImport, Guid("B824B49D-22AC-4161-AC8A-9916E8FA3F7F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IInitializeWithStream { [PreserveSig] uint Initialize(IStream stream, uint mode); }

        [StructLayout(LayoutKind.Sequential)]
        struct Chunk
        {
            public uint Id, Break, Flags, Locale;
            public Guid Set;
            public IntPtr Kind, Property;
            public uint Source, Start, Length;
        }

        [DllImport("shlwapi.dll")] static extern IStream SHCreateMemStream(byte[] data, uint size);

        static string Pdf(byte[] bytes, Scan scan)
        {
            const uint EndOfChunks = 0x80041700, NoEmbedding = 0x80041707, NoLink = 0x80041708, Password = 0x8004170B, LastText = 0x41709;
            var kind = Type.GetTypeFromCLSID(new Guid("6C337B26-3E38-4F98-813B-FBA18BAB64F5"));
            object reader;
            try { reader = Activator.CreateInstance(kind); }
            catch (COMException) { throw new FileProblem(Lang.T("ce Windows ne sait pas lire les PDF")); }
            IStream stream = SHCreateMemStream(bytes, (uint)bytes.Length);
            try
            {
                uint ignored, result = ((IInitializeWithStream)reader).Initialize(stream, 0);
                var filter = (IFilter)reader;
                if (result == 0) result = filter.Init(0x1F, 0, IntPtr.Zero, out ignored);
                if (result == Password) throw new FileProblem(Lang.T("le fichier est protégé par un mot de passe"));
                if (result != 0) throw new FileProblem(Lang.T("ce PDF est abîmé ou protégé"));
                var pages = new List<string>();
                var buffer = new char[8192];
                for (; ; )
                {
                    Chunk chunk;
                    result = filter.GetChunk(out chunk);
                    if (result == NoEmbedding || result == NoLink) continue;
                    if (result == EndOfChunks) break;
                    if (result != 0) throw new FileProblem(Lang.T("ce PDF est abîmé ou protégé"));
                    if ((chunk.Flags & 1) == 0) continue;  // the title, the author...
                    // Windows gives one chunk for each page.
                    var text = new StringBuilder();
                    do
                    {
                        uint length = (uint)buffer.Length;
                        result = filter.GetText(ref length, buffer);
                        if (result == 0 || result == LastText) text.Append(buffer, 0, (int)Math.Min(length, (uint)buffer.Length));
                    }
                    while (result == 0);
                    pages.Add(text.ToString());
                }
                return Join(pages, bytes, scan);
            }
            finally
            {
                Marshal.ReleaseComObject(reader);
                Marshal.ReleaseComObject(stream);
            }
        }

        static int Letters(string text) { return text.Count(char.IsLetterOrDigit); }

        // The picture itself if the model can be shown one, and its text, which may be empty then. The model reads better than
        // Windows, but makes up the letters that became too small. A model that gets the text alone is told that it does not see
        // the rest, or it would make that up.
        static string Seen(byte[] bytes, Scan scan)
        {
            scan.Picture = true;
            try { if (scan.Sees) scan.Image = Ocr.Show(bytes); }
            catch (FileProblem) { throw; }
            catch (Exception) { }  // its text may still be read
            if (scan.Image != null && scan.Image.Scale > 0.6) return "";
            var pages = new Dictionary<int, string>();
            try { pages = Ocr.Read(bytes, null, scan); }
            catch (FileProblem) { if (scan.Image == null) throw; }
            if (pages.Count == 0 && scan.Image != null) return "";
            if (pages.Count == 0) throw new FileProblem(Lang.T("aucun texte n’a pu être lu dans cette image"));
            if (pages.Keys.Any(p => p > 0) && scan.Image == null)
            {
                // A fax or a scanned document in one file: the rest is as for a PDF.
                scan.Picture = false;
                Note(scan, bytes, pages, pages.Keys);
            }
            var text = pages.Count == 1 && pages.ContainsKey(0) ? pages[0] : string.Join("\n\n", pages.OrderBy(p => p.Key).Select(p => "[Page " + (p.Key + 1) + "]\n" + p.Value));
            if (scan.Off) return text;
            if (scan.Left > 0) text += "\n\n" + Unread(scan.Left);
            if (!scan.Picture) return text;
            if (scan.Image != null) return Lang.T("(Texte que Windows a lu dans cette image. Des lettres et des chiffres peuvent être faux : en cas de doute, fie-toi à l’image.)") + "\n\n" + text;
            return Lang.T("(Texte lu dans une image par Windows. L’image elle-même ne t’est pas montrée : si la question porte sur ce qu’elle montre, dis-le en une phrase au lieu de deviner. L’utilisateur sait déjà que des lettres et des chiffres peuvent être faux : ne le lui rappelle pas.)") +
                   (text.Contains(Ocr.Doubtful) ? "\n" + Unsure() : "") + "\n\n" + text;
        }

        // Keeps what is needed to show the scanned pages to the model.
        static void Note(Scan scan, byte[] bytes, Dictionary<int, string> texts, IEnumerable<int> pages)
        {
            if (scan.Off) return;
            scan.Doubts.UnionWith(texts.Where(p => p.Value.Contains(Ocr.Doubtful)).Select(p => p.Key));
            // The picture says the most where Windows found no text, then where numbers are doubtful.
            scan.Scanned = pages.OrderBy(p => !texts.ContainsKey(p) ? 0 : scan.Doubts.Contains(p) ? 1 : 2).ThenBy(p => p).ToList();
            if (scan.Scanned.Count > 0) scan.Bytes = bytes;
        }

        // What the model must know about the text of scanned pages. "shown" are those that it also sees, counted from 0.
        public static string About(Scan scan, ICollection<int> shown)
        {
            if (scan.Picture || scan.Pages == 0 && shown.Count == 0) return "";
            var text = shown.Count == 0 ? Lang.T("(Pages scannées, texte reconnu par Windows. L’utilisateur sait déjà que des lettres et des chiffres peuvent être faux : ne le lui rappelle pas.)")
                     : Lang.T("(Pages scannées. Tu vois l’image de ces pages : {0}. Leur texte a été reconnu par Windows et peut être faux : en cas de différence, fie-toi à l’image.)", Ranges(shown));
            if (shown.Count > 0 && scan.Scanned.Any(p => !shown.Contains(p))) text += "\n" + Lang.T("(Des autres pages scannées, tu n’as que le texte.)");
            if (scan.Doubts.Any(p => !shown.Contains(p))) text += "\n" + Unsure();
            return text + "\n\n";
        }

        // "1-3, 7", for pages counted from 0.
        static string Ranges(IEnumerable<int> pages)
        {
            var sorted = pages.OrderBy(p => p).ToList();
            var starts = sorted.Where(p => !sorted.Contains(p - 1)).ToList();
            var ends = sorted.Where(p => !sorted.Contains(p + 1)).ToList();
            return string.Join(", ", starts.Select((start, i) => start + 1 + (ends[i] == start ? "" : "-" + (ends[i] + 1))));
        }

        static string Unread(int pages) { return Lang.T("({0} pages scannées n’ont pas été lues : Perlia s’arrête à {1} par document.)", pages, Ocr.Most); }

        static string Unsure() { return Lang.T("(Un nombre suivi de « (?) » a sans doute perdu ses décimales. Dis-le si tu t’en sers.)"); }

        // Puts the pages together. Those with no text, or as little as a stamp or a number, are read as images.
        static string Join(List<string> pages, byte[] bytes, Scan scan)
        {
            const int Few = 60;  // letters
            var poor = Enumerable.Range(0, pages.Count).Where(i => Letters(pages[i]) < Few).ToList();
            var seen = new Dictionary<int, string>();
            bool any = pages.Any(p => Letters(p) > 0);
            if (poor.Count > 0)
            {
                try { seen = Ocr.Read(bytes, poor, scan); }
                catch (FileProblem) { if (!any && !scan.Sees) throw; }  // the other pages are still worth reading, or this one worth seeing
            }
            scan.Mute = !any && seen.Count == 0;
            if (scan.Mute && !scan.Sees) throw new FileProblem(Lang.T("ce PDF ne contient que des images, et aucun texte n’a pu y être lu"));
            var text = new StringBuilder();
            int scanned = 0;
            var left = new HashSet<int>(poor.Skip(Ocr.Most).Where(i => Letters(pages[i]) == 0));
            for (int i = 0; i < pages.Count; i++)
            {
                if (left.Contains(i)) continue;
                string image;
                bool better = seen.TryGetValue(i, out image) && Letters(image) > 1.5 * Letters(pages[i]);
                if (better) scanned++;
                text.Append("\n\n[Page " + (i + 1) + (better ? Lang.T(", scannée") : "") + "]\n")
                    .Append(better ? image : Letters(pages[i]) > 0 ? pages[i] : Lang.T("(Page sans texte lisible.)"));
            }
            scan.Pages = scanned;
            if (left.Count > 0) text.Append("\n\n").Append(Unread(left.Count));
            Note(scan, bytes, seen, poor.Where(i => !left.Contains(i)));
            return text.ToString();
        }
    }
}
