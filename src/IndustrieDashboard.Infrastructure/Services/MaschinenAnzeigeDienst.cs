using IndustrieDashboard.Core.Enums;
using IndustrieDashboard.Core.Interfaces;
using IndustrieDashboard.Core.Models;

namespace IndustrieDashboard.Infrastructure.Services;

/// <summary>
/// Gesicherter Lesezugang der Module zu Maschinendaten und Live-Verlauf (siehe
/// <see cref="IMaschinenAnzeigeDienst"/>). Die Überwachung läuft unabhängig
/// davon anwendungsweit weiter; geprüft wird beim Lesen für die Anzeige.
/// Singleton: abonniert die Quellen einmal und gibt Ereignisse nur weiter,
/// wenn der aktuelle Benutzer die Berechtigung hat (bei jedem Takt neu
/// geprüft, damit ein Benutzerwechsel sofort wirkt).
/// </summary>
public sealed class MaschinenAnzeigeDienst : IMaschinenAnzeigeDienst, IDisposable
{
    private readonly IMaschinenDatenQuelle _maschinenDatenQuelle;
    private readonly IVerlaufsDienst _verlaufsDienst;
    private readonly IBenutzerKontext _benutzerKontext;
    private readonly LesezugriffPruefer _lesezugriffPruefer;

    public MaschinenAnzeigeDienst(
        IMaschinenDatenQuelle maschinenDatenQuelle,
        IVerlaufsDienst verlaufsDienst,
        IBenutzerKontext benutzerKontext,
        LesezugriffPruefer lesezugriffPruefer)
    {
        _maschinenDatenQuelle = maschinenDatenQuelle;
        _verlaufsDienst = verlaufsDienst;
        _benutzerKontext = benutzerKontext;
        _lesezugriffPruefer = lesezugriffPruefer;

        _maschinenDatenQuelle.WertAktualisiert += OnWertAktualisiert;
        _verlaufsDienst.VerlaufAktualisiert += OnVerlaufAktualisiert;
    }

    public event EventHandler<MaschinenwertAktualisiertEventArgs>? WertAktualisiert;

    public event EventHandler? VerlaufAktualisiert;

    /// <summary>Nur für Diagnose und Tests.</summary>
    public int AnzahlAbonnenten =>
        (WertAktualisiert?.GetInvocationList().Length ?? 0) + (VerlaufAktualisiert?.GetInvocationList().Length ?? 0);

    public async Task<IReadOnlyList<Maschine>> GetMaschinenAsync(CancellationToken ct = default)
    {
        await _lesezugriffPruefer.PruefeAsync("Maschinendaten", ct, Berechtigung.MaschinenAnsehen);
        return await _maschinenDatenQuelle.GetMaschinenAsync(ct);
    }

    public async Task<IReadOnlyList<Anzeigepunkt>> GetAuslastungsVerlaufAsync(CancellationToken ct = default)
    {
        await _lesezugriffPruefer.PruefeAsync("Maschinendaten", ct, Berechtigung.MaschinenAnsehen);
        return _verlaufsDienst.Momentaufnahme;
    }

    private void OnWertAktualisiert(object? sender, MaschinenwertAktualisiertEventArgs e)
    {
        if (_benutzerKontext.HatBerechtigung(Berechtigung.MaschinenAnsehen))
        {
            WertAktualisiert?.Invoke(this, e);
        }
    }

    private void OnVerlaufAktualisiert(object? sender, EventArgs e)
    {
        if (_benutzerKontext.HatBerechtigung(Berechtigung.MaschinenAnsehen))
        {
            VerlaufAktualisiert?.Invoke(this, e);
        }
    }

    public void Dispose()
    {
        _maschinenDatenQuelle.WertAktualisiert -= OnWertAktualisiert;
        _verlaufsDienst.VerlaufAktualisiert -= OnVerlaufAktualisiert;
        WertAktualisiert = null;
        VerlaufAktualisiert = null;
    }
}
