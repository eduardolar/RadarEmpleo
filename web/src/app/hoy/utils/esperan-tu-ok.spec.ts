import { textoEsperaTuOk } from './esperan-tu-ok';

describe('textoEsperaTuOk', () => {
  it('dice en pocas palabras lo que falta en cada estado', () => {
    expect(textoEsperaTuOk({ estado: 'EsperaTuOk', canal: 'Correo' })).toBe('Correo sin enviar');
    expect(textoEsperaTuOk({ estado: 'LoTerminasTu', canal: 'LinkedIn' })).toBe(
      'Envíala por LinkedIn',
    );
    expect(textoEsperaTuOk({ estado: 'LoTerminasTu', canal: 'WebEmpresa' })).toBe(
      'Envíala por la web de la empresa',
    );
    expect(textoEsperaTuOk({ estado: 'NecesitaTuAyuda', canal: 'InfoJobs' })).toBe(
      'Necesita tu ayuda',
    );
    expect(textoEsperaTuOk({ estado: 'SinConfirmar', canal: 'Correo' })).toBe('¿Salió el correo?');
  });

  it('fuera del correo no habla de correos', () => {
    expect(textoEsperaTuOk({ estado: 'EsperaTuOk', canal: 'InfoJobs' })).toBe(
      'Sin enviar por InfoJobs',
    );
    expect(textoEsperaTuOk({ estado: 'SinConfirmar', canal: 'LinkedIn' })).toBe(
      '¿Salió la solicitud?',
    );
  });
});
