import {
  crearCaducado,
  crearConectado,
  crearConError,
  crearEstadoCorreo,
} from './estado-correo-de-prueba';
import { cuentaAtras, describirCorreo, direccionVisible, urlMicrosoft } from './textos-correo';

describe('textos del correo', () => {
  it('conectado: de qué cuenta saldrán y cómo se firman', () => {
    expect(describirCorreo(crearConectado()).explicacion).toBe(
      'Las candidaturas saldrán de persona.ejemplo@hotmail.example, firmadas como Persona Ejemplo.',
    );
    expect(describirCorreo(crearConectado({ nombre: null })).explicacion).toBe(
      'Las candidaturas saldrán de persona.ejemplo@hotmail.example.',
    );
  });

  it('caducado: hay que volver a iniciar sesión con la cuenta, o el motivo de la API', () => {
    expect(describirCorreo(crearCaducado())).toEqual({
      etiqueta: 'Hay que volver a conectar',
      explicacion: 'Microsoft pide iniciar sesión otra vez con persona.ejemplo@hotmail.example.',
    });
    expect(describirCorreo(crearCaducado({ motivo: 'Motivo.' })).explicacion).toBe('Motivo.');
  });

  it('con error: el motivo de la API o uno general', () => {
    expect(describirCorreo(crearConError())).toEqual({
      etiqueta: 'No se ha podido conectar',
      explicacion: 'El código caducó sin que se escribiera.',
    });
    expect(describirCorreo(crearConError({ motivo: null })).explicacion).toBe(
      'Microsoft no ha aceptado la conexión.',
    );
  });

  it('conectando sin código (desde el móvil): dice que el código se ve en el PC', () => {
    expect(describirCorreo(crearEstadoCorreo({ estado: 'Conectando' }))).toEqual({
      etiqueta: 'Conectando el correo',
      explicacion: 'El código para conectar el correo se ve en el PC: abre RadarEmpleo allí.',
    });
  });

  it('sin configurar lo explica sin jerga', () => {
    const { explicacion } = describirCorreo(crearEstadoCorreo({ estado: 'SinConfigurar' }));
    expect(explicacion).toContain('Falta registrar RadarEmpleo en Microsoft');
    expect(explicacion).not.toMatch(/ClientId|Entra|Graph/);
  });

  it('cuenta atrás en minutos y segundos; por debajo del minuto, solo segundos; nunca negativa', () => {
    expect(cuentaAtras(14 * 60_000 + 37_000)).toBe('14 min 37 s');
    expect(cuentaAtras(15 * 60_000)).toBe('15 min');
    expect(cuentaAtras(45_000)).toBe('45 s');
    expect(cuentaAtras(-3000)).toBe('0 s');
  });

  it('solo da por buena una dirección https de Microsoft', () => {
    expect(urlMicrosoft('https://microsoft.com/link')).toBe('https://microsoft.com/link');
    expect(urlMicrosoft('https://login.live.com/oauth20_remoteconnect.srf')).not.toBeNull();
    expect(urlMicrosoft('https://evil.example/link')).toBeNull();
    expect(urlMicrosoft('javascript:alert(1)')).toBeNull();
    expect(urlMicrosoft('http://microsoft.com/link')).toBeNull();
    expect(urlMicrosoft('https://microsoft.com.evil.example/link')).toBeNull();
    expect(urlMicrosoft('https://alguien@microsoft.com/link')).toBeNull();
    expect(urlMicrosoft('https://:clave@microsoft.com/link')).toBeNull();
    expect(urlMicrosoft('https://alguien:clave@microsoft.com/link')).toBeNull();
    expect(urlMicrosoft('https://login.live.com.evil.example/link')).toBeNull();
    // El navegador normaliza mayúsculas y el punto final: no cuela un host distinto
    expect(urlMicrosoft('HTTPS://MICROSOFT.COM/link')).toBe('https://microsoft.com/link');
    expect(urlMicrosoft('https://microsoft.com./link')).toBeNull();
    expect(urlMicrosoft('no es una dirección')).toBeNull();
    expect(urlMicrosoft(null)).toBeNull();
  });

  it('la dirección para los textos, sin el protocolo ni la barra final', () => {
    expect(direccionVisible('https://microsoft.com/link/')).toBe('microsoft.com/link');
  });
});
