import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ErrorApi } from '../../core/interfaces/error-api.interface';
import {
  crearDetalleRastreo,
  crearOferta,
  crearRastreo,
  crearResultadoEscaneo,
} from '../utils/rastreo-de-prueba';
import { CLAVE_TAREA_ABIERTA, RastreosService } from './rastreos.service';

describe('RastreosService', () => {
  let service: RastreosService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(RastreosService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    sessionStorage.clear();
  });

  /** Deja abierto un rastreo con dos ofertas pendientes */
  function abrirRastreo(): void {
    service.cargarLista();
    http.expectOne('/api/rastreos').flush([crearRastreo({ id: 1, total: 2, pendientes: 2 })]);
    http.expectOne('/api/rastreos/1').flush(
      crearDetalleRastreo({
        id: 1,
        total: 2,
        pendientes: 2,
        ofertas: [crearOferta({ id: 10 }), crearOferta({ id: 11, linea: 11 })],
      }),
    );
  }

  function oferta(id: number) {
    return service.detalle()!.ofertas.find((o) => o.id === id)!;
  }

  describe('escanear', () => {
    it('manda {} como JSON, guarda el resultado y luego pide la lista', () => {
      service.escanear();

      const peticion = http.expectOne('/api/rastreos/escanear');
      expect(peticion.request.method).toBe('POST');
      expect(peticion.request.body).toEqual({});
      expect(service.escaneando()).toBe(true);
      const resultado = crearResultadoEscaneo({ ofertasNuevas: 3 });
      peticion.flush(resultado);

      expect(service.escaneando()).toBe(false);
      expect(service.resultado()).toEqual(resultado);
      http.expectOne('/api/rastreos').flush([]);
      expect(service.rastreos()).toEqual([]);
      expect(service.detalle()).toBeNull();
    });

    it('si falla, deja el mensaje y pide la lista igual', () => {
      service.escanear();
      http
        .expectOne('/api/rastreos/escanear')
        .flush(
          { detail: 'No se encuentra la carpeta Curriculum.' },
          { status: 409, statusText: 'Conflict' },
        );

      expect(service.errorEscaneo()).toBe('No se encuentra la carpeta Curriculum.');
      expect(service.escaneando()).toBe(false);
      http.expectOne('/api/rastreos').flush([]);
    });
  });

  describe('cargarLista', () => {
    it('abre el más reciente (el primero de la lista)', () => {
      service.cargarLista();
      http
        .expectOne('/api/rastreos')
        .flush([crearRastreo({ id: 5, fecha: '2026-11-06' }), crearRastreo({ id: 4 })]);

      expect(service.seleccionado()).toBe(5);
      http.expectOne('/api/rastreos/5').flush(crearDetalleRastreo({ id: 5 }));
      expect(service.detalle()?.id).toBe(5);
      expect(service.cargando()).toBe(false);
    });

    it('si se estaba viendo otro que sigue en la lista, se queda en ese', () => {
      service.seleccionar(4);
      http.expectOne('/api/rastreos/4').flush(crearDetalleRastreo({ id: 4 }));

      service.cargarLista();
      http.expectOne('/api/rastreos').flush([crearRastreo({ id: 5 }), crearRastreo({ id: 4 })]);

      expect(service.seleccionado()).toBe(4);
      http.expectOne('/api/rastreos/4').flush(crearDetalleRastreo({ id: 4 }));
    });

    it('con un rastreo que abrir, pasa a ese aunque se estuviera viendo otro', () => {
      service.seleccionar(4);
      http.expectOne('/api/rastreos/4').flush(crearDetalleRastreo({ id: 4 }));

      service.escanear(6);
      http.expectOne('/api/rastreos/escanear').flush(crearResultadoEscaneo());
      http
        .expectOne('/api/rastreos')
        .flush([crearRastreo({ id: 6 }), crearRastreo({ id: 5 }), crearRastreo({ id: 4 })]);

      expect(service.seleccionado()).toBe(6);
      http.expectOne('/api/rastreos/6').flush(crearDetalleRastreo({ id: 6 }));
    });

    it('si el que hay que abrir no está en la lista, se queda en el que se estaba viendo', () => {
      service.seleccionar(4);
      http.expectOne('/api/rastreos/4').flush(crearDetalleRastreo({ id: 4 }));

      service.cargarLista(9);
      http.expectOne('/api/rastreos').flush([crearRastreo({ id: 5 }), crearRastreo({ id: 4 })]);

      expect(service.seleccionado()).toBe(4);
      http.expectOne('/api/rastreos/4').flush(crearDetalleRastreo({ id: 4 }));
    });

    it('un error deja el mensaje', () => {
      service.cargarLista();
      http.expectOne('/api/rastreos').flush(null, { status: 500, statusText: 'Error' });

      expect(service.error()).toContain('error inesperado');
      expect(service.cargando()).toBe(false);
    });
  });

  describe('abrir', () => {
    it('con la lista aún en camino, lo abre al llegar en vez del que se estaba viendo', () => {
      service.seleccionar(4);
      http.expectOne('/api/rastreos/4').flush(crearDetalleRastreo({ id: 4 }));
      service.escanear();

      expect(service.abrir(6)).toBe(true);
      http.expectOne('/api/rastreos/escanear').flush(crearResultadoEscaneo());
      expect(service.abrir(6)).toBe(true);
      http.expectOne('/api/rastreos').flush([crearRastreo({ id: 6 }), crearRastreo({ id: 4 })]);

      expect(service.seleccionado()).toBe(6);
      http.expectOne('/api/rastreos/6').flush(crearDetalleRastreo({ id: 6 }));
    });

    it('con la lista ya cargada, lo abre al momento; si no está en ella, no hace nada', () => {
      service.cargarLista();
      http.expectOne('/api/rastreos').flush([crearRastreo({ id: 6 }), crearRastreo({ id: 4 })]);
      http.expectOne('/api/rastreos/6').flush(crearDetalleRastreo({ id: 6 }));

      expect(service.abrir(9)).toBe(false);
      expect(service.seleccionado()).toBe(6);
      // Ya abierto: lo da por abierto sin volver a pedirlo
      expect(service.abrir(6)).toBe(true);

      expect(service.abrir(4)).toBe(true);
      expect(service.seleccionado()).toBe(4);
      http.expectOne('/api/rastreos/4').flush(crearDetalleRastreo({ id: 4 }));

      // Lo pedido para una lista anterior no se queda para la siguiente
      service.cargarLista();
      http.expectOne('/api/rastreos').flush([crearRastreo({ id: 9 }), crearRastreo({ id: 4 })]);
      expect(service.seleccionado()).toBe(4);
      http.expectOne('/api/rastreos/4').flush(crearDetalleRastreo({ id: 4 }));
    });

    it('si la lista falla, lo pedido no se queda para la siguiente', () => {
      service.seleccionar(4);
      http.expectOne('/api/rastreos/4').flush(crearDetalleRastreo({ id: 4 }));
      service.cargarLista();
      service.abrir(6);
      http.expectOne('/api/rastreos').flush(null, { status: 500, statusText: 'Error' });

      service.cargarLista();
      http.expectOne('/api/rastreos').flush([crearRastreo({ id: 6 }), crearRastreo({ id: 4 })]);

      expect(service.seleccionado()).toBe(4);
      http.expectOne('/api/rastreos/4').flush(crearDetalleRastreo({ id: 4 }));
    });

    it('recuerda la tarea de Claude cuyo rastreo ya se ha abierto', () => {
      expect(service.tareaYaAbierta(7)).toBe(false);

      service.apuntarTareaAbierta(7);

      expect(service.tareaYaAbierta(7)).toBe(true);
      expect(service.tareaYaAbierta(8)).toBe(false);
    });

    it('la recuerda tras una recarga de la pestaña (sessionStorage)', () => {
      service.apuntarTareaAbierta(7);
      expect(sessionStorage.getItem(CLAVE_TAREA_ABIERTA)).toBe('7');

      // Como tras un F5: otra instancia del servicio, la misma sesión
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({
        providers: [provideHttpClient(), provideHttpClientTesting()],
      });
      http = TestBed.inject(HttpTestingController);
      const recargado = TestBed.inject(RastreosService);

      expect(recargado.tareaYaAbierta(7)).toBe(true);
    });

    it('si lo guardado no es un id, no recuerda ninguna', () => {
      sessionStorage.setItem(CLAVE_TAREA_ABIERTA, 'abc');
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({
        providers: [provideHttpClient(), provideHttpClientTesting()],
      });
      http = TestBed.inject(HttpTestingController);

      expect(TestBed.inject(RastreosService).tareaYaAbierta(Number.NaN)).toBe(false);
    });
  });

  describe('seleccionar', () => {
    it('quita al momento las ofertas del rastreo anterior', () => {
      abrirRastreo();

      service.seleccionar(2);

      expect(service.detalle()).toBeNull();
      http.expectOne('/api/rastreos/2').flush(crearDetalleRastreo({ id: 2 }));
      expect(service.detalle()?.id).toBe(2);
    });
  });

  describe('detectar', () => {
    it('la marca en el tablero al momento y luego pone la que devuelve la API', () => {
      abrirRastreo();
      let candidaturaId: number | undefined;

      service.detectar(oferta(10)).subscribe((r) => (candidaturaId = r.candidaturaId));

      expect(oferta(10).estado).toBe('Convertida');
      expect(service.ocupadas().has(10)).toBe(true);
      expect(service.detalle()?.pendientes).toBe(1);
      expect(service.rastreos()[0].pendientes).toBe(1);

      const peticion = http.expectOne('/api/rastreos/ofertas/10/detectar');
      expect(peticion.request.method).toBe('POST');
      expect(peticion.request.body).toEqual({});
      peticion.flush({
        oferta: crearOferta({ id: 10, estado: 'Convertida', candidaturaId: 33 }),
        candidaturaId: 33,
        yaExistia: false,
      });

      expect(candidaturaId).toBe(33);
      expect(oferta(10).candidaturaId).toBe(33);
      expect(service.ocupadas().has(10)).toBe(false);
    });

    it('si falla, la oferta vuelve a como estaba y llega el ErrorApi', () => {
      abrirRastreo();
      let error: ErrorApi | undefined;

      service.detectar(oferta(10)).subscribe({ error: (e: ErrorApi) => (error = e) });
      http
        .expectOne('/api/rastreos/ofertas/10/detectar')
        .flush(null, { status: 0, statusText: '' });

      expect(error?.estado).toBe(0);
      expect(oferta(10).estado).toBe('Pendiente');
      expect(service.rastreos()[0].pendientes).toBe(2);
      expect(service.ocupadas().has(10)).toBe(false);
    });

    it('un doble clic solo manda una petición', () => {
      abrirRastreo();
      const pendiente = oferta(10);

      service.detectar(pendiente).subscribe();
      service.detectar(pendiente).subscribe();

      http.expectOne('/api/rastreos/ofertas/10/detectar').flush({
        oferta: crearOferta({ id: 10, estado: 'Convertida', candidaturaId: 33 }),
        candidaturaId: 33,
        yaExistia: false,
      });
    });

    it('si ya se está viendo otro rastreo, no lo toca', () => {
      abrirRastreo();
      const pendiente = oferta(10);
      service.seleccionar(2);
      http.expectOne('/api/rastreos/2').flush(crearDetalleRastreo({ id: 2, ofertas: [] }));

      service.detectar(pendiente).subscribe();
      http.expectOne('/api/rastreos/ofertas/10/detectar').flush({
        oferta: crearOferta({ id: 10, estado: 'Convertida', candidaturaId: 33 }),
        candidaturaId: 33,
        yaExistia: false,
      });

      expect(service.detalle()?.id).toBe(2);
      expect(service.detalle()?.ofertas).toEqual([]);
    });
  });

  describe('ignorar', () => {
    it('la pliega al momento y se queda con la que devuelve la API', () => {
      abrirRastreo();

      service.ignorar(oferta(11)).subscribe();

      expect(oferta(11).estado).toBe('Ignorada');
      const respuesta = crearOferta({
        id: 11,
        linea: 11,
        estado: 'Ignorada',
        fechaEstado: '2026-11-08T10:00:00Z',
      });
      http.expectOne('/api/rastreos/ofertas/11/ignorar').flush(respuesta);
      expect(oferta(11)).toEqual(respuesta);
    });

    it('un 409 la deja como estaba', () => {
      abrirRastreo();
      let error: ErrorApi | undefined;

      service.ignorar(oferta(11)).subscribe({ error: (e: ErrorApi) => (error = e) });
      http
        .expectOne('/api/rastreos/ofertas/11/ignorar')
        .flush(
          { detail: 'Esta oferta ya está en el tablero.' },
          { status: 409, statusText: 'Conflict' },
        );

      expect(error?.mensaje).toBe('Esta oferta ya está en el tablero.');
      expect(oferta(11).estado).toBe('Pendiente');
    });
  });
});
