# Build the Windows x64 Ayanami installer

Run from the root of this fork. Use Python 3.11 or newer for the build script, the .NET SDK (8 or later, including Roslyn), and NSIS 3 with Unicode, MUI2 and the Simplified Chinese language files. This release was cross-built using Python 3.13, .NET SDK 10.0.100 and NSIS 3.13 on macOS. Both icon PNGs and the multi-size Windows .ico are already in the repository.

```sh
python3 packaging/lan/build.py
```

On Windows, use a Python 3 launcher and point the build script to makensis.exe if the program is missing from PATH.

```powershell
py -3 packaging/lan/build.py --makensis "C:\Program Files (x86)\NSIS\makensis.exe"
```

The build uses a new staging directory and a per-file allowlist for app assets. Dependencies come from [CPython 3.13.17 for Windows](https://www.python.org/downloads/release/python-31317/), [Microsoft's .NET Framework reference assemblies](https://www.nuget.org/packages/Microsoft.NETFramework.ReferenceAssemblies.net472/1.0.3) and PyPI. SHA-256 digests are pinned in `build.py` and `wheels.json`. Nothing is installed into a system Python. Set `--cache DIRECTORY` to reuse the runtime archive, `net472.zip` and `wheels/` downloads. Set `--out DIRECTORY` to change the default `dist/` output path.

On macOS set NSISDIR and NSISCONFDIR to the NSIS share directory when using a relocatable Homebrew bottle. The Python executable and its native extensions are all Windows x64. The NSIS bootstrap uses a Unicode x86 stub and selects 64-bit Program Files and the 64-bit registry view. The UI targets the Windows desktop .NET Framework 4.7.2. Upstream PyInstaller and Inno Setup entry points are retained for reference. They do not include this fork's separate desktop setup program.

## Package structure

- `Controller.cs` and `SettingsWindow.cs` implement the elevated local settings tool. It invokes the Task Scheduler COM API. The service runs with the limited S4U principal and does not store a Windows password.
- `launch.py` resolves the existing data root independently of the program directory. Explicit Python module paths isolate this interpreter from globally installed Python packages.
- `setup.nsi` builds a single offline setup file with rollback hooks and an uninstaller restricted to the packaged file list. `manifest.sha256` inventories the deployed payload. The uninstaller and installer stub are generated separately.
- The station-specific queue, device names, user images, accounts, passwords, print jobs and scan data are excluded. Keep them out of release assets. Source archives should be created from the tagged Git tree.
- The bundled icons are an unofficial fan theme. To build with your own theme, replace both RGBA PNGs under `app/device_art/` and the multi-size `packaging/lan/assets/mfp.ico` resource. See [NOTICE.txt](NOTICE.txt).

## Deployment boundaries

The installer is unsigned. Cross-compilation and archive integrity checks cannot establish physical USB printing, WIA capture, Windows Task Scheduler operation, firewall reachability, or the icon selection policy of a specific macOS or Windows client. Document any device verification separately for the corresponding release.
