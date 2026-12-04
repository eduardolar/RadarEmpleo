import { FormControl } from '@angular/forms';
import { NombresPrevistos } from '../interfaces/preparacion.interface';
import {
  limpiarStack,
  nombresElegidos,
  stackValido,
  TEXTO_STACK_INVALIDO,
} from './nombres-preparacion';

const PREVISTOS: NombresPrevistos = {
  carpetaSemana: 'Semana 2026-11-30 (30 nov - 6 dic)',
  cv: 'CV_Ejemplo_Persona_NET_Acme',
  carta: 'Carta_Presentacion_Ejemplo_Persona_Acme',
};

describe('stackValido', () => {
  const error = (valor: string) => stackValido(new FormControl(valor));

  it.each(['NET', 'Angular', 'Net8', 'A', 'x'.repeat(20), ' NET '])('acepta «%s»', (valor) => {
    expect(error(valor)).toBeNull();
  });

  it.each(['.NET', 'Angular 20', 'C#', 'Ñu', 'x'.repeat(21)])(
    'rechaza «%s» con su mensaje',
    (valor) => {
      expect(error(valor)).toEqual({ stack: TEXTO_STACK_INVALIDO });
    },
  );

  it('vacío lo deja a obligatorio', () => {
    expect(error('')).toBeNull();
    expect(error('  ')).toBeNull();
  });
});

describe('limpiarStack', () => {
  it.each([
    ['.NET', 'NET'],
    ['Spring Boot', 'SpringBoot'],
    [' Node.js ', 'Nodejs'],
    ['Angular', 'Angular'],
  ])('«%s» → «%s»', (valor, limpio) => {
    expect(limpiarStack(valor)).toBe(limpio);
  });
});

describe('nombresElegidos', () => {
  it('con lo sugerido deja los nombres de la API', () => {
    expect(nombresElegidos(PREVISTOS, 'NET', 'NET', true)).toEqual({
      cv: 'CV_Ejemplo_Persona_NET_Acme',
      carta: 'Carta_Presentacion_Ejemplo_Persona_Acme',
    });
  });

  it('cambia el stack del CV, aunque la persona lleve el mismo texto', () => {
    const previstos = { ...PREVISTOS, cv: 'CV_NET_Persona_NET_Acme' };

    expect(nombresElegidos(previstos, 'NET', 'Angular', true).cv).toBe(
      'CV_NET_Persona_Angular_Acme',
    );
  });

  it('con un stack que no vale no da el nombre del CV como definitivo', () => {
    expect(nombresElegidos(PREVISTOS, 'NET', 'C#', true).cv).toBeNull();
  });

  it('sin stack sugerido no sabe dónde va: no da el nombre del CV', () => {
    expect(nombresElegidos(PREVISTOS, null, 'Angular', true).cv).toBeNull();
  });

  it('sin carta no la nombra', () => {
    expect(nombresElegidos(PREVISTOS, 'NET', 'NET', false).carta).toBeNull();
  });

  it('con carta sin nombre sugerido la nombra con la persona y la empresa del CV', () => {
    const previstos = { ...PREVISTOS, carta: null };

    expect(nombresElegidos(previstos, 'NET', 'NET', true).carta).toBe(
      'Carta_Presentacion_Ejemplo_Persona_Acme',
    );
  });

  it('si el nombre del CV no tiene la forma esperada, no se inventa la carta', () => {
    const previstos = { ...PREVISTOS, cv: 'Curriculum', carta: null };

    expect(nombresElegidos(previstos, 'NET', 'Angular', true)).toEqual({ cv: null, carta: null });
    expect(nombresElegidos(previstos, 'NET', 'NET', true)).toEqual({
      cv: 'Curriculum',
      carta: null,
    });
  });
});
