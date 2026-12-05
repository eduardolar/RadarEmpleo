import { booleanAttribute, Component, computed, input } from '@angular/core';
import { markdownAHtml } from '../../utils/markdown';

/**
 * Pinta un texto Markdown: de Curriculum (un informe de rastreo, una sección del perfil) o de la app
 * (el análisis y las notas de una candidatura). Va por [innerHTML], así que Angular lo sanea; los
 * enlaces se abren en otra pestaña.
 */
@Component({
  selector: 'app-texto-markdown',
  templateUrl: './texto-markdown.html',
  host: { class: 'block' },
})
export class TextoMarkdown {
  readonly markdown = input.required<string | null>();

  /** Para textos escritos en un cuadro de texto de la app: cada salto de línea se ve, como antes */
  readonly saltosDeLinea = input(false, { transform: booleanAttribute });

  /** Para los informes de rastreo: el HTML que traigan se enseña escrito, no se interpreta */
  readonly escaparHtml = input(false, { transform: booleanAttribute });

  protected readonly html = computed(() =>
    markdownAHtml(this.markdown(), {
      saltosDeLinea: this.saltosDeLinea(),
      escaparHtml: this.escaparHtml(),
    }),
  );
}
