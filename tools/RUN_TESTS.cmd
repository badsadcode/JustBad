@echo off
rem Everything that must pass before a push: Core unit tests, game build, headless smoke, OriginLab precision test.
setlocal
set "root=%~dp0.."
set "godot=%root%\.tools\godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe"
echo == Core tests
dotnet test "%root%\Tests\Core.Tests\JustBad.Core.Tests.csproj" -nologo -v q || exit /b 1
echo == Game build
dotnet build "%root%\Game\JustBad.csproj" -nologo -v q || exit /b 1
echo == Import assets (texture arrays etc. are imported into Game\.godot, which is not in git)
"%godot%" --headless --path "%root%\Game" --import >nul 2>&1
echo == Smoke
"%godot%" --headless --path "%root%\Game" -- --smoke || exit /b 1
echo == OriginLab: 1000 rebases at the far corner
"%godot%" --headless --fixed-fps 60 --path "%root%\Game" -- --lab=origin --test || exit /b 1
echo == OriginLab: realistic cadence, 100 rebases 2 s apart
"%godot%" --headless --fixed-fps 60 --path "%root%\Game" -- --lab=origin --test --every=120 --count=100 || exit /b 1
echo == TerrainLab: 25 crates dropped on the slice island
"%godot%" --headless --fixed-fps 60 --path "%root%\Game" -- --lab=terrain --collision-test || exit /b 1
echo == Ocean: 12 wooden crates must float on the waves (Gerstner fallback, headless)
"%godot%" --headless --fixed-fps 60 --path "%root%\Game" -- --lab=terrain --float-test || exit /b 1
echo == Ocean: the same on the FFT sea (needs a window: compute shaders; headless runs use the Gerstner fallback)
"%godot%" --fixed-fps 60 --path "%root%\Game" -- --lab=terrain --float-test || exit /b 1
echo == Walker: Adrian lands on the slice island and runs uphill, then swims at sea (headless)
"%godot%" --headless --fixed-fps 60 --path "%root%\Game" -- --lab=terrain --walk-test || exit /b 1
echo == AssetLab: every generated asset imports, markers resolve, the right way up and round
"%godot%" --headless --path "%root%\Game" -- --lab=assets --test || exit /b 1
echo == VegetationLab: every tree species loads, the right size, standing on the ground, with its materials
"%godot%" --headless --path "%root%\Game" -- --lab=vegetation --test || exit /b 1
echo ALL PASSED
