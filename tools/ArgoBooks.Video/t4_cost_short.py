"""Make the vertical Short "You pay your barista $41,600. How much goes to the CRA?": the café from t4_video.py, its one
employee's year of deductions and the owner's own CPP and EI share, added up to the $10,805.60 sent to the CRA, then the
same figures in Argo Books' Year end, cut from the `yearend` take. Narrated by the Azure voice, with big captions timed to
each word.

Usage: python t4_cost_short.py

The figures are the ones the take printed (work/t4/takes/yearend.json). The finished video goes to work/videos/.
"""
import json
from pathlib import Path

from PIL import ImageDraw

import catches_short as short
import invoice_short as inv
import make_video as mv
import payroll_short as ps
import pc_short as pc
import qb_desktop_short as qs
import quickbooks_video as qv
import roundup as r
import t4_quiz_short as tq

HERE = Path(__file__).resolve().parent
WORK = HERE / "work" / "t4_cost_short"
OUT_FILE = HERE / "work" / "videos" / "short_t4_barista_cost.mp4"
LINES = [
    ("Café owners, you pay your barista 41,600 dollars a year. How much do you send the CRA?", 500),
    ("Over 10,800 dollars.", 450),
    ("First, what you held back from her pay. 4,644 dollars of income tax,", 150),
    ("2,267 for CPP, the Canada Pension Plan, and 678 for EI, Employment Insurance.", 400),
    ("Then your own share, on top of her wage. You match her CPP, another 2,267,", 150),
    ("and pay 1.4 times her EI, 949 more.", 400),
    ("That's 3,216 dollars you pay on top of her wage, just for CPP and EI.", 450),
    ("Argo Books works all of it out from your pay runs,", 150),
    ("and makes her T4 slip and the file for the CRA.", 300),
    ("Payroll is in Premium, with a 14-day free trial. Argo Books is linked below.", 0),
]
SCRIPT = " ".join(text for text, _ in LINES)
HOLD_END = 1.8
MUSIC_FROM = 145.0
VX, VY, VW, VH = short.VIEW
LABEL, PALE_RED, PALE_GREEN, ORANGE, PAPER, WHITE = ps.LABEL, ps.PALE_RED, ps.PALE_GREEN, ps.ORANGE, ps.PAPER, ps.WHITE


def figures():
    t4 = json.loads((tq.TAKES / "yearend.json").read_text())["t4"]
    return {key: float(str(value).replace("$", "").replace(",", "")) for key, value in t4.items()}


def question_card(base, reveal_at):
    """The barista's wage, the question, and the answer."""
    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        draw.text((540, top + 90), "YOUR BARISTA'S PAY", font=mv.font("Bold", 40), fill=LABEL + (255,), anchor="ms")
        draw.text((540, top + 230), "$41,600", font=mv.font("Bold", 140), fill=mv.INK + (255,), anchor="ms")
        draw.text((540, top + 300), "a year", font=mv.font("SemiBold", 44), fill=LABEL + (255,), anchor="ms")
        draw.text((540, top + 420), "HOW MUCH GOES", font=mv.font("Bold", 56), fill=mv.INK + (255,), anchor="ms")
        draw.text((540, top + 490), "TO THE CRA?", font=mv.font("Bold", 56), fill=mv.INK + (255,), anchor="ms")
        draw.text((540, top + 550), "CRA: the Canada Revenue Agency", font=mv.font("SemiBold", 36), fill=LABEL + (255,), anchor="ms")

        def answer(d):
            d.rounded_rectangle((130, top + 620, 950, top + 830), radius=26, fill=PALE_RED + (255,))
            d.text((540, top + 690), "Over", font=mv.font("SemiBold", 48), fill=mv.INK + (255,), anchor="ms")
            d.text((540, top + 805), "$10,800", font=mv.font("Bold", 120), fill=r.RED + (255,), anchor="ms")
        qs.appear(out, t, reveal_at, answer)
        return out
    return frame


def ledger_card(base, f, row_ats, on_top_at):
    """The five amounts in two groups, her deductions and the owner's share, each appearing as it is said, then the
    owner's share boxed with its total."""
    rows = [
        ("Held back from her pay", None),
        ("Income tax", f["tax"]),
        ("CPP", f["cpp"]),
        ("EI", f["ei"]),
        ("Your share, on top", None),
        ("CPP, matched", f["employer_cpp"]),
        ("EI, 1.4 times hers", f["employer_ei"]),
    ]
    share = f["employer_cpp"] + f["employer_cpp2"] + f["employer_ei"]

    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        y = top + 90
        for (label, amount), at in zip(rows, row_ats):
            if amount is None:
                def head(d, y=y, label=label):
                    d.text((150, y), label.upper(), font=mv.font("Bold", 38), fill=LABEL + (255,), anchor="ls")
                qs.appear(out, t, at, head)
                y += 75
            else:
                def row(d, y=y, label=label, amount=amount):
                    d.text((150, y), label, font=mv.font("SemiBold", 50), fill=mv.INK + (255,), anchor="ls")
                    d.text((930, y), f"${amount:,.2f}", font=mv.font("Bold", 52), fill=mv.INK + (255,), anchor="rs")
                qs.appear(out, t, at, row)
                y += 85
            if label == "EI":
                y += 40

        def boxed(d):
            d.rounded_rectangle((120, top + 405, 960, top + 650), radius=22, outline=ORANGE + (255,), width=6)
            d.rounded_rectangle((130, top + 670, 950, top + 840), radius=26, fill=PALE_RED + (255,))
            d.text((540, top + 728), "On top of her wage", font=mv.font("SemiBold", 46), fill=mv.INK + (255,), anchor="ms")
            d.text((540, top + 815), f"+${share:,.2f}", font=mv.font("Bold", 80), fill=r.RED + (255,), anchor="ms")
        qs.appear(out, t, on_top_at, boxed)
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

    question = question_card(base, line(1))
    ledger = ledger_card(base, figures(), [line(2), word(2, "4644"), word(3, "2267"), word(3, "678"), line(4),
                                           word(4, "2267"), word(5, "949")], line(6))
    trial = tq.trial_card(base, word(9, "14-day"))

    def still(at, card, title):
        return {"at": at, "still": lambda age: card(at + age), "title": title}

    def take(at, start, title, keys):
        return {"at": at, "take": "yearend", "from": start, "title": title, "keys": keys}

    return [
        still(0.0, question, "Café owner quiz"),
        still(line(2) - 0.1, ledger, "Where it goes"),
        take(line(7) - 0.1, ("look_income", -0.4), "Worked out from your pay runs",
             [("look_income", -0.4, 1.35, 1885, 1300), ("look_remitted", 0.0, 1.35, 1885, 1340)]),
        take(word(8, "T4") - 0.1, ("click_export", -0.8), "Her T4, and the CRA's file",
             [("click_export", -0.8, 1.35, 1885, 1450), ("xml_saved", 0.6, 1.35, 1885, 1450)]),
        still(line(9) - 0.1, trial, "Payroll in Argo Books"),
        {"at": word(9, "Argo") - 0.1, "end": True},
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
              load_take=tq.load_take, end_card=inv.end_card_saying("Free to download, linked below"))
    ps.write_captions(OUT_FILE.with_suffix(".srt"), chunks)


if __name__ == "__main__":
    main()
