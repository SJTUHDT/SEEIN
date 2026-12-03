#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shellapi.h>
#include <cstdint>
#include <cstring>

// Passive observer of Shell_NotifyIcon's COPYDATA transport. This hook is scoped
// to Explorer's tray thread; it never changes messages, windows, or input.
#pragma data_seg(".seeTray")
HWND receiver = nullptr;
HWND trayWindow = nullptr;
#pragma data_seg()
#pragma comment(linker, "/SECTION:.seeTray,RWS")
static HINSTANCE module;
static HHOOK hook;
struct WireIcon {
    uint32_t size, window, uid, flags, callback, icon;
    wchar_t tip[128];
    uint32_t state, mask;
    wchar_t info[256];
    uint32_t version;
    wchar_t title[64];
    uint32_t infoFlags;
    GUID guid;
    uint32_t balloon;
};
struct WireMessage { uint32_t magic, operation; WireIcon data; };
struct Packet {
    uint32_t size, operation, window, uid, flags, callback, state, mask, version;
    GUID guid;
    uint64_t icon;
    wchar_t tip[128];
};
static_assert(sizeof(WireIcon)==956);
static_assert(sizeof(Packet)==320);
static LRESULT CALLBACK Observe(int code, WPARAM wp, LPARAM lp) {
    if(code>=0 && receiver && IsWindow(receiver)) {
        const auto* message=reinterpret_cast<const CWPSTRUCT*>(lp);
        if(message->hwnd==trayWindow && message->message==WM_COPYDATA) {
            const auto* copy=reinterpret_cast<const COPYDATASTRUCT*>(message->lParam);
            if(copy && copy->dwData==1 && copy->lpData && copy->cbData>=sizeof(WireMessage)) {
                const auto* wire=reinterpret_cast<const WireMessage*>(copy->lpData);
                if(wire->operation<=4 && wire->operation!=3) {
                    const auto& icon=wire->data;
                    Packet event{}; event.size=sizeof(event); event.operation=wire->operation;
                    event.window=icon.window; event.uid=icon.uid; event.flags=icon.flags;
                    event.callback=icon.callback; event.state=icon.state; event.mask=icon.mask;
                    event.version=icon.version; event.guid=icon.guid;
                    memcpy(event.tip,icon.tip,sizeof(event.tip));event.tip[127]=0;
                    HICON owned=(icon.flags&NIF_ICON)?CopyIcon(reinterpret_cast<HICON>(static_cast<uintptr_t>(icon.icon))):nullptr;
                    event.icon=reinterpret_cast<uint64_t>(owned);
                    COPYDATASTRUCT outgoing{0x53454554,sizeof(event),&event}; DWORD_PTR ignored;
                    SendMessageTimeoutW(receiver,WM_COPYDATA,reinterpret_cast<WPARAM>(message->hwnd),reinterpret_cast<LPARAM>(&outgoing),SMTO_ABORTIFHUNG|SMTO_BLOCK,25,&ignored);
                    if(owned)DestroyIcon(owned);
                }
            }
        }
    }
    return CallNextHookEx(nullptr,code,wp,lp);
}
extern "C" __declspec(dllexport) BOOL StartTrayObserver(HWND sink, HWND tray) {
    if(hook || !IsWindow(sink) || !IsWindow(tray))return FALSE;
    receiver=sink;trayWindow=tray;const DWORD thread=GetWindowThreadProcessId(tray,nullptr);
    hook=SetWindowsHookExW(WH_CALLWNDPROC,Observe,module,thread);
    if(!hook)receiver=nullptr;
    return hook!=nullptr;
}
extern "C" __declspec(dllexport) void StopTrayObserver() {
    receiver=nullptr;trayWindow=nullptr;if(hook)UnhookWindowsHookEx(hook);hook=nullptr;
}
BOOL WINAPI DllMain(HINSTANCE instance,DWORD reason,LPVOID) {
    if(reason==DLL_PROCESS_ATTACH){module=instance;DisableThreadLibraryCalls(instance);}return TRUE;
}
