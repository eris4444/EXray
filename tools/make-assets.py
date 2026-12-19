"""Regenerates the binary assets. Not needed for a normal build: the results are committed.
usage: python make-assets.py icons
       python make-assets.py phone <folder with Barlow-*.ttf and OFL.txt>
       python make-assets.py fonts <TwemojiMozilla.ttf> <Vazirmatn variable ttf> <OFL.txt>
       python make-assets.py world <countries json: [{id: ISO numeric, name, rings: [[[lon, lat], ...], ...]}, ...]>"""
import json, math, os, sys
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
IMG = os.path.join(ROOT, 'web', 'img'); os.makedirs(IMG, exist_ok=True)

NUM = """4 AF 8 AL 10 AQ 12 DZ 16 AS 20 AD 24 AO 28 AG 31 AZ 32 AR 36 AU 40 AT 44 BS 48 BH 50 BD 51 AM 52 BB 56 BE 60 BM 64 BT 68 BO 70 BA 72 BW 76 BR 84 BZ 86 IO 90 SB 92 VG 96 BN 100 BG 104 MM 108 BI 112 BY 116 KH 120 CM 124 CA
132 CV 136 KY 140 CF 144 LK 148 TD 152 CL 156 CN 158 TW 170 CO 174 KM 178 CG 180 CD 184 CK 188 CR 191 HR 192 CU 196 CY 203 CZ 204 BJ 208 DK 212 DM 214 DO 218 EC 222 SV 226 GQ 231 ET 232 ER 233 EE 234 FO 238 FK 239 GS 242 FJ 246 FI
248 AX 250 FR 258 PF 260 TF 262 DJ 266 GA 268 GE 270 GM 275 PS 276 DE 288 GH 296 KI 300 GR 304 GL 308 GD 316 GU 320 GT 324 GN 328 GY 332 HT 334 HM 336 VA 340 HN 344 HK 348 HU 352 IS 356 IN 360 ID 364 IR 368 IQ 372 IE 376 IL 380 IT
384 CI 388 JM 392 JP 398 KZ 400 JO 404 KE 408 KP 410 KR 414 KW 417 KG 418 LA 422 LB 426 LS 428 LV 430 LR 434 LY 438 LI 440 LT 442 LU 446 MO 450 MG 454 MW 458 MY 462 MV 466 ML 470 MT 478 MR 480 MU 484 MX 492 MC 496 MN 498 MD 499 ME
500 MS 504 MA 508 MZ 512 OM 516 NA 520 NR 524 NP 528 NL 531 CW 533 AW 534 SX 540 NC 548 VU 554 NZ 558 NI 562 NE 566 NG 570 NU 574 NF 578 NO 580 MP 583 FM 584 MH 585 PW 586 PK 591 PA 598 PG 600 PY 604 PE 608 PH 612 PN 616 PL 620 PT
624 GW 626 TL 630 PR 634 QA 642 RO 643 RU 646 RW 652 BL 654 SH 659 KN 660 AI 662 LC 663 MF 666 PM 670 VC 674 SM 678 ST 682 SA 686 SN 688 RS 690 SC 694 SL 702 SG 703 SK 704 VN 705 SI 706 SO 710 ZA 716 ZW 724 ES 728 SS 729 SD 732 EH
740 SR 748 SZ 752 SE 756 CH 760 SY 762 TJ 764 TH 768 TG 776 TO 780 TT 784 AE 788 TN 792 TR 795 TM 796 TC 798 TV 800 UG 804 UA 807 MK 818 EG 826 GB 831 GG 832 JE 833 IM 834 TZ 840 US 850 VI 854 BF 858 UY 860 UZ 862 VE 876 WF 882 WS 887 YE 894 ZM""".split()
ALPHA = dict(zip((int(x) for x in NUM[::2]), NUM[1::2]))


def icons(phone=False):
    from PIL import Image, ImageChops, ImageDraw, ImageFilter
    S = 1024

    def beam(size, a, b, w, color, glow):
        m = Image.new('L', (size, size), 0); d = ImageDraw.Draw(m)
        dx, dy = b[0] - a[0], b[1] - a[1]; n = math.hypot(dx, dy); ux, uy = -dy / n * w / 2, dx / n * w / 2
        d.polygon([(a[0] + ux, a[1] + uy), (b[0] + ux, b[1] + uy), (b[0] - ux, b[1] - uy), (a[0] - ux, a[1] - uy)], fill=255)
        g = Image.new('RGB', (size, size), (0, 0, 0)); solid = Image.new('RGB', (size, size), color)
        g.paste(solid, mask=m)
        if glow:
            h = Image.new('RGB', (size, size), (0, 0, 0)); h.paste(solid, mask=m.filter(ImageFilter.GaussianBlur(glow)).point(lambda v: int(v * .55)))
            g = ImageChops.lighter(g, h)
        return g

    def logo(cold, warm, film=(16, 34, 47), bg=(9, 20, 29), glow=46, bold=0):
        # a sheet of X-ray film; two beams cross and add up where they overlap
        base = Image.new('RGB', (S, S), bg); d = ImageDraw.Draw(base)
        for y in range(S):
            t = y / S; d.line([(0, y), (S, y)], fill=tuple(int(film[i] * (1 - t) + bg[i] * t) for i in range(3)))
        w = 150 + bold
        x = ImageChops.add(beam(S, (232, 792), (792, 232), w, cold, glow), beam(S, (232, 232), (792, 792), w, warm, glow))
        img = ImageChops.add(base, x).convert('RGBA')
        mask = Image.new('L', (S, S), 0); ImageDraw.Draw(mask).rounded_rectangle((36, 36, S - 36, S - 36), 236, fill=255); img.putalpha(mask)
        edge = Image.new('RGBA', (S, S), (0, 0, 0, 0)); ImageDraw.Draw(edge).rounded_rectangle((40, 40, S - 40, S - 40), 232, outline=(150, 190, 208, 70), width=10)
        return Image.alpha_composite(img, edge)

    if phone:  # the launcher cuts its own shape out of the two layers of 108 dp and shows the middle 72 dp
        cold, warm = (104, 150, 172), (255, 162, 48); res = os.path.join(ROOT, 'android', 'res'); os.makedirs(os.path.join(res, 'mipmap-anydpi-v26'), exist_ok=True)
        base = Image.new('RGB', (S, S)); d = ImageDraw.Draw(base)
        for y in range(S): d.line([(0, y), (S, y)], fill=tuple(int((16, 34, 47)[i] * (1 - y / S) + (9, 20, 29)[i] * y / S) for i in range(3)))
        a, b, w = 338, S - 338, 98; whole = ImageChops.add(base, ImageChops.add(beam(S, (a, b), (b, a), w, cold, 34), beam(S, (a, a), (b, b), w, warm, 34))); full = logo(cold, warm)
        for name, k in (('mdpi', 1), ('hdpi', 1.5), ('xhdpi', 2), ('xxhdpi', 3), ('xxxhdpi', 4)):
            o = os.path.join(res, 'mipmap-' + name); os.makedirs(o, exist_ok=True); full.resize((round(48 * k),) * 2, Image.LANCZOS).save(os.path.join(o, 'ic_launcher.png'), optimize=True); whole.resize((round(108 * k),) * 2, Image.LANCZOS).save(os.path.join(o, 'ic_layer.png'), optimize=True)
        return
    cold, warm = (104, 150, 172), (255, 162, 48); full = logo(cold, warm); small = logo(cold, warm, glow=24, bold=40)
    sizes = [256, 128, 64, 48, 40, 32, 24, 20, 16]; frames = [(full if s >= 48 else small).resize((s, s), Image.LANCZOS) for s in sizes]
    frames[0].save(os.path.join(ROOT, 'assets', 'exray.ico'), sizes=[(s, s) for s in sizes], append_images=frames[1:])
    full.resize((512, 512), Image.LANCZOS).save(os.path.join(IMG, 'logo.png'), optimize=True)
    for name, c, w in (('on', (150, 190, 208), (255, 170, 60)), ('off', (96, 116, 128), (96, 116, 128)), ('busy', (96, 116, 128), (255, 170, 60))):
        t = logo(c, w, glow=20, bold=56); fr = [t.resize((s, s), Image.LANCZOS) for s in (64, 48, 32, 24, 20, 16)]
        fr[0].save(os.path.join(IMG, 'tray-%s.ico' % name), sizes=[f.size for f in fr], append_images=fr[1:])


def phone(barlow):
    """The launcher icon and the Latin font of the Android app, which has no Bahnschrift."""
    import shutil
    from fontTools import subset
    icons(True); out = os.path.join(ROOT, 'android', 'web', 'fonts'); os.makedirs(out, exist_ok=True)
    for name, weight in (('Regular', 400), ('Medium', 500), ('SemiBold', 600)):
        o = subset.Options(); o.flavor = 'woff'; o.layout_features = ['kern', 'liga', 'tnum', 'lnum', 'mark', 'ccmp']; f = subset.load_font(os.path.join(barlow, 'Barlow-%s.ttf' % name), o); s = subset.Subsetter(o); s.populate(unicodes=list(range(0x20, 0x17F)) + [0x2013, 0x2014, 0x2018, 0x2019, 0x201C, 0x201D, 0x2022, 0x2026]); s.subset(f)
        d = os.path.join(out, 'barlow-%d.woff' % weight); subset.save_font(f, d, o); print(os.path.basename(d), os.path.getsize(d) // 1024, 'KB')
    shutil.copy(os.path.join(barlow, 'OFL.txt'), os.path.join(out, 'OFL-Barlow.txt'))


def fonts(emoji, vazir, ofl):
    from fontTools import subset
    from fontTools.ttLib import TTFont
    import shutil
    out = os.path.join(ROOT, 'web', 'fonts')

    def sub(src, dst, uni, **kw):
        o = subset.Options(); o.flavor = 'woff'; o.layout_features = ['*']; o.drop_tables += ['DSIG']; o.notdef_outline = True
        for k, v in kw.items(): setattr(o, k, v)
        f = subset.load_font(src, o); s = subset.Subsetter(o); s.populate(unicodes=uni); s.subset(f)
        if 'name' in f and 'emoji' in src.lower(): pass
        subset.save_font(f, dst, o); print(os.path.basename(dst), os.path.getsize(dst) // 1024, 'KB')
    sub(emoji, os.path.join(out, 'flags.woff'), list(range(0x1F1E6, 0x1F200)))
    cp = list(range(0x20, 0x7F)) + [0xA0, 0xAB, 0xB7, 0xBB, 0xD7, 0x200C, 0x200D, 0x200E, 0x200F, 0x2013, 0x2014, 0x2018, 0x2019, 0x201C, 0x201D, 0x2026] + list(range(0x600, 0x700)) + list(range(0xFB50, 0xFBB2))
    sub(vazir, os.path.join(out, 'vazirmatn.woff'), [c for c in cp if c in TTFont(vazir).getBestCmap()])
    shutil.copy(ofl, os.path.join(out, 'OFL-Vazirmatn.txt'))


def world(src):
    data = json.load(open(src, encoding='utf8')); out = {}; mid = {}

    def area(r): return sum(a[0] * b[1] - b[0] * a[1] for a, b in zip(r, r[1:] + r[:1])) / 2

    def simplify(p, tol):  # Douglas-Peucker
        keep = [False] * len(p); keep[0] = keep[-1] = True; st = [(0, len(p) - 1)]
        while st:
            a, b = st.pop(); best, at = tol, -1; (x1, y1), (x2, y2) = p[a], p[b]; dx, dy = x2 - x1, y2 - y1; L = math.hypot(dx, dy)
            for i in range(a + 1, b):
                d = abs(dx * (p[i][1] - y1) - dy * (p[i][0] - x1)) / L if L else math.hypot(p[i][0] - x1, p[i][1] - y1)
                if d > best: best, at = d, i
            if at > 0: keep[at] = True; st += [(a, at), (at, b)]
        return [q for q, k in zip(p, keep) if k]
    for c in data:
        cc = ALPHA.get(int(c['id'])) if str(c.get('id', '')).isdigit() else None; rings = sorted(c['rings'], key=lambda r: -abs(area(r)))
        if not rings: continue
        big = rings[0]; A = area(big)
        if cc:
            if abs(A) > 1e-6:
                cx = sum((a[0] + b[0]) * (a[0] * b[1] - b[0] * a[1]) for a, b in zip(big, big[1:] + big[:1])) / (6 * A); cy = sum((a[1] + b[1]) * (a[0] * b[1] - b[0] * a[1]) for a, b in zip(big, big[1:] + big[:1])) / (6 * A)
            else: cx, cy = big[0]
            mid[cc] = [round(cx, 1), round(cy, 1)]
        rs = []
        for i, r in enumerate(rings):
            if abs(area(r)) < .35 and i: continue
            s = simplify(r, .22)
            if len(s) < 4: continue
            q = [(round(x * 10), round(y * 10)) for x, y in s]; flat = [q[0][0], q[0][1]]
            for a, b in zip(q, q[1:]):
                if a != b: flat += [b[0] - a[0], b[1] - a[1]]
            rs.append(flat)
        if rs: out.setdefault(cc or '-', []).extend(rs)
    # places where the centre of the largest area is not where servers are
    mid.update({'US': [-84, 39.5], 'RU': [38, 55.7], 'CA': [-79, 44], 'FR': [2.4, 47.5], 'NO': [10.7, 60.2], 'SG': [103.8, 1.35], 'HK': [114.2, 22.3], 'MO': [113.5, 22.2], 'AU': [149, -34], 'SE': [17, 59.5], 'FI': [25, 60.8], 'CN': [114, 33], 'BR': [-47, -20]})
    js = 'export const LAND=' + json.dumps(out, separators=(',', ':')) + ';\nexport const PLACE=' + json.dumps(mid, separators=(',', ':')) + ';\n'
    f = os.path.join(ROOT, 'web', 'js', 'world.js'); open(f, 'w', encoding='utf8', newline='\n').write('// Natural Earth 1:50m countries (public domain), simplified. Rings are delta-coded in tenths of a degree.\n' + js)
    print('world.js', os.path.getsize(f) // 1024, 'KB', len(out), 'areas', len(mid), 'places'); print([c['name'] for c in data if not (str(c.get('id', '')).isdigit() and int(c['id']) in ALPHA)])


if __name__ == '__main__': {'icons': icons, 'phone': phone, 'fonts': fonts, 'world': world}[sys.argv[1]](*sys.argv[2:])
