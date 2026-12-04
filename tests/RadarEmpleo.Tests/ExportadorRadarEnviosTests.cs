using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Tests;

/// <summary>
/// <c>radar\envios.md</c> de <see cref="ExportadorRadarMd"/> sobre SQLite en memoria y una carpeta temporal. El reloj del
/// arnés marca el 27/10/2026 a las 10:00 UTC (11:00 en Madrid). Datos inventados.
/// </summary>
public sealed class ExportadorRadarEnviosTests : ArnesSqliteTests, IDisposable
{
    private const string Cuenta = "ana@hotmail.example";
    private static readonly AdjuntoEnvio Cv = new(20, "CV_Ana.pdf", 120_000, new string('a', 64));
    private static readonly AdjuntoEnvio Carta = new(22, "Carta_Ana.pdf", 50_000, new string('b', 64));

    private static readonly string Cabecera = """
        # Envíos

        NO EDITAR: lo genera RadarEmpleo. `/empleo` lo pasa a `ofertas-enviadas.md`.

        Generado el 2026-10-27 11:00 (hora de Madrid).

        | Fecha | Empresa | Puesto | Canal | Para | Asunto | Adjuntos | Enlace |
        |---|---|---|---|---|---|---|---|

        """.ReplaceLineEndings("\n");

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"radar-envios-{Guid.NewGuid():N}");
    private readonly RutasCurriculum _rutas;
    private readonly ExportadorRadarMd _exportador;

    public ExportadorRadarEnviosTests()
    {
        Directory.CreateDirectory(_carpeta);
        _rutas = new RutasCurriculum(_carpeta);
        _exportador = new ExportadorRadarMd(Factory, _rutas, Reloj, NullLogger<ExportadorRadarMd>.Instance);
    }

    void IDisposable.Dispose()
    {
        if (Directory.Exists(_carpeta)) Directory.Delete(_carpeta, recursive: true);
        Dispose();
    }

    private async Task<string> ExportarAsync()
    {
        Assert.True(await _exportador.ExportarAsync());
        return await File.ReadAllTextAsync(_rutas.RadarEnvios!);
    }

    private static string[] Filas(string contenido) =>
        contenido.Split('\n').Where(l => l.StartsWith("| 20", StringComparison.Ordinal)).ToArray();

    /// <summary>
    /// Una candidatura con su preparación y un envío que se confirma en <paramref name="fechaUtc"/> y acaba en
    /// <paramref name="estado"/> por el camino del dominio.
    /// </summary>
    private async Task<int> SembrarAsync(EstadoEnvio estado, DateTime fechaUtc, string empresa = "Acme", string puesto = "Backend",
        string asunto = "Candidatura: Backend", string? enlace = null, params AdjuntoEnvio[] adjuntos)
    {
        await using var db = CreateContext();
        var candidatura = Candidatura.Nueva(new Empresa { Nombre = empresa, NombreNormalizado = Guid.NewGuid().ToString("N") },
            puesto, AhoraInicial.AddDays(-30), Origen.Manual);
        candidatura.Enlace = enlace;
        db.Candidaturas.Add(candidatura);
        await db.SaveChangesAsync();
        var preparacion = Preparacion.Nueva(candidatura.Id, "CVs/CV_Ana.docx", "NET", true, "Semana 1", AhoraInicial.AddDays(-30));
        db.Preparaciones.Add(preparacion);
        await db.SaveChangesAsync();

        var envio = Envio.Nuevo(candidatura.Id, preparacion.Id, Cuenta, "rrhh@acme.example", asunto, "Hola:\nAdjunto mi CV.",
            adjuntos.Length == 0 ? [Cv, Carta] : adjuntos, fechaUtc.AddMinutes(-5));
        if (estado == EstadoEnvio.Cancelada) envio.Cancelar(fechaUtc);
        else if (estado != EstadoEnvio.EsperaTuOk)
        {
            envio.EmpezarEnvio(Cuenta, fechaUtc);
            if (estado == EstadoEnvio.Enviada) envio.MarcarEnviada(fechaUtc);
            if (estado is EstadoEnvio.SinConfirmar or EstadoEnvio.Fallido) envio.DejarSinConfirmar("Sin respuesta", fechaUtc.AddMinutes(1));
            if (estado == EstadoEnvio.Fallido) envio.ConfirmarQueNoSalio(fechaUtc.AddMinutes(2));
        }
        Assert.Equal(estado, envio.Estado);
        db.Envios.Add(envio);
        await db.SaveChangesAsync();
        return envio.Id;
    }

    [Fact]
    public async Task Exportar_SinEnvios_SoloLaCabeceraConNoEditar()
    {
        Assert.Equal(Cabecera, await ExportarAsync());
    }

    [Fact]
    public async Task Exportar_EnviadaYSinConfirmar_EscribeExactamenteElFormatoEsperado()
    {
        // Julio es horario de verano (UTC+2) y enero de invierno (UTC+1).
        await SembrarAsync(EstadoEnvio.Enviada, new DateTime(2026, 7, 15, 8, 5, 0, DateTimeKind.Utc), "Globex", "Tester",
            "Candidatura: Tester", "https://ejemplo.com/2", Cv);
        await SembrarAsync(EstadoEnvio.SinConfirmar, new DateTime(2026, 1, 20, 8, 5, 0, DateTimeKind.Utc));

        var esperado = Cabecera + """
            | 2026-07-15 10:05 | Globex | Tester | Correo | rrhh@acme.example | Candidatura: Tester | CV_Ana.pdf | https://ejemplo.com/2 |
            | 2026-01-20 09:05 (sin confirmar) | Acme | Backend | Correo | rrhh@acme.example | Candidatura: Backend | CV_Ana.pdf, Carta_Ana.pdf | — |

            """;
        Assert.Equal(esperado.ReplaceLineEndings("\n"), await ExportarAsync());
    }

    [Fact]
    public async Task Exportar_DelMasRecienteAlMasAntiguo_YConLaMismaHoraPorOrdenDeAlta()
    {
        var hora = new DateTime(2026, 10, 1, 8, 0, 0, DateTimeKind.Utc);
        await SembrarAsync(EstadoEnvio.Enviada, hora.AddDays(-3), "Vieja");
        await SembrarAsync(EstadoEnvio.Enviada, hora, "Beta");
        await SembrarAsync(EstadoEnvio.SinConfirmar, hora.AddDays(2), "Nueva");
        await SembrarAsync(EstadoEnvio.Enviada, hora, "Alfa");

        var filas = Filas(await ExportarAsync());

        Assert.Equal(["Nueva", "Beta", "Alfa", "Vieja"], filas.Select(f => f.Split(" | ")[1]));
    }

    [Theory]
    // Cambio de hora de marzo: a las 01:00 UTC se pasa de las 02:00 (CET) a las 03:00 (CEST).
    [InlineData("2026-03-29T00:59:00Z", "2026-03-29 01:59")]
    [InlineData("2026-03-29T01:00:00Z", "2026-03-29 03:00")]
    // Cambio de octubre: las 02:30 se repiten (primero CEST, luego CET).
    [InlineData("2026-10-25T00:30:00Z", "2026-10-25 02:30")]
    [InlineData("2026-10-25T01:30:00Z", "2026-10-25 02:30")]
    // De madrugada en UTC ya es otro día en Madrid.
    [InlineData("2026-08-31T22:30:00Z", "2026-09-01 00:30")]
    [InlineData("2026-12-31T23:30:00Z", "2027-01-01 00:30")]
    public async Task Exportar_FechaEnHoraDeMadrid(string utc, string madrid)
    {
        var fecha = DateTime.Parse(utc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
        await SembrarAsync(EstadoEnvio.Enviada, fecha);

        Assert.StartsWith($"| {madrid} | Acme |", Assert.Single(Filas(await ExportarAsync())));
    }

    [Fact]
    public async Task Exportar_CaracteresRaros_UnaSolaFilaYSinRomperLaTabla()
    {
        await SembrarAsync(EstadoEnvio.Enviada, new DateTime(2026, 9, 1, 8, 0, 0, DateTimeKind.Utc),
            "Acme\r\nSoftware | S.L.", "Back\tend\u2028 .NET\n\n| C#", @"Candidatura | .NET \| C:\ 🚀 «ñ»", "https://ejemplo.com/a|b",
            Cv with { Nombre = "CV Ana, 2026 ñ.pdf" });

        var contenido = await ExportarAsync();

        var esperado = Cabecera + """
            | 2026-09-01 10:00 | Acme Software \| S.L. | Back end .NET \| C# | Correo | rrhh@acme.example | Candidatura \| .NET \\\| C:\\ 🚀 «ñ» | CV Ana, 2026 ñ.pdf | https://ejemplo.com/a\|b |

            """;
        Assert.Equal(esperado.ReplaceLineEndings("\n"), contenido);
        // Cada fila de la tabla tiene sus 9 barras sin escapar: ni una más ni una menos.
        var fila = Assert.Single(Filas(contenido));
        Assert.Equal(9, Regex.Matches(fila.Replace(@"\\", ""), @"(?<!\\)\|").Count);
    }

    [Theory]
    [InlineData(EstadoEnvio.EsperaTuOk)]
    [InlineData(EstadoEnvio.Enviando)]
    [InlineData(EstadoEnvio.Cancelada)]
    [InlineData(EstadoEnvio.Fallido)]
    public async Task Exportar_LosQueNoHanSalido_NoAparecen(EstadoEnvio estado)
    {
        await SembrarAsync(estado, new DateTime(2026, 9, 1, 8, 0, 0, DateTimeKind.Utc), "Oculta");
        await SembrarAsync(EstadoEnvio.Enviada, new DateTime(2026, 9, 2, 8, 0, 0, DateTimeKind.Utc), "Visible");

        var contenido = await ExportarAsync();

        Assert.Equal("Visible", Assert.Single(Filas(contenido)).Split(" | ")[1]);
        Assert.DoesNotContain("Oculta", contenido);
    }

    [Fact]
    public async Task Exportar_NuncaAbreOfertasEnviadas_NiLoCambia()
    {
        await SembrarAsync(EstadoEnvio.Enviada, new DateTime(2026, 9, 2, 8, 0, 0, DateTimeKind.Utc));
        var registro = _rutas.Registro!;
        await File.WriteAllTextAsync(registro, "# Ofertas enviadas\n\n| Fecha | Empresa |\n|---|---|\n| 2026-09-01 | Acme |\n");
        var hashAntes = SHA256.HashData(await File.ReadAllBytesAsync(registro));
        var fechaAntes = File.GetLastWriteTimeUtc(registro);

        // Bloqueado para todos mientras se exporta: si la app lo abriera, ni para leer, la exportación fallaría.
        await using (var bloqueo = new FileStream(registro, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal(Cabecera.Length, (await ExportarAsync()).IndexOf("| 2026-09-02 10:00 | Acme |", StringComparison.Ordinal));

        Assert.Equal(hashAntes, SHA256.HashData(await File.ReadAllBytesAsync(registro)));
        Assert.Equal(fechaAntes, File.GetLastWriteTimeUtc(registro));
    }
}
