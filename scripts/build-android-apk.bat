@echo off
setlocal
dotnet publish "%~dp0..\src\KaroRail.Mobile\KaroRail.Mobile.csproj" -f net10.0-android -c Release -p:AndroidPackageFormat=apk
if errorlevel 1 exit /b 1
echo.
echo APK generated in:
dir /b "%~dp0..\src\KaroRail.Mobile\bin\Release\net10.0-android\publish\*.apk"
