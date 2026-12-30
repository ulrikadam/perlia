// Follows what a board measures for hours, while the user does something else: warns them with a notification of Windows when a value
// goes past a limit, and notes the measures in a workbook. The user begins it in the window of Live.cs, or asks the model for it.
// It ends with Perlia; closing the window only hides it meanwhile, and the PC does not go to sleep.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Perlia
{
    // Measures noted in a workbook, which is written again from time to time: a power cut only loses the last minutes.
    sealed class Notebook
    {
        const int Room = 1048000;  // the rows of a sheet of Excel, about

        struct Row { public DateTime When; public double[] Values; }

        public readonly string File;
        public readonly int Every;  // seconds between two rows
        readonly List<string> columns = new List<string>();
        readonly Dictionary<string, string> units = new Dictionary<string, string>();
        readonly List<Row> rows = new List<Row>();
        readonly Dictionary<string, double> latest = new Dictionary<string, double>();
        readonly object writing = new object();
        DateTime last, due, save;
        int saved = -1;

        public Notebook(string file, int every) { File = file; Every = every; }

        public string Problem { get; private set; }  // why the file cannot be written now
        public bool Full { get { lock (this) return rows.Count >= Room; } }
        public int Count { get { lock (this) return rows.Count; } }

        public void Take(DateTime when, List<Measure> measures)
        {
            lock (this)
            {
                // A board may write its values on several lines: a row waits for all of them.
                if (when >= due && measures.Any(m => latest.ContainsKey(m.Name))) Put(when);
                foreach (var measure in measures)
                {
                    if (!columns.Contains(measure.Name)) columns.Add(measure.Name);
                    if (measure.Unit.Length > 0) units[measure.Name] = measure.Unit;
                    latest[measure.Name] = measure.Value;
                }
                last = when;
            }
        }

        void Put(DateTime now)
        {
            if (latest.Count == 0 || rows.Count >= Room) return;
            double value;
            rows.Add(new Row { When = last, Values = columns.Select(c => latest.TryGetValue(c, out value) ? value : double.NaN).ToArray() });
            latest.Clear();
            due = due.Ticks == 0 || (now - due).TotalSeconds > Every ? now.AddSeconds(Every) : due.AddSeconds(Every);
        }

        // Whether it is time to write the file.
        public bool Due(DateTime now) { lock (this) return rows.Count != saved && rows.Count > 0 && now >= save; }

        // Writes the file. "end": what still waits goes too, and to another file if this one cannot be written. Returns its path, or null.
        public string Save(string summary, bool end)
        {
            lock (writing)
            {
                List<Row> all;
                List<string> titles, names;
                lock (this)
                {
                    if (end) Put(DateTime.UtcNow);
                    all = rows.ToList();
                    names = columns.ToList();
                    titles = names.Select(c => units.ContainsKey(c) ? c + " (" + units[c] + ")" : c).ToList();
                    save = DateTime.UtcNow.AddMinutes(all.Count < 20000 ? 1 : 5);
                }
                if (all.Count == 0) return null;
                var path = File;
                for (int time = 2; ; time++)
                    try
                    {
                        var fresh = path + ".tmp";
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        using (var file = System.IO.File.Create(fresh)) Write(file, titles, all, summary);
                        if (System.IO.File.Exists(path)) System.IO.File.Replace(fresh, path, null);
                        else System.IO.File.Move(fresh, path);
                        Problem = null;
                        lock (this) saved = all.Count;
                        return path;
                    }
                    catch (Exception e)
                    {
                        if (!(e is IOException || e is UnauthorizedAccessException)) throw;
                        try { System.IO.File.Delete(path + ".tmp"); }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                        Problem = System.IO.File.Exists(path) && e is IOException ? Lang.T("Ce fichier est ouvert dans Excel : Perlia y écrira la suite quand vous l’aurez fermé.") : e.Message;
                        if (!end || time > 9) return null;
                        path = Path.Combine(Path.GetDirectoryName(File), Path.GetFileNameWithoutExtension(File) + " (" + time + ").xlsx");
                    }
            }
        }

        // ---- The workbook ----

        const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", Links = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        static string Column(int index) { return index < 26 ? ((char)('A' + index)).ToString() : Column(index / 26 - 1) + (char)('A' + index % 26); }

        static string Words(string text) { return SecurityElement.Escape(Regex.Replace(text, @"[\x00-\x08\x0B-\x1F\uFFFE\uFFFF]|[\uD800-\uDFFF]", "")); }

        static string Cell(string place, string text, int style) { return "<c r=\"" + place + "\" s=\"" + style + "\" t=\"inlineStr\"><is><t xml:space=\"preserve\">" + Words(text) + "</t></is></c>"; }

        static void Write(Stream file, List<string> titles, List<Row> rows, string summary)
        {
            var date = Regex.Replace(Lang.Culture.DateTimeFormat.ShortDatePattern.ToLowerInvariant(), "[^dmy./ -]", "") + " hh:mm:ss";
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
            {
                Action<string, Action<TextWriter>> part = (name, write) =>
                {
                    using (var text = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Fastest).Open(), new UTF8Encoding(false)))
                    {
                        text.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n");
                        write(text);
                    }
                };
                part("[Content_Types].xml", t => t.Write("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                    "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
                    "<Override PartName=\"/xl/worksheets/sheet2.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/></Types>"));
                part("_rels/.rels", t => t.Write("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"" + Links + "/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>"));
                part("xl/workbook.xml", t => t.Write("<workbook xmlns=\"" + Main + "\" xmlns:r=\"" + Links + "\"><sheets><sheet name=\"" + Words(Lang.T("Mesures")) + "\" sheetId=\"1\" r:id=\"rId1\"/><sheet name=\"" + Words(Lang.T("Résumé##sheet")) + "\" sheetId=\"2\" r:id=\"rId2\"/></sheets></workbook>"));
                part("xl/_rels/workbook.xml.rels", t => t.Write("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"" + Links + "/worksheet\" Target=\"worksheets/sheet1.xml\"/>" +
                    "<Relationship Id=\"rId2\" Type=\"" + Links + "/worksheet\" Target=\"worksheets/sheet2.xml\"/><Relationship Id=\"rId3\" Type=\"" + Links + "/styles\" Target=\"styles.xml\"/></Relationships>"));
                // 0 usual, 1 bold, 2 date
                part("xl/styles.xml", t => t.Write("<styleSheet xmlns=\"" + Main + "\"><numFmts count=\"1\"><numFmt numFmtId=\"164\" formatCode=\"" + date + "\"/></numFmts><fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>" +
                    "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills><borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
                    "<cellXfs count=\"3\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/><xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/></cellXfs></styleSheet>"));
                part("xl/worksheets/sheet1.xml", t =>
                {
                    t.Write("<worksheet xmlns=\"" + Main + "\"><sheetViews><sheetView workbookViewId=\"0\" tabSelected=\"1\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews><cols><col min=\"1\" max=\"1\" width=\"20\" customWidth=\"1\"/>");
                    for (int i = 0; i < titles.Count; i++) t.Write("<col min=\"" + (i + 2) + "\" max=\"" + (i + 2) + "\" width=\"" + Math.Min(40, Math.Max(12, titles[i].Length + 3)) + "\" customWidth=\"1\"/>");
                    t.Write("</cols><sheetData><row r=\"1\">" + Cell("A1", Lang.T("Heure"), 1) + string.Concat(titles.Select((title, i) => Cell(Column(i + 1) + "1", title, 1))) + "</row>");
                    var letters = titles.Select((title, i) => Column(i + 1)).ToArray();
                    int at = 1;
                    foreach (var row in rows)
                    {
                        at++;
                        t.Write("<row r=\"" + at + "\"><c r=\"A" + at + "\" s=\"2\"><v>" + row.When.ToLocalTime().ToOADate().ToString("R", CultureInfo.InvariantCulture) + "</v></c>");
                        for (int i = 0; i < row.Values.Length; i++) if (!double.IsNaN(row.Values[i])) t.Write("<c r=\"" + letters[i] + at + "\"><v>" + row.Values[i].ToString("R", CultureInfo.InvariantCulture) + "</v></c>");
                        t.Write("</row>");
                    }
                    t.Write("</sheetData></worksheet>");
                });
                part("xl/worksheets/sheet2.xml", t => t.Write("<worksheet xmlns=\"" + Main + "\"><cols><col min=\"1\" max=\"1\" width=\"110\" customWidth=\"1\"/></cols><sheetData>" +
                    string.Concat(summary.Split('\n').Select((line, i) => "<row r=\"" + (i + 1) + "\">" + Cell("A" + (i + 1), line, 0) + "</row>")) + "</sheetData></worksheet>"));
            }
        }
    }

    // What Perlia follows on one board.
    sealed class Watch
    {
        sealed class Alarm { public string Name, Unit = ""; public double Limit, Worst; public bool Above, Past; public DateTime Back, At; public int Times; }

        const int Calm = 60;     // seconds: a value must stay that long on its side before the next warning
        const int Absence = 60;  // seconds without the board

        public readonly Feed Feed;
        public readonly string Called;     // the board
        public readonly DateTime Begun = DateTime.UtcNow;
        public DateTime? End;
        public Notebook Notes;
        readonly Action<string> alert;     // from any thread
        readonly List<Alarm> alarms = new List<Alarm>();
        readonly List<string> told = new List<string>();
        bool lost, mute;
        DateTime lastAlert;

        public Watch(Feed feed, string called, Action<string> alert)
        {
            Feed = feed;
            Called = called;
            this.alert = alert;
            feed.Measured += Take;
        }

        public void Warn(string name, double limit, bool above)
        {
            lock (this)
            {
                alarms.RemoveAll(a => a.Name == name && a.Above == above);
                alarms.Add(new Alarm { Name = name, Limit = limit, Above = above });
            }
        }

        public double[] Limits(string name) { lock (this) return alarms.Where(a => a.Name == name).Select(a => a.Limit).ToArray(); }

        static string Hour(DateTime time)
        {
            var local = time.ToLocalTime();
            return local.Date == DateTime.Today ? local.ToString("t", Lang.Culture) : local.ToString("ddd ", Lang.Culture) + local.ToString("t", Lang.Culture);
        }

        void Say(string text)
        {
            lock (this)
            {
                told.Add(Hour(DateTime.UtcNow) + "  " + text);
                if (told.Count > 200) told.RemoveAt(0);
                lastAlert = DateTime.UtcNow;
            }
            alert(text);
        }

        void Take(DateTime when, List<Measure> measures)
        {
            var notes = Notes;
            if (notes != null) notes.Take(when, measures);
            var news = new List<string>();
            lock (this)
            {
                lost = mute = false;
                foreach (var alarm in alarms)
                {
                    var measure = measures.FirstOrDefault(m => m.Name == alarm.Name);
                    if (measure == null) continue;
                    if (measure.Unit.Length > 0) alarm.Unit = measure.Unit;
                    bool past = alarm.Above ? measure.Value > alarm.Limit : measure.Value < alarm.Limit;
                    if (!past)
                    {
                        if (!alarm.Past) continue;
                        if (alarm.Back.Ticks == 0) alarm.Back = when;
                        else if ((when - alarm.Back).TotalSeconds >= Calm) alarm.Past = false;
                        continue;
                    }
                    alarm.Back = new DateTime();
                    if (alarm.Past) { alarm.Worst = alarm.Above ? Math.Max(alarm.Worst, measure.Value) : Math.Min(alarm.Worst, measure.Value); continue; }
                    alarm.Past = true;
                    alarm.Times++;
                    alarm.At = when;
                    alarm.Worst = measure.Value;
                    var value = (Curve.Full(measure.Value) + " " + alarm.Unit).Trim();
                    news.Add(alarm.Above ? Lang.T("{0} : {1}, au-dessus de {2}", alarm.Name, value, Curve.Full(alarm.Limit)) : Lang.T("{0} : {1}, en dessous de {2}", alarm.Name, value, Curve.Full(alarm.Limit)));
                }
            }
            foreach (var text in news) Say(text);
        }

        // A board that is no longer there, or says nothing more, must not pass for one where all is well. To call each second.
        public void Check(DateTime now)
        {
            var state = Feed.State;
            if (state == "lent" || state == "paused" || state.Length == 0) return;
            bool away = state != "on" && state != "speed";
            if (away && !lost && (now - Feed.Since).TotalSeconds > Absence)
            {
                lost = true;
                Say(Lang.T("La carte {0} ne répond plus depuis une minute. Est-elle débranchée ?", Called));
            }
            if (away || mute || lost) return;
            double usual;  // seconds between two measures
            lock (Feed) usual = Feed.Values.Select(v => (v.Points[v.Points.Count - 1].Key - v.Points[0].Key).TotalSeconds / Math.Max(1, v.Count - 1)).DefaultIfEmpty(0).Min();
            var last = Feed.LastValue > Begun ? Feed.LastValue : Begun;
            if ((now - last).TotalSeconds < Math.Max(120, usual * 10)) return;
            mute = true;
            Say(Lang.T("La carte {0} n’écrit plus de mesure depuis {1} min.", Called, (int)(now - last).TotalMinutes));
        }

        // How it goes: for the window, or whole, with what was measured.
        public string Tell(bool whole)
        {
            var lines = new List<string>();
            lock (this)
                foreach (var alarm in alarms)
                    lines.Add((alarm.Above ? Lang.T("Perlia vous prévient quand « {0} » passe au-dessus de {1}.", alarm.Name, Curve.Full(alarm.Limit)) : Lang.T("Perlia vous prévient quand « {0} » passe en dessous de {1}.", alarm.Name, Curve.Full(alarm.Limit))) + " " +
                        (alarm.Times == 0 ? Lang.T("Ce n’est pas arrivé.") : alarm.Times == 1 ? Lang.T("C’est arrivé une fois, à {0}.", Hour(alarm.At)) : Lang.T("C’est arrivé {0} fois, la dernière à {1}.", alarm.Times, Hour(alarm.At))));
            if (Notes != null)
            {
                lines.Add(Lang.T("Mesures notées dans {0} : {1} lignes, une toutes les {2}.", Notes.File, Notes.Count.ToString("N0", Lang.Culture), Lasting(Notes.Every)));
                if (Notes.Problem != null) lines.Add(Notes.Problem);
            }
            if (whole)
            {
                lines.Add(Lang.T("Suivi commencé à {0}.", Hour(Begun)));
                lock (Feed)
                    foreach (var v in Feed.Values)
                        lines.Add(Lang.T("« {0} » : dernière valeur {1}, minimum {2} à {3}, maximum {4} à {5}, moyenne {6}, sur {7} mesures.", v.Name + (v.Unit.Length > 0 ? " (" + v.Unit + ")" : ""), Curve.Full(v.Last), Curve.Full(v.Least), Hour(v.LeastAt),
                            Curve.Full(v.Most), Hour(v.MostAt), Curve.Mean(v), v.Count.ToString("N0", Lang.Culture)));
                lock (this) if (told.Count > 0) lines.Add(Lang.T("Alertes :") + "\n" + string.Join("\n", told));
            }
            else lines.Add(End == null ? Lang.T("Depuis {0}, jusqu’à ce que vous l’arrêtiez.", Hour(Begun)) : Lang.T("Depuis {0}, jusqu’à {1}.", Hour(Begun), Hour(End.Value)));
            return string.Join("\n", lines);
        }

        public static string Lasting(int seconds) { return seconds % 3600 == 0 ? Lang.T("{0} h", seconds / 3600) : seconds % 60 == 0 ? Lang.T("{0} min", seconds / 60) : Lang.T("{0} s", seconds); }

        // Writes the file for the last time, and returns where it is, or null.
        public string Close()
        {
            Feed.Measured -= Take;
            return Notes == null ? null : Notes.Save(Tell(true), true);
        }
    }

    // ---- In the window ----

    sealed partial class Launcher
    {
        const string WatchTool =
            "[{'type':'function','function':{'name':'board_watch','description':'Follow for hours what a board measures, while the user does something else: warn them with a Windows notification when a value goes past a limit, and note the measures in an Excel file. " +
            "The program of the board must write its measures on the serial port all the time, such as temperature: 23.5. It returns at once and goes on by itself. With only port, tell how it goes and what was measured.'," +
            "'parameters':{'type':'object','properties':{'port':{'type':'string'},'value':{'type':'string','description':'The value to follow, by the name that the board writes.'},'above':{'type':'number','description':'Warn when it goes above this.'},'below':{'type':'number','description':'Warn when it goes below this.'}," +
            "'file':{'type':'string','description':'To note all the measures: the name of a new .xlsx file.'},'every':{'type':'integer','description':'Seconds between two rows of this file: 10 by default.'}," +
            "'hours':{'type':'number','description':'How long. Leave it out to go on until the user stops it.'},'stop':{'type':'boolean','description':'Stop following this board.'}},'required':['port']}}}]";

        readonly Dictionary<string, Watch> watches = new Dictionary<string, Watch>();  // by the place of the board
        readonly System.Windows.Threading.DispatcherTimer watchTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        string alerted;  // the board of the last warning

        bool Watching { get { return watches.Count > 0; } }

        // What Perlia follows on the board of a reading, begun if need be.
        Watch WatchOf(Feed feed)
        {
            Watch watch;
            if (watches.TryGetValue(feed.Place, out watch)) return watch;
            feed.Paused = false;
            var place = feed.Place;
            return watches[place] = new Watch(feed, Called(feed.Now), text => window.Dispatcher.BeginInvoke(new Action(() => Alert(place, text))));
        }

        void Alert(string place, string text)
        {
            if (closing) return;
            Log("> " + text);
            ShowTray();
            alerted = place;
            Notify(text);
            if (!hidden && !window.IsActive) FlashWindow(new System.Windows.Interop.WindowInteropHelper(window).Handle, true);
        }

        // To call when one begins or ends.
        void WatchesChanged()
        {
            watchTimer.IsEnabled = Watching;
            StayAwake();
            ShowTray();
            DropFeeds();
        }

        void WireWatches()
        {
            watchTimer.Tick += (s, e) =>
            {
                var now = DateTime.UtcNow;
                foreach (var each in watches.Values.ToList())
                {
                    var watch = each;
                    watch.Check(now);
                    var notes = watch.Notes;
                    if (watch.End != null && now >= watch.End) { EndWatch(watch, Lang.T("La surveillance de la carte est finie.")); continue; }
                    if (notes == null) continue;
                    if (notes.Full) EndWatch(watch, Lang.T("Le classeur est plein : la surveillance de la carte s’arrête."));
                    else if (notes.Due(now)) Task.Run(() => notes.Save(watch.Tell(true), false));
                }
            };
        }

        // Ends it and writes its file. "why": told with a notification.
        async void EndWatch(Watch watch, string why = null)
        {
            if (!watches.Remove(watch.Feed.Place)) return;
            var file = await Task.Run(() => watch.Close());
            if (closing) return;
            if (why != null) Alert(watch.Feed.Place, file == null ? why : why + "\n" + file);
            else if (watch.Notes != null && file == null) Alert(watch.Feed.Place, Lang.T("Aucune mesure n’a pu être notée.") + (watch.Notes.Problem == null ? "" : " " + watch.Notes.Problem));
            else if (file != null) Alert(watch.Feed.Place, Lang.T("Mesures gardées dans {0}", file));
            WatchesChanged();
        }

        // Before Perlia ends.
        void CloseWatches()
        {
            watchTimer.Stop();
            foreach (var watch in watches.Values) watch.Close();
            watches.Clear();
        }

        // Whether Perlia may end although it follows a board.
        bool MayLeave()
        {
            return !Watching || MessageBox.Show(window, Lang.T("Perlia surveille une carte. Le quitter arrête la surveillance. Les mesures déjà notées sont gardées."), "Perlia", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;
        }

        // The user chooses the file.
        void NoteBy(Window owner, Feed feed, int every)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { FileName = MeasuresName(), DefaultExt = ".xlsx", Filter = Lang.T("Classeur Excel") + "|*.xlsx" };
            if (current.Folder != null && Directory.Exists(current.Folder)) dialog.InitialDirectory = current.Folder;
            if (dialog.ShowDialog(owner) != true) return;
            WatchOf(feed).Notes = new Notebook(dialog.FileName, every);
            WatchesChanged();
        }

        static string MeasuresName() { return Lang.T("Mesures") + " " + DateTime.Now.ToString("yyyy-MM-dd HH'h'mm", CultureInfo.InvariantCulture); }

        // The model asks for it.
        async Task<string> Follow(Chat chat, Workspace work, object arguments, Panel trail, List<object> done, Action<string> wait, CancellationToken cancel)
        {
            var board = await At(Get(arguments, "port"));
            Watch watch;
            watches.TryGetValue(board.Place, out watch);
            if (Yes(Get(arguments, "stop")))
            {
                if (watch == null) return Lang.T("(Perlia ne surveillait pas cette carte.)");
                watches.Remove(board.Place);
                var kept = await Task.Run(() => watch.Close());
                WatchesChanged();
                TellBoard(chat, trail, done, new Dictionary<string, object> { { "shown", Lang.T("Surveillance de la carte {0} arrêtée", Which(board)) } });
                return watch.Tell(true) + (kept == null ? "" : "\n" + Lang.T("(Le classeur est ici : {0})", kept));
            }
            double above, below, hours;
            bool over = Number(Get(arguments, "above"), out above), under = Number(Get(arguments, "below"), out below), timed = Number(Get(arguments, "hours"), out hours) && hours > 0;
            var file = (Get(arguments, "file") as string ?? "").Trim();
            var name = (Get(arguments, "value") as string ?? "").Trim();
            if (!over && !under && file.Length == 0)
                return watch != null ? watch.Tell(true) : Lang.T("(Perlia ne surveille pas cette carte. Donne « above » ou « below » avec « value », ou « file ».)");

            // What the board writes says whether there is something to follow.
            wait(Lang.T("Perlia écoute la carte…"));
            var feed = FeedOf(board);
            feed.Paused = false;
            Func<List<string>> names = () => { lock (feed) return feed.Values.Select(v => v.Name).ToList(); };
            for (var clock = System.Diagnostics.Stopwatch.StartNew(); clock.ElapsedMilliseconds < 15000; )
            {
                var there = names();
                if (there.Count > 0 && (name.Length == 0 || Alike(there, name) != null || (DateTime.UtcNow - feed.Values[0].Points[0].Key).TotalSeconds > 5) || feed.State.Length > 8) break;  // a state so long is a problem
                await Task.Delay(200, cancel);
            }
            var seen = names();
            if (seen.Count == 0)
            {
                long none = 0;
                var said = string.Join("\n", feed.After(ref none).Select(l => l.Text));
                var trouble = feed.State.Length > 8 ? feed.State : null;
                DropFeeds();
                if (trouble != null) throw new BoardProblem(trouble);
                return said.Length == 0 ? Lang.T("(La carte n’a rien écrit en 15 secondes. Son programme doit écrire ses mesures sur le port série sans arrêt, par exemple « temperature: 23.5 » toutes les 2 secondes. Corrige-le, puis recommence.)")
                    : Lang.T("(Perlia ne trouve pas de mesure dans ce que la carte écrit. Son programme doit écrire par exemple « temperature: 23.5 », une ligne par mesure. Corrige-le, puis recommence. Voici ce qu’elle écrit :\n{0}\n)", Middle(said, 1500));
            }
            var followed = name.Length > 0 ? Alike(seen, name) : seen.Count == 1 ? seen[0] : null;
            if ((over || under) && followed == null)
            {
                DropFeeds();
                return Lang.T("(Donne dans « value » le nom exact de l’une de ces valeurs : {0}.)", string.Join(", ", seen));
            }

            string path = null;
            int every = Whole(Get(arguments, "every"), 10, 86400);
            if (file.Length > 0)
            {
                if (watch != null && watch.Notes != null) return Lang.T("(Les mesures de cette carte sont déjà notées dans {0}.)", watch.Notes.File);
                file = Regex.Replace(file, @"\.(xlsx|xls|csv)$", "", RegexOptions.IgnoreCase) + ".xlsx";
                // Without a folder of its own, in the documents of the user.
                if (work == null) file = Regex.Replace(Path.GetFileName(file.Replace('/', '\\')), @"[<>:""|?*\x00-\x1F]", " ").Trim();
                path = await Task.Run(() => (work ?? new Workspace(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments))).New(file));
            }
            var parts = new List<string>();
            if (over) parts.Add(Lang.T("vous prévenir si « {0} » passe au-dessus de {1}", followed, Curve.Full(above)));
            if (under) parts.Add(Lang.T("vous prévenir si « {0} » passe en dessous de {1}", followed, Curve.Full(below)));
            if (path != null) parts.Add(Lang.T("noter les mesures dans {0}, une ligne toutes les {1}", Path.GetFileName(path), Watch.Lasting(every)));
            var what = string.Join(" ; ", parts);
            // A new file always waits for the user, as for the other tools.
            if (path != null || !Freely)
            {
                wait(Lang.T("En attente de votre accord…"));
                var details = new List<UIElement> { Hint(Lang.T("Perlia va {0}.", what)) };
                if (path != null) details.Add(Hint(path));
                details.Add(Hint(Lang.T("La surveillance continue après la réponse, même si vous fermez la fenêtre. Le PC ne se met pas en veille pendant ce temps.")));
                if (!await Consent(chat, trail, Lang.T("Le modèle demande votre accord pour surveiller la carte {0}", Which(board)), details, cancel))
                {
                    DropFeeds();
                    TellBoard(chat, trail, done, new Dictionary<string, object> { { "shown", Lang.T("Refusé : {0}", Lang.T("surveillance de la carte {0}", Which(board))) } });
                    return Lang.T("Refusé par l’utilisateur : rien n’est surveillé. N’insiste pas. Demande-lui ce qu’il préfère.");
                }
            }
            Record(chat, "board");
            watch = WatchOf(FeedOf(board));
            if (over) watch.Warn(followed, above, true);
            if (under) watch.Warn(followed, below, false);
            if (path != null) watch.Notes = new Notebook(path, every);
            if (timed) watch.End = DateTime.UtcNow.AddHours(Math.Min(hours, 24 * 365));
            WatchesChanged();
            TellBoard(chat, trail, done, new Dictionary<string, object> { { "shown", Lang.T("Surveillance de la carte {0} : {1}", Which(board), what) }, { "watch", board.Place } });
            string values;
            lock (watch.Feed) values = string.Join(", ", watch.Feed.Values.Select(v => v.Name + " = " + (Curve.Full(v.Last) + " " + v.Unit).Trim()));
            return Lang.T("(La surveillance est en marche. Valeurs en ce moment : {0}. Une notification de Windows préviendra l’utilisateur{1}. Elle continue sans toi, même s’il ferme la fenêtre de Perlia, mais s’arrête s’il quitte Perlia ou éteint le PC. Il peut la suivre et l’arrêter avec le bouton « Voir en direct ». Plus tard, rappelle board_watch avec le port seul pour savoir ce qui a été mesuré.)",
                values, timed ? Lang.T(", et la surveillance s’arrêtera à {0}", watch.End.Value.ToLocalTime().ToString("t", Lang.Culture)) : "") + (path == null ? "" : "\n" + Lang.T("(Classeur : {0}. Perlia l’écrit chaque minute.)", path));
        }

        static bool Number(object value, out double number)
        {
            number = 0;
            return value != null && double.TryParse(Convert.ToString(value, Invariant).Replace(',', '.'), NumberStyles.Float, Invariant, out number);
        }

        // The name that the board writes for the one that the model gives.
        static string Alike(List<string> names, string wanted)
        {
            Func<string, string> bare = name => string.Concat(name.Normalize(NormalizationForm.FormD).Where(char.IsLetterOrDigit)).ToLowerInvariant();
            var plain = bare(wanted);
            return names.FirstOrDefault(n => n == wanted) ?? names.FirstOrDefault(n => bare(n) == plain) ?? (plain.Length < 3 ? null : names.FirstOrDefault(n => bare(n).Contains(plain) || bare(n).Length > 2 && plain.Contains(bare(n))));
        }

        // Its line in an answer.
        void AddWatch(Panel trail, Dictionary<string, object> step)
        {
            var line = new WrapPanel();
            AddStep(line, (string)step["shown"]);
            AddLive(line, (string)step["watch"]);
            trail.Children.Add(line);
        }
    }
}
