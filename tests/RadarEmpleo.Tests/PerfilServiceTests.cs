using System.Text;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Perfil;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="PerfilService"/> con el lector de verdad sobre una carpeta temporal: lo que los tests de la API
/// (<c>PerfilApiTests</c>) no miran, que es la carpeta que falta, el perfil vacío o raro y la fecha del archivo.
/// </summary>
public sealed class PerfilServiceTests : IDisposable
{
    private readonly string _carpeta = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"radar-perfil-{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(_carpeta, recursive: true);

    private string RutaPerfil => Path.Combine(_carpeta, RutasCurriculum.ArchivoPerfil);

    private PerfilService Servicio(string? carpeta) => new(new LectorCurriculum(new RutasCurriculum(carpeta)), new EscritorQueNoSeUsa());

    private PerfilService Servicio() => Servicio(_carpeta);

    /// <summary>Lo que diría la API de una petición que no puede editar (el texto lo pone ella).</summary>
    private const string MotivoDePrueba = "Desde aquí no se puede editar.";

    [Fact]
    public async Task Obtener_SinCarpetaConfiguradaOSiNoExiste_DiceQueNoEncuentraLaCarpetaSinLaRuta()
    {
        var noExiste = Path.Combine(_carpeta, "no-existe");

        var sinConfigurar = await Assert.ThrowsAsync<ReglaNegocioException>(() => Servicio(null).ObtenerAsync(motivoNoEditable: MotivoDePrueba, cancelacion: TestContext.Current.CancellationToken));
        var sinCarpeta = await Assert.ThrowsAsync<ReglaNegocioException>(() => Servicio(noExiste).ObtenerAsync(motivoNoEditable: MotivoDePrueba, cancelacion: TestContext.Current.CancellationToken));

        Assert.Equal(RutasCurriculum.MensajeSinCarpeta, sinConfigurar.Message);
        Assert.Equal(RutasCurriculum.MensajeSinCarpeta, sinCarpeta.Message);
        Assert.DoesNotContain(_carpeta, sinCarpeta.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\r\n \r\n")]
    public async Task Obtener_ConElPerfilVacio_DaElTituloPorDefectoSinIntroduccionNiSecciones(string contenido)
    {
        File.WriteAllText(RutaPerfil, contenido);

        var perfil = await Servicio().ObtenerAsync(motivoNoEditable: MotivoDePrueba, cancelacion: TestContext.Current.CancellationToken);

        Assert.Equal(AnalizadorPerfil.TituloPorDefecto, perfil.Titulo);
        Assert.Null(perfil.Introduccion);
        Assert.Empty(perfil.Secciones);
    }

    [Fact]
    public async Task Obtener_ConBomYSaltosDeWindows_DaElTituloLimpioYLasSeccionesConSaltosNormales()
    {
        File.WriteAllText(RutaPerfil, "# Mi perfil\r\n\r\nPara empezar.\r\n\r\n## Filtros\r\n\r\n- Málaga\r\n- Remoto\r\n\r\n### Detalle\r\n\r\nMás.\r\n\r\n## Idiomas\r\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var perfil = await Servicio().ObtenerAsync(motivoNoEditable: MotivoDePrueba, cancelacion: TestContext.Current.CancellationToken);

        Assert.Equal("Mi perfil", perfil.Titulo);
        Assert.Equal("Para empezar.", perfil.Introduccion);
        Assert.Equal(["Filtros", "Idiomas"], perfil.Secciones.Select(s => s.Titulo));
        Assert.Equal("- Málaga\n- Remoto\n\n### Detalle\n\nMás.", perfil.Secciones[0].Markdown);
        Assert.Equal("", perfil.Secciones[1].Markdown);
    }

    [Fact]
    public async Task Obtener_LaFechaEsLaDeLaUltimaModificacionDelArchivoEnUtc()
    {
        File.WriteAllText(RutaPerfil, "# Perfil\n");
        // Un instante de verano: si se guardase en hora local saldría dos horas movido.
        var modificado = new DateTime(2026, 7, 15, 21, 30, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(RutaPerfil, modificado);

        var perfil = await Servicio().ObtenerAsync(motivoNoEditable: MotivoDePrueba, cancelacion: TestContext.Current.CancellationToken);

        Assert.Equal(modificado, perfil.FechaModificacion);
        Assert.Equal(DateTimeKind.Utc, perfil.FechaModificacion.Kind);
    }

    [Fact]
    public async Task Obtener_NoTocaElArchivoNiSuFecha_YLoLeeAunqueOtroProgramaLoTengaAbiertoParaEscribir()
    {
        File.WriteAllText(RutaPerfil, "# Perfil\n\n## Filtros\n\nMálaga\n");
        var modificado = new DateTime(2026, 11, 20, 9, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(RutaPerfil, modificado);
        var antes = File.ReadAllBytes(RutaPerfil);

        PerfilDtoLeido leido;
        // Como lo tiene un editor mientras se escribe en él.
        await using (new FileStream(RutaPerfil, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            var perfil = await Servicio().ObtenerAsync(motivoNoEditable: MotivoDePrueba, cancelacion: TestContext.Current.CancellationToken);
            leido = new(perfil.Titulo, perfil.Secciones.Count);
        }

        Assert.Equal(new PerfilDtoLeido("Perfil", 1), leido);
        Assert.Equal(antes, File.ReadAllBytes(RutaPerfil));
        Assert.Equal(modificado, File.GetLastWriteTimeUtc(RutaPerfil));
    }

    [Fact]
    public async Task Obtener_YaCancelado_NoDevuelveNada()
    {
        File.WriteAllText(RutaPerfil, "# Perfil\n");
        using var cancelar = new CancellationTokenSource();
        cancelar.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Servicio().ObtenerAsync(motivoNoEditable: MotivoDePrueba, cancelar.Token));
    }

    [Fact]
    public async Task Obtener_DaElHashDeLosBytesDelArchivo_YSiSePuedeEditarComoDiceQuienLoPide()
    {
        File.WriteAllText(RutaPerfil, "# Perfil\n\n## Filtros\n\nMálaga\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var editable = await Servicio().ObtenerAsync(motivoNoEditable: null, cancelacion: TestContext.Current.CancellationToken);
        var noEditable = await Servicio().ObtenerAsync(motivoNoEditable: MotivoDePrueba, cancelacion: TestContext.Current.CancellationToken);

        Assert.Equal(TextoCurriculum.Hash(File.ReadAllBytes(RutaPerfil)), editable.Hash);
        Assert.True(editable.Editable);
        Assert.False(noEditable.Editable);
        Assert.Equal(editable.Hash, noEditable.Hash);
        Assert.Null(editable.Aviso);
        Assert.Null(editable.MotivoNoEditable);
        Assert.Equal(MotivoDePrueba, noEditable.MotivoNoEditable);
    }

    [Theory]
    [InlineData(EscritorPerfil.MaximoCaracteres, false)]
    [InlineData(EscritorPerfil.MaximoCaracteres + 1, true)]
    public async Task Obtener_DemasiadoLargo_SoloSiPasaDelMaximoQueSeGuarda(int caracteres, bool demasiadoLargo)
    {
        const string cabecera = "# Perfil\n\n## Notas\n\n";
        File.WriteAllText(RutaPerfil, cabecera + new string('a', caracteres - cabecera.Length));

        var perfil = await Servicio().ObtenerAsync(motivoNoEditable: null, cancelacion: TestContext.Current.CancellationToken);

        Assert.Equal(demasiadoLargo, perfil.DemasiadoLargo);
        Assert.Equal(demasiadoLargo ? PerfilService.MensajeYaDemasiadoLargo : null, perfil.MotivoNoEditable);
    }

    /// <summary>Lo de quien lo pide (el móvil, la configuración) va antes que lo del archivo: es lo primero que tendría que cambiar.</summary>
    [Fact]
    public async Task Obtener_MotivoNoEditable_PrimeroElDeLaPeticionYLuegoElDelArchivo()
    {
        File.WriteAllText(RutaPerfil, "# Perfil\n\n## Filtros\n\n- Málaga\n", Encoding.Unicode);

        var desdeAqui = await Servicio().ObtenerAsync(motivoNoEditable: null, cancelacion: TestContext.Current.CancellationToken);
        var desdeOtroSitio = await Servicio().ObtenerAsync(motivoNoEditable: MotivoDePrueba, cancelacion: TestContext.Current.CancellationToken);

        Assert.Equal((true, TextoCurriculum.MensajePerfilNoUtf8, TextoCurriculum.MensajePerfilNoUtf8),
            (desdeAqui.Editable, desdeAqui.NoGuardable, desdeAqui.MotivoNoEditable));
        Assert.Equal((false, TextoCurriculum.MensajePerfilNoUtf8, MotivoDePrueba),
            (desdeOtroSitio.Editable, desdeOtroSitio.NoGuardable, desdeOtroSitio.MotivoNoEditable));
    }

    [Fact]
    public async Task GuardarSeccion_UnMarkdownQueNoVale_NiSiquieraPideGuardar()
    {
        File.WriteAllText(RutaPerfil, "# Perfil\n\n## Filtros\n\nMálaga\n");
        var servicio = new PerfilService(new LectorCurriculum(new RutasCurriculum(_carpeta)), new EscritorQueNoSeUsa());

        var error = await Assert.ThrowsAsync<ValidacionException>(() =>
            servicio.GuardarSeccionAsync(0, new GuardarSeccionPerfilDto("hash", "Filtros", "## Otra")));

        Assert.Equal("markdown", error.Campo);
    }

    [Fact]
    public async Task GuardarSeccion_SiOtroLoCambiaJustoDespues_DevuelveLoQueHayAhoraConElAviso()
    {
        File.WriteAllText(RutaPerfil, "# Perfil\n\n## Filtros\n\nMálaga\n");
        var escritor = new EscritorFalso(() =>
        {
            File.WriteAllText(RutaPerfil, "# Perfil\n\n## Filtros\n\nCambiado por otro\n");
            // Como el escritor de verdad: con Distinto, el hash es el de lo que hay ahora en el disco, no el de lo escrito.
            return new PerfilGuardado(TextoCurriculum.Hash(File.ReadAllBytes(RutaPerfil)), "perfil-copia.md", ComprobacionPerfil.Distinto);
        });
        var servicio = new PerfilService(new LectorCurriculum(new RutasCurriculum(_carpeta)), escritor);

        var perfil = await servicio.GuardarSeccionAsync(0, new GuardarSeccionPerfilDto("hash", "Filtros", "Cádiz"));

        Assert.Equal(EscritorPerfil.MensajeGuardadoPeroCambiado("perfil-copia.md"), perfil.Aviso);
        Assert.Equal("Cambiado por otro", perfil.Secciones[0].Markdown);
        Assert.Equal(TextoCurriculum.Hash(File.ReadAllBytes(RutaPerfil)), perfil.Hash);
        Assert.True(perfil.Editable);
    }

    [Fact]
    public async Task GuardarSeccion_SiDespuesDeGuardarNoSePuedeLeer_DiceQueSeHaGuardadoYDondeEstaLaCopia()
    {
        File.WriteAllText(RutaPerfil, "# Perfil\n\n## Filtros\n\nMálaga\n");
        var escritor = new EscritorFalso(() =>
        {
            File.Delete(RutaPerfil);
            return new PerfilGuardado("hash-de-lo-escrito", "perfil-copia.md", ComprobacionPerfil.NoSeDejaLeer);
        });
        var servicio = new PerfilService(new LectorCurriculum(new RutasCurriculum(_carpeta)), escritor);

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() =>
            servicio.GuardarSeccionAsync(0, new GuardarSeccionPerfilDto("hash", "Filtros", "Cádiz")));

        Assert.Equal(EscritorPerfil.MensajeGuardadoSinPoderLeerlo("perfil-copia.md"), error.Message);
        Assert.Equal(CodigosPerfil.GuardadoSinComprobar, error.Codigo);
    }

    [Theory]
    [InlineData(CodigosPerfil.Cambiado)]
    [InlineData(CodigosPerfil.Ocupado)]
    public async Task GuardarSeccion_LosDelEscritorConCodigo_SalenTalCual(string codigo)
    {
        File.WriteAllText(RutaPerfil, "# Perfil\n\n## Filtros\n\nMálaga\n");
        var servicio = new PerfilService(new LectorCurriculum(new RutasCurriculum(_carpeta)),
            new EscritorFalso(() => throw new ReglaNegocioException("mensaje", codigo)));

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() =>
            servicio.GuardarSeccionAsync(0, new GuardarSeccionPerfilDto("hash", "Filtros", "Cádiz")));

        Assert.Equal(("mensaje", codigo), (error.Message, error.Codigo));
    }

    [Fact]
    public async Task GuardarSeccion_LoDemasQueNoGuarda_SaleComoNoGuardableConSuMensaje()
    {
        File.WriteAllText(RutaPerfil, "# Perfil\n\n## Filtros\n\nMálaga\n");
        var servicio = new PerfilService(new LectorCurriculum(new RutasCurriculum(_carpeta)),
            new EscritorFalso(() => throw new ReglaNegocioException(EscritorPerfil.MensajeSinCopia)));

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() =>
            servicio.GuardarSeccionAsync(0, new GuardarSeccionPerfilDto("hash", "Filtros", "Cádiz")));

        Assert.Equal((EscritorPerfil.MensajeSinCopia, CodigosPerfil.NoGuardable), (error.Message, error.Codigo));
    }

    private sealed record PerfilDtoLeido(string Titulo, int Secciones);

    /// <summary>Hace lo que diga el test en vez de guardar (sin llamar a transformar).</summary>
    private sealed class EscritorFalso(Func<PerfilGuardado> alGuardar) : IEscritorPerfil
    {
        public Task<PerfilGuardado> GuardarAsync(string hashLeido, Func<string, string> transformar) => Task.FromResult(alGuardar());

        public int LimpiarTemporalesHuerfanos() => 0;
    }

    /// <summary>Leer el perfil nunca escribe: si se llama, el test falla.</summary>
    private sealed class EscritorQueNoSeUsa : IEscritorPerfil
    {
        public Task<PerfilGuardado> GuardarAsync(string hashLeido, Func<string, string> transformar) =>
            throw new InvalidOperationException("Leer el perfil no debe guardarlo.");

        public int LimpiarTemporalesHuerfanos() => throw new InvalidOperationException("Leer el perfil no debe limpiar nada.");
    }
}
