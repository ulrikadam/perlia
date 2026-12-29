// The questions that the model asks before some works, with answers to click. They end its answer, and
// what the user chooses is the next question: both stay in the discussion, which a result of a tool does not.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace Perlia
{
    // The questions on screen, below the last answer of a discussion.
    sealed class Form
    {
        public Func<string> Take;  // returns the answers chosen so far, and unchecks them
        public Action Close;       // shows the questions as plain text again
    }

    sealed partial class Launcher
    {
        const int MostQuestions = 3, MostChoices = 5;

        const string AskTool =
            "[{'type':'function','function':{'name':'ask_user','description':'Ask the user one to three short questions before a work that depends on their answers. Each question is shown with its choices to click, and the user can always write something else, so do not add a choice such as Other. " +
            "Before the call, write one short sentence at most, without the questions. Your answer ends with this call: theirs comes in the next message.'," +
            "'parameters':{'type':'object','properties':{'questions':{'type':'array','items':{'type':'object','properties':{'question':{'type':'string'}," +
            "'choices':{'type':'array','items':{'type':'string'},'description':'Two to four short choices in plain words, the one you advise first.'}},'required':['question','choices']}}},'required':['questions']}}}]";

        // Without them, someone who asks for a small game gets a program for the terminal, then a script that installs tools.
        static string QuestionRules
        {
            get
            {
                return
            Lang.T("Quand on te demande de créer un jeu, un programme, un outil ou un site, appelle d’abord ask_user, une seule fois, avant d’écrire du code. " +
                          "Première question : où il s’en servira et avec quelle interface (page web, fenêtre, terminal). Un langage cité, comme « en Python », n’y répond pas : demande quand même. " +
                          "Ensuite, le genre ou le contenu, s’il ne l’a pas dit. Une fois qu’il a répondu, fais le travail sans autre question ; pour ce qu’il te laisse choisir, prends le premier choix que tu proposais. " +
                          "Pour une explication, un texte, un dessin, une image, un calcul ou un changement dans ce qui existe déjà, réponds directement, sans ask_user.");
            }
        }

        static string ProgramRules(string folder)
        {
            return Lang.T("Pour quelqu’un qui ne programme pas, le mieux est une page web dans un seul fichier .html : elle s’ouvre d’un double-clic, sans rien installer. Conseille-la en premier, même s’il cite un autre langage. " +
                          "Un programme Python ne marche que si Python est installé sur son PC. Tu ne peux pas faire de .exe : s’il en veut un, dis-le et propose la page web, pas un script qui installe des outils.") +
                   (folder == null ? " " + Lang.T("Aucun dossier n’est ouvert : écris la page entière dans un seul bloc de code « html », sans run_python. L’utilisateur la garde avec le bouton « Enregistrer la page » sous ta réponse.") : "") + " " +
                   Lang.T("Perlia montre à l’utilisateur la page .html que tu as écrite, dans une fenêtre sans Internet ; le bouton « Voir la page » sous ta réponse la rouvre. N’explique donc pas comment l’ouvrir. Sauf demande contraire, elle ne doit rien charger en ligne : ni police, ni bibliothèque, ni image.");
        }

        // What a call asks. Null if there is no question in it. The model does not always follow the form of the tool: a refusal
        // would only make it tell the user that its tool has a problem.
        List<object> Asked(object arguments)
        {
            Func<object, string> line = text => Regex.Replace((text as string ?? "").Replace("**", ""), @"\s+", " ").Trim();
            Func<object, List<object>> list = value =>
            {
                var text = (value as string ?? "").Trim();
                if (text.StartsWith("[", StringComparison.Ordinal) || text.StartsWith("{", StringComparison.Ordinal))
                    try { value = json.DeserializeObject(text); }
                    catch (ArgumentException) { return new List<object>(); }
                    catch (InvalidOperationException) { return new List<object>(); }
                else if (text.Length > 0) return text.Split('\n').Select(one => (object)Regex.Replace(one, @"^\s*([-*•]|\d+[.)])\s+", "")).ToList();
                return value is IDictionary<string, object> ? new List<object> { value } : (value as IList ?? new object[0]).Cast<object>().ToList();
            };
            var asked = new List<object>();
            foreach (var item in list(Get(arguments, "questions") ?? (Get(arguments, "question") != null ? arguments : null)).Take(MostQuestions))
            {
                var question = line(Get(item, "question") ?? item);
                var choices = list(Get(item, "choices")).Select(choice => line(Get(choice, "label") ?? Get(choice, "text") ?? Get(choice, "choice") ?? choice)).Where(c => c.Length > 0).Distinct().Take(MostChoices).ToList();
                if (question.Length > 0) asked.Add(new Dictionary<string, object> { { "question", question }, { "choices", choices } });
            }
            return asked.Count > 0 ? asked : null;
        }

        static IList Choices(object question) { return (IList)Get(question, "choices"); }

        // Questions without any choice to click are plain text. The model may have written them before its call too.
        static string PlainText(string start, List<object> asked)
        {
            return string.Join("\n\n", new[] { start }.Concat(asked.Select(q => (string)Get(q, "question")).Where(q => !start.Contains(q))).Where(part => part.Length > 0));
        }

        // The questions as the model finds them in the discussion later, and the user once they are answered.
        static string AskedText(string start, List<object> asked)
        {
            return ((start.Length > 0 ? start + "\n\n" : "") +
                    string.Join("\n\n", asked.Select(q => "**" + Get(q, "question") + "**" + string.Concat(Choices(q).Cast<string>().Select(c => "\n- " + c)))));
        }

        // Whether the user is answering questions: the model does not ask others then.
        static bool Answers(Chat chat) { return chat.Messages.Count > 1 && Asks(chat.Messages[chat.Messages.Count - 2]); }

        static bool Asks(Dictionary<string, object> message) { return Get(message, "asked") is IList; }

        void AddForm(Chat chat, Dictionary<string, object> message, FlowDocument document)
        {
            var asked = ((IList)message["asked"]).Cast<object>().ToList();
            var groups = new List<List<RadioButton>>();
            var content = new StackPanel();
            var answer = new Button { Content = Lang.T("Répondre"), Style = (Style)window.FindResource("AgainPrimary"), Margin = new Thickness(0, 0, 8, 0), IsEnabled = false, Visibility = asked.Count > 1 ? Visibility.Visible : Visibility.Collapsed };
            Func<string> take = () =>
            {
                var lines = new List<string>();
                for (int i = 0; i < groups.Count; i++)
                {
                    var chosen = groups[i].FirstOrDefault(c => c.IsChecked == true);
                    if (chosen == null) continue;
                    lines.Add((asked.Count > 1 ? Get(asked[i], "question") + " " : "") + chosen.Tag);
                    chosen.IsChecked = false;
                }
                answer.IsEnabled = false;
                return string.Join("\n", lines);
            };
            foreach (var question in asked)
            {
                var name = (string)Get(question, "question");
                content.Children.Add(new TextBlock { Text = name, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, content.Children.Count == 0 ? 0 : 12, 0, 8) });
                var choices = new WrapPanel();
                var group = new List<RadioButton>();
                var key = Guid.NewGuid().ToString();
                foreach (string choice in Choices(question))
                {
                    var button = new RadioButton { Content = new TextBlock { Text = choice, TextWrapping = TextWrapping.Wrap }, Tag = choice, GroupName = key, Style = (Style)window.FindResource("Choice") };
                    System.Windows.Automation.AutomationProperties.SetName(button, choice);
                    System.Windows.Automation.AutomationProperties.SetHelpText(button, name);
                    button.Checked += (s, e) => { if (asked.Count == 1) SendAnswers(chat, ""); else answer.ClearValue(UIElement.IsEnabledProperty); };
                    group.Add(button);
                    choices.Children.Add(button);
                }
                groups.Add(group);
                content.Children.Add(choices);
            }
            answer.Click += (s, e) => SendAnswers(chat, "");
            var leave = new Button { Content = Lang.T("Choisis pour moi"), Style = (Style)window.FindResource("Again"), Margin = new Thickness(asked.Count > 1 ? 0 : -9, 0, 0, 0),
                                     Visibility = asked.Any(q => Choices(q).Count > 1) ? Visibility.Visible : Visibility.Collapsed };
            leave.Click += (s, e) => { take(); SendAnswers(chat, Lang.T("Choisis pour moi, avec le premier choix de chaque question.")); };
            var buttons = new WrapPanel { Margin = new Thickness(0, asked.Count > 1 ? 12 : 2, 0, 0) };
            buttons.Children.Add(answer);
            buttons.Children.Add(leave);
            content.Children.Add(buttons);
            content.Children.Add(new TextBlock { Text = Lang.T("Vous pouvez aussi écrire votre réponse ci-dessous."), Style = (Style)window.FindResource("Hint"), Margin = new Thickness(0, 8, 0, 0) });
            var card = new Border { Child = content, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 14, 18, 14), Margin = new Thickness(0, 4, 0, 10) };
            card.SetResourceReference(Border.BackgroundProperty, "Panel");
            card.SetResourceReference(Border.BorderBrushProperty, "Accent");
            var panel = chat.Panel;
            panel.Children.Add(card);
            var text = (UIElement)document.Parent;
            if (((string)message["start"]).Length == 0) text.Visibility = Visibility.Collapsed;
            chat.Form = new Form
            {
                Take = take,
                Close = () =>
                {
                    chat.Form = null;
                    panel.Children.Remove(card);
                    text.Visibility = Visibility.Visible;
                    Render(chat, document, (string)message["content"], message.ContainsKey("web"), true);
                }
            };
        }

        // Sends the answers chosen, with what the user had begun to write.
        void SendAnswers(Chat chat, string text)
        {
            if (chat != current) return;
            TakeAnswers(chat, text);
            if (sendButton.IsEnabled && answering == null) Send();
        }

        void TakeAnswers(Chat chat, string text = "")
        {
            if (chat.Form == null) return;
            var chosen = chat.Form.Take();
            var parts = new[] { chosen, text, inputBox.Text.Trim() }.Where(part => part.Length > 0);
            if (chosen.Length + text.Length > 0) inputBox.Text = string.Join("\n", parts);
        }
    }
}
