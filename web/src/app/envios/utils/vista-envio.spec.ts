import { crearEnvio } from './envio-de-prueba';
import { correoEnMarcha, envioQueSeVe, vistaEnvio } from './vista-envio';

describe('vista-envio', () => {
  it('sin correo, ofrece uno en Preparada con la preparación Lista o, fuera del PC, solo en Preparada', () => {
    expect(vistaEnvio(null, 'Preparada', true, true)).toBe('nuevo');
    expect(vistaEnvio(null, 'Preparada', false, true)).toBeNull();
    expect(vistaEnvio(null, 'Preparada', false, false)).toBe('nuevo');
    expect(vistaEnvio(null, 'Detectada', true, true)).toBeNull();
    expect(vistaEnvio(null, 'Enviada', false, false)).toBeNull();
  });

  it('con correo, la vista sale de su estado; un borrador con error es un rechazo', () => {
    expect(vistaEnvio(crearEnvio(), 'Preparada', true, true)).toBe('borrador');
    expect(vistaEnvio(crearEnvio({ error: 'No.' }), 'Preparada', true, true)).toBe('rechazado');
    expect(vistaEnvio(crearEnvio({ estado: 'SinConfirmar' }), 'Enviada', false, true)).toBe(
      'sin-confirmar',
    );
    expect(vistaEnvio(crearEnvio({ estado: 'Rellenando' }), 'Preparada', true, true)).toBe('otro');
    expect(vistaEnvio(crearEnvio({ estado: 'LoTerminasTu' }), 'Preparada', true, true)).toBe(
      'hoja',
    );
  });

  it('un descartado no se ve; borrador, enviando y sin confirmar están en marcha', () => {
    expect(envioQueSeVe(crearEnvio({ estado: 'Cancelada' }))).toBeNull();
    expect(envioQueSeVe(null)).toBeNull();
    expect(correoEnMarcha(crearEnvio())).toBe(true);
    expect(correoEnMarcha(crearEnvio({ estado: 'Enviando' }))).toBe(true);
    expect(correoEnMarcha(crearEnvio({ estado: 'SinConfirmar' }))).toBe(true);
    expect(correoEnMarcha(crearEnvio({ estado: 'Enviada' }))).toBe(false);
    expect(correoEnMarcha(crearEnvio({ estado: 'Fallido' }))).toBe(false);
    expect(correoEnMarcha(null)).toBe(false);
  });
});
