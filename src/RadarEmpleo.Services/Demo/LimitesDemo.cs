using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Demo;

/// <summary>
/// Cuántas filas puede haber en la demo (<c>Demo:Topes</c>), entre todos los visitantes (D54). Lo sembrado cabe con
/// holgura: unas 25 candidaturas y empresas, como mucho 2 notas, 3 recordatorios y 5 cambios de estado por candidatura, y 3
/// recordatorios sueltos.
/// </summary>
public sealed class TopesDemo
{
    public int Candidaturas { get; init; } = 200;
    public int Empresas { get; init; } = 300;
    public int NotasPorCandidatura { get; init; } = 20;
    public int RecordatoriosPorCandidatura { get; init; } = 20;
    public int RecordatoriosSueltos { get; init; } = 60;
    public int CambiosEstadoPorCandidatura { get; init; } = 30;
}

/// <summary>
/// Los topes de filas de la demo, para que nadie pueda llenar la BD hasta el siguiente resembrado: al pasarlos, una
/// <see cref="ReglaNegocioException"/> (409) antes de guardar. Fuera de la demo (<see cref="Ninguno"/>) no hay tope. Se
/// cuenta en la misma BD en la que se va a guardar; dos peticiones a la vez pueden pasarse en una fila, y el limitador de
/// escrituras deja pocas.
/// </summary>
public sealed class LimitesDemo(TopesDemo? topes)
{
    public const string CodigoTope = "TopeDemo";

    /// <summary>El de Local: nunca pone tope.</summary>
    public static readonly LimitesDemo Ninguno = new(null);

    public static string MensajeTope(int tope, string que) =>
        $"La demo admite como mucho {tope} {que}; se vacía cada hora.";

    /// <summary>Antes de crear una candidatura.</summary>
    public async Task ExigirCandidaturaNuevaAsync(AppDbContext db)
    {
        if (topes is null) return;
        Exigir(await db.Candidaturas.CountAsync(), topes.Candidaturas, "candidaturas");
    }

    /// <summary>
    /// Antes de guardar una empresa nueva (un alta, o una edición con otro nombre). Al llegar al tope borra antes las que
    /// ya no tiene ninguna candidatura (las que dejan las ediciones y los borrados), y solo si sigue lleno da el 409.
    /// </summary>
    public async Task ExigirEmpresaNuevaAsync(AppDbContext db)
    {
        if (topes is null) return;
        if (await db.Empresas.CountAsync() >= topes.Empresas)
            await db.Empresas.Where(e => !e.Candidaturas.Any()).ExecuteDeleteAsync();
        Exigir(await db.Empresas.CountAsync(), topes.Empresas, "empresas");
    }

    /// <summary>Antes de añadir una nota a la candidatura <paramref name="candidaturaId"/>.</summary>
    public async Task ExigirNotaNuevaAsync(AppDbContext db, int candidaturaId)
    {
        if (topes is null) return;
        Exigir(await db.Notas.CountAsync(n => n.CandidaturaId == candidaturaId), topes.NotasPorCandidatura, "notas por candidatura");
    }

    /// <summary>Antes de apuntar un recordatorio, de la candidatura <paramref name="candidaturaId"/> o suelto (null).</summary>
    public async Task ExigirRecordatorioNuevoAsync(AppDbContext db, int? candidaturaId)
    {
        if (topes is null) return;
        if (candidaturaId is { } id)
            Exigir(await db.Recordatorios.CountAsync(r => r.CandidaturaId == id), topes.RecordatoriosPorCandidatura, "recordatorios por candidatura");
        else
            Exigir(await db.Recordatorios.CountAsync(r => r.CandidaturaId == null), topes.RecordatoriosSueltos, "recordatorios sin candidatura");
    }

    /// <summary>Antes de cambiar de estado la candidatura <paramref name="candidaturaId"/> (cada cambio es una fila del historial).</summary>
    public async Task ExigirCambioEstadoNuevoAsync(AppDbContext db, int candidaturaId)
    {
        if (topes is null) return;
        Exigir(await db.CambiosEstado.CountAsync(c => c.CandidaturaId == candidaturaId), topes.CambiosEstadoPorCandidatura,
            "cambios de estado por candidatura");
    }

    private static void Exigir(int hay, int tope, string que)
    {
        if (hay >= tope) throw new ReglaNegocioException(MensajeTope(tope, que), CodigoTope);
    }
}
