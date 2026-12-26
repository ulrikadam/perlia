// Connections to MCP servers (Model Context Protocol), which bring other tools to the model. Two generations of the
// protocol are spoken: since July 2026 each request stands alone, before that a connection began with a handshake.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Perlia
{
    // Why a server could not be added or used, in words for the user.
    sealed class McpProblem : Exception
    {
        public readonly int Status;  // of HTTP, 0 if there is none
        public McpProblem(string message, int status = 0) : base(message) { Status = status; }
    }

    // Where a server is: a program to start on this PC, or an address.
    sealed class McpTarget
    {
        public string Name = "", Command, Url;
        public bool On = true;
        public List<string> Arguments = new List<string>();
        public Dictionary<string, string> Secrets = new Dictionary<string, string>();  // variables for the program, headers for the address
        public McpAccount Account;  // of the user on the service, null if there is none
        public List<string> Off = new List<string>();  // tools that the user does not give to the model
        public List<string> Keep;  // the only tools to turn on when they are read for the first time, null afterwards

        internal static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 32 << 20, RecursionLimit = 200 };

        // The exact command or address.
        public string Line { get { return Url ?? string.Join(" ", new[] { Command }.Concat(Arguments).Select(Quote)); } }

        // Reads what the documentation of a server gives to copy: an address, a command, or a block of JSON.
        public static List<McpTarget> Read(string text)
        {
            text = Regex.Replace(text.Trim(), @"[\\`^]\r?\n", " ").Trim().TrimEnd(',', ';').Trim();
            if (text.Length == 0) throw new McpProblem(Lang.T("Collez d’abord une adresse, une commande ou un bloc JSON."));
            var targets = new List<McpTarget>();
            if (Regex.IsMatch(text, @"^""[^""]+""\s*:")) text = "{" + text + "}";
            if (text[0] == '{')
            {
                object block;
                try { block = Json.DeserializeObject(text); }
                catch (ArgumentException) { throw new McpProblem(Lang.T("Ce bloc JSON est incomplet ou contient une erreur. Copiez-le en entier, de la première à la dernière accolade.")); }
                foreach (var name in new[] { "mcp", "mcpServers", "servers", "context_servers" })
                    block = Launcher.Get(block, name) as IDictionary<string, object> ?? block;
                if (Address(block) != null || Launcher.Get(block, "command") is string) targets.Add(From(null, block));
                else foreach (var each in (IDictionary<string, object>)block) targets.Add(From(each.Key, each.Value));
                if (targets.Count == 0) throw new McpProblem(Lang.T("Ce bloc JSON ne contient aucun serveur."));
            }
            else if (Regex.IsMatch(text, @"^https?://\S+$", RegexOptions.IgnoreCase)) targets.Add(new McpTarget { Url = text });
            else
            {
                if (text.Contains("\n")) throw new McpProblem(Lang.T("Une commande tient sur une seule ligne. Copiez une adresse, une commande ou un bloc JSON à la fois."));
                var words = Split(text);
                targets.Add(new McpTarget { Command = words[0], Arguments = words.Skip(1).ToList() });
            }
            foreach (var target in targets) target.Check();
            return targets;
        }

        static string Address(object entry)
        {
            return new[] { "url", "serverUrl", "httpUrl" }.Select(key => Launcher.Get(entry, key) as string).FirstOrDefault(url => url != null);
        }

        static McpTarget From(string name, object entry)
        {
            var target = new McpTarget { Name = name ?? "", Url = Address(entry), Command = Launcher.Get(entry, "command") as string };
            if (target.Url != null) target.Command = null;
            else if (target.Command == null) throw new McpProblem(name != null ? Lang.T("Ce bloc JSON ne dit pas quel programme lancer ni quelle adresse ouvrir pour « {0} ».", name) : Lang.T("Ce bloc JSON ne dit pas quel programme lancer ni quelle adresse ouvrir."));
            else
            {
                target.Arguments = (Launcher.Get(entry, "args") as IList ?? new object[0]).Cast<object>().Select(a => Convert.ToString(a, CultureInfo.InvariantCulture)).ToList();
                if (target.Arguments.Count == 0 && target.Command.Contains(" ") && !File.Exists(target.Command))
                {
                    var words = Split(target.Command);
                    target.Command = words[0];
                    target.Arguments = words.Skip(1).ToList();
                }
            }
            var secrets = Launcher.Get(entry, target.Url != null ? "headers" : "env") as IDictionary<string, object>;
            if (secrets != null) foreach (var each in secrets) target.Secrets[each.Key] = Convert.ToString(each.Value, CultureInfo.InvariantCulture);
            return target;
        }

        // Refuses what cannot work, and finds a name.
        void Check()
        {
            foreach (var value in new[] { Url ?? Command }.Concat(Arguments).Concat(Secrets.Values))
            {
                var blank = Regex.Match(value, @"<[^<>\s][^<>]*>|\$\{[^{}]+\}|\byour[-_ ][\w-]+|(/|\b[a-z]:\\)path[/\\]to[/\\][\w./\\-]*", RegexOptions.IgnoreCase);
                if (blank.Success) throw new McpProblem(Lang.T("Remplacez « {0} » par votre propre valeur, puis ajoutez de nouveau.", blank.Value));
            }
            if (Url != null)
            {
                Uri uri;
                if (!Uri.TryCreate(Url, UriKind.Absolute, out uri) || uri.Scheme != "http" && uri.Scheme != "https") throw new McpProblem(Lang.T("Cette adresse n’est pas valable : {0}", Url));
                if (uri.Scheme == "http" && !Near(uri)) throw new McpProblem(Lang.T("Cette adresse n’est pas protégée. Elle doit commencer par https://, sauf pour un appareil de votre réseau."));
                foreach (var name in Secrets.Keys)
                    if (!Regex.IsMatch(name, @"^[\w-]+$") || Regex.IsMatch(Secrets[name], @"[\r\n]")) throw new McpProblem(Lang.T("L’en-tête « {0} » n’est pas valable.", name));
            }
            if (Name.Trim().Length == 0) Name = Guess();
            Name = Launcher.Cut(Regex.Replace(Name, @"[\s\p{C}«»]+", " ").Trim(), 40);
        }

        // Whether an address belongs to this PC or to the network around it.
        internal static bool Near(Uri uri)
        {
            IPAddress address;
            if (uri.IsLoopback) return true;
            if (!IPAddress.TryParse(uri.DnsSafeHost, out address)) return !uri.Host.Contains(".") || Regex.IsMatch(uri.Host, @"\.(local|lan|home|internal|home\.arpa)$", RegexOptions.IgnoreCase);
            var b = address.GetAddressBytes();
            return b.Length == 4 ? b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] >= 16 && b[1] < 32 : address.IsIPv6LinkLocal || (b[0] & 0xFE) == 0xFC;
        }

        string Guess()
        {
            string name;
            if (Url != null)
            {
                var uri = new Uri(Url);
                IPAddress address;
                name = uri.IsLoopback || IPAddress.TryParse(uri.DnsSafeHost, out address) ? uri.Authority : Regex.Replace(uri.Host, @"^(www|mcp|api)\.", "").Split('.')[0];
            }
            else
            {
                // The package, for a program that fetches one: npx -y @scope/server-files@1.2
                var program = Path.GetFileNameWithoutExtension(Command).ToLowerInvariant();
                bool runner = new[] { "npx", "uvx", "uv", "node", "python", "python3", "py", "docker", "cmd", "bunx", "pipx", "deno", "dotnet" }.Contains(program);
                var package = Arguments.FirstOrDefault(a => !Regex.IsMatch(a, @"^([-/]|(run|tool|exec|npx|uvx)$)"));
                // The file to run often has a name that says nothing: files/dist/index.js
                package = package == null ? "" : Regex.Replace(Regex.Replace(package, @"(?<=.)@[^/\\]*$", ""), @"([/\\](dist|build|src|lib|bin))?[/\\](index|main|server|cli|app)\.\w{1,4}$|\.(js|mjs|cjs|ts|py|exe|dll)$", "");
                name = runner && package.Length > 0 ? Regex.Replace(package, @"^.*[/\\]", "") : Path.GetFileNameWithoutExtension(Command);
                var core = Regex.Replace(name, @"^(mcp[-_])?(server[-_])?|([-_]mcp)?([-_]server)?$", "", RegexOptions.IgnoreCase);
                if (core.Length > 0) name = core;
            }
            return name.Length == 0 ? Lang.T("Serveur") : char.ToUpper(name[0]) + name.Substring(1);
        }

        static List<string> Split(string line)
        {
            var words = new List<string>();
            var word = new StringBuilder();
            char quote = '\0';
            bool any = false;
            foreach (char c in line + " ")
            {
                if (quote != '\0' ? c == quote : c == '"' || c == '\'')
                {
                    quote = quote != '\0' ? '\0' : c;
                    any = true;
                }
                else if (quote == '\0' && char.IsWhiteSpace(c))
                {
                    if (any || word.Length > 0) words.Add(word.ToString());
                    word.Clear();
                    any = false;
                }
                else word.Append(c);
            }
            if (quote != '\0' || words.Count == 0) throw new McpProblem(Lang.T("Il manque un guillemet dans cette commande."));
            return words;
        }

        // An argument as a Windows program expects it.
        internal static string Quote(string word)
        {
            if (Regex.IsMatch(word, @"^[\w:\\/.,@=+-]+$")) return word;
            return "\"" + Regex.Replace(Regex.Replace(word, @"(\\*)""", "$1$1\\\""), @"(\\+)$", "$1$1") + "\"";
        }

        // The file is encrypted for this Windows account, since it can hold keys.
        public static List<McpTarget> Load(string path)
        {
            if (!File.Exists(path)) return new List<McpTarget>();
            var saved = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser));
            return Json.Deserialize<List<McpTarget>>(saved);
        }

        public static void Save(string path, IEnumerable<McpTarget> targets)
        {
            var bytes = Encoding.UTF8.GetBytes(Json.Serialize(targets.Select(t => new { t.Name, t.Command, t.Url, t.On, t.Arguments, t.Secrets, t.Account, t.Off, t.Keep })));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path + ".tmp", ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
            if (File.Exists(path)) File.Replace(path + ".tmp", path, null);
            else File.Move(path + ".tmp", path);
        }
    }

    // A tool of a server.
    sealed class McpTool
    {
        public string Name, Title, Description;
        public Dictionary<string, object> Schema;
        public bool Destroys, Reads, Stays;  // according to the server: may delete or replace, only reads, does not go beyond its own data
        public readonly Dictionary<string, List<string>> Headers = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);  // arguments that must also be sent as headers

        // Null for a definition that cannot be used.
        public static McpTool From(object given)
        {
            var name = Launcher.Get(given, "name") as string;
            var schema = Launcher.Get(given, "inputSchema") as IDictionary<string, object>;
            if (string.IsNullOrEmpty(name) || schema == null) return null;
            var notes = Launcher.Get(given, "annotations");
            var tool = new McpTool
            {
                Name = name, Schema = new Dictionary<string, object>(schema),
                Title = Clean(Launcher.Get(given, "title") as string ?? Launcher.Get(notes, "title") as string ?? name, 80),
                Description = Clean(Launcher.Get(given, "description") as string ?? "", 2000),
                Destroys = Equals(Launcher.Get(notes, "destructiveHint"), true) && !Equals(Launcher.Get(notes, "readOnlyHint"), true),
                Reads = Equals(Launcher.Get(notes, "readOnlyHint"), true) && !Equals(Launcher.Get(notes, "destructiveHint"), true),
                Stays = Equals(Launcher.Get(notes, "openWorldHint"), false)
            };
            tool.Schema.Remove("$schema");
            if (!tool.Schema.ContainsKey("properties")) tool.Schema["properties"] = new Dictionary<string, object>();
            int marks = Regex.Matches(McpTarget.Json.Serialize(schema), "\"x-mcp-header\":").Count;
            return tool.Mirror(schema, new List<string>()) && tool.Headers.Count == marks ? tool : null;
        }

        static string Clean(string text, int length) { return Launcher.Cut(Regex.Replace(text, @"[\p{Cc}\p{Cf}-[\n\t\u200D]]", "").Trim(), length); }

        // Finds the arguments marked "x-mcp-header". Returns false if a mark breaks the rules of the protocol.
        bool Mirror(object schema, List<string> path)
        {
            var properties = Launcher.Get(schema, "properties") as IDictionary<string, object>;
            if (properties == null) return true;
            foreach (var each in properties)
            {
                var here = path.Concat(new[] { each.Key }).ToList();
                var mark = Launcher.Get(each.Value, "x-mcp-header");
                if (mark != null)
                {
                    var header = mark as string ?? "";
                    if (!Regex.IsMatch(header, @"^[!#$%&'*+.^_`|~0-9A-Za-z-]+\z") || Headers.ContainsKey(header) ||
                        !new[] { "string", "integer", "boolean" }.Contains(Launcher.Get(each.Value, "type") as string)) return false;
                    Headers[header] = here;
                }
                if (!Mirror(each.Value, here)) return false;
            }
            return true;
        }

        public Dictionary<string, string> HeadersFor(object arguments)
        {
            var headers = new Dictionary<string, string> { { "Mcp-Name", Encode(Name) } };
            foreach (var each in Headers)
            {
                var value = each.Value.Aggregate(arguments, (at, key) => Launcher.Get(at, key));
                if (value != null) headers["Mcp-Param-" + each.Key] = Encode(value is bool ? (bool)value ? "true" : "false" : Convert.ToString(value, CultureInfo.InvariantCulture));
            }
            return headers;
        }

        static string Encode(string value)
        {
            bool plain = Regex.IsMatch(value, @"^([\x21-\x7E]([\x20-\x7E\t]*[\x21-\x7E])?)?\z") && !(value.StartsWith("=?base64?") && value.EndsWith("?="));
            return plain ? value : "=?base64?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(value)) + "?=";
        }
    }

    // A server running on this PC. Messages are lines of JSON on its standard streams.
    sealed class McpProgram
    {
        // What a program needs to work on Windows. The rest of the variables may hold secrets of other programs.
        static readonly string[] Passed =
        {
            "APPDATA", "COMPUTERNAME", "COMSPEC", "HOMEDRIVE", "HOMEPATH", "LOCALAPPDATA", "NUMBER_OF_PROCESSORS", "OS", "PATH", "PATHEXT", "PROCESSOR_ARCHITECTURE",
            "PROGRAMDATA", "PROGRAMFILES", "PROGRAMFILES(X86)", "PROGRAMW6432", "PUBLIC", "SYSTEMDRIVE", "SYSTEMROOT", "TEMP", "TMP", "USERNAME", "USERPROFILE", "WINDIR"
        };

        readonly Process process;
        readonly Job job = new Job();
        readonly Dictionary<int, TaskCompletionSource<object>> waiting = new Dictionary<int, TaskCompletionSource<object>>();
        readonly List<string> said = new List<string>();  // on the error stream
        readonly object writing = new object();
        bool ended;

        public McpProgram(McpTarget target)
        {
            var path = Locate(target.Command);
            if (path == null) throw new McpProblem(Lang.T("le programme « {0} » est introuvable{1}", target.Command, Missing(target.Command)));
            var arguments = string.Join(" ", target.Arguments.Select(McpTarget.Quote));
            if (Regex.IsMatch(path, @"\.(cmd|bat)$", RegexOptions.IgnoreCase))
            {
                arguments = "/d /s /c \"\"" + path + "\" " + arguments + "\"";
                path = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            }
            var info = new ProcessStartInfo(path, arguments)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            };
            foreach (var name in info.EnvironmentVariables.Keys.Cast<string>().ToList())
                if (!Passed.Contains(name, StringComparer.OrdinalIgnoreCase)) info.EnvironmentVariables.Remove(name);
            foreach (var each in target.Secrets) info.EnvironmentVariables[each.Key] = each.Value;
            process = new Process { StartInfo = info };
            process.ErrorDataReceived += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(e.Data)) return;
                lock (said)
                {
                    said.Add(e.Data.Trim());
                    if (said.Count > 50) said.RemoveAt(0);
                }
            };
            try { process.Start(); }
            catch (System.ComponentModel.Win32Exception e) { throw new McpProblem(Lang.T("le programme n’a pas pu être lancé ({0})", e.Message)); }
            job.Add(process);
            process.BeginErrorReadLine();
            new Thread(Listen) { IsBackground = true }.Start();
        }

        public bool Running { get { lock (waiting) return !ended; } }

        static string Locate(string command)
        {
            command = Environment.ExpandEnvironmentVariables(command);
            var endings = new[] { "" }.Concat((Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT").Split(';').Where(e => Regex.IsMatch(e, "^[.](com|exe|cmd|bat)$", RegexOptions.IgnoreCase))).ToList();
            if (!Regex.IsMatch(command, @"\.(com|exe|cmd|bat)$", RegexOptions.IgnoreCase)) endings.RemoveAt(0);
            var folders = Path.IsPathRooted(command) ? new[] { "" } : (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Select(f => f.Trim().Trim('"')).Where(f => f.Length > 0 && Path.IsPathRooted(f)).ToArray();
            return folders.SelectMany(f => endings.Select(e => Path.Combine(f, command + e))).FirstOrDefault(File.Exists);
        }

        static string Missing(string command)
        {
            var name = Path.GetFileNameWithoutExtension(command).ToLowerInvariant();
            return name == "npx" || name == "node" || name == "npm" ? Lang.T(". Il fait partie de Node.js, à installer depuis nodejs.org")
                 : name == "uvx" || name == "uv" ? Lang.T(". Il fait partie de uv, à installer depuis docs.astral.sh/uv")
                 : name == "docker" ? Lang.T(". Il fait partie de Docker Desktop")
                 : name.StartsWith("python") || name == "py" ? Lang.T(". Il fait partie de Python, à installer depuis python.org") : "";
        }

        void Listen()
        {
            try
            {
                string line;
                while ((line = process.StandardOutput.ReadLine()) != null) Receive(line);
            }
            catch (IOException) { }
            process.WaitForExit(1000);
            Thread.Sleep(100);  // the last words on the error stream
            lock (waiting)
            {
                ended = true;
                foreach (var each in waiting.Values) each.TrySetException(Ended());
            }
        }

        McpProblem Ended()
        {
            lock (said)
            {
                var reason = said.FirstOrDefault(l => Regex.IsMatch(l, "error|erreur|cannot|not found", RegexOptions.IgnoreCase) && !Regex.IsMatch(l, "^npm error code", RegexOptions.IgnoreCase)) ?? said.LastOrDefault();
                return new McpProblem(Lang.T("le programme s’est arrêté{0}", reason != null ? Lang.T(" (« {0} »)", Launcher.Cut(reason, 200)) : ""));
            }
        }

        void Receive(string line)
        {
            var message = McpServer.Parse(line);
            var method = Launcher.Get(message, "method") as string;
            var id = Launcher.Get(message, "id");
            if (method != null)
            {
                // Servers of the older generation can ask something too. Nothing was offered to them, but they may check that this side is alive.
                if (id == null) return;
                var answer = new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", id } };
                if (method == "ping") answer["result"] = new Dictionary<string, object>();
                else answer["error"] = new Dictionary<string, object> { { "code", -32601 }, { "message", "Method not found" } };
                Write(answer);
                return;
            }
            int number;
            TaskCompletionSource<object> reply = null;
            if (int.TryParse(Convert.ToString(id, CultureInfo.InvariantCulture), out number))
                lock (waiting) waiting.TryGetValue(number, out reply);
            if (reply != null) reply.TrySetResult(message);
        }

        public Task Write(object message)
        {
            var bytes = new UTF8Encoding(false).GetBytes(McpTarget.Json.Serialize(message) + "\n");
            return Task.Run(() =>
            {
                lock (writing)
                {
                    process.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                    process.StandardInput.BaseStream.Flush();
                }
            });
        }

        public async Task<object> Ask(int id, object message, bool stoppable, CancellationToken cancel)
        {
            var reply = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (waiting)
            {
                if (ended) throw Ended();
                waiting[id] = reply;
            }
            try
            {
                // A program that has stopped is noticed by Listen(), which knows why.
                var sent = Write(message).ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                using (cancel.Register(() => reply.TrySetCanceled())) return await reply.Task;
            }
            finally
            {
                lock (waiting) waiting.Remove(id);
                if (stoppable && cancel.IsCancellationRequested)
                {
                    var told = Write(new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "method", "notifications/cancelled" }, { "params", new Dictionary<string, object> { { "requestId", id } } } })
                        .ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                }
            }
        }

        // Closing its input asks the program to finish. It has two seconds.
        public Task Close()
        {
            return Task.Run(() =>
            {
                try { process.StandardInput.BaseStream.Close(); }
                catch (IOException) { }
                process.WaitForExit(2000);
                job.Dispose();
            });
        }
    }

    // A connection to a server. It opens when it is needed, and again if it was lost. Used from one thread at a time.
    sealed class McpServer
    {
        const string Newest = "2026-07-28";
        static readonly string[] Older = { "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05" };
        static readonly HttpClient http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = Timeout.InfiniteTimeSpan };

        sealed class Answer { public object Reply; public int Status; }

        public readonly McpTarget Target;
        public List<McpTool> Tools = new List<McpTool>();
        public List<McpTool> Given { get { return Tools.Where(t => !Target.Off.Contains(t.Name)).ToList(); } }  // those that the model gets
        public string Guide = "";    // how to use the server, in its own words
        public string Problem;       // why it could not be opened the last time
        public string Challenge;     // what the service said when it asked for an account, null if it did not
        public Action Changed;       // the key of the account is a new one, or the tools are chosen: to be saved
        readonly bool list;
        Task opening;
        McpProgram program;
        string version, session;
        int last;

        public McpServer(McpTarget target, bool list = true)
        {
            Target = target;
            this.list = list;
        }

        public bool Ready { get { return opening != null && opening.Status == TaskStatus.RanToCompletion && (program == null || program.Running); } }
        public bool Opening { get { return opening != null && !opening.IsCompleted; } }

        public Task Open(int seconds, CancellationToken cancel) { return Ready || Opening ? opening : opening = Connect(seconds, cancel); }

        async Task Connect(int seconds, CancellationToken cancel)
        {
            Problem = Challenge = null;
            try
            {
                // Some programs of the older generation stop at the first question that they do not know.
                for (bool older = false, done = false; !done; older = true)
                {
                    session = null;
                    if (Target.Url == null)
                    {
                        if (program != null) { var closed = program.Close(); }
                        program = null;
                        program = await Task.Run(() => new McpProgram(Target));
                    }
                    try
                    {
                        await Greet(older, seconds, cancel);
                        done = true;
                    }
                    catch (McpProblem) { if (older || program == null || program.Running) throw; }
                }
                if (list) Tools = await List(seconds, cancel);
                if (list && Target.Keep != null)
                {
                    Target.Off = Tools.Select(t => t.Name).Except(Target.Keep).ToList();
                    if (Target.Off.Count == Tools.Count) Target.Off.Clear();  // they have other names now: the user chooses
                    Target.Keep = null;
                    if (Changed != null) Changed();
                }
            }
            catch (Exception e)
            {
                if (e is McpProblem) Problem = e.Message;
                if (program != null) { var closed = program.Close(); }
                throw;
            }
        }

        // Finds out which generation the server belongs to, and introduces this side if it is the older one.
        async Task Greet(bool older, int seconds, CancellationToken cancel)
        {
            Task<Answer> probe = null, hello = null;
            if (!older)
            {
                version = Newest;
                probe = Ask("server/discover", null, seconds, cancel);
                if (program != null && await Task.WhenAny(probe, Task.Delay(5000, cancel)) != probe)
                {
                    // Either the program is slow to start, or it ignores the question because it is of the older generation. Ask in both ways.
                    cancel.ThrowIfCancellationRequested();
                    hello = Hello(seconds, cancel);
                    bool welcome = await Task.WhenAny(probe, hello) == hello && Launcher.Get((await hello).Reply, "result") != null;
                    if (welcome || Versions(await probe) == null) probe = null;
                    else hello = null;
                }
            }
            var spoken = probe == null ? null : Versions(await probe);
            if (spoken != null && spoken.Contains(Newest))
            {
                version = Newest;
                Guide = Launcher.Get(Launcher.Get((await probe).Reply, "result"), "instructions") as string ?? "";
                return;
            }
            if (spoken != null && !spoken.Intersect(Older).Any()) throw new McpProblem(Lang.T("ce serveur parle une version du protocole MCP que Perlia ne connaît pas encore"));
            if (probe != null) Allowed(await probe);
            var result = Result(await (hello ?? Hello(seconds, cancel)));
            version = Launcher.Get(result, "protocolVersion") as string;
            if (!Older.Contains(version)) throw new McpProblem(Lang.T("ce serveur parle une version du protocole MCP que Perlia ne connaît pas"));
            Guide = Launcher.Get(result, "instructions") as string ?? "";
            await Tell("notifications/initialized", seconds, cancel);
        }

        Task<Answer> Hello(int seconds, CancellationToken cancel)
        {
            version = null;
            return Ask("initialize", new Dictionary<string, object> { { "protocolVersion", Older[0] }, { "capabilities", new Dictionary<string, object>() }, { "clientInfo", Client() } }, seconds, cancel);
        }

        // Nothing about the user nor this program.
        static Dictionary<string, object> Client() { return new Dictionary<string, object> { { "name", "desktop-chat" }, { "version", "1.0" } }; }

        // The versions that a server of the new generation says it speaks. Null for an older one.
        static List<string> Versions(Answer answer)
        {
            object error = Launcher.Get(answer.Reply, "error"), given = Launcher.Get(Launcher.Get(answer.Reply, "result"), "supportedVersions");
            if (Equals(Launcher.Get(error, "code"), -32022)) given = Launcher.Get(Launcher.Get(error, "data"), "supported");
            return given is IList ? ((IList)given).OfType<string>().ToList() : null;
        }

        async Task<List<McpTool>> List(int seconds, CancellationToken cancel)
        {
            var tools = new List<McpTool>();
            string next = null;
            for (int page = 0; page < 20; page++)
            {
                var answer = await Ask("tools/list", next == null ? null : new Dictionary<string, object> { { "cursor", next } }, seconds, cancel);
                if (Equals(Launcher.Get(Launcher.Get(answer.Reply, "error"), "code"), -32601)) break;  // no tools at all
                var result = Result(answer);
                tools.AddRange((Launcher.Get(result, "tools") as IList ?? new object[0]).Cast<object>().Select(McpTool.From).Where(t => t != null && tools.All(o => o.Name != t.Name)));
                next = Launcher.Get(result, "nextCursor") as string;
                if (string.IsNullOrEmpty(next)) break;
            }
            return tools;
        }

        // Runs a tool and returns its result as the server gives it.
        public async Task<object> Call(string name, object arguments, int seconds, CancellationToken cancel)
        {
            for (bool again = false; ; again = true)
            {
                await Open(60, cancel);
                var tool = Tools.FirstOrDefault(t => t.Name == name) ?? new McpTool { Name = name };
                bool kept = session != null;
                var answer = await Ask("tools/call", new Dictionary<string, object> { { "name", name }, { "arguments", arguments } }, seconds, cancel, tool.HeadersFor(arguments));
                // The server has forgotten the session, or changed the headers that it wants: start again, once.
                if (!again && (answer.Status == 404 && kept || Equals(Launcher.Get(Launcher.Get(answer.Reply, "error"), "code"), -32020)))
                {
                    opening = null;
                    continue;
                }
                if (answer.Status == 401) opening = null;
                // Google puts a result in its refusal
                if (answer.Status == 401 || answer.Status == 403 && Challenge != null) Allowed(answer);
                var result = Result(answer);
                if (Launcher.Get(result, "resultType") as string == "input_required") throw new McpProblem(Lang.T("cet outil pose une question en cours de route, ce que Perlia ne sait pas encore transmettre"));
                return result;
            }
        }

        // What the model can read in a result.
        public static string Text(object result)
        {
            var parts = new List<string>();
            foreach (var item in Launcher.Get(result, "content") as IList ?? new object[0])
            {
                var type = Launcher.Get(item, "type") as string;
                var resource = Launcher.Get(item, "resource");
                if (type == "text") parts.Add(Launcher.Get(item, "text") as string ?? "");
                else if (type == "resource") parts.Add(Launcher.Get(resource, "uri") + "\n" + (Launcher.Get(resource, "text") as string ?? Lang.T("(fichier qui n’est pas du texte)")));
                else if (type == "resource_link") parts.Add(Lang.T("Lien : {0} {1}", Launcher.Get(item, "name"), Launcher.Get(item, "uri")));
                else parts.Add(type == "image" ? Lang.T("(image, que tu ne peux pas voir)") : Lang.T("(contenu illisible)"));
            }
            var structured = Launcher.Get(result, "structuredContent");
            if (parts.All(p => p.Trim().Length == 0) && structured != null) parts.Add(McpTarget.Json.Serialize(structured));
            return string.Join("\n\n", parts).Trim();
        }

        public Task Close()
        {
            opening = null;
            return program != null ? program.Close() : Task.FromResult(0);
        }

        // Whether the user gave a key with the address.
        bool Keyed { get { return Target.Secrets.Keys.Any(k => k.Equals("Authorization", StringComparison.OrdinalIgnoreCase)); } }

        void Allowed(Answer answer)
        {
            if (answer.Status != 401 && answer.Status != 403) return;
            throw new McpProblem(Keyed ? Lang.T("ce service refuse la clé donnée") : answer.Status == 401 ? Lang.T("ce service demande de s’identifier")
                               : Challenge != null ? Lang.T("ce service demande une autorisation de plus") : Lang.T("ce service refuse l’accès"), answer.Status);
        }

        object Result(Answer answer)
        {
            var result = Launcher.Get(answer.Reply, "result");
            if (result != null) return result;
            Allowed(answer);
            if (answer.Status == 429) throw new McpProblem(Lang.T("trop de demandes, réessayez plus tard"), 429);
            var error = Launcher.Get(Launcher.Get(answer.Reply, "error"), "message") as string;
            throw new McpProblem(error != null ? Lang.T("le serveur répond « {0} »", Launcher.Cut(error, 300))
                               : answer.Status == 404 || answer.Status == 405 ? Lang.T("aucun serveur MCP à cette adresse")
                               : answer.Status >= 400 ? Lang.T("erreur {0} du serveur", answer.Status) : Lang.T("réponse illisible"), answer.Status);
        }

        internal static object Parse(string text)
        {
            try { return McpTarget.Json.DeserializeObject(text); }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        async Task<Answer> Ask(string method, Dictionary<string, object> parameters, int seconds, CancellationToken cancel, Dictionary<string, string> headers = null)
        {
            int id = ++last;
            parameters = parameters ?? new Dictionary<string, object>();
            if (version == Newest)
                parameters["_meta"] = new Dictionary<string, object>
                {
                    { "io.modelcontextprotocol/protocolVersion", Newest }, { "io.modelcontextprotocol/clientInfo", Client() },
                    { "io.modelcontextprotocol/clientCapabilities", new Dictionary<string, object>() }
                };
            var body = new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", id }, { "method", method } };
            if (parameters.Count > 0) body["params"] = parameters;
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                limit.CancelAfter(seconds * 1000);
                try
                {
                    if (program == null) return await Post(id, method, body, headers, limit.Token);
                    return new Answer { Status = 200, Reply = await program.Ask(id, body, method == "tools/call", limit.Token) };
                }
                catch (OperationCanceledException)
                {
                    cancel.ThrowIfCancellationRequested();
                    throw new McpProblem(Lang.T("pas de réponse après {0} secondes", seconds));
                }
            }
        }

        async Task Tell(string method, int seconds, CancellationToken cancel)
        {
            var body = new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "method", method } };
            if (program != null) { var sent = program.Write(body).ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted); return; }
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                limit.CancelAfter(seconds * 1000);
                try { await Post(0, method, body, null, limit.Token); }
                catch (OperationCanceledException) { cancel.ThrowIfCancellationRequested(); }
            }
        }

        // Sends a message with the key of the account, renewed if it is too old or refused.
        async Task<Answer> Post(int id, string method, object body, Dictionary<string, string> headers, CancellationToken cancel)
        {
            var account = Target.Account;
            bool renewed = false;
            if (account != null && account.Refresh != null && account.Old)
            {
                await Renew(account);
                renewed = true;
            }
            var answer = await Send(id, method, body, headers, cancel);
            if (answer == null || answer.Status != 401 || renewed || account == null || account.Refresh == null) return answer;
            Challenge = null;  // the user has nothing to do, unless the new key is refused too
            await Renew(account);
            return await Send(id, method, body, headers, cancel);
        }

        // The new key is saved at once: the old one may not work a second time.
        async Task Renew(McpAccount account)
        {
            await account.Renew();
            if (Changed != null) Changed();
        }

        // "id" is 0 for a message that expects no answer.
        async Task<Answer> Send(int id, string method, object body, Dictionary<string, string> headers, CancellationToken cancel)
        {
            var message = new HttpRequestMessage(HttpMethod.Post, Target.Url) { Content = new StringContent(McpTarget.Json.Serialize(body), Encoding.UTF8, "application/json") };
            message.Headers.Add("Accept", "application/json, text/event-stream");
            message.Headers.Add("User-Agent", "desktop-chat/1.0");
            if (version != null) message.Headers.Add("MCP-Protocol-Version", version);
            if (version == Newest)
            {
                message.Headers.Add("Mcp-Method", method);
                if (headers != null) foreach (var each in headers) message.Headers.TryAddWithoutValidation(each.Key, each.Value);
            }
            if (session != null) message.Headers.TryAddWithoutValidation("Mcp-Session-Id", session);
            foreach (var each in Target.Secrets) message.Headers.TryAddWithoutValidation(each.Key, each.Value);
            if (!Keyed && Target.Account != null && Target.Account.Access != null) message.Headers.TryAddWithoutValidation("Authorization", "Bearer " + Target.Account.Access);
            try
            {
                using (var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancel))
                {
                    int status = (int)response.StatusCode;
                    // Not followed: the keys would go to an address that the user has not seen.
                    if (status >= 300 && status < 400) throw new McpProblem(Lang.T("l’adresse a changé{0}", response.Headers.Location != null ? Lang.T(" : {0}", new Uri(new Uri(Target.Url), response.Headers.Location)) : ""), status);
                    IEnumerable<string> given;
                    if (version != Newest && response.IsSuccessStatusCode && response.Headers.TryGetValues("Mcp-Session-Id", out given)) session = given.First();
                    if (id == 0) return null;
                    var challenge = status == 401 || status == 403 ? response.Headers.TryGetValues("WWW-Authenticate", out given) ? string.Join(", ", given) : "" : null;
                    if (!Keyed && (status == 401 || status == 403 && McpDoor.Said(challenge, "error") == "insufficient_scope")) Challenge = challenge;
                    var type = response.Content.Headers.ContentType;
                    using (var stream = await response.Content.ReadAsStreamAsync())
                    using (cancel.Register(response.Dispose))  // reads do not observe the token
                        return new Answer { Status = status, Reply = await Receive(stream, type != null && type.MediaType == "text/event-stream", id) };
                }
            }
            catch (HttpRequestException) { throw new McpProblem(Lang.T("adresse injoignable, vérifiez-la et la connexion au réseau")); }
            catch (Exception e)
            {
                if (!(e is IOException || e is ObjectDisposedException || e is WebException || e is NullReferenceException)) throw;
                cancel.ThrowIfCancellationRequested();
                throw new McpProblem(Lang.T("la connexion a été coupée"));
            }
        }

        // Reads the answer to a request, alone or in a stream of events that may stay open after it.
        static async Task<object> Receive(Stream stream, bool events, int id)
        {
            const int Most = 16 << 20;
            var reader = new StreamReader(stream, Encoding.UTF8);
            var buffer = new char[16384];
            var text = new StringBuilder();
            for (int total = 0, read; (read = await reader.ReadAsync(buffer, 0, buffer.Length)) > 0;)
            {
                if ((total += read) > Most) throw new McpProblem(Lang.T("la réponse est trop longue"));
                var piece = new string(buffer, 0, read).Replace("\r", "");
                text.Append(piece);
                if (!events || piece.IndexOf('\n') < 0) continue;
                var items = Regex.Split(text.ToString(), "\n\n");
                foreach (var item in items.Take(items.Length - 1))
                {
                    var found = Event(item, id);
                    if (found != null) return found;
                }
                text.Clear().Append(items.Last());
            }
            return events ? Event(text.ToString(), id) : Parse(text.ToString());
        }

        // The answer in an event, null if it holds something else.
        static object Event(string item, int id)
        {
            var data = Parse(string.Join("\n", item.Split('\n').Where(l => l.StartsWith("data:")).Select(l => l.Substring(5))));
            return Launcher.Get(data, "method") == null && Convert.ToString(Launcher.Get(data, "id"), CultureInfo.InvariantCulture) == id.ToString(CultureInfo.InvariantCulture) ? data : null;
        }
    }
}
