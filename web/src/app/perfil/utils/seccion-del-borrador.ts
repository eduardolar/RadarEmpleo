import { BorradorSeccion, SeccionPerfil } from '../interfaces/perfil.interface';

export interface PistasSeccion {
  /** Dónde estaba la última vez que se vio: entre secciones idénticas, se queda en ella */
  indiceActual?: number | null;
  /**
   * Si al empezar a editarla ya había otra idéntica (mismo título y texto): entonces su texto no
   * dice cuál es y solo vale su posición
   */
  ambigua?: boolean;
}

/**
 * Dónde está ahora la sección que se empezó a editar (con ese título y ese texto). Por título si
 * solo hay una con ese título; si hay varias, la que sigue con el texto de cuando se empezó a editar
 * (y entre varias así, la de la posición actual). Si no se puede saber, null: mejor no guardar que
 * guardar en la sección equivocada.
 */
export function seccionDelBorrador(
  secciones: readonly SeccionPerfil[],
  inicio: SeccionPerfil,
  { indiceActual = null, ambigua = false }: PistasSeccion = {},
): number | null {
  const candidatas = secciones.flatMap((s, i) => (s.titulo === inicio.titulo ? [i] : []));
  if (ambigua) {
    return indiceActual !== null && candidatas.includes(indiceActual) ? indiceActual : null;
  }
  if (candidatas.length === 1) {
    return candidatas[0];
  }
  const iguales = candidatas.filter((i) => secciones[i].markdown === inicio.markdown);
  if (indiceActual !== null && iguales.includes(indiceActual)) {
    return indiceActual;
  }
  return iguales.length === 1 ? iguales[0] : null;
}

/** Si hay más de una sección con el mismo título y el mismo texto que esta */
export function seccionRepetida(
  secciones: readonly SeccionPerfil[],
  seccion: SeccionPerfil,
): boolean {
  return (
    secciones.filter((s) => s.titulo === seccion.titulo && s.markdown === seccion.markdown).length >
    1
  );
}

/** Si el borrador tiene algo distinto de lo que había al empezar */
export function borradorConCambios(borrador: BorradorSeccion | null): borrador is BorradorSeccion {
  return borrador !== null && borrador.markdown !== borrador.original;
}
