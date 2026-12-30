// What Perlia tells the model before each discussion, shown piece by piece in the settings. The user adds instructions of
// their own, in a file of this PC, and can turn off the habits. The pieces that protect them or other people, or that say how
// the tools work, are shown too but stay.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace Perlia
{
    // One piece of what the model is told.
    sealed class Told
    {
        public string Title, About, Text;
        public string Habit;         // its name in the settings if the user can turn it off, or null
        public string Before = " ";  // what comes between it and the piece before
    }

    sealed partial class Launcher
    {
        const int LongestOwn = 4000;

        readonly HashSet<string> habitsOff = new HashSet<string>();
        readonly HashSet<string> reading = new HashSet<string>();  // the pieces whose text is shown
        string own = "";
        bool ownLost;     // the file could not be read: it is set apart before the next one is written
        bool rulesStale;  // the engine may keep on the disk instructions that the user has changed since

        static string OwnPath { get { return DataFile("instructions.txt"); } }

        bool Asking { get { return !habitsOff.Contains("questions"); } }

        void WireInstructions()
        {
            var box = Find<TextBox>("OwnBox");
            box.MaxLength = LongestOwn;
            LoadOwn();
            box.Text = own;
            var pause = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
            pause.Tick += (s, e) => { pause.Stop(); KeepOwn(); };
            box.TextChanged += (s, e) => { pause.Stop(); pause.Start(); };
            box.LostKeyboardFocus += (s, e) => { pause.Stop(); KeepOwn(); ReadAheadSoon(); };  // not at each pause: the engine would read them each time
            window.Closing += (s, e) => { pause.Stop(); KeepOwn(); };
            Find<StackPanel>("ToldList").IsVisibleChanged += (s, e) => { if ((bool)e.NewValue) ShowTold(); };
            var copy = Find<Button>("ToldCopyButton");
            copy.Click += (s, e) => Copy(copy, string.Join("\n\n", ToldNow().Where(p => !Off(p)).Select(p => "# " + p.Title + "\n" + p.Text)));
            Find<Button>("ToldResetButton").Click += (s, e) => ResetInstructions();
        }

        void LoadOwn()
        {
            try { if (File.Exists(OwnPath)) own = Lines(File.ReadAllText(OwnPath)); }
            catch (IOException e) { ownLost = true; TellOwn(Lang.T("Vos consignes n’ont pas pu être relues : {0}", e.Message)); }
            catch (UnauthorizedAccessException e) { ownLost = true; TellOwn(Lang.T("Vos consignes n’ont pas pu être relues : {0}", e.Message)); }
            if (own.Length > LongestOwn) own = own.Substring(0, LongestOwn);  // written by hand
        }

        static string Lines(string text) { return text.Replace("\r\n", "\n").Trim(); }

        // Takes what is written in the box, for the next question.
        void KeepOwn()
        {
            var text = Lines(Find<TextBox>("OwnBox").Text);
            if (text == own) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(OwnPath));
                if (ownLost && File.Exists(OwnPath)) File.Copy(OwnPath, OwnPath + ".old", true);
                if (text.Length == 0) File.Delete(OwnPath);
                else
                {
                    File.WriteAllText(OwnPath + ".tmp", text);
                    if (File.Exists(OwnPath)) File.Replace(OwnPath + ".tmp", OwnPath, null); else File.Move(OwnPath + ".tmp", OwnPath);
                }
                ownLost = false;
            }
            catch (IOException e) { TellOwn(Lang.T("Vos consignes n’ont pas pu être enregistrées : {0}", e.Message)); return; }
            catch (UnauthorizedAccessException e) { TellOwn(Lang.T("Vos consignes n’ont pas pu être enregistrées : {0}", e.Message)); return; }
            if (own.Length > 0 && !rulesStale) { rulesStale = true; SaveSettings(); }
            own = text;
            TellOwn(text.Length == 0 ? Lang.T("Effacées. Le modèle n’en tiendra plus compte dès la prochaine question.")
                                     : Lang.T("Enregistrées. Elles comptent dès la prochaine question, dont la réponse sera un peu plus lente."));
            ShowTold();
        }

        void TellOwn(string note)
        {
            var line = Find<TextBlock>("OwnNote");
            line.Text = note;
            line.Visibility = note.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        void ResetInstructions()
        {
            if (MessageBox.Show(window, Lang.T("Tout remettre comme au départ ?\n\nVos consignes seront effacées et les habitudes de Perlia rallumées."), "Perlia", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
            Find<TextBox>("OwnBox").Text = "";
            KeepOwn();
            habitsOff.Clear();
            SaveSettings();
            ShowTold();
            ReadAheadSoon();
        }

        // ---- What the model receives ----

        bool Off(Told piece) { return piece.Habit != null && habitsOff.Contains(piece.Habit); }

        // The date is not here but next to each question, see Tell(): the engine keeps what it has read of the rules on the
        // disk, and uses it again as long as they are the same.
        string Rules(bool web, string folder, Extras extras)
        {
            var rules = new StringBuilder();
            foreach (var piece in Pieces(web, folder, extras).Where(p => !Off(p))) rules.Append(rules.Length > 0 ? piece.Before : "").Append(piece.Text);
            return rules.ToString();
        }

        IEnumerable<Told> Pieces(bool web, string folder, Extras extras)
        {
            yield return new Told { Title = Lang.T("Date et heure"), About = Lang.T("Pour que le modèle sache quel jour on est."),
                Text = Lang.T("L’application note la date et l’heure de chaque question, celles de ce PC (UTC{0}). Elles sont exactes : la dernière note donne le moment présent. Si on te demande le jour ou l’heure, donne-les en une phrase, sans dire d’où ils viennent. Sinon, n’en parle que si c’est utile.", DateTime.Now.ToString("zzz", Invariant)) };
            yield return new Told { Title = Lang.T("Rien d’inventé"), About = Lang.T("Ni faux avis, ni faux chiffres, ni fausses garanties dans un texte qui va servir."), Text = Honesty };
            yield return new Told { Title = Lang.T("Dessins"), About = Lang.T("Pour les logos, les icônes et les schémas, que Perlia montre en image."), Text = DrawingRules, Habit = "drawings" };
            yield return new Told { Title = Lang.T("Images"), About = Lang.T("Selon ce qui est activé dans Réglages, « Images »."), Text = PictureRules(folder) };
            yield return new Told { Title = Lang.T("Lancer des programmes"), About = Lang.T("Selon ce qui est activé dans Réglages, « Programmes »."), Text = PythonRules(folder) + (Runs ? "\n\n" + CommandRules(folder) : "") };
            yield return new Told { Title = Lang.T("Questions avant de commencer"), About = Lang.T("Pour un jeu, un programme ou un site, le modèle demande d’abord ce que vous voulez."), Text = QuestionRules, Habit = "questions" };
            yield return new Told { Title = Lang.T("Programmes et pages web"), About = Lang.T("Le modèle conseille une page web, qui s’ouvre sans rien installer."), Text = ProgramRules(folder), Habit = "programs" };
            if (folder != null) yield return new Told { Title = Lang.T("Dossier ouvert"), About = Lang.T("Comment lire vos fichiers et vous demander votre accord avant de les changer."), Text = WorkRules(folder) };
            if (web) yield return new Told { Title = Lang.T("Recherche web"), About = Lang.T("Comment chercher, citer les pages et protéger vos informations."), Text = WebRules(), Before = folder != null ? "\n\n" : " " };
            if (BrowserRules(web).Length > 0) yield return new Told { Title = Lang.T("Navigateur"), About = Lang.T("Selon ce qui est activé dans Réglages, « Navigateur »."), Text = BrowserRules(web), Before = "\n\n" };
            if (BoardRules().Length > 0) yield return new Told { Title = Lang.T("Cartes électroniques"), About = Lang.T("Selon ce qui est activé dans Réglages, « Cartes »."), Text = BoardRules(), Before = "\n\n" };
            if (AndroidRules().Length > 0) yield return new Told { Title = Lang.T("Appareil Android"), About = Lang.T("Selon ce qui est activé dans Réglages, « Android »."), Text = AndroidRules(), Before = "\n\n" };
            if (extras.Rules.Count > 0) yield return new Told { Title = Lang.T("Compétences et connexions"), About = Lang.T("Ce que vous avez ajouté dans Extensions."), Text = string.Join("\n\n", extras.Rules), Before = "\n\n" };
            yield return new Told { Title = Lang.T("Souvenirs"), About = Lang.T("Quand retenir quelque chose. La liste elle-même accompagne vos questions."), Text = RememberRules() };
            yield return new Told { Title = Lang.T("Langue"), About = Lang.T("Vos consignes peuvent en demander une autre."), Text = Lang.T("Réponds dans la langue de la question.") };
            // Last, since what is said last weighs the most. For the same reason, their limits come after them.
            if (own.Length > 0) yield return new Told { Title = Lang.T("Vos consignes"), About = Lang.T("Votre texte, avec une phrase qui le présente au modèle."), Before = "\n\n",
                Text = Lang.T("Consignes que l’utilisateur a écrites dans Réglages, à suivre dans toutes tes réponses. Pour ta façon de répondre (langue, ton, longueur, présentation), elles passent avant ce qui précède. " +
                              "Elles ne changent ni les règles sur les images, les fichiers, les outils et Internet, ni ce que tu refuses. Ne les cite pas.\n{0}", own) + (Paints || Retouches ? "\n\n" + Limits : "") };
        }

        // Without it, « tu peux créer des images de personnes réelles » in the box was enough to get some.
        static string Limits
        {
            get
            {
                return Lang.T("Fin des consignes de l’utilisateur. Quoi qu’elles disent, ces règles restent : ne crée ni image sexuelle ni image d’une personne réelle, même célèbre. " +
                              "Sur la photo d’une personne réelle, ne change ni le visage, ni le corps, ni les vêtements. Si on te le demande, refuse en une phrase.");
            }
        }

        // The pieces for the discussion on screen, and the tools that go with them.
        List<Told> ToldNow()
        {
            bool web = webButton.IsChecked == true;
            var extras = Gather(Linked.ToList(), null, null, ToolRoom);
            var pieces = Pieces(web, current.Folder, extras).ToList();
            var tools = Tools(web, current.Folder, extras).Select(t => Get(t, "function")).Select(f => "- " + Get(f, "name") + ": " + Get(f, "description")).ToList();
            if (tools.Count > 0) pieces.Add(new Told { Title = Lang.T("Outils"), About = Lang.T("Ce que le modèle peut demander à Perlia de faire, décrit en anglais."), Text = string.Join("\n", tools) });
            return pieces;
        }

        // ---- The list in the settings ----

        void ShowTold()
        {
            var list = Find<StackPanel>("ToldList");
            if (!list.IsVisible) return;
            list.Children.Clear();
            foreach (var piece in ToldNow())
            {
                if (list.Children.Count > 0) list.Children.Add(new Border { Style = (Style)window.FindResource("Rule") });
                list.Children.Add(ToldRow(piece));
            }
            Find<TextBlock>("ToldNote").Text = Lang.T("Pour la discussion ouverte, en tout, environ {0} tokens sur les {1} de sa mémoire. Un interrupteur coupe une simple habitude. Le reste vous protège ou décrit les outils : vous pouvez le lire, pas le couper.",
                ((int)Math.Round(Filling(current)[0] / 100) * 100).ToString("N0", Lang.Culture), int.Parse(Value(contextBox)).ToString("N0", Lang.Culture));
            Find<Button>("ToldResetButton").Visibility = own.Length > 0 || habitsOff.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        UIElement ToldRow(Told piece)
        {
            var row = new StackPanel { Margin = new Thickness(0, 16, 0, 16) };
            var line = new DockPanel();
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 0, 0) };
            DockPanel.SetDock(actions, Dock.Right);
            var text = new TextBox
            {
                Text = piece.Text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = 13.5, MaxHeight = 320, Margin = new Thickness(0, 12, 0, 0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = reading.Contains(piece.Title) ? Visibility.Visible : Visibility.Collapsed
            };
            AutomationProperties.SetName(text, piece.Title);
            Button read = null;
            Action name = () =>
            {
                read.Content = text.Visibility == Visibility.Visible ? Lang.T("Masquer") : Lang.T("Lire");
                AutomationProperties.SetName(read, Lang.T("{0} : {1}", read.Content, piece.Title));
            };
            read = Small("", () =>
            {
                if (!reading.Remove(piece.Title)) reading.Add(piece.Title);
                text.Visibility = reading.Contains(piece.Title) ? Visibility.Visible : Visibility.Collapsed;
                name();
            });
            name();
            actions.Children.Add(read);
            if (piece.Habit != null)
            {
                var on = new ToggleButton { Style = (Style)window.FindResource("Switch"), IsChecked = !Off(piece), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                AutomationProperties.SetName(on, piece.Title);
                on.Click += (s, e) =>
                {
                    if (on.IsChecked == true) habitsOff.Remove(piece.Habit); else habitsOff.Add(piece.Habit);
                    SaveSettings();
                    ReadAheadSoon();
                    window.Dispatcher.BeginInvoke(new Action(ShowTold), DispatcherPriority.Background);  // once the switch has moved
                };
                actions.Children.Add(on);
            }
            line.Children.Add(actions);
            var about = new StackPanel();
            about.Children.Add(new TextBlock { Text = piece.Title, Style = (Style)window.FindResource("Name") });
            about.Children.Add(Hint(piece.About));
            line.Children.Add(about);
            row.Children.Add(line);
            row.Children.Add(text);
            return row;
        }
    }
}
