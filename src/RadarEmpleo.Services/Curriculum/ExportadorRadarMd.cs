using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Curriculum;

/// <summary>
/// Escribe el radar como una tabla Markdown con una línea por candidatura, sin notas ni análisis, y
/// <c>radar\envios.md</c> con una línea por correo que ha salido (o que no se sabe si salió). Cada uno va a
/// un temporal y se mueve encima del archivo para que nadie lea nunca uno a medias. El semáforo hace que
/// las exportaciones vayan de una en una, y como cada una lee la BD dentro de su turno, la última deja
/// siempre lo más reciente. Por eso es un singleton.
/// </summary>
public sealed partial class ExportadorRadarMd : IExportadorRadar
{
    private const string SinDato = "—";

    /// <summary>Antigüedad a partir de la cual un temporal ya no puede ser de una exportación en curso.</summary>
    public static readonly TimeSpan EdadTemporalHuerfano = TimeSpan.FromMinutes(10);

    private static readonly UTF8Encoding Utf8SinBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly RutasCurriculum _rutas;
    private readonly IClock _reloj;
    private readonly ILogger<ExportadorRadarMd> _registro;
    private readonly EscriturasDeLaApp? _escrituras;
    private readonly SemaphoreSlim _turno = new(1, 1);

    public ExportadorRadarMd(IDbContextFactory<AppDbContext> factory, RutasCurriculum rutas, IClock reloj, ILogger<ExportadorRadarMd> registro,
        EscriturasDeLaApp? escrituras = null)
    {
        _escrituras = escrituras;
        _factory = factory;
        _rutas = rutas;
        _reloj = reloj;
        _registro = registro;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Espacios();

    // Lo que en una celda rompería la fila («|», y «\» para que «\|» no se deshaga) o formaría Markdown o HTML.
    [GeneratedRegex(@"[\\|\[\]<>`]")]
    private static partial Regex Escapables();

    // El mismo patrón que EscribirAsync («candidaturas.md.<guid N>.tmp» y «envios.md.<guid N>.tmp»).
    [GeneratedRegex(@"^[^\\/]+\.md\.[0-9a-f]{32}\.tmp$", RegexOptions.CultureInvariant)]
    private static partial Regex TemporalHuerfano();

    public async Task<bool> ExportarAsync()
    {
        if (!_rutas.HayCarpeta) return false;

        await _turno.WaitAsync();
        try
        {
            // Por separado: si uno no se puede escribir, el otro sí se actualiza.
            var candidaturas = await IntentarAsync("candidaturas", _rutas.Radar!, GenerarAsync);
            var envios = await IntentarAsync("envíos", _rutas.RadarEnvios!, GenerarEnviosAsync);
            return candidaturas && envios;
        }
        finally
        {
            _turno.Release();
        }
    }

    /// <summary>Genera y escribe un archivo del radar. Nunca lanza: si falla, lo dice en el log (sin la ruta) y da false.</summary>
    private async Task<bool> IntentarAsync(string nombre, string destino, Func<Task<string>> generar)
    {
        try
        {
            await EscribirAsync(destino, await generar());
            return true;
        }
        catch (Exception error)
        {
            // Lo que ha pedido el usuario ya está guardado: el radar no puede convertirlo en un error.
            _registro.LogError("No se ha podido escribir el radar de {Archivo} ({Fallo}).", nombre, DatosEnLog.Fallo(error));
            return false;
        }
    }

    public int LimpiarTemporalesHuerfanos()
    {
        var carpeta = _rutas.CarpetaRadar;
        if (!_rutas.HayCarpeta || carpeta is null || !Directory.Exists(carpeta)) return 0;

        // Mismo turno que la exportación: así nunca se borra el temporal de una que está escribiendo.
        _turno.Wait();
        try
        {
            var limite = _reloj.AhoraUtc - EdadTemporalHuerfano;
            var borrados = 0;
            foreach (var archivo in new DirectoryInfo(carpeta).EnumerateFiles())
            {
                if (!TemporalHuerfano().IsMatch(archivo.Name) || archivo.LastWriteTimeUtc > limite) continue;
                try
                {
                    archivo.Delete();
                    borrados++;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    _registro.LogWarning("No se ha podido borrar un temporal del radar: {Archivo}.", archivo.Name);
                }
            }
            if (borrados > 0) _registro.LogInformation("Borrados {Borrados} temporales huérfanos del radar.", borrados);
            return borrados;
        }
        catch (Exception error)
        {
            _registro.LogError("No se han podido revisar los temporales del radar ({Fallo}).", DatosEnLog.Fallo(error));
            return 0;
        }
        finally
        {
            _turno.Release();
        }
    }

    private async Task<string> GenerarAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        var candidaturas = await db.Candidaturas.AsNoTracking()
            .Select(c => new
            {
                c.Id,
                Fecha = c.FechaEnvio ?? c.FechaDeteccion,
                c.Estado,
                Empresa = c.Empresa.Nombre,
                c.Puesto,
                c.MotivoDescarte,
                c.MotivoDescarteTexto,
                c.Enlace
            })
            .ToListAsync();

        var generado = FechaHora(_reloj.AhoraUtc);
        var texto = new StringBuilder()
            .Append("# Candidaturas\n\n")
            .Append("NO EDITAR: lo genera RadarEmpleo. Lo que se cambie aquí se pierde.\n\n")
            .Append($"Generado el {generado} (hora de Madrid).\n\n")
            .Append("| Fecha | Estado | Empresa | Puesto | Motivo de descarte | Enlace |\n")
            .Append("|---|---|---|---|---|---|\n");

        foreach (var c in candidaturas.OrderByDescending(c => c.Fecha).ThenBy(c => c.Id))
        {
            var fecha = Fechas.UtcAMadrid(c.Fecha).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var celdas = new[]
            {
                fecha,
                ReglasEstado.Texto(c.Estado),
                c.Empresa,
                c.Puesto,
                Motivo(c.MotivoDescarte, c.MotivoDescarteTexto),
                Url(c.Enlace)
            };
            texto.Append($"| {string.Join(" | ", celdas.Select(Celda))} |\n");
        }
        return texto.ToString();
    }

    /// <summary>
    /// Los correos Enviados y los que han quedado sin confirmar (marcados), del más reciente al más antiguo. Es lo que
    /// <c>/empleo</c> pasa a <c>ofertas-enviadas.md</c>: el exportador nunca abre ese archivo.
    /// </summary>
    private async Task<string> GenerarEnviosAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        var envios = await db.Envios.AsNoTracking()
            .Where(e => e.Estado == EstadoEnvio.Enviada || e.Estado == EstadoEnvio.SinConfirmar)
            .Select(e => new
            {
                e.Id,
                e.Estado,
                // Sin confirmar no hay FechaEnvio: cuenta cuándo se intentó.
                Fecha = e.FechaEnvio ?? e.ConfirmadoEn ?? e.FechaEstado,
                Empresa = e.Candidatura.Empresa.Nombre,
                e.Candidatura.Puesto,
                e.Canal,
                e.Destino,
                e.Asunto,
                e.AdjuntosJson,
                e.Candidatura.Enlace
            })
            .ToListAsync();

        var texto = new StringBuilder()
            .Append("# Envíos\n\n")
            .Append("NO EDITAR: lo genera RadarEmpleo. `/empleo` lo pasa a `ofertas-enviadas.md`.\n\n")
            .Append($"Generado el {FechaHora(_reloj.AhoraUtc)} (hora de Madrid).\n\n")
            .Append("| Fecha | Empresa | Puesto | Canal | Para | Asunto | Adjuntos | Enlace |\n")
            .Append("|---|---|---|---|---|---|---|---|\n");

        foreach (var e in envios.OrderByDescending(e => e.Fecha).ThenBy(e => e.Id))
        {
            var fecha = FechaHora(e.Fecha);
            var celdas = new[]
            {
                e.Estado == EstadoEnvio.SinConfirmar ? $"{fecha} (sin confirmar)" : fecha,
                e.Empresa,
                e.Puesto,
                Canal(e.Canal),
                // Por un portal, el «Para» es el enlace de la oferta.
                e.Canal == CanalEnvio.Correo ? e.Destino : Url(e.Destino),
                e.Asunto,
                string.Join(", ", Envio.LeerAdjuntos(e.AdjuntosJson).Select(a => a.Nombre)),
                Url(e.Enlace)
            };
            // TODO F10 (pendiente de Eduardo): la tabla no tiene columna de texto libre para el texto de confirmación de un
            // portal, y añadirla cambia el formato que lee /empleo. Si se añade, Celda ya escapa lo que formaría Markdown.
            texto.Append($"| {string.Join(" | ", celdas.Select(Celda))} |\n");
        }
        return texto.ToString();
    }

    private static string FechaHora(DateTime utc) =>
        Fechas.UtcAMadrid(utc).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static string Canal(CanalEnvio canal) => canal switch
    {
        CanalEnvio.WebEmpresa => "Web de la empresa",
        _ => canal.ToString()
    };

    /// <summary>
    /// «Inglés: piden C1»; si solo hay uno de los dos, ese. «Otro» delante del texto no dice nada (y es
    /// el motivo de todo lo importado del registro), así que con «Otro» va solo el texto.
    /// </summary>
    private static string? Motivo(MotivoDescarte? motivo, string? texto)
    {
        var tieneTexto = !string.IsNullOrWhiteSpace(texto);
        return motivo switch
        {
            null => texto,
            MotivoDescarte.Otro when tieneTexto => texto,
            { } m when tieneTexto => $"{ReglasEstado.Texto(m)}: {texto}",
            { } m => ReglasEstado.Texto(m)
        };
    }

    /// <summary>
    /// Una celda en una sola línea: un salto o una barra romperían la fila. La barra invertida también se escapa: si no,
    /// «\|» quedaría como «\\|», una barra invertida escapada seguida de una barra que sí parte la celda. Y «[ ] &lt; &gt; `»,
    /// para que un texto que venga de fuera no forme un enlace, una etiqueta ni código en lo que lee Claude.
    /// </summary>
    private static string Celda(string? texto)
    {
        var limpio = Espacios().Replace(texto ?? "", " ").Trim();
        return limpio.Length == 0 ? SinDato : Escapables().Replace(limpio, @"\$0");
    }

    /// <summary>
    /// Un enlace (puede venir de una web ajena, en un Rastreo) con «( ) [ ] &lt; &gt; `» percent-codificados: lleva al mismo
    /// sitio y no puede cerrar un enlace de Markdown y abrir otro. Uno sin esos caracteres queda igual. Después va por
    /// <see cref="Celda"/>.
    /// </summary>
    private static string? Url(string? enlace) =>
        enlace?.Replace("(", "%28").Replace(")", "%29").Replace("[", "%5B").Replace("]", "%5D")
            .Replace("<", "%3C").Replace(">", "%3E").Replace("`", "%60");

    private async Task EscribirAsync(string destino, string contenido)
    {
        _rutas.CrearSubcarpeta(Path.GetDirectoryName(destino)!);

        var temporal = $"{destino}.{Guid.NewGuid():N}.tmp";
        // Antes y después de escribir, con el hash de lo que se deja (ver EscriturasDeLaApp).
        var relativa = RutaSegura.Relativa(_rutas.Carpeta!, destino);
        var hash = EscriturasDeLaApp.Hash(Utf8SinBom.GetBytes(contenido));
        _escrituras?.Apuntar(relativa, hash);
        try
        {
            await File.WriteAllTextAsync(temporal, contenido, Utf8SinBom);
            File.Move(temporal, destino, overwrite: true);
            _escrituras?.Apuntar(relativa, hash);
        }
        finally
        {
            File.Delete(temporal);
        }
    }
}
