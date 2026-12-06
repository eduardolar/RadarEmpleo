using System.Text.Json;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;

namespace RadarEmpleo.Services.Agentes;

/// <summary>
/// Comprueba la salida de ResponderFormulario contra su esquema (<c>prompts/responder-formulario.schema.json</c>) y contra
/// los datos que se mandaron, sin BD ni reloj. Si no cumple el esquema (propiedades exactas, tipos y largos), toda la salida
/// es <see cref="MensajesEjecucion.SalidaNoValida"/>. Si lo cumple, cada pregunta queda así:
/// <list type="bullet">
/// <item>De un tema que contesta Eduardo (<see cref="ReglasFormulario.EsTemaSensible"/>): solo si la respuesta es literal una
/// de sus respuestas habituales, «Revísala» con esa y, como cita, su pregunta y su respuesta (para ver de cuál sale); si
/// no, «Necesita tu respuesta» aunque Claude conteste.</item>
/// <item>Si no, «Propuesta» solo si su <c>cita</c> (de 3 caracteres o más) está en su <c>fuente</c>; una cita que no está es
/// inventada: «Necesita tu respuesta».</item>
/// <item>Sin respuesta, sin fuente o sin cita, con <c>necesitaTuAyuda</c>, o sin contestar: «Necesita tu respuesta».</item>
/// </list>
/// La cita se busca como en <see cref="SalidaRevisar"/>: letra a letra tras dejar los dos textos en una línea, sin
/// invisibles, en NFKC y con los espacios seguidos como uno solo. El motivo siempre es un texto fijo de la app.
/// </summary>
public static class SalidaResponderFormulario
{
    public const int LargoRespuesta = 1000, LargoCita = 300, LargoMotivo = 300;

    public const string MotivoSensible = "Es un tema que contestas tú (salario, datos personales, permisos, consentimientos…).";
    public const string MotivoSinDatos = "No está en tus respuestas habituales, tu perfil ni tu CV.";
    public const string MotivoCitaNoEsta = "Claude no ha podido apoyar su respuesta en tus datos: contéstala tú.";
    public const string MotivoSinContestar = "Claude no la ha contestado.";

    private static readonly string[] CamposSalida = ["respuestas"];
    private static readonly string[] CamposRespuesta = ["numero", "respuesta", "fuente", "cita", "necesitaTuAyuda", "motivo"];

    private sealed record Leida(string? Respuesta, FuenteRespuesta? Fuente, string? Cita, bool NecesitaTuAyuda);

    /// <exception cref="ReglaNegocioException">La salida no cumple el esquema (<see cref="MensajesEjecucion.SalidaNoValida"/>).</exception>
    public static IReadOnlyList<RespuestaFormularioDto> Validar(JsonElement? salida, DatosResponderFormulario datos)
    {
        var leidas = Leer(salida) ?? throw new ReglaNegocioException(MensajesEjecucion.SalidaNoValida);
        return [.. datos.Preguntas.Select((pregunta, i) => Decidir(i + 1, pregunta, leidas.GetValueOrDefault(i + 1), datos))];
    }

    /// <summary>«Respuestas propuestas: 3. Revísalas: 1. Necesitan tu respuesta: 2.»</summary>
    public static string Resumen(IReadOnlyList<RespuestaFormularioDto> respuestas) =>
        $"Respuestas propuestas: {Contar(respuestas, EstadoRespuestaFormulario.Propuesta)}. " +
        $"Revísalas: {Contar(respuestas, EstadoRespuestaFormulario.Revisala)}. " +
        $"Necesitan tu respuesta: {Contar(respuestas, EstadoRespuestaFormulario.NecesitaTuRespuesta)}.";

    private static int Contar(IReadOnlyList<RespuestaFormularioDto> respuestas, EstadoRespuestaFormulario estado) =>
        respuestas.Count(r => r.Estado == estado);

    private static RespuestaFormularioDto Decidir(int numero, string pregunta, Leida? leida, DatosResponderFormulario datos)
    {
        RespuestaFormularioDto Necesita(string motivo) =>
            new(numero, pregunta, EstadoRespuestaFormulario.NecesitaTuRespuesta, null, null, null, motivo);

        if (ReglasFormulario.EsTemaSensible(pregunta))
        {
            // Solo lo que él mismo escribió, tal cual: Claude no elige ni retoca nada de estos temas.
            var suya = leida?.Respuesta is { } respuesta
                ? datos.Habituales.FirstOrDefault(h => SalidaRevisar.Comparable(h.Respuesta) == SalidaRevisar.Comparable(respuesta))
                : null;
            return suya is null
                ? Necesita(MotivoSensible)
                : new(numero, pregunta, EstadoRespuestaFormulario.Revisala, suya.Respuesta, FuenteRespuesta.RespuestasHabituales,
                    $"{suya.Pregunta}: {suya.Respuesta}", null);
        }
        if (leida is null) return Necesita(MotivoSinContestar);
        if (leida is not { NecesitaTuAyuda: false, Respuesta.Length: > 0, Fuente: { } fuente, Cita: { } cita }) return Necesita(MotivoSinDatos);
        var comparable = SalidaRevisar.Comparable(cita);
        if (comparable.EnumerateRunes().Count() < SalidaRevisar.LargoMinimoCita
            || !Fuente(fuente, datos).Any(texto => SalidaRevisar.Comparable(texto).Contains(comparable, StringComparison.Ordinal)))
            return Necesita(MotivoCitaNoEsta);
        return new(numero, pregunta, EstadoRespuestaFormulario.Propuesta, leida.Respuesta, fuente, comparable, null);
    }

    /// <summary>Los textos en los que puede estar la cita: cada respuesta habitual (con su pregunta), el perfil o el CV.</summary>
    private static IEnumerable<string> Fuente(FuenteRespuesta fuente, DatosResponderFormulario datos) => fuente switch
    {
        FuenteRespuesta.RespuestasHabituales => datos.Habituales.Select(h => $"{h.Pregunta}: {h.Respuesta}"),
        FuenteRespuesta.Perfil => [datos.Perfil],
        _ => datos.Cv is { } cv ? [cv] : []
    };

    /// <summary>Las respuestas por su número (la primera de cada uno; las de un número que no se preguntó no cuentan), o null.</summary>
    private static Dictionary<int, Leida>? Leer(JsonElement? salida)
    {
        if (salida is not { ValueKind: JsonValueKind.Object } objeto || SalidaRevisar.Campos(objeto, CamposSalida) is not { } campos
            || campos["respuestas"] is not { ValueKind: JsonValueKind.Array } lista || lista.GetArrayLength() > ReglasFormulario.MaximoPreguntas)
            return null;
        var leidas = new Dictionary<int, Leida>();
        try
        {
            foreach (var elemento in lista.EnumerateArray())
            {
                if (elemento.ValueKind != JsonValueKind.Object || SalidaRevisar.Campos(elemento, CamposRespuesta) is not { } c
                    || c["numero"].ValueKind != JsonValueKind.Number || !c["numero"].TryGetInt32(out var numero)
                    || numero is < 1 or > ReglasFormulario.MaximoPreguntas
                    || c["necesitaTuAyuda"].ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                    || !Texto(c["respuesta"], LargoRespuesta, out var respuesta) || !Texto(c["cita"], LargoCita, out var cita)
                    || !Texto(c["motivo"], LargoMotivo, out _) || !Fuente(c["fuente"], out var fuente))
                    return null;
                leidas.TryAdd(numero, new Leida(respuesta, fuente, cita, c["necesitaTuAyuda"].GetBoolean()));
            }
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            // Un sustituto suelto: ni el lector de JSON ni NFKC lo admiten.
            return null;
        }
        return leidas;
    }

    /// <summary>Null o un texto de hasta <paramref name="largo"/> caracteres Unicode; sin invisibles y sin espacios en los extremos.</summary>
    private static bool Texto(JsonElement elemento, int largo, out string? texto)
    {
        texto = null;
        if (elemento.ValueKind == JsonValueKind.Null) return true;
        if (elemento.ValueKind != JsonValueKind.String) return false;
        var crudo = elemento.GetString()!;
        if (crudo.EnumerateRunes().Count() > largo) return false;
        texto = Textos.QuitarInvisibles(crudo).Trim();
        return true;
    }

    /// <summary>Null o uno de los nombres exactos de <see cref="FuenteRespuesta"/>.</summary>
    private static bool Fuente(JsonElement elemento, out FuenteRespuesta? fuente)
    {
        fuente = null;
        if (elemento.ValueKind == JsonValueKind.Null) return true;
        if (elemento.ValueKind != JsonValueKind.String) return false;
        fuente = Enum.GetValues<FuenteRespuesta>().Where(f => f.ToString() == elemento.GetString()).Cast<FuenteRespuesta?>().FirstOrDefault();
        return fuente is not null;
    }
}
