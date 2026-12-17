#!/usr/bin/env python3
"""windev.py — local Windows build/test loop for UniversalTranslator (the
VoicePad Windows port). No GitHub CI required; everything runs on this host.

Pipeline (all on this Linux machine):
  1. dotnet test on Linux          (pure C# logic tests, src/Tests)
  2. dotnet publish -r win-x64     (self-contained single-file UniversalTranslator.exe)
  3. transfer host -> guest        (temporary HTTP server, guest pulls via slirp 10.0.2.2)
  4. control the Windows 11 VM     (QEMU Guest Agent for commands, HMP for screendumps,
                                    schtasks /it to launch GUI apps in the user session)

Subcommands:
  status                        VM / guest-agent / app overview
  qga '<powershell ...>'        run a command in the guest (SYSTEM privileges)
  screen [out.png]              capture the guest console to a PNG
  push <local-file> <guest-path>  transfer one file host -> guest
  deploy [--skip-tests] [--with-dll] [--no-start]
                                full loop: test -> publish -> push -> restart app -> screenshot
  app-kill / app-start          manage the app process in the user session

Guest conventions (see vm/README or the voicepad-live-dev skill):
  - VM lives at vm/windows-11 (Quickemu), config vm/windows-11.conf
  - QGA channel: vm/windows-11/windows-11-agent.sock   (SYSTEM, session 0)
  - HMP channel: vm/windows-11/windows-11-monitor.socket
  - Interactive user: dev (console session); GUI apps launched via schtasks /it
  - App install dir (default): C:\\Users\\dev\\Downloads\\UniversalTranslator-win-x64-0.2.0-full\\UniversalTranslator
    contains UniversalTranslator.exe, bergamot_translator.dll, models\\
  - bergamot_translator.dll is MSVC-built; NOT rebuilt by this loop (no MSVC in guest).
    Reuse the existing one; rebuild only when native/ changes (one-off MSVC setup needed).
"""
import argparse
import base64
import functools
import http.server
import json
import os
import socket
import subprocess
import sys
import tempfile
import threading
import time

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
VM_DIR = os.path.join(REPO, "vm")
VM_NAME = "windows-11"
QGA_SOCK = os.path.join(VM_DIR, VM_NAME, f"{VM_NAME}-agent.sock")
HMP_SOCK = os.path.join(VM_DIR, VM_NAME, f"{VM_NAME}-monitor.socket")
SLIRP_HOST = "10.0.2.2"          # host as seen from the guest
GUEST_USER = "dev"
DEFAULT_GUEST_DIR = r"C:\Users\dev\Downloads\UniversalTranslator-win-x64-0.2.0-full\UniversalTranslator"
APP_EXE = "UniversalTranslator.exe"
TASK_NAME = "UT-windev-launch"
SCRATCH = os.path.expanduser("~/.hermes/cache/scratch")


# ---------------------------------------------------------------- QGA client
class QGA:
    """QEMU Guest Agent client over the virtio-serial unix socket."""

    def __init__(self, path=QGA_SOCK, timeout=20):
        self.s = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
        self.s.settimeout(timeout)
        self.s.connect(path)
        # The channel is single-client; never leave it held after we exit.
        import atexit
        atexit.register(self.close)

    def close(self):
        try:
            self.s.close()
        except OSError:
            pass

    def call(self, cmd, args=None, timeout=30):
        msg = {"execute": cmd}
        if args:
            msg["arguments"] = args
        self.s.sendall(json.dumps(msg).encode() + b"\n")
        self.s.settimeout(timeout)
        buf = b""
        try:
            while True:
                c = self.s.recv(65536)
                if not c:
                    break
                buf += c
                for line in buf.decode(errors="replace").splitlines():
                    line = line.strip()
                    if line.startswith("{"):
                        try:
                            obj = json.loads(line)
                            if isinstance(obj, dict):
                                return obj
                        except json.JSONDecodeError:
                            pass
        except socket.timeout:
            pass
        try:
            result = json.loads(buf.decode())
            return result if isinstance(result, dict) else {"raw": str(result)[:500]}
        except (json.JSONDecodeError, UnicodeDecodeError):
            return {"raw": buf.decode(errors="replace")[:500]}

    @staticmethod
    def _decode(b64data):
        if not b64data:
            return ""
        raw = base64.b64decode(b64data)
        try:
            text = raw.decode("utf-16-le")
            # Windows agent output is sometimes null-prefixed ASCII; detect garbage
            if sum(1 for ch in text if ord(ch) > 0x2000) > len(text) * 0.3:
                return raw.replace(b"\x00", b"").decode("utf-8", errors="replace")
            return text
        except UnicodeDecodeError:
            return raw.decode("utf-8", errors="replace")

    def ps(self, script, polls=40, poll_interval=0.7):
        """Run a PowerShell command; return '[exit N]\\n<stdout>[STDERR: ...]'."""
        r = self.call("guest-exec", {
            "path": "powershell.exe",
            "arg": ["-NoProfile", "-Command", script],
            "capture-output": True,
        })
        pid = (r.get("return") or {}).get("pid")
        if pid is None:
            return f"EXEC_FAIL: {r}"
        deadline = time.time() + polls * poll_interval
        while time.time() < deadline:
            time.sleep(poll_interval)
            st = self.call("guest-exec-status", {"pid": pid})
            ret = st.get("return") or {}
            if ret.get("exited"):
                out = self._decode(ret.get("out-data", ""))
                err = self._decode(ret.get("err-data", ""))
                txt = f"[exit {ret.get('exitcode')}]\n{out.strip()}"
                if err.strip():
                    txt += f"\nSTDERR: {err.strip()[:400]}"
                return txt
        return "(timeout waiting for guest command to finish)"

    def ping(self, attempts=3):
        # The QGA virtio-serial channel is effectively single-client: a stray
        # holder (e.g. an abandoned debugger session) makes new connections
        # hang. Retry briefly before giving up.
        for i in range(attempts):
            try:
                if self.call("guest-ping", timeout=5).get("return") is not None:
                    return True
            except OSError:
                pass
            time.sleep(0.5)
        return False


# ---------------------------------------------------------------- HMP client
def hmp(cmd, wait=1.0):
    """Send one HMP command to the QEMU monitor; return its output."""
    s = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
    s.settimeout(5)
    s.connect(HMP_SOCK)
    time.sleep(0.3)
    try:
        s.recv(4096)  # drain banner
    except OSError:
        pass
    s.sendall((cmd + "\n").encode())
    time.sleep(wait)
    out = b""
    s.settimeout(1)
    try:
        while True:
            c = s.recv(16384)
            if not c:
                break
            out += c
    except socket.timeout:
        pass
    s.close()
    return out.decode(errors="replace")


def qemu_running():
    r = subprocess.run(["ps", "-eo", "pid,args"], capture_output=True, text=True)
    return any("qemu-system-x86_64" in ln and VM_NAME in ln for ln in r.stdout.splitlines())


# ---------------------------------------------------------------- file push
def push_file(local_path, guest_path, qga, timeout_s=600, grant_user=GUEST_USER):
    """Transfer host -> guest: temporary HTTP server, guest pulls via slirp."""
    local_path = os.path.abspath(local_path)
    if not os.path.exists(local_path):
        sys.exit(f"push: no such file: {local_path}")
    size = os.path.getsize(local_path)
    stage = tempfile.mkdtemp(prefix="windev-xfer-", dir=SCRATCH)
    link = os.path.join(stage, os.path.basename(local_path))
    os.link(local_path, link)  # hardlink: no copy of big files

    class QuietHandler(http.server.SimpleHTTPRequestHandler):
        def log_message(self, format, *args):  # noqa: A002 - silence request logs
            pass

        def handle_error(self, request, client_address):
            pass  # guest resets (failed download) are reported by the caller

    handler = functools.partial(QuietHandler, directory=stage)
    srv = http.server.ThreadingHTTPServer(("0.0.0.0", 0), handler)
    port = srv.server_address[1]
    threading.Thread(target=srv.serve_forever, daemon=True).start()
    print(f"  serving {os.path.basename(local_path)} ({size/1e6:.1f} MB) on host :{port}")

    # escape single quotes in guest path for PowerShell
    gp = guest_path.replace("'", "''")
    # Fixed temp path: SYSTEM can write C:\Windows\Temp; no PS variable
    # expansion needed (single-quoted literals do NOT expand $env:).
    tmp = "C:\\Windows\\Temp\\windev-" + os.path.basename(local_path)
    script = (
        f"$ErrorActionPreference='Stop'; "
        f"Invoke-WebRequest -Uri 'http://{SLIRP_HOST}:{port}/{os.path.basename(local_path)}' "
        f"-OutFile '{tmp}' -UseBasicParsing -TimeoutSec {timeout_s}; "
        f"$len=(Get-Item '{tmp}').Length; "
        f"New-Item -ItemType Directory -Force -Path (Split-Path '{gp}') | Out-Null; "
        f"Move-Item -Force '{tmp}' '{gp}'; "
        # Move-Item preserves the source DACL (C:\Windows\Temp: SYSTEM+Admins
        # only), so re-grant the interactive user access explicitly.
        f"icacls '{gp}' /grant '{grant_user}:(F)' | Out-Null; "
        f"\"downloaded bytes: $len\""
    )
    t0 = time.time()
    result = qga.ps(script, polls=max(30, timeout_s))
    srv.shutdown()
    dt = max(time.time() - t0, 0.001)
    print(f"  transfer result: {result.strip()}  ({size/1e6/dt:.1f} MB/s)")
    return "downloaded bytes" in result


# ---------------------------------------------------------------- app control
def app_kill(qga):
    return qga.ps("taskkill /F /IM UniversalTranslator.exe 2>&1; 'done'", polls=20)


# Runs inside the interactive session (via scheduled task): finds windows of
# the app process titled 'Universal Translator' and brings one to the front.
# Windows suppresses foreground for task-launched apps, so without this the
# window can open behind whatever had focus.
FG_SCRIPT = r"""
$ErrorActionPreference = 'SilentlyContinue'
Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Text;
public class WinFg {
  public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
  [DllImport("user32.dll")] public static extern int GetWindowTextLength(IntPtr hWnd);
  [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int max);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int cmd);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
}
"@
$procs = Get-Process UniversalTranslator -ErrorAction SilentlyContinue
$pids = @($procs | Select-Object -ExpandProperty Id)
$found = $null
[WinFg]::EnumWindows({
  param($h, $l)
  $pid2 = 0
  [WinFg]::GetWindowThreadProcessId($h, [ref]$pid2) | Out-Null
  if ($pids -notcontains $pid2) { return $true }
  $len = [WinFg]::GetWindowTextLength($h)
  if ($len -lt 1) { return $true }
  $sb = New-Object System.Text.StringBuilder ($len + 1)
  [WinFg]::GetWindowText($h, $sb, $sb.Capacity) | Out-Null
  if ($sb.ToString() -eq 'Universal Translator') {
    $script:found = $h
    return $false
  }
  return $true
}, [IntPtr]::Zero) | Out-Null
if ($found) {
  [WinFg]::ShowWindow($found, 9) | Out-Null
  [WinFg]::SetForegroundWindow($found) | Out-Null
  'foregrounded' | Set-Content 'C:\Windows\Temp\windev-fg.txt'
} else {
  'no-window-yet' | Set-Content 'C:\Windows\Temp\windev-fg.txt'
}
"""
FG_TASK = "UT-windev-fg"
FG_SCRIPT_PATH = r"C:\Windows\Temp\windev-fg.ps1"


def app_foreground(qga):
    """Bring the app window to the front (must run in the user session)."""
    stage = os.path.join(SCRATCH, "windev-fg-stage")
    os.makedirs(stage, exist_ok=True)
    with open(os.path.join(stage, "windev-fg.ps1"), "w", encoding="utf-8") as f:
        f.write(FG_SCRIPT)
    if not push_file(os.path.join(stage, "windev-fg.ps1"), FG_SCRIPT_PATH, qga):
        return "foreground: push failed"
    r = qga.ps(
        f"schtasks /create /tn '{FG_TASK}' /tr 'powershell.exe -NoProfile -ExecutionPolicy "
        f"Bypass -File {FG_SCRIPT_PATH}' /sc once /st 23:57 /ru {GUEST_USER} /it /f; "
        f"schtasks /run /tn '{FG_TASK}'", polls=25)
    time.sleep(3)
    result = qga.ps("Get-Content C:\\Windows\\Temp\\windev-fg.txt", polls=15)
    return f"{r.strip().splitlines()[-1] if r.strip() else ''}\n{result.strip()}"


def app_start(qga, guest_dir=DEFAULT_GUEST_DIR, wait=6):
    exe = guest_dir.rstrip("\\") + "\\" + APP_EXE
    create = (
        f"schtasks /create /tn '{TASK_NAME}' /tr '\"{exe}\"' "
        f"/sc once /st 23:59 /ru {GUEST_USER} /it /f; "
        f"schtasks /run /tn '{TASK_NAME}'"
    )
    r = qga.ps(create, polls=25)
    time.sleep(wait)
    check = qga.ps(
        "Get-Process UniversalTranslator -ErrorAction SilentlyContinue | "
        "Select-Object Id,StartTime,Path | Format-List", polls=15)
    fg = app_foreground(qga)
    return r + "\n" + check + "\nforeground: " + fg


def screendump(out_png):
    os.makedirs(SCRATCH, exist_ok=True)
    ppm = os.path.join(SCRATCH, f"windev-screen-{int(time.time())}.ppm")
    hmp(f"screendump {ppm}", wait=2.5)
    subprocess.run(["magick", ppm, out_png], check=True)
    os.unlink(ppm)
    return out_png


# ---------------------------------------------------------------- commands
def cmd_status(_args):
    q = QGA()
    agent = q.ping()
    print(f"qemu process running : {qemu_running()}")
    print(f"guest agent (QGA)    : {'OK' if agent else 'UNREACHABLE'}")
    if agent:
        print(q.ps("Get-Process UniversalTranslator -ErrorAction SilentlyContinue | "
                   "Select-Object Id,Path | Format-List", polls=12))
        print(q.ps("Get-PSDrive C | Select-Object @{n='FreeGB';e={[math]::Round($_.Free/1GB,1)}}"))


def cmd_qga(args):
    q = QGA()
    print(q.ps(" ".join(args.script)))


def cmd_screen(args):
    out = args.out or os.path.join(SCRATCH, "windev-screen.png")
    screendump(out)
    print(out)


def cmd_push(args):
    q = QGA()
    ok = push_file(args.local, args.guest, q)
    sys.exit(0 if ok else 1)


def cmd_app_kill(_args):
    print(QGA().ps("taskkill /F /IM UniversalTranslator.exe 2>&1; 'done'", polls=20))


def cmd_app_start(args):
    print(app_start(QGA(), guest_dir=args.guest_dir or DEFAULT_GUEST_DIR))


def cmd_deploy(args):
    q = QGA()
    guest_dir = args.guest_dir or DEFAULT_GUEST_DIR
    if not q.ping():
        sys.exit("deploy: guest agent unreachable — is the VM running?")

    # 1. tests on Linux
    if not args.skip_tests:
        print("== [1/4] dotnet test (Linux) ==")
        r = subprocess.run(
            ["dotnet", "test", os.path.join(REPO, "src/Tests/Tests.csproj"),
             "-c", "Release", "--nologo", "-v", "q"],
            cwd=REPO, capture_output=True, text=True, timeout=900)
        tail = "\n".join(r.stdout.splitlines()[-6:])
        print(tail)
        if r.returncode != 0:
            sys.exit("deploy: tests FAILED — fix before shipping to the VM")

    # 2. cross-compile windows exe
    print("== [2/4] dotnet publish win-x64 ==")
    outdir = os.path.join(REPO, "publish/win-x64")
    r = subprocess.run(
        ["dotnet", "publish", "src/UniversalTranslator/UniversalTranslator.csproj",
         "-c", "Release", "-r", "win-x64", "--self-contained", "true",
         "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true",
         "-p:EnableCompressionInSingleFile=true",
         "-p:DebugType=None", "-p:DebugSymbols=false", "-o", outdir],
        cwd=REPO, capture_output=True, text=True, timeout=900)
    if r.returncode != 0:
        print(r.stdout[-2000:], r.stderr[-2000:])
        sys.exit("deploy: publish FAILED")
    exe = os.path.join(outdir, APP_EXE)
    print(f"  built {exe} ({os.path.getsize(exe)/1e6:.1f} MB)")

    # 3. push (kill app first so the exe isn't locked)
    print("== [3/4] deploy to guest ==")
    print("  killing running app:", app_kill(q).strip().splitlines()[0])
    if not push_file(exe, guest_dir.rstrip("\\") + "\\" + APP_EXE, q):
        sys.exit("deploy: exe push failed")
    if args.with_dll:
        dll = os.path.join(outdir, "bergamot_translator.dll")
        if not os.path.exists(dll):
            dll_local = os.path.join(REPO, "publish/win-x64/bergamot_translator.dll")
            dll = dll_local if os.path.exists(dll_local) else None
        if dll:
            push_file(dll, guest_dir.rstrip("\\") + r"\bergamot_translator.dll", q)
        else:
            print("  --with-dll requested but no bergamot_translator.dll found; skipped")

    # 4. relaunch in the user session + screenshot
    if args.no_start:
        print("== [4/4] skipped app start (--no-start) ==")
        return
    print("== [4/4] relaunching app in user session ==")
    print(app_start(q, guest_dir=guest_dir))
    png = screendump(os.path.join(SCRATCH, "windev-after-deploy.png"))
    print(f"screenshot: {png}")


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = p.add_subparsers(dest="cmd", required=True)

    sub.add_parser("status")
    sp = sub.add_parser("qga", help="run PowerShell in the guest (SYSTEM)")
    sp.add_argument("script", nargs="+")
    sc = sub.add_parser("screen")
    sc.add_argument("out", nargs="?", default=None)
    spush = sub.add_parser("push")
    spush.add_argument("local")
    spush.add_argument("guest")
    sdep = sub.add_parser("deploy")
    sdep.add_argument("--skip-tests", action="store_true")
    sdep.add_argument("--with-dll", action="store_true",
                      help="also push bergamot_translator.dll from publish/win-x64")
    sdep.add_argument("--no-start", action="store_true")
    sdep.add_argument("--guest-dir", default=None)
    sub.add_parser("app-kill")
    sstart = sub.add_parser("app-start")
    sstart.add_argument("--guest-dir", default=None)

    args = p.parse_args()
    {"status": cmd_status, "qga": cmd_qga, "screen": cmd_screen, "push": cmd_push,
     "app-kill": cmd_app_kill, "app-start": cmd_app_start, "deploy": cmd_deploy}[args.cmd](args)


if __name__ == "__main__":
    main()
