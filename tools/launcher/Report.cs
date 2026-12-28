// What a user can send about a problem: the program, the PC, the settings and the messages of the engine, without personal
// data. Nothing is sent from here: the window shows the text, the user copies it. It is in English, for whoever helps.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Perlia
{
    static class Report
    {
        const int Lines = 60;  // of the messages of the engine

        // Names the PC. "engine": to try the graphics card with, or null. Takes up to half a minute.
        public static string Computer(string engine, string model)
        {
            var text = new StringBuilder();
            const string Windows = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
            text.AppendLine("Windows: build " + Registered(Windows, "CurrentBuildNumber") + "." + Registered(Windows, "UBR") + " (" + Registered(Windows, "DisplayVersion") + ")");
            text.AppendLine(".NET Framework: " + Registered(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full", "Release"));
            text.AppendLine("Processor: " + Registered(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString").Trim());
            text.AppendLine("Memory: " + (ModelDownload.Memory() >> 20) + " MiB");
            const string Cards = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\";
            for (int i = 0; i < 8; i++)
            {
                var card = Cards + i.ToString("0000");
                if (Registered(card, "DriverDesc") != "?") text.AppendLine("Graphics card: " + Registered(card, "DriverDesc") + ", driver " + Registered(card, "DriverVersion"));
            }
            var disk = ModelDownload.IsHardDisk(model);
            text.AppendLine("Model: " + (ModelDownload.Missing(model) == null ? "complete" : "missing or incomplete") + (ModelDownload.Unguarded(model) ? ", without guardrails" : "") + (disk == null ? "" : disk == true ? ", on a hard disk" : ", on an SSD"));
            if (engine != null)
            {
                int code;
                var answer = ModelDownload.Try(engine, out code);
                text.AppendLine("Engine check: " + (answer == null ? "no answer" : "code " + code + ", " + string.Join(", ", answer.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))));
            }
            return text.ToString();
        }

        static string Registered(string key, string name)
        {
            try
            {
                using (var place = Registry.LocalMachine.OpenSubKey(key))
                {
                    var value = place == null ? null : place.GetValue(name);
                    return value == null ? "?" : value.ToString();
                }
            }
            catch (SecurityException) { return "?"; }
            catch (UnauthorizedAccessException) { return "?"; }
            catch (IOException) { return "?"; }
        }

        // The last messages of the engine, and the first ones, which tell how it started.
        public static string Journal(string log)
        {
            var lines = log.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            const int First = 8;
            if (lines.Length <= Lines) return string.Join("\r\n", lines);
            return string.Join("\r\n", lines.Take(First).Concat(new[] { "[…]" }).Concat(lines.Skip(lines.Length - Lines + First)));
        }

        // Takes out what could tell who the user is. "folders": the known ones and the word that takes their place, so that
        // the file named after them stays readable. Any other path goes with the rest of its line: a name can hold spaces.
        public static string Clean(string text, IEnumerable<KeyValuePair<string, string>> folders)
        {
            foreach (var folder in folders.Where(f => f.Key.Trim('\\', '/').Length > 3).OrderByDescending(f => f.Key.Length))
            {
                var parts = folder.Key.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape);
                text = Regex.Replace(text, (folder.Key.StartsWith("\\\\") ? @"[\\/]+" : "") + string.Join(@"[\\/]+", parts) + @"(?=[\\/""':;,\r\n]|$)", folder.Value.Replace("$", "$$"), RegexOptions.IgnoreCase);
            }
            const string Start = @"(?:(?<![A-Za-z])[A-Za-z]:[\\/]|\\\\|//(?=[^/\s]+/)|%[A-Za-z]+%[\\/]|\bfile:)";
            text = Regex.Replace(text, @"https?://(?!127\.0\.0\.1[:/\s]|localhost[:/\s])[^\s""']+", "<address>");
            text = Regex.Replace(text, "\"" + Start + "[^\"\r\n]*\"", "\"<path>\"");
            text = Regex.Replace(text, @"(?<!https?:)" + Start + "[^\r\n]*", "<path>");
            text = Regex.Replace(text, @"[^\s""'<>@]+@[^\s""'<>@]+\.[A-Za-z]{2,}", "<email>");
            text = Regex.Replace(text, @"(?<![\d.])(?!127\.0\.0\.1(?![\d.]))\d{1,3}(?:\.\d{1,3}){3}(?![\d.])", "<ip>");
            text = Regex.Replace(text, @"\breq=\S+", "req=…");
            foreach (var name in new[] { Environment.UserName, Environment.MachineName, Environment.UserDomainName })
                if (name.Length > 1) text = Regex.Replace(text, @"(?<!\w)" + Regex.Escape(name) + @"(?!\w)", "<name>", RegexOptions.IgnoreCase);
            return text.Replace("```", "'''");
        }

        // ---- When this program fails ----

        // The kind of error and where it came from in the program. Not its message, which can quote a file.
        public static string Describe(Exception e)
        {
            var text = new StringBuilder("Perlia " + Update.Current + ", " + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) + " UTC\r\n");
            for (; e != null; e = e.InnerException) text.Append(e.GetType().FullName + " 0x" + e.HResult.ToString("X8") + "\r\n" + e.StackTrace + "\r\n");
            return text.ToString();
        }

        public static void Keep(string file, Exception e)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file, Describe(e));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // Null if there is none.
        public static string Kept(string file)
        {
            try { return File.Exists(file) ? File.ReadAllText(file) : null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }
}
