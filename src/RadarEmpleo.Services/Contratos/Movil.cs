using System.ComponentModel.DataAnnotations;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Contratos;

/// <summary>«Vincular un móvil» en el PC: el nombre con el que saldrá en la lista.</summary>
public sealed record VincularMovilRequest(
    [Required(ErrorMessage = ReglasMovil.MensajeNombreVacio),
     MaxLength(DispositivoMovil.LargoNombre, ErrorMessage = ReglasMovil.MensajeNombreLargo)] string Nombre);

/// <summary>
/// El código del QR que manda el móvil para vincularse. Sin el código en <see cref="ToString"/>: MVC escribe los argumentos
/// de la acción en el log (en Trace).
/// </summary>
public sealed record CanjearCodigoMovilRequest(
    [Required(ErrorMessage = DispositivosMovilMensajes.CodigoNoValido),
     MaxLength(ReglasMovil.LargoSecreto, ErrorMessage = DispositivosMovilMensajes.CodigoNoValido)] string Codigo)
{
    /// <summary>
    /// Lo más que puede ocupar el cuerpo (<c>{"codigo":"…"}</c>, 43 caracteres): lo que pase de aquí da 413 sin leerse.
    /// Es la única ruta de <c>/api</c> que se puede llamar sin token desde el remoto.
    /// </summary>
    public const int TamanoMaximo = 1024;

    public override string ToString() => $"{nameof(CanjearCodigoMovilRequest)} {{ {nameof(Codigo)} = *** }}";
}

/// <summary>
/// Lo que el PC pinta como QR: la dirección de <c>/vincular</c> con el código de un solo uso, y cuándo caduca. Sin la
/// dirección (lleva el código) en <see cref="ToString"/>.
/// </summary>
public sealed record VinculoMovilDto(string Url, DateTime Caduca)
{
    public override string ToString() => $"{nameof(VinculoMovilDto)} {{ {nameof(Url)} = ***, {nameof(Caduca)} = {Caduca:O} }}";
}

/// <summary>El móvil recién vinculado con su token, que solo se da esta vez (el móvil lo guarda). Sin el token en <see cref="ToString"/>.</summary>
public sealed record MovilVinculadoDto(int Id, string Nombre, string Token)
{
    public override string ToString() => $"{nameof(MovilVinculadoDto)} {{ {nameof(Id)} = {Id}, {nameof(Nombre)} = {Nombre}, {nameof(Token)} = *** }}";
}

/// <summary>Si se pueden vincular móviles: la dirección del PC en Tailscale, o null sin configurar.</summary>
public sealed record ConfiguracionMovilDto(string? DireccionRemota);

/// <summary>Un móvil vinculado en la lista de Ajustes del PC.</summary>
public sealed record DispositivoMovilDto(int Id, string Nombre, DateTime FechaAlta, DateTime? UltimoUso);

/// <summary>Los textos de la vinculación, compartidos por el contrato y el servicio.</summary>
public static class DispositivosMovilMensajes
{
    public const string CodigoNoValido = "Este código no vale. Pulsa «Vincular un móvil» en el PC y escanea el QR nuevo.";
    public const string CodigoUsado = "Este código ya se ha usado. Pulsa «Vincular un móvil» en el PC y escanea el QR nuevo.";
    public const string CodigoCaducado = "Este código ha caducado (dura 10 minutos). Pulsa «Vincular un móvil» en el PC y escanea el QR nuevo.";
    public const string DemasiadosIntentos = "Demasiados intentos seguidos. Espera un minuto y vuelve a intentarlo.";
    public const string SinDireccion =
        "Falta la dirección del PC en Tailscale: ponla en «Movil:DireccionRemota» de appsettings.Local.json (por ejemplo, «radar-pc.tail0000.ts.net») y reinicia la app.";
}
