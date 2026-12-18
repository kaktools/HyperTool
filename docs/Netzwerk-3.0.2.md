# Netzwerk und VMConnect in HyperTool 3.0.4

## Welchen Namen verwendet VMConnect?

Für die lokale Konsole empfiehlt HyperTool den Computernamen mit dem DNS-Suffix des Hosts, sofern eines vorhanden ist. Bei einem Update werden gespeicherte Loopback-Ziele wie `localhost` automatisch ersetzt. Unter **Einstellungen → VMConnect Host → Auf empfohlenen Namen setzen** kannst du die Empfehlung auch manuell übernehmen. Speichere die Einstellungen und öffne die Konsole erneut. Bereits offene Sitzungen behalten ihr ursprüngliches Ziel.

Bei einer Zertifikatswarnung prüfe den angezeigten Zielnamen und die Identität des Hosts. Die Einstellung ändert weder die Zertifikatsprüfung noch den Modus einer Sitzung.

## Welche Sitzung läuft?

Die Schaltfläche für die erweiterte Sitzung in der [VMConnect-Symbolleiste](https://learn.microsoft.com/windows-server/virtualization/hyper-v/enhanced-session-mode) zeigt den Modus der aktuellen Verbindung. Die erweiterte Sitzung verwendet RDP. Ein Verbindungsabbruch beim Wechsel der Netzwerkkarte allein beweist weder diesen Modus noch die Ursache des Abbruchs.

- Für einen Test mit einer VM in der Symbolleiste die **einfache Sitzung** wählen. Dabei können Zwischenablage, Audio und Laufwerksumleitung entfallen.
- Unter **Einstellungen → VMConnect-Optionen beim Öffnen anzeigen** steuert HyperTool den [Dialog für Verbindungsoptionen](https://learn.microsoft.com/en-us/windows-server/virtualization/hyper-v/use-local-resources-virtual-machine-connection). Auch bei deaktivierter Option kann die Sitzung erweitert sein.
- **Einstellungen → Erweiterte Sitzung · lokale Hyper-V-Richtlinie** zeigt, was dieser Rechner erlaubt. „Nur einfache Sitzungen“ ändert die [Richtlinie für den ganzen Host](https://learn.microsoft.com/powershell/module/hyper-v/set-vmhost). Bei Bedarf über denselben Dialog wieder zulassen. Die Konsole danach neu verbinden.
- Lediglich die Konsole nutzt den eingetragenen VMConnect-Host. Die Richtlinie bezieht sich immer auf den Rechner, auf dem HyperTool Host läuft.

## Vergleichstest

1. Verwende eine Test-VM mit angemeldetem Benutzer. Speichere offene Arbeit. Öffne die Konsole lokal mit dem empfohlenen Computernamen. Notiere Uhrzeit, Sitzungsmodus und aktive Netzwerkkarte.
2. Wechsle in der einfachen Sitzung zunächst nur den Host-Uplink, etwa von LAN auf WLAN. Beobachte, ob die Konsole offen bleibt und ob Windows erneut zur Anmeldung auffordert.
3. Teste getrennt davon den Wechsel genau einer virtuellen Karte zwischen zwei vorhandenen Switches. Kontrolliere die zweite Netzwerkkarte sowie Hauptfenster und Tray auf beiden Seiten. Eine IP-Verbindung des Gasts kann sich bei einer neuen Adresse unterbrechen.
4. Falls erweiterte Sitzungen bereits erlaubt sind, vergleiche den Ablauf mit einer erweiterten Sitzung. Berücksichtige auch die Richtlinien für Bildschirmsperre und erneute Anmeldung. Die VM muss dafür nicht neu gestartet werden.
5. Bei einem Abbruch Zeitpunkt, gewählten Modus und die HyperTool-Aktivitäten vergleichen. Die Windows-Ereignisanzeige auf dem Host und im Gast hilft, einen Konsolenabbruch von einer Sitzungssperre oder einer Änderung der VM zu unterscheiden.

## Windows-Netzprofil

Unter **Maschinen → Hostnetzwerk & Profile** zeigt „Aktualisieren“ die aktuelle Zuordnung. Nur bekannte, vertrauenswürdige Netzwerke auf Privat setzen. Das [Windows-Netzprofil](https://learn.microsoft.com/powershell/module/netconnection/set-netconnectionprofile) beeinflusst unter anderem Firewallregeln. Es ist keine Voraussetzung für eine einfache VMConnect-Sitzung. Domänenprofile und mehrdeutige Zuordnungen bleiben gesperrt.

Für einen Funktionstest an einem isolierten Adapter zuerst die Administratoranfrage abbrechen und die unveränderte Kategorie prüfen. Anschließend die Änderung bestätigen, aktualisieren und die ursprüngliche Einstellung wiederherstellen. Andere Adapter müssen unverändert bleiben.
