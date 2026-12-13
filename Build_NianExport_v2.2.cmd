@echo off
rem Builds the self-contained single-file NianExport.exe (win-x64) with the settings of v2.1.
rem Requires the .NET 8 SDK and NuGet access (ClosedXML 0.104.2).
cd /d "%~dp0source\src"
dotnet publish NianExport.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o "%~dp0publish"
if errorlevel 1 (
  echo BUILD FAILED
  pause
  exit /b 1
)
echo Done: "%~dp0publish\NianExport.exe"
pause
