"""Public LAN device identities, separate from Windows queue names and WIA IDs.

The desktop editor stores self-contained, metadata-free PNGs. Clients can
fetch only the six generated PNGs, never a path, the profile or config.ini.
The profile is read exactly once at startup, atomically replaced by the editor.
"""
import base64
import hashlib
import io
import json
import logging
from pathlib import Path

from PIL import Image, ImageOps

from .config import ROOT, settings

log = logging.getLogger(__name__)
ART = Path(__file__).resolve().parent / "device_art"
SIZES = (48, 128, 512)
PROFILE = ROOT / "device-profile.json"


def _profile():
    try:
        if PROFILE.stat().st_size > 5 * 1024 * 1024:
            raise ValueError("profile too large")
        value = json.loads(PROFILE.read_text(encoding="utf-8-sig"))
        if not isinstance(value, dict):
            raise ValueError("profile must be a JSON object")
        return value
    except FileNotFoundError:
        return {}
    except (OSError, ValueError):
        log.warning("Could not load device profile. Using defaults.", exc_info=True)
        return {}


def _label(value):
    if not isinstance(value, str):
        return ""
    value = value.strip()
    # DNS-SD service instance labels must fit in 63 UTF-8 bytes. Dots in
    # instance names are split by some mDNS implementations (including ours).
    if not value.isprintable() or any(c in value for c in (".", "\\", "/")):
        return ""
    return value.encode("utf-8", "replace")[:63].decode("utf-8", "ignore").rstrip()


def _image(kind, encoded):
    if encoded:
        try:
            raw = base64.b64decode(encoded, validate=True)
            with Image.open(io.BytesIO(raw), formats=("PNG",)) as src:
                if max(src.size) > 2048:
                    raise ValueError("image too large")
                return src.convert("RGBA")
        except Exception:
            log.warning("Bad custom %s icon, using built-in artwork", kind)
    with Image.open(ART / (kind + ".png")) as src:
        return src.convert("RGBA")


class DeviceProfile:
    def __init__(self):
        data = _profile()
        self.printer_name = _label(data.get("printer_name"))
        self.scanner_name = _label(data.get("scanner_name"))
        self.color = data.get("color", "auto")
        # Ignore stale per-queue overrides after reconfiguring another printer.
        self.queue = data.get("queue") if isinstance(data.get("queue"), str) else ""
        self.queue = self.queue or settings.ipp_printer
        self.icons = {}
        self.paths = {}
        for kind in ("printer", "scanner"):
            source = _image(kind, data.get(kind + "_png"))
            for size in SIZES:
                buf = io.BytesIO()
                image = ImageOps.pad(source, (size, size), method=Image.Resampling.LANCZOS)
                image.save(buf, "PNG")
                blob = buf.getvalue()
                digest = hashlib.sha256(blob).hexdigest()[:16]
                path = f"/device-icons/{kind}-{size}-{digest}.png"
                self.icons[path] = blob
                self.paths[kind, size] = path

    def icon(self, kind, size=128):
        return self.paths[kind, size]

    def printer_icons(self, base_url):
        return [base_url.rstrip("/") + self.icon("printer", size) for size in SIZES]

    def color_override(self, name):
        if settings.ipp_printer and name.casefold() != settings.ipp_printer.casefold():
            return None
        if self.queue and name.casefold() == self.queue.casefold():
            return {"monochrome": False, "color": True}.get(str(self.color))
        return None


devices = DeviceProfile()
