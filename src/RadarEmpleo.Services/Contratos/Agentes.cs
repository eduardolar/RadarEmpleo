using System.ComponentModel.DataAnnotations;
using RadarEmpleo.Domain;

namespace RadarEmpleo.Services.Contratos;

/// <summary>Una ejecución de agente para enseñarla.</summary>
/// <param name="CosteEstimado">Terminó sin coste conocido: en el gasto cuenta su presupuesto entero.</param>
/// <param name="RegistroCambiado">Aviso rojo: <c>ofertas-enviadas.md</c> cambió mientras trabajaba.</param>
/// <param name="PerfilCambiado">Aviso rojo: <c>perfil-busqueda.md</c> cambió mientras trabajaba.</param>
/// <param name="RastreoId">El rastreo que generó (tarea Rastreo), si lo hay.</param>
/// <param name="EstadoOferta">Si la oferta seguía publicada, según AnalizarEncaje (de su <c>ResultadoJson</c>); null en otras tareas o si no se llegó a comprobar.</param>
/// <param name="PuedeCancelar">En cola, o en curso sin la cancelación pedida todavía.</param>
/// <param name="PuedeReintentar">Ha terminado en Error o Cancelada, su tarea se puede volver a lanzar y no es un paso de una
/// preparación de CV y carta (ese se reintenta desde la preparación).</param>
public sealed record EjecucionAgenteDto(
    int Id, TareaAgente Tarea, EstadoEjecucion Estado, MotivoEspera? Espera, string? QuienBloquea,
    DateTime FechaAlta, DateTime? Inicio, DateTime? Fin,
    decimal PresupuestoUsd, int TiempoMaximoSegundos, decimal? CosteUsd, bool CosteEstimado,
    string? Resumen, string? Error, bool RegistroCambiado, bool PerfilCambiado,
    int? CandidaturaId, CandidaturaBreveDto? Candidatura, int? RastreoId, EstadoOferta? EstadoOferta,
    bool PuedeCancelar, bool PuedeReintentar);

/// <summary>Lo gastado hoy (día de Madrid) con los agentes.</summary>
/// <param name="GastadoUsd">Lo de las ejecuciones terminadas (las que no saben su coste cuentan su presupuesto).</param>
/// <param name="ReservadoUsd">El presupuesto de lo que está en curso o en cola: cuenta para el tope.</param>
/// <param name="DisponibleUsd">Lo que queda hasta el tope (nunca negativo).</param>
public sealed record GastoHoyDto(DateOnly Hoy, decimal GastadoUsd, decimal ReservadoUsd, decimal TopeUsd, decimal DisponibleUsd, int Ejecuciones);

/// <summary>Estado de los agentes para Ajustes y la página Agentes.</summary>
/// <param name="MotivoNoDisponibles">«Solo desde el PC» o «Apagados en la configuración»; null si están disponibles.</param>
/// <param name="VersionClaude">La de <c>claude --version</c>, o null si no se sabe.</param>
/// <param name="VersionDistinta">La versión instalada no es la probada (se avisa, pero no se bloquea).</param>
/// <param name="LlevaLaCola">Si esta copia de la API procesa la cola. Si no, no se puede encolar nada desde aquí.</param>
/// <param name="MotivoCola">Por qué no la lleva, en español; null si la lleva.</param>
public sealed record EstadoAgentesDto(
    bool Disponibles, string? MotivoNoDisponibles,
    string? VersionClaude, string VersionProbada, bool VersionDistinta,
    GastoHoyDto Gasto, EjecucionAgenteDto? EnCurso, int EnCola,
    bool LlevaLaCola, string? MotivoCola);

/// <summary>
/// La salida de AnalizarEncaje (tabla 4.4 del plan), validada otra vez en C# con los mismos límites que el esquema: lo que
/// no los cumple es <see cref="Agentes.MensajesEjecucion.SalidaNoValida"/>.
/// </summary>
public sealed record ResultadoAnalisisEncaje(
    [property: Required, AllowedValues(Encaje.Alto, Encaje.Medio, Encaje.TiroLargo, Encaje.No)] Encaje? Encaje,
    [property: Required(AllowEmptyStrings = true), MaxLength(2000)] string Pega,
    [property: Required(AllowEmptyStrings = true), MaxLength(8000)] string Analisis);

/// <summary>Qué ha pasado al aplicar un análisis de AnalizarEncaje (<see cref="CandidaturasService.AplicarAnalisisAgenteAsync"/>).</summary>
public enum AnalisisAplicado
{
    /// <summary>Guardado en la ficha.</summary>
    Aplicado,
    /// <summary>La candidatura ya no existe: no se ha guardado nada.</summary>
    NoExiste,
    /// <summary>La candidatura se ha descartado o cerrado entre medias: no se ha guardado nada.</summary>
    EstadoFinal
}

/// <summary>
/// El <c>ResultadoJson</c> de AnalizarEncaje (sin migración: el estado de la oferta va aquí). Con la oferta cerrada no se
/// analiza y solo lleva el estado de la oferta. Los guardados antes de la F8 traen además un <c>resumen</c> de Claude que
/// nadie leía (la frase de la lista la monta el manejador): se ignora.
/// </summary>
/// <param name="MotivoOferta">Por qué se sabe (o no) si sigue abierta (<see cref="Ofertas.ComprobacionOferta"/>).</param>
/// <param name="OfertaLeida">Si el texto de la oferta se ha podido descargar y ha ido al prompt.</param>
public sealed record AnalisisEncajeGuardado(
    EstadoOferta EstadoOferta, string MotivoOferta, bool OfertaLeida,
    Encaje? Encaje = null, string? Pega = null, string? Analisis = null);

/// <summary>
/// Una candidatura que ExtraerRegistro ha leído en el texto libre del registro, ya validada con los límites del esquema
/// (<c>prompts/extraer-registro.schema.json</c>). Todavía no es nada: la vista previa de la importación comprueba que su
/// <paramref name="Linea"/> es del texto libre, saca de ella la sección, el enlace y la nota
/// (<see cref="Importacion.CombinadorLotes"/>) y la compara con la tabla y con la BD.
/// </summary>
/// <param name="Linea">El número de la línea del registro en la que está, según Claude (desde 1).</param>
public sealed record FilaExtraida(
    int Linea, DateOnly Fecha, bool FechaAproximada, string Empresa, string Puesto, EstadoCandidatura Estado,
    MotivoDescarte? MotivoDescarte);

/// <summary>
/// Una fila de ExtraerRegistro que cumple el esquema pero no las reglas de la app (su línea no es de su parte, una fecha
/// imposible, un campo vacío o largo).
/// </summary>
/// <param name="Linea">Su línea del registro, o 0 si no se sabe (la que dice Claude no es de su parte).</param>
/// <param name="Motivo">Por qué no se ha leído, en español.</param>
public sealed record FilaExtraidaSinLeer(int Linea, string Motivo);

/// <summary>
/// El <c>ResultadoJson</c> de ExtraerRegistro: las candidaturas leídas, las filas que no se han podido leer (sin tumbar las
/// demás) y lo que Claude no ha sabido leer.
/// </summary>
/// <param name="PartesPerdidas">Cuántas partes del texto libre no se han podido leer (cada una deja además su duda). Las
/// extracciones guardadas antes de este campo no lo traen: 0.</param>
public sealed record ResultadoExtraccionRegistro(
    IReadOnlyList<FilaExtraida> Candidaturas, IReadOnlyList<string> Dudas, IReadOnlyList<FilaExtraidaSinLeer> SinLeer,
    int PartesPerdidas = 0);

/// <summary>Una oferta que propone el Rastreo, con los límites de su esquema (<c>prompts/rastreo.schema.json</c>).</summary>
/// <param name="Enlace">La dirección https de la oferta, la que abrió para comprobar que seguía viva.</param>
/// <param name="Encaje">Alto, Medio o TiroLargo: las que no encajan no se proponen.</param>
public sealed record OfertaRastreada(
    [property: Required, MaxLength(200)] string Empresa,
    [property: Required, MaxLength(300)] string Puesto,
    [property: Required, MaxLength(2000), RegularExpression("^https://.+")] string Enlace,
    [property: Required, AllowedValues(Encaje.Alto, Encaje.Medio, Encaje.TiroLargo)] Encaje? Encaje,
    [property: MaxLength(2000)] string? Pega = null);

/// <summary>
/// La salida de Rastreo (tabla 4.4 del plan), con los mismos límites que el esquema. No trae la ruta del informe: la app
/// sabe cuál dejó escribir (<see cref="Agentes.ConstructorArgumentos.NombreInformeDe"/>) y no se fía de la que diga Claude.
/// Las ofertas de la lista se validan una a una (DataAnnotations no entra en los elementos).
/// </summary>
public sealed record ResultadoRastreo(
    [property: Required(AllowEmptyStrings = true), MaxLength(300)] string Resumen,
    [property: Required, MaxLength(Agentes.PromptRastreo.MaximoOfertas)] IReadOnlyList<OfertaRastreada> Ofertas,
    [property: Required, MaxLength(20)] IReadOnlyList<string> PortalesSinRevisar);

/// <summary>
/// Lo que hace una propuesta de MejorarPerfil con su línea (los nombres son los del esquema): cambiarla por el «después»,
/// añadir el «después» como línea nueva justo detrás de ella, o quitarla.
/// </summary>
public enum TipoPropuestaPerfil { Cambiar, Anadir, Quitar }

/// <summary>Una propuesta de MejorarPerfil que cumple las reglas de la app, con su «antes» puesto por la app.</summary>
/// <param name="Id">Su número (desde 1, en el orden del perfil), para aceptarla.</param>
/// <param name="Linea">La línea del perfil (desde 1), contada como se le mandó a Claude.</param>
/// <param name="Seccion">El título de la sección «## » en la que cae.</param>
/// <param name="Antes">El texto de esa línea en el archivo, tal cual (nunca lo que diga Claude). En «Anadir», la línea detrás
/// de la que va la nueva.</param>
/// <param name="Despues">El texto nuevo, tal como lo escribió Claude; «» en «Quitar».</param>
/// <param name="Porque">Por qué, en una línea y sin lo que no se ve.</param>
public sealed record PropuestaPerfil(int Id, TipoPropuestaPerfil Tipo, int Linea, string Seccion, string Antes, string Despues, string Porque);

/// <summary>Una propuesta de MejorarPerfil que cumple el esquema pero no las reglas de la app: no se puede aceptar.</summary>
/// <param name="Linea">La línea que dice Claude (puede no existir).</param>
/// <param name="Motivo">Por qué se descarta, en español.</param>
public sealed record PropuestaPerfilDescartada(int Linea, string Motivo);

/// <summary>
/// El <c>ResultadoJson</c> de MejorarPerfil (sin migración). Las propuestas solo valen con el perfil idéntico al que se mandó:
/// quien las aplique compara <paramref name="HashPerfil"/> con el del archivo.
/// </summary>
/// <param name="HashPerfil">SHA-256 de los bytes del perfil de los que salieron las líneas numeradas del prompt
/// (<see cref="Curriculum.TextoLeido.Hash"/>, el mismo que da la API del perfil).</param>
/// <param name="Aplicadas">Los <see cref="PropuestaPerfil.Id"/> que Eduardo aceptó y se guardaron en el perfil; null mientras
/// no se ha guardado ninguna. Una vez guardadas, las demás ya no se pueden aplicar.</param>
/// <param name="FechaAplicadas">Cuándo se guardaron (UTC); null si todavía no.</param>
public sealed record PropuestasPerfilGuardadas(
    string HashPerfil, IReadOnlyList<PropuestaPerfil> Propuestas, IReadOnlyList<PropuestaPerfilDescartada> Descartadas,
    IReadOnlyList<int>? Aplicadas = null, DateTime? FechaAplicadas = null);
