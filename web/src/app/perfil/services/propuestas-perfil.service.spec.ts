import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ErrorApi } from '../../core/interfaces/error-api.interface';
import { Perfil } from '../interfaces/perfil.interface';
import { crearPerfil } from '../utils/perfil-de-prueba';
import { crearPropuesta, crearPropuestas } from '../utils/propuestas-de-prueba';
import { PerfilService } from './perfil.service';
import {
  CLAVE_DESCARTADAS,
  MOTIVO_PERFIL_CAMBIADO,
  PropuestasPerfilService,
} from './propuestas-perfil.service';

const URL = '/api/perfil/propuestas';
const URL_APLICAR = `${URL}/7/aplicar`;

describe('PropuestasPerfilService', () => {
  let service: PropuestasPerfilService;
  let perfilService: PerfilService;
  let http: HttpTestingController;

  const tanda = crearPropuestas({
    propuestas: [
      crearPropuesta({ id: 1 }),
      crearPropuesta({ id: 2, tipo: 'Anadir', linea: 6, despues: '- Go' }),
      crearPropuesta({ id: 3, tipo: 'Quitar', linea: 9, despues: '' }),
    ],
  });

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(PropuestasPerfilService);
    perfilService = TestBed.inject(PerfilService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    localStorage.clear();
  });

  function conflicto(url: string, codigo: string | null, detail: string): void {
    http
      .expectOne(url)
      .flush(codigo ? { detail, codigo } : { detail }, { status: 409, statusText: 'Conflict' });
  }

  /** Carga la tanda de la ejecución 7 y marca las dadas */
  function conTanda(...marcadas: number[]): void {
    service.cargar(7);
    http.expectOne(`${URL}/7`).flush(tanda);
    marcadas.forEach((id) => service.marcar(id, true));
  }

  function guardar(): { perfil?: Perfil; error?: ErrorApi } {
    const resultado: { perfil?: Perfil; error?: ErrorApi } = {};
    service.guardar().subscribe({
      next: (p) => (resultado.perfil = p),
      error: (e: ErrorApi) => (resultado.error = e),
    });
    return resultado;
  }

  describe('leer', () => {
    it('las de una ejecución: GET por id y ninguna marcada', () => {
      service.cargar(7);
      expect(service.cargando()).toBe(true);
      http.expectOne(`${URL}/7`).flush(tanda);

      expect(service.cargando()).toBe(false);
      expect(service.propuestas()).toEqual(tanda);
      expect(service.marcadas().size).toBe(0);
    });

    it('al entrar, la última: sin ninguna (204 sin cuerpo) no hay tanda ni error', () => {
      conTanda();
      service.cargarUltimas();
      http.expectOne(URL).flush(null, { status: 204, statusText: 'No Content' });

      expect(service.cargando()).toBe(false);
      expect(service.propuestas()).toBeNull();
      expect(service.error()).toBeNull();
    });

    it('al entrar, la última: sin ninguna (404 de una API antigua) no hay error', () => {
      service.cargarUltimas();
      http.expectOne(URL).flush({ detail: 'No hay.' }, { status: 404, statusText: 'Not Found' });

      expect(service.propuestas()).toBeNull();
      expect(service.error()).toBeNull();
    });

    it('al entrar no se enseñan las ya guardadas ni las descartadas', () => {
      service.cargarUltimas();
      http
        .expectOne(URL)
        .flush(crearPropuestas({ fechaAplicadas: '2026-12-04T11:00:00Z', aplicadas: [1] }));
      expect(service.propuestas()).toBeNull();

      localStorage.setItem(CLAVE_DESCARTADAS, '7');
      service.cargarUltimas();
      http.expectOne(URL).flush(tanda);
      expect(service.propuestas()).toBeNull();
    });

    it('al entrar, la de un perfil cambiado se enseña una vez, con su motivo', () => {
      const cambiado = crearPropuestas({
        perfilCambiado: true,
        aplicables: false,
        motivoNoAplicables: 'El perfil ha cambiado.',
      });
      service.cargarUltimas();
      http.expectOne(URL).flush(cambiado);
      expect(service.propuestas()).toEqual(cambiado);

      service.cargarUltimas();
      http.expectOne(URL).flush(cambiado);
      expect(service.propuestas()).toBeNull();
    });

    it('si Claude leyó un perfil más nuevo que el de la página, se relee el perfil y vale la tanda', () => {
      perfilService.ponerGuardado(crearPerfil({ editable: true, hash: 'hash-0' }));
      service.cargar(7);
      http.expectOne(`${URL}/7`).flush(tanda);

      // Hasta releerlo no se da por caducada: manda lo que dice la API
      expect(service.propuestas()?.aplicables).toBe(true);
      http.expectOne('/api/perfil').flush(crearPerfil({ editable: true, hash: 'hash-1' }));
      expect(service.propuestas()).toEqual(tanda);
    });

    it('al entrar no se enseña una tanda vacía; recién terminada, sí', () => {
      const vacia = crearPropuestas({ propuestas: [] });
      service.cargarUltimas();
      http.expectOne(URL).flush(vacia);
      expect(service.propuestas()).toBeNull();

      service.cargar(7);
      http.expectOne(`${URL}/7`).flush(vacia);
      expect(service.propuestas()).toEqual(vacia);
    });

    it('al entrar, una última ilegible (409 «SinPropuestas») no da error', () => {
      service.cargarUltimas();
      conflicto(URL, 'SinPropuestas', 'No se pueden leer las propuestas.');

      expect(service.error()).toBeNull();
      expect(service.propuestas()).toBeNull();
    });

    it('la de una ejecución recién terminada se enseña aunque su id estuviera descartado', () => {
      localStorage.setItem(CLAVE_DESCARTADAS, '7');
      service.cargar(7);
      http.expectOne(`${URL}/7`).flush(tanda);

      expect(service.propuestas()).toEqual(tanda);
    });

    it('no avisa de una tanda que no queda a la vista (ya guardada)', () => {
      const alLeer = vi.fn();
      service.cargar(7, alLeer);
      http
        .expectOne(`${URL}/7`)
        .flush(crearPropuestas({ aplicadas: [1], fechaAplicadas: '2026-12-04T11:00:00Z' }));

      expect(alLeer).not.toHaveBeenCalled();
    });

    it('avisa cuando llegan las de una ejecución, y no si fallan', () => {
      const alLeer = vi.fn();
      service.cargar(7, alLeer);
      http.expectOne(`${URL}/7`).flush(tanda);
      expect(alLeer).toHaveBeenCalledWith(tanda);

      service.cargar(8, alLeer);
      conflicto(`${URL}/8`, 'SinPropuestas', 'No.');
      expect(alLeer).toHaveBeenCalledTimes(1);
    });

    it('si el perfil se guarda en la página después de leerlas, dejan de poder guardarse', () => {
      perfilService.ponerGuardado(crearPerfil({ editable: true, hash: 'hash-1' }));
      conTanda(1);
      expect(service.propuestas()?.aplicables).toBe(true);

      perfilService.ponerGuardado(crearPerfil({ editable: true, hash: 'hash-9' }));

      expect(service.propuestas()).toMatchObject({
        aplicables: false,
        perfilCambiado: true,
        motivoNoAplicables: MOTIVO_PERFIL_CAMBIADO,
      });
      guardar();
      http.expectNone(URL_APLICAR);
    });

    it('recién terminada se enseña aunque el perfil haya cambiado (con el porqué)', () => {
      const cambiado = crearPropuestas({
        perfilCambiado: true,
        aplicables: false,
        motivoNoAplicables: 'El perfil ha cambiado.',
      });
      service.cargar(7);
      http.expectOne(`${URL}/7`).flush(cambiado);

      expect(service.propuestas()).toEqual(cambiado);
    });

    it('el 409 «SinPropuestas» y el 404 de una ejecución dejan su mensaje', () => {
      service.cargar(7);
      conflicto(`${URL}/7`, 'SinPropuestas', 'No se han podido leer las propuestas.');
      expect(service.error()).toBe('No se han podido leer las propuestas.');

      service.cargar(8);
      http
        .expectOne(`${URL}/8`)
        .flush({ detail: 'No hay propuestas.' }, { status: 404, statusText: 'Not Found' });
      expect(service.error()).toBe('No hay propuestas.');
    });

    it('olvidar quita la tanda y los errores', () => {
      conTanda(1);
      service.olvidar();

      expect(service.propuestas()).toBeNull();
      expect(service.error()).toBeNull();
      expect(service.errorGuardar()).toBeNull();
    });
  });

  describe('marcar y descartar', () => {
    it('marca y desmarca una a una; otra tanda empieza sin marcar', () => {
      conTanda(1, 3);
      service.marcar(3, false);
      expect([...service.marcadas()]).toEqual([1]);

      service.cargar(8);
      http.expectOne(`${URL}/8`).flush({ ...tanda, ejecucionId: 8 });
      expect(service.marcadas().size).toBe(0);
    });

    it('descartar todas las quita y no vuelven al entrar otra vez', () => {
      conTanda(1);
      service.descartar();

      expect(service.propuestas()).toBeNull();
      expect(localStorage.getItem(CLAVE_DESCARTADAS)).toBe('7');

      service.cargarUltimas();
      http.expectOne(URL).flush(tanda);
      expect(service.propuestas()).toBeNull();
    });

    it('deshacer el descarte las repone con lo marcado y las vuelve a enseñar al entrar', () => {
      conTanda(1, 3);
      service.descartar();
      service.recuperarDescartadas();

      expect(service.propuestas()).toEqual(tanda);
      expect([...service.marcadas()]).toEqual([1, 3]);
      expect(localStorage.getItem(CLAVE_DESCARTADAS)).toBeNull();
      // Solo una vez
      service.olvidar();
      service.recuperarDescartadas();
      expect(service.propuestas()).toBeNull();
    });

    it('al volver a la página, «Deshacer» sigue funcionando si se olvida conservando lo descartado', () => {
      conTanda(1);
      service.descartar();
      service.olvidar(true);
      service.recuperarDescartadas();
      expect(service.propuestas()).toEqual(tanda);

      service.descartar();
      service.olvidar();
      service.recuperarDescartadas();
      expect(service.propuestas()).toBeNull();
    });

    it('marcar quita el error del último intento de guardar', () => {
      conTanda(1);
      guardar();
      conflicto(URL_APLICAR, 'PerfilOcupado', 'Ocupado.');
      service.marcar(2, true);
      expect(service.errorGuardar()).toBeNull();
    });
  });

  describe('guardar', () => {
    const guardado = crearPerfil({ editable: true, hash: 'hash-2' });

    it('sin nada marcado no manda nada', () => {
      conTanda();
      guardar();
      http.expectNone(URL_APLICAR);
    });

    it('una parte: manda el hash y los id marcados; el perfil pasa a PerfilService', () => {
      conTanda(3, 1);
      const resultado = guardar();
      expect(service.guardando()).toBe(true);
      // Un doble clic no manda otra
      guardar();

      const peticion = http.expectOne(URL_APLICAR);
      expect(peticion.request.method).toBe('POST');
      expect(peticion.request.body).toEqual({ hash: 'hash-1', ids: [1, 3] });
      peticion.flush({ ...guardado, aviso: 'Otro programa lo ha tocado después.' });

      expect(resultado.perfil?.hash).toBe('hash-2');
      expect(perfilService.perfil()?.hash).toBe('hash-2');
      expect(perfilService.aviso()).toBe('Otro programa lo ha tocado después.');
      expect(service.propuestas()).toBeNull();
      expect(service.guardando()).toBe(false);
    });

    it('todas: manda todos los id', () => {
      conTanda(1, 2, 3);
      guardar();
      const peticion = http.expectOne(URL_APLICAR);
      expect(peticion.request.body.ids).toEqual([1, 2, 3]);
      peticion.flush(guardado);
    });

    it('un 400 enseña lo que dice de la sección y la línea, y conserva lo marcado', () => {
      conTanda(1, 2);
      const resultado = guardar();
      http.expectOne(URL_APLICAR).flush(
        {
          detail: 'Mal.',
          errors: { ids: ['En «Filtros de búsqueda», la línea 6 («## Go») sería un título.'] },
        },
        { status: 400, statusText: 'Bad Request' },
      );

      expect(resultado.error?.estado).toBe(400);
      expect(service.errorGuardar()).toBe(
        'En «Filtros de búsqueda», la línea 6 («## Go») sería un título.',
      );
      expect([...service.marcadas()]).toEqual([1, 2]);
      expect(service.propuestas()).toEqual(tanda);
    });

    describe('las que chocan (propuestasEnConflicto)', () => {
      function chocan(ids?: number[]): void {
        http
          .expectOne(URL_APLICAR)
          .flush(
            { detail: 'No caben juntas.', ...(ids ? { propuestasEnConflicto: ids } : {}) },
            { status: 400, statusText: 'Bad Request' },
          );
      }

      it('un 400 con ellas las apunta, con el mensaje general', () => {
        conTanda(1, 2, 3);
        guardar();
        chocan([1, 3]);

        expect([...service.enConflicto()]).toEqual([1, 3]);
        expect(service.errorGuardar()).toBe('No caben juntas.');
      });

      it('un 400 sin ellas (id inexistente o repetido) no apunta ninguna, aunque el anterior sí', () => {
        conTanda(1, 2);
        guardar();
        chocan([1, 2]);
        expect(service.enConflicto().size).toBe(2);
        guardar();
        chocan();
        expect(service.enConflicto().size).toBe(0);
      });

      it('cambiar lo marcado, volver a guardar u otra tanda las quita', () => {
        conTanda(1, 2);
        guardar();
        chocan([1, 2]);
        service.marcar(2, false);
        expect(service.enConflicto().size).toBe(0);

        guardar();
        chocan([1]);
        guardar();
        expect(service.enConflicto().size).toBe(0);
        chocan([1]);

        service.cargar(8);
        http.expectOne(`${URL}/8`).flush({ ...tanda, ejecucionId: 8 });
        expect(service.enConflicto().size).toBe(0);
      });
    });

    it('perfil cambiado: vuelve a leer perfil y propuestas sin borrar el mensaje', () => {
      conTanda(1);
      guardar();
      conflicto(URL_APLICAR, 'PerfilCambiado', 'El perfil ha cambiado desde que se leyó.');

      http.expectOne('/api/perfil').flush(guardado);
      const ya = crearPropuestas({
        perfilCambiado: true,
        aplicables: false,
        motivoNoAplicables: 'El perfil ya no es el que leyó Claude.',
      });
      http.expectOne(`${URL}/7`).flush(ya);

      expect(service.errorGuardar()).toBe('El perfil ha cambiado desde que se leyó.');
      expect(service.propuestas()?.aplicables).toBe(false);
      expect(perfilService.perfil()?.hash).toBe('hash-2');
    });

    it('ya guardadas: vuelve a leerlas, ya no se enseñan y el mensaje sigue', () => {
      conTanda(1);
      guardar();
      conflicto(URL_APLICAR, 'PropuestasYaAplicadas', 'Estas propuestas ya se guardaron.');
      http.expectOne('/api/perfil').flush(guardado);
      http
        .expectOne(`${URL}/7`)
        .flush(crearPropuestas({ aplicadas: [1], fechaAplicadas: '2026-12-04T11:00:00Z' }));

      expect(service.propuestas()).toBeNull();
      expect(service.errorGuardar()).toBe('Estas propuestas ya se guardaron.');
    });

    it('guardado sin comprobar: no es un error, es el aviso del perfil, que se vuelve a leer', () => {
      conTanda(1);
      guardar();
      conflicto(URL_APLICAR, 'GuardadoSinComprobar', 'Se ha guardado, pero no se ha comprobado.');
      http.expectOne('/api/perfil').flush(guardado);

      expect(service.errorGuardar()).toBeNull();
      expect(service.propuestas()).toBeNull();
      expect(perfilService.aviso()).toBe('Se ha guardado, pero no se ha comprobado.');
    });

    it('sin propuestas: se quitan y queda el mensaje', () => {
      conTanda(1);
      guardar();
      conflicto(URL_APLICAR, 'SinPropuestas', 'Ya no se pueden leer.');

      expect(service.propuestas()).toBeNull();
      expect(service.errorGuardar()).toBe('Ya no se pueden leer.');
    });

    it('ocupado, no guardable o 403: se conserva todo para volver a probar', () => {
      for (const [estado, codigo, detail] of [
        [409, 'PerfilOcupado', 'Claude está usando el perfil.'],
        [409, 'PerfilNoGuardable', 'El archivo es de solo lectura.'],
        [403, null, 'Solo desde el PC.'],
      ] as const) {
        conTanda(1);
        guardar();
        http
          .expectOne(URL_APLICAR)
          .flush(codigo ? { detail, codigo } : { detail }, { status: estado, statusText: 'No' });

        expect(service.errorGuardar()).toBe(detail);
        expect(service.propuestas()).toEqual(tanda);
        expect([...service.marcadas()]).toEqual([1]);
      }
    });

    it('un 404 (la ejecución ya no existe) quita la tanda', () => {
      conTanda(1);
      guardar();
      http
        .expectOne(URL_APLICAR)
        .flush({ detail: 'Ya no se encuentran.' }, { status: 404, statusText: 'Not Found' });

      expect(service.propuestas()).toBeNull();
      expect(service.errorGuardar()).toBe('Ya no se encuentran.');
    });

    it('al volver a guardar se quita el error anterior', () => {
      conTanda(1);
      guardar();
      conflicto(URL_APLICAR, 'PerfilOcupado', 'Ocupado.');
      guardar();
      expect(service.errorGuardar()).toBeNull();
      http.expectOne(URL_APLICAR).flush(guardado);
    });
  });
});
