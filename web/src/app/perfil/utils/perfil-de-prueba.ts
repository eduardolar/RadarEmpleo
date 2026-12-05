import { Perfil } from '../interfaces/perfil.interface';

// Solo para los tests: la respuesta de GET /api/perfil, por defecto leída desde el móvil (sin editar)

export function crearPerfil(cambios: Partial<Perfil> = {}): Perfil {
  return {
    titulo: 'Perfil de ejemplo',
    fechaModificacion: '2026-11-06T10:00:00Z',
    introduccion: null,
    secciones: [{ titulo: 'Filtros de búsqueda', markdown: '- Remoto' }],
    hash: 'hash-1',
    editable: false,
    demasiadoLargo: false,
    noGuardable: null,
    motivoNoEditable: null,
    respuestasHabituales: { indice: null, respuestas: [], motivoSoloTexto: null },
    ...cambios,
  };
}
