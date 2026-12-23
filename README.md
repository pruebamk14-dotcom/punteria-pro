# Puntería Pro

Compañero para Rainbow Six Siege en Windows. Detecta si el juego está abierto, revisa la configuración del equipo, resume tus partidas guardadas e incluye un entrenador de puntería.

No modifica el juego. Solo muestra una partida en curso si es privada, y con rondas ya terminadas.

## Qué incluye

- **Partidas:** marcador, mejor jugador, mejor jugada, notas, bajas, tiros a la cabeza y bajas ronda por ronda.
- **En vivo:** la partida privada que se está jugando; se actualiza al terminar cada ronda. Las partidas en línea solo aparecen cuando acaban.
- **Ranking:** puestos de quienes jugaron contigo, calculados con tus repeticiones. Se queda en tu equipo.
- **En línea:** ranking, conectados y mejor de la semana entre quienes deciden participar. Viene apagado.
- **Simulador:** un 1 contra 1 imaginado con los números y operadores reales de dos jugadores.
- **Jugadores:** historial contigo y contra ti.
- **Juego limpio:** señala números poco habituales, compara a cada jugador con sus otras partidas, da los momentos que mirar en la repetición y copia un informe. En una privada avisa al acabar cada ronda. Es un indicio, no un detector de trampas.
- **Mi nivel:** tu nota, tus puntos fuertes y tus resultados por operador.
- **Mi mouse:** foto, DPI, Hz y batería leídos de Logitech G HUB, y la sensibilidad del juego. Un botón copia tu configuración para compartirla; no se envía sola.
- **Seguridad:** pantalla, aceleración, Raw Input, Reflex, VSync, memoria, BattlEye y programas de riesgo.
- **Entrenador:** cabezas, ajuste fino, seguimiento, prueba de Hz y medición de DPI.

## Uso

Descarga `PunteriaPro.zip` desde la [página](https://pruebamk14-dotcom.github.io/punteria-pro/), extrae todo y abre `PunteriaPro.exe`. No hay que instalar nada. Si lo compilas tú con el comando de abajo, necesitas .NET 10.

Para ver partidas, activa Match Replay en las opciones del juego. Una partida en línea aparece 10 minutos después de su última ronda o al cerrar el juego.

Para usar imágenes de operadores, pon archivos PNG en `app\operadores` con el nombre en mayúsculas y sin acentos ni espacios, por ejemplo `ASH.png` o `JAGER.png`. Las que uso salen de [r6operators](https://github.com/marcopixel/r6operators) 2.12.0. Los dibujos son de Ubisoft, así que no se incluyen en el repositorio. Sin ellas se muestran las iniciales.

## Compilar

```powershell
dotnet publish src -c Release -o app
```

## Cómo funciona

| Dato | Origen |
|---|---|
| Juego abierto | Nombre del proceso en la lista de Windows |
| Configuración | `GameSettings.ini` en Documentos |
| Partidas y bajas | Archivos `.rec` de `MatchReplay`, solo lectura |
| Mouse | `settings.db` y las imágenes locales de G HUB, solo lectura |

El programa no lee la memoria del juego, no inyecta código, no usa hooks, no intercepta la red, no simula el mouse y no dibuja sobre el juego. Solo usa internet en la pantalla «En línea»: al abrirla pide el ranking, y si decides participar sube tu apodo, tus propios números y si tienes el programa abierto. Nunca sube los de otros jugadores. Puedes borrar tus datos desde esa pantalla.

El servidor es Supabase. `servidor/supabase.sql` crea la tabla y sus permisos, y `servidor/probar.mjs` los comprueba.

## Límites

- No es un producto de Ubisoft ni está certificado por ellos.
- El formato `.rec` no está documentado y puede cambiar con una actualización. Probado con la versión Y11S4.
- Cuenta bajas a la cabeza, no todos los disparos: los disparos fallados no se leen.
- La nota de 0 a 10 es un cálculo propio (`src/Score.cs`), no una puntuación del juego.

## Librerías

ZstdSharp.Port y Microsoft.Data.Sqlite.
