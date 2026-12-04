import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  Injector,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import {
  MAT_DIALOG_DATA,
  MatDialog,
  MatDialogModule,
  MatDialogRef,
} from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatRadioModule } from '@angular/material/radio';
import { map, Observable } from 'rxjs';
import {
  AVISO_GASTO,
  motivoSinAgentes,
  TEXTO_RECHAZADOS,
} from '../../../agentes/utils/textos-ejecucion';
import { ErrorApi } from '../../../core/interfaces/error-api.interface';
import { SistemaService } from '../../../core/services/sistema.service';
import { intentosDeCerrar } from '../../../shared/components/dialogo-confirmacion/dialogo-confirmacion';
import { FechaMadridPipe } from '../../../shared/pipes/fecha-madrid.pipe';
import { AvisosService } from '../../../shared/services/avisos.service';
import {
  aplicarErroresServidor,
  CampoFormulario,
  mensajeError,
  obligatorio,
} from '../../../shared/utils/validadores';
import { OpcionesPreparacion } from '../../interfaces/preparacion.interface';
import { PreparacionesService } from '../../services/preparaciones.service';
import { limpiarStack, nombresElegidos, stackValido } from '../../utils/nombres-preparacion';
import { AVISO_GASTO_PREPARAR, textoErrorPreparacion } from '../../utils/textos-preparacion';

export interface DatosDialogoPreparar {
  candidaturaId: number;
  empresa: string;
  puesto: string;
  /** Si la ficha puede lanzar ahora el análisis del encaje (su botón está a la vista) */
  puedeAnalizar: boolean;
  /** Hay un análisis del encaje en marcha: hay que esperar a que termine */
  analizando: boolean;
}

/**
 * `preparando`: hay una preparación en marcha (pedida ahora o retomada tras un 409) y el servicio ya la
 * sigue. `analizar`: hay que analizar primero el encaje y lo lanza la ficha, con su tarjeta
 */
export type ResultadoPreparar = 'preparando' | 'analizar';

type Fase = 'cargando' | 'lista' | 'sinAgentes' | 'error' | 'retomando';

/** `preparar()` acabó sin respuesta con los agentes disponibles: el servicio ya tiene una petición igual en vuelo */
export const TEXTO_YA_ENVIANDO = 'Ya se está enviando; espera un momento.';

export const TEXTO_CV_SIN_CARTA = 'Este CV no tiene su carta de presentación al lado.';

export const TEXTO_RETOMADA =
  'Ya se estaba preparando el CV de esta candidatura. Puedes ver cómo va en la ficha.';

const CAMPOS: Record<'rutaCvPartida' | 'stack', CampoFormulario> = {
  rutaCvPartida: { nombre: 'El CV de partida', obligatorio: 'Elige el CV del que partir.' },
  stack: { nombre: 'El stack' },
};

/**
 * «Preparar CV y carta» desde la ficha de una candidatura Detectada. Pide a la API lo que propone (CV de
 * partida, stack, con carta y cómo se llamarán los archivos) y lo deja elegido; al preparar, se cierra
 * en cuanto la API la acepta. Si ya había una en marcha (al abrir o con un 409 al pedirla) la retoma.
 * Esc y el clic fuera lo cierran salvo mientras se está pidiendo: se perdería la respuesta
 */
@Component({
  imports: [
    ReactiveFormsModule,
    MatDialogModule,
    MatButtonModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatInputModule,
    MatProgressBarModule,
    MatRadioModule,
    FechaMadridPipe,
  ],
  selector: 'app-dialogo-preparar',
  templateUrl: './dialogo-preparar.html',
})
export class DialogoPreparar {
  private readonly preparaciones = inject(PreparacionesService);
  private readonly sistema = inject(SistemaService);
  private readonly avisos = inject(AvisosService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly elemento = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly titulo = viewChild.required<ElementRef<HTMLElement>>('titulo');
  private readonly dialogRef =
    inject<MatDialogRef<DialogoPreparar, ResultadoPreparar>>(MatDialogRef);

  protected readonly datos = inject<DatosDialogoPreparar>(MAT_DIALOG_DATA);
  protected readonly avisoGasto = AVISO_GASTO_PREPARAR;
  protected readonly avisoGastoAnalisis = AVISO_GASTO;
  protected readonly campos = CAMPOS;
  protected readonly mensajeError = mensajeError;

  protected readonly fase = signal<Fase>('cargando');
  protected readonly opciones = signal<OpcionesPreparacion | null>(null);
  protected readonly errorCarga = signal('');
  /** Un error al preparar que no es de un campo */
  protected readonly errorEnvio = signal<string | null>(null);
  protected readonly preparando = signal(false);
  /** Una vez retomada sin encontrar ninguna activa, la siguiente vez ya no se insiste (evita un bucle) */
  private recargadoTrasRetomar = false;
  /**
   * Cómo estaba la casilla de la carta antes de quitarla por elegir un CV sin la suya, para dejarla igual
   * al volver a uno con carta; null si no está quitada
   */
  private cartaQuitada: boolean | null = null;

  protected readonly formulario = new FormGroup({
    rutaCvPartida: new FormControl<string | null>(null, [obligatorio]),
    stack: new FormControl('', { nonNullable: true, validators: [obligatorio, stackValido] }),
    conCarta: new FormControl(true, { nonNullable: true }),
  });
  private readonly valor = toSignal(
    this.formulario.valueChanges.pipe(map(() => this.formulario.getRawValue())),
    { initialValue: this.formulario.getRawValue() },
  );

  /** Sin análisis del encaje no se prepara, aunque la API dijera que sí */
  protected readonly falta = computed(() => {
    const o = this.opciones();
    if (!o) {
      return null;
    }
    if (!o.encajeAnalizado) {
      return 'encaje';
    }
    return o.puedePreparar ? null : 'motivo';
  });
  /** El CV elegido no tiene su carta al lado: la API no deja pedirla */
  protected readonly cvSinCarta = computed(() => this.sinCarta(this.valor().rutaCvPartida));
  protected readonly textoCvSinCarta = TEXTO_CV_SIN_CARTA;
  protected readonly textoPreparar = computed(() => {
    if (this.preparando()) {
      return 'Enviando…';
    }
    return this.valor().conCarta ? 'Preparar CV y carta' : 'Preparar CV';
  });
  /** Falta el encaje y la ficha puede lanzarlo: es la acción principal del diálogo */
  protected readonly ofrecerAnalizar = computed(
    () =>
      this.fase() === 'lista' &&
      this.falta() === 'encaje' &&
      this.datos.puedeAnalizar &&
      !this.datos.analizando,
  );
  protected readonly puedeEnviar = computed(
    () => this.fase() === 'lista' && this.falta() === null && !this.preparando(),
  );
  protected readonly nombres = computed(() => {
    const o = this.opciones();
    if (!o) {
      return null;
    }
    const { stack, conCarta } = this.valor();
    return nombresElegidos(o.nombresPrevistos, o.stackSugerido, stack.trim(), conCarta);
  });
  protected readonly textoSinAgentes = computed(() => {
    const info = this.sistema.info();
    return info ? motivoSinAgentes(info) : TEXTO_RECHAZADOS;
  });

  constructor() {
    // Se abre con disableClose: Esc y el clic fuera pasan por aquí
    intentosDeCerrar(this.dialogRef)
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.cerrar());
    this.cargar();
  }

  /** El error del CV de partida está a la vista (`touched` no es una signal: se mira al pintar) */
  protected errorCv(): boolean {
    const control = this.formulario.controls.rutaCvPartida;
    return control.touched && control.invalid;
  }

  /** El 400 de `conCarta` (el CV ha perdido su carta desde que se cargaron las opciones) */
  protected errorCarta(): string | null {
    const error: unknown = this.formulario.controls.conCarta.errors?.['servidor'];
    return typeof error === 'string' ? error : null;
  }

  /** Lo que describe la casilla de la carta: por qué no se puede marcar y el error de la API */
  protected describeCarta(): string {
    return [this.cvSinCarta() ? 'nota-carta' : '', this.errorCarta() ? 'error-carta' : '']
      .filter((id) => id !== '')
      .join(' ');
  }

  /**
   * Con un CV sin su carta al lado la casilla se desmarca y no se deja marcar; al volver a uno con carta
   * queda como estaba antes de quitarla (marcada solo si lo estaba). Al cargar y al elegir otro CV
   */
  protected ajustarCarta(): void {
    const control = this.formulario.controls.conCarta;
    if (this.sinCarta(this.formulario.controls.rutaCvPartida.value)) {
      this.cartaQuitada ??= control.value;
      control.setValue(false);
      control.disable();
    } else if (this.cartaQuitada !== null) {
      control.enable();
      control.setValue(this.cartaQuitada);
      this.cartaQuitada = null;
    } else if (this.errorCarta()) {
      // El 400 de `conCarta` era del CV de antes: con otro ya no vale
      control.updateValueAndValidity();
    }
  }

  /** «Reintentar» desaparece con el error: el foco, al título */
  protected reintentarCarga(): void {
    this.cargar();
    this.enfocarTitulo();
  }

  /** Al salir del campo: «.NET» → «NET» */
  protected limpiarStack(): void {
    const control = this.formulario.controls.stack;
    const limpio = limpiarStack(control.value);
    if (limpio !== control.value) {
      control.setValue(limpio);
    }
  }

  private cargar(): void {
    this.fase.set('cargando');
    let recibidas = false;
    this.preparaciones
      .opciones(this.datos.candidaturaId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (opciones) => {
          recibidas = true;
          this.alRecibir(opciones);
        },
        error: (error: ErrorApi) => {
          if (error.estado === 403) {
            this.fase.set('sinAgentes');
          } else {
            this.errorCarga.set(error.mensaje);
            this.fase.set('error');
          }
        },
        // Sin agentes disponibles (o tras un 403) acaba sin emitir: no puede quedarse cargando
        complete: () => {
          if (!recibidas) {
            this.fase.set('sinAgentes');
          }
        },
      });
  }

  protected preparar(): void {
    // También con Intro desde el stack: el botón desactivado no basta para cortarlo
    if (!this.puedeEnviar()) {
      return;
    }
    // Con Intro desde el stack no se sale del campo: se limpia aquí también («.NET» → «NET»)
    this.limpiarStack();
    if (this.formulario.invalid) {
      this.formulario.markAllAsTouched();
      this.elemento.nativeElement
        .querySelector<HTMLElement>('mat-radio-group.ng-invalid input, input.ng-invalid')
        ?.focus();
      return;
    }

    const valor = this.formulario.getRawValue();
    this.preparando.set(true);
    this.errorEnvio.set(null);
    this.formulario.disable();
    let creada = false;
    // Sin cancelar al destruirse: el servicio la registra y la sigue aunque el diálogo ya no esté
    this.preparaciones
      .preparar(this.datos.candidaturaId, {
        rutaCvPartida: valor.rutaCvPartida ?? '',
        stack: valor.stack.trim(),
        conCarta: valor.conCarta,
      })
      .subscribe({
        next: () => {
          creada = true;
          this.dialogRef.close('preparando');
        },
        error: (error: ErrorApi) => this.alFallarPreparar(error),
        complete: () => {
          if (creada) {
            return;
          }
          this.preparando.set(false);
          this.habilitar();
          // Con los agentes disponibles, sin respuesta es que ya hay una petición igual en vuelo
          if (this.preparaciones.disponibles()) {
            this.errorEnvio.set(TEXTO_YA_ENVIANDO);
          } else {
            this.fase.set('sinAgentes');
            this.enfocarTitulo();
          }
        },
      });
  }

  /** El aviso «Analiza primero el encaje»: lo lanza la ficha, que enseña su tarjeta */
  protected analizar(): void {
    this.dialogRef.close('analizar');
  }

  protected cerrar(): void {
    if (!this.preparando()) {
      this.dialogRef.close();
    }
  }

  private alRecibir(opciones: OpcionesPreparacion): void {
    if (opciones.preparacionActivaId !== null) {
      this.retomar();
      return;
    }
    this.cartaQuitada = null;
    this.formulario.controls.conCarta.enable();
    this.formulario.reset({
      rutaCvPartida: opciones.rutaCvSugerida ?? opciones.cvsPartida[0]?.rutaRelativa ?? null,
      stack: opciones.stackSugerido ?? '',
      conCarta: opciones.conCartaSugerida,
    });
    this.opciones.set(opciones);
    this.ajustarCarta();
    this.fase.set('lista');
  }

  private alFallarPreparar(error: ErrorApi): void {
    this.preparando.set(false);
    this.habilitar();
    // Solo el 409 de «ya hay una en marcha»: otro (la oferta ha cambiado de estado…) se enseña con el
    // texto de su código
    if (
      error.estado === 409 &&
      (error.preparacionActivaId != null || error.codigo === 'PreparacionActiva')
    ) {
      this.retomar();
      return;
    }
    if (error.estado === 403) {
      this.fase.set('sinAgentes');
      this.enfocarTitulo();
      return;
    }
    const sueltos = aplicarErroresServidor(this.formulario, error.errores);
    if (Object.keys(error.errores).length === 0 || sueltos.length > 0) {
      this.errorEnvio.set(sueltos.length > 0 ? sueltos.join(' ') : textoErrorPreparacion(error));
    }
  }

  /** Tras enviar: todo se puede tocar otra vez menos la carta si el CV elegido no la tiene */
  private habilitar(): void {
    this.formulario.enable();
    if (this.cartaQuitada !== null) {
      this.formulario.controls.conCarta.disable();
    }
  }

  private sinCarta(ruta: string | null): boolean {
    return this.opciones()?.cvsPartida.find((cv) => cv.rutaRelativa === ruta)?.tieneCarta === false;
  }

  /**
   * Ya hay una en marcha (solo puede haber una por candidatura): se piden las de la candidatura para que
   * el servicio la siga y la ficha la enseñe
   */
  private retomar(): void {
    this.fase.set('retomando');
    this.preparando.set(true);
    this.enfocarTitulo();
    this.preparaciones.cargarDeCandidatura(this.datos.candidaturaId).subscribe({
      next: (lista) => {
        if (lista.some((p) => p.activa)) {
          this.avisos.exito(TEXTO_RETOMADA);
          this.dialogRef.close('preparando');
          return;
        }
        // Ya ha terminado (o no se ha podido pedir la lista): se vuelve a mirar qué se puede hacer
        this.preparando.set(false);
        if (this.recargadoTrasRetomar) {
          this.errorCarga.set(
            'No se encuentra la preparación en marcha. Vuelve a probar en un momento.',
          );
          this.fase.set('error');
          return;
        }
        this.recargadoTrasRetomar = true;
        this.cargar();
      },
      error: (error: ErrorApi) => {
        this.avisos.error(error.mensaje);
        this.dialogRef.close();
      },
    });
  }

  /** El botón Preparar desaparece con la fase: sin esto el foco caería fuera del diálogo */
  private enfocarTitulo(): void {
    afterNextRender(() => this.titulo().nativeElement.focus(), { injector: this.injector });
  }
}

/** Abre el diálogo de preparar. Emite lo que tiene que hacer la ficha o undefined si se cierra sin más */
export function abrirDialogoPreparar(
  dialog: MatDialog,
  datos: DatosDialogoPreparar,
): Observable<ResultadoPreparar | undefined> {
  return dialog
    .open<DialogoPreparar, DatosDialogoPreparar, ResultadoPreparar>(DialogoPreparar, {
      data: datos,
      // Al título: mientras carga no hay otra cosa y en el móvil un campo con el foco sacaría el teclado
      autoFocus: 'first-heading',
      width: '36rem',
      maxWidth: '95vw',
      disableClose: true,
    })
    .afterClosed();
}
