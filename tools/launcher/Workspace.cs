// The folder that the user lets the model work in. The model reads it freely. What it wants to change is first
// prepared as a Change, which the window shows to the user, and done only after they agree. No change deletes
// or runs a file, and no path leads out of the folder. Trial.cs tries the web pages written here, in a closed browser.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Perlia
{
    // Paths start from the folder, with "/" between names.
    sealed class Change
    {
        public string Kind;           // "create", "replace" or "move". A program can also "delete"
        public string Path, To;       // To: the new place of a moved file
        public byte[] Before, After;  // the file, null where there is none
        public string Old, New;       // its text
        public string Results;        // of the formulas written in a workbook, for the model
    }

    // A line of a comparison: '+' added, '-' removed, ' ' kept, '…' where kept lines are left out.
    struct DiffLine { public char Mark; public string Text; }

    sealed class Workspace
    {
        const int LargestText = 2 << 20, LargestOffice = 20 << 20;  // bytes, for a file to change
        static readonly string[] Unwritable = (".doc .docm .dot .dotx .rtf .odt .xls .xlsm .xlsb .ods .ppt .pptx .pptm .odp .pdf " +
            ".png .jpg .jpeg .gif .webp .bmp .jfif .tif .tiff .heic .heif .avif .ico .mp3 .mp4 .wav .zip .7z .rar .exe .dll .com .scr .cpl .sys .msi .lnk .pif").Split(' ');
        static readonly string[] Runnable = ".bat .cmd .ps1 .psm1 .vbs .vbe .js .jse .wsf .wsh .hta .reg .url .inf .jar .py .pyw .exe .com .scr .cpl .msi .lnk .pif".Split(' ');
        static readonly string[] Programs = ".exe .dll .com .scr .cpl .sys .msi .lnk .pif".Split(' ');  // never written, whoever makes them
        static readonly string[] Reserved = "CON PRN AUX NUL COM1 COM2 COM3 COM4 COM5 COM6 COM7 COM8 COM9 LPT1 LPT2 LPT3 LPT4 LPT5 LPT6 LPT7 LPT8 LPT9".Split(' ');

        public readonly string Root;
        // Changes prepared and not done yet, so that several can touch the same file.
        readonly Dictionary<string, Change> prepared = new Dictionary<string, Change>(StringComparer.OrdinalIgnoreCase);

        // "own" is for a folder of this program, only to read it.
        public Workspace(string folder, bool own = false)
        {
            Root = Real(folder);
            if (!Directory.Exists(Root)) throw new FileProblem(Lang.T("le dossier « {0} » est introuvable", folder));
            if (own) return;
            // A mistake there would cost too much, and the discussions themselves are in AppData.
            Func<Environment.SpecialFolder, string> known = f => Environment.GetFolderPath(f);
            var closed = new[]
            {
                known(Environment.SpecialFolder.Windows), known(Environment.SpecialFolder.ProgramFiles), known(Environment.SpecialFolder.ProgramFilesX86),
                known(Environment.SpecialFolder.CommonApplicationData), Path.GetDirectoryName(known(Environment.SpecialFolder.LocalApplicationData))
            };
            if (Path.GetDirectoryName(Root) == null || closed.Any(c => c.Length > 0 && (Within(Root, c) || Within(c, Root))) ||
                Within(Root, AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\')))
                throw new FileProblem(Lang.T("ce dossier contient Windows, des programmes ou leurs données. Choisissez un dossier plus précis, par exemple dans Documents"));
        }

        public string Name { get { return Path.GetFileName(Root); } }

        // ---- Paths ----

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, uint size, uint flags);

        // Where a path leads once links and short names are followed. What does not exist yet is kept as it is.
        static string Real(string path)
        {
            const uint AnyShare = 7, OpenExisting = 3, Directories = 0x02000000;
            using (var file = CreateFile(path, 0, AnyShare, IntPtr.Zero, OpenExisting, Directories, IntPtr.Zero))
            {
                if (file.IsInvalid)
                {
                    int error = Marshal.GetLastWin32Error();
                    var parent = Path.GetDirectoryName(path);
                    if (error != 2 && error != 3) throw new FileProblem(Lang.T("Windows refuse l’accès à « {0} »", Path.GetFileName(path)));
                    if (parent == null) throw new FileProblem(Lang.T("« {0} » est introuvable", path));
                    return Path.Combine(Real(parent), Path.GetFileName(path));
                }
                var real = new StringBuilder(33000);
                if (GetFinalPathNameByHandle(file, real, (uint)real.Capacity, 0) == 0) throw new FileProblem(Lang.T("Windows ne sait pas où se trouve « {0} »", path));
                var text = real.ToString();
                return text.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? @"\\" + text.Substring(8) : text.StartsWith(@"\\?\", StringComparison.Ordinal) ? text.Substring(4) : text;
            }
        }

        // Whether a file or a folder is where its path says, and not behind a link.
        internal static bool Itself(string path)
        {
            try { return Real(path).Equals(path, StringComparison.OrdinalIgnoreCase); }
            catch (FileProblem) { return false; }
        }

        static bool Within(string path, string folder)
        {
            return path.Equals(folder, StringComparison.OrdinalIgnoreCase) || path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        string Relative(string full) { return full.Length <= Root.Length ? "" : full.Substring(Root.Length).TrimStart('\\').Replace('\\', '/'); }

        // The full path of a file named by the model.
        string Full(string path)
        {
            path = (path ?? "").Trim().Replace('/', '\\');
            if (path.StartsWith(Root + "\\", StringComparison.OrdinalIgnoreCase)) path = path.Substring(Root.Length + 1);
            else if (path.Equals(Root, StringComparison.OrdinalIgnoreCase)) path = "";
            var names = path.Split('\\').Where(n => n.Length > 0 && n != ".").ToArray();
            if (path.StartsWith("\\", StringComparison.Ordinal) || names.Contains("..") || Regex.IsMatch(path, "^[A-Za-z]:"))
                throw new FileProblem(Lang.T("ce chemin sort du dossier. Donne un chemin à partir du dossier, par exemple « notes/liste.txt »"));
            foreach (var name in names)
                if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith(".", StringComparison.Ordinal) || name != name.Trim() ||
                    name.Any(c => char.GetUnicodeCategory(c) == UnicodeCategory.Format) || Reserved.Contains(name.Split('.')[0].Trim(), StringComparer.OrdinalIgnoreCase))
                    throw new FileProblem(Lang.T("Windows n’accepte pas le nom « {0} »", name));
            var full = Path.Combine(new[] { Root }.Concat(names).ToArray());
            if (full.Length > 240) throw new FileProblem(Lang.T("ce chemin est trop long pour Windows"));
            full = Real(full);
            if (!Within(full, Root)) throw new FileProblem(Lang.T("ce chemin sort du dossier par un lien"));
            if (full.Length > Root.Length && (Relative(full).Split('/').Reverse().Skip(1).Any(Private) || Private(Path.GetFileName(full)) && Directory.Exists(full)))
                throw new FileProblem(Lang.T("les dossiers masqués et ceux des programmes ne sont pas ouverts au modèle"));
            return full;
        }

        // Where a new file can go, with another name if this one is taken.
        public string New(string path)
        {
            var full = Full(path);
            var free = full;
            for (int i = 2; File.Exists(free) || Directory.Exists(free); i++) free = Path.Combine(Path.GetDirectoryName(full), Path.GetFileNameWithoutExtension(full) + " (" + i + ")" + Path.GetExtension(full));
            return free;
        }

        static bool Private(string name) { return name.StartsWith(".", StringComparison.Ordinal) && name.Length > 1 || name.Equals("node_modules", StringComparison.OrdinalIgnoreCase); }

        // ---- Reading ----

        // The files and folders to show, the nearest first.
        IEnumerable<FileSystemInfo> Walk(string from)
        {
            var folders = new Queue<string>();
            folders.Enqueue(from);
            while (folders.Count > 0)
            {
                FileSystemInfo[] inside;
                try { inside = new DirectoryInfo(folders.Dequeue()).GetFileSystemInfos(); }
                catch (UnauthorizedAccessException) { continue; }
                catch (IOException) { continue; }
                foreach (var each in inside.OrderBy(i => i is FileInfo).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    bool folder = each is DirectoryInfo;
                    if ((each.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 || folder && Private(each.Name) || each.Name.StartsWith("~$", StringComparison.Ordinal)) continue;
                    if ((each.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        // Files kept online by OneDrive are marked in the same way as links.
                        try { if (!Real(each.FullName).Equals(each.FullName, StringComparison.OrdinalIgnoreCase)) continue; }
                        catch (FileProblem) { continue; }
                    }
                    yield return each;
                    if (folder) folders.Enqueue(each.FullName);
                }
            }
        }

        internal static string Size(long bytes)
        {
            return bytes < 1024 ? Lang.T("{0} o", bytes) : bytes < 1 << 20 ? Lang.T("{0} Ko", bytes / 1024) : Lang.T("{0} Mo", bytes >> 20);
        }

        public string List(string path, int tokens)
        {
            var from = Full(path);
            if (!Directory.Exists(from)) throw new FileProblem(File.Exists(from) ? Lang.T("c’est un fichier : lis-le avec read_file") : Lang.T("ce dossier n’existe pas"));
            var text = new StringBuilder();
            int end;
            foreach (var each in Walk(from))
            {
                var file = each as FileInfo;
                var line = Relative(each.FullName) + (file == null ? "/" : " | " + Size(file.Length) + " | " + file.LastWriteTime.ToString("yyyy-MM-dd")) + "\n";
                tokens -= Documents.Tokens(line, int.MaxValue, out end);
                if (tokens < 0) return Lang.T("{0}(Liste coupée. Donne un sous-dossier pour voir la suite.)", text);
                text.Append(line);
            }
            return text.Length > 0 ? text.ToString() : Lang.T("(Dossier vide.)");
        }

        static bool Formatted(byte[] bytes)
        {
            var start = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 5));
            return start == "%PDF-" || start == "{\\rtf";
        }

        // The text of any file that can be read, to the letter for a text file.
        static string Text(string full, Scan scan)
        {
            var bytes = Documents.Load(full);
            Encoding encoding;
            return (Formatted(bytes) || Documents.Picture(full) ? null : Documents.Decode(bytes, out encoding)) ?? Documents.Read(full, scan);
        }

        // Why a file cannot be read or written, in a word for people.
        public static string Problem(IOException e)
        {
            const int Shared = unchecked((int)0x80070020);
            return e.HResult == Shared ? Lang.T("ce fichier est ouvert dans un autre programme, comme Word ou Excel. Il faut d’abord l’y fermer") : e.Message.TrimEnd('.');
        }

        // Runs a reading and gives its problems one form.
        static T Try<T>(Func<T> read)
        {
            try { return read(); }
            catch (UnauthorizedAccessException) { throw new FileProblem(Lang.T("Windows refuse l’accès à ce fichier")); }
            catch (FileNotFoundException) { throw new FileProblem(Lang.T("ce fichier n’existe pas")); }
            catch (DirectoryNotFoundException) { throw new FileProblem(Lang.T("ce fichier n’existe pas")); }
            catch (IOException e) { throw new FileProblem(Problem(e)); }
        }

        // The full path of a picture named by the model.
        public string PictureAt(string path)
        {
            var full = Full(path);
            if (!File.Exists(full)) throw new FileProblem(Lang.T("ce fichier n’existe pas"));
            if (!Documents.Picture(full)) throw new FileProblem(Lang.T("ce n’est pas une image"));
            return full;
        }

        // The program for a board at "path", for Boards.cs. "others" gets the files that go with it, by their name in the sketch.
        public string Sketch(string path, bool python, Dictionary<string, string> others)
        {
            const int MostFiles = 200, MostBytes = 5 << 20;
            var full = Full(path);
            if (!File.Exists(full)) throw new FileProblem(Lang.T("ce fichier n’existe pas"));
            if (!Regex.IsMatch(full, python ? @"\.py$" : @"\.ino$", RegexOptions.IgnoreCase)) throw new FileProblem(python ? Lang.T("il faut un fichier .py") : Lang.T("il faut un fichier .ino"));
            return Try(() =>
            {
                Func<string, bool> small = file => new FileInfo(file).Length <= MostBytes && Itself(file);
                if (!small(full)) throw new FileProblem(Lang.T("ce fichier est trop gros"));
                var program = File.ReadAllText(full).Replace("\r\n", "\n");
                if (python) return program;
                var folder = Path.GetDirectoryName(full);
                // Not build_opt.h nor sketch.yaml: they give orders to the compiler.
                Func<string, bool> part = file => Regex.IsMatch(file, @"\.(ino|h|hpp|c|cpp|S)$|\\partitions\.csv$") && !Regex.IsMatch(file, @"\\build_opt\.h$", RegexOptions.IgnoreCase) && file != full && small(file);
                var found = new List<string>();
                // Arduino takes the whole folder of a sketch that has its name. Elsewhere, only the files that the program names.
                if (Path.GetFileName(folder).Equals(Path.GetFileNameWithoutExtension(full), StringComparison.OrdinalIgnoreCase))
                {
                    found.AddRange(Directory.GetFiles(folder).Where(part));
                    var source = Path.Combine(folder, "src");
                    if (Directory.Exists(source) && Itself(source)) found.AddRange(Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).Where(part).Take(MostFiles));
                }
                else
                    foreach (Match name in Regex.Matches(program, @"^\s*#\s*include\s*""([\w.-]+)\.(h|hpp)""", RegexOptions.Multiline))
                        found.AddRange(new[] { ".h", ".hpp", ".cpp", ".c" }.Select(end => Path.Combine(folder, name.Groups[1].Value + end)).Where(file => File.Exists(file) && part(file)));
                foreach (var file in found.Distinct(StringComparer.OrdinalIgnoreCase).Take(MostFiles)) others[file.Substring(folder.Length + 1).Replace('\\', '/')] = file;
                return program;
            });
        }

        // "pictures" is how many scanned pages can be shown with their text. They are left in the scan.
        public string Read(string path, int line, int tokens, Scan scan = null, int pictures = 0)
        {
            var full = Full(path);
            if (Directory.Exists(full)) throw new FileProblem(Lang.T("c’est un dossier : utilise list_files"));
            var whole = Try(() => Text(full, scan));
            if (whole.Length == 0 && scan != null && scan.Image != null) return whole;
            var lines = Regex.Replace(whole.Replace("\r\n", "\n"), "\n$", "").Split('\n');
            line = Math.Max(1, line);
            if (line > lines.Length) throw new FileProblem(Lang.T("ce fichier n’a que {0} lignes", lines.Length));
            var text = new StringBuilder();
            int last = line - 1, end;
            for (; last < lines.Length; last++)
            {
                int cost = Documents.Tokens(lines[last] + "\n", int.MaxValue, out end);
                if (cost > tokens)
                {
                    if (last == line - 1) text.Append(Documents.Start(lines[last++], tokens)).Append(Lang.T(" (ligne coupée)\n"));
                    break;
                }
                tokens -= cost;
                text.Append(lines[last]).Append('\n');
            }
            string about = "", missed = "";
            if (scan != null && scan.Scanned.Count > 0)
            {
                var marks = Enumerable.Range(line - 1, last - line + 1).Select(i => new { Line = i + 1, Mark = Regex.Match(lines[i], @"^\[Page (\d+)[^\]]*\]$") }).Where(m => m.Mark.Success)
                                      .Select(m => new { m.Line, Page = int.Parse(m.Mark.Groups[1].Value) - 1 }).Where(m => scan.Scanned.Contains(m.Page)).ToList();
                Ocr.Show(scan, marks.Select(m => m.Page), pictures);
                about = Documents.About(scan, scan.Photos.Select(p => p.Page).ToList());
                var next = pictures > 0 && scan.Photos.Count == pictures ? marks.FirstOrDefault(m => m.Page > scan.Photos.Last().Page) : null;
                if (next != null) missed = Lang.T("(Pour voir l’image de la page {0} et des suivantes : from_line = {1})", next.Page + 1, next.Line) + "\n";
            }
            if (line == 1 && last == lines.Length) return text.Length > 1 ? about + missed + text.ToString(0, text.Length - 1) : Lang.T("(Fichier vide.)");
            return about + missed + Lang.T("(Lignes {0} à {1} sur {2}{3})\n{4}", line, last, lines.Length, last < lines.Length ? Lang.T(". Pour la suite : from_line = {0}", last + 1) : "", text);
        }

        // Looks for words in names and texts, whatever the accents and capitals.
        public string Search(string words, int tokens, CancellationToken cancel)
        {
            const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
            const int Around = 80, Seconds = 20, LargestSearched = 20 << 20;
            words = Regex.Replace((words ?? "").Trim(), @"\s+", " ");
            if (words.Length < 2) throw new FileProblem(Lang.T("donne au moins deux lettres à chercher"));
            var compare = CultureInfo.GetCultureInfo("fr-FR").CompareInfo;
            var text = new StringBuilder();
            var limit = DateTime.UtcNow.AddSeconds(Seconds);
            int unread = 0, end;
            string stopped = "";
            foreach (var file in Walk(Root).OfType<FileInfo>())
            {
                cancel.ThrowIfCancellationRequested();
                if (DateTime.UtcNow > limit) { stopped = Lang.T("(Recherche arrêtée après {0} secondes : il reste des fichiers.)\n", Seconds); break; }
                var found = new List<string>();
                if (compare.IndexOf(file.Name, words, Loose) >= 0) found.Add(Lang.T("(dans le nom)"));
                try
                {
                    if (file.Length > LargestSearched || Documents.Picture(file.Name) && !Ocr.Met(file.Length)) throw new IOException();
                    var inside = Regex.Replace(Text(file.FullName, new Scan { Off = true }), @"\s+", " ");
                    for (int at = 0; found.Count < 3 && (at = compare.IndexOf(inside, words, at, Loose)) >= 0; at = Math.Min(inside.Length, at + Around))
                    {
                        int start = Math.Max(0, at - Around);
                        found.Add("… " + inside.Substring(start, Math.Min(inside.Length - start, 2 * Around + words.Length)).Trim() + " …");
                    }
                }
                catch (Exception e)
                {
                    if (!(e is FileProblem || e is IOException || e is UnauthorizedAccessException)) throw;
                    unread++;
                }
                if (found.Count == 0) continue;
                var lines = Relative(file.FullName) + "\n" + string.Concat(found.Select(f => "  " + f + "\n"));
                tokens -= Documents.Tokens(lines, int.MaxValue, out end);
                if (tokens < 0) { stopped = Lang.T("(Il y a d’autres résultats. Cherche des mots plus précis.)\n"); break; }
                text.Append(lines);
            }
            if (text.Length == 0) text.Append(Lang.T("Rien trouvé.\n"));
            return text + stopped + (unread > 0 ? Lang.T("(Sans texte lisible, comme des images : {0}. Seul read_file lit les images et les PDF scannés.)", unread) : "");
        }

        // ---- Preparing a change ----

        public static bool CanRun(string path) { return Runnable.Contains(Path.GetExtension(path).ToLowerInvariant()); }

        // Forgets the prepared changes: they are done or refused.
        public void Clear() { prepared.Clear(); }

        static FileProblem Busy() { return new FileProblem(Lang.T("un autre changement en attente concerne déjà ce fichier. Attends sa réponse")); }

        // What a file to change holds, prepared changes included. Null if there is none.
        byte[] Bytes(string full)
        {
            if (prepared.Any(p => p.Value.Kind == "move" && (Within(full, p.Key) || Within(p.Key, full)))) throw Busy();
            Change waiting;
            if (prepared.TryGetValue(full, out waiting)) return waiting.After;
            if (Directory.Exists(full)) throw new FileProblem(Lang.T("c’est un dossier"));
            if (!File.Exists(full)) return null;
            if (new FileInfo(full).Length > (InOffice(full) ? LargestOffice : LargestText)) throw new FileProblem(Lang.T("ce fichier est trop gros pour être modifié ici"));
            return Try(() => File.ReadAllBytes(full));
        }

        Change Prepare(string full, Change change)
        {
            prepared[full] = change;
            return change;
        }

        static string TextToChange(byte[] bytes, out Encoding encoding)
        {
            var text = Documents.Decode(bytes, out encoding);
            if (text == null || Formatted(bytes))
                throw new FileProblem(Lang.T("ce n’est pas un fichier texte : il ne peut pas être modifié ici"));
            return text;
        }

        // Whether a file is a Word document or a workbook.
        static bool InOffice(string path) { return Regex.IsMatch(path, @"\.(docx|xlsx)$", RegexOptions.IgnoreCase); }

        // Writes one, or changes a passage or cells of the one there. "content" replaces it all.
        Change Compose(string full, byte[] before, string content, string old, string fresh)
        {
            bool sheet = full.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase);
            var change = new Change { Kind = before == null ? "create" : "replace", Path = Relative(full), Before = before };
            if (content != null && before != null && !Office.Signed(before))
                throw new FileProblem(Lang.T("ce fichier vient d’un autre programme, et le réécrire perdrait sa mise en forme. Corrige-le avec edit_file, ou écris un nouveau fichier sous un autre nom"));
            try
            {
                change.After = content == null ? sheet ? Excel.Edit(before, old, fresh, out change.Results) : Word.Edit(before, old, fresh)
                             : sheet ? Excel.Write(content, false, out change.Results) : Word.Write(content);
            }
            catch (Exception e)
            {
                // Files come from anywhere, and a damaged one fails in many ways.
                if (e is FileProblem || before == null) throw;
                throw new FileProblem(Lang.T("ce fichier est abîmé, ou d’une sorte qui ne peut pas être modifiée ici"));
            }
            if (change.After == null) throw new FileProblem(Lang.T("ce classeur serait vide. Écris un tableau Markdown pour chaque feuille, après une ligne « # Nom de la feuille »"));
            if (before != null) change.Old = Documents.Read(full, null, before);
            change.New = Documents.Read(full, null, change.After);
            // The same words with another look are a change too.
            if (change.Old == change.New && (content == null || sheet)) throw new FileProblem(Lang.T("le fichier contient déjà exactement ce texte"));
            return Prepare(full, change);
        }

        static byte[] Encode(string text, Encoding encoding)
        {
            // Not every character exists in the older encodings.
            if (encoding.GetString(encoding.GetBytes(text)) != text) encoding = new UTF8Encoding(true);
            return encoding.GetPreamble().Concat(encoding.GetBytes(text)).ToArray();
        }

        static string Lines(string text, string end) { return text.Replace("\r\n", "\n").Replace("\n", end); }

        static string LineEnd(string text)
        {
            int all = text.Count(c => c == '\n'), windows = Regex.Matches(text, "\r\n").Count;
            return windows * 2 > all ? "\r\n" : "\n";
        }

        public Change Write(string path, string content)
        {
            var full = Full(path);
            var kind = Path.GetExtension(full).ToLowerInvariant();
            if (full.Length == Root.Length) throw new FileProblem(Lang.T("donne le nom du fichier"));
            if (Unwritable.Contains(kind)) throw new FileProblem(Lang.T("seuls les fichiers texte (txt, md, csv, html, code…), .docx et .xlsx peuvent être écrits, pas les « {0} »", kind));
            content = (content ?? "").Replace("\r\n", "\n");
            if (content.Length > 0 && !content.EndsWith("\n", StringComparison.Ordinal)) content += "\n";
            var before = Bytes(full);
            if (InOffice(full)) return Compose(full, before, content, null, null);
            var change = new Change { Kind = before == null ? "create" : "replace", Path = Relative(full), Before = before };
            if (before == null)
            {
                change.New = Lines(content, Regex.IsMatch(kind, @"^\.(txt|csv|bat|cmd|ps1|ini)$") ? "\r\n" : "\n");
                // Excel and PowerShell need the mark to read accents.
                change.After = Encode(change.New, new UTF8Encoding(kind == ".csv" || kind == ".ps1"));
            }
            else
            {
                Encoding encoding;
                change.Old = TextToChange(before, out encoding);
                change.New = Lines(content, change.Old.Length > 0 ? LineEnd(change.Old) : "\n");
                change.After = Encode(change.New, encoding);
                if (change.Old == change.New) throw new FileProblem(Lang.T("le fichier contient déjà exactement ce texte"));
            }
            return Prepare(full, change);
        }

        public Change Edit(string path, string old, string fresh)
        {
            var full = Full(path);
            var before = Bytes(full);
            if (before == null) throw new FileProblem(Lang.T("ce fichier n’existe pas. Crée-le avec write_file"));
            if (InOffice(full)) return Compose(full, before, null, old, fresh);
            Encoding encoding;
            var text = TextToChange(before, out encoding);
            old = (old ?? "").Replace("\r\n", "\n");
            if (old.Length == 0) throw new FileProblem(Lang.T("old_text est vide : recopie le passage à remplacer"));
            if (text.IndexOf(old, StringComparison.Ordinal) < 0) old = Lines(old, "\r\n");
            int at = text.IndexOf(old, StringComparison.Ordinal);
            if (at < 0) throw new FileProblem(Lang.T("old_text est introuvable dans le fichier. Relis-le et recopie le passage à l’identique"));
            if (text.IndexOf(old, at + 1, StringComparison.Ordinal) >= 0) throw new FileProblem(Lang.T("old_text apparaît plusieurs fois. Ajoute les lignes voisines pour désigner un seul passage"));
            var change = new Change { Kind = "replace", Path = Relative(full), Before = before, Old = text };
            change.New = text.Substring(0, at) + Lines(fresh ?? "", LineEnd(text)) + text.Substring(at + old.Length);
            if (change.New == text) throw new FileProblem(Lang.T("old_text et new_text sont identiques"));
            change.After = Encode(change.New, encoding);
            return Prepare(full, change);
        }

        // Where a file goes. When only the capitals of its name change, the file already there is the same one.
        string Target(string from, string to)
        {
            var target = Full(to);
            var name = Path.GetFileName(to.Trim().TrimEnd('/', '\\').Replace('/', '\\'));
            return target == from && name.Equals(Path.GetFileName(from), StringComparison.OrdinalIgnoreCase) ? Path.Combine(Path.GetDirectoryName(from), name) : target;
        }

        public Change Move(string path, string to)
        {
            to = to ?? "";
            string from = Full(path), target = Target(from, to);
            if (from.Length == Root.Length) throw new FileProblem(Lang.T("le dossier de travail lui-même ne peut pas être déplacé"));
            bool folder = Directory.Exists(from), same = target.Equals(from, StringComparison.OrdinalIgnoreCase);
            if (!folder && !File.Exists(from)) throw new FileProblem(Lang.T("ce fichier n’existe pas"));
            if (!same && (Directory.Exists(target) || Regex.IsMatch(to, @"[/\\]\s*$")))
            {
                target = Full(Relative(target) + "/" + Path.GetFileName(from));
                same = target.Equals(from, StringComparison.OrdinalIgnoreCase);
            }
            if (target == from) throw new FileProblem(Lang.T("le fichier est déjà à cet endroit"));
            if (folder && Within(target, from)) throw new FileProblem(same ? Lang.T("Windows ne sait pas changer seulement les majuscules d’un dossier") : Lang.T("un dossier ne peut pas aller dans lui-même"));
            if (!same && (File.Exists(target) || Directory.Exists(target))) throw new FileProblem(Lang.T("« {0} » existe déjà", Relative(target)));
            if (prepared.Keys.Any(k => Within(k, from) || Within(from, k) || Within(k, target) || Within(target, k))) throw Busy();
            var change = new Change { Kind = "move", Path = Relative(from), To = Relative(target) };
            prepared[from] = change;
            return Prepare(target, change);
        }

        // ---- For the programs of Python.cs ----

        // The files to copy for a program, by their path here: all of them, or those that the model names, such as "photos/*.jpg".
        // "online" counts those that OneDrive would have to fetch, left out unless they are named.
        public List<KeyValuePair<string, string>> Choose(IList<string> named, long most, int count, out int online, CancellationToken cancel)
        {
            const FileAttributes Online = (FileAttributes)0x400000 | FileAttributes.Offline;
            var patterns = named.Select(n => n.Trim().Replace('\\', '/').Trim('/')).Select(n => n.StartsWith("./", StringComparison.Ordinal) ? n.Substring(2) : n)
                                .Select(n => new Regex("^" + (n.Contains('/') || !n.Contains('*') ? "" : "(.*/)?") + Regex.Escape(n).Replace(@"\*\*", ".*").Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]") + "(/.*)?$", RegexOptions.IgnoreCase)).ToList();
            var chosen = new List<KeyValuePair<string, string>>();
            long size = 0;
            online = 0;
            foreach (var file in Walk(Root).OfType<FileInfo>())
            {
                cancel.ThrowIfCancellationRequested();
                var path = Relative(file.FullName);
                if (patterns.Count > 0 && !patterns.Any(p => p.IsMatch(path))) continue;
                if (patterns.Count == 0 && (file.Attributes & Online) != 0) { online++; continue; }
                size += file.Length;
                if (size > most || chosen.Count == count)
                    throw new FileProblem(patterns.Count == 0 ? Lang.T("le dossier de travail est trop gros pour être copié en entier. Donne dans « files » les fichiers ou les sous-dossiers dont le programme a besoin, {0} au plus", Size(most))
                                                              : Lang.T("ces fichiers sont trop gros ou trop nombreux : {0} et {1} fichiers au plus à la fois. Travaille en plusieurs fois", Size(most), count));
                chosen.Add(new KeyValuePair<string, string>(path, file.FullName));
            }
            return chosen;
        }

        // Prepares a file made by a program, or returns null if nothing changes. "same" tells whether a file that the program was given is still as it was then.
        public Change Put(string path, FileInfo made, Func<string, bool> same)
        {
            var full = Full(path);
            var kind = Path.GetExtension(full).ToLowerInvariant();
            if (Programs.Contains(kind)) throw new FileProblem(Lang.T("les fichiers « {0} » sont des programmes : ils ne sont pas acceptés ici", kind));
            if (Directory.Exists(full)) throw new FileProblem(Lang.T("c’est un dossier"));
            if (prepared.Keys.Any(k => Within(k, full) || Within(full, k))) throw Busy();
            var change = new Change { Kind = File.Exists(full) ? "replace" : "create", Path = Relative(full), After = Try(() => File.ReadAllBytes(made.FullName)) };
            if (change.Kind == "replace")
            {
                if (!same(path)) throw new FileProblem(Lang.T("un autre fichier de ce nom est déjà dans le dossier, ou il a changé entre-temps. Choisis un autre nom"));
                change.Before = Try(() => File.ReadAllBytes(full));
                if (change.Before.SequenceEqual(change.After)) return null;
                change.Old = Shown(full, change.Before);
                if (change.Old == null) return Prepare(full, change);
            }
            change.New = Shown(full, change.After);
            return Prepare(full, change);
        }

        // The text to show of a file, or null if it is not one that people read.
        static string Shown(string full, byte[] bytes)
        {
            Encoding encoding;
            if (bytes.Length > (InOffice(full) ? LargestOffice : LargestText) || Formatted(bytes) || Documents.Picture(full)) return null;
            try { return InOffice(full) ? Documents.Read(full, null, bytes) : Documents.Decode(bytes, out encoding); }
            catch (FileProblem) { return null; }
        }

        // ---- Doing and undoing ----

        static string Hash(byte[] bytes) { using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(bytes)); }

        // Creates the missing folders above a file. Returns them, the highest first.
        List<object> MakeFolders(string full)
        {
            var made = new List<object>();
            for (var folder = Path.GetDirectoryName(full); !Directory.Exists(folder); folder = Path.GetDirectoryName(folder)) made.Insert(0, Relative(folder));
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            return made;
        }

        // Does a change that the user agreed to. Returns what is needed to undo it. The previous text goes to the folder "kept".
        public Dictionary<string, object> Apply(Change change, string kept)
        {
            return Try(() =>
            {
                var full = Full(change.Path);
                var done = new Dictionary<string, object> { { "kind", change.Kind }, { "root", Root }, { "path", change.Path } };
                if (change.Kind == "move")
                {
                    var target = Target(full, change.To);
                    done["to"] = change.To;
                    done["made"] = MakeFolders(target);
                    if (Directory.Exists(full)) Directory.Move(full, target); else File.Move(full, target);
                    return done;
                }
                done["hash"] = Hash(change.After);
                if (change.Kind == "create")
                {
                    done["made"] = MakeFolders(full);
                    using (var file = new FileStream(full, FileMode.CreateNew)) file.Write(change.After, 0, change.After.Length);
                    return done;
                }
                if (!File.ReadAllBytes(full).SequenceEqual(change.Before)) throw new FileProblem(Lang.T("le fichier a changé entre-temps. Relis-le"));
                // Word and Excel keep the file they show closed to others: better to know before the copy is made.
                using (new FileStream(full, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                Directory.CreateDirectory(kept);
                var copy = Guid.NewGuid().ToString("N");
                File.WriteAllBytes(Path.Combine(kept, copy), change.Before);
                done["copy"] = copy;
                File.WriteAllBytes(full, change.After);
                return done;
            });
        }

        // Puts back what a change replaced, unless the file changed since.
        public void Undo(IDictionary<string, object> done, string kept)
        {
            Try<object>(() =>
            {
                var full = Full((string)done["path"]);
                if ((string)done["kind"] == "move")
                {
                    var target = Full((string)done["to"]);
                    bool folder = Directory.Exists(target);
                    if (!folder && !File.Exists(target)) throw new FileProblem(Lang.T("« {0} » n’est plus là", done["to"]));
                    if (!full.Equals(target, StringComparison.OrdinalIgnoreCase) && (File.Exists(full) || Directory.Exists(full))) throw new FileProblem(Lang.T("« {0} » existe de nouveau", done["path"]));
                    MakeFolders(full);
                    full = Target(target, (string)done["path"]);
                    if (folder) Directory.Move(target, full); else File.Move(target, full);
                }
                else
                {
                    if (!File.Exists(full)) throw new FileProblem(Lang.T("« {0} » n’est plus là", done["path"]));
                    if (Hash(File.ReadAllBytes(full)) != (string)done["hash"]) throw new FileProblem(Lang.T("« {0} » a changé depuis", done["path"]));
                    if ((string)done["kind"] == "create") File.Delete(full);
                    else File.WriteAllBytes(full, File.ReadAllBytes(Path.Combine(kept, Path.GetFileName((string)done["copy"]))));
                }
                object made;
                if (done.TryGetValue("made", out made))
                    foreach (var folder in ((IList)made).Cast<string>().Reverse().Select(Full))
                        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
                return null;
            });
        }

        // ---- What a program has changed, for Rewind.cs ----

        // The full path of a file that a program has changed. Hidden folders are fine there, leaving the folder is not.
        string Own(string path)
        {
            var names = path.Split('/');
            if (names.Any(n => n.Length == 0 || n == "." || n == ".." || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) throw new FileProblem(Lang.T("ce chemin sort du dossier par un lien"));
            var full = Real(Path.Combine(new[] { Root }.Concat(names).ToArray()));
            if (!Within(full, Root) || full.Length == Root.Length) throw new FileProblem(Lang.T("ce chemin sort du dossier par un lien"));
            return full;
        }

        // Whether a file is still as the program, or its undoing, had left it.
        static bool Still(string full, IDictionary<string, object> file)
        {
            object hash;
            return new Snapshot.Stamp(new FileInfo(full)).ToString() == file["now"] as string || file.TryGetValue("hash", out hash) && hash is string && Rewind.Hash(full) == (string)hash;
        }

        // Exchanges a file with its copy in the folder "kept": what is there goes to the copy, for the way back. A file that was
        // moved goes back to its place. Returns the name of the copy that is of no more use, or null.
        public string Swap(IDictionary<string, object> file, string kept)
        {
            return Try(() =>
            {
                var path = (string)file["path"];
                object value;
                var to = file.TryGetValue("to", out value) ? value as string : null;
                var now = file.TryGetValue("now", out value) ? value as string : null;
                var copy = file.TryGetValue("copy", out value) ? value as string : null;
                var full = Own(path);
                if (to != null)
                {
                    var from = Own(to);
                    if (!File.Exists(from)) throw new FileProblem(Lang.T("« {0} » n’est plus là", to));
                    if (!Still(from, file)) throw new FileProblem(Lang.T("« {0} » a changé depuis", to));
                    if (File.Exists(full) || Directory.Exists(full)) throw new FileProblem(Lang.T("« {0} » existe de nouveau", path));
                    Directory.CreateDirectory(Path.GetDirectoryName(full));
                    File.Move(from, full);
                    file["path"] = to;
                    file["to"] = path;
                    return null;
                }
                bool there = File.Exists(full);
                if (now == null && (there || Directory.Exists(full))) throw new FileProblem(Lang.T("« {0} » existe de nouveau", path));
                if (now != null && !there) throw new FileProblem(Lang.T("« {0} » n’est plus là", path));
                if (there && !Still(full, file)) throw new FileProblem(Lang.T("« {0} » a changé depuis", path));
                var old = copy == null ? null : Path.Combine(kept, Path.GetFileName(copy));
                if (old != null && !File.Exists(old)) throw new FileProblem(Lang.T("les copies de ces fichiers ne sont plus sur ce PC"));
                string fresh = null;
                if (there)
                {
                    Directory.CreateDirectory(kept);
                    fresh = Guid.NewGuid().ToString("N");
                    var place = Path.Combine(kept, fresh);
                    if (old == null) File.Move(full, place);
                    else
                    {
                        // Better to know that it is open elsewhere before its copy is made.
                        if ((File.GetAttributes(full) & FileAttributes.ReadOnly) != 0) File.SetAttributes(full, File.GetAttributes(full) & ~FileAttributes.ReadOnly);
                        using (new FileStream(full, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                        File.Copy(full, place);
                    }
                    File.SetAttributes(place, FileAttributes.Normal);  // or else the discussion could not be deleted
                }
                if (old != null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(full));
                    // Written into the file that is there, which keeps its rights.
                    using (var from = File.OpenRead(old))
                    using (var target = new FileStream(full, FileMode.Create)) from.CopyTo(target);
                    File.SetLastWriteTimeUtc(full, File.GetLastWriteTimeUtc(old));
                }
                object hash, was;
                file.TryGetValue("hash", out hash);
                file.TryGetValue("was", out was);
                file["now"] = old == null ? null : new Snapshot.Stamp(new FileInfo(full)).ToString();
                file["copy"] = fresh;
                file["hash"] = was;
                file["was"] = hash;
                return copy;
            });
        }

        // Removes the folders that are empty now, the deepest first.
        public void Sweep(IEnumerable<string> folders)
        {
            foreach (var path in folders.OrderByDescending(p => p.Length))
                try { Directory.Delete(Own(path)); }
                catch (FileProblem) { }
                catch (IOException) { }  // not empty, or gone already
                catch (UnauthorizedAccessException) { }
        }

        public void Restore(IEnumerable<string> folders)
        {
            foreach (var path in folders)
                try { Directory.CreateDirectory(Own(path)); }
                catch (FileProblem) { }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        }

        // What a program did to a file, to show it. Its contents are left out if they are large, or if the file is no longer as it was.
        public Change Seen(IDictionary<string, object> file, string kept, bool undone)
        {
            object value;
            var path = (string)file["path"];
            var to = file.TryGetValue("to", out value) ? value as string : null;
            if (to != null) return new Change { Kind = "move", Path = undone ? to : path, To = undone ? path : to };
            var copy = file.TryGetValue("copy", out value) ? value as string : null;
            bool there = file.TryGetValue("now", out value) && value is string;
            var change = new Change { Path = path, Kind = there && copy != null ? "replace" : there != undone ? "create" : "delete" };
            try
            {
                var full = Own(path);
                var old = copy == null ? null : Path.Combine(kept, Path.GetFileName(copy));
                if (there && (!File.Exists(full) || !Still(full, file)) || new[] { there ? full : null, old }.Any(p => p != null && new FileInfo(p).Length > LargestOffice)) return change;
                byte[] here = there ? File.ReadAllBytes(full) : null, apart = old == null ? null : File.ReadAllBytes(old);
                change.Before = undone ? here : apart;
                change.After = undone ? apart : here;
                if (change.Before != null) change.Old = Shown(full, change.Before);
                if (change.After != null && (change.Before == null || change.Old != null)) change.New = Shown(full, change.After);
            }
            catch (FileProblem) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return change;
        }

        // ---- Comparing ----

        public static List<DiffLine> Compare(string old, string fresh)
        {
            const int Near = 3, Largest = 4000000;
            Func<string, string[]> split = t => t.Length == 0 ? new string[0] : Regex.Replace(t.Replace("\r\n", "\n"), "\n$", "").Split('\n');
            string[] a = split(old), b = split(fresh);
            int start = 0, end = 0;
            while (start < a.Length && start < b.Length && a[start] == b[start]) start++;
            while (end < a.Length - start && end < b.Length - start && a[a.Length - 1 - end] == b[b.Length - 1 - end]) end++;
            int rows = a.Length - start - end, columns = b.Length - start - end;
            var all = a.Take(start).Select(t => new DiffLine { Mark = ' ', Text = t }).ToList();
            int i = 0, j = 0;
            if ((long)rows * columns <= Largest)
            {
                // The longest run of common lines from each pair of positions.
                var common = new int[rows + 1, columns + 1];
                for (i = rows - 1; i >= 0; i--)
                    for (j = columns - 1; j >= 0; j--)
                        common[i, j] = a[start + i] == b[start + j] ? common[i + 1, j + 1] + 1 : Math.Max(common[i + 1, j], common[i, j + 1]);
                for (i = j = 0; i < rows && j < columns; )
                {
                    if (a[start + i] == b[start + j]) { all.Add(new DiffLine { Mark = ' ', Text = a[start + i++] }); j++; }
                    else if (common[i + 1, j] >= common[i, j + 1]) all.Add(new DiffLine { Mark = '-', Text = a[start + i++] });
                    else all.Add(new DiffLine { Mark = '+', Text = b[start + j++] });
                }
            }
            for (; i < rows; i++) all.Add(new DiffLine { Mark = '-', Text = a[start + i] });
            for (; j < columns; j++) all.Add(new DiffLine { Mark = '+', Text = b[start + j] });
            all.AddRange(a.Skip(a.Length - end).Select(t => new DiffLine { Mark = ' ', Text = t }));

            if (all.All(l => l.Mark == ' ')) return new List<DiffLine>();  // only the end of the last line changes
            var near = new bool[all.Count];
            for (int at = 0; at < all.Count; at++)
                if (all[at].Mark != ' ')
                    for (int n = Math.Max(0, at - Near); n <= Math.Min(all.Count - 1, at + Near); n++) near[n] = true;
            var shown = new List<DiffLine>();
            for (int at = 0; at < all.Count; at++)
                if (near[at]) shown.Add(all[at]);
                else if (at == 0 || near[at - 1]) shown.Add(new DiffLine { Mark = '…', Text = "" });
            return shown;
        }
    }
}
