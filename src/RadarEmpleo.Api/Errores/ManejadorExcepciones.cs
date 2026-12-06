using System.Globalization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Domain;
using RadarEmpleo.Services;

namespace RadarEmpleo.Api.Errores;

/// <summary>
/// Traduce las excepciones conocidas a ProblemDetails con el mensaje en español en <c>detail</c>,
/// listo para enseñarlo tal cual en el front:
/// <list type="bullet">
/// <item><see cref="ValidacionException"/> → 400 (datos inválidos), con el campo en <c>errors</c> y sus
/// <see cref="ValidacionException.Extensiones"/>.</item>
/// <item><see cref="ReglaNegocioException"/> → 409 (la operación no se permite en el estado actual), con su
/// <see cref="ReglaNegocioException.Codigo"/> en la extensión <c>codigo</c> si lo trae, y sus
/// <see cref="ReglaNegocioException.Extensiones"/>.</item>
/// <item><see cref="DemasiadosIntentosException"/> → 429 con <c>Retry-After</c> (los segundos que faltan, redondeados
/// hacia arriba).</item>
/// <item>Otra petición ha cambiado la candidatura entre medias (<see cref="DbUpdateConcurrencyException"/>) → 409.</item>
/// <item>Violación de un índice único en la BD (<see cref="DbUpdateException"/> de SQLite) → 409.</item>
/// <item>Un cuerpo que pasa del tamaño máximo, o una petición que Kestrel no puede leer
/// (<see cref="BadHttpRequestException"/>) → su código (413, 400, 408), no un 500.</item>
/// </list>
/// Cualquier otra excepción sigue su camino y acaba en un 500 genérico (sin detalles internos).
/// </summary>
public sealed class ManejadorExcepciones(IProblemDetailsService problemDetails) : IExceptionHandler
{
    /// <summary>El mismo texto que da <see cref="CandidaturasService.EditarAsync"/> con una versión vieja.</summary>
    public const string MensajeCambiadaEnOtraPestana = CandidaturasService.MensajeCambiadaEnOtraPestana;

    /// <summary>El <c>detail</c> del 413: el cuerpo pasa del máximo de Kestrel (30 MB) o del de un POST sin datos.</summary>
    public const string MensajeDemasiadoGrande = "Lo que se ha enviado ocupa demasiado.";

    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken cancellationToken)
    {
        ProblemDetails? problema = exception switch
        {
            ValidacionException validacion => ConExtensiones(RespuestasValidacion.Problema(
                validacion.Campo is { } campo
                    ? new Dictionary<string, string[]> { [campo] = [validacion.Message] }
                    : new Dictionary<string, string[]>(),
                validacion.Message), validacion.Extensiones),

            ReglaNegocioException regla => Conflicto(regla.Message, regla.Codigo, regla.Extensiones),

            DemasiadosIntentosException demasiados => Demasiados(http, demasiados),

            // La importación ya lo traduce a su propio mensaje: este es el de la ficha.
            DbUpdateConcurrencyException => Conflicto(MensajeCambiadaEnOtraPestana),

            DbUpdateException bd when ErroresBaseDatos.EsViolacionUnica(bd, out _) =>
                Conflicto("Ya existe un registro con esos mismos datos. Revisa si lo has dado de alta antes."),

            // La lanza Kestrel al leer el cuerpo: sin esto acabaría en un 500. Su mensaje (en inglés) no se enseña.
            BadHttpRequestException mala => PeticionIlegible(mala.StatusCode),

            _ => null
        };
        if (problema is null) return false;

        http.Response.StatusCode = problema.Status!.Value;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            Exception = exception,
            ProblemDetails = problema
        });
    }

    private static ProblemDetails Demasiados(HttpContext http, DemasiadosIntentosException demasiados)
    {
        http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(demasiados.Espera.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        return new()
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Demasiados intentos seguidos.",
            Detail = demasiados.Message,
            Type = "https://tools.ietf.org/html/rfc6585#section-4"
        };
    }

    private static ProblemDetails PeticionIlegible(int codigo) => codigo == StatusCodes.Status413PayloadTooLarge
        ? new()
        {
            Status = codigo,
            Title = "La petición es demasiado grande.",
            Detail = MensajeDemasiadoGrande,
            Type = "https://tools.ietf.org/html/rfc9110#section-15.5.14"
        }
        // 400 (petición mal formada) o 408 (el cuerpo no termina de llegar): el título lo pone TraducirTitulo.
        : new() { Status = codigo is >= 400 and < 500 ? codigo : StatusCodes.Status400BadRequest };

    /// <summary>El 409 con su <c>codigo</c> y sus extensiones (también lo usan los filtros que no lanzan).</summary>
    public static ProblemDetails Conflicto(string mensaje, string? codigo = null,
        IReadOnlyDictionary<string, object?>? extensiones = null)
    {
        var problema = new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict,
            Title = "No se puede hacer esa operación",
            Detail = mensaje,
            Type = "https://tools.ietf.org/html/rfc9110#section-15.5.10"
        };
        if (codigo is not null) problema.Extensions["codigo"] = codigo;
        return ConExtensiones(problema, extensiones);
    }

    /// <summary>Las claves del ProblemDetails (y las que añade la API) que una extensión no puede pisar.</summary>
    private static readonly HashSet<string> ClavesReservadas = new(StringComparer.OrdinalIgnoreCase)
    {
        "type", "title", "status", "detail", "instance", "errors", "codigo", "traceId"
    };

    /// <exception cref="InvalidOperationException">Una extensión usa una clave reservada (es un fallo del código, no del usuario).</exception>
    private static ProblemDetails ConExtensiones(ProblemDetails problema, IReadOnlyDictionary<string, object?>? extensiones)
    {
        foreach (var (clave, valor) in extensiones ?? new Dictionary<string, object?>())
        {
            if (ClavesReservadas.Contains(clave))
                throw new InvalidOperationException($"La extensión «{clave}» pisaría una clave reservada del ProblemDetails.");
            problema.Extensions[clave] = valor;
        }
        return problema;
    }
}
