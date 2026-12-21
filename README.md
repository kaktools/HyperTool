# HyperTool für Hyper-V

Mit HyperTool verwaltest du virtuelle Maschinen auf dem Windows-Host und nutzt USB-Geräte und freigegebene Ordner im Gast. Host und WinUI-Gast tauschen Status und Steuerbefehle über Hyper-V-Sockets aus. Häufige Aktionen erreichst du direkt über das Tray.

**[HyperTool 3.0.5 herunterladen](https://github.com/kaktools/HyperTool/releases/tag/v3.0.5)** · [Änderungen](RELEASE_NOTES.md) · [Architektur und Tests](docs/V3-Analyse.md)

| Installation | Download für Windows |
|---|---|
| Auf dem Hyper-V-Host | [HyperTool Host · x64](https://github.com/kaktools/HyperTool/releases/download/v3.0.5/HyperTool-Setup-3.0.5.exe) |
| In einer 64-Bit-VM | [HyperTool Guest · x64](https://github.com/kaktools/HyperTool/releases/download/v3.0.5/HyperTool-Guest-Setup-3.0.5.exe) |

Die Installer sind unsigniert. Mit `Get-FileHash -Algorithm SHA256 <Dateipfad>` kannst du den Download mit den [SHA-256-Prüfsummen](https://github.com/kaktools/HyperTool/releases/download/v3.0.5/SHA256SUMS.txt) vergleichen.

## Neu in 3.0.5

- **Netzwerk und Switches** · Der Host lädt VMs und Switches parallel. Die Netzwerkübersicht im Gast verwendet eine eigene Hyper-V-Socket-Verbindung, damit der USB-Autoconnect sie nicht blockiert.
- **USB im Gast** · „Automatisch verbinden“ und „Beim Beenden trennen“ stehen bei ausreichender Fensterbreite neben den Schaltflächen.
- **Start und Beenden** · Während der Startanzeige lädt HyperTool bereits Daten. Die Anzeige wartet höchstens 4,2 Sekunden auf die erste Aktualisierung. Suchfeld und Titelleiste bleiben währenddessen ausgeblendet.
- **Weihnachtsdesign** · Vom **1. Dezember bis einschließlich 13. Januar** erscheinen Lichterketten und Winterlandschaften in Host und Gast. Das Design folgt deiner Wahl zwischen Hell und Dunkel und wechselt ab dem 14. Januar automatisch zurück.

| Host · VM-Verwaltung | Gast · USB-Geräte |
|---|---|
| [![HyperTool Host in dunkler Darstellung](docs/V3-WinUI-dark.png)](docs/V3-WinUI-dark.png) | [![HyperTool Guest in heller Darstellung](docs/V3-Guest-light.png)](docs/V3-Guest-light.png) |

Beispieldaten aus V3. Weitere Ansichten zeigen den [Host im hellen Design](docs/V3-WinUI-light.png) und den [Gast im dunklen Design](docs/V3-Guest-dark.png).

## Installation und Update

1. **Einstellungen sichern.** V2 und V3 verwenden dieselben Installationskennungen und Konfigurationspfade. Beende beide Anwendungen über das Tray. V3 ersetzt die jeweilige V2-Installation.
2. **Host zuerst installieren.** Verwende Windows 10 oder 11 x64 mit aktiviertem Hyper-V. Für USB-Freigaben benötigt der Host [usbipd-win](https://github.com/dorssel/usbipd-win).
3. **Gast aktualisieren.** Installiere in jeder 64-Bit-VM den WinUI-Gast. Für USB brauchst du [usbip-win2](https://github.com/vadimgrn/usbip-win2). Für gemeinsame Ordner im WinUI-Gast brauchst du [WinFsp](https://github.com/winfsp/winfsp). Die WinUI-Installer bieten die zugehörigen Komponenten als optionale Downloads an.
4. **Verbindung prüfen.** Drücke im Gast **Strg+K**, gib **Socket** ein und wähle **Hyper-V Socket testen**. Prüfe danach USB und Ordner mit einem Testgerät und einem Testordner.

> **Einsatzbereich**
> Verwende die Freigaben nur mit vertrauenswürdigen VMs. Der Ordnerkatalog ist gemeinsam, eine individuelle Zugriffsliste pro VM fehlt. Die Tests verwenden lokale TCP-Verbindungen und ein isoliertes Testfenster. Der Praxistest mit physischen USB-Geräten in einer Hyper-V-VM steht noch aus.

## Die wichtigsten Abläufe

- **Virtuelle Maschinen** lassen sich starten, anhalten, neu starten, klonen, importieren und exportieren. Im Host findest du Konsole, Prüfpunkte, Netzwerkadapter und virtuelle Switches. Vor dem harten Ausschalten fragt HyperTool nach.
- **USB-Geräte** gibst du am Host frei. Im Gast wählst du das Gerät und klickst auf **Verbinden**. Für eine dauerhafte Zuordnung aktivierst du **Automatisch verbinden**. Hauptfenster und Tray verwenden dieselben Profile.
- **Gemeinsame Ordner** legst du am Host an. Beginne mit Lesezugriff. Lade im WinUI-Gast den Katalog und wähle den Laufwerksbuchstaben. WinFsp stellt die Ordner im Explorer bereit.
- **Tray und Schnellsuche** bieten Zugriff auf häufige Aufgaben. Mit **Strg+K** suchst du in den WinUI-Apps nach Geräten, Maschinen und Funktionen. Beide Apps unterstützen helle und dunkle Darstellung.
- **Netzwerk und Ressourcen** zeigen den Zustand der VM. Der Gast kann über den Host einen virtuellen Switch wechseln, sofern die Funktion aktiviert ist.

### Auto-Connect nach einem Portwechsel

Der Gast erkennt bereits freigegebene Geräte und ordnet Hardwareprofile auch nach dem Umstecken zu. Besteht ein altes Profil ausschließlich aus einer Bus-ID, aktiviere Auto-Connect einmal neu am gewünschten Gerät. Mehrdeutige Zuordnungen erfordern eine manuelle Auswahl. Bei baugleichen Geräten kann die Modellkennung allein die einzelnen Exemplare nicht unterscheiden.

[USB-Diagnose und Testabläufe](docs/USB-3.0.1.md) · [VMConnect und Sitzungsmodus](docs/Netzwerk-3.0.2.md) · [USB beim Herunterfahren](docs/Shutdown-3.0.4.md)

## Entwicklung

Für den Build brauchst du Windows und ein .NET-SDK mit Windows-Desktop-Unterstützung für .NET 8.

```powershell
dotnet build HyperTool.sln -c Release -m:1
dotnet test src/HyperTool.Guest.Tests -c Release --no-build
```

`HyperTool.Core` enthält die gemeinsamen Dienste. `HyperTool.WinUI` und `HyperTool.Guest` sind die x64-Anwendungen. Die Tests liegen in `HyperTool.Guest.Tests`. Die öffentliche Solution enthält diese vier Projekte.

## Konfiguration

| Anwendung | Konfigurationsdatei |
|---|---|
| Host | `%LOCALAPPDATA%\HyperTool\HyperTool.config.json`, optional über `HYPERTOOL_CONFIG_PATH` |
| WinUI-Gast | `%LOCALAPPDATA%\HyperTool\HyperTool.Guest.json` |

Im WinUI-Gast schalten `usb.enabled`, `sharedFolders.enabled`, `monitoring.enabled` und `network.enabled` die jeweiligen Funktionen ein oder aus. Bei `usb.backgroundCommunicationEnabled = false` bleiben die ereignisgesteuerte Synchronisierung und die gezielten Nachprüfungen für Auto-Connect aktiv.

<details>
<summary>Erweiterte Einstellungen am Host</summary>

| Option | Wertebereich |
|---|---|
| `ui.numLockWatcherIntervalSeconds` | 5 bis 600 Sekunden |
| `usb.autoDetachOnClientDisconnect` | `true` oder `false` |
| `usb.autoDetachRetryAttempts` | 1 bis 10 |
| `usb.autoDetachGracePeriodSeconds` | 5 bis 300 Sekunden |
| `usb.autoDetachRetryDelayMs` | 100 bis 5000 Millisekunden |

</details>

### Shared-Folder Transport (WinUI-Gast)

Der WinUI-Gast nutzt ausschließlich den Transport `hypertool-file` (Hyper-V Socket File Service).

Für `hypertool-file` wird zusätzlich eine installierte WinFsp Runtime im Guest benötigt.

Konfigurationsblock in `%LOCALAPPDATA%/HyperTool/HyperTool.Guest.json`:

```json
{
  "fileService": {
    "enabled": true,
    "mappingMode": "hypertool-file",
    "preferHyperVSocket": true
  }
}
```

Optionale Isolations-Konfiguration (Troubleshooting), um Hintergrundkommunikation gezielt abzuschalten:

```json
{
  "usb": {
    "enabled": true,
    "backgroundCommunicationEnabled": false
  },
  "sharedFolders": {
    "enabled": false
  },
  "monitoring": {
    "enabled": false
  },
  "network": {
    "enabled": false
  }
}
```

Hinweis zur Zuständigkeit:

- Host-seitige Freigaben/Optionen werden weiterhin über HyperTool Host verwaltet.
- Guest-seitiges Mapping/Transport wird über HyperTool Guest gesteuert.
- HyperTool.Guest mountet die Laufwerksbuchstaben direkt per WinFsp (Explorer sichtbar, ohne klassische SMB-Logon-Abhängigkeit).

## Update-Flow

- Updates basieren auf GitHub Releases (`KaKTools/HyperTool`).
- Asset-Auswahl für Host/Guest ist auf gemeinsame Releases abgestimmt.
- Für die automatische Installation müssen Rolle, Dateiname und Release-Version zusammenpassen. Die App prüft den Download in einem eigenen temporären Verzeichnis gegen den SHA-256-Wert des Release-Assets. Ohne gültigen Wert bleibt die Release-Seite verfügbar.

## Logging

- Host: %LOCALAPPDATA%/HyperTool/logs (Fallback je nach Startkontext)
- Guest: %LOCALAPPDATA%/HyperTool/logs
- Transfer-Reports (Host): %LOCALAPPDATA%/HyperTool/transfer-reports (JSON-Audit für Export/Import/Clone)
- Guest: Erfolgreicher Transporttest erzeugt `usb.transport.hyperv.test.stable` und nach erfolgreichem Ack `usb.transport.hyperv.test.stable.host_ack`.
- Host: Erfolgreiche Guest-Diagnose mit Socket+Registry `OK` wird als `Hyper-V socket stability confirmed by guest diagnostics` protokolliert.

## Rechtehinweis

- Nicht alle Funktionen benötigen Adminrechte.
- Hyper-V-Operationen können erhöhte Rechte/UAC erfordern.
- USB-Detach (manuell und Auto-Detach) funktioniert ohne zusätzliche UAC-Elevation durch HyperTool.

## Lizenz und Support

HyperTool steht unter der [MIT-Lizenz](LICENSE). Für usbipd-win, usbip-win2 und WinFsp gelten die jeweiligen Lizenzen der oben verlinkten Projekte.

[Fehler melden](https://github.com/kaktools/HyperTool/issues) · [Projekt unterstützen](https://buymeacoffee.com/kaktools)
