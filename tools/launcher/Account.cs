// Signs in to the online services that ask for an account. It happens in the browser, on the page of the service: the
// password never comes here. What comes back is a key for that service alone, kept encrypted with the connection.
// This is the authorization part of the Model Context Protocol, OAuth 2.1 for a program that cannot keep a secret.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Perlia
{
    // Where a service signs its users in, as it says itself.
    sealed class McpDoor
    {
        const int Seconds = 20;
        static readonly HttpClient http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(Seconds), MaxResponseContentBufferSize = 1 << 20 };

        public string Issuer, Authorize, Token, Register, Revoke, Resource, Scope;
        public bool Signs;  // it puts its name on its answers
        List<string> methods;

        // "challenge" is what the service answered to a request without a key, "known" the account of the last time.
        public static async Task<McpDoor> Find(string server, string challenge, McpAccount known, CancellationToken cancel)
        {
            var home = new Uri(server);
            bool near = McpTarget.Near(home);
            string root = home.GetLeftPart(UriPartial.Authority);
            var card = await First(new[] { Said(challenge, "resource_metadata") }.Concat(Cards(home)), near, cancel);
            var door = new McpDoor { Resource = Launcher.Get(card, "resource") as string };
            // Another address would mean a key for another service. Without a card, the service follows the first version of these rules, which had no such name.
            if (card != null && !Covers(door.Resource, home)) throw new McpProblem(Lang.T("ce service se présente sous une autre adresse que la sienne"));
            var issuers = Texts(card, "authorization_servers") ?? new List<string>();
            if (issuers.Count == 0) issuers.Add(root);
            object rules = null;
            foreach (var issuer in issuers.Take(3))
            {
                var at = Safe(issuer, near);
                string site = at.GetLeftPart(UriPartial.Authority), tail = at.AbsolutePath.TrimEnd('/');
                rules = await First(new[] { site + "/.well-known/oauth-authorization-server" + tail, site + "/.well-known/openid-configuration" + tail, tail.Length > 0 ? site + tail + "/.well-known/openid-configuration" : null }, near, cancel);
                door.Issuer = Launcher.Get(rules, "issuer") as string;
                // Anyone can publish rules in the name of another. Google adds a final slash on one side only.
                if (door.Issuer != null && door.Issuer.TrimEnd('/') == issuer.TrimEnd('/')) break;
                rules = null;
            }
            if (rules == null) throw new McpProblem(Lang.T("ce service demande un compte, mais n’explique pas comment s’identifier"));
            door.Authorize = Safe(Launcher.Get(rules, "authorization_endpoint") as string, near).GetLeftPart(UriPartial.Query);
            door.Token = Safe(Launcher.Get(rules, "token_endpoint") as string, near).AbsoluteUri;
            if (Launcher.Get(rules, "registration_endpoint") is string) door.Register = Safe((string)Launcher.Get(rules, "registration_endpoint"), near).AbsoluteUri;
            if (Launcher.Get(rules, "revocation_endpoint") is string) door.Revoke = Safe((string)Launcher.Get(rules, "revocation_endpoint"), near).AbsoluteUri;
            door.Signs = Equals(Launcher.Get(rules, "authorization_response_iss_parameter_supported"), true);
            door.methods = Texts(rules, "token_endpoint_auth_methods_supported");
            // Without this proof, another program of the PC could use the answer in its place.
            if (!(Texts(rules, "code_challenge_methods_supported") ?? new List<string>()).Contains("S256")) throw new McpProblem(Lang.T("ce service n’offre pas une identification assez sûre"));
            var wanted = Said(challenge, "scope") != null ? Words(Said(challenge, "scope")) : Texts(card, "scopes_supported") ?? new List<string>();
            // The user may have asked for less than what the service offers. Only a missing permission that it names is added.
            if (known != null && known.Limit != null) wanted = Said(challenge, "error") == "insufficient_scope" ? Words(Said(challenge, "scope") ?? "") : Words(known.Limit);
            if (known != null && Said(challenge, "error") == "insufficient_scope") wanted = Words(known.Scope ?? known.Limit ?? "").Union(wanted).ToList();
            // What lets the key be renewed without asking again
            if (wanted.Count > 0 && (Texts(rules, "scopes_supported") ?? new List<string>()).Contains("offline_access")) wanted.Add("offline_access");
            door.Scope = string.Join(" ", wanted.Distinct());
            return door;
        }

        static string[] Cards(Uri home)
        {
            string root = home.GetLeftPart(UriPartial.Authority) + "/.well-known/oauth-protected-resource", path = home.AbsolutePath.TrimEnd('/');
            return new[] { path.Length > 0 ? root + path : null, root };
        }

        // Whether a service that opened without a key has accounts too. Google shows its tools to everyone, and asks for the account at the first use.
        public static async Task<bool> Offers(string server, CancellationToken cancel)
        {
            try { return Texts(await First(Cards(new Uri(server)), McpTarget.Near(new Uri(server)), cancel), "authorization_servers") != null; }
            catch (McpProblem) { return false; }
        }

        // How a program proves who it is. "none" is the best for this one, whose secrets anyone could read.
        public string Method(bool secret)
        {
            if (!secret && (methods == null || methods.Contains("none"))) return "none";
            return methods == null || methods.Contains("client_secret_post") ? "client_secret_post" : methods.Contains("client_secret_basic") ? "client_secret_basic" : "none";
        }

        // A value of the header "WWW-Authenticate": Bearer realm="x", scope="a b"
        public static string Said(string challenge, string name)
        {
            // All of them are read in order, since a text in quotes can hold what looks like another value.
            var found = Regex.Matches(challenge ?? "", @"([\w-]+)\s*=\s*(?:""((?:[^""\\]|\\.)*)""|([^\s,""]+))").Cast<Match>().FirstOrDefault(m => m.Groups[1].Value.Equals(name, StringComparison.OrdinalIgnoreCase));
            return found == null ? null : found.Groups[3].Success ? found.Groups[3].Value : Regex.Replace(found.Groups[2].Value, @"\\(.)", "$1");
        }

        static List<string> Words(string text) { return text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList(); }

        static List<string> Texts(object card, string name)
        {
            var list = Launcher.Get(card, name) as IList;
            return list == null ? null : list.OfType<string>().ToList();
        }

        // A service names the addresses to use. It must not lead to a device of the user's network, nor to a page without encryption.
        static Uri Safe(string address, bool near)
        {
            Uri uri;
            if (!Uri.TryCreate(address, UriKind.Absolute, out uri) || uri.UserInfo.Length > 0 || !(uri.Scheme == "https" && (near || !McpTarget.Near(uri)) || uri.Scheme == "http" && near && McpTarget.Near(uri)))
                throw new McpProblem(Lang.T("ce service envoie vers une adresse qui n’est pas sûre"));
            return uri;
        }

        static bool Covers(string resource, Uri home)
        {
            Uri uri;
            return Uri.TryCreate(resource, UriKind.Absolute, out uri) && uri.GetLeftPart(UriPartial.Authority) == home.GetLeftPart(UriPartial.Authority) &&
                   (home.AbsolutePath.TrimEnd('/') + "/").StartsWith(uri.AbsolutePath.TrimEnd('/') + "/", StringComparison.Ordinal);
        }

        // The first of these addresses that holds a JSON object.
        static async Task<object> First(IEnumerable<string> places, bool near, CancellationToken cancel)
        {
            foreach (var place in places.Where(p => p != null).Distinct())
            {
                var uri = Safe(place, near);
                for (int hop = 0; uri != null && hop < 4; hop++)
                {
                    var asked = new HttpRequestMessage(HttpMethod.Get, uri);
                    var answer = await Send(asked, cancel);
                    if (answer.Key == 200 && answer.Value is IDictionary<string, object>) return answer.Value;
                    uri = answer.Key >= 300 && answer.Key < 400 && answer.Value is Uri ? Safe(new Uri(uri, (Uri)answer.Value).AbsoluteUri, near) : null;
                }
            }
            return null;
        }

        // Returns the status and the JSON of an answer, or where it redirects.
        internal static async Task<KeyValuePair<int, object>> Send(HttpRequestMessage message, CancellationToken cancel)
        {
            message.Headers.Add("Accept", "application/json");
            message.Headers.Add("User-Agent", "desktop-chat/1.0");
            try
            {
                using (var response = await http.SendAsync(message, cancel))
                {
                    int status = (int)response.StatusCode;
                    if (status >= 300 && status < 400) return new KeyValuePair<int, object>(status, response.Headers.Location);
                    return new KeyValuePair<int, object>(status, McpServer.Parse(Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync())));
                }
            }
            catch (HttpRequestException) { throw new McpProblem(Lang.T("adresse injoignable, vérifiez-la et la connexion au réseau")); }
            catch (OperationCanceledException)
            {
                cancel.ThrowIfCancellationRequested();
                throw new McpProblem(Lang.T("pas de réponse après {0} secondes", Seconds));
            }
        }
    }

    // The account of the user on a service, kept with the connection. All the fields are saved.
    sealed class McpAccount
    {
        public const int Port = 47613;  // of the return address, when the user has to declare it to the service

        public string Issuer, Token, Revoke, Resource, Scope, Redirect;
        public string Client, Secret, Method;  // what the service calls this program
        public bool Own;                       // the user declared the program on the site of the service
        public string Limit;                   // the permissions that they chose then, null for all those of the service
        public string Access, Refresh;
        public long Until;                     // when the key expires, 0 if it is not known
        Task renewing;

        public static string Back(int port) { return "http://127.0.0.1:" + port + "/callback"; }

        // Opens the page of the service and waits for the user to come back. "own" holds the name that they declared, if any.
        public static async Task<McpAccount> Enter(McpDoor door, McpAccount own, Action<string> browse, CancellationToken cancel)
        {
            bool declared = own != null && own.Own && own.Issuer == door.Issuer;
            using (var back = new McpReturn(declared ? Port : 0))
            {
                var account = new McpAccount { Issuer = door.Issuer, Token = door.Token, Revoke = door.Revoke, Resource = door.Resource, Scope = door.Scope, Redirect = Back(back.Port), Own = declared };
                if (declared)
                {
                    account.Limit = own.Limit;
                    account.Client = own.Client;
                    account.Secret = own.Secret;
                    account.Method = door.Method(own.Secret != null);
                }
                else await account.Declare(door, cancel);
                string proof = Chance(), state = Chance(), print;
                using (var hash = SHA256.Create()) print = Letters(hash.ComputeHash(Encoding.ASCII.GetBytes(proof)));
                var asked = new Dictionary<string, string>
                {
                    { "response_type", "code" }, { "client_id", account.Client }, { "redirect_uri", account.Redirect }, { "state", state }, { "code_challenge", print }, { "code_challenge_method", "S256" }
                };
                if (door.Scope.Length > 0) asked["scope"] = door.Scope;
                if (door.Resource != null) asked["resource"] = door.Resource;
                browse(door.Authorize + (door.Authorize.Contains("?") ? "&" : "?") + string.Join("&", asked.Select(a => a.Key + "=" + Uri.EscapeDataString(a.Value))));
                var said = await back.Wait(state, cancel);
                string from, error, code;
                // Nothing of an answer that comes from another service is used, not even its error.
                if (said.TryGetValue("iss", out from) ? from != door.Issuer : door.Signs) throw new McpProblem(Lang.T("la réponse ne vient pas du bon service"));
                if (said.TryGetValue("error", out error)) throw new McpProblem(error == "access_denied" ? Lang.T("vous n’avez pas donné l’autorisation") : Lang.T("le service a refusé l’identification{0}", Quoted(said.ContainsKey("error_description") ? said["error_description"] : error)));
                if (!said.TryGetValue("code", out code)) throw new McpProblem(Lang.T("réponse illisible"));
                await account.Take(new Dictionary<string, string> { { "grant_type", "authorization_code" }, { "code", code }, { "redirect_uri", account.Redirect }, { "code_verifier", proof } }, cancel);
                return account;
            }
        }

        // Tells the service about this program. Done again each time: a service can forget it, and only its own page would say so.
        async Task Declare(McpDoor door, CancellationToken cancel)
        {
            Method = door.Method(false);
            var about = new Dictionary<string, object>
            {
                { "client_name", "Perlia" }, { "redirect_uris", new[] { Redirect } }, { "grant_types", new[] { "authorization_code", "refresh_token" } }, { "response_types", new[] { "code" } },
                { "token_endpoint_auth_method", Method }, { "application_type", "native" }
            };
            if (door.Scope.Length > 0) about["scope"] = door.Scope;
            var answer = await McpDoor.Send(new HttpRequestMessage(HttpMethod.Post, door.Register) { Content = new StringContent(McpTarget.Json.Serialize(about), Encoding.UTF8, "application/json") }, cancel);
            Client = Convert.ToString(Launcher.Get(answer.Value, "client_id"), CultureInfo.InvariantCulture);
            if (answer.Key >= 500) throw new McpProblem(Lang.T("erreur {0} du serveur", answer.Key), answer.Key);
            if (answer.Key < 200 || answer.Key >= 300 || Client.Length == 0) throw new McpProblem(Lang.T("ce service n’accepte pas Perlia{0}", Reason(answer.Value)), answer.Key);
            Secret = Launcher.Get(answer.Value, "client_secret") as string;
            Method = Launcher.Get(answer.Value, "token_endpoint_auth_method") as string ?? (Secret == null ? "none" : door.Method(true));
        }

        // Asks for a key. A problem of status 401 means that the service refuses for good.
        async Task Take(Dictionary<string, string> form, CancellationToken cancel)
        {
            if (Resource != null) form["resource"] = Resource;
            var answer = await McpDoor.Send(Request(Token, form), cancel);
            var access = Launcher.Get(answer.Value, "access_token") as string;
            if (answer.Key >= 500) throw new McpProblem(Lang.T("erreur {0} du serveur", answer.Key), answer.Key);
            if (answer.Key == 429) throw new McpProblem(Lang.T("trop de demandes, réessayez plus tard"), 429);
            if (answer.Key != 200 || Launcher.Get(answer.Value, "error") != null) throw new McpProblem(Lang.T("le service a refusé l’identification{0}", Reason(answer.Value)), 401);
            var kind = Launcher.Get(answer.Value, "token_type") as string;
            if (access == null || !Regex.IsMatch(access, @"^[\x21-\x7E]+\z") || kind != null && !kind.Equals("bearer", StringComparison.OrdinalIgnoreCase)) throw new McpProblem(Lang.T("réponse illisible"));
            double seconds;
            Access = access;
            Refresh = Launcher.Get(answer.Value, "refresh_token") as string ?? Refresh;
            Until = double.TryParse(Convert.ToString(Launcher.Get(answer.Value, "expires_in"), CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) && seconds > 0 && seconds < 1e9 ? DateTime.UtcNow.AddSeconds(seconds).Ticks : 0;
        }

        HttpRequestMessage Request(string address, Dictionary<string, string> form)
        {
            var message = new HttpRequestMessage(HttpMethod.Post, address);
            if (Method == "client_secret_basic") message.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes(Uri.EscapeDataString(Client) + ":" + Uri.EscapeDataString(Secret ?? ""))));
            else
            {
                form["client_id"] = Client;
                if (Method == "client_secret_post" && Secret != null) form["client_secret"] = Secret;
            }
            message.Content = new StringContent(string.Join("&", form.Select(f => f.Key + "=" + Uri.EscapeDataString(f.Value))), Encoding.ASCII, "application/x-www-form-urlencoded");
            return message;
        }

        public bool Old { get { return Until != 0 && DateTime.UtcNow.Ticks > Until - TimeSpan.TicksPerMinute; } }

        // Changes the key for a new one. If the service refuses, the user has to sign in again.
        public Task Renew() { return renewing != null && !renewing.IsCompleted ? renewing : renewing = Change(); }

        async Task Change()
        {
            // Not stopped with the answer being written: the old key may already be worth nothing.
            try { await Take(new Dictionary<string, string> { { "grant_type", "refresh_token" }, { "refresh_token", Refresh } }, CancellationToken.None); }
            catch (McpProblem problem)
            {
                if (problem.Status != 401) throw;
                Forget();
            }
        }

        public void Forget()
        {
            Access = Refresh = null;
            Until = 0;
        }

        // Tells the service that the key will not be used any more. Nothing depends on its answer.
        public async Task Leave()
        {
            if (Revoke == null || (Refresh ?? Access) == null) return;
            var message = Request(Revoke, new Dictionary<string, string> { { "token", Refresh ?? Access }, { "token_type_hint", Refresh != null ? "refresh_token" : "access_token" } });
            try { await McpDoor.Send(message, CancellationToken.None); }
            catch (McpProblem) { }
        }

        static string Reason(object answer) { return Quoted(Launcher.Get(answer, "error_description") as string ?? Launcher.Get(answer, "error") as string); }

        static string Quoted(string reason)
        {
            reason = Regex.Replace(reason ?? "", @"[\s\p{C}]+", " ").Trim();
            return reason.Length > 0 ? Lang.T(" (« {0} »)", Launcher.Cut(reason, 200)) : "";
        }

        static string Letters(byte[] bytes) { return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }

        static string Chance()
        {
            var bytes = new byte[32];
            using (var source = RandomNumberGenerator.Create()) source.GetBytes(bytes);
            return Letters(bytes);
        }
    }

    // The address of this PC where the browser brings the answer of a service back. Only this PC can reach it, and only while it is awaited.
    sealed class McpReturn : IDisposable
    {
        readonly TcpListener listener;

        public McpReturn(int port)
        {
            listener = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
            try { listener.Start(); }
            catch (SocketException) { throw new McpProblem(Lang.T("un autre programme de ce PC occupe déjà le port {0}", port)); }
        }

        public int Port { get { return ((IPEndPoint)listener.LocalEndpoint).Port; } }

        public void Dispose() { listener.Stop(); }

        public async Task<Dictionary<string, string>> Wait(string state, CancellationToken cancel)
        {
            var found = new TaskCompletionSource<Dictionary<string, string>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var listening = Task.Run(async () =>
            {
                try
                {
                    // A browser opens several connections, and some of them stay silent.
                    while (true) { var served = Serve(await listener.AcceptTcpClientAsync(), state, found); }
                }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
                catch (SocketException) { found.TrySetException(new McpProblem(Lang.T("la connexion a été coupée"))); }
            });
            using (cancel.Register(() => found.TrySetCanceled())) return await found.Task;
        }

        static async Task Serve(TcpClient client, string state, TaskCompletionSource<Dictionary<string, string>> found)
        {
            Dictionary<string, string> said = null;
            try
            {
                using (client)
                {
                    var stream = client.GetStream();
                    var buffer = new byte[16384];
                    int length = 0;
                    var late = Task.Delay(10000);
                    while (length < buffer.Length && !Encoding.ASCII.GetString(buffer, 0, length).Contains("\r\n\r\n"))
                    {
                        var read = stream.ReadAsync(buffer, length, buffer.Length - length);
                        if (await Task.WhenAny(read, late) == late)
                        {
                            var ignored = read.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                            return;
                        }
                        if (await read == 0) return;
                        length += await read;
                    }
                    var asked = Regex.Match(Encoding.ASCII.GetString(buffer, 0, length), @"^GET /callback\?(\S*) HTTP/1\.[01]\r\n");
                    if (asked.Success) said = Values(asked.Groups[1].Value);
                    // Any page of the browser can call this address. Only the service knows the number that it was given.
                    string given;
                    if (said != null && !(said.TryGetValue("state", out given) && given == state)) said = null;
                    var page = Encoding.UTF8.GetBytes(Page(said != null));
                    var head = Encoding.ASCII.GetBytes("HTTP/1.1 " + (said != null ? "200 OK" : "404 Not Found") + "\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: " + page.Length +
                                                       "\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nContent-Security-Policy: default-src 'none'; style-src 'unsafe-inline'\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(head, 0, head.Length);
                    await stream.WriteAsync(page, 0, page.Length);
                }
            }
            catch (IOException) { }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
            if (said != null) found.TrySetResult(said);
        }

        static Dictionary<string, string> Values(string query)
        {
            var values = new Dictionary<string, string>();
            foreach (var pair in query.Split('&').Select(p => p.Split(new[] { '=' }, 2)).Where(p => p.Length == 2))
                if (!values.ContainsKey(pair[0])) values[pair[0]] = Uri.UnescapeDataString(pair[1].Replace('+', ' '));
            return values;
        }

        static string Page(bool done)
        {
            return "<!doctype html><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><title>Perlia</title>" +
                   "<style>:root{color-scheme:light dark}body{font:18px/1.6 'Segoe UI',sans-serif;max-width:32em;margin:20vh auto;padding:0 1.5em;text-align:center}h1{font-weight:600}</style><h1>Perlia</h1><p>" +
                   WebUtility.HtmlEncode(done ? Lang.T("Vous pouvez fermer cette page et revenir dans Perlia.") : Lang.T("Cette page ne sert à rien toute seule. Recommencez depuis Perlia.")) + "</p>";
        }
    }

    // The buttons of the page Extensions.
    sealed partial class Launcher
    {
        const int EnterMinutes = 10;

        sealed class Entry
        {
            public readonly CancellationTokenSource Stop = new CancellationTokenSource(TimeSpan.FromMinutes(EnterMinutes));
            public bool Away;     // the browser is open
            public bool Stopped;  // by the user

            public void Cancel()
            {
                Stopped = true;
                Stop.Cancel();
            }
        }

        readonly Dictionary<McpServer, Entry> entries = new Dictionary<McpServer, Entry>();        // being signed in
        readonly Dictionary<McpServer, string> refusals = new Dictionary<McpServer, string>();     // why the last attempt failed
        readonly Dictionary<McpServer, StackPanel> forms = new Dictionary<McpServer, StackPanel>();  // for the services that do not know Perlia

        readonly HashSet<McpServer> offers = new HashSet<McpServer>();                             // services that work without an account for some things
        readonly HashSet<McpServer> misgivings = new HashSet<McpServer>();                        // whose last attempt in the browser failed, maybe because of the identifier

        // A service of Google. Perlia fills in all but the identifier that Google gives to each user, which is good for all of them.
        sealed class GoogleService
        {
            public string Name, About, Address, Scope;  // the scope only lets it read
            public string[] Tools;                      // given to the model at first: each takes room in its memory, and the others mostly change things

            public bool Reads(string scope) { return scope.Split(' ').All(word => word == Scope || word == "offline_access"); }
        }

        const string GooglePage = "https://console.cloud.google.com/auth/overview/personal?apis=ws,wsmcp,tasksmcp&clientType=desktop&isAgent=true";
        const string GoogleEnding = ".apps.googleusercontent.com";  // of all the identifiers

        // The addresses in "v1self" are for programs that cannot answer a question during a call.
        static IEnumerable<GoogleService> GoogleServices
        {
            get
            {
                const string Right = "https://www.googleapis.com/auth/";
                yield return new GoogleService { Name = "Gmail", About = Lang.T("Chercher et lire vos mails."), Address = "https://gmailmcp.googleapis.com/mcp/v1self", Scope = Right + "gmail.readonly",
                    Tools = new[] { "search_threads", "get_thread", "get_message", "list_labels" } };
                yield return new GoogleService { Name = Lang.T("Google Agenda"), About = Lang.T("Consulter vos rendez-vous."), Address = "https://calendarmcp.googleapis.com/mcp/v1self", Scope = Right + "calendar.readonly",
                    Tools = new[] { "list_events", "search_events", "get_event", "list_calendars" } };
                yield return new GoogleService { Name = "Google Drive", About = Lang.T("Chercher dans vos fichiers et lire vos documents."), Address = "https://drivemcp.googleapis.com/mcp/v1self", Scope = Right + "drive.readonly",
                    Tools = new[] { "search_files", "read_file_content" } };
                yield return new GoogleService { Name = "Google Tasks", About = Lang.T("Consulter vos listes de tâches."), Address = "https://tasksmcp.googleapis.com/mcp/v1self", Scope = Right + "tasks.readonly",
                    Tools = new[] { "list_tasks", "list_task_lists" } };
                yield return new GoogleService { Name = "Google Contacts", About = Lang.T("Retrouver l’adresse ou le numéro d’un contact."), Address = "https://people.googleapis.com/mcp/v1", Scope = Right + "contacts.readonly",
                    Tools = new[] { "search_contacts" } };
            }
        }

        static GoogleService GoogleOf(McpServer server) { return GoogleServices.FirstOrDefault(g => g.Address == server.Target.Url); }

        // Those that are not connected yet.
        void ShowGoogle()
        {
            googleList.Children.Clear();
            foreach (var each in GoogleServices.Where(g => !servers.Any(s => s.Target.Url == g.Address)))
            {
                var service = each;
                googleList.Children.Add(new Border { Style = (Style)window.FindResource("Rule") });
                var row = new DockPanel { Margin = new Thickness(0, 10, 0, 10) };
                // One at a time: they all come back from the browser by the same port
                var button = new Button { Content = Lang.T("Connecter"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 0, 0), IsEnabled = entries.Count == 0 };
                System.Windows.Automation.AutomationProperties.SetName(button, Lang.T("{0} : {1}", button.Content, service.Name));
                button.Click += (s, e) => AddGoogle(service);
                DockPanel.SetDock(button, Dock.Right);
                row.Children.Add(button);
                var text = new StackPanel();
                text.Children.Add(new TextBlock { Text = service.Name, Style = (Style)window.FindResource("Name") });
                text.Children.Add(Hint(service.About));
                row.Children.Add(text);
                googleList.Children.Add(row);
            }
            googleCard.Visibility = googleList.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void AddGoogle(GoogleService service)
        {
            serversNote.Text = "";
            var target = new McpTarget { Name = service.Name, Url = service.Address, Keep = service.Tools.ToList() };
            NameApart(target);
            var server = new McpServer(target) { Changed = SaveServers };
            servers.Add(server);
            SaveServers();
            Enter(server);
        }

        // As before the click on its button.
        void TakeBack(McpServer server)
        {
            servers.Remove(server);
            misgivings.Remove(server);
            refusals.Remove(server);
            var closed = server.Close();
            SaveServers();
        }

        static bool Declared(McpAccount account, string issuer) { return account != null && account.Own && account.Issuer == issuer; }

        // What the user declared on the site of the service. For Google, maybe for another connection: one that works, if possible.
        McpAccount Known(McpServer server, McpDoor door)
        {
            if (Declared(server.Target.Account, door.Issuer)) return server.Target.Account;
            var google = GoogleOf(server);
            if (google == null) return null;
            var other = servers.Where(s => Declared(s.Target.Account, door.Issuer)).Select(s => s.Target.Account).OrderBy(a => a.Access == null).FirstOrDefault();
            return other == null ? null : new McpAccount { Own = true, Issuer = other.Issuer, Client = other.Client, Secret = other.Secret, Limit = google.Scope };
        }

        // What a row says about the account of a service, and its buttons. Returns true if the service waits for the user.
        bool ShowAccount(McpServer server, List<UIElement> about, List<Button> buttons)
        {
            Entry entry;
            string refusal;
            StackPanel form;
            var account = server.Target.Account;
            if (entries.TryGetValue(server, out entry))
            {
                about.Add(Hint(entry.Away ? Lang.T("Identifiez-vous dans votre navigateur. Perlia attend votre retour.") : Lang.T("Connexion en cours…")));
                buttons.Add(Small(Lang.T("Annuler"), entry.Cancel));
                return true;
            }
            bool entered = account != null && account.Access != null;
            if (server.Challenge != null || !entered && (offers.Contains(server) || GoogleOf(server) != null))
            {
                if (forms.TryGetValue(server, out form))
                {
                    var parent = form.Parent as Panel;
                    if (parent != null) parent.Children.Remove(form);
                    about.Add(form);
                }
                else
                {
                    about.Add(Hint(server.Challenge == null && GoogleOf(server) == null ? Lang.T("Ce service a aussi des comptes. Cliquez sur « Se connecter » pour que le modèle puisse se servir du vôtre.")
                                 : McpDoor.Said(server.Challenge, "error") == "insufficient_scope" ? Lang.T("Ce service demande une autorisation de plus. Cliquez sur « Se connecter » pour la donner.")
                                 : Lang.T("Ce service demande un compte. Cliquez sur « Se connecter » pour vous identifier dans votre navigateur."), "Warn"));
                    if (refusals.TryGetValue(server, out refusal)) about.Add(Hint(Lang.T("Connexion impossible : {0}.", refusal), "Bad"));
                    var button = Small(Lang.T("Se connecter"), () => Enter(server));
                    button.SetResourceReference(Control.ForegroundProperty, "Accent");
                    buttons.Add(button);
                }
            }
            else if (entered) about.Add(Hint(Lang.T("Identifié avec votre compte sur {0}.", Site(account.Issuer))));
            if (entered) buttons.Add(Small(Lang.T("Se déconnecter"), () => Leave(server)));
            return server.Challenge != null || !entered && GoogleOf(server) != null;  // Google shows its tools without an account, but none of them works
        }

        // "filled": the user has just given what the service wants.
        async void Enter(McpServer server, bool filled = false)
        {
            var entry = new Entry();
            entries[server] = entry;
            refusals.Remove(server);
            ShowServers();
            var target = server.Target;
            var google = GoogleOf(server);
            string problem = null;
            bool done = false, unwanted = false;
            try
            {
                var door = await McpDoor.Find(target.Url, server.Challenge, target.Account, entry.Stop.Token);
                var known = Known(server, door);
                if (google != null && known != null && known != target.Account) door.Scope = known.Limit;
                // Nothing to ask if Google has already given an identifier, unless it may be a wrong one or more than reading is wanted
                bool again = google != null && known != null && !filled && !misgivings.Contains(server) && google.Reads(door.Scope);
                if (door.Register == null && !again && !(filled && target.Account.Issuer == door.Issuer)) forms[server] = Form(server, door);
                else if (!AcceptAccount(target, door, again)) unwanted = google != null && target.Account == null;
                else
                {
                    if (filled && target.Account.Limit != null) door.Scope = target.Account.Limit;
                    var account = await McpAccount.Enter(door, known ?? target.Account, address =>
                    {
                        entry.Away = true;
                        ShowServers();
                        // An address of http or https, checked when it was found
                        Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
                    }, entry.Stop.Token);
                    if (servers.Contains(server))
                    {
                        target.Account = account;
                        SaveServers();
                        done = true;
                    }
                }
            }
            catch (McpProblem e) { problem = e.Message; }
            catch (System.ComponentModel.Win32Exception e) { problem = e.Message; }  // no browser
            catch (UriFormatException) { problem = Lang.T("réponse illisible"); }
            catch (OperationCanceledException) { if (!entry.Stopped) problem = Lang.T("pas de retour du navigateur après {0} minutes", EnterMinutes); }
            entries.Remove(server);
            entry.Stop.Dispose();
            if (closing || !servers.Contains(server)) return;
            if (problem != null) refusals[server] = problem;
            if (entry.Away) window.Activate();
            if (done) misgivings.Remove(server);
            else if (entry.Away) misgivings.Add(server);
            if (unwanted) TakeBack(server);
            if (!done) { ShowServers(); return; }
            await server.Close();
            Try(server);
        }

        // "again": with the identifier that Google has already given.
        bool AcceptAccount(McpTarget target, McpDoor door, bool again)
        {
            return MessageBox.Show(window, Lang.T("Se connecter à « {0} » ?\n\nVotre navigateur va s’ouvrir sur {1}. Identifiez-vous sur cette page, puis choisissez ce que vous autorisez." +
                "\n\nPerlia ne voit jamais votre mot de passe. Le service lui donne une clé, gardée chiffrée sur ce PC. Avant d’écrire votre mot de passe, vérifiez que l’adresse de la page est bien celle du service.",
                target.Name, new Uri(door.Authorize).Host) + (again ? "\n\n" + Lang.T("L’identifiant que Google vous a déjà donné sert aussi ici.") + " " + OnlyReads : ""), "Perlia", MessageBoxButton.OKCancel, MessageBoxImage.Information, MessageBoxResult.Cancel) == MessageBoxResult.OK;
        }

        static string OnlyReads { get { return Lang.T("Perlia demandera seulement à lire : le modèle ne pourra rien modifier, rien supprimer, ni rien envoyer. Si Google prévient que l’application n’est pas vérifiée, c’est normal : c’est la vôtre."); } }

        // Some services want the user to declare Perlia on their site first. What they gave the last time is shown again: if it is wrong, only the page of the service says so.
        StackPanel Form(McpServer server, McpDoor door)
        {
            var form = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var google = GoogleOf(server);
            if (google != null) Guide(form);
            else form.Children.Add(Hint(Lang.T("Ce service ne connaît pas Perlia. Dans ses réglages pour développeurs, créez une application, « de bureau » si le choix existe. Donnez-lui l’adresse de retour ci-dessous si elle est demandée, puis collez son identifiant ici.")));
            var known = Known(server, door) ?? new McpAccount();
            Func<string, string, bool, TextBox> field = (title, text, fixedText) =>
            {
                form.Children.Add(new TextBlock { Text = title, Margin = new Thickness(0, 10, 0, 3) });
                var box = new TextBox { Text = text, IsReadOnly = fixedText, FontFamily = new FontFamily("Consolas"), FontSize = 13 };
                System.Windows.Automation.AutomationProperties.SetName(box, title);
                form.Children.Add(box);
                return box;
            };
            if (google == null) field(Lang.T("Adresse de retour"), McpAccount.Back(McpAccount.Port), true);
            var client = field(Lang.T("Identifiant client"), known.Client ?? "", false);
            var secret = field(google != null ? Lang.T("Secret client") : Lang.T("Secret client, si le service en donne un"), known.Secret ?? "", false);
            var asked = google != null && known.Client == null ? google.Scope : door.Scope;
            TextBox scope = null;
            if (google != null && google.Reads(asked))
            {
                var only = Hint(OnlyReads);
                only.Margin = new Thickness(0, 12, 0, 0);
                form.Children.Add(only);
            }
            else
            {
                scope = field(Lang.T("Autorisations à demander, séparées par un espace"), asked, false);
                scope.TextWrapping = TextWrapping.Wrap;
                scope.MaxHeight = 110;
                scope.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            }
            var wrong = Hint(Lang.T("Ce n’est pas l’identifiant client : celui de Google finit par « {0} ».", GoogleEnding), "Bad");
            wrong.Margin = new Thickness(0, 10, 0, 0);
            wrong.Visibility = Visibility.Collapsed;
            form.Children.Add(wrong);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            var next = new Button { Content = Lang.T("Continuer"), Margin = new Thickness(0, 0, 8, 0) };
            next.Click += (s, e) =>
            {
                if (client.Text.Trim().Length == 0) { client.Focus(); return; }
                wrong.Visibility = google != null && !client.Text.Trim().EndsWith(GoogleEnding, StringComparison.OrdinalIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
                if (wrong.Visibility == Visibility.Visible) { client.Focus(); return; }
                if (google != null && secret.Text.Trim().Length == 0) { secret.Focus(); return; }
                // The key that works stays until the service gives another
                string id = client.Text.Trim(), word = secret.Text.Trim().Length > 0 ? secret.Text.Trim() : null, limit = scope == null ? asked : Regex.Replace(scope.Text, @"[\s,]+", " ").Trim();
                if (known != server.Target.Account || known.Client != id || known.Secret != word) server.Target.Account = new McpAccount { Own = true, Issuer = door.Issuer, Client = id, Secret = word };
                server.Target.Account.Limit = limit != door.Scope || known.Limit != null ? limit : null;
                SaveServers();
                forms.Remove(server);
                Enter(server, true);
            };
            var drop = new Button { Content = Lang.T("Annuler") };
            drop.Click += (s, e) =>
            {
                forms.Remove(server);
                if (google != null && server.Target.Account == null) TakeBack(server);
                ShowServers();
            };
            buttons.Children.Add(next);
            buttons.Children.Add(drop);
            form.Children.Add(buttons);
            return form;
        }

        // The steps on the site of Google, before the two fields.
        void Guide(StackPanel form)
        {
            Action<string> step = text =>
            {
                var line = Hint(text);
                line.Margin = new Thickness(0, 8, 0, 0);
                form.Children.Add(line);
            };
            step(Lang.T("Google demande à chacun de créer son propre identifiant, une seule fois : il servira pour tous ses services."));
            step(Lang.T("1. Ouvrez la page de Google et identifiez-vous avec votre compte Google."));
            var open = new Button { Content = Lang.T("Ouvrir la page de Google"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 2) };
            open.Click += (s, e) => OpenPage(GooglePage);
            form.Children.Add(open);
            step(Lang.T("2. Créez un projet, donnez-lui un nom, par exemple « Perlia », lisez et acceptez les conditions, puis continuez."));
            step(Lang.T("3. Google affiche un identifiant (« Client ID ») et un secret (« Client Secret »). Copiez-les ici, puis cliquez sur « Continuer »."));
        }

        async void Leave(McpServer server)
        {
            Drop(server);
            SaveServers();
            await server.Close();
            server.Tools = new List<McpTool>();
            if (server.Target.On && servers.Contains(server)) Try(server);
            else ShowServers();
        }

        // Forgets the account, but not the name of Perlia that the user declared.
        void Drop(McpServer server)
        {
            Entry entry;
            if (entries.TryGetValue(server, out entry)) entry.Cancel();
            forms.Remove(server);
            refusals.Remove(server);
            misgivings.Remove(server);
            var account = server.Target.Account;
            if (account == null) return;
            // Google ends at once all that it gave to an identifier: while another service still uses it, the key is only forgotten
            if (!(account.Own && servers.Any(s => s != server && Declared(s.Target.Account, account.Issuer) && s.Target.Account.Client == account.Client && s.Target.Account.Access != null)))
            {
                var told = account.Leave();  // reads the key before it is forgotten
            }
            account.Forget();
            if (!account.Own) server.Target.Account = null;
        }
    }
}
