// Battery readers, one per vendor protocol. All of them only send GET requests.
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;

namespace DesktopWidgets.Helper
{
    public class Reading
    {
        // ok      = fresh value read
        // offline = receiver is plugged in, device is off or asleep
        // missing = receiver is not on this PC (for example KVM switched away)
        public string State = "missing";
        public int Percent = -1;
        public bool Charging;
        public bool ChargeUnknown;      // the level came, the charge flag did not: keep the last one
        public string Note = "";
    }

    public static class Devices
    {
        public static string Hex(byte[] bytes, int count)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < bytes.Length && i < count; i++)
            {
                if (i > 0)
                {
                    sb.Append(' ');
                }
                sb.Append(bytes[i].ToString("X2"));
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------ Razer
        // 90 byte feature report on the mouse collection of the dongle.
        // Synapse talks on the same channel, so every read is checked and retried.
        static readonly byte[] RazerTransactionIds = new byte[] { 0x1F, 0xFF, 0x3F, 0x9F };

        static bool RazerReplyOk(byte[] r, byte tid, byte commandId)
        {
            return r[1] == 0x02 && r[2] == tid && r[7] == 0x07 && r[8] == commandId;
        }

        // On its cable a Razer device leaves the receiver and shows up as a second USB device: another product id, same name
        // (DeathAdder V3 HyperSpeed: 00C5 receiver, 00C4 cable). The cable goes first and counts as charging, also when full.
        public static Reading ReadRazer(List<HidInfo> all, int pid, int preferredTid, Action<string> log)
        {
            int cablePid = RazerCablePid(all, pid);
            if (cablePid >= 0)
            {
                Reading cable = ReadRazerDevice(all, cablePid, preferredTid, log);
                if (cable.State == "ok")
                {
                    cable.Charging = true;
                    cable.Note = "on the cable";
                    return cable;
                }
            }
            return ReadRazerDevice(all, pid, preferredTid, log);
        }

        static int RazerCablePid(List<HidInfo> all, int pid)
        {
            string name = "";
            foreach (HidInfo h in all)
            {
                if (h.Vid == 0x1532 && h.Pid == pid && h.FeatLen == 91)
                {
                    name = (h.Product ?? "").Trim();
                }
            }
            foreach (HidInfo h in all)
            {
                if (name.Length > 0 && h.Vid == 0x1532 && h.Pid != pid && h.FeatLen == 91 && (h.Product ?? "").Trim() == name)
                {
                    return h.Pid;
                }
            }
            return -1;
        }

        public static bool OnCable(List<HidInfo> all, string driver, int pid)
        {
            return driver == "razer" && RazerCablePid(all, pid) >= 0;
        }

        /// The receiver is on this PC.
        public static bool Present(List<HidInfo> all, string driver, int pid)
        {
            int vid = driver == "razer" ? 0x1532 : driver == "logitech" ? 0x046D : 0x352F;
            foreach (HidInfo h in all)
            {
                if (h.Vid == vid && h.Pid == pid)
                {
                    return true;
                }
            }
            return false;
        }

        static Reading ReadRazerDevice(List<HidInfo> all, int pid, int preferredTid, Action<string> log)
        {
            Reading result = new Reading();
            HidInfo dev = null;
            foreach (HidInfo h in all)
            {
                if (h.Vid == 0x1532 && h.Pid == pid && h.FeatLen == 91)
                {
                    dev = h;
                    break;
                }
            }
            if (dev == null)
            {
                result.Note = "receiver not found";
                return result;
            }
            result.State = "offline";

            List<byte> tids = new List<byte>();
            if (preferredTid >= 0)
            {
                tids.Add((byte)preferredTid);
            }
            foreach (byte t in RazerTransactionIds)
            {
                if (!tids.Contains(t))
                {
                    tids.Add(t);
                }
            }

            // Status 04 means no answer from the device: it is asleep, or the
            // transaction id is wrong. The configured id gets two tries, the rest one.
            for (int t = 0; t < tids.Count; t++)
            {
                byte tid = tids[t];
                int tries = t == 0 ? 2 : 1;
                for (int attempt = 0; attempt < tries; attempt++)
                {
                    try
                    {
                        byte[] r = Hid.RazerQuery(dev.Path, tid, 0x07, 0x80, 0x02, 80);
                        log(string.Format("razer {0:X4} tid {1:X2} try {2}: [{3}]", pid, tid, attempt, Hex(r, 12)));
                        if (RazerReplyOk(r, tid, 0x80))
                        {
                            int raw = r[10];
                            if (raw == 0)
                            {
                                // A sleeping device answers "success" with level 0.
                                result.Note = "level 0, treated as asleep";
                                return result;
                            }
                            result.State = "ok";
                            result.Percent = (int)Math.Round(raw * 100.0 / 255.0);
                            result.ChargeUnknown = true;
                            for (int ask = 0; ask < 4 && result.ChargeUnknown; ask++)       // Synapse often gets in between
                            {
                                Thread.Sleep(60 + 60 * ask);
                                try
                                {
                                    byte[] c = Hid.RazerQuery(dev.Path, tid, 0x07, 0x84, 0x02, 80);
                                    log(string.Format("razer {0:X4} charge try {1}: [{2}]", pid, ask, Hex(c, 12)));
                                    if (RazerReplyOk(c, tid, 0x84))
                                    {
                                        result.Charging = c[10] != 0;
                                        result.ChargeUnknown = false;
                                    }
                                }
                                catch (Exception ex)
                                {
                                    log(string.Format("razer {0:X4} charge try {1}: {2}", pid, ask, ex.Message.Trim()));
                                }
                            }
                            return result;
                        }
                        if (r[1] == 0x05)
                        {
                            // Command not supported with this transaction id.
                            break;
                        }
                        result.Note = r[1] == 0x04 ? "no answer, asleep or off" : string.Format("status {0:X2}", r[1]);
                    }
                    catch (Exception ex)
                    {
                        result.Note = ex.Message.Trim();
                        log(string.Format("razer {0:X4} tid {1:X2} try {2}: {3}", pid, tid, attempt, result.Note));
                    }
                    Thread.Sleep(150);
                }
            }
            return result;
        }

        // --------------------------------------------------------- Logitech
        // HID++ long message on the vendor collection FF43:0202 of the headset dongle.
        // Feature 08, function 0A returns the battery voltage in millivolts.
        static readonly int[] LogiVolts = new int[] { 4100, 3950, 3850, 3750, 3650, 3500, 3300, 3150 };
        static readonly int[] LogiPercents = new int[] { 100, 80, 60, 40, 20, 10, 5, 0 };

        static int VoltageToPercent(int mv)
        {
            if (mv >= LogiVolts[0])
            {
                return 100;
            }
            for (int i = 1; i < LogiVolts.Length; i++)
            {
                if (mv >= LogiVolts[i])
                {
                    double frac = (mv - LogiVolts[i]) / (double)(LogiVolts[i - 1] - LogiVolts[i]);
                    return (int)Math.Round(LogiPercents[i] + frac * (LogiPercents[i - 1] - LogiPercents[i]));
                }
            }
            return 0;
        }

        public static Reading ReadLogitechHeadset(List<HidInfo> all, int pid, Action<string> log)
        {
            Reading result = new Reading();
            HidInfo dev = null;
            foreach (HidInfo h in all)
            {
                if (h.Vid == 0x046D && h.Pid == pid && h.UsagePage == 0xFF43 && h.Usage == 0x0202)
                {
                    dev = h;
                    break;
                }
            }
            if (dev == null)
            {
                result.Note = "receiver not found";
                return result;
            }
            result.State = "offline";

            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    byte[] request = new byte[Math.Max(dev.OutLen, 20)];
                    request[0] = 0x11;
                    request[1] = 0xFF;
                    request[2] = 0x08;
                    request[3] = 0x0A;
                    List<byte[]> replies = Hid.WriteRead(dev.Path, request, null, Math.Max(dev.InLen, 20), 1200, 12,
                        delegate(byte[] rep) { return rep.Length >= 7 && rep[0] == 0x11 && (rep[2] == 0xFF || rep[2] == 0x08); });
                    foreach (byte[] rep in replies)
                    {
                        if (rep.Length < 7 || rep[0] != 0x11)
                        {
                            continue;
                        }
                        log(string.Format("logitech {0:X4} try {1}: [{2}]", pid, attempt, Hex(rep, 10)));
                        if (rep[2] == 0xFF)
                        {
                            result.Note = "headset is off";
                            return result;
                        }
                        if (rep[2] == 0x08)
                        {
                            int mv = rep[4] * 256 + rep[5];
                            if (mv < LogiVolts[LogiVolts.Length - 1])
                            {
                                result.Note = "voltage " + mv + " mV, treated as off";
                                return result;
                            }
                            result.State = "ok";
                            result.Percent = VoltageToPercent(mv);
                            result.Charging = rep[6] == 0x03;
                            result.Note = mv + " mV";
                            return result;
                        }
                    }
                    result.Note = "no matching reply";
                }
                catch (Exception ex)
                {
                    result.Note = ex.Message.Trim();
                    log(string.Format("logitech {0:X4} try {1}: {2}", pid, attempt, result.Note));
                }
                Thread.Sleep(200);
            }
            return result;
        }

        // ------------------------------------------------------------ Maono
        // 64 byte reports on the receiver. Frame: C4 len 00 00 cmd (key value)* checksum.
        // C4 doubles as the HID report id. Register 0x42 is the battery level.
        static ushort MaonoChecksum(byte[] data, int count)
        {
            int sum = 0;
            for (int i = 0; i < count; i++)
            {
                sum += data[i];
            }
            return (ushort)((0x10000 - (sum & 0xFFFF)) & 0xFFFF);
        }

        static byte[] MaonoGet(int length, int register)
        {
            byte[] request = new byte[length];
            request[0] = 0xC4;
            request[1] = 9;
            request[4] = 0x04;
            request[5] = (byte)(register & 0xFF);
            request[6] = (byte)(register >> 8);
            ushort sum = MaonoChecksum(request, 7);
            request[7] = (byte)(sum & 0xFF);
            request[8] = (byte)(sum >> 8);
            return request;
        }

        public static Reading ReadMaono(List<HidInfo> all, int pid, Action<string> log)
        {
            Reading result = new Reading();
            HidInfo dev = null;
            foreach (HidInfo h in all)
            {
                if (h.Vid == 0x352F && h.Pid == pid && h.InLen == 64 && h.OutLen == 64)
                {
                    dev = h;
                    break;
                }
            }
            if (dev == null)
            {
                result.Note = "receiver not found";
                return result;
            }
            result.State = "offline";

            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    // The answer to the second request (register 0x49) is the last frame we wait for.
                    List<byte[]> replies = Hid.WriteRead(dev.Path, MaonoGet(64, 0x42), MaonoGet(64, 0x49), 64, 1000, 40,
                        delegate(byte[] rep) { return rep.Length >= 11 && rep[0] == 0xC4 && rep[4] == 0x04 && rep[5] == 0x49 && rep[6] == 0x00; });
                    int battery = -1;
                    int charge = -1;
                    foreach (byte[] rep in replies)
                    {
                        if (rep.Length < 11 || rep[0] != 0xC4)
                        {
                            continue;
                        }
                        int len = rep[1];
                        if (len < 11 || len > rep.Length || rep[4] != 0x04)
                        {
                            continue;
                        }
                        int bodyEnd = len - 2;
                        if ((bodyEnd - 5) % 4 != 0)
                        {
                            continue;
                        }
                        if ((rep[bodyEnd] | (rep[bodyEnd + 1] << 8)) != MaonoChecksum(rep, bodyEnd))
                        {
                            continue;
                        }
                        log(string.Format("maono {0:X4} try {1}: [{2}]", pid, attempt, Hex(rep, len)));
                        for (int p = 5; p < bodyEnd; p += 4)
                        {
                            int key = rep[p] | (rep[p + 1] << 8);
                            int val = rep[p + 2] | (rep[p + 3] << 8);
                            if (key == 0x42)
                            {
                                battery = val;
                            }
                            if (key == 0x49)
                            {
                                charge = val;
                            }
                        }
                    }
                    if (battery >= 0)
                    {
                        // The low byte is the first microphone on the receiver.
                        int level = battery & 0xFF;
                        if (level < 1 || level > 100)
                        {
                            // The receiver answers 0 while the microphone is switched off.
                            result.Note = "level " + battery + ", microphone is off";
                            return result;
                        }
                        result.State = "ok";
                        result.Percent = level;
                        // Register 0x49 is the charge flag (inferred, not documented): 1 while the level rises,
                        // 0 on battery and also 0 once it is full, cable or not.
                        result.Charging = charge > 0 && (charge & 0xFF) != 0;
                        result.Note = "register 0x49 = " + charge;
                        return result;
                    }
                    result.Note = "no battery frame in " + replies.Count + " reports";
                    log(string.Format("maono {0:X4} try {1}: {2}", pid, attempt, result.Note));
                }
                catch (Exception ex)
                {
                    result.Note = ex.Message.Trim();
                    log(string.Format("maono {0:X4} try {1}: {2}", pid, attempt, result.Note));
                }
                Thread.Sleep(200);
            }
            return result;
        }
    }
}
