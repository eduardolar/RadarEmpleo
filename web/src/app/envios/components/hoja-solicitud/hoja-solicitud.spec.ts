import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { Envio, HojaEnvio, RespuestasFormulario } from '../../interfaces/envio.interface';
import { crearAdjunto, crearEnvio } from '../../utils/envio-de-prueba';
import { SistemaService } from '../../../core/services/sistema.service';
import { crearSistemaInfo } from '../../../core/utils/sistema-de-prueba';
import { AvisosService } from '../../../shared/services/avisos.service';
import {
  TEXTO_CONTESTALA_EN_EL_PC,
  TEXTO_SIN_RESPUESTAS,
  TEXTO_SOLICITUD_YA_NO_EXISTE,
} from '../../utils/textos-envio';
import { CONFIRMAR_DESCARTAR, confirmarYaEnviada, HojaSolicitud } from './hoja-solicitud';
import { TEXTO_NO_COPIADO } from '../../../shared/utils/portapapeles';

const URL_HOJA = '/api/envios/5/hoja';
// El mismo que el envío de prueba: la hoja está al día
const HASH = 'a'.repeat(64);

function portal(cambios: Partial<Envio> = {}): Envio {
  return crearEnvio({
    canal: 'LinkedIn',
    estado: 'LoTerminasTu',
    para: '',
    asunto: '',
    ...cambios,
  });
}

function crearHoja(cambios: Partial<HojaEnvio> = {}): HojaEnvio {
  return {
    envioId: 5,
    canal: 'LinkedIn',
    enlace: 'https://www.linkedin.example/jobs/view/123',
    adjuntos: [
      crearAdjunto(),
      crearAdjunto({ documentoId: 32, tipo: 'Carta', nombre: 'Carta_Ejemplo_Acme.pdf' }),
    ],
    textoCarta: 'Estimado equipo de Acme:\nMe interesa la oferta.',
    respuestasHabituales: [{ pregunta: '¿Disponibilidad?', respuesta: 'Inmediata.' }],
    avisos: ['El 01/12/2026 ya enviaste una candidatura a Acme.'],
    hashResumen: HASH,
    puedeDecirQueLaEnviaste: true,
    ...cambios,
  };
}

describe('HojaSolicitud', () => {
  let fixture: ComponentFixture<HojaSolicitud>;
  let http: HttpTestingController;
  let abrirDialogo: ReturnType<typeof vi.fn>;
  let respuestaDialogo: boolean;
  let escribir: ReturnType<typeof vi.fn>;
  let abrirVentana: ReturnType<typeof vi.spyOn>;
  let avisos: Record<'exito' | 'error', ReturnType<typeof vi.fn>>;

  /** `ultimas`: lo que contesta la API a las últimas respuestas de las preguntas (sin acciones; null: 204) */
  async function crear(
    hoja: HojaEnvio | null,
    acciones = true,
    envio = portal(),
    ultimas: RespuestasFormulario | null = null,
    desdeElPc = true,
  ): Promise<void> {
    respuestaDialogo = true;
    abrirDialogo = vi.fn(() => ({ afterClosed: () => of(respuestaDialogo) }));
    escribir = vi.fn(() => Promise.resolve());
    Object.defineProperty(navigator, 'clipboard', {
      value: { writeText: escribir },
      configurable: true,
    });
    abrirVentana = vi.spyOn(window, 'open').mockReturnValue(null);
    avisos = { exito: vi.fn(), error: vi.fn() };
    TestBed.configureTestingModule({
      imports: [HojaSolicitud],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: MatDialog, useValue: { open: abrirDialogo } },
        { provide: AvisosService, useValue: avisos },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    if (!desdeElPc) {
      TestBed.inject(SistemaService).cargarInfo();
      http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ desdeElPc: false }));
    }
    fixture = TestBed.createComponent(HojaSolicitud);
    fixture.componentRef.setInput('envio', envio);
    fixture.componentRef.setInput('acciones', acciones);
    await fixture.whenStable();
    if (hoja) {
      http.expectOne(URL_HOJA).flush(hoja);
      await fixture.whenStable();
      // Las preguntas del formulario (con acciones) preguntan por los agentes: aquí, apagados
      http.match('/api/sistema/info').forEach((r) => r.flush(crearSistemaInfo()));
      // Sin acciones, solo se leen las últimas respuestas a las preguntas
      http
        .match('/api/envios/5/preguntas/ultima')
        .forEach((r) => r.flush(ultimas, ultimas ? {} : { status: 204, statusText: 'No Content' }));
      await fixture.whenStable();
    }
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

  function estado(): string {
    return elemento().querySelector('[role="status"]')!.textContent!.trim();
  }

  it('en Local se ve el flujo completo: oferta, PDF, carta, respuestas, avisos y acciones', async () => {
    await crear(crearHoja());

    const oferta = elemento().querySelector<HTMLAnchorElement>('.hoja-solicitud__oferta')!;
    expect(oferta.textContent).toContain('Abrir la oferta en LinkedIn (en otra pestaña)');
    expect(oferta.getAttribute('href')).toBe('https://www.linkedin.example/jobs/view/123');
    expect(oferta.target).toBe('_blank');
    expect(oferta.rel).toBe('noopener noreferrer');
    const pdf = [...elemento().querySelectorAll<HTMLAnchorElement>('a[download]')];
    expect(pdf.map((a) => a.getAttribute('href'))).toEqual([
      '/api/documentos/31/archivo',
      '/api/documentos/32/archivo',
    ]);
    expect(pdf.map((a) => a.textContent!.trim())).toEqual([
      'Descargar el CV',
      'Descargar la carta',
    ]);
    expect(texto()).toContain('Me interesa la oferta.');
    expect(elemento().querySelector('app-preguntas-formulario')).not.toBeNull();
    expect(elemento().querySelector('dt')!.textContent).toBe('¿Disponibilidad?');
    expect(elemento().querySelector('dd span')!.textContent).toBe('Inmediata.');
    // Un <dl> bien formado: solo <div> con <dt> y <dd> dentro
    const lista = elemento().querySelector('dl')!;
    expect([...lista.children].every((hijo) => hijo.tagName === 'DIV')).toBe(true);
    expect([...lista.querySelectorAll(':scope > div > *')].map((e) => e.tagName)).toEqual([
      'DT',
      'DD',
    ]);
    // Las descargas se nombran por su texto visible
    expect(pdf.every((a) => !a.hasAttribute('aria-label'))).toBe(true);
    expect(texto()).toContain('ya enviaste una candidatura a Acme');
    expect(boton('Ya la he enviado')).toBeDefined();
    expect(boton('Descartar')).toBeDefined();
  });

  it('nunca abre la oferta sola: ni al cargar, ni al copiar, ni al decir que se envió', async () => {
    // Cualquier clic en un enlace a otra pestaña, venga de donde venga, se cuenta y no navega
    const abiertos: string[] = [];
    const contar = (evento: Event): void => {
      const enlace = (evento.target as Element).closest('a[target="_blank"]');
      if (enlace) {
        abiertos.push(enlace.getAttribute('href')!);
        evento.preventDefault();
      }
    };
    document.addEventListener('click', contar, true);
    try {
      await crear(crearHoja());
      document.body.appendChild(elemento());
      boton('Copiar la carta')!.click();
      await fixture.whenStable();
      boton('Ya la he enviado')!.click();
      http.expectOne('/api/envios/5/ya-la-he-enviado').flush(portal({ estado: 'Enviada' }));
      await fixture.whenStable();
      expect(abiertos).toEqual([]);
      expect(abrirVentana).not.toHaveBeenCalled();

      // El contador funciona: al pulsar el enlace sí se cuenta
      elemento().querySelector<HTMLAnchorElement>('.hoja-solicitud__oferta')!.click();
      expect(abiertos).toEqual(['https://www.linkedin.example/jobs/view/123']);
    } finally {
      document.removeEventListener('click', contar, true);
      elemento().remove();
    }
  });

  it('la carta y las respuestas salen como texto aunque lleven HTML', async () => {
    const trampa = '<img src="x" onerror="window.__xss = 1">';
    await crear(
      crearHoja({
        textoCarta: trampa,
        respuestasHabituales: [{ pregunta: trampa, respuesta: trampa }],
      }),
    );

    expect(elemento().querySelector('img')).toBeNull();
    expect(elemento().querySelector('.hoja-solicitud__carta')!.textContent).toContain(trampa);
    expect(elemento().querySelector('dt')!.textContent).toBe(trampa);
    expect((window as { __xss?: number }).__xss).toBeUndefined();
  });

  it('copia la carta y cada respuesta, y lo anuncia; si no puede, pide copiarlo a mano', async () => {
    await crear(crearHoja());

    boton('Copiar la carta')!.click();
    await fixture.whenStable();
    expect(escribir).toHaveBeenCalledWith('Estimado equipo de Acme:\nMe interesa la oferta.');
    expect(estado()).toBe('Carta copiada.');
    // El botón lo dice y, si se copia otra vez, el aviso cambia para que se vuelva a anunciar
    const anuncio = elemento().querySelector('[role="status"]')!.textContent;
    boton('Copiada')!.click();
    await fixture.whenStable();
    expect(elemento().querySelector('[role="status"]')!.textContent).not.toBe(anuncio);
    expect(estado()).toBe('Carta copiada.');

    const copiarRespuesta = elemento().querySelector<HTMLButtonElement>(
      '[aria-label="Copiar la respuesta a: ¿Disponibilidad?"]',
    )!;
    copiarRespuesta.click();
    await fixture.whenStable();
    expect(escribir).toHaveBeenLastCalledWith('Inmediata.');
    expect(estado()).toBe('Respuesta copiada: ¿Disponibilidad?');
    expect(copiarRespuesta.textContent!.trim()).toBe('Copiada');
    expect(copiarRespuesta.getAttribute('aria-label')).toBe(
      'Copiada la respuesta a: ¿Disponibilidad?',
    );
    expect(boton('Copiar la carta')).toBeDefined();

    escribir.mockReturnValue(Promise.reject(new Error('Sin permiso')));
    copiarRespuesta.click();
    await fixture.whenStable();
    expect(estado()).toBe(TEXTO_NO_COPIADO);
  });

  it('sin respuestas habituales lo dice y lleva al Perfil; sin carta no ofrece copiarla', async () => {
    await crear(crearHoja({ respuestasHabituales: [], textoCarta: null }));

    expect(texto()).toContain(TEXTO_SIN_RESPUESTAS);
    const enlace = elemento().querySelector<HTMLAnchorElement>(
      '.hoja-solicitud__sin-respuestas a',
    )!;
    expect(enlace.getAttribute('href')).toBe('/perfil');
    expect(boton('Copiar la carta')).toBeUndefined();
  });

  it('en solo lectura (móvil o demo) se ve y se copia, pero no se puede decir que se envió', async () => {
    await crear(crearHoja(), false);
    expect(boton('Ya la he enviado')).toBeUndefined();
    expect(boton('Descartar')).toBeUndefined();
    expect(elemento().querySelector('textarea')).toBeNull();
    // Sin respuestas de Claude, de las preguntas no se ve nada
    expect(elemento().querySelector('app-preguntas-formulario section')).toBeNull();
    expect(boton('Copiar la carta')).toBeDefined();
    fixture.destroy();
    TestBed.resetTestingModule();

    // Aunque el panel diga que sí, manda lo que diga la API
    await crear(crearHoja({ puedeDecirQueLaEnviaste: false }));
    expect(boton('Ya la he enviado')).toBeUndefined();
  });

  it('en solo lectura se ven y se copian las respuestas de Claude, sin pedir otras ni guardarlas', async () => {
    await crear(crearHoja(), false, portal(), {
      ejecucionId: 9,
      envioId: 5,
      estado: 'Ok',
      error: null,
      respuestas: [
        {
          numero: 1,
          pregunta: '¿Trabajarías en remoto?',
          estado: 'Propuesta',
          respuesta: 'Sí.',
          fuente: 'Perfil',
          cita: 'Remoto.',
          motivo: null,
        },
        {
          numero: 2,
          pregunta: '¿Cuál es tu expectativa salarial?',
          estado: 'NecesitaTuRespuesta',
          respuesta: null,
          fuente: null,
          cita: null,
          motivo: 'Esta la contestas tú.',
        },
      ],
    });

    const preguntas = elemento().querySelector('app-preguntas-formulario section')!;
    expect(preguntas.textContent).toContain('¿Trabajarías en remoto?');
    expect(preguntas.textContent).toContain(TEXTO_CONTESTALA_EN_EL_PC);
    expect(preguntas.querySelector('textarea')).toBeNull();
    expect(
      [...preguntas.querySelectorAll('button')].map((b) => b.getAttribute('aria-label')),
    ).toEqual(['Copiar la respuesta 1']);
    preguntas.querySelector('button')!.click();
    await fixture.whenStable();
    expect(escribir).toHaveBeenCalledWith('Sí.');
  });

  it('desde el móvil, los PDF solo por su nombre: sin enlace para descargarlos', async () => {
    await crear(crearHoja(), false, portal(), null, false);

    expect(elemento().querySelector('a[download]')).toBeNull();
    expect(elemento().querySelector('a[href*="/api/documentos/"]')).toBeNull();
    // Cada fila: el tipo (sin enlace) y el nombre con su tamaño
    const pdf = [...elemento().querySelectorAll('section ul li')].map((li) =>
      [...li.children].map((hijo) => [hijo.tagName, hijo.textContent!.trim()]),
    );
    expect(pdf).toEqual([
      [
        ['SPAN', 'El CV'],
        ['SPAN', 'CV_Ejemplo_Persona_NET_Acme.pdf, 178 KB'],
      ],
      [
        ['SPAN', 'La carta'],
        ['SPAN', 'Carta_Ejemplo_Acme.pdf, 178 KB'],
      ],
    ]);
  });

  it('«Ya la he enviado» pregunta antes y manda el hash de la hoja con lo pegado', async () => {
    await crear(crearHoja());
    const campo = elemento().querySelector('textarea')!;
    // Con su etiqueta, para el lector de pantalla
    expect(elemento().querySelector(`label[for="${campo.id}"]`)!.textContent).toContain(
      'Lo que te dice el portal (opcional)',
    );
    campo.value = 'Tu solicitud se ha enviado a Acme';
    campo.dispatchEvent(new Event('input'));

    respuestaDialogo = false;
    boton('Ya la he enviado')!.click();
    expect(abrirDialogo.mock.calls[0][1].data).toEqual(confirmarYaEnviada('LinkedIn'));
    expect(confirmarYaEnviada('LinkedIn').titulo).toBe('¿Ya la has enviado en LinkedIn?');
    http.expectNone('/api/envios/5/ya-la-he-enviado');

    respuestaDialogo = true;
    boton('Ya la he enviado')!.click();
    const peticion = http.expectOne('/api/envios/5/ya-la-he-enviado');
    expect(peticion.request.body).toEqual({
      hashResumen: HASH,
      textoConfirmacion: 'Tu solicitud se ha enviado a Acme',
    });
    peticion.flush(portal({ estado: 'Enviada' }));
  });

  it('«Descartar» pregunta antes y la descarta', async () => {
    await crear(crearHoja());
    boton('Descartar')!.click();

    expect(abrirDialogo.mock.calls[0][1].data).toEqual(CONFIRMAR_DESCARTAR);
    http.expectOne('/api/envios/5/cancelar').flush(portal({ estado: 'Cancelada' }));
  });

  it('con ResumenCambiado lo dice y vuelve a leer la hoja con el resumen nuevo', async () => {
    await crear(crearHoja());
    boton('Ya la he enviado')!.click();
    http
      .expectOne('/api/envios/5/ya-la-he-enviado')
      .flush({ codigo: 'ResumenCambiado' }, { status: 409, statusText: 'Conflict' });
    const nuevo = portal({ hashResumen: 'd'.repeat(64) });
    http.expectOne('/api/envios/5').flush(nuevo);
    await fixture.whenStable();
    expect(elemento().querySelector('[role="alert"]')!.textContent).toContain(
      'La hoja ha cambiado en otra pestaña o en la carpeta',
    );

    fixture.componentRef.setInput('envio', nuevo);
    await fixture.whenStable();
    http.expectOne(URL_HOJA).flush(crearHoja({ hashResumen: 'd'.repeat(64) }));
    await fixture.whenStable();
    // El aviso sigue: explica por qué no se ha apuntado
    expect(elemento().querySelector('[role="alert"]')).not.toBeNull();
  });

  it('con la hoja vieja no deja decir que se envió y, si no se puede releer, deja volver a cargarla', async () => {
    await crear(crearHoja());
    boton('Ya la he enviado')!.click();
    http
      .expectOne('/api/envios/5/ya-la-he-enviado')
      .flush({ codigo: 'ResumenCambiado' }, { status: 409, statusText: 'Conflict' });
    const nuevo = portal({ hashResumen: 'd'.repeat(64) });
    http.expectOne('/api/envios/5').flush(nuevo);
    fixture.componentRef.setInput('envio', nuevo);
    await fixture.whenStable();

    expect(boton('Ya la he enviado')).toBeUndefined();
    expect(texto()).toContain('Actualizando la hoja…');
    http.expectOne(URL_HOJA).flush({ detail: 'Fallo.' }, { status: 500, statusText: 'Error' });
    await fixture.whenStable();

    // Se sigue viendo la hoja vieja, sin acciones, con el error y «Volver a cargar»
    expect(texto()).toContain('Me interesa la oferta.');
    expect(boton('Ya la he enviado')).toBeUndefined();
    expect(texto()).toContain('No se ha podido cargar la hoja');
    boton('Volver a cargar')!.click();
    await fixture.whenStable();
    http.expectOne(URL_HOJA).flush(crearHoja({ hashResumen: 'd'.repeat(64) }));
    await fixture.whenStable();
    expect(boton('Ya la he enviado')).toBeDefined();
  });

  it('solo enlaza la oferta si es https', async () => {
    await crear(crearHoja({ enlace: 'javascript:alert(1)' }));
    expect(elemento().querySelector('.hoja-solicitud__oferta')).toBeNull();
    expect(texto()).toContain('El enlace no empieza por https');
    fixture.destroy();
    TestBed.resetTestingModule();

    await crear(crearHoja({ enlace: 'http://www.linkedin.example/jobs/view/123' }));
    expect(elemento().querySelector('.hoja-solicitud__oferta')).toBeNull();
  });

  it('sin permiso para descartarla, no ofrece «Descartar»', async () => {
    await crear(crearHoja(), true, portal({ puedeCancelar: false }));
    expect(boton('Ya la he enviado')).toBeDefined();
    expect(boton('Descartar')).toBeUndefined();
  });

  it('si ya no existe lo dice en un aviso', async () => {
    await crear(crearHoja());
    boton('Descartar')!.click();
    http
      .expectOne('/api/envios/5/cancelar')
      .flush({ detail: 'No existe.' }, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();

    expect(avisos.error).toHaveBeenCalledWith(TEXTO_SOLICITUD_YA_NO_EXISTE);
  });

  it('si no se puede leer la hoja lo dice y deja volver a intentarlo', async () => {
    await crear(null);
    http.expectOne(URL_HOJA).flush({ detail: 'Fallo.' }, { status: 500, statusText: 'Error' });
    await fixture.whenStable();
    expect(elemento().querySelector('[role="alert"]')!.textContent).toContain(
      'No se ha podido cargar la hoja',
    );

    boton('Volver a cargar')!.click();
    await fixture.whenStable();
    http.expectOne(URL_HOJA).flush(crearHoja());
    await fixture.whenStable();
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo());
    expect(boton('Ya la he enviado')).toBeDefined();
  });

  it('con el teclado: todos los botones tienen nombre y la carta se puede recorrer', async () => {
    await crear(crearHoja());

    for (const b of elemento().querySelectorAll('button')) {
      expect(b.getAttribute('aria-label') ?? b.textContent!.trim()).not.toBe('');
    }
    const carta = elemento().querySelector('.hoja-solicitud__carta')!;
    expect(carta.getAttribute('tabindex')).toBe('0');
    expect(carta.getAttribute('aria-label')).toBe('Texto de la carta');
  });
});
