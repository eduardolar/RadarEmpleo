import { RespuestaHabitual } from '../interfaces/perfil.interface';

/** Como la API: sin espacios en los extremos ni «:» al final (lo pone el formato del archivo) */
export function limpiarPregunta(pregunta: string): string {
  return pregunta.trim().replace(/:+$/, '').trimEnd();
}

/** La lista con `nueva` al final o, si ya tenía esa pregunta (sin distinguir mayúsculas), en su sitio */
export function conRespuesta(
  lista: readonly RespuestaHabitual[],
  nueva: RespuestaHabitual,
): RespuestaHabitual[] {
  const clave = nueva.pregunta.toLowerCase();
  const indice = lista.findIndex((r) => r.pregunta.toLowerCase() === clave);
  return indice < 0 ? [...lista, nueva] : lista.map((r, i) => (i === indice ? nueva : r));
}
