# NewLife.Imaging - 純マネージド画像・2D レンダリングライブラリ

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
🌐 [English](README.md) | [简体中文](README.zh-CN.md) | [繁體中文](README.zh-TW.md) | [Español](README.es.md) | [Deutsch](README.de.md) | [Français](README.fr.md) | [Português](README.pt.md) | [Русский](README.ru.md) | [한국어](README.ko.md) | [العربية](README.ar.md)
<!-- lang:end -->

> この翻訳は [英語版](README.md) より遅れている場合があります。

純マネージド .NET 画像・2D レンダリングライブラリです。JPEG、PNG、GIF、BMP、ICO、QOI、PNM、TGA、HDR、EXR、PSD コーデック、ピクセル処理、描画プリミティブ、ステートフルな 2D レンダリングと最小限のベクター塗りつぶし、メタデータを提供し、既定でネイティブ依存はありません。レンダリング スタック（ラスタライザー、描画プリミティブ、テキスト レイアウト、合成、ダーティ リージョン）は再利用可能なカーネルとして公開され、その上に要素ツリー、レイアウト、コントロールを構築する UI フレームワークは別リポジトリの [NewLife.UI](https://github.com/NewLifeX/NewLife.UI) にあります。

ソース：https://github.com/NewLifeX/NewLife.Imaging  
NuGet：`NewLife.Imaging`

## クイックスタート

```bash
dotnet add package NewLife.Imaging
```

```csharp
using NewLife.Imaging;

var frame = ImageFrame.Create(640, 480, PixelFormat.Rgb24);
var row = frame.GetRowSpan(0);
row[0] = 255;
Console.WriteLine(ImageInfo.From(frame));

// JPEG、PNG、GIF、BMP、TIFF、WebP、ICO、QOI、PNM ファイルをデコード
var photo = NewLife.Imaging.Codecs.ImageCodecs.Decode(File.ReadAllBytes("photo.jpg"));

// ログインページ用のキャプチャを生成
var captcha = NewLife.Imaging.Drawing.CaptchaGenerator.Generate();
File.WriteAllBytes("captcha.png", captcha.ToPng());

// ステートフルな 2D レンダリングキャンバスで図形・グラデーション・画像・文字を描画（ネイティブ依存なし）
var canvas = new NewLife.Imaging.Rendering.RenderCanvas(photo);
canvas.FillRect(16, 16, 220, 96, new NewLife.Imaging.Rendering.RenderPaint { Color = ImageColor.FromArgb(160, 0, 0, 0) });
```

対象フレームワーク：`net45`、`netstandard2.0`、`netstandard2.1`、`net8.0`、`net8.0-windows10.0.19041.0`。

## 機能

ピクセルモデル、コーデック契約、ピクセル処理、描画プリミティブ、ステートフルな 2D レンダリングエンジン、純マネージド コーデックを提供します。JPEG、PNG、GIF、BMP、ICO、QOI、PNM と TIFF（baseline、Deflate/LZW/PackBits、8/16/32 ビット浮動小数点、CMYK）はメイン パッケージでエンコードとデコードを行います。WebP は VP8L 可逆のエンコード/デコード、VP8 非可逆のキーフレーム エンコード/デコードとアルファ、VP8/VP8L アニメーションに対応し、JPEG は CMYK のエンコード/デコードに対応します。GIF、ICO、TIFF、WebP、APNG は複数フレームの読み書きに対応します。メタデータは EXIF/XMP/IPTC/ICC の生ブロック、EXIF/IPTC/XMP の共通タグモデル、向き、DPI、PNG テキスト チャンク、JPEG コメントを対象とします。OpenCL と nvJPEG のオプション加速は実行時に検出され、利用できない場合はマネージド経路に戻ります。TGA と Radiance HDR コーデック、OpenEXR デコード、PSD/PSB のフラット読み書きもメイン パッケージに含まれます。HEIC のエンコード/デコードは、サードパーティ コーデック パッケージを使わないリポジトリ内の純マネージド HEVC イントラ コーデック（Main/Main 10、4:2:0 とモノクロ、グリッド、アルファ、デブロッキング、SAO、WPP）です。JBIG2 デコードは独立実装としてメイン パッケージに組み込まれています。JPEG 2000 はメイン パッケージで純マネージドのエンコード/デコード（JP2/J2K、5/3 可逆と 9/7 非可逆、8/16 ビット）です。JPEG XL のエンコードとモジュラー可逆デコードはメイン パッケージの純マネージド実装（単一フレーム、グレースケール/RGB/アルファ、8/16 ビット、LZ77、重み付き予測、パレット、RCT、Squeeze、マルチグループ、libjxl とのピクセル完全一致を検証済み）で、VarDCT とアニメーションはシステム libjxl にフォールバックします。AVIF デコードは AV1 イントラ静止画の純マネージド実装で、システム ライブラリ（WIC/ImageIO/libheif）をフォールバックとし、AVIF エンコードは実行時に検出したシステム libheif を使い、純マネージド AVIF エンコードは未対応です。PNG は `IImageStreamingEncoder` による真の行ストリーミング エンコードにも対応します。

## パフォーマンス

ベンチマークは既定パスで `NewLife` と競合を比較します。i9-10900K では 256² の写真コーパスで PNG デコード 0.66 ms、JPEG デコード 1.21 ms、PNG エンコード 2.55 ms、JPEG エンコード 0.96 ms です。オプションの高速化パスは別途検証し、既定の性能比較には含めません。詳細は[パフォーマンステスト](Doc/性能测试.md)と[競合分析](Doc/竞品分析.md)を参照してください。

<details>
<summary><b>画像コーデック</b></summary>

| 機能 | 得られる価値 |
| --- | --- |
| 画像フレームモデル | すべての NewLife ライブラリで共有する単一のフラットバッファー、ピクセル形式、ストライド規約 |
| ピクセル形式 | 8 ビット Gray/RGB/BGR/RGBA/BGRA、16 ビット Gray/RGB/RGBA、浮動小数点 Gray/RGB/RGBA、CMYK32 と明示的なバイト配置 |
| コーデック契約 | `IImageDecoder` / `IImageEncoder` とスレッドセーフな `ImageCodecs` レジストリ。拡張子とマジックバイトで検索 |
| JPEG、PNG、GIF、BMP、ICO、QOI、PNM | 純マネージド エンコードとデコード |
| WebP、TIFF | 純マネージドのエンコードとデコード：VP8L 可逆、VP8 非可逆のエンコード/デコードとアルファ、アニメーション；TIFF は Deflate/LZW/PackBits・8/16/32 ビット・複数フレーム |
| PSD/PSB | 純マネージドのフラット エンコード/デコード：8 ビット RGB/グレースケール/CMYK/インデックス カラーの結合イメージ（非圧縮または RLE）を読み取り、フラットな RGB/グレースケール PSD を書き出し；レイヤーとマスクは解析しない |
| TGA、HDR、EXR | TGA と Radiance HDR のエンコード/デコード；OpenEXR スキャンライン デコード（half/float チャネル、NONE/RLE/ZIP） |
| オプション nvJPEG | CUDA 12.x がある場合 nvJPEG でデコードし、なければマネージド デコーダーにフォールバック |
| 形式判別 | `FindByData` によるすべての対応形式のマジックバイト判別 |

</details>

<details>
<summary><b>画像処理</b></summary>

実装済み：ピクセル形式変換、最近傍・双一次・双三次・面積平均による拡大縮小、切り取りとキャンバス拡張、直角および任意角の回転、反転、明るさ・コントラスト・ガンマ・彩度・チャンネル調整、グレースケールと Otsu 二値化、畳み込み（ぼかし・ガウスぼかし・シャープ・Sobel）、乗算済みアルファと Porter-Duff 合成、ヒストグラム・自動レベル・均等化、パレット量子化とディザリング、オプションの OpenCL ガウスぼかし。

| 機能 | 得られる価値 |
| --- | --- |
| ピクセル形式変換 | モデルを離れずに RGB、BGR、RGBA、BGRA、グレースケール間を変換 |
| 拡大縮小と切り取り | 最近傍、双一次、双三次、面積平均。矩形切り取りとキャンバス拡張 |
| 回転と反転 | 直角は無劣化の高速パス、任意角度の回転にも対応 |
| 色調整 | チャネルごとの明るさ、コントラスト、彩度、ガンマ |
| グレースケールとしきい値 | 加重グレースケール、固定しきい値、Otsu 二値化 |
| 畳み込み | 平均/ガウスぼかし、シャープ化、Sobel エッジ検出 |
| アルファ合成 | 乗算済み、非乗算、一般的な Porter-Duff モード |
| ヒストグラムと量子化 | 自動レベル、平坦化、パレット量子化、ディザリング |
| OpenCL 加速 | net8.0+ でオプションの OpenCL ガウスぼかし、失敗時は自動で CPU にフォールバック |

</details>

<details>
<summary><b>描画プリミティブ</b></summary>

実装済み：キャンバスのクリアと塗りつぶし、Bresenham 直線、矩形、アンチエイリアス図形、ビットマップ字形、字形変換、キャプチャ、グラデーション、最小パス塗りつぶし、波形歪み。

| 機能 | 得られる価値 |
| --- | --- |
| 基本図形 | フレームに直接描く直線、矩形、円、楕円、多角形 |
| アンチエイリアス | 線と多角形のエッジをカバレッジで混合 |
| ビットマップ文字 | 組み込み 8x8 ASCII ビットマップ フォント。拡大縮小（例：8x16 出力）と前景/背景色に対応 |
| 字形ソース | 差し替え可能な `IGlyphSource` カバレッジ字形、組み込みの数学記号と 347 個の常用漢字ビットマップ字形、純マネージド TrueType（TTF）ラスタライズも提供 |
| テキスト効果 | 文字ごとの回転、せん断、波形歪み。キャプチャ画像やウォーターマークに利用可能 |
| 画像合成 | ブリット、拡大描画、アルファブレンド、不透明上書き |
| キャプチャ画像 | ランダム文字に妨害線とノイズ点を重ね、管理画面のログインに利用可能 |
| クリッピングとマスク | 矩形クリップ領域とシングルチャネルマスク |
| グラデーション | 複数の色停止点を持つ線形・放射状グラデーション |
| ベクター塗り | MoveTo/LineTo/2 次・3 次ベジェ パス、非ゼロ/偶数奇数規則のアンチエイリアス塗り、アフィン変換 |

</details>

<details>
<summary><b>2D レンダリングエンジン</b></summary>

ピクセルモデルの上にステートフルな CPU ラスタキャンバスを提供します：ペイント、変換・クリップの状態スタック、線幅付きストローク、シェーダー、ブレンドモード、テキストレイアウト。純マネージドで AOT 対応；SkiaSharp 互換レイヤー、GPU バックエンド、SVG/PDF 解析は行いません。

| 機能 | 得られる価値 |
| --- | --- |
| レンダリングキャンバス | `RenderCanvas` の Save/Restore、平行移動・拡大縮小・回転・せん断・行列連結、矩形/パス クリップ |
| ペイントモデル | `RenderPaint` で色、不透明度、塗り/ストローク、線幅、線端、接合、破線、シェーダー、ブレンドモードを統一 |
| ストローク詳細 | 線幅、バット/ラウンド/スクエア線端、マイター/ラウンド/ベベル接合、破線、矩形・楕円・直線の補助メソッド |
| シェーダー | 単色、線形/放射状/掃引グラデーション（Clamp/Repeat/Mirror）、画像タイル |
| ブレンドモード | Porter-Duff 13 種、分離可能 11 種、分離不可能 4 種（W3C 合成仕様） |
| 画像描画 | アフィン行列または宛先矩形、最近傍/双線形サンプリング |
| テキスト | `RenderFont`/`RenderFontCollection` によるコードポイント フォールバック、送り幅と kern 字詰め、折り返しと揃え、塗り/ストローク文字 |
| アニメーション | `GifRenderWriter` が純マネージド GIF エンコーダーを再利用してフレームを書き出し |

</details>

<details>
<summary><b>メタデータ</b></summary>

| 機能 | 得られる価値 |
| --- | --- |
| EXIF | カメラ、時刻、露出、GPS タグの読み書き |
| ICC プロファイル | PNG/JPEG/TIFF/WebP の生 ICC プロファイルを読み取り、PNG/JPEG/WebP のエンコード時に埋め込み；カラー管理は行わない |
| DPI と物理サイズ | 水平/垂直解像度（DPI、インチ換算） |
| 向き | EXIF の向きを読み取り、ピクセルを自動回転 |
| アニメーション情報 | GIF と WebP のフレーム遅延とループ回数；GIF の破棄方法はデコード時に適用 |
| テキストチャンク | PNG tEXt/zTXt/iTXt を読み取り、tEXt と iTXt（XMP）を書き込み；JPEG COM を読み書き |

</details>

<details>
<summary><b>アダプター</b></summary>

| 機能 | 得られる価値 |
| --- | --- |
| System.Drawing | Windows 専用の既存コード向け `Bitmap` と `ImageFrame` の相互変換 |
| WinUI 3 | `SoftwareBitmap` 経由の UI ビットマップ相互変換；WPF と Avalonia のブリッジは対象外 |
| HEIC、AVIF、JPEG 2000 | HEIC エンコード/デコードはリポジトリ内の HEVC イントラ コーデック（8/10 ビット、アルファ、グリッド、サムネイル、ICC/EXIF/XMP、ISO ゲイン マップ）。AVIF デコードは AV1 イントラ静止画の純マネージド実装で、システム libheif をフォールバック、AVIF エンコードはシステム libheif。JPEG 2000 はメイン パッケージの純マネージド エンコード/デコード（JP2/J2K、5/3 と 9/7、8/16 ビット）で、システム OpenJPEG をフォールバック。JBIG2 デコードはメイン パッケージに組み込み済み |
| AVIF、JPEG XL | AVIF デコードは AV1 イントラ静止画の純マネージド実装で、システム libheif/WIC をフォールバック、エンコードはシステム libheif。JPEG XL のエンコード/デコードは既定で純マネージド（単一フレームのモジュラー可逆）で、VarDCT とアニメーションはシステム libjxl にフォールバック；アニメーション エンコードは未実装 |
| SkiaSharp | 既存の Skia スタック向け `SKBitmap`、`SKImage` 相互変換 |
| ネイティブ コーデック | `NewLife.Imaging.Native` がシステムの libjpeg-turbo/libpng/libwebp/libwebpdemux/libtiff をラップし、`NativeCodecs.RegisterNative()` で登録。アニメーション WebP デコードを含む；RID バイナリは同梱せず、システムへのインストールが必要 |
| 組み込みコーデック | JPEG、PNG、GIF、BMP、TIFF、WebP、PSD/PSB、TGA、HDR、EXR、ICO、QOI、PNM、HEIC、JPEG 2000、JPEG XL のエンコード/デコードと、AVIF・JBIG2 のデコードがメイン パッケージに含まれ、ネイティブ コーデック依存はありません |
| VideoFrame | NewLife.Video リポジトリで実装するビデオフレームアダプター |
| Office、Cube、Vision | ドキュメント、管理画面、ビジョンパイプラインで共有するピクセルモデル |

</details>

## エコシステムマップ

NewLife は、独立したバージョン管理を行うオープンソースプロジェクトの階層型エコシステムです。以下のマップはすべての NewLife リポジトリで逐語的に同一の内容を共有しており、各プロジェクトはコードリポジトリと主要な NuGet パッケージにリンクしています。

| プロジェクト | 概要 | ダウンロード数 |
| --- | --- | --- |
| **基盤** | | |
| [NewLife.Core](https://github.com/NewLifeX/X) | ログ、構成、キャッシュ、ネットワーク、シリアライズ、スケジューリング、APM トレーシング。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Core?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Core) |
| [NewLife.XCode](https://github.com/NewLifeX/NewLife.XCode) | データミドルウェア：単一テーブルで数百億件級、自動シャーディング、読み書き分離、10 種類以上のデータベースに対応。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.XCode?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.XCode) |
| [NewLife.Net](https://github.com/NewLifeX/NewLife.Net) | 高性能ネットワークライブラリ：単一マシンで 177 万 pps、14.5 Gbps（TCP 1KB、2026-10 実測）、400 万 Tcp 長接続。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Net?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Net) |
| [NewLife.Remoting](https://github.com/NewLifeX/NewLife.Remoting) | CS アプリケーションと IoT デバイス向けのプロトコル通信と RPC フレームワーク。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Remoting?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Remoting) |
| [NewLife.Agent](https://github.com/NewLifeX/NewLife.Agent) | .NET アプリケーションを OS デーモンとしてインストール：Windows サービスと Linux systemd。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Agent?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Agent) |
| [NewLife.Templates](https://github.com/NewLifeX/NewLife.Zero) | コンソール、Web、API、サービス、データ、IoT 向けの `dotnet new` プロジェクトテンプレート。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Templates?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Templates) |
| **データとメッセージング** | | |
| [NewLife.Redis](https://github.com/NewLifeX/NewLife.Redis) | マイクロ秒級の遅延、数百万 ops/s のスループット、メッセージキュー内蔵の Redis クライアント。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Redis?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Redis) |
| [NewLife.RocketMQ](https://github.com/NewLifeX/NewLife.RocketMQ) | Apache RocketMQ と Alibaba Cloud Message Queue に対応した純マネージド RocketMQ クライアント。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.RocketMQ?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.RocketMQ) |
| [NewLife.MQTT](https://github.com/NewLifeX/NewLife.MQTT) | MQTT クライアントとサーバー。Alibaba Cloud IoT への接続を含みます。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.MQTT?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.MQTT) |
| [NewLife.NovaDb](https://github.com/NewLifeX/NewLife.NovaDb) | C# 製ハイブリッドデータベース：組み込み/ネットワークの両モード、リレーショナル、時系列、メッセージキュー、KV を 1 つに。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.NovaDb?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.NovaDb) |
| [NewLife.MySql](https://github.com/NewLifeX/NewLife.MySql) | NewLife データスタック上に構築された MySql ドライバーとヘルパー層。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.MySql?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.MySql) |
| [NewLife.TDengine](https://github.com/NewLifeX/NewLife.TDengine) | 純マネージド TDengine ADO.NET ドライバー。REST、WebSocket、ネイティブ RPC の 3 方式に対応し、ネイティブ依存はありません。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.TDengine?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.TDengine) |
| [NewLife.Presto](https://github.com/NewLifeX/NewLife.Presto) | 純粋な C# 製 Presto/Trino ADO.NET ドライバー。サードパーティ依存がなく、XCode ORM と統合できます。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Presto?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Presto) |
| **Web と分散** | | |
| [NewLife.Cube](https://github.com/NewLifeX/NewLife.Cube) | 高速管理プラットフォームフレームワーク：権限、SSO、OAuth サーバー、CRUD スキャフォールディング。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Cube?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Cube) |
| [NewLife.Cube.React](https://github.com/NewLifeX/NewLife.Cube.React) | Cube のフロントエンド分離サンプル。WebAPI バックエンド + Swagger と React/Vue/Blazor クライアント。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Cube.React?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Cube.React) |
| [Stardust](https://github.com/NewLifeX/Stardust) | 分散サービスプラットフォーム：ノード管理、APM、構成センター、登録センター、リリースセンター。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Stardust?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Stardust) |
| [AntJob](https://github.com/NewLifeX/AntJob) | シャーディング、リトライ、バックフィルに対応した分散タスクとリアルタイムデータのスケジューリングプラットフォーム。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.AntJob?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.AntJob) |
| **AI とビジョン** | | |
| [NewLife.AI](https://github.com/NewLifeX/NewLife.AI) | 46 社の LLM プロバイダーに統一接続するクライアントと、すぐに使える Web チャットアプリ ChatAI。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.AI?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.AI) |
| [NewLife.Imaging](https://github.com/NewLifeX/NewLife.Imaging) | 純マネージド画像基盤ライブラリ。ピクセルモデル、コーデック契約、描画、メタデータを提供し、ネイティブ依存はありません。 | — |
| [NewLife.Vision](https://github.com/NewLifeX/NewLife.Vision) | 画像認識アルゴリズムライブラリ。OCR、バーコード、物体検出、顔認識を NewLife.Imaging 上に構築します。 | — |
| [NewLife.ML](https://github.com/NewLifeX/NewLife.ML) | .NET 向け表形式の機械学習。データベースのテーブルや Excel を、デプロイ可能な予測・分類モデルに変換します。 | — |
| **産業と IoT** | | |
| [NewLife.IoT](https://github.com/NewLifeX/NewLife.IoT) | プロトコル契約とデバイス抽象を定義する IoT 標準ライブラリ。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.IoT?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.IoT) |
| [NewLife.Modbus](https://github.com/NewLifeX/NewLife.Modbus) | NewLife.IoT 上に実装された Modbus TCP/RTU/ASCII。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Modbus?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Modbus) |
| [NewLife.Siemens](https://github.com/NewLifeX/NewLife.Siemens) | NewLife.IoT 上に実装されたシーメンス PLC プロトコル。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Siemens?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Siemens) |
| [NewLife.Omron](https://github.com/NewLifeX/NewLife.Omron) | NewLife.IoT 上に実装されたオムロン PLC プロトコル。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Omron?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Omron) |
| [NewLife.Melsec](https://github.com/NewLifeX/NewLife.Melsec) | NewLife.IoT 上に実装された三菱 Melsec PLC プロトコル。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Melsec?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Melsec) |
| [NewLife.Schneider](https://github.com/NewLifeX/NewLife.Schneider) | Modbus TCP を基盤とするシュナイダー PLC 通信用ドライバー。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Schneider?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Schneider) |
| [NewLife.OPC](https://github.com/NewLifeX/NewLife.OPC) | 産業データアクセス向けの OPC クライアント。 | — |
| [NewLife.BACnet](https://github.com/NewLifeX/NewLife.BACnet) | BACnet ビル管理プロトコルスタック。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.BACnet?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.BACnet) |
| [NewLife.LoRa](https://github.com/NewLifeX/NewLife.LoRa) | 超低消費電力の広域 IoT 通信用プロトコル LoRaWAN。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.LoRa?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.LoRa) |
| [ZeroIoT](https://github.com/NewLifeX/ZeroIoT) | ゲートウェイとデバイス管理を備えた軽量なオープンソース IoT プラットフォーム。 | — |
| **車載テレマティクス** | | |
| [NewLife.JT808](https://github.com/NewLifeX/NewLife.JT808) | JT/T 808 車両位置情報プロトコル：70 以上のメッセージボディ、2011/2013/2019 に対応。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT808?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT808) |
| [NewLife.JT809](https://github.com/NewLifeX/NewLife.JT809) | 運輸管理部門向けの JT/T 809 プラットフォーム間プロトコル。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT809?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT809) |
| [NewLife.JT1078](https://github.com/NewLifeX/NewLife.JT1078) | JT/T 1078 車載ビデオ：RTP 解析、FLV/fMP4 リマックス、ライブ配信。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT1078?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT1078) |
| **ドメインコンポーネント** | | |
| [NewLife.Office](https://github.com/NewLifeX/NewLife.Office) | Excel、Word、PPT、PDF など 15 以上のドキュメント形式を 1 パッケージで。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Office?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Office) |
| [NewLife.Audio](https://github.com/NewLifeX/NewLife.Audio) | クロスプラットフォーム音声：コーデック、デバイス IO、DSP、コンテナ、ストリーミング。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Audio?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Audio) |
| [NewLife.Video](https://github.com/NewLifeX/NewLife.Video) | ビデオコーデック、コンテナ形式、フレーム処理、ストリーミング。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Video?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Video) |
| [NewLife.Map](https://github.com/NewLifeX/NewLife.Map) | 百度地図、高徳地図、テンセント地図、天地図を統一インターフェイス化。ジオコーディングと座標変換に対応。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Map?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Map) |
| [NewLife.IP](https://github.com/NewLifeX/NewLife.IP) | IPv4 位置情報：オフラインのメモリマップデータベースとオンライン API のフォールバック。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.IP?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.IP) |
| [NewLife.Holiday](https://github.com/NewLifeX/NewLife.Holiday) | 中国の祝日と振替休日を判定するライブラリ。年中の祝日データを内蔵し、旧暦の祝日にも対応、完全オフラインで動作します。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Holiday?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Holiday) |
| **ツールと製品** | | |
| [CrazyCoder](https://github.com/NewLifeX/XCoder) | 開発者向けツールボックス：ネットワーク、シリアルポート、暗号化、正規表現、Modbus、MQTT。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.XCoder?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.XCoder) |
| [NewLife.UnitTest](https://github.com/NewLifeX/NewLife.UnitTest) | 単体テスト拡張ライブラリ。テスト基底クラス、データドリブンテスト、依存性注入の補助を提供します。 | [![NuGet](https://img.shields.io/nuget/dt/NewLife.UnitTest?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.UnitTest) |
| [GitCandy](https://github.com/NewLifeX/GitCandy) | セルフホスト型 Git ソースコード管理システム。 | — |
| [LuckyClover](https://github.com/NewLifeX/LuckyClover) | 古いホストから起動した際に対応する .NET ランタイムを自動インストールします。 | — |

> バッジは各プロジェクトの主要パッケージを示します。テーマ、拡張、サテライトパッケージは各 NuGet ページを参照してください。ここに記載していない 30 以上のパッケージ（FTP、Office 拡張、各種プロトコルドライバーなど）は [NewLifeX 組織](https://github.com/NewLifeX) と [newlifex.com](https://newlifex.com) で公開しています。

## ドキュメント

| ドキュメント | 説明 |
| --- | --- |
| [要件定義](Doc/需求文档.md) | ビジョン、主要目標、モジュール分割 |
| [機能一覧](Doc/模块清单.md) | 実装、テスト、ドキュメントの状態 |
| [フォーマット対応マトリクス](Doc/格式支持矩阵.md) | フォーマット別のエンコード/デコード、マネージド/システム経路、オプションの nvJPEG とプラットフォーム前提 |
| [アーキテクチャ](Doc/架构设计.md) | 構造、境界、主要な設計判断 |
| [互換性テスト](Doc/功能与兼容性测试.md) | 7 台の実機マトリクス、認証、競合比較、オプション加速の検出 |
| [パフォーマンス](Doc/性能测试.md) | ベンチマーク手法とラウンドごとの最適化ログ |
| [競合分析](Doc/竞品分析.md) | 主要な .NET 画像ライブラリとの比較 |
| [シーンガイド](Doc/常用场景指南.md) | 縮小、変換、圧縮、サムネイル、メタデータ、文字描画の実行可能なレシピ |
| [変更履歴](Doc/ChangeLog.md) | バージョン履歴 |
| [グラフィックスとUIのチュートリアル](https://github.com/NewLifeX/NewLife.UI/blob/master/Doc/图形与UI教程.md) | 10 段階のグラフィックスパイプラインと、イメージングカーネルが UI フレームワークを支える仕組み |
| [サンプル](Samples/ImagingDemo) | 実行可能なコンソールサンプル |

## コントリビュート

Issue と Pull Request を歓迎します。送信前に CI と同じチェックを実行してください：

```bash
dotnet build -c Release
dotnet test -c Release
pwsh -File Tools/Scripts/check-readmes.ps1
```

## ライセンス

[MIT ライセンス](LICENSE)
