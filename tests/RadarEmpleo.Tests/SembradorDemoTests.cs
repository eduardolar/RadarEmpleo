using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using RadarEmpleo.Api.Configuracion;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Demo;
using RadarEmpleo.Tests.Api;

namespace RadarEmpleo.Tests;

/// <summary>
/// El sembrador de la demo (F13, PR 5): Inicio siempre tiene vencidos, cosas de hoy y de los próximos días; están los siete
/// estados; sembrar dos veces da lo mismo; nunca siembra en Local; una Curriculum ajena o con enlaces no se toca; y la API
/// en Demo arranca sembrada. Todo con una BD y carpetas temporales.
/// </summary>
public sealed class SembradorDemoTests : ArnesSqliteTests, IDisposable
{
    private readonly string _raiz = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"radar-sembrador-{Guid.NewGuid():N}")).FullName;

    private string Curriculum => Path.Combine(_raiz, "Curriculum");

    /// <summary>La BD de los tests es en memoria; esta ruta solo dice dónde está su carpeta, la de la Curriculum.</summary>
    private string RutaBd => Path.Combine(_raiz, "radar-demo.db");

    private SembradorDemo Sembrador(bool esDemo = true, string? datosEjemplo = null, Action? alApartarLaVieja = null, string? curriculum = null,
        IExportadorRadar? exportador = null)
    {
        var opciones = new OpcionesDemo(esDemo, curriculum ?? Curriculum, datosEjemplo ?? FabricaApi.CarpetaDatosEjemplo, RutaBd);
        var preparador = new PreparadorCarpetaDemo(opciones) { AlApartarLaVieja = alApartarLaVieja };
        return new SembradorDemo(Factory, Reloj, opciones, preparador,
            exportador ?? new ExportadorRadarMd(Factory, new RutasCurriculum(preparador.Carpeta), Reloj, NullLogger<ExportadorRadarMd>.Instance));
    }

    /// <summary>El id de la demo, el de junto a su BD.</summary>
    private string IdDeLaDemo => File.ReadAllText(Path.Combine(_raiz, PreparadorCarpetaDemo.ArchivoId));

    public static TheoryData<DateTime> Momentos => new()
    {
        // 03:30 en Madrid del día que se adelanta el reloj, 23:30 del día que se atrasa y un miércoles por la mañana.
        new DateTime(2026, 3, 29, 1, 30, 0, DateTimeKind.Utc),
        new DateTime(2026, 10, 25, 22, 30, 0, DateTimeKind.Utc),
        new DateTime(2026, 12, 2, 7, 0, 0, DateTimeKind.Utc)
    };

    [Theory]
    [MemberData(nameof(Momentos))]
    public async Task Inicio_TieneVencidos_DeHoy_YDeLosProximosDias(DateTime ahora)
    {
        Reloj.AhoraUtc = ahora;
        await Sembrador().SembrarAsync(TestContext.Current.CancellationToken);

        var panel = await NuevoRecordatorios().PanelHoyAsync();

        Assert.Equal(ReglasRecordatorio.DiaMadrid(ahora), panel.Hoy);
        Assert.Equal(["Escribir para preguntar por la segunda entrevista", "Plazo: mandar el CV a Atalaya Datos",
                "Seguimiento: Programador/a C# (Unity) en Quimera Games"],
            Titulos(panel.ParaHoy.Where(r => ReglasRecordatorio.DiaMadrid(r.FechaHora) < panel.Hoy)));
        Assert.Equal(["Actualizar el portfolio con las capturas nuevas", "Entrevista por videollamada con Alcor Movilidad",
                "Pedir una carta de referencia a la tutora de prácticas", "Seguimiento: Desarrollador/a .NET para software sanitario en Retama Salud"],
            Titulos(panel.ParaHoy.Where(r => ReglasRecordatorio.DiaMadrid(r.FechaHora) == panel.Hoy)));
        Assert.Equal(["Entrevista técnica con Zarzal Ingeniería", "Plazo: la inscripción cierra en tres días", "Publicar en LinkedIn el resumen del portfolio",
                "Responder a la oferta de Cometa Agro", "Seguimiento: Desarrollador/a de integraciones .NET en Sauce Energía"],
            Titulos(panel.Proximos));
        Assert.Equal(["Revisar las ofertas del rastreo"], Titulos(panel.HechosHoy));
        Assert.Equal([("Tejo Seguros", 12), ("Umbral Educación", 20)], panel.SinRespuesta.Select(c => (c.Empresa, c.DiasDesdeEnvio)));
        Assert.Equal(1, panel.SinRespuestaAntiguas);
    }

    private static string[] Titulos(IEnumerable<RecordatorioAgendaDto> recordatorios) =>
        recordatorios.Select(r => r.Titulo).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public async Task Siembra_LosSieteEstados_ConHistorialNotasMotivosDocumentosYRastreo()
    {
        await Sembrador().SembrarAsync(TestContext.Current.CancellationToken);

        await using var db = CreateContext();
        var candidaturas = await db.Candidaturas.Include(c => c.Empresa).Include(c => c.Documentos).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(new Dictionary<EstadoCandidatura, int>
            {
                [EstadoCandidatura.Detectada] = 5, [EstadoCandidatura.Preparada] = 4, [EstadoCandidatura.Enviada] = 6,
                [EstadoCandidatura.Entrevista] = 3, [EstadoCandidatura.Oferta] = 1, [EstadoCandidatura.Descartada] = 4,
                [EstadoCandidatura.Cerrada] = 2
            },
            candidaturas.GroupBy(c => c.Estado).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count()));
        Assert.All(candidaturas.Where(c => c.Estado == EstadoCandidatura.Descartada), c => Assert.NotNull(c.MotivoDescarte));
        Assert.Equal(63, await db.CambiosEstado.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
        // Y las del correo y la solicitud por LinkedIn que salieron (SembradorEnviosDemo).
        Assert.Equal(6, await db.Notas.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(Enum.GetValues<TipoRecordatorio>(), (await db.Recordatorios.Select(r => r.Tipo).Distinct().ToListAsync(cancellationToken: TestContext.Current.CancellationToken)).Order());
        Assert.All(candidaturas, c => Assert.EndsWith(".example.com", new Uri(c.Enlace!).Host));

        // Los CV de la ficha están en su sitio, con su hash (los de las preparaciones son de SembradorAgentesDemoTests).
        var documentos = candidaturas.SelectMany(c => c.Documentos).Where(d => d.Origen == OrigenDocumento.Manual).ToList();
        Assert.Equal(3, documentos.Count);
        var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(FabricaApi.CarpetaDatosEjemplo, PreparadorCarpetaDemo.CvDeEjemplo))));
        Assert.All(documentos, d => Assert.Equal((true, hash), (File.Exists(Path.Combine(Curriculum, d.RutaRelativa)), d.HashSha256)));

        // El rastreo de hoy: una oferta de una empresa que ya está en el tablero («Puede que ya la tengas») y otra ya pasada.
        var ofertas = await db.OfertasRastreo.Where(o => o.Rastreo.Clave == "rastreos/rastreo_2026-10-27.md").ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(6, ofertas.Count);
        var retama = Assert.Single(ofertas, o => o.Empresa == "Retama Salud");
        Assert.Equal(EstadoOfertaRastreo.Pendiente, retama.Estado);
        Assert.Contains(candidaturas, c => c.Empresa.Nombre == "Retama Salud" && Enlaces.ParaComparar(c.Enlace) != Enlaces.ParaComparar(retama.Enlace));
        var cierzo = Assert.Single(ofertas, o => o.Empresa == "Cierzo Digital");
        Assert.Equal((EstadoOfertaRastreo.Convertida, candidaturas.Single(c => c.Empresa.Nombre == "Cierzo Digital").Id), (cierzo.Estado, cierzo.CandidaturaId!.Value));
        Assert.Equal(1, ofertas.Count(o => o.Estado == EstadoOfertaRastreo.Ignorada));

        // La carpeta: la marca (con el id de junto a la BD, nada de la ruta), el registro y el perfil con sus nombres y las
        // dos semanas.
        Assert.Matches("^[0-9a-f]{32}$", IdDeLaDemo);
        var marca = File.ReadAllLines(Path.Combine(Curriculum, PreparadorCarpetaDemo.Marca));
        Assert.Equal((2, IdDeLaDemo), (marca.Length, marca[1]));
        Assert.DoesNotContain(Path.GetFileName(_raiz), marca[0], StringComparison.OrdinalIgnoreCase);
        Assert.Equal(File.ReadAllText(FabricaApi.RutaPerfilEjemplo), File.ReadAllText(Path.Combine(Curriculum, RutasCurriculum.ArchivoPerfil)));
        Assert.Equal(File.ReadAllText(FabricaApi.RutaRegistroEjemplo), File.ReadAllText(Path.Combine(Curriculum, RutasCurriculum.ArchivoRegistro)));
        Assert.True(Directory.Exists(Path.Combine(Curriculum, "Candidaturas", "Semana 2026-10-26 (26 oct - 1 nov)")));
        Assert.True(Directory.Exists(Path.Combine(Curriculum, "Candidaturas", "Semana 2026-10-19 (19 - 25 oct)")));
    }

    [Fact]
    public async Task SembrarDosVeces_DaLoMismo_AunqueEntreMediasSeHayaCambiadoAlgo()
    {
        await Sembrador().SembrarAsync(TestContext.Current.CancellationToken);
        var primera = await FotoAsync();

        await using (var db = CreateContext())
        {
            var candidatura = await db.Candidaturas.Include(c => c.Recordatorios).FirstAsync(cancellationToken: TestContext.Current.CancellationToken);
            candidatura.CambiarEstado(EstadoCandidatura.Cerrada, Reloj.AhoraUtc, Origen.Manual);
            db.Candidaturas.Add(Candidatura.Nueva(new Empresa { Nombre = "Visitante", NombreNormalizado = "visitante" }, "Puesto", Reloj.AhoraUtc, Origen.Manual));
            (await db.Envios.SingleAsync(e => e.Estado == EstadoEnvio.EsperaTuOk, cancellationToken: TestContext.Current.CancellationToken)).Cancelar(Reloj.AhoraUtc);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        Directory.CreateDirectory(Path.Combine(Curriculum, "radar"));
        File.WriteAllText(Path.Combine(Curriculum, "radar", "candidaturas.md"), "de un visitante");
        File.WriteAllText(Path.Combine(Curriculum, "radar", "envios.md"), "de un visitante");
        await Sembrador().SembrarAsync(TestContext.Current.CancellationToken);

        Assert.Equal(primera, await FotoAsync());
    }

    /// <summary>Todo lo sembrado (con los ids) y los archivos de la carpeta con su contenido, en un texto.</summary>
    private async Task<string> FotoAsync()
    {
        await using var db = CreateContext();
        var foto = new
        {
            Candidaturas = await db.Candidaturas.OrderBy(c => c.Id).Select(c => new { c.Id, c.EmpresaId, c.Puesto, c.Estado, c.FechaEstado, c.FechaEnvio, c.MotivoDescarte, c.Enlace }).ToListAsync(),
            Historial = await db.CambiosEstado.OrderBy(h => h.Id).Select(h => new { h.Id, h.CandidaturaId, h.De, h.A, h.Fecha, h.SeguimientoCreadoId, h.SeguimientoCerradoId }).ToListAsync(),
            Recordatorios = await db.Recordatorios.OrderBy(r => r.Id).Select(r => new { r.Id, r.CandidaturaId, r.Tipo, r.Titulo, r.FechaHora, r.Hecho, r.FechaHecho }).ToListAsync(),
            Notas = await db.Notas.OrderBy(n => n.Id).Select(n => new { n.Id, n.CandidaturaId, n.Texto, n.Fecha }).ToListAsync(),
            Documentos = await db.Documentos.OrderBy(d => d.Id).Select(d => new { d.Id, d.CandidaturaId, d.RutaRelativa, d.HashSha256 }).ToListAsync(),
            Preparaciones = await db.Preparaciones.OrderBy(p => p.Id).Select(p => new { p.Id, p.CandidaturaId, p.Estado, p.Vuelta, p.InformeRevisorJson, p.FechaEstado }).ToListAsync(),
            Ejecuciones = await db.EjecucionesAgente.OrderBy(e => e.Id).Select(e => new { e.Id, e.Tarea, e.CandidaturaId, e.ParametrosJson, e.ResultadoJson, e.Fin }).ToListAsync(),
            Ofertas = await db.OfertasRastreo.OrderBy(o => o.Id).Select(o => new { o.Id, o.RastreoId, o.Enlace, o.Estado, o.CandidaturaId }).ToListAsync(),
            Envios = await db.Envios.OrderBy(e => e.Id).Select(e => new { e.Id, e.CandidaturaId, e.PreparacionId, e.Estado, e.CuentaRemitente, e.Destino,
                e.Asunto, e.Cuerpo, e.AdjuntosJson, e.HashResumen, e.FechaAlta, e.FechaEstado, e.ConfirmadoEn, e.FechaEnvio, e.TextoConfirmacion, e.Error }).ToListAsync(),
            Archivos = Directory.GetFiles(Curriculum, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
                .Select(a => $"{Path.GetRelativePath(Curriculum, a)} {Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(a)))}").ToList()
        };
        return JsonSerializer.Serialize(foto);
    }

    [Fact]
    public async Task EnLocal_NuncaSiembra_NiTocaLaBdNiLaCarpeta()
    {
        await SembrarUnaCandidaturaPropiaAsync();
        // Aunque la carpeta parezca de la demo: el modo se mira antes que nada.
        Directory.CreateDirectory(Curriculum);
        File.WriteAllText(Path.Combine(Curriculum, PreparadorCarpetaDemo.Marca), "");
        File.WriteAllText(Path.Combine(Curriculum, RutasCurriculum.ArchivoPerfil), "mi perfil");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Sembrador(esDemo: false).SembrarAsync(TestContext.Current.CancellationToken));
        var preparador = Assert.Throws<InvalidOperationException>(() =>
            new PreparadorCarpetaDemo(new OpcionesDemo(false, Curriculum, FabricaApi.CarpetaDatosEjemplo, RutaBd)).Construir(new DateOnly(2026, 10, 27), Reloj.AhoraUtc));

        Assert.Equal((PreparadorCarpetaDemo.MensajeLocal, PreparadorCarpetaDemo.MensajeLocal), (error.Message, preparador.Message));
        await AssertSoloLaCandidaturaPropiaAsync();
        Assert.Equal([PreparadorCarpetaDemo.Marca, RutasCurriculum.ArchivoPerfil], Directory.GetFileSystemEntries(Curriculum).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("mi perfil", File.ReadAllText(Path.Combine(Curriculum, RutasCurriculum.ArchivoPerfil)));
    }

    [Fact]
    public async Task UnaCurriculumConArchivosYSinLaMarca_NoSePisa_NiSeTocaLaBd()
    {
        Directory.CreateDirectory(Curriculum);
        File.WriteAllText(Path.Combine(Curriculum, RutasCurriculum.ArchivoPerfil), "mi perfil");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Sembrador().SembrarAsync(TestContext.Current.CancellationToken));

        Assert.Equal(PreparadorCarpetaDemo.MensajeSinMarca, error.Message);
        AssertSoloMiPerfil();
        await using var db = CreateContext();
        Assert.Equal(0, await db.Candidaturas.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    /// <summary>Una Curriculum de otra demo copiada o movida junto a esta BD lleva el id de la otra: no se borra.</summary>
    [Fact]
    public async Task UnaMarcaDeOtraDemo_NoSePisa()
    {
        Directory.CreateDirectory(Curriculum);
        File.WriteAllText(Path.Combine(Curriculum, RutasCurriculum.ArchivoPerfil), "mi perfil");
        File.WriteAllText(Path.Combine(Curriculum, PreparadorCarpetaDemo.Marca), $"Carpeta de la demo. Id de la demo:\n{new string('0', 32)}\n");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Sembrador().SembrarAsync(TestContext.Current.CancellationToken));

        Assert.Equal(PreparadorCarpetaDemo.MensajeMarcaDeOtraCarpeta, error.Message);
        Assert.Equal([PreparadorCarpetaDemo.Marca, RutasCurriculum.ArchivoPerfil],
            Directory.GetFileSystemEntries(Curriculum).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("mi perfil", File.ReadAllText(Path.Combine(Curriculum, RutasCurriculum.ArchivoPerfil)));
        Assert.Equal(["Curriculum"], Directory.GetDirectories(_raiz).Select(Path.GetFileName));
    }

    /// <summary>Una BD con datos que no ha sembrado la demo (sin su marca) no se vacía, y la carpeta ni se crea.</summary>
    [Fact]
    public async Task UnaBdConDatosQueNoSonDeLaDemo_NoSeVacia()
    {
        await SembrarUnaCandidaturaPropiaAsync();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Sembrador().SembrarAsync(TestContext.Current.CancellationToken));

        Assert.Equal(SembradorDemo.MensajeBdAjena, error.Message);
        await AssertSoloLaCandidaturaPropiaAsync();
        Assert.False(Directory.Exists(Curriculum));
    }

    /// <summary>
    /// Con un archivo de la Curriculum abierto, la vieja no se puede cambiar: queda entera, con su marca, sin restos de la
    /// nueva, y el siguiente resembrado funciona.
    /// </summary>
    [FactSoloWindows("Windows no deja renombrar una carpeta con un archivo abierto dentro")]
    public async Task ConUnArchivoAbierto_LaCarpetaQuedaConSuMarca_YElSiguienteResembradoFunciona()
    {
        await Sembrador().SembrarAsync();
        var perfil = Path.Combine(Curriculum, RutasCurriculum.ArchivoPerfil);

        using (new FileStream(perfil, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var error = await Assert.ThrowsAnyAsync<Exception>(() => Sembrador().SembrarAsync());
            Assert.True(error is IOException or UnauthorizedAccessException, error.GetType().Name);
        }

        Assert.True(File.Exists(Path.Combine(Curriculum, PreparadorCarpetaDemo.Marca)));
        Assert.Equal(["Curriculum"], Directory.GetDirectories(_raiz).Select(Path.GetFileName));
        await Sembrador().SembrarAsync();
        Assert.True(File.Exists(Path.Combine(Curriculum, PreparadorCarpetaDemo.Marca)));
        Assert.Equal(["Curriculum"], Directory.GetDirectories(_raiz).Select(Path.GetFileName));
    }

    /// <summary>Con una barra al final de la ruta de la Curriculum, la demo se siembra igual (y en el mismo sitio).</summary>
    [Fact]
    public async Task UnaCurriculumConBarraAlFinal_SeSiembra()
    {
        await Sembrador(curriculum: Curriculum + Path.DirectorySeparatorChar).SembrarAsync(TestContext.Current.CancellationToken);
        await Sembrador(curriculum: Curriculum + Path.DirectorySeparatorChar).SembrarAsync(TestContext.Current.CancellationToken);

        Assert.Equal(IdDeLaDemo, File.ReadAllLines(Path.Combine(Curriculum, PreparadorCarpetaDemo.Marca))[1]);
        Assert.Equal(["Curriculum"], Directory.GetDirectories(_raiz).Select(Path.GetFileName));
    }

    /// <summary>
    /// La carrera: entre apartar la vieja y poner la nueva aparece una carpeta vacía en su sitio (algo que la crea). La nueva
    /// no puede ocuparlo, la vieja vuelve con su marca, sale el fallo de la nueva y el siguiente resembrado funciona.
    /// </summary>
    [Fact]
    public async Task SiAlgoCreaLaCarpetaEntreLosDosCambios_LaViejaVuelveASuSitio()
    {
        await Sembrador().SembrarAsync(TestContext.Current.CancellationToken);
        var antes = await FotoAsync();

        await Assert.ThrowsAsync<IOException>(() => Sembrador(alApartarLaVieja: () => Directory.CreateDirectory(Curriculum)).SembrarAsync(TestContext.Current.CancellationToken));

        Assert.Equal(antes, await FotoAsync());
        Assert.Equal(["Curriculum"], Directory.GetDirectories(_raiz).Select(Path.GetFileName));
        await Sembrador().SembrarAsync(TestContext.Current.CancellationToken);
        Assert.Equal(antes, await FotoAsync());
    }

    /// <summary>
    /// Si en el sitio aparece una carpeta con algo dentro, la vieja tampoco puede volver: sale el fallo de la nueva (el
    /// primero) junto al de la vuelta, la vieja se queda apartada con su marca y lo de dentro no se toca.
    /// </summary>
    [Fact]
    public async Task SiLaViejaNoPuedeVolver_SalenLosDosFallos_YNoSeBorraNada()
    {
        await Sembrador().SembrarAsync(TestContext.Current.CancellationToken);

        var error = await Assert.ThrowsAsync<AggregateException>(() => Sembrador(alApartarLaVieja: () =>
        {
            Directory.CreateDirectory(Curriculum);
            File.WriteAllText(Path.Combine(Curriculum, "dato.md"), "dato");
        }).SembrarAsync(TestContext.Current.CancellationToken));

        Assert.Equal(PreparadorCarpetaDemo.MensajeSinDeshacer, error.Message.Split(" (")[0]);
        Assert.Equal(2, error.InnerExceptions.Count);
        Assert.All(error.InnerExceptions, e => Assert.IsType<IOException>(e));
        Assert.Equal(["dato.md"], Directory.GetFileSystemEntries(Curriculum).Select(Path.GetFileName));
        var apartada = Assert.Single(Directory.GetDirectories(_raiz, "Curriculum.borrando-*"));
        Assert.Equal(IdDeLaDemo, File.ReadAllLines(Path.Combine(apartada, PreparadorCarpetaDemo.Marca))[1]);
        Assert.Equal(2, Directory.GetDirectories(_raiz).Length);
    }

    /// <summary>
    /// Los restos de un resembrado cortado: los de esta demo se borran; los que no tienen marca o llevan la de otra demo se
    /// quedan como están.
    /// </summary>
    [Fact]
    public async Task LosRestosDeEstaDemo_SeBorran_YLosDemasNo()
    {
        await Sembrador().SembrarAsync(TestContext.Current.CancellationToken);
        var propio = Resto("Curriculum.nueva-propio", IdDeLaDemo);
        var otraDemo = Resto("Curriculum.borrando-otra", new string('0', 32));
        var sinMarca = Directory.CreateDirectory(Path.Combine(_raiz, "Curriculum.nueva-sinmarca")).FullName;
        File.WriteAllText(Path.Combine(sinMarca, "dato.md"), "dato");

        await Sembrador().SembrarAsync(TestContext.Current.CancellationToken);

        Assert.False(Directory.Exists(propio));
        Assert.Equal(["Curriculum", "Curriculum.borrando-otra", "Curriculum.nueva-sinmarca"],
            Directory.GetDirectories(_raiz).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal([PreparadorCarpetaDemo.Marca, "dato.md"], Directory.GetFileSystemEntries(otraDemo).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(["dato.md"], Directory.GetFileSystemEntries(sinMarca).Select(Path.GetFileName));
    }

    /// <summary>Un resto que es un enlace (aunque lleve a una carpeta con la marca buena) no se borra, ni lo de su destino.</summary>
    [FactConEnlacesSimbolicos]
    public async Task UnRestoQueEsUnEnlace_NoSeToca()
    {
        await Sembrador().SembrarAsync();
        var fuera = Resto("fuera", IdDeLaDemo);
        var enlace = Path.Combine(_raiz, "Curriculum.borrando-enlace");
        Directory.CreateSymbolicLink(enlace, fuera);
        try
        {
            await Sembrador().SembrarAsync();

            Assert.True(new DirectoryInfo(enlace).LinkTarget is not null);
            Assert.Equal([PreparadorCarpetaDemo.Marca, "dato.md"], Directory.GetFileSystemEntries(fuera).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        }
        finally
        {
            Directory.Delete(enlace);
        }
    }

    /// <summary>Una carpeta junto a la Curriculum con una marca con ese id y un archivo.</summary>
    private string Resto(string nombre, string id)
    {
        var carpeta = Directory.CreateDirectory(Path.Combine(_raiz, nombre)).FullName;
        File.WriteAllText(Path.Combine(carpeta, PreparadorCarpetaDemo.Marca), $"Carpeta de la demo. Id de la demo:\n{id}\n");
        File.WriteAllText(Path.Combine(carpeta, "dato.md"), "dato");
        return carpeta;
    }

    /// <summary>Una subcarpeta de la Curriculum que es un enlace hacia fuera: no se borra nada de fuera ni se escribe por él.</summary>
    [FactConEnlacesSimbolicos]
    public async Task UnaSubcarpetaQueEsUnEnlaceHaciaFuera_NoSeToca()
    {
        await Sembrador().SembrarAsync();
        var fuera = Directory.CreateDirectory(Path.Combine(_raiz, "fuera")).FullName;
        File.WriteAllText(Path.Combine(fuera, "dato.md"), "dato de fuera");
        var rastreos = Path.Combine(Curriculum, RutasCurriculum.CarpetaInformesRastreo);
        Directory.Delete(rastreos, recursive: true);
        Directory.CreateSymbolicLink(rastreos, fuera);
        try
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Sembrador().SembrarAsync());

            Assert.Equal(PreparadorCarpetaDemo.MensajeEnlace, error.Message);
            Assert.Equal(["dato.md"], Directory.GetFileSystemEntries(fuera).Select(Path.GetFileName));
            Assert.True(new DirectoryInfo(rastreos).LinkTarget is not null);
            Assert.True(File.Exists(Path.Combine(Curriculum, PreparadorCarpetaDemo.Marca)));
        }
        finally
        {
            Directory.Delete(rastreos);
        }
    }

    /// <summary>Una Curriculum que es ella misma un enlace (aunque lleve a una carpeta con su marca buena) no es de la demo.</summary>
    [FactConEnlacesSimbolicos]
    public async Task UnaCurriculumQueEsUnEnlace_NoSeToca()
    {
        // Una demo de verdad (su marca lleva el id bueno), movida fuera y enlazada en su sitio.
        await Sembrador().SembrarAsync();
        var fuera = Path.Combine(_raiz, "fuera");
        Directory.Move(Curriculum, fuera);
        foreach (var carpeta in Directory.GetDirectories(fuera)) Directory.Delete(carpeta, recursive: true);
        foreach (var archivo in Directory.GetFiles(fuera).Where(a => Path.GetFileName(a) != PreparadorCarpetaDemo.Marca)) File.Delete(archivo);
        File.WriteAllText(Path.Combine(fuera, "dato.md"), "dato de fuera");
        Directory.CreateSymbolicLink(Curriculum, fuera);
        try
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Sembrador().SembrarAsync());

            Assert.Equal(PreparadorCarpetaDemo.MensajeCurriculumAjena, error.Message);
            Assert.Equal([PreparadorCarpetaDemo.Marca, "dato.md"], Directory.GetFileSystemEntries(fuera).Select(Path.GetFileName).Order(StringComparer.Ordinal));
            Assert.Equal(["Curriculum", "fuera"], Directory.GetDirectories(_raiz).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        }
        finally
        {
            Directory.Delete(Curriculum);
        }
    }

    private void AssertSoloMiPerfil()
    {
        Assert.Equal([RutasCurriculum.ArchivoPerfil], Directory.GetFileSystemEntries(Curriculum).Select(Path.GetFileName));
        Assert.Equal("mi perfil", File.ReadAllText(Path.Combine(Curriculum, RutasCurriculum.ArchivoPerfil)));
    }

    /// <summary>B1: un perfil que es otro nombre de un archivo de fuera no se lee, no se borra y la BD no se toca.</summary>
    [FactConEnlacesDuros]
    public async Task UnPerfilQueEsUnEnlaceDuro_NoSeLeeEnLaDemo()
    {
        await Sembrador().SembrarAsync();
        var perfil = Path.Combine(Curriculum, RutasCurriculum.ArchivoPerfil);
        var secreto = Path.Combine(_raiz, "secreto.md");
        File.WriteAllText(secreto, "dato de fuera");
        File.Delete(perfil);
        Assert.True(RequisitosSistema.CrearEnlaceDuro(perfil, secreto));
        await SembrarUnaCandidaturaPropiaAsync();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Sembrador().SembrarAsync());

        Assert.Equal(PreparadorCarpetaDemo.MensajeEnlace, error.Message);
        Assert.Equal(("dato de fuera", "dato de fuera"), (File.ReadAllText(secreto), File.ReadAllText(perfil)));
        await using var despues = CreateContext();
        Assert.Equal(26, await despues.Candidaturas.CountAsync());
    }

    /// <summary>B1 en el origen: un perfil de <c>datos-ejemplo</c> que es un enlace simbólico no se copia (File.Copy lo seguiría).</summary>
    [FactConEnlacesSimbolicos]
    public async Task UnEnlaceEnLosDatosDeEjemplo_NoSeCopia()
    {
        var datos = Path.Combine(_raiz, "datos-ejemplo");
        foreach (var archivo in Directory.GetFiles(FabricaApi.CarpetaDatosEjemplo, "*", SearchOption.AllDirectories))
        {
            var destino = Path.Combine(datos, Path.GetRelativePath(FabricaApi.CarpetaDatosEjemplo, archivo));
            Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
            File.Copy(archivo, destino);
        }
        var secreto = Path.Combine(_raiz, "secreto.md");
        File.WriteAllText(secreto, "dato de fuera");
        File.Delete(Path.Combine(datos, "perfil-ejemplo.md"));
        File.CreateSymbolicLink(Path.Combine(datos, "perfil-ejemplo.md"), secreto);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Sembrador(datosEjemplo: datos).SembrarAsync());

        Assert.Equal(PreparadorCarpetaDemo.MensajeEnlace, error.Message);
        Assert.False(Directory.Exists(Curriculum));
        Assert.Equal(["datos-ejemplo"], Directory.GetDirectories(_raiz).Select(Path.GetFileName));
    }

    private async Task SembrarUnaCandidaturaPropiaAsync()
    {
        await using var db = CreateContext();
        db.Candidaturas.Add(Candidatura.Nueva(new Empresa { Nombre = "Mía", NombreNormalizado = "mia" }, "Mi puesto", Reloj.AhoraUtc, Origen.Manual));
        await db.SaveChangesAsync();
    }

    private async Task AssertSoloLaCandidaturaPropiaAsync()
    {
        await using var db = CreateContext();
        Assert.Equal(["Mi puesto"], await db.Candidaturas.Select(c => c.Puesto).ToListAsync());
        Assert.Equal(0, await db.Recordatorios.CountAsync());
    }

    /// <summary>Si no se puede escribir el radar, la demo queda sembrada igual y lo dice el resultado (lanza quien llama).</summary>
    [Fact]
    public async Task SinRadar_LaDemoQuedaSembrada_YDevuelveFalse()
    {
        Assert.False(await Sembrador(exportador: new ExportadorFalso { Resultado = false }).SembrarAsync(TestContext.Current.CancellationToken));

        await using var db = CreateContext();
        Assert.Equal((25, 5), (await db.Candidaturas.CountAsync(cancellationToken: TestContext.Current.CancellationToken), await db.Envios.CountAsync(cancellationToken: TestContext.Current.CancellationToken)));
        Assert.False(Directory.Exists(Path.Combine(Curriculum, "radar")));
        Assert.True(await Sembrador().SembrarAsync(TestContext.Current.CancellationToken));
        Assert.True(File.Exists(Path.Combine(Curriculum, "radar", "envios.md")));
    }

    /// <summary>
    /// El log del resembrado de cada hora: «se ha vuelto a sembrar», que sin radar lo dice así (es un aviso, no un fallo:
    /// la BD sí se ha resembrado), y el fallo solo cuando no se ha podido sembrar.
    /// </summary>
    [Fact]
    public async Task ElResembrado_DiceEnElLogQueSeHaSembradoAunqueFalteElRadar()
    {
        var registro = new RegistroEnMemoria<ResembradoDemo>();

        await new ResembradoDemo(Sembrador(), registro).ResembrarAsync(CancellationToken.None);
        await new ResembradoDemo(Sembrador(exportador: new ExportadorFalso { Resultado = false }), registro).ResembrarAsync(CancellationToken.None);
        await new ResembradoDemo(Sembrador(esDemo: false), registro).ResembrarAsync(CancellationToken.None);

        Assert.Equal([ResembradoDemo.MensajeSembrada, ResembradoDemo.MensajeSembradaSinRadar,
                ResembradoDemo.MensajeFallo.Replace("{Fallo}", DatosEnLog.Fallo(new InvalidOperationException(PreparadorCarpetaDemo.MensajeLocal)))],
            registro.Mensajes);
    }

    /// <summary>La API en Demo arranca aunque no pueda escribir el radar, y lo apunta en el log.</summary>
    [Fact]
    public async Task LaApiEnDemo_SinRadar_ArrancaIgual()
    {
        using var demo = new FabricaApi("Demo", servicios: s =>
        {
            s.RemoveAll<IExportadorRadar>();
            s.AddSingleton<IExportadorRadar>(new ExportadorFalso { Resultado = false });
        });
        using var http = demo.CreateClient();

        Assert.Equal(25, (await http.GetFromJsonAsync<List<CandidaturaResumenDto>>("/api/candidaturas", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken))!.Count);
        Assert.False(Directory.Exists(Path.Combine(demo.CarpetaCurriculum, "radar")));
    }

    [Fact]
    public async Task LaApiEnDemo_ArrancaSembrada_YEnLocalNo()
    {
        using (var demo = new FabricaApi("Demo"))
        {
            using var http = demo.CreateClient();
            var candidaturas = await http.GetFromJsonAsync<List<CandidaturaResumenDto>>("/api/candidaturas", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(25, candidaturas!.Count);
            Assert.True(File.Exists(Path.Combine(demo.CarpetaCurriculum, PreparadorCarpetaDemo.Marca)));
            Assert.Single(demo.Services.GetServices<IHostedService>().OfType<ResembradoDemo>());
        }

        using var local = new FabricaApi();
        using var enLocal = local.CreateClient();
        Assert.Empty((await enLocal.GetFromJsonAsync<List<CandidaturaResumenDto>>("/api/candidaturas", FabricaApi.Json, cancellationToken: TestContext.Current.CancellationToken))!);
        Assert.False(File.Exists(Path.Combine(local.CarpetaCurriculum, PreparadorCarpetaDemo.Marca)));
        Assert.Empty(local.Services.GetServices<IHostedService>().OfType<ResembradoDemo>());
        Assert.Single(local.Services.GetServices<IHostedService>().OfType<ConfiguracionDemo.SinResembrado>());
    }

    public new void Dispose()
    {
        base.Dispose();
        try { Directory.Delete(_raiz, recursive: true); } catch (IOException) { /* temporal: ya lo limpiará el sistema */ }
    }
}
