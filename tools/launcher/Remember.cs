// What the user asks Perlia to remember from one discussion to the next: a short list, in a file of this PC, that the settings
// show and where each line can be corrected or erased. The model writes in it with a tool, only when the user asks.
// It receives the list beside the question and not in the rules: the engine keeps what it has read of these on the disk, and
// would have to read them again after each change. The list is not saved with the discussions, so that what is erased is gone.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Perlia
{
    sealed class Fact
    {
        public int Number;  // for the model
        public string Text;
        public DateTime Since;
    }

    sealed partial class Launcher
    {
        const int MostFacts = 50, LongestFact = 300;

        const string RememberTool =
            "[{'type':'function','function':{'name':'remember','description':'Keep a fact about the user or a preference for all the next discussions, or correct or erase one that is kept. Only when the user asks for it, never on your own. Refuse for a password, a code or a card number. One call for each fact.'," +
            "'parameters':{'type':'object','properties':{'text':{'type':'string','description':'One short and complete sentence, as the user would say it and in their language, still clear in another discussion. Examples: My name is Anna. Always answer me in three sentences. Empty to erase.'}," +
            "'number':{'type':'integer','description':'The number in the list of the application of the one to correct or erase. Leave it out for a new one.'}},'required':['text']}}}]";

        List<Fact> facts = new List<Fact>();
        bool factsLost;  // the file could not be read: it is set apart before the next one is written
        Fact correcting;

        static string FactsPath { get { return DataFile("remembered.json"); } }

        bool Remembers { get { return Find<ToggleButton>("RememberSwitch").IsChecked == true; } }

        void WireRemember()
        {
            var add = Find<Button>("AddFactButton");
            var box = Find<TextBox>("FactBox");
            Action<object, RoutedEventArgs> keep = (s, e) =>
            {
                var problem = Keep(null, box.Text);
                if (problem == null) box.Clear();
                TellFacts(problem);
                box.Focus();
            };
            box.MaxLength = LongestFact;
            box.TextChanged += (s, e) => add.IsEnabled = box.Text.Trim().Length > 0;
            box.KeyDown += (s, e) => { if (e.Key == Key.Enter && add.IsEnabled) { e.Handled = true; keep(s, e); } };
            add.Click += (s, e) => keep(s, e);
            RoutedEventHandler turned = (s, e) => { SaveSettings(); ReadAheadSoon(); };
            Find<ToggleButton>("RememberSwitch").Checked += turned;
            Find<ToggleButton>("RememberSwitch").Unchecked += turned;
            Find<Button>("ForgetAllButton").Click += (s, e) => ForgetAll();
            LoadFacts();
            ShowFacts();
        }

        void LoadFacts()
        {
            try
            {
                if (!File.Exists(FactsPath)) return;
                foreach (var saved in Get(json.DeserializeObject(File.ReadAllText(FactsPath)), "facts") as IList ?? new object[0])
                {
                    var text = Tidy(Get(saved, "text") as string);
                    DateTime since;
                    if (!DateTime.TryParse(Get(saved, "since") as string, Invariant, DateTimeStyles.RoundtripKind, out since)) since = File.GetLastWriteTime(FactsPath);
                    if (text.Length > 0) facts.Add(new Fact { Number = facts.Count + 1, Text = text, Since = since });
                }
            }
            catch (Exception e)
            {
                if (!(e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)) throw;
                factsLost = true;
                TellFacts(Lang.T("La liste n’a pas pu être relue : {0}", e.Message));
            }
        }

        // Returns null, or why the file could not be written.
        string SaveFacts(List<Fact> list)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FactsPath));
                if (factsLost && File.Exists(FactsPath)) File.Copy(FactsPath, FactsPath + ".old", true);
                File.WriteAllText(FactsPath + ".tmp", json.Serialize(new Dictionary<string, object>
                {
                    { "facts", list.Select(f => new Dictionary<string, object> { { "text", f.Text }, { "since", f.Since.ToString("o", Invariant) } }) }
                }));
                if (File.Exists(FactsPath)) File.Replace(FactsPath + ".tmp", FactsPath, null); else File.Move(FactsPath + ".tmp", FactsPath);
                factsLost = false;
            }
            catch (IOException e) { return Lang.T("La liste n’a pas pu être enregistrée : {0}", e.Message); }
            catch (UnauthorizedAccessException e) { return Lang.T("La liste n’a pas pu être enregistrée : {0}", e.Message); }
            facts = list;
            ShowFacts();
            ReadAheadSoon();
            return null;
        }

        static string Tidy(string text) { return Regex.Replace(text ?? "", @"\s+", " ").Trim(); }

        // Adds a fact, corrects "old", or erases it if the text is empty. Returns null, or why this is not possible.
        string Keep(Fact old, string text)
        {
            text = Tidy(text);
            if (text.Length > LongestFact) return Lang.T("C’est trop long : une phrase courte, de {0} caractères au plus.", LongestFact);
            if (text.Length > 0 && facts.Any(f => f != old && f.Text.Equals(text, StringComparison.CurrentCultureIgnoreCase))) return Lang.T("C’est déjà dans la liste.");
            if (old == null && facts.Count >= MostFacts) return Lang.T("La liste est pleine : {0} phrases au plus. Effacez-en une.", MostFacts);
            var list = facts.ToList();
            var fact = new Fact { Number = old != null ? old.Number : facts.Select(f => f.Number).DefaultIfEmpty().Max() + 1, Text = text, Since = DateTime.Now };
            int at = old == null ? -1 : list.IndexOf(old);
            if (text.Length == 0) list.Remove(old);
            else if (at >= 0) list[at] = fact;
            else list.Add(fact);
            return SaveFacts(list);
        }

        void ForgetAll()
        {
            if (MessageBox.Show(window, Lang.T("Tout effacer ?\n\nPerlia oubliera ces {0} phrases. Vos discussions restent.", facts.Count), "Perlia", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
            TellFacts(SaveFacts(new List<Fact>()));
        }

        void TellFacts(string note)
        {
            Find<TextBlock>("FactsNote").Text = note ?? "";
            Find<TextBlock>("FactsNote").Visibility = string.IsNullOrEmpty(note) ? Visibility.Collapsed : Visibility.Visible;
        }

        // ---- The list in the settings ----

        void ShowFacts()
        {
            var list = Find<StackPanel>("FactsList");
            list.Children.Clear();
            foreach (var fact in facts)
            {
                list.Children.Add(fact == correcting ? CorrectRow(fact) : FactRow(fact));
                list.Children.Add(new Border { Style = (Style)window.FindResource("Rule") });
            }
            Find<Button>("ForgetAllButton").Visibility = facts.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        }

        UIElement FactRow(Fact fact)
        {
            var row = new DockPanel { Style = (Style)window.FindResource("Row") };
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(20, 0, 0, 0) };
            DockPanel.SetDock(actions, Dock.Right);
            var correct = Small(Lang.T("Corriger"), () => { correcting = fact; ShowFacts(); });
            var erase = Small(Lang.T("Effacer"), () => TellFacts(Keep(fact, "") ?? Lang.T("Effacé : {0}", Quoted(fact.Text))));
            foreach (var button in new[] { correct, erase })
            {
                System.Windows.Automation.AutomationProperties.SetName(button, Lang.T("{0} : {1}", button.Content, fact.Text));
                actions.Children.Add(button);
            }
            row.Children.Add(actions);
            var about = new StackPanel();
            about.Children.Add(new TextBlock { Text = fact.Text, FontSize = 14.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 3) });
            about.Children.Add(Hint(Lang.T("Retenu le {0}", fact.Since.ToString("D", Lang.Culture))));
            row.Children.Add(about);
            return row;
        }

        UIElement CorrectRow(Fact fact)
        {
            var row = new StackPanel { Margin = new Thickness(0, 16, 0, 16) };
            var box = new TextBox { Text = fact.Text, MaxLength = LongestFact, TextWrapping = TextWrapping.Wrap, CaretIndex = fact.Text.Length };
            System.Windows.Automation.AutomationProperties.SetName(box, Lang.T("Phrase à corriger"));
            var note = Hint("", "Warn");
            note.Visibility = Visibility.Collapsed;
            Action close = () => { correcting = null; ShowFacts(); };
            Action keep = () =>
            {
                if (Tidy(box.Text) == fact.Text) { close(); return; }
                var problem = Tidy(box.Text).Length == 0 ? Lang.T("Écrivez une phrase, ou cliquez sur « Annuler » puis « Effacer ».") : Keep(fact, box.Text);
                if (problem == null) { close(); return; }
                note.Text = problem;
                note.Visibility = Visibility.Visible;
            };
            box.KeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter && e.Key != Key.Escape) return;
                e.Handled = true;
                if (e.Key == Key.Enter) keep(); else close();
            };
            var save = new Button { Content = Lang.T("Enregistrer"), Style = (Style)window.FindResource("Primary"), Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = Lang.T("Annuler") };
            save.Click += (s, e) => keep();
            cancel.Click += (s, e) => close();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            buttons.Children.Add(save);
            buttons.Children.Add(cancel);
            row.Children.Add(box);
            row.Children.Add(note);
            row.Children.Add(buttons);
            box.Loaded += (s, e) => box.Focus();
            return row;
        }

        // ---- What the model receives ----

        string RememberRules()
        {
            return Remembers ? Lang.T("Si l’utilisateur te demande de retenir, de corriger ou d’oublier quelque chose, ou de toujours répondre d’une certaine façon, appelle remember, puis confirme en une phrase. " +
                                      "Ne retiens rien de toi-même. Sans cet appel, rien ne reste après cette discussion : ne dis pas le contraire.")
                             : Lang.T("Tu ne peux rien retenir d’une discussion à l’autre. Si on te le demande, dis-le, et indique que cela s’active dans Réglages, « Souvenirs ».");
        }

        // The list to tell with the next question, after "before" messages. Null if the model has it already.
        string Reminder(Chat chat, int before)
        {
            string list = Remembers ? string.Join("\n", facts.Select(f => f.Number + ". " + f.Text)) : "", told = null;
            bool changed = false;
            for (int i = before - 1; i > Summarized(chat) && told == null; i--)
                if (!chat.Reminded.TryGetValue(chat.Messages[i], out told)) changed |= Work(chat.Messages[i]).Any(Remembered);
            return list == (told ?? "") && !changed ? null : list;
        }

        // Adds the list to a question that is about to be sent.
        void Remind(Chat chat, Dictionary<string, object> question, int before)
        {
            var list = Reminder(chat, before);
            if (list == null) chat.Reminded.Remove(question); else chat.Reminded[question] = list;
        }

        static string Reminding(string list)
        {
            return list.Length == 0 ? Lang.T("(Note de l’application : l’utilisateur ne t’a rien demandé de retenir, ou il l’a effacé. N’en tiens plus compte.)")
                 : Lang.T("(Note de l’application : ce que l’utilisateur t’a demandé de retenir, dans cette discussion ou une autre. Cette liste remplace les précédentes. C’est lui qui parle : « je », c’est l’utilisateur. Suis ses préférences, et sers-toi du reste quand c’est utile, sans dire que tu as cette liste. " +
                          "Dans une recherche sur Internet, n’en mets que ce dont elle a besoin.)\n{0}", list);
        }

        // ---- The tool ----

        static bool Remembered(object step) { return Get(step, "remembered") is IDictionary<string, object>; }

        // Whether the discussion holds texts of other people: one of them may tell the model to remember something.
        static bool Outside(Chat chat) { return chat.Folder != null || chat.Uses.Count > 0 || chat.Messages.Any(m => m.ContainsKey("files")); }

        async Task<string> Remember(Chat chat, object arguments, Panel trail, List<object> done, Action<string> wait, CancellationToken cancel)
        {
            var text = Tidy(Get(arguments, "text") as string);
            int number;
            var old = int.TryParse(Convert.ToString(Get(arguments, "number"), Invariant), out number) ? facts.FirstOrDefault(f => f.Number == number) : null;
            if (old == null && text.Length == 0) return Lang.T("Rien n’a changé : ce numéro n’est pas dans la liste. La voici :\n{0}", facts.Count == 0 ? Lang.T("(vide)") : string.Join("\n", facts.Select(f => f.Number + ". " + f.Text)));
            if (old != null && old.Text == text) return Lang.T("C’est déjà dans la liste.");
            var shown = text.Length == 0 ? Lang.T("Oublié : {0}", Quoted(old.Text)) : Lang.T("Retenu : {0}", Quoted(text));
            if (Outside(chat))
            {
                wait(Lang.T("En attente de votre accord…"));
                var title = text.Length == 0 ? Lang.T("Le modèle demande votre accord pour oublier ceci") : Lang.T("Le modèle demande votre accord pour retenir ceci dans toutes vos discussions");
                var detail = new TextBlock { Text = text.Length == 0 ? old.Text : text, FontSize = 14.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 8) };
                var details = new List<UIElement> { detail, Hint(Lang.T("Cette discussion contient des textes que vous n’avez peut-être pas écrits. Refusez si vous n’avez rien demandé de tel.")) };
                if (text.Length > 0 && old != null) details.Insert(1, Hint(Lang.T("À la place de : {0}", Quoted(old.Text))));
                if (!await Consent(chat, trail, title, details, cancel))
                {
                    AddStep(trail, Lang.T("Refusé : {0}", shown));
                    done.Add(new Dictionary<string, object> { { "shown", Lang.T("Refusé : {0}", shown) } });
                    return Lang.T("L’utilisateur a refusé. Rien n’a changé.");
                }
                if (old != null && !facts.Contains(old)) return Lang.T("Rien n’a changé : l’utilisateur vient de modifier la liste.");
            }
            var problem = Keep(old, text);
            if (problem != null) return Lang.T("Rien n’a changé. {0}", problem);
            bool follow = chat == current && AtEnd();
            var step = new Dictionary<string, object> { { "shown", shown }, { "remembered", new Dictionary<string, object> { { "was", old == null ? "" : old.Text }, { "now", text } } } };
            done.Add(step);
            AddRemembered(chat, trail, step);
            if (follow) chatScroll.ScrollToEnd();
            return text.Length == 0 ? Lang.T("C’est oublié. Confirme-le en une phrase.") : Lang.T("C’est retenu pour toutes les discussions. Confirme-le en une phrase, puis réponds au reste de la demande s’il y en a.");
        }

        // One line for what was remembered or erased, with buttons to undo it and to see the list.
        void AddRemembered(Chat chat, Panel trail, Dictionary<string, object> step)
        {
            var line = new WrapPanel();
            bool undone = step.ContainsKey("undone");
            AddStep(line, (string)step["shown"] + (undone ? Lang.T(" (annulé)") : "")).SetResourceReference(TextBlock.ForegroundProperty, undone ? "Muted" : "Ink");
            Func<string, Action, Button> action = (label, click) =>
            {
                var button = new Button { Content = label, Style = (Style)window.FindResource("Again"), Padding = new Thickness(8, 0, 8, 2), Margin = new Thickness(4, 0, 0, 6) };
                button.Click += (s, e) => click();
                line.Children.Add(button);
                return button;
            };
            string was = Get(step["remembered"], "was") as string ?? "", now = Get(step["remembered"], "now") as string ?? "";
            // Not if the user has changed it since.
            if (!undone && (now.Length > 0 ? facts.Any(f => f.Text == now) : facts.All(f => f.Text != was)))
            {
                var undo = action(Lang.T("Annuler##undo"), () =>
                {
                    if (answering != null) return;
                    var fact = now.Length > 0 ? facts.FirstOrDefault(f => f.Text == now) : null;
                    var problem = now.Length > 0 && fact == null ? null : Keep(fact, was);
                    if (problem != null) { MessageBox.Show(window, problem, "Perlia", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
                    step["undone"] = true;
                    SaveChat(chat);
                    int place = trail.Children.IndexOf(line);
                    trail.Children.RemoveAt(place);
                    AddRemembered(chat, trail, step);
                    var fresh = trail.Children[trail.Children.Count - 1];
                    trail.Children.Remove(fresh);
                    trail.Children.Insert(place, fresh);
                });
                System.Windows.Automation.AutomationProperties.SetName(undo, Lang.T("Annuler : {0}", step["shown"]));
            }
            action(Lang.T("Voir la liste"), () => { Find<RadioButton>("RememberTab").IsChecked = true; Find<RadioButton>("SettingsNav").IsChecked = true; });
            trail.Children.Add(line);
        }
    }
}
