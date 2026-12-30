// The panel on the right of a discussion, called « Coulisses »: what fills its memory, where the time of an answer went,
// the tools of the model, what was sent outside, and the graphics card. Folded, it is a narrow strip with the main figures.
// The tokens of an answer come from the engine. What a discussion will take is an estimate, set right by its last answer.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Perlia
{
    enum Phase { Starting, Reading, Thinking, Writing, Using, None }

    // The tokens and the seconds of an answer, which may take several requests to the engine. Saved with it.
    sealed class Figures
    {
        const int Points = 80;

        public int Read, Reused, Written, Thought;  // tokens; those the engine still had are not in Read
        public readonly List<double> Curve = new List<double>();  // tokens a second
        public double Step = 0.5;  // seconds between two points of the curve
        public string Tool;        // the one at work: a key of Chat.Uses

        readonly double[] seconds = new double[(int)Phase.None];
        readonly Stopwatch clock = new Stopwatch();
        Phase phase = Phase.None;
        int requests, pieces, firstPoint;    // pieces and points of the current request
        double sampledTime, sampledTokens;

        public double Spent(Phase p) { return seconds[(int)p] + (p == phase ? clock.Elapsed.TotalSeconds : 0); }
        public double Total { get { return Enumerable.Range(0, seconds.Length).Sum(i => Spent((Phase)i)); } }
        double Making { get { return Spent(Phase.Thinking) + Spent(Phase.Writing); } }
        public int Tokens { get { return Written + pieces; } }
        public double Speed { get { return Making < 0.05 ? 0 : Tokens / Making; } }
        public bool Known { get { return Tokens > 0; } }

        public void Enter(Phase next)
        {
            if (next != Phase.Using) Tool = null;
            if (next == phase) return;
            if (phase != Phase.None) seconds[(int)phase] += clock.Elapsed.TotalSeconds;
            phase = next;
            clock.Restart();
        }

        // Each piece of text that the engine sends is about one token.
        public void Piece(bool thought)
        {
            Enter(thought ? Phase.Thinking : Phase.Writing);
            pieces++;
        }

        // The count of the engine, at the end of a request.
        public void Count(int prompt, int cached, int written, int thought)
        {
            Read += Math.Max(0, prompt - cached);
            if (requests++ == 0) Reused = cached;
            if (pieces > 0) for (int i = firstPoint; i < Curve.Count; i++) Curve[i] *= (double)written / pieces;
            Written += written;
            Thought += thought;
            pieces = 0;
            firstPoint = Curve.Count;
            sampledTokens = Written;
            sampledTime = Making;
        }

        // To call often. Adds a point to the curve once enough was written.
        public void Sample()
        {
            double time = Making - sampledTime;
            if (time < Step || Tokens <= sampledTokens) return;
            Curve.Add((Tokens - sampledTokens) / time);
            sampledTime = Making;
            sampledTokens = Tokens;
            if (Curve.Count < Points) return;
            for (int i = 0; i < Points / 2; i++) Curve[i] = (Curve[2 * i] + Curve[2 * i + 1]) / 2;
            Curve.RemoveRange(Points / 2, Points / 2);
            firstPoint = Math.Min(firstPoint / 2, Curve.Count);
            Step *= 2;
        }

        // An answer that was stopped has no count from the engine.
        public void Stop()
        {
            Enter(Phase.None);
            Written += pieces;
            pieces = 0;
            Tool = null;
        }

        public Dictionary<string, object> Save()
        {
            return new Dictionary<string, object>
            {
                { "read", Read }, { "reused", Reused }, { "written", Written }, { "thought", Thought }, { "step", Step },
                { "seconds", seconds.Select(s => Math.Round(s, 2)).ToList() }, { "curve", Curve.Select(p => Math.Round(p, 1)).ToList() }
            };
        }

        // Null if the file holds something else.
        public static Figures Load(object saved)
        {
            var times = Launcher.Get(saved, "seconds") as IList;
            var curve = Launcher.Get(saved, "curve") as IList;
            if (times == null || curve == null || times.Count != (int)Phase.None) return null;
            try
            {
                Func<string, int> number = key => Math.Max(0, Convert.ToInt32(Launcher.Get(saved, key)));
                var figures = new Figures { Read = number("read"), Reused = number("reused"), Written = number("written"), Thought = number("thought"), Step = Convert.ToDouble(Launcher.Get(saved, "step")) };
                for (int i = 0; i < times.Count; i++) figures.seconds[i] = Math.Max(0, Convert.ToDouble(times[i]));
                figures.Curve.AddRange(curve.Cast<object>().Take(Points).Select(p => Math.Max(0, Convert.ToDouble(p))));
                return figures;
            }
            catch (Exception e)
            {
                if (e is FormatException || e is InvalidCastException || e is OverflowException) return null;
                throw;
            }
        }
    }

    // The memory and the work of the graphics cards, as Windows measures them. Any thread, one at a time.
    sealed class CardGauge
    {
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQueryW(string source, IntPtr user, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref int size, out int count, IntPtr items);

        [StructLayout(LayoutKind.Sequential)]
        struct Item { public IntPtr Name; public uint Status; public double Value; }

        const uint AsDouble = 0x200, MoreData = 0x800007D2;

        IntPtr query, memory, work;
        bool failed;
        string card;  // the one that holds the model

        // Bytes used on the card and share of its time, or -1 if Windows does not say. "loaded": the model is on the card, which tells which one it is.
        public void Read(bool loaded, out double used, out double busy)
        {
            used = busy = -1;
            if (failed) return;
            if (query == IntPtr.Zero &&
                (failed = PdhOpenQueryW(null, IntPtr.Zero, out query) != 0 ||
                          PdhAddEnglishCounterW(query, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out memory) != 0 ||
                          PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out work) != 0)) return;
            if (PdhCollectQueryData(query) != 0) return;
            var sizes = Values(memory);
            if (sizes.Count == 0) return;
            if (loaded || card == null || !sizes.Any(s => s.Key == card)) card = sizes.OrderByDescending(s => s.Value).First().Key;
            used = sizes.First(s => s.Key == card).Value;
            // Each program has its own line for each part of the card. The busiest part says how busy the card is.
            var parts = Values(work).Where(w => w.Key.Contains(card + "_eng_")).GroupBy(w => w.Key.Substring(w.Key.IndexOf("_eng_", StringComparison.Ordinal))).ToList();
            if (parts.Count > 0) busy = Math.Min(100, parts.Max(p => p.Sum(w => w.Value)));
        }

        static List<KeyValuePair<string, double>> Values(IntPtr counter)
        {
            var values = new List<KeyValuePair<string, double>>();
            int size = 0, count;
            if (PdhGetFormattedCounterArrayW(counter, AsDouble, ref size, out count, IntPtr.Zero) != MoreData) return values;
            var items = Marshal.AllocHGlobal(size);
            try
            {
                if (PdhGetFormattedCounterArrayW(counter, AsDouble, ref size, out count, items) != 0) return values;
                for (int i = 0; i < count; i++)
                {
                    var item = (Item)Marshal.PtrToStructure(items + i * Marshal.SizeOf(typeof(Item)), typeof(Item));
                    if (item.Status <= 1) values.Add(new KeyValuePair<string, double>(Marshal.PtrToStringUni(item.Name), item.Value));  // valid or new data
                }
            }
            finally { Marshal.FreeHGlobal(items); }
            return values;
        }

        // Bytes on the card of this name, 0 if Windows does not say.
        public static long Size(string name)
        {
            const string Cards = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
            long size = 0;
            try
            {
                using (var all = Registry.LocalMachine.OpenSubKey(Cards))
                    foreach (var each in all == null ? new string[0] : all.GetSubKeyNames().Where(k => Regex.IsMatch(k, @"^\d{4}$")))
                        using (var key = all.OpenSubKey(each))
                        {
                            var found = key == null ? null : key.GetValue("DriverDesc") as string;
                            if (found != null && Regex.Replace(found, @"\s+", " ") == name && key.GetValue("HardwareInformation.qwMemorySize") is long)
                                size = Math.Max(size, (long)key.GetValue("HardwareInformation.qwMemorySize"));
                        }
            }
            catch (System.Security.SecurityException) { }
            catch (UnauthorizedAccessException) { }
            catch (System.IO.IOException) { }
            return size;
        }
    }

    // A thin bar whose parts, in the colors of the theme, share a whole.
    sealed class Strip : FrameworkElement
    {
        const double Gap = 2, Least = 3;  // a small part must stay visible
        double whole;
        KeyValuePair<string, double>[] parts = new KeyValuePair<string, double>[0];

        public Strip() { Height = 8; }

        // Color and amount of each part, from the left.
        public void Show(double all, params KeyValuePair<string, double>[] shown)
        {
            whole = all;
            parts = shown.Where(p => p.Value > 0).ToArray();
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext drawing)
        {
            var area = new Rect(0, 0, ActualWidth, ActualHeight);
            if (area.Width < 1) return;
            drawing.PushClip(new RectangleGeometry(area, area.Height / 2, area.Height / 2));
            drawing.DrawRectangle((Brush)TryFindResource("Raised"), null, area);
            // The gaps are the background showing through.
            var ground = (Brush)TryFindResource("Panel");
            double least = parts.Count(p => p.Value / whole * area.Width < Least) * Least, x = 0;
            double scale = parts.Length == 0 ? 0 : Math.Min(1, (area.Width - least) / Math.Max(1, parts.Sum(p => p.Value) / whole * area.Width));
            foreach (var part in parts)
            {
                double width = Math.Max(Least, part.Value / whole * area.Width * scale);
                drawing.DrawRectangle((Brush)TryFindResource(part.Key), null, new Rect(x, 0, width, area.Height));
                x += width;
                if (x < area.Width - 1) drawing.DrawRectangle(ground, null, new Rect(x, 0, Gap, area.Height));
                x += Gap;
            }
            drawing.Pop();
        }
    }

    // How fast an answer was written, from its first word to the last.
    sealed class SpeedCurve : FrameworkElement
    {
        const double Dot = 4;
        List<double> points = new List<double>();
        int pointed = -1;

        public event Action<int> Pointed = delegate { };  // the point under the mouse, or -1

        public SpeedCurve() { Height = 52; }

        public void Show(IEnumerable<double> shown)
        {
            points = shown.ToList();
            if (pointed >= points.Count) pointed = -1;
            InvalidateVisual();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            double step = (ActualWidth - 2 * Dot - 2) / Math.Max(1, points.Count - 1);
            Point(Math.Max(0, Math.Min(points.Count - 1, (int)Math.Round((e.GetPosition(this).X - Dot) / step))));
        }

        protected override void OnMouseLeave(MouseEventArgs e) { Point(-1); }

        void Point(int index)
        {
            if (pointed == index) return;
            pointed = index;
            InvalidateVisual();
            Pointed(index);
        }

        protected override void OnRender(DrawingContext drawing)
        {
            double width = ActualWidth, height = ActualHeight;
            drawing.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));  // for the mouse
            if (points.Count < 2) return;
            double top = Math.Max(1, points.Max()), step = (width - 2 * Dot - 2) / (points.Count - 1), floor = height - 1;
            Func<int, Point> at = i => new Point(Dot + i * step, floor - points[i] / top * (floor - Dot - 2));
            Brush color = (Brush)TryFindResource("Chart3"), line = (Brush)TryFindResource("Line");
            var shape = new StreamGeometry();
            using (var draw = shape.Open())
            {
                draw.BeginFigure(new Point(at(0).X, floor), true, true);
                for (int i = 0; i < points.Count; i++) draw.LineTo(at(i), false, false);
                draw.LineTo(new Point(at(points.Count - 1).X, floor), false, false);
            }
            drawing.PushOpacity(0.1);
            drawing.DrawGeometry(color, null, shape);
            drawing.Pop();
            drawing.DrawLine(new Pen(line, 1), new Point(0, floor), new Point(width, floor));
            var path = new StreamGeometry();
            using (var draw = path.Open())
            {
                draw.BeginFigure(at(0), false, false);
                for (int i = 1; i < points.Count; i++) draw.LineTo(at(i), true, true);
            }
            drawing.DrawGeometry(null, new Pen(color, 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, path);
            int marked = pointed >= 0 ? pointed : points.Count - 1;
            if (pointed >= 0) drawing.DrawLine(new Pen(line, 1), new Point(at(marked).X, 0), new Point(at(marked).X, floor));
            drawing.DrawEllipse(color, new Pen((Brush)TryFindResource("Panel"), 2), at(marked), Dot + 1, Dot + 1);
        }
    }

    sealed partial class Launcher
    {
        // A line below a bar: a color, what it stands for, how much.
        sealed class Legend
        {
            public readonly Grid Line = new Grid { Margin = new Thickness(0, 0, 0, 5) };
            readonly TextBlock name = new TextBlock { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis }, amount = new TextBlock { FontSize = 13, Margin = new Thickness(12, 0, 0, 0) };

            public Legend(string color)
            {
                Line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
                Line.ColumnDefinitions.Add(new ColumnDefinition());
                Line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var swatch = new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 1, 0, 0) };
                swatch.SetResourceReference(Border.BackgroundProperty, color);
                name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                amount.SetValue(System.Windows.Documents.Typography.NumeralAlignmentProperty, FontNumeralAlignment.Tabular);
                Grid.SetColumn(name, 1);
                Grid.SetColumn(amount, 2);
                Line.Children.Add(swatch);
                Line.Children.Add(name);
                Line.Children.Add(amount);
            }

            public void Show(string text, string value, bool shown)
            {
                name.Text = text;
                amount.Text = value;
                Line.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        // A tool in the list. It stays the same object, so that its switch keeps the focus of the keyboard.
        sealed class ToolRow
        {
            public readonly Grid Line = new Grid { Margin = new Thickness(0, 0, 0, 11) };
            public readonly TextBlock Icon = new TextBlock { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14, Margin = new Thickness(0, 3, 0, 0) };
            public readonly TextBlock Name = new TextBlock { FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis }, Detail = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
            public ToggleButton Switch;
        }

        static readonly string[] Sections = { "Memory", "Answer", "Tools", "Privacy", "Engine" };
        static readonly ConditionalWeakTable<string, object> counted = new ConditionalWeakTable<string, object>();
        static readonly ConditionalWeakTable<List<McpTool>, object> weighed = new ConditionalWeakTable<List<McpTool>, object>();

        Button rail;
        Border backstage, railFill;
        TextBlock railShare, railSpeed, railTools, railOut;
        TextBlock memoryShare, memoryCount, memoryNote, answerTitle, answerSpeed, answerUnit, answerNote, answerTotal, curveNote, privacyIcon, privacyNote, cardNote;
        StackPanel answerFigures, answerTokens, privacyList, toolsList;
        Legend[] memoryLegend, answerLegend;
        readonly Strip memoryBar = new Strip(), answerBar = new Strip(), cardBar = new Strip(), busyBar = new Strip(), ramBar = new Strip();
        readonly SpeedCurve curve = new SpeedCurve();
        readonly Dictionary<string, ToolRow> toolRows = new Dictionary<string, ToolRow>();
        readonly CardGauge card = new CardGauge();
        readonly System.Windows.Threading.DispatcherTimer backstageTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        bool backstageOpen, backstagePeek, backstageLate, fillingTools, readingCard;
        Figures meter;       // of the answer being written, or null
        long cardSize = -1;  // bytes, 0 if unknown, -1 if not looked for
        string lastSpeculation = "";
        readonly HashSet<string> asked = new HashSet<string>();  // requests of this window that the log of the engine has not told yet
        int ticks, pointedAt = -1;  // of the timer, and the point of the curve under the mouse

        void BuildBackstage()
        {
            rail = Find<Button>("BackstageRail");
            railFill = Find<Border>("RailFill");
            railShare = Find<TextBlock>("RailShare");
            railSpeed = Find<TextBlock>("RailSpeed");
            railTools = Find<TextBlock>("RailTools");
            railOut = Find<TextBlock>("RailOut");
            backstage = Find<Border>("Backstage");
            memoryShare = Find<TextBlock>("MemoryShare");
            memoryCount = Find<TextBlock>("MemoryCount");
            memoryNote = Find<TextBlock>("MemoryNote");
            BuildCompact();
            answerTitle = Find<TextBlock>("AnswerTitle");
            answerFigures = Find<StackPanel>("AnswerFigures");
            answerSpeed = Find<TextBlock>("AnswerSpeed");
            answerUnit = Find<TextBlock>("AnswerUnit");
            answerNote = Find<TextBlock>("AnswerNote");
            answerTokens = Find<StackPanel>("AnswerTokens");
            answerTotal = Find<TextBlock>("AnswerTotal");
            curveNote = Find<TextBlock>("CurveNote");
            toolsList = Find<StackPanel>("ToolsList");
            privacyIcon = Find<TextBlock>("PrivacyIcon");
            privacyNote = Find<TextBlock>("PrivacyNote");
            privacyList = Find<StackPanel>("PrivacyList");
            cardNote = Find<TextBlock>("CardNote");
            Find<Border>("MemoryBar").Child = memoryBar;
            Find<Border>("AnswerBar").Child = answerBar;
            Find<Border>("AnswerCurve").Child = curve;
            Find<Border>("CardBar").Child = cardBar;
            Find<Border>("BusyBar").Child = busyBar;
            Find<Border>("RamBar").Child = ramBar;
            memoryLegend = new[] { "Chart4", "Chart1", "Chart3", "Muted", "Line" }.Select(c => new Legend(c)).ToArray();
            foreach (var each in memoryLegend) Find<StackPanel>("MemoryLegend").Children.Add(each.Line);
            answerLegend = new[] { "Off", "Chart1", "Chart2", "Chart3", "Chart4" }.Select(c => new Legend(c)).ToArray();
            foreach (var each in answerLegend) Find<StackPanel>("AnswerLegend").Children.Add(each.Line);

            Action turn = () =>
            {
                if (Wide) backstageOpen = !backstageOpen; else backstagePeek = !backstagePeek;
                bool atEnd = AtEnd(), opened = Opened;
                ShowBackstage();
                window.UpdateLayout();
                if (atEnd) chatScroll.ScrollToEnd();
                if (opened) Find<Button>("BackstageCloseButton").Focus(); else rail.Focus();
            };
            rail.Click += (s, e) => turn();
            Find<Button>("BackstageCloseButton").Click += (s, e) => turn();
            Find<Button>("ManageToolsButton").Click += (s, e) => Find<RadioButton>("ExtensionsNav").IsChecked = true;
            window.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.I || Keyboard.Modifiers != ModifierKeys.Control || !chatScroll.IsVisible && !welcome.IsVisible) return;
                e.Handled = true;
                turn();
            };
            window.SizeChanged += (s, e) => { if (Wide) backstagePeek = false; ShowBackstage(); };
            curve.Pointed += i => { pointedAt = i; ShowCurveNote(); };
            backstageTimer.Tick += (s, e) =>
            {
                if (meter != null)
                {
                    meter.Sample();
                    ShowBackstage();
                }
                if (Opened && window.WindowState != WindowState.Minimized && ticks++ % 3 == 0) ReadCard();
            };
            backstageTimer.Start();
        }

        // Below this width the panel covers the discussion instead of pushing it.
        bool Wide { get { return window.ActualWidth >= 1080 || window.ActualWidth == 0; } }
        bool Opened { get { return backstage.Visibility == Visibility.Visible; } }

        string FoldedSections
        {
            get { return string.Join(",", Sections.Where(s => Find<ToggleButton>(s + "Fold").IsChecked != true)); }
            set { foreach (var s in Sections) Find<ToggleButton>(s + "Fold").IsChecked = !value.Split(',').Contains(s); }
        }

        // Once, however many things changed.
        void ShowBackstageSoon()
        {
            if (backstageLate) return;
            backstageLate = true;
            window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(ShowBackstage));
        }

        void ShowBackstage()
        {
            backstageLate = false;
            if (current == null) return;
            bool here = Find<FrameworkElement>("ChatPage").Visibility == Visibility.Visible && modelPanel.Visibility != Visibility.Visible;
            bool open = here && (Wide ? backstageOpen : backstagePeek);
            rail.Visibility = here && !(open && Wide) ? Visibility.Visible : Visibility.Collapsed;
            rail.IsEnabled = !open && underTerms == null;  // covered
            backstage.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            Grid.SetColumn(backstage, Wide ? 2 : 1);
            Grid.SetColumnSpan(backstage, Wide ? 1 : 2);
            if (!here) return;
            ShowMemory();
            ShowAnswer(open);
            ShowPrivacy();
            var active = new List<string>();
            if (webButton.IsChecked == true) active.Add("\uE774");
            if (current.Folder != null) active.Add("\uE8B7");
            if (Extended) active.Add("\uEA86");
            railTools.Text = string.Join("\n", active);
            railTools.Visibility = active.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!open) return;
            ShowTools();
            ShowCard();
        }

        static string Number(double n) { return n.ToString("N0", Lang.Culture); }

        static string Duration(double seconds)
        {
            return seconds < 9.95 ? Lang.T("{0} s", seconds.ToString("0.0", Lang.Culture)) : seconds < 59.5 ? Lang.T("{0} s", Math.Round(seconds))
                 : Lang.T("{0} min {1}", (int)Math.Round(seconds) / 60, ((int)Math.Round(seconds) % 60).ToString("00"));
        }

        // ---- Memory ----

        // Tokens of the answer at most. A call to a tool can hold a whole file to write.
        int Longest(bool busy)
        {
            int length = int.Parse(Value(lengthBox));
            return busy ? Math.Max(length, Math.Min(8000, int.Parse(Value(contextBox)) / 4)) : length;
        }

        // An estimate. The same texts come back each time: they are counted once.
        static int Estimate(string text)
        {
            int end;
            if (text.Length < 200) return Documents.Tokens(text, int.MaxValue, out end);
            object count;
            if (!counted.TryGetValue(text, out count)) counted.Add(text, count = Documents.Tokens(text, int.MaxValue, out end));
            return (int)count;
        }

        int WeightOf(McpServer server)
        {
            object weight;
            if (!weighed.TryGetValue(server.Tools, out weight)) weighed.Add(server.Tools, weight = server.Given.Count == 0 ? 0 : Weight(server));
            return (int)weight;
        }

        // What the next question sends to the engine, by estimate: rules and tools, documents, messages, and what is being prepared.
        double[] Filling(Chat chat)
        {
            bool web = webButton.IsChecked == true;
            int end;
            double rules = Documents.Tokens(Rules(web, chat.Folder, new Extras()), int.MaxValue, out end) + (Asking ? Estimate(AskTool) * 3 / 4 : 0) + (Remembers ? Estimate(RememberTool) * 3 / 4 : 0) + (web ? Estimate(WebTools) * 3 / 4 : 0) + (chat.Folder != null ? Estimate(FolderTools) * 3 / 4 : 0) + (Paints || Retouches ? Estimate(PictureTools) * 3 / 4 : 0) + (Computes ? Estimate(PythonTool) * 3 / 4 : 0) + (Runs ? Estimate(CommandTool) * 3 / 4 : 0) + (Browses ? Estimate(BrowserTools) * 3 / 4 : 0) + (UsesAndroid ? Estimate(AndroidTools) * 3 / 4 : 0);
            rules += Linked.Except(Crowded()).Sum(s => WeightOf(s));
            var used = skills.Where(s => !skillsOff.Contains(s.Name)).ToList();
            if (used.Count > 0) rules += 260 + used.Sum(s => Estimate(s.Name) + Math.Min(Estimate(s.Description), 200));
            double draft = 0;
            var seen = Seen(chat);
            if (chat == current)
            {
                draft = Documents.Tokens(inputBox.Text, int.MaxValue, out end);
                if (chat.Files.Count > 0) draft += Shares(chat).Sum(s => Math.Max(0, s.Value) + (s.Key.Scan.Image == null ? 0 : s.Key.Scan.Image.Tokens) + s.Key.Scan.Photos.Take(s.Key.Shown).Sum(p => p.Tokens + 20) + 40);
            }
            var reminder = Reminder(chat, chat.Messages.Count);
            if (reminder != null && chat != answeringChat) draft += Estimate(reminder) + 100;
            return new[] { rules, seen[0], seen[1], draft };
        }

        void ShowMemory()
        {
            double whole = int.Parse(Value(contextBox)), kept = Longest(current.Folder != null || Linked.Any());
            var parts = Filling(current).Select(p => p * current.Scale).ToArray();
            if (meter != null && answeringChat == current && compacting == null) parts[2] += meter.Tokens;
            double used = parts.Sum(), free = whole - kept - used;
            int share = (int)Math.Round(Math.Min(100, 100 * used / whole));
            bool low = free < whole * 0.15;
            var percent = Lang.T("{0} %", share);
            railShare.Text = memoryShare.Text = percent;
            var color = low ? "Warn" : "Accent";
            railFill.SetResourceReference(Border.BackgroundProperty, color);
            railFill.Height = Math.Max(4, ((FrameworkElement)railFill.Parent).Height * Math.Min(1, used / (whole - kept)));
            var state = Lang.T("Mémoire de la discussion : {0}", percent);
            System.Windows.Automation.AutomationProperties.SetHelpText(rail, state);
            rail.ToolTip = Lang.T("Voir les coulisses (Ctrl+I)") + "\n" + state;
            bool useful = ShowCompact(low);
            if (!Opened) return;

            memoryCount.Text = Lang.T("environ {0} tokens\nsur {1}", Number(Math.Round(used / 10) * 10), Number(whole));
            string[] names = { Extended ? Lang.T("Consignes et extensions") : Lang.T("Consignes"), Lang.T("Documents et images"), Lang.T("Messages"), Lang.T("À envoyer"), Lang.T("Gardé pour la réponse") };
            string[] colors = { "Chart4", "Chart1", "Chart3", "Muted", "Line" };
            var amounts = parts.Concat(new[] { Math.Min(kept, Math.Max(0, whole - used)) }).ToArray();
            for (int i = 0; i < names.Length; i++) memoryLegend[i].Show(names[i], Number(amounts[i]), amounts[i] >= 0.5);
            memoryBar.Show(whole, colors.Select((c, i) => new KeyValuePair<string, double>(c, amounts[i])).ToArray());
            memoryBar.ToolTip = string.Join("\n", names.Select((n, i) => Lang.T("{0} : {1}", n, Lang.T("{0} %", (100 * amounts[i] / whole).ToString("0.#", Lang.Culture)))).Where((n, i) => amounts[i] >= 0.5));
            // A page of a book is about 500 tokens.
            double pages = free / 500;
            memoryNote.Text = free <= 0 && useful ? Lang.T("Pleine. Compactez la discussion, commencez-en une nouvelle, ou augmentez cette mémoire dans Réglages.")
                            : free <= 0 ? Lang.T("Pleine. Commencez une nouvelle discussion, ou augmentez cette mémoire dans Réglages.")
                            : low && useful ? Lang.T("Presque pleine : encore environ {0} pages. Compactez la discussion pour faire de la place.", Math.Max(1, Math.Round(pages)))
                            : low ? Lang.T("Presque pleine : encore environ {0} pages. Changez bientôt de discussion.", Math.Max(1, Math.Round(pages)))
                            : Lang.T("Encore la place d’environ {0} pages de texte.", Number(pages < 20 ? Math.Round(pages) : Math.Round(pages / 10) * 10));
            memoryNote.SetResourceReference(TextBlock.ForegroundProperty, low ? "Warn" : "Muted");
        }

        // ---- Last answer ----

        // Those of the answer being written, or of the last one.
        Figures Shown
        {
            get
            {
                if (meter != null && answeringChat == current) return meter;
                var last = current.Messages.LastOrDefault(m => (string)m["role"] == "assistant");
                return last == null ? null : Figures.Load(Get(last, "figures"));
            }
        }

        void ShowAnswer(bool open)
        {
            var shown = Shown;
            bool live = shown != null && shown == meter, known = shown != null && shown.Known && shown.Speed > 0;
            railSpeed.Text = known ? Lang.T("{0}\nt/s", Math.Round(shown.Speed)) : "";
            railSpeed.ToolTip = known ? Lang.T("{0} tokens par seconde", Math.Round(shown.Speed)) : null;
            railSpeed.Visibility = known ? Visibility.Visible : Visibility.Collapsed;
            if (!open) return;
            answerTitle.Text = live ? compacting != null ? Lang.T("Résumé en cours") : Lang.T("Réponse en cours") : Lang.T("Dernière réponse");
            answerFigures.Visibility = shown != null ? Visibility.Visible : Visibility.Collapsed;
            answerNote.Visibility = shown == null ? Visibility.Visible : Visibility.Collapsed;
            answerNote.Text = current.Messages.Count == 0 ? Lang.T("Sa vitesse et sa durée s’afficheront ici.") : Lang.T("Cette réponse date d’avant les mesures. La prochaine sera mesurée.");
            if (shown == null) return;

            ((FrameworkElement)answerSpeed.Parent).Visibility = known || live ? Visibility.Visible : Visibility.Collapsed;
            answerSpeed.Text = known ? Number(Math.Round(shown.Speed)) : "…";
            answerUnit.Text = known ? Lang.T("tokens par seconde\n{0} en tout", Duration(shown.Total)) : Lang.T("tokens par seconde");
            curve.Show(shown.Curve);
            curve.Visibility = shown.Curve.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            ShowCurveNote();
            string[] names = { Lang.T("Démarrage"), Lang.T("Lecture"), Lang.T("Réflexion"), Lang.T("Rédaction"), Lang.T("Outils et accords") }, colors = { "Off", "Chart1", "Chart2", "Chart3", "Chart4" };
            var times = names.Select((n, i) => shown.Spent((Phase)i)).ToArray();
            for (int i = 0; i < names.Length; i++) answerLegend[i].Show(names[i], Duration(times[i]), times[i] >= 0.05);
            answerBar.Show(Math.Max(0.1, times.Where(t => t >= 0.05).Sum()), colors.Select((c, i) => new KeyValuePair<string, double>(c, times[i] >= 0.05 ? times[i] : 0)).ToArray());
            answerTokens.Children.Clear();
            if (shown.Read + shown.Reused > 0) AddFigure(answerTokens, Lang.T("Tokens lus"), Number(shown.Read));
            if (shown.Reused > 0) AddFigure(answerTokens, Lang.T("Déjà lus, repris tels quels"), Number(shown.Reused));
            if (shown.Known) AddFigure(answerTokens, Lang.T("Tokens écrits"), Number(shown.Tokens));
            if (shown.Thought > 0) AddFigure(answerTokens, Lang.T("dont réflexion"), Number(shown.Thought));

            var all = current.Messages.Select(m => Figures.Load(Get(m, "figures"))).Where(f => f != null).ToList();
            answerTotal.Text = all.Count < 2 ? "" : Lang.T("Dans cette discussion : {0} réponses mesurées, {1} tokens écrits en {2}.", all.Count, Number(all.Sum(f => (double)f.Tokens)), Duration(all.Sum(f => f.Total)));
            answerTotal.Visibility = answerTotal.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void ShowCurveNote()
        {
            var shown = Shown;
            curveNote.Visibility = curve.Visibility;
            if (shown == null || shown.Curve.Count < 2) return;
            curveNote.Text = pointedAt >= 0 && pointedAt < shown.Curve.Count
                ? Lang.T("Après {0} : {1} par seconde", Duration((pointedAt + 1) * shown.Step), Math.Round(shown.Curve[pointedAt]))
                : Lang.T("Au plus vite : {0} par seconde", Math.Round(shown.Curve.Max()));
        }

        void AddFigure(Panel list, string name, string value)
        {
            var line = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var amount = new TextBlock { Text = value, FontSize = 13, Margin = new Thickness(12, 0, 0, 0) };
            amount.SetValue(System.Windows.Documents.Typography.NumeralAlignmentProperty, FontNumeralAlignment.Tabular);
            DockPanel.SetDock(amount, Dock.Right);
            line.Children.Add(amount);
            var label = new TextBlock { Text = name, FontSize = 13, TextWrapping = TextWrapping.Wrap };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            line.Children.Add(label);
            list.Children.Add(line);
        }

        // ---- Tools ----

        // How often a tool was used in a discussion. The keys: "search", "page", "picture", "python", "skill:" and a name, "online:" or "local:" and the name of a connection.
        static int Uses(Chat chat, string key)
        {
            int count;
            return chat.Uses.TryGetValue(key, out count) ? count : 0;
        }

        // To call when the tool starts: what is sent is sent, even if the answer is stopped.
        void Record(Chat chat, string key)
        {
            chat.Uses[key] = Uses(chat, key) + 1;
            if (meter != null) meter.Tool = key;
            ShowBackstageSoon();
        }

        // From the file of a discussion. One saved by an older version only tells its searches.
        static void ReadUses(Chat chat, object data)
        {
            var uses = Get(data, "uses") as IDictionary<string, object>;
            chat.Unsure = uses == null || Equals(Get(data, "unsure"), true);
            if (uses != null) foreach (var use in uses.Where(u => u.Value is int)) chat.Uses[use.Key] = (int)use.Value;
            else
                foreach (var step in chat.Messages.SelectMany(m => Get(m, "web") as IList == null ? new object[0] : ((IList)Get(m, "web")).Cast<object>()))
                {
                    var key = (string)Get(step, "tool") == "web_search" ? "search" : "page";
                    chat.Uses[key] = Uses(chat, key) + 1;
                }
            try { chat.Scale = Math.Max(0.4, Math.Min(2, Convert.ToDouble(Get(data, "scale") ?? 1))); }
            catch (FormatException) { }
            catch (InvalidCastException) { }
        }

        static string KeyOf(McpServer server)
        {
            return (server.Target.Url == null || new Uri(server.Target.Url).IsLoopback ? "local:" : "online:") + server.Target.Name;
        }

        static string Times(int count) { return count == 0 ? "" : count == 1 ? Lang.T("utilisée une fois ici") : Lang.T("utilisée {0} fois ici", count); }

        static string Joined(params string[] parts) { return string.Join(" · ", parts.Where(p => p.Length > 0)); }

        void ShowTools()
        {
            const int Most = 12;
            var rows = new List<ToolRow>();
            bool web = webButton.IsChecked == true;
            string busy = meter != null && answeringChat == current ? meter.Tool : null, working = Lang.T("Au travail…");
            int searches = Uses(current, "search"), pages = Uses(current, "page");
            rows.Add(Row("web", "\uE774", Lang.T("Recherche web"), busy == "search" || busy == "page" ? working : !web && searches + pages == 0 ? Lang.T("Désactivée") : Sent(searches, pages), web, "Accent", on => webButton.IsChecked = on));
            if (current.Folder != null)
                rows.Add(Row("folder", "\uE8B7", System.IO.Path.GetFileName(current.Folder), busy == "folder" ? working : Lang.T("Dossier ouvert au modèle"), true, "Accent", null));
            if (CanUse(ImageModel.Creator) || CanUse(ImageModel.Editor) && !unguarded)
            {
                int made = Uses(current, "picture");
                rows.Add(Row("picture", "\uEB9F", CanUse(ImageModel.Creator) ? Lang.T("Création d’images") : Lang.T("Retouche d’images"), busy == "picture" ? working : !picturesOn ? Lang.T("Désactivée") : made == 0 ? Lang.T("Prête") : made == 1 ? Lang.T("1 image demandée") : Lang.T("{0} images demandées", made), picturesOn, "Accent",
                             on => { picturesOn = on; ReadAheadSoon(); }));
            }
            if (pythonDownload == null && !pythonInstalling && Python.Ready(PythonPlace))
            {
                int run = Uses(current, "python");
                rows.Add(Row("python", "\uE8EF", Lang.T("Calculs avec Python"), busy == "python" ? working : !pythonOn ? Lang.T("Désactivée") : run == 0 ? Lang.T("Prête") : run == 1 ? Lang.T("1 programme lancé") : Lang.T("{0} programmes lancés", run), pythonOn, "Accent",
                             on => { pythonOn = on; ReadAheadSoon(); }));
            }
            int ran = Uses(current, "run");
            if (Runs || ran > 0)
                rows.Add(Row("run", "\uE756", Lang.T("Programmes sur ce PC"), busy == "run" ? working : !Runs ? Lang.T("Désactivée") : ran == 0 ? Lang.T("Avec votre accord") : ran == 1 ? Lang.T("1 programme lancé") : Lang.T("{0} programmes lancés", ran), Runs, "Accent", null));
            if (browserButton.IsVisible || Browsed(current))
            {
                int done = Uses(current, "browser");
                rows.Add(Row("browser", "\uE7C4", Lang.T("Navigateur"), busy == "browser" ? working : !Browses ? Lang.T("Désactivée") : Joined(yours != null ? Lang.T("Votre Chrome") : Lang.T("Fenêtre à part"), done == 0 ? "" : done == 1 ? Lang.T("1 action") : Lang.T("{0} actions", done)), Browses, "Accent",
                             on => { browserButton.IsChecked = on && browserSwitch.IsChecked == true; Refresh(); ReadAheadSoon(); }));
            }
            if (boardsButton.IsVisible || Uses(current, "board") > 0)
            {
                int done = Uses(current, "board");
                rows.Add(Row("board", "\uE88E", Lang.T("Cartes électroniques"), busy == "board" ? working : !UsesBoards ? Lang.T("Désactivée") : done == 0 ? Lang.T("Avec votre accord") : done == 1 ? Lang.T("1 action") : Lang.T("{0} actions", done), UsesBoards, "Accent",
                             on => { boardsButton.IsChecked = on && boardsSwitch.IsChecked == true; Refresh(); ReadAheadSoon(); }));
            }
            if (androidButton.IsVisible || Uses(current, "android") > 0)
            {
                int done = Uses(current, "android");
                rows.Add(Row("android", "\uE8EA", Lang.T("Appareil Android"), busy == "android" ? working : !UsesAndroid ? Lang.T("Désactivée") : done == 0 ? Lang.T("Avec votre accord") : done == 1 ? Lang.T("1 action") : Lang.T("{0} actions", done), UsesAndroid, "Accent",
                             on => { androidButton.IsChecked = on && androidSwitch.IsChecked == true; Refresh(); ReadAheadSoon(); }));
            }
            var crowded = Crowded();
            foreach (var each in servers)
            {
                var server = each;
                var target = server.Target;
                var key = KeyOf(server);
                bool bad = target.On && !server.Opening && server.Problem != null;
                var detail = busy == key ? working : !target.On ? Lang.T("Désactivée") : server.Opening ? Lang.T("Connexion en cours…") : bad ? Lang.T("Indisponible : {0}.", server.Problem)
                           : server.Tools.Count == 0 ? Lang.T("S’ouvrira à la prochaine question.")
                           : server.Given.Count == 0 ? Lang.T("Aucun outil activé")
                           : crowded.Contains(server) ? Lang.T("Trop d’outils : laissée de côté")
                           : Joined(server.Given.Count > 1 ? Lang.T("{0} outils", server.Given.Count) : Lang.T("1 outil"), Lang.T("{0} tokens", Number(WeightOf(server))), Times(Uses(current, key)));
                rows.Add(Row("link:" + target.Name, "\uE71B", target.Name, detail, target.On, bad ? "Bad" : "Accent", on => Turn(server, on)));
            }
            foreach (var each in skills)
            {
                var skill = each;
                bool on = !skillsOff.Contains(skill.Name);
                rows.Add(Row("skill:" + skill.Name, "\uE82D", skill.Title, busy == "skill:" + skill.Name ? working : on ? Joined(Lang.T("Compétence"), Times(Uses(current, "skill:" + skill.Name))) : Lang.T("Désactivée"), on, "Accent",
                             now => { Turn(skill, now); ShowSkills(); }));
            }
            int hidden = rows.Count - Most;
            var lines = rows.Take(Most).Select(r => (UIElement)r.Line).ToList();
            if (!lines.SequenceEqual(toolsList.Children.Cast<UIElement>()))
            {
                toolsList.Children.Clear();
                foreach (var line in lines) toolsList.Children.Add(line);
            }
            Find<Button>("ManageToolsButton").Content = hidden > 0 ? Lang.T("Voir les {0} autres", hidden) : servers.Count + skills.Count > 0 ? Lang.T("Gérer les extensions") : Lang.T("Ajouter une extension");
        }

        static string Sent(int searches, int pages)
        {
            return searches + pages == 0 ? Lang.T("Prête")
                 : Joined(searches == 0 ? "" : searches == 1 ? Lang.T("1 recherche") : Lang.T("{0} recherches", searches), pages == 0 ? "" : pages == 1 ? Lang.T("1 page lue") : Lang.T("{0} pages lues", pages));
        }

        ToolRow Row(string key, string icon, string name, string detail, bool on, string color, Action<bool> turn)
        {
            ToolRow row;
            if (!toolRows.TryGetValue(key, out row))
            {
                toolRows[key] = row = new ToolRow();
                row.Line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
                row.Line.ColumnDefinitions.Add(new ColumnDefinition());
                row.Line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var text = new StackPanel();
                text.Children.Add(row.Name);
                text.Children.Add(row.Detail);
                Grid.SetColumn(text, 1);
                row.Line.Children.Add(row.Icon);
                row.Line.Children.Add(text);
                if (turn != null)
                {
                    row.Switch = new ToggleButton { Style = (Style)window.FindResource("Switch"), Margin = new Thickness(12, 2, 0, 0), VerticalAlignment = VerticalAlignment.Top };
                    Grid.SetColumn(row.Switch, 2);
                    row.Line.Children.Add(row.Switch);
                    RoutedEventHandler turned = (s, e) => { if (!fillingTools) ((Action<bool>)row.Switch.Tag)(row.Switch.IsChecked == true); ShowBackstageSoon(); };
                    row.Switch.Checked += turned;
                    row.Switch.Unchecked += turned;
                }
            }
            row.Icon.Text = icon;
            row.Icon.SetResourceReference(TextBlock.ForegroundProperty, on ? color : "Off");
            row.Name.Text = name;
            row.Name.ToolTip = name;
            row.Detail.Text = detail;
            row.Detail.SetResourceReference(TextBlock.ForegroundProperty, color == "Bad" ? "Bad" : "Muted");
            if (row.Switch == null) return row;
            row.Switch.Tag = turn;  // the connection of this name may be another one now
            System.Windows.Automation.AutomationProperties.SetName(row.Switch, Lang.T("Utiliser {0}", name));
            fillingTools = true;
            row.Switch.IsChecked = on;
            fillingTools = false;
            return row;
        }

        // ---- Privacy ----

        void ShowPrivacy()
        {
            int searches = Uses(current, "search"), pages = Uses(current, "page"), driven = Uses(current, "browser"), ran = Uses(current, "run");
            Func<string, List<KeyValuePair<string, int>>> named = start => current.Uses.Where(u => u.Key.StartsWith(start, StringComparison.Ordinal) && u.Value > 0)
                .Select(u => new KeyValuePair<string, int>(u.Key.Substring(start.Length), u.Value)).OrderBy(u => u.Key).ToList();
            List<KeyValuePair<string, int>> online = named("online:"), local = named("local:");
            bool sent = searches + pages + driven + online.Count > 0;
            int all = searches + pages + driven + online.Sum(u => u.Value);
            railOut.Text = sent ? "\uE774\n" + all : "\uEA18";
            railOut.SetResourceReference(TextBlock.ForegroundProperty, sent ? "Sleep" : current.Unsure || local.Count + ran > 0 ? "Muted" : "Good");
            if (!Opened) return;
            privacyIcon.Text = sent ? "\uE774" : "\uEA18";
            privacyIcon.SetResourceReference(TextBlock.ForegroundProperty, sent ? "Sleep" : current.Unsure || local.Count + ran > 0 ? "Muted" : "Good");
            bool may = webButton.IsChecked == true || Browses || Linked.Any(s => KeyOf(s).StartsWith("online:", StringComparison.Ordinal));
            privacyNote.Text = sent ? Lang.T("Une partie de cette discussion est sortie de ce PC :")
                             : current.Unsure ? Lang.T("Aucun envoi connu. Cette discussion a commencé avant ce suivi.")
                             : local.Count + ran > 0 ? Lang.T("Perlia n’a rien envoyé sur Internet. Des programmes de ce PC ont été utilisés, et eux le peuvent :")
                             : may ? Lang.T("Rien n’est sorti de ce PC jusqu’ici. Le modèle peut toutefois aller sur Internet.")
                             : Lang.T("Rien de cette discussion n’est sorti de ce PC.");
            privacyList.Children.Clear();
            if (searches > 0) AddFigure(privacyList, Lang.T("Recherches web"), Number(searches));
            if (pages > 0) AddFigure(privacyList, Lang.T("Adresses de pages lues"), Number(pages));
            if (driven > 0) AddFigure(privacyList, Lang.T("Actions dans le navigateur"), Number(driven));
            if (ran > 0) AddFigure(privacyList, Lang.T("Programmes lancés sur ce PC"), Number(ran));
            if (Uses(current, "board") > 0) AddFigure(privacyList, Lang.T("Échanges avec une carte électronique"), Number(Uses(current, "board")));
            if (Uses(current, "android") > 0) AddFigure(privacyList, Lang.T("Actions sur un appareil Android"), Number(Uses(current, "android")));
            foreach (var each in online) AddFigure(privacyList, Lang.T("{0}, service en ligne", each.Key), Number(each.Value));
            foreach (var each in local) AddFigure(privacyList, Lang.T("{0}, programme de ce PC", each.Key), Number(each.Value));
            if (sent && current.Unsure) AddFigure(privacyList, Lang.T("Des envois plus anciens peuvent manquer."), "");
            privacyList.Visibility = privacyList.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // ---- Engine ----

        async void ReadCard()
        {
            if (readingCard) return;
            readingCard = true;
            bool loaded = state == State.Ready;
            var name = gpu;
            double used = -1, busy = -1;
            long free = 0, memory = 0;
            await Task.Run(() =>
            {
                if (cardSize < 0 && name.Length > 0) cardSize = CardGauge.Size(name);
                card.Read(loaded, out used, out busy);
                memory = ModelDownload.Memory(out free);
            });
            readingCard = false;
            // Before the first start, nothing tells which card the model will use.
            bool known = cardSize > 0 && used >= 0;
            Gauge("Card", cardBar, known, used, cardSize, known ? Lang.T("{0} sur {1}", ModelDownload.Size((long)used), ModelDownload.Size(cardSize)) : "", 0.97);
            Gauge("Busy", busyBar, cardSize > 0 && busy >= 0, busy, 100, Lang.T("{0} %", Math.Round(Math.Max(0, busy))), 2);
            Gauge("Ram", ramBar, memory > 0, memory - free, memory, Lang.T("{0} sur {1}", ModelDownload.Size(memory - free), ModelDownload.Size(memory)), 0.95);
        }

        void Gauge(string name, Strip bar, bool shown, double used, double whole, string text, double high)
        {
            Find<FrameworkElement>(name + "Gauge").Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            if (!shown) return;
            Find<TextBlock>(name + "Text").Text = text;
            bar.Show(whole, new KeyValuePair<string, double>(used > whole * high ? "Warn" : "Accent", used < whole / 200 ? 0 : used));
        }

        void ShowCard()
        {
            var lines = new List<string> { gpu.Length > 0 ? gpu : Lang.T("Le moteur n’a pas encore démarré.") };
            if (gpu.Length > 0) lines.Add(Lang.T("{0} : {1}", ModelInUse, Lower(stateText.Text)));
            if (lastSpeculation.Length > 0) lines.Add(Lang.T("DFlash2 devine {0} tokens à la fois.", lastSpeculation));
            cardNote.Text = string.Join("\n", lines);
        }
    }
}
