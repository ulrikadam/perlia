// What is new, told in the window when it opens after an update, and again from the settings.
// Each release adds its news at the top of All(), in a few words for the user, with the place to try them.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Perlia
{
    sealed class News
    {
        public Version Version;
        public string Icon, Title, Text, Setting;  // Setting: the subject of the settings that holds it, or null

        static News Of(string version, string icon, string title, string text, string setting)
        {
            return new News { Version = new Version(version), Icon = icon, Title = title, Text = text, Setting = setting };
        }

        // The last version whose program did not note which news were shown.
        public static readonly Version Before = new Version(0, 8, 0);

        public static IEnumerable<News> All()
        {
            yield return Of("0.16.0", "\uE8EA", Lang.T("Piloter un téléphone ou une télé Android"),
                            Lang.T("Activez-le dans Réglages et connectez l’appareil, puis demandez par exemple « Mets un réveil à 7 h sur mon téléphone ». Perlia demande votre accord avant d’envoyer, d’appeler ou d’effacer. Il ne paie jamais et ne remplit aucun mot de passe."), "Android");
            yield return Of("0.16.0", "\uE88E", Lang.T("Programmer une carte électronique"),
                            Lang.T("Branchez un Arduino, un ESP32 ou un Raspberry Pi Pico, puis demandez par exemple « Fais clignoter la LED de ma carte ». Perlia peut aussi dessiner les fils à brancher. Vous voyez le programme avant chaque envoi."), "Boards");
            yield return Of("0.16.0", "\uE9D9", Lang.T("Suivre une carte en direct"),
                            Lang.T("Perlia montre ce que la carte écrit, avec une courbe par valeur. Demandez par exemple « Préviens-moi si ça dépasse 30 degrés » ou « Note la température dans Excel ». Il continue près de l’horloge, tant que le PC reste allumé."), "Boards");
            yield return Of("0.16.0", "\uE71B", Lang.T("Une connexion plus sûre avec les autres logiciels"),
                            Lang.T("Un logiciel relié au moteur de Perlia pouvait parfois perdre une réponse sous Windows. Le moteur lui laisse maintenant le temps de la recevoir avant de fermer la connexion."), "Programs");
            yield return Of("0.15.0", "\uE7A7", Lang.T("Annuler ce qu’un programme a changé"),
                            Lang.T("Avant chaque programme, Perlia copie le dossier ouvert. Il montre ensuite les fichiers créés, changés ou effacés, et « Annuler » les remet comme avant. Ce qui se passe hors du dossier ou sur Internet ne s’annule pas."), "Python");
            yield return Of("0.15.0", "\uE943", Lang.T("Des sites en PHP qui marchent mieux"),
                            Lang.T("Perlia dit au modèle ce qui manque au PHP de votre PC, et si son heure n’est pas la vôtre. Le modèle peut ainsi corriger sa page de lui-même."), "Python");
            yield return Of("0.14.0", "\uE7C4", Lang.T("Perlia se sert d’un navigateur"),
                            Lang.T("Activez-le dans Réglages, puis demandez par exemple « Va sur ce site et trouve l’article le moins cher ». Vous voyez tout ce qu’il fait. Il demande votre accord avant chaque nouveau site, et vous laisse toujours payer vous-même."), "Browser");
            yield return Of("0.14.0", "\uE8A7", Lang.T("Les pages web se montrent toutes seules"),
                            Lang.T("Demandez par exemple « Crée une page pour mon club de marche ». Elle s’ouvre dans une fenêtre, sans Internet, et se rafraîchit après chaque changement."), "Answers");
            yield return Of("0.14.0", "\uE756", Lang.T("Des programmes sur votre PC"),
                            Lang.T("Perlia peut lancer PHP, Node ou Python pour essayer ce qu’il écrit et vous montrer un site. Il attend votre accord, sauf pour un simple calcul. Ces programmes ont maintenant les mêmes droits que vous : lisez avant d’accepter. Un réglage permet de revenir à la boîte fermée."), "Python");
            yield return Of("0.13.0", "\uE70F", Lang.T("Vos consignes, et celles de Perlia"),
                            Lang.T("Dites une fois pour toutes comment répondre, par exemple « Tutoie-moi » ou « Réponds court ». Vous pouvez aussi lire tout ce que Perlia dit au modèle, et couper ses habitudes."), "Instructions");
            if (Painter.Possible)
                yield return Of("0.12.0", "\uE771", Lang.T("La retouche d’images"),
                                Lang.T("Joignez une photo et demandez par exemple « Enlève le fond », « Ajoute de la neige » ou « Mets la porte en bleu ». L’original reste intact. Il faut d’abord télécharger un modèle, une seule fois."), "Pictures");
            if (Natural.Possible)
                yield return Of("0.11.0", "\uE767", Lang.T("Une voix naturelle"),
                                Lang.T("Perlia peut lire ses réponses avec une voix bien plus agréable que celles de Windows. Elle se télécharge une seule fois : {0}.", ModelDownload.Size(Natural.Size(Lang.Code))), "Voice");
            yield return Of("0.11.0", "\uE70B", Lang.T("Une mémoire entre les discussions"),
                            Lang.T("Dites par exemple « Retiens que je m’appelle Anna ». Perlia s’en sert dans toutes les discussions. Vous pouvez voir la liste, la corriger et l’effacer."), "Remember");
            yield return Of("0.11.0", "\uE7BA", Lang.T("Un modèle sans barrière, à part"),
                            Lang.T("Pour les adultes qui le veulent : une version du modèle qui ne refuse presque rien. Elle se télécharge à part, après un avertissement. Le modèle se choisit ensuite en bas à gauche. Rien ne change si vous n’y touchez pas."), "Engine");
            yield return Of("0.10.0", "\uE8EF", Lang.T("Des calculs, des tableaux et des graphiques"),
                            Lang.T("Le modèle peut écrire un petit programme pour analyser un classeur ou un fichier CSV et en tracer le graphique. Il faut d’abord télécharger Python, une seule fois : 53 Mo."), "Python");
            yield return Of("0.10.0", "\uE8B7", Lang.T("Beaucoup de fichiers à la fois"),
                            Lang.T("Ouvrez un dossier et demandez par exemple « Renomme ces photos d’après leur date ». Perlia montre les changements et attend votre accord."), "Python");
            yield return Of("0.10.0", "\uE8BD", Lang.T("Des questions avant de commencer"),
                            Lang.T("Demandez par exemple « Crée un petit jeu ». Perlia vous demande d’abord où vous y jouerez et ce que vous voulez : cliquez sur vos réponses. Une page web s’enregistre ensuite d’un clic."), null);
            if (Painter.Possible)
                yield return Of("0.9.0", "\uEB9F", Lang.T("Des photos, des illustrations et des affiches"),
                                Lang.T("Demandez par exemple « Fais-moi une photo d’un phare au coucher du soleil ». Il faut d’abord télécharger un modèle de 6,2 Go, une seule fois."), "Pictures");
            yield return Of("0.9.0", "\uE840", Lang.T("Perlia sous la main"),
                            Lang.T("Il peut s’ouvrir avec Windows et rester près de l’horloge quand vous fermez sa fenêtre. C’est à vous de l’activer."), "General");
            yield return Of("0.9.0", "\uE713", Lang.T("Des réglages plus clairs"),
                            Lang.T("Ils sont rangés par thème. Le petit « i » à côté d’un titre en dit plus."), "General");
        }
    }

    sealed partial class Launcher
    {
        Version newsSeen;  // the news up to this version were shown

        void WireNews()
        {
            Find<Button>("NewsAgainButton").Click += (s, e) => ShowNews(false);
            Find<Button>("NewsGoButton").Click += (s, e) => Find<RadioButton>((string)((Button)s).Tag).IsChecked = true;
            Find<Button>("NewsOlderButton").Click += (s, e) => OpenPage(Update.Project + "/releases");
            window.Loaded += (s, e) => { if (underTerms == null && News.All().Any(Unseen)) ShowNews(true); };  // also when it opens long after Perlia
        }

        bool Unseen(News news) { return news.Version > newsSeen && news.Version <= Update.Current; }

        void ShowNews(bool updated)
        {
            var told = News.All().Where(n => updated ? Unseen(n) : n.Version <= Update.Current).ToList();
            var list = Find<StackPanel>("NewsList");
            list.Children.Clear();
            foreach (var version in told.GroupBy(n => n.Version))
            {
                list.Children.Add(new TextBlock { Text = Lang.T("Version {0}", version.Key), Style = (Style)window.FindResource("SectionTitle"), Margin = new Thickness(0, 24, 0, 0) });
                var rows = new StackPanel();
                foreach (var news in version)
                {
                    if (rows.Children.Count > 0) rows.Children.Add(new Border { Style = (Style)window.FindResource("Rule") });
                    rows.Children.Add(NewsRow(news));
                }
                list.Children.Add(new Border { Child = rows, Style = (Style)window.FindResource("Card") });
            }
            Find<TextBlock>("NewsHint").Text = updated ? Lang.T("Perlia vient d’être mis à jour. Vos discussions et vos réglages sont toujours là. Pour relire cette page : Réglages, « Général ».")
                                                       : Lang.T("Cette page s’ouvre après chaque mise à jour.");
            var go = Find<Button>("NewsGoButton");
            go.Content = updated ? Lang.T("Commencer") : Lang.T("Retour");
            go.Tag = updated ? "ChatNav" : "SettingsNav";
            foreach (var name in new[] { "Chat", "Extensions", "Settings", "Help", "Log" }) Find<RadioButton>(name + "Nav").IsChecked = false;  // so that each of them can be chosen
            ShowPage("News");
            Find<ScrollViewer>("NewsPage").ScrollToTop();
            go.Focus();
            if (!updated) return;
            newsSeen = Update.Current;
            SaveSettings();
        }

        FrameworkElement NewsRow(News news)
        {
            var row = new DockPanel { Style = (Style)window.FindResource("Row") };
            var icon = new TextBlock { Text = news.Icon, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 20, Width = 38, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) };
            icon.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            row.Children.Add(icon);
            var open = new Button { Content = Lang.T("Voir le réglage"), Visibility = news.Setting == null ? Visibility.Collapsed : Visibility.Visible, Margin = new Thickness(20, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetHelpText(open, news.Title);  // several buttons have the same name
            open.Click += (s, e) => { Find<RadioButton>(news.Setting + "Tab").IsChecked = true; Find<RadioButton>("SettingsNav").IsChecked = true; };
            DockPanel.SetDock(open, Dock.Right);
            row.Children.Add(open);
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = news.Title, Style = (Style)window.FindResource("Name") });
            text.Children.Add(new TextBlock { Text = news.Text, Style = (Style)window.FindResource("Hint") });
            row.Children.Add(text);
            return row;
        }
    }
}
