using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary>La fecha de hoy en la carta (<see cref="FechaCarta"/>).</summary>
public class FechaCartaTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 4);

    private static Tramo T(string id, string nucleo) => new(id, nucleo, ReglasTramo.EsFijo(nucleo), TipoDocumento.Carta);

    [Theory]
    [InlineData("Ciudad Real, 16 de octubre de 2026", "Ciudad Real, 4 de diciembre de 2026")]
    [InlineData("En Ciudad Inventada, a 1 de Marzo de 2025.", "En Ciudad Inventada, a 4 de diciembre de 2026.")]
    [InlineData("16 de octubre de 2026", "4 de diciembre de 2026")]
    [InlineData("Villa Inventada,  30 de setiembre de 2026", "Villa Inventada,  4 de diciembre de 2026")]
    [InlineData("Ciudad Real, 16 de octubre del 2026", "Ciudad Real, 4 de diciembre de 2026")]
    [InlineData("Ciudad Real, 4 de diciembre de 2026", "Ciudad Real, 4 de diciembre de 2026")] // ya es la de hoy: se encuentra igual
    public void Actualizar_PoneHoyYRespetaElLugar(string partida, string esperado)
    {
        var tramos = new[] { T("p1.t1", "Estimado equipo:"), T("p2.t1", partida), T("p3.t1", "Ciudad Real, 2 de enero de 2020") };

        Assert.Equal(new CambioTramo("p2.t1", esperado), FechaCarta.Actualizar(tramos, [], Hoy));
    }

    [Theory]
    [InlineData("Trabajo allí desde el 1 de marzo de 2020")] // una frase que acaba en fecha, sin lugar con coma
    [InlineData("Ciudad Real, 16/10/2026")] // otro formato
    [InlineData("Ciudad Real, octubre de 2026")]
    [InlineData("Ciudad Real, 16 de octubre de 2026 y algo más")]
    public void Actualizar_SinFechaConEseFormato_NoTocaNada(string texto)
    {
        Assert.Null(FechaCarta.Actualizar([T("p1.t1", texto), T("p2.t1", "Me interesa el puesto.")], [], Hoy));
    }

    [Fact]
    public void Actualizar_SiYaLaCambiaOtroCambio_NoLaPisa()
    {
        Assert.Null(FechaCarta.Actualizar([T("p1.t1", "Ciudad Real, 16 de octubre de 2026")], [new CambioTramo("p1.t1", "Otra cosa")], Hoy));
    }

    [Theory]
    // Cambios de hora: el día es el de Madrid, no el de UTC.
    [InlineData("2026-03-28T22:59:00Z", "28 de marzo de 2026")] // 23:59 en Madrid (invierno, +1)
    [InlineData("2026-03-28T23:00:00Z", "29 de marzo de 2026")] // 00:00 del domingo del cambio
    [InlineData("2026-03-29T21:59:00Z", "29 de marzo de 2026")] // 23:59 en Madrid (verano, +2)
    [InlineData("2026-03-29T22:00:00Z", "30 de marzo de 2026")]
    [InlineData("2026-10-24T21:59:00Z", "24 de octubre de 2026")] // 23:59 en Madrid (verano, +2)
    [InlineData("2026-10-24T22:00:00Z", "25 de octubre de 2026")] // 00:00 del domingo del cambio
    [InlineData("2026-10-25T22:59:00Z", "25 de octubre de 2026")] // 23:59 en Madrid (invierno, +1)
    [InlineData("2026-10-25T23:00:00Z", "26 de octubre de 2026")]
    public void Texto_ConElDiaDeMadrid(string utc, string esperado)
    {
        var instante = DateTime.Parse(utc, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal);

        Assert.Equal(esperado, FechaCarta.Texto(ReglasRecordatorio.DiaMadrid(instante)));
    }
}
