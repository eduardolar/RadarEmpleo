using Microsoft.AspNetCore.Mvc.Filters;

namespace RadarEmpleo.Api.Seguridad;

/// <summary>
/// 403 con <see cref="DisponibilidadAgentes.MensajeDemo"/> en la demo, desde cualquier canal: para lo que no es de los
/// agentes pero en la demo es de solo lectura (vincular y quitar documentos, la importación del registro). En Local no hace
/// nada: el móvil puede seguir usándolo. Es de autorización, así que en la demo no se lee el cuerpo.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class NoEnDemoAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext contexto)
    {
        if (contexto.HttpContext.RequestServices.GetRequiredService<DisponibilidadAgentes>().EnDemo)
            contexto.Result = SoloPcConAgentesAttribute.Prohibido(DisponibilidadAgentes.MensajeDemo);
    }
}
