// Reads the text in pictures: the scanned pages of a PDF file, a photo, a screenshot. Windows draws the page
// and recognises its text: both parts come with it, and nothing leaves this PC.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Perlia
{
    // A picture as the model sees it.
    sealed class Photo
    {
        public byte[] Bytes;  // PNG or JPEG
        public int Width, Height;
        public double Scale;  // of the original
        public string Size;   // of the original, to be shown
        public int Page = -1;  // of its document, counted from 0
        public int Tokens { get { return Width / 32 * (Height / 32); } }
    }

    // How to read the scanned pages of a document or a picture, and how it went.
    sealed class Scan
    {
        public bool Off;               // only what was read before, for a search through many files
        public Action<int, int> Page;  // called before each page, with its rank among those to read and their number
        public CancellationToken Cancel;
        public bool Picture;           // the file is one, and not a document with pages
        public bool Sees;              // the model can be shown the picture itself
        public Photo Image;            // what to show it, if so
        public int Pages;              // read this way
        public int Left;               // above the limit, in a picture with several pages
        public string Lacks;           // the language of the text, if Windows has no good reader for it
        public byte[] Bytes;           // the document, if it has scanned pages
        public bool Mute;              // no text at all was found in it
        public List<int> Scanned = new List<int>();  // its pages worth showing to the model, counted from 0, the most useful first
        public HashSet<int> Doubts = new HashSet<int>();  // its pages where a number has lost its decimals
        public List<Photo> Photos = new List<Photo>();   // pictures of those pages, in the same order
    }

    static class Ocr
    {
        public const int Most = 300;  // pages in a document, about a minute
        const int Cell = 3;           // words in a cell of a table, at most
        const int Least = 4;          // letters: a photo without text sometimes gives one or two
        const double Pixels = 16e6;   // in what is read at once
        const int Long = 6000;        // rows read at once in a picture much higher than wide
        const double Smaller = 0.85, Good = 36, Large = 55;  // the last two are heights of a line, in pixels
        public const string Doubtful = " (?)";

        sealed class Line { public string Text; public double Left, Right, Top, Bottom; public int Words, Region; }

        sealed class Known { public string Key; public long Length; public Dictionary<int, string> Pages; public Dictionary<int, BitmapRotation> Turns; public Dictionary<int, double> Lines; public int Left; public string Lacks; }

        // What the pages before told about the next one.
        sealed class Habit { public OcrEngine Reader = Reader(Lang.Code); public BitmapRotation Turn = BitmapRotation.None; public double Line; public Dictionary<int, BitmapRotation> Turns = new Dictionary<int, BitmapRotation>(); public Dictionary<int, double> Lines = new Dictionary<int, double>(); public int Left; public string Lacks; }

        // The last documents, because the model reads a long file in several calls.
        static readonly List<Known> known = new List<Known>();

        // Words found all the time in one language and not in the others.
        static readonly Dictionary<string, string> common = new Dictionary<string, string>
        {
            { "fr", "le la les des est une pour dans vous nous et du" }, { "en", "the and of to that with you this will is" },
            { "nl", "het een van niet voor wij met uw zijn aan bij" }, { "de", "der die und das nicht ist mit den für wir" },
            { "es", "el los las una por para con del su" }
        };

        // Whether a file of this size was read. Tells a search through many photos which ones are worth opening.
        public static bool Met(long length) { lock (known) return known.Any(k => k.Length == length); }

        // Returns the text of the wanted pages of a PDF file, counted from 0, or of a picture if none is given.
        // A page without any text is missing, and so are those above the limit.
        public static Dictionary<int, string> Read(byte[] bytes, List<int> wanted, Scan scan)
        {
            var key = Key(bytes);
            Known found;
            lock (known) found = known.FirstOrDefault(k => k.Key == key);
            if (found == null)
            {
                if (scan.Off) return new Dictionary<int, string>();
                found = new Known { Key = key, Length = bytes.Length };
                try
                {
                    var habit = new Habit();
                    found.Pages = wanted == null ? Pictures(bytes, scan, habit) : Pages(bytes, wanted.Take(Most).ToList(), scan, habit);
                    found.Turns = habit.Turns;
                    found.Lines = habit.Lines;
                    found.Left = habit.Left;
                    found.Lacks = habit.Lacks;
                }
                catch (Exception e)
                {
                    // Some editions of Windows come without these parts.
                    if (e is FileProblem || e is OperationCanceledException) throw;
                    throw new FileProblem(Lang.T("ce Windows ne sait pas reconnaître le texte d’une image"));
                }
                lock (known)
                {
                    known.Add(found);
                    if (known.Count > 10) known.RemoveAt(0);
                }
            }
            scan.Pages = found.Pages.Count;
            scan.Left = found.Left;
            scan.Lacks = found.Lacks;
            return found.Pages;
        }

        static string Key(byte[] bytes)
        {
            using (var hash = System.Security.Cryptography.SHA256.Create()) return Convert.ToBase64String(hash.ComputeHash(bytes)) + Lang.Code;
        }

        // The usual bridge from these calls to tasks needs the Windows SDK to compile.
        internal static T Wait<T>(IAsyncOperation<T> call)
        {
            using (var done = new ManualResetEventSlim())
            {
                call.Completed = (c, s) => done.Set();
                done.Wait();
                try { return call.GetResults(); }
                finally { Marshal.ReleaseComObject(call); }
            }
        }

        static void Wait(IAsyncAction call)
        {
            using (var done = new ManualResetEventSlim())
            {
                call.Completed = (c, s) => done.Set();
                done.Wait();
                try { call.GetResults(); }
                finally { Marshal.ReleaseComObject(call); }
            }
        }

        static void Fill(IRandomAccessStream file, byte[] bytes)
        {
            using (var writer = new DataWriter(file))
            {
                writer.WriteBytes(bytes);
                Wait(writer.StoreAsync());
                writer.DetachStream();
            }
            file.Seek(0);
        }

        static Dictionary<int, string> Pages(byte[] bytes, List<int> wanted, Scan scan, Habit habit)
        {
            var pages = new Dictionary<int, string>();
            using (var file = new InMemoryRandomAccessStream())
            {
                Fill(file, bytes);
                PdfDocument document = null;
                double zoom = 0;
                for (int i = 0; i < wanted.Count; i++)
                {
                    scan.Cancel.ThrowIfCancellationRequested();
                    if (scan.Page != null) scan.Page(i + 1, wanted.Count);
                    if (i % 20 == 0)
                    {
                        // Windows keeps what it drew for as long as the document is open, and the collector does not see that memory.
                        document = null;
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                        file.Seek(0);
                        document = Wait(PdfDocument.LoadFromStreamAsync(file));
                    }
                    if (wanted[i] >= document.PageCount) break;
                    using (var image = new InMemoryRandomAccessStream())
                    {
                        try
                        {
                            if (zoom == 0) zoom = Zoom(document, (uint)wanted[i]);
                            Draw(document, (uint)wanted[i], image, zoom);
                        }
                        catch (Exception) { continue; }  // a damaged page
                        var text = TextOf(image, habit);
                        habit.Turns[wanted[i]] = habit.Turn;
                        habit.Lines[wanted[i]] = habit.Line;
                        if (text.Any(char.IsLetterOrDigit)) pages[wanted[i]] = text;
                    }
                }
            }
            return pages;
        }

        // A fax or a scanned document in one TIFF file has several pages. The other formats have one picture, or one that moves.
        static Dictionary<int, string> Pictures(byte[] bytes, Scan scan, Habit habit)
        {
            var pages = new Dictionary<int, string>();
            using (var file = new InMemoryRandomAccessStream())
            {
                Fill(file, bytes);
                BitmapDecoder decoder;
                try { decoder = Wait(BitmapDecoder.CreateAsync(file)); }
                catch (Exception) { throw new FileProblem(Lang.T("Windows ne sait pas ouvrir cette image. Enregistrez-la en JPG ou en PNG")); }
                int count = decoder.DecoderInformation.CodecId == BitmapDecoder.TiffDecoderId ? (int)Math.Min(decoder.FrameCount, Most) : 1;
                if (count == Most) habit.Left = (int)decoder.FrameCount - Most;
                for (int i = 0; i < count; i++)
                {
                    scan.Cancel.ThrowIfCancellationRequested();
                    if (scan.Page != null) scan.Page(i + 1, count);
                    var text = new StringBuilder();
                    try
                    {
                        var frame = Wait(decoder.GetFrameAsync((uint)i));
                        for (uint row = 0; row < frame.PixelHeight; )
                            using (var image = new InMemoryRandomAccessStream())
                            {
                                scan.Cancel.ThrowIfCancellationRequested();
                                row = Develop(frame, image, row);
                                text.Append(TextOf(image, habit)).Append('\n');
                            }
                    }
                    catch (Exception e)
                    {
                        if (e is FileProblem || e is OperationCanceledException) throw;
                        if (count == 1 && text.Length == 0) throw new FileProblem(Lang.T("Windows ne sait pas ouvrir cette image. Enregistrez-la en JPG ou en PNG"));
                    }
                    habit.Turns[i] = habit.Turn;
                    if (text.ToString().Count(char.IsLetterOrDigit) >= Least) pages[i] = text.ToString().Trim();
                }
            }
            return pages;
        }

        // A picture for the model. Null for a document of several pages, or a strip that would show nothing.
        public static Photo Show(byte[] bytes, int least = 64 << 10, int largest = 2 << 20)
        {
            using (var file = new InMemoryRandomAccessStream())
            {
                Fill(file, bytes);
                BitmapFrame frame;
                try
                {
                    var decoder = Wait(BitmapDecoder.CreateAsync(file));
                    if (decoder.DecoderInformation.CodecId == BitmapDecoder.TiffDecoderId && decoder.FrameCount > 1) return null;
                    frame = Wait(decoder.GetFrameAsync(0));
                }
                catch (Exception) { throw new FileProblem(Lang.T("Windows ne sait pas ouvrir cette image. Enregistrez-la en JPG ou en PNG")); }
                return Reduce(frame, BitmapRotation.None, false, least, largest);
            }
        }

        // Takes pictures of scanned pages, "most" of them at most, in the order given and the right way up. Pages that show
        // almost nothing are left out, and so are plans whose letters would be too small to read.
        public static void Show(Scan scan, IEnumerable<int> wanted, int most)
        {
            const double Readable = 9;  // pixels, the usual height of a line
            var photos = scan.Photos = new List<Photo>();
            var bytes = scan.Bytes;
            scan.Bytes = null;
            if (bytes == null || most < 1) return;
            var key = Key(bytes);
            Known found;
            lock (known) found = known.FirstOrDefault(k => k.Key == key);
            using (var file = new InMemoryRandomAccessStream())
            {
                try
                {
                    Fill(file, bytes);
                    bool tiff = bytes.Length > 3 && (bytes[0] == 'I' && bytes[1] == 'I' || bytes[0] == 'M' && bytes[1] == 'M');
                    var decoder = tiff ? Wait(BitmapDecoder.CreateAsync(file)) : null;
                    var document = tiff ? null : Wait(PdfDocument.LoadFromStreamAsync(file));
                    double zoom = 0;
                    foreach (int page in wanted.ToList())
                    {
                        if (photos.Count >= most) break;
                        scan.Cancel.ThrowIfCancellationRequested();
                        BitmapRotation turn;
                        if (found == null || !found.Turns.TryGetValue(page, out turn)) turn = BitmapRotation.None;
                        Photo photo = null;
                        try
                        {
                            if (tiff) photo = Reduce(Wait(decoder.GetFrameAsync((uint)page)), turn, true);
                            else
                                using (var image = new InMemoryRandomAccessStream())
                                {
                                    if (zoom == 0) zoom = Zoom(document, (uint)page);
                                    Draw(document, (uint)page, image, zoom);
                                    photo = Reduce(Wait(Wait(BitmapDecoder.CreateAsync(image)).GetFrameAsync(0)), turn, true);
                                }
                        }
                        catch (Exception) { }  // a damaged page
                        double line;
                        if (found == null || !found.Lines.TryGetValue(page, out line)) line = 0;
                        if (photo == null || line > 0 && line * photo.Scale < Readable)
                        {
                            scan.Scanned.Remove(page);
                            continue;
                        }
                        photo.Page = page;
                        photos.Add(photo);
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { }  // the text of the pages is still there
            }
            if (photos.Count == 0 && scan.Mute) throw new FileProblem(Lang.T("ce PDF ne contient que des images, et aucun texte n’a pu y être lu"));
        }

        // About two million pixels at most, with sides that the engine takes as they are.
        static Photo Reduce(BitmapFrame frame, BitmapRotation turn, bool page, int least = 64 << 10, int largest = 2 << 20)  // as in the engine
        {
            const double Side = 32;
            double width = frame.PixelWidth, height = frame.PixelHeight;
            if (Math.Max(width, height) > 100 * Math.Min(width, height)) return null;
            Func<double, Func<double, double>, double> fit = (length, round) => Math.Max(1, round(length / Side)) * Side;
            double across = fit(width, Math.Round), down = fit(height, Math.Round);
            if (across * down > largest || across * down < least)
            {
                bool large = across * down > largest;
                double scale = Math.Sqrt((large ? largest : (double)least) / (width * height));
                across = fit(width * scale, large ? (Func<double, double>)Math.Floor : Math.Ceiling);
                down = fit(height * scale, large ? (Func<double, double>)Math.Floor : Math.Ceiling);
            }
            var photo = new Photo { Scale = Math.Sqrt(across * down / (width * height)), Size = width + " × " + height };
            var pixels = Raw(frame, new BitmapTransform { ScaledWidth = (uint)across, ScaledHeight = (uint)down, Rotation = turn, InterpolationMode = BitmapInterpolationMode.Fant }, out photo.Width, out photo.Height);
            if (page && Blank(pixels)) return null;
            var source = System.Windows.Media.Imaging.BitmapSource.Create(photo.Width, photo.Height, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, pixels, 4 * photo.Width);
            photo.Bytes = Encode(new System.Windows.Media.Imaging.PngBitmapEncoder(), source);
            // Screenshots stay sharp. Photos would be several times larger that way.
            if (photo.Bytes.Length > 1 << 20) photo.Bytes = Encode(new System.Windows.Media.Imaging.JpegBitmapEncoder { QualityLevel = 92 }, source);
            return photo;
        }

        // Whether a page has less on it than two or three words.
        static bool Blank(byte[] pixels)
        {
            const int Contrast = 48;
            const double Ink = 0.0005;
            var shades = new int[256];
            for (int i = 0; i < pixels.Length; i += 4) shades[(pixels[i] + 2 * pixels[i + 1] + pixels[i + 2]) / 4]++;
            int count = pixels.Length / 4, paper = 0;
            for (int below = shades[0]; below <= count / 2; below += shades[++paper]) { }
            return shades.Where((n, shade) => Math.Abs(shade - paper) > Contrast).Sum() < Ink * count;
        }

        static byte[] Encode(System.Windows.Media.Imaging.BitmapEncoder encoder, System.Windows.Media.Imaging.BitmapSource source)
        {
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(source));
            using (var file = new System.IO.MemoryStream())
            {
                encoder.Save(file);
                return file.ToArray();
            }
        }

        // The right way up, without transparent parts. Four bytes each: blue, green, red and one that means nothing.
        static byte[] Raw(BitmapFrame frame, BitmapTransform change, out int width, out int height)
        {
            using (var bitmap = Wait(frame.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, change, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb)))
            {
                width = bitmap.PixelWidth;
                height = bitmap.PixelHeight;
                var pixels = new byte[4 * width * height];
                var buffer = new Windows.Storage.Streams.Buffer((uint)pixels.Length);
                bitmap.CopyToBuffer(buffer);
                using (var from = DataReader.FromBuffer(buffer)) from.ReadBytes(pixels);
                Flatten(pixels);
                return pixels;
            }
        }

        // Copies a picture the right way up, without transparent parts and not too large. One much higher than wide, such as
        // the capture of a whole web page, is taken in parts, from the given row. Returns the first row of the next part.
        static uint Develop(BitmapFrame frame, IRandomAccessStream image, uint row)
        {
            double width = frame.PixelWidth, height = frame.PixelHeight, scale = Math.Min(1, Math.Min(Math.Sqrt(Pixels / width / height), OcrEngine.MaxImageDimension / Math.Max(width, height)));
            var change = new BitmapTransform { ScaledWidth = (uint)Math.Max(1, width * scale), ScaledHeight = (uint)Math.Max(1, height * scale), InterpolationMode = BitmapInterpolationMode.Fant };
            uint next = frame.PixelHeight;
            if (scale < 1 && height > 3 * width)
            {
                next = (uint)Math.Min(height, row + Math.Max(1, Math.Min(Long, Pixels / width)));
                change = new BitmapTransform { ScaledWidth = frame.PixelWidth, ScaledHeight = frame.PixelHeight, Bounds = new BitmapBounds { Y = row, Width = frame.PixelWidth, Height = next - row } };
            }
            int columns, rows;
            var pixels = Raw(frame, change, out columns, out rows);
            if (next < frame.PixelHeight)
            {
                rows = Gap(pixels, 4 * columns, rows);
                next = row + (uint)rows;
                Array.Resize(ref pixels, 4 * columns * rows);
            }
            var encoder = Wait(BitmapEncoder.CreateAsync(BitmapEncoder.BmpEncoderId, image));
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)columns, (uint)rows, 96, 96, pixels);
            Wait(encoder.FlushAsync());
            Marshal.ReleaseComObject(encoder);
            return next;
        }

        // Where to cut a picture without going through a line of text: a few rows alike, as near to the end as possible.
        static int Gap(byte[] pixels, int stride, int rows)
        {
            const int Enough = 5, Near = 16;
            for (int row = rows - 1, alike = 0; row > rows / 2; row--)
            {
                int at = row * stride, end = at + stride;
                while (at < end && Math.Abs(pixels[at] - pixels[at - stride]) < Near) at++;
                alike = at == end ? alike + 1 : 0;
                if (alike == Enough) return row + Enough / 2;
            }
            return rows;
        }

        // Puts what is transparent on white, or on black if the ink is light.
        static void Flatten(byte[] pixels)
        {
            long ink = 0, light = 0;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                ink += pixels[i + 3];
                light += pixels[i + 3] * (pixels[i] + 2 * pixels[i + 1] + pixels[i + 2]) / 4;
            }
            if (ink == 255L * (pixels.Length / 4)) return;
            int paper = light > 160 * ink ? 0 : 255;
            for (int i = 0; i < pixels.Length; i++)
            {
                int alpha = pixels[i | 3];
                if ((i & 3) != 3) pixels[i] = (byte)((pixels[i] * alpha + paper * (255 - alpha)) / 255);
            }
        }

        // The usual height of a line, in pixels.
        static double Height(OcrResult result) { return result.Lines.Count == 0 ? 0 : Rank(Lines(result, 1).Select(l => l.Bottom - l.Top), 2); }

        // How much to enlarge small letters, such as those of a screenshot. Half of the errors go away.
        static double Size(double line, BitmapDecoder decoder)
        {
            const double Small = 24, Most = 3;
            double width = decoder.PixelWidth, height = decoder.PixelHeight;
            return line >= Small ? 1 : Math.Max(1, Math.Min(line == 0 ? Most : Math.Min(Most, Good / line), Math.Min(Math.Sqrt(Pixels / width / height), OcrEngine.MaxImageDimension / Math.Max(width, height))));
        }

        static string TextOf(IRandomAccessStream image, Habit habit)
        {
            var decoder = Wait(BitmapDecoder.CreateAsync(image));
            var result = Upright(decoder, habit.Reader, ref habit.Turn);
            double line = habit.Line = Height(result), size = Size(line, decoder);
            if (size > 1) result = Recognise(decoder, habit.Reader, habit.Turn, size);
            var guess = Guess(result.Text);
            if (guess != null)
            {
                var better = Reader(guess);
                var language = better.RecognizerLanguage.LanguageTag;
                if (language != habit.Reader.RecognizerLanguage.LanguageTag)
                {
                    habit.Reader = better;
                    result = Recognise(decoder, better, habit.Turn, size);
                }
                // The English reader knows the letters of German and Dutch.
                if (!Speaks(language, guess) && !(Speaks(language, "en") && (guess == "de" || guess == "nl"))) habit.Lacks = Lang.Names[Array.IndexOf(Lang.Codes, guess)];
            }
            var lines = Lines(result, size);
            // One number in thirty loses its decimals or is not seen. A second reading, smaller, finds two thirds of them.
            double less = line > Large ? Good / line : size * Smaller;
            if (lines.Count(l => l.Words <= Cell && l.Text.Any(char.IsDigit)) > 3) Complete(lines, Lines(Recognise(decoder, habit.Reader, habit.Turn, less), less));
            Doubt(lines);
            Marshal.ReleaseComObject(decoder);
            return Layout(lines);
        }

        static bool Speaks(string tag, string code) { return tag.StartsWith(code, StringComparison.OrdinalIgnoreCase); }

        // Windows has a reader for each language installed in it.
        static OcrEngine Reader(string code)
        {
            var languages = OcrEngine.AvailableRecognizerLanguages;
            var language = languages.FirstOrDefault(l => Speaks(l.LanguageTag, code)) ?? languages.FirstOrDefault(l => Speaks(l.LanguageTag, "en")) ?? languages.FirstOrDefault();
            var reader = language == null ? null : OcrEngine.TryCreateFromLanguage(language);
            if (reader == null) throw new FileProblem(Lang.T("Windows n’a pas de quoi reconnaître le texte d’une image. Ajoutez votre langue dans les Paramètres de Windows, « Heure et langue », « Langue et région »"));
            return reader;
        }

        static string Guess(string text)
        {
            var words = Regex.Matches(text.ToLowerInvariant(), @"\p{L}+").Cast<Match>().Select(m => m.Value).ToList();
            var best = common.Select(c => new { c.Key, Count = words.Count(c.Value.Split(' ').Contains) }).OrderByDescending(c => c.Count).First();
            return best.Count < 4 ? null : best.Key;
        }

        // About 220 dots per inch, the least that small print needs. More takes longer and reads no better.
        static void Draw(PdfDocument document, uint index, IRandomAccessStream image, double zoom)
        {
            const double Short = 1840, Sharpness = 2.32;
            using (var page = document.GetPage(index))
            {
                double width = Math.Max(1, page.Size.Width), height = Math.Max(1, page.Size.Height), least = Math.Min(width, height);
                double scale = Math.Max(Sharpness, Math.Min(6, Short / least));
                scale = Math.Min(Math.Min(scale, Math.Sqrt(Pixels / width / height)), OcrEngine.MaxImageDimension / Math.Max(width, height));
                Render(page, image, width * scale / zoom, height * scale / zoom);
            }
        }

        static void Render(PdfPage page, IRandomAccessStream image, double width, double height)
        {
            Wait(page.RenderToStreamAsync(image, new PdfPageRenderOptions { DestinationWidth = (uint)Math.Max(1, width), DestinationHeight = (uint)Math.Max(1, height), BitmapEncoderId = BitmapEncoder.BmpEncoderId }));
        }

        // Windows draws larger than asked when the screen is set to show things larger: 1.4 times at 150 %.
        static double Zoom(PdfDocument document, uint index)
        {
            const int Asked = 100;
            using (var page = document.GetPage(index))
            using (var image = new InMemoryRandomAccessStream())
            {
                Render(page, image, Asked, Asked);
                return Math.Max(1, Wait(BitmapDecoder.CreateAsync(image)).PixelWidth / (double)Asked);
            }
        }

        static OcrResult Recognise(BitmapDecoder decoder, OcrEngine reader, BitmapRotation turn, double size = 1)
        {
            var change = new BitmapTransform { Rotation = turn, ScaledWidth = (uint)Math.Max(1, decoder.PixelWidth * size), ScaledHeight = (uint)Math.Max(1, decoder.PixelHeight * size), InterpolationMode = BitmapInterpolationMode.Fant };
            using (var bitmap = Wait(decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, change, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage)))
                return Wait(reader.RecognizeAsync(bitmap));
        }

        // The letters in what looks like words, and the share of the page they make.
        static int Letters(OcrResult result, out double share)
        {
            var words = result.Lines.SelectMany(l => l.Words).Select(w => w.Text).ToList();
            int good = words.Select(w => Regex.Replace(w, @"^\p{P}+|\p{P}+$", "")).Where(w => Regex.IsMatch(w, @"^\p{L}?\p{Ll}{2,}$")).Sum(w => w.Length);
            share = good / Math.Max(1.0, words.Sum(w => w.Length));
            return good;
        }

        // A page scanned on its side or upside down gives almost no words: 0.4 of it at most, against 0.8.
        // The pages of a document are often turned in the same way.
        static OcrResult Upright(BitmapDecoder decoder, OcrEngine reader, ref BitmapRotation turn)
        {
            double share;
            var first = turn;
            var best = Recognise(decoder, reader, first);
            double most = 1.5 * Letters(best, out share);
            if (share >= 0.6) return best;
            foreach (var other in new[] { BitmapRotation.None, BitmapRotation.Clockwise90Degrees, BitmapRotation.Clockwise180Degrees, BitmapRotation.Clockwise270Degrees })
            {
                if (other == first) continue;
                var result = Recognise(decoder, reader, other);
                int letters = Letters(result, out share);
                if (letters <= most) continue;
                most = letters;
                best = result;
                turn = other;
            }
            return best;
        }

        static double Rank(IEnumerable<double> values, int share)
        {
            var sorted = values.OrderBy(v => v).ToList();
            return sorted[sorted.Count / share];
        }

        static List<Line> Lines(OcrResult result, double size)
        {
            var lines = new List<Line>();
            foreach (var each in result.Lines)
            {
                var places = each.Words.Select(w => w.BoundingRect).ToList();
                lines.Add(new Line { Text = Price(each.Text), Words = places.Count, Left = places.Min(p => p.Left) / size, Right = places.Max(p => p.Right) / size, Top = places.Min(p => p.Top) / size, Bottom = places.Max(p => p.Bottom) / size });
            }
            return lines;
        }

        // A price alone in its cell is often cut after the comma, and its ones taken for letters.
        static string Price(string text)
        {
            return Regex.IsMatch(text, @"^[\dIl][\dIlO ]*[.,] ?\d\d( ?[€$£%])?$") ? Regex.Replace(text, @" ?([.,]) ?", "$1").Replace('I', '1').Replace('l', '1').Replace('O', '0') : text;
        }

        // Adds the figures that only the second reading has.
        static void Complete(List<Line> lines, List<Line> second)
        {
            foreach (var other in second.Where(l => l.Text.Any(char.IsDigit)))
            {
                double middle = (other.Top + other.Bottom) / 2;
                var same = lines.Where(l => l.Top < middle && middle < l.Bottom && l.Left < other.Right && other.Left < l.Right).ToList();
                if (same.Count == 0) lines.Add(other);
                else if (same.Count == 1 && other.Text.Length > same[0].Text.Length && other.Text.Replace(" ", "").StartsWith(same[0].Text.Replace(" ", ""), StringComparison.Ordinal))
                {
                    same[0].Text = other.Text;
                    same[0].Right = Math.Max(same[0].Right, other.Right);
                }
            }
        }

        // Some decimals stay unseen, however often the page is read. In a column of prices, a number without any shows it.
        static void Doubt(List<Line> lines)
        {
            var numbers = lines.Where(l => Regex.IsMatch(l.Text, @"^\d[\d .,]*\d?( ?[€$£%])?$")).ToList();
            var cut = numbers.Where(l => !Priced(l) && numbers.Count(o => o.Left < l.Right && l.Left < o.Right && Priced(o)) >= 2 * Math.Max(1, numbers.Count(o => o.Left < l.Right && l.Left < o.Right && !Priced(o)))).ToList();
            foreach (var line in cut) line.Text += Doubtful;
        }

        static bool Priced(Line line) { return Regex.IsMatch(line.Text, @"[.,] ?\d\d( ?[€$£%])?$"); }

        // Windows reads a page column by column. That is right for an article, but it takes the rows of a table apart.
        static string Layout(List<Line> lines)
        {
            // A block is a run of lines one below the other. Blocks side by side are a table if one of them has cells.
            var blocks = new List<List<Line>>();
            Line before = null;
            foreach (var line in lines)
            {
                if (before == null || line.Top < before.Top + (before.Bottom - before.Top) / 2 || line.Left > before.Right || line.Right < before.Left) blocks.Add(new List<Line>());
                line.Region = blocks.Count - 1;
                blocks[line.Region].Add(before = line);
            }
            var narrow = blocks.Select(b => Rank(b.Select(l => (double)l.Words), 2) <= Cell).ToList();
            for (int a = 0; a < blocks.Count; a++)
                for (int b = a + 1; b < blocks.Count; b++)
                {
                    int from = blocks[b][0].Region, to = blocks[a][0].Region;
                    if (from == to || !narrow[a] && !narrow[b] || !blocks[a].Any(l => blocks[b].Any(m => Beside(l, m)))) continue;
                    foreach (var line in lines) if (line.Region == from) line.Region = to;
                }
            var text = new StringBuilder();
            foreach (var region in lines.GroupBy(l => l.Region))
            {
                var rows = new List<List<Line>>();
                foreach (var line in region.OrderBy(l => l.Top + l.Bottom))
                {
                    if (rows.Count == 0 || !rows[rows.Count - 1].All(l => Beside(l, line))) rows.Add(new List<Line>());
                    rows[rows.Count - 1].Add(line);
                }
                var steps = rows.Skip(1).Select((r, i) => r[0].Bottom - rows[i][0].Bottom).ToList();
                double usual = steps.Count > 0 ? Rank(steps, 4) : 0;
                if (text.Length > 0) text.Append('\n');
                for (int i = 0; i < rows.Count; i++)
                {
                    if (i > 0 && steps[i - 1] > 1.5 * usual) text.Append('\n');  // a new paragraph
                    text.Append(string.Join(" | ", rows[i].OrderBy(l => l.Left).Select(l => l.Text))).Append('\n');
                }
            }
            // The percent sign is often taken for a fraction, and 10 for two letters.
            return Regex.Replace(Regex.Replace(text.ToString(), @"(?<=\d) ?[0oO]/[0oO](?!\w)", " %"), @"\b[Il1]O(?= ?\d)", "10").Trim();
        }

        static bool Beside(Line a, Line b)
        {
            return Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top) > Math.Min(a.Bottom - a.Top, b.Bottom - b.Top) / 2 && (a.Left > b.Right || b.Left > a.Right);
        }
    }
}
