using System.Globalization;
using System.Text;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;

namespace RadarEmpleo.Services.Entrevistas;

/// <summary>Lo que pone la app (no Claude) en la guía: la ficha, la hora de la entrevista y los datos del checklist.</summary>
/// <param name="EntrevistaUtc">La fecha y hora del recordatorio de entrevista sin hacer, en UTC; null si no hay.</param>
/// <param name="EnlaceOferta">El enlace de la ficha; solo se escribe si es http o https.</param>
/// <param name="NombreCv">El nombre del archivo del CV enviado; null si no hay.</param>
public sealed record CabeceraGuia(string Empresa, string Puesto, DateTime? EntrevistaUtc, string? EnlaceOferta, string? NombreCv);

/// <summary>
/// Escribe la guía de una PrepararEntrevista (F15) en Markdown: la cabecera de la app, las secciones en orden y un checklist
/// del día. Pura. Todo lo que viene de fuera (lo de Claude y lo de la ficha) se escapa: sale como texto, nunca como HTML,
/// enlace, imagen, título, lista ni tabla, aunque Claude lo escriba así; lo que parece una dirección web o un correo va
/// como código, que no se puede pulsar.
/// </summary>
public static class GuiaMarkdown
{
    public const string AvisoSinOferta = "Sin el texto de la oferta: las preguntas técnicas salen del puesto y del análisis.";
    public const string AvisoSinCv = "Sin el CV enviado: respuestas solo con tu perfil.";
    public const string PreparalaTu = "Prepárala tú.";

    private static readonly string[] Dias = ["domingo", "lunes", "martes", "miércoles", "jueves", "viernes", "sábado"];

    private static readonly string[] Meses =
        ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];

    // Lo que tiene sentido en Markdown en cualquier sitio de una línea.
    private const string EspecialesSiempre = "\\`*_[]<>&|~";

    // Lo que solo cuenta al principio de una línea (títulos, listas, citas, reglas).
    private const string EspecialesAlEmpezar = "#+-=>";

    /// <summary>La guía entera, con saltos de línea «\n» y terminada en uno.</summary>
    public static string Escribir(GuiaEntrevistaDto guia, CabeceraGuia cabecera)
    {
        var md = new StringBuilder();
        md.Append("# Preparar la entrevista: ").Append(Escapar(cabecera.Empresa)).Append("\n\n");
        md.Append("**Puesto:** ").Append(Escapar(cabecera.Puesto)).Append("\n\n");
        if (cabecera.EntrevistaUtc is { } entrevista)
            md.Append("**Entrevista:** ").Append(Fecha(entrevista)).Append("\n\n");
        if (!guia.OfertaLeida) md.Append("> ").Append(AvisoSinOferta).Append("\n\n");
        if (!guia.ConCv) md.Append("> ").Append(AvisoSinCv).Append("\n\n");

        md.Append("## Presentación de un minuto\n\n");
        if (guia.Presentacion is { } presentacion)
            Respuesta(md, presentacion.Estado, presentacion.Texto, presentacion.Motivo, presentacion.Apoyos);
        else
            md.Append("**").Append(PreparalaTu).Append("**\n\n");

        if (guia.Preguntas.Count > 0)
        {
            md.Append("## Preguntas probables\n\n");
            for (var i = 0; i < guia.Preguntas.Count; i++)
            {
                var p = guia.Preguntas[i];
                md.Append("### ").Append(i + 1).Append(". ").Append(Escapar(p.Pregunta)).Append("\n\n");
                md.Append("*Tema: ").Append(Tema(p.Tema)).Append("*\n\n");
                Respuesta(md, p.Estado, p.Respuesta, p.Motivo, p.Apoyos);
            }
        }

        if (guia.Huecos.Count > 0)
        {
            md.Append("## Lo que te falta y cómo contarlo\n\n");
            foreach (var h in guia.Huecos)
            {
                md.Append("### ").Append(Escapar(h.Requisito)).Append("\n\n");
                if (h.CitaOferta is not null) md.Append("La oferta dice: «").Append(Escapar(h.CitaOferta)).Append("»\n\n");
                Respuesta(md, h.Estado, h.Respuesta, h.Motivo, h.Apoyos);
            }
        }

        if (guia.Tecnicas.Count > 0)
        {
            md.Append("## Preguntas técnicas para practicar\n\n");
            for (var i = 0; i < guia.Tecnicas.Count; i++)
            {
                var t = guia.Tecnicas[i];
                md.Append("### ").Append(i + 1).Append(". ").Append(Escapar(t.Pregunta)).Append("\n\n");
                md.Append("*Tema: ").Append(Escapar(t.Tema)).Append("*\n\n");
                md.Append("**Respuesta:** ").Append(Escapar(t.Respuesta)).Append("\n\n");
            }
        }

        if (guia.Ejercicios.Count > 0)
        {
            md.Append("## Ejercicios opcionales\n\n");
            for (var i = 0; i < guia.Ejercicios.Count; i++)
            {
                var e = guia.Ejercicios[i];
                md.Append("### Ejercicio ").Append(i + 1).Append("\n\n");
                md.Append(Escapar(e.Enunciado)).Append("\n\n");
                md.Append("**Pista:** ").Append(Escapar(e.Pista)).Append("\n\n");
            }
        }

        if (guia.ParaElEntrevistador.Count > 0)
        {
            md.Append("## Preguntas para el entrevistador\n\n");
            foreach (var pregunta in guia.ParaElEntrevistador) md.Append("- ").Append(Escapar(pregunta)).Append('\n');
            md.Append('\n');
        }

        md.Append("## Checklist del día\n\n");
        md.Append("- [ ] Hora: ").Append(cabecera.EntrevistaUtc is { } hora ? Fecha(hora) : "mírala en el recordatorio o en el correo").Append('\n');
        md.Append("- [ ] Oferta: ").Append(Enlace(cabecera.EnlaceOferta) ?? "sin enlace en la ficha").Append('\n');
        md.Append("- [ ] CV enviado: ").Append(cabecera.NombreCv is { } cv ? Escapar(cv) : "sin CV en la ficha").Append('\n');
        md.Append("- [ ] Repasa la presentación y las preguntas que tienes que preparar tú\n");
        return md.ToString();
    }

    /// <summary>
    /// Un texto de fuera en una sola línea de Markdown que se lee tal cual: sin caracteres que no se ven, con los espacios y
    /// saltos juntados en un espacio, lo que parece una dirección web o un correo como código y lo demás escapado.
    /// </summary>
    public static string Escapar(string? texto)
    {
        var limpio = Textos.QuitarInvisiblesSalvoEmoji(texto ?? "");
        var palabras = limpio.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var md = new StringBuilder(limpio.Length + 16);
        for (var i = 0; i < palabras.Length; i++)
        {
            if (i > 0) md.Append(' ');
            if (PareceEnlace(palabras[i])) Codigo(md, palabras[i]);
            else Escapar(md, palabras[i], i == 0);
        }
        return md.ToString();
    }

    /// <summary>¿Lo convertiría en enlace algún visor (direcciones con esquema, «www.», correos)?</summary>
    private static bool PareceEnlace(string palabra) =>
        palabra.Contains("://", StringComparison.Ordinal)
        || palabra.Contains("www.", StringComparison.OrdinalIgnoreCase)
        || (palabra.IndexOf('@') is >= 0 and var arroba && palabra.IndexOf('.', arroba) > arroba);

    /// <summary>Una palabra como código: con más acentos graves alrededor de los que lleva seguidos, y espacios si empieza o acaba en uno.</summary>
    private static void Codigo(StringBuilder md, string palabra)
    {
        var maximo = 0;
        for (int i = 0, seguidos = 0; i < palabra.Length; i++)
        {
            seguidos = palabra[i] == '`' ? seguidos + 1 : 0;
            maximo = Math.Max(maximo, seguidos);
        }
        var valla = new string('`', maximo + 1);
        var espacio = palabra.StartsWith('`') || palabra.EndsWith('`') ? " " : "";
        md.Append(valla).Append(espacio).Append(palabra).Append(espacio).Append(valla);
    }

    private static void Escapar(StringBuilder md, string palabra, bool alEmpezar)
    {
        for (var i = 0; i < palabra.Length; i++)
        {
            var c = palabra[i];
            var especial = EspecialesSiempre.Contains(c)
                           || (alEmpezar && i == 0 && EspecialesAlEmpezar.Contains(c))
                           // «1.» o «1)» al empezar es una lista numerada.
                           || (alEmpezar && c is '.' or ')' && i > 0 && palabra[..i].All(char.IsAsciiDigit));
            if (especial) md.Append('\\');
            md.Append(c);
        }
    }

    /// <summary>Una respuesta que habla de la persona: la respuesta y sus apoyos, o «Prepárala tú» con su motivo.</summary>
    private static void Respuesta(StringBuilder md, EstadoRespuestaGuia estado, string? texto, string? motivo, IReadOnlyList<ApoyoGuiaDto> apoyos)
    {
        if (estado == EstadoRespuestaGuia.PreparalaTu || texto is null)
        {
            md.Append("**").Append(PreparalaTu).Append("**");
            if (motivo is not null) md.Append(' ').Append(Escapar(motivo));
            md.Append("\n\n");
            return;
        }
        md.Append(Escapar(texto)).Append("\n\n");
        if (apoyos.Count == 0) return;
        md.Append("Sale de:\n\n");
        foreach (var apoyo in apoyos) md.Append("- ").Append(Fuente(apoyo.Fuente)).Append(": «").Append(Escapar(apoyo.Cita)).Append("»\n");
        md.Append('\n');
    }

    private static string Fuente(FuenteApoyo fuente) => fuente switch
    {
        FuenteApoyo.Cv => "tu CV",
        FuenteApoyo.Perfil => "tu perfil",
        _ => "tu carta",
    };

    private static string Tema(TemaPreguntaEntrevista tema) => tema switch
    {
        TemaPreguntaEntrevista.Trayectoria => "trayectoria",
        TemaPreguntaEntrevista.Proyecto => "proyecto",
        TemaPreguntaEntrevista.Motivacion => "motivación",
        TemaPreguntaEntrevista.Equipo => "equipo",
        TemaPreguntaEntrevista.Fortalezas => "fortalezas",
        TemaPreguntaEntrevista.Errores => "errores",
        TemaPreguntaEntrevista.Condiciones => "condiciones",
        _ => "inglés",
    };

    /// <summary>«lunes 7 de diciembre de 2026, 10:30», en hora de Madrid.</summary>
    private static string Fecha(DateTime utc)
    {
        var madrid = Fechas.UtcAMadrid(utc);
        return $"{Dias[(int)madrid.DayOfWeek]} {madrid.Day} de {Meses[madrid.Month - 1]} de {madrid.Year}, " +
               madrid.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>El enlace de la oferta como código (no se puede pulsar), solo si es http o https; si no, null.</summary>
    private static string? Enlace(string? enlace)
    {
        if (!Uri.TryCreate(enlace?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return null;
        var md = new StringBuilder();
        Codigo(md, uri.AbsoluteUri);
        return md.ToString();
    }
}
