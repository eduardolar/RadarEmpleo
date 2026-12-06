import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { provideRouter } from '@angular/router';
import { of, Subject } from 'rxjs';
import { CandidaturaDetalle } from '../../../candidaturas/interfaces/candidatura.interface';
import { crearDetalle } from '../../../candidaturas/utils/candidatura-de-prueba';
import { SistemaService } from '../../../core/services/sistema.service';
import { ModoEjecucion } from '../../../core/interfaces/sistema-info.interface';
import { crearSistemaInfo } from '../../../core/utils/sistema-de-prueba';
import { AvisosService } from '../../../shared/services/avisos.service';
import { CanalesEnvio, Envio } from '../../interfaces/envio.interface';
import { EnviosService } from '../../services/envios.service';
import { crearEnvio } from '../../utils/envio-de-prueba';
import {
  TEXTO_DEMO_PORTAL,
  TEXTO_SOLO_PC,
  TEXTO_SOLO_PC_PORTAL,
  TEXTO_YA_NO_EXISTE,
} from '../../utils/textos-envio';
import {
  INTERVALO_ENVIANDO_MS,
  MAXIMO_ENVIANDO_MS,
  PanelEnvio,
  ERROR_NO_SALIO_API,
  TEXTO_DEMO_ENVIO,
  TEXTO_NO_SALIO,
  TEXTO_NO_SALIO_CONFIRMADO,
  TEXTO_PANEL_SIN_CONFIRMAR,
  TEXTO_SIN_CONFIRMAR_MOVIL,
  TEXTO_SIN_REINTENTAR,
  TEXTO_SIN_RESPUESTA,
  TEXTO_SOLO_PC_NUEVO,
} from './panel-envio';

const URL_LISTA = '/api/candidaturas/12/envios';
const URL_CANALES = '/api/candidaturas/12/envios/canales';
const SOLO_CORREO: CanalesEnvio = {
  canalPrevisto: 'Correo',
  canalSugerido: 'Correo',
  permitidos: ['Correo'],
};

/** Lo que el servidor manda desde el móvil: los cuatro `puede…` a false */
function soloLectura(envio: Envio): Envio {
  return {
    ...envio,
    puedeEditar: false,
    puedeConfirmar: false,
    puedeCancelar: false,
    puedeMarcarEnviada: false,
  };
}

interface Opciones {
  candidatura?: Partial<CandidaturaDetalle>;
  preparacionLista?: boolean;
  conCarta?: boolean;
  desdeElPc?: boolean;
  modo?: ModoEjecucion;
  /** Con reloj simulado (no vale whenStable) */
  reloj?: boolean;
  /** Lo que contesta la API de canales si se le pregunta (por defecto, solo el correo) */
  canales?: CanalesEnvio;
}

describe('PanelEnvio', () => {
  let fixture: ComponentFixture<PanelEnvio>;
  let http: HttpTestingController;
  let abrirDialogo: ReturnType<typeof vi.fn>;
  let avisos: Record<'exito' | 'error', ReturnType<typeof vi.fn>>;
  let enviadas: Envio[];
  let reloj = false;

  async function estable(): Promise<void> {
    if (reloj) {
      fixture.detectChanges();
      await vi.advanceTimersByTimeAsync(0);
    } else {
      await fixture.whenStable();
    }
  }

  /** Por defecto, una candidatura Preparada con la preparación Lista, desde el PC */
  async function crear(envios: Envio[], opciones: Opciones = {}): Promise<void> {
    reloj = opciones.reloj ?? false;
    if (reloj) {
      vi.useFakeTimers();
    }
    abrirDialogo = vi.fn(() => ({ afterClosed: () => of(true) }));
    avisos = { exito: vi.fn(), error: vi.fn() };
    TestBed.configureTestingModule({
      imports: [PanelEnvio],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: MatDialog, useValue: { open: abrirDialogo } },
        { provide: AvisosService, useValue: avisos },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(SistemaService).cargarInfo();
    http
      .expectOne('/api/sistema/info')
      .flush(
        crearSistemaInfo({ desdeElPc: opciones.desdeElPc ?? true, modo: opciones.modo ?? 'Local' }),
      );
    enviadas = [];
    fixture = TestBed.createComponent(PanelEnvio);
    fixture.componentRef.setInput(
      'candidatura',
      crearDetalle({ id: 12, estado: 'Preparada', empresa: 'Acme', ...opciones.candidatura }),
    );
    fixture.componentRef.setInput('preparacionLista', opciones.preparacionLista ?? true);
    fixture.componentRef.setInput('conCarta', opciones.conCarta ?? true);
    fixture.componentInstance.enviada.subscribe((envio) => enviadas.push(envio));
    document.body.appendChild(fixture.nativeElement as HTMLElement);
    await estable();
    http.expectOne(URL_LISTA).flush(envios);
    await estable();
    // Antes de leer la lista se pregunta y, si ya hay un envío, se cancela
    http
      .match(URL_CANALES)
      .filter((peticion) => !peticion.cancelled)
      .forEach((peticion) => peticion.flush(opciones.canales ?? SOLO_CORREO));
    await estable();
  }

  afterEach(() => {
    fixture?.destroy();
    document.body.replaceChildren();
    http.verify();
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  function elemento(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  function texto(): string {
    return elemento().textContent!.replace(/\s+/g, ' ');
  }

  function botones(): string[] {
    return [...elemento().querySelectorAll('button')].map((b) => b.textContent!.trim());
  }

  function boton(nombre: string): HTMLButtonElement {
    return [...elemento().querySelectorAll('button')].find(
      (b) => b.textContent?.trim() === nombre,
    )!;
  }

  function marco(): HTMLElement | null {
    return elemento().querySelector<HTMLElement>('[tabindex="-1"]');
  }

  /** Como lo deja el diálogo (o una relectura) en el servicio */
  async function llega(envio: Envio): Promise<void> {
    TestBed.inject(EnviosService).obtener(envio.id).subscribe();
    http.expectOne(`/api/envios/${envio.id}`).flush(envio);
    await estable();
  }

  function datosDialogo(llamada = 0) {
    return abrirDialogo.mock.calls[llamada][1].data;
  }

  describe('sin correo', () => {
    it('en Preparada con la preparación Lista ofrece «Revisar y enviar por correo» y abre el diálogo para escribirlo', async () => {
      await crear([]);

      expect(texto()).toContain('Tu CV y tu carta están listos.');
      expect(botones()).toEqual(['Revisar y enviar por correo']);
      boton('Revisar y enviar por correo').click();
      expect(datosDialogo()).toEqual({
        candidaturaId: 12,
        empresa: 'Acme',
        puesto: crearDetalle().puesto,
        envioId: undefined,
      });
    });

    it('sin carta dice solo que el CV está listo', async () => {
      await crear([], { conCarta: false });
      expect(texto()).toContain('Tu CV está listo.');
      expect(texto()).not.toContain('carta');
    });

    it('sin la preparación Lista no enseña nada ni ocupa sitio', async () => {
      await crear([], { preparacionLista: false });
      expect(marco()).toBeNull();
      expect(elemento().classList).toContain('hidden');
    });

    it('fuera de Preparada no enseña nada', async () => {
      await crear([], { candidatura: { estado: 'Detectada' } });
      expect(marco()).toBeNull();
    });

    it('uno descartado no se enseña: vuelve a ofrecer enviarlo', async () => {
      await crear([crearEnvio({ estado: 'Cancelada' })]);
      expect(botones()).toEqual(['Revisar y enviar por correo']);
      expect(texto()).not.toContain('Descartado');
    });

    it('al cerrar el diálogo, si el botón ya no está, el foco va al marco y no se queda en <body>', async () => {
      await crear([]);
      const cierre = new Subject<Envio | undefined>();
      abrirDialogo.mockReturnValueOnce({ afterClosed: () => cierre });
      boton('Revisar y enviar por correo').click();
      await llega(crearEnvio({ estado: 'Enviada' }));
      // Como el diálogo al cerrarse: devuelve el foco a un botón que ya no está
      (document.activeElement as HTMLElement | null)?.blur();
      document.body.focus();
      cierre.next(undefined);
      cierre.complete();
      await estable();

      expect(document.activeElement).toBe(marco());
    });
  });

  describe('sigue el envío', () => {
    it('avisa a la ficha cuando el mismo envío pasa a Enviada, sin aviso propio', async () => {
      await crear([crearEnvio()]);
      const enviado = crearEnvio({ estado: 'Enviada', fechaEnvio: '2026-12-04T10:05:00Z' });
      await llega(enviado);

      expect(enviadas).toEqual([enviado]);
      expect(avisos.exito).not.toHaveBeenCalled();
      await llega({ ...enviado });
      expect(enviadas).toHaveLength(1);
    });

    it('uno que ya estaba enviado al entrar no avisa', async () => {
      await crear([crearEnvio({ estado: 'Enviada' })], { candidatura: { estado: 'Enviada' } });
      expect(enviadas).toEqual([]);
    });

    it('destruido, ya no avisa', async () => {
      await crear([crearEnvio()]);
      fixture.destroy();
      TestBed.inject(EnviosService).obtener(5).subscribe();
      http.expectOne('/api/envios/5').flush(crearEnvio({ estado: 'Enviada' }));

      expect(enviadas).toEqual([]);
    });

    it('Enviando: lo relee cada 5 s y, al pasar a Enviada, avisa a la ficha', async () => {
      await crear([crearEnvio({ estado: 'Enviando' })], { reloj: true });
      expect(texto()).toContain('Enviando el correo a rrhh@acme.example…');
      expect(botones()).toEqual([]);

      await vi.advanceTimersByTimeAsync(INTERVALO_ENVIANDO_MS);
      http.expectOne('/api/envios/5').flush(crearEnvio({ estado: 'Enviando' }));
      await vi.advanceTimersByTimeAsync(INTERVALO_ENVIANDO_MS);
      const enviado = crearEnvio({ estado: 'Enviada' });
      http.expectOne('/api/envios/5').flush(enviado);
      await estable();

      expect(enviadas).toEqual([enviado]);
      await vi.advanceTimersByTimeAsync(INTERVALO_ENVIANDO_MS);
      http.expectNone('/api/envios/5');
    });

    it('Enviando: a los 2 minutos deja de releer, quita la barra y dice que Outlook no ha respondido', async () => {
      await crear([crearEnvio({ estado: 'Enviando' })], { reloj: true });
      expect(elemento().querySelector('mat-progress-bar')).not.toBeNull();
      const veces = MAXIMO_ENVIANDO_MS / INTERVALO_ENVIANDO_MS;
      for (let i = 0; i < veces; i++) {
        expect(texto()).not.toContain(TEXTO_SIN_RESPUESTA);
        await vi.advanceTimersByTimeAsync(INTERVALO_ENVIANDO_MS);
        http.expectOne('/api/envios/5').flush(crearEnvio({ estado: 'Enviando' }));
      }
      await estable();

      expect(elemento().querySelector('mat-progress-bar')).toBeNull();
      expect(texto()).toContain(TEXTO_SIN_RESPUESTA);
      await vi.advanceTimersByTimeAsync(INTERVALO_ENVIANDO_MS * 3);
      http.expectNone('/api/envios/5');
    });
  });

  it('borrador: dice que está guardado sin salir y «Abrir» lo abre por su id', async () => {
    await crear([crearEnvio()]);

    expect(texto()).toContain('Borrador sin enviar');
    expect(texto()).toContain(
      'El correo para rrhh@acme.example está guardado, pero aún no ha salido.',
    );
    expect(botones()).toEqual(['Abrir']);
    expect(boton('Abrir').getAttribute('aria-label')).toBe('Abrir el borrador del correo: Acme');
    boton('Abrir').click();
    expect(datosDialogo().envioId).toBe(5);
  });

  it('Enviada: «Enviado por correo a … el …» con asunto y adjuntos, sin botones ni «Deshacer»', async () => {
    await crear([crearEnvio({ estado: 'Enviada', fechaEnvio: '2026-12-04T10:05:00Z' })], {
      candidatura: { estado: 'Enviada' },
    });

    expect(texto()).toContain('Enviado por correo a rrhh@acme.example el 4 dic 2026, 11:05.');
    const datos = [...elemento().querySelectorAll('dd')].map((dd) =>
      dd.textContent!.replace(/\s+/g, ' ').trim(),
    );
    expect(datos[0]).toBe('Candidatura: Desarrollador .NET');
    expect(datos[1]).toContain('CV_Ejemplo_Persona_NET_Acme.pdf, Carta_Presentacion');
    expect(botones()).toEqual([]);
    expect(elemento().querySelector('.panel-envio__aviso')).toBeNull();
  });

  it('Enviada con un aviso de la API: lo enseña bajo el sello', async () => {
    const aviso = 'El correo salió, pero no se pudo anotar en la ficha.';
    await crear([crearEnvio({ estado: 'Enviada', error: aviso })]);

    expect(elemento().querySelector('.panel-envio__aviso')!.textContent).toContain(aviso);
  });

  describe('sin confirmar', () => {
    const sinConfirmar = () =>
      crearEnvio({ estado: 'SinConfirmar', error: 'Outlook no contestó a tiempo.' });

    it('explica qué hacer una sola vez y ofrece «Sí, salió» y «No salió»', async () => {
      await crear([sinConfirmar()]);

      expect(texto()).toContain(
        'Outlook no contestó a tiempo. No sabemos si el correo a rrhh@acme.example ha salido.',
      );
      expect(texto()).toContain(TEXTO_PANEL_SIN_CONFIRMAR);
      expect(texto().match(/No sabemos/g)).toHaveLength(1);
      expect(botones()).toEqual(['Sí, salió', 'No salió']);
    });

    it('«Sí, salió» pregunta antes y, con «Volver», no hace nada', async () => {
      await crear([sinConfirmar()]);
      abrirDialogo.mockReturnValueOnce({ afterClosed: () => of(false) });
      boton('Sí, salió').click();

      expect(datosDialogo()).toEqual(
        expect.objectContaining({
          titulo: '¿Está en Enviados de Outlook?',
          confirmar: 'Sí, está en Enviados',
          cancelar: 'Volver',
        }),
      );
      http.expectNone('/api/envios/5/ya-enviada');
    });

    it('«Sí, salió» confirmado: una sola petición aunque se pulse dos veces, y avisa a la ficha', async () => {
      await crear([sinConfirmar()]);
      boton('Sí, salió').focus();
      boton('Sí, salió').click();
      // Sin pintar entre medias: el mismo botón, como en un doble clic
      boton('Sí, salió').click();

      const peticion = http.expectOne({ method: 'POST', url: '/api/envios/5/ya-enviada' });
      expect(peticion.request.body).toEqual({});
      const final = crearEnvio({ estado: 'Enviada', fechaEnvio: '2026-12-04T10:05:00Z' });
      peticion.flush(final);
      await estable();

      expect(enviadas).toEqual([final]);
      // La frase del estado ya lo anuncia: sin otro aviso
      expect(avisos.exito).not.toHaveBeenCalled();
      expect(botones()).toEqual([]);
      expect(document.activeElement).toBe(marco());
    });

    it('«No salió» pregunta antes y, con «Volver», no hace nada', async () => {
      await crear([sinConfirmar()]);
      abrirDialogo.mockReturnValueOnce({ afterClosed: () => of(false) });
      boton('No salió').click();

      expect(datosDialogo()).toEqual(
        expect.objectContaining({
          titulo: '¿Lo has buscado en Enviados y no está?',
          confirmar: 'No está en Enviados',
          cancelar: 'Volver',
        }),
      );
      http.expectNone('/api/envios/5/no-salio');
    });

    it('«No salió» confirmado lo deja en Fallido, con el motivo y «Volver a intentarlo»', async () => {
      await crear([sinConfirmar()]);
      boton('No salió').click();
      const peticion = http.expectOne({ method: 'POST', url: '/api/envios/5/no-salio' });
      expect(peticion.request.body).toEqual({});
      peticion.flush(crearEnvio({ estado: 'Fallido', error: 'Dijiste que no salió.' }));
      await estable();

      expect(avisos.exito).toHaveBeenCalledWith(TEXTO_NO_SALIO);
      expect(enviadas).toEqual([]);
      expect(texto()).toContain('No ha salido: Dijiste que no salió.');
      expect(botones()).toEqual(['Volver a intentarlo']);
      boton('Volver a intentarlo').click();
      expect(datosDialogo(1).envioId).toBeUndefined();
    });

    it('si mientras pregunta cambia el envío, lo dice y no pide nada', async () => {
      await crear([sinConfirmar()]);
      const respuesta = new Subject<boolean>();
      abrirDialogo.mockReturnValueOnce({ afterClosed: () => respuesta });
      boton('Sí, salió').click();
      // Otro envío de la candidatura, también sin confirmar (otra pestaña)
      await llega(crearEnvio({ id: 6, estado: 'SinConfirmar' }));
      respuesta.next(true);
      await estable();

      http.expectNone('/api/envios/6/ya-enviada');
      expect(elemento().querySelector('[role="alert"]')!.textContent).toContain(
        'Solo se puede decir si salió de un correo que está sin confirmar.',
      );
    });

    it('un 409 sale en el panel y se borra cuando cambia el estado; un 404, en un aviso', async () => {
      await crear([sinConfirmar()]);
      boton('Sí, salió').click();
      http
        .expectOne('/api/envios/5/ya-enviada')
        .flush(
          { detail: 'Mensaje de la API.', codigo: 'EnvioNoConfirmable' },
          { status: 409, statusText: 'Conflict' },
        );
      await estable();
      expect(elemento().querySelector('[role="alert"]')!.textContent).toContain(
        'Solo se puede decir si salió',
      );
      // El servicio lo relee tras el 409: sigue igual
      http.expectOne('/api/envios/5').flush(sinConfirmar());
      await estable();
      expect(elemento().querySelector('[role="alert"]')).not.toBeNull();

      await llega(crearEnvio({ estado: 'Fallido' }));
      expect(elemento().querySelector('[role="alert"]')).toBeNull();

      await llega(sinConfirmar());
      boton('No salió').click();
      http
        .expectOne('/api/envios/5/no-salio')
        .flush({ detail: 'No existe.' }, { status: 404, statusText: 'Not Found' });
      await estable();
      expect(avisos.error).toHaveBeenCalledWith(TEXTO_YA_NO_EXISTE);
      // Sin envío, se vuelve a ofrecer y se pregunta por qué canales
      http.expectOne(URL_CANALES).flush(SOLO_CORREO);
    });
  });

  it('rechazado (borrador con error): el motivo como un fallido y «Revisar y volver a enviar», que lo abre', async () => {
    await crear([crearEnvio({ error: 'Outlook rechazó el correo: dirección no válida.' })]);

    expect(texto()).toContain('No salió');
    expect(texto()).toContain('No ha salido: Outlook rechazó el correo: dirección no válida.');
    expect(botones()).toEqual(['Revisar y volver a enviar']);
    boton('Revisar y volver a enviar').click();
    expect(datosDialogo().envioId).toBe(5);
  });

  it('Fallido por «No salió»: lo dice sin repetirse; con otro motivo, «No ha salido: …»', async () => {
    await crear([crearEnvio({ estado: 'Fallido', error: ERROR_NO_SALIO_API })]);
    expect(texto()).toContain(TEXTO_NO_SALIO_CONFIRMADO);
    expect(texto()).not.toContain('No ha salido');

    await llega(crearEnvio({ estado: 'Fallido', error: 'Outlook cortó la conexión.' }));
    expect(texto()).toContain('No ha salido: Outlook cortó la conexión.');
  });

  it('Fallido sin poder volver a enviarlo: dice por qué', async () => {
    await crear([crearEnvio({ estado: 'Fallido', error: null })], {
      candidatura: { estado: 'Enviada' },
    });

    expect(texto()).toContain('No ha salido.');
    expect(texto()).toContain(TEXTO_SIN_REINTENTAR);
    expect(botones()).toEqual([]);
  });

  describe('desde el móvil', () => {
    const movil = { desdeElPc: false } satisfies Opciones;

    it('en Preparada sin correo (sin saber de la preparación) explica que se envía desde el ordenador', async () => {
      await crear([], { ...movil, preparacionLista: false });

      expect(botones()).toEqual([]);
      expect(texto()).toContain(TEXTO_SOLO_PC_NUEVO);
    });

    it('un borrador se ve, sin «Abrir»', async () => {
      await crear([soloLectura(crearEnvio())], movil);

      expect(texto()).toContain('Borrador sin enviar');
      expect(botones()).toEqual([]);
      expect(texto()).toContain(TEXTO_SOLO_PC);
    });

    it('sin confirmar se ve, sin botones, y propone mirar ya en Enviados', async () => {
      await crear([soloLectura(crearEnvio({ estado: 'SinConfirmar' }))], movil);

      expect(texto()).toContain('Sin confirmar');
      expect(botones()).toEqual([]);
      expect(texto()).toContain(TEXTO_SIN_CONFIRMAR_MOVIL);
      expect(texto()).toContain(TEXTO_SOLO_PC);
      expect(texto()).not.toContain(TEXTO_PANEL_SIN_CONFIRMAR);
    });

    it('enviado se ve igual que en el PC', async () => {
      await crear([soloLectura(crearEnvio({ estado: 'Enviada' }))], {
        ...movil,
        candidatura: { estado: 'Enviada' },
      });

      expect(texto()).toContain('Enviado por correo a rrhh@acme.example');
      expect(texto()).not.toContain(TEXTO_SOLO_PC);
    });

    it.each([
      ['un borrador que Outlook no aceptó', crearEnvio({ error: 'Outlook no lo aceptó' })],
      ['uno que necesita tu ayuda', crearEnvio({ estado: 'NecesitaTuAyuda', canal: 'LinkedIn' })],
    ])('%s se ve sin ningún botón', async (_, envio) => {
      await crear([soloLectura(envio)], movil);

      expect(botones()).toEqual([]);
    });
  });

  describe('en la demo', () => {
    const demo = { modo: 'Demo' } satisfies Opciones;

    it('sin correo no enseña nada: no se ofrece escribirlo', async () => {
      await crear([], demo);

      expect(elemento().querySelector('.panel-envio')).toBeNull();
      expect(botones()).toEqual([]);
    });

    it('un borrador se ve sin botones aunque la API diga que se puede editar', async () => {
      await crear([crearEnvio()], demo);

      expect(texto()).toContain('Borrador sin enviar');
      expect(botones()).toEqual([]);
      expect(texto()).toContain(TEXTO_DEMO_ENVIO);
      expect(texto()).not.toContain(TEXTO_SOLO_PC);
    });

    it('sin confirmar se ve sin «Sí, salió» ni «No salió»', async () => {
      await crear([crearEnvio({ estado: 'SinConfirmar', puedeMarcarEnviada: true })], demo);

      expect(texto()).toContain('Sin confirmar');
      expect(botones()).toEqual([]);
      expect(texto()).not.toContain(TEXTO_PANEL_SIN_CONFIRMAR);
    });

    it('enviado se ve igual que en Local', async () => {
      await crear([crearEnvio({ estado: 'Enviada' })], {
        ...demo,
        candidatura: { estado: 'Enviada' },
      });

      expect(texto()).toContain('Enviado por correo a rrhh@acme.example');
      expect(botones()).toEqual([]);
    });
  });

  describe('por un portal', () => {
    const LINKEDIN: CanalesEnvio = {
      canalPrevisto: 'LinkedIn',
      canalSugerido: 'LinkedIn',
      permitidos: ['Correo', 'LinkedIn'],
    };
    const portal = (cambios: Partial<Envio> = {}) =>
      crearEnvio({ canal: 'LinkedIn', estado: 'LoTerminasTu', para: '', asunto: '', ...cambios });
    const HOJA = {
      envioId: 5,
      canal: 'LinkedIn',
      enlace: 'https://www.linkedin.example/jobs/view/123',
      adjuntos: [],
      textoCarta: null,
      respuestasHabituales: [],
      avisos: [],
      hashResumen: 'a'.repeat(64),
      puedeDecirQueLaEnviaste: true,
    };

    function relleno(): string[] {
      return [...elemento().querySelectorAll('button.mat-mdc-unelevated-button')].map((b) =>
        b.textContent!.trim(),
      );
    }

    it('previsto en la preparación: «Enviar por el portal» va primero y relleno, y abre la hoja', async () => {
      await crear([], { canales: LINKEDIN });
      expect(botones()).toEqual(['Enviar por el portal', 'Revisar y enviar por correo']);
      expect(relleno()).toEqual(['Enviar por el portal']);
      expect(texto()).toContain(
        'Puedes solicitarla tú en LinkedIn, con todo a mano, o enviarla por correo.',
      );

      boton('Enviar por el portal').focus();
      boton('Enviar por el portal').click();
      const peticion = http.expectOne(URL_LISTA);
      expect(peticion.request.body).toEqual({ canal: 'LinkedIn' });
      peticion.flush(portal());
      await estable();
      http.expectOne('/api/envios/5/hoja').flush(HOJA);
      await estable();

      expect(elemento().querySelector('app-hoja-solicitud')).not.toBeNull();
      expect(texto()).toContain('Solicítala en LinkedIn con lo que tienes aquí.');
      expect(elemento().querySelector('h3')!.textContent).toBe('Solicitud por LinkedIn');
      // El botón pulsado ya no está: el foco no cae en <body>
      expect(document.activeElement).toBe(marco());
    });

    it('solo sugerido por el enlace: el correo sigue siendo el relleno y el portal va detrás', async () => {
      await crear([], { canales: { ...LINKEDIN, canalPrevisto: 'Correo' } });
      expect(botones()).toEqual(['Revisar y enviar por correo', 'Enviar por el portal']);
      expect(relleno()).toEqual(['Revisar y enviar por correo']);
    });

    it('con la oferta cerrada lo dice, ofrece enviarla igualmente y abrir la oferta para comprobarlo', async () => {
      await crear([], {
        canales: LINKEDIN,
        candidatura: { enlace: 'https://www.linkedin.example/jobs/view/123' },
      });
      boton('Enviar por el portal').click();
      http
        .expectOne(URL_LISTA)
        .flush({ codigo: 'OfertaCerrada' }, { status: 409, statusText: 'Conflict' });
      await estable();
      expect(elemento().querySelector('[role="alert"]')!.textContent).toContain(
        'Si sigue abierta, pulsa «Enviar por el portal igualmente».',
      );
      expect(botones()).toEqual(['Enviar por el portal igualmente', 'Revisar y enviar por correo']);
      const comprobar = elemento().querySelector<HTMLAnchorElement>('.panel-envio__comprobar')!;
      expect(comprobar.textContent).toContain('Abrir la oferta para comprobarlo');
      expect([comprobar.getAttribute('href'), comprobar.target, comprobar.rel]).toEqual([
        'https://www.linkedin.example/jobs/view/123',
        '_blank',
        'noopener noreferrer',
      ]);

      boton('Enviar por el portal igualmente').click();
      const peticion = http.expectOne(URL_LISTA);
      expect(peticion.request.body).toEqual({ canal: 'LinkedIn', usarIgualmente: true });
      peticion.flush(portal());
      await estable();
      http.expectOne('/api/envios/5/hoja').flush(HOJA);
      await estable();
      expect(elemento().querySelector('.panel-envio__comprobar')).toBeNull();
    });

    it('desde el móvil la hoja se ve sin acciones y dice que se hace en el PC', async () => {
      await crear([portal({ puedeCancelar: false, puedeDecirQueLaEnviaste: false })], {
        desdeElPc: false,
      });
      http.expectOne('/api/envios/5/hoja').flush({ ...HOJA, puedeDecirQueLaEnviaste: false });
      await estable();
      // Sin acciones, la hoja lee las últimas respuestas a las preguntas: aquí, ninguna
      http
        .expectOne('/api/envios/5/preguntas/ultima')
        .flush(null, { status: 204, statusText: 'No Content' });
      await estable();

      expect(texto()).toContain(TEXTO_SOLO_PC_PORTAL);
      expect(boton('Ya la he enviado')).toBeUndefined();
      expect(boton('Descartar')).toBeUndefined();
    });

    it('desde el móvil, sin acciones aunque la API diga que se puede', async () => {
      await crear([portal()], { desdeElPc: false });
      http.expectOne('/api/envios/5/hoja').flush(HOJA);
      await estable();
      // Sin acciones, la hoja lee las últimas respuestas a las preguntas: aquí, ninguna
      http
        .expectOne('/api/envios/5/preguntas/ultima')
        .flush(null, { status: 204, statusText: 'No Content' });
      await estable();

      expect(texto()).toContain(TEXTO_SOLO_PC_PORTAL);
      expect(boton('Ya la he enviado')).toBeUndefined();
      expect(boton('Descartar')).toBeUndefined();
    });

    it('en la demo, igual: sin acciones aunque la API diga que se puede', async () => {
      await crear([portal()], { modo: 'Demo' });
      http.expectOne('/api/envios/5/hoja').flush(HOJA);
      await estable();
      // Sin acciones, la hoja lee las últimas respuestas a las preguntas: aquí, ninguna
      http
        .expectOne('/api/envios/5/preguntas/ultima')
        .flush(null, { status: 204, statusText: 'No Content' });
      await estable();

      expect(texto()).toContain(TEXTO_DEMO_PORTAL);
      expect(boton('Ya la he enviado')).toBeUndefined();
    });

    it('enviada: dice por dónde y cuándo, con lo que pegó del portal', async () => {
      await crear(
        [
          portal({
            estado: 'Enviada',
            fechaEnvio: '2026-12-04T10:05:00Z',
            textoConfirmacion: 'Solicitud enviada a Acme',
          }),
        ],
        { candidatura: { estado: 'Enviada' } },
      );

      expect(texto()).toContain('Enviada por LinkedIn el');
      expect(texto()).toContain('Confirmación: Solicitud enviada a Acme');
      expect(elemento().querySelector('.insignia-texto')!.textContent).toBe('Enviada');
    });
  });
});
