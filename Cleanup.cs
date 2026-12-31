using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using Microsoft.Win32;

internal sealed class OfficialPaused : Exception
{
    internal OfficialPaused(string message) : base(message) { }
}

internal sealed class Target
{
    public string Kind { get; set; }
    public string Title { get; set; }
    public string Detail { get; set; }
    public bool Selected { get; set; }
    public bool Editable { get { return Kind != "安装项" && Kind != "需复核"; } }
    public string Id, Exe, Args;
    public Target(string kind, string title, string detail, string id)
    {
        Kind = kind; Title = title; Detail = detail; Id = id;
        Selected = kind != "文档" && kind != "服务" && kind != "需复核";
    }
}

internal static class Cleanup
{
    internal static readonly string Win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    internal static string Store { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SWCleanup", "Reports"); } }
    internal static bool Admin { get { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } }
    internal static string Sys(string tool) { return Path.Combine(Environment.SystemDirectory, tool); }
    static readonly StringComparison CI = StringComparison.OrdinalIgnoreCase;
    const RegexOptions Ignore = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    const string Uninstall = @"\Microsoft\Windows\CurrentVersion\Uninstall";
    static readonly string[] Software = { @"SOFTWARE", @"SOFTWARE\WOW6432Node" };
    static readonly string[] Services = { "SolidWorks Flexnet Server", "SolidWorks Licensing Service" };
    static readonly string[] RunningApps = { "SLDWORKS", "SLDWORKSVisualize", "eDrawings", "SWComposer", "SLDWORKSInspection" };

    static string Read(RegistryKey key, string name) { return Convert.ToString(key.GetValue(name, "")); }
    static string Quote(string path) { return "\"" + path + "\""; }
    static void Apps(List<Target> list, RegistryKey hive, string software)
    {
        string path = software + Uninstall;
        using (var root = hive.OpenSubKey(path))
        {
            if (root == null) return;
            foreach (var name in root.GetSubKeyNames())
            using (var key = root.OpenSubKey(name))
            {
                if (key == null) continue;
                string title = Read(key, "DisplayName").Trim();
                if (!Regex.IsMatch(title, @"\bsolid\s*works\b", Ignore)) continue;
                var item = new Target("安装项", title, Read(key,"InstallLocation"), key.Name);
                string command = Read(key, "UninstallString");
                Guid product;
                var im = Regex.Match(command, "^\"([^\"]+)\"\\s+/remove\\s+\"([^\"]+)\"\\s*$", Ignore);
                if (hive == Registry.LocalMachine && Regex.IsMatch(Read(key,"Publisher"), @"solid\s*works|dassault", Ignore))
                {
                    if (Read(key,"WindowsInstaller") == "1" && Guid.TryParseExact(name, "B", out product))
                    {
                        item.Exe = Sys("msiexec.exe");
                        item.Args = "/x " + product.ToString("B") + " /passive /norestart";
                        item.Detail = "Windows Installer  ·  " + item.Detail;
                    }
                    else if (im.Success && name.StartsWith("SolidWorks Installation Manager ", CI))
                    {
                        var exe = Path.GetFullPath(im.Groups[1].Value);
                        var xml = Path.GetFullPath(im.Groups[2].Value);
                        if (exe.StartsWith(Path.Combine(Win, "SolidWorks", "IM_"), CI) &&
                            exe.EndsWith(@"\sldim\sldIM.exe", CI) &&
                            xml.Equals(Path.Combine(Path.GetDirectoryName(exe), "sldIM_installed.xml"), CI) &&
                            File.Exists(exe) && File.Exists(xml))
                        {
                            item.Exe = exe; item.Args = "/remove " + Quote(xml);
                            item.Detail = "官方安装管理程序  ·  " + item.Detail;
                        }
                    }
                }
                if (item.Exe == null) item.Detail = "请先在 Windows 的“已安装的应用”中卸载此项";
                list.Add(item);
            }
        }
    }

    internal static List<Target> Installed()
    {
        var result = new List<Target>();
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            foreach (string software in Software) Apps(result, hive, software);
        return result.OrderBy(i => i.Args != null && i.Args.StartsWith("/remove") ? 0 : 1)
                     .ThenBy(i => i.Title).ToList();
    }

    internal static bool IsManager(Target app)
    {
        return app.Id.IndexOf(@"\SolidWorks Installation Manager ", CI) >= 0 ||
            (app.Args != null && app.Args.StartsWith("/remove", CI));
    }
    internal static bool IsMain(Target app)
    {
        return IsManager(app) || Regex.IsMatch(app.Title,
            @"^SOLID\s*WORKS(?:\s+20\d\d)?(?:\s+(?:SP|Service Pack)\s*[\d.]+)?$", Ignore);
    }
    internal static Target Official(List<Target> apps)
    {
        return apps.FirstOrDefault(IsManager) ?? apps.FirstOrDefault(IsMain);
    }
    static readonly int Session = Process.GetCurrentProcess().SessionId;
    internal static bool ManagerActive()
    {
        var processes = Process.GetProcessesByName("sldIM");
        try
        {
            foreach (var process in processes)
            {
                try { if (process.SessionId == Session && !process.HasExited) return true; }
                catch (InvalidOperationException) { } // Already exited during enumeration.
                catch (System.ComponentModel.Win32Exception) { return true; }
            }
            return false;
        }
        finally { foreach (var process in processes) process.Dispose(); }
    }
    static void CheckClosed()
    {
        if (ManagerActive()) throw new OfficialPaused("安装管理程序仍在运行，请等待官方窗口关闭。");
        foreach (var name in RunningApps)
            if (Process.GetProcessesByName(name).Length > 0)
                throw new Exception("请先保存文件，等待或关闭 " + name + "，然后再试。");
    }

    // sldIM starts a second copy from the user's Temp directory. A launcher
    // exit or a brief gap between processes does not end the uninstall.
    internal static void WaitForOfficial(Func<bool> active, Func<bool> stillInstalled,
        int exitCode, Action<string> status, Action<int> delay)
    {
        const int interval = 400;
        int quiet = 0;
        bool verifying = false;
        status("等待官方安装管理程序退出，请在官方窗口完成操作。");
        while (true)
        {
            if (active())
            {
                if (verifying) status("官方安装管理程序仍在运行，正在等待退出…");
                quiet = -interval;
                verifying = false;
            }
            else if (quiet >= 3200)
            {
                CheckExit(exitCode);
                if (!verifying) status("正在核对卸载结果，请稍候…");
                verifying = true;
                if ((quiet - 3200) % 1200 == 0)
                {
                    bool remains = stillInstalled();
                    if (!active())
                    {
                        if (!remains) return;
                        if (quiet >= 12800)
                            throw new OfficialPaused("官方窗口已关闭，但主程序仍在安装列表中。已暂停扫描，请确认卸载是否完成。");
                    }
                    else quiet = -interval;
                }
            }
            delay(interval);
            quiet += interval;
        }
    }

    internal static List<Target> AfterOfficial(Func<List<Target>> installed, Func<Target,int> launch,
        Action<string> status, Func<List<Target>> scan, Func<bool> active, Action<int> delay, bool waitOnly)
    {
        if (waitOnly || active())
        {
            WaitForOfficial(active, () => installed().Any(IsMain), 0, status, delay);
            if (installed().Any(IsMain)) throw new OfficialPaused("仍检测到主程序，请先完成官方卸载。");
            status("正在扫描卸载残余…");
            return scan();
        }
        var first = installed();
        var managers = first.Where(IsManager).ToList();
        var queue = managers.Count > 0 ? managers : first.Where(IsMain).ToList();
        foreach (var item in queue)
        {
            var live = installed().FirstOrDefault(t => t.Id == item.Id);
            if (live == null) continue;
            if (live.Exe == null || item.Exe != live.Exe || item.Args != live.Args)
                throw new Exception("官方卸载入口缺失或发生变化。请在 Windows 的“已安装的应用”中完成卸载。");
            status("请在官方卸载窗口中完成操作  ·  " + live.Title);
            int code = launch(live);
            bool last = item == queue.Last();
            WaitForOfficial(active, () => installed().Any(t => t.Id == item.Id || (last && IsMain(t))),
                code, status, delay);
        }
        if (installed().Any(IsMain))
            throw new OfficialPaused("仍检测到 SOLIDWORKS 主程序。请完成官方卸载后重试。");
        status("正在扫描卸载残余…");
        return scan();
    }
    internal static List<Target> Begin(bool waitOnly, Action<string> status)
    {
        if (!Admin) throw new Exception("请以管理员身份运行。");
        return AfterOfficial(Installed, item => {
            CheckClosed();
            string args = IsManager(item) ? item.Args : item.Args.Replace(" /passive", "");
            return Run(item.Exe, args);
        }, status, Scan, ManagerActive, System.Threading.Thread.Sleep, waitOnly);
    }

    static void RegistryItems(List<Target> items, RegistryKey hive, string software)
    {
        foreach (var parent in new[] { software, software + @"\Classes" })
        using (var key = hive.OpenSubKey(parent))
        {
            if (key == null) continue;
            string pattern = parent == software ? @"^SolidWorks$" : @"^(?:SOLIDWORKS Installation Manager|SolidWorks|SldWorks)(?:\.[a-z0-9_-]+)*$";
            foreach (string name in key.GetSubKeyNames())
            {
                if (!Regex.IsMatch(name, pattern, Ignore)) continue;
                var id = key.Name + "\\" + name;
                items.Add(new Target("注册表", name, id, id));
            }
        }
    }

    static bool Exists(string path)
    {
        try { File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    internal static bool SafePath(string path)
    {
        var full = Path.GetFullPath(path).TrimEnd('\\');
        if (full.Length < 4 || full[1] != ':' || !full.Equals(path, CI) ||
            typeof(Cleanup).Assembly.Location.StartsWith(full + "\\", CI) ||
            Store.StartsWith(full + "\\", CI) || full.Equals(Store, CI)) return false;
        for (var dir = new DirectoryInfo(full); dir != null; dir = dir.Parent)
            if ((File.GetAttributes(dir.FullName) & FileAttributes.ReparsePoint) != 0) return false;
        return true;
    }

    static void Folders(List<Target> items, string root, string pattern, string kind)
    {
        if (String.IsNullOrWhiteSpace(root) || !Exists(root)) return;
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            string name = Path.GetFileName(dir);
            if (!Regex.IsMatch(name, pattern, Ignore) || items.Any(i => i.Id.Equals(dir, CI))) continue;
            bool safe = SafePath(dir);
            items.Add(new Target(safe ? kind : "需复核", name, dir, dir));
        }
    }
    static string Special(Environment.SpecialFolder folder) { return Environment.GetFolderPath(folder); }
    internal static List<Target> Scan()
    {
        CheckClosed();
        var result = Installed();
        if (result.Any(IsMain)) throw new Exception("请先完成官方卸载，再扫描残余。");
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
            string root = drive.RootDirectory.FullName;
            Folders(result, root, @"^SOLIDWORKS Data(?: \(\d+\)| \d{4})?$", "文档");
            foreach (string program in new[] { "Program Files", "Program Files (x86)" })
            {
                Folders(result, Path.Combine(root, program), @"^SOLIDWORKS Corp(?: \(\d+\))?$", "目录");
                Folders(result, Path.Combine(root, program, "Common Files"), @"^SOLIDWORKS Shared$", "目录");
            }
        }
        foreach (var folder in new[] { Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
                                     Environment.SpecialFolder.CommonApplicationData })
            Folders(result, Special(folder), @"^(SOLIDWORKS(?: Electrical| Corp)?|regid\.1995-09\.com\.solidworks)$", "目录");
        foreach (var folder in new[] { Environment.SpecialFolder.CommonDocuments, Environment.SpecialFolder.MyDocuments })
            Folders(result, Special(folder), @"^SOLIDWORKS(?:Composer| Downloads| Data| Electrical| \d{4})?$", "文档");
        foreach (var folder in new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Programs })
            Folders(result, Special(folder), @"^SOLIDWORKS(?: .+)?$", "目录");
        Folders(result, Path.Combine(Win, "SolidWorks"), @"^IM_[\d-]+(?: \(\d+\))?$", "目录");
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            foreach (string software in Software) RegistryItems(result, hive, software);
        foreach (var name in Services)
        using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name))
        {
            if (key != null) result.Add(new Target("服务", name, "可能供其他软件或电脑使用  ·  " + Read(key, "ImagePath"), key.Name));
        }
        Folders(result, Path.GetPathRoot(Win), "^SolidWorks_Flexnet_Server$", "服务");
        return result;
    }

    static int Run(string exe, string args)
    {
        using (var proc = Process.Start(new ProcessStartInfo(exe, args) {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe)
        }))
        {
            proc.WaitForExit();
            return proc.ExitCode;
        }
    }

    internal static void CheckExit(int code)
    {
        if (code == 0) return;
        if (code == 3010 || code == 1641) throw new OfficialPaused("需要重新启动电脑。重启后请重新扫描。");
        if (code == 1602) throw new OfficialPaused("已取消卸载，后续清理已暂停。");
        throw new Exception("卸载程序返回错误代码 " + code + "，后续清理已暂停。");
    }

    internal static void Backup(string id, string file)
    {
        if (Run(Sys("reg.exe"), "export " + Quote(id) + " " + Quote(file)) != 0 ||
            !File.Exists(file) || new FileInfo(file).Length < 20)
            throw new Exception("无法备份 " + id + "，已暂停。");
        using (var reader = File.OpenText(file))
            if (reader.ReadLine() != "Windows Registry Editor Version 5.00")
                throw new Exception("备份文件无效，已暂停。");
    }

    static void DeleteTree(string path)
    {
        var attrs = File.GetAttributes(path);
        if ((attrs & FileAttributes.ReparsePoint) != 0)
            throw new Exception("目录中有链接，已跳过 " + path);
        if ((attrs & FileAttributes.Directory) != 0)
        {
            foreach (var child in Directory.GetFileSystemEntries(path)) DeleteTree(child);
            Directory.Delete(path, false);
        }
        else
        {
            if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
            File.Delete(path);
        }
    }

    static bool Service(Target item) { return item.Kind == "服务" && Services.Contains(item.Title); }
    static void RemoveService(string name)
    {
        using (var service = new ServiceController(name))
        {
            if (service.Status != ServiceControllerStatus.Stopped)
            {
                if (service.DependentServices.Any(s => s.Status != ServiceControllerStatus.Stopped))
                    throw new Exception("有其他服务依赖 " + name);
                if (service.Status != ServiceControllerStatus.StopPending) service.Stop();
                service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
            }
        }
        if (Run(Sys("sc.exe"), "delete " + Quote(name)) != 0) throw new Exception("无法移除服务 " + name);
    }

    internal static void Apply(List<Target> selected, string folder, Action<string> status)
    {
        if (!Admin) throw new Exception("需要管理员权限。");
        CheckClosed();
        var current = Scan();
        if (current.Any(i => i.Kind == "安装项" && !selected.Any(j => j.Id == i.Id && j.Args == i.Args && j.Exe == i.Exe)))
            throw new Exception("安装信息已变化，请重新扫描。");
        var plan = current.Where(i => selected.Any(j => j.Id == i.Id && i.Kind == j.Kind && i.Detail == j.Detail)).ToList();
        if (plan.Count != selected.Count) throw new Exception("扫描结果已变化，请重新确认。");
        if (plan.Any(i => i.Kind == "安装项" && i.Exe == null))
            throw new Exception("有安装项需手动处理，请先在 Windows 的“已安装的应用”中卸载相应组件。");

        status("正在导出注册表备份…");
        int index = 0;
        foreach (var item in plan.Where(i => i.Kind == "注册表" || Service(i)))
        {
            string file = (++index).ToString("000") + ".reg";
            File.AppendAllText(Path.Combine(folder, "keys.txt"), file + "   " + item.Id + Environment.NewLine);
            Backup(item.Id, Path.Combine(folder, file));
        }

        foreach (var item in plan.Where(i => i.Kind == "安装项"))
        {
            var live = Installed().FirstOrDefault(i => i.Id == item.Id);
            if (live == null) continue;
            if (live.Args != item.Args || live.Exe != item.Exe) throw new Exception("卸载信息已更改，请重新扫描。");
            if (IsMain(live)) throw new Exception("请先完成官方卸载。");
            status("正在移除残留组件 " + item.Title);
            CheckExit(Run(live.Exe, live.Args));
            if (Installed().Any(i => i.Id == item.Id)) throw new Exception(item.Title + " 仍在安装列表中，清理已暂停。");
        }
        if (Installed().Count > 0) throw new Exception("仍有安装项，请重新扫描。");

        var remaining = Scan();
        var pending = remaining.Where(i => plan.Any(j => j.Id == i.Id && j.Kind == i.Kind && j.Detail == i.Detail)).ToList();
        var issues = new List<string>();
        foreach (var item in pending.OrderBy(i => Service(i) ? 0 : i.Kind == "注册表" ? 2 : 1))
        {
            try
            {
                status("正在清理 " + item.Title);
                if (Service(item)) RemoveService(item.Title);
                else if (item.Kind == "注册表")
                {
                    RegistryKey hive = item.Id.StartsWith("HKEY_CURRENT_USER\\", CI) ? Registry.CurrentUser : Registry.LocalMachine;
                    hive.DeleteSubKeyTree(item.Id.Substring(hive.Name.Length + 1), false);
                }
                else if (item.Kind == "目录" || item.Kind == "文档" || item.Kind == "服务")
                {
                    if (!SafePath(item.Id)) throw new Exception("目录为链接或受保护路径，已跳过。");
                    if (item.Kind == "服务" || item.Title.Equals("SOLIDWORKS Shared", CI))
                    {
                        string service = item.Kind == "服务" ? Services[0] : Services[1];
                        using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + service))
                            if (key != null) throw new Exception("许可服务仍然存在，已保留其目录。");
                    }
                    DeleteTree(item.Id);
                }
            }
            catch (Exception e)
            {
                issues.Add(item.Title + "  " + e.Message);
                status(issues.Last());
            }
        }
        if (issues.Count != 0) throw new Exception("有 " + issues.Count + " 项未清理，请查看记录。\n" + issues.First());
    }
}
