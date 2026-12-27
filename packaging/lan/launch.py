"""Bootstrap only from the protected application tree; data stays in MFP_HOME."""
import json
import os
import runpy
import sys
from pathlib import Path

program = Path(__file__).resolve().parent
home = Path(sys.argv.pop(1)).resolve(strict=True)
config = home / "config.ini"
if not config.is_file():
    raise SystemExit("The server configuration is missing.")
os.environ["MFP_HOME"] = str(home)
os.environ["MFP_CONFIG"] = str(config)
os.environ.pop("MFP_RELOAD", None)
os.chdir(program)
if "--inspect" in sys.argv:
    # Do not load app.main or app.storage while another process owns the history.
    from app.config import settings
    import win32print
    import win32gui
    import win32com.client
    import pypdfium2.raw
    import zeroconf
    import fastapi
    import uvicorn
    from PIL import Image
    from app.devices import devices
    candidates = list(win32print.EnumPrinters(win32print.PRINTER_ENUM_LOCAL, None, 2))
    candidates = [p for p in candidates if not str(p["pPortName"]).startswith("TS")
                  and p["pDriverName"] not in {"Microsoft Print To PDF", "Microsoft IPP Class Driver",
                                             "Microsoft Shared Fax Driver", "Microsoft XPS Document Writer"}]
    names = [p["pPrinterName"] for p in candidates]
    queue = settings.ipp_printer or devices.queue
    if not queue:
        try:
            default = win32print.GetDefaultPrinter()
        except Exception:
            default = None
        queue = next((n for n in ("Deli M2020W", default, *names) if n in names), "")
    if queue and settings.ipp_port:
        handle = win32print.OpenPrinter(queue)
        try:
            target = win32print.GetPrinter(handle, 2)
            port = target["pPortName"] or ""
            if target["pDriverName"] == "Microsoft IPP Class Driver":
                raise ValueError("Refusing a driverless IPP queue as the USB target")
            if port.upper().startswith("TS") and port[2:].isdigit():
                raise ValueError("A redirected RDP printer is not a valid bridge target")
        finally:
            win32print.ClosePrinter(handle)
    print(json.dumps(dict(
        web=settings.port, ipp=settings.ipp_port,
        escl=settings.escl_port if settings.escl else 0, mdns=settings.mdns,
        tls=bool(settings.ssl_keyfile and settings.ssl_certfile),
        queue=queue, data=str(settings.data_dir)
    ), ensure_ascii=True))
else:
    os.environ["MFP_DESKTOP"] = "1"
    try:
        runpy.run_path(str(program / "run.py"), run_name="__main__")
    except BaseException:
        import traceback
        (home / "logs").mkdir(exist_ok=True)
        with (home / "logs" / "lan-startup.log").open("a", encoding="utf-8") as f:
            traceback.print_exc(file=f)
        raise
