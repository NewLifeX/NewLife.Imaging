<!-- generated from README.md by sync-readme-package.ps1; do not edit -->

# NewLife.Imaging - Pure Managed Imaging and 2D Rendering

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
🌐 [简体中文](https://github.com/NewLifeX/NewLife.Imaging/blob/master/README.zh-CN.md) | [繁體中文](https://github.com/NewLifeX/NewLife.Imaging/blob/master/README.zh-TW.md) | [Español](https://github.com/NewLifeX/NewLife.Imaging/blob/master/README.es.md) | [Deutsch](https://github.com/NewLifeX/NewLife.Imaging/blob/master/README.de.md) | [日本語](https://github.com/NewLifeX/NewLife.Imaging/blob/master/README.ja.md) | [Français](https://github.com/NewLifeX/NewLife.Imaging/blob/master/README.fr.md) | [Português](https://github.com/NewLifeX/NewLife.Imaging/blob/master/README.pt.md) | [Русский](https://github.com/NewLifeX/NewLife.Imaging/blob/master/README.ru.md) | [한국어](https://github.com/NewLifeX/NewLife.Imaging/blob/master/README.ko.md) | [العربية](https://github.com/NewLifeX/NewLife.Imaging/blob/master/README.ar.md)
<!-- lang:end -->

> English | **[简体中文](https://github.com/NewLifeX/NewLife.Imaging/blob/master/README.zh-CN.md)**

A pure managed .NET imaging and 2D rendering library: JPEG, PNG, GIF, BMP, TIFF, WebP, ICO, QOI, PNM, TGA, HDR, EXR and PSD codecs, pixel processing, raster drawing, stateful 2D rendering and minimal vector fill, plus metadata, with zero native dependencies by default. The rendering stack (rasterizer, drawing primitives, text layout, composition and dirty regions) is exposed as a reusable kernel; the UI framework that builds an element tree, layout and controls on top of it lives in the separate [NewLife.UI](https://github.com/NewLifeX/NewLife.UI) repository.

Source: https://github.com/NewLifeX/NewLife.Imaging  
NuGet: `NewLife.Imaging`

## Quick Start

```bash
dotnet add package NewLife.Imaging
```

```csharp
using NewLife.Imaging;

var frame = ImageFrame.Create(640, 480, PixelFormat.Rgb24);
var row = frame.GetRowSpan(0);
row[0] = 255;
Console.WriteLine(ImageInfo.From(frame));

// Decode a JPEG, PNG, GIF, BMP, TIFF, WebP, ICO, QOI or PNM file
var photo = NewLife.Imaging.Codecs.ImageCodecs.Decode(File.ReadAllBytes("photo.jpg"));

// Generate a captcha for a login page
var captcha = NewLife.Imaging.Drawing.CaptchaGenerator.Generate();
File.WriteAllBytes("captcha.png", captcha.ToPng());

// Draw a stateful 2D scene (shapes, gradients, images, text) without native dependencies
var canvas = new NewLife.Imaging.Rendering.RenderCanvas(photo);
canvas.FillRect(16, 16, 220, 96, new NewLife.Imaging.Rendering.RenderPaint { Color = ImageColor.FromArgb(160, 0, 0, 0) });
```

Targets `net45`, `netstandard2.0`, `netstandard2.1`, `net8.0`, `net8.0-windows10.0.19041.0`.

## Features

The library ships the pixel model, the codec contract, pixel processing, drawing primitives, a stateful 2D rendering engine and pure managed codecs. JPEG, PNG, GIF, BMP, ICO, QOI, PNM and TIFF (baseline, Deflate/LZW/PackBits, 8/16/32-bit float, CMYK) encode and decode in the main package; WebP supports VP8L lossless encode/decode, VP8 lossy key-frame encoding and decoding with alpha, and VP8/VP8L animation; JPEG supports CMYK encode/decode. GIF, ICO, TIFF, WebP and APNG support multi-frame read/write. Metadata covers raw EXIF/XMP/IPTC/ICC blocks plus EXIF/IPTC/XMP common-tag models, orientation, DPI, PNG text chunks and JPEG comments. Optional nvJPEG JPEG decoding and OpenCL Gaussian blur are detected at runtime and fall back to the managed paths. TGA and Radiance HDR codecs, OpenEXR decoding and flat PSD/PSB read/write are also in the main package. HEIC encode/decode is implemented in-repo as a pure-managed HEVC intra codec (Main/Main 10, 4:2:0 and monochrome, grids, alpha, deblocking, SAO, WPP) with no third-party codec package; JBIG2 decoding is built into the main package as an independent implementation; JPEG 2000 encode/decode is pure managed in the main package (JP2/J2K, 5/3 lossless and 9/7 lossy, 8/16-bit); JPEG XL encoding and modular-lossless decoding are pure managed in the main package (single-frame, gray/RGB with alpha, 8/16-bit, LZ77, weighted predictor, palette, RCT, squeeze, multi-group, verified pixel-exact against libjxl); AVIF decoding is pure managed for AV1 intra still images, with system libraries (WIC/ImageIO/libheif) as fallback, while AVIF encoding uses system libheif; pure managed AVIF encoding is deferred. PNG also supports true row-streaming encoding through `IImageStreamingEncoder`.

## Performance

The benchmark runner compares `NewLife` with competitors on the default path. On an i9-10900K, the 256² photo corpus takes 0.66 ms for PNG decode and 1.21 ms for JPEG decode; PNG and JPEG encoding take 2.55 ms and 0.96 ms. Optional acceleration paths are validated separately and are not part of the default comparison. See [性能测试](https://github.com/NewLifeX/NewLife.Imaging/blob/master/Doc/性能测试.md) and [竞品分析](https://github.com/NewLifeX/NewLife.Imaging/blob/master/Doc/竞品分析.md) for the full tables.

<details>
<summary><b>Image Codecs</b></summary>

| Capability | What it gives you |
| --- | --- |
| Image frame model | One flat buffer, one pixel format and one stride convention shared by every NewLife library |
| Pixel formats | 8-bit Gray/RGB/BGR/RGBA/BGRA, 16-bit Gray/RGB/RGBA, float Gray/RGB/RGBA and CMYK32 with explicit byte layout |
| Codec contract | `IImageDecoder` / `IImageEncoder` with `ImageCodecCapabilities`, plus a thread-safe `ImageCodecs` registry for extension and magic-byte lookup |
| JPEG, PNG, GIF, BMP, ICO, QOI, PNM, TIFF | Pure managed encoding and decoding; JPEG CMYK, TIFF 8/16/32-bit float and Deflate/LZW/PackBits; GIF/ICO/TIFF/APNG support multiple frames |
| WebP | Pure managed VP8L lossless encoding, full VP8L decoding, VP8 lossy key-frame encoding and decoding with alpha, and VP8/VP8L animation |
| PSD/PSB | Flat PSD/PSB decoding (8-bit RGB, grayscale, CMYK and indexed, uncompressed or RLE) and flat RGB/gray PSD encoding; layers and masks are not parsed |
| TGA, HDR, EXR | TGA and Radiance HDR encode/decode; OpenEXR scanline decoding (half/float channels, NONE/RLE/ZIP) |
| Optional nvJPEG | JPEG decoding when CUDA 12.x is present; falls back to the managed decoder |
| Format sniffing | Magic-byte detection through `FindByData` for all decodable formats |

</details>

<details>
<summary><b>Image Processing</b></summary>

Implemented today: pixel format conversion; nearest, bilinear, bicubic and area resize; crop and canvas expansion; right-angle and arbitrary-angle rotation; flip; brightness, contrast, gamma, saturation and per-channel adjustment; grayscale and Otsu binarization; convolution (blur, Gaussian blur, sharpen, Sobel); premultiply and Porter-Duff compositing; histogram, auto-level and equalization; palette quantization with dithering; and optional OpenCL Gaussian blur.

| Capability | What it gives you |
| --- | --- |
| Pixel format conversion | Move between RGB, BGR, RGBA, BGRA and grayscale without leaving the model |
| Resize and crop | Nearest, bilinear, bicubic and area averaging; rectangle crop and canvas expansion |
| Rotate and flip | Lossless right-angle paths plus arbitrary-angle rotation |
| Color adjustment | Brightness, contrast, saturation and gamma on a per-channel basis |
| Grayscale and threshold | Weighted grayscale, fixed threshold and Otsu binarization |
| Convolution | Mean and Gaussian blur, sharpen and Sobel edge detection |
| Alpha compositing | Premultiply, unpremultiply and common Porter-Duff modes |
| Histogram and quantization | Auto levels, equalization, palette quantization and dithering |
| Optional OpenCL | Gaussian blur on net8.0+, with automatic CPU fallback |

</details>

<details>
<summary><b>Drawing Primitives</b></summary>

Implemented today: canvas clearing and filling, Bresenham lines, rectangles, anti-aliased shapes, bitmap glyphs, glyph transforms, captcha images, gradients and minimal path filling.

| Capability | What it gives you |
| --- | --- |
| Basic shapes | Lines, rectangles, circles, ellipses and polygons drawn directly on a frame |
| Anti-aliasing | Coverage-based blending for lines, polygon edges and filled paths |
| Bitmap text | Built-in 8x8 ASCII bitmap font with scaling (for example 8x16 output) and foreground/background colors |
| Glyph sources | Pluggable `IGlyphSource` coverage glyphs, built-in math symbols and 347 common Chinese bitmap glyphs, plus pure managed TrueType (TTF) rasterization |
| Text effects | Per-glyph rotation, shear and wave distortion for captcha and watermark use |
| Image composition | Blit, scaled draw, alpha blend and opaque overwrite |
| Captcha images | Random code with noise lines, curves and dots, ready for admin login pages |
| Clipping and masks | Rectangle clip regions and single-channel masks |
| Gradients | Linear and radial gradients with multiple color stops |
| Vector fill | MoveTo/LineTo/quadratic and cubic Bezier paths, non-zero and even-odd anti-aliased fill, affine transforms |

</details>

<details>
<summary><b>2D Rendering Engine</b></summary>

A stateful CPU raster canvas on top of the pixel model: paints, transform and clip stacks, stroked paths, shaders, blend modes and text layout. Pure managed and NativeAOT friendly; no SkiaSharp compatibility layer, GPU backend or SVG/PDF parsing.

| Capability | What it gives you |
| --- | --- |
| Render canvas | `RenderCanvas` with Save/Restore, translate/scale/rotate/skew/concat and rectangle/path clipping |
| Paint model | `RenderPaint` color, opacity, fill/stroke, stroke width, caps, joins, miter limit, dashes, anti-aliasing, shader and blend mode |
| Stroke details | Width, butt/round/square caps, miter/round/bevel joins and dash patterns, plus rectangle, ellipse and line helpers |
| Shaders | Solid, linear/radial/sweep gradients with Clamp/Repeat/Mirror tiling, and image tiling |
| Blend modes | 13 Porter-Duff, 11 separable and 4 non-separable modes following W3C compositing |
| Images | Affine or destination-rect draws with nearest/bilinear sampling |
| Text | `RenderFont`/`RenderFontCollection` codepoint fallback, advance + kern metrics, wrap/alignment layout, fill or stroke text |
| Fonts | `FontProvider` scans font directories, picks a face by script and glyph coverage, and returns `RenderFont` instances |
| Animation | `GifRenderWriter` reuses the managed GIF encoder for frame-by-frame animations |

</details>

<details>
<summary><b>Metadata</b></summary>

| Capability | What it gives you |
| --- | --- |
| EXIF | Read and write common camera, time, exposure and GPS tags; raw blocks for other tags |
| ICC profiles | Read raw ICC profiles from PNG/JPEG/TIFF/WebP and embed them on PNG/JPEG/WebP encode; color management is out of scope |
| DPI and physical size | Horizontal and vertical resolution (DPI), normalized to inches |
| Orientation | Read EXIF orientation and rotate pixels automatically |
| Animation timing | Frame delays and loop counts for GIF and WebP; GIF disposal methods are applied during decoding |
| Text chunks | Read PNG tEXt/zTXt/iTXt; write tEXt and iTXt (XMP); read and write JPEG COM |

</details>

<details>
<summary><b>Adapters</b></summary>

| Capability | What it gives you |
| --- | --- |
| System.Drawing | `Bitmap` to `ImageFrame` bridge for Windows-only legacy code |
| WinUI 3 | UI bitmap bridge through `SoftwareBitmap`; WPF and Avalonia bridges are out of scope |
| HEIC, AVIF, JPEG 2000 | HEIC encode/decode is the in-repo HEVC intra codec (8/10-bit, alpha, grids, thumbnails, ICC/EXIF/XMP, ISO gain maps); AVIF decoding is pure managed for AV1 intra still images with system libheif as fallback; AVIF encoding uses system libheif; JPEG 2000 encode/decode is pure managed in the main package with the system OpenJPEG line as fallback; JBIG2 decoding is built into the main package |
| AVIF, JPEG XL | AVIF decoding is pure managed for AV1 intra still images with system libheif/WIC as fallback; AVIF encoding uses system libheif. JPEG XL encode/decode is pure managed in the main package (single-frame modular lossless) with VarDCT and animation falling back to system libjxl; animation encoding is not implemented |
| SkiaSharp | `SKBitmap` and `SKImage` bridges for existing Skia stacks |
| Native codecs | `NewLife.Imaging.Native` wraps system libjpeg-turbo/libpng/libwebp/libwebpdemux/libtiff with `NativeCodecs.RegisterNative()`, including animated WebP decode; native binaries are not bundled and must be installed on the system |
| Built-in codecs | JPEG, PNG, GIF, BMP, TIFF, WebP, PSD/PSB, TGA, HDR, EXR, ICO, QOI, PNM, HEIC, JPEG 2000 and JPEG XL encode/decode plus AVIF and JBIG2 decoding are in the main package; no native codec dependency |
| VideoFrame | Video frame adapters implemented in the NewLife.Video repository |
| Office, Cube, Vision | Shared pixel model for documents, admin sites and vision pipelines |

</details>

## Ecosystem Map

NewLife is a layered ecosystem of independently versioned open-source projects. The map below is shared verbatim by every NewLife repository; each project links to its repository and its primary NuGet package.

| Project | What it does | Downloads |
| --- | --- | --- |
| **Foundation** | | |
| [NewLife.Core](https://github.com/NewLifeX/X) | Logging, configuration, caching, networking, serialization, scheduling and APM tracing. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Core?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Core) |
| [NewLife.XCode](https://github.com/NewLifeX/NewLife.XCode) | Data middleware: single tables at the tens-of-billions scale, automatic sharding, read-write splitting, 10+ databases. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.XCode?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.XCode) |
| [NewLife.Net](https://github.com/NewLifeX/NewLife.Net) | High-performance network library: 1.77M pps / 14.5 Gbps on a single machine (TCP 1KB, 2026-10), 4M long-lived TCP connections. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Net?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Net) |
| [NewLife.Remoting](https://github.com/NewLifeX/NewLife.Remoting) | Protocol communication and RPC framework for client/server applications and IoT devices. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Remoting?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Remoting) |
| [NewLife.Agent](https://github.com/NewLifeX/NewLife.Agent) | Installs .NET applications as OS daemons: Windows services and Linux systemd. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Agent?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Agent) |
| [NewLife.Templates](https://github.com/NewLifeX/NewLife.Zero) | `dotnet new` project templates for console, web, API, service, data and IoT projects. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Templates?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Templates) |
| **Data & Messaging** | | |
| [NewLife.Redis](https://github.com/NewLifeX/NewLife.Redis) | Redis client with microsecond latency, millions of ops/s and built-in message queues. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Redis?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Redis) |
| [NewLife.RocketMQ](https://github.com/NewLifeX/NewLife.RocketMQ) | Pure managed RocketMQ client for Apache RocketMQ and Alibaba Cloud Message Queue. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.RocketMQ?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.RocketMQ) |
| [NewLife.MQTT](https://github.com/NewLifeX/NewLife.MQTT) | MQTT client and server, including Alibaba Cloud IoT connectivity. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.MQTT?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.MQTT) |
| [NewLife.NovaDb](https://github.com/NewLifeX/NewLife.NovaDb) | Hybrid database in C#: embedded or networked, relational, time-series, message queue and KV in one. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.NovaDb?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.NovaDb) |
| [NewLife.MySql](https://github.com/NewLifeX/NewLife.MySql) | MySql driver and helper layer built on the NewLife data stack. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.MySql?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.MySql) |
| [NewLife.TDengine](https://github.com/NewLifeX/NewLife.TDengine) | Pure managed TDengine ADO.NET driver with REST, WebSocket and native RPC transports, no native dependency. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.TDengine?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.TDengine) |
| [NewLife.Presto](https://github.com/NewLifeX/NewLife.Presto) | Pure C# Presto/Trino ADO.NET driver with zero third-party dependencies and XCode ORM integration. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Presto?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Presto) |
| **Web & Distributed** | | |
| [NewLife.Cube](https://github.com/NewLifeX/NewLife.Cube) | Rapid admin-platform framework: permissions, SSO, OAuth server and CRUD scaffolding. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Cube?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Cube) |
| [NewLife.Cube.React](https://github.com/NewLifeX/NewLife.Cube.React) | Decoupled front-end sample for Cube: WebAPI backend with Swagger plus React, Vue and Blazor clients. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Cube.React?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Cube.React) |
| [Stardust](https://github.com/NewLifeX/Stardust) | Distributed service platform: node management, APM, configuration center, registry and release center. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Stardust?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Stardust) |
| [AntJob](https://github.com/NewLifeX/AntJob) | Distributed task and real-time data scheduling platform with sharding, retries and backfill. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.AntJob?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.AntJob) |
| **AI & Vision** | | |
| [NewLife.AI](https://github.com/NewLifeX/NewLife.AI) | Unified client for 46 LLM providers plus ChatAI, a ready-to-run web chat application. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.AI?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.AI) |
| [NewLife.Imaging](https://github.com/NewLifeX/NewLife.Imaging) | Pure managed imaging foundation: pixel model, codec contracts, drawing and metadata with zero native dependencies. | — |
| [NewLife.Vision](https://github.com/NewLifeX/NewLife.Vision) | Vision algorithms: OCR, barcodes, object detection and face recognition on top of NewLife.Imaging. | — |
| [NewLife.ML](https://github.com/NewLifeX/NewLife.ML) | Tabular machine learning for .NET: turn database tables and Excel sheets into deployable prediction and classification models. | — |
| **Industrial & IoT** | | |
| [NewLife.IoT](https://github.com/NewLifeX/NewLife.IoT) | IoT standard library defining protocol contracts and device abstractions. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.IoT?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.IoT) |
| [NewLife.Modbus](https://github.com/NewLifeX/NewLife.Modbus) | Modbus TCP/RTU/ASCII implementation on top of NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Modbus?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Modbus) |
| [NewLife.Siemens](https://github.com/NewLifeX/NewLife.Siemens) | Siemens PLC protocol on top of NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Siemens?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Siemens) |
| [NewLife.Omron](https://github.com/NewLifeX/NewLife.Omron) | Omron PLC protocol on top of NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Omron?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Omron) |
| [NewLife.Melsec](https://github.com/NewLifeX/NewLife.Melsec) | Mitsubishi Melsec PLC protocol on top of NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Melsec?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Melsec) |
| [NewLife.Schneider](https://github.com/NewLifeX/NewLife.Schneider) | Schneider PLC communication driver built on Modbus TCP. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Schneider?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Schneider) |
| [NewLife.OPC](https://github.com/NewLifeX/NewLife.OPC) | OPC client for industrial data access. | — |
| [NewLife.BACnet](https://github.com/NewLifeX/NewLife.BACnet) | BACnet building-automation protocol stack. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.BACnet?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.BACnet) |
| [NewLife.LoRa](https://github.com/NewLifeX/NewLife.LoRa) | LoRaWAN low-power wide-area protocol for long-range IoT connectivity. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.LoRa?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.LoRa) |
| [ZeroIoT](https://github.com/NewLifeX/ZeroIoT) | Lightweight open-source IoT platform with gateway and device management. | — |
| **Vehicle Telematics** | | |
| [NewLife.JT808](https://github.com/NewLifeX/NewLife.JT808) | JT/T 808 vehicle positioning protocol: 70+ message bodies, 2011/2013/2019. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT808?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT808) |
| [NewLife.JT809](https://github.com/NewLifeX/NewLife.JT809) | JT/T 809 platform-to-platform protocol for transport authorities. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT809?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT809) |
| [NewLife.JT1078](https://github.com/NewLifeX/NewLife.JT1078) | JT/T 1078 in-vehicle video: RTP parsing, FLV/fMP4 remuxing and live streaming. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT1078?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT1078) |
| **Domain Components** | | |
| [NewLife.Office](https://github.com/NewLifeX/NewLife.Office) | One package for Excel, Word, PPT, PDF and 15+ document formats. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Office?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Office) |
| [NewLife.Audio](https://github.com/NewLifeX/NewLife.Audio) | Cross-platform audio: codecs, device I/O, DSP, containers and streaming. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Audio?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Audio) |
| [NewLife.Video](https://github.com/NewLifeX/NewLife.Video) | Video codecs, container formats, frame processing and streaming. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Video?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Video) |
| [NewLife.Map](https://github.com/NewLifeX/NewLife.Map) | Unified interface over Baidu, AMap, Tencent and Tianditu with geocoding and coordinate conversion. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Map?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Map) |
| [NewLife.IP](https://github.com/NewLifeX/NewLife.IP) | IPv4 geolocation with an offline memory-mapped database and an online API fallback. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.IP?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.IP) |
| [NewLife.Holiday](https://github.com/NewLifeX/NewLife.Holiday) | Chinese holiday and adjusted-workday identification library with built-in annual data and lunar festival support, fully offline. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Holiday?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Holiday) |
| **Tools & Products** | | |
| [CrazyCoder](https://github.com/NewLifeX/XCoder) | Developer toolbox: network, serial port, crypto, regex, Modbus and MQTT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.XCoder?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.XCoder) |
| [NewLife.UnitTest](https://github.com/NewLifeX/NewLife.UnitTest) | Unit test extensions: test base classes, data-driven tests and dependency-injection helpers. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.UnitTest?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.UnitTest) |
| [GitCandy](https://github.com/NewLifeX/GitCandy) | Self-hosted Git source code management system. | — |
| [LuckyClover](https://github.com/NewLifeX/LuckyClover) | Installs the matching .NET runtime automatically when launched from an older host. | — |

> Badges show the primary package of each project; theme, extension and satellite packages are listed on their NuGet pages. The 30+ packages not listed here (FTP, Office extensions, protocol drivers and more) are available under the [NewLifeX organization](https://github.com/NewLifeX) and on [newlifex.com](https://newlifex.com).

## Documentation

| Document | Description |
| --- | --- |
| [Requirements](https://github.com/NewLifeX/NewLife.Imaging/blob/master/Doc/需求文档.md) | Vision, core goals and module breakdown |
| [Feature List](https://github.com/NewLifeX/NewLife.Imaging/blob/master/Doc/模块清单.md) | Implementation, test and documentation status |
| [Format Support Matrix](https://github.com/NewLifeX/NewLife.Imaging/blob/master/Doc/格式支持矩阵.md) | Per-format encode/decode, managed/system paths, optional nvJPEG and platform prerequisites |
| [Architecture](https://github.com/NewLifeX/NewLife.Imaging/blob/master/Doc/架构设计.md) | Structure, boundaries and key design decisions |
| [Compatibility Testing](https://github.com/NewLifeX/NewLife.Imaging/blob/master/Doc/功能与兼容性测试.md) | Seven-machine matrix, certification, competitor cross-checks and optional acceleration probing |
| [Performance](https://github.com/NewLifeX/NewLife.Imaging/blob/master/Doc/性能测试.md) | Benchmark method and per-round optimization log |
| [Competitive Analysis](https://github.com/NewLifeX/NewLife.Imaging/blob/master/Doc/竞品分析.md) | Comparison with mainstream .NET imaging libraries |
| [Usage Guide](https://github.com/NewLifeX/NewLife.Imaging/blob/master/Doc/使用规范.md) | Integration rules for upper-layer libraries (Office / Cube / Vision) |
| [Scenario Guide](https://github.com/NewLifeX/NewLife.Imaging/blob/master/Doc/常用场景指南.md) | Runnable recipes for resize, convert, compress, thumbnails, metadata, text, and chart/poster/animation rendering |
| [Change Log](https://github.com/NewLifeX/NewLife.Imaging/blob/master/Doc/ChangeLog.md) | Release history |
| [Graphics & UI Tutorial](https://github.com/NewLifeX/NewLife.UI/blob/master/Doc/图形与UI教程.md) | Ten-stage graphics pipeline, per-platform built-in graphics libraries and how the imaging kernel feeds the UI framework |
| [Samples](https://github.com/NewLifeX/NewLife.Imaging/blob/master/Samples/ImagingDemo) | Runnable console sample |

## Contributing

Issues and pull requests are welcome. Please run the same checks as CI before submitting:

```bash
dotnet build -c Release
dotnet test -c Release
pwsh -File Tools/Scripts/check-readmes.ps1
```

## License

[MIT License](https://github.com/NewLifeX/NewLife.Imaging/blob/master/LICENSE)

The built-in Chinese bitmap glyph subset is derived from GNU Unifont under the SIL Open Font License 1.1; see `THIRD-PARTY-NOTICES.md`.
