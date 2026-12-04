using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Ofertas;

namespace RadarEmpleo.Tests;

/// <summary>
/// El texto de la oferta pegado en la ficha: <see cref="TextoOfertaPegado"/> (puro) y
/// <see cref="CandidaturasService.GuardarTextoOfertaAsync"/> sobre SQLite en memoria. Datos inventados.
/// </summary>
public class TextoOfertaPegadoTests : ArnesSqliteTests
{
    private readonly CandidaturasService _candidaturas;

    public TextoOfertaPegadoTests() => _candidaturas = new CandidaturasService(Factory, Reloj, Exportador);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \r\n\t ")]
    [InlineData("​​")]
    public void Normalizar_SinTexto_DaNull(string? texto)
    {
        Assert.Null(TextoOfertaPegado.Normalizar(texto));
    }

    [Fact]
    public void Normalizar_QuitaInvisiblesYEspaciosDeSobraYDejaComoMuchoUnaLineaEnBlanco()
    {
        const string Pegado = "  Analista​ de   datos\r\n\r\n\r\n\r\n- SQL ‮avanzado\t\r\n- Inglés B2  ";

        Assert.Equal("Analista de datos\n\n- SQL avanzado\n- Inglés B2", TextoOfertaPegado.Normalizar(Pegado));
    }

    [Fact]
    public void Normalizar_HastaElTopeYaLimpio_LoDejaEntero()
    {
        var justo = new string('a', Candidatura.LargoTextoOferta);

        Assert.Equal(justo, TextoOfertaPegado.Normalizar(justo));
        // Pasa del tope solo por los espacios que se quitan: cabe.
        Assert.Equal(justo, TextoOfertaPegado.Normalizar($"   \n\n\n{justo}\n\n   "));
    }

    [Fact]
    public void Normalizar_YaLimpioPasaDelTope_NoSeRecortaYDa400ConElCampo()
    {
        var error = Assert.Throws<ValidacionException>(() => TextoOfertaPegado.Normalizar(new string('a', Candidatura.LargoTextoOferta + 1)));

        Assert.Equal(("El texto es demasiado largo: pega solo el anuncio, sin el resto de la página (máximo 20 000 caracteres).", "textoOferta"),
            (error.Message, error.Campo));
    }

    private Task<CandidaturaDetalleDto> CrearAsync() =>
        _candidaturas.CrearAsync(new GuardarCandidaturaRequest("Acme Software S.L.", "Desarrollador .NET", Enlace: "https://www.linkedin.com/jobs/view/1000000001"));

    [Fact]
    public async Task Guardar_ConLaVersionLeida_LoGuardaNormalizadoYCambiaLaVersionSinTocarLoDemasNiElRadar()
    {
        var creada = await CrearAsync();
        var llamadas = Exportador.Llamadas;
        Reloj.Avanzar(TimeSpan.FromMinutes(5));

        var ficha = await _candidaturas.GuardarTextoOfertaAsync(creada.Id, new GuardarTextoOfertaRequest("  Buscamos SQL.\r\n\r\n\r\nHíbrido.  ", creada.FechaUltimoCambio));

        Assert.Equal(("Buscamos SQL.\n\nHíbrido.", Reloj.AhoraUtc), (ficha!.TextoOferta, ficha.FechaUltimoCambio));
        Assert.Equal(creada with { TextoOferta = ficha.TextoOferta, FechaUltimoCambio = Reloj.AhoraUtc, Historial = ficha.Historial,
            EstadosPosibles = ficha.EstadosPosibles, Notas = ficha.Notas, Recordatorios = ficha.Recordatorios, Documentos = ficha.Documentos }, ficha);
        Assert.Equal(creada.Historial, ficha.Historial);
        Assert.Equal(creada.FechaEstado, ficha.FechaEstado);
        Assert.Equal("Buscamos SQL.\n\nHíbrido.", (await _candidaturas.ObtenerAsync(creada.Id))!.TextoOferta);
        Assert.Equal(llamadas, Exportador.Llamadas);
    }

    [Fact]
    public async Task Guardar_Vacio_LoBorra()
    {
        var creada = await CrearAsync();
        var conTexto = await _candidaturas.GuardarTextoOfertaAsync(creada.Id, new GuardarTextoOfertaRequest("Buscamos SQL.", creada.FechaUltimoCambio));

        var ficha = await _candidaturas.GuardarTextoOfertaAsync(creada.Id, new GuardarTextoOfertaRequest("   ", conTexto!.FechaUltimoCambio));

        Assert.Null(ficha!.TextoOferta);
        Assert.Null((await _candidaturas.ObtenerAsync(creada.Id))!.TextoOferta);
    }

    [Fact]
    public async Task Guardar_ConUnaVersionVieja_Da409YNoGuardaNada()
    {
        var creada = await CrearAsync();
        Reloj.Avanzar(TimeSpan.FromMinutes(1));
        var editada = await _candidaturas.EditarAsync(creada.Id, new GuardarCandidaturaRequest("Acme Software S.L.", "Backend", FechaUltimoCambioLeida: creada.FechaUltimoCambio));

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() =>
            _candidaturas.GuardarTextoOfertaAsync(creada.Id, new GuardarTextoOfertaRequest("Buscamos SQL.", creada.FechaUltimoCambio)));

        Assert.Equal(CandidaturasService.MensajeCambiadaEnOtraPestana, error.Message);
        var ficha = (await _candidaturas.ObtenerAsync(creada.Id))!;
        Assert.Equal(((string?)null, editada!.FechaUltimoCambio), (ficha.TextoOferta, ficha.FechaUltimoCambio));
    }

    [Fact]
    public async Task Guardar_UnaCandidaturaQueNoExiste_DaNull()
    {
        Assert.Null(await _candidaturas.GuardarTextoOfertaAsync(999, new GuardarTextoOfertaRequest("Buscamos SQL.", Reloj.AhoraUtc)));
    }

    [Theory]
    [InlineData("https://www.linkedin.com/jobs/view/1000000001")]
    [InlineData("http://www.linkedin.com/jobs/view/1000000001/")]
    [InlineData("www.LinkedIn.com/jobs/view/1000000001")]
    [InlineData("https://www.linkedin.com/jobs/collections/recommended/?currentJobId=1000000001")]
    [InlineData("https://es.linkedin.com/jobs/view/desarrollador-net-en-acme-1000000001/?trackingId=abc")]
    public async Task EditarLaFichaConElMismoEnlace_NoBorraElTextoPegado(string enlace)
    {
        var creada = await CrearAsync();
        var conTexto = await _candidaturas.GuardarTextoOfertaAsync(creada.Id, new GuardarTextoOfertaRequest("Buscamos SQL.", creada.FechaUltimoCambio));

        var editada = await _candidaturas.EditarAsync(creada.Id,
            new GuardarCandidaturaRequest("Acme Software S.L.", "Backend", Enlace: enlace, FechaUltimoCambioLeida: conTexto!.FechaUltimoCambio));

        Assert.Equal(("Backend", "Buscamos SQL."), (editada!.Puesto, editada.TextoOferta));
        Assert.Equal("Buscamos SQL.", (await _candidaturas.ObtenerAsync(creada.Id))!.TextoOferta);
    }

    [Theory]
    [InlineData("https://www.linkedin.com/jobs/view/1000000002")]
    [InlineData("https://www.linkedin.com/jobs/collections/recommended/?currentJobId=1000000002")]
    [InlineData("https://www.linkedin.com/jobs/collections/recommended/")]
    [InlineData("https://empleo.ejemplo.es/ofertas/1")]
    [InlineData(null)]
    public async Task EditarLaFichaConOtroEnlace_BorraElTextoPegado(string? enlace)
    {
        var creada = await CrearAsync();
        var conTexto = await _candidaturas.GuardarTextoOfertaAsync(creada.Id, new GuardarTextoOfertaRequest("Buscamos SQL.", creada.FechaUltimoCambio));

        var editada = await _candidaturas.EditarAsync(creada.Id,
            new GuardarCandidaturaRequest("Acme Software S.L.", "Backend", Enlace: enlace, FechaUltimoCambioLeida: conTexto!.FechaUltimoCambio));

        Assert.Equal(("Backend", (string?)null), (editada!.Puesto, editada.TextoOferta));
        Assert.Null((await _candidaturas.ObtenerAsync(creada.Id))!.TextoOferta);
    }
}
