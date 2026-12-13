# HyperTool Architektur-Analyse (Phase 2)

## Ziel und Rahmen
Dieses Dokument fasst den aktuellen technischen Ist-Zustand zusammen, ohne Implementierungsänderungen. Die Analyse basiert auf dem Stand des Branches `feature/hypertool-performance-overhaul` mit Commit `0eb17bb`.

Bewusst aus der Hauptbewertung ausgenommen: `backup/` (historische Snapshot-Kopie innerhalb des Repos, sonst Doppelzählungen bei Suchen).

## Systemübersicht
HyperTool besteht aus drei zentralen Laufzeitteilen:

1. `src/HyperTool.WinUI`: Host-App (WinUI 3, UI, Lifecycle, Hintergrund-Loops, Hyper-V-Socket-Hostlistener)
2. `src/HyperTool.Core`: gemeinsame Modelle/Services (Hyper-V PowerShell, USB-IP Integration, Sockets, Konfiguration)
3. `src/HyperTool.Guest`: Guest-App (USB-Refresh, Auto-Connect, Host-Identity-Verarbeitung, Guest-Diagnostik)

Zusätzlich:

1. `src/HyperTool.Guest.Tests`: derzeit nur ein kleiner Teilbereich automatisiert getestet
2. `src/HyperTool.Guestx86`: x86-Variante des Guests

## Technische Hauptbausteine

### Host-Lifecycle und Orchestrierung
In `src/HyperTool.WinUI/App.xaml.cs` werden beim Start Socket-Dienste, Background-Loops und Tray-Funktionen hochgefahren. Besonders relevant:

1. Session-Ending-Hook mit Shutdown-Cleanup-Fenster (`HostSessionEndingCleanupTimeoutSeconds = 22`)
2. USB-Refresh-Gating und Debounce/Throttle (`_hostUsbRefreshGate`, 320 ms Event-Debounce/Throttle)
3. Mehrere periodische Loops (USB Auto-Refresh, Diagnostics, Host-Hyper-V-Monitor)

### Domänen- und Zustandsorchestrierung
`src/HyperTool.Core/ViewModels/MainViewModel.cs` ist der zentrale Zustandshub:

1. VM-Laden, Switch-/Adapter-Verwaltung, Checkpoints, Export/Import
2. USB-Liste inkl. Metadaten/Statusabbildung
3. Startup-Read-Cache (`host-startup-read-cache.json`, Schema `1`, MaxAge `12h`)
4. Runtime-Caches für VM-Netzwerkadapter und weitere beschleunigte Pfade

### Hyper-V-Zugriffspfad
`src/HyperTool.Core/Services/HyperVPowerShellService.cs` kapselt den Großteil der Hyper-V-Operationen über PowerShell-Aufrufe (Get/Start/Stop/Checkpoint/Import/Export/Switch/Adapter).

Beobachtung:

1. Sehr breites API-Spektrum in einer Klasse
2. Viele wiederholte Process/PowerShell-Ausführungspfade
3. Import/Export und Netzwerkoperationen sind funktionsreich, aber zentral stark konzentriert

### Guest-USB- und Host-Identity-Pfad
`src/HyperTool.Guest/App.xaml.cs` enthält die zentrale Guest-Logik:

1. koordinierter USB-Refresh mit Merge/Throttle
2. Host-Identity-Fetch via Hyper-V Socket
3. Metadaten-Merge (`ApplyHostUsbMetadata`, `MergeHostIdentityOnlyUsbDevices`)
4. Heartbeat-/Diagnose-ACK-Fluss (`usb-heartbeat`)

## Bestehende Stärken

1. Es existiert bereits eine solide Basis für Stabilität: Debounce, Throttle, Replay und mehrere Schutzpfade bei temporären Fehlern.
2. Startup-Beschleunigung ist vorhanden (Startup-Read-Cache + Hintergrund-Live-Refresh).
3. Host-Shutdown ist bereits gehärtet (SessionEnding-Hook, erzwungenes Cleanup-Fenster).
4. Concurrency-Steuerung ist grundsätzlich vorhanden (Semaphoren/Gates in wichtigen Pfaden).

## Zentrale Risiken und Engstellen (Ist-Zustand)

### 1) Hohe Komplexität in wenigen großen Orchestrierungsklassen
Betroffene Dateien:

1. `src/HyperTool.Core/ViewModels/MainViewModel.cs`
2. `src/HyperTool.WinUI/App.xaml.cs`
3. `src/HyperTool.Guest/App.xaml.cs`

Auswirkung:

1. Erhöhte Regression-Gefahr bei Änderungen
2. Erschwerte gezielte Performance-Optimierung
3. Schwerere Testbarkeit

### 2) Hyper-V-Operationen sind funktional breit, aber stark gebündelt
Betroffene Datei:

1. `src/HyperTool.Core/Services/HyperVPowerShellService.cs`

Auswirkung:

1. Optimierungen an einzelnen Teilpfaden sind schwieriger entkoppelbar
2. Risiko für Seiteneffekte bei Refactorings

### 3) USB-Pipeline Host↔Guest ist robust, aber zeitkritisch und nebenläufig
Betroffene Dateien:

1. `src/HyperTool.WinUI/App.xaml.cs`
2. `src/HyperTool.Guest/App.xaml.cs`
3. `src/HyperTool.Core/Services/UsbGuestConnectionRegistry.cs`

Auswirkung:

1. Timing-sensitive Effekte (Debounce/Throttle/Gate-Reihenfolge)
2. Erhöhter Bedarf an Last- und Integrations-Tests statt nur Unit-Tests

### 4) Mischung aus Dateicache, Runtime-Cache und Live-Refresh
Betroffene Datei:

1. `src/HyperTool.Core/ViewModels/MainViewModel.cs`

Auswirkung:

1. Performance gut beeinflussbar, aber Korrektheit hängt von konsistenter Cache-Invalidierung ab
2. Sonderfälle (leere Live-Listen, temporäre Lücken) müssen strikt behandelt werden

### 5) Fehlende dedizierte Clone-Funktion
Status:

1. Es gibt Import-Modi (`copy/register/restore`) für VM-Import
2. Keine separate End-to-End-Clone-Funktion mit eigenem UX- und Validierungsfluss

Betroffene Datei:

1. `src/HyperTool.Core/ViewModels/MainViewModel.cs` (Import-Modusauswahl)

## Testlage (Ist)
Automatisierte Tests sind derzeit stark unterrepräsentiert für die kritischen Host-/USB-/Hyper-V-Orchestrierungspfade.

Aktuell sichtbar:

1. `src/HyperTool.Guest.Tests/GuestConfigBackgroundCommunicationTests.cs`

Fehlend im Verhältnis zum Risiko:

1. systematische Tests für Host-USB-Zustandsmaschine
2. Integrationsszenarien Host↔Guest bei Last und Reconnect
3. Regressionstests für Cache-Fallback- und Shutdown-Cleanup-Sequenzen

## Architektur-Fazit
Die Codebasis enthält bereits viele sinnvolle Stabilitätsmechanismen, aber die Hauptkomplexität konzentriert sich in wenigen großen Klassen. Für die nächste Optimierungsphase ist daher ein chirurgischer, phasenweiser Ansatz sinnvoll:

1. zuerst Messbarkeit und eng abgegrenzte Performance-Hotspots
2. danach gezielte Entkopplung der kritischen Pfade
3. parallel deutlicher Ausbau der Testabdeckung für genau diese Hotspots

Dieses Dokument bildet die Grundlage für den priorisierten Umsetzungsplan in `docs/OPTIMIZATION_PLAN.md`.
