using System.Text.Json;
using System.Text.RegularExpressions;

namespace RadarEmpleo.Tests;

/// <summary>
/// Comprueba un JSON contra la parte de JSON Schema que usan los esquemas de <c>prompts/</c> (type, enum, required,
/// additionalProperties, properties, items, minItems, maxItems, minLength, maxLength, minimum, maximum y pattern), para
/// ver en los tests que las respuestas de ejemplo de <c>datos-ejemplo/agentes</c> son algo que Claude podría devolver. Lo que
/// no sabe comprobar lo dice como error, para no dar por bueno un esquema que no entiende.
/// </summary>
public static class ValidadorEsquema
{
    private static readonly HashSet<string> Conocidas =
    [
        "type", "enum", "required", "additionalProperties", "properties", "items", "minItems", "maxItems", "minLength", "maxLength",
        "minimum", "maximum", "pattern"
    ];

    /// <summary>Los errores, uno por línea con su ruta («$.preguntas[2].tema: …»); vacía si lo cumple.</summary>
    public static IReadOnlyList<string> Errores(JsonElement esquema, JsonElement valor)
    {
        var errores = new List<string>();
        Comprobar(esquema, valor, "$", errores);
        return errores;
    }

    private static void Comprobar(JsonElement esquema, JsonElement valor, string ruta, List<string> errores)
    {
        foreach (var propiedad in esquema.EnumerateObject().Where(p => !Conocidas.Contains(p.Name)))
            errores.Add($"{ruta}: el validador no sabe comprobar «{propiedad.Name}».");

        if (esquema.TryGetProperty("type", out var tipo) && !TiposDe(tipo).Contains(Tipo(valor))
            && !(Tipo(valor) == "integer" && TiposDe(tipo).Contains("number")))
        {
            errores.Add($"{ruta}: es {Tipo(valor)} y tiene que ser {string.Join(" o ", TiposDe(tipo))}.");
            return;
        }
        if (esquema.TryGetProperty("enum", out var valores) && !valores.EnumerateArray().Any(v => JsonElement.DeepEquals(v, valor)))
            errores.Add($"{ruta}: {valor.GetRawText()} no es uno de {valores.GetRawText()}.");

        switch (valor.ValueKind)
        {
            case JsonValueKind.Object:
                ComprobarObjeto(esquema, valor, ruta, errores);
                break;
            case JsonValueKind.Array:
                var elementos = valor.EnumerateArray().ToList();
                if (esquema.TryGetProperty("minItems", out var minimo) && elementos.Count < minimo.GetInt32())
                    errores.Add($"{ruta}: tiene {elementos.Count} y el mínimo es {minimo.GetInt32()}.");
                if (esquema.TryGetProperty("maxItems", out var maximo) && elementos.Count > maximo.GetInt32())
                    errores.Add($"{ruta}: tiene {elementos.Count} y el máximo es {maximo.GetInt32()}.");
                if (esquema.TryGetProperty("items", out var items))
                    for (var i = 0; i < elementos.Count; i++) Comprobar(items, elementos[i], $"{ruta}[{i}]", errores);
                break;
            case JsonValueKind.String:
                var texto = valor.GetString()!;
                if (esquema.TryGetProperty("minLength", out var corto) && texto.Length < corto.GetInt32())
                    errores.Add($"{ruta}: tiene {texto.Length} caracteres y el mínimo es {corto.GetInt32()}.");
                if (esquema.TryGetProperty("maxLength", out var largo) && texto.Length > largo.GetInt32())
                    errores.Add($"{ruta}: tiene {texto.Length} caracteres y el máximo es {largo.GetInt32()}.");
                if (esquema.TryGetProperty("pattern", out var patron) && !Regex.IsMatch(texto, patron.GetString()!))
                    errores.Add($"{ruta}: no cumple {patron.GetString()}.");
                break;
            case JsonValueKind.Number:
                if (esquema.TryGetProperty("minimum", out var desde) && valor.GetDecimal() < desde.GetDecimal())
                    errores.Add($"{ruta}: es menor que {desde.GetDecimal()}.");
                if (esquema.TryGetProperty("maximum", out var hasta) && valor.GetDecimal() > hasta.GetDecimal())
                    errores.Add($"{ruta}: es mayor que {hasta.GetDecimal()}.");
                break;
        }
    }

    private static void ComprobarObjeto(JsonElement esquema, JsonElement valor, string ruta, List<string> errores)
    {
        var propiedades = esquema.TryGetProperty("properties", out var p) ? p : default;
        if (esquema.TryGetProperty("required", out var requeridas))
            foreach (var nombre in requeridas.EnumerateArray().Select(r => r.GetString()!).Where(n => !valor.TryGetProperty(n, out _)))
                errores.Add($"{ruta}: falta «{nombre}».");
        foreach (var propiedad in valor.EnumerateObject())
        {
            if (propiedades.ValueKind == JsonValueKind.Object && propiedades.TryGetProperty(propiedad.Name, out var suyo))
                Comprobar(suyo, propiedad.Value, $"{ruta}.{propiedad.Name}", errores);
            else if (esquema.TryGetProperty("additionalProperties", out var adicionales) && adicionales.ValueKind == JsonValueKind.False)
                errores.Add($"{ruta}: sobra «{propiedad.Name}».");
        }
    }

    private static string[] TiposDe(JsonElement tipo) =>
        tipo.ValueKind == JsonValueKind.Array ? [.. tipo.EnumerateArray().Select(t => t.GetString()!)] : [tipo.GetString()!];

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
