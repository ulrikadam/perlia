// Reads ahead while the user writes: the engine starts, then reads the rules, the discussion and the attached documents, which
// come before the question. The question itself is only read once it is sent. It then answers almost at once.
// This is an ordinary request with another question in its place, and one token of answer. The engine keeps its state at the
// end of what comes before the last message, and starts again from there.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Threading;

namespace Perlia
{
    sealed class Ahead
    {
        public string Key;     // of what comes before the question
        public Task Reading;   // fails if the engine does not answer
        public readonly CancellationTokenSource Cancel = new CancellationTokenSource();
    }

    sealed partial class Launcher
    {
        Ahead ahead;                // the last reading, null if the engine may have forgotten it
        DispatcherTimer aheadTimer;
        bool linkingAhead, halted;  // halted: the user stopped the engine, which then waits for a question

        // After a change to what the next question sends.
        void ReadAheadSoon()
        {
            if (aheadTimer == null)
            {
                aheadTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                aheadTimer.Tick += (s, e) => { aheadTimer.Stop(); ReadAhead(); };
            }
            aheadTimer.Start();  // not again at each letter: it would wait for a pause
        }

        async void ReadAhead()
        {
            var chat = current;
            bool writing = Dictating || inputBox.Text.Trim().Length > 0 || chat.Files.Count > 0;
            if (Value(aheadBox) != "on" || answering != null || closing || linkingAhead || chat.Files.Any(f => f.Text == null)) return;
            if (!engine.Running)
            {
                if (writing && missing == null && state == State.Stopped && !halted) StartEngine();
                return;  // called again once it is ready
            }
            // Without a question in sight, only the rules, which all the new discussions share.
            if (state != State.Ready && !(state == State.Asleep && writing) || !writing && chat.Messages.Count > 0) return;
            Ahead mine = null;
            var reply = new Reply();
            try
            {
                if (Automatic(chat)) return;  // the summary will change what comes before the question
                linkingAhead = true;
                List<McpServer> ready;
                try { ready = await Link(null, null, CancellationToken.None); }
                finally { linkingAhead = false; }
                if (chat != current) ReadAheadSoon();
                if (chat != current || answering != null || chat.Files.Any(f => f.Text == null)) return;
                bool web = webButton.IsChecked == true;
                var extras = Gather(ready, null, null, ToolRoom);
                var messages = History(chat, Rules(web, chat.Folder, extras), web);
                var question = Message("user", "…");
                if (chat.Files.Count > 0) question["files"] = Attachments(chat, chat.Files.ToArray(), false);
                Remind(chat, question, chat.Messages.Count);
                Tell(messages, chat, question, web);
                chat.Reminded.Remove(question);
                var request = Request(messages, Tools(web, chat.Folder, extras), Effort(web, chat.Folder), 1);
                var key = await Task.Run(() => KeyOf(request, 1));
                if (chat != current || answering != null || state != State.Ready && state != State.Asleep || ahead != null && ahead.Key == key) return;
                StopAhead();
                mine = ahead = new Ahead { Key = key };
                var told = Lang.T("{0}\nLecture à l’avance…", gpu);
                var before = stateDetail.Text;
                if (state == State.Ready) Detail(told);
                try { await (mine.Reading = Ask(request, reply, () => { }, mine.Cancel.Token)); }
                finally { if (stateDetail.Text == told) Detail(before); }
            }
            catch (Exception) { reply.Error = "stopped"; }  // the question will do without
            if (reply.Error != null && mine != null && ahead == mine) ahead = null;
        }

        void StopAhead()
        {
            if (ahead != null) ahead.Cancel.Cancel();
            ahead = null;
        }

        // Before a question, waits for the end of the reading if it is the beginning of this request, or else stops it.
        // Returns whether only the question is left to read.
        async Task<bool> CatchUp(Dictionary<string, object> request, Action<string> wait, CancellationToken cancel)
        {
            if (ahead == null) return false;
            var key = await Task.Run(() => KeyOf(request, 2));
            var read = ahead;
            if (read == null) return false;
            if (read.Key != key)
            {
                StopAhead();
                return false;
            }
            if (!read.Reading.IsCompleted)
            {
                wait(Lang.T("Fin de la lecture…"));
                await Task.WhenAny(read.Reading, Task.Delay(Timeout.Infinite, cancel));
                cancel.ThrowIfCancellationRequested();
            }
            return ahead == read;
        }

        // Without the last messages: the question, and its time when it is sent.
        static string KeyOf(Dictionary<string, object> request, int last)
        {
            var messages = (List<object>)request["messages"];
            var start = new Dictionary<string, object>(request);
            start["messages"] = messages.Take(messages.Count - last).ToList();
            start.Remove("max_tokens");
            var text = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 400 }.Serialize(start);
            using (var hash = SHA256.Create()) return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(text)));
        }

        // ---- What a question sends ----

        // Without any reasoning the model forgets that it has tools.
        string Effort(bool web, string folder) { return (web || folder != null || Extended || Browses || UsesBoards || UsesAndroid) && Value(effortBox) == "off" ? "low" : Value(effortBox); }

        List<object> Tools(bool web, string folder, Extras extras)
        {
            var tools = new List<object>();
            if (Asking) tools.AddRange(((IList)json.DeserializeObject(AskTool)).Cast<object>());
            if (Remembers) tools.AddRange(((IList)json.DeserializeObject(RememberTool)).Cast<object>());
            if (web) tools.AddRange(((IList)json.DeserializeObject(WebTools)).Cast<object>());
            if (folder != null) tools.AddRange(((IList)json.DeserializeObject(FolderTools)).Cast<object>());
            if (Paints || Retouches) tools.AddRange(((IList)json.DeserializeObject(PictureTools)).Cast<object>());
            if (Computes) tools.AddRange(((IList)json.DeserializeObject(Runs ? FreePythonTool : PythonTool)).Cast<object>());
            if (Runs) tools.AddRange(((IList)json.DeserializeObject(CommandTool)).Cast<object>());
            if (Browses) tools.AddRange(((IList)json.DeserializeObject(BrowserTools)).Cast<object>());
            if (UsesBoards) tools.AddRange(BoardSet());
            if (UsesAndroid) tools.AddRange(((IList)json.DeserializeObject(AndroidTools)).Cast<object>());
            tools.AddRange(extras.Tools);
            return tools;
        }

        Dictionary<string, object> Request(List<object> messages, List<object> tools, string effort, int length)
        {
            var request = new Dictionary<string, object>
            {
                { "messages", messages }, { "stream", true }, { "max_tokens", length },
                { "temperature", Math.Round(temperatureSlider.Value, 1) },
                { "reasoning_effort", effort }
            };
            if (tools.Count > 0) request["tools"] = tools;
            return request;
        }
    }
}
