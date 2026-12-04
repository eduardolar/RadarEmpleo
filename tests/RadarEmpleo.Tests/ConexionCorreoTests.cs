using RadarEmpleo.Domain;
using RadarEmpleo.Services.Correo;

namespace RadarEmpleo.Tests;

/// <summary>
/// La máquina de estados de la conexión del correo con <see cref="IdentidadCorreoFalsa"/>: nunca habla con Microsoft y
/// la carpeta del token es temporal.
/// </summary>
public sealed class ConexionCorreoTests : IDisposable
{
    private static readonly DateTime Ahora = new(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);
    private const string Denegado = "No se ha dado permiso a RadarEmpleo (prueba).";

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"radar-correo-tests-{Guid.NewGuid():N}");
    private readonly IdentidadCorreoFalsa _identidad = new(new RelojFijo(Ahora));
    private readonly List<ConexionCorreo> _conexiones = [];
    private readonly RegistroEnMemoria<ConexionCorreo> _log = new();

    public void Dispose()
    {
        foreach (var conexion in _conexiones) conexion.Dispose();
        try { Directory.Delete(_carpeta, recursive: true); } catch (DirectoryNotFoundException) { /* no se llegó a crear */ }
    }

    private string RutaCuenta => Path.Combine(_carpeta, ConexionCorreo.ArchivoCuenta);

    private ConexionCorreo Conexion(string? clientId = "00000000-0000-0000-0000-000000000001", IIdentidadCorreo? identidad = null)
    {
        var conexion = new ConexionCorreo(new OpcionesCorreo { ClientId = clientId, CarpetaToken = _carpeta }, identidad ?? _identidad,
            _log);
        _conexiones.Add(conexion);
        return conexion;
    }

    private static readonly EstadoCorreo Conectando = new(EstadoConexionCorreo.Conectando, IdentidadCorreoFalsa.CodigoFijo,
        IdentidadCorreoFalsa.UrlFija, new DateTimeOffset(Ahora, TimeSpan.Zero) + IdentidadCorreoFalsa.Validez);

    private static readonly EstadoCorreo Conectado = new(EstadoConexionCorreo.Conectado, Cuenta: "persona.ejemplo@outlook.example", Nombre: "Persona Ejemplo");

    private static readonly EstadoCorreo Caducado = Conectado with { Estado = EstadoConexionCorreo.Caducado, Motivo = ConexionCorreo.MotivoCaducado };

    private static Task EsperarEstado(ConexionCorreo conexion, EstadoConexionCorreo estado) =>
        Esperar.HastaAsync(() => conexion.Estado().Estado == estado, $"La conexión no ha llegado a {estado}.");

    private async Task<ConexionCorreo> Conectada()
    {
        var conexion = Conexion();
        await conexion.EmpezarAsync(CancellationToken.None);
        await EsperarEstado(conexion, EstadoConexionCorreo.Conectado);
        return conexion;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SinClientId_EstaSinConfigurarYNoPideNadaAMicrosoft(string? clientId)
    {
        var conexion = Conexion(clientId);

        Assert.Equal(EstadoCorreo.SinConfigurar, conexion.Estado());
        var empezar = await Assert.ThrowsAsync<ReglaNegocioException>(() => conexion.EmpezarAsync(CancellationToken.None));
        var token = await Assert.ThrowsAsync<ReglaNegocioException>(() => conexion.TokenAsync(CancellationToken.None));
        Assert.All([empezar, token], error => Assert.Equal((ConexionCorreo.MensajeSinConfigurar, CodigosCorreo.SinConfigurar), (error.Message, error.Codigo)));
        Assert.Equal(EstadoCorreo.SinConfigurar, await conexion.DesconectarAsync(CancellationToken.None));
        Assert.Equal((0, 0), (_identidad.Conexiones, _identidad.Quitadas));
        Assert.False(Directory.Exists(_carpeta));
    }

    [Fact]
    public async Task Empezar_DaElCodigoUnaSolaVezYAlConfirmarloQuedaConectadoConLaCuentaApuntadaYElToken()
    {
        _identidad.EsperarConfirmacion = true;
        var conexion = Conexion();

        var primero = await conexion.EmpezarAsync(CancellationToken.None);
        var segundo = await conexion.EmpezarAsync(CancellationToken.None);
        Assert.Equal((Conectando, Conectando, 1, false), (primero, segundo, _identidad.Conexiones, File.Exists(RutaCuenta)));

        _identidad.Confirmar();
        await EsperarEstado(conexion, EstadoConexionCorreo.Conectado);

        Assert.Equal(Conectado, conexion.Estado());
        Assert.Equal("""{"direccion":"persona.ejemplo@outlook.example","nombre":"Persona Ejemplo","idCuenta":"id-persona-ejemplo"}""", File.ReadAllText(RutaCuenta));
        var token = await conexion.TokenAsync(CancellationToken.None);
        Assert.Equal(new TokenCorreo(IdentidadCorreoFalsa.TokenFijo, "persona.ejemplo@outlook.example", 1), token);
        Assert.Equal("TokenCorreo { Cuenta = persona.ejemplo@outlook.example }", token.ToString());
        Assert.Equal([ConexionCorreo.ArchivoCuenta], Directory.GetFiles(_carpeta).Select(Path.GetFileName));
    }

    [Fact]
    public async Task AlArrancar_ConCuentaApuntadaEstaConectado_SinIdCaducadoSinPedirTokenYSiNoSeEntiendeDesconectado()
    {
        Directory.CreateDirectory(_carpeta);
        File.WriteAllText(RutaCuenta, """{"direccion":"otra@hotmail.example","nombre":null,"idCuenta":"id-otra"}""");
        Assert.Equal(new EstadoCorreo(EstadoConexionCorreo.Conectado, Cuenta: "otra@hotmail.example"), Conexion().Estado());
        File.WriteAllText(RutaCuenta, """{"direccion":"otra@hotmail.example","nombre":null}""");
        var sinId = Conexion();
        _identidad.ConCuentaGuardada();
        Assert.Equal(new EstadoCorreo(EstadoConexionCorreo.Caducado, Cuenta: "otra@hotmail.example", Motivo: ConexionCorreo.MotivoCaducado), sinId.Estado());
        Assert.Equal(CodigosCorreo.NoConectado, (await Assert.ThrowsAsync<ReglaNegocioException>(() => sinId.TokenAsync(CancellationToken.None))).Codigo);
        Assert.Empty(_identidad.PedidosToken);

        foreach (var roto in new[] { "{", "null", """{"direccion":"  "}""", "[]" })
        {
            File.WriteAllText(RutaCuenta, roto);
            Assert.Equal(EstadoCorreo.Desconectado, Conexion().Estado());
        }
    }

    [Fact]
    public async Task Token_ConDosCuentasEnLaCache_SePideParaLaApuntadaEnCuentaJson()
    {
        Directory.CreateDirectory(_carpeta);
        File.WriteAllText(RutaCuenta, """{"direccion":"segunda@hotmail.example","nombre":"Segunda","idCuenta":"id-segunda"}""");
        _identidad.ConCuentaGuardada("id-primera");
        _identidad.ConCuentaGuardada("id-segunda");

        var token = await Conexion().TokenAsync(CancellationToken.None);

        Assert.Equal(new TokenCorreo(IdentidadCorreoFalsa.TokenFijo, "segunda@hotmail.example", 0), token);
        Assert.Equal(["id-segunda"], _identidad.PedidosToken);
    }

    [Fact]
    public async Task Cancelar_MientrasEsperaElCodigo_QuedaDesconectadoSinCuentaNiTokenYSePuedeEmpezarOtraVez()
    {
        _identidad.EsperarConfirmacion = true;
        var conexion = Conexion();
        Assert.Equal(EstadoCorreo.Desconectado, conexion.Cancelar());
        await conexion.EmpezarAsync(CancellationToken.None);

        Assert.Equal(EstadoCorreo.Desconectado, conexion.Cancelar());
        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => conexion.TokenAsync(CancellationToken.None));
        Assert.Equal((ConexionCorreo.MensajeNoConectado, CodigosCorreo.NoConectado), (error.Message, error.Codigo));
        await Esperar.HastaAsync(() => !_identidad.Esperando, "La identidad falsa sigue esperando el código.");

        Assert.Equal(EstadoCorreo.Desconectado, conexion.Estado());
        Assert.False(File.Exists(RutaCuenta));
        Assert.Equal(Conectando, await conexion.EmpezarAsync(CancellationToken.None));
        Assert.Equal(2, _identidad.Conexiones);
    }

    [Fact]
    public async Task SiMicrosoftDiceQueNo_QuedaEnErrorConElMotivoYSinCuenta()
    {
        _identidad.EsperarConfirmacion = true;
        var conexion = Conexion();
        await conexion.EmpezarAsync(CancellationToken.None);

        _identidad.Fallar(Denegado);
        await EsperarEstado(conexion, EstadoConexionCorreo.Error);

        Assert.Equal(new EstadoCorreo(EstadoConexionCorreo.Error, Motivo: Denegado), conexion.Estado());
        Assert.False(File.Exists(RutaCuenta));
        await Assert.ThrowsAsync<ReglaNegocioException>(() => conexion.TokenAsync(CancellationToken.None));
    }

    [Fact]
    public async Task UnFalloInesperado_QuedaEnErrorSinDecirQueHaPasadoYNoSeQuedaConectando()
    {
        var conexion = Conexion(identidad: new IdentidadQueRevienta());

        var estado = await conexion.EmpezarAsync(CancellationToken.None);

        Assert.Equal(new EstadoCorreo(EstadoConexionCorreo.Error, Motivo: ConexionCorreo.MotivoFalloInesperado), estado);
        Assert.Equal(estado, conexion.Estado());
    }

    [Fact]
    public async Task Cancelar_JustoCuandoMicrosoftDiceQueSi_NoApuntaLaCuentaNiQuedaConectado()
    {
        ConexionCorreo? conexion = null;
        conexion = Conexion(identidad: new IdentidadQueCancelaAlVolver(() => conexion!.Cancelar()));

        await conexion.EmpezarAsync(CancellationToken.None);

        Assert.Equal(EstadoCorreo.Desconectado, conexion.Estado());
        Assert.False(File.Exists(RutaCuenta));
    }

    [Fact]
    public async Task Cancelar_ConElTokenYaEnLaCache_LoQuitaYNoDejaNadaEnLaCarpeta()
    {
        var conexion = Conexion();
        _identidad.AlTenerToken = () => conexion.Cancelar();

        Assert.Equal(Conectando, await conexion.EmpezarAsync(CancellationToken.None));
        await Esperar.HastaAsync(() => _identidad.Quitadas == 1, "No se ha quitado el token del intento cancelado.");

        Assert.Equal(EstadoCorreo.Desconectado, conexion.Estado());
        Assert.Null(await _identidad.TokenSilenciosoAsync(_identidad.Cuenta.IdCuenta!, CancellationToken.None));
        Assert.Empty(Directory.Exists(_carpeta) ? Directory.GetFileSystemEntries(_carpeta) : []);
    }

    [Fact]
    public async Task Desconectar_SinClientId_BorraLoQueQuedaraDeAntes()
    {
        Directory.CreateDirectory(_carpeta);
        File.WriteAllText(RutaCuenta, """{"direccion":"otra@hotmail.example","idCuenta":"id-otra"}""");
        File.WriteAllText(Path.Combine(_carpeta, ConexionCorreo.ArchivoCacheMsal), "cifrado");

        Assert.Equal(EstadoCorreo.SinConfigurar, await Conexion(clientId: null).DesconectarAsync(CancellationToken.None));

        Assert.Empty(Directory.GetFileSystemEntries(_carpeta));
        Assert.Equal(0, _identidad.Quitadas);
    }

    [Fact]
    public async Task ConectadoAlMomento_EmpezarDaElCodigoYLuegoYaNoEmpiezaOtro()
    {
        var conexion = Conexion();

        Assert.Equal(Conectando, await conexion.EmpezarAsync(CancellationToken.None));
        await EsperarEstado(conexion, EstadoConexionCorreo.Conectado);

        Assert.Equal((Conectado, Conectado, 1), (conexion.Estado(), await conexion.EmpezarAsync(CancellationToken.None), _identidad.Conexiones));
    }

    [Fact]
    public async Task Token_Caducado_PasaACaducadoConLaCuentaYSePuedeVolverAConectar()
    {
        var conexion = await Conectada();
        _identidad.Caducada = true;

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => conexion.TokenAsync(CancellationToken.None));

        Assert.Equal((ConexionCorreo.MensajeNoConectado, CodigosCorreo.NoConectado), (error.Message, error.Codigo));
        Assert.Equal(Caducado, conexion.Estado());
        await Assert.ThrowsAsync<ReglaNegocioException>(() => conexion.TokenAsync(CancellationToken.None));
        Assert.Equal(Caducado, Conexion().Estado());

        _identidad.Caducada = false;
        Assert.Equal(Conectando, await conexion.EmpezarAsync(CancellationToken.None));
        await EsperarEstado(conexion, EstadoConexionCorreo.Conectado);
        Assert.Equal(IdentidadCorreoFalsa.TokenFijo, (await conexion.TokenAsync(CancellationToken.None)).TokenAcceso);
    }

    [Fact]
    public async Task Caducar_ConUnTokenDeLaConexionActual_PasaACaducadoYSePuedeVolverAConectar()
    {
        var conexion = await Conectada();
        var token = await conexion.TokenAsync(CancellationToken.None);

        conexion.Caducar(token);

        Assert.Equal(Caducado, conexion.Estado());
        // Queda apuntado en el disco sin el id de MSAL: tras reiniciar sigue Caducado, sin esperar a otro 401.
        Assert.Equal("""{"direccion":"persona.ejemplo@outlook.example","nombre":"Persona Ejemplo","idCuenta":null}""", File.ReadAllText(RutaCuenta));
        Assert.Equal(Caducado, Conexion().Estado());
        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => conexion.TokenAsync(CancellationToken.None));
        Assert.Equal((ConexionCorreo.MensajeNoConectado, CodigosCorreo.NoConectado), (error.Message, error.Codigo));
        Assert.Single(_identidad.PedidosToken);
        Assert.Equal(Conectando, await conexion.EmpezarAsync(CancellationToken.None));
        await EsperarEstado(conexion, EstadoConexionCorreo.Conectado);
        Assert.Equal(Conectado, Conexion().Estado());
    }

    [Fact]
    public async Task Caducar_SiOtraApiYaHaApuntadoOtraConexion_NoPisaSuCuentaJson()
    {
        var conexion = await Conectada();
        var token = await conexion.TokenAsync(CancellationToken.None);
        const string deLaOtra = """{"direccion":"otra@hotmail.example","nombre":"Otra","idCuenta":"id-otra"}""";
        File.WriteAllText(RutaCuenta, deLaOtra);

        conexion.Caducar(token);

        Assert.Equal(Caducado, conexion.Estado());
        Assert.Equal(deLaOtra, File.ReadAllText(RutaCuenta));
        Assert.Contains("No se apunta en cuenta.json que el correo ha caducado: ya apunta otra conexión.", _log.Mensajes);
    }

    [Fact]
    public async Task Caducar_SiNoSePuedeEscribirCuentaJson_QuedaCaducadoEnMemoriaLoDiceElLogYElArchivoSigueEntero()
    {
        var conexion = await Conectada();
        var token = await conexion.TokenAsync(CancellationToken.None);
        var antes = File.ReadAllText(RutaCuenta);
        // Una carpeta donde va el temporal: no se puede abrir para escribir (en Windows y en Linux).
        Directory.CreateDirectory(RutaCuenta + ".tmp");

        conexion.Caducar(token);

        Assert.Equal(Caducado, conexion.Estado());
        Assert.Equal(antes, File.ReadAllText(RutaCuenta));
        Assert.Single(_log.Mensajes, m => m.StartsWith("No se ha podido apuntar en cuenta.json que el correo ha caducado (", StringComparison.Ordinal));
    }

    /// <summary>El 401 de un token de antes de desconectar y volver a conectar la MISMA cuenta no caduca la conexión nueva.</summary>
    [Fact]
    public async Task Caducar_ConUnTokenDeAntesDeReconectarLaMismaCuenta_SigueConectado()
    {
        var conexion = await Conectada();
        var viejo = await conexion.TokenAsync(CancellationToken.None);
        await conexion.DesconectarAsync(CancellationToken.None);
        await conexion.EmpezarAsync(CancellationToken.None);
        await EsperarEstado(conexion, EstadoConexionCorreo.Conectado);

        conexion.Caducar(viejo);

        Assert.Equal(Conectado, conexion.Estado());
        var nuevo = await conexion.TokenAsync(CancellationToken.None);
        Assert.Equal((viejo.Cuenta, viejo.Sesion + 1), (nuevo.Cuenta, nuevo.Sesion));
    }

    /// <summary>
    /// Lo mismo cuando Microsoft dice que el token ha caducado: si mientras se lo pedía se ha vuelto a conectar la misma
    /// cuenta, la conexión nueva sigue Conectado.
    /// </summary>
    [Fact]
    public async Task Token_QueCaducaDespuesDeReconectarLaMismaCuenta_NoCaducaLaConexionNueva()
    {
        var lenta = new IdentidadConTokenLento(_identidad);
        var conexion = Conexion(identidad: lenta);
        await conexion.EmpezarAsync(CancellationToken.None);
        await EsperarEstado(conexion, EstadoConexionCorreo.Conectado);
        var pedido = conexion.TokenAsync(CancellationToken.None);
        await Esperar.HastaAsync(() => lenta.Esperando, "No se ha llegado a pedir el token.");

        await conexion.DesconectarAsync(CancellationToken.None);
        await conexion.EmpezarAsync(CancellationToken.None);
        await EsperarEstado(conexion, EstadoConexionCorreo.Conectado);
        lenta.Soltar();

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => pedido);
        Assert.Equal(CodigosCorreo.NoConectado, error.Codigo);
        Assert.Equal(Conectado, conexion.Estado());
    }

    /// <summary>Conecta y quita con la falsa, pero el token no llega hasta <see cref="Soltar"/>, y llega caducado (null).</summary>
    private sealed class IdentidadConTokenLento(IdentidadCorreoFalsa falsa) : IIdentidadCorreo
    {
        private readonly TaskCompletionSource _suelta = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile bool _esperando;

        public bool Esperando => _esperando;
        public void Soltar() => _suelta.TrySetResult();

        public Task<CuentaCorreo> ConectarAsync(Func<CodigoDispositivo, Task> alTenerCodigo, CancellationToken cancelacion) =>
            falsa.ConectarAsync(alTenerCodigo, cancelacion);

        public async Task<string?> TokenSilenciosoAsync(string idCuenta, CancellationToken cancelacion)
        {
            _esperando = true;
            await _suelta.Task.WaitAsync(cancelacion);
            return null;
        }

        public Task QuitarAsync(CancellationToken cancelacion) => falsa.QuitarAsync(cancelacion);
    }

    [Fact]
    public async Task Empezar_DesdeCaducado_OlvidaLaCuentaDeAntesYSiSeCancelaAlReiniciarEstaDesconectado()
    {
        var conexion = await Conectada();
        _identidad.Caducada = true;
        await Assert.ThrowsAsync<ReglaNegocioException>(() => conexion.TokenAsync(CancellationToken.None));
        _identidad.EsperarConfirmacion = true;

        Assert.Equal(Conectando, await conexion.EmpezarAsync(CancellationToken.None));
        Assert.False(File.Exists(RutaCuenta));
        conexion.Cancelar();

        Assert.Equal(EstadoCorreo.Desconectado, Conexion().Estado());
    }

    [Fact]
    public async Task SiNoSePuedeApuntarLaCuenta_QuedaEnErrorYQuitaElTokenSuelto()
    {
        File.WriteAllText(_carpeta, "un archivo donde debería ir la carpeta");
        try
        {
            var conexion = Conexion();

            await conexion.EmpezarAsync(CancellationToken.None);
            await Esperar.HastaAsync(() => _identidad.Quitadas == 1, "No se ha quitado el token que no se pudo apuntar.");

            Assert.Equal(new EstadoCorreo(EstadoConexionCorreo.Error, Motivo: ConexionCorreo.MotivoCuentaNoGuardada), conexion.Estado());
        }
        finally
        {
            File.Delete(_carpeta);
        }
    }

    [Fact]
    public async Task Token_SinRespuestaDeMicrosoft_DaElMotivoSinCodigoYSigueConectado()
    {
        var conexion = await Conectada();
        _identidad.SinRespuesta = true;

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => conexion.TokenAsync(CancellationToken.None));

        Assert.Equal(("Microsoft no ha contestado (falso).", (string?)null), (error.Message, error.Codigo));
        Assert.Equal(Conectado, conexion.Estado());
    }

    [Fact]
    public async Task Desconectar_QuitaLaCuentaYBorraCuentaJson()
    {
        var conexion = await Conectada();

        Assert.Equal(EstadoCorreo.Desconectado, await conexion.DesconectarAsync(CancellationToken.None));

        Assert.Equal(1, _identidad.Quitadas);
        Assert.False(File.Exists(RutaCuenta));
        Assert.Equal(EstadoCorreo.Desconectado, Conexion().Estado());
        await Assert.ThrowsAsync<ReglaNegocioException>(() => conexion.TokenAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Desconectar_SiNoSePuedeQuitarLaCache_BorraCuentaJsonYLoDice()
    {
        Directory.CreateDirectory(_carpeta);
        File.WriteAllText(RutaCuenta, """{"direccion":"otra@hotmail.example","idCuenta":"id-otra"}""");
        var conexion = Conexion(identidad: new IdentidadQueRevienta());

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => conexion.DesconectarAsync(CancellationToken.None));

        Assert.Equal((IdentidadQueRevienta.SinCache, (string?)null), (error.Message, error.Codigo));
        Assert.False(File.Exists(RutaCuenta));
        Assert.Equal(EstadoCorreo.Desconectado, conexion.Estado());
    }

    [FactSoloWindows("un archivo abierto sin compartir solo impide borrarlo en Windows")]
    public async Task Desconectar_SiCuentaJsonEstaBloqueado_DaUnMensajeClaroSinCambiarElEstado()
    {
        var conexion = await Conectada();

        using (new FileStream(RutaCuenta, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => conexion.DesconectarAsync(CancellationToken.None));
            Assert.Equal((ConexionCorreo.MensajeCuentaNoBorrada, (string?)null), (error.Message, error.Codigo));
        }

        Assert.Equal(Conectado, conexion.Estado());
        Assert.True(File.Exists(RutaCuenta));
    }

    [Fact]
    public void EstadoCorreo_SuTextoNoEnsenaElCodigo() =>
        Assert.Equal("EstadoCorreo { Estado = Conectando, Cuenta = , Motivo =  }", Conectando.ToString());

    [Fact]
    public async Task Desconectar_MientrasConecta_CancelaElIntento()
    {
        _identidad.EsperarConfirmacion = true;
        var conexion = Conexion();
        await conexion.EmpezarAsync(CancellationToken.None);

        Assert.Equal(EstadoCorreo.Desconectado, await conexion.DesconectarAsync(CancellationToken.None));
        await Esperar.HastaAsync(() => !_identidad.Esperando, "La identidad falsa sigue esperando el código.");

        Assert.Equal(EstadoCorreo.Desconectado, conexion.Estado());
        Assert.False(File.Exists(RutaCuenta));
    }

    [Fact]
    public void Opciones_PorDefectoSinConfigurarYConLaCarpetaEnLocalAppData()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
        var temporal = Path.Combine(Path.GetTempPath(), "radar-token");
        var opciones = new OpcionesCorreo();

        Assert.Equal((Path.Combine(local, "RadarEmpleo", "correo"), Path.Combine(local, "RadarEmpleo", "correo"), Path.GetFullPath(temporal)),
            (opciones.CarpetaTokenEfectiva(), new OpcionesCorreo { CarpetaToken = " " }.CarpetaTokenEfectiva(), new OpcionesCorreo { CarpetaToken = temporal }.CarpetaTokenEfectiva()));
        Assert.Equal((false, "https://login.microsoftonline.com/consumers", ProveedorCorreo.Graph, true, 2_621_440, TimeSpan.FromSeconds(60)),
            (opciones.Configurado, opciones.Autoridad, opciones.Proveedor, opciones.SoloACuentaConectada, opciones.MaximoAdjuntosBytes, opciones.TiempoEnvio));
        Assert.Equal(["Mail.Send", "User.Read"], OpcionesCorreo.Permisos);
    }

    /// <summary>Microsoft que falla de una forma que nadie ha previsto, y una caché que no se puede abrir.</summary>
    private sealed class IdentidadQueRevienta : IIdentidadCorreo
    {
        public const string SinCache = "No se ha podido abrir la caché (prueba).";

        public Task<CuentaCorreo> ConectarAsync(Func<CodigoDispositivo, Task> alTenerCodigo, CancellationToken cancelacion) =>
            throw new InvalidOperationException("token=secreto");

        public Task<string?> TokenSilenciosoAsync(string idCuenta, CancellationToken cancelacion) => Task.FromResult<string?>(null);

        public Task QuitarAsync(CancellationToken cancelacion) => throw new ConexionCorreoException(SinCache);
    }

    /// <summary>Microsoft que dice que sí justo cuando Eduardo cancela (<paramref name="alVolver"/>).</summary>
    private sealed class IdentidadQueCancelaAlVolver(Action alVolver) : IIdentidadCorreo
    {
        // Sin dar el código: EmpezarAsync no vuelve hasta que Cancelar lo suelta, ya cancelado.
        public Task<CuentaCorreo> ConectarAsync(Func<CodigoDispositivo, Task> alTenerCodigo, CancellationToken cancelacion)
        {
            alVolver();
            return Task.FromResult(new CuentaCorreo("persona.ejemplo@outlook.example", null, "id-persona-ejemplo"));
        }

        public Task<string?> TokenSilenciosoAsync(string idCuenta, CancellationToken cancelacion) => Task.FromResult<string?>("token");

        public Task QuitarAsync(CancellationToken cancelacion) => Task.CompletedTask;
    }
}
