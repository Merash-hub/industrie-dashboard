using System.Reflection;
using IndustrieDashboard.Core.Autorisierung;
using IndustrieDashboard.Core.Enums;
using IndustrieDashboard.Core.Exceptions;
using IndustrieDashboard.Core.Interfaces;
using IndustrieDashboard.Tests.Hilfen;
using Xunit;
using static IndustrieDashboard.Tests.Hilfen.TestBenutzer;

namespace IndustrieDashboard.Tests.Sicherheit;

/// <summary>
/// Rechte-Testmatrix: JEDE öffentliche Methode der Dienste mit JEDER Rolle
/// (plus "keine Rolle"). Erwartet wird genau das, was
/// <see cref="RollenBerechtigungen"/> sagt: erlaubt, wenn die Rolle mindestens
/// eine der in <see cref="Matrix"/> genannten Berechtigungen hat, sonst
/// <see cref="NichtBerechtigtException"/> plus Audit-Eintrag
/// <see cref="AuditKategorie.ZugriffVerweigert"/>.
///
/// Regel (siehe CLAUDE.md): Jede neue Dienstmethode braucht eine Rechteprüfung
/// im Dienst UND einen Eintrag in <see cref="Matrix"/>. Fehlt der Eintrag,
/// schlägt <see cref="JedeDienstmethode_HatEinenEintragInDerMatrix"/> fehl;
/// eine neue Schnittstelle in Core fällt in
/// <see cref="JedeCoreSchnittstelle_IstGeschuetztOderBegruendetAusgenommen"/> auf.
/// </summary>
public sealed class RechteMatrixTests : IDisposable
{
    /// <summary>Schnittstellen, deren Methoden Rechte prüfen müssen.</summary>
    private static readonly Type[] GeschuetzteDienste =
    {
        typeof(IKontrolleingriffService),
        typeof(IAuditLogLeser),
        typeof(IMaschinenAnzeigeDienst)
    };

    /// <summary>Core-Schnittstellen ohne eigene Rechteprüfung - jede mit Begründung.</summary>
    private static readonly IReadOnlyDictionary<Type, string> BegruendetOhneRechtepruefung = new Dictionary<Type, string>
    {
        [typeof(IAuditLogSchreiber)] = "Protokollieren muss immer möglich sein (auch Verweigerungen, auch vor der Anmeldung).",
        [typeof(IBenutzerKontext)] = "Liefert selbst Identität und Rechte.",
        [typeof(IBenutzerWechsel)] = "Nur Prototyp (Debug-Build); jeder Wechsel schreibt einen Anmelde-Audit.",
        [typeof(IMaschinenDatenQuelle)] = "Anwendungsweite Überwachung; Module lesen nur über IMaschinenAnzeigeDienst.",
        [typeof(IVerlaufsDienst)] = "Anwendungsweite Verlaufserfassung; Module lesen nur über IMaschinenAnzeigeDienst.",
        [typeof(IAuswertungsQuelle)] = "Interne Quelle des Verlaufsdienstes, nicht für Module.",
    };

    private static readonly Berechtigung[] KontrolleingriffLeserechte =
    {
        Berechtigung.KontrolleingriffAnfordern,
        Berechtigung.KontrolleingriffFreigeben,
        Berechtigung.KontrolleingriffAblehnen,
        Berechtigung.KontrolleingriffAlsZeugeBestaetigen
    };

    /// <summary>
    /// Je Methode: welche Berechtigungen (mindestens eine) sie braucht, und ein
    /// Aufruf samt Vorbereitung, der für einen berechtigten Benutzer gelingt.
    /// Der Prüfling ist immer <see cref="TestBenutzer.Pruefling"/>.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, (Berechtigung[] MindestensEine, Func<DienstUmgebung, Task> Aufruf)> Matrix =
        new Dictionary<string, (Berechtigung[], Func<DienstUmgebung, Task>)>
        {
            ["IKontrolleingriffService.AnfordernAsync"] = (
                new[] { Berechtigung.KontrolleingriffAnfordern },
                u => u.KontrolleingriffService.AnfordernAsync(1, "Matrixtest")),

            ["IKontrolleingriffService.FreigebenAsync"] = (
                new[] { Berechtigung.KontrolleingriffFreigeben },
                async u => await u.KontrolleingriffService.FreigebenAsync(
                    await u.LegeAnforderungAnAsync(Instandhaltung1, KontrolleingriffStatus.Angefordert))),

            ["IKontrolleingriffService.AblehnenAsync"] = (
                new[] { Berechtigung.KontrolleingriffAblehnen },
                async u => await u.KontrolleingriffService.AblehnenAsync(
                    await u.LegeAnforderungAnAsync(Instandhaltung1, KontrolleingriffStatus.Angefordert), "Matrixtest")),

            ["IKontrolleingriffService.ZurueckziehenAsync"] = (
                new[] { Berechtigung.KontrolleingriffAnfordern },
                async u => await u.KontrolleingriffService.ZurueckziehenAsync(
                    await u.LegeAnforderungAnAsync(Pruefling, KontrolleingriffStatus.Angefordert))),

            ["IKontrolleingriffService.FreigabeMitZeugeAnfordernAsync"] = (
                new[] { Berechtigung.KontrolleingriffFreigeben },
                async u => await u.KontrolleingriffService.FreigabeMitZeugeAnfordernAsync(
                    await u.LegeAnforderungAnAsync(Pruefling, KontrolleingriffStatus.Angefordert), "Alleinbesetzung")),

            ["IKontrolleingriffService.AlsZeugeBestaetigenAsync"] = (
                new[] { Berechtigung.KontrolleingriffAlsZeugeBestaetigen },
                async u => await u.KontrolleingriffService.AlsZeugeBestaetigenAsync(
                    await u.LegeAnforderungAnAsync(Instandhaltung1, KontrolleingriffStatus.ZeugeAngefragt, a => a.AusnahmeGrund = "Alleinbesetzung"))),

            ["IKontrolleingriffService.GetOffeneAnforderungenAsync"] = (
                KontrolleingriffLeserechte,
                u => u.KontrolleingriffService.GetOffeneAnforderungenAsync()),

            ["IKontrolleingriffService.GetAlleAnforderungenAsync"] = (
                KontrolleingriffLeserechte,
                u => u.KontrolleingriffService.GetAlleAnforderungenAsync(100)),

            ["IKontrolleingriffService.GetMaschinenNamenAsync"] = (
                KontrolleingriffLeserechte,
                u => u.KontrolleingriffService.GetMaschinenNamenAsync()),

            ["IAuditLogLeser.GetEintraegeAsync"] = (
                new[] { Berechtigung.AuditLogLesen },
                u => u.AuditLogLeser.GetEintraegeAsync(100)),

            ["IMaschinenAnzeigeDienst.GetMaschinenAsync"] = (
                new[] { Berechtigung.MaschinenAnsehen },
                u => u.AnzeigeDienst.GetMaschinenAsync()),

            ["IMaschinenAnzeigeDienst.GetAuslastungsVerlaufAsync"] = (
                new[] { Berechtigung.MaschinenAnsehen },
                u => u.AnzeigeDienst.GetAuslastungsVerlaufAsync()),
        };

    private readonly DienstUmgebung _umgebung = new();

    public void Dispose() => _umgebung.Dispose();

    public static TheoryData<string, Rolle?> AlleKombinationen()
    {
        var daten = new TheoryData<string, Rolle?>();
        foreach (var methode in Matrix.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            daten.Add(methode, null);
            foreach (var rolle in Enum.GetValues<Rolle>())
            {
                daten.Add(methode, rolle);
            }
        }

        return daten;
    }

    [Theory]
    [MemberData(nameof(AlleKombinationen))]
    public async Task Methode_JeRolle_ErlaubtOderVerweigertGenauLautRollenBerechtigungen(string methode, Rolle? rolle)
    {
        var rollen = rolle is { } r ? new[] { r } : Array.Empty<Rolle>();
        _umgebung.AlsBenutzer(Pruefling, rollen);

        var (mindestensEine, aufruf) = Matrix[methode];
        var erwartetErlaubt = mindestensEine.Any(b => RollenBerechtigungen.Hat(rollen.ToHashSet(), b));

        if (erwartetErlaubt)
        {
            await aufruf(_umgebung);

            var audit = await _umgebung.AuditEintraegeAsync();
            Assert.DoesNotContain(audit, e => e.Kategorie == AuditKategorie.ZugriffVerweigert);
        }
        else
        {
            await Assert.ThrowsAsync<NichtBerechtigtException>(() => aufruf(_umgebung));

            var audit = await _umgebung.AuditEintraegeAsync();
            var verweigerung = Assert.Single(audit, e => e.Kategorie == AuditKategorie.ZugriffVerweigert);
            Assert.Equal(Pruefling.Kennung.Wert, verweigerung.BenutzerKennung);
        }
    }

    [Fact]
    public void JedeDienstmethode_HatEinenEintragInDerMatrix()
    {
        var methoden = GeschuetzteDienste
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => !m.IsSpecialName) // Ereignis-Zugriffe (add_/remove_) prüft MaschinenAnzeigeDienstTests
                .Select(m => $"{t.Name}.{m.Name}"))
            .ToHashSet();

        var fehlend = methoden.Except(Matrix.Keys).OrderBy(m => m).ToList();
        var veraltet = Matrix.Keys.Except(methoden).OrderBy(m => m).ToList();

        Assert.True(fehlend.Count == 0,
            "Diese Dienstmethoden fehlen in der Rechte-Testmatrix (Rechteprüfung im Dienst + Eintrag hier nötig): " + string.Join(", ", fehlend));
        Assert.True(veraltet.Count == 0,
            "Diese Matrix-Einträge gehören zu keiner Dienstmethode mehr: " + string.Join(", ", veraltet));
    }

    [Fact]
    public void JedeCoreSchnittstelle_IstGeschuetztOderBegruendetAusgenommen()
    {
        var schnittstellen = typeof(IBenutzerKontext).Assembly.GetExportedTypes()
            .Where(t => t.IsInterface && t.Namespace == typeof(IBenutzerKontext).Namespace)
            .ToList();

        var unbekannt = schnittstellen
            .Where(t => !GeschuetzteDienste.Contains(t) && !BegruendetOhneRechtepruefung.ContainsKey(t))
            .Select(t => t.Name)
            .ToList();

        Assert.True(unbekannt.Count == 0,
            "Neue Core-Schnittstelle(n) ohne Einordnung: " + string.Join(", ", unbekannt) +
            ". Entweder in GeschuetzteDienste (mit Matrix-Einträgen) oder begründet in BegruendetOhneRechtepruefung aufnehmen.");
    }
}
