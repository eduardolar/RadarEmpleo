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
    /// Recibe el texto actual decodificado SIN quitar el BOM (si el archivo lo tiene, el texto empieza por «\uFEFF») y
    /// devuelve el nuevo, que se escribe tal cual: lo que no cambie sale con los mismos bytes. Si el archivo empezaba por
    /// un BOM y el resultado no, se le vuelve a poner. Sus excepciones salen tal cual.
    /// </param>
    /// <exception cref="ReglaNegocioException">
    /// Claude está trabajando, el perfil ha cambiado, no es un archivo que la app pueda sustituir (no UTF-8, solo
    /// lectura, enlace), el resultado no vale (vacío o demasiado largo) o no se ha podido copiar o escribir. En todos
    /// estos casos el archivo se queda como estaba.
    /// </exception>
    /// <returns>
    /// Cómo ha quedado. Si después de sustituirlo no se puede comprobar, NO lanza (ya está guardado): lo dice
    /// <see cref="PerfilGuardado.Comprobacion"/>.
    /// </returns>
    Task<PerfilGuardado> GuardarAsync(string hashLeido, Func<string, string> transformar);

    /// <summary>
    /// Borra de la raíz de Curriculum (sin bajar a subcarpetas) los temporales «perfil-busqueda.md.&lt;32 hex&gt;.tmp»
    /// de más de 10 minutos que dejó un guardado cortado (la API se cerró a medias). Nunca lanza.
    /// </summary>
    /// <returns>Cuántos ha borrado.</returns>
    int LimpiarTemporalesHuerfanos();
}

/// <summary>Cómo ha quedado el perfil después de guardar. Si se devuelve, el archivo ya está sustituido (o no hacía falta).</summary>
/// <param name="Hash">
/// SHA-256 del archivo: el de lo escrito, salvo con <see cref="ComprobacionPerfil.Distinto"/>, que es el de lo que se ha
/// leído después (lo que hay ahora en el disco).
/// </param>
/// <param name="Copia">Nombre (sin ruta) de la copia del original; null si no había nada que cambiar y no se ha escrito.</param>
/// <param name="Comprobacion">Qué ha dado volver a leer el archivo después de sustituirlo.</param>
public sealed record PerfilGuardado(string Hash, string? Copia, ComprobacionPerfil Comprobacion = ComprobacionPerfil.Comprobado)
{
    /// <summary>¿Se ha vuelto a leer del disco y es exactamente lo escrito?</summary>
    public bool Comprobado => Comprobacion == ComprobacionPerfil.Comprobado;
}

/// <summary>
/// Lo que da la relectura después de sustituir el perfil. Ninguno de los tres es «no se ha guardado»: eso sale siempre
/// como excepción y con el archivo sin tocar.
/// </summary>
public enum ComprobacionPerfil
{
    /// <summary>Leído otra vez del disco, es lo que se escribió.</summary>
    Comprobado,
    /// <summary>Guardado, pero no se ha dejado leer después (otro programa lo tiene abierto): no se ha podido comprobar.</summary>
    NoSeDejaLeer,
    /// <summary>Guardado, pero al leerlo ya es otra cosa: otro programa lo ha cambiado justo después.</summary>
    Distinto
}

/// <summary>
/// Los códigos fijos de los 409 al guardar el perfil (la extensión <c>codigo</c> del ProblemDetails): el front decide con
/// ellos qué hacer con lo que Eduardo ha escrito, sin depender del texto del mensaje.
/// </summary>
public static class CodigosPerfil
{
    /// <summary>El archivo ya no es el que se leyó (o lo han borrado): hay que volver a leerlo.</summary>
    public const string Cambiado = "PerfilCambiado";

    /// <summary>Claude (o la tarea de los lunes, o /empleo) tiene el bloqueo: se puede volver a guardar luego.</summary>
    public const string Ocupado = "PerfilOcupado";

    /// <summary>No se ha guardado por el archivo o por lo escrito (60.000, solo lectura, enlace, no UTF-8, sin copia…): se conserva lo escrito.</summary>
    public const string NoGuardable = "PerfilNoGuardable";

    /// <summary>SÍ se ha guardado, pero no se ha podido volver a leer para comprobarlo.</summary>
    public const string GuardadoSinComprobar = "GuardadoSinComprobar";
}

/// <summary>Dónde van las copias del perfil. Va aparte de las opciones de la API porque Services no referencia a Api.</summary>
/// <param name="CarpetaCopias">Carpeta de las copias (<c>%LOCALAPPDATA%\RadarEmpleo\copias\perfil</c>); en los tests, una temporal.</param>
public sealed record OpcionesEscritorPerfil(string CarpetaCopias);
