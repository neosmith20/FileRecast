# Presets and settings

A **preset** is one entry of the File Converter menu, for example **To Mp4** or **Scale 75% > To Jpg**. Each preset holds:

- the input file types it accepts,
- the output format and its options (quality, codec, scaling, ...),
- where the output file goes and how it is named,
- what happens to the original file after a successful conversion.

Open **File Converter Settings** from the Start menu (or **Configure presets...** in the File Converter menu) to change them. Changes apply when you click **Save**.

## Managing presets

In the **Conversion Presets** tab:

- **New preset** creates a preset. Give it a name, choose its output format, then tick the input formats it should appear for.
- **Duplicate preset** copies the selected preset, which is the quickest way to make a variant (for example a lower quality one).
- **New folder** groups presets in a sub-menu. You can drag presets into folders.
- **Delete** removes the selected preset or folder.
- **Export** and **Import** save presets to a file and load them back, to share them or move them to another computer. The [PresetSamples](../PresetSamples) folder has ready-made examples.

A preset only appears in the menu when every selected file has one of its input formats. When the selection mixes compatible and incompatible files, the preset is shown but disabled.

## Output file name template

The **File name template** decides where the output goes and what it is called. The extension is always added at the end. The default, `(p)(f)`, writes the output next to the input file with the same name.

| Token | Replaced by | Example for `C:\Music\Artist\Album\Song.wav` to Mp3 |
| --- | --- | --- |
| `(p)` or `(path)` | Folder of the input file | `C:\Music\Artist\Album\` |
| `(f)` or `(filename)` | Input file name, without extension | `Song` |
| `(o)` or `(outputext)` | Output extension | `mp3` |
| `(i)` or `(inputext)` | Input extension | `wav` |
| `(d0)`, `(d1)`, ... | Parent folder, grand-parent folder, ... | `(d0)` = `Album`, `(d1)` = `Artist` |
| `(n:i)` | Page or image number, for outputs that produce several files | `1`, `2`, ... |
| `(n:c)` | Total number of pages or images | `12` |
| `(d:format)` | Current date and time, in a [.NET date format](https://learn.microsoft.com/dotnet/standard/base-types/custom-date-and-time-format-strings) | `(d:yyyy-MM-dd)` = `2026-11-27` |
| `(p:d)`, `(p:m)`, `(p:v)`, `(p:p)` | Your Documents, Music, Videos or Pictures folder | `C:\Users\you\Music\` |

Use an uppercase letter for an uppercase value: `(F)`, `(O)`, `(I)`, `(D0)`.

Examples:

- `(p)converted\(f)` puts the output in a `converted` sub-folder.
- `(p:m)(d1)\(d0)\(f)` puts music under your Music folder as `Artist\Album\Song.mp3`.
- `(p)(f)_(d:yyyyMMdd)` adds the date to the name.

The settings window shows the output path for a sample input while you type. If the output file already exists, a number is added to the new file's name instead of overwriting the existing one.

## Action on the original file

**Action when conversion succeed** applies only when the conversion worked:

- **None** keeps the original file.
- **Move in an archive folder** moves it to an archive sub-folder next to it.
- **Delete** deletes it.

## Application settings

The **Application** tab holds the options shared by all presets:

- **Language** of the interface.
- **Theme**: same as Windows, light or dark (applies the next time File Converter opens).
- **Maximum number of simultaneous conversions**: how many files are converted at the same time.
- **Hardware acceleration mode**: **Automatic** tries the NVIDIA, AMD and Intel encoders available on the computer and uses the first one that works, or the processor if none does. You can also force a specific one, or choose **Off**.
- **Use the CPU if GPU encoding fails**: retries a failed GPU conversion on the processor.
- **Automatically exit when all conversions finished**, after the waiting duration you set.
- **Copy files in clipboard after conversion**, to paste the results right away.
- **Automatically check for updates when File Converter starts**.

Your settings are saved in `%LOCALAPPDATA%\FileConverter\Settings.user.xml`.

## Supported file formats

### Outputs

| Category | Formats |
| --- | --- |
| Video | Mp4, Mkv, Webm, Ogv, Avi |
| Animated image | Gif, Webp |
| Audio | Mp3, Aac, Ogg, Flac, Alac, Wav |
| Image | Png, Jpg, Webp, Avif, Tiff, Bmp, Ico |
| Document | Pdf, Docx |

### Inputs (default presets)

| Category | Formats |
| --- | --- |
| Video | 3gp, 3gpp, avi, bik, flv, m2ts, m4v, mkv, mov, mp4, mpeg, mpg, mts, ogv, rm, ts, vob, webm, wmv |
| Audio | aac, aiff, amr, ape, flac, m4a, m4b, mp3, oga, ogg, opus, wav, wma, audio CD tracks (cda) |
| Image | avif, bmp, dds, exr, gif, heic, ico, jfif, jpeg, jpg, png, psd, svg, tga, tif, tiff, webp, xcf |
| Camera RAW | arw, cr2, dng, nef, raf |
| Document | pdf, md, doc, docx, odt, odp, ods, ppt, pptx, xls, xlsx |

Converting Office documents (doc, docx, odt, ppt, pptx, odp, xls, xlsx, ods) uses Microsoft Office, which must be installed. DVD extraction presets work on the `.vob` files of a DVD.
