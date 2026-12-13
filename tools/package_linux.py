"""Build reproducible Linux packages with Python 3.9+, including on Windows."""
from __future__ import annotations

import hashlib
import io
from pathlib import Path, PurePosixPath
import tarfile
import zlib


ROOT = Path(__file__).resolve().parents[1]
NAME = "t3-code-models"
VERSION = "2.0.0"
PORTABLE = f"T3-Code-Models-{VERSION}-linux"


def source(path: str) -> bytes:
    # Git on Windows can check out shell scripts and Python sources with CRLF.
    return (ROOT / path).read_text(encoding="utf-8-sig").encode("utf-8")


def directories(files: dict) -> list[str]:
    return sorted({str(d) for name in files for d in PurePosixPath(name).parents})


def archive(files: dict[str, bytes | str], *, deb: bool = True) -> bytes:
    """Regular files are bytes, symbolic links are relative target strings."""
    data = io.BytesIO()
    with tarfile.open(fileobj=data, mode="w", format=tarfile.USTAR_FORMAT) as tar:
        for path in directories(files) + sorted(files):
            if not deb and path == ".":
                continue  # Portable archives should not alter the extraction directory.
            item = tarfile.TarInfo("./" + path if deb and path != "." else path)
            item.uname = item.gname = "root"
            item.uid = item.gid = item.mtime = 0
            content = files.get(path)
            if content is None:
                item.type, item.mode = tarfile.DIRTYPE, 0o755
            elif isinstance(content, str):
                item.type, item.mode, item.linkname = tarfile.SYMTYPE, 0o777, content
            else:
                item.mode = 0o755 if path.endswith("/" + NAME) else 0o644
                item.size = len(content)
            tar.addfile(item, io.BytesIO(content) if isinstance(content, bytes) else None)
    # RLE avoids different LZ match choices in zlib and zlib-ng. Emit a gzip
    # stream with no timestamp and the platform-neutral OS byte (RFC 1952).
    compressor = zlib.compressobj(9, zlib.DEFLATED, 16 + zlib.MAX_WBITS, 8, zlib.Z_RLE)
    compressed = compressor.compress(data.getvalue()) + compressor.flush()
    return compressed[:9] + b"\xff" + compressed[10:]


def ar_member(name: str, data: bytes) -> bytes:
    # Debian 2.0 uses fixed-width ASCII ar headers and even-byte alignment.
    header = f"{name:<16}{0:<12}{0:<6}{0:<6}{'100644':<8}{len(data):<10}\x60\n"
    if len(header) != 60:
        raise ValueError(f"Member too large for Debian ar header: {name}")
    return header.encode("ascii") + data + (b"\n" if len(data) % 2 else b"")


def debian(payload: dict[str, bytes | str]) -> bytes:
    installed_kib = len(directories(payload)) - 1
    hashes = []
    for path, data in sorted(payload.items()):
        if isinstance(data, str):
            installed_kib += 1
        else:
            installed_kib += (len(data) + 1023) // 1024
            digest = hashlib.md5(data, usedforsecurity=False).hexdigest()
            hashes.append(f"{digest}  {path}\n")
    control = f"""Package: {NAME}
Version: {VERSION}
Section: devel
Priority: optional
Architecture: all
Maintainer: T3 Code Models contributors <xxxxlllllffddfaf@users.noreply.github.com>
Installed-Size: {installed_kib}
Depends: python3 (>= 3.9), python3-tk, python3-websocket
Homepage: https://github.com/xxxxlllllffddfaf/t3-code-models
Description: desktop model catalog for T3 Code
 Browse and filter provider models, inspect reasoning levels, and save
 favorites. Live queries use a separate local T3 Code installation.
"""
    meta = archive({"control": control.encode(), "md5sums": "".join(hashes).encode()})
    return (b"!<arch>\n" + ar_member("debian-binary", b"2.0\n")
            + ar_member("control.tar.gz", meta) + ar_member("data.tar.gz", archive(payload)))


def main() -> None:
    program = {f: source("linux/" + f) for f in (NAME, "catalog.py", "ui.py")}
    readme = source("README.md")
    icon = source(f"linux/{NAME}.svg")
    package = debian({
        f"usr/bin/{NAME}": f"../share/{NAME}/{NAME}",
        **{f"usr/share/{NAME}/{f}": data for f, data in program.items()},
        f"usr/share/applications/{NAME}.desktop": source(f"linux/{NAME}.desktop"),
        f"usr/share/icons/hicolor/scalable/apps/{NAME}.svg": icon,
        f"usr/share/doc/{NAME}/README.md": readme,
    })
    portable = archive({
        **{f"{PORTABLE}/{f}": data for f, data in program.items()},
        f"{PORTABLE}/{NAME}.svg": icon,
        f"{PORTABLE}/README.md": readme,
    }, deb=False)
    out = ROOT / "build"
    out.mkdir(exist_ok=True)
    for filename, data in [(f"{NAME}_{VERSION}_all.deb", package),
                           (f"{PORTABLE}.tar.gz", portable)]:
        (out / filename).write_bytes(data)
        print(f"{hashlib.sha256(data).hexdigest()}  {filename}")


if __name__ == "__main__":
    main()
