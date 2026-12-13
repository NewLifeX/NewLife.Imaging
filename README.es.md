# NewLife.Imaging - Biblioteca de imágenes y renderizado 2D totalmente administrada

![GitHub top language](https://img.shields.io/github/languages/top/newlifex/NewLife.Imaging?logo=github)
![GitHub License](https://img.shields.io/github/license/NewLifeX/NewLife.Imaging?logo=github)
![NuGet Downloads](https://img.shields.io/nuget/dt/NewLife.Imaging?logo=nuget)
![NuGet](https://img.shields.io/nuget/v/NewLife.Imaging?logo=nuget)
![NuGet prerelease](https://img.shields.io/nuget/vpre/NewLife.Imaging?label=dev%20nuget&logo=nuget)
[![test](https://github.com/NewLifeX/NewLife.Imaging/actions/workflows/test.yml/badge.svg?branch=master)](https://github.com/NewLifeX/NewLife.Imaging/actions/workflows/test.yml)
![locales](https://img.shields.io/badge/locales-11-2ea44f?logo=dotnet)
![platform](https://img.shields.io/badge/platform-Windows%20%7C%20Linux%20%7C%20macOS%20%7C%20Android%20%7C%20iOS-blue)
![arch](https://img.shields.io/badge/arch-AnyCPU-orange)
[![contributors](https://img.shields.io/github/contributors/NewLifeX/NewLife.Imaging?logo=github)](https://github.com/NewLifeX/NewLife.Imaging/graphs/contributors)

<!-- lang:start -->
🌐 [English](README.md) | [简体中文](README.zh-CN.md) | [繁體中文](README.zh-TW.md) | [Deutsch](README.de.md) | [日本語](README.ja.md) | [Français](README.fr.md) | [Português](README.pt.md) | [Русский](README.ru.md) | [한국어](README.ko.md) | [العربية](README.ar.md)
<!-- lang:end -->

> Esta traducción puede estar desactualizada; consulte el [README en inglés](README.md).

Biblioteca .NET totalmente administrada para imágenes y renderizado 2D: códecs JPEG, PNG, GIF, BMP, ICO, QOI, PNM, TGA, HDR, EXR y PSD, procesamiento de píxeles, primitivas de dibujo, renderizado 2D con estado y relleno vectorial mínimo, metadatos, sin dependencias nativas de forma predeterminada. La pila de renderizado (rasterizador, primitivas de dibujo, composición de texto, composición y regiones sucias) se expone como un núcleo reutilizable; el marco de interfaz que construye un árbol de elementos, diseño y controles sobre él vive en el repositorio separado [NewLife.UI](https://github.com/NewLifeX/NewLife.UI).

Fuente: https://github.com/NewLifeX/NewLife.Imaging  
NuGet: `NewLife.Imaging`

## Inicio rápido

```bash
dotnet add package NewLife.Imaging
```

```csharp
using NewLife.Imaging;

var frame = ImageFrame.Create(640, 480, PixelFormat.Rgb24);
var row = frame.GetRowSpan(0);
row[0] = 255;
Console.WriteLine(ImageInfo.From(frame));

// Decodifica un archivo JPEG, PNG, GIF, BMP, TIFF, WebP, ICO, QOI o PNM
var photo = NewLife.Imaging.Codecs.ImageCodecs.Decode(File.ReadAllBytes("photo.jpg"));

// Genera un captcha para una página de inicio de sesión
var captcha = NewLife.Imaging.Drawing.CaptchaGenerator.Generate();
File.WriteAllBytes("captcha.png", captcha.ToPng());

// Dibuja una escena 2D con estado (formas, degradados, imágenes, texto) sin dependencias nativas
var canvas = new NewLife.Imaging.Rendering.RenderCanvas(photo);
canvas.FillRect(16, 16, 220, 96, new NewLife.Imaging.Rendering.RenderPaint { Color = ImageColor.FromArgb(160, 0, 0, 0) });
```

Destinos: `net45`, `netstandard2.0`, `netstandard2.1`, `net8.0`, `net8.0-windows10.0.19041.0`.

## Características

La biblioteca incluye el modelo de píxeles, el contrato de códecs, el procesamiento de píxeles, las primitivas de dibujo, un motor de renderizado 2D con estado y códecs totalmente administrados. JPEG, PNG, GIF, BMP, ICO, QOI, PNM y TIFF (baseline, Deflate/LZW/PackBits, flotantes de 8/16/32 bits, CMYK) codifican y decodifican en el paquete principal; WebP admite codificación/decodificación VP8L sin pérdida, codificación/decodificación VP8 con pérdida de fotograma clave con alfa y animación VP8/VP8L; JPEG admite codificación/decodificación CMYK. GIF, ICO, TIFF, WebP y APNG admiten varios fotogramas en lectura y escritura. Los metadatos cubren bloques EXIF/XMP/IPTC/ICC sin procesar, modelos de etiquetas EXIF/IPTC/XMP, orientación, DPI, bloques de texto PNG y comentarios JPEG. La aceleración opcional OpenCL y nvJPEG se detecta en tiempo de ejecución y recurre a las rutas administradas. Los códecs TGA y Radiance HDR, la decodificación OpenEXR y la lectura/escritura PSD/PSB plana también están en el paquete principal. La codificación/decodificación HEIC es un códec HEVC intra totalmente administrado del repositorio (Main/Main 10, 4:2:0 y monocromo, rejillas, alfa, desbloqueo, SAO, WPP) sin paquete de códec de terceros; la decodificación JBIG2 está integrada en el paquete principal como implementación independiente; JPEG 2000 se codifica/decodifica totalmente administrado en el paquete principal (JP2/J2K, 5/3 sin pérdida y 9/7 con pérdida, 8/16 bits); la codificación y la decodificación modular sin pérdida de JPEG XL son totalmente administradas en el paquete principal (fotograma único, gris/RGB/alfa, 8/16 bits, LZ77, predictor ponderado, paleta, RCT, Squeeze, multigrupo, verificados píxel a píxel contra libjxl), mientras que VarDCT y la animación recurren a libjxl del sistema; la decodificación AVIF es totalmente administrada para imágenes fijas intra AV1, con bibliotecas del sistema (WIC/ImageIO/libheif) como respaldo, y la codificación AVIF usa libheif del sistema, quedando aplazada la codificación AVIF totalmente administrada. PNG también admite codificación en flujo real fila a fila mediante `IImageStreamingEncoder`.

## Rendimiento

El benchmark compara `NewLife` con la competencia en la ruta predeterminada. En un i9-10900K, el corpus de fotos de 256² tarda 0,66 ms en decodificar PNG y 1,21 ms en decodificar JPEG; la codificación PNG y JPEG tarda 2,55 ms y 0,96 ms. Las rutas de aceleración opcionales se validan por separado y no forman parte de la comparación predeterminada. Tablas completas en [Pruebas de rendimiento](Doc/性能测试.md) y [Análisis competitivo](Doc/竞品分析.md).

<details>
<summary><b>Códecs de imagen</b></summary>

| Capacidad | Qué aporta |
| --- | --- |
| Modelo de fotograma | Un búfer plano, un formato de píxel y una convención de zancada compartidos por todas las bibliotecas NewLife |
| Formatos de píxel | Gray/RGB/BGR/RGBA/BGRA de 8 bits, Gray/RGB/RGBA de 16 bits, Gray/RGB/RGBA en coma flotante y CMYK32 con diseño de bytes explícito |
| Contrato de códec | `IImageDecoder` / `IImageEncoder` y un registro `ImageCodecs` seguro para subprocesos con búsqueda por extensión y número mágico |
| JPEG, PNG, GIF, BMP, ICO, QOI, PNM | Codificación y decodificación totalmente administradas |
| WebP, TIFF | Codificación y decodificación totalmente administradas: VP8L sin pérdida, VP8 con pérdida de fotograma clave con alfa, animación; TIFF con Deflate/LZW/PackBits, 8/16/32 bits y varios fotogramas |
| PSD/PSB | Codificación/decodificación plana totalmente administrada: lee imágenes combinadas de 8 bits RGB/escala de grises/CMYK/indexado (sin comprimir o RLE), escribe PSD plano RGB/escala de grises; no analiza capas ni máscaras |
| TGA, HDR, EXR | Codificación/decodificación TGA y Radiance HDR; decodificación OpenEXR por líneas de barrido (canales half/float, NONE/RLE/ZIP) |
| nvJPEG opcional | Decodificación nvJPEG con CUDA 12.x; si no, vuelve al decodificador administrado |
| Detección de formato | Detección por número mágico con `FindByData` para todos los formatos compatibles |

</details>

<details>
<summary><b>Procesamiento de imágenes</b></summary>

Implementado hoy: conversión de formato de píxel; cambio de tamaño con vecino más cercano, bilineal, bicúbico y promedio de área; recorte y expansión del lienzo; rotación en ángulo recto y arbitraria; volteo; brillo, contraste, gamma, saturación y canales; escala de grises y binarización de Otsu; convolución (desenfoque, gaussiano, enfoque y Sobel); premultiplicación y composición Porter-Duff; histograma, niveles automáticos y ecualización; cuantización de paleta con tramado; y desenfoque gaussiano OpenCL opcional.

| Capacidad | Qué aporta |
| --- | --- |
| Conversión de formato de píxel | Pase entre RGB, BGR, RGBA, BGRA y escala de grises sin salir del modelo |
| Cambio de tamaño y recorte | Vecino más cercano, bilineal, bicúbico y promedio por área; recorte rectangular y expansión de lienzo |
| Rotación y volteo | Rutas sin pérdida para ángulos rectos y rotación de ángulo arbitrario |
| Ajuste de color | Brillo, contraste, saturación y gamma por canal |
| Escala de grises y umbral | Escala de grises ponderada, umbral fijo y binarización de Otsu |
| Convolución | Desenfoque medio y gaussiano, nitidez y detección de bordes Sobel |
| Composición alfa | Premultiplicación, despremultiplicación y modos Porter-Duff comunes |
| Histograma y cuantización | Niveles automáticos, ecualización, cuantización de paleta y tramado |
| Aceleración OpenCL | Desenfoque gaussiano OpenCL opcional en net8.0+, con retorno automático a CPU |

</details>

<details>
<summary><b>Primitivas de dibujo</b></summary>

Implementado hoy: limpieza y relleno del lienzo, líneas de Bresenham, rectángulos, formas con antialiasing, glifos de mapa de bits, transformaciones de glifos, captchas, degradados, relleno mínimo de trazados y distorsión de onda.

| Capacidad | Qué aporta |
| --- | --- |
| Formas básicas | Líneas, rectángulos, círculos, elipses y polígonos dibujados directamente sobre un fotograma |
| Antialiasing | Mezcla por cobertura para líneas y bordes de polígonos |
| Texto de mapa de bits | Fuente ASCII de mapa de bits 8x8 integrada con escalado (por ejemplo, salida 8x16) y colores de primer plano/fondo |
| Composición de imágenes | Volcado, dibujo escalado, mezcla alfa y sobrescritura opaca |
| Captchas | Código aleatorio con líneas y puntos de ruido, listo para páginas de inicio de sesión |
| Recorte y máscaras | Regiones de recorte rectangulares y máscaras de un solo canal |
| Degradados | Degradados lineales y radiales con múltiples paradas de color |

</details>

<details>
<summary><b>Motor de renderizado 2D</b></summary>

Un lienzo raster de CPU con estado sobre el modelo de píxeles: pinceles, pilas de transformación y recorte, trazados con grosor, sombreadores, modos de mezcla y composición de texto. Totalmente administrado y compatible con NativeAOT; sin capa de compatibilidad con SkiaSharp, backend GPU ni análisis SVG/PDF.

| Capacidad | Qué aporta |
| --- | --- |
| Lienzo de renderizado | `RenderCanvas` con Save/Restore, traslación/escala/rotación/inclinación/concatenación y recorte de rectángulo/trazado |
| Modelo de pincel | `RenderPaint` reúne color, opacidad, relleno/trazo, grosor, extremos, uniones, límite de miter, guiones, sombreador y modo de mezcla |
| Detalles del trazo | Grosor, extremos butt/round/square, uniones miter/round/bevel y guiones, más ayudas de rectángulo, elipse y línea |
| Sombreadores | Sólido, degradados lineal/radial/barrido (Clamp/Repeat/Mirror) y mosaico de imágenes |
| Modos de mezcla | 13 modos Porter-Duff, 11 separables y 4 no separables según la especificación W3C |
| Imágenes | Dibujo por matriz afín o rectángulo destino, muestreo vecino más cercano/bilineal |
| Texto | `RenderFont`/`RenderFontCollection` con reserva por punto de código, métricas de avance y kern, salto de línea y alineación, texto relleno o trazado |
| Animación | `GifRenderWriter` reutiliza el codificador GIF administrado para escribir fotogramas de animación |

</details>

<details>
<summary><b>Metadatos</b></summary>

| Capacidad | Qué aporta |
| --- | --- |
| EXIF | Lectura y escritura de etiquetas de cámara, hora, exposición y GPS |
| Perfiles ICC | Leer perfiles ICC sin procesar de PNG/JPEG/TIFF/WebP e incrustarlos al codificar PNG/JPEG/WebP; sin gestión de color |
| DPI y tamaño físico | Resolución horizontal y vertical (DPI), normalizada a pulgadas |
| Orientación | Lectura de la orientación EXIF y rotación automática de píxeles |
| Sincronización de animación | Retardos de fotograma y recuentos de bucle para GIF y WebP; los métodos de eliminación de GIF se aplican al decodificar |
| Bloques de texto | Leer PNG tEXt/zTXt/iTXt; escribir tEXt e iTXt (XMP); leer y escribir JPEG COM |

</details>

<details>
<summary><b>Adaptadores</b></summary>

| Capacidad | Qué aporta |
| --- | --- |
| System.Drawing | Puente de `Bitmap` a `ImageFrame` para código heredado solo de Windows |
| WinUI 3 | Puente de mapas de bits de UI mediante `SoftwareBitmap`; los puentes de WPF y Avalonia quedan fuera del alcance |
| HEIC, AVIF, JPEG 2000 | La codificación/decodificación HEIC es el códec HEVC intra del repositorio (8/10 bits, alfa, rejillas, miniaturas, ICC/EXIF/XMP, mapas de ganancia ISO); la decodificación AVIF es totalmente administrada para imágenes fijas intra AV1 con libheif del sistema como respaldo; la codificación AVIF usa libheif del sistema; JPEG 2000 se codifica/decodifica totalmente administrado en el paquete principal con OpenJPEG del sistema como respaldo; la decodificación JBIG2 está en el paquete principal |
| AVIF, JPEG XL | La decodificación AVIF es totalmente administrada para imágenes fijas intra AV1 con libheif/WIC del sistema como respaldo; la codificación AVIF usa libheif del sistema. La codificación/decodificación JPEG XL es totalmente administrada por defecto (modular sin pérdida de fotograma único), con VarDCT y animación recurriendo a libjxl del sistema; la codificación de animación no está implementada |
| SkiaSharp | Puentes de `SKBitmap` y `SKImage` para pilas Skia existentes |
| Códecs nativos | `NewLife.Imaging.Native` envuelve las bibliotecas del sistema libjpeg-turbo/libpng/libwebp/libwebpdemux/libtiff mediante `NativeCodecs.RegisterNative()`, incluida la decodificación WebP animada; no se incluyen binarios RID y se requiere instalación en el sistema |
| Códecs integrados | JPEG, PNG, GIF, BMP, TIFF, WebP, PSD/PSB, TGA, HDR, EXR, ICO, QOI, PNM, HEIC, JPEG 2000 y JPEG XL codifican/decodifican, y AVIF y JBIG2 decodifican en el paquete principal; sin dependencia de códecs nativos |
| VideoFrame | Adaptadores de fotogramas de vídeo implementados en el repositorio NewLife.Video |
| Office, Cube, Vision | Modelo de píxeles compartido por documentos, paneles de administración y canalizaciones de visión |

</details>

## Mapa del ecosistema

NewLife es un ecosistema por capas de proyectos de código abierto con versionado independiente. El mapa siguiente se comparte literalmente en todos los repositorios de NewLife; cada proyecto enlaza a su repositorio y a su paquete principal de NuGet.

| Proyecto | Qué hace | Descargas |
| --- | --- | --- |
| **Fundación** | | |
| [NewLife.Core](https://github.com/NewLifeX/X) | Registro de logs, configuración, caché, red, serialización, programación de tareas y seguimiento APM. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Core?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Core) |
| [NewLife.XCode](https://github.com/NewLifeX/NewLife.XCode) | Middleware de datos: tablas únicas a escala de decenas de miles de millones, particionado automático, separación lectura/escritura y más de 10 bases de datos. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.XCode?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.XCode) |
| [NewLife.Net](https://github.com/NewLifeX/NewLife.Net) | Biblioteca de red de alto rendimiento: 1,77 M pps / 14,5 Gbps en una máquina (TCP 1KB, 2026-10), 4 M conexiones TCP persistentes. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Net?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Net) |
| [NewLife.Remoting](https://github.com/NewLifeX/NewLife.Remoting) | Framework de comunicación por protocolo y RPC para aplicaciones cliente/servidor y dispositivos IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Remoting?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Remoting) |
| [NewLife.Agent](https://github.com/NewLifeX/NewLife.Agent) | Instala aplicaciones .NET como demonios del sistema operativo: servicios de Windows y systemd de Linux. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Agent?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Agent) |
| [NewLife.Templates](https://github.com/NewLifeX/NewLife.Zero) | Plantillas de proyecto `dotnet new` para consola, web, API, servicio, datos e IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Templates?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Templates) |
| **Datos y mensajería** | | |
| [NewLife.Redis](https://github.com/NewLifeX/NewLife.Redis) | Cliente Redis con latencia de microsegundos, millones de operaciones por segundo y colas de mensajes integradas. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Redis?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Redis) |
| [NewLife.RocketMQ](https://github.com/NewLifeX/NewLife.RocketMQ) | Cliente RocketMQ totalmente administrado para Apache RocketMQ y Alibaba Cloud Message Queue. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.RocketMQ?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.RocketMQ) |
| [NewLife.MQTT](https://github.com/NewLifeX/NewLife.MQTT) | Cliente y servidor MQTT, incluida la conectividad con Alibaba Cloud IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.MQTT?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.MQTT) |
| [NewLife.NovaDb](https://github.com/NewLifeX/NewLife.NovaDb) | Base de datos híbrida en C#: embebida o en red, relacional, series temporales, cola de mensajes y KV en una sola. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.NovaDb?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.NovaDb) |
| [NewLife.MySql](https://github.com/NewLifeX/NewLife.MySql) | Controlador y capa de ayuda de MySql construidos sobre la pila de datos de NewLife. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.MySql?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.MySql) |
| [NewLife.TDengine](https://github.com/NewLifeX/NewLife.TDengine) | Controlador ADO.NET de TDengine totalmente administrado, con transportes REST, WebSocket y RPC nativo, sin dependencias nativas. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.TDengine?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.TDengine) |
| [NewLife.Presto](https://github.com/NewLifeX/NewLife.Presto) | Controlador ADO.NET Presto/Trino en C# puro, sin dependencias de terceros e integración con XCode ORM. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Presto?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Presto) |
| **Web y distribuido** | | |
| [NewLife.Cube](https://github.com/NewLifeX/NewLife.Cube) | Framework rápido para plataformas de administración: permisos, SSO, servidor OAuth y andamiaje CRUD. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Cube?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Cube) |
| [NewLife.Cube.React](https://github.com/NewLifeX/NewLife.Cube.React) | Ejemplo desacoplado para Cube: backend WebAPI con Swagger y clientes React, Vue y Blazor. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Cube.React?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Cube.React) |
| [Stardust](https://github.com/NewLifeX/Stardust) | Plataforma distribuida de servicios: gestión de nodos, APM, centro de configuración, registro y centro de despliegues. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Stardust?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Stardust) |
| [AntJob](https://github.com/NewLifeX/AntJob) | Plataforma de tareas distribuidas y programación de datos en tiempo real con particionado, reintentos y relleno histórico. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.AntJob?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.AntJob) |
| **IA y visión** | | |
| [NewLife.AI](https://github.com/NewLifeX/NewLife.AI) | Cliente unificado para 46 proveedores de LLM más ChatAI, una aplicación web de chat lista para usar. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.AI?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.AI) |
| [NewLife.Imaging](https://github.com/NewLifeX/NewLife.Imaging) | Base de imágenes totalmente administrada: modelo de píxeles, contratos de códec, dibujo y metadatos sin dependencias nativas. | — |
| [NewLife.Vision](https://github.com/NewLifeX/NewLife.Vision) | Algoritmos de visión: OCR, códigos de barras, detección de objetos y reconocimiento facial sobre NewLife.Imaging. | — |
| [NewLife.ML](https://github.com/NewLifeX/NewLife.ML) | Aprendizaje automático tabular para .NET: convierte tablas de base de datos y hojas de Excel en modelos de predicción y clasificación desplegables. | — |
| **Industrial e IoT** | | |
| [NewLife.IoT](https://github.com/NewLifeX/NewLife.IoT) | Biblioteca estándar de IoT que define contratos de protocolo y abstracciones de dispositivos. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.IoT?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.IoT) |
| [NewLife.Modbus](https://github.com/NewLifeX/NewLife.Modbus) | Implementación de Modbus TCP/RTU/ASCII sobre NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Modbus?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Modbus) |
| [NewLife.Siemens](https://github.com/NewLifeX/NewLife.Siemens) | Protocolo para PLC Siemens sobre NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Siemens?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Siemens) |
| [NewLife.Omron](https://github.com/NewLifeX/NewLife.Omron) | Protocolo para PLC Omron sobre NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Omron?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Omron) |
| [NewLife.Melsec](https://github.com/NewLifeX/NewLife.Melsec) | Protocolo para PLC Mitsubishi Melsec sobre NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Melsec?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Melsec) |
| [NewLife.Schneider](https://github.com/NewLifeX/NewLife.Schneider) | Controlador de comunicación para PLC Schneider basado en Modbus TCP. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Schneider?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Schneider) |
| [NewLife.OPC](https://github.com/NewLifeX/NewLife.OPC) | Cliente OPC para el acceso a datos industriales. | — |
| [NewLife.BACnet](https://github.com/NewLifeX/NewLife.BACnet) | Pila de protocolo BACnet para la automatización de edificios. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.BACnet?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.BACnet) |
| [NewLife.LoRa](https://github.com/NewLifeX/NewLife.LoRa) | Protocolo LoRaWAN de bajo consumo para conectividad IoT de largo alcance. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.LoRa?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.LoRa) |
| [ZeroIoT](https://github.com/NewLifeX/ZeroIoT) | Plataforma IoT de código abierto y ligera con gestión de pasarelas y dispositivos. | — |
| **Telemática vehicular** | | |
| [NewLife.JT808](https://github.com/NewLifeX/NewLife.JT808) | Protocolo de posicionamiento vehicular JT/T 808: más de 70 cuerpos de mensaje, 2011/2013/2019. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT808?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT808) |
| [NewLife.JT809](https://github.com/NewLifeX/NewLife.JT809) | Protocolo plataforma a plataforma JT/T 809 para autoridades de transporte. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT809?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT809) |
| [NewLife.JT1078](https://github.com/NewLifeX/NewLife.JT1078) | Vídeo a bordo JT/T 1078: análisis RTP, remultiplexado FLV/fMP4 y transmisión en directo. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT1078?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT1078) |
| **Componentes de dominio** | | |
| [NewLife.Office](https://github.com/NewLifeX/NewLife.Office) | Un solo paquete para Excel, Word, PPT, PDF y más de 15 formatos de documento. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Office?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Office) |
| [NewLife.Audio](https://github.com/NewLifeX/NewLife.Audio) | Audio multiplataforma: códecs, E/S de dispositivos, DSP, contenedores y streaming. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Audio?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Audio) |
| [NewLife.Video](https://github.com/NewLifeX/NewLife.Video) | Códecs de vídeo, formatos de contenedor, procesamiento de fotogramas y streaming. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Video?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Video) |
| [NewLife.Map](https://github.com/NewLifeX/NewLife.Map) | Interfaz unificada sobre Baidu, AMap, Tencent y Tianditu con geocodificación y conversión de coordenadas. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Map?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Map) |
| [NewLife.IP](https://github.com/NewLifeX/NewLife.IP) | Geolocalización IPv4 con una base de datos offline mapeada en memoria y una API en línea de respaldo. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.IP?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.IP) |
| [NewLife.Holiday](https://github.com/NewLifeX/NewLife.Holiday) | Biblioteca de identificación de festivos chinos y días de ajuste laboral, con datos anuales integrados y soporte de fiestas lunares, totalmente sin conexión. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Holiday?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Holiday) |
| **Herramientas y productos** | | |
| [CrazyCoder](https://github.com/NewLifeX/XCoder) | Caja de herramientas del desarrollador: red, puerto serie, criptografía, expresiones regulares, Modbus y MQTT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.XCoder?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.XCoder) |
| [NewLife.UnitTest](https://github.com/NewLifeX/NewLife.UnitTest) | Extensiones para pruebas unitarias: clases base, pruebas basadas en datos y ayuda para inyección de dependencias. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.UnitTest?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.UnitTest) |
| [GitCandy](https://github.com/NewLifeX/GitCandy) | Sistema de gestión de código fuente Git autoalojado. | — |
| [LuckyClover](https://github.com/NewLifeX/LuckyClover) | Instala automáticamente el runtime de .NET correspondiente cuando se ejecuta desde un host más antiguo. | — |

> Las insignias muestran el paquete principal de cada proyecto; los paquetes de temas, extensiones y satélites figuran en sus páginas de NuGet. Los más de 30 paquetes no listados aquí (FTP, extensiones de Office, controladores de protocolo, etc.) están disponibles en la [organización NewLifeX](https://github.com/NewLifeX) y en [newlifex.com](https://newlifex.com).

## Documentación

| Documento | Descripción |
| --- | --- |
| [Requisitos](Doc/需求文档.md) | Visión, objetivos principales y desglose de módulos |
| [Lista de funciones](Doc/模块清单.md) | Estado de implementación, pruebas y documentación |
| [Matriz de soporte de formatos](Doc/格式支持矩阵.md) | Codificación/decodificación por formato, rutas administradas/sistema, nvJPEG opcional y requisitos de plataforma |
| [Arquitectura](Doc/架构设计.md) | Estructura, límites y decisiones clave de diseño |
| [Pruebas de compatibilidad](Doc/功能与兼容性测试.md) | Matriz de siete máquinas, certificación, comparación con competidores y sondeo de aceleración opcional |
| [Rendimiento](Doc/性能测试.md) | Método de referencia y registro de optimización por ronda |
| [Análisis competitivo](Doc/竞品分析.md) | Comparación con las principales bibliotecas de imágenes .NET |
| [Guía de escenarios](Doc/常用场景指南.md) | Recetas ejecutables para redimensionar, convertir, comprimir, miniaturas, metadatos y texto |
| [Registro de cambios](Doc/ChangeLog.md) | Historial de versiones |
| [Tutorial de graficos e interfaz](https://github.com/NewLifeX/NewLife.UI/blob/master/Doc/图形与UI教程.md) | Canalizacion grafica en diez etapas y como el nucleo de imagen alimenta el marco de interfaz |
| [Ejemplos](Samples/ImagingDemo) | Ejemplo de consola ejecutable |

## Contribuir

Las incidencias y las solicitudes de incorporación son bienvenidas. Ejecute las mismas comprobaciones que CI antes de enviar:

```bash
dotnet build -c Release
dotnet test -c Release
pwsh -File Tools/Scripts/check-readmes.ps1
```

## Licencia

[Licencia MIT](LICENSE)
