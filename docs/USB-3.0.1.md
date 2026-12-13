# USB-Abgleich zwischen Host und Gast · 3.0.1

**Stand 13. Dezember 2026** · Die Änderungen betreffen den USB-Geräteabgleich. Der Software-Updater hat einen eigenen Ablauf.

## Für den ersten Test

1. Einstellungen sichern. V2 und V3 verwenden dieselben Installationskennungen und Konfigurationspfade. Die laufende Anwendung jeweils im Tray beenden.
2. Auf einem Testhost den Host 3.0.1 installieren. Danach in einer 64-Bit-Test-VM den WinUI-Gast 3.0.1 installieren.
3. Am Host die Freigabe und eine eventuelle Gastsperre prüfen. Im Gast das Gerät auswählen und Auto-Connect einschalten. Das erste Anfordern einer Freigabe setzt die nötigen Rechte des Hosts für usbipd voraus.
4. Einmal den Port wechseln. Im Gast Hauptfenster und Tray mit der Anzeige am Host vergleichen. Bei Bedarf die tatsächliche Zuordnung mit `usbipd list` am Host und `usbip port` im Gast abgleichen. Diese Befehle lesen den Zustand aus.

### Welche Profile bleiben gültig?

Die bestehende Umstecklogik und das Einlesen alter Schlüssel mit angehängtem `|busid:` bleiben erhalten. Die neue gemeinsame Prüfung erkennt unter anderem `hardware:1234:abcd` und `hardware:VID_1234&PID_ABCD` als dieselbe Modellkennung. Eine gespeicherte Revision muss zum Gerät passen. Vorhandene GUID- und Instanzprofile funktionieren, solange der Host die passende Kennung liefert. Bei einer geänderten GUID oder einem umbenannten Profil das gewünschte Gerät erneut zuordnen.

**Eine Bus-ID bezeichnet einen Anschluss.** Ein reiner Bus-Schlüssel oder ein künstlicher Freigabehinweis ohne Namen löst keinen automatischen Verbindungsversuch mehr aus. Das Profil bleibt in der Datei. Das Gerät einmal erneut auswählen und Auto-Connect aktivieren.

**Grenze bei baugleichen Geräten.** Hersteller, Produkt und Revision identifizieren oft nur ein Modell. Wenn zwei passende Geräte sichtbar sind, braucht der WinUI-Gast ein eindeutiges Profil, zum Beispiel über unterschiedliche, vom Host tatsächlich gelieferte Namen. Wenn der Host denselben Namen für beide liefert, manuell verbinden. Ist nur eines der baugleichen Geräte eingesteckt, kann eine reine Modellkennung die physischen Exemplare nicht unterscheiden.

## Befunde und Korrekturen

| Schritt | Befund | Änderung |
|---|---|---|
| Host-Inventar | Ohne Geräte und Metadaten ergab der Vergleich eine leere Zeichenfolge. Der Versand übersprang sie. Zuordnungen pro Port blieben bis zu drei Minuten im Cache. | Der Vergleich enthält auch den Freigabestatus des Hosts. Zuordnungen entstehen aus dem aktuellen Inventar. Die Beschreibung pro Bus enthält optional `HardwareIdentityKey` und `DeviceIdentityKey`. |
| Benachrichtigung | Der Host prüfte die geschriebene Bytezahl nicht. Erste Meldung und Folgeereignis konnten sich überschneiden. | Vollständige JSON-Zeilen, serialisierte Sendungen und drei Sekunden Sendefrist. Beim Broadcast werden Empfänger parallel bedient. Der Gast begrenzt den Verbindungsaufbau und verbindet sich nach einem Abbruch neu. |
| Abgleich | Ein Konfigurationsspeichern startete das Abonnement erneut. Schnell aufeinanderfolgende Meldungen konnten den letzten Abgleich verlieren. | Laufendes Abonnement weiterverwenden. Ereignisse direkt anzeigen und bei aktivem Kontext nach drei Sekunden erneut prüfen. Der Gast ersetzt die Liste als Ganzes und aktualisiert die WinUI-Ansicht im UI-Thread. |
| Geräteauswahl | Der Gast wertete die Freigabe-GUID als Ausschluss für Auto-Connect. Auf der anderen Seite galt ein USB/IP-Export ohne GUID als noch nicht freigegeben. | Lokale, bereits verbundene, fremd belegte und gesperrte Geräte aussortieren. Ein Export aus `usbip list -r` genügt als Freigabenachweis. Vor dem automatischen Anhängen Hardwarekennung abgleichen. |
| Profile | Unterschiedliche Schlüssel für Fenster und Tray. Änderungen konnten andere gleichartige Profile entfernen. | `UsbAutoConnectPolicy` übernimmt Zuordnung, Prüfung und Änderungen. Beim Trennen bleibt das zuvor ausgewählte Gerät das Ziel, auch wenn sich die Liste ändert. |
| Start und Wiederanlauf | Die verzögerte Startprüfung konnte auf die Updateabfrage warten. Der Nachlauf einer Host-Meldung durfte kein Auto-Connect ausführen. Nach Ablauf einer Sperrfrist fehlte teils ein neues Ereignis. | Start vor der Updateabfrage. Erzwungener Abgleich nach Push und Wiederverbindung. Bei fehlgeschlagenem Abgleich mit aktivem Profil ein begrenzter Nachversuch nach fünf Sekunden. Nach einem Attach-Fehler ein zusätzlicher Versuch nach etwa 20 Sekunden. Nach frischem Erfolg bleibt der 45-Sekunden-Schutz bestehen. Die Zeitgeber lesen den Katalog erneut. Regelmäßige Hintergrundabfragen bleiben optional. |

## Diagnose

Im Gast bei aktivierter Debug-Protokollierung nach `usb.push.catalog_applied` und `usb.refresh.begin` suchen. Die Auslöser `push-followup-refresh` und `auto-connect-retry` zeigen Nachprüfungen. `usb.autoconnect.backoff.active`, `usb.autoconnect.reconnect_suppressed` und `usb.autoconnect.disconnect_cooldown.active` erklären Wartezeiten. `usb.connect.begin` und `usb.connect.success` mit der aktuellen Bus-ID und der Rückmeldung am Host vergleichen.

Wenn usbipd beim Beenden den Zugriff verweigert, prüfe die verbliebenen Freigaben und die Rechte des Hosts. Dieser Befund allein erklärt noch keinen Fehler beim Verbinden.

## Nachweis und offene Abnahme

Der Release-Build und die 65 automatisierten Tests liefen lokal. Die 16 neuen Fälle in `src/HyperTool.Guest.Tests/UsbWorkflowTests.cs` prüfen unter anderem Profile, Freigaben, Portwechsel, Ereignisarten und zwei aufeinanderfolgende Meldungen mit 200 und null Geräten über TCP-Loopback. Diese Tests führen weder usbipd noch den virtuellen USB-Treiber oder AF_HYPERV aus.

| Noch auf Testsystemen durchführen | Erfolgskriterium |
|---|---|
| Gast vor Host starten, automatische Hintergrundabfrage deaktivieren, Host nachstarten | Das Profil wird nach Wiederverbindung geprüft. Ein bereits freigegebenes Gerät verbindet sich ohne manuellen Refresh. |
| Anschluss wechseln und anderes Modell am alten Port einsetzen | Nur das passende Modell erhält eine Verbindung. Alte Port-Metadaten verschwinden. |
| Letztes Gerät entfernen, kurz darauf wieder einstecken | Gast und Tray zeigen nach dem Abgleich dieselben Geräte wie der Host. Bei aktivem Schutzfenster nach 45 Sekunden nochmals prüfen. |
| Zwei gleiche Geräte, zwei Gäste, Gastsperre und fremde Belegung | Mehrdeutige oder gesperrte Geräte werden übersprungen. Nur ein Gast hält die Verbindung. |
| Profil in Fenster und Tray ändern, Verbindung trennen und Deaktivieren wählen | Das richtige Profil bleibt aus. Ein anderes benanntes Profil bleibt erhalten. |
| USB-Freigabe am Host aus- und einschalten, Gast in den Ruhezustand versetzen, Hostdienst neu starten | Nach Wiederverbindung stimmen Verfügbarkeit und tatsächlicher Anschluss überein. Kein Wiederholungssturm. |
| Gast und Host beenden | Keine verwaisten Gast-Ports. Freigabestatus gemäß Einstellungen. Berechtigungsfehler gesondert erfassen. |

Weitere Prüfschritte stehen im [USB-Testplan](usb-refresh-manual-testplan.md).
