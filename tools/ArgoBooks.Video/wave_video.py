"""Make YouTube video 21, "Wave Accounting Review (2026): Free, But Read the Fine Print": what Wave's free plan really
includes, what costs extra, where the books live, and Argo Books for anyone who wants theirs on their own computer,
narrated by an Azure voice.

Usage:
  python wave_video.py voice            fetches and measures the voice, and prints when each part starts
  python wave_video.py frame 12 95      saves single frames at those seconds to work/wave/check/, for checking
  python wave_video.py                  renders the video

It needs the pages captured with `node capture_pages.js work/wave/pages wave_pricing wave_home wave_about wave_faq`, and the
takes recorded for videos 16 and 17 (`welcome`, `tour`, `receipt`, `matching`, `reports`, and video 16's pages for
`argo_downloads` and `argo_pricing`). The finished video and its captions go to work/videos/.
"""
import json
import subprocess
import sys
from pathlib import Path

from PIL import Image, ImageDraw

import mac_video as mac
import make_video as mv
import qb_desktop_video as qb
import quickbooks_video as qv
import roundup as r

HERE = Path(__file__).resolve().parent
WORK = HERE / "work" / "wave"
OUT_FILE = HERE / "work" / "videos" / "video_21_wave_accounting.mp4"
FPS = r.FPS
SIZE = (1920, 1080)
COBALT, RED = r.COBALT, r.RED

PARTS = {
    "hook": "If you've gone looking for free accounting software, you've already met Wave. It's the one everybody recommends, and the headline is true: the free plan really is free, and almost six million small businesses have used it.",
    "hook2": "So this is an honest review, and here's the short version. Wave is good, and I'm not going to pretend otherwise. But the free plan is narrower than the recommendations let on, and most of the catches only show up after your books are already in it.",
    "hook3": "Full disclosure before we start: I make a competing app, so judge everything I say accordingly. The plan for this video: what the free plan really includes, what costs extra, and what to use if you'd rather keep your books on your own computer.",
    "what": "First, what Wave is. It's a Canadian company, backed by H&R Block, and it's been at this since 2010. The product is web accounting for small businesses, built for the US and Canada.",
    "what2": "The business model is the honest kind. The software is free, and Wave earns its money when your customers pay you by card, around 2.9 percent plus sixty cents a transaction, and on the paid extras we'll get to in a minute.",
    "free": "So what does free actually get you? Unlimited invoices. Unlimited estimates, bills, and bookkeeping records. No trial clock, no invoice cap.",
    "free2": "For sending invoices and getting paid, Wave is genuinely free and genuinely good. That's the part the recommendations get right, and if that's all your business needs, Wave might honestly be all you need.",
    "catches": "Now the fine print. Start with the big one: your bank. Auto-importing your bank transactions is not in the free plan. It's a Pro feature, and Pro costs nineteen US dollars a month, twenty-five Canadian.",
    "catches2": "Receipts are the same story. Capturing receipts digitally is an add-on: eight US dollars a month, eleven Canadian, on top of whatever plan you're on.",
    "catches3": "Payroll? Paid add-on. And here's the one that surprised me: live chat and email support. On the free plan you get the help centre. A human enters the picture once you're paying for something.",
    "catches4": "Add it up, and the pattern is clear. The invoicing is free. The bookkeeping around it, the bank feed, the receipts, the payroll, that's where the meter starts.",
    "cloud": "The other thing to know is where your books live. Wave is web based. Their words, not mine: nothing to install, you just need a browser and an internet connection.",
    "cloud2": "That means no offline. It also means your books aren't a file you hold. They're an account you log into, and the system of record is their cloud, not your computer.",
    "cloud3": "None of that is a scandal. It's just the deal cloud software offers: convenience in exchange for ownership. The question is whether you knew you were making that trade.",
    "argo": "Which brings me to the part where I show you mine, and you should absolutely keep that disclosure in mind. I make Argo Books. Free, desktop, Windows, Mac and Linux, and there's no account to create.",
    "argo2": "Your books are a file on your own computer, and it works offline.",
    "argo3": "Here's what that looks like. Invoices that take card payments, proper double-entry books behind them, and the reports your accountant actually wants, like the profit and loss.",
    "argo4": "And the things Wave meters are the things I made free. Photograph a receipt, drop it in, and the scan fills in the store, the date, the total and each item. Check it, save it, and the photo stays attached.",
    "argo5": "Import your bank statement, and it checks your books against what the bank says, line by line, so nothing goes missing.",
    "argo6": "If you're in Canada, payroll is in there too. And the free plan has no time limit.",
    "verdict": "So, who should use what. If you send invoices, your bookkeeping is light, and you're happy in a browser, Wave's free plan is a fine place to be, and their link is below too.",
    "verdict2": "If you want the bank feed and the receipts, that's Wave Pro plus add-ons, and at that point you're shopping for paid cloud software, so compare it like one.",
    "verdict3": "And if what you actually want is free accounting that lives on your own computer, that's exactly what I built Argo Books to be. The link's below, it costs nothing, and either way, keep your books somewhere you can always reach them.",
}
SECTIONS = {"what", "free", "catches", "cloud", "argo", "verdict"}
CHAPTERS = [("hook", "The one everybody recommends"), ("what", "What Wave is"), ("free", "What free gets you"),
            ("catches", "What costs extra"), ("cloud", "Where your books live"), ("argo", "Argo Books: the desktop way"),
            ("verdict", "Verdict")]

PAGE_FOLDERS = {"argo_downloads": HERE / "work" / "qbvideo" / "pages", "argo_pricing": HERE / "work" / "qbvideo" / "pages"}
TAKES = {name: HERE / "work" / "books" / "takes" for name in ("receipt", "matching", "reports")}
TAKES.update({name: HERE / "work" / "qbvideo" / "takes" for name in ("welcome", "tour")})


# Azure writes these as digits too, so the script's spelled-out prices can be looked up by word.
mac.NUMBERS.update({"six": "6", "eight": "8", "nineteen": "19", "sixty": "60"})

_SPOKEN = mac.spoken


def spoken(text):
    """The ampersand is escaped for SSML and said "H and R Block", while the captions keep the company's spelling."""
    return _SPOKEN(text).replace("H&R Block", "<sub alias='H and R Block'>H&amp;R Block</sub>")


def voice():
    mac.spoken, kept = spoken, mac.spoken
    try:
        return mac.Voice(PARTS, SECTIONS, WORK)
    finally:
        mac.spoken = kept


class Pages(r.Pages):
    def get(self, name):
        if name not in self.images:
            folder = PAGE_FOLDERS.get(name, WORK / "pages")
            Image.MAX_IMAGE_PIXELS = None
            self.images[name] = Image.open(folder / f"{name}.png").convert("RGB")
            self.boxes[name] = json.loads((folder / f"{name}.json").read_text())["boxes"]
        return self.images[name], self.boxes[name]


def load_take(name):
    log = json.loads((TAKES[name] / f"{name}.json").read_text())
    log["path"] = TAKES[name] / f"{name}.mkv"
    return log


# ---------------------------------------------------------------------------------------------------------------- cards

def books_live():
    """The video's pivot: an account in their cloud against a file on your own computer."""
    frame = qv.backdrop()
    draw = ImageDraw.Draw(frame)
    draw.text((960, 280), "Where do your books live?", font=mv.font("Bold", 58), fill=mv.INK, anchor="mm")
    rows = [("Wave", mv.BLUE, "an account in their cloud"), ("A desktop app", (22, 163, 74), "a file on your own computer")]
    font = mv.font("Bold", 52)
    for n, (label, colour, text) in enumerate(rows):
        y = 440 + n * 190
        width = draw.textlength(label, font=font) + 110
        x = 960 - 620
        draw.rounded_rectangle((x, y, x + width, y + 120), radius=30, fill=colour)
        draw.text((x + width / 2, y + 60), label, font=font, fill=(255, 255, 255), anchor="mm")
        draw.text((x + width + 60, y + 60), text, font=mv.font("SemiBold", 48), fill=mv.INK, anchor="lm")
    draw.text((960, 880), "Export what you can, but only one of these is yours to open in ten years.",
              font=mv.font("Regular", 34), fill=mv.GREY, anchor="mm")
    return frame


ROWS = [("Wave, free plan", "Free invoicing, in their cloud", "Fine, if that's all you need"),
        ("Wave Pro + add-ons", "$19 USD a month, and up", "Compare it with paid apps"),
        ("Argo Books", "Free desktop app, your file", "Free, and the file is yours")]


def recap(lit):
    """The three side by side, with the one the voice is on lit while it talks about it."""
    def frame_at(t):
        frame = qv.backdrop()
        draw = ImageDraw.Draw(frame)
        draw.text((150, 190), "So who should use what?", font=mv.font("Bold", 70), fill=mv.INK, anchor="ls")
        heads, xs = ["", "What it is", "The verdict"], [150, 760, 1330]
        for x, head in zip(xs, heads):
            draw.text((x, 300), head, font=mv.font("Bold", 34), fill=mv.GREY, anchor="ls")
        y = 340
        on = next((rows for at, rows in reversed(lit) if t >= at), set())
        for n, row in enumerate(ROWS):
            if n in on:
                draw.rounded_rectangle((120, y + 6, 1800, y + 150), radius=18, fill=(219, 234, 254), outline=mv.BLUE, width=4)
            colour = mv.INK if not on or n in on else (148, 163, 184)
            draw.text((xs[0], y + 78), row[0], font=mv.font("Bold", 46), fill=colour, anchor="lm")
            for x, text in zip(xs[1:], row[1:]):
                draw.text((x, y + 78), text, font=mv.font("Regular", 38), fill=colour, anchor="lm")
            y += 158
            draw.line((150, y, 1770, y), fill=qv.LINE, width=2)
        draw.text((150, 1000), "As each stands in December 2026.", font=mv.font("Regular", 28), fill=mv.GREY, anchor="ls")
        return frame
    return frame_at


def end_card():
    frame = qv.backdrop().convert("RGBA")
    draw = ImageDraw.Draw(frame)
    mark = Image.open(mv.ASSETS / "logo.png").convert("RGBA")
    mark = mark.resize((780, round(780 * mark.height / mark.width)), Image.LANCZOS)
    frame.alpha_composite(mark, ((1920 - 780) // 2, 300))
    draw.text((960, 560), "Desktop accounting for Windows, Mac and Linux. Free.", font=mv.font("SemiBold", 48), fill=mv.INK, anchor="mm")
    draw.text((960, 650), "argorobots.com", font=mv.font("Bold", 70), fill=mv.BLUE, anchor="mm")
    draw.text((960, 750), "No account to create. Link in the description.", font=mv.font("Regular", 36), fill=mv.GREY, anchor="mm")
    return frame.convert("RGB")


# ---------------------------------------------------------------------------------------------------------------- edit

def shot_list(v):
    S, E, W = v.start, v.end, v.at

    def page(at, name, keys, marks=(), cursor=()):
        return {"at": at, "page": name, "keys": keys, "marks": list(marks), "cursor": list(cursor)}

    def take(at, name, mark, offset, keys, until=None):
        shot = {"at": at, "take": name, "from": (mark, offset), "keys": keys}
        if until:
            shot["until"] = until
        return shot

    def still(at, image):
        return {"at": at, "still": image}

    lineup = qv.card("This video", [
        (1, "What the free plan really includes"), (2, "What costs extra"),
        (3, "Keeping your books on your own computer")], kicker="Wave Accounting in 2026")
    addons_card = qv.card("What costs extra", [
        ("no", "Bank auto-import: Pro only, $19 USD / $25 CAD a month"),
        ("no", "Receipt capture: $8 USD / $11 CAD a month add-on"),
        ("no", "Payroll: paid add-on"),
        ("no", "Live chat and email support: Pro, or any paid add-on")],
        footnote="Source: waveapps.com/pricing, December 2026.", kicker="Wave's free plan")

    shots = [
        page(0.0, "wave_home", [(0.0, 1.0, (1600, 700)), (E("hook") - 6.0, 1.05, (1600, 760))]),
        page(W("hook", "million") - 2.2, "wave_about", [(W("hook", "million") - 2.2, 1.1, "us_ca"), (W("hook", "million") - 0.4, 1.3, "us_ca"), (E("hook") + 0.4, 1.35, "us_ca")],
             marks=[(W("hook", "million"), "us_ca", COBALT)], cursor=[(W("hook", "million"), "us_ca")]),
        page(S("hook2") - 0.1, "wave_pricing", [(S("hook2") - 0.1, 1.0, (1600, 700)), (E("hook2") + 0.4, 1.1, (1600, 850))]),
        still(S("hook3") - 0.1, lineup),

        page(S("what") - 0.3, "wave_about", [(S("what") - 0.3, 1.05, "hr_block"), (W("what", "Block") - 0.4, 1.3, "hr_block"), (W("what", "Canada") - 0.6, 1.25, "us_ca"), (E("what") + 0.4, 1.3, "us_ca")],
             marks=[(W("what", "Block"), "hr_block", COBALT), (W("what", "Canada"), "us_ca", COBALT)],
             cursor=[(W("what", "Block"), "hr_block"), (W("what", "Canada"), "us_ca")]),
        page(S("what2") - 0.1, "wave_pricing", [(S("what2") - 0.1, 1.15, "starter_price"), (W("what2", "sixty") - 0.6, 1.4, "fees"), (E("what2") + 0.4, 1.45, "fees")],
             marks=[(W("what2", "sixty") - 0.2, "fees", COBALT)], cursor=[(W("what2", "sixty") - 0.2, "fees")]),

        page(S("free") - 0.3, "wave_pricing", [(S("free") - 0.3, 1.1, "starter"), (W("free", "Unlimited") - 0.3, 1.3, "starter_unlimited"), (E("free") + 0.4, 1.35, "starter_unlimited")],
             marks=[(W("free", "free"), "starter_price", COBALT), (W("free", "Unlimited"), "starter_unlimited", COBALT)],
             cursor=[(W("free", "Unlimited"), "starter_unlimited")]),
        page(S("free2") - 0.1, "wave_pricing", [(S("free2") - 0.1, 1.05, "starter"), (E("free2") + 0.4, 1.12, "starter")]),

        page(S("catches") - 0.3, "wave_pricing", [(S("catches") - 0.3, 1.05, "pro"), (W("catches", "transactions") - 0.8, 1.3, "pro_bank"), (W("catches", "nineteen") - 0.5, 1.3, "pro_price"), (E("catches") + 0.4, 1.35, "pro_price")],
             marks=[(W("catches", "transactions") - 0.3, "pro_bank", RED), (W("catches", "nineteen"), "pro_price", RED)],
             cursor=[(W("catches", "transactions") - 0.3, "pro_bank"), (W("catches", "nineteen"), "pro_price")]),
        page(S("catches2") - 0.1, "wave_pricing", [(S("catches2") - 0.1, 1.15, "receipts_row"), (W("catches2", "eight") - 0.5, 1.35, "receipts_addon"), (E("catches2") + 0.4, 1.4, "receipts_addon")],
             marks=[(S("catches2") + 1.6, "receipts_row", RED), (W("catches2", "eight"), "receipts_addon", RED)],
             cursor=[(W("catches2", "eight"), "receipts_addon")]),
        page(S("catches3") - 0.1, "wave_pricing", [(S("catches3") - 0.1, 1.2, "payroll_row"), (W("catches3", "support") - 0.7, 1.25, "support_row"), (E("catches3") + 0.4, 1.3, "support_row")],
             marks=[(S("catches3") + 1.0, "payroll_price", RED), (W("catches3", "support"), "support_row", RED)],
             cursor=[(S("catches3") + 1.0, "payroll_price"), (W("catches3", "support"), "support_row")]),
        still(S("catches4") - 0.1, addons_card),

        page(S("cloud") - 0.3, "wave_faq", [(S("cloud") - 0.3, 1.1, "install_q"), (W("cloud", "web-based") - 0.5, 1.3, "web_based"), (W("cloud", "install") - 0.5, 1.3, "no_install"), (E("cloud") + 0.4, 1.4, "no_install")],
             marks=[(W("cloud", "web-based"), "web_based", COBALT), (W("cloud", "install"), "no_install", COBALT)],
             cursor=[(W("cloud", "web-based"), "web_based"), (W("cloud", "install"), "no_install")]),
        still(S("cloud2") - 0.3, books_live()),

        page(S("argo") - 0.3, "argo_downloads", [(S("argo") - 0.3, 1.0, (1600, 1000)), (W("argo", "Windows"), 1.3, "mac"), (W("argo", "account") - 0.3, 1.3, "no_account"), (E("argo") + 0.3, 1.35, "no_account")],
             marks=[(W("argo", "Windows"), "windows", COBALT), (W("argo", "Mac"), "mac", COBALT), (W("argo", "Linux"), "linux", COBALT), (W("argo", "account"), "no_account", COBALT)],
             cursor=[(W("argo", "Windows"), "windows"), (W("argo", "account"), "no_account")]),
        take(S("argo2") - 0.1, "welcome", "start", 0.0, [("start", 0.0, 1.0, 1600, 900), ("hover_create", 0.0, 1.25, 1450, 950)]),
        take(S("argo3") - 0.1, "tour", "click_invoices", -0.4, [("click_invoices", -0.4, 1.0, 1600, 900), ("invoices", 0.5, 1.2, 1600, 950)], until=("click_reports", -0.1)),
        take(W("argo3", "reports") - 0.4, "reports", "statement", -0.3, [("statement", -0.3, 1.5, 1570, 1100), ("statement", 5.0, 1.62, 1570, 1150)], until=("statement", 5.3)),
        take(S("argo4") - 0.1, "receipt", "drop_zone", -0.6, [("drop_zone", -0.6, 1.3, 1600, 960), ("dropped", 0.0, 1.35, 1600, 960)], until=("scanning", 0.6)),
        take(W("argo4", "fills") - 0.3, "receipt", "scan_done", 0.0, [("scan_done", 0.0, 1.15, 1600, 930), ("look_total", 0.0, 1.45, 2200, 600), ("look_items", 0.4, 1.3, 2000, 1250)], until=("click_products", -0.4)),
        take(W("argo4", "save") - 0.5, "receipt", "click_create", -0.8, [("click_create", -0.8, 1.12, 2050, 1200), ("saved", 0.2, 1.0, 1600, 900)], until=("saved", 2.5)),
        take(S("argo5") - 0.1, "matching", "page", 0.5, [("page", 0.5, 1.05, 1700, 950), ("click_import", 0.0, 1.15, 2400, 850), ("prompt", 0.3, 1.8, 1600, 930)], until=("click_choose", 0.1)),
        take(W("argo5", "checks") - 0.2, "matching", "click_choose", -0.6, [("click_choose", -0.6, 1.8, 1600, 930), ("imported", 0.3, 2.0, 1600, 920), ("matched", 0.0, 1.1, 1700, 1000)], until=("look_matched", 1.0)),
        page(S("argo6") - 0.1, "argo_pricing", [(S("argo6") - 0.1, 1.1, "free_card"), (W("argo6", "free") - 0.3, 1.25, "free_card"), (E("argo6") + 0.4, 1.3, "free_card")],
             marks=[(W("argo6", "limit"), "free_card", COBALT)], cursor=[(W("argo6", "limit"), "free_card")]),

        still(S("verdict") - 0.3, recap([(S("verdict"), {0}), (S("verdict2"), {1}), (W("verdict3", "Argo"), {2})])),
        still(W("verdict3", "below") - 0.3, end_card()),
    ]
    shots.sort(key=lambda s: s["at"])
    outro = float(subprocess.run(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", str(r.OUTRO)],
                                 capture_output=True, text=True, check=True).stdout)
    shots.append({"at": v.length + 1.0, "outro": True})
    shots.append({"at": v.length + 1.0 + outro, "stop": True})
    return shots


def main():
    v = voice()
    if sys.argv[1:2] == ["voice"]:
        for key, (first, last) in v.spans.items():
            print(f"{first:6.1f} {last - first:5.1f} s  {key}")
        print(f"voice {v.length:.1f} s")
        print("heard:", " ".join(w["text"] for w in v.words))
        return
    shots = shot_list(v)
    if sys.argv[1:2] == ["frame"]:
        folder = WORK / "check"
        folder.mkdir(exist_ok=True)
        pages, sprites = Pages(), {}
        for second in map(float, sys.argv[2:]):
            frame = qb.frame_at(shots, second, pages, sprites, load=load_take)
            if frame is not None:
                frame.save(folder / f"f{second:06.1f}.png")
        return
    picture = WORK / "picture.mp4"
    spoken = qb.render(shots, picture, load=load_take, pages=Pages())
    total = shots[-1]["at"]
    mixed = WORK / "mix.wav"
    mv.write_wav(mixed, mac.mix(v, spoken, total))
    OUT_FILE.parent.mkdir(parents=True, exist_ok=True)
    mv.master(mixed, picture, OUT_FILE)
    mac.write_captions(OUT_FILE.with_suffix(".srt"), v, PARTS)
    meter = subprocess.run([mv.FFMPEG, "-hide_banner", "-nostats", "-i", str(OUT_FILE), "-af", "ebur128=peak=true", "-f", "null", "-"],
                           capture_output=True, text=True).stderr
    summary = meter[meter.rindex("Summary:"):]
    print(f"{OUT_FILE.name}: {total:.1f} s, {summary.split('I:')[1].split('LUFS')[0].strip()} LUFS, "
          f"true peak {summary.split('Peak:')[1].split('dBFS')[0].strip()} dBFS")
    for key, name in CHAPTERS:
        print(f"{mac.clock(0 if key == 'hook' else v.start(key))} - {name}")


if __name__ == "__main__":
    main()
