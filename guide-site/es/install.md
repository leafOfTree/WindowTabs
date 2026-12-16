---
description: Descarga WindowTabs, ejecútalo por primera vez y busca actualizaciones.
---

# Instalación y actualización

## Descarga y ejecuta WindowTabs {#install}

[Descarga la última versión estable de WindowTabs.exe](https://github.com/leafOfTree/WindowTabs/releases/latest/download/WindowTabs.exe), guarda el archivo en la carpeta donde quieras conservarlo y haz doble clic en él. Cuando se inicie, verás su icono en el área de notificación, junto al reloj. Si no aparece, despliega los iconos ocultos.

<GuideDiagram kind="tray" caption="Abre los iconos ocultos y busca el de las dos pestañas superpuestas." />

## Iniciar con Windows {#startup}

Haz clic derecho en el icono y abre **Configuración… → General**. Activa **Iniciar con Windows** para que WindowTabs se ejecute al iniciar sesión.

## Actualizar {#update}

Haz clic en el número de versión al pie de la ventana de configuración y elige **Comprobar ahora**. Si aparece **Descargar y actualizar**, selecciona esa opción para instalar la actualización. WindowTabs se reiniciará. También puedes actualizarlo manualmente.

Descarga el ejecutable nuevo. Haz clic derecho en el icono de notificación y selecciona **Salir de WindowTabs**. Sustituye el archivo anterior por el nuevo y ábrelo. Se conservará tu configuración.

## Desinstalar {#remove}

Desactiva **Iniciar con Windows** si está activado. Haz clic con el botón derecho en el icono del área de notificación, selecciona **Salir de WindowTabs** y elimina `WindowTabs.exe`.

Si también quieres borrar la configuración, consulta la ruta del archivo en **Configuración → Asistencia** antes de salir. La ruta habitual es `%AppData%\WindowTabs\WindowTabsSettings.json`. En modo portátil, el archivo está junto al ejecutable. Elimínalo después de salir. Si encuentras `WindowTabsSettings.json.bak` o `WindowTabsSettings.txt` en la misma carpeta, muévelos a otra ubicación para evitar que WindowTabs vuelva a cargar la configuración anterior.

## Siguiente paso {#next}

<div class="guide-next">
<a href="./"><strong>Crea tu primer grupo de pestañas</strong><span>Agrupa dos ventanas y cambia entre ellas.</span></a>
</div>
