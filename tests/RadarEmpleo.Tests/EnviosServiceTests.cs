using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Correo;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="EnviosService"/> (crear, editar y descartar el borrador del correo; enviarlo, en
/// <c>EnviosServiceTests.Confirmar.cs</c>) y <see cref="LectorAdjuntos"/> sobre SQLite en memoria, una carpeta Curriculum
/// temporal, una conexión de correo de mentira y el <see cref="EnviadorCorreoFalso"/>: nunca se envía nada de verdad.
/// </summary>
public sealed partial class EnviosServiceTests : ArnesSqliteTests, IDisposable
{
    private const string Cuenta = "ana.ejemplo@outlook.example";
    private const string NombreCv = "CV_Ana_Ejemplo_NET_Inditec.pdf", NombreCarta = "Carta_Presentacion_Ana_Ejemplo_Inditec.pdf";

    private static readonly string Semana = CarpetasSemana.Nombre(AhoraInicial);
    private static readonly string CarpetaSemana = $"Candidaturas/{Semana}";
    private static readonly CrearEnvioRequest PorCorreo = new(CanalEnvio.Correo);

    private readonly string _base = Path.Combine(Path.GetTempPath(), $"radar-envios-{Guid.NewGuid():N}");
    private readonly string _carpeta;
    private readonly OpcionesCorreo _opciones = new() { ClientId = "id-de-prueba" };
    private readonly ConexionFija _conexion = new();
    private readonly EnviadorCorreoFalso _enviador = new();
    private readonly GuardiaEnvios _guardia = new();
    private readonly RegistroEnMemoria<EnviosService> _log = new();
    private readonly BotonFijo _botonCorregir = new();

    public EnviosServiceTests()
    {
        _carpeta = Path.Combine(_base, "Curriculum");
        Directory.CreateDirectory(_carpeta);
        _conexion.Actual = new EstadoCorreo(EstadoConexionCorreo.Conectado, Cuenta: Cuenta, Nombre: "Ana Ejemplo");
    }

    void IDisposable.Dispose()
    {
        Directory.Delete(_base, recursive: true);
        _guardia.Dispose();
        Dispose();
    }

    /// <summary>
    /// El estado que diga el test y, si está conectado, un token de <see cref="EstadoCorreo.Cuenta"/>; con
    /// <see cref="TokenCaducado"/>, como si Microsoft pidiera iniciar sesión otra vez.
    /// </summary>
    private sealed class ConexionFija : IConexionCorreo
    {
        public const string Token = "token-de-prueba";
        public EstadoCorreo Actual { get; set; } = EstadoCorreo.Desconectado;
        public bool TokenCaducado { get; set; }
        public int PedidosToken { get; private set; }
        public EstadoCorreo Estado() => Actual;
        public Task<EstadoCorreo> EmpezarAsync(CancellationToken cancelacion) => throw new NotSupportedException();
        public EstadoCorreo Cancelar() => throw new NotSupportedException();
        public Task<EstadoCorreo> DesconectarAsync(CancellationToken cancelacion) => throw new NotSupportedException();

        public Task<TokenCorreo> TokenAsync(CancellationToken cancelacion)
        {
            PedidosToken++;
            return !TokenCaducado && Actual is { Estado: EstadoConexionCorreo.Conectado, Cuenta: { } cuenta }
                ? Task.FromResult(new TokenCorreo(Token, cuenta, 7))
                : throw new ReglaNegocioException(ConexionCorreo.MensajeNoConectado, CodigosCorreo.NoConectado);
        }

        /// <summary>Los tokens que se han dado por caducados, en orden.</summary>
        public List<TokenCorreo> Caducadas { get; } = [];
        public void Caducar(TokenCorreo token) => Caducadas.Add(token);
    }

    /// <summary>«Ya lo he corregido» como diga el test (por defecto, está: el PC con los agentes encendidos).</summary>
    private sealed class BotonFijo : IBotonCorregir
    {
        public bool Disponible { get; set; } = true;
    }

    /// <param name="guardiaCola">Por defecto, sin exclusión: esta API lleva siempre la BD.</param>
    private EnviosService Servicio(TestDbContextFactory? factory = null, GuardiaCola? guardiaCola = null) =>
        new(factory ?? Factory, Reloj, _conexion, new LectorAdjuntos(new RutasCurriculum(_carpeta), _opciones), _opciones,
            _enviador, _guardia, Exportador, guardiaCola ?? new GuardiaCola(new OpcionesEjecutor("claude", [], _base, 5m, "")),
            _botonCorregir, new LectorCurriculum(new RutasCurriculum(_carpeta)), _log);

    /// <summary>Lo que se crea en el disco y en la ficha para una candidatura con su preparación Lista.</summary>
    private sealed record Preparada(int CandidaturaId, int PreparacionId, int CvId, int? CartaId, int EmpresaId);

    private static string Hash(byte[] contenido) => Convert.ToHexStringLower(SHA256.HashData(contenido));

    private string Escribir(string relativa, byte[] contenido)
    {
        var ruta = Path.GetFullPath(Path.Combine(_carpeta, relativa));
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        File.WriteAllBytes(ruta, contenido);
        return ruta;
    }

    private static byte[] Pdf(string texto) => Encoding.ASCII.GetBytes($"%PDF-1.7\n{texto}\n%%EOF");

    /// <summary>
    /// Una candidatura Preparada de <paramref name="empresa"/> con su preparación Lista y sus PDF publicados en la carpeta de
    /// la semana, vinculados con su hash.
    /// </summary>
    private async Task<Preparada> PreparadaAsync(string empresa = "Inditec", bool conCarta = true, string? destinoPreparacion = null,
        string? informe = null)
    {
        await using var db = CreateContext();
        var laEmpresa = await db.Empresas.FirstOrDefaultAsync(e => e.Nombre == empresa)
                        ?? new Empresa { Nombre = empresa, NombreNormalizado = empresa.ToLowerInvariant() };
        var candidatura = Candidatura.Nueva(laEmpresa, "Backend .NET", AhoraInicial.AddDays(-3), Origen.Manual);
        candidatura.CambiarEstado(EstadoCandidatura.Preparada, AhoraInicial.AddDays(-1), Origen.Agente);
        db.Candidaturas.Add(candidatura);
        await db.SaveChangesAsync();
        var preparacion = Preparacion.Nueva(candidatura.Id, "CV_Ana.docx", "NET", conCarta, Semana, AhoraInicial.AddDays(-1));
        preparacion.DestinoCorreo = destinoPreparacion;
        preparacion.EmpezarRedaccion(AhoraInicial.AddDays(-1));
        preparacion.PasarARevision(AhoraInicial.AddDays(-1), null, null, null);
        preparacion.Aprobar(AhoraInicial.AddDays(-1), informe);
        db.Preparaciones.Add(preparacion);
        await db.SaveChangesAsync();

        Documento Vincular(TipoDocumento tipo, string relativa, byte[] contenido)
        {
            Escribir(relativa, contenido);
            var documento = candidatura.VincularDocumento(tipo, Path.GetFileName(relativa), relativa, OrigenDocumento.Preparacion,
                AhoraInicial.AddDays(-1), Hash(contenido));
            documento.PreparacionId = preparacion.Id;
            return documento;
        }
        var sufijo = $"_{candidatura.Id}";
        var elCv = Vincular(TipoDocumento.CV, $"{CarpetaSemana}/{NombreCv.Replace(".pdf", sufijo + ".pdf")}", Pdf("cv"));
        var carta = conCarta ? Vincular(TipoDocumento.Carta, $"{CarpetaSemana}/{NombreCarta.Replace(".pdf", sufijo + ".pdf")}", Pdf("carta")) : null;
        await db.SaveChangesAsync();
        return new Preparada(candidatura.Id, preparacion.Id, elCv.Id, carta?.Id, laEmpresa.Id);
    }

    private async Task<List<Envio>> EnviosAsync()
    {
        await using var db = CreateContext();
        return await db.Envios.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
    }

    /// <summary>Lleva el borrador <paramref name="id"/> (con destino y cuenta) a Enviando, como al pulsar «Enviar correo», o a Enviada.</summary>
    private async Task PasarAEnviandoAsync(int id, bool enviada = false)
    {
        await using var db = CreateContext();
        var envio = await db.Envios.SingleAsync(e => e.Id == id);
        if (envio.Destino.Length == 0) envio.EditarCorreo(Cuenta, Cuenta, envio.Asunto, envio.Cuerpo, envio.LeerAdjuntos());
        envio.EmpezarEnvio(Cuenta, AhoraInicial);
        if (enviada) envio.MarcarEnviada(AhoraInicial);
        await db.SaveChangesAsync();
    }

    private static void Es409(ReglaNegocioException error, string codigo, string mensaje) =>
        Assert.Equal((codigo, mensaje), (error.Codigo, error.Message));

    // ---------------------------------------------------------------- crear

    [Fact]
    public async Task Crear_BorradorConElCvYLaCartaLaPlantillaYLaCuentaConectadaEnDe()
    {
        var p = await PreparadaAsync();

        var dto = (await Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;

        var cv = new AdjuntoEnvio(p.CvId, $"CV_Ana_Ejemplo_NET_Inditec_{p.CandidaturaId}.pdf", Pdf("cv").Length, Hash(Pdf("cv")));
        var carta = new AdjuntoEnvio(p.CartaId!.Value, $"Carta_Presentacion_Ana_Ejemplo_Inditec_{p.CandidaturaId}.pdf",
            Pdf("carta").Length, Hash(Pdf("carta")));
        const string cuerpo = "Hola:\n\nOs escribo para presentar mi candidatura al puesto de Backend .NET en Inditec. " +
                              "Adjunto mi CV y mi carta de presentación.\n\nQuedo a vuestra disposición.\n\nUn saludo,\nAna Ejemplo";
        Assert.Equal((EstadoEnvio.EsperaTuOk, CanalEnvio.Correo, ModoEnvio.Manual, p.PreparacionId, "", "Candidatura: Backend .NET – Ana Ejemplo", cuerpo),
            (dto.Estado, dto.Canal, dto.Modo, dto.PreparacionId, dto.Para, dto.Asunto, dto.Cuerpo));
        Assert.Equal([new AdjuntoEnvioDto(cv.DocumentoId, cv.Nombre, cv.Bytes, TipoAdjunto.Cv),
                new AdjuntoEnvioDto(carta.DocumentoId, carta.Nombre, carta.Bytes, TipoAdjunto.Carta)],
            dto.Adjuntos);
        Assert.Equal(ResumenEnvio.Hash(Cuenta, "", dto.Asunto, cuerpo, [cv, carta]), dto.HashResumen);
        Assert.Equal((Cuenta, (string?)null), (dto.CuentaRemitente, dto.Error));
        Assert.Equal(dto.Adjuntos, dto.AdjuntosDisponibles);
        Assert.Equal([EnviosService.AvisoSoloACuentaConectada], dto.Avisos);
        Assert.Equal((true, true, true, false), (dto.PuedeEditar, dto.PuedeConfirmar, dto.PuedeCancelar, dto.PuedeMarcarEnviada));
        Assert.Equal((AhoraInicial, AhoraInicial), (dto.FechaAlta, dto.FechaEstado));
        var guardado = Assert.Single(await EnviosAsync());
        Assert.Equal((dto.Id, Cuenta, dto.HashResumen), (guardado.Id, guardado.CuentaRemitente, guardado.HashResumen));
    }

    [Theory]
    [InlineData(true, " Cierra esta ventana, corrígelo en el Word, guárdalo y pulsa «Ya lo he corregido» en la ficha.")]
    [InlineData(false, " Cierra esta ventana, corrígelo en el Word, guárdalo y envíalo por tu cuenta, o pulsa «Ya lo he corregido» " +
        "en la ficha desde el PC con los agentes encendidos.")]
    public async Task Crear_ConAlgoQueRevisarAManoEnLaPreparacion_LoDiceEnLosAvisosDelBorradorConElBotonSoloSiEsta(bool conBoton,
        string despues)
    {
        _opciones.SoloACuentaConectada = false;
        _botonCorregir.Disponible = conBoton;
        var informe = new InformePreparacion([], [])
        {
            RevisarAMano = [new AvisoAMano(TipoDocumento.CV, "p3.t1", "Pon «metodologías ágiles» en vez de «Scrum»."), new AvisoAMano(null, null, "Revisa la fecha.")]
        }.Serializar();
        var p = await PreparadaAsync(conCarta: false, informe: informe);

        var dto = (await Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;

        Assert.Equal(["El revisor ha visto esto en partes que la app no cambia: en el CV, pon «metodologías ágiles» en vez de «Scrum»." + despues,
            "El revisor ha visto esto en partes que la app no cambia: revisa la fecha." + despues], dto.Avisos);
    }

    [Theory]
    [InlineData(EstadoConexionCorreo.Desconectado)]
    [InlineData(EstadoConexionCorreo.Caducado)]
    [InlineData(EstadoConexionCorreo.Error)]
    public async Task Crear_SinCuentaConectada_DeVacioYElCorreoSinNombre(EstadoConexionCorreo estado)
    {
        _conexion.Actual = new EstadoCorreo(estado, Cuenta: Cuenta, Nombre: "Ana Ejemplo");
        _opciones.SoloACuentaConectada = false;
        var p = await PreparadaAsync(conCarta: false);

        var dto = (await Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;

        Assert.Equal(((string?)null, "Candidatura: Backend .NET", ""), (dto.CuentaRemitente, dto.Asunto, Assert.Single(await EnviosAsync()).CuentaRemitente));
        Assert.Empty(dto.Avisos);
        Assert.EndsWith("Adjunto mi CV.\n\nQuedo a vuestra disposición.\n\nUn saludo.", dto.Cuerpo);
        Assert.Equal([p.CvId], dto.Adjuntos.Select(a => a.DocumentoId));
    }

    [Fact]
    public async Task Crear_ElDestinoEsElDelUltimoQueSalioALaMismaEmpresa_SiNoElDeOtroEnvio_SiNoElDeLaPreparacion()
    {
        var p = await PreparadaAsync(destinoPreparacion: " Empleo@Inditec.example ");
        var servicio = Servicio();
        var primero = (await servicio.CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;
        Assert.Equal("empleo@inditec.example", primero.Para);
        await servicio.CancelarAsync(primero.Id, TestContext.Current.CancellationToken);

        async Task<int> EnvioAsync(string empresa, string para)
        {
            var otra = await PreparadaAsync(empresa);
            var envio = (await servicio.CrearAsync(otra.CandidaturaId, PorCorreo))!;
            await servicio.EditarAsync(envio.Id, new EditarCorreoEnvioRequest(para, envio.Asunto, envio.Cuerpo, [otra.CvId], envio.HashResumen));
            return envio.Id;
        }
        // Uno descartado a la misma empresa: a falta de otro, es el que se propone.
        await servicio.CancelarAsync(await EnvioAsync("Inditec", "rrhh@inditec.example"), TestContext.Current.CancellationToken);
        Assert.Equal("rrhh@inditec.example", (await servicio.CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!.Para);
        await servicio.CancelarAsync((await servicio.ListarAsync(p.CandidaturaId, TestContext.Current.CancellationToken))![0].Id, TestContext.Current.CancellationToken);

        // Uno que salió, aunque haya otro descartado después; uno que salió más tarde pero con un destino que ya no vale no
        // cuenta; y los de otra empresa, tampoco.
        await PasarAEnviandoAsync(await EnvioAsync("Inditec", "seleccion@inditec.example"), enviada: true);
        await servicio.CancelarAsync(await EnvioAsync("Inditec", "otro@inditec.example"), TestContext.Current.CancellationToken);
        var roto = await EnvioAsync("Inditec", "talento@inditec.example");
        await PasarAEnviandoAsync(roto, enviada: true);
        await using (var db = CreateContext())
            await db.Envios.Where(e => e.Id == roto).ExecuteUpdateAsync(x => x.SetProperty(e => e.Destino, "a@inditec.example, b@inditec.example"), cancellationToken: TestContext.Current.CancellationToken);
        await EnvioAsync("Galandor", "talento@galandor.example");

        Assert.Equal("seleccion@inditec.example", (await servicio.CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!.Para);
    }

    [Fact]
    public async Task Crear_ConUnoQueOcupa_Da409EnvioActivoConSuIdYNoCreaOtro()
    {
        var p = await PreparadaAsync();
        var primero = (await Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken));

        Es409(error, CodigosEnvio.Activo, ReglasEnvio.MensajeActivo);
        Assert.Equal(primero.Id, error.Extensiones!["envioActivoId"]);
        Assert.Single(await EnviosAsync());
    }

    [Fact]
    public async Task Crear_SiOtraPeticionLoCreaEntreMedias_Da409EnvioActivoConElSuyo()
    {
        var p = await PreparadaAsync();
        var otro = 0;
        var servicio = Servicio(FactoryAntesDeGuardar(async () => otro = (await Servicio().CrearAsync(p.CandidaturaId, PorCorreo))!.Id));

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => servicio.CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken));

        Es409(error, CodigosEnvio.Activo, ReglasEnvio.MensajeActivo);
        Assert.Equal(otro, error.Extensiones!["envioActivoId"]);
        Assert.Equal([otro], (await EnviosAsync()).Select(e => e.Id));
    }

    [Fact]
    public async Task Crear_SinCanalOSinCandidatura_400ONull()
    {
        var p = await PreparadaAsync();

        var error = await Assert.ThrowsAsync<ValidacionException>(() => Servicio().CrearAsync(p.CandidaturaId, new CrearEnvioRequest(null), TestContext.Current.CancellationToken));

        Assert.Equal((EnviosService.MensajeSinCanal, "canal"), (error.Message, error.Campo));
        Assert.Null(await Servicio().CrearAsync(999, PorCorreo, TestContext.Current.CancellationToken));
        Assert.Empty(await EnviosAsync());
    }

    // ---------------------------------------------------------------- adjuntos

    [Fact]
    public async Task Crear_ConElPdfCambiadoTrasLaRevision_Da409AdjuntoCambiado()
    {
        var p = await PreparadaAsync();
        var nombre = $"CV_Ana_Ejemplo_NET_Inditec_{p.CandidaturaId}.pdf";
        Escribir($"{CarpetaSemana}/{nombre}", Pdf("cv retocado en Word"));

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken));

        Es409(error, CodigosEnvio.AdjuntoCambiado, $"«{nombre}» ha cambiado desde que se revisó: no se envía un PDF distinto del " +
                                                   "revisado. Vuelve a dejarlo como estaba o prepara la candidatura otra vez.");
        Assert.Empty(await EnviosAsync());
    }

    [Fact]
    public async Task Crear_SiLaCartaHaCambiado_BorradorSoloConElCvYUnAvisoQueLoDice()
    {
        var p = await PreparadaAsync();
        var carta = $"Carta_Presentacion_Ana_Ejemplo_Inditec_{p.CandidaturaId}.pdf";
        Escribir($"{CarpetaSemana}/{carta}", Pdf("carta retocada"));

        var dto = (await Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;

        Assert.Equal([p.CvId], dto.Adjuntos.Select(a => a.DocumentoId));
        Assert.Equal([p.CvId, p.CartaId!.Value], dto.AdjuntosDisponibles.Select(a => a.DocumentoId));
        Assert.Equal([$"La carta no va adjunta: «{carta}» ha cambiado desde que se revisó: no se envía un PDF distinto del revisado. " +
                      "Vuelve a dejarlo como estaba o prepara la candidatura otra vez.", EnviosService.AvisoSoloACuentaConectada], dto.Avisos);
        Assert.EndsWith("Adjunto mi CV.\n\nQuedo a vuestra disposición.\n\nUn saludo,\nAna Ejemplo", dto.Cuerpo);
    }

    [Fact]
    public async Task Crear_SiConLaCartaSePasaDelMaximo_BorradorSoloConElCvYUnAviso()
    {
        _opciones.MaximoAdjuntosBytes = 30;
        var p = await PreparadaAsync();

        var dto = (await Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;

        Assert.Equal([p.CvId], dto.Adjuntos.Select(a => a.DocumentoId));
        Assert.Equal(["La carta no va adjunta: con ella los adjuntos ocuparían 0 MB y el máximo son 0 MB.", EnviosService.AvisoSoloACuentaConectada],
            dto.Avisos);
        Assert.Equal([p.CvId], Assert.Single(await EnviosAsync()).LeerAdjuntos().Select(a => a.DocumentoId));
    }

    // ---------------------------------------------------------------- editar

    [Fact]
    public async Task Editar_QuitarLaCartaYCambiarElTexto_GuardaConLaCuentaDeAhoraYUnResumenNuevo()
    {
        var p = await PreparadaAsync();
        var servicio = Servicio();
        var creado = (await servicio.CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;
        _conexion.Actual = new EstadoCorreo(EstadoConexionCorreo.Conectado, Cuenta: "Otra.Cuenta@Outlook.example", Nombre: "Otra");

        var dto = (await servicio.EditarAsync(creado.Id,
            new EditarCorreoEnvioRequest(" RRHH@Inditec.example ", "Mi candidatura", "Hola:\r\nAdjunto mi CV.", [p.CvId, p.CvId], creado.HashResumen.ToUpperInvariant()), TestContext.Current.CancellationToken))!;

        var cv = new AdjuntoEnvio(p.CvId, $"CV_Ana_Ejemplo_NET_Inditec_{p.CandidaturaId}.pdf", Pdf("cv").Length, Hash(Pdf("cv")));
        Assert.Equal(("rrhh@inditec.example", "Mi candidatura", "Hola:\nAdjunto mi CV.", "otra.cuenta@outlook.example"),
            (dto.Para, dto.Asunto, dto.Cuerpo, dto.CuentaRemitente));
        Assert.Equal([new AdjuntoEnvioDto(cv.DocumentoId, cv.Nombre, cv.Bytes, TipoAdjunto.Cv)], dto.Adjuntos);
        // La carta ya no va, pero se puede volver a poner.
        Assert.Equal([dto.Adjuntos[0], new AdjuntoEnvioDto(p.CartaId!.Value, $"Carta_Presentacion_Ana_Ejemplo_Inditec_{p.CandidaturaId}.pdf",
            Pdf("carta").Length, TipoAdjunto.Carta)], dto.AdjuntosDisponibles);
        Assert.Equal(ResumenEnvio.Hash("otra.cuenta@outlook.example", "rrhh@inditec.example", "Mi candidatura", "Hola:\nAdjunto mi CV.", [cv]), dto.HashResumen);
        Assert.Equal((dto.HashResumen, "rrhh@inditec.example"), (Assert.Single(await EnviosAsync()).HashResumen, Assert.Single(await EnviosAsync()).Destino));

        // Y vuelve a ponerla, ya sin cuenta conectada.
        _conexion.Actual = EstadoCorreo.Desconectado;
        var otraVez = (await servicio.EditarAsync(dto.Id, new EditarCorreoEnvioRequest("", "Mi candidatura", "Hola", [p.CartaId!.Value, p.CvId], dto.HashResumen), TestContext.Current.CancellationToken))!;
        Assert.Equal([p.CvId, p.CartaId.Value], otraVez.Adjuntos.Select(a => a.DocumentoId));
        Assert.Equal(((string?)null, ""), (otraVez.CuentaRemitente, otraVez.Para));
    }

    [Fact]
    public async Task Obtener_CadaAdjuntoDiceSiEsElCvOLaCarta_YNullSiElDocumentoYaNoEstaEnLaFicha()
    {
        var p = await PreparadaAsync();
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;
        var json = JsonSerializer.Serialize(creado.Adjuntos.Select(a => a.Tipo),
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } });
        await using (var db = CreateContext())
            await db.Documentos.Where(d => d.Id == p.CartaId).ExecuteDeleteAsync(cancellationToken: TestContext.Current.CancellationToken);

        var dto = (await Servicio().ObtenerAsync(creado.Id, TestContext.Current.CancellationToken))!;

        Assert.Equal("""["Cv","Carta"]""", json);
        Assert.Equal([TipoAdjunto.Cv, null], dto.Adjuntos.Select(a => a.Tipo));
        Assert.Equal([TipoAdjunto.Cv], dto.AdjuntosDisponibles.Select(a => a.Tipo));
    }

    [Theory]
    [InlineData("carta", LectorAdjuntos.MensajeSinCv)]
    [InlineData("ajeno", LectorAdjuntos.MensajeAdjuntosNoValidos)]
    [InlineData("ninguno", LectorAdjuntos.MensajeSinCv)]
    public async Task Editar_SinElCvOConUnDocumentoQueNoEsDeLaPreparacion_400EnAdjuntosIdsSinCambiarNada(string adjuntos, string mensaje)
    {
        var p = await PreparadaAsync();
        var ajena = await PreparadaAsync(empresa: "Galandor");
        var servicio = Servicio();
        var creado = (await servicio.CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;
        int[] ids = adjuntos switch { "carta" => [p.CartaId!.Value], "ajeno" => [p.CvId, ajena.CvId], _ => [] };

        var error = await Assert.ThrowsAsync<ValidacionException>(() =>
            servicio.EditarAsync(creado.Id, new EditarCorreoEnvioRequest("", "Asunto", "Cuerpo", ids, creado.HashResumen), TestContext.Current.CancellationToken));

        Assert.Equal((mensaje, "adjuntosIds"), (error.Message, error.Campo));
        Assert.Equal(creado.HashResumen, Assert.Single(await EnviosAsync()).HashResumen);
    }

    [Fact]
    public async Task Editar_ConUnCampoQueNoVale_400EnSuCampoSinCambiarNada()
    {
        var p = await PreparadaAsync();
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;

        var error = await Assert.ThrowsAsync<ValidacionException>(() => Servicio().EditarAsync(creado.Id,
            new EditarCorreoEnvioRequest("rrhh@inditec.example, otro@inditec.example", "Asunto", "Cuerpo", [p.CvId], creado.HashResumen), TestContext.Current.CancellationToken));

        Assert.Equal((ValidacionCorreo.MensajeDestinoNoValido, "para"), (error.Message, error.Campo));
        Assert.Equal((creado.HashResumen, ""), (Assert.Single(await EnviosAsync()).HashResumen, Assert.Single(await EnviosAsync()).Destino));
    }

    [Fact]
    public async Task Editar_ConOtroResumen_Da409ResumenCambiadoSinCambiarNada()
    {
        var p = await PreparadaAsync();
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => Servicio().EditarAsync(creado.Id,
            new EditarCorreoEnvioRequest("rrhh@inditec.example", "Asunto", "Cuerpo", [p.CvId], new string('0', 64)), TestContext.Current.CancellationToken));

        Es409(error, CodigosEnvio.ResumenCambiado, EnviosService.MensajeResumenCambiado);
        Assert.Equal((creado.HashResumen, ""), (Assert.Single(await EnviosAsync()).HashResumen, Assert.Single(await EnviosAsync()).Destino));
    }

    [Fact]
    public async Task Editar_SiOtraPestanaLoEditaEntreMedias_Da409ResumenCambiadoYQuedaLoDeLaOtra()
    {
        var p = await PreparadaAsync();
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;
        var deLaOtra = "";
        var servicio = Servicio(FactoryAntesDeGuardar(async () => deLaOtra = (await Servicio().EditarAsync(creado.Id,
            new EditarCorreoEnvioRequest("otra@inditec.example", "Asunto", "Cuerpo", [p.CvId], creado.HashResumen)))!.HashResumen));

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => servicio.EditarAsync(creado.Id,
            new EditarCorreoEnvioRequest("rrhh@inditec.example", "Asunto", "Cuerpo", [p.CvId], creado.HashResumen), TestContext.Current.CancellationToken));

        Es409(error, CodigosEnvio.ResumenCambiado, EnviosService.MensajeResumenCambiado);
        Assert.Equal((deLaOtra, "otra@inditec.example"), (Assert.Single(await EnviosAsync()).HashResumen, Assert.Single(await EnviosAsync()).Destino));
    }

    [Fact]
    public async Task Editar_SinCambiarNadaMientrasSeEmpiezaAEnviar_Da409EnvioNoEditableSinTocarlo()
    {
        var p = await PreparadaAsync();
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;
        var conDestino = (await Servicio().EditarAsync(creado.Id,
            new EditarCorreoEnvioRequest(Cuenta, creado.Asunto, creado.Cuerpo, [p.CvId, p.CartaId!.Value], creado.HashResumen), TestContext.Current.CancellationToken))!;
        // Justo después de leer el borrador, otra pestaña pulsa «Enviar correo»; esta guarda lo mismo que había.
        var servicio = Servicio(FactoryAntesDeConsultar("FROM \"Documentos\"", () => PasarAEnviandoAsync(creado.Id)));

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => servicio.EditarAsync(creado.Id,
            new EditarCorreoEnvioRequest(Cuenta, creado.Asunto, creado.Cuerpo, [p.CvId, p.CartaId.Value], conDestino.HashResumen), TestContext.Current.CancellationToken));

        Es409(error, CodigosEnvio.NoEditable, Envio.MensajeNoEditable);
        var guardado = Assert.Single(await EnviosAsync());
        Assert.Equal((EstadoEnvio.Enviando, conDestino.HashResumen), (guardado.Estado, guardado.HashResumen));
    }

    [Fact]
    public async Task Editar_ConLaPreparacionDeOtraCandidatura_Da409SinPreparacionListaYNoLeeSusAdjuntos()
    {
        var suya = await PreparadaAsync();
        var otra = await PreparadaAsync(empresa: "Galandor");
        int id;
        await using (var db = CreateContext())
        {
            // La clave foránea lo admite: un envío de la candidatura «suya» que apunta a la preparación de «otra».
            var envio = Envio.Nuevo(suya.CandidaturaId, otra.PreparacionId, Cuenta, "", "Asunto", "Cuerpo",
                [new AdjuntoEnvio(otra.CvId, "CV.pdf", 1, new string('a', 64))], AhoraInicial);
            db.Envios.Add(envio);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            id = envio.Id;
        }
        var antes = Assert.Single(await EnviosAsync()).HashResumen;

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => Servicio().EditarAsync(id,
            new EditarCorreoEnvioRequest("rrhh@inditec.example", "Asunto", "Cuerpo", [otra.CvId], antes), TestContext.Current.CancellationToken));

        Es409(error, CodigosEnvio.SinPreparacionLista, ReglasEnvio.MensajeSinPreparacionLista);
        Assert.Empty((await Servicio().ObtenerAsync(id, TestContext.Current.CancellationToken))!.AdjuntosDisponibles);
        Assert.Equal((antes, ""), (Assert.Single(await EnviosAsync()).HashResumen, Assert.Single(await EnviosAsync()).Destino));
    }

    // ---------------------------------------------------------------- cancelar

    [Fact]
    public async Task Cancelar_DescartaElBorradorDejaCrearOtroYUnoDescartadoYaNoSeEditaNiSeDescarta()
    {
        var p = await PreparadaAsync();
        var servicio = Servicio();
        var creado = (await servicio.CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;
        Reloj.Avanzar(TimeSpan.FromMinutes(5));

        var dto = (await servicio.CancelarAsync(creado.Id, TestContext.Current.CancellationToken))!;

        Assert.Equal((EstadoEnvio.Cancelada, AhoraInicial.AddMinutes(5), false, false, false), (dto.Estado, dto.FechaEstado, dto.PuedeEditar, dto.PuedeConfirmar, dto.PuedeCancelar));
        Assert.Empty(dto.Avisos);
        Es409(await Assert.ThrowsAsync<ReglaNegocioException>(() => servicio.CancelarAsync(creado.Id, TestContext.Current.CancellationToken)), CodigosEnvio.NoEditable, Envio.MensajeNoEditable);
        Es409(await Assert.ThrowsAsync<ReglaNegocioException>(() => servicio.EditarAsync(creado.Id,
            new EditarCorreoEnvioRequest("", "Asunto", "Cuerpo", [p.CvId], creado.HashResumen), TestContext.Current.CancellationToken)), CodigosEnvio.NoEditable, Envio.MensajeNoEditable);
        var nuevo = (await servicio.CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;
        Assert.Equal([EstadoEnvio.Cancelada, EstadoEnvio.EsperaTuOk], (await EnviosAsync()).Select(e => e.Estado));
        Assert.Equal([nuevo.Id, creado.Id], (await servicio.ListarAsync(p.CandidaturaId, TestContext.Current.CancellationToken))!.Select(e => e.Id));
        Assert.Null(await servicio.CancelarAsync(999, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Cancelar_UnoSinConfirmar_Da409EnvioNoEditableSinTocarlo()
    {
        var p = await PreparadaAsync();
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;
        await PasarAEnviandoAsync(creado.Id);
        await using (var db = CreateContext())
        {
            var envio = await db.Envios.SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
            envio.DejarSinConfirmar("Outlook no ha contestado.", AhoraInicial);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        Reloj.Avanzar(TimeSpan.FromMinutes(5));

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => Servicio().CancelarAsync(creado.Id, TestContext.Current.CancellationToken));

        Es409(error, CodigosEnvio.NoEditable, Envio.MensajeNoEditable);
        var guardado = Assert.Single(await EnviosAsync());
        Assert.Equal((EstadoEnvio.SinConfirmar, "Outlook no ha contestado.", AhoraInicial), (guardado.Estado, guardado.Error, guardado.FechaEstado));
    }

    [Fact]
    public async Task Cancelar_SiOtraPestanaLoEditaEntreMedias_SeDescartaIgual()
    {
        var p = await PreparadaAsync();
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;
        var servicio = Servicio(FactoryAntesDeGuardar(() => Servicio().EditarAsync(creado.Id,
            new EditarCorreoEnvioRequest("rrhh@inditec.example", "Asunto", "Cuerpo", [p.CvId], creado.HashResumen))));

        var dto = (await servicio.CancelarAsync(creado.Id, TestContext.Current.CancellationToken))!;

        Assert.Equal((EstadoEnvio.Cancelada, "rrhh@inditec.example"), (dto.Estado, dto.Para));
        Assert.Equal(EstadoEnvio.Cancelada, Assert.Single(await EnviosAsync()).Estado);
    }

    [Fact]
    public async Task Cancelar_SiEmpiezaAEnviarseEntreMedias_Da409EnvioNoEditableSinTocarlo()
    {
        var p = await PreparadaAsync();
        var creado = (await Servicio().CrearAsync(p.CandidaturaId, PorCorreo, TestContext.Current.CancellationToken))!;
        var servicio = Servicio(FactoryAntesDeGuardar(() => PasarAEnviandoAsync(creado.Id)));
        Reloj.Avanzar(TimeSpan.FromMinutes(5));

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => servicio.CancelarAsync(creado.Id, TestContext.Current.CancellationToken));

        Es409(error, CodigosEnvio.NoEditable, Envio.MensajeNoEditable);
        var guardado = Assert.Single(await EnviosAsync());
        Assert.Equal((EstadoEnvio.Enviando, AhoraInicial), (guardado.Estado, guardado.FechaEstado));
    }
}
