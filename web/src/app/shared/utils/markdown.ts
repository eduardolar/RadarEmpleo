import { Marked, Tokens } from 'marked';

/** Atributos de los enlaces: se abren en otra pestaña sin dar acceso a la app desde la página abierta */
const ATRIBUTOS_ENLACE = 'target="_blank" rel="noopener noreferrer"';

// Instancia propia: configurar el `marked` global cambiaría el de cualquier otro que lo use
const procesador = new Marked({
  gfm: true,
  breaks: false,
  renderer: {
    link({ href, title, tokens }: Tokens.Link): string {
      const texto = this.parser.parseInline(tokens);
      const titulo = title ? ` title="${escaparAtributo(title)}"` : '';
      return `<a href="${escaparAtributo(limpiarUrl(href))}"${titulo} ${ATRIBUTOS_ENLACE}>${texto}</a>`;
    },
  },
});

/**
 * Markdown de Curriculum (informes de rastreo, perfil) a HTML. Las URL sueltas también salen como
 * enlaces. El resultado se pinta con [innerHTML], que pasa por el saneado de Angular: lo que no sea
 * seguro (scripts, `javascript:`...) no llega a la página. Las imágenes no se pintan: ver sinImagenes.
 */
export function markdownAHtml(markdown: string | null | undefined): string {
  if (!markdown?.trim()) {
    return '';
  }
  return sinImagenes(procesador.parse(markdown, { async: false }));
}

/** Lo que pide algo a otro servidor solo con pintarse: imágenes, y vídeo o audio (con su `poster`) */
const SELECTOR_IMAGENES = 'picture, video, audio, img';
const HAY_IMAGENES = /<(img|picture|video|audio)[\s/>]/i;

/**
 * Quita las imágenes (`![x](url)` y el HTML escrito a mano): una imagen remota avisa a su servidor de
 * que se ha abierto el informe, y el texto viene de fuera (ofertas, lo que escribe Claude). Cada una se
 * queda en un enlace con su texto, o en texto si la dirección no es http(s). Se hace en un `<template>`,
 * que no carga nada de lo que contiene.
 */
function sinImagenes(html: string): string {
  if (!HAY_IMAGENES.test(html)) {
    return html;
  }
  const plantilla = document.createElement('template');
  plantilla.innerHTML = html;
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
  const imagen = elemento.matches('img') ? elemento : elemento.querySelector('img');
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
