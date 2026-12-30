// Keeps the program that a board holds before another one replaces it, so that the user can put it back with a button. It is read
// from the board by the tools that send programs to it, avrdude or esptool, unless Perlia has sent it itself: the files that were
// sent are then enough. The copies stay with the discussion and go away with it. They can hold what the old program knew, such as
// the password of a Wi-Fi: the model never sees them.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Perlia
{
    // The memory of one model of board, read and written by the tool of its family.
    sealed class Memory
    {
        const int Start = 0x9000, Table = 0x8000;  // of an ESP32: the beginning of its memory, with the list of what it holds

        readonly Dictionary<string, string> known;
        readonly bool esp;
        readonly string program, before;

        // From what the tools of Arduino say of a board. "Usable" is false when Perlia does not know how to read this one: some
        // change their port to be programmed, or go through another tool.
        public Memory(string properties)
        {
            known = new Dictionary<string, string>();
            foreach (Match line in Regex.Matches(properties, @"^([\w.-]+)=(.*?)\r?$", RegexOptions.Multiline)) known[line.Groups[1].Value] = line.Groups[2].Value;
            var tool = Of("upload.tool.default").Length > 0 ? Of("upload.tool.default") : Of("upload.tool");
            esp = tool == "esptool_py";
            var place = Of("tools." + tool + ".path");
            if (Of("upload.use_1200bps_touch") == "true" || !Regex.IsMatch(Of("upload.speed"), @"^\d+$") || !Regex.IsMatch(Of("build.mcu"), @"^\w+$") || place.Length == 0) return;
            if (esp)
            {
                if (Pieces().Count == 0) return;
                program = Path.Combine(place, Of("tools.esptool_py.cmd"));
                before = "--chip " + Of("build.mcu") + " --baud {1} --port {0} --before " + Said("default-reset") + " --after " + Said("hard-reset") + " ";
            }
            else if (tool == "avrdude" && Regex.IsMatch(Of("upload.protocol"), @"^\w+$") && Room > 0)
            {
                program = Path.Combine(place, "bin", "avrdude.exe");
                before = "\"-C" + Path.Combine(place, "etc", "avrdude.conf") + "\" -p" + Of("build.mcu") + " -c" + Of("upload.protocol") + " -P{0} -b{1} -D ";
            }
        }

        // An ESP32 written by esptool alone, with a program of one file that starts there.
        public static Memory Of(string tool, string chip, int start, string file)
        {
            var words = Regex.IsMatch(Path.GetFileName(Path.GetDirectoryName(tool)), @"^(esptool-)?[5-9]\.") ? "write-flash" : "write_flash";
            return new Memory("upload.tool=esptool_py\ntools.esptool_py.path=" + Path.GetDirectoryName(tool) + "\ntools.esptool_py.cmd=" + Path.GetFileName(tool) + "\nupload.speed=460800\nbuild.mcu=" + chip +
                "\ntools.esptool_py.upload.pattern_args=" + words + " 0x" + start.ToString("x") + " \"" + file + "\"\n");
        }

        public bool Usable { get { return program != null && File.Exists(program); } }
        public string Number = "";  // that an ESP32 has of its own, once it has answered

        string Of(string name) { string value; return known.TryGetValue(name, out value) ? value : ""; }

        // The space for programs on an Arduino. What starts them is after it, and must never be written.
        int Room { get { int size; return int.TryParse(Of("upload.maximum_size"), out size) ? size : 0; } }

        // The older esptool wants write_flash where the newer one wants write-flash.
        string Said(string word) { return Of("tools.esptool_py.upload.pattern_args").Contains("write_flash") ? Regex.Replace(word, @"(?<=\w)-(?=\w)", "_") : word; }

        // The files that the last compilation made for this board, each with its place in the memory.
        public List<KeyValuePair<int, string>> Pieces()
        {
            if (!esp) return new List<KeyValuePair<int, string>> { new KeyValuePair<int, string>(0, Path.Combine(Of("build.path"), Of("build.project_name") + ".hex")) };
            return Regex.Matches(Of("tools.esptool_py.upload.pattern_args"), @"\s0x([0-9a-fA-F]{1,7})\s+""([^""]+)""").Cast<Match>()
                        .Select(m => new KeyValuePair<int, string>(int.Parse(m.Groups[1].Value, NumberStyles.HexNumber), m.Groups[2].Value.Replace('/', '\\'))).ToList();
        }

        PythonRun Run(string port, string speed, string arguments, int seconds, Action<string> tell, CancellationToken cancel, bool whole = false)
        {
            var first = whole ? before.Replace("--chip " + Of("build.mcu"), "--chip auto").Replace(Said("hard-reset"), Said("watchdog-reset")) : before;
            var run = new Running(program, first.Replace("{0}", port).Replace("{1}", speed) + arguments, Path.GetTempPath()).Wait(seconds, cancel, tell);
            if (NumberIn(run.Text).Length > 0) Number = NumberIn(run.Text);
            return run;
        }

        // Whether the board holds these files now.
        public bool Holds(string port, List<KeyValuePair<int, string>> pieces, CancellationToken cancel)
        {
            // Not the small part of an ESP32 that says which program starts: it changes by itself.
            var files = pieces.Where(p => !esp || p.Key != 0xe000).ToList();
            var arguments = esp ? Said("verify-flash") + string.Concat(files.Select(p => " 0x" + p.Key.ToString("x") + " \"" + p.Value + "\"")) : "\"-Uflash:v:" + files[0].Value + ":" + Format(files[0].Value) + "\"";
            return Run(port, Of("upload.speed"), arguments, 120, null, cancel).Code == 0;
        }

        // A program for an Arduino is compiled to the text format of Intel. What is read from a board is not in it.
        static string Format(string file) { return file.EndsWith(".hex", StringComparison.Ordinal) ? "i" : "r"; }

        // Copies what the board holds to a file. Null means that it is done. "empty": there was no program.
        public PythonRun Copy(string port, string file, Action<string> tell, out bool empty, CancellationToken cancel)
        {
            empty = false;
            PythonRun run;
            if (!esp)
            {
                run = Run(port, Of("upload.speed"), "\"-Uflash:r:" + file + ":r\"", 180, tell, cancel);
                if (run.Code != 0 || !File.Exists(file)) return run;
                using (var all = File.Open(file, FileMode.Open)) if (all.Length > Room) all.SetLength(Room);
                empty = Blank(File.ReadAllBytes(file));
                return null;
            }
            // Its beginning says where the last part of its memory ends: reading the rest of a large one would take minutes.
            run = Run(port, Of("upload.speed"), Said("read-flash") + " 0 0x" + Start.ToString("x") + " \"" + file + "\"", 90, null, cancel);
            if (run.Code != 0 || !File.Exists(file)) return run;
            var start = File.ReadAllBytes(file);
            empty = Blank(start);
            if (empty) return null;
            int end = End(start);
            File.Delete(file);
            // A cable may be too poor for the usual speed: the board is asked again, more slowly.
            foreach (var speed in new[] { Of("upload.speed"), "460800" })
            {
                run = Run(port, speed, Said("read-flash") + " 0 " + (end > 0 ? "0x" + end.ToString("x") : "ALL") + " \"" + file + "\"", 900, tell, cancel);
                if (run.Code == 0 && File.Exists(file)) return null;
                if (run.Stopped.Length > 0) break;
            }
            return run;
        }

        static bool Blank(byte[] bytes) { return bytes.All(b => b == 0xFF); }

        // Where the last part of the memory of an ESP32 ends, or 0 if its list is not where it usually is.
        static int End(byte[] start)
        {
            long end = 0;
            bool files = false;  // MicroPython puts the files of the user after the end of its list, without a word about them there
            for (int at = Table; at + 32 <= start.Length && start[at] == 0xAA && start[at + 1] == 0x50; at += 32)
            {
                end = Math.Max(end, (long)BitConverter.ToUInt32(start, at + 4) + BitConverter.ToUInt32(start, at + 8));
                files |= start[at + 2] == 1 && start[at + 3] >= 0x81 && start[at + 3] <= 0x83;
            }
            return files && end > Start && end <= 32 << 20 ? (int)end : 0;
        }

        // Writes these files to the board, then checks them. "alone": nothing of what an ESP32 held must stay around them.
        public PythonRun Write(string port, List<KeyValuePair<int, string>> pieces, Action<string> tell, CancellationToken cancel, bool alone = false)
        {
            var arguments = esp ? Said("write-flash") + (alone ? " " + Said("--erase-all") : "") + " " + Said("--flash-mode") + " keep " + Said("--flash-freq") + " keep " + Said("--flash-size") + " keep" + string.Concat(pieces.Select(p => " 0x" + p.Key.ToString("x") + " \"" + p.Value + "\""))
                                : "\"-Uflash:w:" + pieces[0].Value + ":" + Format(pieces[0].Value) + "\"";
            return Run(port, Of("upload.speed"), arguments, 900, tell, cancel);
        }

        // Asks an ESP32 for its number. The other boards have none.
        public PythonRun Ask(string port, CancellationToken cancel) { Number = ""; return esp ? Run(port, "115200", Said("read-mac"), 60, null, cancel) : new PythonRun(); }

        // An ESP32 with a USB plug of its own, plugged in with its button BOOT held, waits for a program. Its control lines restart it
        // without having it look at the button again: only a restart of the whole chip does.
        public bool Wake(string port, CancellationToken cancel) { return esp && Run(port, "115200", Said("read-mac"), 60, null, cancel, true).Code == 0; }

        public static string NumberIn(string text) { return Regex.Match(text, @"^\s*MAC:\s*([0-9a-f:]{17,23})", RegexOptions.Multiline | RegexOptions.IgnoreCase).Groups[1].Value.ToLowerInvariant(); }
    }

    // ---- In the window ----

    sealed partial class Launcher
    {
        const long MostCopied = 512L << 20;  // bytes of programs of boards, in a discussion

        // The program that Perlia has last put on each board, by the place of the board, with the discussion that has its files.
        readonly Dictionary<string, KeyValuePair<Chat, Dictionary<string, object>>> held = new Dictionary<string, KeyValuePair<Chat, Dictionary<string, object>>>();

        // The files of a kept program, or null if one is missing.
        static List<KeyValuePair<int, string>> PiecesOf(Chat chat, object kept)
        {
            var pieces = new List<KeyValuePair<int, string>>();
            foreach (var each in (Get(kept, "files") as IList ?? new object[0]).OfType<string>())
            {
                var parts = Regex.Match(each, @"^([0-9a-f]{1,7}) ([0-9a-f]{24}\.(flash|hex))$");
                var file = Path.Combine(Kept(chat), parts.Groups[2].Value);
                if (!parts.Success || !File.Exists(file)) return null;
                pieces.Add(new KeyValuePair<int, string>(int.Parse(parts.Groups[1].Value, NumberStyles.HexNumber), file));
            }
            return pieces.Count > 0 ? pieces : null;
        }

        static bool OfBoard(string file) { return Regex.IsMatch(file, @"\.(flash|hex)$"); }
        static bool HasCopies(Chat chat) { return chat.Messages.SelectMany(Work).Any(step => PiecesOf(chat, Get(step, "old")) != null); }

        // Puts files with the discussion, under the name of what they hold.
        static List<object> KeepPieces(Chat chat, IEnumerable<KeyValuePair<int, string>> pieces)
        {
            Directory.CreateDirectory(Kept(chat));
            var names = new List<object>();
            foreach (var piece in pieces)
            {
                string name;
                using (var hash = SHA256.Create())
                using (var file = File.OpenRead(piece.Value)) name = BitConverter.ToString(hash.ComputeHash(file), 0, 12).Replace("-", "").ToLowerInvariant() + (Path.GetExtension(piece.Value) == ".hex" ? ".hex" : ".flash");
                var path = Path.Combine(Kept(chat), name);
                if (!File.Exists(path))
                {
                    File.Copy(piece.Value, path + ".new", true);
                    File.Move(path + ".new", path);
                }
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
                names.Add(piece.Key.ToString("x") + " " + name);
            }
            // The oldest go when a discussion holds too many.
            var all = new DirectoryInfo(Kept(chat)).GetFiles().Where(f => OfBoard(f.Name)).OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            long size = 0;
            foreach (var file in all) if ((size += file.Length) > MostCopied && !names.Any(n => ((string)n).EndsWith(file.Name, StringComparison.Ordinal))) file.Delete();
            return names;
        }

        // Keeps what the board holds, before it is replaced. An empty dictionary means that there was no program. Runs aside.
        Dictionary<string, object> CopyBoard(Chat chat, Board board, string name, Memory memory, Action<string> tell, CancellationToken cancel)
        {
            KeyValuePair<Chat, Dictionary<string, object>> last;
            lock (held) held.TryGetValue(board.Place, out last);
            if (last.Value == null) last = new KeyValuePair<Chat, Dictionary<string, object>>(chat, Latest(chat, board.Place));
            var pieces = last.Value == null ? null : PiecesOf(last.Key, last.Value);
            var port = board.Port;
            var copy = Path.Combine(Path.GetTempPath(), "perlia-" + Guid.NewGuid().ToString("N") + ".flash");
            try
            {
                if (pieces != null && (string)Get(last.Value, "board") == name && memory.Holds(port, pieces, cancel))
                {
                    var same = new Dictionary<string, object>(last.Value);
                    same["files"] = KeepPieces(chat, pieces);  // the last program may come from another discussion
                    return same;
                }
                port = Back(board, cancel).Port;
                bool empty;
                var failed = memory.Copy(port, copy, tell, out empty, cancel);
                if (failed != null) throw new CopyProblem(failed.Text.Length > 0 ? failed.Text : failed.Stopped);
                if (empty) return new Dictionary<string, object>();
                return Holding(board, name, memory.Number, KeepPieces(chat, new[] { new KeyValuePair<int, string>(0, copy) }));
            }
            catch (System.ComponentModel.Win32Exception problem) { throw new CopyProblem(problem.Message); }  // the tool does not start
            catch (OperationCanceledException)
            {
                memory.Ask(port, CancellationToken.None);  // an ESP32 waits for the end of the copy: this has it start again
                throw;
            }
            finally { try { File.Delete(copy); } catch (IOException) { } }
        }

        // What this discussion has last put on the board, for when Perlia has been closed since. It may hold something else now.
        static Dictionary<string, object> Latest(Chat chat, string place)
        {
            var step = chat.Messages.SelectMany(Work).LastOrDefault(s => Get(s, "new") is IDictionary && (string)Get(Get(s, "new"), "place") == place);
            return step == null ? null : Get(step, step.ContainsKey("undone") ? "old" : "new") as Dictionary<string, object>;
        }

        Dictionary<string, object> Holding(Board board, string name, string number, List<object> files)
        {
            var one = new Dictionary<string, object> { { "board", name }, { "place", board.Place }, { "usb", board.Usb }, { "number", number }, { "files", files } };
            var chip = Known(board);
            if (chip == null) return one;
            if (chip.Python) one["python"] = true;
            if (chip.Speed > 0) one["speed"] = chip.Speed;
            return one;
        }

        // What a board held before a new program.
        sealed class Former
        {
            public Dictionary<string, object> Old;  // null if there was nothing, or nothing that could be copied
            public PythonRun Failed;                // the board does not answer: sending would fail too
            public string Refused;                  // for the model, when the user would rather keep the old program
        }

        // Copies what the board holds, and asks the user when that fails.
        async Task<Former> KeepFormer(Chat chat, Panel trail, List<object> done, Board board, string name, Memory memory, Action<string> wait, CancellationToken cancel)
        {
            var former = new Former();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            bool ended = false;
            Action<string> copying = line => window.Dispatcher.BeginInvoke(new Action(() => { if (!cancel.IsCancellationRequested && !ended) wait(Lang.T("Copie du programme que la carte contient…") + Percent(line) + (clock.ElapsedMilliseconds > 10000 ? "\n" + Lang.T("Sur un ESP32, la première copie peut prendre une minute ou plus.") : "")); }));
            copying("");
            string failed = null;
            try { former.Old = await Task.Run(() => CopyBoard(chat, board, name, memory, copying, cancel), cancel); }
            catch (CopyProblem problem) { failed = problem.Message; }
            catch (IOException problem) { failed = problem.Message; }
            catch (UnauthorizedAccessException problem) { failed = problem.Message; }
            finally { ended = true; }
            if (failed != null)
            {
                Log("> " + Middle(failed, 600));
                // A board that does not answer would not take the program either.
                if (Advice(failed).Length > 0) former.Failed = new PythonRun { Code = 1, Text = failed };
                else
                {
                    wait(Lang.T("En attente de votre accord…"));
                    if (!await Consent(chat, trail, Lang.T("Perlia n’a pas pu copier le programme que la carte contient. Envoyer quand même le nouveau ?"),
                        new[] { Hint(Lang.T("Selon l’outil de la carte : {0}", Gist(failed))), Hint(Lang.T("Si vous continuez, l’ancien programme sera perdu."), "Warn") }, cancel))
                    {
                        TellBoard(chat, trail, done, new Dictionary<string, object> { { "shown", Lang.T("Rien n’est envoyé : l’ancien programme n’a pas pu être copié") } });
                        former.Refused = Lang.T("(L’ancien programme de la carte n’a pas pu être copié, et l’utilisateur ne veut pas le perdre : rien n’a été envoyé. N’insiste pas.)");
                    }
                }
            }
            if (former.Old != null && former.Old.Count == 0) former.Old = null;
            return former;
        }

        // How to read and write a board again, from the name under which its program was kept. Null if a tool is missing.
        Memory MemoryOf(string name, CancellationToken cancel)
        {
            if (name.StartsWith("micropython:", StringComparison.Ordinal)) return Firmware.Reach(BoardsPlace, name.Substring(12));
            var tool = Sketcher.Find(BoardsPlace);
            return tool == null ? null : tool.Reach(name, cancel);
        }

        // Notes the program that Perlia has just put on a board: the next one will find its files here.
        void Hold(Chat chat, Board board, Dictionary<string, object> program)
        {
            lock (held)
                if (program == null) held.Remove(board.Place);
                else held[board.Place] = new KeyValuePair<Chat, Dictionary<string, object>>(chat, program);
        }

        // Whether a board of Espressif has started by waiting for a program, instead of running its own.
        static bool Waits(string text)
        {
            var start = Regex.Match(text, @"boot:0x[0-9a-f]+ \((\w+)", RegexOptions.RightToLeft | RegexOptions.IgnoreCase);
            return start.Success && start.Groups[1].Value.StartsWith("DOWNLOAD", StringComparison.OrdinalIgnoreCase);
        }

        // What a board writes from the start of its program. One that waits for a program is freed first. Runs aside.
        static Wire.Heard Begin(Board board, int speed, string name, double seconds, Func<Memory> memory, CancellationToken cancel)
        {
            var heard = Wire.Talk(board, speed, null, true, name, seconds, cancel);
            if (!board.Direct || !Waits(heard.Text)) return heard;
            try
            {
                var tool = memory();
                if (tool == null || !tool.Wake(board.Port, cancel)) return heard;
            }
            catch (System.ComponentModel.Win32Exception) { return heard; }  // the tool does not start
            if (cancel.WaitHandle.WaitOne(1500)) cancel.ThrowIfCancellationRequested();  // it leaves the PC for a moment
            return Wire.Talk(Back(board, cancel), speed, null, true, name, seconds, cancel);
        }

        // How far the copy is, from the last line of the tool.
        static string Percent(string line)
        {
            var found = Regex.Match(line, @"(\d{1,3})(\.\d+)?\s?%", RegexOptions.RightToLeft);
            return found.Success ? " (" + Lang.T("{0} %", found.Groups[1].Value) + ")" : "";
        }

        // Below a program sent to a board: puts back the one that it has replaced, or this one again.
        void AddFormer(Chat chat, Panel line, Panel trail, Dictionary<string, object> step)
        {
            bool undone = step.ContainsKey("undone");
            var said = Hint(undone ? Lang.T("L’ancien programme a été remis sur la carte.") : "");
            said.Margin = new Thickness(0, 0, 0, 8);
            said.Visibility = undone ? Visibility.Visible : Visibility.Collapsed;
            System.Windows.Automation.AutomationProperties.SetLiveSetting(said, System.Windows.Automation.AutomationLiveSetting.Polite);
            trail.Children.Add(said);
            if (PiecesOf(chat, Get(step, undone ? "new" : "old")) == null) return;
            var back = AddAction(line, undone ? Lang.T("Remettre ce programme") : Lang.T("Remettre l’ancien programme"), undone ? Lang.T("Remettre ce programme sur la carte") : Lang.T("Remettre sur la carte le programme qu’elle avait avant"));
            back.Padding = new Thickness(8, 0, 8, 2);
            back.Margin = new Thickness(0, 0, 0, 6);
            back.Click += (s, e) => PutBack(chat, step, !undone, said);
        }

        async void PutBack(Chat chat, Dictionary<string, object> step, bool old, TextBlock said)
        {
            if (answering != null || undoing) return;
            var kept = (Dictionary<string, object>)Get(step, old ? "old" : "new");
            var pieces = PiecesOf(chat, kept);
            var tool = Sketcher.Find(BoardsPlace);
            Action<string> stop = text => MessageBox.Show(window, text, "Perlia", MessageBoxButton.OK, MessageBoxImage.Warning);
            if (pieces == null) { stop(Lang.T("La copie de ce programme n’est plus sur ce PC.")); return; }
            if (tool == null && !((string)Get(kept, "board")).StartsWith("micropython:", StringComparison.Ordinal)) { stop(Lang.T("Les outils Arduino ne sont pas sur ce PC. Cliquez sur « Télécharger » dans Réglages, « Cartes ».")); return; }
            // The same board, or the only one of its kind if it is now on another plug.
            var plugged = Board.Plugged().Where(b => b.Port.Length > 0).ToList();
            var alike = plugged.Where(b => b.Usb == (string)Get(kept, "usb")).ToList();
            var board = plugged.FirstOrDefault(b => b.Place == (string)Get(kept, "place")) ?? (alike.Count == 1 ? alike[0] : null);
            if (board == null) { stop(Lang.T("La carte n’est pas branchée. Branchez-la sur la même prise USB, puis recommencez.")); return; }
            if (MessageBox.Show(window, (old ? Lang.T("Remettre l’ancien programme sur la carte {0} ?", Which(board)) : Lang.T("Remettre ce programme sur la carte {0} ?", Which(board))) + "\n\n" +
                                Lang.T("Il remplace celui qu’elle contient maintenant et démarre tout de suite. Ce qui est branché sur la carte, comme un moteur, un relais ou un chauffage, peut se mettre en marche."), "Perlia",
                                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            undoing = true;
            Refresh();
            said.Visibility = Visibility.Visible;
            Action<string> tell = line => window.Dispatcher.BeginInvoke(new Action(() => { if (undoing) said.Text = Lang.T("Envoi du programme sur la carte… Ne la débranchez pas.") + Percent(line); }));
            tell("");
            string problem = null;
            bool waits = false;
            await Borrow(board);
            try
            {
                problem = await Task.Run(() =>
                {
                    var none = CancellationToken.None;
                    var memory = MemoryOf((string)Get(kept, "board"), none);
                    if (memory == null) return Lang.T("Les outils de ce modèle de carte ne sont plus sur ce PC.");
                    var number = Get(kept, "number") as string ?? "";
                    if (number.Length > 0)
                    {
                        var asked = memory.Ask(board.Port, none);
                        if (asked.Code != 0) return Failing(asked);
                        if (memory.Number != number) return Lang.T("Ce n’est pas la carte d’où vient ce programme : rien n’est changé.");
                    }
                    var run = memory.Write(Back(board, none).Port, pieces, tell, none);
                    if (run.Code != 0) return Failing(run);
                    if (board.Direct)
                        try { waits = Waits(Begin(Back(board, none), 115200, ((string)Get(kept, "board")).Replace("micropython:", "esp32:esp32:"), 1.5, () => memory, none).Text); }
                        catch (BoardProblem) { }  // the program is there: only listening has failed
                    return null;
                });
            }
            catch (BoardProblem trouble) { problem = trouble.Message + "."; }
            catch (IOException trouble) { problem = trouble.Message; }
            catch (UnauthorizedAccessException trouble) { problem = trouble.Message; }
            catch (System.ComponentModel.Win32Exception trouble) { problem = trouble.Message; }
            undoing = false;
            Refresh();
            Hold(chat, board, problem == null ? kept : null);
            if (closing) return;
            if (problem == null)
            {
                var note = Note(board);
                note.Python = Get(kept, "python") != null;
                note.Speed = Get(kept, "speed") == null ? 0 : Convert.ToInt32(Get(kept, "speed"));
                // Another program of this discussion may have been put back before.
                foreach (var other in chat.Messages.SelectMany(Work).Where(o => Get(o, "old") is IDictionary && (string)Get(Get(o, "old"), "place") == (string)Get(kept, "place"))) other.Remove("undone");
                if (old) step["undone"] = true;
                // For the model, after the last answer: what it had sent is no longer on the board.
                if (chat.Messages.Count > 0) chat.Messages[chat.Messages.Count - 1]["restored"] = new Dictionary<string, object> { { "board", Which(board) }, { "code", Get(kept, "code") } };
                var unsaved = SaveChat(chat);
                if (unsaved != null) problem = Lang.T("La discussion n’a pas pu être enregistrée : {0}", unsaved);
            }
            if (chat.Panel != null)
            {
                double place = chatScroll.VerticalOffset;
                ShowMessages(chat);
                if (chat == current) chatScroll.ScrollToVerticalOffset(place);
            }
            GiveBack();
            if (problem == null && waits) problem = Lang.T("Le programme est sur la carte, mais elle ne le démarre pas. Appuyez sur son bouton RESET, ou débranchez-la puis rebranchez-la sans tenir le bouton BOOT.");
            if (problem != null && !closing) stop(problem);
        }

        // What the model is told of a program that the user has put back after an answer.
        static string Restored(Dictionary<string, object> message)
        {
            var back = Get(message, "restored");
            if (back == null) return "";
            var code = Get(back, "code") as string;
            return code == null ? Lang.T("(Note de l’application : ensuite, l’utilisateur a remis lui-même sur la carte {0} le programme qu’elle contenait avant l’un des envois. C’est lui qu’elle contient maintenant. Perlia n’en a pas le texte : ne dis pas ce qu’il fait, sauf si tu l’avais envoyé juste avant.)", Get(back, "board"))
                                : Lang.T("(Note de l’application : ensuite, l’utilisateur a remis lui-même sur la carte {0} ce programme, que tu avais envoyé avant. C’est lui qu’elle contient maintenant :\n{1}\n)", Get(back, "board"), code);
        }

        // Why a program could not be put back, for the user.
        static string Failing(PythonRun run)
        {
            return Lang.T("Le programme n’a pas pu être remis sur la carte.") + "\n\n" + (Taken.IsMatch(run.Text) ? Lang.T("Son port est sans doute pris par un autre programme, comme le moniteur série d’Arduino IDE. Fermez-le, puis recommencez.")
                 : Deaf.IsMatch(run.Text) ? Lang.T("Tenez le bouton BOOT de la carte pendant le début de l’envoi, puis recommencez.")
                 : Gist(run.Text));
        }

        // The lines of the tool that say what went wrong, or else its last ones.
        static string Gist(string text)
        {
            var lines = text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToList();
            var bad = lines.Where(line => Regex.IsMatch(line, "error|fail|mismatch|unable|cannot|can't", RegexOptions.IgnoreCase)).ToList();
            return Middle(string.Join("\n", (bad.Count > 0 ? bad : lines).Reverse<string>().Take(4).Reverse()), 600);
        }
    }

    sealed class CopyProblem : Exception { public CopyProblem(string message) : base(message) { } }
}
