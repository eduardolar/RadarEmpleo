extern alias comprobador;

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Correo;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Demo;
using RadarEmpleo.Tests.Api;
using comprobador::RadarEmpleo.ComprobarDatosPersonales;

namespace RadarEmpleo.Tests;

/// <summary>
/// Los envíos de ejemplo de la demo (F13, PR 7, <see cref="SembradorEnviosDemo"/>): uno Enviada con la candidatura en
/// Enviada, su seguimiento y su nota; un borrador EsperaTuOk cuya vista previa cuadra con los PDF del disco; uno
/// SinConfirmar; y por portal (F10, PR 5) uno por LinkedIn ya Enviada con su texto pegado y otro en LoTerminasTu cuya hoja se
/// ve sin acciones; ninguno en Enviando; <c>radar/envios.md</c> como lo escribe la app; la ficha los enseña por la API; al
/// arrancar otra vez no cambian; en la demo nada los envía ni los cambia (403); y la salida pasa el comprobador de datos
/// personales. Con BD y carpetas temporales: ningún test sale a la red.
/// </summary>
public sealed class SembradorEnviosDemoTests : ArnesSqliteTests, IDisposable
{
    private readonly string _raiz = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"radar-envios-demo-{Guid.NewGuid():N}")).FullName;

    private string Curriculum => Path.Combine(_raiz, "Curriculum");

    private SembradorDemo Sembrador()
    {
        var opciones = new OpcionesDemo(true, Curriculum, FabricaApi.CarpetaDatosEjemplo, Path.Combine(_raiz, "radar-demo.db"));
        return new SembradorDemo(Factory, Reloj, opciones, new PreparadorCarpetaDemo(opciones),
            new ExportadorRadarMd(Factory, new RutasCurriculum(Curriculum), Reloj, NullLogger<ExportadorRadarMd>.Instance));
    }

    [Fact]
    public async Task SiembraLosCinco_ConLaFichaDeLosEnviados_YElBorradorConSuResumenBueno()
    {
        await Sembrador().SembrarAsync(TestContext.Current.CancellationToken);

        await using var db = CreateContext();
        var envios = await db.Envios.Include(e => e.Candidatura).ThenInclude(c => c.Empresa).OrderBy(e => e.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal([("Sauce Energía", EstadoEnvio.Enviada, "seleccion.sauce-energia@example.com"),
                ("Pinar Cloud", EstadoEnvio.EsperaTuOk, "talento.pinar-cloud@example.com"),
                ("Olivo Consultores", EstadoEnvio.SinConfirmar, "empleo.olivo-consultores@example.com"),
                ("Quimera Games", EstadoEnvio.Enviada, "https://empleo.example.com/ofertas/4010"),
                ("Faro Norte Sistemas", EstadoEnvio.LoTerminasTu, "https://empleo.example.com/ofertas/4006")],
            envios.Select(e => (e.Candidatura.Empresa.Nombre, e.Estado, e.Destino)));
        Assert.Equal([CanalEnvio.Correo, CanalEnvio.Correo, CanalEnvio.Correo, CanalEnvio.LinkedIn, CanalEnvio.InfoJobs], envios.Select(e => e.Canal));
        Assert.All(envios[..3], e => Assert.Equal((ModoEnvio.Manual, SembradorEnviosDemo.Cuenta), (e.Modo, e.CuentaRemitente)));
        Assert.All(envios[..3], e => Assert.Equal(PlantillaCorreo.Proponer(e.Candidatura.Puesto, e.Candidatura.Empresa.Nombre, "Persona Ejemplo",
            conCarta: e.LeerAdjuntos().Count == 2), new CorreoPropuesto(e.Asunto, e.Cuerpo)));

        // Enviada hace tres días, como cuando Outlook lo acepta: la candidatura pasa a Enviada ese día, con su seguimiento a
        // una semana y la nota del correo.
        var enviada = envios[0];
        var salio = ReglasRecordatorio.FechaHoraUtc(new DateOnly(2026, 10, 24), new TimeOnly(11, 30));
        Assert.Equal((salio, salio, Envio.TextoAceptado, (string?)null), (enviada.FechaEnvio, enviada.FechaEstado, enviada.TextoConfirmacion, enviada.Error));
        var sauce = await db.Candidaturas.Include(c => c.Historial).Include(c => c.Recordatorios).Include(c => c.Notas)
            .SingleAsync(c => c.Id == enviada.CandidaturaId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((EstadoCandidatura.Enviada, salio), (sauce.Estado, sauce.FechaEnvio));
        var paso = sauce.Historial.OrderBy(h => h.Id).Last();
        Assert.Equal((EstadoCandidatura.Preparada, EstadoCandidatura.Enviada, salio, Origen.Agente, EnviosService.ComentarioEnviada),
            (paso.De, paso.A, paso.Fecha, paso.Origen, paso.Comentario));
        var seguimiento = Assert.Single(sauce.Recordatorios);
        Assert.Equal((TipoRecordatorio.Seguimiento, ReglasEstado.FechaSeguimiento(salio), false, seguimiento.Id),
            (seguimiento.Tipo, seguimiento.FechaHora, seguimiento.Hecho, paso.SeguimientoCreadoId));
        var nota = Assert.Single(sauce.Notas);
        Assert.Equal((EnviosService.NotaEnviada(enviada), salio, Origen.Agente), (nota.Texto, nota.Fecha, nota.Origen));

        // El borrador: el CV y la carta de la preparación Lista, y el resumen es el de lo que hay en el disco (la vista previa
        // no dice que ha cambiado y «Enviar correo» lo aceptaría).
        var borrador = envios[1];
        var preparacion = await db.Preparaciones.SingleAsync(p => p.Id == borrador.PreparacionId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((EstadoPreparacion.Lista, borrador.CandidaturaId), (preparacion.Estado, preparacion.CandidaturaId));
        var documentos = await db.Documentos.Where(d => d.CandidaturaId == borrador.CandidaturaId).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        var leidos = new LectorAdjuntos(new RutasCurriculum(Curriculum), new OpcionesCorreo()).Leer(preparacion, documentos);
        Assert.Equal(["CV_Ejemplo_Persona_NET_PinarCloud.pdf", "Carta_Presentacion_Ejemplo_Persona_PinarCloud.pdf"],
            borrador.LeerAdjuntos().Select(a => a.Nombre));
        Assert.Equal(leidos.Select(l => l.Adjunto), borrador.LeerAdjuntos());
        Assert.Equal(borrador.HashResumen, borrador.CalcularResumen(leidos.Select(l => l.Adjunto)));
        Assert.Equal(((DateTime?)null, (DateTime?)null, (string?)null), (borrador.ConfirmadoEn, borrador.FechaEnvio, borrador.Error));

        var sinConfirmar = envios[2];
        Assert.Equal((EnviosService.MotivoDesconocido, (DateTime?)null, (string?)null),
            (sinConfirmar.Error, sinConfirmar.FechaEnvio, sinConfirmar.TextoConfirmacion));
        Assert.Equal(["CV_Ejemplo_Persona_NET_OlivoConsultores.pdf"], sinConfirmar.LeerAdjuntos().Select(a => a.Nombre));
        Assert.Equal(EstadoCandidatura.Preparada, (await db.Candidaturas.SingleAsync(c => c.Id == sinConfirmar.CandidaturaId, cancellationToken: TestContext.Current.CancellationToken)).Estado);

        // Por un portal, sin cuenta, asunto ni cuerpo, con el CV de su preparación Lista (la del canal previsto) y el resumen
        // de lo que hay en el disco.
        foreach (var (porPortal, canal, cv) in new[] { (envios[3], CanalEnvio.LinkedIn, "CV_Ejemplo_Persona_NET_QuimeraGames.pdf"),
                     (envios[4], CanalEnvio.InfoJobs, "CV_Ejemplo_Persona_NET_FaroNorteSistemas.pdf") })
        {
            var suya = await db.Preparaciones.SingleAsync(p => p.Id == porPortal.PreparacionId, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal((EstadoPreparacion.Lista, porPortal.CandidaturaId, canal), (suya.Estado, suya.CandidaturaId, suya.CanalPrevisto));
            Assert.Equal((ModoEnvio.Manual, "", "", ""), (porPortal.Modo, porPortal.CuentaRemitente, porPortal.Asunto, porPortal.Cuerpo));
            Assert.Equal([cv], porPortal.LeerAdjuntos().Select(a => a.Nombre));
            var suyos = await db.Documentos.Where(d => d.CandidaturaId == porPortal.CandidaturaId).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
            var releidos = new LectorAdjuntos(new RutasCurriculum(Curriculum), new OpcionesCorreo()).Leer(suya, suyos);
            Assert.Equal(porPortal.HashResumen, porPortal.CalcularResumen(releidos.Select(l => l.Adjunto)));
        }

        // Por LinkedIn hace nueve días, con el texto pegado: la candidatura pasa a Enviada ese día a nombre de Eduardo (la
        // envió él), con su seguimiento y la nota.
        var linkedIn = envios[3];
        var envio = ReglasRecordatorio.FechaHoraUtc(new DateOnly(2026, 10, 18), new TimeOnly(11, 30));
        Assert.Equal((envio, envio, envio, SembradorEnviosDemo.TextoLinkedIn, (string?)null),
            (linkedIn.FechaEnvio, linkedIn.ConfirmadoEn, linkedIn.FechaEstado, linkedIn.TextoConfirmacion, linkedIn.Error));
        var quimera = await db.Candidaturas.Include(c => c.Historial).Include(c => c.Recordatorios).Include(c => c.Notas)
            .SingleAsync(c => c.Id == linkedIn.CandidaturaId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((EstadoCandidatura.Enviada, envio, "LinkedIn"), (quimera.Estado, quimera.FechaEnvio, quimera.Portal));
        var pasoLinkedIn = quimera.Historial.OrderBy(h => h.Id).Last();
        Assert.Equal((EstadoCandidatura.Preparada, EstadoCandidatura.Enviada, envio, Origen.Manual, EnviosService.ComentarioPortal(CanalEnvio.LinkedIn)),
            (pasoLinkedIn.De, pasoLinkedIn.A, pasoLinkedIn.Fecha, pasoLinkedIn.Origen, pasoLinkedIn.Comentario));
        var seguimientoLinkedIn = Assert.Single(quimera.Recordatorios);
        Assert.Equal((ReglasEstado.FechaSeguimiento(envio), seguimientoLinkedIn.Id), (seguimientoLinkedIn.FechaHora, pasoLinkedIn.SeguimientoCreadoId));
        var notaLinkedIn = Assert.Single(quimera.Notas);
        Assert.Equal(($"""
            Enviada por LinkedIn (la enviaste tú desde RadarEmpleo).
            Confirmación: {SembradorEnviosDemo.TextoLinkedIn}
            Enlace: https://empleo.example.com/ofertas/4010
            Adjuntos: CV_Ejemplo_Persona_NET_QuimeraGames.pdf
            """.ReplaceLineEndings("\n"), envio, Origen.Agente), (notaLinkedIn.Texto, notaLinkedIn.Fecha, notaLinkedIn.Origen));

        // El pendiente, de ayer: Eduardo aún no ha dicho que lo ha enviado, y la candidatura sigue Preparada.
        var pendiente = envios[4];
        var abierta = ReglasRecordatorio.FechaHoraUtc(new DateOnly(2026, 10, 26), new TimeOnly(18, 0));
        Assert.Equal((abierta, abierta, (DateTime?)null, (DateTime?)null, (string?)null, (string?)null),
            (pendiente.FechaAlta, pendiente.FechaEstado, pendiente.ConfirmadoEn, pendiente.FechaEnvio, pendiente.TextoConfirmacion, pendiente.Error));
        Assert.Equal(EstadoCandidatura.Preparada, (await db.Candidaturas.SingleAsync(c => c.Id == pendiente.CandidaturaId, cancellationToken: TestContext.Current.CancellationToken)).Estado);
        // Su único CV es el de la preparación: ninguno manual más nuevo que lo deje como «Anterior».
        var deFaro = Assert.Single(await db.Documentos.Where(d => d.CandidaturaId == pendiente.CandidaturaId).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(("CV_Ejemplo_Persona_NET_FaroNorteSistemas.pdf", OrigenDocumento.Preparacion, true),
            (deFaro.NombreArchivo, deFaro.Origen, deFaro.Vigente));
    }

    /// <summary>
    /// <c>radar/envios.md</c> lo escribe el mismo exportador que la app: los dos enviados y el sin confirmar, el más nuevo
    /// primero (el pendiente por InfoJobs aún no ha salido).
    /// </summary>
    [Fact]
    public async Task ElRadarDeEnvios_ComoLoEscribeLaApp()
    {
        // 27/10/2026, 11:00 en Madrid.
        await Sembrador().SembrarAsync(TestContext.Current.CancellationToken);

        Assert.Equal("""
            # Envíos

            NO EDITAR: lo genera RadarEmpleo. `/empleo` lo pasa a `ofertas-enviadas.md`.

            Generado el 2026-10-27 11:00 (hora de Madrid).

            | Fecha | Empresa | Puesto | Canal | Para | Asunto | Adjuntos | Enlace |
            |---|---|---|---|---|---|---|---|
            | 2026-10-27 09:38 (sin confirmar) | Olivo Consultores | Analista programador/a .NET | Correo | empleo.olivo-consultores@example.com | Candidatura: Analista programador/a .NET – Persona Ejemplo | CV_Ejemplo_Persona_NET_OlivoConsultores.pdf | https://empleo.example.com/ofertas/4008 |
            | 2026-10-24 11:30 | Sauce Energía | Desarrollador/a de integraciones .NET | Correo | seleccion.sauce-energia@example.com | Candidatura: Desarrollador/a de integraciones .NET – Persona Ejemplo | CV_Ejemplo_Persona_NET_SauceEnergia.pdf, Carta_Presentacion_Ejemplo_Persona_SauceEnergia.pdf | https://empleo.example.com/ofertas/4012 |
            | 2026-10-18 11:30 | Quimera Games | Programador/a C# (Unity) | LinkedIn | https://empleo.example.com/ofertas/4010 | — | CV_Ejemplo_Persona_NET_QuimeraGames.pdf | https://empleo.example.com/ofertas/4010 |

            """.ReplaceLineEndings("\n"), File.ReadAllText(Path.Combine(Curriculum, "radar", "envios.md")));
        Assert.True(File.Exists(Path.Combine(Curriculum, "radar", "candidaturas.md")));
    }

    /// <summary>Por el canal público de la demo, la ficha de cada una enseña su envío, sin ninguna acción.</summary>
    [Fact]
    public async Task LaFichaDeLaDemo_EnsenaLosCincoEnvios()
    {
        using var demo = new FabricaApi("Demo", canal: CanalPeticion.Publico);
        using var http = demo.CreateClient();
        var candidaturas = (await http.GetFromJsonAsync<List<CandidaturaResumenDto>>("/api/candidaturas", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken))!;

        var vistos = new List<(string, EstadoCandidatura, EstadoEnvio, string, int, string?, string?)>();
        foreach (var empresa in new[] { "Sauce Energía", "Pinar Cloud", "Olivo Consultores", "Quimera Games", "Faro Norte Sistemas" })
        {
            var candidatura = candidaturas.Single(c => c.Empresa == empresa);
            var envio = Assert.Single((await http.GetFromJsonAsync<List<EnvioDto>>($"/api/candidaturas/{candidatura.Id}/envios", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken))!);
            Assert.Equal(JsonSerializer.Serialize(envio), JsonSerializer.Serialize(await http.GetFromJsonAsync<EnvioDto>($"/api/envios/{envio.Id}", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken)));
            Assert.Equal((false, false, false, false, false),
                (envio.PuedeEditar, envio.PuedeConfirmar, envio.PuedeCancelar, envio.PuedeMarcarEnviada, envio.PuedeDecirQueLaEnviaste));
            Assert.Equal(envio.Adjuntos.Select(a => (a.DocumentoId, a.Nombre, a.Bytes, a.Tipo)), envio.AdjuntosDisponibles.Select(a => (a.DocumentoId, a.Nombre, a.Bytes, a.Tipo)));
            Assert.All(envio.Adjuntos, a => Assert.True(a.Bytes > 0));
            vistos.Add((empresa, candidatura.Estado, envio.Estado, envio.Para, envio.Adjuntos.Count, envio.TextoConfirmacion, envio.Error));
        }

        Assert.Equal([("Sauce Energía", EstadoCandidatura.Enviada, EstadoEnvio.Enviada, "seleccion.sauce-energia@example.com", 2, Envio.TextoAceptado, null),
                ("Pinar Cloud", EstadoCandidatura.Preparada, EstadoEnvio.EsperaTuOk, "talento.pinar-cloud@example.com", 2, null, null),
                ("Olivo Consultores", EstadoCandidatura.Preparada, EstadoEnvio.SinConfirmar, "empleo.olivo-consultores@example.com", 1, null,
                    EnviosService.MotivoDesconocido),
                ("Quimera Games", EstadoCandidatura.Enviada, EstadoEnvio.Enviada, "https://empleo.example.com/ofertas/4010", 1,
                    SembradorEnviosDemo.TextoLinkedIn, null),
                ("Faro Norte Sistemas", EstadoCandidatura.Preparada, EstadoEnvio.LoTerminasTu, "https://empleo.example.com/ofertas/4006", 1, null, null)],
            vistos);
    }

    /// <summary>
    /// Ninguno se queda en Enviando: ni el arranque de la API ni otro <see cref="EnviosService.RecuperarAsync"/> (con la
    /// exclusión de la BD tomada, así que de verdad mira) los cambia, y el radar sigue igual.
    /// </summary>
    [Fact]
    public async Task ArrancarOtraVez_NoLosCambia()
    {
        using var demo = new FabricaApi("Demo");
        var factory = demo.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        var radar = Path.Combine(demo.CarpetaCurriculum, "radar", "envios.md");
        var antes = await FotoAsync(factory);
        var radarAntes = File.ReadAllBytes(radar);

        using var ambito = demo.Services.CreateScope();
        var recuperados = await ambito.ServiceProvider.GetRequiredService<EnviosService>().RecuperarAsync(TestContext.Current.CancellationToken);

        Assert.True(demo.Services.GetRequiredService<GuardiaCola>().LlevaLaCola);
        Assert.Equal(0, recuperados);
        Assert.Equal(antes, await FotoAsync(factory));
        Assert.Equal(radarAntes, File.ReadAllBytes(radar));
        // Y el arranque tampoco: el sin confirmar lo sigue estando por su motivo, no porque «la app se cerró mientras enviaba».
        await using var db = await factory.CreateDbContextAsync(TestContext.Current.CancellationToken);
        Assert.Equal([EstadoEnvio.Enviada, EstadoEnvio.EsperaTuOk, EstadoEnvio.SinConfirmar, EstadoEnvio.Enviada, EstadoEnvio.LoTerminasTu],
            await db.Envios.OrderBy(e => e.Id).Select(e => e.Estado).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(EnviosService.MotivoDesconocido, (await db.Envios.SingleAsync(e => e.Estado == EstadoEnvio.SinConfirmar, cancellationToken: TestContext.Current.CancellationToken)).Error);
    }

    /// <summary>
    /// En la demo nada envía ni cambia los envíos de ejemplo, ni con lo que la app aceptaría (el resumen bueno del borrador)
    /// y aunque la petición se haga pasar por el PC: 403 de <c>[SoloPc]</c> y todo sigue igual.
    /// </summary>
    [Theory]
    [InlineData(CanalPeticion.Local, DisponibilidadAgentes.MensajeDemo)]
    [InlineData(CanalPeticion.Publico, DisponibilidadAgentes.MensajeSoloElPc)]
    public async Task EnLaDemo_NadaLosEnvia_NiLosCambia(CanalPeticion canal, string mensaje)
    {
        using var demo = new FabricaApi("Demo", canal: canal);
        using var http = demo.CreateClient();
        var factory = demo.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        var antes = await FotoAsync(factory);
        Envio borrador, sinConfirmar, pendiente;
        await using (var db = await factory.CreateDbContextAsync(TestContext.Current.CancellationToken))
        {
            borrador = await db.Envios.SingleAsync(e => e.Estado == EstadoEnvio.EsperaTuOk, cancellationToken: TestContext.Current.CancellationToken);
            sinConfirmar = await db.Envios.SingleAsync(e => e.Estado == EstadoEnvio.SinConfirmar, cancellationToken: TestContext.Current.CancellationToken);
            pendiente = await db.Envios.SingleAsync(e => e.Estado == EstadoEnvio.LoTerminasTu, cancellationToken: TestContext.Current.CancellationToken);
        }

        var peticiones = new (string Metodo, string Url, object Cuerpo)[]
        {
            ("POST", $"/api/envios/{borrador.Id}/confirmar", new ConfirmarEnvioRequest(borrador.HashResumen)),
            ("PUT", $"/api/envios/{borrador.Id}/correo", new { para = "otra@example.com", asunto = "Hola", cuerpo = "Hola", adjuntosIds = Array.Empty<int>(), hashResumen = borrador.HashResumen }),
            ("POST", $"/api/envios/{borrador.Id}/cancelar", new { }),
            ("POST", $"/api/envios/{sinConfirmar.Id}/ya-enviada", new { }),
            ("POST", $"/api/envios/{sinConfirmar.Id}/no-salio", new { }),
            ("POST", $"/api/candidaturas/{sinConfirmar.CandidaturaId}/envios", new CrearEnvioRequest(CanalEnvio.Correo)),
            ("POST", $"/api/envios/{pendiente.Id}/ya-la-he-enviado", new YaLaHeEnviadoRequest(pendiente.HashResumen, "Solicitud enviada")),
            ("POST", $"/api/envios/{pendiente.Id}/cancelar", new { })
        };
        foreach (var (metodo, url, cuerpo) in peticiones)
        {
            using var peticion = new HttpRequestMessage(new HttpMethod(metodo), url)
            {
                Content = new StringContent(JsonSerializer.Serialize(cuerpo, FabricaApi.Json), Encoding.UTF8, "application/json")
            };
            using var respuesta = await http.SendAsync(peticion, TestContext.Current.CancellationToken);
            var detalle = (await respuesta.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("detail").GetString();
            Assert.Equal((url, HttpStatusCode.Forbidden, mensaje), (url, respuesta.StatusCode, detalle));
        }

        Assert.Equal(antes, await FotoAsync(factory));
    }

    /// <summary>
    /// La hoja del pendiente por InfoJobs se ve entera (el enlace, el CV con sus bytes y el resumen que se compara al decir
    /// «Ya la he enviado»), pero sin acciones aunque la petición se haga pasar por el PC: lo de la hoja lo pinta el front.
    /// </summary>
    [Theory]
    [InlineData(CanalPeticion.Local)]
    [InlineData(CanalPeticion.Publico)]
    public async Task EnLaDemo_LaHojaDelPendienteSeVe_SinAcciones(CanalPeticion canal)
    {
        using var demo = new FabricaApi("Demo", canal: canal);
        using var http = demo.CreateClient();
        Envio pendiente, porLinkedIn;
        await using (var db = await demo.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken))
        {
            pendiente = await db.Envios.SingleAsync(e => e.Estado == EstadoEnvio.LoTerminasTu, cancellationToken: TestContext.Current.CancellationToken);
            porLinkedIn = await db.Envios.SingleAsync(e => e.Canal == CanalEnvio.LinkedIn, cancellationToken: TestContext.Current.CancellationToken);
        }

        var hoja = (await http.GetFromJsonAsync<HojaSolicitudDto>($"/api/envios/{pendiente.Id}/hoja", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken))!;

        Assert.Equal((pendiente.Id, CanalEnvio.InfoJobs, "https://empleo.example.com/ofertas/4006", (string?)null, 0, 0, pendiente.HashResumen, false),
            (hoja.EnvioId, hoja.Canal, hoja.Enlace, hoja.TextoCarta, hoja.RespuestasHabituales.Count, hoja.Avisos.Count, hoja.HashResumen,
                hoja.PuedeDecirQueLaEnviaste));
        var cv = Assert.Single(hoja.Adjuntos);
        Assert.Equal(("CV_Ejemplo_Persona_NET_FaroNorteSistemas.pdf", TipoAdjunto.Cv,
                new FileInfo(Path.Combine(FabricaApi.CarpetaDatosEjemplo, PreparadorCarpetaDemo.CvDeEjemplo)).Length),
            (cv.Nombre, cv.Tipo, cv.Bytes));
        // La del enviado por LinkedIn también se puede ver, igual de sin acciones.
        var enviada = (await http.GetFromJsonAsync<HojaSolicitudDto>($"/api/envios/{porLinkedIn.Id}/hoja", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken))!;
        Assert.Equal((CanalEnvio.LinkedIn, "https://empleo.example.com/ofertas/4010", false), (enviada.Canal, enviada.Enlace, enviada.PuedeDecirQueLaEnviaste));
    }

    /// <summary>
    /// Lo que deja la demo (la Curriculum y la BD, también los textos de los envíos por portal) pasa el comprobador de datos
    /// personales en modo «carpeta», como en el CI con <c>regenerar-datos-demo.ps1</c>, con los patrones del repositorio.
    /// </summary>
    [Fact]
    public async Task LaSalida_PasaElComprobadorDeDatosPersonales()
    {
        await Sembrador().SembrarAsync(TestContext.Current.CancellationToken);
        // Una copia de la BD (que en los tests es en memoria) con su propio nombre, nunca en la ruta de la BD de la demo.
        await using (var db = CreateContext())
            await db.Database.ExecuteSqlRawAsync("VACUUM INTO {0}", Path.Combine(_raiz, "salida-demo.db"));

        var salida = new StringWriter();
        var codigo = Consola.Ejecutar(["carpeta", _raiz, "--config", Path.Combine(AppContext.BaseDirectory, "datos-personales")], salida, null);

        Assert.Equal([AvisoSinListaPrivada, "Sin datos personales."], salida.ToString().ReplaceLineEndings("\n").TrimEnd('\n').Split('\n'));
        Assert.Equal(0, codigo);
    }

    /// <summary>Lo que dice el comprobador cuando solo busca los patrones genéricos (aquí no hay lista privada).</summary>
    private const string AvisoSinListaPrivada =
        "Aviso: sin lista privada (DATOS_PERSONALES_PRIVADOS o --privados): solo se buscan los patrones genéricos.";

    /// <summary>Los envíos y las candidaturas con todo lo que puede cambiar al enviar, en un texto.</summary>
    private static async Task<string> FotoAsync(IDbContextFactory<AppDbContext> factory)
    {
        await using var db = await factory.CreateDbContextAsync();
        return JsonSerializer.Serialize(new
        {
            Envios = await db.Envios.OrderBy(e => e.Id).Select(e => new { e.Id, e.Estado, e.Destino, e.Asunto, e.Cuerpo, e.AdjuntosJson,
                e.HashResumen, e.FechaEstado, e.ConfirmadoEn, e.FechaEnvio, e.TextoConfirmacion, e.Error }).ToListAsync(),
            Candidaturas = await db.Candidaturas.OrderBy(c => c.Id).Select(c => new { c.Id, c.Estado, c.FechaEnvio }).ToListAsync(),
            Historial = await db.CambiosEstado.CountAsync(),
            Notas = await db.Notas.CountAsync(),
            Recordatorios = await db.Recordatorios.CountAsync()
        });
    }

    public new void Dispose()
    {
        base.Dispose();
        try { Directory.Delete(_raiz, recursive: true); } catch (IOException) { /* temporal: ya lo limpiará el sistema */ }
    }
}
