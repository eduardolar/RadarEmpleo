import { BorradorSeccion, SeccionPerfil } from '../interfaces/perfil.interface';

/**
 * Dónde está ahora la sección que se empezó a editar (con ese título y ese texto). Por título si solo hay una con ese título; si hay
 * varias, la única que sigue con el texto de cuando se empezó a editar. Si no se puede saber, null:
 * mejor no guardar que guardar en la sección equivocada.
 */
export function seccionDelBorrador(
  secciones: readonly SeccionPerfil[],
  inicio: SeccionPerfil,
): number | null {
  const candidatas = secciones.flatMap((s, i) => (s.titulo === inicio.titulo ? [i] : []));
  if (candidatas.length === 1) {
    return candidatas[0];
  }
  const iguales = candidatas.filter((i) => secciones[i].markdown === inicio.markdown);
  return iguales.length === 1 ? iguales[0] : null;
}

/** Si el borrador tiene algo distinto de lo que había al empezar */
export function borradorConCambios(borrador: BorradorSeccion | null): borrador is BorradorSeccion {
  return borrador !== null && borrador.markdown !== borrador.original;
}
