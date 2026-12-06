using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Tests;

/// <summary><see cref="CatalogoCvs"/>: los CV que se ofrecen. Curriculum y BD temporales; nombres inventados.</summary>
public sealed class CatalogoCvsTests : IDisposable
{
    private const string Persona = "Persona_Inventada";
    private static readonly DateTime Antes = new(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Despues = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

    private readonly string _raiz = Path.Combine(Path.GetTempPath(), $"radar-catalogo-{Guid.NewGuid():N}");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_raiz, recursive: true); } catch (IOException) { /* temporal */ }
    }

    private static ArchivoDisponible Archivo(string carpeta, string nombre, DateTime fecha) =>
        new($"{carpeta}/{nombre}", nombre, carpeta, fecha);

    [Fact]
    public void Ofrecidos_SoloLosCvEnWord_DelMasNuevoAlMasViejo_ConSuStackYSuCarta()
    {
        ArchivoDisponible[] archivos =
        [
            Archivo("Candidaturas/plantillas", $"CV_{Persona}_Java_Acme.docx", Antes),
            Archivo("Candidaturas/plantillas", $"Carta_Presentacion_{Persona}_Acme.docx", Antes),
            Archivo("Candidaturas/plantillas", $"CV_{Persona}_NET_Base.docx", Despues),
            Archivo("Candidaturas/plantillas", $"CV_{Persona}_NET_Base.pdf", Despues),
            Archivo("Candidaturas/plantillas", "Notas.docx", Despues),
        ];

        var cvs = CatalogoCvs.Ofrecidos(archivos, Persona, ["Acme"]);

        Assert.Equal([$"CV_{Persona}_NET_Base.docx", $"CV_{Persona}_Java_Acme.docx"], cvs.Select(c => c.Dto.NombreArchivo));
        Assert.Equal(["NET", "Java"], cvs.Select(c => c.Stack));
        Assert.Equal([false, true], cvs.Select(c => c.Dto.TieneCarta));
        Assert.Equal(Despues, cvs[0].Dto.FechaModificacion);
    }

    [Fact]
    public void Ofrecidos_SinLaPersona_NoHayStack()
    {
        var cvs = CatalogoCvs.Ofrecidos([Archivo("Candidaturas", $"CV_{Persona}_NET_Base.docx", Antes)], null, []);

        Assert.Null(Assert.Single(cvs).Stack);
    }

    [Fact]
    public void StackSugerido_ElDelMasNuevoQueSaleEnElPuesto()
    {
        CvOfrecido Cv(string nombre, string? stack) => new(new("Candidaturas/" + nombre, nombre, "Candidaturas", Antes, false), stack);
        CvOfrecido[] cvs = [Cv("a.docx", null), Cv("b.docx", "Java"), Cv("c.docx", "NET"), Cv("d.docx", "net")];

        Assert.Equal("NET", CatalogoCvs.StackSugerido(cvs, "Desarrollador .NET con Angular"));
        Assert.Null(CatalogoCvs.StackSugerido(cvs, "Analista de datos"));
    }

    [Fact]
    public void Persona_LaConfiguradaSiTieneLaForma()
    {
        var rutas = new RutasCurriculum(Path.Combine(_raiz, "Curriculum"));

        Assert.Equal(Persona, Catalogo(rutas, Persona).Persona());
        Assert.Null(Catalogo(rutas, "No valida!").Persona());
        Assert.Null(Catalogo(rutas, null).Persona());
    }

    [Fact]
    public async Task LeerAsync_LosCvDeLaRaizDeCurriculum_YSinCarpetaNada()
    {
        var carpeta = Path.Combine(_raiz, "Curriculum");
        Directory.CreateDirectory(carpeta);
        File.WriteAllBytes(Path.Combine(carpeta, $"CV_{Persona}_NET_Base.docx"), [0x50, 0x4B]);
        File.WriteAllText(Path.Combine(carpeta, "Notas.txt"), "Nada.");
        await using var db = BaseDeDatos();

        var leidos = await Catalogo(new RutasCurriculum(carpeta), Persona).LeerAsync(db, Persona, TestContext.Current.CancellationToken);
        var sinCarpeta = await Catalogo(new RutasCurriculum(null), Persona).LeerAsync(db, Persona, TestContext.Current.CancellationToken);

        Assert.False(leidos.Ilegible);
        Assert.Equal(($"CV_{Persona}_NET_Base.docx", "NET"), (Assert.Single(leidos.Cvs).Dto.RutaRelativa, leidos.Cvs[0].Stack));
        Assert.Equal((0, 0, false), (sinCarpeta.Archivos.Count, sinCarpeta.Cvs.Count, sinCarpeta.Ilegible));
    }

    private static CatalogoCvs Catalogo(RutasCurriculum rutas, string? persona) =>
        new(new LectorCurriculum(rutas), rutas, new OpcionesPreparacion(persona));

    private AppDbContext BaseDeDatos()
    {
        Directory.CreateDirectory(_raiz);
        var opciones = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder { DataSource = Path.Combine(_raiz, "radar.db") }.ToString()).Options;
        var db = new AppDbContext(opciones);
        db.Database.EnsureCreated();
        return db;
    }
}
