// Skills: instructions that the model follows for one kind of work. They use the open format of Agent Skills,
// a folder with a SKILL.md file and, for some, other files to read.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Perlia
{
    sealed class Skill
    {
        public string Name = "", Description = "", Body = "";
        public string Rest = "";     // the other lines of the header
        public string Folder;        // null before the installation
        public Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();  // those next to SKILL.md, only to install them

        public string Title { get { return char.ToUpper(Name[0]) + Name.Substring(1).Replace('-', ' '); } }

        // Name and description come first, between two lines of dashes. Without them, the whole text is the body.
        public static Skill Parse(string text)
        {
            text = text.Replace("\r\n", "\n").Replace('\r', '\n').TrimStart('\uFEFF', '\n', ' ');
            var skill = new Skill { Body = text.Trim() };
            var parts = Regex.Match(text, @"^---[ \t]*\n(.*?)\n---[ \t]*(\n|$)", RegexOptions.Singleline);
            if (!parts.Success) return skill;
            skill.Body = text.Substring(parts.Length).Trim();
            foreach (Match field in Regex.Matches(parts.Groups[1].Value + "\n", @"^([A-Za-z][\w-]*)[ \t]*:[ \t]*(.*\n(?:(?:[ \t]+.*|[ \t]*)\n)*)", RegexOptions.Multiline))
            {
                var key = field.Groups[1].Value;
                if (key == "name") skill.Name = Value(field.Groups[2].Value);
                else if (key == "description") skill.Description = Value(field.Groups[2].Value);
                else skill.Rest += field.Value.TrimEnd() + "\n";
            }
            return skill;
        }

        // A text in YAML: plain, quoted, or a block of indented lines.
        static string Value(string raw)
        {
            raw = Regex.Replace(raw.Trim(), @"^[>|][-+0-9]*[ \t]*(#.*)?\n", "\n");
            var value = Regex.Replace(raw, @"\s+", " ").Trim();
            if (value.Length > 1 && value[0] == '"' && value[value.Length - 1] == '"')
                return Regex.Replace(value.Substring(1, value.Length - 2), @"\\(.)", m => m.Groups[1].Value == "n" || m.Groups[1].Value == "t" ? " " : m.Groups[1].Value);
            if (value.Length > 1 && value[0] == '\'' && value[value.Length - 1] == '\'') return value.Substring(1, value.Length - 2).Replace("''", "'");
            return raw.StartsWith("\n") ? value : Regex.Replace(value, " #.*$", "");
        }

        public string Text()
        {
            return "---\nname: " + Name + "\ndescription: \"" + Description.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"\n" + Rest + "---\n\n" + Body + "\n";
        }
    }

    // The skills installed on this PC.
    static class Skills
    {
        const int MostFiles = 2000, MostBytes = 50 << 20;

        // A name that can also be the one of a folder.
        public static string Slug(string name)
        {
            var slug = Launcher.Cut(Regex.Replace(name.Normalize().ToLowerInvariant(), @"[^\p{L}\p{Nd}]+", "-").Trim('-'), 60).TrimEnd('-', '…');
            return slug.Length == 0 ? "" : Regex.IsMatch(slug, @"^(con|prn|aux|nul|com\d|lpt\d)$") ? "la-" + slug : slug;
        }

        public static List<Skill> Load(string root)
        {
            var skills = new List<Skill>();
            if (!Directory.Exists(root)) return skills;
            foreach (var folder in Directory.GetDirectories(root).Where(f => !Path.GetFileName(f).Contains(".")))
            {
                try
                {
                    var skill = Skill.Parse(Text(File.ReadAllBytes(Path.Combine(folder, "SKILL.md"))));
                    skill.Name = Path.GetFileName(folder);
                    skill.Folder = folder;
                    skills.Add(skill);
                }
                catch (IOException) { }  // not a skill
                catch (UnauthorizedAccessException) { }
                catch (FileProblem) { }
            }
            return skills.OrderBy(s => s.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        static string Text(byte[] bytes)
        {
            Encoding encoding;
            var text = Documents.Decode(bytes, out encoding);
            if (text == null) throw new FileProblem(Lang.T("ce n’est pas un texte"));
            return text;
        }

        // Reads the skills of a folder, an archive or a text, without installing anything. Not for the thread of the window.
        public static List<Skill> Open(string path)
        {
            try
            {
                var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                int total = 0;
                Action<string, Func<byte[]>> add = (name, read) =>
                {
                    name = name.Replace('\\', '/');
                    if (Regex.IsMatch(name, @"(^|/)(\.git|node_modules|__MACOSX|__pycache__)/|(^|/)(\.DS_Store|Thumbs\.db)$|/$")) return;
                    if (Regex.IsMatch(name, @"^/|(^|/)[^/]*(\.|\s)(/|$)|(^|/)\s|[<>:""|?*\x00-\x1F\p{Cf}]|(^|/)(con|prn|aux|nul|com\d|lpt\d)(\.|/|$)", RegexOptions.IgnoreCase)) throw new FileProblem(Lang.T("un nom de fichier n’est pas accepté : {0}", Launcher.Cut(name, 80)));
                    var bytes = read();
                    if (files.Count == MostFiles || (total += bytes.Length) > MostBytes) throw new FileProblem(Lang.T("il y a trop de fichiers, ou ils sont trop gros"));
                    files[name] = bytes;
                };
                if (Directory.Exists(path))
                {
                    var root = path.TrimEnd('\\') + "\\";
                    foreach (var file in Walk(new DirectoryInfo(root))) { var each = file; add(each.FullName.Substring(root.Length), () => Small(each)); }
                }
                else if (Regex.IsMatch(path, @"\.(zip|skill)$", RegexOptions.IgnoreCase))
                {
                    using (var archive = new ZipArchive(new MemoryStream(Documents.Load(path))))
                        foreach (var entry in archive.Entries) { var each = entry; add(each.FullName, () => Unpack(each)); }
                }
                else if (Regex.IsMatch(path, @"\.(md|markdown|txt)$", RegexOptions.IgnoreCase))
                {
                    var alone = Skill.Parse(Text(Documents.Load(path)));
                    if (alone.Name.Length == 0) alone.Name = Path.GetFileNameWithoutExtension(path);
                    alone.Name = Slug(alone.Name);
                    if (alone.Body.Length == 0) throw new FileProblem(Lang.T("le fichier est vide"));
                    return new List<Skill> { alone };
                }
                else throw new FileProblem(Lang.T("une compétence est un dossier, une archive .zip ou .skill, ou un texte .md"));
                return Find(files);
            }
            catch (UnauthorizedAccessException) { throw new FileProblem(Lang.T("Windows refuse l’accès à ce fichier")); }
            catch (InvalidDataException) { throw new FileProblem(Lang.T("cette archive est abîmée")); }
            catch (IOException e) { throw new FileProblem(e.Message.TrimEnd('.')); }
        }

        // Links are not followed: they may lead anywhere.
        static IEnumerable<FileInfo> Walk(DirectoryInfo folder)
        {
            foreach (var file in folder.EnumerateFiles().Where(f => (f.Attributes & FileAttributes.ReparsePoint) == 0)) yield return file;
            foreach (var inner in folder.EnumerateDirectories().Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0 && d.Name != ".git" && d.Name != "node_modules"))
                foreach (var file in Walk(inner)) yield return file;
        }

        static byte[] Small(FileInfo file)
        {
            if (file.Length > MostBytes) throw new FileProblem(Lang.T("il y a trop de fichiers, ou ils sont trop gros"));
            return Documents.Load(file.FullName);
        }

        // The size written in an archive can be false: count what really comes out.
        static byte[] Unpack(ZipArchiveEntry entry)
        {
            using (var from = entry.Open())
            {
                var bytes = new MemoryStream();
                var buffer = new byte[65536];
                for (int read; (read = from.Read(buffer, 0, buffer.Length)) > 0;)
                {
                    bytes.Write(buffer, 0, read);
                    if (bytes.Length > MostBytes) throw new FileProblem(Lang.T("il y a trop de fichiers, ou ils sont trop gros"));
                }
                return bytes.ToArray();
            }
        }

        // Each SKILL.md makes a skill with the files around it.
        static List<Skill> Find(Dictionary<string, byte[]> files)
        {
            var places = files.Keys.Where(n => Regex.IsMatch(n, @"(^|/)SKILL\.md$", RegexOptions.IgnoreCase)).Select(n => n.Substring(0, n.Length - 8)).OrderBy(p => p.Length).ToList();
            places = places.Where(p => !places.Any(o => o != p && p.StartsWith(o, StringComparison.OrdinalIgnoreCase))).ToList();
            if (places.Count == 0) throw new FileProblem(Lang.T("il ne contient pas de fichier SKILL.md"));
            var found = new List<Skill>();
            foreach (var place in places)
            {
                var skill = Skill.Parse(Text(files[place + "SKILL.md"]));
                if (skill.Name.Length == 0) skill.Name = Path.GetFileName(place.TrimEnd('/'));
                skill.Name = Slug(skill.Name);
                if (skill.Name.Length == 0 || skill.Description.Length == 0 || skill.Body.Length == 0) throw new FileProblem(Lang.T("le fichier SKILL.md doit donner un nom, une description et des consignes"));
                foreach (var each in files)
                    if (each.Key.Length > place.Length && each.Key.StartsWith(place, StringComparison.OrdinalIgnoreCase) && !each.Key.Equals(place + "SKILL.md", StringComparison.OrdinalIgnoreCase))
                        skill.Files[each.Key.Substring(place.Length)] = each.Value;
                if (found.All(s => s.Name != skill.Name)) found.Add(skill);
            }
            return found;
        }

        // Writes a skill, in place of the one that has its name or that it replaces. Everything is ready before the old one goes.
        public static void Save(string root, Skill skill, string replaced = null)
        {
            string place = Path.Combine(root, skill.Name), fresh = place + ".new", old = place + ".old";
            try
            {
                if (replaced != null)
                    foreach (var file in Walk(new DirectoryInfo(replaced)))
                        if (!file.FullName.Substring(replaced.Length + 1).Equals("SKILL.md", StringComparison.OrdinalIgnoreCase)) skill.Files[file.FullName.Substring(replaced.Length + 1)] = File.ReadAllBytes(file.FullName);
                foreach (var rest in new[] { fresh, old }) if (Directory.Exists(rest)) Directory.Delete(rest, true);
                Directory.CreateDirectory(fresh);
                File.WriteAllText(Path.Combine(fresh, "SKILL.md"), skill.Text());
                foreach (var each in skill.Files)
                {
                    var path = Path.Combine(fresh, each.Key.Replace('/', '\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllBytes(path, each.Value);
                }
                if (Directory.Exists(place)) Directory.Move(place, old);
                Directory.Move(fresh, place);
                if (Directory.Exists(old)) Directory.Delete(old, true);
                if (replaced != null && !replaced.Equals(place, StringComparison.OrdinalIgnoreCase)) Directory.Delete(replaced, true);
            }
            catch (UnauthorizedAccessException e) { throw new FileProblem(e.Message.TrimEnd('.')); }
            catch (IOException e) { throw new FileProblem(e.Message.TrimEnd('.')); }
            finally { skill.Files.Clear(); }
        }

        // What the model reads when it uses a skill: its instructions and the names of its files, or one of these files.
        public static string Use(Skill skill, string file, int line, int tokens)
        {
            var folder = new Workspace(skill.Folder, true);
            if (!string.IsNullOrWhiteSpace(file) && !file.Trim().Equals("SKILL.md", StringComparison.OrdinalIgnoreCase)) return folder.Read(file, line, tokens);
            var text = Documents.Start(skill.Body, tokens * 4 / 5);
            if (text.Length < skill.Body.Length) text += Lang.T("\n(Consignes coupées : elles sont trop longues.)");
            var others = folder.List("", tokens / 5).Split('\n').Where(l => l.Length > 0 && !l.StartsWith("SKILL.md |", StringComparison.OrdinalIgnoreCase)).ToList();
            return text + (others.Count > 0 ? Lang.T("\n\nFichiers de cette compétence, à lire avec « file » quand ses consignes en parlent :\n{0}", string.Join("\n", others)) : "");
        }
    }
}
