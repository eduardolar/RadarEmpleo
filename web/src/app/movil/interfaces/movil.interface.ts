/** Respuesta de POST /api/movil/canjear: el móvil recién vinculado y su código de acceso, que solo llega esta vez */
export interface MovilVinculado {
  id: number;
  /** El nombre con el que sale en la lista de Ajustes del PC */
  nombre: string;
  token: string;
}

/** Un móvil vinculado, en la lista de Ajustes del PC (GET /api/movil/dispositivos) */
export interface DispositivoMovil {
  id: number;
  nombre: string;
  fechaAlta: string;
  /** null si aún no ha hecho ninguna petición */
  ultimoUso: string | null;
}

/** POST /api/movil/vinculos: lo que lleva el QR (con el código de un solo uso) y cuándo caduca */
export interface VinculoMovil {
  url: string;
  caduca: string;
}

/** GET /api/movil/configuracion: sin dirección del PC en Tailscale no se puede vincular ninguno */
export interface ConfiguracionMovil {
  direccionRemota: string | null;
}
