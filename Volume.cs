// The speaker's volume, from Windows' Core Audio: tells when the default output's volume or mute changes, whatever changed it.
using System;
using System.Runtime.InteropServices;

class Volume : IAudioEndpointVolumeCallback
{
    static readonly Guid EndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
    readonly Action<float, bool> changed;
    IMMDeviceEnumerator devices;
    IAudioEndpointVolume current;
    string id;
    float level = -1;
    bool muted;

    public Volume(Action<float, bool> changed) { this.changed = changed; Follow(); }

    // Moves on to the default output of now, if it is another one. Cheap: called every few seconds.
    public void Follow()
    {
        try
        {
            if (devices == null) devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDevice device;
            if (devices.GetDefaultAudioEndpoint(0, 1, out device) != 0) { Leave(); return; }
            string now;
            if (device.GetId(out now) != 0 || now == id) return;
            Leave();
            object o;
            Guid iid = EndpointVolume;
            if (device.Activate(ref iid, 23, IntPtr.Zero, out o) != 0) return;
            current = (IAudioEndpointVolume)o;
            id = now;
            Read(out level, out muted);
            current.RegisterControlChangeNotify(this);
        }
        catch (COMException) { devices = null; Leave(); }              // the audio service restarted: found again next time
        catch (InvalidCastException) { devices = null; Leave(); }
    }

    void Leave()
    {
        if (current != null) try { current.UnregisterControlChangeNotify(this); } catch (COMException) { } catch (InvalidCastException) { }
        current = null; id = null;
    }

    public bool Read(out float level, out bool muted)
    {
        level = 0; muted = false;
        try { return current != null && current.GetMasterVolumeLevelScalar(out level) == 0 && current.GetMute(out muted) == 0; }
        catch (COMException) { return false; }
        catch (InvalidCastException) { return false; }
    }

    // On a thread of the audio system.
    public int OnNotify(IntPtr data)
    {
        // AUDIO_VOLUME_NOTIFICATION_DATA: a GUID, BOOL muted, float volume, ...
        bool m = Marshal.ReadInt32(data, 16) != 0;
        float v = BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(data, 20)), 0);
        // (Windows also tells when a program sets the value it already had)
        if (m == muted && Math.Abs(v - level) < 0.001f) return 0;
        muted = m; level = v;
        changed(v, m);
        return 0;
    }
}

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr list);
    [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDevice
{
    [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
}

[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioEndpointVolume
{
    [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback c);
    [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback c);
    [PreserveSig] int GetChannelCount(out int n);
    [PreserveSig] int SetMasterVolumeLevel(float db, IntPtr context);
    [PreserveSig] int SetMasterVolumeLevelScalar(float level, IntPtr context);
    [PreserveSig] int GetMasterVolumeLevel(out float db);
    [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
    [PreserveSig] int SetChannelVolumeLevel(int channel, float db, IntPtr context);
    [PreserveSig] int SetChannelVolumeLevelScalar(int channel, float level, IntPtr context);
    [PreserveSig] int GetChannelVolumeLevel(int channel, out float db);
    [PreserveSig] int GetChannelVolumeLevelScalar(int channel, out float level);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr context);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

[ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioEndpointVolumeCallback { [PreserveSig] int OnNotify(IntPtr data); }
