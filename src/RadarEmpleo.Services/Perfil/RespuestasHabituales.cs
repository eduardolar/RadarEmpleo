using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;

namespace RadarEmpleo.Services.Perfil;

/// <summary>
/// La sección «## Respuestas habituales de formularios» del perfil (F10, apartado 3.4): una lista
/// <c>- **Pregunta**: respuesta</c> que Eduardo copia en los formularios de los portales (función pura).
/// </summary>
public static partial class RespuestasHabituales
{
    public const string Titulo = "Respuestas habituales de formularios";
    public const int MaximoRespuestas = 40;
    public const int MaximoPregunta = 200;
    public const int MaximoRespuesta = 1000;

    public const string MensajeDemasiadas = "Como mucho puedes guardar 40 respuestas habituales.";
    public const string MensajeDemasiadoTexto =
        "Las respuestas habituales ocupan demasiado: como mucho 20.000 caracteres entre todas. Acorta alguna.";
    public const string MensajeOtrasLineas =
        "La sección «Respuestas habituales de formularios» tiene líneas que no son «- **Pregunta**: respuesta». Edítala como texto.";

    public const string MensajeMasDeLasQueCaben =
        "La sección «Respuestas habituales de formularios» tiene más de 40 respuestas: se ven las 40 primeras. Edítala como texto.";

    /// <summary>«- **Pregunta**: respuesta» o «- **Pregunta:** respuesta» (la pregunta sin asteriscos).</summary>
    [GeneratedRegex(@"^ {0,3}[-*+][ \t]+\*\*(?<p>[^*]+?)(?::\*\*|\*\*[ \t]*:)[ \t]*(?<r>.*?)[ \t]*$")]
    private static partial Regex Entrada();

    /// <summary>
    /// Las respuestas del perfil analizado, con el índice de su sección (la primera con ese título). Como mucho
    /// <see cref="MaximoRespuestas"/>: con más, solo esas y la sección se edita como texto (guardar la lista perdería el resto).
    /// </summary>
    public static RespuestasHabitualesDto Leer(IReadOnlyList<SeccionPerfilDto> secciones)
    {
        var indice = -1;
        for (var i = 0; i < secciones.Count; i++)
            if (EsLaSeccion(secciones[i].Titulo)) { indice = i; break; }
        if (indice < 0) return new RespuestasHabitualesDto(null, [], null);

        var respuestas = new List<RespuestaHabitualDto>();
        var otras = false;
        foreach (var linea in SintaxisPerfil.SaltoDeLinea().Split(secciones[indice].Markdown))
        {
            if (SintaxisPerfil.EsVacia(linea)) continue;
            // Sin respuesta no se podría volver a guardar (Escribir la pide): cuenta como texto que no es una respuesta.
            if (Entrada().Match(linea) is { Success: true } m && m.Groups["r"].Length > 0)
            {
                if (respuestas.Count == MaximoRespuestas) return new RespuestasHabitualesDto(indice, respuestas, MensajeMasDeLasQueCaben);
                respuestas.Add(new RespuestaHabitualDto(m.Groups["p"].Value.Trim(), m.Groups["r"].Value));
            }
            else otras = true;
        }
        return new RespuestasHabitualesDto(indice, respuestas, otras ? MensajeOtrasLineas : null);
    }

    /// <summary>Comprueba las respuestas y las escribe como cuerpo de la sección (una por línea, unidas por «\n»).</summary>
    /// <exception cref="ValidacionException">Con el campo <c>respuestas</c> o <c>respuestas[i].pregunta|respuesta</c>.</exception>
    public static string Escribir(IReadOnlyList<RespuestaHabitualDto> respuestas)
    {
        if (respuestas.Count > MaximoRespuestas) throw new ValidacionException(MensajeDemasiadas, "respuestas");
        var vistas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var lineas = new List<string>(respuestas.Count);
        for (var i = 0; i < respuestas.Count; i++)
        {
            var pregunta = (respuestas[i]?.Pregunta ?? "").Trim().TrimEnd(':').TrimEnd();
            var respuesta = (respuestas[i]?.Respuesta ?? "").Trim();
            var n = i + 1;
            Comprobar(pregunta, MaximoPregunta, $"respuestas[{i}].pregunta", $"La pregunta {n}");
            Comprobar(respuesta, MaximoRespuesta, $"respuestas[{i}].respuesta", $"La respuesta {n}");
            if (pregunta.Contains('*'))
                throw new ValidacionException($"La pregunta {n} no puede llevar asteriscos.", $"respuestas[{i}].pregunta");
            // «**Pregunta\**» escaparía el asterisco de cierre y la negrita no se cerraría.
            if (pregunta.EndsWith('\\'))
                throw new ValidacionException($"La pregunta {n} no puede acabar en una barra invertida («\\»).", $"respuestas[{i}].pregunta");
            if (!vistas.Add(pregunta))
                throw new ValidacionException($"La pregunta {n} está repetida.", $"respuestas[{i}].pregunta");
            lineas.Add($"- **{pregunta}**: {respuesta}");
        }
        var markdown = string.Join("\n", lineas);
        // El mismo tope que una sección editada como texto (DocumentoPerfil.MaximoCaracteresSeccion).
        if (markdown.Length > DocumentoPerfil.MaximoCaracteresSeccion)
            throw new ValidacionException(MensajeDemasiadoTexto, "respuestas");
        return markdown;
    }

    /// <summary>
    /// Pone <paramref name="markdown"/> como cuerpo de la sección. Si no existe, la añade al final sin tocar nada de lo
    /// que ya había (el texto nuevo empieza por el anterior entero); sin respuestas y sin sección, no cambia nada.
    /// </summary>
    /// <exception cref="ValidacionException">Si la sección tiene líneas que no son respuestas (se perderían).</exception>
    public static DocumentoPerfil Poner(DocumentoPerfil documento, string markdown)
    {
        var indice = -1;
        for (var i = 0; i < documento.Secciones.Count; i++)
            if (EsLaSeccion(documento.Secciones[i].Titulo)) { indice = i; break; }

        if (indice >= 0)
        {
            if (Leer([new SeccionPerfilDto(Titulo, documento.Nucleo(indice))]).MotivoSoloTexto is { } motivo)
                throw new ValidacionException(motivo, "respuestas");
            return documento.ReemplazarSeccion(indice, documento.Secciones[indice].Titulo, markdown);
        }
        if (markdown.Length == 0) return documento;
        DocumentoPerfil.ValidarSeccion(markdown);

        var lineas = documento.Lineas;
        var salto = lineas.Select(l => l.Terminador).FirstOrDefault(t => t.Length > 0) ?? "\n";
        var texto = new StringBuilder(documento.Recomponer());
        var ultima = lineas[^1].Texto;
        if (ultima.Length > 0) texto.Append(salto).Append(salto);
        else if (lineas.Count >= 2 && !SintaxisPerfil.EsVacia(lineas[^2].Texto)) texto.Append(salto);
        texto.Append("## ").Append(Titulo).Append(salto).Append(salto)
            .Append(markdown.Replace("\n", salto)).Append(salto);
        return DocumentoPerfil.Partir(texto.ToString());
    }

    /// <summary>¿Es <paramref name="titulo"/> el de esta sección (sin mirar mayúsculas)?</summary>
    public static bool EsLaSeccion(string titulo) => string.Equals(titulo, Titulo, StringComparison.OrdinalIgnoreCase);

    private static void Comprobar(string texto, int maximo, string campo, string nombre)
    {
        if (texto.Length == 0) throw new ValidacionException($"{nombre} está vacía.", campo);
        if (texto.Length > maximo)
            throw new ValidacionException($"{nombre} no puede pasar de {maximo.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', '.')} caracteres.", campo);
        if (texto.Contains('\n') || texto.Contains('\r'))
            throw new ValidacionException($"{nombre} tiene que ir en una sola línea.", campo);
        if (Textos.PrimerInvisibleSalvoEmoji(texto) is not null || texto.AsSpan().IndexOfAny((char)0x2028, (char)0x2029) >= 0)
            throw new ValidacionException(
                $"{nombre} tiene un carácter invisible, de los que se cuelan al copiar de una web o un PDF. Escríbela a mano.", campo);
    }
}
