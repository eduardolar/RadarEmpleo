// Tipos del contrato de /api/perfil/linkedin (RadarEmpleo.Services/Contratos/LinkedIn.cs), F16a.
// La app nunca hace peticiones a LinkedIn: lo pega Eduardo y lo copia él.
// Las fechas viajan como cadenas ISO en UTC (terminan en «Z»).

/** El apartado del perfil de LinkedIn al que se refiere una propuesta */
export type ApartadoLinkedIn = 'Titular' | 'AcercaDe' | 'Aptitud' | 'Experiencia';

/** Cambiar lo que hay, añadir una aptitud o un puesto, o quitarlo */
export type AccionLinkedIn = 'Cambiar' | 'Anadir' | 'Quitar';

/** Los largos de LinkedIn (LimitesLinkedIn en RadarEmpleo.Domain/PerfilLinkedIn.cs) */
export const LIMITES_LINKEDIN = {
  titular: 220,
  acercaDe: 2600,
  aptitudes: 100,
  aptitud: 80,
  puestos: 10,
  cargo: 100,
  empresa: 100,
  textoPuesto: 2000,
  totalPegado: 30000,
} as const;

/** Un puesto de la experiencia de LinkedIn */
export interface PuestoLinkedIn {
  cargo: string;
  empresa: string;
  texto: string;
}

/** Lo que Eduardo pega de su LinkedIn */
export interface LinkedInPegado {
  titular: string;
  acercaDe: string;
  aptitudes: string[];
  /** Opcional: vacía si no la pega */
  experiencia: PuestoLinkedIn[];
}

/** Cuerpo de POST /api/perfil/linkedin */
export interface MejorarLinkedInPeticion extends LinkedInPegado {
  /** La `rutaRelativa` de uno de los CV de GET /api/perfil/linkedin/cvs */
  rutaCv: string;
}

/** Una propuesta lista para copiar; el «antes» lo pone la app */
export interface PropuestaLinkedIn {
  apartado: ApartadoLinkedIn;
  accion: AccionLinkedIn;
  /** La aptitud o el puesto de `pegado`, desde 1; null en el titular, en el «Acerca de» y al añadir */
  indice: number | null;
  /** Lo que hay ahora; vacío al añadir */
  antes: string;
  /** El texto nuevo entero; vacío al quitar */
  despues: string;
  porque: string;
  /** Las frases del CV o del perfil en que se apoya */
  apoyos: string[];
}

/** Una propuesta que la app no deja copiar, con el motivo en español */
export interface PropuestaLinkedInDescartada {
  apartado: ApartadoLinkedIn;
  accion: AccionLinkedIn;
  indice: number | null;
  despues: string;
  motivo: string;
}

/** Respuesta de GET /api/perfil/linkedin/ultima (204 si no hay ninguna) */
export interface PropuestasLinkedIn {
  ejecucionId: number;
  fecha: string;
  /** La `rutaRelativa` del CV que se usó */
  cvUsado: string;
  fechaCv: string;
  pegado: LinkedInPegado;
  propuestas: PropuestaLinkedIn[];
  descartadas: PropuestaLinkedInDescartada[];
}
