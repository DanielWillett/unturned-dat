// UnturnedDatIconHandler.cpp : Implementation of CUnturnedDatIconHandler

#include "pch.h"
#include "UnturnedDatIconHandler.h"
#include <fstream>


// CUnturnedDatIconHandler

static int getDatFileType(LPCOLESTR pszFileName) {
    PWSTR fileName = PathFindFileNameW(pszFileName);
    if (*fileName == '\0') {
        return UDAT_FILE_TYPE_ASSET;
    }

    // check for all steam langs, and MasterBundle
    switch (*fileName) {
    case 'A':
        return StrCmpW(L"Arabic.dat", fileName) == 0 ? UDAT_FILE_TYPE_LOCALIZATION : UDAT_FILE_TYPE_ASSET;
    case 'B':
        return StrCmpW(L"Bulgarian.dat", fileName) == 0 || StrCmpW(L"Brazilian.dat", fileName) == 0 ? UDAT_FILE_TYPE_LOCALIZATION : UDAT_FILE_TYPE_ASSET;
    case 'C':
        return StrCmpW(L"Czech.dat", fileName) == 0 ? UDAT_FILE_TYPE_LOCALIZATION : UDAT_FILE_TYPE_ASSET;
    case 'S':
        return StrCmpW(L"Schinese.dat", fileName) == 0 || StrCmpW(L"Spanish.dat", fileName) == 0 || StrCmpW(L"Swedish.dat", fileName) == 0 ? UDAT_FILE_TYPE_LOCALIZATION : UDAT_FILE_TYPE_ASSET;
    case 'T':
        return StrCmpW(L"Tchinese.dat", fileName) == 0 || StrCmpW(L"Thai.dat", fileName) == 0 || StrCmpW(L"Turkish.dat", fileName) == 0 ? UDAT_FILE_TYPE_LOCALIZATION : UDAT_FILE_TYPE_ASSET;
    case 'D':
        return StrCmpW(L"Danish.dat", fileName) == 0 || StrCmpW(L"Dutch.dat", fileName) == 0 ? UDAT_FILE_TYPE_LOCALIZATION : UDAT_FILE_TYPE_ASSET;
    case 'E':
        return StrCmpW(L"English.dat", fileName) == 0 ? UDAT_FILE_TYPE_LOCALIZATION : UDAT_FILE_TYPE_ASSET;
    case 'F':
        return StrCmpW(L"Finnish.dat", fileName) == 0 || StrCmpW(L"French.dat", fileName) == 0 ? UDAT_FILE_TYPE_LOCALIZATION : UDAT_FILE_TYPE_ASSET;
    case 'G':
        return StrCmpW(L"German.dat", fileName) == 0 || StrCmpW(L"Greek.dat", fileName) == 0 ? UDAT_FILE_TYPE_LOCALIZATION : UDAT_FILE_TYPE_ASSET;
    case 'H':
        return StrCmpW(L"Hungarian.dat", fileName) == 0 ? UDAT_FILE_TYPE_LOCALIZATION : UDAT_FILE_TYPE_ASSET;
    case 'I':
        return StrCmpW(L"Indonesian.dat", fileName) == 0 || StrCmpW(L"Italian.dat", fileName) == 0 ? UDAT_FILE_TYPE_LOCALIZATION : UDAT_FILE_TYPE_ASSET;
    case 'J':
        return StrCmpW(L"Japanese.dat", fileName) == 0 ? UDAT_FILE_TYPE_LOCALIZATION : UDAT_FILE_TYPE_ASSET;
    case 'K':
        return StrCmpW(L"Koreana.dat", fileName) == 0 ? UDAT_FILE_TYPE_LOCALIZATION : UDAT_FILE_TYPE_ASSET;
    case 'M':
        if (StrCmpW(L"MasterBundle.dat", fileName) == 0) {
            return UDAT_FILE_TYPE_MASTERBUNDLE_DAT;
        }

        return StrCmpW(L"Malay.dat", fileName) == 0 ? UDAT_FILE_TYPE_LOCALIZATION : UDAT_FILE_TYPE_ASSET;
    case 'N':
        return StrCmpW(L"Norwegian.dat", fileName) == 0 ? UDAT_FILE_TYPE_LOCALIZATION : UDAT_FILE_TYPE_ASSET;
    case 'P':
        return StrCmpW(L"Polish.dat", fileName) == 0 || StrCmpW(L"Portuguese.dat", fileName) == 0 ? UDAT_FILE_TYPE_LOCALIZATION : UDAT_FILE_TYPE_ASSET;
    case 'R':
        return StrCmpW(L"Romanian.dat", fileName) == 0 || StrCmpW(L"Russian.dat", fileName) == 0 ? UDAT_FILE_TYPE_LOCALIZATION : UDAT_FILE_TYPE_ASSET;
    case 'L':
        return StrCmpW(L"Latam.dat", fileName) == 0 ? UDAT_FILE_TYPE_LOCALIZATION : UDAT_FILE_TYPE_ASSET;
    case 'U':
        return StrCmpW(L"Ukrainian.dat", fileName) == 0 ? UDAT_FILE_TYPE_LOCALIZATION : UDAT_FILE_TYPE_ASSET;
    case 'V':
        return StrCmpW(L"Vietnamese.dat", fileName) == 0 ? UDAT_FILE_TYPE_LOCALIZATION : UDAT_FILE_TYPE_ASSET;
    default:
        return UDAT_FILE_TYPE_ASSET;
    }
}

static BOOL isUnityAssetFile(LPCOLESTR pszFileName) {
    HANDLE fileHandle = CreateFileW(
        pszFileName,
        GENERIC_READ,
        FILE_SHARE_READ | FILE_SHARE_WRITE,
        NULL,
        OPEN_EXISTING,
        FILE_ATTRIBUTE_NORMAL | FILE_FLAG_SEQUENTIAL_SCAN,
        NULL
    );

    if (fileHandle == INVALID_HANDLE_VALUE) {
        return FALSE;
    }

    char buffer[4];
    ULONG cb;
    BOOL success = ReadFile(fileHandle, buffer, 4, &cb, NULL);
    CloseHandle(fileHandle);
    if (!success) {
        return FALSE;
    }

    // UTF-8 BOM
    int offset = cb >= 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF ? 3 : 0;
    cb -= offset;

    if (cb < 1) {
        return FALSE;
    }

    // Text-based asset files are prefixed with '%YAML 1.1'. Binary-based asset files seem to have a bunch of leading 0s.
    return buffer[offset] == '%' || buffer[offset] == '\0';
}

HRESULT __stdcall CUnturnedDatIconHandler::GetClassID(CLSID* pClassID)
{
    *pClassID = __uuidof(CUnturnedDatIconHandler);
    return S_OK;
}

HRESULT __stdcall CUnturnedDatIconHandler::IsDirty(void)
{
    return E_NOTIMPL;
}

HRESULT __stdcall CUnturnedDatIconHandler::Load(LPCOLESTR pszFileName, DWORD dwMode)
{
    PWSTR extDot = PathFindExtensionW(pszFileName);
    if (*extDot == '\0') {
        fileType = UDAT_FILE_TYPE_FALLBACK;
    }
    else switch (*(extDot + 1)) {

        case 'd': // dat
        case 'D': // dat
            fileType = getDatFileType(pszFileName);
            break;

        case 'a': // asset
        case 'A': // asset
            fileType = isUnityAssetFile(pszFileName) ? UDAT_FILE_TYPE_FALLBACK : UDAT_FILE_TYPE_ASSET;
            break;

        case 'u': // udat or udatproj
        case 'U': // udat or udatproj
            if (StrCmpIW(extDot + 1, L"udatproj") != 0) {
                fileType = UDAT_FILE_TYPE_ASSET;
            }
            else {
                PWSTR fileName = PathFindFileNameW(pszFileName);
                if (StrCmpIW(L"Orderfile.udatproj", fileName) == 0) {
                    fileType = UDAT_FILE_TYPE_ORDERFILE;
                }
                else {
                    fileType = UDAT_FILE_TYPE_PROJECT;
                }
            }
            break;

        case 't':
        case 'T':
        {
            PWSTR fileName = PathFindFileNameW(pszFileName);
            if (StrCmpIW(L"Config.txt", fileName) == 0) {
                fileType = UDAT_FILE_TYPE_SERVER_CONFIG;
            }
            else if (StrCmpIW(L"Config_EasyDifficulty.txt", fileName) == 0) {
                fileType = UDAT_FILE_TYPE_SERVER_CONFIG;
            }
            else if (StrCmpIW(L"Config_NormalDifficulty.txt", fileName) == 0) {
                fileType = UDAT_FILE_TYPE_SERVER_CONFIG;
            }
            else if (StrCmpIW(L"Config_HardDifficulty.txt", fileName) == 0) {
                fileType = UDAT_FILE_TYPE_SERVER_CONFIG;
            }
            else {
                fileType = UDAT_FILE_TYPE_FALLBACK;
            }
            break;
        }

        default:
            fileType = UDAT_FILE_TYPE_FALLBACK;
            break;
    }

    return S_OK;
}

HRESULT __stdcall CUnturnedDatIconHandler::Save(LPCOLESTR pszFileName, BOOL fRemember)
{
    return E_NOTIMPL;
}

HRESULT __stdcall CUnturnedDatIconHandler::SaveCompleted(LPCOLESTR pszFileName)
{
    return E_NOTIMPL;
}

HRESULT __stdcall CUnturnedDatIconHandler::GetCurFile(LPOLESTR* ppszFileName)
{
    return E_NOTIMPL;
}

HRESULT __stdcall CUnturnedDatIconHandler::GetIconLocation(UINT uFlags, PWSTR pszIconFile, UINT cchMax, int* piIndex, UINT* pwFlags)
{
    if (fileType == UDAT_FILE_TYPE_FALLBACK) {
        // unity .asset file
        return S_FALSE;
    }

    if (s_ModulePath[0] == 0) {
        ::GetModuleFileName(_pModule->GetModuleInstance(), s_ModulePath, _countof(s_ModulePath));
    }
    if (s_ModulePath[0] == 0)
        return S_FALSE;

    wcscpy_s(pszIconFile, min((UINT)wcslen(s_ModulePath) + 1, cchMax), s_ModulePath);

    switch (fileType) {
    case UDAT_FILE_TYPE_ASSET:
    case UDAT_FILE_TYPE_SERVER_CONFIG:
        *piIndex = UDAT_ICON_CURLY_BRACKETS;
        break;

    case UDAT_FILE_TYPE_LOCALIZATION:
        *piIndex = UDAT_ICON_LOCALIZATION;
        break;

    case UDAT_FILE_TYPE_PROJECT:
    case UDAT_FILE_TYPE_ORDERFILE:
        // since all files in this class will be the same icon
        *pwFlags = GIL_PERCLASS;
    case UDAT_FILE_TYPE_MASTERBUNDLE_DAT:
        *piIndex = UDAT_ICON_SQUARE_BRACKETS;
        break;

    default:
        *piIndex = UDAT_ICON_LOGO;
        break;
    }

    return S_OK;
}

HRESULT __stdcall CUnturnedDatIconHandler::Extract(PCWSTR pszFile, UINT nIconIndex, HICON* phiconLarge, HICON* phiconSmall, UINT nIconSize)
{
    return S_FALSE;
}
