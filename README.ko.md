# NewLife.Imaging - 순수 관리형 이미징 및 2D 렌더링 라이브러리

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
🌐 [English](README.md) | [简体中文](README.zh-CN.md) | [繁體中文](README.zh-TW.md) | [Español](README.es.md) | [Deutsch](README.de.md) | [日本語](README.ja.md) | [Français](README.fr.md) | [Português](README.pt.md) | [Русский](README.ru.md) | [العربية](README.ar.md)
<!-- lang:end -->

> 이 번역은 [영어 버전](README.md)보다 늦을 수 있습니다.

순수 관리형 .NET 이미징 및 2D 렌더링 라이브러리입니다. JPEG, PNG, GIF, BMP, ICO, QOI, PNM, TGA, HDR, EXR, PSD 코덱, 픽셀 처리, 그리기 기본 요소, 상태 기반 2D 렌더링과 최소 벡터 채우기, 메타데이터를 제공하며 기본적으로 네이티브 의존성이 없습니다. 렌더링 스택(래스터라이저, 그리기 기본 요소, 텍스트 레이아웃, 합성 및 더티 영역)은 재사용 가능한 커널로 제공되며, 그 위에 요소 트리, 레이아웃 및 컨트롤을 구축하는 UI 프레임워크는 별도의 [NewLife.UI](https://github.com/NewLifeX/NewLife.UI) 리포지토리에 있습니다.

소스: https://github.com/NewLifeX/NewLife.Imaging  
NuGet: `NewLife.Imaging`

## 빠른 시작

```bash
dotnet add package NewLife.Imaging
```

```csharp
using NewLife.Imaging;

var frame = ImageFrame.Create(640, 480, PixelFormat.Rgb24);
var row = frame.GetRowSpan(0);
row[0] = 255;
Console.WriteLine(ImageInfo.From(frame));

// JPEG, PNG, GIF, BMP, TIFF, WebP, ICO, QOI 또는 PNM 파일 디코딩
var photo = NewLife.Imaging.Codecs.ImageCodecs.Decode(File.ReadAllBytes("photo.jpg"));

// 로그인 페이지용 캡차 생성
var captcha = NewLife.Imaging.Drawing.CaptchaGenerator.Generate();
File.WriteAllBytes("captcha.png", captcha.ToPng());

// 상태 기반 2D 렌더링 캔버스로 도형, 그라데이션, 이미지, 텍스트를 그립니다(네이티브 의존성 없음)
var canvas = new NewLife.Imaging.Rendering.RenderCanvas(photo);
canvas.FillRect(16, 16, 220, 96, new NewLife.Imaging.Rendering.RenderPaint { Color = ImageColor.FromArgb(160, 0, 0, 0) });
```

대상 프레임워크: `net45`, `netstandard2.0`, `netstandard2.1`, `net8.0`, `net8.0-windows10.0.19041.0`.

## 기능

픽셀 모델, 코덱 계약, 픽셀 처리, 그리기 기본 요소, 상태 기반 2D 렌더링 엔진과 순수 관리형 코덱을 제공합니다. JPEG, PNG, GIF, BMP, ICO, QOI, PNM, TIFF(baseline, Deflate/LZW/PackBits, 8/16/32비트 부동 소수점, CMYK)가 메인 패키지에서 인코딩과 디코딩을 수행합니다. WebP는 VP8L 무손실 인코딩/디코딩, 알파를 포함한 VP8 손실 키프레임 인코딩/디코딩, VP8/VP8L 애니메이션을 지원하고, JPEG는 CMYK 인코딩/디코딩을 지원합니다. GIF, ICO, TIFF, WebP, APNG는 다중 프레임 읽기/쓰기를 지원합니다. 메타데이터는 EXIF/XMP/IPTC/ICC 원시 블록, EXIF/IPTC/XMP 공통 태그 모델, 방향, DPI, PNG 텍스트 청크, JPEG 주석을 다룹니다. OpenCL 및 nvJPEG 선택적 가속은 런타임에 감지되며 사용할 수 없으면 관리형 경로로 대체됩니다. TGA 및 Radiance HDR 코덱, OpenEXR 디코딩, PSD/PSB 평면 읽기/쓰기도 메인 패키지에 포함됩니다. HEIC 인코딩/디코딩은 타사 코덱 패키지 없이 리포지토리 내 순수 관리형 HEVC 인트라 코덱(Main/Main 10, 4:2:0 및 모노크롬, 그리드, 알파, 디블로킹, SAO, WPP)입니다. JBIG2 디코딩은 독립 구현으로 메인 패키지에 포함되어 있습니다. JPEG 2000은 메인 패키지에서 순수 관리형으로 인코딩/디코딩합니다(JP2/J2K, 5/3 무손실 및 9/7 손실, 8/16비트). JPEG XL 인코딩과 모듈형 무손실 디코딩은 메인 패키지의 순수 관리형 구현(단일 프레임, 그레이스케일/RGB/알파, 8/16비트, LZ77, 가중 예측기, 팔레트, RCT, Squeeze, 다중 그룹, libjxl과 픽셀 단위 대조 검증)이며, VarDCT와 애니메이션은 시스템 libjxl로 대체됩니다. AVIF 디코딩은 AV1 인트라 정지 이미지의 순수 관리형 구현으로 시스템 라이브러리(WIC/ImageIO/libheif)를 대체 수단으로 사용하며, AVIF 인코딩은 런타임에 감지된 시스템 libheif를 사용하고 순수 관리형 AVIF 인코딩은 보류 중입니다. PNG는 `IImageStreamingEncoder`를 통한 실제 행 단위 스트리밍 인코딩도 지원합니다.

## 성능

벤치마크는 기본 경로에서 `NewLife`를 경쟁 제품과 비교합니다. i9-10900K에서 256² 사진 코퍼스는 PNG 디코딩 0.66 ms, JPEG 디코딩 1.21 ms, PNG 인코딩 2.55 ms, JPEG 인코딩 0.96 ms입니다. 선택적 가속 경로는 별도로 검증하며 기본 성능 비교에는 포함하지 않습니다. 전체 표는 [성능 테스트](Doc/性能测试.md)와 [경쟁 분석](Doc/竞品分析.md)을 참조하세요.

<details>
<summary><b>이미지 코덱</b></summary>

| 기능 | 제공 가치 |
| --- | --- |
| 이미지 프레임 모델 | 모든 NewLife 라이브러리가 공유하는 단일 평면 버퍼, 픽셀 형식, 스트라이드 규칙 |
| 픽셀 형식 | 8비트 Gray/RGB/BGR/RGBA/BGRA, 16비트 Gray/RGB/RGBA, 부동 소수점 Gray/RGB/RGBA, CMYK32와 명시적 바이트 레이아웃 |
| 코덱 계약 | `IImageDecoder` / `IImageEncoder`과 스레드 안전한 `ImageCodecs` 레지스트리로 확장자 및 매직 바이트 조회 |
| JPEG, PNG, GIF, BMP, ICO, QOI, PNM | 순수 관리형 인코딩 및 디코딩 |
| WebP, TIFF | 순수 관리형 인코딩/디코딩: VP8L 무손실, 알파를 포함한 VP8 손실 키프레임, 애니메이션, TIFF는 Deflate/LZW/PackBits·8/16/32비트·다중 프레임 |
| PSD/PSB | 순수 관리형 평면 인코딩/디코딩: 8비트 RGB/그레이스케일/CMYK/인덱스 컬러 병합 이미지(비압축 또는 RLE)를 읽고 평면 RGB/그레이스케일 PSD를 쓰기; 레이어와 마스크는 파싱하지 않음 |
| TGA, HDR, EXR | TGA 및 Radiance HDR 인코딩/디코딩; OpenEXR 스캔라인 디코딩(half/float 채널, NONE/RLE/ZIP) |
| 선택적 nvJPEG | CUDA 12.x가 있으면 nvJPEG로 디코딩하고 없으면 관리형 디코더로 대체 |
| 형식 판별 | `FindByData`로 모든 지원 형식의 매직 바이트 판별 |

</details>

<details>
<summary><b>이미지 처리</b></summary>

현재 구현됨: 픽셀 형식 변환, 최근접·쌍선형·쌍삼차·영역 평균 크기 조정, 자르기와 캔버스 확장, 직각 및 임의 각도 회전, 뒤집기, 밝기·대비·감마·채도·채널 조정, 그레이스케일과 Otsu 이진화, 컨볼루션(블러·가우시안·샤프·Sobel), 프리멀티플라이와 Porter-Duff 합성, 히스토그램·자동 레벨·평활화, 팔레트 양자화와 디더링, 선택적 OpenCL 가우시안 블러.

| 기능 | 제공 가치 |
| --- | --- |
| 픽셀 형식 변환 | 모델을 벗어나지 않고 RGB, BGR, RGBA, BGRA, 그레이스케일 간 변환 |
| 크기 조정 및 자르기 | 최근접 이웃, 쌍선형, 쌍삼차, 영역 평균; 사각형 자르기와 캔버스 확장 |
| 회전 및 뒤집기 | 직각 무손실 경로와 임의 각도 회전 |
| 색상 조정 | 채널별 밝기, 대비, 채도, 감마 |
| 그레이스케일 및 임계값 | 가중 그레이스케일, 고정 임계값, Otsu 이진화 |
| 컨볼루션 | 평균/가우시안 블러, 샤프닝, Sobel 가장자리 검출 |
| 알파 합성 | 사전 곱셈, 역 곱셈, 일반적인 Porter-Duff 모드 |
| 히스토그램 및 양자화 | 자동 레벨, 평활화, 팔레트 양자화, 디더링 |
| OpenCL 가속 | net8.0+에서 선택적 OpenCL 가우시안 블러, 실패 시 자동 CPU 대체 |

</details>

<details>
<summary><b>그리기 기본 요소</b></summary>

현재 구현됨: 캔버스 지우기와 채우기, Bresenham 직선, 사각형, 앤티앨리어싱 도형, 비트맵 글리프, 글리프 변환, 캡차, 그라데이션, 최소 경로 채우기, 파형 왜곡.

| 기능 | 제공 가치 |
| --- | --- |
| 기본 도형 | 프레임에 직접 그리는 직선, 사각형, 원, 타원, 다각형 |
| 앤티앨리어싱 | 선과 다각형 가장자리의 커버리지 기반 혼합 |
| 비트맵 텍스트 | 내장 8x8 ASCII 비트맵 글꼴, 확대/축소(예: 8x16 출력)와 전경/배경색 지원 |
| 이미지 합성 | 블리팅, 확대 그리기, 알파 블렌드, 불투명 덮어쓰기 |
| 캡차 이미지 | 무작위 문자에 방해선과 잡음 점을 더해 관리자 로그인 페이지에 바로 사용 |
| 클리핑 및 마스크 | 사각형 클립 영역과 단일 채널 마스크 |
| 그라데이션 | 여러 색상 지점을 가진 선형 및 방사형 그라데이션 |

</details>

<details>
<summary><b>2D 렌더링 엔진</b></summary>

픽셀 모델 위에 상태 기반 CPU 래스터 캔버스를 제공합니다: 페인트, 변환·클립 상태 스택, 선폭 스트로크, 셰이더, 블렌드 모드, 텍스트 레이아웃. 순수 관리형이며 AOT 친화적입니다. SkiaSharp 호환 계층, GPU 백엔드, SVG/PDF 파싱은 하지 않습니다.

| 기능 | 제공 가치 |
| --- | --- |
| 렌더링 캔버스 | `RenderCanvas`의 Save/Restore, 이동/확대/회전/전단/행렬 연결, 사각형·경로 클립 |
| 페인트 모델 | `RenderPaint`로 색상, 불투명도, 채우기/스트로크, 선폭, 선 끝, 연결, 점선, 셰이더, 블렌드 모드를 통일 |
| 스트로크 세부 | 선폭, 버트/라운드/스퀘어 끝, 마이터/라운드/베벨 연결, 점선, 사각형·타원·직선 도우미 |
| 셰이더 | 단색, 선형/방사형/스윕 그라데이션(Clamp/Repeat/Mirror), 이미지 타일 |
| 블렌드 모드 | Porter-Duff 13종, 분리 가능 11종, 분리 불가능 4종(W3C 합성 규칙) |
| 이미지 그리기 | 아핀 행렬 또는 대상 사각형, 최근접/양선형 샘플링 |
| 텍스트 | `RenderFont`/`RenderFontCollection` 코드 포인트 폴백, 진행 폭과 kern 자간, 줄바꿈/정렬, 채우기 또는 스트로크 텍스트 |
| 애니메이션 | `GifRenderWriter`가 순수 관리형 GIF 인코더를 재사용해 프레임 단위로 출력 |

</details>

<details>
<summary><b>메타데이터</b></summary>

| 기능 | 제공 가치 |
| --- | --- |
| EXIF | 카메라, 시간, 노출, GPS 태그 읽기/쓰기 |
| ICC 프로필 | PNG/JPEG/TIFF/WebP에서 원시 ICC 프로필을 읽고 PNG/JPEG/WebP 인코딩 시 삽입; 색상 관리는 범위 밖 |
| DPI 및 물리 크기 | 가로/세로 해상도(DPI, 인치 기준) |
| 방향 | EXIF 방향을 읽어 픽셀 자동 회전 |
| 애니메이션 정보 | GIF와 WebP의 프레임 지연과 반복 횟수; GIF 처리 방법은 디코딩 시 적용 |
| 텍스트 청크 | PNG tEXt/zTXt/iTXt 읽기, tEXt와 iTXt(XMP) 쓰기; JPEG COM 읽기/쓰기 |

</details>

<details>
<summary><b>어댑터</b></summary>

| 기능 | 제공 가치 |
| --- | --- |
| System.Drawing | Windows 전용 레거시 코드를 위한 `Bitmap` ↔ `ImageFrame` 브리지 |
| WinUI 3 | `SoftwareBitmap` 기반 UI 비트맵 브리지; WPF와 Avalonia 브리지는 범위 밖 |
| HEIC, AVIF, JPEG 2000 | HEIC 인코딩/디코딩은 리포지토리 내 HEVC 인트라 코덱(8/10비트, 알파, 그리드, 썸네일, ICC/EXIF/XMP, ISO 게인 맵)입니다. AVIF 디코딩은 AV1 인트라 정지 이미지의 순수 관리형 구현으로 시스템 libheif를 대체 수단으로 사용하며, AVIF 인코딩은 시스템 libheif를 사용합니다. JPEG 2000은 메인 패키지의 순수 관리형 인코딩/디코딩(JP2/J2K, 5/3 및 9/7, 8/16비트)에 시스템 OpenJPEG를 대체 수단으로 사용합니다. JBIG2 디코딩은 메인 패키지에 포함되어 있습니다 |
| AVIF, JPEG XL | AVIF 디코딩은 AV1 인트라 정지 이미지의 순수 관리형 구현으로 시스템 libheif/WIC를 대체 수단으로 사용하고 인코딩은 시스템 libheif를 사용합니다. JPEG XL 인코딩/디코딩은 기본적으로 순수 관리형(단일 프레임 모듈형 무손실)이며 VarDCT와 애니메이션은 시스템 libjxl로 대체됩니다. 애니메이션 인코딩은 미구현 |
| SkiaSharp | 기존 Skia 스택을 위한 `SKBitmap`, `SKImage` 브리지 |
| 네이티브 코덱 | `NewLife.Imaging.Native`가 시스템 libjpeg-turbo/libpng/libwebp/libwebpdemux/libtiff를 `NativeCodecs.RegisterNative()`로 등록하며 애니메이션 WebP 디코딩을 포함합니다. RID 바이너리는 동봉하지 않으며 시스템에 설치해야 합니다 |
| 내장 코덱 | JPEG, PNG, GIF, BMP, TIFF, WebP, PSD/PSB, TGA, HDR, EXR, ICO, QOI, PNM, HEIC, JPEG 2000, JPEG XL의 인코딩/디코딩과 AVIF, JBIG2의 디코딩이 메인 패키지에 포함되며 네이티브 코덱 종속성이 없습니다 |
| VideoFrame | NewLife.Video 리포지토리에서 구현된 비디오 프레임 어댑터 |
| Office, Cube, Vision | 문서, 관리 사이트, 비전 파이프라인이 공유하는 픽셀 모델 |

</details>

## 생태계 지도

NewLife는 독립적으로 버전이 관리되는 오픈소스 프로젝트의 계층형 생태계입니다. 아래 지도는 모든 NewLife 리포지토리에서 그대로 동일하게 공유되며, 각 프로젝트는 코드 리포지토리와 기본 NuGet 패키지로 연결됩니다.

| 프로젝트 | 한 줄 소개 | 다운로드 |
| --- | --- | --- |
| **기반** | | |
| [NewLife.Core](https://github.com/NewLifeX/X) | 로깅, 구성, 캐시, 네트워크, 직렬화, 스케줄링, APM 추적. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Core?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Core) |
| [NewLife.XCode](https://github.com/NewLifeX/NewLife.XCode) | 데이터 미들웨어: 단일 테이블 수백억 건, 자동 분할 테이블, 읽기/쓰기 분리, 10여 종 데이터베이스 지원. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.XCode?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.XCode) |
| [NewLife.Net](https://github.com/NewLifeX/NewLife.Net) | 고성능 네트워크 라이브러리: 단일 노드 177만 pps, 14.5 Gbps(TCP 1KB, 2026-10 실측), 400만 Tcp 장기 연결. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Net?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Net) |
| [NewLife.Remoting](https://github.com/NewLifeX/NewLife.Remoting) | CS 애플리케이션과 IoT 장치를 위한 프로토콜 통신 및 RPC 프레임워크. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Remoting?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Remoting) |
| [NewLife.Agent](https://github.com/NewLifeX/NewLife.Agent) | .NET 애플리케이션을 운영체제 데몬으로 설치: Windows 서비스와 Linux systemd. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Agent?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Agent) |
| [NewLife.Templates](https://github.com/NewLifeX/NewLife.Zero) | 콘솔, Web, API, 서비스, 데이터, IoT용 `dotnet new` 프로젝트 템플릿. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Templates?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Templates) |
| **데이터 및 메시징** | | |
| [NewLife.Redis](https://github.com/NewLifeX/NewLife.Redis) | Redis 클라이언트: 마이크로초 수준 지연, 백만 수준 처리량, 메시지 큐 내장. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Redis?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Redis) |
| [NewLife.RocketMQ](https://github.com/NewLifeX/NewLife.RocketMQ) | Apache RocketMQ와 알리바바 클라우드 메시지 큐를 지원하는 순수 관리형 RocketMQ 클라이언트. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.RocketMQ?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.RocketMQ) |
| [NewLife.MQTT](https://github.com/NewLifeX/NewLife.MQTT) | MQTT 클라이언트와 서버, 알리바바 클라우드 IoT 연결 포함. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.MQTT?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.MQTT) |
| [NewLife.NovaDb](https://github.com/NewLifeX/NewLife.NovaDb) | C# 하이브리드 데이터베이스: 임베디드/네트워크 두 모드, 관계형, 시계열, 메시지 큐, KV를 하나로. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.NovaDb?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.NovaDb) |
| [NewLife.MySql](https://github.com/NewLifeX/NewLife.MySql) | NewLife 데이터 스택 위에 구축한 MySql 드라이버와 도우미 계층. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.MySql?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.MySql) |
| [NewLife.TDengine](https://github.com/NewLifeX/NewLife.TDengine) | REST, WebSocket, 네이티브 RPC를 지원하는 순수 관리형 TDengine ADO.NET 드라이버입니다. 네이티브 의존성이 없습니다. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.TDengine?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.TDengine) |
| [NewLife.Presto](https://github.com/NewLifeX/NewLife.Presto) | 서드파티 의존성 없이 XCode ORM과 연동되는 순수 C# Presto/Trino ADO.NET 드라이버입니다. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Presto?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Presto) |
| **Web 및 분산** | | |
| [NewLife.Cube](https://github.com/NewLifeX/NewLife.Cube) | 빠른 관리 플랫폼 프레임워크: 권한, SSO, OAuth 서버, CRUD 스캐폴딩. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Cube?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Cube) |
| [NewLife.Cube.React](https://github.com/NewLifeX/NewLife.Cube.React) | Cube 프런트엔드 분리 예제입니다. WebAPI 백엔드 + Swagger와 React/Vue/Blazor 클라이언트를 제공합니다. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Cube.React?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Cube.React) |
| [Stardust](https://github.com/NewLifeX/Stardust) | 분산 서비스 플랫폼: 노드 관리, APM, 구성 센터, 등록 센터, 배포 센터. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Stardust?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Stardust) |
| [AntJob](https://github.com/NewLifeX/AntJob) | 샤딩, 재시도, 백필을 지원하는 분산 작업 및 실시간 데이터 스케줄링 플랫폼. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.AntJob?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.AntJob) |
| **AI 및 비전** | | |
| [NewLife.AI](https://github.com/NewLifeX/NewLife.AI) | 46개 LLM 공급자를 통합 연결하는 클라이언트와 바로 사용할 수 있는 ChatAI 웹 채팅 애플리케이션. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.AI?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.AI) |
| [NewLife.Imaging](https://github.com/NewLifeX/NewLife.Imaging) | 순수 관리형 이미징 기반 라이브러리입니다. 픽셀 모델, 코덱 계약, 그리기, 메타데이터를 제공하며 네이티브 의존성이 없습니다. | — |
| [NewLife.Vision](https://github.com/NewLifeX/NewLife.Vision) | OCR, 바코드, 객체 감지, 얼굴 인식을 NewLife.Imaging 위에 구축하는 비전 알고리즘 라이브러리입니다. | — |
| [NewLife.ML](https://github.com/NewLifeX/NewLife.ML) | .NET용 표 형식 머신러닝입니다. 데이터베이스 테이블과 Excel 시트를 배포 가능한 예측·분류 모델로 바꿉니다. | — |
| **산업 및 IoT** | | |
| [NewLife.IoT](https://github.com/NewLifeX/NewLife.IoT) | 프로토콜 계약과 장치 추상을 정의하는 IoT 표준 라이브러리. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.IoT?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.IoT) |
| [NewLife.Modbus](https://github.com/NewLifeX/NewLife.Modbus) | NewLife.IoT 기반으로 구현한 Modbus TCP/RTU/ASCII. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Modbus?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Modbus) |
| [NewLife.Siemens](https://github.com/NewLifeX/NewLife.Siemens) | NewLife.IoT 기반으로 구현한 지멘스 PLC 프로토콜. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Siemens?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Siemens) |
| [NewLife.Omron](https://github.com/NewLifeX/NewLife.Omron) | NewLife.IoT 기반으로 구현한 오므론 PLC 프로토콜. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Omron?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Omron) |
| [NewLife.Melsec](https://github.com/NewLifeX/NewLife.Melsec) | NewLife.IoT 기반으로 구현한 미쓰비시 Melsec PLC 프로토콜. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Melsec?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Melsec) |
| [NewLife.Schneider](https://github.com/NewLifeX/NewLife.Schneider) | Modbus TCP 기반 슈나이더 PLC 통신 드라이버입니다. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Schneider?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Schneider) |
| [NewLife.OPC](https://github.com/NewLifeX/NewLife.OPC) | 산업 데이터 수집용 OPC 클라이언트. | — |
| [NewLife.BACnet](https://github.com/NewLifeX/NewLife.BACnet) | BACnet 빌딩 자동화 프로토콜 스택. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.BACnet?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.BACnet) |
| [NewLife.LoRa](https://github.com/NewLifeX/NewLife.LoRa) | 초저전력 장거리 IoT 통신 프로토콜 LoRaWAN입니다. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.LoRa?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.LoRa) |
| [ZeroIoT](https://github.com/NewLifeX/ZeroIoT) | 게이트웨이와 장치 관리를 갖춘 경량 오픈소스 IoT 플랫폼. | — |
| **차량 텔레매틱스** | | |
| [NewLife.JT808](https://github.com/NewLifeX/NewLife.JT808) | JT/T 808 차량 위치 프로토콜: 70개 이상 메시지 본문, 2011/2013/2019 지원. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT808?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT808) |
| [NewLife.JT809](https://github.com/NewLifeX/NewLife.JT809) | 운송 관리 부서를 위한 JT/T 809 플랫폼 간 프로토콜. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT809?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT809) |
| [NewLife.JT1078](https://github.com/NewLifeX/NewLife.JT1078) | JT/T 1078 차량용 비디오: RTP 파싱, FLV/fMP4 리먹싱, 라이브 스트리밍. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT1078?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT1078) |
| **도메인 컴포넌트** | | |
| [NewLife.Office](https://github.com/NewLifeX/NewLife.Office) | Excel, Word, PPT, PDF 등 15개 이상 문서 형식을 하나의 패키지로. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Office?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Office) |
| [NewLife.Audio](https://github.com/NewLifeX/NewLife.Audio) | 크로스 플랫폼 오디오: 코덱, 장치 IO, DSP, 컨테이너, 스트리밍. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Audio?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Audio) |
| [NewLife.Video](https://github.com/NewLifeX/NewLife.Video) | 비디오 코덱, 컨테이너 형식, 프레임 처리, 스트리밍. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Video?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Video) |
| [NewLife.Map](https://github.com/NewLifeX/NewLife.Map) | 바이두/고덕/텐센트/톈디투 지도 통합 인터페이스, 지오코딩과 좌표 변환 지원. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Map?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Map) |
| [NewLife.IP](https://github.com/NewLifeX/NewLife.IP) | IPv4 위치 정보: 오프라인 메모리 매핑 데이터베이스와 온라인 API 이중 소스. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.IP?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.IP) |
| [NewLife.Holiday](https://github.com/NewLifeX/NewLife.Holiday) | 중국 공휴일과 대체 근무일을 판별하는 라이브러리입니다. 연도별 공휴일 데이터와 음력 명절을 지원하며 완전히 오프라인으로 동작합니다. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Holiday?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Holiday) |
| **도구 및 제품** | | |
| [CrazyCoder](https://github.com/NewLifeX/XCoder) | 개발자 도구 모음: 네트워크, 시리얼 포트, 암호화, 정규식, Modbus, MQTT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.XCoder?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.XCoder) |
| [NewLife.UnitTest](https://github.com/NewLifeX/NewLife.UnitTest) | 단위 테스트 확장 라이브러리입니다. 테스트 기본 클래스, 데이터 기반 테스트, 의존성 주입 도우미를 제공합니다. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.UnitTest?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.UnitTest) |
| [GitCandy](https://github.com/NewLifeX/GitCandy) | 셀프 호스팅 Git 소스 코드 관리 시스템. | — |
| [LuckyClover](https://github.com/NewLifeX/LuckyClover) | 구버전 호스트에서 시작할 때 일치하는 .NET 런타임을 자동으로 설치합니다. | — |

> 배지는 각 프로젝트의 기본 패키지를 나타냅니다. 테마, 확장, 위성 패키지는 해당 NuGet 페이지에서 확인하세요. 여기에 나열하지 않은 30여 개 패키지(FTP, Office 확장, 각종 프로토콜 드라이버 등)는 [NewLifeX 조직](https://github.com/NewLifeX)과 [newlifex.com](https://newlifex.com)에서 확인할 수 있습니다.

## 문서

| 문서 | 설명 |
| --- | --- |
| [요구 사항](Doc/需求文档.md) | 비전, 핵심 목표, 모듈 분할 |
| [기능 목록](Doc/模块清单.md) | 구현, 테스트, 문서 상태 |
| [형식 지원 매트릭스](Doc/格式支持矩阵.md) | 형식별 인코딩/디코딩, 관리/시스템 경로, 선택적 nvJPEG 및 플랫폼 전제 조건 |
| [아키텍처](Doc/架构设计.md) | 구조, 경계, 주요 설계 결정 |
| [호환성 테스트](Doc/功能与兼容性测试.md) | 7대 실기 매트릭스, 인증, 경쟁사 비교, 선택적 가속 감지 |
| [성능](Doc/性能测试.md) | 벤치마크 방법과 라운드별 최적화 기록 |
| [경쟁 분석](Doc/竞品分析.md) | 주요 .NET 이미지 라이브러리와 비교 |
| [시나리오 가이드](Doc/常用场景指南.md) | 크기 조정, 변환, 압축, 썸네일, 메타데이터, 텍스트 레시피 |
| [변경 기록](Doc/ChangeLog.md) | 버전 기록 |
| [그래픽스 및 UI 튜토리얼](https://github.com/NewLifeX/NewLife.UI/blob/master/Doc/图形与UI教程.md) | 10단계 그래픽 파이프라인과 이미징 커널이 UI 프레임워크를 지원하는 방식 |
| [예제](Samples/ImagingDemo) | 실행 가능한 콘솔 예제 |

## 기여

이슈와 풀 리퀘스트를 환영합니다. 제출 전에 CI와 동일한 검사를 실행하세요:

```bash
dotnet build -c Release
dotnet test -c Release
pwsh -File Tools/Scripts/check-readmes.ps1
```

## 라이선스

[MIT 라이선스](LICENSE)
