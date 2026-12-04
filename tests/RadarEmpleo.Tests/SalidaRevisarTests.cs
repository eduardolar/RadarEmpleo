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

    private static string Salida(string veredicto, string fallos = "", string sugerencias = "", string aMano = "") =>
        $$"""{"veredicto":"{{veredicto}}","fallos":[{{fallos}}],"sugerencias":[{{sugerencias}}],"revisarAMano":[{{aMano}}]}""";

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
        Assert.Equal(SalidaRevisar.MaximoAMano, esquema.GetProperty("revisarAMano").GetProperty("maxItems").GetInt32());
        Assert.Equal(SalidaRevisar.LargoCampo,
            esquema.GetProperty("revisarAMano").GetProperty("items").GetProperty("properties").GetProperty("texto").GetProperty("maxLength").GetInt32());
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
        Assert.Empty(revision.RevisarAMano);
    }

    private static string AMano(string documento = "CV", string? tramo = "p2.t1", string texto = "El teléfono no es el del perfil.") =>
        JsonSerializer.Serialize(new { documento, tramo, texto });

    [Fact]
    public void Lista_ConAlgoQueRevisarAMano_LoDevuelveConSuDocumentoYSuTramo()
    {
        var revision = Validar(Salida("Lista", aMano: string.Join(',',
            AMano(),
            AMano("Carta", "p1.t1", "La fecha  es de\nhace un mes."),
            AMano(tramo: null, texto: "Falta el nivel de inglés."))));

        Assert.Equal(VeredictoRevision.Lista, revision.Veredicto);
        Assert.Equal(
        [
            new AvisoAMano(TipoDocumento.CV, "p2.t1", "El teléfono no es el del perfil."),
            // Limpio como los demás textos: en una línea y sin espacios de más.
            new AvisoAMano(TipoDocumento.Carta, "p1.t1", "La fecha es de hace un mes."),
            new AvisoAMano(TipoDocumento.CV, null, "Falta el nivel de inglés.")
        ], revision.RevisarAMano);
        Assert.Empty(revision.Sugerencias);
        Assert.Empty(revision.Avisos);
    }

    [Fact]
    public void RevisarAMano_ConUnTramoQueNoEstaEnSuDocumento_SeQuedaSinTramoYNoSePierde()
    {
        var revision = Validar(Salida("Lista", aMano: AMano(tramo: "p9.t1")));

        Assert.Equal([new AvisoAMano(TipoDocumento.CV, null, "El teléfono no es el del perfil.")], revision.RevisarAMano);
        Assert.Empty(revision.Avisos);
    }

    [Fact]
    public void RevisarAMano_DeUnaCartaQueNoSePide_SeDescartaConSuAviso()
    {
        var revision = Validar(Salida("Lista", aMano: AMano("Carta", "p1.t1")), PromptRevisarTests.Datos(conCarta: false));

        Assert.Empty(revision.RevisarAMano);
        Assert.Equal(["Se descarta un aviso para revisar a mano del revisor: es de la carta y no se pide carta."], revision.Avisos);
    }

    private static string Json2(string texto) => JsonSerializer.Serialize(texto);

    [Fact]
    public void Sugerencia_QueHablaDeUnTramoFijo_PasaARevisarAManoConSuDocumentoYSuTramoYSinLaJerga()
    {
        // Como en la prueba real: el revisor lo dejó en las sugerencias y la preparación quedó Lista sin que nadie lo viera.
        var revision = Validar(Salida("Lista", sugerencias: string.Join(',',
            Json2("Carta p1.t1 (FIJO): la fecha es de hace un mes. Al ser FIJO, no es corregible en esta revisión."),
            Json2("CV p9.t1 (FIJO): el tramo no existe, pero el aviso no se pierde."),
            Json2("Algo de un tramo FIJO, sin el principio de siempre (FIJO). No se puede cambiar."),
            Json2("Nombrar Angular en el titular."),
            Json2("Un tramo fijo, en minúsculas, no cuenta; ni FIJOS."))));

        Assert.Equal(["Nombrar Angular en el titular.", "Un tramo fijo, en minúsculas, no cuenta; ni FIJOS."], revision.Sugerencias);
        Assert.Equal(
        [
            new AvisoAMano(TipoDocumento.Carta, "p1.t1", "La fecha es de hace un mes."),
            new AvisoAMano(TipoDocumento.CV, null, "El tramo no existe, pero el aviso no se pierde."),
            // Sin las frases que solo dicen que no se puede corregir, y sin la palabra en las demás.
            new AvisoAMano(null, null, "Algo de un tramo, sin el principio de siempre.")
        ], revision.RevisarAMano);
    }

    [Theory]
    [InlineData(TipoDocumento.CV, "Pon la fecha.", "en el CV, pon la fecha.")]
    [InlineData(TipoDocumento.Carta, "PDF con la fecha vieja.", "en la carta, PDF con la fecha vieja.")]
    [InlineData(TipoDocumento.CV, "LinkedIn no es el del perfil.", "en el CV, LinkedIn no es el del perfil.")]
    [InlineData(null, "Revisa la fecha.", "revisa la fecha.")]
    [InlineData(null, "A la carta le falta la fecha.", "a la carta le falta la fecha.")]
    public void AvisoAMano_Frase_SoloBajaLaPrimeraLetraSiElRestoDeLaPalabraYaEsMinuscula(TipoDocumento? documento, string texto, string frase) =>
        Assert.Equal(frase, new AvisoAMano(documento, null, texto).Frase());

    [Fact]
    public void Sugerencia_DeUnTramoFijoQueYaTieneSuAviso_SeDescartaYElTotalNoPasaDelTope()
    {
        var sugerencia = Json2("CV p2.t1 (FIJO): el teléfono no es el del perfil.");
        var revision = Validar(Salida("Lista", sugerencias: sugerencia,
            aMano: string.Join(',', Enumerable.Repeat(AMano(), SalidaRevisar.MaximoAMano))));

        Assert.Equal(Enumerable.Repeat(new AvisoAMano(TipoDocumento.CV, "p2.t1", "El teléfono no es el del perfil."), SalidaRevisar.MaximoAMano),
            revision.RevisarAMano);

        var conOtra = Validar(Salida("Lista", sugerencias: Json2("Carta p1.t1 (FIJO): la fecha."),
            aMano: string.Join(',', Enumerable.Repeat(AMano(), SalidaRevisar.MaximoAMano))));
        Assert.Equal(SalidaRevisar.MaximoAMano, conOtra.RevisarAMano.Count);
        Assert.Empty(conOtra.Sugerencias);
    }

    [Fact]
    public void RevisarAMano_DeUnTramoQueElRedactorPuedeCambiar_ConLista_EsUnFalloYPasaACorregir()
    {
        var revision = Validar(Salida("Lista", aMano: AMano(tramo: "p3.t1", texto: "Pon «metodologías ágiles» en vez de «Scrum».")));

        Assert.Equal(VeredictoRevision.Corregir, revision.Veredicto);
        Assert.Equal([new FalloCandidatura(TipoDocumento.CV, "p3.t1", "", "Pon «metodologías ágiles» en vez de «Scrum».",
            SalidaRevisar.ArregloDeUnTramoOfrecido)], revision.Fallos);
        Assert.Empty(revision.RevisarAMano);
    }

    [Fact]
    public void RevisarAMano_DeUnTramoQueElRedactorPuedeCambiar_ConCorregir_SeQuedaYSeApuntaEnElLog()
    {
        var revision = Validar(Salida("Corregir", Fallo(), aMano: AMano(tramo: "p3.t1", texto: "Revisa el perfil.")));

        Assert.Equal(VeredictoRevision.Corregir, revision.Veredicto);
        Assert.Single(revision.Fallos);
        Assert.Equal([new AvisoAMano(TipoDocumento.CV, "p3.t1", "Revisa el perfil.")], revision.RevisarAMano);
        Assert.Equal(["El revisor pide revisar a mano el tramo p3.t1 del CV, que el redactor sí puede cambiar."], revision.Avisos);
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

    [Fact]
    public void Cita_ConLaTipografiaCorrienteDeUnCv_SeEncuentraYSeGuardaTalCual()
    {
        // «º» y «…» se conservan como en el prompt (NFKC los cambiaría por «o» y «...»).
        TramoRedactar[] cv = [PromptRevisarTests.Cv[0], PromptRevisarTests.Cv[1], new("p3.t1", "Cursando 1.º de DAM…")];

        var revision = Validar(Salida("Corregir", Fallo(cita: "1.º de DAM…")), PromptRevisarTests.Datos(cv: cv));

        Assert.Equal(("p3.t1", "1.º de DAM…"), (Assert.Single(revision.Fallos).Tramo, revision.Fallos[0].Cita));
        Assert.Equal("1.º de DAM…", SalidaRevisar.Comparable("  1.º  de DAM… "));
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
    [InlineData("CV", "p9.t1", "Se descarta un fallo del revisor: el tramo p9.t1 no está en el CV.")]
    [InlineData("Carta", "p3.t1", "Se descarta un fallo del revisor: el tramo p3.t1 no está en la carta.")]
    public void Fallo_ConUnTramoQueNoEstaEnSuDocumento_SeDescartaConUnAviso(string documento, string tramo, string aviso)
    {
        var revision = Validar(Salida("Corregir", string.Join(',', Fallo(), Fallo(documento, tramo, "Empresa"))));

        Assert.Equal("p3.t1", Assert.Single(revision.Fallos).Tramo);
        Assert.Equal([aviso], revision.Avisos);
        // Si era el único, no queda nada que corregir.
        NoVale(Salida("Corregir", Fallo(documento, tramo, "Empresa")));
    }

    [Theory]
    [InlineData("p2.t1")]
    [InlineData(null)]
    public void Fallo_DeLaCartaSinCarta_SeDescartaConUnAviso(string? tramo)
    {
        var sinCarta = PromptRevisarTests.Datos();

        var revision = Validar(Salida("Corregir", string.Join(',', Fallo(), Fallo("Carta", tramo, "Empresa Ficticia"))), sinCarta);

        Assert.Equal(TipoDocumento.CV, Assert.Single(revision.Fallos).Documento);
        Assert.Equal(["Se descarta un fallo del revisor: es de la carta y no se pide carta."], revision.Avisos);
        NoVale(Salida("Corregir", Fallo("Carta", tramo, "Empresa Ficticia")), sinCarta);
    }

    [Theory]
    [InlineData("a", null)]
    [InlineData(".", null)]
    [InlineData("y ", null)]
    [InlineData(".N", "p3.t1")]
    [InlineData("", null)]
    [InlineData(" ", "p3.t1")]
    [InlineData("\u200B", null)]
    [InlineData(" \u200B\u00A0 ", null)]
    public void Cita_VaciaOMasCortaDeTresCaracteres_SeDescartaConUnAvisoAunqueEsteEnElDocumento(string cita, string? tramo)
    {
        var revision = Validar(Salida("Corregir", string.Join(',', Fallo(), Fallo(cita: cita, tramo: tramo))));

        Assert.Equal("p3.t1", Assert.Single(revision.Fallos).Tramo);
        Assert.Equal(["Se descarta un fallo del revisor: su cita en el CV está vacía o tiene menos de 3 caracteres."], revision.Avisos);
        NoVale(Salida("Corregir", Fallo(cita: cita, tramo: tramo)));
        Assert.Equal(3, SalidaRevisar.LargoMinimoCita);
    }

    [Fact]
    public void Cita_DeTresCaracteres_Vale()
    {
        var fallo = Assert.Single(Validar(Salida("Corregir", Fallo(cita: "API", tramo: null))).Fallos);

        Assert.Equal(("API", "p3.t1"), (fallo.Cita, fallo.Tramo));
    }

    [Fact]
    public void FalloSinTramo_CuyaCitaSoloEstaEnUnTramoFijo_SeQuedaConEseTramoYNoSePuedeArreglar()
    {
        var fallo = Assert.Single(Validar(Salida("Corregir", Fallo(tramo: null, cita: "600 000 000"))).Fallos);

        Assert.Equal(new FalloCandidatura(TipoDocumento.CV, "p2.t1", "600 000 000", "Azure no está en el perfil.", "Quitar Azure.", Corregible: false), fallo);
    }

    [Fact]
    public void FalloSinTramo_CuyaCitaEstaEnUnSoloTramoOfrecido_SeQuedaConEseTramo()
    {
        var fallo = Assert.Single(Validar(Salida("Corregir", Fallo(tramo: null))).Fallos);

        Assert.Equal(("p3.t1", true), (fallo.Tramo, fallo.Corregible));
    }

    [Fact]
    public void FalloSinTramo_CuyaCitaEstaEnVariosTramos_SeQuedaSinTramoYSePuedeArreglarSiAlgunoSeOfrece()
    {
        TramoRedactar[] cv = [new("p1.t1", "Correo 600 000 000"), new("p2.t1", "ejemplo@correo.ejemplo.es · 600 000 000", Fijo: true)];
        TramoRedactar[] cvFijos = [new("p1.t1", "Correo 600 000 000", Fijo: true), cv[1]];

        var unoOfrecido = Assert.Single(Validar(Salida("Corregir", Fallo(tramo: null, cita: "600 000 000")), PromptRevisarTests.Datos(cvPartida: cv, cv: cv)).Fallos);
        var ningunoOfrecido = Assert.Single(Validar(Salida("Corregir", Fallo(tramo: null, cita: "600 000 000")),
            PromptRevisarTests.Datos(cvPartida: cvFijos, cv: cvFijos)).Fallos);

        Assert.Equal((null, true), (unoOfrecido.Tramo, unoOfrecido.Corregible));
        Assert.Equal((null, false), (ningunoOfrecido.Tramo, ningunoOfrecido.Corregible));
    }

    [Theory]
    // Los tramos de un mismo párrafo van pegados, como en el .docx.
    [InlineData(".NETAzu", true)]
    [InlineData("API con .NETAzure", true)]
    [InlineData(".NET Azu", false)]
    // Los párrafos, separados por un espacio.
    [InlineData("Azure Perfil", true)]
    [InlineData("AzurePerfil", false)]
    // Un espacio al final de un tramo y otro al principio del siguiente cuentan como uno.
    [InlineData("Perfil: con", true)]
    [InlineData("Perfil:  con", true)]
    public void FalloSinTramo_SeBuscaConLosTramosDeUnParrafoPegadosYLosParrafosSeparados(string cita, bool esta)
    {
        TramoRedactar[] cv = [new("p5.t1", "API con .NET"), new("p5.t2", "Azure"), new("p6.t1", "Perfil: "), new("p6.t2", " con proyecto propio.")];
        var datos = PromptRevisarTests.Datos(cvPartida: cv, cv: cv);

        var revision = Validar(Salida("Corregir", string.Join(',', Fallo(tramo: null, cita: "API con"), Fallo(tramo: null, cita: cita))), datos);

        Assert.Equal(esta ? 2 : 1, revision.Fallos.Count);
        Assert.Equal(esta ? [] : ["Se descarta un fallo del revisor: su cita no está en el CV."], revision.Avisos);
        if (esta) Assert.Null(revision.Fallos[1].Tramo);
    }

    [Theory]
    // El núcleo de «Desarrollador » y el de «Java» van sin el espacio: la búsqueda lo pone con los bordes del .docx.
    [InlineData("Desarrollador Java", true)]
    [InlineData("DesarrolladorJava", false)]
    public void FalloSinTramo_EntreDosTramosDeUnParrafo_SeBuscaConLosBordesDelDocx(string cita, bool esta)
    {
        TramoRedactar[] cv =
        [
            TramoRedactar.De(Tramo.Partir("p1.t1", "Desarrollador ", fijo: false)),
            TramoRedactar.De(Tramo.Partir("p1.t2", "Java", fijo: false)),
            TramoRedactar.De(Tramo.Partir("p2.t1", "  con proyecto propio. ", fijo: false))
        ];
        var datos = PromptRevisarTests.Datos(cvPartida: cv, cv: cv);

        var revision = Validar(Salida("Corregir", string.Join(',', Fallo(tramo: null, cita: "con proyecto"), Fallo(tramo: null, cita: cita))), datos);

        Assert.Equal(new TramoRedactar("p1.t1", "Desarrollador", Despues: " "), cv[0]);
        Assert.Equal(esta ? 2 : 1, revision.Fallos.Count);
        if (esta) Assert.Equal((null, true), (revision.Fallos[1].Tramo, revision.Fallos[1].Corregible));
        // Una cita dentro de un solo tramo se queda con él.
        Assert.Equal("p2.t1", revision.Fallos[0].Tramo);
    }

    [Fact]
    public void Textos_SeMidenEnCaracteresUnicodeComoElEsquema()
    {
        var emoji = "\U0001F600";

        var revision = Validar(Salida("Corregir", Fallo(problema: string.Concat(Enumerable.Repeat(emoji, 300)))));

        Assert.Equal(600, Assert.Single(revision.Fallos).Problema.Length);
        NoVale(Salida("Corregir", Fallo(problema: string.Concat(Enumerable.Repeat(emoji, 301)))));
    }

    [Fact]
    public void Textos_QueNfkcAlarga_SeRecortanALosTrescientos()
    {
        // «ﬁ» (U+FB01) pasa a «fi» con NFKC: 300 caracteres se quedan en 600, y se recortan.
        var revision = Validar(Salida("Corregir", Fallo(problema: new string('ﬁ', 300), arreglo: new string('ﬁ', 300)),
            JsonSerializer.Serialize(new string('ﬁ', 300))));

        var fallo = Assert.Single(revision.Fallos);
        Assert.Equal(string.Concat(Enumerable.Repeat("fi", 150)), fallo.Problema);
        Assert.Equal(string.Concat(Enumerable.Repeat("fi", 150)), fallo.Arreglo);
        Assert.Equal(string.Concat(Enumerable.Repeat("fi", 150)), Assert.Single(revision.Sugerencias));
    }

    [Fact]
    public void Textos_ConUnSustitutoSuelto_NoValen()
    {
        NoVale(Salida("Corregir", Fallo().Replace("Quitar Azure.", "Quitar \\ud800", StringComparison.Ordinal)));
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
                """{"veredicto":"Lista","fallos":[],"sugerencias":[]}""",
                """{"veredicto":"Lista","fallos":[],"sugerencias":[],"revisarAMano":null}""",
                """{"veredicto":"Lista","fallos":[],"sugerencias":[],"revisarAMano":["Un texto"]}""",
                Salida("Lista", aMano: string.Join(',', Enumerable.Repeat(AMano(), 9))),
                Salida("Lista", aMano: AMano(documento: "Correo")),
                Salida("Lista", aMano: AMano(tramo: "[p2.t1]")),
                Salida("Lista", aMano: AMano(texto: "")),
                Salida("Lista", aMano: AMano(texto: new string('x', 301))),
                Salida("Lista", aMano: AMano().Replace("}", ",\"otro\":1}", StringComparison.Ordinal)),
                Salida("Lista", aMano: JsonSerializer.Serialize(new { documento = "CV", tramo = "p2.t1" })),
                Salida("Lista", aMano: AMano().Replace("\"texto\"", "\"Texto\"", StringComparison.Ordinal)),
                """{"veredicto":"Lista","fallos":[],"sugerencias":[],"revisarAMano":[],"otro":1}""",
                """{"veredicto":"Lista","fallos":[],"sugerencias":[],"revisarAMano":[],"veredicto":"Lista"}""",
                """{"Veredicto":"Lista","fallos":[],"sugerencias":[],"revisarAMano":[]}""",
                """{"veredicto":"lista","fallos":[],"sugerencias":[],"revisarAMano":[]}""",
                """{"veredicto":" Lista","fallos":[],"sugerencias":[],"revisarAMano":[]}""",
                """{"veredicto":"Lista, Corregir","fallos":[],"sugerencias":[],"revisarAMano":[]}""",
                """{"veredicto":0,"fallos":[],"sugerencias":[],"revisarAMano":[]}""",
                """{"veredicto":null,"fallos":[],"sugerencias":[],"revisarAMano":[]}""",
                """{"veredicto":"Lista","fallos":null,"sugerencias":[],"revisarAMano":[]}""",
                """{"veredicto":"Lista","fallos":[],"sugerencias":null,"revisarAMano":[]}""",
                """{"veredicto":"Lista","fallos":[],"sugerencias":[""],"revisarAMano":[]}""",
                """{"veredicto":"Lista","fallos":[],"sugerencias":["   "],"revisarAMano":[]}""",
                """{"veredicto":"Lista","fallos":[],"sugerencias":["\u200B"],"revisarAMano":[]}""",
                """{"veredicto":"Lista","fallos":[],"sugerencias":[1],"revisarAMano":[]}""",
                """{"veredicto":"Lista","fallos":[],"sugerencias":[null],"revisarAMano":[]}""",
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
