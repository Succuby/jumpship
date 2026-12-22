// JumpShip-Setup.exe: copies JumpShip to Program Files, lets it through Windows Firewall on the local network only,
// adds shortcuts and an Apps & features entry. JumpShip-Setup.exe /S installs silently. The same file, copied next to the app, uninstalls it.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("JumpShip Setup")]
[assembly: AssemblyProduct("JumpShip")]
[assembly: AssemblyDescription("Installs JumpShip")]
[assembly: AssemblyCompany("Se.To. aka Succuby")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

static class Setup
{
    const string Version = "1.0.0", Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\JumpShip";
    static readonly string Dir = Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "JumpShip");
    static readonly string Exe = Path.Combine(Dir, "JumpShip.exe"), Remover = Path.Combine(Dir, "Uninstall.exe");
    static readonly string Menu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "JumpShip.lnk");
    static readonly string Desk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "JumpShip.lnk");

    [STAThread]
    static int Main(string[] args)
    {
        bool silent = args.Any(a => a.Equals("/S", StringComparison.OrdinalIgnoreCase));
        Application.EnableVisualStyles();
        if (args.Contains("--uninstall")) return Remove(silent);
        if (silent) { try { Install(true, s => { }); return 0; } catch { return 1; } }
        Application.Run(new SetupForm()); return 0;
    }

    static void Quiet(string exe, string args)
    {
        using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), args) { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit(30000);
    }

    static void CloseApp()
    {
        foreach (var p in Process.GetProcessesByName("JumpShip")) try { if (string.Equals(p.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(5000); } } catch { }
    }

    static void Extract(string res, string dest)
    {
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(res)) using (var f = File.Create(dest)) s.CopyTo(f);
    }

    static void Shortcut(string lnk)
    {
        dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); dynamic sc = sh.CreateShortcut(lnk);
        sc.TargetPath = Exe; sc.WorkingDirectory = Dir; sc.IconLocation = Exe + ",0"; sc.Description = "Move your apps and settings to a new PC"; sc.Save();
    }

    public static void Install(bool desktop, Action<string> say)
    {
        say("Copying JumpShip..."); CloseApp(); Directory.CreateDirectory(Dir);
        Extract("JumpShip.exe", Exe); Extract("LICENSE.txt", Path.Combine(Dir, "LICENSE.txt"));
        string me = Assembly.GetExecutingAssembly().Location; if (!string.Equals(me, Remover, StringComparison.OrdinalIgnoreCase)) File.Copy(me, Remover, true);
        say("Opening the gangway in Windows Firewall (local network only)...");
        Quiet("netsh.exe", "advfirewall firewall delete rule name=\"JumpShip\"");
        foreach (var r in new[] { "TCP localport=47811", "UDP localport=47810" })
            Quiet("netsh.exe", "advfirewall firewall add rule name=\"JumpShip\" dir=in action=allow program=\"" + Exe + "\" protocol=" + r + " remoteip=localsubnet profile=any");
        say("Adding shortcuts..."); Shortcut(Menu); if (desktop) Shortcut(Desk);
        using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var k = b.CreateSubKey(Key))
        {
            k.SetValue("DisplayName", "JumpShip"); k.SetValue("DisplayVersion", Version); k.SetValue("Publisher", "Se.To. aka Succuby");
            k.SetValue("DisplayIcon", Exe + ",0"); k.SetValue("InstallLocation", Dir); k.SetValue("URLInfoAbout", "https://github.com/Succuby/jumpship");
            k.SetValue("UninstallString", "\"" + Remover + "\" --uninstall"); k.SetValue("QuietUninstallString", "\"" + Remover + "\" --uninstall /S");
            k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord); k.SetValue("EstimatedSize", 600, RegistryValueKind.DWord);
        }
    }

    public static void Launch()
    {
        // Through Explorer, so the app starts with normal rights and not as admin like this installer.
        try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "\"" + Exe + "\"") { UseShellExecute = false }); } catch { }
    }

    static int Remove(bool silent)
    {
        if (!silent && MessageBox.Show("Remove JumpShip from this PC? The apps it brought over stay, and so do the backups of replaced files.", "JumpShip", MessageBoxButtons.YesNo) != DialogResult.Yes) return 1;
        CloseApp();
        try { Quiet("netsh.exe", "advfirewall firewall delete rule name=\"JumpShip\""); } catch { }
        foreach (var f in new[] { Menu, Desk, Exe, Path.Combine(Dir, "LICENSE.txt") }) try { File.Delete(f); } catch { }
        try { using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) b.DeleteSubKeyTree(Key, false); } catch { }
        if (!silent) MessageBox.Show("JumpShip is gone.", "JumpShip");
        // This file is still running, so a console command removes it (and the folder, if empty) a moment later.
        try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c ping -n 3 127.0.0.1 >nul & del \"" + Remover + "\" & rd \"" + Dir + "\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory }); } catch { }
        return 0;
    }
}

class SetupForm : Form
{
    static readonly Color Bg = Color.FromArgb(6, 13, 27), Ink = Color.FromArgb(232, 226, 208), Muted = Color.FromArgb(143, 163, 191), Cyan = Color.FromArgb(0, 229, 255);
    readonly Label title, body; readonly CheckBox desk, open; readonly Button go; bool done;

    public SetupForm()
    {
        SuspendLayout(); AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        Text = "JumpShip Setup"; ClientSize = new Size(480, 330); FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        BackColor = Bg; ForeColor = Ink; Font = new Font("Segoe UI", 10f);
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("jumpship.ico")) Icon = new Icon(s);
        Image img; using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("jumpship.png")) img = new Bitmap(s);
        var pic = new PictureBox { Image = img, SizeMode = PictureBoxSizeMode.Zoom, Bounds = new Rectangle(26, 24, 84, 84) };
        title = new Label { Text = "Install JumpShip", Font = new Font("Segoe UI Semibold", 19f), Bounds = new Rectangle(124, 30, 340, 42) };
        var ver = new Label { Text = "Version 1.0.0  \u00b7  bootybay.quest", ForeColor = Muted, Bounds = new Rectangle(128, 74, 330, 24) };
        body = new Label { Text = "Moves your apps, settings and logins from an old PC to a new one over Wi-Fi. Install it on both PCs. Setup also lets JumpShip through Windows Firewall, for your local network only.", ForeColor = Muted, Bounds = new Rectangle(28, 124, 424, 76) };
        desk = new CheckBox { Text = "Add a desktop shortcut", Checked = true, Bounds = new Rectangle(30, 202, 420, 26) };
        open = new CheckBox { Text = "Open JumpShip when done", Checked = true, Bounds = new Rectangle(30, 230, 420, 26) };
        go = new Button { Text = "Install", FlatStyle = FlatStyle.Flat, BackColor = Cyan, ForeColor = Bg, Font = new Font("Segoe UI Semibold", 12f), Bounds = new Rectangle(28, 268, 424, 44) };
        go.FlatAppearance.BorderSize = 0; go.Click += (s, e) => { if (done) Close(); else Run(); }; AcceptButton = go;
        Controls.AddRange(new Control[] { pic, title, ver, body, desk, open, go }); ResumeLayout(false); PerformLayout();
    }

    void Run()
    {
        go.Enabled = desk.Enabled = open.Enabled = false; title.Text = "Installing..."; bool d = desk.Checked;
        var t = new Thread(() =>
        {
            string err = null;
            try { Setup.Install(d, s => BeginInvoke((Action)(() => body.Text = s))); } catch (Exception ex) { err = ex.Message; }
            BeginInvoke((Action)(() =>
            {
                go.Enabled = done = true; go.Text = "Finish"; desk.Visible = open.Visible = false;
                title.Text = err == null ? "All aboard" : "That did not work";
                body.Text = err ?? "JumpShip is installed. Install it on the other PC too, then open it on both.";
                if (err == null && open.Checked) Setup.Launch();
            }));
        });
        t.SetApartmentState(ApartmentState.STA); t.IsBackground = true; t.Start();
    }
}
