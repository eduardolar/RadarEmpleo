import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { Subject } from 'rxjs';
import { SistemaService } from '../../../core/services/sistema.service';
import { crearSistemaInfo } from '../../../core/utils/sistema-de-prueba';
import { AvisosService } from '../../../shared/services/avisos.service';
import { OpcionesPreparacion } from '../../interfaces/preparacion.interface';
import { PreparacionesService } from '../../services/preparaciones.service';
import { crearOpciones, crearPreparacion } from '../../utils/preparacion-de-prueba';
import { DatosDialogoPreparar, DialogoPreparar } from './dialogo-preparar';

const URL_OPCIONES = '/api/candidaturas/12/preparaciones/opciones';
const URL_PREPARACIONES = '/api/candidaturas/12/preparaciones';
const RUTA_ACME = 'Candidaturas/Semana 2026-11-23 (23-29 nov)/CV_Ejemplo_Persona_NET_Acme.docx';
const RUTA_BETA = 'Candidaturas/Semana 2026-11-16 (16-22 nov)/CV_Ejemplo_Persona_Angular_Beta.docx';

const DATOS: DatosDialogoPreparar = {
  candidaturaId: 12,
  empresa: 'Acme',
  puesto: 'Desarrollador .NET',
  puedeAnalizar: true,
  analizando: false,
};

/** Dos CV de partida: el sugerido (Acme) primero */
function conDosCv(cambios: Partial<OpcionesPreparacion> = {}): OpcionesPreparacion {
  const opciones = crearOpciones();
  return {
    ...opciones,
    cvsPartida: [
      ...opciones.cvsPartida,
      {
        rutaRelativa: RUTA_BETA,
        nombreArchivo: 'CV_Ejemplo_Persona_Angular_Beta.docx',
        carpeta: 'Candidaturas/Semana 2026-11-16 (16-22 nov)',
        fechaModificacion: '2026-11-17T09:00:00Z',
      },
    ],
    ...cambios,
  };
}

describe('DialogoPreparar', () => {
  let fixture: ComponentFixture<DialogoPreparar>;
  let http: HttpTestingController;
  let cerrar: ReturnType<typeof vi.fn>;
  let teclas: Subject<KeyboardEvent>;
  let clicFuera: Subject<MouseEvent>;
  let avisos: Record<'exito' | 'error', ReturnType<typeof vi.fn>>;

  /** Con `agentes` false, opciones() acaba sin pedir nada */
  async function crear(datos: Partial<DatosDialogoPreparar> = {}, agentes = true): Promise<void> {
    cerrar = vi.fn();
    teclas = new Subject();
    clicFuera = new Subject();
    avisos = { exito: vi.fn(), error: vi.fn() };
    TestBed.configureTestingModule({
      imports: [DialogoPreparar],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: MAT_DIALOG_DATA, useValue: { ...DATOS, ...datos } },
        {
          provide: MatDialogRef,
          useValue: { close: cerrar, keydownEvents: () => teclas, backdropClick: () => clicFuera },
        },
        { provide: AvisosService, useValue: avisos },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(SistemaService).cargarInfo();
    http
      .expectOne('/api/sistema/info')
      .flush(crearSistemaInfo({ agentesDisponibles: agentes, agentesHabilitados: agentes }));
    fixture = TestBed.createComponent(DialogoPreparar);
    await fixture.whenStable();
  }

  async function responderOpciones(opciones: OpcionesPreparacion = crearOpciones()): Promise<void> {
    http.expectOne(URL_OPCIONES).flush(opciones);
    await fixture.whenStable();
  }

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  function elemento(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  function texto(): string {
    return elemento().textContent!.replace(/\s+/g, ' ');
  }

  function boton(nombre: string): HTMLButtonElement | undefined {
    return [...elemento().querySelectorAll('button')].find((b) => b.textContent?.trim() === nombre);
  }

  function radios(): HTMLInputElement[] {
    return [...elemento().querySelectorAll<HTMLInputElement>('mat-radio-button input')];
  }

  function campoStack(): HTMLInputElement {
    return elemento().querySelector<HTMLInputElement>('[formcontrolname="stack"]')!;
  }

  function casillaCarta(): HTMLInputElement {
    return elemento().querySelector<HTMLInputElement>('mat-checkbox input')!;
  }

  async function escribirStack(valor: string): Promise<void> {
    campoStack().value = valor;
    campoStack().dispatchEvent(new Event('input'));
    await fixture.whenStable();
  }

  /** El botón de enviar, se llame «Preparar» o «Preparando…» */
  async function pulsarPreparar(): Promise<void> {
    elemento().querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    await fixture.whenStable();
  }

  describe('al abrir', () => {
    it('mientras carga lo dice y solo deja cerrar', async () => {
      await crear();

      expect(elemento().querySelector('[role="status"]')?.textContent).toContain(
        'Mirando qué CV y qué stack encajan con la oferta…',
      );
      expect(boton('Preparar')).toBeUndefined();
      boton('Cerrar')!.click();
      expect(cerrar).toHaveBeenCalledWith();
      http.expectOne(URL_OPCIONES);
    });

    it('sin agentes desde aquí no se queda cargando: dice por qué', async () => {
      await crear({}, false);

      http.expectNone(URL_OPCIONES);
      expect(texto()).not.toContain('Mirando qué CV');
      expect(elemento().querySelector('[role="status"]')?.textContent).toContain(
        'Los agentes de Claude están apagados en la configuración de la app.',
      );
      expect(boton('Preparar')).toBeUndefined();
    });

    it('con un 403 no se queda cargando y dice que ahora no se puede usar Claude desde aquí', async () => {
      await crear();

      http
        .expectOne(URL_OPCIONES)
        .flush({ detail: 'No.' }, { status: 403, statusText: 'Forbidden' });
      await fixture.whenStable();

      expect(texto()).toContain('Ahora mismo no se puede usar Claude desde aquí.');
      expect(texto()).not.toContain('Mirando qué CV');
    });

    it('si falla la carga lo dice y «Reintentar» vuelve a pedirlas', async () => {
      await crear();
      http
        .expectOne(URL_OPCIONES)
        .flush({ detail: 'Algo ha ido mal.' }, { status: 500, statusText: 'Error' });
      await fixture.whenStable();

      expect(elemento().querySelector('[role="alert"]')?.textContent).toContain('Algo ha ido mal.');
      boton('Reintentar')!.click();
      await fixture.whenStable();
      await responderOpciones();

      expect(boton('Preparar')).toBeDefined();
    });

    it('lo deja prerrellenado con lo que propone la app', async () => {
      await crear();
      await responderOpciones(conDosCv({ stackSugerido: 'NET', conCartaSugerida: false }));

      expect(radios()).toHaveLength(2);
      expect(radios()[0].checked).toBe(true);
      expect(radios()[1].checked).toBe(false);
      const sugerido = elemento().querySelectorAll('mat-radio-button')[0];
      expect(sugerido.textContent).toContain('CV_Ejemplo_Persona_NET_Acme.docx');
      expect(sugerido.textContent).toContain('Sugerido');
      expect(sugerido.textContent).toContain('24 nov 2026');
      expect(elemento().querySelectorAll('mat-radio-button')[1].textContent).not.toContain(
        'Sugerido',
      );
      expect(campoStack().value).toBe('NET');
      expect(casillaCarta().checked).toBe(false);
    });

    it('enseña la carpeta de la semana y cómo se llamarán los archivos', async () => {
      await crear();
      await responderOpciones();

      expect(texto()).toContain('Semana 2026-11-30 (30 nov - 6 dic)/');
      expect(texto()).toContain('CV_Ejemplo_Persona_NET_Acme.docx y .pdf');
      expect(texto()).toContain('Carta_Presentacion_Ejemplo_Persona_Acme.docx y .pdf');
    });

    it('los nombres siguen al stack y a la casilla de la carta', async () => {
      await crear();
      await responderOpciones();

      await escribirStack('Angular');
      casillaCarta().click();
      await fixture.whenStable();

      expect(texto()).toContain('CV_Ejemplo_Persona_Angular_Acme.docx y .pdf');
      expect(texto()).not.toContain('Carta_Presentacion');
    });

    it('sin cifras en USD', async () => {
      await crear();
      await responderOpciones();

      expect(texto()).not.toMatch(/USD|\$/);
      expect(texto()).toContain('Usa un poco de tu tope diario de Claude.');
    });

    it('si ya hay una en marcha, la retoma y se cierra', async () => {
      await crear();
      await responderOpciones(crearOpciones({ preparacionActivaId: 4 }));

      http.expectOne(URL_PREPARACIONES).flush([crearPreparacion({ id: 4, estado: 'Redactando' })]);
      await fixture.whenStable();

      expect(cerrar).toHaveBeenCalledWith('preparando');
      expect(avisos.exito).toHaveBeenCalledWith(
        'Ya había una preparación en marcha para esta candidatura: sigue con ella.',
      );
      expect(TestBed.inject(PreparacionesService).ultimaDe(12)?.id).toBe(4);
    });
  });

  describe('sin análisis del encaje', () => {
    const SIN_ENCAJE = crearOpciones({
      encajeAnalizado: false,
      puedePreparar: false,
      motivo: 'Falta analizar el encaje.',
    });

    it('avisa, ofrece analizarlo y no deja preparar', async () => {
      await crear();
      await responderOpciones(SIN_ENCAJE);

      expect(texto()).toContain('Analiza primero el encaje');
      expect(texto()).not.toContain('Falta analizar el encaje.');
      const preparar = boton('Preparar')!;
      expect(preparar.getAttribute('aria-disabled')).toBe('true');
      expect(preparar.getAttribute('aria-describedby')).toBe('falta-preparar gasto-preparar');

      await pulsarPreparar();
      http.expectNone(URL_PREPARACIONES);

      boton('Analizar encaje con Claude')!.click();
      expect(cerrar).toHaveBeenCalledWith('analizar');
    });

    it('con el análisis en marcha pide esperar, sin botón', async () => {
      await crear({ puedeAnalizar: false, analizando: true });
      await responderOpciones(SIN_ENCAJE);

      expect(boton('Analizar encaje con Claude')).toBeUndefined();
      expect(texto()).toContain('El análisis ya está en marcha: cuando acabe, vuelve aquí.');
    });
  });

  it('si no se puede preparar, dice el motivo y el botón queda desactivado', async () => {
    await crear();
    await responderOpciones(
      crearOpciones({ puedePreparar: false, motivo: 'La oferta ya no está publicada.' }),
    );

    expect(elemento().querySelector('#falta-preparar')?.textContent).toContain(
      'La oferta ya no está publicada.',
    );
    expect(boton('Preparar')!.getAttribute('aria-disabled')).toBe('true');
    await pulsarPreparar();
    http.expectNone(URL_PREPARACIONES);
  });

  describe('al preparar', () => {
    it('manda el CV, el stack y la carta (sin el canal) y se cierra con la preparación seguida', async () => {
      await crear();
      await responderOpciones(conDosCv());

      radios()[1].click();
      await escribirStack(' Angular ');
      await pulsarPreparar();

      expect(boton('Preparando…')).toBeDefined();
      const peticion = http.expectOne(URL_PREPARACIONES);
      expect(peticion.request.method).toBe('POST');
      expect(peticion.request.body).toEqual({
        rutaCvPartida: RUTA_BETA,
        stack: 'Angular',
        conCarta: true,
      });
      peticion.flush(crearPreparacion({ id: 7 }), { status: 202, statusText: 'Accepted' });
      await fixture.whenStable();

      expect(cerrar).toHaveBeenCalledWith('preparando');
      expect(TestBed.inject(PreparacionesService).ultimaDe(12)?.id).toBe(7);
    });

    it('con un stack que no vale no manda nada y dice por qué', async () => {
      await crear();
      await responderOpciones();

      await escribirStack('C#');
      await pulsarPreparar();

      http.expectNone(URL_PREPARACIONES);
      expect(texto()).toContain('Solo letras y números, sin espacios ni signos (hasta 20).');
      expect(document.activeElement).toBe(campoStack());
    });

    it('sin stack pide que se escriba', async () => {
      await crear();
      await responderOpciones(crearOpciones({ stackSugerido: null }));

      await pulsarPreparar();

      http.expectNone(URL_PREPARACIONES);
      expect(texto()).toContain('El stack es obligatorio.');
    });

    it('sin ningún CV de partida lo dice y no manda nada', async () => {
      await crear();
      await responderOpciones(crearOpciones({ cvsPartida: [], rutaCvSugerida: null }));

      expect(texto()).toContain('No hay ningún CV en Word (.docx) del que partir');
      await pulsarPreparar();

      http.expectNone(URL_PREPARACIONES);
      expect(texto()).toContain('Elige el CV del que partir.');
    });

    it('mientras se pide no se cierra con Esc ni se manda dos veces', async () => {
      await crear();
      await responderOpciones();

      await pulsarPreparar();
      await pulsarPreparar();
      teclas.next(new KeyboardEvent('keydown', { key: 'Escape' }));

      expect(http.match(URL_PREPARACIONES)).toHaveLength(1);
      expect(cerrar).not.toHaveBeenCalled();
    });

    it('con un 409 retoma la que ya está en marcha', async () => {
      await crear();
      await responderOpciones();
      await pulsarPreparar();

      http
        .expectOne((r) => r.method === 'POST' && r.url === URL_PREPARACIONES)
        .flush({ detail: 'Ya hay una en marcha.' }, { status: 409, statusText: 'Conflict' });
      await fixture.whenStable();
      expect(document.activeElement).toBe(elemento().querySelector('h2'));
      http
        .expectOne((r) => r.method === 'GET' && r.url === URL_PREPARACIONES)
        .flush([crearPreparacion({ id: 3, estado: 'Revisando' })]);
      await fixture.whenStable();

      expect(cerrar).toHaveBeenCalledWith('preparando');
      expect(avisos.exito).toHaveBeenCalled();
    });

    it('los errores de un campo salen en su campo', async () => {
      await crear();
      await responderOpciones();
      await pulsarPreparar();

      http
        .expectOne(URL_PREPARACIONES)
        .flush(
          { title: 'Datos no válidos.', errors: { stack: ['El stack no es válido.'] } },
          { status: 400, statusText: 'Bad Request' },
        );
      await fixture.whenStable();

      expect(texto()).toContain('El stack no es válido.');
      expect(cerrar).not.toHaveBeenCalled();
      expect(boton('Preparar')!.getAttribute('aria-disabled')).not.toBe('true');
    });

    it('otro error se queda en el diálogo y deja volver a probar', async () => {
      await crear();
      await responderOpciones();
      await pulsarPreparar();

      http
        .expectOne(URL_PREPARACIONES)
        .flush({ detail: 'La oferta ya no está publicada.' }, { status: 422, statusText: 'X' });
      await fixture.whenStable();

      expect(elemento().querySelector('[role="alert"]')?.textContent).toContain(
        'La oferta ya no está publicada.',
      );
      expect(boton('Preparar')).toBeDefined();
    });

    it('con un 403 dice que ahora no se puede y el foco no se pierde', async () => {
      await crear();
      await responderOpciones();
      await pulsarPreparar();

      http
        .expectOne(URL_PREPARACIONES)
        .flush({ detail: 'No.' }, { status: 403, statusText: 'Forbidden' });
      await fixture.whenStable();

      expect(texto()).toContain('Ahora mismo no se puede usar Claude desde aquí.');
      expect(document.activeElement).toBe(elemento().querySelector('h2'));
    });
  });

  it('Esc y el clic fuera lo cierran sin más', async () => {
    await crear();
    await responderOpciones();

    teclas.next(new KeyboardEvent('keydown', { key: 'Escape' }));

    expect(cerrar).toHaveBeenCalledWith();
  });

  it('Cancelar lo cierra sin preparar nada', async () => {
    await crear();
    await responderOpciones();

    boton('Cancelar')!.click();

    expect(cerrar).toHaveBeenCalledWith();
    http.expectNone(URL_PREPARACIONES);
  });
});
