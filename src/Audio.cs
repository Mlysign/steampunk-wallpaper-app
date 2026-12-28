// Windows audio endpoints: list them, read the defaults, set the defaults.
// Setting a default uses IPolicyConfig, the same undocumented interface the
// Windows sound settings use. There is no documented API for it.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DesktopWidgets.Helper
{
    public class Endpoint
    {
        public string Id;
        public string Name;
        public bool IsOutput;
        public bool Active;
        public bool IsDefault;
    }

    public static class Audio
    {
        [StructLayout(LayoutKind.Sequential)]
        struct PROPERTYKEY
        {
            public Guid fmtid;
            public int pid;
        }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        struct PROPVARIANT
        {
            [FieldOffset(0)]
            public ushort vt;
            [FieldOffset(8)]
            public IntPtr pointerValue;
        }

        [DllImport("ole32.dll")]
        static extern int PropVariantClear(ref PROPVARIANT pvar);

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumeratorCom
        {
        }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig]
            int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
            [PreserveSig]
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
            [PreserveSig]
            int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
            [PreserveSig]
            int RegisterEndpointNotificationCallback(IntPtr client);
            [PreserveSig]
            int UnregisterEndpointNotificationCallback(IntPtr client);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            [PreserveSig]
            int GetCount(out int count);
            [PreserveSig]
            int Item(int index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig]
            int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            [PreserveSig]
            int OpenPropertyStore(int access, out IPropertyStore properties);
            [PreserveSig]
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig]
            int GetState(out int state);
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            [PreserveSig]
            int GetCount(out int count);
            [PreserveSig]
            int GetAt(int index, out PROPERTYKEY key);
            [PreserveSig]
            int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
            [PreserveSig]
            int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
            [PreserveSig]
            int Commit();
        }

        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
        class PolicyConfigClient
        {
        }

        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig
        {
            [PreserveSig]
            int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr format);
            [PreserveSig]
            int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, int isDefault, IntPtr format);
            [PreserveSig]
            int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig]
            int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr endpointFormat, IntPtr mixFormat);
            [PreserveSig]
            int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, int isDefault, IntPtr defaultPeriod, IntPtr minimumPeriod);
            [PreserveSig]
            int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr period);
            [PreserveSig]
            int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
            [PreserveSig]
            int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
            [PreserveSig]
            int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, int isStore, IntPtr key, IntPtr value);
            [PreserveSig]
            int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, int isStore, IntPtr key, IntPtr value);
            [PreserveSig]
            int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
            [PreserveSig]
            int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int isVisible);
        }

        const int FlowRender = 0;
        const int FlowCapture = 1;
        const int StateActive = 1;
        const int StateAll = 15;

        static string FriendlyName(IMMDevice device)
        {
            IPropertyStore store;
            if (device.OpenPropertyStore(0, out store) != 0 || store == null)
            {
                return "";
            }
            PROPERTYKEY key = new PROPERTYKEY();
            key.fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0");
            key.pid = 14;
            PROPVARIANT value;
            string name = "";
            if (store.GetValue(ref key, out value) == 0)
            {
                if (value.vt == 31 && value.pointerValue != IntPtr.Zero)
                {
                    name = Marshal.PtrToStringUni(value.pointerValue);
                }
                PropVariantClear(ref value);
            }
            Marshal.ReleaseComObject(store);
            return name ?? "";
        }

        static string DefaultId(IMMDeviceEnumerator enumerator, int flow)
        {
            IMMDevice device;
            if (enumerator.GetDefaultAudioEndpoint(flow, 0, out device) != 0 || device == null)
            {
                return "";
            }
            string id;
            device.GetId(out id);
            Marshal.ReleaseComObject(device);
            return id ?? "";
        }

        // Every endpoint Windows knows, including unplugged and disabled ones.
        public static List<Endpoint> List()
        {
            List<Endpoint> result = new List<Endpoint>();
            IMMDeviceEnumerator enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            foreach (int flow in new int[] { FlowRender, FlowCapture })
            {
                string defaultId = DefaultId(enumerator, flow);
                IMMDeviceCollection collection;
                if (enumerator.EnumAudioEndpoints(flow, StateAll, out collection) != 0 || collection == null)
                {
                    continue;
                }
                int count;
                collection.GetCount(out count);
                for (int i = 0; i < count; i++)
                {
                    IMMDevice device;
                    if (collection.Item(i, out device) != 0 || device == null)
                    {
                        continue;
                    }
                    Endpoint e = new Endpoint();
                    device.GetId(out e.Id);
                    int state;
                    device.GetState(out state);
                    e.Active = state == StateActive;
                    e.IsOutput = flow == FlowRender;
                    e.Name = FriendlyName(device);
                    e.IsDefault = e.Id == defaultId;
                    result.Add(e);
                    Marshal.ReleaseComObject(device);
                }
                Marshal.ReleaseComObject(collection);
            }
            Marshal.ReleaseComObject(enumerator);
            return result;
        }

        // Makes the endpoint the default for all three roles
        // (console, multimedia, communications).
        public static void SetDefault(string id)
        {
            IPolicyConfig config = (IPolicyConfig)new PolicyConfigClient();
            try
            {
                for (int role = 0; role < 3; role++)
                {
                    int hr = config.SetDefaultEndpoint(id, role);
                    if (hr != 0)
                    {
                        throw new InvalidOperationException(string.Format("SetDefaultEndpoint failed, HRESULT 0x{0:X8}", hr));
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(config);
            }
        }
    }
}
