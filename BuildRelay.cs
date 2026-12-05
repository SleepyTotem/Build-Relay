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

    const int SplashWidth = 452, SplashHeight = 190;
    readonly TaskCompletionSource<bool> dashboardReady = new TaskCompletionSource<bool>();
    bool opening = true;
    bool busy;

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
        const double frameMs = 1000.0 / 240;
        const double durationMs = 240;
        int startWidth = Math.Min(SplashWidth, size.Width);
        int startHeight = Math.Min(SplashHeight, size.Height);
        using (var alarm = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset))
        using (var timer = CreateWaitableTimerEx(IntPtr.Zero, null, 2, 0x100002))
        {
            if (!timer.IsInvalid) alarm.SafeWaitHandle = timer;
            var clock = Stopwatch.StartNew();
            bool finished = false;
            Action frame = delegate {
                double t = Math.Min(1, clock.Elapsed.TotalMilliseconds / durationMs);
                double eased = 1 - Math.Pow(1 - t, 5);
                RevealArea(startWidth + (int)Math.Round((size.Width - startWidth) * eased),
                    startHeight + (int)Math.Round((size.Height - startHeight) * eased),
                    (int)Math.Round(20 * (1 - eased)));
                finished = t >= 1;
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
        var size = ClientSize;
        await Task.Run(delegate { AnimateExpansion(size); });
        if (IsDisposed) return;
        Region = null;
        MinimumSize = new Size(Math.Min(640, Width), Math.Min(430, Height));
        opening = false;
        view.Document.InvokeScript("finishLaunch");
    }
    [STAThread]
    static void Main()
    {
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
        Padding = new Padding(4);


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
            using (var prepared = new System.Threading.CountdownEvent(2)) {
            var darner = new BuildJob(this, prepared, home, "darner", "upstream", "https://github.com/tyr0nsur/Darner.git");
            var victory = new BuildJob(this, prepared, home, "victory", "ReVictory-RDNA3", "https://github.com/VGLALALA/ReVictory-RDNA3.git");
            await Task.WhenAll(Task.Run((Action)darner.Start), Task.Run((Action)victory.Start));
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
        installed = Path.Combine(game, package + ".exe");
    }

    internal void Start()
    {
        owner.ProjectEvent(package, "reset");
        try { Update(); }
        catch (Exception e) {
            Write(e.Message);
            owner.ProjectEvent(package, "failed");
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
        Write("> " + Path.GetFileName(exe) + " " + args);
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
            if (args == "--version" || args.Contains("inspect \"")) {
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
        return result.ToString().Trim();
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
        if (reported != expectedVersion)
            throw new IOException("Expected " + expectedVersion + ", received " + reported + " from " + path);
        string inspection = Run(path, (IsDarner ? "--language en " : "") + "inspect \"" + path + "\"", folder);
        if (!Regex.IsMatch(inspection, @"(?m)^kind\s+exe\s*$") ||
            !Regex.IsMatch(inspection, @"(?m)^entry rva\s+0x0*[1-9a-fA-F][0-9a-fA-F]*\s*$"))
            throw new IOException("Could not verify its executable image: " + path);
        return reported;
    }

    string Git(string args) { return Run("git.exe", "-c \"safe.directory=" + source.Replace('\\', '/') + "\" -c http.sslBackend=openssl " + args, source); }

    void Update()
    {
        Directory.CreateDirectory(home);
        using (var guard = new FileStream(Path.Combine(home, IsDarner ? "builder.lock" : "victory.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
        {
            if (!Directory.Exists(game)) throw new DirectoryNotFoundException("Game directory missing: " + game);
            string state = Path.Combine(home, IsDarner ? "installed.txt" : "victory-installed.txt");
            string[] record = File.Exists(state) ? File.ReadAllLines(state) : new string[0];
            string oldHash = File.Exists(installed) ? Hash(installed) : "";
            bool tracked = oldHash.Length > 0 && (record.Length == 2 || record.Length == 3) && record[1] == oldHash && Regex.IsMatch(record[0], "^[0-9a-f]{40}$");
            string version = "Version unavailable";
            if (oldHash.Length > 0) {
                try { version = Run(installed, "--version", game); }
                catch (Exception e) { Write(e.Message); }
            }
            string previous = oldHash.Length == 0 ? "Missing" : version + "  /  " + (tracked ? record[0].Substring(0,12) : "commit unknown");
            ShowText("current", previous);
            Write("Install path: " + installed);
            if (oldHash.Length > 0) Write("Installed SHA-256: " + oldHash);

            ShowText("status", "Checking source checkout");
            if (!Directory.Exists(Path.Combine(source, ".git")))
                Run("git.exe", "-c http.sslBackend=openssl clone --progress --branch main --depth 1 " + remote + " " + Path.GetFileName(source), home);
            if (Git("status --porcelain").Length != 0)
                throw new IOException("Local source edits found in upstream. Save or commit them before updating.");
            ShowText("status", "Fetching latest commit");
            Git("fetch --progress --depth 1 --no-tags " + remote + " refs/heads/main");
            ShowText("status", "Comparing build versions");
            string commit = Git("rev-parse FETCH_HEAD");
            if (!Regex.IsMatch(commit, "^[0-9a-f]{40}$")) throw new IOException("Unexpected Git commit identifier.");
            Git("checkout --detach " + commit);
            string manifest = File.ReadAllText(Path.Combine(source, IsDarner ? "Cargo.toml" : @"apps\victory\Cargo.toml"));
            string section = IsDarner ? "workspace.package" : "package";
            var match = Regex.Match(manifest, "(?ms)^\\[" + Regex.Escape(section) + "\\]\\s*$(?:(?!^\\[).)*?^version\\s*=\\s*\"([^\"]+)\"");
            string latest = (match.Success ? package + " " + match.Groups[1].Value + "  /  " : "") + commit.Substring(0,12);
            ShowText("target", latest);
            Git("log -1 --format=fuller");
            if (!match.Success) throw new IOException("Could not read the release version from Cargo.toml.");
            string expectedVersion = package + " " + match.Groups[1].Value;
            string output = Path.Combine(source, @"target\x86_64-pc-windows-msvc\release", package + ".exe");
            const string verified = "release-x64-verified-v1";
            bool verifiedCommit = record.Length == 3 && record[2] == verified && record[0] == commit;
            bool validOutput = verifiedCommit && File.Exists(output) && Hash(output) == record[1];
            ShowText("status", "Verifying release executable");
            if (validOutput && tracked) {
                try {
                    VerifyExecutable(installed, expectedVersion);
                    Write("Verified the installed executable against the release build and commit " + commit + ".");
                    ShowText("status", "Up to date");
                    return;
                } catch (Exception e) {
                    Write("Installed verification failed: " + e.Message);
                    validOutput = false;
                }
            }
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
            string built = VerifyExecutable(output, expectedVersion);
            string digest = Hash(output);
            ShowText("status", "Installing build");
            string stage = Path.Combine(game, package + "-" + Guid.NewGuid().ToString("N") + ".exe");
            string receipt = state + ".tmp";
            try {
                File.Copy(output, stage);
                if (Hash(stage) != digest) throw new IOException("The copied executable failed verification.");
                if ((File.Exists(installed) ? Hash(installed) : "") != oldHash)
                    throw new IOException("The installed executable changed during the build. Check again.");
                VerifyExecutable(stage, expectedVersion);
                File.WriteAllLines(receipt, new[] {commit, digest, verified});
                if (File.Exists(installed)) File.Replace(stage, installed, installed + ".bak");
                else File.Move(stage, installed);
                if (File.Exists(state)) File.Replace(receipt, state, null);
                else File.Move(receipt, state);
            } finally { File.Delete(stage); File.Delete(receipt); }
            ShowText("current", built + "  /  " + commit.Substring(0,12));
            Write("Updated from " + previous + " to " + latest + ". SHA-256: " + digest);
            ShowText("status", "Update installed");
        }
    }
}












