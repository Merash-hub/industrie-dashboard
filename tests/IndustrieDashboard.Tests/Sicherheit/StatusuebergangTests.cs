using IndustrieDashboard.Core.Enums;
using IndustrieDashboard.Core.Exceptions;
using IndustrieDashboard.Core.Regeln;
using IndustrieDashboard.Tests.Hilfen;
using Xunit;
using static IndustrieDashboard.Tests.Hilfen.TestBenutzer;

namespace IndustrieDashboard.Tests.Sicherheit;

/// <summary>
/// Statusübergänge datengetrieben: jeder Status x jede Aktion, gegen den
/// echten Dienst. Die erwartete Tabelle steht hier ausdrücklich (nicht aus
/// <see cref="KontrolleingriffUebergaenge"/> abgeleitet), damit eine Änderung
/// der Positivliste hier auffällt. Rechte und Personen sind jeweils passend
/// gewählt, sodass nur der Status über erlaubt/verweigert entscheidet.
/// </summary>
public sealed class StatusuebergangTests : IDisposable
{
    private static readonly IReadOnlyDictionary<KontrolleingriffAktion, KontrolleingriffStatus[]> Erlaubt =
        new Dictionary<KontrolleingriffAktion, KontrolleingriffStatus[]>
        {
            [KontrolleingriffAktion.Fremdfreigabe] = new[] { KontrolleingriffStatus.Angefordert, KontrolleingriffStatus.ZeugeAngefragt, KontrolleingriffStatus.ZeugeBestaetigt },
            [KontrolleingriffAktion.Selbstfreigabe] = new[] { KontrolleingriffStatus.ZeugeBestaetigt },
            [KontrolleingriffAktion.Ablehnen] = new[] { KontrolleingriffStatus.Angefordert, KontrolleingriffStatus.ZeugeAngefragt, KontrolleingriffStatus.ZeugeBestaetigt },
            [KontrolleingriffAktion.Zurueckziehen] = new[] { KontrolleingriffStatus.Angefordert, KontrolleingriffStatus.ZeugeAngefragt },
            [KontrolleingriffAktion.FreigabeMitZeugeAnfordern] = new[] { KontrolleingriffStatus.Angefordert },
            [KontrolleingriffAktion.AlsZeugeBestaetigen] = new[] { KontrolleingriffStatus.ZeugeAngefragt },
        };

    private readonly DienstUmgebung _umgebung = new();

    public void Dispose() => _umgebung.Dispose();

    public static TheoryData<KontrolleingriffStatus, KontrolleingriffAktion> AlleKombinationen()
    {
        var daten = new TheoryData<KontrolleingriffStatus, KontrolleingriffAktion>();
        foreach (var status in Enum.GetValues<KontrolleingriffStatus>())
        {
            foreach (var aktion in Enum.GetValues<KontrolleingriffAktion>())
            {
                daten.Add(status, aktion);
            }
        }

        return daten;
    }

    [Theory]
    [MemberData(nameof(AlleKombinationen))]
    public async Task Aktion_JeStatus_ErlaubtOderVerweigertLautPositivliste(KontrolleingriffStatus status, KontrolleingriffAktion aktion)
    {
        var erwartetErlaubt = Erlaubt[aktion].Contains(status);

        // Anforderung immer von Instandhaltung1; Zeugenbestätigung "gerade eben".
        var id = await _umgebung.LegeAnforderungAnAsync(Instandhaltung1, status, a =>
        {
            a.AusnahmeGrund = "Alleinbesetzung";
            if (status == KontrolleingriffStatus.ZeugeBestaetigt)
            {
                a.ZeugeKennung = Schichtleitung1.Kennung.Wert;
                a.ZeugeAnzeigename = Schichtleitung1.Anzeigename;
                a.ZeugeBestaetigtAm = _umgebung.Uhr.GetUtcNow().UtcDateTime;
            }
        });

        var dienst = _umgebung.KontrolleingriffService;
        Func<Task> aufruf = aktion switch
        {
            KontrolleingriffAktion.Fremdfreigabe => Als(Instandhaltung2, Rolle.Instandhaltung, () => dienst.FreigebenAsync(id)),
            KontrolleingriffAktion.Selbstfreigabe => Als(Instandhaltung1, Rolle.Instandhaltung, () => dienst.FreigebenAsync(id)),
            KontrolleingriffAktion.Ablehnen => Als(Instandhaltung2, Rolle.Instandhaltung, () => dienst.AblehnenAsync(id, null)),
            KontrolleingriffAktion.Zurueckziehen => Als(Instandhaltung1, Rolle.Instandhaltung, () => dienst.ZurueckziehenAsync(id)),
            KontrolleingriffAktion.FreigabeMitZeugeAnfordern => Als(Instandhaltung1, Rolle.Instandhaltung, () => dienst.FreigabeMitZeugeAnfordernAsync(id, "Alleinbesetzung")),
            KontrolleingriffAktion.AlsZeugeBestaetigen => Als(Schichtleitung1, Rolle.Schichtleitung, () => dienst.AlsZeugeBestaetigenAsync(id)),
            _ => throw new ArgumentOutOfRangeException(nameof(aktion))
        };

        if (erwartetErlaubt)
        {
            await aufruf();
            Assert.NotEqual(status, await _umgebung.StatusAsync(id));
        }
        else
        {
            var ausnahme = await Record.ExceptionAsync(aufruf);
            Assert.True(
                ausnahme is InvalidOperationException or VierAugenVerletzungException,
                $"Erwartet: Verweigerung wegen Status, erhalten: {ausnahme?.GetType().Name ?? "keine Ausnahme"}");
            Assert.Equal(status, await _umgebung.StatusAsync(id));

            var audit = await _umgebung.AuditEintraegeAsync();
            Assert.Contains(audit, e => e.Kategorie == AuditKategorie.ZugriffVerweigert);
        }
    }

    [Fact]
    public void Positivliste_StimmtMitTestTabelleUeberein()
    {
        foreach (var aktion in Enum.GetValues<KontrolleingriffAktion>())
        {
            Assert.Equal(
                Erlaubt[aktion].OrderBy(s => s),
                KontrolleingriffUebergaenge.ErlaubtAus(aktion).OrderBy(s => s));
        }
    }

    [Theory]
    [InlineData(KontrolleingriffStatus.Ausgefuehrt)]
    [InlineData(KontrolleingriffStatus.Freigegeben)]
    [InlineData(KontrolleingriffStatus.Abgelehnt)]
    [InlineData(KontrolleingriffStatus.Zurueckgezogen)]
    public void Endzustaende_ErlaubenKeineAktion(KontrolleingriffStatus status)
    {
        Assert.All(Enum.GetValues<KontrolleingriffAktion>(),
            aktion => Assert.False(KontrolleingriffUebergaenge.IstErlaubt(aktion, status)));
    }

    // --- Ausdrücklich geforderte Einzelfälle ---

    [Fact]
    public async Task Zurueckziehen_DanachFreigabeversuch_WirdVerweigert()
    {
        var dienst = _umgebung.KontrolleingriffService;
        _umgebung.AlsBenutzer(Instandhaltung1, Rolle.Instandhaltung);
        var anforderung = await dienst.AnfordernAsync(1, "Wird zurückgezogen");
        await dienst.ZurueckziehenAsync(anforderung.Id);

        _umgebung.AlsBenutzer(Instandhaltung2, Rolle.Instandhaltung);
        await Assert.ThrowsAsync<InvalidOperationException>(() => dienst.FreigebenAsync(anforderung.Id));

        Assert.Equal(KontrolleingriffStatus.Zurueckgezogen, await _umgebung.StatusAsync(anforderung.Id));
        var audit = await _umgebung.AuditEintraegeAsync();
        Assert.Contains(audit, e => e.Kategorie == AuditKategorie.ZugriffVerweigert
            && e.BenutzerKennung == Instandhaltung2.Kennung.Wert
            && e.Aktion == "Kontrolleingriff freigegeben");
    }

    [Fact]
    public async Task Zeugenbestaetigung_DurchSchichtleitung_SetztStatusUndZeugenkennung()
    {
        var dienst = _umgebung.KontrolleingriffService;
        _umgebung.AlsBenutzer(Instandhaltung1, Rolle.Instandhaltung);
        var anforderung = await dienst.AnfordernAsync(1, "Alleinbesetzung");
        await dienst.FreigabeMitZeugeAnfordernAsync(anforderung.Id, "Alleinbesetzung");

        _umgebung.AlsBenutzer(Schichtleitung1, Rolle.Schichtleitung);
        var ergebnis = await dienst.AlsZeugeBestaetigenAsync(anforderung.Id);

        Assert.Equal(KontrolleingriffStatus.ZeugeBestaetigt, ergebnis.Status);
        Assert.Equal(Schichtleitung1.Kennung.Wert, ergebnis.ZeugeKennung);
        Assert.Equal(_umgebung.Uhr.GetUtcNow().UtcDateTime, ergebnis.ZeugeBestaetigtAm);
    }

    [Fact]
    public async Task Fremdfreigabe_WaehrendZeugeAngefragt_GibtFreiUndVermerktErledigtenZeugenpfad()
    {
        // Schichtübergabe: Die nächste Schicht gibt frei, bevor der Zeuge bestätigt hat.
        var dienst = _umgebung.KontrolleingriffService;
        _umgebung.AlsBenutzer(Instandhaltung1, Rolle.Instandhaltung);
        var anforderung = await dienst.AnfordernAsync(1, "Alleinbesetzung");
        await dienst.FreigabeMitZeugeAnfordernAsync(anforderung.Id, "Alleinbesetzung");

        _umgebung.AlsBenutzer(Instandhaltung2, Rolle.Instandhaltung);
        var ergebnis = await dienst.FreigebenAsync(anforderung.Id);

        Assert.Equal(KontrolleingriffStatus.Freigegeben, ergebnis.Status);
        Assert.Equal(Instandhaltung2.Kennung.Wert, ergebnis.FreigegebenVonKennung);
        var audit = await _umgebung.AuditEintraegeAsync();
        Assert.Contains(audit, e => e.Kategorie == AuditKategorie.Kontrolleingriff
            && e.BenutzerKennung == Instandhaltung2.Kennung.Wert
            && e.AlterWert == nameof(KontrolleingriffStatus.ZeugeAngefragt)
            && e.NeuerWert!.Contains("Zeugenpfad damit erledigt"));
    }

    [Fact]
    public async Task Fremdfreigabe_WaehrendZeugeBestaetigt_GibtFreiDurchAnderePerson()
    {
        var dienst = _umgebung.KontrolleingriffService;
        _umgebung.AlsBenutzer(Instandhaltung1, Rolle.Instandhaltung);
        var anforderung = await dienst.AnfordernAsync(1, "Alleinbesetzung");
        await dienst.FreigabeMitZeugeAnfordernAsync(anforderung.Id, "Alleinbesetzung");
        _umgebung.AlsBenutzer(Schichtleitung1, Rolle.Schichtleitung);
        await dienst.AlsZeugeBestaetigenAsync(anforderung.Id);

        _umgebung.AlsBenutzer(Instandhaltung2, Rolle.Instandhaltung);
        var ergebnis = await dienst.FreigebenAsync(anforderung.Id);

        Assert.Equal(KontrolleingriffStatus.Freigegeben, ergebnis.Status);
        Assert.Equal(Instandhaltung2.Kennung.Wert, ergebnis.FreigegebenVonKennung);
        var audit = await _umgebung.AuditEintraegeAsync();
        Assert.Contains(audit, e => e.Kategorie == AuditKategorie.Kontrolleingriff
            && e.BenutzerKennung == Instandhaltung2.Kennung.Wert
            && e.AlterWert == nameof(KontrolleingriffStatus.ZeugeBestaetigt));
        // Keine Zeugenpfad-Freigabe: Freigegeben hat eine andere Person.
        Assert.DoesNotContain(audit, e => e.Kategorie == AuditKategorie.FreigabeMitZeuge);
    }

    [Fact]
    public async Task Zeugenbestaetigung_NachFremdfreigabe_WirdVerweigertMitAudit()
    {
        var dienst = _umgebung.KontrolleingriffService;
        _umgebung.AlsBenutzer(Instandhaltung1, Rolle.Instandhaltung);
        var anforderung = await dienst.AnfordernAsync(1, "Alleinbesetzung");
        await dienst.FreigabeMitZeugeAnfordernAsync(anforderung.Id, "Alleinbesetzung");
        _umgebung.AlsBenutzer(Instandhaltung2, Rolle.Instandhaltung);
        await dienst.FreigebenAsync(anforderung.Id);

        _umgebung.AlsBenutzer(Schichtleitung1, Rolle.Schichtleitung);
        var fehler = await Assert.ThrowsAsync<InvalidOperationException>(() => dienst.AlsZeugeBestaetigenAsync(anforderung.Id));

        Assert.Contains("bereits durch eine andere Person freigegeben", fehler.Message);
        var nachher = await _umgebung.StatusAsync(anforderung.Id);
        Assert.Equal(KontrolleingriffStatus.Freigegeben, nachher);
        var audit = await _umgebung.AuditEintraegeAsync();
        Assert.Contains(audit, e => e.Kategorie == AuditKategorie.ZugriffVerweigert
            && e.BenutzerKennung == Schichtleitung1.Kennung.Wert
            && e.Aktion == "Als Zeuge bestätigt");
    }

    private Func<Task> Als(IndustrieDashboard.Core.Models.Benutzer benutzer, Rolle rolle, Func<Task> aktion) => () =>
    {
        _umgebung.AlsBenutzer(benutzer, rolle);
        return aktion();
    };
}
