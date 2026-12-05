using RadarEmpleo.Domain;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="EscritorCandidaturas"/> sobre una carpeta Curriculum temporal (nunca la de verdad): solo archivos
/// nuevos .docx y .pdf, en la carpeta de la semana, sin pisar nada y sin salir de la carpeta por un enlace.
/// </summary>
public sealed class EscritorCandidaturasTests : IDisposable
{
    private const string Persona = "Ejemplo_Persona";

    // Lunes 30/11/2026 a las 11:00 en Madrid.
    private static readonly DateTime Ahora = new(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc);
    private const string Semana = "Semana 2026-11-30 (30 nov - 6 dic)";
    private const string Relativa = "Candidaturas/" + Semana + "/";

    private readonly string _temporal = Path.Combine(Path.GetTempPath(), $"radar-escritor-{Guid.NewGuid():N}");
    private readonly string _raiz;
    private readonly string _origen;
    private readonly string _fuera;
    private readonly RelojFijo _reloj = new(Ahora);

    public EscritorCandidaturasTests()
    {
        _raiz = Directory.CreateDirectory(Path.Combine(_temporal, "Curriculum")).FullName;
        _origen = Directory.CreateDirectory(Path.Combine(_temporal, "preparacion")).FullName;
        _fuera = Directory.CreateDirectory(Path.Combine(_temporal, "Fuera")).FullName;
        foreach (var nombre in new[] { "cv.docx", "cv.pdf", "carta.docx", "carta.pdf", "otro.PDF", "cv.txt", "cv.doc", "cv.exe" })
            File.WriteAllText(Path.Combine(_origen, nombre), $"contenido de {nombre}");
    }

    public void Dispose()
    {
        // Primero los enlaces, para no borrar a través de ellos lo que hay al otro lado.
        foreach (var carpeta in Directory.EnumerateDirectories(_temporal, "*", SearchOption.AllDirectories)
                     .Where(c => new DirectoryInfo(c).LinkTarget is not null).ToList())
            Directory.Delete(carpeta);
        Directory.Delete(_temporal, recursive: true);
    }

    private EscritorCandidaturas Escritor(string? persona = Persona, string? raiz = null) =>
        new(new RutasCurriculum(raiz ?? _raiz), _reloj, persona);

    private ArchivoCandidatura Archivo(TipoDocumento tipo, string nombre) => new(tipo, Path.Combine(_origen, nombre));

    private ArchivoCandidatura[] JuegoCompleto() =>
    [
        Archivo(TipoDocumento.CV, "cv.docx"),
        Archivo(TipoDocumento.CV, "cv.pdf"),
        Archivo(TipoDocumento.Carta, "carta.docx"),
        Archivo(TipoDocumento.Carta, "carta.pdf"),
    ];

    private string CarpetaSemana => Path.Combine(_raiz, "Candidaturas", Semana);

    /// <summary>Todo lo que hay por debajo de una carpeta, relativo a ella y con «/».</summary>
    private static string[] Contenido(string carpeta) =>
        Directory.EnumerateFileSystemEntries(carpeta, "*", SearchOption.AllDirectories)
            .Select(r => Path.GetRelativePath(carpeta, r).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();

    [Fact]
    public void Escribir_JuegoCompleto_CreaLaCarpetaDeLaSemanaYCopiaCadaArchivo()
    {
        var escritos = Escritor().Escribir("NET", "Telefónica Tech, S.A.U.", JuegoCompleto());

        Assert.Equal(
        [
            new ArchivoEscrito(TipoDocumento.CV, Relativa + "CV_Ejemplo_Persona_NET_TelefonicaTech.docx"),
            new ArchivoEscrito(TipoDocumento.CV, Relativa + "CV_Ejemplo_Persona_NET_TelefonicaTech.pdf"),
            new ArchivoEscrito(TipoDocumento.Carta, Relativa + "Carta_Presentacion_Ejemplo_Persona_TelefonicaTech.docx"),
            new ArchivoEscrito(TipoDocumento.Carta, Relativa + "Carta_Presentacion_Ejemplo_Persona_TelefonicaTech.pdf"),
        ], escritos);
        Assert.Equal("contenido de cv.docx", File.ReadAllText(Path.Combine(_raiz, escritos[0].RutaRelativa)));
        Assert.Equal("contenido de cv.pdf", File.ReadAllText(Path.Combine(_raiz, escritos[1].RutaRelativa)));
        Assert.Equal("contenido de carta.docx", File.ReadAllText(Path.Combine(_raiz, escritos[2].RutaRelativa)));
        Assert.Equal("contenido de carta.pdf", File.ReadAllText(Path.Combine(_raiz, escritos[3].RutaRelativa)));
        Assert.Equal(
        [
            "Candidaturas",
            "Candidaturas/" + Semana,
            Relativa + "CV_Ejemplo_Persona_NET_TelefonicaTech.docx",
            Relativa + "CV_Ejemplo_Persona_NET_TelefonicaTech.pdf",
            Relativa + "Carta_Presentacion_Ejemplo_Persona_TelefonicaTech.docx",
            Relativa + "Carta_Presentacion_Ejemplo_Persona_TelefonicaTech.pdf",
        ], Contenido(_raiz));
        // Copia, no mueve: lo preparado sigue en su sitio.
        Assert.All(JuegoCompleto(), a => Assert.True(File.Exists(a.Origen)));
    }

    /// <summary>
    /// Para la foto de un Rastreo en marcha: apunta cada archivo que copia con el hash de su contenido; lo que reutiliza
    /// (ya estaba igual) no lo apunta, porque no lo escribe.
    /// </summary>
    [Fact]
    public void Escribir_ApuntaLoQueCopiaConSuHashYNoLoQueReutiliza()
    {
        var cv = Escritor().Escribir("NET", "Acme", [Archivo(TipoDocumento.CV, "cv.pdf")])[0].RutaRelativa;
        var escrituras = new EscriturasDeLaApp();
        var escritor = new EscritorCandidaturas(new RutasCurriculum(_raiz), _reloj, Persona, escrituras);

        var escritos = escritor.Escribir("NET", "Acme", [Archivo(TipoDocumento.CV, "cv.docx"), Archivo(TipoDocumento.CV, "cv.pdf")],
            reutilizarIguales: true);

        Assert.Equal([Relativa + "CV_Ejemplo_Persona_NET_Acme.docx", cv], escritos.Select(e => e.RutaRelativa));
        Assert.Equal(EscriturasDeLaApp.HashDe(Path.Combine(_raiz, escritos[0].RutaRelativa)), escrituras.HashDesde(escritos[0].RutaRelativa, 0));
        Assert.Null(escrituras.HashDesde(cv, 0));
        // Antes y después de copiar.
        Assert.Equal(2, escrituras.Marca);
    }

    [Fact]
    public void Escribir_DomingoPorLaNocheEnUtc_UsaLaSemanaDeMadrid()
    {
        // Domingo 29/11 a las 23:30 UTC es ya lunes 30/11 a las 00:30 en Madrid.
        _reloj.AhoraUtc = new DateTime(2026, 11, 29, 23, 30, 0, DateTimeKind.Utc);

        var escritos = Escritor().Escribir("NET", "Acme", [Archivo(TipoDocumento.CV, "cv.pdf")]);

        Assert.Equal([new ArchivoEscrito(TipoDocumento.CV, Relativa + "CV_Ejemplo_Persona_NET_Acme.pdf")], escritos);
    }

    [Fact]
    public void Escribir_ExtensionEnMayusculas_LaGuardaEnMinusculas()
    {
        var escritos = Escritor().Escribir("NET", "Acme", [Archivo(TipoDocumento.CV, "otro.PDF")]);

        Assert.Equal([new ArchivoEscrito(TipoDocumento.CV, Relativa + "CV_Ejemplo_Persona_NET_Acme.pdf")], escritos);
    }

    [Fact]
    public void Escribir_YaHayUnCvConEseNombre_NoLoPisaYTodoElJuegoLlevaElSufijoDos()
    {
        Directory.CreateDirectory(CarpetaSemana);
        var anterior = Path.Combine(CarpetaSemana, "CV_Ejemplo_Persona_NET_Acme.pdf");
        File.WriteAllText(anterior, "el de la semana pasada");

        var escritos = Escritor().Escribir("NET", "Acme", JuegoCompleto());

        Assert.Equal(
        [
            Relativa + "CV_Ejemplo_Persona_NET_Acme_2.docx",
            Relativa + "CV_Ejemplo_Persona_NET_Acme_2.pdf",
            Relativa + "Carta_Presentacion_Ejemplo_Persona_Acme_2.docx",
            Relativa + "Carta_Presentacion_Ejemplo_Persona_Acme_2.pdf",
        ], escritos.Select(e => e.RutaRelativa));
        Assert.Equal("el de la semana pasada", File.ReadAllText(anterior));
        Assert.Equal(5, Directory.GetFiles(CarpetaSemana).Length);
    }

    [Fact]
    public void Escribir_DosVeces_LaSegundaVaConSufijoYLaPrimeraNoSeToca()
    {
        Escritor().Escribir("NET", "Acme", [Archivo(TipoDocumento.CV, "cv.pdf")]);
        File.WriteAllText(Path.Combine(_origen, "cv.pdf"), "segunda vuelta");

        var segunda = Escritor().Escribir("NET", "Acme", [Archivo(TipoDocumento.CV, "cv.pdf")]);

        Assert.Equal(Relativa + "CV_Ejemplo_Persona_NET_Acme_2.pdf", Assert.Single(segunda).RutaRelativa);
        Assert.Equal("contenido de cv.pdf", File.ReadAllText(Path.Combine(CarpetaSemana, "CV_Ejemplo_Persona_NET_Acme.pdf")));
        Assert.Equal("segunda vuelta", File.ReadAllText(Path.Combine(CarpetaSemana, "CV_Ejemplo_Persona_NET_Acme_2.pdf")));
    }

    [Fact]
    public void Escribir_EmpresaConRutaParaSalirse_SeQuedaEnLaCarpetaDeLaSemana()
    {
        var escritos = Escritor().Escribir("NET", "..\\..\\Fuera/../secreto", [Archivo(TipoDocumento.CV, "cv.pdf")]);

        Assert.Equal([new ArchivoEscrito(TipoDocumento.CV, Relativa + "CV_Ejemplo_Persona_NET_FueraSecreto.pdf")], escritos);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_fuera));
    }

    [FactConEnlacesSimbolicos]
    public void Escribir_CandidaturasEsUnEnlaceAOtraCarpeta_LoRechazaSinEscribirAlOtroLado()
    {
        Directory.CreateSymbolicLink(Path.Combine(_raiz, "Candidaturas"), _fuera);

        var ex = Assert.Throws<ValidacionException>(() => Escritor().Escribir("NET", "Acme", JuegoCompleto()));

        Assert.Equal("La ruta del documento no es válida. Elige uno de los documentos sugeridos.", ex.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_fuera));
    }

    [FactConEnlacesSimbolicos]
    public void Escribir_LaCarpetaDeLaSemanaEsUnEnlace_LoRechazaSinEscribirAlOtroLado()
    {
        Directory.CreateDirectory(Path.Combine(_raiz, "Candidaturas"));
        Directory.CreateSymbolicLink(CarpetaSemana, _fuera);

        Assert.Throws<ValidacionException>(() => Escritor().Escribir("NET", "Acme", JuegoCompleto()));

        Assert.Empty(Directory.EnumerateFileSystemEntries(_fuera));
    }

    [FactConEnlacesSimbolicos]
    public void Escribir_HayUnEnlaceConElNombreDelCv_NoEscribeAtravesDeElYUsaElSufijo()
    {
        var secreto = Path.Combine(_fuera, "secreto.pdf");
        File.WriteAllText(secreto, "secreto");
        Directory.CreateDirectory(CarpetaSemana);
        File.CreateSymbolicLink(Path.Combine(CarpetaSemana, "CV_Ejemplo_Persona_NET_Acme.pdf"), secreto);

        var escritos = Escritor().Escribir("NET", "Acme", [Archivo(TipoDocumento.CV, "cv.pdf")]);

        Assert.Equal(Relativa + "CV_Ejemplo_Persona_NET_Acme_2.pdf", Assert.Single(escritos).RutaRelativa);
        Assert.Equal("secreto", File.ReadAllText(secreto));
        Assert.Equal(["secreto.pdf"], Contenido(_fuera));
    }

    [Theory]
    [InlineData("cv.txt")]
    [InlineData("cv.doc")]
    [InlineData("cv.exe")]
    public void Escribir_ExtensionNoPermitida_ValidacionSinCrearNada(string nombre)
    {
        var ex = Assert.Throws<ValidacionException>(() =>
            Escritor().Escribir("NET", "Acme", [Archivo(TipoDocumento.CV, "cv.pdf"), Archivo(TipoDocumento.Carta, nombre)]));

        Assert.Equal("Solo se pueden guardar documentos PDF o Word (.docx).", ex.Message);
        Assert.Empty(Contenido(_raiz));
    }

    [Fact]
    public void Escribir_StackNoValido_ValidacionSinCrearNada()
    {
        var ex = Assert.Throws<ValidacionException>(() => Escritor().Escribir(".NET", "Acme", JuegoCompleto()));

        Assert.Equal("stack", ex.Campo);
        Assert.Empty(Contenido(_raiz));
    }

    [Fact]
    public void Escribir_SinPersonaConfigurada_ReglaNegocioSinCrearNada()
    {
        var ex = Assert.Throws<ReglaNegocioException>(() => Escritor(persona: "").Escribir("NET", "Acme", JuegoCompleto()));

        Assert.Equal(NombresCandidatura.MensajeSinPersona, ex.Message);
        Assert.Empty(Contenido(_raiz));
    }

    [Fact]
    public void Escribir_NoEstaLaCarpetaCurriculum_ReglaNegocioSinCrearla()
    {
        var noExiste = Path.Combine(_temporal, "NoExiste");

        var ex = Assert.Throws<ReglaNegocioException>(() => Escritor(raiz: noExiste).Escribir("NET", "Acme", JuegoCompleto()));

        Assert.Equal(RutasCurriculum.MensajeSinCarpeta, ex.Message);
        Assert.False(Directory.Exists(noExiste));
    }

    [Fact]
    public void Escribir_SinCvOConDosDelMismoTipo_ExcepcionSinCrearNada()
    {
        Assert.Throws<ArgumentException>(() => Escritor().Escribir("NET", "Acme", [Archivo(TipoDocumento.Carta, "carta.pdf")]));
        Assert.Throws<ArgumentException>(() => Escritor().Escribir("NET", "Acme",
            [Archivo(TipoDocumento.CV, "cv.pdf"), Archivo(TipoDocumento.CV, "otro.PDF")]));
        Assert.Throws<ArgumentException>(() => Escritor().Escribir("NET", "Acme",
            [Archivo(TipoDocumento.CV, "cv.pdf"), Archivo(TipoDocumento.Otro, "carta.pdf")]));

        Assert.Empty(Contenido(_raiz));
    }

    [Fact]
    public void Escribir_ReutilizandoIguales_ConElJuegoYaCopiadoIgual_LoReutilizaSinCopiarOtraVezNiSufijo()
    {
        var primera = Escritor().Escribir("NET", "Acme", JuegoCompleto());

        var segunda = Escritor().Escribir("NET", "Acme", JuegoCompleto(), reutilizarIguales: true);

        Assert.Equal(primera, segunda);
        Assert.Equal(
        [
            "CV_Ejemplo_Persona_NET_Acme.docx", "CV_Ejemplo_Persona_NET_Acme.pdf",
            "Carta_Presentacion_Ejemplo_Persona_Acme.docx", "Carta_Presentacion_Ejemplo_Persona_Acme.pdf"
        ], Contenido(CarpetaSemana));
    }

    [Fact]
    public void Escribir_ReutilizandoIguales_ConUnoDistinto_NoLoPisaYTodoElJuegoLlevaElSufijoDos()
    {
        Escritor().Escribir("NET", "Acme", JuegoCompleto());
        File.WriteAllText(Path.Combine(_origen, "carta.pdf"), "otra carta");

        var segunda = Escritor().Escribir("NET", "Acme", JuegoCompleto(), reutilizarIguales: true);

        Assert.Equal(
        [
            Relativa + "CV_Ejemplo_Persona_NET_Acme_2.docx",
            Relativa + "CV_Ejemplo_Persona_NET_Acme_2.pdf",
            Relativa + "Carta_Presentacion_Ejemplo_Persona_Acme_2.docx",
            Relativa + "Carta_Presentacion_Ejemplo_Persona_Acme_2.pdf",
        ], segunda.Select(e => e.RutaRelativa));
        Assert.Equal("contenido de carta.pdf", File.ReadAllText(Path.Combine(CarpetaSemana, "Carta_Presentacion_Ejemplo_Persona_Acme.pdf")));
        Assert.Equal("otra carta", File.ReadAllText(Path.Combine(CarpetaSemana, "Carta_Presentacion_Ejemplo_Persona_Acme_2.pdf")));
        Assert.Equal(8, Directory.GetFiles(CarpetaSemana).Length);
    }

    [Fact]
    public void Escribir_ReutilizandoIguales_ConElPdfIgualYElDocxDistinto_LosDosVanConElSufijoDos()
    {
        ArchivoCandidatura[] cv = [Archivo(TipoDocumento.CV, "cv.docx"), Archivo(TipoDocumento.CV, "cv.pdf")];
        Escritor().Escribir("NET", "Acme", cv);
        File.WriteAllText(Path.Combine(_origen, "cv.docx"), "otro docx");

        var segunda = Escritor().Escribir("NET", "Acme", cv, reutilizarIguales: true);

        Assert.Equal([Relativa + "CV_Ejemplo_Persona_NET_Acme_2.docx", Relativa + "CV_Ejemplo_Persona_NET_Acme_2.pdf"],
            segunda.Select(e => e.RutaRelativa));
        Assert.Equal(
        [
            "CV_Ejemplo_Persona_NET_Acme.docx", "CV_Ejemplo_Persona_NET_Acme.pdf",
            "CV_Ejemplo_Persona_NET_Acme_2.docx", "CV_Ejemplo_Persona_NET_Acme_2.pdf"
        ], Contenido(CarpetaSemana));
        Assert.Equal("contenido de cv.docx", File.ReadAllText(Path.Combine(CarpetaSemana, "CV_Ejemplo_Persona_NET_Acme.docx")));
        Assert.Equal("otro docx", File.ReadAllText(Path.Combine(CarpetaSemana, "CV_Ejemplo_Persona_NET_Acme_2.docx")));
        Assert.Equal("contenido de cv.pdf", File.ReadAllText(Path.Combine(CarpetaSemana, "CV_Ejemplo_Persona_NET_Acme_2.pdf")));
    }

    [Fact]
    public void Escribir_ConLaSemanaDada_LosDejaEnEsaYNoEnLaDeAhora()
    {
        const string Anterior = "Semana 2026-11-23 (23 - 29 nov)";

        var escritos = Escritor().Escribir("NET", "Acme", [Archivo(TipoDocumento.CV, "cv.pdf")], Anterior);

        Assert.Equal([new ArchivoEscrito(TipoDocumento.CV, "Candidaturas/" + Anterior + "/CV_Ejemplo_Persona_NET_Acme.pdf")], escritos);
        Assert.Equal(["Candidaturas", "Candidaturas/" + Anterior, "Candidaturas/" + Anterior + "/CV_Ejemplo_Persona_NET_Acme.pdf"],
            Contenido(_raiz));
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("Otra carpeta")]
    [InlineData("Semana 2026-11-30 (30 nov - 6 dic)/../../../Fuera")]
    [InlineData("Semana 2026-11-30 (30 nov - 6 dic)\\Otra")]
    [InlineData("Semana 2026-11-30 (..)")]
    public void Escribir_ConUnaSemanaQueNoEsUnaCarpetaDeSemana_ValidacionSinCrearNada(string semana)
    {
        var ex = Assert.Throws<ValidacionException>(() =>
            Escritor().Escribir("NET", "Acme", [Archivo(TipoDocumento.CV, "cv.pdf")], semana, reutilizarIguales: true));

        Assert.Equal(EscritorCandidaturas.MensajeSemanaNoValida, ex.Message);
        Assert.Empty(Contenido(_raiz));
        Assert.Empty(Contenido(_fuera));
    }
}
