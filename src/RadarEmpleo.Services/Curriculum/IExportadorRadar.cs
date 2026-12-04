namespace RadarEmpleo.Services.Curriculum;

/// <summary>
/// Genera <c>radar\candidaturas.md</c> y <c>radar\envios.md</c>: lo único que la app genera en la carpeta Curriculum (aparte, solo guarda el
/// perfil cuando Eduardo lo edita: <see cref="IEscritorPerfil"/>). Se llama
/// después de guardar, fuera de la transacción: si falla, lo guardado sigue siendo válido.
/// </summary>
public interface IExportadorRadar
{
    /// <summary>
    /// Reescribe los dos archivos del radar con lo que hay en la BD, cada uno por su lado: si uno falla, el otro se
    /// escribe igual. Nunca lanza por un error de disco.
    /// </summary>
    /// <returns>True si los dos han quedado actualizados. False si no hay carpeta o ha fallado cualquiera.</returns>
    Task<bool> ExportarAsync();

    /// <summary>
    /// Borra de <c>radar\</c> (sin bajar a subcarpetas) los temporales «*.md.&lt;32 hex&gt;.tmp» de más de
    /// 10 minutos que dejó una exportación cortada (la API se cerró a medias). Nunca lanza.
    /// </summary>
    /// <returns>Cuántos ha borrado.</returns>
    int LimpiarTemporalesHuerfanos();
}
