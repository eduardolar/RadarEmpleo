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
