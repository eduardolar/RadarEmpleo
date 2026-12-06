# Guía de diseño de RadarEmpleo

> **RadarEmpleo.** _¿La de trabajar te la sabes?_

Esta guía dice cómo se ve RadarEmpleo y por qué. Está aplicada en el front (`web/`): los valores de
aquí son los mismos que hay en `web/src/styles.css`, `web/src/material-theme.scss` y
`web/src/_theme-colors.scss`. Si se cambia uno, se cambia el otro.

---

## 1. Dirección de arte

### Concepto: «Ventanilla brutalista»

Buscar trabajo es papeleo: rellenar el mismo formulario una y otra vez, esperar el sello y volver a
preguntar en la ventanilla. RadarEmpleo lo convierte en una herramienta de desarrollador con
**neobrutalismo limpio**: bloques planos de gris, tinta casi negra, un único color de acento (el
lima con el que se marca lo importante), rótulos en mayúsculas como los de un impreso oficial y el
sello de goma cuando por fin se envía la candidatura.

**Por qué este y no otro.** El neobrutalismo es honesto con la estructura: se ve qué es un botón,
qué es una tarjeta y qué es un dato, sin sombras difuminadas ni degradados que despisten. Eso casa
con una app de trabajo diario y con el humor del eslogan: la ventanilla de siempre, sin adornos.
Descartados: el estilo «Material de serie», correcto pero sin carácter, y el brutalismo «de
manual», recargado de marcos, que en una pantalla con muchas tarjetas cansa la vista.

**Reglas del brutalismo limpio:**

1. **Un solo marco por nivel.** El borde grueso (2 px) con sombra dura va solo en el elemento
   principal de cada nivel: la tarjeta, la cabecera de la ficha, el estado vacío principal y el
   botón principal. Lo que va dentro (columnas, paneles, cajas internas, etiquetas) no lleva marco:
   se separa con diferencias sutiles de fondo. La excepción son los recordatorios (ver «Inicio y
   recordatorios»): son muchos y pequeños, así que van en una tarjeta limpia de borde fino, sin
   sombra dura.
2. **Esquinas casi rectas.** 2-6 px. Los círculos de verdad (puntos de estado) siguen redondos.
3. **Bloques planos y alto contraste.** Nada de degradados, transparencias suaves ni sombras
   difuminadas. Única excepción: el degradado del borde del tablero hacia el lienzo, que solo sale
   en el lado donde hay columnas ocultas y solo para decir que las hay (ver «Tablero»).
4. **El lima, solo para lo importante.** El relleno lima sólido es para la acción principal (de
   noche, todos los botones principales; de día, «Marcar enviada»), la insignia de encaje alto y
   las marcas de «activo». Nunca para un fondo de sección ni para la sección activa del menú.
5. **El humor, en la letra pequeña.** Estados vacíos, microcopys secundarios y el eslogan. Botones,
   etiquetas y errores dicen lo que hacen. Nunca a costa de quien busca trabajo ni de las empresas.

### Paleta: grises + lima, el claro como espejo del oscuro

| Nombre           | Claro                 | Oscuro    | Rol                                                         | Token (Tailwind)                                    |
| ---------------- | --------------------- | --------- | ----------------------------------------------------------- | --------------------------------------------------- |
| Fondo (lienzo)   | `#f9fafb`             | `#0b111e` | Fondo de página                                             | `surface`                                           |
| Tarjeta          | `#ffffff`             | `#111827` | Tarjetas, paneles: de noche, algo más clara que el lienzo   | `surface-container-lowest`                          |
| Gris de sección  | `#f3f4f6`             | `#1f2937` | Columnas del tablero, barra de herramientas, cajas internas | `surface-container`                                 |
| Gris de insignia | `#e5e7eb`             | `#273449` | Insignias neutras, botón secundario gris                    | `surface-container-high`                            |
| **Tinta**        | `#111827`             | `#f3f4f6` | Texto principal                                             | `on-surface`                                        |
| Lápiz            | `#4b5563`             | `#d1d5db` | Texto secundario                                            | `on-surface-variant`                                |
| **Primario**     | `#111827`             | `#a3e635` | Botón principal, foco, enlaces                              | `primary` / `on-primary`                            |
| Enlaces de texto | `#4d7c0f`             | `#a3e635` | Botones de texto («Editar», «Ver la oferta») y títulos-enlace al pasar el ratón o con el foco | `mat.button-overrides`, `enlace` |
| Trazo            | `#111827`             | `#d1d5db` | Bordes de 2 px (tarjetas, campos)                           | `trazo`                                             |
| Sombra dura      | `#111827`             | `#6b7280` | Sombra desplazada 3, 4 o 6 px                               | `shadow-dura-sm` / `shadow-dura` / `shadow-dura-lg` |
| Borde fino       | `#111827` al 10 %     | blanco al 8 % | Borde de 1 px de la tarjeta de recordatorio             | `borde-fino`                                        |
| Borde fino activo | `#4d7c0f` al 80 %    | lima al 55 % | El mismo borde al pasar el ratón o con el foco dentro    | `borde-fino-activo`                                 |
| Despejado        | `#4d7c0f` al 6 %      | lima al 5 % | Fondo del aviso «Todo despejado por hoy»                  | `despejado`                                         |
| Menú             | `#111827`             | `#111827` | Menú lateral y barra inferior: de noche, como las tarjetas  | `tinta-noche`                                       |
| Activo del menú  | `#1f2937`             | `#1f2937` | Fondo de la sección activa                                  | `tinta`                                             |
| Texto del menú   | `#f3f4f6` / `#d1d5db` | igual     | Etiqueta / descripción                                      | `papel` / `tinta-clara`                             |
| **Lima**         | `#a3e635`             | `#a3e635` | Lo importante; siempre con `#111827` encima                 | `fosforito` / `on-fosforito`                        |
| Lima suave       | `#ecfccb`             | `#1f2b0e` | Avisos amables («Puede que ya la tengas»)                   | `fosforito-suave`                                   |
| **Humo**         | `#b4410f`             | `#fdba74` | Red flags: la pega, «Tiro largo», «No encaja»               | `humo`                                              |
| Humo suave       | `#fdece3`             | `#3b1f14` | Fondo del inconveniente y de «Tiro largo»                   | `humo-suave`                                        |
| Luz verde        | `#15803d`             | `#5fcf86` | «Conectado»                                                 | `ok`, `ok-suave`, `on-ok`                           |
| Error            | `#ba1a1a`             | `#ffb4ab` | Errores y borrar (rol `error` de Material)                  | `error`                                             |

**Colores por estado** (con `data-estado` en el contenedor y `bg-estado`, `bg-estado-suave` y
`text-on-estado` dentro):

| Estado     | Fuerte (claro / oscuro) |
| ---------- | ----------------------- |
| Detectada  | `#0e7490` / `#4fc3dc`   |
| Preparada  | `#7c3aed` / `#a78bfa`   |
| Enviada    | `#2563eb` / `#7aa7ff`   |
| Entrevista | `#b45309` / `#f0b450`   |
| Oferta     | `#15803d` / `#5fcf86`   |
| Descartada | `#9b6b74` / `#b48f97`   |
| Cerrada    | `#6b7280` / `#959ca6`   |

**Contraste comprobado (WCAG AA), sobre el fondo real donde aparece cada texto:**

- Texto principal: 17:1 de día; de noche, 17,1:1 sobre el lienzo y 16,1:1 sobre la tarjeta. Lima
  con `#111827` encima: 11:1.
- Texto secundario (`on-surface-variant`): 7,6:1 sobre la tarjeta y 7,2:1 sobre el fondo de día;
  de noche, 12,8:1 sobre el lienzo, 12:1 sobre la tarjeta y 10:1 sobre el gris de sección. Sin
  opacidades: ningún texto lleva `/60` ni `/70`.
- Humo (la pega): `#b4410f` da 5,7:1 sobre la tarjeta, 5,2:1 sobre el gris de sección y 4,9:1
  sobre humo suave. De noche `#fdba74`: 10,5:1 sobre la tarjeta, 11,2:1 sobre el lienzo, 8,7:1
  sobre el gris de sección y 8,9:1 sobre humo suave.
- Enlaces (`enlace`): `#4d7c0f` da 5:1 sobre la tarjeta, 4,8:1 sobre el fondo y 4,5:1 sobre el gris
  de sección; de noche el lima da 11,8:1 sobre la tarjeta y 12,5:1 sobre el lienzo.
- Menú (`#111827` en los dos modos): 16:1 la etiqueta y 11,7:1 la descripción; en la sección
  activa (#1f2937), 9,7:1 el lima y 13:1 la descripción.
- Bordes de 2 px: 17:1 de día y 12,8:1 de noche. La sombra de noche (`#6b7280`) da 3,9:1 sobre el
  lienzo y 3,7:1 sobre la tarjeta, para que se siga viendo.
- El borde fino de la tarjeta de recordatorio (1,2:1) es decorativo: las tarjetas se separan además
  con 8 px de aire y el foco no depende de él. Activo da 4,3:1 de noche y 3,4:1 de día.

### Tipografía

| Uso              | Fuente                                                  | Pesos               | Dónde                                                                                                                           |
| ---------------- | ------------------------------------------------------- | ------------------- | ------------------------------------------------------------------------------------------------------------------------------- |
| Titulares        | **Bricolage Grotesque**                                 | 700 y 800           | Títulos de página (2-2,5 rem en 800), secciones, marca, estados vacíos, sello y diálogos                                        |
| Texto y datos    | **Roboto**                                              | 400, 500, 600 y 700 | Formularios, tarjetas, botones                                                                                                  |
| Datos de máquina | Monoespaciada del sistema (Cascadia, Consolas, SF Mono) | La que haya         | Fechas, días en el estado, contadores, el eslogan y los microcopys «de consola»                                                 |
| Rótulos          | Roboto 700 en MAYÚSCULAS, 11 px, espaciado 0,06-0,08 em | —                   | Empresa en las tarjetas, cabeceras de columna, «Cambiar estado», etiquetas de los campos y de los datos (`etiqueta`), insignias |

Las fuentes van en `@fontsource` (nada de CDN). Bricolage solo en latin y dos pesos: unos 44 kB. La
monoespaciada no pesa nada.

---

## 2. Iconografía e imaginería

### Logotipo

- **Isotipo** (`web/public/logo-radarempleo.svg`): un bloque de tinta `#111827` con los anillos del
  radar en gris, el barrido en lima y **la oferta encontrada como un cuadrado de lima con su sombra
  dura**. Es el favicon, la cabecera del menú y la presentación de Inicio en el móvil.
- **Logotipo**: el isotipo + «Radar**Empleo**» en Bricolage 800. Sobre el menú, «Radar» en papel y
  «Empleo» en lima. Sobre fondo claro, «Empleo» sobre un bloque de lima con texto `#111827`.
- **Eslogan**: «¿La de trabajar te la sabes?», en monoespaciada y precedido de `//`, como un
  comentario de código.

### Pictogramas: trazo editorial

Rejilla de 24×24 (menú) o 20×20 (en línea), trazo de 1,7 a 2,2 px, `currentColor`, puntas cuadradas
en los iconos nuevos. Las ilustraciones de los estados vacíos son bloques de lima o de tinta con
borde de 3 px y sombra dura de 5 px, en el mismo idioma que las tarjetas.

| Pieza                 | Metáfora                                                    |
| --------------------- | ----------------------------------------------------------- |
| Inicio                | La taza del café de la mañana                               |
| Tablero               | Un corcho con fichas en columnas                            |
| Apuntar               | Un lápiz                                                    |
| Rastreos              | El radar de la marca                                        |
| Ficha                 | El expediente con su sello de goma                          |
| Detector de repetidas | Dos fichas superpuestas con una lupa                        |
| Enviar                | Avión de papel en el botón y sello «ENVIADA» al confirmarse |
| Pega                  | La banderita: la red flag, literal                          |
| Mover a…              | «⋮» de tres cuadrados                                       |

---

## 3. Componentes y microdetalles

### Insignia: un solo patrón para todas las etiquetas

`insignia` (styles.css): bloque plano sin borde, 24 px de alto como mínimo, 11 px en MAYÚSCULAS y
negrita, icono + texto. Nunca más ancha que su sitio: en una tarjeta estrecha (1366 px con todo
desplegado) el texto del encaje (`insignia-texto`) baja de línea en vez de cortarse. El color codifica el significado:

| Insignia     | Fondo / texto                                              | Icono                      |
| ------------ | ---------------------------------------------------------- | -------------------------- |
| Encaje alto  | Lima / `#111827`                                           | Estrella                   |
| Encaje medio | Gris de insignia / tinta                                   | Medio círculo              |
| Sin valorar  | Gris de insignia / lápiz                                   | Interrogación              |
| Tiro largo   | Humo suave / humo                                          | Flecha en parábola         |
| No encaja    | Humo / blanco (`#2a1208` de noche)                         | Banderita                  |
| Estado       | `estado-suave` / `on-estado`                               | Punto del color del estado |
| Contadores   | Gris de insignia o tarjeta / tinta, cifra en monoespaciada | —                          |

La pega no es insignia: es una línea en humo con la banderita y «Pega:» en negrita, la misma
banderita que la de «No encaja». Nada depende solo del color: todas llevan texto.

### Tarjeta del tablero

- Borde de 2 px y sombra dura de 3 px (4 px al pasar por encima, 8 px de lima al arrastrarla).
- Franja del color del estado a la izquierda.
- Arriba, la empresa como rótulo y el puesto en negrita, con el botón **«⋮» (Mover a…)** en su
  propia columna en la esquina: 48 px de zona de toque, `aria-label` «Mover a otro estado: puesto»
  y el menú de siempre. Es la alternativa con teclado y en el móvil al arrastrar.
- Debajo, lugar, pega e insignias (estado en el móvil, encaje y días) en una fila que baja de
  línea si no cabe: los textos largos nunca se solapan con nada.

### Tablero

- **Barra de herramientas** pegada a la cabecera: buscador (la ayuda va de marcador de posición) y
  el total de candidaturas en monoespaciada.
- **Columnas** sin borde, en gris de sección, con la franja del estado y el rótulo en mayúsculas.
  Se reparten el ancho (`flex-1` con un mínimo de 12,5 rem) y **Oferta, Descartada, Cerrada y las
  vacías salen plegadas** en una tira de 56 px con el total y el nombre en vertical; al pulsarla se
  despliega, y se despliega sola al mover o soltar una tarjeta en ella. Así cabe sin desplazamiento
  lateral en 1366, 1440 y 1600 px. Las tiras siguen siendo zonas donde soltar: al arrastrar encima,
  la tira se marca (borde de 3 px y lima suave) y el hueco es una ranura discontinua de 40 px al pie,
  sin la tarjeta dentro. No se despliega a medio arrastre: el CDK mide las columnas al empezar.
- La lista de cada columna deja 20 px abajo y 12 px a la derecha para la sombra de la última
  tarjeta.
- **Carril sin barra de desplazamiento** (`scrollbar-oculta`). Cuando no caben todas las columnas,
  en el lado con columnas ocultas hay un degradado de 64 px del lienzo a transparente (la excepción
  a la regla 3) y una **flecha lateral**: 48 px, superficie de tarjeta, borde de 2 px del trazo y
  sombra dura de 3 px, **sin lima** (receta en «Recetas»). Es un control flotante sobre las
  columnas, así que lleva sombra: una excepción a «secundario sin sombra». Va centrada en el
  tablero y, si este es más alto que la ventana, se pega a su borde (`sticky`).
- Cada flecha **avanza una columna** y la deja a 64 px del borde (`scroll-px-16`), fuera del
  degradado; el foco del teclado que entra en una columna oculta la trae entera con ese mismo
  margen. Si una flecha desaparece al llegar al final, el foco pasa a la otra. Al arrastrar una
  tarjeta se apagan y dejan pasar el puntero (manda el desplazamiento automático del CDK). La rueda
  con Mayús y el trackpad siguen moviendo el tablero. **En el móvil no hay flechas**: se desliza con
  el dedo.
- **Filtros del móvil**: el activo no copia el botón principal. Va en gris más oscuro, con una raya
  de tinta abajo, negrita y una marca de visto.

### Menú

- Menú lateral y barra inferior de tinta (`#111827`) en los dos modos, sin transparencias. De
  noche es el tono de las tarjetas y no el del lienzo (`#0b111e`): con `#0b1120` casi no se
  distinguía del fondo. Lo separa además su borde de 2 px.
- La barra del navegador en el móvil (`<meta name="theme-color">` de `web/src/index.html`) toma el
  color del lienzo: `#f9fafb` de día y `#0b111e` de noche, con un `meta` por modo
  (`media="(prefers-color-scheme: …)"`).
- **Sección activa**: fondo `#1f2937`, barra de lima a la izquierda (abajo en la barra del móvil),
  e icono y etiqueta en lima. El relleno de lima queda para la acción principal.

### Formularios

- Etiqueta **siempre arriba** (`floatLabel="always"` en cada `mat-form-field`; el proveedor global
  `MAT_FORM_FIELD_DEFAULT_OPTIONS` metía unos 100 kB en la carga inicial), en mayúsculas
  pequeñas y negrita. Los marcadores de posición sirven de ejemplo.
- Campos con borde de 2 px (3 px con el foco), sin sombra.
- «Añadir más datos» es un desplegable secundario: botón gris con ▾, nunca lima.
- El botón de guardar va separado del último campo; en el móvil, de ancho completo.

### Maquetación de página

Todas las páginas comparten el mismo padding (20 px en el móvil y 24 px desde `sm`, a la derecha
del menú lateral en el PC). La regla es una sola: **el contenido empieza en el mismo borde que el
título**, salvo dos excepciones que van centradas.

| Tipo                   | Páginas                    | Alineación                                                                 | Ancho máximo                                           |
| ---------------------- | -------------------------- | -------------------------------------------------------------------------- | ------------------------------------------------------ |
| Tablero                | Tablero                    | Izquierda, a todo el ancho                                                 | — (las columnas se reparten el ancho)                  |
| Lista o rejilla        | Rastreos, Más              | Izquierda                                                                  | `max-w-6xl` (Rastreos), `max-w-4xl` (Más)              |
| Lectura                | Ficha, Perfil, Importación, Estadísticas, Ajustes, Agentes | Izquierda                                                           | `max-w-5xl` (Ficha), `max-w-3xl` (las demás)           |
| Formulario suelto      | Apuntar                    | **Centrado**                                                               | `max-w-2xl`                                            |
| Estado vacío de página | Inicio (sin datos)         | Título a la izquierda; el estado vacío, **centrado** en el área de trabajo | `max-w-xl`                                             |
| Lista de tareas        | Inicio (con datos)         | Izquierda; desde `lg`, con un panel pegajoso a su derecha                  | `max-w-3xl` la lista; 320 px el panel (380 desde `xl`) |

Así, al cambiar de sección con el menú, el título no salta de sitio. Lo que va centrado es lo que
se lee como una sola pieza: un formulario corto o un mensaje.

### Más

Rejilla de tarjetas-enlace (2 columnas desde `sm`, 1 en el móvil), una por pantalla que existe hoy:
«Perfil y filtros», «Estadísticas», «Importar del registro» y «Ajustes». La quinta, «Agentes de
Claude» («Cuánto llevas usado hoy y qué ha hecho Claude.», con una terminal de icono), solo sale si
los agentes se pueden usar desde ahí: en el móvil y en la demo siguen siendo cuatro. Cada tarjeta es el
componente `tarjeta-enlace` (el icono, un svg de 24×24, va por `ng-content`) y es entera el enlace,
con icono en bloque gris, título con flecha y una línea de descripción; borde de 2 px, sombra dura
de 4 px que crece al pasar por encima y desaparece al pulsarla (se hunde), foco de 3 px y al menos
96 px de alto. Debajo, una línea en monoespaciada: «Los recordatorios y lo del día están en Inicio.»

### Estadísticas y Ajustes

Páginas de lectura de `max-w-3xl`, con «Volver a Más» y **sin relleno lima**: no tienen acción
principal. Cada bloque es una tarjeta de borde fino (`border-borde-fino`, sin sombra dura) con su
`h2`.

- **Estadísticas:** «Tus candidaturas» (total y barras por estado), «Enviadas por semana» (8
  semanas), «Respuestas» (en frases: «1 de 4 (25 %) han llegado a entrevista u oferta.» y «De media
  tardan 9 días en responder (calculado con 3).») y «Por qué se descartan». Las barras son el
  componente `lista-barras`: una lista en la que cada fila dice su etiqueta y su cifra en
  monoespaciada, y la barra (borde de 2 px, proporcional a la mayor, `aria-hidden`) solo acompaña.
  Por estado, cada barra lleva el color de su estado; por semana, el de Enviada; los motivos, gris.
  Una sección sin datos dice «Todavía no hay datos para esto.»; sin ninguna candidatura, la página
  enseña un estado vacío con «Ir al tablero» (con borde). Al final, la letra pequeña en
  monoespaciada dice que solo cuenta lo que está en la app y qué no entra en cada cifra.
- **Ajustes:** un bloque «Esta app» con el modo y la versión, otro «Agentes de Claude» (ver «Agentes
  y ejecuciones»), el de «Correo» (ver «Correo y envío»), el de «Móvil» (abajo) y una línea en monoespaciada con lo que
  llegará («Aquí llegarán el envío automático y el cambio del tope diario.»). «Esta app» y «Agentes
  de Claude» son un `dl` a dos columnas, con las etiquetas del mismo ancho para que los valores
  empiecen en la misma columna, y sin botones, salvo los de texto para reintentar. «Correo» no es un
  `dl`: es un estado en frases con sus botones (con borde; el único relleno es el de copiar el código).
  En la demo, el modo dice «Demo · datos inventados, se restablecen cada hora» y debajo, en
  frases, que se puede mover y editar candidaturas, que no se guarda nada para siempre y que no se
  usa Claude ni se envía ningún correo.
- **Móvil (F12):** en el PC, la lista de móviles vinculados con su último uso y, si lleva 60 días o
  más sin usarse, «Lleva N días sin usarse. Si ya no lo usas, desvincúlalo.» (en texto, no solo
  color). Cada fila lleva «Volver a vincular» (de texto) y «Desvincular» (borde rojo), los dos con
  confirmación; si uno falla, el error sale debajo de su fila. Debajo de la lista, «Vincular un
  móvil» con borde; sin ningún móvil, la frase «Vincula el móvil para ver tus candidaturas fuera de
  casa.» y el botón relleno. Si una recarga de la lista falla, la lista de antes se queda y el error
  sale debajo, con «Reintentar». Sin `Movil:DireccionRemota`, como «Correo» cuando aún no se puede
  conectar: «Aún no se puede vincular un móvil», una frase de qué falta y, en monoespaciada pequeña,
  dónde se pone; sin botones para vincular.
- **Diálogo «Vincular un móvil»** («Volver a vincular» si viene de una fila): propone «Mi móvil» o
  «Móvil N+1», ya seleccionado, así que Intro crea el QR. El QR va negro sobre blanco (también de
  noche) con su texto alternativo; debajo, qué hacer si no se abre (encender Tailscale) y «Esperando
  al móvil… Caduca a las HH:MM (X min)». Mientras está a la vista mira la lista cada 3 s y, en cuanto
  el móvil se vincula, lo dice; el aviso en vivo solo habla al crear el QR, en el último minuto y al
  caducar, nunca cada segundo. En el móvil el bloque se llama «Este móvil» y solo tiene «Desvincular
  este móvil», que lleva a `/vincular`. En la demo, «Apagado».

### Botones

| Tipo                | Aspecto                                                                                                       |
| ------------------- | ------------------------------------------------------------------------------------------------------------- |
| Principal (relleno) | `#111827` de día, lima de noche; sombra dura de 3 px; al pulsarlo se hunde (desplaza 3 px y pierde la sombra) |
| Secundario (borde)  | Borde de 2 px del color del trazo y texto de tinta (`on-surface`), sin sombra. De noche, gris claro: nada de lima |
| De texto            | Plano, en el color de los enlaces                                                                             |
| «Marcar enviada»    | El momento cumbre: lima también de día, borde de 3 px, sombra de 5 px y avión de papel                        |

De noche el primario de Material es el lima, y los botones de borde lo tomaban para el texto: todos
parecían de acento y el «Hecho» con `boton-acento` no se distinguía. Desde el 14/11/2026 el texto y
el velo de los de borde salen de `on-surface` (`material-theme.scss`): de día es el mismo `#111827`
de siempre y de noche, tinta clara. Solo `boton-acento` (lima) y `boton-peligro-borde` (rojo) llevan
color. Afecta a todas las pantallas: en la ficha, «Marcar enviada» con borde, «Buscar el CV» y
«Añadir recordatorio» pasan de lima a tinta clara de noche.

**Un solo relleno lima por pantalla.** De noche todos los principales son lima, así que en cada
pantalla solo uno va relleno: en la ficha, el cambio de estado («Buscar el CV» y «Añadir nota» van
con borde); en el tablero vacío, el «Nueva candidatura» del estado vacío (el de la cabecera se
oculta); en la bandeja de rastreos, el «Pasar al tablero» de la primera oferta pendiente; en Inicio,
«Nuevo recordatorio» (ver «Inicio y recordatorios»); en Importación, «Aplicar». Lo que lanza o
enseña una tarea de Claude nunca es ese relleno (ver «Agentes y ejecuciones»).

### Avisos

Snackbar plano, como una tarjeta: fondo de tarjeta, texto de tinta, borde de 2 px y sombra dura de
4 px. La acción va en negrita y en el color de los botones de texto: `#4d7c0f` de día y lima de
noche. Los de error, en el rol `error`. Tras cualquier cambio de estado el aviso ofrece
**«Deshacer»** durante 8 s (también con Ctrl+Z si el foco no está en un campo de texto o un
desplegable y no hay un diálogo abierto) y, si no se ha comentado, «Añadir nota»; al pasar a
Entrevista, en su lugar, «Apuntar la entrevista», que abre en la ficha el diálogo de recordatorio con
ese tipo. Deshecho el cambio,
el foco vuelve a la tarjeta en el tablero o al bloque «Cambiar estado» en la ficha.

### Aviso de la demo

En modo Demo, una franja fija arriba del contenido (a la derecha del menú lateral en escritorio)
dice «Demo con datos inventados: se restablece cada hora.». Va arriba y pegada al borde al bajar
(`sticky`), nunca abajo: en el móvil taparía la barra de pestañas. Lima con texto de tinta y una
raya de 2 px de tinta debajo, igual de día y de noche (#111827 sobre #a3e635, 11,9:1), con el
icono de información y el texto en negrita de 14 px. Es un `aside` con `aria-label="Aviso de la
demo"`, antes de `<main>`, sin `role="status"`: está desde que carga y no se anuncia. En Local, o
mientras no se sabe el modo, no sale.

### Estados vacíos

| Dónde                      | Ilustración                                                           | Texto principal                                    | Microcopy                                                                                     | Acciones                                                 |
| -------------------------- | --------------------------------------------------------------------- | -------------------------------------------------- | --------------------------------------------------------------------------------------------- | -------------------------------------------------------- |
| Inicio (sin nada apuntado) | Taza de café en un bloque de lima, centrada en la pantalla, sin marco | «Nada pendiente para hoy.» (Bricolage 800, 30 px)  | «De momento, café tranquilo.»                                                                 | «Buscar nuevas ofertas» (→ Rastreos) e «Ir al tablero»  |
| «Para hoy» sin nada        | — (aviso suave, ver «Hoy y recordatorios»)                            | «Todo despejado por hoy.»                          | «Tu próximo seguimiento es el mié 18 nov (5 tareas).», si hay algo en los próximos 7 días     | —                                                        |
| «Próximos 7 días» sin nada | —                                                                     | «Nada en los próximos 7 días.» (monoespaciada)     | —                                                                                             | —                                                        |
| Tablero sin candidaturas   | Página de clasificados con el hueco del anuncio                       | «Todavía no hay candidaturas.»                     | —                                                                                             | «Nueva candidatura»                                      |
| Columna vacía              | Ficha discontinua con chincheta del color del estado                  | «Sin candidaturas»                                 | Una frase por estado; Entrevista: «Nadie ha respondido todavía. Los procesos van a su ritmo.» | —                                                        |
| Rastreos sin rastreos      | El radar en un bloque de tinta                                        | «Todavía no hay rastreos.»                         | «El radar está encendido. Solo falta que pase algo por delante.»                              | «Buscar ofertas nuevas con Claude», si hay Claude        |
| Bandeja de rastreos a cero | Bandeja en un bloque de lima                                          | «Ya has mirado todas las ofertas de este rastreo.» | «Bandeja a cero. Hasta el próximo rastreo.»                                                   | Ir a otro rastreo, si tiene ofertas                      |

### Inicio y recordatorios

**Inicio** (hasta el 14/11/2026 se llamaba «Hoy»; decisión de Eduardo) responde a «¿qué tengo que
hacer hoy?». La ruta es `/inicio`, y `/` y los enlaces viejos a `/hoy` (con sus `?tipo=`, `?dia=` y
`?ver=`) llevan a ella. El nombre nuevo es el de la pantalla: «Para hoy», «Hechos hoy», «Hoy · 09:00»
y el atajo «Hoy» del diálogo hablan del día y no cambian. Por dentro (carpetas, clases y
`/api/panel/hoy`) sigue llamándose «hoy».

**Mosaico** (desde el 6/12/2026). Inicio es un mosaico de tarjetas de 2 px de borde y 16 px de
esquina, de hasta `max-w-6xl`, con 16 px entre tarjetas (20 px desde `sm`). Solo llevan sombra dura
las que se pulsan; el color queda para lo que pide atención: lima en «Entrevistas esta semana» y
naranja en «Enviadas sin respuesta». El resto va en neutro.

- **«Para hoy»**, la tarjeta grande: gris de sección (como las columnas del tablero) para que las
  tarjetas de los recordatorios se lean encima, título de 30 px (36 px desde `sm`) y el total en un
  bloque lima. Sin sombra dura: no se pulsa.
- **El lado**: arriba, «Esperan tu OK» (si hay algo); después, las cifras del resumen y, debajo,
  «Enviadas sin respuesta». Con un filtro puesto, «Esperan tu OK» y las enviadas no salen.
- **«Esperan tu OK»** (F12): los envíos que esperan a Eduardo, del que más lleva esperando al
  último. Como «Enviadas sin respuesta» (rótulo, cifra grande y una fila por envío con la flecha),
  pero en neutro. Cada fila es «Empresa · Puesto · lo que falta» («Correo sin enviar», «Envíala por
  LinkedIn», «Necesita tu ayuda», «¿Salió el correo?») y lleva a la ficha. En el móvil, donde la
  ficha está en lectura, el bloque termina con «Confírmalo en el PC.».
- **«Próximos 7 días»** en otra tarjeta gris y, debajo, «Más adelante» y «Hechos hoy», plegadas.

**Móvil** (por debajo de `lg`): una sola columna en el orden del HTML, que es el de lectura: «Para
hoy», «Esperan tu OK», las cifras (en dos columnas), las enviadas sin respuesta y el resto. No hay panel de detalle.
Como el calendario y las cifras quedan debajo de «Para hoy», **al filtrar desde ellos la vista sube**
al aviso del día (o a los chips, si es la cifra de las entrevistas) con `scrollIntoView({ block:
'start' })` y el foco se queda en «Quitar filtro» (o en el chip «Entrevistas»), con `preventScroll`.
El desplazamiento es suave salvo con `prefers-reduced-motion`. Al quitar el filtro no se mueve.

**Dos columnas desde `lg` (1024 px).** Decisión de Eduardo del 13/11/2026: las listas a la
izquierda y el lado a la derecha, de 288 px (380 px desde `2xl`, 1536 px), para que «Para
hoy» no se apriete a 1280 px. El lado ocupa todas las filas de la rejilla y la última (`1fr`) se
estira: no abre huecos entre las listas. **El resumen se pega arriba (`sticky`) solo con ventanas
de 52 rem de alto o más**: en las bajas se cortaría el calendario. Al elegir una tarjeta, el lado
enseña su **detalle**: una sola superficie de fondo de tarjeta y borde de 2 px, pegada arriba, que
si no cabe en la ventana se desplaza por dentro. En el estado vacío completo (la taza) no sale ni el
lado ni el resumen.

**Resumen.** Tres cifras y la semana, cada una en su tarjeta. Las cifras llevan a donde se ve el
detalle y los días filtran la lista.

- **Cifras**: «Candidaturas activas» (todas menos descartadas y cerradas), «Entrevistas esta
  semana» (recordatorios de tipo Entrevista **pendientes** de lunes a domingo, también los de un día
  ya pasado sin marcar; una entrevista hecha ya no cuenta) y «Tasa de respuesta»
  (la definición de Estadísticas). El rótulo (`etiqueta`) arriba y la cifra grande debajo, en la
  letra de los titulares (48 px, extranegrita). Dos arriba y la tasa abajo, a todo el ancho, con
  una línea que dice de dónde sale («2 de 8 enviadas han llegado a entrevista u oferta.»). Sin
  enviadas no se inventa un 0 %: sale una raya «—» (para el lector de pantalla, «Sin datos») y
  «Todavía no hay candidaturas enviadas.».
- **Colores.** «Candidaturas activas» y la tasa, en neutro (fondo de tarjeta). «Entrevistas esta
  semana» va en **lima solo si se puede pulsar**: si queda alguna pendiente esta semana en la lista.
  Con la cifra en 0, o sin la entrevista en la lista, va en neutro.
- **Cifras que se pulsan.** «Candidaturas activas» es un enlace al tablero y la tasa, a
  Estadísticas. «Entrevistas esta semana» es un botón (`aria-pressed`) que pone los filtros
  **Entrevistas + esta semana**: la lista enseña justo las que cuenta. Otro clic quita los dos. Si
  esta semana no queda ninguna entrevista pendiente, se queda en cifra. Se pulsa la tarjeta entera
  (el `::after` del enlace o del botón la cubre): sombra dura que se levanta al pasar el ratón y se
  hunde al pulsar, como las tarjetas-enlace de Más, y el anillo de foco alrededor. Arriba a la
  derecha, una flecha (`app-flecha-tarjeta`, decorativa); en las entrevistas, el **icono de
  filtrar** y, con el filtro puesto, una **marca ✓ en relleno invertido** y un marco interior de
  2 px. Los nombres accesibles lo dicen entero: «Candidaturas activas: 12. Ir al tablero»,
  «Entrevistas pendientes esta semana: 2. Ver solo esas entrevistas».
- **Barra de la tasa.** Bajo el porcentaje, una barra de 8 px del color de los enlaces (lima de
  noche, `#4d7c0f` de día) sobre una pista gris (`outline-variant`). Es decorativa (`aria-hidden`):
  el número ya está escrito. Sin enviadas no hay barra.
- **Esta semana**: siete botones de lunes a domingo (L M X J V S D) con el día del mes en
  monoespaciada. **Hoy** lleva el marco de 2 px del color del trazo, fondo de tarjeta y el número en
  negrita; los días con recordatorios pendientes, un punto redondo de 6 px del color de los enlaces.
  **Pulsar un día filtra la lista a ese día** y otro clic en el mismo lo quita: el elegido lleva el
  marco de 2 px del color de los enlaces, el fondo `despejado` y el número en negrita de ese color
  (`aria-pressed`). El nombre de cada uno es el texto entero, «miércoles 18 de noviembre: 2 tareas»
  (y «…, hoy: …» en el de hoy). Nada depende solo del color: el punto está o no está, y el marco
  también.
- **«Lo siguiente: lun 23 nov →».** Si de aquí al domingo ya no queda nada pendiente y lo hay más
  adelante, bajo el calendario sale esa línea (botón de texto) con el día del primero, que da la
  API (`resumen.siguienteDia`). Pulsarla filtra ese día. El lector de pantalla oye el día entero.

**Detalle.** Con el panel a la vista, el título de cada tarjeta es un **botón** (`aria-pressed`,
nombre «Ver detalle: título») en vez del enlace a la ficha, y un clic en cualquier parte de la
tarjeta que no sea un botón hace lo mismo. La tarjeta elegida lleva el borde entero y una barra de
4 px a la izquierda del color de los enlaces (`#4d7c0f` de día, lima de noche), como la sección
activa del menú. El panel enseña entonces:

- «Volver al resumen» (botón de texto), el título como encabezado, la insignia del tipo y la fecha
  con hora en monoespaciada, y las notas del recordatorio.
- Si es de una candidatura: una caja gris con la empresa (rótulo), el puesto y la insignia del
  estado; «Abrir la oferta» (se abre en otra pestaña, con su icono y el aviso para el lector de
  pantalla); las notas de la candidatura; el historial de estados, del más reciente al más antiguo,
  con el punto del color de cada estado; y **«Abrir ficha completa»**, con borde y a todo el ancho.
- Si es suelto: «Editar», con borde.
- **«✓ Hecho»**, con borde, bajo la fecha (si no está hecho ya): lo marca sin salir del panel, con
  el mismo aviso y su «Deshacer»; vuelve el resumen y el foco pasa a la tarjeta vecina. Si se
  deshace (con el aviso o con Ctrl+Z), en cuanto llega el panel nuevo vuelve a abrirse su detalle.
- **«Añadir recordatorio»**, con borde y a todo el ancho, encima de «Abrir ficha completa», si la
  candidatura sigue activa: abre el diálogo para esa candidatura sin pasar por su ficha.
- La ficha de la candidatura se pide al abrir el detalle: barra de progreso en un hueco fijo y, si
  falla, el error con `role="alert"` y «Reintentar» dentro del panel.

Esc o «Volver al resumen» lo cierran, y también volver a pulsar el título. Al abrirlo el foco va a
su encabezado y, al cerrarlo, a la tarjeta. La elegida va en la URL (`/inicio?ver=12`) y aguanta una
recarga. Si el recordatorio deja de estar a la vista (hecho, pospuesto o borrado), vuelve el
resumen. En el móvil el título sigue siendo el enlace a la ficha.

**Secciones.** «Para hoy · N» y «Próximos 7 días · N» son `h2` con el total. Lo secundario («Más
adelante», «Hechos hoy») va plegado en `seccion-plegable` con el aspecto suave, y no se pinta si
está vacío. Para que salgan en la lista de encabezados del
lector de pantalla, cada plegable lleva justo antes un `h2` oculto (`sr-only`) con su título: un
`role="heading"` dentro del `<summary>` no lo respetan todos los lectores, porque el summary ya es un
botón.

**«Próximos 7 días», por día.** Las tarjetas van agrupadas bajo un encabezado (`h3`) por día:
«Miércoles, 18 nov · 5 tareas» (con una, «1 tarea»), el día en negrita de 14 px y el total en
monoespaciada gris. Dentro, cada tarjeta dice solo la hora. 20 px entre grupos y 8 px entre
tarjetas. «Para hoy» no se agrupa: lo de hoy dice «Hoy · 09:00» y lo vencido, «Vencido · mar 3 nov».

**«Tareas».** Todos los contadores a la vista usan la misma palabra: los encabezados de día, el
aviso «Todo despejado» («… (5 tareas)»), los días del calendario («2 tareas», «sin tareas») y los
chips para el lector de pantalla. «Recordatorio» queda para el objeto («Nuevo recordatorio»).

**Filtros.** Encima de las listas, una fila de chips de un solo uso: «Todas» y, solo si tienen algo
pendiente, «Seguimientos», «Entrevistas», «Plazos», «LinkedIn» y «Otros», cada uno con su número
en monoespaciada.

- Filtran «Para hoy», «Próximos 7 días» y «Más adelante» (y «Hechos hoy», para que no desentone).
  «Enviadas sin respuesta» no son recordatorios de ningún tipo: con cualquier filtro puesto, no
  salen.
- Chip: 36 px de alto con 48 px de zona de toque (`::after`), esquinas de 2 px, fondo gris de caja
  interna. **El elegido no va relleno**: borde de 2 px y texto del color de los enlaces sobre fondo
  de tarjeta (`aria-pressed`). Es un `role="group"` con nombre («Filtrar las tareas por tipo») y
  se maneja con Tab y Espacio o Intro, como cualquier botón.
- El filtro va en la URL (`/inicio?tipo=Entrevista`, sin mirar mayúsculas) y aguanta una recarga.
  Pulsar «Todas» o el chip elegido lo quita. Si se hace lo último de un tipo, su chip desaparece y
  el filtro vuelve solo a «Todas».
- **Por día** (`/inicio?dia=2026-11-18`), desde el calendario del resumen o «Lo siguiente». Bajo los
  chips sale el aviso «Mostrando el **mié 18 nov** · Quitar filtro» («Quitar filtro» es un botón de
  texto y devuelve el foco a los chips). El lector de pantalla lo oye por un `role="status"` oculto
  que está siempre en la página y solo cambia de texto («Mostrando el miércoles 18 de noviembre»):
  una región que aparece de golpe no siempre se anuncia.
- **Por semana** (`/inicio?semana=esta`), solo desde la cifra de las entrevistas: de lunes a domingo
  de esta semana, con el aviso «Mostrando **esta semana** · Quitar filtro». Día y semana se
  excluyen: elegir uno quita el otro, y «Quitar filtro» quita los dos. Afecta a todas las secciones, y
  «Enviadas sin respuesta» no sale, porque no es de ningún día. Los números de los chips pasan a
  ser los de ese día.
- Los filtros se suman. Los que se corrigen solos (un tipo sin nada, un `?ver=` que ya no está)
  esperan al panel que se pide al entrar: el que quedó de la visita anterior puede no tener lo que
  se apuntó después. Con un filtro puesto, las secciones que se quedan vacías no se pintan
  (tampoco el aviso «Todo despejado») y las plegadas que tengan algo salen abiertas. Si no queda
  nada: «Nada para ese día.» (o «Nada de «Entrevistas» para ese día.», o «… esta semana.») en
  monoespaciada gris, con
  «Quitar filtro» con borde.
- Sin barra de búsqueda: con estos volúmenes sobra.

**Tarjeta de recordatorio** (`app-tarjeta-recordatorio`, la misma en Inicio y en la ficha). Decisión de
Eduardo del 13/11/2026, que manda sobre la regla del marco:

- **Una sola superficie.** Fondo de tarjeta, borde de 1 px casi transparente (`borde-fino`) y sin
  sombra dura. De noche la tarjeta (`#111827`) es algo más clara que el lienzo (`#0b111e`); de día,
  blanca sobre `#f9fafb`. Al pasar el ratón o con el foco del teclado dentro, el borde pasa a lima
  suave (`borde-fino-activo`).
- **Compacta, en dos bloques.** A la izquierda, tres líneas: (1) la insignia del tipo y la fecha
  («mié 18 nov · 09:00») en monoespaciada y gris de lápiz; (2) el título en negrita de 16 px; (3) la
  empresa como rótulo y la insignia del estado, si es de una candidatura. Las notas, si las hay, van
  debajo en gris. A la derecha, centradas en vertical, las acciones: «✓ Hecho», «Posponer ▾» en lo
  de hoy y en lo de los próximos 7 días, el icono de la oferta si la hay y «⋮». Mide unos 78 px de
  alto la suelta y 106 px la de una candidatura (antes, 127 y 165).
- **Sin redundancia.** En Inicio, si el título guardado de un recordatorio de candidatura es el que se
  pone solo («Seguimiento: puesto en empresa», «Entrevista en empresa», «Plazo de empresa» o el
  antiguo «Preguntar cómo va empresa»), la tarjeta enseña **solo el puesto**: el tipo ya lo dice la
  insignia y la empresa va en la línea de debajo. Un título escrito a mano («Plazo de la prueba
  técnica») sale tal cual. Lo guardado no se toca, y el título entero sigue en los `aria-label`
  («Hecho: Entrevista en Consultora Ejemplo, Desarrollador .NET»), en el panel de detalle, en los
  avisos y en la ficha, donde no hay línea de empresa.
- **Abrir la oferta.** Si la candidatura tiene URL, un icono discreto (la flecha que sale de la
  caja, gris de lápiz; del color de los enlaces al pasar el ratón o con el foco) junto a «⋮». Se
  abre en otra pestaña (`rel="noopener noreferrer"`), se llama «Abrir la oferta de {puesto} en otra
  pestaña» y su zona de toque es de 48 px. No elige la tarjeta.
- **Estrecha.** La tarjeta mide su propio ancho (`@container`): con menos de 32 rem (el móvil y la
  columna de la ficha) las acciones bajan debajo, con los iconos al final de la fila. Ahí los
  botones llevan 12 px de relleno lateral (16 px en la ancha), 6 px entre ellos y los iconos se
  pegan al borde (`-mr-2`): «Hecho», «Posponer», la oferta y «⋮» caben en una fila a 360 px.
- **Acciones en columna.** En la tarjeta ancha de Inicio, la que no tiene oferta guarda su hueco
  (40 px, lo que mide el icono): «Hecho» y «Posponer» quedan alineados en toda la lista.
- **Título sin subrayar.** Tinta en reposo; al pasar el ratón o con el foco, el color de los enlaces
  (`#4d7c0f` de día, lima de noche: el lima no se lee sobre blanco). Si es de una candidatura es el
  enlace a su ficha: cursor de mano, cambio de color y, con el teclado, un anillo de 3 px del color
  primario separado 2 px. Su zona de toque es de 48 px gracias a un `::after`, sin engordar la
  tarjeta.
- **Insignias de tipo**, en gris de insignia, con icono de trazo editorial de 20×20 y puntas
  cuadradas, y siempre con texto: sobre de vuelta (Seguimiento), dos bocadillos (Entrevista),
  megáfono (Publicación en LinkedIn, sin el logotipo ajeno), reloj de arena (Plazo) y chincheta
  (Otro).
- **«Vencido · mar 3 nov»** es una insignia en humo sobre humo suave (4,9:1 de día y 8,9:1 de
  noche) y sustituye al día: al lado queda solo la hora. Lo de hoy dice «Hoy · 09:00».
- **Hecho.** Insignia gris «Hecho», título tachado y en gris de lápiz, y el botón pasa a
  «Pendiente otra vez».
- **«Se cerró solo al pasar a Entrevista»** (u Oferta): en «Hechos hoy», el seguimiento que se dio
  por hecho al mover la candidatura lleva esa línea en monoespaciada de 12 px y gris de lápiz, para
  que no parezca hecho a mano. Lo dice la API (`cerradoAlPasarA`, sacado del historial). Es la
  opción por defecto mientras Eduardo no diga otra cosa: quitarla es borrar ese bloque de la
  plantilla.
- **Botones** de 48 px de alto. «Hecho» lleva una marca de visto delante; «Posponer» y «⋮» abren un
  menú y llevan el título en el `aria-label` («Más acciones: Entrevista en…»).
- **Posponer.** Lo vencido y lo de hoy se cuentan desde hoy: «Mañana», «Dentro de 3 días» y «Dentro
  de una semana», cada una con su fecha al lado. **Si mañana es sábado o domingo, la primera es «El
  lunes»** (y no se repite un día: un viernes quedan «El lunes» y «Dentro de una semana»). Lo de
  los próximos 7 días se cuenta desde su propio día, para no adelantarlo: «Un día después», «3 días
  después» y «Una semana después» (o «El lunes»). Siempre al final, «Cambiar fecha u hora…».

**Un solo relleno: «Nuevo recordatorio».** Decisión de Eduardo del 14/11/2026. El único botón
relleno de Inicio es **«+ Nuevo recordatorio»**, en la cabecera (tinta de día, lima con texto oscuro
de noche): es la llamada principal de la pantalla, también en el estado vacío, donde «Buscar nuevas
ofertas» e «Ir al tablero» van con borde.

- **«✓ Hecho» de «Para hoy»**: ya no va relleno. Lleva el contorno con acento (`boton-acento`):
  borde de 2 px y texto del color de los enlaces (lima de noche, `#4d7c0f` de día). Todos los de
  «Para hoy», no solo el primero.
- **«Hecho» de lo demás** (próximos, más adelante, la ficha y el panel de detalle): el contorno
  normal, del color del trazo.
- En el panel de detalle todo va con borde o de texto. En la ficha manda el cambio de estado.

**«Para hoy» sin nada: aviso «Todo despejado».** No es una tarjeta: fondo de papel (sobre el gris de
la sección), raya de 3 px a la izquierda (lima de noche, `#4d7c0f` de día) y texto normal de
14 px. Dice «Todo despejado por hoy.» y, si hay algo en los próximos 7 días, «Tu próximo seguimiento
es el **mié 18 nov** (5 tareas).», con el día del primero y las tareas de **ese día** (no las de
toda la sección). Si lo primero
no es un seguimiento dice «Lo próximo es el…», para no llamar seguimiento a una entrevista.

**Enviadas sin respuesta.** Tarjeta naranja (`#fdba74`, igual en los dos modos, con `#111827`
encima: 10:1), con el rótulo y el total en cifra grande. El total las cuenta todas, también las de
más de un mes: «11» con dos filas y «Y 9 más llevan más de un mes sin respuesta.». Si solo hay
antiguas: «9» y «Las 9 llevan más de un mes sin respuesta.» (con una, «Lleva más de un mes sin
respuesta.»). Nunca 0 con enviadas esperando. Cada fila es un enlace de 48 px a la ficha, separada
por una raya fina, con una **flecha decorativa a la derecha** (la de las tarjetas de cifras): en el
móvil no hay ratón que descubra que se pulsa. Al pasar el ratón, subrayado.

**Diálogo de recordatorio.** El de siempre (borde de 2 px y sombra dura). «Para: puesto · empresa»
es una caja interna gris. Día y hora, en dos columnas desde `sm`.

- **Tipo.** Botones de radio a la vista (`radiogroup`), en **dos columnas también en el móvil** y
  filas de 48 px: en una sola columna, la hora quedaba bajo el pliegue a 390×844.
- **Tipo inicial.** En Inicio, «Publicación en LinkedIn». Desde una candidatura (la ficha o el panel
  de detalle), según su estado: «Entrevista» en Entrevista, «Plazo» en Oferta y «Seguimiento» en
  lo demás.
- **Título.** Viene puesto según el tipo y lo sigue mientras no se escriba otro: «Publicar en
  LinkedIn», «Entrevista en {empresa}», «Plazo de {empresa}» y «Seguimiento: {puesto} en
  {empresa}», el mismo que pone la API al programar el seguimiento sola (antes, «Preguntar cómo va
  {empresa}»).
- **Atajos de día.** Sobre el campo «Día», tres botones de texto de 48 px en un grupo («Poner el
  día»): «Hoy», «Mañana» y «En una semana». Ponen el día sin abrir el calendario y el elegido
  queda marcado (`aria-pressed`). Bajo el campo se lee en qué cae («Martes 17 de noviembre.») y,
  si ya ha pasado, «…: ya ha pasado, saldrá como vencido.».
- **Hora.** Opcional y a las 09:00 por defecto («Hora (opcional)», «Si la dejas vacía, a las
  09:00.»), **salvo en una entrevista, que la exige** (decisión de Eduardo del 14/11/2026): el
  campo pasa a «Hora», empieza vacío, la ayuda dice «Obligatoria: es una entrevista.» y, sin ella,
  no guarda y sale «Pon la hora de la entrevista.» en el campo. Al cambiar el tipo a Entrevista,
  las 09:00 que se pusieron solas se vacían (y vuelven al pasar a otro tipo); la hora que ha
  escrito el usuario se respeta. Una entrevista ya guardada conserva la suya, aunque sean las
  09:00. La API lo valida igual (400 en `hora`).
- **Hora que no existe.** La noche de marzo en que el reloj salta de las 02:00 a las 03:00, de
  02:00 a 02:59 no hay hora: el campo avisa antes de guardar, «Esa hora no existe ese día: el reloj
  se adelanta de 02:00 a 03:00.» (también si se elige el día después de la hora), y la API da 400
  en `hora` con el mismo texto. Al posponer no se pregunta: pasa a las 03:00.

**Carga y error.** Barra de progreso en un hueco fijo bajo la cabecera, y el error en el rol
`error` con `role="alert"` y «Reintentar», como en la ficha.

### Agentes y ejecuciones

Desde la F7b (noviembre de 2026) la app lanza tareas de Claude desde el PC: **analizar el encaje**
(en la ficha), **leer el texto libre del registro** (en Importación) y, desde la F7c, **lanzar un
rastreo** (en Rastreos). Cada lanzamiento es una
«tarea de Claude» y se enseña siempre con la misma tarjeta. En pantalla se dice «tarea», en
femenino («Hecha», «Cancelada»); «ejecución» queda para el código.

**Reglas de todo lo de Claude:**

1. **Sin relleno lima y sin `mat-flat-button`.** Lanzar, cancelar y reintentar van con borde
   (`mat-stroked-button`) o como botón de texto. Un spec lo comprueba en la tarjeta.
2. **Un solo relleno por pantalla, y no es el de Claude.** En la ficha sigue siendo el cambio de
   estado; en Importación, «Aplicar»; en Rastreos, el «Pasar al tablero» de la primera oferta
   pendiente. `/agentes` y Ajustes no tienen ninguno.
3. **«Uso estimado» en porcentaje del tope, nunca en USD.** Claude Code va con la suscripción, así
   que no se cobra aparte: no sale ninguna cifra en dólares en ninguna pantalla (decisión de
   Eduardo del 14/11/2026; textos aprobados el 23/11/2026). Por dentro la API sigue dando los
   importes en su equivalente en USD; el front los pasa a porcentaje en `textos-ejecucion.ts`, y un
   spec comprueba que ningún texto lleva «USD».
4. **Claude propone y Eduardo decide.** Nada se descarta ni se añade solo: una oferta cerrada
   ofrece descartarla, y lo leído del registro pasa por la vista previa.
5. **Lo que viene de Claude se pinta como texto**, nunca como HTML.
6. **Solo desde el PC.** En el móvil y en la demo no sale ningún botón de Claude ni se llama a
   `/api/agentes`.

**Tarjeta `estado-ejecucion`** (`app-estado-ejecucion`, en `web/src/app/agentes/components/`). Va
dentro de otra tarjeta, así que sigue la excepción de los recordatorios: una sola superficie con
borde fino (`borde-fino`), fondo de tarjeta y sin sombra dura. De arriba abajo:

- **Insignia del estado**, con icono de trazo editorial de 20×20 y texto; nunca depende solo del
  color:

  | Estado de la API | Insignia          | Icono                 | Fondo / texto            |
  | ---------------- | ----------------- | --------------------- | ------------------------ |
  | En cola          | «En cola»         | Reloj                 | Gris de insignia / tinta |
  | En curso         | «En curso»        | Flecha que da vueltas | Gris de insignia / tinta |
  | Ok               | «Hecha»           | Visto                 | `ok-suave` / `on-ok`     |
  | Error            | «No ha salido»    | Aspa                  | `error` al 8 % / `error` |
  | Cancelada        | «Cancelada»       | Círculo tachado       | Gris de insignia / tinta |
  | (ya no existe)   | «No se encuentra» | Interrogación         | Gris de insignia / tinta |

  El rojo de «No ha salido» sobre su 8 % da 5,6:1 de día y 9:1 de noche.
- **La frase del estado**, en un `role="status"` con `aria-live="polite"`:

  | Cuándo                    | Texto                                                                               |
  | ------------------------- | ----------------------------------------------------------------------------------- |
  | En cola, sin nada delante | «En cola: empieza en unos segundos.»                                                |
  | En cola, con otra delante | «En cola: hay otra tarea de Claude en marcha.»                                      |
  | Otro programa usa Claude  | «Esperando: la tarea de los lunes está usando Claude. Empieza sola cuando termine.» |
  | En curso                  | «Analizando el encaje… · 1 min 20 s (máximo 5 min)» o «Leyendo el registro… · …»    |
  | Se ha pedido cancelar     | «Cancelando… se parará en unos segundos.»                                           |
  | Hecha                     | «Hecha en 2 min 10 s · uso estimado: 1 % del tope de hoy»                           |
  | No ha salido              | «No ha salido. {el motivo que da la API, que dice qué hacer}»                       |
  | Cancelada sin empezar     | «Cancelada antes de empezar. No ha usado nada de tu tope.»                          |
  | Cancelada a medias        | «Cancelada antes de terminar · uso estimado: …»                                     |
  | La API ya no la encuentra | «Ya no se encuentra esta tarea de Claude: no se puede saber cómo acabó. Si la necesitas, tendrás que pedirla de nuevo.» |

  Quien tiene ocupado a Claude se dice con un nombre humano: «la tarea de los lunes», «tu sesión de
  /empleo en Claude Code», «otra ventana de RadarEmpleo» u «otro programa».
- **El reloj** («· 1 min 20 s (máximo 5 min)») va al lado de la frase y fuera de la región que se
  anuncia, para que el lector de pantalla no lo repita cada segundo. Solo corre en curso y con la
  pestaña a la vista.
- **Barra de progreso** indeterminada de 2 px, solo en curso. Con `prefers-reduced-motion` no sale:
  la insignia y la frase ya lo dicen.
- **Avisos rojos**, si el registro o el perfil cambian mientras trabaja Claude: «Ojo: tu registro
  de candidaturas ha cambiado mientras trabajaba Claude. Si no lo has tocado tú, revísalo.» (y lo
  mismo con «tu perfil de búsqueda»). Sin nombres de archivo. Es un bloque suave, no una alarma:
  raya de 4 px a la izquierda en `error`, fondo de `error` al 8 %, triángulo de aviso en rojo y el
  texto en tinta, con `role="alert"`.
- **«Cancelar la tarea»** (en cola y en curso) con borde rojo (`boton-peligro-borde`) y
  **«Reintentar»** (en «No ha salido» y «Cancelada») con borde normal. Los dos miden 48 px, llevan
  la tarea y la empresa en su nombre accesible («Cancelar la tarea: Análisis del encaje · Acme») y,
  mientras se manda la petición, se desactivan y dicen «Cancelando…» o «Reintentando…»: un doble
  clic no manda dos. Reintentar crea una tarea nueva y la tarjeta pasa a enseñarla.
- **Pausa de 600 ms contra el doble toque.** En la ficha y en Importación la tarjeta sale justo
  donde estaba el botón que la lanzó: el segundo toque de un doble toque caería en «Cancelar la
  tarea». Por eso, con `protegerDobleToque`, «Cancelar la tarea» no hace caso a los toques durante
  los primeros 600 ms (algo más de lo que dura un doble toque).
- **Foco.** La tarjeta es un grupo con nombre («Tarea de Claude: …») y se puede enfocar: si el
  botón que tenía el foco desaparece al cambiar el estado, el foco vuelve a la tarjeta y no a
  `<body>`.

**Uso estimado.** Siempre respecto al tope del día, con espacio de no separación entre la cifra y
su unidad («3 %», «5 min») para que no se partan de línea:

| Caso                                      | Texto                                                                |
| ----------------------------------------- | -------------------------------------------------------------------- |
| Con el coste                              | «uso estimado: 1 % del tope de hoy»                                  |
| Ha gastado algo, pero no llega al 1 %     | «uso estimado: menos del 1 % del tope de hoy»                        |
| No ha gastado (una oferta cerrada)        | «no ha usado nada de tu tope de hoy»                                 |
| En curso                                  | «uso estimado: como mucho el 3 % del tope de hoy»                    |
| Terminada sin saber el coste              | «uso estimado: no se sabe, como mucho el 3 % del tope de hoy»        |
| De otro día                               | lo mismo, con «del tope diario»                                      |
| El día entero                             | «Uso estimado de tu suscripción hoy: 3 % del tope»                   |
| El día, sin usar                          | «Hoy aún no has usado Claude»                                        |
| El día, sin gasto pero con algo en marcha | «Hoy aún no has usado nada; Claude tiene trabajo en marcha»          |
| Lo reservado                              | «Reservado para lo que está en marcha: hasta el 4 % del tope de hoy» |

Debajo de cada botón que lanza una tarea, en letra pequeña y gris: «Usa un poco de tu tope
diario de Claude.».

**Variante compacta** (`compacta`), para la lista de `/agentes`: sin marco y sin barra, la insignia
y la frase en una línea con los botones a la derecha («Cancelar», corto). No anuncia nada (serían
cincuenta a la vez), el aviso rojo es una línea corta en `error` («Ojo: cambió tu registro de
candidaturas mientras trabajaba Claude.») y un error solo da el motivo, porque la insignia ya dice
«No ha salido».

**Página `/agentes`** («Agentes de Claude», página de lectura de `max-w-3xl` con «Volver a Más»).
Descripción: «Cuánto llevas usado hoy de tu tope y qué ha hecho Claude: lo que salió bien y lo que
no.». Sin relleno lima.

- **«Uso de hoy»**: tarjeta de borde fino con la frase del uso en grande (18 px, seminegrita) y en
  tinta, sin rojo ni ámbar: se lee de un vistazo sin parecer un aviso. Debajo, lo reservado si hay
  algo en marcha.
- **«Últimas tareas»**: las 50 últimas, agrupadas por día («Hoy», «Ayer» o la fecha, en
  monoespaciada y mayúsculas); cada día, una tarjeta de borde fino con sus filas separadas por una
  línea fina. Cada fila: el nombre de la tarea («Análisis del encaje», «Lectura del registro») con
  la hora en monoespaciada a la derecha, como un registro; el enlace a la candidatura («puesto en
  empresa», subrayado y con 48 px de toque); y la tarjeta compacta. «Reintentar» solo sale en la
  última de cada tarea y candidatura. Al terminar, reintentar o perderse una tarea, la lista y el
  uso se refrescan sin vaciarse. Si el foco estaba en la tarjeta («Reintentar», «Cancelar»), al
  llegar la lista pasa a la tarjeta de esa tarea (tras reintentar, la de la nueva) o, si el filtro
  ya no la enseña, al chip del filtro puesto: no se queda en la fila vieja ni cae en `<body>`.
  - **Recuento y filtro**, encima de la lista: «Hoy: 3 tareas · 1 sin resolver» (solo lo lanzado
    hoy y solo los fallos que no salieron bien después; «N tareas» cuenta filas y «sin resolver»,
    tareas distintas: un error y su reintento, que también falló, son 1; si están todos resueltos, «Hoy: 3 tareas ·
    todo salió bien», o «Hoy: 3 tareas · ningún fallo sin resolver» si hoy queda algo en marcha o
    cancelado; sin fallos, «Hoy: 3 tareas»; si hoy llena la lista, «Hoy: 50 o más tareas») y
    tres chips con `aria-pressed`, como los del Tablero en el móvil: «Todas», «Sin resolver» y «En
    marcha». El filtro vale para todos los días; «Sin resolver» deja fuera los resueltos y enseña
    también lo que está en marcha de una tarea con un error sin resolver (el reintento no desaparece
    con el filtro puesto) y, si ese reintento se canceló y es lo último de la tarea, también la
    cancelada, que es la que lleva «Reintentar». «Hoy» es el día del reloj de Madrid y cambia a medianoche con la página
    abierta. Lo que deja el filtro se anuncia en un `role="status"`: cuántas tareas quedan («2
    tareas», solo para el lector de pantalla: la lista ya se ve) o, si no deja nada, por qué, también
    a la vista («No queda nada sin resolver.», «Ahora mismo no hay ninguna tarea en marcha.»).
  - **Errores ya resueltos**: si la misma tarea con la misma candidatura salió bien después, justo
    debajo del nombre y la hora sale «Resuelto: después salió bien.» y solo la tarjeta de estado va
    atenuada (60 %): el nombre, la hora y el enlace siguen a contraste completo.
  - **Errores que ya se volvieron a lanzar**: un error sin resolver que no es el último de su
    tarea y candidatura (por eso no lleva «Reintentar») dice debajo, sin atenuar, «Ya se volvió a
    lanzar: mira la más reciente.».
  - **«Ver en Importación»**: en la última lectura del registro que ha terminado, si terminó bien
    (Importación enseña esa, no las anteriores). Mientras hay otra en cola o en curso, el enlace
    sigue en ella.
- **Estado vacío**: una terminal en un bloque de tinta con el cursor en lima, «Todavía no has
  lanzado ninguna tarea de Claude.», «Se lanzan desde la ficha de una candidatura o desde
  Importación.» en monoespaciada, e «Ir al Tablero» e «Ir a Importación», con borde. Sin marco: va
  debajo de «Uso de hoy» y no es el estado vacío principal de la página.
- **Sin agentes**: solo la explicación, en un panel sereno con una «i» (no es un error): en la
  demo, «En la demo no se usa Claude: los agentes están apagados.»; desde el móvil, «Los agentes de
  Claude solo se pueden usar desde el PC donde está instalada la app.»; apagados, dónde se
  encienden. Si la API los rechaza estando en el PC, «Ahora mismo no se puede usar Claude desde
  aquí. Vuelve a comprobarlo en un momento.» con «Volver a comprobar» (de texto). Mientras espera,
  el botón dice «Comprobando…»; si no sirve, debajo sale «Claude sigue sin poder usarse desde
  aquí. Prueba otra vez en un momento.» (o el fallo que dé la API) en un `role="status"`; si
  contesta bien, el foco va al título de «Uso de hoy». Si es un reintento del uso el que da 403,
  el foco va a la explicación, nunca a `<body>`.

**Bloque «Agentes de Claude» de Ajustes.** Un `dl` como el de «Esta app»:

| Fila        | Qué dice                                                                                                                  |
| ----------- | ------------------------------------------------------------------------------------------------------------------------- |
| Estado      | «Encendidos»; sin agentes, «Apagados», «Solo desde el PC» o «No disponibles ahora», cada uno con una línea de explicación |
| Uso de hoy  | La frase del uso, lo reservado y «No se cobra aparte: sale del mismo cupo que usas con Claude Code.»                      |
| Tope diario | «Lo fija la app; por ahora no se cambia desde aquí.»                                                                      |
| Claude Code | La versión en monoespaciada; si no es la probada, lo dice y recomienda la probada si alguna tarea falla                   |

Debajo, el enlace «Ver las tareas de Claude», que lleva a `/agentes`. Sin agentes solo sale la fila
del estado. Si la consulta falla: «No se ha podido consultar el uso de hoy. Vuelve a probar en un
momento.» con «Reintentar».

**En la ficha.** En el bloque del inconveniente y el análisis, todo con borde:

- **«Analizar encaje con Claude»** («Volver a analizar el encaje» si ya se ha hecho), solo si se
  puede lanzar y la candidatura no está descartada ni cerrada. Mientras arranca dice «Lanzando…».
- Al lanzarla sale la tarjeta, que recibe el foco. **El botón va debajo de la tarjeta y del
  resumen**: así, al terminar, la tarjeta no salta de sitio y lo siguiente (volver a analizar o
  descartar) queda en el orden en que se lee.
- Al terminar bien, la ficha se recarga sola y el aviso dice «Encaje actualizado: Sin valorar →
  Medio.» (o «Encaje sin cambios: …»).
- **Oferta cerrada.** Si la oferta ya no está publicada, la tarea termina sin gastar y el aviso
  pregunta «La oferta de {empresa} ya no está publicada. ¿La descartas?», con la acción
  «Descartar». En la ficha queda el botón **«Descartar: oferta cerrada»**, con borde rojo. Los dos
  abren el diálogo de siempre con Descartada y el motivo «Oferta cerrada» ya elegidos y el foco en
  ese motivo. Nunca se descarta sola.
- Si se edita la ficha mientras Claude la analiza, el aviso sale **dentro del diálogo** de edición:
  «Esta candidatura ha cambiado mientras la editabas (en otra pestaña o con un análisis de Claude).
  Si recargas la ficha, lo que has escrito aquí no se guarda.», con «Recargar la ficha» y «Guardar
  cambios» desactivado.

**En Importación.** Todo lo de Claude va en una caja interna gris, bajo el resumen:

- El aviso «Hay unos N envíos escritos como texto, fuera de la tabla: Claude puede leerlos.» y el
  botón con borde **«Extraer el texto libre con Claude»**. Debajo: «Claude solo lee: verás lo que
  encuentre antes de añadir nada. Usa un poco de tu tope diario de Claude.».
- Mientras trabaja, la tarjeta (con la pausa contra el doble toque) y «Puede tardar un rato si el
  texto es largo. Puedes salir: la tarea sigue y la verás aquí al volver.».
- **Vista combinada.** Al terminar, la misma lista enseña la tabla y lo leído juntos. Lo primero es
  una línea que dice qué se está viendo, **«Tabla + N leídas del texto libre con Claude»**, con un
  icono de capas (dos fuentes juntas) y «Ver solo la tabla» con borde. Lleva marco fino, como las
  tarjetas de `/agentes` y Ajustes: con el trazo grueso parecía una fila más de la lista.
- **«Leída con Claude».** Cada fila que sale del texto libre lo dice junto a la fecha, en gris de
  lápiz y con las mismas capas. Sin color de aviso: solo dice de dónde viene.
- **El estado que lee Claude.** «Estado leído por Claude: compruébalo en tu archivo.» lo llevan
  las filas cuya línea no dice ese estado y todas las nuevas en Entrevista, Oferta, Descartada o
  Cerrada. Si cambiaría una candidatura que ya tienes sin respaldo, o a uno de esos estados, sale
  «Para revisar»: del texto libre solo Preparada y Enviada cambian solas. Las filas de la tabla,
  como siempre.
- **«Se quedan fuera (N)»** y **«Dudas de Claude (N)»** van plegadas en `seccion-plegable`, con
  una línea que explica qué son y cada elemento como texto.
- **«Ver lo que ha leído».** Si la tarea terminó mientras estabas fuera: «Claude terminó de leer el
  texto libre (hace 12 min).», con «Ver lo que ha leído» (con borde) y «Extraer otra vez» (de
  texto). Así no hay que volver a extraer, y a gastar, por haber salido.
- Si el registro cambia después de extraer: «Tu archivo ha cambiado y lo que leyó Claude ya no
  vale. Vuelve a extraer el texto libre si lo necesitas.», vuelve a la tabla y el foco va al botón
  de extraer.

### Texto de la oferta (F8)

Para cuando la app no puede leer la oferta (LinkedIn pide iniciar sesión): se pega su texto y el
análisis del encaje y la preparación lo usan en lugar de la página. Es el componente
`app-panel-texto-oferta`, un bloque más de la ficha (tarjeta sin borde grueso, con su `h2`), entre
«Datos / Recordatorios» y «Historial y notas». **Todo con borde o de texto**: el relleno de la ficha
sigue siendo el del cambio de estado.

- **Sin texto, plegado.** La ayuda («¿La app no puede abrir la oferta? Pasa a menudo con LinkedIn.
  Ábrela tú, copia el texto del anuncio y pégalo aquí…»), «Abrir la oferta» si hay enlace (como en
  la cabecera) y el botón con borde **«Pegar el texto de la oferta»**, que abre el campo con el
  foco dentro. En una descartada o cerrada sin texto, el bloque no sale.
- **El campo.** Etiqueta arriba, 6 filas, Cancelar (de texto) y «Guardar el texto» (con borde); en
  el móvil, a todo el ancho. Cerca del máximo, el contador en monoespaciada «18 500 de 20 000»; pasado,
  en rojo y con «· sobran N». Los errores (el 400 y el 413) salen debajo del campo. Lo que se está
  pegando no se cierra aunque llegue otro texto del servidor: entonces avisa «Mientras tanto se ha
  guardado otro texto. Si guardas el tuyo, lo reemplaza.», con «Ver el guardado».
- **Con texto.** En una caja gris, plegado a 6 líneas con «Ver todo» / «Ver menos» (el relleno va
  fuera del recorte, para que no asome media 7.ª línea), y Editar y Quitar (rojo, de texto) junto
  al título. **Quitar** avisa «Texto de la oferta quitado.» con «Deshacer» durante 8 s.
- **Al guardar**, el foco va al título del bloque y, si se puede analizar, el aviso sugiere
  hacerlo («Ya puedes analizar el encaje.» o «Vuelve a analizar el encaje para que lo tenga en
  cuenta.») con **«Ir al análisis»**, que solo lleva al botón: no lanza nada.
- **409.** Como al editar la ficha: aviso rojo dentro del bloque con «Recargar la ficha»; se va
  solo en cuanto llega la ficha nueva.
- **Enlace.** Al editar la ficha, si el enlace escrito es otra oferta, el campo avisa «Si cambias
  el enlace, se quitará el texto de la oferta que pegaste.»; al guardar, si la API lo ha quitado,
  el aviso lo dice y pide pegar el de la nueva.

### Texto en Markdown (análisis y notas)

El análisis de la ficha y las notas de una candidatura (en la ficha y en el detalle de Hoy) se
pintan con `app-texto-markdown` y `saltosDeLinea`: negritas, listas y enlaces aplicados, cada Intro
es un salto y el HTML no se interpreta, se enseña escrito («Hablé con <Recursos> hoy» se lee
entero). La pega, el comentario de un cambio de estado y las notas de un recordatorio siguen como
texto tal cual: son cortos.

Sabido y aceptado: un texto escrito sin pensar en Markdown puede cambiar de aspecto.

- `---` (o `===`) debajo de una línea la convierte en título.
- Una línea que empieza por número y punto («2024. Buen año») sale como lista numerada; con `- `,
  como lista.
- Cuatro espacios delante de una línea la pintan como código.
- Varias líneas en blanco seguidas se quedan en una sola separación.

**En Rastreos** (F7c). Arriba, junto al selector de rastreo, dos botones con borde:

- **«Buscar ofertas nuevas con Claude»** va primero: pide a Claude un rastreo nuevo. Solo sale con
  agentes disponibles. Pegado debajo, en pequeño y sin alinear a la derecha, lo que lo describe
  (es su `aria-describedby`): «Puede tardar hasta 30 min. Puedes seguir usando la app. Usa un poco
  de tu tope diario de Claude.».
- **«Actualizar»** (antes «Volver a buscar») solo vuelve a leer los informes que ya hay en la
  carpeta; mientras, «Actualizando…».
- A 390 px el selector y los dos botones van uno debajo de otro, a todo el ancho y de 48 px de
  alto; desde 640 px, en una fila, y si no caben bajan de línea.
- **El botón de Claude no se quita**, se desactiva con `disabledInteractive` (un doble clic no
  lanza dos y el foco no se pierde): «Empezando…» mientras se manda la petición y «Claude está
  buscando…» con un rastreo en cola o en curso. Si la tarea no sale o se cancela y la tarjeta
  ofrece «Reintentar», también se desactiva y su descripción pasa a «Usa «Reintentar» en el aviso
  de abajo.»: no hay dos botones para lo mismo.
- **La tarjeta** sale debajo de los botones y recibe el foco al lanzar. Como no ocupa el sitio del
  botón, aquí no hace falta la pausa contra el doble toque.
- **Al terminar bien**, bajo la tarjeta se pinta el resumen de Claude (cuántas ha traído y cuáles
  ha dejado de lado), como texto. La página vuelve a leer los informes y abre el rastreo nuevo,
  aunque se estuviera mirando otro, y el foco va a «Ofertas (N)». El titular de ese escaneo («No
  hay nada nuevo.») no se enseña si no trae ofertas nuevas: al lado de «3 ofertas nuevas…» diría
  lo contrario. Lo que avisa de verdad (líneas sin leer, avisos de la API) sale igual, sin titular.
  Tampoco sale «No hay nada nuevo.» mientras Claude espera en cola o busca.
- **Salir con el lanzamiento a medias** no lo corta: la tarea sigue, al volver se retoma y, si la
  API dice que no (falta el perfil), el aviso sale en la página en la que estés.
- **Si no sale o se cancela**, lo dice la tarjeta y no se toca ni la lista ni el rastreo abierto.
  Salvo que la tarea haya dejado un rastreo a medias: entonces se abre, para que se vean sus
  ofertas apartadas, pero el foco no se mueve (lo que hay que leer es el error de la tarjeta).
- **Al volver a la página:** se retoma el rastreo que siga en marcha. Si terminó bien **hace menos
  de 10 min** (lo normal: te fuiste mientras trabajaba), se enseña su tarjeta con el resumen y se
  abre su rastreo en vez del que estaba elegido, una sola vez: si después eliges otro y vuelves,
  no se te lleva de nuevo, tampoco tras recargar la página (se apunta en `sessionStorage`). Uno más antiguo, o que no salió, no se enseña.
- **«· desde la app».** En la lista abierta del selector, los rastreos lanzados así lo dicen detrás
  de la fecha: «Rastreo del 29/11 (domingo) · desde la app · 4 nuevas». Con el selector cerrado no
  cabe a 390 px: dentro va «Rastreo del 29/11 (domingo) · 4 nuevas» y debajo, como ayuda del
  campo, «Lanzado desde la app». Los del registro y los de la tarea de los lunes no dicen nada.
- **«Apartadas para que las revises (N)».** Las ofertas que la app deja de lado (su enlace no es de un
  portal conocido, no estaban en la respuesta de Claude o el rastreo no terminó bien) van en un
  grupo propio, **abierto**, antes de «No me interesan» (que son
  las que has descartado tú y sigue plegado). Cada tarjeta dice su motivo, como texto, y se puede
  pasar al tablero como cualquier otra. Debajo del motivo, «Enlace a: dominio» en monoespaciada:
  se ve adónde lleva antes de abrirlo.
- **Sin rastreos:** con Claude disponible, el botón va dentro del estado vacío (arriba no se
  repite) con «Pulsa «Buscar ofertas nuevas con Claude» y el primero saldrá aquí.»; mientras
  Claude busca, «Claude está buscando: cuando termine, el primero saldrá aquí.». Sin Claude,
  «Cuando Claude haga un rastreo desde tu PC, saldrá aquí.». El estado vacío no se quita mientras
  se actualiza: el botón no salta de sitio.

### El momento cumbre: pasar a «Enviada»

1. El botón «Marcar enviada» (ver Botones). Se hunde al pulsarlo.
2. Cae el **sello «ENVIADA»** con la fecha sobre la cabecera de la ficha: doble borde de 4 px del
   color de Enviada, girado −6°, entra grande y rebota en 0,5 s. Al lado: «La pelota está en su
   tejado.».
3. El aviso de abajo (ver Avisos) dice que se ha programado el seguimiento a 7 días y ofrece
   «Deshacer» por si se ha pulsado sin querer.

### Correo y envío (F9)

La candidatura sale por correo desde la cuenta de Outlook o Hotmail de Eduardo, con Microsoft Graph y
sin Claude. Todo lo que cambia algo se hace **solo desde el PC**; el móvil lo ve en lectura.

**Correo, en Ajustes.** Un bloque «Correo» con su `h2`, del mismo estilo que los demás, con un
`role="status"` que anuncia cada cambio:

- **Aún no se puede conectar** (falta registrar la app en Microsoft): lo explica, sin botones.
- **Sin conectar**: «Conectar el correo» (con borde).
- **Conectando**: los tres pasos numerados, el código grande en monoespaciada (se puede
  seleccionar), «Copiar el código y abrir microsoft.com/link» (relleno: abre otra pestaña) y
  «Copiar código», la hora a la que caduca con la cuenta atrás y «Cancelar». Debajo, en pequeño, que
  RadarEmpleo solo podrá enviar correos en su nombre y ver su nombre y su dirección, nunca su
  contraseña. Un código caducado sale tachado, con «Pedir otro código».
- **Conectado**: con qué cuenta y «Desconectar» (con confirmación).
- **Hay que volver a conectar** (Caducado: Microsoft pide iniciar sesión otra vez, p. ej. tras
  meses sin usarlo) o Error: el motivo y «Volver a conectar». Nunca un error técnico.
- Mientras siga el **modo prueba**, una línea más: los correos solo van a su propia dirección, no a
  las empresas. En la demo, «Apagado» y «En la demo no se conecta ningún correo ni se envía nada a
  las empresas.»

**Envío, en la ficha.** En Preparada, con la preparación Lista y desde el PC, el panel del correo
dice «Tu CV y tu carta están listos.» y su botón relleno «Revisar y enviar por correo» es la acción
principal; «Marcar enviada» pasa a borde (un solo relleno lima).

- **Diálogo de vista previa**: De (la cuenta conectada, en lectura), Para, Asunto y Texto del correo
  (editables; la plantilla es corta y neutra), los adjuntos con su tamaño y «Abrir en otra pestaña»,
  y la casilla «Adjuntar también la carta». Sin cuenta conectada, lo dice con el camino a Ajustes. Los avisos van arriba: otra candidatura a la misma
  empresa hace menos de 30 días y, en modo prueba, que solo va a su propia cuenta. «Enviar correo»
  es el único relleno; mientras sale, «Enviando…» y desactivado (un doble clic no manda dos). Si el
  correo cambió en otra pestaña o el PDF ya no es el revisado, lo dice y vuelve a cargar la vista
  previa.
- **Panel del envío**, según el estado:
  - *Borrador sin enviar* (EsperaTuOk): «El correo para … está guardado, pero aún no ha salido.»,
    con «Abrir» (el diálogo, que trae «Descartar este borrador»).
  - *Enviando*: barra indeterminada y «Enviando el correo a …». Si Outlook no responde en 2
    minutos, deja de esperar y pide volver a abrir la ficha más tarde.
  - *Enviada*: «Enviado por correo a … el …», con el asunto y los adjuntos.
  - *Sin confirmar*: «No sabemos si el correo a … ha salido.» y que lo busque en Enviados de
    Outlook antes de nada; «Sí, salió» la pasa a Enviada (con la fecha en que salió) y «No salió»
    lo anota y deja «Volver a intentarlo». Nunca se reenvía solo.
  - En el móvil, todo en lectura, con «Confírmalo en el PC».
- **Al salir**: cae el sello «ENVIADA» (ver «El momento cumbre») y el aviso del seguimiento a 7
  días, **sin «Deshacer»**: el correo ya ha salido.
- **Con el correo a medias** (borrador, enviándose o sin confirmar) no se puede pasar a Enviada a
  mano: en la ficha, «Marcar enviada» explica por qué; en el tablero, la API responde 409
  `CorreoEnMarcha` y la tarjeta vuelve a su columna con el aviso. Los dos sitios dicen lo mismo:
  «Hay un correo sin enviar para esta candidatura: ábrelo en la ficha y envíalo o descártalo.» o
  «Antes, di en la ficha de la candidatura si el correo salió o no.».

### Solicitud por un portal (F10a)

En LinkedIn, InfoJobs y las webs de empresa **solicita Eduardo**, en su navegador y con su sesión: la
app solo le prepara una hoja con lo que necesita y nunca abre ni toca el portal.

- **En el panel** (Preparada, preparación Lista, desde el PC): si la preparación o el enlace de la
  oferta dicen un portal, sale «Enviar por el portal» junto a «Revisar y enviar por correo». El
  relleno es el del canal previsto en la preparación; si el portal solo lo sugiere el enlace, el
  relleno sigue siendo el correo. El relleno va primero también para el tabulador. El título del
  panel pasa a «Solicitud por LinkedIn» (o «por InfoJobs», «por la web de la empresa»). Con el portal
  previsto, el «siguiente paso» de la preparación dice «envíala con «Enviar por el portal», arriba».
- **Oferta cerrada**: si el último análisis dice que ya no admite candidaturas, lo explica en rojo; el
  botón pasa a «Enviar por el portal igualmente» y debajo sale «Abrir la oferta para comprobarlo».
- **La hoja** (*Lo terminas tú*), dentro del panel: arriba los avisos, en tono de aviso y no de error;
  el primero, si el CV o la carta han cambiado desde la revisión (D61), y luego otra candidatura a la
  misma empresa hace menos de 30 días, la oferta parece cerrada o no se pudo leer la carta. Luego, por
  bloques con su `h4` en `etiqueta`: «Abrir la oferta en LinkedIn» (con borde; otra pestaña con
  `noopener noreferrer`, solo al pulsarlo y solo si el enlace es https), «Descargar el CV» y
  «Descargar la carta» con su nombre y tamaño (48 px de alto), la carta como texto en un recuadro con scroll (se recorre con el teclado) y «Copiar la
  carta», y las respuestas habituales (pregunta en negrita, respuesta y «Copiar»). Sin respuestas:
  «Aún no tienes respuestas habituales.» con el enlace «Escríbelas en tu perfil». Lo copiado se
  anuncia en un `role="status"` («Carta copiada.», también si se copia otra vez) y su botón dice
  «Copiada»; si el navegador no deja, pide copiarlo a mano.
- **Al terminar**: el campo «Lo que te dice el portal (opcional)» (hasta 200 caracteres, con
  contador), «Ya la he enviado» (relleno, pregunta antes: pasa a Enviada con el seguimiento a 7
  días) y «Descartar» (con borde, pregunta antes). Si la hoja ha cambiado en otra pestaña, lo dice
  en rojo y la hoja se vuelve a cargar; mientras, «Actualizando la hoja…» y sin botones. Un PDF
  cambiado no impide «Ya la he enviado»: queda en la nota (D61).
- **Enviada**: «Enviada por LinkedIn el …» y, si la pegó, «Confirmación: …».
- **Móvil y demo**: la hoja se ve y se copia, pero sin el campo ni los botones, con «Desde el móvil
  puedes descargar y copiar…» o «Es la demo: la solicitud se ve, pero no se marca como enviada ni se
  descarta.».
- **Preguntas del formulario (F10b)**, en la hoja, entre las respuestas habituales y «Cuando la
  hayas enviado»; solo desde el PC con los agentes (en el móvil y la demo no sale). Un campo «Pega
  las preguntas del formulario» (una por línea, hasta 30 y 4.000 caracteres, con contador) y
  «Responder con Claude» (con borde) con «Usa un poco de tu tope diario de Claude.» debajo. Con el
  tope de hoy agotado, el botón se queda desactivado (`disabledInteractive`) y debajo, enlazado con
  `aria-describedby`, «Hoy ya has llegado al tope de uso de Claude. Podrás seguir mañana.». En
  marcha, la tarjeta de `estado-ejecucion` en su lugar (el foco pasa a ella); con otra en marcha, el
  texto de PreguntasEnMarcha en rojo y se sigue esa. Al terminar, encima de la lista, un resumen en
  un `role="status"` («4 respuestas. 2 tienes que contestarlas tú.»); el foco va al primer «Tu
  respuesta» pendiente o, si no hay, a la primera. El cuadro de pegar se pliega: «Volver a
  responder» (si hay algo escrito sin guardar, pregunta antes: «Se borrará lo que has escrito sin
  guardar.») y «Cambiar las preguntas», que lo despliega. Cada pregunta va en un recuadro con borde
  fino, numerada y con su insignia (en el móvil, encima de la pregunta): *Propuesta* (verde) con la
  respuesta, «Copiar» y, en pequeño, «De tu CV: «…»» (de las respuestas habituales, sin la cita);
  *Revísala* (ámbar, los colores de «Entrevista») igual y con «Comprueba que sigue valiendo.»;
  *Necesita tu respuesta* (rojo suave) con el motivo, el campo «Tu respuesta» (describe la pregunta,
  el motivo y el fallo), «Copiar» cuando hay algo escrito y «Guardar en mis respuestas habituales».
  Al guardar, el botón deja sitio a «✓ Guardada en tus respuestas habituales» en verde (el foco pasa
  ahí), la insignia pasa a *Contestada* (verde) y la hoja vuelve a leer las habituales. Copiar y
  guardar se anuncian en otro `role="status"` al final. Si el perfil ha cambiado mientras tanto, lo
  dice en rojo, lo vuelve a leer y lo escrito sigue ahí. Todos los botones, de 48 px.

### Movimiento

Todo respeta `prefers-reduced-motion`: el sello aparece ya puesto, los botones y las tarjetas no se
desplazan (solo cambia la sombra) y no se gira la tarjeta al arrastrarla.

### Accesibilidad

Contraste AA (ver la paleta), zonas de toque de 48 px en el móvil y en pantallas táctiles, foco
visible (borde de 3 px en Material con `strong-focus-indicators` y anillo de 3 px en lo propio),
nada que dependa solo del color, iconos e ilustraciones con `aria-hidden`, y modo oscuro según el
sistema.

---

## 4. Tokens

### Dónde vive cada cosa

| Archivo                           | Qué tiene                                                                                                                                                |
| --------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `web/src/_theme-colors.scss`      | Paletas de Material generadas (`ng generate @angular/material:theme-color`)                                                                              |
| `web/src/material-theme.scss`     | `mat.theme()`, la paleta de grises y lima con `theme-overrides`, formas y bordes de Material con `*-overrides`, foco fuerte y modo según el sistema      |
| `web/src/styles.css`              | Fuentes, radios, colores de marca, estados, encajes, `insignia`, `etiqueta`, sombras, sello y Material en brutalista (sombras duras y paneles flotantes) |
| `web/public/logo-radarempleo.svg` | Isotipo y favicon                                                                                                                                        |
| `web/src/index.html`              | `theme-color` (la barra del navegador en el móvil): el lienzo, `#f9fafb` de día y `#0b111e` de noche                                                     |

### Material

```scss
@include mat.theme-overrides(
    (
        primary: light-dark(#111827, #a3e635),
        on-primary: light-dark(#f3f4f6, #111827),
        surface: light-dark(#f9fafb, #0b111e),
        surface-container-lowest: light-dark(#ffffff, #111827),
        surface-container: light-dark(#f3f4f6, #1f2937),
        on-surface: light-dark(#111827, #f3f4f6),
        on-surface-variant: light-dark(#4b5563, #d1d5db),
        // … (ver material-theme.scss)
    )
);
@include mat.button-overrides(
    (
        text-label-text-color: light-dark(#4d7c0f, #a3e635),
        filled-container-shape: 4px,
        outlined-outline-width: 2px,
        outlined-label-text-color: var(--mat-sys-on-surface),
        outlined-state-layer-color: var(--mat-sys-on-surface),
        …,
    )
);
@include mat.form-field-overrides(
    (
        outlined-container-shape: 4px,
        outlined-outline-width: 2px,
        outlined-focus-outline-width: 3px,
        …,
    )
);
@include mat.dialog-overrides(
    (
        container-shape: 6px,
    )
);
@include mat.menu-overrides(
    (
        container-shape: 4px,
    )
);
@include mat.strong-focus-indicators(
    (
        border-color: var(--mat-sys-primary),
        border-width: 3px,
    )
);
```

### Tailwind 4

```css
@theme {
    --radius-sm: 2px;
    --radius-md: 3px;
    --radius-lg: 4px;
    --radius-xl: 4px;
    --radius-2xl: 6px;
    --radius-3xl: 8px;
}
@theme inline {
    --color-fosforito: var(--re-fosforito); /* #a3e635 */
    --color-on-fosforito: var(--re-on-fosforito); /* #111827 */
    --color-humo: var(--re-humo); /* light-dark(#b4410f, #fdba74) */
    --color-trazo: var(--re-trazo); /* light-dark(#111827, #d1d5db) */
    --color-borde-fino: var(--re-borde-fino); /* #111827 al 10 % / blanco al 8 % */
    --color-borde-fino-activo: var(--re-borde-fino-activo); /* #4d7c0f al 80 % / lima al 55 % */
    --color-enlace: var(--re-enlace); /* light-dark(#4d7c0f, #a3e635) */
    --color-despejado: var(--re-despejado); /* #4d7c0f al 6 % / lima al 5 % */
    --shadow-dura-sm: 3px 3px 0 0 var(--re-sombra);
    --shadow-dura: 4px 4px 0 0 var(--re-sombra);
    --shadow-dura-lg: 6px 6px 0 0 var(--re-sombra);
    --font-display: "Bricolage Grotesque", Roboto, system-ui, sans-serif;
    --font-mono:
        ui-monospace, "Cascadia Mono", Consolas, "SF Mono", Menlo, monospace;
    --animate-sello: sello-entra 520ms cubic-bezier(0.2, 0.9, 0.3, 1.25) both;
}
```

### Recetas

| Para                                         | Clases                                                                                                                                                          |
| -------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Tarjeta                                      | `rounded-md border-2 border-trazo bg-surface-container-lowest shadow-dura-sm`                                                                                   |
| Documento principal / estado vacío principal | `rounded-2xl border-2 border-trazo bg-surface-container-lowest shadow-dura-lg`                                                                                  |
| Panel                                        | `rounded-2xl bg-surface-container-lowest` (sin marco)                                                                                                           |
| Caja interna, columna, barra de herramientas | `rounded-md bg-surface-container` (sin marco)                                                                                                                   |
| Insignia                                     | `insignia` + `bg-encaje text-on-encaje` (con `data-encaje`), `bg-estado-suave text-on-estado` (con `data-estado`) o `bg-surface-container-high text-on-surface` |
| Flecha lateral del tablero                   | `rounded-md border-2 border-trazo bg-surface-container-lowest shadow-dura-sm`; foco `ring-3 ring-primary ring-offset-2` (sin lima)                               |
| Tarjeta de recordatorio                      | `rounded-md border border-borde-fino bg-surface-container-lowest hover:border-borde-fino-activo has-focus-visible:border-borde-fino-activo` (sin sombra)       |
| Tarjeta de recordatorio elegida              | `data-seleccionada:border-enlace! data-seleccionada:shadow-[inset_4px_0_0_0_var(--re-enlace)]` (con `data-seleccionada` en la tarjeta)                          |
| Panel lateral de Inicio                      | `sticky top-6 rounded-2xl border border-borde-fino bg-surface-container-lowest p-5` (sin sombra)                                                                |
| Cifra del resumen                            | Caja `rounded-md bg-surface-container px-3 py-3`; cifra `font-mono text-3xl leading-none font-bold`; debajo, `etiqueta text-on-surface-variant`                 |
| Día del mini calendario                      | `rounded-md border-2 border-transparent bg-surface-container`; hoy, `data-hoy:border-trazo data-hoy:bg-surface-container-lowest`; marca `rounded-full bg-enlace` |
| Título-enlace                                | `font-semibold text-on-surface hover:text-enlace focus-visible:text-enlace` y anillo de foco de 3 px (sin subrayado)                                            |
| Aviso «Todo despejado»                       | `rounded-r-sm border-l-[3px] border-enlace bg-despejado px-4 py-3 text-sm`                                                                                      |
| Tarjeta de una tarea de Claude               | `rounded-md border border-borde-fino bg-surface-container-lowest p-3 sm:p-4` (sin sombra); la compacta, sin marco                                                |
| Aviso rojo de una tarea de Claude            | `rounded-sm border-l-4 border-error bg-error/8 px-3 py-2 text-sm font-medium text-on-surface` y `role="alert"`                                                  |
| «Cancelar la tarea» / «Reintentar»           | `mat-stroked-button` + `boton-peligro-borde` / `mat-stroked-button`; nunca `mat-flat-button`                                                                     |
| Rótulo                                       | `etiqueta text-on-surface-variant`                                                                                                                              |
| Pega                                         | `text-humo` + banderita + «Pega:» en negrita                                                                                                                    |
| Botón principal / secundario                 | `mat-flat-button` / `mat-stroked-button`                                                                                                                        |
| «Marcar enviada»                             | `mat-flat-button` + `boton-enviar`                                                                                                                              |
| Sello                                        | `-rotate-6 animate-sello motion-reduce:animate-none`                                                                                                            |
| Datos                                        | `font-mono` (fechas, días, contadores)                                                                                                                          |

**No**: marcos dentro de marcos; lima como fondo de secciones o como color de texto sobre claro;
transparencias en el texto; sombras difuminadas; colores sueltos de Tailwind (`slate-*`, `blue-*`):
siempre tokens, para que funcione el modo oscuro.
