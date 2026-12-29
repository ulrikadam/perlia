// Shows the user the page that the model has just written, in a window of Chrome or Edge of its own. Nobody has read this page
// yet, and it opens by itself: it gets no Internet, no file outside its folder and none of the user's accounts, so that
// whatever a document or a web site made the model write in it goes nowhere. "Ouvrir avec Internet" is a click of the user.
// A site that needs a program (Programs.cs) is another matter: the user has agreed to its launch, and it gets the Internet too.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Perlia
{
    // One window, without tabs nor address bar. The next page takes the place of the one before.
    sealed class Viewer : IDisposable
    {
        public Action Ended;           // the user has closed it
        public Action<string> Wanted;  // a site that the page asked for, in vain

        public bool Online { get; private set; }  // for a site of this PC, and not for pages alone
        readonly Remote remote = new Remote();
        readonly Job job = new Job();
        Process process;
        string root = "";
        int over;

        // Its profile keeps what the pages keep, such as the best score of a game.
        public static async Task<Viewer> Start(string program, string profile, Rect place, bool online)
        {
            var viewer = new Viewer { Online = online };
            try
            {
                Directory.CreateDirectory(Path.Combine(profile, "Default"));
                var choices = Path.Combine(profile, "Default", "Preferences");
                // As in Trial.cs: video calls go around the proxy, but for this setting.
                if (!File.Exists(choices)) File.WriteAllText(choices, "{\"download\":{\"prompt_for_download\":true},\"webrtc\":{\"ip_handling_policy\":\"disable_non_proxied_udp\",\"multiple_routes_enabled\":false,\"nonproxied_udp_enabled\":false}}");
                File.Delete(Path.Combine(profile, "DevToolsActivePort"));
                viewer.process = Process.Start(new ProcessStartInfo(program, "--app=about:blank --remote-debugging-port=0 --user-data-dir=\"" + profile + "\"" +
                    (online ? "" : " --proxy-server=http://127.0.0.1:9 --proxy-bypass-list=<-loopback> --host-resolver-rules=\"MAP * ~NOTFOUND\"") +
                    " --no-first-run --no-default-browser-check --disable-extensions --disable-sync --disable-background-networking --disable-component-update --disable-default-apps" +
                    " --disable-features=msImplicitSignin,msForceBrowserSignIn --hide-crash-restore-bubble" +
                    string.Format(CultureInfo.InvariantCulture, " --window-position={0:0},{1:0} --window-size={2:0},{3:0}", place.X, place.Y, place.Width, place.Height)) { UseShellExecute = false });
                viewer.job.Add(viewer.process);
                var address = await Trial.Address(profile, viewer.process, CancellationToken.None).ConfigureAwait(false);
                if (address == null) throw new BrowserProblem(Lang.T("Le navigateur ne s’ouvre pas"));
                viewer.remote.Happened = viewer.Note;
                viewer.remote.Ended = viewer.End;
                await viewer.remote.Open(address, CancellationToken.None).ConfigureAwait(false);
                var pages = Launcher.Get(await viewer.remote.Do("Target.getTargets").ConfigureAwait(false), "targetInfos") as IList ?? new object[0];
                var page = pages.Cast<object>().FirstOrDefault(t => Launcher.Get(t, "type") as string == "page");
                if (page == null) throw new IOException();
                viewer.remote.Session = Launcher.Get(await viewer.remote.Do("Target.attachToTarget", Trial.With("targetId", Launcher.Get(page, "targetId"), "flatten", true)).ConfigureAwait(false), "sessionId") as string;
                if (viewer.remote.Session == null) throw new IOException();
                await viewer.remote.Do("Page.enable").ConfigureAwait(false);
                if (!online) await viewer.remote.Do("Fetch.enable", Trial.With("patterns", new[] { Trial.With("urlPattern", "*") })).ConfigureAwait(false);
                return viewer;
            }
            catch (Exception e)
            {
                viewer.Dispose();
                if (Pilot.Closed(e) || e is UnauthorizedAccessException || e is System.ComponentModel.Win32Exception || e is TimeoutException) throw new BrowserProblem(Lang.T("Le navigateur ne s’ouvre pas"));
                throw;
            }
        }

        // "root" is the folder whose files the page may use, null for a site.
        public async Task Show(string root, string page, bool front)
        {
            if (root != null) this.root = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            await remote.Do("Page.navigate", Trial.With("url", new Uri(page).AbsoluteUri)).ConfigureAwait(false);
            if (front) await remote.Do("Page.bringToFront").ConfigureAwait(false);
        }

        void Note(string method, object details)
        {
            if (method == "Fetch.requestPaused")
            {
                var id = Launcher.Get(details, "requestId");
                var url = Launcher.Get(Launcher.Get(details, "request"), "url") as string ?? "";
                Uri uri;
                bool allowed = false;
                if (Uri.TryCreate(url, UriKind.Absolute, out uri))
                {
                    if (uri.IsFile) allowed = !uri.IsUnc && Path.GetFullPath(uri.LocalPath).StartsWith(root, StringComparison.OrdinalIgnoreCase);
                    else if (uri.Scheme == "http" || uri.Scheme == "https") { var wanted = Wanted; if (wanted != null) wanted(uri.Host); }
                    else allowed = uri.Scheme == "data" || uri.Scheme == "blob" || uri.Scheme == "about";
                }
                var answer = allowed ? remote.Do("Fetch.continueRequest", Trial.With("requestId", id)) : remote.Do("Fetch.failRequest", Trial.With("requestId", id, "errorReason", "InternetDisconnected"));
            }
            // A page that asks before it is left would keep the next one waiting.
            else if (method == "Page.javascriptDialogOpening" && Launcher.Get(details, "type") as string == "beforeunload") { var closing = remote.Do("Page.handleJavaScriptDialog", Trial.With("accept", true)); }
            else if (method == "Target.detachedFromTarget") End();
        }

        void End()
        {
            var ended = Ended;
            if (ended != null) ended();
        }

        // Closes the window, so that it saves what its pages keep.
        public void Dispose()
        {
            if (Interlocked.Exchange(ref over, 1) == 1) return;
            Ended = null;
            if (process != null)
                try
                {
                    var closing = remote.Do("Browser.close", null, true);
                    process.WaitForExit(2500);
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            remote.Dispose();
            job.Dispose();
            if (process != null) process.Dispose();
        }
    }

    // ---- In the window ----

    sealed partial class Launcher
    {
        ComboBox showBox;
        Viewer viewer;     // null when its window is not open
        bool presenting;

        static string ShownPlace { get { return DataFile("shown"); } }

        // The last whole page written in an answer, or null.
        static string PageIn(string answer)
        {
            return Regex.Matches(answer, @"^```[^\n]*\n(.*?)^```", RegexOptions.Singleline | RegexOptions.Multiline).Cast<Match>().Select(m => m.Groups[1].Value).LastOrDefault(code => IsPage(code.Split('\n')));
        }

        static byte[] PageBytes(string page) { return new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(page.Replace("\r", "").Replace("\n", "\r\n"))).ToArray(); }

        // The files that an answer has written in the folder, by itself or with a program.
        static List<string> Written(IEnumerable<object> work)
        {
            return work.Where(step => Get(step, "kind") is string && (string)Get(step, "kind") != "move" && !Equals(Get(step, "undone"), true)).Select(step => Get(step, "path") as string)
                       .Concat(work.Where(step => !Equals(Get(step, "undone"), true)).SelectMany(step => (Get(step, "written") as IList ?? new object[0]).OfType<string>())).Where(path => path != null).ToList();
        }

        // The page of a site in PHP that an answer has written, or null: its index, else the script itself.
        static string MainScript(string root, IEnumerable<object> work)
        {
            var script = Written(work).Where(p => p.EndsWith(".php", StringComparison.OrdinalIgnoreCase)).Select(p => Path.GetFullPath(Path.Combine(root, p))).Where(File.Exists)
                                      .OrderBy(p => p.Count(c => c == '\\')).ThenBy(p => Path.GetFileName(p).Equals("index.php", StringComparison.OrdinalIgnoreCase) ? 0 : 1).FirstOrDefault();
            return script == null ? null : new[] { "index.php", "index.html" }.Select(name => Path.Combine(Path.GetDirectoryName(script), name)).FirstOrDefault(File.Exists) ?? script;
        }

        // The page to show among the files that an answer has written in the folder: the first one that a visitor would open. Null if there is none.
        static string MainPage(string root, IEnumerable<object> work)
        {
            var paths = Written(work);
            if (paths.Count == 0) return null;
            return Trial.Touched(root, paths).OrderBy(p => Regex.IsMatch(Path.GetFileName(p), @"^index\.html?$", RegexOptions.IgnoreCase) ? 0 : 1).ThenBy(p => p.Count(c => c == '\\')).FirstOrDefault();
        }

        // What shows the page of an answer, or null if it has none. The place below holds what there is to say about it.
        Action<bool> Presents(Chat chat, Dictionary<string, object> message, Panel below)
        {
            var file = Get(message, "page") as string;
            var serve = Get(message, "serve") as string;
            if (file != null && serve != null && Runs) TellServed(below, Live(chat, file, serve));
            if (file != null && serve != null) return Runs ? (Action<bool>)(asked => PresentSite(chat, file, serve, below, asked)) : null;
            if (file != null && Regex.IsMatch(file, @"\.html?$", RegexOptions.IgnoreCase) && Path.IsPathRooted(file) && File.Exists(file))
            {
                bool inside = chat.Folder != null && file.StartsWith(chat.Folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
                return asked => Present(() => file, inside ? chat.Folder : Path.GetDirectoryName(file), below, asked);
            }
            var page = PageIn((string)message["content"]);
            if (page == null) return null;
            return asked => Present(() => Lay(page), ShownPlace, below, asked);
        }

        // Writes a page that is only in the discussion where the browser can open it. The copies go away after a day.
        static string Lay(string page)
        {
            Directory.CreateDirectory(ShownPlace);
            foreach (var old in new DirectoryInfo(ShownPlace).GetFiles().Where(f => f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1)).ToList()) try { old.Delete(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            var bytes = PageBytes(page);
            using (var hash = SHA256.Create())
            {
                var path = Path.Combine(ShownPlace, string.Concat(hash.ComputeHash(bytes).Take(8).Select(b => b.ToString("x2"))) + ".html");
                File.WriteAllBytes(path, bytes);
                return path;
            }
        }

        // "asked" when the user has clicked for it. Otherwise the window neither opens over their other programs, nor comes before them.
        async void Present(Func<string> page, string root, Panel below, bool asked)
        {
            if (presenting || !asked && viewer == null && (hidden || !window.IsActive)) return;
            presenting = true;
            bool front = asked || window.IsActive;
            string problem = null;
            try
            {
                var path = await Task.Run(page);
                bool online = path.StartsWith("http", StringComparison.Ordinal);
                if (viewer != null && viewer.Online != online) CloseViewer(viewer);
                for (int i = 0; ; i++)
                {
                    bool open = viewer != null;
                    if (!open) await OpenViewer(online);
                    var sites = new List<string>();
                    below.Children.Clear();
                    viewer.Wanted = site => window.Dispatcher.BeginInvoke(new Action(() => TellOnline(below, path, sites, site)));
                    if (front) AllowSetForegroundWindow(-1);
                    var shown = viewer;
                    try { await Task.Run(() => shown.Show(root, path, front)); break; }
                    catch (Exception e) { if (!Pilot.Closed(e) && !(e is TimeoutException)) throw; }
                    // It was closed meanwhile, or its page is in an endless loop.
                    CloseViewer(shown);
                    if (!open || i > 0) throw new BrowserProblem(Lang.T("Le navigateur ne s’ouvre pas"));
                }
            }
            catch (BrowserProblem e) { problem = e.Message; }
            catch (IOException e) { problem = e.Message.TrimEnd('.'); }
            catch (UnauthorizedAccessException e) { problem = e.Message.TrimEnd('.'); }
            finally { presenting = false; }
            if (problem != null && asked && !closing) MessageBox.Show(window, problem + ".", "Perlia", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        async Task OpenViewer(bool online)
        {
            var program = browserProgram ?? Trial.Browser("msedge.exe", "chrome.exe");
            if (program == null) throw new BrowserProblem(Lang.T("Il faut Google Chrome ou Microsoft Edge sur ce PC"));
            var area = SystemParameters.WorkArea;
            double width = Math.Min(1200, area.Width * 0.65), height = Math.Min(900, area.Height - 40);
            var place = new Rect(area.Right - width - 10, area.Top + 20, width, height);
            // A browser does not open the profile of another.
            var profile = Path.Combine(DataFile("pages"), Path.GetFileNameWithoutExtension(program).ToLowerInvariant() + (online ? "-sites" : ""));
            var opened = await Task.Run(() => Viewer.Start(program, profile, place, online));
            if (closing) { opened.Dispose(); throw new BrowserProblem(""); }
            viewer = opened;
            opened.Ended = () => window.Dispatcher.BeginInvoke(new Action(() => CloseViewer(opened)));
        }

        void CloseViewer(Viewer closed)
        {
            if (closed == null) return;
            if (viewer == closed) viewer = null;
            Task.Run(() => closed.Dispose());  // it may take a moment
        }

        // Says what the page lacks without Internet, and offers it in the browser that the user has chosen in Windows.
        void TellOnline(Panel below, string path, List<string> sites, string site)
        {
            if (sites.Contains(site) || sites.Count == 3) return;
            sites.Add(site);
            below.Children.Clear();
            below.Children.Add(new TextBlock { Text = Lang.T("Cette page demande Internet ({0}), que sa fenêtre n’a pas : il peut y manquer quelque chose.", string.Join(", ", sites)), TextWrapping = TextWrapping.Wrap, Style = (Style)window.FindResource("Hint"), Margin = new Thickness(0, 6, 0, 0) });
            var open = new Button { Content = Lang.T("Ouvrir avec Internet"), ToolTip = Lang.T("Dans votre navigateur habituel"), Style = (Style)window.FindResource("Again"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-9, 2, 0, 0) };
            open.Click += (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
                catch (System.ComponentModel.Win32Exception problem) { MessageBox.Show(window, problem.Message, "Perlia", MessageBoxButton.OK, MessageBoxImage.Warning); }
            };
            below.Children.Add(open);
        }
    }
}
