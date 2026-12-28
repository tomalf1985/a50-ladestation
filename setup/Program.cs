// A50 Ladestation: Programm und Installer in einer Datei.
//   ohne Parameter   Setup-Fenster
//   --run            Überwachung im Hintergrund (startet die Aufgabenplanung bei der Anmeldung)
//   --reconnect      USB-Anschluss der Station neu verbinden (Administratorrechte)
//   --apply <Daten>  Installation ausführen (Administratorrechte, wird vom Setup-Fenster gestartet)
//   --uninstall      Deinstallation, wie in den Windows-Einstellungen
//   --remove         Deinstallation ausführen (Administratorrechte)
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

[assembly: AssemblyTitle("A50 Ladestation")]
[assembly: AssemblyProduct("A50 Ladestation")]
[assembly: AssemblyDescription("Schaltet die Tonausgabe um, wenn das Astro A50 in der Ladestation liegt")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

static class Program {
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    [STAThread]
    static int Main(string[] args) {
        SetProcessDPIAware();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string mode = args.Length > 0 ? args[0] : "";
        try {
            switch (mode) {
                case "--run": return Monitor.Run(args.Length > 1 ? args[1] : Installer.ConfigFile);
                case "--reconnect": Usb.CyclePort(); return 0;
                case "--apply": Installer.Apply(args[1]); return 0;
                case "--uninstall": return Installer.Uninstall();
                case "--remove": Installer.Remove(); return 0;
                default: Application.Run(new SetupForm()); return 0;
            }
        } catch (Exception e) {
            if (mode == "--run" || mode == "--reconnect") Log.Write("Fehler: " + e.Message);
            else MessageBox.Show(e.Message, Installer.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}

static class Log {
    const long MaxBytes = 500000;
    static readonly object gate = new object();

    public static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "A50 Ladestation");

    public static void Write(string text) {
        lock (gate) {
            try {
                Directory.CreateDirectory(Folder);
                string file = Path.Combine(Folder, "a50-dock.log");
                if (File.Exists(file) && new FileInfo(file).Length > MaxBytes) File.Delete(file);
                File.AppendAllText(file, "[" + DateTime.Now.ToString("dd.MM.yyyy, HH:mm:ss") + "] " + text + "\r\n");
            } catch (IOException) { } catch (UnauthorizedAccessException) { } // darf die Überwachung nicht beenden
        }
    }
}

// Zwei Zeilen "draussen=..." und "station=..." mit den Namen der Ausgabegeräte.
class Config {
    public string Out = "", Dock = "";

    public static Config Load(string file) {
        var c = new Config();
        foreach (string line in File.ReadAllLines(file)) {
            int i = line.IndexOf('=');
            if (i < 0) continue;
            if (line.Substring(0, i) == "draussen") c.Out = line.Substring(i + 1);
            if (line.Substring(0, i) == "station") c.Dock = line.Substring(i + 1);
        }
        if (c.Out == "" || c.Dock == "") throw new InvalidDataException("Einstellungen unvollständig: " + file);
        return c;
    }

    public void Save(string file) {
        File.WriteAllLines(file, new[] { "draussen=" + Out, "station=" + Dock });
    }
}
