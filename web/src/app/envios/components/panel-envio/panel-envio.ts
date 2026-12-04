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
import { filter, Observable } from 'rxjs';
import { CandidaturaDetalle } from '../../../candidaturas/interfaces/candidatura.interface';
import { ErrorApi } from '../../../core/interfaces/error-api.interface';
import { SistemaService } from '../../../core/services/sistema.service';
import {
  confirmar,
  DatosConfirmacion,
} from '../../../shared/components/dialogo-confirmacion/dialogo-confirmacion';
import { FechaMadridPipe } from '../../../shared/pipes/fecha-madrid.pipe';
import { AvisosService } from '../../../shared/services/avisos.service';
import { Envio, EstadoEnvio } from '../../interfaces/envio.interface';
import { EnviosService } from '../../services/envios.service';
import { ETIQUETA_ESTADO_ENVIO, textoErrorEnvio } from '../../utils/textos-envio';
import { abrirDialogoEnviarCorreo } from '../dialogo-enviar-correo/dialogo-enviar-correo';

export const TEXTO_DESDE_EL_PC =
  'Los correos se envían y se confirman desde el ordenador: abre esta ficha en el PC.';
export const TEXTO_PANEL_SIN_CONFIRMAR =
  'No se sabe si ha salido. Míralo en la carpeta Enviados de Outlook y dinos qué ha pasado. No lo vuelvas a enviar hasta comprobarlo.';
export const TEXTO_SALIO = 'Anotado: el correo salió. La candidatura pasa a «Enviada».';
export const TEXTO_NO_SALIO = 'Anotado: el correo no salió. Puedes preparar otro.';
export const TEXTO_YA_NO_EXISTE = 'Este correo ya no existe.';

/** Lo que enseña el panel; null si no hay nada que enseñar */
export type VistaEnvio =
  | 'nuevo'
  | 'borrador'
  | 'rechazado'
  | 'enviando'
  | 'enviada'
  | 'sin-confirmar'
  | 'fallido'
  | 'otro';

const VISTA_ESTADO: Partial<Record<EstadoEnvio, VistaEnvio>> = {
  EsperaTuOk: 'borrador',
  Enviando: 'enviando',
  Enviada: 'enviada',
  SinConfirmar: 'sin-confirmar',
  Fallido: 'fallido',
};

const COLOR_INSIGNIA: Record<VistaEnvio, string> = {
  nuevo: '',
  borrador: 'bg-humo-suave text-on-surface',
  rechazado: 'bg-error/8 text-error',
  enviando: 'bg-surface-container-high text-on-surface',
  enviada: 'bg-ok-suave text-on-ok',
  'sin-confirmar': 'bg-humo-suave text-on-surface',
  fallido: 'bg-error/8 text-error',
  otro: 'bg-surface-container-high text-on-surface',
};

type Accion = 'ya-enviada' | 'no-salio';

const CONFIRMACION: Record<Accion, DatosConfirmacion> = {
  'ya-enviada': {
    titulo: '¿El correo salió?',
    mensaje:
      'Solo si lo has visto en Enviados de Outlook. La candidatura pasará a «Enviada» con su seguimiento y no se puede deshacer.',
    confirmar: 'Sí, salió',
    cancelar: 'Volver',
  },
  'no-salio': {
    titulo: '¿El correo no salió?',
    mensaje:
      'Solo si no está en Enviados de Outlook. Quedará como «No salió» y podrás preparar otro. No se puede deshacer.',
    confirmar: 'No salió',
    cancelar: 'Volver',
  },
};

/**
 * El correo de la candidatura en la ficha: «Enviar por correo» (Preparada con su preparación Lista) o
 * el último envío según su estado, con lo que se puede hacer desde aquí. Las acciones salen de los
 * `puede…` del envío (la API los pone a false fuera del PC); desde el móvil solo se ve y se explica que
 * se hace en el ordenador. Tras enviarse no hay «Deshacer»: el correo ya ha salido.
 *
 * El foco: si el botón que lo tiene desaparece al cambiar de estado, vuelve al marco del panel
 */
@Component({
  imports: [MatButtonModule, MatProgressBarModule, FechaMadridPipe],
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
  /** Ha salido (desde el diálogo o con «Sí, salió»): la ficha vuelve a leer la candidatura */
  readonly enviada = output<Envio>();

  private readonly id = computed(() => this.candidatura().id);
  protected readonly desdeElPc = computed(() => this.sistema.info()?.desdeElPc !== false);
  protected readonly etiquetas = ETIQUETA_ESTADO_ENVIO;
  protected readonly textoDesdeElPc = TEXTO_DESDE_EL_PC;
  protected readonly textoSinConfirmar = TEXTO_PANEL_SIN_CONFIRMAR;

  /** El último de la candidatura; uno descartado no se enseña */
  protected readonly envio = computed(() => {
    const envio = this.envios.ultimoDe(this.id());
    return envio && envio.estado !== 'Cancelada' ? envio : null;
  });
  /** Se puede preparar un correo nuevo: Preparada, con la preparación Lista y sin otro que ocupe */
  protected readonly puedeCrear = computed(
    () => this.candidatura().estado === 'Preparada' && this.preparacionLista(),
  );
  protected readonly vista = computed<VistaEnvio | null>(() => {
    const envio = this.envio();
    if (!envio) {
      return this.puedeCrear() ? 'nuevo' : null;
    }
    if (envio.estado === 'EsperaTuOk' && envio.error) {
      return 'rechazado';
    }
    return VISTA_ESTADO[envio.estado] ?? 'otro';
  });
  protected readonly etiqueta = computed(() => {
    const envio = this.envio();
    if (!envio) {
      return '';
    }
    return this.vista() === 'rechazado'
      ? ETIQUETA_ESTADO_ENVIO.Fallido
      : this.etiquetas[envio.estado];
  });
  protected readonly colorInsignia = computed(() => COLOR_INSIGNIA[this.vista() ?? 'otro']);
  protected readonly creando = computed(() => this.envios.creando(this.id()));
  protected readonly operacion = computed(() => {
    const envio = this.envio();
    return envio ? this.envios.operacionEn(envio.id) : null;
  });
  protected readonly ocupado = computed(() => this.operacion() !== null || this.creando());
  /** Desde el móvil (o sin permiso) no sale ningún botón: se explica que se hace en el PC */
  protected readonly soloLectura = computed(() => {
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
      default:
        return false;
    }
  });
  /** Tras «No salió» se puede preparar otro, si la candidatura sigue lista para enviarse */
  protected readonly puedeReintentarFallido = computed(
    () => this.vista() === 'fallido' && this.puedeCrear() && this.desdeElPc(),
  );
  protected readonly nombre = computed(
    () => `Correo de la candidatura · ${this.candidatura().empresa}`,
  );

  /** El error de «Sí, salió» o «No salió»: se olvida al pasar a otro envío */
  protected readonly errorAccion = linkedSignal<number | null, string | null>({
    source: () => this.envio()?.id ?? null,
    computation: () => null,
  });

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

  /** «Enviar por correo», «Abrir» o «Volver a intentarlo»: el diálogo crea o abre el que toque */
  protected abrir(): void {
    if (this.ocupado()) {
      return;
    }
    const c = this.candidatura();
    abrirDialogoEnviarCorreo(this.dialog, {
      candidaturaId: c.id,
      empresa: c.empresa,
      puesto: c.puesto,
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((envio) => {
        // Sin otro aviso: «Correo enviado a…» ya lo da el diálogo
        if (envio) {
          this.enviada.emit(envio);
        }
        // El diálogo devuelve el foco al botón que lo abrió, que puede ya no estar
        this.recolocarFoco();
      });
  }

  protected yaEnviada(): void {
    this.preguntarYHacer('ya-enviada', (envio) => this.envios.marcarYaEnviada(envio));
  }

  protected noSalio(): void {
    this.preguntarYHacer('no-salio', (envio) => this.envios.noSalio(envio));
  }

  /** No se puede deshacer: se pregunta antes y se hace con el envío de ahora, no el de antes */
  private preguntarYHacer(accion: Accion, pedir: (envio: Envio) => Observable<Envio>): void {
    if (this.ocupado()) {
      return;
    }
    confirmar(this.dialog, CONFIRMACION[accion])
      .pipe(filter(Boolean), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        const envio = this.envio();
        if (!envio || envio.estado !== 'SinConfirmar' || !envio.puedeMarcarEnviada) {
          this.errorAccion.set(
            textoErrorEnvio(
              { estado: 409, mensaje: '', errores: {}, codigo: 'EnvioNoConfirmable' },
              accion,
            ),
          );
          this.recolocarFoco();
          return;
        }
        this.errorAccion.set(null);
        // Sin cancelar al destruirse: lo pedido se hace aunque se salga de la ficha
        pedir(envio).subscribe({
          next: (final) => {
            if (accion === 'ya-enviada') {
              this.avisos.exito(TEXTO_SALIO);
              this.enviada.emit(final);
            } else {
              this.avisos.exito(TEXTO_NO_SALIO);
            }
          },
          error: (error: ErrorApi) => {
            // Con un 404 el servicio lo olvida y el panel cambia: el motivo, en un aviso
            if (error.estado === 404) {
              this.avisos.error(TEXTO_YA_NO_EXISTE);
            } else {
              this.errorAccion.set(textoErrorEnvio(error, accion));
            }
          },
        });
      });
  }

  private recolocarFoco(): void {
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
