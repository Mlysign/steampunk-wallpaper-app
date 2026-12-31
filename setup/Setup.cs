// The one file people download: installs, updates and removes the app. Everything it installs is inside of it (build.ps1 puts it there).
//   SteampunkWallpaperApp-Setup.exe                opens a small window
//   ... --quiet                                    installs or updates without a window
//   ... --remove [--quiet]                         removes everything again. Windows' list of apps calls this
//   ... --dir <folder> --test                      installs somewhere else under a name of its own, without autostart (for tests)
// Goes into %LOCALAPPDATA%\Programs\SteampunkWallpaperApp, so it needs no admin rights. C# 5.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Steampunk Wallpaper App")]
[assembly: AssemblyProduct("Steampunk Wallpaper App")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

static class Setup
{
    const string Title = "Steampunk Wallpaper App", SetupName = "Setup.exe", Page = "https://github.com/Mlysign/steampunk-wallpaper-app";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static string key = "SteampunkWallpaperApp", dir; static bool test, quiet;
    static string UninstallKey { get { return @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + key; } }
    static string Exe { get { return Path.Combine(dir, @"bin\DesktopWidgets.exe"); } }
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    static bool Installed { get { return File.Exists(Exe); } }

    /// Ends the app, but only the copy in this folder.
    static void Stop()
    {
        foreach (string name in new[] { "DesktopWidgets", "WidgetHelper" })
            foreach (Process p in Process.GetProcessesByName(name))
                using (p)
                    try { if (string.Equals(Path.GetDirectoryName(p.MainModule.FileName), Path.Combine(dir, "bin"), StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(5000); } }
                    catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
    }
    static void Unpack(string resource, string file, bool keep)
    {
        if (keep && File.Exists(file)) return; Directory.CreateDirectory(Path.GetDirectoryName(file));
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)) { if (s == null) throw new IOException(resource + " is missing in this file"); using (var f = File.Create(file)) s.CopyTo(f); }
    }
    static void Install()
    {
        Stop();
        Unpack("DesktopWidgets.exe", Exe, false); Unpack("WidgetHelper.exe", Path.Combine(dir, @"bin\WidgetHelper.exe"), false);
        Unpack("default.ini", Path.Combine(dir, @"config\default.ini"), true);                 // somebody may have changed it
        Directory.CreateDirectory(Path.Combine(dir, "data"));
        string me = Assembly.GetExecutingAssembly().Location, copy = Path.Combine(dir, SetupName); if (!string.Equals(me, copy, StringComparison.OrdinalIgnoreCase)) File.Copy(me, copy, true);
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            string extra = test ? " --test --dir \"" + dir + "\"" : "", version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            k.SetValue("DisplayName", test ? Title + " (test)" : Title); k.SetValue("DisplayVersion", version); k.SetValue("Publisher", "Mlysign"); k.SetValue("DisplayIcon", copy); k.SetValue("URLInfoAbout", Page);
            k.SetValue("InstallLocation", dir); k.SetValue("UninstallString", "\"" + copy + "\" --remove" + extra); k.SetValue("QuietUninstallString", "\"" + copy + "\" --remove --quiet" + extra);
            k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1); k.SetValue("EstimatedSize", 200);
        }
        if (!test) using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey)) k.SetValue(key, "\"" + Exe + "\"");
        var i = new ProcessStartInfo(Exe); i.UseShellExecute = false; i.WorkingDirectory = dir; using (Process.Start(i)) { }
    }
    static void Remove()
    {
        Stop();
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true)) if (k != null && !test) k.DeleteValue(key, false);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
        // only what the installer or the app made, never the whole folder blindly
        foreach (string f in new[] { @"bin\DesktopWidgets.exe", @"bin\WidgetHelper.exe", @"config\default.ini" }) Delete(Path.Combine(dir, f));
        string data = Path.Combine(dir, "data"); if (Directory.Exists(data)) foreach (string f in Directory.GetFiles(data)) Delete(f);
        foreach (string d in new[] { "bin", "config", "data" }) DeleteEmpty(Path.Combine(dir, d));
        string me = Assembly.GetExecutingAssembly().Location, copy = Path.Combine(dir, SetupName);
        if (!string.Equals(me, copy, StringComparison.OrdinalIgnoreCase)) { Delete(copy); DeleteEmpty(dir); return; }
        // a running file cannot delete itself, so the command prompt does it a moment later
        var i = new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & del \"" + copy + "\" & rd \"" + dir + "\""); i.UseShellExecute = false; i.CreateNoWindow = true; i.WorkingDirectory = Path.GetTempPath(); using (Process.Start(i)) { }
    }
    static void Delete(string f) { for (int i = 0; i < 10; i++) try { File.Delete(f); return; } catch (DirectoryNotFoundException) { return; } catch (IOException) { Thread.Sleep(200); } catch (UnauthorizedAccessException) { Thread.Sleep(200); } }
    static void DeleteEmpty(string d) { try { if (Directory.Exists(d)) Directory.Delete(d); } catch (IOException) { } }

    /// Does the app answer? Asks like the wallpaper does.
    static bool Answers()
    {
        for (int i = 0; i < 12; i++)
        {
            try { var q = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:47810/"); q.Timeout = 1000; q.Proxy = null; using (var a = (HttpWebResponse)q.GetResponse()) if (a.StatusCode == HttpStatusCode.OK) return true; }
            catch (WebException) { }
            Application.DoEvents(); Thread.Sleep(400);
        }
        return false;
    }
    static Form Window()
    {
        var f = new Form { Text = Title, ClientSize = new Size(470, 236), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterScreen, BackColor = Color.White, AutoScaleMode = AutoScaleMode.None, Font = new Font("Segoe UI", 9.75f) };
        var head = new Label { Location = new Point(22, 18), Size = new Size(426, 28), Font = new Font("Segoe UI Semibold", 13f) };
        var text = new Label { Location = new Point(24, 54), Size = new Size(424, 116) };
        var go = new Button { Location = new Point(236, 188), Size = new Size(102, 32) }; var second = new Button { Location = new Point(346, 188), Size = new Size(102, 32) };
        var link = new LinkLabel { Text = "What it does, and the source code", Location = new Point(22, 195), AutoSize = true }; link.LinkClicked += delegate { Process.Start(Page); };
        f.Controls.AddRange(new Control[] { head, text, go, second, link }); f.AcceptButton = go; using (Graphics g = f.CreateGraphics()) f.Scale(new SizeF(g.DpiX / 96, g.DpiX / 96));
        Action closing = delegate { go.Visible = false; second.Text = "Close"; second.Enabled = true; };
        bool was = Installed, done = false; Action first = Install;
        if (was) { head.Text = "The app is already installed"; text.Text = "\"Update\" puts this version in its place and starts it again.\n\n\"Remove\" takes the app off this PC. The wallpaper then follows your music."; go.Text = "Update"; second.Text = "Remove"; }
        else { head.Text = "Hardware values for your wallpaper"; text.Text = "This small app reads CPU, graphics card, memory, network and drives, and passes them to the steampunk wallpaper. It runs in the background and starts with Windows.\n\nIt sends nothing to the internet. You can remove it in the Windows settings, under Installed apps."; go.Text = "Install"; second.Text = "Cancel"; }
        go.Click += delegate
        {
            go.Enabled = second.Enabled = false; head.Text = "One moment"; text.Text = ""; f.Refresh(); done = true;
            try { first(); bool ok = Answers(); head.Text = ok ? "Done" : "Installed, but the app does not answer"; text.Text = ok ? "The wallpaper shows your hardware in a few seconds. You can close this window and delete the downloaded file." : "Restart Windows and look at the wallpaper again. If it still follows the music, a security program may be blocking the app."; }
            catch (Exception e) { head.Text = "That did not work"; text.Text = e.Message; }
            closing();
        };
        second.Click += delegate
        {
            if (done || !was) { f.Close(); return; } go.Enabled = second.Enabled = false; done = true;
            try { Remove(); head.Text = "The app is removed"; text.Text = "The wallpaper follows your music again."; } catch (Exception e) { head.Text = "That did not work"; text.Text = e.Message; }
            closing();
        };
        return f;
    }
    [STAThread]
    static int Main(string[] args)
    {
        bool remove = false; dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\SteampunkWallpaperApp"); string shot = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--quiet") quiet = true; else if (args[i] == "--remove") remove = true; else if (args[i] == "--test") { test = true; key += "Test"; }
            else if (args[i] == "--dir" && i + 1 < args.Length) dir = Path.GetFullPath(args[++i]); else if (args[i] == "--picture" && i + 1 < args.Length) shot = args[++i];
        }
        SetProcessDPIAware(); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        if (shot != null) { using (Form f = Window()) { f.ShowInTaskbar = false; f.Opacity = 0; f.Show(); using (var b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size)); b.Save(shot); } } return 0; }        // picture of the window, for checks
        try
        {
            if (remove)
            {
                if (!quiet && MessageBox.Show("Remove the app? The wallpaper then follows your music.", Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return 1;
                Remove(); if (!quiet) MessageBox.Show("The app is removed.", Title); return 0;
            }
            if (quiet) { Install(); return 0; }
        }
        catch (Exception e) { if (!quiet) MessageBox.Show(e.Message, Title); else Console.Error.WriteLine(e.Message); return 2; }
        Application.Run(Window()); return 0;
    }
}
