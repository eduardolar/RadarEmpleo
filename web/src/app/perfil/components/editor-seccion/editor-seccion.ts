import { TextFieldModule } from '@angular/cdk/text-field';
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
import { finalize } from 'rxjs';
import { ErrorApi } from '../../../core/interfaces/error-api.interface';
import {
  confirmar,
  DatosConfirmacion,
} from '../../../shared/components/dialogo-confirmacion/dialogo-confirmacion';
import { TextoMarkdown } from '../../../shared/components/texto-markdown/texto-markdown';
import { AvisosService } from '../../../shared/services/avisos.service';
import { aplicarErroresServidor, mensajeError } from '../../../shared/utils/validadores';
import { BorradorSeccion, CODIGOS_PERFIL, SeccionPerfil } from '../../interfaces/perfil.interface';
import { PerfilService } from '../../services/perfil.service';
import {
  MAXIMO_CARACTERES_SECCION,
  principioLineaConProblema,
  validarSeccionPerfil,
} from '../../utils/validar-seccion';

/** Con punto de millares también en 1.234 (Intl en español no lo pone hasta 10.000), como en «20.000» */
function conMillares(numero: number): string {
  return String(numero).replace(/\B(?=(\d{3})+$)/g, '.');
}

/** El error se ve al escribir (no hace falta salir del cuadro): así se corrige la línea a la vez */
const ERROR_AL_ESCRIBIR: ErrorStateMatcher = {
  isErrorState: (control: AbstractControl | null) =>
    !!control && control.invalid && (control.dirty || control.touched),
};

/** Tras un «el perfil ha cambiado» en el que esta sección sigue igual: lo escrito vale tal cual */
const PERFIL_CAMBIADO_SECCION_IGUAL =
  'Mientras escribías, el perfil ha cambiado fuera de la app. Ya tienes la versión nueva y tu texto sigue aquí: pulsa «Guardar» otra vez.';

interface ErrorGuardar {
  mensaje: string;
  codigo?: string;
}

/**
 * Edita el cuerpo de una sección del perfil (sin su título) con la vista previa debajo. Guarda con
 * el hash del perfil leído; si la API dice que no se ha podido, lo escrito se queda para volver a
 * probar. Lo escrito va también al borrador del servicio, así no se pierde si el editor desaparece
 * (la sección cambia de sitio al volver a leer el perfil, o se sale mientras guarda y falla).
 * Cancelar o Esc preguntan antes de perder cambios. Avisa con `cerrar` al guardar o cancelar.
 */
@Component({
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    TextFieldModule,
    TextoMarkdown,
  ],
  selector: 'app-editor-seccion',
  templateUrl: './editor-seccion.html',
  host: {
    class: 'block',
    '(keydown.escape)': 'alPulsarEscape($event)',
    '(keydown.control.enter)': 'atajoGuardar($event)',
    '(keydown.meta.enter)': 'atajoGuardar($event)',
    '(keydown.control.s)': 'atajoGuardar($event)',
    '(keydown.meta.s)': 'atajoGuardar($event)',
  },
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
  /**
   * La sección que hay ahora en esa posición (cambia si se vuelve a leer el perfil mientras se
   * edita), o null si el perfil ya no tiene tantas secciones
   */
  readonly seccion = input.required<SeccionPerfil | null>();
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

  /** La sección como estaba al empezar a editarla (su título es el que se enseña y se manda) */
  protected readonly inicio = signal<SeccionPerfil>({ titulo: '', markdown: '' });

  protected readonly texto = toSignal(this.formulario.controls.markdown.valueChanges, {
    initialValue: '',
  });
  protected readonly caracteres = computed(() => conMillares(this.texto().length));
  /** Para encontrar la línea del error sin contar (el texto del error es el mismo que el de la API) */
  protected readonly principioLineaMala = computed(() => principioLineaConProblema(this.texto()));

  protected readonly guardando = signal(false);
  private readonly error = signal<ErrorGuardar | null>(null);
  /** Qué ha pasado al copiar el texto (cuando la sección ya no está en su sitio) */
  protected readonly copiado = signal<string | null>(null);
  /** Hay un diálogo de confirmación abierto: otro Esc o clic no abre un segundo */
  private confirmando = false;

  /** En su sitio ya no está esta sección: guardar daría error, solo queda copiar lo escrito */
  protected readonly fueraDeSitio = computed(() => this.seccion()?.titulo !== this.inicio().titulo);
  /** Al volver a leer el perfil, el cuerpo de esta sección ya no es el que se empezó a editar */
  protected readonly cambiadaFuera = computed(
    () => !this.fueraDeSitio() && this.seccion()?.markdown !== this.inicio().markdown,
  );
  /** Mientras vuelve a leer el perfil, el hash aún es el viejo: guardar daría otro 409 */
  private readonly actualizando = this.perfilService.cargando;
  /** Lo que ha dicho la API al no poder guardar (salvo los errores del propio texto, que van en el campo) */
  protected readonly mensajeGuardar = computed(() => {
    const error = this.error();
    // Hasta tener la versión nueva vale el de la API («Vuelvo a leerlo»)
    if (
      error?.codigo === CODIGOS_PERFIL.cambiado &&
      !this.actualizando() &&
      !this.cambiadaFuera()
    ) {
      return PERFIL_CAMBIADO_SECCION_IGUAL;
    }
    return error?.mensaje ?? null;
  });
  protected readonly ocupado = computed(
    () => this.guardando() || this.actualizando() || this.fueraDeSitio(),
  );
  protected readonly textoGuardar = computed(() =>
    this.guardando() ? 'Guardando…' : this.actualizando() ? 'Actualizando…' : 'Guardar',
  );

  constructor() {
    this.formulario.controls.markdown.valueChanges
      .pipe(takeUntilDestroyed())
      .subscribe((markdown) => this.perfilService.guardarBorrador(this.borrador(markdown)));
    // Sin cambios no hay nada que recuperar: un borrador igual al original devolvería el texto de
    // antes si la sección cambia fuera
    this.destroyRef.onDestroy(() => {
      if (!this.guardando() && !this.tieneCambios()) {
        this.perfilService.descartarBorrador();
      }
    });
  }

  ngOnInit(): void {
    const seccion = this.seccion();
    const borrador = this.perfilService.borrador();
    const recuperar =
      borrador !== null &&
      borrador.markdown !== borrador.original &&
      (seccion === null || borrador.titulo === seccion.titulo);
    if (recuperar) {
      this.inicio.set({ titulo: borrador.titulo, markdown: borrador.original });
      this.formulario.controls.markdown.setValue(borrador.markdown);
    } else if (seccion !== null) {
      this.inicio.set(seccion);
      this.formulario.controls.markdown.setValue(seccion.markdown);
    }
    afterNextRender(() => this.cuadroDeTexto()?.focus(), { injector: this.injector });
  }

  /** Hay algo escrito que se perdería al salir; mientras guarda también, por si el guardado falla */
  hayCambiosSinGuardar(): boolean {
    return this.guardando() || this.tieneCambios();
  }

  /** El título de la sección que se está editando (el del principio, aunque se haya movido) */
  titulo(): string {
    return this.inicio().titulo;
  }

  protected guardar(): void {
    if (this.ocupado() || this.confirmando) {
      return;
    }
    const control = this.formulario.controls.markdown;
    if (control.invalid) {
      control.markAsTouched();
      this.cuadroDeTexto()?.focus();
      return;
    }
    if (!this.tieneCambios()) {
      this.terminar();
      return;
    }
    if (control.value.trim() === '') {
      this.preguntar(
        {
          titulo: `¿Dejar «${this.titulo()}» vacía?`,
          mensaje: 'La sección se quedará sin texto en el perfil.',
          confirmar: 'Dejar vacía',
          cancelar: 'Seguir editando',
        },
        () => this.enviar(),
      );
      return;
    }
    this.enviar();
  }

  protected cancelar(): void {
    if (this.guardando() || this.confirmando) {
      return;
    }
    if (!this.tieneCambios()) {
      this.terminar();
      return;
    }
    this.preguntar(
      {
        titulo: '¿Descartar los cambios?',
        mensaje: `Lo que has cambiado en «${this.titulo()}» se perderá.`,
        confirmar: 'Descartar cambios',
        cancelar: 'Seguir editando',
      },
      () => this.terminar(),
    );
  }

  protected alPulsarEscape(evento: Event): void {
    if (evento.defaultPrevented) {
      return;
    }
    evento.preventDefault();
    this.cancelar();
  }

  /** Ctrl+Intro y Ctrl+S guardan (Ctrl+S, sin que el navegador guarde la página) */
  protected atajoGuardar(evento: Event): void {
    evento.preventDefault();
    this.guardar();
  }

  /** Cuando la sección ya no está en su sitio: lo escrito se lleva a mano a donde toque */
  protected copiar(): void {
    const fallo = (): void =>
      this.copiado.set('No he podido copiar el texto. Selecciónalo en el cuadro y cópialo a mano.');
    const portapapeles = navigator.clipboard as Clipboard | undefined;
    if (!portapapeles) {
      fallo();
      return;
    }
    portapapeles
      .writeText(this.texto())
      .then(
        () =>
          this.copiado.set(
            'Texto copiado. Ahora pulsa «Cancelar» y pégalo en la sección que toca.',
          ),
        fallo,
      );
  }

  private enviar(): void {
    const borrador = this.borrador(this.formulario.controls.markdown.value);
    this.guardando.set(true);
    this.error.set(null);
    // Sin cancelar al destruirse: un guardado empezado se termina aunque se salga de la página
    this.perfilService
      .guardarSeccion(this.indice(), {
        hash: this.hash(),
        titulo: borrador.titulo,
        markdown: borrador.markdown,
      })
      .subscribe({
        next: (perfil) => {
          this.guardando.set(false);
          this.perfilService.descartarBorrador();
          // Con aviso, ya lo enseña la página: «guardada» a secas lo contradiría
          if (!perfil.aviso) {
            this.avisos.exito('Sección guardada.');
          }
          if (!this.destroyRef.destroyed) {
            this.cerrar.emit();
          }
        },
        error: (error: ErrorApi) => {
          this.guardando.set(false);
          // Sí se ha guardado: el servicio vuelve a leer el perfil y la página enseña el mensaje
          if (error.codigo === CODIGOS_PERFIL.guardadoSinComprobar) {
            this.perfilService.descartarBorrador();
            if (!this.destroyRef.destroyed) {
              this.cerrar.emit();
            }
            return;
          }
          if (this.destroyRef.destroyed) {
            // La página lo pudo descartar al salir: lo que se quiso guardar se recupera al volver
            this.perfilService.guardarBorrador(borrador);
            this.avisos.error(
              `No se ha guardado el cambio en «${borrador.titulo}». Al volver a editar esa sección recuperarás lo que escribiste.`,
            );
            return;
          }
          this.alFallar(error);
        },
      });
  }

  private alFallar(error: ErrorApi): void {
    const sueltos = aplicarErroresServidor(this.formulario, error.errores);
    const enElCampo = Object.keys(error.errores).length > 0 && sueltos.length === 0;
    this.error.set(
      enElCampo
        ? null
        : { mensaje: sueltos.length > 0 ? sueltos.join(' ') : error.mensaje, codigo: error.codigo },
    );
    afterNextRender(
      () =>
        (enElCampo
          ? this.cuadroDeTexto()
          : this.elemento.nativeElement.querySelector<HTMLElement>('[data-error-guardar]')
        )?.focus(),
      { injector: this.injector },
    );
  }

  private preguntar(datos: DatosConfirmacion, siConfirma: () => void): void {
    this.confirmando = true;
    confirmar(this.dialog, datos)
      .pipe(
        finalize(() => (this.confirmando = false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((confirmado) => {
        if (confirmado) {
          siConfirma();
        }
      });
  }

  private terminar(): void {
    this.perfilService.descartarBorrador();
    this.cerrar.emit();
  }

  private borrador(markdown: string): BorradorSeccion {
    const inicio = this.inicio();
    return { indice: this.indice(), titulo: inicio.titulo, original: inicio.markdown, markdown };
  }

  private tieneCambios(): boolean {
    return this.texto() !== this.inicio().markdown;
  }

  private cuadroDeTexto(): HTMLTextAreaElement | null {
    return this.elemento.nativeElement.querySelector('textarea');
  }
}
