// The volume Windows shows in the taskbar: the slider of the default output device, 0 to 100. Muted counts as 0.
// Only reads it, never changes it. C# 5, built by build.ps1.
using System;
using System.Runtime.InteropServices;

static class Volume
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class DeviceEnumerator { }
    // Only the methods up to the one that is needed have to be listed, in the order Windows has them.
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr n);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr n);
        [PreserveSig] int GetChannelCount(out int n);
        [PreserveSig] int SetMasterVolumeLevel(float db, IntPtr context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, IntPtr context);
        [PreserveSig] int GetMasterVolumeLevel(out float db);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(int channel, float db, IntPtr context);
        [PreserveSig] int SetChannelVolumeLevelScalar(int channel, float level, IntPtr context);
        [PreserveSig] int GetChannelVolumeLevel(int channel, out float db);
        [PreserveSig] int GetChannelVolumeLevelScalar(int channel, out float level);
        [PreserveSig] int SetMute(int mute, IntPtr context);
        [PreserveSig] int GetMute(out int mute);
    }

    // -1 when there is no output device. The device is asked for anew every time, so a switch from speakers to headset is followed.
    public static double Read()
    {
        object e = null, v = null; IDevice d = null;
        try
        {
            e = new DeviceEnumerator(); Guid iid = typeof(IEndpointVolume).GUID; float level; int mute;
            if (((IDeviceEnumerator)e).GetDefaultAudioEndpoint(0, 1, out d) != 0 || d.Activate(ref iid, 23, IntPtr.Zero, out v) != 0) return -1;
            var volume = (IEndpointVolume)v;
            if (volume.GetMasterVolumeLevelScalar(out level) != 0) return -1;
            return volume.GetMute(out mute) == 0 && mute != 0 ? 0 : Math.Round(100.0 * level);
        }
        finally { foreach (object o in new[] { v, d, e }) if (o != null) Marshal.ReleaseComObject(o); }
    }
}
