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
import {
  DatosDialogoPreparar,
  DialogoPreparar,
  TEXTO_CV_SIN_CARTA,
  TEXTO_RETOMADA,
  TEXTO_YA_ENVIANDO,
} from './dialogo-preparar';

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
        tieneCarta: true,
      },
    ],
    ...cambios,
  };
}

/** Los mismos dos CV, pero el segundo (Beta) sin su carta al lado */
function conBetaSinCarta(): OpcionesPreparacion {
  const opciones = conDosCv();
  return {
    ...opciones,
    cvsPartida: [opciones.cvsPartida[0], { ...opciones.cvsPartida[1], tieneCarta: false }],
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

  function botonEnviar(): HTMLButtonElement | null {
    return elemento().querySelector<HTMLButtonElement>('button[type="submit"]');
  }

  function titulo(): HTMLElement {
    return elemento().querySelector('h2')!;
  }

  /** El clic fuera no cuenta hasta medio segundo después de abrir (por el doble clic) */
  function clicFueraMasTarde(): void {
    const ahora = Date.now();
    vi.spyOn(Date, 'now').mockReturnValue(ahora + 1000);
    clicFuera.next(new MouseEvent('click'));
  }

  /** Un 409 de «ya hay una en marcha», como lo da la API */
  const YA_HAY_UNA = {
    detail: 'Ya hay una preparación en marcha.',
    codigo: 'PreparacionActiva',
    preparacionActivaId: 3,
  };

  /** El botón de enviar, diga lo que diga */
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
      expect(botonEnviar()).toBeNull();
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
      expect(botonEnviar()).toBeNull();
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

    it('si falla la carga lo dice y «Reintentar» vuelve a pedirlas con el foco en el título', async () => {
      await crear();
      http
        .expectOne(URL_OPCIONES)
        .flush({ detail: 'Algo ha ido mal.' }, { status: 500, statusText: 'Error' });
      await fixture.whenStable();

      expect(elemento().querySelector('[role="alert"]')?.textContent).toContain('Algo ha ido mal.');
      boton('Reintentar')!.click();
      await fixture.whenStable();
      expect(document.activeElement).toBe(titulo());
      await responderOpciones();

      expect(botonEnviar()).not.toBeNull();
    });

    it('lo deja prerrellenado con lo que propone la app', async () => {
      await crear();
      await responderOpciones(conDosCv({ stackSugerido: 'NET', conCartaSugerida: false }));

      expect(elemento().querySelector('legend')?.textContent?.trim()).toBe('¿De qué CV partimos?');
      expect(radios()).toHaveLength(2);
      expect(radios()[0].checked).toBe(true);
      expect(radios()[1].checked).toBe(false);
      const sugerido = elemento().querySelectorAll('mat-radio-button')[0];
      expect(sugerido.textContent).toContain('CV_Ejemplo_Persona_NET_Acme.docx');
      expect(sugerido.textContent).toContain('Sugerido');
      expect(sugerido.textContent!.replace(/\s+/g, ' ')).toContain(
        'Candidaturas/Semana 2026-11-23 (23-29 nov) · modificado el 24 nov 2026',
      );
      expect(elemento().querySelectorAll('mat-radio-button')[1].textContent).not.toContain(
        'Sugerido',
      );
      expect(campoStack().value).toBe('NET');
      expect(casillaCarta().checked).toBe(false);
    });

    it('un CV en la raíz de la carpeta sale sin separador delante de la fecha', async () => {
      await crear();
      const opciones = crearOpciones();
      await responderOpciones({
        ...opciones,
        cvsPartida: [{ ...opciones.cvsPartida[0], carpeta: '' }],
      });

      const linea = elemento().querySelector('mat-radio-button span.text-xs')!.textContent!;
      expect(linea.replace(/\s+/g, ' ').trim()).toBe('modificado el 24 nov 2026');
    });

    it('enseña la carpeta de la semana y cómo se llamarán los archivos', async () => {
      await crear();
      await responderOpciones();

      expect(texto()).toContain('Se guardará en tu carpeta de currículums así');
      expect(texto()).toMatch(/Carpeta:\s*Semana 2026-11-30 \(30 nov - 6 dic\)/);
      expect(texto()).not.toContain('6 dic)/');
      expect(texto()).toMatch(/CV:\s*CV_Ejemplo_Persona_NET_Acme \(Word y PDF\)/);
      expect(texto()).toMatch(/Carta:\s*Carta_Presentacion_Ejemplo_Persona_Acme \(Word y PDF\)/);
    });

    it('los nombres y el botón siguen al stack y a la casilla de la carta', async () => {
      await crear();
      await responderOpciones();
      expect(botonEnviar()!.textContent!.trim()).toBe('Preparar CV y carta');

      await escribirStack('Angular');
      casillaCarta().click();
      await fixture.whenStable();

      expect(texto()).toMatch(/CV:\s*CV_Ejemplo_Persona_Angular_Acme \(Word y PDF\)/);
      expect(texto()).not.toContain('Carta_Presentacion');
      expect(botonEnviar()!.textContent!.trim()).toBe('Preparar CV');
    });

    it('sin stack sugerido no enseña como definitivo el nombre del CV de la API', async () => {
      await crear();
      await responderOpciones(crearOpciones({ stackSugerido: null }));

      await escribirStack('Angular');

      expect(texto()).not.toContain('CV_Ejemplo_Persona_NET_Acme (Word y PDF)');
      expect(texto()).toMatch(/CV:\s*con el stack que pongas \(Word y PDF\)/);
    });

    it('al salir del stack quita los puntos y los espacios', async () => {
      await crear();
      await responderOpciones();

      await escribirStack('.NET Core');
      campoStack().dispatchEvent(new Event('blur'));
      await fixture.whenStable();

      expect(campoStack().value).toBe('NETCore');
      expect(texto()).toContain('Sin puntos ni signos: NET, Angular, Java…');
    });

    it('explica que se trabaja sobre una copia y el gasto, sin cifras en USD', async () => {
      await crear();
      await responderOpciones();

      expect(texto()).toContain(
        'Claude trabaja sobre una copia: tu CV original no se toca. Tardará unos minutos; puedes cerrar esta ventana y ver cómo va en la ficha.',
      );
      expect(elemento().querySelector('#gasto-preparar')?.textContent?.trim()).toBe(
        'Usa parte de tu tope diario de Claude: más que analizar el encaje, porque redacta, revisa y corrige.',
      );
      expect(botonEnviar()!.getAttribute('aria-describedby')).toBe('gasto-preparar');
      expect(texto()).not.toMatch(/USD|\$/);
    });

    it('si ya hay una en marcha, la retoma y se cierra', async () => {
      await crear();
      await responderOpciones(crearOpciones({ preparacionActivaId: 4 }));

      http.expectOne(URL_PREPARACIONES).flush([crearPreparacion({ id: 4, estado: 'Redactando' })]);
      await fixture.whenStable();

      expect(cerrar).toHaveBeenCalledWith('preparando');
      expect(avisos.exito).toHaveBeenCalledWith(TEXTO_RETOMADA);
      expect(TEXTO_RETOMADA).toBe(
        'Ya se estaba preparando el CV de esta candidatura. Puedes ver cómo va en la ficha.',
      );
      expect(TestBed.inject(PreparacionesService).ultimaDe(12)?.id).toBe(4);
    });

    it('si la que había en marcha ya ha acabado, vuelve a cargar en vez de cerrarse', async () => {
      await crear();
      await responderOpciones(crearOpciones({ preparacionActivaId: 4 }));

      http.expectOne(URL_PREPARACIONES).flush([crearPreparacion({ id: 4, estado: 'Lista' })]);
      await fixture.whenStable();
      await responderOpciones();

      expect(cerrar).not.toHaveBeenCalled();
      expect(avisos.exito).not.toHaveBeenCalled();
      expect(botonEnviar()).not.toBeNull();
    });
  });

  it('si al retomar tampoco aparece la activa una segunda vez, lo dice y no insiste', async () => {
    await crear();
    await responderOpciones(crearOpciones({ preparacionActivaId: 4 }));
    http.expectOne(URL_PREPARACIONES).flush([crearPreparacion({ id: 4, estado: 'Lista' })]);
    await fixture.whenStable();

    await responderOpciones(crearOpciones({ preparacionActivaId: 4 }));
    http.expectOne(URL_PREPARACIONES).flush([crearPreparacion({ id: 4, estado: 'Lista' })]);
    await fixture.whenStable();

    http.expectNone(URL_OPCIONES);
    expect(elemento().querySelector('[role="alert"]')?.textContent).toContain(
      'No se encuentra la preparación en marcha.',
    );
    expect(cerrar).not.toHaveBeenCalled();
  });

  describe('sin análisis del encaje', () => {
    const SIN_ENCAJE = crearOpciones({
      encajeAnalizado: false,
      puedePreparar: false,
      motivo: 'Falta analizar el encaje.',
    });

    it('avisa sin pintar el formulario y la acción principal es analizarlo', async () => {
      await crear();
      await responderOpciones(SIN_ENCAJE);

      expect(texto()).toContain('Analiza primero el encaje');
      expect(texto()).not.toContain('Falta analizar el encaje.');
      expect(elemento().querySelector('fieldset')).toBeNull();
      expect(texto()).not.toContain('Se guardará en tu carpeta');
      expect(botonEnviar()).toBeNull();
      const analizar = boton('Analizar encaje con Claude')!;
      expect(analizar.hasAttribute('mat-flat-button')).toBe(true);
      expect(analizar.closest('mat-dialog-actions')).not.toBeNull();
      expect(elemento().querySelector('#falta-preparar button')).toBeNull();
      expect(elemento().querySelector('#gasto-analizar')?.textContent?.trim()).toBe(
        'Usa un poco de tu tope diario de Claude.',
      );
      expect(boton('Cancelar')).toBeDefined();

      analizar.click();
      expect(cerrar).toHaveBeenCalledWith('analizar');
    });

    it('con el análisis en marcha pide esperar y solo deja cerrar', async () => {
      await crear({ puedeAnalizar: false, analizando: true });
      await responderOpciones(SIN_ENCAJE);

      expect(boton('Analizar encaje con Claude')).toBeUndefined();
      expect(texto()).toContain(
        'El análisis del encaje ya está en marcha. Cuando acabe, pulsa otra vez «Preparar CV y carta» en la ficha.',
      );
      expect(boton('Cerrar')).toBeDefined();
    });

    it('si no se puede analizar desde aquí, dice cómo seguir', async () => {
      await crear({ puedeAnalizar: false, analizando: false });
      await responderOpciones(SIN_ENCAJE);

      expect(texto()).toContain(
        'Cierra esta ventana, analiza el encaje en la ficha y, cuando acabe, pulsa otra vez «Preparar CV y carta».',
      );
      expect(boton('Cerrar')).toBeDefined();
    });
  });

  it('si no se puede preparar, dice el motivo, sin formulario y solo con «Cerrar»', async () => {
    await crear();
    await responderOpciones(
      crearOpciones({ puedePreparar: false, motivo: 'La oferta ya no está publicada.' }),
    );

    expect(elemento().querySelector('#falta-preparar')?.textContent).toContain(
      'La oferta ya no está publicada.',
    );
    expect(elemento().querySelector('fieldset')).toBeNull();
    expect(botonEnviar()).toBeNull();
    expect(boton('Cerrar')).toBeDefined();
  });

  describe('al preparar', () => {
    it('manda el CV, el stack y la carta (sin el canal) y se cierra con la preparación seguida', async () => {
      await crear();
      await responderOpciones(conDosCv());

      radios()[1].click();
      await escribirStack(' Angular ');
      await pulsarPreparar();

      expect(botonEnviar()!.textContent!.trim()).toBe('Enviando…');
      expect(campoStack().disabled).toBe(true);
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

    it('con Intro desde el stack, «.NET» se limpia y se manda «NET»', async () => {
      await crear();
      await responderOpciones();

      await escribirStack('.NET');
      await pulsarPreparar();

      expect(http.expectOne(URL_PREPARACIONES).request.body.stack).toBe('NET');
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

    it('mientras se pide no se cierra con Esc ni con el clic fuera, ni se manda dos veces', async () => {
      await crear();
      await responderOpciones();

      await pulsarPreparar();
      await pulsarPreparar();
      teclas.next(new KeyboardEvent('keydown', { key: 'Escape' }));
      clicFueraMasTarde();

      expect(http.match(URL_PREPARACIONES)).toHaveLength(1);
      expect(cerrar).not.toHaveBeenCalled();
    });

    it('si ya hay una petición igual en vuelo no dice que falten los agentes', async () => {
      await crear();
      await responderOpciones();
      const otra = { rutaCvPartida: RUTA_ACME, stack: 'NET', conCarta: true };
      TestBed.inject(PreparacionesService).preparar(12, otra).subscribe();

      await pulsarPreparar();

      expect(elemento().querySelector('[role="alert"]')?.textContent).toContain(TEXTO_YA_ENVIANDO);
      expect(texto()).not.toContain('desde aquí');
      expect(campoStack().disabled).toBe(false);
      http.expectOne(URL_PREPARACIONES).flush(crearPreparacion());
    });

    it('con el 409 de «ya hay una en marcha» la retoma', async () => {
      await crear();
      await responderOpciones();
      await pulsarPreparar();

      http
        .expectOne((r) => r.method === 'POST' && r.url === URL_PREPARACIONES)
        .flush(YA_HAY_UNA, { status: 409, statusText: 'Conflict' });
      await fixture.whenStable();
      expect(document.activeElement).toBe(titulo());
      http
        .expectOne((r) => r.method === 'GET' && r.url === URL_PREPARACIONES)
        .flush([crearPreparacion({ id: 3, estado: 'Revisando' })]);
      await fixture.whenStable();

      expect(cerrar).toHaveBeenCalledWith('preparando');
      expect(avisos.exito).toHaveBeenCalledWith(TEXTO_RETOMADA);
    });

    it('con un 409 de «ya hay una» cuya lista no la trae activa, vuelve a cargar', async () => {
      await crear();
      await responderOpciones();
      await pulsarPreparar();

      http
        .expectOne((r) => r.method === 'POST' && r.url === URL_PREPARACIONES)
        .flush(YA_HAY_UNA, { status: 409, statusText: 'Conflict' });
      await fixture.whenStable();
      http
        .expectOne((r) => r.method === 'GET' && r.url === URL_PREPARACIONES)
        .flush([crearPreparacion({ id: 3, estado: 'Error' })]);
      await fixture.whenStable();
      await responderOpciones();

      expect(cerrar).not.toHaveBeenCalled();
      expect(botonEnviar()!.textContent!.trim()).toBe('Preparar CV y carta');
    });

    it('otro 409 (sin el código ni el id) se queda en el diálogo con su detalle', async () => {
      await crear();
      await responderOpciones();
      await pulsarPreparar();

      http
        .expectOne(URL_PREPARACIONES)
        .flush(
          { detail: 'La candidatura ya no está en Detectada.' },
          { status: 409, statusText: 'Conflict' },
        );
      await fixture.whenStable();

      http.expectNone((r) => r.method === 'GET' && r.url === URL_PREPARACIONES);
      expect(elemento().querySelector('[role="alert"]')?.textContent).toContain(
        'La candidatura ya no está en Detectada.',
      );
      expect(cerrar).not.toHaveBeenCalled();
      expect(botonEnviar()!.getAttribute('aria-disabled')).not.toBe('true');
      expect(campoStack().disabled).toBe(false);
    });

    it.each([
      ['TopeDiario', 'Hoy ya has llegado al tope de uso de Claude. Podrás seguir mañana.'],
      ['OfertaCerrada', 'La oferta ya está cerrada, así que no se prepara nada para ella.'],
    ])('un 409 %s se explica con el texto de su código, sin cifras', async (codigo, texto) => {
      await crear();
      await responderOpciones();
      await pulsarPreparar();

      http
        .expectOne(URL_PREPARACIONES)
        .flush({ detail: 'Hoy van 4,50 USD.', codigo }, { status: 409, statusText: 'Conflict' });
      await fixture.whenStable();

      expect(elemento().querySelector('[role="alert"]')?.textContent?.trim()).toBe(texto);
      expect(elemento().textContent).not.toContain('USD');
    });

    it('los errores de un campo salen en su campo, también en la lista de CV', async () => {
      await crear();
      await responderOpciones();
      await pulsarPreparar();

      http.expectOne(URL_PREPARACIONES).flush(
        {
          title: 'Datos no válidos.',
          errors: { stack: ['El stack no es válido.'], rutaCvPartida: ['Ese CV ya no existe.'] },
        },
        { status: 400, statusText: 'Bad Request' },
      );
      await fixture.whenStable();

      expect(texto()).toContain('El stack no es válido.');
      const grupo = elemento().querySelector('mat-radio-group')!;
      expect(grupo.getAttribute('aria-invalid')).toBe('true');
      expect(
        elemento().querySelector(`#${grupo.getAttribute('aria-describedby')}`)?.textContent,
      ).toContain('Ese CV ya no existe.');
      expect(cerrar).not.toHaveBeenCalled();
      expect(botonEnviar()!.getAttribute('aria-disabled')).not.toBe('true');
    });

    it('tras un error se puede cerrar otra vez con Esc', async () => {
      await crear();
      await responderOpciones();
      await pulsarPreparar();
      http
        .expectOne(URL_PREPARACIONES)
        .flush({ detail: 'Algo falla.' }, { status: 500, statusText: 'Error' });
      await fixture.whenStable();

      teclas.next(new KeyboardEvent('keydown', { key: 'Escape' }));

      expect(cerrar).toHaveBeenCalledWith();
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
      expect(document.activeElement).toBe(titulo());
    });
  });

  describe('la carta de presentación', () => {
    function notaCarta(): HTMLElement | null {
      return elemento().querySelector('#nota-carta');
    }

    function errorCarta(): HTMLElement | null {
      return elemento().querySelector('#error-carta');
    }

    function cartaBloqueada(): boolean {
      return casillaCarta().getAttribute('aria-disabled') === 'true';
    }

    async function elegirCv(posicion: number): Promise<void> {
      radios()[posicion].click();
      await fixture.whenStable();
    }

    /** Pide preparar y la API responde 400 en `conCarta` */
    async function rechazarCarta(): Promise<void> {
      await pulsarPreparar();
      http.expectOne(URL_PREPARACIONES).flush(
        {
          title: 'Datos no válidos.',
          errors: {
            conCarta: ['Este CV no tiene su carta al lado: desmarca la carta o elige otro CV.'],
          },
        },
        { status: 400, statusText: 'Bad Request' },
      );
      await fixture.whenStable();
    }

    it('con un CV que la tiene se puede marcar y no lleva explicación', async () => {
      await crear();
      await responderOpciones(conBetaSinCarta());

      expect(casillaCarta().checked).toBe(true);
      expect(cartaBloqueada()).toBe(false);
      expect(notaCarta()).toBeNull();
      expect(casillaCarta().getAttribute('aria-describedby') ?? '').toBe('');
    });

    it('si el CV sugerido no la tiene, sale desmarcada, sin poder marcarla y explicando por qué', async () => {
      await crear();
      const opciones = crearOpciones({ conCartaSugerida: false });
      await responderOpciones({
        ...opciones,
        cvsPartida: [{ ...opciones.cvsPartida[0], tieneCarta: false }],
      });

      expect(casillaCarta().checked).toBe(false);
      expect(cartaBloqueada()).toBe(true);
      expect(TEXTO_CV_SIN_CARTA).toBe('Este CV no tiene su carta de presentación al lado.');
      expect(notaCarta()?.textContent?.trim()).toBe(TEXTO_CV_SIN_CARTA);
      expect(casillaCarta().getAttribute('aria-describedby')).toBe('nota-carta');

      casillaCarta().click();
      await fixture.whenStable();

      expect(casillaCarta().checked).toBe(false);
      expect(texto()).not.toContain('Carta_Presentacion');
      expect(botonEnviar()!.textContent!.trim()).toBe('Preparar CV');
    });

    it('al elegir un CV sin ella se desmarca y se manda sin carta', async () => {
      await crear();
      await responderOpciones(conBetaSinCarta());

      await elegirCv(1);

      expect(casillaCarta().checked).toBe(false);
      expect(cartaBloqueada()).toBe(true);
      expect(notaCarta()?.textContent?.trim()).toBe(TEXTO_CV_SIN_CARTA);
      expect(texto()).not.toContain('Carta_Presentacion');
      expect(botonEnviar()!.textContent!.trim()).toBe('Preparar CV');

      await escribirStack('Angular');
      await pulsarPreparar();

      expect(http.expectOne(URL_PREPARACIONES).request.body).toEqual({
        rutaCvPartida: RUTA_BETA,
        stack: 'Angular',
        conCarta: false,
      });
    });

    it('al volver a un CV con carta se puede marcar otra vez y queda como estaba', async () => {
      await crear();
      await responderOpciones(conBetaSinCarta());

      await elegirCv(1);
      await elegirCv(0);

      expect(cartaBloqueada()).toBe(false);
      expect(casillaCarta().checked).toBe(true);
      expect(notaCarta()).toBeNull();
      expect(texto()).toMatch(/Carta:\s*Carta_Presentacion_Ejemplo_Persona_Acme/);
    });

    it('si se había desmarcado, al volver a un CV con carta no se marca sola', async () => {
      await crear();
      await responderOpciones(conBetaSinCarta());
      casillaCarta().click();
      await fixture.whenStable();

      await elegirCv(1);
      await elegirCv(0);

      expect(cartaBloqueada()).toBe(false);
      expect(casillaCarta().checked).toBe(false);
    });

    it('tras un error al preparar con un CV sin carta, sigue sin poder marcarse', async () => {
      await crear();
      await responderOpciones(conBetaSinCarta());
      await elegirCv(1);
      await pulsarPreparar();

      http
        .expectOne(URL_PREPARACIONES)
        .flush({ detail: 'Algo falla.' }, { status: 500, statusText: 'Error' });
      await fixture.whenStable();

      expect(campoStack().disabled).toBe(false);
      expect(cartaBloqueada()).toBe(true);
      expect(casillaCarta().checked).toBe(false);
    });

    it('si la API dice que el CV ya no la tiene, lo enseña bajo la casilla', async () => {
      await crear();
      await responderOpciones(conBetaSinCarta());

      await rechazarCarta();

      expect(errorCarta()?.getAttribute('role')).toBe('alert');
      expect(errorCarta()?.textContent?.trim()).toBe(
        'Este CV no tiene su carta al lado: desmarca la carta o elige otro CV.',
      );
      expect(casillaCarta().getAttribute('aria-describedby')).toBe('error-carta');
      expect(elemento().querySelectorAll('[role="alert"]')).toHaveLength(1);
      expect(cerrar).not.toHaveBeenCalled();

      casillaCarta().click();
      await fixture.whenStable();

      expect(errorCarta()).toBeNull();
      expect(casillaCarta().getAttribute('aria-describedby') ?? '').toBe('');
    });

    it('el error de la API se va al elegir otro CV', async () => {
      await crear();
      await responderOpciones(conDosCv());
      await rechazarCarta();

      await elegirCv(1);

      expect(errorCarta()).toBeNull();
      expect(casillaCarta().checked).toBe(true);
    });
  });

  it('Esc lo cierra sin más', async () => {
    await crear();
    await responderOpciones();

    teclas.next(new KeyboardEvent('keydown', { key: 'Escape' }));

    expect(cerrar).toHaveBeenCalledWith();
  });

  it('el clic fuera lo cierra sin más', async () => {
    await crear();
    await responderOpciones();

    clicFueraMasTarde();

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
