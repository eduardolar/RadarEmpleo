using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace RadarEmpleo.Services.Curriculum;

/// <summary>
/// Lo que la propia app escribe en Curriculum, en memoria y por orden de llegada: la ruta relativa (con «/») y el hash
/// SHA-256 de lo que deja. Sirve para que la foto de una tarea que puede escribir (<see cref="Agentes.FotoCurriculum"/>) no
/// cuente como ajeno lo que ha hecho la app mientras tanto, pero solo si el archivo tiene exactamente ese contenido: así
/// Claude no puede colar otro en una ruta que la app ha usado. Cada escritor apunta el mismo hash dos veces: ANTES de
/// escribir, por si una foto se toma mientras escribe (vería el archivo nuevo sin apuntar), y otra vez DESPUÉS de que la
/// escritura salga bien, por si la foto se ha tomado entre el primer apunte y la escritura (la foto solo acepta lo apuntado
/// después de tomarla). Si la escritura falla, el primer apunte no casa con nada.
/// <para>
/// Lo apuntan <see cref="EscritorCandidaturas"/> (publicar una preparación), <see cref="DocumentoCorregidoService"/>
/// («Ya lo he corregido») y <see cref="ExportadorRadarMd"/> (<c>radar\*.md</c>). No hace falta en
/// <see cref="EscritorPerfil"/>: solo escribe con el bloqueo compartido, que una tarea de Claude tiene cogido mientras corre.
/// </para>
/// <para>
/// Vive solo en memoria (un singleton por proceso) y se pierde al reiniciar la API. No importa: solo sirve para comparar
/// con una foto del mismo proceso, y una tarea nunca sobrevive a un reinicio (al arrancar, lo que estaba en curso queda en
/// Error sin relanzarse, <see cref="Agentes.ProcesadorEjecuciones.RecuperarAsync"/>), así que no hay foto vieja que
/// comparar con apuntes perdidos. Lo que escriba otra copia de la API (otra ventana) a la vez no está aquí: la foto lo
/// cuenta como ajeno y la tarea queda en Error sin aplicar nada, que es el lado seguro.
/// </para>
/// </summary>
public sealed class EscriturasDeLaApp
{
    private readonly ConcurrentDictionary<string, (string Hash, long Vez)> _apuntadas = new(RutaSegura.Comparador);
    private long _vez;

    /// <summary>La marca de ahora: lo que se apunte después tendrá una mayor.</summary>
    public long Marca => Interlocked.Read(ref _vez);

    /// <summary>Apunta que la app va a dejar en <paramref name="rutaRelativa"/> un archivo con <paramref name="hash"/>.</summary>
    public void Apuntar(string rutaRelativa, string hash)
    {
        var vez = Interlocked.Increment(ref _vez);
        _apuntadas[rutaRelativa.Replace('\\', '/')] = (hash.ToLowerInvariant(), vez);
    }

    /// <summary>El hash de lo último que la app ha apuntado en esa ruta después de <paramref name="marca"/>, o null.</summary>
    public string? HashDesde(string rutaRelativa, long marca) =>
        _apuntadas.TryGetValue(rutaRelativa, out var apuntada) && apuntada.Vez > marca ? apuntada.Hash : null;

    /// <summary>SHA-256 en hexadecimal y minúsculas, como lo comparan la foto y los escritores.</summary>
    public static string Hash(ReadOnlySpan<byte> contenido) => Convert.ToHexStringLower(SHA256.HashData(contenido));

    /// <summary>Lo mismo, de un archivo (abierto sin impedir que otros lo lean o lo cambien).</summary>
    /// <exception cref="IOException">No se puede leer.</exception>
    public static string HashDe(string ruta)
    {
        using var flujo = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexStringLower(SHA256.HashData(flujo));
    }
}
