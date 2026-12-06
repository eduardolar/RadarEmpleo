using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Data;

/// <summary>
/// Contexto de EF Core sobre SQLite. Los servicios NO lo inyectan directamente: reciben un
/// <c>IDbContextFactory&lt;AppDbContext&gt;</c> y crean un contexto corto por operación.
/// Convenciones: enums como texto legible (<c>HasConversion&lt;string&gt;()</c>) y todas las
/// fechas en UTC (ver <see cref="ConversorUtc"/>).
/// </summary>
public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Empresa> Empresas => Set<Empresa>();
    public DbSet<Candidatura> Candidaturas => Set<Candidatura>();
    public DbSet<CambioEstado> CambiosEstado => Set<CambioEstado>();
    public DbSet<Nota> Notas => Set<Nota>();
    public DbSet<Recordatorio> Recordatorios => Set<Recordatorio>();
    public DbSet<Documento> Documentos => Set<Documento>();
    public DbSet<Rastreo> Rastreos => Set<Rastreo>();
    public DbSet<OfertaRastreo> OfertasRastreo => Set<OfertaRastreo>();
    public DbSet<EjecucionAgente> EjecucionesAgente => Set<EjecucionAgente>();
    public DbSet<Preparacion> Preparaciones => Set<Preparacion>();
    public DbSet<Envio> Envios => Set<Envio>();
    public DbSet<DispositivoMovil> DispositivosMovil => Set<DispositivoMovil>();
    public DbSet<SuscripcionAviso> SuscripcionesAviso => Set<SuscripcionAviso>();

    /// <summary>Índice único parcial de un documento vigente por tipo y candidatura.</summary>
    public const string IndiceVigentePorTipo = "IX_Documentos_CandidaturaId_Tipo_Vigente";

    /// <summary>Índice único parcial de una sola preparación activa por candidatura.</summary>
    public const string IndicePreparacionActiva = "IX_Preparaciones_CandidaturaId_Activa";

    /// <summary>Índice único parcial de un solo envío que ocupa (abierto, enviado o sin confirmar) por candidatura.</summary>
    public const string IndiceEnvioQueOcupa = "IX_Envios_CandidaturaId_Ocupa";

    /// <summary>
    /// SQLite guarda las fechas como texto sin zona: al leerlas EF las devuelve con
    /// <see cref="DateTimeKind.Unspecified"/>. Esta convención las marca como UTC al leer (y pasa a
    /// UTC cualquier fecha local al escribir), para que la API las serialice con la «Z» final.
    /// Se aplica también a las <c>DateTime?</c>.
    /// </summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<ConversorUtc>();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        // --- Enums guardados como texto legible ---
        b.Entity<Candidatura>().Property(x => x.Estado).HasConversion<string>();
        b.Entity<Candidatura>().Property(x => x.Modalidad).HasConversion<string>();
        b.Entity<Candidatura>().Property(x => x.Encaje).HasConversion<string>();
        b.Entity<Candidatura>().Property(x => x.MotivoDescarte).HasConversion<string>();
        b.Entity<Candidatura>().Property(x => x.Origen).HasConversion<string>();
        b.Entity<CambioEstado>().Property(x => x.De).HasConversion<string>();
        b.Entity<CambioEstado>().Property(x => x.A).HasConversion<string>();
        b.Entity<CambioEstado>().Property(x => x.Origen).HasConversion<string>();
        b.Entity<CambioEstado>().Property(x => x.MotivoDescarte).HasConversion<string>();
        b.Entity<Nota>().Property(x => x.Origen).HasConversion<string>();
        b.Entity<Recordatorio>().Property(x => x.Tipo).HasConversion<string>();
        b.Entity<Documento>().Property(x => x.Tipo).HasConversion<string>();
        b.Entity<Documento>().Property(x => x.Origen).HasConversion<string>();

        // --- Empresa: nombre normalizado único (no duplicar «Inditec, S.A.» e «inditec») ---
        b.Entity<Empresa>().HasIndex(e => e.NombreNormalizado).IsUnique();

        // --- Empresa 1-N Candidatura (no se borra una empresa con candidaturas) ---
        b.Entity<Candidatura>()
            .HasOne(c => c.Empresa).WithMany(e => e.Candidaturas)
            .HasForeignKey(c => c.EmpresaId).OnDelete(DeleteBehavior.Restrict);

        // --- Clave de importación única (nullable: SQLite admite varios NULL en un índice único) ---
        b.Entity<Candidatura>().HasIndex(c => c.ClaveImportacion).IsUnique();
        b.Entity<Candidatura>().HasIndex(c => c.Estado);

        // --- Concurrencia optimista: todo cambio (de datos o de estado) actualiza FechaUltimoCambio, así
        // que de dos peticiones que cambian a la vez la misma candidatura solo guarda la primera (la
        // segunda duplicaría el cambio de estado y el seguimiento) ---
        b.Entity<Candidatura>().Property(c => c.FechaUltimoCambio).IsConcurrencyToken();

        // --- Candidatura 1-N historial, notas y recordatorios, en cascada ---
        b.Entity<CambioEstado>()
            .HasOne(x => x.Candidatura).WithMany(c => c.Historial)
            .HasForeignKey(x => x.CandidaturaId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Nota>()
            .HasOne(x => x.Candidatura).WithMany(c => c.Notas)
            .HasForeignKey(x => x.CandidaturaId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Recordatorio>()
            .HasOne(x => x.Candidatura).WithMany(c => c.Recordatorios)
            .HasForeignKey(x => x.CandidaturaId).IsRequired(false).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Recordatorio>().HasIndex(r => r.FechaHora);
        // --- Concurrencia optimista de los recordatorios, sin columna nueva: de dos peticiones que marcan
        // o mueven a la vez el mismo recordatorio (Hoy, un cambio de estado, un «Deshacer») solo guarda la primera ---
        b.Entity<Recordatorio>().Property(r => r.Hecho).IsConcurrencyToken();
        b.Entity<Recordatorio>().Property(r => r.FechaHora).IsConcurrencyToken();

        // --- El historial apunta qué seguimiento creó o cerró cada cambio (para deshacerlo con exactitud).
        // Si el recordatorio desaparece, el apunte se queda sin él ---
        b.Entity<CambioEstado>()
            .HasOne(x => x.SeguimientoCreado).WithMany()
            .HasForeignKey(x => x.SeguimientoCreadoId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<CambioEstado>()
            .HasOne(x => x.SeguimientoCerrado).WithMany()
            .HasForeignKey(x => x.SeguimientoCerradoId).OnDelete(DeleteBehavior.SetNull);

        // --- Candidatura 1-N Documento, en cascada (solo borra filas: el archivo no se toca nunca) ---
        b.Entity<Documento>()
            .HasOne(d => d.Candidatura).WithMany(c => c.Documentos)
            .HasForeignKey(d => d.CandidaturaId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Documento>().HasIndex(d => new { d.CandidaturaId, d.RutaRelativa }).IsUnique();
        // Un solo vigente por tipo: lo garantiza Candidatura.VincularDocumento y, si dos peticiones
        // vinculan a la vez, también la BD (índice parcial: solo cuenta las filas vigentes).
        b.Entity<Documento>().HasIndex(d => new { d.CandidaturaId, d.Tipo }).IsUnique()
            .HasFilter("\"Vigente\" = 1").HasDatabaseName(IndiceVigentePorTipo);
        // Borrar la preparación no borra sus documentos de la ficha: solo los desenlaza.
        b.Entity<Documento>()
            .HasOne<Preparacion>().WithMany(p => p.Documentos)
            .HasForeignKey(d => d.PreparacionId).IsRequired(false).OnDelete(DeleteBehavior.SetNull);
        b.Entity<Documento>().HasIndex(d => d.PreparacionId);
        b.Entity<Documento>().Property(d => d.NombreArchivo).HasMaxLength(Documento.LargoNombreArchivo);
        b.Entity<Documento>().Property(d => d.RutaRelativa).HasMaxLength(Documento.LargoRutaRelativa);
        b.Entity<Documento>().Property(d => d.HashSha256).HasMaxLength(Documento.LargoHash);

        // --- Rastreos: uno por informe (Clave única) y cada oferta una sola vez en toda la tabla (Enlace único) ---
        b.Entity<Rastreo>().Property(r => r.Origen).HasConversion<string>();
        b.Entity<Rastreo>().HasIndex(r => r.Clave).IsUnique();
        b.Entity<Rastreo>().HasIndex(r => r.Fecha);
        // Borrar la ejecución no borra el rastreo: solo lo desenlaza.
        b.Entity<Rastreo>()
            .HasOne(r => r.EjecucionAgente).WithMany()
            .HasForeignKey(r => r.EjecucionAgenteId).IsRequired(false).OnDelete(DeleteBehavior.SetNull);
        b.Entity<Rastreo>().HasIndex(r => r.EjecucionAgenteId);
        b.Entity<Rastreo>().Property(r => r.Clave).HasMaxLength(Rastreo.LargoClave);
        b.Entity<Rastreo>().Property(r => r.Titulo).HasMaxLength(Rastreo.LargoTitulo);
        b.Entity<Rastreo>().Property(r => r.RutaInforme).HasMaxLength(Rastreo.LargoRutaInforme);
        b.Entity<Rastreo>().Property(r => r.Hash).HasMaxLength(Rastreo.LargoHash);

        b.Entity<OfertaRastreo>().Property(o => o.Encaje).HasConversion<string>();
        b.Entity<OfertaRastreo>().Property(o => o.Estado).HasConversion<string>();
        b.Entity<OfertaRastreo>()
            .HasOne(o => o.Rastreo).WithMany(r => r.Ofertas)
            .HasForeignKey(o => o.RastreoId).OnDelete(DeleteBehavior.Cascade);
        // Borrar la candidatura no borra la oferta: solo la desenlaza.
        b.Entity<OfertaRastreo>()
            .HasOne(o => o.Candidatura).WithMany()
            .HasForeignKey(o => o.CandidaturaId).IsRequired(false).OnDelete(DeleteBehavior.SetNull);
        b.Entity<OfertaRastreo>().HasIndex(o => o.Enlace).IsUnique();
        b.Entity<OfertaRastreo>().Property(o => o.Empresa).HasMaxLength(OfertaRastreo.LargoEmpresa);
        b.Entity<OfertaRastreo>().Property(o => o.Puesto).HasMaxLength(OfertaRastreo.LargoPuesto);
        b.Entity<OfertaRastreo>().Property(o => o.Enlace).HasMaxLength(OfertaRastreo.LargoEnlace);
        b.Entity<OfertaRastreo>().Property(o => o.Pega).HasMaxLength(OfertaRastreo.LargoPega);
        b.Entity<OfertaRastreo>().Property(o => o.MotivoApartada).HasMaxLength(OfertaRastreo.LargoMotivoApartada);

        // --- Ejecuciones de agentes: enums como texto; los importes en decimal y sumados en memoria (son
        // pocas filas al día y SQLite no suma decimal en el servidor) ---
        b.Entity<EjecucionAgente>(e =>
        {
            e.Property(x => x.Tarea).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Espera).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ParametrosJson).HasMaxLength(EjecucionAgente.LargoParametros);
            e.Property(x => x.QuienBloquea).HasMaxLength(EjecucionAgente.LargoQuien);
            e.Property(x => x.Modelo).HasMaxLength(EjecucionAgente.LargoModelo);
            e.Property(x => x.Resumen).HasMaxLength(EjecucionAgente.LargoResumen);
            e.Property(x => x.Error).HasMaxLength(EjecucionAgente.LargoError);
            e.Property(x => x.SesionClaude).HasMaxLength(EjecucionAgente.LargoSesion);
            e.Property(x => x.RutaLog).HasMaxLength(EjecucionAgente.LargoRutaLog);
            e.Property(x => x.HashRegistroAntes).HasMaxLength(EjecucionAgente.LargoHash);
            e.Property(x => x.HashRegistroDespues).HasMaxLength(EjecucionAgente.LargoHash);
            e.Property(x => x.HashPerfilAntes).HasMaxLength(EjecucionAgente.LargoHash);
            e.Property(x => x.HashPerfilDespues).HasMaxLength(EjecucionAgente.LargoHash);
            e.HasIndex(x => x.Estado);
            e.HasIndex(x => new { x.Tarea, x.CandidaturaId });
            e.HasIndex(x => x.Inicio);
            // Borrar la candidatura deja la ejecución en la lista, sin ella.
            e.HasOne(x => x.Candidatura).WithMany()
                .HasForeignKey(x => x.CandidaturaId).IsRequired(false).OnDelete(DeleteBehavior.SetNull);
            // Borrar la preparación deja sus ejecuciones en la lista, sin ella.
            e.HasOne<Preparacion>().WithMany()
                .HasForeignKey(x => x.PreparacionId).IsRequired(false).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => x.PreparacionId);
            // EnvioId sin clave foránea: su tabla llega en la F9-F10.
        });

        // --- Preparaciones de CV y carta (F8): enums como texto; se borran con su candidatura ---
        b.Entity<Preparacion>(p =>
        {
            p.ToTable("Preparaciones");
            // Concurrencia optimista sin columna nueva: todo cambio de estado toca Estado o Paso, así que de dos
            // peticiones a la vez sobre la misma preparación (Cancelar y el resultado de un paso) solo guarda la primera.
            p.Property(x => x.Estado).HasConversion<string>().HasMaxLength(20).IsConcurrencyToken();
            p.Property(x => x.Paso).IsConcurrencyToken();
            p.Property(x => x.Veredicto).HasConversion<string>().HasMaxLength(20);
            p.Property(x => x.CanalPrevisto).HasConversion<string>().HasMaxLength(20);
            p.Property(x => x.EstadoAlFallar).HasConversion<string>().HasMaxLength(20);
            p.Property(x => x.EstadoAntesDeRevisar).HasConversion<string>().HasMaxLength(20);
            p.Property(x => x.AvisoRevision).HasMaxLength(Preparacion.LargoError);
            p.Property(x => x.CvPartidaRuta).HasMaxLength(Preparacion.LargoRuta);
            p.Property(x => x.Stack).HasMaxLength(Preparacion.LargoStack);
            p.Property(x => x.CarpetaSemana).HasMaxLength(Preparacion.LargoCarpetaSemana);
            p.Property(x => x.DestinoCorreo).HasMaxLength(Preparacion.LargoDestinoCorreo);
            p.Property(x => x.Error).HasMaxLength(Preparacion.LargoError);
            p.HasOne(x => x.Candidatura).WithMany()
                .HasForeignKey(x => x.CandidaturaId).OnDelete(DeleteBehavior.Cascade);
            p.HasIndex(x => x.CandidaturaId);
            // Una sola preparación trabajando por candidatura: si dos peticiones la piden a la vez, la BD rechaza la
            // segunda (índice parcial: solo cuenta las activas, Preparacion.EstadosActivos).
            p.HasIndex(x => x.CandidaturaId, IndicePreparacionActiva).IsUnique()
                .HasFilter(FiltroEstados(Preparacion.EstadosActivos));
        });

        // --- Envíos de candidaturas (F9): enums como texto; se borran con su candidatura, pero una preparación con
        // envíos no se puede borrar (de ella salen los adjuntos que se mandaron). Con NoAction y no Restrict: SQLite
        // comprueba la clave al final de la sentencia, así que la cascada desde la candidatura (que borra a la vez la
        // preparación y sus envíos) funciona en cualquier orden, también si una migración reconstruye Preparaciones ---
        b.Entity<Envio>(e =>
        {
            e.ToTable("Envios");
            // Concurrencia optimista sin columna nueva: todo paso cambia Estado y toda edición del borrador cambia
            // HashResumen, así que de dos peticiones a la vez (dos «Enviar correo», o editar y enviar) solo guarda la
            // primera, y nunca se marca como enviándose un contenido distinto del que se comprobó.
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(20).IsConcurrencyToken();
            e.Property(x => x.HashResumen).HasMaxLength(Envio.LargoHash).IsConcurrencyToken();
            e.Property(x => x.Canal).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Modo).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Destino).HasMaxLength(Envio.LargoDestino);
            e.Property(x => x.Asunto).HasMaxLength(Envio.LargoAsunto);
            e.Property(x => x.Cuerpo).HasMaxLength(Envio.LargoCuerpo);
            e.Property(x => x.CuentaRemitente).HasMaxLength(Envio.LargoCuenta);
            e.Property(x => x.TextoConfirmacion).HasMaxLength(Envio.LargoTextoConfirmacion);
            e.Property(x => x.Error).HasMaxLength(Envio.LargoError);
            e.HasOne(x => x.Candidatura).WithMany()
                .HasForeignKey(x => x.CandidaturaId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Preparacion).WithMany()
                .HasForeignKey(x => x.PreparacionId).OnDelete(DeleteBehavior.NoAction);
            e.HasIndex(x => x.CandidaturaId);
            e.HasIndex(x => x.PreparacionId);
            // Un solo envío que ocupa por candidatura: si dos peticiones lo crean a la vez, la BD rechaza el segundo
            // (índice parcial: solo cuentan Envio.EstadosQueOcupan, por cualquier canal; uno Cancelado, Fallido o con la
            // oferta cerrada deja preparar otro).
            e.HasIndex(x => x.CandidaturaId, IndiceEnvioQueOcupa).IsUnique()
                .HasFilter(FiltroEstados(Envio.EstadosQueOcupan));
        });

        // --- Móviles vinculados (F12): solo el hash del código, único (así se busca el móvil de una petición) ---
        b.Entity<DispositivoMovil>(d =>
        {
            d.ToTable("DispositivosMovil");
            d.Property(x => x.Nombre).HasMaxLength(DispositivoMovil.LargoNombre);
            d.Property(x => x.HashToken).HasMaxLength(DispositivoMovil.LargoHash);
            d.HasIndex(x => x.HashToken).IsUnique();
        });

        // --- Avisos (F12): una suscripción por móvil; se va con él (al borrarlo y, por el disparador de la migración, al desvincularlo) ---
        b.Entity<SuscripcionAviso>(s =>
        {
            s.ToTable("SuscripcionesAviso");
            s.Property(x => x.Endpoint).HasMaxLength(SuscripcionAviso.LargoEndpoint);
            s.Property(x => x.P256dh).HasMaxLength(SuscripcionAviso.LargoP256dh);
            s.Property(x => x.Auth).HasMaxLength(SuscripcionAviso.LargoAuth);
            s.HasOne(x => x.DispositivoMovil).WithMany().HasForeignKey(x => x.DispositivoMovilId).OnDelete(DeleteBehavior.Cascade);
            s.HasIndex(x => x.DispositivoMovilId).IsUnique();
        });
    }

    /// <summary>Filtro de un índice parcial: <c>"Estado" IN ('A', 'B')</c>, con los enums como se guardan (texto).</summary>
    private static string FiltroEstados<T>(IEnumerable<T> estados) where T : struct, Enum =>
        $"\"Estado\" IN ({string.Join(", ", estados.Select(e => $"'{e}'"))})";
}

/// <summary>
/// Conversor de fechas para SQLite: al escribir pasa a UTC con <see cref="Fechas.AUtc"/> (las
/// <see cref="DateTimeKind.Unspecified"/> se dan por UTC) y al leer marca la fecha como
/// <see cref="DateTimeKind.Utc"/>.
/// </summary>
public sealed class ConversorUtc : ValueConverter<DateTime, DateTime>
{
    public ConversorUtc()
        : base(
            v => Fechas.AUtc(v),
            v => DateTime.SpecifyKind(v, DateTimeKind.Utc))
    {
    }
}
