import { diaCorto, diaMadrid, horaMadrid } from '../../shared/utils/fechas-madrid';

/**
 * El aviso de cuando la API no responde. En un móvil vinculado la API es el PC; con lecturas guardadas
 * (service worker), dice de cuándo es lo que se ve
 */
export function textoSinConexion(enElMovil: boolean, copia: Date | null, ahora: Date): string {
  const base = baseSinConexion(enElMovil);
  if (copia === null) {
    return base;
  }
  const cuando =
    diaMadrid(copia) === diaMadrid(ahora)
      ? `de las ${horaMadrid(copia)}`
      : `del ${diaCorto(copia)} a las ${horaMadrid(copia)}`;
  return `${base}. Lo que ves es ${cuando}.`;
}

export function baseSinConexion(enElMovil: boolean): string {
  return enElMovil ? 'El PC no responde' : 'No se puede conectar con RadarEmpleo';
}

/** El de los errores de cada pantalla: además dice qué hacer */
export function errorSinConexion(enElMovil: boolean): string {
  const queHacer = enElMovil
    ? 'Comprueba que RadarEmpleo está abierto en el PC'
    : 'Comprueba que está abierto en tu ordenador';
  return `${baseSinConexion(enElMovil)}. ${queHacer} y vuelve a probar.`;
}
