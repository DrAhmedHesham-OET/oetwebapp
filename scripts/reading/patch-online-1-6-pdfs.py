#!/usr/bin/env python3
"""OET Online Reading 1-6 (Atlas 16-21) downloads, owner handover of 3 Nov 2026.

Builds, from the files that are live now:
  * the corrected part question papers (the computer-based exam shows these PDFs): every changed stem and option is removed from
    the page (text-layer words are redacted; on a scanned page the pixels are cleared) and the approved wording is written in its
    place, the passage word a pronoun question asks about is highlighted, and the NSI typo in the Test 6 dengue table becomes NS1;
  * the Reading Jahshan OET Collection with the same page edits and its OET Online Test 1-6 answer-key pages replaced by clean
    candidate pages carrying the 3 Nov 2026 keys (same page count and bookmarks);
  * six separate two-page answer keys.
A scanned page that was edited is flattened back to one image, so the platform's own reading of the page (OCR) sees the new
wording and nothing of the old one. Never touches the E2 tests.

  python3 scripts/reading/patch-online-1-6-pdfs.py            preview: build and check everything into out/, change nothing
  python3 scripts/reading/patch-online-1-6-pdfs.py --apply    also upload the files; swap the collection into its Materials row and
                                                              add the six keys to the same folder; write out/uploaded.json
  python3 scripts/reading/patch-online-1-6-pdfs.py --reissue-test-2-key [--apply]   only the Test 2 key layout (owner 6 Nov 2026): the
                                                              standalone key and its two collection pages, from the live collection
Env: OET_ADMIN_EMAIL, OET_ADMIN_PASSWORD, OET_API_BASE (default production). Runs on GitHub Actions only (AGENTS.md compute policy).
"""
import difflib, hashlib, io, json, os, re, statistics, sys, time, urllib.error, urllib.request

import fitz  # PyMuPDF
import pytesseract
from PIL import Image

API = os.environ.get("OET_API_BASE", "https://api.oetwithdrhesham.co.uk")
APPLY = "--apply" in sys.argv
REISSUE = "--reissue-test-2-key" in sys.argv
HERE = os.path.dirname(os.path.abspath(__file__))
EDITS = json.load(open(os.path.join(HERE, "online-1-6-pdf-edits-2026-11-03.json"), encoding="utf-8"))
KEYS = json.load(open(os.path.join(HERE, "online-1-6-corrections-2026-11-03.json"), encoding="utf-8"))
OUT = "out"
os.makedirs(f"{OUT}/preview", exist_ok=True)
FONTS = {
    "carlito": "/usr/share/fonts/truetype/crosextra/Carlito-Regular.ttf",
    "carlito-bold": "/usr/share/fonts/truetype/crosextra/Carlito-Bold.ttf",
    "opensans": "/usr/share/fonts/truetype/open-sans/OpenSans-Regular.ttf",
    "dejavu": "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
    "dejavu-bold": "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf",
    "liberation": "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf",
    "liberation-bold": "/usr/share/fonts/truetype/liberation/LiberationSans-Bold.ttf",
    "mono": "/usr/share/fonts/truetype/liberation/LiberationMono-Regular.ttf",
    "mono-bold": "/usr/share/fonts/truetype/liberation/LiberationMono-Bold.ttf",
}
for k, p in list(FONTS.items()):
    if not os.path.exists(p):
        alt = [os.path.join(d, f) for d, _, fs in os.walk("/usr/share/fonts") for f in fs if f.lower() == os.path.basename(p).lower()]
        if alt: FONTS[k] = alt[0]
        else: print(f"font {k} missing: {p}"); FONTS.pop(k)

token = ""
def call(method, path, body=None, ctype="application/json", raw=False):
    data = body if isinstance(body, (bytes, type(None))) else json.dumps(body).encode()
    for attempt in range(6):
        req = urllib.request.Request(API + path, data=data, method=method, headers={"Content-Type": ctype, **({"Authorization": f"Bearer {token}"} if token else {})})
        try:
            resp = urllib.request.urlopen(req, timeout=900)
            return resp if raw else json.loads(resp.read() or b"{}")
        except urllib.error.HTTPError as e:
            if e.code == 429 and attempt < 5: time.sleep(20); continue
            raise RuntimeError(f"{method} {path} -> HTTP {e.code}: {e.read()[:300]!r}")
token = call("POST", "/v1/auth/sign-in", {"email": os.environ["OET_ADMIN_EMAIL"], "password": os.environ["OET_ADMIN_PASSWORD"], "rememberMe": True})["accessToken"]

def download(media, path, sha=None):
    h = hashlib.sha256()
    with call("GET", f"/v1/media/{media}/content", raw=True) as r, open(path, "wb") as f:
        while chunk := r.read(1 << 20): h.update(chunk); f.write(chunk)
    if sha: assert h.hexdigest() == sha, f"{media}: sha {h.hexdigest()} is not the audited {sha}"
    return h.hexdigest()

# ── word boxes: the text layer, or Tesseract on a 300 dpi render ─────────────────────────────────────────────────────────────
tok = lambda s: re.sub(r"[^a-z0-9]", "", s.lower().replace("’", "'").replace("‘", "'"))
DPI = 300
def page_words(page, force_ocr=False):
    """[(text, Rect, line_key)] in reading order; source 'layer' or 'ocr'."""
    if not force_ocr:
        ws = [(w[4], fitz.Rect(w[:4]), (w[5], w[6])) for w in page.get_text("words", sort=False)]
        if sum(len(tok(w[0])) for w in ws) > 40: return ws, "layer"
    pix = page.get_pixmap(dpi=DPI, alpha=False)
    img = Image.frombytes("RGB", (pix.width, pix.height), pix.samples)
    d = pytesseract.image_to_data(img, config="--psm 4", output_type=pytesseract.Output.DICT)
    s = 72 / DPI
    ws = [(d["text"][i], fitz.Rect(d["left"][i] * s, d["top"][i] * s, (d["left"][i] + d["width"][i]) * s, (d["top"][i] + d["height"][i]) * s),
           (d["block_num"][i], d["par_num"][i], d["line_num"][i])) for i in range(len(d["text"])) if d["text"][i].strip() and float(d["conf"][i]) > -1]
    return ws, "ocr"

def find_run(words, phrase, min_ratio):
    """Best window of words matching the phrase token sequence: (start, end, ratio)."""
    want = [t for t in (tok(x) for x in phrase.split()) if t]
    have = [tok(w[0]) for w in words]
    best = (None, None, 0.0)
    for i in range(len(words)):
        if not have[i]: continue
        for L in range(max(1, len(want) - 3), len(want) + 4):
            win = [h for h in have[i:i + L] if h]
            r = difflib.SequenceMatcher(None, win, want).ratio()
            if r > best[2]: best = (i, i + L, r)
    return best if best[2] >= min_ratio else (None, None, best[2])

def lines_of(words, i, j):
    groups = {}
    for w in words[i:j]:
        if tok(w[0]): groups.setdefault(w[2], []).append(w[1])
    rects = []
    for rs in groups.values():
        r = fitz.Rect(rs[0])
        for x in rs[1:]: r |= x
        rects.append(r)
    return sorted(rects, key=lambda r: (round(r.y0), r.x0))

# ── colours and free space from a render ─────────────────────────────────────────────────────────────────────────────────────
class Render:
    def __init__(self, page, dpi=150):
        self.pix = page.get_pixmap(dpi=dpi, alpha=False); self.k = dpi / 72
    def px(self, x, y):
        x = min(max(int(x * self.k), 0), self.pix.width - 1); y = min(max(int(y * self.k), 0), self.pix.height - 1)
        return self.pix.pixel(x, y)[:3]
    def ring(self, r, gap=2.5):
        pts = []
        for t in range(0, 60):
            fx = r.x0 + (r.x1 - r.x0) * t / 59
            pts += [self.px(fx, r.y0 - gap), self.px(fx, r.y1 + gap)]
        for t in range(0, 12):
            fy = r.y0 + (r.y1 - r.y0) * t / 11
            pts += [self.px(r.x0 - gap, fy), self.px(r.x1 + gap, fy)]
        return tuple(statistics.median(c[i] for c in pts) for i in range(3))
    def ink(self, r, bg):
        dark = []
        for y in range(int(r.y0 * self.k), int(r.y1 * self.k)):
            for x in range(int(r.x0 * self.k), int(r.x1 * self.k), 2):
                c = self.pix.pixel(min(x, self.pix.width - 1), min(y, self.pix.height - 1))[:3]
                if sum(bg) - sum(c) > 200: dark.append(c)
        if not dark: return (0.2, 0.2, 0.2)
        # the core of the strokes, not their anti-aliased edges (a median comes out paler than the printed text)
        dark.sort(key=sum)
        core = dark[: max(1, len(dark) // 6)]
        return tuple(statistics.median(c[i] for c in core) / 255 for i in range(3))
    def clear_rows(self, x0, x1, y_from, y_to, bg, step):
        """Free height (pt) from y_from towards y_to (step +1 down / -1 up) before a row holds something that is not background."""
        # starts clear of the text's own anti-aliased edge; a row counts as content when several samples differ (JPEG noise does not)
        # every 0.7 pt across, from 12 pt left of the text (radio buttons, bullets), so a small mark such as an asterisk is seen
        y = y_from + 1.5 * step
        y_to = y_from + 80 * step if step > 0 else max(y_to, y_from - 80)
        xs = [x0 - 12 + k * 0.7 for k in range(int((x1 - x0 + 12) / 0.7) + 1)]
        while (y < y_to if step > 0 else y > y_to):
            if sum(1 for x in xs if sum(abs(a - b) for a, b in zip(self.px(x, y), bg)) > 80) > 2: break
            y += 0.5 * step
        return max(0.0, abs(y - y_from) - 0.5)

def font_for(page, rect, source, want=None):
    if want: return want, False
    if source == "layer":
        spans = spans_in(page, rect)
        if spans:
            n = max(spans, key=lambda x: len(x["text"].strip()))["font"].lower(); bold = "bold" in n
            fam = "mono" if ("mono" in n or "courier" in n) else "carlito" if "calibri" in n else "dejavu" if ("verdana" in n or "tahoma" in n or "dejavu" in n) \
                else "opensans" if "opensans" in n.replace(" ", "") else "liberation"
            return fam, bold
    return "opensans", False

def spans_in(page, rect):
    return [s for b in page.get_text("dict", clip=rect)["blocks"] for l in b.get("lines", []) for s in l["spans"] if s["text"].strip()]

def span_style(page, rect):
    """Size, colour and baseline of the line's main text (its longest span), not of a bold question number in front of it."""
    spans = spans_in(page, rect)
    if not spans: return None, None, None
    s = max(spans, key=lambda x: len(x["text"].strip()))
    c = s["color"]
    return s["size"], ((c >> 16 & 255) / 255, (c >> 8 & 255) / 255, (c & 255) / 255), s["origin"][1]

def bold_number_prefix(page, rect):
    """True when the line starts with a short bold question number ('20-') followed by regular text."""
    spans = spans_in(page, rect)
    return bool(spans) and "bold" in spans[0]["font"].lower() and re.fullmatch(r"\s*\d{1,2}\s*-?\s*", spans[0]["text"]) is not None \
        and any("bold" not in s["font"].lower() for s in spans[1:])

def wrap(text, font, size, width):
    lines, cur = [], ""
    for w in text.split():
        t = (cur + " " + w).strip()
        if font.text_length(t, fontsize=size) <= width or not cur: cur = t
        else: lines.append(cur); cur = w
    lines.append(cur)
    return lines

def estimate(words, i, j):
    """Font size and first baseline from OCR word boxes: baseline = bottom of words without descenders, size from ascender height."""
    run = [w for w in words[i:j] if tok(w[0])]
    first = [w for w in run if w[2] == run[0][2]]
    base = [w[1].y1 for w in first if not re.search(r"[gjpqy,;]", w[0])] or [w[1].y1 for w in first]
    baseline = statistics.median(base)
    asc = [baseline - w[1].y0 for w in first if re.search(r"[bdhkl]|[A-Z0-9]", w[0])] or [baseline - w[1].y0 for w in first]
    return statistics.median(asc) / 0.76, baseline

# ── one page edit ─────────────────────────────────────────────────────────────────────────────────────────────────────────────
CACHE = {}
def cached_words(page, force_ocr):
    key = (id(page.parent), page.number, force_ocr)
    if key not in CACHE: CACHE[key] = page_words(page, force_ocr)
    return CACHE[key]
def forget(page):
    for k in [k for k in CACHE if k[0] == id(page.parent) and k[1] == page.number]: CACHE.pop(k)

def apply_edit(page, e, log):
    words, source = cached_words(page, e.get("ocr", False))
    i, j, ratio = find_run(words, e["find"], 0.97 if source == "layer" else e.get("minRatio", 0.8))
    if i is None and source == "layer":  # a typed page whose target sits in a picture
        words, source = cached_words(page, True)
        i, j, ratio = find_run(words, e["find"], e.get("minRatio", 0.8))
    if i is not None: forget(page)  # the page is about to change
    if i is None: raise RuntimeError(f"not found (best ratio {ratio:.2f}): {e['find']!r}")
    rects = lines_of(words, i, j)
    area = fitz.Rect(rects[0])
    for r in rects[1:]: area |= r
    rd = Render(page)
    bg = rd.ring(area)
    bgf = tuple(c / 255 for c in bg)
    if "word" in e:  # highlight / unmark one word inside the run
        tw = [w for w in words[i:j] if tok(w[0]) == tok(e["word"])]
        if not tw: raise RuntimeError(f"word {e['word']!r} not in {e['find']!r}")
        wr = fitz.Rect(tw[e.get("occurrence", 1) - 1][1])
        if e.get("replaceWord"):  # one word written again (the NSI typo in a table cell)
            if source == "layer":
                size, ink, baseline = span_style(page, wr)
            else:
                size, baseline = estimate(words, i, j); ink = rd.ink(wr, bg)
            fam, bold = font_for(page, wr, source, e.get("font"))
            f = fitz.Font(fontfile=FONTS[fam + ("-bold" if bold and fam + "-bold" in FONTS else "")])
            page.add_redact_annot(fitz.Rect(wr.x0 - 0.6, wr.y0 - 0.6, wr.x1 + 0.6, wr.y1 + 0.6), fill=bgf)
            page.apply_redactions(images=fitz.PDF_REDACT_IMAGE_PIXELS, graphics=0)
            tw_ = fitz.TextWriter(page.rect); tw_.append((wr.x0, baseline), e["replaceWord"], font=f, fontsize=size); tw_.write_text(page, color=ink)
            log.append(f"word '{e['word']}' -> '{e['replaceWord']}' ({source}, size {size:.1f}, {fam})")
            return source
        if e.get("unmark"):
            size, baseline = estimate(words, i, j)
            ink = rd.ink(wr, bg)
            cover = fitz.Rect(wr.x0 - 0.6, wr.y0 - 0.6, wr.x1 + 0.6, wr.y1 + size * 0.28)
            page.add_redact_annot(cover, fill=bgf); page.apply_redactions(images=fitz.PDF_REDACT_IMAGE_PIXELS, graphics=0)
            f = fitz.Font(fontfile=FONTS[e.get("font", "carlito")])
            tw_ = fitz.TextWriter(page.rect); tw_.append((wr.x0, baseline), e["word"], font=f, fontsize=size); tw_.write_text(page, color=ink)
            log.append(f"unmarked '{e['word']}' ({source}, size {size:.1f})")
        if e.get("highlight"):
            hr = fitz.Rect(wr.x0 - 1, wr.y0 - 1, wr.x1 + 1, wr.y1 + 1)
            page.draw_rect(hr, color=None, fill=(1.0, 0.9, 0.0), fill_opacity=0.38, overlay=True)
            if e.get("underline"):
                page.draw_line((wr.x0, wr.y1 + 1.2), (wr.x1, wr.y1 + 1.2), color=rd.ink(wr, bg), width=0.8)
            log.append(f"highlighted '{e['word']}'{' + underline' if e.get('underline') else ''} ({source})")
        return source
    # replacement text: same left edge and first baseline, same size when it fits, wrapped into the old lines plus any free space
    if source == "layer":
        size, ink, baseline = span_style(page, rects[0])
        if size is None: size, baseline = estimate(words, i, j); ink = rd.ink(area, bg)
    else:
        size, baseline = estimate(words, i, j); ink = rd.ink(area, bg)
    size = e.get("size", size)
    fam, bold = font_for(page, rects[0], source, e.get("font"))
    prefix_bold = source == "layer" and bold_number_prefix(page, rects[0])
    font = fitz.Font(fontfile=FONTS[fam + ("-bold" if bold and fam + "-bold" in FONTS else "")])
    lh = (rects[1].y0 - rects[0].y0) if len(rects) > 1 else size * 1.25
    right = e.get("right", page.rect.width - 30)
    below = rd.clear_rows(area.x0, right, area.y1 + 0.5, page.rect.height, bg, +1)
    above = rd.clear_rows(area.x0, right, area.y0 - 0.5, 0, bg, -1)
    top_room = max(0.0, above - size * 0.6) if e.get("useAbove", False) else 0.0
    content_below = area.y1 + below  # first row below the old text that is not background (an answer line, the next option)
    chosen = None
    for scale in (1.0, 0.96, 0.92, 0.88, 0.84, 0.8, 0.76, 0.72, 0.68):
        s = size * scale; l = lh * scale if len(rects) > 1 else s * 1.2
        lines = wrap(e["replace"], font, s, right - area.x0)
        first = baseline - (s - size) * 0.2
        if len(lines) > len(rects) and top_room > 0:  # start higher when the block needs more lines than the old text had
            first = max(baseline - min(top_room, l * (len(lines) - len(rects))), area.y0 - top_room + s * 0.8)
        # no more lines than the old text: the old lines' own baselines hold it; more lines: the last one's descenders must stay
        # clear of what follows by 3 pt, so an answer line never reads as an underline of the question
        if len(lines) <= len(rects) or first + l * (len(lines) - 1) + s * 0.25 + 3.0 <= content_below: chosen = (s, l, lines, first); break
    if chosen is None: raise RuntimeError(f"does not fit: {e['replace']!r} (free below {below:.0f} pt, above {above:.0f} pt)")
    s, l, lines, first = chosen
    # text-layer word boxes already span the full line height (padding could take a character of the next line with them); OCR boxes are
    # tight to the ink, so they get a margin for the anti-aliased edge
    pad_y = -0.4 if source == "layer" else 0.8
    for r in rects: page.add_redact_annot(fitz.Rect(r.x0 - 0.8, r.y0 - pad_y, r.x1 + 0.8, r.y1 + pad_y), fill=bgf)
    page.apply_redactions(images=fitz.PDF_REDACT_IMAGE_PIXELS, graphics=0)
    tw_ = fitz.TextWriter(page.rect)
    number_font = fitz.Font(fontfile=FONTS[fam + "-bold"]) if prefix_bold and fam + "-bold" in FONTS else None
    for n, line in enumerate(lines):
        x = area.x0
        m = re.match(r"\s*\d{1,2}\s*-\s*", line) if n == 0 and number_font else None
        if m:  # the question number stays bold, as printed
            tw_.append((x, first), m.group(0), font=number_font, fontsize=s); x += number_font.text_length(m.group(0), fontsize=s); line = line[m.end():]
        tw_.append((x, first + n * l), line, font=font, fontsize=s)
    tw_.write_text(page, color=ink)
    log.append(f"replaced ({source}, ratio {ratio:.2f}, {len(rects)}->{len(lines)} lines, size {size:.1f}->{s:.1f}, {fam}{' bold' if bold else ''}): {e['replace'][:70]}")
    return source

def flatten(page, dpi=200):
    """An edited scanned page becomes one image again (old pixels gone, new words part of the picture the platform reads)."""
    pix = page.get_pixmap(dpi=dpi, alpha=False)
    jpg = pix.tobytes("jpeg", jpg_quality=88)
    page.add_redact_annot(page.rect); page.apply_redactions(images=fitz.PDF_REDACT_IMAGE_REMOVE, graphics=2, text=0)
    page.insert_image(page.rect, stream=jpg)

def edit_doc(doc, specs, page_map, label):
    log, scanned, layer_words = [], set(), {}
    for e in specs:
        where = e.get("page") or e.get("_page")
        pages = [page_map(where)] if where else range(len(doc))
        done = False
        for pi in pages:
            try:
                layer_words.setdefault(pi, len(doc[pi].get_text("words")))  # before any edit of this page
                src = apply_edit(doc[pi], e, log)
                if src == "ocr" and layer_words[pi] < 60: scanned.add(pi)
                if not where: e["_page"] = pi + 1  # the collection copy of this page is edited the same way
                done = True; break
            except RuntimeError as ex:
                if where: raise RuntimeError(f"{label} page {pi + 1}: {ex}")
        if not done: raise RuntimeError(f"{label}: not found on any page: {e['find']!r}")
    for pi in sorted(scanned): flatten(doc[pi])
    return log, sorted(scanned)

def preview(doc, pages, name):
    for pi in pages:
        doc[pi].get_pixmap(dpi=90).save(f"{OUT}/preview/{name}-p{pi + 1}.png")

# ── 1. part question papers ──────────────────────────────────────────────────────────────────────────────────────────────────
built, problems = [], []
for part in ([] if REISSUE else EDITS["parts"]):
    name = f"atlas-{part['atlas']}-Part{part['part']}"
    src = f"{OUT}/{name}-live.pdf"
    sha = download(part["media"], src)
    doc = fitz.open(src)
    try:
        log, scanned = edit_doc(doc, part["edits"], lambda p: p - 1, name)
    except RuntimeError as ex:  # report every part's problem in one run; nothing is uploaded while any remains
        problems.append(str(ex)); print(f"PROBLEM {ex}"); continue
    dst = f"{OUT}/{name}-corrected-2026-11-03.pdf"
    doc.save(dst, garbage=4, deflate=True)
    touched = sorted({(e.get("page") or e["_page"]) - 1 for e in part["edits"]} | set(scanned))
    preview(fitz.open(dst), touched or range(len(doc)), name)
    old = fitz.open(src)
    assert len(old) == len(fitz.open(dst)), f"{name}: page count changed"
    print(f"{name}: {len(doc)} pages, {os.path.getsize(dst)} bytes (was {os.path.getsize(src)}), flattened {[p + 1 for p in scanned]}")
    for l in log: print("   ", l)
    built.append({**part, "liveSha": sha, "file": dst, "sha": hashlib.sha256(open(dst, "rb").read()).hexdigest()})

if problems:
    print(f"{len(problems)} PART(S) NOT BUILT:"); [print("  ", p) for p in problems]

# before / after evidence: every edited page of the part papers, the live page beside the corrected one
cmp = fitz.open()
for b in built:
    old, new = fitz.open(f"{OUT}/atlas-{b['atlas']}-Part{b['part']}-live.pdf"), fitz.open(b["file"])
    for pi in sorted({(e.get("page") or e["_page"]) - 1 for e in b["edits"]}):
        W, H = old[pi].rect.width, old[pi].rect.height
        pg = cmp.new_page(width=2 * W + 30, height=H + 40)
        pg.show_pdf_page(fitz.Rect(0, 40, W, H + 40), old, pi); pg.show_pdf_page(fitz.Rect(W + 30, 40, 2 * W + 30, H + 40), new, pi)
        pg.insert_text((10, 24), f"Atlas {b['atlas']} (OET Online Test {b['test']}) Part {b['part']}, page {pi + 1}:  BEFORE (live 3 Nov 2026)  |  AFTER (corrected)", fontsize=13)
        pg.draw_line((W + 15, 40), (W + 15, H + 40), color=(0.6, 0.6, 0.6), width=1)
if built: cmp.save(f"{OUT}/before-after-online-1-6.pdf", garbage=4, deflate=True)

def upload(path, name, role):
    size = os.path.getsize(path); sha = hashlib.sha256(open(path, "rb").read()).hexdigest()
    up = call("POST", "/v1/admin/uploads", {"originalFilename": name, "declaredMimeType": "application/pdf", "declaredSizeBytes": size, "intendedRole": role})
    with open(path, "rb") as f:
        for n in range(1, -(-size // up["chunkSizeBytes"]) + 1):
            call("PUT", f"/v1/admin/uploads/{up['uploadId']}/parts/{n}", f.read(up["chunkSizeBytes"]), "application/octet-stream"); time.sleep(1.2)
    for attempt in range(4):
        try: done = call("POST", f"/v1/admin/uploads/{up['uploadId']}/complete", {}); break
        except RuntimeError as e:
            if not re.search(r"HTTP 50[234]", str(e)) or attempt == 3: raise
            print(f"complete: {e}; retrying in 90 s"); time.sleep(90)
    assert done["sha256"] == sha, f"{name}: uploaded file does not match"
    return done["mediaAssetId"]

# ── 2. clean answer-key pages (the 3 Nov 2026 keys of the handover, no internal notes) ───────────────────────────────────────
answers = {}
man = json.load(open(os.path.join(HERE, "online-1-6-answer-keys-2026-11-03.json"), encoding="utf-8"))
NOTES = man["notes"]
def key_pages(test, footer):
    """Two pages: Part A; Parts B and C. Returns a PyMuPDF document (A4)."""
    k = man["keys"][str(test)]
    d = fitz.open()
    reg, bold = fitz.Font(fontfile=FONTS["dejavu"]), fitz.Font(fontfile=FONTS["dejavu-bold"])
    W, H, m = 595.28, 841.89, 48
    def head(p, sub):
        tw = fitz.TextWriter(p.rect)
        tw.append((m, m + 6), f"OET Online Test {test} - Reading Answer Key", font=bold, fontsize=16)
        tw.append((m, m + 26), f"Atlas Practice Series {15 + test}  |  corrected 3 November 2026  |  {sub}", font=reg, fontsize=9.5)
        tw.write_text(p, color=(0.1, 0.1, 0.1)); p.draw_line((m, m + 36), (W - m, m + 36), color=(0.75, 0.75, 0.75), width=0.7)
    def rows(p, y, title, items, cols):
        tw = fitz.TextWriter(p.rect); tw.append((m, y), title, font=bold, fontsize=11.5); y += 22
        per = -(-len(items) // cols); colw = (W - 2 * m) / cols
        # a row is as tall as its longest wrapped answer, so a two-line answer never crowds the question below it
        wrapped = [wrap(a, reg, 10.5, colw - 34) for _, a in items]
        heights = [21 + 13.5 * (max(len(wrapped[n]) for n in range(len(items)) if n % per == r) - 1) for r in range(per)]
        tops = [y + sum(heights[:r]) for r in range(per)]
        for n, (q, a) in enumerate(items):
            c, r = divmod(n, per); x = m + c * colw; yy = tops[r]
            tw.append((x, yy), f"{q}.", font=bold, fontsize=10.5)
            for li, line in enumerate(wrapped[n]): tw.append((x + 26, yy + li * 13.5), line, font=reg, fontsize=10.5)
        tw.write_text(p, color=(0.1, 0.1, 0.1))
        return y + sum(heights) + 10
    def notes(p, y, items):
        if not items: return y
        tw = fitz.TextWriter(p.rect); tw.append((m, y), "Notes on marking", font=bold, fontsize=10.5); y += 17
        for t in items:
            for line in wrap(t, reg, 9.5, W - 2 * m - 10): tw.append((m + 8, y), line, font=reg, fontsize=9.5); y += 12.5
            y += 3
        tw.write_text(p, color=(0.15, 0.15, 0.15)); return y
    def foot(p, text):
        tw = fitz.TextWriter(p.rect); tw.append((m, H - 30), "OET with Dr Hesham", font=reg, fontsize=8); tw.append((W - m - reg.text_length(text, fontsize=8), H - 30), text, font=reg, fontsize=8)
        tw.write_text(p, color=(0.4, 0.4, 0.4))
    p1 = d.new_page(width=W, height=H); head(p1, "Part A")
    y = rows(p1, m + 66, "Part A - Questions 1 to 20", [(n + 1, a) for n, a in enumerate(k["A"])], 2)
    notes(p1, y + 6, NOTES.get(str(test), {}).get("A", [])); foot(p1, footer[0])
    p2 = d.new_page(width=W, height=H); head(p2, "Parts B and C")
    y = rows(p2, m + 66, "Part B - Questions 1 to 6", [(n + 1, a) for n, a in enumerate(k["B"])], 3)
    y = rows(p2, y + 12, "Part C - Questions 7 to 22", [(n + 7, a) for n, a in enumerate(k["C"])], 4)
    notes(p2, y + 6, NOTES.get(str(test), {}).get("BC", [])); foot(p2, footer[1])
    return d

# the keys on these pages must be exactly the production keys after the corrections (checked against the corrections manifest too)
for it in KEYS["items"]:
    k = man["keys"][str(it["test"])][it["part"]][it["number"] - (7 if it["part"] == "C" else 1)]
    assert k.lower() == json.loads(it["new"]["correctAnswerJson"]).lower(), f"{it['label']}: key page {k} != manifest"

standalone = []
for t in ([2] if REISSUE else range(1, 7)):
    d = key_pages(t, ("Page 1 of 2", "Page 2 of 2"))
    path = f"{OUT}/OET Online Reading Test {t} - Answer Key (corrected 3 Nov 2026).pdf"
    d.save(path, garbage=4, deflate=True); standalone.append((t, path))
    preview(fitz.open(path), range(2), f"key-test-{t}")

if REISSUE:
    # Same answers, new row spacing. Starts from the files live now, so the other 552 collection pages keep every 3 Nov edit.
    coll = EDITS["collection"]
    title = "OET Online Reading Test 2 - Answer Key (corrected 3 Nov 2026)"
    files = call("GET", f"/v1/admin/materials/files?folderId={coll['folderId']}&pageSize=200").get("items", [])
    coll_row = next(f for f in files if f["id"] == coll["fileId"]); key_row = next(f for f in files if f["title"] == title)
    src, old_key = f"{OUT}/collection-live.pdf", f"{OUT}/test-2-key-live.pdf"
    print("live collection", coll_row["mediaAssetId"], download(coll_row["mediaAssetId"], src))
    print("live key", key_row["mediaAssetId"], download(key_row["mediaAssetId"], old_key))
    path = standalone[0][1]
    words = lambda pages: sorted(w for p in pages for w in p.get_text().split() if not w.isdigit() and w != "Page")
    new_key, was_key = fitz.open(path), fitz.open(old_key)
    assert words(new_key) == words(was_key), "the Test 2 key wording changed"
    doc, was = fitz.open(src), fitz.open(src)
    first = coll["keyPages"]["17"] - 1
    kd = key_pages(2, (f"Page {first + 1}", f"Page {first + 2}"))
    for n in range(2):
        pg = doc[first + n]
        # a new empty stream: the old content goes, and the old stream stays intact because identical pages can share it
        blank = doc.get_new_xref(); doc.update_object(blank, "<<>>"); doc.update_stream(blank, b" ", new=True)
        doc.xref_set_key(pg.xref, "Contents", f"{blank} 0 R")
        pg.show_pdf_page(pg.rect, kd, n)
    out_coll = f"{OUT}/Reading Jahshan OET Collection.pdf"
    doc.save(out_coll, garbage=4, deflate=True)
    fixed = fitz.open(out_coll)
    assert len(fixed) == len(was) and len(fixed.get_toc()) == len(was.get_toc()), "collection page count or bookmarks changed"
    keypages = {first, first + 1}
    for i in range(len(was)):
        if i not in keypages: assert fixed[i].get_text() == was[i].get_text(), f"collection page {i + 1} changed"
    assert words(fixed[i] for i in keypages) == words(was[i] for i in keypages), "the collection's Test 2 key wording changed"
    for label, page in (("standalone", new_key[0]), ("collection", fixed[first])):
        ws = page.get_text("words")
        low = next(w for w in ws if w[4] == "depression"); q20 = next(w for w in ws if w[4] == "20.")
        assert low[3] + 3 <= q20[1], f"{label}: Q19 and Q20 are still too close ({low[3]:.1f} / {q20[1]:.1f})"
        print(f"{label}: gap between Q19 and Q20 is {q20[1] - low[3]:.1f} pt")
    preview(fixed, [first, first + 1], "collection-key-test-2")
    print("collection sha256", hashlib.sha256(open(out_coll, "rb").read()).hexdigest(), "key sha256", hashlib.sha256(open(path, "rb").read()).hexdigest())
    if not APPLY: print("PREVIEW OK (nothing uploaded)"); sys.exit(0)
    key_media = upload(path, os.path.basename(path), "AnswerKey")
    f = call("PUT", f"/v1/admin/materials/files/{key_row['id']}", {"mediaAssetId": key_media, "status": "Published"})
    assert f["mediaAssetId"] == key_media, f
    coll_media = upload(out_coll, "Reading Jahshan OET Collection.pdf", "Supplementary")
    f = call("PUT", f"/v1/admin/materials/files/{coll['fileId']}", {"mediaAssetId": coll_media})
    assert f["mediaAssetId"] == coll_media, f
    print(f"KEY {key_row['mediaAssetId']} -> {key_media}; COLLECTION {coll_row['mediaAssetId']} -> {coll_media} (previous files kept, no longer linked)")
    print("APPLY OK"); sys.exit(0)

# ── 3. the collection: same page edits, key pages replaced in place ─────────────────────────────────────────────────────────
if problems: sys.exit(1)
coll = EDITS["collection"]
src = f"{OUT}/collection-live.pdf"
download(coll["media"], src, coll["sha"])
doc = fitz.open(src)
toc_before = doc.get_toc(simple=False)
coll_log = []
for part in built:
    pd = fitz.open(f"{OUT}/atlas-{part['atlas']}-Part{part['part']}-live.pdf")
    mapped = {}
    def to_coll(p, pd=pd):  # checked once, before the collection page is edited
        if p in mapped: return mapped[p]
        label = re.search(r"Page\s+(\d{2,3})", pd[p - 1].get_text())
        guess = int(label.group(1)) - 1 if label else None
        assert guess is not None, f"no printed page number on {part['atlas']} {part['part']} page {p}"
        a = pd[p - 1].get_pixmap(dpi=30).samples; b = doc[guess].get_pixmap(dpi=30).samples
        diff = sum(abs(x - y) for x, y in zip(a, b)) / max(len(a), 1)
        assert diff < 3, f"collection page {guess + 1} does not look like atlas {part['atlas']} {part['part']} page {p} (diff {diff:.1f})"
        mapped[p] = guess
        return guess
    # the page each edit landed on in the part PDF (searched there when the manifest names none)
    specs = [{**{k: v for k, v in e.items() if k != "_page"}, "page": e.get("page") or e["_page"]} for e in part["edits"]]
    log, scanned = edit_doc(doc, specs, to_coll, f"collection atlas {part['atlas']} {part['part']}")
    coll_log += [f"atlas {part['atlas']} {part['part']}: {l}" for l in log]
    preview(doc, sorted({to_coll(e["page"]) for e in specs}), f"collection-atlas-{part['atlas']}-{part['part']}")
for t in range(1, 7):
    first = coll["keyPages"][str(15 + t)] - 1
    kd = key_pages(t, (f"Page {first + 1}", f"Page {first + 2}"))
    for n in range(2):
        pg = doc[first + n]
        assert re.search(r"(?i)answer|key|part|question", pg.get_text() or "answer"), f"collection page {first + n + 1} is not a key page"
        pg.add_redact_annot(pg.rect); pg.apply_redactions(images=fitz.PDF_REDACT_IMAGE_REMOVE, graphics=2, text=0)
        pg.show_pdf_page(pg.rect, kd, n)
    preview(doc, [first, first + 1], f"collection-key-test-{t}")
    coll_log.append(f"Online Test {t}: key pages {first + 1}-{first + 2} replaced")
out_coll = f"{OUT}/Reading Jahshan OET Collection.pdf"
doc.save(out_coll, garbage=4, deflate=True)
fixed = fitz.open(out_coll)
assert len(fixed) == len(fitz.open(src)) and len(fixed.get_toc()) == len(toc_before), "collection page count or bookmarks changed"
coll_sha = hashlib.sha256(open(out_coll, "rb").read()).hexdigest()
print(f"collection: {len(fixed)} pages, {os.path.getsize(out_coll)} bytes (was {os.path.getsize(src)}), sha256 {coll_sha}")
for l in coll_log: print("   ", l)

summary = {"parts": [{k: v for k, v in b.items() if k != "edits"} for b in built], "collection": {"file": out_coll, "sha": coll_sha},
           "keys": [{"test": t, "file": p, "sha": hashlib.sha256(open(p, "rb").read()).hexdigest()} for t, p in standalone]}
json.dump(summary, open(f"{OUT}/built.json", "w"), indent=1)
if not APPLY: print("PREVIEW OK (nothing uploaded)"); sys.exit(0)

# ── 4. upload, swap the collection, add the six keys ─────────────────────────────────────────────────────────────────────────
uploaded = {"parts": {}, "keys": {}}
for b in built:
    uploaded["parts"][f"{b['paperId']}:{b['part']}"] = upload(b["file"], os.path.basename(b["file"]), "QuestionPaper")
    print(f"uploaded {os.path.basename(b['file'])} -> {uploaded['parts'][b['paperId'] + ':' + b['part']]}")
coll_media = upload(out_coll, "Reading Jahshan OET Collection.pdf", "Supplementary")
row = call("PUT", f"/v1/admin/materials/files/{coll['fileId']}", {"mediaAssetId": coll_media})
assert row["mediaAssetId"] == coll_media, row
uploaded["collection"] = coll_media
print(f"SWAPPED material file {coll['fileId']}: {coll['media']} -> {coll_media} (previous file kept, no longer linked)")
existing = {f["title"]: f for f in call("GET", f"/v1/admin/materials/files?folderId={coll['folderId']}&pageSize=200").get("items", [])}
for t, path in standalone:
    title = f"OET Online Reading Test {t} - Answer Key (corrected 3 Nov 2026)"
    media = upload(path, os.path.basename(path), "AnswerKey")
    if title in existing:
        f = call("PUT", f"/v1/admin/materials/files/{existing[title]['id']}", {"mediaAssetId": media, "status": "Published"})
    else:
        f = call("POST", "/v1/admin/materials/files", {"folderId": coll["folderId"], "mediaAssetId": media, "subtestCode": "reading", "title": title,
                                                       "description": f"Corrected answer key for OET Online Reading Test {t} (Atlas Practice Series {15 + t}).", "sortOrder": t})
        f = call("PUT", f"/v1/admin/materials/files/{f['id']}", {"status": "Published"})
    uploaded["keys"][str(t)] = {"materialFile": f["id"], "media": media, "status": f.get("status")}
    print(f"key Test {t}: material {f['id']} media {media} status {f.get('status')}")
json.dump(uploaded, open(f"{OUT}/uploaded.json", "w"), indent=1)
print("PDF_ASSETS=" + json.dumps(uploaded["parts"], separators=(",", ":")))
print("APPLY OK")
