<p align="center">
  <img src="Resources/FileRecast-logo.png" alt="FileRecast" width="320">
</p>

<p align="center">
  <a href="https://github.com/neosmith20/FileRecast/actions/workflows/build.yml"><img src="https://github.com/neosmith20/FileRecast/actions/workflows/build.yml/badge.svg?branch=main" alt="Build"></a>
  <a href="https://github.com/neosmith20/FileRecast/releases/latest"><img src="https://img.shields.io/github/v/release/neosmith20/FileRecast?label=release" alt="Latest release"></a>
  <a href="LICENSE.md"><img src="https://img.shields.io/badge/license-GPL--3.0-blue" alt="License: GPL v3"></a>
</p>

Convert and compress files from the Windows Explorer context menu: select one or more files, right-click, pick a preset, done.

FileRecast is the continuation of [File Converter](https://github.com/Tichau/FileConverter) by Adrien Allard, with new features, fixes and updated components.

![FileRecast usage](Resources/FileConverterUsage.gif)

## Features

- **Video**: Mp4, Mkv, Webm, Ogv, Avi, animated Gif and Webp, with H.264, H.265 (HEVC) and AV1 codecs.
- **GPU encoding**: NVIDIA (NVENC), AMD (AMF) and Intel (Quick Sync), with an automatic mode that picks the GPU that works and falls back to the CPU.
- **Audio**: Mp3, Aac, Ogg, Flac, Alac, Wav, plus audio CD and DVD extraction.
- **Images**: Png, Jpg, Webp, Avif, Tiff, Bmp, Ico, Pdf, including camera RAW, Photoshop and Heic inputs.
- **Documents**: Pdf and Docx outputs. Converting Word, Excel and PowerPoint files requires Microsoft Office.
- **Batch conversion** of whole selections, several files at a time.
- **Presets you can customize**: quality, scaling, rotation, output folder and file name, and what to do with the original file afterwards.
- **Light and dark themes**, available in 31 languages.

## Download and install

1. Download `FileRecast-x.y.z-x64-setup.msi` from the [latest release](https://github.com/neosmith20/FileRecast/releases/latest).
2. Run it. The installer isn't code-signed yet, so Windows SmartScreen may warn you: click **More info**, then **Run anyway**.

**Requirements**: Windows 10 or 11 (64-bit) and .NET Framework 4.8, which is included in current versions of Windows.

FileRecast checks for new versions when it starts and offers to download them. You can turn this off in the settings.

## Coming from File Converter?

- The first time FileRecast runs, it imports your File Converter presets and settings. File Converter's own files are not changed.
- FileRecast and File Converter can be installed side by side: each has its own menu entry, settings and installation folder. Uninstall File Converter from Windows Settings > Apps if you no longer need it.
- If you installed "File Converter 2.3.1" from this repository, installing FileRecast replaces it.

## How to use

1. Select one or more files in Windows Explorer and right-click them.
2. Open **FileRecast** and choose a preset, for example **To Mp4** or **To Jpg**.

On Windows 11, FileRecast appears directly in the compact menu, and also under **Show more options**.

By default, each converted file is saved next to its original. A window shows the progress of each file (it can also close by itself when everything is done: see the settings).

To change the presets or the application options, open **FileRecast Settings** from the Start menu, or choose **Configure presets...** at the bottom of the FileRecast menu.

More help:

- [Presets, output file names and options](docs/presets.md)
- [Supported file formats](docs/presets.md#supported-file-formats)
- [Troubleshooting](docs/troubleshooting.md)

## Reporting a problem

Check [Troubleshooting](docs/troubleshooting.md) first. Otherwise, [open an issue](https://github.com/neosmith20/FileRecast/issues) with:

- your Windows version,
- your FileRecast version (shown in the settings, under **About**),
- the preset you used and the type of file,
- the diagnostics log, if you have it (see [Troubleshooting](docs/troubleshooting.md#diagnostics-logs)).

## Contributing

Bug fixes, new presets and translations are welcome. [CONTRIBUTING.md](CONTRIBUTING.md) explains how to build the project, how the automated checks work, and how releases are made. The [change log](CHANGELOG.md) lists what changed in each version.

## Credits

FileRecast is based on **File Converter**, created by **Adrien Allard** ([Tichau](https://github.com/Tichau)) in 2014. FileRecast continues his work from the [original project](https://github.com/Tichau/FileConverter). Thanks to him and to everyone who contributed to it.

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
| C# Ripper and yeti.mmedia | Audio CD extraction | [CodeProject article](https://www.codeproject.com/Articles/5458/C-Sharp-Ripper) by Idael Cardoso |
| Markdown.XAML | Markdown display in the application | [theunrepentantgeek/Markdown.XAML](https://github.com/theunrepentantgeek/Markdown.XAML) |
| WpfAnimatedGif | Animated Gif display in the application | [XamlAnimatedGif/WpfAnimatedGif](https://github.com/XamlAnimatedGif/WpfAnimatedGif) |

## License

FileRecast is free software, released under the [GNU General Public License v3.0](LICENSE.md).
