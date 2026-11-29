#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shlobj.h>
#include <knownfolders.h>
#include <wchar.h>

__declspec(dllexport) int WINAPI UnityMain(HINSTANCE instance, HINSTANCE previous, LPWSTR args, int show) {
    typedef HRESULT (WINAPI *KnownFolder)(REFKNOWNFOLDERID, DWORD, HANDLE, PWSTR *);
    WCHAR root[MAX_PATH], expected[MAX_PATH], path[MAX_PATH];
    DWORD length = GetEnvironmentVariableW(L"HERO_COOP_ISOLATION_ROOT", root, MAX_PATH);
    (void)instance; (void)previous; (void)args; (void)show;
    if (!length || length >= MAX_PATH || length + 18 >= MAX_PATH) return 10;
    wcscpy(expected, root);
    wcscat(expected, L"\\AppData\\Roaming");
    if (FAILED(SHGetFolderPathW(NULL, CSIDL_APPDATA, NULL, 0, path)) || wcscmp(path, expected)) return 11;
    wcscpy(expected, root);
    wcscat(expected, L"\\AppData\\LocalLow");
    PWSTR actual = NULL;
    if (FAILED(SHGetKnownFolderPath(&FOLDERID_LocalAppDataLow, 0, NULL, &actual))) return 12;
    BOOL matches = actual && wcscmp(actual, expected) == 0;
    CoTaskMemFree(actual);
    if (!matches) return 13;

    HMODULE shell = GetModuleHandleW(L"shell32.dll");
    KnownFolder dynamic = (KnownFolder)GetProcAddress(shell, "SHGetKnownFolderPath");
    actual = NULL;
    if (!dynamic || FAILED(dynamic(&FOLDERID_LocalAppDataLow, 0, NULL, &actual))) return 14;
    matches = actual && wcscmp(actual, expected) == 0;
    CoTaskMemFree(actual);
    if (!matches) return 15;

    DWORD value = 1;
    // An invalid handle prevents a real write if the hook regresses.
    if (RegSetValueExW(NULL, L"MockOnly", 0, REG_DWORD, (BYTE *)&value, sizeof(value)) != ERROR_ACCESS_DENIED) return 16;
    return 42;
}
