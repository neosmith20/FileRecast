# Troubleshooting

## The FileRecast menu doesn't appear

- **Windows 11**: FileRecast appears in the compact menu and under **Show more options** (or **Shift + F10**). If it is missing from the compact menu only, sign out and back in: the Windows 11 menu is registered for each user the first time FileRecast runs after installation. The full menu under **Show more options** always works.
- **No preset accepts this file type**: a preset only appears when every selected file matches one of its input formats. Open **FileRecast Settings**, select a preset and tick the missing format in **Input formats**, or create a new preset for it.
- **Right after installing or updating**: Windows Explorer may still use the previous version. Sign out and back in, or restart Explorer (Task Manager > **Windows Explorer** > **Restart**).
- If it still doesn't appear, uninstall FileRecast, restart the computer, then install the [latest release](https://github.com/neosmith20/FileRecast/releases/latest) again.

## A preset is greyed out

The selection contains files that the preset doesn't accept. Select only compatible files, or add the missing input formats to the preset.

## Windows warns when installing

The installer isn't code-signed yet, so Windows SmartScreen doesn't recognize it. Click **More info**, then **Run anyway**. Only download the installer from this project's [releases page](https://github.com/neosmith20/FileRecast/releases).

## A video conversion fails or is slow with the GPU

- In **FileRecast Settings** > **Application**, set **Hardware acceleration mode** to **Automatic**. It uses the first GPU encoder that works on your computer, or the processor if none does.
- Keep **Use the CPU if GPU encoding fails** ticked, so that a failed GPU conversion is retried on the processor.
- Update your graphics driver. Older GPUs don't support H.265 or AV1 encoding; Automatic mode handles this by falling back to the processor.
- If problems remain, set the mode to **Off** to always use the processor.

## Office documents don't convert

Word, Excel and PowerPoint files (and their OpenDocument equivalents) are converted by Microsoft Office, which must be installed and activated. Close any Office dialog left open (for example a license or "safe mode" prompt), then try again.

## Other programs are slow or crash when opening a file dialog

Before version 2.4, the Explorer menu loaded .NET into every program that shows Explorer windows or file dialogs, which could upset some applications. Update to the [latest release](https://github.com/neosmith20/FileRecast/releases/latest): its menu is native code and doesn't have this problem.

## Restoring the default presets

Close FileRecast, then delete `%LOCALAPPDATA%\FileRecast\Settings.user.xml`. The default presets come back the next time FileRecast starts. Use **Export** in the settings first if you want to keep your own presets.

## Diagnostics logs

FileRecast writes a log of each run to `%LOCALAPPDATA%\FileRecast\Diagnostics-<time>` (paste this path in the Explorer address bar). Logs are kept for one day. Attach the folder of the run that failed when you [report an issue](https://github.com/neosmith20/FileRecast/issues).

To watch a conversion live, run `FileRecast.exe --verbose` from the installation folder (by default `C:\Program Files\FileRecast`).
