"""Make YouTube video 20, "Frappe Books in 2026: The Desktop App Is Gone (Here's What Happened)": the archived desktop
app, why it ended, what the new Frappe Framework version is and what it takes to run, and Argo Books for anyone who
wanted the old deal, narrated by an Azure voice.

Usage:
  python frappe_video.py voice          fetches and measures the voice, and prints when each part starts
  python frappe_video.py frame 12 95    saves single frames at those seconds to work/frappe/check/, for checking
  python frappe_video.py                renders the video

It needs the pages captured with `node capture_pages.js work/frappe/pages frappe_repo frappe_forum frappe_new_repo
frappe_cloud_pricing`, the old app's README screenshot as work/frappe/frappe_old_ui.png, and the takes recorded for
videos 16 and 17 (`welcome`, `tour`, `receipt`, `matching`, `reports`, and video 16's pages for `argo_downloads` and
`argo_pricing`). The finished video and its captions go to work/videos/.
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
WORK = HERE / "work" / "frappe"
OUT_FILE = HERE / "work" / "videos" / "video_20_frappe_books.mp4"
FPS = r.FPS
SIZE = (1920, 1080)
COBALT, RED = r.COBALT, r.RED

PARTS = {
    "hook": "If you've gone looking for free accounting software this year, somebody has probably pointed you at Frappe Books. Open source, properly free, and it ran right on your own computer.",
    "hook2": "Well, here's what most of those recommendations haven't caught up with: that app is gone. The desktop version has been retired, the code has been archived, and it will never get another update.",
    "hook3": "There is a new Frappe Books, but it's a very different animal. So that's this video: what happened, what the new version actually is, and what to use if the old one was the thing you came looking for.",
    "history": "Quick history. Frappe Books was a desktop app for Windows, Mac and Linux, made by Frappe, the company behind ERPNext, which is serious business software.",
    "history2": "It did proper double-entry accounting. Invoices, bills, journal entries, real financial reports. It worked offline, and it kept your books in one file on your machine.",
    "history3": "If you wanted out of subscription software, that combination was the whole appeal. Five thousand stars on GitHub say a lot of people felt the same way.",
    "ended": "The problem was that nobody owned it. Updates got rarer, and the last release came out in November 2025.",
    "ended2": "Then this October, the company said it plainly: the app had gone unmaintained because no one at Frappe owned it, and the repository was archived.",
    "ended3": "That's GitHub's version of a padlock. Read-only, forever. You can technically still download that last release, but think about what you'd be doing: putting your business records into software that will never get another fix. The day a Windows or macOS update breaks it, that's it.",
    "new": "So what is the new Frappe Books? It's been rebuilt on the Frappe Framework, the same foundation ERPNext runs on, and it runs in your browser, on a Frappe site.",
    "new2": "Which means the first step isn't download and install. It's getting a Frappe site: either you run one yourself, or you pay for hosting.",
    "new3": "Frappe's own cloud used to have a five dollar plan, but that was closed to new customers at the start of December. Today the cheapest plan is about ten US dollars a month.",
    "new4": "And bear in mind how new this all is: the rewrite was only announced in October, and the first releases have been rolling out in the weeks since.",
    "fair": "Let me be fair to it, because the accounting itself deserves it. The bones are real double-entry, it comes from a company that knows this domain cold, and there's a mobile app alongside it.",
    "fair2": "If you're technical, you're comfortable hosting things, maybe you already live in the Frappe ecosystem, the new Books might end up being exactly right, and the price of admission is your own time. No complaints from me, and I'll leave their link below too.",
    "changed": "But notice what changed. The three words that made the old Frappe Books special, offline, local, yours, don't really apply to a browser app on a server.",
    "changed2": "That's not a flaw, it's a decision. It's just a decision that un-answers the question most people typing Frappe Books into a search box were asking.",
    "changed3": "Most small business owners I know do not want to run a server. They wanted the old deal: install it, do the books, own the file.",
    "argo": "That deal still exists, and full disclosure, this is the part where I show you mine, so judge it accordingly. I make Argo Books. Free, desktop, Windows, Mac and Linux, and there's no account to create.",
    "argo2": "Your books are a file on your own computer, and it works offline. The same philosophy the old Frappe Books had.",
    "argo3": "Here's what that looks like. Invoices that take card payments, proper double-entry books behind them, and the reports your accountant actually wants, like the profit and loss.",
    "argo4": "And it covers ground the old Frappe Books never got to. Photograph a receipt, drop it in, and the scan fills in the store, the date, the total and each item. Check it, save it, and the photo stays attached.",
    "argo5": "Import your bank statement, and it checks your books against what the bank says, line by line, so nothing goes missing.",
    "argo6": "If you're in Canada, payroll is in there too. And the free plan has no time limit.",
    "verdict": "So, where does that leave you. The old Frappe Books: it was good, but don't start your business on archived software in 2026.",
    "verdict2": "The new Frappe Books: promising, and a fair choice if you're happy running a Frappe site.",
    "verdict3": "And if what you actually wanted is free accounting that lives on your own computer, that's exactly what I built Argo Books to be. The link's below, it costs nothing, and either way, keep your books somewhere that's yours.",
}
SECTIONS = {"history", "ended", "new", "changed", "argo", "verdict"}
CHAPTERS = [("hook", "The desktop app is gone"), ("history", "What Frappe Books was"), ("ended", "Why it ended"),
            ("new", "The new Frappe Books"), ("changed", "What changed"), ("argo", "The old deal still exists"),
            ("verdict", "Verdict")]

PAGE_FOLDERS = {"argo_downloads": HERE / "work" / "qbvideo" / "pages", "argo_pricing": HERE / "work" / "qbvideo" / "pages"}
TAKES = {name: HERE / "work" / "books" / "takes" for name in ("receipt", "matching", "reports")}
TAKES.update({name: HERE / "work" / "qbvideo" / "takes" for name in ("welcome", "tour")})


_SPOKEN = mac.spoken


def spoken(text):
    """Frappe is said "frap-pay", as the company says it, while the captions keep the spelling."""
    return _SPOKEN(text).replace("Frappe", "<sub alias='frappay'>Frappe</sub>")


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

def old_app_still():
    """The old desktop app's screenshot from its README, framed on the backdrop."""
    frame = qv.backdrop()
    shot = Image.open(WORK / "frappe_old_ui.png").convert("RGB")
    width = 1500
    shot = shot.resize((width, round(width * shot.height / shot.width)), Image.LANCZOS)
    draw = ImageDraw.Draw(frame)
    x, y = (1920 - width) // 2, 90
    draw.rounded_rectangle((x - 14, y - 14, x + width + 14, y + shot.height + 14), radius=22, fill=(255, 255, 255), outline=(203, 213, 225), width=2)
    frame.paste(shot, (x, y))
    draw.text((960, y + shot.height + 64), "Frappe Books, the desktop app. Archived, October 2026.", font=mv.font("SemiBold", 36), fill=mv.GREY, anchor="mm")
    return frame


def three_words():
    """The old app's promise as three pills, with the line the video is built on."""
    frame = qv.backdrop()
    draw = ImageDraw.Draw(frame)
    draw.text((960, 300), "The three words that made it special", font=mv.font("Bold", 58), fill=mv.INK, anchor="mm")
    words = [("offline", mv.BLUE), ("local", (22, 163, 74)), ("yours", (217, 119, 6))]
    font = mv.font("Bold", 72)
    widths = [draw.textlength(word, font=font) + 120 for word, _ in words]
    x = (1920 - sum(widths) - 2 * 48) / 2
    for (word, colour), width in zip(words, widths):
        draw.rounded_rectangle((x, 420, x + width, 580), radius=36, fill=colour)
        draw.text((x + width / 2, 496), word, font=font, fill=(255, 255, 255), anchor="mm")
        x += width + 48
    draw.text((960, 700), "don't really apply to a browser app on a server", font=mv.font("SemiBold", 44), fill=mv.GREY, anchor="mm")
    return frame


ROWS = [("Old Frappe Books", "Archived, read-only", "Don't start a business on it"),
        ("New Frappe Books", "Browser app on a Frappe site", "Fair, if you'll run a server"),
        ("Argo Books", "Free desktop app, your own file", "The old deal, still alive")]


def recap(lit):
    """The three side by side, with the one the voice is on lit while it talks about it."""
    def frame_at(t):
        frame = qv.backdrop()
        draw = ImageDraw.Draw(frame)
        draw.text((150, 190), "So where does that leave you?", font=mv.font("Bold", 70), fill=mv.INK, anchor="ls")
        heads, xs = ["", "What it is", "The verdict"], [150, 760, 1330]
        for x, head in zip(xs, heads):
            draw.text((x, 300), head, font=mv.font("Bold", 34), fill=mv.GREY, anchor="ls")
        y = 340
        on = next((rows for at, rows in reversed(lit) if t >= at), set())
        for n, row in enumerate(ROWS):
            if n in on:
                draw.rounded_rectangle((120, y + 6, 1800, y + 150), radius=18, fill=(219, 234, 254), outline=mv.BLUE, width=4)
            colour = mv.INK if not on or n in on else (148, 163, 184)
            draw.text((xs[0], y + 78), row[0], font=mv.font("Bold", 48), fill=colour, anchor="lm")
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
        (1, "What happened to the desktop app"), (2, "What the new Frappe Books actually is"),
        (3, "What to use, if the old one was what you wanted")], kicker="Frappe Books in 2026")
    takes_card = qv.card("Running the new Frappe Books", [
        ("no", "Not a download: it runs in your browser, on a Frappe site"),
        ("yes", "Run a server yourself, or pay for hosting")],
        footnote="Source: the frappe-books repository and its documentation, December 2026.", kicker="The new Frappe Books")
    fair_card = qv.card("To be fair", [
        ("yes", "Real double-entry accounting"), ("yes", "From the company behind ERPNext"),
        ("yes", "A mobile app alongside it")],
        footnote="Source: Frappe's announcement and the frappe-books repository, December 2026.", kicker="The new Frappe Books")

    shots = [
        page(0.0, "frappe_repo", [(0.0, 1.0, (1600, 700)), (E("hook") - 1.0, 1.05, (1600, 760))]),
        page(S("hook2") - 0.1, "frappe_repo", [(S("hook2") - 0.1, 1.2, "banner"), (W("hook2", "archived") - 0.3, 1.45, "banner"), (E("hook2") + 0.4, 1.5, "banner")],
             marks=[(W("hook2", "archived"), "banner", RED)], cursor=[(W("hook2", "archived"), "banner")]),
        still(S("hook3") - 0.1, lineup),

        still(S("history") - 0.3, old_app_still()),
        page(S("history3") - 0.1, "frappe_repo", [(S("history3") - 0.1, 1.1, "desc"), (W("history3", "stars") - 0.6, 1.35, "stars"), (E("history3") + 0.4, 1.4, "stars")],
             marks=[(W("history3", "stars") - 0.2, "stars", COBALT)], cursor=[(W("history3", "stars") - 0.2, "stars")]),

        page(S("ended") - 0.3, "frappe_repo", [(S("ended") - 0.3, 1.25, "release"), (W("ended", "November") - 0.3, 1.45, "release"), (E("ended") + 0.4, 1.5, "release")],
             marks=[(W("ended", "last"), "release", COBALT)], cursor=[(W("ended", "last"), "release")]),
        page(S("ended2") - 0.1, "frappe_forum", [(S("ended2") - 0.1, 1.1, "title"), (W("ended2", "unmaintained") - 0.5, 1.3, "owner"), (W("ended2", "archived") - 0.3, 1.3, "eol"), (E("ended2") + 0.4, 1.35, "eol")],
             marks=[(W("ended2", "unmaintained"), "owner", RED), (W("ended2", "archived"), "eol", RED)],
             cursor=[(W("ended2", "unmaintained"), "owner"), (W("ended2", "archived"), "eol")]),
        page(S("ended3") - 0.1, "frappe_repo", [(S("ended3") - 0.1, 1.35, "banner"), (W("ended3", "fix") - 0.5, 1.5, "banner"), (E("ended3") + 0.4, 1.55, "banner")],
             marks=[(W("ended3", "Read-only"), "banner", RED)], cursor=[(W("ended3", "Read-only"), "banner")]),

        page(S("new") - 0.3, "frappe_new_repo", [(S("new") - 0.3, 1.0, (1600, 800)), (W("new", "rebuilt"), 1.2, "desc"), (E("new") + 0.4, 1.25, "desc")],
             marks=[(W("new", "rebuilt"), "desc", COBALT)], cursor=[(W("new", "rebuilt"), "desc")]),
        still(S("new2") - 0.1, takes_card),
        page(S("new3") - 0.1, "frappe_cloud_pricing", [(S("new3") - 0.1, 1.05, "sites"), (W("new3", "ten") - 0.4, 1.35, "sites_price"), (E("new3") + 0.4, 1.4, "sites_price")],
             marks=[(W("new3", "ten"), "sites_price", RED)], cursor=[(W("new3", "ten"), "sites_price")]),
        page(S("new4") - 0.1, "frappe_new_repo", [(S("new4") - 0.1, 1.2, "releases"), (W("new4", "releases") - 0.3, 1.4, "releases"), (E("new4") + 0.4, 1.45, "releases")],
             marks=[(W("new4", "releases"), "releases", COBALT)], cursor=[(W("new4", "releases"), "releases")]),
        still(S("fair") - 0.1, fair_card),
        page(S("fair2") - 0.1, "frappe_new_repo", [(S("fair2") - 0.1, 1.0, (1600, 900)), (E("fair2") + 0.4, 1.1, (1600, 1100))]),

        still(S("changed") - 0.3, three_words()),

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
