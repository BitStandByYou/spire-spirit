#!/usr/bin/env python3
"""Builds the Spire Spirit mod and a folder ready for the Steam Workshop uploader, then audits it. Uploads nothing.
    python3 scripts/package.py --model IRONCLAD.snm --out FOLDER [--no-build]"""
from __future__ import annotations
import argparse, json, shutil, subprocess, sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
MOD, PROJECT, DIST = "Sts2SpireSpirit", ROOT / "src/Sts2Rl.PlayerMod/Sts2SpireSpirit.csproj", ROOT / "dist/Sts2SpireSpirit"
AUDIT = ROOT / "third_party/sts2-ai-core/src/Sts2Rl.PeAudit/Sts2Rl.PeAudit.csproj"
TEXTS = ROOT / "src/Sts2Rl.PlayerMod/workshop"
FILES = (f"{MOD}.json", f"{MOD}.dll", f"{MOD}.Inference.dll", f"{MOD}.SpireObs.dll", "LICENSE", "THIRD_PARTY_NOTICES.md",
         "data/spirenet/vocab.json", "data/spirenet/english.txt", *(f"data/i18n/{p.name}" for p in sorted((ROOT / "src/Sts2Rl.PlayerMod/i18n").glob("*.json"))))
FORBIDDEN = (".bat", ".cmd", ".exe", ".ps1", ".py", ".sh", ".so", ".dylib", ".pdb", ".deps.json", ".zip")  # the rules want C# and data only
DOTNET = shutil.which("dotnet") or str(Path.home() / ".dotnet/dotnet")
QUIET = ("-c", "Release", "-nodeReuse:false", "-p:UseSharedCompilation=false", "-v:q", "-nologo")


def main() -> None:
    a = argparse.ArgumentParser(description=__doc__)
    a.add_argument("--model", type=Path, required=True); a.add_argument("--out", type=Path, required=True); a.add_argument("--no-build", action="store_true")
    a = a.parse_args(); content = a.out / "content"
    if not a.no_build:
        subprocess.run([DOTNET, "build", str(PROJECT), *QUIET, "--no-incremental", "-p:DebugType=none", "-p:DebugSymbols=false"], check=True, cwd=ROOT)
    if content.exists():
        shutil.rmtree(content)
    for name in FILES:
        (content / name).parent.mkdir(parents=True, exist_ok=True); shutil.copyfile(DIST / name, content / name)
    (content / "models").mkdir(); shutil.copyfile(a.model, content / "models/IRONCLAD.snm")
    for f in TEXTS.iterdir():
        if f.name != "workshop.json" or not (a.out / f.name).exists():  # a published item's own settings stay
            shutil.copyfile(f, a.out / f.name)
    shutil.copyfile(TEXTS / "description.schinese.txt", a.out / "description.txt")
    bad = [str(p) for p in content.rglob("*") if p.is_file() and p.name.lower().endswith(FORBIDDEN)]
    mine = [w for h in (str(Path.home()), Path.home().name) for w in (h.encode(), h.encode("utf-16-le"))]  # no path or account name of this computer may be shipped
    bad += [f"{p} names this computer's account" for p in content.rglob("*") if p.is_file() and any(w in p.read_bytes() for w in mine)]
    manifest = json.loads((content / f"{MOD}.json").read_text(encoding="utf-8-sig"))
    bad += [f"missing {d}" for d in manifest["extra_dlls"] if not (content / d).is_file()]
    image = a.out / "image.png"
    if image.is_file() and image.stat().st_size >= 2 ** 20:
        bad.append("image.png is not under 1 MB")
    if bad:
        sys.exit("NOT ready: " + "; ".join(bad))
    subprocess.run([DOTNET, "run", "--project", str(AUDIT), "-c", "Release", "--", str(content)], check=True, cwd=ROOT)
    total = sum(p.stat().st_size for p in content.rglob("*") if p.is_file())
    print(f"ready: {a.out}  ({manifest['version']}, content {total / 2 ** 20:.1f} MiB)")
    if not image.is_file():
        print("There is no image.png: the Workshop wants a preview picture (under 1 MB) next to the content folder.")


if __name__ == "__main__":
    main()
