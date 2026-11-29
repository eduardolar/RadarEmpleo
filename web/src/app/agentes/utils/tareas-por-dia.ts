import { diaMadrid, formatearFecha, horaMadrid, sumarDias } from '../../shared/utils/fechas-madrid';
import { EjecucionAgente } from '../interfaces/ejecucion.interface';
import { claveDeTarea, ultimasDeCadaTarea } from './ultimas-ejecuciones';

export type FiltroTareas = 'todas' | 'sin-resolver' | 'en-marcha';

export const FILTROS_TAREAS: readonly { valor: FiltroTareas; texto: string }[] = [
  { valor: 'todas', texto: 'Todas' },
  { valor: 'sin-resolver', texto: 'Sin resolver' },
  { valor: 'en-marcha', texto: 'En marcha' },
];

/** Las tareas de un día de Madrid, con su encabezado («Hoy», «Ayer» o «20 nov 2026») */
export interface TareasDeUnDia {
  dia: string;
  titulo: string;
  tareas: readonly EjecucionAgente[];
}

type ClaveDeTarea = Pick<EjecucionAgente, 'tarea' | 'candidaturaId' | 'rastreoId'>;

/**
 * Los ids de los errores ya resueltos: la misma tarea, con la misma candidatura y rastreo, salió bien
 * después (una con id mayor terminó en Ok). En /agentes se ven atenuados
 */
export function erroresResueltos(
  lista: readonly (ClaveDeTarea & Pick<EjecucionAgente, 'id' | 'estado'>)[],
): ReadonlySet<number> {
  const ultimaBuena = new Map<string, number>();
  for (const e of lista) {
    if (e.estado === 'Ok' && (ultimaBuena.get(claveDeTarea(e)) ?? -Infinity) < e.id) {
      ultimaBuena.set(claveDeTarea(e), e.id);
    }
  }
  return new Set(
    lista
      .filter((e) => e.estado === 'Error' && (ultimaBuena.get(claveDeTarea(e)) ?? -Infinity) > e.id)
      .map((e) => e.id),
  );
}

/**
 * Los ids de los errores sin resolver que ya se volvieron a lanzar: hay una más reciente de la misma tarea,
 * candidatura y rastreo (`ultimas` son los ids de `ultimasDeCadaTarea`). No llevan «Reintentar»
 */
export function erroresRelanzados(
  lista: readonly Pick<EjecucionAgente, 'id' | 'estado'>[],
  ultimas: ReadonlySet<number>,
  resueltos: ReadonlySet<number>,
): ReadonlySet<number> {
  return new Set(
    lista
      .filter((e) => e.estado === 'Error' && !ultimas.has(e.id) && !resueltos.has(e.id))
      .map((e) => e.id),
  );
}

function enMarcha(e: Pick<EjecucionAgente, 'estado'>): boolean {
  return e.estado === 'EnCola' || e.estado === 'EnCurso';
}

/**
 * El id de la lectura del registro que lleva «Ver en Importación»: la última que ha terminado, si salió
 * bien (null si no). Las que siguen en cola o en curso no cuentan: mientras llega la nueva, el enlace no
 * se va de la anterior
 */
export function lecturaParaImportacion(
  lista: readonly Pick<EjecucionAgente, 'id' | 'tarea' | 'estado'>[],
): number | null {
  const ultima = lista
    .filter((e) => e.tarea === 'ExtraerRegistro' && !enMarcha(e))
    .reduce<(typeof lista)[number] | null>((a, e) => (a === null || e.id > a.id ? e : a), null);
  return ultima?.estado === 'Ok' ? ultima.id : null;
}

/**
 * Lo que deja el filtro, en el mismo orden. «Sin resolver» son los errores que no salieron bien después
 * (`resueltos`, de `erroresResueltos`) y lo que está en marcha de esas mismas tareas: si no, al reintentar
 * con el filtro puesto la tarea nueva (en cola) no se vería. Si ese reintento se canceló y es lo último de
 * la tarea, también pasa: lleva el «Reintentar» y es «la más reciente» a la que manda el error
 */
export function filtrarTareas<T extends ClaveDeTarea & Pick<EjecucionAgente, 'id' | 'estado'>>(
  lista: readonly T[],
  filtro: FiltroTareas,
  resueltos: ReadonlySet<number>,
): T[] {
  switch (filtro) {
    case 'sin-resolver': {
      const sinResolver = (e: T) => e.estado === 'Error' && !resueltos.has(e.id);
      const pendientes = new Set(lista.filter(sinResolver).map(claveDeTarea));
      const ultimas = ultimasDeCadaTarea(lista);
      const siguePendiente = (e: T) =>
        enMarcha(e) || (e.estado === 'Cancelada' && ultimas.has(e.id));
      return lista.filter(
        (e) => sinResolver(e) || (siguePendiente(e) && pendientes.has(claveDeTarea(e))),
      );
    }
    case 'en-marcha':
      return lista.filter(enMarcha);
    default:
      return [...lista];
  }
}

/**
 * Lo que se anuncia al cambiar de filtro: cuántas tareas deja («2 tareas») o, si no deja ninguna, por qué
 * la lista está vacía
 */
export function textoDelFiltro(filtro: FiltroTareas, cuantas: number): string {
  if (cuantas > 0) {
    return cuantas === 1 ? '1 tarea' : `${cuantas} tareas`;
  }
  switch (filtro) {
    case 'sin-resolver':
      return 'No queda nada sin resolver.';
    case 'en-marcha':
      return 'Ahora mismo no hay ninguna tarea en marcha.';
    default:
      return 'Ninguna tarea.';
  }
}

/** El día de Madrid de una fecha ISO; cadena vacía si la fecha no vale (un dato roto no tira la página) */
export function diaDeFecha(fecha: string): string {
  return Number.isNaN(Date.parse(fecha)) ? '' : diaMadrid(fecha);
}

/** El día de Madrid en que se lanzó; cadena vacía si la fecha no vale */
function diaDeAlta(e: Pick<EjecucionAgente, 'fechaAlta'>): string {
  return diaDeFecha(e.fechaAlta);
}

/** La hora de Madrid en que se lanzó («11:00»); cadena vacía si la fecha no vale */
export function horaDeAlta(e: Pick<EjecucionAgente, 'fechaAlta'>): string {
  return Number.isNaN(Date.parse(e.fechaAlta)) ? '' : horaMadrid(e.fechaAlta);
}

/** Agrupa por el día de Madrid en que se lanzaron, sin cambiar el orden en que llegan (lo último, arriba) */
export function agruparPorDia(lista: readonly EjecucionAgente[], hoy: string): TareasDeUnDia[] {
  const ayer = sumarDias(hoy, -1);
  const grupos = new Map<string, EjecucionAgente[]>();
  for (const e of lista) {
    const dia = diaDeAlta(e);
    const grupo = grupos.get(dia);
    if (grupo) {
      grupo.push(e);
    } else {
      grupos.set(dia, [e]);
    }
  }
  return [...grupos].map(([dia, tareas]) => ({
    dia,
    titulo:
      dia === hoy ? 'Hoy' : dia === ayer ? 'Ayer' : dia === '' ? 'Sin fecha' : formatearFecha(dia),
    tareas,
  }));
}

/**
 * «Hoy: 3 tareas · 1 sin resolver»: lo lanzado hoy (día de Madrid) y cuántos fallos siguen pendientes.
 * «N tareas» cuenta filas (cada lanzamiento es una tarea, como en la lista); «sin resolver» cuenta tareas
 * distintas (la misma tarea, candidatura y rastreo): un error y su reintento, que también falló, son 1. Si
 * todos los fallos de hoy salieron bien después, «· todo salió bien» (o «· ningún fallo sin resolver» si
 * hoy queda algo en marcha o cancelado); sin fallos, solo las tareas. La lista llega cortada a `limite`:
 * si hoy la llena, puede haber más y se dice «50 o más tareas»
 */
export function recuentoDeHoy(
  lista: readonly (ClaveDeTarea & Pick<EjecucionAgente, 'id' | 'fechaAlta' | 'estado'>)[],
  hoy: string,
  resueltos: ReadonlySet<number>,
  limite: number,
): string {
  const deHoy = lista.filter((e) => diaDeAlta(e) === hoy);
  if (deHoy.length === 0) {
    return 'Hoy: ninguna tarea';
  }
  const tareas =
    deHoy.length >= limite
      ? `${limite} o más tareas`
      : deHoy.length === 1
        ? '1 tarea'
        : `${deHoy.length} tareas`;
  const fallos = deHoy.filter((e) => e.estado === 'Error');
  if (fallos.length === 0) {
    return `Hoy: ${tareas}`;
  }
  const sinResolver = new Set(fallos.filter((e) => !resueltos.has(e.id)).map(claveDeTarea)).size;
  if (sinResolver > 0) {
    return `Hoy: ${tareas} · ${sinResolver} sin resolver`;
  }
  // Con algo en marcha o cancelado, «todo salió bien» diría más de lo que se sabe
  const todoHecho = deHoy.every((e) => !enMarcha(e) && e.estado !== 'Cancelada');
  return `Hoy: ${tareas} · ${todoHecho ? 'todo salió bien' : 'ningún fallo sin resolver'}`;
}
