import { BreakpointObserver } from '@angular/cdk/layout';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { of, Subject } from 'rxjs';
import { PAUSA_CANCELAR_MS } from '../../../agentes/components/estado-ejecucion/estado-ejecucion';
import { NBSP } from '../../../agentes/utils/textos-ejecucion';
import { SistemaService } from '../../../core/services/sistema.service';
import { crearSistemaInfo } from '../../../core/utils/sistema-de-prueba';
import { crearDocumento } from '../../../documentos/utils/documento-de-prueba';
import { Preparacion } from '../../interfaces/preparacion.interface';
import { PreparacionesService } from '../../services/preparaciones.service';
import { crearPreparacion } from '../../utils/preparacion-de-prueba';
import {
  TEXTO_PERDIDA_PREPARACION,
  TEXTO_FALTA_COPIAR,
  TEXTO_SIN_USAR_IGUALMENTE,
  textoErrorPreparacion,
} from '../../utils/textos-preparacion';
import { PanelPreparacion } from './panel-preparacion';

const AHORA = new Date('2026-12-01T10:01:20Z');

describe('PanelPreparacion', () => {
  let fixture: ComponentFixture<PanelPreparacion>;
  let http: HttpTestingController;
  let abrirDialogo: ReturnType<typeof vi.fn>;
  let escritorio: boolean;

  beforeEach(() => {
    vi.useFakeTimers();
    vi.setSystemTime(AHORA);
    abrirDialogo = vi.fn(() => ({ afterClosed: () => of(true) }));
    escritorio = true;
    TestBed.configureTestingModule({
      imports: [PanelPreparacion],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: MatDialog, useValue: { open: abrirDialogo } },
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
    TestBed.inject(SistemaService).cargarInfo();
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles: true }));
  });

  afterEach(() => {
    fixture?.destroy();
    document.body.replaceChildren();
    http.verify();
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  /** Como la ficha: la versión del servicio, que es la que cambia al operar */
  function crear(
    cambios: Partial<Preparacion>,
    perdida = false,
    protegerDobleToque = false,
  ): HTMLElement {
    fixture = TestBed.createComponent(PanelPreparacion);
    fixture.componentRef.setInput('preparacion', crearPreparacion(cambios));
    fixture.componentRef.setInput('empresa', 'Acme');
    fixture.componentRef.setInput('perdida', perdida);
    fixture.componentRef.setInput('protegerDobleToque', protegerDobleToque);
    document.body.appendChild(fixture.nativeElement as HTMLElement);
    fixture.detectChanges();
    return elemento();
  }

  function cambiar(cambios: Partial<Preparacion>): void {
    fixture.componentRef.setInput('preparacion', crearPreparacion(cambios));
    fixture.detectChanges();
  }

  const elemento = () => fixture.nativeElement as HTMLElement;
  const marco = () => elemento().querySelector<HTMLElement>('[tabindex="-1"]')!;
  const region = () => elemento().querySelector('.panel-preparacion__anuncio')!;
  const anuncio = () => region().textContent!.trim();
  const botones = () =>
    [...elemento().querySelectorAll('button')].map((b) => b.textContent!.trim());
  const boton = (texto: string) =>
    [...elemento().querySelectorAll('button')].find((b) => b.textContent!.trim() === texto)!;
  const alerta = () => elemento().querySelector('[role="alert"]')?.textContent?.trim();

  describe('mientras trabaja', () => {
    it('marca el paso actual, el hecho y el pendiente, con la vuelta, y ofrece cancelar', () => {
      crear({ estado: 'Corrigiendo', vuelta: 1, fechaEstado: '2026-12-01T10:00:00Z' });

      const pasos = [...elemento().querySelectorAll('ol li')];
      expect(pasos.map((li) => li.getAttribute('data-situacion'))).toEqual([
        'hecho',
        'hecho',
        'actual',
      ]);
      expect(pasos.map((li) => li.textContent!.replace(/\s+/g, ' ').trim())).toEqual([
        'Redactar (hecho)',
        'Revisar (hecho)',
        'Corregir (vuelta 1 de 2)',
      ]);
      expect(elemento().textContent).toContain('Suele tardar unos minutos.');
      expect(elemento().querySelector('.panel-preparacion__insignia')).toBeNull();
      expect(pasos[2].getAttribute('aria-current')).toBe('step');
      expect(pasos[0].getAttribute('aria-current')).toBeNull();
      expect(anuncio()).toBe('Corrigiendo los fallos (vuelta 1 de 2)…');
      expect(elemento().querySelector('.panel-preparacion__reloj')?.textContent).toContain(
        `1${NBSP}min 20${NBSP}s`,
      );
      expect(botones()).toEqual(['Cancelar']);
      expect(boton('Cancelar').getAttribute('aria-label')).toBe(
        'Cancelar: Preparando el CV y la carta · Acme',
      );
      expect(elemento().textContent).not.toMatch(/USD|\$/);
    });

    it('en la primera revisión, revisando es el actual y corrigiendo queda pendiente', () => {
      crear({ estado: 'Revisando' });

      expect(
        [...elemento().querySelectorAll('ol li')].map((li) => li.getAttribute('data-situacion')),
      ).toEqual(['hecho', 'actual', 'pendiente']);
    });

    it('cancelar pide confirmación y solo cancela si se confirma', () => {
      abrirDialogo.mockReturnValueOnce({ afterClosed: () => of(false) });
      crear({ estado: 'Redactando' });

      boton('Cancelar').click();
      http.expectNone('/api/preparaciones/1/cancelar');
      expect(abrirDialogo.mock.calls[0][1].data).toEqual({
        titulo: 'Cancelar la preparación',
        mensaje:
          'Claude dejará de preparar el CV y la carta para Acme. Lo que ya ha gastado de tu tope de hoy no se recupera.',
        confirmar: 'Cancelar la preparación',
        cancelar: 'Seguir preparando',
      });

      boton('Cancelar').click();
      const peticion = http.expectOne('/api/preparaciones/1/cancelar');
      expect(peticion.request.method).toBe('POST');
      expect(peticion.request.body).toEqual({});
      peticion.flush(
        crearPreparacion({ estado: 'Cancelada', fechaEstado: '2026-12-01T10:02:00Z' }),
      );
    });

    it('si el botón con el foco desaparece, el foco vuelve al marco', () => {
      crear({ estado: 'Redactando' });
      boton('Cancelar').focus();

      cambiar({ estado: 'Error', puedeCancelar: false, puedeReintentar: false });
      fixture.detectChanges();

      expect(document.activeElement).toBe(marco());
    });

    it('si el foco salió del panel (clic fuera) y el botón desaparece, no lo recupera', async () => {
      crear({ estado: 'Redactando' });
      boton('Cancelar').focus();
      // focusout sin destino con el botón aún conectado: un clic en otra parte de la página
      boton('Cancelar').blur();
      await Promise.resolve();

      cambiar({ estado: 'Error', puedeCancelar: false, puedeReintentar: false });
      fixture.detectChanges();

      expect(document.activeElement).toBe(document.body);
    });

    it('si termina con la confirmación abierta, no pide cancelar y el foco no cae en <body>', async () => {
      const confirmacion = new Subject<boolean>();
      abrirDialogo.mockReturnValueOnce({ afterClosed: () => confirmacion });
      crear({ estado: 'Redactando' });
      boton('Cancelar').focus();
      boton('Cancelar').click();
      // El diálogo se lleva el foco
      boton('Cancelar').blur();
      await Promise.resolve();

      cambiar({ estado: 'Error', puedeCancelar: false, puedeReintentar: false });
      confirmacion.next(true);
      confirmacion.complete();
      fixture.detectChanges();

      http.expectNone('/api/preparaciones/1/cancelar');
      expect(document.activeElement).toBe(marco());
    });

    it('protegido del doble toque, «Cancelar» no hace caso durante un momento al salir', () => {
      crear({ estado: 'Redactando' }, false, true);

      boton('Cancelar').click();
      expect(abrirDialogo).not.toHaveBeenCalled();

      vi.advanceTimersByTime(PAUSA_CANCELAR_MS);
      boton('Cancelar').click();
      expect(abrirDialogo).toHaveBeenCalledTimes(1);
      http
        .expectOne('/api/preparaciones/1/cancelar')
        .flush(crearPreparacion({ estado: 'Cancelada' }));
    });
  });

  describe('lo que se anuncia', () => {
    it('el título es un encabezado y la frase solo se anuncia mientras trabaja o si se pierde', () => {
      crear({ estado: 'Redactando' });
      expect(elemento().querySelector('h3')?.textContent?.trim()).toBe(
        'Preparando el CV y la carta',
      );
      expect(region().getAttribute('role')).toBe('status');
      expect(region().getAttribute('aria-live')).toBe('polite');

      // Al terminar avisa la ficha: aquí no se repite
      cambiar({ estado: 'Error', error: 'Falló' });
      expect(region().getAttribute('aria-live')).toBe('off');

      fixture.componentRef.setInput('perdida', true);
      fixture.detectChanges();
      expect(region().getAttribute('aria-live')).toBe('polite');
    });
  });

  describe('lista', () => {
    it('dice que están listos, enlaza los PDF y enseña lo que ha cambiado, los puentes y las dudas', () => {
      crear({
        estado: 'Lista',
        veredicto: 'Lista',
        documentos: [
          crearDocumento({ id: 31, tipo: 'CV', extension: 'pdf' }),
          crearDocumento({ id: 32, tipo: 'Carta', extension: 'pdf' }),
          crearDocumento({ id: 33, tipo: 'CV', extension: 'docx' }),
        ],
        cambios: ['Resumen adaptado a .NET'],
        puentes: ['Habla del proyecto de pagos'],
        dudas: ['¿Inglés C1?'],
      });

      expect(anuncio()).toBe('El CV y la carta están listos y revisados.');
      const enlaces = [...elemento().querySelectorAll('a')];
      expect(enlaces.map((a) => [a.textContent!.trim(), a.getAttribute('href')])).toEqual([
        ['Abrir el CV (PDF)', '/api/documentos/31/archivo'],
        ['Abrir la carta (PDF)', '/api/documentos/32/archivo'],
      ]);
      expect(enlaces[0].getAttribute('target')).toBe('_blank');
      expect(elemento().textContent).toContain('«Semana 2026-11-30 (30 nov - 6 dic)»');
      expect(elemento().querySelector('.panel-preparacion__siguiente')?.textContent?.trim()).toBe(
        'Siguiente paso: resuelve las dudas de abajo, repasa el CV y la carta y envía la candidatura.',
      );
      expect(elemento().querySelector('.panel-preparacion__insignia')?.textContent?.trim()).toBe(
        'Lista',
      );
      expect([...elemento().querySelectorAll('h4')].map((h) => h.textContent!.trim())).toEqual([
        'Dudas para ti',
        'Lo que ha cambiado',
        'Qué decir en la entrevista',
      ]);
      expect(elemento().textContent).toContain('Habla del proyecto de pagos');
      expect(botones()).toEqual([]);
    });

    it('con algo que revisar a mano: insignia «Lista: revisa 2 cosas» y los avisos a la vista', () => {
      crear({
        estado: 'Lista',
        veredicto: 'Lista',
        conCarta: false,
        revisarAMano: [
          {
            documento: 'CV',
            tramo: 'p4.t1',
            texto: 'Pon «metodologías ágiles» en vez de «Scrum».',
          },
          { documento: null, tramo: null, texto: 'La fecha de la carta es de hace un mes.' },
        ],
        sugerencias: ['Nombra Angular en el titular.'],
        documentos: [crearDocumento({ id: 31, tipo: 'CV' })],
      });

      expect(anuncio()).toBe(
        'El CV está listo, pero tienes que revisar algo a mano antes de enviarlo.',
      );
      expect(elemento().querySelector('.panel-preparacion__insignia')?.textContent?.trim()).toBe(
        'Lista: revisa 2 cosas',
      );
      expect(elemento().querySelector('.panel-preparacion__siguiente')?.textContent?.trim()).toBe(
        'Siguiente paso: corrige lo que se indica abajo, repasa el CV y envía la candidatura.',
      );
      const aMano = elemento().querySelector('.panel-preparacion__a-mano')!;
      expect(aMano.querySelector('h4')?.textContent?.trim()).toBe('Revisa a mano antes de enviar');
      expect(aMano.querySelector('p')?.textContent?.trim()).toBe(
        'La app no cambia fechas, datos de contacto ni titulaciones. Abre «CV_Ejemplo_Persona_NET_MarcoTalento.docx» en Curriculum, carpeta «Semana 2026-11-30 (30 nov - 6 dic)». Corrígelo en el Word, guárdalo y pulsa «Ya lo he corregido»: la app vuelve a sacar el PDF (tarda unos segundos).',
      );
      expect([...aMano.querySelectorAll('li')].map((li) => li.textContent!.trim())).toEqual([
        'En el CV, pon «metodologías ágiles» en vez de «Scrum».',
        'La fecha de la carta es de hace un mes.',
      ]);
      // Va antes que lo demás y aparte de las sugerencias, que siguen en su sitio
      expect([...elemento().querySelectorAll('h4')].map((h) => h.textContent!.trim())).toEqual([
        'Revisa a mano antes de enviar',
        'Sugerencias del revisor',
      ]);
    });

    it('ya enviada, el bloque sigue, pero sin «antes de enviar»', () => {
      crear({
        estado: 'Lista',
        revisarAMano: [{ documento: 'CV', tramo: null, texto: 'Pon «metodologías ágiles».' }],
      });
      fixture.componentRef.setInput('pasoEnvio', 'hecho');
      fixture.detectChanges();

      const aMano = elemento().querySelector('.panel-preparacion__a-mano')!;
      expect(aMano.querySelector('h4')?.textContent?.trim()).toBe(
        'Lo que el revisor vio en partes que la app no cambia',
      );
      expect(aMano.querySelector('p')).toBeNull();
      expect(aMano.querySelector('li')?.textContent?.trim()).toBe(
        'En el CV, pon «metodologías ágiles».',
      );
    });

    it('sin nada que revisar a mano no enseña el bloque', () => {
      crear({ estado: 'Lista', veredicto: 'Lista' });

      expect(elemento().querySelector('.panel-preparacion__a-mano')).toBeNull();
      expect(elemento().querySelector('.panel-preparacion__insignia')?.textContent?.trim()).toBe(
        'Lista',
      );
    });

    it('si ninguno de sus PDF sigue en su sitio, lo dice', () => {
      crear({
        estado: 'Lista',
        documentos: [crearDocumento({ id: 31, extension: 'pdf', encontrado: false })],
      });

      expect(elemento().querySelectorAll('a')).toHaveLength(0);
      expect(elemento().textContent).toContain(
        'Los PDF no están en la carpeta «Semana 2026-11-30 (30 nov - 6 dic)» de Curriculum',
      );
    });

    it('en el móvil no ofrece abrir los PDF, como «CV y carta»; sí dice dónde están', () => {
      escritorio = false;
      crear({ estado: 'Lista', documentos: [crearDocumento({ id: 31, extension: 'pdf' })] });

      expect(elemento().querySelectorAll('a')).toHaveLength(0);
      expect(elemento().textContent).toContain('Los archivos están en Curriculum');
    });

    it('dada por buena con fallos: lo dice y los enseña', () => {
      crear({
        estado: 'Lista',
        aceptadaPorEduardo: true,
        fallos: [
          { documento: 'CV', tramo: null, cita: null, problema: 'Largo', arreglo: 'Acorta' },
        ],
      });

      expect(anuncio()).toBe('Lista: la has dado por buena aunque el revisor encontró fallos.');
      expect(elemento().textContent).toContain('Los fallos que diste por buenos');
    });
  });

  describe('con fallos', () => {
    const FALLO = {
      documento: 'Carta' as const,
      tramo: 'p2.t1',
      cita: 'Soy experto en todo',
      problema: 'Exagera',
      arreglo: 'Concreta con un proyecto',
    };

    it('enseña cada fallo con su cita, el problema y el arreglo, y las dos salidas', () => {
      crear({ estado: 'ConFallos', vuelta: 2, fallos: [FALLO] });

      const fallo = elemento().querySelector('.panel-preparacion__fallos li')!.textContent!;
      expect(fallo).toContain('En la carta: Exagera');
      expect(fallo).toContain('«Soy experto en todo»');
      expect(fallo).toContain('Cómo arreglarlo: Concreta con un proyecto');
      expect(botones()).toEqual(['Corregir otra vez', 'Quedármela así']);
    });

    it('el gasto compara las dos salidas y enseña el borrador si la API lo da', () => {
      crear({
        estado: 'ConFallos',
        vuelta: 2,
        fallos: [FALLO],
        documentos: [crearDocumento({ id: 40, tipo: 'CV', extension: 'pdf' })],
      });

      expect(elemento().querySelector('[id^="gasto-reintentar-"]')?.textContent?.trim()).toBe(
        'Corregir otra vez usa parte de tu tope diario de Claude; quedártela así no gasta nada.',
      );
      expect([...elemento().querySelectorAll('a')].map((a) => a.textContent!.trim())).toEqual([
        'Abrir el borrador del CV (PDF)',
      ]);
      expect(elemento().textContent).not.toContain('Siguiente paso');
    });

    it('también enseña lo que hay que revisar a mano, detrás de los fallos, por si te la quedas así', () => {
      crear({
        estado: 'ConFallos',
        fallos: [FALLO],
        revisarAMano: [{ documento: 'Carta', tramo: 'p1.t1', texto: 'La fecha es vieja.' }],
      });

      expect(
        [...elemento().querySelectorAll('.panel-preparacion__a-mano li')].map((li) =>
          li.textContent!.trim(),
        ),
      ).toEqual(['En la carta, la fecha es vieja.']);
      expect([...elemento().querySelectorAll('h4')].map((h) => h.textContent!.trim())).toEqual([
        'Lo que ha visto el revisor',
        'Además, revisa a mano antes de enviar',
      ]);
      expect(elemento().querySelector('.panel-preparacion__insignia')?.textContent?.trim()).toBe(
        'Con fallos',
      );
    });

    it('«Corregir otra vez» manda a reintentar', () => {
      crear({ estado: 'ConFallos', vuelta: 2, fallos: [FALLO] });

      boton('Corregir otra vez').click();

      http
        .expectOne('/api/preparaciones/1/reintentar')
        .flush(crearPreparacion({ estado: 'Corrigiendo', vuelta: 3, vueltasMaximas: 3 }));
    });

    it('con fallos de las reglas no ofrece quedársela así', () => {
      crear({ estado: 'ConFallos', vuelta: 2, fallosDeReglas: true, fallos: [FALLO] });

      expect(elemento().textContent).toContain('Lo que no cumple las reglas de la app');
      expect(botones()).toEqual(['Corregir otra vez']);
    });

    it('«Quedármela así» manda a usar-igualmente', () => {
      crear({ estado: 'ConFallos', vuelta: 2, fallos: [FALLO] });

      boton('Quedármela así').click();

      http
        .expectOne('/api/preparaciones/1/usar-igualmente')
        .flush(crearPreparacion({ estado: 'Lista', aceptadaPorEduardo: true }));
    });

    it('si usar-igualmente da 404 y la preparación sigue ahí, lo explica y quita el botón', () => {
      crear({ estado: 'ConFallos', vuelta: 2, fallos: [FALLO] });

      boton('Quedármela así').click();
      http
        .expectOne('/api/preparaciones/1/usar-igualmente')
        .flush(null, { status: 404, statusText: 'Not Found' });
      http
        .expectOne('/api/preparaciones/1')
        .flush(crearPreparacion({ estado: 'ConFallos', vuelta: 2, fallos: [FALLO] }));
      fixture.detectChanges();

      expect(botones()).toEqual(['Corregir otra vez']);
      expect(elemento().textContent).toContain(TEXTO_SIN_USAR_IGUALMENTE);
      expect(alerta()).toBeUndefined();
    });
  });

  describe('error', () => {
    it('dice en qué paso y por qué, y «Reintentar» lo repite', () => {
      crear({ estado: 'Error', estadoAlFallar: 'Revisando', error: 'Word no ha contestado' });

      expect(anuncio()).toBe('No ha salido al revisar. Word no ha contestado.');
      boton('Reintentar').click();
      fixture.detectChanges();
      expect(boton('Reintentar').getAttribute('aria-disabled')).toBe('true');

      http
        .expectOne('/api/preparaciones/1/reintentar')
        .flush(crearPreparacion({ estado: 'Revisando', fechaEstado: '2026-12-01T10:01:00Z' }));
    });

    it('si falló al dejarlos en la carpeta, «Volver a copiarlos» sin línea de gasto', () => {
      crear({
        estado: 'Error',
        estadoAlFallar: 'Lista',
        veredicto: 'Lista',
        error:
          'El revisor ha dado por buenos los documentos, pero no se han podido dejar en la carpeta de la semana. Siguen aprobados: «Volver a copiarlos» no los revisa otra vez ni gasta nada.',
      });

      expect(anuncio()).toBe(TEXTO_FALTA_COPIAR);
      expect(elemento().querySelector('.panel-preparacion__insignia')?.textContent?.trim()).toBe(
        'Falta copiarlos',
      );
      expect(elemento().textContent).not.toContain('No ha salido');
      const boton = elemento().querySelector('button')!;
      expect(boton.textContent!.trim()).toBe('Volver a copiarlos');
      expect(boton.getAttribute('aria-describedby')).toBeNull();
      expect(boton.getAttribute('aria-disabled')).not.toBe('true');
      expect(elemento().querySelector('[id^="gasto-reintentar-"]')).toBeNull();
      expect(elemento().textContent).not.toContain('tope diario');

      boton.click();
      http
        .expectOne('/api/preparaciones/1/reintentar')
        .flush(crearPreparacion({ estado: 'Lista', fechaEstado: '2026-12-01T10:02:00Z' }));
    });

    it('si «Volver a copiarlos» falla, el error lo dice así y no habla de reintentar', () => {
      crear({ estado: 'Error', estadoAlFallar: 'Lista', veredicto: 'Lista', error: 'No se pudo.' });

      boton('Volver a copiarlos').click();
      http
        .expectOne('/api/preparaciones/1/reintentar')
        .flush(null, { status: 500, statusText: 'Server Error' });
      fixture.detectChanges();

      expect(alerta()).toMatch(/^No se ha podido volver a copiar los documentos\. /);
    });

    it('el error de red de una acción se borra cuando la preparación acaba de trabajar', () => {
      crear({ estado: 'Redactando' });

      boton('Cancelar').click();
      http
        .expectOne('/api/preparaciones/1/cancelar')
        .flush(null, { status: 500, statusText: 'Server Error' });
      fixture.detectChanges();
      expect(alerta()).toMatch(/^No se ha podido cancelar\. /);

      // Un refresco que sigue trabajando no lo borra
      cambiar({ estado: 'Revisando', fechaEstado: '2026-12-01T10:01:00Z' });
      expect(alerta()).toMatch(/^No se ha podido cancelar\. /);

      cambiar({ estado: 'Lista', fechaEstado: '2026-12-01T10:05:00Z' });
      expect(alerta()).toBeUndefined();
    });

    it.each([
      'TopePreparacion',
      'TopeDiario',
      'PreparacionNoReintentable',
      'PreparacionCambiada',
      'CandidaturaNoDetectada',
      'OfertaCerrada',
    ])('un 409 %s se explica con su texto y se vuelve a pedir la preparación', (codigo) => {
      const texto = textoErrorPreparacion({ estado: 409, mensaje: '', errores: {}, codigo });
      crear({ estado: 'Error', error: 'Falló' });

      boton('Reintentar').click();
      http
        .expectOne('/api/preparaciones/1/reintentar')
        .flush({ detail: 'Supera 4,50 USD.', codigo }, { status: 409, statusText: 'Conflict' });
      fixture.detectChanges();

      expect(alerta()).toBe(`No se ha podido reintentar. ${texto}`);
      expect(elemento().textContent).not.toMatch(/USD/);
      http.expectOne('/api/preparaciones/1').flush(crearPreparacion({ estado: 'Error' }));
    });

    it('un 404 al reintentar con la preparación aún en su sitio: dice que no se ha podido', () => {
      crear({ estado: 'Error', error: 'Falló' });

      boton('Reintentar').click();
      http
        .expectOne('/api/preparaciones/1/reintentar')
        .flush(null, { status: 404, statusText: 'Not Found' });
      http.expectOne('/api/preparaciones/1').flush(crearPreparacion({ estado: 'Error' }));
      fixture.detectChanges();

      expect(alerta()).toBe('No se ha podido reintentar. Vuelve a probar en un momento.');
    });

    it('un 404 al reintentar con la preparación perdida: solo se dice que se ha perdido', () => {
      crear({ estado: 'Error', error: 'Falló' });

      boton('Reintentar').click();
      http
        .expectOne('/api/preparaciones/1/reintentar')
        .flush(null, { status: 404, statusText: 'Not Found' });
      http.expectOne('/api/preparaciones/1').flush(null, { status: 404, statusText: 'Not Found' });
      // La ficha pasa la perdida
      fixture.componentRef.setInput('perdida', true);
      fixture.detectChanges();

      expect(alerta()).toBeUndefined();
      expect(anuncio()).toBe(TEXTO_PERDIDA_PREPARACION);
    });

    it('el error de un 409 sigue a la vista cuando vuelve el refresco con la misma preparación', () => {
      crear({ estado: 'ConFallos', vuelta: 2, fallos: [] });

      boton('Quedármela así').click();
      http
        .expectOne('/api/preparaciones/1/usar-igualmente')
        .flush(
          { detail: 'No se han podido dejar.', codigo: 'PreparacionNoPublicada' },
          { status: 409, statusText: 'Conflict' },
        );
      fixture.detectChanges();
      expect(alerta()).toBe('No se ha podido dejarla así. No se han podido dejar.');

      // El refresco trae otro objeto con el mismo id, como hace la ficha con la versión del servicio
      http
        .expectOne('/api/preparaciones/1')
        .flush(crearPreparacion({ estado: 'ConFallos', vuelta: 2, fallos: [] }));
      cambiar({ estado: 'ConFallos', vuelta: 2, fallos: [], fechaEstado: '2026-12-01T10:03:00Z' });

      expect(alerta()).toBe('No se ha podido dejarla así. No se han podido dejar.');
    });

    it('un 409 PreparacionNoActiva al cancelar', () => {
      crear({ estado: 'Redactando' });

      boton('Cancelar').click();
      http
        .expectOne('/api/preparaciones/1/cancelar')
        .flush({ codigo: 'PreparacionNoActiva' }, { status: 409, statusText: 'Conflict' });
      fixture.detectChanges();

      expect(alerta()).toBe('No se ha podido cancelar. Esta preparación ya había terminado.');
      http.expectOne('/api/preparaciones/1').flush(crearPreparacion({ estado: 'Lista' }));
      // El refresco la trae ya terminada: el error es justo lo que lo explica
      cambiar({ estado: 'Lista', fechaEstado: '2026-12-01T10:05:00Z' });
      expect(alerta()).toBe('No se ha podido cancelar. Esta preparación ya había terminado.');
    });
  });

  describe('ya lo he corregido', () => {
    const CV = crearDocumento({ id: 31, tipo: 'CV', fechaAlta: '2026-12-01T10:05:00Z' });
    const CARTA = crearDocumento({ id: 32, tipo: 'Carta', fechaAlta: '2026-12-01T10:06:00Z' });
    const LISTA_CON_AVISOS: Partial<Preparacion> = {
      estado: 'Lista',
      veredicto: 'Lista',
      documentos: [CV, CARTA, crearDocumento({ id: 33, tipo: 'CV', extension: 'docx' })],
      revisarAMano: [{ documento: 'CV', tramo: 'p4.t1', texto: 'La fecha.' }],
    };
    const BOTON_CV = 'Ya lo he corregido (el CV)';
    const BOTON_CARTA = 'Ya lo he corregido (la carta)';
    const corrigiendo = () =>
      elemento().querySelector('.panel-preparacion__corrigiendo')?.textContent?.trim();

    it('sale solo junto al documento con avisos y manda la fechaAlta del PDF que se ve', () => {
      crear(LISTA_CON_AVISOS);
      const corregidos: void[] = [];
      fixture.componentInstance.documentoCorregido.subscribe(() => corregidos.push(undefined));

      expect(botones()).toEqual([BOTON_CV]);
      expect(boton(BOTON_CV).getAttribute('aria-label')).toBe('Ya lo he corregido: el CV · Acme');
      boton(BOTON_CV).click();
      fixture.detectChanges();

      const peticion = http.expectOne('/api/preparaciones/1/documentos/cv/corregido');
      expect(peticion.request.body).toEqual({ fechaAltaLeida: '2026-12-01T10:05:00Z' });
      // Mientras Word saca el PDF, deshabilitado y diciendo qué hace
      expect(botones()).toEqual(['Sacando el PDF (unos segundos)…']);
      expect(boton('Sacando el PDF (unos segundos)…').getAttribute('aria-disabled')).toBe('true');
      expect(
        boton('Sacando el PDF (unos segundos)…').querySelector('svg.animate-spin'),
      ).not.toBeNull();
      expect(corrigiendo()).toBe('Sacando el PDF del CV (unos segundos)…');
      expect(boton('Sacando el PDF (unos segundos)…').getAttribute('aria-label')).toBe(
        'Sacando el PDF del CV (unos segundos)… · Acme',
      );
      // Otro clic (disabledInteractive lo deja pasar) no manda nada más
      boton('Sacando el PDF (unos segundos)…').click();
      http.expectNone('/api/preparaciones/1/documentos/cv/corregido');
      expect(corregidos).toEqual([]);

      peticion.flush(crearPreparacion({ ...LISTA_CON_AVISOS, revisarAMano: [] }));
      fixture.detectChanges();

      expect(corregidos).toHaveLength(1);
      expect(alerta()).toBeUndefined();
    });

    it('un aviso sin documento pone el botón en los dos; el de la carta va a /carta', () => {
      crear({
        ...LISTA_CON_AVISOS,
        revisarAMano: [{ documento: null, tramo: null, texto: 'La fecha.' }],
      });

      expect(botones()).toEqual([BOTON_CV, BOTON_CARTA]);
      boton(BOTON_CARTA).click();
      fixture.detectChanges();

      expect(botones()).toEqual([BOTON_CV, 'Sacando el PDF (unos segundos)…']);
      // El otro también espera: es una operación a la vez
      expect(boton(BOTON_CV).getAttribute('aria-disabled')).toBe('true');
      http
        .expectOne('/api/preparaciones/1/documentos/carta/corregido')
        .flush(crearPreparacion({ ...LISTA_CON_AVISOS }));
    });

    it.each([
      // Con el detail de la API, que dice qué ha pasado (sin él, el texto de la app: ver abajo)
      [
        'PreparacionCambiada',
        'No se ha podido sacar el PDF del CV. No está «CV_Ejemplo.docx» al lado del PDF.',
        true,
      ],
      [
        'YaEnviada',
        'No se ha podido sacar el PDF del CV. Esta candidatura ya se ha enviado, así que el PDF ya no se cambia.',
        true,
      ],
      [
        'EnvioActivo',
        'No se ha podido sacar el PDF del CV. El correo de esta candidatura se está enviando o ya ha salido, así que el PDF ya no se cambia.',
        true,
      ],
      // Ya dice qué hacer y ni se ha llegado a sacar el PDF: sin «No se ha podido…» delante
      ['DocumentoNoCorregible', 'No está «CV_Ejemplo.docx» al lado del PDF.', false],
    ])('un 409 %s se explica sin jerga', (codigo, texto, releeLaFicha) => {
      crear(LISTA_CON_AVISOS);
      let releida = false;
      fixture.componentInstance.candidaturaCambiada.subscribe(() => (releida = true));

      boton(BOTON_CV).click();
      http
        .expectOne('/api/preparaciones/1/documentos/cv/corregido')
        .flush(
          { detail: 'No está «CV_Ejemplo.docx» al lado del PDF.', codigo },
          { status: 409, statusText: 'Conflict' },
        );
      fixture.detectChanges();

      expect(alerta()).toBe(texto);
      // Junto a los botones, no abajo del panel
      expect(
        elemento().querySelector('.panel-preparacion__a-mano [role="alert"]')?.textContent?.trim(),
      ).toBe(texto);
      expect(elemento().querySelector('.panel-preparacion__error-accion')).toBeNull();
      expect(releida).toBe(releeLaFicha);
      expect(botones()).toEqual([BOTON_CV]);
      expect(boton(BOTON_CV).getAttribute('aria-disabled')).toBeNull();
      http.expectOne('/api/preparaciones/1').flush(crearPreparacion(LISTA_CON_AVISOS));
    });

    it('un 409 PreparacionCambiada sin detail da el texto de la app y vuelve a leer la ficha', () => {
      crear(LISTA_CON_AVISOS);
      let releida = false;
      fixture.componentInstance.candidaturaCambiada.subscribe(() => (releida = true));

      boton(BOTON_CV).click();
      http
        .expectOne('/api/preparaciones/1/documentos/cv/corregido')
        .flush({ codigo: 'PreparacionCambiada' }, { status: 409, statusText: 'Conflict' });
      fixture.detectChanges();

      expect(alerta()).toBe(
        'No se ha podido sacar el PDF del CV. El documento ha cambiado mientras tanto (quizá desde otra pestaña). Ahora ves cómo está: si aún hace falta, vuelve a pulsar «Ya lo he corregido».',
      );
      expect(releida).toBe(true);
      http.expectOne('/api/preparaciones/1').flush(crearPreparacion(LISTA_CON_AVISOS));
    });

    it('un fallo que no es un 409 DocumentoNoCorregible con detail conserva «No se ha podido…»', () => {
      crear(LISTA_CON_AVISOS);

      boton(BOTON_CV).click();
      http
        .expectOne('/api/preparaciones/1/documentos/cv/corregido')
        .flush(
          { detail: 'Word no ha podido abrir el documento.' },
          { status: 500, statusText: 'Server Error' },
        );
      fixture.detectChanges();
      expect(alerta()).toBe(
        'No se ha podido sacar el PDF del CV. Word no ha podido abrir el documento.',
      );

      // Sin detail, el texto genérico de la API no basta: lleva delante qué ha fallado
      boton(BOTON_CV).click();
      http
        .expectOne('/api/preparaciones/1/documentos/cv/corregido')
        .flush({ codigo: 'DocumentoNoCorregible' }, { status: 409, statusText: 'Conflict' });
      fixture.detectChanges();
      expect(alerta()).toMatch(/^No se ha podido sacar el PDF del CV\. /);
      http.expectOne('/api/preparaciones/1').flush(crearPreparacion(LISTA_CON_AVISOS));
    });

    it('el error se trae a la vista al salir, para que no quede debajo de la barra del móvil', () => {
      const scroll = vi.fn();
      // jsdom no implementa scrollIntoView
      Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', {
        value: scroll,
        configurable: true,
        writable: true,
      });
      try {
        crear(LISTA_CON_AVISOS);
        expect(scroll).not.toHaveBeenCalled();

        boton(BOTON_CV).click();
        http.expectOne('/api/preparaciones/1/documentos/cv/corregido').flush(
          {
            detail:
              'El Word no ha cambiado desde que la app lo preparó: guárdalo y pulsa otra vez.',
            codigo: 'DocumentoNoCorregible',
          },
          { status: 409, statusText: 'Conflict' },
        );
        fixture.detectChanges();

        expect(scroll).toHaveBeenCalledTimes(1);
        expect(scroll).toHaveBeenCalledWith({ block: 'nearest' });
        expect(scroll.mock.contexts[0]).toBe(
          elemento().querySelector('.panel-preparacion__error-corregir'),
        );
        // Sin animación: respeta prefers-reduced-motion
        expect(scroll.mock.calls[0][0]).not.toHaveProperty('behavior');
        http.expectOne('/api/preparaciones/1').flush(crearPreparacion(LISTA_CON_AVISOS));
        fixture.detectChanges();
        // El refresco no lo vuelve a mover: solo al salir el error
        expect(scroll).toHaveBeenCalledTimes(1);
      } finally {
        delete (HTMLElement.prototype as Partial<HTMLElement>).scrollIntoView;
      }
    });

    it('usa el PDF vigente de cada tipo, no uno antiguo de la ficha', () => {
      crear({
        ...LISTA_CON_AVISOS,
        documentos: [
          crearDocumento({ id: 30, tipo: 'CV', vigente: false, fechaAlta: '2026-11-01T10:00:00Z' }),
          CV,
        ],
      });

      boton(BOTON_CV).click();
      const peticion = http.expectOne('/api/preparaciones/1/documentos/cv/corregido');
      expect(peticion.request.body).toEqual({ fechaAltaLeida: CV.fechaAlta });
      peticion.flush(crearPreparacion(LISTA_CON_AVISOS));
    });

    it('no sale ya enviada, sin avisos, sin agentes (la demo) ni fuera de una Lista', () => {
      crear(LISTA_CON_AVISOS);
      fixture.componentRef.setInput('pasoEnvio', 'hecho');
      fixture.detectChanges();
      expect(botones()).toEqual([]);

      fixture.componentRef.setInput('pasoEnvio', 'otro');
      cambiar({ ...LISTA_CON_AVISOS, revisarAMano: [] });
      expect(botones()).toEqual([]);

      cambiar({ ...LISTA_CON_AVISOS, estado: 'ConFallos', vuelta: 2 });
      expect(botones()).not.toContain(BOTON_CV);

      cambiar(LISTA_CON_AVISOS);
      expect(botones()).toEqual([BOTON_CV]);
      TestBed.inject(SistemaService).cargarInfo();
      http
        .expectOne('/api/sistema/info')
        .flush(crearSistemaInfo({ modo: 'Demo', agentesDisponibles: false }));
      fixture.detectChanges();
      expect(botones()).toEqual([]);
      // Sin el botón por falta de agentes, la indicación dice cómo seguir sin él (como el borrador del correo)
      expect(elemento().querySelector('.panel-preparacion__a-mano p')?.textContent?.trim()).toBe(
        'La app no cambia fechas, datos de contacto ni titulaciones. Abre «CV_Ejemplo_Persona_NET_MarcoTalento.docx» en Curriculum, carpeta «Semana 2026-11-30 (30 nov - 6 dic)». Corrígelo en el Word, guárdalo y envíalo por tu cuenta, o pulsa «Ya lo he corregido» desde el PC con los agentes encendidos.',
      );
    });
  });

  describe('pedir otra revisión', () => {
    const LISTA: Partial<Preparacion> = {
      estado: 'Lista',
      veredicto: 'Lista',
      paso: 2,
      puedeVolverARevisar: true,
      documentos: [crearDocumento({ id: 31, tipo: 'CV', extension: 'pdf' })],
    };
    const REVISANDO: Partial<Preparacion> = {
      estado: 'Revisando',
      paso: 3,
      revisandoOtraVez: true,
      fechaEstado: '2026-12-01T10:00:00Z',
    };
    const gasto = () =>
      [...elemento().querySelectorAll('[id^="gasto-"]')].map((p) => p.textContent!.trim());

    it('en una Lista va junto a los PDF, con su gasto, y al pulsarlo sigue la revisión otra vez', () => {
      crear(LISTA);

      const fila = elemento().querySelector('a')!.parentElement!;
      expect([...fila.children].map((e) => e.textContent!.trim())).toEqual([
        'Abrir el CV (PDF)',
        'Pedir otra revisión',
      ]);
      const volver = boton('Pedir otra revisión');
      expect(volver.getAttribute('aria-label')).toBe(
        'Pedir otra revisión: Preparación del CV y la carta · Acme',
      );
      expect(
        document.getElementById(volver.getAttribute('aria-describedby')!)?.textContent,
      ).toContain(
        'Claude repasa los mismos documentos, sin cambiarlos. Usa un poco de tu tope diario.',
      );

      volver.focus();
      volver.click();
      const peticion = http.expectOne('/api/preparaciones/1/volver-a-revisar');
      expect(peticion.request.method).toBe('POST');
      expect(peticion.request.body).toEqual({});
      const revisando = crearPreparacion(REVISANDO);
      peticion.flush(revisando);
      cambiar(REVISANDO);
      fixture.detectChanges();

      expect(document.activeElement).toBe(marco());
      expect(elemento().querySelector('h3')?.textContent?.trim()).toBe(
        'Preparación del CV y la carta',
      );
      expect(anuncio()).toBe('Revisando otra vez el CV y la carta…');
      const pasos = [...elemento().querySelectorAll('ol li')];
      expect(pasos.map((li) => li.textContent!.replace(/\s+/g, ' ').trim())).toEqual([
        'Redactar (hecho)',
        'Revisar otra vez',
      ]);
      expect(pasos[1].getAttribute('aria-current')).toBe('step');
      expect(botones()).toEqual(['Cancelar']);
    });

    it('con fallos del revisor va junto a las otras dos salidas, con una sola línea de gasto para las tres', () => {
      crear({ estado: 'ConFallos', vuelta: 1, puedeVolverARevisar: true });

      expect(botones()).toEqual(['Corregir otra vez', 'Quedármela así', 'Pedir otra revisión']);
      expect(gasto()).toEqual([
        'Corregir otra vez reescribe lo que falla; pedir otra revisión solo lo repasa. Las dos usan tu tope diario; quedártela así no gasta.',
      ]);
      expect(boton('Pedir otra revisión').getAttribute('aria-describedby')).toBe(
        'gasto-reintentar-1',
      );
    });

    it('no sale si la API no deja, ya enviada ni en solo lectura (la demo)', () => {
      crear({ ...LISTA, puedeVolverARevisar: false });
      expect(botones()).toEqual([]);

      cambiar(LISTA);
      expect(botones()).toEqual(['Pedir otra revisión']);
      fixture.componentRef.setInput('pasoEnvio', 'hecho');
      fixture.detectChanges();
      expect(botones()).toEqual([]);

      fixture.componentRef.setInput('pasoEnvio', 'otro');
      TestBed.inject(SistemaService).cargarInfo();
      http
        .expectOne('/api/sistema/info')
        .flush(crearSistemaInfo({ modo: 'Demo', agentesDisponibles: false }));
      fixture.detectChanges();
      expect(botones()).toEqual([]);
      expect(gasto()).toEqual([]);
    });

    it('si el botón con el foco se va porque la candidatura ya se ha enviado, el foco vuelve al marco', () => {
      crear(LISTA);
      boton('Pedir otra revisión').focus();

      fixture.componentRef.setInput('pasoEnvio', 'hecho');
      fixture.detectChanges();

      expect(botones()).toEqual([]);
      expect(document.activeElement).toBe(marco());
    });

    it('cancelarla dice que la preparación quedará como estaba', () => {
      abrirDialogo.mockReturnValueOnce({ afterClosed: () => of(false) });
      crear(REVISANDO);

      boton('Cancelar').click();

      expect(abrirDialogo.mock.calls[0][1].data).toEqual({
        titulo: 'Cancelar la revisión',
        mensaje:
          'Claude dejará de revisar el CV y la carta para Acme; todo seguirá como estaba. Lo ya gastado de tu tope de hoy no se recupera.',
        confirmar: 'Cancelar la revisión',
        cancelar: 'Seguir revisando',
      });
    });

    it('si la última no salió, lo dice también en solo lectura, pero no ya enviada', () => {
      crear({ ...LISTA, avisoRevision: 'Claude no ha contestado a tiempo' });
      TestBed.inject(SistemaService).cargarInfo();
      http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles: false }));
      fixture.detectChanges();
      const recuadro = () =>
        elemento().querySelector('.panel-preparacion__aviso-revision')?.textContent?.trim();

      expect(recuadro()).toBe('La nueva revisión no salió: Claude no ha contestado a tiempo.');
      fixture.componentRef.setInput('pasoEnvio', 'hecho');
      fixture.detectChanges();
      expect(recuadro()).toBeUndefined();
    });

    it('un 409 EnvioActivo se explica sin jerga y vuelve a leer la ficha', () => {
      crear(LISTA);
      let releida = false;
      fixture.componentInstance.candidaturaCambiada.subscribe(() => (releida = true));

      boton('Pedir otra revisión').click();
      http
        .expectOne('/api/preparaciones/1/volver-a-revisar')
        .flush(
          { codigo: 'EnvioActivo', envioActivoId: 7, detail: 'Texto de la API.' },
          { status: 409, statusText: 'Conflict' },
        );
      fixture.detectChanges();

      expect(alerta()).toBe(
        'No se ha podido pedir otra revisión. Hay un envío en marcha. Si es un borrador, descártalo y vuelve a probar.',
      );
      // Justo debajo de su línea de gasto, y el botón sigue: descartado el borrador, se puede volver a probar
      expect(document.getElementById('gasto-volver-a-revisar-1')?.nextElementSibling).toBe(
        elemento().querySelector('[role="alert"]'),
      );
      expect(botones()).toEqual(['Pedir otra revisión']);
      expect(releida).toBe(true);
      http.expectOne('/api/preparaciones/1').flush(crearPreparacion(LISTA));
    });

    it('un 409 de tope quita el botón (el foco va al panel) y deja el mensaje, sin cifras ni releer la ficha', () => {
      crear(LISTA);
      boton('Pedir otra revisión').focus();
      let releida = false;
      fixture.componentInstance.candidaturaCambiada.subscribe(() => (releida = true));

      boton('Pedir otra revisión').click();
      http
        .expectOne('/api/preparaciones/1/volver-a-revisar')
        .flush(
          { codigo: 'TopePreparacion', detail: 'Supera 4,50 USD.' },
          { status: 409, statusText: 'Conflict' },
        );
      fixture.detectChanges();

      expect(alerta()).toBe(
        'No se ha podido pedir otra revisión. Esta preparación ya ha gastado lo que tenía. Puedes enviarla como está.',
      );
      expect(releida).toBe(false);
      expect(botones()).toEqual([]);
      expect(document.activeElement).toBe(marco());
      http.expectOne('/api/preparaciones/1').flush(crearPreparacion(LISTA));
      fixture.detectChanges();
      expect(alerta()).toContain('ya ha gastado lo que tenía');
      expect(botones()).toEqual([]);
    });
  });

  it('con fallos, el error de pedir otra revisión va abajo, con los demás; SinDocumentos también quita el botón', () => {
    crear({ estado: 'ConFallos', vuelta: 1, puedeVolverARevisar: true });

    boton('Pedir otra revisión').click();
    http
      .expectOne('/api/preparaciones/1/volver-a-revisar')
      .flush({ codigo: 'SinDocumentos' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();

    expect(elemento().querySelector('.panel-preparacion__error-accion')?.textContent?.trim()).toBe(
      'No se ha podido pedir otra revisión. Ya no están sus documentos en la carpeta.',
    );
    expect(botones()).toEqual(['Corregir otra vez', 'Quedármela así']);
    http
      .expectOne('/api/preparaciones/1')
      .flush(crearPreparacion({ estado: 'ConFallos', vuelta: 1, puedeVolverARevisar: true }));
  });

  it('perdida: lo dice, sin pasos ni botones', () => {
    crear({ estado: 'Redactando' }, true);

    expect(anuncio()).toBe(TEXTO_PERDIDA_PREPARACION);
    expect(marco().getAttribute('data-estado')).toBe('Perdida');
    expect(elemento().querySelector('ol')).toBeNull();
    expect(botones()).toEqual([]);
  });

  it('sin agentes disponibles no ofrece botones', () => {
    crear({ estado: 'Error' });
    TestBed.inject(SistemaService).cargarInfo();
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles: false }));
    fixture.detectChanges();

    expect(botones()).toEqual([]);
    expect(TestBed.inject(PreparacionesService).disponibles()).toBe(false);
  });

  describe('desde el móvil (solo lectura, D6 y D7 de la F12)', () => {
    const PDF_CV = crearDocumento({ id: 31, tipo: 'CV', extension: 'pdf' });
    // Aunque la API dijera que se puede: el móvil no puede usar los agentes y daría 403
    const TODO_PERMITIDO: Partial<Preparacion> = {
      puedeCancelar: true,
      puedeReintentar: true,
      puedeUsarIgualmente: true,
      puedeVolverARevisar: true,
    };

    function desdeElMovil(): void {
      TestBed.inject(SistemaService).cargarInfo();
      http
        .expectOne('/api/sistema/info')
        .flush(
          crearSistemaInfo({ desdeElPc: false, agentesDisponibles: false, verPreparaciones: true }),
        );
      fixture.detectChanges();
    }

    it.each<[string, Partial<Preparacion>]>([
      ['trabajando', { estado: 'Redactando', fechaEstado: '2026-12-01T10:00:00Z' }],
      ['con error', { estado: 'Error', estadoAlFallar: 'Redactando', error: 'Claude no contestó' }],
      ['con fallos', { estado: 'ConFallos', vuelta: 1, documentos: [PDF_CV] }],
      [
        'lista con avisos',
        {
          estado: 'Lista',
          veredicto: 'Lista',
          documentos: [PDF_CV],
          revisarAMano: [{ documento: 'CV', tramo: 'p4.t1', texto: 'La fecha.' }],
        },
      ],
    ])('%s: ni un botón ni un enlace a los PDF, también en una pantalla grande', (_, cambios) => {
      crear({ ...TODO_PERMITIDO, ...cambios });
      desdeElMovil();

      expect(botones()).toEqual([]);
      expect(elemento().querySelectorAll('a')).toHaveLength(0);
    });

    it('lista: se ve dónde están los archivos y lo que ha cambiado', () => {
      crear({ estado: 'Lista', documentos: [PDF_CV], cambios: ['Más Angular arriba'] });
      desdeElMovil();

      expect(elemento().textContent).toContain('Los archivos están en Curriculum');
      expect(elemento().textContent).toContain('Más Angular arriba');
    });
  });
});
