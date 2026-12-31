using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

[assembly: AssemblyTitle("SOLIDWORKS 卸载助手")]
[assembly: AssemblyVersion("2.1.0.0")]

internal class Desktop
{
    internal Window window;
    T UI<T>(string name) where T : class { return (T)window.FindName(name); }
    Button Btn(string name) { return UI<Button>(name); }
    TextBlock Label(string name) { return UI<TextBlock>(name); }
    ListBox rows;
    List<Target> data = new List<Target>();
    readonly string[] modes = { "全部", "安装项", "目录", "文档", "注册表", "服务" };
    readonly List<Button> filters = new List<Button>();
    string filter = "全部";
    bool busy, applying, scanned;

    [STAThread]
    public static int Main(string[] args)
    {
        if (!Cleanup.Admin) return 5;
        try
        {
            var app = new Application();
            app.DispatcherUnhandledException += (s,e) => { Error(e.Exception); e.Handled = true; };
            var ui = new Desktop();
            return app.Run(ui.window);
        }
        catch (Exception e) { Error(e); return 1; }
    }

    static void Error(Exception error)
    {
        string msg = error.GetBaseException().Message;
        try
        {
            Directory.CreateDirectory(Cleanup.Store);
            string file = Path.Combine(Cleanup.Store, "error.log");
            File.AppendAllText(file, DateTime.Now + "  " + error + Environment.NewLine);
            msg += "\n\n错误记录保存在\n" + file;
        }
        catch { }
        MessageBox.Show(msg, "SOLIDWORKS 卸载助手", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    internal Desktop()
    {
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Window.xaml"))
            window = (Window)XamlReader.Load(stream);
        var area = SystemParameters.WorkArea;
        window.MinHeight = Math.Min(window.MinHeight, area.Height);
        window.MinWidth = Math.Min(window.MinWidth, area.Width);
        window.Height = Math.Min(window.Height, area.Height);
        window.Width = Math.Min(window.Width, area.Width);
        if (area.Width < 800 || area.Height < 550) window.WindowState = WindowState.Maximized;
        rows = UI<ListBox>("Items");
        foreach (var mode in modes)
        {
            var button = new Button { Content = mode, Padding = new Thickness(10, 7, 10, 7), FontSize = 13 };
            button.Click += (sender, e) => { filter = mode; Refresh(); };
            filters.Add(button);
            UI<StackPanel>("Filters").Children.Add(button);
        }
        rows.AddHandler(CheckBox.ClickEvent, new RoutedEventHandler((s,e) => {
            if (e.OriginalSource is CheckBox) window.Dispatcher.BeginInvoke(new Action(Counts));
        }));
        Btn("Scan").Click += (s,e) => Begin(false);
        Btn("Begin").Click += (s,e) => Begin(true);
        Btn("Run").Click += (s,e) => Start();
        Btn("All").Click += (s,e) => SelectRows(true);
        Btn("None").Click += (s,e) => SelectRows(false);
        Btn("Logs").Click += (s,e) => {
            Directory.CreateDirectory(Cleanup.Store);
            Process.Start(new ProcessStartInfo(Cleanup.Store) { UseShellExecute = true });
        };
        Btn("Disk").Click += (s,e) => Disk();
        Btn("Registry").Click += (s,e) => Process.Start(Path.Combine(Cleanup.Win, "regedit.exe"));
        window.Closing += (s,e) => {
            if (applying) { e.Cancel = true; Status("正在处理，请等待当前操作结束。"); }
        };
        Refresh();
        ShowEntry();
    }

    bool hasOfficial;
    void ShowEntry()
    {
        try
        {
            if (Cleanup.ManagerActive())
            {
                hasOfficial = false;
                Label("Version").Text = "SOLIDWORKS 安装管理程序";
                Label("First").Text = "01　官方程序正在运行";
                Label("Instructions").Text = "请在官方窗口完成卸载。助手可以等待当前窗口关闭，无需重复启动。";
                Btn("Begin").Content = "等待当前卸载完成";
                Status("检测到已打开的安装管理程序。");
                return;
            }
            var app = Cleanup.Official(Cleanup.Installed());
            hasOfficial = app != null;
            Label("Version").Text = hasOfficial ? app.Title : "继续清理残余";
            Label("First").Text = hasOfficial ? "01　官方卸载" : "01　未检测到主程序";
            Label("Instructions").Text = hasOfficial ?
                "请先保存工作并关闭 SOLIDWORKS，在官方窗口中确认卸载。" :
                "如果你已完成官方卸载，可以继续扫描。";
            Btn("Begin").Content = hasOfficial ? "启动官方卸载" : "扫描卸载残余";
            Status(hasOfficial ? "请先完成官方卸载。助手会等候卸载结束，再扫描残余。" :
                "未找到主程序的卸载项，请确认已完成卸载。");
            if (hasOfficial && app.Exe == null) Btn("Begin").Content = "打开 Windows 已安装的应用";
        }
        catch (Exception e) { Status("无法读取官方入口。"); Error(e); }
    }

    void Disk()
    {
        string full = Cleanup.Sys("cleanmgr.exe");
        if (File.Exists(full)) Process.Start(full);
        else Process.Start(new ProcessStartInfo("ms-settings:storagesense") { UseShellExecute = true });
    }
    void Status(string text) { Label("Status").Text = text; Label("Status").ToolTip = text; }
    void Busy(bool value)
    {
        busy = value;
        UI<ProgressBar>("Progress").Visibility = busy ? Visibility.Visible : Visibility.Hidden;
        UI<ProgressBar>("Progress").IsIndeterminate = busy;
        foreach (var name in new[] { "Begin","Scan","Registry","Disk" }) Btn(name).IsEnabled = !busy;
        rows.IsEnabled = UI<CheckBox>("Auto").IsEnabled = !busy;
        Counts();
    }
    IEnumerable<Target> Visible() { return data.Where(t => filter == "全部" || t.Kind == filter); }
    void SelectRows(bool value)
    {
        foreach (var item in Visible().Where(t => t.Editable))
        {
            if (value && filter == "全部" && (item.Kind == "文档" || item.Kind == "服务")) continue;
            item.Selected = value;
        }
        rows.Items.Refresh();
        Counts();
    }
    void Counts()
    {
        int n = data.Count(t => t.Selected);
        int docs = data.Count(t => t.Selected && t.Kind == "文档");
        int services = data.Count(t => t.Selected && t.Kind == "服务");
        Label("Count").Text = String.Format("共 {0} 项，已选 {1} 项   ·   文档 {2} 项   ·   服务相关 {3} 项", data.Count,n,docs,services);
        Btn("Run").IsEnabled = !busy && n > 0;
        Btn("Run").Content = "清理所选残余";
        Btn("All").Content = filter == "全部" ? "选常规项" : "全选此类";
        Btn("All").IsEnabled = Btn("None").IsEnabled = !busy && Visible().Any(t => t.Editable);
    }
    void Refresh()
    {
        foreach (var name in new[] { "Tabs", "Scan", "Results", "Actions" })
            UI<FrameworkElement>(name).Visibility = scanned ? Visibility.Visible : Visibility.Collapsed;
        UI<Border>("Intro").Visibility = scanned ? Visibility.Collapsed : Visibility.Visible;
        for (int i=0; i<modes.Length; i++)
        {
            string m = modes[i];
            bool active = m == filter;
            var b = filters[i];
            b.Content = m + (scanned ? " " + data.Count(t => m == "全部" || t.Kind == m) : "");
            b.Background = active ? new SolidColorBrush(Color.FromRgb(43,81,167)) : Brushes.White;
            b.Foreground = active ? Brushes.White : new SolidColorBrush(Color.FromRgb(49,68,99));
        }
        var shown = Visible().ToList();
        rows.ItemsSource = shown;
        if (shown.Count > 0) rows.ScrollIntoView(shown[0]);
        UI<StackPanel>("Empty").Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (scanned)
        {
            Label("EmptyTitle").Text = "未发现相关项目";
            Label("EmptyHint").Text = "此分类在当前扫描范围内没有匹配项。";
        }
        Btn("Scan").Content = scanned ? "重新扫描" : "开始扫描";
        Counts();
    }

    async void Begin(bool fromHome)
    {
        if (busy) return;
        applying = true; Busy(true);
        try
        {
            bool attach = Cleanup.ManagerActive();
            var app = attach ? null : Cleanup.Official(Cleanup.Installed());
            if (!attach && app != null && (!fromHome || !hasOfficial))
            {
                scanned = false; ShowEntry(); return;
            }
            if (app != null && app.Exe == null)
            {
                Process.Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true });
                Status("请在 Windows 中完成官方卸载，然后返回这里重试。");
                Btn("Begin").Content = "重新检查卸载状态";
                return;
            }
            Status("正在检查卸载状态…");
            Btn("Begin").Content = app == null && !attach ? "正在扫描…" : "等待官方卸载完成…";
            data = await Task.Run(() => Cleanup.Begin(attach || app == null, message =>
                window.Dispatcher.Invoke(new Action(() => {
                    Status(message);
                    if (message.StartsWith("正在扫描")) Btn("Begin").Content = "正在扫描残余…";
                    else if (message.StartsWith("正在核对")) Btn("Begin").Content = "正在核对卸载结果…";
                    else Btn("Begin").Content = "等待官方卸载完成…";
                }))));
            scanned = true; filter = "全部";
            Status(data.Count == 0 ? "扫描完成，当前范围内没有匹配项。" :
                data.Any(t => t.Kind == "安装项") ? "仍有已注册的组件，将先卸载这些组件。请核对清理范围。" :
                "残余扫描完成。请核对待清理的项目。");
        }
        catch (OfficialPaused e)
        {
            data.Clear(); scanned = false; ShowEntry();
            Status(e.Message);
            Label("Instructions").Text = e.Message;
        }
        catch (Exception e)
        {
            data.Clear(); scanned = false; ShowEntry(); Status(e.Message); Error(e);
        }
        finally { applying = false; Busy(false); Refresh(); }
    }

    async void Start()
    {
        if (busy || !scanned || !Cleanup.Admin) return;
        var chosen = data.Where(t => t.Selected).ToList();
        if (chosen.Count == 0) return;
        var warning = "请先保存工作并关闭 SOLIDWORKS。选中的目录及其中所有文件将永久删除，无法从回收站恢复。仅注册表有备份。\n\n";
        warning += String.Join("     ", chosen.GroupBy(t => t.Kind).Select(g => g.Key + " " + g.Count()));
        var personal = chosen.Where(t => t.Kind == "文档" || t.Kind == "服务").ToArray();
        if (personal.Length > 0) warning += "\n\n包含下列文档或许可服务，可能影响其他电脑\n" +
            String.Join("\n", personal.Select(i => i.Title == "SolidWorks_Flexnet_Server" || i.Kind == "文档" ? i.Id : i.Title));
        warning += "\n\n确认继续吗？";
        if (MessageBox.Show(window, warning, "确认卸载与永久删除", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        applying = true; Busy(true);
        string folder = Path.Combine(Cleanup.Store, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
        string log = Path.Combine(folder, "run.log");
        bool done = false;
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllLines(log, chosen.Select(i => i.Kind + "  " + i.Title + "  " + i.Id));
            await Task.Run(() => Cleanup.Apply(chosen, folder, line => {
                File.AppendAllText(log, DateTime.Now + "  " + line + Environment.NewLine);
                window.Dispatcher.BeginInvoke(new Action(() => Status(line)));
            }));
            done = true;
        }
        catch (Exception e)
        {
            try { File.AppendAllText(log, e.Message + Environment.NewLine); } catch { }
            MessageBox.Show(window, e.Message, "清理未全部完成", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        try
        {
            data.Clear();
            data = await Task.Run(() => Cleanup.Scan());
            scanned = true; filter = "全部";
            int left = data.Count(t => chosen.Any(i => i.Id == t.Id));
            string message = (done ? "已复查" : "操作未完成，已复查") + "，所选项剩余 " + left + " 项，当前范围内共 " + data.Count + " 项。";
            Status(message);
            if (File.Exists(log)) File.AppendAllText(log, message + Environment.NewLine);
            if (done && UI<CheckBox>("Auto").IsChecked == true) Disk();
        }
        catch (Exception e) { Status("收尾或复查未完成，请重新扫描。"); Error(e); }
        finally { applying = false; Busy(false); Refresh(); }
    }
}
