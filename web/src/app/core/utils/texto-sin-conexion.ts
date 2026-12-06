import { diaCorto, diaMadrid, horaMadrid } from '../../shared/utils/fechas-madrid';

/**
 * El aviso de cuando la API no responde. En un móvil vinculado la API es el PC; con lecturas guardadas
 * (service worker), dice de cuándo es lo que se ve
 */
export function textoSinConexion(enElMovil: boolean, copia: Date | null, ahora: Date): string {
  const base = enElMovil ? 'El PC no responde' : 'No se puede conectar con RadarEmpleo';
  if (copia === null) {
    return base;
  }
  const cuando =
    diaMadrid(copia) === diaMadrid(ahora)
      ? `de las ${horaMadrid(copia)}`
      : `del ${diaCorto(copia)} a las ${horaMadrid(copia)}`;
  return `${base}. Lo que ves es ${cuando}.`;
}
