using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Windows.Forms;

// Überwacht die Station, schaltet den Ton um und steuert die Akkuanzeige.
static class Monitor {
    const int ReconnectMax = 3, ReconnectWaitMs = 30000, AudioTries = 6, AudioRetryMs = 10000;

    static readonly object audioGate = new object();
    static Config config;
    static Overlay overlay;
    static bool? lastDocked;
    static string lastLine = "";
    static int reconnects;
    static DateTime lastReconnect = DateTime.MinValue;

    public static int Run(string configFile) {
        bool first;
        using (new Mutex(true, "Local\\A50-Ladestation", out first)) {
            if (!first) return 0; // läuft bereits
            config = Config.Load(configFile);
            Log.Write("A50-Überwachung gestartet");
            overlay = new Overlay(Path.Combine(Log.Folder, "a50-farbe.txt"));
            overlay.Start();
            StartThread(ListenForStop);
            StartThread(delegate { Station.Watch(OnStatus, OnSilent, OnMissing); });
            Application.Run();
            Log.Write("A50-Überwachung beendet");
        }
        return 0;
    }

    static void StartThread(ThreadStart work) {
        new Thread(work) { IsBackground = true }.Start();
    }

    // Der Installer beendet das laufende Programm über diese Pipe.
    static void ListenForStop() {
        while (true) {
            try {
                using (var pipe = new NamedPipeServerStream(Installer.PipeName, PipeDirection.InOut, 1)) {
                    pipe.WaitForConnection();
                    if (new StreamReader(pipe).ReadToEnd() != "stop") continue;
                }
                overlay.BeginInvoke((Action)delegate { overlay.Hide(); Application.ExitThread(); });
                return;
            } catch (IOException) { Thread.Sleep(1000); } catch (UnauthorizedAccessException) { Thread.Sleep(1000); }
        }
    }

    static void Report(string line) {
        if (line == lastLine) return;
        lastLine = line;
        Log.Write(line);
    }

    static void OnStatus(int percent, bool docked) {
        reconnects = 0;
        Report((docked ? "IN DER LADESTATION" : "NICHT in der Ladestation") + " (Akku " + percent + " %)");
        overlay.SetPercent(docked ? -1 : percent);

        // Nur beim Wechsel (und beim Start) umschalten, damit eine spätere Auswahl von Hand bestehen bleibt.
        if (lastDocked == docked) return;
        lastDocked = docked;
        StartThread(delegate { SwitchAudio(docked); });
    }

    static void OnMissing() {
        Report("UNBEKANNT (Ladestation nicht gefunden)");
        overlay.SetPercent(-1);
    }

    static void OnSilent() {
        Report("UNBEKANNT (Station antwortet nicht)");
        overlay.SetPercent(-1);

        // Nach einem PC-Neustart bleibt die Station manchmal stumm, bis sie neu verbunden wird.
        if (reconnects >= ReconnectMax || (DateTime.UtcNow - lastReconnect).TotalMilliseconds < ReconnectWaitMs) return;
        reconnects++;
        lastReconnect = DateTime.UtcNow;
        Log.Write("Station wird neu verbunden (Versuch " + reconnects + " von " + ReconnectMax + ")");
        try { Installer.RunTool("schtasks.exe", "/run /tn \"" + Installer.ReconnectTask + "\""); }
        catch (Exception e) { Log.Write("Neu verbinden nicht möglich: " + e.Message); }
    }

    static void SwitchAudio(bool docked) {
        lock (audioGate) {
            // Kurz nach dem Windows-Start fehlt das Audiogerät eventuell noch, deshalb mehrere Versuche.
            for (int i = 0; i < AudioTries && lastDocked == docked; i++) {
                try {
                    Log.Write("Tonausgabe: " + Audio.SetDefault(docked ? config.Dock : config.Out));
                    return;
                } catch (Exception e) { Log.Write("Tonausgabe konnte nicht umgeschaltet werden: " + e.Message); }
                for (int t = 0; t < AudioRetryMs && lastDocked == docked; t += 200) Thread.Sleep(200);
            }
        }
    }
}
