using System.Globalization;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary><see cref="Fechas.InicioFiltroDesde"/>: el «desde» de las listas, con los cambios de hora de marzo y octubre.</summary>
public sealed class FechasTests
{
    [Theory]
    // Una fecha sola es la medianoche de Madrid: +1 en invierno, +2 en verano.
    [InlineData("2026-03-29T00:00:00", "2026-03-28T23:00:00Z")]
    [InlineData("2026-03-30T00:00:00", "2026-03-29T22:00:00Z")]
    [InlineData("2026-10-25T00:00:00", "2026-10-24T22:00:00Z")]
    [InlineData("2026-10-26T00:00:00", "2026-10-25T23:00:00Z")]
    // Con hora o con zona, como cualquier otra fecha de entrada.
    [InlineData("2026-10-26T08:30:00", "2026-10-26T08:30:00Z")]
    [InlineData("2026-10-26T00:00:00Z", "2026-10-26T00:00:00Z")]
    public void InicioFiltroDesde(string desde, string esperadoUtc)
    {
        // «Z» da una fecha UTC; sin ella, sin zona (Unspecified), como llega de la query.
        var fecha = DateTime.Parse(desde, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        var esperado = DateTime.Parse(esperadoUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

        var inicio = Fechas.InicioFiltroDesde(fecha);

        Assert.Equal((esperado, DateTimeKind.Utc), (inicio, inicio.Kind));
    }
}
