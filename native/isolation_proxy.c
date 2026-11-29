/* SOURCE-ONLY PROTOTYPE. Not a sandbox. Execution disabled until reviewed/tests pass.
 * Only intended for a real workspace test copy. See README.md before building. */
#define WIN32_LEAN_AND_MEAN
#define COBJMACROS
#include <windows.h>
#include <shlobj.h>
#include <knownfolders.h>
#include <stdint.h>
#include <string.h>
#include <wchar.h>

#ifndef COOP_ISOLATION_ALLOW_EXECUTION
#define COOP_ISOLATION_ALLOW_EXECUTION 0
#endif

static HMODULE self_module;
static WCHAR base_dir[MAX_PATH], profile[MAX_PATH];
static FARPROC (WINAPI *real_getproc)(HMODULE, LPCSTR);
static HMODULE (WINAPI *real_loadex)(LPCWSTR, HANDLE, DWORD);
static HMODULE (WINAPI *real_load)(LPCWSTR);
static HRESULT (WINAPI *real_folder)(HWND, int, HANDLE, DWORD, LPWSTR);
static HRESULT (WINAPI *real_known)(REFKNOWNFOLDERID, DWORD, HANDLE, PWSTR *);
static BOOL patch_module(HMODULE module);

static void fatal(void) { OutputDebugStringW(L"Coop isolation prototype failed closed.\n"); ExitProcess(86); }
static BOOL join(WCHAR *out, LPCWSTR root, LPCWSTR suffix) {
    size_t a = wcslen(root), b = wcslen(suffix);
    if (a + b + 1 >= MAX_PATH) return FALSE;
    memcpy(out, root, a * sizeof(WCHAR)); memcpy(out + a, suffix, (b + 1) * sizeof(WCHAR)); return TRUE;
}
static HRESULT mapped_path(LPCWSTR suffix, LPWSTR out) {
    if (!out || !join(out, profile, suffix)) return E_INVALIDARG;
    return S_OK;
}
static HRESULT WINAPI hook_folder(HWND wnd, int folder, HANDLE token, DWORD flags, LPWSTR out) {
    switch (folder & 0xff) {
    case CSIDL_PROFILE: return mapped_path(L"", out);
    case CSIDL_APPDATA: return mapped_path(L"\\AppData\\Roaming", out);
    case CSIDL_LOCAL_APPDATA: return mapped_path(L"\\AppData\\Local", out);
    case CSIDL_PERSONAL: return mapped_path(L"\\Documents", out);
    default: return real_folder ? real_folder(wnd, folder, token, flags, out) : E_FAIL;
    }
}
static HRESULT WINAPI hook_known(REFKNOWNFOLDERID id, DWORD flags, HANDLE token, PWSTR *out) {
    LPCWSTR suffix = NULL; WCHAR path[MAX_PATH];
    if (!out) return E_POINTER;
    *out = NULL;
    if (IsEqualGUID(id, &FOLDERID_Profile)) suffix = L"";
    else if (IsEqualGUID(id, &FOLDERID_RoamingAppData)) suffix = L"\\AppData\\Roaming";
    else if (IsEqualGUID(id, &FOLDERID_LocalAppData)) suffix = L"\\AppData\\Local";
    else if (IsEqualGUID(id, &FOLDERID_LocalAppDataLow)) suffix = L"\\AppData\\LocalLow";
    else if (IsEqualGUID(id, &FOLDERID_Documents)) suffix = L"\\Documents";
    if (!suffix) return real_known ? real_known(id, flags, token, out) : E_FAIL;
    if (FAILED(mapped_path(suffix, path))) return E_FAIL;
    *out = (PWSTR)CoTaskMemAlloc((wcslen(path) + 1) * sizeof(WCHAR));
    if (!*out) return E_OUTOFMEMORY;
    wcscpy(*out, path); return S_OK;
}
static LSTATUS WINAPI deny_set_w(HKEY key, LPCWSTR name, DWORD reserved, DWORD type, const BYTE *data, DWORD count) {
    (void)key; (void)name; (void)reserved; (void)type; (void)data; (void)count; return ERROR_ACCESS_DENIED;
}
static LSTATUS WINAPI deny_set_a(HKEY key, LPCSTR name, DWORD reserved, DWORD type, const BYTE *data, DWORD count) {
    (void)key; (void)name; (void)reserved; (void)type; (void)data; (void)count; return ERROR_ACCESS_DENIED;
}
static LSTATUS WINAPI deny_create(HKEY key, LPCWSTR sub, DWORD reserved, LPWSTR cls, DWORD options, REGSAM sam,
                                  const LPSECURITY_ATTRIBUTES security, PHKEY result, LPDWORD disposition) {
    (void)key; (void)sub; (void)reserved; (void)cls; (void)options; (void)sam; (void)security;
    if (result) *result = NULL; if (disposition) *disposition = 0; return ERROR_ACCESS_DENIED;
}
static LSTATUS WINAPI deny_create_simple(HKEY key, LPCWSTR sub, PHKEY result) {
    (void)key; (void)sub; if (result) *result = NULL; return ERROR_ACCESS_DENIED;
}
static HMODULE WINAPI hook_loadex(LPCWSTR name, HANDLE file, DWORD flags) {
    HMODULE module = real_loadex(name, file, flags);
    /* Datafile/image-resource handles are tagged and have no executable IAT. */
    if (module && !(flags & (LOAD_LIBRARY_AS_DATAFILE | LOAD_LIBRARY_AS_IMAGE_RESOURCE | LOAD_LIBRARY_AS_DATAFILE_EXCLUSIVE))) {
        if (!patch_module(module)) fatal();
    }
    return module;
}
static HMODULE WINAPI hook_load(LPCWSTR name) {
    HMODULE module = real_load(name);
    if (module && !patch_module(module)) fatal();
    return module;
}
static FARPROC WINAPI hook_getproc(HMODULE module, LPCSTR name);
static FARPROC replacement(LPCSTR name) {
#define MAP(n, f) if (!strcmp(name, n)) return (FARPROC)(f)
    MAP("SHGetFolderPathW", hook_folder); MAP("SHGetKnownFolderPath", hook_known);
    MAP("RegSetValueExW", deny_set_w); MAP("RegSetValueExA", deny_set_a);
    MAP("RegCreateKeyExW", deny_create); MAP("RegCreateKeyW", deny_create_simple);
    MAP("LoadLibraryExW", hook_loadex); MAP("LoadLibraryW", hook_load);
    MAP("GetProcAddress", hook_getproc);
#undef MAP
    return NULL;
}
static FARPROC WINAPI hook_getproc(HMODULE module, LPCSTR name) {
    FARPROC actual = real_getproc(module, name);
    if (actual && (uintptr_t)name > 0xffff) {
        FARPROC hook = replacement(name); if (hook) return hook;
    }
    return actual;
}
static BOOL within(DWORD rva, SIZE_T bytes, DWORD size) { return rva < size && bytes <= size - rva; }
static BOOL patch_module(HMODULE module) {
    BYTE *base = (BYTE *)module; IMAGE_DOS_HEADER *dos = (IMAGE_DOS_HEADER *)base;
    IMAGE_NT_HEADERS64 *nt; IMAGE_IMPORT_DESCRIPTOR *desc; DWORD size, pos, import_size;
    if (module == self_module) return TRUE;
    if (dos->e_magic != IMAGE_DOS_SIGNATURE || dos->e_lfanew <= 0 || dos->e_lfanew > 0x100000) return FALSE;
    nt = (IMAGE_NT_HEADERS64 *)(base + dos->e_lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE || nt->OptionalHeader.Magic != IMAGE_NT_OPTIONAL_HDR64_MAGIC) return FALSE;
    size = nt->OptionalHeader.SizeOfImage;
    pos = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT].VirtualAddress;
    import_size = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT].Size;
    if (!pos) return TRUE;
    if (!within(pos, import_size, size)) return FALSE;
    desc = (IMAGE_IMPORT_DESCRIPTOR *)(base + pos);
    for (SIZE_T d = 0; (d + 1) * sizeof(*desc) <= import_size; ++d) {
        if (!desc[d].Name) return TRUE;
        DWORD lookup = desc[d].OriginalFirstThunk, target = desc[d].FirstThunk;
        if (!lookup || !target) return FALSE; /* No unsafe guess for bound imports. */
        for (SIZE_T i = 0;; ++i) {
            SIZE_T step = i * sizeof(IMAGE_THUNK_DATA64);
            if (step > MAXDWORD || !within(lookup, step + sizeof(IMAGE_THUNK_DATA64), size) ||
                !within(target, step + sizeof(IMAGE_THUNK_DATA64), size)) return FALSE;
            IMAGE_THUNK_DATA64 *names = (IMAGE_THUNK_DATA64 *)(base + lookup + step);
            IMAGE_THUNK_DATA64 *slot = (IMAGE_THUNK_DATA64 *)(base + target + step);
            ULONGLONG name_rva = names->u1.AddressOfData;
            if (!name_rva) break;
            if (IMAGE_SNAP_BY_ORDINAL64(name_rva)) continue;
            if (name_rva > MAXDWORD || !within((DWORD)name_rva, sizeof(WORD) + 1, size)) return FALSE;
            LPCSTR name = (LPCSTR)(base + name_rva + sizeof(WORD));
            if (!memchr(name, 0, size - (DWORD)name_rva - sizeof(WORD))) return FALSE;
            FARPROC hook = replacement(name);
            if (hook) {
                DWORD old, ignored;
                if (!VirtualProtect(&slot->u1.Function, sizeof(slot->u1.Function), PAGE_READWRITE, &old)) return FALSE;
                InterlockedExchangePointer((PVOID volatile *)&slot->u1.Function, (PVOID)hook);
                if (!VirtualProtect(&slot->u1.Function, sizeof(slot->u1.Function), old, &ignored)) return FALSE;
            }
        }
    }
    return FALSE;
}
static BOOL configure(void) {
    WCHAR path[MAX_PATH]; CHAR marker[128]; DWORD count; HANDLE file;
    const CHAR expected[] = "COOP_ISOLATION_REVIEWED_V1\r\nprofile=coop-profile\r\n";
    DWORD length = GetModuleFileNameW(self_module, base_dir, MAX_PATH);
    if (!length || length >= MAX_PATH) return FALSE;
    WCHAR *slash = wcsrchr(base_dir, L'\\'); if (!slash) return FALSE; *slash = 0;
    if (!join(path, base_dir, L"\\coop-isolation.allow")) return FALSE;
    file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
    if (file == INVALID_HANDLE_VALUE) return FALSE;
    BOOL read_ok = ReadFile(file, marker, sizeof(marker), &count, NULL); CloseHandle(file);
    if (!read_ok || count != sizeof(expected) - 1 || memcmp(marker, expected, count)) return FALSE;
    if (!join(profile, base_dir, L"\\coop-profile")) return FALSE;
    /* Refuse reparse-point redirects at all existing directories below the test root. */
    const WCHAR *dirs[] = {L"", L"\\AppData", L"\\AppData\\Roaming", L"\\AppData\\Local", L"\\AppData\\LocalLow", L"\\Documents"};
    for (SIZE_T i = 0; i < sizeof(dirs) / sizeof(dirs[0]); ++i) {
        if (!join(path, profile, dirs[i])) return FALSE;
        if (!CreateDirectoryW(path, NULL) && GetLastError() != ERROR_ALREADY_EXISTS) return FALSE;
        DWORD attr = GetFileAttributesW(path);
        if (attr == INVALID_FILE_ATTRIBUTES || !(attr & FILE_ATTRIBUTE_DIRECTORY) || (attr & FILE_ATTRIBUTE_REPARSE_POINT)) return FALSE;
    }
    return TRUE;
}
__declspec(dllexport) int WINAPI UnityMain(HINSTANCE instance, HINSTANCE previous, LPWSTR args, int show) {
    typedef int (WINAPI *UnityEntry)(HINSTANCE, HINSTANCE, LPWSTR, int);
    WCHAR engine_path[MAX_PATH]; HMODULE kernel, shell, engine; UnityEntry entry;
    if (!COOP_ISOLATION_ALLOW_EXECUTION || !configure()) return 86;
    if (!SetEnvironmentVariableW(L"HERO_COOP_ISOLATION_ROOT", profile)) return 86;
    kernel = GetModuleHandleW(L"kernel32.dll");
    real_getproc = GetProcAddress; real_loadex = LoadLibraryExW; real_load = LoadLibraryW;
    if (!kernel) return 86;
    shell = real_loadex(L"shell32.dll", NULL, LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!shell) return 86;
    real_folder = (void *)real_getproc(shell, "SHGetFolderPathW");
    real_known = (void *)real_getproc(shell, "SHGetKnownFolderPath");
    if (!real_folder || !real_known || !patch_module(GetModuleHandleW(NULL))) return 86;
    if (!join(engine_path, base_dir, L"\\UnityPlayer.original.dll")) return 86;
    /* Engine/dependency DllMain executes BEFORE we can patch its IAT. Known limitation. */
    engine = real_loadex(engine_path, NULL, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);
    if (!engine || !patch_module(engine)) return 86;
    entry = (UnityEntry)real_getproc(engine, "UnityMain");
    if (!entry) return 86;
    return entry(instance, previous, args, show);
}
BOOL WINAPI DllMain(HINSTANCE module, DWORD reason, LPVOID reserved) {
    (void)reserved;
    if (reason == DLL_PROCESS_ATTACH) { self_module = module; DisableThreadLibraryCalls(module); }
    return TRUE;
}
