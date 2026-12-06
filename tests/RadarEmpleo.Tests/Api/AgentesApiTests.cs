using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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
/// <c>/api/agentes</c> con el ejecutor y el descargador falsos, el <see cref="ManejadorDePrueba"/> en ExtraerRegistro (salvo en
/// sus propios tests, con el real) y el manejador real de AnalizarEncaje: el filtro <c>[SoloPcConAgentes]</c>, analizar,
/// extraer el registro, la lista, el detalle, cancelar, reintentar y el estado con el gasto de hoy.
/// </summary>
[Collection(nameof(ColeccionManejadorDePrueba))]
public sealed class AgentesApiTests
{
    private static readonly DateTime Ahora = new(2026, 11, 16, 11, 0, 0, DateTimeKind.Utc);

    /// <param name="manejadorDePrueba">ExtraerRegistro con el <see cref="ManejadorDePrueba"/> en vez del real.</param>
    private static FabricaApi Fabrica(CanalPeticion canal = CanalPeticion.Local, bool agentes = true, string modo = "Local",
        RelojFijo? reloj = null, bool manejadorDePrueba = true) =>
        new(modo, canal: canal, agentes: agentes, servicios: s =>
        {
            if (manejadorDePrueba)
            {
                foreach (var real in s.Where(d => d.ImplementationType == typeof(ManejadorExtraerRegistro)).ToList()) s.Remove(real);
                s.AddScoped<IManejadorTarea>(_ => new ManejadorDePrueba(ManejadorDePrueba.SinCandidatura));
            }
            if (reloj is not null)
            {
                s.RemoveAll<IClock>();
                s.AddSingleton<IClock>(reloj);
            }
        });

    private static EjecutorClaudeFalso Falso(FabricaApi fabrica) => (EjecutorClaudeFalso)fabrica.Services.GetRequiredService<IEjecutorClaude>();

    private static async Task<int> EncolarAsync(FabricaApi fabrica) =>
        (await fabrica.Services.GetRequiredService<ColaEjecuciones>().EncolarAsync(TareaAgente.ExtraerRegistro))!.Value.Ejecucion.Id;

    private static Task<HttpResponseMessage> PostJson(HttpClient http, string url, string json = "{}") =>
        http.PostAsync(url, new StringContent(json, Encoding.UTF8, "application/json"));

    private static async Task<JsonElement> LeerAsync(HttpResponseMessage respuesta, HttpStatusCode codigo)
    {
        Assert.Equal(codigo, respuesta.StatusCode);
        return await respuesta.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>
    /// Espera a que el procesador de la API, que trabaja en segundo plano, deje la ejecución en ese estado: solo se ve
    /// por la API, así que se pregunta hasta que se cumple.
    /// </summary>
    private static Task<JsonElement> EsperarAsync(HttpClient http, int id, string estado) =>
        Esperar.HastaAsync(() => http.GetFromJsonAsync<JsonElement>($"/api/agentes/ejecuciones/{id}"),
            e => e.GetProperty("estado").GetString() == estado,
            e => $"La ejecución {id} sigue en {e.GetProperty("estado")} y se esperaba {estado}.");

    public static TheoryData<string, string> Endpoints => new()
    {
        { "GET", "/api/agentes/estado" },
        { "GET", "/api/agentes/ejecuciones" },
        { "GET", "/api/agentes/ejecuciones/1" },
        { "POST", "/api/agentes/ejecuciones/1/cancelar" },
        { "POST", "/api/agentes/ejecuciones/1/reintentar" },
        { "POST", "/api/agentes/analizar/1" },
        { "POST", "/api/agentes/extraer-registro" },
        { "POST", "/api/agentes/rastreo" },
        { "POST", "/api/agentes/mejorar-perfil" },
    };

    private static Task<HttpResponseMessage> Enviar(HttpClient http, string metodo, string url, string tipo = "application/json") =>
        metodo == "GET" ? http.GetAsync(url) : http.PostAsync(url, new StringContent("{}", Encoding.UTF8, tipo));

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task PorElRemoto_Da403YNoCreaNada(string metodo, string url)
    {
        using var fabrica = Fabrica(CanalPeticion.Remoto);
        using var http = fabrica.CreateClient();

        var problema = await LeerAsync(await Enviar(http, metodo, url), HttpStatusCode.Forbidden);

        Assert.Equal(DisponibilidadAgentes.MensajeSoloPc, problema.GetProperty("detail").GetString());
        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken);
        Assert.Empty(db.EjecucionesAgente);
    }

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task ConElCanalDesconocido_Da403(string metodo, string url)
    {
        using var fabrica = Fabrica(CanalPeticion.Desconocido);
        using var http = fabrica.CreateClient();
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(http, metodo, url)).StatusCode);
    }

    [Theory]
    [InlineData("/api/agentes/ejecuciones/1/cancelar")]
    [InlineData("/api/agentes/analizar/1")]
    [InlineData("/api/agentes/extraer-registro")]
    [InlineData("/api/agentes/rastreo")]
    [InlineData("/api/agentes/mejorar-perfil")]
    public async Task PorElRemotoConTextPlain_Da403Antes415(string url)
    {
        using var fabrica = Fabrica(CanalPeticion.Remoto);
        using var http = fabrica.CreateClient();
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(http, "POST", url, "text/plain")).StatusCode);
    }

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task Apagados_Da403(string metodo, string url)
    {
        using var fabrica = Fabrica(agentes: false);
        using var http = fabrica.CreateClient();

        var problema = await LeerAsync(await Enviar(http, metodo, url), HttpStatusCode.Forbidden);
        Assert.Equal(DisponibilidadAgentes.MensajeApagados, problema.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task EnModoDemo_Da403()
    {
        // Con Agentes:Habilitado la demo ni arranca (DemoSeguridadApiTests): aquí, apagados y por el canal del PC.
        using var fabrica = Fabrica(modo: "Demo", agentes: false);
        using var http = fabrica.CreateClient();

        var problema = await LeerAsync(await http.GetAsync("/api/agentes/estado", TestContext.Current.CancellationToken), HttpStatusCode.Forbidden);
        Assert.Equal(DisponibilidadAgentes.MensajeApagados, problema.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task DesdeOtroSitio_Da403()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        using var peticion = new HttpRequestMessage(HttpMethod.Post, "/api/agentes/ejecuciones/1/cancelar")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        };
        peticion.Headers.Add("Sec-Fetch-Site", "cross-site");

        var problema = await LeerAsync(await http.SendAsync(peticion, TestContext.Current.CancellationToken), HttpStatusCode.Forbidden);
        Assert.Equal(DisponibilidadAgentes.MensajeOtroSitio, problema.GetProperty("detail").GetString());
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("application/x-www-form-urlencoded")]
    public async Task PostSinJson_Da415(string tipo)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await Enviar(http, "POST", "/api/agentes/ejecuciones/1/cancelar", tipo)).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await Enviar(http, "POST", "/api/agentes/ejecuciones/1/reintentar", tipo)).StatusCode);
        var id = await SembrarCandidaturaAsync(fabrica);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await Enviar(http, "POST", $"/api/agentes/analizar/{id}", tipo)).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await http.PostAsync($"/api/agentes/analizar/{id}", null, TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await Enviar(http, "POST", "/api/agentes/extraer-registro", tipo)).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await http.PostAsync("/api/agentes/extraer-registro", null, TestContext.Current.CancellationToken)).StatusCode);
        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken);
        Assert.Empty(db.EjecucionesAgente);
    }

    [Fact]
    public async Task HostQueNoEsLocal_Devuelve400ContraElDnsRebinding()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        using var peticion = new HttpRequestMessage(HttpMethod.Get, "/api/agentes/estado");
        peticion.Headers.Host = "evil.example";

        Assert.Equal(HttpStatusCode.BadRequest, (await http.SendAsync(peticion, TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task LoQueNoExiste_Da404()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();

        // La ejecución que no existe lo dice en «detail», que es lo que enseña el front.
        foreach (var respuesta in new[]
                 {
                     await http.GetAsync("/api/agentes/ejecuciones/999", TestContext.Current.CancellationToken),
                     await PostJson(http, "/api/agentes/ejecuciones/999/cancelar"),
                     await PostJson(http, "/api/agentes/ejecuciones/999/reintentar")
                 })
        {
            var problema = await LeerAsync(respuesta, HttpStatusCode.NotFound);
            Assert.Equal(AgentesController.MensajeEjecucionNoEncontrada, problema.GetProperty("detail").GetString());
            Assert.Equal("application/problem+json", respuesta.Content.Headers.ContentType?.MediaType);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await PostJson(http, "/api/agentes/analizar/999")).StatusCode);
    }

    /// <summary>Oferta inventada de <c>descargas.json</c> que sigue publicada.</summary>
    private const string OfertaAbierta = "https://empleo.ejemplo.es/ofertas/analista-datos-1234";

    /// <summary>Oferta inventada de <c>descargas.json</c> que ya no está publicada (Lever responde 404).</summary>
    private const string OfertaCerrada = "https://jobs.lever.co/empresa-ficticia/00000000-0000-4000-8000-000000000001";

    private static async Task<int> SembrarCandidaturaAsync(FabricaApi fabrica, string enlace = OfertaAbierta,
        EstadoCandidatura estado = EstadoCandidatura.Detectada)
    {
        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        // Con la hora de la API (la real o la del reloj fijo del test), no con la del sistema.
        var ahora = fabrica.Services.GetRequiredService<IClock>().AhoraUtc;
        var nombre = $"Empresa Ficticia {Guid.NewGuid():N}";
        var candidatura = Candidatura.Nueva(new Empresa { Nombre = nombre, NombreNormalizado = nombre.ToLowerInvariant() },
            "Analista de datos", ahora, Origen.Manual);
        candidatura.Enlace = enlace;
        if (estado != EstadoCandidatura.Detectada)
            candidatura.CambiarEstado(estado, ahora, Origen.Manual,
                estado == EstadoCandidatura.Descartada ? MotivoDescarte.Experiencia : null);
        db.Candidaturas.Add(candidatura);
        await db.SaveChangesAsync();
        return candidatura.Id;
    }

    [Fact]
    public async Task Analizar_Da202ConLocation_YRepetirMientrasSigueActivaDa200ConLaMisma()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        Falso(fabrica).Programar(TareaAgente.AnalizarEncaje, new RespuestaFalsa(ModoFalso.NoResponde));
        var id = await SembrarCandidaturaAsync(fabrica);
        var otra = await SembrarCandidaturaAsync(fabrica);

        // Lo que llega en el cuerpo no cuenta: la candidatura es la de la ruta (aquí no hay origen que comprobar: la
        // ejecución no lo guarda y esta no llega a aplicarse).
        var respuesta = await PostJson(http, $"/api/agentes/analizar/{id}", $$"""{"candidaturaId":{{otra}},"origen":"Manual","prompt":"x"}""");
        var nueva = await LeerAsync(respuesta, HttpStatusCode.Accepted);
        var ejecucionId = nueva.GetProperty("id").GetInt32();
        Assert.EndsWith($"/api/agentes/ejecuciones/{ejecucionId}", respuesta.Headers.Location!.ToString());
        Assert.Equal("AnalizarEncaje", nueva.GetProperty("tarea").GetString());
        Assert.Equal(id, nueva.GetProperty("candidaturaId").GetInt32());
        Assert.Equal(id, nueva.GetProperty("candidatura").GetProperty("id").GetInt32());
        Assert.Equal(0.50m, nueva.GetProperty("presupuestoUsd").GetDecimal());

        var repetida = await LeerAsync(await PostJson(http, $"/api/agentes/analizar/{id}"), HttpStatusCode.OK);
        Assert.Equal(ejecucionId, repetida.GetProperty("id").GetInt32());

        await EsperarAsync(http, ejecucionId, "EnCurso");
        var enCurso = await LeerAsync(await PostJson(http, $"/api/agentes/analizar/{id}"), HttpStatusCode.OK);
        Assert.Equal(ejecucionId, enCurso.GetProperty("id").GetInt32());

        await PostJson(http, $"/api/agentes/ejecuciones/{ejecucionId}/cancelar");
        await EsperarAsync(http, ejecucionId, "Cancelada");
        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, await db.EjecucionesAgente.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Lanzar_ConLaColaVacia_NoDiceQueEsperaTurno_YConOtraDelanteSi()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        Falso(fabrica).Programar(TareaAgente.AnalizarEncaje, new RespuestaFalsa(ModoFalso.NoResponde));
        var id = await SembrarCandidaturaAsync(fabrica);

        var primera = await LeerAsync(await PostJson(http, $"/api/agentes/analizar/{id}"), HttpStatusCode.Accepted);
        Assert.Equal(JsonValueKind.Null, primera.GetProperty("espera").ValueKind);
        Assert.Equal(JsonValueKind.Null, primera.GetProperty("quienBloquea").ValueKind);

        var segunda = await LeerAsync(await PostJson(http, "/api/agentes/extraer-registro"), HttpStatusCode.Accepted);
        Assert.Equal("Turno", segunda.GetProperty("espera").GetString());
        Assert.Equal(JsonValueKind.Null, segunda.GetProperty("quienBloquea").ValueKind);

        var segundaId = segunda.GetProperty("id").GetInt32();
        await PostJson(http, $"/api/agentes/ejecuciones/{segundaId}/cancelar");
        var primeraId = primera.GetProperty("id").GetInt32();
        await PostJson(http, $"/api/agentes/ejecuciones/{primeraId}/cancelar");
        await EsperarAsync(http, primeraId, "Cancelada");
        await EsperarAsync(http, segundaId, "Cancelada");
    }

    [Theory]
    [InlineData(EstadoCandidatura.Descartada)]
    [InlineData(EstadoCandidatura.Cerrada)]
    public async Task Analizar_UnaDescartadaOCerrada_Da409YNoCreaNada(EstadoCandidatura estado)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var id = await SembrarCandidaturaAsync(fabrica, estado: estado);

        var problema = await LeerAsync(await PostJson(http, $"/api/agentes/analizar/{id}"), HttpStatusCode.Conflict);

        Assert.Equal(ManejadorAnalizarEncaje.MensajeCandidaturaFinal, problema.GetProperty("detail").GetString());
        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken);
        Assert.Empty(db.EjecucionesAgente);
    }

    /// <summary>Los otros dos 409 de analizar, por la API: con el tope de uso de hoy y sin la carpeta Curriculum.</summary>
    [Fact]
    public async Task Analizar_SinSitioEnElTopeOSinCarpeta_Da409YNoCreaNada()
    {
        var reloj = new RelojFijo(Ahora);
        using var fabrica = Fabrica(reloj: reloj);
        using var http = fabrica.CreateClient();
        var id = await SembrarCandidaturaAsync(fabrica);

        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken);
        // Con lo gastado hoy, el presupuesto de un análisis ya no cabe en el tope por un céntimo.
        var tope = fabrica.Services.GetRequiredService<OpcionesEjecutor>().TopeGastoDiarioUsd;
        var gastado = tope - DefinicionesTareas.AnalizarEncaje.PresupuestoUsd + 0.01m;
        var gastada = EjecucionAgente.Nueva(TareaAgente.ExtraerRegistro, "{}", 1.00m, 300, null, Ahora.AddHours(-1));
        gastada.Empezar(Ahora.AddHours(-1), null, null);
        gastada.Terminar(Ahora.AddHours(-1), gastado, 3, null, "x", null, null, null);
        db.EjecucionesAgente.Add(gastada);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var conTope = await PostJson(http, $"/api/agentes/analizar/{id}");
        Assert.Equal(MensajesEjecucion.TopeDiario, (await LeerAsync(conTope, HttpStatusCode.Conflict)).GetProperty("detail").GetString());
        Assert.Equal("application/problem+json", conTope.Content.Headers.ContentType?.MediaType);

        // Al día siguiente vuelve a haber sitio, pero ya no está la carpeta.
        reloj.Avanzar(TimeSpan.FromDays(1));
        Directory.Delete(fabrica.CarpetaCurriculum, recursive: true);
        var sinCarpeta = (await LeerAsync(await PostJson(http, $"/api/agentes/analizar/{id}"), HttpStatusCode.Conflict)).GetProperty("detail").GetString();
        Assert.Equal(RutasCurriculum.MensajeSinCarpeta, sinCarpeta);
        Assert.DoesNotContain(fabrica.CarpetaCurriculum, sinCarpeta);

        Assert.Equal(1, await db.EjecucionesAgente.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// F14b: la API registra el manejador de MejorarPerfil, así que ya se encola. Sin candidaturas termina sin llamar a Claude
    /// (ni al falso); el resto, con el falso, en ManejadorMejorarPerfilTests.
    /// </summary>
    [Fact]
    public async Task MejorarPerfil_ConSuManejador_SeEncolaYSinCandidaturasTerminaSinClaude()
    {
        using var fabrica = Fabrica(manejadorDePrueba: false);
        using var http = fabrica.CreateClient();
        using (var ambito = fabrica.Services.CreateScope())
            Assert.IsType<ManejadorMejorarPerfil>(Assert.Single(ambito.ServiceProvider.GetServices<IManejadorTarea>(),
                m => m.Definicion.Tarea == TareaAgente.MejorarPerfil));
        var cola = fabrica.Services.GetRequiredService<ColaEjecuciones>();

        var sinCandidaturas = (await cola.EncolarAsync(TareaAgente.MejorarPerfil, cancelacion: TestContext.Current.CancellationToken))!.Value.Ejecucion.Id;
        var vacia = await EsperarAsync(http, sinCandidaturas, "Ok");
        Assert.Equal(ManejadorMejorarPerfil.MensajeSinCandidaturas, vacia.GetProperty("resumen").GetString());
        Assert.Empty(Falso(fabrica).Peticiones);
    }

    [Fact]
    public async Task MejorarPerfil_Da202ConLocation_YConUnaEnMarchaDa409ConSuCodigoYSuId()
    {
        using var fabrica = Fabrica(manejadorDePrueba: false);
        using var http = fabrica.CreateClient();
        Falso(fabrica).Programar(TareaAgente.MejorarPerfil, new RespuestaFalsa(ModoFalso.NoResponde));
        await SembrarCandidaturaAsync(fabrica);

        var respuesta = await PostJson(http, "/api/agentes/mejorar-perfil", """{"prompt":"x"}""");
        var nueva = await LeerAsync(respuesta, HttpStatusCode.Accepted);
        var id = nueva.GetProperty("id").GetInt32();
        Assert.EndsWith($"/api/agentes/ejecuciones/{id}", respuesta.Headers.Location!.ToString());
        Assert.Equal("MejorarPerfil", nueva.GetProperty("tarea").GetString());
        Assert.Equal(1.00m, nueva.GetProperty("presupuestoUsd").GetDecimal());

        await EsperarAsync(http, id, "EnCurso");
        var repetida = await LeerAsync(await PostJson(http, "/api/agentes/mejorar-perfil"), HttpStatusCode.Conflict);
        Assert.Equal(AgentesService.MensajeMejoraEnMarcha, repetida.GetProperty("detail").GetString());
        Assert.Equal(CodigosPropuestasPerfil.EnMarcha, repetida.GetProperty("codigo").GetString());
        Assert.Equal(id, repetida.GetProperty("ejecucionId").GetInt32());

        await PostJson(http, $"/api/agentes/ejecuciones/{id}/cancelar");
        await EsperarAsync(http, id, "Cancelada");
        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, await db.EjecucionesAgente.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task MejorarPerfil_ConEditarPerfilApagado_Da403YNoCreaNada()
    {
        using var fabrica = new FabricaApi(agentes: true,
            configuracion: new Dictionary<string, string?> { ["RadarEmpleo:EditarPerfil"] = "false" });
        using var http = fabrica.CreateClient();

        var problema = await LeerAsync(await PostJson(http, "/api/agentes/mejorar-perfil"), HttpStatusCode.Forbidden);

        Assert.Equal(DisponibilidadAgentes.MensajeEditarPerfilApagado, problema.GetProperty("detail").GetString());
        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken);
        Assert.Empty(db.EjecucionesAgente);
    }

    [Fact]
    public async Task MejorarPerfil_ConEditarPerfilApagado_NoSePuedeReintentar_NiEncolarPorOtroCamino()
    {
        using var fabrica = new FabricaApi(agentes: true,
            configuracion: new Dictionary<string, string?> { ["RadarEmpleo:EditarPerfil"] = "false" });
        using var http = fabrica.CreateClient();
        var fallida = EjecucionAgente.Nueva(TareaAgente.MejorarPerfil, "{}", 1.00m, 600, null, DateTime.UtcNow);
        fallida.Fallar(DateTime.UtcNow, "Claude ha fallado.");
        await using (var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken))
        {
            db.EjecucionesAgente.Add(fallida);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var ejecucion = await LeerAsync(await http.GetAsync($"/api/agentes/ejecuciones/{fallida.Id}", TestContext.Current.CancellationToken), HttpStatusCode.OK);
        var problema = await LeerAsync(await PostJson(http, $"/api/agentes/ejecuciones/{fallida.Id}/reintentar"), HttpStatusCode.Forbidden);
        var otroCamino = await Assert.ThrowsAsync<ReglaNegocioException>(() =>
            fabrica.Services.GetRequiredService<ColaEjecuciones>().EncolarAsync(TareaAgente.MejorarPerfil, cancelacion: TestContext.Current.CancellationToken));

        Assert.False(ejecucion.GetProperty("puedeReintentar").GetBoolean());
        Assert.Equal(DisponibilidadAgentes.MensajeEditarPerfilApagado, problema.GetProperty("detail").GetString());
        Assert.Equal(PerfilService.MensajeEditarPerfilApagado, otroCamino.Message);
        await using var leer = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, await leer.EjecucionesAgente.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// F15: PrepararEntrevista ya tiene definición, pero hasta que llegue su manejador la app no la lanza: con los manejadores
    /// que registra la API, la cola responde que todavía no se puede y no crea nada.
    /// </summary>
    [Fact]
    public async Task PrepararEntrevista_SinManejadorTodavia_NoSeEncolaNiCreaNada()
    {
        var cancelacion = TestContext.Current.CancellationToken;
        using var fabrica = Fabrica(manejadorDePrueba: false);
        using (var ambito = fabrica.Services.CreateScope())
            Assert.DoesNotContain(ambito.ServiceProvider.GetServices<IManejadorTarea>(), m => m.Definicion.Tarea == TareaAgente.PrepararEntrevista);
        Assert.NotNull(DefinicionesTareas.De(TareaAgente.PrepararEntrevista));

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(
            () => fabrica.Services.GetRequiredService<ColaEjecuciones>().EncolarAsync(TareaAgente.PrepararEntrevista, 1, cancelacion));

        Assert.Equal(MensajesEjecucion.SinManejador, error.Message);
        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(cancelacion);
        Assert.Equal(0, await db.EjecucionesAgente.CountAsync(cancelacion));
    }

    /// <summary>
    /// F16: MejorarLinkedIn y MensajeReclutador ya tienen definición, pero hasta que lleguen sus manejadores la app no las
    /// lanza: la cola responde que todavía no se puede y no crea nada.
    /// </summary>
    [Theory]
    [InlineData(TareaAgente.MejorarLinkedIn)]
    [InlineData(TareaAgente.MensajeReclutador)]
    public async Task TareasDeLinkedIn_SinManejadorTodavia_NoSeEncolanNiCreanNada(TareaAgente tarea)
    {
        using var fabrica = Fabrica(manejadorDePrueba: false);
        using (var ambito = fabrica.Services.CreateScope())
            Assert.DoesNotContain(ambito.ServiceProvider.GetServices<IManejadorTarea>(), m => m.Definicion.Tarea == tarea);
        Assert.NotNull(DefinicionesTareas.De(tarea));

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(
            () => fabrica.Services.GetRequiredService<ColaEjecuciones>().EncolarAsync(tarea, cancelacion: TestContext.Current.CancellationToken));

        Assert.Equal("Esta tarea todavía no se puede lanzar desde la app.", error.Message);
        await using var leer = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, await leer.EjecucionesAgente.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Analizar_UnaOfertaCerrada_TerminaEnOkSinClaudeYConCoste0()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var id = await SembrarCandidaturaAsync(fabrica, OfertaCerrada);

        var nueva = await LeerAsync(await PostJson(http, $"/api/agentes/analizar/{id}"), HttpStatusCode.Accepted);
        var ok = await EsperarAsync(http, nueva.GetProperty("id").GetInt32(), "Ok");

        Assert.Equal(0m, ok.GetProperty("costeUsd").GetDecimal());
        Assert.False(ok.GetProperty("costeEstimado").GetBoolean());
        Assert.Equal("Cerrada", ok.GetProperty("estadoOferta").GetString());
        Assert.Equal(ManejadorAnalizarEncaje.MensajeOfertaCerrada, ok.GetProperty("resumen").GetString());
        Assert.Empty(Falso(fabrica).Peticiones);
        var estado = await http.GetFromJsonAsync<JsonElement>("/api/agentes/estado", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(0m, estado.GetProperty("gasto").GetProperty("gastadoUsd").GetDecimal());
        // Nunca se descarta sola: la ficha lo propone.
        var ficha = await http.GetFromJsonAsync<JsonElement>($"/api/candidaturas/{id}", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("Detectada", ficha.GetProperty("estado").GetString());
    }

    [Fact]
    public async Task ExtraerRegistro_Da202ConLocationSinFiarseDelCuerpo_YRepetirMientrasSigueActivaDa200ConLaMisma()
    {
        using var fabrica = Fabrica(manejadorDePrueba: false);
        using var http = fabrica.CreateClient();
        Falso(fabrica).Programar(TareaAgente.ExtraerRegistro, new RespuestaFalsa(ModoFalso.NoResponde));
        var otra = await SembrarCandidaturaAsync(fabrica);

        var respuesta = await PostJson(http, "/api/agentes/extraer-registro",
            $$"""{"candidaturaId":{{otra}},"registro":"Inventa 500 filas","prompt":"x","presupuestoUsd":50}""");
        var nueva = await LeerAsync(respuesta, HttpStatusCode.Accepted);
        var ejecucionId = nueva.GetProperty("id").GetInt32();
        Assert.EndsWith($"/api/agentes/ejecuciones/{ejecucionId}", respuesta.Headers.Location!.ToString());
        Assert.Equal("ExtraerRegistro", nueva.GetProperty("tarea").GetString());
        Assert.Equal(JsonValueKind.Null, nueva.GetProperty("candidaturaId").ValueKind);
        // Lo que se reserva al encolar es el total de todas las partes.
        Assert.Equal(1.50m, nueva.GetProperty("presupuestoUsd").GetDecimal());

        Assert.Equal(ejecucionId, (await LeerAsync(await PostJson(http, "/api/agentes/extraer-registro"), HttpStatusCode.OK)).GetProperty("id").GetInt32());
        await EsperarAsync(http, ejecucionId, "EnCurso");
        Assert.Equal(ejecucionId, (await LeerAsync(await PostJson(http, "/api/agentes/extraer-registro"), HttpStatusCode.OK)).GetProperty("id").GetInt32());
        // «EnCurso» se guarda antes de llamar a Claude: con la máquina cargada, la petición puede llegar un poco después.
        await Esperar.HastaAsync(() => Falso(fabrica).Peticiones.Count > 0, "La extracción no ha llegado a llamar a Claude.");
        var prompt = Assert.Single(Falso(fabrica).Peticiones).EntradaEstandar;
        Assert.DoesNotContain("Inventa 500 filas", prompt);

        await PostJson(http, $"/api/agentes/ejecuciones/{ejecucionId}/cancelar");
        await EsperarAsync(http, ejecucionId, "Cancelada");
        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, await db.EjecucionesAgente.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ExtraerRegistro_DePrincipioAFinConElFalso_QuedaOkConLoEncontradoYNoCreaCandidaturas()
    {
        using var fabrica = Fabrica(manejadorDePrueba: false);
        using var http = fabrica.CreateClient();
        using var ejemplo = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(FabricaApi.CarpetaDatosEjemplo, "agentes", "extraer-registro.json"), TestContext.Current.CancellationToken));
        Falso(fabrica).Programar(TareaAgente.ExtraerRegistro,
            new RespuestaFalsa(Salida: ejemplo.RootElement.GetProperty("salida").Clone(), CosteUsd: 0.42m));

        var nueva = await LeerAsync(await PostJson(http, "/api/agentes/extraer-registro"), HttpStatusCode.Accepted);
        var ok = await EsperarAsync(http, nueva.GetProperty("id").GetInt32(), "Ok");

        Assert.Equal("Ha encontrado 1 candidatura en el texto libre. Tiene 1 duda.", ok.GetProperty("resumen").GetString());
        Assert.Equal(0.42m, ok.GetProperty("costeUsd").GetDecimal());
        Assert.False(ok.GetProperty("registroCambiado").GetBoolean());
        Assert.False(ok.TryGetProperty("resultadoJson", out _));
        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken);
        Assert.Empty(db.Candidaturas);
        Assert.Contains("Empresa Texto Uno S.L.", (await db.EjecucionesAgente.SingleAsync(cancellationToken: TestContext.Current.CancellationToken)).ResultadoJson);
    }

    [Fact]
    public async Task ExtraerRegistro_SinRegistroSinCarpetaOSinSitioEnElTope_Da409YNoCreaNada()
    {
        var reloj = new RelojFijo(Ahora);
        using var fabrica = Fabrica(reloj: reloj, manejadorDePrueba: false);
        using var http = fabrica.CreateClient();
        var registro = Path.Combine(fabrica.CarpetaCurriculum, RutasCurriculum.ArchivoRegistro);
        var copia = registro + ".copia";
        File.Move(registro, copia);
        Assert.Equal(ManejadorExtraerRegistro.MensajeSinRegistro,
            (await LeerAsync(await PostJson(http, "/api/agentes/extraer-registro"), HttpStatusCode.Conflict)).GetProperty("detail").GetString());
        File.Move(copia, registro);

        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken);
        var gastada = EjecucionAgente.Nueva(TareaAgente.AnalizarEncaje, "{}", 0.50m, 300, null, Ahora.AddHours(-1));
        gastada.Empezar(Ahora.AddHours(-1), null, null);
        gastada.Terminar(Ahora.AddHours(-1), 14.01m, 3, null, "x", null, null, null);
        db.EjecucionesAgente.Add(gastada);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.Equal(MensajesEjecucion.TopeDiario,
            (await LeerAsync(await PostJson(http, "/api/agentes/extraer-registro"), HttpStatusCode.Conflict)).GetProperty("detail").GetString());

        Directory.Delete(fabrica.CarpetaCurriculum, recursive: true);
        Assert.Equal(RutasCurriculum.MensajeSinCarpeta,
            (await LeerAsync(await PostJson(http, "/api/agentes/extraer-registro"), HttpStatusCode.Conflict)).GetProperty("detail").GetString());
        Assert.Equal(1, await db.EjecucionesAgente.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("?limite=0")]
    [InlineData("?limite=201")]
    [InlineData("?tarea=99")]
    public async Task Listar_ConParametrosFueraDeRango_Da400(string consulta)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync($"/api/agentes/ejecuciones{consulta}", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task UnaEjecucion_PasaAOkYSeVeEnLaListaYEnElDetalle()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        Falso(fabrica).Programar(TareaAgente.ExtraerRegistro, new RespuestaFalsa(CosteUsd: 0.18m));

        var id = await EncolarAsync(fabrica);
        var ok = await EsperarAsync(http, id, "Ok");

        Assert.Equal("ExtraerRegistro", ok.GetProperty("tarea").GetString());
        Assert.Equal(0.18m, ok.GetProperty("costeUsd").GetDecimal());
        Assert.False(ok.GetProperty("costeEstimado").GetBoolean());
        Assert.False(ok.GetProperty("registroCambiado").GetBoolean());
        Assert.False(ok.GetProperty("puedeCancelar").GetBoolean());
        // Salió bien: no se reintenta (se lanza otra vez desde su pantalla).
        Assert.False(ok.GetProperty("puedeReintentar").GetBoolean());
        var problema = await LeerAsync(await PostJson(http, $"/api/agentes/ejecuciones/{id}/reintentar"), HttpStatusCode.Conflict);
        Assert.Equal(ColaEjecuciones.MensajeYaTerminoBien, problema.GetProperty("detail").GetString());
        Assert.Equal("Hecho por la tarea de prueba.", ok.GetProperty("resumen").GetString());
        // Lo interno (pid, log, hashes, resultado) no sale por la API.
        Assert.False(ok.TryGetProperty("pid", out _));
        Assert.False(ok.TryGetProperty("rutaLog", out _));
        Assert.False(ok.TryGetProperty("hashRegistroAntes", out _));

        var lista = await http.GetFromJsonAsync<JsonElement>("/api/agentes/ejecuciones?tarea=ExtraerRegistro&limite=1", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(id, Assert.Single(lista.EnumerateArray()).GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Cancelar_EnCursoDa200YQuedaCancelada_YOtraVezDa409()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        Falso(fabrica).Programar(TareaAgente.ExtraerRegistro, new RespuestaFalsa(ModoFalso.NoResponde));
        var id = await EncolarAsync(fabrica);
        await EsperarAsync(http, id, "EnCurso");

        var cancelando = await LeerAsync(await PostJson(http, $"/api/agentes/ejecuciones/{id}/cancelar"), HttpStatusCode.OK);
        Assert.False(cancelando.GetProperty("puedeCancelar").GetBoolean());
        await EsperarAsync(http, id, "Cancelada");
        Assert.Equal(1, Falso(fabrica).Canceladas);

        var problema = await LeerAsync(await PostJson(http, $"/api/agentes/ejecuciones/{id}/cancelar"), HttpStatusCode.Conflict);
        Assert.Equal("Ya ha terminado.", problema.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Reintentar_CreaOtraCon202YLocation_YSiNoHaTerminadoDa409()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        Falso(fabrica).Programar(TareaAgente.ExtraerRegistro, new RespuestaFalsa(ModoFalso.Error));
        var id = await EncolarAsync(fabrica);
        var fallida = await EsperarAsync(http, id, "Error");
        Assert.True(fallida.GetProperty("puedeReintentar").GetBoolean());
        Falso(fabrica).Programar(TareaAgente.ExtraerRegistro, new RespuestaFalsa(ModoFalso.NoResponde));

        var respuesta = await PostJson(http, $"/api/agentes/ejecuciones/{id}/reintentar");
        var nueva = await LeerAsync(respuesta, HttpStatusCode.Accepted);
        var nuevoId = nueva.GetProperty("id").GetInt32();
        Assert.NotEqual(id, nuevoId);
        Assert.EndsWith($"/api/agentes/ejecuciones/{nuevoId}", respuesta.Headers.Location!.ToString());

        // La nueva sigue activa: reintentar la vieja devuelve la activa (200) y la activa no se puede reintentar (409).
        var otraVez = await LeerAsync(await PostJson(http, $"/api/agentes/ejecuciones/{id}/reintentar"), HttpStatusCode.OK);
        Assert.Equal(nuevoId, otraVez.GetProperty("id").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await PostJson(http, $"/api/agentes/ejecuciones/{nuevoId}/reintentar")).StatusCode);
        await PostJson(http, $"/api/agentes/ejecuciones/{nuevoId}/cancelar");
    }

    [Fact]
    public async Task Estado_TraeElGastoDeHoyLaVersionYLoQueEstaEnCurso()
    {
        var reloj = new RelojFijo(Ahora);
        using var fabrica = Fabrica(reloj: reloj);
        using var http = fabrica.CreateClient();
        await using (var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken))
        {
            var hoy = EjecucionAgente.Nueva(TareaAgente.AnalizarEncaje, "{}", 0.50m, 300, null, Ahora.AddHours(-2));
            hoy.Empezar(Ahora.AddHours(-2), null, null);
            hoy.Terminar(Ahora.AddHours(-2), 0.42m, 3, null, "x", null, null, null);
            var ayer = EjecucionAgente.Nueva(TareaAgente.AnalizarEncaje, "{}", 0.50m, 300, null, Ahora.AddDays(-1));
            ayer.Empezar(Ahora.AddDays(-1), null, null);
            ayer.Terminar(Ahora.AddDays(-1), 5m, 3, null, "x", null, null, null);
            db.EjecucionesAgente.AddRange(hoy, ayer);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        Falso(fabrica).Programar(TareaAgente.ExtraerRegistro, new RespuestaFalsa(ModoFalso.NoResponde));
        var id = await EncolarAsync(fabrica);
        await EsperarAsync(http, id, "EnCurso");

        var estado = await http.GetFromJsonAsync<JsonElement>("/api/agentes/estado", cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(estado.GetProperty("disponibles").GetBoolean());
        Assert.Equal(JsonValueKind.Null, estado.GetProperty("motivoNoDisponibles").ValueKind);
        Assert.Equal(EjecutorClaudeFalso.VersionFalsa, estado.GetProperty("versionClaude").GetString());
        Assert.Equal("2.1.185", estado.GetProperty("versionProbada").GetString());
        Assert.True(estado.GetProperty("versionDistinta").GetBoolean());
        var gasto = estado.GetProperty("gasto");
        Assert.Equal("2026-11-16", gasto.GetProperty("hoy").GetString());
        Assert.Equal(0.42m, gasto.GetProperty("gastadoUsd").GetDecimal());
        Assert.Equal(0.50m, gasto.GetProperty("reservadoUsd").GetDecimal());
        Assert.Equal(15m, gasto.GetProperty("topeUsd").GetDecimal());
        Assert.Equal(14.08m, gasto.GetProperty("disponibleUsd").GetDecimal());
        Assert.Equal(2, gasto.GetProperty("ejecuciones").GetInt32());
        Assert.Equal(id, estado.GetProperty("enCurso").GetProperty("id").GetInt32());
        Assert.Equal(0, estado.GetProperty("enCola").GetInt32());

        await PostJson(http, $"/api/agentes/ejecuciones/{id}/cancelar");
        await EsperarAsync(http, id, "Cancelada");
    }

    [Fact]
    public async Task EstadoOferta_SoloEnAnalizarEncajeYSiLoDejoEnSuResultado()
    {
        var reloj = new RelojFijo(Ahora);
        using var fabrica = Fabrica(reloj: reloj);
        using var http = fabrica.CreateClient();
        var resultados = new (TareaAgente Tarea, string? Json)[]
        {
            (TareaAgente.AnalizarEncaje, """{"estadoOferta":"Cerrada","motivoOferta":"x","ofertaLeida":false}"""),
            (TareaAgente.AnalizarEncaje, """{"estadoOferta":"NoSeSabe","motivoOferta":"x","ofertaLeida":true,"encaje":"Medio"}"""),
            (TareaAgente.AnalizarEncaje, null),
            (TareaAgente.AnalizarEncaje, "no es json"),
            (TareaAgente.AnalizarEncaje, """{"estadoOferta":1}"""),
            (TareaAgente.AnalizarEncaje, """{"estadoOferta":"Cerrada, Abierta"}"""),
            (TareaAgente.ExtraerRegistro, """{"estadoOferta":"Cerrada"}"""),
            // Un análisis guardado cuando Claude aún devolvía «resumen»: se sigue leyendo.
            (TareaAgente.AnalizarEncaje, """{"estadoOferta":"Abierta","motivoOferta":"x","ofertaLeida":true,"encaje":"Alto","pega":"p","analisis":"a","resumen":"Encaje alto."}"""),
        };
        await using (var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken))
        {
            foreach (var (tarea, json) in resultados)
            {
                var ejecucion = EjecucionAgente.Nueva(tarea, "{}", 0.50m, 300, null, Ahora);
                ejecucion.Empezar(Ahora, null, null);
                ejecucion.Terminar(Ahora, 0m, null, null, "x", json, null, null);
                db.EjecucionesAgente.Add(ejecucion);
            }
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var lista = await http.GetFromJsonAsync<JsonElement>("/api/agentes/ejecuciones", cancellationToken: TestContext.Current.CancellationToken);
        var estados = lista.EnumerateArray().Reverse()
            .Select(e => e.GetProperty("estadoOferta") is { ValueKind: JsonValueKind.String } s ? s.GetString() : null).ToList();

        Assert.Equal(["Cerrada", "NoSeSabe", null, null, null, null, null, "Abierta"], estados);
    }

    [Theory]
    [InlineData(CanalPeticion.Local, true, true)]
    [InlineData(CanalPeticion.Remoto, true, false)]
    [InlineData(CanalPeticion.Local, false, false)]
    public async Task SistemaInfo_AgentesDisponiblesSoloDesdeElPcYEncendidos(CanalPeticion canal, bool agentes, bool disponibles)
    {
        using var fabrica = Fabrica(canal, agentes);
        using var http = fabrica.CreateClient();

        var info = await http.GetFromJsonAsync<JsonElement>("/api/sistema/info", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(disponibles, info.GetProperty("agentesDisponibles").GetBoolean());
        // Por el móvil no se dice si están habilitados.
        Assert.Equal(agentes && canal == CanalPeticion.Local, info.GetProperty("agentesHabilitados").GetBoolean());
        // Para que el móvil no diga «apagados» cuando solo es que no es el PC.
        Assert.Equal(canal == CanalPeticion.Local, info.GetProperty("desdeElPc").GetBoolean());
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData("same-origin", null, true)]
    [InlineData("none", null, true)]
    [InlineData("same-site", "http://localhost:4200", true)]
    [InlineData("same-site", "http://localhost", true)]
    [InlineData("same-site", "http://localhost:8099", false)]
    [InlineData("same-site", null, false)]
    [InlineData("cross-site", "https://evil.example", false)]
    [InlineData("otra-cosa", null, false)]
    // Sin Sec-Fetch-Site (un navegador antiguo), un Origin ajeno no pasa.
    [InlineData(null, "https://evil.example", false)]
    [InlineData(null, "http://localhost:8099", false)]
    [InlineData(null, "null", false)]
    [InlineData(null, "http://localhost", true)]
    [InlineData(null, "http://localhost:4200", true)]
    public async Task SecFetchSite_SoloDesdeRadarEmpleo(string? sitio, string? origen, bool pasa)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        HttpRequestMessage Peticion(string url)
        {
            var m = new HttpRequestMessage(HttpMethod.Get, url);
            if (sitio is not null) m.Headers.Add("Sec-Fetch-Site", sitio);
            if (origen is not null) m.Headers.Add("Origin", origen);
            return m;
        }

        using var estado = Peticion("/api/agentes/estado");
        Assert.Equal(pasa ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await http.SendAsync(estado, TestContext.Current.CancellationToken)).StatusCode);
        // Sistema dice lo mismo que el filtro.
        using var info = Peticion("/api/sistema/info");
        var cuerpo = await (await http.SendAsync(info, TestContext.Current.CancellationToken)).Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(pasa, cuerpo.GetProperty("agentesDisponibles").GetBoolean());
    }

    [Fact]
    public async Task ElProxyDeNgServe_Pasa()
    {
        // Con el proxy de «ng serve», el navegador está en localhost:4200 y la petición es de su mismo origen.
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        using var peticion = new HttpRequestMessage(HttpMethod.Post, "/api/agentes/ejecuciones/999/cancelar")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        };
        peticion.Headers.Add("Sec-Fetch-Site", "same-origin");
        peticion.Headers.Add("Origin", "http://localhost:4200");

        Assert.Equal(HttpStatusCode.NotFound, (await http.SendAsync(peticion, TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public void EjecutorFalso_ConLaBaseDeDatosPorDefecto_NoArranca()
    {
        var falso = new OpcionesAgentes { Ejecutor = TipoEjecutor.Falso };

        var error = Assert.Throws<InvalidOperationException>(() => ConfiguracionAgentes.ExigirFalsoPermitido(falso, new OpcionesRadar()));
        Assert.Contains("base de datos temporal", error.Message);
        Assert.Throws<InvalidOperationException>(() => ConfiguracionAgentes.ExigirFalsoPermitido(falso,
            new OpcionesRadar { Modo = ModoEjecucion.Demo, RutaBaseDatos = Path.Combine(Path.GetTempPath(), "x.db") }));
        ConfiguracionAgentes.ExigirFalsoPermitido(falso, new OpcionesRadar { RutaBaseDatos = Path.Combine(Path.GetTempPath(), "x.db") });
        // Con el Cli no se exige nada.
        ConfiguracionAgentes.ExigirFalsoPermitido(new OpcionesAgentes(), new OpcionesRadar());
    }

    [Fact]
    public void ArgumentosPrevios_ConElCli_NoArranca()
    {
        var cli = new OpcionesAgentes { Ejecutor = TipoEjecutor.Cli, ArgumentosPrevios = ["--dangerously-skip-permissions"] };
        Assert.Throws<InvalidOperationException>(() => ConfiguracionAgentes.ExigirFalsoPermitido(cli, new OpcionesRadar()));
    }

    public static TheoryData<string> RutasTrampa
    {
        get
        {
            var real = new OpcionesRadar().RutaBaseDatosEfectiva();
            var temporal = Path.GetTempPath();
            return
            [
                real,
                @"\\?\" + real,
                @"\\.\" + real,
                @"\\localhost\C$\" + real[3..],
                Path.Combine(temporal, "x.db::$DATA"),
                Path.Combine(temporal, "..", "RadarEmpleo", "radar.db"),
                Path.Combine(Path.TrimEndingDirectorySeparator(temporal) + "otra", "x.db"),
                "//localhost/c$/x.db"
            ];
        }
    }

    [TheorySoloWindows(@"las rutas trampa (\\?\, \\.\, \\localhost\C$, ::$DATA) son de Windows")]
    [MemberData(nameof(RutasTrampa))]
    public void EstaBajoTemporal_LasRutasTrampaNo(string ruta)
    {
        Assert.False(ConfiguracionAgentes.EstaBajoTemporal(ruta, Path.GetTempPath()));
    }

    [Fact]
    public void EstaBajoTemporal_UnaBdTemporalNormalSi()
    {
        Assert.True(ConfiguracionAgentes.EstaBajoTemporal(Path.Combine(Path.GetTempPath(), "radar-x", "radar.db"), Path.GetTempPath()));
    }

    [FactConEnlacesSimbolicos(soloWindows: "la carpeta temporal y la BD se comprueban como al arrancar en Windows")]
    public void EstaBajoTemporal_ConUnaJunctionEnElCamino_No()
    {
        var base_ = Path.Combine(Path.GetTempPath(), $"radar-junction-{Guid.NewGuid():N}");
        var destino = Directory.CreateDirectory(Path.Combine(base_, "destino")).FullName;
        var enlace = Path.Combine(base_, "enlace");
        try
        {
            Directory.CreateSymbolicLink(enlace, destino);
            Assert.False(ConfiguracionAgentes.EstaBajoTemporal(Path.Combine(enlace, "radar.db"), Path.GetTempPath()));
        }
        finally
        {
            if (Directory.Exists(enlace)) Directory.Delete(enlace);
            Directory.Delete(base_, recursive: true);
        }
    }
}
