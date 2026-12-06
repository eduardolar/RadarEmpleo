using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Api.Seguridad;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Movil;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// El token del móvil (F12) por la API: por el remoto (y el canal desconocido), cada <c>/api</c> y <c>/health</c> sin un
/// móvil vinculado da 401; por el Local no hace falta; el código del QR es de un solo uso y caduca; el token no se guarda
/// en claro ni sale en el log. El canal de cada petición lo dice la cabecera de prueba <see cref="CabeceraCanal"/> (sin ella,
/// Local), así el PC y el móvil hablan con la misma API y el mismo código pendiente.
/// </summary>
public sealed partial class TokenMovilApiTests
{
    private const string CabeceraCanal = "X-Prueba-Canal";
    private const string Direccion = "radar-pc.tail0000.ts.net";

    private static FabricaApi Fabrica(RelojFijo? reloj = null, ILoggerProvider? registro = null) => new(canal: null, movilVinculado: false,
        configuracion: new Dictionary<string, string?>
        {
            ["Movil:DireccionRemota"] = Direccion,
            ["Logging:LogLevel:Default"] = "Trace",
            ["Logging:LogLevel:Microsoft.AspNetCore"] = "Trace",
            ["Logging:LogLevel:Microsoft.EntityFrameworkCore.Database.Command"] = "Trace"
        },
        servicios: s =>
        {
            s.RemoveAll<IClasificadorCanal>();
            s.AddSingleton<IClasificadorCanal, ClasificadorPorCabecera>();
            if (reloj is not null)
            {
                s.RemoveAll<IClock>();
                s.AddSingleton<IClock>(reloj);
            }
            if (registro is not null) s.AddSingleton(registro);
        });

    private static Task<HttpResponseMessage> Enviar(HttpClient http, HttpMethod metodo, string url, CanalPeticion canal = CanalPeticion.Local,
        string? token = null, string? json = null, HttpContent? cuerpo = null, (string Nombre, string Valor)[]? cabeceras = null)
    {
        var peticion = new HttpRequestMessage(metodo, url);
        peticion.Headers.Add(CabeceraCanal, canal.ToString());
        if (token is not null) peticion.Headers.Add(TokenMovilMiddleware.Cabecera, token);
        foreach (var (nombre, valor) in cabeceras ?? []) peticion.Headers.Add(nombre, valor);
        if (json is not null) peticion.Content = new StringContent(json, Encoding.UTF8, "application/json");
        if (cuerpo is not null) peticion.Content = cuerpo;
        return http.SendAsync(peticion);
    }

    private static async Task<JsonElement> Leer(HttpResponseMessage respuesta, HttpStatusCode esperado)
    {
        Assert.Equal(esperado, respuesta.StatusCode);
        return await respuesta.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>El 401 entero: el mismo para cualquier ruta, sin token, con uno que no existe o con uno desvinculado.</summary>
    private static async Task Es401(HttpResponseMessage respuesta)
    {
        var cuerpo = await Leer(respuesta, HttpStatusCode.Unauthorized);
        Assert.Equal("application/problem+json", respuesta.Content.Headers.ContentType?.MediaType);
        Assert.Equal((TokenMovilMiddleware.Titulo, TokenMovilMiddleware.Mensaje, CodigosMovil.NoVinculado, 401),
            (cuerpo.GetProperty("title").GetString(), cuerpo.GetProperty("detail").GetString(),
                cuerpo.GetProperty("codigo").GetString(), cuerpo.GetProperty("status").GetInt32()));
    }

    /// <summary>Vincula un móvil como lo hace la app: el PC pide el código y el móvil lo canjea por el remoto.</summary>
    private static async Task<(string Codigo, MovilVinculadoDto Movil)> Vincular(HttpClient http, string nombre = "Móvil de Ana")
    {
        var vinculo = await Leer(await Enviar(http, HttpMethod.Post, "/api/movil/vinculos", json: $$"""{"nombre":"{{nombre}}"}"""), HttpStatusCode.OK);
        var url = vinculo.GetProperty("url").GetString()!;
        Assert.StartsWith($"https://{Direccion}/vincular#c=", url, StringComparison.Ordinal);
        var codigo = url[(url.IndexOf("#c=", StringComparison.Ordinal) + 3)..];
        var movil = await (await Enviar(http, HttpMethod.Post, "/api/movil/canjear", CanalPeticion.Remoto, json: $$"""{"codigo":"{{codigo}}"}"""))
            .Content.ReadFromJsonAsync<MovilVinculadoDto>(FabricaApi.Json);
        return (codigo, movil!);
    }

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex Parametro();

    /// <summary>Todas las rutas de <c>/api</c> y <c>/health</c> de la API, con sus métodos y los parámetros puestos a 1.</summary>
    private static List<(HttpMethod Metodo, string Url)> Rutas(FabricaApi fabrica) =>
        fabrica.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Select(e => (Patron: e.RoutePattern.RawText!.TrimStart('/'), Metodos: e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"]))
            .Where(e => e.Patron.StartsWith("api/", StringComparison.Ordinal) || e.Patron == "health")
            .SelectMany(e => e.Metodos.Select(m => (new HttpMethod(m), "/" + Parametro().Replace(e.Patron, "1"))))
            .Distinct().ToList();

    [Theory]
    [InlineData(CanalPeticion.Remoto)]
    [InlineData(CanalPeticion.Publico)]
    public async Task SinToken_TodasLasRutasDan401_MenosCanjear_YNoCambianNada(CanalPeticion canal)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var rutas = Rutas(fabrica);
        Assert.Contains((HttpMethod.Get, "/api/candidaturas"), rutas);
        Assert.Contains((HttpMethod.Get, "/health"), rutas);
        Assert.Contains((HttpMethod.Delete, "/api/movil/yo"), rutas);
        Assert.True(rutas.Count > 60, $"Solo {rutas.Count} rutas: ¿ha cambiado cómo se leen?");

        foreach (var (metodo, url) in rutas.Where(r => r.Url != TokenMovilMiddleware.RutaCanjear))
        {
            var respuesta = await Enviar(http, metodo, url, canal, json: metodo == HttpMethod.Get ? null : "{}");
            Assert.True(respuesta.StatusCode == HttpStatusCode.Unauthorized, $"{metodo} {url}: {respuesta.StatusCode}");
            await Es401(respuesta);
        }
        // Con otra forma de escribir la ruta, lo mismo.
        await Es401(await Enviar(http, HttpMethod.Get, "/API/Candidaturas/", canal));
        await Es401(await Enviar(http, HttpMethod.Get, "/api/movil/canjear/otra", canal));

        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken);
        Assert.Equal((0, 0, 0), (await db.Candidaturas.CountAsync(cancellationToken: TestContext.Current.CancellationToken), await db.Recordatorios.CountAsync(cancellationToken: TestContext.Current.CancellationToken), await db.DispositivosMovil.CountAsync(cancellationToken: TestContext.Current.CancellationToken)));
    }

    /// <summary>
    /// Por el canal desconocido (ni el PC ni el móvil: un proxy apuntado al puerto del PC, el remoto con otro <c>Host</c>…),
    /// 403 en todo, también en <c>canjear</c>, en la web y en la documentación, y aunque lleve el token de un móvil vinculado.
    /// </summary>
    [Fact]
    public async Task PorElCanalDesconocido_TodoDa403_AunqueLleveToken_YNoCambiaNada()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var (_, movil) = await Vincular(http);

        foreach (var (metodo, url) in Rutas(fabrica).Append((HttpMethod.Get, "/")).Append((HttpMethod.Get, "/openapi/v1.json")))
        foreach (var token in new[] { null, movil.Token })
        {
            var respuesta = await Enviar(http, metodo, url, CanalPeticion.Desconocido, token, json: metodo == HttpMethod.Get ? null : "{}");
            Assert.True(respuesta.StatusCode == HttpStatusCode.Forbidden, $"{metodo} {url}: {respuesta.StatusCode}");
            var cuerpo = await Leer(respuesta, HttpStatusCode.Forbidden);
            Assert.Equal((GuardiaCanalesMiddleware.TituloCanalNoPermitido, GuardiaCanalesMiddleware.MensajeCanalNoPermitido,
                    GuardiaCanalesMiddleware.CodigoCanalNoPermitido),
                (cuerpo.GetProperty("title").GetString(), cuerpo.GetProperty("detail").GetString(), cuerpo.GetProperty("codigo").GetString()));
        }

        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken);
        Assert.Equal((0, 0, 1), (await db.Candidaturas.CountAsync(TestContext.Current.CancellationToken),
            await db.Recordatorios.CountAsync(TestContext.Current.CancellationToken), await db.DispositivosMovil.CountAsync(TestContext.Current.CancellationToken)));
    }

    /// <summary>
    /// Los 401 del remoto salen en el log con el método, la ruta y la IP (la última de <c>X-Forwarded-For</c>, la que pone
    /// <c>tailscale serve</c>, si es una IP; si no, la de la conexión), como mucho uno por minuto y con cuántos se han
    /// callado. Nunca el texto de la cabecera tal cual ni el token.
    /// </summary>
    [Fact]
    public async Task Los401DelRemoto_SalenEnElLog_UnoPorMinuto_ConLaIpReenviada()
    {
        var registro = new CapturadorRegistro();
        var reloj = new RelojFijo(new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc));
        using var fabrica = Fabrica(reloj, registro);
        using var http = fabrica.CreateClient();
        const string tokenFalso = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJ0123-_6";

        await Es401(await Enviar(http, HttpMethod.Get, "/api/candidaturas", CanalPeticion.Remoto, tokenFalso,
            cabeceras: [("X-Forwarded-For", "203.0.113.9, 100.101.102.103")]));
        for (var i = 0; i < 50; i++) await Es401(await Enviar(http, HttpMethod.Get, "/health", CanalPeticion.Remoto));
        reloj.Avanzar(AvisosLimitados.Intervalo - TimeSpan.FromSeconds(1));
        await Es401(await Enviar(http, HttpMethod.Get, "/health", CanalPeticion.Remoto));
        reloj.Avanzar(TimeSpan.FromSeconds(1));
        await Es401(await Enviar(http, HttpMethod.Delete, "/api/movil/yo", CanalPeticion.Remoto,
            cabeceras: [("X-Forwarded-For", "no-es-una-ip INFO falso")]));
        reloj.Avanzar(AvisosLimitados.Intervalo);
        await Es401(await Enviar(http, HttpMethod.Get, "/health", CanalPeticion.Remoto));

        var avisos = registro.Mensajes().Where(m => m.StartsWith("Petición sin un móvil vinculado", StringComparison.Ordinal)).ToList();
        // En memoria no hay conexión: sin una IP reenviada que valga, «desconocida».
        Assert.Equal([
            "Petición sin un móvil vinculado por el canal remoto: GET /api/candidaturas desde 100.101.102.103.",
            "Petición sin un móvil vinculado por el canal remoto: DELETE /api/movil/yo desde desconocida. Y 51 más sin avisar desde el aviso anterior.",
            "Petición sin un móvil vinculado por el canal remoto: GET /health desde desconocida."
        ], avisos);
        Assert.DoesNotContain(registro.Mensajes(), m => m.Contains(tokenFalso, StringComparison.Ordinal) || m.Contains("INFO falso", StringComparison.Ordinal));
    }

    /// <summary>La ruta va al log sin caracteres de control: una ruta con «%0D%0A» no parte la línea ni finge otra.</summary>
    [Fact]
    public async Task LaRutaDelAviso_SaleSinCaracteresDeControl()
    {
        var registro = new CapturadorRegistro();
        using var fabrica = Fabrica(registro: registro);
        using var http = fabrica.CreateClient();

        await Es401(await Enviar(http, HttpMethod.Get, "/api/candidaturas%0D%0Awarn:%09falso", CanalPeticion.Remoto));
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Enviar(http, HttpMethod.Get, "/api/x%0Ainfo:%1Bfalso", CanalPeticion.Desconocido)).StatusCode);

        Assert.Equal([
            "Petición sin un móvil vinculado por el canal remoto: GET /api/candidaturaswarn:falso desde desconocida.",
            "Petición rechazada: no llega ni por el canal del PC ni por el del móvil. GET /api/xinfo:falso."
        ], registro.Mensajes().Where(m => m.StartsWith("Petición", StringComparison.Ordinal)).ToList());
    }

    [Theory]
    [InlineData("/api/candidaturas", "/api/candidaturas")]
    [InlineData("/api/ca\r\nndidaturas", "/api/candidaturas")]
    [InlineData("\u0000\u001b[31m/api\u007f\u0085", "[31m/api")]
    [InlineData("/api/ñandú ✓", "/api/ñandú ✓")]
    [InlineData("/a\u2028b\u2029c\u202Ed", "/abcd")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void ParaLog_QuitaLosCaracteresDeControl(string? texto, string esperado) =>
        Assert.Equal(esperado, AvisosLimitados.ParaLog(texto));

    /// <summary>
    /// Los 403 de Funnel y del canal desconocido también avisan como mucho una vez por minuto cada uno, con cuántos se han
    /// callado: cualquier web abierta en el PC podría provocarlos en bucle.
    /// </summary>
    [Fact]
    public async Task Los403DeLosCanales_SalenEnElLog_UnoPorMinutoCadaUno()
    {
        var registro = new CapturadorRegistro();
        var reloj = new RelojFijo(new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc));
        using var fabrica = Fabrica(reloj, registro);
        using var http = fabrica.CreateClient();

        for (var i = 0; i < 30; i++)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(http, HttpMethod.Get, "/api/candidaturas", CanalPeticion.Remoto,
                cabeceras: [(GuardiaCanalesMiddleware.CabeceraFunnel, "?1")])).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(http, HttpMethod.Get, "/health", CanalPeticion.Desconocido)).StatusCode);
        }
        reloj.Avanzar(AvisosLimitados.Intervalo);
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(http, HttpMethod.Get, "/", CanalPeticion.Local,
            cabeceras: [(GuardiaCanalesMiddleware.CabeceraFunnel, "?1")])).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(http, HttpMethod.Post, "/api/movil/canjear", CanalPeticion.Desconocido, json: "{}")).StatusCode);

        Assert.Equal([
            "Petición rechazada: ha llegado por Tailscale Funnel. GET /api/candidaturas.",
            "Petición rechazada: no llega ni por el canal del PC ni por el del móvil. GET /health.",
            "Petición rechazada: ha llegado por Tailscale Funnel. GET /. Y 29 más sin avisar desde el aviso anterior.",
            "Petición rechazada: no llega ni por el canal del PC ni por el del móvil. POST /api/movil/canjear. Y 29 más sin avisar desde el aviso anterior."
        ], registro.Mensajes().Where(m => m.StartsWith("Petición rechazada", StringComparison.Ordinal)).ToList());
    }

    /// <summary>
    /// Fuerza bruta del código: 5 códigos bien formados que no valen por minuto entre todos (por el remoto y por el Local, que
    /// detrás de <c>tailscale serve</c> no se distinguen por IP); el 6.º da 429 con lo que falta de la ventana en
    /// <c>Retry-After</c>. Con el límite agotado, el código bueno vincula igual (unos códigos falsos no impiden vincular) y,
    /// ya usado, vuelve a dar 429. El resto de rutas sigue igual.
    /// </summary>
    [Fact]
    public async Task Canjear_CincoCodigosQueNoValen_ElSextoDa429_PeroElBuenoVincula_YLoDemasSigue()
    {
        var reloj = new RelojFijo(new DateTime(2026, 10, 27, 10, 0, 0, DateTimeKind.Utc));
        using var fabrica = Fabrica(reloj);
        using var http = fabrica.CreateClient();
        var codigo = await NuevoCodigo(http);

        for (var i = 0; i < LimiteCanjear.PorMinuto; i++)
        {
            var fallido = await Leer(await Enviar(http, HttpMethod.Post, TokenMovilMiddleware.RutaCanjear,
                i % 2 == 0 ? CanalPeticion.Remoto : CanalPeticion.Local, json: $$"""{"codigo":"{{OtroCodigo(i)}}"}"""), HttpStatusCode.Conflict);
            Assert.Equal(CodigosMovil.CodigoNoValido, fallido.GetProperty("codigo").GetString());
            if (i == 0) reloj.Avanzar(TimeSpan.FromSeconds(15));
        }
        var rechazada = await Enviar(http, HttpMethod.Post, TokenMovilMiddleware.RutaCanjear, CanalPeticion.Remoto,
            json: $$"""{"codigo":"{{OtroCodigo(LimiteCanjear.PorMinuto)}}"}""");

        var problema = await Leer(rechazada, HttpStatusCode.TooManyRequests);
        Assert.Equal("application/problem+json", rechazada.Content.Headers.ContentType?.MediaType);
        Assert.Equal("45", rechazada.Headers.RetryAfter?.ToString());
        Assert.Equal(("Demasiados intentos seguidos.", DispositivosMovilMensajes.DemasiadosIntentos, 429),
            (problema.GetProperty("title").GetString(), problema.GetProperty("detail").GetString(), problema.GetProperty("status").GetInt32()));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Enviar(http, HttpMethod.Post, TokenMovilMiddleware.RutaCanjear,
            json: $$"""{"codigo":"{{OtroCodigo(LimiteCanjear.PorMinuto + 1)}}"}""")).StatusCode);

        // Límite agotado + código bueno: 200 con el token, que ya vale por el remoto.
        var vinculado = await Leer(await Enviar(http, HttpMethod.Post, TokenMovilMiddleware.RutaCanjear, CanalPeticion.Remoto,
            json: $$"""{"codigo":"{{codigo}}"}"""), HttpStatusCode.OK);
        Assert.Equal("Móvil de Ana", vinculado.GetProperty("nombre").GetString());
        Assert.Equal(HttpStatusCode.OK, (await Enviar(http, HttpMethod.Get, "/api/candidaturas", CanalPeticion.Remoto,
            vinculado.GetProperty("token").GetString())).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await Enviar(http, HttpMethod.Post, TokenMovilMiddleware.RutaCanjear, json: $$"""{"codigo":"{{codigo}}"}""")).StatusCode);

        // Las demás rutas no cuentan ni se ven afectadas, tampoco las escrituras ni las del mismo controlador.
        Assert.Equal(HttpStatusCode.OK, (await Enviar(http, HttpMethod.Get, "/api/candidaturas")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Enviar(http, HttpMethod.Get, "/health")).StatusCode);
        for (var i = 0; i <= LimiteCanjear.PorMinuto; i++)
            Assert.Equal(HttpStatusCode.OK, (await Enviar(http, HttpMethod.Post, "/api/movil/vinculos", json: """{"nombre":"Otro"}""")).StatusCode);
        Assert.Equal(["Móvil de Ana"], (await Leer(await Enviar(http, HttpMethod.Get, "/api/movil/dispositivos"), HttpStatusCode.OK))
            .EnumerateArray().Select(d => d.GetProperty("nombre").GetString()));
        await Es401(await Enviar(http, HttpMethod.Get, "/api/candidaturas", CanalPeticion.Remoto));

        // Pasado el minuto desde el primer fallo, otro código bueno vale (el de antes ya está usado).
        reloj.Avanzar(TimeSpan.FromSeconds(45));
        Assert.Equal(HttpStatusCode.OK, (await Enviar(http, HttpMethod.Post, TokenMovilMiddleware.RutaCanjear, CanalPeticion.Remoto,
            json: $$"""{"codigo":"{{await NuevoCodigo(http)}}"}""")).StatusCode);
    }

    /// <summary>
    /// Lo que no es un intento de verdad no gasta intentos: otra web abierta en el navegador del PC o del móvil (un POST
    /// «simple» con <c>text/plain</c> o <c>no-cors</c>, o con un <c>Origin</c> ajeno) da 403 sin leer el cuerpo; otro tipo de
    /// contenido, 415; un código con otra forma, 409. Después, el canje de verdad funciona.
    /// </summary>
    [Fact]
    public async Task Canjear_LasPeticionesMalFormadasOAjenas_NoGastanIntentos()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var codigo = await NuevoCodigo(http);

        for (var i = 0; i <= LimiteCanjear.PorMinuto; i++)
        {
            // La reproducción de la auditoría: text/plain y cross-site, sin preflight.
            var ajena = await Enviar(http, HttpMethod.Post, TokenMovilMiddleware.RutaCanjear, CanalPeticion.Remoto,
                cuerpo: new StringContent("x", Encoding.UTF8, "text/plain"), cabeceras: [("Sec-Fetch-Site", "cross-site")]);
            Assert.Equal(DisponibilidadAgentes.MensajeOtroSitio, (await Leer(ajena, HttpStatusCode.Forbidden)).GetProperty("detail").GetString());
            // Con JSON y un código bien formado, pero desde otra web (también de otro puerto de la misma máquina).
            foreach (var cabeceras in new[]
                     {
                         new[] { ("Sec-Fetch-Site", "cross-site"), ("Origin", "https://otra-web.example") },
                         [("Sec-Fetch-Site", "same-site"), ("Origin", "http://localhost:8099")],
                         [("Origin", "https://otra-web.example")],
                         [("Origin", "null")]
                     })
            {
                Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(http, HttpMethod.Post, TokenMovilMiddleware.RutaCanjear, CanalPeticion.Remoto,
                    json: $$"""{"codigo":"{{OtroCodigo(i)}}"}""", cabeceras: cabeceras)).StatusCode);
            }
            // Sin cabeceras de navegador (curl o un proceso de la máquina), pero sin JSON: 415.
            var texto = await Enviar(http, HttpMethod.Post, TokenMovilMiddleware.RutaCanjear, CanalPeticion.Remoto,
                cuerpo: new StringContent("x", Encoding.UTF8, "text/plain"));
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, texto.StatusCode);
            var formulario = await Enviar(http, HttpMethod.Post, TokenMovilMiddleware.RutaCanjear, CanalPeticion.Remoto,
                cuerpo: new FormUrlEncodedContent([new("codigo", OtroCodigo(i))]));
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, formulario.StatusCode);
            // Con JSON, pero sin la forma de un código.
            var malFormado = await Leer(await Enviar(http, HttpMethod.Post, TokenMovilMiddleware.RutaCanjear, CanalPeticion.Remoto,
                json: """{"codigo":"no-es-el-codigo"}"""), HttpStatusCode.Conflict);
            Assert.Equal(CodigosMovil.CodigoNoValido, malFormado.GetProperty("codigo").GetString());
        }

        // Desde la propia app (same-origin), el canje de verdad.
        var bien = await Enviar(http, HttpMethod.Post, TokenMovilMiddleware.RutaCanjear, CanalPeticion.Remoto,
            json: $$"""{"codigo":"{{codigo}}"}""", cabeceras: [("Sec-Fetch-Site", "same-origin"), ("Origin", "http://localhost")]);
        Assert.Equal("Móvil de Ana", (await Leer(bien, HttpStatusCode.OK)).GetProperty("nombre").GetString());
        // Lleva el token: ninguna caché lo puede guardar.
        Assert.Equal("no-store", bien.Headers.CacheControl?.ToString());
        Assert.False(bien.Headers.Contains("Pragma"));
        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken);
        Assert.Equal(["Móvil de Ana"], await db.DispositivosMovil.Select(d => d.Nombre).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Un navegador sin <c>Sec-Fetch-Site</c> (Safari anterior a 16.4) detrás de <c>tailscale serve</c>: manda
    /// <c>Origin: https://{Movil:DireccionRemota}</c> y la API lo ve por http. Por el remoto es la propia app; por el PC, o con
    /// otro esquema o puerto, no.
    /// </summary>
    [Fact]
    public async Task Canjear_SinSecFetchSite_ConElOrigenDeTailscale_PorElRemotoVale()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var codigo = await NuevoCodigo(http);

        foreach (var (origen, canal) in new[]
                 {
                     ($"https://{Direccion}", CanalPeticion.Local),
                     ($"http://{Direccion}", CanalPeticion.Remoto),
                     ($"https://{Direccion}:8443", CanalPeticion.Remoto),
                     ($"https://otro-{Direccion}", CanalPeticion.Remoto)
                 })
        {
            var ajena = await Enviar(http, HttpMethod.Post, TokenMovilMiddleware.RutaCanjear, canal,
                json: $$"""{"codigo":"{{codigo}}"}""", cabeceras: [("Origin", origen)]);
            Assert.True(ajena.StatusCode == HttpStatusCode.Forbidden, $"{origen} por {canal}: {ajena.StatusCode}");
        }

        var bien = await Enviar(http, HttpMethod.Post, TokenMovilMiddleware.RutaCanjear, CanalPeticion.Remoto,
            json: $$"""{"codigo":"{{codigo}}"}""", cabeceras: [("Origin", $"https://{Direccion.ToUpperInvariant()}")]);
        Assert.Equal("Móvil de Ana", (await Leer(bien, HttpStatusCode.OK)).GetProperty("nombre").GetString());
    }

    /// <summary>Un código nuevo para «Móvil de Ana», sacado de la dirección del QR.</summary>
    private static async Task<string> NuevoCodigo(HttpClient http)
    {
        var url = (await Leer(await Enviar(http, HttpMethod.Post, "/api/movil/vinculos", json: """{"nombre":"Móvil de Ana"}"""), HttpStatusCode.OK))
            .GetProperty("url").GetString()!;
        return url[(url.IndexOf("#c=", StringComparison.Ordinal) + 3)..];
    }

    /// <summary>Un código bien formado (43 caracteres de base64url) que no es el del QR.</summary>
    private static string OtroCodigo(int i) => $"{i:D2}".PadRight(ReglasMovil.LargoSecreto, 'x');

    [Theory]
    [InlineData("")]
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJ0123-_6")]
    [InlineData("no es un token")]
    public async Task ConUnTokenQueNoEsDeNingunMovil_Da401(string token)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        await Vincular(http);

        await Es401(await Enviar(http, HttpMethod.Get, "/api/candidaturas", CanalPeticion.Remoto, token));
    }

    [Fact]
    public async Task PorElLocal_NoHaceFaltaToken()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await Enviar(http, HttpMethod.Get, "/api/candidaturas")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Enviar(http, HttpMethod.Get, "/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Enviar(http, HttpMethod.Get, "/api/movil/dispositivos")).StatusCode);
        var configuracion = await Leer(await Enviar(http, HttpMethod.Get, "/api/movil/configuracion"), HttpStatusCode.OK);
        Assert.Equal(Direccion, configuracion.GetProperty("direccionRemota").GetString());
    }

    [Fact]
    public async Task VincularUsarYDesvincular_DesdeElPc()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var (_, movil) = await Vincular(http);
        Assert.Equal("Móvil de Ana", movil.Nombre);

        // Con su token, el móvil usa la API; lo que es solo del PC sigue en 403.
        var alta = await Enviar(http, HttpMethod.Post, "/api/candidaturas", CanalPeticion.Remoto, movil.Token, """{"empresa":"Acme","puesto":"Programador"}""");
        Assert.Equal("Movil", (await Leer(alta, HttpStatusCode.Created)).GetProperty("origen").GetString());
        Assert.Equal(HttpStatusCode.OK, (await Enviar(http, HttpMethod.Get, "/health", CanalPeticion.Remoto, movil.Token)).StatusCode);
        foreach (var (metodo, url, json) in new[]
                 {
                     (HttpMethod.Get, "/api/movil/dispositivos", (string?)null),
                     (HttpMethod.Get, "/api/movil/configuracion", null),
                     (HttpMethod.Post, "/api/movil/vinculos", """{"nombre":"Otro"}"""),
                     (HttpMethod.Delete, $"/api/movil/dispositivos/{movil.Id}", null)
                 })
        {
            var prohibido = await Leer(await Enviar(http, metodo, url, CanalPeticion.Remoto, movil.Token, json), HttpStatusCode.Forbidden);
            Assert.Equal(DisponibilidadAgentes.MensajeSoloElPc, prohibido.GetProperty("detail").GetString());
        }

        var lista = await Leer(await Enviar(http, HttpMethod.Get, "/api/movil/dispositivos"), HttpStatusCode.OK);
        var fila = Assert.Single(lista.EnumerateArray());
        Assert.Equal((movil.Id, "Móvil de Ana"), (fila.GetProperty("id").GetInt32(), fila.GetProperty("nombre").GetString()));
        Assert.Equal(JsonValueKind.String, fila.GetProperty("ultimoUso").ValueKind);
        Assert.False(fila.TryGetProperty("token", out _) || fila.TryGetProperty("hashToken", out _));

        Assert.Equal(HttpStatusCode.NoContent, (await Enviar(http, HttpMethod.Delete, $"/api/movil/dispositivos/{movil.Id}")).StatusCode);

        await Es401(await Enviar(http, HttpMethod.Get, "/api/candidaturas", CanalPeticion.Remoto, movil.Token));
        Assert.Equal(HttpStatusCode.NotFound, (await Enviar(http, HttpMethod.Delete, $"/api/movil/dispositivos/{movil.Id}")).StatusCode);
        Assert.Empty((await Leer(await Enviar(http, HttpMethod.Get, "/api/movil/dispositivos"), HttpStatusCode.OK)).EnumerateArray());
    }

    [Fact]
    public async Task DesvincularEsteMovil_DesdeElPropioMovil()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var (_, ana) = await Vincular(http);
        var (_, luis) = await Vincular(http, "Móvil de Luis");

        Assert.Equal(HttpStatusCode.NoContent, (await Enviar(http, HttpMethod.Delete, "/api/movil/yo", CanalPeticion.Remoto, ana.Token)).StatusCode);

        await Es401(await Enviar(http, HttpMethod.Get, "/api/candidaturas", CanalPeticion.Remoto, ana.Token));
        Assert.Equal(HttpStatusCode.OK, (await Enviar(http, HttpMethod.Get, "/api/candidaturas", CanalPeticion.Remoto, luis.Token)).StatusCode);
        // Desde el PC no hay «este móvil».
        Assert.Equal(HttpStatusCode.NotFound, (await Enviar(http, HttpMethod.Delete, "/api/movil/yo")).StatusCode);
    }

    /// <summary>
    /// El móvil ya vinculado escanea un QR nuevo: el canje lleva su token de antes (como lo pone el interceptor del front) y
    /// el PC lo da de baja en el mismo canje; en la lista solo queda el nuevo.
    /// </summary>
    [Fact]
    public async Task VolverAVincularElMismoMovil_ElTokenAnteriorDejaDeValer()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var (_, antes) = await Vincular(http);

        var canje = await Enviar(http, HttpMethod.Post, TokenMovilMiddleware.RutaCanjear, CanalPeticion.Remoto, antes.Token,
            $$"""{"codigo":"{{await NuevoCodigo(http)}}"}""");
        var nuevo = (await canje.Content.ReadFromJsonAsync<MovilVinculadoDto>(FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken))!;

        Assert.Equal(HttpStatusCode.OK, canje.StatusCode);
        await Es401(await Enviar(http, HttpMethod.Get, "/api/candidaturas", CanalPeticion.Remoto, antes.Token));
        Assert.Equal(HttpStatusCode.OK, (await Enviar(http, HttpMethod.Get, "/api/candidaturas", CanalPeticion.Remoto, nuevo.Token)).StatusCode);
        var lista = await Leer(await Enviar(http, HttpMethod.Get, "/api/movil/dispositivos"), HttpStatusCode.OK);
        Assert.Equal([nuevo.Id], lista.EnumerateArray().Select(d => d.GetProperty("id").GetInt32()));
    }

    [Fact]
    public async Task ElCodigoDelQr_EsDeUnSoloUso_YCaducaALos10Minutos()
    {
        var reloj = new RelojFijo(new DateTime(2026, 10, 27, 10, 0, 0, DateTimeKind.Utc));
        using var fabrica = Fabrica(reloj);
        using var http = fabrica.CreateClient();

        var (codigo, _) = await Vincular(http);
        var otraVez = await Leer(await Enviar(http, HttpMethod.Post, "/api/movil/canjear", CanalPeticion.Remoto, json: $$"""{"codigo":"{{codigo}}"}"""),
            HttpStatusCode.Conflict);
        Assert.Equal((DispositivosMovilMensajes.CodigoUsado, CodigosMovil.CodigoUsado),
            (otraVez.GetProperty("detail").GetString(), otraVez.GetProperty("codigo").GetString()));

        var vinculo = await Leer(await Enviar(http, HttpMethod.Post, "/api/movil/vinculos", json: """{"nombre":"Otro"}"""), HttpStatusCode.OK);
        Assert.Equal(reloj.AhoraUtc.AddMinutes(10), vinculo.GetProperty("caduca").GetDateTime());
        var url = vinculo.GetProperty("url").GetString()!;
        reloj.Avanzar(TimeSpan.FromMinutes(10));
        var caducado = await Leer(await Enviar(http, HttpMethod.Post, "/api/movil/canjear", CanalPeticion.Remoto,
            json: $$"""{"codigo":"{{url[(url.IndexOf("#c=", StringComparison.Ordinal) + 3)..]}}"}"""), HttpStatusCode.Conflict);
        Assert.Equal((DispositivosMovilMensajes.CodigoCaducado, CodigosMovil.CodigoCaducado),
            (caducado.GetProperty("detail").GetString(), caducado.GetProperty("codigo").GetString()));

        await using var db = await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync(TestContext.Current.CancellationToken);
        Assert.Equal(["Móvil de Ana"], await db.DispositivosMovil.Select(d => d.Nombre).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("{}", "nombre", "Ponle un nombre al móvil.")]
    [InlineData("""{"nombre":"   "}""", "nombre", "Ponle un nombre al móvil.")]
    public async Task Vincular_SinNombre_Da400ConElCampo(string json, string campo, string mensaje)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();

        var error = await Leer(await Enviar(http, HttpMethod.Post, "/api/movil/vinculos", json: json), HttpStatusCode.BadRequest);

        Assert.Equal([mensaje], error.GetProperty("errors").GetProperty(campo).EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task SinDireccionRemota_LaConfiguracionVieneVacia_YVincularDa409ConCodigo()
    {
        using var fabrica = new FabricaApi();
        using var http = fabrica.CreateClient();

        var configuracion = await http.GetFromJsonAsync<JsonElement>("/api/movil/configuracion", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(JsonValueKind.Null, configuracion.GetProperty("direccionRemota").ValueKind);
        var error = await Leer(await http.PostAsJsonAsync("/api/movil/vinculos", new { nombre = "Móvil" }, cancellationToken: TestContext.Current.CancellationToken), HttpStatusCode.Conflict);

        Assert.Equal((DispositivosMovilMensajes.SinDireccion, CodigosMovil.SinDireccion),
            (error.GetProperty("detail").GetString(), error.GetProperty("codigo").GetString()));
    }

    [Fact]
    public async Task EnLaDemo_NadaDelMovil_YLeerSigueSinToken()
    {
        using var fabrica = new FabricaApi("Demo", canal: CanalPeticion.Publico);
        using var http = fabrica.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/candidaturas", TestContext.Current.CancellationToken)).StatusCode);
        var canjear = await Leer(await http.PostAsJsonAsync("/api/movil/canjear", new { codigo = "x" }, cancellationToken: TestContext.Current.CancellationToken), HttpStatusCode.Forbidden);
        Assert.Equal(DisponibilidadAgentes.MensajeDemo, canjear.GetProperty("detail").GetString());
        var configuracion = await Leer(await http.GetAsync("/api/movil/configuracion", TestContext.Current.CancellationToken), HttpStatusCode.Forbidden);
        Assert.Equal(DisponibilidadAgentes.MensajeDemo, configuracion.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task NiElTokenNiElCodigo_SalenEnElLogNiSeGuardanEnClaro()
    {
        var registro = new CapturadorRegistro();
        using var fabrica = Fabrica(registro: registro);
        using var http = fabrica.CreateClient();
        var (codigo, movil) = await Vincular(http);
        // El intento fallido deja un aviso en el log, sin el código.
        Assert.Equal(HttpStatusCode.Conflict,
            (await Enviar(http, HttpMethod.Post, "/api/movil/canjear", CanalPeticion.Remoto, json: $$"""{"codigo":"{{codigo}}"}""")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Enviar(http, HttpMethod.Get, "/api/candidaturas", CanalPeticion.Remoto, movil.Token)).StatusCode);
        await Es401(await Enviar(http, HttpMethod.Get, "/api/candidaturas", CanalPeticion.Remoto, movil.Token[..^1] + (movil.Token[^1] == 'A' ? "B" : "A")));
        Assert.Equal(HttpStatusCode.NoContent, (await Enviar(http, HttpMethod.Delete, $"/api/movil/dispositivos/{movil.Id}")).StatusCode);
        await Es401(await Enviar(http, HttpMethod.Get, "/api/candidaturas", CanalPeticion.Remoto, movil.Token));

        var mensajes = registro.Mensajes();
        Assert.Contains("Petición sin un móvil vinculado por el canal remoto: GET /api/candidaturas desde desconocida.", mensajes);
        Assert.Contains("Intento fallido de vincular un móvil: CodigoUsado.", mensajes);
        // Lo ha registrado todo (también el SQL de EF y los argumentos de las acciones), pero sin el token ni el código.
        Assert.Contains(mensajes, m => m.Contains("DispositivosMovil", StringComparison.Ordinal));
        Assert.Contains(mensajes, m => m.Contains("CanjearCodigoMovilRequest { Codigo = *** }", StringComparison.Ordinal));
        Assert.DoesNotContain(mensajes, m => m.Contains(movil.Token, StringComparison.Ordinal) || m.Contains(codigo, StringComparison.Ordinal)
            || m.Contains(movil.Token[..^1], StringComparison.Ordinal));

        SqliteConnection.ClearAllPools();
        foreach (var archivo in new[] { fabrica.RutaBaseDatos, fabrica.RutaBaseDatos + "-wal" }.Where(File.Exists))
        {
            await using var lectura = new FileStream(archivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var memoria = new MemoryStream();
            await lectura.CopyToAsync(memoria, TestContext.Current.CancellationToken);
            var bytes = memoria.ToArray();
            Assert.Equal(-1, bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(movil.Token)));
            Assert.Equal(-1, bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(codigo)));
        }
    }

    /// <summary>El canal sale de <see cref="CabeceraCanal"/>; sin ella, Local.</summary>
    private sealed class ClasificadorPorCabecera : IClasificadorCanal
    {
        public CanalPeticion Canal(HttpContext http) =>
            Enum.TryParse<CanalPeticion>(http.Request.Headers[CabeceraCanal].ToString(), out var canal) ? canal : CanalPeticion.Local;
    }

    /// <summary>Guarda todos los mensajes del log, de cualquier nivel y categoría, con su excepción.</summary>
    private sealed class CapturadorRegistro : ILoggerProvider
    {
        private readonly List<string> _mensajes = [];

        public List<string> Mensajes()
        {
            lock (_mensajes) return [.. _mensajes];
        }

        public ILogger CreateLogger(string categoria) => new Registro(this);

        public void Dispose() { }

        private sealed class Registro(CapturadorRegistro capturador) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (capturador._mensajes) capturador._mensajes.Add(exception is null ? formatter(state, exception) : $"{formatter(state, exception)} {exception}");
            }
        }
    }
}
