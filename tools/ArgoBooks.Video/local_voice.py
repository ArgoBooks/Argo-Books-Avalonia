"""The free local narration voice: Chatterbox (MIT) cloning a 50/50 blend of Kokoro's am_puck and am_fenrir voices
(Apache 2.0), with every sentence checked against the script, and timed word by word, by faster-whisper.

The renderers call lines() or short_voice(). Lines already voiced are read from work/voice-local/; the rest are voiced by
running this file with the venv in work/local-voice/venv (see README.md), which needs an NVIDIA GPU:

    work/local-voice/venv/Scripts/python.exe local_voice.py try "A line"    voices it to work/local-voice/try_0.wav
    python local_voice.py report                                            lists each sentence Whisper heard differently

The voice reads numbers, money and short abbreviations badly as digits and capitals, so say() writes each word of the
script the way it is spoken, and the captions and cards keep the script's own words.
"""
import difflib
import hashlib
import json
import re
import subprocess
import sys
import wave
from pathlib import Path

import numpy as np

HERE = Path(__file__).resolve().parent
HOME = HERE / "work" / "local-voice"
VENV_PYTHON = HOME / "venv" / "Scripts" / "python.exe"
REFERENCE = HOME / "voice_ref_puck_fenrir.wav"
CACHE = HERE / "work" / "voice-local"
RATE = 48000
SETTINGS = "chatterbox 0.1.7|am_puck+am_fenrir|exaggeration 0.5|cfg 0.5|seed 7|t3 bf16|v1"
SEEDS = [7, 1, 2, 3, 4, 5, 6, 8, 9, 10]
# The level the Azure voice reaches while speaking, measured the way the mixes measure it, so the music sits the same.
TARGET_DB = -22.5
SENTENCE_GAP = 0.35
WHISPER = "medium.en"

# Words the voice gets wrong as written, in the form it says right, and Whisper's own spellings of them. Keys are matched
# without their punctuation.
WORDS = {
    "CPP2": "CPP two", "CRA": "C R A", "T4": "T four", "T4s": "T fours", "T-4": "T four", "T-4s": "T fours", "XML": "X M L",
    "PDF": "P D F", "PDFs": "P D Fs",
    "RP": "R P", "RT": "R T", "GST": "G S T", "16A": "sixteen A", "café": "cafe", "Café": "Cafe", "Guelph": "Gwelf",
    "GnuCash": "guh-noo-cash",
}
ONES = ("zero one two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen sixteen seventeen "
        "eighteen nineteen").split()
TENS = "_ _ twenty thirty forty fifty sixty seventy eighty ninety".split()
ORDINALS = {"one": "first", "two": "second", "three": "third", "five": "fifth", "eight": "eighth", "nine": "ninth",
            "twelve": "twelfth"}


def number(n):
    if n < 20:
        return ONES[n]
    if n < 100:
        return TENS[n // 10] + ("-" + ONES[n % 10] if n % 10 else "")
    if n < 1000:
        return ONES[n // 100] + " hundred" + (" " + number(n % 100) if n % 100 else "")
    for size, name in ((10 ** 9, "billion"), (10 ** 6, "million"), (1000, "thousand")):
        if n >= size:
            return number(n // size) + " " + name + (" " + number(n % size) if n % size else "")


def ordinal(n):
    words = number(n)
    head, _, last = words.rpartition("-" if "-" in words.split()[-1] else " ")
    if last in ORDINALS:
        last = ORDINALS[last]
    elif last.endswith("y"):
        last = last[:-1] + "ieth"
    else:
        last += "th"
    return head + ("-" if "-" in words.split()[-1] else " ") + last if head else last


def year(n):
    if 2000 <= n < 2010:
        return "two thousand" + (" " + ONES[n % 10] if n % 10 else "")
    return number(n // 100) + " " + (number(n % 100) if n % 100 >= 10 else "oh " + ONES[n % 100] if n % 100 else "hundred")


def say(token):
    """One word of the script as the voice should be given it."""
    lead, core, trail = re.fullmatch(r"([$\"'(]*)(.*?)([.,?!:;\"')]*)", token).groups()
    if not core:
        return token
    if core in WORDS:
        return lead.replace("$", "") + WORDS[core] + trail
    if core.endswith("'s") and core[:-2] in WORDS:
        return lead.replace("$", "") + WORDS[core[:-2]] + "'s" + trail
    money = "$" in lead
    lead = lead.replace("$", "")
    found = re.fullmatch(r"(\d{1,3}(?:,\d{3})+|\d+)(?:\.(\d+))?(%?)", core)
    if found:
        whole, decimals, percent = int(found[1].replace(",", "")), found[2], found[3]
        if money:
            words = number(whole) + (" dollar" if whole == 1 else " dollars")
            if decimals and int(decimals):
                words += " and " + number(int(decimals.ljust(2, "0")[:2])) + " cents"
        elif decimals:
            words = number(whole) + " point " + " ".join(ONES[int(d)] for d in decimals)
        elif "," not in found[1] and len(found[1]) == 4 and 1900 <= whole < 2100:
            words = year(whole)
        else:
            words = number(whole)
        return lead + words + (" percent" if percent else "") + trail
    found = re.fullmatch(r"(\d+)(st|nd|rd|th)", core)
    if found:
        return lead + ordinal(int(found[1])) + trail
    found = re.fullmatch(r"(\d+)-(.+)", core)
    if found:
        return lead + number(int(found[1])) + "-" + found[2] + trail
    return lead + core + trail


def plain_words(text):
    """The words of a line as they are spoken, without capitals, punctuation or hyphens, to compare two transcripts."""
    out = []
    # Whisper can run a word into the number after it, as in "Box18".
    for token in re.sub(r"\b([A-Za-z]{2,})(\d+)\b", r"\1 \2", text).split():
        for piece in say(token).replace("’", "'").replace("'s", "").replace("%", " percent").split():
            # Initials count as their letters, however Whisper writes them: CPP, C.P.P. or C P P.
            if re.fullmatch(r"\W*[A-Z](?:\.?[A-Z]){1,3}\.?\W*", piece):
                piece = " ".join(c for c in piece if c.isalpha())
            for word in re.split(r"[\s\-]+", piece.lower()):
                word = re.sub(r"[^a-z0-9']", "", word).strip("'")
                if word:
                    out.append(word)
    return out


def sentences(text):
    """The line cut into sentences, each voiced on its own, with a sentence under four words joined to its neighbour."""
    pieces = [p for p in re.split(r"(?<=[.?!])\s+(?=[A-Z0-9$\"])", text.strip()) if p]
    merged = []
    for piece in pieces:
        if merged and (len(merged[-1].split()) < 4 or len(piece.split()) < 4):
            merged[-1] += " " + piece
        else:
            merged.append(piece)
    return merged


def key(text):
    return hashlib.sha1(f"{SETTINGS}|{text}".encode()).hexdigest()[:16]


def read_wav(path):
    with wave.open(str(path)) as w:
        return np.frombuffer(w.readframes(w.getnframes()), dtype=np.int16).astype(np.float32) / 32768


def lines(texts):
    """Each line's samples at RATE and its script words with their times in those samples, voicing any line not saved yet."""
    CACHE.mkdir(parents=True, exist_ok=True)
    missing = [t for t in dict.fromkeys(texts) if not (CACHE / f"{key(t)}.json").exists()]
    if missing:
        if not VENV_PYTHON.exists():
            sys.exit(f"The local voice needs its venv at {VENV_PYTHON} (see README.md)")
        request = CACHE / "request.json"
        request.write_text(json.dumps(missing, indent=1), encoding="utf-8")
        subprocess.run([str(VENV_PYTHON), str(Path(__file__)), "voice", str(request)], check=True)
    out = []
    for text in texts:
        saved = json.loads((CACHE / f"{key(text)}.json").read_text(encoding="utf-8"))
        out.append((read_wav(CACHE / f"{key(text)}.wav"), saved["words"]))
    return out


def short_voice(script):
    """A Short's (line, pause in ms) pairs voiced a line at a time, joined with the pause each asks for on top of the
    breath after its last word, as one track and the script's words timed in it."""
    voiced = lines([text for text, _ in script])
    pieces, words, t = [np.zeros(int(0.05 * RATE), dtype=np.float32)], [], 0.05
    for n, ((text, pause), (samples, timed)) in enumerate(zip(script, voiced)):
        words += [{"text": w["text"], "at": w["at"] + t, "end": w["end"] + t} for w in timed]
        pieces.append(samples)
        t += len(samples) / RATE
        if n + 1 < len(script):
            gap = pause / 1000 + (0.3 if text.rstrip().endswith((".", "?", "!")) else 0.15)
            pieces.append(np.zeros(int(gap * RATE), dtype=np.float32))
            t += gap
    return np.concatenate(pieces), words


def report():
    for path in sorted(CACHE.glob("*.json")):
        if path.name == "request.json":
            continue
        saved = json.loads(path.read_text(encoding="utf-8"))
        for s in saved["sentences"]:
            # The words are compared again, so a fix to say() or WORDS clears what it fixed.
            problems = [p for p in s["problems"] if " -> " not in p] + differences(s["text"], s["heard"])
            if problems:
                print(f"{path.stem}  seed {s['seed']}  {problems}\n  script: {s['text']}\n  heard:  {s['heard']}")


# Whisper writes "March first" as "March 1", so an ordinal heard as its number is the same word.
CARDINAL = {ordinal(n).split("-")[-1].split()[-1]: number(n).split("-")[-1].split()[-1] for n in range(1, 32)}


def differences(script, heard):
    """Where the words Whisper heard differ from the script's. Whisper writes an amount heard as "2,500" as "$2,500" when the
    sentence is about money, so a "dollars" it adds is not counted, nor two words it writes as one, as in "paydays"."""
    wanted, said = plain_words(script), plain_words(heard)
    return [f"{' '.join(wanted[a0:a1]) or '-'} -> {' '.join(said[b0:b1]) or '-'}"
            for kind, a0, a1, b0, b1 in difflib.SequenceMatcher(None, wanted, said, autojunk=False).get_opcodes()
            if kind != "equal" and not (kind == "insert" and said[b0:b1] == ["dollars"])
            and "".join(wanted[a0:a1]) != "".join(said[b0:b1])
            and [CARDINAL.get(w, w) for w in wanted[a0:a1]] != said[b0:b1]]


# ------------------------------------------------------------------------------------------------- run inside the venv

def held_db(x):
    """The level while speaking, as make_video's mixes measure it: samples within 0.3 s of anything above -40 dB."""
    width = int(0.3 * RATE)
    loud = (np.abs(x) > 10 ** (-40 / 20)).astype(float)
    totals = np.concatenate([[0.0], np.cumsum(np.pad(loud, (width // 2, width - 1 - width // 2)))])
    held = (totals[width:] - totals[:-width]) > 0.5
    return 20 * np.log10(np.sqrt(np.mean(x[held] ** 2) + 1e-12))


def trimmed(x, floor_db=-45):
    loud = np.flatnonzero(np.abs(x) > 10 ** (floor_db / 20))
    if len(loud) == 0:
        return x
    x = x[max(0, loud[0] - int(0.02 * RATE)):min(len(x), loud[-1] + int(0.08 * RATE))].copy()
    ramp = np.linspace(0, 1, int(0.005 * RATE))
    x[:len(ramp)] *= ramp
    x[-len(ramp):] *= ramp[::-1]
    return x


def longest_silence(x, floor_db=-45):
    frame = RATE // 100
    n = len(x) // frame
    quiet = 20 * np.log10(np.sqrt(np.mean(x[:n * frame].reshape(n, frame) ** 2, axis=1)) + 1e-12) < floor_db
    best = run = 0
    for q in quiet:
        run = run + 1 if q else 0
        best = max(best, run)
    return best / 100


class Engine:
    def __init__(self):
        import torch
        import torchaudio
        from chatterbox.tts import ChatterboxTTS
        from faster_whisper import WhisperModel
        self.torch, self.torchaudio = torch, torchaudio
        if not REFERENCE.exists():
            make_reference()
        self.tts = ChatterboxTTS.from_pretrained(device="cuda")
        # In full precision the model and its working memory pass 4 GB and spill into shared memory, which runs ten times
        # slower. The speech-token model runs in bfloat16 instead; the decoder that gives the voice its sound stays as it is.
        self.tts.prepare_conditionals(str(REFERENCE), exaggeration=0.5)
        self.tts.t3.to(dtype=torch.bfloat16)
        cond = self.tts.conds.t3
        cond.speaker_emb, cond.emotion_adv = cond.speaker_emb.to(torch.bfloat16), cond.emotion_adv.to(torch.bfloat16)
        if cond.cond_prompt_speech_emb is not None:
            cond.cond_prompt_speech_emb = cond.cond_prompt_speech_emb.to(torch.bfloat16)
        torch.cuda.empty_cache()
        # Chatterbox fills a 4 GB card, and Whisper beside it on the GPU slows both to a crawl.
        self.whisper = WhisperModel(WHISPER, device="cpu", compute_type="int8")

    def generate(self, text, seed):
        self.torch.manual_seed(seed)
        wav = self.tts.generate(text, exaggeration=0.5, cfg_weight=0.5)
        wav = self.torchaudio.functional.resample(wav, self.tts.sr, RATE)
        return trimmed(wav.squeeze(0).cpu().numpy().astype(np.float32))

    def hear(self, x):
        x = self.torchaudio.functional.resample(self.torch.from_numpy(x), RATE, 16000).numpy()
        segments, _ = self.whisper.transcribe(x, language="en", word_timestamps=True, beam_size=5,
                                              condition_on_previous_text=False, vad_filter=False)
        heard = []
        for word in (w for s in segments for w in s.words):
            text = word.word.strip()
            # Whisper can split an amount into "$2" and ",600", which are one number.
            if heard and re.match(r"[.,]\d", text) and heard[-1][0][-1:].isdigit():
                heard[-1] = (heard[-1][0] + text, heard[-1][1], word.end)
            else:
                heard.append((text, word.start, word.end))
        return heard

    def take(self, sentence, seed):
        """One try at a sentence: its samples, what Whisper heard, and anything wrong with it."""
        x = self.generate(" ".join(say(t) for t in sentence.split()), seed)
        heard = self.hear(x)
        wanted = plain_words(sentence)
        problems = differences(sentence, " ".join(w for w, _, _ in heard))
        length = len(x) / RATE
        if heard and length - heard[-1][2] > 0.7:
            problems.append(f"{length - heard[-1][2]:.1f} s after the last word")
        if heard and heard[0][1] > 0.6:
            problems.append(f"{heard[0][1]:.1f} s before the first word")
        if longest_silence(x) > 0.7:
            problems.append(f"a {longest_silence(x):.1f} s silence")
        # Letters a second, as spoken, since "$2,500" is one word and five to say.
        rate = len("".join(wanted)) / max(length, 0.1)
        if not 9 <= rate <= 26:
            problems.append(f"{rate:.0f} letters a second")
        return {"samples": x, "heard": heard, "problems": problems, "seed": seed}

    def sentence(self, text):
        best = None
        for seed in SEEDS:
            take = self.take(text, seed)
            print(f"   seed {seed}: {len(take['samples']) / RATE:4.1f} s  {'; '.join(take['problems']) or 'ok'}", flush=True)
            if best is None or len(take["problems"]) < len(best["problems"]):
                best = take
            if not take["problems"]:
                break
        return best

    def line(self, text):
        """The line voiced sentence by sentence, levelled, and every script word given the time Whisper heard it."""
        pieces, words, notes, t = [], [], [], 0.0
        for n, sentence in enumerate(sentences(text)):
            take = self.sentence(sentence)
            words += timed(sentence, take["heard"], t)
            notes.append({"text": sentence, "heard": " ".join(w for w, _, _ in take["heard"]), "problems": take["problems"],
                          "seed": take["seed"], "duration": round(len(take["samples"]) / RATE, 2)})
            pieces.append(take["samples"])
            t += len(take["samples"]) / RATE
            if n + 1 < len(sentences(text)):
                pieces.append(np.zeros(int(SENTENCE_GAP * RATE), dtype=np.float32))
                t += SENTENCE_GAP
        x = np.concatenate(pieces)
        x *= 10 ** ((TARGET_DB - held_db(x)) / 20)
        if np.abs(x).max() > 0.97:
            x *= 0.97 / np.abs(x).max()
        return x, words, notes


def timed(sentence, heard, offset):
    """The sentence's own words, each at the time Whisper heard its spoken form, and any word it missed placed between its
    neighbours."""
    tokens = sentence.split()
    owner, wanted = [], []
    for n, token in enumerate(tokens):
        for word in plain_words(token):
            owner.append(n)
            wanted.append(word)
    said, spans = [], []
    for word, start, end in heard:
        parts = plain_words(word)
        step = (end - start) / max(1, len(parts))
        for k, part in enumerate(parts):
            said.append(part)
            spans.append((start + k * step, start + (k + 1) * step))
    found = [None] * len(wanted)
    for kind, a0, a1, b0, b1 in difflib.SequenceMatcher(None, wanted, said, autojunk=False).get_opcodes():
        if kind == "equal" or (kind == "replace" and a1 - a0 == b1 - b0):
            for k in range(a1 - a0):
                found[a0 + k] = spans[b0 + k]
        elif kind == "replace":
            start, end = spans[b0][0], spans[b1 - 1][1]
            step = (end - start) / (a1 - a0)
            for k in range(a1 - a0):
                found[a0 + k] = (start + k * step, start + (k + 1) * step)
    for i, span in enumerate(found):
        if span is None:
            before = next((found[j][1] for j in range(i - 1, -1, -1) if found[j]), 0.0)
            after = next((found[j][0] for j in range(i + 1, len(found)) if found[j]), before + 0.3)
            found[i] = (before, max(before + 0.05, after))
    out = []
    for n, token in enumerate(tokens):
        spans_of = [found[i] for i, o in enumerate(owner) if o == n]
        if spans_of:
            at, end = spans_of[0][0], spans_of[-1][1]
        else:
            at = end = out[-1]["end"] - offset if out else 0.0
        out.append({"text": token, "at": round(at + offset, 3), "end": round(end + offset, 3)})
    return out


def make_reference():
    from kokoro import KPipeline
    import soundfile as sf
    pipe = KPipeline(lang_code="a")
    blend = (pipe.load_voice("am_puck") + pipe.load_voice("am_fenrir")) / 2.0
    text = ("Day one of making a Roman legion game. I started with an empty field, one soldier and one barbarian. "
            "Then I read what the historians wrote about how the legions really fought, and I tried to build it.")
    audio = np.concatenate([np.asarray(a.cpu() if hasattr(a, "cpu") else a) for _, _, a in pipe(text, voice=blend)])
    HOME.mkdir(parents=True, exist_ok=True)
    sf.write(REFERENCE, audio, 24000)


def write_wav(path, x):
    with wave.open(str(path), "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(RATE)
        w.writeframes((np.clip(x, -1, 1) * 32767).astype(np.int16).tobytes())


def wait_for_gpu():
    """Waits while another program holds the card, since two copies of the voice do not fit in 4 GB and both crawl."""
    import time
    told = False
    while True:
        used = subprocess.run(["nvidia-smi", "--query-gpu=memory.used", "--format=csv,noheader,nounits"],
                              capture_output=True, text=True).stdout.strip()
        if not used.isdigit() or int(used) < 1500:
            return
        if not told:
            print(f"waiting for the GPU, {used} MiB in use by another program", flush=True)
            told = True
        time.sleep(15)


def main():
    if sys.argv[1:2] == ["report"]:
        return report()
    wait_for_gpu()
    engine = Engine()
    if sys.argv[1:2] == ["try"]:
        for n, text in enumerate(sys.argv[2:]):
            x, words, notes = engine.line(text)
            write_wav(HOME / f"try_{n}.wav", x)
            for note in notes:
                print(f"{note['duration']:5.1f} s  {note['problems'] or 'ok'}\n  heard: {note['heard']}")
        return
    texts = json.loads(Path(sys.argv[2]).read_text(encoding="utf-8"))
    for n, text in enumerate(texts, 1):
        print(f"[{n}/{len(texts)}] {text[:90]}", flush=True)
        x, words, notes = engine.line(text)
        write_wav(CACHE / f"{key(text)}.wav", x)
        (CACHE / f"{key(text)}.json").write_text(json.dumps({"text": text, "words": words, "sentences": notes}, indent=1),
                                                 encoding="utf-8")


if __name__ == "__main__":
    main()
