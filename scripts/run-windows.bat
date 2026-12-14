@echo off
setlocal
set EXE=%~dp0..\src\KaroRail.Desktop\bin\Release\net10.0-windows\KaroRail.exe
if not exist "%EXE%" (
    dotnet build "%~dp0..\src\KaroRail.Desktop\KaroRail.Desktop.csproj" -c Release
    if errorlevel 1 exit /b 1
)
start "" "%EXE%"
