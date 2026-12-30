// Downloads the model from Hugging Face, for a PC that does not have it yet. The files are named here with their size
// and SHA-256, those the engine was tested with: anything else is refused, wherever it comes from.
// An interrupted download goes on where it stopped, also after the PC was switched off.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace Perlia
{
    // What stops the download until the user does something. The message completes "Le téléchargement s’est arrêté : ".
    sealed class DownloadProblem : Exception { public DownloadProblem(string message) : base(message) { } }

    sealed class ModelDownload
    {
        internal struct Item { public string Owner, Folder, Path, Hash, Address; public long Size; }  // Address: of a file from elsewhere than Hugging Face

        public const string ModelName = "Qwen4-35B-A3B-NVFP4", DraftName = "Qwen4-35B-A3B-Dflash2", UnguardedName = "Qwen4-35B-A3B-UNCENSORED-NVFP4";
        internal const string Partial = ".partial";
        const int Lanes = 4;                  // files at once: a single connection is often slower than the line
        const long Unsafe = 16L << 20;        // written since the last flush: a power cut can leave zeros there
        const long Margin = 2L << 30;         // left free on the disk
        const int DiskFull = unchecked((int)0x80070070);

        static readonly Dictionary<string, string> Revisions = new Dictionary<string, string>
        {
            { DraftName, "162f0a55c9d0649a91eaf7d4514df15f6c5c95c8" }, { ModelName, "b5e5f103d0413640b83981af5b9cb932fd0e6d53" },
            { UnguardedName, "d5c7e9e04dd78be803bea6836f82159aa1dc822e" },
            { "parakeet-GGUF", "35156454d1a39de06863303dd209fd2bed6ee079" },  // the dictation: see Voice.cs
            { "kyutai/pocket-tts-without-voice-cloning", "0fc18535ef60b43603130f82832a2b6dbbe6b04b" },  // the natural voices: see Natural.cs
            // The pictures: see Picture.cs
            { "leejet/Z-Image-Turbo-GGUF", "c61c0e422dc8b541b7548cf33a4ef8302b0f8085" }, { "unsloth/Qwen3-4B-GGUF", "22c9fc8a8c7700b76a1789366280a6a5a1ad1120" },
            { "Comfy-Org/Z-Image-Turbo", "6fc90a3b1b653e935a0d175e260736de25b84df5" }, { "leejet/FLUX.2-klein-4B-GGUF", "3b1f5a9dc3abb32238b053aeb3d823c30afdacbd" },
            { "black-forest-labs/FLUX.2-klein-4B", "e7b7dc27f91deacad38e78976d1f2b499d76a294" }
        };

        // The small model comes first: the program is ready as soon as the large one is complete.
        static readonly Item[] Files = Parse("RadixArk/", DraftName, @"
LICENSE 11539 233865af62bb52d7674c43c1478f1744c9022aee9561085296fdfbc7d1b384ea
config.json 2072 62812584d0cb5a1824a8141d7996cd546a97df952fe785a8e6e0c07e96a0801f
model.safetensors 790326352 50dd263ecee4e8e8ec26c1a7c3d3b9630450305483c35cad2f4b60cb7ad3dc9d").Concat(Parse("RadixArk/", ModelName, @"
LICENSE 11544 bbedc3fda3305820b977265f01b8619d87570a6739de3a5582c3464840f1e57a
config.json 26083 a8ef46632c62dbc4a69372d806da844df0a7add1da899a8c9d4b973666f684e7
configuration.json 29 8fa209ef18ac53dea0c47cf8d6f4e92c907565a4971bee413c1772e314a251fa
generation_config.json 201 fd7aeda4b1c5c23c80381ab32a06bde66a1da9a0266a3ae75eff7395c83a09fc
hf_quant_config.json 19278 dacf3dea8f63a9bc102a4b87368266b19af6a5d1a15284921ce8e1f2902fe228
model-00001-of-00011.safetensors 4320101152 566336d97ebfd9aeb83093cf024d40a73240790201dc6c4010e3aa442f189f63
model-00002-of-00011.safetensors 4320101160 8cb0444328c504137fca8ade50c3b4a9f6220cdd94c4a41e25a0bd77d30d5ab5
model-00003-of-00011.safetensors 4320101160 af172e98b6e71431dcaf0ce3c54c418af3b5771703d15d6bb11c19e52de9d35a
model-00004-of-00011.safetensors 4320101168 082608a9178ef1ef898637e4efcdf538db94a22257f704cc9d359254e13950f3
model-00005-of-00011.safetensors 3200074952 8fbb9547980711d6650a4711561d72df9495c657912726d5c567cf24070a970b
model-00006-of-00011.safetensors 5001858732 ffb28872f4e6b7ded5d607543b3efe7a2e4227997cd6688b8d3a22da18c4899f
model-00007-of-00011.safetensors 5003655704 a9c6ee89bdf9226257a667c6dde66d8a9ae981f1ae8282a8c8937439642b5bd3
model-00008-of-00011.safetensors 4985053736 44312db528b88f06f84f33a2b18a5c8635ecbfa9d56fbfb10ab4474d2564239d
model-00009-of-00011.safetensors 5003360472 268bd47f06b70c160ecd70a151e2ed5cc18c30af3c3b3f939b7841445fc8a307
model-00010-of-00011.safetensors 4783456968 090252248c2837f16c172572f091256ec74f6af20f6911c111b66f9273f3168e
model-00011-of-00011.safetensors 1620050576 367f88bb517355a26207ba4414cec3eca215340f5c0816bf7f2e21a9f29dade5
model.safetensors.index.json 13708825 d9a3a102b669ec1be69fb9fd532e4f8dab63a6505240c677ae3a276ab215294c
preprocessor_config.json 476 87f21cf5bc2c54d3932ae6f9c1a7a7bae4fa08f622a78b92242ff291f1aaad3b
processor_config.json 132 7d9a7834fe6f1b1510142f99002d51cef1654761976925642f08997b4dc276af
tiktoken.model 4827458 0962a705e31bbe4a227efd28017240ad97378a5aeb16ea0fa0b818048dda7315
tokenizer-compat/chat_template.jinja 11897 33d8fe1cbc49b3320af4afe54b00b9cb14dbf26745e2284fa601bbf46eb958e0
tokenizer-compat/merges.txt 3600846 c816d8f77053cf52c4e3f7eca130460b3f6cc72c1eac31bb0251db38a86a75dd
tokenizer-compat/tokenizer.json 13305274 acfb8b5f1aefe5b6705cb33f4bd82e0525efcd6c26658f26a15397696983262e
tokenizer-compat/tokenizer_config.json 8645 316eca8075beddb07a7b31357de252d0a208b9e550d44ec723459e46c8dafda9
tokenizer-compat/vocab.json 6970804 af00aa80af1c7596b813f6f4123ffc70791aeafcf903f66dc5506cf8d93b7b42
tokenizer_config.json 7334 905ca410d792e6ac350c8b3047f49ea51ab5e9a2e83f054226a68cf458112d15
video_preprocessor_config.json 471 c84e9c5e79d3d05b7cdd19362a03d9b41cc1cc1af4c41b7ddabe399c1628a85a")).Concat(Parse("dealignai/", UnguardedName, @"
LICENSE 12085 79facc322e818def944974bb425f9418079137940d9ad16a8a20ddb696d6c5d6
LICENSE.upstream 11544 bbedc3fda3305820b977265f01b8619d87570a6739de3a5582c3464840f1e57a
config.json 26083 ced06c3eaf3e688100385c95d014a27118fa496666cf42ff998b73cdcca5ffa5
configuration.json 29 8fa209ef18ac53dea0c47cf8d6f4e92c907565a4971bee413c1772e314a251fa
generation_config.json 201 fd7aeda4b1c5c23c80381ab32a06bde66a1da9a0266a3ae75eff7395c83a09fc
hf_quant_config.json 5059 3849d06de4e6199bb3160d9069b10622649d071b5fe2bdab00e2a537012aa720
model-00001-of-00011.safetensors 4160097564 bfcb6f29e0f10783441b635b8181df87851c82a287efc69a3e03cab45b0fa445
model-00002-of-00011.safetensors 4160097448 0aff413abe4c75b19fb4b40067a35d3510610413bac5b53417edc5e9baf50640
model-00003-of-00011.safetensors 4160097448 cfd375a077c095b21684daaca6690ffce595f102743a864bbbc9f9f43166f00d
model-00004-of-00011.safetensors 4160097448 dbfb6799beeec4f188af52e655448f0f02f670bca3cc8e89308c895171ec4a7a
model-00005-of-00011.safetensors 3840089976 2067f31968d8a63a3607e25807d7735624bd65f85d3e04c37f7d06121cc6c049
model-00006-of-00011.safetensors 4796508768 1a93b320dc8df7da302466ae7f9b17a2dbc0280b577de9825f5d2b154cb5fd4d
model-00007-of-00011.safetensors 3464754824 0d9f5b618438140d8a89743f06ab3f73a1fdff9b4d90eb5fd41a98ae6cd0e7dd
model-00008-of-00011.safetensors 4534004816 768ea63d6dac1da34483583c84d794486a496eadfd04e55cf1dd5be2e9aacd80
model-00009-of-00011.safetensors 4534035536 7043edb301304f0b491434fb27a8bcbfd272b157f6ad2d4063cec47b4fbb9c53
model-00010-of-00011.safetensors 4534035536 c92f2858f981947a0976ebdcd73f7373b649a1042b37519a9d1a07d82b0c40fc
model-00011-of-00011.safetensors 4534035536 ebb03fa83c47fd8c2ae5e4a96de4e2cbd4206c60f04886f46943a82860113d33
model.safetensors.index.json 13708824 10df88487ce1085ebb09e806ec148d6787e1d177a7cee67fa5acbef8a9933565
preprocessor_config.json 476 87f21cf5bc2c54d3932ae6f9c1a7a7bae4fa08f622a78b92242ff291f1aaad3b
processor_config.json 132 7d9a7834fe6f1b1510142f99002d51cef1654761976925642f08997b4dc276af
tiktoken.model 4827458 0962a705e31bbe4a227efd28017240ad97378a5aeb16ea0fa0b818048dda7315
tokenizer-compat/chat_template.jinja 11897 33d8fe1cbc49b3320af4afe54b00b9cb14dbf26745e2284fa601bbf46eb958e0
tokenizer-compat/merges.txt 3600846 c816d8f77053cf52c4e3f7eca130460b3f6cc72c1eac31bb0251db38a86a75dd
tokenizer-compat/tokenizer.json 13305274 acfb8b5f1aefe5b6705cb33f4bd82e0525efcd6c26658f26a15397696983262e
tokenizer-compat/tokenizer_config.json 8645 316eca8075beddb07a7b31357de252d0a208b9e550d44ec723459e46c8dafda9
tokenizer-compat/vocab.json 6970804 af00aa80af1c7596b813f6f4123ffc70791aeafcf903f66dc5506cf8d93b7b42
tokenizer_config.json 7334 905ca410d792e6ac350c8b3047f49ea51ab5e9a2e83f054226a68cf458112d15
video_preprocessor_config.json 471 c84e9c5e79d3d05b7cdd19362a03d9b41cc1cc1af4c41b7ddabe399c1628a85a")).ToArray();

        static IEnumerable<Item> Parse(string owner, string folder, string list)
        {
            return list.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split(' '))
                       .Select(p => new Item { Owner = owner, Folder = folder, Path = p[0], Size = long.Parse(p[1]), Hash = p[2] });
        }

        // ---- What is on the disk ----

        // The first file missing from a folder of the model, or null. A file has its name only once it is complete.
        public static string Missing(string folder, string name = ModelName)
        {
            if (folder.Length == 0) return name;
            return Files.Where(f => f.Folder == name && Needed(f.Path)).Select(f => f.Path).FirstOrDefault(p =>
            {
                try { return !File.Exists(Path.Combine(folder + "\\", p)); }
                catch (ArgumentException) { return true; }  // not a path
            });
        }

        // The model without guardrails (see Unguarded.cs), wherever the user has put it. Its files have the names of the usual model: only their sizes differ.
        public static bool Unguarded(string folder)
        {
            var first = Files.First(f => f.Folder == UnguardedName && f.Path.EndsWith(".safetensors", StringComparison.Ordinal));
            try { return folder.Length > 0 && Length(Path.Combine(folder + "\\", first.Path)) == first.Size; }
            catch (ArgumentException) { return false; }  // not a path
        }

        static bool Needed(string path)
        {
            return path.EndsWith(".safetensors", StringComparison.Ordinal) || path == "config.json" || path == "tiktoken.model" || path == "tokenizer_config.json";
        }

        static long Length(string path)
        {
            var file = new FileInfo(path);
            return file.Exists ? file.Length : -1;
        }

        // How much of a file begun earlier is used again.
        static long Kept(long length, long size) { return length > size ? 0 : Math.Max(0, length - Unsafe); }

        // The folder "Models" of the disk that suits best: large enough, not a hard disk, the one of Windows if possible.
        public static string Suggest(string name = ModelName)
        {
            var system = Path.GetPathRoot(Environment.SystemDirectory);
            long needed = Files.Where(f => f.Folder == name || f.Folder == DraftName).Sum(f => f.Size) + Margin;
            var best = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady && d.DriveFormat != "FAT32")
                .OrderByDescending(d => d.AvailableFreeSpace >= needed).ThenBy(d => IsHardDisk(d.Name) == true)
                .ThenByDescending(d => d.Name.Equals(system, StringComparison.OrdinalIgnoreCase)).ThenByDescending(d => d.AvailableFreeSpace).FirstOrDefault();
            return Path.Combine(best == null ? system : best.Name, "Models");
        }

        // -1 when it is not known, as for a network folder.
        public static long Free(string folder)
        {
            try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))).AvailableFreeSpace; }
            catch (Exception e)
            {
                if (e is ArgumentException || e is IOException || e is UnauthorizedAccessException || e is NotSupportedException) return -1;
                throw;
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle device, uint code, int[] input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);

        // Whether the disk has a moving head. Null when Windows does not say.
        public static bool? IsHardDisk(string path)
        {
            const uint AnyShare = 3, OpenExisting = 3, QueryProperty = 0x2D1400;
            var drive = Regex.Match(path, "^([A-Za-z]):");
            if (!drive.Success) return null;
            using (var device = CreateFile(@"\\.\" + drive.Value, 0, AnyShare, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero))
            {
                var answer = new byte[12];  // version, size, seek penalty
                int length;
                return !device.IsInvalid && DeviceIoControl(device, QueryProperty, new[] { 7, 0, 0 }, 12, answer, answer.Length, out length, IntPtr.Zero) && length >= 9
                       ? answer[8] != 0 : (bool?)null;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MemoryStatus { public int Size, Load; public ulong Total, Free, A, B, C, D, E; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

        // Bytes of RAM, 0 if Windows does not say.
        public static long Memory()
        {
            long free;
            return Memory(out free);
        }

        public static long Memory(out long free)
        {
            var memory = new MemoryStatus { Size = Marshal.SizeOf(typeof(MemoryStatus)) };
            GlobalMemoryStatusEx(ref memory);
            free = (long)memory.Free;
            return (long)memory.Total;
        }

        // What an error of the engine says about the graphics card, or null.
        public static string CardProblem(string error)
        {
            if (Regex.IsMatch(error, "vulkan-1.dll not available|Vulkan 1.3 symbols missing|vkCreateInstance failed"))
                return Lang.T("Le pilote de la carte graphique est absent ou trop ancien. Installez le dernier pilote du fabricant de la carte, puis rouvrez Perlia.");
            // "found: NVIDIA GeForce GTX 1070 (no FP16)": the first card of the PC and what it lacks.
            var found = Regex.Match(error, @"no discrete Vulkan 1\.3 GPU.*?; found: (.+?) \((no |subgroupSize=|Vulkan )[^)]*\)(?=,|\s|$)");
            if (found.Success)
            {
                var card = Regex.Replace(found.Groups[1].Value, @"\s+", " ");
                return found.Groups[2].Value == "Vulkan "
                    ? Lang.T("Le pilote de votre carte graphique, {0}, est trop ancien. Installez le dernier pilote de son fabricant, puis rouvrez Perlia. Si rien ne change, la carte est trop ancienne.", card)
                    : Lang.T("Votre carte graphique, {0}, est trop ancienne pour le moteur de Perlia. Il faut par exemple une Radeon RX 6000, une GeForce RTX 20 ou une carte plus récente, avec 8 Go de mémoire ou plus.", card);
            }
            return error.Contains("no discrete Vulkan 1.3 GPU")
                ? Lang.T("Perlia n’a pas trouvé de carte graphique compatible. Il en faut une séparée du processeur, avec 8 Go de mémoire ou plus et un pilote à jour.") : null;
        }

        // Has the engine try the graphics card, without the model. Null if it cannot run.
        public static string Try(string engine, out int code)
        {
            code = -1;
            var said = new System.Text.StringBuilder();
            try
            {
                using (var p = new Process
                {
                    StartInfo = new ProcessStartInfo(engine, "check")
                    {
                        UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                        StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8
                    }
                })
                {
                    DataReceivedEventHandler receive = (s, e) => { if (e.Data != null) lock (said) said.AppendLine(e.Data); };
                    p.OutputDataReceived += receive;
                    p.ErrorDataReceived += receive;
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(30000)) { p.Kill(); return null; }
                    p.WaitForExit();  // for the last lines
                    code = p.ExitCode;
                }
            }
            catch (System.ComponentModel.Win32Exception) { return null; }
            catch (InvalidOperationException) { return null; }  // it ended meanwhile
            return said.ToString();
        }

        // What on this PC could make the model unusable or slow, to say before 44 GB are downloaded for nothing. Null if nothing is known.
        // "unfit": the model cannot start.
        public static string Doubts(string engine, out bool unfit)
        {
            unfit = false;
            int code;
            var answer = Try(engine, out code);
            if (answer == null || code == 2) return null;  // 2: an engine that does not know this command
            if (code != 0)
            {
                unfit = true;
                return CardProblem(answer) ?? Lang.T("L’essai de la carte graphique a échoué. Installez le dernier pilote du fabricant de la carte, puis rouvrez Perlia.");
            }
            var card = Regex.Replace(Regex.Match(answer, "(?m)^card=(.*?)\r?$").Groups[1].Value, @"\s+", " ");
            long size;
            if (card.Length == 0 || !long.TryParse(Regex.Match(answer, "(?m)^vram_mib=(\\d+)").Groups[1].Value, out size)) return null;
            size <<= 20;
            long memory = Memory();
            // A little less than the size on the box is normal: some is reserved.
            if (size < 7L << 30) return Lang.T("Votre carte graphique, {0}, a {1} de mémoire. Il en faut 8 Go : le modèle risque de ne pas démarrer.", card, Size(size));
            if (memory > 0 && memory < 15L << 30)
                return Lang.T("Ce PC a {0} de mémoire vive. Le modèle est prévu pour 16 Go : il risque de ne pas démarrer.", Size(memory));
            var ask = Regex.IsMatch(card, "AMD|Radeon") ? null : " " + Lang.T("Perlia n’a encore été essayé sous Windows que sur des cartes AMD. Dites-nous ce que cela donne sur la vôtre, même si tout va bien : Aide, « Signaler un problème ».");
            if (size < 15L << 30) return Lang.T("Votre carte graphique, {0}, a {1} de mémoire. Le modèle y tient, mais il répondra moins vite qu’avec 16 Go.", card, Size(size)) + ask;
            return ask == null ? null : Lang.T("Votre carte graphique, {0}, semble convenir.", card) + ask;
        }

        // As in the Windows Explorer.
        public static string Size(long bytes)
        {
            double size = bytes / (double)(1 << 30);
            return bytes < 1 << 30 ? Lang.T("{0} Mo", bytes >> 20) : Lang.T("{0} Go", size.ToString(size < 100 ? "0.0" : "0", Lang.Culture));
        }

        // ---- The download ----

        readonly string parent, source, name;
        readonly Item[] items;
        readonly CancellationTokenSource cancel = new CancellationTokenSource();
        readonly HttpWebRequest[] active = new HttpWebRequest[Lanes];
        internal int Patience = 60000;  // milliseconds without a byte
        long done, fetched;
        readonly string[] troubles = new string[Lanes];  // of each connection, until it brings something
        int checking;
        Exception problem;

        // The folders of the model and of the small one, "draft", are made in "parent".
        public ModelDownload(string parent, string name, bool draft = true)
            : this(parent, "https://huggingface.co/", Files.Where(f => f.Folder == name || draft && f.Folder == DraftName).ToArray()) { this.name = name; }

        internal ModelDownload(string parent, string source, Item[] items)
        {
            this.parent = parent;
            this.source = source;
            this.items = items;
            done = items.Sum(f => Has(f) ? f.Size : Kept(Length(Target(f) + Partial), f.Size));
        }

        public string Model { get { return Path.Combine(parent, name); } }
        public string Draft { get { return Path.Combine(parent, DraftName); } }
        public long Total { get { return items.Sum(f => f.Size); } }
        public long Done { get { return Interlocked.Read(ref done); } }        // on the disk
        public long Fetched { get { return Interlocked.Read(ref fetched); } }  // from the network since the start, for the speed
        public bool Checking { get { return Volatile.Read(ref checking) > 0; } }

        // Why a connection brings nothing, while it is tried again. Null otherwise.
        public string Trouble { get { return troubles.FirstOrDefault(t => t != null); } }

        // Whether some of it is on the disk, and whether nothing is missing.
        public bool Begun { get { return items.Any(f => Has(f) || Length(Target(f) + Partial) >= 0); } }
        public bool Complete { get { return items.All(Has); } }

        // Erases the files of this download, and the folders that are then empty.
        public void Remove()
        {
            foreach (var item in items)
            {
                var target = new FileInfo(Target(item));
                if (Has(item)) target.Delete();
                if (target.Directory.Exists) File.Delete(target.FullName + Partial);
                for (var folder = target.Directory; folder.Exists && folder.FullName.Length > Path.GetFullPath(parent).TrimEnd('\\').Length && !folder.EnumerateFileSystemInfos().Any(); folder = folder.Parent) folder.Delete();
            }
        }

        string Target(Item item) { return Path.Combine(parent, item.Folder.Replace('/', '\\'), item.Path.Replace('/', '\\')); }
        bool Has(Item item) { return Length(Target(item)) == item.Size; }

        public void Stop()
        {
            cancel.Cancel();
            foreach (var request in active) if (request != null) request.Abort();  // a read in progress does not see the token
        }

        // Ends when every file is there. Otherwise DownloadProblem, or OperationCanceledException after Stop.
        public async Task Run()
        {
            await Task.Run(() => Prepare());
            var queue = new ConcurrentQueue<Item>(items.Where(f => !Has(f)));
            await Task.WhenAll(Enumerable.Range(0, Lanes).Select(lane => Task.Factory.StartNew(() =>
            {
                try
                {
                    Item item;
                    while (queue.TryDequeue(out item)) Get(item, lane);
                }
                catch (Exception e)
                {
                    if (!cancel.IsCancellationRequested) Interlocked.CompareExchange(ref problem, e, null);
                    Stop();
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)));
            if (problem != null) throw Explain(problem);
            cancel.Token.ThrowIfCancellationRequested();
        }

        void Prepare()
        {
            try
            {
                foreach (var folder in items.Select(f => Path.GetDirectoryName(Target(f))).Distinct()) Directory.CreateDirectory(folder);
                var drive = Path.GetPathRoot(Path.GetFullPath(parent));
                if (Regex.IsMatch(drive, "^[A-Za-z]:") && new DriveInfo(drive).DriveFormat == "FAT32")
                    throw new DownloadProblem(Lang.T("le disque {0} est au format FAT32, qui n’accepte pas de fichiers aussi gros. Choisissez un autre disque", drive.TrimEnd('\\')));
                long free = Free(parent), lacking = Total - Done + Margin - free;
                if (free >= 0 && lacking > 0 && Done < Total)
                    throw new DownloadProblem(Lang.T("il manque {0} sur le disque {1}. Libérez de la place ou choisissez un autre dossier", Size(lacking), drive.TrimEnd('\\')));
            }
            catch (Exception e) { throw Explain(e); }
        }

        static Exception Explain(Exception e)
        {
            if (e is DownloadProblem) return e;
            if (e.HResult == DiskFull) return new DownloadProblem(Lang.T("le disque est plein. Libérez de la place, puis reprenez"));
            if (e is UnauthorizedAccessException) return new DownloadProblem(Lang.T("Windows refuse d’écrire dans ce dossier. Choisissez-en un autre"));
            if (e is IOException || e is ArgumentException || e is NotSupportedException) return new DownloadProblem(e.Message.Trim().TrimEnd('.'));
            return e;
        }

        void Get(Item item, int lane)
        {
            string target = Target(item), part = target + Partial;
            for (int round = 0; !Fill(item, part, lane); round++)
                if (round == 1) throw new DownloadProblem(Lang.T("« {0} » est arrivé abîmé deux fois. Réessayez plus tard", item.Path));
            File.Delete(target);  // one of another size
            File.Move(part, target);
        }

        // Brings a file to its full size. False if its content is not the expected one: it is then emptied.
        bool Fill(Item item, string part, int lane)
        {
            using (var disk = new FileStream(part, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 1 << 20))
            using (var hash = item.Hash.Length == 40 ? (HashAlgorithm)new SHA1Cng() : new SHA256Cng())  // Google only publishes the first for its tools
            {
                var buffer = new byte[1 << 20];
                long at = 0, kept = Kept(disk.Length, item.Size), flushed;
                disk.SetLength(kept);
                Interlocked.Increment(ref checking);
                try
                {
                    while (at < kept)
                    {
                        cancel.Token.ThrowIfCancellationRequested();
                        int n = disk.Read(buffer, 0, buffer.Length);
                        hash.TransformBlock(buffer, 0, n, null, 0);
                        at += n;
                    }
                }
                finally { Interlocked.Decrement(ref checking); }
                flushed = at;
                for (int failures = 0; at < item.Size; )
                {
                    long before = at;
                    try
                    {
                        using (var response = Open(item, at, lane))
                        using (var body = response.GetResponseStream())
                        {
                            if (at > 0 && response.StatusCode != HttpStatusCode.PartialContent)
                            {
                                // This server only sends whole files.
                                Interlocked.Add(ref done, -at);
                                disk.SetLength(0);
                                hash.Initialize();
                                at = before = flushed = 0;
                            }
                            while (at < item.Size)
                            {
                                int n = Receive(body, buffer, (int)Math.Min(buffer.Length, item.Size - at));
                                troubles[lane] = null;
                                disk.Write(buffer, 0, n);
                                hash.TransformBlock(buffer, 0, n, null, 0);
                                at += n;
                                Interlocked.Add(ref done, n);
                                Interlocked.Add(ref fetched, n);
                                if (at - flushed < Unsafe - buffer.Length) continue;  // the next piece must not go past it
                                disk.Flush(true);
                                flushed = at;
                            }
                        }
                    }
                    catch (Cut cut)
                    {
                        cancel.Token.ThrowIfCancellationRequested();
                        failures = at > before ? 1 : failures + 1;
                        troubles[lane] = cut.Message;
                        cancel.Token.WaitHandle.WaitOne(failures == 1 ? 1000 : failures < 4 ? 5000 : 20000);
                        cancel.Token.ThrowIfCancellationRequested();
                    }
                }
                disk.Flush(true);
                hash.TransformFinalBlock(buffer, 0, 0);
                if (string.Concat(hash.Hash.Select(b => b.ToString("x2"))) == item.Hash) return true;
                Interlocked.Add(ref done, -item.Size);
                disk.SetLength(0);
                return false;
            }
        }

        // The connection failed or stopped: worth another try.
        sealed class Cut : Exception { public Cut(string message) : base(message) { } }

        static int Receive(Stream body, byte[] buffer, int most)
        {
            int n;
            try { n = body.Read(buffer, 0, most); }
            catch (Exception e)
            {
                if (e is IOException || e is WebException || e is ObjectDisposedException) throw new Cut(Lang.T("la connexion a été coupée"));
                throw;
            }
            if (n == 0) throw new Cut(Lang.T("la connexion a été coupée"));
            return n;
        }

        HttpWebResponse Open(Item item, long from, int lane)
        {
            var address = new Uri(item.Address ?? source + item.Owner + item.Folder + "/resolve/" + Revisions[item.Folder] + "/" + item.Path);
            var site = item.Address == null ? "Hugging Face" : address.Host.Replace("www.", "");
            bool local = address.IsLoopback;  // in tests
            for (int hop = 0; hop < 6; hop++)
            {
                var request = (HttpWebRequest)WebRequest.Create(address);
                request.ServicePoint.ConnectionLimit = 2 * Lanes;
                request.AllowAutoRedirect = false;  // followed here, to stay on https
                request.UserAgent = "model-downloader/1.0";
                request.Timeout = 30000;
                request.ReadWriteTimeout = Patience;
                if (from > 0) request.AddRange(from);
                active[lane] = request;
                cancel.Token.ThrowIfCancellationRequested();  // Stop may have come before the line above
                HttpWebResponse response;
                try { response = (HttpWebResponse)request.GetResponse(); }
                catch (WebException e) { throw Refusal(e, hop == 0, site); }
                int code = (int)response.StatusCode;
                if (code >= 300 && code < 400)
                {
                    var next = response.Headers["Location"];
                    response.Close();
                    if (next == null || !Uri.TryCreate(address, next, out address) || address.Scheme != "https" && !(local && address.IsLoopback))
                        throw new Cut(Lang.T("{0} a donné une réponse inattendue", site));
                    continue;
                }
                // A page of the network, asking to sign in for example, is not the file.
                bool part = code == 206, expected = part ? response.Headers["Content-Range"] == "bytes " + from + "-" + (item.Size - 1) + "/" + item.Size
                                                         : code == 200 && (response.ContentLength == item.Size || response.ContentLength < 0 && item.Size < Unsafe);
                if (expected) return response;
                response.Close();
                throw new Cut(Lang.T("{0} a donné une réponse inattendue", site));
            }
            throw new Cut(Lang.T("{0} a donné une réponse inattendue", site));
        }

        static Exception Refusal(WebException e, bool first, string site)
        {
            var response = e.Response as HttpWebResponse;
            if (response != null)
            {
                int code = (int)response.StatusCode;
                response.Close();
                if (first && (code == 401 || code == 403 || code == 404 || code == 410))
                    return new DownloadProblem(Lang.T("{0} refuse de donner le fichier (erreur {1}). Il a peut-être été retiré, ou ce réseau bloque le site", site, code));
                return new Cut(Lang.T("{0} est débordé ou en panne (erreur {1})", site, code));
            }
            switch (e.Status)
            {
                case WebExceptionStatus.TrustFailure:
                case WebExceptionStatus.SecureChannelFailure: return new Cut(Lang.T("la connexion sécurisée est refusée. Vérifiez la date du PC et votre antivirus"));
                case WebExceptionStatus.NameResolutionFailure:
                case WebExceptionStatus.ProxyNameResolutionFailure:
                case WebExceptionStatus.ConnectFailure: return new Cut(Lang.T("{0} est injoignable. Vérifiez votre connexion à Internet", site));
                default: return new Cut(Lang.T("la connexion a été coupée"));
            }
        }
    }
}
