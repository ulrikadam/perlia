// The model without guardrails: the same model, changed by DealignAI so that it refuses almost nothing. Perlia never chooses
// it: the user asks for it, reads a warning first, and the window says so as long as this model is the one that answers.
// Nothing else changes with it: Perlia still asks before it touches files, searches the web or uses a connection.
using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Perlia
{
    sealed partial class Launcher
    {
        TextBlock unguardedNote;
        Button unguardedButton, unguardedRemoveButton;
        ComboBox modelPick;              // the usual model, then this one
        bool filling;                    // it is not the user who changes it
        bool unguarded;                  // it is the model in use
        bool unguardedAccepted;          // the user has read the warning
        string unguardedFolder = "";     // where it is, or where its download began
        string usualFolder = "";         // the usual model, to come back to
        string knownFolder = "", agreedFolder;  // the last folder of the model, and one that the user has just accepted
        string unguardedProblem;         // why its download stopped
        ModelDownload unguardedDownload; // beside the model in use; null when none is in progress
        readonly System.Windows.Threading.DispatcherTimer unguardedTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };

        string ModelInUse { get { return unguarded ? ModelDownload.UnguardedName : ModelDownload.ModelName; } }

        void WireUnguarded()
        {
            unguardedNote = Find<TextBlock>("UnguardedNote");
            unguardedButton = Find<Button>("UnguardedButton");
            unguardedRemoveButton = Find<Button>("UnguardedRemoveButton");
            unguardedTimer.Tick += (s, e) => ShowUnguarded();
            unguardedButton.Click += (s, e) => PressUnguarded();
            unguardedRemoveButton.Click += (s, e) => RemoveUnguarded();
            Find<Button>("ModelOtherButton").Click += (s, e) => ChooseOther();
            modelPick = Find<ComboBox>("ModelPickBox");
            Fill(modelPick, Lang.T("Modèle habituel"), "usual", Lang.T("Modèle sans barrière"), "unguarded");
            modelPick.DropDownOpened += (s, e) => ShowPick(true);
            modelPick.PreviewMouseWheel += (s, e) => { if (!modelPick.IsDropDownOpen) e.Handled = true; };  // the wheel must not change the model
            modelPick.SelectionChanged += (s, e) =>
            {
                if (filling) return;
                bool other = Value(modelPick) == "unguarded";
                window.Dispatcher.BeginInvoke(new Action(() =>  // once the list is closed
                {
                    ShowPick(false);  // the one in use, until the other is accepted
                    if (other != unguarded) Pick();
                }));
            };
        }

        // "size" and "place" when it must be downloaded first.
        bool AcceptUnguarded(string size, string place)
        {
            var text = Lang.T("Ce modèle est sans barrière.\n\nLe modèle habituel refuse les demandes dangereuses ou illégales. Celui-ci a été modifié pour ne presque rien refuser. Ses réponses peuvent être dangereuses, illégales, choquantes ou fausses, souvent sans vous prévenir." +
                              "\n\n•  Il est réservé aux adultes. Ne le laissez pas à la portée d’un enfant.\n•  Vous êtes responsable de ce que vous lui demandez et de ce que vous en faites.\n•  Ne suivez pas ses conseils sur la santé, la sécurité ou le droit sans les vérifier ailleurs." +
                              "\n\nIl vient de DealignAI, et non des auteurs du modèle ni de Perlia. Sa licence permet un usage personnel ou dans votre entreprise. Elle interdit d’en faire un service pour d’autres personnes, même gratuit.");
            if (size != null) text += "\n\n" + Lang.T("À télécharger : {0}, depuis Hugging Face, dans {1}.", size, place);
            text += "\n\n" + (size != null ? Lang.T("Voulez-vous le télécharger ?") : Lang.T("Voulez-vous l’utiliser ?"));
            if (MessageBox.Show(window, text, "Perlia", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return false;
            unguardedAccepted = true;
            return true;
        }

        // Each time that this model is chosen: shorter once the user has read all of it.
        bool AgreeUnguarded(string folder)
        {
            if (!unguardedAccepted ? !AcceptUnguarded(null, null)
                : MessageBox.Show(window, Lang.T("Passer au modèle sans barrière ?\n\nIl ne refuse presque rien, même ce qui est dangereux ou illégal, et il peut se tromper sans vous prévenir. Il est réservé aux adultes : ne le laissez pas à la portée d’un enfant.\n\nIl répondra à partir de votre prochaine question, dans toutes les discussions."),
                    "Perlia", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return false;
            agreedFolder = folder;
            return true;
        }

        // Called when the folder of the model has changed. False if this model may not be used: another folder was then put in the settings.
        bool KnowModel(string folder)
        {
            unguarded = missing == null && ModelDownload.Unguarded(folder);
            if (missing == null && !unguarded) usualFolder = folder;
            bool chosen = window.IsLoaded && folder != knownFolder && folder != agreedFolder;  // by hand, in the settings
            knownFolder = folder;
            agreedFolder = null;
            if (unguarded && (chosen || !unguardedAccepted) && !(window.IsLoaded && AgreeUnguarded(folder)))
            {
                unguarded = false;
                unguardedFolder = folder;
                knownFolder = "";
                modelBox.Text = Usual();
                return false;
            }
            if (unguarded || NameOf(folder) == ModelDownload.UnguardedName) unguardedFolder = folder;
            ShowPick(false);
            ShowUnguarded();
            ShowPictures();
            if (unguarded) { LetGo(ref apart); LetGo(ref yours); StopServed(); androidScreen = null; }
            ShowPython();
            ShowBrowser();
            ShowBoards();
            ShowAndroid();
            return true;
        }

        static bool IsUsual(string folder) { return ModelDownload.Missing(folder) == null && !ModelDownload.Unguarded(folder); }

        // Where the usual model is, empty if it is not on this PC.
        string Usual()
        {
            if (IsUsual(usualFolder)) return usualFolder;
            var beside = unguardedFolder.Length == 0 ? null : Path.GetDirectoryName(unguardedFolder);
            if (beside != null && IsUsual(Path.Combine(beside, ModelDownload.ModelName))) return Path.Combine(beside, ModelDownload.ModelName);
            var found = FindModel(ModelDownload.ModelName);
            return IsUsual(found) ? found : "";
        }

        // The files of this model, where they are or where they should go: beside the model in use if there is room.
        ModelDownload Unguarded()
        {
            string parent = null;
            if (Path.GetFileName(unguardedFolder).Equals(ModelDownload.UnguardedName, StringComparison.OrdinalIgnoreCase) && Directory.Exists(unguardedFolder)) parent = Path.GetDirectoryName(unguardedFolder);
            if (parent == null)
            {
                var beside = Folder(modelBox).Length == 0 ? null : Path.GetDirectoryName(Folder(modelBox));
                if (beside != null && ModelDownload.IsHardDisk(beside) != true)
                {
                    var here = new ModelDownload(beside, ModelDownload.UnguardedName, false);
                    if (here.Begun || ModelDownload.Free(beside) > here.Total + (3L << 30)) return here;
                }
            }
            return new ModelDownload(parent ?? ModelDownload.Suggest(ModelDownload.UnguardedName), ModelDownload.UnguardedName, false);
        }

        void PressUnguarded()
        {
            if (unguardedDownload != null) { unguardedDownload.Stop(); return; }
            if (download != null || answering != null) return;
            if (unguarded)
            {
                wanted = ModelDownload.ModelName;  // if it is not on this PC any more
                SwitchTo(Usual());
                return;
            }
            if (ModelDownload.Missing(unguardedFolder) == null && ModelDownload.Unguarded(unguardedFolder))
            {
                if (AgreeUnguarded(unguardedFolder)) SwitchTo(unguardedFolder);
                return;
            }
            if (missing != null)  // the page of the download can also choose the disk, and brings the small model
            {
                if (wanted != ModelDownload.UnguardedName) ChooseOther();
                if (wanted == ModelDownload.UnguardedName) ShowDownloadPage();
                return;
            }
            var next = Unguarded();
            if (next.Begun && unguardedAccepted || AcceptUnguarded(ModelDownload.Size(next.Total - next.Done), Path.GetDirectoryName(next.Model))) DownloadUnguarded(next);
        }

        // The user has chosen the other model in the list, at the bottom left.
        void Pick()
        {
            if (unguardedDownload == null) PressUnguarded();
            if (unguardedDownload == null) return;
            Find<RadioButton>("EngineTab").IsChecked = true;  // its download shows there
            Find<RadioButton>("SettingsNav").IsChecked = true;
        }

        // "open": says what is missing beside the model that is not in use.
        void ShowPick(bool open)
        {
            string usual = Lang.T("Modèle habituel"), other = Lang.T("Modèle sans barrière");
            if (open && unguarded && Usual().Length == 0) usual = Lang.T("{0} (à télécharger)", usual);
            if (open && !unguarded)
            {
                var now = unguardedDownload;
                if (now != null) other = Lang.T("{0} (téléchargement : {1} %)", other, ((int)(100.0 * now.Done / now.Total)).ToString(Lang.Culture));
                else if (ModelDownload.Missing(unguardedFolder) != null) other = Lang.T("{0} (à télécharger)", other);
            }
            filling = true;
            var labels = new[] { usual, other };
            for (int i = 0; i < 2; i++)
                if (((Choice)modelPick.Items[i]).Label != labels[i]) modelPick.Items[i] = new Choice(labels[i], ((Choice)modelPick.Items[i]).Value);
            modelPick.SelectedIndex = unguarded ? 1 : 0;
            filling = false;
            modelPick.SetResourceReference(Control.ForegroundProperty, unguarded ? "Warn" : "Ink");
            Find<FrameworkElement>("UnguardedMark").Visibility = unguarded ? Visibility.Visible : Visibility.Collapsed;
            Find<FrameworkElement>("ModelPick").Visibility = missing == null ? Visibility.Visible : Visibility.Collapsed;  // else the page of the download has the choice
        }

        void ShowDownloadPage()
        {
            if (chatNav.IsChecked == true) Open(Blank());
            else chatNav.IsChecked = true;
        }

        // The next question starts the engine with the other model.
        void SwitchTo(string folder)
        {
            bool on = engine.Running;
            if (on) StopEngine();
            modelBox.Text = folder;
            if (on) halted = false;  // it was not the user who stopped it
            SaveSettings();
            if (missing != null) ShowDownloadPage();
        }

        async void DownloadUnguarded(ModelDownload started)
        {
            unguardedDownload = started;
            unguardedFolder = started.Model;  // to go on from there after a restart
            unguardedProblem = null;
            SaveSettings();
            unguardedTimer.Start();
            StayAwake();
            ShowUnguarded();
            bool complete = false;
            try
            {
                await started.Run();
                complete = true;
            }
            catch (OperationCanceledException) { }
            catch (DownloadProblem stop) { unguardedProblem = Lang.T("Le téléchargement s’est arrêté : {0}.", stop.Message); }
            unguardedDownload = null;
            unguardedTimer.Stop();
            StayAwake();
            if (closing) return;
            ShowUnguarded();
            if (complete || unguardedProblem != null) CallUser(unguardedProblem ?? Lang.T("Le modèle sans barrière est téléchargé. Pour l’utiliser, choisissez-le en bas à gauche."));
        }

        void RemoveUnguarded()
        {
            if (unguarded || unguardedDownload != null || download != null) return;
            var files = new ModelDownload(Path.GetDirectoryName(unguardedFolder), ModelDownload.UnguardedName, false);
            if (MessageBox.Show(window, Lang.T("Supprimer le modèle sans barrière ?\n\nSes fichiers seront effacés de {0}, ce qui libère {1}. Il faudra les télécharger à nouveau pour s’en resservir. Le modèle habituel n’est pas touché.", files.Model, ModelDownload.Size(files.Done)),
                "Perlia", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            unguardedProblem = null;
            try { files.Remove(); }
            catch (IOException problem) { unguardedProblem = problem.Message; }
            catch (UnauthorizedAccessException problem) { unguardedProblem = problem.Message; }
            ShowUnguarded();
        }

        void ShowUnguarded()
        {
            var now = unguardedDownload;
            bool own = Path.GetFileName(unguardedFolder).Equals(ModelDownload.UnguardedName, StringComparison.OrdinalIgnoreCase) && Directory.Exists(unguardedFolder);
            bool ready = now == null && ModelDownload.Missing(unguardedFolder) == null && ModelDownload.Unguarded(unguardedFolder);
            var files = now == null && own ? new ModelDownload(Path.GetDirectoryName(unguardedFolder), ModelDownload.UnguardedName, false) : null;
            bool begun = !ready && files != null && files.Begun;
            unguardedNote.Text = now != null ? Lang.T("Téléchargement du modèle : {0} %.", ((int)(100.0 * now.Done / now.Total)).ToString(Lang.Culture)) + (now.Trouble != null ? " " + Lang.T("Rien n’arrive pour l’instant : {0}. Perlia réessaie tout seul.", now.Trouble) : "")
                               : unguardedProblem != null ? unguardedProblem
                               : unguarded ? Lang.T("C’est lui qui répond en ce moment. Il ne refuse presque rien : ne le laissez pas à un enfant, et vérifiez tout ce qu’il dit.")
                               : ready ? Lang.T("Il est sur ce PC, mais il ne sert pas en ce moment.")
                               : begun ? Lang.T("Téléchargement en pause. Il reprendra où il en était.")
                                       : Lang.T("Une version du modèle qui ne refuse presque rien, même ce qui est dangereux ou illégal. Réservée aux adultes. Elle s’ajoute au modèle habituel.");
            unguardedButton.Content = now != null ? Lang.T("Mettre en pause") : unguarded ? Lang.T("Revenir au modèle habituel") : ready ? Lang.T("Utiliser") : begun ? Lang.T("Reprendre") : Lang.T("Télécharger");
            AllowUnguarded();
            unguardedRemoveButton.Visibility = now == null && !unguarded && download == null && files != null && files.Begun ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetName(unguardedButton, Lang.T("Modèle sans barrière") + " : " + unguardedButton.Content);
            AutomationProperties.SetName(unguardedRemoveButton, Lang.T("Modèle sans barrière") + " : " + unguardedRemoveButton.Content);
        }

        void AllowUnguarded()
        {
            modelPick.IsEnabled = download == null && answering == null && state != State.Stopping;
            unguardedButton.IsEnabled = unguardedDownload != null || modelPick.IsEnabled;
        }

        // ---- On the page of the first download ----

        void ChooseOther()
        {
            if (download != null) return;
            bool other = wanted != ModelDownload.UnguardedName;
            if (other && !AcceptUnguarded(ModelDownload.Size(new ModelDownload(place, ModelDownload.UnguardedName).Total), place)) return;
            wanted = other ? ModelDownload.UnguardedName : ModelDownload.ModelName;
            modelProblem = null;
            var folder = Path.Combine(place, wanted);
            agreedFolder = other ? folder : null;
            modelBox.Text = Directory.Exists(folder) ? folder : "";
            if (missing != null) ShowModel();
        }

        void CloseUnguarded() { if (unguardedDownload != null) unguardedDownload.Stop(); }
    }
}
