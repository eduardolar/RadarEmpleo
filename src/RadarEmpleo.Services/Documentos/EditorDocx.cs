using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Documentos;

/// <summary>
/// Cambia el texto de los tramos de un .docx sin Word y sin reconstruir el documento: el texto nuevo (el del núcleo del
/// tramo, <see cref="Tramo.Nucleo"/>, con sus espacios de los bordes alrededor) va en el primer run del tramo, con su
/// formato, y los demás runs del tramo se quedan vacíos. Todo lo demás (estilos, tablas,
/// imágenes, márgenes) no se toca. Trabaja siempre sobre una copia: <see cref="CopiarYAplicar"/> la crea y nunca
/// abre el original para escribir.
/// </summary>
public static class EditorDocx
{
    /// <summary>Campo del JSON al que se asocian los errores.</summary>
    public const string Campo = "cambios";

    /// <summary>
    /// Copia <paramref name="rutaOriginal"/> en <paramref name="rutaCopia"/>, que no puede existir, y aplica los
    /// cambios en la copia. El original solo se abre para leer. Si los cambios no valen, la copia no queda en el disco.
    /// </summary>
    /// <param name="deLaApp">Cambios que decide la propia app, no Claude (la fecha de la carta, <see cref="FechaCarta"/>):
    /// pueden tocar un tramo fijo.</param>
    /// <exception cref="ValidacionException">Un tramo no existe, es fijo o está repetido, o el texto no vale.</exception>
    /// <exception cref="ReglaNegocioException">El documento no vale como CV de partida.</exception>
    /// <exception cref="IOException">La copia ya existe (nunca se pisa un archivo) o no se puede leer el original.</exception>
    public static void CopiarYAplicar(string rutaOriginal, string rutaCopia, IReadOnlyCollection<CambioTramo> cambios, ILogger? registro = null,
        IReadOnlyCollection<CambioTramo>? deLaApp = null)
    {
        ArgumentNullException.ThrowIfNull(cambios);
        // CreateNew: si ya hay un archivo (el original incluido), falla aquí y no se toca.
        using var copia = new FileStream(rutaCopia, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        try
        {
            using (var original = new FileStream(rutaOriginal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                original.CopyTo(copia);
            Aplicar(copia, cambios, registro, deLaApp);
        }
        catch
        {
            copia.Dispose();
            File.Delete(rutaCopia);
            throw;
        }
    }

    /// <summary>
    /// Aplica los cambios en <paramref name="copia"/>, un flujo de lectura y escritura con la copia del documento.
    /// Primero se comprueban todos: si alguno no vale, no se escribe nada. Sin cambios, la copia queda byte a byte igual.
    /// </summary>
    /// <param name="deLaApp">Como en <see cref="CopiarYAplicar"/>: pueden tocar un tramo fijo.</param>
    /// <exception cref="ValidacionException">Un tramo no existe, es fijo o está repetido, o el texto no vale.</exception>
    /// <exception cref="ReglaNegocioException">El documento no vale como CV de partida.</exception>
    public static void Aplicar(Stream copia, IReadOnlyCollection<CambioTramo> cambios, ILogger? registro = null,
        IReadOnlyCollection<CambioTramo>? deLaApp = null)
    {
        ArgumentNullException.ThrowIfNull(copia);
        ArgumentNullException.ThrowIfNull(cambios);
        if (!copia.CanSeek || !copia.CanWrite)
            throw new ArgumentException("La copia tiene que ser un flujo de lectura y escritura.", nameof(copia));

        // Una pasada solo de lectura para comprobar; la de escritura, solo si hay algo que cambiar.
        var textos = LectorDocx.ConDocumento(copia, editable: false, registro, (_, recorrido) => Comprobar(recorrido, cambios, deLaApp ?? []));
        if (textos.Count == 0) return;

        LectorDocx.ConDocumento(copia, editable: true, registro, (documento, recorrido) =>
        {
            var finales = ConBordes(recorrido.Grupos, textos);
            foreach (var grupo in recorrido.Grupos)
                if (finales.TryGetValue(grupo.Id, out var texto)) Escribir(grupo, texto);
            // Solo se guarda el cuerpo: los estilos, el encabezado y las demás partes se quedan como estaban.
            documento.MainDocumentPart!.Document!.Save();
            return true;
        });
    }

    private static Dictionary<string, string> Comprobar(RecorridoDocx recorrido, IReadOnlyCollection<CambioTramo> cambios,
        IReadOnlyCollection<CambioTramo> deLaApp)
    {
        if (recorrido.MotivoNoApto is { } motivo) throw new ReglaNegocioException(motivo);

        // Los ocultos no cuentan: para quien pide el cambio, no existen.
        var tramos = recorrido.Grupos.Where(g => g.Oculto is null).ToDictionary(g => g.Id, StringComparer.Ordinal);
        var textos = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (cambio, esDeLaApp) in cambios.Select(c => (c, false)).Concat(deLaApp.Select(c => (c, true))))
        {
            var id = Citable(cambio?.Tramo);
            if (cambio?.Tramo is null || !tramos.TryGetValue(cambio.Tramo, out var tramo))
                throw new ValidacionException($"El tramo «{id}» no existe en el documento.", Campo);
            if (tramo.Fijo && !esDeLaApp)
                throw new ValidacionException(
                    $"El tramo «{id}» es fijo (un año, un nivel de idioma, un dato de contacto o un campo) y no se puede cambiar.", Campo);
            if (cambio.Texto is null)
                throw new ValidacionException($"Falta el texto nuevo del tramo «{id}».", Campo);
            var texto = cambio.Texto.Replace("\r\n", "\n", StringComparison.Ordinal);
            if (!SePuedeEscribir(texto))
                throw new ValidacionException(
                    $"El texto nuevo del tramo «{id}» lleva caracteres que no se pueden escribir en un documento.", Campo);
            if (!textos.TryAdd(cambio.Tramo, texto))
                throw new ValidacionException($"El tramo «{id}» está repetido en los cambios.", Campo);
        }
        return textos;
    }

    /// <summary>
    /// Lo que se escribe en cada tramo cambiado: el texto nuevo, que es el del núcleo, con los espacios de los bordes
    /// del tramo (<see cref="ReglasTramo.ConBordes"/>). Para no pegar palabras al vaciar un tramo hace falta saber qué
    /// queda a cada lado en el párrafo: a la izquierda ya está decidido; a la derecha, lo que se vaya a vaciar no cuenta.
    /// Los tramos ocultos no cuentan como vecinos: no se ven, así que no separan nada.
    /// </summary>
    private static Dictionary<string, string> ConBordes(List<GrupoRuns> grupos, Dictionary<string, string> nuevos)
    {
        var parrafos = grupos.Select(g => g.Runs[0].Ancestors<Paragraph>().FirstOrDefault()).ToList();
        var finales = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < grupos.Count; i++)
        {
            if (!nuevos.TryGetValue(grupos[i].Id, out var nuevo)) continue;
            var izquierda = "";
            for (var j = i - 1; j >= 0 && parrafos[j] == parrafos[i] && izquierda.Length == 0; j--)
            {
                if (grupos[j].Oculto is null) izquierda = finales.TryGetValue(grupos[j].Id, out var final) ? final : grupos[j].Texto;
            }
            var derecha = "";
            for (var j = i + 1; j < grupos.Count && parrafos[j] == parrafos[i] && derecha.Length == 0; j++)
            {
                if (grupos[j].Oculto is null)
                    derecha = nuevos.TryGetValue(grupos[j].Id, out var suyo) ? ReglasTramo.ConBordes(Partir(grupos[j]), suyo, "", "") : grupos[j].Texto;
            }
            finales[grupos[i].Id] = ReglasTramo.ConBordes(Partir(grupos[i]), nuevo, izquierda, derecha);
        }
        return finales;

        static Tramo Partir(GrupoRuns grupo) => Tramo.Partir(grupo.Id, grupo.Texto, grupo.Fijo);
    }

    /// <summary>El id que llegó, recortado y solo con letras, cifras y puntos, para poder citarlo en el mensaje.</summary>
    private static string Citable(string? id) =>
        new((id ?? "").Where(c => char.IsAsciiLetterOrDigit(c) || c == '.').Take(20).ToArray());

    /// <summary>Lo que admite el XML: sin controles (salvo tabulador y salto de línea) y sin medios pares de UTF-16.</summary>
    private static bool SePuedeEscribir(string texto)
    {
        for (var i = 0; i < texto.Length; i++)
        {
            var c = texto[i];
            if (char.IsHighSurrogate(c) && i + 1 < texto.Length && char.IsLowSurrogate(texto[i + 1]))
            {
                i++;
                continue;
            }
            if (char.IsSurrogate(c) || c is '\uFFFE' or '\uFFFF' || (char.IsControl(c) && c is not ('\t' or '\n')))
                return false;
        }
        return true;
    }

    private static void Escribir(GrupoRuns grupo, string texto)
    {
        foreach (var run in grupo.Runs)
            foreach (var hijo in run.ChildElements.Where(RecorridoDocx.EsContenidoDeTexto).ToList())
                hijo.Remove();

        var primero = grupo.Runs[0];
        var lineas = texto.Split('\n');
        for (var i = 0; i < lineas.Length; i++)
        {
            if (i > 0) primero.AppendChild(new Break());
            var trozos = lineas[i].Split('\t');
            for (var j = 0; j < trozos.Length; j++)
            {
                if (j > 0) primero.AppendChild(new TabChar());
                if (trozos[j].Length > 0)
                    primero.AppendChild(new Text(trozos[j]) { Space = SpaceProcessingModeValues.Preserve });
            }
        }
    }
}
