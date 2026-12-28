// WidgetHelper: reads the devices and the audio state once, then ends.
//
//   WidgetHelper poll            read batteries and audio state, write data\battery.txt and data\audio.txt
//   WidgetHelper quick           same, but leaves alone every wireless device that answered last time (for a check every few seconds)
//   WidgetHelper audio           read audio state only, write data\audio.txt
//   WidgetHelper toggle          switch between headset and speakers
//   WidgetHelper set headset     switch to the headset
//   WidgetHelper set speakers    switch to speakers plus desk microphone
//   WidgetHelper default output "name part"   make one output the Windows default
//   WidgetHelper default input "name part"    make one input the Windows default
//   WidgetHelper list            print the HID collections and audio endpoints it can see
//
// Options: --root <folder>  project folder (default: the folder above bin)
//          --verbose        print the debug log to the console as well
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace DesktopWidgets.Helper
{
    public static class Program
    {
        static string root;
        static bool verbose;
        static readonly List<string> debugLines = new List<string>();

        static void Log(string line)
        {
            debugLines.Add(DateTime.Now.ToString("HH:mm:ss.fff") + " " + line);
            if (verbose)
            {
                Console.WriteLine("  " + line);
            }
        }

        // ------------------------------------------------------------ files
        static Dictionary<string, string> ReadKeyValues(string path)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(path))
            {
                return map;
            }
            string section = "";
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#')
                {
                    continue;
                }
                if (line[0] == '[' && line[line.Length - 1] == ']')
                {
                    section = line.Substring(1, line.Length - 2).Trim() + ".";
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }
                map[section + line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            return map;
        }

        static void WriteKeyValues(string path, List<KeyValuePair<string, string>> pairs)
        {
            StringBuilder sb = new StringBuilder();
            foreach (KeyValuePair<string, string> p in pairs)
            {
                sb.Append(p.Key).Append('=').Append(p.Value).Append("\r\n");
            }
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    File.Copy(tmp, path, true);
                    File.Delete(tmp);
                    return;
                }
                catch (IOException)
                {
                    Thread.Sleep(50);
                }
            }
        }

        static string Get(Dictionary<string, string> map, string key, string fallback)
        {
            string value;
            if (map.TryGetValue(key, out value) && value.Length > 0)
            {
                return value;
            }
            return fallback;
        }

        static void Add(List<KeyValuePair<string, string>> list, string key, object value)
        {
            list.Add(new KeyValuePair<string, string>(key, Convert.ToString(value, CultureInfo.InvariantCulture)));
        }

        static Dictionary<string, string> LoadConfig()
        {
            string own = Path.Combine(root, "config", Environment.MachineName + ".ini");
            string fallback = Path.Combine(root, "config", "default.ini");
            string path = File.Exists(own) ? own : fallback;
            Log("config: " + path + (File.Exists(path) ? "" : " (missing, using built-in defaults)"));
            return ReadKeyValues(path);
        }

        // -------------------------------------------------------- batteries
        static readonly string[] Slots = new string[] { "keyboard", "mouse", "headset", "microphone" };

        static string DefaultDevice(string slot)
        {
            switch (slot)
            {
                case "keyboard": return "razer:02C9:FF";
                case "mouse": return "razer:00C5:1F";
                case "headset": return "logitech:0B1F";
                case "microphone": return "maono:040E";
            }
            return "";
        }

        static string VendorId(string driver)
        {
            switch (driver)
            {
                case "razer": return "1532";
                case "logitech": return "046d";
                case "maono": return "352f";
            }
            return null;
        }

        static void PollBatteries(Dictionary<string, string> config, bool quick)
        {
            string file = Path.Combine(root, "data", "battery.txt");
            Dictionary<string, string> previous = ReadKeyValues(file);
            DateTime now = DateTime.Now;

            List<string> vendors = new List<string>();
            Dictionary<string, string[]> specs = new Dictionary<string, string[]>();
            foreach (string slot in Slots)
            {
                string[] parts = Get(config, "Devices." + slot, DefaultDevice(slot)).Split(':');
                specs[slot] = parts;
                string vendor = VendorId(parts[0].Trim().ToLowerInvariant());
                if (vendor != null && !vendors.Contains(vendor))
                {
                    vendors.Add(vendor);
                }
            }

            List<HidInfo> hid = Hid.List(vendors.ToArray());
            Log(hid.Count + " HID collections");

            List<KeyValuePair<string, string>> output = new List<KeyValuePair<string, string>>();
            Add(output, "updated", now.ToString("s"));
            foreach (string slot in Slots)
            {
                string[] parts = specs[slot];
                string driver = parts[0].Trim().ToLowerInvariant();
                Reading reading = new Reading();
                bool keep = false;
                try
                {
                    int pid = parts.Length > 1 ? int.Parse(parts[1].Trim(), NumberStyles.HexNumber) : 0;
                    // Asking a wireless device every few seconds could keep it awake. The microphone has no sleep, and
                    // a cable that comes or goes shows in the USB list without asking anything.
                    keep = quick && (driver == "razer" || driver == "logitech") && Get(previous, slot + ".state", "") == "ok"
                        && Get(previous, slot + ".charging", "0") == "0" && Devices.Present(hid, driver, pid) && !Devices.OnCable(hid, driver, pid);
                    if (keep)
                    {
                        reading.State = "ok";
                        reading.Percent = int.Parse(Get(previous, slot + ".percent", "-1"));
                        reading.Note = Get(previous, slot + ".note", "");
                    }
                    else if (driver == "razer")
                    {
                        int tid = parts.Length > 2 ? int.Parse(parts[2].Trim(), NumberStyles.HexNumber) : -1;
                        reading = Devices.ReadRazer(hid, pid, tid, Log);
                    }
                    else if (driver == "logitech")
                    {
                        reading = Devices.ReadLogitechHeadset(hid, pid, Log);
                    }
                    else if (driver == "maono")
                    {
                        reading = Devices.ReadMaono(hid, pid, Log);
                    }
                    else
                    {
                        reading.Note = driver.Length == 0 || driver == "none" ? "not configured" : "unknown driver " + driver;
                    }
                }
                catch (Exception ex)
                {
                    reading.Note = ex.Message.Trim();
                }

                if (reading.State == "ok" && reading.ChargeUnknown && !reading.Charging)
                {
                    reading.Charging = Get(previous, slot + ".charging", "0") == "1";
                }
                int percent = reading.Percent;
                string seen = now.ToString("s");
                if (reading.State != "ok" || keep)
                {
                    // Keep the last value that was read, the skin shows it as stale.
                    int.TryParse(Get(previous, slot + ".percent", "-1"), out percent);
                    seen = Get(previous, slot + ".seen", "");
                }
                int age = -1;
                DateTime seenTime;
                if (DateTime.TryParse(seen, CultureInfo.InvariantCulture, DateTimeStyles.None, out seenTime))
                {
                    age = (int)Math.Max(0, (now - seenTime).TotalMinutes);
                }

                Add(output, slot + ".state", reading.State);
                Add(output, slot + ".percent", percent);
                Add(output, slot + ".charging", reading.Charging ? 1 : 0);
                Add(output, slot + ".seen", seen);
                Add(output, slot + ".age", age);
                Add(output, slot + ".note", reading.Note);
                Console.WriteLine("{0,-11} {1,-8} {2,3}%  charging={3}  {4}", slot, reading.State, percent, reading.Charging ? 1 : 0, reading.Note);
            }
            WriteKeyValues(file, output);
        }

        // ------------------------------------------------------------ audio
        static bool Matches(Endpoint e, string pattern)
        {
            return e != null && pattern.Length > 0 && e.Name.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static Endpoint FindActive(List<Endpoint> all, bool output, string pattern)
        {
            foreach (Endpoint e in all)
            {
                if (e.IsOutput == output && e.Active && Matches(e, pattern))
                {
                    return e;
                }
            }
            return null;
        }

        static Endpoint FindDefault(List<Endpoint> all, bool output)
        {
            foreach (Endpoint e in all)
            {
                if (e.IsOutput == output && e.IsDefault)
                {
                    return e;
                }
            }
            return null;
        }

        static string CurrentMode(Dictionary<string, string> config, List<Endpoint> all)
        {
            Endpoint current = FindDefault(all, true);
            if (Matches(current, Get(config, "Audio.HeadsetOutput", "")))
            {
                return "headset";
            }
            if (Matches(current, Get(config, "Audio.SpeakersOutput", "")))
            {
                return "speakers";
            }
            return "other";
        }

        static void WriteAudio(Dictionary<string, string> config, string error)
        {
            List<Endpoint> all = Audio.List();
            Endpoint output = FindDefault(all, true);
            Endpoint input = FindDefault(all, false);
            string mode = CurrentMode(config, all);
            string wantedInput = mode == "headset" ? Get(config, "Audio.HeadsetInput", "") : Get(config, "Audio.SpeakersInput", "");

            // A failed switch stays visible for a few seconds, even if a status run comes in between.
            string errorAt = DateTime.Now.ToString("s");
            if (string.IsNullOrEmpty(error))
            {
                errorAt = "";
                Dictionary<string, string> previous = ReadKeyValues(Path.Combine(root, "data", "audio.txt"));
                DateTime previousAt;
                if (Get(previous, "error", "").Length > 0
                    && DateTime.TryParse(Get(previous, "errorAt", ""), CultureInfo.InvariantCulture, DateTimeStyles.None, out previousAt)
                    && (DateTime.Now - previousAt).TotalSeconds < 8)
                {
                    error = previous["error"];
                    errorAt = previous["errorAt"];
                }
            }

            List<KeyValuePair<string, string>> pairs = new List<KeyValuePair<string, string>>();
            Add(pairs, "updated", DateTime.Now.ToString("s"));
            Add(pairs, "mode", mode);
            Add(pairs, "output", output == null ? "" : output.Name);
            Add(pairs, "input", input == null ? "" : input.Name);
            Add(pairs, "inputMatches", mode != "other" && Matches(input, wantedInput) ? 1 : 0);
            Add(pairs, "headset.available", FindActive(all, true, Get(config, "Audio.HeadsetOutput", "")) != null ? 1 : 0);
            Add(pairs, "speakers.available", FindActive(all, true, Get(config, "Audio.SpeakersOutput", "")) != null ? 1 : 0);
            Add(pairs, "error", error ?? "");
            Add(pairs, "errorAt", errorAt);
            WriteKeyValues(Path.Combine(root, "data", "audio.txt"), pairs);
            Console.WriteLine("audio mode={0}  output={1}  input={2}{3}", mode, output == null ? "-" : output.Name, input == null ? "-" : input.Name, string.IsNullOrEmpty(error) ? "" : "  ERROR: " + error);
        }

        static string SwitchAudio(Dictionary<string, string> config, string target)
        {
            List<Endpoint> all = Audio.List();
            if (target == "toggle")
            {
                target = CurrentMode(config, all) == "headset" ? "speakers" : "headset";
            }
            string prefix = target == "headset" ? "Audio.Headset" : "Audio.Speakers";
            string label = target == "headset" ? "Headset" : "Speakers";
            Endpoint output = FindActive(all, true, Get(config, prefix + "Output", ""));
            Endpoint input = FindActive(all, false, Get(config, prefix + "Input", ""));
            if (output == null)
            {
                return label + " not connected";
            }
            Audio.SetDefault(output.Id);
            Log("default output -> " + output.Name);
            if (input == null)
            {
                return label + " on, microphone not connected";
            }
            Audio.SetDefault(input.Id);
            Log("default input -> " + input.Name);
            return "";
        }

        // ------------------------------------------------------------- list
        static void PrintList()
        {
            Console.WriteLine("HID collections (Razer, Logitech, Maono):");
            foreach (HidInfo h in Hid.List(new string[] { "1532", "046d", "352f" }))
            {
                Console.WriteLine("  {0:X4}:{1:X4} usage {2:X4}:{3:X4} in/out/feat {4}/{5}/{6} rw={7}  {8}", h.Vid, h.Pid, h.UsagePage, h.Usage, h.InLen, h.OutLen, h.FeatLen, h.ReadWrite, h.Product);
            }
            Console.WriteLine();
            Console.WriteLine("Audio endpoints:");
            foreach (Endpoint e in Audio.List())
            {
                Console.WriteLine("  {0,-6} {1,-8} {2}{3}", e.IsOutput ? "output" : "input", e.Active ? "active" : "inactive", e.Name, e.IsDefault ? "   <- default" : "");
            }
        }

        // The folder with config and data: the one above bin. In the wallpaper project the app sits one folder deeper, then this PC's file is there.
        static string FindRoot()
        {
            string up = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..");
            bool deeper = File.Exists(Path.Combine(up, "..", "config", Environment.MachineName + ".ini"));
            return Path.GetFullPath(deeper ? Path.Combine(up, "..") : up);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            string command = "";
            string argument = "";
            root = FindRoot();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--verbose")
                {
                    verbose = true;
                }
                else if (args[i] == "--root" && i + 1 < args.Length)
                {
                    root = Path.GetFullPath(args[++i]);
                }
                else if (command.Length == 0)
                {
                    command = args[i].ToLowerInvariant();
                }
                else if (argument.Length == 0)
                {
                    argument = args[i].ToLowerInvariant();
                }
            }
            if (command.Length == 0)
            {
                Console.WriteLine("usage: WidgetHelper poll | quick | audio | toggle | set headset | set speakers | list  [--root <folder>] [--verbose]");
                return 1;
            }

            // One run at a time, so two runs never talk to the same receiver at once.
            bool created;
            using (Mutex mutex = new Mutex(false, "Local\\DesktopWidgetsHelper", out created))
            {
                bool owned = false;
                try
                {
                    try
                    {
                        owned = mutex.WaitOne(command == "poll" || command == "quick" ? 5000 : 8000);
                    }
                    catch (AbandonedMutexException)
                    {
                        owned = true;
                    }
                    if (!owned)
                    {
                        Console.WriteLine("another run is still busy, skipped");
                        return 3;
                    }

                    Directory.CreateDirectory(Path.Combine(root, "data"));
                    int exit = 0;
                    try
                    {
                        if (command == "list")
                        {
                            PrintList();
                            return 0;
                        }
                        Dictionary<string, string> config = LoadConfig();
                        if (command == "poll" || command == "quick")
                        {
                            PollBatteries(config, command == "quick");
                            WriteAudio(config, "");
                        }
                        else if (command == "audio")
                        {
                            WriteAudio(config, "");
                        }
                        else if (command == "default")
                        {
                            // default output <name part>  or  default input <name part>
                            string pattern = args.Length > 2 ? args[2] : "";
                            Endpoint e = FindActive(Audio.List(), argument == "output", pattern);
                            string error = "";
                            if ((argument != "output" && argument != "input") || e == null)
                            {
                                error = "no active " + argument + " device matches '" + pattern + "'";
                            }
                            else
                            {
                                Audio.SetDefault(e.Id);
                            }
                            WriteAudio(config, error);
                            exit = error.Length == 0 ? 0 : 2;
                        }
                        else if (command == "toggle" || command == "set")
                        {
                            string target = command == "toggle" ? "toggle" : argument;
                            if (target != "toggle" && target != "headset" && target != "speakers")
                            {
                                Console.WriteLine("set needs headset or speakers");
                                return 1;
                            }
                            string error = SwitchAudio(config, target);
                            WriteAudio(config, error);
                            exit = error.Length == 0 ? 0 : 2;
                        }
                        else
                        {
                            Console.WriteLine("unknown command " + command);
                            return 1;
                        }
                    }
                    catch (Exception ex)
                    {
                        Log("FAILED: " + ex);
                        Console.WriteLine("failed: " + ex.Message);
                        exit = 4;
                    }
                    try
                    {
                        File.WriteAllLines(Path.Combine(root, "data", "helper-last-" + command + ".log"), debugLines.ToArray());
                    }
                    catch (IOException)
                    {
                    }
                    return exit;
                }
                finally
                {
                    if (owned)
                    {
                        mutex.ReleaseMutex();
                    }
                }
            }
        }
    }
}
