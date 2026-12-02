import { Marked, RendererObject, Tokens } from 'marked';

/** Atributos de los enlaces: se abren en otra pestaña sin dar acceso a la app desde la página abierta */
const ATRIBUTOS_ENLACE = 'target="_blank" rel="noopener noreferrer"';

const ENLACES: RendererObject = {
  link({ href, title, tokens }: Tokens.Link): string {
    const texto = this.parser.parseInline(tokens);
    const titulo = title ? ` title="${escaparAtributo(title)}"` : '';
    return `<a href="${escaparAtributo(limpiarUrl(href))}"${titulo} ${ATRIBUTOS_ENLACE}>${texto}</a>`;
  },
};

// Instancia propia: configurar el `marked` global cambiaría el de cualquier otro que lo use
const procesador = new Marked({ gfm: true, breaks: false, renderer: ENLACES });

/**
 * Para lo que se escribe en la app (el análisis, una nota): cada Intro es un salto que se ve y el HTML
 * no se interpreta, se enseña escrito. Si no, «Hablé con <Recursos> hoy» perdería «<Recursos>»: marked
 * lo toma por una etiqueta y el saneado la quita. Se hace con lo que marked ya ha reconocido como HTML
 * y no escapando el texto antes: así `<https://…>` sigue siendo un enlace y el código no se toca.
 */
const procesadorTextoApp = new Marked({
  gfm: true,
  breaks: true,
  renderer: {
    ...ENLACES,
    html({ text, block }: Tokens.HTML | Tokens.Tag): string {
      const escrito = escaparAtributo(text);
      return block ? `<p>${escrito.trimEnd().replace(/\n/g, '<br>')}</p>\n` : escrito;
    },
  },
});

/**
 * Markdown de Curriculum (informes de rastreo, perfil) a HTML. Las URL sueltas también salen como
 * enlaces. El resultado se pinta con [innerHTML], que pasa por el saneado de Angular: lo que no sea
 * seguro (scripts, `javascript:`...) no llega a la página. Las imágenes no se pintan: ver sinImagenes.
 *
 * `saltosDeLinea` es para lo que se escribe en un cuadro de texto de la app (el análisis, una nota):
 * ver procesadorTextoApp.
 */
export function markdownAHtml(
  markdown: string | null | undefined,
  { saltosDeLinea = false }: { saltosDeLinea?: boolean } = {},
): string {
  if (!markdown?.trim()) {
    return '';
  }
  const elegido = saltosDeLinea ? procesadorTextoApp : procesador;
  return sinImagenes(elegido.parse(markdown, { async: false }));
}

/**
 * Lo que pide algo a otro servidor solo con pintarse: imágenes, y vídeo o audio (con su `poster`).
 * `<image>` es el nombre antiguo de `<img>`: el navegador lo convierte al parsear, pero se busca igual
 */
const SELECTOR_IMAGENES = 'picture, video, audio, img, image';

/**
 * Quita las imágenes (`![x](url)` y el HTML escrito a mano): una imagen remota avisa a su servidor de
 * que se ha abierto el informe, y el texto viene de fuera (ofertas, lo que escribe Claude). Cada una se
 * queda en un enlace con su texto, o en texto si la dirección no es http(s). También se quita el
 * atributo `background` (el fondo de una tabla o una celda), que pide su imagen igual. De paso, todo
 * enlace con `target` (también el escrito en HTML) lleva `rel="noopener noreferrer"`. Se hace en un
 * `<template>`, que no carga nada de lo que contiene, y siempre: se decide con el HTML ya parseado como
 * lo hará el navegador, no mirando el texto.
 */
function sinImagenes(html: string): string {
  const plantilla = document.createElement('template');
  plantilla.innerHTML = html;
  for (const conFondo of plantilla.content.querySelectorAll('[background]')) {
    conFondo.removeAttribute('background');
  }
  for (const enlace of plantilla.content.querySelectorAll('a[target]')) {
    enlace.setAttribute('rel', 'noopener noreferrer');
  }
  // De una en una: al sustituir un <picture> desaparecen también el <img> y los <source> de dentro
  for (
    let elemento = plantilla.content.querySelector(SELECTOR_IMAGENES);
    elemento;
    elemento = plantilla.content.querySelector(SELECTOR_IMAGENES)
  ) {
    elemento.replaceWith(sustitutoDeImagen(elemento));
  }
  return plantilla.innerHTML;
}

function sustitutoDeImagen(elemento: Element): Node {
  const imagen = elemento.matches('img, image') ? elemento : elemento.querySelector('img, image');
  const direccion = (
    elemento.getAttribute('src') ??
    elemento.querySelector('[src]')?.getAttribute('src') ??
    ''
  ).trim();
  const texto = `Imagen: ${imagen?.getAttribute('alt')?.trim() || direccion || 'sin dirección'}`;
  if (!/^https?:\/\//i.test(direccion)) {
    return document.createTextNode(texto);
  }
  const enlace = document.createElement('a');
  enlace.href = direccion;
  enlace.target = '_blank';
  enlace.rel = 'noopener noreferrer';
  enlace.textContent = texto;
  return enlace;
}

/** Como marked: las tildes y espacios se codifican, pero un «%C3%A9» ya codificado se queda igual */
function limpiarUrl(url: string): string {
  try {
    return encodeURI(url).replace(/%25/g, '%');
  } catch {
    return '';
  }
}

function escaparAtributo(texto: string): string {
  return texto
    .replace(/&/g, '&amp;')
    .replace(/"/g, '&quot;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;');
}
