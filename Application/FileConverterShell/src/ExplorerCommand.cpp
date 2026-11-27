// <copyright file="ExplorerCommand.cpp" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>
//
// Windows 11 context menu (IExplorerCommand). Windows 11 only shows IExplorerCommand handlers declared by a package
// at the top level of the explorer context menu: see Package/AppxManifest.xml (sparse package registered by File Converter).

#include "Common.h"
#include "ContextMenu.h"

#include <shlwapi.h>

#include <algorithm>
#include <map>

namespace FileConverterShell
{
    namespace
    {
        // Base IExplorerCommand implementation.
        class CommandBase : public IExplorerCommand
        {
        public:
            CommandBase()
            {
                ModuleAddRef();
            }

            IFACEMETHODIMP QueryInterface(REFIID riid, void** object) override
            {
                if (object == nullptr)
                {
                    return E_POINTER;
                }

                if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IExplorerCommand))
                {
                    *object = static_cast<IExplorerCommand*>(this);
                    this->AddRef();
                    return S_OK;
                }

                *object = nullptr;
                return E_NOINTERFACE;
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

            IFACEMETHODIMP GetTitle(IShellItemArray*, LPWSTR* name) override
            {
                return SHStrDupW(this->title.c_str(), name);
            }

            IFACEMETHODIMP GetIcon(IShellItemArray*, LPWSTR* icon) override
            {
                if (this->iconLocation.empty())
                {
                    *icon = nullptr;
                    return E_NOTIMPL;
                }

                return SHStrDupW(this->iconLocation.c_str(), icon);
            }

            IFACEMETHODIMP GetToolTip(IShellItemArray*, LPWSTR* infoTip) override
            {
                *infoTip = nullptr;
                return E_NOTIMPL;
            }

            IFACEMETHODIMP GetCanonicalName(GUID* commandName) override
            {
                *commandName = GUID_NULL;
                return S_OK;
            }

            IFACEMETHODIMP GetState(IShellItemArray*, BOOL, EXPCMDSTATE* state) override
            {
                *state = ECS_ENABLED;
                return S_OK;
            }

            IFACEMETHODIMP Invoke(IShellItemArray*, IBindCtx*) override
            {
                return S_OK;
            }

            IFACEMETHODIMP GetFlags(EXPCMDFLAGS* flags) override
            {
                *flags = ECF_DEFAULT;
                return S_OK;
            }

            IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** enumerator) override
            {
                *enumerator = nullptr;
                return E_NOTIMPL;
            }

        protected:
            virtual ~CommandBase()
            {
                ModuleRelease();
            }

            std::wstring title;
            std::wstring iconLocation;

        private:
            LONG referenceCount = 1;
        };

        class CommandEnumerator final : public IEnumExplorerCommand
        {
        public:
            explicit CommandEnumerator(std::vector<IExplorerCommand*> commands) : commands(std::move(commands))
            {
                ModuleAddRef();
            }

            IFACEMETHODIMP QueryInterface(REFIID riid, void** object) override
            {
                if (object == nullptr)
                {
                    return E_POINTER;
                }

                if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IEnumExplorerCommand))
                {
                    *object = static_cast<IEnumExplorerCommand*>(this);
                    this->AddRef();
                    return S_OK;
                }

                *object = nullptr;
                return E_NOINTERFACE;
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

            IFACEMETHODIMP Next(ULONG count, IExplorerCommand** commandsOut, ULONG* fetched) override
            {
                ULONG index = 0;
                while (index < count && this->position < this->commands.size())
                {
                    commandsOut[index] = this->commands[this->position++];
                    commandsOut[index]->AddRef();
                    ++index;
                }

                if (fetched != nullptr)
                {
                    *fetched = index;
                }

                return index == count ? S_OK : S_FALSE;
            }

            IFACEMETHODIMP Skip(ULONG count) override
            {
                this->position = std::min(this->commands.size(), this->position + count);
                return this->position < this->commands.size() ? S_OK : S_FALSE;
            }

            IFACEMETHODIMP Reset() override
            {
                this->position = 0;
                return S_OK;
            }

            IFACEMETHODIMP Clone(IEnumExplorerCommand** enumerator) override
            {
                *enumerator = nullptr;
                return E_NOTIMPL;
            }

        private:
            ~CommandEnumerator()
            {
                for (IExplorerCommand* command : this->commands)
                {
                    command->Release();
                }

                ModuleRelease();
            }

            LONG referenceCount = 1;
            std::vector<IExplorerCommand*> commands;
            size_t position = 0;
        };

        // Tree of the menu entries: folders and presets.
        struct MenuNode
        {
            std::wstring folderName;          // Folder node when not empty.
            const Preset* preset = nullptr;   // Preset node otherwise.
            std::vector<std::shared_ptr<MenuNode>> children;
        };

        PresetState GetNodeState(const MenuNode& node, const std::vector<std::wstring>& extensions)
        {
            if (node.preset != nullptr)
            {
                return GetPresetState(*node.preset, extensions);
            }

            PresetState state = PresetState::Hidden;
            for (const std::shared_ptr<MenuNode>& child : node.children)
            {
                PresetState childState = GetNodeState(*child, extensions);
                if (childState != PresetState::Hidden)
                {
                    state = PresetState::Enabled;
                }
            }

            return state;
        }

        IEnumExplorerCommand* CreateEnumerator(const std::shared_ptr<const Settings>& settings, const std::vector<std::shared_ptr<MenuNode>>& nodes, bool addSettingsEntry);

        class PresetCommand final : public CommandBase
        {
        public:
            PresetCommand(std::shared_ptr<const Settings> settings, std::shared_ptr<MenuNode> node) : settings(std::move(settings)), node(std::move(node))
            {
                if (this->node->preset != nullptr)
                {
                    this->title = this->node->preset->name;
                    if (this->settings->displayPresetIcons)
                    {
                        this->iconLocation = GetIconLocation(IconId::Preset);
                    }
                }
                else
                {
                    this->title = this->node->folderName;
                    this->iconLocation = GetIconLocation(IconId::Folder);
                }
            }

            IFACEMETHODIMP GetState(IShellItemArray* items, BOOL, EXPCMDSTATE* state) override
            {
                std::vector<std::wstring> extensions = GetSelectedExtensions(GetPathsFromShellItemArray(items));
                switch (GetNodeState(*this->node, extensions))
                {
                    case PresetState::Enabled:
                        *state = ECS_ENABLED;
                        break;
                    case PresetState::Disabled:
                        *state = ECS_DISABLED;
                        break;
                    default:
                        *state = ECS_HIDDEN;
                        break;
                }

                return S_OK;
            }

            IFACEMETHODIMP GetFlags(EXPCMDFLAGS* flags) override
            {
                *flags = this->node->preset != nullptr ? ECF_DEFAULT : ECF_HASSUBCOMMANDS;
                return S_OK;
            }

            IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** enumerator) override
            {
                if (this->node->preset != nullptr)
                {
                    *enumerator = nullptr;
                    return E_NOTIMPL;
                }

                *enumerator = CreateEnumerator(this->settings, this->node->children, false);
                return *enumerator != nullptr ? S_OK : E_OUTOFMEMORY;
            }

            IFACEMETHODIMP Invoke(IShellItemArray* items, IBindCtx*) override
            {
                if (this->node->preset != nullptr)
                {
                    LaunchConversion(this->node->preset->fullName, GetPathsFromShellItemArray(items), nullptr);
                }

                return S_OK;
            }

        private:
            // Keeps the settings (and the presets the nodes point to) alive.
            std::shared_ptr<const Settings> settings;
            std::shared_ptr<MenuNode> node;
        };

        class SeparatorCommand final : public CommandBase
        {
        public:
            IFACEMETHODIMP GetFlags(EXPCMDFLAGS* flags) override
            {
                *flags = ECF_ISSEPARATOR;
                return S_OK;
            }
        };

        class SettingsCommand final : public CommandBase
        {
        public:
            SettingsCommand()
            {
                this->title = L"Configure presets...";
                this->iconLocation = GetIconLocation(IconId::Settings);
            }

            IFACEMETHODIMP Invoke(IShellItemArray*, IBindCtx*) override
            {
                LaunchSettings(nullptr);
                return S_OK;
            }
        };

        IEnumExplorerCommand* CreateEnumerator(const std::shared_ptr<const Settings>& settings, const std::vector<std::shared_ptr<MenuNode>>& nodes, bool addSettingsEntry)
        {
            std::vector<IExplorerCommand*> commands;
            for (const std::shared_ptr<MenuNode>& node : nodes)
            {
                IExplorerCommand* command = new (std::nothrow) PresetCommand(settings, node);
                if (command != nullptr)
                {
                    commands.push_back(command);
                }
            }

            if (addSettingsEntry)
            {
                IExplorerCommand* separator = new (std::nothrow) SeparatorCommand();
                IExplorerCommand* settingsCommand = new (std::nothrow) SettingsCommand();
                if (separator != nullptr)
                {
                    commands.push_back(separator);
                }

                if (settingsCommand != nullptr)
                {
                    commands.push_back(settingsCommand);
                }
            }

            return new (std::nothrow) CommandEnumerator(std::move(commands));
        }

        // "File Converter" entry of the Windows 11 context menu.
        class RootCommand final : public CommandBase
        {
        public:
            RootCommand()
            {
                this->title = L"File Converter";
                this->iconLocation = GetIconLocation(IconId::Application);
            }

            IFACEMETHODIMP GetState(IShellItemArray* items, BOOL, EXPCMDSTATE* state) override
            {
                std::shared_ptr<const Settings> settings = GetSettings();
                std::vector<std::wstring> extensions = GetSelectedExtensions(GetPathsFromShellItemArray(items));

                *state = ECS_HIDDEN;
                for (const Preset& preset : settings->presets)
                {
                    if (GetPresetState(preset, extensions) != PresetState::Hidden)
                    {
                        *state = ECS_ENABLED;
                        break;
                    }
                }

                return S_OK;
            }

            IFACEMETHODIMP GetFlags(EXPCMDFLAGS* flags) override
            {
                *flags = ECF_HASSUBCOMMANDS;
                return S_OK;
            }

            IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** enumerator) override
            {
                std::shared_ptr<const Settings> settings = GetSettings();

                // Build the folder tree ("Folder/Sub folder/Name"), keeping the order of the presets.
                std::vector<std::shared_ptr<MenuNode>> roots;
                std::map<std::wstring, std::shared_ptr<MenuNode>> folders;
                for (const Preset& preset : settings->presets)
                {
                    std::vector<std::shared_ptr<MenuNode>>* siblings = &roots;
                    std::wstring folderKey;
                    for (const std::wstring& folder : preset.folders)
                    {
                        folderKey += folder + L"/";
                        auto iterator = folders.find(folderKey);
                        if (iterator == folders.end())
                        {
                            std::shared_ptr<MenuNode> folderNode = std::make_shared<MenuNode>();
                            folderNode->folderName = folder;
                            siblings->push_back(folderNode);
                            iterator = folders.emplace(folderKey, folderNode).first;
                        }

                        siblings = &iterator->second->children;
                    }

                    std::shared_ptr<MenuNode> presetNode = std::make_shared<MenuNode>();
                    presetNode->preset = &preset;
                    siblings->push_back(presetNode);
                }

                *enumerator = CreateEnumerator(settings, roots, true);
                return *enumerator != nullptr ? S_OK : E_OUTOFMEMORY;
            }
        };
    }

    HRESULT CreateExplorerCommand(REFIID riid, void** object)
    {
        RootCommand* instance = new (std::nothrow) RootCommand();
        if (instance == nullptr)
        {
            return E_OUTOFMEMORY;
        }

        HRESULT result = instance->QueryInterface(riid, object);
        instance->Release();
        return result;
    }
}
