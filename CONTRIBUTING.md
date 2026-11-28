# Contributing to FileRecast

Thanks for helping. Bug reports and ideas go in the [issues](https://github.com/neosmith20/FileRecast/issues); code, presets and translations come as pull requests against `main`.

## Project layout

FileRecast is based on File Converter: the source folders, projects and C# namespaces keep their original `FileConverter` names, which keeps the history easy to follow. The product (executable, installer, menus, settings folder) is named FileRecast.

| Folder | Contents |
| --- | --- |
| `Application/FileConverter` | The WPF application (.NET Framework 4.8): conversions, settings window, presets |
| `Application/FileConverterShell` | The Windows Explorer context menu (native C++): classic menu, Windows 11 menu and its sparse package, and its tests |
| `Application/FileConverterExtension` | Code shared by the application (paths, settings) |
| `Installer` | WiX 5 installer project |
| `Middleware` | Bundled ffmpeg (zipped) and Ghostscript, with their version files |
| `Tools/CodeCheck` | Static checks run by CI (C# syntax, project items, resources, presets, installer) |
| `Tools/ffmpeg-smoke-test.ps1`, `Tests` | ffmpeg smoke tests and output file name tests |
| `PresetSamples` | Example presets that users can import |
| `docs` | User documentation |

## Building

Requirements:

- Windows 10 or 11 (64-bit)
- Visual Studio 2022 with the **.NET desktop development** and **Desktop development with C++** workloads (including a Windows 10/11 SDK)
- For the installer: the [HeatWave extension](https://marketplace.visualstudio.com/items?itemName=FireGiant.FireGiantHeatWaveDev17) for WiX 5 (WiX itself comes from NuGet)

Open `FileConverter.sln`, select **Release | x64** and build. The installer is written to `Installer/bin/x64/Release/FileRecast-setup.msi`. From a Developer PowerShell:

```powershell
msbuild FileConverter.sln -p:Configuration=Release -p:Platform=x64 -restore
```

ffmpeg is extracted from `Middleware/ffmpeg/ffmpeg.zip` next to `FileRecast.exe` during the build.

## Checks

Every push and pull request is built by GitHub Actions ([build.yml](.github/workflows/build.yml)):

- Release x64 build of the application, the Explorer extension and the installer, with the .NET code analyzers (warnings are listed in the run summary).
- Explorer extension tests (`Application/FileConverterShell/tests`): reading the presets, classic and Windows 11 menus, and a check that the DLL only depends on Windows.
- Static checks with [Tools/CodeCheck](Tools/CodeCheck/README.md). Run them locally with `dotnet run -c Release --project Tools/CodeCheck -- .`
- ffmpeg smoke tests ([Tools/ffmpeg-smoke-test.ps1](Tools/ffmpeg-smoke-test.ps1)): the bundled ffmpeg must accept the command lines FileRecast generates and know every GPU encoder option it uses.
- Output file name template tests ([Tests/PathHelpers.Tests.ps1](Tests/PathHelpers.Tests.ps1)).

The installer of each run is available as a download (artifact) on the run's page, which is handy for testing a change before it's released.

## Translations

Interface texts are in `Application/FileConverter/Properties/Resources.resx` (English) and one `Resources.<culture>.resx` file per translation (for example `Resources.fr-FR.resx`). To fix a translation, edit the file for your language and open a pull request. To start a new one, copy `Resources.resx` to `Resources.<culture>.resx`, add it to `FileConverter.csproj` next to the other translations, and translate the values. Texts missing from a translation are shown in English. The static checks verify the file names, that the file is listed in the project, and that translations don't use placeholders the code doesn't provide.

## Releases

1. Set the new version in `Application/FileConverter/Properties/AssemblyInfo.cs`, `Installer/Product.wxs` and `Installer/Installer.wixproj`.
2. Add a `## Version x.y.z` section at the top of [CHANGELOG.md](CHANGELOG.md). It becomes the release notes.
3. Push to `main`, then open **Actions > Release > Run workflow** on GitHub (branch `main`).

The [release workflow](.github/workflows/release.yml) builds and tests everything, creates the release as a draft, attaches the installer, publishes it, and updates `version.xml` so installed copies offer the update.

The repository uses **immutable releases**: once published, a release can't receive files and its version number can never be used again. Don't publish releases by hand on github.com, always use the workflow.

## Code signing

The build signs `FileRecast.exe`, `FileConverterExtension.dll`, `FileConverterShell.dll` and the installer with [Azure Artifact Signing](https://learn.microsoft.com/azure/artifact-signing/) as soon as its credentials are configured (repository **Settings > Secrets and variables > Actions**). Without them, unsigned files are built and SmartScreen warns when installing.

- Secrets: `AZURE_TENANT_ID`, `AZURE_CLIENT_ID`, `AZURE_CLIENT_SECRET` (an app registration with the "Artifact Signing Certificate Profile Signer" role on the signing account).
- Variables: `SIGNING_ENDPOINT` (for example `https://eus.codesigning.azure.net/`), `SIGNING_ACCOUNT`, `SIGNING_PROFILE`.
- Optional variable `SIGNING_PUBLISHER`: the subject of the signing certificate (for example `CN=Your Name, O=Your Name, ...`). When set, the Windows 11 menu package is signed too; otherwise it is installed as an unsigned package.

## Updating ffmpeg

ffmpeg comes from the [gyan.dev](https://www.gyan.dev/ffmpeg/builds/) "essentials" builds. `ffmpeg.exe` is larger than GitHub's 100 MB file limit, so it is stored compressed in `Middleware/ffmpeg/ffmpeg.zip`.

To update it, write the new version in `Middleware/ffmpeg/ffmpeg.version` and push, or run **Actions > Update ffmpeg**. The [workflow](.github/workflows/update-ffmpeg.yml) downloads it, verifies its SHA-256 checksum, runs the smoke tests, commits it and builds everything.

## Updating Ghostscript

Ghostscript (used to read Pdf files) comes from the official Artifex releases. Write a version (or `latest`) in `Middleware/gs/ghostscript.version` and push, or run **Actions > Update Ghostscript**. The [workflow](.github/workflows/update-ghostscript.yml) downloads the installer, verifies its SHA-256 digest and its Artifex signature, extracts and tests `gsdll64.dll` and `gswin64c.exe`, commits them and builds everything.

## License

By contributing, you agree that your contributions are released under the project's [GPL v3 license](LICENSE.md).
