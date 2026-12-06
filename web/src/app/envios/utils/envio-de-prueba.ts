import { AdjuntoEnvio, Envio } from '../interfaces/envio.interface';

// Solo para los tests: datos inventados que cada prueba completa con lo que le importa

export function crearAdjunto(cambios: Partial<AdjuntoEnvio> = {}): AdjuntoEnvio {
  return {
    documentoId: 31,
    tipo: 'Cv',
    nombre: 'CV_Ejemplo_Persona_NET_Acme.pdf',
    bytes: 182_000,
    ...cambios,
  };
}

const CV = crearAdjunto();
const CARTA = crearAdjunto({
  documentoId: 32,
  tipo: 'Carta',
  nombre: 'Carta_Presentacion_Ejemplo_Persona_Acme.pdf',
  bytes: 64_000,
});

/**
 * Un borrador de correo (EsperaTuOk) de la candidatura 12, hecho desde el PC. Si no se dicen, los
 * `puede…` salen del estado, como en la API
 */
export function crearEnvio(cambios: Partial<Envio> = {}): Envio {
  const estado = cambios.estado ?? 'EsperaTuOk';
  const borrador = estado === 'EsperaTuOk';
  return {
    id: 5,
    candidaturaId: 12,
    preparacionId: 1,
    canal: 'Correo',
    modo: 'Manual',
    estado,
    para: 'rrhh@acme.example',
    asunto: 'Candidatura: Desarrollador .NET',
    cuerpo: 'Hola:\n\nOs adjunto mi CV para la oferta de Desarrollador .NET.\n\nUn saludo.',
    adjuntos: [CV, CARTA],
    adjuntosDisponibles: [CV, CARTA],
    hashResumen: 'a'.repeat(64),
    avisos: [],
    error: null,
    cuentaRemitente: 'persona.ejemplo@hotmail.example',
    fechaAlta: '2026-12-04T10:00:00Z',
    fechaEstado: '2026-12-04T10:00:00Z',
    confirmadoEn: null,
    fechaEnvio: null,
    textoConfirmacion: null,
    puedeEditar: borrador,
    puedeConfirmar: borrador,
    puedeCancelar: borrador || estado === 'LoTerminasTu',
    puedeMarcarEnviada: estado === 'SinConfirmar',
    puedeDecirQueLaEnviaste: estado === 'LoTerminasTu',
    ...cambios,
  };
}
