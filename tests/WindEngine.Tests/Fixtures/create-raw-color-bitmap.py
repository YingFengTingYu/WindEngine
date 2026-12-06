"""Build the CBLC/CBDT fixtures from the synthetic EmbeddedBitmapFixture outlines."""

from pathlib import Path
from struct import pack, unpack_from
from zlib import compress, crc32


def small(height, width, x, y, advance):
    return pack(">BBbbB", height, width, x, y, advance)


def big(height, width, x, y, advance, vx, vy, vadvance):
    return small(height, width, x, y, advance) + pack(">bbB", vx, vy, vadvance)


def bgra(*pixels):
    return pack("<" + "I" * len(pixels), *pixels)


def composite(*components):
    return pack(">H", len(components)) + b"".join(pack(">Hbb", *part) for part in components)


def png_chunk(tag, data):
    return pack(">I", len(data)) + tag + data + pack(">I", crc32(tag + data))


def png_record(width, height, rgba):
    png = (b"\x89PNG\r\n\x1a\n" + png_chunk(b"IHDR", pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0))
           + png_chunk(b"IDAT", compress((b"\0" + pack(">I", rgba) * width) * height))
           + png_chunk(b"IEND", b""))
    return pack(">I", len(png)) + png

cbdt = bytearray(pack(">I", 0x00030000))
strikes = []
lists = []


def strike(x, y, depth, flags, *images):
    index_list = bytearray(8 * len(images))
    indices = bytearray()
    for at, (glyph_id, image_format, image, *shared) in enumerate(images):
        index_list[8 * at:8 * at + 8] = pack(">HHI", glyph_id, glyph_id, len(index_list) + len(indices))
        if shared:
            indices += pack(">HHII", 2, image_format, len(cbdt), len(image)) + shared[0]
        else:
            indices += pack(">HHIII", 1, image_format, len(cbdt), 0, len(image))
        cbdt.extend(image)
    index_list.extend(indices)
    strikes.append(pack(">III", len(index_list), len(images), 0) + bytes(24)
                   + pack(">HHBBBB", images[0][0], images[-1][0], x, y, depth, flags))
    lists.append(index_list)


strike(12, 12, 32, 1,
       (1, 1, small(2, 3, -1, 3, 7) + bgra(0xFFFF0000, 0x80008000, 0, 0xFF0000FF, 0x40200010, 0xFFFFFF00)),
       (2, 2, small(1, 2, 2, 2, 8) + bgra(0x80008000, 0xFF0000FF)),
       (3, 5, bgra(0xFF0080E0, 0x40102030), big(2, 1, 3, 1, 6, -2, 1, 8)),
       (4, 6, big(2, 2, -2, 1, 9, 1, 2, 11) + bgra(0x80000080, 0, 0, 0x40400000)),
       (5, 7, big(1, 2, 1, 4, 8, -1, 3, 9) + bgra(0x80000080, 0x20200020)),
       (6, 8, small(2, 3, 1, 4, 11) + b"\0" + composite((1, -1, 0), (4, 0, 0))),
       (7, 9, big(2, 3, -1, 5, 10, 1, 2, 11) + composite((6, 1, 0), (5, 0, 1))),
       (8, 1, small(2, 3, 0, 1, 11) + bgra(0xFF000000)),
       (9, 8, small(2, 3, 0, 1, 11) + b"\0" + composite((9, 0, 0))),
       (10, 17, small(1, 1, 1, 2, 5) + png_record(1, 1, 0xFF000080)),
       (11, 9, big(1, 1, 0, 3, 9, -1, 5, 7) + composite((10, 0, 0), (4, 0, 0))),
       (13, 3, small(1, 1, 0, 1, 11) + bgra(0xFF000000)),
       (17, 6, big(2, 2, 1, 3, 7, -2, 2, 9) + bgra(0xFF00FF00, 0xFF0000FF, 0, 0xFFFF0000)))
strike(24, 24, 32, 1, (1, 1, small(1, 1, 2, 4, 15) + bgra(0xFF00FFFF)))
strike(12, 12, 32, 2, (18, 1, small(1, 2, -1, 2, 13) + bgra(0xFFFF00FF, 0x80006010)))
strike(12, 12, 8, 1, (12, 6, big(1, 1, 0, 1, 11, 0, 1, 12) + bgra(0xFF000000)))

def padded(data):
    return data + bytes(-len(data) % 4)


def checksum(data):
    return sum(unpack_from(">I", data, i)[0] for i in range(0, len(data), 4)) & 0xFFFFFFFF


def write_fixture(name, groups):
    cblc = bytearray(pack(">II", 0x00030000, len(strikes)))
    offset = 8 + 48 * len(strikes)
    for record, index_list in zip(strikes, lists):
        cblc += pack(">I", offset) + record
        offset += len(index_list)
    for index_list in lists:
        cblc += index_list

    fixtures = Path(__file__).resolve().parent / "text"
    source = (fixtures / "EmbeddedBitmapFixture.ttf").read_bytes()
    tables = {b"CBLC": cblc, b"CBDT": cbdt}
    for i in range(unpack_from(">H", source, 4)[0]):
        tag, _, offset, length = unpack_from(">4sIII", source, 12 + 16 * i)
        if tag not in (b"EBLC", b"EBDT", b"cmap"):
            tables[tag] = source[offset:offset + length]
    head = bytearray(tables[b"head"])
    head[8:12] = bytes(4)
    tables[b"head"] = head
    tables[b"cmap"] = (pack(">HHHHIHHIII", 0, 1, 3, 10, 12, 12, 0, 16 + 12 * len(groups), 0, len(groups))
                       + b"".join(pack(">III", *group) for group in groups))

    count = len(tables)
    power = count.bit_length() - 1
    directory = bytearray(pack(">IHHHH", 0x00010000, count, 16 << power, power, 16 * count - (16 << power)))
    body = bytearray()
    for tag, data in sorted(tables.items()):
        offset = 12 + 16 * count + len(body)
        if tag == b"head":
            head_offset = offset
        aligned = padded(data)
        directory += pack(">4sIII", tag, checksum(aligned), offset, len(data))
        body += aligned
    font = directory + body
    font[head_offset + 8:head_offset + 12] = pack(">I", (0xB1B0AFBA - checksum(font)) & 0xFFFFFFFF)
    (fixtures / name).write_bytes(font)


write_fixture("RawColorBitmapFixture.ttf", [(0x20, 0x20, 16), (0x41, 0x4F, 1), (0x4E00, 0x4E00, 17), (0x4E8C, 0x4E8C, 18)])

cbdt = bytearray(pack(">I", 0x00030000))
strikes.clear()
lists.clear()
# Format 17 has one set of bearings in strike direction order. Format 19
# takes big metrics from the index subtable and uses a distinct horizontal advance.
strike(12, 12, 32, 2, (17, 17, small(1, 1, 2, -2, 9) + png_record(1, 1, 0xFF000080)))
strike(12, 12, 32, 1, (18, 19, png_record(1, 1, 0x0080FFC0), big(1, 1, 1, 2, 5, 2, -1, 13)),
       (19, 17, small(1, 1, 0, 2, 4) + png_record(1, 1, 0xFFFF00FF)))
strike(24, 24, 32, 2, (17, 17, small(2, 2, 4, -4, 20) + png_record(2, 2, 0x00FF00FF)))
strike(24, 24, 32, 1, (18, 19, png_record(2, 2, 0x00FFFFFF), big(2, 2, 2, 4, 8, 4, -2, 28)))
write_fixture("VerticalPngBitmapFixture.ttf", [(0x4E00, 0x4E00, 17), (0x4E09, 0x4E09, 19), (0x4E8C, 0x4E8C, 18)])
