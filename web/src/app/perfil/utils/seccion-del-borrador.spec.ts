import { borradorConCambios, seccionDelBorrador } from './seccion-del-borrador';

describe('seccionDelBorrador', () => {
  const SECCIONES = [
    { titulo: 'Notas', markdown: '- Uno' },
    { titulo: 'Filtros', markdown: '- Remoto' },
    { titulo: 'Notas', markdown: '- Dos' },
  ];

  it('con el título único, esa sección aunque su texto haya cambiado', () => {
    expect(seccionDelBorrador(SECCIONES, { titulo: 'Filtros', markdown: '- Otro' })).toBe(1);
  });

  it('con el título repetido, la única que sigue con el texto del principio', () => {
    expect(seccionDelBorrador(SECCIONES, { titulo: 'Notas', markdown: '- Dos' })).toBe(2);
  });

  it('si no se puede saber cuál es, o no está, ninguna', () => {
    expect(seccionDelBorrador(SECCIONES, { titulo: 'Notas', markdown: '- Tres' })).toBeNull();
    expect(
      seccionDelBorrador([...SECCIONES, { titulo: 'Notas', markdown: '- Dos' }], {
        titulo: 'Notas',
        markdown: '- Dos',
      }),
    ).toBeNull();
    expect(seccionDelBorrador(SECCIONES, { titulo: 'Otra', markdown: '' })).toBeNull();
  });
});

describe('borradorConCambios', () => {
  it('solo si el texto no es el del principio', () => {
    const borrador = { editor: 1, indice: 0, titulo: 'A', original: 'a', markdown: 'a' };
    expect(borradorConCambios(null)).toBe(false);
    expect(borradorConCambios(borrador)).toBe(false);
    expect(borradorConCambios({ ...borrador, markdown: 'b' })).toBe(true);
  });
});
