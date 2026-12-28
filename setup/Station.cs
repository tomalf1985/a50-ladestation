using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

// Findet die USB-Geräte der A50-Station (Gen 5, 046d:0b1c).
static class Usb {
    [StructLayout(LayoutKind.Sequential)] struct IfData { public int Size; public Guid Class; public int Flags; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)] struct DevInfo { public int Size; public Guid Class; public uint Inst; public IntPtr Reserved; }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr SetupDiGetClassDevs(ref Guid g, string e, IntPtr w, int flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr dev, ref Guid g, int index, ref IfData data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref IfData data, IntPtr detail, int size, out int needed, ref DevInfo dev);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiGetDeviceRegistryProperty(IntPtr set, ref DevInfo dev, int prop, out int type, out uint value, int size, out int needed);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out uint parent, uint inst, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID(uint inst, StringBuilder id, int len, int flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern SafeFileHandle CreateFile(string n, uint access, uint share, IntPtr sec, uint mode, uint flags, IntPtr t);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle h, uint code, uint[] i, int il, uint[] o, int ol, out int r, IntPtr ov);

    static readonly Guid HidClass = new Guid("4d1e55b2-f16f-11cf-88cb-001111000030");
    static readonly Guid UsbClass = new Guid("a5dcbf10-6530-11d2-901f-00c04fb951ed");
    const string HubClass = "{f18a0e88-c30c-11d0-8815-00a0c906bed8}";

    // Pfad des ersten angeschlossenen Geräts, dessen Pfad den Text enthält; sonst null.
    static string Find(Guid cls, string match, out uint inst, out uint address) {
        inst = 0; address = 0;
        IntPtr set = SetupDiGetClassDevs(ref cls, null, IntPtr.Zero, 0x12); // PRESENT | DEVICEINTERFACE
        if (set == new IntPtr(-1)) throw new Win32Exception();
        try {
            var data = new IfData { Size = Marshal.SizeOf(typeof(IfData)) };
            for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref cls, i, ref data); i++) {
                var dev = new DevInfo { Size = Marshal.SizeOf(typeof(DevInfo)) };
                int needed;
                SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out needed, ref dev);
                if (needed == 0) continue;
                IntPtr buffer = Marshal.AllocHGlobal(needed);
                try {
                    Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(set, ref data, buffer, needed, out needed, ref dev)) continue;
                    string path = Marshal.PtrToStringUni(new IntPtr(buffer.ToInt64() + 4));
                    if (path.IndexOf(match, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    int type;
                    SetupDiGetDeviceRegistryProperty(set, ref dev, 0x1C, out type, out address, 4, out needed); // SPDRP_ADDRESS
                    inst = dev.Inst;
                    return path;
                } finally { Marshal.FreeHGlobal(buffer); }
            }
            return null;
        } finally { SetupDiDestroyDeviceInfoList(set); }
    }

    public static string FindStation() {
        uint inst, address;
        return Find(HidClass, "vid_046d&pid_0b1c&mi_08", out inst, out address);
    }

    // Verbindet den USB-Anschluss der Station neu, für Windows wie Abziehen und Einstecken.
    public static void CyclePort() {
        uint inst, port, parent;
        if (Find(UsbClass, "vid_046d&pid_0b1c#", out inst, out port) == null) throw new IOException("Ladestation nicht gefunden");
        var id = new StringBuilder(256);
        if (CM_Get_Parent(out parent, inst, 0) != 0 || CM_Get_Device_ID(parent, id, id.Capacity, 0) != 0)
            throw new IOException("USB-Hub nicht gefunden");
        string hub = "\\\\?\\" + id.ToString().ToLowerInvariant().Replace('\\', '#') + "#" + HubClass;
        using (var h = CreateFile(hub, 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) {
            if (h.IsInvalid) throw new Win32Exception();
            var b = new uint[] { port, 0 };
            int r;
            if (!DeviceIoControl(h, 0x220444, b, 8, b, 8, out r, IntPtr.Zero)) throw new Win32Exception(); // IOCTL_USB_HUB_CYCLE_PORT
        }
    }
}

// Fragt Akku- und Dock-Status ab. Gesendet wird nur die Leseabfrage "Akku" (Befehl 0x06).
// Protokoll nach HeadsetControl: https://github.com/Sapd/HeadsetControl (logitech_astro_a50.hpp)
static class Station {
    const int Size = 64, PollMs = 2000, SilentMs = 7000;

    public static void Watch(Action<int, bool> status, Action silent, Action missing) {
        while (true) {
            try {
                string path = Usb.FindStation();
                if (path == null) throw new IOException("nicht gefunden");
                Read(path, status, silent);
            } catch (Exception) { // auch AggregateException, wenn die Station beim Lesen verschwindet
                missing();
                Thread.Sleep(3000);
            }
        }
    }

    static void Read(string path, Action<int, bool> status, Action silent) {
        var handle = Usb.CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
        if (handle.IsInvalid) throw new Win32Exception();
        using (var stream = new FileStream(handle, FileAccess.ReadWrite, 1, true)) {
            var request = new byte[Size];
            request[0] = 0x02; request[1] = 0x0c; request[2] = 0x03; request[4] = 0x06; request[5] = 0x0c;
            var buffer = new byte[Size];
            var read = stream.ReadAsync(buffer, 0, Size);
            DateTime nextPoll = DateTime.UtcNow, lastReply = DateTime.UtcNow;
            while (true) {
                if (DateTime.UtcNow >= nextPoll) {
                    if (!stream.WriteAsync(request, 0, Size).Wait(1000)) throw new IOException("Schreiben blockiert");
                    nextPoll = DateTime.UtcNow.AddMilliseconds(PollMs);
                }
                if (read.Wait(200)) {
                    // Die Station schickt auch andere Meldungen (Lautstärke usw.), nur Akku zählt.
                    if (read.Result >= 9 && buffer[0] == 0x02 && buffer[1] == 0x0c && buffer[4] == 0x06 && buffer[2] >= 6) {
                        lastReply = DateTime.UtcNow;
                        status(buffer[6], buffer[8] != 0);
                    }
                    buffer = new byte[Size];
                    read = stream.ReadAsync(buffer, 0, Size);
                }
                if ((DateTime.UtcNow - lastReply).TotalMilliseconds > SilentMs) {
                    silent();
                    lastReply = DateTime.UtcNow;
                }
            }
        }
    }
}
