using System.Text.Json;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Tests.Api;

namespace RadarEmpleo.Tests;

/// <summary>
/// <see cref="SalidaRedactar"/>: la salida de Redactar contra su esquema (<see cref="SalidaRedactar.Leer"/>) y contra los
/// documentos de partida y las reglas de la app (<see cref="SalidaRedactar.Comprobar"/>). Datos inventados.
/// </summary>
public class SalidaRedactarTests
{
    private const string Base =
        """{"cv":{"cambios":[{"tramo":"p1.t1","texto":"Programador"}]},"carta":null,"correo":null,"cambios":["Titular."],"puentes":[],"dudas":[]}""";

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    // El titular, una viñeta y unas fechas (fijas por el año).
    private static readonly IReadOnlyList<Tramo> Cv =
    [
        new("p1.t1", "Desarrollador", false, Despues: " "),
        new("p1.t2", "Java", false),
        new("p2.t1", "Experiencia con APIs REST.", false),
        new("p3.t1", "2019 - 2024", true)
    ];

    private static readonly DocumentoRedactar Documento =
        new(Cv, new HashSet<string>(StringComparer.Ordinal) { "p1.t1", "p1.t2", "p2.t1" }, []);

    private static PropuestaRedactar Propuesta(params CambioTramo[] cv) => new(cv, [], [], [], []);

    [Fact]
    public void LosTopes_SonLosDelEsquema()
    {
        var esquema = JsonDocument.Parse(Prompts.Esquema(DefinicionesTareas.Redactar)).RootElement.GetProperty("properties");
        int Tope(JsonElement e, string nombre) => e.GetProperty(nombre).GetInt32();
        var cv = esquema.GetProperty("cv").GetProperty("properties").GetProperty("cambios");
        var carta = esquema.GetProperty("carta").GetProperty("properties").GetProperty("tramos");
        var correo = esquema.GetProperty("correo").GetProperty("properties");

        Assert.Equal(
            [SalidaRedactar.MaximoCambiosCv, ReglasCandidatura.LargoMaximoCv, SalidaRedactar.MaximoTramosCarta, ReglasCandidatura.LargoMaximoCarta,
             SalidaRedactar.LargoAsunto, SalidaRedactar.LargoCuerpo, SalidaRedactar.MaximoCambios, SalidaRedactar.MaximoPuentes,
             SalidaRedactar.MaximoDudas, SalidaRevisar.LargoCampo],
            [Tope(cv, "maxItems"), Tope(cv.GetProperty("items").GetProperty("properties").GetProperty("texto"), "maxLength"),
             Tope(carta, "maxItems"), Tope(carta.GetProperty("items").GetProperty("properties").GetProperty("texto"), "maxLength"),
             Tope(correo.GetProperty("asunto"), "maxLength"), Tope(correo.GetProperty("cuerpo"), "maxLength"),
             Tope(esquema.GetProperty("cambios"), "maxItems"), Tope(esquema.GetProperty("puentes"), "maxItems"),
             Tope(esquema.GetProperty("dudas"), "maxItems"), Tope(esquema.GetProperty("dudas").GetProperty("items"), "maxLength")]);
    }

    [Fact]
    public void Leer_SalidaDeEjemplo_ConCartaYFrasesLimpias()
    {
        using var ejemplo = JsonDocument.Parse(File.ReadAllText(Path.Combine(FabricaApi.CarpetaDatosEjemplo, "agentes", "redactar.json")));

        var propuesta = SalidaRedactar.Leer(ejemplo.RootElement.GetProperty("salida"));

        Assert.Equal(["p2.t1", "p3.t1", "p4.t1"], propuesta.Cv.Select(c => c.Tramo));
        Assert.Equal(["p2.t1", "p3.t1"], propuesta.Carta.Select(c => c.Tramo));
        Assert.Equal((3, 1, 1), (propuesta.Cambios.Count, propuesta.Puentes.Count, propuesta.Dudas.Count));
    }

    [Fact]
    public void Leer_UnTextoVacioQuitaUnaViñeta_YLasFrasesSeLimpian()
    {
        var propuesta = SalidaRedactar.Leer(Json(
            """{"cv":{"cambios":[{"tramo":"p2.t1","texto":""}]},"carta":{"tramos":[]},"correo":{"asunto":"Hola","cuerpo":"Adjunto."},"cambios":["Quito\u200B una  viñeta\n"],"puentes":[],"dudas":[]}"""));

        Assert.Equal([new CambioTramo("p2.t1", "")], propuesta.Cv);
        Assert.Empty(propuesta.Carta);
        Assert.Equal(["Quito una viñeta"], propuesta.Cambios);
    }

    public static TheoryData<string> NoCumplenElEsquema() =>
    [
        Base.Replace("\"dudas\":[]", "\"dudas\":[],\"otra\":1"),
        Base.Replace(",\"dudas\":[]", ""),
        Base.Replace("\"cv\":", "\"Cv\":"),
        Base.Replace("\"p1.t1\"", "\"p1\""),
        Base.Replace("\"Programador\"", $"\"{new string('a', 601)}\""),
        Base.Replace("\"Programador\"", "\"\\ud800\""),
        Base.Replace("\"carta\":null", "\"carta\":\"no\""),
        Base.Replace("\"carta\":null", "\"carta\":{\"tramos\":[],\"otra\":[]}"),
        Base.Replace("\"correo\":null", "\"correo\":{\"asunto\":\"\",\"cuerpo\":\"Adjunto.\"}"),
        Base.Replace("\"cambios\":[\"Titular.\"]", $"\"cambios\":[{string.Join(',', Enumerable.Repeat("\"x\"", 11))}]"),
        Base.Replace("\"puentes\":[]", "\"puentes\":[\"\"]"),
        "[]"
    ];

    [Theory]
    [MemberData(nameof(NoCumplenElEsquema))]
    public void Leer_LoQueNoCumpleElEsquema_EsSalidaNoValida(string json) =>
        Assert.Equal(MensajesEjecucion.SalidaNoValida, Assert.Throws<ReglaNegocioException>(() => SalidaRedactar.Leer(Json(json))).Message);

    [Fact]
    public void Leer_SinSalida_EsSalidaNoValida() =>
        Assert.Equal(MensajesEjecucion.SalidaNoValida, Assert.Throws<ReglaNegocioException>(() => SalidaRedactar.Leer(null)).Message);

    [Theory]
    [InlineData("Programador\tsenior", "Programador senior")]
    [InlineData("Programador\nsenior", "Programador senior")]
    [InlineData("Programa\u200Bdor", "Programador")]
    public void Comprobar_UnTextoQueDejariaElTramoFijo_EsUnFalloYNoSeAplica(string texto, string cita)
    {
        var redaccion = SalidaRedactar.Comprobar(Documento, null,
            Propuesta(new CambioTramo("p1.t1", texto), new CambioTramo("p2.t1", "APIs REST.")), "Acme", null);

        Assert.Equal([new FalloCandidatura(TipoDocumento.CV, "p1.t1", cita, SalidaRedactar.ProblemaFijo, SalidaRedactar.ArregloFijo)],
            redaccion.Fallos);
        Assert.Equal([new CambioTramo("p2.t1", "APIs REST.")], redaccion.Cv);
    }

    [Theory]
    [InlineData("1.º de DAM")]
    [InlineData("1.ª edición del curso")]
    [InlineData("Programando…")]
    public void Comprobar_LaTipografiaCorrienteDeUnCv_SeEscribeTalCual(string texto)
    {
        var redaccion = SalidaRedactar.Comprobar(Documento, null, Propuesta(new CambioTramo("p1.t1", texto)), "Acme", null);

        Assert.Empty(redaccion.Fallos);
        Assert.Equal([new CambioTramo("p1.t1", texto)], redaccion.Cv);
        Assert.True(PromptRedactar.SeVeTalCual(texto));
    }

    [Theory]
    [InlineData(0x00A0)]
    [InlineData(0x202F)]
    [InlineData(0x2007)]
    [InlineData(0x2009)]
    [InlineData(0x2002)]
    [InlineData(0x3000)]
    public void Comprobar_UnEspacioDuro_PasaAEspacioNormal(int espacio)
    {
        var redaccion = SalidaRedactar.Comprobar(Documento, null, Propuesta(new CambioTramo("p1.t1", $"Programador{(char)espacio}senior")), "Acme", null);

        Assert.Empty(redaccion.Fallos);
        Assert.Equal([new CambioTramo("p1.t1", "Programador senior")], redaccion.Cv);
    }

    [Theory]
    [InlineData("Media jornada (½)", "Lleva \"½\", que no se escribe tal cual: usa \"1/2\".")]
    [InlineData("Marca™ de la casa", "Lleva \"™\", que no se escribe tal cual: usa \"TM\".")]
    [InlineData("10³ peticiones", "Lleva \"³\", que no se escribe tal cual: usa \"3\".")]
    [InlineData("Ｐrogramador ½", "Lleva \"Ｐ\" y \"½\", que no se escriben tal cual: usa \"P\" y \"1/2\".")]
    public void Comprobar_LoQueNfkcCambiaria_NoSeConvierteEnSilencioYEsUnFallo(string texto, string problema)
    {
        var redaccion = SalidaRedactar.Comprobar(Documento, null, Propuesta(new CambioTramo("p1.t1", texto)), "Acme", null);

        var fallo = Assert.Single(redaccion.Fallos);
        Assert.Equal((TipoDocumento.CV, "p1.t1", problema, SalidaRedactar.ArregloFijo, true),
            (fallo.Documento, fallo.Tramo, fallo.Problema, fallo.Arreglo, fallo.Corregible));
        Assert.Empty(redaccion.Cv);
    }

    [Fact]
    public void Comprobar_UnaTildeEscritaAparte_SeUneASuLetraYSeAcepta()
    {
        // «Café» en NFD: la «e» y la tilde (U+0301) por separado.
        var redaccion = SalidaRedactar.Comprobar(Documento, null, Propuesta(new CambioTramo("p1.t1", $"Cafe{(char)0x0301} y APIs")), "Acme", null);

        Assert.Empty(redaccion.Fallos);
        Assert.Equal([new CambioTramo("p1.t1", $"Caf{(char)0x00E9} y APIs")], redaccion.Cv);
    }

    [Fact]
    public void Comprobar_UnaMarcaQueSeCombinaConUnCaracterConservado_EsUnFallo()
    {
        var redaccion = SalidaRedactar.Comprobar(Documento, null, Propuesta(new CambioTramo("p1.t1", $"1.º{(char)0x0301} de DAM")), "Acme", null);

        var fallo = Assert.Single(redaccion.Fallos);
        Assert.Equal(("p1.t1", "Lleva U+0301 detrás de \"º\", que no se escribe tal cual: usa \"º\"."), (fallo.Tramo, fallo.Problema));
        Assert.Empty(redaccion.Cv);
    }

    [Fact]
    public void ProblemaCaracteres_LoQueNoSeVe_SeNombraPorSuCodigo()
    {
        Assert.Equal("Lleva U+2009, que no se escribe tal cual: usa un espacio.", SalidaRedactar.ProblemaCaracteres($"10{(char)0x2009}000"));
        Assert.Null(SalidaRedactar.ProblemaCaracteres("1.º de DAM…"));
    }

    [Theory]
    [InlineData(".")]
    [InlineData("-")]
    public void Comprobar_UnTramoQueSeQuedaSinLetrasNiCifras_CuentaComoVaciado(string texto)
    {
        var redaccion = SalidaRedactar.Comprobar(Documento, null, Propuesta(new CambioTramo("p2.t1", texto)), "Acme", null);

        Assert.Equal([new FalloCandidatura(TipoDocumento.CV, "p2.t1", "", SalidaRedactar.ProblemaLineaVacia, SalidaRedactar.ArregloLineaVacia)],
            redaccion.Fallos);

        var partida = Enumerable.Range(1, 4).SelectMany(p => new[] { new Tramo($"p{p}.t1", "Uno", false), new Tramo($"p{p}.t2", "Dos", false) }).ToList();
        var documento = new DocumentoRedactar(partida, partida.Select(t => t.Id).ToHashSet(StringComparer.Ordinal), []);
        var cuatro = SalidaRedactar.Comprobar(documento, null, Propuesta([.. Enumerable.Range(1, 4).Select(p => new CambioTramo($"p{p}.t1", texto))]),
            "Acme", null);

        Assert.Equal([new FalloCandidatura(TipoDocumento.CV, null, "", "Vacías 4 tramos y en un documento se pueden vaciar 3 como mucho.",
            SalidaRedactar.ArregloVaciados)], cuatro.Fallos);
    }

    [Fact]
    public void Comprobar_UnaLineaQueSoloConservaUnGuionOInvisibles_CuentaComoVacia()
    {
        // «Desarrollador» se vacía y en su párrafo solo queda «–» (sin letras ni cifras): la línea se queda sin texto.
        var partida = new List<Tramo> { new("p1.t1", "Desarrollador", false), new("p1.t2", "–", false), new("p2.t1", "Otra", false) };
        var documento = new DocumentoRedactar(partida, partida.Select(t => t.Id).ToHashSet(StringComparer.Ordinal), []);

        var redaccion = SalidaRedactar.Comprobar(documento, null, Propuesta(new CambioTramo("p1.t1", "")), "Acme", null);

        Assert.Equal([new FalloCandidatura(TipoDocumento.CV, "p1.t1", "", SalidaRedactar.ProblemaLineaVacia, SalidaRedactar.ArregloLineaVacia)],
            redaccion.Fallos);
    }

    [Fact]
    public void Comprobar_VaciarLoUnicoConTextoDeUnParrafo_EsUnFallo()
    {
        var viñeta = SalidaRedactar.Comprobar(Documento, null, Propuesta(new CambioTramo("p2.t1", "")), "Acme", null);
        // En el titular queda «Java»: se puede vaciar «Desarrollador»; vaciando los dos, no queda nada.
        var media = SalidaRedactar.Comprobar(Documento, null, Propuesta(new CambioTramo("p1.t1", "")), "Acme", null);
        var entera = SalidaRedactar.Comprobar(Documento, null, Propuesta(new CambioTramo("p1.t1", ""), new CambioTramo("p1.t2", "")), "Acme", null);

        Assert.Equal([new FalloCandidatura(TipoDocumento.CV, "p2.t1", "", SalidaRedactar.ProblemaLineaVacia, SalidaRedactar.ArregloLineaVacia)],
            viñeta.Fallos);
        Assert.Empty(media.Fallos);
        Assert.Equal(["p1.t1", "p1.t2"], entera.Fallos.Select(f => f.Tramo));
    }

    [Fact]
    public void Comprobar_VaciarMasDeTresTramos_EsUnFalloDelDocumento()
    {
        var partida = Enumerable.Range(1, 5).SelectMany(p => new[] { new Tramo($"p{p}.t1", "Uno", false), new Tramo($"p{p}.t2", "Dos", false) }).ToList();
        var documento = new DocumentoRedactar(partida, partida.Select(t => t.Id).ToHashSet(StringComparer.Ordinal), []);
        CambioTramo[] Vaciar(int cuantos) => [.. Enumerable.Range(1, cuantos).Select(p => new CambioTramo($"p{p}.t1", ""))];

        Assert.Empty(SalidaRedactar.Comprobar(documento, null, Propuesta(Vaciar(3)), "Acme", null).Fallos);
        Assert.Equal([new FalloCandidatura(TipoDocumento.CV, null, "", "Vacías 4 tramos y en un documento se pueden vaciar 3 como mucho.",
            SalidaRedactar.ArregloVaciados)], SalidaRedactar.Comprobar(documento, null, Propuesta(Vaciar(4)), "Acme", null).Fallos);
    }

    [Fact]
    public void Comprobar_LosEspaciosDeLosBordesSeQuitan_LosPoneElDocumento()
    {
        var redaccion = SalidaRedactar.Comprobar(Documento, null, Propuesta(new CambioTramo("p1.t1", "  Programador ")), "Acme", null);

        Assert.Empty(redaccion.Fallos);
        Assert.Equal([new CambioTramo("p1.t1", "Programador")], redaccion.Cv);
    }

    [Fact]
    public void Comprobar_UnTramoNoOfrecido_EsFijoParaLasReglas()
    {
        // p1.t2 no es fijo en el documento, pero el prompt no lo ofreció.
        var documento = Documento with { Ofrecidos = new HashSet<string>(StringComparer.Ordinal) { "p1.t1", "p2.t1" } };

        var redaccion = SalidaRedactar.Comprobar(documento, null, Propuesta(new CambioTramo("p1.t2", "C#")), "Acme", null);

        Assert.Equal([new FalloCandidatura(TipoDocumento.CV, "p1.t2", "C#", "El tramo «p1.t2» es fijo y no se puede cambiar.",
            "Quita este cambio: los tramos fijos se quedan como están.")], redaccion.Fallos);
        Assert.Empty(redaccion.Cv);
    }

    [Fact]
    public void Comprobar_EnUnaCorreccion_LosCambiosVanEncimaDeLosAnteriores_YLasReglasMiranTodo()
    {
        var documento = Documento with { Anteriores = [new CambioTramo("p1.t1", "Programador"), new CambioTramo("p2.t1", "10 años con APIs.")] };

        var redaccion = SalidaRedactar.Comprobar(documento, null, Propuesta(new CambioTramo("p1.t2", "C#")), "Acme", null);

        // La cifra de la vuelta anterior sigue en el documento: sigue fallando aunque Claude no la toque ahora.
        Assert.Equal(["p2.t1"], redaccion.Fallos.Select(f => f.Tramo));
        Assert.Equal([new CambioTramo("p1.t1", "Programador"), new CambioTramo("p2.t1", "10 años con APIs."), new CambioTramo("p1.t2", "C#")],
            redaccion.Cv);

        var corregida = SalidaRedactar.Comprobar(documento, null, Propuesta(new CambioTramo("p2.t1", "Años con APIs.")), "Acme", null);

        Assert.Empty(corregida.Fallos);
        Assert.Equal([new CambioTramo("p1.t1", "Programador"), new CambioTramo("p2.t1", "Años con APIs.")], corregida.Cv);
    }
}
