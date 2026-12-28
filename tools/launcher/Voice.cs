// Reads the answers aloud with the natural voices of Natural.cs or those of Windows, and writes down what the user says with
// a model of its own. Both work on this PC, without the network: only the models are downloaded, once. The voice of the user
// goes from the microphone to that model through memory, and never to the disk.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Windows.Media.SpeechSynthesis;
using Windows.Storage.Streams;

namespace Perlia
{
    // What the user can do something about. The message stands alone.
    class VoiceProblem : Exception { public VoiceProblem(string message) : base(message) { } }

    // ---- What is said of an answer ----

    static class Spoken
    {
        internal struct Piece { public string Text, Language; }

        // The most common words of each language, enough to tell them apart after a sentence or two.
        static readonly Dictionary<string, HashSet<string>> common = new Dictionary<string, string>
        {
            { "fr", "le la les des est une dans pour que qui vous sur avec pas plus et du au ce sont votre ou de en je il d l c qu n" },
            { "en", "the and is of to in that for with you are this on it your can be or a from" },
            { "nl", "de het een en van is dat voor niet met zijn op je te aan ook uw of kunt naar" },
            { "de", "der die das und ist ein eine nicht mit für auf zu den von im sie werden oder auch dem" },
            { "es", "el la los las una de que en para con por es se del un su más y tu como" }
        }.ToDictionary(p => p.Key, p => new HashSet<string>(p.Value.Split(' ')));

        // The language of a line, or null when it is too short to tell. It takes more to leave the one of the lines before:
        // these languages share many small words.
        static string LanguageOf(string line, string before)
        {
            var words = Regex.Matches(line, @"\p{L}+").Cast<Match>().Select(m => m.Value.ToLowerInvariant()).ToList();
            var counts = common.ToDictionary(p => p.Key, p => words.Count(p.Value.Contains));
            var most = counts.OrderByDescending(p => p.Value).First();
            return most.Value >= 3 && most.Value > 2 * counts[before] ? most.Key : counts[before] >= 2 ? before : null;
        }

        public static string Said(string text, string usual) { return LanguageOf(text, usual) ?? usual; }

        static readonly Dictionary<string, string> notes = new Dictionary<string, string>();

        static string Note(string language)
        {
            string note;
            return notes.TryGetValue(language, out note) ? note : notes[language] = Lang.In(language, "Le code est affiché à l’écran.");
        }

        // An answer in Markdown as it is read, a few sentences at a time. What was given for the beginning of a text stays the
        // same when more of it has come, so that the reading can start before the answer ends. Code is only mentioned.
        public static List<Piece> Pieces(string markdown, bool done, string language)
        {
            var pieces = new List<Piece>();
            var text = markdown.Replace("\r", "");
            if (!done) text = text.Substring(0, text.LastIndexOf('\n') + 1);
            bool known = false;  // the first lines may not tell the language: they wait for one that does
            string fence = null;
            foreach (var whole in text.Split('\n'))
            {
                var line = whole.Trim();
                var mark = Regex.Match(line, "^(`{3,}|~{3,})");
                if (fence != null) { if (mark.Success && line.StartsWith(fence, StringComparison.Ordinal)) fence = null; continue; }
                if (mark.Success)
                {
                    fence = mark.Value;
                    pieces.Add(new Piece { Text = known ? Note(language) : null, Language = known ? language : null });
                    continue;
                }
                if (line.Length == 0 || Office.Ruled(line) || Regex.IsMatch(line, @"^([-*_])(\s*\1){2,}$")) continue;
                bool row = line.Count(c => c == '|') > 1;
                line = row ? string.Join(", ", Office.Bars(line).Select(Clean).Where(c => Regex.IsMatch(c, @"[\p{L}\p{N}]"))) : Clean(Regex.Replace(line, @"^(?:#{1,6}\s+|>\s?|[-*+]\s+(?:\[[ xX]\]\s+)?)+", ""));
                if (!Regex.IsMatch(line, @"[\p{L}\p{N}]")) continue;
                if (Regex.IsMatch(line, @"[\p{L}\p{N}\)»""%€$]$")) line += ".";  // or the voice would run on to the next line
                var tongue = LanguageOf(line, language);
                if (tongue != null) { language = tongue; known = true; }
                foreach (var part in Sentences(line)) pieces.Add(new Piece { Text = part, Language = known ? language : null });
            }
            if (!known && !done) return new List<Piece>();
            var first = pieces.Select(p => p.Language).FirstOrDefault(l => l != null) ?? language;
            return pieces.Select(p => new Piece { Text = p.Text ?? Note(first), Language = p.Language ?? first }).ToList();
        }

        static string Clean(string text)
        {
            text = Regex.Replace(text, @"([.,;:!?]?)\s*<br\s*/?>", m => (m.Groups[1].Length > 0 ? m.Groups[1].Value : ",") + " ", RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"</?[a-zA-Z][^<>]*>", "");
            text = Regex.Replace(text, @"!?\[([^\[\]]*)\]\([^\s()]+(?:\([^\s()]*\)[^\s()]*)?\)", "$1");
            text = Regex.Replace(text, @"(?<=\S)\s?(?:\[\d{1,2}(?:\s*,\s*\d{1,2})*\])+", "");  // sources
            text = Regex.Replace(text, @"https?://(?:www\.)?([^/\s<>()]+)[^\s<>()]*", "$1");
            text = Regex.Replace(text, @"(\*\*|__|~~|`+)(.+?)\1", "$2");
            text = Regex.Replace(text, @"(?<![\w*])[*_]([^*_\s](?:[^*_]*[^*_\s])?)[*_](?![\w*])", "$1");
            text = Regex.Replace(text, @"\\(?:text|mathrm|mathbf)\{([^{}]*)\}", "$1");
            text = Regex.Replace(text, @"\\d?frac\{([^{}]*)\}\{([^{}]*)\}", "$1 / $2");
            text = Regex.Replace(text, @"\\(?:times|cdot)\b|(?<=\s)\*(?=\s)", "×");
            text = Regex.Replace(text, @"\\approx\b", "≈");
            text = Regex.Replace(text, @"(?<=\w)_+(?=\w)", " ");  // file names
            text = Regex.Replace(text, @"\$\$?|\\[()\[\]]", m => m.Value == "$" && Regex.IsMatch(text, @"\$\s?\d|\d\s?\$") ? "$" : "");
            text = Regex.Replace(text, @"\s*(?:→|⇒|➜|->|=>)\s*", ", ");
            text = Emoji.Without(text);
            text = Regex.Replace(text, @"[\uD800-\uDFFF\uFE0F\u200D\u2600-\u27BF\u2B00-\u2BFF\u25A0-\u25FF]", "");
            // "1 570,50" would be read as two numbers, unlike a phone number.
            text = Regex.Replace(text, @"(?<![\d.,]|\d[ \u00A0\u202F])[1-9]\d{0,2}(?:[ \u00A0\u202F]\d{3})+(?![ \u00A0\u202F]?\d)", m => Regex.Replace(m.Value, @"\D", ""));
            return Regex.Replace(text, @"\s+", " ").Trim();
        }

        // Pieces of at most some 300 characters: a long paragraph is stopped sooner, and starts sooner.
        static IEnumerable<string> Sentences(string line)
        {
            var piece = "";
            foreach (var sentence in Regex.Split(line, @"(?<=[.!?…][»""')]?)\s+(?=\S)"))
            {
                if (piece.Length > 0 && piece.Length + sentence.Length > 300) { yield return piece; piece = ""; }
                piece += (piece.Length > 0 ? " " : "") + sentence;
            }
            if (piece.Length > 0) yield return piece;
        }
    }

    // ---- The sound of Windows ----

    static class Wave
    {
        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        public struct Format { public short Tag, Channels; public int Rate, Bytes; public short Block, Bits, Extra; }

        [StructLayout(LayoutKind.Sequential)]
        public struct Header { public IntPtr Data; public int Length, Recorded; public IntPtr User; public int Flags, Loops; public IntPtr Next, Reserved; }

        public const int Default = -1, ByEvent = 0x50000, Done = 1;
        public static readonly int HeaderSize = Marshal.SizeOf(typeof(Header));

        [DllImport("winmm.dll")] public static extern int waveOutOpen(out IntPtr device, int id, ref Format format, IntPtr callback, IntPtr instance, int flags);
        [DllImport("winmm.dll")] public static extern int waveOutPrepareHeader(IntPtr device, IntPtr header, int size);
        [DllImport("winmm.dll")] public static extern int waveOutUnprepareHeader(IntPtr device, IntPtr header, int size);
        [DllImport("winmm.dll")] public static extern int waveOutWrite(IntPtr device, IntPtr header, int size);
        [DllImport("winmm.dll")] public static extern int waveOutReset(IntPtr device);
        [DllImport("winmm.dll")] public static extern int waveOutClose(IntPtr device);
        [DllImport("winmm.dll")] public static extern int waveInOpen(out IntPtr device, int id, ref Format format, IntPtr callback, IntPtr instance, int flags);
        [DllImport("winmm.dll")] public static extern int waveInPrepareHeader(IntPtr device, IntPtr header, int size);
        [DllImport("winmm.dll")] public static extern int waveInUnprepareHeader(IntPtr device, IntPtr header, int size);
        [DllImport("winmm.dll")] public static extern int waveInAddBuffer(IntPtr device, IntPtr header, int size);
        [DllImport("winmm.dll")] public static extern int waveInStart(IntPtr device);
        [DllImport("winmm.dll")] public static extern int waveInReset(IntPtr device);
        [DllImport("winmm.dll")] public static extern int waveInClose(IntPtr device);

        public static Format Pcm(int rate, int channels, int bits)
        {
            return new Format { Tag = 1, Channels = (short)channels, Rate = rate, Bits = (short)bits, Block = (short)(channels * bits / 8), Bytes = rate * channels * bits / 8 };
        }

        // A header, and its samples just behind it.
        public static IntPtr Buffer(int length)
        {
            var place = Marshal.AllocHGlobal(HeaderSize + length);
            Marshal.StructureToPtr(new Header { Data = place + HeaderSize, Length = length }, place, false);
            return place;
        }

        public static Header Read(IntPtr place) { return (Header)Marshal.PtrToStructure(place, typeof(Header)); }

        // The samples of a .wav file, without what comes before and after them.
        public static byte[] Samples(byte[] file, out Format format)
        {
            format = Pcm(16000, 1, 16);
            for (int at = 12; at + 8 <= file.Length; )
            {
                int size = BitConverter.ToInt32(file, at + 4), from = at + 8;
                var name = Encoding.ASCII.GetString(file, at, 4);
                if (name == "fmt ") format = Pcm(BitConverter.ToInt32(file, from + 4), BitConverter.ToInt16(file, from + 2), BitConverter.ToInt16(file, from + 14));
                if (name == "data") return file.Skip(from).Take(size < 0 ? file.Length : size).ToArray();
                if (size < 0) break;
                at = from + size + (size & 1);
            }
            return new byte[0];
        }

        public static byte[] File(byte[] samples, Format format)
        {
            using (var file = new MemoryStream())
            using (var writer = new BinaryWriter(file))
            {
                writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                writer.Write(36 + samples.Length);
                writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                writer.Write(16);
                writer.Write(format.Tag);
                writer.Write(format.Channels);
                writer.Write(format.Rate);
                writer.Write(format.Bytes);
                writer.Write(format.Block);
                writer.Write(format.Bits);
                writer.Write(Encoding.ASCII.GetBytes("data"));
                writer.Write(samples.Length);
                writer.Write(samples);
                return file.ToArray();
            }
        }
    }

    // Plays samples one after the other, without a gap.
    sealed class Player : IDisposable
    {
        public readonly Wave.Format Format;
        readonly IntPtr device;
        readonly AutoResetEvent moved = new AutoResetEvent(false);
        readonly Queue<IntPtr> queued = new Queue<IntPtr>();
        long left;  // bytes still to play, the ones being played included

        public Player(Wave.Format format)
        {
            Format = format;
            if (Wave.waveOutOpen(out device, Wave.Default, ref format, moved.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, Wave.ByEvent) != 0)
                throw new VoiceProblem(Lang.T("Aucun haut-parleur ni casque ne fonctionne sur ce PC."));
        }

        // Seconds left to play.
        public double Left
        {
            get
            {
                while (queued.Count > 0 && (Wave.Read(queued.Peek()).Flags & Wave.Done) != 0) Free(queued.Dequeue());
                return (double)left / Format.Bytes;
            }
        }

        // Comes back once at most "ahead" pieces, or that many seconds, are left to play.
        public void Wait(int ahead, CancellationToken cancel, double seconds = 0)
        {
            while (Left > seconds && queued.Count > ahead)
            {
                cancel.ThrowIfCancellationRequested();
                moved.WaitOne(100);
            }
        }

        public void Play(byte[] samples)
        {
            if (samples.Length == 0) return;
            var place = Wave.Buffer(samples.Length);
            Marshal.Copy(samples, 0, place + Wave.HeaderSize, samples.Length);
            Wave.waveOutPrepareHeader(device, place, Wave.HeaderSize);
            if (Wave.waveOutWrite(device, place, Wave.HeaderSize) == 0) { queued.Enqueue(place); left += samples.Length; return; }
            left += samples.Length;
            Free(place);
            throw new VoiceProblem(Lang.T("Aucun haut-parleur ni casque ne fonctionne sur ce PC."));  // unplugged
        }

        void Free(IntPtr place)
        {
            Wave.waveOutUnprepareHeader(device, place, Wave.HeaderSize);
            left -= Wave.Read(place).Length;
            Marshal.FreeHGlobal(place);
        }

        public void Dispose()
        {
            Wave.waveOutReset(device);
            while (queued.Count > 0) Free(queued.Dequeue());
            Wave.waveOutClose(device);
            moved.Dispose();
        }
    }

    // Reads pieces aloud on a thread of its own.
    sealed class Reader
    {
        static List<VoiceInformation> voices;

        // Those installed in Windows, the usual one first. The first call takes a moment.
        public static List<VoiceInformation> Voices
        {
            get
            {
                if (voices != null) return voices;
                try
                {
                    var usual = SpeechSynthesizer.DefaultVoice;
                    return voices = SpeechSynthesizer.AllVoices.OrderBy(v => usual != null && v.Id == usual.Id ? 0 : 1).ToList();
                }
                catch (Exception) { return new List<VoiceInformation>(); }  // a Windows without them
            }
        }

        // The chosen one if it speaks this language, else any that does, else null.
        public static VoiceInformation For(string language, string chosen)
        {
            var able = Voices.Where(v => v.Language.StartsWith(language, StringComparison.OrdinalIgnoreCase)).ToList();
            return able.FirstOrDefault(v => v.DisplayName == chosen) ?? able.FirstOrDefault();
        }

        readonly BlockingCollection<Spoken.Piece> pieces = new BlockingCollection<Spoken.Piece>();
        readonly CancellationTokenSource cancel = new CancellationTokenSource();
        readonly string folder, chosen;
        readonly double speed;
        Player player;
        Spoken.Piece? held;          // taken too soon
        double reserve = 0.3;        // seconds of a natural voice that are ready before it starts: more if this PC is too slow
        public string Lacking { get; private set; }  // a language that no voice speaks

        // "ended" gets what went wrong, or null. It is not called after Stop.
        public Reader(string folder, string chosen, double speed, Action<string> ended)
        {
            this.folder = folder;
            this.chosen = chosen;
            this.speed = speed;
            new Thread(() =>
            {
                string problem = null;
                try { problem = Run(); }
                catch (OperationCanceledException) { return; }
                catch (VoiceProblem e) { problem = e.Message; }
                catch (Exception e) { problem = Lang.T("La lecture à voix haute s’est arrêtée : {0}", e.Message.Trim()); }
                if (!cancel.IsCancellationRequested) ended(problem);
            }) { IsBackground = true, Name = "Reader" }.Start();
        }

        public void Say(Spoken.Piece piece) { if (!pieces.IsAddingCompleted) pieces.Add(piece); }
        public void End() { pieces.CompleteAdding(); }
        public void Stop() { cancel.Cancel(); }

        // The next piece, with those that follow it if they are short: a natural voice takes a moment to start. False at the end.
        bool Take(out Spoken.Piece piece, out bool natural)
        {
            natural = false;
            if (held != null) piece = held.Value;
            else if (!pieces.TryTake(out piece, Timeout.Infinite, cancel.Token)) return false;
            held = null;
            natural = !Broken && Natural.Ready(folder, piece.Language) && !Chosen(piece.Language);
            if (!natural) return true;
            piece.Text = Natural.Readable(piece.Text, piece.Language);
            for (Spoken.Piece more; held == null && piece.Text.Length < 200 && pieces.TryTake(out more); )
                if (more.Language == piece.Language) piece.Text += " " + Natural.Readable(more.Text, more.Language);
                else held = more;
            return true;
        }

        public static bool Broken;  // the natural voices do not work on this PC

        // Whether the user prefers a voice of Windows for this language.
        bool Chosen(string language)
        {
            var voice = chosen.Length == 0 ? null : For(language, chosen);
            return voice != null && voice.DisplayName == chosen;
        }

        // Returns what went wrong without stopping the reading, or null.
        string Run()
        {
            string trouble = null, last = null;  // the last language that a natural voice spoke
            SpeechSynthesizer synthesizer = null;
            try
            {
                Spoken.Piece piece;
                for (bool natural; Take(out piece, out natural); )
                {
                    if (natural)
                    {
                        try { Speak(piece.Text, piece.Language); last = piece.Language; continue; }
                        catch (NaturalProblem e)
                        {
                            if (last != null || For(piece.Language, chosen) == null) throw;
                            Broken = true;
                            trouble = e.Message;
                        }
                    }
                    var voice = For(piece.Language, chosen);
                    if (voice == null && player == null) { Lacking = piece.Language; continue; }
                    // A few words in a language that no voice speaks are read with the accent of the one before.
                    if (voice == null && last != null) { Speak(Natural.Readable(piece.Text, last), last); continue; }
                    if (synthesizer == null) { synthesizer = new SpeechSynthesizer(); synthesizer.Options.SpeakingRate = speed; }
                    if (voice != null) synthesizer.Voice = voice;
                    Wave.Format format;
                    byte[] samples;
                    using (var stream = Ocr.Wait(synthesizer.SynthesizeTextToStreamAsync(piece.Text)))
                    using (var bytes = new DataReader(stream.GetInputStreamAt(0)))
                    {
                        var file = new byte[stream.Size];
                        Ocr.Wait<uint>(bytes.LoadAsync((uint)file.Length));
                        bytes.ReadBytes(file);
                        samples = Wave.Samples(file, out format);
                    }
                    Open(format);
                    player.Wait(1, cancel.Token);
                    player.Play(samples);
                }
                if (player != null) player.Wait(0, cancel.Token);
                return trouble;
            }
            finally
            {
                if (player != null) player.Dispose();
                if (synthesizer != null) synthesizer.Dispose();
            }
        }

        void Open(Wave.Format format)
        {
            if (player != null && player.Format.Equals(format)) return;
            if (player != null) { player.Wait(0, cancel.Token); player.Dispose(); player = null; }
            player = new Player(format);
        }

        // With a natural voice, played while it is made.
        void Speak(string text, string language)
        {
            const double Ahead = 12, Pause = 0.1;  // seconds: the next words are made once this much is left, and come after a silence
            if (player != null) player.Wait(0, cancel.Token, Ahead);
            var pace = new Pace(speed);
            var ready = new MemoryStream();
            bool begun = false;
            Action<bool> play = all =>
            {
                double left = player.Left;
                if (begun && left == 0 && !all) { reserve = Math.Min(6, reserve * 2); begun = false; }  // it could not follow
                if (ready.Length == 0 || !all && left == 0 && ready.Length < reserve * player.Format.Bytes) return;
                player.Play(ready.ToArray());
                ready.SetLength(0);
                begun = true;
            };
            Natural.Speak(folder, language, text, speed, slice =>
            {
                Open(Wave.Pcm(Natural.Rate, 1, 16));
                var samples = pace.Pass(slice, false);
                ready.Write(samples, 0, samples.Length);
                play(false);
            }, cancel.Token);
            var rest = pace.Pass(new byte[0], true).Concat(new byte[(int)(Natural.Rate * Pause) * 2]).ToArray();
            ready.Write(rest, 0, rest.Length);
            play(true);
        }
    }

    // ---- What the user says ----

    // Listens to the microphone that Windows uses, on a thread of its own.
    sealed class Recorder
    {
        const int Rate = 16000, Slice = Rate / 10 * 2;  // bytes in a tenth of a second
        const int Early = 20 * 10 * Slice, Late = 40 * 10 * Slice;  // between them, the quietest moment is a good place to cut

        readonly object door = new object();
        readonly List<byte[]> slices = new List<byte[]>();  // not taken yet
        readonly Thread thread;
        volatile bool stop, listening;
        volatile string problem;
        int count, loudest;
        double level;

        public bool Listening { get { return listening; } }  // the microphone takes a moment to start
        public string Problem { get { return problem; } }
        public double Seconds { get { lock (door) return count / 10.0; } }
        public double Level { get { lock (door) return level; } }           // 0 to 1, of the last moment
        public bool Heard { get { lock (door) return loudest > 60; } }      // a microphone that is turned off gives next to nothing

        public Recorder()
        {
            thread = new Thread(() =>
            {
                try { Listen(); }
                catch (VoiceProblem e) { problem = e.Message; }
            }) { IsBackground = true, Name = "Recorder" };
            thread.Start();
        }

        // "last": the end of a word may still be on its way when the button is pressed.
        public void Stop(bool last)
        {
            if (last && problem == null) Thread.Sleep(250);
            stop = true;
            thread.Join(3000);
        }

        void Listen()
        {
            var format = Wave.Pcm(Rate, 1, 16);
            IntPtr device;
            using (var filled = new AutoResetEvent(false))
            {
                int error = Wave.waveInOpen(out device, Wave.Default, ref format, filled.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, Wave.ByEvent);
                if (error == 4) throw new VoiceProblem(Lang.T("Un autre programme occupe le micro."));
                if (error != 0) throw new VoiceProblem(Lang.T("Aucun micro ne fonctionne sur ce PC, ou Windows ne permet pas à Perlia de l’utiliser."));
                var buffers = Enumerable.Range(0, 8).Select(i => Wave.Buffer(Slice)).ToArray();
                try
                {
                    foreach (var buffer in buffers) { Wave.waveInPrepareHeader(device, buffer, Wave.HeaderSize); Wave.waveInAddBuffer(device, buffer, Wave.HeaderSize); }
                    if (Wave.waveInStart(device) != 0) throw new VoiceProblem(Lang.T("Aucun micro ne fonctionne sur ce PC, ou Windows ne permet pas à Perlia de l’utiliser."));
                    var silent = Stopwatch.StartNew();
                    int next = 0;  // they come back in the order they were given
                    while (!stop)
                    {
                        filled.WaitOne(100);
                        for (; Add(buffers[next]); next = (next + 1) % buffers.Length)
                        {
                            silent.Restart();
                            if (Wave.waveInAddBuffer(device, buffers[next], Wave.HeaderSize) != 0) throw new VoiceProblem(Lang.T("Le micro ne répond plus."));
                        }
                        if (silent.ElapsedMilliseconds > 4000) throw new VoiceProblem(Lang.T("Le micro ne répond plus."));
                    }
                    Wave.waveInReset(device);  // gives back the one that was being filled
                    for (int i = 0; i < buffers.Length; i++) Add(buffers[(next + i) % buffers.Length]);
                }
                finally
                {
                    listening = false;
                    Wave.waveInReset(device);
                    foreach (var buffer in buffers) { Wave.waveInUnprepareHeader(device, buffer, Wave.HeaderSize); Marshal.FreeHGlobal(buffer); }
                    Wave.waveInClose(device);
                }
            }
        }

        // False if this buffer is still to be filled.
        bool Add(IntPtr buffer)
        {
            var header = Wave.Read(buffer);
            if ((header.Flags & Wave.Done) == 0) return false;
            var slice = new byte[header.Recorded & ~1];
            Marshal.Copy(header.Data, slice, 0, slice.Length);
            if (slice.Length > 0) Add(slice);
            return true;
        }

        void Add(byte[] slice)
        {
            int peak = 0;
            for (int i = 0; i + 1 < slice.Length; i += 2) peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(slice, i)));
            lock (door)
            {
                slices.Add(slice);
                count++;
                loudest = Math.Max(loudest, peak);
                // From a whisper to a loud voice, as the ear hears them.
                level = Math.Max(0, Math.Min(1, (20 * Math.Log10(Math.Max(1, peak) / 32768.0) + 50) / 45));
            }
            listening = true;
        }

        // What was said since the last call, all of it or only what makes a long enough piece. Null if there is nothing to take yet.
        public byte[] Take(bool all)
        {
            lock (door)
            {
                int until = slices.Count;
                if (!all)
                {
                    if (slices.Sum(s => s.Length) < Late) return null;
                    until = Quietest(slices, Early / Slice, slices.Count - 2) + 1;
                }
                if (until == 0) return null;
                var taken = slices.Take(until).SelectMany(s => s).ToArray();
                slices.RemoveRange(0, until);
                return taken;
            }
        }

        // The middle of the three tenths of a second where the least is heard.
        static int Quietest(List<byte[]> slices, int from, int until)
        {
            var energy = slices.Select(s => { double sum = 0; for (int i = 0; i + 1 < s.Length; i += 2) { double v = BitConverter.ToInt16(s, i); sum += v * v; } return sum; }).ToList();
            return Enumerable.Range(from, until - from).OrderBy(i => energy[i - 1] + energy[i] + energy[i + 1]).First();
        }
    }

    // Parakeet TDT 0.6B v3 of NVIDIA, for 25 languages of Europe, run on the processor by a small program of whisper.cpp.
    static class Dictation
    {
        const string Folder = "parakeet-GGUF", Model = "ggml-parakeet-tdt-0.6b-v3-q4_k.bin";
        static readonly ModelDownload.Item[] files = { new ModelDownload.Item { Folder = Folder, Path = Model, Size = 415611879, Hash = "8b205b8b39c6535e153de6fb11c51db46125d45c4f16ba496fe41a0fe71b885e" } };

        static string Program { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dictation", "parakeet-cli.exe"); } }
        public static bool Possible { get { return File.Exists(Program); } }
        public static long Size { get { return files[0].Size; } }

        static FileInfo Place(string parent) { return new FileInfo(Path.Combine(parent, Folder, Model)); }
        public static bool Ready(string parent) { var file = Place(parent); return file.Exists && file.Length == Size; }
        public static bool Begun(string parent) { return File.Exists(Place(parent).FullName + ModelDownload.Partial); }
        public static ModelDownload Download(string parent) { return new ModelDownload(parent, "https://huggingface.co/ggml-org/", files); }

        public static void Remove(string parent)
        {
            var folder = Place(parent).Directory;
            foreach (var file in folder.Exists ? folder.GetFiles(Model + "*") : new FileInfo[0]) file.Delete();
            if (folder.Exists && !folder.EnumerateFileSystemInfos().Any()) folder.Delete();
        }

        // Brings the model into the memory where Windows keeps recent files: the first words then come as fast as the next ones.
        public static void Warm(string parent)
        {
            try
            {
                var buffer = new byte[1 << 20];
                using (var file = Place(parent).Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) while (file.Read(buffer, 0, buffer.Length) > 0) { }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // The words in samples at 16 kHz.
        public static string Write(string parent, byte[] samples, CancellationToken cancel)
        {
            var start = new ProcessStartInfo(Program, "-np -m " + Model + " -t " + Math.Max(2, Math.Min(8, Environment.ProcessorCount / 2)) + " -f -")
            {
                WorkingDirectory = Place(parent).DirectoryName,  // its name may hold letters that the program cannot read
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8
            };
            using (var process = new Process { StartInfo = start })
            {
                var said = new StringBuilder();
                process.OutputDataReceived += (s, e) => { if (e.Data != null) lock (said) said.Append(e.Data).Append(' '); };
                process.ErrorDataReceived += (s, e) => { };
                try { process.Start(); }
                catch (System.ComponentModel.Win32Exception e) { throw new VoiceProblem(Lang.T("La dictée n’a pas pu démarrer : {0}", e.Message)); }
                using (cancel.Register(() => { try { process.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } }))
                {
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    try
                    {
                        var file = Wave.File(samples, Wave.Pcm(16000, 1, 16));
                        process.StandardInput.BaseStream.Write(file, 0, file.Length);
                        process.StandardInput.Close();
                    }
                    catch (IOException) { }  // it stopped: see below
                    process.WaitForExit();
                }
                cancel.ThrowIfCancellationRequested();
                if (process.ExitCode != 0) throw new VoiceProblem(Lang.T("La dictée n’a pas marché. Supprimez son modèle dans Réglages, puis téléchargez-le à nouveau."));
                lock (said) return Regex.Replace(said.ToString(), @"\s+", " ").Trim();
            }
        }
    }

    // ---- In the window ----

    sealed partial class Launcher
    {
        const int LongestSpeech = 600;  // seconds

        System.Windows.Controls.Primitives.ToggleButton micButton;
        ComboBox voiceBox, speedBox, aloudBox;
        FrameworkElement voicePanel, voiceMeter, voiceLevel;
        TextBlock voiceNote, dictationNote;
        Button dictationButton;
        readonly System.Windows.Threading.DispatcherTimer voiceTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };

        Reader reader;                          // null when nothing is read
        Dictionary<string, object> read;        // the answer it reads, null while that one is still being written
        int readPieces;                         // given to it so far
        bool following;                         // the answer being written is read at the same time

        Recorder recorder;                      // null when the microphone is off
        Chat dictated;                          // the discussion that gets the words
        Task writing;                           // the pieces already said, null when there are none
        List<string> said;
        CancellationTokenSource writingCancel;
        bool sendSaid, saidQuestion;            // sent as soon as it is written down; some of the question was dictated
        ModelDownload voiceDownload;            // null when none is in progress

        static string VoiceFolder { get { return Path.GetDirectoryName(SettingsPath); } }

        void WireVoice()
        {
            micButton = Find<System.Windows.Controls.Primitives.ToggleButton>("MicButton");
            voiceBox = Find<ComboBox>("VoiceBox");
            speedBox = Find<ComboBox>("SpeedBox");
            aloudBox = Find<ComboBox>("AloudBox");
            voicePanel = Find<FrameworkElement>("VoicePanel");
            voiceMeter = Find<FrameworkElement>("VoiceMeter");
            voiceLevel = Find<FrameworkElement>("VoiceLevel");
            voiceNote = Find<TextBlock>("VoiceNote");
            dictationNote = Find<TextBlock>("DictationNote");
            dictationButton = Find<Button>("DictationButton");
            WireNatural();
            Fill(voiceBox, Lang.T("Automatique"), "");
            foreach (var voice in Reader.Voices)
                Fill(voiceBox, voice.DisplayName.Replace("Microsoft ", "") + " (" + CultureInfo.GetCultureInfo(voice.Language).NativeName + ")", voice.DisplayName);
            Fill(speedBox, Lang.T("Lente"), "0.8", Lang.T("Normale"), "1", Lang.T("Rapide"), "1.25", Lang.T("Très rapide"), "1.5");
            Fill(aloudBox, Lang.T("Quand je clique sur « Écouter »"), "click", Lang.T("Après une question dictée"), "said", Lang.T("Toujours"), "always");
            micButton.Visibility = Dictation.Possible ? Visibility.Visible : Visibility.Collapsed;
            Find<FrameworkElement>("DictationRow").Visibility = micButton.Visibility;
            // Not Click: a screen reader turns the button on and off without one.
            RoutedEventHandler turned = (s, e) =>
            {
                if ((micButton.IsChecked == true) == (recorder != null)) return;  // set by ShowDictation
                window.Dispatcher.BeginInvoke(new Action(() => { Dictate(); inputBox.Focus(); }));
            };
            micButton.Checked += turned;
            micButton.Unchecked += turned;
            Find<Button>("VoicesButton").Click += (s, e) => OpenSettings("ms-settings:speech");
            dictationButton.Click += (s, e) =>
            {
                if (voiceDownload != null) voiceDownload.Stop();
                else if (!Dictation.Ready(VoiceFolder)) DownloadVoice();
                else if (MessageBox.Show(window, Lang.T("Supprimer le modèle de dictée ? Il faudra le télécharger à nouveau pour dicter."), "Perlia", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                {
                    CancelDictation();
                    try { Dictation.Remove(VoiceFolder); }
                    catch (IOException problem) { MessageBox.Show(window, problem.Message, "Perlia", MessageBoxButton.OK, MessageBoxImage.Warning); }
                    catch (UnauthorizedAccessException problem) { MessageBox.Show(window, problem.Message, "Perlia", MessageBoxButton.OK, MessageBoxImage.Warning); }
                }
                ShowDictation();
            };
            voiceTimer.Tick += (s, e) => Hear();
            ShowDictation();
        }

        static void OpenSettings(string address)
        {
            try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception) { }
        }

        // ---- Reading aloud ----

        // A button under each answer, which also stops the reading.
        void AddListen(Panel actions, Dictionary<string, object> message)
        {
            var button = new Button { Style = (Style)window.FindResource("Quiet"), Tag = message };
            Label(button);
            button.Click += (s, e) =>
            {
                if (reader != null && read == message) { StopReading(); return; }
                StopReading();
                var text = (string)message["content"];
                var pieces = Spoken.Pieces(text, true, Lang.Code);
                if (pieces.Count == 0 || !Voiced(pieces.GroupBy(p => p.Language).OrderByDescending(g => g.Sum(p => p.Text.Length)).First().Key)) return;
                read = message;
                Read(text, true);
            };
            actions.Children.Add(button);
        }

        void Label(Button button)
        {
            bool on = reader != null && read != null && button.Tag == read;
            button.Content = on ? Lang.T("Arrêter la lecture") : Lang.T("Écouter");
            System.Windows.Automation.AutomationProperties.SetName(button, on ? Lang.T("Arrêter la lecture") : Lang.T("Écouter la réponse"));
        }

        void LabelAll()
        {
            if (current == null || current.Panel == null) return;
            foreach (var button in current.Panel.Children.OfType<Panel>().SelectMany(p => p.Children.OfType<Button>()).Where(b => b.Tag is Dictionary<string, object>)) Label(button);
        }

        // Whether a voice speaks this language. If not, says how to add one.
        bool Voiced(string language)
        {
            if (Natural.Ready(VoiceFolder, language) || Reader.For(language, "") != null) return true;
            if (MessageBox.Show(window, Lang.T("Windows n’a pas encore de voix pour cette langue ({0}). Vous pouvez en ajouter une dans ses paramètres : « Gérer les voix », puis « Ajouter des voix ». Perlia la trouvera à sa prochaine ouverture.\n\nOuvrir les paramètres de Windows ?", Lang.Names[Array.IndexOf(Lang.Codes, language)]),
                                "Perlia", MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK) OpenSettings("ms-settings:speech");
            return false;
        }

        Reader NewReader(string voice)
        {
            Reader started = null;
            return started = new Reader(VoiceFolder, voice, double.Parse(Value(speedBox), Invariant), problem => window.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (reader != started) return;
                var lacking = started.Lacking;
                StopReading();
                if (problem != null) Tell(problem);
                else if (lacking != null) Tell(Lang.T("Windows n’a pas de voix pour lire cette langue ({0}). Vous pouvez en ajouter une : voyez Réglages, « Voix ».", Lang.Names[Array.IndexOf(Lang.Codes, lacking)]));
            })));
        }

        // Reads what came of an answer since the last call.
        void Read(string text, bool done)
        {
            var pieces = Spoken.Pieces(text, done, Lang.Code);
            if (reader == null)
            {
                if (pieces.Count == 0) return;
                readPieces = 0;
                reader = NewReader(Value(voiceBox));
            }
            foreach (var piece in pieces.Skip(readPieces)) reader.Say(piece);
            readPieces = Math.Max(readPieces, pieces.Count);
            if (done) reader.End();
            LabelAll();
            ShowDictation();
        }

        void StopReading()
        {
            following = false;
            if (reader == null) return;
            reader.Stop();
            reader = null;
            read = null;
            naturalTried = null;
            LabelAll();
            ShowDictation();
            ShowNatural();
        }

        // Escape: stops what is listening or speaking. False if nothing was.
        bool Hush()
        {
            bool on = Dictating || reader != null;
            CancelDictation();
            StopReading();
            return on;
        }

        // ---- Dictation ----

        bool Dictating { get { return recorder != null || writing != null; } }

        // Ctrl+D. False on a page where the question is not on screen.
        bool AskDictation()
        {
            if (!micButton.IsVisible) return false;
            if (micButton.IsEnabled) Dictate();
            inputBox.Focus();
            return true;
        }

        // Enter, or the button: what was just said goes with the question.
        void SendAll() { if (Dictating) FinishDictation(true); else Send(); }

        void Dictate()
        {
            if (recorder != null) FinishDictation(false);
            else if (voiceDownload != null) voiceDownload.Stop();
            else if (writing == null && Dictation.Ready(VoiceFolder)) Listen();
            else if (writing == null && Dictation.Begun(VoiceFolder)) DownloadVoice();  // goes on from there
            else if (writing == null && MessageBox.Show(window,
                Lang.T("Activer la dictée ?\n\nVous parlez, et Perlia écrit vos mots dans la question. Il faut d’abord télécharger un modèle de dictée, une seule fois : {0}, depuis Hugging Face.\n\n" +
                       "Ensuite, tout se passe sur ce PC, sans Internet. Votre voix n’est ni envoyée ni enregistrée.\n\nCe modèle, Parakeet, est de NVIDIA (licence CC BY 4.0).", ModelDownload.Size(Dictation.Size)),
                "Perlia", MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK) DownloadVoice();
            ShowDictation();
        }

        async void DownloadVoice()
        {
            var started = voiceDownload = Dictation.Download(VoiceFolder);
            Tell(null);
            voiceTimer.Start();
            ShowDictation();
            string problem = null;
            try { await started.Run(); }
            catch (OperationCanceledException) { }
            catch (DownloadProblem stop) { problem = Lang.T("Le téléchargement s’est arrêté : {0}.", stop.Message); }
            voiceDownload = null;
            if (recorder == null) voiceTimer.Stop();
            Tell(problem ?? (Dictation.Ready(VoiceFolder) ? Lang.T("La dictée est prête : cliquez sur « Dicter » et parlez.") : null));
            ShowDictation();
        }

        void Listen()
        {
            StopReading();
            Tell(null);
            dictated = current;
            said = new List<string>();
            sendSaid = false;
            writingCancel = new CancellationTokenSource();
            recorder = new Recorder();
            ReadAheadSoon();
            voiceTimer.Start();
            Task.Run(() => Dictation.Warm(VoiceFolder));
        }

        // Many times a second while the microphone is on, or a download in progress.
        void Hear()
        {
            if (recorder != null)
            {
                if (recorder.Problem != null) { var problem = recorder.Problem; CancelDictation(); Tell(problem, true); return; }
                WriteDown(recorder.Take(false));
                if (recorder.Seconds >= LongestSpeech) { FinishDictation(false); return; }
            }
            ShowDictation();
        }

        void WriteDown(byte[] samples)
        {
            if (samples == null) return;
            var before = writing;
            var cancel = writingCancel.Token;
            var words = said;
            writing = Task.Run(async () =>
            {
                if (before != null) await before;
                var text = Dictation.Write(VoiceFolder, samples, cancel);
                if (Spoken.Said(text, Lang.Code) == "fr") text = Regex.Replace(text, @"(?<=[\p{L}\p{N}])(?=[?!])", " ");
                if (text.Length > 0) lock (words) words.Add(text);
            });
        }

        async void FinishDictation(bool send)
        {
            sendSaid |= send;
            if (recorder == null) return;  // already on its way
            var microphone = recorder;
            var mine = writingCancel;
            var words = said;
            var chat = dictated;
            recorder = null;
            if (writing == null) writing = Task.FromResult(0);
            ShowDictation();
            string problem = null;
            try
            {
                await Task.Run(() => microphone.Stop(true));
                if (mine.IsCancellationRequested) return;
                if (microphone.Heard) WriteDown(microphone.Take(true));
                await writing;
            }
            catch (OperationCanceledException) { return; }
            catch (VoiceProblem e) { problem = e.Message; }
            if (mine != writingCancel || mine.IsCancellationRequested) return;
            writing = null;
            if (voiceDownload == null) voiceTimer.Stop();
            Insert(chat, string.Join(" ", words));
            if (problem != null) Tell(problem);
            else if (!microphone.Heard) Tell(Lang.T("Perlia n’a rien entendu. Vérifiez que le micro est branché et qu’il n’est pas coupé."), true);
            else if (words.Count == 0) Tell(Lang.T("Aucun mot reconnu. Parlez un peu plus fort, ou plus près du micro."));
            ShowDictation();
            Refresh();
            if (sendSaid && words.Count > 0 && problem == null && chat == current && answering == null && sendButton.IsEnabled) Send();
        }

        // Where the caret is, with the space that is needed on each side.
        void Insert(Chat chat, string text)
        {
            if (text.Length == 0) return;
            saidQuestion = true;
            if (chat != current) { chat.Draft += (chat.Draft.Length == 0 || char.IsWhiteSpace(chat.Draft.Last()) ? "" : " ") + text; return; }
            int at = inputBox.SelectionStart;
            var all = inputBox.Text;
            string before = all.Substring(0, at), after = all.Substring(at + inputBox.SelectionLength);
            if (before.Length > 0 && !char.IsWhiteSpace(before.Last())) text = " " + text;
            if (after.Length > 0 && !char.IsWhiteSpace(after[0])) text += " ";
            inputBox.SelectedText = text;  // so that Ctrl+Z takes it back
            inputBox.CaretIndex = at + text.Length;
            inputBox.Focus();
        }

        void CancelDictation()
        {
            if (!Dictating) return;
            var microphone = recorder;
            recorder = null;
            writing = null;
            writingCancel.Cancel();
            if (microphone != null) Task.Run(() => microphone.Stop(false));
            if (voiceDownload == null) voiceTimer.Stop();
            ShowDictation();
            Refresh();
        }

        // Below the question: what the dictation has to say, until it is used again. "blocked": the settings of Windows may help.
        void Tell(string text, bool blocked = false)
        {
            voiceNote.Inlines.Clear();
            voiceNote.Tag = text;
            if (text != null)
            {
                voiceNote.Inlines.Add(text);
                if (blocked)
                {
                    var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(Lang.T("Ouvrir les réglages du micro")));
                    link.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Accent");
                    link.Click += (s, e) => OpenSettings("ms-settings:privacy-microphone");
                    voiceNote.Inlines.Add(" ");
                    voiceNote.Inlines.Add(link);
                }
            }
            ShowDictation();
        }

        void ShowDictation()
        {
            bool on = recorder != null, busy = !on && writing != null;
            var part = voiceDownload == null ? null : ((int)(100.0 * voiceDownload.Done / voiceDownload.Total)).ToString(Lang.Culture);
            micButton.IsChecked = on;
            micButton.IsEnabled = !busy;
            micButton.Content = on ? Lang.T("Terminer") : busy ? Lang.T("Transcription…") : part != null ? Lang.T("Dictée : {0} %", part) : Lang.T("Dicter");
            micButton.ToolTip = part != null ? Lang.T("Le modèle de dictée se télécharge. Cliquez pour arrêter : la suite reprendra où elle en était.") : Lang.T("Parlez au lieu d’écrire (Ctrl+D). Rien ne quitte ce PC.");
            System.Windows.Automation.AutomationProperties.SetName(micButton, on ? Lang.T("Terminer la dictée") : (string)micButton.Content);
            voiceMeter.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            voicePanel.Visibility = on || reader != null || voiceNote.Tag != null ? Visibility.Visible : Visibility.Collapsed;
            if (on)
            {
                voiceLevel.Width = voiceMeter.Width * recorder.Level;
                int seconds = (int)recorder.Seconds;
                var line = recorder.Listening ? Lang.T("Je vous écoute… {0}. Échap pour annuler.", seconds / 60 + ":" + (seconds % 60).ToString("00")) : Lang.T("Le micro s’allume…");
                if (voiceNote.Text != line) voiceNote.Text = line;
            }
            else if (voiceNote.Tag == null) voiceNote.Text = reader != null ? Lang.T("Lecture à voix haute. Échap pour arrêter.") : "";
            dictationNote.Text = part != null ? Lang.T("Téléchargement du modèle : {0} %.", part)
                               : Dictation.Ready(VoiceFolder) ? Lang.T("Prête. Le modèle occupe {0} sur ce PC. Votre voix n’est ni envoyée ni enregistrée.", ModelDownload.Size(Dictation.Size))
                                                              : Lang.T("Parlez, et Perlia écrit. Il faut télécharger une fois un modèle de {0}. Ensuite, tout se passe sur ce PC, sans Internet.", ModelDownload.Size(Dictation.Size));
            dictationButton.Content = part != null ? Lang.T("Arrêter") : Dictation.Ready(VoiceFolder) ? Lang.T("Supprimer le modèle") : Lang.T("Télécharger");
            if (on != heard) { heard = on; Refresh(); }
        }

        bool heard;  // the last state of the microphone that the buttons show

        void CloseVoice()
        {
            StopReading();
            CancelDictation();
            if (voiceDownload != null) voiceDownload.Stop();
        }
    }
}
