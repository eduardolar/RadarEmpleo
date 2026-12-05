import {
  afterNextRender,
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  Injector,
  linkedSignal,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { Observable, tap } from 'rxjs';
import { CabeceraPagina } from '../../../shared/components/cabecera-pagina/cabecera-pagina';
import { confirmarSalirSinGuardar } from '../../../shared/components/dialogo-confirmacion/dialogo-confirmacion';
import { EnlaceVolver } from '../../../shared/components/enlace-volver/enlace-volver';
import { SeccionPlegable } from '../../../shared/components/seccion-plegable/seccion-plegable';
import { TextoMarkdown } from '../../../shared/components/texto-markdown/texto-markdown';
import { ConCambiosSinGuardar } from '../../../shared/guards/sin-cambios.guard';
import { FechaMadridPipe } from '../../../shared/pipes/fecha-madrid.pipe';
import { AvisosService } from '../../../shared/services/avisos.service';
import { EditorSeccion, MotivoCierre } from '../../components/editor-seccion/editor-seccion';
import { MejorarPerfil } from '../../components/mejorar-perfil/mejorar-perfil';
import { RespuestasHabituales } from '../../components/respuestas-habituales/respuestas-habituales';
import { Perfil } from '../../interfaces/perfil.interface';
import { PerfilService } from '../../services/perfil.service';
import { seccionDelBorrador } from '../../utils/seccion-del-borrador';
import { SistemaService } from '../../../core/services/sistema.service';

/** Dónde está el editor y si su sección sigue ahí (si no, avisa y no deja guardar) */
interface Edicion {
  indice: number;
  enSuSitio: boolean;
}

@Component({
  imports: [
    CabeceraPagina,
    EditorSeccion,
    EnlaceVolver,
    FechaMadridPipe,
    MatButtonModule,
    MatProgressBarModule,
    MejorarPerfil,
    RespuestasHabituales,
    SeccionPlegable,
    TextoMarkdown,
  ],
  selector: 'app-perfil-page',
  templateUrl: './perfil-page.component.html',
  host: { '(window:beforeunload)': 'alCerrarPestana($event)' },
})
export default class PerfilPageComponent implements ConCambiosSinGuardar {
  private readonly perfilService = inject(PerfilService);
  private readonly dialog = inject(MatDialog);
  private readonly avisos = inject(AvisosService);
  private readonly injector = inject(Injector);
  private readonly sistema = inject(SistemaService);
  private readonly elemento = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly editor = viewChild(EditorSeccion);
  private readonly respuestas = viewChild(RespuestasHabituales);

  protected readonly perfil = this.perfilService.perfil;
  protected readonly cargando = this.perfilService.cargando;
  protected readonly error = this.perfilService.error;
  protected readonly aviso = this.perfilService.aviso;
  protected readonly respuestasHabituales = computed(() => this.perfil()?.respuestasHabituales);
  /** La sección de las respuestas habituales si se edita como lista: no lleva «Editar» ni su texto */
  protected readonly seccionLista = computed(() => {
    const respuestas = this.respuestasHabituales();
    return respuestas && respuestas.motivoSoloTexto === null ? respuestas.indice : null;
  });

  /** Se puede editar desde aquí (desde el PC) y el archivo se deja guardar */
  // En la demo no se edita, pero las propuestas de Claude se enseñan (en solo lectura)
  protected readonly verPropuestas = computed(() => this.sePuedeEditar() || this.sistema.demo());
  protected readonly sePuedeEditar = computed(() => {
    const perfil = this.perfil();
    return !!perfil?.editable && !perfil.noGuardable;
  });

  /**
   * La sección que se está editando (solo una a la vez). Al volver a leer el perfil, si se ha
   * movido, el editor se va con ella (lo escrito sigue en el borrador del servicio). Si ya no se sabe
   * dónde está: con cambios, el editor se queda donde estaba avisando de que no se puede guardar
   * ahí; sin cambios, se cierra
   */
  private readonly edicion = linkedSignal<Perfil | null, Edicion | null>({
    source: () => this.perfil(),
    computation: (perfil, previo) => {
      const actual = previo?.value ?? null;
      const editor = untracked(() => this.editor());
      if (perfil === null || actual === null || !editor) {
        return actual;
      }
      const indice = seccionDelBorrador(
        perfil.secciones,
        untracked(() => editor.seccionInicial()),
        { indiceActual: actual.indice, ambigua: editor.esAmbigua() },
      );
      if (indice !== null) {
        return { indice, enSuSitio: true };
      }
      return untracked(() => editor.hayCambiosSinGuardar())
        ? { indice: actual.indice, enSuSitio: false }
        : null;
    },
  });

  /** Dónde está el editor (el índice de su sección, o donde estaba si ya no se sabe) */
  protected readonly enEdicion = computed(() => this.edicion()?.indice ?? null);
  /** El editor sabe en qué sección está; si no, recibe null y no deja guardar */
  protected readonly seccionEnSuSitio = computed(() => this.edicion()?.enSuSitio ?? false);

  /** El editor cuando su sección ya no existe (el perfil tiene ahora menos secciones) */
  protected readonly editorSinSitio = computed(() => {
    const indice = this.enEdicion();
    return indice !== null && indice >= (this.perfil()?.secciones.length ?? 0);
  });

  /** Para decir a las demás secciones cuál hay que terminar antes */
  protected readonly tituloEnEdicion = computed(() => {
    const indice = this.enEdicion();
    if (indice === null) {
      return null;
    }
    return this.editor()?.titulo() ?? this.perfil()?.secciones[indice]?.titulo ?? '';
  });

  /**
   * Para notar cuándo se cierra el editor sin pasar por cerrarEdicion (su sección ya no está y no
   * había cambios): dónde estaba y qué sección era
   */
  private cierreSolo: { indice: number; titulo: string } | null = null;

  constructor() {
    this.perfilService.cargar();
    // Se dice qué ha pasado y el foco, si estaba en el editor, no se queda en <body>
    effect(() => {
      const indice = this.enEdicion();
      const titulo = this.tituloEnEdicion();
      const anterior = this.cierreSolo;
      this.cierreSolo = indice === null ? null : { indice, titulo: titulo ?? '' };
      if (indice === null && anterior !== null) {
        untracked(() =>
          this.avisos.exito(`«${anterior.titulo}» ya no está en el perfil; he cerrado el editor.`),
        );
        afterNextRender(
          () => {
            if (document.activeElement === document.body || !document.activeElement) {
              this.enfocarTrasCerrar(anterior.indice, false);
            }
          },
          { injector: this.injector },
        );
      }
    });
  }

  /**
   * Los filtros son lo que se viene a mirar: van abiertos y el resto plegado. Vale «Filtros de
   * búsqueda», «3. Filtros» o «Mis filtros»; si ninguna sección habla de filtros, se abre la primera
   * para que la página no salga toda cerrada.
   */
  protected readonly abiertas = computed(() => {
    const secciones = this.perfil()?.secciones ?? [];
    const filtros = secciones.flatMap((s, i) => (/filtros?/i.test(s.titulo) ? [i] : []));
    return new Set(filtros.length > 0 ? filtros : [0]);
  });

  /** Las secciones en las que se acaban de guardar propuestas de Claude: se abren para verlas */
  protected readonly recienGuardadas = signal<ReadonlySet<string>>(new Set());
  /** Cuenta cada guardado: así se vuelven a abrir aunque se hayan plegado a mano */
  protected readonly guardados = signal(0);

  protected abrirSecciones(titulos: string[]): void {
    this.recienGuardadas.set(new Set(titulos));
    this.guardados.update((n) => n + 1);
  }

  /**
   * Al guardar la primera respuesta la sección se crea en el perfil y su editor se vuelve a crear
   * dentro: se abre y el foco, que se habría quedado en <body>, va a su «Añadir»
   */
  protected alGuardarRespuestas(titulo: string): void {
    this.abrirSecciones([titulo]);
    afterNextRender(
      () => {
        if (document.activeElement === document.body || !document.activeElement) {
          this.elemento.nativeElement.querySelector<HTMLElement>('#anadir-respuesta')?.focus();
        }
      },
      { injector: this.injector },
    );
  }

  protected reintentar(): void {
    this.perfilService.cargar();
  }

  /** Para el candado de la ruta: si hay una sección con cambios sin guardar, pregunta */
  puedeSalir(): boolean | Observable<boolean> {
    const editor = this.editor();
    const conCambios = [
      ...(editor?.hayCambiosSinGuardar() ? [`«${editor.titulo()}»`] : []),
      ...(this.respuestas()?.hayCambiosSinGuardar() ? ['tus respuestas habituales'] : []),
    ];
    if (conCambios.length === 0) {
      return true;
    }
    return confirmarSalirSinGuardar(this.dialog, {
      mensaje: `Lo que has cambiado en ${conCambios.join(' y en ')} se perderá.`,
      confirmar: 'Descartar cambios',
      cancelar: 'Seguir editando',
    }).pipe(
      tap((sale) => {
        if (sale) {
          this.perfilService.descartarBorrador();
          this.perfilService.descartarBorradorRespuestas();
        } else {
          // Se queda a seguir escribiendo: el foco, de vuelta al cuadro y no al enlace pulsado
          if (editor?.hayCambiosSinGuardar()) {
            editor.enfocar();
          } else {
            this.respuestas()?.enfocar();
          }
        }
      }),
    );
  }

  /** Al cerrar o recargar la pestaña con cambios, el navegador pregunta con su propio aviso */
  protected alCerrarPestana(evento: BeforeUnloadEvent): void {
    if (this.editor()?.hayCambiosSinGuardar() || this.respuestas()?.hayCambiosSinGuardar()) {
      evento.preventDefault();
    }
  }

  protected editar(indice: number): void {
    if (this.edicion() === null) {
      this.edicion.set({ indice, enSuSitio: true });
    }
  }

  /** Desde el aviso de un cambio sin guardar en otra sección: se pasa a editar esa */
  protected irA(indice: number): void {
    this.cierreSolo = null;
    this.edicion.set({ indice, enSuSitio: true });
  }

  protected cerrarEdicion(indice: number, motivo: MotivoCierre): void {
    this.cierreSolo = null;
    this.edicion.set(null);
    afterNextRender(() => this.enfocarTrasCerrar(indice, motivo === 'guardado'), {
      injector: this.injector,
    });
  }

  /**
   * Al desaparecer el editor, el foco va al aviso si ha salido con este guardado (hay que leerlo); si
   * no, al botón «Editar» de esa sección para seguir desde ahí; y si ya no existe, al título
   */
  private enfocarTrasCerrar(indice: number, recienGuardado: boolean): void {
    const pagina = this.elemento.nativeElement;
    const aviso = recienGuardado
      ? pagina.querySelector<HTMLElement>('[data-aviso-guardado]')
      : null;
    if (aviso) {
      // jsdom no implementa scrollIntoView
      aviso.scrollIntoView?.({ block: 'nearest' });
      aviso.focus({ preventScroll: true });
      return;
    }
    const destino =
      pagina.querySelector<HTMLElement>(`#editar-seccion-${indice}`) ??
      pagina.querySelector<HTMLElement>('h1');
    if (destino?.tagName === 'H1') {
      destino.tabIndex = -1;
    }
    destino?.focus();
  }
}
