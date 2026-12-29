# SIEMERT DataViewer

Windows-Anwendung zum Auslesen und Auswerten von Aufzeichnungen der SIEMERT-Datenlogger
(Baureihe SI-TL1): Luftdruck, Temperatur und Beschleunigung in drei Achsen, abgetastet mit 4 Hz.

> **Zweckbestimmung.** Das Programm dient der nachträglichen Auswertung für Ausbildung,
> Debriefing und Materialbeobachtung. Es ist kein Höhenmesser, kein Sicherungsgerät und nicht für
> Entscheidungen während des Sprungs bestimmt. Die Grenzen der Messung stehen in
> [`Dokumentation/Messgenauigkeit.txt`](Dokumentation/Messgenauigkeit.txt) und sind vor der
> Verwendung zu lesen.

---

## Aufbau

| Projekt | Zweck |
|---|---|
| `src/DataViewer.Core` | Fachkern: Geräteprotokoll, Höhenrechnung, Signalverarbeitung, Sprungerkennung, Dateiformat, serielle Anbindung. Ohne Oberflächenbezug und vollständig testbar. |
| `src/DataViewer.App` | WPF-Oberfläche (.NET 10), Diagramm über ScottPlot 5. |
| `tests/DataViewer.Core.Tests` | 36 Tests gegen aufgezeichnete Gerätedaten, dazu 7 Tests gegen echte Hardware. |
| `installer/` | Inno-Setup-Skript und Erzeugungsskript. |
| `Dokumentation/` | Bedienungsanleitung, Messgenauigkeit, Lizenzbedingungen, Fremdlizenzen. |
| `legacy/v1/` | Quellstand der Fassung 1, nicht mehr gepflegt. Siehe dortige README. |

Der Fachkern kennt die Oberfläche nicht. Dadurch lässt sich jede Rechnung — Höhenbezug,
Ableitung der Sinkrate, Sprungerkennung, Dekodierung — gegen bekannte Sollwerte prüfen, statt
sich auf Sichtprüfung im laufenden Programm zu verlassen.

## Voraussetzungen

**Zum Bauen:** .NET-SDK 10 und Visual Studio 2022+ oder das SDK allein. Für das Setup zusätzlich
[Inno Setup 6](https://jrsoftware.org/isinfo.php).

**Beim Kunden:** nichts. Die Anwendung wird eigenständig ausgeliefert und bringt die Laufzeit mit.
Die Installation kommt ohne Administratorrechte aus.

## Bauen

```powershell
dotnet build SiemertDataViewer.sln
dotnet test  SiemertDataViewer.sln --filter "Category!=Hardware"
```

Auslieferbares Setup einschließlich Tests, Veröffentlichung und Selbsttest:

```powershell
powershell -ExecutionPolicy Bypass -File installer\build.ps1
```

Das Skript bricht ab, wenn ein Test fehlschlägt. Ergebnis liegt in `installer_out/`.

## Tests gegen echte Hardware

Setzen einen angeschlossenen Logger voraus:

```powershell
dotnet test SiemertDataViewer.sln --filter "Category=Hardware"
```

Geprüft werden unter anderem: Erkennung über die USB-Kennung, Unversehrtheit einer laufenden
Übertragung während einer Gerätesuche, Abbrechbarkeit, und dass das Gerät mehr Daten sendet als
es ankündigt.

## Selbsttest

Wertet eine Rohdatei ohne Oberfläche aus — für den Kundendienst und als Bauprüfung:

```powershell
SiemertDataViewer.exe --selftest <Rohdatei> [Ziel.png]
```

Rückgabewert 0 bei Erfolg. Geprüft werden Dekodierung, Höhenrechnung, Sprungerkennung,
Zeichenpfad und der Dateipfad einschließlich Prüfsumme.

## Ablageorte beim Anwender

Alles im Benutzerprofil, nichts davon braucht erhöhte Rechte:

```
%LOCALAPPDATA%\SIEMERT\DataViewer\Rohdaten\      jeder Auslesevorgang, unverändert
%LOCALAPPDATA%\SIEMERT\DataViewer\Protokoll\     Tagesprotokolle, Aufbewahrung 60 Tage
%LOCALAPPDATA%\SIEMERT\DataViewer\einstellungen.json
```

Das Programm arbeitet vollständig örtlich und übermittelt keine Daten.

## Vor der Auslieferung zu erledigen

- [ ] **Code-Signing-Zertifikat beschaffen und einbinden.** Ohne Signatur zeigt Windows beim
      Setup „Unbekannter Herausgeber". In verwalteten Umgebungen wird die Installation dadurch
      unter Umständen ganz blockiert. In `installer/SiemertDataViewer.iss` ist die Zeile
      `SignTool=siemert` dafür vorbereitet.
- [ ] **Lizenzbedingungen anwaltlich prüfen lassen.**
      `Dokumentation/Lizenzbedingungen.txt` ist ein fachlich vorbereiteter Entwurf mit einem
      deutlich gekennzeichneten Hinweisblock, der vor der Auslieferung zu entfernen ist.
- [ ] **Gerätekennwerte ergänzen.** Genauigkeit, Drift und Temperaturgang des Drucksensors sowie
      die Ganggenauigkeit der Zeitbasis fehlen in `Dokumentation/Messgenauigkeit.txt` noch. Ohne
      diese Zahlen sind die absoluten Fehlergrenzen des Geräts nicht beziffert.
- [ ] **Signaturschlüssel aus dem Arbeitsverzeichnis entfernen.** Im Wurzelverzeichnis liegen
      mehrere `.pfx`-Dateien. Sie sind nicht in der Versionsverwaltung, gehören aber auf ein
      Token oder in einen geschützten Speicher, nicht neben den Quelltext.
- [ ] **Befehl zum Stellen der Loggeruhr nachreichen.** Die Funktion ist in der Oberfläche
      angelegt und meldet bis dahin ehrlich, dass sie noch nicht freigeschaltet ist.

## Fremdkomponenten

ScottPlot 5 und ScottPlot.WPF (MIT), .NET 10 (MIT). Vollständige Lizenztexte in
`Dokumentation/Fremdkomponenten_Lizenztexte.txt`.

## Experiment: plattformübergreifende Auswertung

Die Avalonia-Testoberfläche und die Kommandozeile verwenden denselben .NET-10-Kern
wie die Windows-Oberfläche. Die bestehende WPF-App und der Installer bleiben
Windows-spezifisch. Die Testoberfläche öffnet .lgd- und .sdvlog-Dateien, bietet
Aufnahmeauswahl, Kurvenansicht (Druck, Höhe, Temperatur, Beschleunigung) und CSV-Export.

```sh
dotnet run --project src/DataViewer.Desktop
```

Zum USB-Auslesen: **USB-Anschlüsse suchen**, den Anschluss des Loggers bewusst
wählen und **Logger auslesen**. Die Suche listet Anschlüsse, ohne Protokollbefehle
zu senden. Vollständige Antworten werden zuerst unter dem lokalen Anwendungsdatenordner
`SIEMERT/DataViewer/Rohdaten` gesichert und danach ausgewertet. Fehler oder ein Abbruch
lassen die bisherige Ansicht stehen. Bei einem Abbruch kann der Logger noch kurz
weitersenden; die Bedienung wartet auf das Ende des Restempfangs.

Die Testoberfläche ist noch kein vollständiger WPF-Ersatz; unter anderem fehlt
die Live-Anzeige.

```sh
dotnet run --project src/DataViewer.Cli -- inspect aufnahme.lgd
dotnet run --project src/DataViewer.Cli -- inspect aufnahme.sdvlog
dotnet run --project src/DataViewer.Cli -- export aufnahme.lgd 1 auswertung.csv
dotnet run --project src/DataViewer.Cli -- ports
dotnet run --project src/DataViewer.Cli -- read /dev/cu.SLAB_USBtoUART ausgelesen.lgd
```

Der letzte Befehl ist für einen tatsächlich angeschlossenen und bewusst ausgewählten Logger.
Den genauen Namen liefert `ports`; unter Windows ist er z. B. `COM5`. Der Befehl
`ports` öffnet keine Schnittstellen. CSV und Rohdaten werden nicht über eine
vorhandene Zieldatei geschrieben. Die WMI-Geräteerkennung bleibt auf Windows beschränkt;
auf macOS und Linux wird der Port manuell ausgewählt. USB an echter Hardware und
die native Oberfläche sind auf den Zielplattformen zu verifizieren.

Datei-Auswertung ohne Logger testen (Python 3 und .NET 10):
```sh
dotnet build src/DataViewer.Cli
python tools/check-portable-cli.py
```


USB-Fehlerpfade und Archivierung ohne Hardware prüfen:
```sh
dotnet run --project tests/DataViewer.PortableChecks
# Optional unter Linux/macOS: echte serielle Schnittstelle über ein Pseudoterminal simulieren
python tools/check-usb-emulator.py
```

### Zuständigkeiten im Code

- Der gemeinsame Kern kennt keine Fenster: `SerialLoggerTransport` spricht mit dem
  Anschluss, `LoggerConnection` koordiniert Gerätebefehle, `LoggerTransfer` verwaltet
  einen laufenden Empfang und dessen Abbruch, und `ReadoutEnvelope` trennt Gerätekopf
  und Adressen vom Messdatenstrom. Die Messdaten dekodiert anschließend `PayloadDecoder`.
- `UsbRecordingReader` archiviert eine vollständige Antwort, bevor sie ausgewertet
  wird. Tests können dieselbe Gerätesitzung mit einem Ersatz für den physischen
  Anschluss durchlaufen. Das ist noch keine Bluetooth-Implementierung.
- Das portable Fenster verbindet die Komponenten: `UsbReadPanel` für Gerätebedienung,
  `ViewerFiles` für Dialoge und Datei-I/O und `RecordingPlot` für Kurven.
  In der bestehenden WPF-App sind Dateidialoge und Datei-I/O in `WpfRecordingFiles`
  getrennt vom ViewModel. Die WPF-Live-Ansicht und ihre Steuerung bleiben vorerst bestehen.

### Nachträgliche Öffnungsanalyse (Experiment)

Die portable Oberfläche markiert die geschätzte Schirmfahrt im Diagramm, die CLI
gibt sie bei `inspect` ebenfalls aus. Die Schätzung stützt sich auf eine anhaltende
langsame Sinkphase nach der schnellen Sinkbewegung; ein kurzes Unterschreiten der
Schwelle oder das Ende der Datei allein genügt nicht. Bei einer fehlenden oder
unvollständigen Aufnahme und bei erkannten Integritätsfehlern wird keine
Öffnungszeit behauptet. Das gemessene Beschleunigungsmaximum im Zeitfenster wird
getrennt angezeigt.

Diese Daten belegen **nicht** das Betätigen des Auslösegriffs, das tatsächliche
Auslösen eines Sicherungsgeräts oder den exakten Öffnungszeitpunkt. Die Schätzung
ist mit echten, unabhängig annotierten Sprungaufzeichnungen noch zu validieren.
Sie ist kein Hilfsmittel für Entscheidungen vor oder während eines Sprungs.

### Automatisierte Builds

Der Experimentierbranch wird bei Pushes auf Windows, macOS und Linux gebaut.
Die Tests prüfen den gemeinsamen Kern, die CLI, Dateiimport und -export sowie
GPS-Import und Sprungauswertung ohne echte Hardware. Auf Unix wird zusätzlich
eine serielle Schnittstelle simuliert. Ein erfolgreicher Build ersetzt weder
den nativen Oberflächentest noch einen Test mit einem echten Logger.

### GPS-Spuren (Experiment)

Über **GPS-Track / 3D** lassen sich externe GPX-1.0/1.1-Aufzeichnungen öffnen.
Die lokale Draufsicht zeigt die Route, ein Koordinatengitter und einen Maßstab.
Mit vorhandenen GPS-Höhen ist auch eine interaktive 3D-Ansicht (Drehung, Neigung,
Zoom und Verschieben) möglich. Die Höhen beziehen sich auf den ersten vorhandenen
GPS-Höhenwert; fehlende Werte und Tracksegmente bleiben als Lücken erhalten.

Die Darstellung arbeitet offline und enthält noch keinen Straßenkartenhintergrund.
Der SI-TL1 enthält keine GPS-Koordinaten. GPX-Spuren werden unabhängig von den
Loggeraufnahmen angezeigt; es wird keine automatische zeitliche Zuordnung
behauptet. Ein konkretes GPS-fähiges Loggerprotokoll kann später über den getrennten
GPS-Datenkern angebunden werden.
