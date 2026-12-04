namespace RadarEmpleo.Services.Pdf;

/// <summary>Las páginas de un documento recién pasado a PDF, contadas dos veces para poder compararlas.</summary>
/// <param name="PaginasWord">Las que dice Word del .docx.</param>
/// <param name="PaginasPdf">Las que tiene el PDF que ha quedado en el disco.</param>
public sealed record ResultadoConversionPdf(int PaginasWord, int PaginasPdf);

/// <summary>Por qué no ha salido una conversión a PDF.</summary>
public enum FalloConversionPdf
{
    /// <summary>Las rutas no valen: no hay .docx, el PDF ya existe, falta su carpeta…</summary>
    EntradaNoValida,
    /// <summary>En este equipo no se puede convertir (no hay Windows PowerShell).</summary>
    NoDisponible,
    /// <summary>Word no ha acabado a tiempo.</summary>
    TiempoAgotado,
    /// <summary>Word (o el script) ha dicho que no ha podido.</summary>
    ErrorDeWord,
    /// <summary>La conversión ha acabado sin decir las páginas de forma que se entienda.</summary>
    SalidaNoValida
}

/// <summary>Una conversión a PDF que no ha salido. El mensaje se puede enseñar; <see cref="Detalle"/>, solo en el log.</summary>
public sealed class ConversionPdfException(FalloConversionPdf fallo, string mensaje, string? detalle = null) : Exception(mensaje)
{
    public FalloConversionPdf Fallo { get; } = fallo;

    /// <summary>
    /// Lo técnico (lo que ha dicho Word, el código de salida): nunca se enseña. Va al log, así que sin rutas
    /// (<see cref="DatosEnLog.SinRutas"/>): llevan el usuario de Windows y el nombre de la persona.
    /// </summary>
    public string? Detalle { get; } = DatosEnLog.SinRutas(detalle);
}

/// <summary>
/// Pasa un .docx a PDF. La implementación real es <see cref="ConversorPdfWord"/> (Word oculto, solo en Windows); los
/// tests y <c>Agentes:Ejecutor=Falso</c> usan <see cref="ConversorPdfFalso"/>.
/// </summary>
public interface IConversorPdf
{
    /// <summary>
    /// Deja en <paramref name="rutaPdf"/> el PDF de <paramref name="rutaDocx"/>, que solo se lee. Nunca pisa un PDF que
    /// ya exista, y si falla no deja ninguno a medias.
    /// </summary>
    /// <exception cref="ConversionPdfException">No se ha podido convertir; dice por qué.</exception>
    /// <exception cref="OperationCanceledException">Se ha cancelado con <paramref name="cancelacion"/>.</exception>
    Task<ResultadoConversionPdf> ConvertirAsync(string rutaDocx, string rutaPdf, CancellationToken cancelacion);
}

/// <summary>Lo que se le exige a las rutas de una conversión, igual para el conversor de verdad y para el falso.</summary>
public static class ReglasConversionPdf
{
    /// <summary>Las dos rutas, absolutas, tras comprobarlas.</summary>
    /// <exception cref="ConversionPdfException"><see cref="FalloConversionPdf.EntradaNoValida"/>, con el motivo.</exception>
    public static (string Docx, string Pdf) Validar(string rutaDocx, string rutaPdf)
    {
        if (string.IsNullOrWhiteSpace(rutaDocx) || string.IsNullOrWhiteSpace(rutaPdf))
            throw NoVale("Faltan la ruta del documento o la del PDF.");
        string docx, pdf;
        try
        {
            docx = Path.GetFullPath(rutaDocx);
            pdf = Path.GetFullPath(rutaPdf);
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw NoVale("La ruta del documento o la del PDF no es válida.");
        }
        if (!string.Equals(Path.GetExtension(docx), ".docx", StringComparison.OrdinalIgnoreCase))
            throw NoVale("El documento que se pasa a PDF tiene que ser un .docx.");
        if (!string.Equals(Path.GetExtension(pdf), ".pdf", StringComparison.OrdinalIgnoreCase))
            throw NoVale("El archivo de destino tiene que ser un .pdf.");
        if (!File.Exists(docx)) throw NoVale("No existe el documento que hay que pasar a PDF.");
        if (!Directory.Exists(Path.GetDirectoryName(pdf))) throw NoVale("No existe la carpeta donde tiene que quedar el PDF.");
        if (File.Exists(pdf) || Directory.Exists(pdf)) throw NoVale("Ya existe un PDF con ese nombre y no se pisa.");
        return (docx, pdf);
    }

    private static ConversionPdfException NoVale(string mensaje) => new(FalloConversionPdf.EntradaNoValida, mensaje);
}
