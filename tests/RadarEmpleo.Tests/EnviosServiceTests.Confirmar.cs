using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Correo;

namespace RadarEmpleo.Tests;

/// <summary>
/// Enviar el correo (<see cref="EnviosService.ConfirmarAsync"/>), decir si salió uno sin confirmar y lo que se recupera al
/// arrancar, con el <see cref="EnviadorCorreoFalso"/>: nunca sale nada a Graph.
/// </summary>
public sealed partial class EnviosServiceTests
{
    /// <summary>Un borrador con destino (la propia cuenta, como pide el modo prueba), listo para «Enviar correo».</summary>
    private async Task<(Preparada P, EnvioDto Borrador)> BorradorListoAsync(string para = Cuenta)
    {
        var p = await PreparadaAsync();
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorCorreo))!;
        var borrador = (await Servicio().EditarAsync(creado.Id,
            new EditarCorreoEnvioRequest(para, "Candidatura Backend .NET", "Hola:\nAdjunto mi CV y mi carta.", [p.CvId, p.CartaId!.Value],
                creado.HashResumen)))!;
        return (p, borrador);
    }

    private async Task<Candidatura> CandidaturaAsync(int id)
    {
        await using var db = CreateContext();
        return await db.Candidaturas.AsNoTracking().Include(c => c.Historial).Include(c => c.Recordatorios).Include(c => c.Notas)
            .SingleAsync(c => c.Id == id);
    }

    /// <summary>Un borrador que se ha intentado enviar y ha quedado sin confirmar (Outlook no contestó).</summary>
    private async Task<(Preparada P, EnvioDto Envio)> SinConfirmarAsync()
    {
        var (p, borrador) = await BorradorListoAsync();
        _enviador.Resultado = ResultadoEnvioCorreo.Desconocido("Outlook no ha contestado a tiempo.");
        var envio = (await Servicio().ConfirmarAsync(borrador.Id, borrador.HashResumen))!;
        Assert.Equal(EstadoEnvio.SinConfirmar, envio.Estado);
        _enviador.Resultado = ResultadoEnvioCorreo.Aceptado(202);
        return (p, envio);
    }

    /// <summary>Hace <paramref name="accion"/> con el contexto justo antes de cada guardado (puede cambiar la fila o fallar).</summary>
    private sealed class AlGuardar(Func<DbContext, Task> accion) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await accion(eventData.Context!);
            return result;
        }
    }

    private TestDbContextFactory FactoryAlGuardar(Func<DbContext, Task> accion) =>
        new(new DbContextOptionsBuilder<AppDbContext>(Options).AddInterceptors(new AlGuardar(accion)).Options);

    /// <summary>¿Este guardado anota el envío en la ficha (lleva una nota nueva)?</summary>
    private static bool AnotaEnLaFicha(DbContext db) => db.ChangeTracker.Entries<Nota>().Any(n => n.State == EntityState.Added);

    /// <summary>¿Este guardado deja el envío en <paramref name="estado"/>?</summary>
    private static bool DejaEnvioEn(DbContext db, EstadoEnvio estado) =>
        db.ChangeTracker.Entries<Envio>().Any(e => e.State == EntityState.Modified && e.Entity.Estado == estado);

    private async Task<ReglaNegocioException> NoSeEnviaAsync(EnvioDto borrador, string? hash = null)
    {
        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => Servicio().ConfirmarAsync(borrador.Id, hash ?? borrador.HashResumen));
        var guardado = Assert.Single(await EnviosAsync());
        Assert.Equal((EstadoEnvio.EsperaTuOk, borrador.HashResumen, (DateTime?)null), (guardado.Estado, guardado.HashResumen, guardado.ConfirmadoEn));
        Assert.Empty(_enviador.Mensajes);
        Assert.Equal(0, Exportador.Llamadas);
        return error;
    }

    // ---------------------------------------------------------------- aceptado

    [Fact]
    public async Task Confirmar_Aceptado_EnviadaConLaCandidaturaEnEnviadaElSeguimientoA7DiasLaNotaYElRadar()
    {
        var (p, borrador) = await BorradorListoAsync();
        Reloj.Avanzar(TimeSpan.FromMinutes(5));
        var ahora = AhoraInicial.AddMinutes(5);

        var dto = (await Servicio().ConfirmarAsync(borrador.Id, borrador.HashResumen.ToUpperInvariant(), TestContext.Current.CancellationToken))!;

        Assert.Equal((EstadoEnvio.Enviada, ahora, ahora, ahora, Envio.TextoAceptado, (string?)null, false),
            (dto.Estado, dto.FechaEstado, dto.ConfirmadoEn, dto.FechaEnvio, dto.TextoConfirmacion, dto.Error, dto.PuedeConfirmar));
        var mensaje = Assert.Single(_enviador.Mensajes);
        Assert.Equal((borrador.Id, Cuenta, "Candidatura Backend .NET", "Hola:\nAdjunto mi CV y mi carta."),
            (mensaje.EnvioId, mensaje.Para, mensaje.Asunto, mensaje.Cuerpo));
        Assert.Equal([($"CV_Ana_Ejemplo_NET_Inditec_{p.CandidaturaId}.pdf", Pdf("cv")), ($"Carta_Presentacion_Ana_Ejemplo_Inditec_{p.CandidaturaId}.pdf", Pdf("carta"))],
            mensaje.Adjuntos.Select(a => (a.Nombre, a.Contenido)));
        Assert.Equal([ConexionFija.Token], _enviador.Tokens);

        var candidatura = await CandidaturaAsync(p.CandidaturaId);
        Assert.Equal((EstadoCandidatura.Enviada, (DateTime?)ahora), (candidatura.Estado, candidatura.FechaEnvio));
        var cambio = candidatura.Historial.MaxBy(h => h.Id)!;
        Assert.Equal((EstadoCandidatura.Preparada, EstadoCandidatura.Enviada, Origen.Agente, EnviosService.ComentarioEnviada),
            (cambio.De, cambio.A, cambio.Origen, cambio.Comentario));
        // Martes 27/10 → martes 3/11 a las 09:00 de Madrid (ya en horario de invierno: 08:00 UTC).
        var seguimiento = Assert.Single(candidatura.Recordatorios);
        Assert.Equal((TipoRecordatorio.Seguimiento, new DateTime(2026, 11, 3, 8, 0, 0, DateTimeKind.Utc), false),
            (seguimiento.Tipo, seguimiento.FechaHora, seguimiento.Hecho));
        var nota = Assert.Single(candidatura.Notas);
        Assert.Equal(($"Correo enviado desde RadarEmpleo. Outlook aceptó el correo.\nPara: {Cuenta}\nAsunto: Candidatura Backend .NET\n" +
                      $"Adjuntos: CV_Ana_Ejemplo_NET_Inditec_{p.CandidaturaId}.pdf, Carta_Presentacion_Ana_Ejemplo_Inditec_{p.CandidaturaId}.pdf",
                      Origen.Agente, ahora), (nota.Texto, nota.Origen, nota.Fecha));
        Assert.Equal(1, Exportador.Llamadas);

        // El log dice el envío y su desenlace con el destino enmascarado; nunca el token, el cuerpo ni la dirección entera.
        Assert.Equal([$"Envío {borrador.Id}: enviando a a***@outlook.example con 2 adjuntos.",
            $"Envío {borrador.Id}: Outlook ha contestado Aceptado (HTTP 202, request-id (null)).", $"Envío {borrador.Id}: queda Enviada."], _log.Mensajes);
    }

    [Fact]
    public async Task Confirmar_SiLaCandidaturaSeMueveAEnviadaAManoMientrasSeEnvia_ElEnvioQuedaEnviadoConSuNotaYLaCandidaturaComoEstaba()
    {
        var (p, borrador) = await BorradorListoAsync();
        // Ya comprobado que estaba en Preparada, al releer los PDF (la API ya no deja hacerlo con el correo a medias, pero
        // otra copia de la app o una versión vieja sí).
        async Task MoverAMano()
        {
            await using var db = CreateContext();
            var aMano = await db.Candidaturas.Include(c => c.Recordatorios).SingleAsync(c => c.Id == p.CandidaturaId);
            aMano.CambiarEstado(EstadoCandidatura.Enviada, AhoraInicial, Origen.Manual);
            await db.SaveChangesAsync();
        }

        var dto = (await Servicio(FactoryAntesDeConsultar("FROM \"Documentos\"", MoverAMano)).ConfirmarAsync(borrador.Id, borrador.HashResumen, TestContext.Current.CancellationToken))!;

        Assert.Equal(EstadoEnvio.Enviada, dto.Estado);
        var candidatura = await CandidaturaAsync(p.CandidaturaId);
        Assert.Equal([Origen.Manual], candidatura.Historial.Where(h => h.A == EstadoCandidatura.Enviada).Select(h => h.Origen));
        Assert.Single(candidatura.Recordatorios);
        Assert.Single(candidatura.Notas);
    }

    [Fact]
    public async Task Confirmar_AceptadoSinPoderAnotarloEnLaFicha_ElEnvioQuedaEnviadoConUnAvisoParaAnotarloAManoYElLogLoDice()
    {
        var (p, borrador) = await BorradorListoAsync();
        var fallo = new DbUpdateException("fallo de prueba");
        var servicio = Servicio(FactoryAlGuardar(db => AnotaEnLaFicha(db) ? throw fallo : Task.CompletedTask));

        var dto = (await servicio.ConfirmarAsync(borrador.Id, borrador.HashResumen, TestContext.Current.CancellationToken))!;

        // El aviso queda guardado: también lo ve quien abre el envío después.
        const string aviso = "El correo salió, pero no se pudo anotar en la ficha. Si la candidatura aún no está como Enviada, márcala a mano.";
        Assert.Equal((EstadoEnvio.Enviada, Envio.TextoAceptado, aviso), (dto.Estado, dto.TextoConfirmacion, dto.Error));
        Assert.Equal(aviso, (await Servicio().ObtenerAsync(borrador.Id, TestContext.Current.CancellationToken))!.Error);
        var candidatura = await CandidaturaAsync(p.CandidaturaId);
        Assert.Equal(EstadoCandidatura.Preparada, candidatura.Estado);
        Assert.Empty(candidatura.Notas);
        Assert.Empty(candidatura.Recordatorios);
        Assert.Equal(1, Exportador.Llamadas);
        Assert.Equal([$"Envío {borrador.Id}: enviando a a***@outlook.example con 2 adjuntos.",
            $"Envío {borrador.Id}: Outlook ha contestado Aceptado (HTTP 202, request-id (null)).",
            $"Envío {borrador.Id}: Outlook lo aceptó, pero no se ha podido anotar en la ficha ({DatosEnLog.Fallo(fallo)}): se guarda solo el envío.",
            $"Envío {borrador.Id}: queda Enviada."], _log.Mensajes);
    }

    [Fact]
    public async Task Confirmar_AceptadoSinPoderGuardarloComoEnviado_QuedaSinConfirmarDiciendoQueOutlookLoAcepto()
    {
        var (p, borrador) = await BorradorListoAsync();
        var servicio = Servicio(FactoryAlGuardar(db =>
            AnotaEnLaFicha(db) || DejaEnvioEn(db, EstadoEnvio.Enviada) ? throw new DbUpdateException("fallo de prueba") : Task.CompletedTask));

        var dto = (await servicio.ConfirmarAsync(borrador.Id, borrador.HashResumen, TestContext.Current.CancellationToken))!;

        Assert.Equal((EstadoEnvio.SinConfirmar, EnviosService.MotivoAceptadoSinAnotar, true), (dto.Estado, dto.Error, dto.PuedeMarcarEnviada));
        Assert.Equal(EstadoCandidatura.Preparada, (await CandidaturaAsync(p.CandidaturaId)).Estado);
        Assert.Single(_enviador.Mensajes);
        Assert.Equal(1, Exportador.Llamadas);
        Assert.Contains($"Envío {borrador.Id}: queda SinConfirmar.", _log.Mensajes);
    }

    // ---------------------------------------------------------------- doble clic

    [Fact]
    public async Task Confirmar_ConElMismoResumenOtraVez_DevuelveComoEstaSinMandarOtroYConOtroResumenDa409()
    {
        var (p, borrador) = await BorradorListoAsync();
        await Servicio().ConfirmarAsync(borrador.Id, borrador.HashResumen, TestContext.Current.CancellationToken);
        Reloj.Avanzar(TimeSpan.FromMinutes(1));

        var otraVez = (await Servicio().ConfirmarAsync(borrador.Id, borrador.HashResumen, TestContext.Current.CancellationToken))!;

        Assert.Equal((EstadoEnvio.Enviada, AhoraInicial), (otraVez.Estado, otraVez.FechaEnvio));
        Assert.Single(_enviador.Mensajes);
        Assert.Equal(1, Exportador.Llamadas);
        Assert.Single((await CandidaturaAsync(p.CandidaturaId)).Notas);
        Es409(await Assert.ThrowsAsync<ReglaNegocioException>(() => Servicio().ConfirmarAsync(borrador.Id, new string('0', 64), TestContext.Current.CancellationToken)),
            CodigosEnvio.NoConfirmable, Envio.MensajeNoConfirmable);
        Assert.Null(await Servicio().ConfirmarAsync(999, borrador.HashResumen, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Confirmar_DosALaVez_UnSoloMensajeYLasDosRespondenEnviada()
    {
        var (_, borrador) = await BorradorListoAsync();
        var soltar = new TaskCompletionSource();
        _enviador.Barrera = soltar.Task;

        var primera = Servicio().ConfirmarAsync(borrador.Id, borrador.HashResumen, TestContext.Current.CancellationToken);
        await Esperar.HastaAsync(() => _enviador.Mensajes.Count == 1, "La primera no ha llegado a enviar");
        var segunda = Servicio().ConfirmarAsync(borrador.Id, borrador.HashResumen, TestContext.Current.CancellationToken);
        // La segunda está de verdad esperando su turno mientras la primera envía.
        await Esperar.HastaAsync(() => _guardia.Esperando == 1, "La segunda no está esperando su turno");
        Assert.False(segunda.IsCompleted);
        soltar.SetResult();
        var respuestas = await Task.WhenAll(primera, segunda);

        Assert.Equal([EstadoEnvio.Enviada, EstadoEnvio.Enviada], respuestas.Select(r => r!.Estado));
        Assert.Single(_enviador.Mensajes);
        Assert.Equal(EstadoEnvio.Enviada, Assert.Single(await EnviosAsync()).Estado);
        Assert.Equal(0, _guardia.Esperando);
    }

    [Fact]
    public async Task Confirmar_SiOtraPestanaLoEditaAlEmpezarAEnviar_Da409ResumenCambiadoSinMandarNada()
    {
        var (p, borrador) = await BorradorListoAsync();
        var servicio = Servicio(FactoryAntesDeGuardar(() => Servicio().EditarAsync(borrador.Id,
            new EditarCorreoEnvioRequest(Cuenta, "Otro asunto", borrador.Cuerpo, [p.CvId], borrador.HashResumen))));

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => servicio.ConfirmarAsync(borrador.Id, borrador.HashResumen, TestContext.Current.CancellationToken));

        Es409(error, CodigosEnvio.ResumenCambiado, EnviosService.MensajeResumenCambiado);
        var guardado = Assert.Single(await EnviosAsync());
        Assert.Equal((EstadoEnvio.EsperaTuOk, "Otro asunto", (DateTime?)null), (guardado.Estado, guardado.Asunto, guardado.ConfirmadoEn));
        Assert.Empty(_enviador.Mensajes);
    }

    [Fact]
    public async Task Confirmar_SiLaCandidaturaCambiaAlAnotarlo_LoVuelveALeerYQuedaTodoAnotadoUnaVez()
    {
        var (p, borrador) = await BorradorListoAsync();
        var cambios = 0;
        var servicio = Servicio(FactoryAlGuardar(async db =>
        {
            if (!AnotaEnLaFicha(db) || ++cambios > 2) return;
            // Otra petición toca la candidatura entre la lectura y el guardado, dos veces seguidas.
            await using var otra = CreateContext();
            await otra.Candidaturas.Where(c => c.Id == p.CandidaturaId)
                .ExecuteUpdateAsync(x => x.SetProperty(c => c.FechaUltimoCambio, AhoraInicial.AddSeconds(cambios)));
        }));

        var dto = (await servicio.ConfirmarAsync(borrador.Id, borrador.HashResumen, TestContext.Current.CancellationToken))!;

        Assert.Equal((EstadoEnvio.Enviada, 3), (dto.Estado, cambios));
        var candidatura = await CandidaturaAsync(p.CandidaturaId);
        Assert.Equal(EstadoCandidatura.Enviada, candidatura.Estado);
        Assert.Single(candidatura.Historial, h => h.A == EstadoCandidatura.Enviada);
        Assert.Single(candidatura.Recordatorios);
        Assert.Single(candidatura.Notas);
        Assert.Equal(1, Exportador.Llamadas);
    }

    // ---------------------------------------------------------------- rechazado y desconocido

    [Fact]
    public async Task Confirmar_Rechazado401_VuelveABorradorYDaElTokenPorCaducado()
    {
        var (_, borrador) = await BorradorListoAsync();
        _enviador.Resultado = ResultadoEnvioCorreo.Rechazado(EnviadorGraph.MotivoCaducado, reconectar: true, codigoHttp: 401);

        var dto = (await Servicio().ConfirmarAsync(borrador.Id, borrador.HashResumen, TestContext.Current.CancellationToken))!;

        Assert.Equal((EstadoEnvio.EsperaTuOk, EnviadorGraph.MotivoCaducado), (dto.Estado, dto.Error));
        Assert.Equal([new TokenCorreo(ConexionFija.Token, Cuenta, 7)], _conexion.Caducadas);
    }

    [Fact]
    public async Task Confirmar_Rechazado_VuelveABorradorConElErrorSinTocarLaCandidaturaYSePuedeVolverAEnviar()
    {
        var (p, borrador) = await BorradorListoAsync();
        _enviador.Resultado = ResultadoEnvioCorreo.Rechazado(EnviadorGraph.MotivoSinConexion);

        var dto = (await Servicio().ConfirmarAsync(borrador.Id, borrador.HashResumen, TestContext.Current.CancellationToken))!;

        Assert.Equal((EstadoEnvio.EsperaTuOk, EnviadorGraph.MotivoSinConexion, (DateTime?)null, (DateTime?)null, true),
            (dto.Estado, dto.Error, dto.ConfirmadoEn, dto.FechaEnvio, dto.PuedeConfirmar));
        var candidatura = await CandidaturaAsync(p.CandidaturaId);
        Assert.Equal(EstadoCandidatura.Preparada, candidatura.Estado);
        Assert.Empty(candidatura.Notas);
        Assert.Equal(0, Exportador.Llamadas);
        Assert.Empty(_conexion.Caducadas);

        _enviador.Resultado = ResultadoEnvioCorreo.Aceptado(202);
        var otraVez = (await Servicio().ConfirmarAsync(borrador.Id, borrador.HashResumen, TestContext.Current.CancellationToken))!;
        Assert.Equal((EstadoEnvio.Enviada, (string?)null), (otraVez.Estado, otraVez.Error));
        Assert.Equal(2, _enviador.Mensajes.Count);
    }

    [Fact]
    public async Task Confirmar_Desconocido_QuedaSinConfirmarConElMotivoSinTocarLaCandidaturaYConElRadar()
    {
        var (p, _) = await SinConfirmarAsync();

        var guardado = Assert.Single(await EnviosAsync());
        Assert.Equal((EstadoEnvio.SinConfirmar, "Outlook no ha contestado a tiempo.", (DateTime?)AhoraInicial, (DateTime?)null),
            (guardado.Estado, guardado.Error, guardado.ConfirmadoEn, guardado.FechaEnvio));
        var candidatura = await CandidaturaAsync(p.CandidaturaId);
        Assert.Equal(EstadoCandidatura.Preparada, candidatura.Estado);
        Assert.Empty(candidatura.Notas);
        Assert.Equal(1, Exportador.Llamadas);
    }

    [Fact]
    public async Task Confirmar_SiElEnviadorFallaSinContestar_QuedaSinConfirmar()
    {
        var (_, borrador) = await BorradorListoAsync();
        _enviador.Barrera = Task.FromException(new InvalidOperationException("roto"));

        var dto = (await Servicio().ConfirmarAsync(borrador.Id, borrador.HashResumen, TestContext.Current.CancellationToken))!;

        Assert.Equal((EstadoEnvio.SinConfirmar, EnviosService.MotivoDesconocido), (dto.Estado, dto.Error));
    }

    [Fact]
    public async Task Confirmar_SiOtraApiLoDaPorCortadoMientrasSale_ConElAceptadoQuedaEnviadaConLaFicha()
    {
        var (p, borrador) = await BorradorListoAsync();
        var soltar = new TaskCompletionSource();
        _enviador.Barrera = soltar.Task;
        var envio = Servicio().ConfirmarAsync(borrador.Id, borrador.HashResumen, TestContext.Current.CancellationToken);
        await Esperar.HastaAsync(() => _enviador.Mensajes.Count == 1, "No ha llegado a enviar");

        Assert.Equal(1, await Servicio().RecuperarAsync(TestContext.Current.CancellationToken)); // la otra API, al arrancar
        soltar.SetResult();
        var dto = (await envio)!;

        Assert.Equal((EstadoEnvio.Enviada, Envio.TextoAceptado, (DateTime?)AhoraInicial, (string?)null),
            (dto.Estado, dto.TextoConfirmacion, dto.FechaEnvio, dto.Error));
        var candidatura = await CandidaturaAsync(p.CandidaturaId);
        Assert.Equal(EstadoCandidatura.Enviada, candidatura.Estado);
        Assert.StartsWith("Correo enviado desde RadarEmpleo. Outlook aceptó el correo.\nPara: ", Assert.Single(candidatura.Notas).Texto);
        Assert.Equal(2, Exportador.Llamadas);
    }

    [Fact]
    public async Task Confirmar_SiMientrasSalePasaAOtroEstado_NoLoTocaYElLogLoDice()
    {
        var (p, borrador) = await BorradorListoAsync();
        var soltar = new TaskCompletionSource();
        _enviador.Barrera = soltar.Task;
        var envio = Servicio().ConfirmarAsync(borrador.Id, borrador.HashResumen, TestContext.Current.CancellationToken);
        await Esperar.HastaAsync(() => _enviador.Mensajes.Count == 1, "No ha llegado a enviar");

        await using (var db = CreateContext())
            await db.Envios.ExecuteUpdateAsync(x => x.SetProperty(e => e.Estado, EstadoEnvio.SinConfirmar).SetProperty(e => e.Error, "Otro motivo."), cancellationToken: TestContext.Current.CancellationToken);
        soltar.SetResult();
        var dto = (await envio)!;

        Assert.Equal((EstadoEnvio.SinConfirmar, "Otro motivo."), (dto.Estado, dto.Error));
        Assert.Empty((await CandidaturaAsync(p.CandidaturaId)).Notas);
        Assert.Equal(0, Exportador.Llamadas);
        Assert.Contains($"Envío {borrador.Id}: ha pasado a SinConfirmar mientras se enviaba; se deja como está.", _log.Mensajes);
    }

    // ---------------------------------------------------------------- lo que no deja enviar

    [Fact]
    public async Task Confirmar_ConElTokenCaducado_Da409CorreoNoConectadoSinTocarlo()
    {
        var (_, borrador) = await BorradorListoAsync();
        _conexion.TokenCaducado = true;

        Es409(await NoSeEnviaAsync(borrador), CodigosCorreo.NoConectado, ConexionCorreo.MensajeNoConectado);
    }

    [Fact]
    public async Task Confirmar_ConOtraCuentaConectadaQueLaDeLaVistaPrevia_Da409CuentaCambiadaSinTocarlo()
    {
        var (_, borrador) = await BorradorListoAsync();
        _conexion.Actual = new EstadoCorreo(EstadoConexionCorreo.Conectado, Cuenta: "otra@outlook.example", Nombre: "Otra");

        Es409(await NoSeEnviaAsync(borrador), CodigosEnvio.CuentaCambiada, Envio.MensajeCuentaCambiada);
    }

    [Fact]
    public async Task Confirmar_EnModoPruebaAOtraDireccion_Da409DestinoNoPermitidoSinPedirElToken_YSinElModoSale()
    {
        var (_, borrador) = await BorradorListoAsync(para: "rrhh@inditec.example");

        Es409(await NoSeEnviaAsync(borrador), CodigosEnvio.DestinoNoPermitido, EnviosService.MensajeDestinoNoPermitido);
        Assert.Equal(0, _conexion.PedidosToken);

        _opciones.SoloACuentaConectada = false;
        Assert.Equal(EstadoEnvio.Enviada, (await Servicio().ConfirmarAsync(borrador.Id, borrador.HashResumen, TestContext.Current.CancellationToken))!.Estado);
        Assert.Equal("rrhh@inditec.example", Assert.Single(_enviador.Mensajes).Para);
    }

    [Fact]
    public async Task Confirmar_SinDestino_400EnParaSinTocarlo()
    {
        var p = await PreparadaAsync();
        var borrador = (await Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;

        var error = await Assert.ThrowsAsync<ValidacionException>(() => Servicio().ConfirmarAsync(borrador.Id, borrador.HashResumen, TestContext.Current.CancellationToken));

        Assert.Equal((ValidacionCorreo.MensajeSinDestino, "para"), (error.Message, error.Campo));
        Assert.Equal(EstadoEnvio.EsperaTuOk, Assert.Single(await EnviosAsync()).Estado);
        Assert.Empty(_enviador.Mensajes);
    }

    [Fact]
    public async Task Confirmar_ConUnPdfCambiadoDesdeLaVistaPrevia_Da409AdjuntoCambiadoSinEnviar()
    {
        var (p, borrador) = await BorradorListoAsync();
        var nombre = $"CV_Ana_Ejemplo_NET_Inditec_{p.CandidaturaId}.pdf";
        Escribir($"{CarpetaSemana}/{nombre}", Pdf("cv retocado en Word"));

        Es409(await NoSeEnviaAsync(borrador), CodigosEnvio.AdjuntoCambiado, $"«{nombre}» ha cambiado desde que se revisó: no se envía " +
            "un PDF distinto del revisado. Vuelve a dejarlo como estaba o prepara la candidatura otra vez.");
        Assert.Equal(0, _conexion.PedidosToken);
    }

    [Fact]
    public async Task Confirmar_ConOtroResumen_Da409ResumenCambiadoSinTocarlo()
    {
        var (_, borrador) = await BorradorListoAsync();

        Es409(await NoSeEnviaAsync(borrador, new string('0', 64)), CodigosEnvio.ResumenCambiado, EnviosService.MensajeResumenCambiado);
    }

    [Fact]
    public async Task Confirmar_UnBorradorDescartado_Da409EnvioNoConfirmable()
    {
        var (_, borrador) = await BorradorListoAsync();
        await Servicio().CancelarAsync(borrador.Id, TestContext.Current.CancellationToken);

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => Servicio().ConfirmarAsync(borrador.Id, borrador.HashResumen, TestContext.Current.CancellationToken));

        Es409(error, CodigosEnvio.NoConfirmable, Envio.MensajeNoConfirmable);
        Assert.Empty(_enviador.Mensajes);
    }

    [Fact]
    public async Task Confirmar_ConLaPreparacionDeOtraCandidatura_Da409SinPreparacionListaSinEnviar()
    {
        var suya = await PreparadaAsync();
        var otra = await PreparadaAsync(empresa: "Galandor");
        int id;
        await using (var db = CreateContext())
        {
            var envio = Envio.Nuevo(suya.CandidaturaId, otra.PreparacionId, Cuenta, Cuenta, "Asunto", "Cuerpo",
                [new AdjuntoEnvio(otra.CvId, $"CV_Ana_Ejemplo_NET_Inditec_{otra.CandidaturaId}.pdf", Pdf("cv").Length, Hash(Pdf("cv")))], AhoraInicial);
            db.Envios.Add(envio);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            id = envio.Id;
        }
        var hash = Assert.Single(await EnviosAsync()).HashResumen;

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => Servicio().ConfirmarAsync(id, hash, TestContext.Current.CancellationToken));

        Es409(error, CodigosEnvio.SinPreparacionLista, ReglasEnvio.MensajeSinPreparacionLista);
        Assert.Equal(EstadoEnvio.EsperaTuOk, Assert.Single(await EnviosAsync()).Estado);
        Assert.Empty(_enviador.Mensajes);
    }

    [Theory]
    [InlineData(EstadoCandidatura.Descartada)]
    [InlineData(EstadoCandidatura.Entrevista)]
    [InlineData(EstadoCandidatura.Enviada)]
    public async Task Confirmar_SiLaCandidaturaHaSalidoDePreparadaConElBorradorAbierto_Da409SinMandarNada(EstadoCandidatura estado)
    {
        var (p, borrador) = await BorradorListoAsync();
        // Sin pasar por la API, que ya no deja marcarla Enviada con el borrador (otra copia de la app o una versión vieja sí).
        await using (var db = CreateContext())
        {
            var candidatura = await db.Candidaturas.Include(c => c.Recordatorios).SingleAsync(c => c.Id == p.CandidaturaId, cancellationToken: TestContext.Current.CancellationToken);
            candidatura.CambiarEstado(estado, AhoraInicial, Origen.Manual, estado == EstadoCandidatura.Descartada ? MotivoDescarte.Otro : null);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => Servicio().ConfirmarAsync(borrador.Id, borrador.HashResumen, TestContext.Current.CancellationToken));

        Es409(error, CodigosEnvio.CandidaturaNoPreparada, ReglasEnvio.MensajeYaNoPreparada);
        Assert.Empty(_enviador.Mensajes);
        var guardado = Assert.Single(await EnviosAsync());
        Assert.Equal((EstadoEnvio.EsperaTuOk, (DateTime?)null, borrador.HashResumen), (guardado.Estado, guardado.ConfirmadoEn, guardado.HashResumen));
        Assert.Equal(estado, (await CandidaturaAsync(p.CandidaturaId)).Estado);
        // Se puede descartar el borrador.
        Assert.Equal(EstadoEnvio.Cancelada, (await Servicio().CancelarAsync(borrador.Id, TestContext.Current.CancellationToken))!.Estado);
    }

    // ---------------------------------------------------------------- sin confirmar: «Sí, salió» y «No salió»

    [Fact]
    public async Task YaEnviada_PasaAEnviadaConLaCandidaturaElSeguimientoLaNotaYElRadar()
    {
        var (p, envio) = await SinConfirmarAsync();
        // Eduardo lo confirma dos días después: la candidatura y el seguimiento cuentan desde el día en que salió.
        Reloj.Avanzar(TimeSpan.FromDays(2));

        var dto = (await Servicio().YaEnviadaAsync(envio.Id, TestContext.Current.CancellationToken))!;

        Assert.Equal((EstadoEnvio.Enviada, (DateTime?)AhoraInicial, Envio.TextoSalioSegunEduardo, (string?)null),
            (dto.Estado, dto.FechaEnvio, dto.TextoConfirmacion, dto.Error));
        var candidatura = await CandidaturaAsync(p.CandidaturaId);
        Assert.Equal((EstadoCandidatura.Enviada, (DateTime?)AhoraInicial), (candidatura.Estado, candidatura.FechaEnvio));
        Assert.Equal(AhoraInicial, candidatura.Historial.Single(h => h.A == EstadoCandidatura.Enviada).Fecha);
        Assert.Equal(new DateTime(2026, 11, 3, 8, 0, 0, DateTimeKind.Utc), Assert.Single(candidatura.Recordatorios).FechaHora);
        var nota = Assert.Single(candidatura.Notas);
        Assert.StartsWith("Correo enviado desde RadarEmpleo. Has confirmado que salió.\nPara: ", nota.Texto);
        Assert.Equal(AhoraInicial.AddDays(2), nota.Fecha);
        Assert.Equal(2, Exportador.Llamadas);
        Assert.Single(_enviador.Mensajes);
    }

    [Fact]
    public async Task YaEnviada_ConfirmadoMasDeUnaSemanaDespues_ElSeguimientoEsHoyALas9YNoNaceVencido()
    {
        var (p, envio) = await SinConfirmarAsync();
        // Salió el martes 27/10; Eduardo lo confirma el viernes 6/11: el del 3/11 ya habría pasado.
        Reloj.Avanzar(TimeSpan.FromDays(10));

        await Servicio().YaEnviadaAsync(envio.Id, TestContext.Current.CancellationToken);

        var candidatura = await CandidaturaAsync(p.CandidaturaId);
        Assert.Equal((EstadoCandidatura.Enviada, (DateTime?)AhoraInicial), (candidatura.Estado, candidatura.FechaEnvio));
        var seguimiento = Assert.Single(candidatura.Recordatorios);
        Assert.Equal((TipoRecordatorio.Seguimiento, new DateTime(2026, 11, 6, 8, 0, 0, DateTimeKind.Utc), false),
            (seguimiento.Tipo, seguimiento.FechaHora, seguimiento.Hecho));
    }

    [Fact]
    public async Task NoSalio_PasaAFallidoConElRadarYDejaPrepararOtro()
    {
        var (p, envio) = await SinConfirmarAsync();

        var dto = (await Servicio().NoSalioAsync(envio.Id, TestContext.Current.CancellationToken))!;

        Assert.Equal((EstadoEnvio.Fallido, Envio.MensajeNoSalio), (dto.Estado, dto.Error));
        Assert.Equal(EstadoCandidatura.Preparada, (await CandidaturaAsync(p.CandidaturaId)).Estado);
        Assert.Equal(2, Exportador.Llamadas);
        Assert.Equal(EstadoEnvio.EsperaTuOk, (await Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!.Estado);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task YaEnviadaONoSalio_FueraDeSinConfirmar_Da409EnvioNoConfirmableSinTocarNada(bool yaEnviada)
    {
        var (p, borrador) = await BorradorListoAsync();
        Task<EnvioDto?> Decir(int id) => yaEnviada ? Servicio().YaEnviadaAsync(id) : Servicio().NoSalioAsync(id);

        Es409(await Assert.ThrowsAsync<ReglaNegocioException>(() => Decir(borrador.Id)), CodigosEnvio.NoConfirmable, Envio.MensajeNoSinConfirmar);
        await Servicio().ConfirmarAsync(borrador.Id, borrador.HashResumen, TestContext.Current.CancellationToken);
        Es409(await Assert.ThrowsAsync<ReglaNegocioException>(() => Decir(borrador.Id)), CodigosEnvio.NoConfirmable, Envio.MensajeNoSinConfirmar);

        var guardado = Assert.Single(await EnviosAsync());
        Assert.Equal((EstadoEnvio.Enviada, Envio.TextoAceptado), (guardado.Estado, guardado.TextoConfirmacion));
        Assert.Single((await CandidaturaAsync(p.CandidaturaId)).Notas);
        Assert.Equal(1, Exportador.Llamadas);
        Assert.Null(await Decir(999));
    }

    // ---------------------------------------------------------------- al arrancar

    [Fact]
    public async Task Recuperar_ElQueSeEstabaEnviandoQuedaSinConfirmarConSuMotivoYElRadar_LosDemasNo()
    {
        var (_, borrador) = await BorradorListoAsync();
        await PasarAEnviandoAsync(borrador.Id);
        var otra = await PreparadaAsync(empresa: "Galandor");
        await Servicio().CrearAsync(otra.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken);
        Reloj.Avanzar(TimeSpan.FromMinutes(3));

        Assert.Equal(1, await Servicio().RecuperarAsync(TestContext.Current.CancellationToken));

        Assert.Equal([(EstadoEnvio.SinConfirmar, Envio.MensajeInterrumpido, AhoraInicial.AddMinutes(3)), (EstadoEnvio.EsperaTuOk, null, AhoraInicial)],
            (await EnviosAsync()).Select(e => (e.Estado, e.Error, e.FechaEstado)));
        Assert.Equal(1, Exportador.Llamadas);
        Assert.Equal(0, await Servicio().RecuperarAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, Exportador.Llamadas);
    }

    [Fact]
    public async Task Recuperar_SiOtraApiLlevaLaMismaBd_NoTocaNada()
    {
        var (_, borrador) = await BorradorListoAsync();
        await PasarAEnviandoAsync(borrador.Id);
        var bd = Path.Combine(_base, "radar.db");
        using var otraApi = ExclusionBaseDatos.Intentar(bd, out _);
        Assert.NotNull(otraApi);
        using var guardiaCola = new GuardiaCola(new OpcionesEjecutor("claude", [], _base, 5m, "") { RutaExclusion = bd });

        Assert.Equal(0, await Servicio(guardiaCola: guardiaCola).RecuperarAsync(TestContext.Current.CancellationToken));

        Assert.Equal(EstadoEnvio.Enviando, Assert.Single(await EnviosAsync()).Estado);
        Assert.Equal(0, Exportador.Llamadas);
        Assert.Equal([$"No se revisan los correos a medias: {MensajesEjecucion.OtraCopiaLlevaLaCola}"], _log.Mensajes);
    }

    // ---------------------------------------------------------------- marcarla enviada a mano con el correo a medias

    [Theory]
    [InlineData(EstadoEnvio.EsperaTuOk, ReglasEnvio.MensajeBorradorSinEnviar)]
    [InlineData(EstadoEnvio.Enviando, ReglasEnvio.MensajeCorreoSinConfirmar)]
    [InlineData(EstadoEnvio.SinConfirmar, ReglasEnvio.MensajeCorreoSinConfirmar)]
    public async Task MarcarEnviadaAMano_ConElCorreoAMedias_Da409CorreoEnMarchaSinTocarLaCandidatura(EstadoEnvio estado, string mensaje)
    {
        var (p, envio) = estado == EstadoEnvio.SinConfirmar ? await SinConfirmarAsync() : await BorradorListoAsync();
        if (estado == EstadoEnvio.Enviando) await PasarAEnviandoAsync(envio.Id);
        var candidaturas = new CandidaturasService(Factory, Reloj, Exportador);
        var antes = await CandidaturaAsync(p.CandidaturaId);
        var exportados = Exportador.Llamadas;

        Es409(await Assert.ThrowsAsync<ReglaNegocioException>(() =>
            candidaturas.CambiarEstadoAsync(p.CandidaturaId, new CambiarEstadoRequest(EstadoCandidatura.Enviada))), CodigosEnvio.CorreoEnMarcha, mensaje);

        var despues = await CandidaturaAsync(p.CandidaturaId);
        Assert.Equal((EstadoCandidatura.Preparada, antes.Historial.Count, 0, (DateTime?)null, antes.FechaUltimoCambio),
            (despues.Estado, despues.Historial.Count, despues.Recordatorios.Count, despues.FechaEnvio, despues.FechaUltimoCambio));
        Assert.Equal(exportados, Exportador.Llamadas);
        Assert.Equal(estado, Assert.Single(await EnviosAsync()).Estado);
        // A otro estado sí se puede: la regla solo cuida el paso a Enviada.
        Assert.Equal(EstadoCandidatura.Descartada, (await candidaturas.CambiarEstadoAsync(p.CandidaturaId,
            new CambiarEstadoRequest(EstadoCandidatura.Descartada, MotivoDescarte.Otro)))!.Estado);
    }

    [Fact]
    public async Task MarcarEnviadaAMano_SiLaTransicionNoVale_DaSuPropio409YNoElDelCorreo()
    {
        var (p, _) = await SinConfirmarAsync();
        var candidaturas = new CandidaturasService(Factory, Reloj, Exportador);
        // Con el correo sin confirmar se puede saltar a Entrevista; desde ahí no se vuelve atrás a Enviada.
        await candidaturas.CambiarEstadoAsync(p.CandidaturaId, new CambiarEstadoRequest(EstadoCandidatura.Entrevista));

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() =>
            candidaturas.CambiarEstadoAsync(p.CandidaturaId, new CambiarEstadoRequest(EstadoCandidatura.Enviada)));

        Assert.Null(error.Codigo);
        Assert.Equal(EstadoCandidatura.Entrevista, (await CandidaturaAsync(p.CandidaturaId)).Estado);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MarcarEnviadaAMano_TrasDescartarElBorradorOConfirmarQueNoSalio_Deja(bool borrador)
    {
        var (p, envio) = borrador ? await BorradorListoAsync() : await SinConfirmarAsync();
        if (borrador) await Servicio().CancelarAsync(envio.Id, TestContext.Current.CancellationToken);
        else await Servicio().NoSalioAsync(envio.Id, TestContext.Current.CancellationToken);

        var detalle = (await new CandidaturasService(Factory, Reloj, Exportador)
            .CambiarEstadoAsync(p.CandidaturaId, new CambiarEstadoRequest(EstadoCandidatura.Enviada)))!;

        Assert.Equal((EstadoCandidatura.Enviada, (DateTime?)AhoraInicial), (detalle.Estado, detalle.FechaEnvio));
    }
}
