# NewLife.Imaging - Библиотека обработки изображений и 2D-рендеринга на чистом управляемом коде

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
🌐 [English](README.md) | [简体中文](README.zh-CN.md) | [繁體中文](README.zh-TW.md) | [Español](README.es.md) | [Deutsch](README.de.md) | [日本語](README.ja.md) | [Français](README.fr.md) | [Português](README.pt.md) | [한국어](README.ko.md) | [العربية](README.ar.md)
<!-- lang:end -->

> Перевод может отставать от [английской версии](README.md).

Библиотека изображений и 2D-рендеринга для .NET на чистом управляемом коде: кодеки JPEG, PNG, GIF, BMP, ICO, QOI, PNM, TGA, HDR, EXR и PSD, обработка пикселей, примитивы рисования, состояние 2D-рендеринга и минимальная векторная заливка, метаданные; нативные зависимости не требуются по умолчанию. Стек рендеринга (растеризатор, примитивы рисования, вёрстка текста, композиция и грязные регионы) предоставляется как переиспользуемое ядро; UI-фреймворк, который строит поверх него дерево элементов, компоновку и элементы управления, находится в отдельном репозитории [NewLife.UI](https://github.com/NewLifeX/NewLife.UI).

Исходный код: https://github.com/NewLifeX/NewLife.Imaging  
NuGet: `NewLife.Imaging`

## Быстрый старт

```bash
dotnet add package NewLife.Imaging
```

```csharp
using NewLife.Imaging;

var frame = ImageFrame.Create(640, 480, PixelFormat.Rgb24);
var row = frame.GetRowSpan(0);
row[0] = 255;
Console.WriteLine(ImageInfo.From(frame));

// Декодирование файла JPEG, PNG, GIF, BMP, TIFF, WebP, ICO, QOI или PNM
var photo = NewLife.Imaging.Codecs.ImageCodecs.Decode(File.ReadAllBytes("photo.jpg"));

// Генерация капчи для страницы входа
var captcha = NewLife.Imaging.Drawing.CaptchaGenerator.Generate();
File.WriteAllBytes("captcha.png", captcha.ToPng());

// Рисование сцены на холсте 2D-рендеринга (фигуры, градиенты, изображения, текст) без нативных зависимостей
var canvas = new NewLife.Imaging.Rendering.RenderCanvas(photo);
canvas.FillRect(16, 16, 220, 96, new NewLife.Imaging.Rendering.RenderPaint { Color = ImageColor.FromArgb(160, 0, 0, 0) });
```

Целевые платформы: `net45`, `netstandard2.0`, `netstandard2.1`, `net8.0`, `net8.0-windows10.0.19041.0`.

## Возможности

Библиотека содержит модель пикселей, контракт кодеков, обработку пикселей, примитивы рисования, механизм 2D-рендеринга с состоянием и чисто управляемые кодеки. JPEG, PNG, GIF, BMP, ICO, QOI, PNM и TIFF (baseline, Deflate/LZW/PackBits, 8/16/32-битные числа с плавающей точкой, CMYK) кодируют и декодируют в основном пакете; WebP поддерживает кодирование/декодирование VP8L без потерь, кодирование/декодирование VP8 с потерями по ключевому кадру с альфа-каналом и анимацию VP8/VP8L; JPEG поддерживает кодирование/декодирование CMYK. GIF, ICO, TIFF, WebP и APNG поддерживают несколько кадров при чтении и записи. Метаданные охватывают исходные блоки EXIF/XMP/IPTC/ICC, модели тегов EXIF/IPTC/XMP, ориентацию, DPI, текстовые блоки PNG и комментарии JPEG. Дополнительное ускорение OpenCL и nvJPEG определяется во время выполнения и при недоступности откатывается к управляемым путям. Кодеки TGA и Radiance HDR, декодирование OpenEXR и плоское чтение/запись PSD/PSB также входят в основной пакет. Кодирование/декодирование HEIC — это чисто управляемый внутрирепозиторный кодек HEVC intra (Main/Main 10, 4:2:0 и монохром, сетки, альфа, деблокинг, SAO, WPP) без сторонних пакетов кодеков; декодирование JBIG2 встроено в основной пакет как независимая реализация; JPEG 2000 кодируется/декодируется чисто управляемым кодом в основном пакете (JP2/J2K, 5/3 без потерь и 9/7 с потерями, 8/16 бит); кодирование и модульное декодирование без потерь JPEG XL реализованы чисто управляемым кодом в основном пакете (одиночный кадр, оттенки серого/RGB/альфа, 8/16 бит, LZ77, взвешенный предиктор, палитра, RCT, Squeeze, несколько групп, попиксельно сверено с libjxl), а VarDCT и анимация откатываются к системной libjxl; декодирование AVIF реализовано чисто управляемым кодом для статичных AV1 intra-изображений, с системными библиотеками (WIC/ImageIO/libheif) в качестве запасного варианта, а кодирование AVIF использует системную libheif, чисто управляемое кодирование AVIF отложено. PNG также поддерживает настоящее построчное потоковое кодирование через `IImageStreamingEncoder`.

## Производительность

Бенчмарк сравнивает `NewLife` с конкурентами на стандартном пути. На i9-10900K корпус фото 256² занимает 0,66 мс на декодирование PNG и 1,21 мс на декодирование JPEG; кодирование PNG и JPEG — 2,55 мс и 0,96 мс. Дополнительные пути ускорения проверяются отдельно и не входят в стандартное сравнение. Полные таблицы — в [тестах производительности](Doc/性能测试.md) и [анализе конкурентов](Doc/竞品分析.md).

<details>
<summary><b>Кодеки изображений</b></summary>

| Возможность | Что она даёт |
| --- | --- |
| Модель кадра | Единый плоский буфер, формат пикселей и соглашение о шаге строки для всех библиотек NewLife |
| Форматы пикселей | 8-битные Gray/RGB/BGR/RGBA/BGRA, 16-битные Gray/RGB/RGBA, плавающие Gray/RGB/RGBA и CMYK32 с явной раскладкой байтов |
| Контракт кодека | `IImageDecoder` / `IImageEncoder` и потокобезопасный реестр `ImageCodecs` с поиском по расширению и магическим байтам |
| JPEG, PNG, GIF, BMP, ICO, QOI, PNM | Чисто управляемое кодирование и декодирование |
| WebP, TIFF | Чисто управляемое кодирование и декодирование: VP8L без потерь, VP8 с потерями по ключевому кадру с альфа-каналом, анимация; TIFF — Deflate/LZW/PackBits, 8/16/32 бита и несколько кадров |
| PSD/PSB | Чисто управляемое плоское кодирование/декодирование: чтение объединённых 8-битных изображений RGB/градации серого/CMYK/индексированных (без сжатия или RLE), запись плоского RGB/серого PSD; слои и маски не разбираются |
| TGA, HDR, EXR | Кодирование/декодирование TGA и Radiance HDR; построчное декодирование OpenEXR (каналы half/float, NONE/RLE/ZIP) |
| Опциональный nvJPEG | Декодирование nvJPEG при наличии CUDA 12.x; иначе управляемый декодер |
| Определение формата | Определение по магическим байтам через `FindByData` для всех поддерживаемых форматов |

</details>

<details>
<summary><b>Обработка изображений</b></summary>

Реализовано: преобразование формата пикселей; масштабирование ближайшим соседом, билинейное, бикубическое и усреднением площади; обрезка и расширение холста; поворот на прямой и произвольный угол; отражение; яркость, контраст, гамма, насыщенность и каналы; оттенки серого и бинаризация Оцу; свёртка (размытие, гауссово, повышение резкости, Sobel); предумножение и композиция Porter-Duff; гистограмма, автоуровни и выравнивание; квантование палитры с дизерингом; опциональное гауссово размытие OpenCL.

| Возможность | Что она даёт |
| --- | --- |
| Преобразование формата пикселей | Переход между RGB, BGR, RGBA, BGRA и оттенками серого без выхода из модели |
| Масштабирование и обрезка | Ближайший сосед, билинейное, бикубическое и усреднение по площади; прямоугольная обрезка и расширение холста |
| Поворот и отражение | Без потерь на прямых углах плюс поворот на произвольный угол |
| Коррекция цвета | Яркость, контраст, насыщенность и гамма по каналам |
| Оттенки серого и порог | Взвешенные оттенки серого, фиксированный порог и бинаризация Оцу |
| Свёртка | Среднее и гауссово размытие, повышение резкости и выделение краёв Собеля |
| Альфа-композиция | Прямое и обратное преумножение и распространённые режимы Портера — Даффа |
| Гистограмма и квантование | Автоуровни, выравнивание, квантование палитры и дизеринг |
| Ускорение OpenCL | Опциональное гауссово размытие OpenCL на net8.0+ с автоматическим откатом на CPU |

</details>

<details>
<summary><b>Примитивы рисования</b></summary>

Реализовано: очистка и заливка холста, линии Брезенхэма, прямоугольники, сглаженные фигуры, растровые глифы, преобразования глифов, капча, градиенты, минимальная заливка контуров и волновая деформация.

| Возможность | Что она даёт |
| --- | --- |
| Базовые фигуры | Линии, прямоугольники, круги, эллипсы и многоугольники прямо на кадре |
| Сглаживание | Смешивание по покрытию для линий и краёв многоугольников |
| Растровый текст | Встроенный растровый шрифт ASCII 8x8 с масштабированием (например, вывод 8x16) и цветами переднего/заднего плана |
| Композиция изображений | Блиттинг, масштабированная отрисовка, альфа-смешивание и непрозрачная замена |
| Изображения капчи | Случайный код с линиями и точками шума для страниц входа |
| Отсечение и маски | Прямоугольные области отсечения и одноканальные маски |
| Градиенты | Линейные и радиальные градиенты с несколькими цветовыми точками |

</details>

<details>
<summary><b>Движок 2D-рендеринга</b></summary>

Холст растрового рендеринга на CPU с состоянием поверх пиксельной модели: кисти, стек преобразований и отсечения, контуры с толщиной, шейдеры, режимы смешивания и раскладка текста. Чистый управляемый код, дружелюбен к NativeAOT; без слоя совместимости SkiaSharp, GPU-бэкенда и разбора SVG/PDF.

| Возможность | Что она даёт |
| --- | --- |
| Холст рендеринга | `RenderCanvas` с Save/Restore, переносом/масштабом/поворотом/наклоном/конкатенацией и отсечением прямоугольником/контуром |
| Модель кисти | `RenderPaint` объединяет цвет, непрозрачность, заливку/обводку, толщину, окончания, соединения, предел miter, штриховку, шейдер и режим смешивания |
| Детали обводки | Толщина, окончания butt/round/square, соединения miter/round/bevel и штриховка, плюс помощники для прямоугольника, эллипса и линии |
| Шейдеры | Сплошной цвет, линейный/радиальный/конический градиенты (Clamp/Repeat/Mirror) и мозаика изображения |
| Режимы смешивания | 13 режимов Porter-Duff, 11 разделяемых и 4 неразделяемых по спецификации W3C |
| Изображения | Отрисовка по аффинной матрице или целевому прямоугольнику, выборка ближайшего/билинейная |
| Текст | `RenderFont`/`RenderFontCollection` с откатом по кодовой точке, метриками продвижения и kern, переносом и выравниванием, заливкой или обводкой |
| Анимация | `GifRenderWriter` использует управляемый GIF-кодировщик для покадровой записи |

</details>

<details>
<summary><b>Метаданные</b></summary>

| Возможность | Что она даёт |
| --- | --- |
| EXIF | Чтение и запись тегов камеры, времени, экспозиции и GPS |
| Профили ICC | Чтение исходных профилей ICC из PNG/JPEG/TIFF/WebP и встраивание при кодировании PNG/JPEG/WebP; управление цветом не выполняется |
| DPI и физический размер | Горизонтальное и вертикальное разрешение (DPI), приведённое к дюймам |
| Ориентация | Чтение ориентации EXIF и автоматический поворот пикселей |
| Параметры анимации | Задержки кадров и число циклов для GIF и WebP; способы удаления GIF применяются при декодировании |
| Текстовые блоки | Чтение PNG tEXt/zTXt/iTXt; запись tEXt и iTXt (XMP); чтение и запись JPEG COM |

</details>

<details>
<summary><b>Адаптеры</b></summary>

| Возможность | Что она даёт |
| --- | --- |
| System.Drawing | Мост `Bitmap` ↔ `ImageFrame` для устаревшего кода только под Windows |
| WinUI 3 | Мост растровых изображений UI через `SoftwareBitmap`; мосты WPF и Avalonia вне области действия |
| HEIC, AVIF, JPEG 2000 | Кодирование/декодирование HEIC — внутрирепозиторный кодек HEVC intra (8/10 бит, альфа, сетки, миниатюры, ICC/EXIF/XMP, карты усиления ISO); декодирование AVIF — чисто управляемое для статичных AV1 intra-изображений с системной libheif в качестве запасного варианта; кодирование AVIF использует системную libheif; JPEG 2000 чисто управляемо кодируется/декодируется в основном пакете с системным OpenJPEG как запасным вариантом; декодирование JBIG2 встроено в основной пакет |
| AVIF, JPEG XL | Декодирование AVIF — чисто управляемое для статичных AV1 intra-изображений с системными libheif/WIC в качестве запасного варианта; кодирование AVIF использует системную libheif. Кодирование/декодирование JPEG XL по умолчанию чисто управляемое (модульное без потерь, одиночный кадр), а VarDCT и анимация откатываются к системной libjxl; кодирование анимации не реализовано |
| SkiaSharp | Мосты `SKBitmap` и `SKImage` для существующих стеков Skia |
| Нативные кодеки | `NewLife.Imaging.Native` оборачивает системные libjpeg-turbo/libpng/libwebp/libwebpdemux/libtiff через `NativeCodecs.RegisterNative()`, включая анимированное декодирование WebP; RID-бинарники не поставляются, требуется установка в системе |
| Встроенные кодеки | JPEG, PNG, GIF, BMP, TIFF, WebP, PSD/PSB, TGA, HDR, EXR, ICO, QOI, PNM, HEIC, JPEG 2000 и JPEG XL кодируют/декодируют, а AVIF и JBIG2 декодируют в основном пакете; нативных зависимостей кодеков нет |
| VideoFrame | Адаптеры видеокадров в репозитории NewLife.Video |
| Office, Cube, Vision | Общая модель пикселей для документов, админ-панелей и конвейеров компьютерного зрения |

</details>

## Карта экосистемы

NewLife — это многоуровневая экосистема независимо версионируемых open-source проектов. Карта ниже дословно используется во всех репозиториях NewLife; каждый проект ссылается на свой репозиторий и свой основной пакет NuGet.

| Проект | Что делает | Загрузки |
| --- | --- | --- |
| **Базовый** | | |
| [NewLife.Core](https://github.com/NewLifeX/X) | Логирование, конфигурация, кэширование, сеть, сериализация, планирование и APM-трассировка. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Core?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Core) |
| [NewLife.XCode](https://github.com/NewLifeX/NewLife.XCode) | Промежуточное ПО данных: отдельные таблицы масштаба десятков миллиардов строк, автоматическое секционирование, разделение чтения и записи, более 10 баз данных. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.XCode?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.XCode) |
| [NewLife.Net](https://github.com/NewLifeX/NewLife.Net) | Высокопроизводительная сетевая библиотека: 1,77M pps / 14,5 Гбит/с на машину (TCP 1KB, 2026-10), 4M долгоживущих TCP-соединений. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Net?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Net) |
| [NewLife.Remoting](https://github.com/NewLifeX/NewLife.Remoting) | Протокольная связь и RPC-фреймворк для клиент-серверных приложений и IoT-устройств. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Remoting?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Remoting) |
| [NewLife.Agent](https://github.com/NewLifeX/NewLife.Agent) | Устанавливает .NET-приложения как демоны ОС: службы Windows и systemd в Linux. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Agent?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Agent) |
| [NewLife.Templates](https://github.com/NewLifeX/NewLife.Zero) | Шаблоны проектов `dotnet new` для консоли, web, API, службы, данных и IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Templates?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Templates) |
| **Данные и обмен сообщениями** | | |
| [NewLife.Redis](https://github.com/NewLifeX/NewLife.Redis) | Клиент Redis с микросекундной задержкой, миллионами операций в секунду и встроенными очередями сообщений. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Redis?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Redis) |
| [NewLife.RocketMQ](https://github.com/NewLifeX/NewLife.RocketMQ) | Полностью управляемый клиент RocketMQ для Apache RocketMQ и Alibaba Cloud Message Queue. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.RocketMQ?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.RocketMQ) |
| [NewLife.MQTT](https://github.com/NewLifeX/NewLife.MQTT) | Клиент и сервер MQTT, включая подключение к Alibaba Cloud IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.MQTT?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.MQTT) |
| [NewLife.NovaDb](https://github.com/NewLifeX/NewLife.NovaDb) | Гибридная база данных на C#: встроенная или сетевая, реляционная, временных рядов, очередь сообщений и KV в одном. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.NovaDb?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.NovaDb) |
| [NewLife.MySql](https://github.com/NewLifeX/NewLife.MySql) | Драйвер MySql и вспомогательный слой на основе стека данных NewLife. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.MySql?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.MySql) |
| [NewLife.TDengine](https://github.com/NewLifeX/NewLife.TDengine) | Полностью управляемый ADO.NET-драйвер TDengine с транспортами REST, WebSocket и нативного RPC, без нативных зависимостей. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.TDengine?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.TDengine) |
| [NewLife.Presto](https://github.com/NewLifeX/NewLife.Presto) | Чистый C#-драйвер ADO.NET для Presto/Trino без сторонних зависимостей, с интеграцией с XCode ORM. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Presto?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Presto) |
| **Web и распределённые системы** | | |
| [NewLife.Cube](https://github.com/NewLifeX/NewLife.Cube) | Фреймворк быстрой разработки админ-платформ: права, SSO, сервер OAuth и CRUD-скаффолдинг. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Cube?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Cube) |
| [NewLife.Cube.React](https://github.com/NewLifeX/NewLife.Cube.React) | Пример разделённого фронтенда для Cube: backend WebAPI со Swagger и клиенты React, Vue и Blazor. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Cube.React?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Cube.React) |
| [Stardust](https://github.com/NewLifeX/Stardust) | Распределённая сервисная платформа: управление узлами, APM, центр конфигурации, реестр и центр публикации. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Stardust?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Stardust) |
| [AntJob](https://github.com/NewLifeX/AntJob) | Распределённая платформа задач и планирования данных в реальном времени с секционированием, повторами и дозаполнением. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.AntJob?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.AntJob) |
| **AI и компьютерное зрение** | | |
| [NewLife.AI](https://github.com/NewLifeX/NewLife.AI) | Единый клиент для 46 поставщиков LLM плюс ChatAI — готовое веб-приложение для чата. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.AI?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.AI) |
| [NewLife.Imaging](https://github.com/NewLifeX/NewLife.Imaging) | Полностью управляемая основа для работы с изображениями: модель пикселей, контракты кодеков, рисование и метаданные без нативных зависимостей. | — |
| [NewLife.Vision](https://github.com/NewLifeX/NewLife.Vision) | Алгоритмы компьютерного зрения: OCR, штрихкоды, обнаружение объектов и распознавание лиц на базе NewLife.Imaging. | — |
| [NewLife.ML](https://github.com/NewLifeX/NewLife.ML) | Табличное машинное обучение для .NET: таблицы базы данных и листы Excel превращаются в готовые к развёртыванию модели прогнозирования и классификации. | — |
| **Промышленность и IoT** | | |
| [NewLife.IoT](https://github.com/NewLifeX/NewLife.IoT) | Стандартная библиотека IoT, определяющая контракты протоколов и абстракции устройств. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.IoT?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.IoT) |
| [NewLife.Modbus](https://github.com/NewLifeX/NewLife.Modbus) | Реализация Modbus TCP/RTU/ASCII поверх NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Modbus?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Modbus) |
| [NewLife.Siemens](https://github.com/NewLifeX/NewLife.Siemens) | Протокол Siemens PLC поверх NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Siemens?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Siemens) |
| [NewLife.Omron](https://github.com/NewLifeX/NewLife.Omron) | Протокол Omron PLC поверх NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Omron?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Omron) |
| [NewLife.Melsec](https://github.com/NewLifeX/NewLife.Melsec) | Протокол Mitsubishi Melsec PLC поверх NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Melsec?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Melsec) |
| [NewLife.Schneider](https://github.com/NewLifeX/NewLife.Schneider) | Драйвер связи с ПЛК Schneider на основе Modbus TCP. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Schneider?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Schneider) |
| [NewLife.OPC](https://github.com/NewLifeX/NewLife.OPC) | Клиент OPC для доступа к промышленным данным. | — |
| [NewLife.BACnet](https://github.com/NewLifeX/NewLife.BACnet) | Стек протокола автоматизации зданий BACnet. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.BACnet?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.BACnet) |
| [NewLife.LoRa](https://github.com/NewLifeX/NewLife.LoRa) | Протокол LoRaWAN со сверхнизким энергопотреблением для дальней связи IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.LoRa?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.LoRa) |
| [ZeroIoT](https://github.com/NewLifeX/ZeroIoT) | Лёгкая open-source платформа IoT с управлением шлюзами и устройствами. | — |
| **Телематика транспорта** | | |
| [NewLife.JT808](https://github.com/NewLifeX/NewLife.JT808) | Протокол позиционирования транспорта JT/T 808: более 70 типов сообщений, 2011/2013/2019. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT808?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT808) |
| [NewLife.JT809](https://github.com/NewLifeX/NewLife.JT809) | Межплатформенный протокол JT/T 809 для органов управления транспортом. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT809?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT809) |
| [NewLife.JT1078](https://github.com/NewLifeX/NewLife.JT1078) | Автомобильное видео JT/T 1078: разбор RTP, ремультиплексирование в FLV/fMP4 и прямая трансляция. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT1078?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT1078) |
| **Прикладные компоненты** | | |
| [NewLife.Office](https://github.com/NewLifeX/NewLife.Office) | Один пакет для Excel, Word, PPT, PDF и более 15 форматов документов. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Office?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Office) |
| [NewLife.Audio](https://github.com/NewLifeX/NewLife.Audio) | Кроссплатформенное аудио: кодеки, ввод-вывод устройств, DSP, контейнеры и потоковая передача. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Audio?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Audio) |
| [NewLife.Video](https://github.com/NewLifeX/NewLife.Video) | Видеокодеки, форматы контейнеров, обработка кадров и потоковая передача. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Video?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Video) |
| [NewLife.Map](https://github.com/NewLifeX/NewLife.Map) | Единый интерфейс к Baidu, AMap, Tencent и Tianditu с геокодированием и преобразованием координат. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Map?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Map) |
| [NewLife.IP](https://github.com/NewLifeX/NewLife.IP) | Геолокация IPv4 с офлайн-базой, отображаемой в память, и онлайн-API как резервом. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.IP?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.IP) |
| [NewLife.Holiday](https://github.com/NewLifeX/NewLife.Holiday) | Библиотека определения китайских праздников и переносов рабочих дней со встроенными данными по годам и поддержкой лунных праздников, полностью офлайн. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Holiday?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Holiday) |
| **Инструменты и продукты** | | |
| [CrazyCoder](https://github.com/NewLifeX/XCoder) | Инструменты разработчика: сеть, последовательный порт, шифрование, регулярные выражения, Modbus и MQTT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.XCoder?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.XCoder) |
| [NewLife.UnitTest](https://github.com/NewLifeX/NewLife.UnitTest) | Расширения для модульных тестов: базовые классы, тесты на основе данных и поддержка внедрения зависимостей. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.UnitTest?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.UnitTest) |
| [GitCandy](https://github.com/NewLifeX/GitCandy) | Самостоятельно размещаемая система управления исходным кодом Git. | — |
| [LuckyClover](https://github.com/NewLifeX/LuckyClover) | Автоматически устанавливает подходящую среду выполнения .NET при запуске на старом хосте. | — |

> Бейджи показывают основной пакет каждого проекта; пакеты тем, расширений и сателлитов перечислены на соответствующих страницах NuGet. Более 30 пакетов, не перечисленных здесь (FTP, расширения Office, драйверы протоколов и другие), доступны в [организации NewLifeX](https://github.com/NewLifeX) и на [newlifex.com](https://newlifex.com).

## Документация

| Документ | Описание |
| --- | --- |
| [Требования](Doc/需求文档.md) | Видение, ключевые цели и разбиение на модули |
| [Список возможностей](Doc/模块清单.md) | Статус реализации, тестов и документации |
| [Матрица поддержки форматов](Doc/格式支持矩阵.md) | Кодирование/декодирование по форматам, управляемые/системные пути, опциональный nvJPEG и требования к платформе |
| [Архитектура](Doc/架构设计.md) | Структура, границы и ключевые проектные решения |
| [Тесты совместимости](Doc/功能与兼容性测试.md) | Матрица из семи машин, сертификация, сравнение с конкурентами и проверка опционального ускорения |
| [Производительность](Doc/性能测试.md) | Методика бенчмарков и журнал оптимизаций по раундам |
| [Конкурентный анализ](Doc/竞品分析.md) | Сравнение с основными библиотеками изображений .NET |
| [Руководство по сценариям](Doc/常用场景指南.md) | Готовые рецепты изменения размера, конвертации, сжатия, миниатюр, метаданных и текста |
| [Журнал изменений](Doc/ChangeLog.md) | История версий |
| [Учебник по графике и UI](https://github.com/NewLifeX/NewLife.UI/blob/master/Doc/图形与UI教程.md) | Десятиэтапный графический конвейер и то, как ядро обработки изображений питает UI-фреймворк |
| [Примеры](Samples/ImagingDemo) | Запускаемый консольный пример |

## Участие

Мы приветствуем issues и pull requests. Перед отправкой выполните те же проверки, что и CI:

```bash
dotnet build -c Release
dotnet test -c Release
pwsh -File Tools/Scripts/check-readmes.ps1
```

## Лицензия

[Лицензия MIT](LICENSE)
