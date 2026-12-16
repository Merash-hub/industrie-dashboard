# Auftrag B: Leserechte erzwingen und Härtung nach externer Prüfung

Erstellt: 2026-12-16 (Claude Cloud mit Steven). Grundlage: Stand `67fb1aa` auf main.

**Regeln für diesen Auftrag**

- Nichts pushen, bis Steven "push" sagt.
- **Zuerst nur den Plan** in 5-10 Zeilen nennen, vor allem die Lösung für Schritt 1 (Audit-Log
  Lesen/Schreiben trennen) und für Schritt 2 (wie die Module ihre Berechtigung melden).
  Dann **warten, bis Steven "los" sagt**. Steven lässt den Plan von Claude Cloud prüfen.
- Mehrere kleine Commits sind ok. Berichte auf Deutsch, kurz und einfach.
- Diese Datei bleibt im Repo unter `docs/` (wie `auftrag-stufe1.md` und `auftrag-ci-readme.md`)
  und wird mit dem ersten Commit dieses Auftrags eingecheckt.

---

## Schritt 0 - Vorbereitung

- `git pull`. Arbeitsbaum muss sauber sein (bis auf diese Datei).
- Prüfen, dass `git config user.email` die noreply-Adresse ist.

## Hintergrund

Eine unabhängige Prüfung (zweites KI-System) und die Nachprüfung durch Claude Cloud haben gezeigt:
Die Leserechte `MaschinenAnsehen`, `AuswertungAnsehen`, `AuditLogLesen` und `SchichtplanAnsehen`
stehen in `RollenBerechtigungen` und in Tests, werden aber nirgends erzwungen. Jeder, auch ohne Rolle,
sieht Maschinen, alle Kontrolleingriff-Anforderungen und das komplette Audit-Log. Erzwungen sind
bisher nur die schreibenden Aktionen im `KontrolleingriffService`.

Vorher lesen: `CLAUDE.md`, `docs/spec-identitaet-rollen.md` (A4 Matrix, fail closed),
`RollenBerechtigungen.cs`, `KontrolleingriffService.cs`, `AuditLogService.cs`, `IAppModule.cs`,
`MainWindowViewModel.cs`, `KontrolleingriffeViewModel.cs`, `DashboardViewModel.cs`.

## Schritt 1 - Leserechte im Dienst erzwingen (fail closed, Verweigerung ins Audit)

- Audit-Log lesen nur mit `AuditLogLesen`. Achtung Abhängigkeitskreis: `WindowsBenutzerKontext` und
  `PrototypBenutzerKontext` brauchen `IAuditLogService` zum Schreiben. Deshalb nicht einfach
  `IBenutzerKontext` in `AuditLogService` injizieren. Vorschlag: Lesen und Schreiben trennen
  (z. B. `IAuditLogSchreiber` ohne Rechteprüfung, `IAuditLogLeser` mit Prüfung). Bessere Lösung ist
  ok, im Bericht begründen.
- `KontrolleingriffService.GetOffeneAnforderungenAsync` / `GetAlleAnforderungenAsync`: nur, wenn der
  Benutzer mindestens eines der Kontrolleingriff-Rechte hat (Anfordern, Freigeben, Ablehnen,
  AlsZeugeBestaetigen). Sonst Verweigerung mit Audit-Eintrag `ZugriffVerweigert`.
- Maschinendaten/Verlauf/Auswertung: Die Überwachung läuft anwendungsweit weiter; geprüft wird beim
  Lesen für die Anzeige. Dashboard und Maschinenüberwachung nur mit `MaschinenAnsehen`. Anzeigen, die
  Auswertungen zeigen (Verlauf, Mittelwerte), nur mit `AuswertungAnsehen`, falls es so eine Anzeige
  schon gibt; sonst die Prüfung an der Schnittstelle vorbereiten und testen.
- Schichtplanung (noch Platzhalter): nur mit `SchichtplanAnsehen`.
- Verweigerungen beim Lesen protokollieren, aber ohne das Audit-Log zu fluten (z. B. einmal pro
  Öffnen eines Moduls, nicht pro Aktualisierungs-Takt).

## Schritt 2 - Navigation und Oberfläche

- Jedes Modul nennt die Berechtigung, die es zum Anzeigen braucht. Die Navigation zeigt nur erlaubte
  Module. Abhängigkeitsrichtung nicht umdrehen (Shared darf nur dann Core kennen, wenn das schon so
  ist; sonst passende Lösung wählen und begründen).
- Benutzer ohne Rolle: nur eine Hinweisseite ("Keine Rolle zugewiesen. Bitte an die IT wenden."),
  keine Fachdaten.
- Prototyp-Modus: Beim Benutzerwechsel Navigation und aktuelle Ansicht neu bewerten. Ist das aktuelle
  Modul für den neuen Benutzer nicht erlaubt, wegnavigieren.
- Im Modul Kontrolleingriffe den Audit-Bereich nur mit `AuditLogLesen` laden und anzeigen.
- Kopfzeile: Konnten Rollen wegen eines Fehlers nicht ermittelt werden, deutlich anzeigen
  ("Rollen konnten nicht ermittelt werden, bitte IT verständigen"), getrennt vom Fall "keine Rolle".

## Schritt 3 - Kleinere Härtungen

- `AnfordernAsync`: zuerst Berechtigung prüfen, dann Textlänge (gilt sinngemäß für alle Methoden).
- Statusübergänge als Positivliste je Aktion statt `IstAbgeschlossen`: Freigeben nur aus
  `Angefordert` (Fremdfreigabe) bzw. `ZeugeBestaetigt` (Selbstfreigabe); Ablehnen nur aus
  `Angefordert`, `ZeugeAngefragt`, `ZeugeBestaetigt`; Zurückziehen wie bisher; Zeugenpfad wie bisher.
  `Ausgefuehrt` ist immer Endzustand. Vorher prüfen, ob diese Liste zum bisherigen Verhalten passt;
  Abweichungen im Bericht nennen.
- Scheitert das Schreiben des Verweigerungs-Eintrags, bleibt die Aktion verweigert (so lassen), aber
  den Fehler mit Serilog als Error protokollieren und eine verständliche Ausnahme werfen.
- `GetEintraegeAsync` / `GetAlleAnforderungenAsync`: `maxAnzahl` auf 1..500 begrenzen, ungültige
  Werte mit `ArgumentOutOfRangeException` ablehnen.
- Gruppen eindeutig: In `appsettings.json` qualifizierte Namen (`DOMÄNE\Gruppe` bzw.
  `RECHNER\Gruppe`) unterstützen und in der Doku empfehlen; bei unqualifiziertem Namen Warnung ins
  Log. Im Anmelde-Audit je Rolle die aufgelöste Gruppen-SID mitschreiben (macht umgeleitete
  Konfiguration nachvollziehbar). Fail closed bei Auflösungsfehlern ist bereits umgesetzt
  (`WindowsGruppenPruefer`), nicht ändern.

## Schritt 4 - Tests (wichtigster Teil)

- Rechte-Testmatrix: Für JEDE öffentliche Methode der Dienste und JEDE Rolle (plus "keine Rolle") ein
  datengetriebener Test: erlaubt oder verweigert genau laut `RollenBerechtigungen`, bei Verweigerung
  Audit-Eintrag vorhanden. Ein Test, der fehlschlägt, wenn eine neue öffentliche Dienstmethode ohne
  Eintrag in dieser Matrix dazukommt, wäre ideal.
- Statusübergänge: datengetrieben jeder Status x jede Aktion → erlaubt/verweigert.
- Ausdrücklich je ein Test für: Zurückziehen und danach Freigabeversuch; Zeugenbestätigung;
  abgelaufene Zeugenbestätigung (Uhr im Test steuerbar machen, z. B. `TimeProvider`); zwei
  gleichzeitige Aktionen auf dieselbe Anforderung (Concurrency Token greift, genau eine gewinnt).
- Navigation: je Rolle die sichtbaren Module.
- Tests in Debug und Release ausführen. Keine festen Wartezeiten in Tests (siehe Reparatur 0de6a95).

## Schritt 5 - Doku und Abgrenzung

- `README.md`: Abschnitt "Abgrenzung": Das Programm ist keine Sicherheitsfunktion im Sinne der
  Maschinensicherheit und ersetzt keine Not-Halt-, Schutz- oder Verriegelungseinrichtungen.
  Kontrolleingriffe sind ein organisatorischer Freigabeprozess.
- **Neu (Fund aus Stevens Praxistest):** Der Knopf im Dashboard heißt "Not-Stopp". Das ist fachlich
  falsch, ein Not-Halt wartet nie auf eine Freigabe. Umbenennen in "Stopp anfordern" (Texte,
  Statusmeldung, Beschreibung der Anforderung, Tooltip) und kurz als Hinweis zeigen: "Kein Not-Halt.
  Not-Halt nur an der Maschine." Verhalten sonst nicht ändern. Dass der Stopp nach der Freigabe
  noch nicht ausgeführt wird, ist bekannt und kommt in einem eigenen Auftrag, hier NICHT umsetzen.
- `README.md` und `SECURITY.md`: Bekannte Grenze des Prototyps: Die Datenbank liegt pro
  Windows-Benutzer unter `%LOCALAPPDATA%`. Mit dem Windows-Anbieter sieht deshalb jeder Benutzer nur
  seine eigenen Daten; Vier-Augen über mehrere Windows-Konten funktioniert erst mit dem geplanten
  gemeinsamen Server. Wer die Datei schreiben kann, kann den Audit-Schutz umgehen.
- `SECURITY.md` genauer machen: (a) Abschnitt "Ablauf einer Meldung": bearbeitet vom
  Projektbetreuer, Eingangsbestätigung innerhalb von 7 Tagen, Privatprojekt ohne feste
  Behebungsfrist, Veröffentlichung über GitHub Security Advisory nach der Behebung. (b) Aussagen an
  den echten Stand anpassen: "Keine Rolle bedeutet keine Berechtigung" erst nach Schritt 1 wahr;
  "die Konfiguration kann keine Rechte verleihen" ist zu stark: Die Konfiguration legt fest, WELCHE
  Windows-Gruppe welche Rolle gibt, wer `appsettings.json` im Programmordner ändern darf, kann also
  Rollen umleiten (breite Gruppen sind gesperrt). Ehrlich formulieren und auf Schreibschutz des
  Programmordners hinweisen.
- Begriff Zeugenpfad korrigieren (Spezifikation A6, Code-Kommentare, Fehlermeldungen, README):
  Beteiligt sind ZWEI Personen (Instandhaltung = Anfordernde und Freigebende, Schichtleitung =
  Zeuge), nicht drei. Formulierung z. B. "Der Zeuge muss eine andere Person als die
  anfordernde/freigebende sein". Verhalten nicht ändern.
- `CHANGELOG.md` und `CLAUDE.md` ergänzen (Regel: jede neue Dienstmethode braucht Rechteprüfung und
  einen Eintrag in der Rechte-Testmatrix).

## Schritt 6 - Prüfen und Commit

- Build Debug und Release, Tests Debug und Release, Schwachstellen-Check, App im Debug starten: je
  Testbenutzer im Prototyp prüfen, welche Module sichtbar sind und ob das Audit-Log nur für
  Schichtleitung/Administration erscheint. Log auf Fehler prüfen.
- Commits nicht pushen. `git status` und `git log --oneline -8` zeigen.

## Abschlussbericht (kurz, einfaches Deutsch, für einen Nicht-Entwickler)

1. Was wurde gemacht, je Schritt
2. Zahlen: Tests Debug/Release, Warnungen, Schwachstellen
3. Welche Module sieht welcher Testbenutzer (kleine Tabelle)
4. Abweichungen vom Auftrag, Annahmen, offene Punkte
5. Fehlende Werkzeuge
