// Looks for a newer version of this program among the releases of its GitHub repository, and installs it when the user asks.
// Only the installer named Perlia-Setup-<version>.exe counts, whatever the name of the release. Its size and SHA-256 come
// from the API of GitHub: they detect a damaged or replaced file, not a stolen GitHub account.
using System;
using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Perlia
{
    // Why no version could be found or fetched, in a sentence for the user.
    sealed class UpdateProblem : Exception { public UpdateProblem(string message) : base(message) { } }

    sealed class Update
    {
        public const string Project = "https://github.com/ulrikadam/perlia";
        const string Latest = "https://api.github.com/repos/ulrikadam/perlia/releases/latest";
        const int Most = 200 << 20;  // bytes

        public Version Version { get; private set; }
        public string Page { get; private set; }  // what is new
        string address, hash;
        int size;

        public static Version Current
        {
            get { var v = Assembly.GetExecutingAssembly().GetName().Version; return new Version(v.Major, v.Minor, v.Build); }
        }

        static string Here { get { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'); } }

        // A copy built or moved by hand has nothing to update: its user gets the page instead.
        public static bool Installed { get { return File.Exists(Path.Combine(Here, "unins000.exe")); } }

        // The last release if it is newer than this program, or null.
        public static Update Find()
        {
            var answer = Get(Latest, 4 << 20);
            if (answer == null) return null;  // nothing is published
            object release;
            try { release = new JavaScriptSerializer().DeserializeObject(Encoding.UTF8.GetString(answer)); }
            catch (ArgumentException) { throw Unexpected(); }
            catch (InvalidOperationException) { throw Unexpected(); }
            foreach (var file in Launcher.Get(release, "assets") as IList ?? new object[0])
            {
                var name = Regex.Match(Launcher.Get(file, "name") as string ?? "", @"^Perlia-Setup-(\d{1,4}\.\d{1,4}\.\d{1,4})\.exe$");
                if (!name.Success) continue;
                var found = new Update
                {
                    Version = new Version(name.Groups[1].Value), Page = Launcher.Get(release, "html_url") as string ?? "",
                    address = Launcher.Get(file, "browser_download_url") as string ?? "", size = Launcher.Get(file, "size") as int? ?? 0,
                    hash = Regex.Match(Launcher.Get(file, "digest") as string ?? "", "^sha256:([0-9a-f]{64})$").Groups[1].Value
                };
                if (found.Version <= Current) return null;
                if (!found.Page.StartsWith(Project + "/releases/", StringComparison.Ordinal) || found.hash.Length == 0 || found.size < 1 || found.size > Most ||
                    !found.address.StartsWith(Project + "/releases/download/", StringComparison.Ordinal)) throw Unexpected();
                return found;
            }
            return null;
        }

        // Brings the installer into a folder and returns its path.
        public string Fetch(string folder)
        {
            var content = Get(address, size);
            string got;
            using (var sha = new SHA256Cng()) got = string.Concat(sha.ComputeHash(content ?? new byte[0]).Select(b => b.ToString("x2")));
            if (got != hash) throw new UpdateProblem(Lang.T("La nouvelle version est arrivée abîmée. Réessayez plus tard."));
            var path = Path.Combine(folder, "Perlia-Setup-" + Version + ".exe");
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(path, content);
            }
            catch (IOException e) { throw new UpdateProblem(e.Message); }
            catch (UnauthorizedAccessException e) { throw new UpdateProblem(e.Message); }
            return path;
        }

        // Once this program no longer runs. The installer shows its progress, then opens the new version. False if Windows refuses to start it.
        public static bool Install(string setup)
        {
            try { Process.Start(setup, "/SILENT /NOCANCEL /NORESTART /UPDATE=yes /LANG=" + Lang.Code + " /DIR=\"" + Here + "\"").Dispose(); }
            catch (Win32Exception) { return false; }
            return true;
        }

        static UpdateProblem Unexpected() { return new UpdateProblem(Lang.T("GitHub a donné une réponse inattendue. Réessayez plus tard.")); }

        // Null when the address does not exist.
        static byte[] Get(string from, int most)
        {
            var address = new Uri(from);
            bool local = address.IsLoopback;  // in tests
            try
            {
                for (int hop = 0; hop < 6; hop++)
                {
                    var request = (HttpWebRequest)WebRequest.Create(address);
                    request.AllowAutoRedirect = false;  // followed here, to stay on https
                    request.UserAgent = "Perlia";      // GitHub refuses a request without a name
                    request.Timeout = 30000;
                    request.ReadWriteTimeout = 60000;
                    using (var response = (HttpWebResponse)request.GetResponse())
                    {
                        if ((int)response.StatusCode >= 300)
                        {
                            var next = response.Headers["Location"];
                            if (next == null || !Uri.TryCreate(address, next, out address) || address.Scheme != "https" && !(local && address.IsLoopback)) throw Unexpected();
                            continue;
                        }
                        using (var body = response.GetResponseStream())
                        using (var all = new MemoryStream())
                        {
                            var buffer = new byte[1 << 16];
                            for (int n; (n = body.Read(buffer, 0, buffer.Length)) > 0; all.Write(buffer, 0, n))
                                if (all.Length + n > most) throw Unexpected();
                            return all.ToArray();
                        }
                    }
                }
            }
            catch (WebException e)
            {
                var refusal = e.Response as HttpWebResponse;
                int code = refusal == null ? 0 : (int)refusal.StatusCode;
                if (refusal != null) refusal.Close();
                if (code == 404) return null;
                throw new UpdateProblem(code == 0 ? Lang.T("GitHub est injoignable. Vérifiez votre connexion à Internet.") : Lang.T("GitHub ne répond pas pour l’instant (erreur {0}). Réessayez plus tard.", code));
            }
            catch (IOException) { throw new UpdateProblem(Lang.T("GitHub est injoignable. Vérifiez votre connexion à Internet.")); }
            throw Unexpected();
        }
    }
}
