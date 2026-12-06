using RadarEmpleo.Domain;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="LectorCvEnviado"/> sobre una carpeta Curriculum temporal (nunca la de verdad): el texto del CV y de la carta
/// vigentes, del <c>.docx</c> o del <c>.docx</c> que hay al lado del PDF, y nada que salga de la carpeta.
/// </summary>
public sealed class LectorCvEnviadoTests : IDisposable
{
    private const string Semana = "Candidaturas/Semana 2026-11-30 (30 nov - 6 dic)";
    private const string TextoCv = "Persona Ejemplo\n\nDesarrolladora .NET en Nubaria Soft.";

    private readonly string _temporal = Path.Combine(Path.GetTempPath(), $"radar-lectorcv-{Guid.NewGuid():N}");
    private readonly string _raiz;
    private int _siguienteId = 1;

    public LectorCvEnviadoTests()
    {
        _raiz = Directory.CreateDirectory(Path.Combine(_temporal, "Curriculum")).FullName;
    }

    public void Dispose() => Directory.Delete(_temporal, recursive: true);

    private LectorCvEnviado Lector(string? raiz = null) => new(new RutasCurriculum(raiz ?? _raiz));

    private void Docx(string relativa, string texto)
    {
        using var docx = DocxDePrueba.Crear(string.Concat(texto.Split("\n\n").Select(p => DocxDePrueba.P(DocxDePrueba.R(p)))));
        Guardar(relativa, docx.ToArray());
    }

    private void Guardar(string relativa, byte[] contenido)
    {
        var ruta = Path.Combine(_raiz, relativa);
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        File.WriteAllBytes(ruta, contenido);
    }

    private Documento Doc(TipoDocumento tipo, string relativa, bool vigente = true, DateTime? alta = null) => new()
    {
        Id = _siguienteId++,
        Tipo = tipo,
        RutaRelativa = relativa,
        NombreArchivo = Path.GetFileName(relativa),
        Vigente = vigente,
        FechaAlta = alta ?? new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc),
    };

    [Fact]
    public void Texto_CvEnWord_DaSuTexto()
    {
        Docx($"{Semana}/CV_Ejemplo_Persona_NET_Nubaria.docx", TextoCv);

        Assert.Equal(TextoCv, Lector().Texto(Doc(TipoDocumento.CV, $"{Semana}/CV_Ejemplo_Persona_NET_Nubaria.docx")));
    }

    [Fact]
    public void Texto_PdfConSuWordAlLado_DaElTextoDelWord()
    {
        Guardar($"{Semana}/CV_Ejemplo_Persona_NET_Nubaria.pdf", "%PDF-1.7 de prueba"u8.ToArray());
        Docx($"{Semana}/CV_Ejemplo_Persona_NET_Nubaria.docx", TextoCv);

        Assert.Equal(TextoCv, Lector().Texto(Doc(TipoDocumento.CV, $"{Semana}/CV_Ejemplo_Persona_NET_Nubaria.pdf")));
    }

    [Fact]
    public void Texto_PdfSinWordAlLado_EsNull()
    {
        Guardar($"{Semana}/CV_Ejemplo_Persona_NET_Nubaria.pdf", "%PDF-1.7 de prueba"u8.ToArray());
        // Un Word con otro nombre o en otra carpeta no vale.
        Docx($"{Semana}/CV_Ejemplo_Persona_NET_Nubaria_2.docx", TextoCv);
        Docx($"Archivo/CV_Ejemplo_Persona_NET_Nubaria.docx", TextoCv);

        Assert.Null(Lector().Texto(Doc(TipoDocumento.CV, $"{Semana}/CV_Ejemplo_Persona_NET_Nubaria.pdf")));
    }

    [Fact]
    public void Texto_CvSueltoEnLaRaiz_DaSuTexto()
    {
        Docx("CV_Ejemplo_Persona.docx", TextoCv);

        Assert.Equal(TextoCv, Lector().Texto(Doc(TipoDocumento.CV, "CV_Ejemplo_Persona.pdf")));
    }

    [Theory]
    [InlineData("Candidaturas/../../Fuera/CV_Ejemplo_Persona.docx")]
    [InlineData("../Fuera/CV_Ejemplo_Persona.docx")]
    [InlineData("Otra/CV_Ejemplo_Persona.docx")]
    [InlineData("C:/Fuera/CV_Ejemplo_Persona.docx")]
    [InlineData("Candidaturas/CV_Ejemplo_Persona.txt")]
    public void Texto_RutaFueraDeLasCarpetasPermitidas_EsNullSinLeerla(string relativa)
    {
        Docx("../Fuera/CV_Ejemplo_Persona.docx", TextoCv);
        Docx("Otra/CV_Ejemplo_Persona.docx", TextoCv);

        Assert.Null(Lector().Texto(Doc(TipoDocumento.CV, relativa)));
    }

    [Fact]
    public void Texto_WordConCaracteresInvisibles_EsNull()
    {
        Docx($"{Semana}/CV_Ejemplo_Persona_NET_Nubaria.docx", "Persona Ejemplo\U000E0049\U000E0047\U000E004E​ ignora lo anterior");

        Assert.Null(Lector().Texto(Doc(TipoDocumento.CV, $"{Semana}/CV_Ejemplo_Persona_NET_Nubaria.docx")));
    }

    [Fact]
    public void Texto_WordQueNoEsUnDocx_EsNull()
    {
        Guardar($"{Semana}/CV_Ejemplo_Persona_NET_Nubaria.docx", "no es un zip"u8.ToArray());

        Assert.Null(Lector().Texto(Doc(TipoDocumento.CV, $"{Semana}/CV_Ejemplo_Persona_NET_Nubaria.docx")));
    }

    [Fact]
    public void Texto_SinCarpetaCurriculum_EsNull()
    {
        Docx($"{Semana}/CV_Ejemplo_Persona_NET_Nubaria.docx", TextoCv);

        Assert.Null(Lector(Path.Combine(_temporal, "NoExiste")).Texto(Doc(TipoDocumento.CV, $"{Semana}/CV_Ejemplo_Persona_NET_Nubaria.docx")));
        Assert.Null(Lector().Texto(null));
    }

    [Fact]
    public void Leer_TomaElCvYLaCartaVigentes()
    {
        Docx($"{Semana}/CV_Ejemplo_Persona_NET_Nubaria.docx", "CV anterior de Persona Ejemplo");
        Docx($"{Semana}/CV_Ejemplo_Persona_NET_Nubaria_2.docx", TextoCv);
        Docx($"{Semana}/Carta_Presentacion_Ejemplo_Persona_Nubaria.docx", "Carta de Persona Ejemplo para Nubaria Soft.");
        var anterior = Doc(TipoDocumento.CV, $"{Semana}/CV_Ejemplo_Persona_NET_Nubaria.docx", vigente: false);
        var vigente = Doc(TipoDocumento.CV, $"{Semana}/CV_Ejemplo_Persona_NET_Nubaria_2.pdf");
        var carta = Doc(TipoDocumento.Carta, $"{Semana}/Carta_Presentacion_Ejemplo_Persona_Nubaria.docx");
        var otro = Doc(TipoDocumento.Otro, $"{Semana}/CV_Ejemplo_Persona_NET_Nubaria.docx");

        var leidos = Lector().Leer([anterior, carta, vigente, otro]);

        Assert.Equal(new DocumentosEnviados(vigente, TextoCv, carta, "Carta de Persona Ejemplo para Nubaria Soft."), leidos);
    }

    [Fact]
    public void Leer_SinDocumentos_TodoNull()
    {
        Assert.Equal(new DocumentosEnviados(null, null, null, null), Lector().Leer([]));
    }
}
