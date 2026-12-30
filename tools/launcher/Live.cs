// Shows the user what a board writes as it comes, with a curve for each value that it names, such as "temperature: 23.5". One
// thread per board reads it while this window is open or while Watch.cs needs it. It lends the port to whoever sends a program or
// a text to the board, then takes it back: the user never has to close this window for that.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Perlia
{
    // A value that a board has written.
    sealed class Measure { public string Name, Unit = ""; public double Value; }

    // Finds the values in the lines of a board: "temp: 23.5 °C, hum = 45 %", {"temp":23.5}, "Temperature 23.5", or numbers alone.
    sealed class Gauge
    {
        public const int Most = 8;  // values
        const string Number = @"[-+]?(?:\d+(?:\.\d+)?|\.\d+)(?:[eE][-+]?\d{1,3})?";
        const string Units = "(?:%RH|%|°C|°F|°|hPa|kPa|Pa|mbar|bar|kWh|Wh|kW|mW|W|mV|kV|V|mAh|mA|µA|uA|A|km/h|m/s|mm|cm|km|m|lux|lx|MHz|kHz|Hz|rpm|tr/min|ms|µs|us|s|min|kg|mg|g|N|dBm|dB|ppm|ppb|µg/m3|µg/m³|L/min|l/min|mL|ml|L|l|kΩ|Ω|ohm|C|F|K)";
        const string Letters = @"[\p{L}_]";

        static readonly Regex labelled = new Regex(@"(?<name>" + Letters + @"(?:[\p{L}\p{N}_ ./()°%-]{0,38}?[\p{L}\p{N}_)])??)\s*[:=]\s*(?<value>" + Number + @")(?![\d.:/])(?:\s*(?<unit>" + Units + @")(?![\p{L}\d/]))?(?=$|[\s,;|)])");
        static readonly Regex sentence = new Regex(@"^(?<name>" + Letters + @"[^\d:=,;]{0,38}?)\s+(?<value>" + Number + @")\s*(?<unit>" + Units + @")?\s*[.!]?$");
        static readonly Regex alone = new Regex("^(?<value>" + Number + ")(?<unit>" + Units + ")?$"), unit = new Regex("^" + Units + "$");
        // What the chips of Espressif say when they start, errors, and addresses.
        static readonly Regex noise = new Regex(@"^\s*(ets |rst:|ESP-ROM:|Build:|configsip:|clk_drv:|mode:|load:|entry |SPIWP:|csum |boot:|Saved PC:|Core +\d|Backtrace:|Guru |[EWIDV] \(\d+\)|\[\s*\d+\]\[[EWIDV]\]|MPY:|>>>|Traceback|File )|\b(?:[0-9A-Fa-f]{2}:){5}[0-9A-Fa-f]{2}\b|://");

        string[] heads;  // the names of the columns, when the board writes them once and then only numbers

        public List<Measure> Read(string line)
        {
            var found = new List<Measure>();
            if (line.Length > 1000 || noise.IsMatch(line)) return found;
            var text = Regex.Replace(line, @"[""{}\[\]]", " ").Trim();
            foreach (Match match in labelled.Matches(text)) Add(found, match.Groups["name"].Value, match);
            if (found.Count > 0) return found;
            var words = Regex.Split(text.Trim(',', ';', ' '), @"\s*[,;]\s*|\s+");
            foreach (var word in words)
            {
                var number = alone.Match(word);
                if (number.Success && found.Count < Most) Add(found, "#" + (found.Count + 1), number);
                else if (found.Count > 0 && found.Last().Unit.Length == 0 && unit.IsMatch(word)) found.Last().Unit = word;
                else { found.Clear(); break; }
            }
            if (found.Count > 0)
            {
                for (int i = 0; i < found.Count; i++)
                    found[i].Name = heads != null && heads.Length == found.Count ? heads[i] : found.Count == 1 ? Lang.T("Valeur") : Lang.T("Valeur {0}", i + 1);
                return found;
            }
            var named = Regex.Split(text, @"\s*[,;\t]\s*");
            if (named.Length > 1 && named.Length <= Most && named.Distinct().Count() == named.Length && named.All(name => name.Length <= 30 && Regex.IsMatch(name, "^" + Letters + @"[^:=]*$"))) heads = named;
            var said = sentence.Match(text);
            if (said.Success) Add(found, said.Groups["name"].Value, said);
            return found;
        }

        static void Add(List<Measure> found, string name, Match match)
        {
            double value;
            name = Regex.Replace(name, @"\s+", " ").Trim();
            if (found.Count >= Most || found.Any(m => m.Name == name)) return;
            if (!double.TryParse(match.Groups["value"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value) || double.IsInfinity(value)) return;
            found.Add(new Measure { Name = name, Unit = match.Groups["unit"].Value, Value = value });
        }
    }

    // One value of a board since the reading began. The times are those of UTC: a night can hold a change of hour.
    sealed class Series
    {
        const int Room = 40000;

        public string Name, Unit = "";
        public readonly List<KeyValuePair<DateTime, double>> Points = new List<KeyValuePair<DateTime, double>>();
        public double Least = double.MaxValue, Most = double.MinValue, Sum;
        public DateTime LeastAt, MostAt;
        public long Count;

        public double Last { get { return Points[Points.Count - 1].Value; } }

        public void Add(DateTime when, Measure measure)
        {
            if (measure.Unit.Length > 0) Unit = measure.Unit;
            Points.Add(new KeyValuePair<DateTime, double>(when, measure.Value));
            Count++;
            Sum += measure.Value;
            if (measure.Value < Least) { Least = measure.Value; LeastAt = when; }
            if (measure.Value > Most) { Most = measure.Value; MostAt = when; }
            if (Points.Count < Room) return;
            // The older half takes less room: of four points, the lowest and the highest stay, in their order.
            var thin = new List<KeyValuePair<DateTime, double>>();
            for (int i = 0; i < Room / 2; i += 4)
            {
                int low = i, high = i;
                for (int j = i + 1; j < i + 4; j++) { if (Points[j].Value < Points[low].Value) low = j; if (Points[j].Value > Points[high].Value) high = j; }
                if (low == high) high = i + 3;
                thin.Add(Points[Math.Min(low, high)]);
                thin.Add(Points[Math.Max(low, high)]);
            }
            Points.RemoveRange(0, Room / 2);
            Points.InsertRange(0, thin);
        }
    }

    // Reads a board all the time, on a thread of its own.
    sealed class Feed : IDisposable
    {
        public struct Line { public DateTime When; public string Text; }

        const int Kept = 4000;  // lines
        static readonly int[] speeds = { 115200, 9600, 57600, 74880, 38400, 19200, 230400 };

        public readonly string Place;
        public readonly List<Series> Values = new List<Series>();  // under lock(this), as the lines
        public Func<string, string> Hide = text => text;           // what must never be shown: see Wifi.cs
        public Action<DateTime, List<Measure>> Measured = (when, measures) => { };

        readonly CancellationTokenSource stop = new CancellationTokenSource();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly ManualResetEvent free = new ManualResetEvent(true);  // the port is closed
        readonly object gate = new object();
        readonly Queue<string> sending = new Queue<string>();
        readonly List<Line> lines = new List<Line>();
        readonly Gauge gauge = new Gauge();
        readonly string usb;
        long total;         // lines since the beginning
        int lent, speed;    // speed: 0 while it is not known
        bool paused, given, good;
        int bad;
        volatile string state = "";

        public Feed(Board board, int speed)
        {
            Place = board.Place;
            Now = board;
            usb = board.Usb;
            this.speed = speed;
            given = speed > 0;
            new Thread(Work) { IsBackground = true, Name = "Board" }.Start();
        }

        public Board Now { get; private set; }  // where the board is plugged in
        public DateTime Since { get; private set; }  // the last sign of the board, or its last leaving
        public DateTime LastValue { get; private set; }

        // "", "on", "speed", "lent", "paused", "gone", or why it cannot be read.
        public string State { get { return state; } }
        void Become(string now) { if (state == now) return; state = now; Since = DateTime.UtcNow; }

        public bool Paused { get { return paused; } set { lock (gate) paused = value; wake.Set(); if (value) free.WaitOne(3000); } }

        // 0 finds it again.
        public int Speed { get { return speed; } set { lock (gate) { speed = value; given = value > 0; good = false; bad = 0; } wake.Set(); } }

        // Closes the port for another use of the board. Waits for it: to call aside.
        public void Lend()
        {
            lock (gate) lent++;
            wake.Set();
            free.WaitOne(5000);
        }

        public void TakeBack(int now)
        {
            if (now > 0 && now != speed) Speed = now;
            lock (gate) if (lent > 0) lent--;
            wake.Set();
        }

        public void Send(string text) { lock (sending) sending.Enqueue(text); }

        // The lines after the "seen" first ones, which it moves on.
        public List<Line> After(ref long seen)
        {
            lock (this)
            {
                int count = (int)Math.Min(lines.Count, total - seen);
                seen = total;
                return lines.Skip(lines.Count - count).ToList();
            }
        }

        public long Total { get { lock (this) return total; } }

        public void Clear() { lock (this) { lines.Clear(); Values.Clear(); } }

        void Rest(int wait) { WaitHandle.WaitAny(new[] { stop.Token.WaitHandle, wake }, wait); }

        void Work()
        {
            while (!stop.IsCancellationRequested)
            {
                bool away;
                lock (gate)
                {
                    away = lent > 0 || paused;
                    if (away) { Become(lent > 0 ? "lent" : "paused"); free.Set(); } else free.Reset();
                }
                if (away) { Rest(500); continue; }
                var plugged = Board.Plugged().Where(b => b.Port.Length > 0).ToList();
                // Without a number of its own, the same board has another name on another plug.
                var alike = plugged.Where(b => b.Usb == usb).ToList();
                var now = plugged.FirstOrDefault(b => b.Place == Place) ?? (alike.Count == 1 ? alike[0] : null);
                if (now == null) { Become("gone"); Rest(1000); continue; }
                Now = now;
                try { Listen(now); }
                catch (OperationCanceledException) { }
                catch (BoardProblem problem) { Become(problem.Message); Rest(1000); }  // unplugged, most often: the next turn says so
            }
            free.Set();
        }

        void Listen(Board board)
        {
            var part = new List<byte>();
            var silence = Stopwatch.StartNew();
            int used = speed > 0 ? speed : speeds[0], next = 0;
            using (var cable = new Cable(board, used, stop.Token))
                for (var waiting = new List<byte>(); lent == 0 && !paused; )
                {
                    bool find = board.Wired && !given;
                    Become(find && !good ? "speed" : "on");
                    if (speed > 0 && speed != used) { cable.Speed = used = speed; waiting.Clear(); part.Clear(); }
                    string text = null;
                    lock (sending) if (sending.Count > 0) text = sending.Dequeue();
                    if (text != null) cable.Write(Wire.Bytes(text));
                    var more = cable.Read(100);
                    if (more.Length > 0) silence.Restart();
                    waiting.AddRange(more);
                    if (waiting.Count > 0 && find)
                    {
                        if (waiting.Count < 32 && silence.ElapsedMilliseconds < 400) continue;
                        if (!Wire.Readable(waiting))
                        {
                            waiting.Clear();
                            part.Clear();
                            // A few bad signs are not a wrong speed: a chip that starts may write some at another one.
                            if (++bad < (good ? 4 : 1)) continue;
                            bad = 0;
                            good = false;
                            next = (Array.IndexOf(speeds, used) + 1) % speeds.Length;
                            cable.Speed = used = speeds[next];
                            continue;
                        }
                        bad = 0;
                        good = true;
                        speed = used;
                    }
                    foreach (var one in waiting)
                    {
                        if (one != '\n' && part.Count < 2000) { part.Add(one); continue; }
                        End(part);
                        if (one != '\n') part.Add(one);
                    }
                    waiting.Clear();
                    if (part.Count > 0 && silence.ElapsedMilliseconds > 3000) End(part);  // a line without its end
                }
        }

        void End(List<byte> part)
        {
            var text = Hide(Wire.Plain(part));
            part.Clear();
            if (text.Length == 0) return;
            var when = DateTime.UtcNow;
            var measures = gauge.Read(text);
            lock (this)
            {
                lines.Add(new Line { When = when, Text = text });
                total++;
                if (lines.Count > Kept * 5 / 4) lines.RemoveRange(0, lines.Count - Kept);
                foreach (var measure in measures)
                {
                    var series = Values.FirstOrDefault(s => s.Name == measure.Name);
                    if (series == null && Values.Count >= Gauge.Most) continue;
                    if (series == null) Values.Add(series = new Series { Name = measure.Name });
                    series.Add(when, measure);
                }
                Since = when;
            }
            if (measures.Count == 0) return;
            LastValue = when;
            Measured(when, measures);
        }

        public void Dispose() { stop.Cancel(); }
    }

    // One value over time, with the limits that the user watches.
    sealed class Curve : FrameworkElement
    {
        const double Left = 58, Right = 14, Top = 8, Bottom = 22;
        KeyValuePair<DateTime, double>[] points = new KeyValuePair<DateTime, double>[0];
        double[] limits = new double[0];
        DateTime from, to;
        string unit = "";
        double pointed = -1;

        public Curve() { Height = 150; }

        public void Show(KeyValuePair<DateTime, double>[] shown, DateTime start, DateTime end, string of, double[] watched)
        {
            points = shown;
            from = start;
            to = end;
            unit = of;
            limits = watched;
            InvalidateVisual();
        }

        protected override void OnMouseMove(MouseEventArgs e) { pointed = e.GetPosition(this).X; InvalidateVisual(); }
        protected override void OnMouseLeave(MouseEventArgs e) { pointed = -1; InvalidateVisual(); }

        // A number as short as it can be on a scale of this step.
        public static string Said(double value, double step)
        {
            int decimals = step <= 0 || step >= 1 ? 0 : Math.Min(6, (int)Math.Ceiling(-Math.Log10(step) - 1e-9));
            return Math.Abs(value) >= 1e7 || Math.Abs(value) < 1e-4 && value != 0 && step < 1e-4 ? value.ToString("0.##E+0", Lang.Culture) : value.ToString("N" + decimals, Lang.Culture);
        }

        static double Step(double span)
        {
            double size = Math.Pow(10, Math.Floor(Math.Log10(span / 3)));
            return new[] { 1, 2, 5, 10 }.Select(times => times * size).First(step => span / step <= 4.01);
        }

        FormattedText Text(string text, string color, double size = 12)
        {
            return new FormattedText(text, Lang.Culture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, (Brush)TryFindResource(color), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }

        protected override void OnRender(DrawingContext drawing)
        {
            double width = ActualWidth - Left - Right, height = ActualHeight - Top - Bottom, span = (to - from).TotalSeconds;
            drawing.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));  // for the mouse
            if (points.Length == 0 || width < 40 || span <= 0) return;
            double low = Math.Min(points.Min(p => p.Value), limits.DefaultIfEmpty(double.MaxValue).Min()), high = Math.Max(points.Max(p => p.Value), limits.DefaultIfEmpty(double.MinValue).Max());
            if (high - low < Math.Max(1e-9, Math.Abs(high) * 1e-6)) { double around = Math.Max(0.5, Math.Abs(high) * 0.02); low -= around; high += around; }
            double step = Step(high - low);
            low = Math.Floor(low / step + 1e-9) * step;
            high = Math.Ceiling(high / step - 1e-9) * step;
            Func<double, double> y = value => Top + (high - value) / (high - low) * height;
            Func<DateTime, double> x = time => Left + (time - from).TotalSeconds / span * width;

            var line = new Pen((Brush)TryFindResource("Line"), 1);
            for (int i = 0; low + i * step <= high + step / 2; i++)
            {
                double level = Math.Round(y(low + i * step)) + 0.5;
                drawing.PushOpacity(0.6);
                drawing.DrawLine(line, new Point(Left, level), new Point(Left + width, level));
                drawing.Pop();
                var label = Text(Said(low + i * step, step), "Muted");
                drawing.DrawText(label, new Point(Left - 8 - label.Width, level - label.Height / 2));
            }
            foreach (var tick in new[] { 0.0, 1 / 3.0, 2 / 3.0, 1 })
            {
                var label = Text(At(from.AddSeconds(span * tick), span), "Muted");
                drawing.DrawText(label, new Point(Math.Min(Left + width * tick - label.Width * tick, ActualWidth - label.Width), Top + height + 5));
            }
            foreach (var limit in limits)
                drawing.DrawLine(new Pen((Brush)TryFindResource("Warn"), 1.5) { DashStyle = new DashStyle(new double[] { 4, 3 }, 0) }, new Point(Left, y(limit)), new Point(Left + width, y(limit)));

            // The line stops where the board was silent for long.
            var gaps = Enumerable.Range(1, Math.Max(0, points.Length - 1)).Select(i => (points[i].Key - points[i - 1].Key).TotalSeconds).OrderBy(g => g).ToArray();
            double silence = gaps.Length == 0 ? 0 : Math.Max(5, gaps[gaps.Length / 2] * 6);
            var color = (Brush)TryFindResource("Chart1");
            var pen = new Pen(color, 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var path = new StreamGeometry();
            using (var draw = path.Open())
                for (int i = 0; i < points.Length; )
                {
                    // Several points for one column of the screen: their lowest and their highest say as much.
                    double column = Math.Floor(x(points[i].Key));
                    int first = i, lowest = i, highest = i;
                    for (i++; i < points.Length && Math.Floor(x(points[i].Key)) == column; i++) { if (points[i].Value < points[lowest].Value) lowest = i; if (points[i].Value > points[highest].Value) highest = i; }
                    bool begins = first == 0 || (points[first].Key - points[first - 1].Key).TotalSeconds > silence;
                    foreach (var at in new[] { first, Math.Min(lowest, highest), Math.Max(lowest, highest), i - 1 }.Distinct())
                    {
                        var point = new Point(x(points[at].Key), y(points[at].Value));
                        if (begins) { draw.BeginFigure(point, false, false); begins = false; }
                        draw.LineTo(point, true, true);
                    }
                }
            drawing.PushClip(new RectangleGeometry(new Rect(Left - 2, 0, width + 4, ActualHeight)));
            drawing.DrawGeometry(null, pen, path);
            drawing.Pop();

            var ring = new Pen((Brush)TryFindResource("Panel"), 2);
            var last = points[points.Length - 1];
            if (pointed < Left - 6)
            {
                drawing.DrawEllipse(color, ring, new Point(x(last.Key), y(last.Value)), 5, 5);
                return;
            }
            var near = points.OrderBy(p => Math.Abs(x(p.Key) - pointed)).First();
            var mark = new Point(x(near.Key), y(near.Value));
            drawing.DrawLine(line, new Point(mark.X, Top), new Point(mark.X, Top + height));
            drawing.DrawEllipse(color, ring, mark, 5, 5);
            var amount = Text((Full(near.Value) + " " + unit).Trim(), "Ink", 13);
            amount.SetFontWeight(FontWeights.SemiBold);
            var hour = Text(near.Key.ToLocalTime().ToString("T", Lang.Culture), "Muted");
            double wide = Math.Max(amount.Width, hour.Width) + 20, tall = amount.Height + hour.Height + 12;
            double side = mark.X + 12 + wide > ActualWidth ? mark.X - 12 - wide : mark.X + 12, up = Math.Max(0, Math.Min(mark.Y - tall / 2, ActualHeight - tall));
            drawing.DrawRoundedRectangle((Brush)TryFindResource("Raised"), line, new Rect(side, up, wide, tall), 6, 6);
            drawing.DrawText(amount, new Point(side + 10, up + 5));
            drawing.DrawText(hour, new Point(side + 10, up + 6 + amount.Height));
        }

        static string At(DateTime time, double span) { return time.ToLocalTime().ToString(span < 600 ? "T" : "t", Lang.Culture); }

        public static string Mean(Series of) { return of.Most > of.Least ? Said(of.Sum / of.Count, (of.Most - of.Least) / 100) : Full(of.Least); }

        // A value as the board has written it.
        public static string Full(double value) { return Math.Abs(value) >= 1e7 || Math.Abs(value) < 1e-4 && value != 0 ? value.ToString("0.###E+0", Lang.Culture) : value.ToString("#,0.####", Lang.Culture); }
    }

    // ---- The window ----

    sealed partial class Launcher
    {
        readonly Dictionary<string, Feed> feeds = new Dictionary<string, Feed>();  // by the place of the board
        readonly List<Feed> borrowed = new List<Feed>();
        LiveView live;

        static readonly double[] LiveSpans = { 60, 600, 3600, 0 };  // seconds, 0 for everything

        // The reading of a board, begun if need be.
        Feed FeedOf(Board board)
        {
            Feed feed;
            if (feeds.TryGetValue(board.Place, out feed)) return feed;
            var chip = Known(board);
            feeds[board.Place] = feed = new Feed(board, chip == null ? 0 : chip.Speed) { Hide = Unnamed };
            return feed;
        }

        // Stops the readings that nobody follows any more.
        void DropFeeds()
        {
            foreach (var feed in feeds.Values.Where(f => !watches.ContainsKey(f.Place) && (live == null || live.Feed != f)).ToList())
            {
                feeds.Remove(feed.Place);
                feed.Dispose();
            }
        }

        // To call before the port of a board is used, on the thread of the window. GiveBack ends it.
        Task Borrow(Board board)
        {
            Feed feed;
            if (!feeds.TryGetValue(board.Place, out feed) || borrowed.Contains(feed)) return Task.FromResult(0);
            borrowed.Add(feed);
            return Task.Run(() => feed.Lend());
        }

        void GiveBack()
        {
            foreach (var feed in borrowed)
            {
                var chip = Known(feed.Now);
                feed.TakeBack(chip == null ? 0 : chip.Speed);
            }
            borrowed.Clear();
        }

        // Shows a board in its window, or the first one that is plugged in.
        void OpenLive(string place)
        {
            var boards = Board.Plugged().Where(b => b.Likely && b.Port.Length > 0).ToList();
            var board = boards.FirstOrDefault(b => b.Place == place) ?? boards.FirstOrDefault();
            if (board == null)
            {
                MessageBox.Show(window, Lang.T("Aucune carte n’est branchée. Branchez-la avec un câble USB qui transmet les données : certains ne servent qu’à charger."), "Perlia", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (live == null) live = new LiveView(this);
            live.Open(board);
        }

        void CloseLive()
        {
            if (live != null) live.Close();
            foreach (var feed in feeds.Values) feed.Dispose();
            feeds.Clear();
        }

        // A button below a program or a reading of a board.
        void AddLive(Panel line, string place)
        {
            if (unguarded || boardsSwitch.IsChecked != true) return;
            var see = AddAction(line, Lang.T("Voir en direct"), Lang.T("Voir en direct ce que la carte écrit"));
            see.Style = (Style)window.FindResource("Quiet");
            see.Padding = new Thickness(8, 0, 8, 2);
            see.Margin = new Thickness(0, 0, 0, 6);
            see.Click += (s, e) => OpenLive(place);
        }

        // What a board writes, its curves, and what Perlia watches in it.
        sealed class LiveView
        {
            readonly Launcher main;
            readonly Window view = new Window { Title = "Perlia", Width = 900, Height = 800, MinWidth = 620, MinHeight = 480, WindowStartupLocation = WindowStartupLocation.CenterScreen, FontFamily = new FontFamily("Segoe UI"), FontSize = 14, UseLayoutRounding = true };
            readonly System.Windows.Threading.DispatcherTimer timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            readonly ComboBox boards = new ComboBox { MinWidth = 260 }, speeds = new ComboBox { Width = 170, Margin = new Thickness(10, 0, 0, 0) };
            readonly TextBlock state = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(14, 0, 14, 0) }, none;
            readonly Button pause = new Button(), clear = new Button();
            readonly StackPanel curves = new StackPanel(), watched = new StackPanel();
            readonly TextBox text = new TextBox { IsReadOnly = true, AcceptsReturn = true, FontFamily = new FontFamily("Consolas"), FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top, BorderThickness = new Thickness(0) };
            readonly TextBox entry = new TextBox();
            readonly Button send = new Button { Margin = new Thickness(8, 0, 0, 0) };
            readonly StackPanel ranges = new StackPanel { Orientation = Orientation.Horizontal };
            readonly Dictionary<string, Row> rows = new Dictionary<string, Row>();
            // To be warned
            readonly WrapPanel ask = new WrapPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0) };
            readonly ComboBox which = new ComboBox { MinWidth = 150 }, side = new ComboBox { MinWidth = 160, Margin = new Thickness(8, 0, 0, 0) };
            readonly TextBox limit = new TextBox { Width = 90, Margin = new Thickness(8, 0, 8, 0) };
            // To note the measures
            readonly Button note = new Button();
            readonly WrapPanel jot = new WrapPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0) };
            readonly ComboBox every = new ComboBox { Width = 110, Margin = new Thickness(0, 0, 8, 0) };
            readonly TextBlock words = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13.5, LineHeight = 20 };
            double span = LiveSpans[0];
            long seen;
            bool filling;
            Watch followed;  // the one on screen

            public Feed Feed;

            sealed class Row { public Border Card; public TextBlock Value, Range; public Curve Curve; }

            public LiveView(Launcher launcher)
            {
                main = launcher;
                view.Resources.MergedDictionaries.Add(main.window.Resources);  // the colors and the styles
                view.SetResourceReference(Control.BackgroundProperty, "Ground");
                view.SetResourceReference(Control.ForegroundProperty, "Ink");
                view.Icon = main.window.Icon;
                view.Title = Lang.T("Carte en direct");
                state.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                Action<UIElement, string> name = (element, said) => System.Windows.Automation.AutomationProperties.SetName(element, said);
                name(boards, Lang.T("Carte"));
                name(speeds, Lang.T("Vitesse"));
                name(entry, Lang.T("Texte à envoyer à la carte"));
                name(text, Lang.T("Ce que la carte écrit"));
                name(limit, Lang.T("Limite"));

                var root = new DockPanel { Margin = new Thickness(18, 14, 18, 16) };
                var top = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
                pause.Click += (s, e) => Pause();
                clear.Content = Lang.T("Effacer");
                clear.ToolTip = Lang.T("Efface les courbes et le texte de cette fenêtre. Un fichier Excel en cours n’est pas touché.");
                clear.Margin = new Thickness(8, 0, 0, 0);
                clear.Click += (s, e) => { Feed.Clear(); Empty(); Refresh(); };
                foreach (var button in new UIElement[] { clear, pause }) { DockPanel.SetDock(button, Dock.Right); top.Children.Add(button); }
                DockPanel.SetDock(boards, Dock.Left);
                DockPanel.SetDock(speeds, Dock.Left);
                top.Children.Add(boards);
                top.Children.Add(speeds);
                top.Children.Add(state);
                DockPanel.SetDock(top, Dock.Top);
                root.Children.Add(top);

                // Below the text, a line for the board.
                var foot = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
                send.Content = Lang.T("Envoyer##board");
                send.Click += (s, e) => Send();
                entry.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; Send(); } };
                DockPanel.SetDock(send, Dock.Right);
                foot.Children.Add(send);
                var label = new TextBlock { Text = Lang.T("Envoyer à la carte :"), VerticalAlignment = VerticalAlignment.Center, FontSize = 13, Margin = new Thickness(0, 0, 10, 0) };
                label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                foot.Children.Add(label);
                foot.Children.Add(entry);
                DockPanel.SetDock(foot, Dock.Bottom);
                root.Children.Add(foot);

                var grid = new Grid();
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(5, GridUnitType.Star), MinHeight = 170 });
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star), MinHeight = 90 });
                var upper = new StackPanel();
                var choices = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
                var labels = new[] { Lang.T("1 minute"), Lang.T("10 minutes"), Lang.T("1 heure"), Lang.T("Tout") };
                for (int i = 0; i < LiveSpans.Length; i++)
                {
                    double wanted = LiveSpans[i];
                    var choice = new RadioButton { Content = labels[i], Style = (Style)main.window.FindResource("Choice"), FontSize = 13, IsChecked = i == 0, GroupName = "LiveSpan" };
                    choice.Checked += (s, e) => { span = wanted; Refresh(); };
                    ranges.Children.Add(choice);
                }
                var acts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
                var warn = new Button { Content = Lang.T("Me prévenir…"), ToolTip = Lang.T("Une notification de Windows quand une valeur dépasse une limite"), Margin = new Thickness(0, 0, 8, 0) };
                warn.Click += (s, e) => { ask.Visibility = ask.IsVisible ? Visibility.Collapsed : Visibility.Visible; if (ask.IsVisible) limit.Focus(); };
                note.Content = Lang.T("Noter dans Excel…");
                note.ToolTip = Lang.T("Note les mesures dans un classeur, aussi longtemps que vous le voulez");
                note.Click += (s, e) => jot.Visibility = jot.IsVisible ? Visibility.Collapsed : Visibility.Visible;
                acts.Children.Add(warn);
                acts.Children.Add(note);
                DockPanel.SetDock(acts, Dock.Right);
                choices.Children.Add(acts);
                choices.Children.Add(ranges);
                upper.Children.Add(choices);
                side.Items.Add(new Choice(Lang.T("passe au-dessus de"), "above"));
                side.Items.Add(new Choice(Lang.T("passe en dessous de"), "below"));
                side.SelectedIndex = 0;
                name(which, Lang.T("Valeur à surveiller"));
                name(side, Lang.T("Quand me prévenir"));
                var begin = new Button { Content = Lang.T("Surveiller") };
                begin.Click += (s, e) => Begin();
                limit.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; Begin(); } };
                var when = new TextBlock { Text = Lang.T("Me prévenir quand"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
                foreach (var each in new UIElement[] { when, which, side, limit, begin }) ask.Children.Add(each);
                upper.Children.Add(ask);
                foreach (var each in new[] { 1, 10, 60, 600, 3600 }) every.Items.Add(new Choice(Watch.Lasting(each), each.ToString(CultureInfo.InvariantCulture)));
                every.SelectedIndex = 1;
                name(every, Lang.T("Temps entre deux lignes"));
                var file = new Button { Content = Lang.T("Choisir le fichier…") };
                file.Click += (s, e) => { main.NoteBy(view, Feed, int.Parse(Value(every), CultureInfo.InvariantCulture)); jot.Visibility = Visibility.Collapsed; Refresh(); };
                foreach (var each in new UIElement[] { new TextBlock { Text = Lang.T("Une ligne toutes les"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }, every, file }) jot.Children.Add(each);
                upper.Children.Add(jot);
                upper.Children.Add(watched);
                none = main.Hint("");
                none.Margin = new Thickness(0, 14, 0, 0);
                upper.Children.Add(none);
                upper.Children.Add(curves);
                grid.Children.Add(new ScrollViewer { Content = upper, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
                var split = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, Background = Brushes.Transparent, ResizeBehavior = GridResizeBehavior.PreviousAndNext, ResizeDirection = GridResizeDirection.Rows, Focusable = false };
                Grid.SetRow(split, 1);
                grid.Children.Add(split);
                var paper = new Border { Child = text, CornerRadius = new CornerRadius(8), Padding = new Thickness(4) };
                paper.SetResourceReference(Border.BackgroundProperty, "Code");
                text.Background = Brushes.Transparent;
                Grid.SetRow(paper, 2);
                grid.Children.Add(paper);
                root.Children.Add(grid);
                view.Content = root;

                speeds.Items.Add(new Choice(Lang.T("Vitesse automatique"), "0"));
                foreach (var each in new[] { 9600, 19200, 38400, 57600, 74880, 115200, 230400, 460800, 921600 }) speeds.Items.Add(new Choice(Lang.T("{0} bauds", each), each.ToString(CultureInfo.InvariantCulture)));
                speeds.SelectionChanged += (s, e) => { if (!filling && speeds.SelectedItem != null) Feed.Speed = int.Parse(Value(speeds), CultureInfo.InvariantCulture); };
                boards.SelectionChanged += (s, e) => { if (!filling && boards.SelectedItem != null) Follow(Value(boards)); };
                boards.DropDownOpened += (s, e) => Fill();
                timer.Tick += (s, e) => Refresh();
                view.SourceInitialized += (s, e) => main.DressBar(view);
                view.Closed += (s, e) => { timer.Stop(); view.Resources.MergedDictionaries.Clear(); main.live = null; main.DropFeeds(); };
            }

            public void Open(Board board)
            {
                Follow(board.Place);
                timer.Start();
                view.Show();
                if (view.WindowState == WindowState.Minimized) view.WindowState = WindowState.Normal;
                view.Activate();
            }

            public void Close() { view.Close(); }
            public void Dress() { main.DressBar(view); }

            void Fill()
            {
                filling = true;
                var plugged = Board.Plugged().Where(b => b.Likely && b.Port.Length > 0).ToList();
                boards.Items.Clear();
                foreach (var each in plugged) boards.Items.Add(new Choice(main.Called(each), each.Place));
                if (!plugged.Any(b => b.Place == Feed.Place)) boards.Items.Add(new Choice(main.Called(Feed.Now), Feed.Place));
                Select(boards, Feed.Place, Feed.Place);
                filling = false;
            }

            void Follow(string place)
            {
                if (Feed != null && Feed.Place == place) { Fill(); return; }
                var board = Board.Plugged().FirstOrDefault(b => b.Place == place);
                if (board == null) return;
                Feed = main.FeedOf(board);
                main.DropFeeds();
                filling = true;
                speeds.SelectedIndex = 0;
                speeds.Visibility = board.Wired ? Visibility.Visible : Visibility.Collapsed;  // a USB plug of its own has no speed
                filling = false;
                Fill();
                Empty();
                seen = 0;
                Refresh();
            }

            void Empty() { rows.Clear(); curves.Children.Clear(); text.Clear(); }

            void Pause()
            {
                Feed.Paused = !Feed.Paused;
                Refresh();
            }

            void Send()
            {
                if (entry.Text.Length == 0 || Feed.State != "on") return;
                Feed.Send(entry.Text + "\n");
                entry.Clear();
            }

            void Begin()
            {
                double wanted;
                var typed = limit.Text.Trim().Replace(',', '.').Replace("\u00A0", "").Replace("−", "-");
                if (which.SelectedItem == null || !double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out wanted)) { limit.Focus(); limit.SelectAll(); return; }
                main.WatchOf(Feed).Warn(Value(which), wanted, Value(side) == "above");
                main.WatchesChanged();
                ask.Visibility = Visibility.Collapsed;
                limit.Clear();
                Refresh();
            }

            string Words()
            {
                var now = Feed.State;
                if (now == "on") return Feed.Now.Wired && Feed.Speed > 0 ? Lang.T("En direct, à {0} bauds", Feed.Speed) : Lang.T("En direct");
                if (now == "speed") return Lang.T("Recherche de la vitesse…");
                if (now == "lent") return Lang.T("Perlia se sert de la carte pour autre chose…");
                if (now == "paused") return Lang.T("En pause : un autre programme peut se servir de la carte");
                if (now == "gone") return Lang.T("La carte est débranchée. La suite viendra quand vous la rebrancherez.");
                return now.Length == 0 ? "" : now + ".";
            }

            void Refresh()
            {
                if (Feed == null) return;
                Watch watch;
                main.watches.TryGetValue(Feed.Place, out watch);
                state.Text = Words();
                state.ToolTip = state.Text;
                pause.Content = Feed.Paused ? Lang.T("Reprendre") : Lang.T("Pause");
                pause.ToolTip = Lang.T("Libère aussi le port, pour qu’un autre programme comme Arduino IDE puisse s’en servir");
                pause.IsEnabled = watch == null || Feed.Paused;
                send.IsEnabled = Feed.State == "on";

                var lines = Feed.After(ref seen);
                if (lines.Count > 0)
                {
                    bool end = text.VerticalOffset + text.ViewportHeight >= text.ExtentHeight - 4;
                    text.AppendText(string.Concat(lines.Select(l => l.When.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + l.Text + "\n")));
                    if (text.Text.Length > 400000) text.Text = text.Text.Substring(text.Text.IndexOf('\n', text.Text.Length - 200000) + 1);
                    if (end) text.ScrollToEnd();
                }

                var now = DateTime.UtcNow;
                List<Series> values;
                lock (Feed) values = Feed.Values.ToList();
                none.Visibility = values.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
                none.Text = Feed.Total == 0 ? Lang.T("La carte n’a encore rien écrit. Son programme doit écrire sur le port série, avec Serial.println par exemple.")
                                            : Lang.T("Pas encore de valeur à dessiner. Perlia trace une courbe quand la carte écrit par exemple « temperature: 23.5 ».");
                foreach (var series in values)
                {
                    Row row;
                    if (!rows.TryGetValue(series.Name, out row)) row = AddRow(series.Name);
                    KeyValuePair<DateTime, double>[] points;
                    DateTime from;
                    double least, most;
                    string mean;
                    lock (Feed)
                    {
                        from = span > 0 ? now.AddSeconds(-span) : series.Points[0].Key;
                        // No long empty stretch before the first measures.
                        var begun = new[] { series.Points[0].Key, now.AddSeconds(-60) }.Min();
                        if (from < begun) from = begun;
                        // One point before, for the line to come from the edge.
                        int first = span > 0 ? Math.Max(0, series.Points.FindIndex(p => p.Key >= from) - 1) : 0;
                        points = series.Points.Skip(series.Points[series.Points.Count - 1].Key < from ? series.Points.Count : first).ToArray();
                        least = series.Least;
                        most = series.Most;
                        mean = Curve.Mean(series);
                        row.Value.Text = (Curve.Full(series.Last) + " " + series.Unit).Trim();
                    }
                    row.Range.Text = Lang.T("De {0} à {1}, moyenne {2}", Curve.Full(least), Curve.Full(most), mean);
                    row.Curve.Show(points, from, now, series.Unit, watch == null ? new double[0] : watch.Limits(series.Name));
                }
                var names = values.Select(v => v.Name).ToList();
                if (!names.SequenceEqual(which.Items.Cast<Choice>().Select(c => c.Value)))
                {
                    var before = which.SelectedItem == null ? null : Value(which);
                    which.Items.Clear();
                    foreach (var each in names) which.Items.Add(new Choice(each, each));
                    which.SelectedIndex = names.Count == 0 ? -1 : Math.Max(0, names.IndexOf(before));
                }
                ShowWatch(watch);
            }

            Row AddRow(string name)
            {
                var row = rows[name] = new Row { Value = new TextBlock { FontSize = 22, FontWeight = FontWeights.SemiBold }, Range = main.Hint(""), Curve = new Curve { Margin = new Thickness(0, 8, 0, 0) } };
                var head = new DockPanel();
                var said = new StackPanel();
                said.Children.Add(new TextBlock { Text = name, Style = (Style)main.window.FindResource("Name") });
                said.Children.Add(row.Range);
                DockPanel.SetDock(row.Value, Dock.Right);
                head.Children.Add(row.Value);
                head.Children.Add(said);
                var content = new StackPanel();
                content.Children.Add(head);
                content.Children.Add(row.Curve);
                System.Windows.Automation.AutomationProperties.SetName(row.Curve, Lang.T("Courbe de {0}", name));
                row.Card = new Border { Child = content, CornerRadius = new CornerRadius(10), Padding = new Thickness(18, 12, 14, 8), Margin = new Thickness(0, 10, 0, 0) };
                row.Card.SetResourceReference(Border.BackgroundProperty, "Panel");
                curves.Children.Add(row.Card);
                return row;
            }

            void ShowWatch(Watch watch)
            {
                note.IsEnabled = watch == null || watch.Notes == null;
                words.Text = watch == null ? "" : watch.Tell(false);
                if (watch == followed) return;
                followed = watch;
                watched.Children.Clear();
                if (watch == null) return;
                var line = new DockPanel();
                var end = new Button { Content = Lang.T("Arrêter"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 0, 0, 0) };
                System.Windows.Automation.AutomationProperties.SetName(end, Lang.T("Arrêter la surveillance"));
                end.Click += (s, e) => { main.EndWatch(watch); Refresh(); };
                DockPanel.SetDock(end, Dock.Right);
                line.Children.Add(end);
                if (words.Parent != null) ((Panel)words.Parent).Children.Remove(words);
                line.Children.Add(words);
                var card = new Border { Child = line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 11, 12, 12), Margin = new Thickness(0, 10, 0, 0) };
                card.SetResourceReference(Border.BorderBrushProperty, "Accent");
                watched.Children.Add(card);
            }
        }
    }
}
