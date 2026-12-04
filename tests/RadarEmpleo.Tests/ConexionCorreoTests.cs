using Microsoft.Extensions.Logging.Abstractions;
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

    public void Dispose()
    {
        foreach (var conexion in _conexiones) conexion.Dispose();
        try { Directory.Delete(_carpeta, recursive: true); } catch (DirectoryNotFoundException) { /* no se llegó a crear */ }
    }

    private string RutaCuenta => Path.Combine(_carpeta, ConexionCorreo.ArchivoCuenta);

    private ConexionCorreo Conexion(string? clientId = "00000000-0000-0000-0000-000000000001", IIdentidadCorreo? identidad = null)
    {
        var conexion = new ConexionCorreo(new OpcionesCorreo { ClientId = clientId, CarpetaToken = _carpeta }, identidad ?? _identidad,
            NullLogger<ConexionCorreo>.Instance);
        _conexiones.Add(conexion);
        return conexion;
    }

    private static readonly EstadoCorreo Conectando = new(EstadoConexionCorreo.Conectando, IdentidadCorreoFalsa.CodigoFijo,
        IdentidadCorreoFalsa.UrlFija, new DateTimeOffset(Ahora, TimeSpan.Zero) + IdentidadCorreoFalsa.Validez);

    private static readonly EstadoCorreo Conectado = new(EstadoConexionCorreo.Conectado, Cuenta: "persona.ejemplo@outlook.com", Nombre: "Persona Ejemplo");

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
        Assert.Equal("""{"direccion":"persona.ejemplo@outlook.com","nombre":"Persona Ejemplo"}""", File.ReadAllText(RutaCuenta));
        var token = await conexion.TokenAsync(CancellationToken.None);
        Assert.Equal(new TokenCorreo(IdentidadCorreoFalsa.TokenFijo, "persona.ejemplo@outlook.com"), token);
        Assert.Equal("TokenCorreo { Cuenta = persona.ejemplo@outlook.com }", token.ToString());
        Assert.Equal([ConexionCorreo.ArchivoCuenta], Directory.GetFiles(_carpeta).Select(Path.GetFileName));
    }

    [Fact]
    public async Task AlArrancar_ConCuentaApuntadaEstaConectado_YSiNoSeEntiendeDesconectado()
    {
        Directory.CreateDirectory(_carpeta);
        File.WriteAllText(RutaCuenta, """{"direccion":"otra@hotmail.com","nombre":null}""");
        Assert.Equal(new EstadoCorreo(EstadoConexionCorreo.Conectado, Cuenta: "otra@hotmail.com"), Conexion().Estado());

        foreach (var roto in new[] { "{", "null", """{"direccion":"  "}""", "[]" })
        {
            File.WriteAllText(RutaCuenta, roto);
            Assert.Equal(EstadoCorreo.Desconectado, Conexion().Estado());
        }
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
        Assert.Equal(Conectado with { Estado = EstadoConexionCorreo.Caducado, Motivo = ConexionCorreo.MotivoCaducado }, conexion.Estado());
        await Assert.ThrowsAsync<ReglaNegocioException>(() => conexion.TokenAsync(CancellationToken.None));

        _identidad.Caducada = false;
        Assert.Equal(Conectando, await conexion.EmpezarAsync(CancellationToken.None));
        await EsperarEstado(conexion, EstadoConexionCorreo.Conectado);
        Assert.Equal(IdentidadCorreoFalsa.TokenFijo, (await conexion.TokenAsync(CancellationToken.None)).TokenAcceso);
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

    /// <summary>Microsoft que falla de una forma que nadie ha previsto.</summary>
    private sealed class IdentidadQueRevienta : IIdentidadCorreo
    {
        public Task<CuentaCorreo> ConectarAsync(Func<CodigoDispositivo, Task> alTenerCodigo, CancellationToken cancelacion) =>
            throw new InvalidOperationException("token=secreto");

        public Task<string?> TokenSilenciosoAsync(CancellationToken cancelacion) => Task.FromResult<string?>(null);

        public Task QuitarAsync(CancellationToken cancelacion) => Task.CompletedTask;
    }
}
