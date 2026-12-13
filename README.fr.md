# NewLife.Imaging - Bibliothèque d'images et de rendu 2D 100 % managée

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
🌐 [English](README.md) | [简体中文](README.zh-CN.md) | [繁體中文](README.zh-TW.md) | [Español](README.es.md) | [Deutsch](README.de.md) | [日本語](README.ja.md) | [Português](README.pt.md) | [Русский](README.ru.md) | [한국어](README.ko.md) | [العربية](README.ar.md)
<!-- lang:end -->

> Cette traduction peut être en retard sur la [version anglaise](README.md).

Bibliothèque .NET entièrement managée pour l'image et le rendu 2D : codecs JPEG, PNG, GIF, BMP, ICO, QOI, PNM, TGA, HDR, EXR et PSD, traitement des pixels, primitives de dessin, rendu 2D à états et remplissage vectoriel minimal, métadonnées, sans dépendance native par défaut. La pile de rendu (rastériseur, primitives de dessin, mise en page du texte, composition et régions sales) est exposée sous forme de noyau réutilisable ; le framework d'interface qui construit un arbre d'éléments, une mise en page et des contrôles par-dessus vit dans le dépôt séparé [NewLife.UI](https://github.com/NewLifeX/NewLife.UI).

Source : https://github.com/NewLifeX/NewLife.Imaging  
NuGet : `NewLife.Imaging`

## Démarrage rapide

```bash
dotnet add package NewLife.Imaging
```

```csharp
using NewLife.Imaging;

var frame = ImageFrame.Create(640, 480, PixelFormat.Rgb24);
var row = frame.GetRowSpan(0);
row[0] = 255;
Console.WriteLine(ImageInfo.From(frame));

// Décode un fichier JPEG, PNG, GIF, BMP, TIFF, WebP, ICO, QOI ou PNM
var photo = NewLife.Imaging.Codecs.ImageCodecs.Decode(File.ReadAllBytes("photo.jpg"));

// Génère un captcha pour une page de connexion
var captcha = NewLife.Imaging.Drawing.CaptchaGenerator.Generate();
File.WriteAllBytes("captcha.png", captcha.ToPng());

// Dessine une scène 2D à états (formes, dégradés, images, texte) sans dépendance native
var canvas = new NewLife.Imaging.Rendering.RenderCanvas(photo);
canvas.FillRect(16, 16, 220, 96, new NewLife.Imaging.Rendering.RenderPaint { Color = ImageColor.FromArgb(160, 0, 0, 0) });
```

Cibles : `net45`, `netstandard2.0`, `netstandard2.1`, `net8.0`, `net8.0-windows10.0.19041.0`.

## Fonctionnalités

La bibliothèque fournit le modèle de pixels, le contrat de codec, le traitement des pixels, les primitives de dessin, un moteur de rendu 2D à état et des codecs entièrement managés. JPEG, PNG, GIF, BMP, ICO, QOI, PNM et TIFF (baseline, Deflate/LZW/PackBits, flottants 8/16/32 bits, CMYK) encodent et décodent dans le package principal ; WebP fournit l'encodage/décodage VP8L sans perte, l'encodage/décodage VP8 avec perte à image clé avec alpha, et l'animation VP8/VP8L ; JPEG prend en charge l'encodage/décodage CMYK. GIF, ICO, TIFF, WebP et APNG prennent en charge plusieurs images en lecture et en écriture. Les métadonnées couvrent les blocs EXIF/XMP/IPTC/ICC bruts, les modèles de balises EXIF/IPTC/XMP, l'orientation, le DPI, les blocs de texte PNG et les commentaires JPEG. L'accélération optionnelle OpenCL et nvJPEG est détectée à l'exécution et revient aux chemins managés. Les codecs TGA et Radiance HDR, le décodage OpenEXR et la lecture/écriture PSD/PSB aplatie sont également fournis dans le package principal. L'encodage/décodage HEIC est un codec HEVC intra entièrement managé du dépôt (Main/Main 10, 4:2:0 et monochrome, grilles, alpha, déblocage, SAO, WPP) sans package de codec tiers ; le décodage JBIG2 est intégré au package principal comme implémentation indépendante ; le JPEG 2000 est encodé/décodé de façon entièrement managée dans le package principal (JP2/J2K, 5/3 sans perte et 9/7 avec perte, 8/16 bits) ; l'encodage et le décodage modulaire sans perte JPEG XL sont entièrement managés dans le package principal (image unique, gris/RVB/alpha, 8/16 bits, LZ77, prédicteur pondéré, palette, RCT, Squeeze, multi-groupes, vérifiés au pixel près contre libjxl), tandis que VarDCT et l'animation reviennent à libjxl système ; le décodage AVIF est entièrement managé pour les images fixes intra AV1, avec les bibliothèques système (WIC/ImageIO/libheif) en secours, et l'encodage AVIF utilise libheif système, l'encodage AVIF entièrement managé étant reporté. PNG prend aussi en charge un vrai encodage en flux ligne par ligne via `IImageStreamingEncoder`.

## Performances

Le benchmark compare `NewLife` aux concurrents sur le chemin par défaut. Sur un i9-10900K, le corpus photo 256² prend 0,66 ms en décodage PNG et 1,21 ms en décodage JPEG ; l'encodage PNG et JPEG prend 2,55 ms et 0,96 ms. Les chemins d'accélération optionnels sont validés séparément et ne font pas partie de la comparaison par défaut. Tableaux complets dans [Tests de performance](Doc/性能测试.md) et [Analyse concurrentielle](Doc/竞品分析.md).

<details>
<summary><b>Codecs d'image</b></summary>

| Capacité | Ce qu'elle apporte |
| --- | --- |
| Modèle de trame | Un tampon plat, un format de pixel et une convention de pas partagés par toutes les bibliothèques NewLife |
| Formats de pixels | Gray/RGB/BGR/RGBA/BGRA 8 bits, Gray/RGB/RGBA 16 bits, Gray/RGB/RGBA flottants et CMYK32 avec une disposition d'octets explicite |
| Contrat de codec | `IImageDecoder` / `IImageEncoder` et un registre `ImageCodecs` thread-safe pour la recherche par extension et par nombre magique |
| JPEG, PNG, GIF, BMP, ICO, QOI, PNM | Encodage et décodage entièrement managés |
| WebP, TIFF | Encodage et décodage entièrement managés : VP8L sans perte, VP8 avec perte à image clé avec alpha, animation ; TIFF avec Deflate/LZW/PackBits, 8/16/32 bits et plusieurs images |
| PSD/PSB | Encodage/décodage aplati entièrement managé : lecture des images fusionnées 8 bits RVB/gris/CMJN/indexé (non compressées ou RLE), écriture d'un PSD RVB/gris aplati ; les calques et masques ne sont pas analysés |
| TGA, HDR, EXR | Encodage/décodage TGA et Radiance HDR ; décodage OpenEXR en scanline (canaux half/float, NONE/RLE/ZIP) |
| nvJPEG en option | Décodage nvJPEG avec CUDA 12.x ; sinon retour au décodeur managé |
| Détection de format | Détection par nombre magique via `FindByData` pour tous les formats pris en charge |

</details>

<details>
<summary><b>Traitement d'image</b></summary>

Implémenté aujourd'hui : conversion de format de pixel ; redimensionnement par plus proche voisin, bilinéaire, bicubique et moyenne de surface ; recadrage et extension du canevas ; rotation à angle droit et quelconque ; retournement ; luminosité, contraste, gamma, saturation et canaux ; niveaux de gris et binarisation d'Otsu ; convolution (flou, gaussien, netteté et Sobel) ; prémultiplication et composition Porter-Duff ; histogramme, niveaux automatiques et égalisation ; quantification de palette avec tramage ; et flou gaussien OpenCL optionnel.

| Capacité | Ce qu'elle apporte |
| --- | --- |
| Conversion de format de pixel | Passer entre RGB, BGR, RGBA, BGRA et niveaux de gris sans quitter le modèle |
| Redimensionnement et recadrage | Plus proche voisin, bilinéaire, bicubique et moyenne de zone ; recadrage rectangulaire et extension du canevas |
| Rotation et retournement | Chemins sans perte à angle droit et rotation à angle arbitraire |
| Réglage des couleurs | Luminosité, contraste, saturation et gamma par canal |
| Niveaux de gris et seuil | Niveaux de gris pondérés, seuil fixe et binarisation d'Otsu |
| Convolution | Flou moyen et gaussien, netteté et détection de contours Sobel |
| Composition alpha | Prémultiplication, déprémultiplication et modes Porter-Duff courants |
| Histogramme et quantification | Niveaux automatiques, égalisation, quantification de palette et tramage |
| Accélération OpenCL | Flou gaussien OpenCL en option sur net8.0+, avec retour automatique au CPU |

</details>

<details>
<summary><b>Primitives de dessin</b></summary>

Implémenté aujourd'hui : effacement et remplissage du canevas, lignes de Bresenham, rectangles, formes anticrénelées, glyphes bitmap, transformations de glyphes, captchas, dégradés, remplissage minimal de tracés et distorsion ondulatoire.

| Capacité | Ce qu'elle apporte |
| --- | --- |
| Formes de base | Lignes, rectangles, cercles, ellipses et polygones dessinés directement sur une trame |
| Anticrénelage | Mélange par couverture pour les lignes et les bords de polygones |
| Texte bitmap | Police ASCII bitmap 8x8 intégrée avec mise à l'échelle (par exemple sortie 8x16) et couleurs de premier plan/arrière-plan |
| Composition d'images | Blit, dessin mis à l'échelle, mélange alpha et écrasement opaque |
| Images captcha | Code aléatoire avec lignes et points de bruit, prêt pour les pages de connexion |
| Découpe et masques | Régions de découpe rectangulaires et masques monocanal |
| Dégradés | Dégradés linéaires et radiaux avec plusieurs arrêts de couleur |

</details>

<details>
<summary><b>Moteur de rendu 2D</b></summary>

Un canevas raster CPU à états au-dessus du modèle de pixels : pinceaux, piles de transformation et de découpe, tracés avec épaisseur, shaders, modes de fusion et mise en page de texte. Entièrement managé et compatible NativeAOT ; pas de couche de compatibilité SkiaSharp, pas de backend GPU, pas d'analyse SVG/PDF.

| Capacité | Ce qu'elle apporte |
| --- | --- |
| Canevas de rendu | `RenderCanvas` avec Save/Restore, translation/échelle/rotation/cisaillement/concaténation et découpe rectangle/tracé |
| Modèle de pinceau | `RenderPaint` réunit couleur, opacité, remplissage/trait, épaisseur, extrémités, jonctions, limite de miter, pointillés, shader et mode de fusion |
| Détails de trait | Épaisseur, extrémités butt/round/square, jonctions miter/round/bevel et pointillés, plus des aides rectangle, ellipse et ligne |
| Shaders | Uni, dégradés linéaire/radial/balayé (Clamp/Repeat/Mirror) et mosaïque d'images |
| Modes de fusion | 13 modes Porter-Duff, 11 séparables et 4 non séparables selon W3C |
| Images | Dessin par matrice affine ou rectangle cible, échantillonnage plus proche/bilinéaire |
| Texte | `RenderFont`/`RenderFontCollection` avec repli par point de code, avance et crénage kern, retour à la ligne et alignement, texte rempli ou tracé |
| Animation | `GifRenderWriter` réutilise l'encodeur GIF managé pour écrire les images d'animation |

</details>

<details>
<summary><b>Métadonnées</b></summary>

| Capacité | Ce qu'elle apporte |
| --- | --- |
| EXIF | Lecture et écriture des balises appareil, heure, exposition et GPS |
| Profils ICC | Lire les profils ICC bruts de PNG/JPEG/TIFF/WebP et les intégrer lors de l'encodage PNG/JPEG/WebP ; pas de gestion des couleurs |
| DPI et taille physique | Résolution horizontale et verticale (DPI), normalisée en pouces |
| Orientation | Lecture de l'orientation EXIF et rotation automatique des pixels |
| Minutage d'animation | Délais de trame et nombre de boucles pour GIF et WebP ; les méthodes de disposition GIF sont appliquées au décodage |
| Blocs de texte | Lire PNG tEXt/zTXt/iTXt ; écrire tEXt et iTXt (XMP) ; lire et écrire JPEG COM |

</details>

<details>
<summary><b>Adaptateurs</b></summary>

| Capacité | Ce qu'elle apporte |
| --- | --- |
| System.Drawing | Pont `Bitmap` vers `ImageFrame` pour le code hérité Windows uniquement |
| WinUI 3 | Pont de bitmaps d'interface via `SoftwareBitmap` ; les ponts WPF et Avalonia sont hors périmètre |
| HEIC, AVIF, JPEG 2000 | L'encodage/décodage HEIC est le codec HEVC intra du dépôt (8/10 bits, alpha, grilles, vignettes, ICC/EXIF/XMP, cartes de gain ISO) ; le décodage AVIF est entièrement managé pour les images fixes intra AV1 avec libheif système en secours ; l'encodage AVIF utilise libheif système ; le JPEG 2000 est entièrement managé dans le package principal avec OpenJPEG système en secours ; le décodage JBIG2 est dans le package principal |
| AVIF, JPEG XL | Le décodage AVIF est entièrement managé pour les images fixes intra AV1 avec libheif/WIC système en secours ; l'encodage AVIF utilise libheif système. L'encodage/décodage JPEG XL est entièrement managé par défaut (modulaire sans perte sur image unique), VarDCT et l'animation revenant à libjxl système ; l'encodage d'animation n'est pas implémenté |
| SkiaSharp | Ponts `SKBitmap` et `SKImage` pour les piles Skia existantes |
| Codecs natifs | `NewLife.Imaging.Native` encapsule les bibliothèques système libjpeg-turbo/libpng/libwebp/libwebpdemux/libtiff via `NativeCodecs.RegisterNative()`, y compris le décodage WebP animé ; aucun binaire RID n'est fourni, l'installation système est requise |
| Codecs intégrés | JPEG, PNG, GIF, BMP, TIFF, WebP, PSD/PSB, TGA, HDR, EXR, ICO, QOI, PNM, HEIC, JPEG 2000 et JPEG XL encodent/décodent, et AVIF et JBIG2 décodent dans le package principal ; aucune dépendance à un codec natif |
| VideoFrame | Adaptateurs de trames vidéo implémentés dans le dépôt NewLife.Video |
| Office, Cube, Vision | Modèle de pixels partagé pour documents, back-offices et pipelines de vision |

</details>

## Carte de l'écosystème

NewLife est un écosystème en couches de projets open source versionnés indépendamment. La carte ci-dessous est reprise à l'identique par tous les dépôts NewLife ; chaque projet renvoie à son dépôt et à son paquet NuGet principal.

| Projet | Rôle | Téléchargements |
| --- | --- | --- |
| **Fondation** | | |
| [NewLife.Core](https://github.com/NewLifeX/X) | Journalisation, configuration, cache, réseau, sérialisation, ordonnancement et traçage APM. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Core?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Core) |
| [NewLife.XCode](https://github.com/NewLifeX/NewLife.XCode) | Intergiciel de données : tables uniques à l'échelle de dizaines de milliards, partitionnement automatique, séparation lecture/écriture et plus de 10 bases de données. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.XCode?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.XCode) |
| [NewLife.Net](https://github.com/NewLifeX/NewLife.Net) | Bibliothèque réseau hautes performances : 1,77 M pps / 14,5 Gbps sur une machine (TCP 1KB, 2026-10), 4 M connexions TCP persistantes. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Net?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Net) |
| [NewLife.Remoting](https://github.com/NewLifeX/NewLife.Remoting) | Communication protocolaire et framework RPC pour applications client/serveur et appareils IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Remoting?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Remoting) |
| [NewLife.Agent](https://github.com/NewLifeX/NewLife.Agent) | Installe des applications .NET comme démons système : services Windows et systemd Linux. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Agent?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Agent) |
| [NewLife.Templates](https://github.com/NewLifeX/NewLife.Zero) | Modèles de projet `dotnet new` pour console, web, API, service, données et IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Templates?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Templates) |
| **Données et messagerie** | | |
| [NewLife.Redis](https://github.com/NewLifeX/NewLife.Redis) | Client Redis avec une latence en microsecondes, des millions d'opérations/s et des files de messages intégrées. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Redis?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Redis) |
| [NewLife.RocketMQ](https://github.com/NewLifeX/NewLife.RocketMQ) | Client RocketMQ entièrement managé pour Apache RocketMQ et Alibaba Cloud Message Queue. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.RocketMQ?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.RocketMQ) |
| [NewLife.MQTT](https://github.com/NewLifeX/NewLife.MQTT) | Client et serveur MQTT, y compris la connectivité Alibaba Cloud IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.MQTT?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.MQTT) |
| [NewLife.NovaDb](https://github.com/NewLifeX/NewLife.NovaDb) | Base de données hybride en C# : embarquée ou en réseau, relationnelle, séries temporelles, file de messages et KV réunis. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.NovaDb?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.NovaDb) |
| [NewLife.MySql](https://github.com/NewLifeX/NewLife.MySql) | Pilote et couche d'assistance MySql construits sur la pile de données NewLife. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.MySql?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.MySql) |
| [NewLife.TDengine](https://github.com/NewLifeX/NewLife.TDengine) | Pilote ADO.NET TDengine entièrement managé, avec transports REST, WebSocket et RPC natif, sans dépendance native. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.TDengine?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.TDengine) |
| [NewLife.Presto](https://github.com/NewLifeX/NewLife.Presto) | Pilote ADO.NET Presto/Trino en C# pur, sans dépendance tierce et avec intégration à XCode ORM. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Presto?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Presto) |
| **Web et distribué** | | |
| [NewLife.Cube](https://github.com/NewLifeX/NewLife.Cube) | Framework rapide de plateforme d'administration : permissions, SSO, serveur OAuth et échafaudage CRUD. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Cube?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Cube) |
| [NewLife.Cube.React](https://github.com/NewLifeX/NewLife.Cube.React) | Exemple découplé pour Cube : backend WebAPI avec Swagger et clients React, Vue et Blazor. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Cube.React?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Cube.React) |
| [Stardust](https://github.com/NewLifeX/Stardust) | Plateforme de services distribués : gestion des nœuds, APM, centre de configuration, registre et centre de publication. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Stardust?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Stardust) |
| [AntJob](https://github.com/NewLifeX/AntJob) | Plateforme de tâches distribuées et d'ordonnancement de données en temps réel avec partitionnement, reprises et backfill. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.AntJob?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.AntJob) |
| **IA et vision** | | |
| [NewLife.AI](https://github.com/NewLifeX/NewLife.AI) | Client unifié pour 46 fournisseurs de LLM, plus ChatAI, une application web de chat prête à l'emploi. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.AI?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.AI) |
| [NewLife.Imaging](https://github.com/NewLifeX/NewLife.Imaging) | Base d'imagerie entièrement managée : modèle de pixels, contrats de codec, dessin et métadonnées sans dépendance native. | — |
| [NewLife.Vision](https://github.com/NewLifeX/NewLife.Vision) | Algorithmes de vision : OCR, codes-barres, détection d'objets et reconnaissance faciale au-dessus de NewLife.Imaging. | — |
| [NewLife.ML](https://github.com/NewLifeX/NewLife.ML) | Apprentissage automatique tabulaire pour .NET : transformez des tables de base de données et des feuilles Excel en modèles de prévision et de classification déployables. | — |
| **Industriel et IoT** | | |
| [NewLife.IoT](https://github.com/NewLifeX/NewLife.IoT) | Bibliothèque standard IoT définissant les contrats de protocole et les abstractions d'appareils. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.IoT?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.IoT) |
| [NewLife.Modbus](https://github.com/NewLifeX/NewLife.Modbus) | Implémentation Modbus TCP/RTU/ASCII au-dessus de NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Modbus?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Modbus) |
| [NewLife.Siemens](https://github.com/NewLifeX/NewLife.Siemens) | Protocole pour automate Siemens au-dessus de NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Siemens?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Siemens) |
| [NewLife.Omron](https://github.com/NewLifeX/NewLife.Omron) | Protocole pour automate Omron au-dessus de NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Omron?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Omron) |
| [NewLife.Melsec](https://github.com/NewLifeX/NewLife.Melsec) | Protocole pour automate Mitsubishi Melsec au-dessus de NewLife.IoT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Melsec?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Melsec) |
| [NewLife.Schneider](https://github.com/NewLifeX/NewLife.Schneider) | Pilote de communication pour automates Schneider basé sur Modbus TCP. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Schneider?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Schneider) |
| [NewLife.OPC](https://github.com/NewLifeX/NewLife.OPC) | Client OPC pour l'accès aux données industrielles. | — |
| [NewLife.BACnet](https://github.com/NewLifeX/NewLife.BACnet) | Pile de protocoles BACnet pour l'automatisation des bâtiments. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.BACnet?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.BACnet) |
| [NewLife.LoRa](https://github.com/NewLifeX/NewLife.LoRa) | Protocole LoRaWAN à très faible consommation pour la connectivité IoT longue portée. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.LoRa?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.LoRa) |
| [ZeroIoT](https://github.com/NewLifeX/ZeroIoT) | Plateforme IoT open source légère avec gestion des passerelles et des appareils. | — |
| **Télématique embarquée** | | |
| [NewLife.JT808](https://github.com/NewLifeX/NewLife.JT808) | Protocole de positionnement de véhicules JT/T 808 : plus de 70 corps de message, 2011/2013/2019. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT808?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT808) |
| [NewLife.JT809](https://github.com/NewLifeX/NewLife.JT809) | Protocole plateforme à plateforme JT/T 809 pour les autorités de transport. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT809?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT809) |
| [NewLife.JT1078](https://github.com/NewLifeX/NewLife.JT1078) | Vidéo embarquée JT/T 1078 : analyse RTP, remuxage FLV/fMP4 et diffusion en direct. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.JT1078?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.JT1078) |
| **Composants métier** | | |
| [NewLife.Office](https://github.com/NewLifeX/NewLife.Office) | Un seul paquet pour Excel, Word, PPT, PDF et plus de 15 formats de documents. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Office?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Office) |
| [NewLife.Audio](https://github.com/NewLifeX/NewLife.Audio) | Audio multiplateforme : codecs, E/S d'appareils, DSP, conteneurs et streaming. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Audio?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Audio) |
| [NewLife.Video](https://github.com/NewLifeX/NewLife.Video) | Codecs vidéo, formats de conteneurs, traitement des images et streaming. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Video?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Video) |
| [NewLife.Map](https://github.com/NewLifeX/NewLife.Map) | Interface unifiée pour Baidu, AMap, Tencent et Tianditu avec géocodage et conversion de coordonnées. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Map?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Map) |
| [NewLife.IP](https://github.com/NewLifeX/NewLife.IP) | Géolocalisation IPv4 avec une base de données hors ligne mappée en mémoire et une API en ligne en secours. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.IP?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.IP) |
| [NewLife.Holiday](https://github.com/NewLifeX/NewLife.Holiday) | Bibliothèque d'identification des jours fériés chinois et des jours de compensation, avec données annuelles intégrées et prise en charge des fêtes lunaires, entièrement hors ligne. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.Holiday?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.Holiday) |
| **Outils et produits** | | |
| [CrazyCoder](https://github.com/NewLifeX/XCoder) | Boîte à outils du développeur : réseau, port série, cryptographie, regex, Modbus et MQTT. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.XCoder?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.XCoder) |
| [NewLife.UnitTest](https://github.com/NewLifeX/NewLife.UnitTest) | Extensions pour tests unitaires : classes de base, tests pilotés par les données et aides à l'injection de dépendances. | [![NuGet](https://img.shields.io/nuget/dt/NewLife.UnitTest?style=flat-square&logo=nuget&label=downloads)](https://www.nuget.org/packages/NewLife.UnitTest) |
| [GitCandy](https://github.com/NewLifeX/GitCandy) | Système de gestion de code source Git auto-hébergé. | — |
| [LuckyClover](https://github.com/NewLifeX/LuckyClover) | Installe automatiquement le runtime .NET correspondant lorsqu'il est lancé depuis un hôte plus ancien. | — |

> Les badges indiquent le paquet principal de chaque projet ; les paquets de thèmes, d'extensions et satellites sont répertoriés sur leurs pages NuGet. Les plus de 30 paquets non listés ici (FTP, extensions Office, pilotes de protocoles, etc.) sont disponibles dans l'[organisation NewLifeX](https://github.com/NewLifeX) et sur [newlifex.com](https://newlifex.com).

## Documentation

| Document | Description |
| --- | --- |
| [Exigences](Doc/需求文档.md) | Vision, objectifs clés et découpage des modules |
| [Liste des fonctionnalités](Doc/模块清单.md) | État de l'implémentation, des tests et de la documentation |
| [Matrice de prise en charge des formats](Doc/格式支持矩阵.md) | Encodage/décodage par format, chemins managé/système, nvJPEG en option et prérequis de plateforme |
| [Architecture](Doc/架构设计.md) | Structure, frontières et décisions de conception clés |
| [Tests de compatibilité](Doc/功能与兼容性测试.md) | Matrice de sept machines, certification, comparaison concurrentielle et détection d'accélération optionnelle |
| [Performances](Doc/性能测试.md) | Méthode de référence et journal d'optimisation par tour |
| [Analyse concurrentielle](Doc/竞品分析.md) | Comparaison avec les principales bibliothèques d'images .NET |
| [Guide des scénarios](Doc/常用场景指南.md) | Recettes exécutables pour redimensionner, convertir, compresser, miniatures, métadonnées et texte |
| [Journal des modifications](Doc/ChangeLog.md) | Historique des versions |
| [Tutoriel graphiques et UI](https://github.com/NewLifeX/NewLife.UI/blob/master/Doc/图形与UI教程.md) | Pipeline graphique en dix étapes et comment le noyau d'imagerie alimente le framework d'interface |
| [Exemples](Samples/ImagingDemo) | Exemple console exécutable |

## Contribuer

Les issues et les pull requests sont les bienvenues. Exécutez les mêmes vérifications que la CI avant de soumettre :

```bash
dotnet build -c Release
dotnet test -c Release
pwsh -File Tools/Scripts/check-readmes.ps1
```

## Licence

[Licence MIT](LICENSE)
