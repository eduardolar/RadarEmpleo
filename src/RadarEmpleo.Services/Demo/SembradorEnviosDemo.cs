using RadarEmpleo.Domain;
using RadarEmpleo.Services.Agentes;
using RadarEmpleo.Services.Correo;

namespace RadarEmpleo.Services.Demo;

/// <summary>
/// Los correos de ejemplo de la demo (F13, PR 7), sembrados con los métodos del dominio como el resto de
/// <see cref="SembradorDemo"/> y en su misma transacción:
/// <list type="bullet">
/// <item>Enviada (Sauce Energía, hace tres días): Outlook lo aceptó y la ficha lo anota como la app
/// (<see cref="EnviosService.AnotarEnviada"/>): la candidatura pasa a Enviada, con su seguimiento y su nota.</item>
/// <item>EsperaTuOk (Pinar Cloud): el borrador con el CV y la carta de su preparación Lista, con el resumen de lo que hay
/// en el disco, así que la vista previa no dice que ha cambiado.</item>
/// <item>SinConfirmar (Olivo Consultores, hoy): no se sabe si salió.</item>
/// <item>Por LinkedIn, Enviada (Quimera Games, hace nueve días): Eduardo la envió desde la hoja y pegó el texto del portal
/// (<see cref="Envio.YaLaHeEnviado"/>); la ficha lo anota como la app, con el historial a su nombre.</item>
/// <item>Por InfoJobs, LoTerminasTu (Faro Norte Sistemas, ayer): la hoja pendiente, que en la demo se ve sin acciones.</item>
/// </list>
/// Ninguno se queda en Enviando, así que al arrancar <see cref="EnviosService.RecuperarAsync"/> no los toca. Las
/// preparaciones Lista del enviado, del sin confirmar y de los dos por portal las hace <see cref="SembradorAgentesDemo"/>. Lo
/// de hoy nunca termina después de <paramref name="ahora"/> menos <see cref="SembradorAgentesDemo.Margen"/>. La cuenta, los
/// destinos y el texto pegado son inventados (<c>@example.com</c>: con el dominio reservado antes del final, el comprobador
/// de datos personales los reconoce también en la BD, donde van pegados al texto de la columna de al lado).
/// </summary>
internal sealed class SembradorEnviosDemo(DateOnly hoy, DateTime ahora, SembradorAgentesDemo agentes)
{
    /// <summary>La cuenta de correo «conectada» de la demo: la del «De» de los tres.</summary>
    public const string Cuenta = "persona.ejemplo@example.com";

    private const string Nombre = "Persona Ejemplo";

    /// <summary>Lo que Eduardo pegó de LinkedIn al decir «Ya la he enviado».</summary>
    public const string TextoLinkedIn = "Se ha enviado tu solicitud a Quimera Games. Puedes ver cómo va en Mis empleos.";

    private Candidatura _enviada = null!, _borrador = null!, _sinConfirmar = null!, _porLinkedIn = null!, _pendiente = null!;
    private Preparacion _deLaEnviada = null!, _delBorrador = null!, _delSinConfirmar = null!, _deLinkedIn = null!, _delPendiente = null!;

    /// <summary>Deja las preparaciones Lista de las que salen los adjuntos, con sus PDF en la carpeta nueva.</summary>
    public void Rellenar(IReadOnlyList<Candidatura> candidaturas)
    {
        Candidatura De(string empresa) => candidaturas.Single(c => c.Empresa.Nombre == empresa);
        _enviada = De("Sauce Energía");
        _borrador = De("Pinar Cloud");
        _sinConfirmar = De("Olivo Consultores");
        _deLaEnviada = agentes.PreparacionLista(_enviada, "SauceEnergia", -4, conCarta: true, 0.61m, new InformePreparacion([], []));
        _delBorrador = agentes.Preparaciones.Single(p => p.Candidatura == _borrador && p.Estado == EstadoPreparacion.Lista);
        _delSinConfirmar = agentes.PreparacionLista(_sinConfirmar, "OlivoConsultores", -3, conCarta: false, 0.47m,
            new InformePreparacion([], ["El resumen podría nombrar las prácticas con SQL Server."]));
        _porLinkedIn = De("Quimera Games");
        _pendiente = De("Faro Norte Sistemas");
        _deLinkedIn = agentes.PreparacionLista(_porLinkedIn, "QuimeraGames", -10, conCarta: false, 0.44m, new InformePreparacion([], []));
        _deLinkedIn.CanalPrevisto = CanalEnvio.LinkedIn;
        _delPendiente = agentes.PreparacionLista(_pendiente, "FaroNorteSistemas", -1, conCarta: false, 0.52m,
            new InformePreparacion([], ["El resumen podría nombrar las pruebas automáticas del proyecto de Angular."]));
        _delPendiente.CanalPrevisto = CanalEnvio.InfoJobs;
    }

    /// <summary>
    /// Los cinco envíos. Llamar después de guardar las candidaturas y las preparaciones: los adjuntos llevan el id de su
    /// documento. Las candidaturas de los dos enviados cambian aquí: hay que guardarlas con ellos.
    /// </summary>
    public IEnumerable<Envio> Envios()
    {
        var enviada = Borrador(_enviada, _deLaEnviada, "seleccion.sauce-energia@example.com", Momento(-3, 11, 20));
        enviada.EmpezarEnvio(Cuenta, Momento(-3, 11, 29));
        enviada.MarcarEnviada(Momento(-3, 11, 30));
        EnviosService.AnotarEnviada(_enviada, enviada, Momento(-3, 11, 30));

        var borrador = Borrador(_borrador, _delBorrador, "talento.pinar-cloud@example.com", Momento(-1, 12, 0));

        var adelanto = SembradorAgentesDemo.Adelanto(Momento(0, 9, 39), ahora);
        var sinConfirmar = Borrador(_sinConfirmar, _delSinConfirmar, "empleo.olivo-consultores@example.com", Momento(0, 9, 30) - adelanto);
        sinConfirmar.EmpezarEnvio(Cuenta, Momento(0, 9, 38) - adelanto);
        sinConfirmar.DejarSinConfirmar(EnviosService.MotivoDesconocido, Momento(0, 9, 39) - adelanto);

        // Por un portal, como los crea y los cierra la app (EnviosService.CrearAsync y YaLaHeEnviadoAsync).
        var porLinkedIn = PorPortal(_porLinkedIn, _deLinkedIn, Momento(-9, 11, 20));
        porLinkedIn.YaLaHeEnviado(TextoLinkedIn, Momento(-9, 11, 30));
        EnviosService.AnotarEnviada(_porLinkedIn, porLinkedIn, Momento(-9, 11, 30));

        var pendiente = PorPortal(_pendiente, _delPendiente, Momento(-1, 18, 0));

        return [enviada, borrador, sinConfirmar, porLinkedIn, pendiente];
    }

    /// <summary>
    /// El borrador como lo crea la app (<see cref="EnviosService.CrearAsync"/>): los PDF vigentes de la preparación
    /// (<see cref="LectorAdjuntos.Disponibles(Preparacion, IEnumerable{Documento})"/>) y el asunto y el cuerpo de
    /// <see cref="PlantillaCorreo"/>.
    /// </summary>
    private Envio Borrador(Candidatura candidatura, Preparacion preparacion, string destino, DateTime alta)
    {
        var documentos = LectorAdjuntos.Disponibles(preparacion, candidatura.Documentos);
        var correo = PlantillaCorreo.Proponer(candidatura.Puesto, candidatura.Empresa.Nombre, Nombre,
            conCarta: documentos.Any(d => d.Tipo == TipoDocumento.Carta));
        return Envio.Nuevo(candidatura.Id, preparacion.Id, Cuenta, destino, correo.Asunto, correo.Cuerpo, Adjuntos(documentos), alta);
    }

    /// <summary>La solicitud por el canal previsto de la preparación, con el enlace de la oferta y sus PDF, en LoTerminasTu.</summary>
    private Envio PorPortal(Candidatura candidatura, Preparacion preparacion, DateTime alta) =>
        Envio.NuevoPorPortal(candidatura.Id, preparacion.Id, ReglasEnvio.CanalDe(preparacion), candidatura.Enlace,
            Adjuntos(LectorAdjuntos.Disponibles(preparacion, candidatura.Documentos)), alta);

    /// <summary>Los adjuntos de los PDF vigentes de una preparación, como los lee la app.</summary>
    private List<AdjuntoEnvio> Adjuntos(IEnumerable<Documento> documentos) =>
        documentos.Select(d => new AdjuntoEnvio(d.Id, d.NombreArchivo, agentes.BytesDe(d), d.HashSha256!)).ToList();

    private DateTime Momento(int dias, int hora, int minuto) =>
        ReglasRecordatorio.FechaHoraUtc(hoy.AddDays(dias), new TimeOnly(hora, minuto));
}
