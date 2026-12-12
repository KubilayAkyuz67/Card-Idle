@echo off
setlocal
cd /d "%~dp0"
set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

if not exist "%CSC%" (
    echo HATA: .NET Framework 4 derleyicisi bulunamadi: %CSC%
    pause
    exit /b 1
)

if not exist "Steamworks.NET.dll" (
    echo HATA: Steamworks.NET.dll bulunamadi. Lutfen THIRD-PARTY-NOTICES.txt dosyasina bakin.
    pause
    exit /b 1
)

if not exist "HtmlAgilityPack.dll" (
    echo HATA: HtmlAgilityPack.dll bulunamadi. Lutfen THIRD-PARTY-NOTICES.txt dosyasina bakin.
    pause
    exit /b 1
)

if not exist "steam_api.dll" (
    echo HATA: steam_api.dll ^(32-bit x86^) bulunamadi. Lutfen THIRD-PARTY-NOTICES.txt dosyasina bakin.
    pause
    exit /b 1
)

if not exist "app.ico" (
    echo HATA: app.ico bulunamadi.
    pause
    exit /b 1
)

echo [1/2] steam-idle.exe derleniyor...
"%CSC%" /nologo /target:winexe /platform:x86 /optimize+ /reference:"Steamworks.NET.dll" /out:"steam-idle.exe" "src\SteamIdleWorker.cs"
if %ERRORLEVEL% NEQ 0 (
    echo steam-idle.exe derleme hatasi!
    pause
    exit /b 1
)

echo [2/2] SteamKartIdle.exe (tek parca) derleniyor...
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ ^
    /win32icon:"app.ico" /win32manifest:"src\app.manifest" ^
    /reference:"HtmlAgilityPack.dll" /reference:"System.Web.Extensions.dll" /reference:"System.Security.dll" ^
    /resource:"HtmlAgilityPack.dll,HtmlAgilityPack.dll" ^
    /resource:"steam-idle.exe,steam-idle.exe" ^
    /resource:"Steamworks.NET.dll,Steamworks.NET.dll" ^
    /resource:"steam_api.dll,steam_api.dll" ^
    /resource:"app.ico,app.ico" ^
    /out:"SteamKartIdle.exe" ^
    "src\QrEncoder.cs" "src\SteamClientService.cs" "src\IdleEngine.cs" "src\MainForm.cs"

if %ERRORLEVEL% EQU 0 (
    echo Derleme basarili: SteamKartIdle.exe
) else (
    echo Derleme hatasi!
    pause
    exit /b 1
)
