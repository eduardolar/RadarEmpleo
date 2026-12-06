export const TEXTO_NO_COPIADO = 'No se ha podido copiar: selecciona el texto y cópialo a mano.';

/**
 * Copia el texto al portapapeles: true si se ha copiado. Sin portapapeles (http sin localhost, un
 * navegador viejo) o si el navegador lo niega, false: hay que decir que se copie a mano
 */
export async function copiarAlPortapapeles(texto: string): Promise<boolean> {
  const portapapeles = navigator.clipboard as Clipboard | undefined;
  if (!portapapeles) {
    return false;
  }
  try {
    await portapapeles.writeText(texto);
    return true;
  } catch {
    return false;
  }
}

/**
 * El texto para una región `role="status"`: con el mismo texto la región no cambia y el lector no lo
 * vuelve a decir, así que un espacio duro alterno lo cambia
 */
export function anunciarOtraVez(antes: string, mensaje: string): string {
  return antes === mensaje ? `${mensaje}\u00a0` : mensaje;
}
