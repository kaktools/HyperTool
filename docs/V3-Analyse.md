# HyperTool V3 · Architektur, Änderungen und Freigabeprüfung

**Stand 13. Dezember 2026** · Basis 2.7.2, Commit `1bd9769`. Die Installations- und Dienstkennungen bleiben mit V2 identisch. Für ein produktives Update fehlt die Abnahme auf einem Hyper-V-Testhost mit realem Gast.

[Host dunkel](V3-WinUI-dark.png) · [Host hell](V3-WinUI-light.png) · [Gast dunkel](V3-Guest-dark.png) · [Gast hell](V3-Guest-light.png)

[USB-Abgleich und Auto-Connect in 3.0.1](USB-3.0.1.md)

## Was geprüft wurde

Der Ausgangsstand umfasst 119 C#-Dateien mit 69.039 Zeilen einschließlich der Tests, ohne generierte Dateien. Untersucht wurden die lokalen Projekte, insbesondere die Aufrufwege für VM-Steuerung, USB/IP, Netzwerk, Dateien, Updates, Konfiguration, Tray, Diagnose und Shutdown. Hinzu kommen die Installer, Skripte und vorhandenen Testpläne. Die Bewertung verbindet statische Durchsicht mit Build, lokalen Tests und einer isolierten Sichtprüfung. Eine vollständige Pfadabdeckung gibt es nicht.

| Bereich | Aufgabe im Bestand | Wo die Weiterentwicklung ansetzen sollte |
|---|---|---|
| Host, WinUI 3 | `App.xaml.cs` startet Dienste, Tray und Überwachung. `MainWindow.cs` baut die Oberfläche. | Start, Ende und Wiederanlauf der Dienste in einer Klasse mit explizitem Lebenszyklus bündeln. |
| Core | `MainViewModel.cs` koordiniert VM- und Gerätezustand. `HyperVPowerShellService.cs` führt die Hyper-V-Befehle aus. | VM-Inventar, Befehle, USB-Zuordnung und Transferablauf trennen. VM-ID auch beim letzten schreibenden Aufruf verwenden. |
| Gast, WinUI 3 | `App.xaml.cs` verbindet USB-Transport, Auto-Connect, Ereignisse und Rückmeldungen. `GuestWinFspMountService.cs` bedient die Dateisystem-Callbacks. | Gemeinsames Zustandsmodell für Hauptfenster und Tray. Eigene Tests für konkurrierende und verspätete Ereignisse. |
| Tests und Auslieferung | xUnit und separate Paketierung der x64-Installer. | Eine CI-Pipeline für sauberen Checkout, Build, Tests, signierte Pakete und Update-Test einrichten. |

## So kommunizieren Host und Gast

- **USB** nutzt im WinUI-Gast einen Loopback-Proxy. Der Host-Tunnel verbindet sich lokal mit usbipd auf Port 3240. Der eigentliche Datenstrom läuft getrennt von Freigabeanforderungen, Änderungsbenachrichtigungen und Diagnosemeldungen. Ein angezeigter Dienststatus belegt deshalb noch keine erfolgreiche Geräteverbindung.
- **Netzwerk** nutzt den Host-Identity-Kanal. Der Host ermittelt die VM und schaltet den gewünschten Adapter um. Der Host kann je nach Konfiguration zusätzlich HNS neu starten. Dieser Schritt betrifft den Host insgesamt und gehört in einen gesonderten Abnahmetest.
- **Dateien** nutzen getrennte Dienste für Katalog und Dateioperationen. Der Gast bildet die Freigaben als Ordner eines WinFsp-Laufwerks ab. Der Host prüft bei jedem Zugriff die Freigabe und den Schreibschutz. JSON und Base64 erleichtern die Diagnose, kosten bei großen Blöcken aber Speicher und Bandbreite.
- **Überwachung** läuft über einen eigenen Ressourcenkanal. Die sieben Dienstkennungen stehen in `HyperVSocketUsbTunnelDefaults.cs`. Die V3 behält die Dienstkennungen bei. Die Host-Antwort enthält ab 3.0.1 zwei zusätzliche optionale Felder für die USB-Identität. Eine gemischte Installation V2/V3 wurde nicht getestet.

## Befunde und umgesetzte Änderungen

| Priorität | Beobachtung im Ausgangsstand | V3 und Konsequenz |
|---|---|---|
| Hoch | `HyperVSocketFileHostListener.HandleMove` löschte bei Überschreiben zuerst das Ziel, bei Verzeichnissen rekursiv. | Dateien werden direkt mit Überschreiboption verschoben. Bestehende Zielordner führen zu einem Konflikt. Es gibt keine automatische Ordnerzusammenführung. |
| Hoch | Der leere relative Pfad bezeichnete auch bei Änderungen den Freigabeordner selbst. Die bisherige Pfadprüfung war rein textuell. | Schreiben am Stamm, ungültige Windows-Pfadsegmente und Reparse Points unterhalb der Freigabe werden abgewiesen. Der WinUI-Gast lehnt Umbenennungen über Freigabegrenzen ab. Verknüpfungen und bestimmte Cloud-Platzhalter sind damit eingeschränkt. |
| Hoch | Eine mitgelieferte VM-ID hatte Vorrang vor der Socket-Identität. Ein gleicher Gastname konnte für einen Cache-Treffer genügen. | USB-Freigabe, Netzwerkübersicht und Switch-Befehl benötigen die am Socket ermittelte VM-ID. Der Switch-Wechsel prüft sie zusätzlich gegen das laufende Inventar. Bei fehlender ID wird der Befehl abgelehnt. |
| Hoch | `PersistentHyperVConnection` konnte bei verlorener Antwort auch Anhängen, Verschieben oder Löschen erneut senden. | Wiederholung für lesende Dateioperationen, keine automatische Wiederholung für Änderungen. Nach Fehlern wird die Verbindung verworfen. Bei unklarer Antwort den Istzustand neu lesen. |
| Hoch | Die bisherige Installer-Auswahl vergab Punkte. Bei fehlender Variante konnte ein fremdes Paket gewinnen. | Für HyperTool müssen Rolle und Tag exakt passen. Die WinUI-Apps prüfen GitHub-Downloadpfad und SHA-256 vor dem Start. Ohne passenden Digest entfällt die direkte Installation. Die Release-Seite bleibt verfügbar. |
| Hoch | Die Setups konnten gleichnamige Prozesse einschließlich Unterprozessen zwangsweise beenden. | Pauschale Prozessabbrüche entfernt. Die WinUI-Setups prüfen die vorhandenen Instanz-Mutexe. Vor dem Update die App über das Tray beenden. |
| Mittel | Beide USB-Relais warteten auf beide Kopierrichtungen. Eine offene Gegenrichtung konnte nach dem Trennen weiter warten. | `UsbStreamRelay` gibt der letzten Antwort bei regulärem Verbindungsende bis zu 350 ms. Bei Fehler bricht es die Gegenseite sofort ab. Das Zeitfenster braucht noch Messungen mit realen Geräten. |
| Mittel | Der Dateiclient startete Aufträge vor dem Eintrag in die Tabelle laufender Anfragen. Ein alter Abschluss konnte einen neueren Eintrag entfernen. | Gleichzeitige Metadaten-, Katalog- und Ping-Anfragen werden vor dem Start koordiniert. Einzelne Aufrufer können getrennt abbrechen. Änderungen verwerfen die laufenden Zuordnungen. |
| Mittel | Der Gast fragte nach jedem erfolgreichen Schreibblock erneut die Metadaten ab. | Er nutzt Größe und Zeitstempel der Schreibantwort. Damit entfällt genau eine zusätzliche Anfrage pro erfolgreichem Block. Eine Durchsatzsteigerung wurde nicht gemessen. |
| Mittel | Mehrere Listener lasen Nachrichten ohne Längenbegrenzung. | Der gepufferte Leser begrenzt eingehende Steuerzeilen auf 262.144 Zeichen und Dateizeilen auf 8.388.608 Zeichen. Base64-Schreibdaten werden auf die kodierte Länge eines 4-MiB-Blocks begrenzt. |
| Mittel | Direktes Überschreiben der Konfiguration und unnötiges Neuschreiben bei aktiver Hintergrundkommunikation. | Host und WinUI-Gast schreiben zuerst in dasselbe Verzeichnis und ersetzen danach die Zieldatei. Lesefehler werden von fehlerhaftem JSON getrennt. Das verhindert keine logischen Konflikte zwischen zwei gleichzeitigen Speichervorgängen. |
| Bedienung | Die Kacheln suchten pro VM erneut in der Liste und bauten auch unveränderte Inhalte auf. Breite Bedienleisten verdeckten Aktionen. | Linearer Abgleich in Listenreihenfolge und Aktualisierung geänderter Kacheln. Zeilenumbruch für VM-Aktionen und Gast-USB-Optionen. Gemeinsame Suche, kompakte Navigation, klarer Rollenhinweis, Hell/Dunkel und Rückfragen vor hartem Ausschalten und globalem Aufheben der USB-Freigaben. |

## Offene Punkte nach Priorität

1. **Berechtigungen vor Einsatz mit unterschiedlich vertrauenswürdigen VMs.** Die Datei- und Katalogdienste verwenden einen gemeinsamen Katalog. Eine VM-ID allein regelt keine Zugriffsrechte. Als nächsten Schritt pro VM-ID und Freigabe Lesen und Schreiben sowie zulässige USB-Geräte und Switches verwalten. Dieselbe Regel beim Auflisten und beim Zugriff durchsetzen. Bis dahin nur freigegebene Testdaten in einem vertrauenswürdigen VM-Verbund verwenden.
2. **Dateizugriffe unter Last.** Die Pfadprüfung und der anschließende Zugriff sind getrennt. Für Verzeichnisse, deren Inhalt lokal gleichzeitig geändert wird, eine Prüfung anhand geöffneter Handles vorsehen. Sehr große Verzeichnisse seitenweise übertragen. Zeitlimits und Obergrenzen für ruhende Clients und USB-Relais testen. Vor einem binären Protokoll zuerst messen.
3. **Zuverlässigkeit von Updates.** Der Hash stammt aus derselben Quelle wie das Paket. Für öffentliche Releases zusätzlich signierte Programme und Setups, Prüfung des erwarteten Herausgebers und einen getesteten Rückweg vorsehen. Die hier gebauten Installer sind nicht signiert. Ein Audit der Paketabhängigkeiten war nicht Teil des Offline-Builds.
4. **Struktur und Testbarkeit.** Im Ausgangsstand lagen 41.340 Zeilen in fünf Dateien. Zuerst USB-Verbindungszustände aus dem Gast und VM-Inventar aus dem Host extrahieren. Über Interfaces Uhr, PowerShell und Socket-Transport austauschbar machen. Keine Komplettumstellung vor den Regressionstests.
5. **Diagnose und Bedienung.** Beide Apps warten beim Sitzungsende bis zu 22 Sekunden. Abschaltzeiten getrennt nach Treiber, Dienst und Socket messen. Leere Fehlerbehandlungen aufräumen und wiederholte Meldungen begrenzen. Danach gemeinsame Zustandsbegriffe in Tray und Fenster, vollständige deutsche Beschriftungen, Tastaturbedienung und hohe DPI prüfen.
6. **Performance messen.** Jeweils drei Durchläufe mit 1, 10 und 50 VMs. Zeit bis zum ersten bedienbaren Fenster, Aktualisierungszeit, Prozessstarts und CPU im Leerlauf erfassen. Für Freigaben 1.000 kleine Dateien und eine große Datei mit Prüfsummenvergleich verwenden. Verbindungszähler und Wartezeiten aus `HyperVSocketConnectionMetrics` und `HyperVSocketClientConcurrencyGate` mitprotokollieren.

## Verifikation und Abnahme

**Lokal erledigt.** Release-Build der vier öffentlichen Projekte mit SDK 10.0.103, ohne Warnungen und Fehler. 65 bestandene Tests, davon 16 zusätzliche USB-Fälle in 3.0.1. Die Bilder stammen aus 3.0.0. Gerätedaten und Netzwerkadapter in den vier Bildern sind Beispiele. Für die Renderprüfung wurde die produktive Startlogik in einer temporären Kopie durch Testdaten ersetzt. Nach Umstellung des Testprogramms vom direkten Prozessabbruch auf das reguläre WinUI-Ende schlossen alle vier Durchläufe mit Code 0. Das war kein Test der produktiven Abschaltlogik. Die beiden x64-Installer wurden mit Inno Setup gebaut und die SHA-256-Werte geprüft.

**Ausstehende Praxistests.** Die Tests unten verwenden eine entbehrliche VM und einen separaten Testordner. Die V2-Konfigurationen von Host und Gast liegen normalerweise in `%LOCALAPPDATA%/HyperTool`. Vor dem Test sichern und den V2-Installer bereithalten.

| Test | Erwartetes Ergebnis |
|---|---|
| Neuinstallation und Update von 2.7.2, danach Rückkehr zu V2 mit gesicherter Konfiguration | Keine zweite Instanz, Einstellungen bleiben nachvollziehbar, Autostart zeigt auf das richtige Programm. |
| VM in Hauptfenster und Tray starten, Konsole, geordnetes Stoppen, hartes Ausschalten abbrechen | Bezeichnungen, VM-ID und Zustand stimmen in beiden Ansichten überein. Abbruch lässt die VM unverändert. |
| Prüfpunkt erstellen, wiederherstellen und löschen. Test-VM exportieren, importieren und klonen | Getrennte IDs, keine Änderung der Quelle beim Klonen, nachvollziehbare Transferberichte. |
| Zwei VMs mit gleichem Gastnamen, mehrere Adapter, erlaubten Switch wechseln | Nur der ausgewählte Adapter der anfragenden VM wechselt. Bei fehlender Socket-ID wird die Anfrage abgelehnt. |
| USB mit zwei Gästen, schnellem Umstecken, Auto-Connect, Dienstneustart und Herunterfahren | Kein doppeltes Anhängen, Besitzerwechsel korrekt, Gerät anschließend wieder verwendbar. Ergänzend [USB-Testplan](usb-refresh-manual-testplan.md). |
| WinFsp mit Lesezugriff und Schreibzugriff, Umbenennen, Verbindungsabbruch und Wiederanlauf | Unveränderte Dateiprüfsummen, keine doppelt angehängten Daten, Konflikte ohne Zielverlust. |
| Tray minimieren, ausblenden, wieder öffnen, Designwechsel, Suche mit ungespeicherten Einstellungen | Rückfragen und aktuelle Auswahl bleiben erhalten. Fokus, lange Namen, 125/150/200 % Skalierung und kleine Fenster prüfen. |
| Diagnose und Ressourcenüberwachung mehrerer Gäste bei Neustart des Hosts | Messwerte bleiben der richtigen VM zugeordnet, verschwundene Gäste werden als inaktiv angezeigt. |
| Testrelease mit gültigem bzw. fehlendem Paket, falscher Rolle und falschem Hash | Nur das passende unveränderte Paket startet. Ohne gültiges Paket bleibt die bisherige Installation nutzbar. |

Die x64-Pakete stehen im [GitHub-Release v3.0.1](https://github.com/kaktools/HyperTool/releases/tag/v3.0.1) bereit.
