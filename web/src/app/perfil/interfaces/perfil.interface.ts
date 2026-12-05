// Tipos del contrato de /api/perfil (RadarEmpleo.Services/Contratos/Perfil.cs).
// Las fechas viajan como cadenas ISO en UTC (terminan en «Z»).

/** Una sección «## » de perfil-busqueda.md, con su Markdown sin el título */
export interface SeccionPerfil {
  titulo: string;
  markdown: string;
}

/** El perfil de búsqueda partido en secciones. Desde el PC se puede cambiar el cuerpo de cada sección */
export interface Perfil {
  titulo: string;
  /** Última vez que se cambió el archivo */
  fechaModificacion: string;
  /** Lo que va entre el título y la primera sección, o null */
  introduccion: string | null;
  secciones: SeccionPerfil[];
  /** Huella del archivo leído: hay que devolverla al guardar una sección */
  hash: string;
  /** Si desde aquí se puede guardar (desde el PC y con la edición activada; desde el móvil, no) */
  editable: boolean;
  /** Si el archivo ya pasa de lo que la app puede guardar (60.000 caracteres) */
  demasiadoLargo: boolean;
  /** Por qué no se podrá guardar aunque sea editable (no es UTF-8, demasiado largo...), o null */
  noGuardable: string | null;
  /** Por qué no se puede editar desde aquí (el móvil, la configuración, el archivo), para enseñarlo tal cual, o null */
  motivoNoEditable: string | null;
  /** La sección «Respuestas habituales de formularios» ya leída (vacía si no existe) */
  respuestasHabituales: RespuestasHabituales;
  /** Solo al guardar: algo que hay que decir aunque se haya guardado */
  aviso?: string | null;
}

/** Una respuesta habitual de formulario: «- **Pregunta**: respuesta» en el perfil */
export interface RespuestaHabitual {
  pregunta: string;
  respuesta: string;
}

/** La sección «Respuestas habituales de formularios» del perfil */
export interface RespuestasHabituales {
  /** Su posición en `secciones`, o null si el perfil aún no la tiene */
  indice: number | null;
  respuestas: RespuestaHabitual[];
  /** Si tiene líneas que no son respuestas: se edita como texto (como lista se perderían), o null */
  motivoSoloTexto: string | null;
}

/** Cuerpo de PUT /api/perfil/secciones/{indice} */
export interface GuardarSeccionPerfil {
  /** El hash del perfil que se editó: si el archivo ya es otro, la API da 409 */
  hash: string;
  /** El título de la sección, para comprobar que el índice sigue siendo el suyo */
  titulo: string;
  markdown: string;
}

/** Lo que se está escribiendo en una sección del perfil, para no perderlo si el editor desaparece */
export interface BorradorSeccion {
  /** El editor que lo escribe: al cerrarse solo descarta el suyo */
  editor: number;
  /** Dónde estaba la sección la última vez que se vio */
  indice: number;
  titulo: string;
  /** El cuerpo de la sección cuando se empezó a editar */
  original: string;
  markdown: string;
}

/** La lista de respuestas habituales sin guardar, para no perderla si el editor desaparece */
export interface BorradorRespuestas {
  /** Las respuestas leídas cuando se empezó a cambiar la lista */
  base: RespuestaHabitual[];
  lista: RespuestaHabitual[];
}

/** La extensión «codigo» de los 409 al guardar una sección */
export const CODIGOS_PERFIL = {
  /** El archivo ya no es el que se leyó: hay que volver a leerlo */
  cambiado: 'PerfilCambiado',
  /** Claude (o /empleo) está trabajando con el perfil: se puede volver a probar luego */
  ocupado: 'PerfilOcupado',
  /** No se ha guardado por el archivo o por lo escrito: se conserva lo escrito */
  noGuardable: 'PerfilNoGuardable',
  /** Sí se ha guardado, pero no se ha podido volver a leer para comprobarlo */
  guardadoSinComprobar: 'GuardadoSinComprobar',
} as const;
