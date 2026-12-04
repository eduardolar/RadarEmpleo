import { crearConectado, crearEstadoCorreo } from './estado-correo-de-prueba';
import { cuentaAtras, describirCorreo, direccionVisible } from './textos-correo';

describe('textos del correo', () => {
  it('conectado: con nombre y cuenta, o solo la cuenta', () => {
    expect(describirCorreo(crearConectado()).explicacion).toBe(
      'Como Persona Ejemplo (persona.ejemplo@hotmail.com).',
    );
    expect(describirCorreo(crearConectado({ nombre: null })).explicacion).toBe(
      'Como persona.ejemplo@hotmail.com.',
    );
  });

  it('caducado o con error: el motivo de la API o uno general', () => {
    expect(
      describirCorreo(crearEstadoCorreo({ estado: 'Error', motivo: 'Microsoft no responde.' })),
    ).toEqual({ etiqueta: 'No se ha podido conectar', explicacion: 'Microsoft no responde.' });
    expect(describirCorreo(crearEstadoCorreo({ estado: 'Caducado' })).explicacion).toBe(
      'Pasó el tiempo sin escribir el código en Microsoft.',
    );
  });

  it('sin configurar lo explica sin jerga', () => {
    const { explicacion } = describirCorreo(crearEstadoCorreo({ estado: 'SinConfigurar' }));
    expect(explicacion).toContain('Falta registrar RadarEmpleo en Microsoft');
    expect(explicacion).not.toMatch(/ClientId|Entra|Graph/);
  });

  it('cuenta atrás en minutos y segundos, sin bajar de cero', () => {
    expect(cuentaAtras(14 * 60_000 + 5_000)).toBe('14:05');
    expect(cuentaAtras(500)).toBe('0:01');
    expect(cuentaAtras(-3000)).toBe('0:00');
  });

  it('la dirección del enlace sin el protocolo ni la barra final', () => {
    expect(direccionVisible('https://microsoft.com/link/')).toBe('microsoft.com/link');
  });
});
