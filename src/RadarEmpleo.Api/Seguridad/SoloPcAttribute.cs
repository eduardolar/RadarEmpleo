using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;
using RadarEmpleo.Api.Configuracion;

namespace RadarEmpleo.Api.Seguridad;

/// <summary>
/// Solo deja pasar si la petición llega por el endpoint «Local», la app va en modo Local y viene de RadarEmpleo
/// (<see cref="DisponibilidadAgentes.MotivoSoloPc"/>). A diferencia de <see cref="SoloPcConAgentesAttribute"/>, no exige
/// que los agentes estén encendidos: es para lo que no usa Claude (editar el perfil). Si no, 403 con ProblemDetails en
/// español, antes de leer el cuerpo.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class SoloPcAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext contexto)
    {
        var http = contexto.HttpContext;
        var motivo = http.RequestServices.GetRequiredService<DisponibilidadAgentes>().MotivoSoloPc(http);
        if (motivo is not null) contexto.Result = SoloPcConAgentesAttribute.Prohibido(motivo);
    }
}

/// <summary>
/// 403 si <c>RadarEmpleo:EditarPerfil</c> está apagado. Va con <see cref="SoloPcAttribute"/> en lo que escribe el perfil;
/// también es de autorización, así que con el interruptor apagado no se lee el cuerpo.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class EditarPerfilActivadoAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext contexto)
    {
        if (!contexto.HttpContext.RequestServices.GetRequiredService<IOptions<OpcionesRadar>>().Value.EditarPerfil)
            contexto.Result = SoloPcConAgentesAttribute.Prohibido(DisponibilidadAgentes.MensajeEditarPerfilApagado);
    }
}
