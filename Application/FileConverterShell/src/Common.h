// <copyright file="Common.h" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>
//
// Native explorer extension of File Converter.
// It replaces the former .NET (SharpShell) extension: a native extension does not load the .NET runtime in every process
// that shows a file menu or a file dialog (github issue #783) and opens much faster (github issue #772).

#pragma once

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif

#include <windows.h>
#include <shlobj.h>
#include <shobjidl.h>

#include <memory>
#include <string>
#include <vector>

namespace FileConverterShell
{
    // {9181D648-9757-4D60-8AF5-4A015B364ECC}: classic context menu handler (IContextMenu).
    extern const CLSID CLSID_ContextMenu;

    // {4C48BC89-955F-4BFF-BE45-9892C65F6F1F}: Windows 11 context menu handler (IExplorerCommand, registered by the sparse package).
    extern const CLSID CLSID_ExplorerCommand;

    // Module state (object count and lock count for DllCanUnloadNow).
    void ModuleAddRef();
    void ModuleRelease();
    HINSTANCE ModuleInstance();
    LONG ModuleReferenceCount();

    // A conversion preset as described in the File Converter settings file.
    struct Preset
    {
        std::wstring fullName;              // Full name, with the folders: "Folder/Sub folder/Name".
        std::wstring name;                  // Display name (last part of the full name).
        std::vector<std::wstring> folders;  // Folders of the preset.
        std::vector<std::wstring> inputTypes; // Lowercase input extensions, without dot.

        bool Accepts(const std::wstring& extension) const;
    };

    struct Settings
    {
        std::vector<Preset> presets;
        bool displayPresetIcons = false;
    };

    // Returns the conversion presets (the settings file is read again only when it changed).
    std::shared_ptr<const Settings> GetSettings();

    // Reads the conversion presets of a settings file (exposed for the tests).
    bool LoadPresetsFromFile(const std::wstring& path, std::vector<Preset>& presets);

    // Quotes a command line argument following the CommandLineToArgvW rules (exposed for the tests).
    std::wstring QuoteCommandLineArgument(const std::wstring& argument);

    // Path of FileConverter.exe (from the registry, or next to this dll).
    std::wstring GetFileConverterPath();

    // Lowercase extension of a path, without dot (empty if none).
    std::wstring GetExtension(const std::wstring& path);

    // Compatibility of a preset with a selection of files.
    enum class PresetState
    {
        Hidden,    // No selected file can be converted with the preset.
        Disabled,  // Some selected files can be converted, but not all of them.
        Enabled,   // All the selected files can be converted.
    };

    PresetState GetPresetState(const Preset& preset, const std::vector<std::wstring>& selectedExtensions);

    // Extensions of the selected files (files without extension are ignored).
    std::vector<std::wstring> GetSelectedExtensions(const std::vector<std::wstring>& selectedPaths);

    // Starts File Converter.
    void LaunchConversion(const std::wstring& presetFullName, const std::vector<std::wstring>& selectedPaths, HWND owner);
    void LaunchSettings(HWND owner);

    // Icons (resource identifiers in FileConverterShell.rc).
    enum class IconId
    {
        Application = 101,
        Folder = 102,
        Preset = 103,
        Settings = 104,
    };

    // 32-bit premultiplied ARGB bitmap of an icon for menus (owned by the module, do not delete).
    HBITMAP GetMenuBitmap(IconId icon);

    // "<dll path>,-<resource id>" icon location, used by the Windows 11 menu.
    std::wstring GetIconLocation(IconId icon);

    void ReleaseMenuBitmaps();

    // Paths of the selected items of an IShellItemArray (file system items only).
    std::vector<std::wstring> GetPathsFromShellItemArray(IShellItemArray* items);
}
