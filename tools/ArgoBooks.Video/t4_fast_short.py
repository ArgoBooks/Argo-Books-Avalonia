"""Make the vertical Short "Your T4s are due soon. Here's the fast way to do them": the 2026 deadline, then Year end in Argo
Books from the account number to the slips and the CRA's file, cut from t4_video.py's `yearend` take, and how the file is
sent. Narrated by the Azure voice, with big captions timed to each word.

Usage: python t4_fast_short.py

The finished video goes to work/videos/.
"""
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
WORK = HERE / "work" / "t4_fast_short"
OUT_FILE = HERE / "work" / "videos" / "short_t4_fast_way.mp4"
LINES = [
    ("Every employee needs a T4 slip, the record of their pay and deductions, by March 1st. Here's the fast way.", 400),
    ("In Argo Books, open Pay runs and click Year end.", 300),
    ("Type your payroll account number. It's on your statements from the CRA, the Canada Revenue Agency.", 350),
    ("Each employee's T4 is already filled in from your pay runs.", 200),
    ("Their pay, CPP, that's the Canada Pension Plan, EI, Employment Insurance, and the tax you held back.", 350),
    ("Then check the total matches what you sent the CRA during the year.", 300),
    ("Download slips makes a PDF for each employee, and the summary.", 300),
    ("Export for filing saves the XML file the CRA wants.", 250),
    ("Upload it with the CRA's Internet File Transfer, and hand out the copies. Done.", 400),
    ("Payroll is in Premium, with a 14-day free trial. Argo Books is linked below.", 0),
]
SCRIPT = " ".join(text for text, _ in LINES)
HOLD_END = 1.8
MUSIC_FROM = 25.0
VX, VY, VW, VH = short.VIEW
LABEL, PALE_GREEN, WHITE = ps.LABEL, ps.PALE_GREEN, ps.WHITE


def send_card(base, upload_at, copies_at):
    """Where the file goes and where the copies go, as two numbered steps."""
    def frame(t):
        out = base.copy()
        draw = ImageDraw.Draw(out)
        top, bottom = VY + 60, VY + 925
        qs.panel(draw, top, bottom)
        draw.text((540, top + 70), "THEN, BY MARCH 1", font=mv.font("Bold", 40), fill=LABEL + (255,), anchor="ms")

        def step(d, y, n, head, lines):
            d.ellipse((150, y - 40, 230, y + 40), fill=mv.BLUE + (255,))
            d.text((190, y), str(n), font=mv.font("Bold", 48), fill=WHITE, anchor="mm")
            d.text((265, y + 18), head, font=mv.font("Bold", 54), fill=mv.INK + (255,), anchor="ls")
            for k, text in enumerate(lines):
                d.text((265, y + 80 + k * 50), text, font=mv.font("SemiBold", 38), fill=LABEL + (255,), anchor="ls")

        qs.appear(out, t, upload_at, lambda d: step(d, top + 200, 1, "Upload the XML", [
            "CRA's Internet File Transfer,", "from My Business Account", "or on canada.ca"]))
        qs.appear(out, t, copies_at, lambda d: step(d, top + 520, 2, "Give out the copies", [
            "Each employee gets their T4:", "on paper, or by email", "if they agreed to it"]))

        def done(d):
            d.rounded_rectangle((130, top + 750, 950, top + 840), radius=24, fill=PALE_GREEN + (255,))
            d.text((540, top + 795), "Done", font=mv.font("Bold", 56), fill=qv.GREEN + (255,), anchor="mm")
        qs.appear(out, t, copies_at + 1.4, done)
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

    deadline = tq.deadline_card(base, word(0, "needs"), word(0, "March"))
    send = send_card(base, line(8), word(8, "hand"))
    trial = tq.trial_card(base, word(9, "14-day"))

    def still(at, card, title):
        return {"at": at, "still": lambda age: card(at + age), "title": title}

    def take(at, start, title, keys):
        return {"at": at, "take": "yearend", "from": start, "title": title, "keys": keys}

    return [
        still(0.0, deadline, "T4 slips, the fast way"),
        take(line(1) - 0.1, ("payruns", 5.4), "Pay runs, then Year end",
             [("payruns", 5.4, 1.3, 2620, 560), ("click_yearend", -0.1, 1.3, 2620, 560), ("click_yearend", 0.7, 1.3, 1340, 560)]),
        take(line(2) - 0.1, ("typed", 0.0), "Payroll account number",
             [("typed", 0.0, 2.1, 1130, 740)]),
        take(line(3) - 0.1, ("look_name", -0.4), "Filled in from your pay runs",
             [("look_name", -0.4, 1.35, 1400, 1250), ("look_cpp", 0.2, 1.35, 1400, 1250), ("look_ei", 0.0, 1.35, 1885, 1250)]),
        take(line(5) - 0.1, ("look_remitted", -0.6), "Check the totals",
             [("look_remitted", -0.6, 1.35, 1885, 1340)]),
        take(line(6) - 0.1, ("click_slips", -0.8), "Download slips",
             [("click_slips", -0.8, 1.35, 1885, 1450), ("slips_saved", 1.0, 1.35, 1885, 1450)]),
        take(line(7) - 0.1, ("click_export", -0.8), "Export for filing",
             [("click_export", -0.8, 1.35, 1885, 1450), ("xml_saved", 0.6, 1.35, 1885, 1450)]),
        still(line(8) - 0.1, send, "Send it to the CRA"),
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
