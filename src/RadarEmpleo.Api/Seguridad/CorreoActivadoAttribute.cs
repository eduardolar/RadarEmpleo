using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using RadarEmpleo.Api.Errores;
using RadarEmpleo.Services.Correo;

namespace RadarEmpleo.Api.Seguridad;

/// <summary>
/// 409 con <c>codigo</c> <see cref="CodigosCorreo.SinConfigurar"/> si falta <c>Correo:ClientId</c> (en la demo, siempre).
/// Va con <see cref="SoloPcAttribute"/> en lo que necesita el correo (conectar, y en la F9 crear y confirmar un envío);
/// como es de autorización, sin correo no se lee el cuerpo. Va siempre después de <see cref="SoloPcAttribute"/>
/// (<see cref="Order"/>): desde el móvil o en la demo, el 403 manda sobre este 409.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class CorreoActivadoAttribute : Attribute, IAuthorizationFilter, IOrderedFilter
{
    public int Order => 1;

    public void OnAuthorization(AuthorizationFilterContext contexto)
    {
        if (contexto.HttpContext.RequestServices.GetRequiredService<OpcionesCorreo>().Configurado) return;
        contexto.Result = new ObjectResult(ManejadorExcepciones.Conflicto(ConexionCorreo.MensajeSinConfigurar, CodigosCorreo.SinConfigurar))
        {
            StatusCode = StatusCodes.Status409Conflict,
            ContentTypes = { "application/problem+json" }
        };
    }
}
