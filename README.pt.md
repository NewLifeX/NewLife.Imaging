# NewLife.Imaging - Biblioteca de imagens e renderização 2D totalmente gerenciada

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
🌐 [English](README.md) | [简体中文](README.zh-CN.md) | [繁體中文](README.zh-TW.md) | [Español](README.es.md) | [Deutsch](README.de.md) | [日本語](README.ja.md) | [Français](README.fr.md) | [Русский](README.ru.md) | [한국어](README.ko.md) | [العربية](README.ar.md)
<!-- lang:end -->

> Esta tradução pode estar desatualizada em relação ao [README em inglês](README.md).

Biblioteca .NET totalmente gerenciada para imagens e renderização 2D: codecs JPEG, PNG, GIF, BMP, ICO, QOI, PNM, TGA, HDR, EXR e PSD, processamento de píxeis, primitivas de desenho, renderização 2D com estado e preenchimento vetorial mínimo, metadados, sem dependências nativas por padrão. A pilha de renderização (rasterizador, primitivas de desenho, composição de texto, composição e regiões sujas) é exposta como um núcleo reutilizável; a estrutura de interface que constrói uma árvore de elementos, disposição e controlos sobre ela vive no repositório separado [NewLife.UI](https://github.com/NewLifeX/NewLife.UI).

Fonte: https://github.com/NewLifeX/NewLife.Imaging  
NuGet: `NewLife.Imaging`

## Início rápido

```bash
dotnet add package NewLife.Imaging
```

```csharp
using NewLife.Imaging;

var frame = ImageFrame.Create(640, 480, PixelFormat.Rgb24);
var row = frame.GetRowSpan(0);
row[0] = 255;
Console.WriteLine(ImageInfo.From(frame));

// Descodifica um ficheiro JPEG, PNG, GIF, BMP, TIFF, WebP, ICO, QOI ou PNM
var photo = NewLife.Imaging.Codecs.ImageCodecs.Decode(File.ReadAllBytes("photo.jpg"));

// Gera um captcha para uma página de início de sessão
var captcha = NewLife.Imaging.Drawing.CaptchaGenerator.Generate();
File.WriteAllBytes("captcha.png", captcha.ToPng());

// Desenha uma cena 2D com estado (formas, gradientes, imagens, texto) sem dependências nativas
var canvas = new NewLife.Imaging.Rendering.RenderCanvas(photo);
canvas.FillRect(16, 16, 220, 96, new NewLife.Imaging.Rendering.RenderPaint { Color = ImageColor.FromArgb(160, 0, 0, 0) });
```

Alvos: `net45`, `netstandard2.0`, `netstandard2.1`, `net8.0`, `net8.0-windows10.0.19041.0`.

## Recursos

A biblioteca fornece o modelo de píxeis, o contrato de codec, o processamento de píxeis, as primitivas de desenho, um motor de renderização 2D com estado e codecs totalmente gerenciados. JPEG, PNG, GIF, BMP, ICO, QOI, PNM e TIFF (baseline, Deflate/LZW/PackBits, vírgula flutuante de 8/16/32 bits, CMYK) codificam e descodificam no pacote principal; WebP suporta codificação/descodificação VP8L sem perdas, codificação/descodificação VP8 com perdas de fotograma-chave com alfa e animação VP8/VP8L; JPEG suporta codificação/descodificação CMYK. GIF, ICO, TIFF, WebP e APNG suportam vários fotogramas em leitura e escrita. Os metadados cobrem blocos EXIF/XMP/IPTC/ICC brutos, modelos de etiquetas EXIF/IPTC/XMP, orientação, DPI, blocos de texto PNG e comentários JPEG. A aceleração opcional OpenCL e nvJPEG é detetada em tempo de execução e recorre aos caminhos gerenciados. Os codecs TGA e Radiance HDR, a descodificação OpenEXR e a leitura/escrita PSD/PSB plana também estão no pacote principal. A codificação/descodificação HEIC é um codec HEVC intra totalmente gerenciado do repositório (Main/Main 10, 4:2:0 e monocromático, grelhas, alfa, desbloqueio, SAO, WPP) sem pacote de codec de terceiros; a descodificação JBIG2 está integrada no pacote principal como implementação independente; o JPEG 2000 é codificado/descodificado totalmente gerenciado no pacote principal (JP2/J2K, 5/3 sem perdas e 9/7 com perdas, 8/16 bits); a codificação e a descodificação modular sem perdas do JPEG XL são totalmente gerenciadas no pacote principal (fotograma único, cinzento/RGB/alfa, 8/16 bits, LZ77, preditor ponderado, paleta, RCT, Squeeze, multigrupo, verificadas pixel a pixel contra libjxl), enquanto VarDCT e animação recorrem à libjxl do sistema; a descodificação AVIF é totalmente gerenciada para imagens estáticas intra AV1, com bibliotecas do sistema (WIC/ImageIO/libheif) como recurso, e a codificação AVIF usa libheif do sistema, ficando adiada a codificação AVIF totalmente gerenciada. O PNG suporta ainda codificação em fluxo real linha a linha através de `IImageStreamingEncoder`.

## Desempenho

O benchmark compara `NewLife` com os concorrentes no caminho padrão. Num i9-10900K, o corpus de fotos 256² leva 0,66 ms na descodificação PNG e 1,21 ms na descodificação JPEG; a codificação PNG e JPEG leva 2,55 ms e 0,96 ms. Os caminhos de aceleração opcionais são validados separadamente e não fazem parte da comparação padrão. Tabelas completas em [Testes de desempenho](Doc/性能测试.md) e [Análise competitiva](Doc/竞品分析.md).

<details>
<summary><b>Codecs de imagem</b></summary>

| Recurso | O que oferece |
| --- | --- |
| Modelo de quadro | Um buffer plano, um formato de pixel e uma convenção de stride partilhados por todas as bibliotecas NewLife |
| Formatos de pixel | Gray/RGB/BGR/RGBA/BGRA de 8 bits, Gray/RGB/RGBA de 16 bits, Gray/RGB/RGBA de vírgula flutuante e CMYK32 com layout de bytes explícito |
| Contrato de codec | `IImageDecoder` / `IImageEncoder` e um registro `ImageCodecs` thread-safe para pesquisa por extensão e número mágico |
| JPEG, PNG, GIF, BMP, ICO, QOI, PNM | Codificação e descodificação totalmente gerenciadas |
| WebP, TIFF | Codificação e descodificação totalmente gerenciadas: VP8L sem perdas, VP8 com perdas de fotograma-chave com alfa, animação; TIFF com Deflate/LZW/PackBits, 8/16/32 bits e vários fotogramas |
| PSD/PSB | Codificação/descodificação plana totalmente gerenciada: lê imagens combinadas de 8 bits RGB/cinzento/CMYK/indexado (não comprimidas ou RLE), escreve PSD plano RGB/cinzento; camadas e máscaras não são analisadas |
| TGA, HDR, EXR | Codificação/descodificação TGA e Radiance HDR; descodificação OpenEXR por linhas de varrimento (canais half/float, NONE/RLE/ZIP) |
| nvJPEG opcional | Descodificação nvJPEG com CUDA 12.x; caso contrário, recorre ao descodificador gerenciado |
| Deteção de formato | Deteção por número mágico via `FindByData` para todos os formatos suportados |

</details>

<details>
<summary><b>Processamento de imagem</b></summary>

Implementado hoje: conversão de formato de pixel; redimensionamento com vizinho mais próximo, bilinear, bicúbico e média de área; recorte e expansão da tela; rotação em ângulo reto e arbitrária; inversão; brilho, contraste, gama, saturação e canais; escala de cinza e binarização de Otsu; convolução (desfoque, gaussiano, nitidez e Sobel); pré-multiplicação e composição Porter-Duff; histograma, níveis automáticos e equalização; quantização de paleta com dithering; e desfoque gaussiano OpenCL opcional.

| Recurso | O que oferece |
| --- | --- |
| Conversão de formato de pixel | Alternar entre RGB, BGR, RGBA, BGRA e escala de cinza sem sair do modelo |
| Redimensionamento e recorte | Vizinho mais próximo, bilinear, bicúbico e média por área; recorte retangular e expansão de tela |
| Rotação e inversão | Caminhos sem perda em ângulo reto e rotação em ângulo arbitrário |
| Ajuste de cor | Brilho, contraste, saturação e gama por canal |
| Escala de cinza e limite | Escala de cinza ponderada, limite fixo e binarização de Otsu |
| Convolução | Desfoque médio e gaussiano, nitidez e deteção de bordas Sobel |
| Composição alfa | Pré-multiplicação, despré-multiplicação e modos Porter-Duff comuns |
| Histograma e quantização | Níveis automáticos, equalização, quantização de paleta e dithering |
| Aceleração OpenCL | Desfoque gaussiano OpenCL opcional em net8.0+, com retorno automático à CPU |

</details>

<details>
<summary><b>Primitivas de desenho</b></summary>

Implementado hoje: limpeza e preenchimento da tela, linhas de Bresenham, retângulos, formas com antialiasing, glifos bitmap, transformações de glifos, captcha, gradientes, preenchimento mínimo de caminhos e distorção de onda.

| Recurso | O que oferece |
| --- | --- |
| Formas básicas | Linhas, retângulos, círculos, elipses e polígonos desenhados diretamente num quadro |
| Antisserrilhado | Mistura por cobertura para linhas e bordas de polígonos |
| Texto bitmap | Fonte ASCII bitmap 8x8 integrada com escala (por exemplo, saída 8x16) e cores de primeiro plano/fundo |
| Composição de imagens | Blit, desenho em escala, mistura alfa e sobrescrita opaca |
| Imagens captcha | Código aleatório com linhas e pontos de ruído, pronto para páginas de login |
| Recorte e máscaras | Regiões de recorte retangulares e máscaras de canal único |
| Gradientes | Gradientes lineares e radiais com várias paradas de cor |

</details>

<details>
<summary><b>Motor de renderização 2D</b></summary>

Uma tela raster CPU com estado sobre o modelo de píxeis: pincéis, pilhas de transformação e recorte, caminhos com espessura, shaders, modos de mistura e layout de texto. Totalmente gerenciado e compatível com NativeAOT; sem camada de compatibilidade SkiaSharp, backend GPU ou análise SVG/PDF.

| Recurso | O que oferece |
| --- | --- |
| Tela de renderização | `RenderCanvas` com Save/Restore, translação/escala/rotação/inclinação/concatenação e recorte de retângulo/caminho |
| Modelo de pincel | `RenderPaint` reúne cor, opacidade, preenchimento/traço, espessura, extremidades, junções, limite de miter, tracejado, shader e modo de mistura |
| Detalhes do traço | Espessura, extremidades butt/round/square, junções miter/round/bevel e tracejado, além de auxiliares de retângulo, elipse e linha |
| Shaders | Sólido, gradientes linear/radial/varredura (Clamp/Repeat/Mirror) e mosaico de imagens |
| Modos de mistura | 13 modos Porter-Duff, 11 separáveis e 4 não separáveis conforme a W3C |
| Imagens | Desenho por matriz afim ou retângulo de destino, amostragem vizinho mais próximo/bilinear |
| Texto | `RenderFont`/`RenderFontCollection` com fallback por ponto de código, avanço e kerning kern, quebra e alinhamento, texto preenchido ou traçado |
| Animação | `GifRenderWriter` reutiliza o codificador GIF gerenciado para gravar quadros de animação |

</details>

<details>
<summary><b>Metadados</b></summary>

| Recurso | O que oferece |
| --- | --- |
| EXIF | Leitura e gravação de tags de câmara, hora, exposição e GPS |
| Perfis ICC | Ler perfis ICC brutos de PNG/JPEG/TIFF/WebP e incorporá-los ao codificar PNG/JPEG/WebP; sem gestão de cor |
| DPI e tamanho físico | Resolução horizontal e vertical (DPI), normalizada para polegadas |
| Orientação | Leitura da orientação EXIF e rotação automática dos píxeis |
| Tempo de animação | Atrasos de quadro e contagens de ciclo para GIF e WebP; os métodos de descarte GIF são aplicados na descodificação |
| Blocos de texto | Ler PNG tEXt/zTXt/iTXt; escrever tEXt e iTXt (XMP); ler e escrever JPEG COM |

</details>

<details>
<summary><b>Adaptadores</b></summary>

| Recurso | O que oferece |
| --- | --- |
| System.Drawing | Ponte de `Bitmap` para `ImageFrame` para código legado apenas Windows |
| WinUI 3 | Ponte de bitmap de UI via `SoftwareBitmap`; as pontes WPF e Avalonia estão fora do âmbito |
| HEIC, AVIF, JPEG 2000 | A codificação/descodificação HEIC é o codec HEVC intra do repositório (8/10 bits, alfa, grelhas, miniaturas, ICC/EXIF/XMP, mapas de ganho ISO); a descodificação AVIF é totalmente gerenciada para imagens estáticas intra AV1 com libheif do sistema como recurso; a codificação AVIF usa libheif do sistema; o JPEG 2000 é totalmente gerenciado no pacote principal com OpenJPEG do sistema como recurso; a descodificação JBIG2 está no pacote principal |
| AVIF, JPEG XL | A descodificação AVIF é totalmente gerenciada para imagens estáticas intra AV1 com libheif/WIC do sistema como recurso; a codificação AVIF usa libheif do sistema. A codificação/descodificação JPEG XL é totalmente gerenciada por predefinição (modular sem perdas de fotograma único), com VarDCT e animação a recorrer à libjxl do sistema; a codificação de animação não está implementada |
| SkiaSharp | Pontes `SKBitmap` e `SKImage` para pilhas Skia existentes |
| Codecs nativos | `NewLife.Imaging.Native` encapsula as bibliotecas do sistema libjpeg-turbo/libpng/libwebp/libwebpdemux/libtiff através de `NativeCodecs.RegisterNative()`, incluindo descodificação WebP animada; não são fornecidos binários RID, é necessária instalação no sistema |
| Codecs integrados | JPEG, PNG, GIF, BMP, TIFF, WebP, PSD/PSB, TGA, HDR, EXR, ICO, QOI, PNM, HEIC, JPEG 2000 e JPEG XL codificam/descodificam, e AVIF e JBIG2 descodificam no pacote principal; sem dependência de codecs nativos |
| VideoFrame | Adaptadores de quadro de vídeo implementados no repositório NewLife.Video |
| Office, Cube, Vision | Modelo de píxeis partilhado por documentos, painéis administrativos e pipelines de visão |

</details>

## Mapa do ecossistema

NewLife é um ecossistema em camadas de projetos open source versionados de forma independente. O mapa abaixo é compartilhado literalmente por todos os repositórios NewLife; cada projeto tem links para o seu repositório e para o seu pacote principal no NuGet.

| Projeto | O que faz | Downloads |
| --- | --- | --- |
| **Base** | | |
| [NewLife.Core](https://github.com/NewLifeX/X) | Log, configuração, cache, rede, serialização, agendamento e rastreamento APM. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Core?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Core) |
| [NewLife.XCode](https://github.com/NewLifeX/NewLife.XCode) | Middleware de dados: tabelas únicas na escala de dezenas de bilhões de linhas, particionamento automático, separação de leitura e escrita, mais de 10 bancos de dados. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.XCode?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.XCode) |
| [NewLife.Net](https://github.com/NewLifeX/NewLife.Net) | Biblioteca de rede de alto desempenho: 1,77M pps / 14,5 Gbps em uma máquina (TCP 1KB, 2026-10), 4M de conexões TCP persistentes. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Net?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Net) |
| [NewLife.Remoting](https://github.com/NewLifeX/NewLife.Remoting) | Framework de comunicação por protocolo e RPC para aplicações cliente/servidor e dispositivos IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Remoting?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Remoting) |
| [NewLife.Agent](https://github.com/NewLifeX/NewLife.Agent) | Instala aplicações .NET como daemons do sistema operacional: serviços do Windows e systemd do Linux. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Agent?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Agent) |
| [NewLife.Templates](https://github.com/NewLifeX/NewLife.Zero) | Modelos de projeto `dotnet new` para console, web, API, serviço, dados e IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Templates?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Templates) |
| **Dados e mensagens** | | |
| [NewLife.Redis](https://github.com/NewLifeX/NewLife.Redis) | Cliente Redis com latência em microssegundos, milhões de operações por segundo e filas de mensagens integradas. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Redis?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Redis) |
| [NewLife.RocketMQ](https://github.com/NewLifeX/NewLife.RocketMQ) | Cliente RocketMQ totalmente gerenciado para Apache RocketMQ e Alibaba Cloud Message Queue. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.RocketMQ?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.RocketMQ) |
| [NewLife.MQTT](https://github.com/NewLifeX/NewLife.MQTT) | Cliente e servidor MQTT, incluindo conectividade com o Alibaba Cloud IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.MQTT?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.MQTT) |
| [NewLife.NovaDb](https://github.com/NewLifeX/NewLife.NovaDb) | Banco de dados híbrido em C#: embarcado ou em rede, relacional, séries temporais, fila de mensagens e KV em um só. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.NovaDb?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.NovaDb) |
| [NewLife.MySql](https://github.com/NewLifeX/NewLife.MySql) | Driver MySql e camada auxiliar construídos sobre a pilha de dados NewLife. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.MySql?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.MySql) |
| [NewLife.TDengine](https://github.com/NewLifeX/NewLife.TDengine) | Driver ADO.NET do TDengine totalmente gerenciado, com transportes REST, WebSocket e RPC nativo, sem dependências nativas. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.TDengine?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.TDengine) |
| [NewLife.Presto](https://github.com/NewLifeX/NewLife.Presto) | Driver ADO.NET Presto/Trino em C# puro, sem dependências de terceiros e com integração ao XCode ORM. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Presto?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Presto) |
| **Web e distribuído** | | |
| [NewLife.Cube](https://github.com/NewLifeX/NewLife.Cube) | Framework de plataforma administrativa rápida: permissões, SSO, servidor OAuth e scaffolding CRUD. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Cube?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Cube) |
| [NewLife.Cube.React](https://github.com/NewLifeX/NewLife.Cube.React) | Exemplo desacoplado do Cube: backend WebAPI com Swagger e clientes React, Vue e Blazor. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Cube.React?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Cube.React) |
| [Stardust](https://github.com/NewLifeX/Stardust) | Plataforma de serviços distribuídos: gestão de nós, APM, centro de configuração, registro e centro de publicação. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Stardust?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Stardust) |
| [AntJob](https://github.com/NewLifeX/AntJob) | Plataforma distribuída de tarefas e agendamento de dados em tempo real, com particionamento, repetição e reprocessamento. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.AntJob?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.AntJob) |
| **IA e visão** | | |
| [NewLife.AI](https://github.com/NewLifeX/NewLife.AI) | Cliente unificado para 46 provedores de LLM, além do ChatAI, uma aplicação web de chat pronta para uso. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.AI?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.AI) |
| [NewLife.Imaging](https://github.com/NewLifeX/NewLife.Imaging) | Base de imagens totalmente gerenciada: modelo de pixels, contratos de codec, desenho e metadados sem dependências nativas. | — |
| [NewLife.Vision](https://github.com/NewLifeX/NewLife.Vision) | Algoritmos de visão: OCR, códigos de barras, detecção de objetos e reconhecimento facial sobre o NewLife.Imaging. | — |
| [NewLife.ML](https://github.com/NewLifeX/NewLife.ML) | Aprendizado de máquina tabular para .NET: transforme tabelas de banco de dados e planilhas Excel em modelos de previsão e classificação implantáveis. | — |
| **Industrial e IoT** | | |
| [NewLife.IoT](https://github.com/NewLifeX/NewLife.IoT) | Biblioteca padrão de IoT que define contratos de protocolo e abstrações de dispositivos. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.IoT?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.IoT) |
| [NewLife.Modbus](https://github.com/NewLifeX/NewLife.Modbus) | Implementação Modbus TCP/RTU/ASCII sobre NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Modbus?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Modbus) |
| [NewLife.Siemens](https://github.com/NewLifeX/NewLife.Siemens) | Protocolo Siemens PLC sobre NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Siemens?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Siemens) |
| [NewLife.Omron](https://github.com/NewLifeX/NewLife.Omron) | Protocolo Omron PLC sobre NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Omron?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Omron) |
| [NewLife.Melsec](https://github.com/NewLifeX/NewLife.Melsec) | Protocolo Mitsubishi Melsec PLC sobre NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Melsec?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Melsec) |
| [NewLife.Schneider](https://github.com/NewLifeX/NewLife.Schneider) | Driver de comunicação para CLPs Schneider baseado em Modbus TCP. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Schneider?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Schneider) |
| [NewLife.OPC](https://github.com/NewLifeX/NewLife.OPC) | Cliente OPC para acesso a dados industriais. | — |
| [NewLife.BACnet](https://github.com/NewLifeX/NewLife.BACnet) | Pilha do protocolo de automação predial BACnet. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.BACnet?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.BACnet) |
| [NewLife.LoRa](https://github.com/NewLifeX/NewLife.LoRa) | Protocolo LoRaWAN de baixo consumo para conectividade IoT de longo alcance. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.LoRa?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.LoRa) |
| [ZeroIoT](https://github.com/NewLifeX/ZeroIoT) | Plataforma IoT de código aberto leve, com gestão de gateways e dispositivos. | — |
| **Telemática veicular** | | |
| [NewLife.JT808](https://github.com/NewLifeX/NewLife.JT808) | Protocolo de posicionamento veicular JT/T 808: mais de 70 corpos de mensagem, 2011/2013/2019. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT808?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT808) |
| [NewLife.JT809](https://github.com/NewLifeX/NewLife.JT809) | Protocolo plataforma-a-plataforma JT/T 809 para autoridades de transporte. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT809?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT809) |
| [NewLife.JT1078](https://github.com/NewLifeX/NewLife.JT1078) | Vídeo veicular JT/T 1078: análise RTP, remux para FLV/fMP4 e transmissão ao vivo. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT1078?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT1078) |
| **Componentes de domínio** | | |
| [NewLife.Office](https://github.com/NewLifeX/NewLife.Office) | Um pacote para Excel, Word, PPT, PDF e mais de 15 formatos de documento. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Office?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Office) |
| [NewLife.Audio](https://github.com/NewLifeX/NewLife.Audio) | Áudio multiplataforma: codecs, E/S de dispositivos, DSP, contêineres e streaming. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Audio?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Audio) |
| [NewLife.Video](https://github.com/NewLifeX/NewLife.Video) | Codecs de vídeo, formatos de contêiner, processamento de frames e streaming. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Video?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Video) |
| [NewLife.Map](https://github.com/NewLifeX/NewLife.Map) | Interface unificada sobre Baidu, AMap, Tencent e Tianditu, com geocodificação e conversão de coordenadas. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Map?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Map) |
| [NewLife.IP](https://github.com/NewLifeX/NewLife.IP) | Geolocalização IPv4 com banco de dados offline mapeado em memória e API online como alternativa. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.IP?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.IP) |
| [NewLife.Holiday](https://github.com/NewLifeX/NewLife.Holiday) | Biblioteca de identificação de feriados chineses e dias de compensação, com dados anuais integrados e suporte a festivais lunares, totalmente offline. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Holiday?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Holiday) |
| **Ferramentas e produtos** | | |
| [CrazyCoder](https://github.com/NewLifeX/XCoder) | Caixa de ferramentas do desenvolvedor: rede, porta serial, criptografia, regex, Modbus e MQTT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.XCoder?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.XCoder) |
| [NewLife.UnitTest](https://github.com/NewLifeX/NewLife.UnitTest) | Extensões para testes unitários: classes base, testes orientados a dados e auxiliares de injeção de dependência. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.UnitTest?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.UnitTest) |
| [GitCandy](https://github.com/NewLifeX/GitCandy) | Sistema auto-hospedado de gerenciamento de código-fonte Git. | — |
| [LuckyClover](https://github.com/NewLifeX/LuckyClover) | Instala automaticamente o runtime .NET correspondente quando iniciado em um host mais antigo. | — |

> Os badges mostram o pacote principal de cada projeto; pacotes de tema, extensão e satélites estão listados nas respectivas páginas do NuGet. Os mais de 30 pacotes não listados aqui (FTP, extensões do Office, drivers de protocolo e outros) estão disponíveis na [organização NewLifeX](https://github.com/NewLifeX) e em [newlifex.com](https://newlifex.com).

## Documentação

| Documento | Descrição |
| --- | --- |
| [Requisitos](Doc/需求文档.md) | Visão, objetivos principais e divisão de módulos |
| [Lista de recursos](Doc/模块清单.md) | Estado de implementação, testes e documentação |
| [Matriz de suporte a formatos](Doc/格式支持矩阵.md) | Codificação/decodificação por formato, caminhos gerenciado/sistema, nvJPEG opcional e pré-requisitos de plataforma |
| [Arquitetura](Doc/架构设计.md) | Estrutura, limites e decisões de design principais |
| [Testes de compatibilidade](Doc/功能与兼容性测试.md) | Matriz de sete máquinas, certificação, comparação com concorrentes e sondagem de aceleração opcional |
| [Desempenho](Doc/性能测试.md) | Método de benchmark e registo de otimização por ronda |
| [Análise competitiva](Doc/竞品分析.md) | Comparação com as principais bibliotecas de imagens .NET |
| [Guia de cenários](Doc/常用场景指南.md) | Receitas executáveis para redimensionar, converter, comprimir, miniaturas, metadados e texto |
| [Registro de alterações](Doc/ChangeLog.md) | Histórico de versões |
| [Tutorial de gráficos e interface](https://github.com/NewLifeX/NewLife.UI/blob/master/Doc/图形与UI教程.md) | Pipeline gráfico em dez etapas e como o núcleo de imagens alimenta a estrutura de interface |
| [Exemplos](Samples/ImagingDemo) | Exemplo de consola executável |

## Contribuição

Issues e pull requests são bem-vindos. Execute as mesmas verificações da CI antes de enviar:

```bash
dotnet build -c Release
dotnet test -c Release
pwsh -File Tools/Scripts/check-readmes.ps1
```

## Licença

[Licença MIT](LICENSE)
