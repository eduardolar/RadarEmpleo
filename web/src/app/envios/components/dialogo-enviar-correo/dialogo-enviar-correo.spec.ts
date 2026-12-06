import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialog, MatDialogRef } from '@angular/material/dialog';
import { provideRouter, Router } from '@angular/router';
import { of, Subject } from 'rxjs';
import { crearConectado, crearEstadoCorreo } from '../../../correo/utils/estado-correo-de-prueba';
import { EstadoCorreo } from '../../../correo/interfaces/estado-correo.interface';
import { SistemaService } from '../../../core/services/sistema.service';
import { crearSistemaInfo } from '../../../core/utils/sistema-de-prueba';
import { AvisosService } from '../../../shared/services/avisos.service';
import { Envio } from '../../interfaces/envio.interface';
import { EnviosService } from '../../services/envios.service';
import { crearAdjunto, crearEnvio } from '../../utils/envio-de-prueba';
import { TEXTO_SOLO_PC } from '../../utils/textos-envio';
import {
  DialogoEnviarCorreo,
  TEXTO_DESCARTADO,
  TEXTO_ENVIANDO,
  TEXTO_ESPERA,
  TEXTO_LISTO,
  TEXTO_CANDIDATURA_NO_EXISTE,
  TEXTO_NO_EXISTE,
  TEXTO_RESUMEN_CAMBIADO,
  TEXTO_RESUMEN_CAMBIADO_SIN_CAMBIOS,
  TEXTO_SIN_CONFIRMAR,
  textoCuentaGuardada,
} from './dialogo-enviar-correo';

const URL_CREAR = '/api/candidaturas/12/envios';
const HASH_NUEVO = 'b'.repeat(64);

describe('DialogoEnviarCorreo', () => {
  let fixture: ComponentFixture<DialogoEnviarCorreo>;
  let http: HttpTestingController;
  let cerrar: ReturnType<typeof vi.fn>;
  let abrirConfirmacion: ReturnType<typeof vi.fn>;
  let teclas: Subject<KeyboardEvent>;
  let avisos: Record<'exito' | 'error', ReturnType<typeof vi.fn>>;

  async function crear(correo: EstadoCorreo = crearConectado(), envioId?: number): Promise<void> {
    cerrar = vi.fn();
    avisos = { exito: vi.fn(), error: vi.fn() };
    abrirConfirmacion = vi.fn(() => ({ afterClosed: () => of(true) }));
    teclas = new Subject();
    TestBed.configureTestingModule({
      imports: [DialogoEnviarCorreo],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        {
          provide: MAT_DIALOG_DATA,
          useValue: { candidaturaId: 12, empresa: 'Acme', puesto: 'Desarrollador .NET', envioId },
        },
        {
          provide: MatDialogRef,
          useValue: {
            close: cerrar,
            keydownEvents: () => teclas,
            backdropClick: () => new Subject(),
          },
        },
        { provide: AvisosService, useValue: avisos },
      ],
    });
    // overrideProvider: MatDialogModule, importado por el componente, trae su propio MatDialog
    TestBed.overrideProvider(MatDialog, { useValue: { open: abrirConfirmacion } });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(DialogoEnviarCorreo);
    await fixture.whenStable();
    http.expectOne('/api/correo/estado').flush(correo);
  }

  /** Abre el diálogo con el borrador recién creado */
  async function abrir(envio: Envio = crearEnvio(), correo?: EstadoCorreo): Promise<void> {
    await crear(correo);
    http.expectOne({ method: 'POST', url: URL_CREAR }).flush(envio);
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

  function campo(nombre: string): HTMLInputElement {
    return elemento().querySelector<HTMLInputElement>(`[formcontrolname="${nombre}"]`)!;
  }

  async function escribir(nombre: string, valor: string): Promise<void> {
    campo(nombre).value = valor;
    campo(nombre).dispatchEvent(new Event('input'));
    await fixture.whenStable();
  }

  async function pulsar(nombre: string): Promise<void> {
    boton(nombre)!.click();
    await fixture.whenStable();
  }

  function conflicto(codigo: string, extra: object = {}) {
    return [
      { detail: 'Mensaje de la API.', codigo, ...extra },
      { status: 409, statusText: 'Conflict' },
    ] as const;
  }

  it('crea el borrador y lo enseña: de quién, para quién, adjuntos con su tamaño y avisos', async () => {
    await abrir(crearEnvio({ avisos: ['Ya escribiste a Acme hace 12 días.'] }));
    expect(texto()).toContain('De:persona.ejemplo@hotmail.example');
    expect(campo('para').value).toBe('rrhh@acme.example');
    expect(campo('asunto').value).toBe('Candidatura: Desarrollador .NET');
    expect(campo('cuerpo').value).toContain('Os adjunto mi CV');
    expect(texto()).toContain('Ya escribiste a Acme hace 12 días.');
    expect(elemento().querySelector('a[href="/api/documentos/32/archivo"]')).not.toBeNull();
    const tipos = [...elemento().querySelectorAll('li .insignia')].map((i) =>
      i.textContent!.trim(),
    );
    expect(tipos).toEqual(['CV', 'Carta']);
    expect(texto()).toContain('178 KB');
    expect(elemento().querySelector<HTMLInputElement>('mat-checkbox input')!.checked).toBe(true);
    expect(boton('Enviar correo')!.disabled).toBe(false);
  });

  it('un adjunto cuyo documento ya no está en la ficha (tipo null) sale sin insignia', async () => {
    await abrir(crearEnvio({ adjuntos: [crearAdjunto({ tipo: null })], adjuntosDisponibles: [] }));

    expect(elemento().querySelectorAll('li .insignia').length).toBe(0);
    expect(texto()).toContain('CV_Ejemplo_Persona_NET_Acme.pdf');
  });

  it('si la candidatura ya tiene un correo, abre ese', async () => {
    await crear();
    http.expectOne(URL_CREAR).flush(...conflicto('EnvioActivo', { envioActivoId: 9 }));
    await fixture.whenStable();
    expect(texto()).toContain('Esta candidatura ya tiene un correo: abriéndolo…');

    // La del servicio y la del diálogo
    const lecturas = http.match('/api/envios/9');
    expect(lecturas.length).toBe(2);
    lecturas.forEach((lectura) =>
      lectura.flush(crearEnvio({ id: 9, estado: 'SinConfirmar', error: 'Outlook no contestó.' })),
    );
    await fixture.whenStable();

    expect(texto()).toContain(TEXTO_SIN_CONFIRMAR);
    expect(texto()).toContain('Outlook no contestó.');
    expect(campo('para')).toBeNull();
    expect(boton('Enviar correo')).toBeUndefined();
  });

  it('si no se puede leer el correo que ya tenía, lo dice y deja reintentar', async () => {
    await crear();
    http.expectOne(URL_CREAR).flush(...conflicto('EnvioActivo', { envioActivoId: 9 }));
    // Falla la del diálogo y la del servicio (que volverá a probar dentro de unos segundos)
    http.match('/api/envios/9').forEach((l) => l.error(new ProgressEvent('error')));
    await fixture.whenStable();
    expect(elemento().querySelector('[role="alert"]')).not.toBeNull();

    await pulsar('Reintentar');
    http.expectOne('/api/envios/9').flush(crearEnvio({ id: 9 }));
    await fixture.whenStable();
    expect(campo('para').value).toBe('rrhh@acme.example');
    expect(elemento().querySelector('[role="status"]')!.textContent).toContain(TEXTO_LISTO);
  });

  it('si no se puede crear lo dice; solo ofrece reintentar si no es una regla', async () => {
    await crear();
    http.expectOne(URL_CREAR).flush(...conflicto('SinPreparacionLista'));
    await fixture.whenStable();
    expect(elemento().querySelector('[role="alert"]')!.textContent).toContain(
      'El CV todavía no está preparado',
    );
    expect(boton('Reintentar')).toBeUndefined();

    TestBed.resetTestingModule();
    await crear();
    http.expectOne(URL_CREAR).error(new ProgressEvent('error'));
    await fixture.whenStable();
    await pulsar('Reintentar');
    http.expectOne(URL_CREAR).flush(crearEnvio());
    await fixture.whenStable();
    expect(campo('para').value).toBe('rrhh@acme.example');
  });

  it('sin correo conectado avisa con enlace a Ajustes y no deja enviar', async () => {
    await abrir(crearEnvio({ cuentaRemitente: null }), crearEstadoCorreo());

    expect(texto()).toContain('Tu correo de Outlook no está conectado');
    expect(elemento().querySelector('a[href="/ajustes"]')).not.toBeNull();
    const enviar = boton('Enviar correo')!;
    expect(enviar.getAttribute('aria-disabled')).toBe('true');
    // Sin correo no se dice a quién se enviará: no se puede
    expect(enviar.getAttribute('aria-describedby')).toBe('sin-correo');
    expect(elemento().querySelector('#resumen-envio')).toBeNull();
  });

  it('Ctrl+clic en «Conéctalo en Ajustes» deja abrirlo en otra pestaña sin cerrar', async () => {
    await abrir(crearEnvio({ cuentaRemitente: null }), crearEstadoCorreo());
    const clic = new MouseEvent('click', { ctrlKey: true, bubbles: true, cancelable: true });
    // Sin esto, el entorno de pruebas intentaría navegar
    document.addEventListener('click', (e) => e.preventDefault(), { once: true });
    const enlace = elemento().querySelector<HTMLAnchorElement>('a[href="/ajustes"]')!;
    const avisado = vi.fn((e: Event) => expect(e.defaultPrevented).toBe(false));
    enlace.addEventListener('click', avisado);
    enlace.dispatchEvent(clic);

    expect(avisado).toHaveBeenCalled();
    expect(cerrar).not.toHaveBeenCalled();
  });

  it('junto a los botones dice a quién va y con qué', async () => {
    await abrir();
    const resumen = () => elemento().querySelector('#resumen-envio')?.textContent ?? '';
    expect(resumen()).toContain('Se enviará a rrhh@acme.example con el CV y la carta.');

    await escribir('para', 'yo@hotmail.example');
    elemento().querySelector<HTMLInputElement>('mat-checkbox input')!.click();
    await fixture.whenStable();
    expect(resumen()).toContain('Se enviará a yo@hotmail.example solo con el CV.');

    await escribir('para', '');
    expect(elemento().querySelector('#resumen-envio')).toBeNull();
  });

  it('con un PDF cambiado (sin detail) solo nombra «Ya lo he corregido» con los agentes disponibles', async () => {
    const prefijo =
      'Un PDF ha cambiado en la carpeta desde que se revisó, así que no se envía. Si has corregido el Word, ';
    for (const [agentesDisponibles, final] of [
      [true, 'cierra esta ventana y pulsa «Ya lo he corregido» en la ficha.'],
      [
        false,
        'envíalo por tu cuenta, o pulsa «Ya lo he corregido» en la ficha desde el PC con los agentes encendidos.',
      ],
    ] as const) {
      TestBed.resetTestingModule();
      await crear();
      TestBed.inject(SistemaService).cargarInfo();
      http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles }));
      http
        .expectOne(URL_CREAR)
        .flush({ codigo: 'AdjuntoCambiado' }, { status: 409, statusText: 'Conflict' });
      await fixture.whenStable();
      expect(elemento().querySelector('[role="alert"]')!.textContent!.trim()).toBe(prefijo + final);
    }
  });

  it('desde el móvil dice que se envía desde el ordenador', async () => {
    await abrir(crearEnvio({ puedeEditar: false, puedeConfirmar: false, puedeCancelar: false }));

    expect(texto()).toContain(TEXTO_SOLO_PC);
    expect(boton('Enviar correo')).toBeUndefined();
  });

  it('desde el móvil, los adjuntos solo por su nombre (sin enlace) y sin el texto del correo', async () => {
    await crear();
    TestBed.inject(SistemaService).cargarInfo();
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ desdeElPc: false }));
    const envio = crearEnvio({
      puedeEditar: false,
      puedeConfirmar: false,
      puedeCancelar: false,
      cuerpo: null,
    });
    http.expectOne({ method: 'POST', url: URL_CREAR }).flush(envio);
    await fixture.whenStable();

    expect(envio.adjuntos.length).toBe(2);
    expect(elemento().querySelectorAll('a[href*="/archivo"]').length).toBe(0);
    for (const adjunto of envio.adjuntos) {
      expect(texto()).toContain(adjunto.nombre);
    }
    expect(elemento().querySelector('textarea')).toBeNull();
  });

  it('Intro en Para o Asunto no envía el correo', async () => {
    await abrir();
    for (const nombre of ['para', 'asunto']) {
      campo(nombre).dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
      // Lo que haría el navegador con Intro en un campo de un formulario
      elemento()
        .querySelector('form')!
        .dispatchEvent(new Event('submit', { cancelable: true }));
      await fixture.whenStable();
    }
    http.expectNone('/api/envios/5/confirmar');
    http.expectNone('/api/envios/5/correo');
  });

  it('compara la cuenta del borrador con la conectada sin mirar mayúsculas ni espacios', async () => {
    await abrir(crearEnvio({ cuentaRemitente: ' Persona.Ejemplo@Hotmail.example' }));
    expect(boton('Enviar correo')!.getAttribute('aria-disabled')).not.toBe('true');

    TestBed.resetTestingModule();
    await abrir(crearEnvio(), crearConectado({ cuenta: 'otra@hotmail.example' }));
    expect(boton('Enviar correo')).toBeUndefined();
    expect(boton('Usar la cuenta nueva')!.getAttribute('aria-disabled')).not.toBe('true');
  });

  it('«Conectado» con la cuenta vacía no pide usar una cuenta nueva', async () => {
    await abrir(crearEnvio(), crearConectado({ cuenta: '' }));

    expect(boton('Usar la cuenta nueva')).toBeUndefined();
    expect(boton('Enviar correo')!.getAttribute('aria-disabled')).not.toBe('true');
  });

  it('un borrador hecho sin cuenta, con el correo ya conectado, pide guardarlo antes de enviar', async () => {
    await abrir(crearEnvio({ cuentaRemitente: null }));

    expect(boton('Enviar correo')).toBeUndefined();
    await pulsar('Usar la cuenta nueva');
    http
      .expectOne({ method: 'PUT', url: '/api/envios/5/correo' })
      .flush(crearEnvio({ hashResumen: HASH_NUEVO }));
    await fixture.whenStable();
    expect(boton('Enviar correo')!.getAttribute('aria-disabled')).not.toBe('true');
  });

  it('sin cambios confirma lo que se ve; mientras, «Enviando…»; al salir se cierra con el envío', async () => {
    await abrir();
    await pulsar('Enviar correo');

    const confirmar = http.expectOne({ method: 'POST', url: '/api/envios/5/confirmar' });
    expect(confirmar.request.body).toEqual({ hashResumen: 'a'.repeat(64) });
    await fixture.whenStable();
    expect(boton('Enviando…')!.getAttribute('aria-disabled')).toBe('true');
    expect(texto()).toContain(TEXTO_ENVIANDO);

    const enviado = crearEnvio({ estado: 'Enviada', fechaEnvio: '2026-12-04T10:05:00Z' });
    confirmar.flush(enviado);
    expect(avisos.exito).toHaveBeenCalledWith('Correo enviado a rrhh@acme.example.');
    expect(cerrar).toHaveBeenCalledWith(enviado);
  });

  it('con cambios los guarda (sin la carta si se quita) y confirma con el hash nuevo', async () => {
    await abrir();
    await escribir('para', ' yo@hotmail.example ');
    elemento().querySelector<HTMLInputElement>('mat-checkbox input')!.click();
    await fixture.whenStable();
    expect(elemento().querySelectorAll('a[target="_blank"]').length).toBe(1);

    await pulsar('Enviar correo');
    const guardar = http.expectOne({ method: 'PUT', url: '/api/envios/5/correo' });
    expect(guardar.request.body).toMatchObject({
      para: 'yo@hotmail.example',
      adjuntosIds: [31],
      hashResumen: 'a'.repeat(64),
    });
    guardar.flush(
      crearEnvio({
        para: 'yo@hotmail.example',
        adjuntos: [crearEnvio().adjuntos[0]],
        hashResumen: HASH_NUEVO,
      }),
    );

    const confirmar = http.expectOne('/api/envios/5/confirmar');
    expect(confirmar.request.body).toEqual({ hashResumen: HASH_NUEVO });
    confirmar.flush(crearEnvio({ estado: 'Enviada' }));
    expect(cerrar).toHaveBeenCalled();
  });

  it('si no se sabe si salió, se queda con el mensaje y el foco va al título', async () => {
    await abrir();
    boton('Enviar correo')!.focus();
    await pulsar('Enviar correo');
    http.expectOne('/api/envios/5/confirmar').flush(crearEnvio({ estado: 'SinConfirmar' }));
    await fixture.whenStable();

    expect(cerrar).not.toHaveBeenCalled();
    expect(elemento().querySelector('h2')!.textContent).toContain('Correo sin confirmar');
    const anuncio = elemento().querySelector('[role="status"]')!;
    expect(anuncio.textContent).toContain(TEXTO_SIN_CONFIRMAR);
    // Ya está en pantalla: el anuncio se lee pero no se ve otra vez
    expect(anuncio.classList).toContain('sr-only');
    expect(document.activeElement).toBe(elemento().querySelector('h2'));
  });

  it('si Outlook lo rechaza, sigue el borrador con el error', async () => {
    await abrir();
    await pulsar('Enviar correo');
    http
      .expectOne('/api/envios/5/confirmar')
      .flush(crearEnvio({ error: 'Outlook rechazó el correo.' }));
    await fixture.whenStable();

    expect(elemento().querySelector('[role="alert"]')!.textContent).toContain(
      'Outlook rechazó el correo.',
    );

    // Otro error encima del de Outlook: un solo aviso, con el último
    await pulsar('Enviar correo');
    http.expectOne('/api/envios/5/confirmar').flush(...conflicto('DestinoNoPermitido'));
    http.expectOne('/api/envios/5').flush(crearEnvio({ error: 'Outlook rechazó el correo.' }));
    await fixture.whenStable();
    const alertas = elemento().querySelectorAll('[role="alert"]');
    expect(alertas.length).toBe(1);
    expect(alertas[0].textContent).toContain('modo prueba');
    expect(boton('Enviar correo')!.getAttribute('aria-disabled')).not.toBe('true');
  });

  it('con ResumenCambiado lo explica y recarga los campos con lo guardado', async () => {
    await abrir();
    await escribir('asunto', 'Mi asunto');
    await pulsar('Enviar correo');
    http.expectOne('/api/envios/5/correo').flush(...conflicto('ResumenCambiado'));
    http
      .expectOne('/api/envios/5')
      .flush(crearEnvio({ asunto: 'Otro asunto', hashResumen: HASH_NUEVO }));
    await fixture.whenStable();

    expect(texto()).toContain(TEXTO_RESUMEN_CAMBIADO);
    expect(campo('asunto').value).toBe('Otro asunto');

    await pulsar('Enviar correo');
    const confirmar = http.expectOne('/api/envios/5/confirmar');
    expect(confirmar.request.body).toEqual({ hashResumen: HASH_NUEVO });
    confirmar.flush(crearEnvio({ estado: 'Enviada', hashResumen: HASH_NUEVO }));
  });

  it('con ResumenCambiado sin cambios hechos aquí no dice que se haya perdido nada', async () => {
    await abrir();
    await pulsar('Enviar correo');
    http.expectOne('/api/envios/5/confirmar').flush(...conflicto('ResumenCambiado'));
    http.expectOne('/api/envios/5').flush(crearEnvio({ hashResumen: HASH_NUEVO }));
    await fixture.whenStable();

    expect(texto()).toContain(TEXTO_RESUMEN_CAMBIADO_SIN_CAMBIOS);
  });

  it('si no salió, anuncia el motivo', async () => {
    await abrir();
    await pulsar('Enviar correo');
    http
      .expectOne('/api/envios/5/confirmar')
      .flush(crearEnvio({ estado: 'Fallido', error: 'Outlook dijo que no.' }));
    await fixture.whenStable();

    expect(elemento().querySelector('[role="status"]')!.textContent).toContain(
      'Outlook dijo que no.',
    );
  });

  it('una relectura con el mismo hash no borra lo que se está escribiendo', async () => {
    await abrir();
    await escribir('asunto', 'Mi asunto');
    TestBed.inject(EnviosService).obtener(5).subscribe();
    http.expectOne('/api/envios/5').flush(crearEnvio({ fechaEstado: '2026-12-04T10:01:00Z' }));
    await fixture.whenStable();

    expect(campo('asunto').value).toBe('Mi asunto');
  });

  it('un doble clic en «Enviar correo» lo pide una sola vez', async () => {
    await abrir();
    boton('Enviar correo')!.click();
    boton('Enviar correo')!.click();
    await fixture.whenStable();

    http.expectOne('/api/envios/5/confirmar').flush(crearEnvio({ estado: 'Enviada' }));
  });

  it('un CV cuyo nombre empieza por «Carta_» sigue siendo el CV', async () => {
    const cv = { ...crearEnvio().adjuntos[0], nombre: 'Carta_Presentacion_raro.pdf' };
    await abrir(crearEnvio({ adjuntos: [cv], adjuntosDisponibles: [cv] }));

    expect(elemento().querySelector('mat-checkbox')).toBeNull();
    expect(texto()).toContain('Carta_Presentacion_raro.pdf');
  });

  it('con CuentaCambiada pide volver a guardar la vista previa antes de enviar, y el foco sigue al botón', async () => {
    await abrir();
    boton('Enviar correo')!.focus();
    await pulsar('Enviar correo');
    http.expectOne('/api/envios/5/confirmar').flush(...conflicto('CuentaCambiada'));
    http.expectOne('/api/envios/5').flush(crearEnvio());
    http.expectOne('/api/correo/estado').flush(crearConectado({ cuenta: 'otra@hotmail.example' }));
    await fixture.whenStable();
    expect(texto()).toContain('revisa el correo con la cuenta nueva');
    expect(texto()).toContain('ahora: otra@hotmail.example');
    expect(boton('Enviar correo')).toBeUndefined();
    expect(document.activeElement).toBe(boton('Usar la cuenta nueva'));

    await pulsar('Usar la cuenta nueva');
    const guardar = http.expectOne({ method: 'PUT', url: '/api/envios/5/correo' });
    expect(guardar.request.body.hashResumen).toBe('a'.repeat(64));
    guardar.flush(crearEnvio({ cuentaRemitente: 'otra@hotmail.example', hashResumen: HASH_NUEVO }));
    await fixture.whenStable();

    expect(texto()).toContain('De:otra@hotmail.example');
    expect(texto()).toContain(textoCuentaGuardada('otra@hotmail.example'));
    expect(document.activeElement).toBe(boton('Enviar correo'));
    await pulsar('Enviar correo');
    const confirmar = http.expectOne('/api/envios/5/confirmar');
    expect(confirmar.request.body).toEqual({ hashResumen: HASH_NUEVO });
    confirmar.flush(crearEnvio({ estado: 'Enviada', hashResumen: HASH_NUEVO }));
  });

  it('un 400 de un campo sale debajo de ese campo', async () => {
    await abrir();
    await escribir('para', 'no-es-correo');
    await pulsar('Enviar correo');
    http
      .expectOne('/api/envios/5/correo')
      .flush(
        { errors: { para: ['La dirección no es válida.'] } },
        { status: 400, statusText: 'Bad Request' },
      );
    await fixture.whenStable();

    expect(elemento().querySelector('mat-error')!.textContent).toContain(
      'La dirección no es válida.',
    );
    expect(document.activeElement).toBe(campo('para'));
  });

  it('«Descartar borrador» pregunta antes y, si se confirma, lo descarta y cierra', async () => {
    await abrir();
    await pulsar('Descartar este borrador');

    expect(abrirConfirmacion).toHaveBeenCalled();
    http
      .expectOne({ method: 'POST', url: '/api/envios/5/cancelar' })
      .flush(crearEnvio({ estado: 'Cancelada' }));
    expect(avisos.exito).toHaveBeenCalledWith(TEXTO_DESCARTADO);
    expect(cerrar).toHaveBeenCalledWith();
  });

  it('si al confirmar el descarte ya no es un borrador, lo dice y no pide nada', async () => {
    await abrir();
    const respuesta = new Subject<boolean>();
    abrirConfirmacion.mockReturnValueOnce({ afterClosed: () => respuesta });
    await pulsar('Descartar este borrador');
    TestBed.inject(EnviosService).obtener(5).subscribe();
    http.expectOne('/api/envios/5').flush(crearEnvio({ estado: 'Enviada' }));
    respuesta.next(true);
    await fixture.whenStable();

    expect(texto()).toContain('Este correo ya no es un borrador');
    expect(cerrar).not.toHaveBeenCalled();
    expect(document.activeElement).not.toBe(document.body);
  });

  it('si al enviar el correo ya no existe, lo dice y «Reintentar» crea otro', async () => {
    await abrir();
    await pulsar('Enviar correo');
    http
      .expectOne('/api/envios/5/confirmar')
      .flush({ detail: 'No existe.' }, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();

    expect(elemento().querySelector('[role="alert"]')!.textContent).toContain(TEXTO_NO_EXISTE);
    expect(texto()).not.toContain('Preparando');
    await pulsar('Reintentar');
    http.expectOne({ method: 'POST', url: URL_CREAR }).flush(crearEnvio({ id: 6 }));
    await fixture.whenStable();
    expect(campo('para').value).toBe('rrhh@acme.example');
  });

  it('si una relectura del servicio da 404, dice que ya no existe en vez de «Preparando…»', async () => {
    await abrir();
    TestBed.inject(EnviosService)
      .obtener(5)
      .subscribe({ error: () => undefined });
    http
      .expectOne('/api/envios/5')
      .flush({ detail: 'No existe.' }, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();

    expect(texto()).not.toContain('Preparando');
    expect(elemento().querySelector('[role="alert"]')!.textContent).toContain(TEXTO_NO_EXISTE);
    await pulsar('Reintentar');
    // Mientras crea el nuevo ya no dice que no existe
    expect(texto()).toContain('Preparando');
    http.expectOne({ method: 'POST', url: URL_CREAR }).flush(crearEnvio({ id: 6 }));
    await fixture.whenStable();
    expect(campo('para').value).toBe('rrhh@acme.example');
  });

  it('si al crear la candidatura ya no existe, lo dice sin ofrecer «Reintentar»', async () => {
    await crear();
    http
      .expectOne({ method: 'POST', url: URL_CREAR })
      .flush({ detail: 'No existe.' }, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();

    expect(elemento().querySelector('[role="alert"]')!.textContent).toContain(
      TEXTO_CANDIDATURA_NO_EXISTE,
    );
    expect(boton('Reintentar')).toBeUndefined();
  });

  it('con el id de un borrador lo abre sin intentar crear otro', async () => {
    await crear(crearConectado(), 5);
    expect(texto()).toContain('Abriendo el correo…');
    http.expectNone({ method: 'POST', url: URL_CREAR });
    http.expectOne('/api/envios/5').flush(crearEnvio());
    await fixture.whenStable();

    expect(campo('para').value).toBe('rrhh@acme.example');
  });

  it('una cuenta del borrador vacía no cuenta como cuenta', async () => {
    await abrir(crearEnvio({ cuentaRemitente: '' }), crearEstadoCorreo());
    expect(texto()).toMatch(/De: ?ningún correo conectado/);

    TestBed.resetTestingModule();
    await abrir(crearEnvio({ cuentaRemitente: '' }));
    expect(texto()).toContain('De:sin cuenta → ahora:');
  });

  it('si sale pero la API avisa de algo, da ese aviso como error en vez de «Correo enviado a…»', async () => {
    await abrir();
    await pulsar('Enviar correo');
    const aviso =
      'El correo salió, pero no se pudo anotar en la ficha. Si la candidatura aún no está como Enviada, márcala a mano.';
    http
      .expectOne('/api/envios/5/confirmar')
      .flush(crearEnvio({ estado: 'Enviada', error: aviso }));

    expect(avisos.error).toHaveBeenCalledWith(aviso);
    expect(avisos.exito).not.toHaveBeenCalled();
    expect(cerrar).toHaveBeenCalled();
  });

  it('«Cerrar» sin cambios cierra sin preguntar y sin resultado', async () => {
    await abrir();
    await pulsar('Cerrar');
    expect(abrirConfirmacion).not.toHaveBeenCalled();
    expect(cerrar).toHaveBeenCalledWith(undefined);
  });

  it('con cambios sin guardar, Esc pregunta antes de cerrar', async () => {
    await abrir();
    await escribir('cuerpo', 'Otro texto');
    abrirConfirmacion.mockReturnValueOnce({ afterClosed: () => of(false) });
    teclas.next(new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(cerrar).not.toHaveBeenCalled();

    teclas.next(new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(abrirConfirmacion).toHaveBeenCalledTimes(2);
    expect(cerrar).toHaveBeenCalledWith(undefined);
  });

  it('mientras se envía, Esc no cierra y pide esperar', async () => {
    await abrir();
    await pulsar('Enviar correo');
    teclas.next(new KeyboardEvent('keydown', { key: 'Escape' }));
    await fixture.whenStable();

    expect(cerrar).not.toHaveBeenCalled();
    expect(texto()).toContain(TEXTO_ESPERA);
    http.expectOne('/api/envios/5/confirmar').flush(crearEnvio({ estado: 'Enviada' }));
  });

  it('«Conéctalo en Ajustes» pregunta si hay cambios y navega solo al cerrar', async () => {
    await abrir(crearEnvio({ cuentaRemitente: null }), crearEstadoCorreo());
    const navegar = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    await escribir('para', 'yo@hotmail.example');
    abrirConfirmacion.mockReturnValueOnce({ afterClosed: () => of(false) });
    elemento().querySelector<HTMLAnchorElement>('a[href="/ajustes"]')!.click();
    expect(navegar).not.toHaveBeenCalled();

    elemento().querySelector<HTMLAnchorElement>('a[href="/ajustes"]')!.click();
    expect(cerrar).toHaveBeenCalled();
    expect(navegar).toHaveBeenCalledWith('/ajustes');
  });
});
