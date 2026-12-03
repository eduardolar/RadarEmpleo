using System.Text.Json;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Tests.Api;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="SalidaRevisar"/>: la salida de Revisar contra su esquema y contra los documentos revisados (los de
/// <see cref="PromptRevisarTests"/>, con carta). Y el ejemplo del falso (<c>datos-ejemplo/agentes/revisar.json</c>), que tiene
/// que pasarla.
/// </summary>
public class SalidaRevisarTests
{
    private static readonly DatosRevisar ConCarta = PromptRevisarTests.Datos(conCarta: true);

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static string Salida(string veredicto, string fallos = "", string sugerencias = "") =>
        $$"""{"veredicto":"{{veredicto}}","fallos":[{{fallos}}],"sugerencias":[{{sugerencias}}]}""";

    private static string Fallo(string documento = "CV", string? tramo = "p3.t1", string cita = "API con .NET y Azure",
        string problema = "Azure no está en el perfil.", string arreglo = "Quitar Azure.") =>
        JsonSerializer.Serialize(new { documento, tramo, cita, problema, arreglo });

    private static RevisionValidada Validar(string json, DatosRevisar? datos = null) => SalidaRevisar.Validar(Json(json), datos ?? ConCarta);

    private static void NoVale(string json, DatosRevisar? datos = null) =>
        Assert.Equal(MensajesEjecucion.SalidaNoValida, Assert.Throws<ReglaNegocioException>(() => Validar(json, datos)).Message);

    [Fact]
    public void LosTopes_SonLosDelEsquema()
    {
        var esquema = JsonDocument.Parse(Prompts.Esquema(DefinicionesTareas.Revisar)).RootElement.GetProperty("properties");

        Assert.Equal([SalidaRevisar.Lista, SalidaRevisar.Corregir], esquema.GetProperty("veredicto").GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
        Assert.Equal(SalidaRevisar.MaximoFallos, esquema.GetProperty("fallos").GetProperty("maxItems").GetInt32());
        Assert.Equal(SalidaRevisar.MaximoSugerencias, esquema.GetProperty("sugerencias").GetProperty("maxItems").GetInt32());
        Assert.Equal(SalidaRevisar.LargoCampo, esquema.GetProperty("sugerencias").GetProperty("items").GetProperty("maxLength").GetInt32());
        Assert.Equal(SalidaRevisar.LargoCampo, ReglasCandidatura.LargoMaximoCampo);
    }

    [Fact]
    public void Lista_SinFallosYConSugerencias_Vale()
    {
        var revision = Validar(Salida("Lista", sugerencias: "\"Se podría nombrar Angular en el titular.\""));

        Assert.Equal(VeredictoRevision.Lista, revision.Veredicto);
        Assert.Empty(revision.Fallos);
        Assert.Equal(["Se podría nombrar Angular en el titular."], revision.Sugerencias);
        Assert.Empty(revision.Avisos);
    }

    [Fact]
    public void Corregir_ConFallosCitadosLetraALetra_LosDevuelveConSuDocumentoYSiSePuedenArreglar()
    {
        var revision = Validar(Salida("Corregir",
            string.Join(',', Fallo(),
                // Sin tramo: se busca en el documento entero, también entre dos tramos.
                Fallo(tramo: null, cita: "junior ejemplo@correo", problema: "Mal unido.", arreglo: "Separar."),
                // En un tramo fijo: el redactor no lo puede arreglar.
                Fallo(tramo: "p2.t1", cita: "600 000 000", problema: "Teléfono de ejemplo.", arreglo: "Revisarlo."),
                Fallo("Carta", "p2.t1", "Empresa Ficticia", "Falta «S.L.».", "Poner el nombre entero."))));

        Assert.Equal(VeredictoRevision.Corregir, revision.Veredicto);
        Assert.Equal(
        [
            new FalloCandidatura(TipoDocumento.CV, "p3.t1", "API con .NET y Azure", "Azure no está en el perfil.", "Quitar Azure."),
            new FalloCandidatura(TipoDocumento.CV, null, "junior ejemplo@correo", "Mal unido.", "Separar."),
            new FalloCandidatura(TipoDocumento.CV, "p2.t1", "600 000 000", "Teléfono de ejemplo.", "Revisarlo.", Corregible: false),
            new FalloCandidatura(TipoDocumento.Carta, "p2.t1", "Empresa Ficticia", "Falta «S.L.».", "Poner el nombre entero.")
        ], revision.Fallos);
        Assert.Empty(revision.Sugerencias);
        Assert.Empty(revision.Avisos);
    }

    [Theory]
    [InlineData("API  con\u00A0.NET\ty Azure", "API con .NET y Azure")]
    [InlineData("  API con .NET y\u200B Azure  ", "API con .NET y Azure")]
    [InlineData("ＡＰＩ con .NET y Azure", "API con .NET y Azure")]
    public void Cita_ConOtrosEspaciosInvisiblesOAnchoCompleto_SeEncuentraYSeGuardaComoSeEnseña(string cita, string guardada)
    {
        var revision = Validar(Salida("Corregir", Fallo(cita: cita)));

        Assert.Equal(guardada, Assert.Single(revision.Fallos).Cita);
    }

    [Fact]
    public void Cita_ConEspaciosRarosEnElDocumento_TambienSeEncuentra()
    {
        TramoRedactar[] cv = [PromptRevisarTests.Cv[0], PromptRevisarTests.Cv[1], new("p3.t1", "Perfil:  API\u00A0con .NET y Azure.")];

        var revision = Validar(Salida("Corregir", Fallo(cita: "API con .NET y Azure")), PromptRevisarTests.Datos(cv: cv));

        Assert.Equal("API con .NET y Azure", Assert.Single(revision.Fallos).Cita);
    }

    [Theory]
    [InlineData("api con .net y azure", "p3.t1")]
    [InlineData("API con .NET y Kubernetes", "p3.t1")]
    // Está en el documento, pero no en el tramo que dice.
    [InlineData("API con .NET y Azure", "p1.t1")]
    // Está en el CV de partida, pero no en el que se envía.
    [InlineData("Desarrollador .NET junior", null)]
    // Con los corchetes del prompt delante.
    [InlineData("[p3.t1] Perfil inventado", "p3.t1")]
    public void Cita_QueNoEstaEnElDocumento_SeDescartaConUnAvisoSinLaCita(string cita, string? tramo)
    {
        var revision = Validar(Salida("Corregir", string.Join(',', Fallo(cita: cita, tramo: tramo), Fallo("Carta", "p2.t1", "Empresa Ficticia"))));

        Assert.Equal(VeredictoRevision.Corregir, revision.Veredicto);
        Assert.Equal(TipoDocumento.Carta, Assert.Single(revision.Fallos).Documento);
        var aviso = Assert.Single(revision.Avisos);
        Assert.Equal(tramo is null
            ? "Se descarta un fallo del revisor: su cita no está en el CV."
            : $"Se descarta un fallo del revisor: su cita no está en el CV (tramo {tramo}).", aviso);
        Assert.DoesNotContain(cita, aviso);
    }

    [Fact]
    public void Cita_DeLaCartaQueNoEsta_ElAvisoDiceLaCarta()
    {
        var revision = Validar(Salida("Corregir", string.Join(',', Fallo(), Fallo("Carta", null, "Estimado señor"))));

        Assert.Equal(["Se descarta un fallo del revisor: su cita no está en la carta."], revision.Avisos);
        Assert.Single(revision.Fallos);
    }

    [Fact]
    public void Corregir_SiSeDescartanTodosLosFallos_NoVale()
    {
        NoVale(Salida("Corregir", string.Join(',', Fallo(cita: "no está"), Fallo("Carta", "p2.t1", "tampoco"))));
    }

    [Fact]
    public void Lista_ConFallos_NoVale()
    {
        NoVale(Salida("Lista", Fallo()));
        // Aunque su cita no esté: el veredicto y los fallos se contradicen.
        NoVale(Salida("Lista", Fallo(cita: "no está")));
    }

    [Fact]
    public void Corregir_SinFallos_NoVale()
    {
        NoVale(Salida("Corregir", sugerencias: "\"Algo que mejorar.\""));
    }

    [Theory]
    [InlineData("CV", "p9.t1")]
    [InlineData("Carta", "p3.t1")]
    public void Fallo_ConUnTramoQueNoEstaEnSuDocumento_NoVale(string documento, string tramo)
    {
        NoVale(Salida("Corregir", string.Join(',', Fallo(), Fallo(documento, tramo, "Empresa"))));
    }

    [Fact]
    public void Fallo_DeLaCartaSinCarta_NoVale()
    {
        NoVale(Salida("Corregir", string.Join(',', Fallo(), Fallo("Carta", "p2.t1", "Empresa Ficticia"))), PromptRevisarTests.Datos());
        NoVale(Salida("Corregir", string.Join(',', Fallo(), Fallo("Carta", null, "Empresa Ficticia"))), PromptRevisarTests.Datos());
    }

    public static TheoryData<string> SalidasQueNoCumplenElEsquema
    {
        get
        {
            var fallo = Fallo();
            var datos = new TheoryData<string>
            {
                "null",
                "[]",
                "\"Lista\"",
                """{"veredicto":"Lista","fallos":[]}""",
                """{"veredicto":"Lista","fallos":[],"sugerencias":[],"otro":1}""",
                """{"veredicto":"Lista","fallos":[],"sugerencias":[],"veredicto":"Lista"}""",
                """{"Veredicto":"Lista","fallos":[],"sugerencias":[]}""",
                """{"veredicto":"lista","fallos":[],"sugerencias":[]}""",
                """{"veredicto":" Lista","fallos":[],"sugerencias":[]}""",
                """{"veredicto":"Lista, Corregir","fallos":[],"sugerencias":[]}""",
                """{"veredicto":0,"fallos":[],"sugerencias":[]}""",
                """{"veredicto":null,"fallos":[],"sugerencias":[]}""",
                """{"veredicto":"Lista","fallos":null,"sugerencias":[]}""",
                """{"veredicto":"Lista","fallos":[],"sugerencias":null}""",
                """{"veredicto":"Lista","fallos":[],"sugerencias":[""]}""",
                """{"veredicto":"Lista","fallos":[],"sugerencias":["   "]}""",
                """{"veredicto":"Lista","fallos":[],"sugerencias":["\u200B"]}""",
                """{"veredicto":"Lista","fallos":[],"sugerencias":[1]}""",
                """{"veredicto":"Lista","fallos":[],"sugerencias":[null]}""",
                Salida("Lista", sugerencias: Json(new string('x', 301))),
                Salida("Lista", sugerencias: string.Join(',', Enumerable.Repeat("\"Una.\"", 9))),
                Salida("Corregir", string.Join(',', Enumerable.Repeat(fallo, 16))),
                Salida("Corregir", "null"),
                Salida("Corregir", "\"fallo\""),
                Salida("Corregir", fallo.Replace("\"arreglo\"", "\"otro\"", StringComparison.Ordinal)),
                Salida("Corregir", fallo.Replace(",\"arreglo\":\"Quitar Azure.\"", "", StringComparison.Ordinal)),
                Salida("Corregir", fallo.Replace("\"tramo\":\"p3.t1\",", "", StringComparison.Ordinal)),
                Salida("Corregir", fallo.Replace("}", ",\"otro\":1}", StringComparison.Ordinal)),
                Salida("Corregir", fallo.Replace("}", ",\"cita\":\"API\"}", StringComparison.Ordinal)),
                Salida("Corregir", fallo.Replace("\"documento\"", "\"Documento\"", StringComparison.Ordinal)),
                Salida("Corregir", Fallo(documento: "Cv")),
                Salida("Corregir", Fallo(documento: "cv")),
                Salida("Corregir", Fallo(documento: "Correo")),
                Salida("Corregir", Fallo(tramo: "p3.t1\n")),
                Salida("Corregir", Fallo(tramo: "[p3.t1]")),
                Salida("Corregir", Fallo(tramo: "")),
                Salida("Corregir", fallo.Replace("\"p3.t1\"", "3", StringComparison.Ordinal)),
                Salida("Corregir", Fallo(cita: "")),
                Salida("Corregir", Fallo(cita: " ")),
                Salida("Corregir", Fallo(problema: "")),
                Salida("Corregir", Fallo(arreglo: "\u200B")),
                Salida("Corregir", Fallo(cita: "API con .NET y Azure" + new string(' ', 281))),
                Salida("Corregir", Fallo(problema: new string('x', 301))),
                Salida("Corregir", Fallo(arreglo: new string('x', 301))),
                Salida("Corregir", fallo.Replace("\"Quitar Azure.\"", "[\"Quitar Azure.\"]", StringComparison.Ordinal))
            };
            return datos;

            static string Json(string texto) => JsonSerializer.Serialize(texto);
        }
    }

    [Theory]
    [MemberData(nameof(SalidasQueNoCumplenElEsquema))]
    public void Salida_QueNoCumpleElEsquema_NoVale(string json)
    {
        NoVale(json);
    }

    [Fact]
    public void Salida_Nula_NoVale()
    {
        Assert.Equal(MensajesEjecucion.SalidaNoValida,
            Assert.Throws<ReglaNegocioException>(() => SalidaRevisar.Validar(null, ConCarta)).Message);
    }

    [Fact]
    public void Salida_EnLosTopes_Vale()
    {
        var cita = "API con .NET y Azure";
        var fallos = Enumerable.Repeat(Fallo(cita: cita, problema: new string('p', 300), arreglo: new string('a', 300)), 15);
        var sugerencias = Enumerable.Repeat(JsonSerializer.Serialize(new string('s', 300)), 8);

        var revision = Validar(Salida("Corregir", string.Join(',', fallos), string.Join(',', sugerencias)));

        Assert.Equal(15, revision.Fallos.Count);
        Assert.Equal(8, revision.Sugerencias.Count);
        Assert.All(revision.Fallos, f => Assert.Equal((new string('p', 300), new string('a', 300)), (f.Problema, f.Arreglo)));
    }

    [Fact]
    public void Textos_SeGuardanEnUnaLineaSinInvisiblesNiEspaciosDeMas()
    {
        var revision = Validar(Salida("Corregir", Fallo(problema: "Azure\nno está\u202E en  el perfil. ", arreglo: "\tQuitar\u200B Azure."),
            JsonSerializer.Serialize("Nombrar\r\nAngular.")));

        var fallo = Assert.Single(revision.Fallos);
        Assert.Equal(("Azure no está en el perfil.", "Quitar Azure."), (fallo.Problema, fallo.Arreglo));
        Assert.Equal(["Nombrar Angular."], revision.Sugerencias);
    }

    [Fact]
    public void Validar_ConTramosQueNoValen_Lanza()
    {
        Assert.Throws<ArgumentException>(() => SalidaRevisar.Validar(Json(Salida("Lista")), PromptRevisarTests.Datos(cv: [PromptRevisarTests.Cv[0]])));
    }

    [Fact]
    public void SalidaDeEjemplo_PasaLaValidacionDeLaApp()
    {
        using var ejemplo = JsonDocument.Parse(File.ReadAllText(Path.Combine(FabricaApi.CarpetaDatosEjemplo, "agentes", "revisar.json")));

        Assert.Equal("Ok", ejemplo.RootElement.GetProperty("modo").GetString());
        Assert.InRange(ejemplo.RootElement.GetProperty("costeUsd").GetDecimal(), 0.01m, DefinicionesTareas.Revisar.PresupuestoUsd);
        var revision = SalidaRevisar.Validar(ejemplo.RootElement.GetProperty("salida"), ConCarta);

        Assert.Equal(VeredictoRevision.Lista, revision.Veredicto);
        Assert.Empty(revision.Fallos);
        Assert.Equal(2, revision.Sugerencias.Count);
        Assert.Empty(revision.Avisos);
    }
}
