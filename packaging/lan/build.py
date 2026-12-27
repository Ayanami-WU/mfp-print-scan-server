"""Build on Windows, macOS or Linux with Python 3.11+, .NET SDK 8+ and NSIS 3.
Build inputs are fetched only when absent, then SHA-256 checked before use.
Only an allowlist of distributable code and app assets is staged.
"""
import argparse
import hashlib
import json
import os
import shutil
import subprocess
import sys
import tempfile
import urllib.request
import zipfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[1]
VERSION = (REPO / "VERSION").read_text().strip()
FILE = f"MFP-LAN-Ayanami-{VERSION}-win-x64-Setup.exe"
PYTHON = "python-3.13.17-embed-amd64.zip"
RUNTIME = "9e35319bffedab8b36ad44d8f377cb4f1733bcec257a0b6d04d94f01486ddb38"
REFS = "ffa0a5570a39f911399164d0581ffddef99b5e3dfbaa5f220e5ce22969bcf57c"
WHEELS = json.loads((HERE / "wheels.json").read_text())
REFERENCES = ("mscorlib", "System", "System.Core", "System.Drawing", "System.Windows.Forms",
              "System.Printing", "System.Web.Extensions", "WindowsBase", "ReachFramework", "Microsoft.CSharp")


def sha(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()


def fetch(p, url, digest):
    if not p.exists():
        p.parent.mkdir(parents=True, exist_ok=True)
        tmp = p.with_suffix(".partial")
        print("Fetching", p.name, flush=True)
        with urllib.request.urlopen(url, timeout=100) as response, tmp.open("wb") as stream:
            shutil.copyfileobj(response, stream)
        if sha(tmp) != digest:
            raise ValueError(f"SHA-256 mismatch: {p.name}")
        os.replace(tmp, p)
    if sha(p) != digest:
        raise ValueError(f"SHA-256 mismatch: {p.name}")
    return p


def get_wheel(cache, filename, digest):
    file = cache / "wheels" / filename
    url = None
    if not file.exists():
        project, version, _ = filename.split("-", 2)
        with urllib.request.urlopen(f"https://pypi.org/pypi/{project}/{version}/json", timeout=30) as stream:
            data = json.load(stream)
        url = next(u["url"] for u in data["urls"] if u["filename"] == filename and u["digests"]["sha256"] == digest)
        if not url.startswith("https://files.pythonhosted.org/"):
            raise ValueError("Unexpected download host")
    return fetch(file, url, digest)


def runtime(cache, stage):
    embedded = fetch(cache / PYTHON, "https://www.python.org/ftp/python/3.13.17/" + PYTHON, RUNTIME)
    exe = stage / "runtime"
    lib = exe / "Lib/site-packages"
    with zipfile.ZipFile(embedded) as z:
        z.extractall(exe)
    for name, digest in WHEELS.items():
        with zipfile.ZipFile(get_wheel(cache, name, digest)) as z:
            for item in z.infolist():
                rel = Path(item.filename)
                if rel.is_absolute() or ".." in rel.parts:
                    raise ValueError(item.filename)
                if item.is_dir() or rel.parts[0].endswith(".data"):
                    continue
                if name.startswith("pywin32-"):
                    # Retain win32print, WIA, system and COM support. No Pythonwin IDE,
                    # GUI demos, compiled help files, build libraries or post-install tasks.
                    if rel.parts[0].lower() in {"pythonwin", "isapi", "adodbapi", "pythonwin.exe"}:
                        continue
                    if rel.parts[:2] == ("win32comext", "mapi"):
                        continue
                    if any(s.lower() in ("demos", "demo", "test", "tests", "html", "libs", "include")
                           for s in rel.parts[:-1]):
                        continue
                    if rel.suffix.lower() in (".exe", ".chm", ".lib", ".pdb"):
                        continue
                z.extract(item, lib)
    # pywin32 native dependencies must be visible even if win32print is
    # imported before pythoncom. Keep only one DLL copy per process.
    for dll in ("pythoncom313.dll", "pywintypes313.dll"):
        shutil.move(lib / "pywin32_system32" / dll, exe / dll)
    (exe / "python313._pth").write_text(
        "python313.zip\n.\nLib/site-packages\nLib/site-packages/win32\n"
        "Lib/site-packages/win32/lib\n..\n", encoding="ascii")
    for rel in ("win32/win32print.pyd", "win32/win32gui.pyd", "win32/win32api.pyd",
                "win32/_win32sysloader.pyd", "win32/lib/pywintypes.py", "pythoncom.py",
                "win32com/client/__init__.py", "pypdfium2_raw/pdfium.dll"):
        if not (lib / rel).is_file():
            raise FileNotFoundError(rel)


def desktop(cache, stage, work):
    ref_zip = fetch(cache / "net472.zip",
        "https://api.nuget.org/v3-flatcontainer/microsoft.netframework.referenceassemblies.net472/1.0.3/"
        "microsoft.netframework.referenceassemblies.net472.1.0.3.nupkg", REFS)
    with zipfile.ZipFile(ref_zip) as z:
        refs = [z.extract(f"build/.NETFramework/v4.7.2/{ref}.dll", work) for ref in REFERENCES]
    line = subprocess.check_output(["dotnet", "--list-sdks"], text=True).strip().splitlines()[-1]
    version, directory = line.split(" [", 1)
    csc = Path(directory.rstrip("]")) / version / "Roslyn/bincore/csc.dll"
    subprocess.run(["dotnet", str(csc), "-nologo", "-noconfig", "-nostdlib", "-deterministic+",
                    "-optimize+", "-platform:x64", "-target:winexe", "-langversion:latest",
                    "-out:" + str(stage / "MfpSettings.exe"), "-win32manifest:settings.manifest",
                    "-win32icon:assets/mfp.ico", *["-r:" + s for s in refs],
                    "Controller.cs", "SettingsWindow.cs"], cwd=HERE, check=True)


def build():
    parser = argparse.ArgumentParser()
    parser.add_argument("--cache", type=Path, default=REPO / "lan-build")
    parser.add_argument("--out", type=Path, default=REPO / "dist")
    parser.add_argument("--makensis", default="makensis")
    args = parser.parse_args()
    cache, output = args.cache.resolve(), args.out.resolve()
    output.mkdir(parents=True, exist_ok=True)
    cache.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="lan-", dir=cache) as directory:
        work = Path(directory)
        stage = work / "payload"
        stage.mkdir()
        for file in ("LICENSE", "VERSION", "config.example.ini", "run.py", "README.zh-CN.md"):
            shutil.copy2(REPO / file, stage)
        for file in ("launch.py", "wheels.json", "NOTICE.txt"):
            shutil.copy2(HERE / file, stage)
        for file in (REPO / "app").rglob("*"):
            rel = file.relative_to(REPO)
            if file.is_file() and not file.is_symlink() and (
                    file.suffix == ".py" or
                    (rel.parts[1] == "templates" and file.suffix == ".html") or
                    (rel.parts[1] == "static" and file.suffix in {".js", ".css"}) or
                    (rel.parts[1] == "device_art" and file.name in {"printer.png", "scanner.png"})):
                (stage / rel).parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(file, stage / rel)
        runtime(cache, stage)
        desktop(cache, stage, work)
        paths = sorted(f for f in stage.rglob("*") if f.is_file())
        for f in paths:
            if len(str(f.relative_to(stage))) > 202:
                raise ValueError(f"Windows install path too long: {f.name}")
        manifest = "".join(f"{sha(f)}  {f.relative_to(stage).as_posix()}\n" for f in paths)
        (stage / "manifest.sha256").write_text(manifest, encoding="utf-8", newline="\n")
        # Delete only files we shipped. Never recursively remove a user data folder.
        def nsis_path(f):
            return str(f.relative_to(stage)).replace("/", "\\").replace("$", "$$")
        delete = [f'Delete "$INSTDIR\\{nsis_path(f)}"' for f in [*paths, stage / "manifest.sha256"]]
        dirs = sorted((p for p in stage.rglob("*") if p.is_dir()), key=lambda p: -len(p.parts))
        delete.extend(f'RMDir "$INSTDIR\\{nsis_path(p)}"' for p in dirs)
        (work / "cleanup.nsh").write_text("\n".join(delete) + "\n", encoding="utf-8-sig")
        opt = "/" if os.name == "nt" else "-"
        target = output / FILE
        subprocess.run([args.makensis, opt + "V3", opt + "DPAYLOAD=" + str(stage),
                        opt + "DRESULT=" + str(target), opt + "DRELEASE=" + VERSION, "setup.nsi"],
                       cwd=HERE, check=True)
        digest = sha(target)
        (output / (FILE + ".sha256")).write_text(f"{digest}  {FILE}\n", encoding="ascii", newline="\n")
        print("SHA-256", digest, target, flush=True)


if __name__ == "__main__":
    build()
