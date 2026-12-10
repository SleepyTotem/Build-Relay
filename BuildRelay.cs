using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("BuildRelay")]
[assembly: System.Reflection.AssemblyProduct("BuildRelay")]

internal sealed class Builder : Form
{

    readonly string home;
    readonly WebBrowser view = new WebBrowser();

    const int SplashWidth = 452, SplashHeight = 240;
    readonly TaskCompletionSource<bool> dashboardReady = new TaskCompletionSource<bool>();
    bool opening = true;
    bool busy;
    readonly System.Collections.Generic.HashSet<string> completed = new System.Collections.Generic.HashSet<string>();
    const int ProjectCount = 2;
    int layoutRevision;
    Size expandedSize;
    bool nativeCorners;
    int CornerRadius { get { return nativeCorners ? 8 : 6; } }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2, noBorder = unchecked((int)0xFFFFFFFE);
        try {
            // Windows 11: let DWM draw anti-aliased rounded corners instead of a hard-edged Region.
            nativeCorners = DwmSetWindowAttribute(Handle, 33, ref round, 4) == 0;
            if (nativeCorners) DwmSetWindowAttribute(Handle, 34, ref noBorder, 4);
        } catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
    }

    void ApplyShape()
    {
        if (!nativeCorners) RevealArea(ClientSize.Width, ClientSize.Height, 6);
        else if (Region != null) Region = null;
    }

    Rectangle LayoutBounds()
    {
        var area = Screen.FromControl(this).WorkingArea;
        var size = completed.Count == ProjectCount ? new Size(1380, 416) : expandedSize;
        size.Width = Math.Min(size.Width, area.Width);
        size.Height = Math.Min(size.Height, area.Height);
        int x = Left + (Width - size.Width) / 2, y = Top + (Height - size.Height) / 2;
        return new Rectangle(Math.Max(area.Left, Math.Min(x, area.Right - size.Width)),
            Math.Max(area.Top, Math.Min(y, area.Bottom - size.Height)), size.Width, size.Height);
    }

    async void FitDashboard()
    {
        int revision = ++layoutRevision;
        if (opening || WindowState != FormWindowState.Normal) return;
        var start = Bounds;
        var end = LayoutBounds();
        if (start == end) return;
        await Task.Run(delegate { RunFrames(280, delegate(double t) {
            if (revision != layoutRevision || WindowState != FormWindowState.Normal) return false;
            double k = t*t*(3-2*t);
            Bounds = new Rectangle(start.X + (int)Math.Round((end.X-start.X)*k),
                start.Y + (int)Math.Round((end.Y-start.Y)*k),
                start.Width + (int)Math.Round((end.Width-start.Width)*k),
                start.Height + (int)Math.Round((end.Height-start.Height)*k));
            return true;
        }); });
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (!opening && IsHandleCreated && WindowState == FormWindowState.Normal && Width > 12 && Height > 12)
            ApplyShape();
    }

    static Rectangle Centered(Rectangle area, int width, int height)
    {
        width = Math.Min(area.Width, width);
        height = Math.Min(area.Height, height);
        return new Rectangle(area.Left + (area.Width - width) / 2,
            area.Top + (area.Height - height) / 2, width, height);
    }

    void RevealArea(int width, int height, int radius)
    {
        var box = Centered(ClientRectangle, width, height);
        using (var path = new System.Drawing.Drawing2D.GraphicsPath())
        {
            int diameter = 2 * radius;
            if (diameter == 0) path.AddRectangle(box);
            else {
                path.AddArc(box.Left, box.Top, diameter, diameter, 180, 90);
                path.AddArc(box.Right - diameter, box.Top, diameter, diameter, 270, 90);
                path.AddArc(box.Right - diameter, box.Bottom - diameter, diameter, diameter, 0, 90);
                path.AddArc(box.Left, box.Bottom - diameter, diameter, diameter, 90, 90);
                path.CloseFigure();
            }
            Region = new Region(path);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern Microsoft.Win32.SafeHandles.SafeWaitHandle CreateWaitableTimerEx(
        IntPtr attributes, string name, uint flags, uint access);

    [DllImport("kernel32.dll")]
    static extern bool SetWaitableTimer(Microsoft.Win32.SafeHandles.SafeWaitHandle timer,
        ref long due, int period, IntPtr callback, IntPtr argument, bool resume);

    void AnimateExpansion(Size size)
    {
        const double durationMs = 240;
        int startWidth = Math.Min(SplashWidth, size.Width);
        int startHeight = Math.Min(SplashHeight, size.Height);
        RunFrames(durationMs, delegate(double t) {
                double eased = 1 - Math.Pow(1 - t, 5);
                RevealArea(startWidth + (int)Math.Round((size.Width - startWidth) * eased),
                    startHeight + (int)Math.Round((size.Height - startHeight) * eased),
                    CornerRadius + (int)Math.Round((20 - CornerRadius) * (1 - eased)));
            return true;
        });
    }

    void RunFrames(double durationMs, Func<double,bool> draw)
    {
        const double frameMs = 1000.0 / 300;
        using (var alarm = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset))
        using (var timer = CreateWaitableTimerEx(IntPtr.Zero, null, 2, 0x100002))
        {
            if (!timer.IsInvalid) alarm.SafeWaitHandle = timer;
            var clock = Stopwatch.StartNew();
            bool finished = false;
            Action frame = delegate {
                double progress = Math.Min(1, clock.Elapsed.TotalMilliseconds / durationMs);
                finished = IsDisposed || !draw(progress) || progress >= 1;
            };
            while (!finished) {
                double elapsed = clock.Elapsed.TotalMilliseconds;
                double deadline = Math.Min(durationMs, (Math.Floor(elapsed / frameMs) + 1) * frameMs);
                double remaining = deadline - elapsed;
                if (remaining > 0) {
                    long due = -Math.Max(1L, (long)(remaining * 10000));
                    if (!timer.IsInvalid && SetWaitableTimer(timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
                        alarm.WaitOne();
                    else
                        System.Threading.Thread.Sleep((int)Math.Ceiling(remaining));
                }
                // Only one frame can be outstanding when build output keeps the UI busy.
                try { Invoke(frame); }
                catch (InvalidOperationException) { if (IsDisposed || Disposing) return; throw; }
            }
        }
    }

    async Task RevealDashboard()
    {
        await dashboardReady.Task;
        if (IsDisposed) return;
        if (completed.Count == ProjectCount) {
            Bounds = Centered(Screen.FromControl(this).WorkingArea,1380,416);
            RevealArea(SplashWidth,SplashHeight,20);
        }
        var size = ClientSize;
        await Task.Run(delegate { AnimateExpansion(size); });
        if (IsDisposed) return;
        ApplyShape();
        MinimumSize = new Size(Math.Min(640, Width), Math.Min(320, Height));
        opening = false;
        view.Document.InvokeScript("finishLaunch");
        if (completed.Count != ProjectCount) FitDashboard();
    }
    [STAThread]
    static void Main()
    {
        // Request hardware rendering before the embedded browser is initialized.
        try {
            using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Internet Explorer\Main\FeatureControl\FEATURE_GPU_RENDERING"))
                key.SetValue(Path.GetFileName(Application.ExecutablePath), 1, Microsoft.Win32.RegistryValueKind.DWord);
        } catch (UnauthorizedAccessException) { } catch (System.Security.SecurityException) { }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Builder());
    }

    Builder()
    {
        string location = Path.GetDirectoryName(Application.ExecutablePath);
        string folder = Path.GetFileName(location);
        if (String.Equals(folder, "BuildRelay", StringComparison.OrdinalIgnoreCase) ||
            String.Equals(folder, "darnerbuilder", StringComparison.OrdinalIgnoreCase)) {
            home = location;
        } else {
            string preferred = Path.Combine(location, "BuildRelay");
            string legacy = Path.Combine(location, "darnerbuilder");
            home = Directory.Exists(preferred) || !Directory.Exists(legacy) ? preferred : legacy;
        }
        Text = "BuildRelay";
        FormBorderStyle = FormBorderStyle.None;
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;

        StartPosition = FormStartPosition.Manual;
        Bounds = Centered(area, Math.Min(1760, area.Width - 24), Math.Min(1100, area.Height - 24));
        RevealArea(SplashWidth, SplashHeight, 20);
        expandedSize = Size;
        Padding = new Padding(4);
        ResizeEnd += delegate { ++layoutRevision; if (!(completed.Count == ProjectCount)) expandedSize = Size; };


        BackColor = Color.FromArgb(17, 19, 23);
        view.Dock = DockStyle.Fill;
        view.Visible = false;
        view.AllowWebBrowserDrop = false;
        view.WebBrowserShortcutsEnabled = true;
        view.IsWebBrowserContextMenuEnabled = false;
        Controls.Add(view);
        view.DocumentCompleted += Ready;
        Shown += delegate {
            using (var reader = new StreamReader(typeof(Builder).Assembly.GetManifestResourceStream("Builder.html")))
                view.DocumentText = reader.ReadToEnd();
        };
        FormClosing += delegate(object sender, FormClosingEventArgs e) {
            if (busy && e.CloseReason == CloseReason.UserClosing)
                e.Cancel = MessageBox.Show(this, "Exit during this update?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes;
        };
    }

    [DllImport("user32.dll")]
    static extern bool ReleaseCapture();
    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr window, int message, IntPtr hit, IntPtr point);

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (opening || m.Msg != 0x84 || WindowState != FormWindowState.Normal) return;
        var point = PointToClient(Cursor.Position);
        bool left = point.X < 4, right = point.X >= ClientSize.Width - 4;
        bool top = point.Y < 4, bottom = point.Y >= ClientSize.Height - 4;
        if (top || bottom || left || right)
            m.Result = (IntPtr)(top ? (left ? 13 : right ? 14 : 12) :
                bottom ? (left ? 16 : right ? 17 : 15) : left ? 10 : 11);
    }

    async void Ready(object sender, WebBrowserDocumentCompletedEventArgs e)
    {
        if (view.Document == null || view.Document.GetElementById("retry") == null) return;
        view.DocumentCompleted -= Ready;
        view.AllowNavigation = false;
        bool minimized = false;
        Resize += delegate { bool restored = minimized && WindowState == FormWindowState.Normal; minimized = WindowState == FormWindowState.Minimized; if (restored) BeginInvoke((Action)FitDashboard); };
        Element("checksDone").Click += delegate { if (completed.Count == ProjectCount) FitDashboard(); };
        Element("minimize").Click += delegate { WindowState = FormWindowState.Minimized; };
        Element("closeWindow").Click += delegate { Close(); };
        Element("drag").MouseDown += delegate(object sourceElement, HtmlElementEventArgs mouse) {
            if (mouse.MouseButtonsPressed != MouseButtons.Left) return;
            ReleaseCapture();
            SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
        };
        view.Visible = true;
        view.Document.InvokeScript("beginLaunch");
        Element("retry").Click += async delegate { await Start(); };
        await Task.WhenAll(RevealDashboard(), Start());
    }

    HtmlElement Element(string id) { return view.Document.GetElementById(id); }

    async Task Start()
    {
        if (busy) return;
        busy = true;
        Element("retry").Enabled = false;
        try {
            using (var prepared = new System.Threading.CountdownEvent(ProjectCount)) {
            var darner = new BuildJob(this, prepared, home, "darner", "upstream", "https://github.com/tyr0nsur/Darner.git");
            var larp = new BuildJob(this, prepared, home, "larp", "larpcity-larp", "https://github.com/larpcity/larp.git");
            await Task.WhenAll(Task.Run((Action)darner.Start), Task.Run((Action)larp.Start));
            }
        } finally { dashboardReady.TrySetResult(true); busy = false; Element("retry").Enabled = true; }
    }

    internal void ProjectEvent(string project, string method, params object[] values)
    {
        Action send = delegate {
            var args = new object[2 + values.Length];
            args[0] = project;
            args[1] = method;
            Array.Copy(values, 0, args, 2, values.Length);
            view.Document.InvokeScript("projectEvent", args);
            if (method == "complete" || method == "reset" || method == "failed") {
                bool wasCompact = completed.Count == ProjectCount;
                if (method == "complete") completed.Add(project);
                else completed.Remove(project);
                if (wasCompact && completed.Count != ProjectCount) FitDashboard();
            }
            if (method == "cargoStarted") dashboardReady.TrySetResult(true);
        };
        if (!IsDisposed && IsHandleCreated) Invoke(send);
    }
}

internal sealed class BuildJob
{
    readonly Builder owner;
    readonly System.Threading.CountdownEvent prepared;
    bool preparationComplete;
    readonly string home, package, source, game, installed, remote;
    bool IsLarp { get { return package == "larp"; } }

    void PrepareLarpRuntime()
    {
        string bin = Path.GetDirectoryName(installed);
        string root = Directory.GetParent(bin).FullName;
        if (Directory.Exists(root) && File.Exists(Path.Combine(root,"configure.cmd")) && File.Exists(Path.Combine(bin,"launch.ps1")) &&
            File.Exists(Path.Combine(root,"series-x.cmd")) && File.Exists(Path.Combine(root,"series-s.cmd")) &&
            Directory.Exists(Path.Combine(bin,"shader-replace")) && Directory.Exists(Path.Combine(bin,"fsr")) &&
            Directory.Exists(Path.Combine(bin,"dlss")) && Directory.Exists(Path.Combine(bin,"D3D12"))) return;
        ShowText("status","Preparing LarpCity AMD runtime");
        using (var reader = new StreamReader(typeof(BuildJob).Assembly.GetManifestResourceStream("Install-LarpRuntime.ps1"))) {
            string script = Convert.ToBase64String(Encoding.Unicode.GetBytes(reader.ReadToEnd()));
            Run("powershell.exe", "-NoProfile -NonInteractive -EncodedCommand " + script, Directory.GetParent(root).FullName);
        }
    }

    bool IsDarner { get { return package == "darner"; } }

    internal BuildJob(Builder owner, System.Threading.CountdownEvent prepared, string home, string package, string checkout, string remote)
    {
        this.owner = owner;
        this.prepared = prepared;
        this.home = home;
        this.package = package;
        this.remote = remote;
        source = Path.Combine(home, checkout);
        game = Path.Combine(Directory.GetParent(home).FullName, "game");
        installed = IsLarp ? Path.Combine(Directory.GetParent(home).FullName, @"LarpCity\bin\larp.exe") : Path.Combine(game, package + ".exe");
    }

    internal void Start()
    {
        owner.ProjectEvent(package, "reset");
        try { Update(); }
        catch (Exception e) {
            Write(e.Message);
            owner.ProjectEvent(package, "failed", e.Message);
        } finally { FinishPreparation(); }
    }

    void FinishPreparation()
    {
        if (preparationComplete) return;
        preparationComplete = true;
        prepared.Signal();
    }

    void Write(string line) { owner.ProjectEvent(package, "appendLine", line); }
    void ShowText(string id, string value) { owner.ProjectEvent(package, "show", id, value); }
    string Run(string exe, string args, string dir, bool capture = true)
    {
        Write(exe == "powershell.exe" ? "Preparing larpcity/larp Windows runtime" : "> " + Path.GetFileName(exe) + " " + args);
        var info = new ProcessStartInfo(exe, args) {
            WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        info.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
        bool building = exe == "cargo.exe" && args.StartsWith("build ");
        if (building) {
            info.EnvironmentVariables["CARGO_TERM_PROGRESS_WHEN"] = "always";
            info.EnvironmentVariables["CARGO_TERM_PROGRESS_WIDTH"] = "160";
            info.EnvironmentVariables["CARGO_TERM_COLOR"] = "never";
        }
        var result = new StringBuilder();
        using (var p = new Process { StartInfo = info })
        {
            p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) {
                if (e.Data == null) return;
                if (capture) result.AppendLine(e.Data);
                Write(e.Data);
            };
            p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) {
                if (String.IsNullOrWhiteSpace(e.Data)) return;
                if (building) {
                    var progress = Regex.Match(e.Data, @"^\s*Building\s*\[[^\]]*\]\s*(\d+)/(\d+)(?::\s*(.*))?\s*$");
                    if (progress.Success) {
                        var values = new object[] {progress.Groups[1].Value, progress.Groups[2].Value, progress.Groups[3].Value.Trim()};
                        owner.ProjectEvent(package, "cargoProgress", values);
                        return;
                    }
                }
                Write(e.Data);
            };
            p.Start();
            if (building) owner.ProjectEvent(package, "cargoStarted");
            p.StandardInput.Close();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            if (args == "--help" || args == "--version" || args.Contains("inspect \"")) {
                if (!p.WaitForExit(15000)) {
                    p.Kill();
                    p.WaitForExit();
                    throw new IOException("The executable did not finish its executable check within 15 seconds.");
                }
            }
            p.WaitForExit();
            if (building) owner.ProjectEvent(package, "cargoEnded", p.ExitCode);
            if (p.ExitCode != 0) throw new IOException(Path.GetFileName(exe) + " exited with code " + p.ExitCode + ". See the output above.");
        }
        string output = result.ToString().Trim();
        if (args == "--version") {
            var versionLine = Regex.Match(output, @"(?im)^" + Regex.Escape(package) + @"[ \t]+\S[^\r\n]*\r?$");
            if (versionLine.Success) return versionLine.Value.TrimEnd();
        }
        return output;
    }

    static string Hash(string file)
    {
        using (var f = File.OpenRead(file))
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "");
    }

    string VerifyExecutable(string path, string expectedVersion)
    {
        string folder = Path.GetDirectoryName(path);
        string reported = Run(path, "--version", folder);
        if (!Regex.IsMatch(reported, @"(?i)^" + Regex.Escape(package) + @"[ \t]+\S[^\r\n]*\z"))
            throw new IOException("Unexpected " + package + " version output: " + reported);
        if (expectedVersion != null && reported != expectedVersion)
            throw new IOException("Expected " + expectedVersion + ", received " + reported + " from " + path);
        string language = Regex.IsMatch(Run(path, "--help", folder), @"(?m)^\s*(?:-\w,\s*)?--language(?:[ =\t]|$)") ? "--language en " : "";
        string inspection = Run(path, language + "inspect \"" + path + "\"", folder);
        if (!Regex.IsMatch(inspection, @"(?m)^kind\s+exe\s*$") ||
            !Regex.IsMatch(inspection, @"(?m)^entry rva\s+0x0*[1-9a-fA-F][0-9a-fA-F]*\s*$"))
            throw new IOException("Could not verify its executable image: " + path);
        return reported;
    }

    string Git(string args) { return Run("git.exe", "-c \"safe.directory=" + source.Replace('\\', '/') + "\" -c http.sslBackend=openssl " + args, source); }

    void Update()
    {
        Directory.CreateDirectory(home);
        using (var guard = new FileStream(Path.Combine(home, IsDarner ? "builder.lock" : package + ".lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
        {
            if (!Directory.Exists(game)) throw new DirectoryNotFoundException("Game directory missing: " + game);
            string state = Path.Combine(home, IsDarner ? "installed.txt" : package + "-installed.txt");
            string[] record = File.Exists(state) ? File.ReadAllLines(state) : new string[0];
            if (IsLarp) PrepareLarpRuntime();
            string oldHash = File.Exists(installed) ? Hash(installed) : "";
            bool tracked = oldHash.Length > 0 && (record.Length == 2 || record.Length == 3) && record[1] == oldHash && Regex.IsMatch(record[0], "^[0-9a-f]{40}$");
            string version = "Version unavailable";
            if (oldHash.Length > 0) {
                try { version = Run(installed, "--version", Path.GetDirectoryName(installed)); }
                catch (Exception e) { Write(e.Message); }
            }
            string previous = oldHash.Length == 0 ? "Missing" : version + "  /  " + (tracked ? record[0].Substring(0,12) : "commit unknown");
            ShowText("current", previous);
            Write("Install path: " + installed);
            if (oldHash.Length > 0) Write("Installed SHA-256: " + oldHash);

            ShowText("status", "Checking latest commit");
            string selector = IsLarp ? "refs/heads/release/amd-v*" : "refs/heads/main";
            string advertised = Run("git.exe", "-c http.sslBackend=openssl ls-remote --exit-code --refs --sort=-version:refname " + remote + " " + selector, home);
            string branchPattern = IsLarp ? @"release/amd-v[0-9]+\.[0-9]+\.[0-9]+" : "main";
            var head = Regex.Match(advertised, @"(?m)^([0-9a-f]{40})[ \t]+refs/heads/(" + branchPattern + @")\r?$");
            if (!head.Success) throw new IOException("No matching upstream branch found for " + selector);
            string commit = head.Groups[1].Value;
            string branch = head.Groups[2].Value;
            string branchRef = "refs/heads/" + branch;
            if (IsLarp) ShowText("targetLabel", "Latest on " + branch);
            string verified = IsLarp ? "larpcity/larp:release-x64-verified-v1" : "release-x64-verified-v1";
            bool verifiedCommit = record.Length == 3 && record[2] == verified && record[0] == commit;
            string latest = (tracked && verifiedCommit ? version : package) + "  /  " + commit.Substring(0,12);
            ShowText("target", latest);
            if (verifiedCommit && tracked) {
                ShowText("status", "Verifying installed executable");
                try {
                    string current = VerifyExecutable(installed, null) + "  /  " + commit.Substring(0,12);
                    owner.ProjectEvent(package, "complete", "Up to date", current, oldHash);
                    return;
                } catch (IOException e) {
                    Write("Installed verification failed: " + e.Message);
                }
            }
            ShowText("status", "Checking source checkout");
            if (!Directory.Exists(Path.Combine(source, ".git")))
                Run("git.exe", "-c http.sslBackend=openssl clone --progress --branch " + branch + " --depth 1 " + remote + " " + Path.GetFileName(source), home);
            if (Git("status --porcelain").Length != 0)
                throw new IOException("Local source edits found in " + source + ". Save or commit them before updating.");
            if (Git("rev-parse HEAD") != commit) {
                ShowText("status", "Fetching latest commit");
                Git("fetch --progress --depth 1 --no-tags " + remote + " " + branchRef);
                commit = Git("rev-parse FETCH_HEAD");
                if (!Regex.IsMatch(commit, "^[0-9a-f]{40}$")) throw new IOException("Unexpected Git commit identifier.");
                Git("checkout --detach " + commit);
                ShowText("target", package + "  /  " + commit.Substring(0,12));
            }
            string output = Path.Combine(source, @"target\x86_64-pc-windows-msvc\release", package + ".exe");
            bool validOutput = !tracked && record.Length == 3 && record[2] == verified && record[0] == commit &&
                File.Exists(output) && Hash(output) == record[1];
            if (!validOutput) {
                Write("A verified release artifact for this commit is required. Rebuilding the release package.");
                ShowText("status", "Fetching build dependencies");
                Run("cargo.exe", "fetch --locked --target x86_64-pc-windows-msvc", source, false);
                ShowText("status", "Preparing release build");
                string options = " --release --locked -p " + package + " --target x86_64-pc-windows-msvc --target-dir target";
                Run("cargo.exe", "clean" + options, source, false);
                ShowText("status", "Ready to build");
                FinishPreparation();
                prepared.Wait();
                ShowText("status", "Building optimized release");
                Run("cargo.exe", "build --offline" + options, source, false);
            }
            ShowText("status", "Verifying release executable");
            string built = VerifyExecutable(output, null);
            latest = built + "  /  " + commit.Substring(0,12);
            ShowText("target", latest);
            string digest = Hash(output);
            ShowText("status", "Installing build");
            string stage = Path.Combine(Path.GetDirectoryName(installed), package + "-" + Guid.NewGuid().ToString("N") + ".exe");
            string receipt = state + ".tmp";
            try {
                File.Copy(output, stage);
                if (Hash(stage) != digest) throw new IOException("The copied executable failed verification.");
                if ((File.Exists(installed) ? Hash(installed) : "") != oldHash)
                    throw new IOException("The installed executable changed during the build. Check again.");
                VerifyExecutable(stage, built);
                File.WriteAllLines(receipt, new[] {commit, digest, verified});
                if (File.Exists(installed)) File.Replace(stage, installed, installed + ".bak");
                else File.Move(stage, installed);
                if (File.Exists(state)) File.Replace(receipt, state, null);
                else File.Move(receipt, state);
            } finally { File.Delete(stage); File.Delete(receipt); }

            Write("Updated from " + previous + " to " + latest + ". SHA-256: " + digest);
            owner.ProjectEvent(package, "complete", "Build complete", built + "  /  " + commit.Substring(0,12), digest);
        }
    }
}
