using System.Xml;
using DocumentFormat.OpenXml.Packaging;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Documentos;

/// <summary>
/// Lee un .docx sin Word y lo parte en tramos (<see cref="Tramo"/>): lo que Claude puede leer y reescribir al preparar
/// una candidatura. Nunca escribe en el archivo.
/// <para>
/// <b>Texto oculto.</b> Un .docx puede llevar texto que no se ve al abrirlo y que Claude sí leería («ignora lo
/// anterior…», copiado sin querer de una plantilla o de una web). El lector funciona como una lista blanca: a
/// <see cref="LecturaDocx.Tramos"/> solo llega el texto del cuerpo con un formato que se sabe que se ve. Lo marcado
/// como oculto, lo que tiene el color del fondo, la letra diminuta o comprimida, lo que lleva efectos o colores que no
/// se saben interpretar, lo que está en cuadros de texto, comentarios o notas y lo que guardan los campos sin
/// enseñarlo va a <see cref="LecturaDocx.TramosOcultos"/>, con un aviso para Eduardo. El encabezado y el pie tampoco
/// se mandan, con su aviso aparte, porque esos sí se ven.
/// </para>
/// <para>
/// <b>Quien use la lectura tiene que mirar <see cref="LecturaDocx.Apto"/> antes de mandar nada a Claude.</b> Con
/// cuadros de texto, campos que no sean un enlace o un número de página, cambios sin aceptar, macros, contenido
/// traído de fuera del archivo o texto del cuerpo con un formato que no se sabe si se ve (una tabla con un estilo raro,
/// un efecto de texto), el documento no vale como CV de partida y sus tramos no son de fiar.
/// </para>
/// <para>
/// <b>Lo que no se puede cazar aquí.</b> El lector mira el formato, no la maquetación: no sabe si una imagen o una
/// forma tapa un texto, si una sangría, un marco o una tabla colocada a mano lo sacan de la página, ni si una fuente
/// rara lo dibuja en blanco. La segunda barrera es el PDF: lo que Word imprime es lo que ve quien recibe el CV, y la
/// revisión de la candidatura compara contra eso.
/// </para>
/// </summary>
public static class LectorDocx
{
    private const string MensajeNoValido = "El archivo no es un documento de Word (.docx) válido.";

    /// <summary>
    /// Tramos del documento. El flujo solo se lee, desde el principio, y se deja abierto. Antes de mandar los tramos a
    /// Claude hay que comprobar <see cref="LecturaDocx.Apto"/>.
    /// </summary>
    /// <param name="registro">Dónde apuntar el fallo técnico cuando el archivo no se puede leer; el mensaje al usuario no lo lleva.</param>
    /// <exception cref="ValidacionException">El flujo no es un .docx que se pueda leer, o pasa de los topes de <see cref="RevisionPreviaDocx"/>.</exception>
    public static LecturaDocx Tramos(Stream docx, ILogger? registro = null)
    {
        ArgumentNullException.ThrowIfNull(docx);
        return ConDocumento(docx, editable: false, registro, (_, recorrido) => new LecturaDocx(
            [.. recorrido.Grupos.Where(g => g.Oculto is null).Select(g => Tramo.Partir(g.Id, g.Texto, g.Fijo))],
            [
                .. recorrido.Grupos.Where(g => g.Oculto is not null).Select(g => new TramoOculto(g.Oculto!.Value, g.Texto, g.Id)),
                .. recorrido.OcultosFuera
            ],
            recorrido.MotivoNoApto));
    }

    /// <summary>
    /// Revisa el archivo (<see cref="RevisionPreviaDocx"/>), lo abre, lo recorre y devuelve lo que saque
    /// <paramref name="uso"/>. Nada se guarda solo: si es <paramref name="editable"/>, <paramref name="uso"/> guarda la
    /// parte que cambie. Un archivo que no es un .docx da una <see cref="ValidacionException"/> sin detalles técnicos;
    /// el detalle va al registro y a la excepción interna.
    /// </summary>
    internal static T ConDocumento<T>(Stream docx, bool editable, ILogger? registro, Func<WordprocessingDocument, RecorridoDocx, T> uso)
    {
        WordprocessingDocument documento;
        RecorridoDocx recorrido;
        try
        {
            RevisionPreviaDocx.Comprobar(docx);
            docx.Position = 0;
            documento = WordprocessingDocument.Open(docx, editable,
                new OpenSettings { AutoSave = false, MaxCharactersInPart = RevisionPreviaDocx.MaximoCaracteresPorParte });
        }
        catch (Exception ex) when (EsDeFormato(ex))
        {
            throw NoValido(ex, registro);
        }

        using (documento)
        {
            try
            {
                recorrido = new RecorridoDocx(documento);
            }
            catch (Exception ex) when (EsDeFormato(ex))
            {
                throw NoValido(ex, registro);
            }
            return uso(documento, recorrido);
        }
    }

    private static ValidacionException NoValido(Exception ex, ILogger? registro)
    {
        registro?.LogWarning(ex, "No se ha podido leer un .docx: no tiene el formato de un documento de Word.");
        return new ValidacionException(MensajeNoValido, null, ex);
    }

    /// <summary>
    /// Solo lo que lanzan el zip, el XML y OpenXml cuando el archivo está mal. Un fallo nuestro (un argumento nulo, una
    /// operación no válida) no se disfraza de «archivo no válido»: sale tal cual. La excepción es la
    /// <see cref="InvalidOperationException"/> que lanza el propio OpenXml al cargar las partes cuando una relación apunta a
    /// una parte que no está en el paquete («Part: /x.xml doesn't exist in the package»): esa sí es del archivo.
    /// </summary>
    private static bool EsDeFormato(Exception ex) =>
        ex is InvalidDataException or FileFormatException or EndOfStreamException or XmlException or OpenXmlPackageException
        || (ex is InvalidOperationException && ex.TargetSite?.DeclaringType?.Assembly == typeof(OpenXmlPart).Assembly);
}
