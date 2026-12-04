using System.Globalization;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Importacion;
using RadarEmpleo.Services.Perfil;

namespace RadarEmpleo.Services.Agentes;

/// <summary>Lo que va al prompt de una candidatura (plan de la F14b: sin la empresa ni el enlace).</summary>
public sealed record CandidaturaParaPerfil(string Puesto, Encaje Encaje, EstadoCandidatura Estado, MotivoDescarte? Motivo,
    string? MotivoTexto, string? Pega);

/// <summary>
/// Monta el prompt de MejorarPerfil con su plantilla embebida y <see cref="PlantillaPrompt.RellenarPorSecciones"/>: el perfil
/// con cada línea numerada («12│ texto», como ExtraerRegistro; una línea en blanco es «12│») y las candidaturas más recientes,
/// una por línea. Pura salvo por las claves de los bloques.
/// </summary>
public static class PromptMejorarPerfil
{
    /// <summary>Cuántas candidaturas recientes se mandan como mucho.</summary>
    public const int MaximoCandidaturas = 60;

    /// <summary>Lo que ocupan como mucho las candidaturas en el prompt.</summary>
    public const int LargoCandidaturas = 15_000;

    /// <summary>
    /// Lo que ocupa como mucho el perfil numerado en el prompt: los 60.000 caracteres que la app puede guardar
    /// (<see cref="Curriculum.EscritorPerfil.MaximoCaracteres"/>) y sus números. Si no cabe, no se lanza.
    /// </summary>
    public const int LargoPerfil = 80_000;

    public const int LargoPuesto = 200, LargoMotivo = 200, LargoPega = 300;

    /// <summary>
    /// Cuántas líneas del perfil van numeradas: todas las de <see cref="DocumentoPerfil.Lineas"/> salvo la vacía que deja el
    /// último salto del archivo, que no es una línea de verdad.
    /// </summary>
    public static int Numeradas(DocumentoPerfil perfil) =>
        perfil.Lineas.Count > 1 && perfil.Lineas[^1].Texto.Length == 0 ? perfil.Lineas.Count - 1 : perfil.Lineas.Count;

    /// <summary>El perfil numerado como va al prompt, sin recortar: así quien llama puede medirlo antes.</summary>
    public static string PerfilNumerado(DocumentoPerfil perfil) => PlantillaPrompt.Normalizar(
        string.Join('\n', perfil.Lineas.Take(Numeradas(perfil))
            .Select((linea, i) => PartidorTextoLibre.Numerar(new LineaRegistro(i + 1, linea.Texto)).TrimEnd())),
        unaLinea: false, neutralizar: false);

    /// <summary>
    /// «- Puesto: … · Encaje: … · Estado: Descartada · Motivo: Salario (…) · Pega: …», en una sola línea y ya como entra en el
    /// prompt (sin invisibles y en NFKC), con cada texto recortado.
    /// </summary>
    public static string Linea(CandidaturaParaPerfil c)
    {
        var linea = $"- Puesto: {Campo(c.Puesto, LargoPuesto)} · Encaje: {ReglasEstado.Texto(c.Encaje)} · Estado: {ReglasEstado.Texto(c.Estado)}";
        if (c.Estado == EstadoCandidatura.Descartada && c.Motivo is { } motivo)
        {
            linea += $" · Motivo: {ReglasEstado.Texto(motivo)}";
            if (Campo(c.MotivoTexto, LargoMotivo) is { Length: > 0 } detalle) linea += $" ({detalle})";
        }
        return linea + $" · Pega: {(Campo(c.Pega, LargoPega) is { Length: > 0 } pega ? pega : "ninguna")}";
    }

    /// <param name="candidaturas">Las más recientes primero (como mucho <see cref="MaximoCandidaturas"/>).</param>
    /// <param name="total">Cuántas candidaturas hay en total.</param>
    /// <param name="nuevaClave">De dónde salen las claves de los bloques; por defecto, al azar (los tests ponen las suyas).</param>
    public static string Montar(DocumentoPerfil perfil, IReadOnlyList<CandidaturaParaPerfil> candidaturas, int total, Func<string>? nuevaClave = null)
    {
        // Solo las líneas enteras que caben: una candidatura nunca va cortada.
        var lineas = new List<string>();
        var medida = 0;
        foreach (var linea in candidaturas.Take(MaximoCandidaturas).Select(Linea))
        {
            if (medida + linea.Length + 1 > LargoCandidaturas) break;
            lineas.Add(linea);
            medida += linea.Length + 1;
        }
        var lectura = lineas.Count == total ? $"todas: {N(total)}"
            : lineas.Count < Math.Min(candidaturas.Count, MaximoCandidaturas)
                ? $"solo las {N(lineas.Count)} más recientes de {N(total)}: no caben más"
            : $"las {N(lineas.Count)} más recientes de {N(total)}";

        return PlantillaPrompt.RellenarPorSecciones(Prompts.Plantilla(DefinicionesTareas.MejorarPerfil), new Dictionary<string, DatoPrompt>
        {
            ["lecturaPerfil"] = new($"completo: {N(Numeradas(perfil))} líneas", 100),
            ["perfil"] = new(PerfilNumerado(perfil), LargoPerfil, UnaLinea: false),
            ["lecturaCandidaturas"] = new(lectura, 200),
            ["candidaturas"] = new(string.Join('\n', lineas), LargoCandidaturas, UnaLinea: false)
        }, nuevaClave);
    }

    /// <summary>Un texto ajeno en una línea, sin «·» (pasa a «-»: no puede simular otro campo) y recortado.</summary>
    private static string Campo(string? texto, int largo)
    {
        var limpio = PlantillaPrompt.Normalizar(texto, unaLinea: true, neutralizar: false).Replace('·', '-');
        return limpio.Length <= largo ? limpio : Textos.Recortar(limpio, largo - 1).TrimEnd() + "…";
    }

    private static string N(int numero) => numero.ToString(CultureInfo.InvariantCulture);
}
