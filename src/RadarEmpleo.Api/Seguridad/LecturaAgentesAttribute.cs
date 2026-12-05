using Microsoft.AspNetCore.Mvc.Filters;

namespace RadarEmpleo.Api.Seguridad;

/// <summary>
/// Para VER lo que han hecho los agentes (los GET de las preparaciones): en Local, lo mismo que
/// <see cref="SoloPcConAgentesAttribute"/> (por el móvil, 403 como siempre); en la demo, cualquiera puede leer sus datos de
/// ejemplo, pero solo con GET o HEAD (<see cref="DisponibilidadAgentes.MotivoLectura"/>). Sustituye al de la clase en la
/// acción que lo lleva. Si no se puede, 403 con ProblemDetails en español, antes de leer el cuerpo.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class LecturaAgentesAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext contexto)
    {
        var http = contexto.HttpContext;
        var motivo = http.RequestServices.GetRequiredService<DisponibilidadAgentes>().MotivoLectura(http);
        if (motivo is not null) contexto.Result = SoloPcConAgentesAttribute.Prohibido(motivo);
    }
}
