// HID access for the DesktopWidgets helper: list collections, feature reports, output and input reports.
// Written for C# 5, so the csc.exe that ships with Windows can build it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace DesktopWidgets.Helper
{
    public class HidInfo
    {
        public string Path { get; set; }
        public int Vid { get; set; }
        public int Pid { get; set; }
        public int UsagePage { get; set; }
        public int Usage { get; set; }
        public int InLen { get; set; }
        public int OutLen { get; set; }
        public int FeatLen { get; set; }
        public string Product { get; set; }
        public bool ReadWrite { get; set; }
    }

    public static class Hid
    {
        [StructLayout(LayoutKind.Sequential)]
        struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct HIDD_ATTRIBUTES
        {
            public int Size;
            public ushort VendorID;
            public ushort ProductID;
            public ushort VersionNumber;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct HIDP_CAPS
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        [DllImport("hid.dll")]
        static extern void HidD_GetHidGuid(out Guid g);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
        static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr enumerator, IntPtr hwnd, int flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid g, int index, ref SP_DEVICE_INTERFACE_DATA data);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
        static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int required, IntPtr devInfoData);

        [DllImport("setupapi.dll")]
        static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("hid.dll", SetLastError = true)]
        static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);

        [DllImport("hid.dll", SetLastError = true)]
        static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr preparsed);

        [DllImport("hid.dll")]
        static extern bool HidD_FreePreparsedData(IntPtr preparsed);

        [DllImport("hid.dll")]
        static extern int HidP_GetCaps(IntPtr preparsed, out HIDP_CAPS caps);

        [DllImport("hid.dll", SetLastError = true)]
        static extern bool HidD_SetFeature(SafeFileHandle h, byte[] buffer, int length);

        [DllImport("hid.dll", SetLastError = true)]
        static extern bool HidD_GetFeature(SafeFileHandle h, byte[] buffer, int length);

        [DllImport("hid.dll", SetLastError = true)]
        static extern bool HidD_GetProductString(SafeFileHandle h, byte[] buffer, int length);

        [DllImport("hid.dll", SetLastError = true)]
        static extern bool HidD_SetOutputReport(SafeFileHandle h, byte[] buffer, int length);

        // Sends one output report. Tries the interrupt pipe first and falls
        // back to a SET_REPORT control transfer, which some receivers want.
        static void WriteReport(FileStream fs, SafeFileHandle h, byte[] data)
        {
            try
            {
                fs.Write(data, 0, data.Length);
                fs.Flush();
            }
            catch (IOException first)
            {
                if (!HidD_SetOutputReport(h, data, data.Length))
                {
                    throw new IOException("write failed (" + first.Message.Trim() + "), SetOutputReport error " + Marshal.GetLastWin32Error());
                }
            }
        }

        const uint GENERIC_READ_WRITE = 0xC0000000;
        const uint SHARE_READ_WRITE = 3;
        const uint OPEN_EXISTING = 3;
        const uint FILE_FLAG_OVERLAPPED = 0x40000000;
        const int HIDP_STATUS_SUCCESS = 0x00110000;

        // Keyboards and mice cannot be opened read/write, but feature reports
        // still work on a handle opened with no access rights.
        static SafeFileHandle Open(string path, out bool readWrite)
        {
            readWrite = true;
            SafeFileHandle h = CreateFile(path, GENERIC_READ_WRITE, SHARE_READ_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            if (h.IsInvalid)
            {
                readWrite = false;
                h = CreateFile(path, 0, SHARE_READ_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            }
            return h;
        }

        // Lists HID collections whose device path contains one of the given
        // vendor ids (lower case hex, for example "1532").
        public static List<HidInfo> List(string[] vendorIds)
        {
            List<HidInfo> result = new List<HidInfo>();
            Guid g;
            HidD_GetHidGuid(out g);
            IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (set == new IntPtr(-1))
            {
                return result;
            }
            try
            {
                int index = 0;
                while (true)
                {
                    SP_DEVICE_INTERFACE_DATA data = new SP_DEVICE_INTERFACE_DATA();
                    data.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, index, ref data))
                    {
                        break;
                    }
                    index++;

                    int required;
                    SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out required, IntPtr.Zero);
                    if (required <= 0)
                    {
                        continue;
                    }
                    string path = null;
                    IntPtr buffer = Marshal.AllocHGlobal(required);
                    try
                    {
                        Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
                        if (SetupDiGetDeviceInterfaceDetail(set, ref data, buffer, required, out required, IntPtr.Zero))
                        {
                            path = Marshal.PtrToStringAuto(new IntPtr(buffer.ToInt64() + 4));
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(buffer);
                    }
                    if (path == null)
                    {
                        continue;
                    }

                    string lower = path.ToLowerInvariant();
                    bool wanted = false;
                    foreach (string v in vendorIds)
                    {
                        if (lower.Contains("vid_" + v.ToLowerInvariant()) || lower.Contains("vid&0002" + v.ToLowerInvariant()))
                        {
                            wanted = true;
                        }
                    }
                    if (!wanted)
                    {
                        continue;
                    }

                    HidInfo info = new HidInfo();
                    info.Path = path;
                    bool rw;
                    SafeFileHandle h = Open(path, out rw);
                    if (h.IsInvalid)
                    {
                        info.Product = "(could not open)";
                        result.Add(info);
                        continue;
                    }
                    using (h)
                    {
                        info.ReadWrite = rw;
                        HIDD_ATTRIBUTES a = new HIDD_ATTRIBUTES();
                        a.Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES));
                        if (HidD_GetAttributes(h, ref a))
                        {
                            info.Vid = a.VendorID;
                            info.Pid = a.ProductID;
                        }
                        IntPtr preparsed;
                        if (HidD_GetPreparsedData(h, out preparsed))
                        {
                            try
                            {
                                HIDP_CAPS caps;
                                if (HidP_GetCaps(preparsed, out caps) == HIDP_STATUS_SUCCESS)
                                {
                                    info.UsagePage = caps.UsagePage;
                                    info.Usage = caps.Usage;
                                    info.InLen = caps.InputReportByteLength;
                                    info.OutLen = caps.OutputReportByteLength;
                                    info.FeatLen = caps.FeatureReportByteLength;
                                }
                            }
                            finally
                            {
                                HidD_FreePreparsedData(preparsed);
                            }
                        }
                        byte[] name = new byte[512];
                        if (HidD_GetProductString(h, name, name.Length))
                        {
                            string s = Encoding.Unicode.GetString(name);
                            int zero = s.IndexOf('\0');
                            if (zero >= 0)
                            {
                                s = s.Substring(0, zero);
                            }
                            info.Product = s;
                        }
                    }
                    result.Add(info);
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(set);
            }
            return result;
        }

        // Sends one Razer GET request as a 90 byte feature report and returns
        // the 91 byte reply (index 0 is the HID report id).
        public static byte[] RazerQuery(string path, byte transactionId, byte commandClass, byte commandId, byte dataSize, int waitMs)
        {
            bool rw;
            SafeFileHandle h = Open(path, out rw);
            if (h.IsInvalid)
            {
                throw new IOException("open failed, error " + Marshal.GetLastWin32Error());
            }
            using (h)
            {
                byte[] request = new byte[91];
                request[2] = transactionId;
                request[6] = dataSize;
                request[7] = commandClass;
                request[8] = commandId;
                byte crc = 0;
                for (int i = 3; i < 89; i++)
                {
                    crc ^= request[i];
                }
                request[89] = crc;
                if (!HidD_SetFeature(h, request, request.Length))
                {
                    throw new IOException("SetFeature failed, error " + Marshal.GetLastWin32Error());
                }
                Thread.Sleep(waitMs);
                byte[] reply = new byte[91];
                if (!HidD_GetFeature(h, reply, reply.Length))
                {
                    throw new IOException("GetFeature failed, error " + Marshal.GetLastWin32Error());
                }
                return reply;
            }
        }

        // Writes one or two output reports, then collects input reports until
        // the time budget or the report limit is reached.
        public static List<byte[]> WriteRead(string path, byte[] out1, byte[] out2, int inLen, int totalMs, int maxReports)
        {
            return WriteRead(path, out1, out2, inLen, totalMs, maxReports, null);
        }

        // stopWhen ends the read as soon as it returns true for a report,
        // so a device that answers at once does not cost the full time budget.
        public static List<byte[]> WriteRead(string path, byte[] out1, byte[] out2, int inLen, int totalMs, int maxReports, Func<byte[], bool> stopWhen)
        {
            List<byte[]> result = new List<byte[]>();
            bool rw;
            SafeFileHandle h = Open(path, out rw);
            if (h.IsInvalid)
            {
                throw new IOException("open failed, error " + Marshal.GetLastWin32Error());
            }
            if (!rw)
            {
                h.Dispose();
                throw new IOException("device can not be opened for read/write");
            }
            FileStream fs = new FileStream(h, FileAccess.ReadWrite, 1, true);
            try
            {
                if (out1 != null && out1.Length > 0)
                {
                    WriteReport(fs, h, out1);
                }
                if (out2 != null && out2.Length > 0)
                {
                    Thread.Sleep(40);
                    WriteReport(fs, h, out2);
                }
                DateTime deadline = DateTime.UtcNow.AddMilliseconds(totalMs);
                Task<int> pending = null;
                byte[] buffer = null;
                while (result.Count < maxReports)
                {
                    int remaining = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
                    if (remaining <= 0)
                    {
                        break;
                    }
                    if (pending == null)
                    {
                        buffer = new byte[inLen];
                        pending = fs.ReadAsync(buffer, 0, inLen);
                    }
                    bool done;
                    try
                    {
                        done = pending.Wait(remaining);
                    }
                    catch (AggregateException ex)
                    {
                        throw new IOException("read failed: " + ex.InnerException.Message);
                    }
                    if (!done)
                    {
                        break;
                    }
                    int n = pending.Result;
                    byte[] copy = new byte[n];
                    Array.Copy(buffer, copy, n);
                    result.Add(copy);
                    pending = null;
                    if (stopWhen != null && stopWhen(copy))
                    {
                        break;
                    }
                }
            }
            finally
            {
                try
                {
                    fs.Dispose();
                }
                catch (Exception)
                {
                }
            }
            return result;
        }
    }
}
