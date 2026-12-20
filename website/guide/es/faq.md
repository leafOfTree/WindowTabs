---
description: Resuelve problemas con las pestañas, el arrastre de archivos y ventanas, la barra de tareas, los gestos y los atajos.
---

# Preguntas frecuentes

## ¿Por qué no aparece la barra de pestañas?

Acerca el puntero al borde donde suele aparecer la barra para comprobar si [está oculta](./appearance.md#troubleshooting). Si sigue sin aparecer, comprueba que [las pestañas estén activadas para esa aplicación](./app-tabs.md). Prueba con una ventana normal. Los cuadros de diálogo no tienen pestañas.

## ¿Por qué no pasa nada al soltar?

Para agrupar ventanas, arrastra una **pestaña de WindowTabs** hasta la barra de pestañas de la otra ventana. Para [dividir la vista](./split.md#drag), coloca la pestaña justo dentro del borde de la otra ventana. Mantenla ahí hasta que se amplíe la vista previa y suéltala. Si no puedes soltar un archivo, comprueba los permisos de ambas aplicaciones. Windows puede impedir que arrastres archivos de una aplicación con permisos normales a otra que se ejecuta como administrador.

## ¿Por qué aparecen varios botones del mismo grupo en la barra de tareas? {#taskbar-buttons}

Comprueba que esté activada la opción de [combinar los iconos del grupo](./taskbar.md). Si lo está, revisa si WindowTabs y las aplicaciones del grupo se ejecutan con los mismos permisos. Si solo WindowTabs se ejecuta como administrador, ciérralo y vuelve a abrirlo normalmente. [Caso en GitHub #84](https://github.com/leafOfTree/WindowTabs/issues/84)

## ¿Cómo uso gestos solo en el Explorador de archivos? {#explorer-gestures}

Deja activada la opción **Usar gestos**. En la [configuración de gestos](./gestures.md), desactiva **En todas partes**. Añade tus gestos al Explorador (`explorer.exe`) y deja activada solo esa aplicación. Si únicamente necesitas arrastrar con el botón derecho en Photoshop, puedes dejar **En todas partes** activado y desactivar la entrada de Photoshop. [Caso en GitHub #125](https://github.com/leafOfTree/WindowTabs/issues/125)

## ¿Cómo conservo los atajos Ctrl+número de mi aplicación? {#number-shortcuts}

Activa la ventana de esa aplicación. Abre la [paleta de comandos](./palette.md) y desactiva **Cambiar de pestaña por número en esta aplicación**. Los atajos numéricos seguirán disponibles en las demás aplicaciones. [Caso en GitHub #5](https://github.com/leafOfTree/WindowTabs/issues/5)

## Otras dudas

[Un atajo no responde](./shortcuts.md#troubleshooting) · [Faltan ventanas al restaurar un espacio de trabajo](./workspace.md#missing)

## ¿Necesitas ayuda?

Abre **Configuración → Asistencia**, despliega **Informe de diagnóstico** y elige **Copiar informe como JSON**. Pega el informe en un editor de texto y revísalo antes de compartirlo. Al [informar del problema en GitHub](https://github.com/leafOfTree/WindowTabs/issues), incluye los datos pertinentes del informe, los pasos para reproducir el problema, el resultado esperado y lo que ocurrió.
