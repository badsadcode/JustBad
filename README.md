# JUST BAD

*Everybody wants to save the country. Nobody agrees what it should become.*

An original open-world third-person action sandbox set in the fictional **Vardessa Archipelago**, built in Godot 4.7.2 (C#)
by Bad Ideas Works.

- **Devlog:** https://badsadcode.github.io/JustBad/ (source in [`devlog/`](devlog/), deployed by GitHub Actions)
- **Design:** [docs/JUST_BAD_Design_Document.md](docs/JUST_BAD_Design_Document.md)
- **Milestone 1 plan:** [docs/M1_TECH_PLAN.md](docs/M1_TECH_PLAN.md)
- **Ecosystem survey:** [docs/REPO_SURVEY.md](docs/REPO_SURVEY.md)
- **Vehicle asset contract:** [docs/contracts/VEHICLE_ASSET_CONTRACT.md](docs/contracts/VEHICLE_ASSET_CONTRACT.md)
- **Decisions:** [docs/DECISIONS.md](docs/DECISIONS.md)

## Running it

Needs the .NET 8+ SDK. Godot 4.7.2 .NET lives in `.tools/godot/` (not in git; see docs/DECISIONS.md D2).

```powershell
tools\RUN_GAME.cmd              # dev launcher with labs
tools\RUN_GAME.cmd --lab=origin # straight into the Origin Lab
tools\RUN_TESTS.cmd             # everything that must pass before a push
```

Layout: `Core/` pure C# (world math, generation, simulation), `Game/` the Godot project, `Tests/` headless tests,
`tools/` scripts, `docs/` design and decisions.

## Adding a devlog episode

The devlog is plain HTML + CSS, no build step. To add an episode:
1. In `devlog/index.html`, add an `ep-link` at the top of the `#episodes` list.
2. Copy the `<section id="ep-001">` block, give it the next id, and put it **above** the previous episode.
3. Images go in `devlog/img/`. Push to `main`; the `Deploy devlog` workflow publishes it.

Tone: funny, story first, no technical mumbo jumbo.
