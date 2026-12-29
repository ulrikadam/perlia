// Tries a page that the model wrote, as a person would: opens it in a hidden Edge or Chrome, clicks its buttons, presses
// its keys, and tells what happened. The page gets no Internet, no file outside its folder, and a browser of its own,
// with none of the user's accounts, which is deleted afterwards.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Perlia
{
    // Commands to a browser, and its events. https://chromedevtools.github.io/devtools-protocol/
    sealed class Remote : IDisposable
    {
        const int Patience = 8000;  // milliseconds for an answer: a page in an endless loop gives none
        readonly ClientWebSocket socket = new ClientWebSocket();
        readonly CancellationTokenSource closed = new CancellationTokenSource();
        readonly SemaphoreSlim sending = new SemaphoreSlim(1);
        readonly Dictionary<int, TaskCompletionSource<object>> waiting = new Dictionary<int, TaskCompletionSource<object>>();
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        int last;
        bool over;

        public string Session;  // of the page, once attached
        public Action<string, object> Happened;
        public Action Ended;    // the browser was closed, or let go


        public async Task Open(string address, CancellationToken cancel)
        {
            socket.Options.Proxy = null;
            await socket.ConnectAsync(new Uri(address), cancel).ConfigureAwait(false);
            var reading = Listen();
        }

        async Task Listen()
        {
            var buffer = new byte[1 << 16];
            var whole = new MemoryStream();
            try
            {
                while (true)
                {
                    var part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), closed.Token).ConfigureAwait(false);
                    if (part.MessageType == WebSocketMessageType.Close) break;
                    whole.Write(buffer, 0, part.Count);
                    if (!part.EndOfMessage) continue;
                    var message = json.DeserializeObject(Encoding.UTF8.GetString(whole.GetBuffer(), 0, (int)whole.Length));
                    whole.SetLength(0);
                    var id = Launcher.Get(message, "id") as int?;
                    if (id == null)
                    {
                        Happened((string)Launcher.Get(message, "method"), Launcher.Get(message, "params"));
                        continue;
                    }
                    TaskCompletionSource<object> asked;
                    lock (waiting) if (waiting.TryGetValue(id.Value, out asked)) waiting.Remove(id.Value);
                    if (asked != null) asked.TrySetResult(Launcher.Get(message, "result"));  // null after an error
                }
            }
            catch (Exception e) { if (!(e is WebSocketException || e is OperationCanceledException || e is ObjectDisposedException || e is IOException)) throw; }
            lock (waiting)
            {
                foreach (var asked in waiting.Values) asked.TrySetResult(null);
                waiting.Clear();
                over = true;
            }
            if (Ended != null) Ended();
        }

        // The result, or null if the browser refuses. Throws a TimeoutException if it says nothing.
        // It goes to the page, or else to the browser itself, or to the "session" of a frame of the page.
        public async Task<object> Do(string method, object parameters = null, bool browser = false, string session = null)
        {
            var asked = new TaskCompletionSource<object>();
            int id = Interlocked.Increment(ref last);
            lock (waiting)
            {
                if (over) throw new IOException();
                waiting[id] = asked;
            }
            var message = new Dictionary<string, object> { { "id", id }, { "method", method }, { "params", parameters ?? new Dictionary<string, object>() } };
            if (!browser && (session ?? Session) != null) message["sessionId"] = session ?? Session;
            var bytes = Encoding.UTF8.GetBytes(json.Serialize(message));
            await sending.WaitAsync(closed.Token).ConfigureAwait(false);
            try { await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, closed.Token).ConfigureAwait(false); }
            finally { sending.Release(); }
            if (await Task.WhenAny(asked.Task, Task.Delay(Patience, closed.Token)).ConfigureAwait(false) != asked.Task) throw new TimeoutException();
            return await asked.Task.ConfigureAwait(false);
        }

        public void Dispose()
        {
            closed.Cancel();
            socket.Dispose();
        }
    }

    sealed class Trial
    {
        const int Width = 1280, Height = 800, Narrow = 390;
        const int MostErrors = 8, MostButtons = 6, MostValues = 8, MostFacts = 24;

        public byte[] Picture;      // of the top of the page, JPEG
        public bool Clean = true;   // no error, no missing file and nothing odd
        public bool Faulty;         // its code has something to explain
        public bool Whole = true;   // no script or style of the page is still to be written
        public string Report = "";  // for the model

        readonly string root, file;
        readonly Remote remote = new Remote();
        readonly List<string> errors = new List<string>(), missing = new List<string>(), online = new List<string>(), refused = new List<string>(), odd = new List<string>(), facts = new List<string>();
        readonly TaskCompletionSource<bool> loaded = new TaskCompletionSource<bool>();
        HashSet<string> known = new HashSet<string>();  // names that every page has
        readonly List<object> handlers = new List<object>();  // the functions of the page that answer to events
        string start;  // the button that starts a game, as an expression

        Trial(string root, string file) { this.root = root; this.file = file; }

        // The pages that these changes touched: themselves, or those beside or above that name a changed file.
        public static List<string> Touched(string root, IEnumerable<string> paths)
        {
            root = root.TrimEnd('\\');
            var pages = new List<string>();
            foreach (var path in paths.Where(p => Regex.IsMatch(p ?? "", @"\.(html?|css|m?js|json|svg)$", RegexOptions.IgnoreCase)))
            {
                var full = Path.GetFullPath(Path.Combine(root, path));
                if (Regex.IsMatch(path, @"\.html?$", RegexOptions.IgnoreCase)) { pages.Add(full); continue; }
                for (var folder = Path.GetDirectoryName(full); folder != null && folder.Length >= root.Length; folder = Path.GetDirectoryName(folder))
                    try { pages.AddRange(Directory.EnumerateFiles(folder, "*.htm*").Take(20).Where(p => File.ReadAllText(p).IndexOf(Path.GetFileName(full), StringComparison.OrdinalIgnoreCase) >= 0)); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
            }
            return pages.Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists).ToList();
        }

        static string Browser() { return Browser("msedge.exe", "chrome.exe"); }

        // The path of the first of these programs that is installed, or null.
        internal static string Browser(params string[] names)
        {
            foreach (var name in names)
                foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
                    using (var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + name))
                    {
                        var path = key == null ? null : (key.GetValue(null) as string ?? "").Trim('"');
                        if (!string.IsNullOrEmpty(path) && File.Exists(path)) return path;
                    }
            return null;
        }

        // Null if there is no browser to try it with, or if it does not start.
        public static async Task<Trial> Run(string root, string file, CancellationToken cancel)
        {
            var trial = new Trial(root, file);
            try { if (!await Browse(trial.remote, trial.Note, trial.Use, cancel).ConfigureAwait(false)) return null; }
            catch (TimeoutException) { trial.errors.Add(Lang.T("la page ne répond plus : une boucle sans fin, sans doute")); }
            trial.Tell();
            return trial;
        }

        // Opens a hidden browser for as long as this use of it takes. False if there is none, or if it does not start.
        // Throws a TimeoutException if its page stops answering.
        internal static async Task<bool> Browse(Remote remote, Action<string, object> note, Func<Task> use, CancellationToken cancel)
        {
            var browser = Browser();
            if (browser == null) return false;
            // One stays behind when Perlia is closed at the wrong moment.
            foreach (var old in new DirectoryInfo(Path.GetTempPath()).EnumerateDirectories("perlia-page-*").Where(d => d.CreationTimeUtc < DateTime.UtcNow.AddHours(-1)).ToList()) { var gone = Discard(old.FullName); }
            var profile = Path.Combine(Path.GetTempPath(), "perlia-page-" + Guid.NewGuid().ToString("N"));
            using (var job = new Job())  // ends the browser and all its processes
            using (remote)
            {
                Process process = null;
                try
                {
                    // Video calls go around the proxy. The option of the same name does nothing here; this setting does.
                    Directory.CreateDirectory(Path.Combine(profile, "Default"));
                    File.WriteAllText(Path.Combine(profile, "Default", "Preferences"), "{\"webrtc\":{\"ip_handling_policy\":\"disable_non_proxied_udp\",\"multiple_routes_enabled\":false,\"nonproxied_udp_enabled\":false}}");
                    // Nothing answers at the address of the proxy, so nothing leaves the PC, even what Intercept() does not see.
                    process = Process.Start(new ProcessStartInfo(browser, "--headless=new --remote-debugging-port=0 --user-data-dir=\"" + profile + "\" --window-size=" + Width + "," + Height +
                        " --proxy-server=http://127.0.0.1:9 --proxy-bypass-list=<-loopback> --host-resolver-rules=\"MAP * ~NOTFOUND\"" +
                        " --no-first-run --no-default-browser-check --disable-extensions --disable-sync --disable-background-networking --disable-component-update --disable-default-apps" +
                        " --disable-gpu --enable-unsafe-swiftshader --mute-audio --hide-scrollbars about:blank") { UseShellExecute = false, CreateNoWindow = true });
                    job.Add(process);
                    var address = await Address(profile, process, cancel).ConfigureAwait(false);
                    if (address == null) return false;
                    remote.Happened = note;
                    await remote.Open(address, cancel).ConfigureAwait(false);
                    using (cancel.Register(remote.Dispose)) await use().ConfigureAwait(false);
                    return true;
                }
                catch (Exception e)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (e is WebSocketException || e is OperationCanceledException || e is ObjectDisposedException || e is IOException || e is System.ComponentModel.Win32Exception || e is UnauthorizedAccessException || e is InvalidOperationException) return false;
                    throw;
                }
                finally
                {
                    if (process != null)
                    {
                        try { process.Kill(); process.WaitForExit(3000); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
                        process.Dispose();
                    }
                    var cleaning = Discard(profile);
                }
            }
        }

        // Takes hold of the page that the browser opens with.
        internal static async Task Attach(Remote remote)
        {
            var targets = Launcher.Get(await remote.Do("Target.getTargets").ConfigureAwait(false), "targetInfos") as IList ?? new object[0];
            var page = targets.Cast<object>().FirstOrDefault(t => Launcher.Get(t, "type") as string == "page");
            if (page == null) throw new IOException();
            await remote.Do("Target.setAutoAttach", With("autoAttach", true, "waitForDebuggerOnStart", true, "flatten", true, "filter", new[] { With("type", "page") })).ConfigureAwait(false);
            remote.Session = Launcher.Get(await remote.Do("Target.attachToTarget", With("targetId", Launcher.Get(page, "targetId"), "flatten", true)).ConfigureAwait(false), "sessionId") as string;
        }

        // The browser writes its address in its profile once it listens.
        internal static async Task<string> Address(string profile, Process process, CancellationToken cancel)
        {
            var path = Path.Combine(profile, "DevToolsActivePort");
            for (int i = 0; i < 150 && !process.HasExited; i++)
            {
                await Task.Delay(100, cancel).ConfigureAwait(false);
                try
                {
                    var lines = File.Exists(path) ? File.ReadAllLines(path) : new string[0];
                    if (lines.Length > 1) return "ws://127.0.0.1:" + lines[0].Trim() + lines[1].Trim();
                }
                catch (IOException) { }
            }
            return null;
        }

        // Its processes take a moment to let go of the files.
        static async Task Discard(string profile)
        {
            for (int i = 0; i < 20; i++)
            {
                try { if (Directory.Exists(profile)) Directory.Delete(profile, true); return; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                await Task.Delay(500).ConfigureAwait(false);
            }
        }

        // ---- What the page asks for ----

        // A page waits for the window it opens, which would never come: it gets something that takes every order instead.
        const string Mark = "perlia:window";
        const string NoWindow = "(()=>{const said=console.debug.bind(console),none=new Proxy(function(){},{get:(t,k)=>k===Symbol.toPrimitive?()=>'':none,set:()=>true,apply:()=>none});window.open=()=>{said('" + Mark + "');return none}})()";
        static string Window { get { return Lang.T("La page a voulu ouvrir une autre fenêtre, ce que cet essai ne suit pas"); } }

        internal static Dictionary<string, object> With(params object[] pairs)
        {
            var map = new Dictionary<string, object>();
            for (int i = 0; i < pairs.Length; i += 2) map[(string)pairs[i]] = pairs[i + 1];
            return map;
        }

        static void AddOnce(List<string> list, string text) { lock (list) if (!list.Contains(text)) list.Add(text); }

        void Note(string method, object details)
        {
            if (method == "Fetch.requestPaused") Intercept(details);
            else if (method == "Page.loadEventFired") loaded.TrySetResult(true);
            else if (method == "Page.javascriptDialogOpening")
            {
                AddOnce(facts, Lang.T("La page a affiché un message : « {0} »", Short(Launcher.Get(details, "message") as string, 120)));
                var closing = remote.Do("Page.handleJavaScriptDialog", With("accept", true));
            }
            else if (method == "Target.attachedToTarget" && Equals(Launcher.Get(details, "waitingForDebugger"), true))
            {
                // Another window, that Intercept() would not see: it is closed before it loads anything.
                var target = Launcher.Get(details, "targetInfo");
                AddOnce(facts, Window);
                var closing = remote.Do("Target.closeTarget", With("targetId", Launcher.Get(target, "targetId")), true);
            }
            else if (method == "Runtime.exceptionThrown")
            {
                var thrown = Launcher.Get(details, "exceptionDetails");
                var what = Launcher.Get(Launcher.Get(thrown, "exception"), "description") as string ?? Launcher.Get(Launcher.Get(thrown, "exception"), "value") as string ?? Launcher.Get(thrown, "text") as string;
                AddOnce(errors, Short((what ?? "").Split('\n')[0], 200) + Place(Launcher.Get(thrown, "url") as string, Launcher.Get(thrown, "lineNumber") as int?));
            }
            else if (method == "Runtime.consoleAPICalled" && Equals(Launcher.Get((Launcher.Get(details, "args") as IList ?? new object[0]).Cast<object>().FirstOrDefault(), "value"), Mark)) AddOnce(facts, Window);
            else if (method == "Runtime.consoleAPICalled" && Launcher.Get(details, "type") as string == "error")
            {
                var said = (Launcher.Get(details, "args") as IList ?? new object[0]).Cast<object>().Select(a => Convert.ToString(Launcher.Get(a, "value") ?? Launcher.Get(a, "description"), CultureInfo.InvariantCulture));
                AddOnce(errors, "console.error : " + Short(string.Join(" ", said), 200));
            }
        }

        static string Short(string text, int length)
        {
            text = Regex.Replace(text ?? "", @"\s+", " ").Trim();
            return text.Length > length ? text.Substring(0, length) + "…" : text;
        }

        string Place(string url, int? line)
        {
            Uri uri;
            if (line == null || !Uri.TryCreate(url, UriKind.Absolute, out uri)) return "";
            return " (" + Path.GetFileName(uri.LocalPath) + Lang.T(", ligne {0}", line + 1) + ")";
        }

        // Only the files of the folder are given to the page.
        void Intercept(object details)
        {
            var id = Launcher.Get(details, "requestId");
            var url = Launcher.Get(Launcher.Get(details, "request"), "url") as string ?? "";
            Uri uri;
            bool allowed = false;
            if (Uri.TryCreate(url, UriKind.Absolute, out uri))
            {
                if (uri.IsFile && !uri.IsUnc)
                {
                    var path = Path.GetFullPath(uri.LocalPath);
                    allowed = path.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
                    if (!allowed) AddOnce(refused, Path.GetFileName(path));
                    else if (!File.Exists(path)) AddOnce(missing, path.Substring(root.TrimEnd('\\').Length + 1).Replace('\\', '/'));
                }
                else if (uri.Scheme == "http" || uri.Scheme == "https") AddOnce(online, Short(uri.Host + uri.AbsolutePath, 100));
                else allowed = uri.Scheme == "data" || uri.Scheme == "blob" || uri.Scheme == "about";
            }
            var answer = allowed ? remote.Do("Fetch.continueRequest", With("requestId", id)) : remote.Do("Fetch.failRequest", With("requestId", id, "errorReason", "AccessDenied"));
        }

        // ---- Using it ----

        async Task<object> Eval(string code)
        {
            return Launcher.Get(Launcher.Get(await remote.Do("Runtime.evaluate", With("expression", code, "returnByValue", true, "awaitPromise", true)).ConfigureAwait(false), "result"), "value");
        }

        internal static string Quote(string text) { return new JavaScriptSerializer().Serialize(text); }

        async Task Use()
        {
            await Attach(remote).ConfigureAwait(false);
            await remote.Do("Page.enable").ConfigureAwait(false);
            await remote.Do("Runtime.enable").ConfigureAwait(false);
            await remote.Do("Fetch.enable", With("patterns", new[] { With("urlPattern", "*") })).ConfigureAwait(false);
            await remote.Do("Page.addScriptToEvaluateOnNewDocument", With("source", NoWindow)).ConfigureAwait(false);
            await remote.Do("Browser.setDownloadBehavior", With("behavior", "deny")).ConfigureAwait(false);
            await Size(Width, Height).ConfigureAwait(false);
            known = new HashSet<string>(Strings(await Eval("Object.getOwnPropertyNames(window)").ConfigureAwait(false))) { "perliaSame" };
            var address = new Uri(file).AbsoluteUri;
            await remote.Do("Page.navigate", With("url", address)).ConfigureAwait(false);
            await Task.WhenAny(loaded.Task, Task.Delay(6000)).ConfigureAwait(false);
            await Task.Delay(700).ConfigureAwait(false);

            // Down and up again: many pages only show their parts once they come into view.
            await Eval("(async()=>{const h=document.documentElement;h.style.scrollBehavior='auto';for(let y=0,i=0;y<h.scrollHeight&&i<12;y+=innerHeight*.8,i++){scrollTo(0,y);await new Promise(r=>setTimeout(r,60))}scrollTo(0,0);h.style.scrollBehavior='';})()").ConfigureAwait(false);
            await Task.Delay(500).ConfigureAwait(false);
            var picture = Launcher.Get(await remote.Do("Page.captureScreenshot", With("format", "jpeg", "quality", 80)).ConfigureAwait(false), "data") as string;
            if (picture != null) Picture = Convert.FromBase64String(picture);
            lock (missing) Whole = !missing.Any(f => Regex.IsMatch(f, @"\.(css|m?js)$", RegexOptions.IgnoreCase));
            if (!Whole) return;

            foreach (var id in Strings(await Eval("[...document.querySelectorAll('a[href^=\"#\"]')].map(a=>decodeURIComponent(a.getAttribute('href').slice(1))).filter(i=>i&&i!=='top'&&!document.getElementById(i)&&!document.getElementsByName(i).length)").ConfigureAwait(false)).Distinct().Take(4))
                facts.Add(Lang.T("Un lien mène à « #{0} », qui n’existe pas dans la page", id));
            await Size(Narrow, Height).ConfigureAwait(false);
            await Task.Delay(200).ConfigureAwait(false);
            var wide = await Eval("document.documentElement.scrollWidth").ConfigureAwait(false) as int?;
            if (wide > Narrow + 4) facts.Add(Lang.T("Sur un téléphone de {0} pixels de large, la page en demande {1} : elle déborde", Narrow, wide));
            await Size(Width, Height).ConfigureAwait(false);

            // Those of the window first: a game listens to its keys there.
            await Heard("window", "document", "document.body", "document.querySelector('canvas')", Buttons + "[0]", Forms + "[0]").ConfigureAwait(false);
            await Fill().ConfigureAwait(false);
            await Click().ConfigureAwait(false);
            await Press().ConfigureAwait(false);
            await Touch().ConfigureAwait(false);
        }

        async Task Size(int width, int height)
        {
            await remote.Do("Emulation.setDeviceMetricsOverride", With("width", width, "height", height, "deviceScaleFactor", 1, "mobile", false)).ConfigureAwait(false);
        }

        static IEnumerable<string> Strings(object list) { return (list as IList ?? new object[0]).Cast<object>().OfType<string>(); }

        // Notes in "out" the numbers of a variable, and those just inside it.
        const string See = "const out={};let n=0;const put=(k,v)=>{if(n++<80)out[k]=v};" +
            "const see=(k,v,deep)=>{if(typeof v==='number')put(k,Number.isFinite(v)?Math.round(v*100)/100:String(v));else if(typeof v==='boolean')put(k,v);" +
            "else if(Array.isArray(v))put(k+'.length',v.length);" +
            "else if(v&&typeof v==='object'&&!deep&&!(v instanceof Node)&&v!==window)for(const p of Object.keys(v).slice(0,14))if(!/^(Arrow|Key[A-Z]|Digit|Shift|Control|Enter|Escape|Space|[^xyz]$)/.test(p))see(k+'.'+p,v[p],1)};";

        // The numbers of the page: its variables, and its short texts that have a name.
        async Task<Dictionary<string, object>> Values()
        {
            var names = Strings(Launcher.Get(await remote.Do("Runtime.globalLexicalScopeNames").ConfigureAwait(false), "names"))
                .Concat(Strings(await Eval("Object.getOwnPropertyNames(window)").ConfigureAwait(false)).Where(n => !known.Contains(n)))
                .Where(n => Regex.IsMatch(n, @"^[A-Za-z_$][\w$]*$")).Distinct().Take(80);
            var code = new StringBuilder("(()=>{" + See);
            foreach (var name in names) code.Append("try{see(" + Quote(name) + "," + name + ",0)}catch(e){}");
            code.Append("for(const e of document.querySelectorAll('[id]')){const t=(e.textContent||'').trim();if(!e.children.length&&t.length<40&&/\\d/.test(t)&&!/^(SCRIPT|STYLE)$/.test(e.tagName))put('#'+e.id,t)}return out})()");
            var values = await Eval(code.ToString()).ConfigureAwait(false) as Dictionary<string, object> ?? new Dictionary<string, object>();

            // Many pages keep their variables inside a function, where only what this function made can see them.
            var read = new HashSet<string>();
            foreach (var handler in handlers.Take(6))
            {
                var inside = Launcher.Get(await remote.Do("Runtime.getProperties", With("objectId", handler, "ownProperties", true)).ConfigureAwait(false), "internalProperties") as IList ?? new object[0];
                var scopes = Launcher.Get(Launcher.Get(inside.Cast<object>().FirstOrDefault(p => Launcher.Get(p, "name") as string == "[[Scopes]]"), "value"), "objectId");
                if (scopes == null) continue;
                foreach (var each in Launcher.Get(await remote.Do("Runtime.getProperties", With("objectId", scopes, "ownProperties", true)).ConfigureAwait(false), "result") as IList ?? new object[0])
                {
                    var scope = Launcher.Get(each, "value");
                    if (Launcher.Get(scope, "objectId") == null || Regex.IsMatch(Launcher.Get(scope, "description") as string ?? "", "^(Global|Script)")) continue;
                    var found = Launcher.Get(Launcher.Get(await remote.Do("Runtime.callFunctionOn", With("objectId", Launcher.Get(scope, "objectId"), "returnByValue", true,
                        "functionDeclaration", "function(){" + See + "const s=this.object||this;if(s!==window)for(const k of Object.keys(s).slice(0,80))try{see(k,s[k],0)}catch(e){}return out}")).ConfigureAwait(false), "result"), "value") as Dictionary<string, object>;
                    if (found == null || !read.Add(string.Join(",", found.Keys))) continue;
                    foreach (var pair in found) if (!values.ContainsKey(pair.Key)) values[pair.Key] = pair.Value;
                }
            }
            return values;
        }

        // Each value that changed, from one reading to the next, or else whether what is shown did since "before".
        async Task<string> Changes(List<Dictionary<string, object>> readings, string before)
        {
            // Counters of frames always move, and say nothing.
            var changed = readings[0].Keys.Where(k => !Regex.IsMatch(k, "raf|frame|timer|tick", RegexOptions.IgnoreCase) && readings.Any(r => !r.ContainsKey(k) || !Equals(r[k], readings[0][k])))
                .OrderBy(k => k.StartsWith("#", StringComparison.Ordinal) ? 0 : 1)
                .Select(k => k + " : " + string.Join(" → ", readings.Select(r => r.ContainsKey(k) ? Convert.ToString(r[k], CultureInfo.InvariantCulture) : "?")));
            var lines = changed.Take(MostValues).ToList();
            if (lines.Count > 0) return string.Join(" ; ", lines);
            return before == await Look().ConfigureAwait(false) ? Lang.T("rien ne change") : Lang.T("l’affichage change");
        }

        // The numbers that a series of readings has in common, each with its values.
        static IEnumerable<KeyValuePair<string, double[]>> Series(List<Dictionary<string, object>> readings)
        {
            return readings[0].Keys.Where(k => !k.StartsWith("#", StringComparison.Ordinal) && readings.All(r => r.ContainsKey(k) && (r[k] is int || r[k] is decimal || r[k] is double)))
                .Select(k => new KeyValuePair<string, double[]>(k, readings.Select(r => Number(r[k])).ToArray()));
        }

        static string Row(double[] values) { return string.Join(" → ", values.Select(v => v.ToString("0.##", CultureInfo.InvariantCulture))); }

        const string Speeds = @"(^|[.])(v|vx|vy|dx|dy)$|speed|veloc|vitesse|snelheid|geschwind|accel";

        // A speed that a key raises at a steady pace, and only that key: nothing will stop it. A position does so rightly.
        void Runaway(Dictionary<string, List<Dictionary<string, object>>> held)
        {
            foreach (var key in held)
                foreach (var each in Series(key.Value).Where(s => Regex.IsMatch(s.Key, Speeds, RegexOptions.IgnoreCase)))
                {
                    var v = each.Value;
                    double first = v[1] - v[0], second = v[2] - v[1], all = v[2] - v[0];
                    if (first * second <= 0 || Math.Abs(second) < .8 * Math.Abs(first) || Math.Abs(all) < Math.Max(1, .5 * Math.Abs(v[0]))) continue;
                    if (held.Where(o => o.Key != key.Key).SelectMany(o => Series(o.Value)).Any(o => o.Key == each.Key && Math.Abs(o.Value[2] - o.Value[0]) > Math.Abs(all) / 3)) continue;
                    odd.Add(Lang.T("tant que {0} est maintenue, {1} avance toujours au même rythme ({2}) : rien ne l’arrête", key.Key, each.Key, Row(v)));
                }
        }

        const string Buttons = "[...document.querySelectorAll('button,[role=button],input[type=button],[onclick]')].filter(b=>!b.disabled&&b.offsetWidth&&b.offsetHeight&&!(b.type==='submit'&&b.form)&&!b.matches('a[href]'))";

        async Task ClickOn(string element)
        {
            var at = await Eval("(()=>{const e=" + element + ";if(!e)return null;e.scrollIntoView({block:'center',behavior:'instant'});const r=e.getBoundingClientRect();return [r.left+r.width/2,r.top+r.height/2]})()").ConfigureAwait(false) as IList;
            if (at != null) await Tap(Number(at[0]), Number(at[1])).ConfigureAwait(false);
        }

        static double Number(object value) { return Convert.ToDouble(value, CultureInfo.InvariantCulture); }

        async Task Tap(double x, double y)
        {
            foreach (var type in new[] { "mousePressed", "mouseReleased" })
                await remote.Do("Input.dispatchMouseEvent", With("type", type, "x", x, "y", y, "button", "left", "buttons", type == "mousePressed" ? 1 : 0, "clickCount", 1)).ConfigureAwait(false);
        }

        async Task Click()
        {
            var labels = Strings(await Eval(Buttons + ".map(b=>(b.innerText||b.value||b.title||b.getAttribute('aria-label')||'?').trim())").ConfigureAwait(false)).Select(l => Short(l, 40)).ToList();
            for (int i = 0; i < Math.Min(labels.Count, MostButtons); i++)
            {
                // By its place among them: the others may have changed.
                var button = Buttons + "[" + i + "]";
                if (start == null && Regex.IsMatch(labels[i], @"\b(start|play|go|d[ée]marrer|jouer|commencer|lancer|speel|beginnen|spielen|starten|jugar|empezar|iniciar)\b", RegexOptions.IgnoreCase)) start = button;
                var readings = new List<Dictionary<string, object>> { await Values().ConfigureAwait(false) };
                var before = await Look().ConfigureAwait(false);
                await ClickOn(button).ConfigureAwait(false);
                await Task.Delay(250).ConfigureAwait(false);
                readings.Add(await Values().ConfigureAwait(false));
                var changes = await Changes(readings, before).ConfigureAwait(false);
                facts.Add(Lang.T("Clic sur « {0} » : {1}", labels[i], changes));
            }
        }

        const string Forms = "[...document.forms].filter(f=>f.offsetWidth&&f.offsetHeight)";

        // Fills the forms and sends them, which goes nowhere: many small programs take their orders this way.
        async Task Fill()
        {
            for (int i = 0; i < 2; i++)
            {
                var form = Forms + "[" + i + "]";
                var button = await Eval("(()=>{const f=" + form + ";if(!f)return null;for(const e of f.elements){if(e.disabled||e.readOnly)continue;const t=e.type;" +
                    "const set=v=>{Object.getOwnPropertyDescriptor(Object.getPrototypeOf(e),'value').set.call(e,v)};" +
                    "if(t==='checkbox'||t==='radio'){if(e.required&&!e.checked)e.click();continue}" +
                    "if(/^select/.test(t)){if(e.options.length>1&&!e.value)e.selectedIndex=1}" +
                    "else if(/^(text|search|textarea|password)$/.test(t)){if(!e.value)set('Essai')}else if(t==='email')set('essai@example.com');else if(t==='tel')set('0102030405');else if(t==='url')set('https://example.com');" +
                    "else if(t==='number'||t==='range'){if(!e.value)set(e.min||'5')}else if(t==='date')set('2027-01-15');else if(t==='time')set('10:30');else continue;" +
                    "e.dispatchEvent(new Event('input',{bubbles:true}));e.dispatchEvent(new Event('change',{bubbles:true}))}" +
                    "window.perliaSame=1;const b=[...f.elements].find(e=>e.type==='submit');return b?(b.innerText||b.value||'?').trim():''})()").ConfigureAwait(false) as string;
                if (button == null) return;
                var readings = new List<Dictionary<string, object>> { await Values().ConfigureAwait(false) };
                var before = await Look().ConfigureAwait(false);
                if (button.Length > 0) await ClickOn("[..." + form + ".elements].find(e=>e.type==='submit')").ConfigureAwait(false);
                else await Eval(form + ".requestSubmit()").ConfigureAwait(false);
                await Task.Delay(400).ConfigureAwait(false);
                bool same = await Eval("window.perliaSame").ConfigureAwait(false) != null;
                readings.Add(await Values().ConfigureAwait(false));
                var changes = !same ? Lang.T("la page se recharge") : await Changes(readings, before).ConfigureAwait(false);
                facts.Add(Lang.T("Formulaire rempli et envoyé avec « {0} » : {1}", Short(button, 40), changes));
                if (!same) return;
            }
        }

        // What the page shows, in short: enough to tell whether something changed.
        async Task<string> Look()
        {
            var drawn = Equals(await Eval("!!document.querySelector('canvas')").ConfigureAwait(false), true) ? Launcher.Get(await remote.Do("Page.captureScreenshot", With("format", "jpeg", "quality", 30)).ConfigureAwait(false), "data") as string : null;
            return drawn + await Eval("(()=>{let h=0;const s=document.body?document.body.innerHTML+document.body.innerText+document.body.className+scrollY:'';for(let i=0;i<s.length;i++)h=(h*31+s.charCodeAt(i))|0;return String(h)})()").ConfigureAwait(false) as string;
        }

        // The events that the page listens to, on what a person would touch.
        async Task<HashSet<string>> Heard(params string[] elements)
        {
            var heard = new HashSet<string>();
            foreach (var element in elements)
            {
                // Without a group, the browser does not give the function.
                var id = Launcher.Get(Launcher.Get(await remote.Do("Runtime.evaluate", With("expression", element, "objectGroup", "perlia")).ConfigureAwait(false), "result"), "objectId");
                if (id == null) continue;
                foreach (var each in Launcher.Get(await remote.Do("DOMDebugger.getEventListeners", With("objectId", id)).ConfigureAwait(false), "listeners") as IList ?? new object[0])
                {
                    heard.Add((string)Launcher.Get(each, "type"));
                    var handler = Launcher.Get(Launcher.Get(each, "handler"), "objectId");
                    if (handler != null && handlers.Count < 6) handlers.Add(handler);
                }
            }
            return heard;
        }

        async Task Restart()
        {
            if (start == null) return;
            await ClickOn(start).ConfigureAwait(false);
            await Eval("document.activeElement&&document.activeElement.blur()").ConfigureAwait(false);  // or a space would click it again
            await Task.Delay(150).ConfigureAwait(false);
        }

        // The first two often start a game.
        static readonly Dictionary<string, int> Keys = new Dictionary<string, int> { { "Enter", 13 }, { "Space", 32 }, { "ArrowUp", 38 }, { "ArrowDown", 40 }, { "ArrowLeft", 37 }, { "ArrowRight", 39 } };

        async Task Key(string code, bool down, bool again = false)
        {
            var key = code == "Space" ? " " : code;
            await remote.Do("Input.dispatchKeyEvent", With("type", down ? "rawKeyDown" : "keyUp", "key", key, "code", code, "windowsVirtualKeyCode", Keys[code], "nativeVirtualKeyCode", Keys[code], "autoRepeat", again)).ConfigureAwait(false);
        }

        async Task Press()
        {
            var heard = await Heard("window", "document", "document.body", "document.querySelector('canvas')").ConfigureAwait(false);
            if (!heard.Overlaps(new[] { "keydown", "keyup", "keypress" })) return;
            var source = await Eval("[...document.scripts].map(s=>s.src?'':s.text).join('\\n')").ConfigureAwait(false) as string ?? "";
            foreach (var script in Strings(await Eval("[...document.scripts].map(s=>s.src).filter(s=>s.startsWith('file:'))").ConfigureAwait(false)))
            {
                var path = Path.GetFullPath(new Uri(script).LocalPath);
                if (path.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) && File.Exists(path)) source += File.ReadAllText(path);
            }
            var used = Keys.Keys.Where(k => source.Contains(k) || k == "Space" && Regex.IsMatch(source, "['\"] ['\"]")).ToList();
            if (used.Count == 0) return;
            var measured = new Dictionary<string, List<Dictionary<string, object>>>();
            foreach (var code in used.Concat(new[] { "" }).Take(Math.Max(2, used.Count)))  // with one key only, a time without it to compare
            {
                await Restart().ConfigureAwait(false);
                var held = new List<Dictionary<string, object>> { await Values().ConfigureAwait(false) };
                var before = await Look().ConfigureAwait(false);
                for (int second = 0; second < 2; second++)
                {
                    var clock = Stopwatch.StartNew();
                    for (int i = 0; clock.ElapsedMilliseconds < 1000; i++)
                    {
                        if (code.Length > 0) await Key(code, true, second + i > 0).ConfigureAwait(false);
                        await Task.Delay(60).ConfigureAwait(false);
                    }
                    held.Add(await Values().ConfigureAwait(false));
                }
                measured[code] = held;
                if (code.Length == 0) continue;
                await Key(code, false).ConfigureAwait(false);
                facts.Add(Lang.T("Touche {0} maintenue, une mesure par seconde : {1}", code, await Changes(held, before).ConfigureAwait(false)));
            }
            Runaway(measured);
            if (used.Count < 2) return;

            // All of them mixed, as in a real game: some defects need two at once.
            await Restart().ConfigureAwait(false);
            var mixed = new List<Dictionary<string, object>> { await Values().ConfigureAwait(false) };
            var look = await Look().ConfigureAwait(false);
            for (int i = 0; i < 16; i++)
            {
                // Each is held for three steps, so that three of them are down together.
                await Key(used[i % used.Count], true).ConfigureAwait(false);
                await Task.Delay(180).ConfigureAwait(false);
                if (i >= 2) await Key(used[(i - 2) % used.Count], false).ConfigureAwait(false);
            }
            foreach (var code in used) await Key(code, false).ConfigureAwait(false);
            mixed.Add(await Values().ConfigureAwait(false));
            var end = await Changes(mixed, look).ConfigureAwait(false);
            if (end != Lang.T("rien ne change")) facts.Add(Lang.T("Touches mélangées pendant trois secondes : {0}", end));  // left then right may well come to nothing
        }

        async Task Touch()
        {
            const string Canvas = "document.querySelector('canvas')";
            var touch = new[] { "pointerdown", "mousedown", "touchstart", "click" };
            bool canvas = (await Heard(Canvas).ConfigureAwait(false)).Overlaps(touch);
            if (!canvas) return;
            var turning = new Dictionary<string, string>();  // what the same gesture moves one way, then the other
            foreach (var side in new[] { 0.2, 0.8 })
            {
                await Restart().ConfigureAwait(false);
                var at = await Eval("(()=>{const e=" + Canvas + ";e.scrollIntoView({block:'center',behavior:'instant'});const r=e.getBoundingClientRect();return [r.left+r.width*" + side.ToString(CultureInfo.InvariantCulture) + ",r.top+r.height/2]})()").ConfigureAwait(false) as IList;
                var readings = new List<Dictionary<string, object>> { await Values().ConfigureAwait(false) };
                var before = await Look().ConfigureAwait(false);
                for (int i = 0; i < 4; i++)
                {
                    await Tap(Number(at[0]), Number(at[1])).ConfigureAwait(false);
                    await Task.Delay(120).ConfigureAwait(false);
                    readings.Add(await Values().ConfigureAwait(false));
                }
                foreach (var each in Series(readings))
                {
                    var steps = each.Value.Skip(1).Zip(each.Value, (now, then) => now - then).ToArray();
                    if (steps.Any(step => step == 0) || steps.Skip(1).Zip(steps, (now, then) => now * then).Any(turn => turn > 0)) continue;
                    // On both sides, it is a switch.
                    if (!turning.Remove(each.Key)) turning[each.Key] = side < .5 ? Lang.T("le même toucher à gauche, répété, fait aller {0} dans un sens puis dans l’autre ({1})", each.Key, Row(each.Value))
                                                                                 : Lang.T("le même toucher à droite, répété, fait aller {0} dans un sens puis dans l’autre ({1})", each.Key, Row(each.Value));
                }
                var changes = await Changes(readings, before).ConfigureAwait(false);
                facts.Add(side < .5 ? Lang.T("Quatre touchers à gauche du dessin : {0}", changes) : Lang.T("Quatre touchers à droite du dessin : {0}", changes));
            }
            odd.AddRange(turning.Values);
        }

        // ---- Telling it ----

        void Tell()
        {
            Faulty = errors.Count + odd.Count > 0;
            Clean = !Faulty && missing.Count == 0;
            var text = new StringBuilder();
            Action<string> line = l => text.Append("- ").Append(l).Append('\n');
            if (errors.Count == 0) line(Lang.T("Aucune erreur"));
            foreach (var each in errors.Take(MostErrors)) line(Lang.T("Erreur : {0}", each));
            if (missing.Count > 0) line(Lang.T("Fichiers introuvables dans le dossier : {0}", string.Join(", ", missing.Take(8))));
            if (refused.Count > 0) line(Lang.T("Fichiers hors du dossier, refusés : {0}", string.Join(", ", refused.Take(8))));
            if (online.Count > 0) line(Lang.T("Non chargé, car cet essai est sans Internet : {0}. Une erreur qui en vient n’est pas un défaut", string.Join(", ", online.Take(6))));
            foreach (var each in odd.Take(6)) line(Lang.T("Étrange : {0}", each));
            foreach (var each in facts.Take(MostFacts)) line(each);
            Report = text.ToString().TrimEnd();
        }
    }
}
