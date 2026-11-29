"""Generate JUST BAD's sample assets from the studio's generators, with pinned seeds (M1.7).

    python -I tools/fetch_assets.py [--only badgun,badchopshop,...]

The generator repos in refs/ are READ-ONLY (D1): each is copied to .tools/gen/<repo>/ (git-ignored), its locked
npm dependencies are installed there with `npm ci --ignore-scripts`, and its CLI writes into
Game/assets/generated/<tool>/. Outputs are committed: the game never needs Node or the generators to run.
Re-run to refresh; change a seed here to change an asset.

FIRST bring refs/ up to date — the generators move fast and a stale clone gives stale assets (D20):
    git -C refs/<Repo> fetch origin <default branch> && git -C refs/<Repo> reset --hard FETCH_HEAD
    git -C refs/<Repo> submodule update --init        (BadCharacters vendors BadGun)
"""
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
REFS = ROOT / "refs"
WORK = ROOT / ".tools" / "gen"
OUT = ROOT / "Game" / "assets" / "generated"
NPM = "npm.cmd" if sys.platform == "win32" else "npm"
NPX = "npx.cmd" if sys.platform == "win32" else "npx"

# tool -> (repo, needs npm, list of commands run in the work copy; {out} is the output folder)
JOBS = {
    "badgun": ("BadGun", True, ["npm run build", "node dist/cli.js --style modern --archetype rifle --seed 7 --out {out}",
                                "node dist/cli.js --style diesel --archetype pistol --seed 3 --out {out}"]),
    "badchopshop": ("BadChopShop", True, ["npm run build", "node dist/cli.js generate sedan --style seventies --seed 42 --out {out}",
                                          "node dist/cli.js generate van --seed 7 --out {out}"]),
    "badcharacters": ("BadCharacters", True, ["npx tsx tools/cli.ts export blocky soldier 7 {out}",
                                              "npx tsx tools/cli.ts export stylized worker 21 {out}"]),
    "badzoo": ("BadZoo", True, ["npx tsx tools/cli.ts export dog 5 {out}", "npx tsx tools/cli.ts export goat 9 {out}"]),
    "badbuilding": ("BadBuilding", False, ["dotnet run --project src/BadBuilding.Cli -c Release -- generate --samples samples/warsaw.json --case synthetic_slab --out {out}"]),
}


def run(cmd: str, cwd: Path) -> None:
    exe = {"npm": NPM, "npx": NPX}.get(cmd.split()[0], cmd.split()[0])
    args = [exe] + cmd.split()[1:]
    print(f"  $ {cmd}")
    subprocess.run(args, cwd=cwd, check=True)


def main() -> None:
    only = None
    if "--only" in sys.argv:
        only = set(sys.argv[sys.argv.index("--only") + 1].split(","))
    for tool, (repo, npm, commands) in JOBS.items():
        if only and tool not in only:
            continue
        print(f"== {tool} ({repo})")
        src, work, out = REFS / repo, WORK / repo, OUT / tool
        if not src.exists():
            sys.exit(f"missing refs/{repo}: clone it first (read-only)")
        if work.exists():
            shutil.rmtree(work, ignore_errors=True)
        # submodules (BadCharacters vendors BadGun) must be checked out in refs first: git submodule update --init
        shutil.copytree(src, work, ignore=shutil.ignore_patterns(".git", "node_modules", "out", "dist", "bin", "obj"))
        if npm:
            run("npm ci --ignore-scripts --no-audit --no-fund", work)
        if out.exists():
            shutil.rmtree(out)
        out.mkdir(parents=True)
        for c in commands:
            run(c.format(out=out.as_posix()), work)
        print(f"  -> {sorted(p.name for p in out.iterdir())}")


if __name__ == "__main__":
    main()
