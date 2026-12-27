"""Make "How to Do T4 Slips for a Small Business in Canada (2026 Tax Year)": what a T4 is and who needs one, the boxes that
matter worked out for one employee, what the employer pays on top, the deadline that moves to March 1, 2027, the late
penalties, the slips and the CRA's XML file made in Argo Books, sending it through Internet File Transfer, the employees'
copies, and the common mistakes. Its files go to work/t4/, and the video to work/videos/.

Usage:
    python t4_video.py voice              voices the script, or reads it from the cache, and measures it
    python t4_video.py frame 12 95        saves single frames to work/t4/check/
    python t4_video.py                    renders the video

The app's take is `yearend`, recorded from a copy of the released app into work/t4/takes (see README.md). The figures on
the cards are the ones that take prints and shows for the 2026 tax year, so record again and update them when the rates
change. Sources for every fact are in t4_sources.txt.
"""
import json
import subprocess
import sys
from pathlib import Path

import fitz
from PIL import Image, ImageDraw, ImageFilter

import bookkeeping_video as bv
import mac_video as mac
import make_video as mv
import qb_desktop_video as qd
import quickbooks_video as qv
import roundup as r
import taxes_video as tv

HERE = Path(__file__).resolve().parent
WORK = HERE / "work" / "t4"
TAKES = WORK / "takes"
OUT_FILE = HERE / "work" / "videos" / "video_23_t4_slips.mp4"
SLIP_PDF = TAKES / "slips" / "T4-2026" / "T4-2026-Maya-Torres.pdf"
# "local" is the free voice on this computer's GPU (local_voice.py), "azure" the Azure voice.
VOICE = "local"

PARTS = {
    "hook": "Every employer in Canada has the same deadline coming. Your T4 slips for 2026 are due to the CRA, and to every employee, by Monday, March 1st, 2027. Miss it, and the penalties start at 100 dollars, and can reach 2,500 dollars for each slip an employee doesn't get on time.",
    "hook2": "So in this video: what a T4 is and who needs one, the boxes that matter, worked out for one employee, the deadline and the penalties, then the whole thing done step by step, from the slips to the file you send the CRA. And at the end, the mistakes that catch people out.",
    "what": "First, what a T4 actually is. A T4, the Statement of Remuneration Paid, is a slip that shows what you paid an employee in the year, and what you took off their pay for the government. Here, the government means the CRA, the Canada Revenue Agency.",
    "what2": "Each employee gets a copy, so they can do their own tax return. And the CRA gets the same slips, with a T4 Summary that adds them all up. That's how the CRA checks that the money you held back from your staff's pay is the money you actually sent in.",
    "who": "So who needs one? You need a T4 for an employee if you took CPP, EI or income tax off their pay, or if you paid them more than 500 dollars in the year. That covers almost everyone on your payroll, including part-time staff and students, and people who left partway through the year.",
    "who2": "One thing it doesn't cover: contractors who send you an invoice. They aren't employees, so they don't get a T4.",
    "boxes": "Now the boxes. A T4 has a lot of them, but for most small businesses, only a handful matter. Let's fill them in for one employee.",
    "example": "Maya is a barista at a small café in Guelph, Ontario. She's paid a salary of 41,600 dollars a year, every two weeks. That's 26 pays of 1,600 dollars.",
    "box14": "Box 14 is employment income: everything you paid her in the year, before anything came off. For Maya, 41,600 dollars.",
    "box16": "Box 16 is her CPP contributions. CPP is the Canada Pension Plan, the government pension that everyone who works pays into. For 2026, it's 5.95 percent of what she earns above the first 3,500 dollars of the year. For Maya, that's 2,266 dollars and 94 cents.",
    "box16a": "Box 16A is the second CPP contribution, called CPP2. It's an extra 4 percent, but only on earnings between 74,600 dollars and 85,000 dollars. Maya earns less than that, so she has none.",
    "box18": "Box 18 is her EI premiums. EI is Employment Insurance, which pays people who lose their job, or take parental leave. In 2026, employees pay 1.63 percent of their pay, on up to 68,900 dollars of earnings. For Maya, 678 dollars and 8 cents.",
    "box22": "Box 22 is the income tax you held back from her pay, federal and Ontario together. For Maya, 4,644 dollars and 38 cents.",
    "box24": "And boxes 24 and 26 are the earnings her EI and CPP were worked out on. For most employees, they're the same as box 14.",
    "employer": "Now here's the part a lot of new employers miss. Those deductions came out of Maya's pay. But you pay a share too. You match her CPP, dollar for dollar, and you pay 1.4 times her EI. For Maya, that's another 3,216 dollars and 20 cents, on top of her salary.",
    "employer2": "Add it all up, and the CRA should have received 10,805 dollars and 60 cents for Maya during the year. That's the number your T4 Summary has to agree with.",
    "deadline": "Now the deadline. T4 slips are due on the last day of February, both to the CRA and to your employees. But for 2026 slips, February 28th, 2027 falls on a Sunday. When a deadline lands on a weekend, the CRA counts it as on time if it arrives by the next business day. So this year, the real deadline is Monday, March 1st, 2027.",
    "penalty": "Miss it, and there are two separate penalties. The first is for filing late with the CRA. With 5 slips or fewer, it's a flat 100 dollars. From 6 slips, it's charged by the day: up to 500 dollars for 6 to 10 slips, and more above that.",
    "penalty2": "The second one surprises people. Not giving an employee their slip on time is 25 dollars a day, for each slip, from 100 dollars up to 2,500. So a café with one employee, filing and handing out the slip 100 days late, could owe 2,600 dollars.",
    "penalty3": "And if you have more than 5 slips, you have to file them electronically. Filing on paper instead is a penalty of its own, starting at 125 dollars.",
    "app": "Now let's actually do it. I'll use Argo Books, because it makes the T4 slips from the pay runs you've already recorded, so there's nothing to type in twice. Payroll is part of Argo Books Premium, and there's a 14-day free trial.",
    "app2": "Here's the café's Pay runs page: 26 pay days in 2026, one every two weeks, all approved. Each one worked out Maya's CPP, EI and tax when it was run.",
    "app3": "Click Year end. It picks the tax year for you, 2026, from your pay runs.",
    "app4": "Type in your payroll account number. It's on your CRA statement: your 9-digit business number, then RP, then four digits. RP is your payroll account. Then, who the CRA should contact if there's a question.",
    "app5": "Scroll down, and there's Maya's slip, worked out from her 26 pay runs. 41,600 dollars of income, 2,266 dollars and 94 cents of CPP, 678 dollars and 8 cents of EI, and 4,644 dollars and 38 cents of tax. The same numbers we just went through.",
    "app6": "Below that is the year-end summary: the total income, the total held back from your employees, and the total that should have reached the CRA over the year, 10,805 dollars and 60 cents. Check it against what you actually sent. If they don't match, sort that out before you file.",
    "app7": "Click Download slips. It saves a T4 for each employee, and the T4 Summary, as PDFs.",
    "slip": "Here's Maya's. Her name, address and social insurance number, the café's payroll account, and every box we just went through.",
    "app8": "Then click Export for filing. That saves the XML file, the one the CRA's system reads. This is the file you send.",
    "file": "Now, sending it. The CRA takes the file through a service called Internet File Transfer. If you have My Business Account, the CRA's online account for businesses, log in and choose File a return. If you don't, you can log in with a Web Access Code instead.",
    "file2": "Then attach the XML file, and submit it. The CRA checks it on the spot. When it's accepted, you get a confirmation with a submission number. Save or print that page, because it won't be there later.",
    "copies": "The last step is giving each employee their copy, by the same deadline. On paper, give them two copies, in person, or by mail. If you want to email it, you need their consent first, in writing or electronically. And keep a copy of every slip and the summary with your records.",
    "mistakes": "Finally, the mistakes that catch people out.",
    "mistakes2": "One: missing the deadline, especially the employee's copy, at 25 dollars a day. Two: the wrong account number. It has to be your RP payroll account, not your GST account, which ends in RT. Three: totals that don't match what you sent the CRA during the year. Four: a missing or mistyped social insurance number. Five: filing more than 5 slips on paper. And six: forgetting someone who left during the year. They still need a T4 for what you paid them.",
    "recap": "So: a T4 for everyone you paid more than 500 dollars, or took deductions from. Boxes 14, 16, 18 and 22 are the ones to check. File with the CRA, and hand out the copies, by Monday, March 1st, 2027. And make sure the totals match what you sent during the year.",
    "ask": "Argo Books is free to download, and it's the first link in the description. Payroll, with the T4 slips and the CRA file, is part of Premium, with a 14-day free trial. There's no account to create, and your books stay on your own computer, on Windows, Mac or Linux.",
}
SECTIONS = {"what", "boxes", "deadline", "app", "file", "copies", "mistakes", "recap"}
CHAPTERS = [("hook", "T4 slips for 2026"), ("what", "1. What a T4 is, and who needs one"), ("boxes", "2. The boxes, for one employee"),
            ("employer", "What the employer pays on top"), ("deadline", "3. The deadline and the penalties"),
            ("app", "4. Making the T4s in Argo Books"), ("file", "5. Sending the XML file to the CRA"),
            ("copies", "6. Giving employees their copies"), ("mistakes", "7. Common mistakes"), ("recap", "Recap")]
SOFT_AMBER = (254, 243, 199)
AMBER = (217, 119, 6)
# Maya's slip as the yearend take worked it out, in the order the boxes are read.
BOXES = [("14", "Employment income", "$41,600.00", "Everything paid in the year, before deductions"),
         ("16", "Employee's CPP contributions", "$2,266.94", "5.95% of pay above the first $3,500"),
         ("16A", "Employee's second CPP (CPP2)", "$0.00", "4% of pay between $74,600 and $85,000 only"),
         ("18", "Employee's EI premiums", "$678.08", "1.63% of pay, on up to $68,900"),
         ("22", "Income tax deducted", "$4,644.38", "Federal and Ontario, from the CRA's tables"),
         ("24, 26", "EI insurable and CPP pensionable earnings", "$41,600.00", "Usually the same as box 14")]


def load_take(name):
    log = json.loads((TAKES / f"{name}.json").read_text())
    log["path"] = TAKES / f"{name}.mkv"
    return log


def hook_card(times):
    """The deadline as a date on a calendar page, then the two penalties for missing it."""
    def frame_at(t):
        frame = qv.backdrop().convert("RGBA")
        draw = ImageDraw.Draw(frame)
        draw.text((170, 150), "2026 T4 SLIPS", font=mv.font("Bold", 32), fill=mv.BLUE, anchor="ls")
        draw.text((170, 250), "Due to the CRA and your employees", font=mv.font("Bold", 74), fill=mv.INK, anchor="ls")

        def date(d):
            d.rounded_rectangle((170, 330, 650, 800), radius=30, fill=(255, 255, 255, 255), outline=qv.LINE + (255,), width=4)
            d.rounded_rectangle((170, 330, 650, 450), radius=30, fill=r.RED + (255,))
            d.rectangle((170, 410, 650, 450), fill=r.RED + (255,))
            d.text((410, 392), "MARCH 2027", font=mv.font("Bold", 46), fill=(255, 255, 255, 255), anchor="mm")
            d.text((410, 610), "1", font=mv.font("Bold", 230), fill=mv.INK + (255,), anchor="mm")
            d.text((410, 750), "Monday", font=mv.font("SemiBold", 48), fill=mv.GREY + (255,), anchor="mm")

        def late(d):
            d.rounded_rectangle((760, 360, 1750, 560), radius=28, fill=tv.SOFT_RED + (255,), outline=r.RED + (255,), width=4)
            d.text((810, 430), "Filed late with the CRA", font=mv.font("SemiBold", 46), fill=mv.INK + (255,), anchor="ls")
            d.text((810, 515), "From $100", font=mv.font("Bold", 70), fill=r.RED + (255,), anchor="ls")

        def slip(d):
            d.rounded_rectangle((760, 600, 1750, 800), radius=28, fill=tv.SOFT_RED + (255,), outline=r.RED + (255,), width=4)
            d.text((810, 670), "Employee's copy late", font=mv.font("SemiBold", 46), fill=mv.INK + (255,), anchor="ls")
            d.text((810, 755), "Up to $2,500 a slip", font=mv.font("Bold", 70), fill=r.RED + (255,), anchor="ls")
        for at, part in zip(times, (date, late, slip)):
            tv.appear(frame, t, at, part)
        draw.text((170, 1000), "T4: the slip showing what an employee was paid, and what came off their pay. CRA: Canada Revenue Agency.",
                  font=mv.font("Regular", 28), fill=mv.GREY, anchor="ls")
        return frame.convert("RGB")
    return frame_at


def flow_card(times):
    """The employer in the middle, the employee's copy to one side, and every slip plus the summary to the CRA."""
    def frame_at(t):
        frame = qv.backdrop().convert("RGBA")
        draw = ImageDraw.Draw(frame)
        draw.text((170, 150), "1. WHAT A T4 IS", font=mv.font("Bold", 32), fill=mv.BLUE, anchor="ls")
        draw.text((170, 250), "One slip, two copies", font=mv.font("Bold", 74), fill=mv.INK, anchor="ls")

        def you(d):
            d.rounded_rectangle((560, 330, 1360, 500), radius=28, fill=(255, 255, 255, 255), outline=qv.LINE + (255,), width=3)
            d.text((960, 390), "You, the employer", font=mv.font("Regular", 42), fill=mv.GREY + (255,), anchor="mm")
            d.text((960, 455), "A T4 for each employee", font=mv.font("Bold", 50), fill=mv.INK + (255,), anchor="mm")

        def employee(d):
            d.line((860, 510, 560, 620), fill=qv.LINE + (255,), width=6)
            d.rounded_rectangle((200, 620, 900, 880), radius=28, fill=tv.SOFT_GREEN + (255,), outline=qv.GREEN + (255,), width=4)
            d.text((550, 690), "Each employee", font=mv.font("SemiBold", 46), fill=qv.GREEN + (255,), anchor="mm")
            d.text((550, 770), "Their own T4", font=mv.font("Bold", 62), fill=mv.INK + (255,), anchor="mm")
            d.text((550, 835), "For their tax return", font=mv.font("Regular", 36), fill=mv.GREY + (255,), anchor="mm")

        def cra(d):
            d.line((1060, 510, 1360, 620), fill=qv.LINE + (255,), width=6)
            d.rounded_rectangle((1020, 620, 1720, 880), radius=28, fill=tv.SOFT_BLUE + (255,), outline=mv.BLUE + (255,), width=4)
            d.text((1370, 690), "The CRA", font=mv.font("SemiBold", 46), fill=mv.BLUE + (255,), anchor="mm")
            d.text((1370, 770), "Every T4 + the Summary", font=mv.font("Bold", 52), fill=mv.INK + (255,), anchor="mm")
            d.text((1370, 835), "To check what you sent in", font=mv.font("Regular", 36), fill=mv.GREY + (255,), anchor="mm")
        for at, part in zip(times, (you, employee, cra)):
            tv.appear(frame, t, at, part)
        draw.text((170, 1000), "CRA: Canada Revenue Agency, the federal tax agency.", font=mv.font("Regular", 28), fill=mv.GREY, anchor="ls")
        return frame.convert("RGB")
    return frame_at


def boxes_card(times):
    """Maya's T4 filled in a box at a time, the box being explained picked out, with what it is under the rows."""
    def frame_at(t):
        frame = qv.backdrop().convert("RGBA")
        draw = ImageDraw.Draw(frame)
        draw.text((170, 150), "2. THE BOXES THAT MATTER", font=mv.font("Bold", 32), fill=mv.BLUE, anchor="ls")
        draw.text((170, 250), "Maya's T4 for 2026", font=mv.font("Bold", 74), fill=mv.INK, anchor="ls")
        shown = sum(1 for at in times if t >= at)
        for n, (box, name, amount, note) in enumerate(BOXES):
            y = 300 + n * 100
            at = times[n]
            current = n == shown - 1

            def row(d, y=y, box=box, name=name, amount=amount, current=current):
                if current:
                    d.rounded_rectangle((140, y + 4, 1780, y + 92), radius=18, fill=tv.SOFT_BLUE + (255,))
                width = 150 if len(box) > 3 else 110
                d.rounded_rectangle((170, y + 22, 170 + width, y + 74), radius=12, fill=(mv.BLUE if current else mv.GREY) + (255,))
                d.text((170 + width / 2, y + 48), box, font=mv.font("Bold", 30), fill=(255, 255, 255, 255), anchor="mm")
                d.text((170 + width + 30, y + 48), name, font=mv.font("SemiBold" if current else "Regular", 44), fill=mv.INK + (255,), anchor="lm")
                d.text((1750, y + 48), amount, font=mv.font("Bold", 52), fill=(mv.BLUE if current else mv.INK) + (255,), anchor="rm")
            tv.appear(frame, t, at, row)
        if shown:
            draw.rounded_rectangle((140, 925, 1780, 1010), radius=20, fill=(255, 255, 255), outline=qv.LINE, width=3)
            draw.text((180, 968), "Box " + BOXES[shown - 1][0] + ": " + BOXES[shown - 1][3], font=mv.font("Regular", 40), fill=mv.GREY, anchor="lm")
        return frame.convert("RGB")
    return frame_at


def calendar_card(times):
    """The end of February 2027 as a calendar week: the 28th is a Sunday, so the deadline moves to Monday, March 1."""
    days = [("Mon", "22"), ("Tue", "23"), ("Wed", "24"), ("Thu", "25"), ("Fri", "26"), ("Sat", "27"), ("Sun", "28"), ("Mon", "1")]

    def frame_at(t):
        frame = qv.backdrop().convert("RGBA")
        draw = ImageDraw.Draw(frame)
        draw.text((170, 150), "3. THE DEADLINE", font=mv.font("Bold", 32), fill=mv.BLUE, anchor="ls")
        draw.text((170, 250), "The last day of February...", font=mv.font("Bold", 74), fill=mv.INK, anchor="ls")
        draw.text((170, 360), "FEBRUARY 2027", font=mv.font("Bold", 34), fill=mv.GREY, anchor="ls")
        draw.text((170 + 7 * 200, 360), "MARCH", font=mv.font("Bold", 34), fill=mv.GREY, anchor="ls")
        for n, (name, day) in enumerate(days):
            x0 = 170 + n * 200
            weekend = name in ("Sat", "Sun")
            draw.rounded_rectangle((x0, 390, x0 + 180, 600), radius=22, fill=(241, 245, 249) if weekend else (255, 255, 255),
                                   outline=qv.LINE, width=3)
            draw.text((x0 + 90, 440), name, font=mv.font("SemiBold", 36), fill=mv.GREY, anchor="mm")
            draw.text((x0 + 90, 530), day, font=mv.font("Bold", 80), fill=mv.INK, anchor="mm")

        def sunday(d):
            x0 = 170 + 6 * 200
            d.rounded_rectangle((x0, 390, x0 + 180, 600), radius=22, outline=r.RED + (255,), width=6)
            d.line((x0 + 30, 570, x0 + 150, 420), fill=r.RED + (255,), width=8)
            d.text((x0 + 90, 650), "A Sunday", font=mv.font("Bold", 40), fill=r.RED + (255,), anchor="mm")

        def monday(d):
            x0 = 170 + 7 * 200
            d.rounded_rectangle((x0, 390, x0 + 180, 600), radius=22, fill=tv.SOFT_GREEN + (255,), outline=qv.GREEN + (255,), width=6)
            d.text((x0 + 90, 440), "Mon", font=mv.font("SemiBold", 36), fill=qv.GREEN + (255,), anchor="mm")
            d.text((x0 + 90, 530), "1", font=mv.font("Bold", 80), fill=qv.GREEN + (255,), anchor="mm")
            d.rounded_rectangle((140, 730, 1780, 900), radius=28, fill=tv.SOFT_GREEN + (255,))
            d.text((180, 790), "2026 T4s are due", font=mv.font("SemiBold", 46), fill=mv.INK + (255,), anchor="ls")
            d.text((180, 870), "Monday, March 1, 2027", font=mv.font("Bold", 70), fill=qv.GREEN + (255,), anchor="ls")
            d.text((1740, 830), "To the CRA and to employees", font=mv.font("Regular", 38), fill=mv.GREY + (255,), anchor="rm")
        for at, part in zip(times, (sunday, monday)):
            tv.appear(frame, t, at, part)
        draw.text((170, 1000), "Source: CRA, When to file. A due date on a weekend moves to the next business day.",
                  font=mv.font("Regular", 28), fill=mv.GREY, anchor="ls")
        return frame.convert("RGB")
    return frame_at


def slip_card():
    """Maya's T4 as Argo Books saved it, the top of the page with every box, on a soft shadow."""
    page = fitz.open(SLIP_PDF)[0]
    pixmap = page.get_pixmap(dpi=220, clip=fitz.Rect(30, 30, page.rect.width - 30, 432))
    paper = Image.frombytes("RGB", (pixmap.width, pixmap.height), pixmap.samples)
    height = 860
    paper = paper.resize((round(paper.width * height / paper.height), height), Image.LANCZOS)
    card = Image.new("RGBA", (paper.width + 80, paper.height + 80), (0, 0, 0, 0))
    card.paste((0, 0, 0, 60), (40, 50, 40 + paper.width, 50 + paper.height))
    card = card.filter(ImageFilter.GaussianBlur(16))
    card.paste(paper, (40, 40))

    def frame_at(t):
        frame = qv.backdrop().convert("RGBA")
        frame.alpha_composite(card, ((1920 - card.width) // 2, (1080 - card.height) // 2 + 10))
        return frame.convert("RGB")
    return frame_at


def end_card():
    frame = qv.backdrop().convert("RGBA")
    draw = ImageDraw.Draw(frame)
    mark = Image.open(mv.ASSETS / "logo.png").convert("RGBA")
    mark = mark.resize((780, round(780 * mark.height / mark.width)), Image.LANCZOS)
    frame.alpha_composite(mark, ((1920 - 780) // 2, 300))
    draw.text((960, 560), "Free accounting for Windows, Mac and Linux", font=mv.font("SemiBold", 48), fill=mv.INK, anchor="mm")
    draw.text((960, 650), "argorobots.com", font=mv.font("Bold", 70), fill=mv.BLUE, anchor="mm")
    draw.text((960, 750), "Payroll and T4s are in Premium, with a 14-day free trial.", font=mv.font("Regular", 36), fill=mv.GREY, anchor="mm")
    return frame.convert("RGB")


def shot_list(v):
    S, E, W = v.start, v.end, v.at

    def take(at, mark, offset, keys, until=None):
        shot = {"at": at, "take": "yearend", "from": (mark, offset), "keys": keys}
        if until:
            shot["until"] = until
        return shot

    def still(at, image):
        return {"at": at, "still": image}

    def step(key, number, name, kind):
        return {**still(S(key) - 0.3, mac.section_card(number, name, kind)), "section": True}

    hook = hook_card([S("hook") + 0.2, W("hook", "start"), W("hook", "2,500") - 0.2])
    inside = bv.reveal("In this video", [(1, "What a T4 is, and who needs one"), (2, "The boxes that matter, for one employee"),
                                         (3, "The deadline and the penalties"), (4, "Step by step: the slips and the CRA file"),
                                         (5, "The mistakes that catch people out")],
                       [W("hook2", "what"), W("hook2", "boxes"), W("hook2", "deadline"), W("hook2", "step"), W("hook2", "mistakes")],
                       kicker="T4 slips")
    slip = slip_card()
    flow = flow_card([S("what2") + 0.1, W("what2", "employee"), W("what2", "CRA")])
    who = bv.reveal("Who needs a T4", [
        ("yes", "You took CPP, EI or income tax off their pay"), ("yes", "Or you paid them more than $500 in the year"),
        ("yes", "Part-time staff, students, and people who left"), ("no", "Contractors who send you an invoice")],
        [W("who", "took"), W("who", "paid"), W("who", "part-time"), S("who2") + 0.3],
        footnote="Source: CRA, T4 slip. The $500 limit is the CRA's administrative policy.", kicker="1. Who needs one")
    maya = tv.ledger("Maya, a barista in Guelph, Ontario", [
        (W("example", "salary"), "Salary", "$41,600", "plain"),
        (W("example", "every"), "Paid every two weeks", "26 pays", "plain"),
        (W("example", "1,600"), "Each pay, before deductions", "$1,600", "total")], kicker="2. One employee, worked out")
    boxes = boxes_card([S("box14") + 0.1, S("box16") + 0.1, S("box16a") + 0.1, S("box18") + 0.1, S("box22") + 0.1, S("box24") + 0.1])
    on_top = tv.ledger("What you pay on top", [
        (W("employer", "match"), "Your CPP: the same as hers", "$2,266.94", "plain"),
        (W("employer", "1.4"), "Your EI: 1.4 times hers", "$949.26", "plain"),
        (W("employer", "another"), "On top of her $41,600 salary", "$3,216.20", "total")], kicker="The employer's share")
    sent = tv.ledger("Sent to the CRA for Maya in 2026", [
        (S("employer2") + 0.1, "Held back from her pay: CPP, EI and tax", "$7,589.40", "plain"),
        (S("employer2") + 0.6, "Your share: CPP and EI", "$3,216.20", "plain"),
        (W("employer2", "received"), "Total for the year", "$10,805.60", "total")], kicker="The employer's share",
        footnote="Worked out by Argo Books from 26 pay runs with the CRA's 2026 rates.")
    calendar = calendar_card([W("deadline", "Sunday"), W("deadline", "real")])
    late = tv.ledger("Filing late with the CRA", [
        (W("penalty", "fewer"), "1 to 5 slips", "$100 flat", "plain"),
        (W("penalty", "6", 2), "6 to 10 slips: $5 a day", "up to $500", "plain"),
        (W("penalty", "more"), "11 to 50 slips: $10 a day", "up to $1,000", "plain")], kicker="3. The penalties",
        footnote="Source: CRA, When to file (the late-filing penalty under the CRA's relieving policy for T4 slips).")
    copy_late = tv.ledger("Employee's copy late", [
        (W("penalty2", "25"), "For each slip, each day", "$25", "minus"),
        (W("penalty2", "100"), "At least $100, at most", "$2,500", "minus"),
        (W("penalty2", "cafe"), "One employee, 100 days late: $100 + $2,500", "$2,600", "total")], kicker="3. The penalties",
        footnote="Source: CRA, Distribute the slips to employees or recipients.")
    paper = bv.reveal("More than 5 slips?", [("yes", "You have to file electronically"), ("no", "On paper instead: a penalty from $125")],
                      [S("penalty3") + 0.3, W("penalty3", "paper")],
                      footnote="Source: CRA, How to file. $125 is for 6 to 50 slips.", kicker="3. The penalties")
    sending = bv.reveal("Send it through Internet File Transfer", [
        (1, "Log in to My Business Account and choose File a return"), (None, "No account? Log in with a Web Access Code"),
        (2, "Attach the XML file and submit it"), (3, "The CRA checks it on the spot"),
        (4, "Save the confirmation with its submission number")],
        [W("file", "My"), W("file", "Web"), S("file2") + 0.2, W("file2", "checks"), W("file2", "confirmation")],
        footnote="Source: CRA, Internet File Transfer (XML) reference guide.", kicker="5. Send it to the CRA")
    copies = bv.reveal("Each employee's copy, by March 1", [
        ("yes", "On paper: two copies, in person or by mail"), ("yes", "By email: only with their consent first"),
        ("yes", "Keep a copy of every slip and the summary")],
        [W("copies", "paper"), W("copies", "want"), W("copies", "keep")],
        footnote="Source: CRA, Distribute the slips to employees or recipients.", kicker="6. Give employees their copies")
    mistakes = bv.reveal("Common mistakes", [
        ("no", "Missing the deadline, especially the employee's copy"), ("no", "The wrong account number: use RP, not RT"),
        ("no", "Totals that don't match what you sent the CRA"), ("no", "A missing or mistyped social insurance number"),
        ("no", "More than 5 slips filed on paper"), ("no", "Forgetting someone who left during the year")],
        [W("mistakes2", "Missing") - 0.3, W("mistakes2", "wrong") - 0.3, W("mistakes2", "totals") - 0.3, W("mistakes2", "missing", 2) - 0.3,
         W("mistakes2", "filing") - 0.3, W("mistakes2", "forgetting") - 0.3], kicker="7. Common mistakes")
    recap = bv.reveal("Recap", [
        (1, "A T4 for everyone you paid over $500, or took deductions from"), (2, "Check boxes 14, 16, 18 and 22"),
        (3, "File and hand out copies by Monday, March 1, 2027"), (4, "Totals must match what you sent during the year")],
        [W("recap", "T4"), W("recap", "Boxes"), W("recap", "File"), W("recap", "make")], kicker="T4 slips")

    details = (1.55, 1600, 880)
    rows = (1.9, 1625, 1270)
    shots = [
        still(0.0, hook),
        still(S("hook2") - 0.1, inside),

        step("what", 1, "What a T4 is", "And who needs one"),
        still(W("what", "Statement") - 0.4, slip),
        still(S("what2") - 0.1, flow),
        still(S("who") - 0.1, who),

        step("boxes", 2, "The boxes that matter", "One employee, worked out"),
        still(S("example") - 0.1, maya),
        still(S("box14") - 0.1, boxes),
        still(S("employer") - 0.1, on_top),
        still(S("employer2") - 0.1, sent),

        step("deadline", 3, "The deadline", "And what missing it costs"),
        still(W("deadline", "last") - 0.3, calendar),
        still(S("penalty") - 0.1, late),
        still(S("penalty2") - 0.1, copy_late),
        still(S("penalty3") - 0.1, paper),

        step("app", 4, "Making the T4s", "In Argo Books, step by step"),
        take(S("app2") - 0.2, "payruns", 0.0, [("payruns", 0.0, 1.0, 1600, 900), ("payruns", 4.0, 1.25, 1850, 950),
                                                ("click_yearend", -0.6, 1.3, 1950, 850)], until=("click_yearend", -0.4)),
        take(S("app3") - 0.2, "click_yearend", -0.9, [("click_yearend", -0.9, 1.3, 1950, 850), ("yearend", 0.5, 1.3, 1600, 900)],
             until=("click_account", -0.6)),
        take(S("app4") - 0.2, "click_account", -0.9, [("click_account", -0.9) + details, ("typing", 0.0, 2.1, 1250, 760),
                                                      ("typed", 0.6, 2.1, 1250, 760), ("contact", -0.4) + details], until=("scroll", 0.0)),
        take(S("app5") - 0.2, "scroll", 0.2, [("scroll", 0.2, 1.5, 1600, 1000), ("rows", 0.0) + rows, ("look_income", 0.0) + rows,
                                              ("look_tax", 1.0, 1.95, 1625, 1270)], until=("look_remitted", -0.6)),
        take(S("app6") - 0.2, "look_remitted", -0.8, [("look_remitted", -0.8, 1.9, 1625, 1340), ("look_remitted", 2.5, 1.95, 1625, 1360)],
             until=("click_slips", -0.9)),
        take(S("app7") - 0.2, "click_slips", -0.9, [("click_slips", -0.9, 1.75, 1625, 1400), ("slips_saved", 0.3, 1.75, 1625, 1420)],
             until=("click_export", -0.9)),
        still(S("slip") - 0.1, slip),
        take(S("app8") - 0.2, "click_export", -0.9, [("click_export", -0.9, 1.75, 1625, 1420), ("xml_saved", 0.4, 1.75, 1625, 1420)]),

        step("file", 5, "Send it to the CRA", "Internet File Transfer"),
        still(S("file") + 0.6, sending),

        step("copies", 6, "Employees' copies", "By the same deadline"),
        still(S("copies") + 0.4, copies),

        step("mistakes", 7, "Common mistakes", "What catches people out"),
        still(S("mistakes2") - 0.1, mistakes),

        still(S("recap") - 0.3, recap),
        still(S("ask") - 0.1, end_card()),
    ]
    shots.sort(key=lambda s: s["at"])
    # A section's title stays up long enough to read, even when the voice moves on quickly.
    for card, following in zip(shots, shots[1:]):
        if card.get("section"):
            following["at"] = max(following["at"], card["at"] + tv.SECTION_HOLD)
    outro = float(subprocess.run(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", str(r.OUTRO)],
                                 capture_output=True, text=True, check=True).stdout)
    shots.append({"at": v.length + 1.0, "outro": True})
    shots.append({"at": v.length + 1.0 + outro, "stop": True})
    return shots


def main():
    v = mac.Voice(PARTS, SECTIONS, WORK, VOICE)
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
        pages, sprites = qd.Pages(), {}
        for second in map(float, sys.argv[2:]):
            frame = qd.frame_at(shots, second, pages, sprites, load_take)
            if frame is not None:
                frame.save(folder / f"f{second:06.1f}.png")
        return
    picture = WORK / "picture.mp4"
    spoken = qd.render(shots, picture, load_take)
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
