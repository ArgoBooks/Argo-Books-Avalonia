"""Make the vertical Short "You pay 8 staff with Wagepoint. What does it cost a year?": a quiz for café owners in Canada.
Three answers are offered, the viewer gets a moment to pick, and the right one, $1,056, is shown as Wagepoint's Core plan
billed for 8 people and then for 10. A flat-rate plan is then set beside it at 8, 10 and 20 staff, with what Argo Books
works out and what the owner still files and pays. It ends on the free payroll cost calculator on argorobots.com. Narrated
by the Azure voice, with big captions timed to each word.

Usage: python payroll_short.py

Wagepoint Core is $40 a month plus $6 for each person paid, and Premium with payroll is $30 a month, all in CAD. Its take is
recorded with `node record_generator.js payroll work/payroll_short/takes`. The finished video goes to work/videos/.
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
WORK = HERE / "work" / "payroll_short"
TAKES = WORK / "takes"
OUT_FILE = HERE / "work" / "videos" / "short_payroll_quiz.mp4"
LINES = [
    ("Café owners in Canada, quick quiz. You pay 8 staff with Wagepoint. What does your payroll software cost a year?", 400),
    ("A, 480 dollars, B, 1,056 dollars, or C, 720 dollars? Lock in your guess.", 1300),
    ("It's B. 1,056 dollars a year.", 350),
    ("Wagepoint Core is 40 dollars a month, plus 6 a person. 8 staff makes it 88 a month.", 400),
    ("Hire 2 more and it's 1,200 a year.", 350),
    ("The fix? A flat-rate plan that costs the same for 8 staff or 20.", 300),
    ("Argo Books Premium with payroll is 30 dollars a month. That's 360 a year.", 400),
    ("It works out pay, deductions, remittances, T4s and records of employment. You file and pay.", 400),
    ("There's a free payroll cost calculator on the Argo Books website,", 200),
    ("so you can check your own bill.", 450),
    ("It's linked below.", 0),
]
SCRIPT = " ".join(text for text, _ in LINES)
HOLD_END = 1.8
# Where the track starts, so this Short does not open on the same bars as the others.
MUSIC_FROM = 135.0
VX, VY, VW, VH = short.VIEW
LABEL = (124, 135, 158)
PALE_RED = (254, 226, 226)
PALE_GREEN = (220, 252, 231)
PALE_BLUE = (219, 234, 254)
SLATE = (100, 116, 139)
ORANGE = (241, 100, 30)
BROWN = (146, 94, 60)
PAPER = (241, 245, 249)
WHITE = (255, 255, 255, 255)
GROW = 0.6
ANSWERS = [("A", "$480"), ("B", "$1,056"), ("C", "$720")]
RIGHT = "B"


def load_take(name):
    log = json.loads((TAKES / f"{name}.json").read_text())
    log["path"] = TAKES / f"{name}.mkv"
    return log


def cup(draw, cx, base_y):
    """A coffee cup on its saucer, with steam rising."""
    draw.ellipse((cx - 150, base_y - 30, cx + 150, base_y + 10), fill=PALE_BLUE + (255,))
    draw.ellipse((cx + 60, base_y - 165, cx + 160, base_y - 75), outline=BROWN + (255,), width=18)
    draw.rounded_rectangle((cx - 110, base_y - 200, cx + 110, base_y - 15), radius=40, fill=BROWN + (255,))
    draw.rectangle((cx - 110, base_y - 200, cx + 110, base_y - 150), fill=BROWN + (255,))
    draw.ellipse((cx - 110, base_y - 222, cx + 110, base_y - 178), fill=(111, 70, 43, 255))
    for x in (cx - 50, cx, cx + 50):
        for k in range(2):
            y = base_y - 232 - k * 32
            side = 1 if k % 2 == 0 else -1
            draw.arc((x - 18 + side * 6, y - 30, x + 18 + side * 6, y), 90 if side > 0 else 270, 270 if side > 0 else 90,
                     fill=LABEL + (255,), width=7)


def person(draw, cx, cy, fill):
    """One member of staff: a head and shoulders."""
    draw.ellipse((cx - 17, cy - 48, cx + 17, cy - 14), fill=fill + (255,))
    draw.rounded_rectangle((cx - 28, cy - 8, cx + 28, cy + 36), radius=22, fill=fill + (255,))


def quiz_card(base, info_at, option_ats, lock_at, reveal_at):
    """The question, the 8 staff, the three answers, a bar that runs down while the viewer picks, and the right answer lit."""
    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        draw.text((540, top + 80), "YOU PAY 8 STAFF.", font=mv.font("Bold", 50), fill=mv.INK + (255,), anchor="ms")
        draw.text((540, top + 145), "WHAT DOES PAYROLL COST?", font=mv.font("Bold", 48), fill=mv.INK + (255,), anchor="ms")
        cup(draw, 290, top + 455)

        def staff(d):
            d.text((500, top + 275), "8 staff", font=mv.font("Bold", 72), fill=ORANGE + (255,), anchor="ls")
            d.text((500, top + 340), "paid with Wagepoint,", font=mv.font("SemiBold", 40), fill=LABEL + (255,), anchor="ls")
            d.text((500, top + 390), "a year, in CAD", font=mv.font("SemiBold", 40), fill=LABEL + (255,), anchor="ls")
        qs.appear(out, t, info_at, staff)

        for n, ((letter, amount), at) in enumerate(zip(ANSWERS, option_ats)):
            y = top + 480 + n * 110
            right = letter == RIGHT
            if t < at + 0.3:
                draw.rounded_rectangle((150, y, 930, y + 90), radius=22, fill=PAPER + (255,))
                draw.ellipse((170, y + 13, 234, y + 77), fill=(203, 213, 225, 255))
                draw.text((202, y + 45), letter, font=mv.font("Bold", 40), fill=WHITE, anchor="mm")
                draw.text((890, y + 45), "?", font=mv.font("Bold", 56), fill=(203, 213, 225, 255), anchor="rm")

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
            draw.text((540, top + 840), "B: $1,056 a year", font=mv.font("Bold", 46), fill=r.RED + (255,), anchor="ms")
        return out
    return frame


def bill_card(base, base_at, per_at, month_at, hire_at):
    """Wagepoint Core's bill: the base fee, $6 for each of the 8 people, the month and the year, then 2 more people hired."""
    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        draw.text((540, top + 70), "WAGEPOINT CORE, EACH MONTH", font=mv.font("Bold", 40), fill=LABEL + (255,), anchor="ms")
        hired = t >= hire_at
        staff = 10 if hired else 8

        def fee(d):
            d.text((150, top + 165), "Base fee", font=mv.font("SemiBold", 50), fill=mv.INK + (255,), anchor="lm")
            d.text((930, top + 165), "$40", font=mv.font("Bold", 56), fill=SLATE + (255,), anchor="rm")
        qs.appear(out, t, base_at, fee)

        def people(d):
            d.text((150, top + 265), f"$6 × {staff} staff", font=mv.font("SemiBold", 50), fill=mv.INK + (255,), anchor="lm")
            d.text((930, top + 265), f"${6 * staff}", font=mv.font("Bold", 56), fill=(ORANGE if hired else SLATE) + (255,), anchor="rm")
            for n in range(8):
                person(d, 185 + n * 72, top + 370, SLATE)
        qs.appear(out, t, per_at, people)
        for n in range(2):
            qs.appear(out, t, hire_at + 0.15 * n, lambda d, n=n: person(d, 185 + (8 + n) * 72, top + 370, ORANGE))
        draw.line((150, top + 450, 930, top + 450), fill=(203, 213, 225, 255), width=4)

        def month(d):
            d.text((150, top + 530), "A month", font=mv.font("Bold", 54), fill=mv.INK + (255,), anchor="lm")
            d.text((930, top + 530), "$100" if hired else "$88", font=mv.font("Bold", 64), fill=r.RED + (255,), anchor="rm")
        qs.appear(out, t, month_at, month)

        def year(d):
            d.rounded_rectangle((130, top + 610, 950, top + 830), radius=26, fill=PALE_RED + (255,))
            d.text((540, top + 675), "A year", font=mv.font("SemiBold", 48), fill=mv.INK + (255,), anchor="ms")
            d.text((540, top + 800), "$1,200" if hired else "$1,056", font=mv.font("Bold", 120), fill=r.RED + (255,), anchor="ms")
        qs.appear(out, t, month_at + 0.5, year)
        return out
    return frame


def flat_card(base, start, argo_at, year_at):
    """A year of payroll software at 8, 10 and 20 staff: Wagepoint's bill growing with each hire, and the flat $360 beside it."""
    groups = [("8 staff", 1056), ("10 staff", 1200), ("20 staff", 1920)]
    scale = 760 / 1920

    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        draw.text((540, top + 70), "PAYROLL SOFTWARE, A YEAR", font=mv.font("Bold", 40), fill=LABEL + (255,), anchor="ms")
        draw.rounded_rectangle((150, top + 112, 186, top + 148), radius=8, fill=SLATE + (255,))
        draw.text((202, top + 130), "Wagepoint", font=mv.font("SemiBold", 38), fill=mv.INK + (255,), anchor="lm")
        if t >= argo_at:
            draw.rounded_rectangle((540, top + 112, 576, top + 148), radius=8, fill=mv.BLUE + (255,))
            draw.text((592, top + 130), "Flat $30/month", font=mv.font("SemiBold", 38), fill=mv.INK + (255,), anchor="lm")
        for n, (name, cost) in enumerate(groups):
            y = top + 230 + n * 200
            at = start + 0.35 * n
            if t < at:
                continue
            k = r.ease((t - at) / GROW)
            draw.text((150, y), name, font=mv.font("Bold", 44), fill=mv.INK + (255,), anchor="ls")
            width = max(40, cost * scale * k)
            draw.rounded_rectangle((150, y + 15, 150 + width, y + 70), radius=14, fill=SLATE + (255,))
            if k > 0.6:
                draw.text((150 + width - 20, y + 43), f"${cost:,}", font=mv.font("Bold", 40), fill=WHITE, anchor="rm")
            if t >= argo_at + 0.2 * n:
                a = r.ease((t - argo_at - 0.2 * n) / GROW)
                flat = max(30, 360 * scale * a)
                ink = qv.GREEN if t >= year_at else mv.BLUE
                draw.rounded_rectangle((150, y + 80, 150 + flat, y + 135), radius=14, fill=mv.BLUE + (255,))
                draw.text((150 + flat + 20, y + 108), "$360", font=mv.font("Bold", 44), fill=ink + (255,), anchor="lm")

        def same(d):
            d.text((540, top + 835), "Same $360 at any size", font=mv.font("Bold", 60), fill=qv.GREEN + (255,), anchor="ms")
        qs.appear(out, t, year_at, same)
        return out
    return frame


def covers_card(base, item_ats, you_at):
    """What Argo Books works out, ticked off as the voice names them, and what the owner still does."""
    items = ["Pay", "Deductions", "Remittances", "T4s", "Records of employment"]

    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        draw.text((540, top + 70), "ARGO BOOKS WORKS OUT", font=mv.font("Bold", 40), fill=LABEL + (255,), anchor="ms")
        for n, (name, at) in enumerate(zip(items, item_ats)):
            y = top + 160 + n * 100

            def tick(d, y=y, name=name):
                d.ellipse((150, y - 36, 222, y + 36), fill=qv.GREEN + (255,))
                d.line([(168, y + 2), (182, y + 16), (206, y - 14)], fill=WHITE, width=9, joint="curve")
                d.text((250, y), name, font=mv.font("Bold", 56), fill=mv.INK + (255,), anchor="lm")
            qs.appear(out, t, at, tick)

        def you(d):
            d.rounded_rectangle((130, top + 650, 950, top + 820), radius=26, fill=PAPER + (255,))
            d.text((540, top + 712), "You still", font=mv.font("SemiBold", 44), fill=SLATE + (255,), anchor="ms")
            d.text((540, top + 790), "file and pay", font=mv.font("Bold", 66), fill=mv.INK + (255,), anchor="ms")
        qs.appear(out, t, you_at, you)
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
    quiz = quiz_card(base, word(0, "8"), [word(1, "A"), word(1, "B"), word(1, "C")], lock_word["end"], line(2))
    bill = bill_card(base, word(3, "40"), word(3, "6"), word(3, "88"), word(4, "2"))
    flat = flat_card(base, word(5, "same"), word(6, "30"), word(6, "360"))
    covers = covers_card(base, [word(7, "pay"), word(7, "deductions"), word(7, "remittances"), word(7, "T4s"), word(7, "records")], word(7, "file"))

    def still(at, card, title):
        return {"at": at, "still": lambda age: card(at + age), "title": title}

    return [
        still(0.0, quiz, "Café payroll quiz"),
        still(line(2) - 0.1, quiz, "The answer"),
        still(line(3) - 0.1, bill, "Where the $1,056 comes from"),
        still(line(5) - 0.1, flat, "The fix"),
        still(line(7) - 0.1, covers, "What it does"),
        {"at": line(8) - 0.1, "take": "payroll", "from": ("typed", 0.0), "title": "Free payroll cost calculator",
         "keys": [("typed", 0.0, 1.25, 640, 620), ("look_wagepoint", 0.0, 1.25, 640, 720), ("look_argo", 0.0, 1.25, 640, 700)]},
        {"at": word(8, "website"), "take": "payroll", "from": ("look_argo", 0.1), "title": "Check your own bill",
         "keys": [("look_argo", 0.1, 1.25, 640, 700), ("look_argo", 3.0, 1.25, 640, 680)]},
        {"at": line(10) - 0.1, "end": True},
        {"at": total, "stop": True},
    ]


def write_captions(path, chunks):
    """The captions as an .srt file, one block for each caption shown on screen, for uploading alongside the Short."""
    def stamp(seconds):
        ms = int(round(seconds * 1000))
        return f"{ms // 3600000:02}:{ms // 60000 % 60:02}:{ms // 1000 % 60:02},{ms % 1000:03}"
    ends = [min(c[-1]["end"] + 0.2, after[0]["at"]) for c, after in zip(chunks, chunks[1:])] + [chunks[-1][-1]["end"] + 0.2]
    blocks = [f"{n}\n{stamp(c[0]['at'])} --> {stamp(end)}\n{' '.join(w['text'] for w in c)}\n"
              for n, (c, end) in enumerate(zip(chunks, ends), 1)]
    path.write_text("\n".join(blocks), encoding="utf-8")


def main():
    WORK.mkdir(parents=True, exist_ok=True)
    inv.prepare(TAKES, "payroll")
    voice_path = WORK / "voice.wav"
    r.write_mono(voice_path, mv.voice_line(inv.spoken(LINES)))
    words = short.phrase_timed_words(short.scripted_words(voice_path, SCRIPT, WORK), voice_path)
    total = max(w["end"] for w in words) + HOLD_END
    chunks = short.balanced_chunks(words, longest_pause=0.6)
    pc.finish(shot_list(words, total, short.background()), chunks, voice_path, WORK, OUT_FILE, MUSIC_FROM,
              load_take=load_take, end_card=inv.end_card_saying("Free calculator linked below"))
    write_captions(OUT_FILE.with_suffix(".srt"), chunks)


if __name__ == "__main__":
    main()
