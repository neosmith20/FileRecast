# File Converter

[![Build](https://github.com/neosmith20/FileConverter/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/neosmith20/FileConverter/actions/workflows/build.yml)
[![Latest release](https://img.shields.io/github/v/release/neosmith20/FileConverter?label=release)](https://github.com/neosmith20/FileConverter/releases/latest)
[![License: GPL v3](https://img.shields.io/badge/license-GPL--3.0-blue)](LICENSE.md)

Convert and compress files from the Windows Explorer context menu: select one or more files, right-click, pick a preset, done.

![File Converter usage](Resources/FileConverterUsage.gif)

## Features

- **Video**: Mp4, Mkv, Webm, Ogv, Avi, animated Gif and Webp, with H.264, H.265 (HEVC) and AV1 codecs.
- **GPU encoding**: NVIDIA (NVENC), AMD (AMF) and Intel (Quick Sync), with an automatic mode that picks the GPU that works and falls back to the CPU.
- **Audio**: Mp3, Aac, Ogg, Flac, Alac, Wav, plus audio CD and DVD extraction.
- **Images**: Png, Jpg, Webp, Avif, Tiff, Bmp, Ico, Pdf, including camera RAW, Photoshop and Heic inputs.
- **Documents**: Pdf and Docx outputs. Converting Word, Excel and PowerPoint files requires Microsoft Office.
- **Batch conversion** of whole selections, several files at a time.
- **Presets you can customize**: quality, scaling, rotation, output folder and file name, and what to do with the original file afterwards.
- **Available in 31 languages**.

## Download and install

1. Download `FileConverter-x.y.z-x64-setup.msi` from the [latest release](https://github.com/neosmith20/FileConverter/releases/latest).
2. Run it. The installer isn't code-signed yet, so Windows SmartScreen may warn you: click **More info**, then **Run anyway**.

**Requirements**: Windows 10 or 11 (64-bit) and .NET Framework 4.8, which is included in current versions of Windows.

File Converter checks for new versions when it starts and offers to download them. You can turn this off in the settings.

## How to use

1. Select one or more files in Windows Explorer and right-click them.
2. On Windows 11, click **Show more options** (or press **Shift + F10**).
3. Open **File Converter** and choose a preset, for example **To Mp4** or **To Jpg**.

By default, each converted file is saved next to its original. A window shows the progress of each file (it can also close by itself when everything is done: see the settings).

To change the presets or the application options, open **File Converter Settings** from the Start menu, or choose **Configure presets...** at the bottom of the File Converter menu.

More help:

- [Presets, output file names and options](docs/presets.md)
- [Supported file formats](docs/presets.md#supported-file-formats)
- [Troubleshooting](docs/troubleshooting.md)

## Reporting a problem

Check [Troubleshooting](docs/troubleshooting.md) first. Otherwise, [open an issue](https://github.com/neosmith20/FileConverter/issues) with:

- your Windows version,
- your File Converter version (shown in the settings, under **About**),
- the preset you used and the type of file,
- the diagnostics log, if you have it (see [Troubleshooting](docs/troubleshooting.md#diagnostics-logs)).

## Contributing

Bug fixes, new presets and translations are welcome. [CONTRIBUTING.md](CONTRIBUTING.md) explains how to build the project, how the automated checks work, and how releases are made. The [change log](CHANGELOG.md) lists what changed in each version.

## Credits

File Converter was created by **Adrien Allard** ([Tichau](https://github.com/Tichau)) in 2014. This repository continues his work from the [original project](https://github.com/Tichau/FileConverter). Thanks to him and to everyone who contributed to it.

<details>
<summary>Translations</summary>

- Arabic: Mahmoud0Sultan
- Brazilian Portuguese: Marhc
- Catalan: ismaventuras
- Chinese (Simplified): Snoopy1866
- Chinese (Traditional): Sedimentary-Rock, NeKoOuO, PeterDaveHello
- Czech: AidyTheWeird
- German: nikotschierske
- Greek: CrisBalGreece
- Hebrew: AshiVered
- Hindi: vishveshjain
- Hungarian: Zyvrec7, stohlferenc
- Indonesian: itsmefdil
- Italian: Davide
- Japanese: oogamiyuta
- Khmer: im4tta
- Korean: Alanimdeo
- Persian: MrHero118, Mehrdad32
- Polish: Maerek, MrPrince419
- Portuguese: Khidreal, hugok79
- Russian: iliamak
- Serbian: crnobog69
- Spanish: Chachak
- Swedish: rkalitta
- Turkish: MayaC0re
- Urdu: hamzaharoon1314
- Vietnamese: vrykolakas166, thaovd

</details>

### Third-party components

| Component | Used for | Project |
| --- | --- | --- |
| FFmpeg 9.1 | Audio and video conversion | [ffmpeg.org](https://ffmpeg.org) (builds from [gyan.dev](https://www.gyan.dev/ffmpeg/builds/)) |
| ImageMagick (Magick.NET 14.17) | Image conversion | [imagemagick.org](https://imagemagick.org), [Magick.NET](https://github.com/dlemstra/Magick.NET) |
| Ghostscript 10.08 | Reading Pdf files | [ghostscript.com](https://www.ghostscript.com) |
| SharpShell | Explorer context menu | [dwmkerr/sharpshell](https://github.com/dwmkerr/sharpshell) |
| C# Ripper and yeti.mmedia | Audio CD extraction | [CodeProject article](https://www.codeproject.com/Articles/5458/C-Sharp-Ripper) by Idael Cardoso |
| Markdown.XAML | Markdown display in the application | [theunrepentantgeek/Markdown.XAML](https://github.com/theunrepentantgeek/Markdown.XAML) |
| WpfAnimatedGif | Animated Gif display in the application | [XamlAnimatedGif/WpfAnimatedGif](https://github.com/XamlAnimatedGif/WpfAnimatedGif) |

## License

File Converter is free software, released under the [GNU General Public License v3.0](LICENSE.md).
