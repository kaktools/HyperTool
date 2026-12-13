# HyperTool Optimierungsplan (priorisiert, Phase 3+)

## Status dieses Dokuments

1. Phase 1 (Sicherung) abgeschlossen
2. Phase 2 (technische Analyse + Baseline) abgeschlossen
3. Phase 3 (Messbarkeit/Sicherheitsnetz) abgeschlossen
4. Phase 4 (VM-Liste/Startup-Leseweg) abgeschlossen
5. Phase 5 (USB-Pipeline Host+Guest) abgeschlossen
6. Phase 6 bis 10 gestartet (inkrementelle Umsetzung in Arbeit)

Dieses Dokument beschreibt die priorisierte Umsetzung in kontrollierten Schritten. Gemäß Vorgabe erfolgt keine Implementierung ohne explizite Freigabe.

## Leitprinzipien

1. Kein Big-Bang-Refactoring
2. Jede Maßnahme mit messbarem Vorher/Nachher-Nutzen
3. USB-/Hyper-V-Pfade zuerst stabilisieren, dann strukturieren
4. Nach jeder Phase Build/Test/Smoke-Validierung
5. Bei Risikoänderungen: sofortiger Rollback-Pfad über Backup-Branch/Tag

## Priorisierte Roadmap

## Phase 3: Messbarkeit und Sicherheitsnetz (höchste Priorität)
Ziel: Vor größeren Eingriffen belastbare Telemetrie und Regression-Schutz aufbauen.

Umfang:

1. Einheitliche Metrikpunkte für VM-Liste, USB-Refresh, Socket-Reconnect, Shutdown-Cleanup
2. Baseline-Logs klar strukturieren (korrelierbare Event-IDs/Fingerprints)
3. Test-Harness für kritische Orchestrierungslogik vorbereiten

Akzeptanzkriterien:

1. Build stabil (`dotnet build` grün)
2. Bestehende Testfehlerlage dokumentiert und reproduzierbar
3. Erste Mess-Deltas pro Lauf auswertbar

## Phase 4: Hyper-V VM-Liste und Startup-Leseweg optimieren
Ziel: Schnellere und robustere VM-Darstellung ohne inkonsistente Zustände.

Umfang:

1. Startup-Cache-, Live-Refresh- und Fallback-Pfade konsolidieren
2. VM-/Switch-/Adapter-Leseoperationen technisch klar trennen
3. Hotspot-Operationen minimieren (unnötige Voll-Refreshs reduzieren)

Akzeptanzkriterien:

1. Schnellere initiale VM-Verfügbarkeit im UI
2. Keine Regression bei leerer oder temporär fehlerhafter Hyper-V-Antwort
3. Stabiler Build/Test-Status

## Phase 5: USB-Pipeline Host+Guest optimieren (E2E)
Ziel: Geringere Latenz, weniger Refresh-Stürme, stabile Attach/Detach-Semantik.

Umfang:

1. Host-Gating/Throttle-Pfade gezielt entschlacken
2. Guest-Refresh-Koordinator weiter schärfen (Priorisierung nach Triggern)
3. Host-Identity- und USB-Metadaten-Push so timen, dass UI und realer Zustand konsistent bleiben
4. Robustheit gegen Reenumeration/kurze Disconnect-Reconnect-Zyklen erhöhen

Akzeptanzkriterien:

1. Keine unerwarteten Auto-Unshares/-Detaches bei normalen Replug-Szenarien
2. Spürbar weniger redundante Refreshes
3. Stabilere Sicht auf Attached-Zustände zwischen Host und Guest

## Phase 6: Backup-/Restore-Redesign
Ziel: Klarer, verlässlicher und nachvollziehbarer Sicherungs-/Wiederherstellungsfluss.

Umfang:

1. Backup-/Restore-Prozess fachlich und technisch klar trennen (VM-Daten vs. Konfiguration)
2. Validierungs- und Fehlerpfade verbessern (z. B. Teilfehler transparent machen)
3. Dokumentierte Wiederherstellungsmodi für operative Nutzung

Akzeptanzkriterien:

1. Wiederherstellungsschritte sind deterministisch dokumentiert
2. Fehlerfälle führen nicht zu stillen Halbzuständen
3. Operator kann den Zustand eindeutig verifizieren

## Phase 7: Neue dedizierte VM-Clone-Funktion
Ziel: Klonen als eigener First-Class-Flow statt indirekter Import-Umweg.

Umfang:

1. Eigenen Clone-Use-Case definieren (Name, Zielpfad, Konfliktregeln, Fortschritt)
2. UI-Flow für Clone ergänzen
3. Service-seitig klar von Import/Restore abgrenzen

Akzeptanzkriterien:

1. Clone ohne manuelle Export/Import-Zwischenschritte nutzbar
2. Fortschritt und Fehler für Nutzer transparent
3. Keine Regression bestehender Importmodi (`copy/register/restore`)

## Phase 8: Architekturqualität und Entkopplung
Ziel: Wartbarkeit erhöhen und Regression-Risiko senken.

Umfang:

1. Verantwortlichkeiten in den großen Orchestrierungsklassen aufteilen
2. Nebenläufigkeitspfade technisch klarer kapseln
3. Servicegrenzen zwischen Host/Guest/Core schärfen

Akzeptanzkriterien:

1. Reduzierte Komplexität pro Datei/Klasse
2. Bessere Testbarkeit einzelner Subsysteme
3. Keine funktionalen Regressionen in Kernpfaden

## Phase 9: Testausbau (Unit + Integration + Lastnahe Szenarien)
Ziel: Kritische Flows dauerhaft absichern.

Umfang:

1. Tests für Host-USB-Zustandsübergänge und Guest-Auto-Connect
2. Integrationsnahe Tests für Host↔Guest-Meldungsfluss
3. Regressionstests für SessionEnding- und Cleanup-Szenarien

Akzeptanzkriterien:

1. Deutlich höhere Abdeckung der risikoreichen Pfade
2. Reproduzierbare Tests für zuvor fehleranfällige Timing-Szenarien
3. Testlauf als fester Merge-Gate

## Phase 10: Dokumentation und Rollout
Ziel: Betriebsreife, Nachvollziehbarkeit und sichere Übergabe.

Umfang:

1. Aktualisierung von README/Release Notes/Migrationshinweisen
2. Betriebschecklisten und Troubleshooting ergänzen
3. Rollout- und Rollback-Prozeduren finalisieren

Akzeptanzkriterien:

1. Operator-Dokumentation vollständig und verständlich
2. Rollout kann ohne implizites Projektwissen durchgeführt werden
3. Rollback jederzeit klar ausführbar

## Risiko- und Governance-Modell

1. Jede Phase endet mit Checkpoint (Build/Test/Smoke + Doku-Update)
2. Keine Parallel-Refactorings über mehrere Hochrisiko-Pfade gleichzeitig
3. Bei unerwartetem Verhalten sofort Stopp und Rücksprung auf Backup-Stand
4. Änderungen an USB-Shutdown-/Detach-Logik nur mit gezielten Tests

## Sofortige nächste Aktion (nach Freigabe)
Nach Ihrer Implementierungsfreigabe startet Phase 3 mit:

1. Mess-/Telemetrie-Feinkonzept
2. kleinstmöglichem ersten PR-Schnitt
3. direkter Validierung gegen die in `docs/PERFORMANCE_BASELINE.md` dokumentierte Ausgangslage
