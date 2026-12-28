using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Installer {
    public const string AppName = "A50 Ladestation";
    public const string RunTask = "A50 Ladestation";
    public const string ReconnectTask = "A50 Station neu verbinden";
    public const string PipeName = "a50-dock";
    const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\A50Ladestation";

    // Liegt unter "Programme", damit nur Administratoren die Datei ändern können: Sie läuft teils mit deren Rechten.
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), AppName);
    static readonly string ExeFile = Path.Combine(Folder, "A50-Ladestation.exe");
    public static readonly string ConfigFile = Path.Combine(Folder, "einstellungen.txt");

    static string Self { get { return Application.ExecutablePath; } }

    public static void RunTool(string exe, string args) {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), args) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true
        };
        using (var p = Process.Start(info)) {
            string error = p.StandardError.ReadToEnd().Trim();
            p.WaitForExit();
            if (p.ExitCode != 0) throw new InvalidOperationException(exe + ": " + (error == "" ? "Fehler " + p.ExitCode : error));
        }
    }

    // Startet diese Datei mit Administratorrechten; null, wenn die Windows-Abfrage abgelehnt wurde.
    public static Process Elevate(string args) {
        try {
            return Process.Start(new ProcessStartInfo(Self, args) { UseShellExecute = true, Verb = "runas" });
        } catch (Win32Exception e) {
            if (e.NativeErrorCode == 1223) return null;
            throw;
        }
    }

    public static string Pack(string outDevice, string dockDevice) {
        string sid = WindowsIdentity.GetCurrent().User.Value;
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(sid + "\n" + outDevice + "\n" + dockDevice));
    }

    public static void Apply(string packed) {
        string[] parts = Encoding.UTF8.GetString(Convert.FromBase64String(packed)).Split('\n');
        if (parts.Length != 3) throw new ArgumentException("Ungültige Installationsdaten");
        string sid = new SecurityIdentifier(parts[0]).Value;

        StopRunning();
        Directory.CreateDirectory(Folder);
        if (!string.Equals(Self, ExeFile, StringComparison.OrdinalIgnoreCase)) CopySelf();
        new Config { Out = parts[1], Dock = parts[2] }.Save(ConfigFile);

        CreateTask(RunTask, sid, "--run", false);
        CreateTask(ReconnectTask, sid, "--reconnect", true);

        using (var key = Registry.LocalMachine.CreateSubKey(UninstallKey)) {
            key.SetValue("DisplayName", AppName);
            key.SetValue("DisplayVersion", Application.ProductVersion);
            key.SetValue("DisplayIcon", ExeFile);
            key.SetValue("InstallLocation", Folder);
            key.SetValue("UninstallString", "\"" + ExeFile + "\" --uninstall");
            key.SetValue("NoModify", 1);
            key.SetValue("NoRepair", 1);
            key.SetValue("EstimatedSize", (int)(new FileInfo(ExeFile).Length / 1024));
        }
        RunTool("schtasks.exe", "/run /tn \"" + RunTask + "\"");
    }

    static void CopySelf() {
        for (int i = 0; ; i++) {
            try { File.Copy(Self, ExeFile, true); return; }
            catch (IOException) { if (i >= 10) throw; Thread.Sleep(500); } // alte Version wird noch beendet
        }
    }

    static void CreateTask(string name, string sid, string args, bool admin) {
        string xml =
            "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
            "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">" +
            "<Triggers>" + (admin ? "" : "<LogonTrigger><Enabled>true</Enabled><UserId>" + sid + "</UserId></LogonTrigger>") + "</Triggers>" +
            "<Principals><Principal id=\"Author\"><UserId>" + sid + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>" +
            (admin ? "HighestAvailable" : "LeastPrivilege") + "</RunLevel></Principal></Principals>" +
            "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>" +
            "<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>" +
            "<ExecutionTimeLimit>" + (admin ? "PT1M" : "PT0S") + "</ExecutionTimeLimit>" +
            (admin ? "" : "<RestartOnFailure><Interval>PT1M</Interval><Count>3</Count></RestartOnFailure>") + "</Settings>" +
            "<Actions Context=\"Author\"><Exec><Command>" + SecurityElement.Escape(ExeFile) + "</Command><Arguments>" + args +
            "</Arguments></Exec></Actions></Task>";
        string file = Path.Combine(Folder, "aufgabe.xml");
        File.WriteAllText(file, xml, Encoding.Unicode);
        try { RunTool("schtasks.exe", "/create /f /tn \"" + name + "\" /xml \"" + file + "\""); }
        finally { File.Delete(file); }
    }

    static void StopRunning() {
        try {
            using (var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut)) {
                pipe.Connect(500);
                byte[] stop = Encoding.ASCII.GetBytes("stop");
                pipe.Write(stop, 0, stop.Length);
                pipe.Flush();
            }
            Thread.Sleep(1500);
        } catch (TimeoutException) { } catch (IOException) { } // läuft nicht oder beendet sich schon
    }

    public static int Uninstall() {
        if (MessageBox.Show("A50 Ladestation vom PC entfernen?", AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return 1;
        using (var p = Elevate("--remove")) {
            if (p == null) return 1;
            p.WaitForExit();
            if (p.ExitCode != 0) return 1;
        }
        foreach (string name in new[] { "a50-dock.log", "a50-farbe.txt" }) File.Delete(Path.Combine(Log.Folder, name));
        if (Directory.Exists(Log.Folder)) Directory.Delete(Log.Folder);
        MessageBox.Show("A50 Ladestation wurde entfernt.", AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        return 0;
    }

    public static void Remove() {
        StopRunning();
        foreach (string task in new[] { RunTask, ReconnectTask }) {
            try { RunTool("schtasks.exe", "/delete /f /tn \"" + task + "\""); } catch (InvalidOperationException) { } // schon weg
        }
        File.Delete(ConfigFile);
        Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, false);
        // Die eigene Datei ist noch in Benutzung, deshalb räumt cmd auf, sobald alle Fenster zu sind.
        string cmd = "/c for /l %i in (1,1,60) do if exist \"" + ExeFile + "\" (del /q \"" + ExeFile + "\" 2>nul & ping -n 2 127.0.0.1 >nul) else (rmdir \"" + Folder + "\" 2>nul & exit)";
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), cmd) {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory
        });
    }

    public static bool Installed { get { return File.Exists(ExeFile) && File.Exists(ConfigFile); } }
}

class SetupForm : Form {
    readonly ComboBox outBox = new ComboBox(), dockBox = new ComboBox();
    readonly Button install = new Button(), cancel = new Button();
    readonly Label status = new Label();

    public SetupForm() {
        Text = Installer.AppName + " – Setup";
        Font = new Font("Segoe UI", 9.75f);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(460, 330);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.White;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

        AddLabel("A50 Ladestation", 20, 16, 420, 32).Font = new Font("Segoe UI Semibold", 15f);
        AddLabel("Schaltet den Ton automatisch um und zeigt den Akkustand in der Taskleiste an.", 20, 52, 420, 40);
        AddLabel("Headset draußen – Ton über:", 20, 100, 420, 20);
        AddBox(outBox, 122);
        AddLabel("Headset in der Ladestation – Ton über:", 20, 162, 420, 20);
        AddBox(dockBox, 184);
        status.SetBounds(20, 228, 420, 40);
        Controls.Add(status);

        install.SetBounds(220, 282, 110, 32);
        install.Text = "Installieren";
        install.Click += delegate { StartInstall(); };
        cancel.SetBounds(338, 282, 102, 32);
        cancel.Text = "Abbrechen";
        cancel.Click += delegate { Close(); };
        Controls.Add(install);
        Controls.Add(cancel);
        AcceptButton = install;
        CancelButton = cancel;
        FillDevices();
    }

    Label AddLabel(string text, int x, int y, int w, int h) {
        var label = new Label { Text = text };
        label.SetBounds(x, y, w, h);
        Controls.Add(label);
        return label;
    }

    void AddBox(ComboBox box, int y) {
        box.DropDownStyle = ComboBoxStyle.DropDownList;
        box.SetBounds(20, y, 420, 28);
        Controls.Add(box);
    }

    void FillDevices() {
        var saved = new Config();
        if (Installer.Installed) {
            install.Text = "Aktualisieren";
            try { saved = Config.Load(Installer.ConfigFile); } catch (Exception) { } // dann gelten die Vorschläge
        }
        string current = Audio.DefaultName();
        foreach (string name in Audio.Names()) {
            outBox.Items.Add(name);
            dockBox.Items.Add(name);
        }
        Select(outBox, saved.Out, n => n.Contains("A50 Voice"), n => n.Contains("A50"));
        Select(dockBox, saved.Dock, n => n == current && !n.Contains("A50"), n => !n.Contains("A50"));

        bool found = Usb.FindStation() != null;
        status.Text = found ? "✓ A50-Ladestation gefunden" : "A50-Ladestation nicht gefunden. Unterstützt wird nur das Astro A50 der 5. Generation, per USB angeschlossen.";
        status.ForeColor = found ? Color.FromArgb(0, 120, 60) : Color.FromArgb(180, 60, 0);
        install.Enabled = outBox.SelectedIndex >= 0 && dockBox.SelectedIndex >= 0;
    }

    static void Select(ComboBox box, string saved, params Predicate<string>[] rules) {
        if (saved != "") box.SelectedItem = saved;
        foreach (var rule in rules) {
            foreach (string name in box.Items) {
                if (box.SelectedIndex >= 0) return;
                if (rule(name)) box.SelectedItem = name;
            }
        }
        if (box.SelectedIndex < 0 && box.Items.Count > 0) box.SelectedIndex = 0;
    }

    void StartInstall() {
        install.Enabled = cancel.Enabled = false;
        status.ForeColor = Color.Black;
        status.Text = "Wird installiert …";
        Process p = Installer.Elevate("--apply " + Installer.Pack((string)outBox.SelectedItem, (string)dockBox.SelectedItem));
        if (p == null) { Finish(false, "Abgebrochen: Windows braucht dafür deine Zustimmung."); return; }
        p.SynchronizingObject = this;
        p.Exited += delegate {
            bool ok = p.ExitCode == 0;
            Finish(ok, ok ? "✓ Fertig! Das Programm läuft und startet künftig mit Windows." : "Die Installation hat nicht geklappt.");
        };
        p.EnableRaisingEvents = true; // erst jetzt, sonst geht ein sehr schnelles Ende verloren
    }

    void Finish(bool ok, string text) {
        status.ForeColor = ok ? Color.FromArgb(0, 120, 60) : Color.FromArgb(180, 60, 0);
        status.Text = text;
        install.Enabled = !ok;
        cancel.Enabled = true;
        if (ok) cancel.Text = "Schließen";
    }
}
