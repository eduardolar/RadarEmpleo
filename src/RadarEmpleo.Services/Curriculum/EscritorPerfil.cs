using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;

namespace RadarEmpleo.Services.Curriculum;

/// <summary>
/// Guarda <c>perfil-busqueda.md</c>, el único archivo original de Eduardo que la app escribe. Todo está pensado para no
/// perder nunca su texto: solo escribe si el archivo sigue siendo el que se leyó (por su hash), mientras nadie usa
/// Claude (<see cref="BloqueoCompartido"/>), después de dejar una copia del original fuera de Curriculum
/// (<see cref="CopiasPerfil"/>), y sustituyéndolo de una vez desde un temporal, para que nadie lo lea a medias. Lo que no
/// puede sustituir sin riesgo (otra codificación, solo lectura, un enlace) no lo toca. El semáforo hace que los
/// guardados vayan de uno en uno: por eso es un singleton. Al log solo van hashes y el nombre de la copia, nunca texto.
/// </summary>
public sealed partial class EscritorPerfil : IEscritorPerfil
{
    /// <summary>Lo máximo que puede ocupar el perfil después de guardarlo, en caracteres.</summary>
    public const int MaximoCaracteres = 60_000;

    public const string MensajeClaudeTrabajando =
        "El equipo /empleo está usando tu perfil ahora mismo. Espera a que termine (suele tardar unos minutos) y pulsa «Guardar» otra vez. No cierres esta página o perderás lo escrito.";
    public const string MensajeCambiado = "El perfil ha cambiado desde que lo abriste; se está leyendo de nuevo.";
    public const string MensajeSoloLectura =
        $"{RutasCurriculum.ArchivoPerfil} está marcado como de solo lectura y la app no lo puede guardar. Quítale esa marca (en las propiedades del archivo) y vuelve a intentarlo.";
    public const string MensajeEnlace =
        $"{RutasCurriculum.ArchivoPerfil} es un enlace a otro archivo (o tiene más de un nombre en el disco) y la app no lo toca. Cámbialo a mano.";
    public const string MensajeVacio = "El perfil se quedaría vacío. No se ha guardado nada.";
    public const string MensajeDemasiadoLargo = "El perfil pasaría de 60.000 caracteres. Acórtalo y vuelve a guardar; no se ha guardado nada.";
    public const string MensajeCaracteresNoValidos = "El texto tiene caracteres que no se pueden guardar. Quítalos y vuelve a intentarlo; no se ha guardado nada.";
    public const string MensajeSinCopia = "No se ha podido hacer la copia de seguridad del perfil, así que no se ha guardado nada. Vuelve a intentarlo en un momento.";
    public const string MensajeNoGuardado =
        "No se ha podido guardar el perfil: puede que esté abierto en otro programa. No se ha cambiado nada; vuelve a intentarlo en un momento.";

    /// <summary>El BOM tal como queda en el texto decodificado sin quitarlo.</summary>
    private const string Bom = "\uFEFF";

    private static readonly TimeSpan PausaSustituir = TimeSpan.FromMilliseconds(100);
    private const int IntentosSustituir = 5;

    /// <summary>Cuántas veces se intenta volver a leer el perfil recién sustituido si no se deja.</summary>
    public const int IntentosReleer = 3;

    private readonly RutasCurriculum _rutas;
    private readonly BloqueoCompartido _bloqueo;
    private readonly CopiasPerfil _copias;
    private readonly IClock _reloj;
    private readonly ILogger<EscritorPerfil> _registro;
    private readonly Func<string, Task<byte[]>> _releer;
    private readonly SemaphoreSlim _turno = new(1, 1);

    /// <param name="releer">Cómo se vuelve a leer el perfil recién sustituido para comprobarlo. Por defecto, del disco; solo cambia en los tests.</param>
    public EscritorPerfil(RutasCurriculum rutas, BloqueoCompartido bloqueo, CopiasPerfil copias, IClock reloj, ILogger<EscritorPerfil> registro,
        Func<string, Task<byte[]>>? releer = null)
    {
        _releer = releer ?? LeerAsync;
        _rutas = rutas;
        _bloqueo = bloqueo;
        _copias = copias;
        _reloj = reloj;
        _registro = registro;
    }

    // El patrón exacto de Escribir («perfil-busqueda.md.<guid N>.tmp»): en la raíz de Curriculum no se borra nada más.
    [GeneratedRegex(@"^perfil-busqueda\.md\.[0-9a-f]{32}\.tmp$", RegexOptions.CultureInvariant)]
    private static partial Regex TemporalHuerfano();

    /// <summary>Lo que se dice con <see cref="ComprobacionPerfil.NoSeDejaLeer"/>: guardado, pero sin poder volver a leerlo.</summary>
    public static string MensajeGuardadoSinPoderLeerlo(string copia) =>
        $"Se ha guardado el perfil, pero no se ha podido volver a leer para comprobarlo: puede que esté abierto en otro programa. Lo que había antes de guardar está en la copia {copia} (carpeta de copias del perfil).";

    /// <summary>Lo que se dice con <see cref="ComprobacionPerfil.Distinto"/>: guardado, pero otro lo ha cambiado justo después.</summary>
    public static string MensajeGuardadoPeroCambiado(string copia) =>
        $"Se ha guardado, pero otro programa ha cambiado el perfil justo después y puede que tu cambio ya no esté. Revisa la sección; si falta, escríbelo otra vez. Lo que había antes de guardar está en la copia {copia} (carpeta de copias del perfil).";

    public async Task<PerfilGuardado> GuardarAsync(string hashLeido, Func<string, string> transformar)
    {
        ArgumentNullException.ThrowIfNull(hashLeido);
        ArgumentNullException.ThrowIfNull(transformar);
        if (!_rutas.HayCarpeta || _rutas.Perfil is not { } ruta) throw new ReglaNegocioException(RutasCurriculum.MensajeSinCarpeta);

        await _turno.WaitAsync();
        try
        {
            // Mientras Claude trabaja (o la tarea de los lunes, o /empleo) el perfil no se toca: lo están leyendo.
            var ahora = _reloj.AhoraUtc;
            using var bloqueo = _bloqueo.Intentar(BloqueoEjecucion.DeGuardarPerfil(Environment.ProcessId, ahora), ahora);
            if (!bloqueo.Cogido) throw new ReglaNegocioException(MensajeClaudeTrabajando, CodigosPerfil.Ocupado);
            return await GuardarConTurnoAsync(ruta, hashLeido, transformar);
        }
        finally
        {
            _turno.Release();
        }
    }

    public int LimpiarTemporalesHuerfanos()
    {
        var carpeta = _rutas.Carpeta;
        if (!_rutas.HayCarpeta || carpeta is null) return 0;

        // Mismo turno que el guardado: así nunca se borra el temporal de uno que está escribiendo.
        _turno.Wait();
        try
        {
            var limite = _reloj.AhoraUtc - ExportadorRadarMd.EdadTemporalHuerfano;
            var borrados = 0;
            foreach (var archivo in new DirectoryInfo(carpeta).EnumerateFiles($"{RutasCurriculum.ArchivoPerfil}.*.tmp"))
            {
                if (!TemporalHuerfano().IsMatch(archivo.Name) || archivo.LastWriteTimeUtc > limite) continue;
                try
                {
                    archivo.Delete();
                    borrados++;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    _registro.LogWarning("No se ha podido borrar un temporal del perfil: {Archivo}.", archivo.Name);
                }
            }
            if (borrados > 0) _registro.LogInformation("Borrados {Borrados} temporales huérfanos del perfil.", borrados);
            return borrados;
        }
        catch (Exception error)
        {
            _registro.LogError("No se han podido revisar los temporales del perfil ({Error}).", error.GetType().Name);
            return 0;
        }
        finally
        {
            _turno.Release();
        }
    }

    private async Task<PerfilGuardado> GuardarConTurnoAsync(string ruta, string hashLeido, Func<string, string> transformar)
    {
        var leidos = await LeerAsync(ruta);
        var hashAntes = TextoCurriculum.Hash(leidos);
        if (hashAntes != hashLeido) throw new ReglaNegocioException(MensajeCambiado, CodigosPerfil.Cambiado);

        ExigirSustituible(ruta);
        var texto = TextoCurriculum.DecodificarUtf8(leidos)
            ?? throw new ReglaNegocioException(TextoCurriculum.MensajePerfilNoUtf8);

        var nuevo = transformar(texto);
        if (string.IsNullOrWhiteSpace(nuevo?.Replace(Bom, ""))) throw new ReglaNegocioException(MensajeVacio);
        // El texto va y vuelve con su BOM dentro y sus finales de línea: aquí no se toca ninguno. Solo si el archivo
        // empezaba por un BOM y transformar lo ha perdido, se le vuelve a poner.
        if (texto.StartsWith(Bom, StringComparison.Ordinal) && !nuevo.StartsWith(Bom, StringComparison.Ordinal)) nuevo = Bom + nuevo;
        if (nuevo.Length > MaximoCaracteres) throw new ReglaNegocioException(MensajeDemasiadoLargo);
        var nuevos = TextoCurriculum.CodificarUtf8(nuevo) ?? throw new ReglaNegocioException(MensajeCaracteresNoValidos);
        var hashNuevo = TextoCurriculum.Hash(nuevos);
        // Nada que cambiar: ni se escribe ni se gasta una de las copias.
        if (hashNuevo == hashAntes) return new PerfilGuardado(hashAntes, null);

        string copia;
        try
        {
            copia = _copias.Guardar(leidos, hashAntes, _reloj.AhoraUtc);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _registro.LogError("No se ha podido copiar el perfil {Hash} antes de guardarlo ({Error}): no se escribe.", hashAntes, error.GetType().Name);
            throw new ReglaNegocioException(MensajeSinCopia);
        }

        await SustituirAsync(ruta, nuevos, hashAntes);

        // A partir de aquí el perfil YA está sustituido: lo que pase al comprobarlo no es «no se ha guardado» y no lanza.
        var hashEscrito = await ReleerHashAsync(ruta);
        if (hashEscrito is null)
        {
            _registro.LogWarning("Perfil guardado, pero no se deja leer para comprobarlo: antes {HashAntes}, escrito {HashNuevo}, copia {Copia}.",
                hashAntes, hashNuevo, copia);
            return new PerfilGuardado(hashNuevo, copia, ComprobacionPerfil.NoSeDejaLeer);
        }
        if (hashEscrito != hashNuevo)
        {
            // Alguien lo ha cambiado justo después (o el disco miente): se devuelve el hash de lo que hay ahora.
            _registro.LogError("Perfil guardado, pero al leerlo es otro: antes {HashAntes}, escrito {HashNuevo}, leído {HashEscrito}, copia {Copia}.",
                hashAntes, hashNuevo, hashEscrito, copia);
            return new PerfilGuardado(hashEscrito, copia, ComprobacionPerfil.Distinto);
        }

        _registro.LogInformation("Perfil guardado: antes {HashAntes}, ahora {HashNuevo}, copia {Copia}.", hashAntes, hashNuevo, copia);
        return new PerfilGuardado(hashNuevo, copia);
    }

    /// <summary>
    /// El hash del perfil leído otra vez del disco, con unos reintentos si no se deja leer (un antivirus o un editor que lo
    /// abren justo al cambiar); null si no se deja ninguna de las veces.
    /// </summary>
    private async Task<string?> ReleerHashAsync(string ruta)
    {
        for (var intento = 1; ; intento++)
        {
            try
            {
                return TextoCurriculum.Hash(await _releer(ruta));
            }
            catch (Exception error) when (error is ReglaNegocioException or IOException or UnauthorizedAccessException)
            {
                if (intento >= IntentosReleer) return null;
                await Task.Delay(PausaSustituir);
            }
        }
    }

    /// <summary>
    /// Escribe un temporal al lado (misma carpeta, mismo disco: moverlo es un cambio de nombre), lo deja en el disco y,
    /// si el perfil sigue siendo el de antes, lo pone en su sitio de una vez. El temporal nunca se queda.
    /// </summary>
    private async Task SustituirAsync(string ruta, byte[] nuevos, string hashAntes)
    {
        var temporal = $"{ruta}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var flujo = new FileStream(temporal, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await flujo.WriteAsync(nuevos);
                flujo.Flush(flushToDisk: true);
            }

            // Entre la primera lectura y ahora ha pasado la copia: si Eduardo lo ha guardado a mano entre medias, manda lo suyo.
            if (TextoCurriculum.Hash(await LeerAsync(ruta)) != hashAntes) throw new ReglaNegocioException(MensajeCambiado, CodigosPerfil.Cambiado);
            ExigirSustituible(ruta);

            // Entre esta comprobación y el cambio de nombre queda una ventana de microsegundos que no se puede cerrar sin
            // bloquear el archivo: si alguien lo guarda justo ahí, lo suyo se pisa (y NO está en la copia, que es de antes).
            // La relectura de después no lo detecta. Se acepta: el bloqueo compartido deja fuera a Claude y solo queda
            // Eduardo guardando a mano en ese instante.
            // Además, el archivo nuevo es otro: no hereda del anterior ni la fecha de creación, ni los permisos propios
            // (toma los de la carpeta), ni las marcas de oculto o archivo, ni los flujos alternativos de datos.
            await MoverAsync(temporal, ruta);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _registro.LogWarning("No se ha podido sustituir el perfil {Hash} ({Error}): se queda como estaba.", hashAntes, error.GetType().Name);
            throw new ReglaNegocioException(MensajeNoGuardado);
        }
        finally
        {
            BorrarTemporal(temporal);
        }
    }

    /// <summary>
    /// Pone el temporal en el sitio del perfil, con unos reintentos: alguien que lo esté leyendo justo entonces sin
    /// compartir el borrado (un editor, un antivirus) lo impide un momento.
    /// </summary>
    private static async Task MoverAsync(string temporal, string destino)
    {
        for (var intento = 1; ; intento++)
        {
            try
            {
                File.Move(temporal, destino, overwrite: true);
                return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException && intento < IntentosSustituir)
            {
                await Task.Delay(PausaSustituir);
            }
        }
    }

    private void BorrarTemporal(string temporal)
    {
        try
        {
            File.Delete(temporal);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Se queda para la limpieza del arranque (LimpiarTemporalesHuerfanos).
            _registro.LogWarning("No se ha podido borrar el temporal del perfil ({Error}).", error.GetType().Name);
        }
    }

    private static Task<byte[]> LeerAsync(string ruta) => TextoCurriculum.LeerBytesAsync(ruta, RutasCurriculum.ArchivoPerfil);

    /// <summary>
    /// Sustituir el archivo solo es seguro si es un archivo normal: con un enlace se cambiaría el enlace por un archivo
    /// (y el de verdad se quedaría sin tocar), y con más de un nombre en el disco, los otros nombres seguirían con el
    /// texto viejo. Uno de solo lectura lo ha marcado alguien para que no se toque.
    /// </summary>
    /// <exception cref="ReglaNegocioException">No es un archivo que se pueda sustituir.</exception>
    private static void ExigirSustituible(string ruta)
    {
        FileInfo info;
        try
        {
            info = new FileInfo(ruta);
            // Lo han borrado o cambiado de nombre entre medias (sin esto, sus atributos «-1» parecerían solo lectura).
            if (!info.Exists) throw new ReglaNegocioException(MensajeCambiado, CodigosPerfil.Cambiado);
            if (IdentidadArchivo.EsEnlace(info)) throw new ReglaNegocioException(MensajeEnlace);
            if (info.Attributes.HasFlag(FileAttributes.ReadOnly)) throw new ReglaNegocioException(MensajeSoloLectura);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new ReglaNegocioException(MensajeNoGuardado);
        }

        // Los enlaces duros solo se saben contar en Windows (donde corre la app); si ahí no se puede, no se escribe.
        if (!OperatingSystem.IsWindows()) return;
        var identidad = IdentidadArchivo.Leer(ruta) ?? throw new ReglaNegocioException(MensajeNoGuardado);
        if (identidad.Enlaces > 1) throw new ReglaNegocioException(MensajeEnlace);
    }
}
