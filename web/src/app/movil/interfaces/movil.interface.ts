/** Respuesta de POST /api/movil/canjear: el móvil recién vinculado y su código de acceso, que solo llega esta vez */
export interface MovilVinculado {
  id: number;
  /** El nombre con el que sale en la lista de Ajustes del PC */
  nombre: string;
  token: string;
}
