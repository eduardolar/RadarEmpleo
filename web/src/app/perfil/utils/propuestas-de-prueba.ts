import { PropuestaPerfil, PropuestasPerfil } from '../interfaces/propuestas-perfil.interface';

// Solo para los tests: una tanda de propuestas sin guardar, que se puede guardar

export function crearPropuesta(cambios: Partial<PropuestaPerfil> = {}): PropuestaPerfil {
  return {
    id: 1,
    tipo: 'Cambiar',
    linea: 4,
    seccion: 'Filtros de búsqueda',
    antes: '- Remoto',
    despues: '- Remoto o híbrido en Madrid',
    porque: 'Varias ofertas descartadas eran híbridas en Madrid.',
    ...cambios,
  };
}

export function crearPropuestas(cambios: Partial<PropuestasPerfil> = {}): PropuestasPerfil {
  return {
    ejecucionId: 7,
    fecha: '2026-12-04T10:00:00Z',
    hashPerfil: 'hash-1',
    propuestas: [crearPropuesta()],
    descartadas: [],
    aplicadas: [],
    fechaAplicadas: null,
    perfilCambiado: false,
    aplicables: true,
    motivoNoAplicables: null,
    ...cambios,
  };
}
