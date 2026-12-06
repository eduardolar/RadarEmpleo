using Microsoft.AspNetCore.Mvc.Filters;
using RadarEmpleo.Services.Avisos;

namespace RadarEmpleo.Api.Seguridad;

/// <summary>
/// Solo deja pasar las peticiones de un móvil vinculado: las que <see cref="TokenMovilMiddleware"/> ha validado con su
/// token (por el remoto). Desde el PC o en la demo, 403 con ProblemDetails en español, antes de leer el cuerpo.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class SoloMovilAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext contexto)
    {
        if (DispositivoDe(contexto.HttpContext) is null) contexto.Result = SoloPcConAgentesAttribute.Prohibido(MensajesAvisos.SoloMovil);
    }

    /// <summary>El id del móvil vinculado de la petición, o null.</summary>
    public static int? DispositivoDe(HttpContext http) => http.Items[TokenMovilMiddleware.ClaveDispositivo] as int?;
}
