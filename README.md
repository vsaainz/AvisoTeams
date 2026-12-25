# 🔔 Aviso Teams

**Un pitido cuando alguien dice tu nombre en la llamada.** App de escritorio para Windows que escucha Microsoft Teams y te avisa cuando se dice una palabra clave.

| Escuchando | Te acaban de llamar |
|---|---|
| ![Panel de Aviso Teams escuchando: la palabra Víctor subrayada en amarillo sobre la señal de sonido](docs/img/panel.png) | ![La cabecera entera en amarillo con la frase en la que han dicho el nombre](docs/img/aviso.png) |

*Capturas con datos inventados (modo `--demo`).*

## Por qué la he hecho

Me paso las **8 horas laborales en llamada**. En el equipo de IT trabajamos así: todos conectados y cada uno a lo suyo. Es cómodo, porque para preguntar algo basta con hablar, pero a menudo hay **conversaciones cruzadas** que no van conmigo.

El problema llega cuando estoy concentrado en otra cosa, o tengo el volumen bajo, y alguien dice «Víctor, ¿puedes mirar esto?». Para mí era ruido de fondo y no me enteraba.

Así que he desarrollado esta app: **vigila la llamada por mí y, cuando alguien dice mi palabra clave, suena un pitido** (pipipí, pipipí, pipipí). El resto del tiempo puedo seguir concentrado.

## Qué hace

- **Palabra clave a tu gusto**: tu nombre, un apodo, «incidencia»… o varias separadas por comas. Con o sin tilde, en mayúsculas o minúsculas.
- **Escucha por dos vías a la vez**: el audio de la llamada y los subtítulos o la transcripción de Teams.
- **Eliges qué dispositivo escucha y por cuál pita**: por ejemplo, la llamada en los cascos y el pitido por los altavoces.
- **Avisa mientras aún están hablando**, sin esperar a que acaben la frase.
- **Funciona con Teams bajito**: iguala el volumen antes de reconocer la voz.
- Cinco sonidos, volumen, repeticiones y un botón para probarlo.
- Guarda a la vista los últimos avisos con la frase, para saber qué te estaban preguntando.
- Se queda junto al reloj y se puede pausar.
- Tema claro u oscuro, según tengas Windows.

## Privacidad

En una llamada de trabajo se habla de cosas de trabajo, así que **todo ocurre en tu PC**:

- El audio **no se graba ni se envía**. El reconocimiento de voz funciona sin internet.
- Las frases de los últimos avisos solo están en memoria y se borran al salir.
- El registro apunta la hora de cada aviso, nunca lo que se dijo.
- No usa tu cuenta de Teams ni se conecta a ella.

Aun así, comprueba que las normas de tu empresa permiten usar una herramienta como esta.

## Instalación

Necesitas Windows 10 u 11 de 64 bits y el [SDK de .NET 10](https://dotnet.microsoft.com/download) o posterior.

```powershell
git clone https://github.com/vsaainz/AvisoTeams.git
cd AvisoTeams
powershell -ExecutionPolicy Bypass -File arrancar.ps1
```

La primera vez descarga el modelo de voz en español (38 MB) y compila. Después abre directamente. Para cerrarla, «Salir del todo» o `parar.ps1`.

Para llevarla a un PC sin .NET, copia la carpeta que crea este comando:

```powershell
dotnet publish -c Release -o portable --self-contained true
```

## Cómo se usa

1. Haz clic en la palabra en amarillo y escribe la tuya. Si quieres vigilar varias, sepáralas con comas.
2. En **Dónde escuchar**, elige el altavoz o los cascos por los que suena Teams. La señal de arriba se mueve cuando llega sonido.
3. En **Dónde pitar**, elige el dispositivo y el sonido, y pulsa **Probar**.
4. Si quieres usar también la transcripción, deja abiertos en la reunión los subtítulos en directo o el panel **Transcripción**: la app lee lo que hay en pantalla.

De un vistazo:

| Lo que ves | Qué pasa |
|---|---|
| La palabra en amarillo y la señal moviéndose | Está escuchando |
| La palabra en amarillo y una línea de puntos | Está atenta, pero no llega sonido |
| Toda la cabecera en amarillo, con la frase | Te acaban de llamar |
| La palabra sin rellenar y una línea cortada | Está en pausa; si sale en rojo con un triángulo, hay un fallo |

| Tema claro | Más opciones |
|---|---|
| ![Panel en tema claro](docs/img/panel_claro.png) | ![Panel con las opciones avanzadas abiertas](docs/img/ajustes.png) |

## Verla sin una llamada

```powershell
app\AvisoTeams.exe --demo
```

Abre el panel con datos inventados: no captura audio, no lee Teams y no guarda nada. Admite `--tema=claro|oscuro` y `--estado=atenta|sinsonido|error|pausa|aviso|vacio`.

## Cómo funciona por dentro

```mermaid
flowchart LR
    A[Audio del altavoz] --> B[Igualar volumen y pasar a 16 kHz]
    B --> C[Voz a texto con Vosk]
    D[Subtítulos o transcripción de Teams] --> E[Lectura por accesibilidad]
    C --> F{¿Está la palabra clave?}
    E --> F
    F -- Sí --> G[Pitido]
```

| Archivo | Qué hace |
|---|---|
| `Servicios/EscuchaAudio.cs` | Captura lo que suena por el dispositivo (WASAPI loopback, sin micrófono) y lo reconoce con Vosk |
| `Servicios/Remuestreador.cs` | Convierte el audio a las 16.000 muestras por segundo que pide el motor |
| `Servicios/LectorTranscripcion.cs` | Lee los subtítulos de Teams con UI Automation, como un lector de pantalla |
| `Servicios/DetectorPalabra.cs` | Compara sin tildes y por palabra entera: «victoria» no cuenta como «Víctor» |
| `Servicios/Pitido.cs` | Genera los sonidos y los reproduce por el dispositivo elegido |
| `MainWindow.xaml` y `.cs` | El panel y el icono junto al reloj |
| `Controles/` | La señal de sonido y las frases con la palabra subrayada |
| `Temas/` | Los colores en claro, oscuro y alto contraste |
| `ModoDemo.cs` | Los datos inventados de `--demo` |

## Pruebas

Hechas con voces sintéticas y la palabra «Víctor»:

| Prueba | Resultado |
|---|---|
| Frases con la palabra, incluidas muy bajitas y con otra voz de fondo | 31 de 32 detectadas |
| Frases sin la palabra | 1 aviso falso en 16 (confundió «vector») |
| 50 minutos de narración sin la palabra | 0 avisos falsos |

## Límites

- Si Teams está **silenciado o a cero en el mezclador de Windows**, no hay audio que escuchar; solo queda la transcripción.
- La palabra tiene que estar en el vocabulario del motor de voz. Si no la conoce, el panel lo avisa.
- La lectura de la transcripción **está probada con una página simulada, todavía no en una reunión real**. Si no la encuentra, «Más opciones → Guardar diagnóstico» guarda cómo está hecha la ventana, sin los textos, para poder ajustarla.
- El reconocimiento es en español. Para otro idioma, cambia el contenido de `modelo/` por otro [modelo de Vosk](https://alphacephei.com/vosk/models).

## Hecho con

C# y WPF (.NET 10), [Vosk](https://alphacephei.com/vosk/) para la voz y [NAudio](https://github.com/naudio/NAudio) para el audio.

Proyecto personal, sin relación con Microsoft. Microsoft Teams es una marca de Microsoft.
