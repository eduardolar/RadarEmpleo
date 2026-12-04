import { PropuestaPerfil } from '../interfaces/propuestas-perfil.interface';

export interface GrupoPropuestas {
  seccion: string;
  propuestas: PropuestaPerfil[];
}

/** Por sección, en el orden en que salen en el perfil, y dentro de cada una de arriba abajo */
export function agruparPorSeccion(propuestas: readonly PropuestaPerfil[]): GrupoPropuestas[] {
  const grupos = new Map<string, PropuestaPerfil[]>();
  for (const propuesta of [...propuestas].sort((a, b) => a.linea - b.linea || a.id - b.id)) {
    const grupo = grupos.get(propuesta.seccion);
    if (grupo) {
      grupo.push(propuesta);
    } else {
      grupos.set(propuesta.seccion, [propuesta]);
    }
  }
  return [...grupos].map(([seccion, lista]) => ({ seccion, propuestas: lista }));
}

/** Para leerla sin verla (la etiqueta de su casilla): qué hace, dónde y con qué texto */
export function describirPropuesta(propuesta: PropuestaPerfil): string {
  const donde = `en «${propuesta.seccion}»`;
  switch (propuesta.tipo) {
    case 'Anadir':
      return `Añadir ${donde} detrás de «${propuesta.antes}»: «${propuesta.despues}»`;
    case 'Quitar':
      return `Quitar ${donde}: «${propuesta.antes}»`;
    default:
      return `Cambiar ${donde} «${propuesta.antes}» por «${propuesta.despues}»`;
  }
}
