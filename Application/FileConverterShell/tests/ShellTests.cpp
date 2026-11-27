// <copyright file="ShellTests.cpp" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>
//
// Tests of the native explorer extension, run by the continuous integration:
//   FileConverterShellTests.exe <path of Settings.default.xml>
// They exercise the settings parsing, the preset matching and both COM handlers (classic menu and Windows 11 menu)
// on real files, like explorer does.

#include "../src/Common.h"
#include "../src/ContextMenu.h"

#include <shellapi.h>
#include <shlwapi.h>

#include <cstdio>
#include <fstream>
#include <string>

using namespace FileConverterShell;

namespace
{
    int failures = 0;
    int checks = 0;

    void Check(bool condition, const char* description)
    {
        ++checks;
        if (!condition)
        {
            ++failures;
            std::printf("FAIL %s\n", description);
        }
        else
        {
            std::printf("PASS %s\n", description);
        }
    }

    std::wstring TempDirectory()
    {
        wchar_t path[MAX_PATH + 1] = {};
        GetTempPathW(ARRAYSIZE(path), path);
        std::wstring directory = std::wstring(path) + L"FileConverterShellTests";
        CreateDirectoryW(directory.c_str(), nullptr);
        return directory;
    }

    std::wstring CreateTestFile(const std::wstring& name)
    {
        std::wstring path = TempDirectory() + L"\\" + name;
        HANDLE file = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
        CloseHandle(file);
        return path;
    }

    const Preset* FindPreset(const Settings& settings, const wchar_t* fullName)
    {
        for (const Preset& preset : settings.presets)
        {
            if (preset.fullName == fullName)
            {
                return &preset;
            }
        }

        return nullptr;
    }

    IShellItemArray* CreateItemArray(const std::vector<std::wstring>& paths)
    {
        std::vector<PIDLIST_ABSOLUTE> pidls;
        for (const std::wstring& path : paths)
        {
            PIDLIST_ABSOLUTE pidl = nullptr;
            if (SUCCEEDED(SHParseDisplayName(path.c_str(), nullptr, &pidl, 0, nullptr)))
            {
                pidls.push_back(pidl);
            }
        }

        IShellItemArray* items = nullptr;
        SHCreateShellItemArrayFromIDLists(static_cast<UINT>(pidls.size()), const_cast<PCIDLIST_ABSOLUTE_ARRAY>(reinterpret_cast<PIDLIST_ABSOLUTE*>(pidls.data())), &items);
        for (PIDLIST_ABSOLUTE pidl : pidls)
        {
            CoTaskMemFree(pidl);
        }

        return items;
    }

    IDataObject* CreateDataObject(IShellItemArray* items)
    {
        IDataObject* dataObject = nullptr;
        if (items != nullptr)
        {
            items->BindToHandler(nullptr, BHID_DataObject, IID_PPV_ARGS(&dataObject));
        }

        return dataObject;
    }

    std::wstring GetMenuItemText(HMENU menu, int position)
    {
        wchar_t text[256] = {};
        GetMenuStringW(menu, static_cast<UINT>(position), text, ARRAYSIZE(text), MF_BYPOSITION);
        return text;
    }

    HMENU FindFileConverterSubMenu(HMENU menu)
    {
        for (int position = 0; position < GetMenuItemCount(menu); ++position)
        {
            if (GetMenuItemText(menu, position) == L"File Converter")
            {
                return GetSubMenu(menu, position);
            }
        }

        return nullptr;
    }

    void TestSettings(const std::wstring& defaultSettingsPath)
    {
        std::vector<Preset> presets;
        Check(LoadPresetsFromFile(defaultSettingsPath, presets), "Settings.default.xml is parsed");
        Check(presets.size() > 20, "Settings.default.xml contains the default presets");

        Settings settings;
        settings.presets = presets;
        const Preset* mp3 = FindPreset(settings, L"To Mp3");
        Check(mp3 != nullptr && mp3->Accepts(L"flac") && mp3->Accepts(L"amr"), "'To Mp3' accepts flac and amr files");
        Check(mp3 != nullptr && !mp3->Accepts(L"pdf"), "'To Mp3' does not accept pdf files");

        // Folders, case of the extensions, missing name.
        std::wstring customPath = TempDirectory() + L"\\Settings.custom.xml";
        {
            std::ofstream custom(customPath.c_str(), std::ios::binary);
            custom << "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<Settings>\n"
                      "  <ConversionPreset Name=\"Audio/Compressed/My mp3\" OutputType=\"Mp3\"><InputTypes> FLAC </InputTypes><InputTypes>wav</InputTypes>"
                      "<Settings Key=\"AudioBitrate\" Value=\"190\" /></ConversionPreset>\n"
                      "  <ConversionPreset Name=\"\xC3\x89t\xC3\xA9\" OutputType=\"Png\"><InputTypes>jpg</InputTypes></ConversionPreset>\n"
                      "  <ConversionPreset OutputType=\"Png\"><InputTypes>jpg</InputTypes></ConversionPreset>\n"
                      "</Settings>\n";
        }

        std::vector<Preset> customPresets;
        Check(LoadPresetsFromFile(customPath, customPresets), "custom settings are parsed");
        Check(customPresets.size() == 2, "presets without name are ignored");
        if (customPresets.size() == 2)
        {
            const Preset& preset = customPresets[0];
            Check(preset.name == L"My mp3" && preset.folders.size() == 2 && preset.folders[0] == L"Audio" && preset.folders[1] == L"Compressed", "preset folders are parsed");
            Check(preset.Accepts(L"flac") && preset.Accepts(L"wav") && preset.inputTypes.size() == 2, "input types are trimmed and lowercase (nested Settings elements ignored)");
            Check(customPresets[1].name == L"\u00C9t\u00E9", "non ASCII preset names are read");

            std::vector<std::wstring> flacAndWav = { L"flac", L"wav" };
            std::vector<std::wstring> flacAndPdf = { L"flac", L"pdf" };
            std::vector<std::wstring> pdfOnly = { L"pdf" };
            Check(GetPresetState(preset, flacAndWav) == PresetState::Enabled, "preset enabled when all the files are compatible");
            Check(GetPresetState(preset, flacAndPdf) == PresetState::Disabled, "preset disabled when some files are not compatible");
            Check(GetPresetState(preset, pdfOnly) == PresetState::Hidden, "preset hidden when no file is compatible");
        }

        std::vector<Preset> missing;
        Check(!LoadPresetsFromFile(TempDirectory() + L"\\missing.xml", missing), "a missing settings file is reported");

        std::wstring broken = TempDirectory() + L"\\Settings.broken.xml";
        {
            std::ofstream file(broken.c_str(), std::ios::binary);
            file << "<Settings><ConversionPreset Name=\"A\"><InputTypes>mp3</Inp";
        }

        std::vector<Preset> brokenPresets;
        Check(!LoadPresetsFromFile(broken, brokenPresets), "a truncated settings file (being written) is reported");
    }

    void TestHelpers()
    {
        Check(GetExtension(L"C:\\Music\\Song.FLAC") == L"flac", "extensions are lowercase");
        Check(GetExtension(L"C:\\Music.d\\README").empty(), "files without extension have no extension");
        Check(QuoteCommandLineArgument(L"C:\\My files\\a.mp3") == L"\"C:\\My files\\a.mp3\"", "paths are quoted");
        Check(QuoteCommandLineArgument(L"C:\\folder\\") == L"\"C:\\folder\\\\\"", "trailing backslashes are doubled before the closing quote");
        Check(QuoteCommandLineArgument(L"say \"hi\"") == L"\"say \\\"hi\\\"\"", "quotes are escaped");

        int argumentCount = 0;
        std::wstring commandLine = L"exe " + QuoteCommandLineArgument(L"a \"b\" c\\") + L" " + QuoteCommandLineArgument(L"C:\\x y\\");
        LPWSTR* arguments = CommandLineToArgvW(commandLine.c_str(), &argumentCount);
        Check(argumentCount == 3 && std::wstring(arguments[1]) == L"a \"b\" c\\" && std::wstring(arguments[2]) == L"C:\\x y\\", "quoted arguments round-trip through CommandLineToArgvW");
        LocalFree(arguments);
    }

    void TestClassicContextMenu(const std::wstring& flacFile, const std::wstring& pdfFile, const std::wstring& unknownFile)
    {
        struct Case
        {
            std::vector<std::wstring> files;
            bool expectMenu;
            const char* description;
        };

        Case cases[] = {
            { { flacFile }, true, "classic menu: shown for a flac file" },
            { { flacFile, pdfFile }, true, "classic menu: shown for a flac and a pdf file" },
            { { unknownFile }, false, "classic menu: hidden for an unknown file type" },
        };

        for (const Case& testCase : cases)
        {
            IShellItemArray* items = CreateItemArray(testCase.files);
            IDataObject* dataObject = CreateDataObject(items);

            IShellExtInit* init = nullptr;
            IContextMenu* contextMenu = nullptr;
            bool hasMenu = false;
            if (dataObject != nullptr && SUCCEEDED(CreateContextMenu(IID_PPV_ARGS(&init))) &&
                SUCCEEDED(init->Initialize(nullptr, dataObject, nullptr)) && SUCCEEDED(init->QueryInterface(IID_PPV_ARGS(&contextMenu))))
            {
                HMENU menu = CreatePopupMenu();
                HRESULT result = contextMenu->QueryContextMenu(menu, 0, 1, 0x7FFF, CMF_NORMAL);
                HMENU subMenu = FindFileConverterSubMenu(menu);
                hasMenu = subMenu != nullptr && HRESULT_CODE(result) > 0;

                if (subMenu != nullptr && testCase.files.size() == 1 && testCase.expectMenu)
                {
                    int count = GetMenuItemCount(subMenu);
                    Check(count > 3 && GetMenuItemText(subMenu, count - 1) == L"Configure presets...", "classic menu: presets then 'Configure presets...'");

                    CHAR verb[64] = {};
                    Check(SUCCEEDED(contextMenu->GetCommandString(0, GCS_VERBW, nullptr, verb, ARRAYSIZE(verb) / sizeof(wchar_t))), "classic menu: commands have a verb");
                }

                if (subMenu != nullptr && testCase.files.size() == 2)
                {
                    // 'To Mp3' accepts flac but not pdf: it is shown, but disabled.
                    bool foundDisabled = false;
                    for (int position = 0; position < GetMenuItemCount(subMenu); ++position)
                    {
                        if (GetMenuItemText(subMenu, position) == L"To Mp3")
                        {
                            foundDisabled = (GetMenuState(subMenu, static_cast<UINT>(position), MF_BYPOSITION) & MF_DISABLED) != 0;
                        }
                    }

                    Check(foundDisabled, "classic menu: presets not compatible with every selected file are disabled");
                }

                DestroyMenu(menu);
            }

            Check(hasMenu == testCase.expectMenu, testCase.description);

            if (contextMenu != nullptr) contextMenu->Release();
            if (init != nullptr) init->Release();
            if (dataObject != nullptr) dataObject->Release();
            if (items != nullptr) items->Release();
        }

        Check(GetMenuBitmap(IconId::Application) != nullptr, "classic menu: icons are loaded");
    }

    void TestWindows11Command(const std::wstring& flacFile, const std::wstring& unknownFile)
    {
        IClassFactory* factory = nullptr;
        Check(SUCCEEDED(DllGetClassObject(CLSID_ExplorerCommand, IID_PPV_ARGS(&factory))), "Windows 11 menu: class factory");

        IExplorerCommand* command = nullptr;
        if (factory == nullptr || FAILED(factory->CreateInstance(nullptr, IID_PPV_ARGS(&command))))
        {
            Check(false, "Windows 11 menu: command instance");
            if (factory != nullptr) factory->Release();
            return;
        }

        IShellItemArray* flacItems = CreateItemArray({ flacFile });
        IShellItemArray* unknownItems = CreateItemArray({ unknownFile });

        LPWSTR title = nullptr;
        Check(SUCCEEDED(command->GetTitle(flacItems, &title)) && title != nullptr && std::wstring(title) == L"File Converter", "Windows 11 menu: title");
        CoTaskMemFree(title);

        LPWSTR icon = nullptr;
        Check(SUCCEEDED(command->GetIcon(flacItems, &icon)) && icon != nullptr && std::wstring(icon).find(L",-101") != std::wstring::npos, "Windows 11 menu: icon location");
        CoTaskMemFree(icon);

        EXPCMDSTATE state = ECS_DISABLED;
        Check(SUCCEEDED(command->GetState(flacItems, TRUE, &state)) && state == ECS_ENABLED, "Windows 11 menu: shown for a flac file");
        Check(SUCCEEDED(command->GetState(unknownItems, TRUE, &state)) && state == ECS_HIDDEN, "Windows 11 menu: hidden for an unknown file type");

        EXPCMDFLAGS flags = ECF_DEFAULT;
        Check(SUCCEEDED(command->GetFlags(&flags)) && (flags & ECF_HASSUBCOMMANDS) != 0, "Windows 11 menu: has sub commands");

        IEnumExplorerCommand* enumerator = nullptr;
        int visible = 0;
        int total = 0;
        bool lastIsSettings = false;
        if (SUCCEEDED(command->EnumSubCommands(&enumerator)) && enumerator != nullptr)
        {
            IExplorerCommand* subCommand = nullptr;
            ULONG fetched = 0;
            while (enumerator->Next(1, &subCommand, &fetched) == S_OK && fetched == 1)
            {
                ++total;
                EXPCMDSTATE subState = ECS_HIDDEN;
                subCommand->GetState(flacItems, TRUE, &subState);
                if (subState != ECS_HIDDEN)
                {
                    ++visible;
                }

                LPWSTR subTitle = nullptr;
                lastIsSettings = SUCCEEDED(subCommand->GetTitle(flacItems, &subTitle)) && subTitle != nullptr && std::wstring(subTitle) == L"Configure presets...";
                CoTaskMemFree(subTitle);
                subCommand->Release();
            }

            enumerator->Release();
        }

        Check(total > 20 && visible > 3 && visible < total, "Windows 11 menu: compatible presets visible, others hidden");
        Check(lastIsSettings, "Windows 11 menu: ends with 'Configure presets...'");

        flacItems->Release();
        unknownItems->Release();
        command->Release();
        factory->Release();
    }
}

int wmain(int argc, wchar_t** argv)
{
    if (argc < 2)
    {
        std::printf("Usage: FileConverterShellTests.exe <Settings.default.xml>\n");
        return 2;
    }

    std::wstring defaultSettingsPath = argv[1];
    if (CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED) != S_OK)
    {
        std::printf("CoInitializeEx failed\n");
        return 2;
    }

    // The extension finds the settings next to FileConverter.exe: set up a fake installation next to this executable.
    wchar_t executablePath[MAX_PATH] = {};
    GetModuleFileNameW(nullptr, executablePath, ARRAYSIZE(executablePath));
    PathRemoveFileSpecW(executablePath);
    std::wstring installDirectory = executablePath;
    CopyFileW(defaultSettingsPath.c_str(), (installDirectory + L"\\Settings.default.xml").c_str(), FALSE);
    CopyFileW(argv[0], (installDirectory + L"\\FileConverter.exe").c_str(), FALSE);

    std::wstring flacFile = CreateTestFile(L"song.flac");
    std::wstring pdfFile = CreateTestFile(L"document.pdf");
    std::wstring unknownFile = CreateTestFile(L"data.unknownext");

    TestSettings(defaultSettingsPath);
    TestHelpers();
    TestClassicContextMenu(flacFile, pdfFile, unknownFile);
    TestWindows11Command(flacFile, unknownFile);

    Check(DllCanUnloadNow() == S_OK, "all COM objects are released");

    std::printf("RESULT: %d checks; %d failures\n", checks, failures);
    CoUninitialize();
    return failures == 0 ? 0 : 1;
}
