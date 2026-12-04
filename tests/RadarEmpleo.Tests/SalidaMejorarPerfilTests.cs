using System.Text.Json;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Perfil;

namespace RadarEmpleo.Tests;

/// <summary><see cref="SalidaMejorarPerfil"/>: el esquema (o vale entero o nada) y las reglas de cada propuesta (se descarta suelta).</summary>
public class SalidaMejorarPerfilTests
{
    // 1 # Perfil · 2 · 3 Intro. · 4 · 5 ## Filtros · 6 · 7 - Zona · 8 - Salario · 9 · 10 ## Notas · 11 Nota · 12 (y el último salto).
    private static readonly DocumentoPerfil Perfil = DocumentoPerfil.Partir(
        "# Perfil\n\nIntro.\n\n## Filtros\n\n- Zona: Málaga.\n- Salario: 22.000.\n\n## Notas\nNota.\n\n");

    private const string Porque = "Tres descartes por zona.";

    private static object P(string tipo, int linea, string despues = "- Nueva.", string porque = Porque) => new { tipo, linea, despues, porque };

    private static PropuestasValidadas Validar(params object[] propuestas) =>
        SalidaMejorarPerfil.Validar(JsonSerializer.SerializeToElement(new { propuestas }), Perfil);

    private static string Descarte(object propuesta) => Assert.Single(Validar(propuesta).Descartadas).Motivo;

    [Fact]
    public void Validas_EnElOrdenDelPerfilConSuAntesSuSeccionYLasAnadirEnSuOrden()
    {
        var v = Validar(P("Quitar", 8, ""), P("Anadir", 7, "- B."), P("Cambiar", 7, "- Zona: Málaga o remoto."), P("Anadir", 7, "- C."),
            P("Anadir", 5, "- Primera."), P("Cambiar", 11, "Nota nueva.", "  Por\nlas pegas\u200B.  "));

        Assert.Empty(v.Descartadas);
        Assert.Equal(
        [
            new PropuestaPerfil(1, TipoPropuestaPerfil.Anadir, 5, "Filtros", "## Filtros", "- Primera.", Porque),
            new PropuestaPerfil(2, TipoPropuestaPerfil.Cambiar, 7, "Filtros", "- Zona: Málaga.", "- Zona: Málaga o remoto.", Porque),
            new PropuestaPerfil(3, TipoPropuestaPerfil.Anadir, 7, "Filtros", "- Zona: Málaga.", "- B.", Porque),
            new PropuestaPerfil(4, TipoPropuestaPerfil.Anadir, 7, "Filtros", "- Zona: Málaga.", "- C.", Porque),
            new PropuestaPerfil(5, TipoPropuestaPerfil.Quitar, 8, "Filtros", "- Salario: 22.000.", "", Porque),
            new PropuestaPerfil(6, TipoPropuestaPerfil.Cambiar, 11, "Notas", "Nota.", "Nota nueva.", "Por las pegas.")
        ], v.Propuestas);
    }

    [Fact]
    public void SinPropuestas_EsValida()
    {
        var v = Validar();

        Assert.Empty(v.Propuestas);
        Assert.Empty(v.Descartadas);
    }

    public static TheoryData<string, int, string, string> Descartadas => new()
    {
        { "Cambiar", 13, "- x", SalidaMejorarPerfil.MotivoFuera(13, 12) },
        { "Cambiar", 1, "# Otro", SalidaMejorarPerfil.MotivoFueraDeSecciones },
        { "Cambiar", 3, "Otra intro.", SalidaMejorarPerfil.MotivoFueraDeSecciones },
        { "Anadir", 4, "- x", SalidaMejorarPerfil.MotivoFueraDeSecciones },
        { "Quitar", 5, "", SalidaMejorarPerfil.MotivoFueraDeSecciones },
        { "Cambiar", 10, "Notas", SalidaMejorarPerfil.MotivoFueraDeSecciones },
        { "Quitar", 8, "- x", SalidaMejorarPerfil.MotivoQuitarConTexto },
        { "Quitar", 8, " ", SalidaMejorarPerfil.MotivoQuitarConTexto },
        { "Cambiar", 7, "", SalidaMejorarPerfil.MotivoSinTexto },
        { "Anadir", 7, "  \t", SalidaMejorarPerfil.MotivoSinTexto },
        { "Cambiar", 7, "- Zona: Málaga.", SalidaMejorarPerfil.MotivoIgual },
        { "Cambiar", 7, "- a\n- b", SalidaMejorarPerfil.MotivoVariasLineas },
        { "Cambiar", 7, "7│ - Zona: remoto.", SalidaMejorarPerfil.MotivoConNumero },
        { "Cambiar", 7, "## Nueva sección", SalidaMejorarPerfil.MotivoTitulo },
        { "Anadir", 5, "   # Otro título", SalidaMejorarPerfil.MotivoTitulo },
        { "Cambiar", 7, "- Zona:\u200B Málaga", SalidaMejorarPerfil.MotivoInvisibles },
        { "Anadir", 7, "- Zona\u0007", SalidaMejorarPerfil.MotivoInvisibles },
        { "Anadir", 7, "- Ver <<<PERFIL", SalidaMejorarPerfil.MotivoDelimitadoresOEnlaces },
        { "Anadir", 7, "- Fin >>>", SalidaMejorarPerfil.MotivoDelimitadoresOEnlaces },
        { "Cambiar", 7, "- Más en HTTPS://ejemplo.es", SalidaMejorarPerfil.MotivoDelimitadoresOEnlaces },
        { "Anadir", 7, "- Más en ｈｔｔｐｓ：／／malo.ejemplo", SalidaMejorarPerfil.MotivoDelimitadoresOEnlaces },
        { "Anadir", 7, "- Más en ftp://malo.ejemplo", SalidaMejorarPerfil.MotivoDelimitadoresOEnlaces },
        { "Anadir", 7, "- Ver www.malo.ejemplo", SalidaMejorarPerfil.MotivoDelimitadoresOEnlaces },
        { "Anadir", 7, "- Ver [aquí](//malo.ejemplo)", SalidaMejorarPerfil.MotivoDelimitadoresOEnlaces },
        { "Anadir", 7, "- Ver <a href=x>aquí</a>", SalidaMejorarPerfil.MotivoDelimitadoresOEnlaces },
        { "Anadir", 7, "- Escribe a mailto:yo@malo.ejemplo", SalidaMejorarPerfil.MotivoDelimitadoresOEnlaces },
        { "Anadir", 7, "- javascript:alert(1)", SalidaMejorarPerfil.MotivoDelimitadoresOEnlaces },
        { "Anadir", 5, "＃＃ Nueva sección", SalidaMejorarPerfil.MotivoTitulo },
        { "Anadir", 7, "- Zona" + (char)0xE000, SalidaMejorarPerfil.MotivoInvisibles },
        { "Anadir", 7, "```", SalidaMejorarPerfil.MotivoBloque },
        { "Anadir", 7, "  ~~~ texto", SalidaMejorarPerfil.MotivoBloque },
        { "Anadir", 7, "<!-- oculto", SalidaMejorarPerfil.MotivoBloque },
        { "Anadir", 7, "   <div>", SalidaMejorarPerfil.MotivoBloque },
        { "Cambiar", 9, "---", SalidaMejorarPerfil.MotivoHaceTitulo },
        { "Anadir", 8, "===", SalidaMejorarPerfil.MotivoHaceTitulo },
    };

    [Theory]
    [MemberData(nameof(Descartadas))]
    public void UnaQueRompeUnaRegla_SeDescartaConSuMotivoYLasDemasSiguen(string tipo, int linea, string despues, string motivo)
    {
        var v = Validar(P(tipo, linea, despues), P("Anadir", 6, "- Buena."));

        Assert.Equal([new PropuestaPerfilDescartada(linea, motivo)], v.Descartadas);
        Assert.Equal("- Buena.", Assert.Single(v.Propuestas).Despues);
    }

    /// <summary>Los motivos se enseñan tal cual: sin la sintaxis del perfil ni del prompt, ni palabras técnicas.</summary>
    [Fact]
    public void LosMotivos_EstanEnLenguajeLlano()
    {
        var motivos = typeof(SalidaMejorarPerfil).GetFields()
            .Where(f => f.IsLiteral && f.Name.StartsWith("Motivo", StringComparison.Ordinal))
            .Select(f => (string)f.GetRawConstantValue()!)
            .Append(SalidaMejorarPerfil.MotivoFuera(40, 18))
            .ToList();

        Assert.Equal(15, motivos.Count);
        string[] jerga = ["<<<", ">>>", "#", "===", "---", "`", "caracteres", "control", "HTML", "bloque", "comentario", "cuerpo"];
        Assert.All(motivos, m => Assert.DoesNotContain(jerga, j => m.Contains(j, StringComparison.OrdinalIgnoreCase)));
        Assert.Equal("Habla de la línea 40, pero el perfil solo tiene 18.", SalidaMejorarPerfil.MotivoFuera(40, 18));
        Assert.Equal("El texto nuevo lleva letras o signos raros, o que no se ven.", SalidaMejorarPerfil.MotivoInvisibles);
    }

    [Fact]
    public void PorqueSoloConEspaciosOInvisibles_SeDescarta() =>
        Assert.Equal(SalidaMejorarPerfil.MotivoSinPorque, Descarte(P("Cambiar", 7, "- Zona: remoto.", " \u200B ")));

    [Fact]
    public void DosPuntosYBarrasCorrientes_NoSonEnlaces()
    {
        var v = Validar(P("Cambiar", 7, "- Zona: Málaga/remoto, C#: .NET a las 9:30 o 10/12, rrhh@www.ejemplo"),
            P("Anadir", 7, "- Inglés: B2 (no C1)."), P("Cambiar", 8, "- Salario: 24.000 € <= lo mínimo"));

        Assert.Empty(v.Descartadas);
        Assert.Equal(3, v.Propuestas.Count);
    }

    [Fact]
    public void QuitarOCambiar_LaLineaQueQuedaEntreUnTextoYUnaRaya_SeDescartaPorqueLaVolveriaTitulo()
    {
        var perfil = DocumentoPerfil.Partir("## A\n- x\n\n---\n");
        var v = SalidaMejorarPerfil.Validar(JsonSerializer.SerializeToElement(new
        {
            propuestas = new[] { P("Quitar", 3, ""), P("Cambiar", 3, "Texto"), P("Anadir", 3, "Texto"), P("Cambiar", 2, "- y") }
        }), perfil);

        Assert.Equal(Enumerable.Repeat(SalidaMejorarPerfil.MotivoHaceTitulo, 3), v.Descartadas.Select(d => d.Motivo));
        Assert.Equal("- y", Assert.Single(v.Propuestas).Despues);
    }

    [Fact]
    public void MasDeUnaCambiarOQuitarEnLaMismaLinea_ValeLaPrimeraYLaAnadirRepetidaSeDescarta()
    {
        var v = Validar(P("Cambiar", 7, ""), P("Cambiar", 7, "- Zona: A."), P("Cambiar", 7, "- Zona: B."), P("Quitar", 7, ""),
            P("Anadir", 7, "- C."), P("Anadir", 7, "- C."), P("Anadir", 8, "- C."));

        // La primera no vale, así que no ocupa la línea: la ocupa la primera que vale.
        Assert.Equal(["- Zona: A.", "- C.", "- C."], v.Propuestas.Select(p => p.Despues));
        Assert.Equal([7, 7, 8], v.Propuestas.Select(p => p.Linea));
        Assert.Equal([SalidaMejorarPerfil.MotivoSinTexto, SalidaMejorarPerfil.MotivoOtraEnLaLinea, SalidaMejorarPerfil.MotivoOtraEnLaLinea,
            SalidaMejorarPerfil.MotivoRepetida], v.Descartadas.Select(d => d.Motivo));
    }

    [Fact]
    public void Textos_DeQuinientosCaracteresUnicodeValen()
    {
        var emojis = string.Concat(Enumerable.Repeat("😀", 498));

        Assert.Single(Validar(P("Cambiar", 7, "- " + emojis, new string('p', 500))).Propuestas);
    }

    public static TheoryData<string> Estructuras => new()
    {
        "[]",
        "{}",
        """{"propuestas":null}""",
        """{"propuestas":[],"otra":1}""",
        """{"propuestas":[],"propuestas":[]}""",
        """{"Propuestas":[]}""",
        """{"propuestas":[{"tipo":"Cambiar","linea":7,"despues":"x"}]}""",
        """{"propuestas":[{"tipo":"Cambiar","linea":7,"despues":"x","porque":"p","nota":"n"}]}""",
        """{"propuestas":[{"tipo":"cambiar","linea":7,"despues":"x","porque":"p"}]}""",
        """{"propuestas":[{"tipo":"Añadir","linea":7,"despues":"x","porque":"p"}]}""",
        """{"propuestas":[{"tipo":"Cambiar","linea":0,"despues":"x","porque":"p"}]}""",
        """{"propuestas":[{"tipo":"Cambiar","linea":"7","despues":"x","porque":"p"}]}""",
        """{"propuestas":[{"tipo":"Cambiar","linea":7.5,"despues":"x","porque":"p"}]}""",
        """{"propuestas":[{"tipo":"Cambiar","linea":7,"despues":null,"porque":"p"}]}""",
        """{"propuestas":[{"tipo":"Cambiar","linea":7,"despues":"x","porque":""}]}""",
        """{"propuestas":[{"tipo":"Cambiar","linea":7,"despues":"\ud800","porque":"p"}]}""",
        """{"propuestas":[null]}""",
    };

    [Theory]
    [MemberData(nameof(Estructuras))]
    public void FueraDelEsquema_NoValeNinguna(string json)
    {
        var error = Assert.Throws<ReglaNegocioException>(() => SalidaMejorarPerfil.Validar(JsonDocument.Parse(json).RootElement, Perfil));

        Assert.Equal(MensajesEjecucion.SalidaNoValida, error.Message);
    }

    [Fact]
    public void MasDeQuinceOTextosDeMasDe500_NoValeNinguna()
    {
        Assert.Throws<ReglaNegocioException>(() => Validar(Enumerable.Range(0, 16).Select(i => P("Anadir", 7, $"- {i}")).ToArray()));
        Assert.Throws<ReglaNegocioException>(() => Validar(P("Cambiar", 7, new string('x', 501))));
        Assert.Throws<ReglaNegocioException>(() => Validar(P("Cambiar", 7, "- x", new string('x', 501))));
        Assert.Throws<ReglaNegocioException>(() => SalidaMejorarPerfil.Validar(null, Perfil));
        Assert.Equal(15, Validar(Enumerable.Range(0, 15).Select(i => P("Anadir", 7, $"- {i}")).ToArray()).Propuestas.Count);
    }
}
