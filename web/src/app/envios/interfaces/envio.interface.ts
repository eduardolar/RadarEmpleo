import { EstadoEjecucion } from '../../agentes/interfaces/ejecucion.interface';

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
// - Por un portal (F10a): POST de crear con `{ canal: "LinkedIn", usarIgualmente? }` → LoTerminasTu (409
//   OfertaCerrada sin `usarIgualmente`); GET /api/candidaturas/{id}/envios/canales → `CanalesEnvio`;
//   GET /api/envios/{id}/hoja → `HojaEnvio`; POST /api/envios/{id}/ya-la-he-enviado con
//   `{ hashResumen, textoConfirmacion? }` → el `Envio` en Enviada; /cancelar también la descarta.
// - 403 en los que cambian algo desde el móvil, la Demo o una web ajena: ahí los `puede…` llegan a false.

/** Por dónde se envía: por correo (F9) o, la envía Eduardo, por un portal (F10a) */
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
  /** Por un portal, el último análisis dice que la oferta está cerrada: se puede enviar igualmente */
  ofertaCerrada: 'OfertaCerrada',
  noEsPortal: 'EnvioNoEsPortal',
} as const;

export type CodigoEnvio = (typeof CODIGOS_ENVIO)[keyof typeof CODIGOS_ENVIO];

/** Lo que se le pide a la API sobre un envío (o, `crear`, sobre la candidatura) */
export type OperacionEnvio =
  | 'crear'
  | 'editar'
  | 'confirmar'
  | 'enviar'
  | 'ya-enviada'
  | 'cancelar'
  | 'no-salio'
  | 'ya-la-he-enviado';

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
  /** Texto plano, con los saltos como `\n`. Null desde el móvil (suele llevar la carta: D7 de la F12) */
  cuerpo: string | null;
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
  /** Por un portal, pendiente (LoTerminasTu): se puede decir «Ya la he enviado» */
  puedeDecirQueLaEnviaste: boolean;
}

/** Respuesta de GET /api/candidaturas/{id}/envios/canales */
export interface CanalesEnvio {
  /** El de la última preparación Lista; null si no hay ninguna */
  canalPrevisto: CanalEnvio | null;
  /** El que dice el enlace de la oferta: solo una propuesta */
  canalSugerido: CanalEnvio;
  /** Los que admite crear (siempre el correo) */
  permitidos: CanalEnvio[];
}

/** Una respuesta habitual de formularios del perfil, para copiarla */
export interface RespuestaHoja {
  pregunta: string;
  respuesta: string;
}

/** Respuesta de GET /api/envios/{id}/hoja: lo que hace falta para solicitar en el portal */
export interface HojaEnvio {
  envioId: number;
  canal: CanalEnvio;
  /** El de la oferta, con https: se abre en otra pestaña solo si se pulsa */
  enlace: string;
  adjuntos: AdjuntoEnvio[];
  /** La carta sin formato; null sin carta o si no se ha podido leer (lo dice un aviso) */
  textoCarta: string | null;
  respuestasHabituales: RespuestaHoja[];
  /** Ya en español: la misma empresa hace poco, la oferta parece cerrada, la carta */
  avisos: string[];
  hashResumen: string;
  /** Desde el móvil y en la demo, false */
  puedeDecirQueLaEnviaste: boolean;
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

/** De dónde sale una respuesta propuesta por Claude (Contratos/Formularios.cs) */
export type FuenteRespuesta = 'RespuestasHabituales' | 'Perfil' | 'Cv';

/** Revisala: un tema que contestas tú, copiado de tus respuestas habituales */
export type EstadoRespuestaFormulario = 'Propuesta' | 'Revisala' | 'NecesitaTuRespuesta';

/** Una pregunta pegada con lo que deja la app de la propuesta de Claude */
export interface RespuestaFormulario {
  /** Su orden en lo pegado, desde 1 */
  numero: number;
  pregunta: string;
  estado: EstadoRespuestaFormulario;
  /** null si necesita tu respuesta */
  respuesta: string | null;
  fuente: FuenteRespuesta | null;
  cita: string | null;
  /** Por qué necesita tu respuesta (texto de la app); null en las demás */
  motivo: string | null;
}

/** Respuesta de GET /api/envios/{id}/preguntas/{ejecucionId}: sin respuestas si no terminó bien */
export interface RespuestasFormulario {
  ejecucionId: number;
  envioId: number;
  estado: EstadoEjecucion;
  error: string | null;
  respuestas: RespuestaFormulario[];
}
