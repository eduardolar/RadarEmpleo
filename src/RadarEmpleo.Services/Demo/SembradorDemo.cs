using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using RadarEmpleo.Data;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Curriculum;
using RadarEmpleo.Services.Rastreos;

namespace RadarEmpleo.Services.Demo;

/// <summary>
/// Rellena la demo con datos inventados: vacía la BD dentro de una transacción y la vuelve a llenar con los métodos del
/// dominio (<see cref="Candidatura.Nueva"/>, <see cref="Candidatura.CambiarEstado"/>, <see cref="Candidatura.VincularDocumento"/>…),
/// nunca con un INSERT a mano: una regla nueva del dominio rompe el sembrador en los tests y no en la demo. Las fechas van
/// relativas a <see cref="IClock"/> en días de Madrid, así que Inicio siempre tiene algo vencido, algo para hoy y algo para
/// los próximos días. Antes prepara la Curriculum (<see cref="PreparadorCarpetaDemo"/>). Las empresas, las personas y los
/// enlaces son inventados (<c>example.com</c>). Nunca siembra en Local. Las ejecuciones de agentes y las preparaciones son de
/// <see cref="SembradorAgentesDemo"/>, y los envíos, de <see cref="SembradorEnviosDemo"/>. Al final, como la app después de
/// guardar, escribe el radar (<c>radar/candidaturas.md</c> y <c>radar/envios.md</c>) con <paramref name="exportador"/>.
/// </summary>
public sealed class SembradorDemo(IDbContextFactory<AppDbContext> factory, IClock reloj, OpcionesDemo opciones, PreparadorCarpetaDemo preparador,
    IExportadorRadar exportador)
{
    public const string MensajeBdAjena =
        "La demo solo se siembra en su propia base de datos (nueva o ya sembrada por la demo): nunca en la de por defecto, con una ruta relativa ni en una con datos de otro.";

    public const string MensajeSinRadar = "La demo se ha sembrado, pero no se ha podido escribir su radar (radar/candidaturas.md y radar/envios.md).";

    /// <summary>La marca de las BD de la demo (<c>PRAGMA application_id</c>, «RDEM»): solo se vacía una BD nueva o con ella.</summary>
    public const int MarcaBaseDatos = 0x5244454D;

    private static readonly string[] Portales = ["LinkedIn", "InfoJobs", "Web de la empresa", "Tecnoempleo"];

    /// <summary>
    /// Prepara la carpeta, deja la BD con los datos de la demo de hoy y escribe el radar. Si el radar no se ha podido
    /// escribir (el exportador ya lo dice en el log), la demo queda sembrada igual: lo decide quien llama. La API lo apunta
    /// y sigue; la consola de <c>regenerar-datos-demo.ps1</c> falla con <see cref="MensajeSinRadar"/>.
    /// </summary>
    /// <returns>True si el radar también ha quedado escrito.</returns>
    /// <exception cref="InvalidOperationException">No es la demo, la BD no es de la demo o la carpeta no es de la demo.</exception>
    public async Task<bool> SembrarAsync(CancellationToken cancelacion = default)
    {
        if (!opciones.EsDemo) throw new InvalidOperationException(PreparadorCarpetaDemo.MensajeLocal);
        await using var db = await factory.CreateDbContextAsync(cancelacion);
        await ExigirBdDeLaDemoAsync(db, cancelacion);

        // Primero la carpeta, construida aparte y cambiada por la de ahora (si no es de la demo, la BD no se toca), y después
        // la BD, de una vez.
        var ahora = reloj.AhoraUtc;
        var hoy = ReglasRecordatorio.DiaMadrid(ahora);
        var datos = new Datos(hoy, ahora);
        List<Rastreo> rastreos;
        SembradorAgentesDemo agentes;
        SembradorEnviosDemo envios;
        using (var nueva = preparador.Construir(hoy, ahora))
        {
            datos.Rellenar(nueva);
            rastreos = datos.Rastreos(nueva);
            agentes = new SembradorAgentesDemo(hoy, ahora, nueva);
            agentes.Rellenar(datos.Candidaturas);
            envios = new SembradorEnviosDemo(hoy, ahora, agentes);
            envios.Rellenar(datos.Candidaturas);
            nueva.Publicar();
        }

        await using var transaccion = await db.Database.BeginTransactionAsync(cancelacion);
        await ExigirBdDeLaDemoAsync(db, cancelacion);
        await VaciarAsync(db, cancelacion);
        await db.Database.ExecuteSqlRawAsync($"PRAGMA application_id = {MarcaBaseDatos}", cancelacion);
        db.Candidaturas.AddRange(datos.Candidaturas);
        db.Recordatorios.AddRange(datos.Sueltos);
        db.Preparaciones.AddRange(agentes.Preparaciones);
        await db.SaveChangesAsync(cancelacion);
        db.EjecucionesAgente.AddRange(agentes.Ejecuciones());
        db.Envios.AddRange(envios.Envios());

        // Las ofertas que ya están en el tablero, como al escanear: convertidas y enlazadas a su candidatura.
        var enElTablero = datos.Candidaturas.Where(c => c.Enlace is not null)
            .ToDictionary(c => Enlaces.ParaComparar(c.Enlace)!, c => c.Id);
        foreach (var oferta in rastreos.SelectMany(r => r.Ofertas))
        {
            if (enElTablero.TryGetValue(Enlaces.ParaComparar(oferta.Enlace)!, out var id)) oferta.Convertir(id, ahora);
        }
        db.Rastreos.AddRange(rastreos);
        await db.SaveChangesAsync(cancelacion);
        await transaccion.CommitAsync(cancelacion);

        return await exportador.ExportarAsync();
    }

    /// <summary>
    /// La BD tiene que ser un archivo con la ruta completa que no pueda ser la de Eduardo
    /// (<see cref="RutasProtegidas.EsBaseDatosDeVerdad"/>), o una en memoria; y nueva (sin la marca y sin datos) o ya sembrada por la demo (<see cref="MarcaBaseDatos"/>).
    /// </summary>
    private static async Task ExigirBdDeLaDemoAsync(AppDbContext db, CancellationToken cancelacion)
    {
        var ruta = db.Database.GetDbConnection().DataSource;
        // Sin nombre de archivo (SQLite lo deja vacío en una BD en memoria o temporal) no puede ser la de nadie.
        if (ruta is not ("" or ":memory:") && (!Path.IsPathFullyQualified(ruta) || RutasProtegidas.EsBaseDatosDeVerdad(ruta)))
            throw new InvalidOperationException(MensajeBdAjena);
        var marca = await db.Database.SqlQueryRaw<int>("SELECT application_id AS \"Value\" FROM pragma_application_id()").SingleAsync(cancelacion);
        if (marca == MarcaBaseDatos) return;
        if (marca != 0 || await db.Candidaturas.AnyAsync(cancelacion) || await db.Empresas.AnyAsync(cancelacion)
            || await db.Recordatorios.AnyAsync(cancelacion) || await db.Rastreos.AnyAsync(cancelacion)
            || await db.EjecucionesAgente.AnyAsync(cancelacion) || await db.Preparaciones.AnyAsync(cancelacion)
            || await db.Envios.AnyAsync(cancelacion))
            throw new InvalidOperationException(MensajeBdAjena);
    }

    /// <summary>Borra todo lo que guarda la app, de los hijos a los padres, y reinicia los ids (sembrar dos veces da lo mismo).</summary>
    private static async Task VaciarAsync(AppDbContext db, CancellationToken cancelacion)
    {
        await db.Envios.ExecuteDeleteAsync(cancelacion);
        await db.Documentos.ExecuteDeleteAsync(cancelacion);
        await db.Preparaciones.ExecuteDeleteAsync(cancelacion);
        await db.OfertasRastreo.ExecuteDeleteAsync(cancelacion);
        await db.Rastreos.ExecuteDeleteAsync(cancelacion);
        await db.EjecucionesAgente.ExecuteDeleteAsync(cancelacion);
        await db.Notas.ExecuteDeleteAsync(cancelacion);
        await db.CambiosEstado.ExecuteDeleteAsync(cancelacion);
        await db.Recordatorios.ExecuteDeleteAsync(cancelacion);
        await db.Candidaturas.ExecuteDeleteAsync(cancelacion);
        await db.Empresas.ExecuteDeleteAsync(cancelacion);
        await db.Database.ExecuteSqlRawAsync("DELETE FROM sqlite_sequence", cancelacion);
    }

    /// <summary>Los datos inventados de un día: las candidaturas con todo lo suyo, los recordatorios sueltos y el rastreo.</summary>
    private sealed class Datos(DateOnly hoy, DateTime ahora)
    {
        private readonly List<Empresa> _empresas = [];
        private string? _hashCv;
        private PreparadorCarpetaDemo.CarpetaNueva _carpeta = null!;

        public List<Candidatura> Candidaturas { get; } = [];
        public List<Recordatorio> Sueltos { get; } = [];

        /// <summary>Unas 25 candidaturas en los 7 estados. Los días son relativos a hoy (negativos, hacia atrás).</summary>
        public void Rellenar(PreparadorCarpetaDemo.CarpetaNueva carpeta)
        {
            _carpeta = carpeta;
            const EstadoCandidatura Preparada = EstadoCandidatura.Preparada, Enviada = EstadoCandidatura.Enviada,
                Entrevista = EstadoCandidatura.Entrevista, Descartada = EstadoCandidatura.Descartada, Cerrada = EstadoCandidatura.Cerrada;

            // Detectadas
            Pendiente(Alta("Nubeclara Software", "Desarrollador/a .NET Junior", Modalidad.Remoto, null, Encaje.Alto, -1),
                TipoRecordatorio.Plazo, "Plazo: la inscripción cierra en tres días", 3, 14);
            var atalaya = Alta("Atalaya Datos", "Programador/a C# y SQL Server", Modalidad.Hibrido, "Madrid", Encaje.Medio, -2);
            atalaya.Pega = "Piden dos años con SQL Server.";
            Pendiente(atalaya, TipoRecordatorio.Plazo, "Plazo: mandar el CV a Atalaya Datos", -1, 12);
            Alta("Cierzo Digital", "Desarrollador/a Angular", Modalidad.Remoto, null, Encaje.TiroLargo, -4, Origen.Rastreo);
            Alta("Granito Labs", "Programador/a Python para datos", Modalidad.Presencial, "Valencia", Encaje.SinValorar, -1);
            Mover(Mover(Alta("Lince Analítica", "Técnico/a de soporte con .NET", Modalidad.Hibrido, "Sevilla", Encaje.Medio, -6),
                Descartada, -5, MotivoDescarte.DecisionPropia), EstadoCandidatura.Detectada, -3, comentario: "Me lo he vuelto a pensar");

            // Preparadas, con su CV de esta semana (el de Faro Norte Sistemas lo publica su preparación: SembradorEnviosDemo)
            Nota(Mover(Alta("Faro Norte Sistemas", "Desarrollador/a Full Stack .NET y Angular", Modalidad.Remoto, null, Encaje.Alto, -5), Preparada, -1),
                "CV adaptado: destacar el proyecto de Angular y las pruebas automáticas.", -1);
            Cv(Mover(Alta("Marea Fintech", "Desarrollador/a backend .NET", Modalidad.Hibrido, "Barcelona", Encaje.Medio, -6), Preparada, -2),
                hoy, "MareaFintech", -2);
            Pendiente(Mover(Alta("Olivo Consultores", "Analista programador/a .NET", Modalidad.Presencial, "Madrid", Encaje.Medio, -8), Preparada, -3),
                TipoRecordatorio.Otro, "Pedir una carta de referencia a la tutora de prácticas", 0, 18);
            Mover(Alta("Pinar Cloud", "Desarrollador/a .NET con Azure", Modalidad.Remoto, null, Encaje.TiroLargo, -3), Preparada, -1);

            // Enviadas: el seguimiento a 7 días queda vencido, para hoy, para dentro de unos días o ya hecho
            // La de Quimera Games la pasa a Enviada su solicitud por LinkedIn, hace nueve días (SembradorEnviosDemo).
            Mover(Alta("Quimera Games", "Programador/a C# (Unity)", Modalidad.Remoto, null, Encaje.Medio, -12), Preparada, -10).Portal = "LinkedIn";
            Cv(Mover(Mover(Alta("Retama Salud", "Desarrollador/a .NET para software sanitario", Modalidad.Hibrido, "Zaragoza", Encaje.Alto, -10),
                Preparada, -8), Enviada, -7), hoy.AddDays(-7), "RetamaSalud", -8);
            // La de Sauce Energía la pasa a Enviada su correo, hace tres días (SembradorEnviosDemo).
            Mover(Alta("Sauce Energía", "Desarrollador/a de integraciones .NET", Modalidad.Remoto, null, Encaje.Medio, -5), Preparada, -4);
            Nota(SeguimientoHecho(Mover(Alta("Tejo Seguros", "Programador/a .NET Junior", Modalidad.Presencial, "Bilbao", Encaje.Medio, -16), Enviada, -12), -5),
                "Llamé el día del seguimiento: lo están revisando.", -5);
            SeguimientoHecho(Mover(Mover(Alta("Umbral Educación", "Desarrollador/a web (.NET y Angular)", Modalidad.Remoto, null, Encaje.Alto, -24),
                Preparada, -22), Enviada, -20), -13);
            SeguimientoHecho(Mover(Alta("Vereda Retail", "Desarrollador/a .NET para comercio electrónico", Modalidad.Hibrido, "Málaga", Encaje.TiroLargo, -45),
                Enviada, -40), -33);

            // Entrevistas: el seguimiento se cierra solo al pasar a Entrevista
            var zarzal = Mover(Mover(Mover(Alta("Zarzal Ingeniería", "Desarrollador/a .NET Junior", Modalidad.Hibrido, "Madrid", Encaje.Alto, -20),
                Preparada, -18), Enviada, -15), Entrevista, -4);
            Cv(Nota(Pendiente(zarzal, TipoRecordatorio.Entrevista, "Entrevista técnica con Zarzal Ingeniería", 1, 10, 30),
                "Repasar Entity Framework y las preguntas de SQL.", -3), hoy.AddDays(-7), "Zarzal", -18);
            var alcor = Mover(Mover(Alta("Alcor Movilidad", "Programador/a Angular y .NET", Modalidad.Remoto, null, Encaje.Medio, -18), Enviada, -14), Entrevista, -6);
            Pendiente(alcor, TipoRecordatorio.Entrevista, "Entrevista por videollamada con Alcor Movilidad", 0, 16);
            var llamada = Recordatorio(TipoRecordatorio.Entrevista, "Primera llamada con selección", -6, 12);
            llamada.MarcarHecho(Momento(-6, 12, 40));
            alcor.Recordatorios.Add(llamada);
            Pendiente(Mover(Mover(Alta("Bruma Studio", "Desarrollador/a C# backend", Modalidad.Presencial, "Sevilla", Encaje.Medio, -25), Enviada, -21), Entrevista, -9),
                TipoRecordatorio.Otro, "Escribir para preguntar por la segunda entrevista", -1, 10);

            // Oferta
            var cometa = Mover(Mover(Mover(Mover(Alta("Cometa Agro", "Desarrollador/a .NET", Modalidad.Remoto, null, Encaje.Alto, -30), Preparada, -28),
                Enviada, -27), Entrevista, -17), EstadoCandidatura.Oferta, -2);
            cometa.Salario = "26.000 € brutos al año";
            Nota(Pendiente(cometa, TipoRecordatorio.Plazo, "Responder a la oferta de Cometa Agro", 2, 12),
                "Oferta por escrito: contrato indefinido y 26.000 € brutos al año.", -2);

            // Descartadas, con su motivo
            Mover(Alta("Duna Telecom", "Desarrollador/a .NET Senior", Modalidad.Hibrido, "Madrid", Encaje.No, -14), Descartada, -13,
                MotivoDescarte.Experiencia, "Piden cinco años de experiencia.");
            Mover(Mover(Alta("Estela Consulting", "Consultor/a .NET con inglés C1", Modalidad.Remoto, null, Encaje.TiroLargo, -11), Enviada, -10),
                Descartada, -2, MotivoDescarte.Ingles, "La entrevista es entera en inglés.");
            Mover(Alta("Hiedra Logística", "Programador/a .NET para almacenes", Modalidad.Presencial, "Vigo", Encaje.Medio, -19), Descartada, -18,
                MotivoDescarte.Zona, "Presencial en Vigo, sin opción de teletrabajo.");
            Mover(Mover(Alta("Junco Media", "Desarrollador/a web junior", Modalidad.Remoto, null, Encaje.Medio, -26), Preparada, -25), Descartada, -23,
                MotivoDescarte.Salario, "Ofrecen 16.000 € al año.");

            // Cerradas
            Mover(Mover(Alta("Kelp Robótica", "Desarrollador/a C# para robótica", Modalidad.Presencial, "Madrid", Encaje.Medio, -60), Enviada, -55),
                Cerrada, -20, comentario: "Retiraron la oferta sin responder.");
            Mover(Mover(Mover(Alta("Lirio Banca", "Desarrollador/a .NET", Modalidad.Hibrido, "Madrid", Encaje.TiroLargo, -50), Enviada, -48),
                Entrevista, -40), Cerrada, -30, comentario: "Eligieron a otra persona.");

            // Sueltos, sin candidatura
            Sueltos.Add(Recordatorio(TipoRecordatorio.PublicacionLinkedIn, "Publicar en LinkedIn el resumen del portfolio", 2, 9));
            Sueltos.Add(Recordatorio(TipoRecordatorio.Otro, "Actualizar el portfolio con las capturas nuevas", 0, 13));
            var hecho = Recordatorio(TipoRecordatorio.Otro, "Revisar las ofertas del rastreo", 0, 9);
            hecho.MarcarHecho(ahora);
            Sueltos.Add(hecho);
        }

        /// <summary>
        /// El rastreo de hoy (con una oferta de una empresa que ya está en el tablero: «Puede que ya la tengas», y otra que ya
        /// es una candidatura) y los de ejemplo, leídos como los lee la app (<see cref="AnalizadorRastreo"/>).
        /// </summary>
        public List<Rastreo> Rastreos(PreparadorCarpetaDemo.CarpetaNueva carpeta)
        {
            var nombre = $"rastreo_{hoy.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.md";
            carpeta.Escribir($"{RutasCurriculum.CarpetaInformesRastreo}/{nombre}", $"""
                # Rastreo del {hoy.ToString("dd/MM", CultureInfo.InvariantCulture)} (demo con datos inventados)

                Ofertas inventadas para la demo de RadarEmpleo, de mejor a peor encaje.

                - **Alto · Retama Salud — Desarrollador/a .NET para la app de citas** (híbrido en Zaragoza). Pega: piden algo de Azure. https://empleo.example.com/ofertas/5001
                - **Alto · Cierzo Digital — Desarrollador/a Angular** (remoto). {Candidaturas.Single(c => c.Empresa.Nombre == "Cierzo Digital").Enlace}
                - **Medio · Mirlo Turismo — Programador/a .NET para reservas** (remoto). Pega: una guardia al mes. https://empleo.example.com/ofertas/5002
                - **Medio · Nogal Seguridad — Desarrollador/a backend C#** (híbrido en Madrid). https://empleo.example.com/ofertas/5003
                - **Tiro largo · Ópalo Pagos — Desarrollador/a .NET con Kubernetes** (remoto). Pega: piden tres años. https://empleo.example.com/ofertas/5004
                - **Descartada · Prisma Hostelería — Desarrollador/a PHP**, presencial en Cádiz. https://empleo.example.com/ofertas/5005
                """);

            var rastreos = new List<Rastreo>();
            var enlaces = new HashSet<string>(StringComparer.Ordinal);
            var informes = Directory.GetFiles(Path.Combine(carpeta.Ruta, RutasCurriculum.CarpetaInformesRastreo), "*.md").Order(StringComparer.Ordinal);
            foreach (var ruta in informes)
            {
                var relativa = $"{RutasCurriculum.CarpetaInformesRastreo}/{Path.GetFileName(ruta)}";
                foreach (var leido in AnalizadorRastreo.AnalizarInforme(relativa, File.ReadAllText(ruta)).Rastreos)
                {
                    var rastreo = new Rastreo
                    {
                        Clave = leido.Clave, Origen = leido.Origen, Titulo = leido.Titulo, Fecha = leido.Fecha, RutaInforme = leido.RutaInforme,
                        Hash = leido.Hash, TextoInforme = leido.Texto, FechaEscaneo = ahora
                    };
                    // La misma oferta en dos informes se guarda una vez, como al escanear.
                    foreach (var oferta in leido.Ofertas.Where(o => Enlaces.ParaComparar(o.Enlace) is { } clave && enlaces.Add(clave)))
                    {
                        rastreo.Ofertas.Add(new OfertaRastreo
                        {
                            Linea = oferta.Linea, TextoOriginal = oferta.TextoOriginal, Empresa = oferta.Empresa, Puesto = oferta.Puesto,
                            Enlace = oferta.Enlace, Encaje = oferta.Encaje, Pega = oferta.Pega, FechaEstado = ahora,
                            Estado = oferta.Ignorada ? EstadoOfertaRastreo.Ignorada : EstadoOfertaRastreo.Pendiente
                        });
                    }
                    rastreos.Add(rastreo);
                }
            }
            return rastreos;
        }

        /// <summary>Un momento de Madrid a <paramref name="dias"/> de hoy (negativo, hacia atrás), en UTC.</summary>
        private DateTime Momento(int dias, int hora, int minuto = 0) =>
            ReglasRecordatorio.FechaHoraUtc(hoy.AddDays(dias), new TimeOnly(hora, minuto));

        private Candidatura Alta(string empresa, string puesto, Modalidad modalidad, string? ubicacion, Encaje encaje, int dias,
            Origen origen = Origen.Manual)
        {
            var suya = _empresas.FirstOrDefault(e => e.Nombre == empresa);
            if (suya is null)
            {
                suya = new Empresa { Nombre = empresa, NombreNormalizado = NombresEmpresa.Normalizar(empresa) };
                _empresas.Add(suya);
            }
            var candidatura = Candidatura.Nueva(suya, puesto, Momento(dias, 9, 15), origen);
            candidatura.Modalidad = modalidad;
            candidatura.Ubicacion = ubicacion;
            candidatura.Encaje = encaje;
            candidatura.Portal = Portales[Candidaturas.Count % Portales.Length];
            candidatura.Enlace = Enlaces.Normalizar($"https://empleo.example.com/ofertas/{4001 + Candidaturas.Count}");
            Candidaturas.Add(candidatura);
            return candidatura;
        }

        private Candidatura Mover(Candidatura candidatura, EstadoCandidatura estado, int dias, MotivoDescarte? motivo = null,
            string? motivoTexto = null, string? comentario = null)
        {
            candidatura.CambiarEstado(estado, Momento(dias, 11, 30), Origen.Manual, motivo, motivoTexto, comentario);
            return candidatura;
        }

        private Candidatura Nota(Candidatura candidatura, string texto, int dias)
        {
            candidatura.Notas.Add(new Nota { Texto = texto, Fecha = Momento(dias, 17), Origen = Origen.Manual });
            return candidatura;
        }

        /// <summary>Da por hecho el seguimiento pendiente: ya ha pasado y sigue sin respuesta.</summary>
        private Candidatura SeguimientoHecho(Candidatura candidatura, int dias)
        {
            candidatura.Recordatorios.Single(r => r.Tipo == TipoRecordatorio.Seguimiento && !r.Hecho).MarcarHecho(Momento(dias, 9, 30));
            return candidatura;
        }

        private Recordatorio Recordatorio(TipoRecordatorio tipo, string titulo, int dias, int hora, int minuto = 0) =>
            new() { Tipo = tipo, Titulo = titulo, FechaHora = Momento(dias, hora, minuto) };

        private Candidatura Pendiente(Candidatura candidatura, TipoRecordatorio tipo, string titulo, int dias, int hora, int minuto = 0)
        {
            candidatura.Recordatorios.Add(Recordatorio(tipo, titulo, dias, hora, minuto));
            return candidatura;
        }

        /// <summary>El CV de ejemplo, copiado en la carpeta de la semana de <paramref name="semana"/> con el nombre de la empresa.</summary>
        private void Cv(Candidatura candidatura, DateOnly semana, string empresa, int dias)
        {
            var nombre = $"CV_Ejemplo_Persona_NET_{empresa}.pdf";
            var ruta = $"{RutasCurriculum.CarpetaCandidaturas}/{CarpetasSemana.Nombre(semana)}/{nombre}";
            _carpeta.CopiarDeEjemplo(PreparadorCarpetaDemo.CvDeEjemplo, ruta);
            _hashCv ??= Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(_carpeta.Ruta, ruta))));
            candidatura.VincularDocumento(TipoDocumento.CV, nombre, ruta, OrigenDocumento.Manual, Momento(dias, 12), _hashCv);
        }
    }
}
