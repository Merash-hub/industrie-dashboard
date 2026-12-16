using IndustrieDashboard.Core.Enums;
using IndustrieDashboard.Core.Interfaces;
using IndustrieDashboard.Core.Models;

namespace IndustrieDashboard.Tests.Hilfen;

/// <summary>Maschinendatenquelle ohne Timer; Werte werden vom Test ausgelöst.</summary>
public sealed class FakeMaschinenDatenQuelle : IMaschinenDatenQuelle
{
    public event EventHandler<MaschinenwertAktualisiertEventArgs>? WertAktualisiert;

    public int AnzahlAbonnenten => WertAktualisiert?.GetInvocationList().Length ?? 0;

    public Task<IReadOnlyList<Maschine>> GetMaschinenAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Maschine>>(new List<Maschine> { new() { Id = 1, Name = "Testmaschine", Standort = "Halle 1" } });

    public void StartUeberwachung()
    {
    }

    public void StopUeberwachung()
    {
    }

    public void Ausloesen(double wert = 50) =>
        WertAktualisiert?.Invoke(this, new MaschinenwertAktualisiertEventArgs { MaschineId = 1, NeuerWert = wert, Status = MaschinenStatus.Laeuft });
}

/// <summary>Verlaufsdienst ohne Timer mit fester Momentaufnahme.</summary>
public sealed class FakeVerlaufsDienst : IVerlaufsDienst
{
    public IReadOnlyList<Anzeigepunkt> Momentaufnahme { get; set; } = new List<Anzeigepunkt> { new(DateTime.UtcNow, 42, 40, 44) };

    public event EventHandler? VerlaufAktualisiert;

    public int AnzahlAbonnenten => VerlaufAktualisiert?.GetInvocationList().Length ?? 0;

    public void StarteErfassung()
    {
    }

    public void StoppeErfassung()
    {
    }

    public void Ausloesen() => VerlaufAktualisiert?.Invoke(this, EventArgs.Empty);
}
