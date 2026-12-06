using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Documentos;
using RadarEmpleo.Services.Entrevistas;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="DocxGuia"/>: el .docx de la guía se lee con <see cref="LectorDocx"/> sin marcas de Markdown. Datos inventados.
/// </summary>
public sealed class DocxGuiaTests
{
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
}
