// <copyright file="ContextMenu.h" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

#pragma once

#include <windows.h>

namespace FileConverterShell
{
    // Creates the classic context menu handler (IShellExtInit + IContextMenu).
    HRESULT CreateContextMenu(REFIID riid, void** object);

    // Creates the Windows 11 context menu handler (IExplorerCommand).
    HRESULT CreateExplorerCommand(REFIID riid, void** object);
}
