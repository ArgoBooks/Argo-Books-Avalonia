"""Make the vertical Short "Someone buys your $400 quilt through an Etsy ad. How much does Etsy take?": a quiz for
quilters who sell on Etsy. Three answers are offered, the viewer gets a moment to pick, and the right one, $98.45, is
shown as the $400 drawn as a column that the listing renewal, the transaction fee, payment processing and the Offsite Ad
eat into. The $60 ad fee is then set against every other fee together, and pricing the quilt at $480 is shown as the
fix, since an ad sale at $480 keeps what a $400 sale keeps without one. It ends on the free Etsy fee calculator on
argorobots.com. Narrated by the Azure voice, with big captions timed to each word.

Usage: python quilt_short.py

The figures are a US shop's: a $0.20 listing renewal on each sale, 6.5% transaction fee, 3% plus $0.25 payment
processing and the 15% Offsite Ads fee of a shop under $10,000 a year. Its take is recorded with
`node record_generator.js quilt work/quilt_short/takes`. The finished video goes to work/videos/.
"""
import json
from pathlib import Path

from PIL import ImageDraw

import catches_short as short
import invoice_short as inv
import make_video as mv
import pc_short as pc
import qb_desktop_short as qs
import quickbooks_video as qv
import roundup as r

HERE = Path(__file__).resolve().parent
WORK = HERE / "work" / "quilt_short"
TAKES = WORK / "takes"
OUT_FILE = HERE / "work" / "videos" / "short_quilt_quiz.mp4"
LINES = [
    ("Quilters, quick quiz. Someone buys your 400 dollar quilt through an Etsy ad. How much does Etsy take?", 400),
    ("Is it A, 26 dollars 20, B, 98 dollars 45, or C, 146 dollars 70? Lock in your guess.", 1300),
    ("It's B. 98 dollars 45, almost a quarter of the quilt.", 450),
    ("20 cents to renew the listing, 26 dollars for the sale, 12 dollars 25 for the payment, and 60 for the ad.", 700),
    ("The ad alone is 60 dollars, more than every other fee together.", 450),
    ("The fix? Price for the ad. At 480 dollars, an ad sale keeps what 400 did without it.", 450),
    ("There's a free Etsy fee calculator on the Argo Books website,", 200),
    ("so you know what each sale really keeps.", 450),
    ("It's linked below.", 0),
]
SCRIPT = " ".join(text for text, _ in LINES)
HOLD_END = 1.8
# Where the track starts, so this Short does not open on the same bars as the others.
MUSIC_FROM = 85.0
VX, VY, VW, VH = short.VIEW
LABEL = (124, 135, 158)
PALE_RED = (254, 226, 226)
PALE_GREEN = (220, 252, 231)
SLATE = (100, 116, 139)
ORANGE = (241, 100, 30)
PURPLE = (147, 51, 234)
PINK = (219, 39, 119)
CREAM = (255, 247, 237)
PAPER = (241, 245, 249)
LINE = (203, 213, 225)
WHITE = (255, 255, 255, 255)
GROW = 0.6
ANSWERS = [("A", "$26.20"), ("B", "$98.45"), ("C", "$146.70")]
RIGHT = "B"


def load_take(name):
    log = json.loads((TAKES / f"{name}.json").read_text())
    log["path"] = TAKES / f"{name}.mkv"
    return log


def quilt(draw, cx, cy):
    """A patchwork quilt: a blue binding around four rows of bold and cream squares, each cream one with a small diamond."""
    half, patch = 130, 56
    draw.rounded_rectangle((cx - half + 10, cy - half + 12, cx + half + 10, cy + half + 12), radius=16, fill=LINE + (255,))
    draw.rounded_rectangle((cx - half, cy - half, cx + half, cy + half), radius=16, fill=mv.BLUE + (255,))
    bold = [PINK, ORANGE, PURPLE, mv.BLUE]
    x0, y0 = cx - 2 * patch - 6, cy - 2 * patch - 6
    for row in range(4):
        for col in range(4):
            px, py = x0 + col * (patch + 4), y0 + row * (patch + 4)
            if (row + col) % 2 == 0:
                draw.rectangle((px, py, px + patch, py + patch), fill=bold[(row + col) // 2 % 4] + (255,))
            else:
                draw.rectangle((px, py, px + patch, py + patch), fill=CREAM + (255,))
                m, d = patch / 2, 15
                draw.polygon([(px + m, py + m - d), (px + m + d, py + m), (px + m, py + m + d), (px + m - d, py + m)],
                             fill=bold[(row + col + 1) // 2 % 4] + (255,))
    for n in range(0, 2 * half - 24, 22):
        for a, b in (((cx - half + 12 + n, cy - half + 8), (cx - half + 24 + n, cy - half + 8)),
                     ((cx - half + 12 + n, cy + half - 8), (cx - half + 24 + n, cy + half - 8)),
                     ((cx - half + 8, cy - half + 12 + n), (cx - half + 8, cy - half + 24 + n)),
                     ((cx + half - 8, cy - half + 12 + n), (cx + half - 8, cy - half + 24 + n))):
            draw.line((a, b), fill=WHITE, width=3)


def quiz_card(base, info_at, option_ats, lock_at, reveal_at):
    """The question, the ad that brought the buyer, the three answers, a bar that runs down while the viewer picks, and the
    right answer lit green."""
    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        draw.text((540, top + 80), "$400 QUILT ON ETSY", font=mv.font("Bold", 50), fill=mv.INK + (255,), anchor="ms")
        draw.text((540, top + 145), "HOW MUCH DOES ETSY TAKE?", font=mv.font("Bold", 46), fill=mv.INK + (255,), anchor="ms")
        quilt(draw, 300, top + 300)

        def sold(d):
            d.text((520, top + 275), "Etsy ad", font=mv.font("Bold", 72), fill=ORANGE + (255,), anchor="ls")
            d.text((520, top + 340), "found the buyer,", font=mv.font("SemiBold", 40), fill=LABEL + (255,), anchor="ls")
            d.text((520, top + 390), "US shop", font=mv.font("SemiBold", 40), fill=LABEL + (255,), anchor="ls")
        qs.appear(out, t, info_at, sold)

        for n, ((letter, amount), at) in enumerate(zip(ANSWERS, option_ats)):
            y = top + 480 + n * 110
            right = letter == RIGHT
            if t < at + 0.3:
                draw.rounded_rectangle((150, y, 930, y + 90), radius=22, fill=PAPER + (255,))
                draw.ellipse((170, y + 13, 234, y + 77), fill=LINE + (255,))
                draw.text((202, y + 45), letter, font=mv.font("Bold", 40), fill=WHITE, anchor="mm")
                draw.text((890, y + 45), "?", font=mv.font("Bold", 56), fill=LINE + (255,), anchor="rm")

            def option(d, y=y, letter=letter, amount=amount, right=right):
                fill, ink = PAPER, mv.INK
                if t >= reveal_at:
                    fill, ink = (PALE_GREEN, qv.GREEN) if right else (PALE_RED, r.RED)
                d.rounded_rectangle((150, y, 930, y + 90), radius=22, fill=fill + (255,))
                d.ellipse((170, y + 13, 234, y + 77), fill=(ink if t >= reveal_at else mv.BLUE) + (255,))
                d.text((202, y + 45), letter, font=mv.font("Bold", 40), fill=WHITE, anchor="mm")
                d.text((890, y + 45), amount, font=mv.font("Bold", 56), fill=ink + (255,), anchor="rm")
            qs.appear(out, t, at, option)

        if lock_at <= t < reveal_at:
            left = 1 - (t - lock_at) / max(0.1, reveal_at - lock_at)
            draw.rounded_rectangle((150, top + 815, 930, top + 835), radius=10, fill=(226, 232, 240, 255))
            draw.rounded_rectangle((150, top + 815, 150 + max(20, 780 * left), top + 835), radius=10, fill=mv.BLUE + (255,))
        elif t >= reveal_at:
            draw.text((540, top + 840), "B: $98.45 to Etsy", font=mv.font("Bold", 46), fill=r.RED + (255,), anchor="ms")
        return out
    return frame


def split_card(base, listing_at, sale_at, payment_at, ad_at):
    """One $400 sale as a column that the four Etsy fees eat from the bottom, with what is left on top."""
    parts = [("Listing", 0.20, SLATE, listing_at), ("Transaction", 26.00, ORANGE, sale_at),
             ("Processing", 12.25, PURPLE, payment_at), ("Offsite Ad", 60.00, PINK, ad_at)]
    keep_at = ad_at + 0.3
    scale = 620 / 400
    x0, x1 = 150, 370

    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        draw.text((540, top + 70), "WHERE THE $400 GOES", font=mv.font("Bold", 40), fill=LABEL + (255,), anchor="ms")
        floor = top + 790
        draw.rounded_rectangle((x0, floor - 400 * scale, x1, floor), radius=14, fill=PAPER + (255,))
        draw.text(((x0 + x1) / 2, floor - 400 * scale - 18), "$400", font=mv.font("Bold", 44), fill=mv.INK + (255,), anchor="ms")
        y = floor
        for name, amount, fill, at in parts:
            grow = r.ease((t - at) / GROW)
            if grow > 0:
                draw.rectangle((x0, y - amount * scale * grow, x1, y), fill=fill + (255,))
                if y < floor:
                    draw.line((x0, y, x1, y), fill=WHITE, width=4)
            y -= amount * scale
        rest_top = floor - 400 * scale
        if t >= keep_at:
            k = r.ease((t - keep_at) / GROW)
            draw.rectangle((x0, y - (y - rest_top) * k, x1, y), fill=qv.GREEN + (255,))
            draw.line((x0, y, x1, y), fill=WHITE, width=4)

        rows = [(name, f"-${amount:.2f}", fill, at, r.RED) for name, amount, fill, at in parts]
        rows.append(("You keep", "$301.55", qv.GREEN, keep_at, qv.GREEN))
        for n, (name, amount, fill, at, ink) in enumerate(rows):
            row_y = floor - 20 - n * 110
            if t >= at:
                draw.rounded_rectangle((420, row_y - 20, 460, row_y + 20), radius=8, fill=fill + (255,))
                draw.text((480, row_y), name, font=mv.font("SemiBold", 44), fill=mv.INK + (255,), anchor="lm")
                draw.text((950, row_y), amount, font=mv.font("Bold", 50), fill=ink + (255,), anchor="rm")

        def total(d):
            d.rounded_rectangle((410, top + 110, 970, top + 270), radius=24, fill=PALE_RED + (255,))
            d.text((690, top + 185), "$98.45 to Etsy", font=mv.font("Bold", 56), fill=r.RED + (255,), anchor="ms")
            d.text((690, top + 240), "almost a quarter of it", font=mv.font("SemiBold", 36), fill=mv.INK + (255,), anchor="ms")
        qs.appear(out, t, keep_at + 0.45, total)
        return out
    return frame


def ad_card(base, amount_at, bars_at, more_at):
    """The $60 ad fee, then a bar for it set against a bar for every other fee together."""
    bars = [("Offsite Ad", 60.00, PINK, "$60.00"), ("Every other fee", 38.45, SLATE, "$38.45")]

    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        draw.text((540, top + 70), "THE AD ALONE", font=mv.font("Bold", 40), fill=LABEL + (255,), anchor="ms")

        def amount(d):
            d.text((540, top + 240), "$60", font=mv.font("Bold", 150), fill=PINK + (255,), anchor="ms")
            d.text((540, top + 310), "15% of the whole order", font=mv.font("SemiBold", 40), fill=LABEL + (255,), anchor="ms")
        qs.appear(out, t, amount_at, amount)

        for n, (name, value, fill, text) in enumerate(bars):
            y = top + 420 + n * 150
            at = bars_at + 0.3 * n

            def bar(d, y=y, name=name, value=value, fill=fill, text=text, at=at):
                d.text((150, y), name, font=mv.font("Bold", 44), fill=mv.INK + (255,), anchor="lm")
                d.text((930, y), text, font=mv.font("Bold", 48), fill=fill + (255,), anchor="rm")
                d.rounded_rectangle((150, y + 40, 930, y + 90), radius=14, fill=PAPER + (255,))
                width = 780 * value / 60 * r.ease((t - at) / GROW)
                if width > 0:
                    d.rounded_rectangle((150, y + 40, 150 + max(28, width), y + 90), radius=14, fill=fill + (255,))
            qs.appear(out, t, at, bar)

        def more(d):
            d.text((540, top + 800), "More than the rest together", font=mv.font("Bold", 54), fill=r.RED + (255,), anchor="ms")
        qs.appear(out, t, more_at, more)
        return out
    return frame


def fix_card(base, ad_at, keep_at, same_at):
    """A $400 sale with no ad against a $480 sale through an ad, the fees on each, and the same amount kept."""
    rows = [("Price", "$400", "$480"), ("Etsy fees", "$38.45", "$118.05")]

    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        draw.text((540, top + 70), "THE FIX: PRICE FOR THE AD", font=mv.font("Bold", 40), fill=LABEL + (255,), anchor="ms")
        draw.text((630, top + 160), "No ad", font=mv.font("Bold", 44), fill=mv.INK + (255,), anchor="ms")
        if t >= ad_at:
            draw.text((850, top + 160), "Ad sale", font=mv.font("Bold", 44), fill=PINK + (255,), anchor="ms")
        for n, (name, plain, ad) in enumerate(rows):
            y = top + 240 + n * 80
            draw.text((150, y), name, font=mv.font("SemiBold", 44), fill=mv.INK + (255,), anchor="lm")
            draw.text((720, y), plain, font=mv.font("Bold", 44), fill=SLATE + (255,), anchor="rm")
            if t >= ad_at + 0.2 * n:
                draw.text((930, y), ad, font=mv.font("Bold", 44), fill=PINK + (255,), anchor="rm")
        draw.line((150, top + 365, 930, top + 365), fill=LINE + (255,), width=4)
        draw.text((150, top + 435), "You keep", font=mv.font("Bold", 48), fill=mv.INK + (255,), anchor="lm")

        def keep(d):
            d.text((720, top + 435), "$361.55", font=mv.font("Bold", 46), fill=qv.GREEN + (255,), anchor="rm")
            d.rounded_rectangle((745, top + 390, 960, top + 480), radius=20, fill=PALE_GREEN + (255,))
            d.text((935, top + 435), "$361.95", font=mv.font("Bold", 46), fill=qv.GREEN + (255,), anchor="rm")
        qs.appear(out, t, keep_at, keep)

        def same(d):
            d.text((540, top + 640), "Same pay, ad or not", font=mv.font("Bold", 64), fill=qv.GREEN + (255,), anchor="ms")
            d.text((540, top + 720), "Under $10K a year? You can turn ads off", font=mv.font("SemiBold", 40), fill=SLATE + (255,), anchor="ms")
        qs.appear(out, t, same_at, same)
        return out
    return frame


def shot_list(words, total, base):
    starts, n = [], 0
    for text, _ in LINES:
        starts.append(n)
        n += len(text.split())

    def line(k):
        return words[starts[k]]["at"]

    def word(k, text, nth=1):
        last = starts[k + 1] if k + 1 < len(starts) else len(words)
        found = [w["at"] for w in words[starts[k]:last] if w["text"].strip(".,?:").replace(",", "").lower() == text.lower()]
        return found[nth - 1]

    lock_word = [w for w in words[starts[1]:starts[2]] if w["text"].strip(".,?:").lower() == "guess"][0]
    quiz = quiz_card(base, word(0, "ad"), [word(1, "A"), word(1, "B"), word(1, "C")], lock_word["end"], line(2))
    split = split_card(base, word(3, "20"), word(3, "26"), word(3, "12"), word(3, "60"))
    ad = ad_card(base, word(4, "60"), word(4, "more"), word(4, "together"))
    fix = fix_card(base, word(5, "480"), word(5, "keeps"), word(5, "without"))

    def still(at, card, title):
        return {"at": at, "still": lambda age: card(at + age), "title": title}

    return [
        still(0.0, quiz, "Quilter quiz"),
        still(line(2) - 0.1, quiz, "The answer"),
        still(line(3) - 0.1, split, "Where the $400 goes"),
        still(line(4) - 0.1, ad, "The ad alone"),
        still(line(5) - 0.1, fix, "The fix"),
        {"at": line(6) - 0.1, "take": "quilt", "from": ("click_price", -0.4), "title": "Free Etsy fee calculator",
         "keys": [("click_price", -0.4, 1.3, 1056, 560), ("typed", 0.5, 1.3, 2144, 560)]},
        {"at": word(6, "website"), "take": "quilt", "from": ("click_again", -0.3), "title": "Priced for the ad",
         "keys": [("click_again", -0.3, 1.3, 1056, 560), ("retyped", 0.5, 1.3, 2144, 560)]},
        {"at": line(8) - 0.1, "end": True},
        {"at": total, "stop": True},
    ]


def main():
    WORK.mkdir(parents=True, exist_ok=True)
    inv.prepare(TAKES, "quilt")
    voice_path = WORK / "voice.wav"
    r.write_mono(voice_path, mv.voice_line(inv.spoken(LINES)))
    words = short.phrase_timed_words(short.scripted_words(voice_path, SCRIPT, WORK), voice_path)
    total = max(w["end"] for w in words) + HOLD_END
    chunks = short.balanced_chunks(words, longest_pause=0.6)
    pc.finish(shot_list(words, total, short.background()), chunks, voice_path, WORK, OUT_FILE, MUSIC_FROM,
              load_take=load_take, end_card=inv.end_card_saying("Free calculator linked below"))


if __name__ == "__main__":
    main()
