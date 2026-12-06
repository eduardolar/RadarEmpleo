using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Api.Errores;

namespace RadarEmpleo.Tests.Api;

/// <summary>
/// <see cref="ManejadorExcepciones"/> directamente, para los errores que por HTTP no se pueden provocar
/// a voluntad (dos peticiones que chocan justo entre la lectura y el guardado).
/// </summary>
public class ManejadorExcepcionesTests
{
    [Fact]
    public async Task Concurrencia_Da409ConUnMensajeQueDiceQuePasa()
    {
        var escritor = new EscritorFalso();
        var http = new DefaultHttpContext();

        var gestionada = await new ManejadorExcepciones(escritor).TryHandleAsync(http, new DbUpdateConcurrencyException("x"), TestContext.Current.CancellationToken);

        Assert.True(gestionada);
        Assert.Equal(StatusCodes.Status409Conflict, http.Response.StatusCode);
        Assert.Equal(ManejadorExcepciones.MensajeCambiadaEnOtraPestana, escritor.Problema?.Detail);
    }

    [Theory]
    [InlineData("PerfilCambiado")]
    [InlineData(null)]
    public async Task ReglaDeNegocio_Da409ConSuCodigoEnLaExtensionSoloSiLoTrae(string? codigo)
    {
        var escritor = new EscritorFalso();
        var http = new DefaultHttpContext();

        var gestionada = await new ManejadorExcepciones(escritor).TryHandleAsync(http,
            new RadarEmpleo.Domain.ReglaNegocioException("No se puede.", codigo), TestContext.Current.CancellationToken);

        Assert.True(gestionada);
        Assert.Equal(StatusCodes.Status409Conflict, http.Response.StatusCode);
        Assert.Equal("No se puede.", escritor.Problema?.Detail);
        if (codigo is null) Assert.Empty(escritor.Problema!.Extensions);
        else Assert.Equal(codigo, Assert.Single(escritor.Problema!.Extensions, e => e.Key == "codigo").Value);
    }

    [Fact]
    public async Task ReglaDeNegocio_ConExtensiones_LasAnadeAlLadoDelCodigo()
    {
        var escritor = new EscritorFalso();
        var http = new DefaultHttpContext();

        await new ManejadorExcepciones(escritor).TryHandleAsync(http,
            new RadarEmpleo.Domain.ReglaNegocioException("Ya hay una.", "PreparacionActiva")
            {
                Extensiones = new Dictionary<string, object?> { ["preparacionActivaId"] = 7 }
            }, TestContext.Current.CancellationToken);

        Assert.Equal(StatusCodes.Status409Conflict, http.Response.StatusCode);
        Assert.Equal(2, escritor.Problema!.Extensions.Count);
        Assert.Equal("PreparacionActiva", escritor.Problema.Extensions["codigo"]);
        Assert.Equal(7, escritor.Problema.Extensions["preparacionActivaId"]);
    }

    [Theory]
    [InlineData("codigo")]
    [InlineData("detail")]
    [InlineData("Errors")]
    [InlineData("traceId")]
    public async Task Extensiones_ConUnaClaveReservada_NoLaPisan(string clave)
    {
        var extensiones = new Dictionary<string, object?> { [clave] = 1 };
        var manejador = new ManejadorExcepciones(new EscritorFalso());

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await manejador.TryHandleAsync(new DefaultHttpContext(),
            new RadarEmpleo.Domain.ValidacionException("Mal.", "ids") { Extensiones = extensiones }, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await manejador.TryHandleAsync(new DefaultHttpContext(),
            new RadarEmpleo.Domain.ReglaNegocioException("No.") { Extensiones = extensiones }, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(StatusCodes.Status413PayloadTooLarge, StatusCodes.Status413PayloadTooLarge, ManejadorExcepciones.MensajeDemasiadoGrande)]
    [InlineData(StatusCodes.Status400BadRequest, StatusCodes.Status400BadRequest, null)]
    [InlineData(StatusCodes.Status408RequestTimeout, StatusCodes.Status408RequestTimeout, null)]
    [InlineData(StatusCodes.Status500InternalServerError, StatusCodes.Status400BadRequest, null)]
    public async Task PeticionQueKestrelNoPuedeLeer_DaSuCodigoSinElMensajeEnIngles(int codigo, int esperado, string? detalle)
    {
        var escritor = new EscritorFalso();
        var http = new DefaultHttpContext();

        var gestionada = await new ManejadorExcepciones(escritor).TryHandleAsync(http,
            new BadHttpRequestException("Request body too large. The max request body size is 30000000 bytes.", codigo), TestContext.Current.CancellationToken);

        Assert.True(gestionada);
        Assert.Equal(esperado, http.Response.StatusCode);
        Assert.Equal(detalle, escritor.Problema?.Detail);
        Assert.DoesNotContain("Request body", escritor.Problema?.Title ?? "");
    }

    /// <summary>Se queda con el ProblemDetails que se iba a escribir.</summary>
    private sealed class EscritorFalso : IProblemDetailsService
    {
        public ProblemDetails? Problema { get; private set; }

        public ValueTask WriteAsync(ProblemDetailsContext context)
        {
            Problema = context.ProblemDetails;
            return ValueTask.CompletedTask;
        }

        public ValueTask<bool> TryWriteAsync(ProblemDetailsContext context)
        {
            Problema = context.ProblemDetails;
            return ValueTask.FromResult(true);
        }
    }
}
