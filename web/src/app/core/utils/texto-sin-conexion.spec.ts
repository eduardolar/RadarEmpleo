import { textoSinConexion } from './texto-sin-conexion';

describe('textoSinConexion', () => {
  const ahora = new Date('2026-12-04T17:30:00Z');

  it('sin copia guardada, en el PC dice lo de siempre y en el móvil que el PC no responde', () => {
    expect(textoSinConexion(false, null, ahora)).toBe('No se puede conectar con RadarEmpleo');
    expect(textoSinConexion(true, null, ahora)).toBe('El PC no responde');
  });

  it('con copia de hoy, la hora de Madrid', () => {
    const copia = new Date('2026-12-04T09:05:00Z');

    expect(textoSinConexion(true, copia, ahora)).toBe(
      'El PC no responde. Lo que ves es de las 10:05.',
    );
  });

  it('con copia de otro día, también el día (de Madrid, no del navegador)', () => {
    // 23:30 UTC del día 2 ya es el día 3 en Madrid
    const copia = new Date('2026-12-02T23:30:00Z');

    expect(textoSinConexion(false, copia, ahora)).toBe(
      'No se puede conectar con RadarEmpleo. Lo que ves es del jue 3 dic a las 00:30.',
    );
  });
});
