// Emoji in color. WPF draws them as black and white outlines, so Direct2D draws them
// here with the font of Windows, and the window shows the picture in place of the text.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Perlia
{
    static class Emoji
    {
        // Signs that are text unless U+FE0F follows, and that the model often writes without it.
        const string Usual = "\u2600-\u2604\u260E\u2611\u2618\u261D\u2620\u2622\u2623\u2626\u262A\u262E\u262F\u2638-\u263A\u2668\u267B\u2692\u2694-\u2697\u2699\u269B\u269C\u26A0\u26B0\u26B1\u26C8\u26CF\u26D1\u26D3\u26E9\u26F0\u26F1\u26F4\u26F7-\u26F9" +
                             "\u2702\u2708\u2709\u270C\u270D\u270F\u2712\u2714\u2716\u2733\u2734\u2744\u2747\u2763\u2764\u23CF\u23ED-\u23EF\u23F1\u23F2\u23F8-\u23FA\u2328";
        // Signs that Unicode shows as emoji by themselves.
        const string Always = "\u231A\u231B\u23E9-\u23EC\u23F0\u23F3\u25FD\u25FE\u2614\u2615\u2648-\u2653\u267F\u2693\u26A1\u26AA\u26AB\u26BD\u26BE\u26C4\u26C5\u26CE\u26D4\u26EA\u26F2\u26F3\u26F5\u26FA\u26FD" +
                              "\u2705\u270A\u270B\u2728\u274C\u274E\u2753-\u2755\u2757\u2795-\u2797\u27B0\u27BF\u2B1B\u2B1C\u2B50\u2B55";
        const string High = @"(?:\uD83C[\uDC04\uDCCF\uDD70\uDD71\uDD7E\uDD7F\uDD8E\uDD91-\uDD9A\uDE01\uDE02\uDE1A\uDE2F\uDE32-\uDE3A\uDE50\uDE51\uDF00-\uDFFF]|\uD83D[\uDC00-\uDE4F\uDE80-\uDEFF\uDFE0-\uDFEB\uDFF0]|\uD83E[\uDD0C-\uDDFF\uDE70-\uDEFF])";
        const string One = "(?:" + High + "|[" + Always + Usual + "](?!\uFE0E)|[\u00A9\u00AE\u203C\u2049\u2122\u2139\u2194-\u21AA\u231A-\u23FF\u24C2\u25AA-\u25FE\u2600-\u27BF\u2934\u2935\u2B05-\u2B55\u3030\u303D\u3297\u3299]\uFE0F)" +
                           "(?:\uFE0F|\uD83C[\uDFFB-\uDFFF])*(?:\uDB40[\uDC20-\uDC7F])*";
        static readonly Regex sign = new Regex("(?:\uD83C[\uDDE6-\uDDFF]){2}|[0-9#*]\uFE0F?\u20E3|" + One + "(?:\u200D" + One + "|\u200D[\u2640\u2642\u2695\u2696\u2708\u2764\u2B1B\u27A1\u2194\u2195]\uFE0F?)*", RegexOptions.Compiled);

        public static bool In(string text) { return !string.IsNullOrEmpty(text) && sign.IsMatch(text); }

        public static MatchCollection Of(string text) { return sign.Matches(text); }

        // For a voice: only the digit stays of a numbered key.
        public static string Without(string text) { return sign.Replace(text, m => m.Value[0] < '\u0080' ? m.Value.Substring(0, 1) : ""); }

        // The picture is a square, wider than the letters, with the emoji in the middle.
        public const double Width = 1.36;
        const double Tall = 1.14;  // drawn at the size of the letters, the emoji look small beside them

        static readonly Dictionary<string, BitmapSource> drawn = new Dictionary<string, BitmapSource>();

        // An emoji for letters of this size, on a screen of this scale. Null if Windows cannot draw it.
        public static BitmapSource Picture(string text, double size, double scale)
        {
            int side = Math.Max(1, (int)Math.Ceiling(size * Width * scale));
            var key = side + text;
            BitmapSource picture;
            if (drawn.TryGetValue(key, out picture)) return picture;
            if (drawn.Count > 2000) drawn.Clear();
            try { picture = Flag.Draw(text, side, scale) ?? Draw(text, side, (float)(size * Tall * scale), 96 * scale); }
            catch (COMException) { }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            drawn[key] = picture;
            return picture;
        }

        [StructLayout(LayoutKind.Sequential)] struct Target { public int Kind, Format, Alpha; public float DpiX, DpiY; public int Usage, Level; }
        [StructLayout(LayoutKind.Sequential)] struct Four { public float A, B, C, D; }

        [DllImport("d2d1.dll", PreserveSig = false)] static extern void D2D1CreateFactory(int threads, ref Guid id, IntPtr options, out IntPtr factory);
        [DllImport("dwrite.dll", PreserveSig = false)] static extern void DWriteCreateFactory(int kind, ref Guid id, out IntPtr factory);
        [DllImport("ole32.dll", PreserveSig = false)] static extern void CoCreateInstance(ref Guid kind, IntPtr outer, int where, ref Guid id, out IntPtr made);

        delegate int NewBitmap(IntPtr self, int width, int height, ref Guid format, int cache, out IntPtr bitmap);
        delegate int CopyPixels(IntPtr self, IntPtr part, int stride, int size, byte[] pixels);
        delegate int NewTarget(IntPtr self, IntPtr bitmap, ref Target properties, out IntPtr target);
        [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
        delegate int NewFormat(IntPtr self, string family, IntPtr fonts, int weight, int style, int stretch, float size, string locale, out IntPtr format);
        delegate int Align(IntPtr self, int how);
        delegate int NewBrush(IntPtr self, ref Four color, IntPtr properties, out IntPtr brush);
        [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
        delegate void DrawText(IntPtr self, string text, int length, IntPtr format, ref Four place, IntPtr brush, int options, int measure);
        delegate void Begin(IntPtr self);
        delegate int End(IntPtr self, IntPtr tag1, IntPtr tag2);

        // The method at this place in the table of a COM object. .NET knows none of these interfaces.
        static T Method<T>(IntPtr self, int place)
        {
            return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(self), place * IntPtr.Size), typeof(T));
        }

        static IntPtr shapes, fonts, images;

        static BitmapSource Draw(string text, int side, float size, double dpi)
        {
            if (images == IntPtr.Zero)
            {
                Guid shape = new Guid("06152247-6f50-465a-9245-118bfd3b6007"), font = new Guid("b859ee5a-d838-4b5b-a2e8-1adc7d93db48"),
                     kind = new Guid("cacaf262-9370-4615-a13b-9f5539da4c0a"), image = new Guid("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
                D2D1CreateFactory(0, ref shape, IntPtr.Zero, out shapes);
                DWriteCreateFactory(0, ref font, out fonts);
                CoCreateInstance(ref kind, IntPtr.Zero, 1, ref image, out images);
            }
            IntPtr bitmap = IntPtr.Zero, target = IntPtr.Zero, format = IntPtr.Zero, brush = IntPtr.Zero;
            try
            {
                var bgra = new Guid("6fddc324-4e03-4bfe-b185-3d77768dc910");  // 32 bits, premultiplied
                Marshal.ThrowExceptionForHR(Method<NewBitmap>(images, 17)(images, side, side, ref bgra, 2, out bitmap));
                var properties = new Target { Kind = 1, Format = 87, Alpha = 1, DpiX = 96, DpiY = 96 };  // software
                Marshal.ThrowExceptionForHR(Method<NewTarget>(shapes, 13)(shapes, bitmap, ref properties, out target));
                Marshal.ThrowExceptionForHR(Method<NewFormat>(fonts, 15)(fonts, "Segoe UI Emoji", IntPtr.Zero, 400, 0, 5, size, "", out format));
                Method<Align>(format, 3)(format, 2);
                Method<Align>(format, 4)(format, 2);
                var gray = new Four { A = 0.5f, B = 0.5f, C = 0.5f, D = 1 };  // for the few signs without colors
                Marshal.ThrowExceptionForHR(Method<NewBrush>(target, 8)(target, ref gray, IntPtr.Zero, out brush));
                // Wider than the picture, or a long sequence would go to a second line.
                var place = new Four { A = -side, B = 0, C = 2 * side, D = side };
                Method<Begin>(target, 48)(target);
                Method<DrawText>(target, 27)(target, text, text.Length, format, ref place, brush, 4, 0);  // 4: with colors
                Marshal.ThrowExceptionForHR(Method<End>(target, 49)(target, IntPtr.Zero, IntPtr.Zero));
                var pixels = new byte[side * side * 4];
                Marshal.ThrowExceptionForHR(Method<CopyPixels>(bitmap, 7)(bitmap, IntPtr.Zero, side * 4, pixels.Length, pixels));
                var picture = BitmapSource.Create(side, side, dpi, dpi, PixelFormats.Pbgra32, null, pixels, side * 4);
                picture.Freeze();
                return picture;
            }
            finally
            {
                foreach (var made in new[] { brush, format, target, bitmap }) if (made != IntPtr.Zero) Marshal.Release(made);
            }
        }

        // The pieces of a text: plain runs, and pictures where it has emoji.
        public static IEnumerable<Inline> Pieces(string text)
        {
            int start = 0;
            foreach (Match m in Of(text))
            {
                if (m.Index > start) yield return new Run(text.Substring(start, m.Index - start));
                yield return new InlineUIContainer(new EmojiView(m.Value));
                start = m.Index + m.Length;
            }
            if (start < text.Length || start == 0) yield return new Run(text.Substring(start));
        }

        // From now on, every label and every text box of the program shows emoji in color.
        // SizeChanged also comes with the first layout. Loaded does not reach the handlers of a class.
        public static void Everywhere()
        {
            EventManager.RegisterClassHandler(typeof(TextBlock), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, e) => Show((TextBlock)s)));
            EventManager.RegisterClassHandler(typeof(TextBox), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, e) => EmojiLayer.Over((TextBox)s)));
            EventManager.RegisterClassHandler(typeof(TextBox), System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((s, e) => EmojiLayer.Over((TextBox)s)));
        }

        static readonly DependencyProperty WholeProperty = DependencyProperty.RegisterAttached("Whole", typeof(string), typeof(Emoji)),
                                           ShownProperty = DependencyProperty.RegisterAttached("Shown", typeof(string), typeof(Emoji));

        static void Show(TextBlock label)
        {
            string text = label.Text, whole = text == (string)label.GetValue(ShownProperty) ? (string)label.GetValue(WholeProperty) : text;
            if (!In(whole)) return;
            if (label.TextTrimming != TextTrimming.None && (whole != text || label.Inlines.Count == 1))
            {
                // Where WPF cuts a label, it piles up the pictures of the rest, so the label is cut here.
                if (AutomationProperties.GetName(label).Length == 0) AutomationProperties.SetName(label, whole);
                var start = Fitting(label, whole);
                label.Inlines.Clear();
                label.Inlines.AddRange(Pieces(start));
                label.SetValue(WholeProperty, whole);
                label.SetValue(ShownProperty, label.Text);
                return;
            }
            // A label made of several runs: each run that has emoji is cut into pieces.
            foreach (var run in label.Inlines.OfType<Run>().Where(r => In(r.Text)).ToList())
            {
                if (label.Inlines.Count == 1 && AutomationProperties.GetName(label).Length == 0) AutomationProperties.SetName(label, run.Text);
                var span = new Span();
                foreach (var property in new[] { TextElement.ForegroundProperty, TextElement.FontWeightProperty, TextElement.FontStyleProperty, TextElement.FontSizeProperty })
                    if (run.ReadLocalValue(property) != DependencyProperty.UnsetValue) span.SetValue(property, run.GetValue(property));
                span.Inlines.AddRange(Pieces(run.Text));
                label.Inlines.InsertBefore(run, span);
                label.Inlines.Remove(run);
            }
        }

        // The start of a text that has room in the label, with an ellipsis if it is not all of it.
        static string Fitting(TextBlock label, string text)
        {
            Func<string, double> wide = part =>
            {
                double width = 0;
                foreach (var piece in Pieces(part))
                {
                    var run = piece as Run;
                    if (run == null) { width += label.FontSize * Width; continue; }
                    var probe = new TextBlock { Text = run.Text.Replace(' ', '\u00A0'), FontFamily = label.FontFamily, FontSize = label.FontSize, FontWeight = label.FontWeight, FontStyle = label.FontStyle };
                    probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    width += probe.DesiredSize.Width;
                }
                return width;
            };
            if (wide(text) <= label.ActualWidth + 2) return text;
            // Never cut inside an emoji.
            var ends = Enumerable.Range(0, text.Length).Except(Of(text).Cast<Match>().SelectMany(m => Enumerable.Range(m.Index + 1, m.Length - 1))).ToList();
            int low = 0, high = ends.Count - 1;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (wide(text.Substring(0, ends[middle]) + "…") <= label.ActualWidth) low = middle; else high = middle - 1;
            }
            return text.Substring(0, ends[low]).TrimEnd() + "…";
        }

        // For Ctrl+C and the menu of an answer.
        public static void CopyFrom(RichTextBox box)
        {
            box.CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (s, e) => Copy(box), (s, e) => { e.CanExecute = !box.Selection.IsEmpty; e.Handled = true; }));
        }

        // WPF copies a picture inside a text as a space. While it copies, the emoji are text again.
        static void Copy(RichTextBox box)
        {
            var text = box.Document;
            var views = new List<InlineUIContainer>();
            Find(text, views);
            TextPointer origin = text.ContentStart, from = box.Selection.Start, to = box.Selection.End;
            views.RemoveAll(v => v.ElementEnd.CompareTo(from) <= 0 || v.ElementStart.CompareTo(to) >= 0);
            if (views.Count == 0)
            {
                box.Copy();
                return;
            }
            int start = origin.GetOffsetToPosition(views[0].ElementStart.CompareTo(from) < 0 ? views[0].ElementStart : from),
                last = views.Count - 1, end = origin.GetOffsetToPosition(views[last].ElementEnd.CompareTo(to) > 0 ? views[last].ElementEnd : to), longer = 0;
            var signs = new List<Run>();
            box.BeginChange();
            try
            {
                foreach (var view in views)
                {
                    var sign = new Run(((EmojiView)view.Child).Text);
                    longer += sign.Text.Length + 2 - 3;  // both ends count, and a picture is one more
                    view.SiblingInlines.InsertBefore(view, sign);
                    view.SiblingInlines.Remove(view);
                    signs.Add(sign);
                }
            }
            finally { box.EndChange(); }
            box.Selection.Select(text.ContentStart.GetPositionAtOffset(start), text.ContentStart.GetPositionAtOffset(end + longer));
            try { box.Copy(); }
            finally
            {
                box.BeginChange();
                for (int i = 0; i < signs.Count; i++)
                {
                    signs[i].SiblingInlines.InsertBefore(signs[i], views[i]);
                    signs[i].SiblingInlines.Remove(signs[i]);
                }
                box.EndChange();
                box.Selection.Select(text.ContentStart.GetPositionAtOffset(start), text.ContentStart.GetPositionAtOffset(end));
            }
        }

        static void Find(DependencyObject node, List<InlineUIContainer> views)
        {
            var view = node as InlineUIContainer;
            if (view != null && view.Child is EmojiView) views.Add(view);
            else foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<TextElement>()) Find(child, views);
        }

        public static double Scale(Visual visual)
        {
            var source = PresentationSource.FromVisual(visual);
            return source == null || source.CompositionTarget == null ? 1 : source.CompositionTarget.TransformToDevice.M11;
        }
    }

    // The flags of countries, which the font of Windows shows as two letters. They are small here, so the simple shapes are enough.
    static class Flag
    {
        // On a sheet of 30 by 20. v and h: bands, with their colors and widths. r: x, y, width, height. c: disc. s: star.
        // m: disc without a second one. l: line, with its width. p: any shape.
        static readonly Dictionary<string, string> flags = new Dictionary<string, string>
        {
            { "AM", "h:D90012,0033A0,F2A800" },
            { "AR", "h:74ACDF,FFFFFF,74ACDF c:15,10,2.2,F6B40E" },
            { "AT", "h:ED2939,FFFFFF,ED2939" },
            { "BE", "v:000000,FDDA24,EF3340" },
            { "BG", "h:FFFFFF,00966E,D62612" },
            { "BR", "h:009C3B p:15,2,27,10,15,18,3,10,FFDF00 c:15,10,4.3,002776" },
            { "CA", "v:D80621,FFFFFF*2,D80621 p:15,3.5,16.3,6,18,5.2,17.6,9,19.5,7.6,20.2,9,22,9,20.6,11.6,21,12.4,17.2,14,15.4,13.7,15.4,17,14.6,17,14.6,13.7,12.8,14,9,12.4,9.4,11.6,8,9,9.8,9,10.5,7.6,12.4,9,12,5.2,13.7,6,D80621" },
            { "CH", "h:D52B1E r:12.8,3.8,4.4,12.4,FFFFFF r:8.8,7.8,12.4,4.4,FFFFFF" },
            { "CI", "v:F77F00,FFFFFF,009E60" },
            { "CM", "v:007A5E,CE1126,FCD116 s:15,10,3.6,FCD116" },
            { "CN", "h:EE1C25 s:5.5,5.5,3.4,FFFF00 s:10.5,2,1.2,FFFF00 s:12.5,4.2,1.2,FFFF00 s:12.5,7.2,1.2,FFFF00 s:10.5,9.4,1.2,FFFF00" },
            { "CO", "h:FCD116*2,003893,CE1126" },
            { "CZ", "h:FFFFFF,D7141A p:0,0,15,10,0,20,11457E" },
            { "DE", "h:000000,DD0000,FFCE00" },
            { "DK", "h:C8102E r:9.00,0,3,20,FFFFFF r:0,8.50,30,3,FFFFFF" },
            { "DZ", "v:006233,FFFFFF m:15,10,5,16.3,10,4,D21034 s:17,10,2.4,D21034" },
            { "EE", "h:0072CE,000000,FFFFFF" },
            { "EG", "h:CE1126,FFFFFF,000000 c:15,10,2,C09300" },
            { "ES", "h:AA151B,F1BF00*2,AA151B" },
            { "EU", "h:003399 s:15.0,3.7,1.3,FFCC00 s:18.1,4.5,1.3,FFCC00 s:20.5,6.8,1.3,FFCC00 s:21.3,10.0,1.3,FFCC00 s:20.5,13.1,1.3,FFCC00 s:18.1,15.5,1.3,FFCC00 s:15.0,16.3,1.3,FFCC00 s:11.9,15.5,1.3,FFCC00 s:9.5,13.2,1.3,FFCC00 s:8.7,10.0,1.3,FFCC00 s:9.5,6.8,1.3,FFCC00 s:11.8,4.5,1.3,FFCC00" },
            { "FI", "h:FFFFFF r:8.00,0,5,20,003580 r:0,7.50,30,5,003580" },
            { "FR", "v:0055A4,FFFFFF,EF4135" },
            { "GA", "h:009E60,FCD116,3A75C4" },
            { "GB", "h:012169 l:0,0,30,20,4,FFFFFF l:30,0,0,20,4,FFFFFF l:0,0,30,20,1.4,C8102E l:30,0,0,20,1.4,C8102E l:15,0,15,20,6.4,FFFFFF l:0,10,30,10,6.4,FFFFFF l:15,0,15,20,3.8,C8102E l:0,10,30,10,3.8,C8102E" },
            { "GN", "v:CE1126,FCD116,14B53A" },
            { "GR", "h:0D5EAF,FFFFFF,0D5EAF,FFFFFF,0D5EAF,FFFFFF,0D5EAF,FFFFFF,0D5EAF r:0,0,11.1,11.1,0D5EAF r:4.4,0,2.3,11.1,FFFFFF r:0,4.4,11.1,2.3,FFFFFF" },
            { "HU", "h:CD2A3E,FFFFFF,436F4D" },
            { "ID", "h:CE1126,FFFFFF" },
            { "IE", "v:169B62,FFFFFF,FF883E" },
            { "IL", "h:FFFFFF r:0,2.4,30,2.8,0038B8 r:0,14.8,30,2.8,0038B8 l:15,6.4,18.1,11.8,0.9,0038B8 l:18.1,11.8,11.9,11.8,0.9,0038B8 l:11.9,11.8,15,6.4,0.9,0038B8 l:15,13.6,18.1,8.2,0.9,0038B8 l:18.1,8.2,11.9,8.2,0.9,0038B8 l:11.9,8.2,15,13.6,0.9,0038B8" },
            { "IN", "h:FF9933,FFFFFF,138808 c:15,10,2.8,000080 c:15,10,2.1,FFFFFF c:15,10,0.8,000080" },
            { "IS", "h:02529C r:7.80,0,5.4,20,FFFFFF r:0,7.30,30,5.4,FFFFFF r:9.15,0,2.7,20,DC1E35 r:0,8.65,30,2.7,DC1E35" },
            { "IT", "v:009246,FFFFFF,CE2B37" },
            { "JP", "h:FFFFFF c:15,10,6,BC002D" },
            { "KR", "h:FFFFFF c:15,10,4.8,CD2E3A m:15,10,4.8,15,-5,15,0047A0 l:5,6.5,8,2.5,2.2,000000 l:22,2.5,25,6.5,2.2,000000 l:5,13.5,8,17.5,2.2,000000 l:22,17.5,25,13.5,2.2,000000" },
            { "LT", "h:FDB913,006A44,C1272D" },
            { "LU", "h:ED2939,FFFFFF,00A1DE" },
            { "LV", "h:9E3039*2,FFFFFF,9E3039*2" },
            { "MA", "h:C1272D s:15,10,5.4,006233 s:15,10,2.8,C1272D" },
            { "MC", "h:CE1126,FFFFFF" },
            { "ML", "v:14B53A,FCD116,CE1126" },
            { "MX", "v:006847,FFFFFF,CE1126 c:15,10,2.4,8C6B3F" },
            { "NG", "v:008751,FFFFFF,008751" },
            { "NL", "h:AE1C28,FFFFFF,21468B" },
            { "NO", "h:BA0C2F r:7.80,0,5.4,20,FFFFFF r:0,7.30,30,5.4,FFFFFF r:9.15,0,2.7,20,00205B r:0,8.65,30,2.7,00205B" },
            { "PE", "v:D91023,FFFFFF,D91023" },
            { "PL", "h:FFFFFF,DC143C" },
            { "PS", "h:000000,FFFFFF,007A3D p:0,0,10,10,0,20,CE1126" },
            { "PT", "v:006600*2,FF0000*3 c:12,10,3.8,FFE000 c:12,10,2.4,FF0000 c:12,10,1.3,FFFFFF" },
            { "RO", "v:002B7F,FCD116,CE1126" },
            { "RU", "h:FFFFFF,0039A6,D52B1E" },
            { "SE", "h:006AA7 r:8.50,0,4,20,FECC02 r:0,8.00,30,4,FECC02" },
            { "SN", "v:00853F,FDEF42,E31B23 s:15,10,3.6,00853F" },
            { "TH", "h:A51931,F4F5F8,2D2A4A*2,F4F5F8,A51931" },
            { "TN", "h:E70013 c:15,10,5.6,FFFFFF m:15,10,4,16,10,3.2,E70013 s:16.2,10,2.3,E70013" },
            { "TR", "h:E30A17 m:11,10,5,12.3,10,4,FFFFFF s:17.6,10,2.6,FFFFFF" },
            { "UA", "h:0057B7,FFD700" },
            { "US", "h:B22234,FFFFFF,B22234,FFFFFF,B22234,FFFFFF,B22234,FFFFFF,B22234,FFFFFF,B22234,FFFFFF,B22234 r:0,0,13,10.8,3C3B6E c:1.9,1.8,0.7,FFFFFF c:4.2,1.8,0.7,FFFFFF c:6.5,1.8,0.7,FFFFFF c:8.8,1.8,0.7,FFFFFF c:11.1,1.8,0.7,FFFFFF c:3.0,4.2,0.7,FFFFFF c:5.3,4.2,0.7,FFFFFF c:7.7,4.2,0.7,FFFFFF c:9.9,4.2,0.7,FFFFFF c:1.9,6.6,0.7,FFFFFF c:4.2,6.6,0.7,FFFFFF c:6.5,6.6,0.7,FFFFFF c:8.8,6.6,0.7,FFFFFF c:11.1,6.6,0.7,FFFFFF c:3.0,9.0,0.7,FFFFFF c:5.3,9.0,0.7,FFFFFF c:7.7,9.0,0.7,FFFFFF c:9.9,9.0,0.7,FFFFFF" },
            { "VN", "h:DA251D s:15,10,6.2,FFFF00" },
        };

        // Null for other emoji, and for the countries that are not above.
        public static BitmapSource Draw(string text, int side, double scale)
        {
            string flag;
            if (text.Length != 4 || text[0] != '\uD83C' || text[2] != '\uD83C' || text[1] < '\uDDE6' || text[1] > '\uDDFF' || text[3] < '\uDDE6' || text[3] > '\uDDFF' ||
                !flags.TryGetValue("" + (char)('A' + text[1] - '\uDDE6') + (char)('A' + text[3] - '\uDDE6'), out flag)) return null;
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen())
            {
                double unit = side * 0.88 / 30;
                drawing.PushTransform(new TranslateTransform((side - 30 * unit) / 2, (side - 20 * unit) / 2));
                drawing.PushTransform(new ScaleTransform(unit, unit));
                drawing.PushClip(new RectangleGeometry(new Rect(0, 0, 30, 20), 2.5, 2.5));
                foreach (var shape in flag.Split(' ')) Add(drawing, shape[0], shape.Substring(2).Split(','));
                drawing.Pop();
                drawing.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(110, 128, 128, 128)), 0.9), new Rect(0.45, 0.45, 29.1, 19.1), 2.2, 2.2);  // a white band needs an edge
            }
            var picture = new RenderTargetBitmap(side, side, 96, 96, PixelFormats.Pbgra32);
            picture.Render(visual);
            var pixels = new byte[side * side * 4];
            picture.CopyPixels(pixels, side * 4, 0);
            var result = BitmapSource.Create(side, side, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null, pixels, side * 4);
            result.Freeze();
            return result;
        }

        static void Add(DrawingContext drawing, char kind, string[] parts)
        {
            if (kind == 'v' || kind == 'h')
            {
                var bands = parts.Select(p => p.Split('*')).Select(p => new { Color = p[0], Size = p.Length > 1 ? double.Parse(p[1], CultureInfo.InvariantCulture) : 1 }).ToList();
                double at = 0, unit = (kind == 'v' ? 30 : 20) / bands.Sum(b => b.Size);
                foreach (var band in bands)
                {
                    double size = band.Size * unit, more = band == bands[bands.Count - 1] ? 0 : 0.2;  // no gap between two bands
                    drawing.DrawRectangle(Paint(band.Color), null, kind == 'v' ? new Rect(at, 0, size + more, 20) : new Rect(0, at, 30, size + more));
                    at += size;
                }
                return;
            }
            var color = Paint(parts[parts.Length - 1]);
            var n = parts.Take(parts.Length - 1).Select(p => double.Parse(p, CultureInfo.InvariantCulture)).ToArray();
            if (kind == 'r') drawing.DrawRectangle(color, null, new Rect(n[0], n[1], n[2], n[3]));
            else if (kind == 'c') drawing.DrawEllipse(color, null, new Point(n[0], n[1]), n[2], n[2]);
            else if (kind == 'l') drawing.DrawLine(new Pen(color, n[4]), new Point(n[0], n[1]), new Point(n[2], n[3]));
            else if (kind == 'm') drawing.DrawGeometry(color, null, new CombinedGeometry(GeometryCombineMode.Exclude, new EllipseGeometry(new Point(n[0], n[1]), n[2], n[2]), new EllipseGeometry(new Point(n[3], n[4]), n[5], n[5])));
            else
            {
                var points = kind == 'p' ? Enumerable.Range(0, n.Length / 2).Select(i => new Point(n[2 * i], n[2 * i + 1])).ToList()
                           : Enumerable.Range(0, 10).Select(i => new Point(n[0] + n[2] * (i % 2 == 0 ? 1 : 0.382) * Math.Sin(i * Math.PI / 5), n[1] - n[2] * (i % 2 == 0 ? 1 : 0.382) * Math.Cos(i * Math.PI / 5))).ToList();
                drawing.DrawGeometry(color, null, new PathGeometry(new[] { new PathFigure(points[0], new[] { new PolyLineSegment(points.Skip(1), false) }, true) }));
            }
        }

        static Brush Paint(string color) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString("#" + color)); }
    }

    // One emoji inside a text, as tall as the letters around it.
    sealed class EmojiView : FrameworkElement
    {
        public readonly string Text;

        public EmojiView(string text)
        {
            Text = text;
            AutomationProperties.SetName(this, text);
        }

        protected override Size MeasureOverride(Size room)
        {
            double size = TextElement.GetFontSize(this), foot = size * 1.06;
            if (TextBlock.GetBaselineOffset(this) != foot) TextBlock.SetBaselineOffset(this, foot);
            return new Size(size * Emoji.Width, size * 1.3);
        }

        protected override void OnRender(DrawingContext drawing)
        {
            double size = TextElement.GetFontSize(this), side = size * Emoji.Width;
            var picture = Emoji.Picture(Text, size, Emoji.Scale(this));
            if (picture != null) drawing.DrawImage(picture, new Rect(0, (RenderSize.Height - side) / 2, picture.Width, picture.Height));
        }

        protected override AutomationPeer OnCreateAutomationPeer() { return new FrameworkElementAutomationPeer(this); }
    }

    // A text box holds only text, so the emoji in color go over those that WPF draws.
    sealed class EmojiLayer : Adorner
    {
        const int Most = 20000;  // characters: the log and the long files stay as they are

        struct Sign { public string Text; public Rect Place; public bool Selected; }

        static readonly DependencyProperty LayerProperty = DependencyProperty.RegisterAttached("Layer", typeof(EmojiLayer), typeof(EmojiLayer));

        readonly TextBox box;
        List<Sign> signs = new List<Sign>();
        Brush paper;
        string state;

        EmojiLayer(TextBox box) : base(box)
        {
            this.box = box;
            IsHitTestVisible = false;
        }

        public static void Over(TextBox box)
        {
            var layer = (EmojiLayer)box.GetValue(LayerProperty);
            if (layer != null) layer.state = null;
            if (layer != null || box.Text.Length > Most || !Emoji.In(box.Text)) return;
            var layers = AdornerLayer.GetAdornerLayer(box);
            if (layers == null) return;
            layer = new EmojiLayer(box);
            box.SetValue(LayerProperty, layer);
            layers.Add(layer);
            EventHandler look = (s, e) => layer.Look();
            RoutedEventHandler chosen = (s, e) => layer.Look(), gone = null, back = null;
            back = (s, e) =>
            {
                box.Loaded -= back;
                Over(box);
            };
            gone = (s, e) =>
            {
                box.LayoutUpdated -= look;
                box.SelectionChanged -= chosen;
                box.Unloaded -= gone;
                box.ClearValue(LayerProperty);
                layers.Remove(layer);
                box.Loaded += back;  // another discussion is shown, and this one can return
            };
            box.LayoutUpdated += look;
            box.SelectionChanged += chosen;
            box.Unloaded += gone;
            layer.Look();
        }

        // Finds where the emoji are now. Called after every layout of the window, so it stops as soon as nothing has changed.
        void Look()
        {
            if (box.IsVisible && !box.IsArrangeValid) return;
            var back = Back();
            var now = !box.IsVisible ? "" : string.Join(" ", box.ActualWidth, box.ActualHeight, box.VerticalOffset, box.HorizontalOffset, box.SelectionStart, box.SelectionLength, box.IsKeyboardFocused, box.FontSize, back);
            if (now == state) return;
            state = now;
            paper = back;
            signs = new List<Sign>();
            if (box.IsVisible && box.Text.Length <= Most)
                foreach (Match m in Emoji.Of(box.Text))
                {
                    Rect start = box.GetRectFromCharacterIndex(m.Index), end = box.GetRectFromCharacterIndex(m.Index + m.Length - 1, true);
                    if (start.IsEmpty || end.IsEmpty || end.Top != start.Top || end.Right <= start.Left) continue;
                    signs.Add(new Sign { Text = m.Value, Place = new Rect(start.Left, start.Top, end.Right - start.Left, start.Height),
                                         Selected = m.Index >= box.SelectionStart && m.Index + m.Length <= box.SelectionStart + box.SelectionLength });
                }
            InvalidateVisual();
        }

        // The color behind the text: that of the box, or of what holds it.
        Brush Back()
        {
            for (DependencyObject at = box; at != null; at = VisualTreeHelper.GetParent(at))
            {
                Border border = at as Border;
                Control control = at as Control;
                Panel panel = at as Panel;
                var brush = (border != null ? border.Background : control != null ? control.Background : panel != null ? panel.Background : null) as SolidColorBrush;
                if (brush != null && brush.Color.A == 255) return brush;
            }
            return null;
        }

        protected override void OnRender(DrawingContext drawing)
        {
            if (signs.Count == 0 || paper == null) return;
            double scale = Emoji.Scale(this), side = box.FontSize * Emoji.Width;
            var edge = new Thickness(box.BorderThickness.Left, box.BorderThickness.Top + box.Padding.Top, box.BorderThickness.Right, box.BorderThickness.Bottom + box.Padding.Bottom);
            drawing.PushClip(new RectangleGeometry(new Rect(edge.Left, edge.Top, Math.Max(0, box.ActualWidth - edge.Left - edge.Right), Math.Max(0, box.ActualHeight - edge.Top - edge.Bottom))));
            foreach (var sign in signs)
            {
                var picture = Emoji.Picture(sign.Text, box.FontSize, scale);
                if (picture == null) continue;
                double caret = Math.Min(1.5, sign.Place.Width);  // stays visible before the emoji
                drawing.DrawRectangle(paper, null, new Rect(sign.Place.Left + caret, sign.Place.Top, sign.Place.Width - caret, sign.Place.Height));
                drawing.DrawImage(picture, new Rect(sign.Place.Left + (Math.Min(sign.Place.Width, side) - side) / 2, sign.Place.Top + (sign.Place.Height - side) / 2, picture.Width, picture.Height));
                if (!sign.Selected || !box.IsKeyboardFocusWithin) continue;
                drawing.PushOpacity(box.SelectionOpacity);
                drawing.DrawRectangle(box.SelectionBrush, null, sign.Place);
                drawing.Pop();
            }
            drawing.Pop();
        }
    }
}
