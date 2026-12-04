using System.Text;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Perfil;

namespace RadarEmpleo.Tests;

/// <summary><see cref="DocumentoPerfil"/>: partir, recomponer y cambiar una sección sin tocar nada más.</summary>
public class DocumentoPerfilTests
{
    private const string Bom = "\uFEFF";

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\n")]
    [InlineData("\r")]
    public void Partir_UnSoloTipoDeSalto_LoGuardaEnCadaLinea(string salto)
    {
        var texto = $"# Perfil{salto}{salto}## Stack{salto}- C#{salto}";

        var documento = DocumentoPerfil.Partir(texto);

        Assert.Equal(
            [new("# Perfil", salto), new("", salto), new("## Stack", salto), new("- C#", salto), new LineaPerfil("", "")],
            documento.Lineas);
        Assert.Equal("", documento.Bom);
        Assert.Equal(texto, documento.Recomponer());
    }

    [Fact]
    public void Partir_SaltosMezclados_GuardaElDeCadaLinea()
    {
        const string texto = "# Perfil\r\n## A\nuno\r\rdos\n\r\n## B";

        var documento = DocumentoPerfil.Partir(texto);

        Assert.Equal(
            [new("# Perfil", "\r\n"), new("## A", "\n"), new("uno", "\r"), new("", "\r"), new("dos", "\n"),
             new("", "\r\n"), new LineaPerfil("## B", "")],
            documento.Lineas);
        Assert.Equal(texto, documento.Recomponer());
    }

    [Fact]
    public void Partir_ConBom_LoApartaDeLaPrimeraLinea()
    {
        var texto = Bom + "## Filtros\r\n- Remoto\r\n";

        var documento = DocumentoPerfil.Partir(texto);

        Assert.Equal(Bom, documento.Bom);
        Assert.Equal(new LineaPerfil("## Filtros", "\r\n"), documento.Lineas[0]);
        Assert.Equal("Filtros", Assert.Single(documento.Secciones).Titulo);
        Assert.Equal(Encoding.UTF8.GetBytes(texto), Encoding.UTF8.GetBytes(documento.Recomponer()));
    }

    [Fact]
    public void Partir_TextoVacio_UnaLineaVaciaYSinSecciones()
    {
        var documento = DocumentoPerfil.Partir("");

        Assert.Equal([new LineaPerfil("", "")], documento.Lineas);
        Assert.Empty(documento.Secciones);
        Assert.Equal("", documento.Recomponer());
    }

    [Fact]
    public void Partir_Secciones_TramosConSuNucleo()
    {
        const string texto = "# Perfil\n\n## Stack\n\n- C#\n\n### Front\n- Angular\n\n\n## Zona\nMálaga\n";

        var documento = DocumentoPerfil.Partir(texto);

        Assert.Equal(
            [new TramoSeccion("Stack", 2, 10, 4, 7), new TramoSeccion("Zona", 10, 13, 11, 11)],
            documento.Secciones);
        Assert.Equal("- C#\n\n### Front\n- Angular", documento.Nucleo(0));
        Assert.Equal("Málaga", documento.Nucleo(1));
    }

    [Fact]
    public void Partir_AlmohadillasDentroDeUnBloqueDeCodigo_CortanLaSeccionComoEnElAnalizador()
    {
        const string texto = "## Notas\n```\n## dentro\n```\n";

        var documento = DocumentoPerfil.Partir(texto);

        Assert.Equal(["Notas", "dentro"], documento.Secciones.Select(s => s.Titulo));
        Assert.Equal(["```", "```"], [documento.Nucleo(0), documento.Nucleo(1)]);
        ComprobarIgualQueElAnalizador(texto, documento);
    }

    [Fact]
    public void Partir_SeparadorDeLineaUnicode_NoEsSaltoComoEnElAnalizador()
    {
        const string texto = "## A\u2028## B\nuno\u2028dos\n";

        var documento = DocumentoPerfil.Partir(texto);

        Assert.Equal([new("## A\u2028## B", "\n"), new("uno\u2028dos", "\n"), new LineaPerfil("", "")], documento.Lineas);
        Assert.Equal("A\u2028## B", Assert.Single(documento.Secciones).Titulo);
        Assert.Equal("uno\u2028dos", documento.Nucleo(0));
        ComprobarIgualQueElAnalizador(texto, documento);
    }

    [Fact]
    public void Recomponer_TextosGenerados_DevuelveElMismoTextoYLeeLasSeccionesComoElAnalizador()
    {
        for (var semilla = 0; semilla < 3000; semilla++)
        {
            var texto = TextoAlAzar(new Random(semilla));

            var documento = DocumentoPerfil.Partir(texto);

            Assert.True(texto == documento.Recomponer(), $"Semilla {semilla}: no se recompone igual.");
            ComprobarIgualQueElAnalizador(texto, documento);
        }
    }

    [Fact]
    public void ReemplazarSeccion_TextosGenerados_SoloCambiaElNucleoDeEsaSeccion()
    {
        var probadas = 0;
        for (var semilla = 0; semilla < 3000; semilla++)
        {
            var azar = new Random(semilla);
            var texto = TextoAlAzar(azar);
            var documento = DocumentoPerfil.Partir(texto);
            if (documento.Secciones.Count == 0) continue;
            var indice = azar.Next(documento.Secciones.Count);
            var markdown = MarkdownValidoAlAzar(azar);

            var resultado = documento.ReemplazarSeccion(indice, documento.Secciones[indice].Titulo, markdown).Recomponer();

            Assert.True(Esperado(documento, indice, markdown) == resultado, $"Semilla {semilla}: el texto no es el esperado.");
            var antes = AnalizadorPerfil.Analizar(texto);
            var despues = AnalizadorPerfil.Analizar(resultado);
            Assert.Equal((antes.Titulo, antes.Introduccion), (despues.Titulo, despues.Introduccion));
            Assert.Equal(
                antes.Secciones.Select((s, i) => i == indice ? s with { Markdown = Juntar(markdown) } : s),
                despues.Secciones);
            probadas++;
        }
        Assert.True(probadas > 1000, $"Solo se han probado {probadas} textos con secciones.");
    }

    [Fact]
    public void ReemplazarSeccion_TextosGenerados_ConSuMismoContenidoDejaLosMismosBytes()
    {
        var probadas = 0;
        for (var semilla = 0; semilla < 3000; semilla++)
        {
            var texto = TextoAlAzar(new Random(semilla));
            var documento = DocumentoPerfil.Partir(texto);
            for (var i = 0; i < documento.Secciones.Count; i++)
            {
                var nucleo = documento.Nucleo(i);
                if (!EsValido(nucleo)) continue;

                var resultado = documento.ReemplazarSeccion(i, documento.Secciones[i].Titulo, nucleo);

                Assert.True(texto == resultado.Recomponer(), $"Semilla {semilla}, sección {i}: han cambiado los bytes.");
                probadas++;
            }
        }
        Assert.True(probadas > 1000, $"Solo se han probado {probadas} secciones.");
    }

    [Fact]
    public void ReemplazarSeccion_MismoContenidoConOtrosSaltosYLineasVacias_DejaLosMismosBytes()
    {
        var texto = Bom + "# Perfil\r\n\r\n## Stack\n\n- C#\r\n- SQL\n\n## Zona\r\nMálaga";
        var documento = DocumentoPerfil.Partir(texto);

        var resultado = documento.ReemplazarSeccion(0, "Stack", "\r\n\n- C#\n- SQL\r\n\r\n");

        Assert.Same(documento, resultado);
        Assert.Equal(Encoding.UTF8.GetBytes(texto), Encoding.UTF8.GetBytes(resultado.Recomponer()));
    }

    [Fact]
    public void ReemplazarSeccion_CrLf_LasLineasNuevasLlevanCrLfYLoDemasNoCambia()
    {
        var texto = Bom + "# Perfil\r\n\r\n## Stack\r\n\r\n- C#\r\n\r\n## Zona\r\nMálaga\r\n";

        var resultado = DocumentoPerfil.Partir(texto).ReemplazarSeccion(0, "Stack", "- C#\n\n### Front\n- Angular").Recomponer();

        Assert.Equal(Bom + "# Perfil\r\n\r\n## Stack\r\n\r\n- C#\r\n\r\n### Front\r\n- Angular\r\n\r\n## Zona\r\nMálaga\r\n", resultado);
    }

    [Fact]
    public void ReemplazarSeccion_SaltosMezclados_LasNuevasLlevanElDelTituloYFueraDelNucleoSeQuedanLosSuyos()
    {
        const string texto = "## Stack\r\n\n- C#\n- SQL\r\n\n## Zona\nMálaga\n";

        var resultado = DocumentoPerfil.Partir(texto).ReemplazarSeccion(0, "Stack", "uno\ndos").Recomponer();

        Assert.Equal("## Stack\r\n\nuno\r\ndos\r\n\n## Zona\nMálaga\n", resultado);
    }

    [Fact]
    public void ReemplazarSeccion_NucleoAlFinalSinSalto_SigueSinSalto()
    {
        var resultado = DocumentoPerfil.Partir("## Zona\r\nMálaga").ReemplazarSeccion(0, "Zona", "Málaga\nSevilla\n\n").Recomponer();

        Assert.Equal("## Zona\r\nMálaga\r\nSevilla", resultado);
    }

    [Fact]
    public void ReemplazarSeccion_TitulosRepetidos_SoloCambiaLaDelIndice()
    {
        const string texto = "## Notas\nuno\n## Notas\ndos\n## Notas\ntres\n";

        var resultado = DocumentoPerfil.Partir(texto).ReemplazarSeccion(1, "Notas", "otra").Recomponer();

        Assert.Equal("## Notas\nuno\n## Notas\notra\n## Notas\ntres\n", resultado);
    }

    [Fact]
    public void ReemplazarSeccion_SeccionVacia_PoneElTextoTrasElTitulo()
    {
        const string texto = "## Vacía\n\n## Llena\nalgo\n";

        var resultado = DocumentoPerfil.Partir(texto).ReemplazarSeccion(0, "Vacía", "\nnuevo\n").Recomponer();

        Assert.Equal("## Vacía\nnuevo\n\n## Llena\nalgo\n", resultado);
    }

    [Fact]
    public void ReemplazarSeccion_SeccionVaciaAlFinalSinSalto_UsaElPrimerSaltoDelArchivo()
    {
        var resultado = DocumentoPerfil.Partir("# Perfil\r\n## Vacía").ReemplazarSeccion(0, "Vacía", "uno\ndos").Recomponer();

        Assert.Equal("# Perfil\r\n## Vacía\r\nuno\r\ndos", resultado);
    }

    [Fact]
    public void ReemplazarSeccion_ArchivoSinNingunSalto_UsaLf()
    {
        var resultado = DocumentoPerfil.Partir("## Vacía").ReemplazarSeccion(0, "Vacía", "uno").Recomponer();

        Assert.Equal("## Vacía\nuno", resultado);
    }

    [Fact]
    public void ReemplazarSeccion_ConTextoVacio_QuitaElNucleoYDejaLasLineasVacias()
    {
        const string texto = "## Stack\n\n- C#\n- SQL\n\n## Zona\nMálaga\n";

        var resultado = DocumentoPerfil.Partir(texto).ReemplazarSeccion(0, "Stack", " \n\t\n").Recomponer();

        Assert.Equal("## Stack\n\n\n## Zona\nMálaga\n", resultado);
        Assert.Equal("", AnalizadorPerfil.Analizar(resultado).Secciones[0].Markdown);
    }

    [Fact]
    public void ReemplazarSeccion_TituloConRetornoDeCarroSuelto_LaUltimaLineaNuevaGuardaSuSaltoYNoSeComeLaLineaEnBlanco()
    {
        const string texto = "## A\rx\n\n## B";

        var resultado = DocumentoPerfil.Partir(texto).ReemplazarSeccion(0, "A", "y\nz");

        Assert.Equal("## A\ry\rz\n\n## B", resultado.Recomponer());
        Assert.Equal(["y\nz", ""], [resultado.Nucleo(0), resultado.Nucleo(1)]);
    }

    [Fact]
    public void ReemplazarSeccion_VaciarConRetornoDeCarroSueltoDelanteDeLf_SeJuntanEnUnCrLf()
    {
        const string texto = "## A\rx\n\n## B";

        var resultado = DocumentoPerfil.Partir(texto).ReemplazarSeccion(0, "A", "");

        Assert.Equal("## A\r\n## B", resultado.Recomponer());
        Assert.Equal([new("## A", "\r\n"), new LineaPerfil("## B", "")], resultado.Lineas);
    }

    [Fact]
    public void ReemplazarSeccion_AlmohadillasDeUnBloqueDeCodigo_CadaTramoEsSuSeccion()
    {
        const string texto = "## Notas\n```\n## dentro\n```\n";

        var resultado = DocumentoPerfil.Partir(texto).ReemplazarSeccion(1, "dentro", "```\nfin\n```").Recomponer();

        Assert.Equal("## Notas\n```\n## dentro\n```\nfin\n```\n", resultado);
    }

    [Theory]
    [InlineData(-1, "Stack")]
    [InlineData(2, "Stack")]
    [InlineData(0, "Zona")]
    [InlineData(0, "stack")]
    public void ReemplazarSeccion_IndiceOTituloQueNoEstan_ReglaDeNegocioSinCambiarNada(int indice, string titulo)
    {
        const string texto = "## Stack\n- C#\n## Zona\nMálaga\n";
        var documento = DocumentoPerfil.Partir(texto);

        var error = Assert.Throws<ReglaNegocioException>(() => documento.ReemplazarSeccion(indice, titulo, "otro"));

        Assert.Equal("Esa sección ya no está en el perfil; se está leyendo de nuevo.", error.Message);
        Assert.Equal(texto, documento.Recomponer());
    }

    private const string FinTitulo = " empieza como un título de sección: una línea dentro de la sección no puede empezar así. Quita los signos del principio.";
    private const string FinInvisible =
        " tiene un carácter invisible, de los que se cuelan al copiar de una web o un PDF. Borra esa línea y escríbela a mano.";

    /// <summary>
    /// La línea se nombra por su número y por cómo empieza, sin los espacios de delante (los mismos casos que
    /// validar-seccion.spec.ts).
    /// </summary>
    [Theory]
    [InlineData("texto\n## Otra", "## Otra", 2)]
    [InlineData("##", "##", 1)]
    [InlineData("##Pegado", "##Pegado", 1)]
    [InlineData("# Título", "# Título", 1)]
    [InlineData("uno\r\n\r\n#hashtag", "#hashtag", 3)]
    [InlineData("uno\r#", "#", 2)]
    [InlineData(" ## con espacio delante", "## con espacio delante", 1)]
    [InlineData("texto\n   ## tres espacios", "## tres espacios", 2)]
    [InlineData("  # Título con dos", "# Título con dos", 1)]
    [InlineData("## Una sección con un título muy largo de verdad", "## Una sección con un título m…", 1)]
    [InlineData("## \U0001F469 y treinta caracteres justos", "## \U0001F469 y treinta caracteres just…", 1)]
    [InlineData("## \U0001F469 y treinta caracteres just", "## \U0001F469 y treinta caracteres just", 1)]
    public void ValidarSeccion_LineaDeTitulo_PideUsarTresAlmohadillas(string markdown, string principio, int linea)
    {
        var error = Assert.Throws<ValidacionException>(() => DocumentoPerfil.ValidarSeccion(markdown));

        Assert.Equal($"La línea {linea} («{principio}»){FinTitulo}", error.Message);
        Assert.Equal("markdown", error.Campo);
    }

    [Theory]
    [InlineData("T\u00EDtulo\n===", "===", 2)]
    [InlineData("T\u00EDtulo\n---", "---", 2)]
    [InlineData("uno\r\nT\u00EDtulo\r\n   -- ", "--", 3)]
    [InlineData("- elemento\n-", "-", 2)]
    public void ValidarSeccion_RayaDebajoDeUnTexto_PideUnaLineaEnBlancoOTresAlmohadillas(string markdown, string principio, int linea)
    {
        var error = Assert.Throws<ValidacionException>(() => DocumentoPerfil.ValidarSeccion(markdown));

        Assert.Equal(
            $"La l\u00EDnea {linea} (\u00AB{principio}\u00BB) es una raya (\u00AB===\u00BB o \u00AB---\u00BB) justo debajo de un texto, y eso lo convierte en t\u00EDtulo. Deja una l\u00EDnea en blanco antes o usa \u00AB###\u00BB.",
            error.Message);
        Assert.Equal("markdown", error.Campo);
    }

    /// <summary>Lo invisible no se enseña: la línea se nombra por lo que se ve.</summary>
    [Theory]
    [InlineData("uno\n\u200Bdos", "dos", 2)]
    [InlineData("pi\u0007tido", "pitido", 1)]
    [InlineData("\uFEFFhola", "hola", 1)]
    [InlineData("uno\u2028dos", "unodos", 1)]
    [InlineData("uno\u2029dos", "unodos", 1)]
    [InlineData("a\u202Eb", "ab", 1)]
    [InlineData("a\U000E0041b", "ab", 1)]
    [InlineData("a\u3164b", "ab", 1)]
    [InlineData("a\u2800b", "ab", 1)]
    [InlineData("a\u115Fb", "ab", 1)]
    [InlineData("letra\u200Dletra", "letraletra", 1)]
    [InlineData("\u200D\U0001F4BB", "\U0001F4BB", 1)]
    [InlineData("\U0001F469\u200D", "\U0001F469", 1)]
    [InlineData("\U0001F469\u200D a", "\U0001F469 a", 1)]
    [InlineData("a\uFE0F\u200Db", "a\uFE0Fb", 1)]
    [InlineData("\u200B Remoto en toda Espa\u00F1a, con jornada intensiva", "Remoto en toda Espa\u00F1a, con jor…", 1)]
    public void ValidarSeccion_CaracterInvisibleODeControl_SeRechaza(string markdown, string principio, int linea)
    {
        var error = Assert.Throws<ValidacionException>(() => DocumentoPerfil.ValidarSeccion(markdown));

        Assert.Equal($"La línea {linea} («{principio}»){FinInvisible}", error.Message);
        Assert.Equal("markdown", error.Campo);
    }

    /// <summary>
    /// Un invisible justo en la posición 30 se quita antes de cortar: el principio lleva 30 caracteres que se ven (con el
    /// «3» de después) y no 29 (igual en validar-seccion.spec.ts).
    /// </summary>
    [Fact]
    public void ValidarSeccion_InvisibleEnLaPosicion30_SeQuitaAntesDeCortar()
    {
        var error = Assert.Throws<ValidacionException>(() =>
            DocumentoPerfil.ValidarSeccion("uno\nabcdefghijklmnopqrstuvwxyz012\u200B3456"));

        Assert.Equal($"La línea 2 («abcdefghijklmnopqrstuvwxyz0123…»){FinInvisible}", error.Message);
    }

    /// <summary>Si en la línea no queda nada que se vea, se dice su número.</summary>
    [Theory]
    [InlineData("x\n\u0085", 2)]
    [InlineData("\u200B", 1)]
    [InlineData("uno\n \t\u200B ", 2)]
    public void ValidarSeccion_LineaSoloConInvisibles_DiceSuNumero(string markdown, int linea)
    {
        var error = Assert.Throws<ValidacionException>(() => DocumentoPerfil.ValidarSeccion(markdown));

        Assert.Equal($"La línea {linea}{FinInvisible}", error.Message);
    }

    /// <summary>Aparte de la teoría porque xUnit cambia los suplentes sueltos de un <c>InlineData</c> por U+FFFD.</summary>
    [Fact]
    public void ValidarSeccion_MedioParSuplente_SeRechaza()
    {
        foreach (var (markdown, principio) in new[] { ("medio \uD83D par", "medio  par"), ("medio \uDE00 par", "medio  par"), ("al final \uD83D", "al final") })
        {
            var error = Assert.Throws<ValidacionException>(() => DocumentoPerfil.ValidarSeccion(markdown));

            Assert.Equal($"La línea 1 («{principio}»){FinInvisible}", error.Message);
        }
    }

    [Theory]
    [InlineData("### Front\n- Angular")]
    [InlineData("    ## cuatro espacios: en Markdown es código")]
    [InlineData("---\n- Separador al principio")]
    [InlineData("- Uno\n\n---\n\n- Dos")]
    [InlineData("Texto\n\n===")]
    [InlineData("| a | b |\n|---|---|\n| 1 | 2 |")]
    [InlineData("- - -")]
    [InlineData("#### Cuatro")]
    [InlineData("- C#\tcon tabulador y emoji 😀, € y ñ")]
    [InlineData("texto con espacio\u00A0duro")]
    [InlineData("programadora \U0001F469\u200D\U0001F4BB y \u2764\u200D\U0001F525")]
    [InlineData("\u2764\uFE0F\u200D\U0001F525 y \U0001F3F3\uFE0F\u200D\U0001F308")]
    [InlineData("")]
    public void ValidarSeccion_TextoNormal_Vale(string markdown)
    {
        DocumentoPerfil.ValidarSeccion(markdown);
    }

    [Fact]
    public void ValidarSeccion_Longitud_HastaVeinteMilCaracteres()
    {
        DocumentoPerfil.ValidarSeccion(new string('a', 20_000));

        var error = Assert.Throws<ValidacionException>(() => DocumentoPerfil.ValidarSeccion(new string('a', 20_001)));

        Assert.Equal("La sección no puede pasar de 20.000 caracteres.", error.Message);
        Assert.Equal("markdown", error.Campo);
    }

    [Fact]
    public void ReemplazarSeccion_MarkdownNoValido_NoCambiaElDocumento()
    {
        const string texto = "## Stack\n- C#\n";
        var documento = DocumentoPerfil.Partir(texto);

        var error = Assert.Throws<ValidacionException>(() => documento.ReemplazarSeccion(0, "Stack", "- C#\n## Nueva"));

        Assert.Equal("markdown", error.Campo);
        Assert.Equal(texto, documento.Recomponer());
    }

    /// <summary>Mismas secciones (título y markdown) que <see cref="AnalizadorPerfil"/>.</summary>
    private static void ComprobarIgualQueElAnalizador(string texto, DocumentoPerfil documento)
    {
        var analizado = AnalizadorPerfil.Analizar(texto);
        Assert.Equal(
            analizado.Secciones.Select(s => (s.Titulo, s.Markdown)),
            documento.Secciones.Select((s, i) => (s.Titulo, documento.Nucleo(i))));
    }

    /// <summary>
    /// El texto que debe quedar: lo de fuera del núcleo tal cual y las líneas nuevas con el salto del título,
    /// salvo la última, que se queda con el salto de después del núcleo (o del título si estaba vacía).
    /// </summary>
    private static string Esperado(DocumentoPerfil documento, int indice, string markdown)
    {
        var texto = documento.Recomponer();
        var tramo = documento.Secciones[indice];
        var nuevas = LineasSinVaciasEnLosExtremos(markdown);
        var lineas = documento.Lineas;
        var nucleo = tramo.PrimeraLlena is int p && tramo.UltimaLlena is int u
            ? lineas.Skip(p).Take(u - p + 1).Select(l => l.Texto) : [];
        if (nuevas.SequenceEqual(nucleo)) return texto; // con el mismo contenido no cambia nada
        var salto = lineas[tramo.LineaTitulo].Terminador is { Length: > 0 } t ? t
            : lineas.Select(l => l.Terminador).FirstOrDefault(x => x.Length > 0) ?? "\n";

        if (tramo.PrimeraLlena is int primera && tramo.UltimaLlena is int ultima)
        {
            var finUltima = Inicio(documento, ultima) + lineas[ultima].Texto.Length;
            var terminador = lineas[ultima].Terminador;
            return nuevas.Count == 0
                ? texto[..Inicio(documento, primera)] + texto[(finUltima + terminador.Length)..]
                : texto[..Inicio(documento, primera)] + string.Join(salto, nuevas) + texto[finUltima..];
        }

        if (nuevas.Count == 0) return texto;
        var finTitulo = Inicio(documento, tramo.LineaTitulo) + lineas[tramo.LineaTitulo].Texto.Length;
        return texto[..finTitulo] + salto + string.Join(salto, nuevas) + texto[finTitulo..];
    }

    private static int Inicio(DocumentoPerfil documento, int linea) =>
        documento.Bom.Length + documento.Lineas.Take(linea).Sum(l => l.Texto.Length + l.Terminador.Length);

    private static List<string> LineasSinVaciasEnLosExtremos(string markdown)
    {
        var lineas = markdown.Split(["\r\n", "\r", "\n"], StringSplitOptions.None).ToList();
        while (lineas.Count > 0 && lineas[0].Trim().Length == 0) lineas.RemoveAt(0);
        while (lineas.Count > 0 && lineas[^1].Trim().Length == 0) lineas.RemoveAt(lineas.Count - 1);
        return lineas;
    }

    private static string Juntar(string markdown) => string.Join("\n", LineasSinVaciasEnLosExtremos(markdown));

    private static bool EsValido(string markdown)
    {
        try { DocumentoPerfil.ValidarSeccion(markdown); return true; }
        catch (ValidacionException) { return false; }
    }

    private static readonly string[] Trozos =
    [
        "\r\n", "\n", "\r", "\r\n", "\n", "## ", "## ", "# ", "### ", "##", "#", "Stack", "Zona", "- C#", "á", " ", "\t",
        "```", "\u2028", "\u200B", Bom, "x #", "  ", "😀", "\u0085",
    ];

    /// <summary>Un texto inventado con saltos mezclados, títulos, BOM y caracteres raros.</summary>
    private static string TextoAlAzar(Random azar)
    {
        var texto = new StringBuilder();
        if (azar.Next(4) == 0) texto.Append(Bom);
        var trozos = azar.Next(0, 40);
        for (var i = 0; i < trozos; i++)
        {
            // Los títulos de sección, siempre a principio de línea para que haya bastantes.
            if (azar.Next(6) == 0) texto.Append(azar.Next(2) == 0 ? "\n## Sección\n" : "\r\n## Otra\r\n");
            texto.Append(Trozos[azar.Next(Trozos.Length)]);
        }
        return texto.ToString();
    }

    private static readonly string[] LineasValidas = ["- C#", "### Front", "", " ", "\t", "Málaga 😀", "texto # suelto", "```"];
    private static readonly string[] Saltos = ["\n", "\r\n", "\r"];

    /// <summary>Un cuerpo de sección válido, a veces vacío y con líneas vacías en los extremos.</summary>
    private static string MarkdownValidoAlAzar(Random azar)
    {
        var lineas = Enumerable.Range(0, azar.Next(0, 6)).Select(_ => LineasValidas[azar.Next(LineasValidas.Length)]);
        var texto = new StringBuilder();
        foreach (var linea in lineas) texto.Append(linea).Append(Saltos[azar.Next(Saltos.Length)]);
        return texto.ToString();
    }
}
