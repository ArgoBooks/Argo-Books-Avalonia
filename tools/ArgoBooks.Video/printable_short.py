"""Make the vertical Short "Someone buys your $2 printable from an Etsy ad. How much do you keep?": a quiz for Etsy
digital download sellers. Three answers are offered, the viewer gets a moment to pick, and the right one, $1.06, is shown
as the $2 drawn as a column that the listing renewal, the transaction fee, payment processing and the Offsite Ad eat
into. The 45 cents every order pays whatever its price is then set against a $2, $5 and $10 sale, and a bundle of five
files for $8 is shown as the fix. It ends on the free Etsy fee calculator on argorobots.com. Narrated by the Azure voice,
with big captions timed to each word.

Usage: python printable_short.py

The figures are a US shop's: a $0.20 listing renewal on each sale, 6.5% transaction fee, 3% plus $0.25 payment
processing and the 15% Offsite Ads fee of a shop under $10,000 a year. Its take is recorded with
`node record_generator.js printable work/printable_short/takes`. The finished video goes to work/videos/.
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
WORK = HERE / "work" / "printable_short"
TAKES = WORK / "takes"
OUT_FILE = HERE / "work" / "videos" / "short_printable_quiz.mp4"
LINES = [
    ("Printable sellers, quick quiz. Someone buys your 2 dollar printable from an Etsy ad. How much do you keep?", 400),
    ("Is it A, 1 dollar 6, B, 1 dollar 57, or C, 1 dollar 87? Lock in your guess.", 1300),
    ("It's A. Just 1 dollar and 6 cents. Etsy takes almost half.", 450),
    ("20 cents to renew the listing, 13 for the sale, 31 for the payment, and 30 for the ad.", 700),
    ("45 cents of that comes off every order, whatever the price, so cheap files pay the most.", 450),
    ("The fix? Bundle them. 5 files for 8 dollars keeps 5 dollars 59, more than 5 single sales.", 450),
    ("There's a free Etsy fee calculator on the Argo Books website,", 200),
    ("so you know what each sale really keeps.", 450),
    ("It's linked below.", 0),
]
SCRIPT = " ".join(text for text, _ in LINES)
HOLD_END = 1.8
# Where the track starts, so this Short does not open on the same bars as the others.
MUSIC_FROM = 40.0
VX, VY, VW, VH = short.VIEW
LABEL = (124, 135, 158)
PALE_RED = (254, 226, 226)
PALE_GREEN = (220, 252, 231)
PALE_PINK = (252, 231, 243)
SLATE = (100, 116, 139)
ORANGE = (241, 100, 30)
PURPLE = (147, 51, 234)
PINK = (219, 39, 119)
PAPER = (241, 245, 249)
LINE = (203, 213, 225)
WHITE = (255, 255, 255, 255)
GROW = 0.6
ANSWERS = [("A", "$1.06"), ("B", "$1.57"), ("C", "$1.87")]
RIGHT = "A"


def load_take(name):
    log = json.loads((TAKES / f"{name}.json").read_text())
    log["path"] = TAKES / f"{name}.mkv"
    return log


def printable(draw, cx, cy):
    """A printable planner page with a pink header, ruled lines and checkboxes, and a blue download badge on its corner."""
    x0, y0, x1, y1 = cx - 115, cy - 140, cx + 115, cy + 130
    draw.rounded_rectangle((x0 + 10, y0 + 12, x1 + 10, y1 + 12), radius=14, fill=LINE + (255,))
    draw.rounded_rectangle((x0, y0, x1, y1), radius=14, fill=WHITE, outline=LINE + (255,), width=4)
    draw.rounded_rectangle((x0 + 20, y0 + 20, x1 - 20, y0 + 70), radius=10, fill=PALE_PINK + (255,))
    draw.text((cx, y0 + 46), "WEEKLY", font=mv.font("Bold", 28), fill=PINK + (255,), anchor="mm")
    for n in range(4):
        y = y0 + 105 + n * 40
        draw.rounded_rectangle((x0 + 22, y - 11, x0 + 44, y + 11), radius=5, outline=PINK + (255,), width=3)
        draw.line((x0 + 58, y, x1 - 24, y), fill=LINE + (255,), width=4)
    bx, by = x1 - 5, y1 - 5
    draw.ellipse((bx - 48, by - 48, bx + 48, by + 48), fill=mv.BLUE + (255,), outline=WHITE, width=6)
    draw.line((bx, by - 24, bx, by + 14), fill=WHITE, width=9)
    draw.polygon([(bx - 19, by + 2), (bx + 19, by + 2), (bx, by + 24)], fill=WHITE)


def quiz_card(base, info_at, option_ats, lock_at, reveal_at):
    """The question, the ad that brought the buyer, the three answers, a bar that runs down while the viewer picks, and the
    right answer lit green."""
    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        draw.text((540, top + 80), "$2 PRINTABLE ON ETSY", font=mv.font("Bold", 50), fill=mv.INK + (255,), anchor="ms")
        draw.text((540, top + 145), "HOW MUCH DO YOU KEEP?", font=mv.font("Bold", 48), fill=mv.INK + (255,), anchor="ms")
        printable(draw, 300, top + 300)

        def sold(d):
            d.text((520, top + 275), "Etsy ad", font=mv.font("Bold", 72), fill=ORANGE + (255,), anchor="ls")
            d.text((520, top + 340), "found the buyer,", font=mv.font("SemiBold", 40), fill=LABEL + (255,), anchor="ls")
            d.text((520, top + 390), "no shipping", font=mv.font("SemiBold", 40), fill=LABEL + (255,), anchor="ls")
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
            draw.text((540, top + 840), "A: just $1.06", font=mv.font("Bold", 46), fill=r.RED + (255,), anchor="ms")
        return out
    return frame


def split_card(base, listing_at, sale_at, payment_at, ad_at):
    """One $2 sale as a column that the four Etsy fees eat from the bottom, with what is left on top."""
    parts = [("Listing", 0.20, SLATE, listing_at), ("Transaction", 0.13, ORANGE, sale_at),
             ("Processing", 0.31, PURPLE, payment_at), ("Offsite Ad", 0.30, PINK, ad_at)]
    keep_at = ad_at + 0.3
    scale = 620 / 2
    x0, x1 = 150, 370

    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        draw.text((540, top + 70), "WHERE EACH $2 GOES", font=mv.font("Bold", 40), fill=LABEL + (255,), anchor="ms")
        floor = top + 790
        draw.rounded_rectangle((x0, floor - 2 * scale, x1, floor), radius=14, fill=PAPER + (255,))
        draw.text(((x0 + x1) / 2, floor - 2 * scale - 18), "$2.00", font=mv.font("Bold", 44), fill=mv.INK + (255,), anchor="ms")
        y = floor
        for name, amount, fill, at in parts:
            grow = r.ease((t - at) / GROW)
            if grow > 0:
                draw.rectangle((x0, y - amount * scale * grow, x1, y), fill=fill + (255,))
                if y < floor:
                    draw.line((x0, y, x1, y), fill=WHITE, width=4)
            y -= amount * scale
        rest_top = floor - 2 * scale
        if t >= keep_at:
            k = r.ease((t - keep_at) / GROW)
            draw.rectangle((x0, y - (y - rest_top) * k, x1, y), fill=qv.GREEN + (255,))
            draw.line((x0, y, x1, y), fill=WHITE, width=4)

        rows = [(name, f"-${amount:.2f}", fill, at, r.RED) for name, amount, fill, at in parts]
        rows.append(("You keep", "$1.06", qv.GREEN, keep_at, qv.GREEN))
        for n, (name, amount, fill, at, ink) in enumerate(rows):
            row_y = floor - 20 - n * 110
            if t >= at:
                draw.rounded_rectangle((420, row_y - 20, 460, row_y + 20), radius=8, fill=fill + (255,))
                draw.text((480, row_y), name, font=mv.font("SemiBold", 44), fill=mv.INK + (255,), anchor="lm")
                draw.text((950, row_y), amount, font=mv.font("Bold", 50), fill=ink + (255,), anchor="rm")

        def half(d):
            d.rounded_rectangle((410, top + 110, 970, top + 270), radius=24, fill=PALE_RED + (255,))
            d.text((690, top + 185), "47% to Etsy", font=mv.font("Bold", 56), fill=r.RED + (255,), anchor="ms")
            d.text((690, top + 240), "on a $2 sale", font=mv.font("SemiBold", 36), fill=mv.INK + (255,), anchor="ms")
        qs.appear(out, t, keep_at + 0.45, half)
        return out
    return frame


def fixed_card(base, amount_at, rows_at, cheap_at):
    """The 45 cents every order pays, set against a $2, a $5 and a $10 sale as a share of each."""
    sales = [("$2 sale", 2, "23%"), ("$5 sale", 5, "9%"), ("$10 sale", 10, "4.5%")]

    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        draw.text((540, top + 70), "ON EVERY ORDER", font=mv.font("Bold", 40), fill=LABEL + (255,), anchor="ms")

        def amount(d):
            d.text((540, top + 240), "45¢", font=mv.font("Bold", 150), fill=ORANGE + (255,), anchor="ms")
            d.text((540, top + 310), "20¢ listing + 25¢ payment", font=mv.font("SemiBold", 40), fill=LABEL + (255,), anchor="ms")
        qs.appear(out, t, amount_at, amount)

        for n, (name, price, share) in enumerate(sales):
            y = top + 420 + n * 110

            def row(d, y=y, name=name, price=price, share=share):
                d.text((150, y), name, font=mv.font("Bold", 44), fill=mv.INK + (255,), anchor="lm")
                d.rounded_rectangle((370, y - 26, 790, y + 26), radius=12, fill=PAPER + (255,))
                d.rounded_rectangle((370, y - 26, 370 + max(24, 420 * 0.45 / price), y + 26), radius=12, fill=ORANGE + (255,))
                d.text((930, y), share, font=mv.font("Bold", 48), fill=(r.RED if price == 2 else SLATE) + (255,), anchor="rm")
            qs.appear(out, t, rows_at + 0.25 * n, row)

        def cheap(d):
            d.text((540, top + 800), "Cheap files pay the most", font=mv.font("Bold", 60), fill=r.RED + (255,), anchor="ms")
        qs.appear(out, t, cheap_at, cheap)
        return out
    return frame


def bundle_card(base, bundle_at, keep_at, more_at):
    """A single $2 file against a bundle of five for $8, what each order keeps, and what five single sales would keep."""
    rows = [("Files", "1", "5"), ("Sells for", "$2.00", "$8.00"), ("Etsy fees", "$0.94", "$2.41")]

    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        draw.text((540, top + 70), "THE FIX: BUNDLE THEM", font=mv.font("Bold", 40), fill=LABEL + (255,), anchor="ms")
        draw.text((640, top + 160), "Single", font=mv.font("Bold", 44), fill=mv.INK + (255,), anchor="ms")
        if t >= bundle_at:
            draw.text((850, top + 160), "Bundle", font=mv.font("Bold", 44), fill=mv.BLUE + (255,), anchor="ms")
        for n, (name, one, five) in enumerate(rows):
            y = top + 240 + n * 80
            draw.text((150, y), name, font=mv.font("SemiBold", 44), fill=mv.INK + (255,), anchor="lm")
            draw.text((720, y), one, font=mv.font("Bold", 44), fill=SLATE + (255,), anchor="rm")
            if t >= bundle_at + 0.2 * n:
                draw.text((930, y), five, font=mv.font("Bold", 44), fill=mv.BLUE + (255,), anchor="rm")
        draw.line((150, top + 445, 930, top + 445), fill=LINE + (255,), width=4)
        draw.text((150, top + 515), "You keep", font=mv.font("Bold", 48), fill=mv.INK + (255,), anchor="lm")
        draw.text((720, top + 515), "$1.06", font=mv.font("Bold", 52), fill=r.RED + (255,), anchor="rm")

        def keep(d):
            d.rounded_rectangle((750, top + 470, 960, top + 560), radius=20, fill=PALE_GREEN + (255,))
            d.text((930, top + 515), "$5.59", font=mv.font("Bold", 52), fill=qv.GREEN + (255,), anchor="rm")
        qs.appear(out, t, keep_at, keep)

        def more(d):
            d.text((540, top + 660), "5 single sales keep $5.30", font=mv.font("SemiBold", 44), fill=SLATE + (255,), anchor="ms")
            d.text((540, top + 790), "Fees paid once", font=mv.font("Bold", 64), fill=qv.GREEN + (255,), anchor="ms")
        qs.appear(out, t, more_at, more)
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
    split = split_card(base, word(3, "20"), word(3, "13"), word(3, "31"), word(3, "30"))
    fixed = fixed_card(base, word(4, "45"), word(4, "every"), word(4, "cheap"))
    bundle = bundle_card(base, word(5, "bundle"), word(5, "59"), word(5, "more"))

    def still(at, card, title):
        return {"at": at, "still": lambda age: card(at + age), "title": title}

    return [
        still(0.0, quiz, "Printable seller quiz"),
        still(line(2) - 0.1, quiz, "The answer"),
        still(line(3) - 0.1, split, "Where each $2 goes"),
        still(line(4) - 0.1, fixed, "45 cents on every order"),
        still(line(5) - 0.1, bundle, "The fix"),
        {"at": line(6) - 0.1, "take": "printable", "from": ("click_price", -0.5), "title": "Free Etsy fee calculator",
         "keys": [("click_price", -0.5, 1.3, 1056, 560), ("typed", 0.5, 1.3, 2144, 560)]},
        {"at": word(6, "website"), "take": "printable", "from": ("click_ads", -0.5), "title": "What each sale keeps",
         "keys": [("click_ads", -0.5, 1.4, 2144, 600), ("ads_on", 1.0, 1.5, 2144, 560)]},
        {"at": line(8) - 0.1, "end": True},
        {"at": total, "stop": True},
    ]


def main():
    WORK.mkdir(parents=True, exist_ok=True)
    inv.prepare(TAKES, "printable")
    voice_path = WORK / "voice.wav"
    r.write_mono(voice_path, mv.voice_line(inv.spoken(LINES)))
    words = short.phrase_timed_words(short.scripted_words(voice_path, SCRIPT, WORK), voice_path)
    total = max(w["end"] for w in words) + HOLD_END
    chunks = short.balanced_chunks(words, longest_pause=0.6)
    pc.finish(shot_list(words, total, short.background()), chunks, voice_path, WORK, OUT_FILE, MUSIC_FROM,
              load_take=load_take, end_card=inv.end_card_saying("Free calculator linked below"))


if __name__ == "__main__":
    main()
