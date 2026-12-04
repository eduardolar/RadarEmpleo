using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Correo;
using RadarEmpleo.Services.Ofertas;
using RadarEmpleo.Services.Pdf;

namespace RadarEmpleo.Services.Demo;

/// <summary>
/// Lo que se le pide a un servicio apagado de la demo. No es un fallo que se enseñe: en la demo los filtros de la API
/// (403) llegan antes; si algo llega hasta aquí, es un error del código y la petición acaba en 500 sin haber hecho nada.
/// </summary>
public sealed class ServicioApagadoException(string mensaje) : InvalidOperationException(mensaje);

/// <summary>
/// Las versiones de la demo de todo lo que lanza procesos o sale a internet: la segunda barrera, por construcción, detrás
/// de los filtros de cada petición. No guardan nada, no crean procesos ni conexiones y lanzan
/// <see cref="ServicioApagadoException"/> en cuanto se les pide algo, antes de mirar los argumentos.
/// </summary>
public static class Apagados
{
    public const string MensajeClaude = "En la demo no se lanza Claude.";
    public const string MensajeWord = "En la demo no se abre Word.";
    public const string MensajeDescarga = "En la demo no se descargan ofertas de internet.";
    public const string MensajeCorreo = "En la demo no se conecta ninguna cuenta de correo.";
    public const string MensajeEnvio = "En la demo no se envían correos.";

    internal static ServicioApagadoException Error(string mensaje) => new(mensaje);
}

/// <summary>Claude, apagado (<see cref="Apagados.MensajeClaude"/>).</summary>
public sealed class EjecutorClaudeApagado : IEjecutorClaude
{
    public Task<RespuestaClaude> EjecutarAsync(PeticionClaude peticion, Action<int, DateTime> alEmpezar, CancellationToken cancelacion) =>
        throw Apagados.Error(Apagados.MensajeClaude);

    public Task<string?> VersionAsync(CancellationToken cancelacion) => throw Apagados.Error(Apagados.MensajeClaude);
}

/// <summary>Word, apagado (<see cref="Apagados.MensajeWord"/>).</summary>
public sealed class ConversorPdfApagado : IConversorPdf
{
    public Task<ResultadoConversionPdf> ConvertirAsync(string rutaDocx, string rutaPdf, CancellationToken cancelacion) =>
        throw Apagados.Error(Apagados.MensajeWord);
}

/// <summary>La descarga de ofertas, apagada (<see cref="Apagados.MensajeDescarga"/>).</summary>
public sealed class DescargadorOfertasApagado : IDescargadorOfertas
{
    public Task<DescargaOferta> DescargarAsync(string enlace, TipoDescarga tipo, CancellationToken cancelacion) =>
        throw Apagados.Error(Apagados.MensajeDescarga);
}

/// <summary>Microsoft (MSAL), apagado (<see cref="Apagados.MensajeCorreo"/>).</summary>
public sealed class IdentidadCorreoApagada : IIdentidadCorreo
{
    public Task<CuentaCorreo> ConectarAsync(Func<CodigoDispositivo, Task> alTenerCodigo, CancellationToken cancelacion) =>
        throw Apagados.Error(Apagados.MensajeCorreo);

    public Task<string?> TokenSilenciosoAsync(string idCuenta, CancellationToken cancelacion) => throw Apagados.Error(Apagados.MensajeCorreo);

    public Task QuitarAsync(CancellationToken cancelacion) => throw Apagados.Error(Apagados.MensajeCorreo);
}

/// <summary>Graph, apagado (<see cref="Apagados.MensajeEnvio"/>).</summary>
public sealed class EnviadorCorreoApagado : IEnviadorCorreo
{
    public Task<ResultadoEnvioCorreo> EnviarAsync(MensajeCorreo mensaje, string tokenAcceso, CancellationToken cancelacion) =>
        throw Apagados.Error(Apagados.MensajeEnvio);
}
