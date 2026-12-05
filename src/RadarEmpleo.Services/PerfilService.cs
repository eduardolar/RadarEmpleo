using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Perfil;

namespace RadarEmpleo.Services;

/// <summary>
/// El perfil de búsqueda de Eduardo (<c>perfil-busqueda.md</c>): lo escribe el equipo /empleo y, desde la F14, también
/// Eduardo desde la app, una sección «## » cada vez (solo su cuerpo; el resto del archivo no se toca).
/// </summary>
public sealed class PerfilService
{
    /// <summary>Con <c>RadarEmpleo:EditarPerfil</c> apagado (la API lo da como 403).</summary>
    public const string MensajeEditarPerfilApagado =
        "Editar el perfil desde la app está desactivado en la configuración. Para cambiar el perfil, díselo al equipo /empleo.";
    public const string MensajeSinSeccion = "No hay ninguna sección con ese número en el perfil.";
    public const string MensajeOtraSeccion = "El título no es el de esa sección del perfil.";
    public const string MensajeYaDemasiadoLargo =
        "El perfil es demasiado largo (más de 60.000 caracteres) para editarlo aquí. Pide al equipo /empleo que lo acorte.";

    private readonly ILectorCurriculum _lector;
    private readonly IEscritorPerfil _escritor;

    public PerfilService(ILectorCurriculum lector, IEscritorPerfil escritor)
    {
        _lector = lector;
        _escritor = escritor;
    }

    /// <summary>El perfil partido en secciones, con la fecha de su última modificación y su hash.</summary>
    /// <param name="motivoNoEditable">
    /// Por qué quien lo pide no puede guardarlo (lo decide la API: canal, modo y configuración), o null si puede.
    /// </param>
    /// <exception cref="ReglaNegocioException">Falta la carpeta Curriculum o el perfil, o no se puede leer (409).</exception>
    public async Task<PerfilDto> ObtenerAsync(string? motivoNoEditable, CancellationToken cancelacion = default) =>
        Dto(await _lector.LeerPerfilAsync(cancelacion), motivoNoEditable);

    /// <summary>
    /// Cambia el cuerpo de la sección <paramref name="indice"/> (en el orden del archivo) solo si el perfil sigue siendo el
    /// que se leyó (<see cref="GuardarSeccionPerfilDto.Hash"/>), y devuelve el perfil como ha quedado.
    /// </summary>
    /// <exception cref="ValidacionException">El markdown no vale, o el índice o el título no son los de una sección (400).</exception>
    /// <exception cref="ReglaNegocioException">
    /// El perfil ha cambiado, Claude está trabajando o no se ha podido guardar (<see cref="IEscritorPerfil.GuardarAsync"/>);
    /// o se ha guardado pero ya no se deja leer (409). Siempre con su <see cref="CodigosPerfil"/>.
    /// </exception>
    public async Task<PerfilDto> GuardarSeccionAsync(int indice, GuardarSeccionPerfilDto seccion)
    {
        // Antes de esperar turno ni leer nada: un texto que no vale no necesita el archivo para saberlo.
        DocumentoPerfil.ValidarSeccion(seccion.Markdown);

        return await GuardarAsync(seccion.Hash, texto =>
        {
            // Aquí el hash ya coincide: el perfil es el que se editó, así que un índice o un título que no cuadran son
            // un error de la petición (400), no un cambio del archivo.
            var documento = DocumentoPerfil.Partir(texto);
            if (indice < 0 || indice >= documento.Secciones.Count) throw new ValidacionException(MensajeSinSeccion, "indice");
            if (documento.Secciones[indice].Titulo != seccion.Titulo) throw new ValidacionException(MensajeOtraSeccion, "titulo");
            return documento.ReemplazarSeccion(indice, seccion.Titulo, seccion.Markdown).Recomponer();
        });
    }

    /// <summary>
    /// Deja la sección «Respuestas habituales de formularios» con <see cref="GuardarRespuestasHabitualesDto.Respuestas"/>
    /// (la crea al final si no existe, sin tocar el resto) si el perfil sigue siendo el que se leyó.
    /// </summary>
    /// <exception cref="ValidacionException">Una respuesta no vale, o la sección tiene otras líneas (400).</exception>
    /// <exception cref="ReglaNegocioException">Como <see cref="GuardarSeccionAsync"/>.</exception>
    public Task<PerfilDto> GuardarRespuestasHabitualesAsync(GuardarRespuestasHabitualesDto dto)
    {
        var markdown = RespuestasHabituales.Escribir(dto.Respuestas);
        return GuardarAsync(dto.Hash, texto => RespuestasHabituales.Poner(DocumentoPerfil.Partir(texto), markdown).Recomponer());
    }

    /// <summary>
    /// Cambia el perfil con <paramref name="transformar"/> si sigue siendo el de <paramref name="hash"/>
    /// (<see cref="IEscritorPerfil.GuardarAsync"/>) y devuelve cómo ha quedado. Lo usan guardar una sección y aplicar las
    /// propuestas de Claude.
    /// </summary>
    /// <exception cref="ReglaNegocioException">Como <see cref="GuardarSeccionAsync"/>, siempre con su <see cref="CodigosPerfil"/>.</exception>
    public async Task<PerfilDto> GuardarAsync(string hash, Func<string, string> transformar)
    {
        PerfilGuardado guardado;
        try
        {
            guardado = await _escritor.GuardarAsync(hash, transformar);
        }
        catch (ReglaNegocioException error) when (error.Codigo is null)
        {
            // Lo que no es «ha cambiado» ni «Claude trabaja» (no UTF-8, 60.000, solo lectura, sin copia, no se deja leer…):
            // no se ha guardado y el front conserva lo escrito.
            throw new ReglaNegocioException(error.Message, CodigosPerfil.NoGuardable);
        }

        TextoLeido leido;
        try
        {
            leido = await _lector.LeerPerfilAsync();
        }
        catch (ReglaNegocioException error)
        {
            // Ya está guardado (o no hacía falta): el 409 lo dice, y dónde está lo de antes.
            throw new ReglaNegocioException(
                guardado.Copia is { } copia ? EscritorPerfil.MensajeGuardadoSinPoderLeerlo(copia) : error.Message,
                CodigosPerfil.GuardadoSinComprobar);
        }

        // Si otro programa lo ha cambiado justo después de guardar (lo dice el escritor, o se ve al leerlo ahora), se
        // devuelve lo que hay ahora, con el aviso: lo de Eduardo ya no está en el archivo.
        var cambiadoDespues = guardado.Comprobacion == ComprobacionPerfil.Distinto || leido.Hash != guardado.Hash;
        var aviso = cambiadoDespues && guardado.Copia is { } copiaAntes ? EscritorPerfil.MensajeGuardadoPeroCambiado(copiaAntes) : null;
        return Dto(leido, motivoNoEditable: null) with { Aviso = aviso };
    }

    private static PerfilDto Dto(TextoLeido leido, string? motivoNoEditable)
    {
        var perfil = AnalizadorPerfil.Analizar(leido.Texto);
        // Se cuenta como al guardar (UTF-8 con el BOM); si no es UTF-8, el texto leído es lo que hay.
        var demasiadoLargo = (leido.CaracteresUtf8 ?? leido.Texto.Length) > EscritorPerfil.MaximoCaracteres;
        var noGuardable = leido.CaracteresUtf8 is null ? TextoCurriculum.MensajePerfilNoUtf8
            : demasiadoLargo ? MensajeYaDemasiadoLargo
            : null;
        return new PerfilDto(perfil.Titulo, leido.FechaModificacion, perfil.Introduccion, perfil.Secciones, leido.Hash,
            motivoNoEditable is null, demasiadoLargo, noGuardable, motivoNoEditable ?? noGuardable,
            RespuestasHabituales.Leer(perfil.Secciones));
    }
}
