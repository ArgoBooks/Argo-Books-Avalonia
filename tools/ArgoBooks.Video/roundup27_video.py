"""Make YouTube video 22, "5 Best Free Accounting Software for Small Business (2027)": five genuinely free plans,
what each includes, and each one's catch, verified on their own pricing pages in December 2026, narrated by an
Azure voice.

Usage:
  python roundup27_video.py voice            fetches and measures the voice, and prints when each part starts
  python roundup27_video.py frame 12 95      saves single frames at those seconds to work/roundup27/check/
  python roundup27_video.py                  renders the video

It needs the pages captured with `node capture_pages.js work/roundup27/pages wave zoho zipbooks argo_home
argo_downloads argo_pricing gnucash_release`, the wave_pricing and wave_faq pages from video 21, the gnucash_home and
gnucash_features pages from the Mac video (gnucash.org refused connections in December 2026, and those two pages are
static), and the takes recorded for videos 16 and 17. The finished video and its captions go to work/videos/.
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
WORK = HERE / "work" / "roundup27"
OUT_FILE = HERE / "work" / "videos" / "video_22_free_accounting_software_2027.mp4"
FPS = r.FPS
SIZE = (1920, 1080)
COBALT, RED = r.COBALT, r.RED

PARTS = {
    "hook": "Search for free accounting software, and most of what you find is a free trial with a clock on it, or a free plan that quits the moment your business gets real. So here are five that are actually free, and I checked every price and every limit on their own pricing pages this week, December 2026.",
    "hook2": "Quick disclosure before the list: one of the five is mine. I make Argo Books, so when we get there, judge accordingly. For each one, I'll tell you who it's best for, what free really includes, and the catch. Every free plan has a catch.",
    "wave": "First, the famous one: Wave. It's Canadian, backed by H&R Block, and the free plan is genuinely free: unlimited invoices, unlimited estimates, bills and bookkeeping records, no trial clock. If your business is mostly invoicing customers and getting paid, Wave earns its recommendations.",
    "wave2": "The catch is everything around the invoicing. Auto-importing your bank transactions is a Pro feature, twenty-five Canadian dollars a month. Scanning receipts is an add-on, eleven dollars a month on top. Payroll is paid. And live support arrives only once you're paying for something.",
    "wave3": "And Wave is cloud only. Your books are an account you log into, not a file you hold. I published a full review of Wave this month, so if Wave is your front-runner, that's linked below.",
    "gnucash": "Number two is the opposite philosophy: GnuCash. Free and open source, licensed under the GPL, and it's a desktop app for Windows, Mac and Linux. Your books live in a file on your own computer, and nobody can put a meter on a file.",
    "gnucash2": "This is real double-entry accounting, the kind your accountant does: every transaction debits one account and credits another. You get a checkbook-style register, customer and vendor tracking, invoicing and bill payment. And don't let the nineties website fool you: a new stable release shipped in December 2026. This thing is alive.",
    "gnucash3": "The catch is the learning curve. GnuCash expects you to learn accounting, and the interface was built by engineers, for engineers. If debits and credits don't scare you, it's the most capable free software on this list. If they do, keep watching.",
    "zoho": "Number three: Zoho Books, the most polished cloud option on the list. The free plan costs nothing and includes a lot: invoices, quotes, expenses, online payments, a customer portal, payment reminders, and even receipt scanning, the thing Wave charges for.",
    "zoho2": "The catches are about size. Their words, not mine: it's for solopreneurs and micro businesses. A thousand invoices a year, one user plus your accountant, and the day you want your bank feeding in automatically, that's the Standard plan at twenty Canadian a month.",
    "zipbooks": "Number four: ZipBooks, the simplest one here. The free Starter plan sends unlimited invoices to unlimited customers, takes card payments through Square or PayPal, and shows you basic reports. If you just want to bill people and see what came in, this is the least software you can get away with.",
    "zipbooks2": "The catch: you get one connected bank account. And the conveniences, recurring invoices, automatic reminders, time tracking, those live on the Smarter plan at fifteen dollars a month.",
    "argo": "And number five is mine: Argo Books, so remember the disclosure. It's a desktop app for Windows, Mac and Linux. There's no account to create, your books are a file on your own computer, and it works offline.",
    "argo2": "The free plan meters by month instead of by feature: twenty-five invoices, ten receipt scans, twenty-five bank statement imports, every month, free forever. The point is that the features the cloud apps charge extra for are included.",
    "argo3": "Photograph a receipt and drop it in, and the scan fills in the store, the date, the total and each line item, and the photo stays attached to the expense.",
    "argo4": "Import a bank statement, and it checks your books against what the bank says, line by line, so nothing goes missing.",
    "argo5": "Past the limits, Premium is fifteen Canadian a month, and it includes Canadian payroll with T4 slips. But the free plan has no clock on it either.",
    "verdict": "So, which one? If you invoice a lot and live happily in a browser: Wave. If you want real accounting and total control, and you'll climb the hill: GnuCash. If you want the polished cloud system while you're small: Zoho Books. If you just want to bill people: ZipBooks.",
    "verdict2": "And if you want your books in a file you own, with the receipt scanning and the bank matching free, that's exactly what I built Argo Books to be. Every link is below, including Wave's, and my full Wave review.",
    "verdict3": "Whichever you pick, read its pricing page the way we just did, because the caps and the add-ons are where free plans go to die. And keep your books somewhere you can always reach them.",
}
SECTIONS = {"wave", "gnucash", "zoho", "zipbooks", "argo", "verdict"}
CHAPTERS = [("hook", "Five that are actually free"), ("wave", "Wave: unlimited free invoicing"),
            ("gnucash", "GnuCash: open source, free forever"), ("zoho", "Zoho Books: the polished free cloud plan"),
            ("zipbooks", "ZipBooks: invoice and get paid"), ("argo", "Argo Books: your books on your own computer"),
            ("verdict", "Which one should you pick?")]

PAGE_FOLDERS = {"wave_pricing": HERE / "work" / "wave" / "pages", "wave_faq": HERE / "work" / "wave" / "pages",
                "gnucash_home": HERE / "work" / "mac" / "pages", "gnucash_features": HERE / "work" / "mac" / "pages"}
TAKES = {name: HERE / "work" / "books" / "takes" for name in ("receipt", "matching", "reports")}
TAKES.update({name: HERE / "work" / "qbvideo" / "takes" for name in ("welcome", "tour")})

WAVE_THUMB = Path(r"C:\Users\evand\Desktop\Pictures\Argo\Argo Books\Videos\Video 21 - Wave Accounting Review\Thumbnail\thumbnail.png")

# Azure writes these as digits too, so the script's spelled-out prices can be looked up by word.
mac.NUMBERS.update({"eleven": "11", "fifteen": "15", "twenty": "20", "twenty-five": "25", "thousand": "1,000"})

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

def wave_review_card():
    """The Wave review's thumbnail, held up while the voice points to the full review."""
    frame = qv.backdrop().convert("RGBA")
    draw = ImageDraw.Draw(frame)
    thumb = Image.open(WAVE_THUMB).convert("RGBA").resize((1180, 664), Image.LANCZOS)
    shadow = Image.new("RGBA", (thumb.width + 60, thumb.height + 60), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle((30, 36, shadow.width - 24, shadow.height - 18), radius=24, fill=(15, 23, 42, 60))
    frame.alpha_composite(shadow, ((1920 - shadow.width) // 2, 120 - 30))
    frame.alpha_composite(thumb, ((1920 - 1180) // 2, 120))
    draw.text((960, 880), "The full Wave review is linked below.", font=mv.font("SemiBold", 44), fill=mv.INK, anchor="mm")
    return frame.convert("RGB")


ROWS = [("Wave", "Unlimited invoicing, in the cloud", "Bank, receipts, payroll: paid"),
        ("GnuCash", "Everything, free forever", "You'll learn real accounting"),
        ("Zoho Books", "Polished; 1,000 invoices a year", "One user; bank feed paid"),
        ("ZipBooks", "Unlimited invoices, get paid", "One bank; automation paid"),
        ("Argo Books", "Desktop file; scans and bank free", "Monthly caps; no mobile app")]


def recap(lit):
    """The five side by side, with the one the voice is on lit while it talks about it."""
    def frame_at(t):
        frame = qv.backdrop()
        draw = ImageDraw.Draw(frame)
        draw.text((150, 170), "So which one should you pick?", font=mv.font("Bold", 64), fill=mv.INK, anchor="ls")
        heads, xs = ["", "The free plan", "The catch"], [150, 640, 1300]
        for x, head in zip(xs, heads):
            draw.text((x, 265), head, font=mv.font("Bold", 32), fill=mv.GREY, anchor="ls")
        y = 295
        on = next((rows for at, rows in reversed(lit) if t >= at), set())
        for n, row in enumerate(ROWS):
            if n in on:
                draw.rounded_rectangle((120, y + 5, 1800, y + 124), radius=16, fill=(219, 234, 254), outline=mv.BLUE, width=4)
            colour = mv.INK if not on or n in on else (148, 163, 184)
            draw.text((xs[0], y + 64), row[0], font=mv.font("Bold", 42), fill=colour, anchor="lm")
            for x, text in zip(xs[1:], row[1:]):
                draw.text((x, y + 64), text, font=mv.font("Regular", 34), fill=colour, anchor="lm")
            y += 130
            draw.line((150, y, 1770, y), fill=qv.LINE, width=2)
        draw.text((150, 1010), "As each stands in December 2026.", font=mv.font("Regular", 28), fill=mv.GREY, anchor="ls")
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
        (1, "Five free plans, checked on their own pricing pages"),
        (2, "What each one includes, and its catch"),
        (3, "One of them lives on your own computer")], kicker="Free accounting software for 2027")

    shots = [
        # The hook: a quick walk across the pricing pages themselves.
        page(0.0, "zipbooks", [(0.0, 1.0, (1600, 900)), (W("hook", "trial") - 0.3, 1.0, (1600, 1500))]),
        page(W("hook", "trial"), "wave_pricing", [(W("hook", "trial"), 1.0, (1600, 700)), (W("hook", "quits") - 0.2, 1.0, (1600, 1000))]),
        page(W("hook", "quits"), "zoho", [(W("hook", "quits"), 1.0, (1600, 900)), (W("hook", "five") - 0.2, 1.0, (1600, 1200))]),
        page(W("hook", "five"), "argo_pricing", [(W("hook", "five"), 1.0, (1600, 900)), (W("hook", "checked") - 0.2, 1.05, (1600, 1100))]),
        page(W("hook", "checked"), "zoho", [(W("hook", "checked"), 1.2, "faq_invoices"), (E("hook") + 0.4, 1.3, "faq_invoices")],
             cursor=[(W("hook", "limit"), "faq_invoices")]),
        still(S("hook2") - 0.1, lineup),

        # 1. Wave.
        page(S("wave") - 0.3, "wave_pricing",
             [(S("wave") - 0.3, 1.0, (1600, 700)), (W("wave", "genuinely") - 0.5, 1.15, "starter_price"),
              (W("wave", "unlimited") - 0.3, 1.3, "starter_unlimited"), (E("wave") + 0.4, 1.35, "starter_unlimited")],
             marks=[(W("wave", "genuinely"), "starter_price", COBALT), (W("wave", "unlimited"), "starter_unlimited", COBALT)],
             cursor=[(W("wave", "genuinely"), "starter_price"), (W("wave", "unlimited"), "starter_unlimited")]),
        page(S("wave2") - 0.1, "wave_pricing",
             [(S("wave2") - 0.1, 1.05, "pro"), (W("wave2", "transactions") - 0.8, 1.3, "pro_bank"),
              (W("wave2", "Canadian") - 0.5, 1.3, "pro_price"), (W("wave2", "receipts") - 0.5, 1.2, "receipts_row"),
              (W("wave2", "Payroll") - 0.5, 1.2, "payroll_row"), (W("wave2", "support") - 0.5, 1.25, "support_row"),
              (E("wave2") + 0.4, 1.3, "support_row")],
             marks=[(W("wave2", "transactions") - 0.3, "pro_bank", RED), (W("wave2", "Canadian"), "pro_price", RED),
                    (W("wave2", "eleven"), "receipts_addon", RED), (W("wave2", "Payroll") + 0.3, "payroll_price", RED),
                    (W("wave2", "support"), "support_row", RED)],
             cursor=[(W("wave2", "transactions") - 0.3, "pro_bank"), (W("wave2", "Canadian"), "pro_price"),
                     (W("wave2", "eleven"), "receipts_addon"), (W("wave2", "Payroll") + 0.3, "payroll_price"),
                     (W("wave2", "support"), "support_row")]),
        page(S("wave3") - 0.1, "wave_faq",
             [(S("wave3") - 0.1, 1.1, "install_q"), (W("wave3", "account") - 0.5, 1.3, "web_based"), (W("wave3", "review") - 0.2, 1.35, "web_based")],
             marks=[(W("wave3", "cloud"), "web_based", COBALT)], cursor=[(W("wave3", "cloud"), "web_based")]),
        still(W("wave3", "review") - 0.3, wave_review_card()),

        # 2. GnuCash.
        page(S("gnucash") - 0.3, "gnucash_home",
             [(S("gnucash") - 0.3, 1.0, (1600, 650)), (W("gnucash", "GPL") - 0.5, 1.1, (1600, 800)), (E("gnucash") + 0.4, 1.15, (1600, 950))]),
        page(S("gnucash2") - 0.1, "gnucash_features",
             [(S("gnucash2") - 0.1, 1.05, "double_entry"), (W("gnucash2", "register") - 0.5, 1.2, "register"),
              (W("gnucash2", "invoicing") - 0.8, 1.2, "register"), (W("gnucash2", "website") - 0.6, 1.1, "double_entry")],
             marks=[(W("gnucash2", "debits") - 0.3, "double_entry", COBALT), (W("gnucash2", "register"), "register", COBALT)],
             cursor=[(W("gnucash2", "debits") - 0.3, "double_entry"), (W("gnucash2", "register"), "register")]),
        page(W("gnucash2", "website") - 0.3, "gnucash_release",
             [(W("gnucash2", "website") - 0.3, 1.1, "title"), (W("gnucash2", "shipped") - 0.3, 1.2, "announce"), (E("gnucash2") + 0.4, 1.25, "announce")],
             marks=[(W("gnucash2", "stable") - 0.2, "title", COBALT), (W("gnucash2", "shipped"), "announce", COBALT)],
             cursor=[(W("gnucash2", "stable") - 0.2, "title"), (W("gnucash2", "shipped"), "announce")]),
        page(S("gnucash3") - 0.1, "gnucash_release",
             [(S("gnucash3") - 0.1, 1.15, (1600, 1100)), (W("gnucash3", "engineers") - 0.5, 1.2, (1600, 1500)),
              (E("gnucash3") + 0.4, 1.2, (1600, 1750))]),

        # 3. Zoho Books.
        page(S("zoho") - 0.3, "zoho",
             [(S("zoho") - 0.3, 1.0, (1600, 900)), (W("zoho", "nothing") - 0.5, 1.15, "free_card"),
              (W("zoho", "portal") - 0.8, 1.25, "portal"), (W("zoho", "receipt") - 0.5, 1.25, "autoscans"),
              (E("zoho") + 0.4, 1.3, "autoscans")],
             marks=[(W("zoho", "nothing"), "free_price", COBALT), (W("zoho", "portal"), "portal", COBALT),
                    (W("zoho", "reminders"), "reminders", COBALT), (W("zoho", "receipt"), "autoscans", COBALT)],
             cursor=[(W("zoho", "nothing"), "free_price"), (W("zoho", "portal"), "portal"),
                     (W("zoho", "reminders"), "reminders"), (W("zoho", "receipt"), "autoscans")]),
        page(S("zoho2") - 0.1, "zoho",
             [(S("zoho2") - 0.1, 1.15, "free_card"), (W("zoho2", "invoices") - 0.5, 1.25, "faq_invoices"),
              (W("zoho2", "user") - 0.5, 1.2, "free_users"), (W("zoho2", "bank") - 0.5, 1.15, "bank_feeds"),
              (E("zoho2") + 0.4, 1.2, "standard_price")],
             marks=[(W("zoho2", "solopreneurs"), "free_card", COBALT), (W("zoho2", "invoices"), "faq_invoices", RED),
                    (W("zoho2", "user"), "free_users", RED), (W("zoho2", "feeding"), "bank_feeds", RED),
                    (W("zoho2", "Standard"), "standard_price", RED)],
             cursor=[(W("zoho2", "invoices"), "faq_invoices"), (W("zoho2", "user"), "free_users"),
                     (W("zoho2", "feeding"), "bank_feeds"), (W("zoho2", "Standard"), "standard_price")]),

        # 4. ZipBooks.
        page(S("zipbooks") - 0.3, "zipbooks",
             [(S("zipbooks") - 0.3, 1.0, (1600, 1300)), (W("zipbooks", "unlimited") - 0.3, 1.25, "unlimited_invoices"),
              (W("zipbooks", "Square") - 0.5, 1.25, "payments"), (W("zipbooks", "reports") - 0.5, 1.25, "reports"),
              (E("zipbooks") + 0.4, 1.15, "starter")],
             marks=[(W("zipbooks", "unlimited"), "unlimited_invoices", COBALT), (W("zipbooks", "customers"), "unlimited_contacts", COBALT),
                    (W("zipbooks", "Square"), "payments", COBALT), (W("zipbooks", "reports"), "reports", COBALT)],
             cursor=[(W("zipbooks", "unlimited"), "unlimited_invoices"), (W("zipbooks", "customers"), "unlimited_contacts"),
                     (W("zipbooks", "Square"), "payments"), (W("zipbooks", "reports"), "reports")]),
        page(S("zipbooks2") - 0.1, "zipbooks",
             [(S("zipbooks2") - 0.1, 1.2, "one_bank"), (W("zipbooks2", "recurring") - 0.5, 1.15, "recurring"),
              (W("zipbooks2", "fifteen") - 0.5, 1.2, "smarter_price"), (E("zipbooks2") + 0.4, 1.25, "smarter_price")],
             marks=[(W("zipbooks2", "one"), "one_bank", RED), (W("zipbooks2", "recurring"), "recurring", RED),
                    (W("zipbooks2", "reminders"), "reminders", RED), (W("zipbooks2", "time"), "time", RED),
                    (W("zipbooks2", "fifteen"), "smarter_price", RED)],
             cursor=[(W("zipbooks2", "one"), "one_bank"), (W("zipbooks2", "recurring"), "recurring"),
                     (W("zipbooks2", "reminders"), "reminders"), (W("zipbooks2", "time"), "time"),
                     (W("zipbooks2", "fifteen"), "smarter_price")]),

        # 5. Argo Books.
        page(S("argo") - 0.3, "argo_downloads",
             [(S("argo") - 0.3, 1.0, (1600, 1000)), (W("argo", "Windows"), 1.3, "mac"), (W("argo", "account") - 0.3, 1.3, "no_account"),
              (W("argo", "offline") - 0.5, 1.3, "no_account")],
             marks=[(W("argo", "Windows"), "windows", COBALT), (W("argo", "Mac"), "mac", COBALT), (W("argo", "Linux"), "linux", COBALT),
                    (W("argo", "account"), "no_account", COBALT)],
             cursor=[(W("argo", "Windows"), "windows"), (W("argo", "account"), "no_account")]),
        take(W("argo", "offline") - 0.2, "welcome", "start", 0.0, [("start", 0.0, 1.0, 1600, 900)]),
        page(S("argo2") - 0.1, "argo_pricing",
             [(S("argo2") - 0.1, 1.1, "free_card"), (W("argo2", "invoices") - 0.5, 1.25, "free_invoices"),
              (W("argo2", "scans") - 0.5, 1.25, "free_scans"), (W("argo2", "statement") - 0.5, 1.25, "free_bank"),
              (E("argo2") + 0.4, 1.2, "free_card")],
             marks=[(W("argo2", "invoices"), "free_invoices", COBALT), (W("argo2", "scans"), "free_scans", COBALT),
                    (W("argo2", "statement"), "free_bank", COBALT)],
             cursor=[(W("argo2", "invoices"), "free_invoices"), (W("argo2", "scans"), "free_scans"),
                     (W("argo2", "statement"), "free_bank")]),
        take(S("argo3") - 0.1, "receipt", "drop_zone", -0.6,
             [("drop_zone", -0.6, 1.3, 1600, 960), ("dropped", 0.0, 1.35, 1600, 960)], until=("scanning", 0.6)),
        take(W("argo3", "fills") - 0.3, "receipt", "scan_done", 0.0,
             [("scan_done", 0.0, 1.15, 1600, 930), ("look_total", 0.0, 1.45, 2200, 600), ("look_items", 0.4, 1.3, 2000, 1250)],
             until=("click_products", -0.4)),
        take(S("argo4") - 0.1, "matching", "page", 0.5,
             [("page", 0.5, 1.05, 1700, 950), ("click_import", 0.0, 1.15, 2400, 850), ("prompt", 0.3, 1.8, 1600, 930)],
             until=("click_choose", 0.1)),
        take(W("argo4", "checks") - 0.2, "matching", "click_choose", -0.6,
             [("click_choose", -0.6, 1.8, 1600, 930), ("imported", 0.3, 2.0, 1600, 920), ("matched", 0.0, 1.1, 1700, 1000)],
             until=("look_matched", 1.0)),
        page(S("argo5") - 0.1, "argo_pricing",
             [(S("argo5") - 0.1, 1.1, "premium_card"), (W("argo5", "Premium") - 0.3, 1.25, "premium_price"),
              (W("argo5", "clock") - 0.8, 1.15, "free_card"), (E("argo5") + 0.4, 1.2, "free_card")],
             marks=[(W("argo5", "Premium"), "premium_price", COBALT), (W("argo5", "clock") - 0.3, "free_card", COBALT)],
             cursor=[(W("argo5", "Premium"), "premium_price"), (W("argo5", "clock") - 0.3, "free_card")]),

        # The recap, each row lit as it is named.
        still(S("verdict") - 0.3, recap([(W("verdict", "invoice"), {0}), (W("verdict", "real"), {1}),
                                         (W("verdict", "polished"), {2}), (W("verdict", "bill"), {3}), (S("verdict2"), {4})])),
        page(S("verdict3") - 0.1, "zoho", [(S("verdict3") - 0.1, 1.0, (1600, 900)), (W("verdict3", "keep") - 0.4, 1.05, (1600, 1100))]),
        still(W("verdict3", "die") + 0.4, end_card()),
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
