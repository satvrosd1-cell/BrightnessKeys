// Makes the keyboard's brightness keys control external monitors over DDC/CI.
// KeyFlyout.exe          listen in the background
// KeyFlyout.exe --step N change both monitors by N steps (e.g. -1) and exit
// KeyFlyout.exe --preview DIR  save pictures of the on-screen display
// KeyFlyout.exe --test   lower each monitor one step, read back, restore
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

static class Log
{
    static readonly object Gate = new object();
    static readonly string FilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "KeyFlyout.log");
    public static void Reset() { try { File.Delete(FilePath); } catch { } }
    public static void Write(string s)
    {
        lock (Gate) { try { File.AppendAllText(FilePath, DateTime.Now.ToString("HH:mm:ss.fff ") + s + Environment.NewLine); } catch { } }
    }
}

class MonitorInfo
{
    public IntPtr Handle; public string Name; public uint Current, Max;
    // When Current was last known to be right; another program or the monitor's own buttons may change it later.
    public DateTime Known;
    public bool Failed;
    public bool Fresh { get { return DateTime.UtcNow - Known < TimeSpan.FromSeconds(3); } }
}

static class Ddc
{
    const byte Luminance = 0x10;
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    struct PHYSICAL_MONITOR { public IntPtr Handle; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name; }
    delegate bool EnumProc(IntPtr h, IntPtr dc, ref RECT r, IntPtr p);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, EnumProc cb, IntPtr p);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(long point, uint flags);
    [DllImport("dxva2.dll", SetLastError = true)] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr h, out uint n);
    [DllImport("dxva2.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr h, uint n, [Out] PHYSICAL_MONITOR[] a);
    [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitor(IntPtr h);
    [DllImport("dxva2.dll", SetLastError = true)] static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr h, byte code, IntPtr type, out uint cur, out uint max);
    [DllImport("dxva2.dll", SetLastError = true)] static extern bool SetVCPFeature(IntPtr h, byte code, uint value);

    public static bool Read(IntPtr h, out uint cur, out uint max)
    {
        cur = max = 0;
        for (int i = 0; i < 3; i++)   // DDC replies are occasionally dropped
        {
            if (GetVCPFeatureAndVCPFeatureReply(h, Luminance, IntPtr.Zero, out cur, out max) && max > 0) return true;
            Thread.Sleep(60);
        }
        return false;
    }

    static bool Refresh(MonitorInfo m)
    {
        uint cur, max;
        if (!Read(m.Handle, out cur, out max)) return false;
        m.Current = cur; m.Max = max; m.Known = DateTime.UtcNow;
        return true;
    }

    public static bool Set(MonitorInfo m, uint value)
    {
        for (int i = 0; i < 3; i++)
        {
            if (SetVCPFeature(m.Handle, Luminance, value)) { m.Current = value; m.Known = DateTime.UtcNow; return true; }
            Thread.Sleep(60);
        }
        m.Failed = true;
        Log.Write("set failed: " + m.Name + " error " + Marshal.GetLastWin32Error());
        return false;
    }

    public static uint Stepped(MonitorInfo m, int steps)
    {
        int step = Math.Max(1, (int)m.Max / 10);
        return (uint)Math.Max(0, Math.Min((int)m.Max, (int)m.Current + steps * step));
    }

    public static List<MonitorInfo> Open()
    {
        List<IntPtr> screens = new List<IntPtr>();
        EnumProc cb = delegate(IntPtr h, IntPtr dc, ref RECT r, IntPtr p) { screens.Add(h); return true; };
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, cb, IntPtr.Zero);
        // The primary monitor first: it is the one the on-screen display shows.
        IntPtr primary = MonitorFromPoint(0, 1 /* MONITOR_DEFAULTTOPRIMARY */);
        if (screens.Remove(primary)) screens.Insert(0, primary);
        List<MonitorInfo> result = new List<MonitorInfo>();
        foreach (IntPtr s in screens)
        {
            uint n;
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(s, out n) || n == 0) continue;
            PHYSICAL_MONITOR[] a = new PHYSICAL_MONITOR[n];
            if (!GetPhysicalMonitorsFromHMONITOR(s, n, a)) continue;
            foreach (PHYSICAL_MONITOR pm in a)
            {
                MonitorInfo m = new MonitorInfo();
                m.Handle = pm.Handle;
                m.Name = "#" + (result.Count + 1) + " " + pm.Name;
                result.Add(m);
            }
        }
        foreach (MonitorInfo m in result) if (!Refresh(m)) m.Max = 0;
        foreach (MonitorInfo m in result) if (m.Max == 0) { Log.Write("no DDC/CI reply: " + m.Name); DestroyPhysicalMonitor(m.Handle); }
        result.RemoveAll(m => m.Max == 0);
        return result;
    }

    public static int StepAll(List<MonitorInfo> mons, int steps)
    {
        int changed = 0;
        if (mons.Count == 0) return 0;
        if (!mons[0].Fresh) Refresh(mons[0]);
        Osd.Brightness((double)Stepped(mons[0], steps) / mons[0].Max);
        foreach (MonitorInfo m in mons)
        {
            if (!m.Fresh) Refresh(m);
            uint from = m.Current, to = Stepped(m, steps);
            if (to == from) continue;
            if (Set(m, to)) { changed++; Log.Write(m.Name + ": " + from + " -> " + to); }
        }
        return changed;
    }

    public static void Close(List<MonitorInfo> l) { foreach (MonitorInfo m in l) DestroyPhysicalMonitor(m.Handle); }
}

// Applies steps off the UI thread, merging fast presses because DDC/CI is slow.
class Worker
{
    readonly AutoResetEvent wake = new AutoResetEvent(false);
    int pending;
    volatile bool displaysChanged;
    public Worker() { Microsoft.Win32.SystemEvents.DisplaySettingsChanged += delegate { displaysChanged = true; }; Thread t = new Thread(Run); t.IsBackground = true; t.Start(); }
    public void Step(int dir) { Interlocked.Add(ref pending, dir); wake.Set(); }
    void Run()
    {
        List<MonitorInfo> mons = new List<MonitorInfo>();
        while (true)
        {
            wake.WaitOne();
            int steps = Interlocked.Exchange(ref pending, 0);
            if (steps == 0) continue;
            if (mons.Count == 0) mons = Ddc.Open();
            bool failed = false;
            foreach (MonitorInfo m in mons) failed |= m.Failed;
            if (failed || displaysChanged) { displaysChanged = false; Ddc.Close(mons); mons = Ddc.Open(); }
            Ddc.StepAll(mons, steps);
        }
    }
}

class KeyWindow : NativeWindow
{
    const int WM_INPUT = 0xFF;
    const ushort ConsumerPage = 0x0C, BrightnessUp = 0x6F, BrightnessDown = 0x70, VolumeUp = 0xE9, VolumeDown = 0xEA, Mute = 0xE2;
    [StructLayout(LayoutKind.Sequential)] struct RAWINPUTDEVICE { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] d, uint n, uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr h, uint cmd, byte[] data, ref uint size, uint header);
    [DllImport("user32.dll")] static extern uint GetRawInputDeviceInfo(IntPtr dev, uint cmd, IntPtr data, ref uint size);
    [DllImport("hid.dll")] static extern int HidP_GetUsages(int type, ushort page, ushort link, [Out] ushort[] usages, ref uint count, IntPtr preparsed, byte[] report, uint len);

    readonly Dictionary<IntPtr, IntPtr> preparsed = new Dictionary<IntPtr, IntPtr>();
    readonly System.Windows.Forms.Timer repeat = new System.Windows.Forms.Timer();
    readonly Worker worker;
    IntPtr heldDevice; int heldDir, repeats;

    public KeyWindow(Worker w)
    {
        worker = w;
        CreateHandle(new CreateParams());
        RAWINPUTDEVICE d = new RAWINPUTDEVICE();
        d.Page = ConsumerPage; d.Usage = 1; d.Flags = 0x100 /* RIDEV_INPUTSINK */; d.Target = Handle;
        bool ok = RegisterRawInputDevices(new RAWINPUTDEVICE[] { d }, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
        Log.Write(ok ? "listening for brightness keys" : "register failed, error " + Marshal.GetLastWin32Error());
        repeat.Tick += delegate
        {
            // The cap stops a runaway if the keyboard never reports the release.
            if (heldDir == 0 || ++repeats > 10) { Release(); return; }
            repeat.Interval = 100;
            worker.Step(heldDir);
        };
    }

    void Release() { heldDir = 0; repeat.Stop(); }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_INPUT) { try { OnInput(m.LParam); } catch (Exception e) { Log.Write("input error: " + e.Message); } }
        base.WndProc(ref m);
    }

    void OnInput(IntPtr h)
    {
        int header = 8 + 2 * IntPtr.Size;
        uint size = 0;
        GetRawInputData(h, 0x10000003, null, ref size, (uint)header);
        if (size == 0) return;
        byte[] buf = new byte[size];
        if (GetRawInputData(h, 0x10000003, buf, ref size, (uint)header) != buf.Length) return;
        if (BitConverter.ToInt32(buf, 0) != 2) return; // RIM_TYPEHID
        IntPtr dev = IntPtr.Size == 8 ? (IntPtr)BitConverter.ToInt64(buf, 8) : (IntPtr)BitConverter.ToInt32(buf, 8);
        IntPtr pre = Preparsed(dev);
        if (pre == IntPtr.Zero) return;
        int len = BitConverter.ToInt32(buf, header), count = BitConverter.ToInt32(buf, header + 4);
        for (int i = 0; i < count; i++)
        {
            byte[] report = new byte[len];
            Buffer.BlockCopy(buf, header + 8 + i * len, report, 0, len);
            ushort[] usages = new ushort[64];
            uint n = 64;
            if (HidP_GetUsages(0, ConsumerPage, 0, usages, ref n, pre, report, (uint)len) != 0x00110000) continue;
            int dir = 0;
            for (int k = 0; k < n; k++)
            {
                if (usages[k] == BrightnessUp) dir = 1;
                else if (usages[k] == BrightnessDown) dir = -1;
                else if (usages[k] == VolumeUp || usages[k] == VolumeDown || usages[k] == Mute) Osd.VolumeKey();
            }
            if (dir == 0) { if (dev == heldDevice) Release(); }
            else if (dir != heldDir || dev != heldDevice)
            {
                Log.Write(dir > 0 ? "key: brightness up" : "key: brightness down");
                heldDevice = dev; heldDir = dir; repeats = 0;
                worker.Step(dir);
                repeat.Stop(); repeat.Interval = 350; repeat.Start();
            }
        }
    }

    IntPtr Preparsed(IntPtr dev)
    {
        IntPtr p;
        if (preparsed.TryGetValue(dev, out p)) return p;
        uint size = 0;
        GetRawInputDeviceInfo(dev, 0x20000005, IntPtr.Zero, ref size);
        if (size == 0) return IntPtr.Zero;
        p = Marshal.AllocHGlobal((int)size);
        if ((int)GetRawInputDeviceInfo(dev, 0x20000005, p, ref size) <= 0) { Marshal.FreeHGlobal(p); return IntPtr.Zero; }
        preparsed[dev] = p;
        return p;
    }
}

static class Program
{
    static int Test()
    {
        List<MonitorInfo> mons = Ddc.Open();
        Log.Write("monitors with DDC/CI: " + mons.Count);
        bool ok = mons.Count > 0;
        foreach (MonitorInfo m in mons)
        {
            uint original = m.Current, target = Ddc.Stepped(m, m.Current > m.Max / 10 ? -1 : 1), got, max;
            Ddc.Set(m, target); Thread.Sleep(400);
            bool changed = Ddc.Read(m.Handle, out got, out max) && got == target;
            Ddc.Set(m, original); Thread.Sleep(400);
            uint back;
            bool restored = Ddc.Read(m.Handle, out back, out max) && back == original;
            Log.Write(m.Name + ": was " + original + "/" + m.Max + ", set " + target + ", read " + got + ", restored to " + back + (changed && restored ? " OK" : " FAIL"));
            ok &= changed && restored;
        }
        Ddc.Close(mons);
        return ok ? 0 : 1;
    }

    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    [STAThread]
    static int Main(string[] args)
    {
        SetProcessDPIAware();
        if (args.Length > 0 && args[0] == "--test") return Test();
        int n;
        if (args.Length == 2 && args[0] == "--step" && int.TryParse(args[1], out n))
        {
            List<MonitorInfo> mons = Ddc.Open();
            int changed = Ddc.StepAll(mons, n);
            Ddc.Close(mons);
            return changed > 0 ? 0 : 1;
        }
        if (args.Length == 2 && args[0] == "--preview")
        {
            // Pictures of the on-screen display, to look at without pressing anything
            Directory.CreateDirectory(args[1]);
            foreach (bool light in new bool[] { false, true })
            {
                foreach (string name in new string[] { "en-US", "el-GR", "de-DE", "ja-JP" })
                    using (System.Drawing.Bitmap b = Osd.Render(OsdKind.Language, 1, 2, light, new System.Globalization.CultureInfo(name))) b.Save(Path.Combine(args[1], "Language-" + name + (light ? "-light" : "-dark") + ".png"));
                foreach (OsdKind k in new OsdKind[] { OsdKind.Brightness, OsdKind.Volume, OsdKind.Muted, OsdKind.CapsLock, OsdKind.NumLock })
                    foreach (double v in k == OsdKind.Volume ? new double[] { 0, 0.2, 0.5, 1 } : k < OsdKind.CapsLock ? new double[] { 0.7 } : new double[] { 0, 1 })
                        using (System.Drawing.Bitmap b = Osd.Render(k, v, 2, light)) b.Save(Path.Combine(args[1], k + "-" + v.ToString(System.Globalization.CultureInfo.InvariantCulture) + (light ? "-light" : "-dark") + ".png"));
            }
            return 0;
        }
        bool first;
        using (Mutex mutex = new Mutex(true, "KeyFlyout.SingleInstance", out first))
        {
            if (!first) return 0;
            Log.Reset();
            Osd.Start();
            KeyWindow w = new KeyWindow(new Worker());
            Application.Run();
            GC.KeepAlive(w);
        }
        return 0;
    }
}
