"""Run a Windows GPU player on a dedicated desktop without switching to it."""
import argparse
import ctypes as c
from ctypes import wintypes as t
from pathlib import Path
import subprocess
import time
import uuid

user = c.WinDLL('user32', use_last_error=True)
kernel = c.WinDLL('kernel32', use_last_error=True)
user.CreateDesktopW.argtypes = (t.LPCWSTR,t.LPCWSTR,t.LPVOID,t.DWORD,t.DWORD,t.LPVOID)
user.CreateDesktopW.restype = t.HANDLE
user.CloseDesktop.argtypes = (t.HANDLE,)


class Startup(c.Structure):
    _fields_ = [('cb',t.DWORD),('reserved',t.LPWSTR),('desktop',t.LPWSTR),('title',t.LPWSTR)] + [
        (key,t.DWORD) for key in ('x','y','w','h','cols','rows','fill','flags')
    ] + [('show',t.WORD),('reserved2',t.WORD),('buf',t.LPVOID),
         ('stdin',t.HANDLE),('stdout',t.HANDLE),('stderr',t.HANDLE)]


class Process(c.Structure):
    _fields_ = [('process',t.HANDLE),('thread',t.HANDLE),('pid',t.DWORD),('tid',t.DWORD)]


kernel.CreateProcessW.argtypes = (t.LPCWSTR,t.LPWSTR,t.LPVOID,t.LPVOID,t.BOOL,t.DWORD,t.LPVOID,t.LPCWSTR,c.POINTER(Startup),c.POINTER(Process))
kernel.WaitForSingleObject.argtypes = (t.HANDLE,t.DWORD)
kernel.WaitForSingleObject.restype = t.DWORD
kernel.GetExitCodeProcess.argtypes = (t.HANDLE,c.POINTER(t.DWORD))
kernel.CloseHandle.argtypes = (t.HANDLE,)
kernel.TerminateProcess.argtypes = (t.HANDLE,t.UINT)

DesktopWindow = c.WINFUNCTYPE(t.BOOL, t.HWND, t.LPARAM)
user.EnumDesktopWindows.argtypes = (t.HANDLE, DesktopWindow, t.LPARAM)
user.GetWindowThreadProcessId.argtypes = (t.HWND, c.POINTER(t.DWORD))
user.GetClassNameW.argtypes = (t.HWND, t.LPWSTR, c.c_int)
user.GetClientRect.argtypes = (t.HWND, c.POINTER(t.RECT))
user.GetWindowRect.argtypes = (t.HWND, c.POINTER(t.RECT))
user.SetWindowPos.argtypes = (t.HWND, t.HWND, c.c_int, c.c_int, c.c_int, c.c_int, t.UINT)
SWP_NOMOVE = 0x0002
SWP_NOZORDER = 0x0004
SWP_NOACTIVATE = 0x0010
SWP_NOOWNERZORDER = 0x0200
SWP_ASYNCWINDOWPOS = 0x4000


def resize_owned_window(desktop, pid, size):
    hwnd = None

    @DesktopWindow
    def find(window, _):
        nonlocal hwnd
        owner = t.DWORD()
        user.GetWindowThreadProcessId(window, c.byref(owner))
        name = c.create_unicode_buffer(96)
        if owner.value == pid and user.GetClassNameW(window, name, len(name)) and name.value == "UnityWndClass":
            hwnd = window
            return False
        return True

    deadline = time.monotonic() + 8
    client, outer = t.RECT(), t.RECT()
    while time.monotonic() < deadline:
        if hwnd is None:
            user.EnumDesktopWindows(desktop, find, 0)
        if hwnd and user.GetClientRect(hwnd, c.byref(client)) and user.GetWindowRect(hwnd, c.byref(outer)):
            current = client.right - client.left, client.bottom - client.top
            if current == tuple(size):
                return current
            extra_w = outer.right - outer.left - current[0]
            extra_h = outer.bottom - outer.top - current[1]
            flags = SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_ASYNCWINDOWPOS
            user.SetWindowPos(hwnd, None, 0, 0, size[0] + extra_w, size[1] + extra_h, flags)
        time.sleep(.012)
    return None


def run(exe, args, timeout=420, window_size=None, window_observer=None):
    exe = Path(exe).resolve()
    name = 'PixelArtQA_' + uuid.uuid4().hex
    desktop = user.CreateDesktopW(name,None,None,0,0x01FF,None)
    if not desktop:
        raise c.WinError(c.get_last_error())
    try:
        si = Startup()
        si.cb = c.sizeof(Startup)
        si.desktop = 'WinSta0\\' + name
        pi = Process()
        cmd = c.create_unicode_buffer(subprocess.list2cmdline([str(exe),*map(str,args)]))
        if not kernel.CreateProcessW(str(exe),cmd,None,None,False,0,None,str(exe.parent),c.byref(si),c.byref(pi)):
            raise c.WinError(c.get_last_error())
        try:
            if window_size is not None:
                observed = resize_owned_window(desktop, pi.pid, window_size)
                if window_observer is not None:
                    window_observer(observed)
            if kernel.WaitForSingleObject(pi.process,int(timeout*1000)):
                kernel.TerminateProcess(pi.process,124)
                kernel.WaitForSingleObject(pi.process,5000)
                raise TimeoutError(exe)
            status = t.DWORD()
            if not kernel.GetExitCodeProcess(pi.process,c.byref(status)):
                raise c.WinError(c.get_last_error())
            return status.value
        finally:
            kernel.CloseHandle(pi.thread)
            kernel.CloseHandle(pi.process)
    finally:
        user.CloseDesktop(desktop)


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('exe')
    parser.add_argument('arguments',nargs=argparse.REMAINDER)
    opts = parser.parse_args()
    raise SystemExit(run(opts.exe,opts.arguments))
