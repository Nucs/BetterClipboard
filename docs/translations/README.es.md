<div align="center">

# <img src="../../src/BetterClipboard.App/Assets/AppIcon.png" width="40" height="40" align="top" alt="Icono de BetterClipboard"> BetterClipboard

[![CI](https://github.com/Nucs/BetterClipboard/actions/workflows/ci.yml/badge.svg)](https://github.com/Nucs/BetterClipboard/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/Nucs/BetterClipboard?sort=semver)](https://github.com/Nucs/BetterClipboard/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](../../LICENSE)
[![Docs](https://img.shields.io/badge/docs-nucs.github.io-6366F1)](https://nucs.github.io/BetterClipboard/)

[ENG](../../README.md) / [简体中文](README.zh-CN.md) / [Русский](README.ru.md) / **Español** / [עברית](README.he.md)

</div>

> Esta es una traducción del [README](../../README.md) en inglés. La versión en inglés puede actualizarse antes que la traducción; si no coinciden, vale la versión en inglés.

<div align="center">

**El historial del portapapeles de Win+V que Windows debió traer de serie.** El mismo atajo, el mismo panel junto a tu cursor, pero recuerda todo, sobrevive a los reinicios, busca al instante y lo guarda todo cifrado en tu PC.

[Instalación](#install) · [Funciones](#features) · [Uso](#use) · [Documentación](https://nucs.github.io/BetterClipboard/) · [Versiones](https://github.com/Nucs/BetterClipboard/releases/latest)

</div>

<p align="center">
  <img src="../images/hero.gif" width="760" alt="El panel de BetterClipboard, abierto con Win+V, ensanchándose hasta que se ven todas las pestañas y volviendo a estrecharse. A la izquierda, la columna de grupos. Arriba, los botones del encabezado, el cuadro de búsqueda con sus interruptores Aa, W y .* y las pestañas: Todo, Anclados, Texto, Imágenes, Vínculos, Archivos, ShareX, Recortes, Notepad++, Ejecutar, Pwsh, Cmd, Claude, Codex y Everything. Tarjetas: dos elementos anclados, una captura de Recortes, un texto y un vínculo copiados en Google Chrome.">
</p>

<a id="features"></a>
## Funciones

- <a id="taking-over-winv"></a><a id="choosing-shortcuts"></a>**Reemplaza <kbd>Win</kbd>+<kbd>V</kbd>.** El mismo atajo abre el panel al instante, junto a tu cursor de texto. Agrega más atajos, con cualquier tecla o combinación, o deja Win+V para Windows y elige los tuyos ([Tomar Win+V](https://nucs.github.io/BetterClipboard/docs/taking-over-winv.html), en inglés).
- **Recuerda todo, también después de reiniciar.** 10.000 elementos de hasta 64 MB cada uno de forma predeterminada, todo ajustable. Win+V guarda 25 elementos de hasta 4 MB, y un reinicio borra todo salvo lo anclado.
- **Todo tipo de copia,** con la aplicación y la hora en cada tarjeta. Lo que vuelves a copiar sube arriba en vez de duplicarse ([Pestañas](#tabs)):
  - **Texto, vínculos y colores**, texto enriquecido y HTML.
  - <a id="text-previews"></a>**Textos largos** completos: deja el mouse sobre uno para leerlo, o presiona <kbd>F3</kbd> para abrir un visor que dibuja Markdown y colorea el código ([Vista previa de texto](https://nucs.github.io/BetterClipboard/docs/text-previews.html), en inglés).
  - <a id="pictures-and-their-files"></a>**Imágenes** con una vista a tamaño completo y un visor con zoom. Una captura de pantalla recuerda su archivo, para pegarla como archivo o abrir su carpeta ([Imágenes y sus archivos](https://nucs.github.io/BetterClipboard/docs/pictures-and-their-files.html), en inglés).
  - **Archivos** copiados en el Explorador y **rutas** copiadas como texto.
  - **El historial propio de Windows**, incluido lo anclado, importado en cada inicio. Lo que eliminas aquí no se vuelve a importar.
  - **Pestañas para otras aplicaciones,** cada una con su propio interruptor. BetterClipboard solo lee sus orígenes, y la pestaña de una aplicación que no tienes permanece oculta ([Pestañas para otras aplicaciones](#tabs-for-other-apps)):
    - **ShareX** y **Recortes:** cada captura que guardan, en el momento en que se guarda.
    - **Notepad++:** sus pestañas «new» sin guardar, actualizadas mientras las editas, y cada archivo que abres en él.
    - **Ejecutar:** cada comando de <kbd>Win</kbd>+<kbd>R</kbd>, también después de que la lista de 26 de Windows lo olvide.
    - **Pwsh** y **Cmd:** todo el historial de PowerShell y los comandos que escribes en las ventanas del Símbolo del sistema, que se conservan después de cerrar la ventana.
    - **Claude** y **Codex:** cada prompt que envías a Claude Code y Codex, guardado para siempre.
    - **Everything:** los archivos que abres desde [Everything](https://www.voidtools.com/), para pegarlos como archivo o como ruta.
- **Búsqueda instantánea** en cualquier idioma, con los interruptores de VS Code: coincidir mayúsculas y minúsculas, palabra completa y expresión regular. Win+V no tiene búsqueda.
- **Hecho para el teclado.** <kbd>Enter</kbd> pega en la aplicación de la que viniste, <kbd>Shift</kbd>+<kbd>Enter</kbd> pega texto sin formato, y las flechas recorren los elementos, las pestañas y tus grupos ([Uso](#use)).
- **Pega un elemento tras otro.** Ancla el panel y se queda abierto: cada elemento en el que haces clic va a la aplicación en la que estuviste por última vez ([Uso](#use)).
- **Un panel a tu medida.** Muévelo, cambia su tamaño, muestra de 1 a 40 líneas de cada texto, reordena u oculta sus pestañas y sus botones; se abre en la pestaña que usaste por última vez ([Pestañas](#tabs)).
- <a id="groups"></a>**Anclados y grupos.** Ancla lo que reutilizas y reúne cosas en grupos con tus propios iconos. Los elementos anclados y agrupados sobreviven a todos los límites ([Grupos](https://nucs.github.io/BetterClipboard/docs/groups.html), en inglés).
- <a id="how-it-works"></a>**Poca memoria.** Después de cada uso libera la memoria que ya no necesita y mantiene listo solo lo que necesita el próximo Win+V ([Cómo funciona](https://nucs.github.io/BetterClipboard/docs/how-it-works.html), en inglés).
- **Lee cada copia.** Las copias separadas por 2 ms o más se guardan todas. Las más rápidas se sobrescriben unas a otras antes de que cualquier aplicación pueda leerlas: se guarda la última y las demás se cuentan ([Cómo funciona](https://nucs.github.io/BetterClipboard/docs/how-it-works.html), en inglés).
- **Privado.** Sin telemetría y sin cuenta; la única solicitud que hace por su cuenta es una comprobación diaria de actualizaciones, que un interruptor desactiva. El historial se guarda cifrado, las copias que las aplicaciones marcan como privadas y 46 administradores de contraseñas quedan fuera, y *Olvidar para siempre* deja fuera un secreto para siempre ([Privacidad](#privacy)).
- **Una línea de comandos, `bclip`,** para scripts y agentes de IA: lista, busca, aplica grep y lee tu historial, o espera tu próxima copia, con salida en JSON ([Línea de comandos](#command-line-for-scripts-and-ai-agents)).
- **Se instala con una línea**, por usuario y sin derechos de administrador, o para todos los usuarios de una PC ([Instalación](#install)).
- **Actualizaciones cuando tú lo apruebas.** El botón de actualización se ilumina cuando sale una versión nueva, y no se instala nada hasta que lo dices ([Actualizaciones](#updates)).
- **En tu idioma:** English, 简体中文, Русский, Español y עברית, en cada descarga. El primer inicio pregunta cuál.
- **Configuración en la que puedes buscar**, incluso con erratas, para todo, desde el tema hasta dónde se abre el panel ([Uso](#use)).

<table>
<tr>
<td width="33%" align="center"><img src="../images/gallery/regex-search.png" alt="El panel buscando con una expresión regular: el interruptor .* activado y los elementos que coinciden."><br><sub><b>Búsqueda,</b> también con expresiones regulares</sub></td>
<td width="34%" align="center"><img src="../images/gallery/group-view.png" alt="El panel mostrando un grupo, NumSharp, con la columna de grupos abierta a la izquierda."><br><sub><b>Grupos</b> para lo que reutilizas</sub></td>
<td width="33%" align="center"><img src="../images/gallery/claude-tab.png" alt="La pestaña Claude: prompts enviados a Claude Code, los más recientes primero, con su proyecto y cuándo se enviaron."><br><sub><b>Tus prompts</b> para Claude Code y Codex</sub></td>
</tr>
</table>
<table>
<tr>
<td width="50%" align="center"><img src="../images/gallery/text-viewer.png" alt="El visor de texto mostrando una nota en Markdown: títulos, listas y código dibujados en color."><br><sub><b>El visor de texto:</b> Markdown dibujado, código en color</sub></td>
<td width="50%" align="center"><img src="../images/gallery/image-viewer.png" alt="El visor de imágenes mostrando una captura de pantalla ampliada, con el nombre, el formato, el tamaño y la carpeta de su archivo encima."><br><sub><b>El visor de imágenes,</b> con el archivo de la imagen</sub></td>
</tr>
</table>

<a id="install"></a>
## Instalación

<a id="for-every-user-of-a-pc"></a>Windows 10 (2004 o posterior) u 11, x64 o ARM64.

- **PowerShell**, sin derechos de administrador. Toma Win+V, así que el Explorador se reinicia una vez:

  ```powershell
  irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 | iex
  ```

- **Microsoft Store**, firmada por Microsoft y actualizada por la tienda:
  <a href="https://apps.microsoft.com/detail/9PHL574X9BF9"><img src="https://get.microsoft.com/images/es%20dark.svg" width="160" alt="Descargar desde Microsoft Store" align="absmiddle"></a>
  o `winget install 9PHL574X9BF9 --source msstore`
- **Portátil**: extrae el zip de la [versión más reciente](https://github.com/Nucs/BetterClipboard/releases/latest) donde quieras y ejecuta `BetterClipboard.exe`.

<details>
<summary><b>Instalación avanzada</b></summary>

```powershell
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1))) -NoTakeOverWinV
```

| Opción | Efecto |
|---|---|
| `-NoTakeOverWinV` | Dejar Win+V para Windows; BetterClipboard se abre con los atajos de `-Hotkey` o, si no hay, con <kbd>Win</kbd>+<kbd>Alt</kbd>+<kbd>V</kbd> |
| `-Hotkey A, B, …` | Tus propios atajos, en lugar de los definidos antes (Win+V sigue primero, salvo con `-NoTakeOverWinV`) |
| `-TakeOverWinV` | Volver a tomar Win+V en una actualización cuyos atajos ya no lo tienen (lo predeterminado en una instalación nueva) |
| `-AllUsers` | Instalar para todos los usuarios de la PC, en PowerShell como administrador (con `-Uninstall`: quitar esa copia) |
| `-UIAccess` / `-NoUIAccess` | Program Files, y el panel se abre sobre Inicio y la búsqueda (como administrador) / deshacerlo |
| `-AddToPath` | Poner `bclip` en tu PATH (responde cuando *Línea de comandos (bclip)* está activada en la configuración) |
| `-NoUpdateCheck` | Sin comprobación diaria de actualizaciones (*Configuración › Actualizaciones* la activa más tarde) |
| `-NoErrorReports` | Sin informes de errores, y sin la pregunta sobre ellos (*Configuración › Privacidad* lo cambia más tarde) |
| `-NoStartup` / `-NoShortcut` / `-NoLaunch` | Sin inicio con Windows / sin acceso directo en el menú Inicio / no abrirla ahora |
| `-Version X.Y.Z` | Una versión distinta de la más reciente |
| `-Package <zip>` / `-PackageSha256 <hash>` | Instalar un zip de versión desde el disco (sin conexión) / el SHA-256 que debe tener ese zip |
| `-InstallDir <path>` | Otra carpeta (una copia instalada en otro lugar se mueve allí) |
| `-Repository <owner/name>` | Instalar desde un fork |
| `-Uninstall` | Quitarla; Win+V y los demás atajos que tomó del Explorador vuelven a Windows |
| `-RemoveData` / `-KeepWinVReleased` | Con `-Uninstall`: borrar también el historial / no devolver Win+V al Explorador |

`-Update`, `-ResultPath`, `-LogPath` y `-KeepProcessId` son para el botón de actualización de la propia aplicación y para la edición de Microsoft Store. Las versiones no están firmadas con código: si SmartScreen detiene una descarga, elige *Más información › Ejecutar de todas formas*.

</details>

Intune, herramientas RMM, Chocolatey y todas las demás formas:
[el sitio de documentación](https://nucs.github.io/BetterClipboard/docs/ways-to-install.html) (en inglés).

<a id="microsoft-store-edition"></a>
### Edición de Microsoft Store

<a href="https://apps.microsoft.com/detail/9PHL574X9BF9"><img src="https://get.microsoft.com/images/es%20dark.svg" width="160" alt="Descargar desde Microsoft Store"></a>

Firmada por Microsoft y actualizada por la tienda. Pregunta antes de registrar nada, responde a Win+V mientras se ejecuta sin cambiar ninguna configuración de Windows y comparte tu historial con todas las demás formas de instalarlo.

<a id="updates"></a>
## Actualizaciones

**Las versiones nuevas llegan cuando tú lo dices.** El botón de actualización del panel se ilumina cuando sale una versión nueva. *Actualizar y reiniciar* la descarga desde GitHub, la comprueba con las sumas de verificación de la versión y la instala, sin tocar tu historial. Nunca se instala nada sin tu clic.

La comprobación se hace una vez al día, solo envía la versión de la aplicación y se desactiva en *Configuración › Actualizaciones*. La edición de Microsoft Store la actualiza la tienda.

<p align="center">
  <img src="../images/update.png" width="640" alt="El cuadro de diálogo de actualización, abierto bajo el botón de actualización resaltado en el encabezado del panel. Dice que BetterClipboard 0.2.5 está disponible y qué versión tienes, con los botones Actualizar y reiniciar y Más tarde, y el vínculo Omitir esta versión. Debajo: Novedades, un vínculo Ver en GitHub y las notas de la versión con un comando, texto, un vínculo y una lista.">
</p>

<a id="use"></a>
## Uso

Presiona <kbd>Win</kbd>+<kbd>V</kbd>: el panel se abre junto a tu cursor de texto, en tu copia más reciente. Escribe para buscar, <kbd>Enter</kbd> pega en la aplicación de la que viniste y <kbd>Esc</kbd> lo cierra. El botón de anclar de su encabezado lo mantiene abierto, para pegar un elemento tras otro.

| Tecla | Acción |
|---|---|
| <kbd>↑</kbd> <kbd>↓</kbd> · <kbd>←</kbd> <kbd>→</kbd> | Elementos · pestañas |
| <kbd>Enter</kbd> · <kbd>Shift</kbd>+<kbd>Enter</kbd> | Pegar · pegar como texto sin formato |
| <kbd>Ctrl</kbd>+<kbd>P</kbd> · <kbd>Del</kbd> | Anclar · eliminar |
| <kbd>F2</kbd> · <kbd>F3</kbd> | Editar · ver completo |
| <kbd>Ctrl</kbd>+<kbd>G</kbd> | Grupos |

<details>
<summary><b>Todas las teclas</b></summary>

| Tecla | Acción |
|---|---|
| *escribir* | Buscar; <kbd>Alt</kbd>+<kbd>C</kbd> / <kbd>W</kbd> / <kbd>E</kbd> / <kbd>F</kbd> activan o desactivan coincidir mayúsculas y minúsculas, palabra completa, expresión regular y FUZZ |
| <kbd>↑</kbd> en el primer elemento | Entrar en la columna de grupos |
| <kbd>Ctrl</kbd>+<kbd>1</kbd>…<kbd>9</kbd> | Pegar el elemento n |
| <kbd>Ctrl</kbd>+<kbd>Enter</kbd> | Volver a ejecutar un comando de Win+R (<kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>Enter</kbd>: como administrador) |
| <kbd>Ctrl</kbd>+<kbd>T</kbd> | Ponerle un título al elemento |
| <kbd>Menu</kbd> o clic derecho | El menú del elemento; en una pestaña, el de la pestaña (mover, ocultar) |
| Arrastrar un espacio vacío / un borde | Mover el panel / cambiar su tamaño |
| Dejar el mouse sobre una imagen o un texto largo | Echarle un vistazo completo |

</details>

<details>
<summary><b>Configuración</b></summary>

Desde el icono de la bandeja; <kbd>Ctrl</kbd>+<kbd>F</kbd> busca en ella, incluso con erratas.

- **Atajo de teclado:** las teclas que abren el panel ([Elegir atajos](https://nucs.github.io/BetterClipboard/docs/choosing-shortcuts.html), en inglés).
- **Panel:** dónde se abre, dejar el teclado a tu aplicación, los anclados primero, *Abrir siempre en “Todo”*, títulos de tarjeta, líneas por tarjeta, vistazos al pasar el mouse, botones del encabezado, tema y transparencia.
- **Pegado** y **Captura:** pegar al elegir, pausar y qué registrar.
- **Historial:** cuántos elementos, de qué antigüedad, de qué tamaño y el tamaño máximo del historial.
- **Privacidad:** aplicaciones ignoradas, *Olvidados para siempre*, la línea de comandos, borrar el historial.
- **Portapapeles de Windows**, **Integraciones**, **Aplicación**, **Actualizaciones** y **Terceros**.

</details>

<a id="tabs"></a>
### Pestañas

| Pestaña | Lo que muestra | Cuándo aparece |
|---|---|---|
| Todo, Anclados, Texto, Imágenes, Vínculos | Tu historial, y sus elementos anclados, textos, imágenes y vínculos | Siempre |
| Archivos | Los archivos copiados en el Explorador y el texto que no es más que rutas | Siempre |
| [ShareX](#sharex-screenshots), [Recortes](#snipping-tool-and-winprtscn) | Las capturas que guardan | En cuanto hay una |
| [Notepad++](#notepad) | Sus pestañas sin guardar y los archivos que abres en él | En cuanto hay algo |
| [Ejecutar](#winr-history) | Tus comandos de Win+R | En cuanto ejecutas uno |
| [Pwsh](#powershell-and-command-prompt) | El historial propio de PowerShell | Cuando lo tiene |
| [Cmd](#powershell-and-command-prompt) | Lo que escribes en las ventanas del Símbolo del sistema | Siempre |
| [Claude, Codex](#claude-code-and-codex-prompts) | Los prompts que les envías | Cuando tienen prompts |
| [Everything](#everything) | Los archivos que abres en Everything | Cuando está instalado |

Haz clic derecho en una pestaña para moverla, ocultarla u ocultarla junto con sus elementos; *Mostrar todas las ocultas* las trae de vuelta. El panel se abre en la pestaña que usaste por última vez, o siempre en Todo (*Configuración › Panel › Abrir siempre en “Todo”*).

<a id="tabs-for-other-apps"></a>
## Pestañas para otras aplicaciones

1. Usa tus aplicaciones como siempre: ShareX, Recortes, Notepad++, Win+R, PowerShell, Símbolo del sistema, Claude Code, Codex, Everything.
2. Cada una que usas recibe una pestaña en el panel, con lo que guardó, ejecutó o envió.
3. ¿No quieres alguna? Desactiva su interruptor en *Configuración › Integraciones*; *Eliminar lo guardado…* quita lo que se guardó (los archivos propios de la aplicación nunca se tocan).

<p align="center">
  <img src="../images/prompts.png" width="417" alt="La pestaña Claude del panel: prompts enviados a Claude Code en el proyecto Acme, el más reciente primero, cada uno con cuándo se envió; uno se envió 2 veces. Encima, las pestañas están desplazadas hasta Archivos, Recortes, Ejecutar, Pwsh, Cmd, Claude y Codex.">
</p>

<a id="sharex-screenshots"></a>
### Capturas de ShareX

Con [ShareX](https://getsharex.com) instalado, cada captura que guarda está en tu historial en el momento en que se escribe el archivo. El panel recibe una pestaña **ShareX** con esas capturas y todo lo que copiaste desde ShareX. Pega una con <kbd>Enter</kbd> como cualquier otro elemento.

- **Dónde busca.** BetterClipboard lee la configuración propia de ShareX:
  - la carpeta personal: el modo portátil, el valor del registro `PersonalPath` o `PersonalPath.cfg`;
  - la carpeta de capturas: la ruta personalizada y su alternativa;
  - los patrones de subcarpeta: `%y-%mo` de forma predeterminada, más las carpetas propias de cada tecla de acceso rápido.

  Solo importa desde carpetas que esos patrones pueden producir, así que otras imágenes guardadas cerca (una carpeta sincronizada del teléfono, por ejemplo) se quedan fuera. `UploadersConfig.json`, donde ShareX guarda las credenciales de subida, nunca se abre.
- **Nada a medio escribir, nada perdido.** Un archivo se lee solo después de que ShareX terminó de escribirlo. Las capturas guardadas mientras BetterClipboard no se estaba ejecutando llegan en su siguiente inicio, hasta las 100 más recientes. La primera vez solo cuentan las capturas nuevas; tu archivo existente no se toca.
- **Se omiten:**
  - las miniaturas;
  - las grabaciones de pantalla en GIF y los videos;
  - todo mientras *Pausar la captura* está activado.

  Agrega `ShareX` a *Aplicaciones ignoradas* para dejar ShareX fuera por completo, o desactiva *Configuración › Integraciones › Capturas de ShareX*.
- Las capturas que ShareX solo sube o solo copia no son archivos. Las copias igualmente llegan a través de la captura normal del portapapeles y aparecen en la misma pestaña. Una imagen que se copió y además se guardó se conserva una sola vez.

<a id="snipping-tool-and-winprtscn"></a>
### Recortes y Win+PrtScn

Windows guarda tus capturas en *Imágenes › Capturas de pantalla*: el guardado automático de Recortes (<kbd>Win</kbd>+<kbd>Shift</kbd>+<kbd>S</kbd>, <kbd>PrtScn</kbd>) y <kbd>Win</kbd>+<kbd>PrtScn</kbd>. Cada una está en tu historial en el momento en que Windows termina de escribirla, en la pestaña **Recortes**. La pestaña aparece en cuanto tu historial tiene una captura de ellos, y desaparece cuando eliminas la última.

- **Un elemento por imagen.** Recortes también copia cada recorte al portapapeles. La copia y el archivo guardado se convierten en un solo elemento.
- **Nada perdido.** Las capturas guardadas mientras BetterClipboard no se estaba ejecutando llegan en su siguiente inicio, hasta las 100 más recientes. La primera vez, las capturas que ya están en la carpeta no se tocan.
- **Nunca estorba.** BetterClipboard lee un archivo sin bloquearlo, así que Windows siempre puede terminar de escribirlo.
- **Solo capturas recién hechas.** Una imagen que copias o mueves a la carpeta más tarde no se importa.
- **La configuración propia de Recortes** aparece en *Configuración › Integraciones*: si guarda automáticamente y si guarda en una carpeta propia (BetterClipboard no vigila esa carpeta).

<a id="notepad"></a>
### Notepad++

[Notepad++](https://notepad-plus-plus.org/) guarda el texto de sus pestañas «new» sin guardar en archivos de copia de seguridad, y lo olvida cuando cierras una de esas pestañas. BetterClipboard lo conserva en la pestaña **Notepad++**, con la ruta completa de cada archivo que abres en Notepad++ y todo lo que copias en él. La pestaña aparece en cuanto tu historial tiene algo de Notepad++. Dos interruptores en *Configuración › Integraciones*: *Pestañas sin guardar de Notepad++* y *Archivos abiertos en Notepad++*.

- **Pestañas sin guardar, siempre al día.** Una pestaña se lee de la copia de seguridad de Notepad++ cuando dejas de escribir en ella durante un minuto (como mucho cinco minutos después de su primer cambio, si sigues escribiendo). Un cambio pequeño actualiza el elemento de la pestaña donde está, y la tarjeta dice cuándo se editó. Cuando se pierde más de una quinta parte del texto (borrado o reescrito, sumando todas las ediciones), la versión antigua se queda como un elemento propio y el texto nuevo pasa a ser un elemento nuevo. Escribir más nunca divide una pestaña. La tarjeta nombra la pestaña («new 3»), también después de que le cambies el nombre.
- **Los archivos que abres, como si copiaras su ruta.** Abrir un archivo en Notepad++ pone su ruta completa en tu historial; volver a abrirlo más tarde mueve ese elemento de su fecha antigua al principio. BetterClipboard le pregunta a un Notepad++ en ejecución qué archivos tiene abiertos. Los archivos que Notepad++ restaura de su última sesión al iniciarse no cuentan; los archivos con los que lo inicias (un doble clic en el Explorador) sí.
- **La primera vez** se importan las pestañas sin guardar que Notepad++ recuerda en ese momento. Los archivos abiertos antes, no.
- **Nunca estorba a Notepad++.** Sus archivos se leen sin bloquearlos, y nunca se cambia nada de Notepad++. BetterClipboard solo le pregunta a un Notepad++ firmado por sus creadores. Se aplican *Pausar la captura*, *Aplicaciones ignoradas* (agrega `notepad++`) y el límite de tamaño.
- **Eliminar el elemento de una pestaña** se respeta: ese texto no vuelve, y el siguiente cambio de la pestaña es un elemento nuevo.
- **No se ve:** un archivo que se vuelve a abrir mientras sigue abierto en Notepad++ (Notepad++ solo cambia a su pestaña); las pestañas sin guardar mientras la instantánea de sesión y la copia de seguridad periódica están desactivadas en la configuración de Notepad++ (*Settings › Preferences › Backup › Enable session snapshot and periodic backup*; *Configuración › Integraciones* lo indica); un Notepad++ que se ejecuta como administrador cuando BetterClipboard no.

<a id="winr-history"></a>
### Historial de Win+R

Windows solo recuerda tus últimos 26 comandos de Win+R. BetterClipboard guarda cada comando que ejecutas con <kbd>Win</kbd>+<kbd>R</kbd>, en la pestaña **Ejecutar**, empezando por los 26 que Windows recuerda hoy. La pestaña aparece en cuanto tiene un comando: si Windows no recuerda ninguno, con el primero que ejecutes.

- <kbd>Enter</kbd> pega un comando. <kbd>Ctrl</kbd>+<kbd>Enter</kbd> lo vuelve a ejecutar, como lo hace el cuadro Ejecutar; <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>Enter</kbd> lo ejecuta como administrador. Ambos están también en el menú del elemento.
- La lista propia de Windows nunca se cambia.
- Windows registra un comando solo cuando se ejecutó correctamente. Cuando vuelves a ejecutar tu comando más reciente, la lista de Windows no cambia, así que esa ejecución no se ve (el comando ya está en la pestaña).

<a id="powershell-and-command-prompt"></a>
### PowerShell y Símbolo del sistema

- **Pwsh** muestra el archivo de historial propio de [PowerShell](https://learn.microsoft.com/powershell/): cada comando que escribiste en PowerShell 7 o Windows PowerShell, el más reciente primero. La búsqueda llega a todos, también a los antiguos que la flecha hacia arriba de PowerShell ya no carga.
- **Cmd** muestra los comandos escritos en tus ventanas del Símbolo del sistema. El Símbolo del sistema los olvida cuando se cierra su ventana, así que BetterClipboard lee tus ventanas abiertas cada 30 segundos y guarda lo que vio. Las ventanas que abren otros programas (herramientas de compilación, agentes de IA) se omiten. Una ventana que se cierra en los 30 segundos posteriores a su última lectura pierde los comandos escritos desde entonces.

Ninguna de las dos pestañas llena tu historial: un comando se convierte en un elemento del historial solo cuando lo pegas, lo copias, lo anclas o lo agregas a un grupo. Aun así aparece una sola vez, en su lugar entre los comandos: arriba solo mientras lo usaste después del más reciente. <kbd>Del</kbd> oculta un comando hasta que lo vuelvas a escribir, y *Olvidar para siempre* lo deja fuera para siempre. El archivo de PowerShell y las ventanas del Símbolo del sistema nunca se cambian.

<a id="everything"></a>
### Everything

Con [Everything](https://www.voidtools.com/) de voidtools instalado, la pestaña **Everything** muestra los archivos y carpetas que abriste desde los resultados de Everything, el más reciente primero y cuántas veces, además de todo lo que copiaste en Everything.

- <kbd>Enter</kbd> pega el archivo en sí, como lo haría *Copiar* en el Explorador. <kbd>Shift</kbd>+<kbd>Enter</kbd> pega su ruta como texto.
- El menú del elemento tiene *Abrir*, *Mostrar en el Explorador de archivos* y *Mostrar en Everything*. Los elementos de archivo de cualquier parte de tu historial también reciben *Mostrar en Everything*.
- <kbd>Del</kbd> oculta un archivo hasta que lo vuelvas a abrir en Everything. Nunca se cambia nada en Everything.
- BetterClipboard solo habla con un Everything firmado por voidtools, y le pide tus archivos abiertos solo cuando se carga la pestaña. Mientras Everything no se está ejecutando, la pestaña muestra el historial que Everything guardó en el disco.
- Everything Lite no tiene una interfaz para esto, así que no es compatible.

<a id="claude-code-and-codex-prompts"></a>
### Prompts de Claude Code y Codex

Cada prompt que envías a [Claude Code](https://claude.com/product/claude-code) o [Codex](https://openai.com/codex/) se guarda en la base de datos cifrada de BetterClipboard, también después de que la limpieza propia de Claude Code borre los prompts antiguos de su historial.

- **De dónde:** el `history.jsonl` de Claude Code en su carpeta de configuración (`%USERPROFILE%\.claude`, o `CLAUDE_CONFIG_DIR`), y los archivos de sesión y el historial de Codex en `%USERPROFILE%\.codex` (o `CODEX_HOME`).
- **Cuándo:** los prompts que enviaste antes se importan en el primer inicio. Después, cada prompt nuevo llega en el momento en que el agente lo escribe; BetterClipboard lee solo los bytes nuevos.
- **Las pestañas Claude y Codex** muestran una tarjeta por prompt, el más reciente primero, con su carpeta de proyecto, cuándo lo enviaste por última vez y cuántas veces. <kbd>Enter</kbd> lo pega, <kbd>Ctrl</kbd>+<kbd>P</kbd> lo conserva en tu historial del portapapeles, y <kbd>Del</kbd> lo elimina hasta que lo vuelvas a enviar. Un prompt que pegaste o anclaste aparece una sola vez, en el momento más tardío entre cuando lo usaste y cuando lo enviaste por última vez.
- **Aparte:** los prompts nunca aparecen en *Todo* y nunca cuentan para los límites de tu historial.
- **Solo los tuyos:** los subagentes de Codex y las ejecuciones de `codex exec` se dejan fuera. Las imágenes se cuentan, no se guardan.
- `bclip prompts` los lista y busca en ellos desde una terminal. *Eliminar lo guardado…* en la tarjeta de la configuración elimina lo que se guardó ([Eliminar lo que dejó un origen](#tabs-for-other-apps)).

<a id="command-line-for-scripts-and-ai-agents"></a>
## Línea de comandos para scripts y agentes de IA

`bclip` permite que las terminales, los scripts y los agentes de programación con IA (Claude Code, Codex, Copilot CLI, …) trabajen con tu historial: listarlo, buscar en él y aplicarle grep, leer cualquier elemento exactamente como se copió, volver a poner algo en el portapapeles o esperar tu próxima copia. Se distribuye junto a la aplicación y le pregunta al BetterClipboard en ejecución (nunca abre el historial cifrado por sí mismo), e inicia BetterClipboard en segundo plano si hace falta.

> [!IMPORTANT]
> **Está desactivada de forma predeterminada.** Actívala en *Configuración › Línea de comandos (bclip)* y haz clic en *Agregar bclip a PATH* (o instala con `-AddToPath`). Mientras está activada, cualquier programa que se ejecute con tu usuario puede leer tu historial del portapapeles a través de ella: la misma confianza que ya les das a esos programas con tus archivos. Otras cuentas de Windows y la red no pueden conectarse, y cada comando se registra solo por su nombre, nunca con contenido.

| Comando | Lo que hace |
|---|---|
| `bclip list [-n 20] [-f FILTER] [-s 2h]` | Elementos recientes: id (`*` = anclado), tipo, antigüedad, aplicación de origen, primera línea. `FILTER` es `pinned`, `text`, `images`, `links` o `files` (rutas copiadas incluidas, con el tipo `path`), o una pestaña: `sharex`, `snipping`, `notepad++`, `run`, `pwsh`, `cmd`, `claude`, `codex`, `everything` |
| `bclip search <words…>` | Elementos que contienen todas las palabras (por subcadena, en cualquier idioma) |
| `bclip grep [-i] <regex>` | Líneas coincidentes como `id:line: text`, igual que `grep -n` |
| `bclip get [ID \| -r N] [--format text\|html\|rtf\|files\|png] [-o FILE]` | El contenido de un elemento, byte a byte (de forma predeterminada, el más reciente); las imágenes necesitan `-o file.png` |
| `bclip copy [ID] [--plain]` | Volver a poner un elemento en el portapapeles, como al elegirlo en el panel |
| `bclip put <text>` o `… \| bclip put` | Copiar texto (o la entrada estándar) al portapapeles y al historial |
| `bclip pin [ID]` · `unpin [ID]` · `delete ID` | Conservar un elemento para siempre, liberarlo o eliminarlo |
| `bclip forget ID` | Olvidar para siempre: eliminar el elemento y nunca volver a registrar su contenido (solo se deshace en la configuración) |
| `bclip wait [-t 60]` | Esperar hasta que copies algo y luego imprimirlo |
| `bclip prompts [words…] [-a claude\|codex] [--all]` | Tus prompts archivados de Claude Code y Codex, el más reciente primero, una fila por texto (`--all`: una fila por envío); las palabras buscan en ellos |
| `bclip prompt ID [-o FILE]` | Un prompt archivado, exactamente como lo enviaste |
| `bclip status` | Versión, cantidad de elementos, prompts archivados, estadísticas de captura |

Con los filtros `pwsh`, `cmd`, `claude`, `codex` y `everything`, `bclip list` muestra lo que pegaste, copiaste o conservaste de esas pestañas. Los prompts en sí están en `bclip prompts`.

Agrega `--json` a cualquier comando para obtener una salida estructurada (ids, tipos, horas, aplicación de origen, formatos, coincidencias de grep y el archivo de una imagen: ruta, nombre, formato, tamaño y fechas). Códigos de salida: `0` correcto · `1` no se encontró nada o se agotó el tiempo · `2` uso incorrecto · `3` BetterClipboard no responde o la línea de comandos está desactivada · `4` otro error. `bclip help <command>` muestra todas las opciones. `bclip` siempre responde en inglés, sea cual sea el idioma de la aplicación o de Windows: los scripts y los agentes dependen de su salida.

```powershell
bclip get                                 # ¿qué acabo de copiar?
bclip grep -i "exception|error" -s 1h     # errores copiados en la última hora, como id:line: text
bclip search invoice --json               # resultados estructurados para un agente
bclip get 42 -o shot.png                  # una imagen, como archivo PNG que un agente puede abrir
bclip wait -t 120                         # «copia el seguimiento de la pila y lo leo»
git diff | bclip put                      # devolverte texto a través del portapapeles
bclip list -f run -n 5                    # los últimos cinco comandos de Win+R
bclip prompts migration -a claude         # ¿qué le pregunté a Claude Code sobre la migración?
```

<a id="privacy"></a>
## Privacidad

**Tu portapapeles nunca sale de tu PC.** BetterClipboard no tiene telemetría ni cuenta, y no envía nada sobre ti, tu PC o tu portapapeles a nadie, aparte de los informes de errores que permitas.

- **Una sola solicitud propia:** una vez al día pide a GitHub la lista pública de versiones de este proyecto (`https://api.github.com/repos/Nucs/BetterClipboard/releases`), indicando solo la versión de la aplicación ([declaración de privacidad de GitHub](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement)). *Configuración › Actualizaciones*, o instalar con `-NoUpdateCheck`, la desactiva. La edición de Microsoft Store no hace ninguna.
- **Informes de errores, solo con tu permiso:** cuando BetterClipboard se cierra por un error o deja de responder, puede enviar un informe a su desarrollador (a `https://reports.nucs.dev`, que funciona en Cloudflare): el tipo del error, su mensaje y en qué parte del código ocurrió, las versiones de la aplicación y de Windows, cómo se instaló, un número aleatorio de esta copia, la hora y lo que escribiste en su cuadro *¿Qué estabas haciendo?*, si escribiste algo. Pregunta una vez antes de enviar ninguno y muestra lo que contiene un informe; con *Preguntar cada vez*, cada informe se muestra antes de enviarse. Los informes se convierten en incidencias públicas de GitHub; tu portapapeles nunca se añade a uno, aunque el mensaje de un error puede nombrar un archivo o una carpeta. *Configuración › Privacidad* cambia la respuesta, e instalar con `-NoErrorReports` los desactiva. El servidor guarda un informe 90 días, y el país de tu dirección de red, nunca la dirección ([política de privacidad de Cloudflare](https://www.cloudflare.com/privacypolicy/)).
- **Todo lo demás es tu clic:** *Comprobar ahora*, *Actualizar y reiniciar*, el instalador, un vínculo que abres.
- **Cifrado en reposo:** el historial solo se abre para tu cuenta, en esta PC.
- **Fuera:** las copias marcadas como privadas, 46 administradores de contraseñas y todo aquello a lo que aplicas *Olvidar para siempre*.
- **Lo que lee, cada cosa activada de forma predeterminada y con su propio interruptor en la configuración:** el historial propio del portapapeles de Windows, tus carpetas de capturas, Notepad++, la lista de Win+R, el historial de PowerShell y del Símbolo del sistema, Everything y los prompts que envías a Claude Code y Codex. Solo se leen, nunca se cambian.
- **La línea de comandos está desactivada de forma predeterminada:** mientras *Línea de comandos (bclip)* está activada, los programas que se ejecutan como tú pueden leer el historial a través de ella.

Aparte de la comprobación de actualizaciones, **este programa no transferirá ninguna información a otros sistemas en red a menos que lo solicite específicamente el usuario o la persona que lo instala o lo opera.**

<a id="build-from-source"></a>
## Compilar desde el código fuente

Requiere el [SDK de .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0) en Windows.

```powershell
dotnet build BetterClipboard.sln
dotnet test --solution BetterClipboard.sln        # las pruebas del portapapeles se ejecutan en una estación de ventanas privada,
                                                  # así que nunca tocan tu portapapeles real
pwsh tools/release/package.ps1 -Version 0.1.0     # exactamente los zip y .7z de la versión + SHA256SUMS.txt
pwsh tools/release/package-msix.ps1 -Version 0.1.0 -Architectures x64 -NewTestCertificate
                                                  # el paquete de Microsoft Store, firmado para una PC de prueba
```

> [!TIP]
> Cuando experimentes, apunta `BETTERCLIPBOARD_DATA_DIR` a una carpeta temporal para que tu historial real quede limpio.

Para ejecutar tu propia compilación como tu aplicación instalada, publícala en la carpeta dev-builds de esta PC (`%LOCALAPPDATA%\BetterClipboard\dev-builds`); el botón de actualización de la aplicación instalada la ofrece entonces:

```powershell
pwsh tools/release/publish-dev.ps1             # compila el commit de HEAD (nunca cambios sin confirmar) como X.Y.Z-dev.N.g<sha>
pwsh tools/release/publish-dev.ps1 -Install    # la primera vez: la instala ya (una 0.2.9 instalada o anterior no sabe
                                               # leer la carpeta); el botón de actualización hace el resto
```

El botón de actualización de una compilación de desarrollo siempre ofrece también la versión más reciente de GitHub, como camino de vuelta.
Las versiones las compila [`.github/workflows/release.yml`](../../.github/workflows/release.yml) a partir de una etiqueta `v*`.
Las traducciones viven en la propia compilación, un archivo por idioma: [docs/localization.md](../localization.md) explica cómo agregar uno o corregir una cadena.

<a id="license"></a>
## Licencia

[MIT](../../LICENSE). Los componentes de terceros se enumeran en [THIRD-PARTY-NOTICES.md](../../THIRD-PARTY-NOTICES.md), y en la aplicación en *Configuración › Terceros*, junto con las aplicaciones con las que funciona (Claude Code, Codex, Everything, PowerShell y ShareX), cada una con su vínculo oficial. BetterClipboard no está afiliado a Anthropic, Microsoft, OpenAI, voidtools ni al equipo de ShareX.
