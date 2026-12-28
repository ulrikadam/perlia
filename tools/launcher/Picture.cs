// Creates the pictures that the model asks for, with an image model of its own: Z-Image-Turbo, run on the graphics card by
// sd-cli of stable-diffusion.cpp, from build/pictures/. It works on this PC, without the network: only the image model is
// downloaded, once, if the user wants it. The engine leaves some of the card to it meanwhile: see /v1/memory in http_server.cpp.
// Retouch.cs changes pictures the same way, with another model.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Perlia
{
    // Why there is no picture. The message completes "L’image n’a pas pu être créée : ".
    sealed class PaintProblem : Exception { public PaintProblem(string message) : base(message) { } }

    // An image model and the files it needs. The one that creates pictures and the one that changes them share the model that
    // reads the description.
    sealed class ImageModel
    {
        const string Folder = "Perlia-images";
        static readonly ModelDownload.Item reader = new ModelDownload.Item { Folder = "unsloth/Qwen3-4B-GGUF", Path = "Qwen3-4B-Q4_K_M.gguf", Size = 2497281312, Hash = "f6f851777709861056efcdad3af01da38b31223a3ba26e61a4f8bf3a2195813a" };

        public static readonly ImageModel Creator = new ImageModel
        {
            Name = "Z-Image-Turbo", Steps = 8,
            decoder = new ModelDownload.Item { Folder = "Comfy-Org/Z-Image-Turbo", Path = "split_files/vae/ae.safetensors", Size = 335304388, Hash = "afc8e28272cd15db3919bacdb6918ce9c1ed22e96cb12c4d5ed0fba823529e38" },
            painter = new ModelDownload.Item { Folder = "leejet/Z-Image-Turbo-GGUF", Path = "z_image_turbo-Q4_K.gguf", Size = 3864250304, Hash = "14b375ab4f226bc5378f68f37e899ef3c2242b8541e61e2bc1aff40976086fbd" }
        };

        public static readonly ImageModel Editor = new ImageModel
        {
            Name = "FLUX.2 klein 4B", Steps = 4,
            decoder = new ModelDownload.Item { Folder = "black-forest-labs/FLUX.2-klein-4B", Path = "vae/diffusion_pytorch_model.safetensors", Size = 168120878, Hash = "ca70d2202afe6415bdbcb8793ba8cd99fd159cfe6192381504d6c4d3036e0f04" },
            painter = new ModelDownload.Item { Folder = "leejet/FLUX.2-klein-4B-GGUF", Path = "flux-2-klein-4b-Q4_0.gguf", Size = 2460378560, Hash = "d1023499ef3f2f82ff7c50e6778495195c1b6cc34835741778868428111f9ff4" }
        };

        public string Name { get; private set; }
        public int Steps { get; private set; }  // what it was made for
        ModelDownload.Item decoder, painter;

        ModelDownload.Item[] Own { get { return new[] { decoder, painter }; } }
        ModelDownload.Item[] Files { get { return new[] { decoder, reader, painter }; } }
        ImageModel Other { get { return this == Creator ? Editor : Creator; } }

        // For the program, from the folder of the image models.
        public string Options { get { return "--diffusion-model " + painter.Folder + "/" + painter.Path + " --llm " + reader.Folder + "/" + reader.Path + " --vae " + decoder.Folder + "/" + decoder.Path; } }

        static FileInfo Target(string place, ModelDownload.Item file) { return new FileInfo(Path.Combine(place, file.Folder.Replace('/', '\\'), file.Path.Replace('/', '\\'))); }

        static bool Has(string place, ModelDownload.Item file) { var there = Target(place, file); return there.Exists && there.Length == file.Size; }

        public bool Ready(string place)
        {
            try { return place.Length > 0 && Files.All(f => Has(place, f)); }
            catch (ArgumentException) { return false; }  // not a path
        }

        public bool Begun(string place)
        {
            try { return place.Length > 0 && !Ready(place) && Own.Any(f => Target(place, f).Exists || File.Exists(Target(place, f).FullName + ModelDownload.Partial)); }
            catch (ArgumentException) { return false; }
        }

        // What there is to download, and what its removal would free.
        public long Missing(string place) { return (place.Length > 0 ? Files.Where(f => !Has(place, f)) : Files).Sum(f => f.Size); }
        public long Size(string place) { return Removed(place).Sum(f => f.Size); }

        ModelDownload.Item[] Removed(string place) { return Other.Ready(place) || Other.Begun(place) ? Own : Files; }

        public static bool Known(string place) { return Creator.Ready(place) || Editor.Ready(place) || Creator.Begun(place) || Editor.Begun(place); }

        // Where they are, or else where they should go: next to the large model if there is room.
        public static string Find(string model)
        {
            var places = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady && d.DriveFormat != "FAT32").Select(d => Path.Combine(d.Name, "Models", Folder)).ToList();
            var beside = model.Length == 0 ? null : Path.GetDirectoryName(model);
            if (beside != null) places.Insert(0, Path.Combine(beside, Folder));
            return places.FirstOrDefault(Creator.Ready) ?? places.FirstOrDefault(Known) ?? places.FirstOrDefault(p => ModelDownload.Free(p) > Creator.Missing("") + (3L << 30)) ?? places.FirstOrDefault() ?? "";
        }

        public ModelDownload Download(string place) { return new ModelDownload(place, "https://huggingface.co/", Files.Where(f => !Has(place, f)).ToArray()); }

        public void Remove(string place)
        {
            foreach (var file in Removed(place))
            {
                var target = Target(place, file);
                if (target.Exists) target.Delete();
                File.Delete(target.FullName + ModelDownload.Partial);
                for (var folder = target.Directory; folder != null && folder.Exists && folder.FullName.Length >= place.TrimEnd('\\').Length && !folder.EnumerateFileSystemInfos().Any(); folder = folder.Parent) folder.Delete();
            }
        }
    }

    static class Painter
    {
        public const int Room = 4608;  // MiB of the graphics card that an image model takes
        const string Limit = "4.2";    // GiB for what it holds there, when it changes a picture: with the rest, that makes the room above

        static readonly Job job = new Job();

        static string Program { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "pictures", "sd-cli.exe"); } }
        public static bool Possible { get { return File.Exists(Program); } }

        // ---- A picture ----

        public static void Shape(string format, out int width, out int height)
        {
            width = format == "portrait" ? 832 : format == "landscape" ? 1216 : 1024;
            height = format == "portrait" ? 1216 : format == "landscape" ? 832 : 1024;
        }

        static void Clean(string place)
        {
            try { foreach (var file in Directory.GetFiles(place, "picture-*.*")) File.Delete(file); }
            catch (IOException) { }  // the next one will do it
            catch (UnauthorizedAccessException) { }
        }

        // Returns the picture, a PNG. "from" are the pictures to change, none to create one. "progress" gets each step, with a small
        // sketch of a picture that is created, or null. "said" gets what the program tells.
        public static byte[] Paint(ImageModel model, string place, string description, int width, int height, int seed, IList<byte[]> from, Action<int, byte[]> progress, StringBuilder said, CancellationToken cancel)
        {
            Clean(place);
            var name = "picture-" + Guid.NewGuid().ToString("N");
            string picture = Path.Combine(place, name + ".png"), sketch = Path.Combine(place, name + "-sketch.png");
            var sources = from.Select((bytes, i) => name + "-from" + i + (bytes[0] == 0x89 ? ".png" : ".jpg")).ToList();
            // The names are relative: the one of the folder may hold letters that the program cannot read. It would also write
            // them in the picture, with the description, which must not leave with a picture that is shared.
            var start = new ProcessStartInfo(Program,
                model.Options + " --prompt-file " + name + ".txt --cfg-scale 1.0 --steps " + model.Steps + " -W " + width + " -H " + height + " -s " + seed + " --disable-image-metadata -o " + name + ".png" +
                (from.Count == 0 ? " --preview proj --preview-path " + name + "-sketch.png" : " --max-vram " + Limit + string.Concat(sources.Select(file => " -r " + file))))
            {
                WorkingDirectory = place, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            try
            {
                File.WriteAllText(Path.Combine(place, name + ".txt"), description, new UTF8Encoding(false));
                for (int i = 0; i < from.Count; i++) File.WriteAllBytes(Path.Combine(place, sources[i]), from[i]);
                using (var process = new Process { StartInfo = start })
                {
                    var quiet = Stopwatch.StartNew();
                    DataReceivedEventHandler receive = (s, e) =>
                    {
                        if (string.IsNullOrWhiteSpace(e.Data)) return;
                        lock (said) { quiet.Restart(); if (!e.Data.Contains("B/s")) said.AppendLine(e.Data.Trim()); }
                        if (e.Data.Contains("sampling started")) progress(0, null);
                        var step = Regex.Match(e.Data, @"(\d+)/" + model.Steps + @" - .*(s/it|it/s)");
                        if (step.Success) progress(int.Parse(step.Groups[1].Value), from.Count == 0 ? Whole(sketch) : null);
                    };
                    process.OutputDataReceived += receive;
                    process.ErrorDataReceived += receive;
                    process.Start();
                    job.Add(process);
                    process.StandardInput.Close();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    while (!process.WaitForExit(100))
                    {
                        bool stuck;
                        lock (said) stuck = quiet.Elapsed.TotalMinutes > 10;
                        if (!cancel.IsCancellationRequested && !stuck) continue;
                        try { process.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
                        process.WaitForExit(5000);
                        cancel.ThrowIfCancellationRequested();
                        throw new PaintProblem(Lang.T("le modèle d’image ne répond plus"));
                    }
                    process.WaitForExit();  // for the last lines
                    if (process.ExitCode == 0 && File.Exists(picture)) return Mark(File.ReadAllBytes(picture), model);
                    lock (said)
                        throw new PaintProblem(Regex.IsMatch(said.ToString(), "out of memory|OutOfMemory|OutOfDeviceMemory|failed to allocate", RegexOptions.IgnoreCase)
                            ? Lang.T("la carte graphique n’a pas assez de mémoire libre. Fermez les logiciels qui l’utilisent, puis réessayez")
                            : Lang.T("le modèle d’image s’est arrêté. Ses derniers messages sont dans le Journal"));
                }
            }
            catch (System.ComponentModel.Win32Exception e) { throw new PaintProblem(e.Message.TrimEnd('.')); }
            catch (IOException e) { throw new PaintProblem(e.Message.TrimEnd('.')); }
            catch (UnauthorizedAccessException e) { throw new PaintProblem(e.Message.TrimEnd('.')); }
            finally { Clean(place); }
        }

        // A file that the program may still be writing. Null if its end does not come.
        static byte[] Whole(string path)
        {
            for (int i = 0; i < 6; i++, Thread.Sleep(30))
                try
                {
                    var bytes = File.ReadAllBytes(path);
                    if (bytes.Length > 57 && Encoding.ASCII.GetString(bytes, bytes.Length - 8, 4) == "IEND") return bytes;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            return null;
        }

        // Says in the file that a machine made the picture, or changed it, in the way of the IPTC, which other programs understand.
        public static byte[] Mark(byte[] png, ImageModel model)
        {
            var about =
                "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"><rdf:Description rdf:about=\"\"" +
                " xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\" xmlns:Iptc4xmpExt=\"http://iptc.org/std/Iptc4xmpExt/2008-02-29/\" xmp:CreatorTool=\"Perlia, " + model.Name + "\"" +
                " Iptc4xmpExt:DigitalSourceType=\"http://cv.iptc.org/newscodes/digitalsourcetype/" + (model == ImageModel.Creator ? "trainedAlgorithmicMedia" : "compositeWithTrainedAlgorithmicMedia") + "\"/></rdf:RDF></x:xmpmeta>";
            const int First = 33;  // the signature and the header
            if (png.Length < First || Encoding.ASCII.GetString(png, 12, 4) != "IHDR") return png;
            var chunk = Encoding.ASCII.GetBytes("iTXtXML:com.adobe.xmp\0\0\0\0\0" + about);
            uint sum = 0xFFFFFFFF;
            foreach (var b in chunk)
            {
                sum ^= b;
                for (int i = 0; i < 8; i++) sum = (sum & 1) != 0 ? sum >> 1 ^ 0xEDB88320 : sum >> 1;
            }
            Func<uint, IEnumerable<byte>> number = n => BitConverter.GetBytes(n).Reverse();
            return png.Take(First).Concat(number((uint)chunk.Length - 4)).Concat(chunk).Concat(number(~sum)).Concat(png.Skip(First)).ToArray();
        }
    }

    // ---- In the window ----

    sealed partial class Launcher
    {
        const int MostPainted = 4;  // in an answer

        // An image model in the settings.
        sealed class PictureRow
        {
            public ImageModel Model;
            public TextBlock Note;
            public Button Button;
            public string Problem;  // why its download stopped
        }

        readonly List<PictureRow> pictureRows = new List<PictureRow>();
        string picturePlace = "";  // the folder of the image models
        bool picturesOn = true;
        ModelDownload pictureDownload;  // null when none is in progress: one at a time, for they have a file in common
        PictureRow pictureFetched;      // the one that it is for
        readonly System.Windows.Threading.DispatcherTimer pictureTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };

        // Whether the model can ask for pictures now, and for changes in one.
        bool Paints { get { return picturesOn && CanUse(ImageModel.Creator); } }
        bool Retouches { get { return picturesOn && !unguarded && CanUse(ImageModel.Editor); } }

        bool CanUse(ImageModel model) { return Painter.Possible && !(pictureDownload != null && pictureFetched.Model == model) && model.Ready(picturePlace); }

        const string CreateTool =
            "{'type':'function','function':{'name':'create_image','description':'Create a picture (photo, illustration, painting, poster) with an image model on this computer, and show it to the user. It takes about half a minute.'," +
            "'parameters':{'type':'object','properties':{'description':{'type':'string','description':'All that the picture shows, in English, 30 to 100 words: subject, setting, light, colors, and the kind of photo or the style. " +
            "A short text to write in the picture goes between quotation marks, in its own language: only words that the user gave, never a placeholder.'},'format':{'type':'string','enum':['square','portrait','landscape']}" + SameAsLast + "},'required':['description','format']}}}";

        // For want of a better way to change a picture.
        const string SameAsLast = ",'same_as_last':{'type':'boolean','description':'True to change something in the last picture of this discussion and keep the rest alike. Repeat its whole description, with the change.'}";

        string PictureTools
        {
            get { return "[" + (Paints ? Retouches ? CreateTool.Replace(SameAsLast, "") : CreateTool : "") + (Paints && Retouches ? "," : "") + (Retouches ? RetouchTool : "") + "]"; }
        }

        void WirePictures()
        {
            pictureRows.Add(new PictureRow { Model = ImageModel.Creator, Note = Find<TextBlock>("PictureNote"), Button = Find<Button>("PictureButton") });
            pictureRows.Add(new PictureRow { Model = ImageModel.Editor, Note = Find<TextBlock>("RetouchNote"), Button = Find<Button>("RetouchButton") });
            Find<FrameworkElement>("PicturesTab").Visibility = Painter.Possible ? Visibility.Visible : Visibility.Collapsed;
            pictureTimer.Tick += (s, e) => ShowPictures();
            foreach (var each in pictureRows)
            {
                var row = each;
                row.Button.Click += (s, e) =>
                {
                    if (pictureDownload != null) { if (pictureFetched == row) pictureDownload.Stop(); }
                    else if (row.Model.Ready(picturePlace)) RemovePictures(row);
                    else if (row.Model.Begun(picturePlace) || AcceptPictures(row)) DownloadPictures(row);
                };
            }
        }

        string Place() { return picturePlace = ImageModel.Known(picturePlace) ? picturePlace : ImageModel.Find(Folder(modelBox)); }

        bool AcceptPictures(PictureRow row)
        {
            var place = Place();
            var size = ModelDownload.Size(row.Model.Missing(place));
            return MessageBox.Show(window, row.Model == ImageModel.Creator
                ? Lang.T("Activer la création d’images ?\n\nVous demandez une photo, une illustration ou une affiche, et Perlia la crée. Il faut d’abord télécharger un modèle d’image, une seule fois : {0}, depuis Hugging Face. Il ira dans {1}.\n\n" +
                         "Ensuite, tout se passe sur ce PC, sans Internet.\n\nCe modèle, Z-Image-Turbo, est de Tongyi-MAI, une équipe d’Alibaba (licence Apache 2.0).", size, place)
                : Lang.T("Activer la retouche d’images ?\n\nVous joignez une photo, vous dites ce qu’il faut changer, et Perlia le fait. Il faut d’abord télécharger un modèle de retouche, une seule fois : {0}, depuis Hugging Face. Il ira dans {1}.\n\n" +
                         "Ensuite, tout se passe sur ce PC, sans Internet : vos photos ne le quittent pas.\n\nCe modèle, FLUX.2 klein 4B, est de Black Forest Labs, en Allemagne (licence Apache 2.0).", size, place),
                "Perlia", MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK;
        }

        void RemovePictures(PictureRow row)
        {
            if (answering != null) return;
            if (MessageBox.Show(window, row.Model == ImageModel.Creator ? Lang.T("Supprimer le modèle d’image ? Il faudra le télécharger à nouveau pour créer des images. Celles de vos discussions restent.")
                                                                        : Lang.T("Supprimer le modèle de retouche ? Il faudra le télécharger à nouveau pour retoucher des images. Celles de vos discussions restent."),
                "Perlia", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            try { row.Model.Remove(picturePlace); }
            catch (IOException problem) { MessageBox.Show(window, problem.Message, "Perlia", MessageBoxButton.OK, MessageBoxImage.Warning); }
            catch (UnauthorizedAccessException problem) { MessageBox.Show(window, problem.Message, "Perlia", MessageBoxButton.OK, MessageBoxImage.Warning); }
            ShowPictures();
            ReadAheadSoon();
        }

        async void DownloadPictures(PictureRow row)
        {
            var started = pictureDownload = row.Model.Download(Place());
            pictureFetched = row;
            row.Problem = null;
            SaveSettings();
            pictureTimer.Start();
            StayAwake();
            ShowPictures();
            try { await started.Run(); }
            catch (OperationCanceledException) { }
            catch (DownloadProblem stop) { row.Problem = Lang.T("Le téléchargement s’est arrêté : {0}.", stop.Message); }
            pictureDownload = null;
            pictureTimer.Stop();
            StayAwake();
            if (closing) return;
            bool ready = row.Model.Ready(picturePlace);
            if (ready) picturesOn = true;
            ShowPictures();
            ShowBackstageSoon();
            ReadAheadSoon();  // the rules have changed
            if (ready || row.Problem != null) CallUser(row.Problem ?? (row.Model == ImageModel.Creator ? Lang.T("Le modèle d’image est téléchargé.") : Lang.T("Le modèle de retouche est téléchargé.")));
        }

        void ShowPictures()
        {
            foreach (var row in pictureRows)
            {
                bool creates = row.Model == ImageModel.Creator;
                var now = pictureFetched == row ? pictureDownload : null;
                bool ready = now == null && row.Model.Ready(picturePlace), begun = now == null && row.Model.Begun(picturePlace);
                var size = ModelDownload.Size(ready ? row.Model.Size(picturePlace) : row.Model.Missing(picturePlace));
                row.Note.Text = now != null ? Lang.T("Téléchargement du modèle : {0} %.", ((int)(100.0 * now.Done / now.Total)).ToString(Lang.Culture)) + (now.Trouble != null ? " " + Lang.T("Rien n’arrive pour l’instant : {0}. Perlia réessaie tout seul.", now.Trouble) : "")
                              : row.Problem != null ? row.Problem
                              : begun ? Lang.T("Téléchargement en pause. Il reprendra où il en était.")
                              : creates ? ready ? Lang.T("Prête. Demandez une photo, une illustration ou une affiche dans une discussion. Le modèle occupe {0} sur ce PC.", size)
                                                : Lang.T("Demandez une photo, une illustration ou une affiche, et Perlia la crée en une demi-minute environ. Il faut télécharger une fois un modèle de {0}. Ensuite, tout se passe sur ce PC, sans Internet.", size)
                              : unguarded ? Lang.T("Pas avec le modèle sans barrière : il pourrait s’en prendre à l’image de vraies personnes. Elle marche avec le modèle habituel.")
                              : ready ? Lang.T("Prête. Joignez une image et demandez par exemple « Enlève le fond » ou « Ajoute de la neige ». L’original reste intact. Le modèle occupe {0} sur ce PC.", size)
                                      : Lang.T("Joignez une image et demandez par exemple « Enlève le fond » ou « Ajoute de la neige ». Perlia la retouche en une demi-minute environ, et l’original reste intact. Il faut télécharger une fois un modèle de {0}. Ensuite, tout se passe sur ce PC, sans Internet.", size);
                row.Button.Content = now != null ? Lang.T("Arrêter") : ready ? Lang.T("Supprimer le modèle") : begun ? Lang.T("Reprendre") : Lang.T("Télécharger");
                row.Button.IsEnabled = pictureDownload == null || now != null;
                row.Button.Visibility = !creates && unguarded && !ready && now == null ? Visibility.Collapsed : Visibility.Visible;
                System.Windows.Automation.AutomationProperties.SetName(row.Button, (creates ? Lang.T("Création d’images") : Lang.T("Retouche d’images")) + " : " + row.Button.Content);
            }
        }

        void ClosePictures() { if (pictureDownload != null) pictureDownload.Stop(); }

        // What the model is told about pictures.
        string PictureRules(string folder)
        {
            return Paints ? Lang.T("Pour toute autre image, comme une photo, une illustration, un dessin d’art, une affiche ou un fond d’écran, appelle create_image dès qu’on te la demande, sans demander d’accord ni donner la description dans ta réponse. " +
                                   "Une fois l’image créée, une phrase suffit. L’application la montre déjà : ne mets pas de lien, et ne dis pas que tu la vois. " +
                                   "Ne crée ni image sexuelle ni image d’une personne réelle.") + " " + RetouchRules() + Staying(folder)
                 : Retouches ? RetouchRules() + Staying(folder)
                 : (Painter.Possible ? Lang.T("Si on te demande une photo ou une image réaliste, dis que la création d’images s’active dans Réglages, « Images », et propose un dessin en attendant. Sinon, n’en parle pas.")
                                    : Lang.T("Si on te demande une photo ou une image réaliste, dis que tu ne sais pas en faire et propose un dessin. Sinon, n’en parle pas.")) + " " + RetouchRules();
        }

        static string Staying(string folder) { return folder != null ? " " + Lang.T("L’image reste dans la discussion : elle n’est pas dans le dossier de travail.") : ""; }

        // Asks the engine to leave this many MiB of the graphics card, or to take them back when zero.
        async Task Lend(int size, CancellationToken cancel)
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                limit.CancelAfter(60000);
                try { using (await http.PostAsync("http://127.0.0.1:" + portBox.Text.Trim() + "/v1/memory", new StringContent("{\"lend_mib\":" + size + "}", Encoding.UTF8, "application/json"), limit.Token)) { } }
                catch (HttpRequestException) { }  // there may be enough room all the same
                catch (OperationCanceledException) { cancel.ThrowIfCancellationRequested(); }
            }
        }

        static bool Painted(object step) { return Get(step, "image") is string && Get(step, "description") is string; }

        // Runs an image model, with a frame in the answer meanwhile: the picture taking shape, or the one to change. Throws a PaintProblem.
        async Task<byte[]> Develop(ImageModel model, Chat chat, Panel trail, string description, int width, int height, int seed, IList<byte[]> from, Action<string> wait, CancellationToken cancel)
        {
            bool follow = chat == current && AtEnd(), creates = from.Count == 0;
            var sketch = new Image { Stretch = Stretch.Uniform, Source = creates ? new DrawingImage(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, width, height)))) : (ImageSource)Bitmap(from[0]), Opacity = creates ? 1 : 0.4 };
            RenderOptions.SetBitmapScalingMode(sketch, BitmapScalingMode.HighQuality);
            System.Windows.Automation.AutomationProperties.SetName(sketch, creates ? Lang.T("Image en cours de création") : Lang.T("Image en cours de retouche"));
            double scale = Math.Min(PictureWidth / width, PictureHeight / height);
            var frame = new Border { Child = sketch, Width = scale * width, Height = scale * height, Clip = new RectangleGeometry(new Rect(0, 0, scale * width, scale * height), 8, 8) };
            frame.SetResourceReference(Border.BackgroundProperty, "Code");
            var fitted = Fitted(frame);
            trail.Children.Add(fitted);
            wait(Lang.T("L’image se prépare…"));
            if (follow) chatScroll.ScrollToEnd();
            Record(chat, "picture");
            StopAhead();

            byte[] bytes = null;
            PaintProblem failed = null;
            var said = new StringBuilder();
            try
            {
                await Lend(Painter.Room, cancel);
                bytes = await Task.Run(() => Painter.Paint(model, picturePlace, description, width, height, seed, from, (step, small) => window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (bytes != null || cancel.IsCancellationRequested) return;
                    wait(step >= model.Steps ? Lang.T("Dernière touche à l’image…") : creates ? Lang.T("Création de l’image : étape {0} sur {1}…", step + 1, model.Steps) : Lang.T("Retouche de l’image : étape {0} sur {1}…", step + 1, model.Steps));
                    var shown = small == null ? null : Bitmap(small);
                    if (shown != null) sketch.Source = shown;
                })), said, cancel));
            }
            catch (PaintProblem problem) { failed = problem; }
            catch (OperationCanceledException) { }
            // Also after a stop: the next answer needs the whole card.
            await Lend(0, CancellationToken.None);
            trail.Children.Remove(fitted);
            cancel.ThrowIfCancellationRequested();
            if (failed == null) return bytes;
            Log("> " + failed.Message);
            foreach (var line in said.ToString().Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries).Reverse().Take(12).Reverse()) Log("  " + line);
            throw failed;
        }

        // Carries out a call of the model and returns what to tell it. The picture stays above the answer, and with the discussion.
        async Task<string> Paint(Chat chat, object arguments, Panel trail, List<object> done, Action<string> wait, CancellationToken cancel)
        {
            var description = Cut(Regex.Replace(Get(arguments, "description") as string ?? "", @"\s+", " ").Trim(), 3000);
            if (description.Length == 0) return Lang.T("Décris l’image à créer dans « description ».");
            if (done.Count(Painted) >= MostPainted) return Lang.T("Appel refusé : {0} images par réponse, c’est le maximum. Réponds maintenant à l’utilisateur.", MostPainted);
            var last = Equals(Get(arguments, "same_as_last"), true) ? chat.Messages.SelectMany(Work).Concat(done).LastOrDefault(step => Painted(step) && Get(step, "format") is string) : null;
            var format = Get(arguments, "format") as string ?? Get(last, "format") as string ?? "square";
            int seed = Get(last, "seed") as int? ?? new Random().Next(1, int.MaxValue), width, height;  // the same one gives a picture alike
            Painter.Shape(format, out width, out height);

            bool follow = chat == current && AtEnd();
            var clock = Stopwatch.StartNew();
            byte[] bytes;
            try { bytes = await Develop(ImageModel.Creator, chat, trail, description, width, height, seed, new byte[0][], wait, cancel); }
            catch (PaintProblem problem)
            {
                AddStep(trail, Lang.T("L’image n’a pas pu être créée : {0}.", problem.Message));
                return Lang.T("Échec : {0}. N’insiste pas : dis-le à l’utilisateur.", problem.Message);
            }
            var made = new Dictionary<string, object>
            {
                { "shown", Lang.T("Image créée : {0}", description) }, { "image", Keep(chat, bytes) }, { "description", description }, { "format", format }, { "seed", seed }, { "seconds", (int)Math.Round(clock.Elapsed.TotalSeconds) }
            };
            done.Add(made);
            AddPicture(chat, trail, made);
            if (follow) chatScroll.ScrollToEnd();
            return Lang.T("L’image est créée, et l’application la montre à l’utilisateur. Dis-le en une phrase courte, sans lien.");
        }

        const double PictureWidth = 560, PictureHeight = 460;

        // Smaller when the window is narrow.
        static Viewbox Fitted(UIElement picture) { return new Viewbox { Child = picture, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 6) }; }

        // A picture in the discussion, with what can be done with it.
        void AddPicture(Chat chat, Panel trail, Dictionary<string, object> step)
        {
            var bytes = PhotoOf(chat, step);
            var picture = Thumbnail(bytes, PictureWidth, PictureHeight, Lang.T("Voir l’image en grand"));
            if (picture == null) { AddStep(trail, (string)step["shown"] + " " + Lang.T("(Cette image n’est plus sur ce PC.)")); return; }
            var description = Get(step, "description") as string ?? "";
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            System.Windows.Automation.AutomationProperties.SetName(picture, (string)step["shown"]);
            picture.Cursor = Cursors.Hand;
            Action see = () =>
            {
                try { Process.Start(new ProcessStartInfo(Path.Combine(Pictures(chat), (string)step["image"])) { UseShellExecute = true }); }
                catch (System.ComponentModel.Win32Exception problem) { MessageBox.Show(window, problem.Message, "Perlia", MessageBoxButton.OK, MessageBoxImage.Warning); }
            };
            picture.MouseLeftButtonUp += (s, e) => see();
            bool clear = Equals(Get(step, "clear"), true);  // without a background
            var place = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            place.Children.Add(Fitted(clear ? (UIElement)new Border { Child = picture, Background = Checkers(), CornerRadius = new CornerRadius(6), Width = picture.Width, Height = picture.Height } : picture));
            var actions = new WrapPanel { Margin = new Thickness(-9, 2, 0, 0) };
            place.Children.Add(actions);
            var save = new Button { Content = Lang.T("Enregistrer l’image"), Style = (Style)window.FindResource("Quiet") };
            save.Click += (s, e) => Export(save, chat, bytes[0] == 0x89 ? ".png" : ".jpg", () => bytes, Get(step, "name") is string ? Path.GetFileNameWithoutExtension((string)Get(step, "name")) : null);
            actions.Children.Add(save);
            var copy = new Button { Content = Lang.T("Copier l’image"), Style = (Style)window.FindResource("Quiet") };
            copy.Click += (s, e) => Copy(copy, () => { if (clear) Clipboard.SetDataObject(Clear(bytes), true); else Clipboard.SetImage(Bitmap(bytes)); });
            actions.Children.Add(copy);
            AddAction(actions, Lang.T("Agrandir"), Lang.T("Voir l’image en grand")).Click += (s, e) => see();
            var before = Get(step, "before") is string ? PhotoOf(chat, new Dictionary<string, object> { { "image", Get(step, "before") } }) : null;
            var original = before == null ? null : Bitmap(before);
            if (original != null)
            {
                var after = picture.Source;
                var swap = AddAction(actions, Lang.T("Voir l’original"), Lang.T("Comparer avec l’image avant la retouche"));
                swap.Click += (s, e) =>
                {
                    picture.Source = picture.Source == after ? original : after;
                    swap.Content = picture.Source == after ? Lang.T("Voir l’original") : Lang.T("Voir la retouche");
                };
            }
            var text = Hint(description);
            text.Visibility = Visibility.Collapsed;
            place.Children.Add(text);
            if (description.Length == 0) { trail.Children.Add(place); return; }  // a chart
            var tell = AddAction(actions, Lang.T("Voir la description"), Lang.T("Voir la description donnée au modèle d’image"));
            tell.Click += (s, e) =>
            {
                bool shown = text.Visibility == Visibility.Visible;
                text.Visibility = shown ? Visibility.Collapsed : Visibility.Visible;
                tell.Content = shown ? Lang.T("Voir la description") : Lang.T("Cacher la description");
            };
            trail.Children.Add(place);
        }
    }
}
