import { AbstractControl, ValidationErrors, ValidatorFn } from '@angular/forms';
import { NombresPrevistos } from '../interfaces/preparacion.interface';

/** El `<Stack>` del nombre del CV, como lo valida la API */
export const PATRON_STACK = /^[A-Za-z0-9]{1,20}$/;

export const TEXTO_STACK_INVALIDO = 'Solo letras y números, sin espacios ni signos (hasta 20).';

/**
 * Sin los espacios de los extremos, que se quitan al mandarlo. Un stack vacío lo deja a `obligatorio`:
 * así sale «El stack es obligatorio.»
 */
export const stackValido: ValidatorFn = (control: AbstractControl): ValidationErrors | null => {
  const valor: unknown = control.value;
  const limpio = typeof valor === 'string' ? valor.trim() : '';
  if (limpio === '' || PATRON_STACK.test(limpio)) {
    return null;
  }
  return { stack: TEXTO_STACK_INVALIDO };
};

/** Al salir del campo: «.NET» → «NET», «Spring Boot» → «SpringBoot» */
export function limpiarStack(valor: string): string {
  return valor.replace(/[.\s]/g, '');
}

/** Cómo se llamarán el CV y la carta (sin extensión) con lo elegido en el diálogo */
export interface NombresElegidos {
  /** null si con el stack elegido no se sabe todavía (no se puede poner en el nombre de la API) */
  cv: string | null;
  /** null sin carta o si no se puede saber */
  carta: string | null;
}

/**
 * Los nombres previstos por la API, con el stack y la carta que se hayan elegido. El nombre del CV es
 * «CV_<Persona>_<Stack>_<Empresa>» y la empresa nunca lleva «_»: el stack es el penúltimo trozo. Solo se
 * cambia si ese trozo es el sugerido (si no, no se sabe dónde está) y si el elegido es válido; si no se
 * puede, el CV sale null para no enseñar como definitivo un nombre con otro stack
 */
export function nombresElegidos(
  previstos: NombresPrevistos,
  stackSugerido: string | null,
  stack: string,
  conCarta: boolean,
): NombresElegidos {
  const partes = previstos.cv.split('_');
  const conForma = partes.length >= 4 && partes[0] === 'CV';
  const posicionStack = partes.length - 2;
  let cv: string | null = null;
  if (stackSugerido !== null && stack === stackSugerido) {
    cv = previstos.cv;
  } else if (
    conForma &&
    stackSugerido !== null &&
    partes[posicionStack] === stackSugerido &&
    PATRON_STACK.test(stack)
  ) {
    cv = [...partes.slice(0, posicionStack), stack, partes[partes.length - 1]].join('_');
  }

  let carta: string | null = null;
  if (conCarta) {
    // Sin carta sugerida la API no la nombra: sale de la persona y la empresa del CV
    carta =
      previstos.carta ??
      (conForma
        ? `Carta_Presentacion_${partes.slice(1, posicionStack).join('_')}_${partes[partes.length - 1]}`
        : null);
  }
  return { cv, carta };
}
