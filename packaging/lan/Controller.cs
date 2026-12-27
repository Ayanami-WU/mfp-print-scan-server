using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;

[assembly: AssemblyTitle("MFP LAN · 设备设置")]
[assembly: AssemblyDescription("Local device settings for MFP Print & Scan Server")]
[assembly: AssemblyVersion("0.2.0.0")]
[assembly: AssemblyFileVersion("0.2.0.0")]
[assembly: AssemblyProduct("MFP LAN · Ayanami")]

public sealed class Profile {
    public string printer_name = "", scanner_name = "", color = "auto", queue = "";
    public string printer_png = "", scanner_png = "";
}
public sealed class Info {
    public string queue, data;
    public int web, ipp, escl;
    public bool mdns, tls;
}
public sealed class InstallState {
    public string home, owner, oldExe, principal, queue, data;
    public int ipp;
    public bool previous, wasEnabled, wasRunning, freshRules;
}

static class Controller {
    internal const string Previous = "MFP Print & Scan Server", TaskName = "MFP LAN - Print and Scan";
    const string Product = "MFP LAN · Ayanami";
    internal static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    static string StatePath => Path.Combine(Root, "installation.json");
    static string Python => Path.Combine(Root, @"runtime\python.exe");
    static string Bootstrap => Path.Combine(Root, "launch.py");
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 5242880 };
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
    static dynamic scheduler, folder;
    internal static InstallState state;
    internal static Info info;
    internal static string Home => state.home;
    internal static string ProfilePath => Path.Combine(Home, "device-profile.json");
    static string Ready => Path.Combine(Home, @"logs\lan-ready.pid");
    static string Stop => Path.Combine(Home, @"logs\lan-stop.request");
    static string Owner => WindowsIdentity.GetCurrent().User.Value;
    internal static string WebUrl => (info.tls ? "https" : "http") + "://localhost:" + info.web + "/";
    static string Quoted(string path) => "\"" + path + "\"";
    static string Args => "-B -X utf8 " + Quoted(Bootstrap) + " " + Quoted(Home);
    static string ServiceArgs => Args + " --log-file " + Quoted(Path.Combine(Home, @"logs\lan.log"));
    internal static string Artwork(string name) => Path.Combine(Root, @"app\device_art", name + ".png");
    internal static T Read<T>(string file) {
        if (new FileInfo(file).Length > 5242880) throw new IOException("设置文件超出大小限制。");
        return Json.Deserialize<T>(File.ReadAllText(file, Utf8));
    }
    static void WriteAtomic(string path, string contents) {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".new";
        try {
            File.WriteAllText(temp, contents, Utf8);
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        } finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    internal static Profile Current() => File.Exists(ProfilePath) ? Read<Profile>(ProfilePath) : Defaults();
    internal static Profile Defaults() {
        bool deli = string.Equals(info.queue, "Deli M2020W", StringComparison.OrdinalIgnoreCase);
        return new Profile {
            queue = info.queue, printer_name = deli ? "Deli M2020W" : "",
            scanner_name = deli ? "Deli M2020W Scanner" : "",
            color = deli ? "monochrome" : "auto"
        };
    }
    static void Check(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    static bool Same(string a, string b) => String.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    static dynamic Get(string name) {
        try { return folder.GetTask(name); }
        catch (COMException e) when ((uint)e.HResult == 0x80070002u || (uint)e.HResult == 0x8004130fu) { return null; }
        catch (FileNotFoundException) { return null; }
    }
    static string Exe(dynamic t) {
        dynamic a = t.Definition.Actions;
        Check((int)a.Count == 1 && (int)a[1].Type == 0, "计划任务的启动方式与预期不符，已停止操作。");
        return Path.GetFullPath(Environment.ExpandEnvironmentVariables(((string)a[1].Path).Trim('"')));
    }
    static dynamic OwnedTask() {
        dynamic t = Get(TaskName);
        if (t != null) Check(Same((string)Exe(t), Python) && (string)t.Definition.Actions[1].Arguments == ServiceArgs,
                              "同名任务指向其他程序，已停止操作。");
        return t;
    }
    static dynamic OldTask() {
        dynamic old = Get(Previous);
        Check(old != null && Same((string)Exe(old), state.oldExe), "原版任务已变更，请先确认原版程序和计划任务。");
        return old;
    }
    static void LoadInstall() {
        Check(File.Exists(StatePath), "没有找到本机安装记录，请运行安装程序。");
        state = Read<InstallState>(StatePath);
        Check(Owner == state.owner, "请使用安装本程序时的 Windows 账户操作。");
    }
    static void Inspect() {
        var p = new ProcessStartInfo(Python, Args + " --inspect") {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Root,
            RedirectStandardOutput = true, StandardOutputEncoding = Utf8
        };
        using (var child = Process.Start(p)) {
            var output = child.StandardOutput.ReadToEndAsync();
            if (!child.WaitForExit(45000)) {
                try { child.Kill(); } catch (InvalidOperationException) {}
                throw new TimeoutException("读取打印机信息超时。请检查 Windows 打印后台处理程序。");
            }
            Check(child.ExitCode == 0, "无法加载配置、USB 打印队列或运行库。请确认 config.ini 中的打印机名称和 USB 连接。");
            info = Json.Deserialize<Info>(output.Result.Trim());
        }
        Check(info != null && info.web > 0 && info.web < 65536, "网页端口无效。");
        Check(info.ipp == 0 || (info.ipp != info.web && !String.IsNullOrWhiteSpace(info.queue)),
              "没有找到可用的打印队列，或 IPP 端口与网页端口重复。");
    }
    static void CheckIdle(bool removing = false) {
        if (info == null || String.IsNullOrEmpty(info.queue)) return;
        if (info.ipp != 0) {
            try {
                using (var server = new System.Printing.LocalPrintServer())
                using (var q = server.GetPrintQueue(info.queue)) {
                    q.Refresh();
                    Check(q.NumberOfJobs == 0, "Windows 打印队列还有任务。请等打印完成后重试。");
                }
            } catch (System.Printing.PrintSystemException) when (removing) {
                // Uninstallation must work after the USB queue has been removed.
            }
        }
        var path = Path.Combine(info.data, "jobs.json");
        if (File.Exists(path) && !removing) {
            var jobs = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 }
                       .Deserialize<JobRecord[]>(File.ReadAllText(path, Utf8));
            Check(jobs == null || !jobs.Any(j => j != null && j.status == "queued"),
                  "服务仍有待处理的作业。请稍后重试。");
        }
    }
    public sealed class JobRecord { public string status { get; set; } }
    static bool IsAlive(dynamic t) {
        if (t == null) return false;
        int status = (int)t.State;
        return status == 4 || status == 2;
    }
    static bool Wait(Func<bool> predicate, int seconds) {
        var watch = Stopwatch.StartNew();
        do { if (predicate()) return true; Thread.Sleep(300); } while (watch.Elapsed.TotalSeconds < seconds);
        return predicate();
    }
    static bool Running(string name) => IsAlive(Get(name));
    static void StopLan() {
        dynamic t = OwnedTask();
        if (t == null || !IsAlive(t)) return;
        WriteAtomic(Stop, "stop");
        if (!Wait(() => !Running(TaskName), 18)) {
            t.Stop(0);
            Check(Wait(() => !Running(TaskName), 8), "未能停止本次安装的任务，未改动其他进程。");
        }
    }
    static bool ReadyNow() {
        if (!Running(TaskName) || !File.Exists(Ready)) return false;
        int pid;
        try {
            if (!Int32.TryParse(File.ReadAllText(Ready).Trim(), out pid)) return false;
            using (var p = Process.GetProcessById(pid)) return Same(p.MainModule.FileName, Python);
        } catch (IOException) { return false; }
          catch (System.ComponentModel.Win32Exception) { return false; }
          catch (ArgumentException) { return false; }
          catch (InvalidOperationException) { return false; }
    }
    static void StartLan() {
        dynamic t = OwnedTask();
        Check(t != null, "未找到新版计划任务。");
        if (!IsAlive(t)) {
            if (File.Exists(Ready)) File.Delete(Ready);
            if (File.Exists(Stop)) File.Delete(Stop);
            t.Enabled = true;
            t.Run(null);
        }
        Check(Wait(ReadyNow, 45), "服务没有在 45 秒内启动。请检查端口和日志目录 " + Path.Combine(Home, "logs"));
    }

    static void Register() {
        // Task Scheduler 2.0: boot trigger, limited S4U identity, no stored password.
        dynamic def = scheduler.NewTask(0);
        def.RegistrationInfo.Description = "MFP LAN · USB 打印与扫描桥接";
        def.Principal.UserId = state.principal;
        def.Principal.LogonType = 2;
        def.Principal.RunLevel = 0;
        def.Settings.ExecutionTimeLimit = "PT0S";
        def.Settings.StartWhenAvailable = true;
        def.Settings.DisallowStartIfOnBatteries = false;
        def.Settings.StopIfGoingOnBatteries = false;
        def.Settings.AllowDemandStart = true;
        def.Settings.MultipleInstances = 2;
        def.Settings.RestartInterval = "PT1M";
        def.Settings.RestartCount = 20;
        def.Settings.Priority = 5;
        dynamic boot = def.Triggers.Create(8);
        boot.Delay = "PT10S";
        dynamic exec = def.Actions.Create(0);
        exec.Path = Python;
        exec.Arguments = ServiceArgs;
        exec.WorkingDirectory = Root.TrimEnd('\\');
        folder.RegisterTaskDefinition(TaskName, def, 2, state.principal, null, 2);
    }
    static void Firewall(bool add) {
        if (!state.freshRules) return;
        dynamic policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
        dynamic rules = policy.Rules;
        foreach (int protocol in new int[]{6,17}) {
            string name = "MFP LAN Ayanami 0.2.0 " + (protocol == 6 ? "TCP" : "mDNS");
            if (!add) {
                try {
                    dynamic prior = rules.Item(name);
                    if (Same((string)prior.ApplicationName, Python)) rules.Remove(name);
                } catch (FileNotFoundException) {}
                continue;
            }
            string ports = protocol == 17 ? (info.mdns ? "5353" : "") :
                String.Join(",", new int[]{info.web, info.ipp, info.escl}.Where(v=>v>0).Distinct());
            if (ports == "") continue;
            dynamic rule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule"));
            rule.Name = name;
            rule.ApplicationName = Python;
            rule.Protocol = protocol;
            rule.LocalPorts = ports;
            rule.RemoteAddresses = "LocalSubnet";
            rule.Profiles = 3;  // private or domain only
            rule.Direction = 1;
            rule.Action = 1;
            rule.Enabled = true;
            rules.Add(rule);
        }
    }
    static void RemoveNew() {
        if (OwnedTask() != null) {
            StopLan();
            folder.DeleteTask(TaskName, 0);
        }
        Firewall(false);
    }
    static void RestoreOld() {
        if (!state.previous) return;
        dynamic old = OldTask();
        old.Enabled = state.wasEnabled;
        if (state.wasRunning && state.wasEnabled && !IsAlive(old)) {
            old.Run(null);
            Check(Wait(() => Running(Previous), 12), "请在任务计划程序中启动原版任务。");
        }
    }
    static void NewConfig() {
        using (var f = new Form { Text = "首次安装 · 本机管理密码", StartPosition = FormStartPosition.CenterScreen,
                ClientSize = new Size(462,233), Font = new Font("Microsoft YaHei UI",10F),
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                AutoScaleMode = AutoScaleMode.Dpi }) {
            f.Controls.Add(new Label { Left=18, Top=17, Width=430, Height=66,
                Text="没有找到旧版配置。请给网页管理账户 admin 设置密码（至少 12 位）。局域网打印与扫描不使用这个密码。" });
            var password = new TextBox { Left=20, Top=91, Width=420, UseSystemPasswordChar=true, MaxLength=128 };
            var repeat = new TextBox { Left=20, Top=132, Width=420, UseSystemPasswordChar=true, MaxLength=128 };
            var ok = new Button {Text="创建配置", Left=315, Top=180, Width=126, Height=35, DialogResult=DialogResult.OK};
            f.Controls.AddRange(new Control[]{password, repeat, ok});
            f.AcceptButton = ok;
            for (;;) {
                if (f.ShowDialog() != DialogResult.OK) throw new OperationCanceledException("已取消创建新配置。");
                if (password.Text == repeat.Text && password.Text.Trim().Length >= 12) break;
                MessageBox.Show("请在两行输入相同的密码，长度至少为 12 位。");
            }
            var salt = new byte[16];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(salt);
            using (var k = new Rfc2898DeriveBytes(password.Text, salt, 390000, HashAlgorithmName.SHA256)) {
                string hash = "pbkdf2_sha256$390000$" + Convert.ToBase64String(salt) + "$" + Convert.ToBase64String(k.GetBytes(32));
                using (var stream = new FileStream(Path.Combine(Home, "config.ini"), FileMode.CreateNew, FileAccess.Write))
                using (var writer = new StreamWriter(stream, Utf8)) {
                    writer.Write("port = 8000\r\nipp_port = 631\r\nmdns = yes\r\nescl = yes\r\nescl_port = 80\r\n" +
                                 "auth = yes\r\nipp_auth = no\r\nescl_auth = no\r\n\r\n[users]\r\nadmin = " +
                                 hash + "\r\n\r\n[admins]\r\nadmin\r\n");
                }
            }
        }
    }
    static void Install() {
        Check(!File.Exists(StatePath) && Get(TaskName) == null, "已存在 MFP LAN，请使用开始菜单中的设置或先卸载本定制版。");
        dynamic old = Get(Previous);
        string standard = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Previous);
        state = new InstallState { home=standard, owner=Owner, principal=WindowsIdentity.GetCurrent().Name,
            previous=old!=null, freshRules=old==null };
        if (old != null) {
            string exe = Exe(old);
            Check(Same(Path.GetFileName(exe), "mfp-server.exe") && File.Exists(exe),
                  "原有任务没有指向上游 mfp-server.exe，已保留原状。");
            state.home = Path.GetDirectoryName(exe);
            Check(!state.home.StartsWith(@"\\") && !String.IsNullOrEmpty(state.home),
                  "原版数据目录必须位于本机。");
            state.oldExe = exe;
            state.wasEnabled = (bool)old.Enabled;
            state.wasRunning = IsAlive(old);
            state.principal = (string)old.Definition.Principal.UserId;
            Check((int)old.Definition.Principal.LogonType == 2,
                  "原有任务未使用原版 S4U 运行方式，已保留原状。");
            Check(!String.IsNullOrWhiteSpace(state.principal) && File.Exists(Path.Combine(Home,"config.ini")),
                  "没有找到原有账户或配置，已停止切换。");
        }
        Directory.CreateDirectory(Home);
        if (!File.Exists(Path.Combine(Home, "config.ini"))) NewConfig();
        Inspect();
        CheckIdle();
        state.queue = info.queue;
        state.data = info.data;
        state.ipp = info.ipp;
        bool created = !File.Exists(ProfilePath);
        if (created) WriteAtomic(ProfilePath, Json.Serialize(Defaults()));
        else Read<Profile>(ProfilePath);
        Directory.CreateDirectory(Path.Combine(Home, "logs"));
        WriteAtomic(StatePath, Json.Serialize(state));
        try {
            if (old != null) {
                old.Enabled = false;
                if (state.wasRunning && (int)old.GetInstances(0).Count > 0) old.Stop(0);
                Check(Wait(() => (int)old.GetInstances(0).Count == 0, 18), "原程序仍在运行，已取消切换。");
                Check(Wait(() => !Running(Previous), 18), "原版任务尚未停止。");
                Thread.Sleep(1200);
            }
            Register();
            Firewall(true);
            StartLan();
        } catch (Exception cause) {
            try {
                RemoveNew();
                RestoreOld();
                if (created && File.Exists(ProfilePath)) File.Delete(ProfilePath);
                File.Delete(StatePath);
            } catch (Exception rollback) {
                throw new Exception(cause.Message + "\n自动回退未完成，请保留安装目录并重试卸载。\n" + rollback.Message);
            }
            throw new Exception(cause.Message + (state.previous ? "\n已恢复原版任务设置。" : "\n未启用新的后台任务。"));
        }
    }

    internal static void Apply(Profile profile) {
        CheckIdle();
        string previous = File.Exists(ProfilePath) ? File.ReadAllText(ProfilePath, Utf8) : null;
        if (previous != null) WriteAtomic(ProfilePath + ".bak", previous);
        StopLan();
        try {
            WriteAtomic(ProfilePath, Json.Serialize(profile));
            StartLan();
        } catch (Exception cause) {
            StopLan();
            if (previous == null) File.Delete(ProfilePath);
            else WriteAtomic(ProfilePath, previous);
            StartLan();
            throw new Exception("新设置未生效，已恢复之前的配置。\n" + cause.Message);
        }
    }
    [STAThread]
    public static int Main(string[] args) {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool locked = false;
        using (var gate = new Mutex(false, @"Global\MFP-LAN-Settings-02-6BE7C9A4")) {
            try {
                try { locked = gate.WaitOne(0); } catch (AbandonedMutexException) { locked = true; }
                Check(locked, "请先关闭其他 MFP LAN 设置窗口或安装向导。");
                scheduler = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                scheduler.Connect();
                folder = scheduler.GetFolder(@"\");
                string cmd = args.FirstOrDefault() ?? "";
                if (cmd == "/install") { Install(); return 0; }
                LoadInstall();
                if (cmd == "/uninstall") {
                    if (state.previous && Get(Previous) == null) {
                        Check(MessageBox.Show("原版计划任务已不存在。继续卸载定制版将无法恢复原任务。继续吗？",
                            Product, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)
                            == DialogResult.Yes, "已取消卸载。");
                        state.previous = false;
                    }
                    if (state.previous) OldTask();
                    if (OwnedTask() != null && Running(TaskName)) {
                        info = new Info { queue = state.queue, data = state.data, ipp = state.ipp };
                        CheckIdle(true);
                    }
                    RemoveNew();
                    RestoreOld();
                    File.Delete(StatePath);
                } else {
                    Inspect();
                    using (var window = new SettingsWindow()) Application.Run(window);
                }
                return 0;
            } catch (Exception ex) {
                MessageBox.Show(ex.Message, Product, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            } finally { if (locked) gate.ReleaseMutex(); }
        }
    }
}
