using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Ofertas;

/// <summary>Lo que sale de comprobar la oferta: si sigue abierta y la página descargada, que es la que va al prompt.</summary>
/// <param name="TextoPegado">El texto no se ha descargado: es el que la persona ha pegado en la ficha.</param>
public sealed record OfertaComprobada(ComprobacionOferta Comprobacion, DescargaOferta Pagina, bool TextoPegado = false);

/// <summary>
/// Comprueba si la oferta sigue publicada antes de lanzar AnalizarEncaje: descarga la página <b>una sola vez</b> (se
/// reutiliza para el prompt) y, si el enlace es de un sistema de selección, su listado público; decide
/// <see cref="ReglasOfertaAbierta"/>. Una oferta de LinkedIn se pide antes en su versión para invitados
/// (<see cref="OfertasLinkedIn"/>); si no trae la oferta, se sigue igual que con cualquier otra. Si la persona ha pegado
/// el texto de la oferta en la ficha, no se descarga nada: se usa ese texto y no se sabe si sigue abierta.
/// </summary>
public sealed class ComprobadorOfertaAbierta(IDescargadorOfertas descargador)
{
    public const string MensajeSinEnlace = "La candidatura no tiene un enlace a la oferta.";
    public const string MensajeEnlaceNoValido = "El enlace de la oferta no es una dirección válida.";
    public const string MensajeTextoPegado = "El texto de la oferta es el pegado en la ficha: no se ha comprobado si sigue abierta.";

    /// <summary>Comprueba la oferta de <paramref name="enlace"/> sin texto pegado. Solo lanza si se cancela.</summary>
    public Task<OfertaComprobada> ComprobarAsync(string? enlace, CancellationToken cancelacion) => ComprobarAsync(enlace, null, cancelacion);

    /// <summary>
    /// Con <paramref name="textoPegado"/> (el <see cref="Candidatura.TextoOferta"/> de la ficha), ese texto sin descargar
    /// nada; sin él, la oferta de <paramref name="enlace"/>. Solo lanza si se cancela.
    /// </summary>
    public async Task<OfertaComprobada> ComprobarAsync(string? enlace, string? textoPegado, CancellationToken cancelacion)
    {
        if (!string.IsNullOrWhiteSpace(textoPegado))
            return new(new(EstadoOferta.NoSeSabe, MensajeTextoPegado, true), new DescargaOferta(null, null, null, textoPegado), true);

        // Un enlace «http://» se pide por https: la descarga no admite otra cosa.
        var normalizado = Enlaces.ConHttps(enlace);
        if (normalizado is "") return SinDescarga(MensajeSinEnlace);
        if (normalizado is null) return SinDescarga(MensajeEnlaceNoValido);

        if (!Uri.TryCreate(normalizado, UriKind.Absolute, out var url)) return SinDescarga(MensajeEnlaceNoValido);

        if (LinkedIn.IdOferta(normalizado) is { } id
            && OfertasLinkedIn.Decidir(await descargador.DescargarAsync(LinkedIn.UrlInvitado(id), TipoDescarga.FichaLinkedIn, cancelacion), id) is { } invitado)
            return invitado;

        var pagina = await descargador.DescargarAsync(normalizado, TipoDescarga.Pagina, cancelacion);
        var sistema = SistemasSeleccion.Detectar(normalizado);
        var listado = sistema is null ? null : await descargador.DescargarAsync(sistema.UrlListado, TipoDescarga.ListadoJson, cancelacion);
        return new(ReglasOfertaAbierta.Decidir(url, sistema, pagina, listado), pagina);
    }

    private static OfertaComprobada SinDescarga(string motivo) =>
        new(new(EstadoOferta.NoSeSabe, motivo), DescargaOferta.Fallida(FalloDescarga.EnlaceNoValido));
}
