import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { provideRouter, Router } from '@angular/router';
import { of, Subject } from 'rxjs';
import { PAUSA_CANCELAR_MS } from '../../../agentes/components/estado-ejecucion/estado-ejecucion';
import { EjecucionAgente } from '../../../agentes/interfaces/ejecucion.interface';
import {
  AgentesService,
  INTERVALO_SEGUIMIENTO_MS,
} from '../../../agentes/services/agentes.service';
import { crearEjecucion, crearEstadoAgentes } from '../../../agentes/utils/ejecucion-de-prueba';
import { SistemaService } from '../../../core/services/sistema.service';
import { crearSistemaInfo } from '../../../core/utils/sistema-de-prueba';
import { Preparacion } from '../../../preparaciones/interfaces/preparacion.interface';
import { PreparacionesService } from '../../../preparaciones/services/preparaciones.service';
import { crearPreparacion } from '../../../preparaciones/utils/preparacion-de-prueba';
import {
  TEXTO_DOCUMENTO_CORREGIDO,
  TEXTO_PERDIDA_PREPARACION,
} from '../../../preparaciones/utils/textos-preparacion';
import { crearDocumento } from '../../../documentos/utils/documento-de-prueba';
import { DialogoRecordatorio } from '../../../recordatorios/components/dialogo-recordatorio/dialogo-recordatorio';
import { crearRecordatorio } from '../../../recordatorios/utils/recordatorio-de-prueba';
import { AccionAviso, AvisosService } from '../../../shared/services/avisos.service';
import {
  CandidaturaDetalle,
  EstadoCandidatura,
  Nota,
} from '../../interfaces/candidatura.interface';
import { CambioEstadoService } from '../../services/cambio-estado.service';
import { CandidaturasService } from '../../services/candidaturas.service';
import { crearDetalle } from '../../utils/candidatura-de-prueba';
import { Envio } from '../../../envios/interfaces/envio.interface';
import { EnviosService } from '../../../envios/services/envios.service';
import { crearEnvio } from '../../../envios/utils/envio-de-prueba';
import { estadosPosibles } from '../../utils/transiciones-permitidas';
import FichaPageComponent from './ficha-page.component';

describe('FichaPageComponent', () => {
  let fixture: ComponentFixture<FichaPageComponent>;
  let http: HttpTestingController;
  let abrirDialogo: ReturnType<typeof vi.fn>;
  let avisos: Record<'exito' | 'error' | 'deshacible' | 'neutroLargo', ReturnType<typeof vi.fn>>;

  const NOTA: Nota = {
    id: 9,
    candidaturaId: 1,
    texto: 'Llamar el lunes',
    fecha: '2026-10-30T09:00:00Z',
    origen: 'Manual',
  };

  /** Con `conAgentes`, /api/sistema/info se queda sin responder: lo responde `conAgentes()` */
  async function crear(detalle: Partial<CandidaturaDetalle>, conAgentes = false): Promise<void> {
    abrirDialogo = vi.fn(() => ({ afterClosed: () => of(undefined) }));
    avisos = { exito: vi.fn(), error: vi.fn(), deshacible: vi.fn(), neutroLargo: vi.fn() };
    TestBed.configureTestingModule({
      imports: [FichaPageComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: MatDialog, useValue: { open: abrirDialogo } },
        { provide: AvisosService, useValue: avisos },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(FichaPageComponent);
    fixture.componentRef.setInput('id', 1);
    await fixture.whenStable();
    const estado = detalle.estado ?? 'Detectada';
    http.expectOne('/api/candidaturas/1').flush(
      crearDetalle({
        id: 1,
        estado,
        estadosPosibles: estadosPosibles(estado),
        ...detalle,
      }),
    );
    if (!conAgentes) {
      http.expectOne('/api/sistema/info').flush(crearSistemaInfo());
    }
    await fixture.whenStable();
  }

  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
    // El panel del correo pide los envíos de cada candidatura que enseña: aquí no importan
    // (una por ficha que se ha visto: al cambiar de ficha se cancela la de la anterior)
    const envios = http
      .match((r) => /^\/api\/candidaturas\/\d+\/envios$/.test(r.url))
      .filter((r) => !r.cancelled);
    expect(envios.length).toBeLessThanOrEqual(1);
    envios.forEach((r) => r.flush([]));
    // Ni los canales por los que ofrece enviarla
    http.match((r) => /^\/api\/candidaturas\/\d+\/envios\/canales$/.test(r.url));
    http.verify();
  });

  function elemento(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  function botonesDeEstado(): HTMLButtonElement[] {
    return [...elemento().querySelectorAll<HTMLButtonElement>('[role="group"] button')];
  }

  function destacados(): string[] {
    // El relleno, con mat-flat-button o con [matButton]="'filled'"
    return botonesDeEstado()
      .filter((b) => b.classList.contains('mat-mdc-unelevated-button'))
      .map((b) => b.textContent!.trim());
  }

  function boton(texto: string): HTMLButtonElement {
    return botonesDeEstado().find((b) => b.textContent?.includes(texto))!;
  }

  /** El menú se pinta fuera de la ficha, en la capa de Material */
  function opcionesDelMenu(): HTMLButtonElement[] {
    return [...document.querySelectorAll<HTMLButtonElement>('[role="menuitem"]')];
  }

  function estadoActual(): HTMLElement {
    return elemento().querySelector<HTMLElement>('header [tabindex="-1"]')!;
  }

  /** Pega un texto en el bloque «Texto de la oferta» y lo guarda (con relojes falsos, si los hay) */
  async function guardarTextoOferta(relojFalso = false): Promise<void> {
    const esperar = () => (relojFalso ? pasan(MARGEN_PINTADO_MS) : fixture.whenStable());
    const boton = (texto: string) =>
      [...elemento().querySelectorAll('button')].find((b) => b.textContent?.trim() === texto)!;
    boton('Pegar el texto de la oferta').click();
    await esperar();
    const campo = elemento().querySelector<HTMLTextAreaElement>('[formcontrolname="textoOferta"]')!;
    campo.value = 'Buscamos Angular';
    campo.dispatchEvent(new Event('input'));
    boton('Guardar el texto').click();
    http.expectOne('/api/candidaturas/1/texto-oferta').flush({
      ...TestBed.inject(CandidaturasService).detalle()!,
      textoOferta: 'Buscamos Angular',
    });
    await esperar();
  }

  function campoNota(): HTMLTextAreaElement {
    return elemento().querySelector<HTMLTextAreaElement>('[formcontrolname="texto"]')!;
  }

  function responderEstado(estado: EstadoCandidatura): void {
    http
      .expectOne('/api/candidaturas/1/estado')
      .flush(crearDetalle({ id: 1, estado, estadosPosibles: estadosPosibles(estado) }));
  }

  /** Con reloj simulado no se puede usar whenStable: el pintado espera también a un temporizador */
  async function pasan(ms: number): Promise<void> {
    await vi.advanceTimersByTimeAsync(ms);
  }

  /** Al entrar con agentes, la ficha pide las preparaciones de la candidatura para retomar la activa */
  function preparacionesDe(id = 1, lista: Preparacion[] = []): void {
    http.expectOne(`/api/candidaturas/${id}/preparaciones`).flush(lista);
  }

  /** Un temporizador que se programa dentro de otro corre 1 ms después: así llega el pintado */
  const MARGEN_PINTADO_MS = 1;

  it('cuenta los días en el estado desde fechaEstado aunque se haya editado hoy', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-10-30T10:00:00Z'));

    await crear({
      fechaEstado: '2026-10-27T10:00:00Z',
      fechaUltimoCambio: '2026-10-30T09:00:00Z',
    });

    expect(elemento().textContent).toContain('En este estado: 3 días');
  });

  it('el contador de días se actualiza al volver a la pestaña otro día', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-10-30T10:00:00Z'));
    vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('visible');
    await crear({ fechaEstado: '2026-10-30T09:00:00Z' });
    expect(elemento().textContent).toContain('En este estado: hoy');

    vi.setSystemTime(new Date('2026-11-01T10:00:00Z'));
    document.dispatchEvent(new Event('visibilitychange'));
    await fixture.whenStable();

    expect(elemento().textContent).toContain('En este estado: 2 días');
  });

  it.each([
    ['Detectada', ['Marcar preparada']],
    ['Preparada', ['Marcar enviada']],
    ['Enviada', ['Pasar a Entrevista']],
    ['Entrevista', ['Pasar a Oferta']],
    ['Oferta', []],
  ] as const)('en %s destaca un solo botón, el siguiente paso', async (estado, esperados) => {
    await crear({ estado });

    expect(destacados()).toEqual(esperados);
  });

  it('deja pocos botones a la vista y lo menos habitual en «Más opciones»', async () => {
    await crear({ estado: 'Enviada' });

    expect(botonesDeEstado().map((b) => b.textContent!.trim())).toEqual([
      'Pasar a Entrevista',
      'Descartar',
      'Más opciones',
    ]);
    expect(boton('Descartar').hasAttribute('mat-stroked-button')).toBe(true);

    boton('Más opciones').click();
    await fixture.whenStable();

    expect(opcionesDelMenu().map((b) => b.textContent!.trim())).toEqual([
      'Pasar a Oferta',
      'Cerrar candidatura',
    ]);
  });

  it('una opción de «Más opciones» cambia el estado igual que un botón', async () => {
    await crear({ estado: 'Enviada' });

    boton('Más opciones').click();
    await fixture.whenStable();
    opcionesDelMenu()[0].click();
    responderEstado('Oferta');
    await fixture.whenStable();

    expect(estadoActual().textContent).toContain('Oferta');
  });

  it('sin nada que esconder no enseña «Más opciones»', async () => {
    await crear({ estado: 'Cerrada' });

    expect(boton('Más opciones')).toBeUndefined();
  });

  it('avanzar va en un toque y lleva el foco al estado nuevo', async () => {
    await crear({ estado: 'Preparada' });

    boton('Marcar enviada').click();
    await fixture.whenStable();

    expect(abrirDialogo).not.toHaveBeenCalled();
    const peticion = http.expectOne('/api/candidaturas/1/estado');
    expect(peticion.request.body).toEqual({ estado: 'Enviada' });
    peticion.flush(
      crearDetalle({ id: 1, estado: 'Enviada', estadosPosibles: estadosPosibles('Enviada') }),
    );
    await fixture.whenStable();

    expect(estadoActual().textContent).toContain('Enviada');
    expect(document.activeElement).toBe(estadoActual());
    expect(destacados()).toEqual(['Pasar a Entrevista']);
  });

  it('un segundo clic mientras espera no manda otro cambio', async () => {
    await crear({ estado: 'Preparada' });

    boton('Marcar enviada').click();
    await fixture.whenStable();
    boton('Marcar enviada').click();

    const peticion = http.expectOne('/api/candidaturas/1/estado');
    expect(boton('Marcar enviada').getAttribute('aria-disabled')).toBe('true');
    peticion.flush(
      crearDetalle({ id: 1, estado: 'Enviada', estadosPosibles: estadosPosibles('Enviada') }),
    );
  });

  describe('doble clic en un botón de estado', () => {
    it.each([
      ['Detectada', 'Preparada', 'Marcar preparada', 'Marcar enviada'],
      ['Preparada', 'Enviada', 'Marcar enviada', 'Pasar a Entrevista'],
      ['Enviada', 'Entrevista', 'Pasar a Entrevista', 'Pasar a Oferta'],
      ['Descartada', 'Detectada', 'Reabrir', 'Marcar preparada'],
    ] as const)(
      'desde %s: si la API responde entre los dos clics, «%s» no se encadena con el paso siguiente',
      async (estado, destino, primero, segundo) => {
        await crear({ estado });
        vi.useFakeTimers();

        boton(primero).click();
        responderEstado(destino);
        await pasan(100);

        // El segundo clic cae en el botón del paso siguiente, que acaba de salir en ese sitio
        boton(segundo).click();
        await pasan(0);

        http.expectNone('/api/candidaturas/1/estado');
        expect(estadoActual().textContent).toContain(destino);
      },
    );

    it('el bloqueo se ve en los botones y se levanta a los 500 ms', async () => {
      await crear({ estado: 'Preparada' });
      vi.useFakeTimers();

      boton('Marcar enviada').click();
      responderEstado('Enviada');
      await pasan(499);
      expect(boton('Pasar a Entrevista').getAttribute('aria-disabled')).toBe('true');
      boton('Pasar a Entrevista').click();
      http.expectNone('/api/candidaturas/1/estado');

      await pasan(1 + MARGEN_PINTADO_MS);
      expect(boton('Pasar a Entrevista').getAttribute('aria-disabled')).not.toBe('true');
      boton('Pasar a Entrevista').click();
      await pasan(0);

      responderEstado('Entrevista');
      await pasan(0);
      expect(estadoActual().textContent).toContain('Entrevista');
    });

    it('si el cambio falla, también bloquea un momento y luego deja reintentar', async () => {
      await crear({ estado: 'Preparada' });
      vi.useFakeTimers();

      boton('Marcar enviada').click();
      http
        .expectOne('/api/candidaturas/1/estado')
        .flush({ detail: 'Ha fallado.' }, { status: 500, statusText: 'Server Error' });
      await pasan(100);
      boton('Marcar enviada').click();
      http.expectNone('/api/candidaturas/1/estado');

      await pasan(400 + MARGEN_PINTADO_MS);
      expect(boton('Marcar enviada').getAttribute('aria-disabled')).not.toBe('true');
      boton('Marcar enviada').click();
      await pasan(0);

      responderEstado('Enviada');
    });
  });

  it('Descartar pasa por el diálogo y, si se cancela, no manda nada', async () => {
    await crear({ estado: 'Enviada' });

    boton('Descartar').click();

    expect(abrirDialogo).toHaveBeenCalledTimes(1);
    http.expectNone('/api/candidaturas/1/estado');
  });

  it('en una candidatura descartada ofrece «Reabrir» sin destacar nada', async () => {
    await crear({ estado: 'Descartada', motivoDescarte: 'Ingles' });

    expect(destacados()).toEqual([]);
    expect(boton('Reabrir')).toBeTruthy();
  });

  it('si la ficha no existe lo dice y lleva al tablero', async () => {
    abrirDialogo = vi.fn();
    TestBed.configureTestingModule({
      imports: [FichaPageComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: MatDialog, useValue: { open: abrirDialogo } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(FichaPageComponent);
    fixture.componentRef.setInput('id', 99);
    await fixture.whenStable();

    http
      .expectOne('/api/candidaturas/99')
      .flush({ title: 'No se ha encontrado.' }, { status: 404, statusText: 'Not Found' });
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo());
    await fixture.whenStable();

    expect(elemento().textContent).toContain('Esta candidatura no existe o se ha borrado.');
    expect(elemento().querySelector('[role="alert"] a')?.getAttribute('href')).toBe('/tablero');
  });

  it('si la han borrado desde otro sitio, enseña «no existe» sin los datos debajo', async () => {
    await crear({ puesto: 'Puesto que ya no existe' });

    TestBed.inject(CandidaturasService).cargarDetalle(1);
    http
      .expectOne('/api/candidaturas/1')
      .flush({ title: 'No se ha encontrado.' }, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();

    expect(elemento().textContent).toContain('Esta candidatura no existe o se ha borrado.');
    expect(elemento().textContent).not.toContain('Puesto que ya no existe');
    expect(elemento().querySelector('header')).toBeNull();
  });

  it('si se borró al cambiar de estado, pide la ficha de nuevo y dice que no existe', async () => {
    await crear({ estado: 'Preparada', puesto: 'Puesto que ya no existe' });

    boton('Marcar enviada').click();
    http
      .expectOne('/api/candidaturas/1/estado')
      .flush({ title: 'No se ha encontrado.' }, { status: 404, statusText: 'Not Found' });
    http
      .expectOne('/api/candidaturas/1')
      .flush({ title: 'No se ha encontrado.' }, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();

    expect(elemento().textContent).toContain('Esta candidatura no existe o se ha borrado.');
    expect(elemento().textContent).not.toContain('Puesto que ya no existe');
  });

  describe('sin conexión con la ficha ya vista', () => {
    async function fallarRecarga(): Promise<void> {
      TestBed.inject(CandidaturasService).cargarDetalle(1);
      http.expectOne('/api/candidaturas/1').error(new ProgressEvent('error'));
      await fixture.whenStable();
    }

    it('avisa de que lo que se ve es lo último que se cargó', async () => {
      await crear({ puesto: 'Dev guardado' });

      await fallarRecarga();

      const alerta = elemento().querySelector('[role="alert"]');
      expect(alerta?.textContent).toContain('No se ha podido actualizar esta ficha.');
      expect(alerta?.textContent).toContain('No se puede conectar con RadarEmpleo');
      expect(alerta?.textContent).toContain('puede no estar al día');
      expect(elemento().querySelector('h1')?.textContent).toContain('Dev guardado');
    });

    it('si es la primera vez que se abre, no habla de datos que no hay', async () => {
      await crear({});
      TestBed.inject(CandidaturasService).cargarDetalle(2);
      http.expectOne('/api/candidaturas/2').error(new ProgressEvent('error'));
      await fixture.whenStable();

      const alerta = elemento().querySelector('[role="alert"]');
      expect(alerta?.textContent).toContain('No se puede conectar con RadarEmpleo');
      expect(alerta?.textContent).not.toContain('puede no estar al día');
    });

    it('«Reintentar» quita el aviso en cuanto la ficha carga', async () => {
      await crear({});
      await fallarRecarga();

      [...elemento().querySelectorAll('button')]
        .find((b) => b.textContent?.includes('Reintentar'))!
        .click();
      http.expectOne('/api/candidaturas/1').flush(crearDetalle({ id: 1 }));
      await fixture.whenStable();

      expect(elemento().querySelector('[role="alert"]')).toBeNull();
    });
  });

  it('los textos largos pueden partirse y las columnas encogerse (URL en la pega, una nota...)', async () => {
    await crear({ pega: `https://acme.com/${'a'.repeat(300)}` });

    const raiz = elemento().querySelector('[tabindex="-1"]');
    const columnas = elemento().querySelectorAll('.grid > section');

    // La maquetación no se puede medir en jsdom: esto solo evita que se quiten las clases
    expect(raiz?.classList.contains('[overflow-wrap:anywhere]')).toBe(true);
    expect(columnas).toHaveLength(2);
    columnas.forEach((columna) => expect(columna.classList.contains('min-w-0')).toBe(true));
  });

  describe('modalidad', () => {
    function modalidad(): string {
      const dt = [...elemento().querySelectorAll('dt')].find(
        (d) => d.textContent?.trim() === 'Modalidad',
      )!;
      return dt.nextElementSibling!.textContent!.replace(/\s+/g, ' ').trim();
    }

    it('el detalle igual a la etiqueta (sin mirar mayúsculas ni espacios) no se repite', async () => {
      await crear({ modalidad: 'Remoto', modalidadDetalle: '  remoto ' });

      expect(modalidad()).toBe('Remoto');
    });

    it('el detalle que añade algo sí sale debajo', async () => {
      await crear({ modalidad: 'Hibrido', modalidadDetalle: 'Híbrido, 2 días en oficina' });

      expect(modalidad()).toBe('Híbrido Híbrido, 2 días en oficina');
    });
  });

  describe('análisis y notas en Markdown', () => {
    /** El bloque del análisis: lo que va debajo de su título */
    function analisisPintado(): HTMLElement {
      const titulo = [...elemento().querySelectorAll('h3')].find(
        (h) => h.textContent?.trim() === 'Análisis',
      )!;
      return titulo.parentElement!.querySelector<HTMLElement>('app-texto-markdown')!;
    }

    it('el análisis aplica las negritas y las listas, sin asteriscos a la vista', async () => {
      await crear({
        analisis: '**Oferta inventada para pruebas.**\n\n- Cumple: C#\n- Riesgo: **inglés**',
      });

      const analisis = analisisPintado();
      expect(analisis.querySelector('p strong')?.textContent).toBe(
        'Oferta inventada para pruebas.',
      );
      expect([...analisis.querySelectorAll('ul li')].map((li) => li.textContent)).toEqual([
        'Cumple: C#',
        'Riesgo: inglés',
      ]);
      expect(analisis.textContent).not.toContain('*');
    });

    it('un <img> o un <script> del análisis no llegan a la página', async () => {
      await crear({
        analisis:
          'Antes <script>alert(1)</script><img src="https://espia.example/p.png" onerror="alert(2)"> ![x](https://espia.example/q.png) después',
      });

      const analisis = analisisPintado();
      expect(analisis.querySelector('script')).toBeNull();
      expect(analisis.querySelector('img')).toBeNull();
      expect(analisis.querySelector('[onerror]')).toBeNull();
      expect(analisis.textContent).toContain('Antes');
      expect(analisis.textContent).toContain('después');
    });

    it('un análisis sin Markdown se lee igual que antes: mismo texto y mismos saltos de línea', async () => {
      await crear({ analisis: 'Encaja por la zona.\nPiden inglés alto.\n\nSalario sin indicar.' });

      const analisis = analisisPintado();
      const parrafos = [...analisis.querySelectorAll('p')];
      expect(parrafos.map((p) => p.textContent)).toEqual([
        'Encaja por la zona.Piden inglés alto.',
        'Salario sin indicar.',
      ]);
      expect(parrafos[0].querySelectorAll('br')).toHaveLength(1);
      expect(analisis.querySelector('strong, em, ul, ol, h1, h2, h3, code, a')).toBeNull();
    });

    it('una nota también: el análisis anterior que guarda Claude se pinta con su formato', async () => {
      await crear({
        notas: [
          {
            ...NOTA,
            texto:
              'Análisis anterior, sustituido por Claude el 23/11:\n\nEncaje: Medio\nPega: (sin pega)\n\n- **Cumple** C#',
          },
        ],
      });

      const nota = elemento().querySelector<HTMLElement>('ol app-texto-markdown')!;
      expect(nota.querySelector('li strong')?.textContent).toBe('Cumple');
      expect(nota.querySelectorAll('br')).toHaveLength(1);
      expect(nota.textContent).toContain('Pega: (sin pega)');
    });

    function notaPintada(): HTMLElement {
      return elemento().querySelector<HTMLElement>('ol app-texto-markdown')!;
    }

    it('un enlace dentro de una nota se abre en otra pestaña con rel="noopener noreferrer"', async () => {
      await crear({
        notas: [{ ...NOTA, texto: 'La oferta: https://ejemplo.com/o/1 y [otra](https://b.test)' }],
      });

      const enlaces = [...notaPintada().querySelectorAll('a')];
      expect(enlaces).toHaveLength(2);
      for (const enlace of enlaces) {
        expect(enlace.getAttribute('target')).toBe('_blank');
        expect(enlace.getAttribute('rel')).toBe('noopener noreferrer');
      }
    });

    it('un <script> o un <img> dentro de una nota no llegan a la página', async () => {
      await crear({
        notas: [
          {
            ...NOTA,
            texto:
              'Antes <script>alert(1)</script><img src="https://espia.example/p.png" onerror="alert(2)"> ![x](https://espia.example/q.png) después',
          },
        ],
      });

      const nota = notaPintada();
      expect(nota.querySelector('script')).toBeNull();
      expect(nota.querySelector('img')).toBeNull();
      expect(nota.querySelector('[onerror]')).toBeNull();
      expect(nota.textContent).toContain('Antes');
      expect(nota.textContent).toContain('después');
    });

    it('lo escrito entre < y > en una nota no desaparece', async () => {
      await crear({ notas: [{ ...NOTA, texto: 'Hablé con <Recursos> hoy' }] });

      expect(notaPintada().textContent).toContain('Hablé con <Recursos> hoy');
    });

    it('la pega sigue siendo texto tal cual', async () => {
      await crear({ pega: 'Piden **inglés** alto' });

      expect(elemento().textContent).toContain('Piden **inglés** alto');
    });

    it('enseña el bloque «Texto de la oferta» con el texto pegado', async () => {
      await crear({ textoOferta: 'Buscamos Angular' });

      expect(elemento().querySelector('#titulo-texto-oferta')?.textContent).toContain(
        'Texto de la oferta',
      );
      expect(elemento().querySelector('#texto-oferta-guardado')?.textContent).toContain(
        'Buscamos Angular',
      );
    });

    it('descartada y sin texto pegado, el bloque «Texto de la oferta» no sale; con texto, sí', async () => {
      await crear({ estado: 'Descartada', motivoDescarte: 'Ingles' });
      expect(elemento().querySelector('#titulo-texto-oferta')).toBeNull();

      TestBed.resetTestingModule();
      await crear({ estado: 'Descartada', motivoDescarte: 'Ingles', textoOferta: 'Oferta' });
      expect(elemento().querySelector('#titulo-texto-oferta')).not.toBeNull();
    });

    it('sin poder analizar, al guardar el texto pegado el aviso no sugiere analizar', async () => {
      await crear({});
      await guardarTextoOferta();

      expect(avisos.exito).toHaveBeenCalledWith('Texto de la oferta guardado.');
    });
  });

  describe('notas', () => {
    function botonBorrarNota(): HTMLButtonElement {
      return elemento().querySelector<HTMLButtonElement>('ol button')!;
    }

    function tituloHistorial(): HTMLElement {
      return elemento().querySelector<HTMLElement>('#titulo-historial')!;
    }

    async function escribirYEnviarNota(): Promise<void> {
      const campo = campoNota();
      campo.value = 'Llamar el lunes';
      campo.dispatchEvent(new Event('input'));
      // El del historial: el bloque «Texto de la oferta» también tiene su formulario
      elemento()
        .querySelector<HTMLButtonElement>(
          'section[aria-labelledby="titulo-historial"] form button[type="submit"]',
        )!
        .click();
      await fixture.whenStable();
    }

    it('«Añadir nota» del aviso lleva el foco al campo de la nota', async () => {
      await crear({ estado: 'Preparada' });
      vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
      boton('Marcar enviada').click();
      responderEstado('Enviada');
      await fixture.whenStable();
      expect(document.activeElement).toBe(estadoActual());

      (avisos.deshacible.mock.calls[0][2] as AccionAviso).alPulsar();
      await fixture.whenStable();

      expect(document.activeElement).toBe(campoNota());
    });

    it('«Deshacer» del aviso devuelve la ficha al estado anterior con lo que dice la API', async () => {
      await crear({ estado: 'Preparada' });
      vi.useFakeTimers();
      boton('Marcar enviada').click();
      responderEstado('Enviada');
      await pasan(MARGEN_PINTADO_MS);
      expect(estadoActual().textContent).toContain('Enviada');

      // Pasada la pausa del doble clic, que también frena el deshacer
      await pasan(500 + MARGEN_PINTADO_MS);
      (document.activeElement as HTMLElement | null)?.blur();
      (avisos.deshacible.mock.calls[0][1] as () => boolean)();
      http.expectOne('/api/candidaturas/1/estado/deshacer').flush(
        crearDetalle({
          id: 1,
          estado: 'Preparada',
          estadosPosibles: estadosPosibles('Preparada'),
        }),
      );
      await pasan(MARGEN_PINTADO_MS);

      expect(estadoActual().textContent).toContain('Preparada');
      expect(boton('Marcar enviada')).toBeDefined();
      expect(avisos.exito).toHaveBeenCalledWith('Cambio deshecho.');
      // El foco vuelve al bloque «Cambiar estado», no a <body>
      expect(document.activeElement).toBe(
        elemento().querySelector('[aria-labelledby="titulo-acciones"]'),
      );
    });

    it('al borrar una nota, el foco va al título del historial', async () => {
      await crear({ notas: [NOTA] });
      abrirDialogo.mockReturnValue({ afterClosed: () => of(true) });
      botonBorrarNota().focus();

      botonBorrarNota().click();
      http.expectOne('/api/notas/9').flush(null, { status: 204, statusText: 'No Content' });
      await fixture.whenStable();

      expect(elemento().querySelector('ol button')).toBeNull();
      expect(document.activeElement).toBe(tituloHistorial());
      expect(avisos.exito).toHaveBeenCalledWith('Nota borrada.');
    });

    it('si no se puede borrar, la nota sigue ahí y el foco no se mueve', async () => {
      await crear({ notas: [NOTA] });
      abrirDialogo.mockReturnValue({ afterClosed: () => of(true) });
      const borrar = botonBorrarNota();
      borrar.focus();

      borrar.click();
      http
        .expectOne('/api/notas/9')
        .flush({ detail: 'No se pudo.' }, { status: 500, statusText: 'Server Error' });
      await fixture.whenStable();

      expect(document.activeElement).toBe(borrar);
      expect(avisos.error).toHaveBeenCalled();
    });

    it('salir mientras se guarda una nota no la cancela ni da errores', async () => {
      await crear({});
      await escribirYEnviarNota();

      fixture.destroy();
      const peticion = http.expectOne('/api/candidaturas/1/notas');
      expect(peticion.cancelled).toBe(false);
      peticion.flush(NOTA, { status: 201, statusText: 'Created' });

      expect(avisos.exito).toHaveBeenCalledWith('Nota añadida.');
    });

    it('si falla con la ficha cerrada, el error por campo sale como aviso', async () => {
      await crear({});
      await escribirYEnviarNota();

      fixture.destroy();
      http
        .expectOne('/api/candidaturas/1/notas')
        .flush(
          { detail: 'La nota es demasiado larga.', errors: { texto: ['Demasiado larga.'] } },
          { status: 400, statusText: 'Bad Request' },
        );

      expect(avisos.error).toHaveBeenCalledWith('La nota es demasiado larga.');
    });

    it('borrar una nota y salir antes de la respuesta no intenta mover el foco', async () => {
      await crear({ notas: [NOTA] });
      abrirDialogo.mockReturnValue({ afterClosed: () => of(true) });
      botonBorrarNota().click();

      fixture.destroy();
      const peticion = http.expectOne('/api/notas/9');
      expect(peticion.cancelled).toBe(false);
      peticion.flush(null, { status: 204, statusText: 'No Content' });

      expect(avisos.exito).toHaveBeenCalledWith('Nota borrada.');
    });
  });

  it('borrar la candidatura y salir antes de la respuesta no devuelve al tablero', async () => {
    await crear({});
    const navegar = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    abrirDialogo.mockReturnValue({ afterClosed: () => of(true) });
    [...elemento().querySelectorAll('button')]
      .find((b) => b.getAttribute('aria-label') === 'Borrar candidatura')!
      .click();

    fixture.destroy();
    http.expectOne('/api/candidaturas/1').flush(null, { status: 204, statusText: 'No Content' });

    expect(avisos.exito).toHaveBeenCalledWith('Candidatura borrada.');
    expect(navegar).not.toHaveBeenCalled();
  });

  describe('recordatorios', () => {
    const SEGUIMIENTO = crearRecordatorio({
      id: 4,
      candidaturaId: 1,
      tipo: 'Seguimiento',
      titulo: 'Seguimiento: Desarrollador Angular en Acme',
      fechaHora: '2026-11-20T08:00:00Z',
    });

    function seccion(): HTMLElement {
      return elemento().querySelector<HTMLElement>('[aria-labelledby="titulo-recordatorios"]')!;
    }

    function botonRecordatorio(etiqueta: string): HTMLButtonElement {
      return seccion().querySelector<HTMLButtonElement>(`button[aria-label="${etiqueta}"]`)!;
    }

    function botonAnadir(): HTMLButtonElement | undefined {
      return [...seccion().querySelectorAll('button')].find((b) =>
        b.textContent?.includes('Añadir recordatorio'),
      );
    }

    it('los enseña como tarjetas, sin posponer ni relleno', async () => {
      await crear({ estado: 'Enviada', recordatorios: [SEGUIMIENTO] });

      expect(seccion().querySelectorAll('app-tarjeta-recordatorio')).toHaveLength(1);
      expect(seccion().textContent).toContain('Seguimiento: Desarrollador Angular en Acme');
      expect(seccion().querySelector('[mat-flat-button]')).toBeNull();
      expect(seccion().querySelector('button[aria-label^="Posponer"]')).toBeNull();
      // Ya se está en la ficha: el título no enlaza a ella
      expect(seccion().querySelector('a')).toBeNull();
    });

    it('sin recordatorios mantiene el texto de siempre', async () => {
      await crear({});

      expect(seccion().textContent).toContain('No hay recordatorios.');
    });

    it('«Añadir recordatorio» abre el diálogo con la candidatura, como seguimiento', async () => {
      await crear({ estado: 'Enviada' });

      botonAnadir()!.click();

      const [componente, opciones] = abrirDialogo.mock.calls[0];
      expect(componente).toBe(DialogoRecordatorio);
      expect(opciones.data.tipoInicial).toBe('Seguimiento');
      expect(opciones.data.candidatura).toEqual(
        expect.objectContaining({ id: 1, empresa: 'Acme', puesto: 'Desarrollador Angular' }),
      );
    });

    it('con la candidatura en entrevista, empieza como entrevista', async () => {
      await crear({ estado: 'Entrevista' });

      botonAnadir()!.click();

      expect(abrirDialogo.mock.calls[0][1].data.tipoInicial).toBe('Entrevista');
    });

    it('«Apuntar la entrevista» del aviso abre el diálogo como entrevista, una sola vez', async () => {
      await crear({ estado: 'Enviada' });
      vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);

      TestBed.inject(CambioEstadoService).mover(
        { id: 1, empresa: 'Acme', puesto: 'Desarrollador Angular', estado: 'Enviada' },
        'Entrevista',
      );
      http.expectOne('/api/candidaturas/1/estado').flush(
        crearDetalle({
          id: 1,
          estado: 'Entrevista',
          estadosPosibles: estadosPosibles('Entrevista'),
        }),
      );
      await fixture.whenStable();
      expect(abrirDialogo).not.toHaveBeenCalled();

      const accion = avisos.deshacible.mock.calls[0][2] as AccionAviso;
      expect(accion.texto).toBe('Apuntar la entrevista');
      accion.alPulsar();
      await fixture.whenStable();

      expect(abrirDialogo).toHaveBeenCalledTimes(1);
      const [componente, opciones] = abrirDialogo.mock.calls[0];
      expect(componente).toBe(DialogoRecordatorio);
      expect(opciones.data.tipoInicial).toBe('Entrevista');
      expect(opciones.data.candidatura).toEqual(expect.objectContaining({ id: 1 }));
      expect(TestBed.inject(CambioEstadoService).entrevistaPedida()).toBeNull();
    });

    it('con una oferta en la mano, empieza como plazo', async () => {
      await crear({ estado: 'Oferta' });

      botonAnadir()!.click();

      expect(abrirDialogo.mock.calls[0][1].data.tipoInicial).toBe('Plazo');
    });

    it('va con borde: el relleno de la ficha es el del cambio de estado', async () => {
      await crear({ estado: 'Enviada' });

      expect(botonAnadir()!.hasAttribute('mat-stroked-button')).toBe(true);
    });

    it.each(['Descartada', 'Cerrada'] as const)(
      'en una %s no se puede añadir y dice por qué no salen en Hoy',
      async (estado) => {
        await crear({ estado, recordatorios: [SEGUIMIENTO] });

        expect(botonAnadir()).toBeUndefined();
        expect(seccion().textContent).toContain(
          `No sale en Inicio porque la candidatura está ${estado.toLowerCase()}.`,
        );
      },
    );

    it('en una descartada con todo hecho no hace falta la explicación', async () => {
      await crear({ estado: 'Descartada', recordatorios: [{ ...SEGUIMIENTO, hecho: true }] });

      expect(seccion().textContent).not.toContain('No sale en Inicio');
    });

    it('en una candidatura en curso no sale la explicación', async () => {
      await crear({ estado: 'Enviada', recordatorios: [SEGUIMIENTO] });

      expect(seccion().textContent).not.toContain('No sale en Inicio');
    });

    it('marcar como hecho pone al día la lista sin recargar la ficha', async () => {
      await crear({ estado: 'Enviada', recordatorios: [SEGUIMIENTO] });

      botonRecordatorio('Hecho: Seguimiento: Desarrollador Angular en Acme').click();
      const peticion = http.expectOne('/api/recordatorios/4/hecho');
      expect(peticion.request.body).toEqual({ hecho: true });
      peticion.flush({ ...SEGUIMIENTO, hecho: true, fechaHecho: '2026-11-13T09:00:00Z' });
      await fixture.whenStable();

      expect(
        botonRecordatorio('Pendiente otra vez: Seguimiento: Desarrollador Angular en Acme'),
      ).not.toBeNull();
      expect(avisos.deshacible).toHaveBeenCalledWith(
        'Hecho: «Seguimiento: Desarrollador Angular en Acme».',
        expect.any(Function),
      );
      // afterEach comprueba que no se ha pedido el panel de Hoy (no se ha pasado por él)
    });

    it('«Pendiente otra vez» lo reabre', async () => {
      await crear({ estado: 'Enviada', recordatorios: [{ ...SEGUIMIENTO, hecho: true }] });

      botonRecordatorio('Pendiente otra vez: Seguimiento: Desarrollador Angular en Acme').click();
      const peticion = http.expectOne('/api/recordatorios/4/hecho');
      expect(peticion.request.body).toEqual({ hecho: false });
      peticion.flush(SEGUIMIENTO);
      await fixture.whenStable();

      expect(botonRecordatorio('Hecho: Seguimiento: Desarrollador Angular en Acme')).not.toBeNull();
    });

    it('editar abre el diálogo con el recordatorio', async () => {
      await crear({ estado: 'Enviada', recordatorios: [SEGUIMIENTO] });

      botonRecordatorio('Más acciones: Seguimiento: Desarrollador Angular en Acme').click();
      await fixture.whenStable();
      opcionesDelMenu()[0].click();

      expect(abrirDialogo.mock.calls[0][1].data.recordatorio).toEqual(SEGUIMIENTO);
    });

    it('borrar pide confirmación, lo quita de la lista y lleva el foco al título', async () => {
      await crear({ estado: 'Enviada', recordatorios: [SEGUIMIENTO] });
      abrirDialogo.mockReturnValue({ afterClosed: () => of(true) });

      botonRecordatorio('Más acciones: Seguimiento: Desarrollador Angular en Acme').click();
      await fixture.whenStable();
      opcionesDelMenu()[1].click();

      expect(abrirDialogo.mock.calls[0][1].data.titulo).toBe('Borrar recordatorio');
      http.expectOne('/api/recordatorios/4').flush(null, { status: 204, statusText: 'No Content' });
      await fixture.whenStable();

      expect(seccion().querySelector('app-tarjeta-recordatorio')).toBeNull();
      expect(avisos.exito).toHaveBeenCalledWith('Recordatorio borrado.');
      expect(document.activeElement).toBe(seccion().querySelector('h2'));
    });

    it('si no se confirma, no borra nada', async () => {
      await crear({ estado: 'Enviada', recordatorios: [SEGUIMIENTO] });
      abrirDialogo.mockReturnValue({ afterClosed: () => of(false) });

      botonRecordatorio('Más acciones: Seguimiento: Desarrollador Angular en Acme').click();
      await fixture.whenStable();
      opcionesDelMenu()[1].click();

      expect(seccion().querySelectorAll('app-tarjeta-recordatorio')).toHaveLength(1);
    });
  });

  describe('analizar el encaje con Claude', () => {
    const URL_EJECUCIONES = '/api/agentes/ejecuciones';
    const analisis = (cambios: Partial<EjecucionAgente> = {}) =>
      crearEjecucion({ id: 5, candidaturaId: 1, ...cambios });

    const AHORA = new Date('2026-11-23T10:01:20Z');

    /**
     * Como al entrar en frío (F5): la ficha pide /api/sistema/info, luego el estado y la última. Con reloj
     * simulado desde aquí: el seguimiento pide cada 5 s
     */
    async function conAgentes(
      ultima: EjecucionAgente | null = null,
      id = 1,
      preparaciones: Preparacion[] = [],
    ): Promise<void> {
      vi.useFakeTimers();
      vi.setSystemTime(AHORA);
      http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles: true }));
      await pasan(0);
      http.expectOne('/api/agentes/estado').flush(crearEstadoAgentes());
      const ultimas = http.expectOne((r) => r.url === URL_EJECUCIONES);
      expect(ultimas.request.params.toString()).toBe(
        `tarea=AnalizarEncaje&limite=1&candidaturaId=${id}`,
      );
      ultimas.flush(ultima ? [ultima] : []);
      preparacionesDe(id, preparaciones);
      await pasan(MARGEN_PINTADO_MS);
    }

    function botonTexto(texto: string): HTMLButtonElement | undefined {
      return [...elemento().querySelectorAll('button')].find((b) => b.textContent?.includes(texto));
    }

    const botonAnalizar = () =>
      botonTexto('Analizar encaje con Claude') ?? botonTexto('Volver a analizar el encaje');
    const tarjeta = () => elemento().querySelector('app-estado-ejecucion');

    async function lanzar(): Promise<void> {
      botonAnalizar()!.click();
      const peticion = http.expectOne('/api/agentes/analizar/1');
      expect(peticion.request.body).toEqual({});
      peticion.flush(analisis());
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

    describe('al guardar el texto pegado de la oferta', () => {
      it.each([
        ['SinValorar', 'Texto de la oferta guardado. Ya puedes analizar el encaje.'],
        [
          'Alto',
          'Texto de la oferta guardado. Vuelve a analizar el encaje para que lo tenga en cuenta.',
        ],
      ] as const)('con encaje %s el aviso lo sugiere', async (encaje, mensaje) => {
        await crear({ estado: 'Enviada', encaje }, true);
        await conAgentes();

        await guardarTextoOferta(true);

        expect(avisos.exito).toHaveBeenCalledWith(mensaje, {
          texto: 'Ir al análisis',
          alPulsar: expect.any(Function),
        });
      });

      it('«Ir al análisis» lleva el foco al botón de analizar sin lanzar nada', async () => {
        await crear({ estado: 'Enviada' }, true);
        await conAgentes();
        await guardarTextoOferta(true);

        (avisos.exito.mock.calls[0][1] as AccionAviso).alPulsar();

        expect(document.activeElement).toBe(botonAnalizar());
        http.expectNone('/api/agentes/analizar/1');
      });
    });

    describe('si el último análisis no pudo leer la oferta', () => {
      const YA_PEGADO =
        'Ya has pegado el texto: vuelve a analizar el encaje para que lo tenga en cuenta.';

      it('sin texto pegado ofrece pegarlo: abre el campo del bloque con el foco', async () => {
        await crear({ estado: 'Enviada', ofertaLeida: false }, true);
        await conAgentes();
        const pegar = [...elemento().querySelectorAll('button')].filter(
          (b) => b.textContent?.trim() === 'Pegar el texto de la oferta',
        );
        // El de debajo del análisis y el del propio bloque
        expect(pegar).toHaveLength(2);
        expect(pegar[0].hasAttribute('mat-stroked-button')).toBe(true);

        pegar[0].click();
        await pasan(MARGEN_PINTADO_MS);

        expect(document.activeElement).toBe(
          elemento().querySelector('[formcontrolname="textoOferta"]'),
        );
        expect(elemento().textContent).not.toContain(YA_PEGADO);
      });

      it('con el texto ya pegado pide volver a analizar e «Ir al análisis» lleva al botón', async () => {
        await crear({ estado: 'Enviada', ofertaLeida: false, textoOferta: 'Oferta' }, true);
        await conAgentes();

        const estado = [...elemento().querySelectorAll('[role="status"]')].find((e) =>
          e.textContent?.includes(YA_PEGADO),
        )!;
        expect(estado).toBeDefined();
        expect(botonTexto('Pegar el texto de la oferta')).toBeUndefined();

        botonTexto('Ir al análisis')!.click();

        expect(document.activeElement).toBe(botonAnalizar());
        http.expectNone('/api/agentes/analizar/1');
      });

      it('si la leyó (o no hay análisis), no dice nada', async () => {
        await crear({ estado: 'Enviada', ofertaLeida: true }, true);
        await conAgentes();

        expect(elemento().textContent).not.toContain(YA_PEGADO);
        // Solo el del bloque del texto de la oferta
        expect(
          [...elemento().querySelectorAll('button')].filter(
            (b) => b.textContent?.trim() === 'Pegar el texto de la oferta',
          ),
        ).toHaveLength(1);
      });
    });

    it('sin agentes disponibles no sale; con ellos va con borde y el único relleno es el del estado', async () => {
      await crear({ estado: 'Enviada', encaje: 'SinValorar' }, true);
      expect(botonAnalizar()).toBeUndefined();

      await conAgentes();

      expect(botonAnalizar()!.textContent!.trim()).toBe('Analizar encaje con Claude');
      expect(botonAnalizar()!.hasAttribute('mat-stroked-button')).toBe(true);
      const gasto = elemento().querySelector(
        `#${botonAnalizar()!.getAttribute('aria-describedby')}`,
      );
      expect(gasto?.textContent?.trim()).toBe('Usa un poco de tu tope diario de Claude.');
      expect(elemento().querySelectorAll('[mat-flat-button]')).toHaveLength(1);
    });

    it.each(['Descartada', 'Cerrada'] as const)('en una %s no sale', async (estado) => {
      await crear({ estado, motivoDescarte: estado === 'Descartada' ? 'Ingles' : null }, true);
      await conAgentes();

      expect(botonAnalizar()).toBeUndefined();
    });

    it('al pulsar, la tarjeta sale en su sitio con el foco y un doble toque no la cancela', async () => {
      await crear({ estado: 'Enviada', empresa: 'Acme' }, true);
      await conAgentes();

      await lanzar();

      expect(botonAnalizar()).toBeUndefined();
      expect(document.activeElement?.getAttribute('aria-label')).toBe(
        'Tarea de Claude: Análisis del encaje · Acme',
      );
      botonTexto('Cancelar la tarea')!.click();
      http.expectNone(`${URL_EJECUCIONES}/5/cancelar`);
    });

    it('al terminar en Ok recarga la ficha, avisa con el encaje y vuelve el botón con el foco', async () => {
      await crear({ estado: 'Enviada' }, true);
      await conAgentes();
      await lanzar();

      await seguimiento(5, analisis({ estado: 'Ok', resumen: 'Encaje medio. Sin pega.' }));
      http
        .expectOne('/api/candidaturas/1')
        .flush(crearDetalle({ id: 1, estado: 'Enviada', encaje: 'Medio' }));
      await pasan(MARGEN_PINTADO_MS);

      expect(avisos.exito).toHaveBeenCalledWith('Encaje actualizado: Alto → Medio.');
      expect(elemento().textContent).toContain('Encaje medio. Sin pega.');
      expect(botonAnalizar()!.textContent!.trim()).toBe('Volver a analizar el encaje');
      expect(document.activeElement).toBe(botonAnalizar());
    });

    it('si al terminar el foco no estaba en la tarjeta (leyendo otra cosa), no se mueve', async () => {
      await crear({ estado: 'Enviada' }, true);
      await conAgentes();
      await lanzar();
      (document.activeElement as HTMLElement).blur();

      await seguimiento(5, analisis({ estado: 'Ok' }));
      http.expectOne('/api/candidaturas/1').flush(crearDetalle({ id: 1, estado: 'Enviada' }));
      await pasan(MARGEN_PINTADO_MS);

      expect(document.activeElement).toBe(document.body);
    });

    it('con la oferta cerrada no recarga ni descarta: propone descartar con el motivo ya elegido', async () => {
      await crear({ estado: 'Enviada' }, true);
      await conAgentes();
      await lanzar();

      await seguimiento(5, analisis({ estado: 'Ok', estadoOferta: 'Cerrada' }));

      http.expectNone('/api/candidaturas/1');
      expect(avisos.exito).toHaveBeenCalledWith(
        'La oferta de Acme ya no está publicada. ¿La descartas?',
        {
          texto: 'Descartar',
          alPulsar: expect.any(Function),
        },
      );
      expect(botonAnalizar()).toBeUndefined();
      const descartar = botonTexto('Descartar: oferta cerrada')!;
      expect(descartar.classList).toContain('boton-peligro-borde');
      expect(document.activeElement).toBe(descartar);

      descartar.click();
      expect(abrirDialogo.mock.calls[0][1].data).toMatchObject({
        destino: 'Descartada',
        motivo: 'Cerrada',
      });
      http.expectNone('/api/candidaturas/1/estado');

      // «Descartar» del aviso abre el mismo diálogo
      await pasan(500);
      (avisos.exito.mock.calls[0][1] as AccionAviso).alPulsar();
      expect(abrirDialogo).toHaveBeenCalledTimes(2);
      expect(abrirDialogo.mock.calls[1][1].data).toMatchObject({ motivo: 'Cerrada' });
    });

    it('«Descartar» del aviso, ya en otra ficha, abre el diálogo de la candidatura de la oferta', async () => {
      await crear({ estado: 'Enviada' }, true);
      await conAgentes();
      await lanzar();
      await seguimiento(5, analisis({ estado: 'Ok', estadoOferta: 'Cerrada' }));

      fixture.componentRef.setInput('id', 2);
      await pasan(0);
      http
        .expectOne('/api/candidaturas/2')
        .flush(crearDetalle({ id: 2, empresa: 'Otra', puesto: 'Otro puesto' }));
      http.expectOne((r) => r.url === URL_EJECUCIONES).flush([]);
      preparacionesDe(2);
      await pasan(MARGEN_PINTADO_MS);

      (avisos.exito.mock.calls[0][1] as AccionAviso).alPulsar();
      expect(abrirDialogo.mock.calls[0][1].data).toMatchObject({
        empresa: 'Acme',
        destino: 'Descartada',
        motivo: 'Cerrada',
      });
    });

    it('con un 403 de otra visita pregunta el estado una sola vez y, si contesta, retoma', async () => {
      await crear({ estado: 'Enviada' }, true);
      vi.useFakeTimers();
      vi.setSystemTime(AHORA);
      http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles: true }));
      await pasan(0);
      http
        .expectOne('/api/agentes/estado')
        .flush({ detail: 'No.' }, { status: 403, statusText: 'Forbidden' });
      http.expectOne((r) => r.url === URL_EJECUCIONES).flush([]);
      preparacionesDe();
      await pasan(MARGEN_PINTADO_MS);
      expect(botonAnalizar()).toBeUndefined();

      // Otra visita a la ficha, con la info ya cargada
      fixture.destroy();
      const cargarEstado = vi.spyOn(TestBed.inject(AgentesService), 'cargarEstado');
      fixture = TestBed.createComponent(FichaPageComponent);
      fixture.componentRef.setInput('id', 1);
      await pasan(0);
      http.expectOne('/api/candidaturas/1').flush(crearDetalle({ id: 1, estado: 'Enviada' }));
      http.expectOne('/api/agentes/estado').flush(crearEstadoAgentes());
      await pasan(MARGEN_PINTADO_MS);
      http.expectOne((r) => r.url === URL_EJECUCIONES).flush([analisis()]);
      preparacionesDe();
      await pasan(MARGEN_PINTADO_MS);

      expect(cargarEstado).toHaveBeenCalledTimes(1);
      expect(tarjeta()).not.toBeNull();

      // Volver a guardar la misma info no repite la consulta de la última
      TestBed.inject(SistemaService).cargarInfo();
      http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles: true }));
      await pasan(MARGEN_PINTADO_MS);
      http.expectNone((r) => r.url === URL_EJECUCIONES);
    });

    it('al entrar en frío (F5) pide la info, el estado y la última, y retoma la que sigue en marcha', async () => {
      await crear({ estado: 'Enviada' }, true);
      await conAgentes(analisis({ estado: 'EnCurso', inicio: '2026-11-23T10:00:00Z' }));

      expect(tarjeta()).not.toBeNull();
      expect(botonAnalizar()).toBeUndefined();
    });

    it('al entrar, una ya terminada no sale ni avisa', async () => {
      await crear({ estado: 'Enviada' }, true);
      await conAgentes(analisis({ estado: 'Ok' }));

      expect(tarjeta()).toBeNull();
      expect(botonAnalizar()).toBeDefined();
      expect(avisos.exito).not.toHaveBeenCalled();
    });

    it.each(['Descartada', 'Cerrada'] as const)(
      'si al recargar la ficha está %s, no dice nada del encaje: el análisis no se ha guardado',
      async (estado) => {
        await crear({ estado: 'Enviada' }, true);
        await conAgentes();
        await lanzar();
        const resumen =
          'La candidatura se ha descartado o cerrado mientras se analizaba: no se ha guardado el análisis.';

        await seguimiento(5, analisis({ estado: 'Ok', resumen }));
        http
          .expectOne('/api/candidaturas/1')
          .flush(crearDetalle({ id: 1, estado, motivoDescarte: 'Ingles', encaje: 'Alto' }));
        await pasan(MARGEN_PINTADO_MS);

        expect(avisos.exito).not.toHaveBeenCalled();
        expect(elemento().textContent).toContain(resumen);
      },
    );

    it('si la API ya no la encuentra, vuelve el botón de lanzar', async () => {
      await crear({ estado: 'Enviada' }, true);
      await conAgentes();
      await lanzar();

      await seguimiento(5, null);

      expect(botonAnalizar()).toBeDefined();
    });

    it('tras reintentar desde la tarjeta sigue a la nueva hasta el final', async () => {
      await crear({ estado: 'Enviada' }, true);
      await conAgentes();
      await lanzar();
      await seguimiento(5, analisis({ estado: 'Error', error: 'Se interrumpió.' }));
      expect(botonAnalizar()).toBeUndefined();

      botonTexto('Reintentar')!.click();
      http.expectOne(`${URL_EJECUCIONES}/5/reintentar`).flush(analisis({ id: 6 }));
      await seguimiento(6, analisis({ id: 6, estado: 'Ok' }));

      http.expectOne('/api/candidaturas/1').flush(crearDetalle({ id: 1, encaje: 'Alto' }));
      await pasan(MARGEN_PINTADO_MS);
      expect(avisos.exito).toHaveBeenCalledWith('Encaje sin cambios: Alto.');
    });

    it('en una ficha descartada, la tarjeta que acaba en error no ofrece «Reintentar»', async () => {
      await crear({ estado: 'Descartada', motivoDescarte: 'Ingles' }, true);
      await conAgentes(analisis());

      await seguimiento(5, analisis({ estado: 'Error', error: 'Se interrumpió.' }));

      expect(tarjeta()).not.toBeNull();
      expect(botonTexto('Reintentar')).toBeUndefined();
    });

    it('si se cambia de ficha antes de que conteste, la tarjeta de la otra no se lleva el foco', async () => {
      await crear({ estado: 'Enviada' }, true);
      await conAgentes();
      botonAnalizar()!.click();
      fixture.componentRef.setInput('id', 2);
      await pasan(0);
      http.expectOne('/api/candidaturas/2').flush(crearDetalle({ id: 2, estado: 'Enviada' }));
      http.expectOne('/api/agentes/analizar/1').flush(analisis());
      await pasan(MARGEN_PINTADO_MS);

      const ultimas = http.expectOne((r) => r.url === URL_EJECUCIONES);
      ultimas.flush([analisis({ id: 9, candidaturaId: 2 })]);
      preparacionesDe(2);
      await pasan(MARGEN_PINTADO_MS);

      expect(tarjeta()).not.toBeNull();
      expect(document.activeElement?.closest('app-estado-ejecucion')).toBeNull();
    });

    describe('preparar el CV y la carta', () => {
      const preparacion = (cambios: Partial<Preparacion> = {}) =>
        crearPreparacion({ id: 7, candidaturaId: 1, ...cambios });
      const botonPreparar = () => botonTexto('Preparar CV y carta');
      const bloque = () =>
        elemento().querySelector<HTMLElement>('app-panel-preparacion [tabindex="-1"]');
      const GASTO_PREPARAR =
        'Usa parte de tu tope diario de Claude: más que analizar el encaje, porque redacta, revisa y corrige.';

      /** El diálogo se cierra cuando lo diga el test */
      function conDialogo(): Subject<string | undefined> {
        const cierre = new Subject<string | undefined>();
        abrirDialogo.mockReturnValue({ afterClosed: () => cierre });
        return cierre;
      }

      /** Lo que hace el diálogo al preparar: el servicio la registra y la sigue */
      async function prepararDesdeElDialogo(
        cierre: Subject<string | undefined>,
        conCarta = true,
      ): Promise<void> {
        TestBed.inject(PreparacionesService)
          .preparar(1, { rutaCvPartida: 'CV.docx', stack: 'NET', conCarta })
          .subscribe();
        http
          .expectOne((r) => r.method === 'POST' && r.url === '/api/candidaturas/1/preparaciones')
          .flush(preparacion({ conCarta }), { status: 202, statusText: 'Accepted' });
        cierre.next('preparando');
        cierre.complete();
        await pasan(MARGEN_PINTADO_MS);
      }

      /** La siguiente vuelta del seguimiento la deja como se diga */
      async function queda(cambios: Partial<Preparacion>): Promise<void> {
        await pasan(INTERVALO_SEGUIMIENTO_MS);
        http
          .expectOne('/api/preparaciones/7')
          .flush(preparacion({ fechaEstado: '2026-12-01T10:05:00Z', ...cambios }));
        await pasan(MARGEN_PINTADO_MS);
      }

      async function preparada(): Promise<void> {
        http.expectOne('/api/candidaturas/1').flush(
          crearDetalle({
            id: 1,
            estado: 'Preparada',
            estadosPosibles: estadosPosibles('Preparada'),
          }),
        );
        await pasan(MARGEN_PINTADO_MS);
      }

      it('en una Detectada con agentes sale con borde, al lado de analizar y con su propio aviso del gasto', async () => {
        await crear({ estado: 'Detectada' }, true);
        expect(botonPreparar()).toBeUndefined();

        await conAgentes();

        const boton = botonPreparar()!;
        expect(boton.hasAttribute('mat-stroked-button')).toBe(true);
        expect(
          elemento()
            .querySelector(`#${boton.getAttribute('aria-describedby')}`)
            ?.textContent?.trim(),
        ).toBe(GASTO_PREPARAR);
        expect(
          elemento().querySelector(`#${botonAnalizar()!.getAttribute('aria-describedby')}`)
            ?.textContent,
        ).toContain('Usa un poco de tu tope diario de Claude.');
        expect(elemento().textContent).not.toMatch(/USD|\$/);
        expect(elemento().textContent).not.toContain('Primero analiza el encaje');
      });

      it.each(['Preparada', 'Enviada'] as const)('en una %s no sale', async (estado) => {
        await crear({ estado }, true);
        await conAgentes();

        expect(botonPreparar()).toBeUndefined();
      });

      it('sin el encaje analizado dice que primero hay que analizarlo', async () => {
        await crear({ estado: 'Detectada', encaje: 'SinValorar' }, true);
        await conAgentes();

        const motivo = elemento().querySelector('#motivo-preparar');
        expect(motivo?.textContent?.trim()).toBe(
          'Primero analiza el encaje; después podrás preparar el CV y la carta.',
        );
        expect(botonPreparar()!.getAttribute('aria-describedby')).toBe(
          'motivo-preparar gasto-preparar',
        );
        expect(botonPreparar()!.getAttribute('aria-disabled')).not.toBe('true');
      });

      it('mientras se analiza queda desactivado, con el motivo, y no abre el diálogo', async () => {
        await crear({ estado: 'Detectada', encaje: 'SinValorar' }, true);
        await conAgentes();
        await lanzar();

        const boton = botonPreparar()!;
        expect(boton.getAttribute('aria-disabled')).toBe('true');
        expect(boton.getAttribute('aria-describedby')).toContain('motivo-preparar');
        boton.click();
        expect(abrirDialogo).not.toHaveBeenCalled();
      });

      it('si hay una en marcha, sale ella con su estado en vez del botón', async () => {
        await crear({ estado: 'Detectada' }, true);
        await conAgentes(null, 1, [preparacion({ estado: 'Redactando' })]);

        expect(botonPreparar()).toBeUndefined();
        expect(bloque()?.textContent).toContain('Preparando el CV y la carta');
        expect(bloque()?.querySelector('[role="status"]')?.textContent).toContain(
          'Redactando el CV y la carta…',
        );
      });

      it('la última que acabó con fallos se queda a la vista con su estado, junto al botón', async () => {
        await crear({ estado: 'Detectada' }, true);
        await conAgentes(null, 1, [
          preparacion({ estado: 'ConFallos', vuelta: 2, fallos: [], conCarta: false }),
        ]);

        expect(bloque()?.textContent).toContain('Preparación del CV');
        expect(bloque()?.textContent).toContain('Tras 2 correcciones');
        expect(botonPreparar()).toBeDefined();
      });

      it('una cancelada no sale', async () => {
        await crear({ estado: 'Detectada' }, true);
        await conAgentes(null, 1, [preparacion({ estado: 'Cancelada' })]);

        expect(bloque()).toBeNull();
      });

      it('una Lista sale y, si la ficha sigue en Detectada, el botón de preparar también', async () => {
        await crear({ estado: 'Detectada' }, true);
        await conAgentes(null, 1, [preparacion({ estado: 'Lista', veredicto: 'Lista' })]);

        expect(bloque()?.textContent).toContain('El CV y la carta están listos y revisados.');
        expect(botonPreparar()).toBeDefined();
      });

      it('abre el diálogo con la candidatura y si se puede analizar', async () => {
        await crear({ estado: 'Detectada', empresa: 'Acme', puesto: 'Dev .NET' }, true);
        await conAgentes();

        botonPreparar()!.click();

        expect(abrirDialogo.mock.calls[0][1].data).toEqual({
          candidaturaId: 1,
          empresa: 'Acme',
          puesto: 'Dev .NET',
          puedeAnalizar: true,
          analizando: false,
        });
      });

      it('«Analizar encaje con Claude» del diálogo lanza el análisis y, al acabar, ofrece preparar', async () => {
        await crear({ estado: 'Detectada', encaje: 'SinValorar' }, true);
        await conAgentes();
        const cierre = conDialogo();

        botonPreparar()!.click();
        cierre.next('analizar');
        cierre.complete();
        http.expectOne('/api/agentes/analizar/1').flush(analisis());
        await pasan(MARGEN_PINTADO_MS);
        expect(tarjeta()).not.toBeNull();

        await seguimiento(5, analisis({ estado: 'Ok' }));
        http
          .expectOne('/api/candidaturas/1')
          .flush(crearDetalle({ id: 1, estado: 'Detectada', encaje: 'Medio' }));
        await pasan(MARGEN_PINTADO_MS);

        expect(avisos.exito).toHaveBeenCalledWith(
          'Encaje analizado. Ya puedes preparar el CV y la carta.',
          { texto: 'Preparar', alPulsar: expect.any(Function) },
        );
        abrirDialogo.mockClear();
        (avisos.exito.mock.calls.at(-1)![1] as AccionAviso).alPulsar();
        expect(abrirDialogo).toHaveBeenCalledTimes(1);
      });

      it('un análisis lanzado desde la ficha (no desde el diálogo) avisa solo del encaje', async () => {
        await crear({ estado: 'Detectada', encaje: 'SinValorar' }, true);
        await conAgentes();
        await lanzar();

        await seguimiento(5, analisis({ estado: 'Ok' }));
        http
          .expectOne('/api/candidaturas/1')
          .flush(crearDetalle({ id: 1, estado: 'Detectada', encaje: 'Medio' }));
        await pasan(MARGEN_PINTADO_MS);

        expect(avisos.exito).toHaveBeenCalledWith('Encaje actualizado: Sin valorar → Medio.');
      });

      it('al preparar, la preparación ocupa el sitio del botón y se lleva el foco', async () => {
        await crear({ estado: 'Detectada' }, true);
        await conAgentes();
        const cierre = conDialogo();
        botonPreparar()!.click();

        await prepararDesdeElDialogo(cierre);

        expect(botonPreparar()).toBeUndefined();
        expect(document.activeElement).toBe(bloque());
        expect(bloque()!.textContent).toContain('En cola: empezará cuando le toque.');
      });

      it('cuando queda Lista avisa con la empresa, recarga la ficha y el foco se queda en el panel sin pasar por el botón', async () => {
        await crear({ estado: 'Detectada', empresa: 'Acme' }, true);
        await conAgentes();
        const cierre = conDialogo();
        botonPreparar()!.click();
        await prepararDesdeElDialogo(cierre);
        const enfocados: Element[] = [];
        const apuntar = (e: FocusEvent) => enfocados.push(e.target as Element);
        document.addEventListener('focusin', apuntar);

        await queda({ estado: 'Lista' });
        expect(botonPreparar()).toBeUndefined();
        await preparada();

        expect(avisos.exito).toHaveBeenCalledWith(
          'El CV y la carta para Acme están listos y revisados sin fallos.',
        );
        expect(bloque()?.textContent).toContain('El CV y la carta están listos y revisados.');
        expect(document.activeElement).toBe(bloque());
        document.removeEventListener('focusin', apuntar);
        expect(enfocados.some((e) => e.textContent?.includes('Preparar CV y carta'))).toBe(false);
      });

      it('si queda Lista con algo que revisar a mano, avisa en tono neutro y largo', async () => {
        await crear({ estado: 'Detectada', empresa: 'Acme' }, true);
        await conAgentes();
        const cierre = conDialogo();
        botonPreparar()!.click();
        await prepararDesdeElDialogo(cierre, false);

        await queda({
          estado: 'Lista',
          revisarAMano: [{ documento: 'CV', tramo: 'p3.t1', texto: 'Pon «metodologías ágiles».' }],
        });
        await preparada();

        expect(avisos.neutroLargo).toHaveBeenCalledWith(
          'El CV y la carta para Acme están listos, pero tienes que revisar algo a mano antes de enviarlos.',
        );
        expect(avisos.exito).not.toHaveBeenCalled();
      });

      it('si queda Lista mientras se escribe una nota, el foco sigue en la nota', async () => {
        await crear({ estado: 'Detectada', empresa: 'Acme' }, true);
        await conAgentes();
        const cierre = conDialogo();
        botonPreparar()!.click();
        await prepararDesdeElDialogo(cierre, false);
        campoNota().focus();

        await queda({ estado: 'Lista', conCarta: false });
        await preparada();

        expect(avisos.exito).toHaveBeenCalledWith(
          'El CV para Acme está listo y revisado sin fallos.',
        );
        expect(document.activeElement).toBe(campoNota());
      });

      it('si se cancela un descarte y luego queda Lista, el foco sigue en la nota', async () => {
        await crear({ estado: 'Detectada', empresa: 'Acme' }, true);
        await conAgentes();
        boton('Descartar').click();
        await pasan(MARGEN_PINTADO_MS);
        http.expectNone('/api/candidaturas/1/estado');
        const cierre = conDialogo();
        botonPreparar()!.click();
        await prepararDesdeElDialogo(cierre);
        campoNota().focus();

        await queda({ estado: 'Lista' });
        await preparada();

        expect(document.activeElement).toBe(campoNota());
      });

      it('si la API rechaza «Marcar preparada» y luego queda Lista, el foco sigue en la nota', async () => {
        await crear({ estado: 'Detectada', empresa: 'Acme' }, true);
        await conAgentes();
        boton('Marcar preparada').click();
        http
          .expectOne('/api/candidaturas/1/estado')
          .flush({ detail: 'No.' }, { status: 409, statusText: 'Conflict' });
        // Con un 409 la ficha se vuelve a leer: sigue en Detectada
        http.expectOne('/api/candidaturas/1').flush(crearDetalle({ id: 1, empresa: 'Acme' }));
        await pasan(1000);
        const cierre = conDialogo();
        botonPreparar()!.click();
        await prepararDesdeElDialogo(cierre);
        campoNota().focus();

        await queda({ estado: 'Lista' });
        await preparada();

        expect(document.activeElement).toBe(campoNota());
      });

      it('si el diálogo se cierra sin más y el foco se ha perdido, vuelve al botón', async () => {
        await crear({ estado: 'Detectada' }, true);
        await conAgentes();
        const cierre = conDialogo();
        botonPreparar()!.click();
        (document.activeElement as HTMLElement | null)?.blur();

        cierre.next(undefined);
        cierre.complete();
        await pasan(MARGEN_PINTADO_MS);

        expect(document.activeElement).toBe(botonPreparar());
      });

      it('si no sale, lo dice y se queda a la vista con el foco', async () => {
        await crear({ estado: 'Detectada' }, true);
        await conAgentes();
        const cierre = conDialogo();
        botonPreparar()!.click();
        await prepararDesdeElDialogo(cierre);

        await queda({
          estado: 'Error',
          estadoAlFallar: 'Redactando',
          error: 'Claude no ha contestado',
        });

        expect(avisos.error).toHaveBeenCalledWith(
          'No ha salido al redactar. Claude no ha contestado.',
        );
        http.expectNone('/api/candidaturas/1');
        expect(bloque()?.textContent).toContain('Preparación del CV y la carta');
        expect(bloque()?.textContent).toContain('No ha salido al redactar.');
        expect(document.activeElement).toBe(bloque());
        expect(botonPreparar()).toBeDefined();
      });

      it('si solo falta copiar los documentos aprobados, avisa en tono neutro y sin prisa, y no ofrece gastar', async () => {
        await crear({ estado: 'Detectada' }, true);
        await conAgentes();
        const cierre = conDialogo();
        botonPreparar()!.click();
        await prepararDesdeElDialogo(cierre);

        await queda({ estado: 'Error', estadoAlFallar: 'Lista', veredicto: 'Lista' });

        expect(avisos.neutroLargo).toHaveBeenCalledWith(
          expect.stringContaining('Los documentos están aprobados'),
        );
        expect(avisos.error).not.toHaveBeenCalled();
        // El panel ofrece «Volver a copiarlos»: preparar otros o volver a analizar gastaría para nada
        expect(botonTexto('Volver a copiarlos')).toBeDefined();
        expect(botonPreparar()).toBeUndefined();
        expect(botonTexto('Volver a analizar el encaje')).toBeUndefined();
        expect(botonTexto('Analizar encaje con Claude')).toBeUndefined();
      });

      it('si se queda con fallos, avisa en tono neutro (no como error)', async () => {
        await crear({ estado: 'Detectada' }, true);
        await conAgentes();
        const cierre = conDialogo();
        botonPreparar()!.click();
        await prepararDesdeElDialogo(cierre);

        await queda({ estado: 'ConFallos', vuelta: 2, fallos: [] });

        expect(avisos.neutroLargo).toHaveBeenCalledWith(
          'Tras 2 correcciones, el revisor sigue viendo fallos. Puedes pedir que lo corrija otra vez o quedártela así.',
        );
        expect(avisos.error).not.toHaveBeenCalled();
      });

      it('si la API ya no la encuentra, el panel lo dice en vez de desaparecer y vuelve el botón', async () => {
        await crear({ estado: 'Detectada' }, true);
        await conAgentes();
        const cierre = conDialogo();
        botonPreparar()!.click();
        await prepararDesdeElDialogo(cierre);

        await pasan(INTERVALO_SEGUIMIENTO_MS);
        http
          .expectOne('/api/preparaciones/7')
          .flush({ detail: 'No.' }, { status: 404, statusText: 'Not Found' });
        await pasan(MARGEN_PINTADO_MS);

        expect(bloque()?.textContent).toContain(TEXTO_PERDIDA_PREPARACION);
        expect(bloque()?.getAttribute('data-estado')).toBe('Perdida');
        expect(botonPreparar()).toBeDefined();
      });

      it('cancelada desde otra pestaña: si el foco se había perdido, pasa al botón de preparar', async () => {
        await crear({ estado: 'Detectada' }, true);
        await conAgentes(null, 1, [preparacion({ estado: 'Redactando' })]);
        (document.activeElement as HTMLElement | null)?.blur();

        await queda({ estado: 'Cancelada' });

        expect(bloque()).toBeNull();
        expect(document.activeElement).toBe(botonPreparar());
      });

      it('cancelada desde otra pestaña mientras se escribe una nota: el foco sigue en la nota', async () => {
        await crear({ estado: 'Detectada' }, true);
        await conAgentes(null, 1, [preparacion({ estado: 'Redactando' })]);
        campoNota().focus();

        await queda({ estado: 'Cancelada' });

        expect(document.activeElement).toBe(campoNota());
      });

      it('al cancelarla desde el panel, el panel se va y el foco pasa al botón de preparar', async () => {
        await crear({ estado: 'Detectada' }, true);
        await conAgentes(null, 1, [preparacion({ estado: 'Redactando' })]);
        const confirmacion = new Subject<boolean>();
        abrirDialogo.mockReturnValue({ afterClosed: () => confirmacion });
        // «Cancelar» de la ficha está protegido del doble toque
        await pasan(PAUSA_CANCELAR_MS);
        const cancelar = bloque()!.querySelector<HTMLButtonElement>('button')!;
        cancelar.focus();

        cancelar.click();
        confirmacion.next(true);
        confirmacion.complete();
        http
          .expectOne('/api/preparaciones/7/cancelar')
          .flush(preparacion({ estado: 'Cancelada', fechaEstado: '2026-12-01T10:05:00Z' }));
        await pasan(MARGEN_PINTADO_MS);

        expect(bloque()).toBeNull();
        expect(document.activeElement).toBe(botonPreparar());
        expect(avisos.exito).toHaveBeenCalledWith('Preparación cancelada.');
        expect(avisos.error).not.toHaveBeenCalled();
      });

      it('si «Volver a revisar» no sale, lo dice en el aviso y en el panel, y no vuelve a leer la ficha', async () => {
        await crear({ estado: 'Detectada', empresa: 'Acme' }, true);
        await conAgentes(null, 1, [preparacion({ estado: 'Revisando', revisandoOtraVez: true })]);

        await queda({ estado: 'Lista', avisoRevision: 'Claude no ha contestado a tiempo' });

        expect(avisos.neutroLargo).toHaveBeenCalledWith(
          'No salió la nueva revisión del CV y la carta para Acme: Claude no ha contestado a tiempo.',
        );
        expect(avisos.exito).not.toHaveBeenCalled();
        http.expectNone('/api/candidaturas/1');
        expect(bloque()?.textContent).toContain(
          'La nueva revisión no salió: Claude no ha contestado a tiempo.',
        );
      });

      it('si se cancela «Volver a revisar», un solo aviso corto y sin recuadro en el panel', async () => {
        await crear({ estado: 'Detectada', empresa: 'Acme' }, true);
        await conAgentes(null, 1, [preparacion({ estado: 'Revisando', revisandoOtraVez: true })]);

        await queda({ estado: 'Lista', revisionCancelada: true });

        expect(avisos.exito).toHaveBeenCalledExactlyOnceWith(
          'Revisión cancelada. El CV y la carta siguen como estaban.',
        );
        expect(avisos.neutroLargo).not.toHaveBeenCalled();
        http.expectNone('/api/candidaturas/1');
        expect(bloque()?.querySelector('.panel-preparacion__aviso-revision')).toBeNull();
      });

      it('si «Volver a revisar» sale sin fallos, lo dice y vuelve a leer la ficha', async () => {
        await crear({ estado: 'Detectada', empresa: 'Acme' }, true);
        await conAgentes(null, 1, [preparacion({ estado: 'Revisando', revisandoOtraVez: true })]);

        await queda({ estado: 'Lista', veredicto: 'Lista' });
        await preparada();

        expect(avisos.exito).toHaveBeenCalledExactlyOnceWith(
          'Revisados otra vez: el CV y la carta para Acme están sin fallos.',
        );
      });
    });

    describe('enviar por correo', () => {
      const lista = () =>
        crearPreparacion({ id: 7, candidaturaId: 1, estado: 'Lista', veredicto: 'Lista' });
      const panel = () => elemento().querySelector<HTMLElement>('app-panel-envio');
      const botonPanel = (texto: string) =>
        [...(panel()?.querySelectorAll('button') ?? [])].find((b) =>
          b.textContent?.includes(texto),
        );
      const siguientePaso = () =>
        elemento().querySelector('.panel-preparacion__siguiente')?.textContent ?? null;

      async function entrar(
        estado: EstadoCandidatura,
        preparaciones: Preparacion[],
        envios: Envio[] = [],
      ) {
        await crear({ estado, empresa: 'Acme', puesto: 'Dev .NET' }, true);
        await conAgentes(null, 1, preparaciones);
        http.expectOne('/api/candidaturas/1/envios').flush(envios);
        await pasan(MARGEN_PINTADO_MS);
      }

      /** Como lo deja el diálogo (o una relectura) en el servicio */
      async function llega(envio: Envio): Promise<void> {
        TestBed.inject(EnviosService).obtener(envio.id).subscribe();
        http.expectOne(`/api/envios/${envio.id}`).flush(envio);
        await pasan(MARGEN_PINTADO_MS);
      }

      it('en Preparada con la preparación Lista ofrece el correo como única acción lima', async () => {
        await entrar('Preparada', [lista()]);

        expect(botonPanel('Revisar y enviar por correo')).toBeDefined();
        expect(destacados()).toEqual(['Revisar y enviar por correo']);
        const marcar = boton('Ya la envié por mi cuenta');
        expect(marcar.hasAttribute('mat-stroked-button')).toBe(true);
        expect(siguientePaso()).toContain('envíala con «Revisar y enviar por correo», arriba');
      });

      it('con un portal previsto, el siguiente paso dice que la envíe por el portal', async () => {
        await entrar('Preparada', [lista()]);

        http.expectOne('/api/candidaturas/1/envios/canales').flush({
          canalPrevisto: 'InfoJobs',
          canalSugerido: 'InfoJobs',
          permitidos: ['Correo', 'InfoJobs'],
        });
        await pasan(MARGEN_PINTADO_MS);

        expect(siguientePaso()).toContain('envíala con «Enviar por el portal», arriba');
      });

      it('sin la preparación Lista no sale y «Marcar enviada» sigue siendo el paso siguiente', async () => {
        await entrar('Preparada', []);
        expect(botonPanel('Revisar y enviar por correo')).toBeUndefined();
        expect(destacados()).toEqual(['Marcar enviada']);
      });

      /** El texto que describe «Marcar enviada» (su aria-describedby) */
      function motivoMarcar(marcar: HTMLButtonElement): string | undefined {
        const id = marcar.getAttribute('aria-describedby');
        return id ? elemento().querySelector(`#${id}`)?.textContent?.trim() : undefined;
      }

      it('con un borrador, «Marcar enviada» se desactiva y pide enviarlo o descartarlo', async () => {
        await entrar('Preparada', [lista()], [crearEnvio({ candidaturaId: 1 })]);

        const marcar = boton('Marcar enviada');
        expect(marcar.getAttribute('aria-disabled')).toBe('true');
        expect(motivoMarcar(marcar)).toBe(
          'Hay un correo sin enviar para esta candidatura: ábrelo en la ficha y envíalo o descártalo.',
        );
      });

      it('desde el móvil también se desactiva con un correo a medias', async () => {
        vi.useRealTimers();
        await crear({ estado: 'Preparada' }, true);
        http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ desdeElPc: false }));
        await fixture.whenStable();
        http.expectOne('/api/candidaturas/1/envios').flush([
          {
            ...crearEnvio({ candidaturaId: 1, estado: 'SinConfirmar' }),
            puedeMarcarEnviada: false,
          },
        ]);
        await fixture.whenStable();

        const marcar = boton('Marcar enviada');
        expect(marcar.getAttribute('aria-disabled')).toBe('true');
        expect(motivoMarcar(marcar)).toBe(
          'Antes, di en la ficha de la candidatura si el correo salió o no.',
        );
        expect(elemento().querySelector('app-panel-envio')?.querySelectorAll('button').length).toBe(
          0,
        );
      });

      it('con un correo sin confirmar, «Marcar enviada» se desactiva y dice por qué', async () => {
        const sinConfirmar = crearEnvio({ candidaturaId: 1, estado: 'SinConfirmar' });
        await entrar('Preparada', [lista()], [sinConfirmar]);

        const marcar = boton('Marcar enviada');
        expect(marcar.getAttribute('aria-disabled')).toBe('true');
        expect(marcar.hasAttribute('mat-stroked-button')).toBe(true);
        const motivo = elemento().querySelector(`#${marcar.getAttribute('aria-describedby')}`);
        expect(motivo?.textContent).toContain(
          'Antes, di en la ficha de la candidatura si el correo salió o no.',
        );
        marcar.click();
        await pasan(MARGEN_PINTADO_MS);
        expect(abrirDialogo).not.toHaveBeenCalled();
        http.expectNone('/api/candidaturas/1/estado');
        expect(siguientePaso()).toBeNull();
      });

      it('cuando el correo sale desde el diálogo vuelve a leer la ficha, sin repetir el aviso', async () => {
        await entrar('Preparada', [lista()]);
        botonPanel('Revisar y enviar por correo')!.click();
        expect(abrirDialogo.mock.calls[0][1].data).toEqual({
          candidaturaId: 1,
          empresa: 'Acme',
          puesto: 'Dev .NET',
          envioId: undefined,
        });
        await llega(crearEnvio({ candidaturaId: 1 }));
        await llega(crearEnvio({ candidaturaId: 1, estado: 'Enviada' }));

        http
          .expectOne('/api/candidaturas/1')
          .flush(crearDetalle({ id: 1, estado: 'Enviada', fechaEnvio: '2026-11-23T10:02:00Z' }));
        await pasan(MARGEN_PINTADO_MS);

        expect(estadoActual().textContent).toContain('Enviada');
        expect(avisos.exito).not.toHaveBeenCalled();
        expect(avisos.deshacible).not.toHaveBeenCalled();
        expect(siguientePaso()).toBeNull();
      });

      it('«Sí, salió» vuelve a leer la ficha', async () => {
        await entrar(
          'Preparada',
          [lista()],
          [crearEnvio({ candidaturaId: 1, estado: 'SinConfirmar' })],
        );
        abrirDialogo.mockReturnValue({ afterClosed: () => of(true) });
        botonPanel('Sí, salió')!.click();
        http
          .expectOne('/api/envios/5/ya-enviada')
          .flush(crearEnvio({ candidaturaId: 1, estado: 'Enviada' }));
        await pasan(MARGEN_PINTADO_MS);

        http.expectOne('/api/candidaturas/1').flush(crearDetalle({ id: 1, estado: 'Enviada' }));
        await pasan(MARGEN_PINTADO_MS);
        expect(estadoActual().textContent).toContain('Enviada');
      });

      describe('«Ya lo he corregido»', () => {
        const conAvisos = () =>
          crearPreparacion({
            id: 7,
            candidaturaId: 1,
            estado: 'Lista',
            veredicto: 'Lista',
            documentos: [crearDocumento({ candidaturaId: 1, fechaAlta: '2026-12-01T10:05:00Z' })],
            revisarAMano: [{ documento: 'CV', tramo: null, texto: 'La fecha.' }],
          });

        it('al salir bien avisa y vuelve a leer la ficha y el correo', async () => {
          await entrar('Preparada', [conAvisos()]);
          boton('Ya lo he corregido (el CV)').click();
          http
            .expectOne('/api/preparaciones/7/documentos/cv/corregido')
            .flush({ ...conAvisos(), revisarAMano: [] });
          await pasan(MARGEN_PINTADO_MS);

          expect(avisos.exito).toHaveBeenCalledWith(TEXTO_DOCUMENTO_CORREGIDO);
          http.expectOne('/api/candidaturas/1').flush(crearDetalle({ id: 1, estado: 'Preparada' }));
          http.expectOne('/api/candidaturas/1/envios').flush([]);
          await pasan(MARGEN_PINTADO_MS);
        });

        it('con un 409 YaEnviada no avisa de nada bueno y vuelve a leer la ficha y el correo', async () => {
          await entrar('Preparada', [conAvisos()]);
          boton('Ya lo he corregido (el CV)').click();
          http
            .expectOne('/api/preparaciones/7/documentos/cv/corregido')
            .flush({ codigo: 'YaEnviada' }, { status: 409, statusText: 'Conflict' });
          await pasan(MARGEN_PINTADO_MS);

          expect(avisos.exito).not.toHaveBeenCalled();
          http.expectOne('/api/preparaciones/7').flush(conAvisos());
          http.expectOne('/api/candidaturas/1').flush(crearDetalle({ id: 1, estado: 'Enviada' }));
          http.expectOne('/api/candidaturas/1/envios').flush([]);
          await pasan(MARGEN_PINTADO_MS);
          expect(estadoActual().textContent).toContain('Enviada');
        });
      });
    });
  });

  describe('en la demo', () => {
    const botones = () =>
      [...elemento().querySelectorAll('button')].map((b) => b.textContent?.trim() ?? '');

    it('enseña la preparación y el veredicto del revisor, sin preparar, reintentar ni usarla igualmente', async () => {
      await crear({ estado: 'Detectada', encaje: 'Alto' }, true);
      http
        .expectOne('/api/sistema/info')
        .flush(crearSistemaInfo({ modo: 'Demo', verPreparaciones: true }));
      await fixture.whenStable();
      preparacionesDe(1, [crearPreparacion({ id: 7, candidaturaId: 1, estado: 'ConFallos' })]);
      await fixture.whenStable();

      expect(elemento().querySelector('app-panel-preparacion')).not.toBeNull();
      expect(elemento().querySelector('app-panel-preparacion')?.textContent).toContain(
        'Con fallos',
      );
      const textos = botones();
      for (const accion of ['Preparar CV y carta', 'Reintentar', 'Usar igualmente', 'Analizar']) {
        expect(textos.some((t) => t.includes(accion))).toBe(false);
      }
      http.expectNone('/api/agentes/estado');
    });
  });
});
