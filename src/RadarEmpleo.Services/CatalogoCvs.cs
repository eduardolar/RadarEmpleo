using System.Text.RegularExpressions;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;
using Microsoft.EntityFrameworkCore;

namespace RadarEmpleo.Services;

/// <summary>Un CV de partida con el stack de su nombre (si es de la persona configurada).</summary>
public sealed record CvOfrecido(CvPartidaDto Dto, string? Stack);

/// <summary>Lo leído de Curriculum para elegir un CV.</summary>
/// <param name="Archivos">Todo lo que se puede vincular (ya validado por <see cref="RutaSegura"/>); vacío sin carpeta o si no se ha podido leer.</param>
/// <param name="Cvs">Los CV que se ofrecen (<see cref="CatalogoCvs.Ofrecidos"/>), del más nuevo al más viejo.</param>
/// <param name="Ilegible">La carpeta no se ha podido leer (un fallo de disco o de permisos).</param>
public sealed record CvsCurriculum(IReadOnlyList<ArchivoDisponible> Archivos, IReadOnlyList<CvOfrecido> Cvs, bool Ilegible);

/// <summary>
/// Los CV en Word de Curriculum que la app ofrece: como punto de partida de una preparación (F8, <see cref="PreparacionesService"/>)
/// o como fuente de una tarea de Claude. Solo lee: nunca escribe en Curriculum.
/// </summary>
public sealed partial class CatalogoCvs(ILectorCurriculum lector, RutasCurriculum rutas, OpcionesPreparacion opciones)
{
    [GeneratedRegex("[A-Za-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex Palabras();

    /// <summary>La persona de los nombres, o null si falta en la configuración o no tiene la forma esperada.</summary>
    public string? Persona()
    {
        try
        {
            return NombresCandidatura.Persona(opciones.NombreArchivos);
        }
        catch (ReglaNegocioException)
        {
            return null;
        }
    }

    /// <summary>
    /// Lee Curriculum y los CV que se ofrecen, con la <paramref name="persona"/> de los nombres (para el stack y la carta) y
    /// las empresas de la app (para reconocer la carta de cada CV). Nunca lanza por los archivos de Curriculum: si no se
    /// pueden leer, sale <see cref="CvsCurriculum.Ilegible"/>.
    /// </summary>
    public async Task<CvsCurriculum> LeerAsync(AppDbContext db, string? persona, CancellationToken cancelacion)
    {
        IReadOnlyList<ArchivoDisponible> archivos = [];
        var ilegible = false;
        try
        {
            if (rutas.HayCarpeta) archivos = lector.LeerDocumentosDisponibles();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ilegible = true;
        }
        var empresas = await db.Empresas.AsNoTracking().Select(e => e.Nombre).ToListAsync(cancelacion);
        return new CvsCurriculum(archivos, Ofrecidos(archivos, persona, empresas), ilegible);
    }

    /// <summary>
    /// Los «CV_*.docx» que se pueden vincular (ya validados por <see cref="RutaSegura"/>), del más nuevo al más viejo, con su
    /// carta si está al lado (<see cref="NombresCandidatura.CartaDe"/>). Con la persona, el stack es la palabra que sigue a «CV_&lt;Persona&gt;_».
    /// </summary>
    public static List<CvOfrecido> Ofrecidos(IReadOnlyList<ArchivoDisponible> archivos, string? persona, IReadOnlyList<string> empresas)
    {
        var porCarpeta = archivos.ToLookup(a => a.Carpeta, a => a.NombreArchivo);
        return archivos
            .Where(a => a.NombreArchivo.StartsWith("CV_", StringComparison.OrdinalIgnoreCase)
                && a.NombreArchivo.EndsWith(".docx", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(a => a.FechaModificacion).ThenBy(a => a.RutaRelativa, StringComparer.Ordinal)
            .Select(a =>
            {
                string? stack = null;
                var prefijo = $"CV_{persona}_";
                if (persona is not null && a.NombreArchivo.StartsWith(prefijo, StringComparison.OrdinalIgnoreCase))
                {
                    var resto = Path.GetFileNameWithoutExtension(a.NombreArchivo)[prefijo.Length..].Split('_', 2);
                    if (resto.Length == 2 && Palabras().Match(resto[0]) is { Success: true } m && m.Length == resto[0].Length
                        && resto[0].Length <= NombresCandidatura.LargoStack)
                        stack = resto[0];
                }
                var tieneCarta = NombresCandidatura.CartaDe(a.NombreArchivo, porCarpeta[a.Carpeta], persona, empresas) is not null;
                return new CvOfrecido(new CvPartidaDto(a.RutaRelativa, a.NombreArchivo, a.Carpeta, a.FechaModificacion, tieneCarta), stack);
            })
            .ToList();
    }

    /// <summary>El stack de algún CV que sale como palabra en el puesto («NET» en «Desarrollador .NET»); el del más nuevo.</summary>
    public static string? StackSugerido(IReadOnlyList<CvOfrecido> cvs, string puesto)
    {
        var palabras = Palabras().Matches(puesto).Select(m => m.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return cvs.Select(c => c.Stack).FirstOrDefault(s => s is not null && palabras.Contains(s));
    }
}
