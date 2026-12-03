import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  Injector,
  input,
  OnInit,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { AbstractControl, FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { ErrorStateMatcher } from '@angular/material/core';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { filter } from 'rxjs';
import { ErrorApi } from '../../../core/interfaces/error-api.interface';
import { confirmar } from '../../../shared/components/dialogo-confirmacion/dialogo-confirmacion';
import { TextoMarkdown } from '../../../shared/components/texto-markdown/texto-markdown';
import { AvisosService } from '../../../shared/services/avisos.service';
import { aplicarErroresServidor, mensajeError } from '../../../shared/utils/validadores';
import { CODIGOS_PERFIL, SeccionPerfil } from '../../interfaces/perfil.interface';
import { PerfilService } from '../../services/perfil.service';
import { MAXIMO_CARACTERES_SECCION, validarSeccionPerfil } from '../../utils/validar-seccion';

/** Con punto de millares también en 1.234 (Intl en español no lo pone hasta 10.000), como en «20.000» */
function conMillares(numero: number): string {
  return String(numero).replace(/\B(?=(\d{3})+$)/g, '.');
}

/** El error se ve al escribir (no hace falta salir del cuadro): así se corrige la línea a la vez */
const ERROR_AL_ESCRIBIR: ErrorStateMatcher = {
  isErrorState: (control: AbstractControl | null) =>
    !!control && control.invalid && (control.dirty || control.touched),
};

/**
 * Edita el cuerpo de una sección del perfil (sin su título) con la vista previa debajo. Guarda con
 * el hash del perfil leído; si la API dice que no se ha podido, lo escrito se queda para volver a
 * probar. Cancelar o Esc preguntan antes de perder cambios. Avisa con `cerrar` al guardar o cancelar.
 */
@Component({
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    TextoMarkdown,
  ],
  selector: 'app-editor-seccion',
  templateUrl: './editor-seccion.html',
  host: { class: 'block', '(keydown.escape)': 'alPulsarEscape($event)' },
})
export class EditorSeccion implements OnInit {
  private readonly perfilService = inject(PerfilService);
  private readonly avisos = inject(AvisosService);
  private readonly dialog = inject(MatDialog);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly elemento = inject<ElementRef<HTMLElement>>(ElementRef);

  /** Posición de la sección en el perfil (desde 0) */
  readonly indice = input.required<number>();
  /** La sección como está ahora en el perfil (cambia si se vuelve a leer mientras se edita) */
  readonly seccion = input.required<SeccionPerfil>();
  /** El hash del perfil leído, que la API pide para saber que no ha cambiado */
  readonly hash = input.required<string>();

  /** Se ha guardado o se ha cancelado: quien lo usa cierra el editor */
  readonly cerrar = output<void>();

  protected readonly formulario = new FormGroup({
    markdown: new FormControl('', { nonNullable: true, validators: [validarSeccionPerfil] }),
  });
  protected readonly errorAlEscribir = ERROR_AL_ESCRIBIR;
  protected readonly mensajeError = mensajeError;
  protected readonly campo = { nombre: 'El texto de la sección' };
  protected readonly maximo = conMillares(MAXIMO_CARACTERES_SECCION);

  /** La sección como estaba al empezar a editarla */
  private readonly inicio = signal<SeccionPerfil | null>(null);

  protected readonly texto = toSignal(this.formulario.controls.markdown.valueChanges, {
    initialValue: '',
  });
  protected readonly caracteres = computed(() => conMillares(this.texto().length));

  protected readonly guardando = signal(false);
  /** Lo que ha dicho la API al no poder guardar (salvo los errores del propio texto, que van en el campo) */
  protected readonly error = signal<string | null>(null);

  /** Al volver a leer el perfil (ha cambiado fuera), esta sección ya no es la que se empezó a editar */
  protected readonly cambiadaFuera = computed(() => {
    const inicio = this.inicio();
    return inicio !== null && this.seccion().markdown !== inicio.markdown;
  });
  /** En su sitio hay ahora otra sección: guardar daría error, solo queda copiar lo escrito */
  protected readonly fueraDeSitio = computed(() => {
    const inicio = this.inicio();
    return inicio !== null && this.seccion().titulo !== inicio.titulo;
  });
  /** Mientras guarda, o mientras vuelve a leer el perfil (el hash aún es el viejo) */
  protected readonly ocupado = computed(
    () => this.guardando() || this.perfilService.cargando() || this.fueraDeSitio(),
  );

  ngOnInit(): void {
    const seccion = this.seccion();
    this.inicio.set(seccion);
    this.formulario.controls.markdown.setValue(seccion.markdown);
    afterNextRender(() => this.cuadroDeTexto()?.focus(), { injector: this.injector });
  }

  /** Hay algo escrito que se perdería al salir (mientras guarda, no: lo guardado sigue adelante) */
  hayCambiosSinGuardar(): boolean {
    return !this.guardando() && this.tieneCambios();
  }

  protected guardar(): void {
    const inicio = this.inicio();
    if (this.ocupado() || inicio === null) {
      return;
    }
    const control = this.formulario.controls.markdown;
    if (control.invalid) {
      control.markAsTouched();
      this.cuadroDeTexto()?.focus();
      return;
    }
    if (!this.tieneCambios()) {
      this.cerrar.emit();
      return;
    }

    this.guardando.set(true);
    this.error.set(null);
    // Sin cancelar al destruirse: un guardado empezado se termina aunque se salga de la página
    this.perfilService
      .guardarSeccion(this.indice(), {
        hash: this.hash(),
        titulo: inicio.titulo,
        markdown: control.value,
      })
      .subscribe({
        next: (perfil) => {
          this.guardando.set(false);
          // Con aviso, ya lo enseña la página: «guardada» a secas lo contradiría
          if (!perfil.aviso) {
            this.avisos.exito('Sección guardada.');
          }
          if (!this.destroyRef.destroyed) {
            this.cerrar.emit();
          }
        },
        error: (error: ErrorApi) => this.alFallar(error),
      });
  }

  protected cancelar(): void {
    if (this.guardando()) {
      return;
    }
    if (!this.tieneCambios()) {
      this.cerrar.emit();
      return;
    }
    confirmar(this.dialog, {
      titulo: '¿Descartar los cambios?',
      mensaje: `Lo que has cambiado en «${this.inicio()?.titulo}» se perderá.`,
      confirmar: 'Descartar',
    })
      .pipe(filter(Boolean), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.cerrar.emit());
  }

  protected alPulsarEscape(evento: Event): void {
    if (evento.defaultPrevented) {
      return;
    }
    evento.preventDefault();
    this.cancelar();
  }

  private alFallar(error: ErrorApi): void {
    this.guardando.set(false);
    if (this.destroyRef.destroyed) {
      this.avisos.error(error.mensaje);
      return;
    }
    // Sí se ha guardado: el servicio vuelve a leer el perfil y la página enseña el mensaje
    if (error.codigo === CODIGOS_PERFIL.guardadoSinComprobar) {
      this.cerrar.emit();
      return;
    }

    const sueltos = aplicarErroresServidor(this.formulario, error.errores);
    const enElCampo = Object.keys(error.errores).length > 0 && sueltos.length === 0;
    this.error.set(enElCampo ? null : sueltos.length > 0 ? sueltos.join(' ') : error.mensaje);
    afterNextRender(
      () =>
        (enElCampo
          ? this.cuadroDeTexto()
          : this.elemento.nativeElement.querySelector<HTMLElement>('[data-error-guardar]')
        )?.focus(),
      { injector: this.injector },
    );
  }

  private tieneCambios(): boolean {
    return this.texto() !== (this.inicio()?.markdown ?? '');
  }

  private cuadroDeTexto(): HTMLTextAreaElement | null {
    return this.elemento.nativeElement.querySelector('textarea');
  }
}
