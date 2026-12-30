// Draws how to connect parts to a board, before the program that uses them. The model only says which pin goes to which: Perlia
// draws it the same way each time, with straight wires in the usual colors, and refuses what would damage the parts. The user can then
// show a photo of what they have built, that the model compares with these wires.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Perlia
{
    // One wire between two pins. "Board" is the part named "".
    sealed class Lead
    {
        public string From = "", FromPin, To = "", ToPin, Color;

        static readonly Regex ground = new Regex(@"^(gnd\d*|ground|masse|0\s?v|vss|-|−|–|cathode|k|neg(ative)?|minus|moins)$", RegexOptions.IgnoreCase);
        static readonly Regex power = new Regex(@"^(vcc|vdd|vin|vbus|vsys|v\+|\+|\+?\s?[35](v3?|\.3\s?v|\s?v)|3v3(\(out\))?|anode|pos(itive)?|plus|vs)$", RegexOptions.IgnoreCase);

        public static bool Ground(string pin) { return ground.IsMatch(pin.Trim()); }
        public static bool Power(string pin) { return power.IsMatch(pin.Trim()); }

        // The name of each color in the arguments of the model, and what it looks like.
        public static readonly Dictionary<string, string> Colors = new Dictionary<string, string>
        {
            { "red", "#D62F2F" }, { "black", "#1E1E1E" }, { "yellow", "#F0C000" }, { "green", "#2E9B47" }, { "blue", "#2F6FD6" }, { "orange", "#EE7A18" }, { "purple", "#8A4FC7" }, { "brown", "#8B5A2B" }, { "white", "#FFFFFF" }, { "grey", "#8F979A" }
        };

        public static string Called(string color)
        {
            switch (color)
            {
                case "red": return Lang.T("rouge");
                case "black": return Lang.T("noir");
                case "yellow": return Lang.T("jaune");
                case "green": return Lang.T("vert");
                case "blue": return Lang.T("bleu");
                case "orange": return Lang.T("orange##color");
                case "purple": return Lang.T("violet");
                case "brown": return Lang.T("marron");
                case "white": return Lang.T("blanc");
                default: return Lang.T("gris");
            }
        }
    }

    // The drawing: the board on the left, the parts on the right, each wire on a line of its own. It is on paper in both themes, as the
    // colors of the wires must look like the real ones.
    sealed class Wiring : FrameworkElement
    {
        const double Row = 30, Head = 34, Edge = 16, Gap = 16, Middle = 170, Pad = 14, Lane = 13;

        sealed class Pin { public string Name; public double Y; public List<Lead> Leads = new List<Lead>(); public bool Linked; }  // Linked: to another part
        sealed class Part { public string Name; public double Top, Bottom; public List<Pin> Pins = new List<Pin>(); }

        readonly string board;
        readonly List<Lead> leads;
        readonly List<Part> parts = new List<Part>();
        readonly List<KeyValuePair<Lead, int>> links = new List<KeyValuePair<Lead, int>>();  // between two parts, with their lane
        readonly double boardWidth, partWidth;

        public Wiring(string board, List<Lead> leads)
        {
            this.board = board;
            this.leads = leads;
            foreach (var lead in leads)
                foreach (var end in new[] { new { Name = lead.From, Pin = lead.FromPin }, new { Name = lead.To, Pin = lead.ToPin } }.Where(e => e.Name.Length > 0))
                {
                    var part = parts.FirstOrDefault(p => p.Name == end.Name);
                    if (part == null)
                    {
                        // A part between two others, such as a resistor, comes after the first of them.
                        var other = parts.FindIndex(p => p.Name == (end.Name == lead.From ? lead.To : lead.From));
                        parts.Insert(other < 0 ? parts.Count : other + 1, part = new Part { Name = end.Name });
                    }
                    if (!part.Pins.Any(p => p.Name == end.Pin)) part.Pins.Add(new Pin { Name = end.Pin });
                }
            // A pin takes a line for each wire that goes to the board.
            foreach (var lead in leads.Where(l => l.From.Length == 0 || l.To.Length == 0))
            {
                var name = lead.From.Length == 0 ? lead.To : lead.From;
                var pin = lead.From.Length == 0 ? lead.ToPin : lead.FromPin;
                parts.First(p => p.Name == name).Pins.First(p => p.Name == pin).Leads.Add(lead);
            }
            double y = Edge + Head;
            foreach (var part in parts)
            {
                part.Top = y;
                y += Head;
                foreach (var pin in part.Pins)
                {
                    pin.Y = y + Row / 2;
                    y += Row * Math.Max(1, pin.Leads.Count);
                }
                part.Bottom = y += 8;
                y += Gap;
            }
            foreach (var lead in leads.Where(l => l.From.Length > 0 && l.To.Length > 0))
            {
                Pin one = Of(lead.From, lead.FromPin), two = Of(lead.To, lead.ToPin);
                one.Linked = two.Linked = true;
                double low = Math.Min(one.Y, two.Y), high = Math.Max(one.Y, two.Y);
                int lane = 0;
                while (links.Any(l => l.Value == lane && Math.Min(Of(l.Key.From, l.Key.FromPin).Y, Of(l.Key.To, l.Key.ToPin).Y) <= high && Math.Max(Of(l.Key.From, l.Key.FromPin).Y, Of(l.Key.To, l.Key.ToPin).Y) >= low)) lane++;
                links.Add(new KeyValuePair<Lead, int>(lead, lane));
            }
            boardWidth = Math.Max(150, Math.Max(Wide(board, 14, true), leads.SelectMany(l => new[] { l.From.Length == 0 ? l.FromPin : "", l.To.Length == 0 ? l.ToPin : "" }).Max(p => Wide(p, 13, false))) + 2 * Pad + 6);
            partWidth = Math.Max(170, parts.Max(p => Math.Max(Wide(p.Name, 14, true), p.Pins.Max(q => Wide(q.Name, 13, false)))) + 2 * Pad + 6);
            Width = 2 * Edge + boardWidth + Middle + partWidth + (links.Count == 0 ? 0 : (links.Max(l => l.Value) + 1) * Lane + 62);
            Height = y - Gap + Edge;
            // For who cannot see it.
            System.Windows.Automation.AutomationProperties.SetName(this, Said(leads));
        }

        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() { return new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this); }

        // The same wires in words.
        public static string Said(List<Lead> leads)
        {
            return string.Join("\n", leads.Select(l => (l.From.Length == 0 ? Lang.T("carte") : l.From) + " " + l.FromPin + " → " + (l.To.Length == 0 ? Lang.T("carte") : l.To) + " " + l.ToPin + " (" + Lead.Called(l.Color) + ")"));
        }

        Pin Of(string part, string pin) { return parts.First(p => p.Name == part).Pins.First(p => p.Name == pin); }

        static FormattedText Text(string text, double size, bool bold, string color = "#1A2220", double most = 260)
        {
            var made = new FormattedText(text, Lang.Culture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, Of(color), 1) { MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            made.MaxTextWidth = most;
            return made;
        }

        static double Wide(string text, double size, bool bold) { return Text(text, size, bold).Width; }

        static Brush Of(string color)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            return brush;
        }

        static void Wire(DrawingContext drawing, Geometry path, string color)
        {
            Func<string, double, Pen> pen = (of, thick) => new Pen(Of(of), thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            drawing.DrawGeometry(null, pen(color == "black" ? "#1E1E1E" : "#5A6462", 5.5), path);  // an edge, for the light ones
            drawing.DrawGeometry(null, pen(Lead.Colors[color], 3.5), path);
        }

        protected override void OnRender(DrawingContext drawing)
        {
            double right = Edge + boardWidth, start = right + Middle;
            var rim = new Pen(Of("#C3CDCA"), 1);
            drawing.DrawRoundedRectangle(Of("#FBFCFA"), rim, new Rect(0.5, 0.5, Width - 1, Height - 1), 10, 10);
            drawing.DrawRoundedRectangle(Of("#0F6B5C"), null, new Rect(Edge, Edge, boardWidth, Height - 2 * Edge), 8, 8);
            drawing.DrawText(Text(board, 14, true, "#FFFFFF"), new Point(Edge + Pad, Edge + 8));
            foreach (var part in parts)
            {
                drawing.DrawRoundedRectangle(Of("#E9EFEC"), new Pen(Of("#A9B6B2"), 1), new Rect(start, part.Top, partWidth, part.Bottom - part.Top), 8, 8);
                drawing.DrawText(Text(part.Name, 14, true), new Point(start + Pad, part.Top + 7));
                foreach (var pin in part.Pins)
                {
                    drawing.DrawText(Text(pin.Name, 13, false), new Point(start + Pad, pin.Y - 9));
                    if (pin.Linked) drawing.DrawEllipse(Of("#1A2220"), null, new Point(start + partWidth, pin.Y), 4.5, 4.5);
                    for (int i = 0; i < pin.Leads.Count; i++)
                    {
                        var lead = pin.Leads[i];
                        double y = pin.Y + i * Row;
                        var path = new PathGeometry(new[] { new PathFigure(new Point(right, y), i == 0 ? new PathSegment[] { new LineSegment(new Point(start, y), true) }
                                                                              : new PathSegment[] { new LineSegment(new Point(start - 14, y), true), new LineSegment(new Point(start - 14, pin.Y), true) }, false) });
                        Wire(drawing, path, lead.Color);
                        foreach (var end in i == 0 ? new[] { right, start } : new[] { right }) drawing.DrawEllipse(Of("#1A2220"), new Pen(Of("#FBFCFA"), 1.5), new Point(end, y), 5, 5);
                        var at = Text(lead.From.Length == 0 ? lead.FromPin : lead.ToPin, 13, false, "#FFFFFF");
                        drawing.DrawText(at, new Point(right - Pad - at.Width, y - 9));
                        Say(drawing, lead.Color, new Point(right + Middle / 2, y));
                    }
                }
            }
            foreach (var link in links)
            {
                double one = Of(link.Key.From, link.Key.FromPin).Y, two = Of(link.Key.To, link.Key.ToPin).Y, from = start + partWidth, x = from + 16 + link.Value * Lane;
                Wire(drawing, new PathGeometry(new[] { new PathFigure(new Point(from, one), new PathSegment[] { new LineSegment(new Point(x, one), true), new LineSegment(new Point(x, two), true), new LineSegment(new Point(from, two), true) }, false) }), link.Key.Color);
                drawing.DrawText(Text(Lead.Called(link.Key.Color), 11.5, false, "#53605C"), new Point(from + 16 + links.Max(l => l.Value) * Lane + 7, (one + two) / 2 - 8 + (link.Value % 2 == 0 ? 0 : 14)));
                foreach (var y in new[] { one, two }) drawing.DrawEllipse(Of("#1A2220"), new Pen(Of("#FBFCFA"), 1.5), new Point(from, y), 5, 5);
            }
        }

        // The color of a wire in words, on it.
        static void Say(DrawingContext drawing, string color, Point middle)
        {
            var text = Text(Lead.Called(color), 11.5, false, "#53605C");
            drawing.DrawRectangle(Of("#FBFCFA"), null, new Rect(middle.X - text.Width / 2 - 5, middle.Y - 8, text.Width + 10, 16));
            drawing.DrawText(text, new Point(middle.X - text.Width / 2, middle.Y - 8));
        }

        public byte[] Png()
        {
            const double Scale = 2;
            var drawn = new DrawingVisual();
            using (var drawing = drawn.RenderOpen()) OnRender(drawing);
            var picture = new RenderTargetBitmap((int)Math.Ceiling(Width * Scale), (int)Math.Ceiling(Height * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
            picture.Render(drawn);
            var file = new PngBitmapEncoder();
            file.Frames.Add(BitmapFrame.Create(picture));
            using (var made = new MemoryStream()) { file.Save(made); return made.ToArray(); }
        }
    }

    sealed partial class Launcher
    {
        const string WiringTool =
            "[{'type':'function','function':{'name':'board_wiring','description':'Show the user a clear drawing of how to connect parts to their board. Call it before the program, as soon as something must be connected, and again when the wiring changes. It refuses reversed power wires and pins that the board keeps for itself.'," +
            "'parameters':{'type':'object','properties':{'board':{'type':'string','description':'The model of the board, such as Arduino Uno or ESP32-C3.'}," +
            "'wires':{'type':'array','items':{'type':'object','properties':{'from':{'type':'string','description':'A pin of the board, such as board:GPIO4, board:3V3 or board:GND, or of a part, such as LED:-.'}," +
            "'to':{'type':'string','description':'A pin of a part, such as DHT22:DATA or R 220 Ω:1. Give each part the same name each time, in the language of the user.'}," +
            "'color':{'type':'string','enum':['red','black','yellow','green','blue','orange','purple','brown','white','grey']}},'required':['from','to']}}},'required':['board','wires']}}}]";

        const int MostWires = 40;

        // Pins that a board uses itself: name of the board, pins, and why.
        static readonly string[][] ownPins =
        {
            new[] { @"ESP32.?C3", "12 13 14 15 16 17", "memory" }, new[] { @"ESP32.?C3", "18 19", "usb" },
            new[] { @"ESP32.?S3", "26 27 28 29 30 31 32", "memory" }, new[] { @"ESP32.?S3", "19 20", "usb" },
            new[] { @"ESP32(?!.?[A-Z]\d)", "6 7 8 9 10 11", "memory" }, new[] { @"ESP32(?!.?[A-Z]\d)", "1 3", "usb" },
            new[] { @"ESP8266|ESP.?12", "6 7 8 9 10 11", "memory" }, new[] { @"\b(Uno|Nano|Mega)\b(?!.*ESP)", "0 1", "usb" }
        };

        string Draw(Chat chat, object arguments, Panel trail, List<object> done)
        {
            var name = Cut(Regex.Replace(Get(arguments, "board") as string ?? "", @"\s+", " ").Trim(), 40);
            if (name.Length == 0) name = Lang.T("Carte");
            var given = Get(arguments, "wires");
            if (given is string) try { given = json.DeserializeObject((string)given); } catch (ArgumentException) { } catch (InvalidOperationException) { }
            var leads = new List<Lead>();
            var wrong = new List<string>();
            foreach (var wire in (given as IList ?? new object[0]).Cast<object>().Take(MostWires))
            {
                var lead = new Lead();
                bool fine = End(Get(wire, "from"), name, out lead.From, out lead.FromPin) & End(Get(wire, "to"), name, out lead.To, out lead.ToPin);
                var said = Get(wire, "from") + " → " + Get(wire, "to");
                if (!fine) { wrong.Add(Lang.T("{0} : écris « board:broche » pour la carte et « nom:broche » pour une pièce", said)); continue; }
                if (lead.From == lead.To && lead.From.Length > 0) { wrong.Add(Lang.T("{0} : ce fil relie une pièce à elle-même", said)); continue; }
                if (Lead.Power(lead.FromPin) && Lead.Ground(lead.ToPin) || Lead.Ground(lead.FromPin) && Lead.Power(lead.ToPin))
                {
                    // On a battery or a chain of LEDs, + to - is right between two parts, never with the board.
                    if (lead.From.Length == 0 || lead.To.Length == 0) { wrong.Add(Lang.T("{0} : le + et le − sont inversés, ce fil abîmerait la pièce ou la carte", said)); continue; }
                }
                foreach (var pin in new[] { lead.From.Length == 0 ? lead.FromPin : null, lead.To.Length == 0 ? lead.ToPin : null }.Where(p => p != null))
                {
                    var number = Regex.Match(pin, @"^(?:GPIO|IO|G|D|P)?\s?(\d{1,2})$", RegexOptions.IgnoreCase).Groups[1].Value;
                    var own = number.Length == 0 ? null : ownPins.FirstOrDefault(o => Regex.IsMatch(name, o[0], RegexOptions.IgnoreCase) && o[1].Split(' ').Contains(number));
                    if (own != null) wrong.Add(own[2] == "usb" ? Lang.T("{0} : sur cette carte, la broche {1} sert à la liaison USB, prends-en une autre", said, pin) : Lang.T("{0} : sur cette carte, la broche {1} sert à sa mémoire, prends-en une autre", said, pin));
                }
                lead.Color = (Get(wire, "color") as string ?? "").Trim().ToLowerInvariant();
                leads.Add(lead);
            }
            if (wrong.Count > 0) return Lang.T("(Rien n’est dessiné. Corrige, puis rappelle board_wiring avec tous les fils :\n{0}\n)", string.Join("\n", wrong));
            if (leads.Count == 0) return Lang.T("(Rien à dessiner : donne dans « wires » un fil par liaison, avec « from » et « to ».)");
            Paint(leads);
            var wires = leads.Select(l => (object)new Dictionary<string, object> { { "from", l.From }, { "fromPin", l.FromPin }, { "to", l.To }, { "toPin", l.ToPin }, { "color", l.Color } }).ToList();
            TellBoard(chat, trail, done, new Dictionary<string, object> { { "shown", Lang.T("Montage dessiné : {0}", name) }, { "wiring", wires }, { "wired", name } });
            var lone = leads.SelectMany(l => new[] { l.From, l.To }).Where(p => p.Length > 0).Distinct().Where(p => leads.Count(l => l.From == p || l.To == p) < 2).ToList();
            return Lang.T("(L’utilisateur voit le dessin de ces fils, avec leurs couleurs :\n{0}\nNe le refais pas en texte ni en tableau.)", Wiring.Said(leads)) +
                (lone.Count > 0 ? "\n" + Lang.T("(Un seul fil va à : {0}. Vérifie qu’il n’en manque pas.)", string.Join(", ", lone)) : "");
        }

        // "board:GPIO4" is a pin of the board, whose part is "".
        static bool End(object given, string board, out string part, out string pin)
        {
            var text = Regex.Replace(given as string ?? "", @"\s+", " ").Trim();
            int at = text.LastIndexOf(':');
            part = at < 0 ? "" : Cut(text.Substring(0, at).Trim(), 40);
            pin = Cut(text.Substring(at + 1).Trim(), 24);
            if (Regex.IsMatch(part, @"^(the )?(board|carte|platine|bord|kaart|placa|tarjeta|arduino|esp32|esp8266|pico)$", RegexOptions.IgnoreCase) || part.Length > 2 && board.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) part = "";
            return pin.Length > 0 && (at > 0 || Regex.IsMatch(text, @"^(GPIO|D|A)?\d{1,2}$|^(GND|5V|3V3|3\.3V|VIN)$", RegexOptions.IgnoreCase));
        }

        // The usual colors: red or orange for the power, black for the ground, and the others in turn.
        static void Paint(List<Lead> leads)
        {
            var free = new[] { "yellow", "green", "blue", "purple", "white", "brown", "grey" };
            foreach (var lead in leads)
            {
                if (new[] { lead.FromPin, lead.ToPin }.Any(Lead.Ground)) lead.Color = "black";
                else if (Lead.Power(lead.FromPin) && Lead.Power(lead.ToPin) || new[] { lead.From.Length == 0 ? lead.FromPin : "", lead.To.Length == 0 ? lead.ToPin : "" }.Any(Lead.Power)) lead.Color = Regex.IsMatch(lead.FromPin + lead.ToPin, @"3\.3|3v3", RegexOptions.IgnoreCase) && leads.Any(l => Regex.IsMatch(l.FromPin + l.ToPin, @"5\s?v|vin", RegexOptions.IgnoreCase)) ? "orange" : "red";
                else if (!Lead.Colors.ContainsKey(lead.Color) || lead.Color == "red" || lead.Color == "black") lead.Color = "";
            }
            foreach (var lead in leads.Where(l => l.Color.Length == 0)) lead.Color = free.OrderBy(c => leads.Count(l => l.Color == c)).First();
        }

        static List<Lead> Leads(object step)
        {
            return ((IList)Get(step, "wiring")).Cast<object>().Select(w => new Lead { From = (string)Get(w, "from"), FromPin = (string)Get(w, "fromPin"), To = (string)Get(w, "to"), ToPin = (string)Get(w, "toPin"), Color = Lead.Colors.ContainsKey((string)Get(w, "color")) ? (string)Get(w, "color") : "grey" }).ToList();
        }

        void AddWiring(Chat chat, Panel trail, Dictionary<string, object> step)
        {
            AddStep(trail, (string)step["shown"]);
            var name = (string)step["wired"];
            var drawing = new Wiring(name, Leads(step));
            trail.Children.Add(new Viewbox { Child = drawing, StretchDirection = StretchDirection.DownOnly, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 8) });
            trail.Children.Add(Hint(Lang.T("Débranchez la carte du PC avant de brancher les fils. Si une broche reçoit plusieurs fils, comme GND, une plaque d’essai les réunit.")));
            var line = new WrapPanel { Margin = new Thickness(-8, 2, 0, 8) };
            var photo = AddAction(line, Lang.T("Vérifier avec une photo…"), Lang.T("Vérifier le montage avec une photo"));
            photo.Click += (s, e) => ShowPhoto();
            var save = AddAction(line, Lang.T("Enregistrer l’image"), Lang.T("Enregistrer l’image du montage"));
            save.Click += (s, e) => Export(save, chat, ".png", drawing.Png, Lang.T("Montage") + " " + name);
            trail.Children.Add(line);
        }

        // A photo of what the user has built, with the question ready to send.
        void ShowPhoto()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = Lang.T("Choisir une photo du montage"), Filter = Lang.T("Images|{0}", "*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif") };
            if (dialog.ShowDialog(window) != true) return;
            Attach(dialog.FileNames);
            if (inputBox.Text.Trim().Length == 0) inputBox.Text = Lang.T("Voici une photo de mon montage. Est-il branché comme sur ton dessin ?");
            inputBox.CaretIndex = inputBox.Text.Length;
            inputBox.Focus();
        }

        // The last drawing of an answer, for the next questions.
        static string Rewired(Dictionary<string, object> message)
        {
            var step = Work(message).LastOrDefault(s => Get(s, "wiring") is IList);
            return step == null ? "" : Lang.T("(Note de l’application, pour mémoire. Montage dessiné avec board_wiring pendant cette réponse, pour {0} :\n{1}\n)", step["wired"], Wiring.Said(Leads(step)));
        }
    }
}
