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
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, FormGroupDirective, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { map } from 'rxjs';
import { ErrorApi } from '../../../core/interfaces/error-api.interface';
import { AvisosService } from '../../../shared/services/avisos.service';
import {
  aplicarErroresServidor,
  mensajeError,
  obligatorio,
} from '../../../shared/utils/validadores';
import { CandidaturaDetalle } from '../../interfaces/candidatura.interface';
import { CandidaturasService } from '../../services/candidaturas.service';
import { CAMPO_TEXTO_OFERTA, MAXIMO_TEXTO_OFERTA } from '../../utils/campos-candidatura';

/** A partir de aquí sale el contador «N de 20 000» */
export const AVISO_LARGO_DESDE = 18000;
/** Con más líneas o caracteres que esto, el texto guardado sale plegado con «Ver todo» */
const LINEAS_PLEGADO = 6;
const CARACTERES_PLEGADO = 500;

export const MENSAJE_DEMASIADO_GRANDE =
  'El texto es demasiado grande para enviarlo: pega solo el de la oferta (máximo 20 000 caracteres).';

/** «20 000», con el espacio de los miles como en los mensajes de la API */
function conMiles(n: number): string {
  return String(n).replace(/\B(?=(\d{3})+(?!\d))/g, ' ');
}

/**
 * El texto de la oferta pegado a mano, para cuando la app no puede leerla (LinkedIn pide iniciar sesión):
 * el análisis del encaje lo usa en su lugar. Sin texto, un campo para pegarlo; con él, el texto plegado
 * con Editar y Quitar. Guarda con la versión de la ficha que se ve y la deja al día con la respuesta,
 * para que el siguiente «Editar» de la ficha no dé 409.
 */
@Component({
  imports: [ReactiveFormsModule, MatButtonModule, MatFormFieldModule, MatInputModule],
  selector: 'app-panel-texto-oferta',
  templateUrl: './panel-texto-oferta.html',
})
export class PanelTextoOferta {
  private readonly candidaturasService = inject(CandidaturasService);
  private readonly avisos = inject(AvisosService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly titulo = viewChild.required<ElementRef<HTMLElement>>('titulo');
  private readonly campo = viewChild<ElementRef<HTMLTextAreaElement>>('campo');
  private readonly botonEditar = viewChild('botonEditar', { read: ElementRef<HTMLElement> });
  private readonly avisoConflicto = viewChild<ElementRef<HTMLElement>>('avisoConflicto');
  private readonly directiva = viewChild(FormGroupDirective);

  readonly candidatura = input.required<CandidaturaDetalle>();

  // Aparte: la ficha se vuelve a leer a menudo (un análisis, otra pestaña) y eso no debe borrar lo escrito
  private readonly idFicha = computed(() => this.candidatura().id);
  protected readonly texto = computed(() => this.candidatura().textoOferta);
  /** Se ha pulsado Editar; al pasar a otra ficha, no */
  protected readonly editando = linkedSignal({
    source: this.idFicha,
    computation: () => false,
  });
  protected readonly verFormulario = computed(() => this.texto() === null || this.editando());

  protected readonly largoParaPlegar = computed(() => {
    const t = this.texto() ?? '';
    return t.length > CARACTERES_PLEGADO || t.split('\n').length > LINEAS_PLEGADO;
  });
  /** «Ver todo»: vuelve a plegarse si el texto cambia */
  protected readonly desplegado = linkedSignal({ source: this.texto, computation: () => false });

  protected readonly guardando = signal(false);
  /**
   * El 409: la ficha ha cambiado desde que se leyó. Mientras dure no se guarda (daría otro 409); se va sola
   * en cuanto llega la ficha nueva
   */
  protected readonly conflicto = linkedSignal({
    source: () => this.candidatura().fechaUltimoCambio,
    computation: () => false,
  });

  protected readonly formulario = new FormGroup({
    textoOferta: new FormControl('', { nonNullable: true, validators: [obligatorio] }),
  });
  private readonly largo = toSignal(
    this.formulario.controls.textoOferta.valueChanges.pipe(map((v) => v.length)),
    { initialValue: 0 },
  );
  protected readonly verContador = computed(() => this.largo() >= AVISO_LARGO_DESDE);
  protected readonly pasaDelMaximo = computed(() => this.largo() > MAXIMO_TEXTO_OFERTA);
  protected readonly contador = computed(
    () => `${conMiles(this.largo())} de ${conMiles(MAXIMO_TEXTO_OFERTA)}`,
  );
  protected readonly mensajeError = mensajeError;
  protected readonly campoTexto = CAMPO_TEXTO_OFERTA;

  constructor() {
    // Lo escrito es de esta ficha: en otra se empieza en blanco
    effect(() => {
      void this.idFicha();
      untracked(() => this.vaciar());
    });
  }

  protected editar(): void {
    this.formulario.reset({ textoOferta: this.texto() ?? '' });
    this.editando.set(true);
    // El botón desaparece: el foco pasa al campo, donde se va a escribir
    this.despues(() => this.campo()?.nativeElement.focus());
  }

  protected cancelar(): void {
    this.editando.set(false);
    this.vaciar();
    this.despues(() => this.botonEditar()?.nativeElement.focus());
  }

  protected guardar(): void {
    if (this.guardando() || this.conflicto()) {
      return;
    }
    if (this.formulario.invalid) {
      this.formulario.markAllAsTouched();
      this.campo()?.nativeElement.focus();
      return;
    }
    this.enviar(this.formulario.getRawValue().textoOferta, 'Texto de la oferta guardado.');
  }

  protected quitar(): void {
    if (!this.guardando() && !this.conflicto()) {
      this.enviar(null, 'Texto de la oferta quitado.');
    }
  }

  /** Tras el 409: vuelve a leer la ficha; lo pegado se queda en el campo para guardarlo después */
  protected recargar(): void {
    this.candidaturasService.cargarDetalle(this.idFicha());
    // El aviso desaparece al llegar la ficha nueva: el foco no puede quedarse en él
    (this.campo() ?? this.titulo()).nativeElement.focus({ preventScroll: true });
  }

  private enviar(textoOferta: string | null, aviso: string): void {
    const c = this.candidatura();
    this.guardando.set(true);
    // Sin cancelar al destruirse: salir de la ficha no debe perder lo que ya se está guardando
    this.candidaturasService
      .guardarTextoOferta(c.id, { textoOferta, fechaUltimoCambioLeida: c.fechaUltimoCambio })
      .subscribe({
        next: () => {
          this.guardando.set(false);
          this.avisos.exito(aviso);
          if (this.destroyRef.destroyed || this.candidatura().id !== c.id) {
            return;
          }
          this.editando.set(false);
          this.vaciar();
          // Lo pulsado (Guardar o Quitar) ya no está: el foco, al título del bloque
          this.despues(() => this.titulo().nativeElement.focus({ preventScroll: true }));
        },
        error: (error: ErrorApi) => this.alFallar(error, c.id),
      });
  }

  private alFallar(error: ErrorApi, id: number): void {
    this.guardando.set(false);
    if (this.destroyRef.destroyed || this.candidatura().id !== id) {
      this.avisos.error(error.mensaje);
      return;
    }
    // Al quitar no hay campo a la vista: el error va al aviso
    const enCampo = this.verFormulario();
    if (error.estado === 409) {
      this.conflicto.set(true);
      this.despues(() => this.avisoConflicto()?.nativeElement.focus());
    } else if (error.estado === 413 && enCampo) {
      this.errorEnCampo({ textoOferta: [MENSAJE_DEMASIADO_GRANDE] });
    } else if (error.errores['textoOferta'] && enCampo) {
      this.errorEnCampo(error.errores);
    } else {
      this.avisos.error(error.estado === 413 ? MENSAJE_DEMASIADO_GRANDE : error.mensaje);
    }
  }

  private errorEnCampo(errores: Record<string, string[]>): void {
    aplicarErroresServidor(this.formulario, errores);
    this.campo()?.nativeElement.focus();
  }

  /** resetForm() (y no reset()) quita también el «enviado»: si no, sale «obligatorio» al vaciarlo */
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
