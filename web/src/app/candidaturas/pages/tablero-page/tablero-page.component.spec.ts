import { CdkDrag, CdkDragDrop, CdkDropList } from '@angular/cdk/drag-drop';
import { BreakpointObserver, MediaMatcher } from '@angular/cdk/layout';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { By } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { CLAVE_TOKEN_MOVIL } from '../../../movil/utils/token-guardado';
import { AvisosService } from '../../../shared/services/avisos.service';
import { CandidaturaResumen, EstadoCandidatura } from '../../interfaces/candidatura.interface';
import { crearDetalle, crearResumen } from '../../utils/candidatura-de-prueba';
import TableroPageComponent from './tablero-page.component';

type EventoSoltar = CdkDragDrop<EstadoCandidatura, EstadoCandidatura, CandidaturaResumen>;

describe('TableroPageComponent', () => {
  let fixture: ComponentFixture<TableroPageComponent>;
  let http: HttpTestingController;
  let abrirDialogo: ReturnType<typeof vi.fn>;
  let avisos: Record<'exito' | 'error' | 'deshacible', ReturnType<typeof vi.fn>>;

  async function crear(escritorio = false): Promise<void> {
    abrirDialogo = vi.fn(() => ({ afterClosed: () => of(undefined) }));
    avisos = { exito: vi.fn(), error: vi.fn(), deshacible: vi.fn() };
    TestBed.configureTestingModule({
      imports: [TableroPageComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: MatDialog, useValue: { open: abrirDialogo } },
        { provide: AvisosService, useValue: avisos },
        {
          provide: BreakpointObserver,
          useValue: {
            isMatched: () => escritorio,
            observe: () => of({ matches: escritorio, breakpoints: {} }),
          },
        },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(TableroPageComponent);
    await fixture.whenStable();
  }

  // jsdom no mide ni trae ResizeObserver: los tamaños del tablero se simulan en cada prueba
  beforeEach(() => {
    vi.stubGlobal(
      'ResizeObserver',
      class {
        observe(): void {}
        unobserve(): void {}
        disconnect(): void {}
      },
    );
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
    http.verify();
  });

  function elemento(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  function lista(): ReturnType<HttpTestingController['expectOne']> {
    return http.expectOne((r) => r.method === 'GET' && r.url === '/api/candidaturas');
  }

  function cambioDeEstado(): ReturnType<HttpTestingController['expectOne']> {
    return http.expectOne('/api/candidaturas/1/estado');
  }

  async function pulsar(texto: string): Promise<void> {
    [...elemento().querySelectorAll('button')].find((b) => b.textContent?.includes(texto))!.click();
    await fixture.whenStable();
  }

  async function cargarTablero(candidaturas: CandidaturaResumen[]): Promise<void> {
    await crear(true);
    lista().flush(candidaturas);
    await fixture.whenStable();
  }

  function enlaceTarjeta(id = 1): HTMLElement {
    return elemento().querySelector<HTMLElement>(`[data-candidatura="${id}"] a`)!;
  }

  function columnaDe(id = 1): string | null | undefined {
    return elemento()
      .querySelector(`[data-candidatura="${id}"]`)
      ?.closest('section[data-estado]')
      ?.getAttribute('data-estado');
  }

  function inicio(): HTMLElement {
    return elemento().querySelector('section')!;
  }

  function mover(candidatura: CandidaturaResumen, destino: EstadoCandidatura): void {
    fixture.componentInstance['mover'](candidatura, destino);
  }

  function soltar(
    candidatura: CandidaturaResumen,
    de: EstadoCandidatura,
    a: EstadoCandidatura,
    isPointerOverContainer: boolean,
  ): void {
    // Lo único que mira soltar() de los contenedores es si son el mismo y qué estado llevan
    const contenedor = (estado: EstadoCandidatura) => ({ data: estado });
    const origen = contenedor(de);
    fixture.componentInstance['soltar']({
      item: { data: candidatura },
      previousContainer: origen,
      container: de === a ? origen : contenedor(a),
      isPointerOverContainer,
    } as unknown as EventoSoltar);
  }

  it('si no hay candidaturas lo dice y ofrece una sola forma de crear la primera', async () => {
    await crear();
    lista().flush([]);
    await fixture.whenStable();

    const vacio = elemento().querySelector('p.text-lg')?.parentElement;

    expect(vacio?.textContent).toContain('Todavía no hay candidaturas.');
    expect(vacio?.querySelectorAll('button, a')).toHaveLength(1);
    expect(vacio?.querySelector('button')?.textContent).toContain('Nueva candidatura');
    // Ni en la cabecera: un solo botón relleno en la pantalla
    expect(elemento().querySelectorAll('[mat-flat-button]')).toHaveLength(1);
  });

  it('si falla la carga explica qué hacer y «Reintentar» pide la lista sin perder el foco', async () => {
    await crear();
    lista().error(new ProgressEvent('error'));
    await fixture.whenStable();

    expect(elemento().querySelector('[role="alert"]')?.textContent).toContain(
      'Comprueba que está abierto en tu ordenador',
    );

    await pulsar('Reintentar');
    lista().flush([crearResumen()]);
    await fixture.whenStable();

    expect(elemento().querySelector('[role="alert"]')).toBeNull();
    expect(elemento().querySelector('app-tarjeta-candidatura')).not.toBeNull();
    expect(document.activeElement).toBe(inicio());
  });

  it('en el móvil vinculado, sin el PC y sin copia guardada, dice que el PC no responde', async () => {
    localStorage.setItem(CLAVE_TOKEN_MOVIL, 'token-de-prueba');
    try {
      await crear();
      lista().error(new ProgressEvent('error'));
      await fixture.whenStable();

      const alerta = elemento().querySelector('[role="alert"]')?.textContent;
      expect(alerta).toContain('El PC no responde.');
      expect(alerta).not.toContain('tu ordenador');
    } finally {
      localStorage.removeItem(CLAVE_TOKEN_MOVIL);
    }
  });

  describe('en el PC', () => {
    const TARJETA = crearResumen({ id: 1, estado: 'Preparada' });

    it('pinta las siete columnas con la tarjeta en la suya', async () => {
      await cargarTablero([TARJETA]);

      expect(elemento().querySelectorAll('section[data-estado]')).toHaveLength(7);
      expect(columnaDe()).toBe('Preparada');
    });

    describe('columnas plegadas', () => {
      function columna(estado: EstadoCandidatura): HTMLElement {
        return elemento().querySelector<HTMLElement>(`section[data-estado="${estado}"]`)!;
      }

      /** El de plegar o desplegar la columna (el «⋮» de las tarjetas también lleva aria-expanded) */
      function botonDe(estado: EstadoCandidatura): HTMLButtonElement | null {
        return columna(estado).querySelector<HTMLButtonElement>('button[aria-label*="la columna"]');
      }

      it('Oferta, Descartada, Cerrada y las vacías salen plegadas; las demás, abiertas', async () => {
        await cargarTablero([TARJETA, crearResumen({ id: 2, estado: 'Oferta' })]);

        for (const estado of ['Oferta', 'Descartada', 'Cerrada', 'Detectada'] as const) {
          expect(botonDe(estado)?.getAttribute('aria-expanded')).toBe('false');
        }
        // Abierta y con tarjetas: no se puede plegar
        expect(botonDe('Preparada')).toBeNull();
        // Plegada, la tarjeta no se pinta, pero la columna dice cuántas tiene
        expect(columna('Oferta').querySelector('[data-candidatura]')).toBeNull();
        expect(botonDe('Oferta')?.getAttribute('aria-label')).toBe(
          'Desplegar la columna Oferta (1 candidatura)',
        );
      });

      it('la tira plegada sigue siendo zona donde soltar, con el hueco en forma de ranura', async () => {
        await cargarTablero([TARJETA]);

        const tira = columna('Oferta').querySelector('ul')!;
        expect(tira.classList).toContain('zona-soltar');
        expect(tira.classList).toContain('columna-tira');
        expect(columna('Preparada').querySelector('ul')!.classList).not.toContain('columna-tira');
      });

      it('al pulsarla se despliega y se puede volver a plegar', async () => {
        await cargarTablero([crearResumen({ id: 2, estado: 'Oferta' })]);

        botonDe('Oferta')!.click();
        await fixture.whenStable();

        expect(columnaDe(2)).toBe('Oferta');
        expect(botonDe('Oferta')?.getAttribute('aria-expanded')).toBe('true');

        botonDe('Oferta')!.click();
        await fixture.whenStable();

        expect(columna('Oferta').querySelector('[data-candidatura]')).toBeNull();
      });

      it('el foco pasa al botón contrario de la misma columna (el pulsado desaparece)', async () => {
        await cargarTablero([crearResumen({ id: 2, estado: 'Oferta' })]);

        botonDe('Oferta')!.click();
        await fixture.whenStable();
        expect(document.activeElement).toBe(botonDe('Oferta'));
        expect(botonDe('Oferta')?.getAttribute('aria-label')).toBe('Plegar la columna Oferta');

        botonDe('Oferta')!.click();
        await fixture.whenStable();
        expect(document.activeElement).toBe(botonDe('Oferta'));
        expect(botonDe('Oferta')?.getAttribute('aria-expanded')).toBe('false');
      });

      it('al mover una tarjeta a una columna plegada, esa columna se despliega', async () => {
        await cargarTablero([TARJETA]);

        mover(TARJETA, 'Oferta');
        await fixture.whenStable();

        expect(columnaDe()).toBe('Oferta');
        expect(botonDe('Oferta')?.getAttribute('aria-expanded')).toBe('true');
        cambioDeEstado().flush(crearDetalle({ id: 1, estado: 'Oferta' }));
        lista().flush([{ ...TARJETA, estado: 'Oferta' }]);
      });

      it('al soltar en una columna plegada, también', async () => {
        await cargarTablero([TARJETA]);
        expect(botonDe('Enviada')?.getAttribute('aria-expanded')).toBe('false');

        soltar(TARJETA, 'Preparada', 'Enviada', true);
        await fixture.whenStable();

        // Ya tiene una tarjeta, así que queda abierta (y sin botón de plegar) con la tarjeta a la vista
        expect(columnaDe()).toBe('Enviada');
        expect(botonDe('Enviada')).toBeNull();
        cambioDeEstado().flush(crearDetalle({ id: 1, estado: 'Enviada' }));
        lista().flush([{ ...TARJETA, estado: 'Enviada' }]);
      });
    });

    describe('flechas laterales', () => {
      function carril(): HTMLElement {
        return elemento().querySelector<HTMLElement>('#columnas-tablero')!;
      }

      function flecha(sentido: 'anteriores' | 'siguientes'): HTMLButtonElement | null {
        return elemento().querySelector<HTMLButtonElement>(
          `button[aria-label="Ver columnas ${sentido}"]`,
        );
      }

      /** Caben 800 px de 1200: se puede desplazar hasta 400 */
      async function desplazarA(scrollLeft: number): Promise<void> {
        Object.defineProperties(carril(), {
          scrollWidth: { value: 1200, configurable: true },
          clientWidth: { value: 800, configurable: true },
          scrollLeft: { value: scrollLeft, configurable: true, writable: true },
        });
        carril().dispatchEvent(new Event('scroll'));
        await fixture.whenStable();
      }

      it('si todo cabe, no hay flechas y la barra de desplazamiento sigue oculta', async () => {
        await cargarTablero([TARJETA]);

        expect(flecha('anteriores')).toBeNull();
        expect(flecha('siguientes')).toBeNull();
        expect(carril().classList).toContain('scrollbar-oculta');
        expect(carril().classList).toContain('overflow-x-auto');
      });

      it('cada flecha sale solo si hay columnas ocultas hacia su lado', async () => {
        await cargarTablero([TARJETA]);

        await desplazarA(0);
        expect(flecha('anteriores')).toBeNull();
        expect(flecha('siguientes')?.getAttribute('aria-controls')).toBe('columnas-tablero');

        await desplazarA(200);
        expect(flecha('anteriores')?.getAttribute('aria-controls')).toBe('columnas-tablero');
        expect(flecha('siguientes')).not.toBeNull();

        await desplazarA(400);
        expect(flecha('anteriores')).not.toBeNull();
        expect(flecha('siguientes')).toBeNull();
      });

      it('al pulsarla avanza con un desplazamiento suave', async () => {
        await cargarTablero([TARJETA]);
        await desplazarA(0);
        const scrollBy = vi.fn();
        carril().scrollBy = scrollBy;

        flecha('siguientes')!.click();

        // jsdom no sitúa las columnas: la única parada que queda es el final
        expect(scrollBy).toHaveBeenCalledWith({ left: 400, behavior: 'smooth' });
      });

      it('sin animación si se prefiere menos movimiento', async () => {
        vi.spyOn(MediaMatcher.prototype, 'matchMedia').mockImplementation(
          (consulta: string) =>
            ({ matches: consulta.includes('reduced-motion') }) as MediaQueryList,
        );
        await cargarTablero([TARJETA]);
        await desplazarA(400);
        const scrollBy = vi.fn();
        carril().scrollBy = scrollBy;

        flecha('anteriores')!.click();

        expect(scrollBy).toHaveBeenCalledWith({ left: -400, behavior: 'instant' });
      });

      it('al llegar al final, el foco pasa a la otra flecha y no se pierde', async () => {
        await cargarTablero([TARJETA]);
        await desplazarA(0);
        carril().scrollBy = vi.fn();

        flecha('siguientes')!.focus();
        flecha('siguientes')!.click();
        await desplazarA(400);

        expect(flecha('siguientes')).toBeNull();
        expect(document.activeElement).toBe(flecha('anteriores'));
      });

      it('al arrastrar una tarjeta se apagan y dejan pasar el puntero al tablero', async () => {
        await cargarTablero([TARJETA]);
        await desplazarA(200);

        fixture.componentInstance['arrastrando'].set(TARJETA);
        await fixture.whenStable();

        for (const sentido of ['anteriores', 'siguientes'] as const) {
          expect(flecha(sentido)!.classList).toContain('opacity-0');
          expect(flecha(sentido)!.classList).not.toContain('pointer-events-auto');
        }
      });
    });

    it('en táctil hay que mantener pulsado para arrastrar: deslizar desplaza la página', async () => {
      await cargarTablero([TARJETA]);

      const arrastre = fixture.debugElement.query(By.directive(CdkDrag)).injector.get(CdkDrag);

      expect(arrastre.dragStartDelay).toEqual({ touch: 250, mouse: 0 });
    });

    describe('soltar', () => {
      it('sobre otra columna cambia el estado', async () => {
        await cargarTablero([TARJETA]);

        soltar(TARJETA, 'Preparada', 'Enviada', true);

        expect(cambioDeEstado().request.body).toEqual({ estado: 'Enviada' });
      });

      it('el aviso ofrece «Deshacer», que llama a la API y devuelve la tarjeta a su columna', async () => {
        await cargarTablero([TARJETA]);
        // Con reloj simulado no se puede usar whenStable: el pintado espera también a un temporizador
        vi.useFakeTimers();
        soltar(TARJETA, 'Preparada', 'Enviada', true);
        cambioDeEstado().flush(crearDetalle({ id: 1, estado: 'Enviada' }));
        lista().flush([{ ...TARJETA, estado: 'Enviada' }]);
        await vi.advanceTimersByTimeAsync(1);
        expect(columnaDe()).toBe('Enviada');

        const [mensaje, deshacer] = avisos.deshacible.mock.calls[0] as [string, () => boolean];
        expect(mensaje).toContain('pasa a Enviada');
        // Pasada la pausa del doble clic, que también frena el deshacer
        await vi.advanceTimersByTimeAsync(501);
        (document.activeElement as HTMLElement | null)?.blur();
        deshacer();
        const peticion = http.expectOne('/api/candidaturas/1/estado/deshacer');
        expect(peticion.request.body).toEqual({ cambioId: 1 });
        peticion.flush(crearDetalle({ id: 1, estado: 'Preparada' }));
        lista().flush([TARJETA]);
        await vi.advanceTimersByTimeAsync(1);

        expect(columnaDe()).toBe('Preparada');
        expect(avisos.exito).toHaveBeenCalledWith('Cambio deshecho.');
        // El foco no se queda en <body>: vuelve a la tarjeta, ya en su columna
        expect(document.activeElement).toBe(enlaceTarjeta());
      });

      it.each([
        'Hay un correo sin enviar para esta candidatura: ábrelo en la ficha y envíalo o descártalo.',
        'Antes, di en la ficha de la candidatura si el correo salió o no.',
      ])(
        'a Enviada con el correo a medias, el 409 CorreoEnMarcha enseña «%s» y la tarjeta vuelve',
        async (detalle) => {
          await cargarTablero([TARJETA]);

          soltar(TARJETA, 'Preparada', 'Enviada', true);
          await fixture.whenStable();
          expect(columnaDe()).toBe('Enviada');

          cambioDeEstado().flush(
            { status: 409, title: 'Conflicto', detail: detalle, codigo: 'CorreoEnMarcha' },
            { status: 409, statusText: 'Conflict' },
          );
          await fixture.whenStable();
          expect(columnaDe()).toBe('Preparada');
          // Como con cualquier 409, la lista se vuelve a pedir: sigue en Preparada
          lista().flush([TARJETA]);
          await fixture.whenStable();

          expect(columnaDe()).toBe('Preparada');
          expect(avisos.error.mock.calls).toEqual([[detalle]]);
          expect(avisos.deshacible).not.toHaveBeenCalled();
          expect(avisos.exito).not.toHaveBeenCalled();
        },
      );

      it('fuera de las columnas no mueve nada, aunque el CDK entregue la última visitada', async () => {
        await cargarTablero([TARJETA]);
        fixture.componentInstance['arrastrando'].set(TARJETA);

        soltar(TARJETA, 'Preparada', 'Enviada', false);

        http.expectNone('/api/candidaturas/1/estado');
        expect(fixture.componentInstance['arrastrando']()).toBeNull();
        await fixture.whenStable();
        expect(columnaDe()).toBe('Preparada');
      });

      it('en la misma columna no hace nada', async () => {
        await cargarTablero([TARJETA]);

        soltar(TARJETA, 'Preparada', 'Preparada', true);

        http.expectNone('/api/candidaturas/1/estado');
      });
    });

    describe('sePuedeSoltar', () => {
      function sePuede(de: EstadoCandidatura, a: EstadoCandidatura): boolean {
        return fixture.componentInstance['sePuedeSoltar'](
          { data: crearResumen({ estado: de }) } as CdkDrag<CandidaturaResumen>,
          { data: a } as CdkDropList<EstadoCandidatura>,
        );
      }

      it('deja entrar solo en las columnas permitidas', async () => {
        await cargarTablero([]);

        expect(sePuede('Preparada', 'Enviada')).toBe(true);
        expect(sePuede('Enviada', 'Preparada')).toBe(false);
        expect(sePuede('Enviada', 'Enviada')).toBe(false);
        expect(sePuede('Descartada', 'Enviada')).toBe(false);
        expect(sePuede('Descartada', 'Detectada')).toBe(true);
      });
    });

    describe('«Mover a…»', () => {
      it('lleva el foco a la tarjeta en su columna nueva', async () => {
        await cargarTablero([TARJETA]);

        mover(TARJETA, 'Enviada');
        await fixture.whenStable();

        expect(columnaDe()).toBe('Enviada');
        expect(document.activeElement).toBe(enlaceTarjeta());
        cambioDeEstado().flush(crearDetalle({ id: 1, estado: 'Enviada' }));
        lista().flush([{ ...TARJETA, estado: 'Enviada' }]);
      });

      it('un doble clic manda un solo POST, también si la API responde entre los dos', async () => {
        await cargarTablero([TARJETA]);

        mover(TARJETA, 'Enviada');
        mover(TARJETA, 'Enviada');
        cambioDeEstado().flush(crearDetalle({ id: 1, estado: 'Enviada' }));
        lista().flush([{ ...TARJETA, estado: 'Enviada' }]);

        mover(TARJETA, 'Enviada');

        http.expectNone('/api/candidaturas/1/estado');
      });

      it('si se cancela el diálogo, no queda un foco pendiente', async () => {
        await cargarTablero([TARJETA]);

        mover(TARJETA, 'Descartada');

        expect(abrirDialogo).toHaveBeenCalledTimes(1);
        expect(fixture.componentInstance['enfocarTrasMover']()).toBeNull();
      });

      it('si se ignora por haber otro movimiento en marcha, tampoco queda pendiente', async () => {
        await cargarTablero([TARJETA]);
        mover(TARJETA, 'Enviada');

        mover(TARJETA, 'Oferta');

        expect(fixture.componentInstance['enfocarTrasMover']()).toBeNull();
        cambioDeEstado().flush(crearDetalle({ id: 1, estado: 'Enviada' }));
        lista().flush([{ ...TARJETA, estado: 'Enviada' }]);
      });

      describe('si la API lo rechaza', () => {
        const RECHAZO = { detail: 'No se puede.' };

        it('la tarjeta vuelve y el foco va al inicio del tablero, no a <body>', async () => {
          await cargarTablero([TARJETA]);
          enlaceTarjeta().focus();

          mover(TARJETA, 'Enviada');
          await fixture.whenStable();
          expect(document.activeElement).toBe(enlaceTarjeta());

          cambioDeEstado().flush(RECHAZO, { status: 500, statusText: 'Server Error' });
          await fixture.whenStable();

          expect(columnaDe()).toBe('Preparada');
          expect(document.activeElement).toBe(inicio());
        });

        it('si mientras tanto se ha ido a otro sitio, no le quita el foco', async () => {
          await cargarTablero([TARJETA]);
          mover(TARJETA, 'Enviada');
          await fixture.whenStable();
          const buscador = elemento().querySelector<HTMLInputElement>('input[type="search"]')!;
          buscador.focus();

          cambioDeEstado().flush(RECHAZO, { status: 500, statusText: 'Server Error' });
          await fixture.whenStable();

          expect(document.activeElement).toBe(buscador);
        });

        it('no pasa nada si ya se ha salido del tablero', async () => {
          await cargarTablero([TARJETA]);
          mover(TARJETA, 'Enviada');

          fixture.destroy();

          expect(() =>
            cambioDeEstado().flush(RECHAZO, { status: 500, statusText: 'Server Error' }),
          ).not.toThrow();
        });
      });
    });

    it('dos tarjetas a la vez no se esperan entre sí', async () => {
      const otra = crearResumen({ id: 2, estado: 'Preparada' });
      await cargarTablero([TARJETA, otra]);

      mover(TARJETA, 'Enviada');
      mover(otra, 'Oferta');

      cambioDeEstado().flush(crearDetalle({ id: 1, estado: 'Enviada' }));
      http.expectOne('/api/candidaturas/2/estado').flush(crearDetalle({ id: 2, estado: 'Oferta' }));
      lista().flush([
        { ...TARJETA, estado: 'Enviada' },
        { ...otra, estado: 'Oferta' },
      ]);
    });
  });

  describe('en el móvil', () => {
    it('no hay columnas ni arrastre: es una lista', async () => {
      await crear(false);
      lista().flush([crearResumen()]);
      await fixture.whenStable();

      expect(elemento().querySelector('section[data-estado]')).toBeNull();
      expect(fixture.debugElement.query(By.directive(CdkDrag))).toBeNull();
      expect(elemento().querySelector('[data-candidatura="1"]')).not.toBeNull();
    });

    it('si la tarjeta sale de la lista filtrada, el foco va al filtro activo', async () => {
      await crear(false);
      const tarjeta = crearResumen({ id: 1, estado: 'Preparada' });
      lista().flush([tarjeta]);
      await fixture.whenStable();
      await pulsar('Preparada');

      mover(tarjeta, 'Enviada');
      await fixture.whenStable();

      expect(elemento().querySelector('[data-candidatura="1"]')).toBeNull();
      expect(document.activeElement).toBe(elemento().querySelector('[aria-pressed="true"]'));
      cambioDeEstado().flush(crearDetalle({ id: 1, estado: 'Enviada' }));
      lista().flush([{ ...tarjeta, estado: 'Enviada' }]);
    });
  });
});
