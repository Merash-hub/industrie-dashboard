# Sicherheitsrichtlinie

## Eine Sicherheitslücke melden

Bitte melde Sicherheitslücken **privat über GitHub**: im Repository auf den Reiter
**„Security"** gehen und dort **„Report a vulnerability"** wählen. So sieht nur der
Betreuer des Projekts die Meldung, bis eine Lösung vorliegt.

Bitte **keine** öffentlichen Issues, Pull Requests oder Diskussionen für Sicherheitslücken
anlegen. Eine E-Mail-Adresse für Meldungen gibt es bewusst nicht.

Hilfreich in einer Meldung:

- betroffene Stelle (Datei, Klasse, Konfiguration) und Commit-Kürzel
- Schritte zum Nachvollziehen
- was dadurch möglich wird (z. B. Aktion ohne Berechtigung, Umgehen des Vier-Augen-Prinzips,
  Ändern des Audit-Logs)

## Ablauf einer Meldung

1. **Bearbeitung:** Meldungen bearbeitet der Projektbetreuer persönlich.
2. **Eingangsbestätigung:** innerhalb von **7 Tagen**.
3. **Behebung:** Dies ist ein Privatprojekt ohne feste Behebungsfrist. Die Meldung wird nach
   Schwere eingeordnet; über den Stand informiert der Betreuer in der privaten Meldung.
4. **Veröffentlichung:** erst **nach** der Behebung, über ein GitHub Security Advisory in diesem
   Repository. Wer gemeldet hat, wird auf Wunsch genannt.

## Unterstützter Stand

| Stand | Unterstützt |
|---|---|
| `main` (neuester Commit) | ✅ |
| ältere Commits, Meilensteine | ❌ |

**Wichtiger Hinweis:** Dies ist ein Prototyp. Er ist **nicht** für sicherheitsgerichtete
Steuerungsfunktionen an echten Anlagen zugelassen oder geprüft (zum Beispiel Not-Halt im Sinne
der Maschinensicherheit). Das Programm ersetzt **keine** Not-Halt-, Schutz- oder
Verriegelungseinrichtungen. „Stopp anfordern" in der Anwendung ist eine protokollierte Anforderung
in einem organisatorischen Freigabeprozess, keine Sicherheitsfunktion und kein Not-Halt.

## Umfang

**Im Umfang:**

- Quellcode in `src/` und `tests/`
- Konfiguration (`appsettings.json`, `appsettings.Development.json`, Projektdateien,
  `.github/`)

**Nicht im Umfang:**

- Test- und Simulationsdaten (z. B. die simulierten Maschinenwerte und die festen
  Prototyp-Testbenutzer)
- Schwachstellen in Fremdpaketen selbst; diese bitte beim jeweiligen Projekt melden. Dass
  dieses Projekt eine verwundbare Version einsetzt, ist dagegen im Umfang.

## Bestehende Schutzmaßnahmen

- **Rollen:** Fünf Rollen mit einer zentralen Berechtigungsmatrix. Im Betrieb kommen die Rollen
  aus echter Windows-Gruppenmitgliedschaft. Die Konfiguration (`appsettings.json` im
  Programmordner) legt aber fest, **welche** Windows-Gruppe welche Rolle gibt. Wer diese Datei
  ändern darf, kann Rollen also auf eine andere Gruppe umleiten. Gesperrt sind nur zu breite
  Sammelgruppen (Jeder, Authentifizierte Benutzer, Benutzer, Gäste, Domänen-Benutzer/-Gäste).
  Deshalb muss der Programmordner **schreibgeschützt** sein (nur Administratoren dürfen schreiben).
  Empfohlen sind qualifizierte Gruppennamen (`DOMÄNE\Gruppe` bzw. `RECHNER\Gruppe`); bei
  unqualifizierten Namen schreibt die Anwendung eine Warnung ins Log. Die aufgelöste Gruppen-SID
  steht je Rolle im Anmelde-Audit, so ist eine umgeleitete Konfiguration nachvollziehbar.
- **Leserechte:** Auch das Lesen prüft jeder Dienst selbst: Audit-Log nur mit `AuditLogLesen`
  (Schichtleitung, Administration), Kontrolleingriff-Anforderungen nur mit einem
  Kontrolleingriff-Recht, Maschinendaten und Live-Kurve nur mit `MaschinenAnsehen`.
  `AuswertungAnsehen` ist für spätere echte Auswertungen (Schichtberichte, Mittelwerte, Export)
  reserviert. Die Navigation zeigt nur erlaubte Module.
- **Vier-Augen-Prinzip:** Kontrolleingriffe müssen von einer anderen Person freigegeben werden.
  Verglichen wird die stabile Benutzerkennung (Windows: SID), nie der Anzeigename. Bei
  Alleinbesetzung der Instandhaltung gibt es einen Zeugenpfad mit Pflichtgrund.
- **Audit-Schutz:** Das Audit-Log ist nur erweiterbar. Ändern und Löschen werden im Code und
  zusätzlich in der Datenbank (Trigger) abgelehnt. Jede Verweigerung wird protokolliert.
- **Fail closed:** Im Zweifel wird verweigert. Keine Rolle bedeutet keine Berechtigung, auch nicht
  Lesen (seit Auftrag B im Dienst erzwungen; ohne Rolle zeigt die Anwendung nur einen Hinweis);
  eine nicht auflösbare oder zu breite Windows-Gruppe vergibt keine Rolle; erlaubte
  Statusübergänge stehen als Positivliste fest; der Prototyp-Anbieter startet in Release-Builds
  nicht.
- **Lieferkette:** Build, Tests und eine Prüfung auf bekannte Schwachstellen in Paketen laufen bei
  jedem Push automatisch (`.github/workflows/ci.yml`); Dependabot schlägt Aktualisierungen vor.

Details: [`docs/spec-identitaet-rollen.md`](docs/spec-identitaet-rollen.md).

## Bekannte Grenzen des Prototyps

- Die Datenbank liegt **pro Windows-Benutzer** unter `%LOCALAPPDATA%\IndustrieDashboard\`. Mit dem
  Windows-Anbieter sieht jeder Benutzer nur seine eigenen Daten; das Vier-Augen-Prinzip über
  mehrere Windows-Konten funktioniert erst mit dem geplanten gemeinsamen Server.
- Wer die Datenbankdatei schreiben kann, kann den Audit-Schutz umgehen (z. B. Trigger entfernen oder
  die Datei austauschen). Code und Trigger schützen nur gegen Änderungen über die Anwendung.
- Ein freigegebener Stopp wird im Prototyp noch nicht an der Maschine ausgeführt.
