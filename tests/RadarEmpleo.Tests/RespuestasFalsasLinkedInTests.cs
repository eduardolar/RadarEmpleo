using System.Text.Json;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Documentos;
using RadarEmpleo.Tests.Api;

namespace RadarEmpleo.Tests;

/// <summary>
/// Las respuestas del ejecutor falso de la F16 (<c>datos-ejemplo/agentes/mejorar-linkedin.json</c> y
/// <c>mensaje-reclutador.json</c>): caben en su esquema, no pasan del presupuesto y sus frases de apoyo están letra a letra
/// en el CV de plantilla o en el perfil de ejemplo (todo inventado), salvo la propuesta que está para que la app la descarte.
/// </summary>
public class RespuestasFalsasLinkedInTests
{
    private static JsonDocument Ejemplo(string nombre) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(FabricaApi.CarpetaDatosEjemplo, "agentes", nombre + ".json")));

    private static JsonElement Esquema(DefinicionTarea definicion) => JsonDocument.Parse(Prompts.Esquema(definicion)).RootElement;

    /// <summary>El texto del CV de plantilla de <c>datos-ejemplo</c> y el perfil de ejemplo: las fuentes de los apoyos.</summary>
    private static string Fuentes()
    {
        using var docx = File.OpenRead(Path.Combine(FabricaApi.CarpetaDatosEjemplo, "Candidaturas", "plantillas", "CV_Ejemplo_Persona_NET_Plantilla.docx"));
        var cv = string.Join("\n", LectorDocx.Tramos(docx).Tramos.Select(t => t.Texto));
        return cv + "\n" + File.ReadAllText(FabricaApi.RutaPerfilEjemplo);
    }

    [Fact]
    public void MejorarLinkedIn_CabeEnElEsquemaYSusApoyosEstanEnElCvOEnElPerfil()
    {
        using var ejemplo = Ejemplo("mejorar-linkedin");
        var raiz = ejemplo.RootElement;
        var salida = raiz.GetProperty("salida");

        Assert.Equal("Ok", raiz.GetProperty("modo").GetString());
        Assert.InRange(raiz.GetProperty("costeUsd").GetDecimal(), 0.01m, DefinicionesTareas.MejorarLinkedIn.PresupuestoUsd);
        Assert.Empty(FueraDelEsquema(salida, Esquema(DefinicionesTareas.MejorarLinkedIn), "salida"));

        var propuestas = salida.GetProperty("propuestas").EnumerateArray().ToList();
        Assert.Equal(["Titular", "AcercaDe", "Aptitud", "Aptitud"], propuestas.Select(p => p.GetProperty("apartado").GetString()));
        // Cada «después», dentro del largo de LinkedIn de su apartado (el esquema solo pone el mayor).
        Assert.All(propuestas, p => Assert.InRange(p.GetProperty("despues").GetString()!.Length, 1, LargoDe(p.GetProperty("apartado").GetString()!)));
        var fuentes = Fuentes();
        Assert.All(propuestas.SelectMany(p => p.GetProperty("apoyos").EnumerateArray()), apoyo => Assert.Contains(apoyo.GetString()!, fuentes));
        // La última trae una cifra que no está en ninguna fuente: es la que la app tiene que descartar.
        Assert.Equal("Azure (2 años)", propuestas[^1].GetProperty("despues").GetString());
        Assert.DoesNotContain("2 años", fuentes);
    }

    [Fact]
    public void MensajeReclutador_CabeEnElEsquemaSaludaSinNombreYSusApoyosEstanEnElCvOEnElPerfil()
    {
        using var ejemplo = Ejemplo("mensaje-reclutador");
        var raiz = ejemplo.RootElement;
        var salida = raiz.GetProperty("salida");

        Assert.Equal("Ok", raiz.GetProperty("modo").GetString());
        Assert.InRange(raiz.GetProperty("costeUsd").GetDecimal(), 0.01m, DefinicionesTareas.MensajeReclutador.PresupuestoUsd);
        Assert.Empty(FueraDelEsquema(salida, Esquema(DefinicionesTareas.MensajeReclutador), "salida"));
        Assert.StartsWith("Hola: ", salida.GetProperty("nota").GetString());
        Assert.StartsWith("Hola:\n", salida.GetProperty("mensaje").GetString());
        var fuentes = Fuentes();
        Assert.All(salida.GetProperty("apoyos").EnumerateArray(), apoyo => Assert.Contains(apoyo.GetString()!, fuentes));
    }

    [Fact]
    public void ElComprobadorDeEsquemas_CazaLoQueNoCabe()
    {
        var esquema = Esquema(DefinicionesTareas.MensajeReclutador);
        using var mal = JsonDocument.Parse($$"""{"nota":"{{new string('a', 201)}}","mensaje":"","apoyos":[1],"asunto":"x"}""");

        Assert.Equal(["salida.asunto: no está en el esquema", "salida.nota: más de 200", "salida.mensaje: menos de 1", "salida.apoyos[0]: no es string"],
            FueraDelEsquema(mal.RootElement, esquema, "salida"));
    }

    private static int LargoDe(string apartado) => apartado switch
    {
        "Titular" => LimitesLinkedIn.LargoTitular,
        "AcercaDe" => LimitesLinkedIn.LargoAcercaDe,
        "Aptitud" => LimitesLinkedIn.LargoAptitud,
        _ => LimitesLinkedIn.LargoTextoPuesto
    };

    /// <summary>
    /// Lo que no cabe en el esquema, con lo que usan los de <c>prompts/</c>: type, enum, required, additionalProperties,
    /// properties, items, minLength, maxLength, maxItems y minimum.
    /// </summary>
    private static List<string> FueraDelEsquema(JsonElement valor, JsonElement esquema, string ruta)
    {
        var fallos = new List<string>();
        if (esquema.TryGetProperty("type", out var tipo))
        {
            var tipos = tipo.ValueKind == JsonValueKind.Array ? tipo.EnumerateArray().Select(t => t.GetString()!).ToList() : [tipo.GetString()!];
            if (!tipos.Contains(Tipo(valor))) return [$"{ruta}: no es {string.Join(" ni ", tipos)}"];
        }
        if (esquema.TryGetProperty("enum", out var valores) && !valores.EnumerateArray().Any(v => JsonElement.DeepEquals(v, valor)))
            fallos.Add($"{ruta}: no es uno de los del enum");
        switch (valor.ValueKind)
        {
            case JsonValueKind.Object:
                var propiedades = esquema.GetProperty("properties");
                foreach (var campo in valor.EnumerateObject().Where(c => !propiedades.TryGetProperty(c.Name, out _)))
                    fallos.Add($"{ruta}.{campo.Name}: no está en el esquema");
                foreach (var requerido in esquema.GetProperty("required").EnumerateArray().Select(r => r.GetString()!).Where(r => !valor.TryGetProperty(r, out _)))
                    fallos.Add($"{ruta}.{requerido}: falta");
                foreach (var campo in valor.EnumerateObject().Where(c => propiedades.TryGetProperty(c.Name, out _)))
                    fallos.AddRange(FueraDelEsquema(campo.Value, propiedades.GetProperty(campo.Name), $"{ruta}.{campo.Name}"));
                break;
            case JsonValueKind.Array:
                if (esquema.TryGetProperty("maxItems", out var maximo) && valor.GetArrayLength() > maximo.GetInt32()) fallos.Add($"{ruta}: más de {maximo}");
                var i = 0;
                foreach (var elemento in valor.EnumerateArray()) fallos.AddRange(FueraDelEsquema(elemento, esquema.GetProperty("items"), $"{ruta}[{i++}]"));
                break;
            case JsonValueKind.String:
                var largo = valor.GetString()!.Length;
                if (esquema.TryGetProperty("maxLength", out var maxLength) && largo > maxLength.GetInt32()) fallos.Add($"{ruta}: más de {maxLength}");
                if (esquema.TryGetProperty("minLength", out var minLength) && largo < minLength.GetInt32()) fallos.Add($"{ruta}: menos de {minLength}");
                break;
            case JsonValueKind.Number:
                if (esquema.TryGetProperty("minimum", out var minimo) && valor.GetDecimal() < minimo.GetDecimal()) fallos.Add($"{ruta}: menos de {minimo}");
                break;
        }
        return fallos;
    }

    private static string Tipo(JsonElement valor) => valor.ValueKind switch
    {
        JsonValueKind.Object => "object",
        JsonValueKind.Array => "array",
        JsonValueKind.String => "string",
        JsonValueKind.Number => valor.TryGetInt64(out _) ? "integer" : "number",
        JsonValueKind.True or JsonValueKind.False => "boolean",
        _ => "null"
    };
}
