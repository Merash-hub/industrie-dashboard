using System.Security.Principal;
using IndustrieDashboard.Core.Enums;
using IndustrieDashboard.Core.Interfaces;
using IndustrieDashboard.Core.Models;
using IndustrieDashboard.Identity.Windows;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace IndustrieDashboard.Tests.Identity;

/// <summary>
/// Testet die Rollenermittlung von <see cref="WindowsBenutzerKontext"/> gegen
/// eine austauschbare <see cref="FakeGruppenPruefer"/> statt echter
/// Windows-Gruppen (Spezifikation A7/A11), dazu die Härtung: zu breite
/// Sammelgruppen, den Anmeldung-Audit-Eintrag und das Abfangen beliebiger
/// Ausnahmen bei der Gruppenauflösung.
/// </summary>
public class WindowsBenutzerKontextTests
{
    private static readonly Benutzer Testbenutzer = new(new BenutzerKennung("S-1-5-21-0-0-0-1001"), "AX18PRO\\steven");

    [Fact]
    public void Rollen_MitgliedEinerGruppe_VergibtDieZugehoerigeRolle()
    {
        var gruppenPruefer = new FakeGruppenPruefer(new Dictionary<string, bool?>
        {
            ["Industrie-Instandhaltung"] = true
        });
        var rollenGruppen = new RollenGruppenOptions { Instandhaltung = "Industrie-Instandhaltung" };

        var kontext = new WindowsBenutzerKontext(Testbenutzer, gruppenPruefer, rollenGruppen, new FakeAuditLogService(), NullLogger<WindowsBenutzerKontext>.Instance);

        Assert.Contains(Rolle.Instandhaltung, kontext.Rollen);
        Assert.True(kontext.HatBerechtigung(Berechtigung.KontrolleingriffFreigeben));
    }

    [Fact]
    public void Rollen_KeineMitgliedschaft_VergibtKeineRolle()
    {
        var gruppenPruefer = new FakeGruppenPruefer(new Dictionary<string, bool?>
        {
            ["Industrie-Instandhaltung"] = false
        });
        var rollenGruppen = new RollenGruppenOptions { Instandhaltung = "Industrie-Instandhaltung" };

        var kontext = new WindowsBenutzerKontext(Testbenutzer, gruppenPruefer, rollenGruppen, new FakeAuditLogService(), NullLogger<WindowsBenutzerKontext>.Instance);

        Assert.Empty(kontext.Rollen);
        Assert.False(kontext.HatBerechtigung(Berechtigung.KontrolleingriffFreigeben));
        Assert.False(kontext.HatBerechtigung(Berechtigung.MaschinenAnsehen));
    }

    [Fact]
    public void Rollen_GruppeNichtAufloesbar_VergibtKeineRolleUndProtokolliertWarnung()
    {
        var gruppenPruefer = new FakeGruppenPruefer(new Dictionary<string, bool?>
        {
            ["Industrie-Tippfehler"] = null
        });
        var rollenGruppen = new RollenGruppenOptions { Instandhaltung = "Industrie-Tippfehler" };
        var logger = new AufzeichnenderLogger();

        var kontext = new WindowsBenutzerKontext(Testbenutzer, gruppenPruefer, rollenGruppen, new FakeAuditLogService(), logger);

        Assert.Empty(kontext.Rollen);
        Assert.Single(logger.Warnungen, w => w.Contains("konnte nicht aufgelöst"));
    }

    [Fact]
    public void Rollen_MehrereGruppen_VergibtNurTatsaechlicheMitgliedschaften()
    {
        var gruppenPruefer = new FakeGruppenPruefer(new Dictionary<string, bool?>
        {
            ["Industrie-Bediener"] = true,
            ["Industrie-Schichtleitung"] = false
        });
        var rollenGruppen = new RollenGruppenOptions
        {
            Bediener = "Industrie-Bediener",
            Schichtleitung = "Industrie-Schichtleitung"
        };

        var kontext = new WindowsBenutzerKontext(Testbenutzer, gruppenPruefer, rollenGruppen, new FakeAuditLogService(), NullLogger<WindowsBenutzerKontext>.Instance);

        Assert.Equal(new HashSet<Rolle> { Rolle.Bediener }, kontext.Rollen);
    }

    [Fact]
    public void AktuellerBenutzer_UebernimmtKennungUndAnzeigenameUnveraendert()
    {
        var kontext = new WindowsBenutzerKontext(
            Testbenutzer,
            new FakeGruppenPruefer(new Dictionary<string, bool?>()),
            new RollenGruppenOptions(),
            new FakeAuditLogService(),
            NullLogger<WindowsBenutzerKontext>.Instance);

        Assert.Equal(Testbenutzer.Kennung, kontext.AktuellerBenutzer.Kennung);
        Assert.Equal(Testbenutzer.Anzeigename, kontext.AktuellerBenutzer.Anzeigename);
    }

    // --- Härtung: Anmeldung-Audit-Eintrag ---

    [Fact]
    public void Konstruktor_SchreibtAnmeldungAuditEintragMitAllenDetails()
    {
        var gruppenPruefer = new FakeGruppenPruefer(new Dictionary<string, bool?>
        {
            ["Industrie-Instandhaltung"] = true,
            ["Industrie-Schichtleitung"] = false,
            ["Industrie-Tippfehler"] = null
        });
        var rollenGruppen = new RollenGruppenOptions
        {
            Instandhaltung = "Industrie-Instandhaltung",
            Schichtleitung = "Industrie-Schichtleitung",
            Administration = "Industrie-Tippfehler"
        };
        var audit = new FakeAuditLogService();

        var kontext = new WindowsBenutzerKontext(Testbenutzer, gruppenPruefer, rollenGruppen, audit, NullLogger<WindowsBenutzerKontext>.Instance);

        var eintrag = Assert.Single(audit.Eintraege);
        Assert.Equal(AuditKategorie.Anmeldung, eintrag.Kategorie);
        Assert.Equal(Testbenutzer.Kennung.Wert, eintrag.BenutzerKennung);
        Assert.Equal(Testbenutzer.Anzeigename, eintrag.Benutzer);
        Assert.Contains("Instandhaltung", eintrag.NeuerWert);
        // Je Rolle der konfigurierte Gruppenname, auch fuer nicht aufgeloeste.
        Assert.Contains("Industrie-Instandhaltung", eintrag.Begruendung);
        Assert.Contains("Industrie-Schichtleitung", eintrag.Begruendung);
        Assert.Contains("Industrie-Tippfehler", eintrag.Begruendung);
        Assert.NotEmpty(kontext.Rollenermittlung);
    }

    [Fact]
    public void Konstruktor_KeineRolleVergeben_NeuerWertNenntDasExplizit()
    {
        var gruppenPruefer = new FakeGruppenPruefer(new Dictionary<string, bool?>());
        var rollenGruppen = new RollenGruppenOptions();
        var audit = new FakeAuditLogService();

        _ = new WindowsBenutzerKontext(Testbenutzer, gruppenPruefer, rollenGruppen, audit, NullLogger<WindowsBenutzerKontext>.Instance);

        var eintrag = Assert.Single(audit.Eintraege);
        Assert.Equal("Keine Rolle zugewiesen", eintrag.NeuerWert);
    }

    [Fact]
    public void Konstruktor_AnmeldeAuditEnthaeltJeRolleDieAufgeloesteGruppenSid()
    {
        var gruppenPruefer = new FakeGruppenPruefer(new Dictionary<string, bool?>
        {
            ["PC\\Industrie-Instandhaltung"] = true,
            ["PC\\Industrie-Schichtleitung"] = false
        });
        var rollenGruppen = new RollenGruppenOptions
        {
            Instandhaltung = "PC\\Industrie-Instandhaltung",
            Schichtleitung = "PC\\Industrie-Schichtleitung"
        };
        var audit = new FakeAuditLogService();

        _ = new WindowsBenutzerKontext(Testbenutzer, gruppenPruefer, rollenGruppen, audit, NullLogger<WindowsBenutzerKontext>.Instance);

        var eintrag = Assert.Single(audit.Eintraege);
        Assert.Contains(FakeGruppenPruefer.SidFuer("PC\\Industrie-Instandhaltung"), eintrag.Begruendung);
        // Auch ohne Mitgliedschaft steht die SID drin: Damit ist eine umgeleitete
        // Konfiguration (Name zeigt auf andere Gruppe) im Audit nachvollziehbar.
        Assert.Contains(FakeGruppenPruefer.SidFuer("PC\\Industrie-Schichtleitung"), eintrag.Begruendung);
    }

    [Fact]
    public void Konstruktor_UnqualifizierterGruppenname_SchreibtWarnung_QualifizierterNicht()
    {
        var gruppenPruefer = new FakeGruppenPruefer(new Dictionary<string, bool?>
        {
            ["Industrie-Bediener"] = true,
            ["DOMAENE\\Industrie-Instandhaltung"] = false
        });
        var rollenGruppen = new RollenGruppenOptions
        {
            Bediener = "Industrie-Bediener",
            Instandhaltung = "DOMAENE\\Industrie-Instandhaltung"
        };
        var logger = new AufzeichnenderLogger();

        _ = new WindowsBenutzerKontext(Testbenutzer, gruppenPruefer, rollenGruppen, new FakeAuditLogService(), logger);

        var warnung = Assert.Single(logger.Warnungen);
        Assert.Contains("Industrie-Bediener", warnung);
        Assert.Contains("nicht qualifiziert", warnung);
    }

    [Theory]
    [InlineData("PC\\Gruppe", true)]
    [InlineData("DOMÄNE\\Industrie-Bediener", true)]
    [InlineData("Gruppe", false)]
    [InlineData("\\Gruppe", false)]
    [InlineData("PC\\", false)]
    public void IstQualifiziert_ErkenntDomaeneOderRechner(string gruppenname, bool erwartet) =>
        Assert.Equal(erwartet, WindowsBenutzerKontext.IstQualifiziert(gruppenname));

    [Fact]
    public void RollenermittlungFehlerhaft_NurBeiAufloesungsfehler_NichtBeiFehlenderMitgliedschaft()
    {
        var ohneFehler = new WindowsBenutzerKontext(
            Testbenutzer,
            new FakeGruppenPruefer(new Dictionary<string, bool?> { ["PC\\A"] = false }),
            new RollenGruppenOptions { Bediener = "PC\\A" },
            new FakeAuditLogService(),
            NullLogger<WindowsBenutzerKontext>.Instance);

        var mitFehler = new WindowsBenutzerKontext(
            Testbenutzer,
            new FakeGruppenPruefer(new Dictionary<string, bool?> { ["PC\\A"] = true, ["PC\\Tippfehler"] = null }),
            new RollenGruppenOptions { Bediener = "PC\\A", Instandhaltung = "PC\\Tippfehler" },
            new FakeAuditLogService(),
            NullLogger<WindowsBenutzerKontext>.Instance);

        Assert.Empty(ohneFehler.Rollen);
        Assert.False(ohneFehler.RollenermittlungFehlerhaft);

        // Bediener vergeben, Instandhaltung wegen Fehler nicht: trotzdem Fehler melden.
        Assert.Equal(new HashSet<Rolle> { Rolle.Bediener }, mitFehler.Rollen);
        Assert.True(mitFehler.RollenermittlungFehlerhaft);
    }

    // --- Härtung: zu breite Sammelgruppen ---

    [Theory]
    [InlineData("S-1-1-0")]                                         // Everyone
    [InlineData("S-1-5-11")]                                        // Authentifizierte Benutzer
    [InlineData("S-1-5-32-545")]                                    // BUILTIN\Users
    [InlineData("S-1-5-32-546")]                                    // BUILTIN\Guests
    [InlineData("S-1-5-21-1111111111-2222222222-3333333333-513")]   // Domänen-Benutzer (RID 513)
    [InlineData("S-1-5-21-1111111111-2222222222-3333333333-514")]   // Domänen-Gäste (RID 514)
    public void BreiteSammelgruppenErkennung_BekannteSammelgruppen_LiefertTrue(string sidText)
    {
        var sid = new SecurityIdentifier(sidText);

        var istZuBreit = BreiteSammelgruppenErkennung.IstZuBreit(sid, out var grund);

        Assert.True(istZuBreit);
        Assert.NotNull(grund);
    }

    [Fact]
    public void BreiteSammelgruppenErkennung_SpezifischeGruppe_LiefertFalse()
    {
        var sid = new SecurityIdentifier("S-1-5-21-1111111111-2222222222-3333333333-1000");

        var istZuBreit = BreiteSammelgruppenErkennung.IstZuBreit(sid, out var grund);

        Assert.False(istZuBreit);
        Assert.Null(grund);
    }

    [Fact]
    public void WindowsGruppenPruefer_Everyone_WirdAlsZuBreiteSammelgruppeAbgelehnt()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var pruefer = new WindowsGruppenPruefer(identity);

        var ergebnis = pruefer.Pruefe("Everyone");

        Assert.False(ergebnis.IstMitglied);
        Assert.NotNull(ergebnis.Aufloesungsfehler);
    }

    [Fact]
    public void WindowsGruppenPruefer_ZuBreiteGruppe_MeldetTrotzdemDieAufgeloesteSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var pruefer = new WindowsGruppenPruefer(identity);
        // Lokalisierter Name von "Jeder"/"Everyone", damit der Test auf jeder Systemsprache läuft.
        var jederName = new SecurityIdentifier(WellKnownSidType.WorldSid, null).Translate(typeof(NTAccount)).Value;

        var ergebnis = pruefer.Pruefe(jederName);

        Assert.False(ergebnis.IstMitglied);
        Assert.NotNull(ergebnis.Aufloesungsfehler);
        Assert.Equal("S-1-1-0", ergebnis.GruppenSid);
    }

    // --- Härtung: jede Ausnahme bei der Gruppenauflösung abfangen ---

    [Fact]
    public void WindowsGruppenPruefer_UngueltigerGruppenname_FaengtAusnahmeAbStattZuWerfen()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var pruefer = new WindowsGruppenPruefer(identity);

        // NTAccount(null) wirft ArgumentNullException - eine andere Ausnahme
        // als die bisher behandelte IdentityNotMappedException.
        var ergebnis = pruefer.Pruefe(null!);

        Assert.False(ergebnis.IstMitglied);
        Assert.NotNull(ergebnis.Aufloesungsfehler);
    }

    private sealed class FakeGruppenPruefer : IGruppenPruefer
    {
        private readonly IReadOnlyDictionary<string, bool?> _mitgliedschaften;

        public FakeGruppenPruefer(IReadOnlyDictionary<string, bool?> mitgliedschaften) => _mitgliedschaften = mitgliedschaften;

        public GruppenPruefErgebnis Pruefe(string gruppenname)
        {
            if (!_mitgliedschaften.TryGetValue(gruppenname, out var ergebnis) || ergebnis is null)
            {
                return GruppenPruefErgebnis.Fehler($"Gruppe '{gruppenname}' nicht auflösbar (Test).");
            }

            return new GruppenPruefErgebnis(ergebnis.Value, SidFuer(gruppenname), null);
        }

        /// <summary>Feste, vom Namen abgeleitete Test-SID (stabil innerhalb eines Laufs).</summary>
        public static string SidFuer(string gruppenname) => $"S-1-5-21-9-9-9-{1000 + gruppenname.Length}";
    }

    private sealed class FakeAuditLogService : IAuditLogSchreiber
    {
        public List<AuditLogEintrag> Eintraege { get; } = new();

        public Task ProtokolliereAsync(AuditLogEintrag eintrag, CancellationToken ct = default)
        {
            Eintraege.Add(eintrag);
            return Task.CompletedTask;
        }
    }

    private sealed class AufzeichnenderLogger : ILogger<WindowsBenutzerKontext>
    {
        public List<string> Warnungen { get; } = new();

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnungen.Add(formatter(state, exception));
            }
        }

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();
            public void Dispose()
            {
            }
        }
    }
}
