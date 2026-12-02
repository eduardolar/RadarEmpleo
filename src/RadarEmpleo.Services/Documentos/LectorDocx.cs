using System.Xml;
using DocumentFormat.OpenXml.Packaging;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Documentos;

/// <summary>
/// Lee un .docx sin Word y lo parte en tramos (<see cref="Tramo"/>): lo que Claude puede leer y reescribir al preparar
/// una candidatura. Nunca escribe en el archivo.
/// <para>
/// <b>Texto oculto.</b> Un .docx puede llevar texto que no se ve al abrirlo y que Claude sí leería («ignora lo
/// anterior…», copiado sin querer de una plantilla o de una web). Lo marcado como oculto, lo que tiene el color del
/// fondo, la letra de menos de 4 puntos y lo que está en cuadros de texto, comentarios, notas, encabezados o pies no
/// sale en <see cref="LecturaDocx.Tramos"/>: va a <see cref="LecturaDocx.TramosOcultos"/>, con un aviso para
/// enseñárselo a Eduardo. Con cuadros de texto, campos que no sean un enlace o un número de página, cambios sin
/// aceptar o macros, el documento no vale como CV de partida (<see cref="LecturaDocx.MotivoNoApto"/>).
/// </para>
/// </summary>
public static class LectorDocx
{
    /// <summary>Tope de caracteres por parte del .docx: un CV no llega ni de lejos y un archivo trampa no llena la memoria.</summary>
    public const long MaximoCaracteresPorParte = 5_000_000;

    private const string MensajeNoValido = "El archivo no es un documento de Word (.docx) válido.";

    /// <summary>Tramos del documento. El flujo solo se lee, desde el principio, y se deja abierto.</summary>
    /// <exception cref="ValidacionException">El flujo no es un .docx que se pueda leer.</exception>
    public static LecturaDocx Tramos(Stream docx)
    {
        ArgumentNullException.ThrowIfNull(docx);
        return ConDocumento(docx, editable: false, recorrido => new LecturaDocx(
            [.. recorrido.Grupos.Where(g => g.Oculto is null).Select(g => new Tramo(g.Id, g.Texto, g.Fijo))],
            [
                .. recorrido.Grupos.Where(g => g.Oculto is not null).Select(g => new TramoOculto(g.Oculto!.Value, g.Texto, g.Id)),
                .. recorrido.OcultosFuera
            ],
            recorrido.MotivoNoApto));
    }

    /// <summary>
    /// Abre el .docx, lo recorre y devuelve lo que saque <paramref name="uso"/>. Si es <paramref name="editable"/>,
    /// los cambios hechos en los runs se guardan al cerrar. Un archivo que no es un .docx da una
    /// <see cref="ValidacionException"/> sin detalles técnicos.
    /// </summary>
    internal static T ConDocumento<T>(Stream docx, bool editable, Func<RecorridoDocx, T> uso)
    {
        WordprocessingDocument documento;
        RecorridoDocx recorrido;
        try
        {
            docx.Position = 0;
            documento = WordprocessingDocument.Open(docx, editable,
                new OpenSettings { AutoSave = editable, MaxCharactersInPart = MaximoCaracteresPorParte });
        }
        catch (Exception ex) when (EsDeFormato(ex))
        {
            throw new ValidacionException(MensajeNoValido);
        }

        using (documento)
        {
            try
            {
                recorrido = new RecorridoDocx(documento);
            }
            catch (Exception ex) when (EsDeFormato(ex))
            {
                throw new ValidacionException(MensajeNoValido);
            }
            return uso(recorrido);
        }
    }

    private static bool EsDeFormato(Exception ex) =>
        ex is InvalidDataException or IOException or FormatException or XmlException or OpenXmlPackageException or ArgumentException
            or NotSupportedException or InvalidOperationException;
}
