import { conPunto, duracion } from '../../agentes/utils/textos-ejecucion';
import { ErrorApi } from '../../core/interfaces/error-api.interface';
import { EstadoPreparacion, Preparacion } from '../interfaces/preparacion.interface';

// Como en los agentes, en pantalla no sale ninguna cifra en USD: el coste solo es para la API.

/** La insignia de cada estado (en femenino, como «la preparación») */
export const ETIQUETA_ESTADO_PREPARACION: Record<EstadoPreparacion, string> = {
  EnCola: 'En cola',
  Redactando: 'Redactando',
  Revisando: 'Revisando',
  Corrigiendo: 'Corrigiendo',
  Lista: 'Lista',
  ConFallos: 'Con fallos',
  Error: 'No ha salido',
  Cancelada: 'Cancelada',
};

/** El gasto de preparar, en el diálogo y en la ficha: más que un análisis, porque redacta, revisa y corrige */
export const AVISO_GASTO_PREPARAR =
  'Usa parte de tu tope diario de Claude: más que analizar el encaje, porque redacta, revisa y corrige.';

/** La API ya no la encuentra (404 en el seguimiento): sin esto se quedaría trabajando para siempre */
export const TEXTO_PERDIDA_PREPARACION =
  'Ya no se encuentra esta preparación: no se puede saber cómo acabó. Si la necesitas, tendrás que pedirla de nuevo.';

/** El 404 de «usar-igualmente» con la preparación aún en su sitio: la API todavía no tiene ese endpoint */
export const TEXTO_SIN_USAR_IGUALMENTE =
  'Esta versión de la app todavía no deja usarla igualmente: de momento, pide que lo corrija otra vez.';

/**
 * Los 409 de la API por su `codigo` (CodigosPreparacion), sin cifras en USD. Los demás (falta la carpeta
 * Curriculum, CV ilegibles…) ya traen en `detail` qué hacer; PreparacionActiva la retoma el diálogo
 */
const TEXTO_CONFLICTO: Record<string, string> = {
  TopePreparacion: 'Se ha llegado al tope de gasto de esta preparación.',
  TopeDiario: 'Se ha llegado al tope de uso de Claude de hoy. Podrás seguir mañana.',
  PreparacionNoReintentable:
    'Solo se puede reintentar una preparación que no ha salido o se ha quedado con fallos.',
  PreparacionNoActiva: 'Esta preparación ya ha terminado.',
  PreparacionCambiada: 'La preparación ha cambiado mientras tanto: ya ves cómo está ahora.',
  CandidaturaNoDetectada:
    'La candidatura ya no está en Detectada: solo se preparan las detectadas.',
  OfertaCerrada: 'La oferta ya está cerrada: no se prepara nada para ella.',
  SinAnalisisEncaje: 'Primero hay que analizar el encaje de esta candidatura.',
};

/** El texto de un error al pedir, cancelar o reintentar: el de su código si es un 409 conocido */
export function textoErrorPreparacion(error: ErrorApi): string {
  const codigo = error.codigo;
  // hasOwn: un código como «constructor» no puede sacar nada del prototipo
  return error.estado === 409 && codigo !== undefined && Object.hasOwn(TEXTO_CONFLICTO, codigo)
    ? TEXTO_CONFLICTO[codigo]
    : error.mensaje;
}

/** En qué paso falló, para «No ha salido al revisar» */
const AL_FALLAR: Record<EstadoPreparacion, string> = {
  EnCola: 'antes de empezar',
  Redactando: 'al redactar',
  Revisando: 'al revisar',
  Corrigiendo: 'al corregir',
  Lista: '',
  ConFallos: '',
  Error: '',
  Cancelada: '',
};

type DatosPreparacion = Pick<
  Preparacion,
  | 'estado'
  | 'activa'
  | 'conCarta'
  | 'vuelta'
  | 'vueltasMaximas'
  | 'fechaEstado'
  | 'inicio'
  | 'aceptadaPorEduardo'
  | 'fallos'
  | 'fallosDeReglas'
  | 'error'
  | 'estadoAlFallar'
>;

/** «el CV y la carta» o «el CV» */
export function documentosDe(preparacion: Pick<Preparacion, 'conCarta'>): string {
  return preparacion.conCarta ? 'el CV y la carta' : 'el CV';
}

/** El aviso de la ficha cuando queda Lista: «El CV y la carta para Acme están listos y revisados sin fallos.» */
export function textoListaPara(
  preparacion: Pick<Preparacion, 'conCarta'>,
  empresa: string,
): string {
  return preparacion.conCarta
    ? `El CV y la carta para ${empresa} están listos y revisados sin fallos.`
    : `El CV para ${empresa} está listo y revisado sin fallos.`;
}

/** La frase del panel con una Lista que el revisor ha dado por buena */
export function textoLista(preparacion: Pick<Preparacion, 'conCarta'>): string {
  return preparacion.conCarta
    ? 'El CV y la carta están listos y revisados.'
    : 'El CV está listo y revisado.';
}

/** El aviso al terminar si no se está en su ficha: sin la empresa si no se conoce */
export function textoAvisoTerminada(preparacion: Preparacion, empresa: string | null): string {
  const para = empresa ? ` para ${empresa}` : '';
  const de = preparacion.conCarta ? 'del CV y la carta' : 'del CV';
  switch (preparacion.estado) {
    case 'Lista':
      return empresa ? textoListaPara(preparacion, empresa) : textoLista(preparacion);
    case 'ConFallos':
      return `La preparación ${de}${para} se ha quedado con fallos.`;
    default:
      return `No ha salido la preparación ${de}${para}.`;
  }
}

/** «vuelta 1 de 2» desde la primera corrección; null en la primera redacción */
export function textoVuelta(
  preparacion: Pick<Preparacion, 'vuelta' | 'vueltasMaximas'>,
): string | null {
  return preparacion.vuelta > 0
    ? `vuelta ${preparacion.vuelta} de ${preparacion.vueltasMaximas}`
    : null;
}

/** El texto del botón que manda a /reintentar: en ConFallos pide una corrección más */
export function textoReintentar(preparacion: Pick<Preparacion, 'estado'>): string {
  return preparacion.estado === 'ConFallos' ? 'Pedir que lo corrija otra vez' : 'Reintentar';
}

/**
 * Cuánto lleva en el paso de trabajo actual («1 min 20 s»), para pintarlo aparte de la frase (no se
 * anuncia cada segundo). null en cola, en reposo o con una fecha inválida
 */
export function relojPreparacion(
  preparacion: Pick<Preparacion, 'estado' | 'activa' | 'fechaEstado'>,
  ahora: Date,
): string | null {
  if (!preparacion.activa || preparacion.estado === 'EnCola') {
    return null;
  }
  return duracion((ahora.getTime() - Date.parse(preparacion.fechaEstado)) / 1000);
}

/**
 * La frase del estado para la tarjeta. `ahora` añade lo que lleva en el paso de trabajo (null: sin el
 * tiempo, ver `relojPreparacion`)
 */
export function textoEstadoPreparacion(preparacion: DatosPreparacion, ahora: Date | null): string {
  const reloj = ahora === null ? null : relojPreparacion(preparacion, ahora);
  const conReloj = (frase: string): string => (reloj === null ? frase : `${frase} · ${reloj}`);
  const vuelta = textoVuelta(preparacion);

  switch (preparacion.estado) {
    case 'EnCola':
      return 'En cola: empezará cuando le toque.';
    case 'Redactando':
      return conReloj(`Redactando ${documentosDe(preparacion)}…`);
    case 'Revisando':
      return conReloj(
        vuelta === null
          ? `Revisando ${documentosDe(preparacion)}…`
          : `Revisando la corrección (${vuelta})…`,
      );
    case 'Corrigiendo':
      return conReloj(
        vuelta === null ? 'Corrigiendo los fallos…' : `Corrigiendo los fallos (${vuelta})…`,
      );
    case 'Lista':
      return preparacion.aceptadaPorEduardo
        ? 'Lista: la has dado por buena aunque el revisor encontró fallos.'
        : 'Lista: revisada sin fallos.';
    case 'ConFallos':
      return textoConFallos(preparacion);
    case 'Error':
      return textoError(preparacion);
    case 'Cancelada':
      return preparacion.inicio === null ? 'Cancelada antes de empezar.' : 'Cancelada.';
  }
}

function textoConFallos(preparacion: DatosPreparacion): string {
  const tras =
    preparacion.vuelta === 1 ? 'Tras una corrección' : `Tras ${preparacion.vuelta} correcciones`;
  if (preparacion.fallosDeReglas) {
    const siguen = preparacion.conCarta ? 'siguen' : 'sigue';
    return `${tras}, ${documentosDe(preparacion)} ${siguen} sin cumplir las reglas de la app. Pide que lo corrija otra vez.`;
  }
  const cuantos = preparacion.fallos.length;
  const fallos = cuantos === 1 ? 'un fallo' : cuantos > 1 ? `${cuantos} fallos` : 'fallos';
  return `${tras}, el revisor sigue viendo ${fallos}. Puedes pedir que lo corrija otra vez o usarla igualmente.`;
}

function textoError(preparacion: DatosPreparacion): string {
  const paso = preparacion.estadoAlFallar ? AL_FALLAR[preparacion.estadoAlFallar] : '';
  const titular = paso ? `No ha salido ${paso}.` : 'No ha salido.';
  const motivo = preparacion.error?.trim() ? conPunto(preparacion.error) : null;
  return motivo ? `${titular} ${motivo}` : titular;
}
