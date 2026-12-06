using Microsoft.AspNetCore.HostFiltering;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.Options;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Movil;

namespace RadarEmpleo.Api.Configuracion;

/// <summary>
/// Carga de <c>appsettings.Local.json</c> (opcional y fuera de git: rutas personales y, en la F7, el
/// token del móvil) en el sitio que le toca, y nunca en la demo: ahí están las rutas de verdad de Eduardo.
/// </summary>
public static class ConfiguracionLocal
{
    public const string Archivo = "appsettings.Local.json";

    /// <summary>
    /// Inserta <see cref="Archivo"/> justo después del último archivo JSON ya registrado
    /// (appsettings.json, appsettings.{Entorno}.json y secretos de usuario) y, por tanto, ANTES de
    /// las variables de entorno y los argumentos de línea de comandos de la aplicación: así pisa a
    /// appsettings.json, pero <c>--RadarEmpleo:RutaBaseDatos=…</c> o una variable de entorno siempre
    /// mandan sobre él. Si no hay ningún JSON todavía, se pone el primero. Si lo que ya hay (los appsettings, el entorno y
    /// los argumentos) no dice modo Local, no se añade: va <see cref="ArchivoDemo"/> en su lugar. En Local, además,
    /// <see cref="HostsPorDefecto"/> por debajo de todo.
    /// </summary>
    public static void Anadir(IConfigurationManager configuracion)
    {
        if (EsModoLocal(configuracion))
        {
            InsertarTrasLosJson(configuracion, new JsonConfigurationSource { Path = Archivo, Optional = true, ReloadOnChange = true });
            // Lo primero, así cualquier otra fuente lo pisa.
            configuracion.Sources.Insert(0, new FuenteHostsPorDefecto());
        }
        else
            InsertarTrasLosJson(configuracion, new JsonConfigurationSource { Path = ArchivoDemo, Optional = true });
    }

    /// <summary>
    /// <c>AllowedHosts</c> en Local si ninguna configuración lo dice: el de <c>appsettings.json</c>. Sin él, al arrancar la
    /// API desde otra carpeta (sin <c>appsettings.json</c> al lado) se aceptaría cualquier <c>Host</c> (DNS rebinding).
    /// </summary>
    public const string HostsPorDefecto = "localhost;127.0.0.1;[::1]";

    /// <summary>
    /// En Local, <c>Movil:DireccionRemota</c> se añade a los <c>AllowedHosts</c> (después de que ASP.NET los lea de la
    /// configuración): <c>tailscale serve</c> conserva el <c>Host</c> del móvil, y sin esto daría 400. Solo si es un nombre de
    /// máquina válido (<see cref="ReglasMovil.DireccionValida"/>: nunca un comodín). En la demo no se añade nada. Sale de
    /// <c>IOptions&lt;OpcionesMovil&gt;</c>, leída una vez al arrancar, como en <c>ClasificadorCanalKestrel</c>: si cambia, hay que
    /// reiniciar la API.
    /// </summary>
    public static void PermitirDireccionRemota(IServiceCollection servicios) =>
        servicios.AddOptions<HostFilteringOptions>().PostConfigure<IOptions<OpcionesRadar>, IOptions<OpcionesMovil>>((hosts, radar, movil) =>
        {
            if (radar.Value.Modo != ModoEjecucion.Local || ReglasMovil.DireccionValida(movil.Value.DireccionRemota) is not { } direccion
                || hosts.AllowedHosts.Contains(direccion, StringComparer.OrdinalIgnoreCase))
                return;
            // Una lista nueva: la que deja ASP.NET es un array y no admite Add.
            hosts.AllowedHosts = [.. hosts.AllowedHosts, direccion];
        });

    /// <summary><see cref="HostsPorDefecto"/> como fuente de configuración, para reconocerla al quitarla en la demo.</summary>
    private sealed class FuenteHostsPorDefecto : MemoryConfigurationSource
    {
        public FuenteHostsPorDefecto() => InitialData = [new("AllowedHosts", HostsPorDefecto)];
    }

    /// <summary>
    /// La configuración de la demo publicada (sus rutas en el contenedor, su endpoint y su <c>AllowedHosts</c>). Va en el
    /// mismo sitio que <see cref="Archivo"/> y solo si el modo, dicho antes (en la imagen, por una variable de entorno), no
    /// es Local: la demo arranca en el entorno Production, así que <c>appsettings.{Entorno}.json</c> no la cargaría.
    /// </summary>
    public const string ArchivoDemo = "appsettings.Demo.json";

    /// <summary>
    /// Inserta <paramref name="fuente"/> justo después del último archivo JSON ya registrado: pisa a los appsettings, pero
    /// las variables de entorno y los argumentos siguen mandando.
    /// </summary>
    private static void InsertarTrasLosJson(IConfigurationManager configuracion, JsonConfigurationSource fuente)
    {
        var fuentes = configuracion.Sources;
        var ultimoJson = -1;
        for (var i = 0; i < fuentes.Count; i++)
        {
            if (fuentes[i] is FileConfigurationSource) ultimoJson = i;
        }

        fuentes.Insert(ultimoJson + 1, fuente);
    }

    public const string MensajeModoEnLocal =
        "RadarEmpleo:Modo no se puede cambiar en appsettings.Local.json: la demo se arranca con su propia configuración.";

    /// <summary>
    /// Después de crear la app, con toda la configuración ya puesta (también la de los tests, que llega tarde): si el modo no
    /// es Local, quita <see cref="Archivo"/> y <see cref="HostsPorDefecto"/>, por si se añadieron antes de saberlo (la demo
    /// tiene que decir su propio <c>AllowedHosts</c>). Si al quitarlo el modo pasa a ser Local, era
    /// ese archivo el que ponía la demo: no se admite.
    /// </summary>
    /// <exception cref="InvalidOperationException">El modo de la demo venía de <see cref="Archivo"/>.</exception>
    public static void QuitarEnDemo(IConfigurationManager configuracion)
    {
        if (EsModoLocal(configuracion)) return;
        var fuentes = configuracion.Sources;
        var locales = fuentes.Where(fuente => fuente is FileConfigurationSource { Path: Archivo }).ToList();
        foreach (var fuente in locales) fuentes.Remove(fuente);
        foreach (var fuente in fuentes.OfType<FuenteHostsPorDefecto>().ToList()) fuentes.Remove(fuente);
        if (locales.Count > 0 && EsModoLocal(configuracion)) throw new InvalidOperationException(MensajeModoEnLocal);
    }

    /// <summary>Sin modo, Local (el de por defecto); cualquier otro texto cuenta como demo: falla cerrado.</summary>
    private static bool EsModoLocal(IConfiguration configuracion) =>
        configuracion[$"{OpcionesRadar.Seccion}:{nameof(OpcionesRadar.Modo)}"] is not { } modo
        || modo.Trim().Equals(nameof(ModoEjecucion.Local), StringComparison.OrdinalIgnoreCase);
}
