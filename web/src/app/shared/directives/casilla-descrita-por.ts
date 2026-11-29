import { afterRenderEffect, Directive, ElementRef, inject, input } from '@angular/core';

/**
 * El `aria-describedby` de la casilla de un `mat-checkbox`, con null cuando no hay nada que la describa.
 * El `aria-describedby` de Material solo admite texto: con una cadena vacía pintaría el atributo vacío, y
 * pasarle null pide un `$any` en la plantilla. No se usa a la vez que el suyo
 */
@Directive({ selector: 'mat-checkbox[appCasillaDescritaPor]' })
export class CasillaDescritaPor {
  private readonly anfitrion = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;

  /** Los id de lo que la describe, separados por espacios; null: sin atributo */
  readonly ids = input.required<string | null>({ alias: 'appCasillaDescritaPor' });

  constructor() {
    // Tras pintar: el <input> es de la plantilla de Material y no existe antes
    afterRenderEffect(() => {
      const ids = this.ids();
      const casilla = this.anfitrion.querySelector('input[type="checkbox"]');
      if (ids) {
        casilla?.setAttribute('aria-describedby', ids);
      } else {
        casilla?.removeAttribute('aria-describedby');
      }
    });
  }
}
