// Tipos del contrato de los envíos (F9: plan §2.6 y RadarEmpleo.Domain/Envios.cs). Los enums
// viajan como texto y las fechas como cadenas ISO en UTC (terminan en «Z»). Las listas nunca llegan a null.
//
// Lo que este front da por hecho de los endpoints (EnviosController):
// - POST /api/candidaturas/{id}/envios con `{ canal: "Correo" }` → 201 con el `Envio` nuevo; 409 con
//   ProblemDetails y su `codigo` (EnvioActivo lleva además `envioActivoId`).
// - GET /api/candidaturas/{id}/envios → `Envio[]`; GET /api/envios/{id} → `Envio` (404 si no existe).
// - PUT /api/envios/{id}/correo con `EditarCorreoEnvio` → `Envio`; 400 por campo; 409 con `codigo`.
// - POST /api/envios/{id}/confirmar con `{ hashResumen }` → `Envio` (Enviada, SinConfirmar o EsperaTuOk con
//   `error`); 409 con `codigo`.
// - POST /api/envios/{id}/ya-enviada, /cancelar y /no-salio, con cuerpo `{}` → el `Envio` ya cambiado (el
//   plan solo dice 200: se da por hecho que devuelven el envío, como los demás). /cancelar solo pasa
//   EsperaTuOk a Cancelada y /no-salio solo SinConfirmar a Fallido («No salió»): van separados para que un
//   «Descartar borrador» con datos viejos nunca dé por no salido un correo que pudo salir. En los dos, otro
//   estado da 409 (EnvioNoEditable y EnvioNoConfirmable).
// - 403 en los que cambian algo desde el móvil, la Demo o una web ajena: ahí los `puede…` llegan a false.

/** Por dónde se envía. En la F9 solo `Correo` */
export type CanalEnvio = 'Correo' | 'LinkedIn' | 'InfoJobs' | 'WebEmpresa';

/** Quién da el último paso. En la F9 siempre `Manual` */
export type ModoEnvio = 'Manual' | 'Automatico';

/**
 * Están todos los del dominio; la F9 solo usa EsperaTuOk, Enviando, Enviada, SinConfirmar, Cancelada y
 * Fallido (los demás son de la F10)
 */
export type EstadoEnvio =
  | 'Comprobando'
  | 'Rellenando'
  | 'EsperaTuOk'
  | 'Enviando'
  | 'Enviada'
  | 'NecesitaTuAyuda'
  | 'LoTerminasTu'
  | 'SinConfirmar'
  | 'Cancelada'
  | 'Fallido'
  | 'OfertaCerrada';

/** Los `codigo` de los 409 de los envíos (CodigosEnvio) y de la conexión del correo (CodigosCorreo) */
export const CODIGOS_ENVIO = {
  activo: 'EnvioActivo',
  yaEnviada: 'YaEnviada',
  candidaturaNoPreparada: 'CandidaturaNoPreparada',
  sinPreparacionLista: 'SinPreparacionLista',
  preparacionActiva: 'PreparacionActiva',
  sinAdjuntos: 'SinAdjuntos',
  adjuntoCambiado: 'AdjuntoCambiado',
  adjuntosDemasiadoGrandes: 'AdjuntosDemasiadoGrandes',
  /** El hash mandado no es el actual: hay que recargar la vista previa */
  resumenCambiado: 'ResumenCambiado',
  noEditable: 'EnvioNoEditable',
  noConfirmable: 'EnvioNoConfirmable',
  destinoNoPermitido: 'DestinoNoPermitido',
  /** La cuenta conectada no es la de la vista previa */
  cuentaCambiada: 'CuentaCambiada',
  correoNoConectado: 'CorreoNoConectado',
  correoSinConfigurar: 'CorreoSinConfigurar',
  /** Claude ya está respondiendo las preguntas del formulario de esta solicitud */
  preguntasEnMarcha: 'PreguntasEnMarcha',
} as const;

export type CodigoEnvio = (typeof CODIGOS_ENVIO)[keyof typeof CODIGOS_ENVIO];

/** Lo que se le pide a la API sobre un envío (o, `crear`, sobre la candidatura) */
export type OperacionEnvio =
  'crear' | 'editar' | 'confirmar' | 'enviar' | 'ya-enviada' | 'cancelar' | 'no-salio';

/** El CV siempre va; la carta se puede quitar */
export type TipoAdjuntoEnvio = 'Cv' | 'Carta';

/** Un PDF que va adjunto (los elige el servidor entre los de la preparación) */
export interface AdjuntoEnvio {
  documentoId: number;
  /** null si el documento ya no está en la ficha */
  tipo: TipoAdjuntoEnvio | null;
  nombre: string;
  bytes: number;
}

/** Respuesta de GET /api/envios/{id}, de la lista de la candidatura y de las operaciones */
export interface Envio {
  id: number;
  candidaturaId: number;
  /** La preparación Lista de la que salen los adjuntos */
  preparacionId: number;
  canal: CanalEnvio;
  modo: ModoEnvio;
  estado: EstadoEnvio;
  /** Una sola dirección; vacía mientras no se escribe (así no se puede enviar) */
  para: string;
  asunto: string;
  /** Texto plano, con los saltos como `\n` */
  cuerpo: string;
  /** Los que van en el correo */
  adjuntos: AdjuntoEnvio[];
  /** El CV y la carta vigentes de la preparación: entre ellos se elige (para volver a poner la carta) */
  adjuntosDisponibles: AdjuntoEnvio[];
  /** Se devuelve al editar y al confirmar: si ya no es el actual, la API contesta ResumenCambiado */
  hashResumen: string;
  /** Avisos ya en español para la vista previa (misma empresa hace poco, modo prueba…) */
  avisos: string[];
  /** Por qué no salió o por qué no se sabe, ya en español */
  error: string | null;
  /** La cuenta desde la que sale (la de «De»); null si no había ninguna conectada */
  cuentaRemitente: string | null;
  fechaAlta: string;
  /** Cuándo entró en su estado actual */
  fechaEstado: string;
  /** Cuándo se pulsó «Enviar correo» */
  confirmadoEn: string | null;
  /** Cuándo salió */
  fechaEnvio: string | null;
  textoConfirmacion: string | null;
  /** Desde el móvil, los cuatro a false */
  puedeEditar: boolean;
  puedeConfirmar: boolean;
  puedeCancelar: boolean;
  /** Sin confirmar: se puede decir que salió */
  puedeMarcarEnviada: boolean;
}

/** Lo que se puede cambiar del borrador */
export interface CorreoEnvio {
  para: string;
  asunto: string;
  cuerpo: string;
  /** Los documentos que van adjuntos (quitar la carta es no mandarla aquí) */
  adjuntosIds: number[];
}

/** Cuerpo de PUT /api/envios/{id}/correo */
export interface EditarCorreoEnvio extends CorreoEnvio {
  /** El del envío que se estaba viendo */
  hashResumen: string;
}
