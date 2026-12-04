import { agruparPorSeccion, describirPropuesta } from './agrupar-propuestas';
import { crearPropuesta } from './propuestas-de-prueba';

describe('agruparPorSeccion', () => {
  it('agrupa por sección en el orden del perfil y, dentro, de arriba abajo', () => {
    const grupos = agruparPorSeccion([
      crearPropuesta({ id: 1, linea: 20, seccion: 'Experiencia' }),
      crearPropuesta({ id: 2, linea: 9, seccion: 'Filtros' }),
      crearPropuesta({ id: 3, linea: 4, seccion: 'Filtros' }),
    ]);

    expect(grupos.map((g) => [g.seccion, g.propuestas.map((p) => p.id)])).toEqual([
      ['Filtros', [3, 2]],
      ['Experiencia', [1]],
    ]);
  });

  it('sin propuestas no hay grupos', () => {
    expect(agruparPorSeccion([])).toEqual([]);
  });
});

describe('describirPropuesta', () => {
  it('dice qué hace, en qué sección y con qué texto', () => {
    expect(describirPropuesta(crearPropuesta({ tipo: 'Anadir', despues: '- Go' }))).toBe(
      'Añadir en «Filtros de búsqueda» detrás de «- Remoto»: «- Go»',
    );
    expect(describirPropuesta(crearPropuesta({ tipo: 'Quitar', despues: '' }))).toBe(
      'Quitar en «Filtros de búsqueda»: «- Remoto»',
    );
    expect(describirPropuesta(crearPropuesta())).toBe(
      'Cambiar en «Filtros de búsqueda» «- Remoto» por «- Remoto o híbrido en Madrid»',
    );
  });
});
