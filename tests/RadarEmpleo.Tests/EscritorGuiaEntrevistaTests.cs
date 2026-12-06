using System.Text;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="EscritorGuiaEntrevista"/> sobre una carpeta Curriculum temporal (nunca la de verdad): el <c>.md</c> y el PDF
/// de la guía en la carpeta de la semana, siempre con nombre nuevo («_2» antes que pisar), sin salir de Candidaturas.
/// </summary>
public sealed class EscritorGuiaEntrevistaTests : IDisposable
{
    private const string Persona = "Ejemplo_Persona";
    private const string Semana = "Semana 2026-11-30 (30 nov - 6 dic)";
    private const string Relativa = "Candidaturas/" + Semana + "/";
    private const string Markdown = "# Preparar la entrevista: Nubaria Soft\n\n«Prepárala tú.»\n";

    private readonly string _temporal = Path.Combine(Path.GetTempPath(), $"radar-guia-{Guid.NewGuid():N}");
    private readonly string _raiz;
    private readonly string _pdf;
    private readonly string _fuera;

    public EscritorGuiaEntrevistaTests()
    {
        _raiz = Directory.CreateDirectory(Path.Combine(_temporal, "Curriculum")).FullName;
        _fuera = Directory.CreateDirectory(Path.Combine(_temporal, "Fuera")).FullName;
        _pdf = Path.Combine(Directory.CreateDirectory(Path.Combine(_temporal, "ejecucion")).FullName, "guia.pdf");
        File.WriteAllText(_pdf, "%PDF-1.7 guía de prueba");
    }

    public void Dispose()
    {
        // Primero los enlaces, para no borrar a través de ellos lo que hay al otro lado.
        foreach (var carpeta in Directory.EnumerateDirectories(_temporal, "*", SearchOption.AllDirectories)
                     .Where(c => new DirectoryInfo(c).LinkTarget is not null).ToList())
            Directory.Delete(carpeta);
        Directory.Delete(_temporal, recursive: true);
    }

    private EscritorGuiaEntrevista Escritor(string? persona = Persona, string? raiz = null, EscriturasDeLaApp? escrituras = null) =>
        new(new RutasCurriculum(raiz ?? _raiz), persona, escrituras);

    private string CarpetaSemana => Path.Combine(_raiz, "Candidaturas", Semana);

    /// <summary>Todo lo que hay por debajo de una carpeta, relativo a ella y con «/».</summary>
    private static string[] Contenido(string carpeta) =>
        Directory.EnumerateFileSystemEntries(carpeta, "*", SearchOption.AllDirectories)
            .Select(r => Path.GetRelativePath(carpeta, r).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();

    [Fact]
    public void Escribir_ConPdf_CreaLaCarpetaYDejaElMdYElPdfConElMismoNombre()
    {
        var escrita = Escritor().Escribir("Nubaria Soft, S.L.", Semana, Markdown, _pdf);

        Assert.Equal(new GuiaEscrita(Relativa + "Entrevista_Ejemplo_Persona_NubariaSoft.md", Relativa + "Entrevista_Ejemplo_Persona_NubariaSoft.pdf",
            EscriturasDeLaApp.HashDe(_pdf)), escrita);
        // UTF-8 sin BOM, tal cual.
        Assert.Equal(Encoding.UTF8.GetBytes(Markdown), File.ReadAllBytes(Path.Combine(_raiz, escrita.RutaMd)));
        Assert.Equal("%PDF-1.7 guía de prueba", File.ReadAllText(Path.Combine(_raiz, escrita.RutaPdf!)));
        Assert.Equal(
        [
            "Candidaturas", "Candidaturas/" + Semana, Relativa + "Entrevista_Ejemplo_Persona_NubariaSoft.md",
            Relativa + "Entrevista_Ejemplo_Persona_NubariaSoft.pdf",
        ], Contenido(_raiz));
    }

    [Fact]
    public void Escribir_SinPdf_SoloDejaElMd()
    {
        var escrita = Escritor().Escribir("Nubaria Soft", Semana, Markdown, origenPdf: null);

        Assert.Equal(new GuiaEscrita(Relativa + "Entrevista_Ejemplo_Persona_NubariaSoft.md", null, null), escrita);
        Assert.Equal(["Entrevista_Ejemplo_Persona_NubariaSoft.md"], Contenido(CarpetaSemana));
    }

    [Fact]
    public void Escribir_DosGuias_LaSegundaLlevaElSufijoDosYLaPrimeraNoSeToca()
    {
        Escritor().Escribir("Nubaria Soft", Semana, Markdown, _pdf);
        File.WriteAllText(_pdf, "%PDF-1.7 segunda");

        var segunda = Escritor().Escribir("Nubaria Soft", Semana, "# Otra guía\n", _pdf);

        Assert.Equal(new GuiaEscrita(Relativa + "Entrevista_Ejemplo_Persona_NubariaSoft_2.md", Relativa + "Entrevista_Ejemplo_Persona_NubariaSoft_2.pdf",
            EscriturasDeLaApp.HashDe(_pdf)), segunda);
        Assert.Equal(Markdown, File.ReadAllText(Path.Combine(CarpetaSemana, "Entrevista_Ejemplo_Persona_NubariaSoft.md")));
        Assert.Equal("%PDF-1.7 guía de prueba", File.ReadAllText(Path.Combine(CarpetaSemana, "Entrevista_Ejemplo_Persona_NubariaSoft.pdf")));
        Assert.Equal("# Otra guía\n", File.ReadAllText(Path.Combine(CarpetaSemana, "Entrevista_Ejemplo_Persona_NubariaSoft_2.md")));
        Assert.Equal("%PDF-1.7 segunda", File.ReadAllText(Path.Combine(CarpetaSemana, "Entrevista_Ejemplo_Persona_NubariaSoft_2.pdf")));
    }

    [Theory]
    [InlineData("Entrevista_Ejemplo_Persona_NubariaSoft.pdf")]
    [InlineData("entrevista_ejemplo_persona_nubariasoft.MD")]
    public void Escribir_YaHayUnoDeLosDosNombres_NoLoPisaYLosDosLlevanElSufijo(string ajeno)
    {
        Directory.CreateDirectory(CarpetaSemana);
        File.WriteAllText(Path.Combine(CarpetaSemana, ajeno), "lo de la persona");

        var escrita = Escritor().Escribir("Nubaria Soft", Semana, Markdown, _pdf);

        Assert.Equal(Relativa + "Entrevista_Ejemplo_Persona_NubariaSoft_2.md", escrita.RutaMd);
        Assert.Equal(Relativa + "Entrevista_Ejemplo_Persona_NubariaSoft_2.pdf", escrita.RutaPdf);
        Assert.Equal("lo de la persona", File.ReadAllText(Path.Combine(CarpetaSemana, ajeno)));
        Assert.Equal(3, Directory.GetFiles(CarpetaSemana).Length);
    }

    [Fact]
    public void Escribir_ApuntaElMdYElPdfAntesYDespues()
    {
        var escrituras = new EscriturasDeLaApp();

        var escrita = Escritor(escrituras: escrituras).Escribir("Nubaria Soft", Semana, Markdown, _pdf);

        Assert.Equal(EscriturasDeLaApp.Hash(Encoding.UTF8.GetBytes(Markdown)), escrituras.HashDesde(escrita.RutaMd, 0));
        Assert.Equal(EscriturasDeLaApp.HashDe(_pdf), escrituras.HashDesde(escrita.RutaPdf!, 0));
        Assert.Equal(4, escrituras.Marca);
    }

    [Fact]
    public void Escribir_GuardarOtraVezConLosIguales_AnadeElPdfQueFaltabaYNoDuplicaNada()
    {
        var primera = Escritor().Escribir("Nubaria Soft", Semana, Markdown, origenPdf: null);
        var escrituras = new EscriturasDeLaApp();

        var segunda = Escritor(escrituras: escrituras).Escribir("Nubaria Soft", Semana, Markdown, _pdf, reutilizarIguales: true);
        var tercera = Escritor().Escribir("Nubaria Soft", Semana, Markdown, _pdf, reutilizarIguales: true);

        Assert.Equal(primera.RutaMd, segunda.RutaMd);
        Assert.Equal(Relativa + "Entrevista_Ejemplo_Persona_NubariaSoft.pdf", segunda.RutaPdf);
        Assert.Equal(segunda, tercera);
        Assert.Equal(["Entrevista_Ejemplo_Persona_NubariaSoft.md", "Entrevista_Ejemplo_Persona_NubariaSoft.pdf"], Contenido(CarpetaSemana));
        // El .md ya estaba igual: no se ha vuelto a escribir ni a apuntar.
        Assert.Null(escrituras.HashDesde(segunda.RutaMd, 0));
        Assert.Equal(2, escrituras.Marca);
    }

    [Fact]
    public void Escribir_GuardarOtraVezConOtroContenido_NoPisaYUsaElSufijo()
    {
        Escritor().Escribir("Nubaria Soft", Semana, Markdown, origenPdf: null);

        var otra = Escritor().Escribir("Nubaria Soft", Semana, "# Cambiada\n", _pdf, reutilizarIguales: true);

        Assert.Equal(Relativa + "Entrevista_Ejemplo_Persona_NubariaSoft_2.md", otra.RutaMd);
        Assert.Equal(Markdown, File.ReadAllText(Path.Combine(CarpetaSemana, "Entrevista_Ejemplo_Persona_NubariaSoft.md")));
    }

    [Fact]
    public void Escribir_EmpresaConRutaParaSalirse_SeQuedaEnLaCarpetaDeLaSemana()
    {
        var escrita = Escritor().Escribir("..\\..\\Fuera/../secreto", Semana, Markdown, _pdf);

        Assert.Equal(Relativa + "Entrevista_Ejemplo_Persona_FueraSecreto.md", escrita.RutaMd);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_fuera));
    }

    [Theory]
    [InlineData("../Fuera")]
    [InlineData("..")]
    [InlineData("Archivo")]
    [InlineData("Semana 2026-11-30 (30 nov - 6 dic)/..")]
    [InlineData("Semana 2026-11-30 (30 nov - 6 dic)\\..\\..")]
    [InlineData("Semana 2026-11-30 (..)")]
    [InlineData("")]
    public void Escribir_SemanaQueNoEsUnaCarpetaDeSemana_ValidacionSinCrearNada(string semana)
    {
        var ex = Assert.Throws<ValidacionException>(() => Escritor().Escribir("Nubaria Soft", semana, Markdown, _pdf));

        Assert.Equal(EscritorCandidaturas.MensajeSemanaNoValida, ex.Message);
        Assert.Empty(Contenido(_raiz));
        Assert.Empty(Contenido(_fuera));
    }

    [Fact]
    public void Escribir_SinCarpetaCurriculum_ReglaNegocioSinCrearla()
    {
        var noExiste = Path.Combine(_temporal, "NoExiste");

        var ex = Assert.Throws<ReglaNegocioException>(() => Escritor(raiz: noExiste).Escribir("Nubaria Soft", Semana, Markdown, _pdf));

        Assert.Equal(RutasCurriculum.MensajeSinCarpeta, ex.Message);
        Assert.False(Directory.Exists(noExiste));
    }

    [Fact]
    public void Escribir_SinPersonaConfigurada_ReglaNegocioSinCrearNada()
    {
        var ex = Assert.Throws<ReglaNegocioException>(() => Escritor(persona: null).Escribir("Nubaria Soft", Semana, Markdown, _pdf));

        Assert.Equal(NombresCandidatura.MensajeSinPersona, ex.Message);
        Assert.Empty(Contenido(_raiz));
    }

    [FactConEnlacesSimbolicos]
    public void Escribir_CandidaturasEsUnEnlaceAOtraCarpeta_LoRechazaSinEscribirAlOtroLado()
    {
        Directory.CreateSymbolicLink(Path.Combine(_raiz, "Candidaturas"), _fuera);

        var ex = Assert.Throws<ValidacionException>(() => Escritor().Escribir("Nubaria Soft", Semana, Markdown, _pdf));

        Assert.Equal("La ruta del documento no es válida. Elige uno de los documentos sugeridos.", ex.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_fuera));
    }

    [FactConEnlacesSimbolicos]
    public void Escribir_LaCarpetaDeLaSemanaEsUnEnlace_LoRechazaSinEscribirAlOtroLado()
    {
        Directory.CreateDirectory(Path.Combine(_raiz, "Candidaturas"));
        Directory.CreateSymbolicLink(CarpetaSemana, _fuera);

        Assert.Throws<ValidacionException>(() => Escritor().Escribir("Nubaria Soft", Semana, Markdown, _pdf));

        Assert.Empty(Directory.EnumerateFileSystemEntries(_fuera));
    }

    /// <summary>
    /// Prueba el paso a «_2»: el enlace está en la carpeta, así que su nombre cuenta como cogido (y, aunque al otro lado
    /// haya justo el mismo contenido, no se reutiliza). No llega a probar la comprobación de <c>LinkTarget</c> del
    /// <c>Resolver</c> del escritor, que solo salta si el enlace aparece entre el listado de la carpeta y la escritura.
    /// </summary>
    [FactConEnlacesSimbolicos]
    public void Escribir_HayUnEnlaceConElNombreDelMd_NoEscribeAtravesDeElYUsaElSufijo()
    {
        var secreto = Path.Combine(_fuera, "secreto.md");
        File.WriteAllText(secreto, Markdown);
        Directory.CreateDirectory(CarpetaSemana);
        File.CreateSymbolicLink(Path.Combine(CarpetaSemana, "Entrevista_Ejemplo_Persona_NubariaSoft.md"), secreto);

        var escrita = Escritor().Escribir("Nubaria Soft", Semana, Markdown, _pdf, reutilizarIguales: true);

        Assert.Equal(Relativa + "Entrevista_Ejemplo_Persona_NubariaSoft_2.md", escrita.RutaMd);
        Assert.Equal(Markdown, File.ReadAllText(secreto));
        Assert.Equal(["secreto.md"], Contenido(_fuera));
    }

    [FactConEnlacesSimbolicos]
    public void Escribir_GuardarOtraVezConCandidaturasEnlazadaAOtraCarpeta_NoReutilizaNiEscribeAlOtroLado()
    {
        // Al otro lado del enlace, la misma guía que se va a guardar: no cuenta como igual, porque no pasa por RutaSegura.
        var semanaFuera = Directory.CreateDirectory(Path.Combine(_fuera, Semana)).FullName;
        File.WriteAllText(Path.Combine(semanaFuera, "Entrevista_Ejemplo_Persona_NubariaSoft.md"), Markdown);
        Directory.CreateSymbolicLink(Path.Combine(_raiz, "Candidaturas"), _fuera);

        var ex = Assert.Throws<ValidacionException>(() =>
            Escritor().Escribir("Nubaria Soft", Semana, Markdown, _pdf, reutilizarIguales: true));

        Assert.Equal("La ruta del documento no es válida. Elige uno de los documentos sugeridos.", ex.Message);
        Assert.Equal([Semana, Semana + "/Entrevista_Ejemplo_Persona_NubariaSoft.md"], Contenido(_fuera));
        Assert.Equal(Markdown, File.ReadAllText(Path.Combine(semanaFuera, "Entrevista_Ejemplo_Persona_NubariaSoft.md")));
    }

    [Theory]
    // El CV vigente justo en una carpeta de semana de Candidaturas: esa.
    [InlineData("Candidaturas/Semana 2026-11-02 (2 - 8 nov)/CV_Ejemplo_Persona_NET_Acme.pdf", "Semana 2026-11-16 (16 - 22 nov)",
        "Semana 2026-11-02 (2 - 8 nov)")]
    [InlineData("Candidaturas\\Semana 2026-11-02 (2 - 8 nov)\\CV_Ejemplo_Persona_NET_Acme.pdf", null, "Semana 2026-11-02 (2 - 8 nov)")]
    // Si no (en Archivo, en la raíz, en una subcarpeta o en una carpeta que no es de semana): la de la preparación.
    [InlineData("Archivo/CV_Ejemplo_Persona.pdf", "Semana 2026-11-16 (16 - 22 nov)", "Semana 2026-11-16 (16 - 22 nov)")]
    [InlineData("CV_Ejemplo_Persona.pdf", "Semana 2026-11-16 (16 - 22 nov)", "Semana 2026-11-16 (16 - 22 nov)")]
    [InlineData("Candidaturas/Semana 2026-11-02 (2 - 8 nov)/viejos/CV.pdf", "Semana 2026-11-16 (16 - 22 nov)", "Semana 2026-11-16 (16 - 22 nov)")]
    [InlineData("Candidaturas/Enviados/CV.pdf", "Semana 2026-11-16 (16 - 22 nov)", "Semana 2026-11-16 (16 - 22 nov)")]
    [InlineData("Candidaturas/../Semana 2026-11-02 (2 - 8 nov)/CV.pdf", "Semana 2026-11-16 (16 - 22 nov)", "Semana 2026-11-16 (16 - 22 nov)")]
    // Sin CV ni preparación válidos: la semana del envío (domingo 22/11 a las 23:30 UTC ya es lunes 23 en Madrid).
    [InlineData(null, null, "Semana 2026-11-23 (23 - 29 nov)")]
    [InlineData(null, "../Fuera", "Semana 2026-11-23 (23 - 29 nov)")]
    public void Semana_CvLuegoPreparacionLuegoEnvio(string? rutaCv, string? preparacion, string esperada)
    {
        var envio = new DateTime(2026, 11, 22, 23, 30, 0, DateTimeKind.Utc);

        Assert.Equal(esperada, EscritorGuiaEntrevista.Semana(rutaCv, preparacion, envio, new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void Semana_SinNadaMas_LaDeAhoraEnMadrid()
    {
        // Domingo 29/11 a las 23:30 UTC es ya lunes 30/11 en Madrid.
        Assert.Equal(Semana, EscritorGuiaEntrevista.Semana(null, null, null, new DateTime(2026, 11, 29, 23, 30, 0, DateTimeKind.Utc)));
    }
}
