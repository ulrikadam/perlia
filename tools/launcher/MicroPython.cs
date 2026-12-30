// Installs MicroPython on a board that does not have it, once the user agrees: the official program of micropython.org, sent to an
// ESP32 with esptool, or copied to a Raspberry Pi Pico that shows itself as a USB drive. What an ESP32 held is kept first (see
// Before.cs), and a button puts it back.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Perlia
{
    static class Firmware
    {
        public const string Version = "1.29.0";
        const string Tool = "5.7.0";  // of esptool, when no tool of Arduino brings it
        const string From = "https://micropython.org/resources/firmware/", Date = "20260824";

        // Name of the chip or of the board, name of the file, size and hash.
        static readonly string[][] known = @"
esp32 ESP32_GENERIC .bin 1790544 e67ad6015a0a504c1fec9aa9bbf589d0432ed28e62546f4f8dd8a147f8bd95f6
esp32s2 ESP32_GENERIC_S2 .bin 1535312 c7e30ea6978437432cbb6233886a8037db766e84d6ae844acb6ed20d00cf5873
esp32s3 ESP32_GENERIC_S3 .bin 1783296 1dd9dcd27ba2d6a1cb7f7b49a063f46d3d807d68b0151161233920228285e300
esp32c3 ESP32_GENERIC_C3 .bin 1754736 bf72ed9eb88ad3a8f49d02c3d371f9ea34c90a8a303aeb9e324d8efd4a2a655a
esp32c6 ESP32_GENERIC_C6 .bin 1967664 3688ba4e2c3949e639f5772e99fdb0efa1258b162a496133f78c108434195c89
pico RPI_PICO .uf2 680960 e1160e602e277d85920adb5fe741435edccba9ba6ecadc85fdab75252eeff4e9
pico_w RPI_PICO_W .uf2 1811456 f918c0a082c6daf53e27998b7f990ba5f065db2e298b21a34024532a20786794
pico2 RPI_PICO2 .uf2 661504 6bfc5d110f293870f60150468dfeec8aec5323b57415a0b9a86e6c334e876e93
pico2_w RPI_PICO2_W .uf2 1774080 c49c7ed93eb7eeaaa78436b17bd4329e5d4ccbaebc1e79503ad75e0a29c4530e".Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split(' ')).ToArray();

        static readonly ModelDownload.Item esptool = new ModelDownload.Item { Folder = "download", Path = "esptool.zip", Size = 64863105, Hash = "c97911246149141eab535b3a6dd5367cd3c16ba17098bce27ac6af780708c9e9",
            Address = "https://github.com/espressif/esptool/releases/download/v" + Tool + "/esptool-v" + Tool + "-windows-amd64.zip" };

        public static bool Known(string kind) { return known.Any(k => k[0] == kind); }

        static ModelDownload.Item Item(string kind)
        {
            var one = known.First(k => k[0] == kind);
            return new ModelDownload.Item { Folder = "micropython", Path = one[1] + "-" + Version + one[2], Size = long.Parse(one[3]), Hash = one[4], Address = From + one[1] + "-" + Date + "-v" + Version + one[2] };
        }

        public static string File(string place, string kind) { var item = Item(kind); return Path.Combine(place, item.Folder, item.Path); }

        // esptool: the one of the tools of Arduino for these boards, or the one that Perlia downloaded. Null if there is none.
        static string Esptool(string place)
        {
            foreach (var root in new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Arduino15"), Path.Combine(place, "d") })
            {
                var all = Path.Combine(root, @"packages\esp32\tools\esptool_py");
                var found = !Directory.Exists(all) ? null : Directory.GetDirectories(all).OrderByDescending(d => Path.GetFileName(d).PadLeft(12, '0'), StringComparer.Ordinal).Select(d => Path.Combine(d, "esptool.exe")).FirstOrDefault(System.IO.File.Exists);
                if (found != null) return found;
            }
            var own = Path.Combine(place, "esptool-" + Tool, "esptool.exe");
            return System.IO.File.Exists(own) ? own : null;
        }

        // What must be downloaded for a chip. Null if everything is there.
        public static ModelDownload Lacking(string place, string kind)
        {
            var items = new List<ModelDownload.Item> { Item(kind) };
            if (kind.StartsWith("esp", StringComparison.Ordinal) && Esptool(place) == null) items.Add(esptool);
            var download = new ModelDownload(place, null, items.ToArray());
            return download.Complete ? null : download;
        }

        // Unpacks what has been downloaded.
        public static void Install(string place)
        {
            var archive = Path.Combine(place, esptool.Folder, esptool.Path);
            if (Esptool(place) != null || !System.IO.File.Exists(archive)) return;
            var to = Path.Combine(place, "esptool-" + Tool, "esptool.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            using (var file = System.IO.File.OpenRead(archive))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
                foreach (var name in new[] { "LICENSE", "esptool.exe" })
                {
                    var entry = zip.Entries.FirstOrDefault(e => e.Name == name);
                    if (entry == null) continue;
                    var path = Path.Combine(Path.GetDirectoryName(to), name);
                    using (var from = entry.Open())
                    using (var fresh = System.IO.File.Create(path + ".new")) from.CopyTo(fresh);
                    System.IO.File.Delete(path);
                    System.IO.File.Move(path + ".new", path);
                }
            System.IO.File.Delete(archive);
        }

        // The memory of an ESP32, with MicroPython as its next program. Null without esptool.
        public static Memory Reach(string place, string kind)
        {
            var tool = Esptool(place);
            return tool == null ? null : Memory.Of(tool, kind, kind == "esp32" || kind == "esp32s2" ? 0x1000 : 0, File(place, kind));
        }

        // The drive of a Raspberry Pi Pico that waits for a program, and which one it is. Null if there is none.
        public static string Drive(out bool second)
        {
            second = false;
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Removable))
                try
                {
                    var about = Path.Combine(drive.Name, "INFO_UF2.TXT");
                    if (!drive.IsReady || !System.IO.File.Exists(about)) continue;
                    var name = Regex.Match(System.IO.File.ReadAllText(about), @"Board-ID:\s*(\S+)").Groups[1].Value;
                    if (name != "RPI-RP2" && name != "RP2350") continue;  // other boards use such a drive too
                    second = name == "RP2350";
                    return drive.Name;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            return null;
        }
    }

    sealed partial class Launcher
    {
        const string InstallTool =
            "[{'type':'function','function':{'name':'board_micropython','description':'Install MicroPython on a board that does not have it, after the approval of the user: ESP32, ESP32-S2, S3, C3, C6 or Raspberry Pi Pico. It takes the place of everything on the board. Only when the user wants Python on it.'," +
            "'parameters':{'type':'object','properties':{'port':{'type':'string','description':'Its port. Leave it out for a Pico that waits as a USB drive.'},'pico':{'type':'string','enum':['pico','pico_w','pico2','pico2_w'],'description':'For a Raspberry Pi Pico: which one. Ask the user if you do not know.'}},'required':[]}}}]";

        async Task<string> InstallPython(Chat chat, object arguments, Panel trail, List<object> done, int length, Action<string> wait, CancellationToken cancel)
        {
            var port = (Get(arguments, "port") as string ?? "").Trim();
            Board board;
            if (port.Length > 0) board = await At(port);
            else
            {
                var plugged = await Task.Run(() => Board.Plugged());
                board = plugged.FirstOrDefault(b => b.Waiting) ?? plugged.FirstOrDefault(b => b.Maker == "2E8A");
                if (board == null) throw new BoardProblem(Lang.T("Il manque le port de la carte, comme COM3"));
            }
            var chip = Known(board);
            if (chip != null && chip.Python || board.Usb == "2E8A:0005") return Lang.T("(MicroPython est déjà sur cette carte : sers-toi de board_program avec micropython.)");

            bool pico = board.Maker == "2E8A", second = false;
            string kind, drive = null;
            if (pico)
            {
                drive = await Task.Run(() => Firmware.Drive(out second));
                if (drive == null) return Lang.T("(La carte doit d’abord attendre un programme. Demande à l’utilisateur de la débrancher, de tenir son bouton BOOTSEL et de la rebrancher : un disque apparaît dans Windows. Rappelle ensuite board_micropython.)");
                kind = (Get(arguments, "pico") as string ?? "").Trim();
                if (!kind.StartsWith("pico", StringComparison.Ordinal) || !Firmware.Known(kind)) return Lang.T("(Demande à l’utilisateur le modèle de son Pico, écrit sur la carte, puis donne-le dans « pico » : pico, pico_w, pico2 ou pico2_w.)");
                if (kind.StartsWith("pico2", StringComparison.Ordinal) != second) return second ? Lang.T("(La puce de cette carte est celle d’un Pico 2 : c’est pico2 ou pico2_w.)") : Lang.T("(La puce de cette carte est celle d’un premier Pico : c’est pico ou pico_w.)");
            }
            else
            {
                var name = Regex.Match(ArduinoOf(board) ?? "", @"^([\w.-]+:[\w.-]+):(\w+)");
                if (!name.Success) return Lang.T("(Perlia ne sait pas encore quelle puce a cette carte. Appelle board_list avec identify = {0}, puis recommence.)", board.Port);
                kind = name.Groups[1].Value == "esp32:esp32" ? name.Groups[2].Value : "";
                if (!Firmware.Known(kind)) return Lang.T("(Perlia sait installer MicroPython sur les ESP32, ESP32-S2, S3, C3 et C6, et sur les Raspberry Pi Pico, mais pas sur cette carte. Un Arduino Uno, Nano ou Mega est trop petit pour lui : écris le programme pour Arduino.)");
            }

            var lacking = await Task.Run(() => Firmware.Lacking(BoardsPlace, kind), cancel);
            var details = new List<UIElement> { Hint(Lang.T("MicroPython {0} est le programme officiel qui fait tourner du Python sur cette carte.", Firmware.Version) + (lacking == null ? "" : " " + Lang.T("Perlia le télécharge d’abord sur micropython.org, avec l’outil qui l’envoie s’il manque : {0}.", ModelDownload.Size(lacking.Total + (1 << 20) - 1)))) };
            details.Add(pico ? Hint(Lang.T("Il remplace le programme de la carte, et Perlia ne sait pas copier l’ancien sur ce modèle de carte : il sera perdu."), "Warn")
                             : Hint(Lang.T("Il remplace tout ce que la carte contient. Perlia en garde d’abord une copie : un bouton vous permettra de la remettre.")));
            details.AddRange(Doubt(board));
            wait(Lang.T("En attente de votre accord…"));
            if (!await Consent(chat, trail, Lang.T("Le modèle demande votre accord pour installer MicroPython sur la carte {0}", Which(board)), details, cancel))
            {
                TellBoard(chat, trail, done, new Dictionary<string, object> { { "shown", Lang.T("Refusé : {0}", Lang.T("MicroPython sur la carte {0}", Which(board))) } });
                return BoardRefused;
            }
            Record(chat, "board");
            if (lacking != null)
                try
                {
                    using (cancel.Register(lacking.Stop))
                    {
                        var run = lacking.Run();
                        while (await Task.WhenAny(run, Task.Delay(500)) != run) wait(Lang.T("Téléchargement de MicroPython…") + " (" + Lang.T("{0} %", (int)(100.0 * lacking.Done / lacking.Total)) + ")");
                        await run;
                    }
                    cancel.ThrowIfCancellationRequested();
                    await Task.Run(() => Firmware.Install(BoardsPlace));
                }
                catch (DownloadProblem stop) { throw new BoardProblem(Lang.T("Le téléchargement s’est arrêté : {0}", stop.Message)); }
                catch (InvalidDataException) { throw new BoardProblem(Lang.T("Le fichier téléchargé est abîmé. Recommencez.").TrimEnd('.')); }

            string shown = Lang.T("MicroPython installé sur la carte {0}", Which(board));
            if (pico)
            {
                wait(Lang.T("Installation de MicroPython…"));
                var after = await Task.Run(() =>
                {
                    try { File.Copy(Firmware.File(BoardsPlace, kind), Path.Combine(drive, "micropython.uf2"), true); }
                    catch (IOException) { if (Directory.Exists(drive)) throw; }  // the board leaves as soon as it has everything
                    for (int i = 0; i < 40; i++)
                    {
                        if (cancel.WaitHandle.WaitOne(500)) cancel.ThrowIfCancellationRequested();
                        var back = Board.Plugged().FirstOrDefault(b => b.Usb == "2E8A:0005" && b.Port.Length > 0);
                        if (back != null) return back;
                    }
                    return null;
                }, cancel);
                TellBoard(chat, trail, done, new Dictionary<string, object> { { "shown", after == null ? Lang.T("MicroPython copié sur la carte, mais elle n’est pas revenue") : Lang.T("MicroPython installé sur la carte {0}", Which(after)) } });
                if (after == null) return Lang.T("(Le fichier est copié, mais la carte n’est pas revenue. Demande à l’utilisateur de la débrancher et de la rebrancher sans tenir le bouton, puis rappelle board_list.)");
                Note(after).Python = true;
                return Lang.T("(MicroPython est installé. La carte est maintenant sur {0} : sers-toi de board_program avec micropython.)", after.Port);
            }

            await Borrow(board);
            var memory = Firmware.Reach(BoardsPlace, kind);
            if (memory == null) throw new BoardProblem(Lang.T("L’outil qui envoie MicroPython manque"));
            var title = "micropython:" + kind;
            var former = await KeepFormer(chat, trail, done, board, title, memory, wait, cancel);
            if (former.Refused != null) return former.Refused;
            Action<string> telling = line => window.Dispatcher.BeginInvoke(new Action(() => { if (!cancel.IsCancellationRequested) wait(Lang.T("Installation de MicroPython…") + Percent(line)); }));
            telling("");
            Action<string, string> failure = (said, output) =>
            {
                Hold(chat, board, null);
                var bad = new Dictionary<string, object> { { "shown", said }, { "code", "" }, { "board", "firmware" }, { "failed", true }, { "output", output } };
                if (former.Old != null) bad["old"] = former.Old;
                TellBoard(chat, trail, done, bad);
            };
            PythonRun sent = former.Failed;
            try { if (sent == null) sent = await Task.Run(() => memory.Write(Back(board, cancel).Port, memory.Pieces(), telling, cancel, true), cancel); }
            catch (OperationCanceledException) { failure(Lang.T("Installation interrompue sur la carte {0}", Which(board)), ""); throw; }
            if (sent.Code != 0)
            {
                failure(Lang.T("MicroPython n’a pas pu être installé sur la carte {0}", Which(board)), Middle(sent.Text, 6000));
                return Lang.T("(L’installation a échoué.)") + "\n" + Middle(sent.Text, Math.Min(length, 5000)) + "\n" + Advice(sent.Text);
            }
            var step = new Dictionary<string, object> { { "code", "" }, { "board", "firmware" }, { "place", board.Place } };
            if (former.Old != null) step["old"] = former.Old;
            var note = Note(board);
            note.Python = true;
            note.Speed = 115200;
            var mine = Holding(board, title, Memory.NumberIn(sent.Text), await Task.Run(() => KeepPieces(chat, memory.Pieces())));
            Hold(chat, board, mine);
            step["new"] = mine;
            wait(Lang.T("Perlia vérifie que MicroPython répond…"));
            bool answers = false;
            Wire.Heard heard = null;
            try
            {
                answers = await Task.Run(() =>
                {
                    heard = Begin(Back(board, cancel), 115200, "esp32:esp32:" + kind, 4, () => memory, cancel);  // the first start prepares the place of its files
                    return Wire.HasPython(Back(board, cancel), cancel);
                }, cancel);
            }
            catch (BoardProblem problem) { step["output"] = problem.Message; }
            if (heard != null) step["output"] = Middle(heard.Text, 6000);
            if (!answers) note.Python = false;
            step["shown"] = answers ? shown : Lang.T("MicroPython envoyé sur la carte {0}, mais il ne répond pas", Which(board));
            TellBoard(chat, trail, done, step);
            var button = former.Old == null ? "" : "\n" + Lang.T("(L’utilisateur peut remettre l’ancien programme de la carte avec le bouton affiché sous celui-ci.)");
            return (answers ? Lang.T("(MicroPython {0} est installé sur {1} et répond : sers-toi de board_program avec micropython.)", Firmware.Version, board.Port)
                            : Lang.T("(MicroPython est envoyé, mais il ne répond pas. Demande à l’utilisateur d’appuyer sur le bouton RESET de la carte, puis rappelle board_list avec identify.)")) + button;
        }
    }
}
