"""Make the vertical Short "You rent a chair and made $40,000. How much self-employment tax do you owe?": a quiz for
hairstylists. Three answers are offered, the viewer gets a moment to pick, and the right one, $5,652 before any income tax,
is explained as the two halves of Social Security and Medicare: on a salon's payroll the salon pays one, and renting a
chair the stylist pays both. Saving 20 percent of every client and paying it quarterly is then shown as the fix. It ends
on the free self-employed tax calculator on argorobots.com. Narrated by the Azure voice, with big captions timed to each
word.

Usage: python stylist_short.py

The figures are the calculator's 2026 federal estimate for a single US filer with $40,000 of profit: $5,651.82 of
self-employment tax, $7,933 to set aside in all, about $1,983 a quarter. Its take is recorded with
`node record_generator.js stylist work/stylist_short/takes`. The finished video goes to work/videos/.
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
WORK = HERE / "work" / "stylist_short"
TAKES = WORK / "takes"
OUT_FILE = HERE / "work" / "videos" / "short_stylist_quiz.mp4"
LINES = [
    ("Hairstylists who rent a chair, quick quiz. After chair rent, you made 40 thousand dollars this year. How much self-employment tax do you owe?", 400),
    ("Is it A, 3,060, B, 4,000, or C, 5,652? Lock in your guess.", 1300),
    ("It's C. 5,652 dollars, and that's before any income tax.", 450),
    ("On a salon's payroll, you paid 7.65 percent, and the salon paid the other half.", 400),
    ("Renting a chair, you're the salon too, so you pay both halves.", 450),
    ("The fix? Save 20 percent of every client for tax, and pay it in 4 quarterly payments, not one big bill.", 450),
    ("There's a free self-employed tax calculator on the Argo Books website,", 200),
    ("so you know exactly what to set aside before April.", 450),
    ("It's linked below.", 0),
]
SCRIPT = " ".join(text for text, _ in LINES)
HOLD_END = 1.8
# Where the track starts, so this Short does not open on the same bars as the others.
MUSIC_FROM = 70.0
VX, VY, VW, VH = short.VIEW
LABEL = (124, 135, 158)
PALE_RED = (254, 226, 226)
PALE_GREEN = (220, 252, 231)
SLATE = (100, 116, 139)
ORANGE = (241, 100, 30)
PINK = (219, 39, 119)
CHROME = (148, 163, 184)
PAPER = (241, 245, 249)
LINE = (203, 213, 225)
WHITE = (255, 255, 255, 255)
GROW = 0.6
ANSWERS = [("A", "$3,060"), ("B", "$4,000"), ("C", "$5,652")]
RIGHT = "C"
DUE = ["Apr 15", "Jun 15", "Sep 15", "Jan 15"]


def load_take(name):
    log = json.loads((TAKES / f"{name}.json").read_text())
    log["path"] = TAKES / f"{name}.mkv"
    return log


def chair(draw, cx, base_y, k=0.72):
    """A pink salon styling chair on a chrome pole and round base, with a headrest, armrests and a footrest."""
    def box(x0, y0, x1, y1):
        return (cx + x0 * k, base_y + y0 * k, cx + x1 * k, base_y + y1 * k)
    pink, chrome = PINK + (255,), CHROME + (255,)
    draw.ellipse(box(-95, -24, 95, 0), fill=SLATE + (255,))
    draw.rectangle(box(-13, -115, 13, -12), fill=chrome)
    draw.rounded_rectangle(box(-62, -66, 62, -50), radius=round(6 * k), fill=chrome)
    draw.rectangle(box(-7, -110, 7, -60), fill=chrome)
    draw.rectangle(box(-7, -352, 7, -320), fill=chrome)
    draw.rounded_rectangle(box(-48, -385, 48, -345), radius=round(16 * k), fill=pink)
    draw.rounded_rectangle(box(-82, -330, 82, -150), radius=round(32 * k), fill=pink)
    draw.rounded_rectangle(box(-100, -160, 100, -105), radius=round(20 * k), fill=pink)
    for side in (-1, 1):
        draw.rectangle(box(min(side * 98, side * 112), -178, max(side * 98, side * 112), -128), fill=chrome)
        draw.rounded_rectangle(box(min(side * 80, side * 132), -205, max(side * 80, side * 132), -175), radius=round(12 * k), fill=chrome)


def quiz_card(base, info_at, option_ats, lock_at, reveal_at):
    """The question, the profit after chair rent, the three answers, a bar that runs down while the viewer picks, and the
    right answer lit green."""
    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        draw.text((540, top + 80), "RENTING A CHAIR?", font=mv.font("Bold", 50), fill=mv.INK + (255,), anchor="ms")
        draw.text((540, top + 145), "SELF-EMPLOYMENT TAX OWED?", font=mv.font("Bold", 46), fill=mv.INK + (255,), anchor="ms")
        chair(draw, 300, top + 450)

        def made(d):
            d.text((520, top + 275), "$40,000", font=mv.font("Bold", 72), fill=ORANGE + (255,), anchor="ls")
            d.text((520, top + 340), "profit after", font=mv.font("SemiBold", 40), fill=LABEL + (255,), anchor="ls")
            d.text((520, top + 390), "chair rent", font=mv.font("SemiBold", 40), fill=LABEL + (255,), anchor="ls")
        qs.appear(out, t, info_at, made)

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
            draw.text((540, top + 840), "C: $5,652, before income tax", font=mv.font("Bold", 46), fill=r.RED + (255,), anchor="ms")
        return out
    return frame


def halves_card(base, payroll_at, you_at, salon_at, chair_at, also_at, both_at):
    """The 15.3 percent drawn as two halves: shared with the salon on its payroll, and both paid by a stylist renting a chair."""
    def half(d, x0, x1, y, fill, text):
        d.rectangle((x0, y, x1, y + 100), fill=fill + (255,))
        d.text(((x0 + x1) / 2, y + 50), text, font=mv.font("Bold", 40), fill=WHITE, anchor="mm")

    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        draw.text((540, top + 70), "WHO PAYS IT", font=mv.font("Bold", 40), fill=LABEL + (255,), anchor="ms")

        def payroll(d):
            d.text((150, top + 170), "On a salon's payroll", font=mv.font("Bold", 46), fill=mv.INK + (255,), anchor="ls")
            d.rounded_rectangle((150, top + 200, 930, top + 300), radius=18, fill=PAPER + (255,))
        qs.appear(out, t, payroll_at, payroll)
        qs.appear(out, t, you_at, lambda d: half(d, 150, 538, top + 200, mv.BLUE, "You 7.65%"))
        qs.appear(out, t, salon_at, lambda d: half(d, 542, 930, top + 200, SLATE, "Salon 7.65%"))

        def renting(d):
            d.text((150, top + 450), "Renting a chair", font=mv.font("Bold", 46), fill=mv.INK + (255,), anchor="ls")
            d.rounded_rectangle((150, top + 480, 930, top + 580), radius=18, fill=PAPER + (255,))
            half(d, 150, 538, top + 480, mv.BLUE, "You 7.65%")
        qs.appear(out, t, chair_at, renting)
        qs.appear(out, t, also_at, lambda d: half(d, 542, 930, top + 480, ORANGE, "You 7.65%"))

        def both(d):
            d.text((540, top + 660), "15.3% in all: $5,652", font=mv.font("Bold", 50), fill=mv.INK + (255,), anchor="ms")
            d.text((540, top + 800), "You pay both halves", font=mv.font("Bold", 64), fill=r.RED + (255,), anchor="ms")
        qs.appear(out, t, both_at, both)
        return out
    return frame


def fix_card(base, save_at, quarter_at, each_at):
    """Every $100 from a client split into $80 to keep and $20 for tax, and the four quarterly due dates."""
    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        draw.text((540, top + 70), "THE FIX", font=mv.font("Bold", 40), fill=LABEL + (255,), anchor="ms")
        draw.text((150, top + 170), "Every $100 from a client", font=mv.font("Bold", 46), fill=mv.INK + (255,), anchor="ls")
        draw.rounded_rectangle((150, top + 200, 930, top + 300), radius=18, fill=qv.GREEN + (255,))
        split = 930 - 156 * r.ease((t - save_at) / GROW)
        draw.text((150 + (split - 150) / 2, top + 250), "$80 yours" if t >= save_at else "$100", font=mv.font("Bold", 44), fill=WHITE, anchor="mm")
        if t >= save_at:
            draw.rounded_rectangle((split, top + 200, 930, top + 300), radius=18, fill=ORANGE + (255,))
            draw.rectangle((split, top + 200, split + 20, top + 300), fill=ORANGE + (255,))
            draw.line((split, top + 200, split, top + 300), fill=WHITE, width=4)

            def tax(d):
                d.text((852, top + 250), "$20 tax", font=mv.font("Bold", 36), fill=WHITE, anchor="mm")
                d.text((540, top + 360), "Enough for both taxes", font=mv.font("SemiBold", 40), fill=LABEL + (255,), anchor="ms")
            qs.appear(out, t, save_at + 0.4, tax)

        def quarterly(d):
            d.text((150, top + 480), "Pay it quarterly", font=mv.font("Bold", 46), fill=mv.INK + (255,), anchor="ls")
        qs.appear(out, t, quarter_at, quarterly)
        for n, due in enumerate(DUE):
            x = 150 + n * 200

            def chip(d, x=x, due=due):
                d.rounded_rectangle((x, top + 510, x + 180, top + 610), radius=18, fill=PAPER + (255,))
                d.text((x + 90, top + 560), due, font=mv.font("Bold", 42), fill=mv.BLUE + (255,), anchor="mm")
            qs.appear(out, t, quarter_at + 0.15 * n, chip)

        def each(d):
            d.text((540, top + 730), "About $1,983 each", font=mv.font("Bold", 62), fill=qv.GREEN + (255,), anchor="ms")
        qs.appear(out, t, each_at, each)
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
    quiz = quiz_card(base, word(0, "40"), [word(1, "A"), word(1, "B"), word(1, "C")], lock_word["end"], line(2))
    halves = halves_card(base, line(3), word(3, "7.65"), word(3, "salon"), line(4), word(4, "salon"), word(4, "both"))
    fix = fix_card(base, word(5, "20"), word(5, "quarterly"), word(5, "payments"))

    def still(at, card, title):
        return {"at": at, "still": lambda age: card(at + age), "title": title}

    return [
        still(0.0, quiz, "Hairstylist quiz"),
        still(line(2) - 0.1, quiz, "The answer"),
        still(line(3) - 0.1, halves, "Who pays it"),
        still(line(5) - 0.1, fix, "The fix"),
        {"at": line(6) - 0.1, "take": "stylist", "from": ("click_income", -0.4), "title": "Free tax calculator",
         "keys": [("click_income", -0.4, 1.3, 1042, 780), ("income_done", 0.0, 1.3, 1042, 780)]},
        {"at": word(6, "website"), "take": "stylist", "from": ("income_done", 0.05), "title": "Know what to set aside",
         "keys": [("income_done", 0.05, 1.3, 2130, 790), ("look_se", 0.0, 1.45, 2130, 730), ("look_total", 0.5, 1.45, 2130, 720)]},
        {"at": line(8) - 0.1, "end": True},
        {"at": total, "stop": True},
    ]


def main():
    WORK.mkdir(parents=True, exist_ok=True)
    inv.prepare(TAKES, "stylist")
    voice_path = WORK / "voice.wav"
    r.write_mono(voice_path, mv.voice_line(inv.spoken(LINES)))
    words = short.phrase_timed_words(short.scripted_words(voice_path, SCRIPT, WORK), voice_path)
    total = max(w["end"] for w in words) + HOLD_END
    chunks = short.balanced_chunks(words, longest_pause=0.6)
    pc.finish(shot_list(words, total, short.background()), chunks, voice_path, WORK, OUT_FILE, MUSIC_FROM,
              load_take=load_take, end_card=inv.end_card_saying("Free calculator linked below"))


if __name__ == "__main__":
    main()
