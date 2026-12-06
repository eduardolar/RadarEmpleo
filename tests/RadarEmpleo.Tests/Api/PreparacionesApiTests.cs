using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using RadarEmpleo.Api.Configuracion;
using RadarEmpleo.Api.Controllers;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// <c>/api/candidaturas/{id}/preparaciones</c> y <c>/api/preparaciones</c> con una BD y una Curriculum temporales y un reloj
/// fijo. Sin procesador: las ejecuciones se quedan en cola y nada se lanza (ni Claude ni Word). Redactar lleva un manejador
/// de prueba que solo existe para poder encolarla.
/// </summary>
public sealed class PreparacionesApiTests
{
    /// <summary>Miércoles 02/12/2026, 11:00 en Madrid: la semana es la del lunes 30/11.</summary>
    private static readonly DateTime Ahora = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);

    private const string Semana = "Semana 2026-11-30 (30 nov - 6 dic)";
    private const string SemanaPasada = "Candidaturas/Semana 2026-11-23 (23 - 29 nov)";
    private const string CvNet = SemanaPasada + "/CV_Ejemplo_Persona_NET_Viejo.docx";
    private const string CvAngular = SemanaPasada + "/CV_Ejemplo_Persona_Angular_Otra.docx";

    /// <summary>Redactar sin hacer nada: sin manejador no se podría encolar, y el procesador no está.</summary>
    private sealed class RedactarDePrueba : IManejadorTarea
    {
        public DefinicionTarea Definicion => DefinicionesTareas.Redactar;
        public Task<bool> ValidarAsync(int? candidaturaId, CancellationToken cancelacion) => Task.FromResult(true);
        public Task<PreparacionTarea> ConstruirAsync(EjecucionAgente ejecucion, ContextoTarea contexto, CancellationToken cancelacion) =>
            throw new NotSupportedException();
        public Task<ResultadoTarea> AplicarAsync(EjecucionAgente ejecucion, RespuestaClaude respuesta, CancellationToken cancelacion) =>
            throw new NotSupportedException();
    }

    /// <summary>Hace fallar el guardado que añade una entidad de ese tipo con la excepción que se le dé.</summary>
    private sealed class FalloAlGuardar<T>(Func<Exception> fallo) : SaveChangesInterceptor where T : class
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default) =>
            eventData.Context!.ChangeTracker.Entries<T>().Any(e => e.State == EntityState.Added)
                ? throw fallo()
                : base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    /// <summary>Un lector de Curriculum que no puede leer la carpeta.</summary>
    private sealed class LectorQueFalla : ILectorCurriculum
    {
        public IReadOnlyList<ArchivoDisponible> LeerDocumentosDisponibles() => throw new IOException("Bloqueada.");
        public Task<string> LeerRegistroAsync(CancellationToken cancelacion = default) => throw new NotSupportedException();
        public Task<TextoLeido> LeerRegistroConFechaAsync(CancellationToken cancelacion = default) => throw new NotSupportedException();
        public Task<TextoLeido> LeerPerfilAsync(CancellationToken cancelacion = default) => throw new NotSupportedException();
        public Task<string?> LeerHashAsync(ArchivoVigilado archivo, CancellationToken cancelacion = default) => throw new NotSupportedException();
        public DocumentoLeido? LeerDocumento(string rutaRelativa) => throw new NotSupportedException();
        public Task<InformesRastreo> LeerInformesRastreoAsync(CancellationToken cancelacion = default) => throw new NotSupportedException();
    }

    /// <param name="cvs">Deja en Curriculum los CV de partida de prueba.</param>
    /// <param name="tomarCola">Toma la cola como al arrancar; sin ella, los agentes «todavía no están listos».</param>
    /// <param name="fallo">Un interceptor de la BD, para hacer fallar un guardado.</param>
    private static FabricaApi Fabrica(CanalPeticion canal = CanalPeticion.Local, bool agentes = true, string persona = "Ejemplo_Persona",
        string? carpeta = null, string topeDiario = "15", bool cvs = true, bool tomarCola = true, IInterceptor? fallo = null,
        ILectorCurriculum? lector = null)
    {
        var fabrica = new FabricaApi(carpetaCurriculum: carpeta, canal: canal, agentes: agentes,
            configuracion: new Dictionary<string, string?>
            {
                ["Preparacion:NombreArchivos"] = persona,
                ["Agentes:TopeGastoDiarioUsd"] = topeDiario
            },
            servicios: s =>
            {
                // La cola (ProcesadorEjecuciones) se registra con una fábrica que en la demo no la construye: se quita ese registro,
                // exactamente uno.
                s.Remove(Assert.Single(s, d => d.ServiceType == typeof(IHostedService)
                    && d.ImplementationFactory?.Method == typeof(ConfiguracionDemo).GetMethod(nameof(ConfiguracionDemo.ColaDeAgentes))));
                s.AddScoped<IManejadorTarea, RedactarDePrueba>();
                s.RemoveAll<IClock>();
                s.AddSingleton<IClock>(new RelojFijo(Ahora));
                if (fallo is not null) s.ConfigureDbContext<AppDbContext>((_, o) => o.AddInterceptors(fallo));
                if (lector is not null)
                {
                    s.RemoveAll<ILectorCurriculum>();
                    s.AddSingleton(lector);
                }
            });
        // Sin el procesador, la cola solo la toma Program.cs al revisar los correos a medias: se suelta para probar «los
        // agentes todavía no están listos», o se asegura, como al arrancar.
        if (tomarCola) Assert.True(fabrica.Services.GetRequiredService<GuardiaCola>().Intentar());
        else fabrica.Services.GetRequiredService<GuardiaCola>().Dispose();
        if (cvs && Directory.Exists(fabrica.CarpetaCurriculum))
        {
            Escribir(fabrica, CvNet, Ahora.AddDays(-5));
            Escribir(fabrica, SemanaPasada + "/Carta_Presentacion_Ejemplo_Persona_Viejo.docx", Ahora.AddDays(-5));
            Escribir(fabrica, CvAngular, Ahora.AddDays(-2));
            // Ya hay un CV de esta empresa en la semana: los nombres previstos llevan «_2».
            Escribir(fabrica, $"Candidaturas/{Semana}/CV_Ejemplo_Persona_NET_AcmeSoftware.pdf", Ahora.AddHours(-1));
        }
        return fabrica;
    }

    private static void Escribir(FabricaApi fabrica, string relativa, DateTime fecha)
    {
        var ruta = Path.Combine(fabrica.CarpetaCurriculum, relativa);
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        File.WriteAllText(ruta, "x");
        File.SetLastWriteTimeUtc(ruta, fecha);
    }

    private static async Task<AppDbContext> BdAsync(FabricaApi fabrica) =>
        await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();

    private static async Task<int> CandidaturaAsync(FabricaApi fabrica, string puesto = "Desarrollador .NET", bool analizada = true,
        Action<Candidatura>? cambiar = null)
    {
        await using var db = await BdAsync(fabrica);
        var candidatura = Candidatura.Nueva(new Empresa { Nombre = "Acme Software", NombreNormalizado = "acme software" }, puesto, Ahora, Origen.Manual);
        if (analizada)
        {
            candidatura.Encaje = Encaje.Alto;
            candidatura.Analisis = "Encaja por .NET y Angular.";
        }
        cambiar?.Invoke(candidatura);
        db.Candidaturas.Add(candidatura);
        await db.SaveChangesAsync();
        return candidatura.Id;
    }

    /// <summary>Una preparación guardada a mano, cambiada con <paramref name="cambiar"/> (en cola si no).</summary>
    private static async Task<int> PreparacionAsync(FabricaApi fabrica, int candidaturaId, Action<Preparacion>? cambiar = null,
        decimal? gastado = null)
    {
        await using var db = await BdAsync(fabrica);
        var preparacion = Preparacion.Nueva(candidaturaId, CvNet, "NET", true, Semana, Ahora);
        cambiar?.Invoke(preparacion);
        db.Preparaciones.Add(preparacion);
        await db.SaveChangesAsync();
        if (gastado is { } coste)
        {
            var ejecucion = EjecucionAgente.Nueva(TareaAgente.Redactar, "{}", 1m, 480, null, Ahora, candidaturaId);
            ejecucion.PreparacionId = preparacion.Id;
            ejecucion.Paso = 1;
            ejecucion.Empezar(Ahora, null, null);
            ejecucion.Fallar(Ahora, "Falló.", coste);
            db.EjecucionesAgente.Add(ejecucion);
            await db.SaveChangesAsync();
        }
        return preparacion.Id;
    }

    private static Task<HttpResponseMessage> PostJson(HttpClient http, string url, object? cuerpo = null) =>
        http.PostAsync(url, new StringContent(JsonSerializer.Serialize(cuerpo ?? new { }), Encoding.UTF8, "application/json"));

    private static Task<HttpResponseMessage> Preparar(HttpClient http, int candidaturaId, string ruta = CvNet, string stack = "NET",
        bool conCarta = true) =>
        PostJson(http, $"/api/candidaturas/{candidaturaId}/preparaciones", new { rutaCvPartida = ruta, stack, conCarta });

    private static async Task<JsonElement> LeerAsync(HttpResponseMessage respuesta, HttpStatusCode codigo)
    {
        Assert.Equal(codigo, respuesta.StatusCode);
        return await respuesta.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>Un 409 con ese código y ese texto, y sin más extensiones que las esperadas.</summary>
    private static async Task<JsonElement> Conflicto(HttpResponseMessage respuesta, string codigo, string detalle)
    {
        var problema = await LeerAsync(respuesta, HttpStatusCode.Conflict);
        Assert.Equal(codigo, problema.GetProperty("codigo").GetString());
        Assert.Equal(detalle, problema.GetProperty("detail").GetString());
        return problema;
    }

    [Fact]
    public async Task Opciones_ConAnalisis_ProponeElCvDelStackDelPuestoConSuCartaYLosNombresSinPisarNada()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var id = await CandidaturaAsync(fabrica);

        var o = await LeerAsync(await http.GetAsync($"/api/candidaturas/{id}/preparaciones/opciones", TestContext.Current.CancellationToken), HttpStatusCode.OK);

        Assert.True(o.GetProperty("puedePreparar").GetBoolean());
        Assert.Equal(JsonValueKind.Null, o.GetProperty("motivo").ValueKind);
        Assert.Equal([(CvNet, true), (CvAngular, false)], o.GetProperty("cvsPartida").EnumerateArray()
            .Select(c => (c.GetProperty("rutaRelativa").GetString(), c.GetProperty("tieneCarta").GetBoolean())));
        var primero = o.GetProperty("cvsPartida")[0];
        Assert.Equal(("CV_Ejemplo_Persona_NET_Viejo.docx", SemanaPasada, Ahora.AddDays(-5)),
            (primero.GetProperty("nombreArchivo").GetString(), primero.GetProperty("carpeta").GetString(), primero.GetProperty("fechaModificacion").GetDateTime()));
        Assert.Equal(CvNet, o.GetProperty("rutaCvSugerida").GetString());
        Assert.Equal("NET", o.GetProperty("stackSugerido").GetString());
        Assert.True(o.GetProperty("conCartaSugerida").GetBoolean());
        Assert.True(o.GetProperty("encajeAnalizado").GetBoolean());
        Assert.Equal(JsonValueKind.Null, o.GetProperty("preparacionActivaId").ValueKind);
        var nombres = o.GetProperty("nombresPrevistos");
        Assert.Equal((Semana, "CV_Ejemplo_Persona_NET_AcmeSoftware_2", "Carta_Presentacion_Ejemplo_Persona_AcmeSoftware_2"),
            (nombres.GetProperty("carpetaSemana").GetString(), nombres.GetProperty("cv").GetString(), nombres.GetProperty("carta").GetString()));
    }

    [Fact]
    public async Task Opciones_UnCvConElStackDeDosPalabras_TieneSuCarta()
    {
        using var fabrica = Fabrica(cvs: false);
        using var http = fabrica.CreateClient();
        var id = await CandidaturaAsync(fabrica);
        const string Cv = SemanaPasada + "/CV_Ejemplo_Persona_Java_Angular_Viejo.docx";
        Escribir(fabrica, Cv, Ahora.AddDays(-5));
        Escribir(fabrica, SemanaPasada + "/Carta_Presentacion_Ejemplo_Persona_Viejo.docx", Ahora.AddDays(-5));

        var o = await LeerAsync(await http.GetAsync($"/api/candidaturas/{id}/preparaciones/opciones", TestContext.Current.CancellationToken), HttpStatusCode.OK);

        Assert.Equal([(Cv, true)], o.GetProperty("cvsPartida").EnumerateArray()
            .Select(c => (c.GetProperty("rutaRelativa").GetString(), c.GetProperty("tieneCarta").GetBoolean())));
        Assert.True(o.GetProperty("conCartaSugerida").GetBoolean());
    }

    [Fact]
    public async Task Opciones_SinAnalisisNiStackEnElPuesto_NoDejaYElNombreVaSinStack()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var id = await CandidaturaAsync(fabrica, "Backend developer", analizada: false);

        var o = await LeerAsync(await http.GetAsync($"/api/candidaturas/{id}/preparaciones/opciones", TestContext.Current.CancellationToken), HttpStatusCode.OK);

        Assert.False(o.GetProperty("puedePreparar").GetBoolean());
        Assert.Equal(PreparacionesService.MensajeSinAnalisis, o.GetProperty("motivo").GetString());
        Assert.False(o.GetProperty("encajeAnalizado").GetBoolean());
        Assert.Equal(JsonValueKind.Null, o.GetProperty("stackSugerido").ValueKind);
        // Sin stack, el más nuevo y sin carta (no tiene la suya al lado).
        Assert.Equal(CvAngular, o.GetProperty("rutaCvSugerida").GetString());
        Assert.False(o.GetProperty("conCartaSugerida").GetBoolean());
        Assert.Equal("CV_Ejemplo_Persona_AcmeSoftware", o.GetProperty("nombresPrevistos").GetProperty("cv").GetString());
    }

    [Fact]
    public async Task Preparar_Da202ConLaPreparacionEnColaYEncolaSuPrimerPaso()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var id = await CandidaturaAsync(fabrica);

        var respuesta = await Preparar(http, id, stack: "  NET ");
        var p = await LeerAsync(respuesta, HttpStatusCode.Accepted);

        var prepId = p.GetProperty("id").GetInt32();
        Assert.Equal($"/api/preparaciones/{prepId}", respuesta.Headers.Location?.AbsolutePath);
        Assert.Equal((id, "EnCola", true, 0, 0, 2), (p.GetProperty("candidaturaId").GetInt32(), p.GetProperty("estado").GetString(),
            p.GetProperty("activa").GetBoolean(), p.GetProperty("paso").GetInt32(), p.GetProperty("vuelta").GetInt32(), p.GetProperty("vueltasMaximas").GetInt32()));
        Assert.Equal((CvNet, "NET", true, Semana), (p.GetProperty("cvPartidaRuta").GetString(), p.GetProperty("stack").GetString(),
            p.GetProperty("conCarta").GetBoolean(), p.GetProperty("carpetaSemana").GetString()));
        Assert.Equal((true, false, false), (p.GetProperty("puedeCancelar").GetBoolean(), p.GetProperty("puedeReintentar").GetBoolean(),
            p.GetProperty("puedeUsarIgualmente").GetBoolean()));
        Assert.Equal(0, p.GetProperty("fallos").GetArrayLength() + p.GetProperty("documentos").GetArrayLength() + p.GetProperty("cambios").GetArrayLength());
        Assert.Equal(Ahora, p.GetProperty("fechaAlta").GetDateTime());

        await using var db = await BdAsync(fabrica);
        var ejecucion = Assert.Single(db.EjecucionesAgente);
        Assert.Equal((TareaAgente.Redactar, EstadoEjecucion.EnCola, prepId, 1), (ejecucion.Tarea, ejecucion.Estado, ejecucion.PreparacionId, ejecucion.Paso));
        // Y ya se puede ver y listar.
        Assert.Equal(prepId, (await LeerAsync(await http.GetAsync($"/api/preparaciones/{prepId}", TestContext.Current.CancellationToken), HttpStatusCode.OK)).GetProperty("id").GetInt32());
        Assert.Equal([prepId], (await LeerAsync(await http.GetAsync($"/api/candidaturas/{id}/preparaciones", TestContext.Current.CancellationToken), HttpStatusCode.OK))
            .EnumerateArray().Select(e => e.GetProperty("id").GetInt32()));
    }

    [Fact]
    public async Task Preparar_ConUnaEnMarcha_Da409ConSuIdYNoCreaOtra()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var id = await CandidaturaAsync(fabrica);
        var primera = (await LeerAsync(await Preparar(http, id), HttpStatusCode.Accepted)).GetProperty("id").GetInt32();

        var problema = await Conflicto(await Preparar(http, id, CvAngular, "Angular"), CodigosPreparacion.Activa, PreparacionesService.MensajeActiva);

        Assert.Equal(primera, problema.GetProperty("preparacionActivaId").GetInt32());
        var o = await LeerAsync(await http.GetAsync($"/api/candidaturas/{id}/preparaciones/opciones", TestContext.Current.CancellationToken), HttpStatusCode.OK);
        Assert.Equal((false, PreparacionesService.MensajeActiva, primera),
            (o.GetProperty("puedePreparar").GetBoolean(), o.GetProperty("motivo").GetString(), o.GetProperty("preparacionActivaId").GetInt32()));
        await using var db = await BdAsync(fabrica);
        Assert.Single(db.Preparaciones);
        Assert.Single(db.EjecucionesAgente);
    }

    /// <summary>Lo que impide prepararla y también reintentar.</summary>
    public static TheoryData<string, string> ImpedimentosDeLaCandidatura => new()
    {
        { CodigosPreparacion.CandidaturaNoDetectada, PreparacionesService.MensajeNoDetectada },
        { CodigosPreparacion.SinAnalisisEncaje, PreparacionesService.MensajeSinAnalisis },
        { CodigosPreparacion.OfertaCerrada, PreparacionesService.MensajeOfertaCerrada },
        { CodigosPreparacion.SinNombreArchivos, NombresCandidatura.MensajeSinPersona },
        { CodigosPreparacion.SinCarpetaCurriculum, RutasCurriculum.MensajeSinCarpeta },
    };

    public static TheoryData<string, string> Impedimentos
    {
        get
        {
            var datos = new TheoryData<string, string>();
            foreach (var fila in ImpedimentosDeLaCandidatura) datos.Add(fila.Data.Item1, fila.Data.Item2);
            datos.Add(CodigosPreparacion.SinCvPartida, PreparacionesService.MensajeSinCvPartida);
            datos.Add(CodigosPreparacion.CvsIlegibles, PreparacionesService.MensajeCvsIlegibles);
            datos.Add(CodigosPreparacion.TopeDiario, MensajesEjecucion.TopeDiario);
            datos.Add(CodigosPreparacion.AgentesNoDisponibles, MensajesEjecucion.ColaSinArrancar);
            return datos;
        }
    }

    /// <summary>Una API en la que <paramref name="codigo"/> impide preparar.</summary>
    private static FabricaApi FabricaImpedida(string codigo) => Fabrica(
        persona: codigo == CodigosPreparacion.SinNombreArchivos ? "" : "Ejemplo_Persona",
        carpeta: codigo == CodigosPreparacion.SinCarpetaCurriculum ? "" : null,
        topeDiario: codigo == CodigosPreparacion.TopeDiario ? "0.5" : "15",
        cvs: codigo != CodigosPreparacion.SinCvPartida,
        tomarCola: codigo != CodigosPreparacion.AgentesNoDisponibles,
        lector: codigo == CodigosPreparacion.CvsIlegibles ? new LectorQueFalla() : null);

    /// <summary>Una candidatura a la que <paramref name="codigo"/> impide prepararla.</summary>
    private static async Task<int> CandidaturaImpedidaAsync(FabricaApi fabrica, string codigo)
    {
        var id = await CandidaturaAsync(fabrica, analizada: codigo != CodigosPreparacion.SinAnalisisEncaje,
            cambiar: c => { if (codigo == CodigosPreparacion.CandidaturaNoDetectada) c.CambiarEstado(EstadoCandidatura.Enviada, Ahora, Origen.Manual); });
        if (codigo == CodigosPreparacion.OfertaCerrada)
        {
            await using var db = await BdAsync(fabrica);
            var analisis = EjecucionAgente.Nueva(TareaAgente.AnalizarEncaje, "{}", 0.5m, 300, null, Ahora, id);
            analisis.Empezar(Ahora, null, null);
            analisis.Terminar(Ahora, 0m, 0, null, "Cerrada.", """{"estadoOferta":"Cerrada","motivoOferta":"404","ofertaLeida":false}""", null, null);
            db.EjecucionesAgente.Add(analisis);
            await db.SaveChangesAsync();
        }
        return id;
    }

    [Theory]
    [MemberData(nameof(Impedimentos))]
    public async Task Preparar_SiNoSePuede_Da409ConSuCodigoYNoDejaNada(string codigo, string detalle)
    {
        using var fabrica = FabricaImpedida(codigo);
        using var http = fabrica.CreateClient();
        var id = await CandidaturaImpedidaAsync(fabrica, codigo);

        await Conflicto(await Preparar(http, id), codigo, detalle);

        if (codigo is not (CodigosPreparacion.TopeDiario or CodigosPreparacion.AgentesNoDisponibles))
        {
            var o = await LeerAsync(await http.GetAsync($"/api/candidaturas/{id}/preparaciones/opciones", TestContext.Current.CancellationToken), HttpStatusCode.OK);
            Assert.Equal((false, detalle), (o.GetProperty("puedePreparar").GetBoolean(), o.GetProperty("motivo").GetString()));
        }
        await using var bd = await BdAsync(fabrica);
        Assert.Empty(bd.Preparaciones);
        Assert.Empty(bd.EjecucionesAgente.Where(e => e.Tarea == TareaAgente.Redactar));
    }

    [Theory]
    [MemberData(nameof(ImpedimentosDeLaCandidatura))]
    public async Task Reintentar_SiLaCandidaturaYaNoSePuedePreparar_Da409ConSuCodigoYNoCambiaNada(string codigo, string detalle)
    {
        using var fabrica = FabricaImpedida(codigo);
        using var http = fabrica.CreateClient();
        var id = await CandidaturaImpedidaAsync(fabrica, codigo);
        var prep = await PreparacionAsync(fabrica, id, p => p.Fallar(Ahora, "Falló."));

        await Conflicto(await PostJson(http, $"/api/preparaciones/{prep}/reintentar"), codigo, detalle);

        Assert.Equal("Error", (await LeerAsync(await http.GetAsync($"/api/preparaciones/{prep}", TestContext.Current.CancellationToken), HttpStatusCode.OK)).GetProperty("estado").GetString());
        await using var db = await BdAsync(fabrica);
        Assert.Empty(db.EjecucionesAgente.Where(e => e.Tarea == TareaAgente.Redactar));
    }

    [Fact]
    public async Task Opciones_ConTodosLosSufijosOcupados_NoDejaPrepararYEnseñaLosNombresSinSufijo()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var id = await CandidaturaAsync(fabrica);
        for (var n = 2; n <= NombresCandidatura.SufijoMaximo; n++)
            Escribir(fabrica, $"Candidaturas/{Semana}/CV_Ejemplo_Persona_NET_AcmeSoftware_{n}.pdf", Ahora.AddHours(-1));

        var o = await LeerAsync(await http.GetAsync($"/api/candidaturas/{id}/preparaciones/opciones", TestContext.Current.CancellationToken), HttpStatusCode.OK);

        Assert.Equal((false, "Ya hay 99 versiones de esta candidatura en la carpeta de la semana. Aparta alguna y vuelve a intentarlo."),
            (o.GetProperty("puedePreparar").GetBoolean(), o.GetProperty("motivo").GetString()));
        Assert.Equal("CV_Ejemplo_Persona_NET_AcmeSoftware", o.GetProperty("nombresPrevistos").GetProperty("cv").GetString());
        await Conflicto(await Preparar(http, id), CodigosPreparacion.SinNombreLibre, o.GetProperty("motivo").GetString()!);
    }

    [Fact]
    public async Task Preparar_ConCartaYUnCvSinLaSuya_Da400EnConCartaSinCrearNada()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var id = await CandidaturaAsync(fabrica);

        var problema = await LeerAsync(await Preparar(http, id, CvAngular, "Angular"), HttpStatusCode.BadRequest);

        Assert.Equal([PreparacionesService.MensajeSinCarta],
            problema.GetProperty("errors").GetProperty(PreparacionesService.CampoConCarta).EnumerateArray().Select(e => e.GetString()));
        await using (var db = await BdAsync(fabrica))
            Assert.Empty(db.Preparaciones);
        // Sin carta, el mismo CV sí vale.
        await LeerAsync(await Preparar(http, id, CvAngular, "Angular", conCarta: false), HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task Preparar_SiFallaAlEncolarPorOtraCosa_NoDejaLaPreparacion()
    {
        using var fabrica = Fabrica(fallo: new FalloAlGuardar<EjecucionAgente>(() => new DbUpdateException("Disco lleno.")));
        using var http = fabrica.CreateClient();
        var id = await CandidaturaAsync(fabrica);

        var problema = await LeerAsync(await Preparar(http, id), HttpStatusCode.InternalServerError);

        Assert.DoesNotContain("Disco", problema.GetRawText());
        await using var db = await BdAsync(fabrica);
        Assert.Empty(db.Preparaciones);
        Assert.Empty(db.EjecucionesAgente);
    }

    [Fact]
    public async Task Preparar_SiChocaConOtraQueYaHaTerminado_Da409DeQueHaCambiado()
    {
        // El índice de «una activa» salta, pero al mirar ya no hay ninguna en marcha.
        using var fabrica = Fabrica(fallo: new FalloAlGuardar<Preparacion>(() =>
            new DbUpdateException("Choque.", new SqliteException("UNIQUE constraint failed: Preparaciones.CandidaturaId", 19, 2067))));
        using var http = fabrica.CreateClient();
        var id = await CandidaturaAsync(fabrica);

        var problema = await Conflicto(await Preparar(http, id), CodigosPreparacion.Cambiada, OrquestadorPreparacion.MensajeCambiada);

        Assert.False(problema.TryGetProperty("preparacionActivaId", out _));
    }

    [Fact]
    public async Task Reintentar_ConUnPasoTodaviaEnLaCola_Da409DeQueHaCambiado()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var id = await CandidaturaAsync(fabrica);
        var prep = await PreparacionAsync(fabrica, id, p => p.Fallar(Ahora, "Falló."));
        await using (var db = await BdAsync(fabrica))
        {
            var viva = EjecucionAgente.Nueva(TareaAgente.Redactar, "{}", 1m, 480, null, Ahora, id);
            viva.PreparacionId = prep;
            viva.Paso = 1;
            db.EjecucionesAgente.Add(viva);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await Conflicto(await PostJson(http, $"/api/preparaciones/{prep}/reintentar"), CodigosPreparacion.Cambiada,
            OrquestadorPreparacion.MensajePasoEnMarcha);

        Assert.Equal("Error", (await LeerAsync(await http.GetAsync($"/api/preparaciones/{prep}", TestContext.Current.CancellationToken), HttpStatusCode.OK)).GetProperty("estado").GetString());
    }

    [Theory]
    [InlineData("C#")]
    [InlineData("NET Core")]
    [InlineData("Ángular")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTU")]
    public async Task Preparar_ConUnStackQueNoVale_Da400EnElCampo(string stack)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var id = await CandidaturaAsync(fabrica);

        var problema = await LeerAsync(await Preparar(http, id, stack: stack), HttpStatusCode.BadRequest);

        Assert.True(problema.GetProperty("errors").TryGetProperty(NombresCandidatura.CampoStack, out _));
        await using var db = await BdAsync(fabrica);
        Assert.Empty(db.Preparaciones);
    }

    [Theory]
    [InlineData("../fuera/CV_Ejemplo_Persona_NET_Viejo.docx")]
    [InlineData(SemanaPasada + "/../../CV_Ejemplo_Persona_NET_Viejo.docx")]
    [InlineData("C:/Users/CV_Ejemplo_Persona_NET_Viejo.docx")]
    [InlineData(SemanaPasada + "/Carta_Presentacion_Ejemplo_Persona_Viejo.docx")]
    [InlineData("Candidaturas/" + Semana + "/CV_Ejemplo_Persona_NET_AcmeSoftware.pdf")]
    [InlineData("candidaturas/semana 2026-11-23 (23 - 29 nov)/cv_ejemplo_persona_net_viejo.docx")]
    public async Task Preparar_ConUnCvQueNoSeOfrece_Da400EnElCampo(string ruta)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var id = await CandidaturaAsync(fabrica);

        var problema = await LeerAsync(await Preparar(http, id, ruta), HttpStatusCode.BadRequest);

        Assert.Equal([PreparacionesService.MensajeCvNoOfrecido],
            problema.GetProperty("errors").GetProperty(PreparacionesService.CampoRutaCvPartida).EnumerateArray().Select(e => e.GetString()));
        await using var db = await BdAsync(fabrica);
        Assert.Empty(db.Preparaciones);
    }

    /// <summary>Lleva una preparación en cola hasta ConFallos: redacta, y el revisor la rechaza tres veces.</summary>
    private static void HastaConFallos(Preparacion p)
    {
        p.EmpezarRedaccion(Ahora);
        for (var vuelta = 0; vuelta <= Preparacion.CorreccionesAutomaticas; vuelta++)
        {
            p.PasarARevision(Ahora, null, null, null);
            p.AnotarFallos(Ahora, """{"fallos":[],"sugerencias":[]}""");
        }
    }

    [Theory]
    [InlineData("Error")]
    [InlineData("ConFallos")]
    public async Task Reintentar_SinSitioEnElTopeDeLaPreparacion_Da409YNoCambiaNada(string estado)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var id = await CandidaturaAsync(fabrica);
        // 4,00 gastados + 1,00 de Redactar > 4,50.
        var prep = await PreparacionAsync(fabrica, id, estado == "Error" ? p => p.Fallar(Ahora, "Falló.") : HastaConFallos, gastado: 4.00m);

        await Conflicto(await PostJson(http, $"/api/preparaciones/{prep}/reintentar"), CodigosPreparacion.TopePreparacion, MensajesEjecucion.TopePreparacion);

        var p = await LeerAsync(await http.GetAsync($"/api/preparaciones/{prep}", TestContext.Current.CancellationToken), HttpStatusCode.OK);
        Assert.Equal((estado, true), (p.GetProperty("estado").GetString(), p.GetProperty("puedeReintentar").GetBoolean()));
        await using var db = await BdAsync(fabrica);
        Assert.Single(db.EjecucionesAgente);
    }

    [Fact]
    public async Task Reintentar_EnError_VuelveAlPasoQueFalloConElMismoId()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var id = await CandidaturaAsync(fabrica);
        var prep = await PreparacionAsync(fabrica, id, p => p.Fallar(Ahora, "Falló."), gastado: 0.50m);

        var p = await LeerAsync(await PostJson(http, $"/api/preparaciones/{prep}/reintentar"), HttpStatusCode.OK);

        Assert.Equal((prep, "EnCola", true), (p.GetProperty("id").GetInt32(), p.GetProperty("estado").GetString(), p.GetProperty("activa").GetBoolean()));
        Assert.Equal(JsonValueKind.Null, p.GetProperty("error").ValueKind);
        // Ya en marcha no se puede reintentar otra vez.
        await Conflicto(await PostJson(http, $"/api/preparaciones/{prep}/reintentar"), CodigosPreparacion.NoReintentable, Preparacion.MensajeNoReintentable);
        await using var db = await BdAsync(fabrica);
        Assert.Equal(1, db.EjecucionesAgente.Count(e => e.Estado == EstadoEjecucion.EnCola && e.PreparacionId == prep));
    }

    [Fact]
    public async Task Cancelar_LaDejaCanceladaConSuPasoYUnaSegundaVezDa409()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var id = await CandidaturaAsync(fabrica);
        var prep = (await LeerAsync(await Preparar(http, id), HttpStatusCode.Accepted)).GetProperty("id").GetInt32();

        var p = await LeerAsync(await PostJson(http, $"/api/preparaciones/{prep}/cancelar"), HttpStatusCode.OK);

        Assert.Equal(("Cancelada", false, false), (p.GetProperty("estado").GetString(), p.GetProperty("activa").GetBoolean(), p.GetProperty("puedeCancelar").GetBoolean()));
        await using (var db = await BdAsync(fabrica))
            Assert.Equal(EstadoEjecucion.Cancelada, Assert.Single(db.EjecucionesAgente).Estado);
        await Conflicto(await PostJson(http, $"/api/preparaciones/{prep}/cancelar"), CodigosPreparacion.NoActiva, PreparacionesService.MensajeNoActiva);
        // Y ya se puede pedir otra: la lista va de la más nueva a la más vieja.
        var nueva = (await LeerAsync(await Preparar(http, id), HttpStatusCode.Accepted)).GetProperty("id").GetInt32();
        Assert.Equal([nueva, prep], (await LeerAsync(await http.GetAsync($"/api/candidaturas/{id}/preparaciones", TestContext.Current.CancellationToken), HttpStatusCode.OK))
            .EnumerateArray().Select(e => e.GetProperty("id").GetInt32()));
    }

    [Fact]
    public async Task Obtener_ConLaRevision_TraeLosFallosLasSugerenciasYLoQueHaCambiado()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var id = await CandidaturaAsync(fabrica);
        var prep = await PreparacionAsync(fabrica, id, p =>
        {
            p.EmpezarRedaccion(Ahora);
            p.PasarARevision(Ahora, """["Titular con .NET"]""", """["Docker en el TFG"]""", null);
            p.AnotarFallos(Ahora, """{"fallos":[{"documento":"CV","tramo":"p1.t2","cita":"","problema":"Falta Azure.","arreglo":"Añádelo."}],"sugerencias":["Más corto"],"revisarAMano":[{"documento":"Carta","tramo":"p1.t1","texto":"La fecha es vieja."},{"documento":null,"tramo":null,"texto":""},null]}""");
        });

        var p = await LeerAsync(await http.GetAsync($"/api/preparaciones/{prep}", TestContext.Current.CancellationToken), HttpStatusCode.OK);

        Assert.Equal(("Corrigiendo", "Corregir", 1), (p.GetProperty("estado").GetString(), p.GetProperty("veredicto").GetString(), p.GetProperty("vuelta").GetInt32()));
        var fallo = Assert.Single(p.GetProperty("fallos").EnumerateArray());
        Assert.Equal(("CV", "p1.t2", JsonValueKind.Null, "Falta Azure.", "Añádelo."), (fallo.GetProperty("documento").GetString(),
            fallo.GetProperty("tramo").GetString(), fallo.GetProperty("cita").ValueKind, fallo.GetProperty("problema").GetString(), fallo.GetProperty("arreglo").GetString()));
        Assert.Equal(["Más corto"], p.GetProperty("sugerencias").EnumerateArray().Select(e => e.GetString()));
        // Lo vacío o que no se entiende no se enseña.
        var aMano = Assert.Single(p.GetProperty("revisarAMano").EnumerateArray());
        Assert.Equal(("Carta", "p1.t1", "La fecha es vieja."),
            (aMano.GetProperty("documento").GetString(), aMano.GetProperty("tramo").GetString(), aMano.GetProperty("texto").GetString()));
        Assert.Equal(["Titular con .NET"], p.GetProperty("cambios").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["Docker en el TFG"], p.GetProperty("puentes").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(0, p.GetProperty("dudas").GetArrayLength());
    }

    /// <summary>Cada candidatura con su empresa: el nombre de la empresa es único.</summary>
    private static Action<Candidatura> DeOtraEmpresa(string nombre) =>
        c => c.Empresa = new Empresa { Nombre = nombre, NombreNormalizado = nombre.ToLowerInvariant() };

    [Fact]
    public async Task Activas_DevuelveLasQueEstanEnColaOTrabajando_DeTodasLasCandidaturas_DeLaMasNuevaALaMasVieja()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var una = await CandidaturaAsync(fabrica);
        var otra = await CandidaturaAsync(fabrica, cambiar: DeOtraEmpresa("Beta"));
        var tercera = await CandidaturaAsync(fabrica, cambiar: DeOtraEmpresa("Gamma"));
        var cuarta = await CandidaturaAsync(fabrica, cambiar: DeOtraEmpresa("Delta"));
        await PreparacionAsync(fabrica, una, p => p.Cancelar(Ahora));
        var enCola = await PreparacionAsync(fabrica, una);
        var revisando = await PreparacionAsync(fabrica, otra, p =>
        {
            p.EmpezarRedaccion(Ahora);
            p.PasarARevision(Ahora, null, null, null);
        });
        await PreparacionAsync(fabrica, tercera, HastaConFallos);
        await PreparacionAsync(fabrica, cuarta, p => p.Fallar(Ahora, "Falló."));

        var lista = (await LeerAsync(await http.GetAsync("/api/preparaciones?activas=true", TestContext.Current.CancellationToken), HttpStatusCode.OK)).EnumerateArray().ToList();

        Assert.Equal([(revisando, otra, "Revisando", true), (enCola, una, "EnCola", true)], lista.Select(p => (p.GetProperty("id").GetInt32(),
            p.GetProperty("candidaturaId").GetInt32(), p.GetProperty("estado").GetString(), p.GetProperty("activa").GetBoolean())));
    }

    [Fact]
    public async Task Activas_SinNingunaEnMarcha_DevuelveUnaListaVacia()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        await PreparacionAsync(fabrica, await CandidaturaAsync(fabrica), p => p.Cancelar(Ahora));

        var lista = await LeerAsync(await http.GetAsync("/api/preparaciones?activas=true", TestContext.Current.CancellationToken), HttpStatusCode.OK);

        Assert.Equal(0, lista.GetArrayLength());
    }

    [Theory]
    [InlineData("/api/preparaciones")]
    [InlineData("/api/preparaciones?activas=false")]
    public async Task Activas_SinActivasTrue_Da400EnElCampoYNoListaNada(string url)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        await PreparacionAsync(fabrica, await CandidaturaAsync(fabrica));

        var problema = await LeerAsync(await http.GetAsync(url, TestContext.Current.CancellationToken), HttpStatusCode.BadRequest);

        Assert.Equal([PreparacionesController.MensajeSoloActivas],
            problema.GetProperty("errors").GetProperty(PreparacionesController.CampoActivas).EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task LoQueNoExiste_Da404ConSuMensaje()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();

        foreach (var (respuesta, detalle) in new[]
                 {
                     (await http.GetAsync("/api/preparaciones/999", TestContext.Current.CancellationToken), PreparacionesController.MensajeNoEncontrada),
                     (await PostJson(http, "/api/preparaciones/999/cancelar"), PreparacionesController.MensajeNoEncontrada),
                     (await PostJson(http, "/api/preparaciones/999/reintentar"), PreparacionesController.MensajeNoEncontrada),
                     (await http.GetAsync("/api/candidaturas/999/preparaciones", TestContext.Current.CancellationToken), PreparacionesController.MensajeCandidaturaNoEncontrada),
                     (await http.GetAsync("/api/candidaturas/999/preparaciones/opciones", TestContext.Current.CancellationToken), PreparacionesController.MensajeCandidaturaNoEncontrada),
                     (await Preparar(http, 999), PreparacionesController.MensajeCandidaturaNoEncontrada)
                 })
            Assert.Equal(detalle, (await LeerAsync(respuesta, HttpStatusCode.NotFound)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task DesdeElMovil_ConUnCuerpoQueNoEsJsonNiTieneTipo_Da403AntesQue415()
    {
        using var fabrica = Fabrica(CanalPeticion.Remoto);
        using var http = fabrica.CreateClient();
        var id = await CandidaturaAsync(fabrica);
        foreach (var url in new[] { $"/api/candidaturas/{id}/preparaciones", "/api/preparaciones/1/cancelar", "/api/preparaciones/1/reintentar" })
        {
            using var cuerpo = new ByteArrayContent("hola"u8.ToArray());
            Assert.Null(cuerpo.Headers.ContentType);

            var problema = await LeerAsync(await http.PostAsync(url, cuerpo, TestContext.Current.CancellationToken), HttpStatusCode.Forbidden);

            Assert.Equal(DisponibilidadAgentes.MensajeSoloPc, problema.GetProperty("detail").GetString());
        }
        await using var db = await BdAsync(fabrica);
        Assert.Empty(db.Preparaciones);
    }


    // ---------------------------------------------------------------- usar igualmente

    private static readonly string InformeRevisor = new InformePreparacion(
        [new FalloCandidatura(TipoDocumento.CV, "p1.t1", "Programador", "No lo dice el CV de partida.", "Quítalo.")], []).Serializar();

    /// <summary>Hasta ConFallos: con fallos del revisor o, con <paramref name="deReglas"/>, de las reglas de la app.</summary>
    private static void ConFallos(Preparacion p, bool deReglas = false)
    {
        p.EmpezarRedaccion(Ahora);
        if (!deReglas) p.PasarARevision(Ahora, null, null, null);
        while (p.AnotarFallos(Ahora, InformeRevisor) == EstadoPreparacion.Corrigiendo)
            if (!deReglas) p.PasarARevision(Ahora, null, null, null);
    }

    /// <summary>Los documentos de la última vuelta (la 2), como los deja Redactar.</summary>
    private static void DocumentosDeLaVuelta(FabricaApi fabrica, int preparacionId)
    {
        var carpeta = new CarpetaPreparacion(fabrica.Services.GetRequiredService<OpcionesEjecutor>().CarpetaPreparaciones, preparacionId);
        Directory.CreateDirectory(carpeta.Vuelta(2));
        foreach (var tipo in new[] { TipoDocumento.CV, TipoDocumento.Carta })
        {
            File.WriteAllText(carpeta.Docx(2, tipo), $"docx {tipo}");
            File.WriteAllText(carpeta.Pdf(2, tipo), $"pdf {tipo}");
        }
    }

    [Fact]
    public async Task UsarIgualmente_ConFallosDelRevisor_200Lista_PublicaConSufijoDos_YLaCandidaturaPasaAPreparada()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var candidatura = await CandidaturaAsync(fabrica);
        var prep = await PreparacionAsync(fabrica, candidatura, p => ConFallos(p));
        DocumentosDeLaVuelta(fabrica, prep);

        var p = await LeerAsync(await PostJson(http, $"/api/preparaciones/{prep}/usar-igualmente"), HttpStatusCode.OK);

        Assert.Equal(("Lista", true, "Corregir", false), (p.GetProperty("estado").GetString(), p.GetProperty("aceptadaPorEduardo").GetBoolean(),
            p.GetProperty("veredicto").GetString(), p.GetProperty("puedeUsarIgualmente").GetBoolean()));
        Assert.Equal("Programador", p.GetProperty("fallos")[0].GetProperty("cita").GetString());
        // En la semana ya había un CV de Acme Software (de otra candidatura): no se pisa y todo el juego lleva «_2».
        Assert.Equal([$"Candidaturas/{Semana}/CV_Ejemplo_Persona_NET_AcmeSoftware_2.pdf", $"Candidaturas/{Semana}/Carta_Presentacion_Ejemplo_Persona_AcmeSoftware_2.pdf"],
            p.GetProperty("documentos").EnumerateArray().Select(d => d.GetProperty("rutaRelativa").GetString()));
        Assert.Equal("x", File.ReadAllText(Path.Combine(fabrica.CarpetaCurriculum, "Candidaturas", Semana, "CV_Ejemplo_Persona_NET_AcmeSoftware.pdf")));
        Assert.Equal("docx CV", File.ReadAllText(Path.Combine(fabrica.CarpetaCurriculum, "Candidaturas", Semana, "CV_Ejemplo_Persona_NET_AcmeSoftware_2.docx")));
        await using var db = await BdAsync(fabrica);
        Assert.Equal(EstadoCandidatura.Preparada, (await db.Candidaturas.SingleAsync(c => c.Id == candidatura, cancellationToken: TestContext.Current.CancellationToken)).Estado);

        // Pedirlo otra vez ya no vale (está Lista) y no duplica nada.
        await Conflicto(await PostJson(http, $"/api/preparaciones/{prep}/usar-igualmente"), CodigosPreparacion.NoUsableIgualmente,
            Preparacion.MensajeNoUsableIgualmente);
        Assert.Equal(2, await db.Documentos.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(5, Directory.GetFiles(Path.Combine(fabrica.CarpetaCurriculum, "Candidaturas", Semana)).Length);
    }

    [Fact]
    public async Task Corregido_VuelveASacarElPdf_200_YConLaVersionViejaOSinElla_409Y400()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var candidatura = await CandidaturaAsync(fabrica);
        var prep = await PreparacionAsync(fabrica, candidatura, p => ConFallos(p));
        DocumentosDeLaVuelta(fabrica, prep);
        var publicada = await LeerAsync(await PostJson(http, $"/api/preparaciones/{prep}/usar-igualmente"), HttpStatusCode.OK);
        var cv = publicada.GetProperty("documentos").EnumerateArray().Single(d => d.GetProperty("tipo").GetString() == "CV");
        var leida = cv.GetProperty("fechaAlta").GetDateTime();
        ((RelojFijo)fabrica.Services.GetRequiredService<IClock>()).Avanzar(TimeSpan.FromMinutes(5));
        var url = $"/api/preparaciones/{prep}/documentos/cv/corregido";

        Assert.Equal("fechaAltaLeida", (await LeerAsync(await PostJson(http, url), HttpStatusCode.BadRequest))
            .GetProperty("errors").EnumerateObject().Single().Name);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostJson(http, $"/api/preparaciones/{prep}/documentos/otro/corregido",
            new { fechaAltaLeida = leida })).StatusCode);
        Assert.Equal(PreparacionesController.MensajeNoEncontrada, (await LeerAsync(await PostJson(http, "/api/preparaciones/999/documentos/cv/corregido",
            new { fechaAltaLeida = leida }), HttpStatusCode.NotFound)).GetProperty("detail").GetString());

        var p = await LeerAsync(await PostJson(http, url, new { fechaAltaLeida = leida }), HttpStatusCode.OK);

        var nuevo = p.GetProperty("documentos").EnumerateArray().Single(d => d.GetProperty("tipo").GetString() == "CV");
        Assert.Equal(cv.GetProperty("id").GetInt32(), nuevo.GetProperty("id").GetInt32());
        Assert.Equal(leida.AddMinutes(5), nuevo.GetProperty("fechaAlta").GetDateTime());
        var pdf = Path.Combine(fabrica.CarpetaCurriculum, "Candidaturas", Semana, "CV_Ejemplo_Persona_NET_AcmeSoftware_2.pdf");
        Assert.Equal(ConversorPdfFalsoPdf, File.ReadAllBytes(pdf));
        await using (var db = await BdAsync(fabrica))
            Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(ConversorPdfFalsoPdf)),
                (await db.Documentos.SingleAsync(d => d.Id == nuevo.GetProperty("id").GetInt32(), cancellationToken: TestContext.Current.CancellationToken)).HashSha256);

        // Otra pestaña con la versión de antes: no se repite.
        await Conflicto(await PostJson(http, url, new { fechaAltaLeida = leida }), CodigosPreparacion.Cambiada,
            DocumentoCorregidoService.MensajeCambiado);
    }

    private static readonly byte[] ConversorPdfFalsoPdf = RadarEmpleo.Services.Pdf.ConversorPdfFalso.PdfEnBlanco(1);

    [Fact]
    public async Task UsarIgualmente_ConFallosDeLasReglas_409SinPublicarNada()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var candidatura = await CandidaturaAsync(fabrica);
        var prep = await PreparacionAsync(fabrica, candidatura, p => ConFallos(p, deReglas: true));
        DocumentosDeLaVuelta(fabrica, prep);

        await Conflicto(await PostJson(http, $"/api/preparaciones/{prep}/usar-igualmente"), CodigosPreparacion.FallosDeReglas,
            Preparacion.MensajeFallosDeReglas);

        await using var db = await BdAsync(fabrica);
        Assert.Equal((EstadoPreparacion.ConFallos, EstadoCandidatura.Detectada, 0),
            ((await db.Preparaciones.SingleAsync(cancellationToken: TestContext.Current.CancellationToken)).Estado, (await db.Candidaturas.SingleAsync(cancellationToken: TestContext.Current.CancellationToken)).Estado, await db.Documentos.CountAsync(cancellationToken: TestContext.Current.CancellationToken)));
        Assert.Single(Directory.GetFiles(Path.Combine(fabrica.CarpetaCurriculum, "Candidaturas", Semana)));
    }

    [Fact]
    public async Task UsarIgualmente_EnUnaQueNoTieneFallos_409_YSiNoExiste_404()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var prep = await PreparacionAsync(fabrica, await CandidaturaAsync(fabrica));

        await Conflicto(await PostJson(http, $"/api/preparaciones/{prep}/usar-igualmente"), CodigosPreparacion.NoUsableIgualmente,
            Preparacion.MensajeNoUsableIgualmente);
        Assert.Equal(PreparacionesController.MensajeNoEncontrada,
            (await LeerAsync(await PostJson(http, "/api/preparaciones/999/usar-igualmente"), HttpStatusCode.NotFound)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task UsarIgualmente_SinLosDocumentosDeLaVuelta_409NoPublicada()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var candidatura = await CandidaturaAsync(fabrica);
        var prep = await PreparacionAsync(fabrica, candidatura, p => ConFallos(p));
        // La carpeta de la preparación sigue, pero sin los documentos de la última vuelta.
        Directory.CreateDirectory(new CarpetaPreparacion(fabrica.Services.GetRequiredService<OpcionesEjecutor>().CarpetaPreparaciones, prep).Vuelta(1));

        await Conflicto(await PostJson(http, $"/api/preparaciones/{prep}/usar-igualmente"), CodigosPreparacion.NoPublicada,
            PublicadorPreparacion.MensajeSinDocumentos);

        await using var db = await BdAsync(fabrica);
        Assert.Equal((EstadoPreparacion.ConFallos, EstadoCandidatura.Detectada),
            ((await db.Preparaciones.SingleAsync(cancellationToken: TestContext.Current.CancellationToken)).Estado, (await db.Candidaturas.SingleAsync(cancellationToken: TestContext.Current.CancellationToken)).Estado));
    }

    [Fact]
    public async Task UsarIgualmente_ConLaCarpetaYaBorrada_409NoPublicada_DiceQueHayQueEmpezarOtra()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var candidatura = await CandidaturaAsync(fabrica);
        var prep = await PreparacionAsync(fabrica, candidatura, p => ConFallos(p));

        await Conflicto(await PostJson(http, $"/api/preparaciones/{prep}/usar-igualmente"), CodigosPreparacion.NoPublicada,
            "Los documentos de esta preparación ya no están: se borran cuando lleva mucho tiempo terminada. Hay que empezar otra preparación.");

        await using var db = await BdAsync(fabrica);
        Assert.Equal((EstadoPreparacion.ConFallos, EstadoCandidatura.Detectada),
            ((await db.Preparaciones.SingleAsync(cancellationToken: TestContext.Current.CancellationToken)).Estado, (await db.Candidaturas.SingleAsync(cancellationToken: TestContext.Current.CancellationToken)).Estado));
    }

    // ---------------------------------------------------------------- volver a revisar

    /// <summary>Redacta y la aprueba a la primera: Lista en el paso 2.</summary>
    private static void HastaLista(Preparacion p)
    {
        p.EmpezarRedaccion(Ahora);
        p.PasarARevision(Ahora, null, null, null);
        p.Aprobar(Ahora, """{"fallos":[],"sugerencias":[]}""");
    }

    /// <summary>
    /// Lo que lee Revisar de su carpeta: las copias de partida y la propuesta de la vuelta actual, con el .docx y el .pdf
    /// que escribió la vuelta (desde ConFallos se publican si sale sin fallos).
    /// </summary>
    private static CarpetaPreparacion DocumentosParaRevisar(FabricaApi fabrica, int preparacionId, int vuelta = 0)
    {
        var carpeta = new CarpetaPreparacion(fabrica.Services.GetRequiredService<OpcionesEjecutor>().CarpetaPreparaciones, preparacionId);
        carpeta.GuardarPartida(TipoDocumento.CV, [1]);
        carpeta.GuardarPartida(TipoDocumento.Carta, [2]);
        carpeta.EmpezarVuelta(vuelta, new PropuestaGuardada([], []));
        foreach (var tipo in new[] { TipoDocumento.CV, TipoDocumento.Carta })
        {
            File.WriteAllText(carpeta.Docx(vuelta, tipo), $"docx {tipo}");
            File.WriteAllText(carpeta.Pdf(vuelta, tipo), $"pdf {tipo}");
        }
        return carpeta;
    }

    private static Task<HttpResponseMessage> VolverARevisar(HttpClient http, int preparacionId) =>
        PostJson(http, $"/api/preparaciones/{preparacionId}/volver-a-revisar");

    /// <summary>La preparación sigue como estaba (Lista en el paso 2) y no se ha encolado nada.</summary>
    private static async Task SinCambiosAsync(FabricaApi fabrica, int preparacionId, EstadoPreparacion estado = EstadoPreparacion.Lista)
    {
        await using var db = await BdAsync(fabrica);
        var p = await db.Preparaciones.SingleAsync(x => x.Id == preparacionId);
        Assert.Equal((estado, (EstadoPreparacion?)null), (p.Estado, p.EstadoAntesDeRevisar));
        Assert.Empty(db.EjecucionesAgente.Where(e => e.PreparacionId == preparacionId && e.Estado == EstadoEjecucion.EnCola));
    }

    [Theory]
    [InlineData("Lista", 0)]
    [InlineData("ConFallos", 2)]
    public async Task VolverARevisar_EnListaOConFallosDelRevisor_200Revisando_YEncolaSoloRevisarConSuPresupuesto(string estado, int vuelta)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var candidatura = await CandidaturaAsync(fabrica);
        var prep = await PreparacionAsync(fabrica, candidatura, estado == "Lista" ? HastaLista : p => ConFallos(p));
        DocumentosParaRevisar(fabrica, prep, vuelta);
        var antes = await LeerAsync(await http.GetAsync($"/api/preparaciones/{prep}", TestContext.Current.CancellationToken), HttpStatusCode.OK);
        Assert.True(antes.GetProperty("puedeVolverARevisar").GetBoolean());

        var p = await LeerAsync(await VolverARevisar(http, prep), HttpStatusCode.OK);

        Assert.Equal((prep, "Revisando", true, true, false, vuelta),
            (p.GetProperty("id").GetInt32(), p.GetProperty("estado").GetString(), p.GetProperty("activa").GetBoolean(),
                p.GetProperty("revisandoOtraVez").GetBoolean(), p.GetProperty("puedeVolverARevisar").GetBoolean(), p.GetProperty("vuelta").GetInt32()));
        Assert.Equal(JsonValueKind.Null, p.GetProperty("avisoRevision").ValueKind);
        await using var db = await BdAsync(fabrica);
        var ejecucion = await db.EjecucionesAgente.SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((TareaAgente.Revisar, EstadoEjecucion.EnCola, p.GetProperty("paso").GetInt32(), 0.50m, (int?)prep),
            (ejecucion.Tarea, ejecucion.Estado, ejecucion.Paso!.Value, ejecucion.PresupuestoUsd, ejecucion.PreparacionId));

        // Ya en marcha no se puede otra vez.
        await Conflicto(await VolverARevisar(http, prep), CodigosPreparacion.NoRevisable, Preparacion.MensajeNoRevisable);
    }

    [Fact]
    public async Task VolverARevisar_ConUnCorreoPreparado_409ConSuId_YAlCancelarloSiSePuede()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var candidatura = await CandidaturaAsync(fabrica);
        var prep = await PreparacionAsync(fabrica, candidatura, HastaLista);
        DocumentosParaRevisar(fabrica, prep);
        int envioId;
        await using (var db = await BdAsync(fabrica))
        {
            var envio = Envio.Nuevo(candidatura, prep, null, "rrhh@acme.example", "Candidatura: Desarrollador .NET",
                "Hola:\nAdjunto mi CV.", [new AdjuntoEnvio(20, "CV_Acme.pdf", 120_000, new string('a', 64))], Ahora);
            db.Envios.Add(envio);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            envioId = envio.Id;
        }

        var problema = await Conflicto(await VolverARevisar(http, prep), CodigosPreparacion.EnvioActivo, PreparacionesService.MensajeEnvioActivo);

        Assert.Equal(envioId, problema.GetProperty("envioActivoId").GetInt32());
        await SinCambiosAsync(fabrica, prep);

        await using (var db = await BdAsync(fabrica))
        {
            (await db.Envios.SingleAsync(cancellationToken: TestContext.Current.CancellationToken)).Cancelar(Ahora);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        Assert.Equal("Revisando", (await LeerAsync(await VolverARevisar(http, prep), HttpStatusCode.OK)).GetProperty("estado").GetString());
    }

    [Fact]
    public async Task VolverARevisar_ConUnaSolicitudPorElPortalPendiente_409ConSuId()
    {
        // F10a: Eduardo solicita con la hoja de solicitud y los PDF de esta preparación; hasta que la descarte, no se revisa.
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var candidatura = await CandidaturaAsync(fabrica);
        var prep = await PreparacionAsync(fabrica, candidatura, HastaLista);
        DocumentosParaRevisar(fabrica, prep);
        int envioId;
        await using (var db = await BdAsync(fabrica))
        {
            var envio = Envio.NuevoPorPortal(candidatura, prep, CanalEnvio.WebEmpresa, "https://acme.example/empleo/1",
                [new AdjuntoEnvio(20, "CV_Acme.pdf", 120_000, new string('a', 64))], Ahora);
            db.Envios.Add(envio);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            envioId = envio.Id;
        }

        var problema = await Conflicto(await VolverARevisar(http, prep), CodigosPreparacion.EnvioActivo, PreparacionesService.MensajeEnvioActivo);

        Assert.Equal(envioId, problema.GetProperty("envioActivoId").GetInt32());
        await SinCambiosAsync(fabrica, prep);
    }

    [Fact]
    public async Task VolverARevisar_UnaQueNoEsLaUltimaDeLaCandidatura_409()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var candidatura = await CandidaturaAsync(fabrica);
        var vieja = await PreparacionAsync(fabrica, candidatura, HastaLista);
        DocumentosParaRevisar(fabrica, vieja);
        await PreparacionAsync(fabrica, candidatura, p => p.Cancelar(Ahora));

        await Conflicto(await VolverARevisar(http, vieja), CodigosPreparacion.NoRevisable, PreparacionesService.MensajeNoUltima);

        await SinCambiosAsync(fabrica, vieja);
    }

    [Fact]
    public async Task VolverARevisar_ConLaCandidaturaYaEnviada_409()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var candidatura = await CandidaturaAsync(fabrica,
            cambiar: c => c.CambiarEstado(EstadoCandidatura.Enviada, Ahora, Origen.Manual, programarSeguimiento: false));
        var prep = await PreparacionAsync(fabrica, candidatura, HastaLista);
        DocumentosParaRevisar(fabrica, prep);

        await Conflicto(await VolverARevisar(http, prep), CodigosPreparacion.NoRevisable, PreparacionesService.MensajeCandidaturaNoRevisable);

        await SinCambiosAsync(fabrica, prep);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VolverARevisar_SiLaCancelaEduardo_NoHayAviso_SiFalla_SiLoHay(bool cancelada)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var candidatura = await CandidaturaAsync(fabrica);
        var prep = await PreparacionAsync(fabrica, candidatura, p =>
        {
            HastaLista(p);
            p.VolverARevisar(Ahora);
            if (cancelada) p.Cancelar(Ahora);
            else p.Fallar(Ahora, "Claude no ha respondido a tiempo.");
        });

        var leida = await LeerAsync(await http.GetAsync($"/api/preparaciones/{prep}", TestContext.Current.CancellationToken), HttpStatusCode.OK);

        Assert.Equal(("Lista", cancelada, cancelada ? null : "Claude no ha respondido a tiempo."),
            (leida.GetProperty("estado").GetString(), leida.GetProperty("revisionCancelada").GetBoolean(),
                leida.GetProperty("avisoRevision").GetString()));
    }

    [Fact]
    public async Task VolverARevisar_UnaCorregidaAMano_409NoRevisable()
    {
        // «Ya lo he corregido» deja el PDF corregido en la semana y lo apunta en el informe: el revisor no lo vería y, con
        // fallos, «Quedármela así» volvería a publicar el de la app, sin corregir, como el que se adjunta.
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var candidatura = await CandidaturaAsync(fabrica);
        var prep = await PreparacionAsync(fabrica, candidatura, p =>
        {
            HastaLista(p);
            p.CambiarInformeLista(new InformePreparacion([], []) { Corregidos = [TipoDocumento.CV] }.Serializar());
        });
        DocumentosParaRevisar(fabrica, prep);
        // Ni se ofrece: el botón llevaría a este 409.
        var leida = await LeerAsync(await http.GetAsync($"/api/preparaciones/{prep}", TestContext.Current.CancellationToken), HttpStatusCode.OK);
        Assert.False(leida.GetProperty("puedeVolverARevisar").GetBoolean());

        await Conflicto(await VolverARevisar(http, prep), CodigosPreparacion.NoRevisable, PreparacionesService.MensajeCorregidaAMano);

        await SinCambiosAsync(fabrica, prep);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VolverARevisar_SinLosDocumentosDeLaVuelta_409SinDocumentos(bool carpetaBorrada)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var candidatura = await CandidaturaAsync(fabrica);
        var prep = await PreparacionAsync(fabrica, candidatura, HastaLista);
        var carpeta = DocumentosParaRevisar(fabrica, prep);
        if (carpetaBorrada) Directory.Delete(carpeta.Raiz, recursive: true);
        else File.Delete(carpeta.Propuesta(0));

        await Conflicto(await VolverARevisar(http, prep), CodigosPreparacion.SinDocumentos,
            carpetaBorrada ? CarpetaPreparacion.MensajeBorrada : ManejadorRevisar.MensajeSinDocumentos);

        await SinCambiosAsync(fabrica, prep);
    }

    [Theory]
    [InlineData("Lista", true)]
    [InlineData("ConFallos", false)]
    public async Task VolverARevisar_SinElPdfDeLaVuelta_SoloImportaDesdeConFallos(string estado, bool sePuede)
    {
        // Desde ConFallos, si la revisión sale sin fallos hay que publicarlo: mejor un 409 ahora que gastar 0,50 y acabar en Error.
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var candidatura = await CandidaturaAsync(fabrica);
        var lista = estado == "Lista";
        var prep = await PreparacionAsync(fabrica, candidatura, lista ? HastaLista : p => ConFallos(p));
        var vuelta = lista ? 0 : 2;
        File.Delete(DocumentosParaRevisar(fabrica, prep, vuelta).Pdf(vuelta, TipoDocumento.Carta));

        var respuesta = await VolverARevisar(http, prep);

        if (sePuede)
        {
            Assert.Equal("Revisando", (await LeerAsync(respuesta, HttpStatusCode.OK)).GetProperty("estado").GetString());
            return;
        }
        await Conflicto(respuesta, CodigosPreparacion.SinDocumentos, ManejadorRevisar.MensajeSinDocumentos);
        await SinCambiosAsync(fabrica, prep, EstadoPreparacion.ConFallos);
    }

    [Fact]
    public async Task VolverARevisar_SiChocaConOtraEnMarcha_409ActivaConSuId_YNoCambiaNada()
    {
        // La carrera con «Preparar»: otra de la misma candidatura se pone en marcha mientras se comprueba. El índice de
        // «una activa por candidatura» la para al guardar (aquí la otra es anterior, para que esta siga siendo la última).
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var candidatura = await CandidaturaAsync(fabrica);
        var otra = await PreparacionAsync(fabrica, candidatura);
        var prep = await PreparacionAsync(fabrica, candidatura, HastaLista);
        DocumentosParaRevisar(fabrica, prep);

        var problema = await Conflicto(await VolverARevisar(http, prep), CodigosPreparacion.Activa, PreparacionesService.MensajeActiva);

        Assert.Equal(otra, problema.GetProperty("preparacionActivaId").GetInt32());
        await SinCambiosAsync(fabrica, prep);
        await using var db = await BdAsync(fabrica);
        Assert.Empty(db.EjecucionesAgente);
    }

    [Fact]
    public async Task VolverARevisar_SiChocaConOtraQueYaHaTerminado_409DeQueHaCambiado()
    {
        // El índice salta, pero al mirar ya no hay ninguna en marcha.
        using var fabrica = Fabrica(fallo: new FalloAlGuardar<EjecucionAgente>(() =>
            new DbUpdateException("Choque.", new SqliteException("UNIQUE constraint failed: Preparaciones.CandidaturaId", 19, 2067))));
        using var http = fabrica.CreateClient();
        var candidatura = await CandidaturaAsync(fabrica);
        var prep = await PreparacionAsync(fabrica, candidatura, HastaLista);
        DocumentosParaRevisar(fabrica, prep);

        var problema = await Conflicto(await VolverARevisar(http, prep), CodigosPreparacion.Cambiada, OrquestadorPreparacion.MensajeCambiada);

        Assert.False(problema.TryGetProperty("preparacionActivaId", out _));
        await SinCambiosAsync(fabrica, prep);
    }

    [Fact]
    public async Task VolverARevisar_SinSitioEnElTopeDeLaPreparacion_409YNoCambiaNada()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var candidatura = await CandidaturaAsync(fabrica);
        // 4,01 gastados + 0,50 de Revisar > 4,50: no se lo salta.
        var prep = await PreparacionAsync(fabrica, candidatura, HastaLista, gastado: 4.01m);
        DocumentosParaRevisar(fabrica, prep);

        await Conflicto(await VolverARevisar(http, prep), CodigosPreparacion.TopePreparacion, MensajesEjecucion.TopePreparacion);

        await SinCambiosAsync(fabrica, prep);
        await using var db = await BdAsync(fabrica);
        Assert.Equal(2, (await db.Preparaciones.SingleAsync(cancellationToken: TestContext.Current.CancellationToken)).Paso);
    }

    [Fact]
    public async Task VolverARevisar_EnErrorOConFallosDeLasReglas_409_YSiNoExiste_404()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var enError = await PreparacionAsync(fabrica, await CandidaturaAsync(fabrica), p => p.Fallar(Ahora, "Falló."));
        var deReglas = await PreparacionAsync(fabrica, await CandidaturaAsync(fabrica, cambiar: DeOtraEmpresa("Otra Empresa")), p => ConFallos(p, deReglas: true));

        await Conflicto(await VolverARevisar(http, enError), CodigosPreparacion.NoRevisable, Preparacion.MensajeNoRevisable);
        await Conflicto(await VolverARevisar(http, deReglas), CodigosPreparacion.NoRevisable, Preparacion.MensajeNoRevisable);
        Assert.Equal(HttpStatusCode.NotFound, (await VolverARevisar(http, 999)).StatusCode);

        await SinCambiosAsync(fabrica, enError, EstadoPreparacion.Error);
        await SinCambiosAsync(fabrica, deReglas, EstadoPreparacion.ConFallos);
    }

    /// <summary>Los de las preparaciones y si son de solo leer (esos, desde el móvil, se pueden: F12, D6).</summary>
    public static TheoryData<string, string, bool> Endpoints => new()
    {
        { "GET", "/api/candidaturas/1/preparaciones/opciones", false },
        { "GET", "/api/candidaturas/1/preparaciones", true },
        { "POST", "/api/candidaturas/1/preparaciones", false },
        { "GET", "/api/preparaciones?activas=true", true },
        { "GET", "/api/preparaciones/1", true },
        { "POST", "/api/preparaciones/1/cancelar", false },
        { "POST", "/api/preparaciones/1/reintentar", false },
        { "POST", "/api/preparaciones/1/usar-igualmente", false },
        { "POST", "/api/preparaciones/1/volver-a-revisar", false },
    };

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task DesdeElMovilOSinAgentes_Da403YNoCreaNada(string metodo, string url, bool lectura)
    {
        foreach (var (canal, agentes, motivo) in new[]
                 {
                     (CanalPeticion.Remoto, true, DisponibilidadAgentes.MensajeSoloPc),
                     (CanalPeticion.Local, false, DisponibilidadAgentes.MensajeApagados)
                 })
        {
            if (lectura && canal == CanalPeticion.Remoto) continue;
            using var fabrica = Fabrica(canal, agentes);
            using var http = fabrica.CreateClient();
            var id = await CandidaturaAsync(fabrica);
            Assert.Equal(1, id);

            var respuesta = metodo == "GET" ? await http.GetAsync(url, TestContext.Current.CancellationToken)
                : url.StartsWith("/api/candidaturas") ? await Preparar(http, id) : await PostJson(http, url);

            Assert.Equal(motivo, (await LeerAsync(respuesta, HttpStatusCode.Forbidden)).GetProperty("detail").GetString());
            await using var db = await BdAsync(fabrica);
            Assert.Empty(db.Preparaciones);
        }
    }
}
