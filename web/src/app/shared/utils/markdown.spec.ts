import { markdownAHtml } from './markdown';

describe('markdownAHtml', () => {
  it('convierte listas, negritas y párrafos', () => {
    const html = markdownAHtml('Semana mala.\n\n- **Acme — Backend** remoto\n- Otra');

    expect(html).toContain('<p>Semana mala.</p>');
    expect(html).toContain('<li><strong>Acme — Backend</strong> remoto</li>');
    expect(html).toContain('<ul>');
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

    expect(html).not.toContain('onclick="b"');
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

  it('sin imágenes, el HTML sale tal cual lo da marked', () => {
    expect(markdownAHtml('La palabra <imgs> no es una imagen: `<img>`')).toContain(
      '<code>&lt;img&gt;</code>',
    );
  });

  it('sin texto devuelve una cadena vacía', () => {
    expect(markdownAHtml('')).toBe('');
    expect(markdownAHtml('   ')).toBe('');
    expect(markdownAHtml(null)).toBe('');
    expect(markdownAHtml(undefined)).toBe('');
  });
});
