using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Perfil;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="AplicadorPropuestasPerfil"/>: las propuestas aceptadas sobre la numeración original, sin tocar lo demás, y las
/// combinaciones que una a una valían pero juntas rompen una sección o el tamaño del perfil.
/// </summary>
public class AplicadorPropuestasPerfilTests
{
    private const string Raya =
        "es una raya («===» o «---») justo debajo de un texto, y eso lo convierte en título. Deja una línea en blanco antes o usa «###».";

    /// <summary>Una propuesta como las guarda el manejador (aquí el «antes», la sección y el porqué no cuentan).</summary>
    private static PropuestaPerfil P(int id, TipoPropuestaPerfil tipo, int linea, string despues = "") =>
        new(id, tipo, linea, "A", "antes", despues, "Porque sí.");

    private static string Aplicar(string texto, params PropuestaPerfil[] aceptadas) =>
        AplicadorPropuestasPerfil.Aplicar(DocumentoPerfil.Partir(texto), aceptadas);

    [Fact]
    public void Aplicar_SobreLaNumeracionOriginal_ConservaBomYSaltos_YAnadeTrasElTituloYTrasLaUltima()
    {
        const string perfil = "﻿# P\r\n\r\n## A\r\n- uno\r\n- dos\r\n- tres\r\n\r\n## B\r\n- cuatro";

        var nuevo = Aplicar(perfil,
            P(3, TipoPropuestaPerfil.Anadir, 4, "- uno ter"),
            P(1, TipoPropuestaPerfil.Cambiar, 4, "- UNO"),
            P(2, TipoPropuestaPerfil.Anadir, 4, "- uno bis"),
            P(4, TipoPropuestaPerfil.Quitar, 5),
            P(5, TipoPropuestaPerfil.Anadir, 5, "- en lugar de dos"),
            P(6, TipoPropuestaPerfil.Anadir, 8, "- primero de B"),
            P(7, TipoPropuestaPerfil.Anadir, 9, "- cinco"));

        Assert.Equal(
            "﻿# P\r\n\r\n## A\r\n- UNO\r\n- uno bis\r\n- uno ter\r\n- en lugar de dos\r\n- tres\r\n\r\n## B\r\n- primero de B\r\n- cuatro\r\n- cinco",
            nuevo);
    }

    [Fact]
    public void Aplicar_SinNingunaAceptada_DevuelveElMismoTexto()
    {
        const string perfil = "﻿# P\r\n## A\n- uno\r";

        Assert.Equal(perfil, Aplicar(perfil));
    }

    [Fact]
    public void Aplicar_QuitarLaUltimaLineaConSalto_NoTocaLasDemas()
    {
        Assert.Equal("## A\n- uno\n", Aplicar("## A\n- uno\n- dos\n", P(1, TipoPropuestaPerfil.Quitar, 3)));
    }

    public static TheoryData<string, PropuestaPerfil[], string> Combinaciones => new()
    {
        // Las dos líneas en blanco que separaban la raya del texto: cada una sola dejaba la otra.
        {
            "## A\nTexto\n\n\n---\n",
            [P(1, TipoPropuestaPerfil.Quitar, 3), P(2, TipoPropuestaPerfil.Quitar, 4)],
            $"Esas propuestas juntas no se pueden guardar: en la sección «A», la línea 2 («---») {Raya}"
        },
        // Dos añadidas en la misma línea: la segunda es una raya debajo de la primera.
        {
            "## A\nTexto\n\n- y\n",
            [P(1, TipoPropuestaPerfil.Anadir, 3, "Otra"), P(2, TipoPropuestaPerfil.Anadir, 3, "---")],
            $"Esas propuestas juntas no se pueden guardar: en la sección «A», la línea 4 («---») {Raya}"
        },
        // La vacía se llena y la otra vacía se quita: el texto nuevo queda encima de la raya.
        {
            "## A\nTexto\n\n\n---\n",
            [P(1, TipoPropuestaPerfil.Cambiar, 3, "Más"), P(2, TipoPropuestaPerfil.Quitar, 4)],
            $"Esas propuestas juntas no se pueden guardar: en la sección «A», la línea 3 («---») {Raya}"
        },
    };

    [Theory]
    [MemberData(nameof(Combinaciones))]
    public void Aplicar_DosQueSolasValenPeroJuntasHacenUnTitulo_Da400ConLaSeccionYLaLinea(string perfil, PropuestaPerfil[] aceptadas,
        string mensaje)
    {
        // Cada una sola sí vale.
        foreach (var una in aceptadas) Aplicar(perfil, una);

        var error = Assert.Throws<ValidacionException>(() => Aplicar(perfil, aceptadas));

        Assert.Equal(mensaje, error.Message);
        Assert.Equal("ids", error.Campo);
        Assert.Equal([1, 2], EnConflicto(error));
    }

    [Fact]
    public void Aplicar_SiJuntasRompenUnaSeccion_EnConflictoSoloLasDeEsaSeccion()
    {
        const string perfil = "## B\nUno\n\n## A\nTexto\n\n\n---\n";
        var aceptadas = new[]
        {
            P(1, TipoPropuestaPerfil.Cambiar, 2, "Dos"), P(2, TipoPropuestaPerfil.Quitar, 6), P(3, TipoPropuestaPerfil.Quitar, 7)
        };

        var error = Assert.Throws<ValidacionException>(() => Aplicar(perfil, aceptadas));

        Assert.Equal($"Esas propuestas juntas no se pueden guardar: en la sección «A», la línea 2 («---») {Raya}", error.Message);
        Assert.Equal([2, 3], EnConflicto(error));
        Assert.Equal([AplicadorPropuestasPerfil.ClaveEnConflicto], error.Extensiones!.Keys);
    }

    /// <summary>
    /// Los bordes de la sección «A»: la añadida tras su título (línea LineaTitulo + 1) y la de su última línea (Fin) son
    /// suyas; la de la última línea de «B», justo encima del título, no.
    /// </summary>
    [Fact]
    public void Aplicar_SiJuntasRompenUnaSeccion_LasDeSusBordesCuentanYLaDeLaAnteriorNo()
    {
        var perfil = "## B\nUno\n## A\n" + new string('x', 19_600);
        var tramo = DocumentoPerfil.Partir(perfil).Secciones[1];
        var aceptadas = new[]
        {
            P(1, TipoPropuestaPerfil.Anadir, tramo.LineaTitulo + 1, new string('b', 300)),
            P(2, TipoPropuestaPerfil.Anadir, tramo.Fin, new string('c', 300)),
            P(3, TipoPropuestaPerfil.Anadir, tramo.LineaTitulo, "- Dos")
        };

        var error = Assert.Throws<ValidacionException>(() => Aplicar(perfil, aceptadas));

        Assert.Equal("Esas propuestas juntas no se pueden guardar: en la sección «A», la sección no puede pasar de 20.000 caracteres.",
            error.Message);
        Assert.Equal([1, 2], EnConflicto(error));
    }

    /// <summary>Si en la sección que queda mal solo hay una, el mensaje no habla de juntarlas ni de desmarcar «alguna».</summary>
    [Fact]
    public void Aplicar_SiSoloUnaRompeSuSeccion_ElMensajeHablaDeEsaPropuesta()
    {
        var perfil = "## B\nUno\n## A\n" + new string('x', 19_600);
        var aceptadas = new[] { P(1, TipoPropuestaPerfil.Anadir, 2, "- Dos"), P(2, TipoPropuestaPerfil.Anadir, 4, new string('c', 500)) };

        var error = Assert.Throws<ValidacionException>(() => Aplicar(perfil, aceptadas));

        Assert.Equal("Esa propuesta no se puede guardar: en la sección «A», la sección no puede pasar de 20.000 caracteres.", error.Message);
        Assert.Equal([2], EnConflicto(error));
    }

    [Fact]
    public void Aplicar_SiUnaSolaPasaDelTamanoDelPerfil_ElMensajeHablaDeEsaPropuesta()
    {
        var perfil = string.Concat("ABCD".Select(s => $"## {s}\n{new string('x', 14_900)}\n"));

        var error = Assert.Throws<ValidacionException>(() => Aplicar(perfil, P(5, TipoPropuestaPerfil.Anadir, 2, new string('b', 1_000))));

        Assert.Equal(AplicadorPropuestasPerfil.MensajeDemasiadoLargoUna, error.Message);
        Assert.DoesNotContain("juntas", error.Message);
        Assert.DoesNotContain("Desmarca alguna", error.Message);
        Assert.Equal([5], EnConflicto(error));
    }

    private static List<int> EnConflicto(ValidacionException error) =>
        Assert.IsType<List<int>>(error.Extensiones![AplicadorPropuestasPerfil.ClaveEnConflicto]);

    /// <summary>
    /// Dos añadidas que solas caben: juntas, una sección de 19.600 caracteres pasa de 20.000, o cuatro secciones de 14.900
    /// (59.624 en total) pasan de 60.000.
    /// </summary>
    [Theory]
    [InlineData(1, 19_600, 300, 2, "Esas propuestas juntas no se pueden guardar: en la sección «A», la sección no puede pasar de 20.000 caracteres.")]
    [InlineData(4, 14_900, 350, 4, AplicadorPropuestasPerfil.MensajeDemasiadoLargo)]
    public void Aplicar_SiJuntasPasanDelTamanoDeLaSeccionODelPerfil_Da400(int secciones, int largo, int anadido, int lineaSegunda,
        string mensaje)
    {
        var perfil = string.Concat("ABCD"[..secciones].Select(s => $"## {s}\n{new string('x', largo)}\n"));
        var aceptadas = new[]
        {
            P(1, TipoPropuestaPerfil.Anadir, 2, new string('b', anadido)), P(2, TipoPropuestaPerfil.Anadir, lineaSegunda, new string('c', anadido))
        };
        foreach (var una in aceptadas) Assert.True(Aplicar(perfil, una).Length <= EscritorPerfil.MaximoCaracteres);

        var error = Assert.Throws<ValidacionException>(() => Aplicar(perfil, aceptadas));

        Assert.Equal(mensaje, error.Message);
        Assert.Equal("ids", error.Campo);
        Assert.Equal([1, 2], EnConflicto(error));
    }
}
