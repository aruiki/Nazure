"""Reads a split zip archive (name.z01, name.z02, ..., name.zip) without joining the parts first.

    python tools/splitzip.py list <name.zip>
    python tools/splitzip.py extract <name.zip> <out folder> <path prefix> [<path prefix> ...]

Python's zipfile cannot read archives that span several files ("disks"), so this parses the
central directory itself, finds each file's disk and offset, and inflates it from there.
"""
import glob
import os
import struct
import sys
import zlib


class Parts:
    """The parts as one long file. Disk n starts at base[n]."""

    def __init__(self, last):
        stem = last[:-4]
        self.paths = sorted(glob.glob(stem + ".z[0-9][0-9]")) + [last]
        self.sizes = [os.path.getsize(p) for p in self.paths]
        self.base = [sum(self.sizes[:i]) for i in range(len(self.sizes))]
        self.files = [open(p, "rb") for p in self.paths]

    def read(self, pos, n):
        out = bytearray()
        while n > 0:
            d = max(i for i, b in enumerate(self.base) if b <= pos)
            f = self.files[d]
            f.seek(pos - self.base[d])
            chunk = f.read(min(n, self.sizes[d] - (pos - self.base[d])))
            if not chunk:
                raise EOFError(pos)
            out += chunk
            pos += len(chunk)
            n -= len(chunk)
        return bytes(out)


def entries(parts):
    last = len(parts.paths) - 1
    tail_size = min(parts.sizes[last], 70000)
    tail = parts.read(parts.base[last] + parts.sizes[last] - tail_size, tail_size)
    e = tail.rfind(b"PK\x05\x06")
    (_, disk, cd_disk, n_here, n_total, cd_size, cd_off, _) = struct.unpack("<IHHHHIIH", tail[e:e + 22])
    loc = tail.rfind(b"PK\x06\x07", 0, e)
    if loc >= 0:  # zip64
        _, z64_disk, z64_off, _ = struct.unpack("<IIQI", tail[loc:loc + 20])
        rec = parts.read(parts.base[z64_disk] + z64_off, 56)
        (_, _, _, _, disk, cd_disk, n_here, n_total, cd_size, cd_off) = struct.unpack("<IQHHIIQQQQ", rec)
    cd = parts.read(parts.base[cd_disk] + cd_off, cd_size)
    p = 0
    out = []
    while p < len(cd) and cd[p:p + 4] == b"PK\x01\x02":
        (_, _, _, flags, method, _, _, crc, csize, usize, nlen, xlen, clen, dstart, _, _, loff) = \
            struct.unpack("<IHHHHHHIIIHHHHHII", cd[p:p + 46])
        name = cd[p + 46:p + 46 + nlen].decode("utf-8", "replace")
        extra = cd[p + 46 + nlen:p + 46 + nlen + xlen]
        q = 0
        while q + 4 <= len(extra):
            tag, size = struct.unpack("<HH", extra[q:q + 4])
            if tag == 1:  # zip64 sizes, in this order when the 32-bit field is full
                vals = extra[q + 4:q + 4 + size]
                k = 0
                if usize == 0xFFFFFFFF: usize = struct.unpack("<Q", vals[k:k + 8])[0]; k += 8
                if csize == 0xFFFFFFFF: csize = struct.unpack("<Q", vals[k:k + 8])[0]; k += 8
                if loff == 0xFFFFFFFF: loff = struct.unpack("<Q", vals[k:k + 8])[0]; k += 8
                if dstart == 0xFFFF: dstart = struct.unpack("<I", vals[k:k + 4])[0]
            q += 4 + size
        out.append(dict(name=name, method=method, crc=crc, csize=csize, usize=usize, disk=dstart, off=loff))
        p += 46 + nlen + xlen + clen
    return out


def read_entry(parts, e):
    pos = parts.base[e["disk"]] + e["off"]
    h = parts.read(pos, 30)
    assert h[:4] == b"PK\x03\x04", e["name"]
    nlen, xlen = struct.unpack("<HH", h[26:30])
    data = parts.read(pos + 30 + nlen + xlen, e["csize"])
    if e["method"] == 0:
        raw = data
    elif e["method"] == 8:
        raw = zlib.decompress(data, -15)
    else:
        raise ValueError(f"method {e['method']} in {e['name']}")
    if zlib.crc32(raw) != e["crc"]:
        raise ValueError(f"crc mismatch in {e['name']}")
    return raw


def main():
    cmd, path = sys.argv[1], sys.argv[2]
    parts = Parts(path)
    es = entries(parts)
    if cmd == "list":
        for e in es:
            print(f"{e['usize']:>12} {e['name']}")
        print(len(es), "entries,", sum(e["usize"] for e in es), "bytes")
    elif cmd == "extract":
        out, prefixes = sys.argv[3], sys.argv[4:]
        n = 0
        for e in es:
            if e["name"].endswith("/") or not any(e["name"].startswith(pr) for pr in prefixes):
                continue
            dest = os.path.join(out, e["name"])
            os.makedirs(os.path.dirname(dest), exist_ok=True)
            with open(dest, "wb") as f:
                f.write(read_entry(parts, e))
            n += 1
        print(n, "files extracted")


if __name__ == "__main__":
    main()
