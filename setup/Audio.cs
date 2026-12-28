using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

[StructLayout(LayoutKind.Sequential)]
struct PropertyKey { public Guid fmtid; public int pid; }

[StructLayout(LayoutKind.Sequential)]
struct PropVariant { public short vt; public short r1, r2, r3; public IntPtr p; public IntPtr p2; }

[ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPropertyStore {
    void GetCount(out int count);
    void GetAt(int index, out PropertyKey key);
    void GetValue(ref PropertyKey key, out PropVariant value);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDevice {
    void Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    void OpenPropertyStore(int access, out IPropertyStore store);
    void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceCollection {
    void GetCount(out int count);
    void Item(int index, out IMMDevice device);
}

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceEnumerator {
    void EnumAudioEndpoints(int flow, int stateMask, out IMMDeviceCollection devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
}

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
class MMDeviceEnumerator { }

// Nicht dokumentierte Windows-Schnittstelle; nur SetDefaultEndpoint wird benutzt.
[ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPolicyConfig {
    void Unused1(); void Unused2(); void Unused3(); void Unused4(); void Unused5();
    void Unused6(); void Unused7(); void Unused8(); void Unused9(); void Unused10();
    void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
}

[ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
class PolicyConfigClient { }

class Device { public string Id; public string Name; }

static class Audio {
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant v);

    static List<Device> List() {
        var result = new List<Device>();
        IMMDeviceCollection devices;
        ((IMMDeviceEnumerator)new MMDeviceEnumerator()).EnumAudioEndpoints(0, 1, out devices);
        int count; devices.GetCount(out count);
        for (int i = 0; i < count; i++) {
            IMMDevice d; devices.Item(i, out d);
            string id; d.GetId(out id);
            IPropertyStore store; d.OpenPropertyStore(0, out store);
            var key = new PropertyKey { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
            PropVariant v; store.GetValue(ref key, out v);
            result.Add(new Device { Id = id, Name = Marshal.PtrToStringUni(v.p) });
            PropVariantClear(ref v);
        }
        return result;
    }

    static string Default(int role) {
        IMMDevice d;
        int hr = ((IMMDeviceEnumerator)new MMDeviceEnumerator()).GetDefaultAudioEndpoint(0, role, out d);
        if (hr != 0) return "";
        string id; d.GetId(out id);
        return id;
    }

    public static List<string> Names() { return List().ConvertAll(d => d.Name); }

    public static string DefaultName() {
        string id = Default(1);
        var device = List().Find(d => d.Id == id);
        return device == null ? "" : device.Name;
    }

    // Macht das Gerät zum Standard für alles, auch für Anrufe. Gibt den Namen zurück.
    public static string SetDefault(string name) {
        var device = List().Find(d => d.Name == name);
        if (device == null) throw new InvalidOperationException("\"" + name + "\" nicht gefunden");
        var policy = (IPolicyConfig)new PolicyConfigClient();
        for (int role = 0; role < 3; role++) policy.SetDefaultEndpoint(device.Id, role);
        for (int role = 0; role < 3; role++)
            if (Default(role) != device.Id) throw new InvalidOperationException("Windows hat \"" + name + "\" nicht übernommen");
        return device.Name;
    }
}
