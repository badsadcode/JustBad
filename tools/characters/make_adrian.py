"""Generate Adrian Vale from BadCharacters (M2, D39).

    python -I tools/characters/make_adrian.py

Copies refs/BadCharacters (READ-ONLY, D1) to .tools/gen/BadCharacters, installs its locked npm dependencies, drops
tools/characters/adrian.ts (his recipe, as code) into the work copy and runs it: Game/assets/characters/adrian/
adrian.glb (+ adrian.badchar.json). Outputs are committed; the game never needs Node to run. Fetch refs/BadCharacters
first (D20) for the generator's latest.
"""
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SRC, WORK = ROOT / "refs" / "BadCharacters", ROOT / ".tools" / "gen" / "BadCharacters"
OUT = ROOT / "Game" / "assets" / "characters" / "adrian"
NPM = "npm.cmd" if sys.platform == "win32" else "npm"
NPX = "npx.cmd" if sys.platform == "win32" else "npx"


def main() -> None:
    if not SRC.exists():
        sys.exit("missing refs/BadCharacters: clone it first (read-only)")
    if WORK.exists():
        shutil.rmtree(WORK, ignore_errors=True)
    shutil.copytree(SRC, WORK, ignore=shutil.ignore_patterns(".git", "node_modules", "out", "dist", "bin", "obj"))
    subprocess.run([NPM, "ci", "--ignore-scripts", "--no-audit", "--no-fund"], cwd=WORK, check=True)
    (WORK / "tools" / "_jb").mkdir(exist_ok=True)
    shutil.copy(ROOT / "tools" / "characters" / "adrian.ts", WORK / "tools" / "_jb" / "adrian.ts")
    OUT.mkdir(parents=True, exist_ok=True)
    subprocess.run([NPX, "tsx", "tools/_jb/adrian.ts", OUT.as_posix()], cwd=WORK, check=True)


if __name__ == "__main__":
    main()
