using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RadarEmpleo.Api.Configuracion;
using RadarEmpleo.Domain;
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

    private SembradorDemo Sembrador(bool esDemo = true, string? datosEjemplo = null)
    {
        var opciones = new OpcionesDemo(esDemo, Curriculum, datosEjemplo ?? FabricaApi.CarpetaDatosEjemplo);
        return new SembradorDemo(Factory, Reloj, opciones, new PreparadorCarpetaDemo(opciones));
    }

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
        await Sembrador().SembrarAsync();

        var panel = await NuevoRecordatorios().PanelHoyAsync();

        Assert.Equal(ReglasRecordatorio.DiaMadrid(ahora), panel.Hoy);
        Assert.Equal(["Escribir para preguntar por la segunda entrevista", "Plazo: mandar el CV a Atalaya Datos",
                "Seguimiento: Programador/a C# (Unity) en Quimera Games"],
            Titulos(panel.ParaHoy.Where(r => ReglasRecordatorio.DiaMadrid(r.FechaHora) < panel.Hoy)));
        Assert.Equal(["Actualizar el portfolio con las capturas nuevas", "Entrevista por videollamada con Alcor Movilidad",
                "Pedir una carta de referencia a la tutora de prácticas", "Seguimiento: Desarrollador/a .NET para software sanitario en Retama Salud"],
            Titulos(panel.ParaHoy.Where(r => ReglasRecordatorio.DiaMadrid(r.FechaHora) == panel.Hoy)));
        Assert.Equal(["Entrevista técnica con Zarzal Ingeniería", "Plazo: la inscripción cierra el viernes", "Publicar en LinkedIn el resumen del portfolio",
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
        await Sembrador().SembrarAsync();

        await using var db = CreateContext();
        var candidaturas = await db.Candidaturas.Include(c => c.Empresa).Include(c => c.Documentos).ToListAsync();
        Assert.Equal(new Dictionary<EstadoCandidatura, int>
            {
                [EstadoCandidatura.Detectada] = 5, [EstadoCandidatura.Preparada] = 4, [EstadoCandidatura.Enviada] = 6,
                [EstadoCandidatura.Entrevista] = 3, [EstadoCandidatura.Oferta] = 1, [EstadoCandidatura.Descartada] = 4,
                [EstadoCandidatura.Cerrada] = 2
            },
            candidaturas.GroupBy(c => c.Estado).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count()));
        Assert.All(candidaturas.Where(c => c.Estado == EstadoCandidatura.Descartada), c => Assert.NotNull(c.MotivoDescarte));
        Assert.Equal(63, await db.CambiosEstado.CountAsync());
        Assert.Equal(4, await db.Notas.CountAsync());
        Assert.Equal(Enum.GetValues<TipoRecordatorio>(), (await db.Recordatorios.Select(r => r.Tipo).Distinct().ToListAsync()).Order());
        Assert.All(candidaturas, c => Assert.EndsWith(".example.com", new Uri(c.Enlace!).Host));

        // Los CV de la ficha están en su sitio, con su hash.
        var documentos = candidaturas.SelectMany(c => c.Documentos).ToList();
        Assert.Equal(4, documentos.Count);
        var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(FabricaApi.CarpetaDatosEjemplo, PreparadorCarpetaDemo.CvDeEjemplo))));
        Assert.All(documentos, d => Assert.Equal((true, hash), (File.Exists(Path.Combine(Curriculum, d.RutaRelativa)), d.HashSha256)));

        // El rastreo de hoy: una oferta de una empresa que ya está en el tablero («Puede que ya la tengas») y otra ya pasada.
        var ofertas = await db.OfertasRastreo.Where(o => o.Rastreo.Clave == "rastreos/rastreo_2026-10-27.md").ToListAsync();
        Assert.Equal(6, ofertas.Count);
        var retama = Assert.Single(ofertas, o => o.Empresa == "Retama Salud");
        Assert.Equal(EstadoOfertaRastreo.Pendiente, retama.Estado);
        Assert.Contains(candidaturas, c => c.Empresa.Nombre == "Retama Salud" && Enlaces.ParaComparar(c.Enlace) != Enlaces.ParaComparar(retama.Enlace));
        var cierzo = Assert.Single(ofertas, o => o.Empresa == "Cierzo Digital");
        Assert.Equal((EstadoOfertaRastreo.Convertida, candidaturas.Single(c => c.Empresa.Nombre == "Cierzo Digital").Id), (cierzo.Estado, cierzo.CandidaturaId!.Value));
        Assert.Equal(1, ofertas.Count(o => o.Estado == EstadoOfertaRastreo.Ignorada));

        // La carpeta: la marca, el registro y el perfil con sus nombres y las dos semanas.
        Assert.True(File.Exists(Path.Combine(Curriculum, PreparadorCarpetaDemo.Marca)));
        Assert.Equal(File.ReadAllText(FabricaApi.RutaPerfilEjemplo), File.ReadAllText(Path.Combine(Curriculum, RutasCurriculum.ArchivoPerfil)));
        Assert.Equal(File.ReadAllText(FabricaApi.RutaRegistroEjemplo), File.ReadAllText(Path.Combine(Curriculum, RutasCurriculum.ArchivoRegistro)));
        Assert.True(Directory.Exists(Path.Combine(Curriculum, "Candidaturas", "Semana 2026-10-26 (26 oct - 1 nov)")));
        Assert.True(Directory.Exists(Path.Combine(Curriculum, "Candidaturas", "Semana 2026-10-19 (19 - 25 oct)")));
    }

    [Fact]
    public async Task SembrarDosVeces_DaLoMismo_AunqueEntreMediasSeHayaCambiadoAlgo()
    {
        await Sembrador().SembrarAsync();
        var primera = await FotoAsync();

        await using (var db = CreateContext())
        {
            var candidatura = await db.Candidaturas.Include(c => c.Recordatorios).FirstAsync();
            candidatura.CambiarEstado(EstadoCandidatura.Cerrada, Reloj.AhoraUtc, Origen.Manual);
            db.Candidaturas.Add(Candidatura.Nueva(new Empresa { Nombre = "Visitante", NombreNormalizado = "visitante" }, "Puesto", Reloj.AhoraUtc, Origen.Manual));
            await db.SaveChangesAsync();
        }
        Directory.CreateDirectory(Path.Combine(Curriculum, "radar"));
        File.WriteAllText(Path.Combine(Curriculum, "radar", "candidaturas.md"), "de un visitante");
        await Sembrador().SembrarAsync();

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
            Ofertas = await db.OfertasRastreo.OrderBy(o => o.Id).Select(o => new { o.Id, o.RastreoId, o.Enlace, o.Estado, o.CandidaturaId }).ToListAsync(),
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

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Sembrador(esDemo: false).SembrarAsync());
        var preparador = Assert.Throws<InvalidOperationException>(() =>
            new PreparadorCarpetaDemo(new OpcionesDemo(false, Curriculum, FabricaApi.CarpetaDatosEjemplo)).Preparar(new DateOnly(2026, 10, 27), Reloj.AhoraUtc));

        Assert.Equal((PreparadorCarpetaDemo.MensajeLocal, PreparadorCarpetaDemo.MensajeLocal), (error.Message, preparador.Message));
        await AssertSoloLaCandidaturaPropiaAsync();
        Assert.Equal([PreparadorCarpetaDemo.Marca, RutasCurriculum.ArchivoPerfil], Directory.GetFileSystemEntries(Curriculum).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("mi perfil", File.ReadAllText(Path.Combine(Curriculum, RutasCurriculum.ArchivoPerfil)));
    }

    [Fact]
    public async Task UnaCurriculumConArchivosYSinLaMarca_NoSePisa_NiSeTocaLaBd()
    {
        await SembrarUnaCandidaturaPropiaAsync();
        Directory.CreateDirectory(Curriculum);
        File.WriteAllText(Path.Combine(Curriculum, RutasCurriculum.ArchivoPerfil), "mi perfil");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Sembrador().SembrarAsync());

        Assert.Equal(PreparadorCarpetaDemo.MensajeSinMarca, error.Message);
        Assert.Equal([RutasCurriculum.ArchivoPerfil], Directory.GetFileSystemEntries(Curriculum).Select(Path.GetFileName));
        Assert.Equal("mi perfil", File.ReadAllText(Path.Combine(Curriculum, RutasCurriculum.ArchivoPerfil)));
        await AssertSoloLaCandidaturaPropiaAsync();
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

    [Fact]
    public async Task LaApiEnDemo_ArrancaSembrada_YEnLocalNo()
    {
        using (var demo = new FabricaApi("Demo"))
        {
            using var http = demo.CreateClient();
            var candidaturas = await http.GetFromJsonAsync<List<CandidaturaResumenDto>>("/api/candidaturas", FabricaApi.Json);

            Assert.Equal(25, candidaturas!.Count);
            Assert.True(File.Exists(Path.Combine(demo.CarpetaCurriculum, PreparadorCarpetaDemo.Marca)));
            Assert.Single(demo.Services.GetServices<IHostedService>().OfType<ResembradoDemo>());
        }

        using var local = new FabricaApi();
        using var enLocal = local.CreateClient();
        Assert.Empty((await enLocal.GetFromJsonAsync<List<CandidaturaResumenDto>>("/api/candidaturas", FabricaApi.Json))!);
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
