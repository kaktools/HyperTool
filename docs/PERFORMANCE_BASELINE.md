# HyperTool Performance-Baseline (Phase 2)

## Zweck
Dieses Dokument definiert den reproduzierbaren Ausgangszustand vor Implementierungsänderungen.

## Snapshot-Stand

1. Aktueller Arbeitsbranch: `feature/hypertool-performance-overhaul`
2. Referenz-Commit: `0eb17bb`
3. Backup-Branch: `backup/pre-overhaul-20261213-082828-0eb17bb`
4. Backup-Tag: `backup-pre-overhaul-20261213-082828`
5. Externes Vollbackup: `e:\Repos\KaKTools\_local_backups\HyperTool-20261213-082836`

## Gemessene Build/Test-Baseline (ohne Codeänderungen)
Messmethode: direkte CLI-Ausführung mit Zeitmessung.

### 1) Solution Build
Befehl:

`dotnet build HyperTool.sln -c Release`

Ergebnis:

1. Exitcode: `0`
2. Dauer: `18.273 s`
3. Auffälligkeit: 2 Warnungen `CS8600` in `src/HyperTool.Core/Services/HyperVSocketFileGuestClient.cs` (keine Build-Blocker)

### 2) Guest-Tests
Befehl:

`dotnet test src\HyperTool.Guest.Tests\HyperTool.Guest.Tests.csproj -c Release -v minimal`

Ergebnis:

1. Exitcode: `1`
2. Tests gesamt: `4`
3. Bestanden: `3`
4. Fehlgeschlagen: `1`
5. Fehlernder Test: `GuestConfigBackgroundCommunicationTests.Load_NewConfigWithBackgroundCommunicationEnabledTrue_ReadsTrue`
6. Fehlerstelle: `src/HyperTool.Guest.Tests/GuestConfigBackgroundCommunicationTests.cs` Zeile 46
7. Assertion: `Expected True, Actual False`

## Aktuelle Performance-/Betriebsmerkmale aus dem Code

### Host (WinUI)

1. USB-Auto-Refresh-Intervalle: `2s` (fast) / `3s` (slow)
2. Event-Debounce/Throttle für USB-Refresh: jeweils `320ms`
3. Diagnostics-Refresh-Debounce: `12s`
4. SessionEnding-Cleanup-Timeout: `22s`

Quelle:

1. `src/HyperTool.WinUI/App.xaml.cs`

### Core

1. Startup-Read-Cache aktiv (Schema `1`, MaxAge `12h`)
2. VM-Adapter-Runtime-Cache-TTL: `45s`
3. Guest-VM-Network-Cache-TTLs: `15s` / `45s`
4. Outbound Hyper-V Socket Concurrency Gate: `4`

Quellen:

1. `src/HyperTool.Core/ViewModels/MainViewModel.cs`
2. `src/HyperTool.Core/Services/HyperVSocketClientConcurrencyGate.cs`
3. `src/HyperTool.Core/Services/HyperVSocketConnectionOptions.cs`

### Guest

1. USB-Heartbeat-Intervall: `45s`
2. Hyper-V-Socket-Monitor-Heartbeat: `1min`
3. USB-Refresh-/Identity-Merge-Koordinator bereits vorhanden

Quelle:

1. `src/HyperTool.Guest/App.xaml.cs`

## Noch nicht belastbar messbar (ohne dediziertes Testbed)
Folgende KPI-Bereiche sind im aktuellen lokalen Zustand nicht seriös benchmarkbar und werden erst in der nächsten Phase mit Testumgebung erhoben:

1. VM-Ladezeit unter realer Hyper-V-Last (mehrere aktive VMs)
2. End-to-End-Latenz USB Attach/Detach Host↔Guest
3. Verhalten bei Geräte-Reenumeration und identischen Dongles
4. Socket-Reconnect-Verhalten bei künstlichen Verbindungsabbrüchen
5. Shutdown-Cleanup-Qualität unter echtem Windows SessionEnding

## Mindest-Messplan für die nächste Phase
Für jede Optimierungsiteration sollen mindestens erhoben werden:

1. `dotnet build HyperTool.sln -c Release` (Dauer, Warnungs-/Fehlerdelta)
2. `dotnet test src\HyperTool.Guest.Tests\HyperTool.Guest.Tests.csproj -c Release` (Passrate)
3. Host-Log-Marker: USB-Refresh-Zykluszeiten und Fehler-/Retry-Häufigkeit
4. Guest-Log-Marker: Refresh-Gründe, Merge-Rate, Heartbeat-/ACK-Frequenz
5. Vergleich vorher/nachher als Delta-Tabelle in den Release-Notizen der Optimierungsphase

## Wiederherstellung (verifiziert)

### Wiederherstellung über Backup-Branch

1. `git switch main`
2. `git branch restore/from-pre-overhaul backup/pre-overhaul-20261213-082828-0eb17bb`
3. `git switch restore/from-pre-overhaul`

### Wiederherstellung über Backup-Tag

1. `git switch --detach backup-pre-overhaul-20261213-082828`
2. optional neuer Branch: `git switch -c restore/from-backup-tag`

### Wiederherstellung über externes Vollbackup

1. Arbeitskopie schließen
2. Repository-Ordner durch `e:\Repos\KaKTools\_local_backups\HyperTool-20261213-082836` ersetzen
3. Danach `git status` prüfen

Hinweis: Diese Baseline ist bewusst unverändert und dient als Referenzpunkt für alle folgenden Maßnahmen.
