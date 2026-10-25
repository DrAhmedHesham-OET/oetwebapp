#!/usr/bin/env python3
"""Rebuild the 32 answer-key pages (16 exams x 2) of Materials > Reading > Jahshan > "Reading Jahshan OET Collection.pdf"
from the production Reading keys (Atlas 11-26: E2Language I-V, OET Online 1-6, IRS 1-5), owner-approved 26 Oct 2026.

  python3 scripts/reading/rebuild-jahshan-keys.py            preview: build and check, write out/, change nothing
  python3 scripts/reading/rebuild-jahshan-keys.py --apply    also upload the file and swap it into the Materials row

Always rebuilds from the ORIGINAL asset (so it can be re-run after a tutor ruling); the original asset is never deleted.
Env: OET_ADMIN_EMAIL, OET_ADMIN_PASSWORD, OET_API_BASE (default production).
"""
import hashlib, io, json, os, re, sys, time, urllib.error, urllib.request
from pypdf import PdfReader, PdfWriter
from pypdf.generic import NameObject
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.pdfgen import canvas
from reportlab.lib.utils import simpleSplit

API = os.environ.get("OET_API_BASE", "https://api.oetwithdrhesham.co.uk")
APPLY = "--apply" in sys.argv
BASE_ASSET, BASE_SHA = "0e957a32faa440a7a5d0ea40aa8f7b2f", "f1be7b14b939c135043ccf91db72ffdf8fd92e22829df8486899de315ff3afa9"
FILE_ID = "mfl_55bf77518b544ac0a3eb0d952ced389f"
KEY_PAGE = {11: 249, 12: 267, 13: 284, 14: 307, 15: 329, 16: 346, 17: 365, 18: 383, 19: 403, 20: 422, 21: 440, 22: 463, 23: 485, 24: 507, 25: 529, 26: 551}  # Part A key page, 1-based; Parts B and C are the next page
ROMAN = ["I", "II", "III", "IV", "V"]
label = lambda n: f"E2Language Test {ROMAN[n - 11]}" if n <= 15 else f"OET Online Test {n - 15}" if n <= 21 else f"IRS Test {n - 21}"
os.makedirs("out", exist_ok=True)

token = ""
def call(method, path, body=None, ctype="application/json", raw=False):
    global token
    data = body if isinstance(body, (bytes, type(None))) else json.dumps(body).encode()
    req = urllib.request.Request(API + path, data=data, method=method,
                                 headers={"Content-Type": ctype, **({"Authorization": f"Bearer {token}"} if token else {})})
    resp = urllib.request.urlopen(req, timeout=900)
    return resp if raw else json.loads(resp.read() or b"{}")

token = call("POST", "/v1/auth/sign-in", {"email": os.environ["OET_ADMIN_EMAIL"], "password": os.environ["OET_ADMIN_PASSWORD"], "rememberMe": True})["accessToken"]

# 1. the original collection, checked against the audited fingerprint
src = "out/original.pdf"
h = hashlib.sha256()
with call("GET", f"/v1/media/{BASE_ASSET}/content", raw=True) as r, open(src, "wb") as f:
    while chunk := r.read(1 << 20):
        h.update(chunk); f.write(chunk)
assert h.hexdigest() == BASE_SHA, f"original collection changed: {h.hexdigest()}"

# 2. the production keys (the grading source of truth)
paper_ids = {i["atlas"]: i["paperId"] for i in json.load(open("scripts/reading/approved-corrections-2026-10-26.json"))["items"]}
assert sorted(paper_ids) == sorted(KEY_PAGE)
def keys(n):
    parts = {}
    for p in call("GET", f"/v1/admin/papers/{paper_ids[n]}/reading/structure")["parts"]:
        code = {1: "A", 2: "B", 3: "C"}.get(p["partCode"], str(p["partCode"])[:1])
        parts[code] = sorted(p["questions"], key=lambda q: q["displayOrder"])
    assert [len(parts[c]) for c in "ABC"] == [20, 6, 16], f"Atlas {n} is not 20/6/16"
    return parts

def answer(q, show_option):
    key = json.loads(q["correctAnswerJson"])
    alts = json.loads(q["acceptedSynonymsJson"]) if q["acceptedSynonymsJson"] else []
    if show_option and len(key) == 1:
        opts = json.loads(q["optionsJson"]); return f"{key} - {opts['ABCD'.index(key)]}"
    return " / ".join([key] + [a for a in alts if a.lower() != key.lower()])

# 3. plain pages, one per replaced page, sized like the page they replace
font = "Helvetica"
if os.path.exists("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"):
    pdfmetrics.registerFont(TTFont("DV", "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"))
    pdfmetrics.registerFont(TTFont("DVB", "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"))
    font = "DV"
bold = "DVB" if font == "DV" else "Helvetica-Bold"

def page_pdf(w, h, title, blocks, number):
    for fs in (10, 9, 8.5, 8, 7.5, 7, 6.5, 6):
        buf = io.BytesIO(); c = canvas.Canvas(buf, pagesize=(w, h)); m = 40
        c.setFont(bold, 15); c.drawString(m, h - m, title)
        colw, top, bottom, x, y, col = (w - 2 * m - 20) / 2, h - m - 28, m + 14, m, h - m - 28, 0
        ok = True
        for head, items in blocks:
            lines = [(head, True)] + [(l, False) for it in items for l in simpleSplit(it, font, fs, colw)]
            for text, is_head in lines:
                if y < bottom:
                    col += 1; x, y = m + col * (colw + 20), top
                    if col > 1: ok = False; break
                c.setFont(bold if is_head else font, fs + (1 if is_head else 0)); c.drawString(x, y, text); y -= fs * 1.35
            if not ok: break
            y -= fs * 0.6
        if ok:
            c.setFont(font, 7); c.drawString(m, m - 18, "Answer key updated 26 Oct 2026 to match the Reading practice tests."); c.drawRightString(w - m, m - 18, f"Page {number}"); c.save()
            return buf.getvalue()
    raise RuntimeError(f"{title}: does not fit a {w}x{h} page ({sum(len(i) for _, i in blocks)} answers)")

reader = PdfReader(src)
writer = PdfWriter(clone_from=reader)
preview = PdfWriter(); expect = {}
for n, pg in KEY_PAGE.items():
    k = keys(n); irs = n >= 22
    A = [f"{q['displayOrder']}. {answer(q, False)}" for q in k["A"]]
    B = [f"{q['displayOrder']}. {answer(q, irs)}" for q in k["B"]]
    C = [f"{q['displayOrder'] + 6}. {answer(q, irs)}" for q in k["C"]]
    for idx, title, blocks in ((pg - 1, f"{label(n)} - Reading Answer Key", [("Part A - Questions 1 to 20", A)]),
                               (pg, f"{label(n)} - Reading Answer Key", [("Part B - Questions 1 to 6", B), ("Part C - Questions 7 to 22", C)])):
        old = reader.pages[idx]
        assert re.search(r"(?i)answer|part|questions|\d{1,2}\s*[-.)]\s*[A-D]", old.extract_text() or ""), f"page {idx + 1} is not a key page"
        w, h = float(old.mediabox.width), float(old.mediabox.height)
        if not (400 <= w <= 1500 and 400 <= h <= 1500): w, h = 595.28, 841.89  # shortcut: a scan with an odd page box gets A4, change if the preview looks wrong
        print(f"page {idx + 1}: {w:.0f}x{h:.0f}")
        new = PdfReader(io.BytesIO(page_pdf(w, h, title, blocks, idx + 1))).pages[0]
        preview.add_page(new)
        cloned = new.clone(writer); tgt = writer.pages[idx]
        for key in ("/Annots", "/Contents", "/Resources", "/Rotate", "/CropBox", "/TrimBox", "/BleedBox", "/ArtBox", "/Group"):
            if key in tgt: del tgt[key]
        tgt[NameObject("/MediaBox")] = cloned.raw_get("/MediaBox")
        tgt[NameObject("/Contents")] = cloned.raw_get("/Contents"); tgt[NameObject("/Resources")] = cloned.raw_get("/Resources")
        expect[idx] = (blocks[0][1][0].split(". ", 1)[1].split(" / ")[0], label(n))
writer.compress_identical_objects(remove_identicals=True, remove_orphans=True)
out = "out/Reading Jahshan OET Collection.pdf"
with open(out, "wb") as f: writer.write(f)
preview.write("out/preview-key-pages.pdf")

# 4. checks: same page count and bookmarks, key pages say the new keys, other pages untouched
fixed = PdfReader(out)
assert len(fixed.pages) == len(reader.pages) and len(fixed.outline) == len(reader.outline)
for idx, (first, lab) in expect.items():
    assert lab in fixed.pages[idx].extract_text(), f"page {idx + 1} missing its title"
for idx in range(0, len(reader.pages), 23):
    if idx not in expect: assert fixed.pages[idx].extract_text() == reader.pages[idx].extract_text(), f"page {idx + 1} changed"
sha = hashlib.sha256(open(out, "rb").read()).hexdigest()
print(f"built {out}: {len(fixed.pages)} pages, {os.path.getsize(out)} bytes (was {os.path.getsize(src)}), sha256 {sha}; replaced {len(expect)} pages")
if not APPLY: sys.exit(0)

# 5. upload through the admin chunked pipeline, then swap the Materials row in place
size = os.path.getsize(out)
if "--asset" in sys.argv:  # reuse a collection a previous run already uploaded (the swap step failed): check it holds the same key pages, then swap
    reuse = sys.argv[sys.argv.index("--asset") + 1]
    with call("GET", f"/v1/media/{reuse}/content", raw=True) as r, open("out/uploaded.pdf", "wb") as f:
        while chunk := r.read(1 << 20): f.write(chunk)
    up_pdf = PdfReader("out/uploaded.pdf")
    assert len(up_pdf.pages) == len(fixed.pages) and all(up_pdf.pages[i].extract_text() == fixed.pages[i].extract_text() for i in expect), "reused asset differs from the built file"
    row = call("PUT", f"/v1/admin/materials/files/{FILE_ID}", {"mediaAssetId": reuse})
    assert row["title"] == "Reading Jahshan OET Collection" and row["mediaAssetId"] == reuse, row
    print(f"SWAPPED material file {FILE_ID}: {BASE_ASSET} -> {reuse} (original kept, uploaded copy reused)"); sys.exit(0)
up = call("POST", "/v1/admin/uploads", {"originalFilename": "Reading Jahshan OET Collection.pdf", "declaredMimeType": "application/pdf", "declaredSizeBytes": size, "intendedRole": "Supplementary"})
with open(out, "rb") as f:
    for part in range(1, -(-size // up["chunkSizeBytes"]) + 1):
        call("PUT", f"/v1/admin/uploads/{up['uploadId']}/parts/{part}", f.read(up["chunkSizeBytes"]), "application/octet-stream"); time.sleep(1.5)
for attempt in range(4):  # the gateway can answer 503 while the server is still stitching the file; complete is idempotent
    try:
        done = call("POST", f"/v1/admin/uploads/{up['uploadId']}/complete", {}); break
    except urllib.error.HTTPError as e:
        if e.code not in (502, 503, 504) or attempt == 3: raise
        print(f"complete answered {e.code}, retrying in 90 s"); time.sleep(90)
assert done["sha256"] == sha, "uploaded file does not match the built file"
row = call("PUT", f"/v1/admin/materials/files/{FILE_ID}", {"mediaAssetId": done["mediaAssetId"]})
assert row["title"] == "Reading Jahshan OET Collection", row
print(f"SWAPPED material file {FILE_ID}: {BASE_ASSET} -> {done['mediaAssetId']} (original kept)")
