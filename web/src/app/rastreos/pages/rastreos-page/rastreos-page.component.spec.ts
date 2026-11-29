import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { EjecucionAgente } from '../../../agentes/interfaces/ejecucion.interface';
import { INTERVALO_SEGUIMIENTO_MS } from '../../../agentes/services/agentes.service';
import { crearEjecucion, crearEstadoAgentes } from '../../../agentes/utils/ejecucion-de-prueba';
import { NBSP } from '../../../agentes/utils/textos-ejecucion';
import { CandidaturaResumen } from '../../../candidaturas/interfaces/candidatura.interface';
import { crearResumen } from '../../../candidaturas/utils/candidatura-de-prueba';
import { crearSistemaInfo } from '../../../core/utils/sistema-de-prueba';
import { AccionAviso, AvisosService } from '../../../shared/services/avisos.service';
import { RastreoDetalle, ResultadoEscaneo } from '../../interfaces/rastreo.interface';
import { RastreosService } from '../../services/rastreos.service';
import {
  crearDetalleRastreo,
  crearOferta,
  crearRastreo,
  crearResultadoEscaneo,
} from '../../utils/rastreo-de-prueba';
import RastreosPageComponent from './rastreos-page.component';

describe('RastreosPageComponent', () => {
  let fixture: ComponentFixture<RastreosPageComponent>;
  let http: HttpTestingController;
  let avisos: { exito: ReturnType<typeof vi.fn>; error: ReturnType<typeof vi.fn> };

  const DETALLE = crearDetalleRastreo({
    id: 1,
    total: 3,
    pendientes: 1,
    informe: '- **Alto · Acme — Backend** https://ejemplo.com/ofertas/1',
    ofertas: [
      crearOferta({ id: 10, linea: 1, empresa: 'Acme', puesto: 'Backend' }),
      crearOferta({ id: 11, linea: 2, estado: 'Convertida', candidaturaId: 5, puesto: 'Front' }),
      crearOferta({ id: 12, linea: 3, estado: 'Ignorada', puesto: 'Camarero' }),
    ],
  });

  /** Con `conAgentes`, /api/sistema/info se queda sin responder: lo responde quien lo pide */
  async function crear(conAgentes = false): Promise<void> {
    avisos = { exito: vi.fn(), error: vi.fn() };
    TestBed.configureTestingModule({
      imports: [RastreosPageComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: AvisosService, useValue: avisos },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(RastreosPageComponent);
    await fixture.whenStable();
    if (!conAgentes) {
      http.expectOne('/api/sistema/info').flush(crearSistemaInfo());
    }
  }

  async function abrir(
    resultado: ResultadoEscaneo = crearResultadoEscaneo(),
    detalle: RastreoDetalle | null = DETALLE,
    candidaturas: CandidaturaResumen[] = [],
  ): Promise<HTMLElement> {
    await crear();

    http.expectOne('/api/candidaturas').flush(candidaturas);
    http.expectOne('/api/rastreos/escanear').flush(resultado);
    http.expectOne('/api/rastreos').flush(detalle ? [crearRastreo({ id: detalle.id })] : []);
    if (detalle) {
      http.expectOne(`/api/rastreos/${detalle.id}`).flush(detalle);
    }
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  afterEach(() => {
    vi.useRealTimers();
    http.verify();
  });

  function boton(elemento: HTMLElement, texto: string): HTMLButtonElement {
    return [...elemento.querySelectorAll('button')].find((b) => b.textContent?.includes(texto))!;
  }

  it('al entrar busca informes nuevos y abre el más reciente con su informe y sus ofertas', async () => {
    const elemento = await abrir(crearResultadoEscaneo({ ofertasNuevas: 3, lineasSinLeer: 2 }));

    expect(elemento.querySelector('[role="status"]')?.textContent).toContain(
      'He encontrado 3 ofertas nuevas.',
    );
    expect(elemento.textContent).toContain('2 líneas de los informes');
    expect(elemento.querySelector('app-informe-rastreo li')?.textContent).toContain(
      'Acme — Backend',
    );
    expect(elemento.querySelectorAll('app-tarjeta-oferta')).toHaveLength(3);
    expect(elemento.textContent).toContain('Ya en el tablero (1)');
  });

  it('las ignoradas van plegadas al final', async () => {
    const elemento = await abrir();

    const plegadas = elemento.querySelector('section[aria-labelledby="titulo-ofertas"] details')!;
    expect(plegadas.hasAttribute('open')).toBe(false);
    expect(plegadas.querySelector('summary')?.textContent).toContain('No me interesan (1)');
    expect(plegadas.textContent).toContain('Camarero');
  });

  it('«Pasar al tablero» avisa con «Abrir ficha», que lleva a la candidatura', async () => {
    const elemento = await abrir();
    const navegar = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);

    boton(elemento, 'Pasar al tablero').click();
    http.expectOne('/api/rastreos/ofertas/10/detectar').flush({
      oferta: crearOferta({ id: 10, linea: 1, estado: 'Convertida', candidaturaId: 40 }),
      candidaturaId: 40,
      yaExistia: false,
    });

    expect(avisos.exito).toHaveBeenCalledWith('Añadida al tablero.', expect.anything());
    const accion = avisos.exito.mock.calls[0][1] as AccionAviso;
    expect(accion.texto).toBe('Abrir ficha');
    accion.alPulsar();
    expect(navegar).toHaveBeenCalledWith(['/candidaturas', 40]);
  });

  it('si ya estaba en el tablero, lo dice', async () => {
    const elemento = await abrir();

    boton(elemento, 'Pasar al tablero').click();
    http.expectOne('/api/rastreos/ofertas/10/detectar').flush({
      oferta: crearOferta({ id: 10, estado: 'Convertida', candidaturaId: 5 }),
      candidaturaId: 5,
      yaExistia: true,
    });

    expect(avisos.exito).toHaveBeenCalledWith('Ya estaba en el tablero.', expect.anything());
  });

  it('un error al pasarla al tablero se enseña como aviso', async () => {
    const elemento = await abrir();

    boton(elemento, 'Pasar al tablero').click();
    http
      .expectOne('/api/rastreos/ofertas/10/detectar')
      .flush({ detail: 'No se ha podido.' }, { status: 409, statusText: 'Conflict' });

    expect(avisos.error).toHaveBeenCalledWith('No se ha podido.');
  });

  it('«No me interesa» la manda a las plegadas', async () => {
    const elemento = await abrir();

    boton(elemento, 'No me interesa').click();
    await fixture.whenStable();

    expect(
      elemento.querySelector('section[aria-labelledby="titulo-ofertas"] details summary')
        ?.textContent,
    ).toContain('No me interesan (2)');
    http
      .expectOne('/api/rastreos/ofertas/10/ignorar')
      .flush(crearOferta({ id: 10, linea: 1, estado: 'Ignorada' }));
  });

  it('«Volver a buscar» escanea otra vez', async () => {
    const elemento = await abrir();

    boton(elemento, 'Volver a buscar').click();

    http.expectOne('/api/candidaturas').flush([]);
    http.expectOne('/api/rastreos/escanear').flush(crearResultadoEscaneo());
    http.expectOne('/api/rastreos').flush([crearRastreo({ id: 1 })]);
    http.expectOne('/api/rastreos/1').flush(DETALLE);
  });

  it('sin rastreos lo explica', async () => {
    const elemento = await abrir(crearResultadoEscaneo(), null);

    expect(elemento.textContent).toContain('Todavía no hay rastreos.');
    expect(elemento.querySelector('mat-select')).toBeNull();
  });

  it('si no encuentra la carpeta, lo dice y enseña lo leído otras veces', async () => {
    await crear();

    http.expectOne('/api/candidaturas').flush([]);
    http
      .expectOne('/api/rastreos/escanear')
      .flush(
        { detail: 'No encuentro tu carpeta Curriculum.' },
        { status: 409, statusText: 'Conflict' },
      );
    http.expectOne('/api/rastreos').flush([crearRastreo({ id: 1 })]);
    http.expectOne('/api/rastreos/1').flush(DETALLE);
    await fixture.whenStable();

    const elemento = fixture.nativeElement as HTMLElement;
    expect(elemento.querySelector('[role="alert"]')?.textContent).toContain(
      'No encuentro tu carpeta Curriculum.',
    );
    expect(elemento.querySelectorAll('app-tarjeta-oferta')).toHaveLength(3);
  });

  it('la pasada al tablero se queda en su sitio con «En el tablero · Abrir ficha»', async () => {
    const elemento = await abrir();

    boton(elemento, 'Pasar al tablero').click();
    http.expectOne('/api/rastreos/ofertas/10/detectar').flush({
      oferta: crearOferta({
        id: 10,
        linea: 1,
        empresa: 'Acme',
        puesto: 'Backend',
        estado: 'Convertida',
        candidaturaId: 40,
      }),
      candidaturaId: 40,
      yaExistia: false,
    });
    await fixture.whenStable();

    const primera = elemento.querySelector('app-tarjeta-oferta')!;
    expect(primera.textContent).toContain('Backend');
    expect(primera.querySelector('a[href="/candidaturas/40"]')?.textContent).toContain(
      'Abrir ficha',
    );
    // Sigue arriba: el grupo de abajo no crece
    expect(elemento.textContent).toContain('Ya en el tablero (1)');
    expect(elemento.textContent).toContain('Ya has mirado todas las ofertas de este rastreo.');
  });

  it('avisa si en el tablero hay una candidatura de la misma empresa (las del registro no tienen enlace)', async () => {
    const elemento = await abrir(crearResultadoEscaneo(), DETALLE, [
      crearResumen({
        id: 77,
        empresa: 'ACME, S.L.',
        puesto: 'Backend .NET',
        estado: 'Enviada',
        enlace: null,
      }),
      crearResumen({ id: 78, empresa: 'Globex', puesto: 'Front' }),
    ]);

    const tarjeta = elemento.querySelector('app-tarjeta-oferta')!;
    expect(tarjeta.textContent).toContain('Puede que ya la tengas.');
    expect(tarjeta.textContent).toContain('una candidatura de Acme');
    expect(tarjeta.querySelector('a[href="/candidaturas/77"]')?.textContent).toContain(
      'Backend .NET · Enviada',
    );
    expect(tarjeta.querySelector('a[href="/candidaturas/78"]')).toBeNull();
  });

  it('«No me interesan las que quedan» aparta todas las pendientes de una vez', async () => {
    const detalle = crearDetalleRastreo({
      id: 1,
      pendientes: 3,
      ofertas: [
        crearOferta({ id: 20, linea: 1, puesto: 'Uno' }),
        crearOferta({ id: 21, linea: 2, puesto: 'Dos' }),
        crearOferta({ id: 22, linea: 3, puesto: 'Tres' }),
      ],
    });
    const elemento = await abrir(crearResultadoEscaneo(), detalle);

    boton(elemento, 'No me interesan las que quedan (3)').click();
    for (const id of [20, 21, 22]) {
      http
        .expectOne(`/api/rastreos/ofertas/${id}/ignorar`)
        .flush(crearOferta({ id, linea: id - 19, estado: 'Ignorada' }));
    }
    await fixture.whenStable();

    expect(avisos.exito).toHaveBeenCalledWith('3 ofertas movidas a «No me interesan».');
    expect(elemento.textContent).toContain('No me interesan (3)');
    expect(boton(elemento, 'No me interesan las que quedan')).toBeUndefined();
  });

  it('con una sola pendiente no ofrece apartar «las que quedan»', async () => {
    const elemento = await abrir();

    expect(boton(elemento, 'No me interesan las que quedan')).toBeUndefined();
  });

  it('todo mirado: lleva al rastreo más reciente que aún tiene ofertas nuevas', async () => {
    await crear();

    http.expectOne('/api/candidaturas').flush([]);
    http.expectOne('/api/rastreos/escanear').flush(crearResultadoEscaneo());
    http
      .expectOne('/api/rastreos')
      .flush([
        crearRastreo({ id: 2, fecha: '2026-11-06', pendientes: 0 }),
        crearRastreo({ id: 1, fecha: '2026-10-30', pendientes: 3 }),
      ]);
    http.expectOne('/api/rastreos/2').flush(
      crearDetalleRastreo({
        id: 2,
        pendientes: 0,
        ofertas: [crearOferta({ id: 30, rastreoId: 2, estado: 'Ignorada' })],
      }),
    );
    await fixture.whenStable();
    const elemento = fixture.nativeElement as HTMLElement;

    expect(elemento.textContent).toContain('En el rastreo del 30/10 (viernes) quedan');
    expect(elemento.textContent).toContain('3 nuevas.');
    boton(elemento, 'Verlas').click();
    http.expectOne('/api/rastreos/1').flush(DETALLE);
  });

  it('un rastreo lanzado desde la app lo dice en el selector', async () => {
    await crear();
    http.expectOne('/api/candidaturas').flush([]);
    http.expectOne('/api/rastreos/escanear').flush(crearResultadoEscaneo());
    http
      .expectOne('/api/rastreos')
      .flush([
        crearRastreo({ id: 1, origen: 'App', pendientes: 1 }),
        crearRastreo({ id: 3, fecha: '2026-10-30' }),
      ]);
    http.expectOne('/api/rastreos/1').flush(DETALLE);
    await fixture.whenStable();

    const elegido = (fixture.nativeElement as HTMLElement).querySelector('mat-select')!;
    expect(elegido.textContent?.replace(/\s+/g, ' ')).toContain(
      'Rastreo del 06/11 (viernes) · desde la app · 1 nueva',
    );
  });

  describe('lanzar rastreo', () => {
    const URL_EJECUCIONES = '/api/agentes/ejecuciones';
    const URL_LANZAR = '/api/agentes/rastreo';
    const AHORA = new Date('2026-11-23T10:01:20Z');
    /** Un temporizador que se programa dentro de otro corre 1 ms después: así llega el pintado */
    const MARGEN_PINTADO_MS = 1;

    const rastreo = (cambios: Partial<EjecucionAgente> = {}) =>
      crearEjecucion({
        id: 7,
        tarea: 'Rastreo',
        candidaturaId: null,
        candidatura: null,
        tiempoMaximoSegundos: 1800,
        ...cambios,
      });

    const elemento = () => fixture.nativeElement as HTMLElement;
    const botonLanzar = () =>
      [...elemento().querySelectorAll('button')].find((b) =>
        ['Lanzar rastreo', 'Lanzando…', 'Rastreando…'].some((t) => b.textContent?.includes(t)),
      );
    const tarjeta = () => elemento().querySelector('app-estado-ejecucion');
    const seleccionado = () => TestBed.inject(RastreosService).seleccionado();

    /** Con reloj simulado no se puede usar whenStable: el pintado espera también a un temporizador */
    async function pasan(ms: number): Promise<void> {
      await vi.advanceTimersByTimeAsync(ms);
    }

    /** Como al entrar en frío (F5): la bandeja, /api/sistema/info, el estado y el último rastreo */
    async function conAgentes(ultima: EjecucionAgente | null = null): Promise<void> {
      await crear(true);
      vi.useFakeTimers();
      vi.setSystemTime(AHORA);
      http.expectOne('/api/candidaturas').flush([]);
      http.expectOne('/api/rastreos/escanear').flush(crearResultadoEscaneo());
      http.expectOne('/api/rastreos').flush([crearRastreo({ id: 1 })]);
      http.expectOne('/api/rastreos/1').flush(DETALLE);
      http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles: true }));
      await pasan(0);
      http.expectOne('/api/agentes/estado').flush(crearEstadoAgentes());
      const ultimas = http.expectOne((r) => r.url === URL_EJECUCIONES);
      expect(ultimas.request.params.toString()).toBe('tarea=Rastreo&limite=1');
      ultimas.flush(ultima ? [ultima] : []);
      await pasan(MARGEN_PINTADO_MS);
    }

    async function lanzar(): Promise<void> {
      botonLanzar()!.click();
      const peticion = http.expectOne(URL_LANZAR);
      expect(peticion.request.method).toBe('POST');
      expect(peticion.request.body).toEqual({});
      peticion.flush(rastreo());
      await pasan(MARGEN_PINTADO_MS);
    }

    async function seguimiento(id: number, respuesta: EjecucionAgente | null): Promise<void> {
      await pasan(INTERVALO_SEGUIMIENTO_MS);
      const peticion = http.expectOne(`${URL_EJECUCIONES}/${id}`);
      if (respuesta) {
        peticion.flush(respuesta);
      } else {
        peticion.flush({ detail: 'No existe.' }, { status: 404, statusText: 'Not Found' });
      }
      await pasan(MARGEN_PINTADO_MS);
    }

    it('sin agentes disponibles no sale el botón ni se pregunta nada a /api/agentes', async () => {
      await abrir();

      expect(botonLanzar()).toBeUndefined();
      expect(tarjeta()).toBeNull();
      expect(boton(elemento(), 'Volver a buscar')).toBeDefined();
    });

    it('con agentes va con borde, junto a «Volver a buscar», con lo que tarda y lo que gasta, sin USD', async () => {
      await conAgentes();

      const lanzarRastreo = botonLanzar()!;
      expect(lanzarRastreo.textContent).toContain('Lanzar rastreo');
      expect(lanzarRastreo.classList).toContain('mat-mdc-outlined-button');
      expect(lanzarRastreo.parentElement).toBe(boton(elemento(), 'Volver a buscar').parentElement);
      const aviso = elemento().querySelector(`#${lanzarRastreo.getAttribute('aria-describedby')}`)!;
      expect(aviso.textContent?.trim()).toBe(
        'Puede tardar hasta 30 min. Puedes seguir usando la app. Usa un poco de tu tope diario de Claude.',
      );
      expect(elemento().textContent).not.toMatch(/USD|\$/);
      // El único relleno de la página sigue siendo «Pasar al tablero»
      const rellenos = [...elemento().querySelectorAll('.mat-mdc-unelevated-button')];
      expect(rellenos.map((b) => b.textContent?.trim())).toEqual(['Pasar al tablero']);
    });

    it('un doble clic no lanza dos: sale la tarjeta, con el foco, y el botón se queda desactivado', async () => {
      await conAgentes();

      botonLanzar()!.click();
      botonLanzar()!.click();
      const peticion = http.expectOne(URL_LANZAR);
      await pasan(MARGEN_PINTADO_MS);
      expect(botonLanzar()!.textContent).toContain('Lanzando…');
      peticion.flush(rastreo());
      await pasan(MARGEN_PINTADO_MS);

      expect(tarjeta()?.textContent).toContain('En cola');
      expect(tarjeta()!.contains(document.activeElement)).toBe(true);
      expect(botonLanzar()!.textContent).toContain('Rastreando…');
      expect(botonLanzar()!.getAttribute('aria-disabled')).toBe('true');
      // Con uno en marcha, otro clic tampoco lanza nada (lo comprueba http.verify)
      botonLanzar()!.click();
    });

    it('al terminar bien vuelve a pedir la lista y abre el rastreo nuevo', async () => {
      await conAgentes();
      await lanzar();

      await seguimiento(
        7,
        rastreo({
          estado: 'Ok',
          inicio: '2026-11-23T10:00:00Z',
          fin: '2026-11-23T10:12:00Z',
          rastreoId: 2,
        }),
      );

      http.expectOne('/api/rastreos/escanear').flush(crearResultadoEscaneo());
      http
        .expectOne('/api/rastreos')
        .flush([
          crearRastreo({ id: 2, fecha: '2026-11-23', origen: 'App' }),
          crearRastreo({ id: 1 }),
        ]);
      expect(seleccionado()).toBe(2);
      http.expectOne('/api/rastreos/2').flush(
        crearDetalleRastreo({
          id: 2,
          fecha: '2026-11-23',
          origen: 'App',
          ofertas: [crearOferta({ id: 20, rastreoId: 2, empresa: 'Nueva SA' })],
        }),
      );
      await pasan(MARGEN_PINTADO_MS);

      expect(elemento().querySelector('mat-select')?.textContent).toContain('· desde la app');
      expect(elemento().querySelector('app-tarjeta-oferta')?.textContent).toContain('Nueva SA');
      expect(tarjeta()?.textContent).toContain('Hecha');
      expect(botonLanzar()!.textContent).toContain('Lanzar rastreo');
      expect(botonLanzar()!.getAttribute('aria-disabled')).not.toBe('true');
    });

    it('si no sale, lo dice la tarjeta y no toca la lista ni el rastreo abierto', async () => {
      await conAgentes();
      await lanzar();

      await seguimiento(7, rastreo({ estado: 'Error', error: 'Se acabó el tiempo.' }));

      // Ni escaneo ni lista: lo comprueba http.verify
      expect(seleccionado()).toBe(1);
      expect(tarjeta()?.textContent).toContain('No ha salido. Se acabó el tiempo.');
      expect(boton(elemento(), 'Reintentar')).toBeDefined();
      expect(botonLanzar()!.getAttribute('aria-disabled')).not.toBe('true');
    });

    it('cancelado tampoco toca la selección', async () => {
      await conAgentes();
      await lanzar();

      await seguimiento(7, rastreo({ estado: 'Cancelada' }));

      expect(seleccionado()).toBe(1);
      expect(tarjeta()?.textContent).toContain('Cancelada');
    });

    it('tras reintentar sigue la nueva y, si acaba bien, abre su rastreo', async () => {
      await conAgentes();
      await lanzar();
      await seguimiento(7, rastreo({ estado: 'Error', error: 'Se interrumpió.' }));

      boton(elemento(), 'Reintentar').click();
      http.expectOne(`${URL_EJECUCIONES}/7/reintentar`).flush(rastreo({ id: 8 }));
      await pasan(MARGEN_PINTADO_MS);
      expect(botonLanzar()!.textContent).toContain('Rastreando…');
      await seguimiento(8, rastreo({ id: 8, estado: 'Ok', rastreoId: 2 }));

      http.expectOne('/api/rastreos/escanear').flush(crearResultadoEscaneo());
      http.expectOne('/api/rastreos').flush([crearRastreo({ id: 2 }), crearRastreo({ id: 1 })]);
      http.expectOne('/api/rastreos/2').flush(crearDetalleRastreo({ id: 2 }));
      expect(seleccionado()).toBe(2);
    });

    it('al entrar retoma el rastreo que sigue en marcha', async () => {
      await conAgentes(rastreo({ estado: 'EnCurso', inicio: '2026-11-23T10:00:00Z' }));

      expect(tarjeta()?.textContent).toContain('Rastreando ofertas…');
      expect(tarjeta()?.textContent).toContain(`(máximo 30${NBSP}min)`);
      expect(botonLanzar()!.textContent).toContain('Rastreando…');
      expect(botonLanzar()!.getAttribute('aria-disabled')).toBe('true');
    });

    it('al entrar, uno ya terminado no se enseña', async () => {
      await conAgentes(rastreo({ estado: 'Ok', rastreoId: 1 }));

      expect(tarjeta()).toBeNull();
      expect(botonLanzar()!.textContent).toContain('Lanzar rastreo');
    });

    it('un 409 al lanzar se enseña como aviso y deja volver a probar', async () => {
      await conAgentes();

      botonLanzar()!.click();
      http
        .expectOne(URL_LANZAR)
        .flush({ detail: 'Falta tu perfil de búsqueda.' }, { status: 409, statusText: 'Conflict' });
      await pasan(MARGEN_PINTADO_MS);

      expect(avisos.error).toHaveBeenCalledWith('Falta tu perfil de búsqueda.');
      expect(tarjeta()).toBeNull();
      expect(botonLanzar()!.textContent).toContain('Lanzar rastreo');
    });

    it('si la tarea se pierde, lo dice y se puede lanzar otra vez', async () => {
      await conAgentes();
      await lanzar();

      await seguimiento(7, null);

      expect(tarjeta()?.textContent).toContain('No se encuentra');
      expect(botonLanzar()!.textContent).toContain('Lanzar rastreo');
      expect(botonLanzar()!.getAttribute('aria-disabled')).not.toBe('true');
    });
  });
});
