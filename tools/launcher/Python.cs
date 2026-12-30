// Runs the Python programs that the model writes, in a closed box of Windows: an AppContainer without any right, on a desktop
// of its own. Such a program sees neither the files of the user, nor the Internet, the screen, the keyboard or the clipboard, and
// starts no other program. It works on copies: what it makes is offered to the user like any other change, see Workspace.cs.
// Python and its libraries are downloaded once, if the user wants them. Python.py starts each program inside the box.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Perlia
{
    // Why no program can run. The message completes "Python n’a pas pu être lancé : ".
    sealed class PythonProblem : Exception { public PythonProblem(string message) : base(message) { } }

    // What a program did.
    sealed class PythonRun
    {
        public string Text = "", Stopped = "";  // Stopped: "time", "text" or "files", for one that went too far
        public int Code;
        public double Seconds;
    }

    // The closed box. Perlia starts itself again, in another process, to make it: changing the desktop concerns a whole process.
    static class Cage
    {
        public const string Call = "--cage";
        const string Profile = "Perlia.Python";
        const long MostWritten = 300L << 20;           // bytes in files
        const int MostText = 100 << 10, FarTooMuch = 20 << 20;  // bytes kept of the start and of the end, and those that stop the program

        [DllImport("userenv.dll", CharSet = CharSet.Unicode)] static extern int DeriveAppContainerSidFromAppContainerName(string name, out IntPtr sid);
        [DllImport("userenv.dll", CharSet = CharSet.Unicode)] static extern int CreateAppContainerProfile(string name, string display, string description, IntPtr rights, int count, out IntPtr sid);
        [DllImport("userenv.dll", CharSet = CharSet.Unicode)] static extern int DeleteAppContainerProfile(string name);
        [DllImport("advapi32.dll")] static extern IntPtr FreeSid(IntPtr sid);

        static SecurityIdentifier Identity()
        {
            IntPtr sid;
            Marshal.ThrowExceptionForHR(DeriveAppContainerSidFromAppContainerName(Profile, out sid));
            try { return new SecurityIdentifier(sid); }
            finally { FreeSid(sid); }
        }

        // Lets the programs of the box use a folder of Perlia. Never one of the user: it would change the rights of all their files.
        public static void Open(string folder, bool write)
        {
            var rights = Directory.GetAccessControl(folder, AccessControlSections.Access);
            rights.AddAccessRule(new FileSystemAccessRule(Identity(), write ? FileSystemRights.Modify : FileSystemRights.ReadAndExecute,
                                                          InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            Directory.SetAccessControl(folder, rights);
        }

        public static void Forget() { DeleteAppContainerProfile(Profile); }

        // Runs perlia.py of the folder "python" in the folder "work". "mode" is "run", for the program in .tmp, or "prepare".
        public static PythonRun Run(string python, string work, string mode, int seconds, int mega, CancellationToken cancel)
        {
            var start = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, string.Join(" ", Call, "\"" + python + "\"", "\"" + work + "\"", mode, seconds, mega, Lang.Code))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            var run = new PythonRun { Code = -1 };
            StringBuilder said = new StringBuilder(), about = new StringBuilder();
            try
            {
                using (var process = new Process { StartInfo = start })
                {
                    process.OutputDataReceived += (s, e) => { if (e.Data != null) said.Append(e.Data).Append('\n'); };
                    process.ErrorDataReceived += (s, e) => { if (e.Data != null) about.Append(e.Data).Append('\n'); };
                    process.Start();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    var clock = Stopwatch.StartNew();
                    while (!process.WaitForExit(50))
                    {
                        if (!cancel.IsCancellationRequested && clock.Elapsed.TotalSeconds < seconds + 20) continue;
                        try { process.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }  // the program ends with it
                        process.WaitForExit(5000);
                        cancel.ThrowIfCancellationRequested();
                        throw new PythonProblem(Lang.T("il ne répond plus"));
                    }
                    process.WaitForExit();  // for the last lines
                }
            }
            catch (System.ComponentModel.Win32Exception e) { throw new PythonProblem(e.Message.TrimEnd('.')); }
            Func<string, string> value = name => Regex.Match(about.ToString(), "(?m)^" + name + "=(.*)$").Groups[1].Value;
            if (value("code").Length == 0) throw new PythonProblem(value("problem").Length > 0 ? value("problem") : Lang.T("il ne répond plus"));
            run.Text = said.ToString().TrimEnd();
            run.Code = int.Parse(value("code"), CultureInfo.InvariantCulture);
            run.Stopped = value("stopped");
            run.Seconds = double.Parse(value("seconds"), CultureInfo.InvariantCulture);
            return run;
        }

        // ---- In the other process ----

        [DllImport("kernel32.dll", SetLastError = true)] static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attribute, IntPtr value, IntPtr size, IntPtr previous, IntPtr returned);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcess(string program, StringBuilder line, IntPtr process, IntPtr thread, bool inherit, uint flags, IntPtr environment, string folder, ref StartEx start, out Started started);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CreatePipe(out IntPtr read, out IntPtr write, ref Security security, int size);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetHandleInformation(IntPtr handle, int mask, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFile(string name, uint access, int share, ref Security security, int mode, int flags, IntPtr template);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")] static extern int WaitForSingleObject(IntPtr handle, int milliseconds);
        [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr process, out int code);
        [DllImport("kernel32.dll")] static extern bool GetProcessIoCounters(IntPtr process, out Transfers transfers);
        [DllImport("kernel32.dll")] static extern int ResumeThread(IntPtr thread);
        [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr process, int code);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr security, string name);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int kind, ref Limits limits, int size);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int kind, ref int limits, int size);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernelbase.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool DeriveCapabilitySidsFromName(string name, out IntPtr groups, out int groupCount, out IntPtr sids, out int count);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string text, int revision, out IntPtr descriptor, IntPtr size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateWindowStation(string name, int flags, uint access, ref Security security);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, uint access, ref Security security);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool GetUserObjectInformation(IntPtr handle, int index, StringBuilder text, int size, out int needed);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SetProcessWindowStation(IntPtr station);

        [StructLayout(LayoutKind.Sequential)] struct Security { public int Size; public IntPtr Descriptor; public int Inherit; }
        [StructLayout(LayoutKind.Sequential)] struct Started { public IntPtr Process, Thread; public int ProcessId, ThreadId; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Start { public int Size; public string A, Desktop, Title; public int X, Y, Width, Height, Columns, Rows, Fill, Flags; public short Show, B; public IntPtr C, Input, Output, Error; }
        [StructLayout(LayoutKind.Sequential)] struct StartEx { public Start Info; public IntPtr List; }
        [StructLayout(LayoutKind.Sequential)] struct Rights { public IntPtr Sid, List; public int Count, Reserved; }
        [StructLayout(LayoutKind.Sequential)] struct Right { public IntPtr Sid; public int Attributes; }
        [StructLayout(LayoutKind.Sequential)] struct Transfers { public ulong Reads, Writes, Others, Read, Written, Other; }
        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        [StructLayout(LayoutKind.Sequential)]
        struct Limits
        {
            public long ProcessTime, JobTime;
            public uint Flags;
            public UIntPtr MinWorkingSet, MaxWorkingSet;
            public uint ActiveProcesses;
            public UIntPtr Affinity;
            public uint Priority, Scheduling;
            public Transfers Transfers;
            public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
        }

        static void Check(bool done) { if (!done) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()); }

        // Called with the arguments of Run. The text of the program goes to the output, and what is known of it to the errors.
        public static int Inside(string[] arguments)
        {
            var output = Console.OpenStandardOutput();
            using (var about = new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)))
                try
                {
                    // Nobody waits for the program once Perlia has closed. Its job, and so the program, ends with this process.
                    var input = Console.OpenStandardInput();
                    var ended = new Thread(() => { while (input.ReadByte() >= 0) { } Environment.Exit(1); }) { IsBackground = true };
                    ended.Start();
                    string stopped;
                    int code;
                    var clock = Stopwatch.StartNew();
                    Shut(arguments[1], arguments[2], arguments[3], int.Parse(arguments[4]), int.Parse(arguments[5]), arguments[6], output, out code, out stopped);
                    about.Write("code=" + code + "\nstopped=" + stopped + "\nseconds=" + clock.Elapsed.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture) + "\n");
                    return 0;
                }
                catch (Exception e)
                {
                    about.Write("problem=" + Regex.Replace(e.Message, @"\s+", " ").TrimEnd('.', ' ') + "\n");
                    return 1;
                }
        }

        static void Shut(string python, string work, string mode, int seconds, int mega, string language, Stream output, out int code, out string stopped)
        {
            const int AlreadyThere = unchecked((int)0x800700B7);
            IntPtr sid, descriptor, station, desktop, read, write;
            int made = CreateAppContainerProfile(Profile, "Perlia (Python)", "Python programs of Perlia", IntPtr.Zero, 0, out sid);
            if (made == AlreadyThere) made = DeriveAppContainerSidFromAppContainerName(Profile, out sid);
            Marshal.ThrowExceptionForHR(made);

            // A desktop of its own, where there is nothing to see, to type or to paste.
            var descriptorText = "D:(A;;GA;;;" + WindowsIdentity.GetCurrent().User + ")(A;;GA;;;" + new SecurityIdentifier(sid) + ")S:(ML;;NW;;;LW)";
            Check(ConvertStringSecurityDescriptorToSecurityDescriptor(descriptorText, 1, out descriptor, IntPtr.Zero));
            var own = new Security { Size = Marshal.SizeOf(typeof(Security)), Descriptor = descriptor };
            Check((station = CreateWindowStation(null, 0, 0x37F, ref own)) != IntPtr.Zero);
            var name = new StringBuilder(256);
            int needed;
            Check(GetUserObjectInformation(station, 2, name, 2 * name.Capacity, out needed));
            Check(SetProcessWindowStation(station));
            Check((desktop = CreateDesktop("python", IntPtr.Zero, IntPtr.Zero, 0, 0x100001FF, ref own)) != IntPtr.Zero);

            var shared = new Security { Size = Marshal.SizeOf(typeof(Security)), Inherit = 1 };
            Check(CreatePipe(out read, out write, ref shared, 0));
            Check(SetHandleInformation(read, 1, 0));
            var nothing = CreateFile("NUL", 0x80000000, 3, ref shared, 3, 0, IntPtr.Zero);

            const int Attributes = 4;
            var size = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, Attributes, 0, ref size);
            var list = Marshal.AllocHGlobal(size);
            Check(InitializeProcThreadAttributeList(list, Attributes, 0, ref size));
            Action<int, IntPtr, int> set = (attribute, value, length) => Check(UpdateProcThreadAttribute(list, 0, (IntPtr)attribute, value, (IntPtr)length, IntPtr.Zero, IntPtr.Zero));
            Func<object, IntPtr> put = value => { var at = Marshal.AllocHGlobal(Marshal.SizeOf(value)); Marshal.StructureToPtr(value, at, false); return at; };
            // The only right: reading some settings of Windows, without which Python does not start.
            IntPtr groups, sids;
            int groupCount, count;
            Check(DeriveCapabilitySidsFromName("registryRead", out groups, out groupCount, out sids, out count));
            var rights = put(new Right { Sid = Marshal.ReadIntPtr(sids), Attributes = 4 });
            set(0x20009, put(new Rights { Sid = sid, List = rights, Count = 1 }), Marshal.SizeOf(typeof(Rights)));  // the box
            set(0x2000F, put(1), 4);  // without what every application of the Store can see
            set(0x2000E, put(1), 4);  // without other programs
            var handles = Marshal.AllocHGlobal(2 * IntPtr.Size);
            Marshal.WriteIntPtr(handles, write);
            Marshal.WriteIntPtr(handles, IntPtr.Size, nothing);
            set(0x20002, handles, 2 * IntPtr.Size);  // and these two handles only

            string temporary = work + "\\.tmp";
            var environment = string.Join("\0",
                "LOCALAPPDATA=" + work, "MPLBACKEND=module://perlia", "MPLCONFIGDIR=" + (mode == "prepare" ? temporary : python) + "\\charts", "OMP_NUM_THREADS=4", "OPENBLAS_NUM_THREADS=4",
                "PATH=" + python, "PERLIA_LANGUAGE=" + language, "SystemRoot=" + Environment.GetEnvironmentVariable("SystemRoot"), "TEMP=" + temporary, "TMP=" + temporary, "USERPROFILE=" + work) + "\0\0";
            var start = new StartEx { List = list };
            start.Info.Size = Marshal.SizeOf(typeof(StartEx));
            start.Info.Desktop = name + "\\python";
            start.Info.Flags = 0x100;  // with these handles
            start.Info.Input = nothing;
            start.Info.Output = start.Info.Error = write;
            var line = new StringBuilder("\"" + python + "\\python.exe\" -I -B -X utf8 \"" + python + "\\perlia.py\"" + (mode == "prepare" ? " prepare" : ""));
            const uint Suspended = 4, Detached = 8, Unicode = 0x400, Extended = 0x80000;
            Started started;
            Check(CreateProcess(python + "\\python.exe", line, IntPtr.Zero, IntPtr.Zero, true, Suspended | Detached | Unicode | Extended, Marshal.StringToHGlobalUni(environment), work, ref start, out started));

            // It ends with this process, starts no other, cannot take all the memory, and lets the others work first.
            var limits = new Limits { Flags = 0x2000 | 0x400 | 0x200 | 0x100 | 0x20 | 0x8, ActiveProcesses = 1, Priority = 0x4000, ProcessMemory = (UIntPtr)((ulong)mega << 20), JobMemory = (UIntPtr)((ulong)mega << 20) };
            bool held = false;
            for (int i = 0; i < 2 && !held; i++)
            {
                var job = CreateJobObject(IntPtr.Zero, null);
                int all = 0xFF;  // no clipboard, no setting of Windows, no other desktop; refused when Perlia is itself in a job
                held = SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(typeof(Limits))) && (i == 1 || SetInformationJobObject(job, 4, ref all, 4)) && AssignProcessToJobObject(job, started.Process);
            }
            if (!held)
            {
                int error = Marshal.GetLastWin32Error();
                TerminateProcess(started.Process, 1);
                throw new System.ComponentModel.Win32Exception(error);
            }
            CloseHandle(write);
            ResumeThread(started.Thread);

            // The start of its text and the end, where the errors are.
            var first = new MemoryStream();
            var last = new byte[MostText];
            long total = 0;
            var reader = new Thread(() =>
            {
                var buffer = new byte[1 << 16];
                using (var pipe = new FileStream(new Microsoft.Win32.SafeHandles.SafeFileHandle(read, true), FileAccess.Read))
                    try
                    {
                        for (int n; (n = pipe.Read(buffer, 0, buffer.Length)) > 0; )
                            for (int i = 0; i < n; i++, Interlocked.Increment(ref total))
                                if (first.Length < MostText) first.WriteByte(buffer[i]); else last[(total - MostText) % MostText] = buffer[i];
                    }
                    catch (IOException) { }
            });
            reader.Start();
            stopped = "";
            var clock = Stopwatch.StartNew();
            while (WaitForSingleObject(started.Process, 30) != 0)
            {
                // The size of a file is not known before it is closed.
                Transfers transfers;
                long text = Interlocked.Read(ref total);
                stopped = clock.Elapsed.TotalSeconds > seconds ? "time" : text > FarTooMuch ? "text" : GetProcessIoCounters(started.Process, out transfers) && transfers.Written > (ulong)(MostWritten + text) ? "files" : "";
                if (stopped.Length == 0) continue;
                TerminateProcess(started.Process, 1);
                WaitForSingleObject(started.Process, 5000);
                break;
            }
            reader.Join(5000);
            GetExitCodeProcess(started.Process, out code);
            first.WriteTo(output);
            long rest = Math.Min(total - first.Length, MostText);
            if (total > first.Length + rest) output.Write(Encoding.ASCII.GetBytes("\n[...]\n"), 0, 7);
            for (long i = total - rest; i < total; i++) output.WriteByte(last[(i - MostText) % MostText]);
            output.Flush();
        }
    }

    // Python itself, in a folder of its own, that no other program uses.
    static class Python
    {
        const string Version = "3.14.11-1";  // the last number changes with the libraries and with what Python.py does in the box

        // From python.org and from the Python Package Index. These versions were tried together.
        static readonly ModelDownload.Item[] files = @"
https://www.python.org/ftp/python/3.14.11/python-3.14.11-embed-amd64.zip 12663205 52b9775fe08eb7344068fb2ea161482cd78fdccbbe921603271cd60aaaec5964
https://files.pythonhosted.org/packages/74/e2/494516771374b43060c1b778b371cba53d576abd3aee1275eecd73896e3b/numpy-2.5.5-cp314-cp314-win_amd64.whl 12710543 20145b11776d2f7570cd61351b156a51d3a341822282095baa819d87272bc710
https://files.pythonhosted.org/packages/73/b5/b576756829e1d28782e23486c42c1609add406a716daa4caff4b453efff6/pandas-3.1.2-cp314-cp314-win_amd64.whl 10813635 0849f0025cac1a7f08f0a30c1896893b20fdd2254941b1b62c34a95de0ac65a6
https://files.pythonhosted.org/packages/ea/61/4315ef0d63937fe56f451887b4a0be3b8e8b22cf1d92a8d157caac54570d/matplotlib-3.11.2-cp314-cp314-win_amd64.whl 9505972 ecea603dd2fbf8242fd31a305a8b12a4ece2de28096870c65fdd0d1e35b8d9a6
https://files.pythonhosted.org/packages/50/e2/7ad17747517e4c813dca78257d6bb593466f8231baf1384bc98d92745edb/pillow-13.0.0-cp314-cp314-win_amd64.whl 7281830 f7cbb7a64e7ec664775195e4f81923bc8a93d9451b963f844e59118f63147a7a
https://files.pythonhosted.org/packages/43/ef/3575cacafe63d7d78b639e815bb3637cd0a66c6365efc5aed636a92cdb12/fonttools-4.69.1-py3-none-any.whl 1301769 20e9dfac71694d9eeae48bb53c877bdf43b914794d69a769940728a1929cc835
https://files.pythonhosted.org/packages/9d/b5/36b52010264f40f35fcd469f62586c0d88753c16682f2e156c42347f884b/pypdf-7.2.0-py3-none-any.whl 428449 5edb9b033dd55cecead9303370e6854c1a3b979669bde1c46024cde0228405b1
https://files.pythonhosted.org/packages/0a/66/9a06c2227fedfd4919f0eaaa8b94377d9730882a7e4f95823c9a331ab5e1/tzdata-2026.6-py2.py3-none-any.whl 348210 0a10eec6e13ef16b627fabed9a5f2ba61a62b1c67f327305f4e7e412a70b4aec
https://files.pythonhosted.org/packages/c0/da/977ded879c29cbd04de313843e76868e6e13408a94ed6b987245dc7c8506/openpyxl-3.1.5-py2.py3-none-any.whl 250910 5282c12b107bffeef825f4617dc029afaf41d0ea60823bbb665ef3079dc79de2
https://files.pythonhosted.org/packages/15/41/3df8cc14bb572c8b447f9dfbc876703f0f2f2896058285b5c87a1d4a638d/contourpy-1.4.0-cp314-cp314-win_amd64.whl 240101 181bea01bc742734ae672fa00c717d855dd35e1f029536406538c52e7b0cd73d
https://files.pythonhosted.org/packages/ba/7b/5504f91c9c2733f693d7759e50ede5d27119d4da7e5836c46d3b5ff81d56/packaging-26.4-py3-none-any.whl 140049 81383611a09c1bc0b08b76e0fd5829d7c6824c65b27a6aee339da133f4233ea2
https://files.pythonhosted.org/packages/38/bb/d215ee7c73b61497b28a5503f9f53523f294fcc936762b7caf90e0c1c2b5/pyparsing-3.3.3-py3-none-any.whl 126420 ece8c00a69cf01b45d0b1dedabb469c90d8caf996d4fda40f147627a122849a4
https://files.pythonhosted.org/packages/2f/a9/52b89563d154433d79b51ed1eb4842bf7334cb2696891a7fe135618853d7/python_dateutil-4.0.0-py3-none-any.whl 92853 a5e246f79eb80475e691bf93862cead98decd8a498cf53ba0516fcdc0f50dc1c
https://files.pythonhosted.org/packages/4e/0e/49522e1ab5788cbaf63a26fbd3b851f9028616828c961b8a31b35cb96df8/kiwisolver-1.5.1-cp314-cp314-win_amd64.whl 72282 f4167e87b397f273dc2356fcf1eaf50a6bac51e6105f45103ef7129c8efb0255
https://files.pythonhosted.org/packages/c1/8b/5fe2cc11fee489817272089c4203e679c63b570a5aaeb18d852ae3cbba6a/et_xmlfile-2.0.0-py3-none-any.whl 18059 7a91720bc756843502c3b7504c77b8fe44217c85c537d85037f0f536151b2caa
https://files.pythonhosted.org/packages/e7/05/c19819d5e3d95294a6f5947fb9b9629efb316b96de511b418c53d245aae6/cycler-0.12.1-py3-none-any.whl 8321 85cef7cff222d8644161529808465972e51340599459b8ac3ccbac5a854e0d30".Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split(' ')).Select(p => new ModelDownload.Item
        {
            Folder = "download", Path = p[0].Substring(p[0].LastIndexOf('/') + 1), Address = p[0], Size = long.Parse(p[1]), Hash = p[2]
        }).ToArray();

        public static long Size { get { return files.Sum(f => f.Size); } }
        public const long Installed = 160L << 20;

        public static string Home(string place) { return Path.Combine(place, Version); }
        static string Archives(string place) { return Path.Combine(place, "download"); }
        static string Copies(string place) { return Path.Combine(place, "work"); }

        public static bool Ready(string place) { return File.Exists(Path.Combine(Home(place), "python.exe")); }
        public static bool Begun(string place) { return !Ready(place) && Directory.Exists(Archives(place)); }

        public static ModelDownload Download(string place) { return new ModelDownload(place, null, files); }

        // Puts what was downloaded in place. A minute at most.
        public static void Install(string place)
        {
            var fresh = Path.Combine(place, "new");
            try
            {
                Delete(fresh);
                Directory.CreateDirectory(fresh);
                Cage.Open(fresh, false);
                foreach (var file in files) Unpack(Path.Combine(Archives(place), file.Path), file.Path.EndsWith(".whl", StringComparison.Ordinal) ? Path.Combine(fresh, "site") : fresh);
                var paths = Directory.GetFiles(fresh, "python*._pth").Single();
                File.WriteAllText(paths, Path.GetFileNameWithoutExtension(paths) + ".zip\n.\nsite\n");
                using (var from = Assembly.GetExecutingAssembly().GetManifestResourceStream("Python.py"))
                using (var to = File.Create(Path.Combine(fresh, "perlia.py"))) from.CopyTo(to);
                Compile(fresh);
                using (var bench = new Bench(place))
                {
                    Directory.CreateDirectory(Path.Combine(bench.Place, ".tmp", "charts"));
                    var run = Cage.Run(fresh, bench.Place, "prepare", 180, 2048, CancellationToken.None);
                    if (run.Code != 0 || !run.Text.EndsWith("ready", StringComparison.Ordinal) || bench.Shown().Count != 1) throw new PythonProblem(Lang.T("l’essai a échoué. {0}", run.Text.Split('\n').Last()));
                    Directory.CreateDirectory(Path.Combine(fresh, "charts"));
                    foreach (var file in Directory.GetFiles(Path.Combine(bench.Place, ".tmp", "charts"))) File.Copy(file, Path.Combine(fresh, "charts", Path.GetFileName(file)));
                }
                // An antivirus may still be reading the new files.
                for (int i = 0; ; i++)
                    try { Directory.Move(fresh, Home(place)); break; }
                    catch (IOException) { if (i == 40) throw; Thread.Sleep(250); }
                foreach (var other in Directory.GetDirectories(place).Where(d => d != Home(place) && d != Copies(place))) Delete(other);  // the archives, and earlier versions
            }
            catch (InvalidDataException) { Delete(Archives(place)); throw new PythonProblem(Lang.T("un fichier téléchargé est abîmé")); }
            catch (IOException e) { throw new PythonProblem(e.Message.TrimEnd('.')); }
            catch (UnauthorizedAccessException e) { throw new PythonProblem(e.Message.TrimEnd('.')); }
            catch (System.ComponentModel.Win32Exception e) { throw new PythonProblem(e.Message.TrimEnd('.')); }
        }

        // Without the tests of the libraries, a sixth of their size.
        static void Unpack(string archive, string folder)
        {
            using (var file = File.OpenRead(archive))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
                foreach (var entry in zip.Entries)
                {
                    if (entry.FullName.EndsWith("/", StringComparison.Ordinal) || Regex.IsMatch(entry.FullName, @"(^|/)tests/|\.data/|(^|/)\.\.(/|$)|:|\\")) continue;
                    var path = Path.Combine(folder, entry.FullName.Replace('/', '\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    using (var from = entry.Open())
                    using (var to = File.Create(path)) from.CopyTo(to);
                }
        }

        // The programs cannot write in this folder. Without it, each of them would compile the libraries again, for seconds.
        // This runs outside the box: it reads the libraries but does not run them.
        static void Compile(string home)
        {
            var start = new ProcessStartInfo(Path.Combine(home, "python.exe"), "-I -m compileall -q -j 4 --invalidation-mode unchecked-hash site perlia.py") { WorkingDirectory = home, UseShellExecute = false, CreateNoWindow = true };
            using (var process = Process.Start(start))
                if (!process.WaitForExit(180000)) { process.Kill(); throw new PythonProblem(Lang.T("il ne répond plus")); }
        }

        // How a program opens a table, for the model that sees only its start. Null if it is not one.
        public static string Opening(string path, string text)
        {
            var name = "'" + Path.GetFileName(path).Replace("'", "\\'") + "'";
            if (Regex.IsMatch(path, @"\.xls[xm]$", RegexOptions.IgnoreCase)) return "pd.read_excel(" + name + ", sheet_name=None)";
            if (!Regex.IsMatch(path, @"\.(csv|tsv)$", RegexOptions.IgnoreCase)) return null;
            Encoding encoding;
            Documents.Decode(File.ReadAllBytes(path), out encoding);
            var first = text.Split(new[] { '\n' }, 2)[0];
            var mark = ";\t,|".OrderByDescending(c => first.Count(f => f == c)).First();
            bool comma = mark != ',' && Regex.IsMatch(text.Substring(0, Math.Min(text.Length, 20000)), @"(?<![\d,])\d+,\d+(?![\d,])");
            return "pd.read_csv(" + name + ", sep='" + (mark == '\t' ? "\\t" : mark.ToString()) + "'" + (comma ? ", decimal=','" : "") +
                   ", encoding='" + (encoding is UnicodeEncoding ? "utf-16" : encoding.CodePage == 1252 ? "cp1252" : encoding.WebName) + "')";
        }

        public static void Remove(string place)
        {
            foreach (var folder in Directory.Exists(place) ? Directory.GetDirectories(place) : new string[0]) Delete(folder);
            if (Directory.Exists(place) && !Directory.EnumerateFileSystemEntries(place).Any()) Directory.Delete(place);
            Cage.Forget();
        }

        // The copies that an earlier Perlia left, if it stopped in the middle of an answer.
        public static void Clean(string place)
        {
            try { Delete(Copies(place)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal static string NewCopies(string place) { return Path.Combine(Copies(place), Guid.NewGuid().ToString("N").Substring(0, 8)); }

        internal static void Delete(string folder)
        {
            if (!Directory.Exists(folder)) return;
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                if ((File.GetAttributes(file) & FileAttributes.ReadOnly) != 0) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(folder, true);
        }
    }

    // The folder where the programs of an answer work, with copies of the files that they may use. Paths have "/" between names.
    sealed class Bench : IDisposable
    {
        public struct Made
        {
            public string Path, From;  // From: the copy that it was, under another name
            public FileInfo File;
        }

        sealed class Copy
        {
            public string Path;
            public long Size;
            public DateTime Time;
            public bool Is(FileInfo file) { return file.Exists && file.Length == Size && file.LastWriteTimeUtc == Time; }
        }

        const string Own = ".tmp";
        public readonly string Place;
        readonly Dictionary<string, Copy> copies = new Dictionary<string, Copy>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public Bench(string place)
        {
            Place = Python.NewCopies(place);
            Directory.CreateDirectory(Place);
            Cage.Open(Place, true);
            Directory.CreateDirectory(Path.Combine(Place, Own));
        }

        string Full(string path) { return Path.Combine(Place, path.Replace('/', '\\')); }

        // Brings the copies up to date. With "only", what is not among the files goes away. Returns those that could not be copied.
        public List<string> Lend(IEnumerable<KeyValuePair<string, string>> files, bool only, CancellationToken cancel)
        {
            var lent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var missed = new List<string>();
            foreach (var file in files)
            {
                cancel.ThrowIfCancellationRequested();
                if (!lent.Add(file.Key)) continue;
                try
                {
                    FileInfo from = new FileInfo(file.Value), to = new FileInfo(Full(file.Key));
                    Copy copy;
                    if (copies.TryGetValue(file.Key, out copy) && copy.Is(from) && copy.Is(to)) continue;
                    copies.Remove(file.Key);
                    to.Directory.Create();
                    using (var read = new FileStream(from.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var write = to.Create()) read.CopyTo(write);
                    to.CreationTimeUtc = from.CreationTimeUtc;
                    to.LastWriteTimeUtc = from.LastWriteTimeUtc;
                    sources[file.Key] = from.FullName;
                    Know(file.Key);
                }
                catch (IOException) { missed.Add(file.Key); }
                catch (UnauthorizedAccessException) { missed.Add(file.Key); }
            }
            if (!only) return missed;
            foreach (var other in Files().Where(f => !lent.Contains(f.Key))) { other.Value.IsReadOnly = false; other.Value.Delete(); }
            foreach (var path in copies.Keys.Where(k => !lent.Contains(k)).ToList()) copies.Remove(path);
            return missed;
        }

        // Takes a file as it is now for known.
        public void Know(string path)
        {
            var file = new FileInfo(Full(path));
            copies[path] = new Copy { Path = path, Size = file.Length, Time = file.LastWriteTimeUtc };
        }

        // Whether the file that was copied is still the same.
        public bool Same(string path)
        {
            Copy copy;
            return copies.TryGetValue(path, out copy) && copy.Is(new FileInfo(sources[path]));
        }

        public PythonRun Run(string home, string program, int seconds, int mega, CancellationToken cancel)
        {
            Directory.CreateDirectory(Full(Own));
            File.WriteAllText(Full(Own + "/program.py"), program, new UTF8Encoding(false));
            return Cage.Run(home, Place, "run", seconds, mega, cancel);
        }

        // The same outside of the box, in "folder" or among the copies. Python.py comes from this Perlia: the one next to Python may be older.
        public PythonRun RunFree(string home, string program, string folder, bool harmless, int seconds, CancellationToken cancel)
        {
            Directory.CreateDirectory(Full(Own));
            File.WriteAllText(Full(Own + "/program.py"), program, new UTF8Encoding(false));
            using (var from = Assembly.GetExecutingAssembly().GetManifestResourceStream("Python.py"))
            using (var to = File.Create(Full(Own + "/perlia.py"))) from.CopyTo(to);
            var settings = new Dictionary<string, string> { { "PERLIA_OWN", Full(Own) }, { "PERLIA_LANGUAGE", Lang.Code }, { "MPLBACKEND", "module://perlia" }, { "MPLCONFIGDIR", Path.Combine(home, "charts") } };
            if (harmless) settings["PERLIA_ALONE"] = "1";
            return new Running(Path.Combine(home, "python.exe"), "-I -B -X utf8 \"" + Full(Own + "/perlia.py") + "\"", folder ?? Place, settings).Wait(seconds, cancel);
        }

        // Without following a link out of the folder, although a program of the box cannot make one.
        Dictionary<string, FileInfo> Files()
        {
            var found = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
            var folders = new Queue<DirectoryInfo>(new[] { new DirectoryInfo(Place) });
            while (folders.Count > 0)
                foreach (var each in folders.Dequeue().EnumerateFileSystemInfos())
                {
                    if ((each.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    var path = each.FullName.Substring(Place.Length + 1).Replace('\\', '/');
                    if (each is FileInfo) found[path] = (FileInfo)each;
                    else if (path != Own && each.Name != "__pycache__") folders.Enqueue((DirectoryInfo)each);
                }
            return found;
        }

        // What the last program made, changed or renamed. "gone" gets the copies that it deleted.
        public List<Made> Look(List<string> gone)
        {
            var files = Files();
            gone.AddRange(copies.Keys.Where(path => !files.ContainsKey(path)));
            var made = new List<Made>();
            foreach (var file in files.OrderBy(f => f.Key, StringComparer.CurrentCultureIgnoreCase))
            {
                Copy copy;
                if (copies.TryGetValue(file.Key, out copy))
                {
                    if (!copy.Is(file.Value)) made.Add(new Made { Path = copy.Path, File = file.Value });
                    else if (copy.Path != file.Key) made.Add(new Made { Path = file.Key, From = copy.Path, File = file.Value });  // other capitals
                    continue;
                }
                var from = gone.FirstOrDefault(path => copies[path].Size == file.Value.Length && Alike(sources[path], file.Value.FullName));
                if (from != null) gone.Remove(from);
                made.Add(new Made { Path = file.Key, From = from, File = file.Value });
            }
            return made;
        }

        static bool Alike(string one, string other)
        {
            const int Piece = 1 << 16;
            byte[] a = new byte[Piece], b = new byte[Piece];
            try
            {
                using (var first = new FileStream(one, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var second = File.OpenRead(other))
                    for (int n; ; )
                    {
                        n = Fill(first, a);
                        if (n != Fill(second, b)) return false;
                        for (int i = 0; i < n; i++) if (a[i] != b[i]) return false;
                        if (n < Piece) return true;
                    }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        static int Fill(Stream file, byte[] buffer)
        {
            int at = 0, n;
            while (at < buffer.Length && (n = file.Read(buffer, at, buffer.Length - at)) > 0) at += n;
            return at;
        }

        // The charts that the last program showed, with their titles. Each is given once.
        public List<KeyValuePair<string, byte[]>> Shown()
        {
            var folder = Full(Own + "/shown");
            var shown = new List<KeyValuePair<string, byte[]>>();
            if (!Directory.Exists(folder)) return shown;
            foreach (var picture in Directory.GetFiles(folder, "*.png").OrderBy(f => f, StringComparer.Ordinal))
            {
                var title = Path.ChangeExtension(picture, ".txt");
                shown.Add(new KeyValuePair<string, byte[]>(File.Exists(title) ? Regex.Replace(File.ReadAllText(title), @"\s+", " ").Trim() : "", File.ReadAllBytes(picture)));
            }
            Directory.Delete(folder, true);
            return shown;
        }

        public void Dispose()
        {
            // A program that was just stopped may still hold a file for an instant.
            for (int i = 0; i < 10; i++)
                try { Python.Delete(Place); return; }
                catch (IOException) { Thread.Sleep(200); }
                catch (UnauthorizedAccessException) { Thread.Sleep(200); }
        }
    }

    // ---- In the window ----

    sealed partial class Launcher
    {
        const int PythonSeconds = 120;
        const int MostMade = 20;           // files given to the user after one program, outside of a folder
        const int LongTable = 3000, TableStart = 1500;  // tokens
        const int Few = 8;                 // changes shown one by one
        const long MostLent = 500L << 20;  // bytes of the working folder copied for a program
        const int MostLentFiles = 3000;

        TextBlock pythonNote;
        Button pythonButton;
        bool pythonOn = true, pythonInstalling;
        string pythonProblem;          // why it is not there
        ModelDownload pythonDownload;  // null when none is in progress
        Bench bench;                   // of the answer being written, null before its first program
        readonly System.Windows.Threading.DispatcherTimer pythonTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };

        static string PythonPlace { get { return DataFile("python"); } }

        // Whether the model can run programs now.
        bool Computes { get { return pythonOn && pythonDownload == null && !pythonInstalling && Python.Ready(PythonPlace); } }

        const string PythonTool =
            "[{'type':'function','function':{'name':'run_python','description':'Run a Python 3.14 program in a closed box on this computer, and return what it prints. It has the standard library, numpy, pandas, matplotlib, Pillow, openpyxl and pypdf, " +
            "but no Internet, no other program and no keyboard input, and 2 minutes at most. It starts in a folder with copies of the files of the user: use relative paths. In a European CSV file, expect sep=;, decimal=, and encoding=cp1252. In a chart by month, quarter or year, put the names of the periods on the axis as text, never as dates: a date at the end of a month is drawn under the next month. Leave out the periods without data instead of drawing zeros. Write a workbook with reset_index() then to_excel(index=False), so that every column has its header and a total sits under the names.'," +
            "'parameters':{'type':'object','properties':{'code':{'type':'string','description':'The whole program. Print what you need to know: only that comes back. When you print only the first rows or the best ones, also print how many there are in all, ties included.'}," +
            "'files':{'type':'array','items':{'type':'string'},'description':'Only when the working folder is too large to be copied whole: the files and subfolders that the program needs, such as sales.csv or photos/*.jpg.'}},'required':['code']}}}]";

        void WirePython()
        {
            pythonNote = Find<TextBlock>("PythonNote");
            pythonButton = Find<Button>("PythonButton");
            pythonTimer.Tick += (s, e) => ShowPython();
            pythonButton.Click += (s, e) =>
            {
                if (pythonDownload != null) pythonDownload.Stop();
                else if (Python.Ready(PythonPlace)) RemovePython();
                else if (Python.Begun(PythonPlace) || MessageBox.Show(window,
                    Lang.T("Activer les calculs avec Python ?\n\nLe modèle écrit alors de petits programmes au lieu de calculer de tête : il sait ainsi analyser un tableau, tracer un graphique ou traiter beaucoup de fichiers. Il faut d’abord télécharger Python et ses outils, une seule fois : {0}, depuis python.org et pypi.org.\n\n" +
                           "Ces programmes tournent sur ce PC avec les mêmes droits que vous. Perlia vous les montre et attend votre accord avant de les lancer, sauf pour un simple calcul. Vous pouvez aussi les garder dans une boîte fermée, dans Réglages, « Programmes ».", ModelDownload.Size(Python.Size)),
                    "Perlia", MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK) DownloadPython();
            };
            Task.Run(() => Python.Clean(PythonPlace));
            ShowPython();
        }

        void RemovePython()
        {
            if (answering != null) return;
            if (MessageBox.Show(window, Lang.T("Supprimer Python ? Il faudra le télécharger à nouveau pour les calculs. Les résultats de vos discussions restent."), "Perlia", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            try { Python.Remove(PythonPlace); }
            catch (IOException problem) { MessageBox.Show(window, problem.Message, "Perlia", MessageBoxButton.OK, MessageBoxImage.Warning); }
            catch (UnauthorizedAccessException problem) { MessageBox.Show(window, problem.Message, "Perlia", MessageBoxButton.OK, MessageBoxImage.Warning); }
            ShowPython();
            ReadAheadSoon();
        }

        async void DownloadPython()
        {
            var started = pythonDownload = Python.Download(PythonPlace);
            pythonProblem = null;
            pythonTimer.Start();
            ShowPython();
            bool got = false;
            try
            {
                await started.Run();
                got = true;
            }
            catch (OperationCanceledException) { }
            catch (DownloadProblem stop) { pythonProblem = Lang.T("Le téléchargement s’est arrêté : {0}.", stop.Message); }
            pythonDownload = null;
            pythonTimer.Stop();
            if (closing) return;
            if (got)
            {
                pythonInstalling = true;
                ShowPython();
                try { await Task.Run(() => Python.Install(PythonPlace)); }
                catch (PythonProblem problem) { pythonProblem = Lang.T("Python n’a pas pu être installé : {0}.", problem.Message); }
                pythonInstalling = false;
                if (closing) return;
                pythonOn = true;
            }
            if (pythonProblem != null) Log("> " + pythonProblem);
            ShowPython();
            ShowBackstageSoon();
            ReadAheadSoon();  // the rules have changed
            if (got) CallUser(pythonProblem ?? Lang.T("Python est prêt."));
        }

        void ShowPython()
        {
            var now = pythonDownload;
            bool ready = now == null && !pythonInstalling && Python.Ready(PythonPlace), begun = now == null && Python.Begun(PythonPlace);
            pythonNote.Text = now != null ? Lang.T("Téléchargement : {0} %.", ((int)(100.0 * now.Done / now.Total)).ToString(Lang.Culture)) + (now.Trouble != null ? " " + Lang.T("Rien n’arrive pour l’instant : {0}. Perlia réessaie tout seul.", now.Trouble) : "")
                            : pythonInstalling ? Lang.T("Installation… C’est l’affaire d’une minute au plus.")
                            : pythonProblem != null ? pythonProblem
                            : ready ? Lang.T("Prêt. Demandez un calcul, un graphique ou un travail sur beaucoup de fichiers. Python occupe {0} sur ce PC.", ModelDownload.Size(Python.Installed))
                            : begun ? Lang.T("Téléchargement en pause. Il reprendra où il en était.")
                                    : Lang.T("Le modèle écrit un petit programme et le lance, au lieu de calculer de tête. Il sait ainsi analyser un tableau, tracer un graphique ou traiter beaucoup de fichiers. Il faut télécharger {0}, une seule fois.", ModelDownload.Size(Python.Size));
            pythonButton.IsEnabled = !pythonInstalling;
            Find<TextBlock>("RunNote").Text = unguarded ? Lang.T("Le modèle sans barrière est choisi : ses programmes tournent dans la boîte fermée.")
                                            : Runs ? Lang.T("Avec les mêmes droits que vous et Internet. Perlia montre chaque programme et attend votre accord avant de le lancer, sauf un simple calcul. Une erreur peut effacer des fichiers : lisez avant d’accepter.")
                                                   : Lang.T("Sans Internet et sur des copies : rien ne change dans vos dossiers sans votre accord. Ni commandes, ni PHP, ni Node.");
            runBox.IsEnabled = !unguarded;
            pythonButton.Content = now != null ? Lang.T("Arrêter") : pythonInstalling ? Lang.T("Installation…") : ready ? Lang.T("Supprimer Python") : begun ? Lang.T("Reprendre") : Lang.T("Télécharger");
            System.Windows.Automation.AutomationProperties.SetName(pythonButton, Lang.T("Calculs avec Python") + " : " + pythonButton.Content);
        }

        void ClosePython() { if (pythonDownload != null) pythonDownload.Stop(); }

        // What the model is told about programs.
        string PythonRules(string folder)
        {
            if (!Computes) return Lang.T("Si on te demande un long calcul, l’analyse d’un gros tableau ou un travail sur beaucoup de fichiers, dis que Perlia sait le faire avec Python, à télécharger dans Réglages, « Programmes ». Sinon, n’en parle pas.");
            return Lang.T("Tu peux lancer un programme Python avec run_python. Sers-t’en dès qu’il faut calculer, même un seul nombre, compter, même des lettres, comparer des dates, analyser des données, tracer un graphique ou traiter des fichiers. Ne donne jamais un résultat calculé de tête : il serait souvent faux. Pour le reste, réponds directement. " +
                          "Si le programme échoue, corrige-le et relance-le. Pour montrer un graphique à l’utilisateur, trace-le avec matplotlib, dans ses couleurs et sa taille par défaut, et finis par plt.show(). N’utilise pas de SVG pour cela. " +
                          "Donne ensuite le résultat en langage simple, sans recopier le programme ni en parler, sauf si on te le demande. N’affirme que ce que le programme a montré : d’une liste coupée, ne déduis aucun nombre. Écris les formules en texte simple, sans LaTeX.") + " " +
                   (folder != null && Runs ? Lang.T("Le programme démarre dans le dossier de travail lui-même, sans copie : ce qu’il y écrit, change ou efface l’est pour de bon. L’utilisateur voit le programme et l’autorise avant qu’il démarre : appelle donc directement l’outil. N’efface et n’écrase rien sans qu’on te l’ait demandé.")
                  : folder == null ? Lang.T("Les documents joints à la discussion sont dans le dossier où le programme démarre, entiers et sous leur nom. Il n’y a rien d’autre : pour travailler sur des fichiers du PC, l’utilisateur doit les joindre avec le bouton « Document », ou ouvrir leur dossier avec le bouton « Dossier ». S’ils manquent, dis-le-lui sans lancer de programme. Un fichier que le programme écrit est proposé à l’utilisateur, qui peut l’enregistrer où il veut.")
                                   : Lang.T("Le programme démarre dans une copie du dossier de travail. Ce qu’il y crée, change ou renomme est ensuite proposé à l’utilisateur, qui l’autorise ou le refuse. C’est le bon moyen pour beaucoup de fichiers à la fois, pour une image ou un PDF, et pour essayer un programme. Il ne peut rien supprimer."));
        }

        // The files of a discussion that a program can use, by name: the documents of its questions, and what earlier programs made.
        static List<KeyValuePair<string, string>> Supplies(Chat chat, List<object> done)
        {
            var found = new List<KeyValuePair<string, string>>();
            Action<string, string, bool> add = (name, path, instead) =>
            {
                name = Regex.Replace(name, @"[\x00-\x1F""<>|:*?/\\]+", " ").Trim(' ', '.');
                if (name.Length == 0 || found.Any(f => f.Value == path) || !File.Exists(path)) return;
                if (instead) found.RemoveAll(f => f.Key.Equals(name, StringComparison.OrdinalIgnoreCase));
                var free = name;
                for (int i = 2; found.Any(f => f.Key.Equals(free, StringComparison.OrdinalIgnoreCase)); i++) free = Path.GetFileNameWithoutExtension(name) + " (" + i + ")" + Path.GetExtension(name);
                found.Add(new KeyValuePair<string, string>(free, path));
            };
            Action<object> made = step => { if (Get(step, "name") is string && KeptFile(chat, step) != null) add((string)Get(step, "name"), KeptFile(chat, step), true); };
            foreach (var message in chat.Messages)
            {
                foreach (var file in Files(message))
                {
                    var path = Get(file, "path") as string;
                    // A picture is kept with the discussion, perhaps smaller.
                    if ((path == null || !File.Exists(path)) && PhotoOf(chat, file) != null) path = Path.Combine(Pictures(chat), (string)Get(file, "image"));
                    if (path != null) add((string)Get(file, "name"), path, false);
                }
                foreach (var step in Work(message)) made(step);
            }
            foreach (var step in done) made(step);
            return found;
        }

        // Keeps a file that a program made with the discussion, and returns its name there.
        static string KeepFile(Chat chat, FileInfo file)
        {
            if (chat.Id == null) chat.Id = NewId();
            Directory.CreateDirectory(Pictures(chat));
            var name = Guid.NewGuid().ToString("N") + ".bin";
            file.CopyTo(Path.Combine(Pictures(chat), name)).IsReadOnly = false;
            return name;
        }

        // Where a file or a picture of a step is. Null if there is none.
        static string KeptFile(Chat chat, object step)
        {
            var name = Get(step, "file") as string ?? Get(step, "image") as string;
            return name != null && Regex.IsMatch(name, @"^[0-9a-f]+\.(bin|png|jpg)$") ? Path.Combine(Pictures(chat), name) : null;
        }

        // Carries out a call of the model and returns what to tell it.
        async Task<string> Compute(Chat chat, Workspace work, object arguments, Panel trail, List<object> done, int room, Action<string> wait, CancellationToken cancel)
        {
            var program = Regex.Replace((Get(arguments, "code") as string ?? "").Replace("\r\n", "\n"), @"^\s*```\w*\n|\n```\s*$", "");
            if (program.Trim().Length == 0) return Lang.T("Donne le programme entier dans « code ».");
            bool unbound = Runs;
            var named = (Get(arguments, "files") as IList ?? new object[0]).OfType<string>().Where(f => f.Trim().Length > 0).ToList();
            bool harmless = unbound && Harmless(program);
            if (unbound && !harmless && !await Agree(chat, trail, done, Lang.T("Le modèle demande votre accord pour lancer un programme Python"), program, Get(arguments, "purpose"), work == null ? null : work.Root, false, RiskyProgram.IsMatch(program), wait, cancel)) return RunRefused;
            Record(chat, unbound ? "run" : "python");
            wait(Lang.T("Programme Python en cours…"));
            var supplies = Supplies(chat, done);
            var told = new StringBuilder();
            long free;
            ModelDownload.Memory(out free);
            int memory = (int)Math.Max(512, Math.Min(2048, (free >> 20) * 2 / 3));
            PythonRun run;
            var gone = new List<string>();
            List<Bench.Made> made;
            List<KeyValuePair<string, byte[]>> shown;
            Snapshot before = null;
            Trace trace = null;
            var clock = new Stopwatch();
            int limit = unbound && !harmless ? RunSeconds : PythonSeconds;
            try
            {
                var running = Task.Run(() =>
                {
                    int online = 0;
                    var files = supplies;
                    if (bench == null) bench = new Bench(PythonPlace);
                    if (unbound && work != null)
                    {
                        if (!harmless) before = Remind(chat, work.Root, wait, cancel);
                        clock.Start();
                        try { return bench.RunFree(Python.Home(PythonPlace), program, work.Root, harmless, limit, cancel); }
                        finally { trace = Traced(chat, work.Root, before); }  // even if the user has stopped it
                    }
                    clock.Start();
                    if (work != null)
                    {
                        var own = work.Choose(named, MostLent, MostLentFiles, out online, cancel);
                        files = own.Concat(supplies.Where(s => !own.Any(o => o.Key.Equals(s.Key, StringComparison.OrdinalIgnoreCase)))).ToList();
                    }
                    var missed = bench.Lend(files, work != null, cancel);
                    var result = unbound ? bench.RunFree(Python.Home(PythonPlace), program, null, harmless, limit, cancel) : bench.Run(Python.Home(PythonPlace), program, limit, memory, cancel);
                    if (missed.Count > 0) told.Append(Lang.T("(Fichiers qui n’ont pas pu être copiés, peut-être ouverts dans un autre programme : {0})", Listed(missed))).Append('\n');
                    if (online > 0) told.Append(Lang.T("(Fichiers gardés en ligne par OneDrive, non copiés : {0}. Nomme dans « files » ceux dont tu as besoin.)", online)).Append('\n');
                    if (result.Code != 0 && files.Count > 0) told.Append(Lang.T("(Fichiers à la disposition du programme : {0})", Listed(files.Select(f => f.Key).ToList()))).Append('\n');
                    return result;
                });
                while (await Task.WhenAny(running, Task.Delay(1000)) != running) if (clock.IsRunning) wait(Lang.T("Programme Python en cours… ({0} s)", (int)clock.Elapsed.TotalSeconds));
                if (running.IsCanceled || running.IsFaulted) TellChanges(chat, work == null ? null : work.Root, trace, trail, done, told);
                run = await running;
                shown = await Task.Run(() => bench.Shown());
                made = unbound && work != null ? new List<Bench.Made>() : await Task.Run(() => bench.Look(gone));
            }
            catch (PythonProblem problem)
            {
                cancel.ThrowIfCancellationRequested();
                Log("> " + Lang.T("Python n’a pas pu être lancé : {0}.", problem.Message));
                AddStep(trail, Lang.T("Python n’a pas pu être lancé : {0}.", problem.Message));
                return Lang.T("Échec : {0}. N’insiste pas : dis-le à l’utilisateur.", problem.Message);
            }
            catch (FileProblem problem) { return Lang.T("Échec : {0}.", problem.Message); }  // the model may name other files
            catch (System.ComponentModel.Win32Exception problem) { return Lang.T("Échec : {0}.", problem.Message.TrimEnd('.')); }
            catch (IOException problem) { return Lang.T("Échec : {0}.", problem.Message.TrimEnd('.')); }
            catch (UnauthorizedAccessException problem) { return Lang.T("Échec : {0}.", problem.Message.TrimEnd('.')); }

            bool follow = chat == current && AtEnd();
            var fault = run.Stopped == "time" ? Lang.T("arrêté : il durait plus de {0} secondes", limit) : run.Stopped == "text" ? Lang.T("arrêté : il écrivait sans fin")
                      : run.Stopped == "files" ? Lang.T("arrêté : ses fichiers étaient trop gros") : run.Code != 0 ? Lang.T("erreur") : null;
            var step = new Dictionary<string, object>
            {
                { "shown", fault == null ? Lang.T("Programme Python lancé ({0} s)", run.Seconds.ToString(run.Seconds < 10 ? "0.0" : "0", Lang.Culture)) : Lang.T("Programme Python lancé ({0})", fault) },
                { "code", Cut(program, 20000) }, { "output", Middle(run.Text, 6000) }
            };
            if (fault != null) step["failed"] = true;
            done.Add(step);
            AddWork(chat, trail, step);
            var text = Middle(run.Text, Math.Max(1000, Math.Min(16000, room / 3)));
            told.Insert(0, (text.Length > 0 ? text : Lang.T("(Le programme n’a rien écrit.)")) + "\n");
            if (run.Stopped.Length > 0) told.Append(Lang.T("(Programme {0}.)", fault)).Append('\n');

            foreach (var chart in shown)
            {
                var name = chart.Key.Length > 0 ? Lang.T("Graphique : {0}", Cut(chart.Key, 120)) : Lang.T("Graphique");
                var picture = new Dictionary<string, object> { { "shown", name }, { "image", Keep(chat, chart.Value) } };
                done.Add(picture);
                AddWork(chat, trail, picture);
            }
            if (shown.Count > 0) told.Append(Lang.T("(Images montrées à l’utilisateur au-dessus de ta réponse : {0}. Tu ne les vois pas.)", shown.Count)).Append('\n');
            if (unbound && work != null)
            {
                work.Clear();
                TellChanges(chat, work.Root, trace, trail, done, told);
            }
            else if (work != null) await Offer(chat, work, made, gone, trail, done, told, wait, cancel);
            else Give(chat, made, trail, done, told);
            if (follow) chatScroll.ScrollToEnd();
            return told.ToString().TrimEnd();
        }

        // The start and the end of a text that is too long: an error is at the end.
        static string Middle(string text, int most)
        {
            return text.Length <= most ? text : text.Substring(0, most * 3 / 5) + "\n" + Lang.T("[… {0} caractères de moins …]", text.Length - most) + "\n" + text.Substring(text.Length - most * 2 / 5);
        }

        // Names in a line, the first ones only.
        static string Listed(IList<string> names) { return string.Join(", ", names.Take(30)) + (names.Count > 30 ? Lang.T(" et {0} autres", names.Count - 30) : ""); }

        // Without a working folder, the files that a program made stay with the discussion, where the user can save them elsewhere.
        void Give(Chat chat, List<Bench.Made> made, Panel trail, List<object> done, StringBuilder told)
        {
            var given = new List<string>();
            foreach (var file in made.Take(MostMade))
            {
                var name = Path.GetFileName(file.Path);
                var step = new Dictionary<string, object> { { "shown", Lang.T("Fichier créé : {0}", name) }, { "name", name } };
                try
                {
                    if (Regex.IsMatch(name, @"\.(png|jpe?g)$", RegexOptions.IgnoreCase) && file.File.Length > 0 && file.File.Length < 20 << 20) step["image"] = Keep(chat, File.ReadAllBytes(file.File.FullName));
                    else
                    {
                        step["file"] = KeepFile(chat, file.File);
                        step["size"] = Workspace.Size(file.File.Length);
                    }
                    bench.Know(file.Path);
                }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                done.Add(step);
                AddWork(chat, trail, step);
                given.Add(name);
            }
            if (given.Count > 0) told.Append(Lang.T("(Fichiers montrés à l’utilisateur, qui peut les enregistrer : {0})", string.Join(", ", given))).Append('\n');
            if (made.Count > MostMade) told.Append(Lang.T("(Il y en a trop : {0} fichiers de plus ne sont pas montrés. Regroupe-les dans un fichier .zip.)", made.Count - MostMade)).Append('\n');
        }

        // What a program made in the copy of the working folder is a set of changes like any other, that the user accepts or not.
        async Task Offer(Chat chat, Workspace work, List<Bench.Made> made, List<string> gone, Panel trail, List<object> done, StringBuilder told, Action<string> wait, CancellationToken cancel)
        {
            if (made.Count > MostLentFiles)
            {
                told.Append(Lang.T("(Le programme a fait {0} fichiers, c’est trop : rien n’est proposé à l’utilisateur. Le plus possible : {1}.)", made.Count, MostLentFiles)).Append('\n');
                return;
            }
            var changes = new List<Change>();
            var refused = new List<string>();
            await Task.Run(() =>
            {
                foreach (var file in made)
                    try
                    {
                        var change = file.From != null ? work.Move(file.From, file.Path) : work.Put(file.Path, file.File, bench.Same);
                        if (change != null) changes.Add(change);
                    }
                    catch (FileProblem problem) { refused.Add(file.Path + " : " + problem.Message); }
            });
            if (refused.Count > 0) told.Append(Lang.T("(Changements impossibles : {0})", Listed(refused))).Append('\n');
            if (gone.Count > 0) told.Append(Lang.T("(Le programme a supprimé ces fichiers de sa copie, mais ils restent dans le dossier : {0})", Listed(gone))).Append('\n');
            if (changes.Count == 0) return;
            wait(Lang.T("En attente de votre accord…"));
            var results = await Settle(work, changes, chat, trail, done, cancel, true);
            foreach (var same in results.Select((r, i) => new { Result = r, Path = changes[i].To ?? changes[i].Path }).GroupBy(r => r.Result))
                told.Append(Listed(same.Select(r => r.Path).ToList())).Append(" : ").Append(same.Key).Append('\n');
        }

        // The program that the model wrote and what it printed, below its line when the user wants to see them.
        void AddProgram(Chat chat, Panel trail, Dictionary<string, object> step)
        {
            var line = new WrapPanel();
            AddStep(line, (string)step["shown"]);
            var details = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 10) };
            var board = Get(step, "board") as string;
            bool command = Equals(Get(step, "command"), true) || board == "talk" || board == "firmware";
            var see = AddAction(line, command ? Lang.T("Voir le détail") : Lang.T("Voir le programme"), board == "talk" ? Lang.T("Voir ce que la carte a écrit") : board != null ? Lang.T("Voir le programme et ce que la carte a écrit")
                                    : command ? Lang.T("Voir la commande et ce qu’elle a écrit") : Lang.T("Voir le programme Python et ce qu’il a écrit"));
            see.Style = (Style)window.FindResource("Quiet");  // it works during the answer too
            see.Padding = new Thickness(8, 0, 8, 2);
            see.Margin = new Thickness(4, 0, 0, 6);
            Func<string, List<DiffLine>> lines = text => text.TrimEnd().Split('\n').Select(t => new DiffLine { Mark = ' ', Text = t }).ToList();
            see.Click += (s, e) =>
            {
                bool open = details.Visibility == Visibility.Visible;
                details.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
                see.Content = command ? (open ? Lang.T("Voir le détail") : Lang.T("Cacher le détail")) : open ? Lang.T("Voir le programme") : Lang.T("Cacher le programme");
                if (details.Children.Count > 0) return;
                if (((string)step["code"]).Length > 0) details.Children.Add(Excerpt(lines((string)step["code"]), true));
                var output = Get(step, "output") as string ?? "";
                if (output.Length == 0 && board != "talk") return;
                var title = Hint(board == null ? Lang.T("Ce qu’il a écrit") : output.Length == 0 ? Lang.T("La carte n’a rien écrit.") : step.ContainsKey("failed") ? Lang.T("Ce qui s’est passé") : Lang.T("Ce que la carte a écrit"));
                title.Margin = new Thickness(0, 10, 0, 0);
                details.Children.Add(title);
                if (output.Length > 0) details.Children.Add(Excerpt(lines(output), true));
            };
            if (Get(step, "served") is string) AddStop(line, (string)Get(step, "served"));
            trail.Children.Add(line);
            if (Get(step, "place") is string && !step.ContainsKey("failed")) AddLive(line, (string)step["place"]);
            if (board != null) AddFormer(chat, line, trail, step);
            trail.Children.Add(details);
        }

        // A file that a program made, with a button to save it.
        void AddMade(Chat chat, Panel trail, Dictionary<string, object> step)
        {
            var name = Get(step, "name") as string ?? "";
            var path = KeptFile(chat, step);
            if (path == null || !File.Exists(path)) { AddStep(trail, (string)step["shown"] + " " + Lang.T("(Ce fichier n’est plus sur ce PC.)")); return; }
            var line = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            line.Children.Add(FileLabel(name, Get(step, "size") as string ?? "", null));
            var save = AddAction(line, Lang.T("Enregistrer"), Lang.T("Enregistrer {0}", name));
            save.Margin = new Thickness(0, 0, 0, 6);
            save.Click += (s, e) => Export(save, chat, Path.GetExtension(name), () => File.ReadAllBytes(path), Path.GetFileNameWithoutExtension(name));
            trail.Children.Add(line);
            if (!Workspace.CanRun(name)) return;
            trail.Children.Add(Hint(Lang.T("Attention : ouvrir ce type de fichier peut lancer un programme. N’acceptez que si vous comprenez ce qu’il fait."), "Warn"));
        }

        // The steps of an answer. The many changes of one program take a single line.
        void AddWorks(Chat chat, Panel trail, IEnumerable<Dictionary<string, object>> steps)
        {
            foreach (var group in steps.GroupBy(step => Get(step, "batch") ?? step))
                if (group.Key is int) AddBatch(chat, trail, group.ToList());
                else AddWork(chat, trail, group.First());
        }

        void AddBatch(Chat chat, Panel trail, List<Dictionary<string, object>> steps)
        {
            int undone = steps.Count(step => step.ContainsKey("undone")), made = steps.Count(step => Get(step, "kind") is string) - undone, others = steps.Count - made - undone;
            var parts = new[] { made > 0 ? Lang.T("{0} changements faits", made) : "", undone > 0 ? Lang.T("{0} annulés", undone) : "", others > 0 ? Lang.T("{0} refusés ou impossibles", others) : "" };
            var line = new WrapPanel();
            AddStep(line, Joined(parts));
            var details = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(16, 0, 0, 8) };
            var see = AddAction(line, Lang.T("Voir la liste"), Lang.T("Voir la liste des changements"));
            see.Style = (Style)window.FindResource("Quiet");  // it works during the answer too
            see.Padding = new Thickness(8, 0, 8, 2);
            see.Margin = new Thickness(4, 0, 0, 6);
            see.Click += (s, e) =>
            {
                bool open = details.Visibility == Visibility.Visible;
                details.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
                see.Content = open ? Lang.T("Voir la liste") : Lang.T("Cacher la liste");
                if (details.Children.Count == 0) foreach (var step in steps.Take(300)) AddWork(chat, details, step);
            };
            trail.Children.Add(line);
            trail.Children.Add(details);
        }

        // Many changes in one look, before the user agrees.
        UIElement Summary(List<Change> changes)
        {
            var summary = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            int created = changes.Count(c => c.Kind == "create"), moved = changes.Count(c => c.Kind == "move");
            summary.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = Joined(created > 0 ? Lang.T("Fichiers à créer : {0}", created) : "", changes.Count - created - moved > 0 ? Lang.T("À modifier : {0}", changes.Count - created - moved) : "", moved > 0 ? Lang.T("À renommer ou déplacer : {0}", moved) : "")
            });
            if (changes.Any(c => Workspace.CanRun(c.To ?? c.Path))) summary.Children.Add(Hint(Lang.T("Attention : certains de ces fichiers peuvent lancer un programme quand on les ouvre. N’acceptez que si vous comprenez ce qu’ils font."), "Warn"));
            summary.Children.Add(Excerpt(changes.Select(c => new DiffLine { Mark = ' ', Text = Describe(c) + (c.After == null ? "" : " (" + Workspace.Size(c.After.Length) + ")") }).ToList(), true));
            return summary;
        }

        // What the next questions tell of an earlier program: with it, the model can start again from there. Empty if there is none.
        static string Retold(Dictionary<string, object> message)
        {
            var step = Work(message).LastOrDefault(s => Get(s, "code") is string && !(Get(s, "board") is string) && !s.ContainsKey("failed"));
            if (step != null && Equals(Get(step, "command"), true)) return Lang.T("(Note de l’application, pour mémoire. Commande lancée avec run_command pendant cette réponse : {0})", Cut((string)step["code"], 2000));
            return step == null || ((string)step["code"]).Length > 6000 ? "" : Lang.T("(Note de l’application, pour mémoire. Programme lancé avec run_python pendant cette réponse :\n{0}\n)", step["code"]);
        }

        void CloseBench()
        {
            var used = bench;
            bench = null;
            if (used != null) Task.Run(() => used.Dispose());
        }
    }
}
