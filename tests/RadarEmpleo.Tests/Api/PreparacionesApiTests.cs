using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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

    private static FabricaApi Fabrica(CanalPeticion canal = CanalPeticion.Local, bool agentes = true, string persona = "Ejemplo_Persona",
        string? carpeta = null, string topeDiario = "15")
    {
        var fabrica = new FabricaApi(carpetaCurriculum: carpeta, canal: canal, agentes: agentes,
            configuracion: new Dictionary<string, string?>
            {
                ["Preparacion:NombreArchivos"] = persona,
                ["Agentes:TopeGastoDiarioUsd"] = topeDiario
            },
            servicios: s =>
            {
                foreach (var procesador in s.Where(d => d.ImplementationType == typeof(ProcesadorEjecuciones)).ToList()) s.Remove(procesador);
                s.AddScoped<IManejadorTarea, RedactarDePrueba>();
                s.RemoveAll<IClock>();
                s.AddSingleton<IClock>(new RelojFijo(Ahora));
            });
        // Sin el procesador nadie toma la cola: se toma aquí, como al arrancar.
        Assert.True(fabrica.Services.GetRequiredService<GuardiaCola>().Intentar());
        if (Directory.Exists(fabrica.CarpetaCurriculum))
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

    private static Task<HttpResponseMessage> Preparar(HttpClient http, int candidaturaId, string ruta = CvNet, string stack = "NET") =>
        PostJson(http, $"/api/candidaturas/{candidaturaId}/preparaciones", new { rutaCvPartida = ruta, stack, conCarta = true });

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

        var o = await LeerAsync(await http.GetAsync($"/api/candidaturas/{id}/preparaciones/opciones"), HttpStatusCode.OK);

        Assert.True(o.GetProperty("puedePreparar").GetBoolean());
        Assert.Equal(JsonValueKind.Null, o.GetProperty("motivo").ValueKind);
        Assert.Equal([CvNet, CvAngular], o.GetProperty("cvsPartida").EnumerateArray().Select(c => c.GetProperty("rutaRelativa").GetString()));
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
    public async Task Opciones_SinAnalisisNiStackEnElPuesto_NoDejaYPoneElMarcadorDelStack()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var id = await CandidaturaAsync(fabrica, "Backend developer", analizada: false);

        var o = await LeerAsync(await http.GetAsync($"/api/candidaturas/{id}/preparaciones/opciones"), HttpStatusCode.OK);

        Assert.False(o.GetProperty("puedePreparar").GetBoolean());
        Assert.Equal(PreparacionesService.MensajeSinAnalisis, o.GetProperty("motivo").GetString());
        Assert.False(o.GetProperty("encajeAnalizado").GetBoolean());
        Assert.Equal(JsonValueKind.Null, o.GetProperty("stackSugerido").ValueKind);
        // Sin stack, el más nuevo y sin carta (no tiene la suya al lado).
        Assert.Equal(CvAngular, o.GetProperty("rutaCvSugerida").GetString());
        Assert.False(o.GetProperty("conCartaSugerida").GetBoolean());
        Assert.Equal("CV_Ejemplo_Persona_Stack_AcmeSoftware", o.GetProperty("nombresPrevistos").GetProperty("cv").GetString());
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
        Assert.Equal(prepId, (await LeerAsync(await http.GetAsync($"/api/preparaciones/{prepId}"), HttpStatusCode.OK)).GetProperty("id").GetInt32());
        Assert.Equal([prepId], (await LeerAsync(await http.GetAsync($"/api/candidaturas/{id}/preparaciones"), HttpStatusCode.OK))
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
        var o = await LeerAsync(await http.GetAsync($"/api/candidaturas/{id}/preparaciones/opciones"), HttpStatusCode.OK);
        Assert.Equal((false, PreparacionesService.MensajeActiva, primera),
            (o.GetProperty("puedePreparar").GetBoolean(), o.GetProperty("motivo").GetString(), o.GetProperty("preparacionActivaId").GetInt32()));
        await using var db = await BdAsync(fabrica);
        Assert.Single(db.Preparaciones);
        Assert.Single(db.EjecucionesAgente);
    }

    public static TheoryData<string, string> Impedimentos => new()
    {
        { CodigosPreparacion.CandidaturaNoDetectada, PreparacionesService.MensajeNoDetectada },
        { CodigosPreparacion.SinAnalisisEncaje, PreparacionesService.MensajeSinAnalisis },
        { CodigosPreparacion.OfertaCerrada, PreparacionesService.MensajeOfertaCerrada },
        { CodigosPreparacion.SinNombreArchivos, NombresCandidatura.MensajeSinPersona },
        { CodigosPreparacion.SinCarpetaCurriculum, RutasCurriculum.MensajeSinCarpeta },
        { CodigosPreparacion.TopeDiario, MensajesEjecucion.TopeDiario },
    };

    [Theory]
    [MemberData(nameof(Impedimentos))]
    public async Task Preparar_SiNoSePuede_Da409ConSuCodigoYNoDejaNada(string codigo, string detalle)
    {
        using var fabrica = Fabrica(persona: codigo == CodigosPreparacion.SinNombreArchivos ? "" : "Ejemplo_Persona",
            carpeta: codigo == CodigosPreparacion.SinCarpetaCurriculum ? "" : null,
            topeDiario: codigo == CodigosPreparacion.TopeDiario ? "0.5" : "15");
        using var http = fabrica.CreateClient();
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

        await Conflicto(await Preparar(http, id), codigo, detalle);

        if (codigo != CodigosPreparacion.TopeDiario)
        {
            var o = await LeerAsync(await http.GetAsync($"/api/candidaturas/{id}/preparaciones/opciones"), HttpStatusCode.OK);
            Assert.Equal((false, detalle), (o.GetProperty("puedePreparar").GetBoolean(), o.GetProperty("motivo").GetString()));
        }
        await using var bd = await BdAsync(fabrica);
        Assert.Empty(bd.Preparaciones);
        Assert.Empty(bd.EjecucionesAgente.Where(e => e.Tarea == TareaAgente.Redactar));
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

    [Fact]
    public async Task Reintentar_SinSitioEnElTopeDeLaPreparacion_Da409YNoCambiaNada()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var id = await CandidaturaAsync(fabrica);
        // 4,00 gastados + 1,00 de Redactar > 4,50.
        var prep = await PreparacionAsync(fabrica, id, p => p.Fallar(Ahora, "Falló."), gastado: 4.00m);

        await Conflicto(await PostJson(http, $"/api/preparaciones/{prep}/reintentar"), CodigosPreparacion.TopePreparacion, MensajesEjecucion.TopePreparacion);

        var p = await LeerAsync(await http.GetAsync($"/api/preparaciones/{prep}"), HttpStatusCode.OK);
        Assert.Equal(("Error", true), (p.GetProperty("estado").GetString(), p.GetProperty("puedeReintentar").GetBoolean()));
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
        await Conflicto(await PostJson(http, $"/api/preparaciones/{prep}/reintentar"), CodigosPreparacion.NoReintentable, PreparacionesService.MensajeNoReintentable);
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
        Assert.Equal([nueva, prep], (await LeerAsync(await http.GetAsync($"/api/candidaturas/{id}/preparaciones"), HttpStatusCode.OK))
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
            p.AnotarFallos(Ahora, """{"fallos":[{"documento":"CV","tramo":"p1.t2","cita":"","problema":"Falta Azure.","arreglo":"Añádelo."}],"sugerencias":["Más corto"]}""");
        });

        var p = await LeerAsync(await http.GetAsync($"/api/preparaciones/{prep}"), HttpStatusCode.OK);

        Assert.Equal(("Corrigiendo", "Corregir", 1), (p.GetProperty("estado").GetString(), p.GetProperty("veredicto").GetString(), p.GetProperty("vuelta").GetInt32()));
        var fallo = Assert.Single(p.GetProperty("fallos").EnumerateArray());
        Assert.Equal(("CV", "p1.t2", JsonValueKind.Null, "Falta Azure.", "Añádelo."), (fallo.GetProperty("documento").GetString(),
            fallo.GetProperty("tramo").GetString(), fallo.GetProperty("cita").ValueKind, fallo.GetProperty("problema").GetString(), fallo.GetProperty("arreglo").GetString()));
        Assert.Equal(["Más corto"], p.GetProperty("sugerencias").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["Titular con .NET"], p.GetProperty("cambios").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["Docker en el TFG"], p.GetProperty("puentes").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(0, p.GetProperty("dudas").GetArrayLength());
    }

    [Fact]
    public async Task LoQueNoExiste_Da404ConSuMensaje()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();

        foreach (var (respuesta, detalle) in new[]
                 {
                     (await http.GetAsync("/api/preparaciones/999"), PreparacionesController.MensajeNoEncontrada),
                     (await PostJson(http, "/api/preparaciones/999/cancelar"), PreparacionesController.MensajeNoEncontrada),
                     (await PostJson(http, "/api/preparaciones/999/reintentar"), PreparacionesController.MensajeNoEncontrada),
                     (await http.GetAsync("/api/candidaturas/999/preparaciones"), PreparacionesController.MensajeCandidaturaNoEncontrada),
                     (await http.GetAsync("/api/candidaturas/999/preparaciones/opciones"), PreparacionesController.MensajeCandidaturaNoEncontrada),
                     (await Preparar(http, 999), PreparacionesController.MensajeCandidaturaNoEncontrada)
                 })
            Assert.Equal(detalle, (await LeerAsync(respuesta, HttpStatusCode.NotFound)).GetProperty("detail").GetString());
    }

    public static TheoryData<string, string> Endpoints => new()
    {
        { "GET", "/api/candidaturas/1/preparaciones/opciones" },
        { "GET", "/api/candidaturas/1/preparaciones" },
        { "POST", "/api/candidaturas/1/preparaciones" },
        { "GET", "/api/preparaciones/1" },
        { "POST", "/api/preparaciones/1/cancelar" },
        { "POST", "/api/preparaciones/1/reintentar" },
    };

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task DesdeElMovilOSinAgentes_Da403YNoCreaNada(string metodo, string url)
    {
        foreach (var (canal, agentes, motivo) in new[]
                 {
                     (CanalPeticion.Remoto, true, DisponibilidadAgentes.MensajeSoloPc),
                     (CanalPeticion.Local, false, DisponibilidadAgentes.MensajeApagados)
                 })
        {
            using var fabrica = Fabrica(canal, agentes);
            using var http = fabrica.CreateClient();
            var id = await CandidaturaAsync(fabrica);
            Assert.Equal(1, id);

            var respuesta = metodo == "GET" ? await http.GetAsync(url)
                : url.StartsWith("/api/candidaturas") ? await Preparar(http, id) : await PostJson(http, url);

            Assert.Equal(motivo, (await LeerAsync(respuesta, HttpStatusCode.Forbidden)).GetProperty("detail").GetString());
            await using var db = await BdAsync(fabrica);
            Assert.Empty(db.Preparaciones);
        }
    }
}
