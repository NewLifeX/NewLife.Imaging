# 更新记录

## v1.0.2026.1202 (2026-12-02)

首个正式版本：纯托管图像编解码、像素处理、光栅绘制与状态化 2D 渲染一体化基础库，默认零原生依赖。

### 编解码器

- **纯托管常用格式**：JPEG、PNG、GIF、BMP、ICO/CUR、QOI、PNM/PFM、TGA 在主包内完成编解码，覆盖渐进式 JPEG、APNG、Adam7 隔行、索引调色板与 16 位数据。
- **TIFF 完整能力**：BigTIFF、瓦片、Planar、CCITT G3/G4、CMYK、8/16/32 位浮点与多页读写。
- **WebP**：VP8L 无损编解码、VP8 有损关键帧编解码（含 Alpha）与 VP8/VP8L 动画。
- **HEIC/HEIF**：主包自研纯托管 HEVC 帧内编解码，覆盖 Main/Main 10、4:2:0、单色、grid、Alpha、去块滤波、SAO 与 WPP。
- **JPEG 2000**：新增纯托管 JP2/J2K 编解码，支持 5/3 无损与 9/7 有损、8/16 位。
- **JPEG XL**：新增纯托管模块化无损编解码，已与 libjxl 逐像素对拍一致；VarDCT 与动画回退系统 libjxl。
- **AVIF**：新增纯托管容器解析与 AV1 帧内解码，libavif 样本逐像素一致；编码继续走系统 libheif。
- **JBIG2 与高动态格式**：主包独立实现 JBIG2 多页解码，并提供 Radiance HDR、OpenEXR 与 PSD/PSB 扁平读写。
- **系统线与原生线**：运行时探测 WIC、ImageIO、libheif、OpenJPEG、libjxl 等系统管线；`NewLife.Imaging.Native` 适配包对接 libjpeg-turbo/libpng/libwebp/libtiff，缺库自动回退托管。
- **统一入口**：`ImageCodecs` 注册表与魔数嗅探、图像文件门面、目标体积压缩，以及 SkiaSharp/System.Drawing 互转适配包。

### 2D 渲染与绘制

- **状态化渲染内核**：新增 `RenderCanvas`，提供画笔、变换与裁剪栈、描边路径、着色器、混合模式与文本排版，纯托管且 NativeAOT 友好。
- **绘制原语**：直线、矩形、圆/椭圆、多边形、抗锯齿路径填充、线性/径向渐变、位图字形、TrueType 字形光栅化、验证码与字形变换。
- **文本与动画**：支持按字号、颜色、加粗倾斜绘制文本，并可直接写出 GIF 动画。

### 图像处理

- 支持像素格式转换、最近邻/双线性/双三次/面积缩放、裁剪与画布扩展、直角与任意角旋转、翻转、亮度/对比度/伽马/饱和度、灰度与 Otsu 二值化、卷积、直方图均衡、调色板量化与抖动、预乘与 Porter-Duff 合成。
- 可选 nvJPEG 解码与 OpenCL 高斯模糊，运行时探测，失败自动回退纯托管路径。

### 解码与元数据 API

- 解码选项支持区域裁剪、按比例缩放、EXIF 方向旋正、逐行进度回调与输出缓冲复用。
- 元数据覆盖 EXIF/XMP/IPTC/ICC 原始块与常用标签模型、方向、DPI、PNG 文本块、JPEG 注释、PNG HDR（cICP/mDCV/cLLI）与 Ultra HDR。
- 新增文件头前缀读取尺寸与元数据，无需解码整图。
- 统一解码尺寸安全上限，避免超大尺寸输入耗尽内存。

### 性能

- PNG、JPEG、WebP、TIFF、GIF、QOI 等主路径引入 SIMD 向量化、数组池与零拷贝直出，并补齐多轮基准数据记录。

### 稳定性与兼容性

- 修复 Plus 混合模式的预乘颜色合成、DrawText 基线对齐、CCITT 码表初始化、CodecBufferWriter 满缓冲边界、libjxl 损坏数据死循环、JPEG 2000 容器校验与灰度处理、PAM 通道顺序等问题。
- 六种竞品、八种格式双向对拍，测试覆盖 Windows、Linux（x64/arm64/arm）、macOS 与 LoongArch64 真机矩阵，并含 NativeAOT 与 net45 冒烟。

### 依赖更新

- NewLife.Core 升级到 12.1.2026.1201。
- SkiaSharp 与 SkiaSharp.NativeAssets.Linux.NoDependencies 升级到 4.158.0。
- Microsoft.SourceLink.GitHub 升级到 11.0.100。
- Microsoft.NET.Test.Sdk 升级到 18.12.0。
- System.Drawing.Common 的 net8.0 引用升级到 8.0.34。
- SixLabors.ImageSharp 保持 3.1.12：4.x 构建期需要商业许可证，仅用于测试与基准对照。

---
