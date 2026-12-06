import { DispositivoMovil } from '../interfaces/movil.interface';
import { diasSinUso, textoUltimoUso } from './textos-movil';

function dispositivo(cambios: Partial<DispositivoMovil> = {}): DispositivoMovil {
  return {
    id: 1,
    nombre: 'Móvil de prueba',
    fechaAlta: '2026-09-01T08:00:00Z',
    ultimoUso: null,
    ...cambios,
  };
}

describe('textos del móvil', () => {
  it('el último uso, en hora de Madrid, o que aún no se ha usado', () => {
    expect(textoUltimoUso(dispositivo({ ultimoUso: '2026-12-03T09:05:00Z' }))).toBe(
      'Último uso: 3 dic 2026, 10:05',
    );
    expect(textoUltimoUso(dispositivo())).toBe('Sin usar todavía');
  });

  it('avisa a partir de 60 días sin usarse, o sin usar desde que se vinculó', () => {
    const ahora = new Date('2026-12-06T10:00:00Z');

    expect(diasSinUso(dispositivo({ ultimoUso: '2026-10-07T10:00:00Z' }), ahora)).toBe(60);
    expect(diasSinUso(dispositivo({ ultimoUso: '2026-10-08T10:00:00Z' }), ahora)).toBeNull();
    expect(diasSinUso(dispositivo(), ahora)).toBe(96);
    expect(diasSinUso(dispositivo({ fechaAlta: '2026-12-01T10:00:00Z' }), ahora)).toBeNull();
  });
});
