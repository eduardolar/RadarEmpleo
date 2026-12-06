using System.Text.Json;
using System.Text.Json.Serialization;
using RadarEmpleo.Services.Contratos;

namespace RadarEmpleo.Tests;

/// <summary>
/// Los contratos de la guía de entrevista (F15): el JSON que lee el front (<c>guia-entrevista.interface.ts</c>) y el que guarda
/// el <c>ResultadoJson</c> de la ejecución, con los nombres y los enums como texto, igual que la API.
/// </summary>
public class ContratosEntrevistaTests
{
    private static readonly JsonSerializerOptions ComoLaApi = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    private static GuiaEntrevistaDto Guia() => new(
        new PresentacionGuiaDto(EstadoRespuestaGuia.Lista, "Soy desarrollador .NET junior.",
            [new ApoyoGuiaDto(FuenteApoyo.Cv, "Resumen: desarrollo con C#, ASP.NET Core, Entity Framework y Angular.")], null),
        [
            new PreguntaGuiaDto("¿Qué salario buscas?", TemaPreguntaEntrevista.Condiciones, EstadoRespuestaGuia.Lista, "A partir de 22.000 € brutos al año.",
                [new ApoyoGuiaDto(FuenteApoyo.Perfil, "Salario mínimo: 22.000 € brutos al año.")], null),
            new PreguntaGuiaDto("Cuéntame un error.", TemaPreguntaEntrevista.Errores, EstadoRespuestaGuia.PreparalaTu, null, [], "No está en tus datos.")
        ],
        [new HuecoGuiaDto("Docker", null, EstadoRespuestaGuia.PreparalaTu, null, [], "No está en tus datos.")],
        [new TecnicaGuiaDto("Angular", "¿Qué es un signal?", "Un valor reactivo.")],
        [new EjercicioGuiaDto("Un endpoint paginado.", "Filtra en la consulta.")],
        ["¿Cómo es un día normal?", "¿Cómo es la incorporación?", "¿Qué esperáis a los seis meses?"],
        OfertaLeida: false, ConCv: true, HashCv: "aa", HashPerfil: "bb");

    [Fact]
    public void LaVista_SaleConLosNombresDelFrontYLosEnumsComoTexto()
    {
        var vista = new GuiaEntrevistaVistaDto(7, 3, new DateTime(2026, 12, 6, 9, 30, 0, DateTimeKind.Utc), Guia(),
            new ArchivosGuiaDto("Candidaturas/Semana 2026-11-30 (30 nov - 6 dic)/Entrevista_Ejemplo_Persona_Acme.md",
                "Candidaturas/Semana 2026-11-30 (30 nov - 6 dic)/Entrevista_Ejemplo_Persona_Acme.pdf", 12),
            ["Sin el texto de la oferta: las preguntas técnicas salen del puesto y del análisis."]);

        // Una línea por trozo para leerlo; el JSON va sin saltos.
        var esperado = """
            {"ejecucionId":7,"candidaturaId":3,"fecha":"2026-12-06T09:30:00Z","guia":{"presentacion":{"estado":"Lista","texto":"Soy desarrollador .NET junior.",
            "apoyos":[{"fuente":"Cv","cita":"Resumen: desarrollo con C#, ASP.NET Core, Entity Framework y Angular."}],"motivo":null},
            "preguntas":[{"pregunta":"¿Qué salario buscas?","tema":"Condiciones","estado":"Lista","respuesta":"A partir de 22.000 € brutos al año.",
            "apoyos":[{"fuente":"Perfil","cita":"Salario mínimo: 22.000 € brutos al año."}],"motivo":null},
            {"pregunta":"Cuéntame un error.","tema":"Errores","estado":"PreparalaTu","respuesta":null,"apoyos":[],"motivo":"No está en tus datos."}],
            "huecos":[{"requisito":"Docker","citaOferta":null,"estado":"PreparalaTu","respuesta":null,"apoyos":[],"motivo":"No está en tus datos."}],
            "tecnicas":[{"tema":"Angular","pregunta":"¿Qué es un signal?","respuesta":"Un valor reactivo."}],
            "ejercicios":[{"enunciado":"Un endpoint paginado.","pista":"Filtra en la consulta."}],
            "paraElEntrevistador":["¿Cómo es un día normal?","¿Cómo es la incorporación?","¿Qué esperáis a los seis meses?"],
            "ofertaLeida":false,"conCv":true,"hashCv":"aa","hashPerfil":"bb"},
            "archivo":{"rutaMarkdown":"Candidaturas/Semana 2026-11-30 (30 nov - 6 dic)/Entrevista_Ejemplo_Persona_Acme.md",
            "rutaPdf":"Candidaturas/Semana 2026-11-30 (30 nov - 6 dic)/Entrevista_Ejemplo_Persona_Acme.pdf","documentoId":12},
            "avisos":["Sin el texto de la oferta: las preguntas técnicas salen del puesto y del análisis."]}
            """.ReplaceLineEndings("");

        Assert.Equal(esperado,
            JsonSerializer.Serialize(vista, new JsonSerializerOptions(ComoLaApi) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }

    [Fact]
    public void ElResultado_SeLeeIgualQueSeGuardo_TambienSinArchivo()
    {
        var resultado = new ResultadoGuiaEntrevista(Guia(), null, ["No se ha podido guardar la guía en tu carpeta."]);

        var leido = JsonSerializer.Deserialize<ResultadoGuiaEntrevista>(JsonSerializer.Serialize(resultado, ComoLaApi), ComoLaApi)!;

        // Los records comparan las listas por referencia: se comparan otra vez serializados.
        Assert.Equal(JsonSerializer.Serialize(resultado, ComoLaApi), JsonSerializer.Serialize(leido, ComoLaApi));
        Assert.Null(leido.Archivo);
        Assert.Equal(EstadoRespuestaGuia.PreparalaTu, leido.Guia.Preguntas[1].Estado);
        // Un estado que no existe, o un número en vez del texto, no se lee.
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ApoyoGuiaDto>("""{"fuente":"Oferta","cita":"x"}""", ComoLaApi));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ApoyoGuiaDto>("""{"fuente":0,"cita":"x"}""", ComoLaApi));
    }
}
