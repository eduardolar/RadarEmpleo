/** Cómo está la conexión con la cuenta de Microsoft (Outlook o Hotmail) que envía los correos */
export type EstadoConexionCorreo =
  'SinConfigurar' | 'Desconectado' | 'Conectando' | 'Conectado' | 'Caducado' | 'Error';

/** Respuesta de GET /api/correo/estado y de las operaciones de conectar, cancelar y desconectar */
export interface EstadoCorreo {
  /** Si la app está registrada en Microsoft (hay ClientId) */
  configurado: boolean;
  estado: EstadoConexionCorreo;
  /** El código que hay que escribir en la web de Microsoft: solo en Conectando y desde el PC */
  codigo: string | null;
  /** Dónde se escribe el código (microsoft.com/link): solo en Conectando y desde el PC */
  url: string | null;
  /** Hasta cuándo vale el código (ISO en UTC): solo en Conectando y desde el PC */
  expiraEn: string | null;
  /** La dirección de la cuenta conectada */
  cuenta: string | null;
  /** El nombre de la cuenta conectada, con el que se firman los correos */
  nombre: string | null;
  /** Por qué ha caducado o fallado, ya en español */
  motivo: string | null;
  /** Modo prueba: los correos solo pueden ir a la propia cuenta conectada */
  soloACuentaConectada: boolean;
  /** Desde el móvil, los tres a false */
  puedeConectar: boolean;
  puedeCancelar: boolean;
  puedeDesconectar: boolean;
}
