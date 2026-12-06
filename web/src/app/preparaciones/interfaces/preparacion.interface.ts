import { Documento, TipoDocumento } from '../../documentos/interfaces/documento.interface';

// Tipos del contrato de las preparaciones (RadarEmpleo.Services/Contratos/Preparaciones.cs).
// Los enums viajan como texto y las fechas como cadenas ISO en UTC (terminan en «Z»). Las listas
// nunca llegan a null: vacías si todavía no hay nada.
//
// Los endpoints son de la D4 y aún no existen. Lo que este front da por hecho, para que la D4 lo respete:
// - POST /api/candidaturas/{id}/preparaciones con `PrepararCandidatura` → 202 con la `Preparacion` nueva;
//   409 con ProblemDetails si ya hay una activa, con las extensiones `codigo: "PreparacionActiva"` y
//   `preparacionActivaId` (el diálogo solo retoma con ellas; otro 409 se enseña con su `detail`). El canal
//   de envío no va en esta petición.
// - GET /api/preparaciones/{id} → `Preparacion`; 404 si ya no existe.
// - GET /api/preparaciones?activas=true → `Preparacion[]` con las que están en cola o trabajando, de todas
//   las candidaturas (para retomarlas al arrancar); 400 sin `activas=true`.
// - GET /api/candidaturas/{id}/preparaciones → `Preparacion[]`, de la más nueva a la más vieja.
// - GET /api/candidaturas/{id}/preparaciones/opciones → `OpcionesPreparacion` (forma propuesta aquí).
// - POST /api/preparaciones/{id}/cancelar | reintentar | usar-igualmente | volver-a-revisar con cuerpo `{}` → la misma
//   `Preparacion` (mismo id) ya cambiada; 409 con ProblemDetails si no se puede (el front la vuelve a pedir).
//   «volver-a-revisar» da además 409 `PreparacionNoRevisable`, `EnvioActivo` (con `envioActivoId`) o `SinDocumentos`.
// - POST /api/preparaciones/{id}/documentos/{cv|carta}/corregido con `CorregirDocumento` → la misma
//   `Preparacion` con el PDF nuevo; 409 con `codigo` PreparacionCambiada, YaEnviada, EnvioActivo o
//   DocumentoNoCorregible (este con el motivo en `detail`).
// - 403 en todos ellos si no hay agentes disponibles desde aquí ([SoloPcConAgentes]).

/** Los cuatro primeros son de trabajo (`activa`); los otros cuatro, de reposo */
export type EstadoPreparacion =
  | 'EnCola'
  | 'Redactando'
  | 'Revisando'
  | 'Corrigiendo'
  | 'Lista'
  | 'ConFallos'
  | 'Error'
  | 'Cancelada';

/** El de la última revisión */
export type VeredictoRevision = 'Lista' | 'Corregir';

/** Los documentos que se pueden dar por corregidos a mano */
export type DocumentoCorregible = Extract<TipoDocumento, 'CV' | 'Carta'>;

/** Un fallo de la última revisión (del revisor o de las reglas de la app) */
export interface FalloPreparacion {
  /** `CV` o `Carta` */
  documento: Extract<TipoDocumento, 'CV' | 'Carta'>;
  /** El tramo («p12.t2»); null si es del documento entero (por ejemplo, 2 páginas) */
  tramo: string | null;
  /** El texto que está mal, tal cual aparece en el documento; null si no hay nada que citar */
  cita: string | null;
  problema: string;
  arreglo: string;
}

/**
 * Algo que el revisor ve mal en lo que la app no deja cambiar (fechas, contacto, titulaciones…): hay que arreglarlo a
 * mano antes de enviar
 */
export interface AvisoAMano {
  /** `CV` o `Carta`; null si el revisor no lo ha dicho */
  documento: Extract<TipoDocumento, 'CV' | 'Carta'> | null;
  /** El tramo («p12.t2»); null si no es de uno concreto */
  tramo: string | null;
  texto: string;
}

/** Respuesta de GET /api/preparaciones/{id}, de la lista de la candidatura y de los POST */
export interface Preparacion {
  id: number;
  candidaturaId: number;
  estado: EstadoPreparacion;
  /** Está trabajando: hay que seguir preguntando */
  activa: boolean;
  /** Número del paso en marcha, desde 1 (0 en cola). Solo crece */
  paso: number;
  /** Correcciones empezadas: 0 en la primera redacción; «vuelta n de `vueltasMaximas`» */
  vuelta: number;
  /** 2, más una por cada «Pedir que lo corrija otra vez» */
  vueltasMaximas: number;
  /** CV del que se partió, como ruta dentro de Curriculum, con «/» */
  cvPartidaRuta: string;
  stack: string;
  conCarta: boolean;
  carpetaSemana: string;
  /** null si todavía no se ha revisado */
  veredicto: VeredictoRevision | null;
  /** Lista porque Eduardo pulsó «Usarla igualmente»: los fallos siguen en `fallos` */
  aceptadaPorEduardo: boolean;
  fallos: FalloPreparacion[];
  /** Los fallos son de las reglas de la app: no hay documentos válidos y no cabe «Usarla igualmente» */
  fallosDeReglas: boolean;
  sugerencias: string[];
  /** Lo que hay que revisar a mano antes de enviar: con algo aquí, una Lista es «Lista, con avisos» */
  revisarAMano: AvisoAMano[];
  /** «Lo que ha cambiado» respecto al CV de partida */
  cambios: string[];
  /** «Qué decir en la entrevista» */
  puentes: string[];
  /** «Dudas para ti» */
  dudas: string[];
  /** Los PDF vinculados a la ficha; vacía hasta que está Lista */
  documentos: Documento[];
  costeUsd: number;
  /** Ya en español, para enseñarlo tal cual; solo en Error */
  error: string | null;
  /** El paso que repite «Reintentar»; solo en Error */
  estadoAlFallar: EstadoPreparacion | null;
  fechaAlta: string;
  inicio: string | null;
  /** Cuándo entró en su estado actual */
  fechaEstado: string;
  fin: string | null;
  puedeCancelar: boolean;
  /** «Reintentar» en Error y «Pedir que lo corrija otra vez» en ConFallos */
  puedeReintentar: boolean;
  puedeUsarIgualmente: boolean;
  /**
   * «Volver a revisar»: en Lista, o en ConFallos sin `fallosDeReglas`. La API puede dar 409 igualmente (no es la
   * última de la candidatura, hay un correo preparado…)
   */
  puedeVolverARevisar: boolean;
  /** Está en Revisando por «Volver a revisar»: si sale mal o se cancela, vuelve a como estaba */
  revisandoOtraVez: boolean;
  /**
   * Ya en español: por qué falló la última «Volver a revisar»; null si no hay nada que contar (también si la
   * canceló Eduardo). Se borra al empezar otro paso, al quedársela así y al dar un documento por corregido
   */
  avisoRevision: string | null;
  /** La última «Volver a revisar» la canceló Eduardo: sigue como estaba, sin nada que avisar */
  revisionCancelada: boolean;
}

/**
 * Cómo acaba una «Volver a revisar» (lo sabe el front, no la API): sin fallos, con fallos, falló (vuelve como estaba,
 * con `avisoRevision`) o la canceló Eduardo
 */
export type FinRevision = 'lista' | 'conFallos' | 'noSalio' | 'cancelada';

/** Cuerpo de POST /api/preparaciones/{id}/documentos/{cv|carta}/corregido */
export interface CorregirDocumento {
  /** La `fechaAlta` del PDF que tiene la vista: si ya no es el vigente, la API da 409 PreparacionCambiada */
  fechaAltaLeida: string;
}

/** Cuerpo de POST /api/candidaturas/{id}/preparaciones */
export interface PrepararCandidatura {
  /** CV .docx de partida, como ruta dentro de Curriculum, con «/» */
  rutaCvPartida: string;
  /** De 1 a 20 letras o números («NET», «Angular») */
  stack: string;
  conCarta: boolean;
}

/** Un CV .docx que se puede usar de partida (propuesta para la D4) */
export interface CvPartida {
  rutaRelativa: string;
  nombreArchivo: string;
  carpeta: string;
  fechaModificacion: string;
  /** Su carta está en la misma carpeta: sin ella no se puede pedir con carta (400 en `conCarta`) */
  tieneCarta: boolean;
}

/** Cómo se llamarán los archivos si se prepara ahora (propuesta para la D4) */
export interface NombresPrevistos {
  /** Nombre de la carpeta de la semana («Semana 2026-11-30 (30 nov - 6 dic)») */
  carpetaSemana: string;
  /** «CV_<Persona>_<Stack>_<Empresa>», sin extensión (salen el .docx y el .pdf) */
  cv: string;
  /**
   * «Carta_Presentacion_<Persona>_<Empresa>», sin extensión: la API la da siempre, aunque no se sugiera carta. Con
   * el CV, lleva el sufijo «_2», «_3»… si ya hay archivos con esos nombres en la carpeta de la semana
   */
  carta: string;
}

/**
 * Respuesta de GET /api/candidaturas/{id}/preparaciones/opciones, para prerrellenar el diálogo
 * (propuesta para la D4: el contrato C# todavía no existe)
 */
export interface OpcionesPreparacion {
  /** Si se puede pedir ahora; si no, `motivo` dice por qué */
  puedePreparar: boolean;
  /**
   * En español, para enseñarlo tal cual: la oferta está cerrada, la candidatura no está en Detectada,
   * falta el análisis del encaje, ya hay una en marcha… null si `puedePreparar`
   */
  motivo: string | null;
  /** Los CV que se pueden usar, el sugerido primero */
  cvsPartida: CvPartida[];
  /** El que propone la app, siempre uno de `cvsPartida`; null si no hay ninguno */
  rutaCvSugerida: string | null;
  /** El `<Stack>` que propone según la oferta, siempre `^[A-Za-z0-9]{1,20}$`; null si no se sabe */
  stackSugerido: string | null;
  conCartaSugerida: boolean;
  /** Sin análisis del encaje no se puede preparar: el diálogo ofrece «Analiza primero el encaje» */
  encajeAnalizado: boolean;
  /** Si ya hay una en marcha para esta candidatura (solo puede haber una), su id */
  preparacionActivaId: number | null;
  nombresPrevistos: NombresPrevistos;
}
