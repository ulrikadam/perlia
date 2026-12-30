// The terms of use, in plain words: shown over the whole window before the first use, then again only if they change, and always in Help.
// They forbid nothing that the license of Perlia allows: they say what it does and who answers for what.
// Whoever changes their meaning changes Terms.Date: everyone then reads them again.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Perlia
{
    sealed class Terms
    {
        public static readonly DateTime Date = new DateTime(2026, 12, 30);

        public string Title, LinkText, Link;
        public string[] Lines;  // "- " starts an item of a list

        static Terms Of(string title, params string[] lines) { return new Terms { Title = title, Lines = lines }; }

        public static IEnumerable<string> Short()
        {
            yield return Lang.T("Perlia est gratuit, libre, et encore à l’essai.");
            yield return Lang.T("Le modèle peut se tromper : vérifiez ce qui compte.");
            yield return Lang.T("Quand Perlia agit pour vous, ce que vous acceptez est votre décision.");
            yield return Lang.T("Vos discussions restent sur ce PC, sauf ce qui part sur Internet quand vous activez la recherche web, une connexion, le navigateur ou un appareil Android.");
            yield return Lang.T("Perlia est fourni tel quel, sans garantie.");
        }

        public static IEnumerable<Terms> All()
        {
            var license = Of(Lang.T("Ce qu’est Perlia"),
                Lang.T("Perlia est un logiciel libre, publié par ulrikadam sous la licence Apache 2.0. Vous pouvez l’utiliser, le copier et le modifier selon cette licence. Ces conditions ne vous retirent aucun de ces droits."),
                Lang.T("C’est une version d’essai : gardez une copie de vos fichiers importants."));
            license.LinkText = Lang.T("Lire la licence, en anglais");
            license.Link = Update.Project + "/blob/main/LICENSE";
            yield return license;
            yield return Of(Lang.T("Le modèle peut se tromper"),
                Lang.T("Le modèle est une intelligence artificielle, pas une personne. Il peut donner une réponse fausse avec assurance. Ne vous en servez pas à la place d’un médecin, d’un avocat ou d’un conseiller financier, ni quand une erreur mettrait quelqu’un en danger."));
            yield return Of(Lang.T("Ce que vous en faites"),
                Lang.T("Vous répondez de ce que vous demandez et de ce que vous publiez. Respectez la loi, les droits d’auteur, la vie privée et l’image des autres."),
                Lang.T("Les images créées ou retouchées par Perlia portent dans leur fichier une mention qui dit qu’une machine les a faites. Si vous publiez une image qui pourrait passer pour une vraie photo, dites qu’elle vient d’une IA."));
            yield return Of(Lang.T("Quand Perlia agit pour vous"),
                Lang.T("Perlia peut lancer des programmes et, si vous l’activez, modifier un dossier, se servir de vos connexions, piloter un navigateur ou un appareil Android et programmer une carte électronique."),
                "- " + Lang.T("Les programmes et les commandes du modèle ont les mêmes droits que vous sur ce PC : une erreur peut effacer vos fichiers ou envoyer des données. Perlia vous les montre avant de les lancer, sauf les simples calculs. Refusez ce que vous ne comprenez pas, ou choisissez la boîte fermée dans Réglages, « Programmes »."),
                "- " + Lang.T("Lisez la demande avant de cliquer sur « Autoriser » : vous répondez de ce que vous acceptez. En mode automatique, Perlia demande moins souvent, et vous répondez aussi de ce qu’il fait alors."),
                "- " + Lang.T("Ne laissez pas le navigateur travailler sans surveillance. Une page peut chercher à tromper le modèle, et les protections de Perlia peuvent laisser passer une erreur."),
                "- " + Lang.T("Chaque site a ses propres règles, et certains interdisent les outils automatiques : c’est à vous de les respecter."),
                "- " + Lang.T("Connecter votre propre Chrome donne accès à tous les comptes qui y sont ouverts. Déconnectez-le quand vous avez fini."),
                "- " + Lang.T("Un programme envoyé sur une carte électronique efface le précédent et peut mettre en marche ce qui y est branché. Vérifiez le montage vous-même, et ne laissez pas sans surveillance ce qui chauffe, bouge ou touche au secteur."),
                "- " + Lang.T("Sur un appareil Android, le modèle agit avec vos comptes : un message envoyé ou un appel passé est réel. N’acceptez que ce que vous avez relu, et désactivez le débogage USB quand vous avez fini."),
                "- " + Lang.T("Les paiements, les mots de passe et les vérifications contre les robots restent à votre charge."));
            var data = Of(Lang.T("Vos données"),
                Lang.T("Perlia n’envoie rien à son auteur. Un rapport de problème ne part que si vous le publiez vous-même. La page du projet décrit ce qui part sur Internet, et quand."));
            data.LinkText = Lang.T("Voir la page du projet");
            data.Link = Update.Project + (Lang.Code == "fr" ? "#vos-données" : "/blob/main/.github/README.en.md#your-data");
            yield return data;
            yield return Of(Lang.T("Le modèle sans barrière"),
                Lang.T("Ce modèle facultatif ne refuse presque rien, même ce qui est dangereux ou illégal. Il est réservé aux adultes et a sa propre licence, à respecter aussi. Ne le laissez pas à la portée d’un enfant."));
            yield return Of(Lang.T("Garantie et responsabilité"),
                Lang.T("Perlia est fourni tel quel, sans garantie d’aucune sorte. Ses auteurs ne répondent pas des dommages liés à son usage, comme une perte de données, un message envoyé par erreur ou un achat non voulu. Les articles 7 et 8 de la licence donnent le texte complet."),
                Lang.T("Ces limites valent autant que la loi le permet. Elles ne vous retirent pas les droits que la loi de votre pays vous garantit."));
            yield return Of(Lang.T("Ce que d’autres ont fait"),
                Lang.T("Les modèles, les voix et les programmes joints viennent d’autres auteurs et ont leur propre licence : le fichier NOTICE, installé avec Perlia, en donne la liste. Les services en ligne que vous reliez ont aussi leurs conditions."));
            yield return Of(Lang.T("Si ces conditions changent"),
                Lang.T("Perlia vous montre la nouvelle version après la mise à jour. La date en haut de la page est celle de la version que vous lisez."));
        }
    }

    sealed partial class Launcher
    {
        const string TermsForm = "yyyy-MM-dd";
        DateTime termsRead;  // the date of the terms that the user has read, or none
        List<UIElement> underTerms;  // what waits until they are read

        // First of all: until the terms are read, the shortcuts of the window do nothing.
        void WireTerms()
        {
            window.PreviewKeyDown += (s, e) => { if (underTerms != null && (Keyboard.Modifiers & ModifierKeys.Control) != 0) e.Handled = true; };
            window.Loaded += (s, e) => { if (termsRead < Terms.Date) ShowTerms(true); };
            Find<Button>("TermsGoButton").Click += (s, e) => { if (underTerms != null) TermsUnderstood(); else Find<RadioButton>("HelpNav").IsChecked = true; };
            Find<Button>("TermsQuitButton").Click += (s, e) => { leaving = true; window.Close(); };
            Find<Button>("HelpTermsButton").Click += (s, e) => ShowTerms(false);
        }

        void ShowTerms(bool first)
        {
            var list = Find<StackPanel>("TermsList");
            list.Children.Clear();
            var summary = new StackPanel();
            foreach (var line in Terms.Short()) summary.Children.Add(TermsLine(line, true));
            list.Children.Add(new Border { Child = summary, Style = (Style)window.FindResource("Card"), Padding = new Thickness(22, 14, 22, 14), Margin = new Thickness(0, 16, 0, 0) });
            foreach (var part in Terms.All())
            {
                list.Children.Add(new TextBlock { Text = part.Title, Style = (Style)window.FindResource("Name"), Margin = new Thickness(0, 22, 0, 4) });
                foreach (var line in part.Lines) list.Children.Add(TermsLine(line.StartsWith("- ", StringComparison.Ordinal) ? line.Substring(2) : line, line.StartsWith("- ", StringComparison.Ordinal)));
                if (part.Link == null) continue;
                var link = new Button { Content = part.LinkText, Style = (Style)window.FindResource("Quiet"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-10, 2, 0, 0) };
                var address = part.Link;
                link.Click += (s, e) => OpenPage(address);
                list.Children.Add(link);
            }
            var date = Lang.T("Version du {0}.", Terms.Date.ToString("d", Lang.Culture));
            Find<TextBlock>("TermsHint").Text = (!first ? "" : termsRead == DateTime.MinValue ? Lang.T("À lire une fois, avant de commencer. Vous retrouverez ce texte dans l’Aide.") + " " : Lang.T("Ces conditions ont changé. Vous retrouverez ce texte dans l’Aide.") + " ") + date;
            Find<Button>("TermsGoButton").Content = first ? Lang.T("J’ai compris") : Lang.T("Retour");
            Find<Button>("TermsQuitButton").Visibility = first ? Visibility.Visible : Visibility.Collapsed;
            var page = Find<FrameworkElement>("TermsPage");
            Grid.SetColumn(page, first ? 0 : 1);
            Grid.SetColumnSpan(page, first ? 3 : 1);
            if (first)
            {
                underTerms = ((Panel)page.Parent).Children.Cast<UIElement>().Where(c => c != page && c.IsEnabled).ToList();
                foreach (var part in underTerms) part.IsEnabled = false;
                page.Visibility = Visibility.Visible;
            }
            else
            {
                Find<RadioButton>("HelpNav").IsChecked = false;  // so that it can be chosen again
                ShowPage("Terms");
            }
            var scroll = Find<ScrollViewer>("TermsScroll");
            scroll.ScrollToTop();
            scroll.Focus();  // the keys move the text; Enter does not close it by accident
        }

        void TermsUnderstood()
        {
            foreach (var part in underTerms) part.IsEnabled = true;
            underTerms = null;
            ShowBackstage();
            Find<FrameworkElement>("TermsPage").Visibility = Visibility.Collapsed;
            termsRead = Terms.Date;
            SaveSettings();
            if (News.All().Any(Unseen)) ShowNews(true);  // they waited: whoever quits here has not seen them
            else inputBox.Focus();
        }

        FrameworkElement TermsLine(string text, bool item)
        {
            var line = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 21, Margin = new Thickness(0, 3, 0, 3) };
            if (!item) return line;
            var row = new DockPanel();
            var dot = new TextBlock { Text = "•", Width = 18, LineHeight = 21, Margin = new Thickness(0, 3, 0, 3) };
            dot.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            row.Children.Add(dot);
            row.Children.Add(line);
            return row;
        }
    }
}
