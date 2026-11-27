// <copyright file="Common.cpp" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

#include "Common.h"

#include <shlwapi.h>
#include <xmllite.h>

#include <algorithm>
#include <cwctype>
#include <mutex>

namespace FileConverterShell
{
    namespace
    {
        // Keep the command line far below the 32767 characters limit of CreateProcess:
        // longer selections are passed through a file list (same limit as the former .NET extension).
        const size_t MaximumCommandLineLength = 8000;

        std::mutex settingsMutex;
        std::shared_ptr<const Settings> cachedSettings;
        std::wstring cachedSettingsPath;
        FILETIME cachedSettingsTimestamp = {};

        std::mutex bitmapMutex;
        HBITMAP menuBitmaps[4] = {};

        std::wstring ToLower(std::wstring value)
        {
            std::transform(value.begin(), value.end(), value.begin(), [](wchar_t character) { return static_cast<wchar_t>(std::towlower(character)); });
            return value;
        }

        std::wstring Trim(const std::wstring& value)
        {
            size_t begin = value.find_first_not_of(L" \t\r\n");
            if (begin == std::wstring::npos)
            {
                return std::wstring();
            }

            size_t end = value.find_last_not_of(L" \t\r\n");
            return value.substr(begin, end - begin + 1);
        }

        std::wstring ReadRegistryString(HKEY root, const wchar_t* subKey, const wchar_t* valueName)
        {
            wchar_t buffer[MAX_PATH * 2] = {};
            DWORD size = sizeof(buffer) - sizeof(wchar_t);
            if (RegGetValueW(root, subKey, valueName, RRF_RT_REG_SZ | RRF_RT_REG_EXPAND_SZ, nullptr, buffer, &size) != ERROR_SUCCESS)
            {
                return std::wstring();
            }

            return buffer;
        }

        std::wstring GetModuleDirectory()
        {
            wchar_t path[MAX_PATH * 2] = {};
            DWORD length = GetModuleFileNameW(ModuleInstance(), path, ARRAYSIZE(path));
            if (length == 0 || length >= ARRAYSIZE(path))
            {
                return std::wstring();
            }

            PathRemoveFileSpecW(path);
            return path;
        }

        std::wstring GetDirectory(const std::wstring& filePath)
        {
            size_t separator = filePath.find_last_of(L"\\/");
            return separator == std::wstring::npos ? std::wstring() : filePath.substr(0, separator);
        }

        bool FileExists(const std::wstring& path)
        {
            DWORD attributes = GetFileAttributesW(path.c_str());
            return attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_DIRECTORY) == 0;
        }

        std::wstring GetUserSettingsPath()
        {
            wchar_t* localAppData = nullptr;
            std::wstring path;
            if (SUCCEEDED(SHGetKnownFolderPath(FOLDERID_LocalAppData, KF_FLAG_DEFAULT, nullptr, &localAppData)))
            {
                path = std::wstring(localAppData) + L"\\FileConverter\\Settings.user.xml";
            }

            CoTaskMemFree(localAppData);
            return path;
        }

        bool ReadDisplayPresetIcons()
        {
            std::wstring value = ReadRegistryString(HKEY_CURRENT_USER, L"Software\\FileConverter", L"DisplayPresetIcons");
            return _wcsicmp(value.c_str(), L"True") == 0;
        }
    }

    // Reads the conversion presets of a File Converter settings file (Settings.user.xml or Settings.default.xml):
    // <Settings><ConversionPreset Name="Folder/Name"><InputTypes>mp3</InputTypes>...</ConversionPreset>...</Settings>
    bool LoadPresetsFromFile(const std::wstring& path, std::vector<Preset>& presets)
    {
        IStream* stream = nullptr;
        if (FAILED(SHCreateStreamOnFileEx(path.c_str(), STGM_READ | STGM_SHARE_DENY_NONE, FILE_ATTRIBUTE_NORMAL, FALSE, nullptr, &stream)))
        {
            return false;
        }

        IXmlReader* reader = nullptr;
        bool success = false;
        if (SUCCEEDED(CreateXmlReader(__uuidof(IXmlReader), reinterpret_cast<void**>(&reader), nullptr)) &&
            SUCCEEDED(reader->SetProperty(XmlReaderProperty_DtdProcessing, DtdProcessing_Prohibit)) &&
            SUCCEEDED(reader->SetInput(stream)))
        {
            success = true;
            Preset* currentPreset = nullptr;
            bool inInputTypes = false;
            std::wstring text;

            XmlNodeType nodeType;
            HRESULT result;
            while ((result = reader->Read(&nodeType)) == S_OK)
            {
                UINT depth = 0;
                reader->GetDepth(&depth);

                if (nodeType == XmlNodeType_Element)
                {
                    const wchar_t* localName = nullptr;
                    reader->GetLocalName(&localName, nullptr);
                    bool isEmpty = reader->IsEmptyElement() != FALSE;

                    if (depth == 1 && wcscmp(localName, L"ConversionPreset") == 0)
                    {
                        presets.emplace_back();
                        currentPreset = &presets.back();

                        if (reader->MoveToAttributeByName(L"Name", nullptr) == S_OK)
                        {
                            const wchar_t* value = nullptr;
                            reader->GetValue(&value, nullptr);
                            currentPreset->fullName = value != nullptr ? value : L"";
                            reader->MoveToElement();
                        }

                        if (isEmpty)
                        {
                            currentPreset = nullptr;
                        }
                    }
                    else if (depth == 2 && currentPreset != nullptr && wcscmp(localName, L"InputTypes") == 0 && !isEmpty)
                    {
                        inInputTypes = true;
                        text.clear();
                    }
                }
                else if ((nodeType == XmlNodeType_Text || nodeType == XmlNodeType_CDATA) && inInputTypes)
                {
                    const wchar_t* value = nullptr;
                    reader->GetValue(&value, nullptr);
                    text += value != nullptr ? value : L"";
                }
                else if (nodeType == XmlNodeType_EndElement)
                {
                    // Note: XmlLite does not report the same depth for an end element as for its start element, so the names are compared.
                    const wchar_t* localName = nullptr;
                    reader->GetLocalName(&localName, nullptr);

                    if (inInputTypes)
                    {
                        // <InputTypes> only contains text: this is its end.
                        std::wstring inputType = ToLower(Trim(text));
                        if (!inputType.empty())
                        {
                            currentPreset->inputTypes.push_back(inputType);
                        }

                        inInputTypes = false;
                    }
                    else if (localName != nullptr && wcscmp(localName, L"ConversionPreset") == 0)
                    {
                        currentPreset = nullptr;
                    }
                }
            }

            if (FAILED(result))
            {
                // The file may be being written by File Converter right now: keep the previous presets.
                success = false;
            }
        }

        if (reader != nullptr)
        {
            reader->Release();
        }

        stream->Release();

        // Split full names in folders and names ("Folder/Sub folder/Name").
        for (Preset& preset : presets)
        {
            size_t start = 0;
            size_t separator;
            while ((separator = preset.fullName.find(L'/', start)) != std::wstring::npos)
            {
                preset.folders.push_back(preset.fullName.substr(start, separator - start));
                start = separator + 1;
            }

            preset.name = preset.fullName.substr(start);
        }

        presets.erase(std::remove_if(presets.begin(), presets.end(), [](const Preset& preset) { return preset.name.empty(); }), presets.end());
        return success;
    }

    namespace
    {
        HBITMAP CreatePremultipliedBitmapFromIcon(HICON icon, int size)
        {
            BITMAPINFO bitmapInfo = {};
            bitmapInfo.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
            bitmapInfo.bmiHeader.biWidth = size;
            bitmapInfo.bmiHeader.biHeight = -size; // Top-down.
            bitmapInfo.bmiHeader.biPlanes = 1;
            bitmapInfo.bmiHeader.biBitCount = 32;
            bitmapInfo.bmiHeader.biCompression = BI_RGB;

            HDC screen = GetDC(nullptr);
            void* bits = nullptr;
            HBITMAP bitmap = CreateDIBSection(screen, &bitmapInfo, DIB_RGB_COLORS, &bits, nullptr, 0);
            ReleaseDC(nullptr, screen);
            if (bitmap == nullptr || bits == nullptr)
            {
                return nullptr;
            }

            // Draw the color part, then the mask, to rebuild the alpha channel of icons that have none.
            std::vector<DWORD> mask(static_cast<size_t>(size) * size);
            HDC memoryDC = CreateCompatibleDC(nullptr);
            HGDIOBJ previous = SelectObject(memoryDC, bitmap);

            ZeroMemory(bits, static_cast<size_t>(size) * size * 4);
            DrawIconEx(memoryDC, 0, 0, icon, size, size, 0, nullptr, DI_MASK);
            memcpy(mask.data(), bits, mask.size() * 4);

            ZeroMemory(bits, static_cast<size_t>(size) * size * 4);
            DrawIconEx(memoryDC, 0, 0, icon, size, size, 0, nullptr, DI_NORMAL);
            GdiFlush();

            SelectObject(memoryDC, previous);
            DeleteDC(memoryDC);

            DWORD* pixels = static_cast<DWORD*>(bits);
            bool hasAlpha = false;
            for (size_t index = 0; index < mask.size(); ++index)
            {
                if ((pixels[index] & 0xFF000000) != 0)
                {
                    hasAlpha = true;
                    break;
                }
            }

            for (size_t index = 0; index < mask.size(); ++index)
            {
                DWORD pixel = pixels[index];
                BYTE alpha = hasAlpha ? static_cast<BYTE>(pixel >> 24) : ((mask[index] & 0x00FFFFFF) == 0 ? 0xFF : 0x00);
                BYTE red = static_cast<BYTE>(((pixel >> 16) & 0xFF) * alpha / 255);
                BYTE green = static_cast<BYTE>(((pixel >> 8) & 0xFF) * alpha / 255);
                BYTE blue = static_cast<BYTE>((pixel & 0xFF) * alpha / 255);

                // DrawIconEx already premultiplies the colors of 32-bit icons.
                if (hasAlpha)
                {
                    red = static_cast<BYTE>((pixel >> 16) & 0xFF);
                    green = static_cast<BYTE>((pixel >> 8) & 0xFF);
                    blue = static_cast<BYTE>(pixel & 0xFF);
                }

                pixels[index] = (static_cast<DWORD>(alpha) << 24) | (static_cast<DWORD>(red) << 16) | (static_cast<DWORD>(green) << 8) | blue;
            }

            return bitmap;
        }
    }

    std::wstring QuoteCommandLineArgument(const std::wstring& argument)
    {
        // Quote following the CommandLineToArgvW rules (backslashes before a quote are doubled).
        std::wstring quoted = L"\"";
        size_t backslashes = 0;
        for (wchar_t character : argument)
        {
            if (character == L'\\')
            {
                ++backslashes;
                continue;
            }

            if (character == L'"')
            {
                quoted.append(backslashes * 2 + 1, L'\\');
            }
            else
            {
                quoted.append(backslashes, L'\\');
            }

            backslashes = 0;
            quoted.push_back(character);
        }

        quoted.append(backslashes * 2, L'\\');
        quoted.push_back(L'"');
        return quoted;
    }

    namespace
    {
        std::string ToUtf8(const std::wstring& value)
        {
            if (value.empty())
            {
                return std::string();
            }

            int length = WideCharToMultiByte(CP_UTF8, 0, value.c_str(), static_cast<int>(value.size()), nullptr, 0, nullptr, nullptr);
            std::string result(static_cast<size_t>(length), '\0');
            WideCharToMultiByte(CP_UTF8, 0, value.c_str(), static_cast<int>(value.size()), &result[0], length, nullptr, nullptr);
            return result;
        }

        // Writes the file list in the temp folder (UTF-8, one path per line). File Converter deletes it once read.
        std::wstring WriteFileList(const std::vector<std::wstring>& paths)
        {
            wchar_t tempDirectory[MAX_PATH + 1] = {};
            if (GetTempPathW(ARRAYSIZE(tempDirectory), tempDirectory) == 0)
            {
                return std::wstring();
            }

            for (int index = 0; index < 1000; ++index)
            {
                std::wstring path = std::wstring(tempDirectory) + (index == 0 ? L"file-converter-input-list.txt" : L"file-converter-input-list-" + std::to_wstring(index) + L".txt");
                HANDLE file = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_TEMPORARY, nullptr);
                if (file == INVALID_HANDLE_VALUE)
                {
                    if (GetLastError() == ERROR_FILE_EXISTS)
                    {
                        continue;
                    }

                    return std::wstring();
                }

                bool success = true;
                for (const std::wstring& filePath : paths)
                {
                    std::string line = ToUtf8(filePath) + "\r\n";
                    DWORD written = 0;
                    if (!WriteFile(file, line.data(), static_cast<DWORD>(line.size()), &written, nullptr) || written != line.size())
                    {
                        success = false;
                        break;
                    }
                }

                CloseHandle(file);
                if (!success)
                {
                    DeleteFileW(path.c_str());
                    return std::wstring();
                }

                return path;
            }

            return std::wstring();
        }

        void StartFileConverter(const std::wstring& arguments, HWND owner)
        {
            std::wstring executable = GetFileConverterPath();
            if (executable.empty() || !FileExists(executable))
            {
                MessageBoxW(owner, L"Can't find the File Converter executable. You should try to reinstall the application.", L"File Converter", MB_OK | MB_ICONERROR);
                return;
            }

            std::wstring commandLine = QuoteCommandLineArgument(executable) + L" " + arguments;
            std::wstring workingDirectory = GetDirectory(executable);

            STARTUPINFOW startupInfo = {};
            startupInfo.cb = sizeof(startupInfo);
            PROCESS_INFORMATION processInformation = {};
            if (!CreateProcessW(executable.c_str(), &commandLine[0], nullptr, nullptr, FALSE, 0, nullptr, workingDirectory.empty() ? nullptr : workingDirectory.c_str(), &startupInfo, &processInformation))
            {
                MessageBoxW(owner, L"Can't start File Converter.", L"File Converter", MB_OK | MB_ICONERROR);
                return;
            }

            CloseHandle(processInformation.hThread);
            CloseHandle(processInformation.hProcess);
        }
    }

    bool Preset::Accepts(const std::wstring& extension) const
    {
        return std::find(this->inputTypes.begin(), this->inputTypes.end(), extension) != this->inputTypes.end();
    }

    std::wstring GetFileConverterPath()
    {
        std::wstring path = ReadRegistryString(HKEY_CURRENT_USER, L"Software\\FileConverter", L"Path");
        if (path.empty())
        {
            path = ReadRegistryString(HKEY_LOCAL_MACHINE, L"Software\\FileConverter", L"Path");
        }

        if (path.empty() || !FileExists(path))
        {
            // Fallback: File Converter is installed next to this extension.
            std::wstring localPath = GetModuleDirectory() + L"\\FileConverter.exe";
            if (FileExists(localPath))
            {
                path = localPath;
            }
        }

        return path;
    }

    std::shared_ptr<const Settings> GetSettings()
    {
        std::wstring settingsPath = GetUserSettingsPath();
        if (settingsPath.empty() || !FileExists(settingsPath))
        {
            std::wstring executable = GetFileConverterPath();
            settingsPath = executable.empty() ? std::wstring() : GetDirectory(executable) + L"\\Settings.default.xml";
        }

        WIN32_FILE_ATTRIBUTE_DATA attributes = {};
        FILETIME timestamp = {};
        if (!settingsPath.empty() && GetFileAttributesExW(settingsPath.c_str(), GetFileExInfoStandard, &attributes))
        {
            timestamp = attributes.ftLastWriteTime;
        }

        std::lock_guard<std::mutex> lock(settingsMutex);

        // Cheap check: the file is parsed again only when it changed.
        if (cachedSettings != nullptr && settingsPath == cachedSettingsPath && CompareFileTime(&timestamp, &cachedSettingsTimestamp) == 0)
        {
            return cachedSettings;
        }

        std::shared_ptr<Settings> settings = std::make_shared<Settings>();
        settings->displayPresetIcons = ReadDisplayPresetIcons();

        if (!settingsPath.empty() && LoadPresetsFromFile(settingsPath, settings->presets))
        {
            cachedSettings = settings;
            cachedSettingsPath = settingsPath;
            cachedSettingsTimestamp = timestamp;
        }
        else if (cachedSettings == nullptr)
        {
            // Never return null: no presets means no menu.
            cachedSettings = std::make_shared<Settings>();
        }

        return cachedSettings;
    }

    std::wstring GetExtension(const std::wstring& path)
    {
        const wchar_t* extension = PathFindExtensionW(path.c_str());
        if (extension == nullptr || *extension != L'.' || extension[1] == L'\0')
        {
            return std::wstring();
        }

        return ToLower(extension + 1);
    }

    std::vector<std::wstring> GetSelectedExtensions(const std::vector<std::wstring>& selectedPaths)
    {
        std::vector<std::wstring> extensions;
        for (const std::wstring& path : selectedPaths)
        {
            std::wstring extension = GetExtension(path);
            if (!extension.empty())
            {
                extensions.push_back(extension);
            }
        }

        return extensions;
    }

    PresetState GetPresetState(const Preset& preset, const std::vector<std::wstring>& selectedExtensions)
    {
        size_t compatibleCount = 0;
        for (const std::wstring& extension : selectedExtensions)
        {
            if (preset.Accepts(extension))
            {
                ++compatibleCount;
            }
        }

        if (compatibleCount == 0)
        {
            return PresetState::Hidden;
        }

        return compatibleCount == selectedExtensions.size() ? PresetState::Enabled : PresetState::Disabled;
    }

    void LaunchConversion(const std::wstring& presetFullName, const std::vector<std::wstring>& selectedPaths, HWND owner)
    {
        std::wstring arguments = L"--conversion-preset " + QuoteCommandLineArgument(presetFullName);
        std::wstring fileArguments;
        for (const std::wstring& path : selectedPaths)
        {
            fileArguments += L" " + QuoteCommandLineArgument(path);
        }

        if (arguments.size() + fileArguments.size() < MaximumCommandLineLength)
        {
            StartFileConverter(arguments + fileArguments, owner);
            return;
        }

        // Too many files for the command line: pass them through a file.
        std::wstring fileListPath = WriteFileList(selectedPaths);
        if (fileListPath.empty())
        {
            MessageBoxW(owner, L"Can't write the list of files to convert in the temporary folder.", L"File Converter", MB_OK | MB_ICONERROR);
            return;
        }

        StartFileConverter(arguments + L" --input-files " + QuoteCommandLineArgument(fileListPath), owner);
    }

    void LaunchSettings(HWND owner)
    {
        StartFileConverter(L"--settings", owner);
    }

    HBITMAP GetMenuBitmap(IconId icon)
    {
        int index = static_cast<int>(icon) - static_cast<int>(IconId::Application);
        if (index < 0 || index >= static_cast<int>(ARRAYSIZE(menuBitmaps)))
        {
            return nullptr;
        }

        std::lock_guard<std::mutex> lock(bitmapMutex);
        if (menuBitmaps[index] == nullptr)
        {
            int size = GetSystemMetrics(SM_CXSMICON);
            HICON handle = static_cast<HICON>(LoadImageW(ModuleInstance(), MAKEINTRESOURCEW(static_cast<int>(icon)), IMAGE_ICON, size, size, LR_DEFAULTCOLOR));
            if (handle != nullptr)
            {
                menuBitmaps[index] = CreatePremultipliedBitmapFromIcon(handle, size);
                DestroyIcon(handle);
            }
        }

        return menuBitmaps[index];
    }

    std::wstring GetIconLocation(IconId icon)
    {
        wchar_t path[MAX_PATH * 2] = {};
        GetModuleFileNameW(ModuleInstance(), path, ARRAYSIZE(path));
        return std::wstring(path) + L",-" + std::to_wstring(static_cast<int>(icon));
    }

    void ReleaseMenuBitmaps()
    {
        std::lock_guard<std::mutex> lock(bitmapMutex);
        for (HBITMAP& bitmap : menuBitmaps)
        {
            if (bitmap != nullptr)
            {
                DeleteObject(bitmap);
                bitmap = nullptr;
            }
        }
    }

    std::vector<std::wstring> GetPathsFromShellItemArray(IShellItemArray* items)
    {
        std::vector<std::wstring> paths;
        DWORD count = 0;
        if (items == nullptr || FAILED(items->GetCount(&count)))
        {
            return paths;
        }

        for (DWORD index = 0; index < count; ++index)
        {
            IShellItem* item = nullptr;
            if (FAILED(items->GetItemAt(index, &item)))
            {
                continue;
            }

            wchar_t* path = nullptr;
            if (SUCCEEDED(item->GetDisplayName(SIGDN_FILESYSPATH, &path)) && path != nullptr)
            {
                paths.emplace_back(path);
                CoTaskMemFree(path);
            }

            item->Release();
        }

        return paths;
    }
}
