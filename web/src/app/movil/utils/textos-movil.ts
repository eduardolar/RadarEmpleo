import { diasNaturalesEntre, formatearFecha } from '../../shared/utils/fechas-madrid';
import { DispositivoMovil } from '../interfaces/movil.interface';

/** A partir de cuántos días sin usarse se avisa en Ajustes: puede ser un móvil perdido o cambiado */
export const DIAS_SIN_USO = 60;

/** «Último uso: 3 dic 2026, 10:05» o «Sin usar todavía» */
export function textoUltimoUso(dispositivo: DispositivoMovil): string {
  return dispositivo.ultimoUso === null
    ? 'Sin usar todavía'
    : `Último uso: ${formatearFecha(dispositivo.ultimoUso, 'dia-hora')}`;
}

/** Los días que lleva sin usarse (o desde que se vinculó, si nunca), solo si son 60 o más */
export function diasSinUso(dispositivo: DispositivoMovil, ahora: Date): number | null {
  const dias = diasNaturalesEntre(dispositivo.ultimoUso ?? dispositivo.fechaAlta, ahora);
  return dias >= DIAS_SIN_USO ? dias : null;
}
