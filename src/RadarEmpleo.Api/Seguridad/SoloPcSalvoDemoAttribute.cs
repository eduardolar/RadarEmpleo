using Microsoft.AspNetCore.Mvc.Filters;

namespace RadarEmpleo.Api.Seguridad;

/// <summary>
/// Los archivos de Curriculum (verlos, buscarlos, vincularlos y quitarlos de la ficha): en modo Local, solo por el endpoint «Local»; por el móvil
/// (o cualquier otro canal), 403 con <see cref="DisponibilidadAgentes.MensajeSoloElPc"/>, porque desde el móvil de los
/// documentos solo se ve el nombre (D7 de la F12). En la demo no hace nada: sus archivos de ejemplo se ven desde cualquier
/// canal (lo que escribe ya lo cierra <see cref="NoEnDemoAttribute"/>). Es de autorización, así que no se lee el cuerpo.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class SoloPcSalvoDemoAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext contexto)
    {
        if (contexto.HttpContext.RequestServices.GetRequiredService<DisponibilidadAgentes>().SoloNombreDeDocumentos(contexto.HttpContext))
            contexto.Result = SoloPcConAgentesAttribute.Prohibido(DisponibilidadAgentes.MensajeSoloElPc);
    }
}
