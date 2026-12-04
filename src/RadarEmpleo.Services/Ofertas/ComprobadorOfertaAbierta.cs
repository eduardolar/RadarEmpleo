using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Ofertas;

/// <summary>Lo que sale de comprobar la oferta: si sigue abierta y la página descargada, que es la que va al prompt.</summary>
/// <param name="TextoPegado">El texto no se ha descargado: es el que la persona ha pegado en la ficha.</param>
public sealed record OfertaComprobada(ComprobacionOferta Comprobacion, DescargaOferta Pagina, bool TextoPegado = false);

/// <summary>
/// Comprueba si la oferta sigue publicada antes de lanzar AnalizarEncaje: descarga la página <b>una sola vez</b> (se
/// reutiliza para el prompt) y, si el enlace es de un sistema de selección, su listado público; decide
/// <see cref="ReglasOfertaAbierta"/>. Una oferta de LinkedIn se pide antes en su versión para invitados
/// (<see cref="OfertasLinkedIn"/>), y también si la página acaba en una (un enlace acortado); si no trae la oferta, se sigue
/// igual que con cualquier otra. Si la persona ha pegado el texto de la oferta en la ficha, ese es el texto: solo se
/// descarga, si es de LinkedIn, la versión para invitados para saber si sigue abierta.
/// </summary>
public sealed class ComprobadorOfertaAbierta(IDescargadorOfertas descargador)
{
    public const string MensajeSinEnlace = "La candidatura no tiene un enlace a la oferta.";
    public const string MensajeEnlaceNoValido = "El enlace de la oferta no es una dirección válida.";
    public const string MensajeTextoPegado = "Con el texto pegado: no se ha comprobado si la oferta sigue abierta.";

    /// <summary>Comprueba la oferta de <paramref name="enlace"/> sin texto pegado. Solo lanza si se cancela.</summary>
    public Task<OfertaComprobada> ComprobarAsync(string? enlace, CancellationToken cancelacion) => ComprobarAsync(enlace, null, cancelacion);

    /// <summary>
    /// Con <paramref name="textoPegado"/> (el <see cref="Candidatura.TextoOferta"/> de la ficha), ese texto; sin él, la
    /// oferta de <paramref name="enlace"/>. Solo lanza si se cancela.
    /// </summary>
    public async Task<OfertaComprobada> ComprobarAsync(string? enlace, string? textoPegado, CancellationToken cancelacion)
    {
        // Un enlace «http://» se pide por https: la descarga no admite otra cosa.
        var normalizado = Enlaces.ConHttps(enlace);
        var url = Uri.TryCreate(normalizado, UriKind.Absolute, out var absoluta) ? absoluta : null;
        if (!string.IsNullOrWhiteSpace(textoPegado)) return await ConTextoPegadoAsync(url, textoPegado, cancelacion);

        if (normalizado is "") return SinDescarga(MensajeSinEnlace);
        if (url is null) return SinDescarga(MensajeEnlaceNoValido);

        if (await InvitadoAsync(url, cancelacion) is { } invitado) return invitado;

        var pagina = await descargador.DescargarAsync(normalizado!, TipoDescarga.Pagina, cancelacion);
        // Un enlace acortado (lnkd.in) que lleva a una oferta de LinkedIn: su versión para invitados.
        if (LinkedIn.IdOferta(normalizado) is null && pagina.UrlFinal is { } final && await InvitadoAsync(final, cancelacion) is { } redirigida)
            return redirigida;
        var sistema = SistemasSeleccion.Detectar(normalizado);
        var listado = sistema is null ? null : await descargador.DescargarAsync(sistema.UrlListado, TipoDescarga.ListadoJson, cancelacion);
        return new(ReglasOfertaAbierta.Decidir(url, sistema, pagina, listado), pagina);
    }

    /// <summary>
    /// El texto pegado, como DATOS, igual que el descargado. Si el enlace es de LinkedIn y su versión para invitados se lee,
    /// dice si sigue abierta (el texto sigue siendo el pegado); si no, no se sabe.
    /// </summary>
    private async Task<OfertaComprobada> ConTextoPegadoAsync(Uri? url, string textoPegado, CancellationToken cancelacion)
    {
        var comprobacion = url is not null && await InvitadoAsync(url, cancelacion) is { } invitado
            ? invitado.Comprobacion with { TextoDeLaOferta = true }
            : new ComprobacionOferta(EstadoOferta.NoSeSabe, MensajeTextoPegado, true);
        return new(comprobacion, new DescargaOferta(null, null, null, textoPegado), true);
    }

    /// <summary>Si <paramref name="url"/> es una oferta de LinkedIn, lo que dice su versión para invitados; null si no lo es o no se lee.</summary>
    private async Task<OfertaComprobada?> InvitadoAsync(Uri url, CancellationToken cancelacion) =>
        LinkedIn.IdOferta(url.AbsoluteUri) is { } id
            ? OfertasLinkedIn.Decidir(await descargador.DescargarAsync(LinkedIn.UrlInvitado(id), TipoDescarga.FichaLinkedIn, cancelacion), id)
            : null;

    private static OfertaComprobada SinDescarga(string motivo) =>
        new(new(EstadoOferta.NoSeSabe, motivo), DescargaOferta.Fallida(FalloDescarga.EnlaceNoValido));
}
