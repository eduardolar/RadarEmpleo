import { NgTemplateOutlet } from '@angular/common';
import {
  afterNextRender,
  afterRenderEffect,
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
  untracked,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { catchError, EMPTY, filter, Observable, switchMap, take, timer } from 'rxjs';
import { CandidaturaDetalle } from '../../../candidaturas/interfaces/candidatura.interface';
import { enlaceHttps } from '../../../candidaturas/utils/normalizar-enlace';
import { ErrorApi } from '../../../core/interfaces/error-api.interface';
import { SistemaService } from '../../../core/services/sistema.service';
import {
  confirmar,
  DatosConfirmacion,
} from '../../../shared/components/dialogo-confirmacion/dialogo-confirmacion';
import { FechaMadridPipe } from '../../../shared/pipes/fecha-madrid.pipe';
import { AvisosService } from '../../../shared/services/avisos.service';
import { CanalEnvio, CanalesEnvio, CODIGOS_ENVIO, Envio } from '../../interfaces/envio.interface';
import { EnviosService } from '../../services/envios.service';
import {
  ETIQUETA_ESTADO_ENVIO,
  nombreCanal,
  TEXTO_DEMO_PORTAL,
  TEXTO_SOLO_PC,
  TEXTO_SOLO_PC_PORTAL,
  TEXTO_YA_NO_EXISTE,
  textoErrorEnvio,
  textoErrorPortal,
} from '../../utils/textos-envio';
import { envioQueSeVe, VistaEnvio, vistaEnvio } from '../../utils/vista-envio';
import { abrirDialogoEnviarCorreo } from '../dialogo-enviar-correo/dialogo-enviar-correo';
import { HojaSolicitud } from '../hoja-solicitud/hoja-solicitud';

export const TEXTO_SOLO_PC_NUEVO =
  'Desde el móvil solo se puede ver. Para enviar la candidatura por correo, abre esta ficha en el ordenador.';
export const TEXTO_DEMO_ENVIO = 'Es la demo: el correo se ve, pero no se envía ni se confirma.';
export const TEXTO_PANEL_SIN_CONFIRMAR =
  'Busca el correo en la carpeta Enviados de Outlook y pulsa «Sí, salió» o «No salió». No lo vuelvas a enviar hasta comprobarlo.';
export const TEXTO_SIN_CONFIRMAR_MOVIL = 'Puedes mirar ya si está en Enviados de Outlook.';
export const TEXTO_NO_SALIO =
  'Anotado: el correo no salió. Pulsa «Volver a intentarlo» para enviarlo otra vez.';
/** El `error` que deja la API con «No salió» (Envios.MensajeNoSalio) */
export const ERROR_NO_SALIO_API = 'No salió (lo has confirmado tú).';
export const TEXTO_NO_SALIO_CONFIRMADO = 'No salió: lo has confirmado tú.';
export const TEXTO_SIN_RESPUESTA =
  'Outlook todavía no ha respondido. Vuelve a abrir esta ficha en unos minutos.';
export const TEXTO_SIN_REINTENTAR =
  'Para volver a enviarlo, la candidatura tiene que estar en «Preparada» y con el CV listo.';

/** Cada cuánto y hasta cuándo se relee un correo que se está enviando (otra pestaña, una respuesta perdida) */
export const INTERVALO_ENVIANDO_MS = 5000;
export const MAXIMO_ENVIANDO_MS = 2 * 60_000;

const COLOR_INSIGNIA: Record<VistaEnvio, string> = {
  nuevo: '',
  borrador: 'bg-humo-suave text-on-surface',
  rechazado: 'bg-error/8 text-error',
  enviando: 'bg-surface-container-high text-on-surface',
  enviada: 'bg-ok-suave text-on-ok',
  'sin-confirmar': 'bg-humo-suave text-on-surface',
  fallido: 'bg-error/8 text-error',
  hoja: 'bg-humo-suave text-on-surface',
  otro: 'bg-surface-container-high text-on-surface',
};

type Accion = 'ya-enviada' | 'no-salio';

const CONFIRMACION: Record<Accion, DatosConfirmacion> = {
  'ya-enviada': {
    titulo: '¿Está en Enviados de Outlook?',
    mensaje:
      'Si lo ves en Enviados, el correo ha llegado a la empresa. La candidatura pasará a «Enviada» y te recordaremos hacer el seguimiento en 7 días. Esto no se puede deshacer.',
    confirmar: 'Sí, está en Enviados',
    cancelar: 'Volver',
  },
  'no-salio': {
    titulo: '¿Lo has buscado en Enviados y no está?',
    mensaje:
      'Lo anotaremos como no enviado y podrás volver a enviarlo. Si en realidad salió, la empresa recibirá dos correos. Esto no se puede deshacer.',
    confirmar: 'No está en Enviados',
    cancelar: 'Volver',
  },
};

/**
 * El envío de la candidatura en la ficha: «Revisar y enviar por correo» y, si la preparación o el
 * enlace lo dicen, «Enviar por el portal» (Preparada con su preparación Lista); o el último envío según
 * su estado, con lo que se puede hacer desde aquí (la hoja de solicitud, si es por un portal). Las acciones salen de
 * los `puede…` del envío (la API los pone a false fuera del PC); desde el móvil solo se ve y se explica
 * que se hace en el ordenador. Tras enviarse no hay «Deshacer»: el correo ya ha salido.
 *
 * Sigue el envío: mientras está Enviando lo relee, y cuando el mismo envío pasa a Enviada (desde el
 * diálogo, con «Sí, salió» o desde otra pestaña) avisa con `enviada`.
 *
 * El foco: si el botón que lo tiene desaparece al cambiar de estado, vuelve al marco del panel
 */
@Component({
  imports: [
    MatButtonModule,
    MatProgressBarModule,
    NgTemplateOutlet,
    FechaMadridPipe,
    HojaSolicitud,
  ],
  selector: 'app-panel-envio',
  templateUrl: './panel-envio.html',
  host: {
    class: 'block',
    // Sin nada que enseñar no ocupa sitio (ni el hueco entre bloques de la ficha)
    '[class.hidden]': 'vista() === null',
    '(focusin)': 'focoDentro = true',
    '(focusout)': 'alSalirFoco($event)',
  },
})
export class PanelEnvio {
  private readonly envios = inject(EnviosService);
  private readonly sistema = inject(SistemaService);
  private readonly avisos = inject(AvisosService);
  private readonly dialog = inject(MatDialog);
  private readonly documento = inject(DOCUMENT);
  private readonly elemento = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly marco = viewChild<ElementRef<HTMLElement>>('marco');

  readonly candidatura = input.required<CandidaturaDetalle>();
  /** La última preparación está Lista (y la API la encuentra): sus PDF son los que se adjuntan */
  readonly preparacionLista = input(false);
  /** Si la preparación lleva carta, para decir qué está listo */
  readonly conCarta = input(false);
  /** El envío ha salido: la ficha vuelve a leer la candidatura */
  readonly enviada = output<Envio>();

  private readonly id = computed(() => this.candidatura().id);
  protected readonly desdeElPc = computed(() => this.sistema.info()?.desdeElPc !== false);
  protected readonly textoSinConfirmar = TEXTO_PANEL_SIN_CONFIRMAR;
  protected readonly textoSinConfirmarMovil = TEXTO_SIN_CONFIRMAR_MOVIL;
  protected readonly textoSinReintentar = TEXTO_SIN_REINTENTAR;

  protected readonly demo = this.sistema.demo;
  protected readonly envio = computed(() => envioQueSeVe(this.envios.ultimoDe(this.id())));
  protected readonly vista = computed(() => {
    const envio = this.envio();
    // En la demo no se escribe ningún correo: sin uno ya hecho, no hay nada que enseñar
    if (!envio && this.demo()) {
      return null;
    }
    return vistaEnvio(envio, this.candidatura().estado, this.preparacionLista(), this.desdeElPc());
  });
  protected readonly etiqueta = computed(() => {
    const envio = this.envio();
    if (!envio) {
      return '';
    }
    if (envio.canal !== 'Correo' && envio.estado === 'Enviada') {
      return 'Enviada';
    }
    return this.vista() === 'rechazado'
      ? ETIQUETA_ESTADO_ENVIO.Fallido
      : ETIQUETA_ESTADO_ENVIO[envio.estado];
  });
  /** La frase de un rechazado o un fallido; con «No salió» no repite la idea */
  protected readonly motivoNoSalio = computed(() => {
    const envio = this.envio();
    if (envio?.estado === 'Fallido' && envio.error === ERROR_NO_SALIO_API) {
      return TEXTO_NO_SALIO_CONFIRMADO;
    }
    return envio?.error ? `No ha salido: ${envio.error}` : 'No ha salido.';
  });
  protected readonly colorInsignia = computed(() => COLOR_INSIGNIA[this.vista() ?? 'otro']);
  protected readonly creando = computed(() => this.envios.creando(this.id()));
  protected readonly operacion = computed(() => {
    const envio = this.envio();
    return envio ? this.envios.operacionEn(envio.id) : null;
  });
  protected readonly ocupado = computed(() => this.operacion() !== null || this.creando());
  protected readonly textoSoloLectura = computed(() => {
    const envio = this.envio();
    if (envio && envio.canal !== 'Correo') {
      return this.demo() ? TEXTO_DEMO_PORTAL : TEXTO_SOLO_PC_PORTAL;
    }
    if (this.demo()) {
      return TEXTO_DEMO_ENVIO;
    }
    return envio ? TEXTO_SOLO_PC : TEXTO_SOLO_PC_NUEVO;
  });
  /** Desde el móvil, en la demo (o sin permiso) no sale ningún botón: se explica que se hace en el PC */
  protected readonly soloLectura = computed(() => {
    if (this.demo()) {
      return true;
    }
    const envio = this.envio();
    switch (this.vista()) {
      case 'nuevo':
      case 'fallido':
        return !this.desdeElPc();
      case 'borrador':
        return !envio?.puedeEditar;
      case 'rechazado':
        return !envio?.puedeConfirmar;
      case 'sin-confirmar':
        return !envio?.puedeMarcarEnviada;
      case 'hoja':
        // Como en el nuevo: desde el móvil nunca, aunque la API diga lo contrario
        return !this.desdeElPc() || !envio?.puedeDecirQueLaEnviaste;
      default:
        return false;
    }
  });
  /** Tras «No salió» se puede escribir otro, si la candidatura sigue lista para enviarse */
  protected readonly puedeReintentarFallido = computed(
    () =>
      this.vista() === 'fallido' &&
      this.candidatura().estado === 'Preparada' &&
      this.preparacionLista() &&
      this.desdeElPc(),
  );
  /** Los canales solo hacen falta para ofrecer uno nuevo desde el PC */
  private readonly pideCanales = computed(() =>
    this.vista() === 'nuevo' && !this.soloLectura() ? this.id() : null,
  );
  private readonly canales = linkedSignal<number | null, CanalesEnvio | null>({
    source: this.pideCanales,
    computation: () => null,
  });
  /** El portal que se ofrece: el previsto en la preparación o, si no, el del enlace de la oferta */
  protected readonly portal = computed<CanalEnvio | null>(() => {
    const canales = this.canales();
    const portal = [canales?.canalPrevisto, canales?.canalSugerido].find(
      (canal) => canal && canal !== 'Correo' && canales?.permitidos.includes(canal),
    );
    return portal ?? null;
  });
  /** Con el portal previsto en la preparación, su botón es el relleno y el del correo va con borde */
  protected readonly portalPrimero = computed(
    () => this.portal() !== null && this.canales()?.canalPrevisto === this.portal(),
  );
  protected readonly nombreCanal = nombreCanal;
  /** Para comprobar si la oferta sigue abierta: solo un enlace https */
  protected readonly enlaceOferta = computed(() => enlaceHttps(this.candidatura().enlace));
  protected readonly titulo = computed(() => {
    const canal = this.envio()?.canal ?? (this.portal() ? null : 'Correo');
    if (canal === 'Correo') {
      return 'Correo';
    }
    return canal ? `Solicitud por ${nombreCanal(canal)}` : 'Envío';
  });
  protected readonly nombre = computed(() =>
    this.titulo() === 'Correo'
      ? `Correo de la candidatura de ${this.candidatura().empresa}`
      : `Envío de la candidatura de ${this.candidatura().empresa}`,
  );

  /**
   * Con un computed: linkedSignal se recalcula cada vez que cambia lo que lee su `source` (llega otro
   * objeto igual al releer), no solo cuando cambia el valor
   */
  private readonly idYEstado = computed(() => {
    const envio = this.envio();
    return envio ? `${envio.id}:${envio.estado}` : '';
  });
  /** El error de «Sí, salió» o «No salió»: se olvida al pasar a otro envío o a otro estado */
  protected readonly errorAccion = linkedSignal<string, string | null>({
    source: this.idYEstado,
    computation: () => null,
  });

  /** Al crear por el portal, la oferta parecía cerrada: se ofrece «Enviar por el portal igualmente» */
  protected readonly ofreceUsarIgualmente = linkedSignal<string, boolean>({
    source: this.idYEstado,
    computation: () => false,
  });

  /** El envío que se está enviando, para releerlo; null si no hay ninguno */
  private readonly idEnviando = computed(() => {
    const envio = this.envio();
    return envio?.estado === 'Enviando' ? envio.id : null;
  });
  /** Han pasado los 2 min de relecturas y sigue Enviando: se deja de releer y se dice */
  protected readonly sinRespuesta = linkedSignal({
    source: this.idEnviando,
    computation: () => false,
  });
  protected readonly textoSinRespuesta = TEXTO_SIN_RESPUESTA;
  private visto: Pick<Envio, 'id' | 'estado'> | null = null;

  /** El foco está en el panel: si el botón pulsado desaparece, vuelve al marco y no a <body> */
  protected focoDentro = false;

  constructor() {
    // Los de la candidatura, también desde el móvil (solo se ven)
    effect(() => {
      const id = this.id();
      untracked(() =>
        this.envios
          .cargarDeCandidatura(id)
          .pipe(takeUntilDestroyed(this.destroyRef))
          // Sin la lista se puede crear igual: un 409 EnvioActivo trae el que haya
          .subscribe({ error: () => undefined }),
      );
    });

    effect((alLimpiar) => {
      const id = this.pideCanales();
      if (id === null) {
        return;
      }
      // Sin canales se ofrece solo el correo, como antes de la F10
      const peticion = this.envios
        .canales(id)
        .subscribe({ next: (canales) => this.canales.set(canales), error: () => undefined });
      alLimpiar(() => peticion.unsubscribe());
    });

    // Mientras Outlook no contesta, se relee cada 5 s durante 2 min como mucho
    effect((alLimpiar) => {
      const id = this.idEnviando();
      if (id === null) {
        return;
      }
      const relectura = timer(INTERVALO_ENVIANDO_MS, INTERVALO_ENVIANDO_MS)
        .pipe(
          take(MAXIMO_ENVIANDO_MS / INTERVALO_ENVIANDO_MS),
          switchMap(() => this.envios.obtener(id).pipe(catchError(() => EMPTY))),
          takeUntilDestroyed(this.destroyRef),
        )
        .subscribe({
          // Si cambia de estado antes, el effect la cancela y no llega aquí
          complete: () => {
            if (!this.destroyRef.destroyed) {
              this.sinRespuesta.set(true);
            }
          },
        });
      alLimpiar(() => relectura.unsubscribe());
    });

    // El mismo envío ha pasado a Enviada, venga de donde venga el cambio
    effect(() => {
      const envio = this.envio();
      const antes = this.visto;
      this.visto = envio ? { id: envio.id, estado: envio.estado } : null;
      if (envio?.estado === 'Enviada' && antes?.id === envio.id && antes.estado !== 'Enviada') {
        untracked(() => this.enviada.emit(envio));
      }
    });

    afterRenderEffect(() => {
      this.vista();
      this.ocupado();
      const activo = this.documento.activeElement;
      if (this.focoDentro && (activo === null || activo === this.documento.body)) {
        this.marco()?.nativeElement.focus({ preventScroll: true });
      }
    });
  }

  protected alSalirFoco(evento: FocusEvent): void {
    const destino = evento.relatedTarget as Node | null;
    if (destino !== null) {
      this.focoDentro = this.elemento.nativeElement.contains(destino);
      return;
    }
    // Sin destino es un clic en otra parte o el botón que se va del DOM: solo en el primer caso sigue
    // conectado (como en el panel de la preparación)
    const origen = evento.target as Node;
    queueMicrotask(() => {
      if (origen.isConnected) {
        this.focoDentro = false;
      }
    });
  }

  /**
   * «Revisar y enviar por correo», «Abrir» o «Revisar y volver a enviar». Un borrador se abre por su id;
   * si no hay (o no salió), el diálogo escribe uno nuevo
   */
  protected abrir(): void {
    if (this.ocupado()) {
      return;
    }
    const c = this.candidatura();
    const envio = this.envio();
    abrirDialogoEnviarCorreo(this.dialog, {
      candidaturaId: c.id,
      empresa: c.empresa,
      puesto: c.puesto,
      envioId: envio?.estado === 'EsperaTuOk' ? envio.id : undefined,
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      // El diálogo devuelve el foco al botón que lo abrió, que puede ya no estar
      .subscribe(() => this.recolocarFoco());
  }

  /**
   * «Enviar por el portal»: crea la solicitud y el panel enseña su hoja. Si la oferta parece cerrada,
   * lo dice y ofrece «Enviar por el portal igualmente»
   */
  protected enviarPorPortal(usarIgualmente = false): void {
    const canal = this.portal();
    if (this.ocupado() || !canal) {
      return;
    }
    this.errorAccion.set(null);
    this.ofreceUsarIgualmente.set(false);
    // Sin cancelar al destruirse: la solicitud creada aparece en la ficha al volver
    this.envios.crear(this.id(), canal, usarIgualmente).subscribe({
      error: (error: ErrorApi) => {
        if (!this.destroyRef.destroyed) {
          this.errorAccion.set(textoErrorPortal(error));
          this.ofreceUsarIgualmente.set(error.codigo === CODIGOS_ENVIO.ofertaCerrada);
        }
      },
    });
  }

  protected yaEnviada(): void {
    this.preguntarYHacer('ya-enviada', (envio) => this.envios.marcarYaEnviada(envio));
  }

  protected noSalio(): void {
    this.preguntarYHacer('no-salio', (envio) => this.envios.noSalio(envio));
  }

  /**
   * No se puede deshacer: se pregunta antes y se hace solo si sigue siendo el mismo envío, sin
   * confirmar, que se vio al pulsar
   */
  private preguntarYHacer(accion: Accion, pedir: (envio: Envio) => Observable<Envio>): void {
    const visto = this.envio();
    if (this.ocupado() || !visto) {
      return;
    }
    confirmar(this.dialog, CONFIRMACION[accion])
      .pipe(filter(Boolean), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        const envio = this.envio();
        if (
          !envio ||
          envio.id !== visto.id ||
          envio.estado !== 'SinConfirmar' ||
          !envio.puedeMarcarEnviada
        ) {
          this.errorAccion.set(
            textoErrorEnvio(
              { estado: 409, mensaje: '', errores: {}, codigo: CODIGOS_ENVIO.noConfirmable },
              accion,
            ),
          );
          this.recolocarFoco();
          return;
        }
        this.errorAccion.set(null);
        // Sin cancelar al destruirse: lo pedido se hace aunque se salga de la ficha. El paso a Enviada
        // lo anuncia la frase del estado (y avisa a la ficha el effect que sigue el envío)
        pedir(envio).subscribe({
          next: () => {
            if (accion === 'no-salio') {
              this.avisos.exito(TEXTO_NO_SALIO);
            }
          },
          error: (error: ErrorApi) => {
            // Con un 404 el servicio lo olvida y el panel cambia: el motivo, en un aviso
            if (error.estado === 404) {
              this.avisos.error(TEXTO_YA_NO_EXISTE);
            } else if (!this.destroyRef.destroyed) {
              this.errorAccion.set(textoErrorEnvio(error, accion));
            }
          },
        });
      });
  }

  private recolocarFoco(): void {
    if (this.destroyRef.destroyed) {
      return;
    }
    afterNextRender(
      () => {
        const activo = this.documento.activeElement;
        if (!activo || activo === this.documento.body) {
          this.marco()?.nativeElement.focus({ preventScroll: true });
        }
      },
      { injector: this.injector },
    );
  }
}
