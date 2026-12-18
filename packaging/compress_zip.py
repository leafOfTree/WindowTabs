"""Recompress small resource archives as standard DEFLATE with zopfli==0.4.3."""

import io
from pathlib import Path
import sys
import zipfile

import zopfli.zlib


class Deflater:
    """Zopfli needs a complete entry before it can choose its blocks."""

    def __init__(self):
        self.data = bytearray()

    def compress(self, data):
        self.data.extend(data)
        return b""

    def flush(self):
        # ZIP stores raw DEFLATE without the zlib header and Adler-32 trailer.
        return zopfli.zlib.compress(bytes(self.data), numiterations=10)[2:-4]


def recompress(data):
    result = io.BytesIO()
    with zipfile.ZipFile(io.BytesIO(data)) as source:
        entries = {name: source.read(name) for name in source.namelist()}
        if len(entries) != len(source.infolist()):
            raise ValueError("Duplicate resource name")
    with zipfile.ZipFile(result, "w") as archive:
        for name, content in entries.items():
            info = zipfile.ZipInfo(name)
            info.create_system = 0
            info.compress_type = zipfile.ZIP_DEFLATED
            with archive.open(info, "w") as entry:
                # zipfile has no public compressor hook. Only change this entry,
                # leaving CRCs, sizes and the central directory to zipfile.
                if not hasattr(entry, "_compressor"):
                    raise RuntimeError("Unsupported Python zipfile writer")
                entry._compressor = Deflater()
                entry.write(content)
    with zipfile.ZipFile(result) as check:
        if check.namelist() != list(entries) or any(check.read(k) != v for k, v in entries.items()):
            raise ValueError("Resource contents changed during compression")
    return result.getvalue()


if __name__ == "__main__":
    Path(sys.argv[2]).write_bytes(recompress(Path(sys.argv[1]).read_bytes()))
