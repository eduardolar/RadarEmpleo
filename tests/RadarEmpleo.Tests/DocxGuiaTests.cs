using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.Extensions.Logging.Abstractions;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Documentos;
using RadarEmpleo.Services.Entrevistas;
using RadarEmpleo.Services.Pdf;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="DocxGuia"/> y <see cref="PdfGuiaEntrevista"/>: el .docx de la guía se lee con <see cref="LectorDocx"/> sin
/// marcas de Markdown, y el PDF sale con el conversor falso (o, con <c>RADAR_PRUEBA_WORD=1</c>, con Word). Datos inventados.
/// </summary>
public sealed class DocxGuiaTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"radar-guia-pdf-{Guid.NewGuid():N}", "ejecuciones", "7");

    public void Dispose()
    {
        try { Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(_carpeta))!, recursive: true); }
        catch (DirectoryNotFoundException) { /* no se creó */ }
    }

    internal static readonly string Markdown = GuiaMarkdown.Escribir(
        new GuiaEntrevistaDto(
            new PresentacionGuiaDto(EstadoRespuestaGuia.PreparalaTu, null, "No está en tus datos.", []),
            [], [],
            [new TecnicaGuiaDto("C#", "¿Para qué sirve *Span*?", "Usa `Span<T>` y mira https://docs.example.com/span")],
            [],
            ["¿Usáis #Scrum o [Kanban]?"],
            OfertaLeida: false, ConCv: true, "aa", "bb"),
        new CabeceraGuia("Nubaria Soft", "Desarrollador/a .NET", null, "https://empleo.example.com/ofertas/7", "CV_Ejemplo_Persona.pdf"));

    private static MemoryStream Docx()
    {
        var flujo = new MemoryStream();
        DocxGuia.Escribir(Markdown, flujo);
        flujo.Position = 0;
        return flujo;
    }

    [Fact]
    public void Escribir_SeAbreConLectorDocx_AptoSinOcultosYConElTextoSinMarcas()
    {
        var lectura = LectorDocx.Tramos(Docx());

        Assert.Null(lectura.MotivoNoApto);
        Assert.Empty(lectura.TramosOcultos);
        Assert.Equal(
            """
            Preparar la entrevista: Nubaria Soft

            Puesto: Desarrollador/a .NET

            Sin el texto de la oferta: las preguntas técnicas salen del puesto y del análisis.

            Presentación de un minuto

            Prepárala tú. No está en tus datos.

            Preguntas técnicas para practicar

            1. ¿Para qué sirve *Span*?

            Tema: C#

            Respuesta: Usa `Span<T>` y mira https://docs.example.com/span

            Preguntas para el entrevistador

            •	¿Usáis #Scrum o [Kanban]?

            Checklist del día

            ☐	Hora: mírala en el recordatorio o en el correo

            ☐	Oferta: https://empleo.example.com/ofertas/7

            ☐	CV enviado: CV_Ejemplo_Persona.pdf

            ☐	Repasa la presentación y las preguntas que tienes que preparar tú
            """.ReplaceLineEndings("\n"),
            lectura.TextoPlano());
    }

    [Fact]
    public void Escribir_TitulosEnNegritaYMasGrandes_ElAvisoEnCursivaYLaNegritaSoloDondeLaPone()
    {
        using var documento = WordprocessingDocument.Open(Docx(), isEditable: false);
        var parrafos = documento.MainDocumentPart!.Document!.Body!.Elements<Paragraph>().ToList();
        static string Formato(Run run) =>
            $"{run.InnerText}|{run.RunProperties?.Bold is not null}|{run.RunProperties?.Italic is not null}|{run.RunProperties?.FontSize?.Val?.Value}";

        Assert.Equal(["Preparar la entrevista: Nubaria Soft|True|False|32"], parrafos[0].Elements<Run>().Select(Formato));
        Assert.Equal(["Puesto:|True|False|", " Desarrollador/a .NET|False|False|"], parrafos[1].Elements<Run>().Select(Formato));
        Assert.Equal(["Sin el texto de la oferta: las preguntas técnicas salen del puesto y del análisis.|False|True|"],
            parrafos[2].Elements<Run>().Select(Formato));
        Assert.Equal(["Presentación de un minuto|True|False|28"], parrafos[3].Elements<Run>().Select(Formato));
        // A4.
        Assert.Equal(11906u, documento.MainDocumentPart.Document.Body.GetFirstChild<SectionProperties>()!.GetFirstChild<PageSize>()!.Width!.Value);
    }

    [Fact]
    public void Escribir_CaracteresQueNoCabenEnXml_SeQuitanYElDocxSeGuarda()
    {
        var flujo = new MemoryStream();
        DocxGuia.Escribir("a\uFFFFb\uFFFE", flujo);
        flujo.Position = 0;

        Assert.Equal("ab", LectorDocx.Tramos(flujo).TextoPlano());
    }

    [Fact]
    public async Task HacerAsync_ConElConversor_DejaSoloElPdfEnLaCarpetaDeTrabajo()
    {
        var conversor = new ConversorPdfFalso { PaginasWord = 2, PaginasPdf = 2 };

        var resultado = await new PdfGuiaEntrevista(conversor, NullLogger<PdfGuiaEntrevista>.Instance)
            .HacerAsync(Markdown, _carpeta, CancellationToken.None);

        Assert.Null(resultado.Aviso);
        Assert.Equal(2, resultado.Paginas);
        Assert.Equal([resultado.RutaPdf], Directory.GetFiles(_carpeta));
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(File.ReadAllBytes(resultado.RutaPdf!), 0, 5));
        var (docx, pdf) = Assert.Single(conversor.Llamadas);
        Assert.Equal(resultado.RutaPdf, pdf);
        Assert.Equal(Path.ChangeExtension(pdf, ".docx"), docx);
    }

    [Fact]
    public async Task HacerAsync_DosVeces_DosPdfConNombresDistintos()
    {
        var pdf = new PdfGuiaEntrevista(new ConversorPdfFalso(), NullLogger<PdfGuiaEntrevista>.Instance);

        var primero = await pdf.HacerAsync(Markdown, _carpeta, CancellationToken.None);
        var segundo = await pdf.HacerAsync(Markdown, _carpeta, CancellationToken.None);

        Assert.NotEqual(primero.RutaPdf, segundo.RutaPdf);
        Assert.Equal(new[] { primero.RutaPdf, segundo.RutaPdf }.Order(), Directory.GetFiles(_carpeta).Order());
    }

    [Fact]
    public async Task HacerAsync_Cancelada_LanzaLaCancelacionYNoDejaNada()
    {
        using var cancelada = new CancellationTokenSource();
        await cancelada.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new PdfGuiaEntrevista(new ConversorPdfFalso(), NullLogger<PdfGuiaEntrevista>.Instance).HacerAsync(Markdown, _carpeta, cancelada.Token));

        Assert.Empty(Directory.GetFileSystemEntries(_carpeta));
    }

    [Fact]
    public async Task HacerAsync_WordFalla_SinPdfConElAvisoYSinDejarNada()
    {
        var conversor = new ConversorPdfFalso { Fallo = FalloConversionPdf.ErrorDeWord };

        var resultado = await new PdfGuiaEntrevista(conversor, NullLogger<PdfGuiaEntrevista>.Instance)
            .HacerAsync(Markdown, _carpeta, CancellationToken.None);

        Assert.Equal(new PdfGuia(null, 0, "No se ha podido hacer el PDF: pulsa «Guardar otra vez»."), resultado);
        Assert.Single(conversor.Llamadas);
        Assert.Empty(Directory.GetFileSystemEntries(_carpeta));
    }
}

/// <summary>
/// <see cref="PdfGuiaEntrevista"/> con el Word de verdad (oculto): solo en Windows, con <c>RADAR_PRUEBA_WORD=1</c> y el visto
/// bueno de Eduardo; va con los demás tests de Word, de uno en uno.
/// </summary>
[Collection(nameof(ColeccionWordReal))]
public sealed class DocxGuiaWordRealTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"radar-guia-word-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try { Directory.Delete(_carpeta, recursive: true); }
        catch (DirectoryNotFoundException) { /* no se creó */ }
    }

    /// <summary>La guía de prueba cabe en una página: Word y el PDF dicen una.</summary>
    [FactConWord]
    public async Task HacerAsync_ConWord_PdfDeVerdadYLasPaginasCuadran()
    {
        var conversor = new ConversorPdfWord(OpcionesConversorPdf.PorDefecto(), NullLogger<ConversorPdfWord>.Instance);

        var resultado = await new PdfGuiaEntrevista(conversor, NullLogger<PdfGuiaEntrevista>.Instance)
            .HacerAsync(DocxGuiaTests.Markdown, _carpeta, CancellationToken.None);

        Assert.Null(resultado.Aviso);
        Assert.Equal(1, resultado.Paginas);
        Assert.Equal([resultado.RutaPdf], Directory.GetFiles(_carpeta));
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(File.ReadAllBytes(resultado.RutaPdf!), 0, 5));
    }
}
