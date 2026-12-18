# USB beim Beenden von HyperTool 3.0.4

| Ereignis | Gast | Host |
|---|---|---|
| Ins Tray minimieren | Verbindungen bleiben aktiv | Freigaben bleiben aktiv |
| App normal beenden | Mit „Beim Beenden der App trennen“ prüft HyperTool die Portliste und trennt eigene Geräte über den Client. Der lokale Proxy endet beim Schließen der App. | „Beim Beenden Share aufheben“ entfernt dauerhafte Freigaben mit bereits vorhandenen Administratorrechten. |
| Windows herunterfahren, neu starten oder abmelden | HyperTool schließt unabhängig von der App-Option die eigenen USB-Verbindungen. | HyperTool stoppt Hintergrundaufgaben, schließt den USB-Tunnel und behält dauerhafte Freigaben bei. |
| Windows bricht das Sitzungsende ab | Keine automatische Trennung durch den Shutdown-Hook | Keine Bereinigung durch den Shutdown-Hook |

## Reihenfolge

HyperTool bestätigt die Anfrage von Windows sofort. Die Bereinigung beginnt erst, wenn Windows das Sitzungsende bestätigt. Währenddessen startet HyperTool keine neuen USB/IP-Befehle.

Im Gast stoppt HyperTool Auto-Connect und schließt die lokalen TCP-Verbindungen zum USB/IP-Client sowie die zugehörigen Hyper-V-Sockets. Der [USB/IP-Treiber](https://github.com/vadimgrn/usbip-win2/blob/master/drivers/ude/wsk_receive_events.cpp) kann auf den Verbindungsabbruch reagieren. Eine Bestätigung für einzelne Geräte liegt beim Shutdown nicht vor.

Der Host schließt die eigenen Verbindungen zum usbipd-Dienst und wartet bis zu drei Sekunden auf die lokale Bereinigung. Ein erzwungenes Ausschalten der VM, Stromausfall oder ein blockierter Treiber kann eine vollständige Trennung verhindern. Ein Shutdown des Hosts allein garantiert keine geordnete Abmeldung im Gast. Dafür muss Hyper-V das Gastbetriebssystem regulär herunterfahren.

## Funktionstest mit einer Test-VM

1. Zwei USB-Geräte über HyperTool verbinden. Bei Datenträgern alle Schreibvorgänge abschließen und Datenträger sicher auswerfen.
2. Im Gast mit `usbip port` und auf dem Host mit `usbipd list` den Zustand prüfen. Die Trennoption im Gast ausschalten und HyperTool ins Tray minimieren.
3. Das Gastbetriebssystem regulär herunterfahren. Die beiden Geräte sollten auf dem Host wieder verfügbar sein. Eine andere laufende VM sollte ihre Geräte behalten.
4. Nach dem Neustart im Guest-Log nach `usb.shutdown.transport_closed` suchen. Dieser Eintrag bestätigt das Schließen des lokalen Transports. Die Freigabe der Geräte separat auf dem Host prüfen. Auto-Connect kann Geräte beim nächsten Start wieder verbinden.
5. In einem getrennten Test Windows auf dem Host regulär herunterfahren. Auf PowerShell-, usbipd- und UAC-Dialoge achten. Nach dem Neustart die beabsichtigten dauerhaften Freigaben prüfen.
