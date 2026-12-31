// The installer and the uninstaller. Built by build.ps1 with the C# compiler that comes with Windows, so only C# 5 is available here.
// With the program packed inside it installs, without it it uninstalls.
//
//   Droplet-Setup-x.y.z.exe  [/silent] [/dir "folder"] [/nodesktop] [/nostart]
//   Uninstall.exe            [/silent] [/data]            /data also deletes settings and to-dos
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Setup
{
    const string Name = "水滴桌面", List = "install-files.txt", Packed = "payload";
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Droplet", RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly string Version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
    static readonly string Self = Assembly.GetExecutingAssembly().Location;

    [STAThread]
    static int Main(string[] a)
    {
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        bool silent = Has(a, "/silent"), installing = Assembly.GetExecutingAssembly().GetManifestResourceNames().Contains(Packed);
        try
        {
            if (installing)
            {
                if (!Environment.Is64BitOperatingSystem || Build() < 19041) throw new Exception("需要 64 位的 Windows 11，或内部版本 19041 以上的 Windows 10。");
                if (!silent) { Application.Run(new InstallForm(After(a, "/dir") ?? Suggested())); return 0; }
                var dir = Settle(After(a, "/dir") ?? Suggested()); Install(dir, !Has(a, "/nodesktop"), null); if (!Has(a, "/nostart") && Elsewhere(dir) == null) Launch(dir); return 0;
            }
            var from = After(a, "/from");
            if (from == null) return Hop(a);
            if (!File.Exists(Path.Combine(from, List))) throw new Exception("在这个文件夹里没有找到安装记录：\n" + from);
            if (!silent) { Application.Run(new UninstallForm(from)); return 0; }
            Uninstall(from, Has(a, "/data")); return 0;
        }
        catch (Exception e)
        {
            if (silent) File.WriteAllText(Path.Combine(Path.GetTempPath(), "Droplet-Setup.log"), e.ToString()); else MessageBox.Show(e.Message, Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
    }
    static bool Has(string[] a, string name) { return a.Any(x => x.Equals(name, StringComparison.OrdinalIgnoreCase)); }
    static string After(string[] a, string name) { int i = Array.FindIndex(a, x => x.Equals(name, StringComparison.OrdinalIgnoreCase)); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
    static int Build() { using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion")) { int n; return k != null && int.TryParse(k.GetValue("CurrentBuildNumber") as string, out n) ? n : 0; } }

    // ---- Where to ----
    /// <summary>Where it is installed now, or a folder of this user, which needs no administrator and lets the program keep its data beside it.</summary>
    static string Suggested()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey)) { var d = k == null ? null : k.GetValue("InstallLocation") as string; if (!string.IsNullOrEmpty(d) && Directory.Exists(d)) return d; }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Droplet");
    }
    /// <summary>Never spreads files among those of somebody else: a folder that is in use for something different gets one of our own inside it.</summary>
    internal static string Settle(string dir)
    {
        dir = Path.GetFullPath(dir.Trim().Trim('"')).TrimEnd('\\'); if (dir.EndsWith(":")) dir += "\\";
        if (Free(dir)) return dir; dir = Path.Combine(dir, "Droplet"); if (Free(dir)) return dir;
        throw new Exception("这个文件夹里已经有别的文件，请换一个：\n" + dir);
    }
    static bool Free(string dir)
    {
        if (!Directory.Exists(dir)) return true;
        return File.Exists(Path.Combine(dir, List)) || File.Exists(Path.Combine(dir, "Droplet.exe")) || File.Exists(Path.Combine(dir, "data", "settings.json")) || !Directory.EnumerateFileSystemEntries(dir).Any() && Path.GetPathRoot(dir) != dir;
    }

    // ---- The program while it runs ----
    static List<Process> Copies(Func<string, bool> wanted)
    {
        var l = new List<Process>();
        foreach (var p in Process.GetProcessesByName("Droplet")) { try { if (wanted(p.MainModule.FileName)) l.Add(p); } catch (System.ComponentModel.Win32Exception) { } catch (InvalidOperationException) { } }
        return l;
    }
    static bool Within(string file, string dir) { return file.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); }
    /// <summary>A copy that runs from another folder. Only one can run at a time.</summary>
    internal static string Elsewhere(string dir) { var p = Copies(f => !Within(f, dir)).FirstOrDefault(); return p == null ? null : Path.GetDirectoryName(p.MainModule.FileName); }
    /// <summary>Asks the program to leave, which also brings the Windows taskbar and icons back.</summary>
    static void Stop(string dir)
    {
        if (Copies(f => Within(f, dir)).Count == 0) return;
        using (var q = Process.Start(new ProcessStartInfo(Path.Combine(dir, "Droplet.exe"), "--restore") { UseShellExecute = false })) q.WaitForExit(15000);
        for (int i = 0; i < 40; i++) { if (Copies(f => Within(f, dir)).Count == 0) return; Thread.Sleep(250); }
        throw new Exception("水滴桌面还在运行，没能自动退出。请先点左上角的水滴图标，选「还原并退出」，再试一次。");
    }
    internal static void Launch(string dir) { Process.Start(new ProcessStartInfo(Path.Combine(dir, "Droplet.exe")) { WorkingDirectory = dir, UseShellExecute = true }); }

    // ---- Install ----
    internal static void Install(string dir, bool desktop, Action<double> progress)
    {
        Stop(dir); Directory.CreateDirectory(dir); var before = Listed(dir); long size = 0;
        using (var zip = new ZipArchive(Assembly.GetExecutingAssembly().GetManifestResourceStream(Packed), ZipArchiveMode.Read))
        {
            var files = zip.Entries.Where(e => e.Name != "").ToDictionary(e => e.FullName.Replace('/', '\\')); long all = files.Values.Sum(e => e.Length);
            // Written first, so that even an interrupted installation can be removed again.
            File.WriteAllLines(Path.Combine(dir, List), before.Union(files.Keys, StringComparer.OrdinalIgnoreCase));
            foreach (var f in files)
            {
                var to = Path.Combine(dir, f.Key); Directory.CreateDirectory(Path.GetDirectoryName(to)); Patiently(() => f.Value.ExtractToFile(to, true));
                size += f.Value.Length; if (progress != null) progress((double)size / all);
            }
            foreach (var old in before.Except(files.Keys, StringComparer.OrdinalIgnoreCase)) Remove(dir, old);
            File.WriteAllLines(Path.Combine(dir, List), files.Keys);
        }
        var exe = Path.Combine(dir, "Droplet.exe"); Link.Create(StartMenu, exe, dir); if (desktop) Link.Create(Desktop, exe, dir);
        using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            var u = "\"" + Path.Combine(dir, "Uninstall.exe") + "\"";
            k.SetValue("DisplayName", Name); k.SetValue("DisplayVersion", Version); k.SetValue("DisplayIcon", exe); k.SetValue("InstallLocation", dir); k.SetValue("UninstallString", u); k.SetValue("QuietUninstallString", u + " /silent");
            k.SetValue("EstimatedSize", (int)(size / 1024), RegistryValueKind.DWord); k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
    }
    static string StartMenu { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk"); } }
    static string Desktop { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk"); } }
    /// <summary>What an earlier installation put there. Anything that does not lie inside the folder is not ours to touch.</summary>
    static List<string> Listed(string dir)
    {
        var f = Path.Combine(dir, List); if (!File.Exists(f)) return new List<string>();
        return File.ReadAllLines(f).Where(x => x.Trim() != "" && !Path.IsPathRooted(x) && Within(Path.GetFullPath(Path.Combine(dir, x)), dir)).ToList();
    }

    // ---- Uninstall ----
    /// <summary>A program cannot delete itself, so the work is done by a copy in the temporary folder.</summary>
    static int Hop(string[] a)
    {
        var dir = Path.GetDirectoryName(Self); var copy = Path.Combine(Path.GetTempPath(), "Droplet-Uninstall-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe"); File.Copy(Self, copy);
        using (var p = Process.Start(new ProcessStartInfo(copy, "/from \"" + dir + "\" " + string.Join(" ", a)) { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() })) return 0;
    }
    /// <summary>Deletes only what was installed. Settings and to-dos stay unless they are to go as well.</summary>
    internal static void Uninstall(string dir, bool data)
    {
        Stop(dir); foreach (var f in Listed(dir)) Remove(dir, f); if (data && Directory.Exists(Path.Combine(dir, "data"))) Patiently(() => Directory.Delete(Path.Combine(dir, "data"), true));
        File.Delete(Path.Combine(dir, List)); if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Patiently(() => Directory.Delete(dir));
        foreach (var l in new[] { StartMenu, Desktop }) if (File.Exists(l) && Within(Link.Target(l), dir)) File.Delete(l);
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true)) { var v = k == null ? null : k.GetValue("Droplet") as string; if (v != null && Within(v.Trim('"'), dir)) k.DeleteValue("Droplet"); }
        bool ours; using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey)) ours = k != null && dir.Equals(k.GetValue("InstallLocation") as string, StringComparison.OrdinalIgnoreCase);
        if (ours) Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
    }
    static void Remove(string dir, string file)
    {
        var f = Path.Combine(dir, file); if (File.Exists(f)) Patiently(() => File.Delete(f));
        for (var d = Path.GetDirectoryName(f); Within(d, dir) && Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any(); d = Path.GetDirectoryName(d)) Directory.Delete(d);
    }
    /// <summary>Files of a program that has just ended, or that a virus scanner looks at, stay locked for a moment.</summary>
    static void Patiently(Action a)
    {
        for (int i = 0; ; i++) try { a(); return; } catch (Exception e) { if (i >= 20 || !(e is IOException || e is UnauthorizedAccessException)) throw; Thread.Sleep(250); }
    }
}

/// <summary>Shortcuts. The script object that is often used for this cannot write Chinese names on a Windows in another language.</summary>
static class Link
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr data, int flags); void GetIDList(out IntPtr id); void SetIDList(IntPtr id);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int size); void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int size); void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int size); void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetHotkey(out short k); void SetHotkey(short k); void GetShowCmd(out int c); void SetShowCmd(int c);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int size, out int i); void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s, int i);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string s, int r); void Resolve(IntPtr h, int flags); void SetPath([MarshalAs(UnmanagedType.LPWStr)] string s);
    }
    public static void Create(string link, string exe, string dir)
    {
        var l = (IShellLinkW)new ShellLink(); l.SetPath(exe); l.SetWorkingDirectory(dir); l.SetIconLocation(exe, 0); Directory.CreateDirectory(Path.GetDirectoryName(link)); ((IPersistFile)l).Save(link, true); Marshal.FinalReleaseComObject(l);
    }
    public static string Target(string link)
    {
        var l = (IShellLinkW)new ShellLink(); ((IPersistFile)l).Load(link, 0); var s = new StringBuilder(1024); l.GetPath(s, s.Capacity, IntPtr.Zero, 4); Marshal.FinalReleaseComObject(l); return s.ToString();
    }
}

/// <summary>What both windows share: a heading, room for a few controls, and two buttons.</summary>
abstract class Page : Form
{
    static readonly float scale = Scale();
    static float Scale() { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96; }
    /// <summary>A place given for 100 %. The automatic scaling of Windows Forms enlarged some labels twice.</summary>
    protected static Rectangle At(int x, int y, int w, int h) { return new Rectangle((int)(x * scale), (int)(y * scale), (int)(w * scale), (int)(h * scale)); }
    protected readonly Label Head = new Label { Bounds = At(28, 24, 464, 36), Font = new Font("Microsoft YaHei UI", 15f) }, Info = new Label { Bounds = At(30, 66, 460, 44), ForeColor = Color.FromArgb(90, 96, 104) };
    protected readonly ProgressBar Bar = new ProgressBar { Bounds = At(30, 206, 460, 8), Maximum = 1000, Visible = false };
    protected readonly Button Go = new Button { Bounds = At(284, 234, 100, 32) }, No = new Button { Bounds = At(390, 234, 100, 32), Text = "取消" };
    protected bool Busy;
    protected Page(string title)
    {
        AutoScaleMode = AutoScaleMode.None; Font = new Font("Microsoft YaHei UI", 9.5f); BackColor = Color.White; ClientSize = At(0, 0, 520, 286).Size;
        Text = title; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen; Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
        Controls.AddRange(new Control[] { Head, Info, Bar, Go, No }); AcceptButton = Go; CancelButton = No; No.Click += delegate { Close(); }; FormClosing += (s, e) => { if (Busy) e.Cancel = true; };
    }
    protected void Work(Action work, Action done)
    {
        Busy = true; Go.Enabled = No.Enabled = false; Bar.Visible = true;
        new Thread(() =>
        {
            Exception bad = null; try { work(); } catch (Exception e) { bad = e; }
            BeginInvoke((Action)(() => { Busy = false; Go.Enabled = No.Enabled = true; Bar.Visible = false; if (bad == null) done(); else MessageBox.Show(this, bad.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }));
        }) { IsBackground = true }.Start();
    }
}

sealed class InstallForm : Page
{
    readonly TextBox path = new TextBox { Bounds = At(30, 118, 366, 26) }; readonly Button browse = new Button { Bounds = At(402, 116, 88, 28), Text = "浏览…" };
    readonly CheckBox desktop = new CheckBox { Bounds = At(30, 156, 460, 26), Text = "在桌面放一个快捷方式", Checked = true }; bool finished; string dir;
    public InstallForm(string to) : base("安装水滴桌面")
    {
        Head.Text = "水滴桌面 " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3); Info.Text = "只为当前用户安装，不需要管理员权限。\n已经装过时会直接升级，设置和待办都会保留。"; path.Text = to; Go.Text = "安装";
        Controls.AddRange(new Control[] { path, browse, desktop }); ActiveControl = Go;
        browse.Click += delegate { using (var d = new FolderBrowserDialog { Description = "选择安装位置", SelectedPath = path.Text }) if (d.ShowDialog(this) == DialogResult.OK) path.Text = d.SelectedPath; };
        Go.Click += delegate
        {
            if (finished) { if (desktop.Checked) Setup.Launch(dir); Close(); return; }
            try { dir = path.Text = Setup.Settle(path.Text); } catch (Exception e) { MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            bool icon = desktop.Checked; path.Enabled = browse.Enabled = desktop.Enabled = false; Go.Text = "正在安装";
            Work(() => { try { Setup.Install(dir, icon, p => BeginInvoke((Action)(() => Bar.Value = (int)(p * 1000)))); } catch { BeginInvoke((Action)(() => { path.Enabled = browse.Enabled = desktop.Enabled = true; Go.Text = "重试"; })); throw; } }, Done);
        };
    }
    void Done()
    {
        finished = true; Head.Text = "安装完成"; path.Visible = browse.Visible = No.Visible = false; Go.Left = No.Left; Go.Text = "完成"; var other = Setup.Elsewhere(dir);
        Info.Bounds = At(30, 66, 460, 84); desktop.Enabled = true; desktop.Text = "现在启动水滴桌面"; desktop.Checked = desktop.Visible = other == null;
        Info.Text = other == null ? "以后可以从开始菜单打开，也可以在 Windows 的「已安装的应用」里卸载。" : "另一个文件夹里的水滴桌面正在运行，同时只能运行一个：\n" + other + "\n先退出它，再从开始菜单打开新装的这个。";
    }
}

sealed class UninstallForm : Page
{
    readonly CheckBox data = new CheckBox { Bounds = At(30, 118, 460, 26), Text = "同时删除设置和待办" };
    public UninstallForm(string dir) : base("卸载水滴桌面")
    {
        bool done = false; Head.Text = "卸载水滴桌面"; Info.Text = "会先退出程序，恢复任务栏和桌面图标，再删除：\n" + dir; Info.AutoEllipsis = true; Go.Text = "卸载"; Bar.Style = ProgressBarStyle.Marquee; Controls.Add(data);
        Go.Click += delegate
        {
            if (done) { Close(); return; }
            bool all = data.Checked; data.Enabled = false;
            Work(() => Setup.Uninstall(dir, all), () => { done = true; Head.Text = "已经卸载"; data.Visible = No.Visible = false; Go.Left = No.Left; Go.Text = "完成"; Info.Text = Directory.Exists(Path.Combine(dir, "data")) ? "设置和待办还留在：\n" + Path.Combine(dir, "data") : all ? "设置和待办也已删除。" : ""; });
        };
    }
}
