# Projektkontext für Claude

Diese Datei wird von Claude Code beim Start im Projektordner automatisch gelesen.

## Projektziel

Windows-Desktop-Anwendung für den Industrieeinsatz mit vier Modulen: Dashboard,
Schichtplanung, Maschinenüberwachung, Kontrolleingriffe. Das Projekt wächst
schrittweise; der aktuelle Stand ist ein funktionsfähiger Prototyp, kein
fertiges Produkt.

## Technologiestack und getroffene Entscheidungen

- **C# / .NET 10** (LTS bis 11/2028). Ursprünglich .NET 8, bewusst gewechselt,
  weil .NET 8 am 10.11.2026 aus dem Support fällt. Nicht zurück auf 8 wechseln.
- **WPF** (nicht WinUI 3), MVVM, Dependency Injection, EventAggregator
- **UI-Komponenten**: MaterialDesignInXamlToolkit 5.4.0 und LiveCharts2 2.2.0,
  beide kostenlos. DevExpress/Telerik sind im Zielbild vorgesehen, aber bewusst
  noch nicht eingebunden (Lizenzkosten). Ein späterer Wechsel betrifft nur die
  Views, nicht die ViewModels.
- **Daten**: EF Core 10.0.13 mit SQLite lokal; PostgreSQL für die zentrale
  Instanz ist vorgesehen (zweiter DbContext mit `UseNpgsql`), für Messdaten
  als zweite, externe Datenbank geplant (Spezifikation Teil D, noch nicht
  umgesetzt). Schema über echte EF-Core-Migrationen (`Data/Migrations/` in
  `IndustrieDashboard.Infrastructure`), `App.xaml.cs` ruft beim Start
  `Database.Migrate()` auf. Neue Migration: `dotnet tool run dotnet-ef
  migrations add <Name> --project src/IndustrieDashboard.Infrastructure
  --startup-project src/IndustrieDashboard.Infrastructure --output-dir
  Data/Migrations` (lokales Tool, siehe `.config/dotnet-tools.json`; die
  Version von `dotnet-ef` muss immer gleich der von
  `Microsoft.EntityFrameworkCore` sein).
- **Logging**: Serilog (Konsole + Datei)
- **Tests**: xUnit 2.9.3 (`xunit.runner.visualstudio` 4.0.1,
  `Microsoft.NET.Test.Sdk` 18.12.0, `coverlet.collector` 10.1.1). Tests, die
  `PrototypBenutzerKontext` brauchen, tragen `[NurImDebugBuildFact]` bzw.
  `[NurImDebugBuildTheory]` und werden in Release mit Begründung
  übersprungen; `[NurImReleaseBuildFact]` prüft, dass sich der
  Prototyp-Anbieter dort verweigert.
- Paketversionen müssen vor dem Eintragen gegen die NuGet-API auf Existenz als
  stabile Version geprüft werden (nicht nur gegen Release Notes/Wissen aus dem
  Training, da Pakete zurückgezogen oder umbenannt werden können).

## Architektur

Abhängigkeitsrichtung: `App` → `Modules.*` → `Shared` + `Core`; `Infrastructure` → `Core`.

```
src/
  IndustrieDashboard.Core            Domänenmodelle + Interfaces, keine Abhängigkeiten
  IndustrieDashboard.Shared          ViewModelBase, RelayCommand, EventAggregator, IAppModule
  IndustrieDashboard.Infrastructure  EF Core/SQLite, AuditLogSchreiber/AuditLogLeser,
                                     LesezugriffPruefer, KontrolleingriffService,
                                     MaschinenAnzeigeDienst, SimulierteMaschinenDatenQuelle,
                                     Anzeigeverlauf (Teil B), PrototypBenutzerKontext
  IndustrieDashboard.Identity.Windows  WindowsBenutzerKontext, Gruppenauflösung (net10.0-windows,
                                     eigenes Projekt, damit Infrastructure plattformneutral bleibt)
  Modules/                           Dashboard + Kontrolleingriffe funktionsfähig,
                                     Schichtplanung + Maschinenüberwachung Platzhalter
  IndustrieDashboard.App             WPF-Shell, Composition Root, Navigation, Identitätsanbieter-Wahl
tests/IndustrieDashboard.Tests       xUnit
```

Wichtiges Prinzip: Module kennen nur Interfaces aus `Core`, nie konkrete
Infrastruktur. `SimulierteMaschinenDatenQuelle` ist absichtlich die einzige
Stelle, die später durch echte OPC-UA-/MQTT-Clients ersetzt wird.

Neues Modul: `IAppModule` implementieren (inkl. `AnzeigeBerechtigungen`:
mindestens eine davon braucht der Benutzer, leer = nie sichtbar) und in
`App.xaml.cs` in die Liste `_alleModule` eintragen. Die Shell braucht dafür
keine Änderung. Module lesen Maschinendaten/Auswertungen nur über
`IMaschinenAnzeigeDienst`, nie direkt über `IMaschinenDatenQuelle` oder
`IVerlaufsDienst` (die laufen anwendungsweit ohne Rechteprüfung).

### Audit-Trail (Vier-Augen-Prinzip)

`AuditLogEintrag` ist absichtlich unveränderlich: alle Felder außer `Id` sind
`init`-only, `AppDbContext.SaveChanges(Async)` blockiert jeden Versuch, einen
bestehenden Eintrag zu ändern oder zu löschen (`EntityState.Modified`/
`Deleted` löst eine `InvalidOperationException` aus), und die Schnittstellen
bieten ausschließlich Anlegen (`IAuditLogSchreiber.ProtokolliereAsync`) und
Lesen (`IAuditLogLeser.GetEintraegeAsync`) an, keine Update-/Delete-Methoden.
Diese Eigenschaft ist für sicherheitsrelevante Aktionen (insbesondere
Kontrolleingriffe) verbindlich und darf beim Erweitern nicht aufgeweicht werden.

Schreiben und Lesen sind bewusst getrennt: `IAuditLogSchreiber` hat **keine**
Rechteprüfung und hängt nicht vom Benutzerkontext ab, weil die Anmeldung
(`WindowsBenutzerKontext`, `PrototypBenutzerKontext`) schon protokolliert,
bevor es einen Benutzerkontext gibt. `IAuditLogLeser` prüft `AuditLogLesen`.
Nie `IBenutzerKontext` in den Schreiber injizieren (Abhängigkeitskreis).

### Identität und Rollen

Siehe `docs/spec-identitaet-rollen.md` für die vollständige Spezifikation.
Kurzfassung des aktuellen Stands (Teil A, Stufe 1 abgeschlossen):

- Jeder Benutzer hat eine stabile `BenutzerKennung` (Windows: SID; Prototyp:
  `proto:name`) **und** einen `Anzeigename`. Nur die Kennung zählt für
  Sicherheitsentscheidungen (Vier-Augen-Prinzip, Berechtigungsprüfung); der
  Anzeigename ist ausschließlich Anzeige/Protokoll-Momentaufnahme.
- `RollenBerechtigungen` (`IndustrieDashboard.Core.Autorisierung`) ist die
  **einzige** Stelle im Code, die festlegt, welche der fünf Rollen (Bediener,
  Maschineneinrichter, Schichtleitung, Instandhaltung, Administration) welche
  Berechtigung hat. Kein Rollenwissen sonst irgendwo verstreuen.
- Anbieter per Konfiguration wählbar (`Sicherheit:Identitaetsanbieter` in
  `appsettings.json`): `Windows` (Rollen aus Windows-Gruppenmitgliedschaft,
  `IndustrieDashboard.Identity.Windows`) oder `Prototyp` (feste Testbenutzer,
  **nur in Debug-Builds**, technisch erzwungen im Konstruktor von
  `PrototypBenutzerKontext`). Fehlende/unlesbare Konfiguration → `Windows`;
  unbekannter Wert oder `Prototyp` im Release-Build → Start verweigert.
- `KontrolleingriffService` erzwingt das Vier-Augen-Prinzip und den
  Zeugenpfad bei Alleinbesetzung der Instandhaltung (Spezifikation A6)
  serverseitig; die Oberfläche deaktiviert Schaltflächen nur zusätzlich.
- Jede Anmeldung (Windows-Start, Prototyp-Benutzerwechsel) und jede
  Verweigerung schreibt einen Audit-Eintrag (Kategorien `Anmeldung` bzw.
  `ZugriffVerweigert`).

### Sicherheitsleitlinien (verbindlich, bei jeder Erweiterung beachten)

1. **Fail closed.** Verweigern ist der Standard. Keine Rolle → keine
   Berechtigung, auch nicht Lesen. Eine Windows-Gruppe, die sich nicht
   auflösen lässt (Tippfehler, Gruppe existiert nicht, jede sonstige
   Ausnahme bei der Auflösung), vergibt die Rolle **nicht** - nur eine
   Warnung ins Log, nie "im Zweifel erlauben". Eine Rollengruppe, die auf
   eine zu breite Sammelgruppe auflöst (Everyone, Authentifizierte Benutzer,
   BUILTIN\Users/Guests, Domänen-Benutzer/-Gäste), wird ebenso abgelehnt
   (`BreiteSammelgruppenErkennung`).
2. **Prüfung im Dienst, nicht nur in der Oberfläche.** Jeder Dienst
   (insbesondere `KontrolleingriffService`) prüft Berechtigung und Vier-
   Augen-Prinzip selbst und unabhängig von dem, was die UI anzeigt oder
   deaktiviert. Das gilt auch fürs **Lesen** (`LesezugriffPruefer`).
   Reihenfolge: zuerst Berechtigung, dann Eingaben (Textlänge, `maxAnzahl`
   1..500), dann Laden per Id, damit niemand über Fehlermeldungen vorhandene
   Anforderungsnummern erraten kann. Statusübergänge nur laut Positivliste
   `KontrolleingriffUebergaenge`.
   **Regel: Jede neue öffentliche Dienstmethode braucht eine Rechteprüfung im
   Dienst und einen Eintrag in der Rechte-Testmatrix**
   (`tests/IndustrieDashboard.Tests/Sicherheit/RechteMatrixTests.cs`). Der Test
   `JedeDienstmethode_HatEinenEintragInDerMatrix` schlägt sonst fehl; eine neue
   Schnittstelle in `Core.Interfaces` muss dort als geschützt oder begründet
   ausgenommen eingetragen werden.
3. **Kennung statt Name.** Niemals einen Anzeigenamen für eine
   Sicherheitsentscheidung vergleichen (Regressionsgefahr: zwei Personen mit
   gleichem Namen, Umbenennung, Tippfehler). Vergleiche über
   `BenutzerKennung.Wert` mit `StringComparison.Ordinal`. Nachweis per
   `grep` möglich: keine sicherheitsrelevante Prüfung greift auf
   `.Anzeigename` zu (einzige zulässige Ausnahme: die Auswahl in der
   Prototyp-Benutzerwechsel-Dropdown-Liste - das ist eine reine
   UI-Auswahl, keine Sicherheitsentscheidung).
4. **Konfiguration vergibt keine Rolle direkt, kann sie aber umleiten.**
   `appsettings.json` wählt aus und benennt (welcher Anbieter, welche Gruppe
   gibt welche Rolle); die Rolle selbst kommt aus echter
   Windows-Gruppenmitgliedschaft. Wer die Datei ändern darf, kann eine Rolle
   aber auf eine andere Gruppe umleiten (nur zu breite Sammelgruppen sind
   gesperrt). Deshalb darf der Installationsordner nur für Administratoren
   beschreibbar sein (siehe unten). Gruppen qualifiziert eintragen
   (`DOMÄNE\Gruppe` bzw. `RECHNER\Gruppe`); unqualifizierte Namen erzeugen eine
   Warnung im Log. Die aufgelöste Gruppen-SID steht je Rolle im Anmelde-Audit.

### Betriebshinweis: Installationsordner

`appsettings.json` neben der EXE enthält die Zuordnung Rolle → Windows-Gruppe
(`Sicherheit:RollenGruppen`). Die Rolle kommt aus echter
Windows-Gruppenmitgliedschaft, aber die Datei legt fest, welche Gruppe
zählt - deshalb darf der Installationsordner **nur für Administratoren
beschreibbar** sein. Wer die Datei ändern kann, kann sonst z. B.
`Instandhaltung` versehentlich oder absichtlich auf eine falsche Gruppe
umbiegen. Normale Benutzer dürfen die Datei lesen, aber nicht schreiben.

Bekannte Grenze des Prototyps: Die Datenbank liegt pro Windows-Benutzer unter
`%LOCALAPPDATA%`; Vier-Augen über mehrere Windows-Konten geht erst mit dem
geplanten gemeinsamen Server. Wer die Datei schreiben kann, kann den
Audit-Schutz umgehen.

Abgrenzung: Das Programm ist keine Sicherheitsfunktion der
Maschinensicherheit. Im Dashboard heißt es „Stopp anfordern", nie
„Not-Stopp"/„Not-Halt" (ein Not-Halt wartet nie auf eine Freigabe).

## CI und Lieferkette

`.github/workflows/ci.yml` baut bei jedem Push auf `main` und jedem Pull
Request gegen `main` auf `windows-latest`: Build Debug und Release, Tests in
Debug und in Release (in Release werden die Prototyp-Tests mit Begründung
übersprungen, dafür läuft `[NurImReleaseBuildFact]`), Prüfung auf bekannte
Schwachstellen. `.github/dependabot.yml` schlägt wöchentlich
Updates für NuGet und GitHub-Aktionen vor; übernommen wird erst nach grünem
CI-Lauf. Dasselbe lokal prüfen:

```powershell
dotnet build -c Debug
dotnet build -c Release
dotnet test -c Debug
dotnet test -c Release
dotnet list package --vulnerable --include-transitive
```

Regeln für Workflows (verbindlich):

- **Nur GitHub-eigene Aktionen** (`actions/...`), keine Aktionen Dritter.
- Jede Aktion auf einen **vollständigen Commit-Hash** festnageln, mit
  Versionskommentar (`uses: actions/checkout@<40 Zeichen> # v7.0.1`). Hash
  per `git ls-remote https://github.com/actions/<name>` selbst abfragen (bei
  annotierten Tags den `^{}`-Eintrag), nie erfinden; nur Versionen, die älter
  als zwei Wochen sind.
- `permissions: contents: read`, keine Secrets, niemals `pull_request_target`,
  `actions/checkout` mit `persist-credentials: false`.
- Kein CodeQL-Workflow im Repo: CodeQL wird über die GitHub-Einstellungen
  eingerichtet.

## Konventionen

- Bezeichner und Kommentare auf Deutsch (so ist der bestehende Code geschrieben)
- Keine Geschäftslogik im Code-Behind, alles ins ViewModel
- Nullable aktiviert, `ImplicitUsings` aktiviert

## Offene Punkte

OPC UA / MQTT echt anbinden, SignalR, Schichtplanung und Maschinenüberwachung
fachlich ausbauen, Vertretungen im Schichtplanung-Modul (Spezifikation Teil
C), dauerhafte Messdatenspeicherung in PostgreSQL mit Totband/Aggregaten/TLS
(Teil D), Auswertungsansicht mit seltener Aktualisierung (Teil D5), Entra-ID-
Anbindung (Abstraktion ist vorbereitet, siehe `BenutzerKennung`), CI-Pipeline
in Azure DevOps (nur falls im Zielbetrieb gewünscht; GitHub Actions läuft
bereits). Kein IdentityServer vorgesehen (die Anwendung erbt bewusst
nur die Windows-Anmeldung, siehe `docs/spec-identitaet-rollen.md` Abschnitt A3).
