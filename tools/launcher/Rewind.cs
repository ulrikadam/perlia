// Lets the user undo what a program has changed in the working folder. Before the program starts, the files of the folder are
// copied one after the other into a single file, which goes away with Perlia. Afterwards, what was changed or deleted is taken
// from there and stays with the discussion, like the files that the model changes itself. What is too large, kept online or
// outside the folder is not copied, and the user is told so before they agree.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace Perlia
{
    // The files of a folder at one moment. Paths start from the folder, with "/" between names.
    sealed class Snapshot
    {
        const int Most = 20000;
        const FileAttributes Online = (FileAttributes)0x400000 | FileAttributes.Offline;
        static readonly Regex Skipped = new Regex(@"^(\.git|node_modules|vendor|__pycache__|\.venv|venv)$", RegexOptions.IgnoreCase);

        public struct Stamp
        {
            public long Length, Time;
            public Stamp(FileInfo file) { Length = file.Length; Time = file.LastWriteTimeUtc.Ticks; }
            public override string ToString() { return Length + ":" + Time; }
        }

        public readonly Dictionary<string, Stamp> Files = new Dictionary<string, Stamp>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Away = new HashSet<string>(StringComparer.OrdinalIgnoreCase);  // files that OneDrive would have to fetch
        public readonly List<string> Closed = new List<string>();  // folders of tools, not looked into

        // Null if there are too many files.
        public static Snapshot Of(string root)
        {
            var found = new Snapshot();
            root = root.TrimEnd('\\');
            var folders = new Queue<DirectoryInfo>(new[] { new DirectoryInfo(root) });
            while (folders.Count > 0)
                try
                {
                    foreach (var each in folders.Dequeue().EnumerateFileSystemInfos())
                    {
                        // Files kept online by OneDrive are marked in the same way as links.
                        if ((each.Attributes & FileAttributes.ReparsePoint) != 0 && !Workspace.Itself(each.FullName)) continue;
                        var path = each.FullName.Substring(root.Length + 1).Replace('\\', '/');
                        var file = each as FileInfo;
                        if (file != null)
                        {
                            found.Files[path] = new Stamp(file);
                            if ((file.Attributes & Online) != 0) found.Away.Add(path);
                        }
                        else if (Skipped.IsMatch(each.Name)) found.Closed.Add(path);
                        else
                        {
                            found.Folders.Add(path);
                            folders.Enqueue((DirectoryInfo)each);
                        }
                        if (found.Files.Count > Most) return null;
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            return found;
        }
    }

    // What a program has changed in a folder.
    sealed class Trace
    {
        public readonly List<string> Created = new List<string>(), Changed = new List<string>(), Deleted = new List<string>(), Moved = new List<string>();
        public readonly List<string> Bare = new List<string>();  // changed or deleted without a copy
        public readonly List<Dictionary<string, object>> Files = new List<Dictionary<string, object>>();  // what can be put back
        public List<string> Made, Gone;  // folders
        public long Size;                // of the copies kept
        public bool Any { get { return Created.Count + Changed.Count + Deleted.Count + Moved.Count > 0; } }
    }

    // The copy of one folder.
    sealed class Rewind : IDisposable
    {
        const long LargestFile = 200 << 20, Most = 500 << 20, Spare = 2L << 30;  // bytes: of a file, of a folder, to leave free on the disk
        const int LargestHash = 20 << 20;  // as large as the files that the model can change itself

        struct Copy { public Snapshot.Stamp Stamp; public long At; }

        public readonly string Root;
        readonly FileStream pack;
        Dictionary<string, Copy> copies = new Dictionary<string, Copy>(StringComparer.OrdinalIgnoreCase);

        public Rewind(string root, string place)
        {
            Root = root.TrimEnd('\\');
            Directory.CreateDirectory(place);
            // Left there if the PC stopped. Those of another Perlia are in use, and stay.
            foreach (var old in Directory.GetFiles(place, "*.copy"))
                try { File.Delete(old); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            pack = new FileStream(Path.Combine(place, Guid.NewGuid().ToString("N") + ".copy"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16, FileOptions.DeleteOnClose);
        }

        public void Dispose() { pack.Dispose(); }

        // The files to copy, the smallest first: what people write is small. "left" gets the others.
        static List<string> Choose(Snapshot found, List<string> left)
        {
            var chosen = new List<string>();
            long size = 0;
            foreach (var file in found.Files.OrderBy(f => f.Value.Length))
                if (found.Away.Contains(file.Key) || file.Value.Length > LargestFile || size + file.Value.Length > Most) left.Add(file.Key);
                else { size += file.Value.Length; chosen.Add(file.Key); }
            return chosen;
        }

        // What will not be copied, for the user to know before they agree.
        public static List<string> Left(Snapshot found)
        {
            var left = new List<string>();
            Choose(found, left);
            return found.Closed.Concat(left).OrderBy(p => p.Count(c => c == '/')).ThenBy(p => p, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        // Brings the copy up to date. "tell" gets the part done.
        public void Keep(Snapshot found, Action<double> tell, CancellationToken cancel)
        {
            if (pack.Length > 2 * Most) { copies.Clear(); pack.SetLength(0); }
            var old = copies;
            copies = new Dictionary<string, Copy>(StringComparer.OrdinalIgnoreCase);
            var todo = new List<string>();
            foreach (var path in Choose(found, new List<string>()))
            {
                Copy copy;
                if (old.TryGetValue(path, out copy) && copy.Stamp.Equals(found.Files[path])) copies[path] = copy; else todo.Add(path);
            }
            long size = todo.Sum(p => found.Files[p].Length), done = 0, told = 0;
            if (new DriveInfo(Path.GetPathRoot(pack.Name)).AvailableFreeSpace < size + Spare) return;  // the user reads afterwards that there is no copy
            var buffer = new byte[1 << 20];
            pack.Seek(0, SeekOrigin.End);
            foreach (var path in todo)
            {
                cancel.ThrowIfCancellationRequested();
                var stamp = found.Files[path];
                long at = pack.Position, length = 0;
                try
                {
                    var full = Path.Combine(Root, path.Replace('/', '\\'));
                    using (var file = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan))
                        for (int n; (n = file.Read(buffer, 0, buffer.Length)) > 0 && length <= stamp.Length; length += n)
                        {
                            cancel.ThrowIfCancellationRequested();
                            pack.Write(buffer, 0, n);
                            if (done + length - told > 16 << 20) tell((double)((told = done + length)) / size);
                        }
                    if (length == stamp.Length && new Snapshot.Stamp(new FileInfo(full)).Equals(stamp)) copies[path] = new Copy { Stamp = stamp, At = at };
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                done += stamp.Length;
            }
            pack.Flush();
        }

        static string Hash(Stream stream) { using (var sha = new SHA256CryptoServiceProvider()) return Convert.ToBase64String(sha.ComputeHash(stream)); }

        internal static string Hash(string full)
        {
            using (var file = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan)) return file.Length > LargestHash ? null : Hash(file);
        }

        string Hash(Copy copy)
        {
            if (copy.Stamp.Length > LargestHash) return null;
            var bytes = new byte[copy.Stamp.Length];
            pack.Seek(copy.At, SeekOrigin.Begin);
            for (int at = 0, n; at < bytes.Length; at += n)
                if ((n = pack.Read(bytes, at, bytes.Length - at)) == 0) throw new EndOfStreamException();
            return Hash(new MemoryStream(bytes));
        }

        // Takes a file out of the copy, for the folder "kept". Returns its name there.
        string Take(Copy copy, string kept)
        {
            Directory.CreateDirectory(kept);
            var name = Guid.NewGuid().ToString("N");
            var full = Path.Combine(kept, name);
            var buffer = new byte[1 << 20];
            pack.Seek(copy.At, SeekOrigin.Begin);
            using (var file = new FileStream(full, FileMode.CreateNew))
                for (long rest = copy.Stamp.Length; rest > 0; )
                {
                    int n = pack.Read(buffer, 0, (int)Math.Min(rest, buffer.Length));
                    if (n == 0) throw new EndOfStreamException();
                    file.Write(buffer, 0, n);
                    rest -= n;
                }
            File.SetLastWriteTimeUtc(full, new DateTime(copy.Stamp.Time, DateTimeKind.Utc));
            return name;
        }

        // What a program has changed since the copy, with what is needed to put it back in the folder "kept".
        public Trace Compare(Snapshot before, Snapshot after, string kept)
        {
            var trace = new Trace { Made = after.Folders.Except(before.Folders, StringComparer.OrdinalIgnoreCase).ToList(), Gone = before.Folders.Except(after.Folders, StringComparer.OrdinalIgnoreCase).ToList() };
            var created = new HashSet<string>(after.Files.Keys.Where(p => !before.Files.ContainsKey(p)), StringComparer.OrdinalIgnoreCase);
            var sames = created.ToLookup(p => after.Files[p]);
            Func<string, string> hash = path => { try { return Hash(Path.Combine(Root, path.Replace('/', '\\'))); } catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; } };
            foreach (var each in before.Files)
            {
                var path = each.Key;
                Snapshot.Stamp now;
                bool there = after.Files.TryGetValue(path, out now);
                if (there && now.Equals(each.Value)) continue;
                Copy copy;
                bool held = copies.TryGetValue(path, out copy) && copy.Stamp.Equals(each.Value);
                var was = held ? Hash(copy) : null;
                if (!there && each.Value.Length > 0)
                {
                    // A file that was only moved keeps its size and its date: there is no need of a copy, even for a large one.
                    var same = sames[each.Value].Where(created.Contains).OrderBy(p => Path.GetFileName(p).Equals(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase) ? 0 : 1).FirstOrDefault(p => was == null || hash(p) == was);
                    if (same != null)
                    {
                        created.Remove(same);
                        trace.Moved.Add(path + " → " + same);
                        trace.Files.Add(new Dictionary<string, object> { { "path", path }, { "to", same }, { "now", each.Value.ToString() } });
                        continue;
                    }
                }
                var fresh = there ? hash(path) : null;
                if (there && was != null && fresh == was) continue;  // only its date has changed
                (there ? trace.Changed : trace.Deleted).Add(path);
                if (!held) { trace.Bare.Add(path); continue; }
                var file = new Dictionary<string, object> { { "path", path }, { "copy", Take(copy, kept) }, { "was", was } };
                if (there) { file["now"] = now.ToString(); file["hash"] = fresh; }
                trace.Files.Add(file);
                trace.Size += each.Value.Length;
            }
            foreach (var path in created)
            {
                trace.Created.Add(path);
                trace.Files.Add(new Dictionary<string, object> { { "path", path }, { "now", after.Files[path].ToString() }, { "hash", hash(path) } });
            }
            return trace;
        }

        // ---- The list of a step, which stays with the discussion ----

        static readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        // Writes it and returns its name.
        public static string Write(Trace trace, string kept)
        {
            Directory.CreateDirectory(kept);
            var name = Guid.NewGuid().ToString("N");
            File.WriteAllText(Path.Combine(kept, name), json.Serialize(new Dictionary<string, object> { { "files", trace.Files }, { "made", trace.Made }, { "gone", trace.Gone } }));
            return name;
        }

        static Dictionary<string, object> ReadList(string kept, string name)
        {
            try { return (Dictionary<string, object>)json.DeserializeObject(File.ReadAllText(Path.Combine(kept, Path.GetFileName(name)))); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidCastException) { }
            throw new FileProblem(Lang.T("les copies de ces fichiers ne sont plus sur ce PC"));
        }

        static List<Dictionary<string, object>> FilesOf(Dictionary<string, object> list) { return (Launcher.Get(list, "files") as IList ?? new object[0]).OfType<Dictionary<string, object>>().ToList(); }
        static List<string> Names(Dictionary<string, object> list, string name) { return (Launcher.Get(list, name) as IList ?? new object[0]).OfType<string>().ToList(); }
        static bool Back(Dictionary<string, object> file) { return Equals(Launcher.Get(file, "back"), true); }

        // Puts the folder back as it was before the program, or with "again", as the program had left it. A file that has changed
        // since stays as it is. Returns how many files could not be done.
        public static int Turn(Workspace work, string kept, string name, bool again, List<string> problems)
        {
            var list = ReadList(kept, name);
            List<string> leaving = Names(list, again ? "gone" : "made"), coming = Names(list, again ? "made" : "gone");
            var files = FilesOf(list).Where(f => Back(f) == again).ToList();
            var over = new List<string>();
            int failed = 0;
            // First what goes away or moves, which may be in the way of the rest.
            foreach (var part in files.GroupBy(f => Launcher.Get(f, "to") != null ? 1 : Launcher.Get(f, "copy") == null ? 0 : 2).OrderBy(g => g.Key))
            {
                foreach (var file in part)
                    try
                    {
                        var old = work.Swap(file, kept);
                        if (old != null) over.Add(old);
                        file["back"] = !again;
                    }
                    catch (FileProblem problem) { failed++; problems.Add(problem.Message + "."); }
                work.Sweep(leaving);
            }
            work.Restore(coming);
            // The old copies are of use until the new list is there.
            var full = Path.Combine(kept, Path.GetFileName(name));
            File.WriteAllText(full + ".new", json.Serialize(list));
            File.Delete(full);
            File.Move(full + ".new", full);
            foreach (var old in over)
                try { File.Delete(Path.Combine(kept, old)); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            return failed;
        }

        // Lets the copies of a step go.
        public static void Forget(string kept, string name)
        {
            try
            {
                foreach (var file in FilesOf(ReadList(kept, name)))
                    if (Launcher.Get(file, "copy") is string) File.Delete(Path.Combine(kept, Path.GetFileName((string)Launcher.Get(file, "copy"))));
                File.Delete(Path.Combine(kept, Path.GetFileName(name)));
            }
            catch (FileProblem) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // The changes of a step, to show them. "rest" is how many are left out.
        public static List<Change> Changes(Workspace work, string kept, string name, int most, out int rest)
        {
            var files = FilesOf(ReadList(kept, name));
            rest = Math.Max(0, files.Count - most);
            return files.OrderBy(f => (string)(Back(f) ? Launcher.Get(f, "to") : null) ?? (string)f["path"], StringComparer.CurrentCultureIgnoreCase).Take(most).Select(file => work.Seen(file, kept, Back(file))).ToList();
        }
    }

    // ---- In the window ----

    sealed partial class Launcher
    {
        const long MostKept = 1L << 30;  // bytes of copies, in a discussion

        Rewind rewind;

        // Copies the folder before a program starts there. Returns what it holds, or null if it has too many files.
        Snapshot Remind(Chat chat, string folder, Action<string> wait, CancellationToken cancel)
        {
            if (chat.Id == null) chat.Id = NewId();  // the name of the folder that keeps the old files
            var found = Snapshot.Of(folder);
            if (rewind != null && (found == null || !rewind.Root.Equals(folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) CloseRewind();
            if (found == null) return null;
            try
            {
                if (rewind == null) rewind = new Rewind(folder, DataFile("undo"));
                rewind.Keep(found, part => window.Dispatcher.BeginInvoke(new Action(() => wait(Lang.T("Copie du dossier, pour pouvoir annuler… ({0})", (int)(part * 100) + " %")))), cancel);
            }
            catch (IOException problem) { Log("> " + problem.Message); }  // the program can run without a copy: what it changes is then told as such
            catch (UnauthorizedAccessException problem) { Log("> " + problem.Message); }
            return found;
        }

        void CloseRewind()
        {
            if (rewind != null) rewind.Dispose();
            rewind = null;
        }

        // What a program has changed since, or null if it cannot be told.
        Trace Traced(Chat chat, string folder, Snapshot before)
        {
            var after = before == null || rewind == null ? null : Snapshot.Of(folder);
            if (after == null) return null;
            try { return rewind.Compare(before, after, Kept(chat)); }
            catch (IOException problem) { Log("> " + problem.Message); }
            catch (UnauthorizedAccessException problem) { Log("> " + problem.Message); }
            return null;
        }

        // Tells the user, and the model, what a program has changed in the folder, and keeps what is needed to undo it.
        void TellChanges(Chat chat, string folder, Trace trace, Panel trail, List<object> done, StringBuilder told)
        {
            if (trace == null || !trace.Any) return;
            var lines = new List<string>();
            Action<List<string>, string> tell = (paths, text) =>
            {
                if (paths.Count == 0) return;
                paths.Sort(StringComparer.CurrentCultureIgnoreCase);
                lines.Add(text + " " + Listed(paths));
            };
            tell(trace.Created, Lang.T("Fichiers créés par le programme :"));
            tell(trace.Changed, Lang.T("Fichiers changés par le programme :"));
            tell(trace.Moved, Lang.T("Fichiers déplacés par le programme :"));
            tell(trace.Deleted, Lang.T("Fichiers effacés par le programme :"));
            foreach (var line in lines) told.Append('(').Append(line).Append(")\n");
            tell(trace.Bare, Lang.T("Sans copie, donc sans retour possible :"));
            var step = new Dictionary<string, object> { { "shown", string.Join("\n", lines) }, { "written", trace.Created.Concat(trace.Changed).Take(200).Cast<object>().ToList() } };
            if (trace.Files.Count > 0)
                try
                {
                    step["list"] = Rewind.Write(trace, Kept(chat));
                    step["kind"] = "program";
                    step["root"] = folder;
                    step["count"] = trace.Files.Count;
                    step["size"] = trace.Size;
                }
                catch (IOException problem) { Log("> " + problem.Message); }
                catch (UnauthorizedAccessException problem) { Log("> " + problem.Message); }
            done.Add(step);
            Prune(chat, done);
            AddWork(chat, trail, step);
        }

        // The oldest copies go when a discussion holds too many.
        static void Prune(Chat chat, List<object> done)
        {
            var steps = chat.Messages.SelectMany(Work).Concat(done.OfType<Dictionary<string, object>>()).Where(s => Get(s, "list") is string).ToList();
            long size = steps.Sum(s => Convert.ToInt64(Get(s, "size")));
            foreach (var step in steps.Take(steps.Count - 1))
            {
                if (size <= MostKept) return;
                size -= Convert.ToInt64(Get(step, "size"));
                Rewind.Forget(Kept(chat), (string)step["list"]);
                step.Remove("list");
            }
        }

        static bool Programmed(object step) { return Equals(Get(step, "kind"), "program") && Get(step, "list") is string && Get(step, "root") is string; }

        // The line of what a program has changed, with the buttons to see it, to undo it and to do it again.
        void AddTrace(Chat chat, Panel trail, Dictionary<string, object> step)
        {
            bool undone = step.ContainsKey("undone");
            var text = (string)step["shown"];
            var label = AddStep(trail, text);
            label.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            label.TextWrapping = TextWrapping.Wrap;
            label.Margin = new Thickness(0, 0, 0, 2);
            var line = new WrapPanel { Margin = new Thickness(-8, 0, 0, 6) };
            var details = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 10) };
            Func<string, string, string, Button> add = (title, name, style) =>
            {
                var button = AddAction(line, title, name);
                button.Style = (Style)window.FindResource(style);
                button.Padding = new Thickness(8, 0, 8, 2);
                button.Margin = new Thickness(0, 0, 4, 0);
                return button;
            };
            var first = text.Split('\n')[0];
            var turn = undone ? add(Lang.T("Rétablir"), Lang.T("Rétablir : {0}", first), "Again") : add(Lang.T("Annuler##undo"), Lang.T("Annuler : {0}", first), "Again");
            turn.Click += (s, e) => Undo(chat, new[] { step }, undone);
            var see = add(Lang.T("Voir les changements"), Lang.T("Voir ce que le programme a changé"), "Quiet");  // it works during the answer too
            see.Click += async (s, e) =>
            {
                bool open = details.Visibility == Visibility.Visible;
                details.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
                see.Content = open ? Lang.T("Voir les changements") : Lang.T("Cacher les changements");
                if (open || details.Children.Count > 0) return;
                var waiting = Hint(Lang.T("Lecture…"));
                details.Children.Add(waiting);
                List<Change> changes = null;
                string problem = null;
                int rest = 0;
                try { changes = await Task.Run(() => Rewind.Changes(new Workspace((string)step["root"]), Kept(chat), (string)step["list"], 40, out rest)); }
                catch (FileProblem trouble) { problem = trouble.Message; }
                details.Children.Remove(waiting);
                if (problem != null) { details.Children.Add(Hint(Lang.T("Échec : {0}.", problem), "Warn")); return; }
                foreach (var change in changes) details.Children.Add(Preview(change, true));
                if (rest > 0) details.Children.Add(Hint(Lang.T("… et {0} autres du même genre", rest)));
            };
            if (undone || step.ContainsKey("partly")) line.Children.Add(Hint(undone ? Lang.T(" (annulé)").Trim() : Lang.T(" (annulé en partie)").Trim()));
            trail.Children.Add(line);
            trail.Children.Add(details);
        }

        // Undoes what a program did, or does it again.
        void Turn(Chat chat, Dictionary<string, object> step, bool again, List<string> problems)
        {
            int failed;
            try { failed = Rewind.Turn(new Workspace((string)step["root"]), Kept(chat), (string)step["list"], again, problems); }
            catch (IOException problem) { throw new FileProblem(Workspace.Problem(problem)); }
            catch (UnauthorizedAccessException problem) { throw new FileProblem(problem.Message.TrimEnd('.')); }
            // With files left behind, the same button stays: they may be freed.
            if (failed == 0) step.Remove("partly"); else step["partly"] = true;
            if (failed > 0) return;
            if (again) step.Remove("undone"); else step["undone"] = true;
        }

        // What is said, before the user agrees, of what they will be able to undo.
        List<UIElement> Undoing(string folder, Snapshot found)
        {
            var same = Lang.T("Ce programme a les mêmes droits que vous sur ce PC, et Internet.") + " ";
            if (folder == null) return new List<UIElement> { Hint(same + Lang.T("Perlia ne pourra pas annuler ce qu’il change.")) };
            if (found == null) return new List<UIElement> { Hint(same + Lang.T("Le dossier contient trop de fichiers pour en garder une copie : Perlia ne pourra pas annuler ce qu’il change."), "Warn") };
            var said = new List<UIElement> { Hint(same + Lang.T("Perlia copie d’abord le dossier : vous pourrez annuler ce qu’il y change, mais pas ce qu’il fait ailleurs.")) };
            var left = Rewind.Left(found);
            if (left.Count > 0) said.Add(Hint(Lang.T("Trop gros, en ligne ou propres à des outils, ceci n’est pas copié : {0}.", string.Join(", ", left.Take(8)) + (left.Count > 8 ? Lang.T(" et {0} autres", left.Count - 8) : ""))));
            return said;
        }
    }
}
