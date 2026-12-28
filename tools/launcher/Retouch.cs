// Changes a picture that the user gives, or one created in the discussion: adds or removes something, another season, another
// color, no background. The image model is FLUX.2 klein 4B, run like the one of Picture.cs. The file of the user is never written.
// The model without guardrails cannot use this: it would not refuse to harm the people in a photo.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Perlia
{
    // Takes away a background of one color, green or magenta, that the image model has put behind the subject.
    static class Cutout
    {
        const int Band = 3;        // pixels around the subject, where the color of the background shows
        const int Reach = 6;       // how far these look for the colors inside the subject
        const int Plain = 110;     // how much of the color a pixel of the background has, at least
        const double Least = 0.02; // of the picture: less is no background

        // Returns a PNG with a transparent background. Null if there is no such background.
        public static byte[] Take(byte[] png, bool magenta)
        {
            var image = new FormatConvertedBitmap(BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad), PixelFormats.Bgra32, null, 0);
            int width = image.PixelWidth, height = image.PixelHeight, count = width * height;
            var pixels = new byte[4 * count];
            image.CopyPixels(pixels, 4 * width, 0);

            // The color of the background: the most common value of each channel.
            var values = new[] { new int[256], new int[256], new int[256] };
            int plain = 0;
            for (int i = 0; i < count; i++)
            {
                if (Spill(pixels, 4 * i, magenta) < Plain) continue;
                plain++;
                for (int c = 0; c < 3; c++) values[c][pixels[4 * i + c]]++;
            }
            if (plain < Least * count) return null;
            var back = values.Select(v => (double)Middle(v, plain)).ToArray();
            double full = magenta ? Math.Min(back[0], back[2]) - back[1] : back[1] - Math.Max(back[0], back[2]);

            var solid = new double[count];  // 0 where only the background shows
            for (int i = 0; i < count; i++) solid[i] = Math.Max(0, Math.Min(1, 1 - (Spill(pixels, 4 * i, magenta) / full - 0.08) / 0.8));

            // The edge of the subject: it must not keep more of the color than the inside next to it has.
            var edge = new bool[count];
            for (int i = 0; i < count; i++) edge[i] = solid[i] < 0.5;
            Grow(edge, width, height, Band);
            var own = new double[count];
            var known = new bool[count];
            for (int i = 0; i < count; i++)
                if (known[i] = !edge[i] && solid[i] >= 1) own[i] = Excess(pixels[4 * i], pixels[4 * i + 1], pixels[4 * i + 2], magenta);
            Spread(own, known, edge, width, height);

            for (int i = 0; i < count; i++)
            {
                int at = 4 * i;
                double part = solid[i];
                if (part <= 0) { pixels[at] = pixels[at + 1] = pixels[at + 2] = pixels[at + 3] = 0; continue; }
                if (part >= 1 && !edge[i]) continue;
                var color = new double[3];
                for (int c = 0; c < 3; c++) color[c] = Math.Max(0, Math.Min(255, (pixels[at + c] - (1 - part) * back[c]) / part));
                double over = Excess(color[0], color[1], color[2], magenta) - Math.Max(0, known[i] ? own[i] : 0);
                if (over > 0 && magenta) { color[0] -= over; color[2] -= over; }
                else if (over > 0) color[1] -= over;
                for (int c = 0; c < 3; c++) pixels[at + c] = (byte)Math.Max(0, Math.Min(255, Math.Round(color[c])));
                pixels[at + 3] = (byte)Math.Round(255 * part);
            }
            return Png(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, 4 * width));
        }

        // Lays a picture that has no background on one of these colors: magenta if the subject has green parts. Null if it has a background.
        public static byte[] Lay(byte[] file, ref bool magenta)
        {
            var image = new FormatConvertedBitmap(BitmapFrame.Create(new MemoryStream(file), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad), PixelFormats.Bgra32, null, 0);
            int width = image.PixelWidth, height = image.PixelHeight, count = width * height, empty = 0, green = 0;
            var pixels = new byte[4 * count];
            image.CopyPixels(pixels, 4 * width, 0);
            for (int at = 0; at < pixels.Length; at += 4)
                if (pixels[at + 3] < 128) empty++;
                else if (Spill(pixels, at, false) >= Plain / 2) green++;
            if (empty < Least * count) return null;
            magenta |= green > count / 500;
            for (int at = 0; at < pixels.Length; at += 4)
                for (int c = 0, part = pixels[at + 3]; c < 3; c++) pixels[at + c] = (byte)((pixels[at + c] * part + ((c == 1) != magenta ? 255 : 0) * (255 - part)) / 255);
            return Png(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, 4 * width));
        }

        public static byte[] Png(BitmapSource picture)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(picture));
            using (var file = new MemoryStream())
            {
                encoder.Save(file);
                return file.ToArray();
            }
        }

        // How much of the color of the background is in a pixel.
        static int Spill(byte[] p, int at, bool magenta) { return magenta ? Math.Min(p[at], p[at + 2]) - p[at + 1] : p[at + 1] - Math.Max(p[at], p[at + 2]); }

        static double Excess(double blue, double green, double red, bool magenta) { return (magenta ? 1 : -1) * ((blue + red) / 2 - green); }

        static int Middle(int[] values, int count)
        {
            int value = 0;
            for (int below = values[0]; below <= count / 2; below += values[++value]) { }
            return value;
        }

        static void Grow(bool[] marks, int width, int height, int steps)
        {
            for (; steps > 0; steps--)
            {
                var last = (bool[])marks.Clone();
                for (int y = 0; y < height; y++)
                    for (int x = 0, i = y * width; x < width; x++, i++)
                        if (!last[i]) marks[i] = x > 0 && last[i - 1] || x < width - 1 && last[i + 1] || y > 0 && last[i - width] || y < height - 1 && last[i + width];
            }
        }

        // Gives the pixels of the edge the value of the nearest ones that have one.
        static void Spread(double[] values, bool[] known, bool[] edge, int width, int height)
        {
            for (int step = 0; step < Reach; step++)
            {
                var last = (bool[])known.Clone();
                for (int y = 1; y < height - 1; y++)
                    for (int x = 1, i = y * width + 1; x < width - 1; x++, i++)
                    {
                        if (last[i] || !edge[i]) continue;
                        double sum = 0;
                        int near = 0;
                        for (int j = -1; j <= 1; j++)
                            for (int k = i + j * width - 1; k <= i + j * width + 1; k++)
                                if (last[k]) { sum += values[k]; near++; }
                        if (near == 0) continue;
                        values[i] = sum / near;
                        known[i] = true;
                    }
            }
        }
    }

    // ---- In the window ----

    sealed partial class Launcher
    {
        const int LeastRetouched = 3 << 18, MostRetouched = 2 << 20;  // pixels: the image model is not good at small pictures, and slow at large ones
        const int Glance = 1 << 19;                                  // pixels of the result that the model is shown
        const int GlanceCost = LookCost / 4;

        const string RetouchTool =
            "{'type':'function','function':{'name':'edit_image','description':'Change a picture with an image model on this computer, and show the result to the user: add, remove or replace something, change a color, a text, the season, the light, " +
            "the background or the style. The original file stays as it is. It takes about half a minute.'," +
            "'parameters':{'type':'object','properties':{'image':{'type':'string','description':'The picture to change: the name of an attached file, a path in the folder, or \"last\" for the last picture that you created or changed in this discussion. It gives the framing: of two pictures, name here the one with the place.'}," +
            "'change':{'type':'string','description':'In English. To cut out a subject: only its name, 2 to 8 words, never its place or what it sits on, since all that is named stays. Example: The orange cat. " +
            "For any other change, 10 to 60 words: what to change, then what must stay. Example: Add snow on the roofs and on the ground, with snowflakes falling. Keep the house and the framing unchanged. " +
            "A text to write goes between quotation marks, in its own language.'}," +
            "'second_image':{'type':'string','description':'Another picture to take something from, only if the user wants it. The change then says image 1 and image 2. Example: Add the dog of image 2 on the bench of image 1.'}," +
            "'transparent':{'type':'boolean','description':'True for a result with a transparent background: to cut out a subject, or when you change a picture that is already cut out.'}," +
            "'green_subject':{'type':'boolean','description':'With transparent: true if the subject has green parts, such as a plant.'}},'required':['image','change']}}}";

        // What the model is told about it.
        string RetouchRules()
        {
            if (unguarded || !Painter.Possible) return Lang.T("Tu ne peux pas retoucher une image : dis-le si c’est demandé, sans faire un dessin à la place.");
            if (!Retouches) return Lang.T("Tu ne peux pas encore retoucher une image. Si c’est demandé, dis que cela s’active dans Réglages, « Images », sans faire un dessin à la place. Sinon, n’en parle pas.");
            return Lang.T("Pour retoucher une image jointe, du dossier ou déjà créée ici, appelle edit_image dès qu’on te le demande, sans demander d’accord ni donner la consigne dans ta réponse. Ne change que ce qui est demandé. " +
                          "Sur la photo d’une personne réelle, tu peux changer le fond, la lumière, les couleurs ou enlever un objet. Ne change ni son visage ni son corps, ne la déshabille pas, et refuse ce qui l’humilie ou ferait croire à un fait qui n’a pas eu lieu.") +
                   (Computes ? " " + Lang.T("Pour seulement recadrer, tourner, redimensionner ou convertir une image, sers-toi de run_python.") : "") +
                   (Paints ? "" : " " + Lang.T("L’application montre déjà le résultat : ne mets pas de lien."));
        }

        // Where the picture named by the model is. "name" gets a name for people. Throws a FileProblem.
        static string Named(Chat chat, Workspace work, List<object> done, ref string name)
        {
            var asked = (name ?? "").Trim(' ', '\u00A0', '"', '«', '»');
            var attached = Supplies(chat, done).Where(f => Documents.Picture(f.Key)).ToList();
            var made = chat.Messages.SelectMany(Work).Concat(done).LastOrDefault(Painted);
            if (asked.Length > 0 && !asked.Equals("last", StringComparison.OrdinalIgnoreCase))
            {
                var found = attached.FirstOrDefault(f => f.Key.Equals(asked, StringComparison.OrdinalIgnoreCase));
                if (found.Value != null) { name = found.Key; return found.Value; }
                if (work != null) { name = asked; return work.PictureAt(asked); }
                var names = attached.Select(f => Quoted(f.Key)).Concat(made != null ? new[] { "last" } : new string[0]).ToList();
                throw new FileProblem(names.Count > 0 ? Lang.T("aucune image ne s’appelle {0}. Il y a : {1}", Quoted(asked), string.Join(", ", names)) : Lang.T("il n’y a pas d’image dans cette discussion. L’utilisateur doit la joindre avec le bouton « Document »"));
            }
            if (made != null) { name = Lang.T("l’image précédente"); return KeptFile(chat, made); }
            if (attached.Count > 0) { name = attached.Last().Key; return attached.Last().Value; }
            throw new FileProblem(Lang.T("il n’y a pas d’image dans cette discussion. L’utilisateur doit la joindre avec le bouton « Document »"));
        }

        // "laid" gets what the user has, if it is a picture without a background that must stay without one.
        static Photo Source(string path, bool clear, ref bool magenta, out byte[] laid)
        {
            const int Largest = 100 << 20;  // bytes
            try
            {
                if (new FileInfo(path).Length > Largest) throw new FileProblem(Lang.T("cette image est trop grosse"));
                var bytes = File.ReadAllBytes(path);
                byte[] on = null;
                try { if (clear) on = Cutout.Lay(bytes, ref magenta); }
                catch (Exception) { }  // Show says what is wrong with it
                laid = on != null ? bytes : null;
                var photo = Ocr.Show(on ?? bytes, LeastRetouched, MostRetouched);
                if (photo == null) throw new FileProblem(Lang.T("cette image a plusieurs pages, ou elle est trop étroite"));
                return photo;
            }
            catch (UnauthorizedAccessException) { throw new FileProblem(Lang.T("Windows refuse l’accès à ce fichier")); }
            catch (FileNotFoundException) { throw new FileProblem(Lang.T("ce fichier n’existe pas")); }
            catch (DirectoryNotFoundException) { throw new FileProblem(Lang.T("ce fichier n’existe pas")); }
            catch (IOException e) { throw new FileProblem(Workspace.Problem(e)); }
        }

        // Carries out a call of the model and returns what to tell it. "seen" gets the result, for the model to check it, if there is room.
        async Task<string> Retouch(Chat chat, Workspace work, object arguments, Panel trail, List<object> done, List<object> seen, bool room, Action<string> wait, CancellationToken cancel)
        {
            var change = Cut(Regex.Replace(Get(arguments, "change") as string ?? "", @"\s+", " ").Trim(), 3000);
            if (change.Length == 0) return Lang.T("Dis ce qu’il faut changer dans « change ».");
            if (done.Count(Painted) >= MostPainted) return Lang.T("Appel refusé : {0} images par réponse, c’est le maximum. Réponds maintenant à l’utilisateur.", MostPainted);
            bool clear = Equals(Get(arguments, "transparent"), true) || Regex.IsMatch(change, @"(?i)\btransparent background\b|\bbackground (\w+ )?transparent\b"), magenta = Equals(Get(arguments, "green_subject"), true) || Regex.IsMatch(change, @"(?i)\bgreen\b");
            string name = Get(arguments, "image") as string, other = Get(arguments, "second_image") as string;
            var sources = new List<Photo>();
            byte[] laid = null;
            try
            {
                string path = Named(chat, work, done, ref name), second = clear || string.IsNullOrWhiteSpace(other) ? null : Named(chat, work, done, ref other);
                wait(Lang.T("L’image se prépare…"));
                sources.Add(await Task.Run(() => Source(path, clear, ref magenta, out laid)));
                byte[] none;
                if (second != null && second != path) sources.Add(await Task.Run(() => Source(second, false, ref magenta, out none)));
            }
            catch (FileProblem problem) { return Lang.T("Retouche impossible : {0}.", problem.Message); }

            var color = magenta ? "magenta" : "green";
            var screen = "flat, uniform, solid bright " + color + " chroma key background (" + (magenta ? "#FF00FF" : "#00FF00") + ")";
            var told = !clear ? change
                     : laid != null ? Bare(change) + " Keep the " + screen + " exactly as it is, all around the subject, without any shadow, white border or outline."
                     : "Keep only the subject, and remove everything around it, also what it stands on. The background becomes a " + screen + ", without any shadow, floor or gradient. " +
                       "The " + color + " touches the subject directly: no white border, no outline, no sticker effect. " +
                       "Keep the subject exactly unchanged, with the same size, position and colors: its white or plain parts, inside its outline, stay as they are. The subject: " + Subject(change);
            bool follow = chat == current && AtEnd();
            var clock = Stopwatch.StartNew();
            byte[] bytes;
            Photo look = null;
            try
            {
                bytes = await Develop(ImageModel.Editor, chat, trail, told, sources[0].Width, sources[0].Height, new Random().Next(1, int.MaxValue), sources.Select(p => p.Bytes).ToList(), wait, cancel);
                if (clear)
                {
                    var cut = await Task.Run(() => Cutout.Take(bytes, magenta));
                    if (cut == null) throw new PaintProblem(Lang.T("le fond n’a pas pu être séparé du sujet"));
                    bytes = Painter.Mark(cut, ImageModel.Editor);
                }
                if (room)
                {
                    // On white, the model would believe that a white background is still there.
                    var shown = clear ? Cutout.Png(Laid(bytes, Checkers())) : bytes;
                    look = await Task.Run(() => Ocr.Show(shown, 1 << 16, Glance));
                }
            }
            catch (PaintProblem problem)
            {
                AddStep(trail, Lang.T("L’image n’a pas pu être retouchée : {0}.", problem.Message));
                return Lang.T("Échec : {0}. N’insiste pas : dis-le à l’utilisateur.", problem.Message);
            }
            var made = new Dictionary<string, object>
            {
                { "shown", Lang.T("Image retouchée : {0}", change) }, { "image", Keep(chat, bytes) }, { "description", change }, { "source", name }, { "before", Keep(chat, laid ?? sources[0].Bytes) }, { "seconds", (int)Math.Round(clock.Elapsed.TotalSeconds) }
            };
            if (clear) made["clear"] = true;
            done.Add(made);
            AddPicture(chat, trail, made);
            if (follow) chatScroll.ScrollToEnd();
            if (look == null) return Lang.T("L’image est retouchée, et l’application la montre à l’utilisateur. Dis-le en une phrase courte, sans lien.");
            seen.Add(Part(clear ? Lang.T("Le résultat du détourage. Le quadrillage gris et blanc est le fond transparent :") : Lang.T("Le résultat de la retouche :")));
            seen.Add(Part(look.Bytes));
            return Lang.T("L’image est retouchée, et l’application la montre à l’utilisateur. Elle t’est montrée juste après. Si le changement demandé manque ou est raté, recommence une seule fois avec les mêmes images et une consigne plus précise, puis dis franchement ce qui manque. Ne recommence pas pour un détail. Sinon, une phrase courte suffit, sans lien.");
        }

        // The place of the subject is taken out: the image model would keep it.
        static string Subject(string change)
        {
            var left = Bare(Regex.Replace(change, @"(?i)\b(sitting|seated|standing|lying|perched|resting|placed|parked) (on|in|at|by|near|next to|against|under|beside)\b[^,.;]*", ""));
            return left.Length > 3 ? left : change;
        }

        // Without the words about transparency: they make the image model draw a white border around the subject, like a sticker, or false gray squares.
        static string Bare(string change)
        {
            var left = Regex.Replace(change, @"(?i)\bcut(ting)?[ -]?out (?=(everything|all|any|the rest|the background)\b)", "remove ");
            left = Regex.Replace(left, @"(?i)\b(remove|erase|delete) (the )?(whole |entire |original )?background\b|\bcut(ting)?[ -]?outs?\b|\b((and|with|on|onto|to|against|make|making|leaving|keep|keeping|is|becomes?) )*((a|an|the|it) )?((fully|completely|entirely) )?transparent( (background|alpha|png))?\b", "");
            left = Regex.Replace(Regex.Replace(left, @"\s+(?=[,.])|,(?=\s*[,.])", ""), @"(?<=^|[.])[\s,.]+", " ").Trim(' ', ',', '.');
            return left + ".";
        }

        // What the model is told of it in the next questions.
        static string Repainted(object step)
        {
            return Lang.T("(Note de l’application, pour mémoire. Pendant cette réponse, edit_image a retouché {0}, et l’utilisateur voit le résultat. Changement : {1})", Quoted((string)Get(step, "source")), Get(step, "description"));
        }

        // What shows through a picture without a background.
        static Brush Checkers()
        {
            var squares = new GeometryGroup();
            squares.Children.Add(new RectangleGeometry(new Rect(0, 0, 1, 1)));
            squares.Children.Add(new RectangleGeometry(new Rect(1, 1, 1, 1)));
            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 2, 2))));
            drawing.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0xD9, 0xD9, 0xDE)), null, squares));
            var brush = new DrawingBrush(drawing) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 20, 20), ViewportUnits = BrushMappingMode.Absolute };
            brush.Freeze();
            return brush;
        }

        // For the clipboard: many programs only take the picture with a background, the others get it without.
        static DataObject Clear(byte[] png)
        {
            var data = new DataObject();
            data.SetImage(Laid(png, Brushes.White));
            data.SetData("PNG", new MemoryStream(png), false);
            return data;
        }

        static BitmapSource Laid(byte[] png, Brush background)
        {
            var picture = Bitmap(png);
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                var whole = new Rect(0, 0, picture.PixelWidth, picture.PixelHeight);
                context.DrawRectangle(background, null, whole);
                context.DrawImage(picture, whole);
            }
            var flat = new RenderTargetBitmap(picture.PixelWidth, picture.PixelHeight, 96, 96, PixelFormats.Pbgra32);
            flat.Render(visual);
            return flat;
        }
    }
}
