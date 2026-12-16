using System.Globalization;
using System.Windows.Data;

namespace IndustrieDashboard.Modules.Kontrolleingriffe.Views;

/// <summary>
/// Zeitstempel werden in UTC gespeichert (SQLite liefert sie ohne Kennzeichnung
/// zurück); angezeigt wird Ortszeit, damit Karte und Audit-Trail dieselbe Uhrzeit zeigen.
/// </summary>
public sealed class UtcZuOrtszeitKonverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        DateTime { Kind: DateTimeKind.Local } lokal => lokal,
        DateTime zeit => DateTime.SpecifyKind(zeit, DateTimeKind.Utc).ToLocalTime(),
        _ => value
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
