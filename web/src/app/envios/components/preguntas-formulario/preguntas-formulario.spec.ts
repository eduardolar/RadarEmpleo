import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { of } from 'rxjs';
import { EjecucionAgente } from '../../../agentes/interfaces/ejecucion.interface';
import { INTERVALO_SEGUIMIENTO_MS } from '../../../agentes/services/agentes.service';
import {
  crearEjecucion,
  crearEstadoAgentes,
  crearGasto,
} from '../../../agentes/utils/ejecucion-de-prueba';
import { crearSistemaInfo } from '../../../core/utils/sistema-de-prueba';
import { crearPerfil } from '../../../perfil/utils/perfil-de-prueba';
import { AvisosService } from '../../../shared/services/avisos.service';
import { RespuestasFormulario } from '../../interfaces/envio.interface';
import { crearEnvio } from '../../utils/envio-de-prueba';
import {
  MENSAJE_CODIGO_ENVIO,
  TEXTO_CONTESTALA_EN_EL_PC,
  TEXTO_PERFIL_CAMBIADO_RESPUESTA,
  TEXTO_RESPUESTA_NO_GUARDABLE,
  TEXTO_SIN_PREGUNTAS,
  TEXTO_SOLICITUD_YA_NO_EXISTE,
  TEXTO_TOPE_AGOTADO,
  TEXTO_UNA_LINEA,
} from '../../utils/textos-envio';
import { CONFIRMAR_VOLVER_A_RESPONDER, PreguntasFormulario } from './preguntas-formulario';

const URL_EJECUCIONES = '/api/agentes/ejecuciones';
const URL_PREGUNTAS = '/api/envios/5/preguntas';
/** Un temporizador que se programa dentro de otro corre 1 ms después: así llega el pintado */
const MARGEN_PINTADO_MS = 1;

const responder = (cambios: Partial<EjecucionAgente> = {}) =>
  crearEjecucion({ id: 9, tarea: 'ResponderFormulario', presupuestoUsd: 0.3, ...cambios });

const RESPUESTAS: RespuestasFormulario = {
  ejecucionId: 9,
  envioId: 5,
  estado: 'Ok',
  error: null,
  respuestas: [
    {
      numero: 1,
      pregunta: '¿Cuántos años de experiencia tienes con Angular?',
      estado: 'Propuesta',
      respuesta: '4 años.',
      fuente: 'Cv',
      cita: 'Angular (2021-2025)',
      motivo: null,
    },
    {
      numero: 2,
      pregunta: '¿Tienes permiso de trabajo en la UE?',
      estado: 'Revisala',
      respuesta: 'Sí.',
      fuente: 'RespuestasHabituales',
      cita: 'Sí.',
      motivo: null,
    },
    {
      numero: 3,
      pregunta: '¿Cuál es tu expectativa salarial?',
      estado: 'NecesitaTuRespuesta',
      respuesta: null,
      fuente: null,
      cita: null,
      motivo: 'Esta la contestas tú.',
    },
  ],
};

describe('PreguntasFormulario', () => {
  let fixture: ComponentFixture<PreguntasFormulario>;
  let http: HttpTestingController;
  let avisos: { exito: ReturnType<typeof vi.fn>; error: ReturnType<typeof vi.fn> };
  let escribir: ReturnType<typeof vi.fn>;
  let abrirDialogo: ReturnType<typeof vi.fn>;
  let respuestaDialogo: boolean;

  beforeEach(() => {
    respuestaDialogo = true;
    abrirDialogo = vi.fn(() => ({ afterClosed: () => of(respuestaDialogo) }));
    avisos = { exito: vi.fn(), error: vi.fn() };
    escribir = vi.fn(() => Promise.resolve());
    Object.defineProperty(navigator, 'clipboard', {
      value: { writeText: escribir },
      configurable: true,
    });
    TestBed.configureTestingModule({
      imports: [PreguntasFormulario],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AvisosService, useValue: avisos },
        { provide: MatDialog, useValue: { open: abrirDialogo } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    (fixture?.nativeElement as HTMLElement | undefined)?.remove();
    vi.useRealTimers();
    http.verify();
  });

  async function pasan(ms: number): Promise<void> {
    await vi.advanceTimersByTimeAsync(ms);
  }

  /** Al entrar: info, estado de los agentes y la última de la candidatura */
  async function abrir({
    agentes = true,
    ultima = null as EjecucionAgente | null,
    disponibleUsd = 15,
  } = {}): Promise<void> {
    vi.useFakeTimers();
    fixture = TestBed.createComponent(PreguntasFormulario);
    fixture.componentRef.setInput(
      'envio',
      crearEnvio({ canal: 'LinkedIn', estado: 'LoTerminasTu', para: '', asunto: '' }),
    );
    document.body.appendChild(fixture.nativeElement);
    await pasan(0);
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles: agentes }));
    await pasan(0);
    if (agentes) {
      http
        .expectOne('/api/agentes/estado')
        .flush(crearEstadoAgentes({ gasto: crearGasto({ disponibleUsd }) }));
      const ultimas = http.expectOne((r) => r.url === URL_EJECUCIONES);
      expect(ultimas.request.params.toString()).toBe(
        'tarea=ResponderFormulario&limite=1&candidaturaId=12',
      );
      ultimas.flush(ultima ? [ultima] : []);
    }
    await pasan(MARGEN_PINTADO_MS);
  }

  const elemento = () => fixture.nativeElement as HTMLElement;
  const texto = () => (elemento().textContent ?? '').replace(/\s+/g, ' ');
  const boton = (t: string) =>
    [...elemento().querySelectorAll('button')].find((b) => b.textContent?.trim() === t);
  const estado = () =>
    elemento().querySelector('.preguntas-formulario__estado')!.textContent!.trim();
  const respuesta = (n: number) =>
    elemento().querySelector<HTMLElement>(`#respuesta-formulario-${n}`)!.closest('li')!;

  async function escribirEn(campo: HTMLTextAreaElement, valor: string): Promise<void> {
    campo.value = valor;
    campo.dispatchEvent(new Event('input'));
    await pasan(MARGEN_PINTADO_MS);
  }

  async function pulsar(control: HTMLElement): Promise<void> {
    control.click();
    await pasan(MARGEN_PINTADO_MS);
  }

  async function pegarYResponder(): Promise<void> {
    await escribirEn(
      elemento().querySelector<HTMLTextAreaElement>('#preguntas-formulario-texto')!,
      '¿Experiencia con Angular?\n¿Expectativa salarial?',
    );
    await pulsar(boton('Responder con Claude')!);
  }

  /** Lanzada, sigue hasta que termina bien y llegan las respuestas */
  async function conRespuestas(): Promise<void> {
    await abrir();
    await pegarYResponder();
    http.expectOne(URL_PREGUNTAS).flush(responder(), { status: 202, statusText: 'Accepted' });
    await pasan(INTERVALO_SEGUIMIENTO_MS);
    http.expectOne(`${URL_EJECUCIONES}/9`).flush(responder({ estado: 'Ok' }));
    await pasan(MARGEN_PINTADO_MS);
    http.expectOne('/api/agentes/estado').flush(crearEstadoAgentes());
    http.expectOne(`${URL_PREGUNTAS}/9`).flush(RESPUESTAS);
    await pasan(MARGEN_PINTADO_MS);
  }

  it('sin agentes (el móvil, la demo, apagados) no enseña nada', async () => {
    await abrir({ agentes: false });
    expect(elemento().querySelector('section')).toBeNull();
  });

  it('manda lo pegado, enseña la tarea en marcha y le pasa el foco', async () => {
    await abrir();
    expect(texto()).toContain('Una por línea, hasta 30.');
    await pegarYResponder();

    const peticion = http.expectOne(URL_PREGUNTAS);
    expect(peticion.request.body).toEqual({
      preguntas: '¿Experiencia con Angular?\n¿Expectativa salarial?',
    });
    peticion.flush(responder(), { status: 202, statusText: 'Accepted' });
    await pasan(MARGEN_PINTADO_MS);

    expect(boton('Responder con Claude')).toBeUndefined();
    const tarjeta = elemento().querySelector<HTMLElement>('app-estado-ejecucion [tabindex="-1"]')!;
    expect(document.activeElement).toBe(tarjeta);
    expect(elemento().querySelector('app-estado-ejecucion [role=status]')).not.toBeNull();
  });

  it('sin preguntas no manda nada y lo dice', async () => {
    await abrir();
    await pulsar(boton('Responder con Claude')!);
    expect(elemento().querySelector('[role=alert]')!.textContent).toContain(TEXTO_SIN_PREGUNTAS);
    expect(document.activeElement?.id).toBe('preguntas-formulario-texto');
  });

  it('al terminar enseña el resumen arriba, cada respuesta con su estado y el foco en la primera que contestas tú', async () => {
    await conRespuestas();

    const resumen = elemento().querySelector('.preguntas-formulario__resumen')!;
    expect(resumen.getAttribute('role')).toBe('status');
    expect(resumen.textContent!.trim()).toBe('3 respuestas. 1 tienes que contestarla tú.');
    expect(
      resumen.compareDocumentPosition(elemento().querySelector('ol')!) &
        Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy();
    expect(estado()).toBe('');
    expect(document.activeElement?.id).toBe('tu-respuesta-3');
    expect(elemento().querySelector('app-estado-ejecucion')).toBeNull();

    const propuesta = respuesta(1).textContent!;
    expect(propuesta).toContain('4 años.');
    expect(propuesta).toContain('De tu CV: «Angular (2021-2025)»');
    const revisala = respuesta(2).textContent!;
    expect(revisala).toContain('Revísala');
    expect(revisala).toContain('Comprueba que sigue valiendo.');
    expect(respuesta(2).querySelector('.insignia')!.getAttribute('data-estado')).toBe('Entrevista');
    const tuya = respuesta(3);
    expect(tuya.textContent).toContain('Necesita tu respuesta');
    expect(tuya.textContent).toContain('Esta la contestas tú.');
    expect(tuya.querySelector('textarea')).not.toBeNull();
    // Se pueden pegar otras: el cuadro, plegado
    expect(boton('Volver a responder')).toBeDefined();
    expect(elemento().querySelector('#preguntas-formulario-texto')).toBeNull();
    await pulsar(boton('Cambiar las preguntas')!);
    expect(document.activeElement?.id).toBe('preguntas-formulario-texto');
    expect(boton('Cambiar las preguntas')).toBeUndefined();
  });

  it('una que salió sola no la contestas tú: el foco va a la primera', async () => {
    await abrir();
    await pegarYResponder();
    http.expectOne(URL_PREGUNTAS).flush(responder(), { status: 202, statusText: 'Accepted' });
    await pasan(INTERVALO_SEGUIMIENTO_MS);
    http.expectOne(`${URL_EJECUCIONES}/9`).flush(responder({ estado: 'Ok' }));
    await pasan(MARGEN_PINTADO_MS);
    http.expectOne('/api/agentes/estado').flush(crearEstadoAgentes());
    http
      .expectOne(`${URL_PREGUNTAS}/9`)
      .flush({ ...RESPUESTAS, respuestas: RESPUESTAS.respuestas.slice(0, 1) });
    await pasan(MARGEN_PINTADO_MS);

    expect(elemento().querySelector('.preguntas-formulario__resumen')!.textContent!.trim()).toBe(
      '1 respuesta.',
    );
    expect(document.activeElement?.id).toBe('respuesta-formulario-1');
  });

  it('«Volver a responder» pregunta antes si hay algo escrito sin guardar', async () => {
    await conRespuestas();
    await escribirEn(respuesta(3).querySelector('textarea')!, '40.000 €');
    respuestaDialogo = false;
    await pulsar(boton('Volver a responder')!);
    expect(abrirDialogo).toHaveBeenCalledTimes(1);
    expect(abrirDialogo.mock.calls[0][1].data).toEqual(CONFIRMAR_VOLVER_A_RESPONDER);
    http.expectNone(URL_PREGUNTAS);

    respuestaDialogo = true;
    await pulsar(boton('Volver a responder')!);
    http.expectOne(URL_PREGUNTAS).flush(responder({ id: 10 }), {
      status: 202,
      statusText: 'Accepted',
    });
    await pasan(MARGEN_PINTADO_MS);
    expect(elemento().querySelector('ol')).toBeNull();
  });

  it('«Volver a responder» sin nada escrito no pregunta', async () => {
    await conRespuestas();
    await pulsar(boton('Volver a responder')!);
    expect(abrirDialogo).not.toHaveBeenCalled();
    http.expectOne(URL_PREGUNTAS).flush(responder({ id: 10 }), {
      status: 202,
      statusText: 'Accepted',
    });
  });

  it('copia la respuesta propuesta y la escrita, y lo anuncia', async () => {
    await conRespuestas();
    await pulsar(respuesta(1).querySelector('button')!);
    expect(escribir).toHaveBeenCalledWith('4 años.');
    expect(estado()).toBe('Respuesta 1 copiada.');
    expect(respuesta(1).querySelector('button')!.textContent!.trim()).toBe('Copiada');

    // Sin texto no hay nada que copiar
    const copiarTuya = () =>
      [...respuesta(3).querySelectorAll('button')].find((b) => b.textContent!.trim() === 'Copiar');
    expect(copiarTuya()).toBeUndefined();
    await escribirEn(respuesta(3).querySelector('textarea')!, ' 40.000 € brutos al año ');
    await pulsar(copiarTuya()!);
    expect(escribir).toHaveBeenLastCalledWith('40.000 € brutos al año');
  });

  it('guarda la respuesta escrita en las respuestas habituales', async () => {
    await conRespuestas();
    const guardada = vi.fn();
    fixture.componentInstance.guardada.subscribe(guardada);
    await escribirEn(respuesta(3).querySelector('textarea')!, '40.000 € brutos al año');
    await pulsar(boton('Guardar en mis respuestas habituales')!);

    http.expectOne('/api/perfil').flush(crearPerfil({ editable: true, hash: 'hash-7' }));
    const peticion = http.expectOne('/api/perfil/respuestas-habituales');
    expect(peticion.request.body).toEqual({
      hash: 'hash-7',
      respuestas: [
        { pregunta: '¿Cuál es tu expectativa salarial?', respuesta: '40.000 € brutos al año' },
      ],
    });
    peticion.flush(crearPerfil({ editable: true }));
    await pasan(MARGEN_PINTADO_MS);

    // Una confirmación, no un botón: el foco pasa a ella y la etiqueta dice «Contestada»
    expect(boton('Guardar en mis respuestas habituales')).toBeUndefined();
    const confirmacion = respuesta(3).querySelector('.preguntas-formulario__guardada')!;
    expect(confirmacion.textContent).toContain('Guardada en tus respuestas habituales');
    expect(document.activeElement).toBe(confirmacion);
    expect(respuesta(3).querySelector('.insignia')!.textContent!.trim()).toBe('Contestada');
    expect(estado()).toBe('Respuesta 3 guardada en tus respuestas habituales.');
    expect(guardada).toHaveBeenCalledTimes(1);
  });

  it('si el perfil ha cambiado al guardar, lo dice y lo vuelve a leer', async () => {
    await conRespuestas();
    await escribirEn(respuesta(3).querySelector('textarea')!, '40.000 €');
    await pulsar(boton('Guardar en mis respuestas habituales')!);

    http.expectOne('/api/perfil').flush(crearPerfil({ editable: true }));
    http
      .expectOne('/api/perfil/respuestas-habituales')
      .flush(
        { detail: 'El perfil ha cambiado.', codigo: 'PerfilCambiado' },
        { status: 409, statusText: 'Conflict' },
      );
    http.expectOne('/api/perfil').flush(crearPerfil({ editable: true, hash: 'hash-8' }));
    await pasan(MARGEN_PINTADO_MS);

    expect(respuesta(3).querySelector('[role=alert]')!.textContent).toContain(
      TEXTO_PERFIL_CAMBIADO_RESPUESTA,
    );
    // Lo escrito sigue y se puede volver a guardar
    expect(respuesta(3).querySelector('textarea')!.value).toBe('40.000 €');
    expect(boton('Guardar en mis respuestas habituales')!.getAttribute('aria-disabled')).not.toBe(
      'true',
    );
  });

  it('si la tarea se pierde, se pueden volver a pegar', async () => {
    await abrir();
    await pegarYResponder();
    http.expectOne(URL_PREGUNTAS).flush(responder(), { status: 202, statusText: 'Accepted' });
    await pasan(INTERVALO_SEGUIMIENTO_MS);
    http
      .expectOne(`${URL_EJECUCIONES}/9`)
      .flush({ detail: 'No existe.' }, { status: 404, statusText: 'Not Found' });
    await pasan(MARGEN_PINTADO_MS);

    expect(texto()).toContain('Ya no se encuentra');
    expect(boton('Responder con Claude')).toBeDefined();
  });

  it('si terminó mal, se queda la tarjeta con el error y se puede pegar otra vez', async () => {
    await abrir();
    await pegarYResponder();
    http.expectOne(URL_PREGUNTAS).flush(responder(), { status: 202, statusText: 'Accepted' });
    await pasan(INTERVALO_SEGUIMIENTO_MS);
    http
      .expectOne(`${URL_EJECUCIONES}/9`)
      .flush(responder({ estado: 'Error', error: 'Claude no ha contestado a tiempo.' }));
    await pasan(MARGEN_PINTADO_MS);
    http.expectOne('/api/agentes/estado').flush(crearEstadoAgentes());
    await pasan(MARGEN_PINTADO_MS);

    expect(texto()).toContain('Claude no ha contestado a tiempo.');
    expect(boton('Responder con Claude')).toBeDefined();
  });

  it('con el tope de hoy agotado, el botón se ve desactivado con el motivo y no manda nada', async () => {
    await abrir({ disponibleUsd: 0.2 });
    await escribirEn(
      elemento().querySelector<HTMLTextAreaElement>('#preguntas-formulario-texto')!,
      '¿Disponibilidad?',
    );
    const responderBoton = boton('Responder con Claude')!;
    expect(responderBoton.getAttribute('aria-disabled')).toBe('true');
    const motivo = elemento().querySelector(`#${responderBoton.getAttribute('aria-describedby')}`)!;
    expect(motivo.textContent!.trim()).toBe(TEXTO_TOPE_AGOTADO);
    await pulsar(responderBoton);
    http.expectNone(URL_PREGUNTAS);
  });

  it('con otra en marcha, lo dice y sigue esa', async () => {
    await abrir();
    await pegarYResponder();
    http
      .expectOne(URL_PREGUNTAS)
      .flush(
        { detail: 'Ya hay una.', codigo: 'PreguntasEnMarcha', ejecucionId: 8 },
        { status: 409, statusText: 'Conflict' },
      );
    http.expectOne(`${URL_EJECUCIONES}/8`).flush(responder({ id: 8, estado: 'EnCurso' }));
    await pasan(MARGEN_PINTADO_MS);

    expect(elemento().querySelector('[role=alert]')!.textContent).toContain(
      MENSAJE_CODIGO_ENVIO.PreguntasEnMarcha,
    );
    expect(elemento().querySelector('app-estado-ejecucion')).not.toBeNull();
    expect(boton('Responder con Claude')).toBeUndefined();
  });

  it('si la solicitud ya no existe, lo avisa y vuelve a pedir el envío', async () => {
    await abrir();
    await pegarYResponder();
    http
      .expectOne(URL_PREGUNTAS)
      .flush({ detail: 'No existe.' }, { status: 404, statusText: 'Not Found' });
    http
      .expectOne('/api/envios/5')
      .flush({ detail: 'No existe.' }, { status: 404, statusText: 'Not Found' });

    expect(avisos.error).toHaveBeenCalledWith(TEXTO_SOLICITUD_YA_NO_EXISTE);
  });

  it('al entrar, enseña las respuestas de la última que terminó bien, sin mover el foco', async () => {
    await abrir({ ultima: responder({ estado: 'Ok' }) });
    http.expectOne(`${URL_PREGUNTAS}/9`).flush(RESPUESTAS);
    await pasan(MARGEN_PINTADO_MS);

    expect(respuesta(1).textContent).toContain('4 años.');
    expect(document.activeElement).toBe(document.body);
    expect(estado()).toBe('');
  });

  it('al entrar con respuestas, «Volver a responder» relanza las mismas preguntas', async () => {
    await abrir({ ultima: responder({ estado: 'Ok' }) });
    http.expectOne(`${URL_PREGUNTAS}/9`).flush(RESPUESTAS);
    await pasan(MARGEN_PINTADO_MS);
    await escribirEn(respuesta(3).querySelector('textarea')!, '40.000 €');

    await pulsar(boton('Volver a responder')!);
    expect(abrirDialogo).toHaveBeenCalledTimes(1);
    const peticion = http.expectOne(URL_PREGUNTAS);
    expect(peticion.request.body).toEqual({
      preguntas: RESPUESTAS.respuestas.map((r) => r.pregunta).join('\n'),
    });
    peticion.flush(responder({ id: 10 }), { status: 202, statusText: 'Accepted' });
    await pasan(MARGEN_PINTADO_MS);
    expect(elemento().querySelector('[role=alert]')).toBeNull();
  });

  it('al entrar, no enseña la tarea en marcha de otra solicitud de la candidatura', async () => {
    await abrir({ ultima: responder({ estado: 'EnCurso' }) });
    http
      .expectOne(`${URL_PREGUNTAS}/9`)
      .flush({ detail: 'No existe.' }, { status: 404, statusText: 'Not Found' });
    await pasan(MARGEN_PINTADO_MS);

    expect(elemento().querySelector('app-estado-ejecucion')).toBeNull();
    expect(elemento().querySelector('[role=alert]')).toBeNull();
    expect(boton('Responder con Claude')).toBeDefined();
  });

  it('una respuesta con saltos de línea no se guarda y se dice junto a su campo', async () => {
    await conRespuestas();
    const campo = respuesta(3).querySelector('textarea')!;
    await escribirEn(campo, '40.000 €\nnegociables');
    await pulsar(boton('Guardar en mis respuestas habituales')!);

    http.expectNone('/api/perfil');
    const error = respuesta(3).querySelector('[role=alert]')!;
    expect(error.textContent).toContain(TEXTO_UNA_LINEA);
    expect(campo.getAttribute('aria-invalid')).toBe('true');
    expect(campo.getAttribute('aria-describedby')).toContain(error.id);
    expect(campo.getAttribute('aria-describedby')).toContain('respuesta-formulario-3');
    expect(campo.getAttribute('aria-describedby')).toContain('motivo-formulario-3');
  });

  it('un 400 al guardar se dice de esta pregunta, no de su posición en la lista', async () => {
    await conRespuestas();
    await escribirEn(respuesta(3).querySelector('textarea')!, '40.000 €');
    await pulsar(boton('Guardar en mis respuestas habituales')!);
    http.expectOne('/api/perfil').flush(crearPerfil({ editable: true }));
    http
      .expectOne('/api/perfil/respuestas-habituales')
      .flush(
        { errors: { 'respuestas[11].pregunta': ['La pregunta 12 está repetida.'] } },
        { status: 400, statusText: 'Bad Request' },
      );
    await pasan(MARGEN_PINTADO_MS);

    const error = respuesta(3).querySelector('[role=alert]')!.textContent!;
    expect(error).toContain(TEXTO_RESPUESTA_NO_GUARDABLE);
    expect(error).not.toContain('pregunta 12');
  });

  it('si mientras se leen las respuestas se pide otra, las de antes no se enseñan', async () => {
    await abrir();
    await pegarYResponder();
    http.expectOne(URL_PREGUNTAS).flush(responder(), { status: 202, statusText: 'Accepted' });
    await pasan(INTERVALO_SEGUIMIENTO_MS);
    http.expectOne(`${URL_EJECUCIONES}/9`).flush(responder({ estado: 'Ok' }));
    await pasan(MARGEN_PINTADO_MS);
    http.expectOne('/api/agentes/estado').flush(crearEstadoAgentes());
    const lectura = http.expectOne(`${URL_PREGUNTAS}/9`);

    await pulsar(boton('Responder con Claude')!);
    http
      .expectOne(URL_PREGUNTAS)
      .flush(responder({ id: 10 }), { status: 202, statusText: 'Accepted' });
    await pasan(MARGEN_PINTADO_MS);
    lectura.flush(RESPUESTAS);
    await pasan(MARGEN_PINTADO_MS);

    expect(elemento().querySelector('#respuesta-formulario-1')).toBeNull();
    expect(elemento().querySelector('app-estado-ejecucion')).not.toBeNull();
  });

  it('si la hoja pasa a otra solicitud, empieza de cero y retoma la de esa', async () => {
    await abrir();
    await escribirEn(
      elemento().querySelector<HTMLTextAreaElement>('#preguntas-formulario-texto')!,
      '¿Disponibilidad?',
    );
    fixture.componentRef.setInput(
      'envio',
      crearEnvio({ id: 6, canal: 'LinkedIn', estado: 'LoTerminasTu', para: '', asunto: '' }),
    );
    await pasan(MARGEN_PINTADO_MS);
    http.expectOne((r) => r.url === URL_EJECUCIONES).flush([]);
    await pasan(MARGEN_PINTADO_MS);

    expect(
      elemento().querySelector<HTMLTextAreaElement>('#preguntas-formulario-texto')!.value,
    ).toBe('');
  });

  it('unas respuestas de otra solicitud no se enseñan', async () => {
    await abrir();
    await pegarYResponder();
    http.expectOne(URL_PREGUNTAS).flush(responder(), { status: 202, statusText: 'Accepted' });
    await pasan(INTERVALO_SEGUIMIENTO_MS);
    http.expectOne(`${URL_EJECUCIONES}/9`).flush(responder({ estado: 'Ok' }));
    await pasan(MARGEN_PINTADO_MS);
    http.expectOne('/api/agentes/estado').flush(crearEstadoAgentes());
    http.expectOne(`${URL_PREGUNTAS}/9`).flush({ ...RESPUESTAS, envioId: 6 });
    await pasan(MARGEN_PINTADO_MS);

    expect(elemento().querySelector('ol')).toBeNull();
  });

  it('si la hoja pasa a otra solicitud mientras se pide, lo que conteste la API no se enseña', async () => {
    await abrir();
    await pegarYResponder();
    const peticion = http.expectOne(URL_PREGUNTAS);
    fixture.componentRef.setInput(
      'envio',
      crearEnvio({ id: 6, canal: 'LinkedIn', estado: 'LoTerminasTu', para: '', asunto: '' }),
    );
    await pasan(MARGEN_PINTADO_MS);
    http.expectOne((r) => r.url === URL_EJECUCIONES).flush([]);
    peticion.flush(
      { detail: 'Ya hay una.', codigo: 'PreguntasEnMarcha', ejecucionId: 8 },
      { status: 409, statusText: 'Conflict' },
    );
    http.expectOne(`${URL_EJECUCIONES}/8`).flush(responder({ id: 8, estado: 'EnCurso' }));
    await pasan(MARGEN_PINTADO_MS);

    expect(elemento().querySelector('app-estado-ejecucion')).toBeNull();
    expect(elemento().querySelector('[role=alert]')).toBeNull();
    expect(boton('Responder con Claude')).toBeDefined();
  });

  it('guardada sin poder comprobarlo cuenta como guardada: confirmación, foco y aviso a la hoja', async () => {
    await conRespuestas();
    const guardada = vi.fn();
    fixture.componentInstance.guardada.subscribe(guardada);
    await escribirEn(respuesta(3).querySelector('textarea')!, '40.000 €');
    await pulsar(boton('Guardar en mis respuestas habituales')!);
    http.expectOne('/api/perfil').flush(crearPerfil({ editable: true }));
    http.expectOne('/api/perfil/respuestas-habituales').flush(
      {
        detail: 'Se ha guardado, pero no se ha podido comprobar.',
        codigo: 'GuardadoSinComprobar',
      },
      { status: 409, statusText: 'Conflict' },
    );
    http.expectOne('/api/perfil').flush(crearPerfil({ editable: true }));
    await pasan(MARGEN_PINTADO_MS);

    const confirmacion = respuesta(3).querySelector('.preguntas-formulario__guardada')!;
    expect(document.activeElement).toBe(confirmacion);
    expect(guardada).toHaveBeenCalledTimes(1);
    expect(estado()).toBe('Se ha guardado, pero no se ha podido comprobar.');
  });

  it('un 400 de la lista entera se enseña tal cual', async () => {
    await conRespuestas();
    await escribirEn(respuesta(3).querySelector('textarea')!, '40.000 €');
    await pulsar(boton('Guardar en mis respuestas habituales')!);
    http.expectOne('/api/perfil').flush(crearPerfil({ editable: true }));
    http
      .expectOne('/api/perfil/respuestas-habituales')
      .flush(
        { errors: { respuestas: ['Como mucho puedes guardar 40 respuestas habituales.'] } },
        { status: 400, statusText: 'Bad Request' },
      );
    await pasan(MARGEN_PINTADO_MS);

    expect(respuesta(3).querySelector('[role=alert]')!.textContent).toContain(
      'Como mucho puedes guardar 40 respuestas habituales.',
    );
  });

  describe('en solo lectura (el móvil, la demo)', () => {
    /** Al entrar: info y las últimas respuestas de la solicitud (null: 204) */
    async function abrirSoloLectura(
      ultimas: RespuestasFormulario | null,
      { agentes = false } = {},
    ): Promise<void> {
      vi.useFakeTimers();
      fixture = TestBed.createComponent(PreguntasFormulario);
      fixture.componentRef.setInput(
        'envio',
        crearEnvio({ canal: 'LinkedIn', estado: 'LoTerminasTu', para: '', asunto: '' }),
      );
      fixture.componentRef.setInput('soloLectura', true);
      document.body.appendChild(fixture.nativeElement);
      await pasan(0);
      http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles: agentes }));
      const peticion = http.expectOne(`${URL_PREGUNTAS}/ultima`);
      expect(peticion.request.method).toBe('GET');
      peticion.flush(ultimas, ultimas ? {} : { status: 204, statusText: 'No Content' });
      await pasan(MARGEN_PINTADO_MS);
      if (agentes) {
        http.expectOne('/api/agentes/estado').flush(crearEstadoAgentes());
        await pasan(MARGEN_PINTADO_MS);
      }
    }

    it('enseña el resumen y cada respuesta con su estado, sin pegar ni guardar', async () => {
      await abrirSoloLectura(RESPUESTAS);

      expect(elemento().querySelector('.preguntas-formulario__resumen')!.textContent!.trim()).toBe(
        '3 respuestas. 1 tienes que contestarla tú.',
      );
      expect(respuesta(1).textContent).toContain('4 años.');
      expect(respuesta(1).textContent).toContain('De tu CV: «Angular (2021-2025)»');
      expect(respuesta(2).textContent).toContain('Comprueba que sigue valiendo.');
      const tuya = respuesta(3);
      expect(tuya.textContent).toContain('Necesita tu respuesta');
      expect(tuya.textContent).toContain('Esta la contestas tú.');
      expect(tuya.textContent).toContain(TEXTO_CONTESTALA_EN_EL_PC);
      expect(tuya.querySelector('button')).toBeNull();
      expect(elemento().querySelector('textarea')).toBeNull();
      expect(boton('Responder con Claude')).toBeUndefined();
      expect(boton('Volver a responder')).toBeUndefined();
      expect(boton('Guardar en mis respuestas habituales')).toBeUndefined();
      // Solo los «Copiar», de 48 px
      const botones = [...elemento().querySelectorAll('button')];
      expect(botones.map((b) => b.getAttribute('aria-label'))).toEqual([
        'Copiar la respuesta 1',
        'Copiar la respuesta 2',
      ]);
      expect(botones.every((b) => b.classList.contains('min-h-12'))).toBe(true);
    });

    it('copia una respuesta y lo anuncia', async () => {
      await abrirSoloLectura(RESPUESTAS);
      await pulsar(respuesta(2).querySelector('button')!);

      expect(escribir).toHaveBeenCalledWith('Sí.');
      expect(estado()).toBe('Respuesta 2 copiada.');
      expect(respuesta(2).querySelector('button')!.textContent!.trim()).toBe('Copiada');
    });

    it('sin respuestas (204) no enseña nada', async () => {
      await abrirSoloLectura(null);
      expect(elemento().querySelector('section')).toBeNull();
    });

    it('unas respuestas de otra solicitud no se enseñan', async () => {
      await abrirSoloLectura({ ...RESPUESTAS, envioId: 6 });
      expect(elemento().querySelector('section')).toBeNull();
    });

    it('aunque haya agentes, no retoma la tarea ni deja pegar', async () => {
      await abrirSoloLectura(RESPUESTAS, { agentes: true });

      http.expectNone((r) => r.url === URL_EJECUCIONES);
      expect(elemento().querySelector('#preguntas-formulario-texto')).toBeNull();
      expect(boton('Volver a responder')).toBeUndefined();
      expect(respuesta(1).textContent).toContain('4 años.');
    });
  });
});
