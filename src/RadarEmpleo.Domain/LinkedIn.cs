using System.Text.RegularExpressions;

namespace RadarEmpleo.Domain;

/// <summary>
/// Las ofertas de LinkedIn: su página normal pide iniciar sesión, pero cada oferta tiene una versión pública para
/// invitados (sin sesión ni cookies) en un host fijo. Puro: reconoce el enlace y monta esa dirección, que solo lleva el id
/// ya validado (unas cifras).
/// </summary>
public static partial class LinkedIn
{
    /// <summary>El único host del que se descarga la versión para invitados.</summary>
    public const string HostInvitado = "www.linkedin.com";

    // El id de una oferta: solo cifras. Con «\z» y no «$», que también admite un salto de línea al final.
    [GeneratedRegex(@"^[0-9]{6,20}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Id();

    // «/jobs/view/senior-net-developer-at-acme-4123456789»: el id es lo que va tras el último guion.
    [GeneratedRegex(@"^(?:[^/]*-)?([0-9]{6,20})\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdConSlug();

    /// <summary>
    /// El id de la oferta, o null si el enlace no es una oferta de LinkedIn: <c>linkedin.com</c> o un subdominio suyo
    /// (<c>www.</c>, <c>es.</c>…), con <c>/jobs/view/&lt;id&gt;</c> (también con el título delante del id, con
    /// <c>/comm</c> delante y con parámetros detrás) o con <c>currentJobId=&lt;id&gt;</c> en una búsqueda de
    /// <c>/jobs/…</c>.
    /// </summary>
    public static string? IdOferta(string? enlace)
    {
        var normalizado = Enlaces.Normalizar(enlace);
        if (string.IsNullOrEmpty(normalizado) || !Uri.TryCreate(normalizado, UriKind.Absolute, out var url)
            || !url.IsDefaultPort || url.UserInfo.Length > 0 || !EsDeLinkedIn(url))
            return null;

        var partes = url.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var vista = partes switch
        {
            ["jobs", "view", var segmento, ..] => segmento,
            ["comm", "jobs", "view", var segmento, ..] => segmento,
            _ => null
        };
        if (vista is not null && IdConSlug().Match(vista) is { Success: true } encontrado) return encontrado.Groups[1].Value;
        if (partes is ["jobs", ..] && Parametro(url.Query, "currentJobId") is { } actual && Id().IsMatch(actual))
            return actual;
        return null;
    }

    /// <summary>La versión para invitados de la oferta <paramref name="id"/> (el de <see cref="IdOferta"/>).</summary>
    public static string UrlInvitado(string id) => $"https://{HostInvitado}{RutaInvitado(id)}";

    /// <summary>La ruta de <see cref="UrlInvitado"/>: la que tiene que tener la respuesta para ser la de esa oferta.</summary>
    public static string RutaInvitado(string id) =>
        Id().IsMatch(id) ? $"/jobs-guest/jobs/api/jobPosting/{id}" : throw new ArgumentException("No es el id de una oferta.", nameof(id));

    /// <summary>Si <paramref name="url"/> es del host de la versión para invitados (el host exacto, no un subdominio).</summary>
    public static bool EsDelHostInvitado(Uri url) => url.IsAbsoluteUri && url.IdnHost.Equals(HostInvitado, StringComparison.OrdinalIgnoreCase);

    private static bool EsDeLinkedIn(Uri url) =>
        url.IdnHost.Equals("linkedin.com", StringComparison.OrdinalIgnoreCase)
        || url.IdnHost.EndsWith(".linkedin.com", StringComparison.OrdinalIgnoreCase);

    private static string? Parametro(string consulta, string nombre)
    {
        foreach (var par in consulta.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var igual = par.IndexOf('=');
            if (igual > 0 && par[..igual].Equals(nombre, StringComparison.OrdinalIgnoreCase)) return Uri.UnescapeDataString(par[(igual + 1)..]);
        }
        return null;
    }
}
