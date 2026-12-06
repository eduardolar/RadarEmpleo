using Microsoft.AspNetCore.Mvc;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Movil;

namespace RadarEmpleo.Api.Seguridad;

/// <summary>
/// Por cualquier canal que no sea «Local» (el remoto del móvil y, fallando cerrado, el desconocido), cada petición a
/// <c>/api</c> y a <c>/health</c> exige en <see cref="Cabecera"/> el token de un móvil vinculado y no desvinculado; si no,
/// 401 con <c>codigo: "MovilNoVinculado"</c> y el mismo texto exista o no el móvil. La única excepción es
/// <see cref="RutaCanjear"/>, con la que el móvil consigue su token. Los archivos de la web pasan sin token (no llevan datos
/// y una navegación no puede mandar cabeceras). Los 401 dejan un aviso en el log con la ruta y la IP del móvil
/// (<see cref="IpCliente"/>), como mucho uno cada <see cref="IntervaloAvisos"/> (otro equipo de la tailnet podría llenar
/// el log), con cuántos se han callado desde el anterior; ni el token ni su cabecera se escriben nunca. Lo del canal desconocido ya lo ha cortado
/// <see cref="GuardiaCanalesMiddleware"/>. Solo se usa en
/// modo Local: la demo no tiene remoto.
/// </summary>
public sealed class TokenMovilMiddleware(RequestDelegate siguiente, ILogger<TokenMovilMiddleware> registro)
{
    public const string Cabecera = "X-Radar-Token";
    public const string RutaCanjear = "/api/movil/canjear";

    /// <summary>Clave en <c>HttpContext.Items</c> del id del móvil de la petición (para «Desvincular este móvil»).</summary>
    public const string ClaveDispositivo = "RadarEmpleo.DispositivoMovil";

    public const string Titulo = "Este móvil no está vinculado.";
    public const string Mensaje = "Este móvil ya no está vinculado. Vincúlalo otra vez desde Ajustes, en el PC.";

    /// <summary>Como mucho un aviso de 401 en el log por este intervalo.</summary>
    public static readonly TimeSpan IntervaloAvisos = TimeSpan.FromMinutes(1);

    private readonly Lock _cerrojoAvisos = new();
    private DateTime? _ultimoAviso;
    private int _callados;

    public async Task InvokeAsync(HttpContext http, IClasificadorCanal clasificador, DispositivosMovilService dispositivos,
        IProblemDetailsService problemas, IClock reloj)
    {
        if (!Protegida(http.Request.Path) || clasificador.Canal(http) == CanalPeticion.Local)
        {
            await siguiente(http);
            return;
        }

        var token = http.Request.Headers[Cabecera];
        if (await dispositivos.ValidarAsync(token.Count == 1 ? token[0] : null, http.RequestAborted) is { } id)
        {
            http.Items[ClaveDispositivo] = id;
            await siguiente(http);
            return;
        }

        Avisar(http, reloj.AhoraUtc);
        http.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await problemas.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = Titulo,
                Detail = Mensaje,
                Type = "https://tools.ietf.org/html/rfc9110#section-15.5.2",
                Extensions = { ["codigo"] = CodigosMovil.NoVinculado }
            }
        });
    }

    /// <summary>El aviso de un 401, si no ha salido otro en el último <see cref="IntervaloAvisos"/>; si no, solo se cuenta.</summary>
    private void Avisar(HttpContext http, DateTime ahoraUtc)
    {
        int callados;
        lock (_cerrojoAvisos)
        {
            if (_ultimoAviso is { } anterior && ahoraUtc - anterior < IntervaloAvisos)
            {
                _callados++;
                return;
            }
            _ultimoAviso = ahoraUtc;
            callados = _callados;
            _callados = 0;
        }

        if (callados == 0)
            registro.LogWarning("Petición sin un móvil vinculado por el canal remoto: {Metodo} {Ruta} desde {Ip}.",
                http.Request.Method, http.Request.Path, IpCliente(http));
        else
            registro.LogWarning("Petición sin un móvil vinculado por el canal remoto: {Metodo} {Ruta} desde {Ip}. Y {Callados} más sin avisar desde el aviso anterior.",
                http.Request.Method, http.Request.Path, IpCliente(http), callados);
    }

    /// <summary>
    /// Para el log de los 401: la última dirección de <c>X-Forwarded-For</c> (la que pone <c>tailscale serve</c>) si es una
    /// IP; si no la hay o no lo es, la de la conexión. Nunca el texto de la cabecera tal cual (podría traer saltos de línea).
    /// </summary>
    public static string IpCliente(HttpContext http)
    {
        var reenviada = http.Request.Headers["X-Forwarded-For"].ToString().Split(',', StringSplitOptions.TrimEntries)[^1];
        return System.Net.IPAddress.TryParse(reenviada, out var ip) ? ip.ToString()
            : http.Connection.RemoteIpAddress?.ToString() ?? "desconocida";
    }

    /// <summary>Lo que lleva datos: todo <c>/api</c> (salvo <see cref="RutaCanjear"/>, con o sin barra final) y <c>/health</c>.</summary>
    private static bool Protegida(PathString ruta)
    {
        if (ruta.StartsWithSegments(RutaCanjear, out var resto) && (!resto.HasValue || resto.Value == "/")) return false;
        return ruta.StartsWithSegments("/api") || ruta.StartsWithSegments("/health");
    }
}
