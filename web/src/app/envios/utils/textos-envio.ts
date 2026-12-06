import { ErrorApi } from '../../core/interfaces/error-api.interface';
import {
  CanalEnvio,
  CODIGOS_ENVIO,
  CodigoEnvio,
  EstadoEnvio,
  EstadoRespuestaFormulario,
  FuenteRespuesta,
  OperacionEnvio,
  RespuestaFormulario,
} from '../interfaces/envio.interface';

/** Desde el móvil, con un correo: se ve pero se hace en el PC */
export const TEXTO_SOLO_PC =
  'Desde el móvil solo se puede ver. Para enviar o confirmar el correo, abre esta ficha en el ordenador.';

/** Desde el móvil, con una solicitud por el portal pendiente */
export const TEXTO_SOLO_PC_PORTAL =
  'Desde el móvil puedes descargar y copiar. Para marcarla como enviada o descartarla, abre la ficha en el ordenador.';
export const TEXTO_DEMO_PORTAL =
  'Es la demo: la solicitud se ve, pero no se marca como enviada ni se descarta.';
export const TEXTO_SIN_RESPUESTAS = 'Aún no tienes respuestas habituales.';
/** Con un 404 el servicio lo olvida y el panel cambia: el motivo, en un aviso */
export const TEXTO_YA_NO_EXISTE = 'Este correo ya no existe.';
export const TEXTO_SOLICITUD_YA_NO_EXISTE = 'Esta solicitud ya no existe.';

/** Lo más que admite la API en las preguntas pegadas (ReglasFormulario) */
export const LARGO_PREGUNTAS = 4000;
export const MAXIMO_PREGUNTAS = 30;
export const TEXTO_SIN_PREGUNTAS = 'Pega las preguntas del formulario, una por línea.';
export const TEXTO_TOPE_AGOTADO =
  'Hoy ya has llegado al tope de uso de Claude. Podrás seguir mañana.';
export const TEXTO_PERFIL_CAMBIADO_RESPUESTA =
  'Tu perfil ha cambiado mientras tanto y ya lo tienes al día. Vuelve a pulsar «Guardar en mis respuestas habituales».';
export const TEXTO_UNA_LINEA = 'Tiene que ir en una sola línea.';
export const TEXTO_RESPUESTA_NO_GUARDABLE =
  'Esta no se puede guardar así en tus respuestas habituales. Escríbela en tu perfil.';
export const TEXTO_REVISALA = 'Comprueba que sigue valiendo.';
/** En el móvil, en vez de «Tu respuesta» */
export const TEXTO_CONTESTALA_EN_EL_PC = 'Contéstala desde el PC.';
/** La etiqueta de una que has contestado y guardado */
export const TEXTO_CONTESTADA = 'Contestada';

export const ETIQUETA_RESPUESTA: Record<EstadoRespuestaFormulario, string> = {
  Propuesta: 'Propuesta',
  Revisala: 'Revísala',
  NecesitaTuRespuesta: 'Necesita tu respuesta',
};

export const NOMBRE_FUENTE: Record<FuenteRespuesta, string> = {
  RespuestasHabituales: 'tus respuestas habituales',
  Perfil: 'tu perfil',
  Cv: 'tu CV',
};

/**
 * «De tu CV: «Angular (2021-2025)»»: de dónde sale una respuesta; null si no lo dice. De las respuestas
 * habituales, sin cita: es la línea del archivo en Markdown y dice lo mismo que la respuesta
 */
export function origenRespuesta(r: Pick<RespuestaFormulario, 'fuente' | 'cita'>): string | null {
  if (!r.fuente) {
    return null;
  }
  const de = `De ${NOMBRE_FUENTE[r.fuente]}`;
  return r.cita && r.fuente !== 'RespuestasHabituales' ? `${de}: «${r.cita}»` : de;
}

/** «4 respuestas. 2 tienes que contestarlas tú.» */
export function resumenRespuestas(respuestas: readonly RespuestaFormulario[]): string {
  const n = respuestas.length;
  const tuyas = respuestas.filter((r) => r.estado === 'NecesitaTuRespuesta').length;
  const total = `${n} ${n === 1 ? 'respuesta' : 'respuestas'}.`;
  if (tuyas === 0) {
    return total;
  }
  return `${total} ${tuyas} tienes que ${tuyas === 1 ? 'contestarla' : 'contestarlas'} tú.`;
}

/** «LinkedIn», «InfoJobs», «la web de la empresa» (o «el correo») */
export function nombreCanal(canal: CanalEnvio): string {
  return canal === 'WebEmpresa' ? 'la web de la empresa' : canal === 'Correo' ? 'el correo' : canal;
}

/** La insignia de cada estado (en masculino, como «el correo») */
export const ETIQUETA_ESTADO_ENVIO: Record<EstadoEnvio, string> = {
  Comprobando: 'Comprobando la oferta',
  Rellenando: 'Rellenando el formulario',
  EsperaTuOk: 'Borrador sin enviar',
  Enviando: 'Enviando',
  Enviada: 'Enviado',
  NecesitaTuAyuda: 'Necesita tu ayuda',
  LoTerminasTu: 'Lo terminas tú',
  SinConfirmar: 'Sin confirmar',
  Cancelada: 'Descartado',
  Fallido: 'No salió',
  OfertaCerrada: 'Oferta cerrada',
};

/**
 * Qué ha pasado y qué hacer, por cada `codigo` de los 409. Se prefieren a los de la API porque dicen
 * qué hacer desde la pantalla de la ficha
 */
export const MENSAJE_CODIGO_ENVIO: Record<CodigoEnvio, string> = {
  EnvioActivo:
    'Esta candidatura ya tiene un correo: un borrador, uno enviado o uno sin confirmar. Lo tienes en la ficha.',
  YaEnviada: 'Esta candidatura ya consta como enviada.',
  CandidaturaNoPreparada:
    'Solo se puede enviar por correo una candidatura en el estado «Preparada».',
  SinPreparacionLista: 'El CV todavía no está preparado: prepáralo antes de enviarlo.',
  PreparacionActiva: 'Se están preparando el CV o la carta: espera a que terminen para enviarlos.',
  SinAdjuntos:
    'No se encuentra ningún PDF de la preparación en la carpeta. Vuelve a preparar la candidatura.',
  AdjuntoCambiado:
    'Un PDF ha cambiado en la carpeta desde que se revisó, así que no se envía. Si has corregido el Word, cierra esta ventana y pulsa «Ya lo he corregido» en la ficha.',
  AdjuntosDemasiadoGrandes:
    'Los PDF ocupan más de lo que cabe en un correo. Vuelve a preparar la candidatura o envíalo tú desde Outlook.',
  ResumenCambiado:
    'El correo ha cambiado mientras tanto: revisa cómo está ahora y vuelve a enviarlo.',
  EnvioNoEditable: 'Este correo ya no es un borrador: no se puede cambiar ni descartar.',
  EnvioNoConfirmable:
    'Este correo ya no está pendiente: se ha enviado, se está enviando o se ha descartado.',
  DestinoNoPermitido: 'Estás en modo prueba: de momento solo se puede enviar a tu propia cuenta.',
  CuentaCambiada:
    'Has cambiado el correo conectado. Antes de enviarlo, revisa el correo con la cuenta nueva.',
  CorreoNoConectado: 'Tu correo no está conectado. Conéctalo en Ajustes y vuelve a probar.',
  CorreoSinConfigurar: 'Falta registrar la app en Microsoft (Correo:ClientId).',
  PreguntasEnMarcha:
    'Claude ya está respondiendo las preguntas de esta solicitud: espera a que termine para pegar otras.',
  OfertaCerrada:
    'Según el último análisis, la oferta ya no admite candidaturas. Si sigue abierta, pulsa «Enviar por el portal igualmente».',
  EnvioNoEsPortal: 'Este envío es por correo: no tiene hoja de solicitud.',
};

/** Los de una solicitud por el portal que no dicen lo mismo que los del correo */
const MENSAJE_CODIGO_PORTAL: Partial<Record<CodigoEnvio, string>> = {
  EnvioActivo: 'Esta candidatura ya tiene un envío pendiente o hecho: lo ves aquí arriba.',
  CandidaturaNoPreparada:
    'Esta candidatura ya no está como Preparada (quizá la cambiaste en otra pestaña). Recarga la ficha para verla al día.',
  ResumenCambiado:
    'La hoja ha cambiado en otra pestaña o en la carpeta, y ya la ves al día. Si ya la has enviado, vuelve a pulsar «Ya la he enviado».',
  AdjuntoCambiado:
    'Un PDF ha cambiado desde que se revisó. Déjalo como estaba o prepara la candidatura otra vez.',
  EnvioNoConfirmable:
    'Esta solicitud ya no está pendiente: ya consta como enviada o se ha descartado.',
  EnvioNoEditable: 'Esta solicitud ya no está pendiente: ya no se puede descartar.',
};

/** El mensaje de un error al crear, decir que se envió o descartar una solicitud por el portal */
export function textoErrorPortal(error: ErrorApi): string {
  const propio = error.codigo ? MENSAJE_CODIGO_PORTAL[error.codigo as CodigoEnvio] : undefined;
  return propio ?? textoErrorEnvio(error);
}

/** El `detail` de la API de estos dice qué PDF ha fallado y cuánto ocupa: se prefiere al genérico */
const CON_DETALLE: readonly string[] = [
  CODIGOS_ENVIO.adjuntoCambiado,
  CODIGOS_ENVIO.sinAdjuntos,
  CODIGOS_ENVIO.adjuntosDemasiadoGrandes,
];

/**
 * AdjuntoCambiado sin «Ya lo he corregido» en la ficha (la demo, el móvil o los agentes apagados): como el aviso
 * «revisar a mano» del borrador en ese caso
 */
export const TEXTO_ADJUNTO_CAMBIADO_SIN_BOTON =
  'Un PDF ha cambiado en la carpeta desde que se revisó, así que no se envía. Si has corregido el Word, envíalo por tu cuenta, o pulsa «Ya lo he corregido» en la ficha desde el PC con los agentes encendidos.';

/** Con «Sí, salió» o «No salió», EnvioNoConfirmable no es que ya no espere el OK */
const NO_SIN_CONFIRMAR = 'Solo se puede decir si salió de un correo que está sin confirmar.';

/** Al enviar, CandidaturaNoPreparada es que ha cambiado de estado con el borrador abierto (el mismo texto que la API) */
const YA_NO_PREPARADA =
  'Esta candidatura ya no está como Preparada: el correo no se envía. Descártalo en la ficha.';

/**
 * El mensaje de un error de los envíos: el de su `codigo` si es conocido; si no, el de la API.
 * `operacion`, la que ha fallado, afina el de EnvioNoConfirmable. `conBotonCorregir`: hay «Ya lo he corregido» en la
 * ficha (`agentesDisponibles`); sin él, AdjuntoCambiado no lo da como si estuviera
 */
export function textoErrorEnvio(
  error: ErrorApi,
  operacion?: OperacionEnvio,
  conBotonCorregir = false,
): string {
  const codigo = error.codigo;
  if (
    codigo === CODIGOS_ENVIO.noConfirmable &&
    (operacion === 'ya-enviada' || operacion === 'no-salio')
  ) {
    return NO_SIN_CONFIRMAR;
  }
  if (
    codigo === CODIGOS_ENVIO.candidaturaNoPreparada &&
    (operacion === 'enviar' || operacion === 'confirmar')
  ) {
    return YA_NO_PREPARADA;
  }
  if (codigo !== undefined && error.detalle && CON_DETALLE.includes(codigo)) {
    return error.detalle;
  }
  if (codigo === CODIGOS_ENVIO.adjuntoCambiado && !conBotonCorregir) {
    return TEXTO_ADJUNTO_CAMBIADO_SIN_BOTON;
  }
  if (codigo !== undefined && Object.hasOwn(MENSAJE_CODIGO_ENVIO, codigo)) {
    return MENSAJE_CODIGO_ENVIO[codigo as CodigoEnvio];
  }
  return error.mensaje;
}

const KB = 1024;
const MB = KB * 1024;
const NUMERO = new Intl.NumberFormat('es-ES', { maximumFractionDigits: 1 });

/** El tamaño de un adjunto: «512 bytes», «178 KB», «1,2 MB» */
export function tamanoAdjunto(bytes: number): string {
  if (bytes < KB) {
    return `${bytes} bytes`;
  }
  const kb = Math.round(bytes / KB);
  if (kb < KB) {
    return `${kb} KB`;
  }
  return `${NUMERO.format(bytes / MB)} MB`;
}
