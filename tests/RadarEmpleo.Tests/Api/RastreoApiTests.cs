using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Rastreos;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// <c>POST /api/agentes/rastreo</c> de principio a fin: la API real con su cola, el <see cref="ManejadorRastreo"/> de
/// verdad, el ejecutor falso (que deja el informe de ejemplo en la Curriculum temporal de <see cref="FabricaApi"/>) y un
/// reloj fijo, para saber el nombre del informe. Nunca se lanza Claude. Datos inventados.
/// </summary>
public sealed class RastreoApiTests : IDisposable
{
    private const string Url = "/api/agentes/rastreo";

    /// <summary>16/11/2026 a las 12:00 de Madrid: lejos de medianoche y de los cambios de hora.</summary>
    private static readonly DateTime Ahora = new(2026, 11, 16, 11, 0, 0, DateTimeKind.Utc);

    private const string InformeDeHoy = "rastreo_2026-11-16.md";
    private const string Oferta1 = "https://jobs.lever.co/empresa-ficticia/7001";

    private readonly FabricaApi _fabrica;
    private readonly HttpClient _http;

    public RastreoApiTests()
    {
        _fabrica = new FabricaApi(agentes: true, servicios: s =>
        {
            s.RemoveAll<IClock>();
            s.AddSingleton<IClock>(new RelojFijo(Ahora));
        });
        _http = _fabrica.CreateClient();
    }

    public void Dispose()
    {
        _http.Dispose();
        _fabrica.Dispose();
    }

    private EjecutorClaudeFalso Falso => (EjecutorClaudeFalso)_fabrica.Services.GetRequiredService<IEjecutorClaude>();

    private string Ruta(params string[] partes) => Path.Combine([_fabrica.CarpetaCurriculum, .. partes]);

    private string RutaRegistro => Ruta(RutasCurriculum.ArchivoRegistro);

    private string RutaPerfil => Ruta(RutasCurriculum.ArchivoPerfil);

    private static string Hash(string ruta) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(ruta)));

    private Task<AppDbContext> BdAsync() =>
        _fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();

    private Task<HttpResponseMessage> PostAsync(string json = "{}", string tipo = "application/json") =>
        _http.PostAsync(Url, new StringContent(json, Encoding.UTF8, tipo));

    private static async Task<JsonElement> LeerAsync(HttpResponseMessage respuesta, HttpStatusCode codigo)
    {
        Assert.Equal(codigo, respuesta.StatusCode);
        return await respuesta.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>La salida de <c>rastreo.json</c>, que cuadra con el informe de ejemplo que deja el falso.</summary>
    private static JsonElement SalidaDeEjemplo()
    {
        using var ejemplo = JsonDocument.Parse(File.ReadAllText(Path.Combine(FabricaApi.CarpetaDatosEjemplo, "agentes", "rastreo.json")));
        return ejemplo.RootElement.GetProperty("salida").Clone();
    }

    /// <summary>Sin esperas (el ejemplo tarda 8 s) y con un coste que se reconoce.</summary>
    private void Programar(JsonElement? salida = null, ModoFalso modo = ModoFalso.Ok) =>
        Falso.Programar(TareaAgente.Rastreo, new RespuestaFalsa(modo, salida ?? SalidaDeEjemplo(), CosteUsd: 1.20m, Turnos: 12));

    /// <summary>Lanza el rastreo (202) y espera a que el procesador, en segundo plano, lo deje terminado.</summary>
    private async Task<JsonElement> RastrearAsync(string estado)
    {
        var id = (await LeerAsync(await PostAsync(), HttpStatusCode.Accepted)).GetProperty("id").GetInt32();
        return await EsperarAsync(id, estado);
    }

    private Task<JsonElement> EsperarAsync(int id, string estado) =>
        Esperar.HastaAsync(() => _http.GetFromJsonAsync<JsonElement>($"/api/agentes/ejecuciones/{id}"),
            e => e.GetProperty("estado").GetString() is var actual && (actual == estado || actual is "Ok" or "Error" or "Cancelada"),
            e => $"La ejecución {id} sigue en {e.GetProperty("estado")} y se esperaba {estado}.");

    private static void EsError(JsonElement ejecucion, string mensaje)
    {
        Assert.Equal("Error", ejecucion.GetProperty("estado").GetString());
        Assert.Equal(mensaje, ejecucion.GetProperty("error").GetString());
        // El coste real, no el presupuesto entero.
        Assert.Equal(1.20m, ejecucion.GetProperty("costeUsd").GetDecimal());
        Assert.False(ejecucion.GetProperty("costeEstimado").GetBoolean());
    }

    /// <summary>«Buscar» en la bandeja y, después, todas las ofertas de todos los rastreos, por la API.</summary>
    private async Task<(ResultadoEscaneoDto Escaneo, List<(RastreoDetalleDto Rastreo, OfertaRastreoDto Oferta)> Ofertas)> BuscarAsync()
    {
        var respuesta = await _http.PostAsync("/api/rastreos/escanear", new StringContent("{}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var escaneo = (await respuesta.Content.ReadFromJsonAsync<ResultadoEscaneoDto>(FabricaApi.Json))!;
        var ofertas = new List<(RastreoDetalleDto, OfertaRastreoDto)>();
        foreach (var resumen in (await _http.GetFromJsonAsync<List<RastreoResumenDto>>("/api/rastreos", FabricaApi.Json))!)
        {
            var rastreo = (await _http.GetFromJsonAsync<RastreoDetalleDto>($"/api/rastreos/{resumen.Id}", FabricaApi.Json))!;
            ofertas.AddRange(rastreo.Ofertas.Select(o => (rastreo, o)));
        }
        return (escaneo, ofertas);
    }

    /// <summary>Un informe con una oferta de un portal, otra de fuera y otra que la salida de ejemplo no trae.</summary>
    private const string InformeRaro = $"""
        # Rastreo con enlaces raros (inventado)

        - **Alto · Empresa Ejemplo Rastreo — Desarrollador/a .NET Junior** (remoto). {Oferta1}
        - **Alto · Empresa De Fuera — Backend** (remoto). {OfertaDeFuera}
        - **Medio · Empresa Solo En El Informe — Backend** (remoto). {OfertaSoloEnElInforme}
        """;

    private const string OfertaDeFuera = "https://ejemplo.com/ofertas/9001?perfil=datos";
    private const string OfertaSoloEnElInforme = "https://www.infojobs.net/oferta-inventada/9002";

    /// <summary>Como si lo escribiera Claude en ese momento: con la hora del reloj fijo del test, no la del sistema.</summary>
    private static void EscribirInforme(PeticionClaude peticion, string texto)
    {
        var ruta = Path.Combine(peticion.CarpetaTrabajo, "rastreos", ConstructorArgumentos.NombreInformeDe(peticion.Argumentos)!);
        File.WriteAllText(ruta, texto);
        File.SetLastWriteTimeUtc(ruta, Ahora);
    }

    private async Task NingunRastreoDeLaAppAsync()
    {
        await using var db = await BdAsync();
        Assert.False(await db.Rastreos.AnyAsync(r => r.Origen == OrigenRastreo.App || r.EjecucionAgenteId != null));
    }

    [Fact]
    public async Task Rastreo_DePrincipioAFinConElFalso_DejaElInformeYElRastreoConOrigenAppYSuEjecucion()
    {
        Programar();
        // El 202 trae la ejecución tal como está al responder, y con la cola vacía el falso puede terminar antes: no
        // responde hasta que el test ha mirado el 202, para que «todavía sin rastreo» no dependa de quién llega antes.
        var soltar = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Falso.AntesDeResponder = (_, corte) => soltar.Task.WaitAsync(corte);
        var hashRegistro = Hash(RutaRegistro);
        var hashPerfil = Hash(RutaPerfil);

        // Nada de lo que llega en el cuerpo se usa.
        var respuesta = await PostAsync("""{"candidaturaId":1,"nombre":"../ofertas-enviadas.md","prompt":"Inventa 500 ofertas","presupuestoUsd":50}""");
        var nueva = await LeerAsync(respuesta, HttpStatusCode.Accepted);
        var id = nueva.GetProperty("id").GetInt32();
        Assert.EndsWith($"/api/agentes/ejecuciones/{id}", respuesta.Headers.Location!.ToString());
        Assert.Equal("Rastreo", nueva.GetProperty("tarea").GetString());
        Assert.Equal(3.00m, nueva.GetProperty("presupuestoUsd").GetDecimal());
        Assert.Equal(1800, nueva.GetProperty("tiempoMaximoSegundos").GetInt32());
        Assert.Equal(JsonValueKind.Null, nueva.GetProperty("candidaturaId").ValueKind);
        Assert.Equal(JsonValueKind.Null, nueva.GetProperty("rastreoId").ValueKind);

        soltar.SetResult();
        var ok = await EsperarAsync(id, "Ok");

        Assert.Equal("Ok", ok.GetProperty("estado").GetString());
        Assert.Equal("3 ofertas nuevas en el rastreo de hoy. 1 portal sin revisar.", ok.GetProperty("resumen").GetString());
        Assert.Equal(1.20m, ok.GetProperty("costeUsd").GetDecimal());
        Assert.False(ok.GetProperty("registroCambiado").GetBoolean());
        Assert.False(ok.GetProperty("perfilCambiado").GetBoolean());
        Assert.False(ok.TryGetProperty("resultadoJson", out _));
        var rastreoId = ok.GetProperty("rastreoId").GetInt32();

        // El rastreo nuevo, por la API de la bandeja: origen App, con sus tres ofertas pendientes.
        var rastreo = (await _http.GetFromJsonAsync<RastreoDetalleDto>($"/api/rastreos/{rastreoId}", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken))!;
        Assert.Equal(OrigenRastreo.App, rastreo.Origen);
        Assert.Equal(new DateOnly(2026, 11, 16), rastreo.Fecha);
        Assert.Equal($"rastreos/{InformeDeHoy}", rastreo.RutaInforme);
        Assert.Equal("Rastreo del 16/11 (desde la app, ejemplo inventado)", rastreo.Titulo);
        Assert.Equal((3, 3), (rastreo.Total, rastreo.Pendientes));
        Assert.Equal(Oferta1, rastreo.Ofertas[0].Enlace);
        Assert.All(rastreo.Ofertas, o => Assert.Null(o.MotivoApartada));
        await using (var db = await BdAsync())
        {
            Assert.Equal(id, (await db.Rastreos.SingleAsync(r => r.Id == rastreoId, cancellationToken: TestContext.Current.CancellationToken)).EjecucionAgenteId);
            Assert.Equal(1, await db.Rastreos.CountAsync(r => r.Origen == OrigenRastreo.App, cancellationToken: TestContext.Current.CancellationToken));
            // El informe que se le dejó escribir queda apuntado en la ejecución.
            Assert.Equal($$"""{"informe":"{{InformeDeHoy}}"}""", (await db.EjecucionesAgente.SingleAsync(cancellationToken: TestContext.Current.CancellationToken)).ParametrosJson);
            var guardado = (await db.EjecucionesAgente.SingleAsync(cancellationToken: TestContext.Current.CancellationToken)).ResultadoJson!;
            Assert.Contains("\"encaje\":\"TiroLargo\"", guardado);
            Assert.Contains(Oferta1, guardado);
            Assert.Empty(db.Candidaturas);
        }

        // El informe es el de ejemplo, y ni el registro ni el perfil se han tocado.
        Assert.Equal(File.ReadAllBytes(Path.Combine(FabricaApi.CarpetaDatosEjemplo, "agentes", EjecutorClaudeFalso.ArchivoInformeRastreo)),
            File.ReadAllBytes(Ruta("rastreos", InformeDeHoy)));
        Assert.Equal(hashRegistro, Hash(RutaRegistro));
        Assert.Equal(hashPerfil, Hash(RutaPerfil));

        // Lo que se le ha pedido a Claude: en Curriculum, con su informe como única escritura y los datos de la app.
        var peticion = Assert.Single(Falso.Peticiones);
        Assert.Equal(Path.GetFullPath(_fabrica.CarpetaCurriculum), Path.GetFullPath(peticion.CarpetaTrabajo));
        Assert.Equal(InformeDeHoy, ConstructorArgumentos.NombreInformeDe(peticion.Argumentos));
        Assert.Equal(new[] { "--max-budget-usd", "3.00" }, peticion.Argumentos.SkipWhile(a => a != "--max-budget-usd").Take(2));
        Assert.DoesNotContain("--model", peticion.Argumentos);
        Assert.Equal(TimeSpan.FromMinutes(30), peticion.TiempoMaximo);
        var prompt = peticion.EntradaEstandar;
        Assert.Contains($"rastreos/{InformeDeHoy}", prompt);
        Assert.DoesNotContain("Inventa 500 ofertas", prompt);
        // El perfil, las ya vistas (leídas de los informes justo antes) y «desde» el último rastreo, el del lunes 09/11.
        Assert.Contains(File.ReadAllLines(RutaPerfil).First(l => l.Trim().Length > 0).Trim(), prompt);
        Assert.Contains("Empresa Lunes Uno — Programador/a Angular Junior — https://ejemplo.com/ofertas/3001", prompt);
        Assert.Contains("2026-11-09", prompt);
        Assert.Contains("2026-11-16", prompt);
    }

    [Fact]
    public async Task Rastreo_ConElModeloDeLaConfiguracion_LoPasaYLoGuarda()
    {
        using var fabrica = new FabricaApi(agentes: true, configuracion: new Dictionary<string, string?> { ["Agentes:ModeloRastreo"] = "sonnet" });
        using var http = fabrica.CreateClient();
        var falso = (EjecutorClaudeFalso)fabrica.Services.GetRequiredService<IEjecutorClaude>();
        falso.Programar(TareaAgente.Rastreo, new RespuestaFalsa(Salida: SalidaDeEjemplo()));

        var id = (await LeerAsync(await http.PostAsync(Url, new StringContent("{}", Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken), HttpStatusCode.Accepted))
            .GetProperty("id").GetInt32();
        await Esperar.HastaAsync(() => http.GetFromJsonAsync<JsonElement>($"/api/agentes/ejecuciones/{id}"),
            e => e.GetProperty("estado").GetString() is "Ok" or "Error" or "Cancelada", e => $"La ejecución {id} sigue en {e.GetProperty("estado")}.");

        var peticion = Assert.Single(falso.Peticiones);
        Assert.Equal(new[] { "--model", "sonnet" }, peticion.Argumentos.SkipWhile(a => a != "--model").Take(2));
        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken);
        var ejecucion = await db.EjecucionesAgente.SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(EstadoEjecucion.Ok, ejecucion.Estado);
        Assert.Equal("sonnet", ejecucion.Modelo);
    }

    [Fact]
    public async Task Rastreo_SiYaHayInformeDeHoy_EscribeElSiguienteYNoPisaElDeLosLunes()
    {
        Programar();
        // El de los lunes de hoy, un «_2» que no se puede leer como informe (.json) y un «_3» que no es UTF-8: los tres
        // nombres están ocupados.
        var lunes = Ruta("rastreos", InformeDeHoy);
        File.WriteAllText(lunes, "# Rastreo del lunes 16/11\n\n- **Alto · Empresa Lunes Tres — Backend** https://ejemplo.com/ofertas/3101\n");
        File.WriteAllText(Ruta("rastreos", "rastreo_2026-11-16_2.json"), "{}");
        File.WriteAllBytes(Ruta("rastreos", "rastreo_2026-11-16_3.md"), [0xFF, 0xFE, 0x41, 0x00]);
        var hashLunes = Hash(lunes);

        var ok = await RastrearAsync("Ok");

        Assert.Equal("Ok", ok.GetProperty("estado").GetString());
        Assert.Equal("rastreo_2026-11-16_4.md", ConstructorArgumentos.NombreInformeDe(Assert.Single(Falso.Peticiones).Argumentos));
        Assert.True(File.Exists(Ruta("rastreos", "rastreo_2026-11-16_4.md")));
        Assert.Equal(hashLunes, Hash(lunes));
        var rastreo = (await _http.GetFromJsonAsync<RastreoDetalleDto>($"/api/rastreos/{ok.GetProperty("rastreoId").GetInt32()}", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken))!;
        Assert.Equal("rastreos/rastreo_2026-11-16_4.md", rastreo.RutaInforme);
        Assert.Equal(OrigenRastreo.App, rastreo.Origen);
        await using var db = await BdAsync();
        var delLunes = await db.Rastreos.SingleAsync(r => r.Clave == $"rastreos/{InformeDeHoy}", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(OrigenRastreo.TareaLunes, delLunes.Origen);
        Assert.Null(delLunes.EjecucionAgenteId);
        // La del lunes de hoy ya iba entre las vistas.
        Assert.Contains("https://ejemplo.com/ofertas/3101", Falso.Peticiones.Single().EntradaEstandar);
    }

    public enum InformeMalo { NoEsta, NoEsUtf8, Enorme, EnOtroArchivo }

    [Theory]
    [InlineData(InformeMalo.NoEsta)]
    [InlineData(InformeMalo.NoEsUtf8)]
    [InlineData(InformeMalo.Enorme)]
    [InlineData(InformeMalo.EnOtroArchivo)]
    public async Task Rastreo_SinInformeQueValga_QuedaEnErrorConElCosteReal(InformeMalo caso)
    {
        Programar();
        Falso.AntesDeResponder = (peticion, _) =>
        {
            var informe = Path.Combine(peticion.CarpetaTrabajo, "rastreos", ConstructorArgumentos.NombreInformeDe(peticion.Argumentos)!);
            switch (caso)
            {
                case InformeMalo.NoEsta:
                    File.Delete(informe);
                    break;
                case InformeMalo.NoEsUtf8:
                    File.WriteAllBytes(informe, [0x2D, 0x20, 0xFF, 0xFE, 0x41]);
                    break;
                case InformeMalo.Enorme:
                    File.WriteAllText(informe, "# Rastreo\n\n" + new string('a', 204_800));
                    break;
                case InformeMalo.EnOtroArchivo:
                    // Claude dice que lo ha dejado, pero con otro nombre: el que vale es el que le dio la app.
                    File.Move(informe, Path.Combine(peticion.CarpetaTrabajo, "rastreos", "rastreo_2026-11-17.md"));
                    break;
            }
            return Task.CompletedTask;
        };

        var error = await RastrearAsync("Error");

        // Con otro nombre, además, ha escrito lo que no le tocaba: eso es lo primero que se dice.
        EsError(error, caso == InformeMalo.EnOtroArchivo
            ? FotoCurriculum.Mensaje(["rastreos/rastreo_2026-11-17.md"])
            : "Claude ha terminado sin dejar el informe.");
        Assert.True(error.GetProperty("puedeReintentar").GetBoolean());
        Assert.Equal(JsonValueKind.Null, error.GetProperty("rastreoId").ValueKind);
        await NingunRastreoDeLaAppAsync();

        // Un «Buscar» después: el enorme se salta con su aviso, y nada de lo que entre queda pendiente con un enlace de fuera
        // de un informe de la app.
        var (escaneo, ofertas) = await BuscarAsync();
        if (caso == InformeMalo.Enorme)
            Assert.Contains($"No se ha leído «{InformeDeHoy}» porque ocupa más de 200 KB.", escaneo.Avisos);
        Assert.DoesNotContain(ofertas, o => o.Rastreo.Origen == OrigenRastreo.App && o.Oferta.Estado == EstadoOfertaRastreo.Pendiente);
        Assert.DoesNotContain(ofertas, o => o.Rastreo.RutaInforme == $"rastreos/{InformeDeHoy}");
    }

    /// <summary>
    /// M1 de la revisión del PR 4: con la salida no válida el informe ya está escrito. No se queda huérfano: se lee, queda
    /// de la app con su ejecución y todas sus ofertas apartadas con su motivo; un «Buscar» después no cambia nada.
    /// </summary>
    [Fact]
    public async Task Rastreo_ConUnaSalidaQueNoCumpleElEsquema_QuedaEnErrorYSuInformeConTodoApartado()
    {
        var salida = JsonNode.Parse(SalidaDeEjemplo().GetRawText())!;
        salida["ofertas"]![1]!["encaje"] = "medio";
        Programar(JsonSerializer.SerializeToElement(salida));
        Falso.AntesDeResponder = (peticion, _) =>
        {
            EscribirInforme(peticion, InformeRaro);
            return Task.CompletedTask;
        };

        var error = await RastrearAsync("Error");

        EsError(error, MensajesEjecucion.SalidaNoValida);
        var id = error.GetProperty("id").GetInt32();
        await using (var db = await BdAsync())
            Assert.Null((await db.EjecucionesAgente.SingleAsync(cancellationToken: TestContext.Current.CancellationToken)).ResultadoJson);
        (string, EstadoOfertaRastreo, string?)[] esperadas =
        [
            (Oferta1, EstadoOfertaRastreo.Ignorada, "El rastreo no terminó bien y nadie ha comprobado esta oferta."),
            (OfertaDeFuera, EstadoOfertaRastreo.Ignorada, "El enlace no es de un portal conocido: ábrelo con cuidado."),
            (OfertaSoloEnElInforme, EstadoOfertaRastreo.Ignorada, "El rastreo no terminó bien y nadie ha comprobado esta oferta.")
        ];
        var rastreo = (await _http.GetFromJsonAsync<RastreoDetalleDto>($"/api/rastreos/{error.GetProperty("rastreoId").GetInt32()}", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken))!;
        Assert.Equal(OrigenRastreo.App, rastreo.Origen);
        Assert.Equal(esperadas, rastreo.Ofertas.Select(o => (o.Enlace, o.Estado, o.MotivoApartada)).ToArray());

        var (escaneo, ofertas) = await BuscarAsync();

        Assert.Equal((0, 0, 0), (escaneo.RastreosNuevos, escaneo.RastreosActualizados, escaneo.OfertasNuevas));
        Assert.Equal(esperadas, ofertas.Where(o => o.Rastreo.Id == rastreo.Id).Select(o => (o.Oferta.Enlace, o.Oferta.Estado, o.Oferta.MotivoApartada)).ToArray());
        await using var bd = await BdAsync();
        Assert.Equal(id, (await bd.Rastreos.SingleAsync(r => r.Id == rastreo.Id, cancellationToken: TestContext.Current.CancellationToken)).EjecucionAgenteId);
    }

    /// <summary>
    /// M1: cancelada (o sin tiempo, o con un error de Claude) después de escribir, <c>AplicarAsync</c> ni se llama y el
    /// informe se queda en la carpeta. El siguiente «Buscar» lo reconoce como de la app y no deja ninguna oferta pendiente.
    /// </summary>
    [Fact]
    public async Task Rastreo_CanceladoConElInformeYaEscrito_ElSiguienteBuscarNoDejaNingunaOfertaPendiente()
    {
        Programar();
        var escrito = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Falso.AntesDeResponder = async (peticion, corte) =>
        {
            EscribirInforme(peticion, InformeRaro);
            escrito.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, corte);
        };

        var id = (await LeerAsync(await PostAsync(), HttpStatusCode.Accepted)).GetProperty("id").GetInt32();
        await escrito.Task.WaitAsync(Esperar.Tope, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, (await _http.PostAsync($"/api/agentes/ejecuciones/{id}/cancelar",
            new StringContent("{}", Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken)).StatusCode);
        var cancelada = await EsperarAsync(id, "Cancelada");
        Assert.Equal("Cancelada", cancelada.GetProperty("estado").GetString());
        Assert.Equal(JsonValueKind.Null, cancelada.GetProperty("rastreoId").ValueKind);
        Assert.True(File.Exists(Ruta("rastreos", InformeDeHoy)));

        var (_, ofertas) = await BuscarAsync();

        var suyas = ofertas.Where(o => o.Rastreo.RutaInforme == $"rastreos/{InformeDeHoy}").ToList();
        Assert.Equal(
        [
            (Oferta1, EstadoOfertaRastreo.Ignorada, ReglasInformeRastreo.MotivoRastreoSinTerminar),
            (OfertaDeFuera, EstadoOfertaRastreo.Ignorada, ReglasInformeRastreo.MotivoEnlaceDeFuera),
            (OfertaSoloEnElInforme, EstadoOfertaRastreo.Ignorada, ReglasInformeRastreo.MotivoRastreoSinTerminar)
        ], suyas.Select(o => (o.Oferta.Enlace, o.Oferta.Estado, o.Oferta.MotivoApartada)).ToArray());
        Assert.All(suyas, o => Assert.Equal(OrigenRastreo.App, o.Rastreo.Origen));
        // La ejecución cancelada ya enseña su rastreo.
        var despues = await _http.GetFromJsonAsync<JsonElement>($"/api/agentes/ejecuciones/{id}", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(suyas[0].Rastreo.Id, despues.GetProperty("rastreoId").GetInt32());
        // Los de los lunes siguen con sus pendientes de siempre: no se filtran.
        Assert.Contains(ofertas, o => o.Rastreo.Origen == OrigenRastreo.TareaLunes && o.Oferta.Estado == EstadoOfertaRastreo.Pendiente
            && o.Oferta.Enlace == "https://ejemplo.com/ofertas/3001");
    }

    /// <summary>
    /// M2 de la revisión del PR 4: un «Buscar» mientras Claude trabaja lee el informe a medias, y después el informe cambia.
    /// Al terminar se decide sobre las ofertas guardadas, no sobre el texto final: la que ya no está en el informe ni en la
    /// respuesta no se queda pendiente.
    /// </summary>
    [Fact]
    public async Task Rastreo_ConUnBuscarAMitadYElInformeCambiadoDespues_DecideSobreLasOfertasGuardadas()
    {
        Programar();
        Falso.AntesDeResponder = async (peticion, _) =>
        {
            EscribirInforme(peticion, InformeRaro);
            var (_, aMedias) = await BuscarAsync();
            // A mitad, la de fuera ya nace apartada; las otras dos, pendientes hasta que termine.
            Assert.Equal([EstadoOfertaRastreo.Pendiente, EstadoOfertaRastreo.Ignorada, EstadoOfertaRastreo.Pendiente],
                aMedias.Where(o => o.Rastreo.RutaInforme == $"rastreos/{InformeDeHoy}").Select(o => o.Oferta.Estado).ToArray());
            EscribirInforme(peticion, $"# Rastreo (inventado)\n\n- **Alto · Empresa Ejemplo Rastreo — Desarrollador/a .NET Junior** (remoto). {Oferta1}\n");
        };

        var ok = await RastrearAsync("Ok");

        Assert.Equal("Ok", ok.GetProperty("estado").GetString());
        Assert.Equal(
            "1 oferta nueva en el rastreo de hoy. 1 portal sin revisar. " +
            "1 oferta apartada porque su enlace no es de un portal conocido o lleva datos de más: mírala antes de descartarla. " +
            "1 oferta apartada que no estaba en la respuesta de Claude: mírala antes de descartarla.",
            ok.GetProperty("resumen").GetString());
        var rastreo = (await _http.GetFromJsonAsync<RastreoDetalleDto>($"/api/rastreos/{ok.GetProperty("rastreoId").GetInt32()}", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken))!;
        Assert.Equal(
        [
            (Oferta1, EstadoOfertaRastreo.Pendiente, null),
            (OfertaDeFuera, EstadoOfertaRastreo.Ignorada, ReglasInformeRastreo.MotivoEnlaceDeFuera),
            (OfertaSoloEnElInforme, EstadoOfertaRastreo.Ignorada, ReglasInformeRastreo.MotivoNoEstaEnLaRespuesta)
        ], rastreo.Ofertas.Select(o => (o.Enlace, o.Estado, o.MotivoApartada)).ToArray());
    }

    /// <summary>
    /// Lo que encontró el tester: un rastreo con la salida no válida deja sus ofertas apartadas; se reintenta, sale bien y
    /// trae las mismas. Tienen que contar como nuevas y verse, pendientes, en el rastreo que se abre.
    /// </summary>
    [Fact]
    public async Task Rastreo_ReintentadoTrasUnaSalidaNoValida_SusOfertasPasanAlRastreoNuevoComoPendientes()
    {
        var mala = JsonNode.Parse(SalidaDeEjemplo().GetRawText())!;
        mala["ofertas"]![1]!["encaje"] = "medio";
        Programar(JsonSerializer.SerializeToElement(mala));
        var fallida = await RastrearAsync("Error");
        EsError(fallida, MensajesEjecucion.SalidaNoValida);
        var rastreoFallido = fallida.GetProperty("rastreoId").GetInt32();
        var antes = (await _http.GetFromJsonAsync<RastreoDetalleDto>($"/api/rastreos/{rastreoFallido}", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken))!;
        Assert.Equal((3, 0), (antes.Total, antes.Pendientes));

        Programar();
        var respuesta = await _http.PostAsync($"/api/agentes/ejecuciones/{fallida.GetProperty("id").GetInt32()}/reintentar",
            new StringContent("{}", Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);
        var ok = await EsperarAsync((await LeerAsync(respuesta, HttpStatusCode.Accepted)).GetProperty("id").GetInt32(), "Ok");

        Assert.Equal("Ok", ok.GetProperty("estado").GetString());
        Assert.Equal("3 ofertas nuevas en el rastreo de hoy. 1 portal sin revisar.", ok.GetProperty("resumen").GetString());
        var nuevo = (await _http.GetFromJsonAsync<RastreoDetalleDto>($"/api/rastreos/{ok.GetProperty("rastreoId").GetInt32()}", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken))!;
        Assert.NotEqual(rastreoFallido, nuevo.Id);
        Assert.Equal("rastreos/rastreo_2026-11-16_2.md", nuevo.RutaInforme);
        Assert.Equal((3, 3), (nuevo.Total, nuevo.Pendientes));
        Assert.All(nuevo.Ofertas, o => Assert.Equal((EstadoOfertaRastreo.Pendiente, (string?)null), (o.Estado, o.MotivoApartada)));
        Assert.Equal(Oferta1, nuevo.Ofertas[0].Enlace);
        // En el fallido ya no queda ninguna: cada oferta está una sola vez.
        var despues = (await _http.GetFromJsonAsync<RastreoDetalleDto>($"/api/rastreos/{rastreoFallido}", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken))!;
        Assert.Equal(0, despues.Total);
        // Y al reintentar no fueron como «ya vistas»: si no, Claude no las habría vuelto a proponer.
        var prompts = Falso.Peticiones.Select(p => p.EntradaEstandar).ToList();
        Assert.Equal(2, prompts.Count);
        Assert.DoesNotContain(Oferta1, prompts[1]);
        Assert.Contains("https://ejemplo.com/ofertas/3001", prompts[1]);
    }

    [Fact]
    public async Task Rastreo_LasApartadasPorSuEnlaceOPorNoEstarEnLaRespuesta_SiguenYendoComoYaVistas()
    {
        Programar();
        Falso.AntesDeResponder = (peticion, _) =>
        {
            if (Falso.Peticiones.Count == 1) EscribirInforme(peticion, InformeRaro);
            return Task.CompletedTask;
        };
        Assert.Equal("Ok", (await RastrearAsync("Ok")).GetProperty("estado").GetString());

        Assert.Equal("Ok", (await RastrearAsync("Ok")).GetProperty("estado").GetString());

        var segundo = Falso.Peticiones.Last().EntradaEstandar;
        Assert.Contains(Oferta1, segundo);
        Assert.Contains(OfertaDeFuera, segundo);
        Assert.Contains(OfertaSoloEnElInforme, segundo);
    }

    [Fact]
    public async Task Rastreo_SiClaudeRespondeConUnError_QuedaEnErrorSinRastreo()
    {
        Programar(modo: ModoFalso.Error);

        var error = await RastrearAsync("Error");

        EsError(error, MensajesEjecucion.ErrorDeClaude);
        Assert.False(File.Exists(Ruta("rastreos", InformeDeHoy)));
        await NingunRastreoDeLaAppAsync();
    }

    /// <summary>
    /// Tocar el registro o el perfil ya no es solo un aviso: como cualquier otro archivo de Curriculum que no es su
    /// informe, deja el rastreo en Error, sin aplicar el informe. Los avisos rojos siguen saliendo.
    /// </summary>
    [Fact]
    public async Task Rastreo_SiTocaElRegistroOElPerfil_QuedaEnErrorSinAplicarElInformeYConElAvisoRojo()
    {
        Programar();
        Falso.AntesDeResponder = async (peticion, _) =>
        {
            await File.AppendAllTextAsync(Path.Combine(peticion.CarpetaTrabajo, RutasCurriculum.ArchivoRegistro), "\n## Rastreo 16/11\n- Una línea de más.\n");
            await File.AppendAllTextAsync(Path.Combine(peticion.CarpetaTrabajo, RutasCurriculum.ArchivoPerfil), "\nUna línea de más.\n");
        };

        var error = await RastrearAsync("Error");

        EsError(error, FotoCurriculum.Mensaje([RutasCurriculum.ArchivoRegistro, RutasCurriculum.ArchivoPerfil]));
        Assert.True(error.GetProperty("registroCambiado").GetBoolean());
        Assert.True(error.GetProperty("perfilCambiado").GetBoolean());
        Assert.Equal(JsonValueKind.Null, error.GetProperty("rastreoId").ValueKind);
        await NingunRastreoDeLaAppAsync();
    }

    /// <summary>
    /// Hallazgo de la auditoría de seguridad: con Write, Claude podría dejar o cambiar un CV o una carta en Candidaturas. Al
    /// terminar se vuelve a mirar toda la Curriculum: con un archivo de más, Error con su ruta relativa y el informe sin
    /// aplicar (ni rastreo de la app ni resultado), aunque la respuesta y el informe sean buenos.
    /// </summary>
    [Fact]
    public async Task Rastreo_SiEscribeUnArchivoDeMasEnCandidaturas_QuedaEnErrorConSuRutaYNoAplicaElInforme()
    {
        Programar();
        Falso.AntesDeResponder = async (peticion, _) =>
        {
            var carpeta = Directory.CreateDirectory(Path.Combine(peticion.CarpetaTrabajo, "Candidaturas", "Semana 16-11")).FullName;
            await File.WriteAllTextAsync(Path.Combine(carpeta, "CV_Inventado.docx"), "no es un CV");
        };

        var error = await RastrearAsync("Error");

        EsError(error, FotoCurriculum.Mensaje(["Candidaturas/Semana 16-11/CV_Inventado.docx"]));
        Assert.DoesNotContain(_fabrica.CarpetaCurriculum, error.GetProperty("error").GetString());
        Assert.False(error.GetProperty("registroCambiado").GetBoolean());
        Assert.False(error.GetProperty("perfilCambiado").GetBoolean());
        Assert.Equal(JsonValueKind.Null, error.GetProperty("rastreoId").ValueKind);
        await NingunRastreoDeLaAppAsync();
        await using var db = await BdAsync();
        Assert.Null((await db.EjecucionesAgente.SingleAsync(cancellationToken: TestContext.Current.CancellationToken)).ResultadoJson);
        // El informe se queda donde lo dejó (la app nunca borra nada en Curriculum); el siguiente «Buscar» lo aparta entero.
        Assert.True(File.Exists(Ruta("rastreos", InformeDeHoy)));
    }

    /// <summary>
    /// Lo que escribe la propia app mientras busca («Dar por lista», «Ya lo he corregido», el radar) no tumba el rastreo:
    /// se apunta con su hash en <see cref="EscriturasDeLaApp"/>. Con otro contenido en esa misma ruta, sí.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Rastreo_ConLoQueEscribeLaAppMientrasBusca_SoloSaleBienSiCasaElContenido(bool casa)
    {
        Programar();
        const string relativa = "Candidaturas/Semana 16-11/CV_Publicado.pdf";
        Falso.AntesDeResponder = async (peticion, _) =>
        {
            _fabrica.Services.GetRequiredService<EscriturasDeLaApp>().Apuntar(relativa, EscriturasDeLaApp.Hash("pdf de la app"u8));
            Directory.CreateDirectory(Path.Combine(peticion.CarpetaTrabajo, "Candidaturas", "Semana 16-11"));
            await File.WriteAllTextAsync(Path.Combine(peticion.CarpetaTrabajo, "Candidaturas", "Semana 16-11", "CV_Publicado.pdf"),
                casa ? "pdf de la app" : "pdf colado");
        };

        var ejecucion = await RastrearAsync(casa ? "Ok" : "Error");

        if (casa)
        {
            Assert.Equal("Ok", ejecucion.GetProperty("estado").GetString());
            Assert.NotEqual(JsonValueKind.Null, ejecucion.GetProperty("rastreoId").ValueKind);
        }
        else
        {
            EsError(ejecucion, FotoCurriculum.Mensaje([relativa]));
            await NingunRastreoDeLaAppAsync();
        }
    }

    /// <summary>Cancelada queda Cancelada aunque haya cambiado algo: la foto se mira después de la cancelación.</summary>
    [Fact]
    public async Task Rastreo_CanceladoConUnArchivoDeMas_QuedaCancelado()
    {
        Programar();
        var escrito = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Falso.AntesDeResponder = async (peticion, corte) =>
        {
            var carpeta = Directory.CreateDirectory(Path.Combine(peticion.CarpetaTrabajo, "Candidaturas")).FullName;
            await File.WriteAllTextAsync(Path.Combine(carpeta, "CV_Inventado.docx"), "no es un CV");
            escrito.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, corte);
        };

        var id = (await LeerAsync(await PostAsync(), HttpStatusCode.Accepted)).GetProperty("id").GetInt32();
        await escrito.Task.WaitAsync(Esperar.Tope, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, (await _http.PostAsync($"/api/agentes/ejecuciones/{id}/cancelar",
            new StringContent("{}", Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken)).StatusCode);
        var cancelada = await EsperarAsync(id, "Cancelada");

        Assert.Equal("Cancelada", cancelada.GetProperty("estado").GetString());
        Assert.NotEqual(FotoCurriculum.Mensaje(["Candidaturas/CV_Inventado.docx"]), cancelada.GetProperty("error").GetString());
    }

    /// <summary>
    /// Si al terminar no se puede volver a listar la Curriculum (aquí ha desaparecido), Error inesperado con el coste real,
    /// no con el presupuesto entero, y sin aplicar nada. Solo fuera de Windows: el bloqueo compartido está abierto dentro y
    /// Windows no deja borrar la carpeta.
    /// </summary>
    [FactFueraDeWindows("Windows no deja borrar la Curriculum con el bloqueo compartido abierto dentro")]
    public async Task Rastreo_SiAlTerminarNoSePuedeMirarLaCurriculum_QuedaEnErrorInesperadoConElCosteReal()
    {
        Programar();
        Falso.AntesDeResponder = (peticion, _) =>
        {
            Directory.Delete(peticion.CarpetaTrabajo, recursive: true);
            return Task.CompletedTask;
        };

        var error = await RastrearAsync("Error");

        EsError(error, MensajesEjecucion.Inesperado);
        Assert.Equal(JsonValueKind.Null, error.GetProperty("rastreoId").ValueKind);
        await NingunRastreoDeLaAppAsync();
    }

    /// <summary>
    /// M2 de la revisión del PR 3: un enlace de fuera de los portales es la vía para sacar datos al hacer clic. Esas ofertas,
    /// y las del informe que la respuesta no trae, quedan dejadas de lado, y el resumen cuenta los enlaces de fuera.
    /// </summary>
    [Fact]
    public async Task Rastreo_ConEnlacesDeFueraDeLosPortales_DejaDeLadoEsasOfertasYLoDiceEnElResumen()
    {
        const string buena = "https://jobs.lever.co/empresa-ficticia/9000";
        const string deFuera = "https://ejemplo.com/ofertas/9001?perfil=datos";
        const string soloEnElInforme = "https://www.infojobs.net/oferta-inventada/9002";
        var salida = JsonNode.Parse(SalidaDeEjemplo().GetRawText())!;
        salida["portalesSinRevisar"] = new JsonArray();
        salida["ofertas"] = new JsonArray(
            new JsonObject { ["empresa"] = "Empresa Buena", ["puesto"] = "Backend", ["enlace"] = buena, ["encaje"] = "Alto" },
            new JsonObject { ["empresa"] = "Empresa De Fuera", ["puesto"] = "Backend", ["enlace"] = deFuera, ["encaje"] = "Alto" },
            new JsonObject { ["empresa"] = "Empresa Solo En La Salida", ["puesto"] = "Backend", ["enlace"] = "https://fuera.example/9003", ["encaje"] = "Medio" });
        Programar(JsonSerializer.SerializeToElement(salida));
        Falso.AntesDeResponder = (peticion, _) =>
        {
            File.WriteAllText(Path.Combine(peticion.CarpetaTrabajo, "rastreos", ConstructorArgumentos.NombreInformeDe(peticion.Argumentos)!), $"""
                # Rastreo con enlaces raros (inventado)

                - **Alto · Empresa Buena — Backend** (remoto). {buena}
                - **Alto · Empresa De Fuera — Backend** (remoto). {deFuera}
                - **Medio · Empresa Solo En El Informe — Backend** (remoto). {soloEnElInforme}

                Más información en https://otro.example/pagina y en {buena}
                """);
            return Task.CompletedTask;
        };

        var ok = await RastrearAsync("Ok");

        Assert.Equal("Ok", ok.GetProperty("estado").GetString());
        // De fuera: la 9001 (en el informe y en la salida, una vez), la de «otro.example» y la 9003 de la salida.
        Assert.Equal(
            "1 oferta nueva en el rastreo de hoy. 3 enlaces de fuera de los portales: míralos con cuidado. " +
            "1 oferta apartada porque su enlace no es de un portal conocido o lleva datos de más: mírala antes de descartarla. " +
            "1 oferta apartada que no estaba en la respuesta de Claude: mírala antes de descartarla.",
            ok.GetProperty("resumen").GetString());
        var rastreo = (await _http.GetFromJsonAsync<RastreoDetalleDto>($"/api/rastreos/{ok.GetProperty("rastreoId").GetInt32()}", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken))!;
        Assert.Equal(
            [(buena, EstadoOfertaRastreo.Pendiente), (deFuera, EstadoOfertaRastreo.Ignorada), (soloEnElInforme, EstadoOfertaRastreo.Ignorada)],
            rastreo.Ofertas.Select(o => (o.Enlace, o.Estado)).ToArray());
        Assert.Equal((3, 1), (rastreo.Total, rastreo.Pendientes));
        // El motivo llega al front tal cual, en la oferta del rastreo.
        var json = await _http.GetFromJsonAsync<JsonElement>($"/api/rastreos/{rastreo.Id}", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal<IEnumerable<string?>>(
            [null, "El enlace no es de un portal conocido: ábrelo con cuidado.", "No estaba en la respuesta de Claude."],
            json.GetProperty("ofertas").EnumerateArray().Select(o => o.GetProperty("motivoApartada").GetString()).ToList());
        await using var db = await BdAsync();
        Assert.Empty(db.Candidaturas);
    }

    [Fact]
    public async Task Rastreo_RepetirMientrasSigueActivo_Da200ConLaMismaEjecucion()
    {
        Programar(modo: ModoFalso.NoResponde);

        var id = (await LeerAsync(await PostAsync(), HttpStatusCode.Accepted)).GetProperty("id").GetInt32();
        Assert.Equal(id, (await LeerAsync(await PostAsync(), HttpStatusCode.OK)).GetProperty("id").GetInt32());
        // Hasta que Claude (el falso, que no responde) está lanzado: «EnCurso» llega antes, al empezar a preparar la
        // petición, y cancelar entonces la deja Cancelada sin lanzarlo (eso lo prueba ProcesadorEjecucionesTests).
        await Esperar.HastaAsync(() => Falso.Peticiones.Count > 0, "No se ha lanzado Claude.");
        Assert.Equal("EnCurso", (await EsperarAsync(id, "EnCurso")).GetProperty("estado").GetString());
        var repetida = await PostAsync();
        Assert.Equal(id, (await LeerAsync(repetida, HttpStatusCode.OK)).GetProperty("id").GetInt32());
        Assert.Null(repetida.Headers.Location);

        Assert.Equal(HttpStatusCode.OK, (await _http.PostAsync($"/api/agentes/ejecuciones/{id}/cancelar",
            new StringContent("{}", Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken)).StatusCode);
        var cancelada = await EsperarAsync(id, "Cancelada");
        Assert.Equal("Cancelada", cancelada.GetProperty("estado").GetString());
        Assert.Single(Falso.Peticiones);
        Assert.Equal(1, Falso.Canceladas);
        await using var db = await BdAsync();
        Assert.Equal(1, await db.EjecucionesAgente.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.False(File.Exists(Ruta("rastreos", InformeDeHoy)));
    }

    [Fact]
    public async Task Rastreo_SinPerfilConElPerfilVacioConElTopeDelDiaOSinCarpeta_Da409YNoCreaNada()
    {
        async Task<string?> ConflictoAsync() =>
            (await LeerAsync(await PostAsync(), HttpStatusCode.Conflict)).GetProperty("detail").GetString();

        var copia = RutaPerfil + ".copia";
        File.Move(RutaPerfil, copia);
        Assert.Equal(RutasCurriculum.MensajeSinPerfil, await ConflictoAsync());

        // Vacío, o solo con espacios y caracteres que no se ven.
        File.WriteAllText(RutaPerfil, "");
        Assert.Equal(ManejadorRastreo.MensajePerfilVacio, await ConflictoAsync());
        File.WriteAllText(RutaPerfil, " \r\n\t​﻿\n");
        Assert.Equal("Tu perfil de búsqueda (perfil-busqueda.md) está vacío. Escribe qué buscas y vuelve a intentarlo.", await ConflictoAsync());
        File.Delete(RutaPerfil);
        File.Move(copia, RutaPerfil);

        // Con 12,01 gastados hoy de un tope de 15, los 3,00 del rastreo no caben.
        await using var db = await BdAsync();
        var tope = _fabrica.Services.GetRequiredService<OpcionesEjecutor>().TopeGastoDiarioUsd;
        var gastada = EjecucionAgente.Nueva(TareaAgente.AnalizarEncaje, "{}", 0.50m, 300, null, Ahora.AddHours(-1));
        gastada.Empezar(Ahora.AddHours(-1), null, null);
        gastada.Terminar(Ahora.AddHours(-1), tope - 3.00m + 0.01m, 3, null, "x", null, null, null);
        db.EjecucionesAgente.Add(gastada);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.Equal(MensajesEjecucion.TopeDiario, await ConflictoAsync());

        Directory.Delete(_fabrica.CarpetaCurriculum, recursive: true);
        Assert.Equal(RutasCurriculum.MensajeSinCarpeta, await ConflictoAsync());

        Assert.Equal(1, await db.EjecucionesAgente.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(Falso.Peticiones);
    }

    [Fact]
    public async Task Rastreo_SiElPerfilSeVaciaMientrasEsperaEnLaCola_QuedaEnErrorSinLanzarClaudeNiGastar()
    {
        Programar();
        // Se encola con el perfil bien y se vacía antes de que le toque: la cola lleva delante una que no responde.
        Falso.Programar(TareaAgente.ExtraerRegistro, new RespuestaFalsa(ModoFalso.NoResponde));
        var delante = (await LeerAsync(await _http.PostAsync("/api/agentes/extraer-registro", new StringContent("{}", Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken),
            HttpStatusCode.Accepted)).GetProperty("id").GetInt32();
        var id = (await LeerAsync(await PostAsync(), HttpStatusCode.Accepted)).GetProperty("id").GetInt32();
        await EsperarAsync(delante, "EnCurso");
        File.WriteAllText(RutaPerfil, "");
        await _http.PostAsync($"/api/agentes/ejecuciones/{delante}/cancelar", new StringContent("{}", Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);

        var error = await EsperarAsync(id, "Error");

        Assert.Equal("Error", error.GetProperty("estado").GetString());
        Assert.Equal(ManejadorRastreo.MensajePerfilVacio, error.GetProperty("error").GetString());
        Assert.Equal(0m, error.GetProperty("costeUsd").GetDecimal());
        Assert.DoesNotContain(Falso.Peticiones, p => p.Tarea == TareaAgente.Rastreo);
        Assert.False(File.Exists(Ruta("rastreos", InformeDeHoy)));
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("application/x-www-form-urlencoded")]
    public async Task Rastreo_SinJson_Da415YNoCreaNada(string tipo)
    {
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await PostAsync(tipo: tipo)).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await _http.PostAsync(Url, null, TestContext.Current.CancellationToken)).StatusCode);

        await using var db = await BdAsync();
        Assert.Empty(db.EjecucionesAgente);
    }
}
