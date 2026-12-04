# Agrupa ventanas de distintas aplicaciones con una regla

1. Abre **Configuración → Reglas de aplicaciones → Grupos entre aplicaciones**. Crea un grupo y añade las aplicaciones que usas para la misma tarea.
2. Si solo necesitas algunas de sus ventanas, abre el menú de la aplicación en la fila del grupo. Elige una condición por título, clase de ventana o línea de comandos.
3. Abre una ventana que cumpla la condición y comprueba que se incorpore al grupo. Si has elegido un título, abre también una ventana con otro título. Debería quedar fuera.

<RuleSettings mode="cross" page="Reglas de aplicaciones" :labels='["Grupos entre aplicaciones", "Añadir grupo", "Título de la ventana", "Clase de ventana", "Línea de comandos"]' caption="Elige Añadir grupo y pulsa + en su fila para añadir aplicaciones. Haz clic en una aplicación de la fila para elegir qué ventanas incluir." />

<GuideDiagram kind="rule" caption="La regla por título reúne las dos ventanas de Atlas. La ventana Notes queda fuera." />

## Una ventana se ha unido al grupo equivocado {#troubleshooting}

- Si ocurre con ventanas de la misma aplicación, haz clic derecho en una pestaña y comprueba **Agrupar ventanas automáticamente**.
- Si son aplicaciones diferentes, abre **Configuración → Reglas de aplicaciones** y revisa los grupos entre aplicaciones y los grupos manuales que se recuerdan debajo.
- Abre otra ventana para probar la regla actualizada. Si quieres separar una ventana que ya está en el grupo, arrastra su pestaña fuera de la barra.

## Siguiente paso {#next}

<div class="guide-next">
<a href="./workspace.html"><strong>Guarda y restaura un espacio de trabajo</strong><span>Recupera tus grupos y sus posiciones en el escritorio.</span></a>
<a href="./edit.html"><strong>Edita los grupos</strong><span>Mueve ventanas entre grupos y guarda los cambios.</span></a>
</div>
