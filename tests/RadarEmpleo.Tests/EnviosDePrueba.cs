using RadarEmpleo.Data;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Tests;

/// <summary>
/// Envíos guardados directamente en la BD, en el estado y con la fecha de estado que diga el test (para las listas: «Esperan
/// tu OK» y <c>GET /api/envios</c>). Cada uno con su candidatura y su preparación Lista, de una empresa inventada.
/// </summary>
internal static class EnviosDePrueba
{
    private static readonly AdjuntoEnvio Cv = new(1, "CV_Persona_Ejemplo_NET.pdf", 1000, new string('a', 64));

    /// <summary>
    /// Un envío por correo de <paramref name="empresa"/> en <paramref name="estado"/> desde <paramref name="fechaEstado"/> (los
    /// de la F10 se ponen a mano: ningún método lleva a ellos todavía); por un portal si <paramref name="canal"/> no es el correo.
    /// </summary>
    /// <returns>El id del envío.</returns>
    public static async Task<int> SembrarAsync(AppDbContext db, string empresa, EstadoEnvio estado, DateTime fechaEstado,
        CanalEnvio canal = CanalEnvio.Correo, string puesto = "Backend .NET")
    {
        var candidatura = Candidatura.Nueva(new Empresa { Nombre = empresa, NombreNormalizado = empresa.ToLowerInvariant() }, puesto,
            fechaEstado.AddDays(-3), Origen.Manual);
        db.Candidaturas.Add(candidatura);
        await db.SaveChangesAsync();
        var preparacion = Preparacion.Nueva(candidatura.Id, "Candidaturas/CV_Persona_Ejemplo.docx", "NET", false, "Semana", fechaEstado.AddDays(-1));
        db.Preparaciones.Add(preparacion);
        await db.SaveChangesAsync();

        var envio = canal == CanalEnvio.Correo
            ? Envio.Nuevo(candidatura.Id, preparacion.Id, "persona@outlook.example", "rrhh@empresa.example", "Candidatura",
                "Texto del correo que no sale en las listas.", [Cv], fechaEstado)
            : Envio.NuevoPorPortal(candidatura.Id, preparacion.Id, canal, "https://empresa.example/oferta/1", [Cv], fechaEstado);
        db.Envios.Add(envio);
        db.Entry(envio).Property(e => e.Estado).CurrentValue = estado;
        db.Entry(envio).Property(e => e.FechaEstado).CurrentValue = fechaEstado;
        await db.SaveChangesAsync();
        return envio.Id;
    }
}
