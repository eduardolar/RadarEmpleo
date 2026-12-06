using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Movil;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="DispositivosMovilService"/>: el código del QR (un solo uso, 10 minutos, uno a la vez), el token (solo su hash
/// en la BD), la validación, el último uso y desvincular.
/// </summary>
public class DispositivosMovilServiceTests : ArnesSqliteTests
{
    private const string Direccion = "radar-pc.tail0000.ts.net";

    private readonly DispositivosMovilService _servicio;
    private readonly RegistroEnMemoria<DispositivosMovilService> _registro = new();

    public DispositivosMovilServiceTests()
    {
        _servicio = Nuevo(Direccion);
    }

    private DispositivosMovilService Nuevo(string? direccion, TestDbContextFactory? factory = null) =>
        new(factory ?? Factory, Reloj, Microsoft.Extensions.Options.Options.Create(new OpcionesMovil { DireccionRemota = direccion }), _registro);

    private async Task<DateTime?> UltimoUso()
    {
        await using var db = CreateContext();
        return (await db.DispositivosMovil.SingleAsync()).UltimoUso;
    }

    private static string Codigo(VinculoMovilDto vinculo)
    {
        const string prefijo = $"https://{Direccion}/vincular#c=";
        Assert.StartsWith(prefijo, vinculo.Url, StringComparison.Ordinal);
        return vinculo.Url[prefijo.Length..];
    }

    private async Task<ReglaNegocioException> CanjeFallido(string? codigo) =>
        await Assert.ThrowsAsync<ReglaNegocioException>(() => _servicio.CanjearAsync(codigo));

    [Fact]
    public async Task CrearVinculoYCanjear_GuardaSoloElHashDelToken()
    {
        var vinculo = _servicio.CrearVinculo("  Móvil de Ana ");
        var codigo = Codigo(vinculo);
        Assert.True(ReglasMovil.FormatoValido(codigo));
        Assert.Equal(AhoraInicial.AddMinutes(10), vinculo.Caduca);

        var movil = await _servicio.CanjearAsync(codigo);

        Assert.Equal("Móvil de Ana", movil.Nombre);
        Assert.True(ReglasMovil.FormatoValido(movil.Token));
        Assert.NotEqual(codigo, movil.Token);
        await using var db = CreateContext();
        var fila = Assert.Single(await db.DispositivosMovil.ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal((movil.Id, "Móvil de Ana", ReglasMovil.Hash(movil.Token), AhoraInicial, (DateTime?)null, (DateTime?)null),
            (fila.Id, fila.Nombre, fila.HashToken, fila.FechaAlta, fila.UltimoUso, fila.FechaRevocado));
        Assert.Equal(movil.Id, await _servicio.ValidarAsync(movil.Token, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Canjear_DosVeces_LaSegundaDiceQueYaSeHaUsado()
    {
        var codigo = Codigo(_servicio.CrearVinculo("Móvil"));
        await _servicio.CanjearAsync(codigo);

        var error = await CanjeFallido(codigo);

        Assert.Equal((DispositivosMovilMensajes.CodigoUsado, CodigosMovil.CodigoUsado), (error.Message, error.Codigo));
        Assert.Equal(["Intento fallido de vincular un móvil: CodigoUsado."], _registro.Mensajes);
        await using var db = CreateContext();
        Assert.Equal(1, await db.DispositivosMovil.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Si no se puede guardar el móvil (la BD está bloqueada), el código no se gasta: el móvil puede reintentarlo.</summary>
    [Fact]
    public async Task Canjear_SiNoSePuedeGuardarElMovil_ElCodigoSigueValiendo()
    {
        var servicio = Nuevo(Direccion, FactoryAntesDeGuardar(() => throw new SqliteException("database is locked", 5)));
        var codigo = Codigo(servicio.CrearVinculo("Móvil de Ana"));

        await Assert.ThrowsAsync<SqliteException>(() => servicio.CanjearAsync(codigo));
        await using (var db = CreateContext())
            Assert.Equal(0, await db.DispositivosMovil.CountAsync(cancellationToken: TestContext.Current.CancellationToken));

        var movil = await servicio.CanjearAsync(codigo);

        Assert.Equal("Móvil de Ana", movil.Nombre);
        Assert.Equal(movil.Id, await servicio.ValidarAsync(movil.Token, TestContext.Current.CancellationToken));
        Assert.Equal(CodigosMovil.CodigoUsado, (await Assert.ThrowsAsync<ReglaNegocioException>(() => servicio.CanjearAsync(codigo))).Codigo);
    }

    /// <summary>
    /// El móvil ya vinculado escanea un QR nuevo y manda su token de antes: ese vínculo se da de baja en el mismo canje y
    /// los demás móviles siguen igual. Un token que no es de nadie (o ya desvinculado) no impide el canje.
    /// </summary>
    [Fact]
    public async Task Canjear_ConElTokenAnterior_DesvinculaEseMovil_YNingunOtro()
    {
        var ana = await _servicio.CanjearAsync(Codigo(_servicio.CrearVinculo("Móvil de Ana")));
        var luis = await _servicio.CanjearAsync(Codigo(_servicio.CrearVinculo("Móvil de Luis")));
        Reloj.Avanzar(TimeSpan.FromHours(1));

        var nuevo = await _servicio.CanjearAsync(Codigo(_servicio.CrearVinculo("Móvil de Ana (nuevo)")), ana.Token);

        Assert.Null(await _servicio.ValidarAsync(ana.Token, TestContext.Current.CancellationToken));
        Assert.Equal(nuevo.Id, await _servicio.ValidarAsync(nuevo.Token, TestContext.Current.CancellationToken));
        Assert.Equal(luis.Id, await _servicio.ValidarAsync(luis.Token, TestContext.Current.CancellationToken));
        await using (var db = CreateContext())
        {
            Assert.Equal([(ana.Id, (DateTime?)AhoraInicial.AddHours(1)), (luis.Id, null), (nuevo.Id, null)],
                (await db.DispositivosMovil.OrderBy(d => d.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken)).Select(d => (d.Id, d.FechaRevocado)));
        }

        // Con el token ya desvinculado, uno que no es de nadie o uno mal formado, el canje sale igual y no toca a nadie más.
        foreach (var anterior in new[] { ana.Token, "abcdefghijklmnopqrstuvwxyzABCDEFGHIJ0123-_6", "no es un token" })
            await _servicio.CanjearAsync(Codigo(_servicio.CrearVinculo("Otro")), anterior);
        await using (var db = CreateContext())
        {
            Assert.Equal(AhoraInicial.AddHours(1), (await db.DispositivosMovil.SingleAsync(d => d.Id == ana.Id, cancellationToken: TestContext.Current.CancellationToken)).FechaRevocado);
            Assert.Equal(5, await db.DispositivosMovil.CountAsync(d => d.FechaRevocado == null, cancellationToken: TestContext.Current.CancellationToken));
        }
    }

    /// <summary>Si el móvil nuevo no se puede guardar, el de antes sigue vinculado: la baja va en la misma transacción.</summary>
    [Fact]
    public async Task Canjear_ConElTokenAnterior_SiNoSePuedeGuardar_ElAnteriorSigueValiendo()
    {
        var ana = await _servicio.CanjearAsync(Codigo(_servicio.CrearVinculo("Móvil de Ana")));
        var servicio = Nuevo(Direccion, FactoryAntesDeGuardar(() => throw new SqliteException("database is locked", 5)));

        await Assert.ThrowsAsync<SqliteException>(() => servicio.CanjearAsync(Codigo(servicio.CrearVinculo("Móvil de Ana")), ana.Token));

        Assert.Equal(ana.Id, await _servicio.ValidarAsync(ana.Token, TestContext.Current.CancellationToken));
        await using var db = CreateContext();
        Assert.Equal([(ana.Id, (DateTime?)null)], (await db.DispositivosMovil.ToListAsync(cancellationToken: TestContext.Current.CancellationToken)).Select(d => (d.Id, d.FechaRevocado)));
    }

    [Fact]
    public async Task Canjear_A9MinutosY59Vale_YALos10HaCaducado()
    {
        var primero = Codigo(_servicio.CrearVinculo("Móvil"));
        Reloj.Avanzar(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));
        await _servicio.CanjearAsync(primero);

        var segundo = Codigo(_servicio.CrearVinculo("Otro"));
        Reloj.Avanzar(TimeSpan.FromMinutes(10));
        var error = await CanjeFallido(segundo);

        Assert.Equal((DispositivosMovilMensajes.CodigoCaducado, CodigosMovil.CodigoCaducado), (error.Message, error.Codigo));
        Assert.Equal(["Intento fallido de vincular un móvil: CodigoCaducado."], _registro.Mensajes);
        await using var db = CreateContext();
        Assert.Equal(["Móvil"], await db.DispositivosMovil.Select(d => d.Nombre).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UnCodigoNuevo_DejaSinValorElAnterior()
    {
        var anterior = Codigo(_servicio.CrearVinculo("Móvil"));
        var nuevo = Codigo(_servicio.CrearVinculo("Móvil"));

        var error = await CanjeFallido(anterior);

        Assert.Equal((DispositivosMovilMensajes.CodigoNoValido, CodigosMovil.CodigoNoValido), (error.Message, error.Codigo));
        Assert.Equal("Móvil", (await _servicio.CanjearAsync(nuevo)).Nombre);
        // El aviso dice el motivo, nunca el código.
        Assert.Equal(["Intento fallido de vincular un móvil: CodigoNoValido."], _registro.Mensajes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no-es-un-codigo")]
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJ0123-_6")]
    public async Task Canjear_SinCodigoPendienteOConOtro_NoVale(string? codigo)
    {
        Assert.Equal(CodigosMovil.CodigoNoValido, (await CanjeFallido(codigo)).Codigo);
        _servicio.CrearVinculo("Móvil");
        Assert.Equal(CodigosMovil.CodigoNoValido, (await CanjeFallido(codigo)).Codigo);
        Assert.Equal(Enumerable.Repeat("Intento fallido de vincular un móvil: CodigoNoValido.", 2), _registro.Mensajes);
    }

    /// <summary>
    /// Tras 5 códigos bien formados que no valen en un minuto, lo que no vale da 429 hasta que pasa la ventana (también el
    /// bueno ya usado), con un solo aviso en el log; los mal formados no cuentan. El bueno y vigente se canjea igual: unos
    /// códigos falsos no impiden vincular.
    /// </summary>
    [Fact]
    public async Task Canjear_TrasCincoCodigosQueNoValen_DemasiadosIntentos_PeroElBuenoVale_YLosMalFormadosNoCuentan()
    {
        var codigo = Codigo(_servicio.CrearVinculo("Móvil de Ana"));
        for (var i = 0; i < 10; i++) Assert.Equal(CodigosMovil.CodigoNoValido, (await CanjeFallido("no-es-un-codigo")).Codigo);
        for (var i = 0; i < LimiteCanjear.PorMinuto; i++)
            Assert.Equal(CodigosMovil.CodigoNoValido, (await CanjeFallido(new string((char)('a' + i), ReglasMovil.LargoSecreto))).Codigo);
        Reloj.Avanzar(TimeSpan.FromSeconds(20));

        var avisosAntes = _registro.Mensajes.Count;
        var demasiados = await Assert.ThrowsAsync<DemasiadosIntentosException>(() => _servicio.CanjearAsync(new string('z', ReglasMovil.LargoSecreto)));
        await Assert.ThrowsAsync<DemasiadosIntentosException>(() => _servicio.CanjearAsync(new string('y', ReglasMovil.LargoSecreto)));
        Assert.Equal((DispositivosMovilMensajes.DemasiadosIntentos, TimeSpan.FromSeconds(40)), (demasiados.Message, demasiados.Espera));

        Assert.Equal("Móvil de Ana", (await _servicio.CanjearAsync(codigo)).Nombre);
        // Ya usado, con el límite agotado: 429 como cualquier otro que no vale, sin decir que era el bueno.
        await Assert.ThrowsAsync<DemasiadosIntentosException>(() => _servicio.CanjearAsync(codigo));

        // El aviso del bloqueo, una sola vez aunque se rechacen tres.
        Assert.Equal(["Canje rechazado: demasiados intentos fallidos de vincular un móvil."], _registro.Mensajes.Skip(avisosAntes));
        await using (var db = CreateContext())
            Assert.Equal(["Móvil de Ana"], await db.DispositivosMovil.Select(d => d.Nombre).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));

        Reloj.Avanzar(TimeSpan.FromSeconds(40));
        Assert.Equal(CodigosMovil.CodigoUsado, (await CanjeFallido(codigo)).Codigo);
    }

    /// <summary>
    /// Con el límite agotado, el código bueno pero caducado no se canjea: 429 como los demás (no dice que era el bueno).
    /// </summary>
    [Fact]
    public async Task Canjear_ConElLimiteAgotado_ElBuenoCaducadoDa429()
    {
        var codigo = Codigo(_servicio.CrearVinculo("Móvil de Ana"));
        Reloj.Avanzar(ReglasMovil.VigenciaCodigo);
        for (var i = 0; i < LimiteCanjear.PorMinuto; i++)
            Assert.Equal(CodigosMovil.CodigoNoValido, (await CanjeFallido(new string((char)('a' + i), ReglasMovil.LargoSecreto))).Codigo);

        await Assert.ThrowsAsync<DemasiadosIntentosException>(() => _servicio.CanjearAsync(codigo));

        await using var db = CreateContext();
        Assert.Equal(0, await db.DispositivosMovil.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Muchos canjes a la vez, uno con el código bueno y los demás con códigos que no valen: el bueno vincula siempre (llegue
    /// antes o después de agotar el límite), nunca hay más de <see cref="LimiteCanjear.PorMinuto"/> fallos (409) y el resto da
    /// 429. Con el reloj del sistema y con uno que va un poco hacia atrás en cada lectura (lo que pasaría si la hora
    /// se leyera fuera del cerrojo y llegara antes la petición que la leyó más tarde).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Canjear_MuchosALaVez_NuncaPasanMasDeCincoFallos(bool relojHaciaAtras)
    {
        IClock reloj = relojHaciaAtras ? new RelojHaciaAtras(AhoraInicial) : new RelojSistema();
        var servicio = new DispositivosMovilService(Factory, reloj,
            Microsoft.Extensions.Options.Options.Create(new OpcionesMovil { DireccionRemota = Direccion }), _registro);
        var bueno = Codigo(servicio.CrearVinculo("Móvil de Ana"));
        const int peticiones = 64;

        var resultados = await Task.WhenAll(Enumerable.Range(0, peticiones).Select(i => Task.Run(async () =>
        {
            try
            {
                // El bueno, hacia la mitad: casi siempre llega con el límite ya agotado.
                await servicio.CanjearAsync(i == peticiones / 2 ? bueno : $"{i:D2}".PadRight(ReglasMovil.LargoSecreto, 'x'));
                return 200;
            }
            catch (ReglaNegocioException)
            {
                return 409;
            }
            catch (DemasiadosIntentosException)
            {
                return 429;
            }
        })));

        Assert.Equal((200, 1, LimiteCanjear.PorMinuto, peticiones - 1 - LimiteCanjear.PorMinuto),
            (resultados[peticiones / 2], resultados.Count(r => r == 200), resultados.Count(r => r == 409), resultados.Count(r => r == 429)));
        Assert.Single(_registro.Mensajes, m => m == "Canje rechazado: demasiados intentos fallidos de vincular un móvil.");
        await using var db = CreateContext();
        Assert.Equal(["Móvil de Ana"], await db.DispositivosMovil.Select(d => d.Nombre).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Un reloj que, en cada lectura, da un milisegundo menos que la anterior.</summary>
    private sealed class RelojHaciaAtras(DateTime inicio) : IClock
    {
        private long _ticks = inicio.Ticks;

        public DateTime AhoraUtc => new(Interlocked.Add(ref _ticks, -TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://radar-pc.tail0000.ts.net")]
    public void CrearVinculo_SinDireccionRemota_Da409(string? direccion)
    {
        var error = Assert.Throws<ReglaNegocioException>(() => Nuevo(direccion).CrearVinculo("Móvil"));

        Assert.Equal((DispositivosMovilMensajes.SinDireccion, CodigosMovil.SinDireccion), (error.Message, error.Codigo));
    }

    /// <summary>Ajustes enseña la dirección tal como irá en el QR, o explica cómo ponerla si falta o no vale.</summary>
    [Theory]
    [InlineData(" Radar-PC.tail0000.ts.net ", "radar-pc.tail0000.ts.net")]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("https://radar-pc.tail0000.ts.net", null)]
    public void Configuracion_DaLaDireccionLimpia_ONullSiNoVale(string? direccion, string? esperada) =>
        Assert.Equal(esperada, Nuevo(direccion).Configuracion().DireccionRemota);

    [Fact]
    public void CrearVinculo_SinNombre_Da400YNoDejaCodigo()
    {
        var error = Assert.Throws<ValidacionException>(() => _servicio.CrearVinculo(" "));

        Assert.Equal("nombre", error.Campo);
    }

    [Fact]
    public async Task Validar_ApuntaElUltimoUsoComoMuchoUnaVezPorMinuto()
    {
        var movil = await _servicio.CanjearAsync(Codigo(_servicio.CrearVinculo("Móvil")));

        await _servicio.ValidarAsync(movil.Token, TestContext.Current.CancellationToken);
        Reloj.Avanzar(TimeSpan.FromSeconds(59));
        await _servicio.ValidarAsync(movil.Token, TestContext.Current.CancellationToken);
        Assert.Equal(AhoraInicial, (await UltimoUso()));

        Reloj.Avanzar(TimeSpan.FromSeconds(1));
        await _servicio.ValidarAsync(movil.Token, TestContext.Current.CancellationToken);
        Assert.Equal(AhoraInicial.AddMinutes(1), await UltimoUso());
    }

    /// <summary>
    /// Otra petición del mismo móvil apunta el uso entre la lectura y la escritura: la condición va en la escritura, así que
    /// no se vuelve a apuntar dentro del mismo minuto.
    /// </summary>
    [Fact]
    public async Task Validar_SiOtraPeticionAcabaDeApuntarElUso_NoLoVuelveAApuntar()
    {
        var movil = await _servicio.CanjearAsync(Codigo(_servicio.CrearVinculo("Móvil")));
        var otraPeticion = AhoraInicial.AddSeconds(-30);
        var servicio = Nuevo(Direccion, FactoryAntesDeEscribir("UPDATE", async () =>
        {
            await using var db = CreateContext();
            await db.DispositivosMovil.ExecuteUpdateAsync(s => s.SetProperty(d => d.UltimoUso, (DateTime?)otraPeticion));
        }));

        Assert.Equal(movil.Id, await servicio.ValidarAsync(movil.Token, TestContext.Current.CancellationToken));

        Assert.Equal(otraPeticion, await UltimoUso());
    }

    /// <summary>Si la BD está bloqueada al apuntar el uso, la petición sigue (el móvil vale) y queda un aviso en el log.</summary>
    [Fact]
    public async Task Validar_ConLaBdBloqueadaAlApuntarElUso_ValeIgualYLoDejaEnElLog()
    {
        var movil = await _servicio.CanjearAsync(Codigo(_servicio.CrearVinculo("Móvil")));
        var servicio = Nuevo(Direccion, FactoryAntesDeEscribir("UPDATE", () => throw new SqliteException("database is locked", 5)));

        Assert.Equal(movil.Id, await servicio.ValidarAsync(movil.Token, TestContext.Current.CancellationToken));

        Assert.Null(await UltimoUso());
        var aviso = Assert.Single(_registro.Mensajes);
        Assert.StartsWith($"No se ha podido apuntar el último uso del móvil {movil.Id}; la petición sigue. Microsoft.Data.Sqlite.SqliteException",
            aviso, StringComparison.Ordinal);
        Assert.DoesNotContain(movil.Token, aviso, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJ0123-_6")]
    public async Task Validar_UnTokenQueNoEsDeNingunMovil_DaNull(string? token)
    {
        await _servicio.CanjearAsync(Codigo(_servicio.CrearVinculo("Móvil")));

        Assert.Null(await _servicio.ValidarAsync(token, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void LosContratosConSecretos_NoLosEnsenanEnToString()
    {
        const string secreto = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJ0123-_6";

        Assert.Equal("CanjearCodigoMovilRequest { Codigo = *** }", new CanjearCodigoMovilRequest(secreto).ToString());
        Assert.Equal("MovilVinculadoDto { Id = 3, Nombre = Móvil de Ana, Token = *** }", new MovilVinculadoDto(3, "Móvil de Ana", secreto).ToString());
        Assert.Equal("VinculoMovilDto { Url = ***, Caduca = 2026-10-27T10:00:00.0000000Z }",
            new VinculoMovilDto($"https://{Direccion}/vincular#c={secreto}", AhoraInicial).ToString());
    }

    [Fact]
    public async Task Desvincular_ElTokenDejaDeValer_YSaleDeLaLista()
    {
        var ana = await _servicio.CanjearAsync(Codigo(_servicio.CrearVinculo("Móvil de Ana")));
        var luis = await _servicio.CanjearAsync(Codigo(_servicio.CrearVinculo("Móvil de Luis")));
        Reloj.Avanzar(TimeSpan.FromHours(1));

        Assert.True(await _servicio.DesvincularAsync(ana.Id));

        Assert.Null(await _servicio.ValidarAsync(ana.Token, TestContext.Current.CancellationToken));
        Assert.Equal(luis.Id, await _servicio.ValidarAsync(luis.Token, TestContext.Current.CancellationToken));
        var lista = await _servicio.ListarAsync();
        Assert.Equal([new DispositivoMovilDto(luis.Id, "Móvil de Luis", AhoraInicial, AhoraInicial.AddHours(1))], lista);
        Assert.False(await _servicio.DesvincularAsync(ana.Id));
        Assert.False(await _servicio.DesvincularAsync(999));
        await using var db = CreateContext();
        Assert.Equal(AhoraInicial.AddHours(1), (await db.DispositivosMovil.SingleAsync(d => d.Id == ana.Id, cancellationToken: TestContext.Current.CancellationToken)).FechaRevocado);
    }
}
