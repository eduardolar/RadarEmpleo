import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  DOCUMENT,
  effect,
  ElementRef,
  inject,
  Injector,
  input,
  linkedSignal,
  output,
  signal,
  untracked,
  viewChild,
  viewChildren,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInput, MatInputModule } from '@angular/material/input';
import { catchError, filter, finalize, map, switchMap, throwError } from 'rxjs';
import { EstadoEjecucion } from '../../../agentes/components/estado-ejecucion/estado-ejecucion';
import { EjecucionAgente } from '../../../agentes/interfaces/ejecucion.interface';
import { AgentesService, esTerminal } from '../../../agentes/services/agentes.service';
import { retomarConAgentes } from '../../../agentes/utils/retomar-con-agentes';
import { AVISO_GASTO } from '../../../agentes/utils/textos-ejecucion';
import { ErrorApi } from '../../../core/interfaces/error-api.interface';
import { MAXIMO_RESPUESTA } from '../../../perfil/components/respuestas-habituales/respuestas-habituales';
import { CODIGOS_PERFIL } from '../../../perfil/interfaces/perfil.interface';
import { PerfilService } from '../../../perfil/services/perfil.service';
import {
  confirmar,
  DatosConfirmacion,
} from '../../../shared/components/dialogo-confirmacion/dialogo-confirmacion';
import { AvisosService } from '../../../shared/services/avisos.service';
import { conMillares } from '../../../shared/utils/millares';
import {
  anunciarOtraVez,
  copiarAlPortapapeles,
  TEXTO_NO_COPIADO,
} from '../../../shared/utils/portapapeles';
import {
  CODIGOS_ENVIO,
  Envio,
  RespuestaFormulario,
  RespuestasFormulario,
} from '../../interfaces/envio.interface';
import { EnviosService } from '../../services/envios.service';
import {
  ETIQUETA_RESPUESTA,
  LARGO_PREGUNTAS,
  MAXIMO_PREGUNTAS,
  origenRespuesta,
  resumenRespuestas,
  TEXTO_CONTESTADA,
  TEXTO_CONTESTALA_EN_EL_PC,
  TEXTO_PERFIL_CAMBIADO_RESPUESTA,
  TEXTO_RESPUESTA_NO_GUARDABLE,
  TEXTO_REVISALA,
  TEXTO_SIN_PREGUNTAS,
  TEXTO_SOLICITUD_YA_NO_EXISTE,
  TEXTO_TOPE_AGOTADO,
  TEXTO_UNA_LINEA,
  textoErrorPortal,
} from '../../utils/textos-envio';

/** El presupuesto de ResponderFormulario (DefinicionesTareas): si no cabe en lo que queda hoy, no se lanza */
export const PRESUPUESTO_RESPONDER_USD = 0.3;

export const CONFIRMAR_VOLVER_A_RESPONDER: DatosConfirmacion = {
  titulo: '¿Volver a responder?',
  mensaje: 'Se borrará lo que has escrito sin guardar.',
  confirmar: 'Volver a responder',
  cancelar: 'Cancelar',
};

const COLOR_ETIQUETA: Record<RespuestaFormulario['estado'], string> = {
  Propuesta: 'bg-ok-suave text-on-ok',
  // Revísala va en ámbar en la plantilla (los colores de «Entrevista»)
  Revisala: '',
  NecesitaTuRespuesta: 'bg-error/8 text-error',
};

/**
 * «Pegar las preguntas del formulario» en la hoja de una solicitud por portal (F10b): Claude propone
 * una respuesta por pregunta con de dónde sale, y las que no puede respaldar (o que contestas tú) piden
 * tu respuesta, que se puede guardar en las respuestas habituales. Solo desde el PC con los agentes:
 * sin ellos no se pinta nada. Al entrar retoma la última de la candidatura (en marcha o sus respuestas).
 * Con `soloLectura` (el móvil, la demo) solo se ven y se copian las últimas respuestas de la solicitud
 */
@Component({
  imports: [EstadoEjecucion, MatButtonModule, MatFormFieldModule, MatInputModule],
  selector: 'app-preguntas-formulario',
  templateUrl: './preguntas-formulario.html',
  host: { class: 'block' },
})
export class PreguntasFormulario {
  private readonly agentes = inject(AgentesService);
  private readonly envios = inject(EnviosService);
  private readonly perfil = inject(PerfilService);
  private readonly avisos = inject(AvisosService);
  private readonly dialog = inject(MatDialog);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly documento = inject(DOCUMENT);
  private readonly elemento = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly tarjeta = viewChild(EstadoEjecucion);
  private readonly campos = viewChildren(MatInput);

  /** Una solicitud por portal pendiente */
  readonly envio = input.required<Envio>();
  /** Solo ver y copiar las últimas respuestas: sin pedir otras ni guardarlas */
  readonly soloLectura = input(false);
  /** Se ha guardado una respuesta en el perfil: la hoja vuelve a leer las habituales */
  readonly guardada = output<void>();

  protected readonly avisoGasto = AVISO_GASTO;
  protected readonly textoTope = TEXTO_TOPE_AGOTADO;
  protected readonly textoRevisala = TEXTO_REVISALA;
  protected readonly textoContestada = TEXTO_CONTESTADA;
  protected readonly textoContestalaEnElPc = TEXTO_CONTESTALA_EN_EL_PC;
  protected readonly etiqueta = ETIQUETA_RESPUESTA;
  protected readonly colorEtiqueta = COLOR_ETIQUETA;
  protected readonly origen = origenRespuesta;
  protected readonly largoPreguntas = LARGO_PREGUNTAS;
  protected readonly textoLargoPreguntas = conMillares(LARGO_PREGUNTAS);
  protected readonly maximoPreguntas = MAXIMO_PREGUNTAS;
  protected readonly maximoRespuesta = MAXIMO_RESPUESTA;

  private readonly id = computed(() => this.envio().id);
  protected readonly puedeLanzar = this.agentes.puedeLanzar;

  protected readonly texto = linkedSignal<number, string>({
    source: this.id,
    computation: () => '',
  });
  /** La tarea que se enseña: la pedida aquí o la que seguía en marcha al entrar */
  protected readonly ejecucion = linkedSignal<number, EjecucionAgente | null>({
    source: this.id,
    computation: () => null,
  });
  private readonly perdidaId = signal<number | null>(null);
  protected readonly resultado = linkedSignal<number, RespuestasFormulario | null>({
    source: this.id,
    computation: () => null,
  });
  protected readonly lanzando = signal(false);
  protected readonly errorPedir = linkedSignal<number, string | null>({
    source: this.id,
    computation: () => null,
  });
  protected readonly anuncio = signal('');

  // Lo de cada respuesta vuelve a empezar con otra tanda
  private readonly tanda = computed(() => this.resultado()?.ejecucionId ?? null);
  protected readonly escritas = linkedSignal<number | null, ReadonlyMap<number, string>>({
    source: this.tanda,
    computation: () => new Map(),
  });
  protected readonly guardadas = linkedSignal<number | null, ReadonlySet<number>>({
    source: this.tanda,
    computation: () => new Set(),
  });
  protected readonly guardando = signal<number | null>(null);
  protected readonly errorGuardar = linkedSignal<
    number | null,
    { numero: number; mensaje: string } | null
  >({ source: this.tanda, computation: () => null });
  /** Con respuestas, el cuadro de pegar se pliega hasta pulsar «Cambiar las preguntas» */
  private readonly desplegado = linkedSignal<number | null, boolean>({
    source: this.tanda,
    computation: () => false,
  });
  protected readonly verCampo = computed(() => this.resultado() === null || this.desplegado());
  protected readonly textoResponder = computed(() =>
    this.lanzando()
      ? 'Enviando…'
      : this.resultado() !== null
        ? 'Volver a responder'
        : 'Responder con Claude',
  );
  protected readonly resumen = computed(() => {
    const r = this.resultado();
    return r ? resumenRespuestas(r.respuestas) : null;
  });
  /** Lo escrito en «Tu respuesta» que se perdería al volver a responder */
  private readonly hayEscritasSinGuardar = computed(() =>
    [...this.escritas()].some(([n, texto]) => texto.trim() !== '' && !this.guardadas().has(n)),
  );
  protected readonly ultimaCopiada = linkedSignal<number | null, number | null>({
    source: this.tanda,
    computation: () => null,
  });

  private readonly actual = computed(() => {
    const e = this.ejecucion();
    return e && this.perdidaId() !== e.id ? (this.agentes.ejecuciones().get(e.id) ?? e) : null;
  });
  private readonly enMarcha = computed(() => {
    const e = this.actual();
    return e !== null && !esTerminal(e);
  });
  protected readonly verFormulario = computed(
    () => !this.soloLectura() && this.puedeLanzar() && !this.enMarcha(),
  );
  /** Lo que queda hoy no llega para otra: el botón se ve, desactivado y con el motivo */
  protected readonly topeAgotado = computed(
    () => (this.agentes.estado()?.gasto.disponibleUsd ?? Infinity) < PRESUPUESTO_RESPONDER_USD,
  );
  protected readonly visible = computed(
    () =>
      this.resultado() !== null ||
      (!this.soloLectura() && (this.puedeLanzar() || this.ejecucion() !== null)),
  );

  constructor() {
    // Una vez por solicitud: al entrar y si la misma hoja pasa a enseñar otra
    let retomadaDe: number | null = null;
    const retomarSiHaceFalta = () => {
      if (untracked(this.soloLectura)) {
        return;
      }
      const id = untracked(this.id);
      if (retomadaDe !== id) {
        retomadaDe = id;
        this.retomar(id);
      }
    };
    retomarConAgentes(retomarSiHaceFalta);
    effect((alLimpiar) => {
      if (!this.soloLectura()) {
        return;
      }
      const id = this.id();
      const peticion = this.envios.ultimasRespuestasFormulario(id).subscribe({
        next: (r) => {
          if (r !== null && r.envioId === id && r.respuestas.length > 0) {
            this.resultado.set(r);
          }
        },
        // Un fallo deja la sección sin pintar a propósito: aquí no hay nada que reintentar
        error: () => undefined,
      });
      alLimpiar(() => peticion.unsubscribe());
    });
    // El campo con el fallo, en rojo y con aria-invalid (MatInput sin formulario no lo sabe solo)
    effect(() => {
      const fallo = this.errorGuardar();
      for (const campo of this.campos()) {
        const conError = fallo !== null && campo.id === `tu-respuesta-${fallo.numero}`;
        if (campo.errorState !== conError) {
          campo.errorState = conError;
          campo.stateChanges.next();
        }
      }
    });
    effect(() => {
      this.id();
      untracked(() => {
        if (retomadaDe !== null && this.agentes.disponibles()) {
          retomarSiHaceFalta();
        }
      });
    });
  }

  protected alEscribir(evento: Event): void {
    this.texto.set((evento.target as HTMLTextAreaElement).value);
  }

  protected alEscribirRespuesta(numero: number, evento: Event): void {
    const valor = (evento.target as HTMLTextAreaElement).value;
    this.escritas.update((antes) => new Map(antes).set(numero, valor));
    // Cambiada tras guardarla: se puede volver a guardar
    this.guardadas.update((antes) => {
      const sin = new Set(antes);
      sin.delete(numero);
      return sin;
    });
  }

  /** Para el lector de pantalla, junto a «Tu respuesta»: la pregunta, el motivo y el fallo al guardar */
  protected describir(r: RespuestaFormulario): string {
    const ids = [`respuesta-formulario-${r.numero}`];
    if (r.motivo) {
      ids.push(`motivo-formulario-${r.numero}`);
    }
    if (this.errorGuardar()?.numero === r.numero) {
      ids.push(`error-guardar-${r.numero}`);
    }
    return ids.join(' ');
  }

  protected escrita(numero: number): string {
    return this.escritas().get(numero) ?? '';
  }

  protected cambiarPreguntas(): void {
    this.desplegado.set(true);
    this.enfocar('#preguntas-formulario-texto');
  }

  protected pedir(): void {
    if (this.lanzando() || this.topeAgotado()) {
      return;
    }
    if (this.hayEscritasSinGuardar()) {
      confirmar(this.dialog, CONFIRMAR_VOLVER_A_RESPONDER)
        .pipe(filter(Boolean), takeUntilDestroyed(this.destroyRef))
        .subscribe(() => this.lanzar());
      return;
    }
    this.lanzar();
  }

  private lanzar(): void {
    const preguntas = this.texto().trim();
    this.errorPedir.set(null);
    if (!preguntas) {
      this.errorPedir.set(TEXTO_SIN_PREGUNTAS);
      this.desplegado.set(true);
      this.enfocar('#preguntas-formulario-texto');
      return;
    }
    this.lanzando.set(true);
    this.anuncio.set('');
    // Si mientras tanto la hoja pasa a otra solicitud, la respuesta ya no es de esta
    const id = this.id();
    const vigente = () => this.id() === id;
    this.agentes
      .lanzarRespuestasFormulario(id, preguntas)
      .pipe(
        // Ya hay una: se dice y se sigue esa
        catchError((error: ErrorApi) => {
          if (error.codigo === CODIGOS_ENVIO.preguntasEnMarcha && error.ejecucionId !== undefined) {
            if (vigente()) {
              this.errorPedir.set(textoErrorPortal(error));
            }
            return this.agentes.obtener(error.ejecucionId);
          }
          return throwError(() => error);
        }),
        finalize(() => this.lanzando.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (e) => {
          if (vigente()) {
            this.mostrar(e);
          }
        },
        error: (error: ErrorApi) => {
          if (vigente()) {
            this.alFallarPedir(error);
          }
        },
      });
  }

  /** También para `reintentada`: la tarjeta pasa a la nueva */
  protected guardarEjecucion(e: EjecucionAgente): void {
    this.ejecucion.set(e);
  }

  protected alTerminar(e: EjecucionAgente): void {
    this.ejecucion.set(e);
    this.errorPedir.set(null);
    // Lo usado ha cambiado: el tope de hoy, al día
    this.agentes.cargarEstado();
    if (e.estado === 'Ok') {
      this.leer(e.id, true);
    }
  }

  protected alPerder(id: number): void {
    this.perdidaId.set(id);
  }

  protected async copiar(numero: number, texto: string): Promise<void> {
    const copiado = await copiarAlPortapapeles(texto);
    this.ultimaCopiada.set(copiado ? numero : null);
    const mensaje = copiado ? `Respuesta ${numero} copiada.` : TEXTO_NO_COPIADO;
    this.anuncio.update((antes) => anunciarOtraVez(antes, mensaje));
  }

  protected copiarEscrita(numero: number): void {
    const texto = this.escrita(numero).trim();
    if (texto) {
      void this.copiar(numero, texto);
    }
  }

  protected guardar(r: RespuestaFormulario): void {
    const respuesta = this.escrita(r.numero).trim();
    if (!respuesta || this.guardando() !== null || this.guardadas().has(r.numero)) {
      return;
    }
    this.errorGuardar.set(null);
    if (/[\r\n]/.test(respuesta)) {
      this.errorGuardar.set({ numero: r.numero, mensaje: TEXTO_UNA_LINEA });
      return;
    }
    this.guardando.set(r.numero);
    // Sin cancelar al destruirse: un guardado empezado se termina
    this.perfil
      .anadirRespuestaHabitual({ pregunta: r.pregunta, respuesta })
      .pipe(finalize(() => this.guardando.set(null)))
      .subscribe({
        next: () =>
          this.marcarGuardada(
            r.numero,
            `Respuesta ${r.numero} guardada en tus respuestas habituales.`,
          ),
        error: (error: ErrorApi) => {
          // Sí se ha guardado, aunque no se haya podido comprobar
          if (error.codigo === CODIGOS_PERFIL.guardadoSinComprobar) {
            this.marcarGuardada(r.numero, error.mensaje);
            return;
          }
          this.errorGuardar.set({ numero: r.numero, mensaje: textoErrorGuardar(error) });
        },
      });
  }

  private marcarGuardada(numero: number, anuncio: string): void {
    this.guardadas.update((antes) => new Set(antes).add(numero));
    this.anuncio.set(anuncio);
    if (!this.destroyRef.destroyed) {
      this.guardada.emit();
      // El botón se va: el foco, a la confirmación
      this.enfocarSiSeCae(`#guardada-${numero}`);
    }
  }

  /**
   * La última de la candidatura, si es de esta solicitud: la API no dice de qué envío es, así que se
   * pregunta por sus respuestas en esta solicitud (404 si es de otra, y entonces no se enseña nada)
   */
  private retomar(id: number): void {
    const libre = () => this.id() === id && this.ejecucion() === null && this.resultado() === null;
    this.agentes
      .ultimaDe('ResponderFormulario', this.envio().candidaturaId)
      .pipe(
        filter((e) => e !== null && (!esTerminal(e) || e.estado === 'Ok')),
        switchMap((e) =>
          this.envios
            .respuestasFormulario(id, e!.id)
            .pipe(map((resultado) => ({ e: e!, resultado }))),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: ({ e, resultado }) => {
          // Mientras se preguntaba se ha podido pedir otra (o cambiar de solicitud)
          if (!libre()) {
            return;
          }
          if (!esTerminal(e)) {
            this.ejecucion.set(e);
          } else if (resultado.respuestas.length > 0) {
            this.resultado.set(resultado);
            // Para que «Volver a responder» relance las mismas, como antes de recargar
            this.texto.set(resultado.respuestas.map((r) => r.pregunta).join('\n'));
          }
        },
        error: () => undefined,
      });
  }

  /** Las respuestas de una que ha terminado bien. `alTerminar`: se anuncian y el foco va a la primera */
  private leer(ejecucionId: number, alTerminar: boolean): void {
    this.envios
      .respuestasFormulario(this.id(), ejecucionId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (resultado) => {
          // Mientras se leía se ha pedido otra (o la hoja es de otra solicitud): ya no son las que se esperan
          const otra = this.ejecucion();
          if (
            (otra !== null && otra.id !== ejecucionId) ||
            resultado.envioId !== this.id() ||
            resultado.respuestas.length === 0
          ) {
            return;
          }
          this.ejecucion.set(null);
          this.errorPedir.set(null);
          this.resultado.set(resultado);
          if (alTerminar) {
            this.anuncio.set('');
            // A la primera que tienes que contestar; si no hay, a la primera
            const tuya = resultado.respuestas.find((x) => x.estado === 'NecesitaTuRespuesta');
            this.enfocarSiSeCae(tuya ? `#tu-respuesta-${tuya.numero}` : `#respuesta-formulario-1`);
          }
        },
        error: (error: ErrorApi) => {
          if (alTerminar) {
            this.errorPedir.set(error.mensaje);
          }
        },
      });
  }

  private mostrar(e: EjecucionAgente): void {
    this.perdidaId.set(null);
    this.resultado.set(null);
    this.ejecucion.set(e);
    if (esTerminal(e)) {
      if (e.estado === 'Ok') {
        this.leer(e.id, true);
      }
      return;
    }
    // El botón desaparece: el foco pasa a la tarjeta y no cae en <body>
    afterNextRender(
      () => {
        if (!this.destroyRef.destroyed) {
          this.tarjeta()?.enfocar();
        }
      },
      { injector: this.injector },
    );
  }

  private alFallarPedir(error: ErrorApi): void {
    if (error.estado === 404) {
      this.avisos.error(TEXTO_SOLICITUD_YA_NO_EXISTE);
    }
    if (error.estado === 404 || error.codigo === CODIGOS_ENVIO.noConfirmable) {
      // El panel pasa a enseñar cómo está ahora (sin la hoja si ya no existe)
      this.envios.obtener(this.id()).subscribe({ error: () => undefined });
      if (error.estado === 404) {
        return;
      }
    }
    if (error.estado === 409 && error.codigo === undefined) {
      // Quizá el tope de hoy: con el estado al día, el botón lo dice
      this.agentes.cargarEstado();
    }
    const campo = error.errores['preguntas'] ?? error.errores['Preguntas'];
    this.errorPedir.set(campo ? campo.join(' ') : textoErrorPortal(error));
  }

  private enfocar(selector: string): void {
    afterNextRender(
      () => this.elemento.nativeElement.querySelector<HTMLElement>(selector)?.focus(),
      { injector: this.injector },
    );
  }

  /** El foco pasa a `selector` si estaba aquí dentro o se ha caído a <body>; si está en otra parte, no se toca */
  private enfocarSiSeCae(selector: string): void {
    afterNextRender(
      () => {
        const activo = this.documento.activeElement;
        const host = this.elemento.nativeElement;
        if (
          !this.destroyRef.destroyed &&
          (activo === null || activo === this.documento.body || host.contains(activo))
        ) {
          host.querySelector<HTMLElement>(selector)?.focus();
        }
      },
      { injector: this.injector },
    );
  }
}

/**
 * Los 400 de una respuesta hablan de su posición en la lista entera («La pregunta 12…»): aquí se dice
 * de esta. Los de la lista entera (cuántas caben, el total) valen tal cual
 */
function textoErrorGuardar(error: ErrorApi): string {
  if (error.codigo === CODIGOS_PERFIL.cambiado) {
    return TEXTO_PERFIL_CAMBIADO_RESPUESTA;
  }
  if (error.estado !== 400) {
    return error.mensaje;
  }
  if (Object.keys(error.errores).some((clave) => /^respuestas\[\d+\]/i.test(clave))) {
    return TEXTO_RESPUESTA_NO_GUARDABLE;
  }
  const deLaLista = Object.values(error.errores).flat();
  return deLaLista.length > 0 ? deLaLista.join(' ') : error.mensaje;
}
