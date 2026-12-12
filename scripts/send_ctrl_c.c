// sing-box runs in a dedicated console. Forward Ctrl+C without interrupting the GUI.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdlib.h>
#include <limits.h>

int main(int argc, char **argv) {
    if (argc != 2) return 1;
    char *end;
    unsigned long pid = strtoul(argv[1], &end, 10);
    if (pid == 0 || pid == ULONG_MAX || *end != '\0' || argv[1][0] == '-') return 1;
    FreeConsole();
    if (!AttachConsole(pid)) return 2;
    if (!SetConsoleCtrlHandler(NULL, TRUE) || !GenerateConsoleCtrlEvent(CTRL_C_EVENT, 0)) {
        FreeConsole();
        return 3;
    }
    Sleep(200);
    FreeConsole();
    return 0;
}
