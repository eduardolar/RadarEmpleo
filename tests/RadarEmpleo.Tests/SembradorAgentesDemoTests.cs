using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Demo;
using RadarEmpleo.Tests.Api;

namespace RadarEmpleo.Tests;

/// <summary>
/// Lo que siembra <see cref="SembradorAgentesDemo"/> (F13, PR 6): las preparaciones Lista, ConFallos y Error con su informe y
/// sus documentos con el hash correcto, las ejecuciones de ejemplo y unas propuestas de perfil que no salen como «el perfil
/// ha cambiado». Con el reloj fijo, una BD en memoria y carpetas temporales.
/// </summary>
public sealed class SembradorAgentesDemoTests : ArnesSqliteTests, IDisposable
{
    private readonly string _raiz = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"radar-agentes-demo-{Guid.NewGuid():N}")).FullName;

    private string Curriculum => Path.Combine(_raiz, "Curriculum");

    private SembradorDemo Sembrador()
    {
        var opciones = new OpcionesDemo(true, Curriculum, FabricaApi.CarpetaDatosEjemplo, Path.Combine(_raiz, "radar-demo.db"));
        return new SembradorDemo(Factory, Reloj, opciones, new PreparadorCarpetaDemo(opciones),
            new ExportadorRadarMd(Factory, new RutasCurriculum(Curriculum), Reloj, NullLogger<ExportadorRadarMd>.Instance));
    }

    [Fact]
    public async Task LaPreparacionLista_TieneSuInformeCompleto_YSusPdfConElHashCorrecto()
    {
        Reloj.AhoraUtc = new DateTime(2026, 12, 2, 7, 0, 0, DateTimeKind.Utc);
        await Sembrador().SembrarAsync(TestContext.Current.CancellationToken);

        await using var db = CreateContext();
        var preparaciones = await db.Preparaciones.Include(p => p.Candidatura).ThenInclude(c => c.Empresa).Include(p => p.Documentos)
            .OrderBy(p => p.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        // Las cuatro últimas son las de los envíos de ejemplo (SembradorEnviosDemo): las del correo, en la carpeta de la semana
        // pasada, y las de los dos por portal, con su canal previsto.
        Assert.Equal([("Pinar Cloud", EstadoPreparacion.Lista, "Semana 2026-11-30 (30 nov - 6 dic)"),
                ("Marea Fintech", EstadoPreparacion.ConFallos, "Semana 2026-11-30 (30 nov - 6 dic)"),
                ("Nubeclara Software", EstadoPreparacion.Error, "Semana 2026-11-30 (30 nov - 6 dic)"),
                ("Sauce Energía", EstadoPreparacion.Lista, "Semana 2026-11-23 (23 - 29 nov)"),
                ("Olivo Consultores", EstadoPreparacion.Lista, "Semana 2026-11-23 (23 - 29 nov)"),
                ("Quimera Games", EstadoPreparacion.Lista, "Semana 2026-11-16 (16 - 22 nov)"),
                ("Faro Norte Sistemas", EstadoPreparacion.Lista, "Semana 2026-11-30 (30 nov - 6 dic)")],
            preparaciones.Select(p => (p.Candidatura.Empresa.Nombre, p.Estado, p.CarpetaSemana)));
        Assert.All(preparaciones, p => Assert.Equal(SembradorAgentesDemo.CvPartida, p.CvPartidaRuta));
        Assert.Equal([2, 1, 1, 1], preparaciones[3..].Select(p => p.Documentos.Count));
        Assert.Equal([null, null, null, null, null, CanalEnvio.LinkedIn, CanalEnvio.InfoJobs], preparaciones.Select(p => p.CanalPrevisto));
        Assert.True(File.Exists(Path.Combine(Curriculum, SembradorAgentesDemo.CvPartida)));

        var lista = preparaciones[0];
        Assert.Equal((VeredictoRevision.Lista, 0, 0.58m, (string?)null), (lista.Veredicto, lista.Vuelta, lista.CosteUsd, lista.Error));
        var informe = InformePreparacion.Leer(lista.InformeRevisorJson)!;
        Assert.Empty(informe.Fallos);
        Assert.Equal(["Se podría citar el proyecto de Azure Functions del portfolio de ejemplo en el resumen."], informe.Sugerencias);
        Assert.Equal([new AvisoAMano(TipoDocumento.CV, "contacto", "El enlace del portfolio es de ejemplo: cámbialo por el tuyo antes de enviar.")],
            informe.RevisarAMano);
        Assert.Equal("[\"Resumen orientado a .NET y a la nube.\",\"Proyecto de ejemplo con Azure Functions el primero.\"]", lista.CambiosJson);

        // Los dos PDF, en la carpeta de la semana, en la ficha y en la preparación, con el hash de lo que hay en el disco.
        Assert.Equal(["Candidaturas/Semana 2026-11-30 (30 nov - 6 dic)/CV_Ejemplo_Persona_NET_PinarCloud.pdf",
                "Candidaturas/Semana 2026-11-30 (30 nov - 6 dic)/Carta_Presentacion_Ejemplo_Persona_PinarCloud.pdf"],
            lista.Documentos.OrderBy(d => d.Id).Select(d => d.RutaRelativa));
        Assert.All(lista.Documentos, d =>
        {
            Assert.Equal((OrigenDocumento.Preparacion, true, lista.CandidaturaId), (d.Origen, d.Vigente, d.CandidaturaId));
            Assert.Equal(TextoCurriculum.Hash(File.ReadAllBytes(Path.Combine(Curriculum, d.RutaRelativa))), d.HashSha256);
        });

        var conFallos = preparaciones[1];
        Assert.Equal((2, VeredictoRevision.Corregir, false), (conFallos.Vuelta, conFallos.Veredicto, conFallos.FallosDeReglas));
        Assert.Equal("Quita «experiencia en banca» del resumen.", Assert.Single(InformePreparacion.Leer(conFallos.InformeRevisorJson)!.Fallos).Arreglo);
        Assert.Empty(conFallos.Documentos);

        var error = preparaciones[2];
        Assert.Equal(("Claude tardó demasiado en redactar el CV. Reinténtalo.", EstadoPreparacion.Redactando, true),
            (error.Error, error.EstadoAlFallar, error.PuedeReintentar));
        Assert.Empty(error.Documentos);
    }

    [Fact]
    public async Task LasEjecuciones_TerminanBien_ConSuResultado_YLasPropuestasNoSalenComoPerfilCambiado()
    {
        await Sembrador().SembrarAsync(TestContext.Current.CancellationToken);

        await using var db = CreateContext();
        var ejecuciones = await db.EjecucionesAgente.Include(e => e.Candidatura).ThenInclude(c => c!.Empresa).OrderBy(e => e.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal([(TareaAgente.AnalizarEncaje, "Nubeclara Software"), (TareaAgente.AnalizarEncaje, "Atalaya Datos"),
                (TareaAgente.Rastreo, null), (TareaAgente.MejorarPerfil, null)],
            ejecuciones.Select(e => (e.Tarea, e.Candidatura?.Empresa.Nombre)));
        Assert.All(ejecuciones, e => Assert.Equal((EstadoEjecucion.Ok, false, false), (e.Estado, e.PerfilCambiado, e.RegistroCambiado)));
        Assert.Equal($"{{\"candidaturaId\":{ejecuciones[0].CandidaturaId}}}", ejecuciones[0].ParametrosJson);
        // Como lo guarda el manejador (los enumerados como texto) y se lee igual.
        var opciones = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
        Assert.StartsWith("{\"encaje\":\"Medio\",", ejecuciones[1].ResultadoJson);
        Assert.Equal(new ResultadoAnalisisEncaje(Encaje.Medio, "Piden dos años con SQL Server.",
                "**Oferta inventada para la demo.**\n\n- Puesto: C# y SQL Server.\n- Modalidad: híbrido en Madrid.\n- Pega: la experiencia con SQL Server."),
            JsonSerializer.Deserialize<ResultadoAnalisisEncaje>(ejecuciones[1].ResultadoJson!, opciones));

        // Las propuestas valen con el perfil de la demo tal cual (es lo que compara PropuestasPerfilService) y su «antes» es
        // la línea del perfil.
        var guardadas = ManejadorMejorarPerfil.LeerGuardado(ejecuciones[3].ResultadoJson)!;
        Assert.Equal(await new LectorCurriculum(new RutasCurriculum(Curriculum)).LeerHashAsync(ArchivoVigilado.Perfil, TestContext.Current.CancellationToken), guardadas.HashPerfil);
        var lineas = File.ReadAllLines(Path.Combine(Curriculum, RutasCurriculum.ArchivoPerfil));
        Assert.All(guardadas.Propuestas, p => Assert.Equal(lineas[p.Linea - 1], p.Antes));
        Assert.Equal([1, 2, 3], guardadas.Propuestas.Select(p => p.Id));
        Assert.Null(guardadas.Aplicadas);
    }

    public static TheoryData<DateTime> Madrugadas => new()
    {
        // Las 03:00 y las 00:05 en Madrid de un miércoles de invierno, y las 03:00 de los días del cambio de hora.
        new DateTime(2026, 12, 2, 2, 0, 0, DateTimeKind.Utc),
        new DateTime(2026, 12, 1, 23, 5, 0, DateTimeKind.Utc),
        new DateTime(2026, 3, 29, 1, 0, 0, DateTimeKind.Utc),
        new DateTime(2026, 10, 25, 2, 0, 0, DateTimeKind.Utc)
    };

    /// <summary>
    /// La demo se vuelve a sembrar cada hora: de madrugada, nada de lo que ya pasó (ejecuciones, preparaciones, cambios de
    /// estado, notas, documentos, recordatorios hechos, rastreos) queda después de ahora, y cada inicio sigue antes de su fin.
    /// </summary>
    [Theory]
    [MemberData(nameof(Madrugadas))]
    public async Task DeMadrugada_NadaDeLoQueYaPasoQuedaEnElFuturo(DateTime ahora)
    {
        Reloj.AhoraUtc = ahora;
        await Sembrador().SembrarAsync(TestContext.Current.CancellationToken);

        await using var db = CreateContext();
        var ejecuciones = await db.EjecucionesAgente.OrderBy(e => e.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        var preparaciones = await db.Preparaciones.OrderBy(p => p.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        var fechas = new List<(string Que, DateTime? Fecha)>();
        fechas.AddRange(ejecuciones.SelectMany(e => new[] { ("ejecución alta", (DateTime?)e.FechaAlta), ("ejecución inicio", e.Inicio),
            ("ejecución fin", e.Fin), ("ejecución proceso", e.InicioProceso) }));
        fechas.AddRange(preparaciones.SelectMany(p => new[] { ("preparación alta", (DateTime?)p.FechaAlta), ("preparación inicio", p.Inicio),
            ("preparación estado", p.FechaEstado), ("preparación fin", p.Fin) }));
        fechas.AddRange((await db.Candidaturas.ToListAsync(cancellationToken: TestContext.Current.CancellationToken)).SelectMany(c => new[] { ("detección", (DateTime?)c.FechaDeteccion),
            ("envío", c.FechaEnvio), ("estado", c.FechaEstado), ("último cambio", c.FechaUltimoCambio) }));
        fechas.AddRange((await db.CambiosEstado.Select(c => c.Fecha).ToListAsync(cancellationToken: TestContext.Current.CancellationToken)).Select(f => ("cambio de estado", (DateTime?)f)));
        fechas.AddRange((await db.Notas.Select(n => n.Fecha).ToListAsync(cancellationToken: TestContext.Current.CancellationToken)).Select(f => ("nota", (DateTime?)f)));
        fechas.AddRange((await db.Documentos.Select(d => d.FechaAlta).ToListAsync(cancellationToken: TestContext.Current.CancellationToken)).Select(f => ("documento", (DateTime?)f)));
        fechas.AddRange((await db.Recordatorios.Select(r => r.FechaHecho).ToListAsync(cancellationToken: TestContext.Current.CancellationToken)).Select(f => ("recordatorio hecho", f)));
        fechas.AddRange((await db.Rastreos.Select(r => r.FechaEscaneo).ToListAsync(cancellationToken: TestContext.Current.CancellationToken)).Select(f => ("escaneo", (DateTime?)f)));
        fechas.AddRange((await db.OfertasRastreo.Select(o => o.FechaEstado).ToListAsync(cancellationToken: TestContext.Current.CancellationToken)).Select(f => ("oferta del rastreo", (DateTime?)f)));
        var envios = await db.Envios.OrderBy(e => e.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        fechas.AddRange(envios.SelectMany(e => new[] { ("envío alta", (DateTime?)e.FechaAlta), ("envío estado", e.FechaEstado),
            ("envío confirmado", e.ConfirmadoEn), ("envío salió", e.FechaEnvio) }));

        Assert.Equal((4, 7, 5), (ejecuciones.Count, preparaciones.Count, envios.Count));
        Assert.DoesNotContain(fechas, f => f.Fecha > ahora);
        // Lo de hoy, adelantado entero: acaba 15 minutos antes de ahora y dura lo mismo (el rastreo, 2 min; el Error, 11).
        var rastreo = ejecuciones[2];
        Assert.Equal((TareaAgente.Rastreo, ahora.AddMinutes(-15), TimeSpan.FromMinutes(2)), (rastreo.Tarea, rastreo.Fin, rastreo.Fin - rastreo.Inicio));
        var error = preparaciones[2];
        Assert.Equal((EstadoPreparacion.Error, ahora.AddMinutes(-15), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(11)),
            (error.Estado, error.Fin, error.Inicio - error.FechaAlta, error.Fin - error.FechaAlta));
        Assert.All(ejecuciones, e => Assert.True(e.FechaAlta <= e.Inicio && e.Inicio <= e.Fin));
        Assert.All(preparaciones, p => Assert.True(p.FechaAlta <= p.Inicio && p.Inicio <= p.Fin));
        // El sin confirmar es de hoy: adelantado entero, como el Error, y siempre después de su preparación.
        var sinConfirmar = envios[2];
        Assert.Equal((EstadoEnvio.SinConfirmar, ahora.AddMinutes(-15), TimeSpan.FromMinutes(8)),
            (sinConfirmar.Estado, sinConfirmar.FechaEstado, sinConfirmar.ConfirmadoEn - sinConfirmar.FechaAlta));
        Assert.All(envios, e => Assert.True(preparaciones.Single(p => p.Id == e.PreparacionId).Fin < e.FechaAlta));
    }

    /// <summary>A media tarde no hace falta adelantar nada: lo de hoy sale a su hora de Madrid.</summary>
    [Fact]
    public async Task AMediaTarde_LoDeHoySaleASuHora()
    {
        Reloj.AhoraUtc = new DateTime(2026, 12, 2, 15, 0, 0, DateTimeKind.Utc);
        await Sembrador().SembrarAsync(TestContext.Current.CancellationToken);

        await using var db = CreateContext();
        var rastreo = await db.EjecucionesAgente.SingleAsync(e => e.Tarea == TareaAgente.Rastreo, cancellationToken: TestContext.Current.CancellationToken);
        var error = await db.Preparaciones.SingleAsync(p => p.Estado == EstadoPreparacion.Error, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((new DateTime(2026, 12, 2, 6, 47, 0, DateTimeKind.Utc), new DateTime(2026, 12, 2, 6, 49, 0, DateTimeKind.Utc)),
            (rastreo.Inicio, rastreo.Fin));
        Assert.Equal((new DateTime(2026, 12, 2, 7, 30, 0, DateTimeKind.Utc), new DateTime(2026, 12, 2, 7, 31, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 2, 7, 41, 0, DateTimeKind.Utc)), (error.FechaAlta, error.Inicio, error.Fin));
    }

    /// <summary>
    /// Por el canal público de la demo: la preparación Lista se lee entera por <c>GET /api/preparaciones/{id}</c> y su PDF se
    /// abre por <c>/api/documentos/{id}/archivo</c>; las propuestas (que la API solo da al PC) no salen como «el perfil ha cambiado».
    /// </summary>
    [Fact]
    public async Task EnLaApiDeLaDemo_LaPreparacionSeLeeEntera_SuPdfSeAbre_YLasPropuestasValen()
    {
        using var demo = new FabricaApi("Demo", canal: CanalPeticion.Publico);
        using var http = demo.CreateClient();

        var respuesta = await http.GetAsync("/api/preparaciones/1", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var lista = (await respuesta.Content.ReadFromJsonAsync<PreparacionDto>(FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken))!;
        Assert.Equal((EstadoPreparacion.Lista, VeredictoRevision.Lista, 2), (lista.Estado, lista.Veredicto, lista.Documentos.Count));
        Assert.Equal(["Se podría citar el proyecto de Azure Functions del portfolio de ejemplo en el resumen."], lista.Sugerencias);
        Assert.Equal([new AvisoAManoDto(TipoDocumento.CV, "contacto", "El enlace del portfolio es de ejemplo: cámbialo por el tuyo antes de enviar.")],
            lista.RevisarAMano);
        Assert.Equal(["Resumen orientado a .NET y a la nube.", "Proyecto de ejemplo con Azure Functions el primero."], lista.Cambios);
        Assert.Equal(["Las prácticas con APIs REST cubren la parte de integraciones."], lista.Puentes);
        Assert.Equal(["¿La oferta pide carné de conducir? No lo dice."], lista.Dudas);
        Assert.All(lista.Documentos, d => Assert.StartsWith("Candidaturas/Semana ", d.RutaRelativa));

        var cv = lista.Documentos.Single(d => d.Tipo == TipoDocumento.CV);
        using var pdf = await http.GetAsync($"/api/documentos/{cv.Id}/archivo", TestContext.Current.CancellationToken);
        Assert.Equal((HttpStatusCode.OK, "application/pdf"), (pdf.StatusCode, pdf.Content.Headers.ContentType?.MediaType));
        Assert.Equal(File.ReadAllBytes(Path.Combine(FabricaApi.CarpetaDatosEjemplo, PreparadorCarpetaDemo.CvDeEjemplo)), await pdf.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));

        using var ambito = demo.Services.CreateScope();
        var propuestas = (await ambito.ServiceProvider.GetRequiredService<PropuestasPerfilService>().ObtenerAsync(null, null, TestContext.Current.CancellationToken))!;
        Assert.Equal((false, true, (string?)null, 3), (propuestas.PerfilCambiado, propuestas.Aplicables, propuestas.MotivoNoAplicables, propuestas.Propuestas.Count));
    }

    public new void Dispose()
    {
        base.Dispose();
        try { Directory.Delete(_raiz, recursive: true); } catch (IOException) { /* temporal: ya lo limpiará el sistema */ }
    }
}
