// Shows the drawings that the model writes as SVG code. A hidden browser without Internet turns the code into a picture:
// see Trial.cs. There the drawing is an image, not a page: it runs nothing and opens nothing.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Perlia
{
    sealed class Drawing
    {
        const int Side = 1600;  // pixels of the longest side of the picture

        public byte[] Picture;  // PNG, clear where nothing is drawn
        public string Code;     // the same drawing, as a file of its own

        static readonly SemaphoreSlim one = new SemaphoreSlim(1);  // one browser at a time
        static readonly Dictionary<string, Task<Drawing>> known = new Dictionary<string, Task<Drawing>>();

        // Whether this block of code, perhaps not finished, is a drawing.
        public static bool Starts(string language, List<string> lines)
        {
            if (language.Equals("svg", StringComparison.OrdinalIgnoreCase)) return true;
            return Regex.IsMatch(language, "^(xml|html?)?$", RegexOptions.IgnoreCase) && Regex.IsMatch(string.Join("\n", lines), @"^\s*(<\?xml[^>]*>\s*|<!DOCTYPE[^>]*>\s*|<!--.*?-->\s*)*<svg[\s>]", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        }

        // Null if it is not whole: the answer was stopped.
        public static string In(List<string> lines)
        {
            var text = string.Join("\n", lines);
            int start = text.IndexOf("<svg", StringComparison.OrdinalIgnoreCase), end = text.LastIndexOf("</svg>", StringComparison.OrdinalIgnoreCase);
            return start < 0 || end < start ? null : text.Substring(start, end + 6 - start);
        }

        // Height for a width of 1, as the code says it. The picture itself comes later.
        public static double Shape(string code)
        {
            var box = Regex.Match(code, @"viewBox\s*=\s*[""']\s*[-\d.e]+[\s,]+[-\d.e]+[\s,]+([\d.]+)[\s,]+([\d.]+)", RegexOptions.IgnoreCase);
            if (!box.Success) box = Regex.Match(code, @"^<svg[^>]*?\swidth\s*=\s*[""']([\d.]+)(?:px)?[""'][^>]*?\sheight\s*=\s*[""']([\d.]+)(?:px)?[""']", RegexOptions.IgnoreCase);
            double width, height;
            if (!double.TryParse(box.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out width) || !double.TryParse(box.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out height) || width <= 0 || height <= 0) return 0.75;
            return Math.Max(0.05, Math.Min(20, height / width));
        }

        // Null if it cannot be drawn.
        public static Task<Drawing> Of(string code)
        {
            lock (known)
            {
                Task<Drawing> drawing;
                if (known.TryGetValue(code, out drawing) && !(drawing.IsCompleted && (drawing.IsFaulted || drawing.Result == null))) return drawing;
                if (known.Count >= 40) known.Clear();
                return known[code] = Task.Run(() => Draw(code));
            }
        }

        static async Task<Drawing> Draw(string code)
        {
            await one.WaitAsync().ConfigureAwait(false);
            try
            {
                var drawing = new Drawing();
                var remote = new Remote();
                bool ran = await Trial.Browse(remote, (method, about) => { }, async () =>
                {
                    await Trial.Attach(remote).ConfigureAwait(false);
                    await remote.Do("Emulation.setDeviceMetricsOverride", Trial.With("width", Side, "height", Side, "deviceScaleFactor", 1, "mobile", false)).ConfigureAwait(false);
                    await remote.Do("Emulation.setDefaultBackgroundColorOverride", Trial.With("color", Trial.With("r", 0, "g", 0, "b", 0, "a", 0))).ConfigureAwait(false);
                    var shown = await remote.Do("Runtime.evaluate", Trial.With("expression", "(" + Show + ")(" + Trial.Quote(code) + "," + Side + ")", "returnByValue", true, "awaitPromise", true)).ConfigureAwait(false);
                    var result = Launcher.Get(Launcher.Get(shown, "result"), "value");
                    if (result == null) return;
                    var area = Trial.With("x", 0, "y", 0, "width", Launcher.Get(result, "width"), "height", Launcher.Get(result, "height"), "scale", 1);
                    var picture = Launcher.Get(await remote.Do("Page.captureScreenshot", Trial.With("format", "png", "clip", area)).ConfigureAwait(false), "data") as string;
                    if (picture == null) return;
                    drawing.Picture = Convert.FromBase64String(picture);
                    drawing.Code = (string)Launcher.Get(result, "code");
                }, CancellationToken.None).ConfigureAwait(false);
                return ran && drawing.Picture != null ? drawing : null;
            }
            catch (TimeoutException) { return null; }
            finally { one.Release(); }
        }

        // Puts the drawing alone in the page, as large as asked. The model forgets the namespace, or writes a bare "&": what
        // XML refuses is read as HTML, which accepts it. What would run or call the Internet once the file is saved is removed.
        const string Show = @"async(code,side)=>{
            let s=new DOMParser().parseFromString(code,'image/svg+xml');
            s=s.querySelector('parsererror')?null:s.documentElement;
            if(!(s instanceof SVGSVGElement))s=new DOMParser().parseFromString(code,'text/html').querySelector('svg');
            if(!s)return null;
            const near=t=>t.replace(/@import[^;]*;?/gi,'').replace(/url\(\s*(?!['""]?\s*(#|data:image\/))[^)]*\)/gi,'none');
            for(const e of [s,...s.querySelectorAll('*')]){
                if(/^(script|foreignObject|iframe|object|embed)$/i.test(e.localName)||/href$/i.test(e.getAttribute('attributeName')||'')){e.remove();continue}
                if(e.localName==='style')e.textContent=near(e.textContent);
                for(const a of [...e.attributes]){
                    if(/^on/i.test(a.localName)||/^(href|src)$/i.test(a.localName)&&!/^\s*(#|data:image\/)/i.test(a.value))e.removeAttributeNode(a);
                    else if(/url\(/i.test(a.value))a.value=near(a.value);
                }
            }
            s=document.importNode(s,true);
            const size=n=>{const v=s.getAttribute(n)||'';return /^\s*[\d.]+\s*(px)?\s*$/.test(v)?parseFloat(v):0};
            let w=size('width'),h=size('height'),b=s.viewBox.baseVal;
            if(!b||!(b.width>0&&b.height>0)){
                if(!(w>0&&h>0)){document.body.append(s);const g=s.getBBox();s.remove();if(!(g.width>0&&g.height>0))return null;s.setAttribute('viewBox',[g.x,g.y,g.width,g.height].join(' '));w=g.width;h=g.height}
                else s.setAttribute('viewBox','0 0 '+w+' '+h);
            }else if(!(w>0&&h>0)){w=b.width;h=b.height}
            const k=side/Math.max(w,h),width=Math.max(1,Math.round(w*k)),height=Math.max(1,Math.round(h*k));
            s.setAttribute('width',Math.round(w*100)/100);s.setAttribute('height',Math.round(h*100)/100);
            const text=new XMLSerializer().serializeToString(s);
            s.setAttribute('width',width);s.setAttribute('height',height);
            const i=new Image();
            i.src='data:image/svg+xml;charset=utf-8,'+encodeURIComponent(new XMLSerializer().serializeToString(s));
            try{await i.decode()}catch(e){return null}
            i.style.cssText='position:absolute;left:0;top:0;width:'+width+'px;height:'+height+'px';
            document.body.replaceChildren(i);
            await new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(r)));
            return {code:text,width,height}}";
    }

    sealed partial class Launcher
    {
        // Takes its final size at once: the answer does not move when the picture comes.
        Block DrawingBlock(Chat chat, string language, List<string> lines, bool done)
        {
            var code = done ? Drawing.In(lines) : null;
            if (done && code == null) return CodeBlock(chat, language, lines, done);
            var wait = new TextBlock { Text = done ? Lang.T("Le dessin s’affiche…") : Lang.T("Dessin en cours…"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 14 };
            wait.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            double shape = code == null ? 0.75 : Drawing.Shape(code);
            var image = new Image { Stretch = Stretch.Uniform, Source = new DrawingImage(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 1, shape)))) };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            System.Windows.Automation.AutomationProperties.SetName(image, wait.Text);
            var sheet = new Grid();
            sheet.Children.Add(image);
            sheet.Children.Add(wait);
            var frame = new Border { Child = sheet, CornerRadius = new CornerRadius(8), Padding = new Thickness(10), MaxWidth = 560, MaxHeight = 420, HorizontalAlignment = HorizontalAlignment.Left };
            frame.SetResourceReference(Border.BackgroundProperty, "Code");
            var actions = new WrapPanel { Margin = new Thickness(-9, 2, 0, 0), Visibility = done ? Visibility.Visible : Visibility.Hidden };
            var place = new StackPanel();
            place.Children.Add(frame);
            place.Children.Add(actions);
            var block = new Section { Margin = new Thickness(0, 6, 0, 8) };
            block.Blocks.Add(new BlockUIContainer(place) { Margin = new Thickness(0) });
            if (done) ShowDrawing(chat, code, block, CodeBlock(chat, language.Length > 0 ? language : "svg", lines, true), frame, image, wait, actions);
            return block;
        }

        async void ShowDrawing(Chat chat, string code, Section block, Block source, Border frame, Image image, TextBlock wait, Panel actions)
        {
            var see = AddAction(actions, Lang.T("Voir le code"), Lang.T("Voir le code du dessin"));
            see.Click += (s, e) =>
            {
                bool shown = block.Blocks.Contains(source);
                if (shown) block.Blocks.Remove(source); else block.Blocks.Add(source);
                see.Content = shown ? Lang.T("Voir le code") : Lang.T("Cacher le code");
            };
            var drawing = await Drawing.Of(code);
            var picture = drawing == null ? null : Bitmap(drawing.Picture);
            if (picture == null)
            {
                wait.Text = Lang.T("Ce dessin n’a pas pu être affiché.");
                System.Windows.Automation.AutomationProperties.SetName(image, wait.Text);
                return;
            }
            wait.Visibility = Visibility.Collapsed;
            image.Source = picture;
            System.Windows.Automation.AutomationProperties.SetName(image, Lang.T("Dessin"));
            if (Clear(picture)) frame.Background = Brushes.White;  // made for paper: black lines would not show on a dark window
            else
            {
                frame.Background = null;
                frame.Padding = new Thickness(0);
                frame.MaxWidth -= 20;
                frame.MaxHeight -= 20;
            }
            var png = new Button { Content = Lang.T("Enregistrer l’image"), Style = (Style)window.FindResource("Quiet") };
            var svg = new Button { Content = Lang.T("Enregistrer en SVG"), ToolTip = Lang.T("Pour l’agrandir sans perte ou la modifier dans un logiciel de dessin"), Style = (Style)window.FindResource("Quiet") };
            png.Click += (s, e) => Export(png, chat, ".png", () => drawing.Picture);
            svg.Click += (s, e) => Export(svg, chat, ".svg", () => new System.Text.UTF8Encoding(false).GetBytes(drawing.Code));
            actions.Children.Insert(0, png);
            actions.Children.Insert(1, svg);
        }

        // Whether a picture has no background: nothing is drawn in the middle of one of its sides.
        static bool Clear(BitmapSource picture)
        {
            var pixels = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
            int right = pixels.PixelWidth - 1, bottom = pixels.PixelHeight - 1;
            var pixel = new byte[4];
            foreach (var at in new[] { new Int32Rect(right / 2, 0, 1, 1), new Int32Rect(right / 2, bottom, 1, 1), new Int32Rect(0, bottom / 2, 1, 1), new Int32Rect(right, bottom / 2, 1, 1) })
            {
                pixels.CopyPixels(at, pixel, 4, 0);
                if (pixel[3] < 128) return true;
            }
            return false;
        }

        static BitmapSource Bitmap(byte[] bytes)
        {
            var source = new BitmapImage();
            try
            {
                source.BeginInit();
                source.CacheOption = BitmapCacheOption.OnLoad;
                source.StreamSource = new MemoryStream(bytes);
                source.EndInit();
            }
            catch (NotSupportedException) { return null; }
            catch (FileFormatException) { return null; }
            source.Freeze();
            return source;
        }
    }
}
