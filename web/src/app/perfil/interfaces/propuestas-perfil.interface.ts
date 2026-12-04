// Tipos del contrato de /api/perfil/propuestas (RadarEmpleo.Services/Contratos/Perfil.cs).
// Las fechas viajan como cadenas ISO en UTC (terminan en «Z»).

/** Cambiar una línea por otra, añadir una línea nueva detrás o quitarla */
export type TipoPropuesta = 'Cambiar' | 'Anadir' | 'Quitar';

/** Un cambio de una línea del perfil que propone Claude; el «antes» lo pone la app */
export interface PropuestaPerfil {
  id: number;
  tipo: TipoPropuesta;
  /** El número de línea en el archivo */
  linea: number;
  /** El título de la sección «## » donde cae */
  seccion: string;
  /** La línea como está ahora; al añadir, la línea detrás de la que va la nueva */
  antes: string;
  /** Cómo quedaría; vacío al quitar */
  despues: string;
  porque: string;
}

/** Una propuesta que la app no deja usar (otra línea, repetida...), con el porqué en español */
export interface PropuestaDescartada {
  linea: number;
  motivo: string;
}

/** Respuesta de GET /api/perfil/propuestas y de GET /api/perfil/propuestas/{ejecucionId} */
export interface PropuestasPerfil {
  ejecucionId: number;
  fecha: string;
  /** La huella del perfil que leyó Claude: se manda al guardar */
  hashPerfil: string;
  propuestas: PropuestaPerfil[];
  descartadas: PropuestaDescartada[];
  /** Los id de las que ya se guardaron */
  aplicadas: number[];
  fechaAplicadas: string | null;
  /** El perfil ya no es el que leyó Claude */
  perfilCambiado: boolean;
  /** Si todavía se pueden guardar; si no, `motivoNoAplicables` dice por qué */
  aplicables: boolean;
  motivoNoAplicables: string | null;
}

/** Cuerpo de POST /api/perfil/propuestas/{ejecucionId}/aplicar */
export interface AplicarPropuestas {
  hash: string;
  ids: number[];
}

/** La extensión «codigo» de los 409 de mejorar el perfil (los del guardado están en CODIGOS_PERFIL) */
export const CODIGOS_PROPUESTAS = {
  /** Ya hay una mejora en marcha: llega con su `ejecucionId` */
  enMarcha: 'MejoraPerfilEnMarcha',
  /** Todavía trabajando, terminó mal o no se pueden leer */
  sinPropuestas: 'SinPropuestas',
  yaAplicadas: 'PropuestasYaAplicadas',
} as const;
