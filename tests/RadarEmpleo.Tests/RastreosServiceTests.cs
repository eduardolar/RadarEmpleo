using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Rastreos;
using RadarEmpleo.Tests.Api;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="RastreosService"/> sobre SQLite en memoria y una carpeta Curriculum temporal con los datos de
/// ejemplo: la sección «## Rastreo 03/11» de <c>registro-ejemplo.md</c> y <c>rastreos\rastreo_2026-11-09.md</c>.
/// </summary>
public sealed class RastreosServiceTests : ArnesSqliteTests, IDisposable
{
    private const string EnlaceUno = "https://ejemplo.com/ofertas/2001";
    private const string EnlaceTalleres = "https://ejemplo.com/ofertas/1001";
    private const string EnlaceTres = "https://ejemplo.com/ofertas/2004";
    private const string EnlaceLunesUno = "https://ejemplo.com/ofertas/3001";

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"radar-rastreos-{Guid.NewGuid():N}");
    private readonly RutasCurriculum _rutas;
    private readonly CandidaturasService _candidaturas;
    private readonly RastreosService _rastreos;

    public RastreosServiceTests()
    {
        // Domingo 08/11/2026 por la mañana en Madrid: «03/11» es de este año.
        Reloj.AhoraUtc = new DateTime(2026, 11, 8, 9, 0, 0, DateTimeKind.Utc);
        FabricaApi.CopiarDatosEjemplo(_carpeta);
        _rutas = new RutasCurriculum(_carpeta);
        File.SetLastWriteTimeUtc(Registro, Reloj.AhoraUtc);
        _candidaturas = new CandidaturasService(Factory, Reloj, Exportador, _rutas);
        _rastreos = NuevoServicio(Factory);
    }

    void IDisposable.Dispose()
    {
        Directory.Delete(_carpeta, recursive: true);
        Dispose();
    }

    private RastreosService NuevoServicio(TestDbContextFactory factory) =>
        new(factory, new LectorCurriculum(_rutas), _rutas, new CandidaturasService(factory, Reloj, Exportador, _rutas), Reloj);

    private string Registro => _rutas.Registro!;

    private async Task<OfertaRastreo> OfertaAsync(string enlace)
    {
        await using var db = CreateContext();
        return await db.OfertasRastreo.Include(o => o.Rastreo).SingleAsync(o => o.Enlace == enlace);
    }

    private static (int Nuevos, int Actualizados, int Ofertas, int YaEnElTablero, int SinLeer) Cuentas(ResultadoEscaneoDto r) =>
        (r.RastreosNuevos, r.RastreosActualizados, r.OfertasNuevas, r.YaEnElTablero, r.LineasSinLeer);

    private static string HashArchivo(string ruta) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(ruta)));

    // ---------------------------------------------------------------- escanear

    [Fact]
    public async Task Escanear_DatosDeEjemplo_CreaLosDosRastreosYSusOfertas()
    {
        var resultado = await _rastreos.EscanearAsync();

        // 6 del registro y 2 del informe del lunes (su tercera oferta es la 2001, que ya estaba).
        Assert.Equal((2, 0, 8, 0, 3), Cuentas(resultado));
        Assert.Empty(resultado.Avisos);

        await using var db = CreateContext();
        var rastreos = await db.Rastreos.Include(r => r.Ofertas).OrderBy(r => r.Id).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(["registro:2026-11-03:rastreo 03/11 (martes, ejemplo inventado)", "rastreos/rastreo_2026-11-09.md"],
            rastreos.Select(r => r.Clave));
        Assert.Equal(new DateOnly(2026, 11, 3), rastreos[0].Fecha);
        Assert.Equal(OrigenRastreo.Registro, rastreos[0].Origen);
        Assert.Equal(RutasCurriculum.ArchivoRegistro, rastreos[0].RutaInforme);
        Assert.Equal(OrigenRastreo.TareaLunes, rastreos[1].Origen);
        Assert.Equal(Reloj.AhoraUtc, rastreos[0].FechaEscaneo);
        Assert.StartsWith("Rastreo de prueba", rastreos[0].TextoInforme);
        Assert.Equal(6, rastreos[0].Ofertas.Count);
        Assert.Equal(2, rastreos[1].Ofertas.Count);

        var uno = rastreos[0].Ofertas.Single(o => o.Enlace == EnlaceUno);
        Assert.Equal(EstadoOfertaRastreo.Pendiente, uno.Estado);
        Assert.Equal(Encaje.Alto, uno.Encaje);
        Assert.Equal("piden algo de Azure.", uno.Pega);
        Assert.Equal(EstadoOfertaRastreo.Ignorada, rastreos[0].Ofertas.Single(o => o.Enlace == EnlaceTres).Estado);
    }

    [Fact]
    public async Task Escanear_DosVeces_LaSegundaNoCreaNiCambiaNada()
    {
        await _rastreos.EscanearAsync();
        Reloj.Avanzar(TimeSpan.FromHours(1));

        var segundo = await _rastreos.EscanearAsync();

        Assert.Equal((0, 0, 0, 0, 3), Cuentas(segundo));
        await using var db = CreateContext();
        Assert.Equal(2, await db.Rastreos.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(8, await db.OfertasRastreo.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.All(await db.Rastreos.ToListAsync(cancellationToken: TestContext.Current.CancellationToken), r => Assert.Equal(AhoraEscaneo, r.FechaEscaneo));
    }

    private static readonly DateTime AhoraEscaneo = new(2026, 11, 8, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Escanear_OfertaConElEnlaceDeUnaCandidatura_SaleConvertidaYEnlazada()
    {
        var candidatura = await _candidaturas.CrearAsync(new GuardarCandidaturaRequest("Talleres Ficticios S.L.", "Desarrollador .NET",
            "https://EJEMPLO.com/ofertas/1001/"));

        var resultado = await _rastreos.EscanearAsync();

        Assert.Equal(1, resultado.YaEnElTablero);
        var oferta = await OfertaAsync(EnlaceTalleres);
        Assert.Equal(EstadoOfertaRastreo.Convertida, oferta.Estado);
        Assert.Equal(candidatura.Id, oferta.CandidaturaId);
    }

    [Fact]
    public async Task Escanear_SeccionQueCrece_AnadeSoloLoNuevoYNoTocaElEstadoDeLasDemas()
    {
        await _rastreos.EscanearAsync();
        var uno = await OfertaAsync(EnlaceUno);
        await _rastreos.IgnorarAsync(uno.Id);
        File.AppendAllText(Registro, "- **Alto · Empresa Nueva — Backend Junior** https://ejemplo.com/ofertas/2099\n");
        Reloj.Avanzar(TimeSpan.FromHours(2));

        var resultado = await _rastreos.EscanearAsync();

        Assert.Equal((0, 1, 1, 0, 3), Cuentas(resultado));
        Assert.Equal(EstadoOfertaRastreo.Ignorada, (await OfertaAsync(EnlaceUno)).Estado);
        var nueva = await OfertaAsync("https://ejemplo.com/ofertas/2099");
        Assert.Equal(uno.RastreoId, nueva.RastreoId);
        Assert.Contains("Empresa Nueva", nueva.Rastreo.TextoInforme);
        Assert.Equal(Reloj.AhoraUtc, nueva.Rastreo.FechaEscaneo);
        // La fecha se fija la primera vez: no cambia aunque cambie el día en que se lee.
        Assert.Equal(new DateOnly(2026, 11, 3), nueva.Rastreo.Fecha);
    }

    [Fact]
    public async Task Escanear_OfertaBorradaDelRegistro_SeQuedaEnLaBandeja()
    {
        await _rastreos.EscanearAsync();
        File.WriteAllText(Registro, File.ReadAllText(Registro).Replace(EnlaceUno, "https://ejemplo.com/ofertas/otra"));

        await _rastreos.EscanearAsync();

        await using var db = CreateContext();
        Assert.True(await db.OfertasRastreo.AnyAsync(o => o.Enlace == EnlaceUno, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Escanear_NoCambiaElRegistroNiLosInformes()
    {
        var informe = Path.Combine(_carpeta, "rastreos", "rastreo_2026-11-09.md");
        var antes = (HashArchivo(Registro), HashArchivo(informe), File.GetLastWriteTimeUtc(Registro));

        await _rastreos.EscanearAsync();
        await _rastreos.DetectarAsync((await OfertaAsync(EnlaceUno)).Id);

        Assert.Equal(antes, (HashArchivo(Registro), HashArchivo(informe), File.GetLastWriteTimeUtc(Registro)));
    }

    [Fact]
    public async Task Escanear_SinCarpeta_LanzaReglaNegocioConElMensajeDeSiempre()
    {
        var rutas = new RutasCurriculum(null);
        var servicio = new RastreosService(Factory, new LectorCurriculum(rutas), rutas, _candidaturas, Reloj);

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(servicio.EscanearAsync);

        Assert.Equal(RutasCurriculum.MensajeSinCarpeta, error.Message);
    }

    [Fact]
    public async Task Escanear_SinRegistro_AvisaYLeeLosInformesDelLunes()
    {
        File.Delete(Registro);

        var resultado = await _rastreos.EscanearAsync();

        Assert.Equal(1, resultado.RastreosNuevos);
        Assert.Equal(3, resultado.OfertasNuevas);
        Assert.Contains(resultado.Avisos, a => a.Contains(RutasCurriculum.ArchivoRegistro));
    }

    [Fact]
    public async Task Escanear_RegistroQueNoEsUtf8_AvisaDeLaCodificacionYLeeLosInformesDelLunes()
    {
        // La sección de rastreo del ejemplo, guardada en Windows-1252: no se lee a medias con las tildes rotas.
        File.WriteAllBytes(Registro, [.. "## Rastreo 03/11\n- Oferta en M"u8, 0xE1, .. "laga\n"u8]);

        var resultado = await _rastreos.EscanearAsync();

        Assert.Equal(1, resultado.RastreosNuevos);
        Assert.Contains(resultado.Avisos, a => a.Contains(RutasCurriculum.ArchivoRegistro) && a.Contains("UTF-8"));
    }

    [FactSoloWindows("solo Windows impide abrir un archivo que otro tiene sin compartir")]
    public async Task Escanear_RegistroAbiertoEnExclusiva_AvisaYLeeLosInformesDelLunes()
    {
        await using var exclusivo = new FileStream(Registro, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var resultado = await _rastreos.EscanearAsync();

        Assert.Equal(1, resultado.RastreosNuevos);
        Assert.Contains(resultado.Avisos, a => a.Contains(RutasCurriculum.ArchivoRegistro) && a.Contains("Vuelve a intentarlo"));
    }

    [Fact]
    public async Task Escanear_InformeQueNoEsUtf8_AvisaDeQueHayQueGuardarloEnUtf8YLeeElRegistro()
    {
        File.WriteAllBytes(Path.Combine(_carpeta, "rastreos", "rastreo_2026-11-09.md"), [.. "# Rastreo en M"u8, 0xE1, .. "laga\n"u8]);

        var resultado = await _rastreos.EscanearAsync();

        Assert.Equal(1, resultado.RastreosNuevos);
        var aviso = Assert.Single(resultado.Avisos);
        Assert.Contains("rastreo_2026-11-09.md", aviso);
        Assert.Contains("UTF-8", aviso);
        Assert.DoesNotContain("en un momento", aviso);
    }

    [Fact]
    public async Task Escanear_InformeJson_SeAvisaYNoSeLee()
    {
        File.WriteAllText(Path.Combine(_carpeta, "rastreos", "rastreo_2026-11-16.json"), "{}");

        var resultado = await _rastreos.EscanearAsync();

        Assert.Equal(2, resultado.RastreosNuevos);
        Assert.Equal("La app todavía no sabe leer «rastreo_2026-11-16.json»: se ha dejado sin leer.", Assert.Single(resultado.Avisos));
    }

    // ---------------------------------------------------------------- listar y ver

    [Fact]
    public async Task Listar_DelMasRecienteAlMasAntiguoConSusCuentas()
    {
        await _rastreos.EscanearAsync();
        await _rastreos.DetectarAsync((await OfertaAsync(EnlaceUno)).Id);

        var lista = await _rastreos.ListarAsync();

        Assert.Equal([new DateOnly(2026, 11, 9), new DateOnly(2026, 11, 3)], lista.Select(r => r.Fecha));
        Assert.Equal("Rastreo del lunes 09/11 (ejemplo inventado)", lista[0].Titulo);
        Assert.Equal((2, 2), (lista[0].Total, lista[0].Pendientes));
        // 6 ofertas: una pasada al tablero y otra que ya venía descartada.
        Assert.Equal((6, 4), (lista[1].Total, lista[1].Pendientes));
    }

    [Fact]
    public async Task Listar_SinEscanear_Vacio()
    {
        Assert.Empty(await _rastreos.ListarAsync());
    }

    [Fact]
    public async Task Obtener_DevuelveElInformeYLasOfertasEnSuOrden()
    {
        await _rastreos.EscanearAsync();
        var id = (await _rastreos.ListarAsync())[1].Id;

        var detalle = await _rastreos.ObtenerAsync(id);

        Assert.NotNull(detalle);
        Assert.Equal(RutasCurriculum.ArchivoRegistro, detalle.RutaInforme);
        Assert.StartsWith("Rastreo de prueba con el formato del equipo.", detalle.Informe);
        Assert.Equal(detalle.Ofertas.OrderBy(o => o.Linea).Select(o => o.Id), detalle.Ofertas.Select(o => o.Id));
        var primera = detalle.Ofertas[0];
        Assert.Equal(("Empresa Rastreo Uno", "Desarrollador/a .NET Junior", EnlaceUno), (primera.Empresa, primera.Puesto, primera.Enlace));
        Assert.StartsWith("- **Alto · Empresa Rastreo Uno", primera.TextoOriginal);
    }

    [Fact]
    public async Task Obtener_QueNoExiste_Null()
    {
        Assert.Null(await _rastreos.ObtenerAsync(999));
    }

    // ---------------------------------------------------------------- detectar

    [Fact]
    public async Task Detectar_CreaLaCandidaturaEnDetectadaConLosDatosDeLaOferta()
    {
        await _rastreos.EscanearAsync();
        var oferta = await OfertaAsync(EnlaceUno);
        var exportacionesAntes = Exportador.Llamadas;

        var resultado = await _rastreos.DetectarAsync(oferta.Id);

        Assert.NotNull(resultado);
        Assert.False(resultado.YaExistia);
        Assert.Equal(EstadoOfertaRastreo.Convertida, resultado.Oferta.Estado);
        Assert.Equal(resultado.CandidaturaId, resultado.Oferta.CandidaturaId);
        var ficha = (await _candidaturas.ObtenerAsync(resultado.CandidaturaId))!;
        Assert.Equal(EstadoCandidatura.Detectada, ficha.Estado);
        Assert.Equal(Origen.Rastreo, ficha.Origen);
        Assert.Equal(("Empresa Rastreo Uno", "Desarrollador/a .NET Junior", EnlaceUno), (ficha.Empresa, ficha.Puesto, ficha.Enlace));
        Assert.Equal(Encaje.Alto, ficha.Encaje);
        Assert.Equal("piden algo de Azure.", ficha.Pega);
        Assert.StartsWith("Alto · Empresa Rastreo Uno — Desarrollador/a .NET Junior (remoto", ficha.Analisis);
        // Medianoche del 03/11 en Madrid (en invierno, UTC+1).
        Assert.Equal(new DateTime(2026, 11, 2, 23, 0, 0, DateTimeKind.Utc), ficha.FechaDeteccion);
        Assert.Equal(exportacionesAntes + 1, Exportador.Llamadas);
        Assert.Equal(EstadoOfertaRastreo.Convertida, (await OfertaAsync(EnlaceUno)).Estado);
    }

    [Fact]
    public async Task Detectar_OfertaConUnTextoMasLargoQueElTopeDelAnalisis_GuardaElPrincipioYLaFichaSePuedeEditar()
    {
        await _rastreos.EscanearAsync();
        var oferta = await OfertaAsync(EnlaceUno);
        var texto = new string('x', GuardarCandidaturaRequest.LargoAnalisis - 1) + "😀 y sigue";
        await using (var db = CreateContext())
            await db.OfertasRastreo.Where(o => o.Id == oferta.Id).ExecuteUpdateAsync(o => o.SetProperty(x => x.TextoOriginal, texto), cancellationToken: TestContext.Current.CancellationToken);

        var resultado = await _rastreos.DetectarAsync(oferta.Id);

        var ficha = (await _candidaturas.ObtenerAsync(resultado!.CandidaturaId))!;
        // Sin partir el emoji que cae en el tope.
        Assert.Equal(new string('x', GuardarCandidaturaRequest.LargoAnalisis - 1), ficha.Analisis);
        var editada = await _candidaturas.EditarAsync(ficha.Id,
            new GuardarCandidaturaRequest(ficha.Empresa, "Otro puesto", ficha.Enlace, Analisis: ficha.Analisis));
        Assert.Equal("Otro puesto", editada!.Puesto);
    }

    [Fact]
    public async Task Detectar_DosVeces_LaSegundaDevuelveLaMismaSinCrearOtra()
    {
        await _rastreos.EscanearAsync();
        var oferta = await OfertaAsync(EnlaceUno);

        var primera = await _rastreos.DetectarAsync(oferta.Id);
        var segunda = await _rastreos.DetectarAsync(oferta.Id);

        Assert.True(segunda!.YaExistia);
        Assert.Equal(primera!.CandidaturaId, segunda.CandidaturaId);
        await using var db = CreateContext();
        Assert.Equal(1, await db.Candidaturas.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Detectar_DobleClicALaVez_SoloUnaCandidatura()
    {
        await _rastreos.EscanearAsync();
        var oferta = await OfertaAsync(EnlaceLunesUno);
        var otro = NuevoServicio(Factory);

        var resultados = await Task.WhenAll(_rastreos.DetectarAsync(oferta.Id), otro.DetectarAsync(oferta.Id));

        Assert.Single(resultados.Select(r => r!.CandidaturaId).Distinct());
        Assert.Single(resultados, r => !r!.YaExistia);
        await using var db = CreateContext();
        Assert.Equal(1, await db.Candidaturas.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Detectar_YaHabiaUnaCandidaturaConEseEnlace_LaEnlazaSinCrearOtra()
    {
        await _rastreos.EscanearAsync();
        var existente = await _candidaturas.CrearAsync(new GuardarCandidaturaRequest("Empresa Rastreo Uno", "Otro puesto", "http://ejemplo.com/ofertas/2001"));

        var resultado = await _rastreos.DetectarAsync((await OfertaAsync(EnlaceUno)).Id);

        Assert.True(resultado!.YaExistia);
        Assert.Equal(existente.Id, resultado.CandidaturaId);
        await using var db = CreateContext();
        Assert.Equal(1, await db.Candidaturas.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Detectar_DesdeIgnorada_LaPasaAlTablero()
    {
        await _rastreos.EscanearAsync();
        var oferta = await OfertaAsync(EnlaceTres);

        var resultado = await _rastreos.DetectarAsync(oferta.Id);

        Assert.Equal(EstadoOfertaRastreo.Convertida, resultado!.Oferta.Estado);
        Assert.Equal("Camarero/a", (await _candidaturas.ObtenerAsync(resultado.CandidaturaId))!.Puesto);
    }

    [Fact]
    public async Task Detectar_QueNoExiste_Null()
    {
        Assert.Null(await _rastreos.DetectarAsync(999));
    }

    [Fact]
    public async Task Detectar_CandidaturaBorrada_LaOfertaVuelveAPendienteYSePuedePasarOtraVez()
    {
        await _rastreos.EscanearAsync();
        var oferta = await OfertaAsync(EnlaceUno);
        var primera = await _rastreos.DetectarAsync(oferta.Id);
        await _candidaturas.BorrarAsync(primera!.CandidaturaId);

        var guardada = await OfertaAsync(EnlaceUno);
        Assert.Null(guardada.CandidaturaId);
        var detalle = await _rastreos.ObtenerAsync(oferta.RastreoId);
        Assert.Equal(EstadoOfertaRastreo.Pendiente, detalle!.Ofertas.Single(o => o.Id == oferta.Id).Estado);

        var segunda = await _rastreos.DetectarAsync(oferta.Id);
        Assert.False(segunda!.YaExistia);
        Assert.NotEqual(primera.CandidaturaId, segunda.CandidaturaId);
    }

    // ---------------------------------------------------------------- ignorar

    [Fact]
    public async Task Ignorar_Pendiente_LaDejaIgnoradaConLaFecha()
    {
        await _rastreos.EscanearAsync();
        Reloj.Avanzar(TimeSpan.FromMinutes(5));

        var oferta = await _rastreos.IgnorarAsync((await OfertaAsync(EnlaceUno)).Id);

        Assert.Equal(EstadoOfertaRastreo.Ignorada, oferta!.Estado);
        Assert.Equal(Reloj.AhoraUtc, oferta.FechaEstado);
        Assert.Equal(EstadoOfertaRastreo.Ignorada, (await OfertaAsync(EnlaceUno)).Estado);
    }

    [Fact]
    public async Task Ignorar_YaIgnorada_NoCambiaLaFecha()
    {
        await _rastreos.EscanearAsync();
        var antes = await OfertaAsync(EnlaceTres);
        Reloj.Avanzar(TimeSpan.FromMinutes(5));

        var oferta = await _rastreos.IgnorarAsync(antes.Id);

        Assert.Equal(antes.FechaEstado, oferta!.FechaEstado);
    }

    [Fact]
    public async Task Ignorar_Convertida_LanzaReglaNegocio()
    {
        await _rastreos.EscanearAsync();
        var oferta = await OfertaAsync(EnlaceUno);
        await _rastreos.DetectarAsync(oferta.Id);

        await Assert.ThrowsAsync<ReglaNegocioException>(() => _rastreos.IgnorarAsync(oferta.Id));
        Assert.Equal(EstadoOfertaRastreo.Convertida, (await OfertaAsync(EnlaceUno)).Estado);
    }

    [Fact]
    public async Task Ignorar_QueNoExiste_Null()
    {
        Assert.Null(await _rastreos.IgnorarAsync(999));
    }

    // ---------------------------------------------------------------- clave y año de las secciones del registro

    private const string ClaveSeccion = "registro:2026-11-03:rastreo 03/11 (martes, ejemplo inventado)";

    private async Task<List<Rastreo>> RastreosDelRegistroAsync()
    {
        await using var db = CreateContext();
        return await db.Rastreos.AsNoTracking().Where(r => r.Origen == OrigenRastreo.Registro).OrderBy(r => r.Id).ToListAsync();
    }

    [Fact]
    public async Task Escanear_RastreoGuardadoConLaClaveDeAntes_NoSeDuplicaYPasaALaNueva()
    {
        await _rastreos.EscanearAsync();
        await using (var db = CreateContext())
        {
            var guardado = await db.Rastreos.SingleAsync(r => r.Clave == ClaveSeccion, cancellationToken: TestContext.Current.CancellationToken);
            guardado.Clave = "registro:rastreo 03/11 (martes, ejemplo inventado)";
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var resultado = await _rastreos.EscanearAsync();

        Assert.Equal((0, 0, 0, 0, 3), Cuentas(resultado));
        Assert.Equal(ClaveSeccion, Assert.Single(await RastreosDelRegistroAsync()).Clave);
    }

    [Fact]
    public async Task Escanear_ElAnioSaleDeLaFechaDelRegistroYNoDeHoy()
    {
        // Un año después sin tocar el registro: «03/11» sigue siendo de 2026, no de 2027.
        Reloj.AhoraUtc = new DateTime(2027, 11, 20, 9, 0, 0, DateTimeKind.Utc);

        await _rastreos.EscanearAsync();

        var rastreo = Assert.Single(await RastreosDelRegistroAsync());
        Assert.Equal(new DateOnly(2026, 11, 3), rastreo.Fecha);
        Assert.Equal(ClaveSeccion, rastreo.Clave);
    }

    [Fact]
    public async Task Escanear_AlAnioSiguienteLaMismaSeccionSinCambios_NoSeDuplica()
    {
        await _rastreos.EscanearAsync();
        // Se edita el registro un año después (otra sección): la de «03/11» ya no cambia de año en la clave,
        // pero su texto es el mismo.
        Reloj.AhoraUtc = new DateTime(2027, 11, 20, 9, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Registro, Reloj.AhoraUtc);

        var resultado = await _rastreos.EscanearAsync();

        Assert.Equal(0, resultado.RastreosNuevos);
        Assert.Equal(ClaveSeccion, Assert.Single(await RastreosDelRegistroAsync()).Clave);
    }

    [Fact]
    public async Task Escanear_SeccionDelAnioSiguienteConElMismoTitulo_EsOtroRastreoYNoTocaElViejo()
    {
        await _rastreos.EscanearAsync();
        var viejo = Assert.Single(await RastreosDelRegistroAsync());
        File.WriteAllText(Registro, "# Registro\n\n## Rastreo 03/11 (martes, ejemplo inventado)\n" +
            "- **Alto · Empresa del Año Siguiente — Backend** https://ejemplo.com/ofertas/2701\n");
        Reloj.AhoraUtc = new DateTime(2027, 11, 8, 9, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Registro, Reloj.AhoraUtc);

        var resultado = await _rastreos.EscanearAsync();

        Assert.Equal(1, resultado.RastreosNuevos);
        Assert.Equal(0, resultado.RastreosActualizados);
        var rastreos = await RastreosDelRegistroAsync();
        Assert.Equal(2, rastreos.Count);
        Assert.Equal(viejo.Hash, rastreos[0].Hash);
        Assert.Equal(new DateOnly(2026, 11, 3), rastreos[0].Fecha);
        Assert.Equal("registro:2027-11-03:rastreo 03/11 (martes, ejemplo inventado)", rastreos[1].Clave);
        Assert.Equal(new DateOnly(2027, 11, 3), rastreos[1].Fecha);
    }

    // ---------------------------------------------------------------- marcar el rastreo lanzado desde la app

    private const string ClaveApp = "rastreos/rastreo_2026-11-08.md";
    private const string ClaveAppSegundo = "rastreos/rastreo_2026-11-08_2.md";

    private void EscribirInforme(string clave, string texto) =>
        File.WriteAllText(Path.Combine(_carpeta, clave.Replace('/', Path.DirectorySeparatorChar)), texto);

    private async Task<int> EjecucionRastreoAsync()
    {
        await using var db = CreateContext();
        var ejecucion = EjecucionAgente.Nueva(TareaAgente.Rastreo, "{}", 3.00m, 1800, null, Reloj.AhoraUtc);
        db.EjecucionesAgente.Add(ejecucion);
        await db.SaveChangesAsync();
        return ejecucion.Id;
    }

    private async Task<Rastreo> RastreoAsync(string clave)
    {
        await using var db = CreateContext();
        return await db.Rastreos.AsNoTracking().SingleAsync(r => r.Clave == clave);
    }

    [Fact]
    public async Task MarcarDeLaApp_PoneOrigenAppYLaEjecucionYDevuelveSusOfertas()
    {
        EscribirInforme(ClaveApp, "# Rastreo desde la app\n\n- **Alto · Empresa A — Backend** https://ejemplo.com/ofertas/4001\n" +
            "- **Medio · Empresa B — .NET** https://ejemplo.com/ofertas/4002\n");
        await _rastreos.EscanearAsync();
        var ejecucionId = await EjecucionRastreoAsync();
        var antes = await RastreoAsync(ClaveApp);
        Assert.Equal(OrigenRastreo.TareaLunes, antes.Origen);

        var marcado = await _rastreos.MarcarDeLaAppAsync(ClaveApp, ejecucionId);

        Assert.Equal(new RastreoDeLaAppDto(antes.Id, 2), marcado);
        var despues = await RastreoAsync(ClaveApp);
        Assert.Equal(OrigenRastreo.App, despues.Origen);
        Assert.Equal(ejecucionId, despues.EjecucionAgenteId);
        Assert.Equal(antes.Hash, despues.Hash);
        Assert.Equal(antes.FechaEscaneo, despues.FechaEscaneo);
        // La bandeja lo enseña con origen App; el de los lunes sigue igual.
        var lista = await _rastreos.ListarAsync();
        Assert.Equal(OrigenRastreo.App, lista.Single(r => r.Id == antes.Id).Origen);
        var lunes = await RastreoAsync("rastreos/rastreo_2026-11-09.md");
        Assert.Equal(OrigenRastreo.TareaLunes, lunes.Origen);
        Assert.Null(lunes.EjecucionAgenteId);
    }

    [Fact]
    public async Task MarcarDeLaApp_VolverAEscanear_SigueSiendoDeLaAppAunqueElInformeCambie()
    {
        EscribirInforme(ClaveApp, "- **Alto · Empresa A — Backend** https://ejemplo.com/ofertas/4001\n");
        await _rastreos.EscanearAsync();
        var ejecucionId = await EjecucionRastreoAsync();
        await _rastreos.MarcarDeLaAppAsync(ClaveApp, ejecucionId);

        // Sin cambios: no se toca.
        var igual = await _rastreos.EscanearAsync();
        Assert.Equal((0, 0, 0, 0, 3), Cuentas(igual));
        Assert.Equal(OrigenRastreo.App, (await RastreoAsync(ClaveApp)).Origen);

        // Con una oferta más: se actualiza, pero el origen y la ejecución se quedan.
        File.AppendAllText(Path.Combine(_carpeta, "rastreos", "rastreo_2026-11-08.md"),
            "- **Medio · Empresa B — .NET** https://ejemplo.com/ofertas/4002\n");
        var crecido = await _rastreos.EscanearAsync();

        Assert.Equal((0, 1, 1, 0, 3), Cuentas(crecido));
        var rastreo = await RastreoAsync(ClaveApp);
        Assert.Equal(OrigenRastreo.App, rastreo.Origen);
        Assert.Equal(ejecucionId, rastreo.EjecucionAgenteId);
        Assert.Contains("Empresa B", rastreo.TextoInforme);
    }

    private const string DeLever = "https://jobs.lever.co/empresa-ficticia/4101";
    private const string DeInfojobs = "https://www.infojobs.net/oferta-inventada/4102";
    private const string DeGreenhouse = "https://boards.greenhouse.io/ficticia/jobs/4103";
    private const string DeFuera = "https://ejemplo.com/ofertas/4104";

    private const string InformeConCuatro =
        "# Rastreo desde la app\n\n" +
        "- **Alto · Empresa A — Backend** " + DeLever + "\n" +
        "- **Medio · Empresa B — .NET** " + DeInfojobs + "\n" +
        "- **Medio · Empresa C — Java** " + DeGreenhouse + "\n" +
        "- **Alto · Empresa D — Datos** " + DeFuera + "\n";

    /// <summary>Una ejecución de Rastreo a la que la app le dejó escribir ese informe, terminada como se diga.</summary>
    private async Task<int> EjecucionConInformeAsync(string clave, EstadoEjecucion estado)
    {
        await using var db = CreateContext();
        var nombre = clave[(clave.LastIndexOf('/') + 1)..];
        var ejecucion = EjecucionAgente.Nueva(TareaAgente.Rastreo, NombreInformeRastreo.AParametros(nombre), 3.00m, 1800, null, Reloj.AhoraUtc);
        if (estado != EstadoEjecucion.EnCola) ejecucion.Empezar(Reloj.AhoraUtc, null, null);
        if (estado == EstadoEjecucion.Ok) ejecucion.Terminar(Reloj.AhoraUtc, 1m, 1, null, "x", null, null, null);
        if (estado == EstadoEjecucion.Error) ejecucion.Fallar(Reloj.AhoraUtc, "Falló.");
        db.EjecucionesAgente.Add(ejecucion);
        await db.SaveChangesAsync();
        return ejecucion.Id;
    }

    /// <summary>El informe, con la fecha del reloj del test: como si lo hubiera escrito la ejecución mientras corría.</summary>
    private void EscribirInformeDeLaApp(string clave, string texto)
    {
        EscribirInforme(clave, texto);
        File.SetLastWriteTimeUtc(Path.Combine(_carpeta, clave.Replace('/', Path.DirectorySeparatorChar)), Reloj.AhoraUtc);
    }

    private async Task<(string Enlace, EstadoOfertaRastreo Estado, string? Motivo)[]> OfertasDeAsync(string clave)
    {
        var rastreo = await RastreoAsync(clave);
        return (await _rastreos.ObtenerAsync(rastreo.Id))!.Ofertas.Select(o => (o.Enlace, o.Estado, o.MotivoApartada)).ToArray();
    }

    [Fact]
    public async Task MarcarDeLaAppYApartar_DecideSobreLasOfertasGuardadasYLesPoneSuMotivo()
    {
        EscribirInforme(ClaveApp, InformeConCuatro);
        await _rastreos.EscanearAsync();
        var ejecucionId = await EjecucionRastreoAsync();
        var rastreo = await RastreoAsync(ClaveApp);
        // La de Greenhouse ya está en el tablero: no se toca aunque no esté en la salida.
        var detalle = (await _rastreos.ObtenerAsync(rastreo.Id))!;
        await _rastreos.DetectarAsync(detalle.Ofertas.Single(o => o.Enlace == DeGreenhouse).Id);
        // El informe cambia justo después de leerlo (un «Buscar» a la vez, Claude que lo reescribe): se decide con lo guardado.
        EscribirInforme(ClaveApp, "# Rastreo desde la app\n\n- **Alto · Empresa A — Backend** " + DeLever + "\n");
        Reloj.Avanzar(TimeSpan.FromMinutes(5));

        // La salida trae la de Lever (con otra caja y la barra final es la misma) y la de fuera; no la de InfoJobs.
        var revisado = await _rastreos.MarcarDeLaAppYApartarAsync(ClaveApp, ejecucionId,
            ["https://JOBS.lever.co/empresa-ficticia/4101/", DeFuera, DeGreenhouse.Replace("4103", "9999")]);

        Assert.Equal(new RastreoRevisadoDto(rastreo.Id, 1, 1, 1), revisado);
        Assert.Equal(
        [
            (DeLever, EstadoOfertaRastreo.Pendiente, null),
            (DeInfojobs, EstadoOfertaRastreo.Ignorada, "No estaba en la respuesta de Claude."),
            (DeGreenhouse, EstadoOfertaRastreo.Convertida, null),
            (DeFuera, EstadoOfertaRastreo.Ignorada, "El enlace no es de un portal conocido: ábrelo con cuidado.")
        ], await OfertasDeAsync(ClaveApp));
        var marcado = await RastreoAsync(ClaveApp);
        Assert.Equal((OrigenRastreo.App, (int?)ejecucionId), (marcado.Origen, marcado.EjecucionAgenteId));
        detalle = (await _rastreos.ObtenerAsync(rastreo.Id))!;
        Assert.Equal(Reloj.AhoraUtc, detalle.Ofertas[1].FechaEstado);

        // Repetir no cambia nada, y apartada no es borrada: se puede pasar al tablero, y entonces ya no lleva motivo.
        Assert.Equal(new RastreoRevisadoDto(rastreo.Id, 1, 1, 1), await _rastreos.MarcarDeLaAppYApartarAsync(ClaveApp, ejecucionId, [DeLever, DeFuera]));
        var pasada = await _rastreos.DetectarAsync(detalle.Ofertas[3].Id);
        Assert.Equal((EstadoOfertaRastreo.Convertida, (string?)null), (pasada!.Oferta.Estado, pasada.Oferta.MotivoApartada));
    }

    [Fact]
    public async Task MarcarDeLaAppYApartar_SinSalidaQueValga_ApartaTodasLasPendientes()
    {
        EscribirInforme(ClaveApp, InformeConCuatro + "- **Descartada · Empresa E — Camarero/a** https://jobs.lever.co/empresa-ficticia/4105\n");
        await _rastreos.EscanearAsync();
        var ejecucionId = await EjecucionRastreoAsync();
        var rastreo = await RastreoAsync(ClaveApp);

        var revisado = await _rastreos.MarcarDeLaAppYApartarAsync(ClaveApp, ejecucionId, null);

        Assert.Equal(new RastreoRevisadoDto(rastreo.Id, 0, 1, 3), revisado);
        Assert.Equal(
        [
            (DeLever, EstadoOfertaRastreo.Ignorada, ReglasInformeRastreo.MotivoRastreoSinTerminar),
            (DeInfojobs, EstadoOfertaRastreo.Ignorada, ReglasInformeRastreo.MotivoRastreoSinTerminar),
            (DeGreenhouse, EstadoOfertaRastreo.Ignorada, ReglasInformeRastreo.MotivoRastreoSinTerminar),
            (DeFuera, EstadoOfertaRastreo.Ignorada, ReglasInformeRastreo.MotivoEnlaceDeFuera),
            // La que el informe ya daba por descartada no la ha apartado la app: sin motivo.
            ("https://jobs.lever.co/empresa-ficticia/4105", EstadoOfertaRastreo.Ignorada, null)
        ], await OfertasDeAsync(ClaveApp));
    }

    [Fact]
    public async Task MarcarDeLaAppYApartar_QueNoExisteOSinEjecucion_NoCambiaNada()
    {
        EscribirInforme(ClaveApp, InformeConCuatro);
        await _rastreos.EscanearAsync();
        var ejecucionId = await EjecucionRastreoAsync();

        Assert.Null(await _rastreos.MarcarDeLaAppYApartarAsync(ClaveAppSegundo, ejecucionId, null));
        await Assert.ThrowsAsync<ReglaNegocioException>(() => _rastreos.MarcarDeLaAppYApartarAsync(ClaveApp, 999, null));

        Assert.All(await OfertasDeAsync(ClaveApp), o => Assert.Equal((EstadoOfertaRastreo.Pendiente, (string?)null), (o.Estado, o.Motivo)));
        Assert.Equal(OrigenRastreo.TareaLunes, (await RastreoAsync(ClaveApp)).Origen);
    }

    private const string DeLeverConDatos = "https://jobs.lever.co/empresa-ficticia/4108?d=salario-minimo-32000";
    private const string DeIndeedConSuId = "https://es.indeed.com/viewjob?jk=0123456789abcdef";

    [Fact]
    public async Task MarcarDeLaAppYApartar_UnEnlaceDeLaListaConDatosEnLaDireccion_SeApartaConSuAvisoYSinTocarlo()
    {
        EscribirInforme(ClaveApp, "# Rastreo desde la app\n\n- **Alto · Empresa H — Backend** " + DeLeverConDatos + "\n"
            + "- **Alto · Empresa I — Backend** " + DeIndeedConSuId + "\n");
        await _rastreos.EscanearAsync();
        var ejecucionId = await EjecucionRastreoAsync();
        var rastreo = await RastreoAsync(ClaveApp);

        var revisado = await _rastreos.MarcarDeLaAppYApartarAsync(ClaveApp, ejecucionId, [DeLeverConDatos, DeIndeedConSuId]);

        // Cuenta con las apartadas por el enlace. El enlace se guarda tal cual: se avisa, no se quita nada.
        Assert.Equal(new RastreoRevisadoDto(rastreo.Id, 1, 1, 0), revisado);
        Assert.Equal(
        [
            (DeLeverConDatos, EstadoOfertaRastreo.Ignorada, "El enlace lleva datos de más en la dirección (tras «?» o «#»): ábrelo con cuidado."),
            (DeIndeedConSuId, EstadoOfertaRastreo.Pendiente, null)
        ], await OfertasDeAsync(ClaveApp));
    }

    [Fact]
    public async Task Escanear_ElInformeDeUnaEjecucionEnCurso_ApartaAlNacerLasDeEnlaceConDatos()
    {
        EscribirInformeDeLaApp(ClaveApp, "# Rastreo desde la app\n\n- **Alto · Empresa H — Backend** " + DeLeverConDatos + "\n"
            + "- **Alto · Empresa A — Backend** " + DeLever + "\n");
        await EjecucionConInformeAsync(ClaveApp, EstadoEjecucion.EnCurso);

        await _rastreos.EscanearAsync();

        Assert.Equal(
        [
            (DeLeverConDatos, EstadoOfertaRastreo.Ignorada, RastreosService.MotivoEnlaceConDatos),
            (DeLever, EstadoOfertaRastreo.Pendiente, null)
        ], await OfertasDeAsync(ClaveApp));
    }

    /// <summary>
    /// M1 de la revisión del PR 4: el informe que se queda en la carpeta cuando su ejecución no acaba bien. Al leerlo, la
    /// app sabe que es suyo (lo apuntó en la ejecución) y ninguna de sus ofertas nace pendiente.
    /// </summary>
    [Theory]
    [InlineData(EstadoEjecucion.Error)]
    [InlineData(EstadoEjecucion.Cancelada)]
    public async Task Escanear_ElInformeDeUnaEjecucionQueNoAcaboBien_NaceDeLaAppYConTodoApartado(EstadoEjecucion estado)
    {
        EscribirInformeDeLaApp(ClaveApp, InformeConCuatro);
        var ejecucionId = await EjecucionConInformeAsync(ClaveApp, EstadoEjecucion.EnCurso);
        await using (var db = CreateContext())
        {
            var ejecucion = await db.EjecucionesAgente.SingleAsync(e => e.Id == ejecucionId, cancellationToken: TestContext.Current.CancellationToken);
            if (estado == EstadoEjecucion.Error) ejecucion.Fallar(Reloj.AhoraUtc, "Tardó demasiado.");
            else
            {
                ejecucion.PedirCancelacion(Reloj.AhoraUtc);
                ejecucion.ConfirmarCancelacion(Reloj.AhoraUtc, null, null, null);
            }
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await _rastreos.EscanearAsync();

        var rastreo = await RastreoAsync(ClaveApp);
        Assert.Equal((OrigenRastreo.App, (int?)ejecucionId), (rastreo.Origen, rastreo.EjecucionAgenteId));
        Assert.Equal(
        [
            (DeLever, EstadoOfertaRastreo.Ignorada, ReglasInformeRastreo.MotivoRastreoSinTerminar),
            (DeInfojobs, EstadoOfertaRastreo.Ignorada, ReglasInformeRastreo.MotivoRastreoSinTerminar),
            (DeGreenhouse, EstadoOfertaRastreo.Ignorada, ReglasInformeRastreo.MotivoRastreoSinTerminar),
            (DeFuera, EstadoOfertaRastreo.Ignorada, ReglasInformeRastreo.MotivoEnlaceDeFuera)
        ], await OfertasDeAsync(ClaveApp));
        // El de los lunes, con sus enlaces de «ejemplo.com», sigue como siempre.
        Assert.All(await OfertasDeAsync("rastreos/rastreo_2026-11-09.md"), o => Assert.Null(o.Motivo));
        Assert.Contains(await OfertasDeAsync("rastreos/rastreo_2026-11-09.md"), o => o.Estado == EstadoOfertaRastreo.Pendiente);
    }

    [Theory]
    [InlineData(EstadoEjecucion.EnCurso)]
    [InlineData(EstadoEjecucion.Ok)]
    public async Task Escanear_ElInformeDeUnaEjecucionEnCursoOBuena_SoloApartaLasDeFuera_TambienSiCreceDespues(EstadoEjecucion estado)
    {
        EscribirInformeDeLaApp(ClaveApp, InformeConCuatro);
        var ejecucionId = await EjecucionConInformeAsync(ClaveApp, estado);

        await _rastreos.EscanearAsync();

        Assert.Equal((OrigenRastreo.App, (int?)ejecucionId), ((await RastreoAsync(ClaveApp)).Origen, (await RastreoAsync(ClaveApp)).EjecucionAgenteId));
        Assert.Equal(
        [
            (DeLever, EstadoOfertaRastreo.Pendiente, null),
            (DeInfojobs, EstadoOfertaRastreo.Pendiente, null),
            (DeGreenhouse, EstadoOfertaRastreo.Pendiente, null),
            (DeFuera, EstadoOfertaRastreo.Ignorada, ReglasInformeRastreo.MotivoEnlaceDeFuera)
        ], await OfertasDeAsync(ClaveApp));

        // El informe crece y se vuelve a buscar: la nueva de fuera tampoco entra pendiente.
        File.AppendAllText(Path.Combine(_carpeta, "rastreos", "rastreo_2026-11-08.md"),
            "- **Alto · Empresa F — Backend** https://otro.example/4106\n- **Alto · Empresa G — Backend** https://jobs.ashbyhq.com/ficticia/4107\n");
        await _rastreos.EscanearAsync();

        var ofertas = await OfertasDeAsync(ClaveApp);
        Assert.Equal(("https://otro.example/4106", EstadoOfertaRastreo.Ignorada, ReglasInformeRastreo.MotivoEnlaceDeFuera), ofertas[4]);
        Assert.Equal(("https://jobs.ashbyhq.com/ficticia/4107", EstadoOfertaRastreo.Pendiente, null), ofertas[5]);
    }

    [Fact]
    public async Task Escanear_UnInformeConElMismoNombreQueDosEjecuciones_EsDeLaUltima()
    {
        // La primera no dejó el archivo y la segunda recibió el mismo nombre.
        await EjecucionConInformeAsync(ClaveApp, EstadoEjecucion.Error);
        var segunda = await EjecucionConInformeAsync(ClaveApp, EstadoEjecucion.Ok);
        EscribirInformeDeLaApp(ClaveApp, InformeConCuatro);

        await _rastreos.EscanearAsync();

        Assert.Equal(segunda, (await RastreoAsync(ClaveApp)).EjecucionAgenteId);
        Assert.Equal(3, (await OfertasDeAsync(ClaveApp)).Count(o => o.Estado == EstadoOfertaRastreo.Pendiente));
    }

    /// <summary>
    /// N1 de la segunda vuelta: una ejecución cancelada antes de escribir deja su nombre apuntado. Si después alguien crea a
    /// mano un informe que se llama igual, es un informe normal: de los lunes y sin filtrar.
    /// </summary>
    [Theory]
    [InlineData(EstadoEjecucion.Cancelada, true)]
    [InlineData(EstadoEjecucion.Error, true)]
    [InlineData(EstadoEjecucion.Cancelada, false)]
    public async Task Escanear_UnInformeAManoConElNombreDeUnaEjecucionQueNoEscribio_EsDeLosLunesYSinFiltrar(EstadoEjecucion estado, bool empezada)
    {
        int ejecucionId;
        await using (var db = CreateContext())
        {
            var ejecucion = EjecucionAgente.Nueva(TareaAgente.Rastreo, NombreInformeRastreo.AParametros("rastreo_2026-11-08.md"), 3.00m, 1800, null, Reloj.AhoraUtc);
            if (empezada) ejecucion.Empezar(Reloj.AhoraUtc, null, null);
            if (estado == EstadoEjecucion.Error) ejecucion.Fallar(Reloj.AhoraUtc.AddMinutes(1), "Tardó demasiado.");
            else
            {
                ejecucion.PedirCancelacion(Reloj.AhoraUtc.AddMinutes(1));
                if (empezada) ejecucion.ConfirmarCancelacion(Reloj.AhoraUtc.AddMinutes(1), null, null, null);
            }
            Assert.Equal(estado, ejecucion.Estado);
            db.EjecucionesAgente.Add(ejecucion);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            ejecucionId = ejecucion.Id;
        }
        // Tres horas después, un /empleo a mano deja un informe con ese mismo nombre.
        Reloj.Avanzar(TimeSpan.FromHours(3));
        EscribirInformeDeLaApp(ClaveApp, InformeConCuatro);

        await _rastreos.EscanearAsync();

        var rastreo = await RastreoAsync(ClaveApp);
        Assert.Equal((OrigenRastreo.TareaLunes, (int?)null), (rastreo.Origen, rastreo.EjecucionAgenteId));
        Assert.All(await OfertasDeAsync(ClaveApp), o => Assert.Equal((EstadoOfertaRastreo.Pendiente, (string?)null), (o.Estado, o.Motivo)));
        Assert.Equal(4, (await OfertasDeAsync(ClaveApp)).Length);
        Assert.True(ejecucionId > 0);
    }

    [Fact]
    public async Task Escanear_UnInformeEscritoAntesDeQueEmpezaraLaEjecucionConSuNombre_TampocoEsSuyo()
    {
        EscribirInformeDeLaApp(ClaveApp, InformeConCuatro);
        Reloj.Avanzar(TimeSpan.FromHours(1));
        await EjecucionConInformeAsync(ClaveApp, EstadoEjecucion.Error);

        await _rastreos.EscanearAsync();

        Assert.Equal(OrigenRastreo.TareaLunes, (await RastreoAsync(ClaveApp)).Origen);
        Assert.All(await OfertasDeAsync(ClaveApp), o => Assert.Equal(EstadoOfertaRastreo.Pendiente, o.Estado));
    }

    /// <summary>
    /// El rastreo que no terminó bien dejó sus ofertas apartadas sin comprobar. Si vuelven a salir en otro informe (el
    /// reintento que acaba bien, o el de los lunes), pasan a ese como nuevas; las demás se quedan donde estaban.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Escanear_LasApartadasPorUnRastreoSinTerminar_PasanAlInformeEnElQueVuelvenASalir(bool reintentoDeLaApp)
    {
        EscribirInformeDeLaApp(ClaveApp, InformeConCuatro);
        await EjecucionConInformeAsync(ClaveApp, EstadoEjecucion.Error);
        await _rastreos.EscanearAsync();
        var fallido = await RastreoAsync(ClaveApp);
        var idDeLever = (await _rastreos.ObtenerAsync(fallido.Id))!.Ofertas.Single(o => o.Enlace == DeLever).Id;

        // El segundo informe trae la de Lever (con otra línea y otro texto), la de fuera y una nueva.
        Reloj.Avanzar(TimeSpan.FromMinutes(30));
        const string nueva = "https://jobs.ashbyhq.com/ficticia/4201";
        var segundo = "# Segundo intento\n\n- **Medio · Empresa A — Backend sénior** " + DeLever + "/\n" +
            "- **Alto · Empresa D — Datos** " + DeFuera + "\n- **Alto · Empresa H — .NET** " + nueva + "\n";
        if (reintentoDeLaApp)
        {
            EscribirInformeDeLaApp(ClaveAppSegundo, segundo);
            await EjecucionConInformeAsync(ClaveAppSegundo, EstadoEjecucion.Ok);
        }
        else EscribirInforme(ClaveAppSegundo, segundo);

        var resultado = await _rastreos.EscanearAsync();

        // La recuperada cuenta como nueva, igual que la que no estaba.
        Assert.Equal((1, 0, 2), (resultado.RastreosNuevos, resultado.RastreosActualizados, resultado.OfertasNuevas));
        Assert.Equal(
        [
            (DeLever + "/", EstadoOfertaRastreo.Pendiente, null),
            (nueva, EstadoOfertaRastreo.Pendiente, null)
        ], await OfertasDeAsync(ClaveAppSegundo));
        var recuperada = (await _rastreos.ObtenerAsync((await RastreoAsync(ClaveAppSegundo)).Id))!.Ofertas[0];
        // Es la misma fila, con lo que dice de ella el informe nuevo.
        Assert.Equal((idDeLever, 3, "Backend sénior", Encaje.Medio, Reloj.AhoraUtc),
            (recuperada.Id, recuperada.Linea, recuperada.Puesto, recuperada.Encaje, recuperada.FechaEstado));
        // En el fallido se quedan las que no han vuelto a salir y la de fuera, que no era «sin comprobar».
        Assert.Equal(
        [
            (DeInfojobs, EstadoOfertaRastreo.Ignorada, ReglasInformeRastreo.MotivoRastreoSinTerminar),
            (DeGreenhouse, EstadoOfertaRastreo.Ignorada, ReglasInformeRastreo.MotivoRastreoSinTerminar),
            (DeFuera, EstadoOfertaRastreo.Ignorada, ReglasInformeRastreo.MotivoEnlaceDeFuera)
        ], await OfertasDeAsync(ClaveApp));

        // Volver a buscar no la mueve otra vez ni crea nada.
        var otra = await _rastreos.EscanearAsync();
        Assert.Equal((0, 0, 0), (otra.RastreosNuevos, otra.RastreosActualizados, otra.OfertasNuevas));
    }

    [Fact]
    public async Task Escanear_SiElInformeDelRastreoSinTerminarCambia_SusApartadasNoSeMuevenNiVuelvenAPendiente()
    {
        EscribirInformeDeLaApp(ClaveApp, InformeConCuatro);
        await EjecucionConInformeAsync(ClaveApp, EstadoEjecucion.Error);
        await _rastreos.EscanearAsync();

        // El mismo informe, tocado dentro del margen: sigue siendo el de la ejecución fallida.
        File.AppendAllText(Path.Combine(_carpeta, "rastreos", "rastreo_2026-11-08.md"), "\nUna línea más.\n");
        File.SetLastWriteTimeUtc(Path.Combine(_carpeta, "rastreos", "rastreo_2026-11-08.md"), Reloj.AhoraUtc);
        var resultado = await _rastreos.EscanearAsync();

        Assert.Equal((0, 1, 0), (resultado.RastreosNuevos, resultado.RastreosActualizados, resultado.OfertasNuevas));
        Assert.All(await OfertasDeAsync(ClaveApp), o => Assert.Equal(EstadoOfertaRastreo.Ignorada, o.Estado));
        Assert.Equal(4, (await OfertasDeAsync(ClaveApp)).Length);
    }

    [Fact]
    public async Task Escanear_UnInformeDeMasDe200KB_NoSeLeeYLoAvisa()
    {
        EscribirInforme(ClaveApp, InformeConCuatro + new string('a', ReglasInformeRastreo.TamanoMaximoBytes));

        var resultado = await _rastreos.EscanearAsync();

        Assert.Equal(["No se ha leído «rastreo_2026-11-08.md» porque ocupa más de 200 KB."], resultado.Avisos);
        Assert.Equal(2, resultado.RastreosNuevos);
        await using var db = CreateContext();
        Assert.False(await db.Rastreos.AnyAsync(r => r.Clave == ClaveApp, cancellationToken: TestContext.Current.CancellationToken));
        Assert.False(await db.OfertasRastreo.AnyAsync(o => o.Enlace == DeLever, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Ignorar_UnaApartadaPorLaApp_PasaASerDeEduardoYPierdeElMotivo()
    {
        var ahora = new DateTime(2026, 11, 16, 11, 0, 0, DateTimeKind.Utc);
        var oferta = new OfertaRastreo { Enlace = DeLever };
        oferta.Apartar(ReglasInformeRastreo.MotivoRastreoSinTerminar, ahora);

        oferta.Ignorar(ahora.AddHours(1));

        Assert.Equal((EstadoOfertaRastreo.Ignorada, (string?)null, ahora.AddHours(1)), (oferta.Estado, oferta.MotivoApartada, oferta.FechaEstado));
        // Ya es suya: repetirlo no cambia ni la fecha, y la app no la vuelve a apartar con otro motivo.
        oferta.Ignorar(ahora.AddHours(2));
        Assert.False(oferta.Apartar("Otro.", ahora.AddHours(3)));
        Assert.Equal(((string?)null, ahora.AddHours(1)), (oferta.MotivoApartada, oferta.FechaEstado));
    }

    [Fact]
    public async Task Ignorar_UnaApartadaSinComprobar_YaNoPasaAlInformeEnElQueVuelveASalir()
    {
        EscribirInformeDeLaApp(ClaveApp, InformeConCuatro);
        await EjecucionConInformeAsync(ClaveApp, EstadoEjecucion.Error);
        await _rastreos.EscanearAsync();
        var fallido = await RastreoAsync(ClaveApp);
        var deLever = (await _rastreos.ObtenerAsync(fallido.Id))!.Ofertas.Single(o => o.Enlace == DeLever);
        Assert.Equal(ReglasInformeRastreo.MotivoRastreoSinTerminar, deLever.MotivoApartada);

        var ignorada = await _rastreos.IgnorarAsync(deLever.Id);

        Assert.Equal((EstadoOfertaRastreo.Ignorada, (string?)null), (ignorada!.Estado, ignorada.MotivoApartada));
        // Vuelve a salir en otro informe, junto con la de InfoJobs, que nadie ha tocado: solo se mueve esa.
        Reloj.Avanzar(TimeSpan.FromMinutes(30));
        EscribirInforme(ClaveAppSegundo, "- **Alto · Empresa A — Backend** " + DeLever + "\n- **Medio · Empresa B — .NET** " + DeInfojobs + "\n");
        await _rastreos.EscanearAsync();

        Assert.Equal([(DeInfojobs, EstadoOfertaRastreo.Pendiente, null)], await OfertasDeAsync(ClaveAppSegundo));
        Assert.Contains((DeLever, EstadoOfertaRastreo.Ignorada, (string?)null), await OfertasDeAsync(ClaveApp));
    }

    [Fact]
    public void Apartar_SoloUnaPendiente_YConvertirLeQuitaElMotivo()
    {
        var ahora = new DateTime(2026, 11, 16, 11, 0, 0, DateTimeKind.Utc);
        var oferta = new OfertaRastreo { Enlace = DeFuera };

        Assert.True(oferta.Apartar("Motivo.", ahora));
        Assert.Equal((EstadoOfertaRastreo.Ignorada, "Motivo.", ahora), (oferta.Estado, oferta.MotivoApartada, oferta.FechaEstado));
        // Ya está dejada de lado: ni cambia de motivo ni de fecha.
        Assert.False(oferta.Apartar("Otro.", ahora.AddHours(1)));
        Assert.Equal(("Motivo.", ahora), (oferta.MotivoApartada, oferta.FechaEstado));
        oferta.Convertir(7, ahora.AddHours(2));
        Assert.Null(oferta.MotivoApartada);
        Assert.False(oferta.Apartar("Otro.", ahora.AddHours(3)));
        Assert.Equal(EstadoOfertaRastreo.Convertida, oferta.Estado);

        Assert.Throws<ArgumentException>(() => new OfertaRastreo().Apartar(" ", ahora));
        Assert.Throws<ArgumentException>(() => new OfertaRastreo().Apartar(new string('m', OfertaRastreo.LargoMotivoApartada + 1), ahora));
    }

    [Fact]
    public async Task MarcarDeLaApp_QueNoExiste_NullYNoCambiaNada()
    {
        await _rastreos.EscanearAsync();
        var ejecucionId = await EjecucionRastreoAsync();

        Assert.Null(await _rastreos.MarcarDeLaAppAsync(ClaveApp, ejecucionId));

        await using var db = CreateContext();
        Assert.Equal(2, await db.Rastreos.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.False(await db.Rastreos.AnyAsync(r => r.Origen == OrigenRastreo.App || r.EjecucionAgenteId != null, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task MarcarDeLaApp_ClaveConBarraInvertida_MarcaElMismoRastreo()
    {
        EscribirInforme(ClaveApp, "- **Alto · Empresa A — Backend** https://ejemplo.com/ofertas/4001\n");
        await _rastreos.EscanearAsync();
        var ejecucionId = await EjecucionRastreoAsync();
        var rastreo = await RastreoAsync(ClaveApp);

        var marcado = await _rastreos.MarcarDeLaAppAsync(@"rastreos\rastreo_2026-11-08.md", ejecucionId);

        Assert.Equal(new RastreoDeLaAppDto(rastreo.Id, 1), marcado);
        Assert.Equal(OrigenRastreo.App, (await RastreoAsync(ClaveApp)).Origen);
    }

    [Fact]
    public async Task MarcarDeLaApp_EjecucionQueNoExiste_ReglaNegocioYNoCambiaNada()
    {
        EscribirInforme(ClaveApp, "- **Alto · Empresa A — Backend** https://ejemplo.com/ofertas/4001\n");
        await _rastreos.EscanearAsync();

        var error = await Assert.ThrowsAsync<ReglaNegocioException>(() => _rastreos.MarcarDeLaAppAsync(ClaveApp, 999));

        Assert.Equal("La ejecución de este rastreo ya no existe: no se ha marcado como lanzado desde la app.", error.Message);
        var rastreo = await RastreoAsync(ClaveApp);
        Assert.Equal(OrigenRastreo.TareaLunes, rastreo.Origen);
        Assert.Null(rastreo.EjecucionAgenteId);
    }

    [Fact]
    public async Task MarcarDeLaApp_DosInformesDelMismoDia_DosRastreosYSoloSeMarcaElPedido()
    {
        EscribirInforme(ClaveApp, "- **Alto · Empresa A — Backend** https://ejemplo.com/ofertas/4001\n");
        // El segundo repite la 4001 (se queda en el primero) y trae otras dos.
        EscribirInforme(ClaveAppSegundo, "- **Alto · Empresa A — Backend** https://ejemplo.com/ofertas/4001\n" +
            "- **Medio · Empresa C — Java** https://ejemplo.com/ofertas/4003\n" +
            "- **Bajo · Empresa D — PHP** https://ejemplo.com/ofertas/4004\n");

        var resultado = await _rastreos.EscanearAsync();

        Assert.Empty(resultado.Avisos);
        Assert.Equal((4, 0, 11, 0, 3), Cuentas(resultado));
        var primero = await RastreoAsync(ClaveApp);
        var segundo = await RastreoAsync(ClaveAppSegundo);
        Assert.Equal(new DateOnly(2026, 11, 8), primero.Fecha);
        Assert.Equal(new DateOnly(2026, 11, 8), segundo.Fecha);
        Assert.Equal(ClaveAppSegundo, segundo.RutaInforme);

        var ejecucionId = await EjecucionRastreoAsync();
        var marcado = await _rastreos.MarcarDeLaAppAsync(ClaveAppSegundo, ejecucionId);

        Assert.Equal(new RastreoDeLaAppDto(segundo.Id, 2), marcado);
        Assert.Equal(OrigenRastreo.App, (await RastreoAsync(ClaveAppSegundo)).Origen);
        var sinMarcar = await RastreoAsync(ClaveApp);
        Assert.Equal(OrigenRastreo.TareaLunes, sinMarcar.Origen);
        Assert.Null(sinMarcar.EjecucionAgenteId);
    }
}
