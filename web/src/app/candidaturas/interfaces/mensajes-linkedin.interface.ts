// Tipos del contrato de /api/candidaturas/{id}/mensajes (RadarEmpleo.Services/Contratos/LinkedIn.cs), F16b.
// La app nunca hace peticiones a LinkedIn: Eduardo copia el borrador y lo manda él.
// Las fechas viajan como cadenas ISO en UTC (terminan en «Z»).

/** Presentarse (Detectada, Preparada, Enviada), Seguimiento (Enviada) o Agradecer (Entrevista, Oferta) */
export type TipoMensajeReclutador = 'Presentarse' | 'Seguimiento' | 'Agradecer';

/** Los largos del borrador y de lo que se añade al pedirlo (LimitesMensajeReclutador en RadarEmpleo.Domain) */
export const LIMITES_MENSAJE_RECLUTADOR = {
  nota: 200,
  mensaje: 1200,
  nombre: 60,
  comentario: 300,
} as const;

/** Cuerpo de POST /api/candidaturas/{id}/mensajes */
export interface PedirMensajeReclutador {
  tipo: TipoMensajeReclutador;
  /** El de quien lo recibe, si lo escribes tú; sin él, el saludo es «Hola:» */
  nombre: string | null;
  /** «Algo que quieras mencionar» */
  comentario: string | null;
}

/** El último borrador bueno de un tipo */
export interface BorradorMensaje {
  ejecucionId: number;
  tipo: TipoMensajeReclutador;
  nombre: string | null;
  /** La de la invitación de conexión (≤ 200 caracteres) */
  nota: string;
  /** Para cuando ya estáis conectados (≤ 1.200 caracteres) */
  mensaje: string;
  fecha: string;
  /** Ya se pulsó «Ya lo he mandado» */
  enviado: boolean;
}

/** Respuesta de GET /api/candidaturas/{id}/mensajes */
export interface MensajesLinkedIn {
  candidaturaId: number;
  /** false en el móvil y en la demo: solo se ve y se copia */
  puedePedir: boolean;
  /** Los que encajan con el estado, el sugerido primero; vacía en Descartada y Cerrada */
  tiposPosibles: TipoMensajeReclutador[];
  /** El último bueno de cada tipo */
  borradores: BorradorMensaje[];
}
