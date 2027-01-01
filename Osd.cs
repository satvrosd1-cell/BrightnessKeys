// The on-screen display: a small panel above the taskbar for the volume, the brightness, Caps Lock, Num Lock
// and the keyboard language.
// It never takes the focus or a click.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

enum OsdKind { Brightness, Volume, Muted, CapsLock, NumLock, Language }

class Osd : NativeWindow
{
    const int ShowFor = 1500, FadeStep = 15;
    static Osd instance;
    static SynchronizationContext ui;

    readonly System.Windows.Forms.Timer hide = new System.Windows.Forms.Timer();
    readonly System.Windows.Forms.Timer keys = new System.Windows.Forms.Timer();
    readonly System.Windows.Forms.Timer output = new System.Windows.Forms.Timer();
    readonly Volume volume;
    byte alpha;
    bool caps, num;
    int looks;
    IntPtr window, layout;                                                // the window in front at the last look, and its keyboard layout

    // Call on the thread that runs the message loop.
    public static void Start()
    {
        if (SynchronizationContext.Current == null) SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        ui = SynchronizationContext.Current;
        instance = new Osd();
    }

    // From any thread. Explorer has a brightness display of its own, so ours shows only where Explorer is not the shell.
    public static void Brightness(double share)
    {
        if (ui != null && !ExplorerIsShell()) ui.Post(delegate { instance.Display(OsdKind.Brightness, share); }, null);
    }

    // A volume key was pressed: shown even where nothing changes, at the top or the bottom.
    public static void VolumeKey()
    {
        if (ui == null) return;
        ui.Post(delegate
        {
            float level; bool muted;
            if (instance.volume.Read(out level, out muted)) instance.VolumeIs(level, muted);
        }, null);
    }

    void VolumeIs(float level, bool muted)
    {
        // (Explorer shows the volume itself; and whoever drags a slider with the mouse is looking at it)
        if (ExplorerIsShell() || GetAsyncKeyState((int)Keys.LButton) < 0) return;
        Display(muted ? OsdKind.Muted : OsdKind.Volume, level);
    }

    Osd()
    {
        CreateParams p = new CreateParams();
        p.Style = unchecked((int)0x80000000);                             // WS_POPUP
        p.ExStyle = 0x80000 | 0x20 | 0x80 | 0x8 | 0x08000000;             // layered, click-through, tool window, topmost, no activate
        CreateHandle(p);
        hide.Tick += delegate { Fade(); };
        ReadLocks(ref caps, ref num);
        // Only the two lock keys are looked at; no other key is seen.
        keys.Interval = 50;
        keys.Tick += delegate
        {
            LookAtLanguage();
            // (not zero: down now, or pressed since the last look)
            bool pressed = GetAsyncKeyState((int)Keys.CapsLock) != 0 | GetAsyncKeyState((int)Keys.NumLock) != 0;
            if (pressed) looks = 6;                                       // a busy program takes the key a little later
            else if (looks == 0) return;
            looks--;
            bool c = caps, n = num;
            ReadLocks(ref c, ref n);
            if (c != caps) { caps = c; Display(OsdKind.CapsLock, c ? 1 : 0); }
            if (n != num) { num = n; Display(OsdKind.NumLock, n ? 1 : 0); }
        };
        keys.Start();
        volume = new Volume((level, muted) => ui.Post(delegate { VolumeIs(level, muted); }, null));
        output.Interval = 3000;
        output.Tick += delegate { volume.Follow(); };
        output.Start();
    }

    // A change is shown only while one window stays in front: another window may simply have a language of its own.
    void LookAtLanguage()
    {
        uint pid;
        IntPtr w = GetForegroundWindow();
        if (w == IntPtr.Zero) return;
        IntPtr l = GetKeyboardLayout(GetWindowThreadProcessId(w, out pid));
        if (l == IntPtr.Zero) return;
        bool changed = w == window && l != layout;
        window = w; layout = l;
        // (Explorer shows the language itself)
        if (changed && !ExplorerIsShell()) Display(OsdKind.Language, 1, CultureOf(l));
    }

    static CultureInfo CultureOf(IntPtr layout)
    {
        try { return new CultureInfo((int)(layout.ToInt64() & 0xFFFF)); }
        catch (ArgumentException) { return CultureInfo.InvariantCulture; }
    }

    // "English", or "English (United States)" where another English is installed too.
    static string NameOf(CultureInfo c)
    {
        if (c.Equals(CultureInfo.InvariantCulture)) return "?";
        foreach (InputLanguage other in InputLanguage.InstalledInputLanguages)
            if (other.Culture.LCID != c.LCID && other.Culture.TwoLetterISOLanguageName == c.TwoLetterISOLanguageName) return c.NativeName;
        string name = c.IsNeutralCulture ? c.NativeName : c.Parent.NativeName;
        return char.ToUpper(name[0], c) + name.Substring(1);
    }

    // Windows keeps the lock states up to date only for the program that has the keyboard, so they are read as that program sees
    // them, on a thread of their own that joins it for that moment. Where that is not allowed they stay as they were.
    static void ReadLocks(ref bool caps, ref bool num)
    {
        bool read = false, c = false, n = false;
        Thread t = new Thread(delegate()
        {
            uint pid, me = GetCurrentThreadId(), front = GetWindowThreadProcessId(GetForegroundWindow(), out pid);
            if (front == 0 || !AttachThreadInput(me, front, true)) return;
            c = (GetKeyState((int)Keys.CapsLock) & 1) != 0;
            n = (GetKeyState((int)Keys.NumLock) & 1) != 0;
            AttachThreadInput(me, front, false);
            read = true;
        });
        t.IsBackground = true;
        t.Start();
        if (t.Join(200) && read) { caps = c; num = n; }
    }

    static bool ExplorerIsShell()
    {
        uint pid;
        IntPtr shell = GetShellWindow();
        if (shell == IntPtr.Zero) return false;
        GetWindowThreadProcessId(shell, out pid);
        try { using (Process p = Process.GetProcessById((int)pid)) return string.Equals(p.ProcessName, "explorer", StringComparison.OrdinalIgnoreCase); }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    void Display(OsdKind kind, double value, CultureInfo language = null)
    {
        // A window over a game in exclusive full screen would minimize the game.
        int state;
        if (SHQueryUserNotificationState(out state) == 0 && state == 3) return;
        Rectangle screen = Screen.PrimaryScreen.Bounds;
        float scale = GetDpiForSystem() / 96f;
        using (Bitmap b = Render(kind, value, scale, UsesLight(), language))
        {
            Point at = new Point(screen.Left + (screen.Width - b.Width) / 2, screen.Bottom - (int)(116 * scale) - b.Height / 2);
            alpha = 255;
            Draw(b, at);
        }
        ShowWindow(Handle, 8);                                            // SW_SHOWNA
        SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10); // topmost again, without activating
        hide.Stop(); hide.Interval = ShowFor; hide.Start();
    }

    void Fade()
    {
        hide.Interval = FadeStep;
        if (alpha <= 25) { hide.Stop(); ShowWindow(Handle, 0); return; }
        alpha -= 25;
        BLENDFUNCTION f = Blend(alpha);
        UpdateLayeredWindow(Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref f, 2);
    }

    void Draw(Bitmap b, Point at)
    {
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), bmp = b.GetHbitmap(Color.FromArgb(0)), old = SelectObject(mem, bmp);
        try
        {
            Size size = b.Size; Point src = Point.Empty; BLENDFUNCTION f = Blend(alpha);
            if (!UpdateLayeredWindow(Handle, screen, ref at, ref size, mem, ref src, 0, ref f, 2)) Log.Write("osd failed, error " + Marshal.GetLastWin32Error());
        }
        finally { SelectObject(mem, old); DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
    }

    static bool UsesLight()
    {
        object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0);
        return v is int && (int)v == 1;
    }

    static Color Accent(bool light)
    {
        object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "AccentColor", null);
        Color c = v is int ? Color.FromArgb((int)v & 0xFF, ((int)v >> 8) & 0xFF, ((int)v >> 16) & 0xFF) : Color.FromArgb(0, 120, 212);
        // Readable on the panel: lighter on dark, darker on light.
        Color to = light ? Color.Black : Color.White;
        float t = light ? 0.1f : 0.35f;
        return Color.FromArgb((int)(c.R + (to.R - c.R) * t), (int)(c.G + (to.G - c.G) * t), (int)(c.B + (to.B - c.B) * t));
    }

    public static string Words(OsdKind kind, bool on)
    {
        bool greek = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "el";
        string state = greek ? (on ? "\u03b5\u03bd\u03b5\u03c1\u03b3\u03cc" : "\u03b1\u03bd\u03b5\u03bd\u03b5\u03c1\u03b3\u03cc") : (on ? "on" : "off");
        return (kind == OsdKind.CapsLock ? "Caps Lock " : "Num Lock ") + state;
    }

    // `value`: the brightness or volume from 0 to 1, or 1 for a lock that is on. `language`: only for OsdKind.Language.
    public static Bitmap Render(OsdKind kind, double value, float scale, bool light, CultureInfo language = null)
    {
        const int margin = 14, height = 48;
        bool on = value > 0.5;
        Color back = light ? Color.FromArgb(249, 249, 249) : Color.FromArgb(44, 44, 44);
        Color edge = light ? Color.FromArgb(30, 0, 0, 0) : Color.FromArgb(40, 255, 255, 255);
        Color text = light ? Color.FromArgb(27, 27, 27) : Color.White;
        Color dim = light ? Color.FromArgb(120, 120, 120) : Color.FromArgb(160, 160, 160);
        Color accent = Accent(light);
        using (Font font = new Font("Segoe UI", 14f * scale, FontStyle.Regular, GraphicsUnit.Pixel))
        {
            bool level = kind == OsdKind.Brightness || kind == OsdKind.Volume || kind == OsdKind.Muted;
            string words = level ? null : kind == OsdKind.Language ? NameOf(language) : Words(kind, on);
            float width = 212;
            if (words != null)
                using (Bitmap one = new Bitmap(1, 1))
                using (Graphics m = Graphics.FromImage(one))
                    width = 16 + 20 + 12 + m.MeasureString(words, font, PointF.Empty, StringFormat.GenericTypographic).Width / scale + 20;

            Bitmap b = new Bitmap((int)Math.Ceiling((width + 2 * margin) * scale), (int)Math.Ceiling((height + 2 * margin) * scale), PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                for (int i = 8; i > 0; i--)                                // a soft shadow
                    Fill(g, new RectangleF((margin - i) * scale, (margin - i + 3) * scale, (width + 2 * i) * scale, (height + 2 * i) * scale), (8 + i) * scale, Color.FromArgb(7, 0, 0, 0));
                RectangleF panel = new RectangleF(margin * scale, margin * scale, width * scale, height * scale);
                Fill(g, panel, 8 * scale, back);
                using (GraphicsPath path = Round(panel, 8 * scale))
                using (Pen pen = new Pen(edge, Math.Max(1, scale))) g.DrawPath(pen, path);

                RectangleF icon = new RectangleF(panel.Left + 16 * scale, panel.Top + 14 * scale, 20 * scale, 20 * scale);
                float middle = panel.Top + panel.Height / 2;
                if (level)
                {
                    if (kind == OsdKind.Brightness) Sun(g, icon, text, scale);
                    else Speaker(g, icon, text, kind == OsdKind.Muted, value, scale);
                    RectangleF bar = new RectangleF(icon.Right + 12 * scale, middle - 2 * scale, 104 * scale, 4 * scale);
                    Fill(g, bar, 2 * scale, Color.FromArgb(90, dim));
                    double v = Math.Max(0, Math.Min(1, value));
                    if (v > 0) Fill(g, new RectangleF(bar.Left, bar.Top, Math.Max(bar.Height, (float)(bar.Width * v)), bar.Height), 2 * scale, kind == OsdKind.Muted ? dim : accent);
                    Write(g, Math.Round(v * 100).ToString(CultureInfo.InvariantCulture), font, text, new RectangleF(bar.Right, panel.Top, panel.Right - bar.Right, panel.Height), StringAlignment.Center);
                }
                else
                {
                    if (kind == OsdKind.CapsLock) CapsArrow(g, icon, on ? accent : dim, on, scale);
                    else if (kind == OsdKind.NumLock) LetterBox(g, icon, "1", 12, on ? accent : dim, on, back, scale);
                    else LetterBox(g, icon, language.TwoLetterISOLanguageName.ToUpperInvariant(), 10, accent, true, back, scale);
                    Write(g, words, font, text, new RectangleF(icon.Right + 12 * scale, panel.Top, panel.Right - icon.Right - 12 * scale, panel.Height), StringAlignment.Near);
                }
            }
            return b;
        }
    }

    static void Write(Graphics g, string s, Font font, Color c, RectangleF r, StringAlignment align)
    {
        using (Brush brush = new SolidBrush(c))
        using (StringFormat f = new StringFormat(StringFormat.GenericTypographic) { Alignment = align, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip })
            g.DrawString(s, font, brush, r, f);
    }

    static void Sun(Graphics g, RectangleF r, Color c, float scale)
    {
        float x = r.Left + r.Width / 2, y = r.Top + r.Height / 2;
        using (Pen pen = new Pen(c, 1.5f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawEllipse(pen, x - 4 * scale, y - 4 * scale, 8 * scale, 8 * scale);
            for (int i = 0; i < 8; i++)
            {
                double a = i * Math.PI / 4;
                float dx = (float)Math.Cos(a) * scale, dy = (float)Math.Sin(a) * scale;
                g.DrawLine(pen, x + dx * 7, y + dy * 7, x + dx * 8.8f, y + dy * 8.8f);
            }
        }
    }

    // A speaker with up to three waves for how loud it is, or a cross while it is muted.
    static void Speaker(Graphics g, RectangleF r, Color c, bool muted, double value, float scale)
    {
        float[,] p = { { 1.5f, 7.5f }, { 5, 7.5f }, { 9.5f, 3.5f }, { 9.5f, 16.5f }, { 5, 12.5f }, { 1.5f, 12.5f } };
        PointF[] body = new PointF[6];
        for (int i = 0; i < 6; i++) body[i] = new PointF(r.Left + p[i, 0] * scale, r.Top + p[i, 1] * scale);
        float x = r.Left + 9.5f * scale, y = r.Top + 10 * scale;
        using (Pen pen = new Pen(c, 1.5f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            g.DrawPolygon(pen, body);
            if (muted)
            {
                g.DrawLine(pen, x + 4 * scale, y - 3 * scale, x + 10 * scale, y + 3 * scale);
                g.DrawLine(pen, x + 4 * scale, y + 3 * scale, x + 10 * scale, y - 3 * scale);
                return;
            }
            int waves = value <= 0 ? 0 : value < 0.34 ? 1 : value < 0.67 ? 2 : 3;
            for (int i = 0; i < waves; i++)
            {
                float a = (3.5f + 3.2f * i) * scale;
                g.DrawArc(pen, x - a, y - a, 2 * a, 2 * a, -45, 90);
            }
        }
    }

    // The arrow with a bar under it that keyboards print on Caps Lock: filled while it is on.
    static void CapsArrow(Graphics g, RectangleF r, Color c, bool on, float scale)
    {
        PointF[] arrow = new PointF[7];
        float[,] p = { { 10, 1.5f }, { 17.5f, 9 }, { 13.5f, 9 }, { 13.5f, 13.5f }, { 6.5f, 13.5f }, { 6.5f, 9 }, { 2.5f, 9 } };
        for (int i = 0; i < 7; i++) arrow[i] = new PointF(r.Left + p[i, 0] * scale, r.Top + p[i, 1] * scale);
        RectangleF bar = new RectangleF(r.Left + 6.5f * scale, r.Top + 16 * scale, 7 * scale, 2.5f * scale);
        using (Pen pen = new Pen(c, 1.5f * scale) { LineJoin = LineJoin.Round })
        using (Brush brush = new SolidBrush(c))
        {
            if (on) { g.FillPolygon(brush, arrow); g.FillRectangle(brush, bar); }
            g.DrawPolygon(pen, arrow);
            g.DrawRectangle(pen, bar.X, bar.Y, bar.Width, bar.Height);
        }
    }

    static void LetterBox(Graphics g, RectangleF r, string letters, float size, Color c, bool on, Color back, float scale)
    {
        RectangleF box = new RectangleF(r.Left + 1.5f * scale, r.Top + 1.5f * scale, r.Width - 3 * scale, r.Height - 3 * scale);
        if (on) Fill(g, box, 4 * scale, c);
        using (GraphicsPath path = Round(box, 4 * scale))
        using (Pen pen = new Pen(c, 1.5f * scale)) g.DrawPath(pen, path);
        using (Font f = new Font("Segoe UI", size * scale, FontStyle.Bold, GraphicsUnit.Pixel)) Write(g, letters, f, on ? back : c, box, StringAlignment.Center);
    }

    static void Fill(Graphics g, RectangleF r, float radius, Color c)
    {
        using (GraphicsPath path = Round(r, radius))
        using (Brush brush = new SolidBrush(c)) g.FillPath(brush, path);
    }

    static GraphicsPath Round(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        GraphicsPath p = new GraphicsPath();
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }
    static BLENDFUNCTION Blend(byte alpha) { return new BLENDFUNCTION { Alpha = alpha, Format = 1 }; }

    [DllImport("user32.dll")] static extern short GetKeyState(int key);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int how);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int t, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref Point at, ref Size size, IntPtr src, ref Point from, int key, ref BLENDFUNCTION f, int flags);
    [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, IntPtr at, IntPtr size, IntPtr src, IntPtr from, int key, ref BLENDFUNCTION f, int flags);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
}
