export const CLAVE_TOKEN_MOVIL = 'radar-empleo.movil-token';

/** El código de acceso guardado en este dispositivo; en el PC no hay ninguno */
export function leerToken(): string | null {
  try {
    const valor = localStorage.getItem(CLAVE_TOKEN_MOVIL);
    return valor !== null && valor.trim() !== '' ? valor : null;
  } catch {
    return null;
  }
}

export function guardarToken(token: string): void {
  try {
    localStorage.setItem(CLAVE_TOKEN_MOVIL, token);
  } catch {
    // Sin almacenamiento (modo privado estricto) el vínculo dura hasta cerrar la pestaña
  }
}

export function borrarToken(): void {
  try {
    localStorage.removeItem(CLAVE_TOKEN_MOVIL);
  } catch {
    // Sin almacenamiento no había nada guardado
  }
}
