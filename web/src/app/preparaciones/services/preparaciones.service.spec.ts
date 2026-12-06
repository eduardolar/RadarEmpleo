import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { INTERVALO_SEGUIMIENTO_MS } from '../../agentes/services/agentes.service';
import { crearDetalle } from '../../candidaturas/utils/candidatura-de-prueba';
import { ErrorApi } from '../../core/interfaces/error-api.interface';
import { SistemaService } from '../../core/services/sistema.service';
import { crearSistemaInfo } from '../../core/utils/sistema-de-prueba';
import {
  EstadoPreparacion,
  OpcionesPreparacion,
  Preparacion,
  PrepararCandidatura,
} from '../interfaces/preparacion.interface';
import { crearOpciones, crearPreparacion } from '../utils/preparacion-de-prueba';
import { PreparacionesService } from './preparaciones.service';

const URL_PREPARACIONES = '/api/preparaciones';
const URL_DE_CANDIDATURA = '/api/candidaturas/12/preparaciones';
const PEDIDO: PrepararCandidatura = {
  rutaCvPartida: 'Candidaturas/Semana 2026-11-23 (23-29 nov)/CV_Ejemplo_Persona_NET_Acme.docx',
  stack: 'NET',
  conCarta: true,
};

describe('PreparacionesService', () => {
  let service: PreparacionesService;
  let http: HttpTestingController;

  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(PreparacionesService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  function conInfo(agentesDisponibles: boolean): void {
    TestBed.inject(SistemaService).cargarInfo();
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles }));
  }

  /** Pide una preparación y responde con la dada (en cola, por defecto) */
  function preparar(preparacion = crearPreparacion()): void {
    service.preparar(preparacion.candidaturaId, PEDIDO).subscribe();
    http
      .expectOne(`/api/candidaturas/${preparacion.candidaturaId}/preparaciones`)
      .flush(preparacion, { status: 202, statusText: 'Accepted' });
  }

  function seguimiento(id = 1): ReturnType<HttpTestingController['expectOne']> {
    return http.expectOne(`${URL_PREPARACIONES}/${id}`);
  }

  function ninguno(id = 1): void {
    expect(http.match(`${URL_PREPARACIONES}/${id}`)).toEqual([]);
  }

  function ponerVisibilidad(estado: DocumentVisibilityState): void {
    vi.spyOn(document, 'visibilityState', 'get').mockReturnValue(estado);
    document.dispatchEvent(new Event('visibilitychange'));
  }

  /** La preparación tal como queda tras `segundos` desde la de prueba (fechaEstado posterior) */
  function despues(segundos: number, cambios: Partial<Preparacion>): Preparacion {
    const fecha = new Date(Date.parse('2026-12-01T10:00:00Z') + segundos * 1000).toISOString();
    return crearPreparacion({ fechaEstado: fecha, ...cambios });
  }

  describe('sin agentes disponibles', () => {
    it('no pide nada: opciones y preparar acaban sin emitir, la lista sale vacía', () => {
      conInfo(false);
      let emitido = false;
      let lista: Preparacion[] | undefined;

      service.opciones(12).subscribe(() => (emitido = true));
      service.preparar(12, PEDIDO).subscribe(() => (emitido = true));
      service.cancelar(crearPreparacion()).subscribe(() => (emitido = true));
      service.cargarDeCandidatura(12).subscribe((l) => (lista = l));

      http.expectNone(() => true);
      expect(emitido).toBe(false);
      expect(lista).toEqual([]);
      expect(service.disponibles()).toBe(false);
    });

    it('tampoco si /api/sistema/info todavía no ha contestado', () => {
      service.preparar(12, PEDIDO).subscribe();

      http.expectNone(() => true);
    });

    it('en la demo pide las de la candidatura para verlas, pero no deja preparar ni tocarlas', () => {
      TestBed.inject(SistemaService).cargarInfo();
      http
        .expectOne('/api/sistema/info')
        .flush(crearSistemaInfo({ modo: 'Demo', verPreparaciones: true }));
      let lista: Preparacion[] | undefined;
      let emitido = false;
      const conFallos = crearPreparacion({ estado: 'ConFallos' });

      service.cargarDeCandidatura(12).subscribe((l) => (lista = l));
      http.expectOne('/api/candidaturas/12/preparaciones').flush([conFallos]);
      service.preparar(12, PEDIDO).subscribe(() => (emitido = true));
      service.reintentar(conFallos).subscribe(() => (emitido = true));

      http.expectNone(() => true);
      expect(lista).toEqual([conFallos]);
      expect(service.ultimaDe(12)).toEqual(conFallos);
      expect(emitido).toBe(false);
      expect(service.disponibles()).toBe(false);
    });
  });

  describe('opciones', () => {
    beforeEach(() => conInfo(true));

    it('GET a las opciones de la candidatura', () => {
      let opciones: OpcionesPreparacion | undefined;
      const respuesta = crearOpciones();

      service.opciones(12).subscribe((o) => (opciones = o));

      const peticion = http.expectOne(`${URL_DE_CANDIDATURA}/opciones`);
      expect(peticion.request.method).toBe('GET');
      peticion.flush(respuesta);
      expect(opciones).toEqual(respuesta);
    });

    it('un 403 llega como ErrorApi y deja disponibles a false', () => {
      let error: ErrorApi | undefined;

      service.opciones(12).subscribe({ error: (e: ErrorApi) => (error = e) });
      http
        .expectOne(`${URL_DE_CANDIDATURA}/opciones`)
        .flush({ detail: 'Solo desde el PC.' }, { status: 403, statusText: 'Forbidden' });

      expect(error).toEqual({
        estado: 403,
        mensaje: 'Solo desde el PC.',
        errores: {},
        detalle: 'Solo desde el PC.',
      });
      expect(service.disponibles()).toBe(false);
    });
  });

  describe('preparar y operar', () => {
    beforeEach(() => conInfo(true));

    it('preparar: POST con el pedido, la registra y la sigue', () => {
      let creada: Preparacion | undefined;
      const preparacion = crearPreparacion({ id: 3 });

      service.preparar(12, PEDIDO).subscribe((p) => (creada = p));
      // Un doble clic: la segunda no se manda mientras la primera espera a la API
      service.preparar(12, PEDIDO).subscribe();

      const peticion = http.expectOne(URL_DE_CANDIDATURA);
      expect(peticion.request.method).toBe('POST');
      expect(peticion.request.body).toEqual(PEDIDO);
      peticion.flush(preparacion, { status: 202, statusText: 'Accepted' });

      expect(creada).toEqual(preparacion);
      expect(service.preparaciones().get(3)).toEqual(preparacion);
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      seguimiento(3).flush(crearPreparacion({ id: 3, estado: 'Lista' }));
    });

    it('un 409 (ya hay una en marcha, sin análisis…) llega como ErrorApi y no cambia nada', () => {
      let error: ErrorApi | undefined;

      service.preparar(12, PEDIDO).subscribe({ error: (e: ErrorApi) => (error = e) });
      http
        .expectOne(URL_DE_CANDIDATURA)
        .flush(
          { detail: 'Ya hay una preparación en marcha.' },
          { status: 409, statusText: 'Conflict' },
        );

      expect(error?.mensaje).toBe('Ya hay una preparación en marcha.');
      expect(service.disponibles()).toBe(true);
      expect(service.preparaciones().size).toBe(0);
    });

    it.each([
      ['cancelar', 'cancelar', 'Redactando', { estado: 'Cancelada', paso: 1 }],
      ['reintentar', 'reintentar', 'ConFallos', { estado: 'Corrigiendo', paso: 6, vuelta: 3 }],
      [
        'usarIgualmente',
        'usar-igualmente',
        'ConFallos',
        { estado: 'Lista', paso: 5, veredicto: 'Corregir', aceptadaPorEduardo: true },
      ],
      [
        'volverARevisar',
        'volver-a-revisar',
        'Lista',
        { estado: 'Revisando', paso: 3, revisandoOtraVez: true },
      ],
    ] as const)('%s: POST con {} a /%s', (metodo, ruta, antes, respuesta) => {
      const preparacion = crearPreparacion({ id: 5, estado: antes });
      const despuesDeOperar = despues(10, { id: 5, ...respuesta });

      service[metodo](preparacion).subscribe();

      const peticion = http.expectOne(`${URL_PREPARACIONES}/5/${ruta}`);
      expect(peticion.request.method).toBe('POST');
      expect(peticion.request.body).toEqual({});
      expect(service.ocupada(5)).toBe(true);
      peticion.flush(despuesDeOperar);
      expect(service.ocupada(5)).toBe(false);
      expect(service.preparaciones().get(5)).toEqual(despuesDeOperar);
      if (despuesDeOperar.activa) {
        vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
        seguimiento(5).flush(despues(20, { id: 5, estado: 'Lista' }));
      }
    });

    it('usar igualmente una ConFallos (que ya no se sigue) avisa por terminada$ una vez', () => {
      const terminadas: Preparacion[] = [];
      service.terminada$.subscribe((p) => terminadas.push(p));
      service.cargarDeCandidatura(12).subscribe();
      const conFallos = crearPreparacion({ estado: 'ConFallos', paso: 5, vuelta: 2 });
      http.expectOne(URL_DE_CANDIDATURA).flush([conFallos]);
      expect(terminadas).toEqual([]);

      service.usarIgualmente(conFallos).subscribe();
      const lista = despues(10, { estado: 'Lista', paso: 5, aceptadaPorEduardo: true });
      http.expectOne(`${URL_PREPARACIONES}/1/usar-igualmente`).flush(lista);

      expect(terminadas).toEqual([lista]);
      service.cargarDeCandidatura(12).subscribe();
      http.expectOne(URL_DE_CANDIDATURA).flush([lista]);
      expect(terminadas).toEqual([lista]);
    });

    /** Pide «Volver a revisar» de una Lista y deja la respuesta: ya se sigue */
    function revisarOtraVez(): Preparacion {
      const lista = crearPreparacion({ estado: 'Lista', paso: 2, puedeVolverARevisar: true });
      service.volverARevisar(lista).subscribe();
      const revisando = despues(5, { estado: 'Revisando', paso: 3, revisandoOtraVez: true });
      http.expectOne(`${URL_PREPARACIONES}/1/volver-a-revisar`).flush(revisando);
      return revisando;
    }

    it('una «Volver a revisar» que cancela Eduardo acaba como cancelada', () => {
      const terminadas: Preparacion[] = [];
      service.terminada$.subscribe((p) => terminadas.push(p));
      const revisando = revisarOtraVez();

      service.cancelar(revisando).subscribe();
      const deVuelta = despues(9, { estado: 'Lista', paso: 3, revisionCancelada: true });
      http.expectOne(`${URL_PREPARACIONES}/1/cancelar`).flush(deVuelta);

      expect(terminadas).toEqual([deVuelta]);
      expect(service.finDeRevision(deVuelta)).toBe('cancelada');
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS * 2);
      ninguno();
    });

    it.each([
      [{ estado: 'Lista', avisoRevision: 'Claude no ha respondido a tiempo.' }, 'noSalio'],
      [{ estado: 'Lista', veredicto: 'Lista' }, 'lista'],
      [{ estado: 'ConFallos', veredicto: 'Corregir' }, 'conFallos'],
      [{ estado: 'Error', estadoAlFallar: 'Lista' }, null],
    ] as const)('lo que trae el seguimiento al acabar (%o) es %s', (cambios, fin) => {
      const terminadas: Preparacion[] = [];
      service.terminada$.subscribe((p) => terminadas.push(p));
      revisarOtraVez();

      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      const acabada = despues(30, { paso: 3, ...cambios });
      seguimiento().flush(acabada);

      expect(terminadas).toEqual([acabada]);
      expect(service.finDeRevision(acabada)).toBe(fin);
    });

    it('quedarse así una ConFallos que aún trae el aviso de una revisión vieja no acaba ninguna revisión', () => {
      const terminadas: Preparacion[] = [];
      service.terminada$.subscribe((p) => terminadas.push(p));
      const conFallos = crearPreparacion({ estado: 'ConFallos', paso: 3, avisoRevision: 'Falló.' });

      service.usarIgualmente(conFallos).subscribe();
      const lista = despues(10, { estado: 'Lista', paso: 3, avisoRevision: 'Falló.' });
      http.expectOne(`${URL_PREPARACIONES}/1/usar-igualmente`).flush(lista);

      expect(terminadas).toEqual([lista]);
      expect(service.finDeRevision(lista)).toBeNull();
    });

    it('un 409 PreparacionNoRevisable vuelve a pedir la preparación y las de su candidatura', () => {
      const lista = crearPreparacion({ estado: 'Lista', paso: 2, puedeVolverARevisar: true });
      let error: ErrorApi | undefined;
      service.volverARevisar(lista).subscribe({ error: (e: ErrorApi) => (error = e) });
      http
        .expectOne(`${URL_PREPARACIONES}/1/volver-a-revisar`)
        .flush({ codigo: 'PreparacionNoRevisable' }, { status: 409, statusText: 'Conflict' });

      expect(error?.codigo).toBe('PreparacionNoRevisable');
      seguimiento().flush(lista);
      const nueva = crearPreparacion({ id: 2, estado: 'Redactando', paso: 1 });
      http.expectOne(URL_DE_CANDIDATURA).flush([nueva, lista]);
      expect(service.ultimaDe(12)).toEqual(nueva);
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      seguimiento(2).flush(despues(5, { id: 2, estado: 'Cancelada' }));
    });

    it('cancelar una que se sigue avisa por terminada$ una sola vez', () => {
      const terminadas: Preparacion[] = [];
      service.terminada$.subscribe((p) => terminadas.push(p));
      preparar();

      service.cancelar(crearPreparacion()).subscribe();
      const cancelada = despues(3, { estado: 'Cancelada' });
      http.expectOne(`${URL_PREPARACIONES}/1/cancelar`).flush(cancelada);

      expect(terminadas).toEqual([cancelada]);
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS * 2);
      ninguno();
    });

    it('con un 409 (la ha cambiado otra pestaña) da el error y vuelve a pedir la preparación', () => {
      const terminadas: Preparacion[] = [];
      let error: ErrorApi | undefined;
      service.terminada$.subscribe((p) => terminadas.push(p));
      service.cargarDeCandidatura(12).subscribe();
      const conFallos = crearPreparacion({ estado: 'ConFallos', paso: 5, vuelta: 2 });
      http.expectOne(URL_DE_CANDIDATURA).flush([conFallos]);

      // La otra pestaña ya la ha usado igualmente: aquí todavía se ve ConFallos
      service.reintentar(conFallos).subscribe({ error: (e: ErrorApi) => (error = e) });
      http
        .expectOne(`${URL_PREPARACIONES}/1/reintentar`)
        .flush(
          { detail: 'Esta preparación ya ha terminado.' },
          { status: 409, statusText: 'Conflict' },
        );

      expect(error?.mensaje).toBe('Esta preparación ya ha terminado.');
      const lista = despues(10, { estado: 'Lista', paso: 5, aceptadaPorEduardo: true });
      const refresco = seguimiento();
      expect(refresco.request.method).toBe('GET');
      refresco.flush(lista);
      expect(service.preparaciones().get(1)).toEqual(lista);
      expect(terminadas).toEqual([lista]);
    });

    it('un 404 en usar-igualmente con la preparación en su sitio: el endpoint aún no existe', () => {
      const conFallos = crearPreparacion({ estado: 'ConFallos', vuelta: 2 });
      let error: ErrorApi | undefined;
      expect(service.usarIgualmenteDisponible()).toBe(true);

      service.usarIgualmente(conFallos).subscribe({ error: (e: ErrorApi) => (error = e) });
      http
        .expectOne(`${URL_PREPARACIONES}/1/usar-igualmente`)
        .flush(null, { status: 404, statusText: 'Not Found' });
      expect(error?.estado).toBe(404);
      seguimiento().flush(conFallos);

      expect(service.usarIgualmenteDisponible()).toBe(false);
      expect(service.preparaciones().get(1)).toEqual(conFallos);
    });

    it('un 404 al operar con la preparación ya borrada la da por perdida', () => {
      const perdidas: number[] = [];
      service.perdida$.subscribe((id) => perdidas.push(id));
      service.cargarDeCandidatura(12).subscribe();
      const conError = crearPreparacion({ estado: 'Error' });
      http.expectOne(URL_DE_CANDIDATURA).flush([conError]);

      service.reintentar(conError).subscribe({ error: () => undefined });
      http
        .expectOne(`${URL_PREPARACIONES}/1/reintentar`)
        .flush(null, { status: 404, statusText: 'Not Found' });
      seguimiento().flush(null, { status: 404, statusText: 'Not Found' });

      expect(perdidas).toEqual([1]);
      expect(service.perdidaDe(12)).toEqual(conError);
      expect(service.usarIgualmenteDisponible()).toBe(true);
    });

    describe('ya lo he corregido', () => {
      const CV = { tipo: 'CV' as const, fechaAlta: '2026-12-01T10:05:00Z' };
      const CARTA = { tipo: 'Carta' as const, fechaAlta: '2026-12-01T10:06:00Z' };
      const AVISO = { documento: 'CV' as const, tramo: null, texto: 'La fecha.' };

      it.each([
        [CV, 'cv'],
        [CARTA, 'carta'],
      ])('POST con la fechaAlta que se ve a /documentos/%#/corregido', (documento, ruta) => {
        const lista = crearPreparacion({ id: 5, estado: 'Lista', revisarAMano: [AVISO] });
        const corregida = crearPreparacion({ id: 5, estado: 'Lista', revisarAMano: [] });
        const terminadas: Preparacion[] = [];
        service.terminada$.subscribe((p) => terminadas.push(p));
        let respuesta: Preparacion | undefined;

        service.corregirDocumento(lista, documento).subscribe((p) => (respuesta = p));
        // Un doble clic no manda otra conversión mientras la primera espera a Word
        service.corregirDocumento(lista, documento).subscribe();

        const peticion = http.expectOne(`${URL_PREPARACIONES}/5/documentos/${ruta}/corregido`);
        expect(peticion.request.method).toBe('POST');
        expect(peticion.request.body).toEqual({ fechaAltaLeida: documento.fechaAlta });
        expect(service.ocupada(5)).toBe(true);
        peticion.flush(corregida);

        expect(respuesta).toEqual(corregida);
        expect(service.ocupada(5)).toBe(false);
        expect(service.preparaciones().get(5)).toEqual(corregida);
        // Sigue Lista: no es «terminar» otra vez (la ficha no repite el aviso de Lista)
        expect(terminadas).toEqual([]);
      });

      it('con un 409 da el error y vuelve a pedir la preparación', () => {
        const lista = crearPreparacion({ estado: 'Lista', revisarAMano: [AVISO] });
        let error: ErrorApi | undefined;

        service.corregirDocumento(lista, CV).subscribe({ error: (e: ErrorApi) => (error = e) });
        http
          .expectOne(`${URL_PREPARACIONES}/1/documentos/cv/corregido`)
          .flush(
            { detail: 'No está el Word.', codigo: 'DocumentoNoCorregible' },
            { status: 409, statusText: 'Conflict' },
          );

        expect(error).toMatchObject({ estado: 409, codigo: 'DocumentoNoCorregible' });
        seguimiento().flush(lista);
        expect(service.preparaciones().get(1)).toEqual(lista);
      });

      it('sin agentes disponibles no manda nada', () => {
        TestBed.inject(SistemaService).cargarInfo();
        http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles: false }));
        let emitido = false;

        service
          .corregirDocumento(crearPreparacion({ estado: 'Lista' }), CV)
          .subscribe(() => (emitido = true));

        http.expectNone(() => true);
        expect(emitido).toBe(false);
      });
    });

    it('una operación a la vez por preparación', () => {
      const preparacion = crearPreparacion({ id: 5, estado: 'Redactando' });
      let segunda = false;

      service.cancelar(preparacion).subscribe();
      service.cancelar(preparacion).subscribe(() => (segunda = true));
      service.reintentar(preparacion).subscribe(() => (segunda = true));

      http
        .expectOne(`${URL_PREPARACIONES}/5/cancelar`)
        .flush(despues(5, { id: 5, estado: 'Cancelada' }));
      http.expectNone(`${URL_PREPARACIONES}/5/reintentar`);
      expect(segunda).toBe(false);
    });

    it('reintentar una con Error la vuelve a seguir (mismo id) hasta que termina', () => {
      const terminadas: Preparacion[] = [];
      service.terminada$.subscribe((p) => terminadas.push(p));
      const conError = crearPreparacion({
        estado: 'Error',
        estadoAlFallar: 'Revisando',
        error: 'Word no ha contestado.',
      });

      service.reintentar(conError).subscribe();
      http
        .expectOne(`${URL_PREPARACIONES}/1/reintentar`)
        .flush(despues(10, { estado: 'Revisando', paso: 3 }));

      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      const lista = despues(60, { estado: 'Lista', paso: 3, veredicto: 'Lista' });
      seguimiento().flush(lista);

      expect(terminadas).toEqual([lista]);
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS * 2);
      ninguno();
    });
  });

  describe('seguimiento', () => {
    beforeEach(() => conInfo(true));

    it('pide la preparación cada 5 s mientras trabaja y para al quedar Lista', () => {
      const terminadas: Preparacion[] = [];
      service.terminada$.subscribe((p) => terminadas.push(p));
      preparar();

      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS - 1);
      ninguno();
      vi.advanceTimersByTime(1);
      const primera = seguimiento();
      expect(primera.request.method).toBe('GET');
      primera.flush(despues(3, { estado: 'Redactando', paso: 1 }));
      expect(service.preparaciones().get(1)?.estado).toBe('Redactando');

      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      seguimiento().flush(despues(8, { estado: 'Revisando', paso: 2 }));
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      seguimiento().flush(despues(13, { estado: 'Corrigiendo', paso: 3, vuelta: 1 }));
      expect(terminadas).toEqual([]);

      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      const lista = despues(18, { estado: 'Lista', paso: 4, vuelta: 1, veredicto: 'Lista' });
      seguimiento().flush(lista);

      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS * 4);
      ninguno();
      expect(terminadas).toEqual([lista]);
      expect(service.preparaciones().get(1)).toEqual(lista);
    });

    it.each<EstadoPreparacion>(['Lista', 'ConFallos', 'Error', 'Cancelada'])(
      'para en %s',
      (estado) => {
        preparar();

        vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
        seguimiento().flush(despues(5, { estado }));

        vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS * 3);
        ninguno();
      },
    );

    it('terminada$ sale una sola vez aunque se vuelva a ver en reposo', () => {
      const terminadas: Preparacion[] = [];
      service.terminada$.subscribe((p) => terminadas.push(p));
      preparar();
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      seguimiento().flush(despues(5, { estado: 'Lista' }));

      service.cargarDeCandidatura(12).subscribe();
      http.expectOne(URL_DE_CANDIDATURA).flush([despues(5, { estado: 'Lista' })]);

      expect(terminadas.length).toBe(1);
    });

    it('una respuesta vieja del seguimiento no deshace una cancelación contestada entretanto', () => {
      const terminadas: Preparacion[] = [];
      service.terminada$.subscribe((p) => terminadas.push(p));
      preparar(crearPreparacion({ id: 1 }));
      preparar(crearPreparacion({ id: 2, candidaturaId: 13 }));

      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      seguimiento(1).flush(despues(4, { id: 1, estado: 'Redactando', paso: 1 }));
      service.cancelar(crearPreparacion({ id: 1 })).subscribe();
      const cancelada = despues(6, { id: 1, estado: 'Cancelada', paso: 1 });
      http.expectOne(`${URL_PREPARACIONES}/1/cancelar`).flush(cancelada);
      seguimiento(2).flush(despues(4, { id: 2, candidaturaId: 13, estado: 'Redactando' }));

      expect(service.preparaciones().get(1)).toEqual(cancelada);
      expect(terminadas).toEqual([cancelada]);
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      ninguno(1);
      seguimiento(2).flush(despues(10, { id: 2, candidaturaId: 13, estado: 'Lista' }));
    });

    it('una lista vieja con Error no deshace un reintento contestado entretanto', () => {
      const terminadas: Preparacion[] = [];
      service.terminada$.subscribe((p) => terminadas.push(p));
      const conError = despues(10, {
        estado: 'Error',
        paso: 2,
        estadoAlFallar: 'Revisando',
        error: 'Word no ha contestado.',
      });
      service.cargarDeCandidatura(12).subscribe();
      http.expectOne(URL_DE_CANDIDATURA).flush([conError]);

      service.cargarDeCandidatura(12).subscribe();
      const enVuelo = http.expectOne(URL_DE_CANDIDATURA);
      service.reintentar(conError).subscribe();
      const revisando = despues(20, { estado: 'Revisando', paso: 3 });
      http.expectOne(`${URL_PREPARACIONES}/1/reintentar`).flush(revisando);
      enVuelo.flush([conError]);

      expect(service.preparaciones().get(1)).toEqual(revisando);
      expect(terminadas).toEqual([]);
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      seguimiento().flush(despues(30, { estado: 'Lista', paso: 3 }));
    });

    it('con la misma fechaEstado descarta la de un paso anterior', () => {
      service.cargarDeCandidatura(12).subscribe();
      http.expectOne(URL_DE_CANDIDATURA).flush([despues(5, { estado: 'Lista', paso: 3 })]);

      service.cargarDeCandidatura(12).subscribe();
      http.expectOne(URL_DE_CANDIDATURA).flush([despues(5, { estado: 'Revisando', paso: 2 })]);

      expect(service.preparaciones().get(1)?.estado).toBe('Lista');
      expect(service.preparaciones().get(1)?.paso).toBe(3);
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      ninguno();
    });

    it('con la misma fechaEstado acepta el coste que llega después', () => {
      preparar();
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      seguimiento().flush(despues(5, { estado: 'Cancelada', costeUsd: 0 }));

      service.cargarDeCandidatura(12).subscribe();
      http
        .expectOne(URL_DE_CANDIDATURA)
        .flush([despues(5, { estado: 'Cancelada', costeUsd: 0.2 })]);

      expect(service.preparaciones().get(1)?.costeUsd).toBe(0.2);
    });

    it('no solapa peticiones: si la API tarda, espera a la respuesta y otros 5 s', () => {
      preparar();
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      const lenta = seguimiento();

      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS * 3);
      ninguno();
      lenta.flush(despues(5, { estado: 'Redactando', paso: 1 }));

      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      seguimiento().flush(despues(10, { estado: 'Lista' }));
    });

    it('se pausa con la pestaña oculta y, al volver, pregunta al momento', () => {
      preparar();

      ponerVisibilidad('hidden');
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS * 4);
      ninguno();

      ponerVisibilidad('visible');
      seguimiento().flush(despues(5, { estado: 'Redactando', paso: 1 }));

      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      seguimiento().flush(despues(10, { estado: 'Lista' }));
    });

    it('si falla la conexión, lo vuelve a intentar en 5 s', () => {
      preparar();
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      seguimiento().error(new ProgressEvent('error'));

      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      seguimiento().flush(despues(10, { estado: 'Lista' }));
    });

    it('un 404 la quita, avisa por perdida$ (no por terminada$) y deja de seguirla', () => {
      const perdidas: number[] = [];
      const terminadas: Preparacion[] = [];
      service.perdida$.subscribe((id) => perdidas.push(id));
      service.terminada$.subscribe((p) => terminadas.push(p));
      preparar();

      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      seguimiento().flush(null, { status: 404, statusText: 'Not Found' });

      expect(service.preparaciones().has(1)).toBe(false);
      expect(perdidas).toEqual([1]);
      expect(terminadas).toEqual([]);
      expect(service.perdidaDe(12)).toEqual(crearPreparacion());
      expect(service.perdidaDe(13)).toBeNull();
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS * 2);
      ninguno();
    });

    it('un 403 deja de seguir todo y deja disponibles a false', () => {
      preparar();
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      seguimiento().flush(null, { status: 403, statusText: 'Forbidden' });

      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS * 2);
      ninguno();
      expect(service.disponibles()).toBe(false);
      expect(vi.getTimerCount()).toBe(0);
    });

    it('tras un 403, otra respuesta que seguía en vuelo no vuelve a armar el seguimiento', () => {
      preparar(crearPreparacion({ id: 1 }));
      preparar(crearPreparacion({ id: 2, candidaturaId: 13 }));
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      const otra = seguimiento(2);

      seguimiento(1).flush(null, { status: 403, statusText: 'Forbidden' });
      otra.flush(despues(5, { id: 2, candidaturaId: 13, estado: 'Redactando' }));

      expect(vi.getTimerCount()).toBe(0);
      expect(service.preparaciones().get(2)?.estado).toBe('Redactando');
    });

    it('al destruirse no queda ningún temporizador', () => {
      preparar();

      TestBed.resetTestingModule();

      expect(vi.getTimerCount()).toBe(0);
    });
  });

  describe('retomarActivas', () => {
    const URL_ACTIVAS = `${URL_PREPARACIONES}?activas=true`;

    it('sin agentes disponibles no pide nada', () => {
      conInfo(false);
      let acabada = false;

      service.retomarActivas().subscribe({ complete: () => (acabada = true) });

      http.expectNone(() => true);
      expect(acabada).toBe(true);
    });

    it('pide las activas de todas las candidaturas, las sigue y sabe la empresa de cada una', () => {
      conInfo(true);
      const terminadas: Preparacion[] = [];
      service.terminada$.subscribe((p) => terminadas.push(p));
      let acabada = false;

      service.retomarActivas().subscribe({ complete: () => (acabada = true) });
      const peticion = http.expectOne(URL_ACTIVAS);
      expect(peticion.request.method).toBe('GET');
      peticion.flush([
        crearPreparacion({ id: 4, candidaturaId: 12, estado: 'Revisando' }),
        crearPreparacion({ id: 3, candidaturaId: 13, estado: 'EnCola' }),
      ]);
      http.expectOne('/api/candidaturas/12').flush(crearDetalle({ id: 12, empresa: 'Acme' }));
      http
        .expectOne('/api/candidaturas/13')
        .flush(null, { status: 500, statusText: 'Internal Server Error' });

      expect(acabada).toBe(true);
      expect(service.empresaDe(12)).toBe('Acme');
      expect(service.empresaDe(13)).toBeNull();
      expect(service.ultimaDe(12)?.id).toBe(4);
      expect(service.ultimaDe(13)?.id).toBe(3);
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      seguimiento(4).flush(despues(20, { id: 4, estado: 'Revisando' }));
      seguimiento(3).flush(despues(20, { id: 3, candidaturaId: 13, estado: 'Redactando' }));
      expect(terminadas).toEqual([]);
    });

    it('sin ninguna activa no pide nada más ni sigue nada', () => {
      conInfo(true);

      service.retomarActivas().subscribe();
      http.expectOne(URL_ACTIVAS).flush([]);

      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      http.expectNone(() => true);
    });

    it('si falla, no avisa ni rompe nada; un 403 deja las preparaciones como no disponibles', () => {
      conInfo(true);

      let fallo: unknown;

      service.retomarActivas().subscribe({ error: (e) => (fallo = e) });
      http.expectOne(URL_ACTIVAS).flush(null, { status: 403, statusText: 'Forbidden' });

      expect(fallo).toBeDefined();
      expect(service.disponibles()).toBe(false);
    });

    it('si una retomada ya ha terminado en la primera vuelta del seguimiento, sale por terminada$ (una vez)', () => {
      conInfo(true);
      const terminadas: Preparacion[] = [];
      service.terminada$.subscribe((p) => terminadas.push(p));

      service.retomarActivas().subscribe();
      http.expectOne(URL_ACTIVAS).flush([crearPreparacion({ id: 5, estado: 'Corrigiendo' })]);
      http.expectOne('/api/candidaturas/12').flush(crearDetalle({ id: 12, empresa: 'Acme' }));
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      seguimiento(5).flush(despues(20, { id: 5, estado: 'ConFallos' }));
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      ninguno(5);

      expect(terminadas.map((p) => [p.id, p.estado])).toEqual([[5, 'ConFallos']]);
    });

    it('si la ficha ya la seguía, no la sigue dos veces ni sale dos veces', () => {
      conInfo(true);
      service.cargarDeCandidatura(12).subscribe();
      http.expectOne(URL_DE_CANDIDATURA).flush([crearPreparacion({ id: 5, estado: 'Revisando' })]);
      const terminadas: Preparacion[] = [];
      service.terminada$.subscribe((p) => terminadas.push(p));

      service.retomarActivas().subscribe();
      http.expectOne(URL_ACTIVAS).flush([crearPreparacion({ id: 5, estado: 'Revisando' })]);
      http.expectOne('/api/candidaturas/12').flush(crearDetalle({ id: 12, empresa: 'Acme' }));
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      seguimiento(5).flush(despues(20, { id: 5, estado: 'Lista' }));

      expect(terminadas.map((p) => p.id)).toEqual([5]);
    });
  });

  describe('cargarDeCandidatura y ultimaDe', () => {
    beforeEach(() => conInfo(true));

    it('registra todas, sigue solo las activas y ultimaDe da la más nueva', () => {
      let lista: Preparacion[] | undefined;
      expect(service.ultimaDe(12)).toBeNull();

      service.cargarDeCandidatura(12).subscribe((l) => (lista = l));
      const peticion = http.expectOne(URL_DE_CANDIDATURA);
      expect(peticion.request.method).toBe('GET');
      peticion.flush([
        crearPreparacion({ id: 4, estado: 'Revisando', paso: 2 }),
        crearPreparacion({ id: 2, estado: 'Cancelada' }),
      ]);

      expect(lista?.map((p) => p.id)).toEqual([4, 2]);
      expect(service.ultimaDe(12)?.id).toBe(4);
      expect(service.ultimaDe(13)).toBeNull();
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      ninguno(2);
      seguimiento(4).flush(despues(20, { id: 4, estado: 'Lista' }));
    });

    /** Carga la 3 (trabajando) y la 2 (con error) de la candidatura 12 y la 3 se pierde */
    function perderLaTres(): void {
      service.cargarDeCandidatura(12).subscribe();
      http
        .expectOne(URL_DE_CANDIDATURA)
        .flush([
          crearPreparacion({ id: 3, estado: 'Redactando' }),
          crearPreparacion({ id: 2, estado: 'Error' }),
        ]);
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      seguimiento(3).flush(null, { status: 404, statusText: 'Not Found' });
    }

    it('perdidaDe da la perdida si es más nueva que la última, y deja de darla si sale otra', () => {
      perderLaTres();

      expect(service.ultimaDe(12)?.id).toBe(2);
      expect(service.perdidaDe(12)?.id).toBe(3);

      preparar(crearPreparacion({ id: 4 }));
      expect(service.perdidaDe(12)).toBeNull();
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      seguimiento(4).flush(despues(5, { id: 4, estado: 'Cancelada' }));
    });

    it('al volver a cargar las de la candidatura se olvidan sus perdidas', () => {
      perderLaTres();

      service.cargarDeCandidatura(12).subscribe();
      http.expectOne(URL_DE_CANDIDATURA).flush([crearPreparacion({ id: 2, estado: 'Error' })]);

      expect(service.perdidaDe(12)).toBeNull();
    });

    it('tras un 403 vuelve a preguntar y, si contesta bien, vuelve a estar disponible', () => {
      service.cargarDeCandidatura(12).subscribe({ error: () => undefined });
      http.expectOne(URL_DE_CANDIDATURA).flush(null, { status: 403, statusText: 'Forbidden' });
      expect(service.disponibles()).toBe(false);

      service.cargarDeCandidatura(12).subscribe();
      http.expectOne(URL_DE_CANDIDATURA).flush([crearPreparacion({ estado: 'Redactando' })]);

      expect(service.disponibles()).toBe(true);
      vi.advanceTimersByTime(INTERVALO_SEGUIMIENTO_MS);
      seguimiento().flush(despues(5, { estado: 'Lista' }));
    });

    it('una lista pedida antes de un 403 que contesta después no vuelve a dar disponibles', () => {
      service.cargarDeCandidatura(12).subscribe();
      const lista = http.expectOne(URL_DE_CANDIDATURA);
      service.opciones(12).subscribe({ error: () => undefined });
      http
        .expectOne(`${URL_DE_CANDIDATURA}/opciones`)
        .flush(null, { status: 403, statusText: 'Forbidden' });

      lista.flush([crearPreparacion({ estado: 'Redactando' })]);

      expect(service.disponibles()).toBe(false);
      expect(vi.getTimerCount()).toBe(0);
    });
  });
});
