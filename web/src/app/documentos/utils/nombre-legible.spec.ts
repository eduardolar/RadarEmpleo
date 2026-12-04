import { carpetaLegible, nombreLegible } from './nombre-legible';

describe('nombreLegible', () => {
  it.each([
    ['CV_Ejemplo_Persona_NET_MarcoTalento.pdf', 'CV · NET · MarcoTalento'],
    [
      'CV_Ejemplo_Persona_Java_Angular_ClubIbericoLibro.docx',
      'CV · Java · Angular · ClubIbericoLibro',
    ],
    ['Carta_Presentacion_Ejemplo_Persona_ABM.pdf', 'Carta · ABM'],
    ['Carta_Motivacion_Ejemplo_Persona_nomadix.pdf', 'Carta de motivación · nomadix'],
    ['Dosier_Competencias_NovaIT_Ejemplo_Persona.pdf', 'Dosier · Competencias · NovaIT'],
    // El de la raíz de Curriculum, que no es para ninguna oferta
    ['CV_Ejemplo_Persona.pdf', 'CV general'],
    ['CV_Ejemplo_Persona.docx', 'CV general'],
    ['Carta_Presentacion_Ejemplo_Persona.pdf', 'Carta general'],
    ['CV_Ejemplo_Persona_BASE.docx', 'CV · BASE'],
    ['CV Eduardo 2025.pdf', 'CV Eduardo 2025'],
    ['CV_Otra_Persona_NET_EmpresaEjemplo.pdf', 'CV · Otra · Persona · NET · EmpresaEjemplo'],
  ])('%s → %s', (archivo, esperado) => {
    expect(nombreLegible(archivo, 'Ejemplo_Persona')).toBe(esperado);
  });

  it('sin la persona configurada no quita nada', () => {
    expect(nombreLegible('CV_Ejemplo_Persona_NET_EmpresaEjemplo.pdf', null)).toBe(
      'CV · Ejemplo · Persona · NET · EmpresaEjemplo',
    );
  });

  it('la persona solo se quita como palabras enteras', () => {
    expect(nombreLegible('CV_Ana_NET_Analytics.pdf', 'Ana')).toBe('CV · NET · Analytics');
    expect(nombreLegible('Dosier_Analytics_ana.pdf', 'Ana')).toBe('Dosier · Analytics');
  });

  it('la persona se busca tal cual, no como expresión regular', () => {
    expect(nombreLegible('CV_a.b_NET.pdf', 'a.b')).toBe('CV · NET');
    expect(nombreLegible('CV_axb_NET.pdf', 'a.b')).toBe('CV · axb · NET');
  });

  it('si no queda nada, devuelve el nombre tal cual', () => {
    expect(nombreLegible('_.pdf')).toBe('_.pdf');
  });
});

describe('carpetaLegible', () => {
  it.each([
    ['Candidaturas/Semana 2026-08-31 (31 ago - 6 sep)', '31 ago - 6 sep'],
    ['Candidaturas/Semana 2026-11-02 (2 - 8 nov)', '2 - 8 nov'],
    ['Archivo/_estilo_antiguo', 'Archivo · estilo antiguo'],
    ['Archivo/Antiguos', 'Archivo · Antiguos'],
    ['Archivo', 'Archivo'],
    ['', 'Carpeta Curriculum'],
    ['Candidaturas/Otra', 'Otra'],
  ])('%s → %s', (carpeta, esperado) => {
    expect(carpetaLegible(carpeta)).toBe(esperado);
  });
});
