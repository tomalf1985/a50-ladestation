# A50 Ladestation

Erkennt unter Windows, ob das Headset **Astro A50 (Gen 5)** in der Ladestation liegt, und schaltet die Tonausgabe passend um:

| Headset | Tonausgabe |
|---|---|
| in der Ladestation | Realtek USB Audio |
| draußen | A50 Voice |

Solange das Headset draußen ist, steht der Akkustand in Prozent links in der Taskleiste (ab 20 % rot). Ein Klick darauf öffnet die Farbauswahl: Schwarz, Rot, Gelb, Blau oder Pink.

Der Status wird direkt per USB von der Station gelesen, G HUB ist nicht nötig. Antwortet die Station nicht (kommt nach einem PC-Neustart vor), wird ihr USB-Anschluss automatisch neu verbunden.

## Installieren

[`A50-Ladestation-Setup.exe`](https://github.com/tomalf1985/a50-ladestation/releases/latest/download/A50-Ladestation-Setup.exe) herunterladen und starten, die beiden Audiogeräte auswählen und auf **Installieren** klicken. Node.js wird dafür nicht gebraucht. Entfernen geht über die Windows-Einstellungen unter „Installierte Apps“.

Die Datei ist nicht signiert, deshalb kann Windows beim ersten Start warnen. Selbst bauen (Ergebnis in `dist`):

```powershell
powershell -ExecutionPolicy Bypass -File .\setup\build.ps1
```

Der Rest dieser Anleitung beschreibt die Skript-Version ohne Installer.

## Voraussetzungen

- Windows 11
- Node.js 22 oder neuer
- Astro A50 Gen 5 (USB-ID `046d:0b1c`), andere Modelle werden nicht unterstützt

## Einrichten

Andere Audiogeräte trägst du oben in `a50-dock.js` bei `AUDIO_OUT` und `AUDIO_DOCK` ein. Die Namen zeigt `set-audio.ps1` ohne Parameter an.

Die Befehle in PowerShell im Projektordner ausführen.

**1. Unsichtbar mit Windows starten**

```powershell
$node = (Get-Command node).Source
$user = "$env:USERDOMAIN\$env:USERNAME"
$action = New-ScheduledTaskAction -Execute "$env:SystemRoot\System32\conhost.exe" -Argument "--headless `"$node`" `"$PWD\a50-dock.js`"" -WorkingDirectory "$PWD"
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $user
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)
Register-ScheduledTask -TaskName 'A50 Ladestation' -Action $action -Trigger $trigger -Settings $settings
```

**2. Automatisches Neuverbinden (PowerShell als Administrator)**

```powershell
powershell -ExecutionPolicy Bypass -File .\install-reconnect.ps1 -User "$env:USERDOMAIN\$env:USERNAME" -ResultFile "$env:TEMP\a50-install.txt"
```

Danach `start.bat` ausführen oder neu anmelden.

## Dateien

| Datei | Aufgabe |
|---|---|
| `a50-dock.js` | Hauptprogramm (`--once` fragt einmal ab, `--stop` beendet es) |
| `a50-status.ps1` | liest Akku- und Dock-Status von der Station |
| `a50-tray.ps1` | zeigt den Akkustand links in der Taskleiste an |
| `set-audio.ps1` | setzt das Windows-Standardausgabegerät |
| `station-neu-verbinden.ps1` | verbindet den USB-Anschluss der Station neu |
| `install-reconnect.ps1` | richtet das Neuverbinden ein |
| `start.bat`, `stop.bat` | Programm starten und beenden |

Was das Programm macht, steht in `a50-dock.log`.

## Entfernen

Beide Aufgaben (`A50 Ladestation`, `A50 Station neu verbinden`) in der Aufgabenplanung und den Ordner `C:\Program Files\A50astro` löschen.

## Hinweise

Das USB-Protokoll stammt aus der Dokumentation von [HeadsetControl](https://github.com/Sapd/HeadsetControl). Inoffizielles Projekt, nicht mit Logitech oder Astro verbunden.
