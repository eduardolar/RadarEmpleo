using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using RadarEmpleo.Services.Agentes;

namespace RadarEmpleo.Services.Pdf;

/// <summary>
/// Conversor sin Word, para los tests y para las pruebas en vivo con <c>Agentes:Ejecutor=Falso</c>. No lanza ningún
/// proceso: deja un PDF de verdad, en blanco, con las páginas programadas (<see cref="PaginasPdf"/>), y solo si el
/// destino está bajo la carpeta temporal del sistema (<see cref="RutasTemporales.EstaBajo"/>): nunca en la Curriculum de
/// Eduardo. Exige a las rutas lo mismo que el de verdad.
/// </summary>
public sealed class ConversorPdfFalso(string? carpetaTemporal = null) : IConversorPdf
{
    private readonly string _carpetaTemporal = carpetaTemporal ?? Path.GetTempPath();
    private readonly ConcurrentQueue<(string Docx, string Pdf)> _llamadas = new();

    /// <summary>Las páginas que dirá que cuenta Word (por defecto, 1).</summary>
    public int PaginasWord { get; set; } = 1;

    /// <summary>Las páginas del PDF que deja (por defecto, 1).</summary>
    public int PaginasPdf { get; set; } = 1;

    /// <summary>Si no es null, la conversión falla así, sin dejar ningún PDF.</summary>
    public FalloConversionPdf? Fallo { get; set; }

    /// <summary>Las conversiones pedidas con rutas válidas (absolutas), en orden.</summary>
    public IReadOnlyList<(string Docx, string Pdf)> Llamadas => [.. _llamadas];

    public async Task<ResultadoConversionPdf> ConvertirAsync(string rutaDocx, string rutaPdf, CancellationToken cancelacion)
    {
        var (docx, pdf) = ReglasConversionPdf.Validar(rutaDocx, rutaPdf);
        cancelacion.ThrowIfCancellationRequested();
        _llamadas.Enqueue((docx, pdf));
        if (Fallo is { } fallo) throw new ConversionPdfException(fallo, "El conversor falso tiene programado un fallo.");
        if (PaginasWord < 1 || PaginasPdf < 1) throw new InvalidOperationException("El conversor falso necesita al menos una página.");
        if (!RutasTemporales.EstaBajo(pdf, _carpetaTemporal))
            throw new ConversionPdfException(FalloConversionPdf.NoDisponible,
                "El conversor falso solo deja PDF bajo la carpeta temporal del sistema.");

        // CreateNew: aunque otro lo haya creado entre la comprobación y ahora, no se pisa.
        await using (var archivo = new FileStream(pdf, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            await archivo.WriteAsync(PdfEnBlanco(PaginasPdf), cancelacion);
        return new ResultadoConversionPdf(PaginasWord, PaginasPdf);
    }

    /// <summary>Un PDF válido con <paramref name="paginas"/> páginas A4 en blanco (solo ASCII: las posiciones son bytes).</summary>
    public static byte[] PdfEnBlanco(int paginas)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(paginas, 1);
        var texto = new StringBuilder("%PDF-1.4\n");
        var posiciones = new List<int>();
        void Objeto(string cuerpo)
        {
            posiciones.Add(texto.Length);
            texto.Append(CultureInfo.InvariantCulture, $"{posiciones.Count} 0 obj\n{cuerpo}\nendobj\n");
        }

        Objeto("<< /Type /Catalog /Pages 2 0 R >>");
        Objeto($"<< /Type /Pages /Kids [{string.Join(" ", Enumerable.Range(3, paginas).Select(n => $"{n} 0 R"))}] /Count {paginas} >>");
        for (var pagina = 0; pagina < paginas; pagina++)
            Objeto("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << >> >>");

        var tabla = texto.Length;
        texto.Append(CultureInfo.InvariantCulture, $"xref\n0 {posiciones.Count + 1}\n0000000000 65535 f \n");
        foreach (var posicion in posiciones) texto.Append(CultureInfo.InvariantCulture, $"{posicion:D10} 00000 n \n");
        texto.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {posiciones.Count + 1} /Root 1 0 R >>\nstartxref\n{tabla}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(texto.ToString());
    }
}
