import { conPunto, duracion } from '../../agentes/utils/textos-ejecucion';
import { ErrorApi } from '../../core/interfaces/error-api.interface';
import { Documento } from '../../documentos/interfaces/documento.interface';
import {
  AvisoAMano,
  DocumentoCorregible,
  EstadoPreparacion,
  FinRevision,
  Preparacion,
} from '../interfaces/preparacion.interface';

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
export const TEXTO_SIN_USAR_IGUALMENTE = 'Esta versión de la app todavía no deja quedártela así.';

/** Mientras trabaja, junto al reloj */
export const TEXTO_DURACION_PREPARACION = 'Suele tardar unos minutos.';

/**
 * Los 409 de la API por su `codigo` (CodigosPreparacion), sin cifras en USD. Los demás (falta la carpeta
 * Curriculum, CV ilegibles…) ya traen en `detail` qué hacer; PreparacionActiva la retoma el diálogo
 */
const TEXTO_CONFLICTO: Record<string, string> = {
  TopePreparacion: 'Esta preparación ya ha llegado a su tope de uso: no se puede corregir más.',
  TopeDiario: 'Hoy ya has llegado al tope de uso de Claude. Podrás seguir mañana.',
  PreparacionNoReintentable: 'Ahora mismo no hay nada que repetir en esta preparación.',
  PreparacionNoActiva: 'Esta preparación ya había terminado.',
  PreparacionCambiada: 'La preparación ha cambiado mientras tanto. Ahora ves cómo está.',
  CandidaturaNoDetectada:
    'Esta candidatura ya no está en Detectada, y solo se preparan las que lo están.',
  OfertaCerrada: 'La oferta ya está cerrada, así que no se prepara nada para ella.',
  SinAnalisisEncaje: 'Antes hay que analizar el encaje de esta candidatura.',
};

/** El texto de un error al pedir, cancelar o reintentar: el de su código si es un 409 conocido */
export function textoErrorPreparacion(error: ErrorApi): string {
  const codigo = error.codigo;
  // hasOwn: un código como «constructor» no puede sacar nada del prototipo
  return error.estado === 409 && codigo !== undefined && Object.hasOwn(TEXTO_CONFLICTO, codigo)
    ? TEXTO_CONFLICTO[codigo]
    : error.mensaje;
}

/** La línea de gasto de «Pedir otra revisión» en una Lista */
export const TEXTO_GASTO_PEDIR_REVISION =
  'Claude repasa los mismos documentos, sin cambiarlos. Usa un poco de tu tope diario.';

/** Con estos 409 no tiene sentido volver a pedirla: el botón se quita y el mensaje se queda */
export const CODIGOS_REVISION_DESCARTADA = ['TopePreparacion', 'SinDocumentos'];

/** Los 409 de «Pedir otra revisión» (van detrás de «No se ha podido pedir otra revisión.») */
const TEXTO_CONFLICTO_PEDIR_REVISION: Record<string, string> = {
  TopePreparacion: 'Esta preparación ya ha gastado lo que tenía. Puedes enviarla como está.',
  SinDocumentos: 'Ya no están sus documentos en la carpeta.',
  PreparacionNoRevisable: 'Ya no está lista ni con fallos.',
  EnvioActivo: 'Hay un envío en marcha. Si es un borrador, descártalo y vuelve a probar.',
};

/** El texto de un error de «Pedir otra revisión»; los demás 409 (tope diario, cambiada…), como al reintentar */
export function textoErrorVolverARevisar(error: ErrorApi): string {
  const codigo = error.codigo;
  return error.estado === 409 &&
    codigo !== undefined &&
    Object.hasOwn(TEXTO_CONFLICTO_PEDIR_REVISION, codigo)
    ? TEXTO_CONFLICTO_PEDIR_REVISION[codigo]
    : textoErrorPreparacion(error);
}

/**
 * El recuadro del panel si la última «Pedir otra revisión» falló; null si no hay nada que contar. El motivo va tal cual
 * tras «:»: suele empezar por «Claude», que no se puede pasar a minúscula
 */
export function textoAvisoRevision(preparacion: Pick<Preparacion, 'avisoRevision'>): string | null {
  const aviso = preparacion.avisoRevision?.trim();
  return aviso ? `La nueva revisión no salió: ${conPunto(aviso)}` : null;
}

/**
 * El aviso al acabar una «Pedir otra revisión» (ver `PreparacionesService.finDeRevision`): sin la empresa si no se
 * conoce. Cancelada no nombra la empresa: la acaba de cancelar quien lo lee
 */
export function textoFinRevision(
  preparacion: Pick<Preparacion, 'conCarta' | 'avisoRevision'>,
  fin: FinRevision,
  empresa: string | null,
): string {
  const para = empresa ? ` para ${empresa}` : '';
  const plural = preparacion.conCarta;
  switch (fin) {
    case 'lista':
      return plural
        ? `Revisados otra vez: el CV y la carta${para} están sin fallos.`
        : `Revisado otra vez: el CV${para} está sin fallos.`;
    case 'conFallos':
      return `La nueva revisión ha encontrado fallos en ${documentosDe(preparacion)}${para}.`;
    case 'noSalio': {
      const de = plural ? 'del CV y la carta' : 'del CV';
      const aviso = preparacion.avisoRevision?.trim();
      return aviso
        ? `No salió la nueva revisión ${de}${para}: ${conPunto(aviso)}`
        : `No salió la nueva revisión ${de}${para}.`;
    }
    case 'cancelada':
      return plural
        ? 'Revisión cancelada. El CV y la carta siguen como estaban.'
        : 'Revisión cancelada. El CV sigue como estaba.';
  }
}

/** En qué paso falló, para «No ha salido al revisar» */
const AL_FALLAR: Record<EstadoPreparacion, string> = {
  EnCola: 'antes de empezar',
  Redactando: 'al redactar',
  Revisando: 'al revisar',
  Corrigiendo: 'al corregir',
  // Sin titular de fallo: ver TEXTO_FALTA_COPIAR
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
> &
  Partial<Pick<Preparacion, 'revisandoOtraVez'>>;

/** «el CV y la carta» o «el CV» */
export function documentosDe(preparacion: Pick<Preparacion, 'conCarta'>): string {
  return preparacion.conCarta ? 'el CV y la carta' : 'el CV';
}

/** Lo que hace falta para saber si una Lista lleva avisos: sin `revisarAMano`, no los lleva */
type ConAvisos = Pick<Preparacion, 'conCarta'> & Partial<Pick<Preparacion, 'revisarAMano'>>;

/** Lista, pero con algo que el revisor ha visto en lo que la app no cambia: hay que revisarlo a mano */
export function hayQueRevisarAMano(
  preparacion: Partial<Pick<Preparacion, 'revisarAMano'>>,
): boolean {
  return (preparacion.revisarAMano?.length ?? 0) > 0;
}

/** La insignia de una Lista con algo que revisar a mano: «Lista: revisa 1 cosa», «Lista: revisa 3 cosas» */
export function etiquetaListaConAvisos(preparacion: Pick<Preparacion, 'revisarAMano'>): string {
  const cuantas = preparacion.revisarAMano.length;
  return cuantas === 1 ? 'Lista: revisa 1 cosa' : `Lista: revisa ${cuantas} cosas`;
}

/**
 * El título de lo que hay que revisar a mano: con fallos va detrás de ellos («Además…»); ya enviada (o con el correo
 * en marcha), ya no es «antes de enviar»
 */
export function tituloRevisarAMano(
  preparacion: Pick<Preparacion, 'estado'>,
  paso: PasoEnvio = 'otro',
): string {
  if (paso === 'hecho') {
    return 'Lo que el revisor vio en partes que la app no cambia';
  }
  return preparacion.estado === 'ConFallos'
    ? 'Además, revisa a mano antes de enviar'
    : 'Revisa a mano antes de enviar';
}

/** La indicación de los avisos «revisar a mano» cuando se puede pulsar «Ya lo he corregido» */
export const TEXTO_CORREGIR_EN_EL_WORD =
  'Corrígelo en el Word, guárdalo y pulsa «Ya lo he corregido»: la app vuelve a sacar el PDF (tarda unos segundos).';

/**
 * La de una Lista cuyo botón falta porque no hay agentes (la demo, el móvil, apagados): lo mismo que dice el borrador del
 * correo en ese caso (`EnviosService.TextoAvisoAMano` de la API)
 */
export const TEXTO_CORREGIR_SIN_AGENTES =
  'Corrígelo en el Word, guárdalo y envíalo por tu cuenta, o pulsa «Ya lo he corregido» desde el PC con los agentes encendidos.';

/**
 * Los PDF de la preparación con algo que revisar a mano, el CV primero: los dos si un aviso no dice de cuál. Son los
 * de «Ya lo he corregido» y sus .docx, los que hay que abrir
 */
export function pdfsConAvisos(
  preparacion: Pick<Preparacion, 'revisarAMano' | 'documentos'>,
): (Documento & { tipo: DocumentoCorregible })[] {
  const conAvisos = new Set(preparacion.revisarAMano.map((aviso) => aviso.documento));
  return (['CV', 'Carta'] as const)
    .filter((tipo) => conAvisos.has(tipo) || conAvisos.has(null))
    .flatMap((tipo) => {
      const pdf = preparacion.documentos.find(
        (d) => d.tipo === tipo && d.extension === 'pdf' && d.vigente,
      );
      return pdf ? [{ ...pdf, tipo }] : [];
    });
}

/**
 * Por qué no lo ha arreglado la app, qué Word abrir y dónde, y qué hacer al corregirlo, sin jerga. null si ya no toca
 * enviarla. `puedeCorregir`: está «Ya lo he corregido». `sinAgentes`: no está solo porque faltan los agentes (en una
 * Lista con su Word): entonces se dice cómo seguir sin él (`TEXTO_CORREGIR_SIN_AGENTES`); si no, no se nombra
 */
export function textoRevisarAMano(
  preparacion: Pick<Preparacion, 'carpetaSemana' | 'revisarAMano' | 'documentos'>,
  paso: PasoEnvio = 'otro',
  puedeCorregir = true,
  sinAgentes = false,
): string | null {
  if (paso === 'hecho') {
    return null;
  }
  const carpeta = `Curriculum, carpeta «${preparacion.carpetaSemana}»`;
  const words = pdfsConAvisos(preparacion).map(
    (pdf) => `«${pdf.nombreArchivo.replace(/\.pdf$/i, '.docx')}»`,
  );
  const donde =
    words.length > 0 ? `Abre ${words.join(' y ')} en ${carpeta}.` : `El Word está en ${carpeta}.`;
  const frase = `La app no cambia fechas, datos de contacto ni titulaciones. ${donde}`;
  if (puedeCorregir) {
    return `${frase} ${TEXTO_CORREGIR_EN_EL_WORD}`;
  }
  return sinAgentes && words.length > 0 ? `${frase} ${TEXTO_CORREGIR_SIN_AGENTES}` : frase;
}

/** El aviso de la ficha cuando «Ya lo he corregido» sale bien */
export const TEXTO_DOCUMENTO_CORREGIDO =
  'Listo: la app ha vuelto a sacar el PDF de tu Word y es el que se adjunta.';

/** Los 409 de «Ya lo he corregido»; DocumentoNoCorregible trae en `detail` el motivo (falta el Word, dos páginas…) */
const TEXTO_CONFLICTO_CORREGIDO: Record<string, string> = {
  PreparacionCambiada:
    'El documento ha cambiado mientras tanto (quizá desde otra pestaña). Ahora ves cómo está: si aún hace falta, vuelve a pulsar «Ya lo he corregido».',
  YaEnviada: 'Esta candidatura ya se ha enviado, así que el PDF ya no se cambia.',
  EnvioActivo:
    'El correo de esta candidatura se está enviando o ya ha salido, así que el PDF ya no se cambia.',
};

/**
 * El texto de un error de «Ya lo he corregido»: el de su código si es un 409 conocido; si no, el de la API. Con
 * PreparacionCambiada, el `detail` si viene: dice qué ha cambiado (o que el PDF ya está y basta con volver a pulsar)
 */
export function textoErrorCorregido(error: ErrorApi): string {
  const codigo = error.codigo;
  if (error.estado === 409 && codigo === 'PreparacionCambiada' && error.detalle) {
    return error.detalle;
  }
  return error.estado === 409 &&
    codigo !== undefined &&
    Object.hasOwn(TEXTO_CONFLICTO_CORREGIDO, codigo)
    ? TEXTO_CONFLICTO_CORREGIDO[codigo]
    : error.mensaje;
}

/**
 * DocumentoNoCorregible con su `detail` ya dice qué hacer (guardar el Word, dejarlo en una página…) y casi siempre
 * ni se ha llegado a sacar el PDF: va sin el «No se ha podido sacar el PDF…» delante
 */
export function errorCorregidoSeExplicaSolo(error: ErrorApi): boolean {
  return error.estado === 409 && error.codigo === 'DocumentoNoCorregible' && !!error.detalle;
}

/**
 * Cada aviso para leerlo en el panel: «En el CV, pon…». La primera letra del texto pasa a minúscula solo si el resto
 * de la primera palabra ya lo es: «PDF» y «LinkedIn» se quedan como están
 */
export function fraseRevisarAMano(aviso: AvisoAMano): string {
  if (!aviso.documento) {
    return aviso.texto;
  }
  const { texto: original } = aviso;
  const resto = /^\p{L}*/u.exec(original.slice(1))![0];
  const texto =
    resto === resto.toLowerCase() ? original.charAt(0).toLowerCase() + original.slice(1) : original;
  return `En ${aviso.documento === 'CV' ? 'el CV' : 'la carta'}, ${texto}`;
}

/** «antes de enviarlos» o «antes de enviarlo» */
function antesDeEnviar(preparacion: Pick<Preparacion, 'conCarta'>): string {
  return preparacion.conCarta ? 'antes de enviarlos' : 'antes de enviarlo';
}

/** El aviso de la ficha cuando queda Lista: «El CV y la carta para Acme están listos y revisados sin fallos.» */
export function textoListaPara(preparacion: ConAvisos, empresa: string): string {
  if (hayQueRevisarAMano(preparacion)) {
    return preparacion.conCarta
      ? `El CV y la carta para ${empresa} están listos, pero tienes que revisar algo a mano ${antesDeEnviar(preparacion)}.`
      : `El CV para ${empresa} está listo, pero tienes que revisar algo a mano ${antesDeEnviar(preparacion)}.`;
  }
  return preparacion.conCarta
    ? `El CV y la carta para ${empresa} están listos y revisados sin fallos.`
    : `El CV para ${empresa} está listo y revisado sin fallos.`;
}

/** La frase del panel con una Lista que el revisor ha dado por buena */
export function textoLista(preparacion: ConAvisos): string {
  if (hayQueRevisarAMano(preparacion)) {
    return preparacion.conCarta
      ? `El CV y la carta están listos, pero tienes que revisar algo a mano ${antesDeEnviar(preparacion)}.`
      : `El CV está listo, pero tienes que revisar algo a mano ${antesDeEnviar(preparacion)}.`;
  }
  return preparacion.conCarta
    ? 'El CV y la carta están listos y revisados.'
    : 'El CV está listo y revisado.';
}

/** Los documentos están aprobados y solo falta copiarlos: no es un fallo de la preparación */
export const TEXTO_FALTA_COPIAR =
  'Los documentos están aprobados, pero falta dejarlos en la carpeta de la semana. «Volver a copiarlos» no los revisa otra vez ni gasta nada.';

/** El aviso al terminar si no se está en su ficha: sin la empresa si no se conoce */
export function textoAvisoTerminada(preparacion: Preparacion, empresa: string | null): string {
  const para = empresa ? ` para ${empresa}` : '';
  const de = preparacion.conCarta ? 'del CV y la carta' : 'del CV';
  if (soloFaltaCopiar(preparacion)) {
    return `Los documentos${para} están aprobados, pero falta dejarlos en la carpeta de la semana.`;
  }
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

/**
 * Falló al copiar a la carpeta de la semana unos documentos ya aprobados: reintentar solo los vuelve a
 * copiar, sin revisar ni gastar nada (y sin mirar el tope)
 */
export function soloFaltaCopiar(
  preparacion: Pick<Preparacion, 'estado' | 'estadoAlFallar'>,
): boolean {
  return preparacion.estado === 'Error' && preparacion.estadoAlFallar === 'Lista';
}

/** El texto del botón que manda a /reintentar: en ConFallos pide una corrección más */
export function textoReintentar(
  preparacion: Pick<Preparacion, 'estado' | 'estadoAlFallar'>,
): string {
  if (soloFaltaCopiar(preparacion)) {
    return 'Volver a copiarlos';
  }
  return preparacion.estado === 'ConFallos' ? 'Corregir otra vez' : 'Reintentar';
}

/**
 * Lo que cuesta cada salida, sin empujar a ninguna: corregir gasta, quedártela así (si se puede) no.
 * `sePuedeQuedar`: «Quedármela así» está a la vista. null si reintentar no gasta (solo vuelve a copiar)
 */
export function textoGastoReintentar(
  preparacion: Pick<Preparacion, 'estado' | 'estadoAlFallar'>,
  sePuedeQuedar: boolean,
  sePuedePedirRevision = false,
): string | null {
  if (soloFaltaCopiar(preparacion)) {
    return null;
  }
  if (preparacion.estado !== 'ConFallos') {
    return 'Reintentar usa parte de tu tope diario de Claude.';
  }
  // Una sola línea para las tres salidas: dos líneas de gasto seguidas se leían como lo mismo
  if (sePuedePedirRevision) {
    const gasto = 'Corregir otra vez reescribe lo que falla; pedir otra revisión solo lo repasa.';
    return sePuedeQuedar
      ? `${gasto} Las dos usan tu tope diario; quedártela así no gasta.`
      : `${gasto} Las dos usan tu tope diario.`;
  }
  return sePuedeQuedar
    ? 'Corregir otra vez usa parte de tu tope diario de Claude; quedártela así no gasta nada.'
    : 'Corregir otra vez usa parte de tu tope diario de Claude.';
}

/**
 * Lo que toca tras preparar: enviarla con el panel del correo (`correo`), solicitarla en el portal de la
 * oferta (`portal`), de otra forma (`otro`) o nada, porque ya se ha enviado o hay un envío en marcha (`hecho`)
 */
export type PasoEnvio = 'correo' | 'portal' | 'otro' | 'hecho';

/**
 * La línea de «siguiente paso» de una Lista: lo que hay que revisar a mano y las dudas primero, si los hay. null si
 * ya no toca enviarla
 */
export function textoSiguientePaso(
  preparacion: Pick<Preparacion, 'dudas' | 'conCarta'> & Partial<Pick<Preparacion, 'revisarAMano'>>,
  paso: PasoEnvio = 'otro',
): string | null {
  if (paso === 'hecho') {
    return null;
  }
  const envia =
    paso === 'correo'
      ? 'envíala con «Revisar y enviar por correo», arriba'
      : paso === 'portal'
        ? 'envíala con «Enviar por el portal», arriba'
        : 'envía la candidatura';
  const antes = [
    ...(hayQueRevisarAMano(preparacion) ? ['corrige lo que se indica abajo'] : []),
    ...(preparacion.dudas.length > 0
      ? [hayQueRevisarAMano(preparacion) ? 'resuelve las dudas' : 'resuelve las dudas de abajo']
      : []),
  ];
  return `Siguiente paso: ${[...antes, `repasa ${documentosDe(preparacion)} y ${envia}`].join(', ')}.`;
}

/**
 * Cuánto lleva trabajando desde que empezó («1 min 20 s»; si aún no consta el inicio, desde que entró en
 * su estado), para pintarlo aparte de la frase (no se anuncia cada segundo). Revisando otra vez, desde que
 * empezó esa revisión: el inicio es el de la preparación, quizá de hace días. null en cola, en reposo o
 * con una fecha inválida
 */
export function relojPreparacion(
  preparacion: Pick<Preparacion, 'estado' | 'activa' | 'fechaEstado' | 'inicio'> &
    Partial<Pick<Preparacion, 'revisandoOtraVez'>>,
  ahora: Date,
): string | null {
  if (!preparacion.activa || preparacion.estado === 'EnCola') {
    return null;
  }
  const desde = preparacion.revisandoOtraVez
    ? preparacion.fechaEstado
    : (preparacion.inicio ?? preparacion.fechaEstado);
  return duracion((ahora.getTime() - Date.parse(desde)) / 1000);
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
      if (preparacion.revisandoOtraVez) {
        return conReloj(`Revisando otra vez ${documentosDe(preparacion)}…`);
      }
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
  const cuantos = preparacion.fallos.length;
  const fallos = cuantos === 1 ? 'un fallo' : cuantos > 1 ? `${cuantos} fallos` : 'fallos';
  // Sin correcciones: el revisor ha visto fallos en la primera revisión y aún no se ha corregido nada
  if (preparacion.vuelta === 0) {
    if (preparacion.fallosDeReglas) {
      const cuales = preparacion.conCarta ? 'El CV y la carta no cumplen' : 'El CV no cumple';
      return `${cuales} las reglas de la app. Pide que lo corrija.`;
    }
    return `El revisor ha visto ${fallos}. Puedes pedir que lo corrija o quedártela así.`;
  }
  const tras =
    preparacion.vuelta === 1 ? 'Tras una corrección' : `Tras ${preparacion.vuelta} correcciones`;
  if (preparacion.fallosDeReglas) {
    const siguen = preparacion.conCarta ? 'siguen' : 'sigue';
    return `${tras}, ${documentosDe(preparacion)} ${siguen} sin cumplir las reglas de la app. Pide que lo corrija otra vez.`;
  }
  return `${tras}, el revisor sigue viendo ${fallos}. Puedes pedir que lo corrija otra vez o quedártela así.`;
}

function textoError(preparacion: DatosPreparacion): string {
  // El `error` de la API repetiría lo mismo
  if (soloFaltaCopiar(preparacion)) {
    return TEXTO_FALTA_COPIAR;
  }
  const paso = preparacion.estadoAlFallar ? AL_FALLAR[preparacion.estadoAlFallar] : '';
  const titular = paso ? `No ha salido ${paso}.` : 'No ha salido.';
  const motivo = preparacion.error?.trim() ? conPunto(preparacion.error) : null;
  return motivo ? `${titular} ${motivo}` : titular;
}
