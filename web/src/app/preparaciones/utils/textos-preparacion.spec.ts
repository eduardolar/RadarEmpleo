import { NBSP } from '../../agentes/utils/textos-ejecucion';
import {
  AvisoAMano,
  EstadoPreparacion,
  FalloPreparacion,
  Preparacion,
} from '../interfaces/preparacion.interface';
import { crearDocumento } from '../../documentos/utils/documento-de-prueba';
import { crearPreparacion } from './preparacion-de-prueba';
import {
  documentosDe,
  errorCorregidoSeExplicaSolo,
  ETIQUETA_ESTADO_PREPARACION,
  relojPreparacion,
  textoAvisoTerminada,
  textoAvisoRevision,
  textoErrorPreparacion,
  textoErrorVolverARevisar,
  textoEstadoPreparacion,
  textoFinRevision,
  TEXTO_GASTO_PEDIR_REVISION,
  textoLista,
  textoListaPara,
  textoGastoReintentar,
  textoReintentar,
  textoRevisarAMano,
  tituloRevisarAMano,
  etiquetaListaConAvisos,
  fraseRevisarAMano,
  textoSiguientePaso,
  textoVuelta,
} from './textos-preparacion';

// La de prueba entra en su estado a las 10:00:00 UTC
const AHORA = new Date('2026-12-01T10:01:20Z');

const A_MANO: AvisoAMano[] = [
  { documento: 'CV', tramo: 'p4.t1', texto: 'Pon «metodologías ágiles» en vez de «Scrum».' },
];

const FALLO: FalloPreparacion = {
  documento: 'CV',
  tramo: 'p3.t1',
  cita: '5 años con Angular',
  problema: 'El perfil dice 3 años.',
  arreglo: 'Deja los años como en el CV de partida.',
};

function texto(cambios: Partial<Preparacion>, ahora: Date | null = null): string {
  return textoEstadoPreparacion(crearPreparacion(cambios), ahora);
}

describe('textoListaPara', () => {
  it('con carta y sin ella', () => {
    expect(textoListaPara({ conCarta: true }, 'Acme')).toBe(
      'El CV y la carta para Acme están listos y revisados sin fallos.',
    );
    expect(textoListaPara({ conCarta: false }, 'Acme')).toBe(
      'El CV para Acme está listo y revisado sin fallos.',
    );
  });

  it('con algo que revisar a mano no dice «sin fallos»', () => {
    expect(textoListaPara({ conCarta: true, revisarAMano: A_MANO }, 'Acme')).toBe(
      'El CV y la carta para Acme están listos, pero tienes que revisar algo a mano antes de enviarlos.',
    );
    expect(textoListaPara({ conCarta: false, revisarAMano: A_MANO }, 'Acme')).toBe(
      'El CV para Acme está listo, pero tienes que revisar algo a mano antes de enviarlo.',
    );
    expect(textoListaPara({ conCarta: false, revisarAMano: [] }, 'Acme')).toBe(
      'El CV para Acme está listo y revisado sin fallos.',
    );
  });
});

describe('ETIQUETA_ESTADO_PREPARACION', () => {
  it('tiene una etiqueta para cada estado', () => {
    const estados: EstadoPreparacion[] = [
      'EnCola',
      'Redactando',
      'Revisando',
      'Corrigiendo',
      'Lista',
      'ConFallos',
      'Error',
      'Cancelada',
    ];
    expect(estados.map((e) => ETIQUETA_ESTADO_PREPARACION[e])).toEqual([
      'En cola',
      'Redactando',
      'Revisando',
      'Corrigiendo',
      'Lista',
      'Con fallos',
      'No ha salido',
      'Cancelada',
    ]);
  });
});

describe('documentosDe, textoVuelta y textoReintentar', () => {
  it('nombra la carta solo si la hay', () => {
    expect(documentosDe({ conCarta: true })).toBe('el CV y la carta');
    expect(documentosDe({ conCarta: false })).toBe('el CV');
  });

  it('la vuelta solo desde la primera corrección', () => {
    expect(textoVuelta({ vuelta: 0, vueltasMaximas: 2 })).toBeNull();
    expect(textoVuelta({ vuelta: 1, vueltasMaximas: 2 })).toBe('vuelta 1 de 2');
    expect(textoVuelta({ vuelta: 3, vueltasMaximas: 3 })).toBe('vuelta 3 de 3');
  });

  it('en ConFallos reintentar es pedir otra corrección', () => {
    expect(textoReintentar({ estado: 'ConFallos', estadoAlFallar: null })).toBe(
      'Corregir otra vez',
    );
    expect(textoReintentar({ estado: 'Error', estadoAlFallar: null })).toBe('Reintentar');
  });
});

describe('relojPreparacion', () => {
  it('lo que lleva desde que empezó, con espacio de no separación', () => {
    expect(
      relojPreparacion(
        crearPreparacion({ estado: 'Revisando', inicio: '2026-12-01T09:59:00Z' }),
        AHORA,
      ),
    ).toBe(`2${NBSP}min 20${NBSP}s`);
  });

  it('revisando otra vez, desde que empezó esa revisión y no desde el inicio de la preparación', () => {
    const revisando = crearPreparacion({
      estado: 'Revisando',
      revisandoOtraVez: true,
      inicio: '2026-11-28T09:00:00Z',
      fechaEstado: '2026-12-01T10:01:00Z',
    });
    expect(relojPreparacion(revisando, AHORA)).toBe(`20${NBSP}s`);
  });

  it('sin el inicio, desde que entró en su estado', () => {
    expect(relojPreparacion(crearPreparacion({ estado: 'Revisando' }), AHORA)).toBe(
      `1${NBSP}min 20${NBSP}s`,
    );
  });

  it.each<EstadoPreparacion>(['EnCola', 'Lista', 'Error', 'Cancelada'])('null en %s', (estado) => {
    expect(relojPreparacion(crearPreparacion({ estado }), AHORA)).toBeNull();
  });

  it('null con una fecha inválida', () => {
    expect(
      relojPreparacion(crearPreparacion({ estado: 'Redactando', fechaEstado: 'x' }), AHORA),
    ).toBeNull();
  });
});

describe('textoEstadoPreparacion', () => {
  it('en cola', () => {
    expect(texto({ estado: 'EnCola' }, AHORA)).toBe('En cola: empezará cuando le toque.');
  });

  it('redactando, con o sin carta y con el reloj si se le da la hora', () => {
    expect(texto({ estado: 'Redactando' })).toBe('Redactando el CV y la carta…');
    expect(texto({ estado: 'Redactando', conCarta: false })).toBe('Redactando el CV…');
    expect(texto({ estado: 'Redactando' }, AHORA)).toBe(
      `Redactando el CV y la carta… · 1${NBSP}min 20${NBSP}s`,
    );
  });

  it('revisando: la primera vez los documentos; después, la corrección con su vuelta', () => {
    expect(texto({ estado: 'Revisando' })).toBe('Revisando el CV y la carta…');
    expect(texto({ estado: 'Revisando', vuelta: 1 })).toBe(
      'Revisando la corrección (vuelta 1 de 2)…',
    );
  });

  it('revisando otra vez lo dice, aunque ya haya habido correcciones', () => {
    expect(texto({ estado: 'Revisando', revisandoOtraVez: true, vuelta: 1, conCarta: false })).toBe(
      'Revisando otra vez el CV…',
    );
    expect(texto({ estado: 'Revisando', revisandoOtraVez: true }, AHORA)).toBe(
      `Revisando otra vez el CV y la carta… · 1${NBSP}min 20${NBSP}s`,
    );
  });

  it('corrigiendo, con la vuelta n de m', () => {
    expect(texto({ estado: 'Corrigiendo', vuelta: 2, vueltasMaximas: 2 })).toBe(
      'Corrigiendo los fallos (vuelta 2 de 2)…',
    );
    expect(texto({ estado: 'Corrigiendo', vuelta: 3, vueltasMaximas: 3 }, AHORA)).toBe(
      `Corrigiendo los fallos (vuelta 3 de 3)… · 1${NBSP}min 20${NBSP}s`,
    );
  });

  it('lista: sin fallos o dada por buena por Eduardo', () => {
    expect(texto({ estado: 'Lista', veredicto: 'Lista' }, AHORA)).toBe(
      'Lista: revisada sin fallos.',
    );
    expect(
      texto({
        estado: 'Lista',
        veredicto: 'Corregir',
        aceptadaPorEduardo: true,
        fallos: [FALLO],
      }),
    ).toBe('Lista: la has dado por buena aunque el revisor encontró fallos.');
  });

  it('con fallos del revisor: cuántos y qué se puede hacer', () => {
    expect(texto({ estado: 'ConFallos', vuelta: 2, fallos: [FALLO] })).toBe(
      'Tras 2 correcciones, el revisor sigue viendo un fallo. Puedes pedir que lo corrija otra vez o quedártela así.',
    );
    expect(texto({ estado: 'ConFallos', vuelta: 3, fallos: [FALLO, FALLO] })).toBe(
      'Tras 3 correcciones, el revisor sigue viendo 2 fallos. Puedes pedir que lo corrija otra vez o quedártela así.',
    );
  });

  it('con fallos en la primera revisión (sin correcciones) no habla de «0 correcciones»', () => {
    expect(texto({ estado: 'ConFallos', vuelta: 0, fallos: [FALLO] })).toBe(
      'El revisor ha visto un fallo. Puedes pedir que lo corrija o quedártela así.',
    );
    expect(texto({ estado: 'ConFallos', vuelta: 0, fallosDeReglas: true })).toBe(
      'El CV y la carta no cumplen las reglas de la app. Pide que lo corrija.',
    );
    expect(texto({ estado: 'ConFallos', vuelta: 0, conCarta: false, fallosDeReglas: true })).toBe(
      'El CV no cumple las reglas de la app. Pide que lo corrija.',
    );
  });

  it('con fallos de las reglas de la app: solo cabe pedir otra corrección', () => {
    expect(texto({ estado: 'ConFallos', vuelta: 2, fallosDeReglas: true, fallos: [FALLO] })).toBe(
      'Tras 2 correcciones, el CV y la carta siguen sin cumplir las reglas de la app. Pide que lo corrija otra vez.',
    );
    expect(texto({ estado: 'ConFallos', vuelta: 1, conCarta: false, fallosDeReglas: true })).toBe(
      'Tras una corrección, el CV sigue sin cumplir las reglas de la app. Pide que lo corrija otra vez.',
    );
  });

  it('error: en qué paso y el motivo con punto final', () => {
    expect(
      texto({ estado: 'Error', estadoAlFallar: 'Revisando', error: 'Word no ha contestado' }),
    ).toBe('No ha salido al revisar. Word no ha contestado.');
    expect(texto({ estado: 'Error', estadoAlFallar: 'EnCola', error: '  ' })).toBe(
      'No ha salido antes de empezar.',
    );
    expect(texto({ estado: 'Error', error: 'Se cortó porque la app se cerró.' })).toBe(
      'No ha salido. Se cortó porque la app se cerró.',
    );
  });

  it('cancelada, antes de empezar o a medias', () => {
    expect(texto({ estado: 'Cancelada' })).toBe('Cancelada antes de empezar.');
    expect(texto({ estado: 'Cancelada', inicio: '2026-12-01T10:00:05Z' })).toBe('Cancelada.');
  });
});

describe('textoErrorPreparacion', () => {
  const conflicto = (codigo?: string) => ({
    estado: 409,
    mensaje: 'Detalle de la API con 4,50 USD.',
    errores: {},
    ...(codigo ? { codigo } : {}),
  });

  it.each([
    [
      'TopePreparacion',
      'Esta preparación ya ha llegado a su tope de uso: no se puede corregir más.',
    ],
    ['TopeDiario', 'Hoy ya has llegado al tope de uso de Claude. Podrás seguir mañana.'],
    ['PreparacionNoReintentable', 'Ahora mismo no hay nada que repetir en esta preparación.'],
    ['PreparacionNoActiva', 'Esta preparación ya había terminado.'],
    ['PreparacionCambiada', 'La preparación ha cambiado mientras tanto. Ahora ves cómo está.'],
    [
      'CandidaturaNoDetectada',
      'Esta candidatura ya no está en Detectada, y solo se preparan las que lo están.',
    ],
    ['OfertaCerrada', 'La oferta ya está cerrada, así que no se prepara nada para ella.'],
    ['SinAnalisisEncaje', 'Antes hay que analizar el encaje de esta candidatura.'],
  ])('un 409 %s tiene su texto, sin cifras en USD', (codigo, texto) => {
    expect(textoErrorPreparacion(conflicto(codigo))).toBe(texto);
    expect(texto).not.toMatch(/USD|\$/);
  });

  it('un código sin texto propio, uno del prototipo o sin código: el detalle de la API', () => {
    expect(textoErrorPreparacion(conflicto('SinCarpetaCurriculum'))).toBe(
      'Detalle de la API con 4,50 USD.',
    );
    expect(textoErrorPreparacion(conflicto('constructor'))).toBe('Detalle de la API con 4,50 USD.');
    expect(textoErrorPreparacion(conflicto())).toBe('Detalle de la API con 4,50 USD.');
  });

  it('el código solo cuenta en un 409', () => {
    expect(
      textoErrorPreparacion({
        estado: 400,
        mensaje: 'No vale.',
        errores: {},
        codigo: 'TopeDiario',
      }),
    ).toBe('No vale.');
  });
});

describe('errorCorregidoSeExplicaSolo', () => {
  const error = (estado: number, codigo?: string, detalle?: string) => ({
    estado,
    mensaje: detalle ?? 'Conflict',
    errores: {},
    ...(codigo ? { codigo } : {}),
    ...(detalle ? { detalle } : {}),
  });
  const WORD = 'El Word no ha cambiado desde que la app lo preparó: guárdalo y vuelve a pulsar.';

  it('solo un 409 DocumentoNoCorregible con detail: ya dice qué hacer', () => {
    expect(errorCorregidoSeExplicaSolo(error(409, 'DocumentoNoCorregible', WORD))).toBe(true);
    // Sin detail, el mensaje es genérico y necesita decir qué ha fallado
    expect(errorCorregidoSeExplicaSolo(error(409, 'DocumentoNoCorregible'))).toBe(false);
    expect(errorCorregidoSeExplicaSolo(error(409, 'PreparacionCambiada', WORD))).toBe(false);
    expect(errorCorregidoSeExplicaSolo(error(500, 'DocumentoNoCorregible', WORD))).toBe(false);
    expect(errorCorregidoSeExplicaSolo(error(0))).toBe(false);
  });
});

describe('textoLista y textoAvisoTerminada', () => {
  it('lista, con carta y sin ella', () => {
    expect(textoLista({ conCarta: true })).toBe('El CV y la carta están listos y revisados.');
    expect(textoLista({ conCarta: false })).toBe('El CV está listo y revisado.');
  });

  it('lista con algo que revisar a mano, también en el aviso al terminar', () => {
    expect(textoLista({ conCarta: true, revisarAMano: A_MANO })).toBe(
      'El CV y la carta están listos, pero tienes que revisar algo a mano antes de enviarlos.',
    );
    expect(textoLista({ conCarta: false, revisarAMano: A_MANO })).toBe(
      'El CV está listo, pero tienes que revisar algo a mano antes de enviarlo.',
    );
    expect(
      textoAvisoTerminada(crearPreparacion({ estado: 'Lista', revisarAMano: A_MANO }), 'Acme'),
    ).toBe(
      'El CV y la carta para Acme están listos, pero tienes que revisar algo a mano antes de enviarlos.',
    );
  });

  it('si solo falta copiarlos, ni el aviso ni la frase hablan de un fallo', () => {
    const copia = crearPreparacion({
      estado: 'Error',
      estadoAlFallar: 'Lista',
      error: 'Lo que sea',
    });
    expect(textoAvisoTerminada(copia, 'Acme')).toBe(
      'Los documentos para Acme están aprobados, pero falta dejarlos en la carpeta de la semana.',
    );
    expect(textoEstadoPreparacion(copia, null)).toBe(
      'Los documentos están aprobados, pero falta dejarlos en la carpeta de la semana. «Volver a copiarlos» no los revisa otra vez ni gasta nada.',
    );
  });

  it('el aviso nombra la empresa si se sabe', () => {
    const lista = crearPreparacion({ estado: 'Lista' });
    expect(textoAvisoTerminada(lista, 'Acme')).toBe(
      'El CV y la carta para Acme están listos y revisados sin fallos.',
    );
    expect(textoAvisoTerminada(lista, null)).toBe('El CV y la carta están listos y revisados.');
    expect(
      textoAvisoTerminada(crearPreparacion({ estado: 'ConFallos', conCarta: false }), 'Acme'),
    ).toBe('La preparación del CV para Acme se ha quedado con fallos.');
    expect(textoAvisoTerminada(crearPreparacion({ estado: 'Error' }), null)).toBe(
      'No ha salido la preparación del CV y la carta.',
    );
  });
});

describe('textoGastoReintentar y textoSiguientePaso', () => {
  it('el gasto compara las salidas sin empujar a ninguna', () => {
    expect(textoGastoReintentar({ estado: 'ConFallos', estadoAlFallar: null }, true)).toBe(
      'Corregir otra vez usa parte de tu tope diario de Claude; quedártela así no gasta nada.',
    );
    expect(textoGastoReintentar({ estado: 'ConFallos', estadoAlFallar: null }, false)).toBe(
      'Corregir otra vez usa parte de tu tope diario de Claude.',
    );
    expect(textoGastoReintentar({ estado: 'Error', estadoAlFallar: 'Revisando' }, false)).toBe(
      'Reintentar usa parte de tu tope diario de Claude.',
    );
  });

  it('si solo falta volver a copiarlos, el botón lo dice y no hay gasto que contar', () => {
    const copia = { estado: 'Error' as const, estadoAlFallar: 'Lista' as const };
    expect(textoReintentar(copia)).toBe('Volver a copiarlos');
    expect(textoGastoReintentar(copia, false)).toBeNull();
    expect(textoReintentar({ estado: 'Error', estadoAlFallar: 'Revisando' })).toBe('Reintentar');
  });

  it('el siguiente paso empieza por las dudas si las hay', () => {
    expect(textoSiguientePaso({ dudas: ['¿C1?'], conCarta: true })).toBe(
      'Siguiente paso: resuelve las dudas de abajo, repasa el CV y la carta y envía la candidatura.',
    );
    expect(textoSiguientePaso({ dudas: [], conCarta: false })).toBe(
      'Siguiente paso: repasa el CV y envía la candidatura.',
    );
  });

  it('lo que hay que revisar a mano va antes que todo', () => {
    expect(textoSiguientePaso({ dudas: [], conCarta: true, revisarAMano: A_MANO })).toBe(
      'Siguiente paso: corrige lo que se indica abajo, repasa el CV y la carta y envía la candidatura.',
    );
    expect(textoSiguientePaso({ dudas: ['¿C1?'], conCarta: false, revisarAMano: A_MANO })).toBe(
      'Siguiente paso: corrige lo que se indica abajo, resuelve las dudas, repasa el CV y envía la candidatura.',
    );
  });

  it('con el correo a mano dice dónde está el botón y, ya enviada, no dice nada', () => {
    expect(textoSiguientePaso({ dudas: [], conCarta: true }, 'correo')).toBe(
      'Siguiente paso: repasa el CV y la carta y envíala con «Revisar y enviar por correo», arriba.',
    );
    expect(textoSiguientePaso({ dudas: [], conCarta: true }, 'hecho')).toBeNull();
  });

  it('si el canal previsto es un portal, dice que la envíe por el portal', () => {
    expect(textoSiguientePaso({ dudas: [], conCarta: false }, 'portal')).toBe(
      'Siguiente paso: repasa el CV y envíala con «Enviar por el portal», arriba.',
    );
  });
});

describe('lo que hay que revisar a mano', () => {
  it('la insignia cuenta las cosas', () => {
    expect(etiquetaListaConAvisos({ revisarAMano: A_MANO })).toBe('Lista: revisa 1 cosa');
    expect(etiquetaListaConAvisos({ revisarAMano: [...A_MANO, ...A_MANO, ...A_MANO] })).toBe(
      'Lista: revisa 3 cosas',
    );
  });

  it('el título depende de si hay fallos y de si ya se ha enviado', () => {
    expect(tituloRevisarAMano({ estado: 'Lista' })).toBe('Revisa a mano antes de enviar');
    expect(tituloRevisarAMano({ estado: 'ConFallos' })).toBe(
      'Además, revisa a mano antes de enviar',
    );
    expect(tituloRevisarAMano({ estado: 'Lista' }, 'hecho')).toBe(
      'Lo que el revisor vio en partes que la app no cambia',
    );
  });

  it('el texto dice qué Word abrir y dónde, y que se guarde y se pulse «Ya lo he corregido»', () => {
    const conCv = crearPreparacion({
      carpetaSemana: 'Semana 2026-11-30 (30 nov - 6 dic)',
      revisarAMano: [{ documento: 'CV', tramo: null, texto: 'La fecha.' }],
      documentos: [
        crearDocumento({ tipo: 'CV', nombreArchivo: 'CV_Ejemplo_NET_Acme.pdf' }),
        crearDocumento({ id: 2, tipo: 'Carta', nombreArchivo: 'Carta_Ejemplo_Acme.pdf' }),
      ],
    });
    expect(textoRevisarAMano(conCv)).toBe(
      'La app no cambia fechas, datos de contacto ni titulaciones. Abre «CV_Ejemplo_NET_Acme.docx» en Curriculum, carpeta «Semana 2026-11-30 (30 nov - 6 dic)». Corrígelo en el Word, guárdalo y pulsa «Ya lo he corregido»: la app vuelve a sacar el PDF (tarda unos segundos).',
    );
    // Un aviso sin documento nombra los dos
    expect(
      textoRevisarAMano({
        ...conCv,
        revisarAMano: [{ documento: null, tramo: null, texto: 'La fecha.' }],
      }),
    ).toContain('Abre «CV_Ejemplo_NET_Acme.docx» y «Carta_Ejemplo_Acme.docx» en Curriculum');
    expect(textoRevisarAMano(conCv, 'hecho')).toBeNull();
  });

  it('sin PDF en la ficha dice la carpeta; sin el botón (con fallos) no lo nombra', () => {
    const sinPdf = crearPreparacion({ carpetaSemana: 'S', revisarAMano: A_MANO, documentos: [] });
    const soloCarpeta =
      'La app no cambia fechas, datos de contacto ni titulaciones. El Word está en Curriculum, carpeta «S».';
    expect(textoRevisarAMano(sinPdf, 'otro', false)).toBe(soloCarpeta);
    // Sin el Word en la ficha, ni con agentes saldría el botón: tampoco se nombra
    expect(textoRevisarAMano(sinPdf, 'otro', false, true)).toBe(soloCarpeta);
  });

  it('sin el botón por falta de agentes (la demo), dice que se envíe por su cuenta o se pulse desde el PC con ellos', () => {
    const conCv = crearPreparacion({
      carpetaSemana: 'S',
      revisarAMano: [{ documento: 'CV', tramo: null, texto: 'La fecha.' }],
      documentos: [crearDocumento({ tipo: 'CV', nombreArchivo: 'CV_Ejemplo.pdf' })],
    });
    expect(textoRevisarAMano(conCv, 'otro', false, true)).toBe(
      'La app no cambia fechas, datos de contacto ni titulaciones. Abre «CV_Ejemplo.docx» en Curriculum, carpeta «S». Corrígelo en el Word, guárdalo y envíalo por tu cuenta, o pulsa «Ya lo he corregido» desde el PC con los agentes encendidos.',
    );
    expect(textoRevisarAMano(conCv, 'otro', false)).toBe(
      'La app no cambia fechas, datos de contacto ni titulaciones. Abre «CV_Ejemplo.docx» en Curriculum, carpeta «S».',
    );
    expect(textoRevisarAMano(conCv, 'hecho', false, true)).toBeNull();
  });

  it('cada aviso con su documento y la primera letra en minúscula', () => {
    expect(fraseRevisarAMano(A_MANO[0])).toBe(
      'En el CV, pon «metodologías ágiles» en vez de «Scrum».',
    );
    expect(fraseRevisarAMano({ documento: 'Carta', tramo: null, texto: 'La fecha.' })).toBe(
      'En la carta, la fecha.',
    );
    expect(fraseRevisarAMano({ documento: null, tramo: null, texto: 'La fecha.' })).toBe(
      'La fecha.',
    );
    // Solo si la segunda letra ya es minúscula: ni «pDF» ni «linkedIn»
    expect(fraseRevisarAMano({ documento: 'CV', tramo: null, texto: 'PDF sin fecha.' })).toBe(
      'En el CV, PDF sin fecha.',
    );
    expect(fraseRevisarAMano({ documento: 'CV', tramo: null, texto: 'LinkedIn viejo.' })).toBe(
      'En el CV, LinkedIn viejo.',
    );
  });
});

describe('pedir otra revisión', () => {
  const conflicto = (codigo: string, detalle?: string) => ({
    estado: 409,
    mensaje: 'Conflicto.',
    errores: {},
    codigo,
    ...(detalle ? { detalle } : {}),
  });

  it('el gasto dice qué hace y que usa el tope diario, sin cifras', () => {
    expect(TEXTO_GASTO_PEDIR_REVISION).toBe(
      'Claude repasa los mismos documentos, sin cambiarlos. Usa un poco de tu tope diario.',
    );
  });

  it('con fallos, una sola línea compara las tres salidas', () => {
    const conFallos = crearPreparacion({ estado: 'ConFallos' });
    expect(textoGastoReintentar(conFallos, true, true)).toBe(
      'Corregir otra vez reescribe lo que falla; pedir otra revisión solo lo repasa. Las dos usan tu tope diario; quedártela así no gasta.',
    );
    expect(textoGastoReintentar(conFallos, false, true)).toBe(
      'Corregir otra vez reescribe lo que falla; pedir otra revisión solo lo repasa. Las dos usan tu tope diario.',
    );
  });

  it.each([
    ['TopePreparacion', 'Esta preparación ya ha gastado lo que tenía. Puedes enviarla como está.'],
    ['SinDocumentos', 'Ya no están sus documentos en la carpeta.'],
    ['PreparacionNoRevisable', 'Ya no está lista ni con fallos.'],
    ['EnvioActivo', 'Hay un envío en marcha. Si es un borrador, descártalo y vuelve a probar.'],
    ['TopeDiario', 'Hoy ya has llegado al tope de uso de Claude. Podrás seguir mañana.'],
  ])('un 409 %s tiene su texto corto, aunque la API traiga otro', (codigo, texto) => {
    expect(textoErrorVolverARevisar(conflicto(codigo, 'Texto largo de la API, 4,50 USD.'))).toBe(
      texto,
    );
  });

  it('fuera de un 409, el mensaje de la API', () => {
    expect(textoErrorVolverARevisar({ estado: 0, mensaje: 'Sin conexión.', errores: {} })).toBe(
      'Sin conexión.',
    );
  });

  it('el recuadro del panel solo si la última falló, con su motivo tal cual detrás de «:»', () => {
    expect(textoAvisoRevision(crearPreparacion({ avisoRevision: null }))).toBeNull();
    expect(textoAvisoRevision(crearPreparacion({ avisoRevision: '  ' }))).toBeNull();
    expect(textoAvisoRevision(crearPreparacion({ avisoRevision: 'Claude no ha contestado' }))).toBe(
      'La nueva revisión no salió: Claude no ha contestado.',
    );
  });

  it('el aviso al acabar, según cómo ha acabado', () => {
    const cv = crearPreparacion({ conCarta: false, avisoRevision: 'Claude ha tardado demasiado' });
    const conCarta = crearPreparacion();
    expect(textoFinRevision(cv, 'lista', 'Acme')).toBe(
      'Revisado otra vez: el CV para Acme está sin fallos.',
    );
    expect(textoFinRevision(conCarta, 'lista', null)).toBe(
      'Revisados otra vez: el CV y la carta están sin fallos.',
    );
    expect(textoFinRevision(cv, 'conFallos', 'Acme')).toBe(
      'La nueva revisión ha encontrado fallos en el CV para Acme.',
    );
    expect(textoFinRevision(cv, 'noSalio', 'Acme')).toBe(
      'No salió la nueva revisión del CV para Acme: Claude ha tardado demasiado.',
    );
    expect(textoFinRevision(cv, 'cancelada', 'Acme')).toBe(
      'Revisión cancelada. El CV sigue como estaba.',
    );
    expect(textoFinRevision(conCarta, 'cancelada', 'Acme')).toBe(
      'Revisión cancelada. El CV y la carta siguen como estaban.',
    );
  });
});
