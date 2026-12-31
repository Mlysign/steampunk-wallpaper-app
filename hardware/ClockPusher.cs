// The new clock (steampunk_clock_3d) is a page and asks for them itself: Battery is part of the JSON answer.
// Sends the battery values from data\battery.txt into the clock scene of Wallpaper Engine. Runs as one thread of DesktopWidgets.exe.
// A scene script cannot read values by itself, so they are pushed with wallpaper32.exe -control applyProperties:
//   when a value changed, a few seconds after the scene was saved (a reload sets every value back to 0), and every 30 seconds
//   anyway, so a restarted wallpaper never stays dark for long.
// Reads the devices with WidgetHelper.exe: "poll" once a minute, "quick" every few seconds in between (see Program.cs). Log: data\push-to-wallpaper.log.
// To push test numbers use tools\push-to-wallpaper.ps1 -Test. C# 5.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

static class ClockPusher
{
    const string Engine = @"C:\Program Files (x86)\Steam\steamapps\common\wallpaper_engine\";
    const string Scene = Engine + @"projects\myprojects\minimalistic_gra_dwtest\";
    const int PollSeconds = 60, RepushSeconds = 30;
    static readonly string[] Names = { "keyboard", "mouse", "headset", "microphone" };
    // The folder with config and data, same rule as FindRoot in Program.cs
    public static readonly string Root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\config\" + Environment.MachineName + ".ini")) ? @"..\.." : ".."));
    static readonly string Values = Path.Combine(Root, @"data\battery.txt"), LogFile = Path.Combine(Root, @"data\push-to-wallpaper.log");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string lastError = "";
    static readonly Dictionary<string, int[]> good = new Dictionary<string, int[]>(); static readonly Dictionary<string, int> missed = new Dictionary<string, int>();
    public static volatile string Battery = "{}";      // {"keyboard":[percent or -1, charging 0/1],...}

    public static void Start() { var t = new Thread(Loop); t.IsBackground = true; t.Start(); }

    static void Log(string s)
    {
        try { File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Inv) + "  " + s + "\r\n"); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
    static void Run(string exe, string arguments, int seconds)
    {
        // one raw argument string: Wallpaper Engine wants plain quotes
        var i = new ProcessStartInfo(exe, arguments); i.UseShellExecute = false; i.CreateNoWindow = true; i.WorkingDirectory = Root;
        using (var p = Process.Start(i))
            if (!p.WaitForExit(seconds * 1000)) { try { p.Kill(); } catch (InvalidOperationException) { } throw new Exception(Path.GetFileName(exe) + " did not end within " + seconds + " s"); }
    }
    static string Stamp()
    {
        string s = ""; foreach (string f in new[] { "scene.json", "project.json" }) if (File.Exists(Scene + f)) s += File.GetLastWriteTimeUtc(Scene + f).Ticks + "/";
        return s;
    }
    /// Percent and charging per device from battery.txt. A device that is not "ok" (offline, missing) counts as off, -1.
    public static Dictionary<string, int[]> Read()
    {
        var kv = new Dictionary<string, string>(); var r = new Dictionary<string, int[]>(); var s = new StringBuilder();
        foreach (string l in File.ReadAllLines(Values)) { int i = l.IndexOf('='); if (i > 0) kv[l.Substring(0, i)] = l.Substring(i + 1); }
        foreach (string d in Names)
        {
            string v; bool ok = kv.TryGetValue(d + ".state", out v) && v == "ok"; int pc = -1;
            if (ok && !(kv.TryGetValue(d + ".percent", out v) && int.TryParse(v, NumberStyles.Integer, Inv, out pc))) pc = -1;
            r[d] = new[] { pc, ok && kv.TryGetValue(d + ".charging", out v) && v == "1" ? 1 : 0 };
            // one read without an answer is no reason to go dark, the next one follows in a few seconds
            if (r[d][0] >= 0) { good[d] = r[d]; missed[d] = 0; } else if (good.ContainsKey(d) && ++missed[d] < 3) r[d] = good[d];
            s.Append((s.Length > 0 ? "," : "") + "\"" + d + "\":[" + r[d][0] + "," + r[d][1] + "]");
        }
        Battery = "{" + s + "}"; return r;
    }
    static bool None()
    {
        try { int n = 0; foreach (string l in File.ReadAllLines(Values)) { int i = l.IndexOf(".state="); if (i > 0) { if (l.Substring(i + 7) != "missing") return false; n++; } } return n > 0; }
        catch (IOException) { return false; }
    }
    static void Loop()
    {
        string engine = Engine + "wallpaper32.exe", last = "", stamp = ""; DateTime pushed = DateTime.MinValue, polled = DateTime.MinValue;
        bool push = HardwareMonitor.port == 47810 && File.Exists(engine) && Directory.Exists(Scene);                       // the old clock scene is on this PC
        while (true)
        {
            try
            {
                bool all = (DateTime.UtcNow - polled).TotalSeconds >= PollSeconds; if (all) polled = DateTime.UtcNow;
                Run(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WidgetHelper.exe"), all ? "poll" : "quick", 60);
                var level = new StringBuilder(); var charge = new StringBuilder(); var note = new StringBuilder(); var now = Read();
                foreach (string d in Names)
                {
                    int pc = now[d][0]; bool chg = now[d][1] == 1;
                    level.Append("\"dw_" + d + "\":" + ((pc + 1) / 128.0).ToString("0.0000000", Inv) + ","); charge.Append((charge.Length > 0 ? "," : "") + "\"dw_chg_" + d + "\":" + (chg ? 1 : 0));
                    note.Append((note.Length > 0 ? " " : "") + d + "=" + pc + (chg ? "+" : ""));
                }
                string key = note.ToString(), st = Stamp(); bool saved = st != stamp; if (saved && stamp != "") Thread.Sleep(4000); stamp = st;
                if (!push) last = key;
                else if (key != last || saved || (DateTime.UtcNow - pushed).TotalSeconds >= RepushSeconds)
                {
                    Run(engine, "-control applyProperties -properties RAW~({" + level + charge + "})~END", 30);
                    if (key != last || saved) Log(key); last = key; pushed = DateTime.UtcNow;
                }
                lastError = "";
            }
            catch (Exception e) { if (e.Message != lastError) Log("error: " + e.Message); lastError = e.Message; }      // the same error is written once
            Thread.Sleep(None() ? 60000 : 3000);                     // no known device on this PC: once a minute is enough to notice one
        }
    }
}
