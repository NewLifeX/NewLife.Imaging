# NewLife.Imaging - Imaging- und 2D-Rendering-Bibliothek in reinem Managed Code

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
🌐 [English](README.md) | [简体中文](README.zh-CN.md) | [繁體中文](README.zh-TW.md) | [Español](README.es.md) | [日本語](README.ja.md) | [Français](README.fr.md) | [Português](README.pt.md) | [Русский](README.ru.md) | [한국어](README.ko.md) | [العربية](README.ar.md)
<!-- lang:end -->

> Diese Übersetzung kann hinter der [englischen Version](README.md) zurückliegen.

Eine reine Managed-.NET-Bibliothek für Bildverarbeitung und 2D-Rendering: JPEG-, PNG-, GIF-, BMP-, ICO-, QOI-, PNM-, TGA-, HDR-, EXR- und PSD-Codecs, Pixelverarbeitung, Zeichenprimitive, zustandsbehaftetes 2D-Rendering und minimale Vektorfüllung, Metadaten, standardmäßig ohne native Abhängigkeiten. Der Rendering-Stack (Rasterizer, Zeichenprimitive, Textlayout, Komposition und Dirty Regions) wird als wiederverwendbarer Kernel bereitgestellt; das UI-Framework, das darauf einen Elementbaum, Layout und Steuerelemente aufbaut, lebt im separaten Repository [NewLife.UI](https://github.com/NewLifeX/NewLife.UI).

Quelle: https://github.com/NewLifeX/NewLife.Imaging  
NuGet: `NewLife.Imaging`

## Schnellstart

```bash
dotnet add package NewLife.Imaging
```

```csharp
using NewLife.Imaging;

var frame = ImageFrame.Create(640, 480, PixelFormat.Rgb24);
var row = frame.GetRowSpan(0);
row[0] = 255;
Console.WriteLine(ImageInfo.From(frame));

// JPEG, PNG, GIF, BMP, TIFF, WebP, ICO, QOI oder PNM dekodieren
var photo = NewLife.Imaging.Codecs.ImageCodecs.Decode(File.ReadAllBytes("photo.jpg"));

// Captcha für eine Anmeldeseite erzeugen
var captcha = NewLife.Imaging.Drawing.CaptchaGenerator.Generate();
File.WriteAllBytes("captcha.png", captcha.ToPng());

// Zustandsbehaftete 2D-Renderfläche für Formen, Verläufe, Bilder und Text – ohne native Abhängigkeiten
var canvas = new NewLife.Imaging.Rendering.RenderCanvas(photo);
canvas.FillRect(16, 16, 220, 96, new NewLife.Imaging.Rendering.RenderPaint { Color = ImageColor.FromArgb(160, 0, 0, 0) });
```

Ziele: `net45`, `netstandard2.0`, `netstandard2.1`, `net8.0`, `net8.0-windows10.0.19041.0`.

## Funktionen

Die Bibliothek enthält das Pixelmodell, den Codec-Vertrag, die Pixelverarbeitung, Zeichenprimitive, eine zustandsbehaftete 2D-Rendering-Engine und reine Managed-Codecs. JPEG, PNG, GIF, BMP, ICO, QOI, PNM und TIFF (Baseline, Deflate/LZW/PackBits, 8/16/32-Bit-Float, CMYK) kodieren und dekodieren im Hauptpaket; WebP bietet verlustfreies VP8L-Kodieren/-Dekodieren, verlustbehaftetes VP8-Keyframe-Kodieren/-Dekodieren mit Alpha sowie VP8/VP8L-Animation; JPEG unterstützt CMYK-Kodieren/-Dekodieren. GIF, ICO, TIFF, WebP und APNG unterstützen mehrere Frames zum Lesen und Schreiben. Metadaten umfassen rohe EXIF/XMP/IPTC/ICC-Blöcke, EXIF/IPTC/XMP-Tag-Modelle, Ausrichtung, DPI, PNG-Textblöcke und JPEG-Kommentare. Optionale OpenCL- und nvJPEG-Beschleunigung wird zur Laufzeit erkannt und fällt auf die Managed-Pfade zurück. TGA- und Radiance-HDR-Codecs, OpenEXR-Decodierung sowie flaches PSD/PSB-Lesen/-Schreiben sind ebenfalls im Hauptpaket enthalten. HEIC-Kodieren/-Dekodieren ist ein reiner Managed-HEVC-Intra-Codec im Repository (Main/Main 10, 4:2:0 und Monochrom, Grids, Alpha, Deblocking, SAO, WPP) ohne Drittanbieter-Codec-Paket; JBIG2-Decodierung ist als eigenständige Implementierung im Hauptpaket enthalten; JPEG 2000 kodiert/dekodiert rein verwaltet im Hauptpaket (JP2/J2K, 5/3 verlustfrei und 9/7 verlustbehaftet, 8/16-Bit); JPEG-XL-Kodierung und modulare verlustfreie Dekodierung sind rein verwaltet im Hauptpaket (Einzelframe, Graustufen/RGB/Alpha, 8/16-Bit, LZ77, gewichteter Prädiktor, Palette, RCT, Squeeze, Mehrgruppen, pixelgenau gegen libjxl verifiziert), VarDCT und Animation fallen auf System-libjxl zurück; AVIF-Decodierung ist rein verwaltet für AV1-Intra-Standbilder mit Systembibliotheken (WIC/ImageIO/libheif) als Rückfall, AVIF-Kodierung nutzt System-libheif, reine Managed-AVIF-Kodierung ist aufgeschoben. PNG unterstützt außerdem echtes zeilenweises Streaming-Kodieren über `IImageStreamingEncoder`.

## Leistung

Der Benchmark vergleicht `NewLife` auf dem Standardpfad mit den Wettbewerbern. Auf einem i9-10900K benötigt der 256²-Fotokorpus 0,66 ms für die PNG-Dekodierung und 1,21 ms für die JPEG-Dekodierung; PNG- und JPEG-Kodierung dauern 2,55 ms bzw. 0,96 ms. Optionale Beschleunigungspfade werden separat validiert und sind nicht Teil des Standardvergleichs. Vollständige Tabellen in [Leistungstests](Doc/性能测试.md) und [Wettbewerbsanalyse](Doc/竞品分析.md).

<details>
<summary><b>Bildcodecs</b></summary>

| Funktion | Nutzen |
| --- | --- |
| Bildrahmenmodell | Ein flacher Puffer, ein Pixelformat und eine Stride-Konvention für alle NewLife-Bibliotheken |
| Pixelformate | 8-Bit Gray/RGB/BGR/RGBA/BGRA, 16-Bit Gray/RGB/RGBA, Float Gray/RGB/RGBA und CMYK32 mit explizitem Byte-Layout |
| Codec-Vertrag | `IImageDecoder` / `IImageEncoder` und eine threadsichere `ImageCodecs`-Registrierung für Erweiterungs- und Magic-Byte-Suche |
| JPEG, PNG, GIF, BMP, ICO, QOI, PNM | Reine Managed-Kodierung und -Dekodierung |
| WebP, TIFF | Reine Managed-Kodierung/-Dekodierung: VP8L verlustfrei, VP8 verlustbehaftetes Keyframe-Kodieren/-Dekodieren mit Alpha, Animation; TIFF mit Deflate/LZW/PackBits, 8/16/32-Bit und mehreren Frames |
| PSD/PSB | Reines verwaltetes flaches Kodieren/Dekodieren: 8-Bit-RGB-/Graustufen-/CMYK-/Indiziert-Bilder (unkomprimiert oder RLE) lesen, flaches RGB-/Graustufen-PSD schreiben; Ebenen und Masken werden nicht geparst |
| TGA, HDR, EXR | TGA- und Radiance-HDR-Kodieren/-Dekodieren; OpenEXR-Scanline-Dekodierung (Half-/Float-Kanäle, NONE/RLE/ZIP) |
| Optionales nvJPEG | nvJPEG-Dekodierung bei CUDA 12.x; sonst Rückfall auf den Managed-Decoder |
| Formaterkennung | Magic-Byte-Erkennung über `FindByData` für alle unterstützten Formate |

</details>

<details>
<summary><b>Bildverarbeitung</b></summary>

Heute implementiert: Pixelformatkonvertierung; Größenänderung mit Nächster-Nachbar, bilinear, bikubisch und Flächenmittelung; Zuschneiden und Leinwanderweiterung; rechtwinklige und beliebige Drehung; Spiegeln; Helligkeit, Kontrast, Gamma, Sättigung und Kanäle; Graustufen und Otsu-Binarisierung; Faltung (Weichzeichnen, Gauß, Schärfen, Sobel); Vormultiplizieren und Porter-Duff-Komposition; Histogramm, Auto-Tonwerte und Equalizer; Palettenquantisierung mit Dithering; optionales OpenCL-Gauß-Weichzeichnen.

| Funktion | Nutzen |
| --- | --- |
| Pixelformatkonvertierung | Wechsel zwischen RGB, BGR, RGBA, BGRA und Graustufen, ohne das Modell zu verlassen |
| Größenänderung und Zuschneiden | Nächster Nachbar, bilinear, bikubisch und Flächenmittelung; Rechteckzuschnitt und Leinwanderweiterung |
| Drehen und Spiegeln | Verlustfreie rechtwinklige Pfade plus Drehung um beliebige Winkel |
| Farbanpassung | Helligkeit, Kontrast, Sättigung und Gamma pro Kanal |
| Graustufen und Schwellenwert | Gewichtete Graustufen, fester Schwellenwert und Otsu-Binarisierung |
| Faltung | Mittelwert- und Gauß-Weichzeichnung, Schärfen und Sobel-Kantenerkennung |
| Alpha-Komposition | Vormultiplizieren, Rückmultiplizieren und gängige Porter-Duff-Modi |
| Histogramm und Quantisierung | Automatische Tonwerte, Equalizer, Palettenquantisierung und Dithering |
| OpenCL-Beschleunigung | Optionales OpenCL-Gauß-Weichzeichnen ab net8.0 mit automatischem CPU-Rückfall |

</details>

<details>
<summary><b>Zeichenprimitive</b></summary>

Heute implementiert: Leinwand leeren und füllen, Bresenham-Linien, Rechtecke, kantengeglättete Formen, Bitmap-Glyphen, Glyphentransformationen, Captcha-Bilder, Verläufe, minimale Pfadfüllung und Wellenverzerrung.

| Funktion | Nutzen |
| --- | --- |
| Grundformen | Linien, Rechtecke, Kreise, Ellipsen und Polygone direkt auf einem Rahmen |
| Kantenglättung | Abdeckungsbasierte Mischung für Linien und Polygonkanten |
| Bitmaptext | Integrierte 8x8-ASCII-Bitmap-Schrift mit Skalierung (z. B. 8x16-Ausgabe) und Vorder-/Hintergrundfarben |
| Bildkomposition | Blitting, skaliertes Zeichnen, Alpha-Mischung und deckendes Überschreiben |
| Captcha-Bilder | Zufälliger Code mit Störlinien und -punkten, bereit für Anmeldeseiten |
| Clipping und Masken | Rechteckige Clip-Bereiche und Einkanalmasken |
| Verläufe | Lineare und radiale Verläufe mit mehreren Farbstopps |

</details>

<details>
<summary><b>2D-Rendering-Engine</b></summary>

Eine zustandsbehaftete CPU-Rasterfläche auf dem Pixelmodell: Paint-Objekte, Stapel für Transformation und Clipping, konturierte Pfade, Shader, Mischmodi und Textlayout. Rein verwaltet und NativeAOT-freundlich; keine SkiaSharp-Kompatibilitätsschicht, kein GPU-Backend, kein SVG/PDF-Parsing.

| Funktion | Nutzen |
| --- | --- |
| Renderfläche | `RenderCanvas` mit Save/Restore, Verschieben/Skalieren/Drehen/Scherung/Matrixverkettung und Rechteck-/Pfad-Clipping |
| Paint-Modell | `RenderPaint` vereint Farbe, Deckkraft, Füllung/Kontur, Linienbreite, Linienenden, Ecken, Miter-Limit, Strichelung, Shader und Mischmodus |
| Konturdetails | Linienbreite, butt/round/square-Enden, Miter/Round/Bevel-Ecken und Strichmuster, dazu Rechteck-, Ellipsen- und Linienhelfer |
| Shader | Einfarbig, lineare/radiale/Sweep-Verläufe (Clamp/Repeat/Mirror) und Bildkachelung |
| Mischmodi | 13 Porter-Duff-, 11 separierbare und 4 nicht separierbare Modi nach W3C-Compositing |
| Bilder | Affine oder Zielrechteck-Zeichnung mit Nearest-/Bilinear-Sampling |
| Text | `RenderFont`/`RenderFontCollection` mit Codepoint-Fallback, Vorschub- und Kern-Metriken, Umbruch/Ausrichtung, Füll- oder Konturtext |
| Animation | `GifRenderWriter` nutzt den verwalteten GIF-Encoder für Einzelbildanimationen |

</details>

<details>
<summary><b>Metadaten</b></summary>

| Funktion | Nutzen |
| --- | --- |
| EXIF | Kamera-, Zeit-, Belichtungs- und GPS-Tags lesen und schreiben |
| ICC-Profile | Rohe ICC-Profile aus PNG/JPEG/TIFF/WebP lesen und beim Kodieren in PNG/JPEG/WebP einbetten; kein Farbmanagement |
| DPI und physische Größe | Horizontale und vertikale Auflösung (DPI), auf Zoll normalisiert |
| Ausrichtung | EXIF-Ausrichtung lesen und Pixel automatisch drehen |
| Animationszeit | Frame-Verzögerungen und Schleifenanzahl für GIF und WebP; GIF-Entsorgungsmethoden werden beim Dekodieren angewendet |
| Textblöcke | PNG tEXt/zTXt/iTXt lesen; tEXt und iTXt (XMP) schreiben; JPEG COM lesen und schreiben |

</details>

<details>
<summary><b>Adapter</b></summary>

| Funktion | Nutzen |
| --- | --- |
| System.Drawing | Brücke von `Bitmap` zu `ImageFrame` für Windows-only-Altcode |
| WinUI 3 | UI-Bitmap-Brücke über `SoftwareBitmap`; WPF- und Avalonia-Brücken liegen außerhalb des Umfangs |
| HEIC, AVIF, JPEG 2000 | HEIC-Kodieren/-Dekodieren ist der HEVC-Intra-Codec im Repository (8/10-Bit, Alpha, Grids, Miniaturansichten, ICC/EXIF/XMP, ISO-Gain-Maps); AVIF-Decodierung ist rein verwaltet für AV1-Intra-Standbilder mit System-libheif als Rückfall; AVIF-Kodierung nutzt System-libheif; JPEG 2000 kodiert/dekodiert rein verwaltet im Hauptpaket mit System-OpenJPEG als Rückfall; JBIG2-Decodierung ist im Hauptpaket enthalten |
| AVIF, JPEG XL | AVIF-Decodierung ist rein verwaltet für AV1-Intra-Standbilder mit System-libheif/WIC als Rückfall; AVIF-Kodierung nutzt System-libheif. JPEG-XL-Kodieren/-Dekodieren ist standardmäßig rein verwaltet (modulares Einzelframe-Verlustfrei), VarDCT und Animation fallen auf System-libjxl zurück; Animationskodierung ist nicht implementiert |
| SkiaSharp | Brücken für `SKBitmap` und `SKImage` für bestehende Skia-Stacks |
| Native Codecs | `NewLife.Imaging.Native` umschließt System-libjpeg-turbo/libpng/libwebp/libwebpdemux/libtiff über `NativeCodecs.RegisterNative()`, inklusive Animations-WebP-Decodierung; native Binärdateien werden nicht mitgeliefert und müssen im System installiert sein |
| Integrierte Codecs | JPEG, PNG, GIF, BMP, TIFF, WebP, PSD/PSB, TGA, HDR, EXR, ICO, QOI, PNM, HEIC, JPEG 2000 und JPEG XL kodieren/dekodieren sowie AVIF und JBIG2 dekodieren im Hauptpaket; keine native Codec-Abhängigkeit |
| VideoFrame | Video-Frame-Adapter im Repository NewLife.Video |
| Office, Cube, Vision | Gemeinsames Pixelmodell für Dokumente, Admin-Oberflächen und Vision-Pipelines |

</details>

## Ökosystem-Karte

NewLife ist ein geschichtetes Ökosystem unabhängig versionierter Open-Source-Projekte. Die folgende Karte wird wortgleich in allen NewLife-Repositories verwendet; jedes Projekt verlinkt auf sein Repository und sein primäres NuGet-Paket.

| Projekt | Funktion | Downloads |
| --- | --- | --- |
| **Grundlage** | | |
| [NewLife.Core](https://github.com/NewLifeX/X) | Protokollierung, Konfiguration, Caching, Netzwerk, Serialisierung, Zeitplanung und APM-Tracing. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Core?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Core) |
| [NewLife.XCode](https://github.com/NewLifeX/NewLife.XCode) | Daten-Middleware: einzelne Tabellen in der Größenordnung von zig Milliarden Zeilen, automatisches Sharding, Lese-/Schreibtrennung, über 10 Datenbanken. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.XCode?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.XCode) |
| [NewLife.Net](https://github.com/NewLifeX/NewLife.Net) | Hochperformante Netzwerkbibliothek: 1,77 Mio. pps / 14,5 Gbps auf einer Maschine (TCP 1KB, 2026-10), 4 Mio. langlebige TCP-Verbindungen. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Net?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Net) |
| [NewLife.Remoting](https://github.com/NewLifeX/NewLife.Remoting) | Protokollkommunikation und RPC-Framework für Client/Server-Anwendungen und IoT-Geräte. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Remoting?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Remoting) |
| [NewLife.Agent](https://github.com/NewLifeX/NewLife.Agent) | Installiert .NET-Anwendungen als Betriebssystem-Dienste: Windows-Dienste und Linux-systemd. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Agent?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Agent) |
| [NewLife.Templates](https://github.com/NewLifeX/NewLife.Zero) | `dotnet new`-Projektvorlagen für Konsole, Web, API, Dienst, Daten und IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Templates?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Templates) |
| **Daten & Messaging** | | |
| [NewLife.Redis](https://github.com/NewLifeX/NewLife.Redis) | Redis-Client mit Mikrosekunden-Latenz, Millionen Operationen pro Sekunde und integrierten Nachrichtenwarteschlangen. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Redis?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Redis) |
| [NewLife.RocketMQ](https://github.com/NewLifeX/NewLife.RocketMQ) | Vollständig verwalteter RocketMQ-Client für Apache RocketMQ und Alibaba Cloud Message Queue. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.RocketMQ?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.RocketMQ) |
| [NewLife.MQTT](https://github.com/NewLifeX/NewLife.MQTT) | MQTT-Client und -Server, einschließlich Alibaba Cloud IoT-Anbindung. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.MQTT?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.MQTT) |
| [NewLife.NovaDb](https://github.com/NewLifeX/NewLife.NovaDb) | Hybriddatenbank in C#: eingebettet oder im Netzwerk, relational, Zeitreihen, Nachrichtenwarteschlange und KV in einem. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.NovaDb?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.NovaDb) |
| [NewLife.MySql](https://github.com/NewLifeX/NewLife.MySql) | MySql-Treiber und Hilfsschicht auf Basis des NewLife-Datenstacks. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.MySql?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.MySql) |
| [NewLife.TDengine](https://github.com/NewLifeX/NewLife.TDengine) | Vollständig verwalteter TDengine-ADO.NET-Treiber mit REST-, WebSocket- und nativem RPC-Transport, ohne native Abhängigkeiten. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.TDengine?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.TDengine) |
| [NewLife.Presto](https://github.com/NewLifeX/NewLife.Presto) | Reiner C#-ADO.NET-Treiber für Presto/Trino ohne Drittanbieter-Abhängigkeiten, mit XCode-ORM-Integration. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Presto?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Presto) |
| **Web & verteilt** | | |
| [NewLife.Cube](https://github.com/NewLifeX/NewLife.Cube) | Schnelles Framework für Administrationsplattformen: Berechtigungen, SSO, OAuth-Server und CRUD-Gerüst. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Cube?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Cube) |
| [NewLife.Cube.React](https://github.com/NewLifeX/NewLife.Cube.React) | Entkoppeltes Frontend-Beispiel für Cube: WebAPI-Backend mit Swagger sowie React-, Vue- und Blazor-Clients. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Cube.React?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Cube.React) |
| [Stardust](https://github.com/NewLifeX/Stardust) | Verteilte Dienstplattform: Knotenverwaltung, APM, Konfigurationszentrum, Registry und Release-Center. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Stardust?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Stardust) |
| [AntJob](https://github.com/NewLifeX/AntJob) | Plattform für verteilte Aufgaben und Echtzeit-Datenplanung mit Sharding, Wiederholungen und Backfill. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.AntJob?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.AntJob) |
| **KI & Vision** | | |
| [NewLife.AI](https://github.com/NewLifeX/NewLife.AI) | Einheitlicher Client für 46 LLM-Anbieter plus ChatAI, eine sofort einsatzbereite Web-Chat-Anwendung. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.AI?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.AI) |
| [NewLife.Imaging](https://github.com/NewLifeX/NewLife.Imaging) | Vollständig verwaltete Imaging-Basis: Pixelmodell, Codec-Verträge, Zeichnen und Metadaten ohne native Abhängigkeiten. | — |
| [NewLife.Vision](https://github.com/NewLifeX/NewLife.Vision) | Vision-Algorithmen: OCR, Barcodes, Objekterkennung und Gesichtserkennung auf Basis von NewLife.Imaging. | — |
| [NewLife.ML](https://github.com/NewLifeX/NewLife.ML) | Tabellarisches Machine Learning für .NET: Datenbanktabellen und Excel-Blätter werden zu einsatzfähigen Prognose- und Klassifikationsmodellen. | — |
| **Industrie & IoT** | | |
| [NewLife.IoT](https://github.com/NewLifeX/NewLife.IoT) | IoT-Standardbibliothek mit Protokollverträgen und Geräteabstraktionen. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.IoT?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.IoT) |
| [NewLife.Modbus](https://github.com/NewLifeX/NewLife.Modbus) | Modbus-TCP/RTU/ASCII-Implementierung auf Basis von NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Modbus?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Modbus) |
| [NewLife.Siemens](https://github.com/NewLifeX/NewLife.Siemens) | Siemens-SPS-Protokoll auf Basis von NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Siemens?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Siemens) |
| [NewLife.Omron](https://github.com/NewLifeX/NewLife.Omron) | Omron-SPS-Protokoll auf Basis von NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Omron?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Omron) |
| [NewLife.Melsec](https://github.com/NewLifeX/NewLife.Melsec) | Mitsubishi-Melsec-SPS-Protokoll auf Basis von NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Melsec?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Melsec) |
| [NewLife.Schneider](https://github.com/NewLifeX/NewLife.Schneider) | Kommunikationstreiber für Schneider-SPS auf Basis von Modbus TCP. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Schneider?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Schneider) |
| [NewLife.OPC](https://github.com/NewLifeX/NewLife.OPC) | OPC-Client für industriellen Datenzugriff. | — |
| [NewLife.BACnet](https://github.com/NewLifeX/NewLife.BACnet) | BACnet-Protokollstack für die Gebäudeautomation. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.BACnet?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.BACnet) |
| [NewLife.LoRa](https://github.com/NewLifeX/NewLife.LoRa) | LoRaWAN-Protokoll mit sehr niedrigem Energiebedarf für IoT-Fernverbindungen. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.LoRa?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.LoRa) |
| [ZeroIoT](https://github.com/NewLifeX/ZeroIoT) | Leichtgewichtige Open-Source-IoT-Plattform mit Gateway- und Geräteverwaltung. | — |
| **Fahrzeugtelematik** | | |
| [NewLife.JT808](https://github.com/NewLifeX/NewLife.JT808) | JT/T-808-Fahrzeugortungsprotokoll: über 70 Nachrichtenkörper, 2011/2013/2019. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT808?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT808) |
| [NewLife.JT809](https://github.com/NewLifeX/NewLife.JT809) | JT/T-809-Plattform-zu-Plattform-Protokoll für Verkehrsbehörden. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT809?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT809) |
| [NewLife.JT1078](https://github.com/NewLifeX/NewLife.JT1078) | JT/T-1078-Fahrzeugvideo: RTP-Parsing, FLV/fMP4-Remuxing und Live-Streaming. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT1078?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT1078) |
| **Domänenkomponenten** | | |
| [NewLife.Office](https://github.com/NewLifeX/NewLife.Office) | Ein Paket für Excel, Word, PPT, PDF und über 15 Dokumentformate. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Office?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Office) |
| [NewLife.Audio](https://github.com/NewLifeX/NewLife.Audio) | Plattformübergreifendes Audio: Codecs, Geräte-I/O, DSP, Container und Streaming. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Audio?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Audio) |
| [NewLife.Video](https://github.com/NewLifeX/NewLife.Video) | Videocodecs, Containerformate, Frame-Verarbeitung und Streaming. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Video?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Video) |
| [NewLife.Map](https://github.com/NewLifeX/NewLife.Map) | Einheitliche Schnittstelle für Baidu, AMap, Tencent und Tianditu mit Geokodierung und Koordinatenumrechnung. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Map?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Map) |
| [NewLife.IP](https://github.com/NewLifeX/NewLife.IP) | IPv4-Geolokalisierung mit einer offline speichergemappten Datenbank und einer Online-API als Fallback. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.IP?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.IP) |
| [NewLife.Holiday](https://github.com/NewLifeX/NewLife.Holiday) | Bibliothek zur Erkennung chinesischer Feiertage und Ausgleichstage mit integrierten Jahresdaten und Unterstützung für Mondfesttage, vollständig offline. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Holiday?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Holiday) |
| **Werkzeuge & Produkte** | | |
| [CrazyCoder](https://github.com/NewLifeX/XCoder) | Entwickler-Toolbox: Netzwerk, serielle Schnittstelle, Krypto, Regex, Modbus und MQTT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.XCoder?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.XCoder) |
| [NewLife.UnitTest](https://github.com/NewLifeX/NewLife.UnitTest) | Erweiterungen für Unit-Tests: Testbasisklassen, datengesteuerte Tests und Hilfen für Dependency Injection. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.UnitTest?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.UnitTest) |
| [GitCandy](https://github.com/NewLifeX/GitCandy) | Selbst gehostetes Git-Quellcode-Verwaltungssystem. | — |
| [LuckyClover](https://github.com/NewLifeX/LuckyClover) | Installiert automatisch die passende .NET-Laufzeit, wenn es von einem älteren Host gestartet wird. | — |

> Die Badges zeigen das primäre Paket jedes Projekts; Theme-, Erweiterungs- und Satellitenpakete sind auf den jeweiligen NuGet-Seiten aufgeführt. Die hier nicht aufgeführten über 30 Pakete (FTP, Office-Erweiterungen, Protokolltreiber und mehr) sind in der [NewLifeX-Organisation](https://github.com/NewLifeX) und auf [newlifex.com](https://newlifex.com) verfügbar.

## Dokumentation

| Dokument | Beschreibung |
| --- | --- |
| [Anforderungen](Doc/需求文档.md) | Vision, Kernziele und Modulaufteilung |
| [Funktionsliste](Doc/模块清单.md) | Status von Implementierung, Tests und Dokumentation |
| [Formatunterstützungsmatrix](Doc/格式支持矩阵.md) | Kodierung/Dekodierung pro Format, verwaltete/System-Pfade, optionales nvJPEG und Plattformvoraussetzungen |
| [Architektur](Doc/架构设计.md) | Struktur, Grenzen und zentrale Designentscheidungen |
| [Kompatibilitätstests](Doc/功能与兼容性测试.md) | Sieben-Maschinen-Matrix, Zertifizierung, Wettbewerbsvergleich und optionale Beschleunigungsprüfung |
| [Leistung](Doc/性能测试.md) | Benchmark-Methode und Optimierungsprotokoll je Runde |
| [Wettbewerbsanalyse](Doc/竞品分析.md) | Vergleich mit gängigen .NET-Bildbibliotheken |
| [Szenarioleitfaden](Doc/常用场景指南.md) | Ausführbare Rezepte für Skalieren, Konvertieren, Komprimieren, Miniaturen, Metadaten und Text |
| [Änderungsprotokoll](Doc/ChangeLog.md) | Versionshistorie |
| [Grafik- und UI-Tutorial](https://github.com/NewLifeX/NewLife.UI/blob/master/Doc/图形与UI教程.md) | Zehnstufige Grafikpipeline und wie der Bildkern das UI-Framework versorgt |
| [Beispiele](Samples/ImagingDemo) | Ausführbares Konsolenbeispiel |

## Mitwirken

Issues und Pull Requests sind willkommen. Führen Sie vor dem Einreichen dieselben Prüfungen wie die CI aus:

```bash
dotnet build -c Release
dotnet test -c Release
pwsh -File Tools/Scripts/check-readmes.ps1
```

## Lizenz

[MIT-Lizenz](LICENSE)
