import { cuentaAtras } from './cuenta-atras';

describe('cuentaAtras', () => {
  it('cuenta atrás en minutos y segundos; por debajo del minuto, solo segundos; nunca negativa', () => {
    expect(cuentaAtras(14 * 60_000 + 37_000)).toBe('14 min 37 s');
    expect(cuentaAtras(15 * 60_000)).toBe('15 min');
    expect(cuentaAtras(45_000)).toBe('45 s');
    expect(cuentaAtras(-3000)).toBe('0 s');
  });
});
