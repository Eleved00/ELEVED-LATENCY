@echo off
rem Builds dist\ElevedLatency.exe. Needs the .NET 10 SDK.
cd /d "%~dp0"
dotnet build -c Release -o dist
rmdir /s /q bin obj 2>nul
