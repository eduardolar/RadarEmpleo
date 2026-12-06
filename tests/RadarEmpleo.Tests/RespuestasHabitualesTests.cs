using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Perfil;

namespace RadarEmpleo.Tests;

/// <summary>La sección «Respuestas habituales de formularios» del perfil (F10, PR 3): leer, escribir y crearla.</summary>
public sealed class RespuestasHabitualesTests
{
    private static RespuestaHabitualDto R(string p, string r) => new(p, r);

    [Fact]
    public void Leer_SinLaSeccion_DaListaVaciaSinIndice()
    {
        var leido = RespuestasHabituales.Leer([new SeccionPerfilDto("Notas", "- **A**: b")]);
        Assert.Null(leido.Indice);
        Assert.Empty(leido.Respuestas);
        Assert.Null(leido.MotivoSoloTexto);
    }

    [Fact]
    public void Leer_ReconoceLasDosFormas_YAvisaSiHayOtrasLineas()
    {
        var leido = RespuestasHabituales.Leer([
            new SeccionPerfilDto("Notas", ""),
            new SeccionPerfilDto("Respuestas habituales de formularios", "- **Disponibilidad**: inmediata\n\n* **Carnet:** B"),
        ]);
        Assert.Equal(1, leido.Indice);
        Assert.Equal([R("Disponibilidad", "inmediata"), R("Carnet", "B")], leido.Respuestas);
        Assert.Null(leido.MotivoSoloTexto);

        var conTexto = RespuestasHabituales.Leer([new SeccionPerfilDto("Respuestas habituales de formularios", "Texto libre\n- **A**: b")]);
        Assert.Equal([R("A", "b")], conTexto.Respuestas);
        Assert.Equal(RespuestasHabituales.MensajeOtrasLineas, conTexto.MotivoSoloTexto);
    }

    [Fact]
    public void Leer_ConMasDeCuarenta_DaLasCuarentaPrimerasYPideEditarlaComoTexto()
    {
        var markdown = string.Join("\n", Enumerable.Range(1, 45).Select(i => $"- **Pregunta {i}**: respuesta {i}"));

        var leido = RespuestasHabituales.Leer([new SeccionPerfilDto(RespuestasHabituales.Titulo, markdown)]);

        Assert.Equal(RespuestasHabituales.MaximoRespuestas, leido.Respuestas.Count);
        Assert.Equal(R("Pregunta 40", "respuesta 40"), leido.Respuestas[^1]);
        Assert.Equal(RespuestasHabituales.MensajeMasDeLasQueCaben, leido.MotivoSoloTexto);
    }

    [Fact]
    public void Escribir_YLeer_DanLoMismo()
    {
        var respuestas = new[] { R("¿Cómo nos conociste?", "Por LinkedIn: una oferta."), R("Preaviso", "15 días") };
        var markdown = RespuestasHabituales.Escribir(respuestas);
        Assert.Equal("- **¿Cómo nos conociste?**: Por LinkedIn: una oferta.\n- **Preaviso**: 15 días", markdown);
        Assert.Equal(respuestas,
            RespuestasHabituales.Leer([new SeccionPerfilDto(RespuestasHabituales.Titulo, markdown)]).Respuestas);
    }

    [Theory]
    [InlineData("", "x", "respuestas[0].pregunta", "La pregunta 1 está vacía.")]
    [InlineData("P", "  ", "respuestas[0].respuesta", "La respuesta 1 está vacía.")]
    [InlineData("P", "uno\ndos", "respuestas[0].respuesta", "La respuesta 1 tiene que ir en una sola línea.")]
    [InlineData("**P**", "x", "respuestas[0].pregunta", "La pregunta 1 no puede llevar asteriscos.")]
    [InlineData("Ruta C:\\", "x", "respuestas[0].pregunta", "La pregunta 1 no puede acabar en una barra invertida («\\»).")]
    [InlineData("Barra\\:", "x", "respuestas[0].pregunta", "La pregunta 1 no puede acabar en una barra invertida («\\»).")]
    [InlineData("P​", "x", "respuestas[0].pregunta",
        "La pregunta 1 tiene un carácter invisible, de los que se cuelan al copiar de una web o un PDF. Escríbela a mano.")]
    public void Escribir_ConAlgoQueNoVale_Da400ConElCampo(string pregunta, string respuesta, string campo, string mensaje)
    {
        var error = Assert.Throws<ValidacionException>(() => RespuestasHabituales.Escribir([R(pregunta, respuesta)]));
        Assert.Equal(mensaje, error.Message);
        Assert.Equal(campo, error.Campo);
    }

    [Fact]
    public void Escribir_Limites()
    {
        RespuestasHabituales.Escribir([R(new string('p', 200), new string('r', 1000))]);
        RespuestasHabituales.Escribir(Enumerable.Range(1, 40).Select(i => R($"P{i}", "r")).ToList());

        Assert.Equal("La pregunta 1 no puede pasar de 200 caracteres.",
            Assert.Throws<ValidacionException>(() => RespuestasHabituales.Escribir([R(new string('p', 201), "r")])).Message);
        Assert.Equal("La respuesta 1 no puede pasar de 1.000 caracteres.",
            Assert.Throws<ValidacionException>(() => RespuestasHabituales.Escribir([R("p", new string('r', 1001))])).Message);
        Assert.Equal(RespuestasHabituales.MensajeDemasiadas,
            Assert.Throws<ValidacionException>(() =>
                RespuestasHabituales.Escribir(Enumerable.Range(1, 41).Select(i => R($"P{i}", "r")).ToList())).Message);
        Assert.Equal("La pregunta 2 está repetida.",
            Assert.Throws<ValidacionException>(() => RespuestasHabituales.Escribir([R("Carnet", "B"), R("carnet", "C")])).Message);
    }

    [Theory]
    [InlineData("# Perfil\n\n## Notas\n\n- Algo\n", "# Perfil\n\n## Notas\n\n- Algo\n\n## Respuestas habituales de formularios\n\n- **A**: b\n")]
    [InlineData("# Perfil\r\n\r\n## Notas\r\n- Algo", "# Perfil\r\n\r\n## Notas\r\n- Algo\r\n\r\n## Respuestas habituales de formularios\r\n\r\n- **A**: b\r\n")]
    [InlineData("# Perfil\n\n", "# Perfil\n\n## Respuestas habituales de formularios\n\n- **A**: b\n")]
    [InlineData("", "## Respuestas habituales de formularios\n\n- **A**: b\n")]
    public void Poner_SinLaSeccion_LaAnadeAlFinal_SinTocarLoDeAntes(string antes, string despues)
    {
        var texto = RespuestasHabituales.Poner(DocumentoPerfil.Partir(antes), "- **A**: b").Recomponer();
        Assert.Equal(despues, texto);
        Assert.StartsWith(antes, texto, StringComparison.Ordinal);
    }

    [Fact]
    public void Poner_SinLaSeccionNiRespuestas_NoCambiaNada()
    {
        var documento = DocumentoPerfil.Partir("# Perfil\n");
        Assert.Same(documento, RespuestasHabituales.Poner(documento, ""));
    }

    [Fact]
    public void Poner_ConLaSeccion_CambiaSoloSuCuerpo()
    {
        const string antes = "## Respuestas habituales de formularios\n\n- **A**: b\n\n## Notas\n\n- Algo\n";
        Assert.Equal("## Respuestas habituales de formularios\n\n- **A**: c\n- **D**: e\n\n## Notas\n\n- Algo\n",
            RespuestasHabituales.Poner(DocumentoPerfil.Partir(antes), "- **A**: c\n- **D**: e").Recomponer());
    }

    [Fact]
    public void Poner_ConLaSeccionConOtrasLineas_Da400_ParaNoPerderlas()
    {
        var documento = DocumentoPerfil.Partir("## Respuestas habituales de formularios\n\nTexto libre\n");
        var error = Assert.Throws<ValidacionException>(() => RespuestasHabituales.Poner(documento, "- **A**: b"));
        Assert.Equal(RespuestasHabituales.MensajeOtrasLineas, error.Message);
    }

    /// <summary>«- **X**:» sin respuesta no se podría volver a guardar: se edita como texto, como cualquier otra línea.</summary>
    [Theory]
    [InlineData("- **Carnet**:")]
    [InlineData("- **Carnet:**  ")]
    public void Leer_UnaPreguntaSinRespuesta_CuentaComoOtrasLineas(string linea)
    {
        var leido = RespuestasHabituales.Leer([new SeccionPerfilDto(RespuestasHabituales.Titulo, "- **A**: b\n" + linea)]);

        Assert.Equal([R("A", "b")], leido.Respuestas);
        Assert.Equal(RespuestasHabituales.MensajeOtrasLineas, leido.MotivoSoloTexto);
    }
}
