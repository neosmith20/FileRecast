// <copyright file="ContextMenu.cpp" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>
//
// Classic explorer context menu (IContextMenu). On Windows 11 it is displayed under "Show more options".

#include "Common.h"
#include "ContextMenu.h"

#include <shellapi.h>

#include <map>

namespace FileConverterShell
{
    namespace
    {
        enum class CommandType
        {
            Conversion,
            Settings,
        };

        struct Command
        {
            CommandType type;
            std::wstring presetFullName;
        };
    }

    class ContextMenu final : public IShellExtInit, public IContextMenu
    {
    public:
        ContextMenu()
        {
            ModuleAddRef();
        }

        // IUnknown
        IFACEMETHODIMP QueryInterface(REFIID riid, void** object) override
        {
            if (object == nullptr)
            {
                return E_POINTER;
            }

            if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IContextMenu))
            {
                *object = static_cast<IContextMenu*>(this);
            }
            else if (IsEqualIID(riid, IID_IShellExtInit))
            {
                *object = static_cast<IShellExtInit*>(this);
            }
            else
            {
                *object = nullptr;
                return E_NOINTERFACE;
            }

            this->AddRef();
            return S_OK;
        }

        IFACEMETHODIMP_(ULONG) AddRef() override
        {
            return InterlockedIncrement(&this->referenceCount);
        }

        IFACEMETHODIMP_(ULONG) Release() override
        {
            ULONG count = InterlockedDecrement(&this->referenceCount);
            if (count == 0)
            {
                delete this;
            }

            return count;
        }

        // IShellExtInit
        IFACEMETHODIMP Initialize(PCIDLIST_ABSOLUTE, IDataObject* dataObject, HKEY) override
        {
            this->selectedPaths.clear();
            if (dataObject == nullptr)
            {
                return E_INVALIDARG;
            }

            FORMATETC format = { CF_HDROP, nullptr, DVASPECT_CONTENT, -1, TYMED_HGLOBAL };
            STGMEDIUM medium = {};
            if (FAILED(dataObject->GetData(&format, &medium)))
            {
                return E_INVALIDARG;
            }

            HDROP drop = static_cast<HDROP>(GlobalLock(medium.hGlobal));
            if (drop != nullptr)
            {
                UINT count = DragQueryFileW(drop, 0xFFFFFFFF, nullptr, 0);
                for (UINT index = 0; index < count; ++index)
                {
                    UINT length = DragQueryFileW(drop, index, nullptr, 0);
                    std::wstring path(length + 1, L'\0');
                    DragQueryFileW(drop, index, &path[0], length + 1);
                    path.resize(length);
                    this->selectedPaths.push_back(path);
                }

                GlobalUnlock(medium.hGlobal);
            }

            ReleaseStgMedium(&medium);
            return this->selectedPaths.empty() ? E_INVALIDARG : S_OK;
        }

        // IContextMenu
        IFACEMETHODIMP QueryContextMenu(HMENU menu, UINT indexMenu, UINT firstCommandId, UINT lastCommandId, UINT flags) override
        {
            this->commands.clear();

            if ((flags & CMF_DEFAULTONLY) != 0)
            {
                return MAKE_HRESULT(SEVERITY_SUCCESS, FACILITY_NULL, 0);
            }

            std::shared_ptr<const Settings> settings = GetSettings();
            std::vector<std::wstring> extensions = GetSelectedExtensions(this->selectedPaths);

            HMENU fileConverterMenu = CreatePopupMenu();
            std::map<std::wstring, HMENU> folderMenus;
            UINT commandId = firstCommandId;
            bool hasPreset = false;

            for (const Preset& preset : settings->presets)
            {
                PresetState state = GetPresetState(preset, extensions);
                if (state == PresetState::Hidden || commandId > lastCommandId)
                {
                    continue;
                }

                // Folders ("Folder/Sub folder/Name").
                HMENU parent = fileConverterMenu;
                std::wstring folderKey;
                for (const std::wstring& folder : preset.folders)
                {
                    folderKey += folder + L"/";
                    auto iterator = folderMenus.find(folderKey);
                    if (iterator == folderMenus.end())
                    {
                        HMENU folderMenu = CreatePopupMenu();
                        AppendItem(parent, 0, folder, folderMenu, true, GetMenuBitmap(IconId::Folder));
                        iterator = folderMenus.emplace(folderKey, folderMenu).first;
                    }

                    parent = iterator->second;
                }

                AppendItem(parent, commandId, preset.name, nullptr, state == PresetState::Enabled, settings->displayPresetIcons ? GetMenuBitmap(IconId::Preset) : nullptr);
                this->commands[commandId - firstCommandId] = Command { CommandType::Conversion, preset.fullName };
                ++commandId;
                hasPreset = true;
            }

            if (!hasPreset || commandId > lastCommandId)
            {
                // Nothing to convert: no File Converter menu (same as the former extension).
                DestroyMenu(fileConverterMenu);
                this->commands.clear();
                return MAKE_HRESULT(SEVERITY_SUCCESS, FACILITY_NULL, 0);
            }

            AppendMenuW(fileConverterMenu, MF_SEPARATOR, 0, nullptr);
            AppendItem(fileConverterMenu, commandId, L"Configure presets...", nullptr, true, GetMenuBitmap(IconId::Settings));
            this->commands[commandId - firstCommandId] = Command { CommandType::Settings, std::wstring() };
            ++commandId;

            MENUITEMINFOW item = {};
            item.cbSize = sizeof(item);
            item.fMask = MIIM_STRING | MIIM_SUBMENU | MIIM_BITMAP | MIIM_ID;
            item.wID = 0;
            item.hSubMenu = fileConverterMenu;
            item.dwTypeData = const_cast<wchar_t*>(L"File Converter");
            item.hbmpItem = GetMenuBitmap(IconId::Application);
            InsertMenuItemW(menu, indexMenu, TRUE, &item);

            return MAKE_HRESULT(SEVERITY_SUCCESS, FACILITY_NULL, commandId - firstCommandId);
        }

        IFACEMETHODIMP InvokeCommand(CMINVOKECOMMANDINFO* invokeInfo) override
        {
            if (invokeInfo == nullptr)
            {
                return E_INVALIDARG;
            }

            // Only command offsets are supported (no verbs).
            if (HIWORD(invokeInfo->lpVerb) != 0)
            {
                return E_FAIL;
            }

            auto iterator = this->commands.find(LOWORD(invokeInfo->lpVerb));
            if (iterator == this->commands.end())
            {
                return E_FAIL;
            }

            if (iterator->second.type == CommandType::Settings)
            {
                LaunchSettings(invokeInfo->hwnd);
            }
            else
            {
                LaunchConversion(iterator->second.presetFullName, this->selectedPaths, invokeInfo->hwnd);
            }

            return S_OK;
        }

        IFACEMETHODIMP GetCommandString(UINT_PTR commandId, UINT type, UINT*, CHAR* name, UINT nameLength) override
        {
            auto iterator = this->commands.find(static_cast<UINT>(commandId));
            if (iterator == this->commands.end())
            {
                return E_INVALIDARG;
            }

            if (type == GCS_VERBW || type == GCS_HELPTEXTW)
            {
                std::wstring text = type == GCS_VERBW
                    ? (iterator->second.type == CommandType::Settings ? L"fileconverter.settings" : L"fileconverter.convert")
                    : (iterator->second.type == CommandType::Settings ? L"Configure the File Converter presets" : L"Convert with File Converter");
                wcsncpy_s(reinterpret_cast<wchar_t*>(name), nameLength, text.c_str(), _TRUNCATE);
                return S_OK;
            }

            return E_NOTIMPL;
        }

    private:
        ~ContextMenu()
        {
            ModuleRelease();
        }

        static void AppendItem(HMENU parent, UINT commandId, const std::wstring& text, HMENU subMenu, bool enabled, HBITMAP bitmap)
        {
            MENUITEMINFOW item = {};
            item.cbSize = sizeof(item);
            item.fMask = MIIM_STRING | MIIM_ID | MIIM_STATE;
            item.wID = commandId;
            item.fState = enabled ? MFS_ENABLED : MFS_DISABLED;
            item.dwTypeData = const_cast<wchar_t*>(text.c_str());

            if (subMenu != nullptr)
            {
                item.fMask |= MIIM_SUBMENU;
                item.hSubMenu = subMenu;
            }

            if (bitmap != nullptr)
            {
                item.fMask |= MIIM_BITMAP;
                item.hbmpItem = bitmap;
            }

            InsertMenuItemW(parent, GetMenuItemCount(parent), TRUE, &item);
        }

        LONG referenceCount = 1;
        std::vector<std::wstring> selectedPaths;
        std::map<UINT, Command> commands;
    };

    HRESULT CreateContextMenu(REFIID riid, void** object)
    {
        ContextMenu* instance = new (std::nothrow) ContextMenu();
        if (instance == nullptr)
        {
            return E_OUTOFMEMORY;
        }

        HRESULT result = instance->QueryInterface(riid, object);
        instance->Release();
        return result;
    }
}
