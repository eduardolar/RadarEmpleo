import { RespuestaHabitual } from '../interfaces/perfil.interface';

/** Lo más que admite la API en una pregunta (RespuestasHabituales.cs) */
export const MAXIMO_PREGUNTA = 200;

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

/**
 * Una pregunta de otro sitio (un formulario) lista para guardarla: sin asteriscos (cortan la negrita
 * del archivo) ni «\» al final, limpia y, si pasa de lo que admite la API, recortada con «…»
 */
export function preguntaHabitual(pregunta: string): string {
  const limpia = limpiaDeFormulario(pregunta);
  return limpia.length > MAXIMO_PREGUNTA
    ? `${limpia.slice(0, MAXIMO_PREGUNTA - 1).trimEnd()}…`
    : limpia;
}

/** Si `preguntaHabitual` la recorta: dos preguntas largas distintas pueden quedar iguales */
export function seRecorta(pregunta: string): boolean {
  return limpiaDeFormulario(pregunta).length > MAXIMO_PREGUNTA;
}

function limpiaDeFormulario(pregunta: string): string {
  return limpiarPregunta(pregunta.replace(/\*/g, '')).replace(/\\+$/, '').trimEnd();
}
