"""Make the vertical Short "You forget one employee's T4. What can the CRA charge?": a quiz for plumbers in Canada. Three
answers are offered, the viewer gets a moment to pick, and the right one, up to $2,600, is shown as the flat $100 for filing
late beside the $25 a day for the employee's copy, counted up over 100 days to $2,500. Then the 2026 deadline moving to
Monday, March 1, 2027, and the fix: Year end in Argo Books making the slip and the CRA's file. Narrated by the Azure voice,
with big captions timed to each word.

Usage: python t4_quiz_short.py

The penalties are the CRA's (sources in t4_sources.txt). The app's take is t4_video.py's `yearend`, in work/t4/takes. The
finished video goes to work/videos/.
"""
import json
from pathlib import Path

from PIL import Image, ImageDraw

import catches_short as short
import invoice_short as inv
import make_video as mv
import payroll_short as ps
import pc_short as pc
import qb_desktop_short as qs
import quickbooks_video as qv
import roundup as r

HERE = Path(__file__).resolve().parent
WORK = HERE / "work" / "t4_quiz_short"
TAKES = HERE / "work" / "t4" / "takes"
OUT_FILE = HERE / "work" / "videos" / "short_t4_late_quiz.mp4"
LINES = [
    ("Plumbers in Canada, quick quiz. You have one employee, and you forget their T4.", 400),
    ("It goes out 100 days late. What can the CRA charge you?", 400),
    ("A, 100 dollars, B, 600 dollars, or C, 2,600 dollars? Lock in your guess.", 1300),
    ("It's C. Up to 2,600 dollars.", 350),
    ("Filing it late with the CRA is a flat 100 dollars.", 250),
    ("But a late copy for your employee is 25 dollars a day. After 100 days, that's 2,500.", 400),
    ("And this year, both are due March 1st, because February 28th is a Sunday.", 400),
    ("The fix? Argo Books makes the T4 from your pay runs.", 250),
    ("Download the slips, then export the file for the CRA.", 350),
    ("Payroll is in Premium, with a 14-day free trial.", 300),
    ("Argo Books is linked below.", 0),
]
SCRIPT = " ".join(text for text, _ in LINES)
HOLD_END = 1.8
# Where the track starts, so this Short does not open on the same bars as the others.
MUSIC_FROM = 95.0
VX, VY, VW, VH = short.VIEW
LABEL, PALE_RED, PALE_GREEN, SLATE, ORANGE, PAPER, WHITE = ps.LABEL, ps.PALE_RED, ps.PALE_GREEN, ps.SLATE, ps.ORANGE, ps.PAPER, ps.WHITE
ANSWERS = [("A", "$100"), ("B", "$600"), ("C", "$2,600")]
RIGHT = "C"


def load_take(name):
    log = json.loads((TAKES / f"{name}.json").read_text())
    log["path"] = TAKES / f"{name}.mkv"
    return log


def late_slip(frame, cx, base_y):
    """A T4 slip with a red LATE stamp across it."""
    draw = ImageDraw.Draw(frame)
    draw.rounded_rectangle((cx - 140, base_y - 280, cx + 140, base_y), radius=16, fill=WHITE, outline=(203, 213, 225, 255), width=4)
    draw.text((cx - 105, base_y - 215), "T4", font=mv.font("Bold", 58), fill=mv.BLUE + (255,), anchor="ls")
    draw.text((cx + 105, base_y - 215), "2026", font=mv.font("Bold", 32), fill=mv.INK + (255,), anchor="rs")
    for n in range(4):
        y = base_y - 170 + n * 40
        draw.line((cx - 115, y, cx + (60 if n % 2 else 115), y), fill=(203, 213, 225, 255), width=8)
    stamp = Image.new("RGBA", (300, 110), (0, 0, 0, 0))
    s = ImageDraw.Draw(stamp)
    s.rounded_rectangle((6, 6, 294, 104), radius=14, outline=r.RED + (255,), width=8)
    s.text((150, 57), "LATE", font=mv.font("Bold", 64), fill=r.RED + (255,), anchor="mm")
    stamp = stamp.rotate(18, expand=True, resample=Image.BICUBIC)
    frame.alpha_composite(stamp, (cx - stamp.width // 2, base_y - 120 - stamp.height // 2))


def quiz_card(base, info_at, option_ats, lock_at, reveal_at):
    """The question, the one employee and the 100 days, the three answers, a bar that runs down while the viewer picks, and
    the right answer lit."""
    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        draw.text((540, top + 80), "YOUR T4 IS 100 DAYS LATE.", font=mv.font("Bold", 50), fill=mv.INK + (255,), anchor="ms")
        draw.text((540, top + 145), "WHAT CAN THE CRA CHARGE?", font=mv.font("Bold", 48), fill=mv.INK + (255,), anchor="ms")
        late_slip(out, 290, top + 465)

        def info(d):
            d.text((500, top + 275), "1 employee", font=mv.font("Bold", 66), fill=ORANGE + (255,), anchor="ls")
            d.text((500, top + 340), "T4: the slip of", font=mv.font("SemiBold", 38), fill=LABEL + (255,), anchor="ls")
            d.text((500, top + 388), "their pay and", font=mv.font("SemiBold", 38), fill=LABEL + (255,), anchor="ls")
            d.text((500, top + 436), "deductions", font=mv.font("SemiBold", 38), fill=LABEL + (255,), anchor="ls")
        qs.appear(out, t, info_at, info)

        for n, ((letter, amount), at) in enumerate(zip(ANSWERS, option_ats)):
            y = top + 490 + n * 105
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
            draw.text((540, top + 845), "C: up to $2,600", font=mv.font("Bold", 50), fill=r.RED + (255,), anchor="ms")
        return out
    return frame


def penalty_card(base, cra_at, copy_at, count_from, count_to):
    """The two penalties as bars on one scale: the flat $100 for filing late, and the employee's copy at $25 a day, its bar
    and day count running up to $2,500 over 100 days, then the two added up."""
    scale = 540 / 2500

    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        draw.text((540, top + 70), "ONE SLIP, 100 DAYS LATE", font=mv.font("Bold", 40), fill=LABEL + (255,), anchor="ms")

        def cra(d):
            d.text((150, top + 170), "Filed late with the CRA", font=mv.font("SemiBold", 44), fill=mv.INK + (255,), anchor="ls")
            d.text((150, top + 215), "1 to 5 slips: flat", font=mv.font("Regular", 36), fill=LABEL + (255,), anchor="ls")
            d.rounded_rectangle((150, top + 240, 150 + max(40, 100 * scale), top + 310), radius=14, fill=SLATE + (255,))
            d.text((150 + 100 * scale + 50, top + 275), "$100", font=mv.font("Bold", 56), fill=r.RED + (255,), anchor="lm")
        qs.appear(out, t, cra_at, cra)

        if t >= copy_at:
            days = round(100 * r.ease((t - count_from) / max(0.1, count_to - count_from))) if t >= count_from else 0
            amount = 25 * days
            draw.text((150, top + 420), "Employee's copy late", font=mv.font("SemiBold", 44), fill=mv.INK + (255,), anchor="ls")
            draw.text((150, top + 465), f"$25 a day: day {days}", font=mv.font("Regular", 36), fill=LABEL + (255,), anchor="ls")
            width = max(40, amount * scale)
            draw.rounded_rectangle((150, top + 490, 150 + width, top + 560), radius=14, fill=ORANGE + (255,))
            if amount:
                draw.text((150 + width + 20, top + 525), f"${amount:,}", font=mv.font("Bold", 56), fill=r.RED + (255,), anchor="lm")

        def total(d):
            d.rounded_rectangle((130, top + 640, 950, top + 830), radius=26, fill=PALE_RED + (255,))
            d.text((540, top + 705), "Up to", font=mv.font("SemiBold", 48), fill=mv.INK + (255,), anchor="ms")
            d.text((540, top + 810), "$2,600", font=mv.font("Bold", 110), fill=r.RED + (255,), anchor="ms")
        qs.appear(out, t, count_to + 0.3, total)
        return out
    return frame


def deadline_card(base, sunday_at, monday_at):
    """Saturday, Sunday the 28th crossed out, and Monday, March 1 lit as the real deadline."""
    days = [("Sat", "27", "FEB"), ("Sun", "28", "FEB"), ("Mon", "1", "MAR")]

    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        draw.text((540, top + 70), "2026 T4S ARE DUE", font=mv.font("Bold", 40), fill=LABEL + (255,), anchor="ms")
        for n, (name, day, month) in enumerate(days):
            x0 = 130 + n * 280
            draw.rounded_rectangle((x0, top + 140, x0 + 260, top + 460), radius=26, fill=PAPER + (255,), outline=(203, 213, 225, 255), width=3)
            draw.text((x0 + 130, top + 200), f"{name} {month}", font=mv.font("SemiBold", 40), fill=SLATE + (255,), anchor="mm")
            draw.text((x0 + 130, top + 340), day, font=mv.font("Bold", 130), fill=mv.INK + (255,), anchor="mm")

        def sunday(d):
            x0 = 130 + 280
            d.rounded_rectangle((x0, top + 140, x0 + 260, top + 460), radius=26, outline=r.RED + (255,), width=8)
            d.line((x0 + 50, top + 420, x0 + 210, top + 260), fill=r.RED + (255,), width=10)
        qs.appear(out, t, sunday_at, sunday)

        def monday(d):
            x0 = 130 + 560
            d.rounded_rectangle((x0, top + 140, x0 + 260, top + 460), radius=26, fill=PALE_GREEN + (255,), outline=qv.GREEN + (255,), width=8)
            d.text((x0 + 130, top + 200), "Mon MAR", font=mv.font("SemiBold", 40), fill=qv.GREEN + (255,), anchor="mm")
            d.text((x0 + 130, top + 340), "1", font=mv.font("Bold", 130), fill=qv.GREEN + (255,), anchor="mm")
            d.rounded_rectangle((130, top + 540, 950, top + 800), radius=26, fill=PALE_GREEN + (255,))
            d.text((540, top + 620), "Due to the CRA and", font=mv.font("SemiBold", 44), fill=mv.INK + (255,), anchor="ms")
            d.text((540, top + 675), "to your employees", font=mv.font("SemiBold", 44), fill=mv.INK + (255,), anchor="ms")
            d.text((540, top + 765), "Monday, March 1", font=mv.font("Bold", 74), fill=qv.GREEN + (255,), anchor="ms")
        qs.appear(out, t, monday_at, monday)
        return out
    return frame


def trial_card(base, at):
    """Payroll in Premium, with the free trial, and no price."""
    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top = VY + 200
        qs.panel(draw, top, top + 560)
        draw.text((540, top + 110), "ARGO BOOKS PREMIUM", font=mv.font("Bold", 40), fill=LABEL + (255,), anchor="ms")
        for n, text in enumerate(["Payroll", "T4 slips", "The CRA's XML file"]):
            y = top + 200 + n * 90
            draw.ellipse((170, y - 30, 230, y + 30), fill=qv.GREEN + (255,))
            draw.line([(184, y + 2), (196, y + 14), (216, y - 12)], fill=WHITE, width=8, joint="curve")
            draw.text((260, y), text, font=mv.font("Bold", 54), fill=mv.INK + (255,), anchor="lm")

        def trial(d):
            d.rounded_rectangle((130, top + 440, 950, top + 530), radius=24, fill=PALE_GREEN + (255,))
            d.text((540, top + 485), "14-day free trial", font=mv.font("Bold", 56), fill=qv.GREEN + (255,), anchor="mm")
        qs.appear(out, t, at, trial)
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
        found = [w["at"] for w in words[starts[k]:last] if w["text"].strip(".,?:$").replace(",", "").lower() == text.lower()]
        return found[nth - 1]

    lock_word = [w for w in words[starts[2]:starts[3]] if w["text"].strip(".,?:").lower() == "guess"][0]
    quiz = quiz_card(base, word(0, "employee"), [word(2, "A"), word(2, "B"), word(2, "C")], lock_word["end"], line(3))
    penalty = penalty_card(base, line(4), line(5), word(5, "25"), word(5, "2500"))
    deadline = deadline_card(base, word(6, "February") - 0.2, word(6, "Sunday") + 0.3)
    trial = trial_card(base, word(9, "14-day"))

    def still(at, card, title):
        return {"at": at, "still": lambda age: card(at + age), "title": title}

    def take(at, start, title, keys, play=None):
        shot = {"at": at, "take": "yearend", "from": start, "title": title, "keys": keys}
        if play:
            shot["play"] = play
        return shot

    return [
        still(0.0, quiz, "Plumber T4 quiz"),
        still(line(3) - 0.1, quiz, "The answer"),
        still(line(4) - 0.1, penalty, "Where the $2,600 comes from"),
        still(line(6) - 0.1, deadline, "Feb 28 is a Sunday"),
        take(line(7) - 0.1, ("click_yearend", -1.0), "The fix: Year end",
             [("click_yearend", -1.0, 1.3, 2500, 560), ("yearend", 0.3, 1.3, 1340, 560)], play=2.4),
        take(word(7, "T4"), ("look_income", -0.3), "Your employee's T4",
             [("look_income", -0.3, 1.35, 1885, 1300), ("look_tax", 1.0, 1.35, 1885, 1300)]),
        take(line(8) - 0.1, ("click_slips", -0.7), "Slips, and the file for the CRA",
             [("click_slips", -0.7, 1.35, 1885, 1450), ("xml_saved", 1.0, 1.35, 1885, 1450)]),
        still(line(9) - 0.1, trial, "Payroll in Argo Books"),
        {"at": line(10) - 0.1, "end": True},
        {"at": total, "stop": True},
    ]


def main():
    WORK.mkdir(parents=True, exist_ok=True)
    voice_path = WORK / "voice.wav"
    r.write_mono(voice_path, mv.voice_line(inv.spoken(LINES)))
    words = short.phrase_timed_words(short.scripted_words(voice_path, SCRIPT, WORK), voice_path)
    total = max(w["end"] for w in words) + HOLD_END
    chunks = short.balanced_chunks(words, longest_pause=0.6)
    pc.finish(shot_list(words, total, short.background()), chunks, voice_path, WORK, OUT_FILE, MUSIC_FROM,
              load_take=load_take, end_card=inv.end_card_saying("Free to download, linked below"))
    ps.write_captions(OUT_FILE.with_suffix(".srt"), chunks)


if __name__ == "__main__":
    main()
