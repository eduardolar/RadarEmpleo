import { markdownAHtml } from './markdown';

describe('markdownAHtml', () => {
  /** El HTML ya parseado, como lo verá el navegador: lo que cuenta es lo que queda ahí */
  function parsear(html: string): DocumentFragment {
    const plantilla = document.createElement('template');
    plantilla.innerHTML = html;
    return plantilla.content;
  }

  it('convierte listas, negritas y párrafos', () => {
    const html = markdownAHtml('Semana mala.\n\n- **Acme — Backend** remoto\n- Otra');

    expect(html).toContain('<p>Semana mala.</p>');
    expect(html).toContain('<li><strong>Acme — Backend</strong> remoto</li>');
    expect(html).toContain('<ul>');
  });

  it('sin saltosDeLinea, las líneas seguidas son un párrafo; con él, cada salto se ve', () => {
    const texto = 'Encaje: medio\nPega: sin salario\n\nOtro párrafo';

    expect(markdownAHtml(texto)).not.toContain('<br>');
    expect(markdownAHtml(texto, { saltosDeLinea: true })).toBe(
      '<p>Encaje: medio<br>Pega: sin salario</p>\n<p>Otro párrafo</p>\n',
    );
  });

  describe('con saltosDeLinea (textos de la app)', () => {
    const textoDe = (markdown: string) =>
      parsear(markdownAHtml(markdown, { saltosDeLinea: true })).textContent;

    it('lo escrito entre < y > no se pierde: se enseña tal cual', () => {
      const html = markdownAHtml('Hablé con <Recursos> hoy', { saltosDeLinea: true });

      expect(html).toBe('<p>Hablé con &lt;Recursos&gt; hoy</p>\n');
      expect(textoDe('Hablé con <Recursos> hoy')).toBe('Hablé con <Recursos> hoy\n');
    });

    it('tampoco si va solo en su línea o es HTML de verdad: queda escrito, no se interpreta', () => {
      expect(textoDe('<Recursos>\nme llamó')).toContain('<Recursos>');
      const contenido = parsear(
        markdownAHtml('Mira <b>esto</b> <script>alert(1)</script>', { saltosDeLinea: true }),
      );

      expect(contenido.querySelector('b, script')).toBeNull();
      expect(contenido.textContent).toContain('<b>esto</b> <script>alert(1)</script>');
    });

    it('los autoenlaces <https://…> y <http://…> siguen siendo enlaces', () => {
      const contenido = parsear(
        markdownAHtml('Ver <https://ejemplo.com/o/1> y <http://ejemplo.com/o/2>', {
          saltosDeLinea: true,
        }),
      );

      expect([...contenido.querySelectorAll('a')].map((a) => a.getAttribute('href'))).toEqual([
        'https://ejemplo.com/o/1',
        'http://ejemplo.com/o/2',
      ]);
      expect(contenido.textContent).not.toContain('<');
    });

    it('el código no se escapa dos veces', () => {
      expect(textoDe('Usa `List<string>` aquí')).toBe('Usa List<string> aquí\n');
    });
  });

  it('un enlace escrito en HTML con target lleva siempre rel="noopener noreferrer"', () => {
    const enlaces = parsear(
      markdownAHtml(
        '<a href="https://ejemplo.com/a" target="_blank">uno</a> <a href="https://ejemplo.com/b" target="_blank" rel="opener">dos</a>',
      ),
    ).querySelectorAll('a');

    expect([...enlaces].map((a) => a.getAttribute('rel'))).toEqual([
      'noopener noreferrer',
      'noopener noreferrer',
    ]);
  });

  it('los enlaces se abren en otra pestaña', () => {
    const html = markdownAHtml('[Ver la oferta](https://ejemplo.com/o/1 "La oferta")');

    expect(html).toBe(
      '<p><a href="https://ejemplo.com/o/1" title="La oferta" target="_blank" rel="noopener noreferrer">Ver la oferta</a></p>\n',
    );
  });

  it('las URL sueltas del informe también son enlaces', () => {
    const html = markdownAHtml('Pega: sin salario. https://ejemplo.com/o/2 — CV de operario');

    expect(html).toContain(
      '<a href="https://ejemplo.com/o/2" target="_blank" rel="noopener noreferrer">https://ejemplo.com/o/2</a>',
    );
  });

  it('codifica las tildes de la URL sin volver a codificar lo ya codificado', () => {
    const html = markdownAHtml('https://ejemplo.com/técnico-%C3%A1/x');

    expect(html).toContain('href="https://ejemplo.com/t%C3%A9cnico-%C3%A1/x"');
  });

  it('escapa las comillas del título para no salirse del atributo', () => {
    const html = markdownAHtml('[x](https://ejemplo.com "a" onclick="b")');

    // El texto puede traer «onclick» escrito (es texto); lo que no puede haber es un atributo
    expect(parsear(html).querySelector('[onclick]')).toBeNull();
    expect(parsear(html).querySelector('a')?.getAttributeNames().sort()).toEqual([
      'href',
      'rel',
      'target',
    ]);
  });

  it('una imagen remota se queda en un enlace con su texto, sin <img>', () => {
    const html = markdownAHtml('Hola ![el logo](https://espia.example/p.png?id=1) y adiós');

    expect(html).not.toMatch(/<img/i);
    expect(html).toContain(
      '<a href="https://espia.example/p.png?id=1" target="_blank" rel="noopener noreferrer">Imagen: el logo</a>',
    );
  });

  it('una imagen sin texto enseña su dirección', () => {
    const html = markdownAHtml('![](https://espia.example/p.png)');

    expect(html).toContain('>Imagen: https://espia.example/p.png</a>');
  });

  it('tampoco pasan las imágenes, vídeos o audios escritos en HTML', () => {
    const html = markdownAHtml(
      [
        '<img src="https://espia.example/a.png" alt="uno">',
        '',
        'Texto <IMG SRC=https://espia.example/b.png> seguido',
        '',
        '<picture><source srcset="https://espia.example/c.webp"><img src="https://espia.example/c.png" alt="tres"></picture>',
        '',
        '<video poster="https://espia.example/d.png" src="https://espia.example/d.mp4"></video>',
        '',
        '<audio><source src="https://espia.example/e.mp3"></audio>',
      ].join('\n'),
    );

    expect(html).not.toMatch(/<(img|picture|source|video|audio)/i);
    expect(html).not.toMatch(/srcset|poster/i);
    expect(html).toContain('href="https://espia.example/a.png"');
    expect(html).toContain('>Imagen: uno</a>');
    expect(html).toContain('>Imagen: https://espia.example/b.png</a>');
    expect(html).toContain('>Imagen: tres</a>');
    expect(html).toContain('href="https://espia.example/d.mp4"');
    expect(html).toContain('href="https://espia.example/e.mp3"');
  });

  it('una imagen que no es http(s) se queda en texto, sin enlace', () => {
    const html = markdownAHtml(
      '![pixel](data:image/png;base64,AAAA) <img src="//espia.example/x.png">',
    );

    expect(html).not.toMatch(/<img|<a /i);
    expect(html).toContain('Imagen: pixel');
    expect(html).toContain('Imagen: //espia.example/x.png');
  });

  it('<image>, que el navegador convierte en <img>, tampoco pasa', () => {
    const html = markdownAHtml(
      '<image src="https://espia.example/a.png">\n\nTexto <IMAGE SRC="https://espia.example/b.png" alt="dos"> seguido',
    );

    expect(parsear(html).querySelector('img, image')).toBeNull();
    expect(html).not.toMatch(/<ima?ge?[\s>]/i);
    expect(html).toContain('href="https://espia.example/a.png"');
    expect(html).toContain('>Imagen: dos</a>');
  });

  it('quita el fondo (background) de las tablas y las celdas', () => {
    const html = markdownAHtml(
      '<table background="https://espia.example/t.png"><tr><td BACKGROUND="https://espia.example/c.png">Celda</td></tr></table>',
    );

    expect(parsear(html).querySelector('[background]')).toBeNull();
    expect(html).not.toContain('espia.example');
    expect(parsear(html).querySelector('td')?.textContent).toBe('Celda');
  });

  it('sin imágenes, el HTML sale tal cual lo da marked', () => {
    expect(markdownAHtml('La palabra <imgs> no es una imagen: `<img>`')).toContain(
      '<code>&lt;img&gt;</code>',
    );
  });

  describe('enlaces con un esquema que no es http, https ni mailto', () => {
    const MODOS = [
      { nombre: 'informe de Curriculum', opciones: {} },
      { nombre: 'informe de rastreo', opciones: { escaparHtml: true } },
      { nombre: 'texto de la app', opciones: { saltosDeLinea: true } },
    ];

    describe.each(MODOS)('$nombre', ({ opciones }) => {
      it.each([
        '[la oferta](search-ms:query=cv&crumb=location:otro.example)',
        '[la oferta](ms-word:ofe|u|https://otro.example/cv.docx)',
        '[la oferta](ms-excel:ofv|u|https://otro.example/a.xlsx)',
        '[la oferta](file:///C:/Temp/cv.docx)',
        '[la oferta](file://otro.example/compartida/cv.docx)',
        '[la oferta](data:text/html,hola)',
        '[la oferta](vbscript:msgbox)',
        '[la oferta](SEARCH-MS:query=cv)',
        '[la oferta]( Ms-Word:ofe|u|https://otro.example/cv.docx)',
        '[la oferta](&#115;earch-ms:query=cv)',
        '[la oferta](&#x6D;s-word:ofe)',
        '<search-ms:query=cv>',
        '<ms-word:ofe|u|https://otro.example/cv.docx>',
      ])('en Markdown, %s se queda en texto, sin <a>', (markdown) => {
        const contenido = parsear(markdownAHtml(markdown, opciones));

        expect(contenido.querySelector('a')).toBeNull();
        expect(contenido.textContent?.trim()).not.toBe('');
      });
    });

    it.each([
      '<a href="search-ms:query=cv">la oferta</a>',
      '<a href="SEARCH-MS:query=cv">la oferta</a>',
      '<a href=" ms-word:ofe|u|https://otro.example/cv.docx">la oferta</a>',
      '<a href="&#115;earch-ms:query=cv">la oferta</a>',
      '<a href="ms-wo&#x09;rd:ofe">la oferta</a>',
      '<a href="ms-excel:ofv|u|https://otro.example/a.xlsx">la oferta</a>',
      '<a href="file://otro.example/compartida/cv.docx">la oferta</a>',
      '<a href="data:text/html,hola">la oferta</a>',
      '<a href="vbscript:msgbox">la oferta</a>',
      "<A HREF='search-ms:query=cv'>la oferta</A>",
    ])('en HTML crudo, %s se queda en su texto, sin <a>', (html) => {
      const contenido = parsear(markdownAHtml(`Mira ${html} hoy`));

      expect(contenido.querySelector('a, [href]')).toBeNull();
      expect(contenido.textContent).toBe('Mira la oferta hoy\n');
    });

    it('un <area> con esquema no admitido pierde el enlace', () => {
      const contenido = parsear(
        markdownAHtml('<map name="m"><area href="search-ms:query=cv" alt="cv"></map>'),
      );

      expect(contenido.querySelector('[href]')).toBeNull();
    });

    it('http, https, mailto, los relativos y las anclas siguen siendo enlaces', () => {
      const contenido = parsear(
        markdownAHtml(
          '[a](https://ejemplo.com/o/1) [b](HTTP://ejemplo.com/o/2) [c](mailto:rrhh@empresa.example) [d](/ofertas/3) [e](#seccion) <a href="https://ejemplo.com/o/4">f</a>',
        ),
      );

      expect([...contenido.querySelectorAll('a')].map((a) => a.getAttribute('href'))).toEqual([
        'https://ejemplo.com/o/1',
        'HTTP://ejemplo.com/o/2',
        'mailto:rrhh@empresa.example',
        '/ofertas/3',
        '#seccion',
        'https://ejemplo.com/o/4',
      ]);
    });
  });

  describe('con escaparHtml (informes de rastreo)', () => {
    const contenidoDe = (markdown: string) =>
      parsear(markdownAHtml(markdown, { escaparHtml: true }));

    it('el HTML queda escrito, no se interpreta', () => {
      const contenido = contenidoDe(
        'Mira <a href="https://otro.example/x">esto</a> y <b>aquello</b>\n\n<div>bloque</div>',
      );

      expect(contenido.querySelector('a, b, div')).toBeNull();
      expect(contenido.textContent).toContain('<a href="https://otro.example/x">esto</a>');
      expect(contenido.textContent).toContain('<div>bloque</div>');
    });

    it('el Markdown y los enlaces http(s) siguen igual, y las líneas seguidas son un párrafo', () => {
      const html = markdownAHtml(
        '- **Alto · Empresa A — Backend** https://ejemplo.com/o/1\n- [Otra](<https://ejemplo.com/o/2>)\n\nUna\nDos',
        { escaparHtml: true },
      );

      expect(html).toContain('<strong>Alto · Empresa A — Backend</strong>');
      expect(html).toContain('href="https://ejemplo.com/o/1"');
      expect(html).toContain('href="https://ejemplo.com/o/2"');
      expect(html).toContain('<p>Una\nDos</p>');
    });
  });

  it('sin texto devuelve una cadena vacía', () => {
    expect(markdownAHtml('')).toBe('');
    expect(markdownAHtml('   ')).toBe('');
    expect(markdownAHtml(null)).toBe('');
    expect(markdownAHtml(undefined)).toBe('');
  });
});
