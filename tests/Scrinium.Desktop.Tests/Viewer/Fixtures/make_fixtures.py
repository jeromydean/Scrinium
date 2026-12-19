"""Builds synthetic one-page PDFs that exercise pdf.js's optional assets (VIEW-1).

Usage: python -I make_fixtures.py <output-dir>
All content is synthetic. Each page states what should be visible.
"""
import io
import sys
import zlib
from pathlib import Path

from PIL import Image


def build_pdf(objects):
  """objects: list of bytes (object bodies), numbered from 1. Object 1 must be the catalog."""
  out = io.BytesIO()
  out.write(b"%PDF-1.7\n%\xe2\xe3\xcf\xd3\n")
  offsets = []
  for number, body in enumerate(objects, start=1):
    offsets.append(out.tell())
    out.write(b"%d 0 obj\n" % number)
    out.write(body)
    out.write(b"\nendobj\n")
  xref = out.tell()
  out.write(b"xref\n0 %d\n" % (len(objects) + 1))
  out.write(b"0000000000 65535 f \n")
  for offset in offsets:
    out.write(b"%010d 00000 n \n" % offset)
  out.write(b"trailer\n<< /Size %d /Root 1 0 R >>\nstartxref\n%d\n%%%%EOF\n" % (len(objects) + 1, xref))
  return out.getvalue()


def stream(dictionary, data):
  return b"<< " + dictionary + b" /Length %d >>\nstream\n" % len(data) + data + b"\nendstream"


def label_lines(lines, top=800):
  """Helvetica text lines, each (size, text)."""
  ops = [b"BT /Helv 12 Tf 50 %d Td" % top]
  first = True
  for size, text in lines:
    escaped = text.replace("\\", "\\\\").replace("(", "\\(").replace(")", "\\)").encode("ascii")
    if not first:
      ops.append(b"0 -%d Td" % (size + 8))
    ops.append(b"/Helv %d Tf (%s) Tj" % (size, escaped))
    first = False
  ops.append(b"ET")
  return b"\n".join(ops) + b"\n"


HELV = b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"


def page_objects(content, resources):
  """Catalog (1), Pages (2), Page (3), contents (4); extra objects follow from 5."""
  return [
    b"<< /Type /Catalog /Pages 2 0 R >>",
    b"<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
    b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources " + resources + b" /Contents 4 0 R >>",
    stream(b"/Filter /FlateDecode", zlib.compress(content)),
  ]


def quadrant_image(size):
  image = Image.new("RGB", (size, size))
  half = size // 2
  colours = [(220, 30, 30), (30, 160, 50), (30, 70, 220), (240, 200, 20)]
  for index, colour in enumerate(colours):
    x0 = (index % 2) * half
    y0 = (index // 2) * half
    image.paste(colour, (x0, y0, x0 + half, y0 + half))
  return image


def jpx_pdf():
  size = 128
  buffer = io.BytesIO()
  quadrant_image(size).save(buffer, format="JPEG2000", irreversible=False)  # JP2, lossless
  jpx = buffer.getvalue()
  content = label_lines([
    (18, "Scrinium viewer fixture: JPX (JPEG 2000) image"),
    (12, "Expected below: one square split into four colours:"),
    (12, "red top left, green top right, blue bottom left, yellow bottom right."),
    (12, "If the image is missing, the page is blank under this text."),
  ]) + b"q 300 0 0 300 147 380 cm /Im1 Do Q\n"
  resources = b"<< /Font << /Helv 5 0 R >> /XObject << /Im1 6 0 R >> >>"
  objects = page_objects(content, resources) + [
    HELV,
    stream(b"/Type /XObject /Subtype /Image /Width %d /Height %d /Filter /JPXDecode" % (size, size), jpx),
  ]
  return build_pdf(objects)


def ring_bitmap(size, ink, paper):
  """1-bit image of a ring with a dot in the middle: ring and dot pixels get ink, the rest paper."""
  image = Image.new("1", (size, size), paper)
  pixels = image.load()
  centre = (size - 1) / 2
  for y in range(size):
    for x in range(size):
      distance = ((x - centre) ** 2 + (y - centre) ** 2) ** 0.5
      if size * 0.30 <= distance <= size * 0.42 or distance <= size * 0.10:
        pixels[x, y] = ink
  return image


def g4_strip(image):
  """T.6 (MMR) data of a '1' image, encoded by libtiff through Pillow, with 0 bits = white."""
  buffer = io.BytesIO()
  image.save(buffer, format="TIFF", compression="group4")
  buffer.seek(0)
  tiff = Image.open(buffer)
  photometric = tiff.tag_v2.get(262)
  offsets = tiff.tag_v2.get(273)
  counts = tiff.tag_v2.get(279)
  if len(offsets) != 1:
    raise SystemExit("expected one strip")
  data = buffer.getvalue()[offsets[0]:offsets[0] + counts[0]]
  return data, photometric


def be32(value):
  return value.to_bytes(4, "big")


def segment(number, segment_type, data):
  # Header: number, flags (type, 1-byte page association), no referred segments, page 1, length.
  return be32(number) + bytes([segment_type]) + b"\x00" + b"\x01" + be32(len(data)) + data


def jbig2_pdf():
  size = 128
  # libtiff codes 0 bits as white runs; JBIG2 MMR treats coded black as black (1). Pillow writes
  # '1' images as MinIsBlack, where a 0 bit is pixel value 0. So the ink must be stored as 1 bits
  # (pixel value 255) and the paper as 0 bits for the ring to come out black on white.
  mmr, photometric = g4_strip(ring_bitmap(size, ink=255, paper=0))
  if photometric != 1:
    raise SystemExit("expected MinIsBlack from Pillow, got %r" % photometric)
  page_info = be32(size) + be32(size) + be32(0) + be32(0) + b"\x00" + b"\x00\x00"
  region_info = be32(size) + be32(size) + be32(0) + be32(0) + b"\x00"
  generic = region_info + b"\x01" + mmr  # flags: MMR = 1
  data = segment(0, 48, page_info) + segment(1, 38, generic) + segment(2, 49, b"")
  content = label_lines([
    (18, "Scrinium viewer fixture: JBIG2 image"),
    (12, "Expected below: a black ring with a black dot in its centre, on white."),
    (12, "If the image is missing, the page is blank under this text."),
  ]) + b"q 300 0 0 300 147 400 cm /Im1 Do Q\n"
  resources = b"<< /Font << /Helv 5 0 R >> /XObject << /Im1 6 0 R >> >>"
  objects = page_objects(content, resources) + [
    HELV,
    stream(b"/Type /XObject /Subtype /Image /Width %d /Height %d /ColorSpace /DeviceGray /BitsPerComponent 1 /Filter /JBIG2Decode" % (size, size), data),
  ]
  return build_pdf(objects)


def cjk_pdf():
  # Non-embedded Japanese font, Unicode CMap: pdf.js must fetch UniJIS-UCS2-H.bcmap.
  text = "日本語のテキスト"
  hex_text = text.encode("utf-16-be").hex().upper().encode("ascii")
  content = label_lines([
    (18, "Scrinium viewer fixture: CJK text without an embedded font"),
    (12, "Expected below, large: Japanese text reading nihongo no tekisuto"),
    (12, "(U+65E5 U+672C U+8A9E U+306E U+30C6 U+30AD U+30B9 U+30C8)."),
    (12, "Boxes, blanks or other glyphs mean the CMap or font fallback failed."),
    (12, "Linux needs a Japanese system font (for example Noto Sans CJK)."),
  ]) + b"BT /Jp 40 Tf 60 560 Td <" + hex_text + b"> Tj ET\n"
  resources = b"<< /Font << /Helv 5 0 R /Jp 6 0 R >> >>"
  objects = page_objects(content, resources) + [
    HELV,
    b"<< /Type /Font /Subtype /Type0 /BaseFont /KozMinPr6N-Regular /Encoding /UniJIS-UCS2-H /DescendantFonts [7 0 R] >>",
    b"<< /Type /Font /Subtype /CIDFontType0 /BaseFont /KozMinPr6N-Regular"
    b" /CIDSystemInfo << /Registry (Adobe) /Ordering (Japan1) /Supplement 6 >> /FontDescriptor 8 0 R /DW 1000 >>",
    b"<< /Type /FontDescriptor /FontName /KozMinPr6N-Regular /Flags 6 /FontBBox [-437 -340 1147 1317]"
    b" /ItalicAngle 0 /Ascent 1317 /Descent -349 /CapHeight 742 /StemV 80 >>",
  ]
  return build_pdf(objects)


def symbol_pdf():
  # Standard Symbol font, not embedded: pdf.js must fetch FoxitSymbol.pfb.
  content = label_lines([
    (18, "Scrinium viewer fixture: standard Symbol font (not embedded)"),
    (12, "Expected below, large: Greek letters alpha beta gamma delta, then the"),
    (12, "symbols for-all, there-exists, infinity and summation."),
    (12, "Latin letters abgd instead of Greek mean the Symbol font failed."),
  ]) + b"BT /Sym 48 Tf 60 560 Td (abgd \\042\\044\\245\\345) Tj ET\n"
  resources = b"<< /Font << /Helv 5 0 R /Sym 6 0 R >> >>"
  objects = page_objects(content, resources) + [
    HELV,
    b"<< /Type /Font /Subtype /Type1 /BaseFont /Symbol >>",
  ]
  return build_pdf(objects)


def main():
  out = Path(sys.argv[1])
  out.mkdir(parents=True, exist_ok=True)
  files = {
    "1-jpx-image.pdf": jpx_pdf(),
    "2-jbig2-image.pdf": jbig2_pdf(),
    "3-cjk-text.pdf": cjk_pdf(),
    "4-symbol-font.pdf": symbol_pdf(),
  }
  for name, data in files.items():
    (out / name).write_bytes(data)
    print(name, len(data))


if __name__ == "__main__":
  main()
