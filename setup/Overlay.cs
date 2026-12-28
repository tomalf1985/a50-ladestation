using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

// Akkuanzeige links in der Taskleiste. Windows 11 erlaubt dort keine eigenen Symbole, deshalb liegt ein
// kleines durchsichtiges Fenster darüber. Bei Vollbild blendet es sich aus, ein Klick öffnet die Farbauswahl.
class Overlay : Form {
    const int LowPercent = 20;
    const int MarginLeft = 14; // Abstand vom linken Rand bei 100 % Skalierung

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; public PT(int x, int y) { X = x; Y = y; } }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte Op, Flags, Alpha, Format; }

    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int max);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref PT pos, ref PT size, IntPtr src, ref PT srcPos, int key, ref BLEND blend, int flags);

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);

    // Segoe Fluent Icons gibt es erst ab Windows 11
    static readonly string IconFont = new Font("Segoe Fluent Icons", 10).Name == "Segoe Fluent Icons" ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

    static readonly string[] ColorNames = { "Schwarz", "Rot", "Gelb", "Blau", "Pink" };
    static readonly Color[] Colors = {
        Color.FromArgb(26, 26, 26), Color.FromArgb(220, 0, 0), Color.FromArgb(240, 180, 0),
        Color.FromArgb(0, 90, 220), Color.FromArgb(240, 30, 150)
    };

    readonly string colorFile;
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    int colorIndex = -1; // -1 = noch nichts gewählt, passend zur Taskleiste
    int percent = -1; // -1 = ausgeblendet
    string drawn = "";

    public Overlay(string file) {
        colorFile = file;
        try { colorIndex = Array.IndexOf(ColorNames, File.ReadAllText(file).Trim()); } catch (IOException) { }
        for (int i = 0; i < ColorNames.Length; i++) {
            int index = i;
            var swatch = new Bitmap(16, 16);
            using (var g = Graphics.FromImage(swatch))
            using (var brush = new SolidBrush(Colors[i])) g.FillRectangle(brush, 1, 1, 14, 14);
            menu.Items.Add(ColorNames[i], swatch, delegate { ChooseColor(index); });
        }
        Cursor = Cursors.Hand;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
    }

    void ChooseColor(int index) {
        colorIndex = index;
        try { Directory.CreateDirectory(Path.GetDirectoryName(colorFile)); File.WriteAllText(colorFile, ColorNames[index]); }
        catch (IOException) { } catch (UnauthorizedAccessException) { } // Farbe gilt dann bis zum Neustart
        UpdateView(null, null);
    }

    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);
        for (int i = 0; i < menu.Items.Count; i++) ((ToolStripMenuItem)menu.Items[i]).Checked = i == colorIndex;
        SetForegroundWindow(Handle); // sonst schließt das Menü nicht bei einem Klick daneben
        menu.Show(new Point(Left, Top), ToolStripDropDownDirection.AboveRight);
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams {
        get {
            var p = base.CreateParams;
            // LAYERED | TOOLWINDOW (nicht in Alt+Tab) | NOACTIVATE | TOPMOST
            p.ExStyle |= 0x80000 | 0x80 | 0x8000000 | 0x8;
            return p;
        }
    }

    static bool LightTaskbar() {
        object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0);
        return v is int && (int)v == 1;
    }

    static bool FullscreenOnPrimary() {
        IntPtr h = GetForegroundWindow();
        RECT r;
        if (h == IntPtr.Zero || !GetWindowRect(h, out r)) return false;
        var name = new StringBuilder(64);
        GetClassName(h, name, 64);
        string c = name.ToString();
        if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd") return false; // Desktop und Taskleiste
        if (c == "XamlExplorerHostIslandWindow" || c == "Windows.UI.Core.CoreWindow") return false; // Alt+Tab, Startmenü
        Rectangle s = Screen.PrimaryScreen.Bounds;
        return r.L <= s.Left && r.T <= s.Top && r.R >= s.Right && r.B >= s.Bottom;
    }

    void Draw(int x, int top, int height, float scale, bool light) {
        Color color = percent <= LowPercent ? (light ? Color.FromArgb(196, 0, 0) : Color.FromArgb(255, 110, 110))
                                            : colorIndex >= 0 ? Colors[colorIndex]
                                            : (light ? Color.FromArgb(26, 26, 26) : Color.White);
        int width = (int)(90 * scale);
        using (var bmp = new Bitmap(width, height, PixelFormat.Format32bppPArgb)) {
            using (var g = Graphics.FromImage(bmp))
            using (var icon = new Font(IconFont, 18 * scale, GraphicsUnit.Pixel))
            using (var font = new Font("Segoe UI Semibold", 15 * scale, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(color))
            using (var format = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center }) {
                g.Clear(Color.FromArgb(1, 128, 128, 128)); // fast unsichtbar, aber dadurch überall anklickbar
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                g.DrawString("\uE7F6", icon, brush, new RectangleF(0, 0, 26 * scale, height), format);
                g.DrawString(percent + " %", font, brush, new RectangleF(26 * scale, 0, width - 26 * scale, height), format);
            }
            IntPtr screen = GetDC(IntPtr.Zero), dc = CreateCompatibleDC(screen);
            IntPtr hbmp = bmp.GetHbitmap(Color.FromArgb(0)), old = SelectObject(dc, hbmp);
            var pos = new PT(x, top); var size = new PT(width, height); var zero = new PT(0, 0);
            var blend = new BLEND { Op = 0, Flags = 0, Alpha = 255, Format = 1 };
            UpdateLayeredWindow(Handle, screen, ref pos, ref size, dc, ref zero, 0, ref blend, 2);
            SelectObject(dc, old); DeleteObject(hbmp); DeleteDC(dc); ReleaseDC(IntPtr.Zero, screen);
        }
    }

    void UpdateView(object sender, EventArgs e) {
        IntPtr bar = FindWindow("Shell_TrayWnd", null);
        RECT r;
        if (percent < 0 || bar == IntPtr.Zero || !GetWindowRect(bar, out r) || FullscreenOnPrimary()) {
            if (Visible) Hide();
            return;
        }
        float scale = GetDpiForWindow(bar) / 96f;
        bool light = LightTaskbar();
        int x = r.L + (int)(MarginLeft * scale);
        string state = string.Join("|", percent, colorIndex, light, x, r.T, r.B, scale);
        if (state != drawn) { Draw(x, r.T, r.B - r.T, scale, light); drawn = state; }
        if (!Visible) Show();
        if (menu.Visible) return;
        // Die Taskleiste holt sich den Vordergrund immer wieder, deshalb regelmäßig darüberlegen.
        SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10); // NOSIZE | NOMOVE | NOACTIVATE
    }

    public void Start() {
        CreateHandle(); // damit BeginInvoke funktioniert, bevor das Fenster sichtbar ist
        var timer = new System.Windows.Forms.Timer { Interval = 300 };
        timer.Tick += UpdateView;
        timer.Start();
    }

    // Aus jedem Thread aufrufbar; -1 blendet die Anzeige aus.
    public void SetPercent(int value) {
        BeginInvoke((Action)delegate { percent = value; UpdateView(null, null); });
    }
}
