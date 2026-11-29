@echo off
rem Builds and starts JUST BAD (dev launcher with labs). Extra arguments go to the game, e.g. RUN_GAME.cmd --lab=origin
setlocal
set "root=%~dp0.."
set "godot=%root%\.tools\godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64.exe"
dotnet build "%root%\Game\JustBad.csproj" -nologo -v q || exit /b 1
"%godot%" --headless --path "%root%\Game" --import >nul 2>&1
start "" "%godot%" --path "%root%\Game" -- %*
