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
/// </list>
/// Ninguno se queda en Enviando, así que al arrancar <see cref="EnviosService.RecuperarAsync"/> no los toca. Las
/// preparaciones Lista del enviado y del sin confirmar las hace <see cref="SembradorAgentesDemo"/>. Lo de hoy nunca termina
/// después de <paramref name="ahora"/> menos <see cref="SembradorAgentesDemo.Margen"/>. La cuenta y los destinos son
/// inventados (<c>@example.com</c>: con el dominio reservado antes del final, el comprobador de datos personales los
/// reconoce también en la BD, donde van pegados al texto de la columna de al lado).
/// </summary>
internal sealed class SembradorEnviosDemo(DateOnly hoy, DateTime ahora, SembradorAgentesDemo agentes)
{
    /// <summary>La cuenta de correo «conectada» de la demo: la del «De» de los tres.</summary>
    public const string Cuenta = "persona.ejemplo@example.com";

    private const string Nombre = "Persona Ejemplo";

    private Candidatura _enviada = null!, _borrador = null!, _sinConfirmar = null!;
    private Preparacion _deLaEnviada = null!, _delBorrador = null!, _delSinConfirmar = null!;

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
    }

    /// <summary>
    /// Los tres envíos. Llamar después de guardar las candidaturas y las preparaciones: los adjuntos llevan el id de su
    /// documento. La candidatura del enviado cambia aquí: hay que guardarla con ellos.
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

        return [enviada, borrador, sinConfirmar];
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
        var adjuntos = documentos.Select(d => new AdjuntoEnvio(d.Id, d.NombreArchivo, agentes.BytesDe(d), d.HashSha256!)).ToList();
        return Envio.Nuevo(candidatura.Id, preparacion.Id, Cuenta, destino, correo.Asunto, correo.Cuerpo, adjuntos, alta);
    }

    private DateTime Momento(int dias, int hora, int minuto) =>
        ReglasRecordatorio.FechaHoraUtc(hoy.AddDays(dias), new TimeOnly(hora, minuto));
}
