using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Documentos;

/// <summary>Los runs de un tramo dentro del documento abierto. <see cref="Oculto"/> y <see cref="Fijo"/> como en el dominio.</summary>
internal sealed record GrupoRuns(string Id, IReadOnlyList<Run> Runs, string Texto, MotivoOculto? Oculto, bool Fijo);

/// <summary>
/// Recorre el cuerpo de un .docx y lo parte en tramos. Lo comparten <see cref="LectorDocx"/> y
/// <see cref="EditorDocx"/>, para que los ids que uno enseña sean los que el otro encuentra.
/// <para>
/// Los párrafos se numeran en el orden del documento, también los de las tablas. Dentro de un párrafo, un tramo son
/// los runs seguidos con el mismo formato y el mismo contenedor (un enlace no se mezcla con lo de fuera). El número
/// de un tramo no depende de su texto: editar un tramo, o dejarlo vacío, no mueve los ids de los demás.
/// </para>
/// <para>
/// Es una lista blanca: solo salen como visibles los runs que están donde se espera (el cuerpo, una tabla, un control
/// de contenido, un enlace) y con un formato que <see cref="VisibilidadDocx"/> entiende. Lo demás va a los ocultos o
/// deja el documento como no apto.
/// </para>
/// </summary>
internal sealed partial class RecorridoDocx
{
    private const string CambiosSinAceptar = "tiene cambios sin aceptar (control de cambios)";
    private const string TablaDudosa =
        "tiene una tabla con un estilo que la app no sabe leer (cámbialo a «Tabla con cuadrícula» en Word y vuelve a intentarlo)";
    private const string FormatoDudoso =
        "tiene texto con un formato que la app no sabe leer, como un efecto de texto o un color raro (quítaselo en Word y vuelve a intentarlo)";
    private const string CampoEnlace = "HYPERLINK";

    /// <summary>Campos que Word recalcula al abrir o al imprimir: lo guardado solo vale si es un número.</summary>
    private static readonly HashSet<string> CamposDePagina = new(StringComparer.Ordinal) { "PAGE", "NUMPAGES", "SECTIONPAGES" };

    private enum TipoCampo { Ninguno, Enlace, Pagina, Raro }

    /// <summary>Un campo abierto. Mientras <see cref="Instruccion"/> no sea null, lo que llega es instrucción y no se ve.</summary>
    private sealed class CampoAbierto
    {
        public StringBuilder? Instruccion { get; set; }
        public string Nombre { get; set; } = "";
    }

    private readonly VisibilidadDocx _visibilidad;
    private readonly List<string> _motivosNoApto = [];

    // Campos abiertos: los complejos pueden seguir en otro párrafo.
    private readonly Stack<CampoAbierto> _campos = new();

    // Tramo que se está formando.
    private MotivoOculto? _parrafoOculto;
    private int _numeroParrafo;
    private int _numeroTramo;
    private List<Run>? _runs;
    private OpenXmlElement? _contenedor;
    private string _clave = "";
    private bool _fijoForzado;
    private TipoCampo _tipoCampo;
    private readonly StringBuilder _texto = new();

    /// <summary>Todos los tramos con texto del cuerpo, visibles y ocultos, en orden.</summary>
    public List<GrupoRuns> Grupos { get; } = [];

    /// <summary>Texto que no es de ningún tramo: cuadros de texto, comentarios, notas, encabezados, pies, instrucciones de campos y lo borrado.</summary>
    public List<TramoOculto> OcultosFuera { get; } = [];

    /// <summary>Por qué el documento no sirve como CV de partida, o null si sirve.</summary>
    public string? MotivoNoApto => _motivosNoApto.Count == 0
        ? null
        : $"No vale como CV de partida: {string.Join("; ", _motivosNoApto)}.";

    /// <summary>
    /// La parte principal (<c>word/document.xml</c>), o null si no la nombra. Si la nombra y no está en el paquete,
    /// OpenXml lanza <see cref="InvalidOperationException"/>: es un archivo mal hecho, no un fallo nuestro.
    /// </summary>
    private static MainDocumentPart? PartePrincipal(WordprocessingDocument documento)
    {
        try
        {
            return documento.MainDocumentPart;
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidDataException("El documento nombra una parte principal que no está.", ex);
        }
    }

    public RecorridoDocx(WordprocessingDocument documento)
    {
        var principal = PartePrincipal(documento);
        var cuerpo = principal?.Document?.Body ?? throw new InvalidDataException("El documento no tiene cuerpo.");
        _visibilidad = new VisibilidadDocx(principal!);

        if (documento.DocumentType != WordprocessingDocumentType.Document)
            NoApto("no es un documento .docx normal (es una plantilla o lleva macros)");
        RevisarPartes(documento);
        if (cuerpo.Descendants<AlternateContent>().Any(a => !a.Ancestors<Run>().Any()))
            NoApto("tiene contenido guardado en dos versiones, y la app no sabe cuál enseña Word");
        if (cuerpo.Descendants<SdtProperties>().Any(p => p.ChildElements.Any(h => h.LocalName == "dataBinding")))
            NoApto("tiene controles de contenido que sacan su texto de otra parte del archivo");

        foreach (var parrafo in cuerpo.Descendants<Paragraph>())
        {
            if (parrafo.Ancestors<TextBoxContent>().Any()) continue;
            if (!EstaDondeSeEspera(parrafo))
            {
                NoApto("tiene texto en una parte del documento que la app no sabe leer");
                Ocultar(MotivoOculto.FormatoDudoso, TextoPropio(parrafo));
                continue;
            }
            _parrafoOculto = _visibilidad.Parrafo(parrafo);
            _numeroParrafo++;
            _numeroTramo = 0;
            Recorrer(parrafo);
            Cerrar();
        }

        if (_campos.Count > 0) NoApto("tiene un campo de Word sin cerrar");
        while (_campos.Count > 0)
        {
            CerrarInstruccion();
            _campos.Pop();
        }

        var cuadros = cuerpo.Descendants<TextBoxContent>().ToList();
        if (cuadros.Count > 0) NoApto("tiene cuadros de texto");
        // Un cuadro de texto suele ir dos veces (el dibujo nuevo y su versión antigua): cada texto, una vez.
        foreach (var texto in cuadros.SelectMany(TextosDe).Distinct(StringComparer.Ordinal))
            Ocultar(MotivoOculto.CuadroTexto, texto);

        Anotar(MotivoOculto.Comentario, principal.WordprocessingCommentsPart?.Comments);
        foreach (var nota in principal.FootnotesPart?.Footnotes?.Elements<Footnote>() ?? [])
            Anotar(MotivoOculto.NotaAlPie, nota);
        foreach (var nota in principal.EndnotesPart?.Endnotes?.Elements<Endnote>() ?? [])
            Anotar(MotivoOculto.NotaAlFinal, nota);
        foreach (var parte in principal.HeaderParts) Anotar(MotivoOculto.Encabezado, parte.Header);
        foreach (var parte in principal.FooterParts) Anotar(MotivoOculto.PiePagina, parte.Footer);
    }

    /// <summary>
    /// Ninguna parte puede traer contenido de fuera del archivo (una plantilla, una imagen enlazada, un subdocumento)
    /// ni incrustar otro documento. Los enlaces normales sí valen: no cambian lo que dice el texto.
    /// </summary>
    private void RevisarPartes(WordprocessingDocument documento)
    {
        var hayExternas = documento.ExternalRelationships.Any();
        foreach (var parte in documento.GetAllParts())
        {
            hayExternas |= parte.ExternalRelationships.Any();
            if (parte is AlternativeFormatImportPart) NoApto("incrusta otro documento");
        }
        if (hayExternas) NoApto("trae contenido de fuera del archivo (una plantilla, una imagen enlazada u otro documento)");
    }

    /// <summary>¿Cuelga el párrafo del cuerpo solo a través de tablas y controles de contenido?</summary>
    private static bool EstaDondeSeEspera(Paragraph parrafo) =>
        parrafo.Ancestors().TakeWhile(a => a is not Body).All(a =>
            a is Table or TableRow or TableCell or SdtBlock or SdtContentBlock or SdtRow or SdtContentRow or SdtCell or SdtContentCell);

    private void NoApto(string motivo)
    {
        if (!_motivosNoApto.Contains(motivo)) _motivosNoApto.Add(motivo);
    }

    private void Ocultar(MotivoOculto motivo, string texto)
    {
        if (!string.IsNullOrWhiteSpace(texto)) OcultosFuera.Add(new TramoOculto(motivo, texto, null));
    }

    private void Anotar(MotivoOculto motivo, OpenXmlElement? raiz)
    {
        if (raiz is null) return;
        foreach (var texto in TextosDe(raiz)) Ocultar(motivo, texto);
    }

    /// <summary>El texto de cada párrafo con algo escrito.</summary>
    private static IEnumerable<string> TextosDe(OpenXmlElement raiz) =>
        raiz.Descendants<Paragraph>().Select(TextoPropio).Where(t => !string.IsNullOrWhiteSpace(t));

    /// <summary>Todo el texto de un párrafo, se vea o no, sin contar el de los párrafos que lleve dentro.</summary>
    private static string TextoPropio(Paragraph parrafo) =>
        string.Concat(parrafo.Descendants().Where(e => e.Ancestors<Paragraph>().First() == parrafo).Select(TextoCualquiera));

    /// <summary>Como <see cref="TextoDe"/>, pero también con lo borrado y las instrucciones de los campos.</summary>
    private static string? TextoCualquiera(OpenXmlElement elemento) =>
        elemento is DeletedText or FieldCode or DeletedFieldCode ? elemento.InnerText : TextoDe(elemento);

    /// <summary>Lo que un elemento de un run pone en el texto del tramo, o null si no es texto.</summary>
    private static string? TextoDe(OpenXmlElement elemento) => elemento switch
    {
        Text texto => texto.Text,
        TabChar => "\t",
        CarriageReturn => "\n",
        Break salto when salto.Type is null || salto.Type.InnerText == "textWrapping" => "\n",
        // U+2011, el guion de no separación: así vuelve a quedar igual al escribirlo.
        NoBreakHyphen => "‑",
        _ => null
    };

    /// <summary>¿Es de los elementos que <see cref="EditorDocx"/> quita y vuelve a poner al cambiar el texto?</summary>
    internal static bool EsContenidoDeTexto(OpenXmlElement elemento) =>
        TextoDe(elemento) is not null || elemento is SoftHyphen or LastRenderedPageBreak;

    private void Recorrer(OpenXmlElement contenedor)
    {
        foreach (var hijo in contenedor.ChildElements)
        {
            switch (hijo)
            {
                case Run run:
                    Procesar(run, contenedor);
                    break;
                // No cortan un tramo: Word los mete en medio de una frase al revisar la ortografía o al marcar algo.
                case ParagraphProperties or ProofError or BookmarkStart or BookmarkEnd or PermStart or PermEnd
                    or CommentRangeStart or CommentRangeEnd:
                    break;
                case DeletedRun or MoveFromRun:
                    // Lo borrado va en «delText»; lo movido a otro sitio, en un «t» normal.
                    Cerrar();
                    NoApto(CambiosSinAceptar);
                    Ocultar(MotivoOculto.Borrado, string.Concat(hijo.Descendants().Select(TextoCualquiera)));
                    break;
                case SimpleField campo:
                    Cerrar();
                    _campos.Push(new CampoAbierto { Nombre = RevisarInstruccion(campo.Instruction?.Value ?? "") });
                    Recorrer(campo);
                    Cerrar();
                    _campos.Pop();
                    break;
                case SdtRun control:
                    Cerrar();
                    if (control.SdtContentRun is { } contenido) Recorrer(contenido);
                    Cerrar();
                    break;
                case Hyperlink or InsertedRun or MoveToRun:
                    if (hijo is not Hyperlink) NoApto(CambiosSinAceptar);
                    Cerrar();
                    Recorrer(hijo);
                    Cerrar();
                    break;
                default:
                    // Cualquier otro contenedor: lo que lleve dentro no se lee como tramo.
                    Cerrar();
                    Ocultar(MotivoOculto.FormatoDudoso, string.Concat(hijo.Descendants().Select(TextoCualquiera)));
                    break;
            }
        }
    }

    private void Procesar(Run run, OpenXmlElement contenedor)
    {
        var texto = new StringBuilder();
        var especial = false;
        var conMarcaDeCampo = false;
        foreach (var hijo in run.ChildElements)
        {
            if (hijo is RunProperties or SoftHyphen or LastRenderedPageBreak) continue;
            var instruccion = _campos.TryPeek(out var abierto) ? abierto.Instruccion : null;
            if (TextoDe(hijo) is { } trozo)
            {
                if (instruccion is null)
                {
                    texto.Append(trozo);
                    continue;
                }
                // Entre el principio de un campo y su separador todo es instrucción: Word no lo enseña.
                instruccion.Append(trozo);
                especial = true;
                continue;
            }

            especial = true;
            switch (hijo)
            {
                case FieldChar marca:
                    conMarcaDeCampo = true;
                    var tipo = marca.FieldCharType?.InnerText;
                    if (tipo == "begin") _campos.Push(new CampoAbierto { Instruccion = new StringBuilder() });
                    else CerrarInstruccion();
                    if (tipo == "end" && _campos.Count > 0) _campos.Pop();
                    break;
                case FieldCode or DeletedFieldCode:
                    if (instruccion is not null) instruccion.Append(hijo.InnerText);
                    else Ocultar(MotivoOculto.InstruccionCampo, hijo.InnerText);
                    break;
                case DeletedText:
                    NoApto(CambiosSinAceptar);
                    Ocultar(MotivoOculto.Borrado, hijo.InnerText);
                    break;
            }
        }

        if (conMarcaDeCampo)
        {
            // Texto en el mismo run que una marca de campo: no se sabe de qué lado cae.
            Cerrar();
            Ocultar(MotivoOculto.FormatoDudoso, texto.ToString());
            return;
        }

        var campo = CampoActual();
        if (especial)
        {
            // Un dibujo, un salto de página, un símbolo o una referencia a una nota: va solo y no se reescribe.
            Cerrar();
            if (texto.Length == 0) return;
            Abrir(contenedor, "", fijoForzado: true, campo);
        }
        else
        {
            // El resultado de un campo (el texto de un enlace, un número de página) tampoco se reescribe.
            var clave = $"{campo}:{Clave(run)}";
            var enCampo = campo != TipoCampo.Ninguno;
            if (_runs is null || _fijoForzado != enCampo || _contenedor != contenedor || _clave != clave)
            {
                Cerrar();
                Abrir(contenedor, clave, fijoForzado: enCampo, campo);
            }
        }
        _runs!.Add(run);
        _texto.Append(texto);
        if (especial) Cerrar();
    }

    private void Abrir(OpenXmlElement contenedor, string clave, bool fijoForzado, TipoCampo campo)
    {
        _runs = [];
        _contenedor = contenedor;
        _clave = clave;
        _fijoForzado = fijoForzado;
        _tipoCampo = campo;
        _numeroTramo++;
    }

    private void Cerrar()
    {
        if (_runs is null) return;
        var texto = _texto.ToString();
        if (_runs.Count > 0 && !string.IsNullOrWhiteSpace(texto))
        {
            var oculto = _parrafoOculto ?? _tipoCampo switch
            {
                TipoCampo.Raro => MotivoOculto.ResultadoCampo,
                TipoCampo.Pagina when !Numero().IsMatch(texto) => MotivoOculto.ResultadoCampo,
                _ => _visibilidad.Run(_runs[0])
            };
            // Red de seguridad: un tramo del cuerpo que no se sabe si se ve no se puede dejar fuera sin más, porque
            // el CV llegaría a Claude a medias (sin la experiencia de una tabla, por ejemplo).
            if (oculto == MotivoOculto.FormatoDudoso)
                NoApto(_parrafoOculto == MotivoOculto.FormatoDudoso || _visibilidad.SinPresupuesto ? TablaDudosa : FormatoDudoso);
            Grupos.Add(new GrupoRuns($"p{_numeroParrafo}.t{_numeroTramo}", _runs, texto, oculto,
                _fijoForzado || ReglasTramo.EsFijo(texto)));
        }
        _runs = null;
        _texto.Clear();
    }

    // --- Campos ---

    /// <summary>
    /// Qué clase de resultado de campo es lo que venga ahora. Solo se enseña tal cual el texto de un enlace; el de un
    /// número de página, si es un número; el de cualquier otro campo, o el que cae dentro de la instrucción de otro
    /// campo, es <see cref="TipoCampo.Raro"/> y va a los ocultos.
    /// </summary>
    private TipoCampo CampoActual()
    {
        var tipo = _campos.Count == 0 ? TipoCampo.Ninguno : TipoCampo.Enlace;
        foreach (var campo in _campos)
        {
            if (campo.Instruccion is not null) return TipoCampo.Raro;
            if (CamposDePagina.Contains(campo.Nombre)) tipo = TipoCampo.Pagina;
            else if (campo.Nombre != CampoEnlace) return TipoCampo.Raro;
        }
        return tipo;
    }

    /// <summary>Da por terminada la instrucción del campo complejo abierto y la revisa (una sola vez).</summary>
    private void CerrarInstruccion()
    {
        if (!_campos.TryPeek(out var campo) || campo.Instruccion is not { } instruccion) return;
        campo.Instruccion = null;
        campo.Nombre = RevisarInstruccion(instruccion.ToString());
    }

    /// <summary>
    /// Devuelve el nombre del campo. Si no es un enlace ni un número de página, el documento no es apto. La instrucción
    /// no se ve en Word: si lleva algo más que el nombre del campo y la dirección de un enlace, va a los ocultos.
    /// </summary>
    private string RevisarInstruccion(string instruccion)
    {
        var nombre = (instruccion.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "").ToUpperInvariant();
        if (nombre != CampoEnlace && !CamposDePagina.Contains(nombre))
        {
            var visible = new string(nombre.Where(char.IsAsciiLetterOrDigit).Take(20).ToArray());
            NoApto(visible.Length == 0
                ? "tiene un campo de Word que la app no sabe conservar"
                : $"tiene un campo de Word («{visible}») que la app no sabe conservar");
        }
        if (!InstruccionSimple().IsMatch(instruccion)) Ocultar(MotivoOculto.InstruccionCampo, instruccion.Trim());
        return nombre;
    }

    // «PAGE», «NUMPAGES \* Arabic \* MERGEFORMAT» o «HYPERLINK "direccion-sin-espacios"» con los modificadores que pone
    // Word: «\l "marcador"», «\t "_blank"», «\h», «\n» y la información en pantalla, «\o "Mi perfil"». Esa se ve al pasar
    // el ratón y nunca se manda a Claude: no es texto escondido. Fuera de eso no cabe una frase.
    [GeneratedRegex("""^\s*(?:(?:PAGE|NUMPAGES|SECTIONPAGES)(?:\s+\\\*\s+[A-Za-z]{1,20}){0,3}|HYPERLINK(?:\s+"[^"\s\\]{1,500}")?(?:\s+(?:\\[lt]\s+"[^"\s\\]{1,100}"|\\o\s+"[^"\\]{0,255}"|\\[hn])){0,5})\s*$""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InstruccionSimple();

    [GeneratedRegex(@"^\s*\d{1,4}\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Numero();

    /// <summary>
    /// El formato de un run como texto, para saber si dos seguidos son del mismo tramo. El idioma y «no revisar la
    /// ortografía» no cuentan: Word los cambia en mitad de una frase y no se ven.
    /// </summary>
    private static string Clave(Run run)
    {
        if (run.RunProperties is not { } formato) return "";
        var copia = (RunProperties)formato.CloneNode(true);
        copia.RemoveAllChildren<Languages>();
        copia.RemoveAllChildren<NoProof>();
        return copia.HasChildren ? copia.OuterXml : "";
    }
}
