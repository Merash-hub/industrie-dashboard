namespace IndustrieDashboard.Tests.Hilfen;

/// <summary>Uhr für Tests: Zeit läuft nur, wenn der Test sie weiterstellt (keine festen Wartezeiten).</summary>
public sealed class SteuerbareUhr : TimeProvider
{
    private DateTimeOffset _jetzt = new(2026, 12, 16, 8, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _jetzt;

    public void Weiter(TimeSpan dauer) => _jetzt += dauer;
}
