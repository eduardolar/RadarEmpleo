using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Tests;

/// <summary>La solicitud por un portal (F10a): crearla, «Ya la he enviado» y cerrarla al marcar Enviada a mano (D7).</summary>
public sealed partial class EnviosServiceTests
{
    private const string EnlaceOferta = "https://www.linkedin.com/jobs/view/4000000001";
    private static readonly CrearEnvioRequest PorLinkedIn = new(CanalEnvio.LinkedIn);

    /// <summary>Una candidatura preparada (<see cref="PreparadaAsync"/>) con el enlace de su oferta.</summary>
    private async Task<Preparada> PreparadaConEnlaceAsync()
    {
        var p = await PreparadaAsync();
        await using var db = CreateContext();
        (await db.Candidaturas.SingleAsync(c => c.Id == p.CandidaturaId)).Enlace = EnlaceOferta;
        await db.SaveChangesAsync();
        return p;
    }

    [Fact]
    public async Task CrearPorLinkedIn_QuedaLoTerminasTuConElEnlaceYLosPdfSinAsuntoNiCuenta()
    {
        var p = await PreparadaConEnlaceAsync();

        var dto = (await Servicio().CrearAsync(p.CandidaturaId, PorLinkedIn, TestContext.Current.CancellationToken))!;

        Assert.Equal((EstadoEnvio.LoTerminasTu, CanalEnvio.LinkedIn, EnlaceOferta, "", "", (string?)null),
            (dto.Estado, dto.Canal, dto.Para, dto.Asunto, dto.Cuerpo, dto.CuentaRemitente));
        Assert.Equal([p.CvId, p.CartaId!.Value], dto.Adjuntos.Select(a => a.DocumentoId));
        Assert.Equal((false, false, true, true), (dto.PuedeEditar, dto.PuedeConfirmar, dto.PuedeCancelar, dto.PuedeDecirQueLaEnviaste));
        var envio = Assert.Single(await EnviosAsync());
        Assert.Equal(envio.CalcularResumen(envio.LeerAdjuntos()), dto.HashResumen);
    }

    [Fact]
    public async Task CrearPorLinkedIn_ConUnoAbierto_409EnvioActivoConElMensajeDelPortal()
    {
        var p = await PreparadaConEnlaceAsync();
        var primero = (await Servicio().CrearAsync(p.CandidaturaId, PorLinkedIn, TestContext.Current.CancellationToken))!;

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken));

        Es409(error, CodigosEnvio.Activo, ReglasEnvio.MensajeActivoPortal);
        Assert.Equal(primero.Id, error.Extensiones!["envioActivoId"]);
        Assert.Single(await EnviosAsync());
    }

    [Fact]
    public async Task YaLaHeEnviado_DejaEnviadaConSeguimientoNotaYRadar_YElDobleClicNoCambiaNada()
    {
        var p = await PreparadaConEnlaceAsync();
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorLinkedIn, TestContext.Current.CancellationToken))!;
        var exportados = Exportador.Llamadas;

        var dto = (await Servicio().YaLaHeEnviadoAsync(creado.Id, new YaLaHeEnviadoRequest(creado.HashResumen, "  Solicitud\nenviada  "), TestContext.Current.CancellationToken))!;

        Assert.Equal((EstadoEnvio.Enviada, "Solicitud enviada", (DateTime?)AhoraInicial, false),
            (dto.Estado, dto.TextoConfirmacion, dto.FechaEnvio, dto.PuedeDecirQueLaEnviaste));
        var candidatura = await CandidaturaAsync(p.CandidaturaId);
        var cambio = candidatura.Historial.OrderBy(h => h.Id).Last();
        Assert.Equal((EstadoCandidatura.Enviada, (DateTime?)AhoraInicial, Origen.Manual, EnviosService.ComentarioPortal(CanalEnvio.LinkedIn)),
            (candidatura.Estado, candidatura.FechaEnvio, cambio.Origen, cambio.Comentario));
        Assert.Equal(ReglasEstado.FechaSeguimiento(AhoraInicial, AhoraInicial), Assert.Single(candidatura.Recordatorios).FechaHora);
        var nota = Assert.Single(candidatura.Notas);
        Assert.Equal($"Enviada por LinkedIn (la enviaste tú desde RadarEmpleo).\nConfirmación: Solicitud enviada\nEnlace: {EnlaceOferta}\n" +
                     $"Adjuntos: CV_Ana_Ejemplo_NET_Inditec_{p.CandidaturaId}.pdf, Carta_Presentacion_Ana_Ejemplo_Inditec_{p.CandidaturaId}.pdf",
            nota.Texto);
        Assert.Equal(exportados + 1, Exportador.Llamadas);

        // Doble clic: el mismo resumen da cómo está, sin otra nota ni otro radar.
        var otra = (await Servicio().YaLaHeEnviadoAsync(creado.Id, new YaLaHeEnviadoRequest(creado.HashResumen, "otro texto"), TestContext.Current.CancellationToken))!;
        Assert.Equal((EstadoEnvio.Enviada, "Solicitud enviada"), (otra.Estado, otra.TextoConfirmacion));
        Assert.Single((await CandidaturaAsync(p.CandidaturaId)).Notas);
        Assert.Equal(exportados + 1, Exportador.Llamadas);
    }

    [Fact]
    public async Task YaLaHeEnviado_SinTexto_DiceQueLaEnviasteTu()
    {
        var p = await PreparadaConEnlaceAsync();
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorLinkedIn, TestContext.Current.CancellationToken))!;

        var dto = (await Servicio().YaLaHeEnviadoAsync(creado.Id, new YaLaHeEnviadoRequest(creado.HashResumen), TestContext.Current.CancellationToken))!;

        Assert.Equal("La enviaste tú por LinkedIn.", dto.TextoConfirmacion);
    }

    [Fact]
    public async Task YaLaHeEnviado_ConOtroResumen_409SinTocarNada()
    {
        var p = await PreparadaConEnlaceAsync();
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorLinkedIn, TestContext.Current.CancellationToken))!;

        Es409(await Assert.ThrowsAsync<ReglaNegocioException>(() =>
                Servicio().YaLaHeEnviadoAsync(creado.Id, new YaLaHeEnviadoRequest(new string('a', 64)), TestContext.Current.CancellationToken)),
            CodigosEnvio.ResumenCambiado, EnviosService.MensajeResumenCambiadoPortal);
        Assert.Equal(EstadoEnvio.LoTerminasTu, Assert.Single(await EnviosAsync()).Estado);
        Assert.Equal(EstadoCandidatura.Preparada, (await CandidaturaAsync(p.CandidaturaId)).Estado);
    }

    [Fact]
    public async Task ConElCvCambiado_LaHojaLoAvisaPrimeroYYaLaHeEnviadoLoApuntaEnLaNota()
    {
        var p = await PreparadaConEnlaceAsync();
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorLinkedIn, TestContext.Current.CancellationToken))!;
        Assert.DoesNotContain(EnviosService.AvisoCvCambiado, (await Servicio().HojaAsync(creado.Id, TestContext.Current.CancellationToken))!.Avisos);
        Escribir($"{CarpetaSemana}/CV_Ana_Ejemplo_NET_Inditec_{p.CandidaturaId}.pdf", Pdf("otro cv"));

        var hoja = (await Servicio().HojaAsync(creado.Id, TestContext.Current.CancellationToken))!;
        Assert.Equal(EnviosService.AvisoCvCambiado, hoja.Avisos[0]);
        Assert.DoesNotContain(EnviosService.AvisoCartaCambiada, hoja.Avisos);

        var dto = (await Servicio().YaLaHeEnviadoAsync(creado.Id, new YaLaHeEnviadoRequest(hoja.HashResumen), TestContext.Current.CancellationToken))!;
        Assert.Equal(EstadoEnvio.Enviada, dto.Estado);
        var candidatura = await CandidaturaAsync(p.CandidaturaId);
        Assert.Equal(EstadoCandidatura.Enviada, candidatura.Estado);
        Assert.EndsWith("\n" + EnviosService.NotaPdfCambiado, Assert.Single(candidatura.Notas).Texto);
    }

    [Fact]
    public async Task ConLaCartaCambiada_LaHojaAvisaDeLaCarta()
    {
        var p = await PreparadaConEnlaceAsync();
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorLinkedIn, TestContext.Current.CancellationToken))!;
        Escribir($"{CarpetaSemana}/Carta_Presentacion_Ana_Ejemplo_Inditec_{p.CandidaturaId}.pdf", Pdf("otra carta"));

        Assert.Equal(EnviosService.AvisoCartaCambiada, (await Servicio().HojaAsync(creado.Id, TestContext.Current.CancellationToken))!.Avisos[0]);
    }

    [Fact]
    public async Task YaLaHeEnviado_DeUnCorreo_409NoConfirmable()
    {
        var p = await PreparadaAsync();
        var borrador = (await Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;

        Es409(await Assert.ThrowsAsync<ReglaNegocioException>(() =>
                Servicio().YaLaHeEnviadoAsync(borrador.Id, new YaLaHeEnviadoRequest(borrador.HashResumen), TestContext.Current.CancellationToken)),
            CodigosEnvio.NoConfirmable, Envio.MensajeNoPendientePortal);
    }

    [Fact]
    public async Task Hoja_ConElEnlaceLosPdfYElAvisoDeLaCartaSinWord_YDeUnCorreo409()
    {
        var p = await PreparadaConEnlaceAsync();
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorLinkedIn, TestContext.Current.CancellationToken))!;

        var hoja = (await Servicio().HojaAsync(creado.Id, TestContext.Current.CancellationToken))!;

        Assert.Equal((creado.Id, CanalEnvio.LinkedIn, EnlaceOferta, (string?)null), (hoja.EnvioId, hoja.Canal, hoja.Enlace, hoja.TextoCarta));
        Assert.Equal([p.CvId, p.CartaId!.Value], hoja.Adjuntos.Select(a => a.DocumentoId));
        Assert.Equal([EnviosService.AvisoSinTextoCarta], hoja.Avisos);
        // Sin perfil en la carpeta, sin respuestas: la hoja sale igual
        Assert.Empty(hoja.RespuestasHabituales);
        Assert.Null(await Servicio().HojaAsync(999, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Hoja_ConLasRespuestasHabitualesDelPerfil()
    {
        var p = await PreparadaConEnlaceAsync();
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorLinkedIn, TestContext.Current.CancellationToken))!;
        await File.WriteAllTextAsync(Path.Combine(_carpeta, RutasCurriculum.ArchivoPerfil),
            "# Perfil de ejemplo\n\n## Puestos\n\n- Backend .NET\n\n## Respuestas habituales de formularios\n\n" +
            "- **¿Disponibilidad?**: Inmediata.\n- **¿Carnet de conducir?**: Sí, B.\n", TestContext.Current.CancellationToken);

        var hoja = (await Servicio().HojaAsync(creado.Id, TestContext.Current.CancellationToken))!;

        Assert.Equal([new RespuestaHojaDto("¿Disponibilidad?", "Inmediata."), new RespuestaHojaDto("¿Carnet de conducir?", "Sí, B.")],
            hoja.RespuestasHabituales);
    }

    [Fact]
    public async Task MarcarEnviadaAMano_ConLaHojaAbierta_LaCierraComoEnviada()
    {
        var p = await PreparadaConEnlaceAsync();
        await Servicio().CrearAsync(p.CandidaturaId, PorLinkedIn, TestContext.Current.CancellationToken);

        var detalle = (await new CandidaturasService(Factory, Reloj, Exportador)
            .CambiarEstadoAsync(p.CandidaturaId, new CambiarEstadoRequest(EstadoCandidatura.Enviada)))!;

        Assert.Equal(EstadoCandidatura.Enviada, detalle.Estado);
        var envio = Assert.Single(await EnviosAsync());
        Assert.Equal((EstadoEnvio.Enviada, "La enviaste tú por LinkedIn.", (DateTime?)AhoraInicial),
            (envio.Estado, envio.TextoConfirmacion, envio.FechaEnvio));
    }

    [Fact]
    public async Task CrearPorLinkedIn_ConLaOfertaCerradaSegunElUltimoAnalisis_409YConUsarIgualmenteSeCrea()
    {
        var p = await PreparadaConEnlaceAsync();
        await using (var db = CreateContext())
        {
            var analisis = EjecucionAgente.Nueva(TareaAgente.AnalizarEncaje, "{}", 0.5m, 300, null, AhoraInicial, p.CandidaturaId);
            analisis.Empezar(AhoraInicial, null, null);
            analisis.Terminar(AhoraInicial, 0m, 0, null, "Cerrada.", """{"estadoOferta":"Cerrada","motivoOferta":"404","ofertaLeida":false}""", null, null);
            db.EjecucionesAgente.Add(analisis);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        Es409(await Assert.ThrowsAsync<ReglaNegocioException>(() => Servicio().CrearAsync(p.CandidaturaId, PorLinkedIn, TestContext.Current.CancellationToken)),
            CodigosPreparacion.OfertaCerrada, EnviosService.MensajeOfertaCerrada);
        Assert.Empty(await EnviosAsync());

        var dto = (await Servicio().CrearAsync(p.CandidaturaId, PorLinkedIn with { UsarIgualmente = true }, TestContext.Current.CancellationToken))!;

        Assert.Equal(EstadoEnvio.LoTerminasTu, dto.Estado);
        Assert.Equal([EnviosService.AvisoOfertaCerrada, EnviosService.AvisoSinTextoCarta], (await Servicio().HojaAsync(dto.Id, TestContext.Current.CancellationToken))!.Avisos);
    }

    [Fact]
    public async Task Hoja_ConLaCartaEnWord_DaSuTextoSinFormatoNiLoOculto()
    {
        var p = await PreparadaConEnlaceAsync();
        using var docx = DocxDePrueba.Crear(
            DocxDePrueba.P(DocxDePrueba.R("Estimado equipo de Inditec:")) +
            DocxDePrueba.P(DocxDePrueba.R("Me "), DocxDePrueba.R("interesa", "<w:b/>"), DocxDePrueba.R(" el puesto."),
                DocxDePrueba.R(" Texto escondido", "<w:vanish/>")) +
            DocxDePrueba.P(DocxDePrueba.R("Un saludo.")));
        Escribir($"{CarpetaSemana}/Carta_Presentacion_Ana_Ejemplo_Inditec_{p.CandidaturaId}.docx", docx.ToArray());
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorLinkedIn, TestContext.Current.CancellationToken))!;

        var hoja = (await Servicio().HojaAsync(creado.Id, TestContext.Current.CancellationToken))!;

        Assert.Equal("Estimado equipo de Inditec:\n\nMe interesa el puesto.\n\nUn saludo.", hoja.TextoCarta);
        Assert.Empty(hoja.Avisos);
    }

    [Theory]
    [InlineData("Hola\U000E0049\U000E0047\U000E004E​‮ equipo­")] // «tag», ancho cero, RLO y guion blando
    [InlineData("Hola equipo⁦")] // un aislante de dirección suelto
    public async Task Hoja_ConLaCartaConCaracteresInvisibles_SinTextoYConSuAviso(string texto)
    {
        var p = await PreparadaConEnlaceAsync();
        using var docx = DocxDePrueba.Crear(DocxDePrueba.P(DocxDePrueba.R(texto)));
        Escribir($"{CarpetaSemana}/Carta_Presentacion_Ana_Ejemplo_Inditec_{p.CandidaturaId}.docx", docx.ToArray());
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorLinkedIn, TestContext.Current.CancellationToken))!;

        var hoja = (await Servicio().HojaAsync(creado.Id, TestContext.Current.CancellationToken))!;

        Assert.Null(hoja.TextoCarta);
        Assert.Equal([EnviosService.AvisoSinTextoCarta], hoja.Avisos);
    }

    [Fact]
    public async Task Hoja_ConLaCartaConUnEmojiCompuestoYUnTabulador_DaSuTexto()
    {
        var p = await PreparadaConEnlaceAsync();
        const string texto = "Hola equipo \U0001F469‍\U0001F4BB\tUn saludo ❤️";
        using var docx = DocxDePrueba.Crear(DocxDePrueba.P(DocxDePrueba.R(texto)));
        Escribir($"{CarpetaSemana}/Carta_Presentacion_Ana_Ejemplo_Inditec_{p.CandidaturaId}.docx", docx.ToArray());
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorLinkedIn, TestContext.Current.CancellationToken))!;

        var hoja = (await Servicio().HojaAsync(creado.Id, TestContext.Current.CancellationToken))!;

        Assert.Equal(texto, hoja.TextoCarta);
        Assert.Empty(hoja.Avisos);
    }

    [Fact]
    public async Task Hoja_ConLaCartaEnUnWordQueApuntaAUnaParteQueNoExiste_SinTextoYConSuAviso()
    {
        var p = await PreparadaConEnlaceAsync();
        using var docx = LectorDocxSeguridadTests.ConRelacionAUnaParteQueNoExiste();
        Escribir($"{CarpetaSemana}/Carta_Presentacion_Ana_Ejemplo_Inditec_{p.CandidaturaId}.docx", docx.ToArray());
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorLinkedIn, TestContext.Current.CancellationToken))!;

        var hoja = (await Servicio().HojaAsync(creado.Id, TestContext.Current.CancellationToken))!;

        Assert.Null(hoja.TextoCarta);
        Assert.Equal([EnviosService.AvisoSinTextoCarta], hoja.Avisos);
    }

    [Fact]
    public async Task Hoja_DeUnCorreo_409()
    {
        var p = await PreparadaAsync();
        var borrador = (await Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => Servicio().HojaAsync(borrador.Id, TestContext.Current.CancellationToken));

        Es409(error, CodigosEnvio.NoEsPortal, EnviosService.MensajeSinHoja);
    }

    [Fact]
    public void TextoPlano_PegaLosTramosDeCadaParrafoConSusBordesYSaltaLosVacios()
    {
        var lectura = new LecturaDocx(
        [
            new Tramo("p1.t1", "Hola", false, Despues: " "), new Tramo("p1.t2", "mundo", false),
            new Tramo("p2.t1", "", true, Antes: "  "),
            new Tramo("p3.t1", "Adiós", false, Antes: "\t")
        ], [], null);

        Assert.Equal("Hola mundo\n\nAdiós", lectura.TextoPlano());
    }

    [Fact]
    public async Task DeshacerHastaEnviada_ConLaHojaAbierta_LaCierraComoEnviada()
    {
        var p = await PreparadaConEnlaceAsync();
        await Servicio().CrearAsync(p.CandidaturaId, PorLinkedIn, TestContext.Current.CancellationToken);
        // Datos de antes de la regla: la candidatura llegó a Enviada con la solicitud aún pendiente.
        await using (var db = CreateContext())
        {
            var enviada = await db.Candidaturas.Include(c => c.Recordatorios).Include(c => c.Historial).SingleAsync(c => c.Id == p.CandidaturaId, cancellationToken: TestContext.Current.CancellationToken);
            enviada.CambiarEstado(EstadoCandidatura.Enviada, AhoraInicial, Origen.Manual);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        var candidaturas = new CandidaturasService(Factory, Reloj, Exportador);
        var entrevista = (await candidaturas.CambiarEstadoAsync(p.CandidaturaId, new CambiarEstadoRequest(EstadoCandidatura.Entrevista)))!;

        var detalle = (await candidaturas.DeshacerCambioEstadoAsync(p.CandidaturaId,
            new DeshacerCambioEstadoRequest(entrevista.Historial.MaxBy(h => h.Id)!.Id)))!;

        Assert.Equal(EstadoCandidatura.Enviada, detalle.Estado);
        var envio = Assert.Single(await EnviosAsync());
        Assert.Equal((EstadoEnvio.Enviada, "La enviaste tú por LinkedIn."), (envio.Estado, envio.TextoConfirmacion));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeshacerLaEnviada_QueCerroLaSolicitud_409YaEnviadaSinTocarNada(bool porYaLaHeEnviado)
    {
        var p = await PreparadaConEnlaceAsync();
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorLinkedIn, TestContext.Current.CancellationToken))!;
        var candidaturas = new CandidaturasService(Factory, Reloj, Exportador);
        if (porYaLaHeEnviado) await Servicio().YaLaHeEnviadoAsync(creado.Id, new YaLaHeEnviadoRequest(creado.HashResumen), TestContext.Current.CancellationToken);
        else await candidaturas.CambiarEstadoAsync(p.CandidaturaId, new CambiarEstadoRequest(EstadoCandidatura.Enviada));
        var antes = await CandidaturaAsync(p.CandidaturaId);
        var cambioId = antes.Historial.MaxBy(h => h.Id)!.Id;

        Es409(await Assert.ThrowsAsync<ReglaNegocioException>(() =>
                candidaturas.DeshacerCambioEstadoAsync(p.CandidaturaId, new DeshacerCambioEstadoRequest(cambioId))),
            CodigosEnvio.YaEnviada, ReglasEnvio.MensajePortalYaEnviada);

        var despues = await CandidaturaAsync(p.CandidaturaId);
        Assert.Equal((EstadoCandidatura.Enviada, antes.Historial.Count, 1), (despues.Estado, despues.Historial.Count, despues.Recordatorios.Count));
        Assert.Equal(EstadoEnvio.Enviada, Assert.Single(await EnviosAsync()).Estado);
    }

    [Fact]
    public async Task Canales_PrevistoSugeridoYPermitidos_YOtroCanal400SinCrearNada()
    {
        var p = await PreparadaConEnlaceAsync();

        var canales = (await Servicio().CanalesAsync(p.CandidaturaId, TestContext.Current.CancellationToken))!;

        Assert.Equal(((CanalEnvio?)CanalEnvio.Correo, CanalEnvio.LinkedIn), (canales.CanalPrevisto, canales.CanalSugerido));
        Assert.Equal([CanalEnvio.Correo, CanalEnvio.LinkedIn], canales.Permitidos);
        Assert.Null(await Servicio().CanalesAsync(999, TestContext.Current.CancellationToken));

        var error = await Assert.ThrowsAsync<ValidacionException>(() =>
            Servicio().CrearAsync(p.CandidaturaId, new CrearEnvioRequest(CanalEnvio.InfoJobs), TestContext.Current.CancellationToken));

        Assert.Equal((EnviosService.MensajeCanalNoPermitido, "canal"), (error.Message, error.Campo));
        Assert.Empty(await EnviosAsync());
    }
}
