// Perlia can stay near the clock when its window is closed, and open there with Windows. Both are choices of the user, off at first.
// The engine goes on in the meantime: it answers other programs, and frees the graphics card after the usual delay.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Perlia
{
    // The programs that Windows opens with the session of the user. Its registry is the only place that says whether Perlia is one of them.
    static class Startup
    {
        const string Name = "Perlia", Programs = @"Software\Microsoft\Windows\CurrentVersion\Run",
                     Choices = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        public const string Quietly = "--tray";  // without the window

        static string Command { get { return "\"" + Assembly.GetExecutingAssembly().Location + "\" " + Quietly; } }

        static object Read(string place)
        {
            try { using (var key = Registry.CurrentUser.OpenSubKey(place)) return key == null ? null : key.GetValue(Name); }
            catch (Exception e) { if (!Refusal(e)) throw; return null; }
        }

        static bool Refusal(Exception e) { return e is SecurityException || e is UnauthorizedAccessException || e is IOException; }

        public static bool On { get { return Read(Programs) is string; } }

        // Switched off in the Task Manager or in the settings of Windows. Perlia says so, but does not overrule it.
        public static bool Blocked { get { var choice = Read(Choices) as byte[]; return choice != null && choice.Length > 0 && (choice[0] & 1) == 1; } }

        // False if Windows refuses.
        public static bool Set(bool on)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(Programs))
                    if (on) key.SetValue(Name, Command); else key.DeleteValue(Name, false);
                return true;
            }
            catch (Exception e) { if (!Refusal(e)) throw; return false; }
        }

        // The program may have moved since.
        public static void Follow()
        {
            var command = Read(Programs) as string;
            if (command != null && command != Command) Set(true);
        }
    }

    sealed partial class Launcher
    {
        const string OpenCall = "Perlia.Open";  // from a second Perlia, which then ends

        Forms.NotifyIcon tray;
        ToggleButton startupSwitch, traySwitch;
        TextBlock startupNote;
        bool hidden, trayTold, showingStartup, startupRefused;
        bool leaving;  // closing the window now ends the program
        bool ending;   // so does Windows

        void WireTray()
        {
            startupSwitch = Find<ToggleButton>("StartupSwitch");
            startupNote = Find<TextBlock>("StartupNote");
            traySwitch = Find<ToggleButton>("TraySwitch");
            Startup.Follow();
            ShowStartup();
            RoutedEventHandler turned = (s, e) =>
            {
                if (showingStartup) return;
                startupRefused = !Startup.Set(startupSwitch.IsChecked == true);
                ShowStartup();
            };
            startupSwitch.Checked += turned;
            startupSwitch.Unchecked += turned;
            traySwitch.Checked += (s, e) => ShowTray();
            traySwitch.Unchecked += (s, e) => ShowTray();
            window.Activated += (s, e) => ShowStartup();  // the user may have changed it in Windows
            window.Closed += (s, e) => { if (tray != null) tray.Dispose(); };
        }

        void ShowStartup()
        {
            showingStartup = true;
            startupSwitch.IsChecked = Startup.On;
            showingStartup = false;
            startupNote.Text = startupRefused ? Lang.T("Windows a refusé ce changement.")
                             : Lang.T("Windows a désactivé ce lancement. Réactivez Perlia dans les paramètres de Windows : Applications, puis Démarrage.");
            startupNote.Visibility = startupRefused || Startup.On && Startup.Blocked ? Visibility.Visible : Visibility.Collapsed;
        }

        // The icon is there while it is of use: the window stays after it is closed, or is not open.
        void ShowTray()
        {
            bool wanted = traySwitch.IsChecked == true || hidden || Watching;
            if (tray == null)
            {
                if (!wanted) return;
                tray = new Forms.NotifyIcon();
                using (var icon = Assembly.GetExecutingAssembly().GetManifestResourceStream("Launcher.ico")) tray.Icon = new System.Drawing.Icon(icon, Forms.SystemInformation.SmallIconSize);
                tray.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) ShowWindow(); else if (e.Button == Forms.MouseButtons.Right) OpenTrayMenu(); };
                tray.BalloonTipClicked += (s, e) => { if (alerted != null && !closing) OpenLive(alerted); else ShowWindow(); };
            }
            var text = Lang.T("Perlia : {0}", stateText.Text);
            tray.Text = text.Length < 64 ? text : "Perlia";  // Windows takes no more
            tray.Visible = wanted;
        }

        void OpenTrayMenu()
        {
            var menu = new ContextMenu { Placement = PlacementMode.MousePoint };
            menu.Resources.MergedDictionaries.Add(window.Resources);  // the colors: this menu is in no window
            menu.Style = (Style)window.FindResource("Menu");
            Action<string, Action> add = (label, act) =>
            {
                var row = new MenuItem { Header = label, Style = (Style)window.FindResource("MenuRow") };
                row.Click += (s, e) => act();
                menu.Items.Add(row);
            };
            add(Lang.T("Ouvrir Perlia"), ShowWindow);
            add(Lang.T("Nouvelle discussion"), () => { ShowWindow(); if (closing) return; chatNav.IsChecked = true; Open(Blank()); });
            if (engine.Running && state != State.Stopping) add(Lang.T("Arrêter le moteur"), StopEngine);
            add(Lang.T("Quitter Perlia"), () => { leaving = true; window.Close(); });
            menu.Closed += (s, e) => menu.Resources.MergedDictionaries.Clear();
            // Windows closes the menu of a program that is not in front, and a click elsewhere would not close it.
            SetForegroundWindow(new WindowInteropHelper(window).Handle);
            menu.IsOpen = true;
        }

        void ShowWindow()
        {
            if (closing) { reopen = true; return; }  // the engine is stopping: open again right after
            hidden = false;
            window.Show();
            ShowTray();
            if (window.WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(window);
            window.Activate();
            if (Find<FrameworkElement>("ChatPage").IsVisible) inputBox.Focus();
        }

        // Whether closing the window only hides it.
        bool Stays() { return (traySwitch.IsChecked == true || Watching) && !leaving && !closing && !reopen && install == null; }

        void HideWindow()
        {
            SaveSettings();
            StopReading();
            FinishDictation(false);  // the microphone never listens behind a hidden window
            window.Hide();
            hidden = true;
            ShowTray();
            if (Watching) { alerted = null; Notify(Lang.T("Perlia continue de surveiller la carte, ici, près de l’horloge. Un clic droit sur son icône permet de le quitter.")); return; }
            if (trayTold) return;
            trayTold = true;
            alerted = null;
            Notify(Lang.T("Perlia reste ici, près de l’horloge. Cliquez sur son icône pour le rouvrir. Un clic droit permet de le quitter."));
        }

        void Notify(string text)
        {
            if (tray != null && tray.Visible) tray.ShowBalloonTip(8000, "Perlia", text, Forms.ToolTipIcon.None);
        }

        // Something waits for the user, who looks elsewhere.
        void CallUser(string text)
        {
            if (closing || !hidden && window.IsActive) return;
            alerted = null;
            if (hidden) Notify(text);
            else FlashWindow(new WindowInteropHelper(window).Handle, true);
        }

        // ---- One Perlia at a time ----

        // Asks the Perlia that already runs to open its window. False if it does not listen.
        static bool CallOther()
        {
            EventWaitHandle call;
            if (!EventWaitHandle.TryOpenExisting(OpenCall, out call)) return false;
            AllowSetForegroundWindow(-1);  // only this program, just opened by the user, may give it the foreground
            using (call) return call.Set();
        }

        static void Run(Launcher launcher, bool quietly)
        {
            var program = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose, MainWindow = launcher.window };  // hidden or not
            program.SessionEnding += (s, e) => launcher.leaving = launcher.ending = true;
            using (var call = new EventWaitHandle(false, EventResetMode.AutoReset, OpenCall))
            {
                var waiting = ThreadPool.RegisterWaitForSingleObject(call, (s, late) => launcher.window.Dispatcher.BeginInvoke(new Action(launcher.ShowWindow)), null, -1, false);
                if (quietly)
                {
                    new WindowInteropHelper(launcher.window).EnsureHandle();
                    launcher.hidden = true;
                    launcher.ShowTray();
                    program.Run();
                }
                else program.Run(launcher.window);
                waiting.Unregister(null);
            }
        }

        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int program);
    }
}
