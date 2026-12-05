import { NgTemplateOutlet } from '@angular/common';
import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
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
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import {
  FormControl,
  FormGroup,
  FormGroupDirective,
  ReactiveFormsModule,
  ValidatorFn,
} from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { ErrorApi } from '../../../core/interfaces/error-api.interface';
import { AvisosService } from '../../../shared/services/avisos.service';
import { aplicarErroresServidor, mensajeError } from '../../../shared/utils/validadores';
import { CandidaturaDetalle } from '../../interfaces/candidatura.interface';
import { CandidaturasService } from '../../services/candidaturas.service';
import { CAMPO_TEXTO_OFERTA, MAXIMO_TEXTO_OFERTA } from '../../utils/campos-candidatura';

/** A partir de aquí sale el contador «N de 20 000» */
export const AVISO_LARGO_DESDE = 18000;
/** Con más líneas o caracteres que esto, el texto guardado sale plegado con «Ver todo» */
const LINEAS_PLEGADO = 6;
const CARACTERES_PLEGADO = 500;

/** El 413 (más de 1 MB): el mismo texto que el 400 de la API por pasar del máximo */
export const MENSAJE_DEMASIADO_LARGO =
  'El texto es demasiado largo: pega solo el anuncio, sin el resto de la página (máximo 20 000 caracteres).';
const VACIO = 'Pega el texto de la oferta antes de guardar.';
const VACIO_AL_EDITAR =
  'El campo está vacío. Para borrar el texto, pulsa «Cancelar» y luego «Quitar».';
/** El 409 llega cuando la ficha ya se ha vuelto a leer: no hay nada que recargar, solo repetir */
const YA_CAMBIADA = {
  guardar:
    'No se ha guardado: la candidatura acababa de cambiar. Vuelve a pulsar «Guardar el texto».',
  quitar:
    'No se ha quitado: la candidatura acababa de cambiar. Si sigue haciendo falta, vuelve a pulsar «Quitar».',
};

type Operacion = 'guardar' | 'quitar';

/** «20 000», con el espacio de los miles como en los mensajes de la API */
function conMiles(n: number): string {
  return String(n).replace(/\B(?=(\d{3})+(?!\d))/g, ' ');
}

function largoParaPlegar(texto: string | null): boolean {
  const t = texto ?? '';
  return t.length > CARACTERES_PLEGADO || t.split('\n').length > LINEAS_PLEGADO;
}

/**
 * El texto de la oferta pegado a mano, para cuando la app no puede leerla (LinkedIn pide iniciar sesión):
 * el análisis del encaje y la preparación lo usan en su lugar. Sin texto, plegado con «Pegar el texto de
 * la oferta»; con él, el texto plegado con Editar y Quitar (que se puede deshacer). Guarda con la versión
 * de la ficha que se ve y la deja al día con la respuesta, para que el siguiente «Editar» no dé 409.
 * Al guardar emite `guardado` y quien lo usa da el aviso (la ficha sabe si se puede analizar).
 */
@Component({
  imports: [
    NgTemplateOutlet,
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
  ],
  selector: 'app-panel-texto-oferta',
  templateUrl: './panel-texto-oferta.html',
})
export class PanelTextoOferta {
  private readonly candidaturasService = inject(CandidaturasService);
  private readonly avisos = inject(AvisosService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly titulo = viewChild<ElementRef<HTMLElement>>('titulo');
  private readonly campo = viewChild<ElementRef<HTMLTextAreaElement>>('campo');
  private readonly botonEditar = viewChild('botonEditar', { read: ElementRef<HTMLElement> });
  private readonly botonPegar = viewChild('botonPegar', { read: ElementRef<HTMLElement> });
  private readonly avisoConflicto = viewChild<ElementRef<HTMLElement>>('avisoConflicto');
  private readonly directiva = viewChild(FormGroupDirective);

  readonly candidatura = input.required<CandidaturaDetalle>();
  /** Descartada o cerrada: sin texto, el bloque no sale (no se va a analizar) */
  readonly fueraDelProceso = input(false);

  readonly guardado = output<void>();

  // Aparte: la ficha se vuelve a leer a menudo (un análisis, otra pestaña) y eso no debe borrar lo escrito
  private readonly idFicha = computed(() => this.candidatura().id);
  protected readonly texto = computed(() => this.candidatura().textoOferta);

  /**
   * El campo a la vista. Solo lo cierran Guardar, Cancelar o pasar a otra ficha: un texto que llegue del
   * servidor (otra pestaña, una recarga tras un 409) no se lleva lo que se está pegando
   */
  protected readonly abierto = linkedSignal({ source: this.idFicha, computation: () => false });
  /** El texto guardado cuando se abrió el campo: si cambia mientras tanto, se avisa */
  private readonly textoAlAbrir = signal<string | null>(null);
  /** Quitado desde aquí: aunque esté descartada, el bloque sigue (para deshacer o volver a pegarlo) */
  private readonly quitadoAqui = linkedSignal({ source: this.idFicha, computation: () => false });
  protected readonly visible = computed(
    () => this.texto() !== null || this.abierto() || !this.fueraDelProceso() || this.quitadoAqui(),
  );

  protected readonly plegable = computed(() => largoParaPlegar(this.texto()));
  /** «Ver todo»: vuelve a plegarse si el texto cambia */
  protected readonly desplegado = linkedSignal({ source: this.texto, computation: () => false });

  protected readonly guardando = signal(false);
  protected readonly quitando = signal(false);

  /**
   * El 409, con la versión que se mandó. El aviso solo vale mientras la ficha siga en esa versión: si ya
   * ha llegado otra (antes o después del 409), se va solo
   */
  private readonly enConflicto = linkedSignal<number, { version: string; al: Operacion } | null>({
    source: this.idFicha,
    computation: () => null,
  });
  protected readonly conflicto = computed(() => {
    const e = this.enConflicto();
    return e !== null && e.version === this.candidatura().fechaUltimoCambio ? e.al : null;
  });

  // Con texto guardado, vaciar el campo no lo borra: se explica cómo hacerlo (si ya no hay, no)
  private conTextoGuardado = false;
  private readonly noVacio: ValidatorFn = (control) =>
    String(control.value ?? '').trim() === ''
      ? { vacio: this.conTextoGuardado ? VACIO_AL_EDITAR : VACIO }
      : null;

  protected readonly formulario = new FormGroup({
    textoOferta: new FormControl('', { nonNullable: true, validators: [this.noVacio] }),
  });
  private readonly borrador = toSignal(this.formulario.controls.textoOferta.valueChanges, {
    initialValue: '',
  });

  /** Mientras se pegaba, se ha guardado otro texto (otra pestaña): guardar este lo reemplaza */
  protected readonly otroGuardado = computed(() => {
    const t = this.texto();
    return (
      this.abierto() && t !== null && t !== this.textoAlAbrir() && t !== this.borrador().trim()
    );
  });
  protected readonly verGuardado = linkedSignal({ source: this.texto, computation: () => false });

  private readonly largo = computed(() => this.borrador().length);
  protected readonly verContador = computed(() => this.largo() >= AVISO_LARGO_DESDE);
  protected readonly pasaDelMaximo = computed(() => this.largo() > MAXIMO_TEXTO_OFERTA);
  protected readonly contador = computed(() => {
    const base = `${conMiles(this.largo())} de ${conMiles(MAXIMO_TEXTO_OFERTA)}`;
    return this.pasaDelMaximo()
      ? `${base} · sobran ${conMiles(this.largo() - MAXIMO_TEXTO_OFERTA)}`
      : base;
  });
  protected readonly mensajeError = mensajeError;
  protected readonly campoTexto = CAMPO_TEXTO_OFERTA;

  constructor() {
    // Lo escrito es de esta ficha: en otra se empieza en blanco
    effect(() => {
      void this.idFicha();
      untracked(() => this.vaciar());
    });
  }

  /** «Pegar el texto de la oferta» o «Editar»: el campo, con el foco dentro */
  protected abrir(): void {
    const texto = this.texto();
    this.textoAlAbrir.set(texto);
    this.formulario.reset({ textoOferta: texto ?? '' });
    this.abierto.set(true);
    this.despues(() => this.campo()?.nativeElement.focus());
  }

  /** Desde fuera (el análisis no pudo leer la oferta): el bloque a la vista y el campo abierto */
  pegarDesdeFuera(): void {
    if (!this.abierto()) {
      this.abrir();
    } else {
      this.despues(() => this.campo()?.nativeElement.focus());
    }
    // jsdom no implementa scrollIntoView
    this.despues(() => this.campo()?.nativeElement.scrollIntoView?.({ block: 'center' }));
  }

  protected cancelar(): void {
    // El aviso de un 409 al guardar pide volver a pulsar «Guardar el texto», que ya no está
    if (this.enConflicto()?.al === 'guardar') {
      this.enConflicto.set(null);
    }
    this.abierto.set(false);
    this.vaciar();
    this.despues(() =>
      (this.botonEditar() ?? this.botonPegar() ?? this.titulo())?.nativeElement.focus(),
    );
  }

  protected guardar(): void {
    if (this.ocupado() || this.conflicto()) {
      return;
    }
    // El mensaje de vacío depende de si aún hay texto guardado, que puede haber cambiado
    this.conTextoGuardado = this.texto() !== null;
    this.formulario.controls.textoOferta.updateValueAndValidity({ emitEvent: false });
    if (this.formulario.invalid) {
      this.formulario.markAllAsTouched();
      this.campo()?.nativeElement.focus();
      return;
    }
    const c = this.candidatura();
    this.guardando.set(true);
    // Sin cancelar al destruirse: salir de la ficha no debe perder lo que ya se está guardando
    this.candidaturasService
      .guardarTextoOferta(c.id, {
        textoOferta: this.formulario.getRawValue().textoOferta,
        fechaUltimoCambioLeida: c.fechaUltimoCambio,
      })
      .subscribe({
        next: () => {
          this.guardando.set(false);
          if (!this.sigueEn(c.id)) {
            this.avisos.exito('Texto de la oferta guardado.');
            return;
          }
          this.abierto.set(false);
          this.vaciar();
          this.guardado.emit();
          // Lo pulsado ya no está: el foco, al título del bloque
          this.enfocarTitulo();
        },
        error: (error: ErrorApi) => {
          this.guardando.set(false);
          this.alFallar(error, c, 'guardar');
        },
      });
  }

  protected quitar(): void {
    const c = this.candidatura();
    const anterior = c.textoOferta;
    if (this.ocupado() || this.conflicto() || anterior === null) {
      return;
    }
    this.quitando.set(true);
    this.candidaturasService
      .guardarTextoOferta(c.id, { textoOferta: null, fechaUltimoCambioLeida: c.fechaUltimoCambio })
      .subscribe({
        next: (detalle) => {
          this.quitando.set(false);
          this.avisos.deshacible('Texto de la oferta quitado.', () =>
            this.deshacerQuitar(detalle, anterior),
          );
          if (this.sigueEn(c.id)) {
            this.quitadoAqui.set(true);
            this.enfocarTitulo();
          }
        },
        error: (error: ErrorApi) => {
          this.quitando.set(false);
          this.alFallar(error, c, 'quitar');
        },
      });
  }

  /** Tras el 409: vuelve a leer la ficha; lo pegado se queda en el campo para guardarlo después */
  protected recargar(): void {
    const al = this.conflicto();
    this.candidaturasService.cargarDetalle(this.idFicha());
    // El aviso desaparece al llegar la ficha nueva: el foco no puede quedarse en él
    const destino = al === 'guardar' ? (this.campo() ?? this.titulo()) : this.titulo();
    destino?.nativeElement.focus({ preventScroll: true });
  }

  /** «Deshacer» (o Ctrl+Z): vuelve a guardar el texto quitado, con la versión que dejó el quitarlo */
  private deshacerQuitar(detalle: CandidaturaDetalle, anterior: string): boolean {
    if (this.ocupado()) {
      return false;
    }
    this.guardando.set(true);
    this.candidaturasService
      .guardarTextoOferta(detalle.id, {
        textoOferta: anterior,
        fechaUltimoCambioLeida: detalle.fechaUltimoCambio,
      })
      .subscribe({
        next: () => {
          this.guardando.set(false);
          this.avisos.exito('Texto de la oferta recuperado.');
        },
        error: (error: ErrorApi) => {
          this.guardando.set(false);
          this.avisos.error(
            error.estado === 409
              ? 'No se ha podido deshacer: la candidatura ha cambiado después de quitarlo.'
              : error.mensaje,
          );
        },
      });
    return true;
  }

  private alFallar(error: ErrorApi, c: CandidaturaDetalle, al: Operacion): void {
    if (!this.sigueEn(c.id)) {
      this.avisos.error(error.mensaje);
      return;
    }
    // Al quitar no hay campo a la vista: el error va al aviso
    const enCampo = al === 'guardar' && this.abierto();
    if (error.estado === 409) {
      if (this.candidatura().fechaUltimoCambio === c.fechaUltimoCambio) {
        this.enConflicto.set({ version: c.fechaUltimoCambio, al });
        this.despues(() => this.avisoConflicto()?.nativeElement.focus());
      } else {
        this.avisos.error(YA_CAMBIADA[al]);
      }
    } else if (error.estado === 413 && enCampo) {
      this.errorEnCampo({ textoOferta: [MENSAJE_DEMASIADO_LARGO] });
    } else if (error.errores['textoOferta'] && enCampo) {
      this.errorEnCampo(error.errores);
    } else {
      this.avisos.error(error.estado === 413 ? MENSAJE_DEMASIADO_LARGO : error.mensaje);
    }
  }

  private errorEnCampo(errores: Record<string, string[]>): void {
    aplicarErroresServidor(this.formulario, errores);
    this.campo()?.nativeElement.focus();
  }

  private ocupado(): boolean {
    return this.guardando() || this.quitando();
  }

  private sigueEn(id: number): boolean {
    return !this.destroyRef.destroyed && this.idFicha() === id;
  }

  private enfocarTitulo(): void {
    this.despues(() => this.titulo()?.nativeElement.focus({ preventScroll: true }));
  }

  /** resetForm() (y no reset()) quita también el «enviado»: si no, sale el error de vacío al vaciarlo */
  private vaciar(): void {
    const directiva = this.directiva();
    if (directiva) {
      directiva.resetForm({ textoOferta: '' });
    } else {
      this.formulario.reset({ textoOferta: '' });
    }
  }

  private despues(accion: () => void): void {
    afterNextRender(accion, { injector: this.injector });
  }
}
