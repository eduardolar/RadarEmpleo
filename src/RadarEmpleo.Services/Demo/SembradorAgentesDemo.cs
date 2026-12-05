using System.Text.Json;
using System.Text.Json.Serialization;
using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Contratos;
using RadarEmpleo.Services.Curriculum;

namespace RadarEmpleo.Services.Demo;

/// <summary>
/// Lo que hizo Claude en la demo (F13, PR 6), sembrado con los métodos del dominio como el resto de <see cref="SembradorDemo"/>:
/// dos análisis de encaje y un rastreo terminados con su <c>ResultadoJson</c>, tres preparaciones (Lista con sus PDF en la
/// ficha y un aviso para revisar a mano, ConFallos y Error; las dos Lista de los envíos son de <see cref="SembradorEnviosDemo"/>)
/// y unas propuestas de «Mejorar el perfil» atadas al hash del
/// perfil de la demo, para que no salgan como «el perfil ha cambiado». Todo inventado: «Persona Ejemplo», empresas
/// ficticias y rutas relativas a la Curriculum (la demo enseña la preparación entera por el canal público). Lo de hoy nunca
/// termina después de <paramref name="ahora"/> menos <see cref="Margen"/>: si se siembra de madrugada, se adelanta entero.
/// </summary>
internal sealed class SembradorAgentesDemo(DateOnly hoy, DateTime ahora, PreparadorCarpetaDemo.CarpetaNueva carpeta)
{
    /// <summary>Lo más tarde que puede haber terminado algo sembrado: unos minutos antes de sembrar.</summary>
    internal static readonly TimeSpan Margen = TimeSpan.FromMinutes(15);

    /// <summary>
    /// El CV de partida de las preparaciones: el .docx de plantilla de <c>datos-ejemplo</c>, que <see cref="PreparadorCarpetaDemo"/>
    /// ya copia con el resto de <c>Candidaturas</c>.
    /// </summary>
    public const string CvPartida = "Candidaturas/plantillas/CV_Ejemplo_Persona_NET_Plantilla.docx";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly List<(EjecucionAgente Ejecucion, Candidatura? Candidatura)> _ejecuciones = [];
    private readonly Dictionary<Documento, long> _bytes = [];

    public List<Preparacion> Preparaciones { get; } = [];

    /// <summary>Las ejecuciones, con sus parámetros ya puestos: llamar después de guardar las candidaturas (necesitan su id).</summary>
    public IEnumerable<EjecucionAgente> Ejecuciones()
    {
        foreach (var (ejecucion, candidatura) in _ejecuciones.Where(e => e.Candidatura is not null))
            ejecucion.ParametrosJson = JsonSerializer.Serialize(new { candidaturaId = candidatura!.Id });
        return _ejecuciones.Select(e => e.Ejecucion);
    }

    /// <summary>Escribe los documentos en la carpeta nueva y deja preparadas las preparaciones y las ejecuciones.</summary>
    public void Rellenar(IReadOnlyList<Candidatura> candidaturas)
    {
        Candidatura De(string empresa) => candidaturas.Single(c => c.Empresa.Nombre == empresa);
        var hashPerfil = HashDe(RutasCurriculum.ArchivoPerfil);
        var hashRegistro = HashDe(RutasCurriculum.ArchivoRegistro);

        // Análisis de encaje: los de dos candidaturas detectadas, como los deja el manejador.
        Ejecucion(TareaAgente.AnalizarEncaje, DefinicionesTareas.AnalizarEncaje, De("Nubeclara Software"), -1, 0.16m, 4,
            "Encaje Alto: .NET y remoto, como pide el perfil de ejemplo.",
            Serializar(new ResultadoAnalisisEncaje(Encaje.Alto, "",
                "**Oferta inventada para la demo.**\n\n- Puesto: .NET junior, encaja con el perfil de ejemplo.\n- Modalidad: remoto, sin problema.")),
            hashRegistro, hashPerfil);
        Ejecucion(TareaAgente.AnalizarEncaje, DefinicionesTareas.AnalizarEncaje, De("Atalaya Datos"), -2, 0.19m, 5,
            "Encaje Medio: piden dos años con SQL Server.",
            Serializar(new ResultadoAnalisisEncaje(Encaje.Medio, "Piden dos años con SQL Server.",
                "**Oferta inventada para la demo.**\n\n- Puesto: C# y SQL Server.\n- Modalidad: híbrido en Madrid.\n- Pega: la experiencia con SQL Server.")),
            hashRegistro, hashPerfil);

        // El rastreo de hoy: las mismas ofertas que su informe (SembradorDemo.Datos.Rastreos).
        Ejecucion(TareaAgente.Rastreo, DefinicionesTareas.Rastreo, null, 0, 0.42m, 18,
            "4 ofertas nuevas para revisar.",
            Serializar(new ResultadoRastreo("Ofertas inventadas para la demo.",
            [
                new("Retama Salud", "Desarrollador/a .NET para la app de citas", "https://empleo.example.com/ofertas/5001", Encaje.Alto, "Piden algo de Azure."),
                new("Mirlo Turismo", "Programador/a .NET para reservas", "https://empleo.example.com/ofertas/5002", Encaje.Medio, "Una guardia al mes."),
                new("Nogal Seguridad", "Desarrollador/a backend C#", "https://empleo.example.com/ofertas/5003", Encaje.Medio),
                new("Ópalo Pagos", "Desarrollador/a .NET con Kubernetes", "https://empleo.example.com/ofertas/5004", Encaje.TiroLargo, "Piden tres años.")
            ], [])),
            hashRegistro, hashPerfil);

        // Mejorar el perfil: propuestas sobre el perfil de la demo tal cual está (las líneas de datos-ejemplo/perfil-ejemplo.md).
        Ejecucion(TareaAgente.MejorarPerfil, DefinicionesTareas.MejorarPerfil, null, -1, 0.21m, 3,
            "3 propuestas para el perfil.",
            ManejadorMejorarPerfil.Guardar(new PropuestasPerfilGuardadas(hashPerfil,
            [
                new(1, TipoPropuestaPerfil.Cambiar, 7, "Filtros de búsqueda", "- Puestos: desarrollador .NET, Angular o full stack.",
                    "- Puestos: desarrollador .NET (junior o con hasta 3 años), Angular o full stack.",
                    "Decir el nivel ayuda a descartar antes las ofertas senior."),
                new(2, TipoPropuestaPerfil.Anadir, 9, "Filtros de búsqueda", "- Salario mínimo: 22.000 € brutos al año.",
                    "- Contrato: indefinido o de prácticas con opción a quedarse.",
                    "El perfil no dice qué contratos encajan."),
                new(3, TipoPropuestaPerfil.Cambiar, 13, "Lo que no encaja", "- Inglés C1 obligatorio.",
                    "- Inglés C1 obligatorio en las entrevistas (leer documentación en inglés sí encaja).",
                    "Así no se descartan ofertas que solo piden leer en inglés.")
            ], [new PropuestaPerfilDescartada(30, "Esa línea no existe en el perfil.")])),
            hashRegistro, hashPerfil);

        PreparacionLista(De("Pinar Cloud"), "PinarCloud", -1, conCarta: true, 0.58m, new InformePreparacion([],
            ["Se podría citar el proyecto de Azure Functions del portfolio de ejemplo en el resumen."])
        {
            RevisarAMano = [new AvisoAMano(TipoDocumento.CV, "contacto", "El enlace del portfolio es de ejemplo: cámbialo por el tuyo antes de enviar.")]
        });
        PreparacionConFallos(De("Marea Fintech"));
        PreparacionError(De("Nubeclara Software"));
    }

    /// <summary>
    /// Lista hace <paramref name="dias"/> días con <paramref name="informe"/>, con el CV (y la carta) en PDF en la carpeta de
    /// esa semana, con <paramref name="empresa"/> en el nombre, vinculados a la ficha y a la preparación. También hace las
    /// de los envíos de ejemplo (<see cref="SembradorEnviosDemo"/>).
    /// </summary>
    internal Preparacion PreparacionLista(Candidatura candidatura, string empresa, int dias, bool conCarta, decimal coste, InformePreparacion informe)
    {
        var preparacion = Nueva(candidatura, dias, Momento(dias, 8, 30), conCarta);
        Redactar(preparacion, dias, 10);
        preparacion.Aprobar(Momento(dias, 10, 6), informe.Serializar());
        preparacion.SumarCoste(coste);
        var semana = $"{RutasCurriculum.CarpetaCandidaturas}/{preparacion.CarpetaSemana}";
        Publicar(candidatura, preparacion, TipoDocumento.CV, $"{semana}/CV_Ejemplo_Persona_NET_{empresa}.pdf", dias);
        if (conCarta) Publicar(candidatura, preparacion, TipoDocumento.Carta, $"{semana}/Carta_Presentacion_Ejemplo_Persona_{empresa}.pdf", dias);
        return preparacion;
    }

    /// <summary>ConFallos: se gastan las dos correcciones automáticas y el revisor sigue viendo un fallo.</summary>
    private void PreparacionConFallos(Candidatura candidatura)
    {
        var preparacion = Nueva(candidatura, -2, Momento(-2, 8, 30), conCarta: false);
        Redactar(preparacion, -2, 9);
        var informe = new InformePreparacion(
            [new FalloCandidatura(TipoDocumento.CV, "resumen", "experiencia en banca", "La oferta de ejemplo no pide banca y el perfil de ejemplo no la tiene.",
                "Quita «experiencia en banca» del resumen.")], []).Serializar();
        for (var vuelta = 0; preparacion.AnotarFallos(Momento(-2, 9, 10 + vuelta * 6), informe) == EstadoPreparacion.Corrigiendo; vuelta++)
            preparacion.PasarARevision(Momento(-2, 9, 13 + vuelta * 6), Lista("Resumen reescrito sin banca."), null, null);
        preparacion.SumarCoste(1.12m);
    }

    /// <summary>Error (hoy): la redacción tardó demasiado. Se puede reintentar.</summary>
    private void PreparacionError(Candidatura candidatura)
    {
        var adelanto = Adelanto(Momento(0, 8, 41));
        var preparacion = Nueva(candidatura, 0, Momento(0, 8, 30) - adelanto, conCarta: false);
        preparacion.EmpezarRedaccion(Momento(0, 8, 31) - adelanto);
        preparacion.Fallar(Momento(0, 8, 41) - adelanto, "Claude tardó demasiado en redactar el CV. Reinténtalo.");
        preparacion.SumarCoste(0.35m);
    }

    /// <summary>Una preparación de hace <paramref name="dias"/> días, con la carpeta de esa semana.</summary>
    private Preparacion Nueva(Candidatura candidatura, int dias, DateTime alta, bool conCarta)
    {
        var preparacion = Preparacion.Nueva(candidatura.Id, CvPartida, "NET", conCarta, CarpetasSemana.Nombre(hoy.AddDays(dias)), alta);
        preparacion.Candidatura = candidatura;
        Preparaciones.Add(preparacion);
        return preparacion;
    }

    private void Redactar(Preparacion preparacion, int dias, int hora)
    {
        preparacion.EmpezarRedaccion(Momento(dias, hora, 0));
        preparacion.PasarARevision(Momento(dias, hora, 3),
            Lista("Resumen orientado a .NET y a la nube.", "Proyecto de ejemplo con Azure Functions el primero."),
            Lista("Las prácticas con APIs REST cubren la parte de integraciones."),
            Lista("¿La oferta pide carné de conducir? No lo dice."));
    }

    /// <summary>El PDF de ejemplo en la carpeta de la semana, vinculado a la ficha y a la preparación (como el publicador).</summary>
    private void Publicar(Candidatura candidatura, Preparacion preparacion, TipoDocumento tipo, string ruta, int dias)
    {
        carpeta.CopiarDeEjemplo(PreparadorCarpetaDemo.CvDeEjemplo, ruta);
        var documento = candidatura.VincularDocumento(tipo, Path.GetFileName(ruta), ruta, OrigenDocumento.Preparacion, Momento(dias, 10, 7), HashDe(ruta));
        documento.Paginas = 1;
        preparacion.Documentos.Add(documento);
        _bytes[documento] = new FileInfo(Path.Combine(carpeta.Ruta, ruta)).Length;
    }

    /// <summary>Lo que ocupa un PDF de una preparación (<see cref="Publicar"/>), leído antes de publicar la carpeta.</summary>
    internal long BytesDe(Documento documento) => _bytes[documento];

    private void Ejecucion(TareaAgente tarea, DefinicionTarea definicion, Candidatura? candidatura, int dias, decimal coste, int turnos,
        string resumen, string resultado, string hashRegistro, string hashPerfil)
    {
        var inicio = Momento(dias, 7, 45 + _ejecuciones.Count);
        inicio -= Adelanto(inicio.AddMinutes(2));
        var ejecucion = EjecucionAgente.Nueva(tarea, "{}", definicion.PresupuestoUsd, (int)definicion.TiempoMaximo.TotalSeconds,
            definicion.Modelo, inicio);
        ejecucion.Candidatura = candidatura;
        ejecucion.Empezar(inicio, hashRegistro, hashPerfil);
        ejecucion.Terminar(inicio.AddMinutes(2), coste, turnos, null, resumen, resultado, hashRegistro, hashPerfil);
        _ejecuciones.Add((ejecucion, candidatura));
    }

    private string HashDe(string rutaRelativa) => TextoCurriculum.Hash(File.ReadAllBytes(Path.Combine(carpeta.Ruta, rutaRelativa)));

    private static string Serializar<T>(T valor) => JsonSerializer.Serialize(valor, Json);

    private static string Lista(params string[] frases) => JsonSerializer.Serialize(frases);

    private DateTime Momento(int dias, int hora, int minuto) =>
        ReglasRecordatorio.FechaHoraUtc(hoy.AddDays(dias), new TimeOnly(hora, minuto));

    /// <summary>
    /// Cuánto hay que adelantar algo que termina en <paramref name="fin"/> para que no pase de <c>ahora - Margen</c> (cero si
    /// ya es antes). Se resta a todos sus momentos, así no cambian ni el orden ni lo que duró.
    /// </summary>
    private TimeSpan Adelanto(DateTime fin) => Adelanto(fin, ahora);

    /// <inheritdoc cref="Adelanto(DateTime)"/>
    internal static TimeSpan Adelanto(DateTime fin, DateTime ahora) => fin > ahora - Margen ? fin - (ahora - Margen) : TimeSpan.Zero;
}
