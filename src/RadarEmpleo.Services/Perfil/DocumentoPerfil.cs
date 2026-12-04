using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Perfil;

/// <summary>Una línea del perfil con el salto que la cierra: «\r\n», «\n», «\r» o «» si es la última.</summary>
public sealed record LineaPerfil(string Texto, string Terminador);

/// <summary>
/// Dónde está una sección «## » en <see cref="DocumentoPerfil.Lineas"/>. Su cuerpo va de
/// <paramref name="LineaTitulo"/> + 1 hasta <paramref name="Fin"/> (sin incluir). El núcleo es la parte
/// del cuerpo de la primera a la última línea no vacía (<c>null</c> las dos si la sección está vacía).
/// </summary>
public sealed record TramoSeccion(string Titulo, int LineaTitulo, int Fin, int? PrimeraLlena, int? UltimaLlena);

/// <summary>
/// El texto de <c>perfil-busqueda.md</c> partido en líneas para poder cambiar una sección sin tocar
/// nada más (función pura). Parte las líneas y reconoce las secciones igual que
/// <see cref="AnalizadorPerfil"/> (con <see cref="SintaxisPerfil"/>) y guarda la marca BOM y el salto
/// de cada línea, así <see cref="Recomponer"/> devuelve el texto exacto que se leyó.
/// </summary>
public sealed partial class DocumentoPerfil
{
    /// <summary>Lo más largo que puede ser el cuerpo de una sección, en caracteres.</summary>
    public const int MaximoCaracteresSeccion = 20_000;

    private DocumentoPerfil(string bom, IReadOnlyList<LineaPerfil> lineas)
    {
        Bom = bom;
        Lineas = lineas;
        Secciones = CalcularSecciones(lineas);
    }

    /// <summary>Las marcas BOM del principio del archivo (o «»), que no forman parte de la primera línea.</summary>
    public string Bom { get; }

    public IReadOnlyList<LineaPerfil> Lineas { get; }

    /// <summary>Las secciones «## » en el orden del archivo (los títulos se pueden repetir).</summary>
    public IReadOnlyList<TramoSeccion> Secciones { get; }

    /// <summary>Parte el texto en líneas con su salto. Cualquier texto vale (también el vacío).</summary>
    public static DocumentoPerfil Partir(string texto)
    {
        var sinBom = texto.TrimStart(SintaxisPerfil.Bom);
        var lineas = new List<LineaPerfil>();
        var desde = 0;
        foreach (var salto in SintaxisPerfil.SaltoDeLinea().EnumerateMatches(sinBom))
        {
            lineas.Add(new LineaPerfil(sinBom[desde..salto.Index], sinBom.Substring(salto.Index, salto.Length)));
            desde = salto.Index + salto.Length;
        }
        lineas.Add(new LineaPerfil(sinBom[desde..], ""));
        return new DocumentoPerfil(texto[..(texto.Length - sinBom.Length)], lineas);
    }

    /// <summary>El texto completo, con su BOM y sus saltos tal cual.</summary>
    public string Recomponer()
    {
        var texto = new StringBuilder(Bom);
        foreach (var linea in Lineas) texto.Append(linea.Texto).Append(linea.Terminador);
        return texto.ToString();
    }

    /// <summary>
    /// El núcleo de la sección con sus líneas unidas por «\n»: lo mismo que da
    /// <see cref="AnalizadorPerfil"/> como <c>Markdown</c> de esa sección.
    /// </summary>
    public string Nucleo(int indice) => string.Join("\n", LineasNucleo(Secciones[indice]));

    /// <summary>
    /// Cambia el núcleo de la sección <paramref name="indice"/> por <paramref name="markdown"/> (sin sus
    /// líneas vacías del principio y del final). El título, las líneas vacías que rodean el núcleo y el
    /// resto del archivo no se tocan. Las líneas nuevas llevan el salto de la línea del título, salvo la última,
    /// que se queda con el que había tras el núcleo (o tras el título si estaba vacía), así lo de después no
    /// cambia. Con el mismo contenido devuelve este documento.
    /// </summary>
    /// <param name="titulo">Título que se espera en esa sección (si no coincide, el perfil ha cambiado).</param>
    /// <exception cref="ValidacionException">Si el markdown no vale (ver <see cref="ValidarSeccion"/>).</exception>
    /// <exception cref="ReglaNegocioException">Si no hay sección con ese índice y ese título.</exception>
    public DocumentoPerfil ReemplazarSeccion(int indice, string titulo, string markdown)
    {
        if (indice < 0 || indice >= Secciones.Count || Secciones[indice].Titulo != titulo)
            throw new ReglaNegocioException("Esa sección ya no está en el perfil; se está leyendo de nuevo.");
        ValidarSeccion(markdown);

        var tramo = Secciones[indice];
        var nuevas = QuitarVaciasDeLosExtremos(SintaxisPerfil.SaltoDeLinea().Split(markdown));
        if (nuevas.SequenceEqual(LineasNucleo(tramo), StringComparer.Ordinal)) return this;

        var lineas = Lineas.ToList();
        var salto = SaltoParaLineasNuevas(tramo);
        int posicion;
        string saltoUltima;
        if (tramo.PrimeraLlena is int primera && tramo.UltimaLlena is int ultima)
        {
            saltoUltima = lineas[ultima].Terminador;
            lineas.RemoveRange(primera, ultima - primera + 1);
            posicion = primera;
        }
        else
        {
            var lineaTitulo = lineas[tramo.LineaTitulo];
            saltoUltima = lineaTitulo.Terminador;
            lineas[tramo.LineaTitulo] = lineaTitulo with { Terminador = salto };
            posicion = tramo.LineaTitulo + 1;
        }
        lineas.InsertRange(posicion, nuevas.Select((texto, i) =>
            new LineaPerfil(texto, i == nuevas.Count - 1 ? saltoUltima : salto)));

        // Se vuelve a partir por si al vaciar el núcleo un «\r» suelto queda delante de un «\n» y se juntan en un CRLF.
        return Partir(new DocumentoPerfil(Bom, lineas).Recomponer());
    }

    /// <summary>
    /// Comprueba el cuerpo de una sección: sin líneas que el perfil lea como «# » o «## » (tampoco con hasta tres espacios
    /// delante, que en Markdown siguen siendo títulos), sin rayas «===» o «---» justo debajo de una línea con texto (en
    /// Markdown la convierten en título; con una línea en blanco antes, «---» es un separador y vale), sin caracteres de
    /// control ni invisibles (el tabulador sí vale) y con <see cref="MaximoCaracteresSeccion"/> como mucho.
    /// </summary>
    /// <exception cref="ValidacionException">Con el campo <c>markdown</c>.</exception>
    public static void ValidarSeccion(string markdown)
    {
        if (markdown.Length > MaximoCaracteresSeccion) throw new ValidacionException(MensajeDemasiadoLarga, "markdown");

        var lineas = SintaxisPerfil.SaltoDeLinea().Split(markdown);
        for (var n = 0; n < lineas.Length; n++)
        {
            var linea = lineas[n];
            if (SintaxisPerfil.TituloSeccion().IsMatch(linea) || SintaxisPerfil.TituloPrincipal().IsMatch(linea)
                || TituloConSangria().IsMatch(linea))
                throw new ValidacionException(
                    $"{LaLinea(n, linea)} empieza como un título de sección: una línea dentro de la sección no puede empezar así. Quita los signos del principio.",
                    "markdown");
            if (n > 0 && RayaDeTitulo().IsMatch(linea) && !SintaxisPerfil.EsVacia(lineas[n - 1]))
                throw new ValidacionException(
                    $"{LaLinea(n, linea)} es una raya justo debajo de un texto, y eso convierte ese texto en un título. Deja una línea en blanco antes de la raya.",
                    "markdown");

            // Por runas (y no con EnumerateRunes, que cambia un medio par suplente por U+FFFD sin avisar).
            var resto = linea.AsSpan();
            Rune? anterior = null;
            while (!resto.IsEmpty)
            {
                if (Rune.DecodeFromUtf16(resto, out var runa, out var usados) != OperationStatus.Done)
                    throw CaracterInvisible(n, linea);
                resto = resto[usados..];
                if (EsInvisible(runa) && !(runa.Value == UnidorEmojis && EsEmoji(anterior) && EsEmoji(Primera(resto))))
                    throw CaracterInvisible(n, linea);
                if (runa.Value != SelectorEmoji) anterior = runa; // en «❤ + U+FE0F + U+200D + 🔥» cuenta el ❤
            }
        }
    }

    /// <summary>El mensaje de una sección de más de <see cref="MaximoCaracteresSeccion"/> (también lo usa el DTO).</summary>
    public const string MensajeDemasiadoLarga = "La sección no puede pasar de 20.000 caracteres.";

    /// <summary>«#» o «##» con uno a tres espacios delante: en Markdown sigue siendo un título (con cuatro, es código).</summary>
    [GeneratedRegex(@"^ {1,3}##?(?!#)")]
    private static partial Regex TituloConSangria();

    /// <summary>Una raya de «=» o «-» (hasta tres espacios delante): debajo de una línea con texto la hace título.</summary>
    [GeneratedRegex(@"^ {0,3}(=+|-+)[ \t]*$")]
    internal static partial Regex RayaDeTitulo();

    /// <summary>U+200D, que une dos emojis en uno (mujer + U+200D + ordenador); solo vale entre dos emojis.</summary>
    private const int UnidorEmojis = 0x200D;

    /// <summary>U+FE0F, que pide dibujar como emoji el carácter de antes; no cuenta como vecino del unidor.</summary>
    private const int SelectorEmoji = 0xFE0F;

    /// <summary>Cuántos caracteres del principio de la línea se enseñan para encontrarla.</summary>
    private const int CaracteresPrincipioLinea = 30;

    private static ValidacionException CaracterInvisible(int n, string linea) => new(
        $"{LaLinea(n, linea)} tiene un carácter invisible, de los que se cuelan al copiar de una web o un PDF. Borra esa línea y escríbela a mano.",
        "markdown");

    /// <summary>
    /// «La línea N («…»)»: el número y, para reconocerla aunque haya otras iguales cerca, sus primeros 30 caracteres sin
    /// los invisibles (ni medios pares suplentes) ni los espacios y tabuladores de los extremos, con «…» si sigue. Si no
    /// queda nada que enseñar, solo «La línea N». El front (<c>validar-seccion.ts</c>) lo calcula igual.
    /// </summary>
    private static string LaLinea(int n, string linea)
    {
        var visibles = new StringBuilder();
        var resto = linea.AsSpan();
        while (!resto.IsEmpty)
        {
            var valida = Rune.DecodeFromUtf16(resto, out var runa, out var usados) == OperationStatus.Done;
            if (valida && !EsInvisible(runa)) visibles.Append(runa.ToString());
            resto = resto[usados..];
        }
        var texto = visibles.ToString().Trim(' ', '\t');
        if (texto.Length == 0) return $"La línea {n + 1}";

        var runas = texto.EnumerateRunes().ToList();
        var principio = runas.Count > CaracteresPrincipioLinea
            ? string.Concat(runas.Take(CaracteresPrincipioLinea)) + "…"
            : texto;
        return $"La línea {n + 1} («{principio}»)";
    }

    /// <summary>
    /// Control (salvo el tabulador), formato invisible (también las «etiquetas» U+E0000–E007F, texto oculto
    /// para un modelo), separadores U+2028/U+2029 y los rellenos que se ven en blanco (U+115F, U+2800, U+3164).
    /// </summary>
    private static bool EsInvisible(Rune runa) =>
        runa.Value != '\t' && (Rune.IsControl(runa) || runa.Value is 0x115F or 0x2800 or 0x3164
            || Rune.GetUnicodeCategory(runa) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);

    /// <summary>Fuera del plano básico o símbolo (So): lo que puede ir a cada lado de un <see cref="UnidorEmojis"/>.</summary>
    private static bool EsEmoji(Rune? runa) =>
        runa is { } r && (r.Value > 0xFFFF || Rune.GetUnicodeCategory(r) == UnicodeCategory.OtherSymbol);

    private static Rune? Primera(ReadOnlySpan<char> texto) =>
        Rune.DecodeFromUtf16(texto, out var runa, out _) == OperationStatus.Done ? runa : null;

    /// <summary>El salto del título; si no tiene (acaba el archivo), el primero del documento o «\n».</summary>
    private string SaltoParaLineasNuevas(TramoSeccion tramo)
    {
        var delTitulo = Lineas[tramo.LineaTitulo].Terminador;
        if (delTitulo.Length > 0) return delTitulo;
        return Lineas.Select(l => l.Terminador).FirstOrDefault(t => t.Length > 0) ?? "\n";
    }

    private IEnumerable<string> LineasNucleo(TramoSeccion tramo) =>
        tramo.PrimeraLlena is int primera && tramo.UltimaLlena is int ultima
            ? Lineas.Skip(primera).Take(ultima - primera + 1).Select(l => l.Texto)
            : [];

    private static List<string> QuitarVaciasDeLosExtremos(string[] lineas)
    {
        var desde = Array.FindIndex(lineas, l => !SintaxisPerfil.EsVacia(l));
        if (desde < 0) return [];
        var hasta = Array.FindLastIndex(lineas, l => !SintaxisPerfil.EsVacia(l));
        return lineas[desde..(hasta + 1)].ToList();
    }

    private static List<TramoSeccion> CalcularSecciones(IReadOnlyList<LineaPerfil> lineas)
    {
        var titulos = new List<(int Linea, string Titulo)>();
        for (var i = 0; i < lineas.Count; i++)
            if (SintaxisPerfil.TituloSeccion().Match(lineas[i].Texto) is { Success: true } encabezado)
                titulos.Add((i, encabezado.Groups[1].Value.Trim()));

        var secciones = new List<TramoSeccion>(titulos.Count);
        for (var s = 0; s < titulos.Count; s++)
        {
            var (lineaTitulo, titulo) = titulos[s];
            var fin = s + 1 < titulos.Count ? titulos[s + 1].Linea : lineas.Count;
            int? primera = null, ultima = null;
            for (var i = lineaTitulo + 1; i < fin; i++)
            {
                if (SintaxisPerfil.EsVacia(lineas[i].Texto)) continue;
                primera ??= i;
                ultima = i;
            }
            secciones.Add(new TramoSeccion(titulo, lineaTitulo, fin, primera, ultima));
        }
        return secciones;
    }
}
