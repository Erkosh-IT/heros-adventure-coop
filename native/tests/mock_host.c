#define WIN32_LEAN_AND_MEAN
#include <windows.h>

__declspec(dllimport) int WINAPI UnityMain(HINSTANCE, HINSTANCE, LPWSTR, int);

int main(void) {
    int result = UnityMain(NULL, NULL, NULL, 0);
    if (result == 86 && GetModuleHandleW(L"UnityPlayer.original.dll")) return 20;
    return result;
}
