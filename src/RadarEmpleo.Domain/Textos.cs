using System.Globalization;

namespace RadarEmpleo.Domain;

/// <summary>Utilidades de texto que no dependen de nada: las usan los prompts de los agentes y los servicios.</summary>
public static class Textos
{
    /// <summary>
    /// Los primeros <paramref name="largo"/> caracteres como mucho, sin partir un emoji (un par de sustitutos, una bandera,
    /// un tono de piel) ni una letra con sus marcas: corta donde empieza un elemento de texto.
    /// </summary>
    public static string Recortar(string texto, int largo)
    {
        if (texto.Length <= largo) return texto;
        var corte = 0;
        foreach (var inicio in StringInfo.ParseCombiningCharacters(texto))
        {
            if (inicio > largo) break;
            corte = inicio;
        }
        return texto[..corte];
    }
}
