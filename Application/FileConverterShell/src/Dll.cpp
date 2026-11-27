// <copyright file="Dll.cpp" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>
//
// COM entry points. The installer registers the classic handler itself (registry entries in Installer/Product.wxs);
// DllRegisterServer/DllUnregisterServer (regsvr32) are provided for development.

#include "Common.h"
#include "ContextMenu.h"

#include <new>

namespace FileConverterShell
{
    const CLSID CLSID_ContextMenu = { 0x9181d648, 0x9757, 0x4d60, { 0x8a, 0xf5, 0x4a, 0x01, 0x5b, 0x36, 0x4e, 0xcc } };
    const CLSID CLSID_ExplorerCommand = { 0x4c48bc89, 0x955f, 0x4bff, { 0xbe, 0x45, 0x98, 0x92, 0xc6, 0x5f, 0x6f, 0x1f } };

    namespace
    {
        HINSTANCE moduleInstance = nullptr;
        LONG moduleReferenceCount = 0;

        const wchar_t* const ContextMenuClsidString = L"{9181D648-9757-4D60-8AF5-4A015B364ECC}";
        const wchar_t* const HandlerName = L"FileConverter";

        typedef HRESULT (*CreateFunction)(REFIID riid, void** object);

        class ClassFactory final : public IClassFactory
        {
        public:
            explicit ClassFactory(CreateFunction create) : create(create)
            {
                ModuleAddRef();
            }

            IFACEMETHODIMP QueryInterface(REFIID riid, void** object) override
            {
                if (object == nullptr)
                {
                    return E_POINTER;
                }

                if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IClassFactory))
                {
                    *object = static_cast<IClassFactory*>(this);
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

            IFACEMETHODIMP CreateInstance(IUnknown* outer, REFIID riid, void** object) override
            {
                if (object == nullptr)
                {
                    return E_POINTER;
                }

                *object = nullptr;
                if (outer != nullptr)
                {
                    return CLASS_E_NOAGGREGATION;
                }

                return this->create(riid, object);
            }

            IFACEMETHODIMP LockServer(BOOL lock) override
            {
                if (lock)
                {
                    ModuleAddRef();
                }
                else
                {
                    ModuleRelease();
                }

                return S_OK;
            }

        private:
            ~ClassFactory()
            {
                ModuleRelease();
            }

            LONG referenceCount = 1;
            CreateFunction create;
        };

        LSTATUS SetStringValue(HKEY root, const std::wstring& subKey, const wchar_t* name, const std::wstring& value)
        {
            HKEY key = nullptr;
            LSTATUS status = RegCreateKeyExW(root, subKey.c_str(), 0, nullptr, REG_OPTION_NON_VOLATILE, KEY_SET_VALUE | KEY_WOW64_64KEY, nullptr, &key, nullptr);
            if (status != ERROR_SUCCESS)
            {
                return status;
            }

            status = RegSetValueExW(key, name, 0, REG_SZ, reinterpret_cast<const BYTE*>(value.c_str()), static_cast<DWORD>((value.size() + 1) * sizeof(wchar_t)));
            RegCloseKey(key);
            return status;
        }
    }

    void ModuleAddRef()
    {
        InterlockedIncrement(&moduleReferenceCount);
    }

    void ModuleRelease()
    {
        InterlockedDecrement(&moduleReferenceCount);
    }

    HINSTANCE ModuleInstance()
    {
        return moduleInstance;
    }

    LONG ModuleReferenceCount()
    {
        return moduleReferenceCount;
    }

    HRESULT RegisterClassicHandler(bool registerHandler)
    {
        const std::wstring clsidKey = std::wstring(L"Software\\Classes\\CLSID\\") + ContextMenuClsidString;
        const std::wstring handlerKey = std::wstring(L"Software\\Classes\\*\\shellex\\ContextMenuHandlers\\") + HandlerName;
        const wchar_t* approvedKey = L"Software\\Microsoft\\Windows\\CurrentVersion\\Shell Extensions\\Approved";

        if (!registerHandler)
        {
            RegDeleteTreeW(HKEY_LOCAL_MACHINE, handlerKey.c_str());
            RegDeleteTreeW(HKEY_LOCAL_MACHINE, clsidKey.c_str());
            RegDeleteKeyValueW(HKEY_LOCAL_MACHINE, approvedKey, ContextMenuClsidString);
            return S_OK;
        }

        wchar_t modulePath[MAX_PATH * 2] = {};
        GetModuleFileNameW(moduleInstance, modulePath, ARRAYSIZE(modulePath));

        LSTATUS status = SetStringValue(HKEY_LOCAL_MACHINE, clsidKey, nullptr, L"File Converter context menu");
        if (status == ERROR_SUCCESS)
        {
            status = SetStringValue(HKEY_LOCAL_MACHINE, clsidKey + L"\\InprocServer32", nullptr, modulePath);
        }

        if (status == ERROR_SUCCESS)
        {
            status = SetStringValue(HKEY_LOCAL_MACHINE, clsidKey + L"\\InprocServer32", L"ThreadingModel", L"Apartment");
        }

        if (status == ERROR_SUCCESS)
        {
            status = SetStringValue(HKEY_LOCAL_MACHINE, handlerKey, nullptr, ContextMenuClsidString);
        }

        if (status == ERROR_SUCCESS)
        {
            status = SetStringValue(HKEY_LOCAL_MACHINE, approvedKey, ContextMenuClsidString, L"File Converter context menu");
        }

        if (status == ERROR_SUCCESS)
        {
            SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, nullptr, nullptr);
        }

        return HRESULT_FROM_WIN32(status);
    }
}

using namespace FileConverterShell;

BOOL APIENTRY DllMain(HINSTANCE instance, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        moduleInstance = instance;
        DisableThreadLibraryCalls(instance);
    }
    else if (reason == DLL_PROCESS_DETACH)
    {
        ReleaseMenuBitmaps();
    }

    return TRUE;
}

STDAPI DllGetClassObject(REFCLSID clsid, REFIID riid, LPVOID* object)
{
    if (object == nullptr)
    {
        return E_POINTER;
    }

    *object = nullptr;

    CreateFunction create = nullptr;
    if (IsEqualCLSID(clsid, CLSID_ContextMenu))
    {
        create = &CreateContextMenu;
    }
    else if (IsEqualCLSID(clsid, CLSID_ExplorerCommand))
    {
        create = &CreateExplorerCommand;
    }
    else
    {
        return CLASS_E_CLASSNOTAVAILABLE;
    }

    ClassFactory* factory = new (std::nothrow) ClassFactory(create);
    if (factory == nullptr)
    {
        return E_OUTOFMEMORY;
    }

    HRESULT result = factory->QueryInterface(riid, object);
    factory->Release();
    return result;
}

STDAPI DllCanUnloadNow()
{
    return ModuleReferenceCount() == 0 ? S_OK : S_FALSE;
}

STDAPI DllRegisterServer()
{
    return RegisterClassicHandler(true);
}

STDAPI DllUnregisterServer()
{
    return RegisterClassicHandler(false);
}
