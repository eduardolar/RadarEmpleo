import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ErrorApi } from '../../core/interfaces/error-api.interface';
import { Perfil } from '../interfaces/perfil.interface';
import { crearPerfil } from '../utils/perfil-de-prueba';
import {
  PerfilService,
  TEXTO_PERFIL_NO_EDITABLE,
  TEXTO_PREGUNTA_RECORTADA_REPETIDA,
} from './perfil.service';

describe('PerfilService', () => {
  let service: PerfilService;
  let http: HttpTestingController;

  const perfil = crearPerfil({ editable: true });

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(PerfilService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('pide el perfil y marca «cargando» mientras espera', () => {
    service.cargar();

    const peticion = http.expectOne('/api/perfil');
    expect(peticion.request.method).toBe('GET');
    expect(service.cargando()).toBe(true);
    peticion.flush(perfil);

    expect(service.perfil()).toEqual(perfil);
    expect(service.cargando()).toBe(false);
    expect(service.error()).toBeNull();
  });

  it('un 409 deja el mensaje de la API y conserva el perfil anterior (puede haber algo a medio escribir)', () => {
    service.cargar();
    http.expectOne('/api/perfil').flush(perfil);

    service.cargar();
    http
      .expectOne('/api/perfil')
      .flush(
        { detail: 'No se encuentra la carpeta Curriculum.' },
        { status: 409, statusText: 'Conflict' },
      );

    expect(service.error()).toBe('No se encuentra la carpeta Curriculum.');
    expect(service.perfil()).toEqual(perfil);
    expect(service.cargando()).toBe(false);
  });

  it('si la primera lectura falla no hay perfil', () => {
    service.cargar();
    http.expectOne('/api/perfil').flush(null, { status: 500, statusText: 'Error' });

    expect(service.perfil()).toBeNull();
    expect(service.error()).toContain('código 500');
  });

  it('guarda y descarta el borrador de una sección', () => {
    const borrador = {
      editor: 1,
      indice: 0,
      titulo: 'Filtros',
      original: '- Remoto',
      markdown: '- Híbrido',
    };

    service.guardarBorrador(borrador);
    expect(service.borrador()).toEqual(borrador);

    service.descartarBorrador();
    expect(service.borrador()).toBeNull();
  });

  it('guarda y descarta el borrador de las respuestas habituales', () => {
    const borrador = { base: [], lista: [{ pregunta: 'Preaviso', respuesta: '15 días' }] };

    service.guardarBorradorRespuestas(borrador);
    expect(service.borradorRespuestas()).toEqual(borrador);

    service.descartarBorradorRespuestas();
    expect(service.borradorRespuestas()).toBeNull();
  });

  it('al pedirlo otra vez cancela la petición en curso', () => {
    service.cargar();
    const primera = http.expectOne('/api/perfil');

    service.cargar();

    expect(primera.cancelled).toBe(true);
    http.expectOne('/api/perfil').flush(perfil);
  });

  describe('guardarSeccion', () => {
    const CUERPO = { hash: 'hash-1', titulo: 'Filtros de búsqueda', markdown: '- Híbrido' };
    const GUARDADO: Perfil = {
      ...perfil,
      hash: 'hash-2',
      secciones: [{ titulo: 'Filtros de búsqueda', markdown: '- Híbrido' }],
    };

    function guardar(): { respuesta?: Perfil; error?: ErrorApi } {
      const resultado: { respuesta?: Perfil; error?: ErrorApi } = {};
      service.guardarSeccion(0, CUERPO).subscribe({
        next: (r) => (resultado.respuesta = r),
        error: (e: ErrorApi) => (resultado.error = e),
      });
      return resultado;
    }

    function conflicto(codigo: string, detail: string): void {
      http
        .expectOne('/api/perfil/secciones/0')
        .flush({ detail, codigo }, { status: 409, statusText: 'Conflict' });
    }

    it('manda hash, título y texto con PUT y deja el perfil como ha quedado', () => {
      const resultado = guardar();

      const peticion = http.expectOne('/api/perfil/secciones/0');
      expect(peticion.request.method).toBe('PUT');
      expect(peticion.request.body).toEqual(CUERPO);
      peticion.flush(GUARDADO);

      expect(resultado.respuesta).toEqual(GUARDADO);
      expect(service.perfil()).toEqual(GUARDADO);
      expect(service.aviso()).toBeNull();
    });

    it('el aviso anterior solo se quita al suscribirse, cuando se guarda de verdad', () => {
      guardar();
      http
        .expectOne('/api/perfil/secciones/0')
        .flush({ ...GUARDADO, aviso: 'Otro programa lo ha cambiado justo después.' });

      const peticion = service.guardarSeccion(0, CUERPO);
      expect(service.aviso()).toBe('Otro programa lo ha cambiado justo después.');

      peticion.subscribe();
      expect(service.aviso()).toBeNull();
      http.expectOne('/api/perfil/secciones/0').flush(GUARDADO);
    });

    it('el aviso de un 200 se queda a la vista hasta la siguiente lectura', () => {
      guardar();
      http
        .expectOne('/api/perfil/secciones/0')
        .flush({ ...GUARDADO, aviso: 'Otro programa lo ha cambiado justo después.' });

      expect(service.aviso()).toBe('Otro programa lo ha cambiado justo después.');

      service.cargar();
      expect(service.aviso()).toBeNull();
      http.expectOne('/api/perfil').flush(perfil);
    });

    it('al guardar cancela una lectura en marcha, que traería el perfil de antes', () => {
      service.cargar();
      const lectura = http.expectOne('/api/perfil');

      guardar();
      http.expectOne('/api/perfil/secciones/0').flush(GUARDADO);

      expect(lectura.cancelled).toBe(true);
      expect(service.cargando()).toBe(false);
      expect(service.perfil()).toEqual(GUARDADO);
    });

    it('si el perfil ha cambiado, da el error con su código y lo vuelve a leer', () => {
      const resultado = guardar();
      conflicto(
        'PerfilCambiado',
        'El perfil ha cambiado desde que lo abriste; se está leyendo de nuevo.',
      );

      expect(resultado.error).toEqual({
        estado: 409,
        mensaje: 'El perfil ha cambiado desde que lo abriste; se está leyendo de nuevo.',
        errores: {},
        detalle: 'El perfil ha cambiado desde que lo abriste; se está leyendo de nuevo.',
        codigo: 'PerfilCambiado',
      });
      http.expectOne('/api/perfil').flush(GUARDADO);
      expect(service.perfil()).toEqual(GUARDADO);
    });

    it('guardado sin comprobar: lo vuelve a leer y deja el mensaje como aviso', () => {
      const resultado = guardar();
      conflicto('GuardadoSinComprobar', 'Se ha guardado, pero no lo puedo volver a leer.');

      expect(resultado.error?.codigo).toBe('GuardadoSinComprobar');
      expect(service.aviso()).toBe('Se ha guardado, pero no lo puedo volver a leer.');
      http.expectOne('/api/perfil').flush(GUARDADO);
      expect(service.aviso()).toBe('Se ha guardado, pero no lo puedo volver a leer.');
    });

    it('con Claude trabajando, o si no se puede guardar, no vuelve a leer ni toca el perfil', () => {
      service.cargar();
      http.expectOne('/api/perfil').flush(perfil);

      const ocupado = guardar();
      conflicto(
        'PerfilOcupado',
        'El equipo /empleo está usando tu perfil ahora mismo. Espera a que termine (suele tardar unos minutos) y pulsa «Guardar» otra vez. No cierres esta página o perderás lo escrito.',
      );
      const noGuardable = guardar();
      conflicto('PerfilNoGuardable', 'El archivo es de solo lectura.');

      expect(ocupado.error?.codigo).toBe('PerfilOcupado');
      expect(noGuardable.error?.mensaje).toBe('El archivo es de solo lectura.');
      expect(service.perfil()).toEqual(perfil);
      expect(service.aviso()).toBeNull();
    });

    it('un 400 llega con los errores por campo', () => {
      const resultado = guardar();
      http.expectOne('/api/perfil/secciones/0').flush(
        {
          detail: 'Mal.',
          errors: {
            markdown: [
              'La línea 2 («## Otra») empieza como un título de sección: una línea dentro de la sección no puede empezar así. Quita los signos del principio.',
            ],
          },
        },
        { status: 400, statusText: 'Bad Request' },
      );

      expect(resultado.error?.errores).toEqual({
        markdown: [
          'La línea 2 («## Otra») empieza como un título de sección: una línea dentro de la sección no puede empezar así. Quita los signos del principio.',
        ],
      });
    });
  });

  describe('guardarRespuestasHabituales', () => {
    const RESPUESTAS = [{ pregunta: 'Disponibilidad', respuesta: 'Inmediata' }];
    const GUARDADO: Perfil = {
      ...perfil,
      hash: 'hash-2',
      respuestasHabituales: { indice: 1, respuestas: RESPUESTAS, motivoSoloTexto: null },
    };

    function guardar(): { respuesta?: Perfil; error?: ErrorApi } {
      const resultado: { respuesta?: Perfil; error?: ErrorApi } = {};
      service.guardarRespuestasHabituales('hash-1', RESPUESTAS).subscribe({
        next: (r) => (resultado.respuesta = r),
        error: (e: ErrorApi) => (resultado.error = e),
      });
      return resultado;
    }

    it('manda el hash y la lista entera con PUT y deja el perfil como ha quedado', () => {
      const resultado = guardar();

      const peticion = http.expectOne('/api/perfil/respuestas-habituales');
      expect(peticion.request.method).toBe('PUT');
      expect(peticion.request.body).toEqual({ hash: 'hash-1', respuestas: RESPUESTAS });
      peticion.flush(GUARDADO);

      expect(resultado.respuesta).toEqual(GUARDADO);
      expect(service.perfil()).toEqual(GUARDADO);
    });

    it('si el perfil ha cambiado, da el error con su código y lo vuelve a leer', () => {
      const resultado = guardar();
      http
        .expectOne('/api/perfil/respuestas-habituales')
        .flush(
          { detail: 'El perfil ha cambiado.', codigo: 'PerfilCambiado' },
          { status: 409, statusText: 'Conflict' },
        );

      expect(resultado.error?.codigo).toBe('PerfilCambiado');
      http.expectOne('/api/perfil').flush(GUARDADO);
      expect(service.perfil()).toEqual(GUARDADO);
    });

    it('un 400 llega con los errores de cada respuesta', () => {
      const resultado = guardar();
      http
        .expectOne('/api/perfil/respuestas-habituales')
        .flush(
          { errors: { 'respuestas[0].pregunta': ['La pregunta 1 está repetida.'] } },
          { status: 400, statusText: 'Bad Request' },
        );

      expect(resultado.error?.errores).toEqual({
        'respuestas[0].pregunta': ['La pregunta 1 está repetida.'],
      });
    });
  });

  describe('añadir una respuesta habitual desde la hoja', () => {
    const CON_UNA = crearPerfil({
      editable: true,
      hash: 'hash-2',
      respuestasHabituales: {
        indice: 1,
        respuestas: [{ pregunta: '¿Disponibilidad?', respuesta: 'Inmediata.' }],
        motivoSoloTexto: null,
      },
    });

    function anadir(pregunta: string, respuesta: string): { error?: ErrorApi } {
      const resultado: { error?: ErrorApi } = {};
      service
        .anadirRespuestaHabitual({ pregunta, respuesta })
        .subscribe({ error: (e: ErrorApi) => (resultado.error = e) });
      return resultado;
    }

    it('lee el perfil y guarda la lista de ahora con la nueva al final, con el hash leído', () => {
      anadir('  ¿Carnet de conducir?: ', ' Sí, B. ');
      http.expectOne('/api/perfil').flush(CON_UNA);
      const peticion = http.expectOne('/api/perfil/respuestas-habituales');
      expect(peticion.request.body).toEqual({
        hash: 'hash-2',
        respuestas: [
          { pregunta: '¿Disponibilidad?', respuesta: 'Inmediata.' },
          { pregunta: '¿Carnet de conducir?', respuesta: 'Sí, B.' },
        ],
      });
      peticion.flush(CON_UNA);
    });

    it('con la misma pregunta, cambia esa respuesta en su sitio', () => {
      anadir('¿DISPONIBILIDAD?', 'En 15 días.');
      http.expectOne('/api/perfil').flush(CON_UNA);
      const peticion = http.expectOne('/api/perfil/respuestas-habituales');
      expect(peticion.request.body.respuestas).toEqual([
        { pregunta: '¿DISPONIBILIDAD?', respuesta: 'En 15 días.' },
      ]);
      peticion.flush(CON_UNA);
    });

    it('si el perfil no se puede editar desde aquí, no guarda (sin llegar al 403) y dice por qué', () => {
      const resultado = anadir('¿Coche?', 'Sí.');
      http.expectOne('/api/perfil').flush(crearPerfil({ editable: false }));
      expect(resultado.error?.mensaje).toBe(TEXTO_PERFIL_NO_EDITABLE);

      const otro = anadir('¿Coche?', 'Sí.');
      http
        .expectOne('/api/perfil')
        .flush(crearPerfil({ editable: false, motivoNoEditable: 'La edición está apagada.' }));
      expect(otro.error?.mensaje).toBe('La edición está apagada.');
    });

    it('una pregunta larga que, recortada, coincide con otra que ya tienes no se guarda', () => {
      const larga = `¿${'a'.repeat(250)}?`;
      const recortada = `¿${'a'.repeat(198)}…`;
      const resultado = anadir(larga, 'Sí.');
      http.expectOne('/api/perfil').flush(
        crearPerfil({
          editable: true,
          respuestasHabituales: {
            indice: 1,
            respuestas: [{ pregunta: recortada, respuesta: 'No.' }],
            motivoSoloTexto: null,
          },
        }),
      );
      expect(resultado.error?.mensaje).toBe(TEXTO_PREGUNTA_RECORTADA_REPETIDA);

      // Sin otra igual, se guarda recortada
      anadir(larga, 'Sí.');
      http.expectOne('/api/perfil').flush(crearPerfil({ editable: true }));
      const peticion = http.expectOne('/api/perfil/respuestas-habituales');
      expect(peticion.request.body.respuestas).toEqual([{ pregunta: recortada, respuesta: 'Sí.' }]);
      peticion.flush(crearPerfil({ editable: true }));
    });

    it('quita los asteriscos de la pregunta antes de guardarla', () => {
      anadir('¿Nivel de **inglés**?', 'B2.');
      http.expectOne('/api/perfil').flush(CON_UNA);
      const peticion = http.expectOne('/api/perfil/respuestas-habituales');
      expect(peticion.request.body.respuestas[1]).toEqual({
        pregunta: '¿Nivel de inglés?',
        respuesta: 'B2.',
      });
      peticion.flush(CON_UNA);
    });

    it('si la sección se edita como texto, no guarda y dice por qué', () => {
      const resultado = anadir('¿Coche?', 'Sí.');
      http.expectOne('/api/perfil').flush(
        crearPerfil({
          editable: true,
          respuestasHabituales: {
            indice: 1,
            respuestas: [],
            motivoSoloTexto: 'La sección tiene otras líneas. Edítala como texto.',
          },
        }),
      );
      expect(resultado.error?.mensaje).toBe('La sección tiene otras líneas. Edítala como texto.');
    });
  });
});
