using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Curriculum;

/// <summary>
/// Acceso de SOLO LECTURA a la carpeta Curriculum. A propósito no tiene ningún método de escritura: lo
/// único que la app escribe ahí pasa por <see cref="IExportadorRadar"/> (el radar) y por <see cref="IEscritorPerfil"/> (el perfil).
/// </summary>
public interface ILectorCurriculum
{
    /// <summary>
    /// Lo que da <see cref="LeerHashAsync"/> cuando el archivo (o la carpeta Curriculum) no está: distinto de cualquier
    /// hash, así que borrar o renombrar el registro mientras trabaja un agente cuenta como cambio.
    /// </summary>
    const string HashAusente = "ausente";

    /// <summary>Texto completo del registro de candidaturas.</summary>
    /// <exception cref="ReglaNegocioException">Falta la carpeta o el registro, o no se puede leer.</exception>
    Task<string> LeerRegistroAsync(CancellationToken cancelacion = default);

    /// <summary>Texto completo del registro y su fecha de modificación (para el año de los rastreos «DD/MM»).</summary>
    /// <exception cref="ReglaNegocioException">Falta la carpeta o el registro, o no se puede leer.</exception>
    Task<TextoLeido> LeerRegistroConFechaAsync(CancellationToken cancelacion = default);

    /// <summary>Texto completo del perfil de búsqueda y su fecha de modificación.</summary>
    /// <exception cref="ReglaNegocioException">Falta la carpeta o el perfil, o no se puede leer.</exception>
    Task<TextoLeido> LeerPerfilAsync(CancellationToken cancelacion = default);

    /// <summary>
    /// SHA-256 (hexadecimal en minúsculas) de <c>ofertas-enviadas.md</c> o de <c>perfil-busqueda.md</c>, para
    /// saber si han cambiado mientras trabajaba un agente. <see cref="HashAusente"/> si el archivo o la carpeta
    /// configurada no están; null solo si no hay ninguna carpeta configurada.
    /// </summary>
    /// <exception cref="ReglaNegocioException">El archivo está pero no se puede leer (quien llama decide; no es «ausente»).</exception>
    Task<string?> LeerHashAsync(ArchivoVigilado archivo, CancellationToken cancelacion = default);

    /// <summary>
    /// Archivos .pdf y .docx que se pueden vincular: los sueltos de la raíz, los de cada
    /// <c>Candidaturas\Semana …\</c> y los de <c>Archivo\</c> hasta dos niveles. Salta los enlaces y
    /// <c>__pycache__</c>.
    /// </summary>
    /// <exception cref="ReglaNegocioException">Falta la carpeta Curriculum.</exception>
    IReadOnlyList<ArchivoDisponible> LeerDocumentosDisponibles();

    /// <summary>
    /// Abre un documento para leerlo sin bloquearlo y comprueba el archivo ya abierto
    /// (<see cref="RutaSegura.ComprobarAbierto"/>). Devuelve null si no hay carpeta, si el archivo no está o
    /// si no se puede abrir. Quien lo recibe cierra el flujo.
    /// </summary>
    /// <exception cref="ValidacionException">La ruta o el archivo abierto no son seguros (<see cref="RutaSegura"/>).</exception>
    DocumentoLeido? LeerDocumento(string rutaRelativa);

    /// <summary>
    /// Informes <c>rastreos\rastreo_*.md</c> de la tarea de los lunes, por nombre. Los <c>rastreo_*.json</c>
    /// (los generará la app en la F7) todavía no se leen: salen en <see cref="InformesRastreo.Json"/>. Sin
    /// carpeta <c>rastreos\</c>, todo vacío.
    /// </summary>
    /// <exception cref="ReglaNegocioException">Falta la carpeta Curriculum.</exception>
    Task<InformesRastreo> LeerInformesRastreoAsync(CancellationToken cancelacion = default);
}

/// <summary>Un informe de rastreo con su ruta dentro de Curriculum («rastreos/rastreo_2026-11-09.md»).</summary>
/// <param name="FechaModificacion">Última modificación del archivo (UTC), o null si no se sabe: con ella se sabe si lo
/// escribió una ejecución de la app (<see cref="Rastreos.ReglasInformeRastreo.EsDeLaEjecucion"/>).</param>
public sealed record InformeRastreoLeido(string RutaRelativa, string Texto, DateTime? FechaModificacion = null);

/// <summary>Lo que hay en <c>rastreos\</c>.</summary>
/// <param name="Json">Rutas de los <c>.json</c>, que se dejan sin leer.</param>
/// <param name="NoLeidos">Rutas de los <c>.md</c> que no se han podido abrir (en uso, sin permiso…).</param>
/// <param name="NoUtf8">Rutas de los <c>.md</c> que se abren pero no están en UTF-8: volver a buscar no lo arregla.</param>
public sealed record InformesRastreo(
    IReadOnlyList<InformeRastreoLeido> Informes,
    IReadOnlyList<string> Json,
    IReadOnlyList<string> NoLeidos,
    IReadOnlyList<string> NoUtf8);

/// <summary>Texto de un archivo de Curriculum con su fecha de modificación (UTC).</summary>
/// <param name="Hash">SHA-256 de los mismos bytes de los que sale <paramref name="Texto"/> (como <see cref="ILectorCurriculum.LeerHashAsync"/>).</param>
/// <param name="CaracteresUtf8">
/// Los caracteres del archivo como los cuenta <see cref="EscritorPerfil"/> (en UTF-8 y con el BOM), o null si no está en
/// UTF-8 (UTF-16 o UTF-32 con su BOM, que se leen pero la app no escribe).
/// </param>
public sealed record TextoLeido(string Texto, DateTime FechaModificacion, string Hash, int? CaracteresUtf8 = null);

/// <summary>Archivos de Curriculum que la app vigila mientras trabaja un agente (y entonces nunca escribe: <see cref="IEscritorPerfil"/> espera).</summary>
public enum ArchivoVigilado
{
    Registro,
    Perfil
}

/// <summary>Un archivo que se puede vincular.</summary>
/// <param name="RutaRelativa">Ruta dentro de Curriculum con «/».</param>
/// <param name="Carpeta">Carpeta que lo contiene, con «/» («» para la raíz).</param>
/// <param name="FechaModificacion">Última modificación (UTC).</param>
public sealed record ArchivoDisponible(string RutaRelativa, string NombreArchivo, string Carpeta, DateTime FechaModificacion);

/// <summary>Documento abierto para servirlo: el flujo es de solo lectura y lo cierra quien lo recibe.</summary>
/// <param name="RutaRelativa">La ruta real del archivo abierto, con «/» y las mayúsculas del disco.</param>
/// <param name="NombreArchivo">El nombre real del archivo abierto.</param>
public sealed record DocumentoLeido(Stream Contenido, string NombreArchivo, string TipoContenido, string RutaRelativa);
