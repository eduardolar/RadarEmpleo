// Tipos del contrato de la guía de entrevista (RadarEmpleo.Services/Contratos/Entrevistas.cs).
// Los enums viajan como texto y las fechas como cadenas ISO en UTC (terminan en «Z»).

/** De qué dato tuyo sale una cita */
export type FuenteApoyo = 'Cv' | 'Perfil' | 'Carta';

/** Condiciones: salario, disponibilidad, incorporación y modalidad */
export type TemaPreguntaEntrevista =
  | 'Trayectoria'
  | 'Proyecto'
  | 'Motivacion'
  | 'Equipo'
  | 'Fortalezas'
  | 'Errores'
  | 'Condiciones'
  | 'Ingles';

/** PreparalaTu: sin respuesta, porque no se apoya en tus datos («Prepárala tú») */
export type EstadoRespuestaGuia = 'Lista' | 'PreparalaTu';

/** Un trozo de tu CV, tu perfil o tu carta, letra a letra, en el que se apoya una respuesta */
export interface ApoyoGuia {
  fuente: FuenteApoyo;
  cita: string;
}

/** La presentación de un minuto */
export interface PresentacionGuia {
  estado: EstadoRespuestaGuia;
  /** null si la preparas tú */
  texto: string | null;
  apoyos: ApoyoGuia[];
  /** Por qué la preparas tú (texto de la app); null si está lista */
  motivo: string | null;
}

/** Una pregunta probable con su respuesta, si la hay */
export interface PreguntaGuia {
  pregunta: string;
  tema: TemaPreguntaEntrevista;
  estado: EstadoRespuestaGuia;
  /** null si la preparas tú */
  respuesta: string | null;
  apoyos: ApoyoGuia[];
  /** Por qué la preparas tú (texto de la app); null si está lista */
  motivo: string | null;
}

/** Un requisito de la oferta que no tienes y cómo contarlo */
export interface HuecoGuia {
  requisito: string;
  /** La frase de la oferta que lo pide; null si no está en ella */
  citaOferta: string | null;
  estado: EstadoRespuestaGuia;
  /** El puente desde lo que sí tienes; null si lo preparas tú */
  respuesta: string | null;
  apoyos: ApoyoGuia[];
  motivo: string | null;
}

/** Una pregunta técnica para practicar, con su respuesta modelo */
export interface TecnicaGuia {
  tema: string;
  pregunta: string;
  respuesta: string;
}

/** Un ejercicio opcional con su pista */
export interface EjercicioGuia {
  enunciado: string;
  pista: string;
}

/** La guía ya comprobada por la app */
export interface GuiaEntrevista {
  presentacion: PresentacionGuia;
  preguntas: PreguntaGuia[];
  huecos: HuecoGuia[];
  tecnicas: TecnicaGuia[];
  ejercicios: EjercicioGuia[];
  paraElEntrevistador: string[];
  /** Claude tuvo el texto de la oferta; si no, las técnicas salen del puesto y del análisis */
  ofertaLeida: boolean;
  /** Claude tuvo el CV que mandaste; si no, las respuestas salen solo de tu perfil */
  conCv: boolean;
  hashCv: string | null;
  hashPerfil: string | null;
}

/** Los archivos de la guía, con rutas dentro de Curriculum y con «/» */
export interface ArchivosGuia {
  rutaMarkdown: string;
  /** null si no se pudo hacer el PDF: «Guardar otra vez» lo repite sin Claude */
  rutaPdf: string | null;
  /** El documento «Guía de entrevista» de la ficha; null sin PDF */
  documentoId: number | null;
}

/** Respuesta de GET /api/candidaturas/{id}/guia-entrevista (204 si no hay guía) */
export interface GuiaEntrevistaVista {
  ejecucionId: number;
  candidaturaId: number;
  /** Cuándo se preparó */
  fecha: string;
  guia: GuiaEntrevista;
  /** null si no se pudo guardar en tu carpeta */
  archivo: ArchivosGuia | null;
  /** Frases para enseñar («Sin el texto de la oferta…») */
  avisos: string[];
}
