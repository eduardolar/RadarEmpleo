import { OpcionesPreparacion, Preparacion } from '../interfaces/preparacion.interface';

// Solo para los tests: datos inventados que cada prueba completa con lo que le importa

const ESTADOS_ACTIVOS = new Set(['EnCola', 'Redactando', 'Revisando', 'Corrigiendo']);

/**
 * Una preparación en cola de la candidatura 12. Si no se dicen, `activa` y los `puede…` salen del
 * estado, como en la API
 */
export function crearPreparacion(cambios: Partial<Preparacion> = {}): Preparacion {
  const estado = cambios.estado ?? 'EnCola';
  const activa = ESTADOS_ACTIVOS.has(estado);
  const fallosDeReglas = cambios.fallosDeReglas ?? false;
  return {
    id: 1,
    candidaturaId: 12,
    estado,
    activa,
    paso: 0,
    vuelta: 0,
    vueltasMaximas: 2,
    cvPartidaRuta: 'Candidaturas/Semana 2026-11-23 (23-29 nov)/CV_Ejemplo_Persona_NET_Acme.docx',
    stack: 'NET',
    conCarta: true,
    carpetaSemana: 'Semana 2026-11-30 (30 nov - 6 dic)',
    veredicto: null,
    aceptadaPorEduardo: false,
    fallos: [],
    fallosDeReglas,
    sugerencias: [],
    revisarAMano: [],
    cambios: [],
    puentes: [],
    dudas: [],
    documentos: [],
    costeUsd: 0,
    error: null,
    estadoAlFallar: null,
    fechaAlta: '2026-12-01T10:00:00Z',
    inicio: null,
    fechaEstado: '2026-12-01T10:00:00Z',
    fin: null,
    puedeCancelar: activa,
    puedeReintentar: estado === 'Error' || estado === 'ConFallos',
    puedeUsarIgualmente: estado === 'ConFallos' && !fallosDeReglas,
    // Solo si la prueba lo pide: depende de más que el estado (ser la última, no tener envío…)
    puedeVolverARevisar: false,
    revisandoOtraVez: false,
    avisoRevision: null,
    revisionCancelada: false,
    ...cambios,
  };
}

/** Con análisis, un CV sugerido y nada en marcha */
export function crearOpciones(cambios: Partial<OpcionesPreparacion> = {}): OpcionesPreparacion {
  const ruta = 'Candidaturas/Semana 2026-11-23 (23-29 nov)/CV_Ejemplo_Persona_NET_Acme.docx';
  return {
    puedePreparar: true,
    motivo: null,
    cvsPartida: [
      {
        rutaRelativa: ruta,
        nombreArchivo: 'CV_Ejemplo_Persona_NET_Acme.docx',
        carpeta: 'Candidaturas/Semana 2026-11-23 (23-29 nov)',
        fechaModificacion: '2026-11-24T09:00:00Z',
        tieneCarta: true,
      },
    ],
    rutaCvSugerida: ruta,
    stackSugerido: 'NET',
    conCartaSugerida: true,
    encajeAnalizado: true,
    preparacionActivaId: null,
    nombresPrevistos: {
      carpetaSemana: 'Semana 2026-11-30 (30 nov - 6 dic)',
      cv: 'CV_Ejemplo_Persona_NET_Acme',
      carta: 'Carta_Presentacion_Ejemplo_Persona_Acme',
    },
    ...cambios,
  };
}
