using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Services.Agentes;

/// <summary>Lo que ha hecho una publicación.</summary>
/// <param name="Pdf">Los PDF vinculados (el CV y, si la hay, la carta), como rutas dentro de Curriculum con «/».</param>
/// <param name="CandidaturaPreparada">La candidatura ha pasado de Detectada a Preparada; false si ya estaba en otro estado
/// (entonces no se toca y se deja una nota en la ficha que lo dice).</param>
public sealed record Publicacion(IReadOnlyList<string> Pdf, bool CandidaturaPreparada);

/// <summary>
/// Publica los documentos de una <see cref="Preparacion"/> que queda Lista (F8, D3): con el veredicto Lista del revisor o
/// con «Usarla igualmente». En el mismo guardado que el cambio de estado de la preparación:
/// <list type="number">
/// <item>Copia el .docx y el .pdf de la última vuelta (<see cref="CarpetaPreparacion"/>) a la carpeta de la semana de la
/// preparación con <see cref="EscritorCandidaturas"/> (solo archivos nuevos, sin pisar: «_2»…).</item>
/// <item>Vincula los PDF a la ficha (<see cref="Candidatura.VincularDocumento"/>, <see cref="OrigenDocumento.Preparacion"/>,
/// con su preparación, páginas y SHA-256); el .docx queda al lado, sin vincular.</item>
/// <item>Pasa la candidatura de Detectada a Preparada (origen Agente). Si ya no está en Detectada no la toca y lo dice en
/// una nota de la ficha (si ha vinculado algún documento nuevo: si no, no hay nada que contar).</item>
/// </list>
/// Se puede repetir sin duplicar nada: un archivo que ya está en la carpeta con el mismo contenido se reutiliza y una ruta
/// que ya está en la ficha no se vuelve a vincular. Los archivos se copian antes de guardar: si el guardado falla, la
/// siguiente vez se reutilizan. Nunca se borra nada de Curriculum.
/// Leer, cambiar, copiar y guardar van dentro del cerrojo de la cola (<see cref="ColaEjecuciones.Cerrojo"/>), el mismo de
/// «Cancelar» y «Reintentar»: así no se pueden colar entre la copia y el guardado y dejar archivos sueltos en la semana.
/// Quien lo llama no puede tener ya el cerrojo.
/// </summary>
public sealed class PublicadorPreparacion(IDbContextFactory<AppDbContext> factory, IClock reloj, RutasCurriculum rutas,
    OpcionesPreparacion opcionesPreparacion, OpcionesEjecutor opciones, IExportadorRadar exportador, ColaEjecuciones cola,
    ILogger<PublicadorPreparacion> log, EscriturasDeLaApp? escrituras = null)
{
    /// <summary>
    /// Las páginas de lo que se publica: las reglas de la app (<see cref="ReglasCandidatura"/>) solo dejan pasar al revisor,
    /// y por tanto a Lista o a «Usarla igualmente», documentos de una página.
    /// </summary>
    public const int PaginasPublicadas = 1;

    /// <summary>Veces que se repite si la candidatura o la preparación cambian entre medias.</summary>
    private const int Intentos = 3;

    public const string MensajeSinDocumentos =
        "No están los documentos de la última vuelta de esta preparación: pulsa «Corregir otra vez» o empieza otra.";
    public const string MensajeNoSeCopia =
        "No se han podido dejar el CV y la carta en la carpeta de la semana: puede que esté abierta o bloqueada. Vuelve a intentarlo.";
    public const string ComentarioPreparada = "CV y carta preparados por la app.";
    public const string NotaNoDetectada =
        "La app ha dejado el CV y la carta preparados en la carpeta de la semana y en la ficha, pero no ha cambiado el estado " +
        "de la candidatura porque ya no estaba en «Detectada».";

    /// <summary>
    /// Lee la preparación con su candidatura, le aplica <paramref name="cambiar"/> (el cambio de estado del dominio, que
    /// puede lanzar), publica sus documentos y lo guarda todo junto; luego actualiza el radar. Si al guardar la preparación
    /// o la candidatura han cambiado entre medias, lo repite desde el principio.
    /// </summary>
    /// <param name="cambiar">Devuelve false si la preparación ya no está en el paso de quien la publica: entonces no se hace nada.</param>
    /// <returns>La preparación como queda y lo publicado; null si no existe o <paramref name="cambiar"/> devuelve false.</returns>
    /// <exception cref="ReglaNegocioException">Lo que lance <paramref name="cambiar"/>; no se puede publicar (con su
    /// <see cref="CodigosPreparacion"/>); o ha cambiado entre medias todas las veces (<see cref="CodigosPreparacion.Cambiada"/>).</exception>
    public async Task<(Preparacion Preparacion, Publicacion Publicacion)?> PublicarAsync(int preparacionId, Func<Preparacion, bool> cambiar,
        CancellationToken cancelacion)
    {
        (Preparacion, Publicacion)? hecho;
        await cola.Cerrojo.WaitAsync(cancelacion);
        try
        {
            hecho = await PublicarEnElCerrojoAsync(preparacionId, cambiar, cancelacion);
        }
        finally
        {
            cola.Cerrojo.Release();
        }
        if (hecho is not null) await exportador.ExportarAsync();
        return hecho;
    }

    private async Task<(Preparacion, Publicacion)?> PublicarEnElCerrojoAsync(int preparacionId, Func<Preparacion, bool> cambiar,
        CancellationToken cancelacion)
    {
        for (var intento = 1; ; intento++)
        {
            await using var db = await factory.CreateDbContextAsync(cancelacion);
            var preparacion = await db.Preparaciones
                .Include(p => p.Candidatura).ThenInclude(c => c.Empresa)
                .Include(p => p.Candidatura).ThenInclude(c => c.Documentos)
                .Include(p => p.Candidatura).ThenInclude(c => c.Recordatorios)
                .FirstOrDefaultAsync(p => p.Id == preparacionId, cancelacion);
            if (preparacion is null || !cambiar(preparacion)) return null;
            var publicacion = Publicar(db, preparacion);
            try
            {
                await db.SaveChangesAsync(cancelacion);
            }
            catch (DbUpdateConcurrencyException) when (intento < Intentos)
            {
                // Un cambio de la ficha u otra API sobre la misma BD entre medias: se vuelve a leer (los archivos ya copiados se reutilizan).
                continue;
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new ReglaNegocioException(OrquestadorPreparacion.MensajeCambiada, CodigosPreparacion.Cambiada);
            }
            return (preparacion, publicacion);
        }
    }

    /// <summary>Copia y vincula en <paramref name="db"/>, sin guardar.</summary>
    private Publicacion Publicar(AppDbContext db, Preparacion preparacion)
    {
        if (!rutas.HayCarpeta) throw new ReglaNegocioException(RutasCurriculum.MensajeSinCarpeta, CodigosPreparacion.SinCarpetaCurriculum);
        try
        {
            NombresCandidatura.Persona(opcionesPreparacion.NombreArchivos);
        }
        catch (ReglaNegocioException error)
        {
            throw new ReglaNegocioException(error.Message, CodigosPreparacion.SinNombreArchivos);
        }

        var carpeta = new CarpetaPreparacion(opciones.CarpetaPreparaciones, preparacion.Id);
        TipoDocumento[] tipos = preparacion.ConCarta ? [TipoDocumento.CV, TipoDocumento.Carta] : [TipoDocumento.CV];
        var archivos = tipos.SelectMany(t => new[]
        {
            new ArchivoCandidatura(t, carpeta.Docx(preparacion.Vuelta, t)),
            new ArchivoCandidatura(t, carpeta.Pdf(preparacion.Vuelta, t))
        }).ToList();
        if (!archivos.All(a => File.Exists(a.Origen)))
            throw new ReglaNegocioException(carpeta.Existe ? MensajeSinDocumentos : CarpetaPreparacion.MensajeBorrada, CodigosPreparacion.NoPublicada);

        var candidatura = preparacion.Candidatura;
        var ahora = reloj.AhoraUtc;
        IReadOnlyList<ArchivoEscrito> escritos;
        string[] hashes;
        try
        {
            escritos = new EscritorCandidaturas(rutas, reloj, opcionesPreparacion.NombreArchivos, escrituras)
                .Escribir(preparacion.Stack, candidatura.Empresa.Nombre, archivos, preparacion.CarpetaSemana, reutilizarIguales: true);
            // Aquí también: si el original desaparece o se bloquea justo ahora, es lo mismo que no poder copiarlo.
            hashes = [.. archivos.Select(a => Hash(a.Origen))];
        }
        catch (ReglaNegocioException error)
        {
            // Los 99 sufijos ocupados, u otro archivo con el mismo nombre que aparece mientras se copia.
            throw new ReglaNegocioException(error.Message, CodigosPreparacion.NoPublicada);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ValidacionException)
        {
            log.LogError("No se han podido copiar los documentos de la preparación {Id} a la carpeta de la semana ({Fallo}).", preparacion.Id,
                DatosEnLog.Fallo(error));
            throw new ReglaNegocioException(MensajeNoSeCopia, CodigosPreparacion.NoPublicada);
        }

        var pdf = new List<string>();
        var vinculados = 0;
        for (var i = 0; i < archivos.Count; i++)
        {
            var escrito = escritos[i];
            if (!escrito.RutaRelativa.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) continue;
            pdf.Add(escrito.RutaRelativa);
            // Ya en la ficha (se publica otra vez lo mismo): no se duplica.
            if (candidatura.Documentos.Any(d => string.Equals(d.RutaRelativa, escrito.RutaRelativa, StringComparison.OrdinalIgnoreCase)))
                continue;
            var documento = candidatura.VincularDocumento(escrito.Tipo, Path.GetFileName(escrito.RutaRelativa), escrito.RutaRelativa,
                OrigenDocumento.Preparacion, ahora, hashes[i]);
            documento.PreparacionId = preparacion.Id;
            documento.Paginas = PaginasPublicadas;
            vinculados++;
        }

        var preparada = candidatura.Estado == EstadoCandidatura.Detectada;
        if (preparada)
            candidatura.CambiarEstado(EstadoCandidatura.Preparada, ahora, Origen.Agente, comentario: ComentarioPreparada);
        // Sin ningún documento nuevo en la ficha (se publica otra vez lo mismo: «Usarla igualmente» tras una revisión otra
        // vez de una que ya estaba Lista) no hay nada que contar.
        else if (vinculados > 0)
            db.Notas.Add(new Nota { CandidaturaId = candidatura.Id, Texto = NotaNoDetectada, Fecha = ahora, Origen = Origen.Agente });
        return new Publicacion(pdf, preparada);
    }

    private static string Hash(string ruta)
    {
        using var archivo = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexStringLower(SHA256.HashData(archivo));
    }
}
