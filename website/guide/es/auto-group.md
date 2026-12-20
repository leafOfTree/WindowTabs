---
description: Agrupa automáticamente las ventanas nuevas del Explorador y descubre cuándo tienen prioridad las reglas para varias aplicaciones.
---

# Agrupa automáticamente las ventanas de una aplicación

1. Abre el Explorador de archivos. En **Configuración → Reglas de aplicaciones**, marca **Agrupación automática** en la fila de `explorer.exe`. También se marcará **Pestañas**. Si solo marcas **Pestañas**, las ventanas permanecerán separadas a menos que una regla las agrupe.
2. Abre una segunda ventana del Explorador en el mismo escritorio virtual. Abrir una pestaña dentro del Explorador no activa la agrupación. También puedes activar o desactivar la función con un clic derecho en una pestaña de WindowTabs y la opción **Agrupar ventanas automáticamente**.

<GuideScreenshot kind="auto" caption="En la interfaz en inglés, el Explorador tiene marcadas las opciones Tabs (Pestañas) y Auto-group (Agrupación automática). El Bloc de notas solo tiene marcada la opción Tabs." />

<ProductDemo kind="auto-group" label="Las ventanas del Explorador se reúnen en un grupo. La animación de la transición se añadió al vídeo." />

## ¿A qué grupo se unirá una ventana? {#priority}

1. Al reiniciarse, WindowTabs primero intenta devolver las ventanas que siguen abiertas a sus grupos anteriores. Para las ventanas nuevas, las [reglas de varias aplicaciones](./rules.md) que se cumplan tienen prioridad sobre la agrupación automática.
2. Con **Agrupación automática** activada, las demás ventanas nuevas se unen al grupo automático de la aplicación en el mismo escritorio virtual. Si no existe, la primera ventana crea un grupo nuevo. Los grupos que creaste a mano se mantienen aparte.
3. Si hay una regla activa para **Todas las ventanas**, la fila de la aplicación se deshabilita y se conservan tus opciones. Para poder cambiarlas, limita la regla con una condición, como el título de la ventana, o desactívala.

## Siguiente paso {#next}

<div class="guide-next">
<a href="./rules.html"><strong>Agrupa ventanas de distintas aplicaciones con una regla</strong><span>Crea una regla para agrupar ventanas de distintas aplicaciones.</span></a>
<a href="./edit.html"><strong>Edita los grupos</strong><span>Mueve ventanas entre grupos y guarda los cambios.</span></a>
</div>
