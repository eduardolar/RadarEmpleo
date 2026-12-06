using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;
using RadarEmpleo.Api.Configuracion;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;
using RadarEmpleo.Services.Movil;

namespace RadarEmpleo.Api.Seguridad;

/// <summary>¿Se pueden usar los agentes desde esta petición? Lo comparten el filtro, Sistema y el estado de los agentes.</summary>
public sealed class DisponibilidadAgentes(IClasificadorCanal clasificador, IOptions<OpcionesAgentes> agentes, IOptions<OpcionesRadar> radar,
    IHostEnvironment entorno)
{
    // Valen para todo lo de /api/agentes (también ver, cancelar o previsualizar), así que no hablan de «lanzar».
    public const string MensajeSoloPc = "Lo de Claude solo se puede usar desde el PC donde está instalada la app.";
    public const string MensajeApagados = "Los agentes de Claude están apagados en la configuración de la app.";
    public const string MensajeOtroSitio = "Esto solo se puede hacer desde la propia app RadarEmpleo.";

    /// <summary>Lo que no es de Claude pero tampoco se puede hacer desde el móvil (editar el perfil).</summary>
    public const string MensajeSoloElPc = "Esto solo se puede hacer desde el PC donde está instalada la app.";
    public const string MensajeDemo = "Esto no se puede hacer en la demo.";
    public const string MensajeEditarPerfilApagado = PerfilService.MensajeEditarPerfilApagado;

    /// <summary>Por qué no se puede editar el perfil, en la página del perfil (<see cref="MotivoEditarPerfil"/>).</summary>
    public const string MensajePerfilDesdeElMovil = "Desde el móvil solo se puede leer. Para cambiarlo, abre la app en el ordenador.";
    public const string MensajePerfilEnLaDemo = "En la demo el perfil solo se puede leer.";
    public const string MensajePerfilDesdeOtroSitio = "El perfil solo se puede cambiar desde la propia app RadarEmpleo.";

    /// <summary>Al aplicar desde el móvil un lote con lo que ha leído Claude: dice qué sí se puede hacer desde ahí.</summary>
    public const string MensajeAplicarSoloPc =
        "Lo que ha leído Claude solo se puede añadir desde el PC. Desde aquí puedes añadir las de la tabla con «Ver solo la tabla».";

    /// <summary>
    /// El front de desarrollo (<c>ng serve</c>): con su proxy llega <c>same-origin</c>, pero en el entorno Development también
    /// se admite como <c>same-site</c>. Fuera de Development, no.
    /// </summary>
    public const string OrigenFrontDesarrollo = "http://localhost:4200";

    /// <summary>Si están encendidos en la configuración y la app va en modo Local (nunca en la demo).</summary>
    public bool Encendidos => agentes.Value.Habilitado && radar.Value.Modo == ModoEjecucion.Local;

    /// <summary>
    /// El motivo por el que no están disponibles, o null si lo están: el canal, la configuración y, por último, de
    /// dónde viene la petición. Con <c>Sec-Fetch-Site</c> solo pasan <c>same-origin</c> y <c>none</c>; <c>same-site</c>, o
    /// sin esa cabecera pero con <c>Origin</c> (navegadores antiguos), solo si <c>Origin</c> es la propia API o (solo en
    /// Development) el front de desarrollo; sin ninguna de las dos (las herramientas), pasa. <c>localhost:8099</c> y cualquier otro puerto de la máquina son
    /// <c>same-site</c>.
    /// </summary>
    public string? Motivo(HttpContext http)
    {
        if (!DesdeElPc(http)) return MensajeSoloPc;
        if (!Encendidos) return MensajeApagados;
        return DesdeRadarEmpleo(http.Request, entorno.IsDevelopment()) ? null : MensajeOtroSitio;
    }

    /// <summary>
    /// Como <see cref="Motivo"/>, pero sin mirar <c>Agentes:Habilitado</c>: para lo que solo se hace desde el PC y no usa
    /// Claude (editar el perfil). El canal, el modo Local y que venga de RadarEmpleo; null si se puede.
    /// </summary>
    public string? MotivoSoloPc(HttpContext http)
    {
        if (!DesdeElPc(http)) return MensajeSoloElPc;
        if (radar.Value.Modo != ModoEjecucion.Local) return MensajeDemo;
        return DesdeRadarEmpleo(http.Request, entorno.IsDevelopment()) ? null : MensajeOtroSitio;
    }

    /// <summary>
    /// Por qué no se puede editar el perfil desde esta petición, o null si se puede: <see cref="MotivoSoloPc"/> (con textos
    /// que hablan del perfil, para enseñarlos en su página) y <c>RadarEmpleo:EditarPerfil</c>.
    /// </summary>
    public string? MotivoEditarPerfil(HttpContext http) => MotivoSoloPc(http) switch
    {
        null => radar.Value.EditarPerfil ? null : MensajeEditarPerfilApagado,
        var motivo => MotivoDePerfil(motivo)
    };

    /// <summary>
    /// El texto de <see cref="MotivoSoloPc"/> dicho para la página del perfil. Un motivo que no tenga versión propia se
    /// devuelve tal cual (mejor su texto que uno que no es).
    /// </summary>
    public static string MotivoDePerfil(string motivo) => motivo switch
    {
        MensajeSoloElPc => MensajePerfilDesdeElMovil,
        MensajeDemo => MensajePerfilEnLaDemo,
        MensajeOtroSitio => MensajePerfilDesdeOtroSitio,
        _ => motivo
    };

    /// <summary>Lo que <c>/api/sistema/info</c> puede decir de <c>Agentes:Habilitado</c>: por el remoto, siempre false.</summary>
    public bool HabilitadosVisibles(HttpContext http) =>
        DesdeElPc(http) && agentes.Value.Habilitado;

    /// <summary>
    /// Por qué no se pueden VER los resultados de los agentes (las preparaciones) desde esta petición, o null si se puede.
    /// En la demo, sus datos de ejemplo se leen desde cualquier canal, pero solo con GET o HEAD (lo demás, <see cref="MensajeDemo"/>).
    /// En Local, con GET o HEAD solo cuenta el canal: el PC y el móvil (el «Remoto», ya con su token) los leen si vienen de la
    /// app (<see cref="DesdeRadarEmpleo(HttpContext)"/>), aunque los agentes estén apagados o el móvil no pueda usarlos (D6 de
    /// la F12); por otro canal, <see cref="MensajeSoloPc"/>. Lo demás, lo mismo que para usarlos (<see cref="Motivo"/>).
    /// </summary>
    public string? MotivoLectura(HttpContext http)
    {
        var soloLee = HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method);
        if (EnDemo) return soloLee ? null : MensajeDemo;
        if (!soloLee) return Motivo(http);
        if (!DesdeElPc(http) && !DesdeElMovil(http)) return MensajeSoloPc;
        return DesdeRadarEmpleo(http) ? null : MensajeOtroSitio;
    }

    /// <summary>Si la app va en modo Demo (datos de ejemplo que cualquiera puede ver).</summary>
    public bool EnDemo => radar.Value.Modo == ModoEjecucion.Demo;

    /// <summary>
    /// Si la petición es del móvil: llega por el endpoint «Remoto» con la app en modo Local (en la demo no hay móvil). Decide
    /// quién puede leer las preparaciones (<see cref="MotivoLectura"/>); qué se le quita de los documentos lo decide
    /// <see cref="SoloNombreDeDocumentos"/> (D7), que en Local vale para todo canal que no sea el PC (este incluido).
    /// </summary>
    public bool DesdeElMovil(HttpContext http) => !EnDemo && clasificador.Canal(http) == CanalPeticion.Remoto;

    /// <summary>Si la petición llega por el endpoint «Local» (el PC) y no por el remoto (el móvil).</summary>
    public bool DesdeElPc(HttpContext http) => clasificador.Canal(http) == CanalPeticion.Local;

    /// <summary>
    /// Si de los documentos solo se puede ver el nombre (D7 de la F12): en modo Local, por cualquier canal que no sea el PC
    /// (sin el archivo, su texto ni su ruta). En la demo, no: sus archivos de ejemplo se ven desde cualquier canal.
    /// </summary>
    public bool SoloNombreDeDocumentos(HttpContext http) => !EnDemo && !DesdeElPc(http);

    /// <summary>
    /// Si la petición viene de la propia app RadarEmpleo, o de una herramienta (sin <c>Sec-Fetch-Site</c> ni <c>Origin</c>), y
    /// no de otra web abierta en el navegador (<see cref="Motivo"/> explica las reglas). Por el remoto, la app del móvil es
    /// también <c>https://{Movil:DireccionRemota}</c>: detrás de <c>tailscale serve</c> la API la ve por http, y un navegador
    /// sin <c>Sec-Fetch-Site</c> (Safari anterior a 16.4) solo manda ese <c>Origin</c>.
    /// </summary>
    public bool DesdeRadarEmpleo(HttpContext http) =>
        DesdeRadarEmpleo(http.Request, entorno.IsDevelopment(), clasificador.Canal(http) == CanalPeticion.Remoto
            && ReglasMovil.DireccionValida(http.RequestServices.GetRequiredService<IOptions<OpcionesMovil>>().Value.DireccionRemota) is { } direccion
                ? $"https://{direccion}"
                : null);

    private static bool DesdeRadarEmpleo(HttpRequest peticion, bool desarrollo, string? origenRemoto = null)
    {
        var sitio = peticion.Headers["Sec-Fetch-Site"].ToString();
        var origen = peticion.Headers.Origin.ToString();
        if (sitio.Equals("same-origin", StringComparison.OrdinalIgnoreCase) || sitio.Equals("none", StringComparison.OrdinalIgnoreCase))
            return true;
        // Sin Sec-Fetch-Site manda Origin: sin él pasa (curl, scripts); con uno ajeno, o «null», no.
        if (sitio.Length == 0 && origen.Length == 0) return true;
        if (sitio.Length > 0 && !sitio.Equals("same-site", StringComparison.OrdinalIgnoreCase)) return false;
        return origen.Equals($"{peticion.Scheme}://{peticion.Host}", StringComparison.OrdinalIgnoreCase)
            || (desarrollo && origen.Equals(OrigenFrontDesarrollo, StringComparison.OrdinalIgnoreCase))
            || (origenRemoto is not null && origen.Equals(origenRemoto, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// Solo deja pasar lo que viene de la propia app RadarEmpleo (<see cref="DisponibilidadAgentes.DesdeRadarEmpleo(HttpContext)"/>),
/// por cualquier canal: otra web abierta en el navegador (<c>Sec-Fetch-Site: cross-site</c>, o un <c>Origin</c> ajeno) da
/// 403 con <see cref="DisponibilidadAgentes.MensajeOtroSitio"/>. Es de autorización: va antes de leer el cuerpo (y del 415
/// de un cuerpo que no es JSON), así que la acción ni se entera.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class SoloDesdeLaAppAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext contexto)
    {
        if (!contexto.HttpContext.RequestServices.GetRequiredService<DisponibilidadAgentes>().DesdeRadarEmpleo(contexto.HttpContext))
            contexto.Result = SoloPcConAgentesAttribute.Prohibido(DisponibilidadAgentes.MensajeOtroSitio);
    }
}

/// <summary>
/// Solo deja pasar si la petición llega por el endpoint «Local», los agentes están encendidos
/// (<c>Agentes:Habilitado</c> y modo Local) y viene de RadarEmpleo (<see cref="DisponibilidadAgentes.Motivo"/>). Si no, 403
/// con ProblemDetails en español. Es un filtro de autorización: va antes que el 415 de <c>[Consumes]</c> y que el
/// 400 de la validación, así que por el móvil ni siquiera se lee el cuerpo. Si la acción lleva <see cref="LecturaAgentesAttribute"/>,
/// decide ese (puesto en la clase, este sigue cerrando todo lo que no lo lleve).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class SoloPcConAgentesAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext contexto)
    {
        if (contexto.ActionDescriptor.EndpointMetadata.OfType<LecturaAgentesAttribute>().Any()) return;
        var http = contexto.HttpContext;
        var motivo = http.RequestServices.GetRequiredService<DisponibilidadAgentes>().Motivo(http);
        if (motivo is null) return;

        contexto.Result = Prohibido(motivo);
    }

    /// <summary>
    /// El 403 del filtro, para los endpoints que solo lo exigen según lo que piden (aplicar una extracción de Claude).
    /// </summary>
    public static ObjectResult Prohibido(string motivo) =>
        new(new ProblemDetails
        {
            Status = StatusCodes.Status403Forbidden,
            Title = "No tienes permiso para hacer esto.",
            Detail = motivo,
            Type = "https://tools.ietf.org/html/rfc9110#section-15.5.4"
        })
        {
            StatusCode = StatusCodes.Status403Forbidden,
            ContentTypes = { "application/problem+json" }
        };
}
