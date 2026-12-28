// The natural voices: Pocket TTS of Kyutai, run on the processor by its own small program, from build/voice/. Each language
// has its model, downloaded once if the user wants it. Voice.cs plays what they say, and uses the voices of Windows for the rest.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace Perlia
{
    // The voice itself failed, not the loudspeakers.
    sealed class NaturalProblem : VoiceProblem { public NaturalProblem(string message) : base(message) { } }

    static class Natural
    {
        public const int Rate = 24000;
        const string Model = "kyutai/pocket-tts-without-voice-cloning", Settings = "perlia.yaml";

        sealed class Speaker { public string Name, Folder; public int Layers; public ModelDownload.Item[] Files; }

        static Speaker Of(string name, string folder, int layers, long model, string modelHash, int voice, string voiceHash, int words, string wordsHash)
        {
            Func<string, long, string, ModelDownload.Item> file = (path, size, hash) => new ModelDownload.Item { Folder = Model, Path = "languages/" + folder + "/" + path, Size = size, Hash = hash };
            return new Speaker
            {
                Name = name, Folder = folder, Layers = layers,
                Files = new[] { file("tokenizer.json", words, wordsHash), file("embeddings/" + name.ToLowerInvariant() + ".safetensors", voice, voiceHash), file("model.safetensors", model, modelHash) }
            };
        }

        // The large models, except in English: Kyutai made the small one better there. The voices are those that Kyutai chose for each language.
        static readonly Dictionary<string, Speaker> speakers = new Dictionary<string, Speaker>
        {
            { "fr", Of("Estelle", "french_24l", 24, 672178676, "f1d2ac7f063b54b08f8fef5a6c10cd38bc10c3768adaab8c56ab7f7d411ac6e4", 30285152, "67e6a77965ff80c91755f29319521069ee3f41e70753afd1a64d7a35b54f48af", 246403, "6211acffe9cb95172f71f0051f18e26ea305b2b32ea00b331ee976551c70887f") },
            { "en", Of("Alba", "english", 6, 219029196, "4c56cbd171c63e8a26ea61f5d48b8a0cd8f3c51f4652c0ab9a19bfcced8c931d", 6244152, "5850f417028fb2bf6de31e5e395e56ee7a21ac0e52ef31aebd4a6a2847d72e9c", 245020, "f498428e1eafee50492f7be13dc9bfafcfc12e508cd0eb1b01c92ecd5d8c6687") },
            { "nl", Of("Daan", "dutch_24l", 24, 672178676, "c1b01fcf28b0a20411db2516ec17f26638444ee078cd9759818417debd473828", 15539512, "1502bb974230c33fbaa3cd0188f7654a227eed02638acc18395bc5522b749274", 245206, "e6f610b98c427641b4ab0e1024dca7843e3d6b620871a14b204932e42c5a1736") },
            { "de", Of("Juergen", "german_24l", 24, 672178676, "78d0155b017a6d1222989af521c60d7df5b4a179fa70ef65ce0379b5a1a59312", 24386904, "d675f5b06f7816bdcd921abf4a4ec5916e30557391372d36747f70852b503f3a", 245966, "2d77849811e3d1b6ae80e5b11b203f57e1847901104d8a0573b34f46f8dddb53") },
            { "es", Of("Lola", "spanish_24l", 24, 672178676, "0e9dcb4dbd3da8a2bd3570e9bd3aeb4f3588164fe357fb19980472457863818f", 21831000, "3faac2398fb97f01c11af3ce45023063b0aa30b7b5569ab724fe57b87f46e43a", 246610, "9ade09bbdc64ab2b59952b90773fa0890b780ece4fd5aef0d36a00c6ad5f0531") }
        };

        [DllImport("kernel32.dll")] static extern bool IsProcessorFeaturePresent(int feature);

        static readonly Job job = new Job();

        static string Program { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "voice", "pocket-tts.exe"); } }
        public static bool Possible { get { const int Avx2 = 40; return File.Exists(Program) && IsProcessorFeaturePresent(Avx2); } }

        // ---- The models ----

        public static string Name(string language) { return language == "de" ? "Jürgen" : speakers[language].Name; }
        public static long Size(string language) { return speakers[language].Files.Sum(f => f.Size); }
        static string Place(string parent, string language) { return Path.Combine(parent, Model.Replace('/', '\\'), "languages", speakers[language].Folder); }
        public static ModelDownload Download(string parent, string language) { return new ModelDownload(parent, "https://huggingface.co/", speakers[language].Files); }
        public static bool Ready(string parent, string language) { return Possible && speakers.ContainsKey(language) && Download(parent, language).Complete; }

        public static void Remove(string parent, string language)
        {
            var settings = Path.Combine(Place(parent, language), Settings);
            for (int left = 10; ; left--)
            {
                try
                {
                    if (File.Exists(settings)) File.Delete(settings);
                    Download(parent, language).Remove();
                    return;
                }
                catch (IOException) { if (left == 0) throw; }  // the program that was speaking takes a moment to end
                catch (UnauthorizedAccessException) { if (left == 0) throw; }
                Thread.Sleep(100);
            }
        }

        // ---- Speaking ----

        // How the model is made. The paths start from its folder, whose full name may hold any letter.
        static string Settled(Speaker speaker)
        {
            return @"weights_path: model.safetensors
weights_path_without_voice_cloning: model.safetensors
" + (speaker.Layers == 6 ? "default_temperature: 0.3\n" : "") + @"flow_lm:
  insert_bos_before_voice: true
  dtype: float32
  flow: { depth: 6, dim: 512 }
  transformer: { d_model: 1024, hidden_scale: 4, max_period: 10000, num_heads: 16, num_layers: " + speaker.Layers + @" }
  lookup_table: { dim: 1024, n_bins: 4000, tokenizer: tokenizers, tokenizer_path: tokenizer.json }
mimi:
  dtype: float32
  sample_rate: 24000
  inner_dim: 32
  outer_dim: 512
  channels: 1
  frame_rate: 12.5
  seanet: { dimension: 512, channels: 1, n_filters: 64, n_residual_layers: 1, ratios: [6, 5, 4], kernel_size: 7, residual_kernel_size: 3, last_kernel_size: 3, dilation_base: 2, pad_mode: constant, compress: 2 }
  transformer: { d_model: 512, num_heads: 8, num_layers: 2, layer_scale: 0.01, context: 250, dim_feedforward: 2048, input_dimension: 512, output_dimensions: [512] }
  quantizer: { dimension: 32, output_dimension: 512 }
";
        }

        // Without the signs that these models never saw. Numbers become words: digits would be read as anything.
        public static string Readable(string text, string language)
        {
            text = Numbers.InWords(text, language);
            text = Regex.Replace(text, @"[""“”„«»¡¿]", "");
            text = Regex.Replace(text, @"\s*[(\[]\s*", ", ");
            text = Regex.Replace(text, @"\s*[)\]]", m => m.Index + m.Length < text.Length && char.IsWhiteSpace(text[m.Index + m.Length]) ? "," : "");
            text = Regex.Replace(text, @"\s*[:;](?=\s|$)|\s+[–—-](?=\s)|[—–]", ",").Replace("…", "...");
            text = Regex.Replace(text, @"\s+(?=[,.!?])", "");
            text = Regex.Replace(text, @"(?:,\s*)+(?=[,.!?])|(?<=[.!?])\s*,|^[\s,]+", "");
            text = Regex.Replace(Regex.Replace(text, @",\s*$", "."), @"(?<!\.)([.!?])\s*\.(?!\.)", "$1");
            return Regex.Replace(text, @"\s+", " ").Trim();
        }

        static double pace = 1.7;  // seconds of speech made in a second by the full model: as on an eight-core processor of 2020, until it is measured
        const double Margin = 1.25;
        const long Room = 4L << 30;  // the full model takes 2 GB while it speaks: the engine needs the memory more

        // Says a text. "heard" gets the samples as they come: one channel of 16 bits.
        public static void Speak(string parent, string language, string text, double speed, Action<byte[]> heard, CancellationToken cancel)
        {
            var speaker = speakers[language];
            var place = Place(parent, language);
            var settings = Path.Combine(place, Settings);
            if (!File.Exists(settings) || File.ReadAllText(settings) != Settled(speaker)) File.WriteAllText(settings, Settled(speaker));
            long free;
            ModelDownload.Memory(out free);
            bool light = speaker.Layers > 6 && (pace < Margin * speed || free < Room);  // the same model in less detail: nearly twice as fast, in a third of the memory
            var start = new ProcessStartInfo(Program, "generate -q --config " + Settings + " --voice embeddings/" + speaker.Name.ToLowerInvariant() + ".safetensors --text - --output-path -" + (light ? " --quantize" : ""))
            {
                WorkingDirectory = place, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8
            };
            start.EnvironmentVariables["HF_HUB_OFFLINE"] = "1";  // it has all it needs
            using (var process = new Process { StartInfo = start })
            {
                var said = new StringBuilder();
                process.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (said) said.AppendLine(e.Data); };
                try { process.Start(); }
                catch (System.ComponentModel.Win32Exception e) { throw new NaturalProblem(Lang.T("La voix naturelle n’a pas pu démarrer : {0}", e.Message)); }
                job.Add(process);
                long count = 0;
                double seconds = 0;
                using (cancel.Register(() => { try { process.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } }))
                {
                    process.BeginErrorReadLine();
                    try
                    {
                        var bytes = Encoding.UTF8.GetBytes(text);
                        process.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                        process.StandardInput.Close();
                    }
                    catch (IOException) { }  // it stopped: see below
                    const int Head = 44, Slice = Rate / 100 * 8 * 2;  // of a .wav file, and what the model makes at once
                    var sound = process.StandardOutput.BaseStream;
                    var clock = new Stopwatch();
                    Fill(sound, new byte[Head]);
                    for (byte[] slice; (slice = Fill(sound, new byte[Slice])).Length > 0; )
                    {
                        // Once all is said, it writes the head again, with the right length. Heard, it would be a click.
                        if (slice.Length < Slice && slice.Length >= Head && Encoding.ASCII.GetString(slice, slice.Length - Head, 4) == "RIFF") Array.Resize(ref slice, slice.Length - Head);
                        if (count == 0) clock.Start();  // reading the model is not counted
                        count += slice.Length;
                        seconds = clock.Elapsed.TotalSeconds;
                        cancel.ThrowIfCancellationRequested();
                        heard(slice);
                    }
                    process.WaitForExit();
                }
                cancel.ThrowIfCancellationRequested();
                if (process.ExitCode != 0 || count == 0) throw new NaturalProblem(Lang.T("La voix naturelle n’a pas marché. Supprimez-la dans Réglages, « Voix », puis téléchargez-la à nouveau."));
                if (!light && seconds > 1) pace = count / 2.0 / Rate / seconds;
            }
        }

        // Less than asked for only at the end.
        static byte[] Fill(Stream from, byte[] bytes)
        {
            int length = 0;
            for (int got; length < bytes.Length && (got = from.Read(bytes, length, bytes.Length - length)) > 0; ) length += got;
            Array.Resize(ref bytes, length & ~1);
            return bytes;
        }
    }

    // Makes speech faster or slower without changing how high the voice is: short pieces of it are laid over each other, closer
    // or further apart, each where it fits best with the one before (WSOLA).
    sealed class Pace
    {
        const int Hop = Natural.Rate / 80, Reach = Natural.Rate / 100;  // samples: 12.5 ms, and 10 ms to each side

        readonly double speed;
        readonly List<short> waiting = new List<short>();
        double at;       // where the next piece should start in "waiting"
        short[] tail;    // what would have come after the last piece

        public Pace(double speed) { this.speed = speed; }

        // What can be played so far. "last": nothing more comes.
        public byte[] Pass(byte[] samples, bool last)
        {
            if (speed == 1) return samples;
            for (int i = 0; i + 1 < samples.Length; i += 2) waiting.Add(BitConverter.ToInt16(samples, i));
            var made = new List<short>();
            while ((int)at + Reach + 2 * Hop <= waiting.Count)
            {
                int from = tail == null ? (int)at : Fitting((int)at);
                for (int i = 0; i < Hop; i++)
                {
                    double part = (i + 0.5) / Hop;
                    made.Add(tail == null ? waiting[from + i] : (short)Math.Round(tail[i] * (1 - part) + waiting[from + i] * part));
                }
                tail = waiting.GetRange(from + Hop, Hop).ToArray();
                at += Hop * speed;
                int done = Math.Max(0, (int)at - Reach);
                waiting.RemoveRange(0, done);
                at -= done;
            }
            if (last && tail != null) made.AddRange(tail);
            return made.SelectMany(BitConverter.GetBytes).ToArray();
        }

        int Fitting(int middle)
        {
            int best = middle;
            double most = double.MinValue;
            for (int from = Math.Max(0, middle - Reach); from <= middle + Reach; from++)
            {
                double alike = 0, energy = 1;
                for (int i = 0; i < Hop; i += 2) { double v = waiting[from + i]; alike += v * tail[i]; energy += v * v; }
                alike /= Math.Sqrt(energy);
                if (alike > most) { most = alike; best = from; }
            }
            return best;
        }
    }

    // ---- In the settings ----

    sealed partial class Launcher
    {
        sealed class NaturalRow { public UIElement Whole; public TextBlock Note; public Button Get, Try; }

        readonly Dictionary<string, NaturalRow> naturalRows = new Dictionary<string, NaturalRow>();
        readonly System.Windows.Threading.DispatcherTimer naturalTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        ModelDownload naturalDownload;           // null when none is in progress
        string naturalComing, naturalTried;      // the language of the download, and of the voice that is heard as an example
        string naturalProblem;                   // of the last download, of the language "naturalComing"
        bool naturalAll;                         // the other languages are shown

        void WireNatural()
        {
            Find<FrameworkElement>("NaturalPanel").Visibility = Natural.Possible ? Visibility.Visible : Visibility.Collapsed;
            if (!Natural.Possible) return;
            foreach (var language in Lang.Codes.OrderBy(c => c != Lang.Code))
            {
                var code = language;
                var row = naturalRows[code] = new NaturalRow { Note = Hint(""), Get = new Button { MinWidth = 104, VerticalAlignment = VerticalAlignment.Center }, Try = Small(Lang.T("Essayer"), () => TryNatural(code)) };
                row.Get.Click += (s, e) => GetNatural(code);
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 0, 0) };
                DockPanel.SetDock(buttons, Dock.Right);
                buttons.Children.Add(row.Try);
                buttons.Children.Add(row.Get);
                var about = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                about.Children.Add(new TextBlock { Text = Lang.Names[Array.IndexOf(Lang.Codes, code)] + " · " + Natural.Name(code), FontSize = 14.5, Margin = new Thickness(0, 0, 0, 2) });
                about.Children.Add(row.Note);
                var whole = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
                whole.Children.Add(buttons);
                whole.Children.Add(about);
                row.Whole = whole;
                Find<StackPanel>("NaturalList").Children.Add(whole);
            }
            Find<Button>("NaturalAllButton").Click += (s, e) => { naturalAll = !naturalAll; ShowNatural(); };
            naturalTimer.Tick += (s, e) => ShowNatural();
            ShowNatural();
        }

        void GetNatural(string language)
        {
            if (naturalDownload != null) { naturalDownload.Stop(); return; }
            if (!Natural.Ready(VoiceFolder, language)) { DownloadNatural(language); return; }
            if (MessageBox.Show(window, Lang.T("Supprimer cette voix ? Il faudra la télécharger à nouveau pour l’entendre."), "Perlia", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            StopReading();
            try { Natural.Remove(VoiceFolder, language); }
            catch (IOException problem) { MessageBox.Show(window, problem.Message, "Perlia", MessageBoxButton.OK, MessageBoxImage.Warning); }
            catch (UnauthorizedAccessException problem) { MessageBox.Show(window, problem.Message, "Perlia", MessageBoxButton.OK, MessageBoxImage.Warning); }
            ShowNatural();
        }

        async void DownloadNatural(string language)
        {
            var started = naturalDownload = Natural.Download(VoiceFolder, language);
            naturalComing = language;
            naturalProblem = null;
            naturalTimer.Start();
            StayAwake();
            ShowNatural();
            try { await started.Run(); }
            catch (OperationCanceledException) { }
            catch (DownloadProblem stop) { naturalProblem = Lang.T("Le téléchargement s’est arrêté : {0}.", stop.Message); }
            naturalDownload = null;
            naturalTimer.Stop();
            StayAwake();
            if (closing) return;
            if (Natural.Ready(VoiceFolder, language))
            {
                Reader.Broken = false;
                // A voice of Windows chosen before would hide the new one.
                var chosen = Reader.For(language, Value(voiceBox));
                if (chosen != null && chosen.DisplayName == Value(voiceBox)) Select(voiceBox, "", "");
                CallUser(Lang.T("La voix naturelle est prête."));
            }
            else if (naturalProblem != null) CallUser(naturalProblem);
            ShowNatural();
        }

        // Has the voice introduce itself.
        void TryNatural(string language)
        {
            bool on = reader != null && naturalTried == language;
            StopReading();
            if (on) return;
            naturalTried = language;
            Reader.Broken = false;
            reader = NewReader("");
            reader.Say(new Spoken.Piece { Language = language, Text = Lang.In(language, "Bonjour ! C’est avec cette voix que je vous lirai les réponses de Perlia.") });
            reader.End();
            ShowNatural();
        }

        void ShowNatural()
        {
            foreach (var pair in naturalRows)
            {
                var row = pair.Value;
                bool mine = naturalComing == pair.Key, coming = mine && naturalDownload != null, ready = !coming && Natural.Ready(VoiceFolder, pair.Key), begun = !coming && !ready && Natural.Download(VoiceFolder, pair.Key).Begun;
                row.Whole.Visibility = naturalAll || pair.Key == Lang.Code || coming || ready || begun ? Visibility.Visible : Visibility.Collapsed;
                row.Note.Text = coming ? Lang.T("Téléchargement : {0} %.", ((int)(100.0 * naturalDownload.Done / naturalDownload.Total)).ToString(Lang.Culture)) + (naturalDownload.Trouble != null ? " " + Lang.T("Rien n’arrive pour l’instant : {0}. Perlia réessaie tout seul.", naturalDownload.Trouble) : "")
                              : mine && naturalProblem != null ? naturalProblem
                              : ready ? Lang.T("Prête. Elle occupe {0} sur ce PC.", ModelDownload.Size(Natural.Size(pair.Key)))
                              : begun ? Lang.T("Téléchargement en pause. Il reprendra où il en était.") : ModelDownload.Size(Natural.Size(pair.Key));
                row.Get.Content = coming ? Lang.T("Arrêter") : ready ? Lang.T("Supprimer") : begun ? Lang.T("Reprendre") : Lang.T("Télécharger");
                row.Get.IsEnabled = naturalDownload == null || coming;
                row.Try.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
                row.Try.Content = reader != null && naturalTried == pair.Key ? Lang.T("Arrêter") : Lang.T("Essayer");
                foreach (var button in new[] { row.Get, row.Try })
                    System.Windows.Automation.AutomationProperties.SetName(button, Lang.T("{0} : {1}", button.Content, Lang.Names[Array.IndexOf(Lang.Codes, pair.Key)]));
            }
            var all = Find<Button>("NaturalAllButton");
            all.Content = naturalAll ? Lang.T("Moins de langues") : Lang.T("Autres langues");
        }

        void CloseNatural() { if (naturalDownload != null) naturalDownload.Stop(); }
    }
}
