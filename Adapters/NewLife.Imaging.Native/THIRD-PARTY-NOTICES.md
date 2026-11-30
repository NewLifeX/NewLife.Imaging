# Third-Party Notices — NewLife.Imaging.Native

`NewLife.Imaging.Native` 通过系统库探测调用下列第三方原生库，不随包分发其二进制。
若后续在 `runtimes/{rid}/native` 携带二进制，必须在包内保留对应许可证全文与版本信息。

| 库 | 用途 | 许可证 | 来源 |
|---|---|---|---|
| libjpeg-turbo | JPEG 解码/编码 | BSD-3-Clause / IJG | https://github.com/libjpeg-turbo/libjpeg-turbo |
| libpng | PNG 解码/编码 | libpng-2.0 | http://www.libpng.org/pub/png/libpng.html |
| libwebp / libwebpdemux | WebP 解码/编码/动画解复用 | BSD-3-Clause | https://chromium.googlesource.com/webm/libwebp |
| libtiff | TIFF 解码/编码 | BSD-like (libtiff) | https://gitlab.com/libtiff/libtiff |
| giflib | GIF 解码/编码（仅评估，未接入） | MIT | https://sourceforge.net/projects/giflib/ |

本包自身代码采用 MIT 许可证，见仓库根目录 `LICENSE`。
