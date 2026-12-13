# NewLife.Imaging - مكتبة معالجة صور وتصيير ثنائي الأبعاد مُدارة بالكامل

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
🌐 [English](README.md) | [简体中文](README.zh-CN.md) | [繁體中文](README.zh-TW.md) | [Español](README.es.md) | [Deutsch](README.de.md) | [日本語](README.ja.md) | [Français](README.fr.md) | [Português](README.pt.md) | [Русский](README.ru.md) | [한국어](README.ko.md)
<!-- lang:end -->

> قد تتأخر هذه الترجمة عن [النسخة الإنجليزية](README.md).

مكتبة .NET لمعالجة الصور والتصيير ثنائي الأبعاد مُدارة بالكامل: برامج ترميز JPEG وPNG وGIF وBMP وICO وQOI وPNM وTGA وHDR وEXR وPSD، ومعالجة البكسلات، وبدائيات الرسم، والتصيير ثنائي الأبعاد بحالة، وتعبئة المتجهات البسيطة، والبيانات الوصفية، دون أي تبعيات أصلية افتراضيًا. تُقدَّم حزمة التصيير (المُحوِّل النقطي، وبدائيات الرسم، وتخطيط النص، والتركيب والمناطق المتغيرة) كنواة قابلة لإعادة الاستخدام؛ بينما يوجد إطار واجهة المستخدم الذي يبني شجرة العناصر والتخطيط وعناصر التحكم فوقها في مستودع مستقل هو [NewLife.UI](https://github.com/NewLifeX/NewLife.UI).

المصدر: https://github.com/NewLifeX/NewLife.Imaging  
NuGet: `NewLife.Imaging`

## البدء السريع

```bash
dotnet add package NewLife.Imaging
```

```csharp
using NewLife.Imaging;

var frame = ImageFrame.Create(640, 480, PixelFormat.Rgb24);
var row = frame.GetRowSpan(0);
row[0] = 255;
Console.WriteLine(ImageInfo.From(frame));

// فك ترميز ملف JPEG أو PNG أو GIF أو BMP أو TIFF أو WebP أو ICO أو QOI أو PNM
var photo = NewLife.Imaging.Codecs.ImageCodecs.Decode(File.ReadAllBytes("photo.jpg"));

// إنشاء رمز تحقق لصفحة تسجيل الدخول
var captcha = NewLife.Imaging.Drawing.CaptchaGenerator.Generate();
File.WriteAllBytes("captcha.png", captcha.ToPng());

// رسم مشهد ثنائي الأبعاد بحالة (أشكال، تدرجات، صور، نص) دون أي تبعيات أصلية
var canvas = new NewLife.Imaging.Rendering.RenderCanvas(photo);
canvas.FillRect(16, 16, 220, 96, new NewLife.Imaging.Rendering.RenderPaint { Color = ImageColor.FromArgb(160, 0, 0, 0) });
```

الأهداف: `net45`, `netstandard2.0`, `netstandard2.1`, `net8.0`, `net8.0-windows10.0.19041.0`.

## الميزات

توفّر المكتبة نموذج البكسل وعقد برامج الترميز ومعالجة البكسلات وبدائيات الرسم ومحرك عرض ثنائي الأبعاد بحالة وبرامج ترميز مُدارة بالكامل. تقوم JPEG وPNG وGIF وBMP وICO وQOI وPNM وTIFF (baseline، وDeflate/LZW/PackBits، و8/16/32 بت عائمة، وCMYK) بالترميز وفك الترميز في الحزمة الرئيسية؛ ويدعم WebP ترميز/فك ترميز VP8L بلا فقد، وترميز/فك ترميز VP8 مع فقد للإطار المفتاحي مع قناة ألفا، ورسوم VP8/VP8L المتحركة، ويدعم JPEG ترميز/فك ترميز CMYK. وتدعم GIF وICO وTIFF وWebP وAPNG قراءة وكتابة إطارات متعددة. تغطي البيانات الوصفية كتل EXIF/XMP/IPTC/ICC الخام، ونماذج علامات EXIF/IPTC/XMP، والاتجاه، وDPI، وكتل نص PNG، وتعليقات JPEG. ويتم اكتشاف تسريع OpenCL وnvJPEG الاختياري أثناء التشغيل مع الرجوع إلى المسارات المُدارة عند عدم توفره. كما تتضمن الحزمة الرئيسية برامج ترميز TGA وRadiance HDR، وفك ترميز OpenEXR، وقراءة/كتابة PSD/PSB المسطحة. إن ترميز/فك ترميز HEIC هو برنامج ترميز HEVC intra مُدار بالكامل داخل المستودع (Main/Main 10، و4:2:0 وأحادي اللون، والشبكات، وألفا، وإلغاء الحجب، وSAO، وWPP) دون أي حزمة ترميز خارجية؛ وفك ترميز JBIG2 مضمّن في الحزمة الرئيسية كتطبيق مستقل؛ ويتم ترميز/فك ترميز JPEG 2000 بشكل مُدار بالكامل في الحزمة الرئيسية (JP2/J2K، و5/3 بلا فقد و9/7 مع فقد، و8/16 بت)؛ ويتم ترميز JPEG XL وفك ترميزه المعياري بلا فقد بشكل مُدار بالكامل في الحزمة الرئيسية (إطار واحد، وتدرج رمادي/RGB/ألفا، و8/16 بت، وLZ77، والمتوقع المرجّح، واللوحة، وRCT، وSqueeze، ومتعدد المجموعات، مع التحقق بكسل بكسل مقابل libjxl)، بينما يرجع VarDCT والرسوم المتحركة إلى مكتبة libjxl النظامية؛ وفك ترميز AVIF مُدار بالكامل لصور AV1 intra الثابتة، مع مكتبات النظام (WIC/ImageIO/libheif) كبديل، ويستخدم ترميز AVIF مكتبة libheif النظامية، مع تأجيل ترميز AVIF المُدار بالكامل. كما يدعم PNG الترميز المتدفق الحقيقي سطراً بسطر عبر `IImageStreamingEncoder`.

## الأداء

يقارن الاختبار القياسي `NewLife` بالمنافسين على المسار الافتراضي. على i9-10900K، تستغرق مجموعة صور 256² نحو 0.66 مللي ثانية لفك ترميز PNG و1.21 مللي ثانية لفك ترميز JPEG، بينما يستغرق ترميز PNG وJPEG نحو 2.55 و0.96 مللي ثانية. تُتحقق مسارات التسريع الاختيارية بشكل منفصل ولا تدخل في المقارنة الافتراضية. الجداول الكاملة في [اختبارات الأداء](Doc/性能测试.md) و[تحليل المنافسين](Doc/竞品分析.md).

<details>
<summary><b>ترميز الصور وفك ترميزها</b></summary>

| الإمكانية | القيمة المقدمة |
| --- | --- |
| نموذج إطار الصورة | مخزن مسطح واحد وتنسيق بكسل واحد واصطلاح واحد للخطوة تشترك فيه جميع مكتبات NewLife |
| تنسيقات البكسل | Gray/RGB/BGR/RGBA/BGRA 8 بت، وGray/RGB/RGBA 16 بت، وGray/RGB/RGBA عائمة، وCMYK32 مع تخطيط بايتات صريح |
| عقد برنامج الترميز | `IImageDecoder` / `IImageEncoder` وسجل `ImageCodecs` آمن للخيوط للبحث بالامتداد والبايت السحري |
| JPEG وPNG وGIF وBMP وICO وQOI وPNM | ترميز وفك ترميز مُدار بالكامل |
| WebP وTIFF | ترميز وفك ترميز مُدار بالكامل: VP8L بلا فقد، وVP8 مع فقد للإطار المفتاحي مع قناة ألفا، والرسوم المتحركة؛ وTIFF مع Deflate/LZW/PackBits و8/16/32 بت وإطارات متعددة |
| PSD/PSB | ترميز/فك ترميز مسطح مُدار بالكامل: يقرأ صوراً مدمجة 8 بت RGB/تدرج رمادي/CMYK/مفهرسة (غير مضغوطة أو RLE)، ويكتب PSD مسطح RGB/تدرج رمادي؛ لا يحلّل الطبقات والأقنعة |
| TGA وHDR وEXR | ترميز/فك ترميز TGA وRadiance HDR؛ فك ترميز OpenEXR بالمسح السطري (قنوات half/float، وNONE/RLE/ZIP) |
| nvJPEG اختياري | فك ترميز nvJPEG عند توفر CUDA 12.x، مع الرجوع إلى فك الترميز المُدار |
| التعرّف على التنسيق | اكتشاف البايت السحري عبر `FindByData` لجميع التنسيقات المدعومة |

</details>

<details>
<summary><b>معالجة الصور</b></summary>

المنفّذ حاليًا: تحويل تنسيق البكسل، وتغيير الحجم بأقرب جار وثنائي وثلاثي التكعيب ومتوسط المساحة، والقص وتوسيع اللوحة، والتدوير بزوايا قائمة وبأي زاوية، والقلب، وضبط السطوع والتباين وغاما والتشبّع والقنوات، والتدرّج الرمادي وثنائية Otsu، والالتفاف (تمويه وتمويه غاوسي وزيادة حدة وSobel)، والضرب المسبق وتركيب Porter-Duff، والمدرّج الرسمي والمستويات التلقائية والموازنة، وتكميم لوحة الألوان مع التذرير، وتمويه غاوسي اختياري عبر OpenCL.

| الإمكانية | القيمة المقدمة |
| --- | --- |
| تحويل تنسيق البكسل | التنقل بين RGB وBGR وRGBA وBGRA وتدرّج الرمادي دون مغادرة النموذج |
| تغيير الحجم والقص | أقرب جار، وثنائي، وثلاثي التكعيب، ومتوسط المساحة؛ والقص المستطيل وتوسيع اللوحة |
| التدوير والقلب | مسارات بزاوية قائمة دون فقدان، وتدوير بزاوية حرة |
| ضبط الألوان | السطوع والتباين والتشبّع وغاما لكل قناة |
| تدرّج الرمادي والحد | تدرّج رمادي مرجّح، وحدّ ثابت، وثنائية Otsu |
| الالتفاف | تمويه متوسط وغاوسي، وزيادة الحدة، وكشف الحواف Sobel |
| تركيب ألفا | الضرب المسبق والضرب العكسي وأوضاع Porter-Duff الشائعة |
| المدرّج الرسمي والتكميم | مستويات تلقائية، وموازنة، وتكميم لوحة الألوان، والتذرير |
| تسريع OpenCL | تمويه غاوسي اختياري عبر OpenCL على net8.0+ مع رجوع تلقائي إلى CPU |

</details>

<details>
<summary><b>بدائيات الرسم</b></summary>

المنفّذ حاليًا: مسح اللوحة وملؤها، وخطوط Bresenham، والمستطيلات، وأشكال مضادة للتعرج، وحروف نقطية، وتحويلات الحروف، وصور التحقق، والتدرجات، وتعبئة المسارات الدنيا، وتشويه الموجة.

| الإمكانية | القيمة المقدمة |
| --- | --- |
| الأشكال الأساسية | خطوط ومستطيلات ودوائر وأشكال بيضاوية ومضلعات تُرسم مباشرة على الإطار |
| التنعيم | مزج قائم على التغطية للخطوط وحواف المضلعات |
| النص النقطي | خط ASCII نقطي مدمج 8x8 قابل للتحجيم (مثل إخراج 8x16) مع ألوان المقدمة والخلفية |
| تركيب الصور | نسخ نقطي، ورسم محجّم، ومزج ألفا، وكتابة معتمة |
| صور التحقق | رمز عشوائي مع خطوط ونقاط ضوضاء، جاهز لصفحات دخول الإدارة |
| القص والأقنعة | مناطق قص مستطيلة وأقنعة أحادية القناة |
| التدرّجات | تدرّجات خطية وشعاعية مع نقاط ألوان متعددة |

</details>

<details>
<summary><b>محرك التصيير ثنائي الأبعاد</b></summary>

لوحة تصيير نقطية على المعالج فوق نموذج البكسلات: فرش، ومكدّسات تحويل وقص، وممرات بسماكة، ومظللات، وأنماط مزج، وتنسيق نص. مُدارة بالكامل ومتوافقة مع NativeAOT؛ دون طبقة توافق SkiaSharp أو خلفية GPU أو تحليل SVG/PDF.

| الإمكانية | القيمة المقدمة |
| --- | --- |
| لوحة التصيير | `RenderCanvas` مع Save/Restore، وإزاحة/تحجيم/تدوير/إمالة/تسلسل مصفوفات، وقص المستطيل/الممر |
| نموذج الفرشاة | `RenderPaint` يجمع اللون والعتامة والتعبئة/الحد والسماكة وأطراف الخط ووصلاته وحد miter والشرطات والمظلل ونمط المزج |
| تفاصيل الحد | السماكة، وأطراف butt/round/square، ووصلات miter/round/bevel، والشرطات، مع مساعدات المستطيل والقطع الناقص والخط |
| المظللات | لون مصمت، وتدرجات خطية/شعاعية/ماسحة (Clamp/Repeat/Mirror)، وتبليط الصور |
| أنماط المزج | 13 نمط Porter-Duff و11 قابلة للفصل و4 غير قابلة للفصل وفق مواصفة W3C |
| الصور | رسم بمصفوفة أفينية أو مستطيل هدف، مع أخذ عينات الجار الأقرب/الخطي |
| النص | `RenderFont`/`RenderFontCollection` مع احتياطي حسب نقطة الكود، ومقاييس التقدم وkern، والالتفاف والمحاذاة، ونص معبأ أو محدّد |
| الرسوم المتحركة | `GifRenderWriter` يعيد استخدام مرمّز GIF المُدار لكتابة إطارات الرسوم المتحركة |

</details>

<details>
<summary><b>البيانات الوصفية</b></summary>

| الإمكانية | القيمة المقدمة |
| --- | --- |
| EXIF | قراءة وكتابة وسوم الكاميرا والوقت والتعريض وGPS |
| ملفات ICC | قراءة ملفات ICC الخام من PNG/JPEG/TIFF/WebP وتضمينها عند ترميز PNG/JPEG/WebP؛ لا إدارة ألوان |
| DPI والحجم الفيزيائي | الدقة الأفقية والعمودية (DPI) محوّلة إلى البوصة |
| الاتجاه | قراءة اتجاه EXIF وتدوير البكسلات تلقائيًا |
| معلومات الحركة | تأخيرات الإطارات وعدد التكرارات في GIF وWebP؛ تُطبَّق طرق التخلص أثناء فك الترميز |
| كتل النص | قراءة PNG tEXt/zTXt/iTXt؛ كتابة tEXt وiTXt (XMP)؛ قراءة وكتابة JPEG COM |

</details>

<details>
<summary><b>المحوّلات</b></summary>

| الإمكانية | القيمة المقدمة |
| --- | --- |
| System.Drawing | جسر من `Bitmap` إلى `ImageFrame` للشيفرة القديمة الخاصة بـ Windows |
| WinUI 3 | جسر الصور النقطية للواجهة عبر `SoftwareBitmap`؛ جسرا WPF وAvalonia خارج النطاق |
| HEIC وAVIF وJPEG 2000 | ترميز/فك ترميز HEIC هو برنامج ترميز HEVC intra داخل المستودع (8/10 بت، وألفا، وشبكات، وصور مصغّرة، وICC/EXIF/XMP، وخرائط كسب ISO)؛ وفك ترميز AVIF مُدار بالكامل لصور AV1 intra الثابتة مع libheif النظامية كبديل؛ ويستخدم ترميز AVIF مكتبة libheif النظامية؛ ويتم ترميز/فك ترميز JPEG 2000 بشكل مُدار بالكامل في الحزمة الرئيسية مع OpenJPEG النظامية كبديل؛ وفك ترميز JBIG2 في الحزمة الرئيسية |
| AVIF وJPEG XL | فك ترميز AVIF مُدار بالكامل لصور AV1 intra الثابتة مع libheif/WIC النظامية كبديل؛ ويستخدم ترميز AVIF مكتبة libheif النظامية. ترميز/فك ترميز JPEG XL مُدار بالكامل افتراضياً (معياري بلا فقد لإطار واحد)، ويرجع VarDCT والرسوم المتحركة إلى libjxl النظامية؛ وترميز الرسوم المتحركة غير مُنفّذ |
| SkiaSharp | جسور `SKBitmap` و`SKImage` لحزم Skia الحالية |
| برامج ترميز أصلية | يغلّف `NewLife.Imaging.Native` مكتبات النظام libjpeg-turbo/libpng/libwebp/libwebpdemux/libtiff عبر `NativeCodecs.RegisterNative()`، بما في ذلك فك ترميز WebP المتحرك؛ لا تُرفَق ثنائيات RID، ويلزم تثبيتها على النظام |
| برامج ترميز مدمجة | JPEG وPNG وGIF وBMP وTIFF وWebP وPSD/PSB وTGA وHDR وEXR وICO وQOI وPNM وHEIC وJPEG 2000 وJPEG XL ترمّز/تفكّ الترميز، وAVIF وJBIG2 تفكّ الترميز، داخل الحزمة الرئيسية؛ دون تبعية لبرامج ترميز أصلية |
| VideoFrame | محوّلات إطارات الفيديو المنفّذة في مستودع NewLife.Video |
| Office وCube وVision | نموذج بكسلات مشترك للمستندات ولوحات الإدارة وخطوط معالجة الرؤية |

</details>

## خريطة المنظومة

NewLife منظومة متعدّدة الطبقات من مشاريع مفتوحة المصدر تُصدَر بإصدارات مستقلة. الخريطة أدناه مشتركة حرفيًا بين جميع مستودعات NewLife؛ وكل مشروع يرتبط بمستودعه وبحزمته الرئيسية على NuGet.

| المشروع | الوظيفة | التنزيلات |
| --- | --- | --- |
| **الأساس** | | |
| [NewLife.Core](https://github.com/NewLifeX/X) | التسجيل والتهيئة والتخزين المؤقت والشبكات والتسلسل والجدولة وتتبّع أداء APM. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Core?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Core) |
| [NewLife.XCode](https://github.com/NewLifeX/NewLife.XCode) | وسيط بيانات: جداول واحدة بمستوى عشرات المليارات من الصفوف، تقسيم تلقائي للجداول، فصل القراءة عن الكتابة، وأكثر من 10 قواعد بيانات. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.XCode?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.XCode) |
| [NewLife.Net](https://github.com/NewLifeX/NewLife.Net) | مكتبة شبكات عالية الأداء: 1.77 مليون pps / 14.5 Gbps على جهاز واحد (TCP 1KB، 2026-10)، و4 ملايين اتصال TCP طويل الأمد. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Net?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Net) |
| [NewLife.Remoting](https://github.com/NewLifeX/NewLife.Remoting) | إطار اتصال بروتوكولي وRPC لتطبيقات العميل/الخادم وأجهزة إنترنت الأشياء. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Remoting?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Remoting) |
| [NewLife.Agent](https://github.com/NewLifeX/NewLife.Agent) | يثبّت تطبيقات .NET كخدمات حارسة لنظام التشغيل: خدمات Windows وsystemd في Linux. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Agent?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Agent) |
| [NewLife.Templates](https://github.com/NewLifeX/NewLife.Zero) | قوالب مشاريع `dotnet new` للطرفية وweb وAPI والخدمات والبيانات وإنترنت الأشياء. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Templates?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Templates) |
| **البيانات والمراسلة** | | |
| [NewLife.Redis](https://github.com/NewLifeX/NewLife.Redis) | عميل Redis بزمن استجابة بالميكروثانية، وملايين العمليات في الثانية، وقوائم رسائل مدمجة. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Redis?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Redis) |
| [NewLife.RocketMQ](https://github.com/NewLifeX/NewLife.RocketMQ) | عميل RocketMQ مُدار بالكامل لـ Apache RocketMQ وخدمة رسائل Alibaba Cloud. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.RocketMQ?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.RocketMQ) |
| [NewLife.MQTT](https://github.com/NewLifeX/NewLife.MQTT) | عميل وخادم MQTT، بما في ذلك الاتصال بـ Alibaba Cloud IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.MQTT?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.MQTT) |
| [NewLife.NovaDb](https://github.com/NewLifeX/NewLife.NovaDb) | قاعدة بيانات هجينة بلغة C#: مدمجة أو شبكية، وعلائقية، وسلاسل زمنية، وقائمة رسائل، وKV في واحد. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.NovaDb?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.NovaDb) |
| [NewLife.MySql](https://github.com/NewLifeX/NewLife.MySql) | برنامج تشغيل MySql وطبقة مساعدة مبنية على مكدّس بيانات NewLife. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.MySql?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.MySql) |
| [NewLife.TDengine](https://github.com/NewLifeX/NewLife.TDengine) | برنامج تشغيل TDengine ADO.NET مُدار بالكامل، يدعم نقل REST وWebSocket وRPC الأصلي دون أي اعتماديات أصلية. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.TDengine?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.TDengine) |
| [NewLife.Presto](https://github.com/NewLifeX/NewLife.Presto) | برنامج تشغيل Presto/Trino ADO.NET مكتوب بلغة C# خالصة، بلا اعتماديات خارجية ومع تكامل XCode ORM. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Presto?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Presto) |
| **Web والأنظمة الموزّعة** | | |
| [NewLife.Cube](https://github.com/NewLifeX/NewLife.Cube) | إطار منصة إدارة سريعة: الصلاحيات، والدخول الموحّد SSO، وخادم OAuth، وتوليد واجهات CRUD. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Cube?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Cube) |
| [NewLife.Cube.React](https://github.com/NewLifeX/NewLife.Cube.React) | نموذج واجهة أمامية منفصلة لـ Cube: خلفية WebAPI مع Swagger وعملاء React وVue وBlazor. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Cube.React?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Cube.React) |
| [Stardust](https://github.com/NewLifeX/Stardust) | منصة خدمات موزّعة: إدارة العقد، وAPM، ومركز الإعدادات، ومركز التسجيل، ومركز النشر. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Stardust?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Stardust) |
| [AntJob](https://github.com/NewLifeX/AntJob) | منصة موزّعة للمهام وجدولة البيانات الفورية، مع التقسيم وإعادة المحاولة وإعادة التعبئة. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.AntJob?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.AntJob) |
| **الذكاء الاصطناعي والرؤية** | | |
| [NewLife.AI](https://github.com/NewLifeX/NewLife.AI) | عميل موحّد لـ 46 مزوّد LLM بالإضافة إلى ChatAI، تطبيق ويب جاهز للمحادثة. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.AI?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.AI) |
| [NewLife.Imaging](https://github.com/NewLifeX/NewLife.Imaging) | أساس معالجة صور مُدار بالكامل: نموذج البكسل وعقود الترميز والرسم والبيانات الوصفية دون اعتماديات أصلية. | — |
| [NewLife.Vision](https://github.com/NewLifeX/NewLife.Vision) | خوارزميات الرؤية: OCR والباركود وكشف الأجسام والتعرّف على الوجوه فوق NewLife.Imaging. | — |
| [NewLife.ML](https://github.com/NewLifeX/NewLife.ML) | تعلّم آلي جدولي لـ .NET: حوّل جداول قواعد البيانات وأوراق Excel إلى نماذج تنبؤ وتصنيف جاهزة للنشر. | — |
| **الصناعة وإنترنت الأشياء** | | |
| [NewLife.IoT](https://github.com/NewLifeX/NewLife.IoT) | مكتبة معايير إنترنت الأشياء التي تعرّف عقود البروتوكولات وتجريدات الأجهزة. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.IoT?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.IoT) |
| [NewLife.Modbus](https://github.com/NewLifeX/NewLife.Modbus) | تنفيذ Modbus TCP/RTU/ASCII فوق NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Modbus?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Modbus) |
| [NewLife.Siemens](https://github.com/NewLifeX/NewLife.Siemens) | بروتوكول Siemens PLC فوق NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Siemens?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Siemens) |
| [NewLife.Omron](https://github.com/NewLifeX/NewLife.Omron) | بروتوكول Omron PLC فوق NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Omron?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Omron) |
| [NewLife.Melsec](https://github.com/NewLifeX/NewLife.Melsec) | بروتوكول Mitsubishi Melsec PLC فوق NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Melsec?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Melsec) |
| [NewLife.Schneider](https://github.com/NewLifeX/NewLife.Schneider) | برنامج تشغيل اتصال PLC من شنايدر مبني على Modbus TCP. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Schneider?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Schneider) |
| [NewLife.OPC](https://github.com/NewLifeX/NewLife.OPC) | عميل OPC للوصول إلى البيانات الصناعية. | — |
| [NewLife.BACnet](https://github.com/NewLifeX/NewLife.BACnet) | مكدّس بروتوكول BACnet لأتمتة المباني. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.BACnet?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.BACnet) |
| [NewLife.LoRa](https://github.com/NewLifeX/NewLife.LoRa) | بروتوكول LoRaWAN منخفض الطاقة للغاية لاتصالات إنترنت الأشياء بعيدة المدى. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.LoRa?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.LoRa) |
| [ZeroIoT](https://github.com/NewLifeX/ZeroIoT) | منصة إنترنت أشياء مفتوحة المصدر وخفيفة، مع إدارة البوابات والأجهزة. | — |
| **تليماتيكا المركبات** | | |
| [NewLife.JT808](https://github.com/NewLifeX/NewLife.JT808) | بروتوكول تحديد مواقع المركبات JT/T 808: أكثر من 70 جسم رسالة، 2011/2013/2019. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT808?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT808) |
| [NewLife.JT809](https://github.com/NewLifeX/NewLife.JT809) | بروتوكول JT/T 809 بين المنصات لجهات إدارة النقل. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT809?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT809) |
| [NewLife.JT1078](https://github.com/NewLifeX/NewLife.JT1078) | فيديو داخل المركبة JT/T 1078: تحليل RTP وإعادة التجميع إلى FLV/fMP4 والبث المباشر. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT1078?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT1078) |
| **مكوّنات المجال** | | |
| [NewLife.Office](https://github.com/NewLifeX/NewLife.Office) | حزمة واحدة لـ Excel وWord وPPT وPDF وأكثر من 15 صيغة مستندات. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Office?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Office) |
| [NewLife.Audio](https://github.com/NewLifeX/NewLife.Audio) | صوت عبر المنصات: مرمّزات، وإدخال/إخراج الأجهزة، وDSP، وحاويات، وبث. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Audio?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Audio) |
| [NewLife.Video](https://github.com/NewLifeX/NewLife.Video) | مرمّزات الفيديو وصيغ الحاويات ومعالجة الإطارات والبث. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Video?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Video) |
| [NewLife.Map](https://github.com/NewLifeX/NewLife.Map) | واجهة موحّدة فوق Baidu وAMap وTencent وTianditu مع الترميز الجغرافي وتحويل الإحداثيات. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Map?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Map) |
| [NewLife.IP](https://github.com/NewLifeX/NewLife.IP) | تحديد الموقع الجغرافي لعناوين IPv4 بقاعدة بيانات غير متصلة مُعيّنة في الذاكرة، وواجهة API عبر الإنترنت كبديل. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.IP?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.IP) |
| [NewLife.Holiday](https://github.com/NewLifeX/NewLife.Holiday) | مكتبة للتعرف على الأعياد الصينية وأيام العمل المعدّلة، مع بيانات سنوية مدمجة ودعم للأعياد القمرية، وتعمل دون اتصال بالكامل. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Holiday?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Holiday) |
| **الأدوات والمنتجات** | | |
| [CrazyCoder](https://github.com/NewLifeX/XCoder) | صندوق أدوات المطوّر: الشبكات والمنفذ التسلسلي والتشفير والتعبيرات النمطية وModbus وMQTT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.XCoder?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.XCoder) |
| [NewLife.UnitTest](https://github.com/NewLifeX/NewLife.UnitTest) | امتدادات لاختبارات الوحدة: فئات أساسية واختبارات معتمدة على البيانات ومساعدة في حقن التبعيات. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.UnitTest?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.UnitTest) |
| [GitCandy](https://github.com/NewLifeX/GitCandy) | نظام استضافة ذاتية لإدارة الشيفرة المصدرية Git. | — |
| [LuckyClover](https://github.com/NewLifeX/LuckyClover) | يثبّت بيئة تشغيل .NET المطابقة تلقائيًا عند التشغيل من مضيف أقدم. | — |

> تعرض الشارات الحزمة الرئيسية لكل مشروع؛ أما حزم السمات والإضافات والحزم التابعة فمذكورة في صفحاتها على NuGet. الحزم التي تتجاوز 30 حزمة وغير المذكورة هنا (FTP وإضافات Office وبرامج تشغيل البروتوكولات وغيرها) متاحة في [منظمة NewLifeX](https://github.com/NewLifeX) وعلى [newlifex.com](https://newlifex.com).

## التوثيق

| المستند | الوصف |
| --- | --- |
| [المتطلبات](Doc/需求文档.md) | الرؤية والأهداف الأساسية وتقسيم الوحدات |
| [قائمة الميزات](Doc/模块清单.md) | حالة التنفيذ والاختبارات والتوثيق |
| [مصفوفة دعم الصيغ](Doc/格式支持矩阵.md) | الترميز/فك الترميز لكل صيغة، ومسارات الإدارة/النظام، وnvJPEG الاختياري ومتطلبات النظام الأساسي |
| [التصميم المعماري](Doc/架构设计.md) | البنية والحدود وقرارات التصميم الرئيسية |
| [اختبار التوافق](Doc/功能与兼容性测试.md) | مصفوفة سبع أجهزة، الاعتماد، مقارنة المنافسين وكشف التسريع الاختياري |
| [الأداء](Doc/性能测试.md) | منهجية القياس وسجل التحسين لكل جولة |
| [تحليل المنافسين](Doc/竞品分析.md) | مقارنة مع مكتبات الصور الرئيسية في .NET |
| [دليل السيناريوهات](Doc/常用场景指南.md) | وصفات قابلة للتنفيذ للتصغير والتحويل والضغط والصور المصغرة والبيانات الوصفية والنص |
| [سجل التغييرات](Doc/ChangeLog.md) | تاريخ الإصدارات |
| [دورة الرسوميات وواجهة المستخدم](https://github.com/NewLifeX/NewLife.UI/blob/master/Doc/图形与UI教程.md) | خط معالجة الرسوميات ذو المراحل العشر وكيف يغذي نواة معالجة الصور إطار عمل واجهة المستخدم |
| [أمثلة](Samples/ImagingDemo) | مثال وحدة تحكم قابل للتشغيل |

## المساهمة

نرحّب بالمشكلات وطلبات السحب. يُرجى تشغيل الفحوصات نفسها التي تجريها CI قبل الإرسال:

```bash
dotnet build -c Release
dotnet test -c Release
pwsh -File Tools/Scripts/check-readmes.ps1
```

## الترخيص

[ترخيص MIT](LICENSE)
