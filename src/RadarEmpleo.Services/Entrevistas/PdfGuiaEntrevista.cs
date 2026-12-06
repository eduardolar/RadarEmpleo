using Microsoft.Extensions.Logging;
using RadarEmpleo.Services.Pdf;

namespace RadarEmpleo.Services.Entrevistas;

/// <summary>Lo que ha salido al hacer el PDF de la guía.</summary>
/// <param name="RutaPdf">Ruta completa del PDF en la carpeta de trabajo; null si no se ha podido hacer.</param>
/// <param name="Paginas">Las páginas del PDF (las más de las que cuentan Word y el PDF); 0 sin PDF.</param>
/// <param name="Aviso">Null si hay PDF; si no, <see cref="PdfGuiaEntrevista.AvisoSinPdf"/>, para el resumen.</param>
public sealed record PdfGuia(string? RutaPdf, int Paginas, string? Aviso);

/// <summary>
/// Hace el PDF de la guía de una PrepararEntrevista (F15): escribe el .docx de <see cref="DocxGuia"/> en la carpeta de
/// trabajo de la ejecución (fuera de Curriculum) y lo pasa a PDF con <see cref="IConversorPdf"/>. Si no sale, no es un
/// error: la guía y su <c>.md</c> se quedan igual y se devuelve el aviso. El .docx intermedio se borra siempre.
/// </summary>
public sealed class PdfGuiaEntrevista(IConversorPdf conversor, ILogger<PdfGuiaEntrevista> log)
{
    public const string AvisoSinPdf = "No se ha podido hacer el PDF: pulsa «Guardar otra vez».";

    /// <summary>
    /// Deja en <paramref name="carpetaTrabajo"/> (la crea si falta) un PDF con nombre nuevo, para que «Guardar otra vez»
    /// nunca choque con el de antes.
    /// </summary>
    /// <exception cref="OperationCanceledException">Se ha cancelado con <paramref name="cancelacion"/>.</exception>
    public async Task<PdfGuia> HacerAsync(string markdown, string carpetaTrabajo, CancellationToken cancelacion)
    {
        var nombre = $"guia-entrevista-{Guid.NewGuid():N}";
        var docx = Path.Combine(carpetaTrabajo, nombre + ".docx");
        var pdf = Path.Combine(carpetaTrabajo, nombre + ".pdf");
        try
        {
            Directory.CreateDirectory(carpetaTrabajo);
            await using (var archivo = new FileStream(docx, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                DocxGuia.Escribir(markdown, archivo);
            var paginas = await conversor.ConvertirAsync(docx, pdf, cancelacion);
            return new PdfGuia(pdf, Math.Max(paginas.PaginasWord, paginas.PaginasPdf), null);
        }
        catch (ConversionPdfException error)
        {
            log.LogWarning("No se ha podido pasar la guía de entrevista a PDF ({Fallo}): {Detalle}", error.Fallo, error.Detalle);
            return new PdfGuia(null, 0, AvisoSinPdf);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("No se ha podido escribir el Word de la guía de entrevista ({Fallo}).", DatosEnLog.Fallo(error));
            return new PdfGuia(null, 0, AvisoSinPdf);
        }
        finally
        {
            try { File.Delete(docx); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Se queda en la carpeta de trabajo de la ejecución, fuera de Curriculum.
                log.LogWarning("No se ha podido borrar el Word intermedio de la guía ({Fallo}).", DatosEnLog.Fallo(error));
            }
        }
    }
}
