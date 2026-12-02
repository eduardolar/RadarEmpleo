using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Curriculum;

/// <summary>
/// Lo ÚNICO que escribe un archivo original de Eduardo: <c>perfil-busqueda.md</c> (F14). Va aparte de
/// <see cref="ILectorCurriculum"/>, que sigue siendo de solo lectura, y de <see cref="IExportadorRadar"/>, que solo
/// escribe lo que la app genera en <c>radar\</c>.
/// </summary>
public interface IEscritorPerfil
{
    /// <summary>
    /// Cambia el perfil con <paramref name="transformar"/> solo si el archivo sigue siendo el que se leyó. Antes de
    /// escribir guarda una copia del original fuera de Curriculum; si algo falla antes de sustituirlo, no cambia nada.
    /// </summary>
    /// <param name="hashLeido">SHA-256 del perfil cuando se abrió (<see cref="TextoLeido.Hash"/>).</param>
    /// <param name="transformar">
    /// Recibe el texto actual decodificado SIN quitar el BOM (si el archivo lo tiene, el texto empieza por «﻿») y
    /// devuelve el nuevo, que se escribe tal cual: lo que no cambie sale con los mismos bytes. Si el archivo empezaba por
    /// un BOM y el resultado no, se le vuelve a poner. Sus excepciones salen tal cual.
    /// </param>
    /// <exception cref="ReglaNegocioException">
    /// Claude está trabajando, el perfil ha cambiado, no es un archivo que la app pueda sustituir (no UTF-8, solo
    /// lectura, enlace), el resultado no vale (vacío o demasiado largo) o no se ha podido copiar o escribir.
    /// </exception>
    Task<PerfilGuardado> GuardarAsync(string hashLeido, Func<string, string> transformar);

    /// <summary>
    /// Borra de la raíz de Curriculum (sin bajar a subcarpetas) los temporales «perfil-busqueda.md.&lt;32 hex&gt;.tmp»
    /// de más de 10 minutos que dejó un guardado cortado (la API se cerró a medias). Nunca lanza.
    /// </summary>
    /// <returns>Cuántos ha borrado.</returns>
    int LimpiarTemporalesHuerfanos();
}

/// <summary>Cómo ha quedado el perfil después de guardar.</summary>
/// <param name="Hash">SHA-256 del archivo tal como ha quedado.</param>
/// <param name="Copia">Nombre (sin ruta) de la copia del original; null si no había nada que cambiar y no se ha escrito.</param>
public sealed record PerfilGuardado(string Hash, string? Copia);

/// <summary>Dónde van las copias del perfil. Va aparte de las opciones de la API porque Services no referencia a Api.</summary>
/// <param name="CarpetaCopias">Carpeta de las copias (<c>%LOCALAPPDATA%\RadarEmpleo\copias\perfil</c>); en los tests, una temporal.</param>
public sealed record OpcionesEscritorPerfil(string CarpetaCopias);
