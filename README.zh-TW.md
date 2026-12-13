# NewLife.Imaging - 純受控影像與 2D 繪圖庫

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
🌐 [English](README.md) | [简体中文](README.zh-CN.md) | [Español](README.es.md) | [Deutsch](README.de.md) | [日本語](README.ja.md) | [Français](README.fr.md) | [Português](README.pt.md) | [Русский](README.ru.md) | [한국어](README.ko.md) | [العربية](README.ar.md)
<!-- lang:end -->

> 本翻譯可能落後，以 [English README](README.md) 為準。

純受控 .NET 影像與 2D 繪圖庫：JPEG、PNG、GIF、BMP、ICO、QOI、PNM、TGA、HDR、EXR、PSD 編解碼，像素處理、繪製基本元件、具狀態 2D 繪圖與最小向量填滿、中繼資料，預設零原生相依性。繪圖堆疊（光柵化器、繪製基本元件、文字排版、合成與髒區域）以可重用的繪圖核心形式提供；在其上建立項目樹、版面配置與控制項的介面框架，位於獨立倉庫 [NewLife.UI](https://github.com/NewLifeX/NewLife.UI)。

原始碼：https://github.com/NewLifeX/NewLife.Imaging  
NuGet：`NewLife.Imaging`

## 快速開始

```bash
dotnet add package NewLife.Imaging
```

```csharp
using NewLife.Imaging;

var frame = ImageFrame.Create(640, 480, PixelFormat.Rgb24);
var row = frame.GetRowSpan(0);
row[0] = 255;
Console.WriteLine(ImageInfo.From(frame));

// 解碼 JPEG、PNG、GIF、BMP、TIFF、WebP、ICO、QOI 或 PNM 檔案
var photo = NewLife.Imaging.Codecs.ImageCodecs.Decode(File.ReadAllBytes("photo.jpg"));

// 產生登入頁驗證碼
var captcha = NewLife.Imaging.Drawing.CaptchaGenerator.Generate();
File.WriteAllBytes("captcha.png", captcha.ToPng());

// 用具狀態 2D 繪圖畫布畫圖形、漸層、圖片與文字，不引入任何原生相依
var canvas = new NewLife.Imaging.Rendering.RenderCanvas(photo);
canvas.FillRect(16, 16, 220, 96, new NewLife.Imaging.Rendering.RenderPaint { Color = ImageColor.FromArgb(160, 0, 0, 0) });
```

目標框架：`net45`、`netstandard2.0`、`netstandard2.1`、`net8.0`、`net8.0-windows10.0.19041.0`。

## 功能特色

已實作像素模型、編解碼契約、像素處理、繪製基本元件、具狀態 2D 繪圖引擎與純受控編解碼器。JPEG、PNG、GIF、BMP、ICO、QOI、PNM 與 TIFF（baseline、Deflate/LZW/PackBits、8/16/32 位元浮點、CMYK）在主套件內完成編碼與解碼；JPEG 支援 CMYK，GIF、ICO、TIFF、WebP 與 APNG 支援多影格讀寫。中繼資料涵蓋 EXIF/XMP/IPTC/ICC 原始區塊、EXIF/IPTC/XMP 常用標籤模型、方向、DPI、PNG 文字區塊與 JPEG 註解。OpenCL 與 nvJPEG 選用加速會在執行時偵測，無法使用時回退受控路徑。TGA 與 Radiance HDR 編解碼、OpenEXR 解碼與 PSD/PSB 扁平讀寫也在主套件內。HEIC 編解碼為主套件內自研的純受控 HEVC 幀內編解碼器（Main/Main 10、4:2:0 與單色、grid、Alpha、去區塊濾波、SAO、WPP），不依賴任何第三方編解碼套件；JBIG2 解碼已併入主套件（獨立實作）；JPEG 2000 由主套件純受控編解碼（JP2/J2K、5/3 無損與 9/7 有損、8/16 位元）；JPEG XL 編碼與模組化無損解碼由主套件純受控實作（單影格、灰階/RGB/Alpha、8/16 位元、LZ77、加權預測器、調色盤、RCT、Squeeze、多組，已與 libjxl 逐像素對拍），VarDCT 與動畫回退系統 libjxl；AVIF 解碼為主套件純受控的 AV1 幀內靜態圖解碼，系統程式庫（WIC/ImageIO/libheif）兜底，AVIF 編碼走執行時偵測的系統 libheif，純受控 AVIF 編碼暫緩。PNG 另支援 `IImageStreamingEncoder` 的逐行真串流編碼。

## 效能

基準測試在預設路徑上對比 `NewLife` 與競品。i9-10900K 上，256² 照片語料 PNG 解碼 0.66 ms、JPEG 解碼 1.21 ms，PNG 編碼 2.55 ms、JPEG 編碼 0.96 ms。選用加速路徑單獨驗證，不納入預設效能比較。完整表格見[效能測試](Doc/性能测试.md)與[競品分析](Doc/竞品分析.md)。

<details>
<summary><b>影像編解碼</b></summary>

| 能力 | 帶來的價值 |
| --- | --- |
| 影像影格模型 | 單一扁平緩衝區、一種像素格式、一套行距約定，所有 NewLife 程式庫共用 |
| 像素格式 | Gray8、Rgb24、Bgr24、Rgba32、Bgra32，位元組配置明確 |
| 編解碼契約 | `IImageDecoder` / `IImageEncoder` 與執行緒安全的 `ImageCodecs` 登錄表，支援副檔名與魔術數字查找 |
| JPEG、PNG、GIF、BMP、ICO、QOI、PNM、TIFF | 純受控編碼與解碼；JPEG CMYK、TIFF 8/16/32 位元浮點與 Deflate/LZW/PackBits；GIF/ICO/TIFF/APNG 支援多影格 |
| WebP、TIFF | 純受控編碼與解碼：VP8L 無損、VP8 有損編解碼與動畫；TIFF 支援 Deflate/LZW/PackBits、8/16/32 位元與多頁 |
| 選用 nvJPEG | 偵測到 CUDA 12.x 時以 nvJPEG 解碼，否則回退受控解碼器 |
| 格式識別 | 透過 `FindByData` 對全部支援格式做魔術數字識別 |

</details>

<details>
<summary><b>影像處理</b></summary>

已實作：像素格式轉換；最近鄰、雙線性、雙三次與面積平均縮放；裁剪與畫布擴充；直角與任意角旋轉；翻轉；亮度、對比、伽瑪、飽和度與逐通道調整；灰階化與 Otsu 二值化；卷積（模糊、高斯模糊、銳化、Sobel）；預乘與 Porter-Duff 合成；直方圖、自動色階與等化；調色盤量化與抖動；選用 OpenCL 高斯模糊。

| 能力 | 帶來的價值 |
| --- | --- |
| 像素格式轉換 | 在 RGB、BGR、RGBA、BGRA 與灰階之間轉換，不離開統一模型 |
| 縮放與裁剪 | 最近鄰、雙線性、雙三次與面積平均；矩形裁剪與畫布擴充 |
| 旋轉與翻轉 | 直角旋轉走無損快速路徑，另支援任意角旋轉 |
| 色彩調整 | 依通道設定亮度、對比、飽和度與伽瑪 |
| 灰階與閾值 | 加權灰階、固定閾值與 Otsu 二值化 |
| 卷積 | 均值/高斯模糊、銳化與 Sobel 邊緣偵測 |
| Alpha 合成 | 預乘、反預乘與常用 Porter-Duff 模式 |
| 直方圖與量化 | 自動色階、等化、調色盤量化與抖動 |
| OpenCL 加速 | net8.0+ 選用 OpenCL 高斯模糊，失敗時自動回退 CPU |

</details>

<details>
<summary><b>繪製基本元件</b></summary>

已實作：畫布清除與填滿、Bresenham 直線、矩形、反鋸齒圖形、點陣字形、字形變換、驗證碼、漸層、最小路徑填滿與波形扭曲。

| 能力 | 帶來的價值 |
| --- | --- |
| 基本圖形 | 直接畫在影像影格上的直線、矩形、圓、橢圓與多邊形 |
| 反鋸齒 | 依覆蓋率混合線條與多邊形邊緣 |
| 點陣字型 | 內建 8x8 ASCII 點陣字型，支援縮放（如 8x16 輸出）與前景/背景色 |
| 影像合成 | 區塊傳送、縮放繪製、Alpha 混合與不透明覆蓋 |
| 驗證碼 | 隨機字元疊加干擾線與雜訊點，可直接用於後台登入頁 |
| 裁剪與遮罩 | 矩形裁剪區與單通道遮罩 |
| 漸層 | 支援多色停駐點的線性與徑向漸層 |

</details>

<details>
<summary><b>2D 繪圖引擎</b></summary>

在像素模型之上提供具狀態的 CPU 光柵畫布：畫筆、變換與裁剪狀態堆疊、帶線寬描邊、著色器、混合模式與文字排版。純受控、對 AOT 友善；不做 SkiaSharp 相容層、GPU 後端與 SVG/PDF 解析。

| 能力 | 帶來的價值 |
| --- | --- |
| 繪圖畫布 | `RenderCanvas` 支援 Save/Restore、平移/縮放/旋轉/錯切/矩陣串接與矩形/路徑裁剪 |
| 畫筆模型 | `RenderPaint` 統一顏色、不透明度、填滿/描邊、線寬、線帽、拐角、虛線、著色器與混合模式 |
| 描邊細節 | 線寬、平頭/圓頭/方頭、尖角/圓角/斜切與虛線，另有矩形、橢圓與直線便捷方法 |
| 著色器 | 純色、線性/徑向/掃掠漸層（Clamp/Repeat/Mirror）與圖片平鋪 |
| 混合模式 | 13 種 Porter-Duff、11 種可分離與 4 種不可分離模式，遵循 W3C 合成規範 |
| 圖片繪製 | 仿射矩陣或目標矩形，最近鄰/雙線性取樣 |
| 文字 | `RenderFont`/`RenderFontCollection` 依碼點回退、步進寬度與 kern 字距、換行對齊、填滿或描邊文字 |
| 動畫 | `GifRenderWriter` 重用純受控 GIF 編碼器逐格輸出動畫 |

</details>

<details>
<summary><b>中繼資料</b></summary>

| 能力 | 帶來的價值 |
| --- | --- |
| EXIF | 讀寫相機、時間、曝光與 GPS 標籤 |
| ICC 設定檔 | 讀取 PNG/JPEG/TIFF/WebP 原始 ICC 設定，編碼時嵌入 PNG/JPEG/WebP；不做色彩管理 |
| DPI 與實體尺寸 | 水平與垂直解析度（DPI，換算為英吋） |
| 方向 | 讀取 EXIF 方向並自動旋正像素 |
| 動畫資訊 | GIF 與 WebP 的影格延遲與循環次數；GIF 處置方式在解碼時套用 |
| 文字區塊 | 讀取 PNG tEXt/zTXt/iTXt；寫入 tEXt 與 iTXt（XMP）；JPEG COM 讀寫 |

</details>

<details>
<summary><b>配接器</b></summary>

| 能力 | 帶來的價值 |
| --- | --- |
| System.Drawing | 面向 Windows 舊程式的 `Bitmap` 與 `ImageFrame` 互轉 |
| WinUI 3 | 經 `SoftwareBitmap` 的 UI 點陣圖互轉；WPF 與 Avalonia 的橋接不在範圍內 |
| HEIC、AVIF、JPEG 2000 | HEIC 編解碼為主套件內自研 HEVC 幀內編解碼器（8/10 位元、Alpha、grid、縮圖、ICC/EXIF/XMP、ISO 增益圖）；AVIF 解碼為主套件純受控的 AV1 幀內靜態圖解碼，系統 libheif 兜底；AVIF 編碼走系統 libheif；JPEG 2000 由主套件純受控編解碼（JP2/J2K、5/3 與 9/7、8/16 位元），並由系統 OpenJPEG 線兜底；JBIG2 解碼已併入主套件 |
| AVIF、JPEG XL | AVIF 解碼為主套件純受控的 AV1 幀內靜態圖解碼，系統 libheif/WIC 兜底，編碼走系統 libheif；JPEG XL 編解碼預設走純受控（單影格模組化無損），VarDCT 與動畫回退系統 libjxl；動畫編碼未實作 |
| SkiaSharp | 面向既有 Skia 技術棧的 `SKBitmap`、`SKImage` 互轉 |
| 原生編解碼 | `NewLife.Imaging.Native` 包裝系統 libjpeg-turbo/libpng/libwebp/libwebpdemux/libtiff，呼叫 `NativeCodecs.RegisterNative()` 註冊，含動畫 WebP 解碼；不隨套件附 RID 二進位，需系統安裝 |
| 內建編解碼器 | JPEG、PNG、GIF、BMP、TIFF、WebP、PSD/PSB、TGA、HDR、EXR、ICO、QOI、PNM、HEIC、JPEG 2000 與 JPEG XL 編解碼，以及 AVIF 與 JBIG2 解碼均在主套件內，無原生編解碼相依性 |
| VideoFrame | 視訊影格配接實作於 NewLife.Video 儲存庫 |
| Office、Cube、Vision | 文件、管理後台與視覺管線共用的像素模型 |

</details>

## 生態版圖

NewLife 生態系按相依分層，各專案獨立版本、獨立發行。下面的版圖在所有 NewLife 儲存庫中逐字一致；每個專案連結到程式碼儲存庫與主 NuGet 套件。

| 專案 | 一句話定位 | 下載量 |
| --- | --- | --- |
| **基礎底座** | | |
| [NewLife.Core](https://github.com/NewLifeX/X) | 日誌、設定、快取、網路、序列化、排程與 APM 追蹤。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Core?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Core) |
| [NewLife.XCode](https://github.com/NewLifeX/NewLife.XCode) | 資料中介層：單表百億級、自動分表、讀寫分離，支援 10 多種資料庫。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.XCode?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.XCode) |
| [NewLife.Net](https://github.com/NewLifeX/NewLife.Net) | 高效能網路庫：單機 177 萬 pps、14.5 Gbps（TCP 1KB，2026-10 實測），400 萬 Tcp 長連線。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Net?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Net) |
| [NewLife.Remoting](https://github.com/NewLifeX/NewLife.Remoting) | 協定通訊與 RPC 框架，面向 CS 應用程式與物聯網裝置。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Remoting?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Remoting) |
| [NewLife.Agent](https://github.com/NewLifeX/NewLife.Agent) | 將 .NET 應用程式安裝為作業系統常駐服務：Windows 服務與 Linux systemd。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Agent?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Agent) |
| [NewLife.Templates](https://github.com/NewLifeX/NewLife.Zero) | `dotnet new` 專案範本：主控台、Web、API、服務、資料與物聯網。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Templates?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Templates) |
| **資料儲存與訊息** | | |
| [NewLife.Redis](https://github.com/NewLifeX/NewLife.Redis) | Redis 用戶端：微秒級延遲、百萬級吞吐，內建訊息佇列。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Redis?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Redis) |
| [NewLife.RocketMQ](https://github.com/NewLifeX/NewLife.RocketMQ) | 純受控 RocketMQ 用戶端，支援 Apache RocketMQ 與阿里雲訊息佇列。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.RocketMQ?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.RocketMQ) |
| [NewLife.MQTT](https://github.com/NewLifeX/NewLife.MQTT) | MQTT 用戶端與服務端，含阿里雲物聯網接入。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.MQTT?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.MQTT) |
| [NewLife.NovaDb](https://github.com/NewLifeX/NewLife.NovaDb) | C# 混合式資料庫：內嵌或網路雙模，關係型、時序、訊息佇列與 KV 於一體。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.NovaDb?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.NovaDb) |
| [NewLife.MySql](https://github.com/NewLifeX/NewLife.MySql) | 建構於 NewLife 資料堆疊之上的 MySql 驅動與輔助層。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.MySql?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.MySql) |
| [NewLife.TDengine](https://github.com/NewLifeX/NewLife.TDengine) | 純託管 TDengine ADO.NET 驅動：REST、WebSocket 與原生 RPC 三種連線方式，零本機相依。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.TDengine?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.TDengine) |
| [NewLife.Presto](https://github.com/NewLifeX/NewLife.Presto) | 純 C# Presto/Trino ADO.NET 驅動，零第三方相依，支援 XCode ORM 整合。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Presto?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Presto) |
| **Web 與分散式** | | |
| [NewLife.Cube](https://github.com/NewLifeX/NewLife.Cube) | 快速後台開發框架：權限、SSO、OAuth 服務端與 CRUD 樣板。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Cube?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Cube) |
| [NewLife.Cube.React](https://github.com/NewLifeX/NewLife.Cube.React) | 魔方前後端分離範例：WebAPI 後端 + Swagger + React/Vue/Blazor 前端。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Cube.React?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Cube.React) |
| [Stardust](https://github.com/NewLifeX/Stardust) | 分散式服務平台：節點管理、APM、設定中心、註冊中心與發佈中心。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Stardust?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Stardust) |
| [AntJob](https://github.com/NewLifeX/AntJob) | 分散式任務與即時資料排程平台，支援分片、重試與回溯補算。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.AntJob?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.AntJob) |
| **AI 與視覺** | | |
| [NewLife.AI](https://github.com/NewLifeX/NewLife.AI) | 統一接入 46 家大模型服務商，附帶開箱即用的 ChatAI Web 對話應用。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.AI?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.AI) |
| [NewLife.Imaging](https://github.com/NewLifeX/NewLife.Imaging) | 純託管影像基礎庫：像素模型、編解碼契約、繪製與中繼資料，零原生相依。 | — |
| [NewLife.Vision](https://github.com/NewLifeX/NewLife.Vision) | 視覺演算法庫：OCR、條碼、目標偵測與人臉辨識，建構於 NewLife.Imaging 之上。 | — |
| [NewLife.ML](https://github.com/NewLifeX/NewLife.ML) | 面向 .NET 的表格機器學習：把資料庫表與 Excel 變成可部署的預測與分類模型。 | — |
| **工業與物聯網** | | |
| [NewLife.IoT](https://github.com/NewLifeX/NewLife.IoT) | 物聯網標準庫，定義通訊協定契約與裝置抽象。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.IoT?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.IoT) |
| [NewLife.Modbus](https://github.com/NewLifeX/NewLife.Modbus) | 建構於 NewLife.IoT 之上的 Modbus TCP/RTU/ASCII 實作。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Modbus?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Modbus) |
| [NewLife.Siemens](https://github.com/NewLifeX/NewLife.Siemens) | 建構於 NewLife.IoT 之上的西門子 PLC 協定。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Siemens?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Siemens) |
| [NewLife.Omron](https://github.com/NewLifeX/NewLife.Omron) | 建構於 NewLife.IoT 之上的歐姆龍 PLC 協定。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Omron?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Omron) |
| [NewLife.Melsec](https://github.com/NewLifeX/NewLife.Melsec) | 建構於 NewLife.IoT 之上的三菱 Melsec PLC 協定。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Melsec?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Melsec) |
| [NewLife.Schneider](https://github.com/NewLifeX/NewLife.Schneider) | 施耐德 PLC 通訊驅動，基於 Modbus TCP。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Schneider?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Schneider) |
| [NewLife.OPC](https://github.com/NewLifeX/NewLife.OPC) | 工業資料存取的 OPC 用戶端。 | — |
| [NewLife.BACnet](https://github.com/NewLifeX/NewLife.BACnet) | BACnet 樓宇自動化協定堆疊。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.BACnet?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.BACnet) |
| [NewLife.LoRa](https://github.com/NewLifeX/NewLife.LoRa) | 超低功耗物聯網遠端通訊協定 LoRaWAN。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.LoRa?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.LoRa) |
| [ZeroIoT](https://github.com/NewLifeX/ZeroIoT) | 開源輕量級物聯網平台，含閘道與裝置管理。 | — |
| **車聯網** | | |
| [NewLife.JT808](https://github.com/NewLifeX/NewLife.JT808) | JT/T 808 車輛定位協定：70+ 訊息體，涵蓋 2011/2013/2019 三個版本。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT808?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT808) |
| [NewLife.JT809](https://github.com/NewLifeX/NewLife.JT809) | JT/T 809 部標平台互聯協定，面向運輸管理部門。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT809?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT809) |
| [NewLife.JT1078](https://github.com/NewLifeX/NewLife.JT1078) | JT/T 1078 車載視訊：RTP 解析、FLV/fMP4 轉封裝與直播推送。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT1078?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT1078) |
| **領域元件** | | |
| [NewLife.Office](https://github.com/NewLifeX/NewLife.Office) | 一個套件涵蓋 Excel、Word、PPT、PDF 等 15+ 文件格式。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Office?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Office) |
| [NewLife.Audio](https://github.com/NewLifeX/NewLife.Audio) | 跨平台音訊：編解碼、裝置 IO、DSP、容器與串流處理。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Audio?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Audio) |
| [NewLife.Video](https://github.com/NewLifeX/NewLife.Video) | 視訊編解碼、封裝格式、影格處理與串流。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Video?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Video) |
| [NewLife.Map](https://github.com/NewLifeX/NewLife.Map) | 百度／高德／騰訊／天地圖統一介面，支援地理編碼與座標轉換。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Map?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Map) |
| [NewLife.IP](https://github.com/NewLifeX/NewLife.IP) | IPv4 歸屬地：離線記憶體映射資料庫 + 線上 API 雙來源。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.IP?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.IP) |
| [NewLife.Holiday](https://github.com/NewLifeX/NewLife.Holiday) | 中國假期識別庫：內建每年假期與調休資料，支援農曆節日，完全離線。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Holiday?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Holiday) |
| **工具與產品** | | |
| [CrazyCoder](https://github.com/NewLifeX/XCoder) | 開發者工具箱：網路、序列埠、加解密、正規表示式、Modbus 與 MQTT。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.XCoder?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.XCoder) |
| [NewLife.UnitTest](https://github.com/NewLifeX/NewLife.UnitTest) | 單元測試擴充庫：測試基類、資料驅動與相依性注入輔助。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.UnitTest?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.UnitTest) |
| [GitCandy](https://github.com/NewLifeX/GitCandy) | 自架 Git 原始碼管理系統。 | — |
| [LuckyClover](https://github.com/NewLifeX/LuckyClover) | 從較舊的宿主啟動時，自動安裝相符的 .NET 執行階段。 | — |

> 徽章取各專案主套件；主題套件、擴充套件與衛星套件見對應 NuGet 頁面。未在表中列出的 30 多個套件（FTP、Office 擴充、各類協定驅動等）見 [NewLifeX 組織](https://github.com/NewLifeX) 與 [newlifex.com](https://newlifex.com)。

## 說明文件

| 文件 | 說明 |
| --- | --- |
| [需求文件](Doc/需求文档.md) | 願景、核心目標與模組劃分 |
| [功能清單](Doc/模块清单.md) | 實作、測試與註解三維狀態 |
| [格式支援矩陣](Doc/格式支持矩阵.md) | 逐格式編碼/解碼、託管/系統路徑、選用 nvJPEG 與平台前提 |
| [架構設計](Doc/架构设计.md) | 工程結構、邊界與關鍵設計決策 |
| [競品分析](Doc/竞品分析.md) | 與主流 .NET 圖像庫的方案比較 |
| [常用場景指南](Doc/常用场景指南.md) | 縮圖、轉檔、壓縮、縮圖示範、中繼資料與圖上文字的程式碼範例 |
| [相容性測試](Doc/功能与兼容性测试.md) | 七台真機矩陣、認證、競品對拍與選用加速偵測 |
| [效能測試](Doc/性能测试.md) | 基準方法與逐輪最佳化記錄 |
| [更新記錄](Doc/ChangeLog.md) | 版本發佈歷史 |
| [圖形與UI教學](https://github.com/NewLifeX/NewLife.UI/blob/master/Doc/图形与UI教程.md) | 十階段圖形管線、各平台內建圖形庫，以及影像核心如何支撐介面框架 |
| [範例](Samples/ImagingDemo) | 可執行的主控台範例 |

## 參與貢獻

歡迎提交 Issue 與 Pull Request。提交前請先執行與 CI 相同的檢查：

```bash
dotnet build -c Release
dotnet test -c Release
pwsh -File Tools/Scripts/check-readmes.ps1
```

## 授權

[MIT 授權](LICENSE)
