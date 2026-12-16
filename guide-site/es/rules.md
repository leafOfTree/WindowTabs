---
description: Crea una regla para agrupar ventanas de distintas aplicaciones.
---

# Agrupa ventanas de distintas aplicaciones con una regla

1. Abre **Configuración → Reglas de aplicaciones → Grupos de varias aplicaciones** y haz clic en **Añadir grupo**. Usa el botón **+** de la fila del grupo para añadir aplicaciones.
2. Al añadir una aplicación, se selecciona **Todas las ventanas**. Haz clic en el nombre de la aplicación dentro del grupo para limitar qué ventanas se incluyen. Los cambios se aplican de inmediato y pueden mover ventanas que ya estén abiertas. Los grupos creados a mano se mantienen intactos.

<GuideScreenshot kind="cross" caption="En la interfaz en inglés, al hacer clic en notepad.exe se abre la lista de condiciones. La opción seleccionada es All windows (Todas las ventanas)." />

Por ejemplo, para agrupar las ventanas de un proyecto, elige **Título de la ventana…**, selecciona **Contiene** y escribe `Atlas`. Configura la condición para cada aplicación que quieras filtrar. Escribe un valor por línea. Basta con que coincida una línea, sin distinguir entre mayúsculas y minúsculas.

<GuideDiagram kind="rule" caption="La regla por título reúne las dos ventanas de Atlas. La ventana Notes queda fuera." />

**Título de la pestaña…** compara el nombre que aparece en la pestaña, incluido el que le hayas dado. **Clase de ventana…** es útil si el título de la ventana cambia a menudo. **Línea de comandos…** solo comprueba los argumentos de inicio y omite la ruta del programa.

WindowTabs aplica la primera condición que se cumpla para la aplicación. Si no se cumple ninguna, comprueba la regla **Todas las ventanas** y después la [agrupación automática](./auto-group.md).

## Una ventana se ha unido al grupo equivocado {#troubleshooting}

- Si ocurre con ventanas de la misma aplicación, haz clic derecho en una pestaña y comprueba **Agrupar ventanas automáticamente**.
- Si las ventanas son de distintas aplicaciones, revisa las reglas de **Grupos de varias aplicaciones** y la lista **Grupos creados manualmente** que aparece debajo. Con **Desagrupar** puedes borrar un grupo manual guardado y separar sus ventanas sin cerrarlas.
- Abre otra ventana para probar la regla actualizada. Si quieres separar una ventana que ya está en el grupo, arrastra su pestaña fuera de la barra.

## Siguiente paso {#next}

<div class="guide-next">
<a href="./workspace.html"><strong>Guarda y restaura un espacio de trabajo</strong><span>Recupera tus grupos y sus posiciones en el escritorio.</span></a>
<a href="./edit.html"><strong>Edita los grupos</strong><span>Mueve ventanas entre grupos y guarda los cambios.</span></a>
</div>
