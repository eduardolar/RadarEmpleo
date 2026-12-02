using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using RadarEmpleo.Services.Pdf;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="ConversorPdfWord"/> con el PowerShell y el Word de verdad (pruebas W1–W4 del plan de la F8). Abren un Word
/// oculto en el PC: solo se ejecutan en Windows y con <c>RADAR_PRUEBA_WORD=1</c> (<see cref="FactConWordAttribute"/>), con
/// el visto bueno de Eduardo. Mejor con Word cerrado o, si está abierto, sin abrir ni cerrar documentos mientras duran.
/// Van solas (<see cref="ColeccionWordReal"/>): cuentan los <c>WINWORD.EXE</c> de la máquina.
/// </summary>
[Collection(nameof(ColeccionWordReal))]
public sealed class ConversorPdfWordRealTests : IDisposable
{
    // Con espacios, tilde, eñe y paréntesis, como las carpetas de verdad («Semana 2026-11-30 (…)»).
    private readonly string _carpeta = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), $"radar-word-{Guid.NewGuid():N}", "Semana 2026-11-30 (año, diseño)")).FullName;

    public void Dispose()
    {
        try { Directory.Delete(Path.GetDirectoryName(_carpeta)!, recursive: true); } catch (IOException) { /* temporal */ }
    }

    private static ConversorPdfWord Conversor() => new(OpcionesConversorPdf.PorDefecto(), NullLogger<ConversorPdfWord>.Instance);

    /// <summary>W1: un .docx de una página sale en un PDF de una página, y el .docx no cambia.</summary>
    [FactConWord]
    public async Task W1_UnDocxDeUnaPagina_DejaElPdfYCuentaUnaPaginaPorLosDosLados()
    {
        var docx = CrearDocx("CV_Ejemplo_Persona.docx", paginas: 1);
        var pdf = Path.ChangeExtension(docx, ".pdf");
        var hash = SHA256.HashData(File.ReadAllBytes(docx));

        var resultado = await Conversor().ConvertirAsync(docx, pdf, CancellationToken.None);

        Assert.Equal(new ResultadoConversionPdf(1, 1), resultado);
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(File.ReadAllBytes(pdf), 0, 5));
        Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(docx)));
        // Ni archivos de bloqueo (~$…) ni temporales al lado.
        Assert.Equal(["CV_Ejemplo_Persona.docx", "CV_Ejemplo_Persona.pdf"], Directory.GetFiles(_carpeta).Select(Path.GetFileName).Order());
    }

    /// <summary>W2: varias páginas se cuentan bien, y al acabar no queda ningún Word nuevo ni falta ninguno de los que había.</summary>
    [FactConWord]
    public async Task W2_TresPaginas_SeCuentanYNoQuedaNingunWordNuevoNiSeCierraElQueHabia()
    {
        var antes = Process.GetProcessesByName("WINWORD");
        try
        {
            var docx = CrearDocx("Carta_Presentacion_Ejemplo.docx", paginas: 3);
            var pdf = Path.ChangeExtension(docx, ".pdf");

            var resultado = await Conversor().ConvertirAsync(docx, pdf, CancellationToken.None);

            Assert.Equal(new ResultadoConversionPdf(3, 3), resultado);
            await Esperar.HastaAsync(() => !HayWordNuevo(antes), "Ha quedado un WINWORD.EXE que no estaba antes de la conversión.");
            Assert.All(antes, word => Assert.False(word.HasExited));
        }
        finally
        {
            foreach (var word in antes) word.Dispose();
        }
    }

    /// <summary>
    /// W3: una conversión cortada a medias (aquí por cancelación; el tope pasa por el mismo código) mata el Word oculto que
    /// había creado y ningún otro, y no deja PDF.
    /// </summary>
    [FactConWord]
    public async Task W3_CortadaAMedias_MataSoloSuWordYNoDejaPdf()
    {
        var antes = Process.GetProcessesByName("WINWORD");
        try
        {
            await CortarAlAnunciarAsync(Conversor(), antes);
        }
        finally
        {
            foreach (var word in antes) word.Dispose();
        }
    }

    /// <summary>W4: después de un corte como el de W3, la siguiente conversión sale bien y tampoco deja ningún Word.</summary>
    [FactConWord]
    public async Task W4_TrasUnCorte_LaSiguienteConversionSaleBien()
    {
        var antes = Process.GetProcessesByName("WINWORD");
        try
        {
            var conversor = Conversor();
            await CortarAlAnunciarAsync(conversor, antes);
            var docx = CrearDocx("CV_Despues_Del_Corte.docx", paginas: 1);
            var pdf = Path.ChangeExtension(docx, ".pdf");

            var resultado = await conversor.ConvertirAsync(docx, pdf, CancellationToken.None);

            Assert.Equal(new ResultadoConversionPdf(1, 1), resultado);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(File.ReadAllBytes(pdf), 0, 5));
            await Esperar.HastaAsync(() => !HayWordNuevo(antes), "Ha quedado un WINWORD.EXE que no estaba antes de la conversión.");
            Assert.All(antes, word => Assert.False(word.HasExited));
        }
        finally
        {
            foreach (var word in antes) word.Dispose();
        }
    }

    /// <summary>
    /// Lanza una conversión larga y la cancela en un momento conocido: cuando el script acaba de anunciar su Word y aún
    /// no ha abierto el documento. Comprueba que se cierra ese Word y ninguno de los que había, y que no queda PDF.
    /// </summary>
    private async Task CortarAlAnunciarAsync(ConversorPdfWord conversor, Process[] antes)
    {
        var docx = CrearDocx($"Documento_Largo_{Guid.NewGuid():N}.docx", paginas: 300);
        var pdf = Path.ChangeExtension(docx, ".pdf");
        using var cancelar = new CancellationTokenSource();
        var anunciado = new TaskCompletionSource<WordAnunciado>(TaskCreationOptions.RunContinuationsAsynchronously);
        conversor.AlAnunciarWord = anuncio => anunciado.TrySetResult(anuncio);
        try
        {
            var conversion = conversor.ConvertirAsync(docx, pdf, cancelar.Token);
            if (await Task.WhenAny(anunciado.Task, conversion) != anunciado.Task)
            {
                await conversion;
                Assert.Fail("La conversión ha acabado sin anunciar su Word: no se puede probar el corte.");
            }
            cancelar.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
            await Esperar.HastaAsync(() => !HayWordNuevo(antes), "Sigue vivo el Word oculto de la conversión cortada.");
            Assert.All(antes, word => Assert.False(word.HasExited));
            Assert.False(File.Exists(pdf));
        }
        finally
        {
            conversor.AlAnunciarWord = null;
            // Pase lo que pase, el test no deja su Word oculto: el que el script anunció, y solo ese.
            if (anunciado.Task.IsCompletedSuccessfully) ConversorPdfWord.MatarWordAnunciado(anunciado.Task.Result);
        }
    }

    private static bool HayWordNuevo(Process[] antes)
    {
        var ahora = Process.GetProcessesByName("WINWORD");
        try
        {
            return ahora.Any(word => antes.All(viejo => viejo.Id != word.Id));
        }
        finally
        {
            foreach (var word in ahora) word.Dispose();
        }
    }

    /// <summary>Un .docx mínimo y válido, con <paramref name="paginas"/> páginas separadas por saltos de página.</summary>
    private string CrearDocx(string nombre, int paginas)
    {
        const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var cuerpo = new StringBuilder();
        for (var pagina = 1; pagina <= paginas; pagina++)
        {
            var salto = pagina < paginas ? "<w:r><w:br w:type=\"page\"/></w:r>" : "";
            cuerpo.Append($"<w:p><w:r><w:t>Página {pagina} de la prueba</w:t></w:r>{salto}</w:p>");
        }

        var ruta = Path.Combine(_carpeta, nombre);
        using var zip = ZipFile.Open(ruta, ZipArchiveMode.Create);
        Escribir(zip, "[Content_Types].xml",
            "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
            "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
            "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
            "</Types>");
        Escribir(zip, "_rels/.rels",
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>" +
            "</Relationships>");
        Escribir(zip, "word/document.xml", $"<w:document xmlns:w=\"{W}\"><w:body>{cuerpo}<w:sectPr/></w:body></w:document>");
        return ruta;
    }

    private static void Escribir(ZipArchive zip, string nombre, string xml)
    {
        using var escritor = new StreamWriter(zip.CreateEntry(nombre).Open(), new UTF8Encoding(false));
        escritor.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" + xml);
    }
}

/// <summary>Los tests con el Word de verdad: de uno en uno, porque cuentan los <c>WINWORD.EXE</c> de la máquina.</summary>
[CollectionDefinition(nameof(ColeccionWordReal), DisableParallelization = true)]
public sealed class ColeccionWordReal;
