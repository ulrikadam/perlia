// The languages of the window. The program is written in French: the French sentence itself is the key to the others,
// in Languages.txt. scripts/check_launcher_lang.py checks that none is missing.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Perlia
{
    static class Lang
    {
        // To add a language: a line here, and one in each group of Languages.txt.
        public static readonly string[] Codes = { "fr", "en", "nl", "de", "es" };
        public static readonly string[] Names = { "Français", "English", "Nederlands", "Deutsch", "Español" };
        static readonly string[] Cultures = { "fr-FR", "en-US", "nl-NL", "de-DE", "es-ES" };

        static Dictionary<string, string> texts;  // null in French
        public static string Code { get; private set; }
        public static CultureInfo Culture { get; private set; }

        static Lang() { Use("fr"); }

        public static void Use(string code)
        {
            Code = Array.IndexOf(Codes, code) < 0 ? "en" : code;
            Culture = CultureInfo.GetCultureInfo(Cultures[Array.IndexOf(Codes, Code)]);
            texts = Read(Code);
        }

        // The language of Windows, English if it is not one of these.
        public static string Default()
        {
            var windows = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            return Codes.Contains(windows) ? windows : "en";
        }

        // Languages.txt has a group of lines for each sentence: "fr " and the French text, then one line for each other language.
        static Dictionary<string, string> Read(string code)
        {
            if (code == "fr") return null;
            var read = new Dictionary<string, string>();
            using (var file = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("Languages.txt")))
            {
                string line, french = null;
                while ((line = file.ReadLine()) != null)
                {
                    if (line.Length < 4 || line[2] != ' ') continue;
                    var text = line.Substring(3).Replace("\\n", "\n");
                    if (line.StartsWith("fr ", StringComparison.Ordinal)) french = text;
                    else if (french != null && line.StartsWith(code, StringComparison.Ordinal)) read[Key(french)] = text;
                }
            }
            return read;
        }

        // French puts spaces that do not break before some signs: they do not count here.
        static string Key(string french) { return french.Replace('\u00A0', ' '); }

        static string Find(Dictionary<string, string> texts, string french)
        {
            string text;
            if (texts != null && texts.TryGetValue(Key(french), out text)) return text;
            int note = french.IndexOf("##", StringComparison.Ordinal);  // the same French word with two meanings: "Annuler##undo"
            return note < 0 ? french : french.Substring(0, note);
        }

        public static string T(string french, params object[] values)
        {
            var text = Find(texts, french);
            return values.Length == 0 ? text : string.Format(Culture, text, values);
        }

        // In another language than the one of the window.
        public static string In(string code, string french) { return Find(Read(code), french); }

        // The window, with its texts in this language.
        public static string Page(string xaml)
        {
            if (texts == null) return xaml;
            return Regex.Replace(xaml, "\\b(Text|Content|ToolTip|Title|AutomationProperties\\.Name)=\"([^\"{][^\"]*)\"", m =>
            {
                string french = WebUtility.HtmlDecode(m.Groups[2].Value), text = Find(texts, french);
                return text == french ? m.Value : m.Groups[1].Value + "=\"" + WebUtility.HtmlEncode(text).Replace("\n", "&#10;") + "\"";
            });
        }
    }
}
