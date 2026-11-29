import { conPunto } from '../../agentes/utils/textos-ejecucion';
import { ETIQUETAS_ESTADO } from '../../candidaturas/utils/etiquetas';
import { formatearFecha } from '../../shared/utils/fechas-madrid';
import {
  FilaFuera,
  FilaSinLeer,
  FilaVistaPrevia,
  ResultadoAplicacion,
  ResultadoFila,
  ResumenImportacion,
} from '../interfaces/importacion.interface';

/** Solo estas filas cambian algo al aplicar */
const RESULTADOS_APLICABLES: readonly ResultadoFila[] = ['Nueva', 'AvanzaEstado'];

/** Va en la misma zona que el resultado: el import es válido aunque falle esta copia */
export const AVISO_RADAR =
  'Tus candidaturas están guardadas. La copia de tu carpeta no se ha podido actualizar: se intentará en el próximo cambio.';

function contar(total: number, singular: string, plural: string): string {
  return `${total} ${total === 1 ? singular : plural}`;
}

export function filasAplicables(filas: FilaVistaPrevia[]): FilaVistaPrevia[] {
  return filas.filter((f) => RESULTADOS_APLICABLES.includes(f.resultado));
}

/**
 * Las que salen marcadas al leer: las aplicables sin aviso (las que lo llevan, mejor mirarlas antes),
 * menos las que ya se habían desmarcado en una lectura anterior (`desmarcadas`)
 */
export function clavesPorDefecto(
  filas: FilaVistaPrevia[],
  desmarcadas: ReadonlySet<string> = new Set(),
): ReadonlySet<string> {
  return new Set(
    filasAplicables(filas)
      .filter((f) => f.avisos.length === 0 && !desmarcadas.has(f.clave))
      .map((f) => f.clave),
  );
}

export function filasConResultado(
  filas: FilaVistaPrevia[],
  resultado: ResultadoFila,
): FilaVistaPrevia[] {
  return filas.filter((f) => f.resultado === resultado);
}

/** «3 nuevas», «1 cambia de estado»... sin las que están a cero */
export function lineasResumen(resumen: ResumenImportacion): string[] {
  const lineas: [number, string, string][] = [
    [resumen.nuevas, 'nueva', 'nuevas'],
    [resumen.avanzan, 'cambia de estado', 'cambian de estado'],
    [resumen.yaExisten, 'ya la tienes', 'ya las tienes'],
    [resumen.paraRevisar, 'para revisar', 'para revisar'],
    // No «sin leer»: sonaría a correo pendiente de abrir
    [resumen.sinLeer, 'no se puede leer', 'no se pueden leer'],
  ];
  return lineas
    .filter(([total]) => total > 0)
    .map(([total, singular, plural]) => contar(total, singular, plural));
}

/** Qué pasa con cada grupo plegado y qué puede hacer Eduardo con él */
export const EXPLICACION_YA_EXISTEN = 'Ya están en la app. No se tocan.';
export const EXPLICACION_PARA_REVISAR =
  'Estas no se guardan. Cada una dice por qué; si hace falta, corrígela a mano en la app o en tu archivo.';
/** Junto a las filas por aplicar, si alguna lleva aviso: por eso sale sin marcar */
export const EXPLICACION_SIN_MARCAR =
  'Las que llevan aviso salen sin marcar: míralas y márcalas si están bien. Las que dejes sin marcar no se guardan y volverán a salir al leer el archivo otra vez.';
/** El botón de guardar con todo desmarcado */
export const TEXTO_BOTON_SIN_MARCAR = 'Marca al menos una candidatura';
export const EXPLICACION_SIN_LEER =
  'Corrige estas líneas en tu archivo, guárdalo y pulsa «Leer el archivo otra vez».';

/**
 * «Añadir 3 candidaturas», «Actualizar 1 candidatura» o «Añadir 3 candidaturas y actualizar 2», con las
 * elegidas. Sin ninguna, el botón (desactivado) dice qué falta en vez de «0 candidaturas»
 */
export function textoBotonAplicar({
  nuevas,
  avanzan,
}: Pick<ResumenImportacion, 'nuevas' | 'avanzan'>): string {
  const candidaturas = (total: number) => contar(total, 'candidatura', 'candidaturas');
  if (nuevas === 0 && avanzan === 0) {
    return TEXTO_BOTON_SIN_MARCAR;
  }
  if (nuevas > 0 && avanzan > 0) {
    return `Añadir ${candidaturas(nuevas)} y actualizar ${avanzan}`;
  }
  return nuevas > 0 ? `Añadir ${candidaturas(nuevas)}` : `Actualizar ${candidaturas(avanzan)}`;
}

/**
 * Lo que ha hecho la aplicación. `sinCambios` no se enseña: mezcla las que ya existían con las que no
 * se pidieron. Con 0 y 0 es que otra aplicación se ha adelantado, y no es ningún fallo.
 */
export function textoResultado({ creadas, avanzadas, paraRevisar }: ResultadoAplicacion): string {
  const hecho = textoHecho(creadas, avanzadas);
  if (paraRevisar === 0) {
    return hecho;
  }
  return `${hecho} ${paraRevisar === 1 ? 'Queda 1' : `Quedan ${paraRevisar}`} para revisar.`;
}

function textoHecho(creadas: number, avanzadas: number): string {
  if (creadas === 0 && avanzadas === 0) {
    return 'No había nada nuevo que añadir.';
  }
  if (creadas === 0) {
    return avanzadas === 1
      ? 'Se ha actualizado 1 candidatura.'
      : `Se han actualizado ${avanzadas} candidaturas.`;
  }
  const anadidas =
    creadas === 1 ? 'Se ha añadido 1 candidatura' : `Se han añadido ${creadas} candidaturas`;
  if (avanzadas === 0) {
    return `${anadidas}.`;
  }
  return `${anadidas} y ${avanzadas === 1 ? 'se ha actualizado 1' : `se han actualizado ${avanzadas}`}.`;
}

function quedaAlgoPorMirar({ paraRevisar, sinLeer }: ResumenImportacion): boolean {
  return paraRevisar + sinLeer > 0;
}

/**
 * Título cuando no queda nada que guardar. «Todo al día» solo si tampoco hay filas para revisar ni sin
 * leer: con ellas no lo está, aunque ya no haya nada que añadir
 */
export function tituloNadaQueAplicar(resumen: ResumenImportacion, recienAplicado: boolean): string {
  if (!quedaAlgoPorMirar(resumen)) {
    return 'Todo al día';
  }
  return recienAplicado ? 'Importación hecha' : 'No queda nada por añadir';
}

/** Debajo del título cuando no hay nada que guardar (y no se acaba de aplicar) */
export function textoNadaQueAnadir(resumen: ResumenImportacion): string {
  return quedaAlgoPorMirar(resumen)
    ? 'Abajo tienes las que conviene revisar.'
    : 'No hay candidaturas nuevas que añadir.';
}

/**
 * null si no hay ninguno. Son una estimación: por eso «unos». Con `conClaude`, el aviso lleva al lado el botón
 * de extraerlos: ya no es «más adelante»
 */
export function textoEnviosEnTexto(enviosEnTexto: number, conClaude = false): string | null {
  if (enviosEnTexto === 0) {
    return null;
  }
  if (conClaude) {
    return enviosEnTexto === 1
      ? 'Hay 1 envío escrito como texto, fuera de la tabla: Claude puede leerlo.'
      : `Hay unos ${enviosEnTexto} envíos escritos como texto, fuera de la tabla: Claude puede leerlos.`;
  }
  return enviosEnTexto === 1
    ? 'Hay 1 envío escrito como texto; ese se podrá importar más adelante.'
    : `Hay unos ${enviosEnTexto} envíos escritos como texto; esos se podrán importar más adelante.`;
}

/**
 * La línea que dice que la vista es la combinada: «Tabla + 34 leídas del texto libre con Claude», y
 * si se ha perdido alguna parte, « · 1 parte no se ha podido leer»
 */
export function textoVistaCombinada(delTextoLibre: number, partesPerdidas = 0): string {
  const leidas = `Tabla + ${delTextoLibre} ${delTextoLibre === 1 ? 'leída' : 'leídas'} del texto libre con Claude`;
  if (partesPerdidas <= 0) {
    return leidas;
  }
  return partesPerdidas === 1
    ? `${leidas} · 1 parte no se ha podido leer`
    : `${leidas} · ${partesPerdidas} partes no se han podido leer`;
}

export const EXPLICACION_FUERA =
  'Claude las ha leído en el texto libre, pero no se añaden. Cada una dice por qué. No tienes que hacer nada salvo que el motivo esté mal.';
export const EXPLICACION_DUDAS =
  'Lo que Claude no ha tenido claro. Si algo está mal, corrígelo en tu archivo y vuelve a extraer.';

/** Debajo del botón de extraer, antes de lo que gasta */
export const AVISO_SOLO_LEE = 'Claude solo lee: verás lo que encuentre antes de añadir nada.';
/** Junto a la tarjeta mientras la extracción no ha terminado */
export const AVISO_PUEDE_TARDAR =
  'Suele tardar unos 2 o 3 min, más si el texto es largo. Puedes salir: la tarea sigue y la verás aquí al volver.';

/** «Claude terminó de leer el texto libre (hace 12 min).»: una extracción ya hecha que se puede ver */
export function textoExtraccionLeida(fin: string, ahora: Date): string {
  const minutos = Math.max(0, Math.floor((ahora.getTime() - new Date(fin).getTime()) / 60_000));
  const hace =
    minutos < 1
      ? 'hace un momento'
      : minutos < 60
        ? `hace ${minutos} min`
        : `hace ${Math.floor(minutos / 60)} h`;
  return `Claude terminó de leer el texto libre (${hace}).`;
}

/** «Línea 12: motivo»; sin línea (0, una cita que no se ha encontrado), solo el motivo */
export function textoFilaSinLeer({ linea, motivo }: FilaSinLeer): string {
  return linea > 0 ? `Línea ${linea}: ${motivo}` : motivo;
}

/** «Línea 12 · Acme · Backend · 12 sept 2026: Ya está en la tabla del registro.» Sin línea (0), sin ese trozo */
export function textoFilaFuera({ linea, empresa, puesto, fecha, aviso }: FilaFuera): string {
  const datos = [linea > 0 ? `Línea ${linea}` : null, empresa, puesto, formatearFecha(fecha)];
  return `${datos.filter(Boolean).join(' · ')}: ${conPunto(aviso)}`;
}

/** «De Enviada a Entrevista» si cambia; si ya existe, cómo está en la app; si no, cómo llega */
export function textoEstadoFila(fila: FilaVistaPrevia): string {
  const registro = ETIQUETAS_ESTADO[fila.estadoRegistro];
  if (!fila.estadoActual) {
    return registro;
  }
  const actual = ETIQUETAS_ESTADO[fila.estadoActual];
  if (fila.resultado === 'AvanzaEstado') {
    return `De ${actual} a ${registro}`;
  }
  return fila.resultado === 'YaExiste' ? actual : registro;
}
