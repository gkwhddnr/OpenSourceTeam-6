@echo off
setlocal
pushd "%~dp0" || exit /b 1
if "%GEMINI_API_KEY%"=="" if "%GOOGLE_API_KEY%"=="" (
    set /p GEMINI_API_KEY=Enter GEMINI_API_KEY: 
)
echo Starting the employee AI server with Google Gemini API. Press Ctrl+C to stop.
dotnet run --project "Gateway\Gateway.csproj" --no-launch-profile -- --LLM:Provider=Gemini
set "serverExit=%errorlevel%"
popd
if not "%serverExit%"=="0" pause
exit /b %serverExit%
