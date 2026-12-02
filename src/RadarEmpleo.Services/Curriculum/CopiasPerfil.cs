using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace RadarEmpleo.Services.Curriculum;

/// <summary>
/// Las copias del perfil que se hacen justo antes de cada guardado, fuera de Curriculum (en la carpeta de datos de la
/// app, que los agentes no pueden leer). Se guardan las <see cref="Maximo"/> últimas. Se llaman
/// «perfil-busqueda_AAAAMMDDTHHMMSSmmmZ_&lt;8 hex del hash&gt;.md» (hora UTC). Una copia que no se termina de escribir o
/// de comprobar se borra: en la carpeta solo quedan copias enteras.
/// </summary>
public sealed partial class CopiasPerfil
{
    /// <summary>Cuántas copias se guardan.</summary>
    public const int Maximo = 30;

    private const string Prefijo = "perfil-busqueda_";
    private const int IntentosNombre = 100;

    private readonly string _carpeta;
    private readonly ILogger<CopiasPerfil> _registro;
    private readonly Func<string, byte[]> _releer;

    /// <param name="releer">Cómo se vuelve a leer la copia recién escrita para comprobarla. Por defecto, del disco; solo cambia en los tests.</param>
    public CopiasPerfil(OpcionesEscritorPerfil opciones, ILogger<CopiasPerfil> registro, Func<string, byte[]>? releer = null)
    {
        _releer = releer ?? File.ReadAllBytes;
        if (string.IsNullOrWhiteSpace(opciones.CarpetaCopias) || !Path.IsPathFullyQualified(opciones.CarpetaCopias))
            throw new ArgumentException("La carpeta de las copias del perfil tiene que ser una ruta completa.", nameof(opciones));
        _carpeta = opciones.CarpetaCopias;
        _registro = registro;
    }

    // Solo lo que esta clase ha podido crear: la rotación nunca borra otra cosa que haya en la carpeta.
    [GeneratedRegex(@"^perfil-busqueda_\d{8}T\d{9}Z_[0-9a-f]{8}(_\d{1,3})?\.md$", RegexOptions.CultureInvariant)]
    private static partial Regex NombreCopia();

    /// <summary>
    /// Guarda esos bytes en una copia nueva, la deja en el disco (<c>Flush(true)</c>), comprueba que se lee igual y borra
    /// las que sobran. Si la rotación falla, la copia vale igual. Si falla la escritura o la comprobación, la copia a
    /// medias se borra: no puede quedarse contando como una de las <see cref="Maximo"/> ni pasar por buena.
    /// </summary>
    /// <param name="hash">SHA-256 de <paramref name="bytes"/>.</param>
    /// <returns>El nombre de la copia, sin ruta.</returns>
    /// <exception cref="IOException">No se ha podido crear, escribir o comprobar la copia.</exception>
    /// <exception cref="UnauthorizedAccessException">No hay permiso para escribir en la carpeta.</exception>
    public string Guardar(byte[] bytes, string hash, DateTime ahoraUtc)
    {
        Directory.CreateDirectory(_carpeta);
        var (nombre, flujo) = Crear($"{Prefijo}{ahoraUtc.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture)}_{hash[..8]}");
        var ruta = Path.Combine(_carpeta, nombre);
        try
        {
            using (flujo)
            {
                flujo.Write(bytes);
                flujo.Flush(flushToDisk: true);
            }
            if (TextoCurriculum.Hash(_releer(ruta)) != hash)
                throw new IOException("La copia del perfil no se lee igual que se ha escrito.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            BorrarAMedias(ruta, nombre);
            throw;
        }

        Rotar(nombre);
        return nombre;
    }

    private void BorrarAMedias(string ruta, string nombre)
    {
        try
        {
            File.Delete(ruta);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _registro.LogWarning("No se ha podido borrar una copia del perfil que se quedó a medias: {Copia}.", nombre);
        }
    }

    /// <summary>Crea el archivo vacío sin pisar nunca otro: dos copias en el mismo milisegundo llevan «_2», «_3»…</summary>
    private (string Nombre, FileStream Flujo) Crear(string nombreSinExtension)
    {
        for (var intento = 1; ; intento++)
        {
            var nombre = intento == 1 ? $"{nombreSinExtension}.md" : $"{nombreSinExtension}_{intento}.md";
            try
            {
                return (nombre, new FileStream(Path.Combine(_carpeta, nombre), FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            }
            catch (IOException) when (intento < IntentosNombre && File.Exists(Path.Combine(_carpeta, nombre)))
            {
                // Ya hay una con ese nombre: se prueba el siguiente.
            }
        }
    }

    /// <summary>
    /// Deja las <see cref="Maximo"/> últimas: por la fecha de modificación del archivo (la que pone el disco al escribirlo)
    /// y, si coincide, por nombre. La recién hecha nunca se borra, aunque el reloj haya ido hacia atrás.
    /// </summary>
    private void Rotar(string recien)
    {
        try
        {
            var viejas = new DirectoryInfo(_carpeta).EnumerateFiles($"{Prefijo}*.md")
                .Where(f => NombreCopia().IsMatch(f.Name) && f.Name != recien)
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ThenByDescending(f => f.Name, StringComparer.Ordinal)
                .Skip(Maximo - 1)
                .ToList();
            foreach (var vieja in viejas)
            {
                try
                {
                    // En Windows, una marcada como de solo lectura no se deja borrar y se queda (con su aviso en el log);
                    // en Linux esa marca no impide borrarla.
                    vieja.Delete();
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    _registro.LogWarning("No se ha podido borrar una copia antigua del perfil: {Copia}.", vieja.Name);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _registro.LogWarning("No se han podido revisar las copias antiguas del perfil ({Error}).", error.GetType().Name);
        }
    }
}
