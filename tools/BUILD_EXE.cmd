@echo off
rem Exports JUST BAD as a Windows build: builds\JustBad\JustBad.exe (+ JustBad.pck, the .NET assemblies, and
rem JustBad.console.exe which shows the log). The game opens on the dev launcher (labs). builds\ is not in git.
setlocal
set "root=%~dp0.."
set "godot=%root%\.tools\godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe"
dotnet build "%root%\Game\JustBad.csproj" -nologo -v q || exit /b 1
"%godot%" --headless --path "%root%\Game" --import >nul 2>&1
if exist "%root%\builds\JustBad" rmdir /s /q "%root%\builds\JustBad"
mkdir "%root%\builds\JustBad"
"%godot%" --headless --path "%root%\Game" --export-release "Windows Desktop" "%root%\builds\JustBad\JustBad.exe" || exit /b 1
echo Built: %root%\builds\JustBad\JustBad.exe
