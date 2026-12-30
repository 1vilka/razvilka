"""Готовый .pkg: pack.py <папка с содержимым> <папка скриптов> <версия> <arm64|x86_64> <куда>"""
import gzip, hashlib, os, stat, struct, subprocess, sys, zlib
from xml.sax.saxutils import escape

root, scripts, version, arch, target = sys.argv[1:]


def entries(folder):
    """Имена обязаны начинаться с «./», как в Bom: иначе Mac прерывает установку. GNU cpio это «./» срезает, поэтому пишем сами."""
    names = ["."]
    for place, folders, files in os.walk(folder):
        names += ["./" + os.path.relpath(os.path.join(place, name), folder) for name in folders + files]
    return [(name, os.lstat(os.path.join(folder, name))) for name in sorted(names)]


def cpio(folder):
    out = b""
    for inode, (name, info) in enumerate(entries(folder), 1):
        is_file = stat.S_ISREG(info.st_mode)
        assert is_file or stat.S_ISDIR(info.st_mode), name
        data = open(os.path.join(folder, name), "rb").read() if is_file else b""
        path = name.encode() + b"\0"
        out += b"070707" + b"".join(b"%06o" % n for n in (0, inode, info.st_mode, info.st_uid, info.st_gid, 1 if is_file else 2, 0))
        out += b"%011o%06o%011o" % (int(info.st_mtime), len(path), len(data)) + path + data
    path = b"TRAILER!!!\0"
    return out + b"070707" + b"0" * 30 + b"000001" + b"0" * 17 + b"%06o" % len(path) + b"0" * 11 + path


subprocess.run(["mkbom", root, "/tmp/Bom"], check=True)


def read_bom(path):
    """Список файлов так, как его прочтёт Mac: путь → права, владелец, группа, размер, контрольная сумма. lsbom из bomutils падает."""
    bom = open(path, "rb").read()
    index, _, variables = struct.unpack(">III", bom[16:28])

    def block(number):
        address, length = struct.unpack(">II", bom[index + 4 + 8 * number:][:8])
        return bom[address:address + length]

    at, roots = variables + 4, {}
    for _ in range(struct.unpack(">I", bom[variables:variables + 4])[0]):
        number, length = struct.unpack(">IB", bom[at:at + 5])
        roots[bom[at + 5:at + 5 + length].decode()] = number
        at += 5 + length
    node = block(struct.unpack(">I", block(roots["Paths"])[8:12])[0])
    while not struct.unpack(">H", node[:2])[0]:
        node = block(struct.unpack(">I", node[12:16])[0])
    names, found = {0: ""}, {}
    while True:
        for i in range(struct.unpack(">H", node[2:4])[0]):
            info, file = (block(n) for n in struct.unpack(">II", node[12 + 8 * i:20 + 8 * i]))
            identity, details = struct.unpack(">II", info)
            parent, name = struct.unpack(">I", file[:4])[0], file[4:].rstrip(b"\0").decode()
            names[identity] = names[parent] + "/" + name if parent else name
            _, _, _, mode, user, group, _, size, _, checksum = struct.unpack(">BBHHIIIIBI", block(details)[:27])
            found[names[identity]] = (mode, user, group, size, checksum)
        following = struct.unpack(">I", node[4:8])[0]
        if not following:
            return found
        node = block(following)


def described(name, info):
    if stat.S_ISDIR(info.st_mode):
        return info.st_mode, info.st_uid, info.st_gid, 0, 0
    checksum = subprocess.run(["cksum", os.path.join(root, name)], capture_output=True, check=True).stdout.split()[0]
    return info.st_mode, info.st_uid, info.st_gid, info.st_size, int(checksum)


listed, packed = read_bom("/tmp/Bom"), {name: described(name, info) for name, info in entries(root)}
assert listed == packed, ("Bom и содержимое не совпали", [(n, listed.get(n), packed.get(n)) for n in listed.keys() | packed.keys() if listed.get(n) != packed.get(n)][:5])
print("Bom совпал с содержимым:", len(listed))
count = sum(1 + len(files) for _, _, files in os.walk(root))
size = sum(os.path.getsize(os.path.join(d, f)) for d, _, files in os.walk(root) for f in files) // 1024
info = f"""<?xml version="1.0" encoding="utf-8"?>
<pkg-info format-version="2" identifier="app.razvilka.vpn" version="{version}" install-location="/" auth="root" overwrite-permissions="true" relocatable="false">
    <payload numberOfFiles="{count}" installKBytes="{size}"/>
    <scripts><preinstall file="./preinstall"/><postinstall file="./postinstall"/></scripts>
</pkg-info>"""
distribution = f"""<?xml version="1.0" encoding="utf-8"?>
<installer-gui-script minSpecVersion="2">
    <title>Razvilka</title>
    <options customize="never" require-scripts="false" hostArchitectures="{arch}"/>
    <volume-check><allowed-os-versions><os-version min="12.0"/></allowed-os-versions></volume-check>
    <choices-outline><line choice="default"><line choice="app.razvilka.vpn"/></line></choices-outline>
    <choice id="default"/><choice id="app.razvilka.vpn" visible="false"><pkg-ref id="app.razvilka.vpn"/></choice>
    <pkg-ref id="app.razvilka.vpn" version="{version}" installKBytes="{size}" onConclusion="none">#razvilka.pkg</pkg-ref>
</installer-gui-script>"""

heap, number = b"\0" * 20, 0  # в начале — контрольная сумма оглавления


def entry(name, data, raw=False):
    """raw — без сжатия: Payload и Scripts Mac читает прямо из файла и ждёт там gzip, лишний слой для него — «bad file format»."""
    global heap, number
    number += 1
    packed = data if raw else zlib.compress(data)
    style = "application/octet-stream" if raw else "application/x-gzip"
    offset = len(heap)
    heap += packed
    return f"""<file id="{number}"><name>{escape(name)}</name><type>file</type><mode>0644</mode><uid>0</uid><gid>0</gid><data>
<length>{len(packed)}</length><offset>{offset}</offset><size>{len(data)}</size><encoding style="{style}"/>
<extracted-checksum style="sha1">{hashlib.sha1(data).hexdigest()}</extracted-checksum>
<archived-checksum style="sha1">{hashlib.sha1(packed).hexdigest()}</archived-checksum></data></file>"""


files = entry("Distribution", distribution.encode())
inner = "".join([entry("Bom", open("/tmp/Bom", "rb").read()), entry("PackageInfo", info.encode()),
                 entry("Payload", gzip.compress(cpio(root), 9), raw=True), entry("Scripts", gzip.compress(cpio(scripts), 9), raw=True)])
number += 1
files += f'<file id="{number}"><name>razvilka.pkg</name><type>directory</type><mode>0755</mode><uid>0</uid><gid>0</gid>{inner}</file>'
toc = f"""<?xml version="1.0" encoding="UTF-8"?>
<xar><toc><checksum style="sha1"><offset>0</offset><size>20</size></checksum>{files}</toc></xar>""".encode()
packed = zlib.compress(toc)
with open(target, "wb") as out:
    out.write(struct.pack(">4sHHQQI", b"xar!", 28, 1, len(packed), len(toc), 1))
    out.write(packed + hashlib.sha1(packed).digest() + heap[20:])
