using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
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
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Correo;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// <c>/api/candidaturas/{id}/envios</c> y <c>/api/envios</c> (F9) con una BD y una Curriculum temporales, un reloj fijo y el
/// Microsoft y el Graph falsos de <see cref="FabricaApi"/>: ningún test sale a la red ni manda un correo de verdad.
/// </summary>
public sealed class EnviosApiTests
{
    /// <summary>Miércoles 02/12/2026, 11:00 en Madrid.</summary>
    private static readonly DateTime Ahora = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);

    private const string Semana = "Semana 2026-11-30 (30 nov - 6 dic)";
    private const string Cuenta = "persona.ejemplo@outlook.example";
    private const string NombreCv = "CV_Persona_Ejemplo_NET_Acme.pdf";
    private const string NombreCarta = "Carta_Presentacion_Persona_Ejemplo_Acme.pdf";

    /// <summary>Las propiedades de <c>Envio</c> en <c>web/src/app/envios/interfaces/envio.interface.ts</c> (D3).</summary>
    private static readonly string[] CamposEnvio =
    [
        "id", "candidaturaId", "preparacionId", "canal", "modo", "estado", "para", "asunto", "cuerpo", "adjuntos",
        "adjuntosDisponibles", "hashResumen", "avisos", "error", "cuentaRemitente", "fechaAlta", "fechaEstado", "confirmadoEn",
        "fechaEnvio", "textoConfirmacion", "puedeEditar", "puedeConfirmar", "puedeCancelar", "puedeMarcarEnviada",
        "puedeDecirQueLaEnviaste"
    ];

    private static readonly string[] CamposAdjunto = ["documentoId", "nombre", "bytes", "tipo"];

    private sealed record Preparada(int CandidaturaId, int PreparacionId, int CvId, int CartaId);

    private static FabricaApi Fabrica(CanalPeticion canal = CanalPeticion.Local, string modo = "Local",
        IReadOnlyDictionary<string, string?>? configuracion = null, bool agentes = false) =>
        new(modo: modo, canal: canal, agentes: agentes, configuracion: configuracion, servicios: s =>
        {
            s.RemoveAll<IClock>();
            s.AddSingleton<IClock>(new RelojFijo(Ahora));
        });

    private static async Task<AppDbContext> BdAsync(FabricaApi fabrica) =>
        await fabrica.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();

    private static byte[] Pdf(string texto) => Encoding.ASCII.GetBytes($"%PDF-1.7\n{texto}\n%%EOF");

    private static string RutaEnDisco(FabricaApi fabrica, string nombre) =>
        Path.Combine(fabrica.CarpetaCurriculum, "Candidaturas", Semana, nombre);

    /// <summary>Conecta la cuenta del Microsoft falso (<see cref="Cuenta"/>) y espera a que quede conectada.</summary>
    private static async Task ConectarAsync(FabricaApi fabrica)
    {
        var conexion = fabrica.Services.GetRequiredService<IConexionCorreo>();
        await conexion.EmpezarAsync(CancellationToken.None);
        await Esperar.HastaAsync(() => conexion.Estado().Estado == EstadoConexionCorreo.Conectado, "El correo no ha llegado a conectarse.");
    }

    /// <summary>
    /// Una candidatura de Acme Software (Preparada si <paramref name="preparada"/>) con, si <paramref name="lista"/>, su
    /// preparación Lista (con el informe del revisor <paramref name="informe"/>) y el CV y la carta en PDF en la carpeta de
    /// la semana, vinculados con su hash.
    /// </summary>
    private static async Task<Preparada> PreparadaAsync(FabricaApi fabrica, bool preparada = true, bool lista = true,
        string? informe = null)
    {
        await using var db = await BdAsync(fabrica);
        var candidatura = Candidatura.Nueva(new Empresa { Nombre = "Acme Software", NombreNormalizado = "acme software" }, "Backend .NET",
            Ahora.AddDays(-3), Origen.Manual);
        if (preparada) candidatura.CambiarEstado(EstadoCandidatura.Preparada, Ahora.AddDays(-1), Origen.Agente);
        db.Candidaturas.Add(candidatura);
        await db.SaveChangesAsync();
        if (!lista) return new Preparada(candidatura.Id, 0, 0, 0);

        var preparacion = Preparacion.Nueva(candidatura.Id, "CV_Persona.docx", "NET", true, Semana, Ahora.AddDays(-1));
        preparacion.EmpezarRedaccion(Ahora.AddDays(-1));
        preparacion.PasarARevision(Ahora.AddDays(-1), null, null, null);
        preparacion.Aprobar(Ahora.AddDays(-1), informe);
        db.Preparaciones.Add(preparacion);
        await db.SaveChangesAsync();

        Documento Vincular(TipoDocumento tipo, string nombre, byte[] contenido)
        {
            var ruta = RutaEnDisco(fabrica, nombre);
            Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
            File.WriteAllBytes(ruta, contenido);
            var documento = candidatura.VincularDocumento(tipo, nombre, $"Candidaturas/{Semana}/{nombre}", OrigenDocumento.Preparacion,
                Ahora.AddDays(-1), Convert.ToHexStringLower(SHA256.HashData(contenido)));
            documento.PreparacionId = preparacion.Id;
            return documento;
        }
        var cv = Vincular(TipoDocumento.CV, NombreCv, Pdf("cv"));
        var carta = Vincular(TipoDocumento.Carta, NombreCarta, Pdf("carta"));
        await db.SaveChangesAsync();
        return new Preparada(candidatura.Id, preparacion.Id, cv.Id, carta.Id);
    }

    /// <summary>El borrador de <paramref name="p"/> creado con el servicio (vale para cualquier canal de la fábrica).</summary>
    private static async Task<EnvioDto> BorradorAsync(FabricaApi fabrica, Preparada p)
    {
        using var scope = fabrica.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<EnviosService>().CrearAsync(p.CandidaturaId, new CrearEnvioRequest(CanalEnvio.Correo)))!;
    }

    /// <summary>Conectado, con la candidatura preparada y el borrador ya dirigido a la propia cuenta (listo para enviar).</summary>
    private static async Task<(Preparada P, JsonElement Borrador)> ListoAsync(FabricaApi fabrica, HttpClient http)
    {
        await ConectarAsync(fabrica);
        var p = await PreparadaAsync(fabrica);
        var creado = await Leer(await Post(http, $"/api/candidaturas/{p.CandidaturaId}/envios", new { canal = "Correo" }));
        using var editado = await Put(http, creado, para: Cuenta);
        Assert.Equal(HttpStatusCode.OK, editado.StatusCode);
        return (p, await Leer(editado));
    }

    private static Task<HttpResponseMessage> Post(HttpClient http, string url, object? cuerpo = null) =>
        http.PostAsync(url, JsonContent.Create(cuerpo ?? new { }));

    private static Task<HttpResponseMessage> Put(HttpClient http, JsonElement envio, string? para = null, string? asunto = null,
        int[]? adjuntosIds = null, string? hash = null) =>
        http.PutAsJsonAsync($"/api/envios/{Id(envio)}/correo", new
        {
            para = para ?? envio.GetProperty("para").GetString(),
            asunto = asunto ?? envio.GetProperty("asunto").GetString(),
            cuerpo = envio.GetProperty("cuerpo").GetString(),
            adjuntosIds = adjuntosIds ?? envio.GetProperty("adjuntos").EnumerateArray().Select(a => a.GetProperty("documentoId").GetInt32()).ToArray(),
            hashResumen = hash ?? Hash(envio)
        });

    private static Task<HttpResponseMessage> Confirmar(HttpClient http, JsonElement envio, string? hash = null) =>
        Post(http, $"/api/envios/{Id(envio)}/confirmar", new { hashResumen = hash ?? Hash(envio) });

    private static int Id(JsonElement envio) => envio.GetProperty("id").GetInt32();
    private static string Hash(JsonElement envio) => envio.GetProperty("hashResumen").GetString()!;
    private static string? Estado(JsonElement envio) => envio.GetProperty("estado").GetString();

    private static async Task<JsonElement> Leer(HttpResponseMessage respuesta) => await respuesta.Content.ReadFromJsonAsync<JsonElement>();

    private static (bool, bool, bool, bool) Puede(JsonElement envio) =>
        (envio.GetProperty("puedeEditar").GetBoolean(), envio.GetProperty("puedeConfirmar").GetBoolean(),
            envio.GetProperty("puedeCancelar").GetBoolean(), envio.GetProperty("puedeMarcarEnviada").GetBoolean());

    /// <summary>Un 409 con su <c>codigo</c> y su <c>detail</c> exactos.</summary>
    private static async Task<JsonElement> Es409(HttpResponseMessage respuesta, string codigo, string mensaje)
    {
        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
        Assert.Equal("application/problem+json", respuesta.Content.Headers.ContentType?.MediaType);
        var problema = await Leer(respuesta);
        Assert.Equal((codigo, mensaje), (problema.GetProperty("codigo").GetString(), problema.GetProperty("detail").GetString()));
        return problema;
    }

    /// <summary>Un 400 con el error en <paramref name="campo"/> y su mensaje exactos.</summary>
    private static async Task Es400(HttpResponseMessage respuesta, string campo, string mensaje)
    {
        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        var errores = (await Leer(respuesta)).GetProperty("errors");
        Assert.Equal([campo], errores.EnumerateObject().Select(e => e.Name));
        Assert.Equal([mensaje], errores.GetProperty(campo).EnumerateArray().Select(m => m.GetString()));
    }

    private static async Task<List<Envio>> EnviosAsync(FabricaApi fabrica)
    {
        await using var db = await BdAsync(fabrica);
        return await db.Envios.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
    }

    private static async Task<Candidatura> CandidaturaAsync(FabricaApi fabrica, int id)
    {
        await using var db = await BdAsync(fabrica);
        return await db.Candidaturas.AsNoTracking().Include(c => c.Notas).Include(c => c.Recordatorios).SingleAsync(c => c.Id == id);
    }

    /// <summary>Lleva el envío a SinConfirmar como un «no se sabe» de Outlook.</summary>
    private static async Task<JsonElement> SinConfirmarAsync(FabricaApi fabrica, HttpClient http, JsonElement listo)
    {
        fabrica.EnviadorCorreo.Resultado = ResultadoEnvioCorreo.Desconocido("Outlook no ha contestado a tiempo.");
        var sinConfirmar = await Leer(await Confirmar(http, listo));
        Assert.Equal("SinConfirmar", Estado(sinConfirmar));
        fabrica.EnviadorCorreo.Resultado = ResultadoEnvioCorreo.Aceptado(202);
        return sinConfirmar;
    }

    // ---------------------------------------------------------------- crear

    [Fact]
    public async Task Crear_201ConElBorradorSuLocationYElContratoDelFront()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        await ConectarAsync(fabrica);
        var p = await PreparadaAsync(fabrica);

        using var respuesta = await Post(http, $"/api/candidaturas/{p.CandidaturaId}/envios", new { canal = "Correo" });

        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        var envio = await Leer(respuesta);
        Assert.Equal($"/api/envios/{Id(envio)}", respuesta.Headers.Location?.AbsolutePath);
        Assert.Equal(CamposEnvio.Order(), envio.EnumerateObject().Select(c => c.Name).Order());
        Assert.Equal(("EsperaTuOk", "Correo", "Manual", p.PreparacionId, "", Cuenta),
            (Estado(envio), envio.GetProperty("canal").GetString(), envio.GetProperty("modo").GetString(),
                envio.GetProperty("preparacionId").GetInt32(), envio.GetProperty("para").GetString(), envio.GetProperty("cuentaRemitente").GetString()));
        var adjuntos = envio.GetProperty("adjuntos").EnumerateArray().ToList();
        Assert.All(adjuntos, a => Assert.Equal(CamposAdjunto.Order(), a.EnumerateObject().Select(c => c.Name).Order()));
        Assert.Equal([(p.CvId, NombreCv, (long)Pdf("cv").Length, "Cv"), (p.CartaId, NombreCarta, (long)Pdf("carta").Length, "Carta")],
            adjuntos.Select(a => (a.GetProperty("documentoId").GetInt32(), a.GetProperty("nombre").GetString(), a.GetProperty("bytes").GetInt64(),
                a.GetProperty("tipo").GetString())));
        Assert.Equal(envio.GetProperty("adjuntos").GetRawText(), envio.GetProperty("adjuntosDisponibles").GetRawText());
        Assert.Equal([EnviosService.AvisoSoloACuentaConectada], envio.GetProperty("avisos").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal((true, true, true, false), Puede(envio));
        Assert.Equal("2026-12-02T10:00:00Z", envio.GetProperty("fechaAlta").GetString());
        Assert.Equal(Id(envio), Assert.Single(await EnviosAsync(fabrica)).Id);
    }

    [Fact]
    public async Task Crear_ConUnoQueYaOcupa_409EnvioActivoConSuIdSinCrearOtro()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var p = await PreparadaAsync(fabrica);
        var primero = await BorradorAsync(fabrica, p);

        using var respuesta = await Post(http, $"/api/candidaturas/{p.CandidaturaId}/envios", new { canal = "Correo" });

        var problema = await Es409(respuesta, CodigosEnvio.Activo, ReglasEnvio.MensajeActivo);
        Assert.Equal(primero.Id, problema.GetProperty("envioActivoId").GetInt32());
        Assert.Equal([primero.Id], (await EnviosAsync(fabrica)).Select(e => e.Id));
    }

    public enum CasoCrear
    {
        NoPreparada,
        YaEnviada,
        SinPreparacionLista,
        PreparacionActiva,
        SinAdjuntos,
        AdjuntoCambiado,
        DemasiadoGrandes
    }

    [Theory]
    [InlineData(CasoCrear.NoPreparada, CodigosEnvio.CandidaturaNoPreparada, ReglasEnvio.MensajeNoPreparada)]
    [InlineData(CasoCrear.YaEnviada, CodigosEnvio.YaEnviada, ReglasEnvio.MensajeYaEnviada)]
    [InlineData(CasoCrear.SinPreparacionLista, CodigosEnvio.SinPreparacionLista, ReglasEnvio.MensajeSinPreparacionLista)]
    [InlineData(CasoCrear.PreparacionActiva, CodigosEnvio.PreparacionActiva, ReglasEnvio.MensajePreparacionActiva)]
    [InlineData(CasoCrear.SinAdjuntos, CodigosEnvio.SinAdjuntos,
        "No se ha podido leer «" + NombreCv + "»: puede que esté abierto en otro programa o que se haya movido o borrado. " +
        "Ciérralo o déjalo en su sitio y vuelve a intentarlo.")]
    [InlineData(CasoCrear.AdjuntoCambiado, CodigosEnvio.AdjuntoCambiado,
        "«" + NombreCv + "» ha cambiado desde que se revisó: no se envía un PDF distinto del revisado. Vuelve a dejarlo como " +
        "estaba o prepara la candidatura otra vez.")]
    [InlineData(CasoCrear.DemasiadoGrandes, CodigosEnvio.AdjuntosDemasiadoGrandes, "«" + NombreCv + "» ocupa 0 MB y el máximo son 0 MB.")]
    public async Task Crear_LoQueNoDeja_409ConSuCodigoSinCrearNada(CasoCrear caso, string codigo, string mensaje)
    {
        using var fabrica = Fabrica(configuracion: caso == CasoCrear.DemasiadoGrandes
            ? new Dictionary<string, string?> { ["Correo:MaximoAdjuntosBytes"] = "10" }
            : null);
        using var http = fabrica.CreateClient();
        var p = await PreparadaAsync(fabrica, preparada: caso != CasoCrear.NoPreparada, lista: caso != CasoCrear.SinPreparacionLista);
        int? activa = null;
        await using (var db = await BdAsync(fabrica))
        {
            switch (caso)
            {
                case CasoCrear.YaEnviada:
                    (await db.Candidaturas.SingleAsync(c => c.Id == p.CandidaturaId, cancellationToken: TestContext.Current.CancellationToken))
                        .CambiarEstado(EstadoCandidatura.Enviada, Ahora.AddHours(-1), Origen.Manual);
                    break;
                case CasoCrear.PreparacionActiva:
                    var otra = Preparacion.Nueva(p.CandidaturaId, "CV_Persona.docx", "NET", true, Semana, Ahora.AddHours(-1));
                    db.Preparaciones.Add(otra);
                    await db.SaveChangesAsync(TestContext.Current.CancellationToken);
                    activa = otra.Id;
                    break;
                case CasoCrear.SinAdjuntos:
                    File.Delete(RutaEnDisco(fabrica, NombreCv));
                    break;
                case CasoCrear.AdjuntoCambiado:
                    File.WriteAllBytes(RutaEnDisco(fabrica, NombreCv), Pdf("retocado en Word"));
                    break;
            }
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        using var respuesta = await Post(http, $"/api/candidaturas/{p.CandidaturaId}/envios", new { canal = "Correo" });

        var problema = await Es409(respuesta, codigo, mensaje);
        if (activa is { } id) Assert.Equal(id, problema.GetProperty("preparacionActivaId").GetInt32());
        Assert.Empty(await EnviosAsync(fabrica));
    }

    [Fact]
    public async Task Crear_PorOtroCanalOSinCanalOConUnoQueNoExiste_400SinCrearNada()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var p = await PreparadaAsync(fabrica);
        var url = $"/api/candidaturas/{p.CandidaturaId}/envios";

        // Sin enlace ni canal previsto, LinkedIn no se ofrece.
        await Es400(await Post(http, url, new { canal = "LinkedIn" }), EnviosService.CampoCanal, EnviosService.MensajeCanalNoPermitido);
        await Es400(await Post(http, url, new { }), "canal", "Falta el canal del envío.");
        await Es400(await Post(http, url, new { canal = "Fax" }), "canal", "El valor de «canal» no es válido.");
        Assert.Empty(await EnviosAsync(fabrica));
    }

    [Fact]
    public async Task Crear_DeUnaCandidaturaQueNoExiste_404()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();

        using var respuesta = await Post(http, "/api/candidaturas/999/envios", new { canal = "Correo" });

        Assert.Equal(HttpStatusCode.NotFound, respuesta.StatusCode);
        Assert.Equal(EnviosController.MensajeCandidaturaNoEncontrada, (await Leer(respuesta)).GetProperty("detail").GetString());
    }

    // ---------------------------------------------------------------- ver

    [Fact]
    public async Task ObtenerYListar_DesdeElPc_ConSusAcciones_Y404SiNoExiste()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var p = await PreparadaAsync(fabrica);
        var borrador = await BorradorAsync(fabrica, p);

        var uno = await http.GetFromJsonAsync<JsonElement>($"/api/envios/{borrador.Id}", cancellationToken: TestContext.Current.CancellationToken);
        var lista = await http.GetFromJsonAsync<JsonElement>($"/api/candidaturas/{p.CandidaturaId}/envios", cancellationToken: TestContext.Current.CancellationToken);
        using var noExiste = await http.GetAsync("/api/envios/999", TestContext.Current.CancellationToken);
        using var sinCandidatura = await http.GetAsync("/api/candidaturas/999/envios", TestContext.Current.CancellationToken);

        Assert.Equal((borrador.Id, borrador.HashResumen, (true, true, true, false)), (Id(uno), Hash(uno), Puede(uno)));
        Assert.Equal(uno.GetRawText(), Assert.Single(lista.EnumerateArray()).GetRawText());
        Assert.Equal(HttpStatusCode.NotFound, noExiste.StatusCode);
        Assert.Equal(EnviosController.MensajeNoEncontrado, (await Leer(noExiste)).GetProperty("detail").GetString());
        Assert.Equal(HttpStatusCode.NotFound, sinCandidatura.StatusCode);
        Assert.Equal(EnviosController.MensajeCandidaturaNoEncontrada, (await Leer(sinCandidatura)).GetProperty("detail").GetString());
    }

    /// <summary>
    /// Sin acciones desde el móvil, otra web o la demo; y desde el móvil en modo Local, además sin el texto del correo (suele
    /// llevar la carta): de los adjuntos, solo el nombre (D7 de la F12).
    /// </summary>
    [Theory]
    [InlineData(CanalPeticion.Remoto, "Local", null, false)]
    [InlineData(CanalPeticion.Local, "Local", "cross-site", true)]
    [InlineData(CanalPeticion.Publico, "Demo", null, true)]
    public async Task ObtenerYListar_DesdeElMovilUOtraWeb_SeVenSinAcciones(CanalPeticion canal, string modo, string? sitio, bool conCuerpo)
    {
        using var fabrica = Fabrica(canal, modo);
        using var http = fabrica.CreateClient();
        if (sitio is not null) http.DefaultRequestHeaders.Add("Sec-Fetch-Site", sitio);
        var p = await PreparadaAsync(fabrica);
        var borrador = await BorradorAsync(fabrica, p);

        var uno = await http.GetFromJsonAsync<JsonElement>($"/api/envios/{borrador.Id}", cancellationToken: TestContext.Current.CancellationToken);
        var lista = await http.GetFromJsonAsync<JsonElement>($"/api/candidaturas/{p.CandidaturaId}/envios", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(("EsperaTuOk", borrador.HashResumen, (false, false, false, false)), (Estado(uno), Hash(uno), Puede(uno)));
        Assert.NotEmpty(borrador.Cuerpo!);
        Assert.Equal(conCuerpo ? borrador.Cuerpo : null, uno.GetProperty("cuerpo").GetString());
        Assert.Equal([NombreCv, NombreCarta], uno.GetProperty("adjuntos").EnumerateArray().Select(a => a.GetProperty("nombre").GetString()));
        Assert.Equal(uno.GetRawText(), Assert.Single(lista.EnumerateArray()).GetRawText());
    }

    public static TheoryData<CanalPeticion, string, bool, bool> QuienVeElAvisoAMano => new()
    {
        { CanalPeticion.Local, "Local", true, true },
        { CanalPeticion.Local, "Local", false, false },
        { CanalPeticion.Remoto, "Local", true, false },
        { CanalPeticion.Publico, "Demo", false, false }
    };

    [Theory]
    [MemberData(nameof(QuienVeElAvisoAMano))]
    public async Task Obtener_ConAlgoQueRevisarAMano_SoloNombraYaLoHeCorregidoDesdeElPcConLosAgentes(CanalPeticion canal, string modo,
        bool agentes, bool conBoton)
    {
        using var fabrica = Fabrica(canal, modo, agentes: agentes);
        using var http = fabrica.CreateClient();
        var informe = new InformePreparacion([], [])
        {
            RevisarAMano = [new AvisoAMano(TipoDocumento.CV, "contacto", "Revisa el teléfono.")]
        }.Serializar();
        var p = await PreparadaAsync(fabrica, informe: informe);
        var borrador = await BorradorAsync(fabrica, p);

        var uno = await http.GetFromJsonAsync<JsonElement>($"/api/envios/{borrador.Id}", cancellationToken: TestContext.Current.CancellationToken);
        var lista = await http.GetFromJsonAsync<JsonElement>($"/api/candidaturas/{p.CandidaturaId}/envios", cancellationToken: TestContext.Current.CancellationToken);

        var esperado = "El revisor ha visto esto en partes que la app no cambia: en el CV, revisa el teléfono. Cierra esta ventana, " +
            (conBoton
                ? "corrígelo en el Word, guárdalo y pulsa «Ya lo he corregido» en la ficha."
                : "corrígelo en el Word, guárdalo y envíalo por tu cuenta, o pulsa «Ya lo he corregido» en la ficha desde el PC " +
                  "con los agentes encendidos.");
        Assert.Equal([EnviosService.AvisoSoloACuentaConectada, esperado], uno.GetProperty("avisos").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal(uno.GetRawText(), Assert.Single(lista.EnumerateArray()).GetRawText());
    }

    // ---------------------------------------------------------------- editar

    [Fact]
    public async Task Editar_GuardaElCorreoSinLaCartaYDaOtroResumen_YVolverAPonerla()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        await ConectarAsync(fabrica);
        var p = await PreparadaAsync(fabrica);
        var borrador = await Leer(await Post(http, $"/api/candidaturas/{p.CandidaturaId}/envios", new { canal = "Correo" }));

        using var respuesta = await Put(http, borrador, para: " Persona.Ejemplo@Outlook.example ", asunto: "Candidatura Backend", adjuntosIds: [p.CvId]);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var editado = await Leer(respuesta);
        Assert.Equal((Cuenta, "Candidatura Backend"), (editado.GetProperty("para").GetString(), editado.GetProperty("asunto").GetString()));
        Assert.Equal([p.CvId], editado.GetProperty("adjuntos").EnumerateArray().Select(a => a.GetProperty("documentoId").GetInt32()));
        Assert.Equal([p.CvId, p.CartaId], editado.GetProperty("adjuntosDisponibles").EnumerateArray().Select(a => a.GetProperty("documentoId").GetInt32()));
        Assert.NotEqual(Hash(borrador), Hash(editado));
        Assert.Equal(Hash(editado), Assert.Single(await EnviosAsync(fabrica)).HashResumen);

        using var conCarta = await Put(http, editado, adjuntosIds: [p.CvId, p.CartaId]);
        Assert.Equal(2, (await Leer(conCarta)).GetProperty("adjuntos").GetArrayLength());
    }

    public static TheoryData<string?, string?, string?, int[]?, string, string> CamposQueNoValen() => new()
    {
        { "uno@acme.example, otro@acme.example", null, null, null, ValidacionCorreo.CampoPara, ValidacionCorreo.MensajeDestinoNoValido },
        { null, "", null, null, ValidacionCorreo.CampoAsunto, ValidacionCorreo.MensajeSinAsunto },
        { null, "Hola\r\nBcc: otro@acme.example", null, null, ValidacionCorreo.CampoAsunto, ValidacionCorreo.MensajeAsuntoNoValido },
        { null, null, "", null, ValidacionCorreo.CampoCuerpo, ValidacionCorreo.MensajeSinCuerpo },
        { null, null, null, [], LectorAdjuntos.CampoAdjuntos, LectorAdjuntos.MensajeSinCv },
        { null, null, null, [12345], LectorAdjuntos.CampoAdjuntos, LectorAdjuntos.MensajeAdjuntosNoValidos }
    };

    [Theory]
    [MemberData(nameof(CamposQueNoValen))]
    public async Task Editar_UnCampoQueNoVale_400EnEseCampoSinGuardarNada(string? para, string? asunto, string? cuerpo, int[]? adjuntos,
        string campo, string mensaje)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var p = await PreparadaAsync(fabrica);
        var borrador = await BorradorAsync(fabrica, p);

        using var respuesta = await http.PutAsJsonAsync($"/api/envios/{borrador.Id}/correo", new
        {
            para = para ?? borrador.Para,
            asunto = asunto ?? borrador.Asunto,
            cuerpo = cuerpo ?? borrador.Cuerpo,
            adjuntosIds = adjuntos ?? [p.CvId, p.CartaId],
            hashResumen = borrador.HashResumen
        }, cancellationToken: TestContext.Current.CancellationToken);

        await Es400(respuesta, campo, mensaje);
        Assert.Equal(borrador.HashResumen, Assert.Single(await EnviosAsync(fabrica)).HashResumen);
    }

    [Fact]
    public async Task Editar_SinAdjuntosNiResumen_400EnCadaCampo()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var p = await PreparadaAsync(fabrica);
        var borrador = await BorradorAsync(fabrica, p);

        using var respuesta = await http.PutAsJsonAsync($"/api/envios/{borrador.Id}/correo", new { para = "", asunto = "A", cuerpo = "B" }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        var errores = (await Leer(respuesta)).GetProperty("errors");
        Assert.Equal(["Faltan los adjuntos."], errores.GetProperty("adjuntosIds").EnumerateArray().Select(m => m.GetString()));
        Assert.Equal(["Falta el resumen del correo que estabas viendo."], errores.GetProperty("hashResumen").EnumerateArray().Select(m => m.GetString()));
    }

    [Fact]
    public async Task Editar_ConUnResumenViejo_409ResumenCambiado_YYaDescartado409NoEditable_Y404SiNoExiste()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var p = await PreparadaAsync(fabrica);
        var borrador = await Leer(await http.GetAsync($"/api/envios/{(await BorradorAsync(fabrica, p)).Id}", TestContext.Current.CancellationToken));
        var editado = await Leer(await Put(http, borrador, asunto: "Otro asunto"));

        await Es409(await Put(http, borrador, asunto: "Desde otra pestaña"), CodigosEnvio.ResumenCambiado, EnviosService.MensajeResumenCambiado);
        Assert.Equal("Otro asunto", Assert.Single(await EnviosAsync(fabrica)).Asunto);

        (await Post(http, $"/api/envios/{Id(editado)}/cancelar")).Dispose();
        await Es409(await Put(http, editado, asunto: "Tarde"), CodigosEnvio.NoEditable, Envio.MensajeNoEditable);
        Assert.Equal((EstadoEnvio.Cancelada, "Otro asunto"), Assert.Single(await EnviosAsync(fabrica)) is var e ? (e.Estado, e.Asunto) : default);

        using var noExiste = await http.PutAsJsonAsync("/api/envios/999/correo",
            new { para = "", asunto = "A", cuerpo = "B", adjuntosIds = new[] { 1 }, hashResumen = "x" }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, noExiste.StatusCode);
        Assert.Equal(EnviosController.MensajeNoEncontrado, (await Leer(noExiste)).GetProperty("detail").GetString());
    }

    // ---------------------------------------------------------------- confirmar

    [Fact]
    public async Task Confirmar_Aceptado_EnviadaConLaCandidaturaElSeguimientoYLaNota_YRepetirloNoMandaOtro()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var (p, listo) = await ListoAsync(fabrica, http);

        using var respuesta = await Confirmar(http, listo);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var enviado = await Leer(respuesta);
        Assert.Equal(("Enviada", "2026-12-02T10:00:00Z", (false, false, false, false)),
            (Estado(enviado), enviado.GetProperty("fechaEnvio").GetString(), Puede(enviado)));
        var mensaje = Assert.Single(fabrica.EnviadorCorreo.Mensajes);
        Assert.Equal((Id(listo), Cuenta), (mensaje.EnvioId, mensaje.Para));
        Assert.Equal([NombreCv, NombreCarta], mensaje.Adjuntos.Select(a => a.Nombre));
        Assert.Equal([IdentidadCorreoFalsa.TokenFijo], fabrica.EnviadorCorreo.Tokens);
        var candidatura = await CandidaturaAsync(fabrica, p.CandidaturaId);
        Assert.Equal(EstadoCandidatura.Enviada, candidatura.Estado);
        var seguimiento = Assert.Single(candidatura.Recordatorios);
        Assert.Equal((TipoRecordatorio.Seguimiento, new DateTime(2026, 12, 9, 8, 0, 0, DateTimeKind.Utc)), (seguimiento.Tipo, seguimiento.FechaHora));
        Assert.StartsWith("Correo enviado desde RadarEmpleo.", Assert.Single(candidatura.Notas).Texto);

        using var otraVez = await Confirmar(http, listo);
        Assert.Equal(HttpStatusCode.OK, otraVez.StatusCode);
        Assert.Equal("Enviada", Estado(await Leer(otraVez)));
        Assert.Single(fabrica.EnviadorCorreo.Mensajes);
    }

    [Fact]
    public async Task Confirmar_DosALaVezPorHttp_UnSoloCorreoYLasDosRespuestasConElEnviado()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var (p, listo) = await ListoAsync(fabrica, http);
        var barrera = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fabrica.EnviadorCorreo.Barrera = barrera.Task;

        var primera = Confirmar(http, listo);
        var segunda = Confirmar(http, listo);
        try
        {
            await Esperar.HastaAsync(() => fabrica.EnviadorCorreo.Mensajes.Count == 1, "El primer «Enviar correo» no ha llegado al enviador.");
            Assert.Equal(EstadoEnvio.Enviando, Assert.Single(await EnviosAsync(fabrica)).Estado);
            // Una está en el enviador y la otra esperando de verdad su turno: ninguna puede haber contestado.
            var guardia = fabrica.Services.GetRequiredService<GuardiaEnvios>();
            await Esperar.HastaAsync(() => guardia.Esperando == 1, "El segundo «Enviar correo» no está esperando su turno.");
            Assert.False(primera.IsCompleted || segunda.IsCompleted);
        }
        finally
        {
            barrera.SetResult();
        }
        var respuestas = await Task.WhenAll(primera, segunda);

        Assert.All(respuestas, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        foreach (var respuesta in respuestas) Assert.Equal("Enviada", Estado(await Leer(respuesta)));
        Assert.Single(fabrica.EnviadorCorreo.Mensajes);
        var candidatura = await CandidaturaAsync(fabrica, p.CandidaturaId);
        Assert.Equal((EstadoCandidatura.Enviada, 1, 1), (candidatura.Estado, candidatura.Notas.Count, candidatura.Recordatorios.Count));
    }

    [Fact]
    public async Task Confirmar_Rechazado_200OtraVezBorradorConElError()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var (p, listo) = await ListoAsync(fabrica, http);
        fabrica.EnviadorCorreo.Resultado = ResultadoEnvioCorreo.Rechazado(EnviadorGraph.MotivoSinConexion);

        using var respuesta = await Confirmar(http, listo);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var envio = await Leer(respuesta);
        Assert.Equal(("EsperaTuOk", EnviadorGraph.MotivoSinConexion, (true, true, true, false)),
            (Estado(envio), envio.GetProperty("error").GetString(), Puede(envio)));
        Assert.Equal(EstadoCandidatura.Preparada, (await CandidaturaAsync(fabrica, p.CandidaturaId)).Estado);
    }

    [Fact]
    public async Task Confirmar_Rechazado401_DejaElCorreoCaducadoYElSiguiente409CorreoNoConectadoSinMandarOtro()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var (_, listo) = await ListoAsync(fabrica, http);
        fabrica.EnviadorCorreo.Resultado = ResultadoEnvioCorreo.Rechazado(EnviadorGraph.MotivoCaducado, reconectar: true, codigoHttp: 401);

        var rechazado = await Leer(await Confirmar(http, listo));

        Assert.Equal(("EsperaTuOk", EnviadorGraph.MotivoCaducado), (Estado(rechazado), rechazado.GetProperty("error").GetString()));
        var correo = await http.GetFromJsonAsync<JsonElement>("/api/correo/estado", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(("Caducado", Cuenta, ConexionCorreo.MotivoCaducado),
            (correo.GetProperty("estado").GetString(), correo.GetProperty("cuenta").GetString(), correo.GetProperty("motivo").GetString()));
        await Es409(await Confirmar(http, rechazado), CodigosCorreo.NoConectado, ConexionCorreo.MensajeNoConectado);
        Assert.Single(fabrica.EnviadorCorreo.Mensajes);
    }

    [Fact]
    public async Task Confirmar_Desconocido_200SinConfirmar()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var (_, listo) = await ListoAsync(fabrica, http);

        var envio = await SinConfirmarAsync(fabrica, http, listo);

        Assert.Equal(("Outlook no ha contestado a tiempo.", (false, false, false, true)), (envio.GetProperty("error").GetString(), Puede(envio)));
    }

    public enum CasoConfirmar
    {
        ResumenViejo,
        AdjuntoCambiado,
        Descartado,
        SinConectar,
        OtroDestino,
        OtraCuenta
    }

    [Theory]
    [InlineData(CasoConfirmar.ResumenViejo, CodigosEnvio.ResumenCambiado, EnviosService.MensajeResumenCambiado)]
    [InlineData(CasoConfirmar.AdjuntoCambiado, CodigosEnvio.AdjuntoCambiado,
        "«" + NombreCv + "» ha cambiado desde que se revisó: no se envía un PDF distinto del revisado. Vuelve a dejarlo como " +
        "estaba o prepara la candidatura otra vez.")]
    [InlineData(CasoConfirmar.Descartado, CodigosEnvio.NoConfirmable, Envio.MensajeNoConfirmable)]
    [InlineData(CasoConfirmar.SinConectar, CodigosCorreo.NoConectado, ConexionCorreo.MensajeNoConectado)]
    [InlineData(CasoConfirmar.OtroDestino, CodigosEnvio.DestinoNoPermitido, EnviosService.MensajeDestinoNoPermitido)]
    [InlineData(CasoConfirmar.OtraCuenta, CodigosEnvio.CuentaCambiada, Envio.MensajeCuentaCambiada)]
    public async Task Confirmar_LoQueNoDeja_409ConSuCodigoSinMandarNiTocarElEnvio(CasoConfirmar caso, string codigo, string mensaje)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var (_, listo) = await ListoAsync(fabrica, http);
        var hash = Hash(listo);
        switch (caso)
        {
            case CasoConfirmar.ResumenViejo:
                hash = new string('a', 64);
                break;
            case CasoConfirmar.AdjuntoCambiado:
                File.WriteAllBytes(RutaEnDisco(fabrica, NombreCv), Pdf("retocado en Word"));
                break;
            case CasoConfirmar.Descartado:
                (await Post(http, $"/api/envios/{Id(listo)}/cancelar")).Dispose();
                break;
            case CasoConfirmar.SinConectar:
                (await Post(http, "/api/correo/desconectar")).Dispose();
                break;
            case CasoConfirmar.OtroDestino:
                hash = Hash(await Leer(await Put(http, listo, para: "rrhh@acme.example")));
                break;
            case CasoConfirmar.OtraCuenta:
                (await Post(http, "/api/correo/desconectar")).Dispose();
                fabrica.IdentidadCorreo.Cuenta = new CuentaCorreo("otra.persona@outlook.example", "Otra Persona", "id-otra");
                await ConectarAsync(fabrica);
                break;
        }
        var antes = Assert.Single(await EnviosAsync(fabrica));

        var problema = await Es409(await Confirmar(http, listo, hash), codigo, mensaje);

        Assert.DoesNotContain(Cuenta, problema.GetRawText());
        Assert.Empty(fabrica.EnviadorCorreo.Mensajes);
        var despues = Assert.Single(await EnviosAsync(fabrica));
        Assert.Equal((antes.Estado, antes.HashResumen, (DateTime?)null), (despues.Estado, despues.HashResumen, despues.ConfirmadoEn));
    }

    [Fact]
    public async Task Confirmar_SinDestinoOSinResumen_400_Y404SiNoExiste()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        await ConectarAsync(fabrica);
        var p = await PreparadaAsync(fabrica);
        var borrador = await BorradorAsync(fabrica, p);

        await Es400(await Post(http, $"/api/envios/{borrador.Id}/confirmar", new { hashResumen = borrador.HashResumen }),
            ValidacionCorreo.CampoPara, ValidacionCorreo.MensajeSinDestino);
        await Es400(await Post(http, $"/api/envios/{borrador.Id}/confirmar", new { }), "hashResumen",
            "Falta el resumen del correo que estabas viendo.");
        using var noExiste = await Post(http, "/api/envios/999/confirmar", new { hashResumen = borrador.HashResumen });

        Assert.Equal(HttpStatusCode.NotFound, noExiste.StatusCode);
        Assert.Equal(EnviosController.MensajeNoEncontrado, (await Leer(noExiste)).GetProperty("detail").GetString());
        Assert.Empty(fabrica.EnviadorCorreo.Mensajes);
        Assert.Equal(EstadoEnvio.EsperaTuOk, Assert.Single(await EnviosAsync(fabrica)).Estado);
    }

    // ---------------------------------------------------------------- ya enviada, no salió y cancelar

    [Fact]
    public async Task YaEnviada_DeUnoSinConfirmar_PasaAEnviadaConLaCandidatura_YOtraVez409()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var (p, listo) = await ListoAsync(fabrica, http);
        var sinConfirmar = await SinConfirmarAsync(fabrica, http, listo);

        using var respuesta = await Post(http, $"/api/envios/{Id(sinConfirmar)}/ya-enviada");

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Equal("Enviada", Estado(await Leer(respuesta)));
        Assert.Equal(EstadoCandidatura.Enviada, (await CandidaturaAsync(fabrica, p.CandidaturaId)).Estado);
        await Es409(await Post(http, $"/api/envios/{Id(sinConfirmar)}/ya-enviada"), CodigosEnvio.NoConfirmable, Envio.MensajeNoSinConfirmar);
        Assert.Single(fabrica.EnviadorCorreo.Mensajes);
    }

    [Fact]
    public async Task NoSalio_DeUnoSinConfirmar_PasaAFallidoYDejaCrearOtro()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var (p, listo) = await ListoAsync(fabrica, http);
        var sinConfirmar = await SinConfirmarAsync(fabrica, http, listo);

        using var respuesta = await Post(http, $"/api/envios/{Id(sinConfirmar)}/no-salio");

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var fallido = await Leer(respuesta);
        Assert.Equal(("Fallido", Envio.MensajeNoSalio), (Estado(fallido), fallido.GetProperty("error").GetString()));
        Assert.Equal(EstadoCandidatura.Preparada, (await CandidaturaAsync(fabrica, p.CandidaturaId)).Estado);
        using var otro = await Post(http, $"/api/candidaturas/{p.CandidaturaId}/envios", new { canal = "Correo" });
        Assert.Equal(HttpStatusCode.Created, otro.StatusCode);
    }

    [Theory]
    [InlineData("ya-enviada")]
    [InlineData("no-salio")]
    public async Task YaEnviadaYNoSalio_DeUnBorrador_409NoConfirmableSinTocarlo(string accion)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var borrador = await BorradorAsync(fabrica, await PreparadaAsync(fabrica));

        await Es409(await Post(http, $"/api/envios/{borrador.Id}/{accion}"), CodigosEnvio.NoConfirmable, Envio.MensajeNoSinConfirmar);

        Assert.Equal(EstadoEnvio.EsperaTuOk, Assert.Single(await EnviosAsync(fabrica)).Estado);
    }

    [Theory]
    [InlineData(false, ReglasEnvio.MensajeBorradorSinEnviar)]
    [InlineData(true, ReglasEnvio.MensajeCorreoSinConfirmar)]
    public async Task MarcarEnviadaAMano_ConElCorreoAMedias_409CorreoEnMarchaYSigueEnPreparada(bool sinConfirmar, string mensaje)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var (p, listo) = await ListoAsync(fabrica, http);
        if (sinConfirmar) await SinConfirmarAsync(fabrica, http, listo);

        var problema = await Es409(await Post(http, $"/api/candidaturas/{p.CandidaturaId}/estado", new { estado = "Enviada" }),
            "CorreoEnMarcha", mensaje);

        Assert.False(problema.TryGetProperty("envioActivoId", out _));
        var candidatura = await CandidaturaAsync(fabrica, p.CandidaturaId);
        Assert.Equal((EstadoCandidatura.Preparada, (DateTime?)null, 0), (candidatura.Estado, candidatura.FechaEnvio, candidatura.Recordatorios.Count));
    }

    [Theory]
    [InlineData(false, ReglasEnvio.MensajeBorradorSinEnviar)]
    [InlineData(true, ReglasEnvio.MensajeCorreoSinConfirmar)]
    public async Task ArrastrarAEnviadaEnElTablero_ConElCorreoAMedias_409CorreoEnMarchaSinApunteNiSeguimiento(bool sinConfirmar,
        string mensaje)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var (p, listo) = await ListoAsync(fabrica, http);
        if (sinConfirmar) await SinConfirmarAsync(fabrica, http, listo);

        // Lo que manda el tablero al soltarla en Enviada, con el comentario opcional del diálogo.
        await Es409(await Post(http, $"/api/candidaturas/{p.CandidaturaId}/estado",
            new { estado = "Enviada", comentario = "Enviada desde el tablero." }), "CorreoEnMarcha", mensaje);

        await using var db = await BdAsync(fabrica);
        var candidatura = await db.Candidaturas.AsNoTracking().Include(c => c.Recordatorios).Include(c => c.Historial)
            .SingleAsync(c => c.Id == p.CandidaturaId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((EstadoCandidatura.Preparada, (DateTime?)null, 0, EstadoCandidatura.Preparada),
            (candidatura.Estado, candidatura.FechaEnvio, candidatura.Recordatorios.Count, candidatura.Historial.MaxBy(c => c.Id)!.A));
    }

    [Fact]
    public async Task DeshacerHastaEnviada_ConElCorreoSinConfirmar_409CorreoEnMarchaYSigueComoEstaba()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var (p, listo) = await ListoAsync(fabrica, http);
        await SinConfirmarAsync(fabrica, http, listo);
        // Datos de antes de la regla: la candidatura llegó a Enviada con el correo sin confirmar.
        await using (var db = await BdAsync(fabrica))
        {
            var enviada = await db.Candidaturas.Include(c => c.Recordatorios).Include(c => c.Historial)
                .SingleAsync(c => c.Id == p.CandidaturaId, cancellationToken: TestContext.Current.CancellationToken);
            enviada.CambiarEstado(EstadoCandidatura.Enviada, Ahora, Origen.Manual);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        var entrevista = await Leer(await Post(http, $"/api/candidaturas/{p.CandidaturaId}/estado", new { estado = "Entrevista" }));
        var cambioId = entrevista.GetProperty("historial").EnumerateArray().Last().GetProperty("id").GetInt32();

        await Es409(await Post(http, $"/api/candidaturas/{p.CandidaturaId}/estado/deshacer", new { cambioId }),
            "CorreoEnMarcha", ReglasEnvio.MensajeCorreoSinConfirmar);

        await using var despues = await BdAsync(fabrica);
        var candidatura = await despues.Candidaturas.AsNoTracking().Include(c => c.Historial).SingleAsync(c => c.Id == p.CandidaturaId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((EstadoCandidatura.Entrevista, cambioId), (candidatura.Estado, candidatura.Historial.MaxBy(c => c.Id)!.Id));
        Assert.Equal(EstadoEnvio.SinConfirmar, Assert.Single(await EnviosAsync(fabrica)).Estado);
    }

    [Fact]
    public async Task Cancelar_UnBorrador_LoDescartaYDejaCrearOtro()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var p = await PreparadaAsync(fabrica);
        var borrador = await BorradorAsync(fabrica, p);

        using var respuesta = await Post(http, $"/api/envios/{borrador.Id}/cancelar");

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var cancelado = await Leer(respuesta);
        Assert.Equal(("Cancelada", (false, false, false, false)), (Estado(cancelado), Puede(cancelado)));
        using var otro = await Post(http, $"/api/candidaturas/{p.CandidaturaId}/envios", new { canal = "Correo" });
        Assert.Equal(HttpStatusCode.Created, otro.StatusCode);
    }

    [Fact]
    public async Task Cancelar_UnoSinConfirmar_409NoEditableYSigueSinConfirmar()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var (_, listo) = await ListoAsync(fabrica, http);
        var sinConfirmar = await SinConfirmarAsync(fabrica, http, listo);

        await Es409(await Post(http, $"/api/envios/{Id(sinConfirmar)}/cancelar"), CodigosEnvio.NoEditable, Envio.MensajeNoEditable);

        Assert.Equal(EstadoEnvio.SinConfirmar, Assert.Single(await EnviosAsync(fabrica)).Estado);
    }

    [Theory]
    [InlineData("ya-enviada")]
    [InlineData("no-salio")]
    [InlineData("cancelar")]
    public async Task AccionesSinCuerpo_DeUnoQueNoExiste_404(string accion)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();

        using var respuesta = await Post(http, $"/api/envios/999/{accion}");

        Assert.Equal(HttpStatusCode.NotFound, respuesta.StatusCode);
        Assert.Equal(EnviosController.MensajeNoEncontrado, (await Leer(respuesta)).GetProperty("detail").GetString());
    }

    // ---------------------------------------------------------------- desde dónde y cómo

    /// <summary>Lo que cambia algo: método, ruta (con <c>{c}</c> la candidatura y <c>{e}</c> el envío) y cuerpo.</summary>
    private static readonly (string Metodo, string Ruta, string Cuerpo)[] QueCambian =
    [
        ("POST", "/api/candidaturas/{c}/envios", """{"canal":"Correo"}"""),
        ("PUT", "/api/envios/{e}/correo", """{"para":"","asunto":"A","cuerpo":"B","adjuntosIds":[],"hashResumen":"x"}"""),
        ("POST", "/api/envios/{e}/confirmar", """{"hashResumen":"x"}"""),
        ("POST", "/api/envios/{e}/ya-enviada", "{}"),
        ("POST", "/api/envios/{e}/no-salio", "{}"),
        ("POST", "/api/envios/{e}/cancelar", "{}")
    ];

    public static TheoryData<CanalPeticion, string, string?, int> Prohibidos()
    {
        var datos = new TheoryData<CanalPeticion, string, string?, int>();
        for (var i = 0; i < QueCambian.Length; i++)
        {
            datos.Add(CanalPeticion.Remoto, "Local", null, i);
            datos.Add(CanalPeticion.Local, "Demo", null, i);
            datos.Add(CanalPeticion.Local, "Local", "cross-site", i);
            datos.Add(CanalPeticion.Local, "Local", "same-site", i);
        }
        return datos;
    }

    private static HttpRequestMessage Peticion(int indice, int candidaturaId, int envioId, string tipo = "application/json")
    {
        var (metodo, ruta, cuerpo) = QueCambian[indice];
        return new HttpRequestMessage(new HttpMethod(metodo), ruta.Replace("{c}", $"{candidaturaId}").Replace("{e}", $"{envioId}"))
        {
            Content = new StringContent(cuerpo, Encoding.UTF8, tipo)
        };
    }

    [Theory]
    [MemberData(nameof(Prohibidos))]
    public async Task LoQueCambiaAlgo_DesdeElMovilLaDemoUOtraWeb_403SinTocarNada(CanalPeticion canal, string modo, string? sitio, int indice)
    {
        using var fabrica = Fabrica(canal, modo);
        using var http = fabrica.CreateClient();
        var (candidaturaId, envioId) = (1, 1);
        if (modo == "Local")
        {
            var p = await PreparadaAsync(fabrica);
            (candidaturaId, envioId) = (p.CandidaturaId, (await BorradorAsync(fabrica, p)).Id);
        }
        var esperado = canal == CanalPeticion.Remoto ? DisponibilidadAgentes.MensajeSoloElPc
            : modo == "Demo" ? DisponibilidadAgentes.MensajeDemo
            : DisponibilidadAgentes.MensajeOtroSitio;

        // También con un formulario o texto plano: el 403 va antes que el 415 (un [Consumes] futuro lo adelantaría).
        foreach (var tipo in new[] { "application/json", "text/plain", "application/x-www-form-urlencoded" })
        {
            using var peticion = Peticion(indice, candidaturaId, envioId, tipo);
            if (sitio is not null)
            {
                peticion.Headers.Add("Sec-Fetch-Site", sitio);
                peticion.Headers.Add("Origin", "http://localhost:8099");
            }

            using var respuesta = await http.SendAsync(peticion, TestContext.Current.CancellationToken);

            Assert.Equal((HttpStatusCode.Forbidden, esperado), (respuesta.StatusCode, (await Leer(respuesta)).GetProperty("detail").GetString()));
        }
        if (modo != "Local") return;
        var envio = Assert.Single(await EnviosAsync(fabrica));
        Assert.Equal((EstadoEnvio.EsperaTuOk, ""), (envio.Estado, envio.Destino));
        Assert.Empty(fabrica.EnviadorCorreo.Mensajes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public async Task LoQueCambiaAlgo_ConUnFormularioOTextoPlano_415SinTocarNada(int indice)
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        await ConectarAsync(fabrica);
        var p = await PreparadaAsync(fabrica);
        var borrador = await BorradorAsync(fabrica, p);

        foreach (var tipo in new[] { "text/plain", "application/x-www-form-urlencoded" })
        {
            using var peticion = Peticion(indice, p.CandidaturaId, borrador.Id, tipo);
            using var respuesta = await http.SendAsync(peticion, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, respuesta.StatusCode);
        }

        var envio = Assert.Single(await EnviosAsync(fabrica));
        Assert.Equal((EstadoEnvio.EsperaTuOk, borrador.HashResumen), (envio.Estado, envio.HashResumen));
        Assert.Empty(fabrica.EnviadorCorreo.Mensajes);
    }


    [Fact]
    public async Task PorLinkedIn_CrearSinCorreoConfigurado_HojaYYaLaHeEnviadoPorHttp_YDesdeElMovilSoloVer()
    {
        // Un portal no necesita el correo: sin ClientId se crea igual.
        var sinClientId = new Dictionary<string, string?> { ["Correo:ClientId"] = "" };
        using var fabrica = Fabrica(configuracion: sinClientId);
        using var http = fabrica.CreateClient();
        var p = await PreparadaAsync(fabrica);
        await using (var db = await BdAsync(fabrica))
        {
            (await db.Candidaturas.SingleAsync(c => c.Id == p.CandidaturaId, cancellationToken: TestContext.Current.CancellationToken)).Enlace = "https://www.linkedin.com/jobs/view/4000000002";
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        using var canales = await http.GetAsync($"/api/candidaturas/{p.CandidaturaId}/envios/canales", TestContext.Current.CancellationToken);
        var losCanales = await Leer(canales);
        Assert.Equal(("Correo", "LinkedIn"),
            (losCanales.GetProperty("canalPrevisto").GetString(), losCanales.GetProperty("canalSugerido").GetString()));
        Assert.Equal(["Correo", "LinkedIn"], losCanales.GetProperty("permitidos").EnumerateArray().Select(c => c.GetString()));

        using var creada = await Post(http, $"/api/candidaturas/{p.CandidaturaId}/envios", new { canal = "LinkedIn" });
        Assert.Equal(HttpStatusCode.Created, creada.StatusCode);
        var envio = await Leer(creada);
        Assert.Equal(("LoTerminasTu", true), (Estado(envio), envio.GetProperty("puedeDecirQueLaEnviaste").GetBoolean()));

        using var movil = Fabrica(CanalPeticion.Remoto, configuracion: sinClientId);
        using var http2 = movil.CreateClient();
        // Desde el móvil: crear y decir que se envió, 403; la hoja (de otra BD: 404) se puede pedir.
        using var crearMovil = await Post(http2, $"/api/candidaturas/{p.CandidaturaId}/envios", new { canal = "LinkedIn" });
        Assert.Equal(HttpStatusCode.Forbidden, crearMovil.StatusCode);
        using var yaMovil = await Post(http2, $"/api/envios/{Id(envio)}/ya-la-he-enviado", new { hashResumen = new string('a', 64) });
        Assert.Equal(HttpStatusCode.Forbidden, yaMovil.StatusCode);
        using var hojaMovil = await http2.GetAsync($"/api/envios/{Id(envio)}/hoja", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, hojaMovil.StatusCode);

        // Un perfil guardado en Windows-1252 no se lee: la hoja sale igual, sin respuestas habituales.
        File.WriteAllBytes(Path.Combine(fabrica.CarpetaCurriculum, "perfil-busqueda.md"),
            System.Text.Encoding.Latin1.GetBytes("# Perfil\n\n## Respuestas habituales de formularios\n\n- **¿Disponibilidad?**: Inmediata\n"));
        using var hoja = await http.GetAsync($"/api/envios/{Id(envio)}/hoja", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, hoja.StatusCode);
        var laHoja = await Leer(hoja);
        Assert.Equal(["adjuntos", "avisos", "canal", "enlace", "envioId", "hashResumen", "puedeDecirQueLaEnviaste", "respuestasHabituales",
            "textoCarta"], laHoja.EnumerateObject().Select(c => c.Name).Order());
        Assert.Equal((envio.GetProperty("hashResumen").GetString(), true),
            (laHoja.GetProperty("hashResumen").GetString(), laHoja.GetProperty("puedeDecirQueLaEnviaste").GetBoolean()));
        Assert.Equal(("LinkedIn", "https://www.linkedin.com/jobs/view/4000000002", 2, 0),
            (laHoja.GetProperty("canal").GetString(), laHoja.GetProperty("enlace").GetString(), laHoja.GetProperty("adjuntos").GetArrayLength(),
             laHoja.GetProperty("respuestasHabituales").GetArrayLength()));

        await Es409(await Post(http, $"/api/envios/{Id(envio)}/ya-la-he-enviado", new { hashResumen = new string('a', 64) }),
            "ResumenCambiado", EnviosService.MensajeResumenCambiadoPortal);
        var hash = envio.GetProperty("hashResumen").GetString();
        foreach (var _ in new[] { 1, 2 })
        {
            using var enviada = await Post(http, $"/api/envios/{Id(envio)}/ya-la-he-enviado", new { hashResumen = hash, textoConfirmacion = "Solicitud enviada" });
            Assert.Equal(HttpStatusCode.OK, enviada.StatusCode);
            var dto = await Leer(enviada);
            Assert.Equal(("Enviada", "Solicitud enviada"), (Estado(dto), dto.GetProperty("textoConfirmacion").GetString()));
        }
        await using var despues = await BdAsync(fabrica);
        var candidatura = await despues.Candidaturas.AsNoTracking().Include(c => c.Notas).SingleAsync(c => c.Id == p.CandidaturaId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((EstadoCandidatura.Enviada, 1), (candidatura.Estado, candidatura.Notas.Count));
    }

    /// <summary>
    /// La hoja se ve por cualquier canal, pero desde el móvil en modo Local sin acciones ni el texto de la carta (D7 de la
    /// F12: de los documentos, solo el nombre). Desde el PC y en la demo, la carta llega.
    /// </summary>
    [Theory]
    [InlineData("Local", CanalPeticion.Local, true, true)]
    [InlineData("Local", CanalPeticion.Remoto, false, false)]
    [InlineData("Demo", CanalPeticion.Publico, false, true)]
    public async Task Hoja_DesdeElMovilSinAccionesNiElTextoDeLaCarta(string modo, CanalPeticion canal, bool puedeDecir, bool conCarta)
    {
        const string carta = "Estimado equipo de Acme Software:\n\nMe interesa el puesto.";
        using var fabrica = Fabrica(canal, modo);
        var p = await PreparadaAsync(fabrica);
        await using (var db = await BdAsync(fabrica))
        {
            (await db.Candidaturas.SingleAsync(c => c.Id == p.CandidaturaId, cancellationToken: TestContext.Current.CancellationToken)).Enlace = "https://www.linkedin.com/jobs/view/4000000003";
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        using (var docx = DocxDePrueba.Crear(DocxDePrueba.P(DocxDePrueba.R("Estimado equipo de Acme Software:")) +
                   DocxDePrueba.P(DocxDePrueba.R("Me interesa el puesto."))))
            File.WriteAllBytes(RutaEnDisco(fabrica, Path.ChangeExtension(NombreCarta, ".docx")), docx.ToArray());
        using var scope = fabrica.Services.CreateScope();
        var envio = (await scope.ServiceProvider.GetRequiredService<EnviosService>()
            .CrearAsync(p.CandidaturaId, new CrearEnvioRequest(CanalEnvio.LinkedIn), TestContext.Current.CancellationToken))!;

        using var respuesta = await fabrica.CreateClient().GetAsync($"/api/envios/{envio.Id}/hoja", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var hoja = await Leer(respuesta);
        Assert.Equal(("https://www.linkedin.com/jobs/view/4000000003", envio.HashResumen, puedeDecir, conCarta ? carta : null, 2),
            (hoja.GetProperty("enlace").GetString(), hoja.GetProperty("hashResumen").GetString(), hoja.GetProperty("puedeDecirQueLaEnviaste").GetBoolean(),
             hoja.GetProperty("textoCarta").GetString(), hoja.GetProperty("adjuntos").GetArrayLength()));
        Assert.Empty(hoja.GetProperty("avisos").EnumerateArray());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task CrearYConfirmar_SinCorreoConfigurado_409CorreoSinConfigurar_YDesdeElMovil403(int indice)
    {
        var sinClientId = new Dictionary<string, string?> { ["Correo:ClientId"] = "" };
        using var fabrica = Fabrica(configuracion: sinClientId);
        using var http = fabrica.CreateClient();
        var p = await PreparadaAsync(fabrica);
        var borrador = await BorradorAsync(fabrica, p);

        using var peticion = Peticion(indice, p.CandidaturaId, borrador.Id);
        await Es409(await http.SendAsync(peticion, TestContext.Current.CancellationToken), CodigosCorreo.SinConfigurar, ConexionCorreo.MensajeSinConfigurar);

        using var movil = Fabrica(CanalPeticion.Remoto, configuracion: sinClientId);
        using var desdeElMovil = Peticion(indice, 1, 1);
        using var respuesta = await movil.CreateClient().SendAsync(desdeElMovil, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, respuesta.StatusCode);
        Assert.False((await Leer(respuesta)).TryGetProperty("codigo", out _));
        Assert.Single(await EnviosAsync(fabrica));
    }

    /// <summary>
    /// Ni las respuestas ni los errores llevan rutas de la carpeta Curriculum ni el token, y la cuenta «De» y los adjuntos
    /// los pone siempre el servidor: lo que mande el cliente de más (una ruta, otra cuenta) se ignora.
    /// </summary>
    [Fact]
    public async Task NadaFiltraRutasNiElToken_YElClienteNoPoneNiLaCuentaNiRutas()
    {
        using var fabrica = Fabrica();
        using var http = fabrica.CreateClient();
        var (p, listo) = await ListoAsync(fabrica, http);
        var textos = new List<string> { listo.GetRawText() };

        using var intruso = await http.PutAsJsonAsync($"/api/envios/{Id(listo)}/correo", new
        {
            para = Cuenta,
            asunto = "Asunto",
            cuerpo = "Cuerpo",
            adjuntosIds = new[] { p.CvId },
            hashResumen = Hash(listo),
            cuentaRemitente = "intruso@otro.example",
            de = "intruso@otro.example",
            rutaRelativa = "../../Windows/win.ini",
            adjuntos = new[] { new { documentoId = 1, nombre = "..\\..\\secreto.pdf", ruta = "C:\\secreto.pdf" } }
        }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, intruso.StatusCode);
        var editado = await Leer(intruso);
        textos.Add(editado.GetRawText());
        Assert.Equal((Cuenta, NombreCv), (editado.GetProperty("cuentaRemitente").GetString(),
            Assert.Single(editado.GetProperty("adjuntos").EnumerateArray()).GetProperty("nombre").GetString()));
        Assert.Equal(Cuenta, Assert.Single(await EnviosAsync(fabrica)).CuentaRemitente);

        File.WriteAllBytes(RutaEnDisco(fabrica, NombreCv), Pdf("retocado"));
        textos.Add(await (await Confirmar(http, editado)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        File.Delete(RutaEnDisco(fabrica, NombreCv));
        textos.Add(await (await Confirmar(http, editado)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        textos.Add(await http.GetStringAsync($"/api/envios/{Id(listo)}", TestContext.Current.CancellationToken));
        textos.Add(await http.GetStringAsync($"/api/candidaturas/{p.CandidaturaId}/envios", TestContext.Current.CancellationToken));

        Assert.All(textos, texto =>
        {
            Assert.DoesNotContain(fabrica.CarpetaCurriculum, texto, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Candidaturas/", texto);
            Assert.DoesNotContain(Semana, texto);
            Assert.DoesNotContain("\\\\", texto);
            Assert.DoesNotContain(IdentidadCorreoFalsa.TokenFijo, texto);
            Assert.DoesNotContain("intruso", texto);
        });
        Assert.Empty(fabrica.EnviadorCorreo.Mensajes);
    }
}
