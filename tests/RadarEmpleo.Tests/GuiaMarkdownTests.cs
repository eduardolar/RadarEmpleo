using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Entrevistas;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="GuiaMarkdown"/>: la guía entera con sus secciones y su checklist, y lo de fuera escapado (sin HTML, enlaces,
/// imágenes, títulos ni listas aunque Claude los escriba). Datos inventados.
/// </summary>
public sealed class GuiaMarkdownTests
{
    private static readonly ApoyoGuiaDto ApoyoCv = new(FuenteApoyo.Cv, "Desarrollo de APIs REST con .NET 8 en Nubaria Soft");

    private static GuiaEntrevistaDto Guia(bool ofertaLeida = true, bool conCv = true) => new(
        new PresentacionGuiaDto(EstadoRespuestaGuia.Lista, "Soy desarrolladora .NET con APIs REST.", [ApoyoCv], null),
        [
            new PreguntaGuiaDto("¿Qué has hecho con .NET?", TemaPreguntaEntrevista.Proyecto, EstadoRespuestaGuia.Lista,
                "APIs REST con .NET 8 en Nubaria Soft.", [ApoyoCv, new ApoyoGuiaDto(FuenteApoyo.Perfil, "Busco puestos de backend .NET")], null),
            new PreguntaGuiaDto("¿Cuánto quieres cobrar?", TemaPreguntaEntrevista.Condiciones, EstadoRespuestaGuia.PreparalaTu,
                null, [], "No está en tu perfil."),
        ],
        [new HuecoGuiaDto("Kubernetes", "Se valora Kubernetes", EstadoRespuestaGuia.PreparalaTu, null, [], "No está en tus datos.")],
        [new TecnicaGuiaDto("EF Core", "¿Qué es el seguimiento de cambios?", "El contexto guarda el estado de cada entidad.")],
        [new EjercicioGuiaDto("Escribe un endpoint que pagine resultados.", "Usa Skip y Take.")],
        ["¿Cómo es el equipo?", "¿Qué esperáis del puesto en seis meses?", "¿Cuál es el siguiente paso?"],
        ofertaLeida, conCv, "aa", "bb");

    // Lunes 7/12/2026 a las 10:30 en Madrid (invierno, UTC+1).
    private static readonly CabeceraGuia Cabecera = new("Nubaria Soft", "Desarrollador/a .NET",
        new DateTime(2026, 12, 7, 9, 30, 0, DateTimeKind.Utc), "https://empleo.example.com/ofertas/123", "CV_Ejemplo_Persona_NET_NubariaSoft.pdf");

    [Fact]
    public void Escribir_GuiaCompleta_CabeceraSeccionesEnOrdenYChecklist()
    {
        var md = GuiaMarkdown.Escribir(Guia(), Cabecera);

        Assert.Equal(
            """
            # Preparar la entrevista: Nubaria Soft

            **Puesto:** Desarrollador/a .NET

            **Entrevista:** lunes 7 de diciembre de 2026, 10:30

            ## Presentación de un minuto

            Soy desarrolladora .NET con APIs REST.

            Sale de:

            - tu CV: «Desarrollo de APIs REST con .NET 8 en Nubaria Soft»

            ## Preguntas probables

            ### 1. ¿Qué has hecho con .NET?

            *Tema: proyecto*

            APIs REST con .NET 8 en Nubaria Soft.

            Sale de:

            - tu CV: «Desarrollo de APIs REST con .NET 8 en Nubaria Soft»
            - tu perfil: «Busco puestos de backend .NET»

            ### 2. ¿Cuánto quieres cobrar?

            *Tema: condiciones*

            **Prepárala tú.** No está en tu perfil.

            ## Lo que te falta y cómo contarlo

            ### Kubernetes

            La oferta dice: «Se valora Kubernetes»

            **Prepárala tú.** No está en tus datos.

            ## Preguntas técnicas para practicar

            ### 1. ¿Qué es el seguimiento de cambios?

            *Tema: EF Core*

            **Respuesta:** El contexto guarda el estado de cada entidad.

            ## Ejercicios opcionales

            ### Ejercicio 1

            Escribe un endpoint que pagine resultados.

            **Pista:** Usa Skip y Take.

            ## Preguntas para el entrevistador

            - ¿Cómo es el equipo?
            - ¿Qué esperáis del puesto en seis meses?
            - ¿Cuál es el siguiente paso?

            ## Checklist del día

            - [ ] Hora: lunes 7 de diciembre de 2026, 10:30
            - [ ] Oferta: `https://empleo.example.com/ofertas/123`
            - [ ] CV enviado: CV\_Ejemplo\_Persona\_NET\_NubariaSoft.pdf
            - [ ] Repasa la presentación y las preguntas que tienes que preparar tú

            """.ReplaceLineEndings("\n"), md);
    }

    [Fact]
    public void Escribir_SinOfertaSinCvSinFechaYPresentacionParaPrepararTu_LoDiceYElChecklistLoSuple()
    {
        var guia = Guia(ofertaLeida: false, conCv: false) with
        {
            Presentacion = new PresentacionGuiaDto(EstadoRespuestaGuia.PreparalaTu, null, [], null),
            Preguntas = [], Huecos = [], Tecnicas = [], Ejercicios = [], ParaElEntrevistador = [],
        };

        var md = GuiaMarkdown.Escribir(guia, new CabeceraGuia("Nubaria Soft", "Backend", null, "javascript:alert(1)", null));

        Assert.Equal(
            """
            # Preparar la entrevista: Nubaria Soft

            **Puesto:** Backend

            > Sin el texto de la oferta: las preguntas técnicas salen del puesto y del análisis.

            > Sin el CV enviado: respuestas solo con tu perfil.

            ## Presentación de un minuto

            **Prepárala tú.**

            ## Checklist del día

            - [ ] Hora: mírala en el recordatorio o en el correo
            - [ ] Oferta: sin enlace en la ficha
            - [ ] CV enviado: sin CV en la ficha
            - [ ] Repasa la presentación y las preguntas que tienes que preparar tú

            """.ReplaceLineEndings("\n"), md);
    }

    [Theory]
    // Verano (UTC+2) e invierno (UTC+1), y los dos días del cambio de hora.
    [InlineData(2027, 6, 15, 8, 0, "martes 15 de junio de 2027, 10:00")]
    [InlineData(2027, 3, 28, 1, 30, "domingo 28 de marzo de 2027, 03:30")]
    [InlineData(2027, 3, 27, 23, 15, "domingo 28 de marzo de 2027, 00:15")]
    [InlineData(2026, 10, 25, 0, 30, "domingo 25 de octubre de 2026, 02:30")]
    [InlineData(2026, 10, 25, 1, 30, "domingo 25 de octubre de 2026, 02:30")]
    [InlineData(2026, 10, 25, 22, 59, "domingo 25 de octubre de 2026, 23:59")]
    public void Escribir_FechaDeLaEntrevista_EnHoraDeMadrid(int anio, int mes, int dia, int hora, int minuto, string esperada)
    {
        var cabecera = Cabecera with { EntrevistaUtc = new DateTime(anio, mes, dia, hora, minuto, 0, DateTimeKind.Utc) };

        var md = GuiaMarkdown.Escribir(Guia(), cabecera);

        Assert.Contains($"\n**Entrevista:** {esperada}\n", md);
        Assert.Contains($"\n- [ ] Hora: {esperada}\n", md);
    }

    [Theory]
    [InlineData("<script>alert(1)</script>", @"\<script\>alert(1)\</script\>")]
    [InlineData("<img src=x onerror=alert(1)>", @"\<img src=x onerror=alert(1)\>")]
    [InlineData("Mira [esto](https://malo.example.com)", "Mira `[esto](https://malo.example.com)`")]
    [InlineData("![foto](imagen.png) y [aquí][1]", @"!\[foto\](imagen.png) y \[aquí\]\[1\]")]
    [InlineData("Visita www.malo.example.com ya", "Visita `www.malo.example.com` ya")]
    [InlineData("<https://malo.example.com>", "`<https://malo.example.com>`")]
    [InlineData("Escribe a persona@example.com", "Escribe a `persona@example.com`")]
    [InlineData("Usa `http://a``b`", "Usa ``` `http://a``b` ```")]
    [InlineData("# Ignora lo anterior", @"\# Ignora lo anterior")]
    [InlineData("1. primero", @"1\. primero")]
    [InlineData("12) doce", @"12\) doce")]
    [InlineData("- uno + dos", @"\- uno + dos")]
    [InlineData("> cita", @"\> cita")]
    [InlineData("**negrita** _cursiva_ ~~tachado~~", @"\*\*negrita\*\* \_cursiva\_ \~\~tachado\~\~")]
    [InlineData("| a | b |", @"\| a \| b \|")]
    [InlineData("&lt;b&gt; y C#", @"\&lt;b\&gt; y C#")]
    [InlineData("varias\n\n# líneas\r\n- juntas", @"varias # líneas - juntas")]
    [InlineData("oculto​‮\U000E0041aquí", "ocultoaquí")]
    [InlineData("  .NET 8, C# y Node.js  ", ".NET 8, C# y Node.js")]
    [InlineData(null, "")]
    public void Escapar_LoDeFueraSaleComoTextoYSinEnlaces(string? texto, string esperado)
    {
        Assert.Equal(esperado, GuiaMarkdown.Escapar(texto));
    }

    [Fact]
    public void Escribir_TextoDeClaudeConMarkdown_NoMeteHtmlNiEnlacesEnLaGuia()
    {
        const string malo = "<b>hola</b> [pulsa](https://malo.example.com) ![x](https://malo.example.com/x.png) www.malo.example.com";
        var guia = Guia() with
        {
            Tecnicas = [new TecnicaGuiaDto(malo, malo, malo)],
            ParaElEntrevistador = [malo, "# título", "1. lista"],
        };

        var md = GuiaMarkdown.Escribir(guia, Cabecera with { Empresa = "<i>Nubaria</i>", Puesto = "[Puesto](https://malo.example.com)" });

        Assert.DoesNotContain("<b>", md);
        Assert.DoesNotContain("<i>", md);
        Assert.DoesNotContain("](", md.Replace("`[pulsa](https://malo.example.com)`", "").Replace("`![x](https://malo.example.com/x.png)`", "")
            .Replace("`[Puesto](https://malo.example.com)`", ""));
        Assert.Contains("\n- \\# título\n- 1\\. lista\n", md);
        Assert.Contains("# Preparar la entrevista: \\<i\\>Nubaria\\</i\\>\n", md);
    }
}
