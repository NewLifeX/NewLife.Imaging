# 图形学体系与跨平台 UI 架构教程

> 写给"懂 C#、学过一点图形学、但没系统接触过 UI 框架"的读者。全文尽量用生活比喻，术语第一次出现就用括号解释。
> 相关文档：[需求文档](需求文档.md) · [架构设计](架构设计.md) · [模块清单](模块清单.md) · [性能测试](性能测试.md)

**本文回答五个问题**：

1. 做跨平台要接哪些系统的底层？
2. "六层"和我当年从 C 语言画点做起是什么关系？
3. 三个字节的 RGB 能懂，第四个字节的 A（透明度）是怎么实现的？
4. 各大 UI 框架各自怎么分层？
5. 我应该拆几个包，谁负责哪一层？

---

## 0. 先看一张总图

从"用户点了一下按钮"到"屏幕上出现变化"，一共经历 **10 个环节**。每层只跟下一层打交道，所以任何一层都能单独换掉。

```text
  用户点击
     ↓
 ① 系统事件   ——— 窗口系统告诉你"坐标 (x,y) 被点了"
     ↓
 ② 命中测试   ——— 这个坐标落在哪个界面元素上
     ↓
 ③ 事件派发   ——— 把"点击"送给那个元素，它可能改自己的状态
     ↓
 ④ 失效标记   ——— 记下"这几个元素需要重排/重画"
     ↓
 ⑤ 布局       ——— 重新计算元素的位置和大小（Measure → Arrange）
     ↓
 ⑥ 生成绘制指令 ——— 把元素翻译成"画圆角矩形、画文字"的命令
     ↓
 ⑦ 光栅       ——— 把命令逐像素算成颜色（抗锯齿、透明混合）
     ↓
 ⑧ 脏区回贴   ——— 只把变化的那一块像素贴回窗口
     ↓
 ⑨ 提交呈现   ——— 把这块像素交给显卡 / 系统窗口
     ↓
 ⑩ 显示器刷新 ——— 屏幕真的变了
```

**关键理解**：旧式的"每次全屏重画"等于每次都走完 ⑤~⑨。而"保留模式"的优化点在于**只走真正需要走的那几步**：标了"布局失效"才走 ⑤，标了"绘制失效"才走 ⑥，只有 ⑧ 变了才回贴。

> 后文说到"第 N 层"时，统一使用**十环节**的编号（①~⑩）。

---

## 1. 第一层：五大系统的内置图形库

做跨平台，第一层要面对的是**五个完全不同的系统**。它们的共同点只有一条：都是系统自带的库，可以直接调用（不需要额外安装）。

| 系统 | 窗口（画在哪） | 显卡（怎么送得快） | 文字（字形从哪来） | 2D 绘制 |
|---|---|---|---|---|
| **Windows** | Win32（User32 / kernel32） | D3D11 / DXGI | DirectWrite | Direct2D、GDI / GDI+ |
| **Linux** | X11、Wayland | OpenGL / Vulkan | FreeType + fontconfig | Cairo、Skia |
| **macOS** | Cocoa（AppKit / NSWindow） | Metal | CoreText | CoreGraphics |
| **Android** | Activity / Surface（经 JNI） | OpenGL ES / Vulkan | 系统字形栅格（FreeType 封装）+ Minikin | Skia（系统内置） |
| **iOS** | UIKit（UIWindow / UIView） | Metal | CoreText | CoreGraphics |

> **Android 与 iOS 的特殊之处**：它们不允许你直接"连到屏幕"。
> - Android：C# 代码跑在 .NET 运行时里，通过 **JNI**（Java 与 C# 互调的桥）创建 `Activity`，把 `Surface` 当画布。
> - iOS：通过 **Objective-C 运行时**调用 `UIView`/`CALayer`，或用 .NET for iOS 的绑定；必须 AOT 才有原生性能。
>
> 这两个平台的初始化、生命周期、内存管理方式与桌面端完全不同，是"平台后端必须单独成包"的最强理由。

**结论**：五大平台在第一层没有统一抽象，**必须各有一个平台后端**。Avalonia、Flutter 都是这样做的。

---

## 2. 我当年从 C 语言画点做起，对应哪一层？

**你当年做的事，几乎就是底层 ⑥⑦⑩ 的全部**，只是每一项都自己手写了一遍。

| 你当年做的 | 官方名字 | 对应环节 | 现在框架里谁负责 |
|---|---|---|---|
| `putpixel(x, y, color)` 直接写显存 | 像素写入 | ⑨/⑩ 之间 | 渲染目标的像素缓冲区 |
| 用 Bresenham 或 DDA 算法画线 | 线段光栅化 | ⑦ | 扫描线光栅器（`PathRasterizer`） |
| 用中点圆算法画圆 | 曲线光栅化 | ⑦ | 同上（路径先折线化再填） |
| 用扫描线/种子填充算法填多边形 | 多边形光栅化 | ⑦ | 同上 |
| 自己封装的 `DrawBox`、`DrawText` | 绘制原语 / 绘制指令 | ⑥ | 绘制 API（`RenderCanvas` / `ImageCanvas`） |
| 贪吃蛇里"重画整个屏幕" | 全屏重绘 | ⑤~⑨ 全走 | 最基本的绘制模型 |
| 蛇身移动时"先涂背景色、再画新位置" | **显式擦除 + 重画** | ⑧ 的雏形 | 脏区登记 / 相机移动 |
| 主循环 `while(1) { update(); draw(); }` | 游戏循环 | ③~⑨ 串起来 | 事件循环 / 帧循环 |
| 屏幕坐标就是你的坐标 | 用户坐标 = 设备坐标 | 没有 | 变换矩阵（`Save/Translate/Rotate`） |
| 单个全局状态（颜色、画笔） | 无状态管理 | 没有 | 状态栈（`Save/Restore`） |
| 键盘扫描码自己读 | 输入处理 | ①~③ | 窗口系统 + 事件系统 |

**一句话**：你写的 `DrawLine`/`DrawCircle` 就是**第 ⑥ 层**；它们内部把形状变成像素的代码是**第 ⑦ 层**；`putpixel` 是**第 ⑨ 层**的前身。你**没有**第 ②③④⑤ 层——因为贪吃蛇的"界面"只有那一个循环，不需要"知道用户点了哪个控件"。

你封装的这些函数，正是现在图形库的**绘制原语**。从"自己画线"到"调用 `canvas.DrawLine`"，是同一层的不同实现：后者替你算好了抗锯齿、变换、裁剪、混合。

**关键区别**：单片机/游戏里，你在**一个循环里算完就画**；UI 框架里，界面元素是**长期存在**的对象，用户点击只是修改它的某个属性，真正的绘制发生在**稍后的某一帧**。这就是 §5 要讲的"即时 vs 保留"。

---

## 3. 三个字节 RGB 我能懂，第四个字节 A 是怎么实现的？

### 3.1 A 不是"让像素变灰"，而是"和下面的东西按比例混合"

一个 RGBA 像素里，A 表示 **"这个像素自身有多不透明"**：

- A = 255：完全不透明，盖住下面的一切。
- A = 0：完全透明，等于不存在。
- A = 128：一半不透明，**显示出来是它和底下的颜色各一半**。

计算公式（叫 **Source Over**，最常用的混合模式）：

```text
结果 R = 前景.R × (A/255) + 背景.R × (1 - A/255)
结果 G = 前景.G × (A/255) + 背景.G × (1 - A/255)
结果 B = 前景.B × (A/255) + 背景.B × (1 - A/255)
结果 A = 前景.A + 背景.A × (1 - 前景.A/255)   ← 合成后的不透明度
```

**这就是全部。** 每画一个像素，读一下底下原来的颜色，按权重混一下，再写回去。

### 3.2 为什么图像库还要保存 A 字节？

因为**混完以后我要保留"这个像素自己是什么颜色"**。

举例：在透明背景上画一个红圆，边缘那圈像素 A 是 100（约 40% 不透明），RGB 是纯红。如果只保存混完后的 RGB（浅红 + 背景色），把这张图搬到另一个背景上时，边缘会**带着旧背景的颜色**，出现一圈白边或黑边。这种边缘发白/发黑的现象叫"边晕"（halo）。

**保存 A 的作用**：让这张图可以**随时换背景**。这也是 PNG 支持透明、JPEG 不支持的原因（JPEG 没有 A 字节）。

### 3.3 为什么单片机只需要 RGB？

| 场景 | 是否需要 A | 原因 |
|---|---|---|
| STM32 + SPI 屏（RGB565） | 不需要 | 屏幕是单层"发光层"，每个像素只有一个颜色；你不会让两个像素重叠 |
| 普通照片 | 不需要 | 照片本身就是不透明的最终结果 |
| 桌面窗口 | 需要 | 多个窗口/控件会重叠，圆角、阴影、悬停高亮都要"透出下面的东西" |
| 图像合成、贴纸 | 需要 | 贴纸边缘要能透出背景 |

一句话：**A 的存在是因为"多层叠加"**。单层屏幕、单张照片没有叠加，自然不需要。

> 补充：很多单片机屏支持"透明色"技巧（把某个特定颜色设成"跳过不画"），那是 A 的极简替代，只能做**全有或全无**的透明，做不到半透明渐变。

### 3.4 我们代码里在哪

- 像素格式：`PixelFormat.Rgba32`（32 位 = 4 字节 = R+G+B+A）
- 混合实现：`ImagePixels.Blend(...)`（逐像素）与 `ImageBlendKernel` / `SpanBlender`（整行、SIMD）
- 画笔透明度：`RenderPaint.Opacity` 与颜色的 A 通道叠加

---

## 4. 各大框架怎么分层？

分层名字各不相同，但内核是同一套。下面按"离用户远近"排列。

### 4.1 一览表

| 框架 | 语言 / 运行时 | 谁负责渲染 | 界面模型 | 平台后端 | 包怎么拆 |
|---|---|---|---|---|---|
| **WPF** | C# | **milcore**（原生，DirectX） | **保留模式**（视觉树） | 仅 Windows（HWND + DirectX） | WindowsBase / PresentationCore / PresentationFramework / milcore |
| **WinForms** | C# | **GDI+**（系统） | **即时模式**（WM_PAINT 里自己画） | 仅 Windows | 单个 `System.Windows.Forms` |
| **Avalonia** | C# | Skia（默认软件光栅）或 GPU 合成 | **保留模式**（视觉树 + 场景图） | Win32 / X11 / Wayland / Cocoa / Android / iOS / 浏览器 | Base / Controls / Skia / Win32 / X11 / Native / Android / iOS / 主题包 |
| **Flutter** | Dart | **Impeller**（原 Skia） | **保留模式**（Widget → Element → RenderObject 三棵树） | C++ **Embedder**（平台各一份） | framework / engine / embedder（Android/iOS/Windows/macOS/Linux） |
| **.NET MAUI / Xamarin.Forms** | C# | 各平台**原生控件** | 原生控件（非自绘） | 各平台原生 | MAUI / Controls.Xaml / 各平台句柄 |
| **GTK**（C） | C（GTK#、gtk-sharp 是其 .NET 绑定） | Cairo / GDK | 保留模式 | 自己接 X11 / Wayland / Win32 / Quartz | gtk / gdk / glib / pango |
| **Qt**（C++，QtSharp 是绑定） | C++ | Qt Quick（Skia/OpenGL）或 QPainter | 保留模式（对象树 + 信号槽） | 各平台 QPA 插件 | QtCore / QtGui / QtWidgets / QtQuick |
| **SkiaSharp** | C# 绑定 Skia | **Skia**（原生） | **即时模式**（你调绘制命令） | Skia 各平台二进制 | SkiaSharp / SkiaSharp.NativeAssets.* |
| **Unity** | C# | 各图形 API（D3D/Vulkan/Metal） | **场景 + 组件树**（半保留）+ 每帧重绘 | 各平台 Player | 引擎（闭源）+ 脚本 |
| **SDL / raylib / SFML** | C/C++（有 C# 绑定） | OpenGL / D3D / 软件 | **即时模式** | 各平台后端 | 单库 |
| **Dear ImGui** | C++（ImGui.NET） | 你选的图形 API | **即时模式**（每帧重建界面） | 间接（你要提供后端） | 单库 |
| **Blazor WebAssembly** | C# | 浏览器 | DOM（保留） | 浏览器 | 浏览器就是平台 |

### 4.2 从这张表读出的三件事

**第一，"保留模式"是桌面 UI 主流，但不是唯一选择。**

- 保留模式（WPF、Avalonia、Flutter、Qt、GTK）：元素是长期对象，框架知道"哪里变了"，只重绘变化部分。
- 即时模式（WinForms、SkiaSharp、Dear ImGui、raylib）：每次绘制是一串命令，框架不保留状态。
- **两者都能流畅**。保留模式适合"复杂界面 + 少量局部变化"（表单、列表）；即时模式适合"每帧全变"（游戏、实时可视化）。

**第二，包拆分的规律几乎一致："核心 + 渲染后端 + 每个平台一个后端"。**

看 Avalonia 的实际包名：

```text
Avalonia                ← 元包（聚合下面这些）
Avalonia.Base           ← 属性系统、视觉树、基础类型
Avalonia.Controls       ← 控件、布局面板、样式、模板
Avalonia.Skia           ← 渲染后端（Skia 光栅）
Avalonia.Win32          ← Windows 平台后端
Avalonia.X11            ← Linux 平台后端
Avalonia.Native         ← macOS 平台后端
Avalonia.Android / .iOS ← 移动平台后端
Avalonia.Themes.Fluent  ← 主题（样式表）
```

Flutter 的拆法一样，只是叫 `framework / engine / embedder`。**没有成熟框架把五大平台后端塞进一个包**，因为每个后端的原生依赖、生命周期、测试方式完全不同，混在一起会让所有用户都被拖累。

**第三，"原生控件"与"自绘"是两条完全不同的路线。**

- MAUI / Xamarin：用各平台**原生控件**（Windows 上真的是系统按钮）。优点是与系统外观一致，缺点是跨平台"长相"无法统一。
- WPF / Avalonia / Flutter：**自己画一切**。优点是跨平台外观完全一致、样式高度自由，缺点是必须自己实现每个控件长什么样。

要"漂亮 + 跨平台一致"，必须走**自绘**；这意味着"渲染内核 + 平台后端 + 控件集"三块都要自己来。

### 4.3 Avalonia 为什么比 WPF 漂亮

| 原因 | WPF | Avalonia |
|---|---|---|
| 样式系统 | 资源字典 + 触发器，写法啰嗦 | **CSS 式选择器**（`Button.primary:pointerover`） |
| 主题 | 默认主题老旧，换主题要自己拼 | 内置 Fluent 主题，一套现代设计语言开箱即用 |
| 动画 | 需要写 Storyboard | 同样有 Storyboard，但样式系统让"悬停/按下"更容易表达 |
| 渲染 | milcore 组合场景图并交给 DirectX，效果依赖框架已实现的能力 | Skia 软件光栅为主，**阴影、模糊、嵌套透明等效果都能逐像素算**，不依赖系统合成能力 |

一句话：**WPF 的效果受限于框架预先实现的合成能力；Avalonia 用 Skia 做光栅，改效果只是改绘制代码。** 但前提是"样式表 + 模板 + 主题"三件套做得好。

---

## 5. 我当年"先涂背景色、再画新格"算即时还是保留？

**两者都不是。那是"手动擦除"，属于即时模式的半自动优化。**

### 5.1 拆开看

当年贪吃蛇的主循环大致是：

```text
while (1) {
    读键盘、算出蛇头新位置
    用背景色重画"旧蛇尾"那一格     ← 擦除
    在"新蛇头"那一格画蛇身         ← 重画
}
```

- 你**没有**用程序对象维护"界面树"。
- 你也**没有**让系统自动判断"哪里变了"——是你手动指定"旧位置擦、新位置画"。

| 模型 | 判定标准 | 你的做法 |
|---|---|---|
| 即时模式 | 每次刷新重新发一遍全部绘制命令，**不保留界面对象** | 只重画两格，不是全部：接近即时模式，但做了优化 |
| 保留模式 | **界面元素是长期对象**，框架根据属性变化自动标记失效区域 | 没有这样的对象 |

所以严格说：**你在即时模式里手写了一个"局部刷新"的近似实现**。这种技术的名字叫 **"脏矩形"（dirty rectangle）**，在游戏开发里很常见——因为"擦除旧位置"没法偷懒，不擦就留残影。

### 5.2 为什么框架能"自动"知道擦哪里？

保留模式有你当年没有的三样东西：

1. **每个元素有包围盒**：框架知道"蛇头以前在这里、现在在这里"，于是**旧包围盒 ∪ 新包围盒**就是要重画的范围。
2. **元素有层级**：如果下面压着别的东西，框架知道"先画背景、再画前景"，不会把下面的东西一起擦掉。
3. **变化由属性驱动**：你只写 `snake.HeadPosition = newPos`，框架在下一帧统一处理所有变化。

这三样就是第 ②~⑤ 层的作用。**你当年的"两格手动画"，本质是在缺少这三样的情况下，用自己的游戏知识替框架做了判断。**

### 5.3 那句"效果还行"背后的道理

贪吃蛇特别适合偷懒：每格互不重叠，擦一格、画一格，永远不会互相遮挡。如果是"圆形聚光灯扫过彩色背景"，你就必须知道"聚光灯下面原本是什么颜色"——纯即时模式做不到，必须重新把背景画一遍。这就是 UI 框架需要完整重绘管线的原因。

### 5.4 对照我们的实现

| 你当年做的 | 我们的对应能力 | 在哪 |
|---|---|---|
| 擦旧位置 + 画新位置 | **脏区登记**：绘制时记录实际改了哪些像素 | `RenderDirtyRegion` |
| 只把变化区域交给屏幕 | **脏区回贴**：用上次完整结果只覆盖变化的一块 | `RenderCanvas.CopyFrom` |
| 手动判断"旧格 ∪ 新格" | **包围盒并集** | `CompositionDocument.RenderIncremental` |
| 手动保证旧位置下面的内容正确 | **分层合成**：先画背景层再画前景层 | 图层离屏合成（REND-18，规划中） |

**一句话**：你发明的玩法，就是现代 UI 框架"脏区重绘"的雏形；区别是你靠人脑判断，框架靠界面树自动算。

---

## 6. 应该拆几个包？谁负责哪一层？

先给结论：

> **拆成 5+1 个主包**：图像库（现状）、UI 框架核心、渲染内核、每平台一个桥接、一个元包。**UI 层不应放进 NewLife.Imaging。**

### 6.1 为什么不放进 Imaging（客观评估）

**支持"放进去"的理由：**

1. 你要"一个包搞定跨平台"，少装几个包确实省心。
2. Imaging 已有渲染内核（`RenderCanvas`、光栅器、字形、脏区），放进去复用最充分。
3. 现在就有 `Rendering`、`Composition`，很难说"它只是图像库"。

**支持"分开"的理由（我倾向这个）：**

1. **职责不同**：图像库关心"一张图怎么读写、怎么算"，UI 框架关心"用户怎么点、界面怎么变"。两者的测试方式、版本节奏、缺陷类型都不一样。
2. **依赖方向会反过来**：现在 `Drawing`/`Rendering` **依赖** `Codecs`/`Processing`（`RenderCanvas` 直接用 `ImageCodecs` 编码、用 `ImagePixels` 转换格式，共 17 个文件）。UI 放进 Imaging，就会变成"UI 依赖编解码"，而**编解码不应该依赖 UI**。靠命名空间约定维持边界，一旦写错就破坏整个分层。
3. **包体积**：编解码有约 5.4 万行（含 HEIC / AVIF / JPEG XL 等重型格式），UI 核心加控件集也不会小。绑在一起，只用图像的用户背着 UI，只用 UI 的用户背着 HEIC 解码器。
4. **AOT 与平台矩阵**：编解码有 5 个目标框架，AOT 冒烟在 Linux/Windows 双跑；UI 要按平台后端独立发布，移动端还要 Android/iOS 专用 TFM。混在一起，CI 矩阵会变成笛卡尔积。
5. **行业共识**：成熟框架几乎都拆了（见 §4.2），不是因为麻烦，而是包之间**生命周期不同**——后端随操作系统测试，核心随框架版本迭代。
6. **"一个包"的诉求可以用元包解决**：元包只做"引用聚合"，不写代码。装一个元包等于装齐下面几个，用户体感和"一个包"一样。

**我的建议**：核心与后端分开，用元包兜住"一个包"的体验。

### 6.2 具体拆法

```text
现在（一个包）
└─ NewLife.Imaging
     ├─ 像素模型 / 内存
     ├─ 编解码（Codecs）
     ├─ 处理（Processing）
     ├─ 元数据
     ├─ 绘制原语（Drawing）
     ├─ 状态化渲染（Rendering）
     ├─ 合成（Composition）
     └─ 字体（Fonts）

目标（5 + 1）
├─ NewLife.Imaging                 像素 / 编解码 / 处理 / 元数据        ← 现状主体，不依赖 UI
├─ NewLife.Graphics                光栅 / 绘制原语 / 文字 / 合成 / 脏区    ← 从 Imaging 抽出
├─ NewLife.Graphics.Skia           Skia 渲染后端（可选，带原生库）
├─ NewLife.UI                      界面树 / 布局 / 样式 / 控件 / 事件
├─ NewLife.UI.Win32 / .X11 / .MacOS / .Android / .iOS   每平台窗口与呈现
└─ NewLife.UI.Desktop              元包：UI + 当前桌面平台后端
```

**命名理由**：叫 `NewLife.Graphics` 而不叫 `NewLife.Imaging.Rendering`，是因为它**不依赖图像库**，只依赖"像素缓冲契约"（一个很薄的接口），游戏、图表、矢量编辑器都能单独用。若更喜欢品牌统一，也可叫 `NewLife.Drawing` 或 `NewLife.Render`。

### 6.3 各包负责哪一层（对照十环节）

| 包 | ①事件 | ②命中 | ③派发 | ④失效 | ⑤布局 | ⑥绘制指令 | ⑦光栅 | ⑧脏区回贴 | ⑨呈现 | ⑩显示 |
|---|:--:|:--:|:--:|:--:|:--:|:--:|:--:|:--:|:--:|:--:|
| **NewLife.Imaging** | | | | | | | | | | — |
| **NewLife.Graphics** | | | | | | ✅ | ✅ | ✅ | | |
| **NewLife.UI** | ✅ | | ✅ | ✅ | | 调用 Graphics | | | | |
| **NewLife.UI.Win32 / X11 / macOS / Android / iOS** | 采集 ✅ | ✅ | 送 UI | | | | | 调用 CopyFrom | ✅ | |
| **NewLife.Graphics.Skia** | | | | | | ✅（替代原生） | ✅ | | | |

> `NewLife.Graphics` 负责 ⑥⑦⑧；`NewLife.UI` 负责 ①③④⑤ 并把 ⑥ 委托给 Graphics；平台包负责 ①②⑨ 的"采集与呈现"。

### 6.4 拆分最难的一步：Drawing/Rendering 现在依赖 Codecs

代码里 `RenderCanvas`、`CompositionDocument`、`RenderImageShader` 等 17 个文件用了 `using NewLife.Imaging.Processing` 或 `NewLife.Imaging.Codecs`。要把 `Graphics` 独立，必须先理顺：

| 当前依赖 | 具体用途 | 拆分办法 |
|---|---|---|
| `RenderCanvas.cs` → `ImageCodecs` | 编码 GIF 等 | 移到 `GifRenderWriter`（合成层），Graphics 不碰编解码 |
| `CompositionDocument` / `CollageBuilder` → `ImageCodecs` | 保存结果文件 | 保留在 `NewLife.Imaging` 的 `Composition`，或改为"返回帧交给调用方编码" |
| `Drawing` → `ImagePixels`（格式转换） | 像素读写 | 把"按像素格式读写"下沉成 Graphics 自己的像素工具，或引入薄接口 |
| `RenderImageShader` → `ImagePixels` | 采样与格式转换 | 同上 |
| `ProcessPipeline` / `LongImageSlicer` / `TilePyramid` → `Processing` | 处理算子 | 把处理算子留在 Imaging；Graphics 只接收"已经是像素的帧" |

**拆分不是改个 csproj 引用，而是把双向依赖理顺成单向**：

```text
NewLife.Imaging ──(可选依赖)──► NewLife.Graphics
       ▲                                ▲
       │                                │
       └──── NewLife.UI ────────────────┘
```

注意方向：**Graphics 不依赖 Imaging**，Imaging 可以为"水印、验证码"等场景选择依赖 Graphics，但编解码本身不需要它。

### 6.5 和 Avalonia / Flutter 的对照

| 我们的包 | Avalonia 对应 | Flutter 对应 |
|---|---|---|
| `NewLife.Graphics` | `Avalonia.Base` + `Avalonia.Skia` 的渲染部分 | engine（光栅 + 文字） |
| `NewLife.UI` | `Avalonia.Base` + `Avalonia.Controls` | framework（widgets/render/gestures） |
| `NewLife.UI.Win32` | `Avalonia.Win32` | Windows embedder |
| `NewLife.UI.X11` | `Avalonia.X11` | Linux embedder |
| `NewLife.UI.MacOS` | `Avalonia.Native` | macOS embedder |
| `NewLife.UI.Android` / `.iOS` | `Avalonia.Android` / `Avalonia.iOS` | Android / iOS embedder |
| `NewLife.Graphics.Skia` | `Avalonia.Skia`（同一个东西） | 已被 Impeller 取代 |
| 主题包 | `Avalonia.Themes.Fluent` | Material / Cupertino |

我们的拆分方式与行业主流一致。这不是为了学谁，而是"平台差异必须隔离"这一事实决定的。

### 6.6 推荐的推进顺序

| 阶段 | 做什么 | 为什么先做 |
|---|---|---|
| 1 | 在 Imaging 内部把 `Drawing/Rendering` 的 `Codecs/Processing` 依赖改成单向 | 不拆包也能先理顺，风险最低 |
| 2 | 抽 `NewLife.Graphics`，Imaging 改为引用它（编解码不动） | 验证拆分可行，编译与测试保持全绿 |
| 3 | 在 Graphics 之上做 `NewLife.UI` 的界面树 + 布局 + 样式 | 纯托管，可单元测试，不需要窗口 |
| 4 | 做 `NewLife.UI.Win32`，接上真实窗口 | 验证第 ⑨⑩ 环节 |
| 5 | 做 X11 / macOS，观察实际工作量 | 决定是否真有必要支持全部桌面 |
| 6 | Android / iOS 单独立项 | JNI 与 Objective-C 互操作成本最高，最后做 |
| 7 | 出 `NewLife.UI.Desktop` 元包 | 给应用开发者"一个包"的体验 |

---

## 7. 常见疑问

**Q：拆成这么多包，用户岂不是很难选？**
提供元包：桌面应用加 `NewLife.UI.Desktop` 即可，移动应用加 `NewLife.UI.Android`/`.iOS`。普通用户不需要知道后面有几个包。

**Q：Skia 后端可不可以不做？**
可以。`NewLife.Graphics` 自带纯托管光栅；`Graphics.Skia` 只在"需要更高质量特效 + 接受原生依赖"时作为可选升级。这与 Imaging 现有设计原则一致（托管默认，原生可选）。

**Q：能不能只做 Windows？**
可以，而且我建议先这样。五大平台的统一抽象很诱人，但 Linux（X11 与 Wayland 并存）、macOS（Objective-C 互操作）、Android（JNI + Activity 生命周期）每个都是独立的大工程。先做 Windows 验证"包的结构是对的"，再把同样的接口复制过去。

**Q：我们的 UI 会不会变成另一个 Avalonia？**
不会，也不应该。目标是"轻量、够用"：重绘制、轻表单的场景（图像编辑器、日志台、监控面板、报表）优先，控件只做高频的十几个。**做小而精，不做大而全。**

---

## 8. 下一步

代码上已完成三件与平台无关的优化（基准、文字热路径、脏区回放）。下一步按 §6.6 的阶段 1~3 推进：先理顺依赖，再抽 `NewLife.Graphics`，最后做 `NewLife.UI` 的界面树与布局。
