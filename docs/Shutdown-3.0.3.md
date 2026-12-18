# USB beim Beenden von HyperTool 3.0.3

| Ereignis | Guest | Host |
|---|---|---|
| Fenster ins Tray minimieren | Verbindungen bleiben aktiv | Freigaben bleiben aktiv |
| App normal beenden | Die Option „Beim Beenden der App trennen“ steuert die aktive Trennung. Beim Schließen der App endet der lokale Socket-Proxy. | „Beim Beenden Share aufheben“ entfernt dauerhafte Freigaben nur mit bereits vorhandenen Administratorrechten. |
| Windows herunterfahren, neu starten oder abmelden | HyperTool versucht unabhängig von der App-Option, die eigenen importierten Geräte zu trennen. | HyperTool stoppt Hintergrundaufgaben, schließt den USB-Tunnel und behält dauerhafte Freigaben bei. |
| Windows bricht das Sitzungsende ab | Keine automatische Trennung durch den Shutdown-Hook | Keine Bereinigung durch den Shutdown-Hook |

## Reihenfolge

Windows sendet zunächst [WM_QUERYENDSESSION](https://learn.microsoft.com/windows/win32/shutdown/wm-queryendsession). HyperTool bestätigt die Anfrage sofort. Die Bereinigung beginnt, sobald Windows das Sitzungsende mit [WM_ENDSESSION](https://learn.microsoft.com/windows/win32/shutdown/wm-endsession) bestätigt.

Im Gast stoppt HyperTool neue Verbindungen und liest über [usbip port](https://github.com/vadimgrn/usbip-win2/blob/master/userspace/usbip/port.cpp) die aktuell importierten Geräte. Der USB/IP-Client trennt anhand der lokalen Portnummer. Bei Wiederholungen wird die Zuordnung neu gelesen. Verbindungen zu anderen USB/IP-Servern werden ausgelassen. Erst nach der lokalen Prüfung meldet der Gast die bestätigten Trennungen an den Host und schließt seinen eigenen Transport.

Die USB-Bereinigung im Gast hat beim Windows-Sitzungsende ein Zeitbudget von vier Sekunden. Die Benachrichtigung des Hosts nutzt davon höchstens 650 ms. Der Host wartet bis zu drei Sekunden auf die Bereinigung seiner lokalen Dienste. Ein erzwungenes Ausschalten der VM, Stromausfall oder ein blockierter Treiber kann eine vollständige Trennung verhindern. Ein Shutdown des Hosts allein garantiert keine geordnete Abmeldung im Gast. Dafür muss Hyper-V das Gastbetriebssystem regulär herunterfahren.

## Funktionstest mit einer Test-VM

1. Zwei USB-Geräte über HyperTool verbinden. Bei Datenträgern alle Schreibvorgänge abschließen und Datenträger sicher auswerfen. USB/IP-Trennung ersetzt kein sicheres Auswerfen.
2. Im Gast mit `usbip port` und auf dem Host mit `usbipd list` den Zustand prüfen. Die Option „Beim Beenden der App trennen“ im Gast ausschalten und HyperTool ins Tray minimieren.
3. Das Gastbetriebssystem regulär herunterfahren. Die beiden Geräte sollten auf dem Host wieder verfügbar sein. Eine andere laufende VM sollte ihre Geräte behalten.
4. Nach dem Neustart das Guest-Log prüfen. `usb.shutdown.verified` zeigt den bestätigten Zustand. Bei `usb.shutdown.incomplete`, `usb.shutdown.command` oder `usb.shutdown.timeout` die Portliste und den USB/IP-Treiber prüfen. Auto-Connect kann Geräte beim nächsten Start wieder verbinden.
5. In einem getrennten Test Windows auf dem Host regulär herunterfahren. Auf PowerShell-, usbipd- und UAC-Dialoge achten. Nach dem Neustart prüfen, ob die beabsichtigten dauerhaften Freigaben erhalten sind.
