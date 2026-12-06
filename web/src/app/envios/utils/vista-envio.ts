import { EstadoCandidatura } from '../../candidaturas/interfaces/candidatura.interface';
import { Envio, EstadoEnvio } from '../interfaces/envio.interface';

/** Lo que enseña el panel del correo en la ficha */
export type VistaEnvio =
  | 'nuevo'
  | 'borrador'
  | 'rechazado'
  | 'enviando'
  | 'enviada'
  | 'sin-confirmar'
  | 'fallido'
  /** Una solicitud por el portal que Eduardo termina él (LoTerminasTu) */
  | 'hoja'
  | 'otro';

const VISTA_ESTADO: Partial<Record<EstadoEnvio, VistaEnvio>> = {
  EsperaTuOk: 'borrador',
  Enviando: 'enviando',
  Enviada: 'enviada',
  SinConfirmar: 'sin-confirmar',
  Fallido: 'fallido',
  LoTerminasTu: 'hoja',
};

/** Esperan algo de ti o de Outlook: mientras, la candidatura no se marca enviada a mano */
const EN_MARCHA: readonly EstadoEnvio[] = ['EsperaTuOk', 'Enviando', 'SinConfirmar'];

/** El que se enseña: el último de la candidatura, salvo si se descartó */
export function envioQueSeVe(ultimo: Envio | null): Envio | null {
  return ultimo && ultimo.estado !== 'Cancelada' ? ultimo : null;
}

export function correoEnMarcha(envio: Envio | null): boolean {
  return envio !== null && EN_MARCHA.includes(envio.estado);
}

/**
 * Sin correo, se ofrece uno en Preparada con la preparación Lista. Fuera del PC no se pueden leer las
 * preparaciones (403): basta con Preparada, porque ahí solo se explica que se envía desde el ordenador
 */
export function vistaEnvio(
  envio: Envio | null,
  estado: EstadoCandidatura,
  preparacionLista: boolean,
  desdeElPc: boolean,
): VistaEnvio | null {
  if (!envio) {
    return estado === 'Preparada' && (preparacionLista || !desdeElPc) ? 'nuevo' : null;
  }
  if (envio.estado === 'EsperaTuOk' && envio.error) {
    return 'rechazado';
  }
  return VISTA_ESTADO[envio.estado] ?? 'otro';
}
