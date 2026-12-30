// Gives a program the Wi-Fi of the user without the model ever seeing its password: the model writes two marks, and Perlia puts the
// name and the password there just before the program is compiled or sent. They are typed in fields of Perlia, encrypted on this PC
// for this Windows account, and hidden from all that a board or a tool writes back. The board itself does hold them.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Perlia
{
    sealed class Wifi
    {
        const string Marks = "PERLIA_WIFI_(NAME|PASSWORD)";

        public readonly string Name, Password;  // the password is empty for an open network

        public Wifi(string name, string password) { Name = name; Password = password; }

        // To compile a program that is not sent.
        public static readonly Wifi Example = new Wifi("example", "example-password");

        // Null if there is none.
        public static Wifi Load(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var saved = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser)).Split('\n');
                return saved.Length == 2 && saved[0].Length > 0 ? new Wifi(saved[0], saved[1]) : null;
            }
            catch (CryptographicException) { return null; }  // from another account of Windows
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        public static void Save(string path, Wifi wifi)
        {
            if (wifi == null) { File.Delete(path); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, ProtectedData.Protect(Encoding.UTF8.GetBytes(wifi.Name + "\n" + wifi.Password), null, DataProtectionScope.CurrentUser));
        }

        // Why a network cannot be used, or null.
        public static string Wrong(string name, string password)
        {
            int size = Encoding.UTF8.GetByteCount(name);
            if (size == 0) return Lang.T("Il manque le nom du réseau.");
            if (size > 32) return Lang.T("Ce nom de réseau est trop long.");
            if (password.Length > 0 && (password.Length < 8 || Encoding.UTF8.GetByteCount(password) > 64)) return Lang.T("Un mot de passe Wi-Fi a de 8 à 63 caractères.");
            return (name + password).Any(char.IsControl) ? Lang.T("Il contient un caractère que la carte ne prend pas.") : null;
        }

        public static bool Wanted(string program) { return Regex.IsMatch(program, @"\b" + Marks + @"\b"); }

        // The program with the name and the password in place of their marks. Its lines keep their numbers.
        public string Fill(string program, bool python)
        {
            // A model may define the marks itself, to be understood.
            program = python ? Regex.Replace(program, @"^([ \t]*)" + Marks + @"[ \t]*=.*$", "$1pass", RegexOptions.Multiline) : Regex.Replace(program, @"^[ \t]*#[ \t]*define[ \t]+" + Marks + @"\b.*$", "", RegexOptions.Multiline);
            return Regex.Replace(program, "\"" + Marks + "\"|'" + Marks + @"'|\b" + Marks + @"\b", m => Quoted(m.Value.Contains("NAME") ? Name : Password, python));
        }

        static string Quoted(string text, bool python)
        {
            var quoted = new StringBuilder("\"");
            if (python) foreach (var c in text) quoted.Append(c < ' ' || c > '~' || c == '"' || c == '\\' ? "\\u" + ((int)c).ToString("x4") : c.ToString());
            else foreach (var b in Encoding.UTF8.GetBytes(text)) quoted.Append(b < ' ' || b > '~' || b == '"' || b == '\\' || b == '?' ? "\\" + Convert.ToString(b, 8).PadLeft(3, '0') : ((char)b).ToString());
            return quoted.Append('"').ToString();
        }

        // A text without the password, as it is or as it was written in a program.
        public string Hide(string text)
        {
            if (Password.Length == 0) return text;
            foreach (var form in new[] { Password, Quoted(Password, false).Trim('"'), Quoted(Password, true).Trim('"') }.Distinct()) text = text.Replace(form, "••••••••");
            return text;
        }
    }

    sealed partial class Launcher
    {
        Wifi wifi;  // null when the user has not given one

        static string WifiPath { get { return DataFile("wifi.dat"); } }

        // What may be shown or told of a text that comes from a board or from its tools. From any thread.
        string Unnamed(string text)
        {
            var now = wifi;
            return now == null || text == null ? text : now.Hide(text);
        }

        // The two fields. "done" gets the network once it is saved, or null if the user would rather not.
        UIElement WifiFields(string yes, string no, Action<Wifi> done, bool card)
        {
            var name = new TextBox { Text = wifi == null ? "" : wifi.Name, MaxLength = 32, Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
            var password = new PasswordBox { MaxLength = 64, Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(name, Lang.T("Nom du réseau Wi-Fi"));
            AutomationProperties.SetName(password, Lang.T("Mot de passe du Wi-Fi"));
            var wrong = Hint("", "Bad");
            wrong.Margin = new Thickness(0, 6, 0, 0);
            wrong.Visibility = Visibility.Collapsed;
            AutomationProperties.SetLiveSetting(wrong, AutomationLiveSetting.Polite);
            Action save = () =>
            {
                var problem = Wifi.Wrong(name.Text.Trim(), password.Password);
                if (problem == null)
                    try
                    {
                        var given = new Wifi(name.Text.Trim(), password.Password);
                        Wifi.Save(WifiPath, given);
                        wifi = given;
                        password.Clear();
                        done(given);
                        return;
                    }
                    catch (IOException e) { problem = e.Message; }
                    catch (UnauthorizedAccessException e) { problem = e.Message; }
                wrong.Text = problem;
                wrong.Visibility = Visibility.Visible;
            };
            password.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; save(); } };
            var agree = new Button { Content = yes, Margin = new Thickness(0, 0, 8, 0) };
            if (card) agree.Style = (Style)window.FindResource("Primary");
            agree.Click += (s, e) => save();
            var leave = new Button { Content = no };
            leave.Click += (s, e) => { password.Clear(); done(null); };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            buttons.Children.Add(agree);
            buttons.Children.Add(leave);
            Func<string, UIElement> label = text => new TextBlock { Text = text, FontSize = 13, Margin = new Thickness(0, 10, 0, 4) };
            var fields = new StackPanel();
            foreach (var each in new[] { label(Lang.T("Nom du réseau")), name, label(Lang.T("Mot de passe (vide si le réseau n’en a pas)")), password, wrong, buttons }) fields.Children.Add(each);
            return fields;
        }

        // The Wi-Fi for a program, asked in the discussion if the user has not given it yet. Null if they refuse.
        async Task<Wifi> NeedWifi(Chat chat, Panel trail, List<object> done, Board board, Action<string> wait, CancellationToken cancel)
        {
            if (wifi != null) return wifi;
            wait(Lang.T("En attente de votre Wi-Fi…"));
            var reply = new TaskCompletionSource<Wifi>();
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = Lang.T("Ce programme connecte la carte {0} à votre Wi-Fi", Which(board)), FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            content.Children.Add(Hint(Lang.T("Perlia met le mot de passe dans le programme au moment de l’envoi : le modèle ne le voit pas. Il est gardé chiffré sur ce PC, mais la carte le contient, comme la copie de son programme que Perlia garde pour pouvoir le remettre. La plupart des cartes ne connaissent que le Wi-Fi 2,4 GHz.")));
            content.Children.Add(WifiFields(Lang.T("Utiliser ce Wi-Fi"), Lang.T("Refuser"), given => reply.TrySetResult(given), true));
            var card = new Border { Child = content, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 14, 18, 16), Margin = new Thickness(0, 4, 0, 14) };
            card.SetResourceReference(Border.BackgroundProperty, "Panel");
            card.SetResourceReference(Border.BorderBrushProperty, "Accent");
            trail.Children.Add(card);
            asking = true;
            Refresh();
            if (chat == current)
            {
                chat.Panel.UpdateLayout();
                card.BringIntoView();
            }
            CallUser(Lang.T("Le modèle attend votre accord."));
            Wifi answer;
            try
            {
                using (cancel.Register(() => window.Dispatcher.BeginInvoke(new Action(() => reply.TrySetCanceled())))) answer = await reply.Task;
            }
            finally
            {
                asking = false;
                trail.Children.Remove(card);
                Refresh();
                ShowWifi(false);
            }
            if (answer == null) TellBoard(chat, trail, done, new Dictionary<string, object> { { "shown", Lang.T("Refusé : {0}", Lang.T("donner le Wi-Fi à la carte {0}", Which(board))) } });
            return answer;
        }

        static string WifiRefused { get { return Lang.T("(L’utilisateur n’a pas voulu donner son Wi-Fi : rien n’a été envoyé. N’insiste pas et ne demande pas le mot de passe. Demande-lui ce qu’il préfère.)"); } }

        // For the model, after a program that holds the Wi-Fi: only the user can correct it.
        static string WifiGiven { get { return Lang.T("(Le Wi-Fi de l’utilisateur est dans ce programme. Si la carte ne s’y connecte pas, demande-lui de corriger le nom ou le mot de passe dans Réglages, « Cartes », « Wi-Fi des cartes », puis renvoie le programme.)"); } }

        // ---- In the settings ----

        void WireWifi()
        {
            wifi = Wifi.Load(WifiPath);
            Find<Button>("WifiButton").Click += (s, e) => ShowWifi(true);
            Find<Button>("WifiForget").Click += (s, e) =>
            {
                try { Wifi.Save(WifiPath, null); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                wifi = null;
                ShowWifi(false);
            };
            ShowWifi(false);
        }

        void ShowWifi(bool change)
        {
            var place = Find<ContentControl>("WifiPlace");
            place.Content = change ? WifiFields(Lang.T("Enregistrer"), Lang.T("Annuler"), given => ShowWifi(false), false) : null;
            Find<TextBlock>("WifiNote").Text = wifi == null ? Lang.T("Pour les programmes qui connectent une carte à Internet. Perlia y met le mot de passe lui-même : le modèle ne le voit jamais.")
                : Lang.T("« {0} » est gardé chiffré sur ce PC. Perlia le met lui-même dans les programmes : le modèle ne voit jamais le mot de passe.", wifi.Name);
            var button = Find<Button>("WifiButton");
            button.Content = wifi == null ? Lang.T("Indiquer le Wi-Fi…") : Lang.T("Changer…");
            button.Visibility = change ? Visibility.Collapsed : Visibility.Visible;
            Find<Button>("WifiForget").Visibility = wifi == null || change ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
